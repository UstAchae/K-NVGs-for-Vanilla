using System;
using System.Collections.Generic;
using EFT;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;
using UnityEngine.Rendering;

namespace KNvgsVanilla;

// Where the goggles stand from the eyes, and the mask of them. All of it in the view's own frame (x right, y up, z ahead, the
// camera at its middle): the head and what it wears are taken as K-3PS-C's camera has them, fixed to its head bone, so nothing
// of the body's movement comes into it. The mask is each eye's view of the real model in a light of its own, drawn when
// something of it has changed, and kept.
internal static partial class VanillaGoggles
{
    // The head's frame to the view's, as K-3PS-C's camera has it: only to tell which way up the goggles hang.
    private static readonly Quaternion HeadToView = Quaternion.AngleAxis(-90f, Vector3.right) * Quaternion.AngleAxis(-20f, Vector3.up) * Quaternion.AngleAxis(90f, Vector3.forward);

    internal static float MaskBrightness = 1f;

    private const int PartSearchFrames = 30, StillFrames = 10;
    private const float MovingSeconds = 1f;         // read every frame for so long after something of them moved

    // A place on the goggles, from `root` down, by the bones' own small numbers.
    private sealed class Placed
    {
        private readonly Transform[] _down;

        internal Placed(Transform root, Transform to)
        {
            List<Transform> path = new();
            for (Transform? at = to; at != null && !Il2.Same(at, root); at = at.parent)
                path.Insert(0, at);
            _down = path.ToArray();
        }

        internal Matrix4x4 InRoot()
        {
            Matrix4x4 m = Matrix4x4.identity;
            foreach (Transform t in _down)
                m *= Matrix4x4.TRS(t.localPosition, t.localRotation, t.localScale);
            return m;
        }
    }

    private sealed class Part
    {
        internal Renderer Renderer = null!;
        internal GameObject Object = null!;
        internal Placed Place = null!;
        internal SkinnedMeshRenderer? Skin;
        internal Mesh? Mesh, Baked;
        internal int Subs;
        internal Material[] Materials = Array.Empty<Material>();
        internal bool[] Solid = Array.Empty<bool>();
        internal bool Drawn, Shown;
        internal Matrix4x4 FromCamera, At;   // its place; the same as the mask was last drawn
        internal bool WasShown;
    }

    private static Transform? _slot;                  // the goggles' slot on the helmet: all that hangs under it is theirs
    private static Placed? _slotPlaced, _headPlaced, _bodyPlaced;
    // What stays where it is as they flip: the slot, or, with the hinge in the headgear itself and the slot on its arm (the N-15's own
    // head harness), what that hinge is on; and the slot from there.
    private static Transform? _base;
    private static Placed? _slotOnBase;
    private static Matrix4x4 _slotFromCamera = Matrix4x4.identity;
    private static readonly Matrix4x4[] _lensLocal = new Matrix4x4[4], _lensPlaces = new Matrix4x4[4];
    private static readonly Vector4[] _lensFloors = new Vector4[4];   // each lens's centre on the floor in its own frame, w its radius
    private static readonly Dictionary<IntPtr, Part> _known = new();
    private static readonly List<Part> _parts = new();
    private static int _partsFrame, _placedFrame = -1000;
    private static float _movedAt = -100f;
    private static bool _maskStale = true;

    private static bool BindPlaces()
    {
        Transform root = _worn != null ? _worn.transform : _body!;
        for (Transform? t = root.parent; t != null && t.parent != null; t = t.parent)
        {
            if (t.name.StartsWith("mod_nvg", StringComparison.Ordinal))
                root = t;
        }
        Transform? hinge = _rotator != null ? _rotator.RotatedTransform : null;
        _base = hinge != null && hinge.parent != null && !Il2.Same(hinge, root) && root.IsChildOf(hinge) ? hinge.parent : root;
        Transform? shared = _base;
        while (shared != null && !_head!.IsChildOf(shared))
            shared = shared.parent;
        if (shared == null)
            return false;
        _slot = root;
        _slotPlaced = new Placed(shared, _base);
        _slotOnBase = new Placed(_base, root);
        _headPlaced = new Placed(shared, _head!);
        _bodyPlaced = new Placed(root, _body!);
        for (int i = 0; i < 4; i++)
        {
            Tube tube = _device.Tubes[i];
            Vector3 normal = tube.Normal.normalized;
            Quaternion turn = Quaternion.LookRotation(normal, Vector3.forward);
            _lensLocal[i] = Matrix4x4.TRS(tube.Centre, turn, Vector3.one);
            Vector3 floor = tube.LensRadius > 0f ? tube.Lens : tube.Centre - normal * _device.FloorDepth;
            Vector3 local = Quaternion.Inverse(turn) * (floor - tube.Centre);
            _lensFloors[i] = new Vector4(local.x, local.y, local.z, tube.LensRadius > 0f ? tube.LensRadius : _device.LensRadius);
        }
        _maskStale = true;
        _centred = false;
        _movedAt = Time.time;
        MeasureObjective();
        FindParts();
        return true;
    }

