using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using BeamInfo = RenderStackStructure.LaserBeamStructure.BeamInfo;

namespace KNvgsVanilla;

// The lasers with the goggles on. The frame is drawn with the game's _NightVisionOn at 0 throughout: a visible laser is in it at
// its own light, an infrared one not at all, nor seen by the bare eye. They are drawn into a picture of their own, by the game's
// own formula and numbers for its night vision (NvgLaser.shader), against the frame's depth, and added to the light the tubes are
// given; a visible one over what the frame has of it. (From K-3PS-C 3.0.0's EyepieceLasers.cs.)
internal static partial class VanillaGoggles
{
    private const int SightLightPass = 0, BeamsAddPass = 1;    // NvgIrAdd.shader
    private static readonly int LaserFactorId = Shader.PropertyToID("_Factor"), BeamsId = Shader.PropertyToID("_IrBeams"), BeamsPictureId = Shader.PropertyToID("_KNvgsVanillaNvgBeams"), WithBeamsId = Shader.PropertyToID("_KNvgsVanillaNvgWithBeams");

    private static readonly int SightLightId = Shader.PropertyToID("_SightLight"), SightFrameId = Shader.PropertyToID("_SightFrame"), SightMetresId = Shader.PropertyToID("_SightMetres");

    private static Material? _tube;
    private static readonly List<LaserBeam> _lasersNow = new();
    private static int _lasersFrame = -1;

    // Every laser lit this frame, the player's own or another's (from its LateUpdate).
    internal static void LaserPrefix(LaserBeam __instance)
    {
        GamePatches.Ran[(int)GamePatches.Id.Laser] = true;
        if (_lasersFrame != Time.frameCount)
        {
            _lasersFrame = Time.frameCount;
            _lasersNow.Clear();
        }
        _lasersNow.Add(__instance);
    }

    private static void ReleaseBeams()
    {
        _lasersNow.Clear();
        _laserDressed = false;
    }

    // The infrared lasers added to the light that reaches the tubes, in WithBeamsId (to be let go of by the caller); false
    // when there are none.
    private static bool WithBeams(CommandBuffer buffer, ref RenderTargetIdentifier light, RenderTextureDescriptor size, Camera camera)
    {
        if (_tube == null)
            return false;
        bool lasers = _lasersFrame == Time.frameCount && LasersLit(), lights = IrLightsFor(camera);
        if (!lasers && !lights)
            return false;
        Matrix4x4 view = camera.worldToCameraMatrix, steady = camera.nonJitteredProjectionMatrix, jittered = camera.projectionMatrix;
        if (lights)
            FillIrLights(camera, camera.pixelWidth, camera.pixelHeight);
        float near = camera.nearClipPlane, far = camera.farClipPlane;
        Vector4 away = new(1f / size.width, 1f / size.height, -0.5f * (jittered.m02 - steady.m02), -0.5f * (jittered.m12 - steady.m12));
        buffer.SetGlobalVector(SightMetresId, new Vector4((far / near - 1f) / far, 1f / far, 0f, 0f));
        buffer.SetGlobalVector(SightFrameId, away);
        buffer.SetGlobalFloat(SightLightId, 0f);
        buffer.SetViewProjectionMatrices(view, steady);
        // What a magnified sight's lens covers is not seen past it: its own picture has the laser where that one shows it.
        Renderer? lens = LensNow is { } glass && glass != null && glass.enabled && glass.gameObject.activeInHierarchy ? glass : null;
        RenderTargetIdentifier picture = new(BeamsPictureId);
        if (lasers)
        {
            buffer.GetTemporaryRT(BeamsPictureId, size.width, size.height, 0, FilterMode.Bilinear, RenderTextureFormat.ARGBHalf);
            buffer.SetRenderTarget(picture);
            buffer.ClearRenderTarget(false, true, Color.clear);
            DrawLasers(buffer, camera, steady, size.width, size.height, FrameWhite);
            if (lens != null)
                buffer.DrawRenderer(lens, _tube, 0, SightLightPass);
        }
        if (lights && lens != null)
        {
            buffer.SetGlobalVector(SightFrameId, new Vector4(1f / camera.pixelWidth, 1f / camera.pixelHeight, away.z, away.w));
            buffer.SetRenderTarget(IrLayerNow);
            buffer.DrawRenderer(lens, _tube, 0, SightLightPass);
        }
        buffer.SetViewProjectionMatrices(view, jittered);
        RenderTargetIdentifier with = new(WithBeamsId);
        buffer.GetTemporaryRT(WithBeamsId, size, FilterMode.Bilinear);
        buffer.SetGlobalTexture(BeamsId, lasers ? picture : new RenderTargetIdentifier(Texture2D.blackTexture));
        buffer.SetGlobalTexture(IrLitId, lights ? SteadyIr(buffer, camera) : new RenderTargetIdentifier(Texture2D.blackTexture));
        buffer.Blit(light, with, _tube, BeamsAddPass);
        if (lasers)
            buffer.ReleaseTemporaryRT(BeamsPictureId);
        light = with;
        return true;
    }

