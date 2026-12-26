using System;
using System.IO;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using RenderStackStructure.Core;
using UnityEngine;
using UnityEngine.Rendering;
using GameEffects = RenderStackStructure.Core.ImageEffects;
using GameNightVision = RenderStackStructure.ImageEffects.NightVisionStructure.NightVision;

namespace KNvgsVanilla;

// The night vision laid into the lenses, and the mask about them, where the game would lay its filter over the whole frame:
// on the end of the command buffer the game fills each frame with its image effects. (From K-3PS-C 3.0.0's EyepieceImage.cs.)
internal static partial class VanillaGoggles
{
    private static readonly int FrameId = Shader.PropertyToID("_KNvgsVanillaFrame"), PictureId = Shader.PropertyToID("_KNvgsVanillaPicture");
    private static readonly int LightId = Shader.PropertyToID("_KNvgsVanillaLight"), LightAId = Shader.PropertyToID("_KNvgsVanillaLightA"), LightBId = Shader.PropertyToID("_KNvgsVanillaLightB");
    private static readonly int NightVisionId = Shader.PropertyToID("_NightVision"), GlowId = Shader.PropertyToID("_Glow"), DirectionId = Shader.PropertyToID("_Direction"), ModeId = Shader.PropertyToID("_Mode");
    private static readonly int NightVisionOnId = Shader.PropertyToID("_NightVisionOn");

    private static Material? _binocular, _glow, _meshRead;
    private static AssetBundleCreateRequest? _bundle;
    private static bool _bundleFailed, _broken, _direct;
    private static IntPtr _nightEffects, _otherEffects;   // the main camera's image effects that hold the night vision; others

    private static bool _saidLaid, _saidKeptOut, _saidIrFrame, _saidIrSight, _saidSight, _saidHeat;   // (log lines met every frame)
    private static bool ImageReady => _binocular != null && !_broken && GamePatches.Ran[(int)GamePatches.Id.ImageEffects];

    // The shaders beside the mod's DLL, read without holding the game up.
    private static bool LoadShaders()
    {
        if (_binocular != null)
            return true;
        if (_bundleFailed)
            return false;
        if (_bundle == null)
        {
            string path = Path.Combine(Path.GetDirectoryName(typeof(VanillaGoggles).Assembly.Location) ?? "", "knvgsvanilla.bundle");
            if (!File.Exists(path))
            {
                _bundleFailed = true;
                Plugin.Log?.LogWarning("Goggles: knvgsvanilla.bundle is not beside the mod's DLL; the night vision stays the game's own.");
                return false;
            }
            _bundle = AssetBundle.LoadFromFileAsync(path);
            return false;
        }
        if (!_bundle.isDone)
            return false;
        AssetBundle? bundle = _bundle.assetBundle;
        Il2CppReferenceArray<UnityEngine.Object>? loaded = bundle != null ? bundle.LoadAllAssets(Il2CppType.Of<Shader>()) : null;
        Material? Of(string name)
        {
            if (loaded != null)
            {
                foreach (UnityEngine.Object asset in loaded)
                {
                    if (asset != null && asset.name == name && asset.TryCast<Shader>() is Shader shader && shader.isSupported)
                        return new Material(shader) { name = name, hideFlags = HideFlags.DontSave };
                }
            }
            Plugin.Log?.LogWarning($"Goggles: the shader {name} is missing or does not run here.");
            return null;
        }
        _glow = Of("KNvgsVanilla/Glow");
        _meshRead = Of("KNvgsVanilla/MeshRead");
        _housing = Of("KNvgsVanilla/Housing");
        _lensMapMaterial = Of("KNvgsVanilla/LensMask");
        _maskLightMaterial = Of("KNvgsVanilla/MaskLight");
        _tube = Of("KNvgsVanilla/IrAdd");
        _irLight = Of("KNvgsVanilla/IrLight");
        _laser = Of("KNvgsVanilla/Laser");
        _thermalScreen = Of("KNvgsVanilla/ThermalScreen");
        _defocus = Of("KNvgsVanilla/Defocus");   // (without it, no near blur)
        Material? binocular = Of("KNvgsVanilla/Binocular");
        if (binocular == null || _tube == null || _irLight == null || _laser == null || _thermalScreen == null || _glow == null || _meshRead == null || _housing == null || _lensMapMaterial == null || _maskLightMaterial == null)
        {
            _bundleFailed = true;
            return false;
        }
        Mesh card = new() { name = "K-NVGs-for-Vanilla lens card", hideFlags = HideFlags.DontSave };
        card.vertices = new Il2CppStructArray<Vector3>(new[] { new Vector3(-1f, -1f, 0f), new Vector3(1f, -1f, 0f), new Vector3(1f, 1f, 0f), new Vector3(-1f, 1f, 0f) });
        card.triangles = new Il2CppStructArray<int>(new[] { 0, 1, 2, 0, 2, 3 });
        _card = card;
        _binocular = binocular;
        _binocular.SetFloat(ModeId, 1f);
        _binocular.SetTexture(Shader.PropertyToID("_Fused"), Texture2D.blackTexture);
        Plugin.Log?.LogInfo("Goggles: the shaders are loaded.");
        return true;
    }

