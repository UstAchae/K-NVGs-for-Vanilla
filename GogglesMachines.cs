using System;
using System.Collections.Generic;
using Comfort.Common;
using EFT;
using EFT.SynchronizableObjects;
using UnityEngine;
using UnityEngine.Rendering;

namespace KNvgsVanilla;

// Machines warm in the T-7 (the user's, 2026-12-22 and 2026-12-24: the BTR, the airdrop's plane and the airdrop). The game
// gives them the heat of their paint, as cold as a wall. Given a temperature the game's own way, as it warms a fired barrel
// (HotObject.SetTemperatureToRenderer: _Temperature on each material's property block, scaled by its ConvertCelsioTemp; the
// same numbers in 5.0.0), while the T-7 is down; their materials' own again as it goes up. The BTR's engine runs all
// raid and warms the hull through; the plane's engines against the cold sky; the crate a little, to be found by, and its
// signal flare burning. From the game world's own lists, looked at twice a second, each one's renderers collected once.
internal static partial class VanillaGoggles
{
    private const float BtrCelsius = 45f, PlaneCelsius = 50f, CrateCelsius = 34f, FlareCelsius = 95f, MachinesEvery = 0.5f;
    private static readonly int TemperatureId = Shader.PropertyToID("_Temperature"), Temperature2Id = Shader.PropertyToID("_Temperature2");

    // One material of a machine.
    private sealed class WarmPart
    {
        internal Renderer Renderer = null!;
        internal int At;
        internal bool Second;
        internal Vector4 Warm;
    }

    private static readonly Dictionary<IntPtr, WarmPart[]> _machines = new();
    private static bool _machinesWarm;
    private static float _machinesAt;
    private static IntPtr _machinesWorld;
    private static MaterialPropertyBlock? _machineBlock;

    private static void WarmMachines(bool shown)
    {
        if (!shown)
        {
            if (_machinesWarm)
                foreach (WarmPart[] parts in _machines.Values)
                    Heat(parts, false);
            _machinesWarm = false;
            return;
        }
        if (_machinesWarm && Time.time < _machinesAt && Time.time > _machinesAt - 2f * MachinesEvery)
            return;
        _machinesAt = Time.time + MachinesEvery;
        GameWorld? world = Singleton<GameWorld>.Instance;
        if (world == null)
            return;
        if (_machinesWorld != world.Pointer)
        {
            _machinesWorld = world.Pointer;
            _machines.Clear();
            _planes.Clear();
            _canopies.Clear();
        }
        if (!_machinesWarm)
            foreach (WarmPart[] parts in _machines.Values)
                Heat(parts, true);
        _machinesWarm = true;
        EFT.Vehicle.BTRView? btr = world.BtrController?.BtrView;
        if (btr != null)
            Warm(btr.Pointer, btr.gameObject, BtrCelsius, null, "the BTR");
        SynchronizableObjectLogicProcessor? things = world.SynchronizableObjectLogicProcessor;
        if (things == null)
            return;
        WarmDrops(things._activeSynchronizableObjects);
        WarmDrops(things._staticSynchronizableObjects);
    }

    private static void WarmDrops(Il2CppSystem.Collections.Generic.List<SynchronizableObject>? things)
    {
        int count = things?.Count ?? 0;
        for (int i = 0; i < count; i++)
        {
            SynchronizableObject thing = things![i];
            if (thing == null || _machines.ContainsKey(thing.Pointer))
                continue;
            if (thing.TryCast<AirplaneSynchronizableObject>() != null)
                Warm(thing.Pointer, thing.gameObject, PlaneCelsius, null, "the airdrop's plane", _planes);
            else if (thing.TryCast<AirdropSynchronizableObject>() is { } drop)
            {
                Warm(thing.Pointer, thing.gameObject, CrateCelsius, drop.AirdropFlare, "the airdrop");
                foreach (Renderer cloth in drop.Parachute != null ? drop.Parachute.GetComponentsInChildren<Renderer>(true) : Array.Empty<Renderer>())
                    if (cloth != null && cloth.TryCast<ParticleSystemRenderer>() == null)
                        _canopies.Add(cloth);
                Plugin.Log?.LogInfo($"T-7 machines: the airdrop's parachute, {_canopies.Count} renderers, drawn cool.");
            }
        }
    }

