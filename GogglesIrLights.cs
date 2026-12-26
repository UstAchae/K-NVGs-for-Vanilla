using System;
using System.Collections.Generic;
using EFT.Visual;
using UnityEngine;
using UnityEngine.Rendering;

namespace KNvgsVanilla;

// Infrared lights (a laser device's lamp), seen through the tubes alone. The game lights them for a whole camera's picture
// while its night vision is on; here the frame is what the naked eye sees, so each is kept out of it and drawn into a layer of
// its own (NvgIrLight.shader), as the game's deferred pass would light the same surfaces, which is added to the light the
// tubes are given. Kept out by a blank cookie and next to no colour, not by turning it off: so the game still draws its
// shadow map, which the layer is drawn from right after. A light whose shadow map the game did not draw is drawn into the
// layer without a shadow once the lighting is done (told on the graphics card itself, _IrDone).
// A magnified sight's picture has them the same way, laid in after its own effects (GogglesSight.cs).
// A tube sees infrared as well as any light, so a lamp counts by its whole strength, not as the pure red the game gives it.
// (From K-3PS-C 3.0.0's EyepieceIrLights.cs.)
internal static partial class VanillaGoggles
{
    private const int MaxIrLights = 16, IrDonePass = 7, IrHoldPass = 3;
    private const float IrColorLeft = 1f / 4096f, IrHeld = 0.1f;   // what is left in the frame; how much of this frame's layer goes into the held one

    private sealed class IrLamp
    {
        internal IkLight Source = null!;
        internal Light Light = null!;
        internal Texture? Cookie;
        internal Color Color;
        internal float Power;
        internal bool Held, Lit;          // taken from the frame of the camera drawn now; and to be drawn into its layer
        internal bool Shadowed;           // its buffer is on it
        internal CommandBuffer? AfterShadow;
        internal MaterialPropertyBlock Block = null!;
    }

    private static readonly List<IrLamp> _irLamps = new();
    private static Camera? _irFor;
    private static bool _irAnyLit;
    private static Material? _irLight, _irHard, _irSoft;
    private static Texture2D? _irBlank, _irFalloff, _irRound;
    private static RenderTexture? _irDone, _irLayer, _irSightLayer;
    private static readonly RenderTexture?[] _irHistory = new RenderTexture?[2];
    private static int _irHistoryAt, _irHistoryFrame = -10;
    private static CommandBuffer? _irClear, _irMain, _irSight;
    private static Camera? _irMainOn, _irSightOn;

    private static readonly int IrClipToWorldId = Shader.PropertyToID("_IrClipToWorld"), IrScreenId = Shader.PropertyToID("_IrScreen"), IrCameraId = Shader.PropertyToID("_IrCamera"), IrForwardId = Shader.PropertyToID("_IrForward");
    private static readonly int IrLightPosId = Shader.PropertyToID("_IrLightPos"), IrLightColorId = Shader.PropertyToID("_IrLightColor"), IrWorldToLightId = Shader.PropertyToID("_IrWorldToLight"), IrSpotId = Shader.PropertyToID("_IrSpot");
    private static readonly int IrCookieId = Shader.PropertyToID("_IrCookie"), IrFalloffId = Shader.PropertyToID("_IrFalloff"), IrShadowMapId = Shader.PropertyToID("_IrShadowMap"), IrDoneId = Shader.PropertyToID("_IrDone");
    private static readonly int IrHistoryId = Shader.PropertyToID("_IrHistory"), IrJitterId = Shader.PropertyToID("_IrJitter");

    private static RenderTargetIdentifier IrLayerNow => new(_irFor is not null && Il2.Same(_irFor, _irSightOn) ? _irSightLayer : _irLayer);

    internal static void IrLightOnPostfix(IkLight __instance)
    {
        GamePatches.Ran[(int)GamePatches.Id.IrLightOn] = true;
        foreach (IrLamp lamp in _irLamps)
            if (Il2.Same(lamp.Source, __instance))
                return;
        _irLamps.Add(new IrLamp { Source = __instance });
    }