    private static void ReleaseTargets()
    {
        for (int side = 0; side < 2; side++)
        {
            Drop(ref _lensMaps[side]);
            Drop(ref _glassMaps[side]);
            Drop(ref _housings[side]);
            _lensTargets[side] = null;
        }
        ReleaseNear();
        Drop(ref _maskLight);
        _housingLooks.Clear();
    }

    // The game's image effects of one camera, just put into their command buffer (before the camera renders, its projection
    // already as it is drawn with).
    internal static void ImageEffectsPostfix(GameEffects __instance)
    {
        GamePatches.Ran[(int)GamePatches.Id.ImageEffects] = true;
        if (_body is null && !FilterOff && !_shadersPlain || __instance.Pointer == _otherEffects)
            return;
        FeatureContext context = __instance._featureContext;
        Camera camera = context.Camera;
        if (!Il2.Same(camera, GameCamera))
            return;
        if (__instance.Pointer != _nightEffects)
        {
            if (!__instance._effectsByType.ContainsKey(Il2CppType.Of<GameNightVision>()))
            {
                _otherEffects = __instance.Pointer;
                return;
            }
            _nightEffects = __instance.Pointer;
        }
        try
        {
            KeepShadersPlain(FilterOff);
            AdjustMount();
            _direct = PlaceGoggles(camera);
            if (_direct)
                Compose(__instance, context, camera);
        }
        catch (Exception e)
        {
            // The game's own filter from here on, rather than a broken picture every frame.
            _broken = true;
            Plugin.Log?.LogError($"Goggles: drawing them failed; the night vision is the game's own from now on: {e}");
        }
    }

    // With the night vision on the game's shaders light every surface more, over the whole frame. Off while the lenses show it.
    private static bool _shadersPlain;

    private static void KeepShadersPlain(bool hold)
    {
        GameNightVision? effect = hold || _shadersPlain ? Filter()?._nightVisionEffect : null;
        CommandBuffer? setup = effect?._setupCommandBuffer;
        bool plain = hold && setup != null && effect!.IsEnabled;
        if (plain)
        {
            // (Each frame: the game writes it anew whenever its night vision is switched.)
            setup!.Clear();
            setup.SetGlobalFloat(NightVisionOnId, 0f);
        }
        else if (_shadersPlain && setup != null)
            effect!.RebuildSetupCommandBuffer();
        _shadersPlain = plain;
    }

