using System;
using System.Text.RegularExpressions;
using EFT;
using EFT.Animations;
using EFT.InventoryLogic;
using UnityEngine;
using UnityEngine.Rendering;

namespace KNvgsVanilla;

// A magnified sight looked through with the goggles down: its light leaves the eyepiece through its exit pupil (the
// objective's diameter over the magnification), and only what of that the goggles' objective takes in reaches the tube. So
// the sight's picture is as bright as the pupil's disc over the objective's own, all over its field: the higher the power, the
// dimmer, while the tube's noise, laid on after, stays as it was.
// Not a sight with night vision or thermal of its own: its eyepiece shows a screen, whose light has nothing to do with the
// objective or the power, and reaches the tube whole, as in the game's own picture (the user's comparison, 2026-12-25).
// (From K-3PS-C 3.0.0's EyepieceScope.cs. The blur of what is near keeps the sight's picture sharp by itself,
// GogglesDefocus.cs.)
internal static partial class VanillaGoggles
{
    private const int ScreenLightPass = 3;
    private const float DefaultScopeObjective = 0.032f;  // a sight's objective when its name gives none (m)
    // "..._4_16x56" 56 mm; the PSO-1's "4\u00d724"; the Advance Dual Optic's "3_9x_42".
    private static readonly Regex ObjectiveInName = new(@"\d+(?:[.,]\d+)?[x\u00d7]_?(\d+)", RegexOptions.Compiled);
    private static readonly int DimmedId = Shader.PropertyToID("_KNvgsVanillaDimmed");

    // The sight last looked through: read from its item once, not each frame.
    private static IntPtr _sightOf;
    private static int _sightScope;
    private static float _sightObjective, _sightLeast, _sightMost, _sightWidest;   // (m, powers, degrees at the least power; 0: not a smooth one)
    private static float _sightNoted;

    // The frame as its light reaches the tube, in DimmedId (to be let go of by the caller); false when it is the frame itself.
    private static bool SightDimmed(CommandBuffer buffer, RenderTargetIdentifier frame, RenderTextureDescriptor size, Camera camera, out RenderTargetIdentifier reaching)
    {
        reaching = frame;
        if (_tube == null || LensNow is not { } lens || lens == null || !lens.enabled || !lens.gameObject.activeInHierarchy)
            return false;
        if (BareScreenNow)
        {
            // Looked at itself, all its light reaches the tube, which is white with it many times over: not taken past white,
            // or the near blur would spread it far past the screen.
            Il2.Once("Goggles: a bare screen in the goggles: blurred as near as it is, its light held at the tube's white.");
            LayOnLens(buffer, frame, size, camera, lens, 1.2f / FilterGain / 3f, ScreenLightPass, out reaching);
            return true;
        }
        if (SightHasScreen)
        {
            Il2.Once("Goggles: a sight with a screen of its own in the goggles: all of its light reaches the tube.");
            return false;
        }
        Player? player = _player;
        if (player == null || CurrentSight(player.ProceduralWeaponAnimation) is not { IsOptic: true } scope || scope.Mod is not { } mod)
            return false;
        float power = SightPower(mod, _opticCamera!.fieldOfView), pupil = _sightObjective / power;
        float light = Mathf.Min(1f, pupil * pupil / (DefocusAperture * DefocusAperture));
        if (Mathf.Abs(power - _sightNoted) > 0.5f)
        {
            _sightNoted = power;
            Il2.Once($"Goggles: {mod.Item.Template._name} at {power:0.0}x, objective {_sightObjective * 1000f:0} mm: {light * 100f:0.0}% of its light reaches the tube.");
        }
        if (light > 0.999f)
            return false;
        LayOnLens(buffer, frame, size, camera, lens, light, SightLightPass, out reaching);
        return true;
    }

    // The sight aimed through, or null: the game's own CurrentScope throws with nothing in hand.
    private static ProceduralWeaponAnimation.SightNBone? CurrentSight(ProceduralWeaponAnimation? animation)
    {
        if (animation?.ScopeAimTransforms is not { Count: > 0 } sights)
            return null;
        int index = animation.AimIndex;
        return index >= 0 && index < sights.Count ? animation.CurrentScope : null;
    }

    private static bool SightHasScreen => SightEffect is { IsEnabled: true } || _optics?._thermalVisionController is { On: true };

