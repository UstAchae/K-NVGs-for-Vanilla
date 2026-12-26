using System;
using System.Collections.Generic;
using EFT;
using EFT.CameraControl;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;
using UnityEngine.Rendering;

namespace KNvgsVanilla;

// A magnified sight's own picture as the goggles see it through the sight: the game's night-vision switch off in it, as in the
// frame, and the infrared lasers and lights laid into it after its own effects, so that its bloom does not spread them.
// (From K-3PS-C 3.0.0's EyepieceSight.cs.)
internal static partial class VanillaGoggles
{
    private static readonly int SightWithId = Shader.PropertyToID("_KNvgsVanillaSightWith"), SightBeamsId = Shader.PropertyToID("_KNvgsVanillaSightBeams");

    private static CommandBuffer? _sightLay;
    private static Camera? _sightOn;
    private static bool _sightFilled;
    // The sight's own copy of the game's filter, whose set-up turns the shaders' night-vision switch on for its camera.
    private static RenderStackStructure.ImageEffects.NightVisionStructure.NightVision? _sightPlain;

    private static RenderStackStructure.ImageEffects.NightVisionStructure.NightVision? SightEffect
    {
        get
        {
            ReadOptics();
            return _optics?._nightVisionController?._nightVisionEffect;
        }
    }

    private static OpticCameraManagerRs? _optics;
    private static Camera? _opticCamera;
    private static int _opticsFrame = -1;

    private static void ReadOptics()
    {
        if (_opticsFrame == Time.frameCount)
            return;
        _opticsFrame = Time.frameCount;
        _optics = CameraManager.Exist ? CameraManager.Instance?.OpticCameraManager?.TryCast<OpticCameraManagerRs>() : null;
        _opticCamera = _optics?.Camera;
    }

    private static bool IsSight(Camera camera)
    {
        ReadOptics();
        return _opticCamera != null && Il2.Same(camera, _opticCamera);
    }

    // The lens of the magnified sight at work.
    private static Renderer? LensNow
    {
        get
        {
            ReadOptics();
            return _opticCamera != null && _opticCamera.isActiveAndEnabled && _optics?.CurrentOpticSight is { } sight && sight != null ? sight.LensRenderer : null;
        }
    }

    private static void KeepSightPlain(bool hold)
    {
        var effect = hold ? SightEffect : null;
        // (A sight with night vision of its own keeps it.)
        if (effect is { IsEnabled: true })
            effect = null;
        if (_sightPlain != null && !Il2.Same(_sightPlain, effect))
        {
            if (_sightPlain._setupCommandBuffer != null)
                _sightPlain.RebuildSetupCommandBuffer();
            _sightPlain = null;
        }
        if (effect?._setupCommandBuffer is not { } setup)
            return;
        // (Each frame: the game writes it anew whenever its night vision is switched.)
        setup.Clear();
        setup.SetGlobalFloat(NightVisionOnId, 0f);
        _sightPlain = effect;
        Il2.Once("Goggles: the magnified sight's picture is drawn as with no night vision too.");
    }

    // Before the sight's camera culls, the gun and its lasers placed.
    private static void OnSightPreCull(Camera sight)
    {
        ClearSightPicture();
        ShowSightPoints();
        KeepSightPlain(FilterOff);
        // A sight with night vision of its own sees infrared itself: its picture is the game's altogether, lamps and lasers too.
        if (FilterOff && SightEffect is { IsEnabled: true })
        {
            GiveIrLightsBack(null);
            Il2.Once("Goggles: a sight with night vision of its own: its infrared left to the game.");
            return;
        }
        HoldIrLights(sight, FilterOff, Active && !_thermalNow && !_device.Thermal && _tube != null);
        if (!Active || _thermalNow || _device.Thermal || _tube == null)
            return;
        bool beams = _lasersFrame == Time.frameCount && LasersLit();
        bool lights = IrLightsFor(sight);
        if (!beams && !lights)
            return;
        int width = sight.pixelWidth, height = sight.pixelHeight;
        if (width < 1 || height < 1)
            return;
        AttachSight(sight);
        _sightFilled = true;
        Matrix4x4 view = sight.worldToCameraMatrix, steady = sight.nonJitteredProjectionMatrix, jittered = sight.projectionMatrix;
        RenderTargetIdentifier target = new(BuiltinRenderTextureType.CameraTarget);
        if (lights)
            FillIrLights(sight, width, height);
        CommandBuffer lay = _sightLay!;
        RenderTargetIdentifier with = new(SightWithId), picture = new(SightBeamsId);
        if (beams)
        {
            float near = sight.nearClipPlane, far = sight.farClipPlane;
            lay.GetTemporaryRT(SightBeamsId, width, height, 0, FilterMode.Bilinear, RenderTextureFormat.ARGBHalf);
            lay.SetRenderTarget(picture);
            lay.ClearRenderTarget(false, true, Color.clear);
            lay.SetGlobalVector(SightMetresId, new Vector4((far / near - 1f) / far, 1f / far, 0f, 0f));
            lay.SetGlobalVector(SightFrameId, new Vector4(1f / width, 1f / height, -0.5f * (jittered.m02 - steady.m02), -0.5f * (jittered.m12 - steady.m12)));
            lay.SetViewProjectionMatrices(view, steady);
            DrawLasers(lay, sight, steady, width, height, SightWhite);
            lay.SetViewProjectionMatrices(view, jittered);
            HideSightPoints();
        }
        lay.GetTemporaryRT(SightWithId, width, height, 0, FilterMode.Bilinear, RenderTextureFormat.ARGBHalf);
        lay.SetGlobalTexture(BeamsId, beams ? picture : new RenderTargetIdentifier(Texture2D.blackTexture));
        lay.SetGlobalTexture(IrLitId, lights ? IrLayerNow : new RenderTargetIdentifier(Texture2D.blackTexture));
        lay.Blit(target, with, _tube, BeamsAddPass);
        lay.Blit(with, target);
        lay.ReleaseTemporaryRT(SightWithId);
        if (beams)
            lay.ReleaseTemporaryRT(SightBeamsId);
        if (Il2.First(ref _saidSight))
            Il2.Once($"Goggles: laid into the magnified sight's picture ({width}x{height}): {(beams ? "lasers" : "no lasers")}, {(lights ? "infrared lights" : "no infrared lights")}.");
    }

    private static void AttachSight(Camera sight)
    {
        _sightLay ??= new CommandBuffer { name = "K-NVGs-for-Vanilla goggles' light in the sight" };
        if (_sightOn != null && Il2.Same(_sightOn, sight))
            return;
        DetachSight();
        sight.AddCommandBuffer(CameraEvent.AfterEverything, _sightLay);
        _sightOn = sight;
    }

    private static void DetachSight()
    {
        if (_sightOn != null)
        {
            _sightOn.RemoveCommandBuffer(CameraEvent.AfterEverything, _sightLay);
        }
        _sightOn = null;
    }

    private static void ClearSightPicture()
    {
        if (!_sightFilled)
            return;
        _sightFilled = false;
        _sightLay!.Clear();
    }

    private static void ReleaseSightPicture()
    {
        KeepSightPlain(false);
        DetachSight();
        ClearSightPicture();
    }
}