    private static void ReleasePlaces()
    {
        foreach (Part part in _known.Values)
        {
            if (part.Baked != null)
                UnityEngine.Object.Destroy(part.Baked);
        }
        _known.Clear();
        _parts.Clear();
        _slot = _base = null;
        _slotPlaced = _headPlaced = _bodyPlaced = _slotOnBase = null;
    }

    // The slot's renderers, read twice a second (and as its mount is taken apart).
    private static void FindParts()
    {
        _partsFrame = Time.frameCount;
        int before = _parts.Count;
        _parts.Clear();
        foreach (Renderer r in _slot!.GetComponentsInChildren<Renderer>(true))
        {
            if (!_known.TryGetValue(r.Pointer, out Part? part))
                _known[r.Pointer] = part = new Part { Renderer = r, Object = r.gameObject, Skin = r.TryCast<SkinnedMeshRenderer>(), Place = new Placed(_slot, r.transform) };
            Mesh? mesh = part.Skin != null ? part.Skin.sharedMesh : r.TryCast<MeshRenderer>() != null ? part.Object.GetComponent<MeshFilter>()?.sharedMesh : null;
            if (mesh != null ? !Il2.Same(mesh, part.Mesh) : part.Mesh != null)
            {
                part.Mesh = mesh;
                part.Subs = mesh != null ? mesh.subMeshCount : 0;
                _maskStale = true;
            }
            Il2CppReferenceArray<Material> materials = r.sharedMaterials;
            if (!SameMaterials(part.Materials, materials))
            {
                part.Materials = Il2.CopyMaterials(materials);
                part.Solid = Array.ConvertAll(part.Materials, m => m != null && m.FindPass("DEFERRED") >= 0);
                _maskStale = true;
            }
            part.Drawn = part.Mesh != null && Opaque(part.Materials) && Array.Exists(part.Solid, s => s) && FinestLevel(r);
            _parts.Add(part);
        }
        if (_parts.Count != before)
            _maskStale = true;
    }

    private static bool SameMaterials(Material[] known, Il2CppReferenceArray<Material> now)
    {
        if (known.Length != now.Length || known.Length == 0)
            return false;
        for (int i = 0; i < known.Length; i++)
        {
            if (!Il2.Same(known[i], now[i]))
                return false;
        }
        return true;
    }

    // Not the glass: this mod draws the lenses.
    private static bool Opaque(Material[] materials) =>
        !Array.Exists(materials, m => m != null && (m.renderQueue > 2500 || m.name.IndexOf("glass", StringComparison.OrdinalIgnoreCase) >= 0));

    private static bool FinestLevel(Renderer renderer)
    {
        LODGroup? group = Above<LODGroup>(renderer.transform);
        if (group == null)
            return true;
        Il2CppReferenceArray<LOD> levels = group.GetLODs();
        for (int i = 0; i < levels.Length; i++)
        {
            foreach (Renderer r in levels[i].renderers)
            {
                if (Il2.Same(r, renderer))
                    return i == 0;
            }
        }
        return true;
    }

    private static bool Near(in Matrix4x4 a, in Matrix4x4 b)
    {
        for (int c = 0; c < 4; c++)
        {
            Vector4 off = a.GetColumn(c) - b.GetColumn(c);
            if (off.x * off.x + off.y * off.y + off.z * off.z + off.w * off.w > 1e-12f)
                return false;
        }
        return true;
    }

    private static bool _centred, _centredReversed;
    private static Transform? _centredMount;