    private static void Warm(IntPtr key, GameObject machine, float celsius, GameObject? flare, string what, List<Renderer>? far = null)
    {
        if (_machines.ContainsKey(key))
            return;
        List<WarmPart> parts = new();
        int renderers = 0, without = 0;
        Transform? burning = flare != null ? flare.transform : null;
        foreach (Renderer renderer in machine.GetComponentsInChildren<Renderer>(true))
        {
            if (renderer == null || renderer.TryCast<ParticleSystemRenderer>() != null)
                continue;
            renderers++;
            // (its paint's marks lie on the hull itself)
            if (far != null && !renderer.name.Contains("decal", StringComparison.OrdinalIgnoreCase))
                far.Add(renderer);
            // (the game's barrel: (0.1, 1, 3.5), its least and its factor scaled by the temperature)
            float scale = 0.6f + ((burning != null && renderer.transform.IsChildOf(burning) ? FlareCelsius : celsius) - 30.54f) / 6.5999985f;
            Material[] materials = Il2.CopyMaterials(renderer.sharedMaterials);
            for (int i = 0; i < materials.Length; i++)
            {
                Material material = materials[i];
                if (material == null || !material.HasProperty(TemperatureId))
                {
                    without++;
                    continue;
                }
                bool second = material.HasProperty(Temperature2Id);
                parts.Add(new WarmPart
                {
                    Renderer = renderer, At = i, Second = second,
                    Warm = new Vector4(Mathf.Min(0.1f * scale, 1f), 1f, 3.5f * scale, 0f),
                });
            }
        }
        WarmPart[] all = parts.ToArray();
        _machines[key] = all;
        Heat(all, true);
        Plugin.Log?.LogInfo($"T-7 machines: {what} warm at {celsius:0} C ({renderers} renderers; {all.Length} materials with a temperature, {without} without).");
    }

    private static void Heat(WarmPart[] parts, bool warm)
    {
        _machineBlock ??= new MaterialPropertyBlock();
        foreach (WarmPart part in parts)
        {
            if (part.Renderer == null)
                continue;
            // (The renderer's own block under it: one for a single material hides that. Reading a single material's is not
            // in this game's build.)
            part.Renderer.GetPropertyBlock(_machineBlock);
            if (warm)
            {
                _machineBlock.SetVector(TemperatureId, part.Warm);
                if (part.Second)
                    _machineBlock.SetVector(Temperature2Id, part.Warm);
            }
            part.Renderer.SetPropertyBlock(_machineBlock, part.At);
        }
    }

    // ---- Hot and far: the plane and the signal flares. ----

    // The game's thermal fades every heat by its distance (its shader: the fourth root of e^(-0.03 a metre), half left at
    // 100 m, a tenth at 300 m, a twentieth at 400 m), and the airdrop's plane flies 300 to 400 m up: warm, and not to be
    // seen (the user's, 2026-12-25). So it is drawn into the finished heat again as warm as it is. The signal flares' own
    // particles the game leaves out of its thermal (Particles/Flare gives nothing while it is on): a small white-hot flame
    // for each that burns, anyone's. The airdrop's parachute has a shader with no temperature at all (the user's, the same
    // day): thin cloth, as cool as the air, paler than the plane, but against the colder sky there to be seen.
    private const int HotFarPass = 15, HotSpotPass = 16;
    private const float PlaneShown = 0.46f, CanopyShown = 0.34f, FlareMetres = 0.11f, FlareLeastPixels = 2.2f;
    private static readonly int HotFrameId = Shader.PropertyToID("_HotFrame"), HotSpotId = Shader.PropertyToID("_HotSpot"), HotSizeId = Shader.PropertyToID("_HotSize");
    private static readonly List<Renderer> _planes = new(), _canopies = new();
    private static readonly List<Il2CppSystems.Effects.FlareShotEffectAnimator> _burning = new();
    private static MaterialPropertyBlock? _hotBlock;
    private static float _planeNotedAt;
    private static int _planeNotes;
    private static bool _clothNoted;
    private static float _flareNotedAt;

    internal static void FlareOnPostfix(Il2CppSystems.Effects.FlareShotEffectAnimator __instance)
    {
        GamePatches.Ran[(int)GamePatches.Id.FlareOn] = true;
        for (int i = _burning.Count - 1; i >= 0; i--)
            if (_burning[i] == null || Il2.Same(_burning[i], __instance))
                _burning.RemoveAt(i);
        _burning.Add(__instance);
    }

