using System;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;
using UnityEngine.Rendering;

namespace KNvgsLite;

// The two eyes at the eyepieces: how far each half of the frame's eye stands to its own lens, the map of the lenses as that
// eye sees them, and where across the frame the one eye's view gives way to the other's. Worked out in the view's own frame,
// and drawn, with the mask, only when something of it has changed. (From K-3PS-C 3.0.0's EyepieceLenses.cs.)
internal static partial class LiteGoggles
{
    private const float EyeNear = 0.00001f, LensMapRange = 1f, RayFar = 2f, RayNear = RayFar / 2e5f;
    private const float EyeShift = 0.8f;            // how far each half's eye comes in to its own lens, as a share of the way
    private const float Overscan = 0.06f;           // each eye's view past the middle of the frame, as a share of it
    private const float TubeFieldFade = 5f;         // the field fades out over this past its edge (half the device's FieldDegrees)
    private const float DistortionNear = 0.03f, DistortionFar = 0.15f;   // none at the eyecup; full well back from it
    private const float ApartWidest = 30f, ApartWidestFade = 10f;        // degrees, the two glasses' radii together
    private const float EyeClear = 0.002f;          // m: an eye kept this far before its eyepiece's rim

    private static int[] Ids(params string[] names) => Array.ConvertAll(names, n => Shader.PropertyToID(n));

    private static readonly int[] TubeAxisIds = Ids("_TubeAxis0", "_TubeAxis1", "_TubeAxis2", "_TubeAxis3");
    private static readonly int[] LensPointIds = Ids("_Lens0", "_Lens1", "_Lens2", "_Lens3"), AxisIds = Ids("_Axis0", "_Axis1", "_Axis2", "_Axis3");
    private static readonly int[] LensFloorIds = Ids("_LensFloor0", "_LensFloor1", "_LensFloor2", "_LensFloor3"), PupilIds = Ids("_Pupil0", "_Pupil1", "_Pupil2", "_Pupil3");
    private static readonly int[] EyeIds = Ids("_LeftEye", "_RightEye"), LensIds = Ids("_LeftLens", "_RightLens"), GlassIds = Ids("_LeftGlass", "_RightGlass");
    private static readonly int[] EyeInvVpIds = Ids("_EyeInvVP0", "_EyeInvVP1"), EyePosIds = Ids("_EyePos0", "_EyePos1"), EyeAimIds = Ids("_EyeAim0", "_EyeAim1");
    private static readonly int TubeFieldId = Shader.PropertyToID("_TubeField"), TubeRectId = Shader.PropertyToID("_TubeRect"), TubeUpId = Shader.PropertyToID("_TubeUp");
    private static readonly int NightVisionVpId = Shader.PropertyToID("_NightVisionVP"), OpeningId = Shader.PropertyToID("_Opening"), EyeId = Shader.PropertyToID("_Eye"), OpticsId = Shader.PropertyToID("_Optics");
    private static readonly int OverscanId = Shader.PropertyToID("_Overscan"), SplitId = Shader.PropertyToID("_Split"), EyeSpanId = Shader.PropertyToID("_EyeSpan"), LensClearId = Shader.PropertyToID("_LensClear");
    private static readonly int BareOverId = Shader.PropertyToID("_BareOver"), FusedShareId = Shader.PropertyToID("_FusedShare");

    // The view's frame as a camera's view matrix (Unity's looks down -z).
    private static readonly Matrix4x4 ViewFrame = Matrix4x4.Scale(new Vector3(1f, 1f, -1f));

    private static readonly RenderTexture?[] _lensMaps = new RenderTexture?[2], _glassMaps = new RenderTexture?[2];
    private static readonly Il2CppStructArray<RenderTargetIdentifier>?[] _lensTargets = new Il2CppStructArray<RenderTargetIdentifier>?[2];
    private static Material? _lensMapMaterial;
    private static Mesh? _card;
    private static CommandBuffer? _lensMapBuffer;
    private static int _outWidth = 1, _outHeight = 1;   // the size the frame is shown at
    // What the mask was last drawn for, beside the goggles' own places.
    private static Matrix4x4 _drawnProjection;
    private static float _drawnSplit;
    private static bool _drawnActive;
    private static int _drawnWidth, _drawnHeight, _drawings, _laidFrames;