    internal static void IrLightOffPrefix(IkLight __instance)
    {
        GamePatches.Ran[(int)GamePatches.Id.IrLightOff] = true;
        for (int i = _irLamps.Count - 1; i >= 0; i--)
        {
            if (!Il2.Same(_irLamps[i].Source, __instance))
                continue;
            Forget(_irLamps[i]);
            _irLamps.RemoveAt(i);
        }
    }

    // The game's own say, as each camera culls: not for the camera they are held for.
    internal static bool IrLightPrefix(Camera __0)
    {
        GamePatches.Ran[(int)GamePatches.Id.IrLight] = true;
        return _irFor is null || !Il2.Same(_irFor, __0);
    }

    private static void Forget(IrLamp lamp)
    {
        GiveBack(lamp);
        if (lamp.Shadowed && lamp.Light != null)
            lamp.Light.RemoveCommandBuffer(LightEvent.AfterShadowMap, lamp.AfterShadow);
        lamp.Shadowed = false;
    }

    private static void GiveBack(IrLamp lamp)
    {
        if (!lamp.Held)
            return;
        lamp.Held = lamp.Lit = false;
        if (lamp.Light == null)
            return;
        lamp.Light.cookie = lamp.Cookie;
        lamp.Light.color = lamp.Color;
        lamp.AfterShadow?.Clear();
    }

    // Before a camera culls: the lamps out of its picture, and (`draw`) into the tubes'.
    private static void HoldIrLights(Camera camera, bool hold, bool draw)
    {
        GiveIrLightsBack(null);
        if (!hold || _irLamps.Count == 0)
            return;
        // (Drawn from the deferred lighting's own buffers.)
        draw &= _irLight != null && camera.actualRenderingPath == RenderingPath.DeferredShading;
        _irFor = camera;
        for (int i = _irLamps.Count - 1; i >= 0; i--)
        {
            IrLamp lamp = _irLamps[i];
            if (lamp.Source == null)
            {
                _irLamps.RemoveAt(i);
                continue;
            }
            if (lamp.Light == null)
            {
                Light? light = lamp.Source.Light;
                if (light == null)
                    continue;
                lamp.Light = light;
                lamp.Cookie = light.cookie;
                lamp.Color = light.color;
                lamp.Power = lamp.Source._prevIntensity;
                lamp.Block = new MaterialPropertyBlock();
                Il2.Once($"Goggles: an infrared light, {light.name}: strength {lamp.Power:0.00}, reach {light.range:0} m, {light.spotAngle:0} degrees, shadows {light.shadows}, cookie {(lamp.Cookie != null ? lamp.Cookie.name : "none")}.");
            }
            lamp.Held = true;
            lamp.Lit = draw && lamp.Power > 0f && lamp.Light.isActiveAndEnabled;
            lamp.Light.intensity = lamp.Lit ? lamp.Power : 0f;
            if (lamp.Source.FlareLight is { } flare && flare != null)
                flare.SetAlpha(-1f);
            if (!lamp.Lit)
                continue;
            _irAnyLit = true;
            lamp.Light.cookie = Blank();
            lamp.Light.color = new Color(lamp.Color.r * IrColorLeft, lamp.Color.g * IrColorLeft, lamp.Color.b * IrColorLeft, lamp.Color.a);
            // (On the light before the camera culls: one put on later is not run that frame.)
            if (!lamp.Shadowed && lamp.Light.shadows != LightShadows.None && QualitySettings.shadows != ShadowQuality.Disable)
            {
                lamp.AfterShadow ??= new CommandBuffer { name = "K-NVGs-for-Vanilla NVG infrared light after its shadow" };
                lamp.Light.AddCommandBuffer(LightEvent.AfterShadowMap, lamp.AfterShadow);
                lamp.Shadowed = true;
            }
        }
        if (hold && _irLight != null && !draw)
            if (Il2.First(ref _saidKeptOut))
                Il2.Once($"Goggles: infrared lights kept out of a picture and not drawn for the tubes (camera {camera.name}, {camera.actualRenderingPath}).");
    }