    private const string Ultima = "606f2696f2cb2e02a42aceb1", Echo1 = "6478641c19d732620e045e17";
    private static IntPtr _screenAsked;
    private static bool _screenAimed;

    // Whether the sight's lens is a bare screen, looked at where it is, and not an eyepiece with its picture at infinity: the MP-155
    // Ultima's (by the game's own word while it is not aimed through) and the SIG Echo1.
    private static bool BareScreenNow
    {
        get
        {
            ReadOptics();
            if (_optics is { _isScreenMode: true })
                return true;
            if (CurrentSight(_player?.ProceduralWeaponAnimation)?.Mod is not { } mod)
                return false;
            if (mod.Pointer != _screenAsked)
            {
                _screenAsked = mod.Pointer;
                _screenAimed = mod.Item.TemplateId.ToString() is Ultima or Echo1;
            }
            return _screenAimed;
        }
    }

    private static void LayOnLens(CommandBuffer buffer, RenderTargetIdentifier frame, RenderTextureDescriptor size, Camera camera, Renderer lens, float light, int pass, out RenderTargetIdentifier reaching)
    {
        Matrix4x4 steady = camera.nonJitteredProjectionMatrix, jittered = camera.projectionMatrix;
        float near = camera.nearClipPlane, far = camera.farClipPlane;
        reaching = new RenderTargetIdentifier(DimmedId);
        buffer.GetTemporaryRT(DimmedId, size, FilterMode.Bilinear);
        buffer.Blit(frame, reaching);
        buffer.SetGlobalFloat(SightLightId, light);
        buffer.SetGlobalVector(SightFrameId, new Vector4(1f / size.width, 1f / size.height, -0.5f * (jittered.m02 - steady.m02), -0.5f * (jittered.m12 - steady.m12)));
        // (The depth reversed, as on every machine this game runs on.)
        buffer.SetGlobalVector(SightMetresId, new Vector4((far / near - 1f) / far, 1f / far, 0f, 0f));
        buffer.SetRenderTarget(reaching);
        buffer.SetViewProjectionMatrices(camera.worldToCameraMatrix, steady);
        buffer.DrawRenderer(lens, _tube, 0, pass);
        buffer.SetViewProjectionMatrices(camera.worldToCameraMatrix, jittered);
    }

    // The sight's power now. A smooth one's by its camera's field, the widest at the least power (the game's own figure is
    // one end of it only); any other's from the game's table, by the mode it is in.
    private static float SightPower(SightComponent mod, float field)
    {
        if (mod.Pointer != _sightOf || mod.SelectedScope != _sightScope)
        {
            _sightOf = mod.Pointer;
            _sightScope = mod.SelectedScope;
            _sightNoted = 0f;
            _sightWidest = 0f;
            ItemTemplate template = mod.Item.Template;
            // (Of this scope of the sight's alone: the iron sight or red dot on top of it is another, at 1x.)
            if (template.TryCast<SightModTemplate>() is { IsAdjustableOptic: true } smooth && smooth.Zooms is { } zooms && _sightScope >= 0 && _sightScope < zooms.Length && zooms[_sightScope] is { Length: > 0 } powers)
            {
                _sightLeast = _sightMost = powers[0];
                for (int i = 1; i < powers.Length; i++)
                {
                    _sightLeast = Mathf.Min(_sightLeast, powers[i]);
                    _sightMost = Mathf.Max(_sightMost, powers[i]);
                }
                _sightLeast = Mathf.Max(_sightLeast, 1f);
                _sightWidest = smooth.MinMaxFov.x;
            }
            _sightObjective = DefaultScopeObjective;
            MatchCollection found = ObjectiveInName.Matches(template._name ?? "");
            if (found.Count > 0 && float.TryParse(found[found.Count - 1].Groups[1].Value, out float mm) && mm >= 15f && mm <= 80f)
                _sightObjective = mm / 1000f;
        }
        if (_sightWidest > 0.01f && field > 0.01f && _sightMost > _sightLeast + 0.01f)
            return Mathf.Clamp(_sightLeast * Mathf.Tan(_sightWidest * 0.5f * Mathf.Deg2Rad) / Mathf.Tan(field * 0.5f * Mathf.Deg2Rad), _sightLeast, _sightMost);
        return Mathf.Max(mod.GetCurrentOpticZoom(), 1f);
    }
}