    // What the picture takes for the light the game's filter makes 1 of: in the frame that light itself; in a magnified
    // sight's picture less, as the game's own effects yet to come make some 16 times as much of a laser there (worked out
    // from how far out the game's point was white in the user's picture, 2026-12-24 13:51), and their bloom a ball of more.
    private const float FrameWhite = 1f, SightWhite = 1f / 16f;
    private const float FilterGain = 2.4f * 0.45f;           // the game's filter: its light for the three colours' sum
    private const float LeastHalf = 0.8f;                    // pixels: narrower, a line cannot be drawn whole
    private const float PointNoise = 0.589f;                // the middle of the noise the game's point is broken up by, finer than a pixel
    private const float PointWideFov = 75f;                  // degrees, in the game's shader

    private static readonly int LaserFromId = Shader.PropertyToID("_LaserFrom"), LaserToId = Shader.PropertyToID("_LaserTo"), LaserColourId = Shader.PropertyToID("_LaserColour");
    private static readonly int LaserPlaceId = Shader.PropertyToID("_LaserPlace"), LaserAcrossId = Shader.PropertyToID("_LaserAcross"), LaserUpId = Shader.PropertyToID("_LaserUp");
    private static readonly int LaserFrameId = Shader.PropertyToID("_LaserFrame"), LaserOutId = Shader.PropertyToID("_LaserOut"), IrLitId = Shader.PropertyToID("_IrLit");
    private static readonly int LaserTexId = Shader.PropertyToID("_LaserTex"), LaserSmokeId = Shader.PropertyToID("_LaserSmoke");

    // What the game's materials of a laser say, each read once.
    private sealed class LaserLook
    {
        internal Vector4 Colour;                 // by its night-vision factor
        internal float NoiseScale, MinFov, SizeNear, SizeFar;
    }

    private static readonly Dictionary<IntPtr, LaserLook> _laserLooks = new();
    private static float _beamSize;              // the game's own, for a laser that names none
    private static bool _laserDressed;

    private static LaserLook LaserLookOf(Material material)
    {
        if (_laserLooks.TryGetValue(material.Pointer, out LaserLook found))
            return found;
        Color colour = material.GetColor("_Color");
        float factor = material.GetFloat("_IkFactor");
        LaserLook look = new()
        {
            Colour = new Vector4(colour.r, colour.g, colour.b, 0f) * factor,
            NoiseScale = material.HasProperty("_NoiseScale0") ? material.GetFloat("_NoiseScale0") : 0.1f,
        };
        if (material.HasProperty("_MinFov"))
        {
            look.MinFov = material.GetFloat("_MinFov");
            look.SizeNear = material.GetFloat("_SizeFactorViewMin");
            look.SizeFar = material.GetFloat("_SizeFactorViewMax");
        }
        return _laserLooks[material.Pointer] = look;
    }

    // The game's textures and its own beam's width, from the first laser met. The width is not there yet for a laser met as the game
    // starts: asked again until it is, and the game's usual one drawn meanwhile. (Up to 0.3.0 the 0 read then was kept, and no beam
    // was seen, only its point, until the goggles were switched off and on: the user, 2026-12-25.)
    private const float UsualBeamSize = 0.002f;
    private static bool Dress(LaserBeam laser, BeamInfo info)
    {
        if (_laserDressed)
            return true;
        Material? beam = info.BeamMaterial;
        Texture? across = beam != null ? beam.GetTexture("_MainTex") : null, smoke = beam != null ? beam.GetTexture("_Tex3D") : null;
        if (across == null || smoke == null)
            return false;
        _laser!.SetTexture(LaserTexId, across);
        _laser.SetTexture(LaserSmokeId, smoke);
        float size = laser._laserBeamEffect?.Profile?.BeamSize ?? 0f;
        _beamSize = size > 0f ? size : UsualBeamSize;
        if (size <= 0f)
        {
            Il2.Once("Goggles: the game has not given the lasers' width yet: its usual one until it does.");
            return true;
        }
        _laserDressed = true;
        Plugin.Log?.LogInfo($"Goggles: the lasers drawn as the game does: a beam {_beamSize * 2000f:0.0} mm wide (this one's own {info.BeamSize * 2000f:0.0}), {across.name}, {smoke.name}.");
        return true;
    }

    private static Material? _laser;
    private static MaterialPropertyBlock? _laserBlock;