    private static Vector3 Forward(int tube) => ((Vector3)_lensPlaces[tube].GetColumn(2)).normalized;
    private static Vector3 Place(int tube) => _lensPlaces[tube].GetColumn(3);
    private static Vector3 Glass(int tube) => _lensPlaces[tube].MultiplyPoint3x4(_lensFloors[tube]);
    private static float Scale => _slotFromCamera.GetColumn(0).magnitude;

    // Where a tube looks: along its lens's axis, or its side tube as far outward as the real one.
    private static Vector3 FieldAxis(int tube)
    {
        Vector3 axis = -Forward(tube);
        if (_device.SideDegrees <= 0f || (tube & 1) == 0)
            return axis;
        Vector3 centre = -Forward(tube - 1);
        return Quaternion.AngleAxis(_device.SideDegrees, Vector3.Cross(centre, axis)) * centre;
    }

    private static void PrepareEyes(Camera camera)
    {
        Matrix4x4 steady = camera.nonJitteredProjectionMatrix;
        float scale = Scale;
        FitMount(scale);
        bool sameView = Near(steady, _drawnProjection) && _split == _drawnSplit && Active == _drawnActive && _outWidth == _drawnWidth && _outHeight == _drawnHeight
            && Array.TrueForAll(_housings, t => t != null && t.IsCreated()) && Array.TrueForAll(_lensMaps, t => t != null && t.IsCreated()) && Array.TrueForAll(_glassMaps, t => t != null && t.IsCreated());
        _laidFrames++;
        if (!_maskStale && sameView)
            return;
        (_drawnProjection, _drawnSplit, _drawnActive, _drawnWidth, _drawnHeight) = (steady, _split, Active, _outWidth, _outHeight);
        _maskStale = false;
        _drawings++;
        BakeSkins();
        foreach (Part part in _parts)
            (part.At, part.WasShown) = (part.FromCamera, part.Shown);

        Material composite = _binocular!;
        composite.SetMatrix(NightVisionVpId, steady * ViewFrame);
        for (int i = 0; i < 4; i++)
            composite.SetVector(TubeAxisIds[i], FieldAxis(i));
        float halfField = _device.FieldDegrees * 0.5f;
        composite.SetVector(TubeFieldId, new Vector4(Mathf.Cos((halfField + TubeFieldFade) * Mathf.Deg2Rad), Mathf.Cos(halfField * Mathf.Deg2Rad), 0f, 0f));
        composite.SetVector(TubeRectId, Vector4.zero);
        composite.SetVector(TubeUpId, Vector3.up);

        // Which eyecup is the left one; each eye moved toward its own lens, as far as the goggles are down.
        float a = Place(CentreLensA).x, b = Place(CentreLensB).x;
        int leftTube = a <= b ? CentreLensA : CentreLensB, rightTube = a <= b ? CentreLensB : CentreLensA;
        float comesIn = EyeShift * _split;
        Vector3 leftShift = KeptClear(leftTube, Vector3.right * (Mathf.Min(a, b) * comesIn), scale), rightShift = KeptClear(rightTube, Vector3.right * (Mathf.Max(a, b) * comesIn), scale);

        // The two glasses standing apart on the screen: each then shows its tube's whole field about its own middle. As one
        // round field where they meet, the lines of sight are the screen's.
        Vector3 leftGlass = Glass(leftTube), rightGlass = Glass(rightTube);
        Vector3 leftLine = (leftGlass - leftShift).normalized, rightLine = (rightGlass - rightShift).normalized;
        float Radius(int tube, Vector3 glass, Vector3 shift) => Mathf.Atan2(_lensFloors[tube].w * scale, Mathf.Max((glass - shift).magnitude, 1e-4f));
        float together = Radius(leftTube, leftGlass, leftShift) + Radius(rightTube, rightGlass, rightShift);
        float apart = together <= 1e-4f ? 0f : Mathf.SmoothStep(0f, 1f, (Vector3.Angle(leftLine, rightLine) * Mathf.Deg2Rad / together - 0.8f) / 0.2f)
            * (1f - Mathf.SmoothStep(0f, 1f, (together * Mathf.Rad2Deg - ApartWidest) / ApartWidestFade));
        // (Not while they are still turned well away, on their way down.)
        float Aimed(Vector3 axis, Vector3 line) => apart * Mathf.Clamp01(_split) * (1f - Mathf.SmoothStep(0f, 1f, (Vector3.Angle(axis, line) - 25f) / 15f));
        Vector3 leftAxis = -Forward(leftTube), rightAxis = -Forward(rightTube);
        composite.SetVector(EyeAimIds[0], (leftAxis - leftLine) * Aimed(leftAxis, leftLine));
        composite.SetVector(EyeAimIds[1], (rightAxis - rightLine) * Aimed(rightAxis, rightLine));

        float split = Mathf.Clamp(0.5f * (Across(steady, leftGlass - leftShift) + Across(steady, rightGlass - rightShift)), 0.2f, 0.8f);
        MeasureReach(scale);
        composite.SetFloat(SplitId, split);
        composite.SetFloat(OverscanId, Overscan);
        composite.SetVector(EyeSpanId, new Vector4(1f, 1f, 0f, 0f));
        composite.SetFloat(LensClearId, 1f);
        composite.SetVector(BareOverId, Vector4.zero);
        composite.SetFloat(FusedShareId, 0f);

        Matrix4x4 projection = Planes(steady, EyeNear, LensMapRange), inverse = (Planes(steady, RayNear, RayFar) * ViewFrame).inverse;
        for (int side = 0; side < 2; side++)
        {
            Vector3 shift = side == 0 ? leftShift : rightShift;
            RenderTexture lensMap = Target(_lensMaps, side, 24, RenderTextureFormat.ARGB32, "K-NVGs-Lite lens map");
            RenderTexture glassMap = Target(_glassMaps, side, 0, RenderTextureFormat.RG16, "K-NVGs-Lite glass map");
            DrawLensMap(side, lensMap, glassMap, shift, projection, scale);
            DrawHousing(side, shift, projection);
            int tube = side == 0 ? leftTube : rightTube;
            composite.SetTexture(EyeIds[side], _housings[side]);
            composite.SetTexture(LensIds[side], lensMap);
            composite.SetTexture(GlassIds[side], glassMap);
            composite.SetMatrix(EyeInvVpIds[side], inverse);
            composite.SetVector(EyePosIds[side], new Vector4(shift.x, shift.y, shift.z, Mathf.InverseLerp(DistortionNear, DistortionFar, (Place(tube) - shift).magnitude / scale)));
        }
        if (_split >= 0.999f && _drawnNoted != _device.Node)
        {
            _drawnNoted = _device.Node;
            Plugin.Log?.LogInfo($"Goggles: the mask of {_device.Node} drawn at {_outWidth}x{_outHeight}, {_parts.FindAll(p => p.Shown).Count} of {_parts.Count} parts, met at {split:0.00}; "
                + $"the lenses {leftGlass.x * 1000f:0} and {rightGlass.x * 1000f:0} mm across, {leftGlass.y * 1000f:0} mm up, {leftGlass.z * 1000f:0} mm away; {_drawings} drawings so far; "
                + string.Join(", ", _parts.ConvertAll(p => p.Renderer.name + (p.Shown ? "" : " (not)"))) + ".");
        }
    }