    // How far an eye stands from its eyepiece: back from the least it is made to be seen into from, until the tube's field all but
    // fills its glass (at 25 mm for every one the glass was far wider than the picture in it). At the GPNVG-18 that is where the
    // user slid it to by hand, 49 mm. Not out of an eyecup that closes against the face.
    private const float FieldInGlass = 0.9f;

    private static float EyeDistance()
    {
        float rim = _device.CupYields ? 0f : Mathf.Max(_device.RimHeight, 0f), least = Mathf.Max(EyeRelief, rim + EyeClear);
        Tube tube = _device.Tubes[CentreLensA];
        float lens = tube.LensRadius > 0f ? tube.LensRadius : _device.LensRadius, half = 0.5f * (_device.FieldRect.x > 0f ? _device.FieldRect.x : _device.FieldDegrees);
        float away = Mathf.Max(lens / Mathf.Tan(half * FieldInGlass * Mathf.Deg2Rad) - _device.FloorDepth, least);
        return _device.Sealed ? Mathf.Clamp(away, least, Mathf.Max(_device.CupHeight, least)) : away;
    }

    // Where the goggles are put before the eyes, whatever helmet they hang from (the user's, 2026-12-25): flipped down, their mount
    // as it comes, the middle of the two eyepieces is straight ahead, square to the view, at the distance of
    // EyeDistance. The mount's own settings and the flip then move them from there. Once for each pair and mount.
    private static void Centre()
    {
        _centred = true;
        _centredReversed = _rotatorReversed;
        _centredMount = _mountOf;
        Matrix4x4 body = Matrix4x4.identity, raised = Matrix4x4.identity;
        void Read()
        {
            Transform? turned = _rotator != null ? _rotator.RotatedTransform : null;
            if (turned == null)
            {
                body = raised = BodyOnBase();
                return;
            }
            Quaternion now = turned.localRotation;
            turned.localRotation = _rotatorReversed ? _rotator!.OffRotation : _rotator!.OnRotation;
            body = BodyOnBase();
            turned.localRotation = _rotatorReversed ? _rotator!.OnRotation : _rotator!.OffRotation;
            raised = BodyOnBase();
            turned.localRotation = now;
        }
        if (_wornMount != null && !_mountBroken && Il2.Same(_mountOf, _body))
            _wornMount.AtRest(Read);
        else
            Read();

        // In the base's own frame, at its real size.
        Matrix4x4 size = Matrix4x4.Scale(_base!.lossyScale);
        Matrix4x4 a = size * body * _lensLocal[CentreLensA], b = size * body * _lensLocal[CentreLensB];
        Vector3 middle = (a.GetColumn(3) + b.GetColumn(3)) * 0.5f;
        Vector3 toEye = (((Vector3)a.GetColumn(2)).normalized + ((Vector3)b.GetColumn(2)).normalized).normalized;
        Quaternion toView = Quaternion.Inverse(_headPlaced!.InRoot().rotation * HeadToView) * _slotPlaced!.InRoot().rotation;
        // By the mount, whatever goggles are on it (the user's word, 2026-12-25): its hinge level and straight across the view, so they
        // flip straight up. (By the goggles' own make the PVS-14, hung 30 degrees over, took the hinge over with it.) Without a
        // hinge, by the head.
        (raised.rotation * Quaternion.Inverse(body.rotation)).ToAngleAxis(out float flip, out Vector3 hinge);
        bool hinged = flip is > 5f and < 355f;
        Vector3 acrossHead = Quaternion.Inverse(toView) * Vector3.right;
        if (!hinged)
            hinge = acrossHead;
        else if (Vector3.Dot(hinge, acrossHead) < 0f)
            hinge = -hinge;
        float lean = 90f - Vector3.Angle(toEye, hinge);
        toEye = Vector3.ProjectOnPlane(toEye, hinge).normalized;
        Vector3 up = Vector3.Cross(toEye, hinge);
        if ((toView * up).y < 0f)
            up = -up;
        float scale = size.GetColumn(0).magnitude, away = EyeDistance() * scale;
        Quaternion turn = Quaternion.LookRotation(Vector3.back, Vector3.up) * Quaternion.Inverse(Quaternion.LookRotation(toEye, up));
        _slotCentred = Matrix4x4.TRS(Vector3.forward * away - turn * middle, turn, Vector3.one) * size;
        _across = _device.Monocular ? EyeAcross(body) : 0f;
        SetAcross();
        _maskStale = true;
        Plugin.Log?.LogInfo($"Goggles: set square before the eyes, {away * 1000f:0.0} mm away; as the helmet has them they would stand {Quaternion.Angle(toView, turn):0.0} degrees off; by {(hinged ? $"its hinge, {Vector3.Angle(hinge, acrossHead):0.0} degrees from the head's across" : "the head")}, {(Il2.Same(_base, _slot) ? "" : "in the headgear, ")}its line {lean:0.0} degrees aside; {(_across != 0f ? $"before the {(_across > 0f ? "right" : "left")} eye, {_across * 1000f:0.0} mm across; " : "")}"
            + $"{(_wornMount != null ? "its mount at rest" : "no mount")}{(_rotatorReversed ? ", down at the flip's other end" : "")}.");
    }

    // One eyepiece is before its own eye, not in the middle: as far to its side as it hangs from the head, as K-3PS-C has it (32 mm
    // on every helmet and mount there is). Aimed, whichever eye the gun is at, the view goes over to the goggle's eye there: here
    // the eyepiece comes to the middle of it, and back.
    private const float AimInSeconds = 0.2f, AimOutSeconds = 0.35f, EyeAside = 0.032f;
    private static Matrix4x4 _slotCentred = Matrix4x4.identity;
    private static float _across, _aimed;

    private static float EyeAcross(Matrix4x4 body)
    {
        Matrix4x4 head = _headPlaced!.InRoot();
        Vector3 lens = (_slotPlaced!.InRoot() * body * _lensLocal[CentreLensA]).GetColumn(3);
        float across = (Quaternion.Inverse(head.rotation * HeadToView) * (lens - (Vector3)head.GetColumn(3))).x;
        if (Mathf.Abs(across) is > 0.02f and < 0.05f)
            return across;
        bool left = false;
        for (Transform? t = _body; t != null && !left && !Il2.Same(t, _slot); t = t.parent)
            left = t.name == "mod_nvg_left";
        Plugin.Log?.LogInfo($"Goggles: the eyepiece hangs {across * 1000f:0.0} mm across from the head, no eye's place.");
        return left ? -EyeAside : EyeAside;
    }

    private static void EaseAim(Player player)
    {
        bool aiming = player.HandsController is { } hands && hands != null && hands.IsAiming;
        _aimed = Mathf.MoveTowards(_aimed, aiming ? 1f : 0f, Time.deltaTime / (aiming ? AimInSeconds : AimOutSeconds));
    }

    private static void SetAcross() =>
        _slotFromCamera = (_across == 0f ? _slotCentred : Matrix4x4.Translate(new Vector3(_across * (1f - Mathf.SmoothStep(0f, 1f, _aimed)), 0f, 0f)) * _slotCentred) * _slotOnBase!.InRoot();

    private static Matrix4x4 BodyOnBase() => _slotOnBase!.InRoot() * _bodyPlaced!.InRoot();

    // Where the goggles are, this frame. All their parts are gone over while something of them moves; the lenses always, the
    // rest now and then. Flipped up too (the user's, 2026-12-25): the mask goes on as they stand there. No, when the camera is
    // not at the player's eyes.
    private static bool PlaceGoggles(Camera camera)
    {
        if (_body == null || _slot == null || _head == null || !ImageReady
            || (camera.transform.position - _head.position).sqrMagnitude > 1f)
            return false;
        if (Time.frameCount - _partsFrame >= PartSearchFrames || _parts.Exists(p => p.Renderer == null))
            FindParts();
        if (!_centred || _centredReversed != _rotatorReversed || !Il2.Same(_centredMount, _mountOf))
            Centre();
        SetAcross();
        Matrix4x4 body = _slotFromCamera * _bodyPlaced!.InRoot();
        bool moved = false;
        for (int i = 0; i < 4; i++)
        {
            Matrix4x4 at = body * _lensLocal[i];
            moved |= !Near(at, _lensPlaces[i]);
            _lensPlaces[i] = at;
        }
        if (moved || MountBusy)
            _movedAt = Time.time;
        if (_maskStale || Time.time - _movedAt < MovingSeconds || Time.frameCount - _placedFrame >= StillFrames)
        {
            _placedFrame = Time.frameCount;
            foreach (Part part in _parts)
            {
                part.Shown = part.Drawn && part.Object.activeInHierarchy;
                if (part.Shown)
                    part.FromCamera = _slotFromCamera * part.Place.InRoot();
                if (part.Shown != part.WasShown || part.Shown && !Near(part.FromCamera, part.At))
                    moved = true;
            }
        }
        _maskStale |= moved;
        return true;
    }

    // Something of the mount is being moved, or may be (its lever swings before the goggles go).
    private static bool MountBusy => _wornMount != null && Active && (Held(RaiseMount) || Held(LowerMount) || Held(TiltUp) || Held(TiltDown) || Held(SlideForward) || Held(SlideBack));

    // ---- The housing in its own light. ----

    // From above and behind, from everywhere, its glint, and what its own colour is lifted by: about one in all for a face
    // turned to the eyes, the scene's own light coming in the composite (MaskLight.shader).
    private static readonly Vector4 HousingLight = new(0.9f, 0.6f, 0.03f, 0.008f);
    // (Of the thermal goggles, whose eyecups let none of the scene's light in: as K-3PS-C has it.)
    private static readonly Vector4 SealedLight = new(0.35f, 0.5f, 0.004f, 0.012f);
    private readonly record struct HousingLook(Texture Colour, Texture Bump, Vector4 Tint, Vector4 Tile);

    private static Material? _housing, _maskLightMaterial;
    private static CommandBuffer? _housingBuffer;
    private static readonly RenderTexture?[] _housings = new RenderTexture?[2];
    private static readonly Dictionary<IntPtr, HousingLook> _housingLooks = new();
    private static readonly int HousingTexId = Shader.PropertyToID("_HousingTex"), HousingBumpId = Shader.PropertyToID("_HousingBump"), HousingColorId = Shader.PropertyToID("_HousingColor"), HousingTileId = Shader.PropertyToID("_HousingTile");
    private static readonly int HousingUpId = Shader.PropertyToID("_HousingUp"), HousingBackId = Shader.PropertyToID("_HousingBack"), HousingLightId = Shader.PropertyToID("_HousingLight"), HousingDrawnId = Shader.PropertyToID("_KNvgsVanillaDrawn");
    private static readonly int ItsTexId = Shader.PropertyToID("_MainTex"), ItsBumpId = Shader.PropertyToID("_BumpMap"), ItsColorId = Shader.PropertyToID("_Color");
    private static readonly MaterialPropertyBlock _block = new();

    private static void DrawHousing(int side, Vector3 shift, Matrix4x4 projection)
    {
        CommandBuffer buffer = _housingBuffer ??= new CommandBuffer { name = "K-NVGs-for-Vanilla mask" };
        buffer.Clear();
        RenderTexture housing = Target(_housings, side, 0, RenderTextureFormat.ARGB32, "K-NVGs-for-Vanilla mask");
        buffer.SetGlobalVector(HousingUpId, new Vector4(0f, 1f, 0f, 0f));
        buffer.SetGlobalVector(HousingBackId, new Vector4(0f, 0f, -1f, 0f));
        buffer.SetGlobalVector(HousingLightId, _thermalNow
            ? new Vector4(SealedLight.x * MaskBrightness, SealedLight.y * MaskBrightness, SealedLight.z * MaskBrightness, SealedLight.w) : HousingLight);
        RenderTargetIdentifier drawn = new(HousingDrawnId);
        buffer.GetTemporaryRT(HousingDrawnId, _outWidth, _outHeight, 24, FilterMode.Bilinear, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Default, 4);
        buffer.SetRenderTarget(drawn);
        buffer.ClearRenderTarget(true, true, Color.clear);
        buffer.SetViewProjectionMatrices(ViewFrame, projection);
        Matrix4x4 fromEye = Matrix4x4.Translate(-shift);
        foreach (Part part in _parts)
        {
            if (!part.Shown)
                continue;
            int count = Mathf.Min(part.Materials.Length, part.Subs);
            for (int s = 0; s < count; s++)
            {
                if (!part.Solid[s])
                    continue;
                HousingLook look = LookOf(part.Materials[s]);
                _block.SetTexture(HousingTexId, look.Colour);
                _block.SetTexture(HousingBumpId, look.Bump);
                _block.SetVector(HousingColorId, look.Tint);
                _block.SetVector(HousingTileId, look.Tile);
                buffer.DrawMesh(MeshOf(part), fromEye * part.FromCamera, _housing, s, 0, _block);
            }
        }
        buffer.Blit(drawn, new RenderTargetIdentifier(housing));
        buffer.ReleaseTemporaryRT(HousingDrawnId);
        Graphics.ExecuteCommandBuffer(buffer);
    }

    private static Mesh MeshOf(Part part) => part.Skin != null ? part.Baked! : part.Mesh!;

    private static void BakeSkins()
    {
        foreach (Part part in _parts)
        {
            if (!part.Shown || part.Skin == null)
                continue;
            if (part.Baked == null)
                part.Baked = new Mesh { name = "K-NVGs-for-Vanilla piece", hideFlags = HideFlags.DontSave };
            part.Skin.BakeMesh(part.Baked, true);
        }
    }

    // A material's own colours, asked for once.
    private static HousingLook LookOf(Material its)
    {
        if (_housingLooks.TryGetValue(its.Pointer, out HousingLook known) && known.Colour != null && known.Bump != null)
            return known;
        Texture? colour = its.HasProperty(ItsTexId) ? its.GetTexture(ItsTexId) : null, bump = its.HasProperty(ItsBumpId) ? its.GetTexture(ItsBumpId) : null;
        Vector4 tint = its.HasProperty(ItsColorId) ? (Vector4)its.GetColor(ItsColorId) : Vector4.one;
        Vector2 tile = colour != null ? its.GetTextureScale(ItsTexId) : Vector2.one, offset = colour != null ? its.GetTextureOffset(ItsTexId) : Vector2.zero;
        HousingLook look = new(colour != null ? colour : Texture2D.grayTexture, bump != null ? bump : Texture2D.normalTexture, tint, new Vector4(tile.x, tile.y, offset.x, offset.y));
        Il2.Once($"Goggles: the housing's {its.name}: colours {(colour != null ? colour.name : "none")}, relief {(bump != null ? bump.name : "none")}.");
        return _housingLooks[its.Pointer] = look;
    }

    // ---- How light it is about the player. ----

    private const float MaskLightSeconds = 0.2f, MaskLightMost = 1f, MaskLightLeast = 0.0004f;
    private static RenderTexture? _maskLight;
    private static bool _maskLightKnown;
    private static readonly int MaskLightId = Shader.PropertyToID("_MaskLight"), MaskFewId = Shader.PropertyToID("_KNvgsVanillaFew"), MaskStepId = Shader.PropertyToID("_MaskStep"), MaskToneId = Shader.PropertyToID("_MaskTone");

    private static void MeasureLight(CommandBuffer buffer, RenderTargetIdentifier frame)
    {
        if (_maskLight == null)
        {
            _maskLight = new RenderTexture(1, 1, 0, RenderTextureFormat.ARGBHalf) { name = "K-NVGs-for-Vanilla light", hideFlags = HideFlags.DontSave };
            _maskLight.Create();
            _maskLightKnown = false;
        }
        float share = _maskLightKnown ? 1f - Mathf.Exp(-Time.deltaTime / MaskLightSeconds) : 1f;
        _maskLightKnown = true;
        RenderTargetIdentifier few = new(MaskFewId);
        buffer.SetGlobalVector(MaskStepId, new Vector4(1f / 8f, 1f / 8f, MaskLightMost, share));
        buffer.SetGlobalVector(MaskToneId, new Vector4(MaskBrightness, MaskBrightness, MaskBrightness, MaskLightLeast));
        buffer.GetTemporaryRT(MaskFewId, 8, 8, 0, FilterMode.Point, RenderTextureFormat.ARGBHalf);
        buffer.Blit(frame, few, _maskLightMaterial, 0);
        buffer.Blit(few, new RenderTargetIdentifier(_maskLight), _maskLightMaterial, 1);
        buffer.ReleaseTemporaryRT(MaskFewId);
        _binocular!.SetTexture(MaskLightId, _maskLight);
    }
}