    // Once the camera has drawn (or whichever they are held for).
    private static void GiveIrLightsBack(Camera? camera)
    {
        if (_irFor is null || camera is not null && !Il2.Same(_irFor, camera))
            return;
        foreach (IrLamp lamp in _irLamps)
            GiveBack(lamp);
        _irFor = null;
        _irAnyLit = false;
        _irMain?.Clear();
        _irSight?.Clear();
    }

    private static bool IrLightsFor(Camera camera) => _irAnyLit && _irFor is not null && Il2.Same(_irFor, camera);

    // The lamps held for this camera drawn into its layer, its projection as it draws with.
    private static void FillIrLights(Camera camera, int width, int height)
    {
        bool main = Il2.Same(camera, GameCamera);
        CommandBuffer after = AttachIr(camera, main);
        ref RenderTexture? layer = ref main ? ref _irLayer : ref _irSightLayer;
        if (layer == null || layer.width != width || layer.height != height)
        {
            Drop(ref layer);
            layer = IrTarget(width, height, main ? "K-NVGs-for-Vanilla NVG infrared light" : "K-NVGs-for-Vanilla infrared light in the sight");
        }
        if (_irDone == null)
        {
            _irDone = new RenderTexture(MaxIrLights, 1, 0, RenderTextureFormat.ARGB32) { name = "K-NVGs-for-Vanilla NVG infrared lights drawn", filterMode = FilterMode.Point, hideFlags = HideFlags.DontSave };
            _irDone.Create();
        }
        MakeIrResources();
        RenderTargetIdentifier into = new(layer), done = new(_irDone);
        // Now, before anything of this camera's may be drawn into them: the shadow maps may come before the lighting.
        RenderTexture? active = RenderTexture.active;
        _irClear ??= new CommandBuffer { name = "K-NVGs-for-Vanilla NVG infrared light cleared" };
        _irClear.Clear();
        _irClear.SetRenderTarget(done);
        _irClear.ClearRenderTarget(false, true, Color.clear);
        _irClear.SetRenderTarget(into);
        _irClear.ClearRenderTarget(false, true, Color.clear);
        Graphics.ExecuteCommandBuffer(_irClear);
        RenderTexture.active = active;

        Matrix4x4 back = (GL.GetGPUProjectionMatrix(camera.projectionMatrix, true) * camera.worldToCameraMatrix).inverse;
        Transform eye = camera.transform;
        Vector3 from = eye.position, ahead = eye.forward;
        Vector4 screen = new(width, height, 1f / width, 1f / height), place = new(from.x, from.y, from.z, 0f), look = new(ahead.x, ahead.y, ahead.z, 0f);
        after.Clear();
        SetIrFrame(after, back, screen, place, look);
        after.SetGlobalTexture(IrDoneId, done);
        after.SetRenderTarget(into);
        int which = 0, shadowed = 0;
        foreach (IrLamp lamp in _irLamps)
        {
            if (!lamp.Lit || which >= MaxIrLights || lamp.Light == null)
                continue;
            which++;
            SetIrLamp(lamp, 0f);
            if (lamp.Shadowed && lamp.Light.shadows != LightShadows.None)
            {
                shadowed++;
                CommandBuffer own = lamp.AfterShadow!;
                own.Clear();
                own.SetGlobalTexture(IrShadowMapId, new RenderTargetIdentifier(BuiltinRenderTextureType.CurrentActive));
                SetIrFrame(own, back, screen, place, look);
                own.SetRenderTarget(into);
                own.DrawProcedural(Matrix4x4.identity, lamp.Light.shadows == LightShadows.Soft && QualitySettings.shadows == ShadowQuality.All ? _irSoft : _irHard, 0, MeshTopology.Triangles, 3, 1, lamp.Block);
                own.SetRenderTarget(done);
                own.SetViewport(new Rect(which - 1, 0f, 1f, 1f));
                own.DrawProcedural(Matrix4x4.identity, _irLight, IrDonePass, MeshTopology.Triangles, 3);
                SetIrLamp(lamp, which);
            }
            after.DrawProcedural(Matrix4x4.identity, _irLight, 0, MeshTopology.Triangles, 3, 1, lamp.Block);
        }
        after.SetRenderTarget(new RenderTargetIdentifier(BuiltinRenderTextureType.CameraTarget));
        if (Il2.First(ref main ? ref _saidIrFrame : ref _saidIrSight))
            Il2.Once($"Goggles: {(which > 1 ? "infrared lights" : "an infrared light")} drawn for the tubes {(main ? "in the frame" : "in the magnified sight's picture")}, {width}x{height}, {(shadowed > 0 ? "after its shadow map" : "without a shadow")}.");
    }

    private static void SetIrFrame(CommandBuffer buffer, Matrix4x4 back, Vector4 screen, Vector4 place, Vector4 look)
    {
        buffer.SetGlobalMatrix(IrClipToWorldId, back);
        buffer.SetGlobalVector(IrScreenId, screen);
        buffer.SetGlobalVector(IrCameraId, place);
        buffer.SetGlobalVector(IrForwardId, look);
    }

    // (Copied into a buffer as each draw is recorded.)
    private static void SetIrLamp(IrLamp lamp, float which)
    {
        Light light = lamp.Light;
        Transform at = light.transform;
        Vector3 from = at.position;
        float reach = light.range, power = Mathf.Max(lamp.Color.r, Mathf.Max(lamp.Color.g, lamp.Color.b)) * lamp.Power;
        if (QualitySettings.activeColorSpace == ColorSpace.Linear && !GraphicsSettings.lightsUseLinearIntensity)
            power = Mathf.GammaToLinearSpace(power);
        MaterialPropertyBlock block = lamp.Block;
        block.SetVector(IrLightPosId, new Vector4(from.x, from.y, from.z, 1f / (reach * reach)));
        block.SetVector(IrLightColorId, new Vector4(power, power, power, 0f));
        block.SetMatrix(IrWorldToLightId, Matrix4x4.TRS(from, at.rotation, Vector3.one).inverse);
        block.SetVector(IrSpotId, new Vector4(1f / Mathf.Tan(light.spotAngle * 0.5f * Mathf.Deg2Rad), 1f - light.shadowStrength, which, 0f));
        block.SetTexture(IrCookieId, lamp.Cookie != null ? lamp.Cookie : _irRound);
        block.SetTexture(IrFalloffId, _irFalloff);
    }

    private static CommandBuffer AttachIr(Camera camera, bool main)
    {
        ref CommandBuffer? buffer = ref main ? ref _irMain : ref _irSight;
        ref Camera? on = ref main ? ref _irMainOn : ref _irSightOn;
        buffer ??= new CommandBuffer { name = main ? "K-NVGs-for-Vanilla NVG infrared lights" : "K-NVGs-for-Vanilla infrared lights in the sight" };
        if (on == null || !Il2.Same(on, camera))
        {
            if (on != null)
                on.RemoveCommandBuffer(CameraEvent.AfterLighting, buffer);
            camera.AddCommandBuffer(CameraEvent.AfterLighting, buffer);
            on = camera;
        }
        return buffer;
    }

    // The frame's layer held over frames, as the frame itself is: it is drawn from the jittered frame, but added after the upscale.
    private static RenderTargetIdentifier SteadyIr(CommandBuffer buffer, Camera camera)
    {
        int width = _irLayer!.width, height = _irLayer.height;
        for (int i = 0; i < 2; i++)
        {
            if (_irHistory[i] is { } held && held != null && held.width == width && held.height == height)
                continue;
            Drop(ref _irHistory[i]);
            _irHistory[i] = IrTarget(width, height, "K-NVGs-for-Vanilla NVG infrared light held");
            _irHistoryFrame = -10;
        }
        Matrix4x4 jittered = camera.projectionMatrix, steady = camera.nonJitteredProjectionMatrix;
        bool follow = _irHistoryFrame == Time.frameCount - 1;
        int last = _irHistoryAt, now = 1 - last;
        buffer.SetGlobalTexture(IrHistoryId, new RenderTargetIdentifier(_irHistory[last]));
        buffer.SetGlobalVector(IrJitterId, new Vector4((jittered.m02 - steady.m02) * 0.5f, (jittered.m12 - steady.m12) * 0.5f, follow ? 1f : 0f, IrHeld));
        RenderTargetIdentifier into = new(_irHistory[now]);
        buffer.Blit(new RenderTargetIdentifier(_irLayer), into, _irLight, IrHoldPass);
        _irHistoryAt = now;
        _irHistoryFrame = Time.frameCount;
        return into;
    }

    private static RenderTexture IrTarget(int width, int height, string name)
    {
        RenderTexture made = new(width, height, 0, RenderTextureFormat.ARGBHalf) { name = name, filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.DontSave };
        made.Create();
        return made;
    }

    // A cookie through which a spot light lights nothing.
    private static Texture2D Blank()
    {
        if (_irBlank == null)
        {
            _irBlank = new Texture2D(4, 4, TextureFormat.RGBA32, false) { name = "K-NVGs-for-Vanilla NVG blank cookie", wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.HideAndDontSave };
            _irBlank.SetPixels32(new Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<Color32>(16));
            _irBlank.Apply(false, true);
        }
        return _irBlank;
    }

    // As Unity's own deferred pass has them: a light's falling off by its distance (over the square of that by the square of its
    // reach), and a spot's round shape where it has no cookie.
    private static void MakeIrResources()
    {
        if (_irFalloff == null)
        {
            const int steps = 1024;
            Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<Color> row = new(steps);
            for (int i = 0; i < steps; i++)
            {
                float x = (i + 0.5f) / steps, light = Mathf.Clamp01((1f - x) * 5f) / (1f + 25f * x);
                row[i] = new Color(light, light, light, light);
            }
            _irFalloff = new Texture2D(steps, 1, TextureFormat.RGBAHalf, false, true) { name = "K-NVGs-for-Vanilla NVG falloff", wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.HideAndDontSave };
            _irFalloff.SetPixels(row);
            _irFalloff.Apply(false, true);
        }
        if (_irRound == null)
            _irRound = RoundCookie();
        if (_irHard == null || _irSoft == null)
        {
            _irHard = new Material(_irLight!) { name = "K-NVGs-for-Vanilla NVG infrared light, hard shadows", hideFlags = HideFlags.DontSave };
            _irHard.EnableKeyword("IR_SHADOWS");
            _irSoft = new Material(_irLight!) { name = "K-NVGs-for-Vanilla NVG infrared light, soft shadows", hideFlags = HideFlags.DontSave };
            _irSoft.EnableKeyword("IR_SOFT_SHADOWS");
        }
    }

    // Two discs of one size laid over each other, by how much they share: white in the middle, nothing at the edge.
    private static Texture2D RoundCookie()
    {
        const int size = 256;
        const float half = size * 0.5f;
        Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<Color32> pixels = new(size * size);
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float u = Mathf.Min(Mathf.Sqrt((x + 0.5f - half) * (x + 0.5f - half) + (y + 0.5f - half) * (y + 0.5f - half)) / half, 1f);
                byte share = (byte)(255f * Mathf.Clamp01(2f / Mathf.PI * (Mathf.Acos(u) - u * Mathf.Sqrt(1f - u * u))));
                pixels[y * size + x] = new Color32(share, share, share, share);
            }
        }
        Texture2D cookie = new(size, size, TextureFormat.RGBA32, false) { name = "K-NVGs-for-Vanilla round cookie", wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.HideAndDontSave };
        cookie.SetPixels32(pixels);
        cookie.Apply(false, true);
        return cookie;
    }

    private static void ReleaseIrLights()
    {
        GiveIrLightsBack(null);
        foreach (IrLamp lamp in _irLamps)
            Forget(lamp);
        if (_irMainOn != null && _irMain != null)
            _irMainOn.RemoveCommandBuffer(CameraEvent.AfterLighting, _irMain);
        if (_irSightOn != null && _irSight != null)
            _irSightOn.RemoveCommandBuffer(CameraEvent.AfterLighting, _irSight);
        _irMainOn = _irSightOn = null;
        Drop(ref _irLayer);
        Drop(ref _irSightLayer);
        Drop(ref _irDone);
        Drop(ref _irHistory[0]);
        Drop(ref _irHistory[1]);
    }
}