    private static string? _drawnNoted;

    // A projection with other near and far planes.
    private static Matrix4x4 Planes(Matrix4x4 projection, float near, float far)
    {
        projection.m22 = -(far + near) / (far - near);
        projection.m23 = -2f * far * near / (far - near);
        return projection;
    }

    // An eye kept out of its eyepiece: held before the rim.
    private static Vector3 KeptClear(int tube, Vector3 shift, float scale)
    {
        Vector3 axis = Forward(tube);
        float along = Vector3.Dot(shift - Place(tube), axis), least = ((_device.CupYields ? 0f : Mathf.Max(_device.RimHeight, 0f)) + EyeClear) * scale;
        return along >= least ? shift : shift + axis * ((least - along) * Mathf.Clamp01(_split));
    }

    private static float Across(Matrix4x4 projection, Vector3 to) => to.z <= 1e-4f ? 0.5f : 0.5f + 0.5f * projection.m00 * to.x / to.z;

    // Whether the goggles can be brought to the eye by the player: then it has to be where the eyepiece is seen into.
    private static bool PupilSet => _wornMount != null;

    // What the mount cannot make up for of the eye's height over the eyepieces is not held against them, up to PupilBeyond.
    private const float PupilBeyond = 0.02f;
    private static float _pupilLift;