    private static bool Laser(LaserBeam laser, out BeamInfo info, out bool infrared)
    {
        info = null!;
        infrared = false;
        if (laser == null || !laser.isActiveAndEnabled || laser._beamInfo is not { } found)
            return false;
        info = found;
        Material? any = found.BeamMaterial;
        if (any == null)
            any = found.PointMaterial;
        if (any == null)
            return false;
        infrared = any.HasProperty(LaserFactorId) && any.GetFloat(LaserFactorId) <= 0f;
        NoteLaser(laser, any, infrared);
        return true;
    }

    private static bool LasersLit()
    {
        if (_laser == null)
            return false;
        foreach (LaserBeam laser in _lasersNow)
            if (Laser(laser, out _, out _))
                return true;
        return false;
    }

    // Every laser of this frame, into the picture `buffer` has set, with the matrices, SightFrameId and SightMetresId set;
    // `white` what that picture takes for the light the filter makes 1 of.
    private static void DrawLasers(CommandBuffer buffer, Camera camera, Matrix4x4 steady, int width, int height, float white)
    {
        MaterialPropertyBlock block = _laserBlock ??= new MaterialPropertyBlock();
        Vector3 eye = camera.transform.position;
        // (A little past white, so that the edge of white is where the game has it.)
        block.SetVector(LaserFrameId, new Vector4(width, height, steady.m11, LeastHalf));
        block.SetVector(LaserOutId, new Vector4(1.2f / FilterGain, white, 0f, 0f));
        float fov = 2f * Mathf.Atan(1f / steady.m11) * Mathf.Rad2Deg;
        foreach (LaserBeam laser in _lasersNow)
        {
            if (!Laser(laser, out BeamInfo info, out _) || !Dress(laser, info))
                continue;
            float intensity = info.Intensity;
            // (The values are copied into the buffer as each draw is recorded.)
            if (info.BeamMaterial is { } beam && beam != null)
            {
                LaserLook look = LaserLookOf(beam);
                Matrix4x4 at = info.BeamTransform;
                Vector3 from = at.GetColumn(3), to = from + (Vector3)at.GetColumn(2) * info.Distance;
                float half = info.BeamSize;
                Vector4 colour = look.Colour;
                colour.w = half > 0f ? half : _beamSize;
                block.SetVector(LaserFromId, new Vector4(from.x, from.y, from.z, intensity));
                block.SetVector(LaserToId, new Vector4(to.x, to.y, to.z, look.NoiseScale));
                block.SetVector(LaserColourId, colour);
                buffer.DrawProcedural(Matrix4x4.identity, _laser, 0, MeshTopology.Triangles, 6, 1, block);
            }
            if (info.DrawPoint && info.PointMaterial is { } point && point != null)
            {
                LaserLook look = LaserLookOf(point);
                Matrix4x4 at = info.PointTransform;
                Vector3 spot = at.GetColumn(3);
                float most = Mathf.Max(info.MaxDistance, 0.01f);
                float size = info.PointSize * Mathf.Clamp01((fov - look.MinFov) / (PointWideFov - look.MinFov))
                    * Mathf.Lerp(look.SizeNear, look.SizeFar, Vector3.Distance(spot, eye) / most);
                Vector4 colour = look.Colour;
                colour.w = intensity * PointNoise;
                block.SetVector(LaserPlaceId, at.GetColumn(3));
                block.SetVector(LaserAcrossId, at.GetColumn(0) * size);
                block.SetVector(LaserUpId, at.GetColumn(1) * size);
                block.SetVector(LaserColourId, colour);
                buffer.DrawProcedural(Matrix4x4.identity, _laser, 1, MeshTopology.Triangles, 6, 1, block);
            }
        }
    }

    // The game's own point of a visible laser, left out of a magnified sight's picture while the goggles look through it: ours is
    // there. Its skirt was as wide as the infrared one's, and many times as bright.
    private static readonly List<BeamInfo> _sightPoints = new();

    private static void HideSightPoints()
    {
        ShowSightPoints();
        foreach (LaserBeam laser in _lasersNow)
        {
            if (!Laser(laser, out BeamInfo info, out bool infrared) || infrared || !info.DrawPoint)
                continue;
            info.DrawPoint = false;
            _sightPoints.Add(info);
        }
    }

    private static void ShowSightPoints()
    {
        foreach (BeamInfo info in _sightPoints)
            info.DrawPoint = true;
        _sightPoints.Clear();
    }

    // Said once of each kind of laser: how it is drawn.
    private static IntPtr _laserNoted;

    private static void NoteLaser(LaserBeam laser, Material material, bool infrared)
    {
        if (material.Pointer == _laserNoted)
            return;
        _laserNoted = material.Pointer;
        Il2.Once($"Goggles: laser {laser.name} ({material.name}): {(infrared ? "infrared, drawn for the tubes alone" : "visible, in the frame at its own light, and drawn for the tubes over that")}.");
    }
}