    // Into the heat as it is after the curve, the target `buffer` has set.
    private static void DrawHotFar(CommandBuffer buffer, Camera camera, RenderTexture heat)
    {
        if (_planes.Count == 0 && _canopies.Count == 0 && _burning.Count == 0)
            return;
        Matrix4x4 steady = camera.nonJitteredProjectionMatrix;
        Vector3 eye = camera.transform.position;
        bool set = false;
        void Set()
        {
            if (set)
                return;
            set = true;
            buffer.SetRenderTarget(new RenderTargetIdentifier(heat));
            buffer.SetViewProjectionMatrices(camera.worldToCameraMatrix, steady);
            buffer.SetGlobalVector(HotFrameId, new Vector4(heat.width, heat.height, PlaneShown, 0f));
        }
        bool pale = false;
        foreach (Renderer cloth in _canopies)
        {
            if (cloth == null || !cloth.enabled || !cloth.gameObject.activeInHierarchy)
                continue;
            Set();
            if (!pale)
                buffer.SetGlobalVector(HotFrameId, new Vector4(heat.width, heat.height, CanopyShown, 0f));
            pale = true;
            buffer.DrawRenderer(cloth, _thermalScreen!, 0, HotFarPass);
            if (!_clothNoted)
                Plugin.Log?.LogInfo($"T-7 machines: the parachute drawn, {Vector3.Distance(cloth.bounds.center, eye):0} m off.");
            _clothNoted = true;
        }
        if (pale)
            buffer.SetGlobalVector(HotFrameId, new Vector4(heat.width, heat.height, PlaneShown, 0f));
        foreach (Renderer plane in _planes)
        {
            if (plane == null || !plane.enabled || !plane.gameObject.activeInHierarchy)
                continue;
            Set();
            buffer.DrawRenderer(plane, _thermalScreen!, 0, HotFarPass);
            if (_planeNotes < 6 && Time.unscaledTime >= _planeNotedAt)
            {
                _planeNotes++;
                _planeNotedAt = Time.unscaledTime + 10f;
                Vector3 at = plane.transform.position, seen = camera.WorldToViewportPoint(at);
                float far = Vector3.Distance(at, eye), fade = _stateTaken?.DepthFade ?? 0f;
                Plugin.Log?.LogInfo($"T-7 machines: the plane {far:0} m off, {at.y - eye.y:0} m up, at ({seen.x:0.00}, {seen.y:0.00}) of the picture (behind if {seen.z:0} is below 0), "
                    + $"drawn by the game {plane.isVisible}; the game's thermal leaves {Mathf.Exp(-fade * far * 0.25f) * 100f:0.0}% of its heat there (fade {fade:0.0000}, far end {camera.farClipPlane:0} m), so it is drawn in again.");
            }
        }
        for (int i = _burning.Count - 1; i >= 0; i--)
        {
            Il2CppSystems.Effects.FlareShotEffectAnimator flare = _burning[i];
            if (flare == null)
            {
                _burning.RemoveAt(i);
                continue;
            }
            // (put away and not destroyed: its going out cannot be patched, other methods share its code)
            if (!flare.isActiveAndEnabled)
                continue;
            float strength = Mathf.Clamp01(1.5f * (flare._fadeCurve?.Evaluate(flare._localTime) ?? 1f));
            if (strength < 0.02f)
                continue;
            ParticleSystem? fire = flare._flareParticleSystem;
            Vector3 at = (fire != null ? fire.transform : flare.transform).position;
            float ahead = Vector3.Dot(at - eye, camera.transform.forward);
            if (ahead < 0.3f)
                continue;
            Set();
            MaterialPropertyBlock block = _hotBlock ??= new MaterialPropertyBlock();
            float half = Mathf.Max(FlareMetres, 2f * FlareLeastPixels / heat.height * ahead / steady.m11);
            block.SetVector(HotSpotId, new Vector4(at.x, at.y, at.z, strength));
            block.SetVector(HotSizeId, new Vector4(half, 0f, 0f, 0f));
            buffer.DrawProcedural(Matrix4x4.identity, _thermalScreen!, HotSpotPass, MeshTopology.Triangles, 6, 1, block);
            if (Time.unscaledTime >= _flareNotedAt)
            {
                _flareNotedAt = Time.unscaledTime + 10f;
                Plugin.Log?.LogInfo($"T-7 machines: a signal flare burning {ahead:0} m ahead, {at.y - eye.y:0} m up, drawn hot (strength {strength:0.00} at {flare._localTime:0.00}, {half * 200f:0} cm).");
            }
        }
        if (set)
            buffer.SetViewProjectionMatrices(camera.worldToCameraMatrix, camera.projectionMatrix);
    }
}