    private static void MeasureReach(float scale)
    {
        _pupilLift = 0f;
        if (!PupilSet)
            return;
        Vector3 axis = Forward(CentreLensA);
        float above = Vector3.Dot(-Place(CentreLensA), (Vector3.up - axis * axis.y).normalized) / scale;
        _pupilLift = Mathf.Clamp(_wornMount!.OutOfReach(above), -PupilBeyond, PupilBeyond);
    }

    // The middle of a lens's exit pupil, from the eye that looks (the origin): an eye relief out on its axis; for an eye nearer
    // than that, where the eye is.
    private static Vector3 PupilAt(Vector3 point, Vector3 axis, float scale)
    {
        if (!PupilSet)
            return point + axis * (EyeRelief * scale);
        float away = Vector3.Dot(-point, axis);
        Vector3 across = (Vector3.right - axis * axis.x).normalized;
        float aside = Mathf.Clamp(Vector3.Dot(-point, across), -PupilAcross * scale, PupilAcross * scale);
        return point + axis * Mathf.Clamp(away, 0f, EyeRelief * scale) + across * aside + (Vector3.up - axis * axis.y).normalized * (_pupilLift * scale);
    }

    // A mount never set, worn for the first time: brought to the eye (MountRig.Fit), on their way down already.
    private static void FitMount(float scale)
    {
        if (_mountBroken || _wornMount == null || !_wornMount.Fitting || !Active && !BinocularOn || _player?.ProceduralWeaponAnimation is { IsAiming: true })
            return;
        Vector3 axis = Forward(CentreLensA), eye = -Place(CentreLensA);
        bool down = _split >= 0.999f;
        if (!down)
        {
            if (!TurnLeft(out Quaternion turn, out Vector3 hinge))
                return;
            axis = turn * axis;
            eye = -(hinge + turn * (-eye - hinge));
        }
        float away = Vector3.Dot(eye, axis);
        float rim = _device.CupYields ? 0f : Mathf.Max(_device.RimHeight, 0f);
        _wornMount.Fit(Vector3.Dot(eye, (Vector3.up - axis * axis.y).normalized) / scale, Mathf.Asin(Mathf.Clamp(axis.y, -1f, 1f)) * Mathf.Rad2Deg,
            away / scale, Mathf.Max(EyeRelief, rim + EyeClear), down, quick: !Active);
    }

    // The turn the game has still to give the goggles until they are down, and about where, in the view's frame.
    private static bool TurnLeft(out Quaternion turn, out Vector3 hinge)
    {
        turn = Quaternion.identity;
        hinge = default;
        if (_rotator == null || !_flipSeenMoving || _rotator.RotatedTransform is not { } turned || turned == null || turned.parent is not { } frame || frame == null)
            return false;
        Quaternion off = _rotator.OffRotation, on = _rotator.OnRotation;
        Quaternion now = Quaternion.Slerp(off, on, _rotatorReversed ? 1f - _split : _split);
        Quaternion world = _slotFromCamera.rotation * Quaternion.Inverse(_slot!.rotation) * frame.rotation;
        turn = world * ((_rotatorReversed ? off : on) * Quaternion.Inverse(now)) * Quaternion.Inverse(world);
        hinge = _slotFromCamera.MultiplyPoint3x4(_slot.InverseTransformPoint(turned.position));
        return true;
    }