    private static void Compose(GameEffects effects, FeatureContext context, Camera camera)
    {
        InjectionPoint point = effects._injectionPoint;
        RenderTextureDescriptor size = context.GetActiveTargetDescriptor(point);
        size.depthBufferBits = 0;
        size.msaaSamples = 1;
        (_outWidth, _outHeight) = (size.width, size.height);
        PrepareEyes(camera);
        // With an effect of the game's before ours the frame is where they leave it; with none, where they would find it.
        RenderTargetIdentifier target = effects.HasEnabledEffects ? context.GetCameraTarget(point) : context.GetCurrentActive(point);
        CommandBuffer buffer = effects._commandBuffer;
        buffer.BeginSample("K-NVGs-for-Vanilla");
        RenderTargetIdentifier frame = new(FrameId), picture = new(PictureId);
        buffer.GetTemporaryRT(FrameId, size, FilterMode.Bilinear);
        buffer.Blit(target, frame);
        // (Sealed against the face, the thermal goggles' housing has a light of its own: DrawHousing.)
        if (_thermalNow)
            _binocular!.SetTexture(MaskLightId, Texture2D.whiteTexture);
        else
            MeasureLight(buffer, frame);
        Material? filter = Active && !_device.Thermal ? Filter()?._nightVisionEffect?._material : null;
        int pictureId = PictureId;
        bool shown = filter != null, glow = EyepieceGlow && shown;
        if (shown)
        {
            filter!.EnableKeyword(GameNightVision.NightVisionNoiseKeyword);
            buffer.GetTemporaryRT(PictureId, size, FilterMode.Bilinear);
            // The light that reaches the tube first, then the objective's blur, then the tube.
            bool dimmed = SightDimmed(buffer, frame, size, camera, out RenderTargetIdentifier reaching);
            bool beams = WithBeams(buffer, ref reaching, size, camera);   // the infrared lasers and lights
            bool blurred = NearBlurred(buffer, reaching, size, camera, out RenderTargetIdentifier seen, out Pic cover);
            buffer.Blit(seen, picture, filter);
            if (blurred)
            {
                RenderTargetIdentifier eased = new(EasedId);
                buffer.GetTemporaryRT(EasedId, size, FilterMode.Bilinear);
                Draw(picture, size.width, size.height, eased, GrainPass);
                buffer.ReleaseTemporaryRT(PictureId);
                picture = eased;
                pictureId = EasedId;
                NearDone(buffer, cover);
            }
            if (beams)
                buffer.ReleaseTemporaryRT(WithBeamsId);
            if (dimmed)
                buffer.ReleaseTemporaryRT(DimmedId);
            buffer.SetGlobalTexture(NightVisionId, picture);
        }
        else if (_thermalNow)
            ComposeHeat(buffer, frame, size, camera);
        else
            buffer.SetGlobalTexture(NightVisionId, new RenderTargetIdentifier(Texture2D.blackTexture));
        if (glow)
            Glow(buffer, frame, size);
        else
            buffer.SetGlobalTexture(GlowId, new RenderTargetIdentifier(Texture2D.blackTexture));
        buffer.Blit(frame, target, _binocular, 0);
        if (glow)
            buffer.ReleaseTemporaryRT(LightAId);
        if (shown || _thermalNow)
            buffer.ReleaseTemporaryRT(pictureId);
        buffer.ReleaseTemporaryRT(FrameId);
        buffer.EndSample("K-NVGs-for-Vanilla");
        if (Il2.First(ref _saidLaid))
            Il2.Once($"Goggles: laid into the frame at {point}, {size.graphicsFormat}.");
    }

    // The lenses' light alone, spread wide and soft.
    private static void Glow(CommandBuffer buffer, RenderTargetIdentifier frame, RenderTextureDescriptor size)
    {
        _glow!.CopyPropertiesFromMaterial(_binocular);
        int width = Mathf.Max(size.width / 4, 1), height = Mathf.Max(size.height / 4, 1), half = Mathf.Max(width / 2, 1), low = Mathf.Max(height / 2, 1);
        RenderTargetIdentifier light = new(LightId), a = new(LightAId), b = new(LightBId);
        buffer.GetTemporaryRT(LightId, width, height, 0, FilterMode.Bilinear, RenderTextureFormat.ARGBHalf);
        buffer.GetTemporaryRT(LightAId, half, low, 0, FilterMode.Bilinear, RenderTextureFormat.ARGBHalf);
        buffer.GetTemporaryRT(LightBId, half, low, 0, FilterMode.Bilinear, RenderTextureFormat.ARGBHalf);
        buffer.Blit(frame, light, _glow, 0);
        buffer.Blit(light, a);
        buffer.ReleaseTemporaryRT(LightId);
        for (int i = 0; i < 2; i++)
        {
            buffer.SetGlobalVector(DirectionId, new Vector4(1f, 0f, 0f, 0f));
            buffer.Blit(a, b, _glow, 1);
            buffer.SetGlobalVector(DirectionId, new Vector4(0f, 1f, 0f, 0f));
            buffer.Blit(b, a, _glow, 1);
        }
        buffer.ReleaseTemporaryRT(LightBId);
        buffer.SetGlobalTexture(GlowId, a);
    }

    // The game's filter over the whole frame, and its goggles' mask, left out on the main camera while the lenses show it.
    internal static bool FilterPrefix(GameNightVision __instance, ref RenderResult __result)
    {
        GamePatches.Ran[(int)GamePatches.Id.NightFilter] = true;
        if (!FilterOff || _broken || !Il2.Same(__instance._camera, GameCamera))
            return true;
        __result = RenderResult.Skip;
        return false;
    }

    internal static bool MaskPrefix(RenderStackStructure.ImageEffects.TextureMaskStructure.TextureMask __instance, ref RenderResult __result)
    {
        GamePatches.Ran[(int)GamePatches.Id.NightMask] = true;
        // (One mask for both kinds of goggles: left out for the kind that is on.)
        bool night = FilterOff && Filter() is { On: true } filter && Il2.Same(__instance, filter._textureMaskEffect);
        bool thermal = !night && HeatOff && HeatFilter() is { On: true } heat && Il2.Same(__instance, heat._textureMaskEffect);
        if (!night && !thermal || _broken || !Il2.Same(__instance._camera, GameCamera))
            return true;
        __result = RenderResult.Skip;
        return false;
    }
}
