using System;
using RenderStackStructure.DLSS;
using UnityEngine;
using UnityEngine.Rendering;

namespace KNvgsVanilla;

// The heat without trails under DLSS (the user's, 2026-12-24). SPT 5.0.0's DLSS (310.9) keeps, in a picture as flat as the
// heat, what stood before the background for some five frames after it has gone, though its motion is right: made again
// offline with the game's own library. So right after the main camera's DLSS, while the goggles' picture is the heat, what
// it made is held to this frame's own picture, only where something nearer stood a moment ago and has left
// (NvgThermalScreen.shader, 13 and 14). DLSS itself, its history and everything else on the frame are as they were.
internal static partial class VanillaGoggles
{
    private const int GonePass = 13, GoneMendPass = 14;
    private const float GoneFrames = 8f;                  // how long after it has left
    private static readonly int GoneId = Shader.PropertyToID("_Gone"), GoneWasId = Shader.PropertyToID("_GoneWas"), GoneInputId = Shader.PropertyToID("_GoneInput"),
        GoneJitterId = Shader.PropertyToID("_GoneJitter"), GoneMadeId = Shader.PropertyToID("_KNvgsVanillaGoneMade");
    private static readonly RenderTexture?[] _gone = new RenderTexture?[2];
    private static int _goneAt, _goneFrame = -10;
    private static bool _mainUpscale;                     // the main camera's DLSS is being recorded

    internal static void UpscalePrefix(DlssUpscaler __instance)
    {
        GamePatches.Ran[(int)GamePatches.Id.Upscale] = true;
        _mainUpscale = _thermalNow && Il2.Same(__instance._camera, GameCamera);
    }

    internal static void UpscalePostfix() => _mainUpscale = false;

    // The upscaling itself, just put into the buffer. The jitter it is given is how far this frame's picture is moved, in
    // the small picture's pixels.
    internal static void EvaluatePostfix(DlssRenderer __instance, CommandBuffer commandBuffer, Vector2 jitter)
    {
        GamePatches.Ran[(int)GamePatches.Id.UpscaleMade] = true;
        if (!_mainUpscale || _thermalScreen == null || commandBuffer == null)
            return;
        RenderTexture? input = __instance._source, made = __instance._destination;
        if (input == null || made == null)
            return;
        bool there = _goneFrame == Time.frameCount - 1;
        for (int i = 0; i < 2; i++)
        {
            RenderTexture? have = _gone[i];
            if (have != null && have.width == input.width && have.height == input.height)
                continue;
            Drop(ref _gone[i]);
            RenderTexture fresh = new RenderTexture(input.width, input.height, 0, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear)
            {
                name = "K-NVGs-for-Vanilla T-7 gone", filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.DontSave,
            };
            fresh.Create();
            _gone[i] = fresh;
            there = false;
        }
        RenderTargetIdentifier was = new RenderTargetIdentifier(_gone[_goneAt]);
        _goneAt = 1 - _goneAt;
        RenderTargetIdentifier now = new RenderTargetIdentifier(_gone[_goneAt]), small = new RenderTargetIdentifier(input), large = new RenderTargetIdentifier(made),
            copy = new RenderTargetIdentifier(GoneMadeId);
        commandBuffer.SetGlobalVector(GoneId, new Vector4(there ? 1f : 0f, 1f / GoneFrames, 0f, 0f));
        commandBuffer.SetGlobalTexture(GoneWasId, was);
        commandBuffer.Blit(small, now, _thermalScreen, GonePass);
        commandBuffer.SetGlobalTexture(GoneWasId, now);
        commandBuffer.SetGlobalTexture(GoneInputId, small);
        commandBuffer.SetGlobalVector(GoneJitterId, new Vector4(jitter.x, jitter.y, 0f, 0f));
        commandBuffer.GetTemporaryRT(GoneMadeId, made.width, made.height, 0, FilterMode.Point, made.format, RenderTextureReadWrite.Linear);
        commandBuffer.Blit(large, copy);
        commandBuffer.Blit(copy, large, _thermalScreen, GoneMendPass);
        commandBuffer.ReleaseTemporaryRT(GoneMadeId);
        commandBuffer.SetRenderTarget(large);
        _goneFrame = Time.frameCount;
        Il2.Once("Goggles: what DLSS keeps of things that have gone is taken out of the heat.");
        if (_goneNotes < 4 && there && Time.unscaledTime >= _goneNoteAt)
        {
            _goneNotes++;
            _goneNoteAt = Time.unscaledTime + 20f;
            Texture? depth = Shader.GetGlobalTexture("_CameraDepthTexture");
            Plugin.Log?.LogInfo($"Trails: {input.width}x{input.height} {input.format} made {made.width}x{made.height} {made.format}, jitter {jitter.x:0.00}, {jitter.y:0.00}, depth {(depth != null ? depth.width + "x" + depth.height : "not to be seen from here")}.");
        }
    }

    private static int _goneNotes;
    private static float _goneNoteAt;

    private static void ReleaseTrails()
    {
        _mainUpscale = false;
        _goneFrame = -10;
        Drop(ref _gone[0]);
        Drop(ref _gone[1]);
    }
}