    private static void DrawLensMap(int side, RenderTexture target, RenderTexture glass, Vector3 shift, Matrix4x4 projection, float scale)
    {
        Material material = _lensMapMaterial!;
        CommandBuffer buffer = _lensMapBuffer ??= new CommandBuffer { name = "K-NVGs-Lite lens map" };
        buffer.Clear();
        buffer.SetRenderTarget(_lensTargets[side] ??= new Il2CppStructArray<RenderTargetIdentifier>(new[] { new RenderTargetIdentifier(target), new RenderTargetIdentifier(glass) }), new RenderTargetIdentifier(target));
        buffer.ClearRenderTarget(true, true, Color.clear);
        // From the eye: it is the origin. (Each side's own numbers: the buffer is run at once.)
        for (int i = 0; i < 4; i++)
        {
            Vector3 point = Place(i) - shift;
            material.SetVector(LensPointIds[i], new Vector4(point.x, point.y, point.z, _lensFloors[i].w * scale));
            material.SetVector(LensFloorIds[i], Glass(i) - shift);
            material.SetVector(AxisIds[i], Forward(i));
            material.SetVector(PupilIds[i], PupilAt(point, Forward(i), scale));
        }
        float cardHeight = (_device.RimHeight + _device.CardRaise + 0.001f) * scale, rimRadius = _device.RimRadius * scale;
        if (_device.CupYields)
        {
            // A soft eyecup gives against the face, and the eye may be within it: the card then just before the eye.
            float eyeAbove = Mathf.Min(Vector3.Dot(shift - Place(CentreLensA), Forward(CentreLensA)), Vector3.Dot(shift - Place(CentreLensB), Forward(CentreLensB)));
            if (eyeAbove < cardHeight + 0.0015f * scale)
            {
                cardHeight = Mathf.Max(eyeAbove - 0.0015f * scale, 0.0003f * scale);
                rimRadius = 1000f;
            }
        }
        material.SetVector(OpeningId, new Vector4(_device.OpeningRadius * scale, rimRadius, _device.RimHeight * scale, 0f));
        material.SetVector(EyeId, Vector4.zero);
        material.SetVector(OpticsId, new Vector4(EyeRelief * scale, (PupilSet ? SetExitPupil : ExitPupil) * scale, (PupilSet ? SetExitPupilEdge : ExitPupilEdge) * scale, RimLight));
        buffer.SetViewProjectionMatrices(ViewFrame, projection);
        Matrix4x4 fromEye = Matrix4x4.Translate(-shift);
        foreach (Part part in _parts)
        {
            if (!part.Shown)
                continue;
            for (int s = 0; s < part.Subs; s++)
                buffer.DrawMesh(MeshOf(part), fromEye * part.FromCamera, material, s, 0);
        }
        Vector3 up = ((Vector3)(_slotFromCamera * _bodyPlaced!.InRoot()).GetColumn(2)).normalized;
        for (int centre = CentreLensA; centre <= CentreLensB; centre += CentreLensB - CentreLensA)
        {
            Vector3 normal = (Forward(centre) + Forward(centre + 1)).normalized;
            Vector3 middle = (Place(centre) + Place(centre + 1)) * 0.5f - shift + normal * cardHeight;
            Vector2 size = _device.CardSize * scale;
            buffer.DrawMesh(_card, Matrix4x4.TRS(middle, Quaternion.LookRotation(normal, up), new Vector3(size.x, size.y, 1f)), material, 0, 1);
        }
        if (!Active)
        {
            // The tubes off: the glass is there, dark, and nothing is seen through it.
            buffer.SetRenderTarget(new RenderTargetIdentifier(target));
            buffer.ClearRenderTarget(false, true, Color.clear);
        }
        Graphics.ExecuteCommandBuffer(buffer);
    }

    private static RenderTexture Target(RenderTexture?[] targets, int side, int depth, RenderTextureFormat format, string name)
    {
        RenderTexture? target = targets[side];
        if (target != null && target.width == _outWidth && target.height == _outHeight)
        {
            if (!target.IsCreated())
                target.Create();
            return target;
        }
        Drop(ref targets[side]);
        _lensTargets[side] = null;
        target = new RenderTexture(_outWidth, _outHeight, depth, format) { name = name + (side == 0 ? " left" : " right"), hideFlags = HideFlags.DontSave };
        target.Create();
        targets[side] = target;
        return target;
    }

    private static void Drop(ref RenderTexture? texture)
    {
        if (texture is not null && texture != null)
        {
            texture.Release();
            UnityEngine.Object.Destroy(texture);
        }
        texture = null;
    }
}
