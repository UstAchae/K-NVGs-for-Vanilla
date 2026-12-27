using System;
using System.Collections.Generic;
using System.Linq;
using Comfort.Common;
using EFT;
using EFT.CameraControl;
using EFT.InventoryLogic;
using EFT.Visual;
using UnityEngine;

namespace KNvgsVanilla;

// The goggles worn: found on the player's model, how far they are flipped down and how bright their tubes are. The game's own
// filter over the frame, and its mask, are left out meanwhile. (From K-3PS-C 3.0.0's EyepieceWorn.cs.)
internal static partial class VanillaGoggles
{
    internal static bool Enabled = true, EyepieceGlow;
    internal static bool Active { get; private set; }
    internal static bool On => Enabled && !_broken && !_otherOn && Time.frameCount > _otherOffFrame + HandOverFrames;

    // K-3PS-C beside this mod: while its master switch is on the goggles are its own. As it is turned off it hands everything
    // back in its next frame, and this mod begins a few after; as it is turned on this mod lets go at once, before the other's
    // next frame, so neither ever takes what the other has changed for the game's own.
    private const int HandOverFrames = 3;
    private static bool _otherOn;
    private static int _otherOffFrame = -1000;

    internal static void OtherIs(bool on, bool atStart)
    {
        if (atStart)
        {
            _otherOn = on;
            return;
        }
        if (on == _otherOn)
            return;
        _otherOn = on;
        Plugin.Log?.LogInfo($"K-3PS-C's master switch turned {(on ? "on: the goggles are its own" : "off: the goggles are this mod's")}.");
        if (!on)
        {
            _otherOffFrame = Time.frameCount;
            return;
        }
        try
        {
            LetGo();
        }
        catch (Exception e)
        {
            Plugin.Log?.LogError($"Goggles: letting go for K-3PS-C failed: {e}");
        }
    }

    private static void LetGo()
    {
        bool above = _aboveUntil >= 0f;
        _aboveUntil = _goingUntil = _heatGoingUntil = _holdFilterUntil = -1f;
        if (_held || above)
        {
            _held = false;
            Release();
        }
        KeepShadersPlain(false);
        HideoutGear.Release(MainPlayer);
    }

    private const int CentreLensA = 0, CentreLensB = 2;   // each eyecup's first lens; which is left is decided against the view
    private const int SearchFrames = 30, UnknownFrames = 300;
    private const float HoldFilterSeconds = 3f, FlipSettleSeconds = 3f;
    private const float WarmUp = 0.15f, Strike = 0.45f, Afterglow = 0.025f, Stagger = 0.12f;   // the tubes' switching on and off (s; the output struck at)
    private const float LensBrightness = 1.15f, GlowStrength = 0.55f;
    private const float Distortion = 0.1f, FieldEdge = 25f;   // pincushion: the share by which a line of sight at FieldEdge looks nearer the axis

    private static readonly int PowerId = Shader.PropertyToID("_Power"), LampId = Shader.PropertyToID("_Lamp");
    private static readonly int TubePowerId = Shader.PropertyToID("_TubePower"), TubeMottleId = Shader.PropertyToID("_TubeMottle");

    private static Device _device = null!;          // (not from the list here: the files' statics are made in no set order)
    private static Transform? _body;                // the goggles' own node: the tubes are given in its frame
    private static NightVisionDevice? _worn;        // the game's component over it
    private static CurveRotator? _rotator;
    private static Transform? _head;
    private static float _split;                    // how far the goggles are down before the eyes
    private static int _searchedFrame = -1000;
    private static IntPtr _unknown;                 // the item worn whose model is none of ours: not looked for as often
    private static bool _ready, _alreadyOn, _held;

    private static bool BinocularOn => _split > 0.001f && _body != null;
    private static bool HoldFilter => Time.time < _holdFilterUntil && !_ready;
    // The game's filter to be left out: with goggles of this mod's on the head, up or down, also while the game's switching and
    // theirs are a moment apart; and as they are taken off while on, until the game's own switching is through.
    // Always with thermal goggles worn: what is left of the night vision of a pair changed for them is nobody's (SwitchOffLeft).
    // (Night vision's; thermal goggles': HeatOff.)
    private static bool FilterOff => Overhead || _held && (Time.time < _goingUntil || _heat || (Active || BinocularOn || _ready || HoldFilter));
    private static bool Overhead => Time.time < _aboveUntil;
    private static float _aboveUntil = -1f;
    private static float _holdFilterUntil = -1f, _goingUntil = -1f, _heatGoingUntil = -1f;

    private static int _readFrame = -1;
    private static Player? _player;
    private static Camera? _camera;

    private static void Read()
    {
        if (_readFrame == Time.frameCount)
            return;
        _readFrame = Time.frameCount;
        GameWorld? world = Singleton<GameWorld>.Instance;
        _player = world != null ? world.MainPlayer : null;
        _camera = CameraManager.Exist ? CameraManager.Instance?.Camera : null;
    }

    internal static Player? MainPlayer
    {
        get
        {
            Read();
            return _player;
        }
    }

    private static Camera? GameCamera
    {
        get
        {
            Read();
            return _camera != null ? _camera : null;
        }
    }

    private static NightVisionController? Filter() =>
        CameraManager.Exist ? CameraManager.Instance?.EffectsController?.TryCast<EmptyEffectController>()?._nightVisionController : null;

    internal static void LateUpdate()
    {
        Read();
        Player? player = _player;
        HideoutPlayer? hideout = player != null ? AsHideout(player) : null;
        bool first = player != null && player.IsYourPlayer && player.PointOfView == EPointOfView.FirstPerson;
        if (hideout is not null)
        {
            if (On)
            {
                // (The model ready before the player walks in.)
                HideoutGear.Update(player!);
                if (first && !_held)
                    HideoutNight.LookNow();
                if (first)
                    HideoutNight.Update(player!);
            }
            else
                HideoutGear.Release(player);
        }
        if (!On || !first)
        {
            if (_held)
            {
                _held = false;
                _goingUntil = _heatGoingUntil = _holdFilterUntil = -1f;
                Release();
                // Out to the hideout seen from above with the goggles on: the game's own goes out over the next moment, unseen.
                if (On && hideout is not null)
                    _aboveUntil = Time.time + HoldFilterSeconds;
            }
            if (_aboveUntil < 0f)
                return;
            ThermalVisionController? heat = HeatFilter();
            if (!On || Time.time >= _aboveUntil || Filter() is not { On: true } && heat is not { On: true })
                _aboveUntil = -1f;
            HoldHeat(heat, Overhead);
            KeepSharp(Filter(), Overhead);
            KeepAmbient(Overhead);
            return;
        }
        _aboveUntil = -1f;
        _held = true;
        EaseAim(player!);
        Update(player!);
        KeepSharp(Filter(), FilterOff);
        KeepAmbient(FilterOff);
    }

    private static void Update(Player player)
    {
        Goggles item = new(player.NightVisionObserver?.Component, player.ThermalVisionObserver?.Component);
        _heat = item.Heat != null;
        if (!LoadShaders())
        {
            if (!_bundleFailed)
                _holdFilterUntil = Time.time + HoldFilterSeconds;
            return;
        }
        NightVisionController? night = Filter();
        ThermalVisionController? thermal = HeatFilter();
        bool nightOn = night is { On: true }, heatOn = thermal is { On: true };
        if (_body is null && !item.There && !nightOn && !heatOn && !_heatHeld)
            return;
        bool gone = _body == null || !_body.gameObject.activeInHierarchy || !Il2.Same(_body.root, player.transform.root) || item.There && item.Pointer != _attachedFor;
        if (!gone && Dark && Time.frameCount % CupFrames == 0 && CupsChanged())
            gone = true;
        if (gone && _body is not null)
        {
            bool heat = _device.Thermal;
            Release();
            if (!heat && nightOn)
                _goingUntil = Time.time + HoldFilterSeconds;
            if (heat && heatOn)
                _heatGoingUntil = Time.time + HoldFilterSeconds;
            _searchedFrame = -1000;
        }
        if (!nightOn)
            _goingUntil = -1f;
        if (!heatOn)
            _heatGoingUntil = -1f;
        if (_body is null && item.There)
        {
            // (A moment held off as another pair is on: its model comes a little after.)
            if (item.Pointer != _unknown && item.Pointer != _soughtFor)
            {
                _soughtFor = item.Pointer;
                _holdFilterUntil = Time.time + HoldFilterSeconds;
                _searchedFrame = -1000;
            }
            int every = item.Pointer == _unknown ? UnknownFrames : HoldFilter ? 1 : SearchFrames;
            if (Time.frameCount - _searchedFrame >= every)
            {
                _searchedFrame = Time.frameCount;
                if (FindDevice(player, item, out Device kind, out NightVisionDevice? worn, out bool unknown) is { } found)
                {
                    Attach(found, kind, worn, player, item);
                    _attachedFor = item.Pointer;
                }
                if (unknown)
                {
                    _unknown = item.Pointer;
                    _holdFilterUntil = _goingUntil = _heatGoingUntil = -1f;
                }
            }
        }
        bool present = _body is not null;
        GameEffect filter = _heat ? new(null, thermal) : new(night, null);
        _ready = present && filter.There && ImageReady;
        bool switchedOn = _ready && item.Togglable is { On: true };
        _split = _ready ? FlipProgress(switchedOn) : 0f;
        if (!switchedOn)
            _alreadyOn = false;
        KeepInStep(player, item, filter, switchedOn);
        SwitchOffLeft(nightOn && item.Night == null ? new(night, null) : heatOn && item.Heat == null ? new(null, thermal) : default);
        bool filterOn = filter.On;
        // The picture comes on once the goggles are down and the game's own switching is through, as in the vanilla view.
        bool powered = switchedOn && !Dark && _split >= 0.999f && filterOn && (_alreadyOn || !filter.InProcessSwitching);
        float power = present ? Power(powered) : 0f;
        bool was = Active;
        Active = _ready && (powered || power > 0.01f && filterOn);
        if (was && !Active)
            Plugin.Log?.LogInfo($"Goggles: switched off; the mask was drawn {_drawings} times for {_laidFrames} frames.");
        if (Active)
            Il2.Once($"Goggles: {_device.Node}'s tubes on.");
        _thermalNow = Active && _heat && _device.Thermal && _split >= 0.999f;
        HoldHeat(thermal, HeatOff && !_thermalNow);
        KeepAirLightsOff(_thermalNow);
        UpdateThermalKeys(_thermalNow);
        WarmMachines(_thermalNow);
        KeepGlow(present ? _worn : null);
        if (present)
            UpdateMount(player);
    }

    private static IntPtr _soughtFor;
    private static IntPtr _attachedFor;   // the item heard of as they were found (told by this and not by the model's own: that may be another copy, and they were then found anew each frame)

    private static HideoutPlayer? _hideout;
    private static IntPtr _askedOf;

    private static HideoutPlayer? AsHideout(Player player)
    {
        if (player.Pointer != _askedOf)
        {
            _askedOf = player.Pointer;
            _hideout = player.TryCast<HideoutPlayer>();
        }
        return _hideout;
    }

    private static readonly EquipmentSlot[] FaceSlots = { EquipmentSlot.Headwear, EquipmentSlot.FaceCover, EquipmentSlot.Eyewear };

    private static Transform? FindDevice(Player player, Goggles item, out Device kind, out NightVisionDevice? worn, out bool unknownModel)
    {
        unknownModel = false;
        kind = Devices[0];
        worn = null;
        PlayerBody? body = player.PlayerBody;
        if (body == null)
            return null;
        string unknown = "";
        Transform? other = null;
        foreach (EquipmentSlot slot in FaceSlots)
        {
            if (!body.SlotViews.TryGetByKey(slot, out PlayerBody.SlotView? view) || view == null || view.Model == null)
                continue;
            if (item.Heat != null)
            {
                if (HeatOn(view.Model, out kind) is { } screen)
                    return screen;
                continue;
            }
            foreach (NightVisionDevice device in view.Model.GetComponentsInChildren<NightVisionDevice>(true))
            {
                bool its = Il2.Same(device._nightVision, item.Night);
                if ((its || other == null) && KnownOn(device, out Device known) is { } node)
                {
                    kind = known;
                    worn = device;
                    if (its)
                        return node;
                    other = node;
                }
                unknown = device.name;
            }
        }
        if (other != null)
            return other;
        unknownModel = unknown.Length > 0;
        if (unknownModel)
            Il2.Once($"Goggles: those worn ({unknown}) are not in this mod yet; they are the game's own.");
        return null;
    }

    // Thermal goggles, by their node's name alone: the T-7's prefab has no component of the game's for them.
    private static Transform? HeatOn(GameObject model, out Device kind)
    {
        foreach (Transform node in model.GetComponentsInChildren<Transform>(true))
        {
            string name = node.name;
            foreach (Device known in Devices)
            {
                if (!known.Thermal || name != known.Node || !node.gameObject.activeInHierarchy)
                    continue;
                kind = known;
                return node;
            }
        }
        kind = Devices[0];
        return null;
    }

    // Justachae's fusion goggles without its addon for this mod (the user's, 2026-12-27): their housing before the eyes, the
    // lenses black, nothing of the game's picture or mask. Read by Justachae too, by name, so that its thermal picture is not
    // laid over the screen then.
    private const string AddonName = "UstAchae.Justachae.Vanilla";
    private const int CupFrames = 15;
    private static bool _addonThere;
    private static bool AddonThere => _addonThere = _addonThere || Array.Exists(AppDomain.CurrentDomain.GetAssemblies(), a => a.GetName().Name == AddonName);
    private static bool Dark => _device.Fusion && !_addonThere;
    internal static bool FusionDark => _held && (_body is not null ? Dark : HoldFilter && !_addonThere);

    private static Transform? KnownOn(Component device, out Device kind)
    {
        foreach (Transform node in device.GetComponentsInChildren<Transform>(true))
        {
            string name = node.name;
            foreach (Device known in Devices)
            {
                if (name != known.Node || !node.gameObject.activeInHierarchy)
                    continue;
                // (The fusion goggles are Justachae's: its addon for this mod takes them up. Without it they are drawn here, dark.)
                if (known.Fusion && (AddonThere || known.CupNode.Length > 0 && HasCups(node, known) == known.CupOff))
                    continue;
                kind = known;
                return FrameOf(node, known, device.transform);
            }
        }
        kind = Devices[0];
        return null;
    }

    // The node the lenses' places are given in: the goggles' own, or for the PVS-31A the bridge between its pods.
    private static Transform FrameOf(Transform node, Device kind, Transform within)
    {
        if (kind.Frame != null)
        {
            foreach (Transform other in within.GetComponentsInChildren<Transform>(true))
            {
                if (other.name == kind.Frame)
                    return other;
            }
        }
        return node;
    }

    private static T? Above<T>(Transform from) where T : Component
    {
        for (Transform? at = from; at != null; at = at.parent)
        {
            T? found = at.GetComponent<T>();
            if (found != null)
                return found;
        }
        return null;
    }

    private static void Attach(Transform body, Device kind, NightVisionDevice? device, Player player, Goggles item)
    {
        Transform? head = player.PlayerBones?.Head?.Original;
        if (head == null)
            return;
        _device = kind;
        _body = body;
        _worn = device;
        _head = head;
        _alreadyOn = (device != null ? device._nightVision?.Togglable : item.Togglable) is { On: true };
        _rotator = Above<CurveRotator>(body);
        if (!BindPlaces())
        {
            Il2.Once("Goggles: they do not hang on the player's head; they are left to the game.");
            _body = null;
            _unknown = item.Pointer;
            return;
        }
        Plugin.Log?.LogInfo($"Goggles: {kind.Node} found on the head, under {_slot!.name}; {(_rotator != null ? "it flips" : "it does not flip")}; {_parts.Count} parts.");
    }

    private static void Release()
    {
        _ready = Active = _direct = false;
        ReleaseThermal();
        ReleaseIrLights();
        ReleaseBeams();
        ReleaseSightPicture();
        ReleaseMount();
        KeepGlow(null);
        KeepAmbient(false);
        KeepSharp(Filter(), false);
        Array.Clear(_warm);
        Array.Clear(_power);
        _switched = false;
        ReleasePlaces();
        _body = null;
        _worn = null;
        _head = null;
        _rotator = null;
        _rotatorReversed = _flipWasOn = _flipSeenMoving = false;
        _flipTarget = -1f;
        _split = 0f;
        _soughtFor = _unknown = IntPtr.Zero;
        ReleaseTargets();
    }

    // How far the goggles are flipped down, by the game's own turning of them: 0 up, 1 before the eyes. Which end of the
    // turning is down is learnt from the way it goes when they are switched on.
    private static bool _rotatorReversed, _flipWasOn, _flipSeenMoving;
    private static float _flipTarget = -1f, _flipOnSince;

    private static float FlipProgress(bool on)
    {
        if (_rotator == null)
            return on ? 1f : 0f;
        if (on && _alreadyOn && !_flipSeenMoving && !_rotator._rotating)
            return 1f;
        float t = _rotator._t;
        AnimationCurve? curve = _rotator.AnimationCurve;
        float eased = Mathf.Clamp01(curve != null ? curve.Evaluate(t) : t);
        float target = _rotator._targetT;
        if (on != _flipWasOn)
        {
            _flipWasOn = on;
            _flipOnSince = Time.time;
        }
        if (target != _flipTarget)
        {
            if (_flipTarget >= 0f)
            {
                _rotatorReversed = on == target < 0.5f;
                _flipSeenMoving = true;
            }
            _flipTarget = target;
        }
        else if (on && !_flipSeenMoving && !_rotator._rotating && Time.time - _flipOnSince > FlipSettleSeconds)
            _rotatorReversed = eased < 0.5f;
        return _rotatorReversed ? 1f - eased : eased;
    }

    // Goggles already on as a raid begins: the game's night vision may not have heard of it. Told again, then switched here.
    private const float StepSeconds = 0.25f;
    private const int ToldFirst = 2, MostTries = 20;
    private static float _apartSince = -1f;
    private static int _tries;

    // An effect of the game's still on with none of its goggles worn (changed for others in the inventory): switched off.
    private static float _leftSince = -1f;

    private static void SwitchOffLeft(GameEffect left)
    {
        if (!left.There || left.InProcessSwitching)
        {
            _leftSince = -1f;
            return;
        }
        if (_leftSince < 0f)
            _leftSince = Time.time;
        if (Time.time - _leftSince < StepSeconds)
            return;
        _leftSince = -1f;
        left.Heat?.StartSwitch(false);
        left.Night?.StartSwitch(false);
        Il2.Once($"Goggles: the game's {(left.Heat != null ? "thermal" : "night vision")} was still on with none worn; switched off.");
    }

    private static void KeepInStep(Player player, Goggles item, GameEffect filter, bool switchedOn)
    {
        if (!_ready || !item.There || !filter.There || filter.On == switchedOn)
        {
            _apartSince = -1f;
            _tries = 0;
            return;
        }
        if (filter.InProcessSwitching || _apartSince < 0f && !_alreadyOn)
        {
            _apartSince = Time.time;
            return;
        }
        if (Time.time - _apartSince < StepSeconds || _tries >= MostTries)
            return;
        _apartSince = Time.time;
        _tries++;
        if (_tries == 1)
            Plugin.Log?.LogInfo($"Goggles: they are {(switchedOn ? "on" : "off")} and the game's {(_heat ? "thermal" : "night vision")} is not; told again.");
        if (_tries <= ToldFirst)
        {
            if (_heat)
                player.ThermalVisionObserver?.OnSet();
            else
                player.NightVisionObserver?.OnSet();
            return;
        }
        if (filter.Heat != null)
        {
            if (switchedOn && item.Heat?.Template != null)
                filter.Heat.ApplyTemplate(item.Heat.Template);
            filter.Heat.StartSwitch(switchedOn);
        }
        else if (filter.Night != null)
        {
            if (switchedOn && item.Night?.Template != null)
                filter.Night.ApplyTemplate(item.Night.Template.Cast<INightVisionComponentTemplate>());
            filter.Night.StartSwitch(switchedOn);
        }
    }

    // The game's near blur with its night vision on ran over the edge of the picture in the lenses: left out meanwhile.
    private static bool _sharp;

    private static void KeepSharp(NightVisionController? filter, bool ours)
    {
        if (ours == _sharp)
            return;
        _sharp = ours;
        filter?._depthOfField?.Apply(!ours && filter.On);
    }

    internal static void BlurPrefix(DepthOfFieldController __instance, ref bool isOn)
    {
        GamePatches.Ran[(int)GamePatches.Id.NightBlur] = true;
        if (isOn && _sharp && Il2.Same(__instance, Filter()?._depthOfField))
            isOn = false;
    }

    // What is seen past the goggles is lit as for the naked eye: the level's own light, not the night vision's.
    private static bool _ambientHeld;

    private static void KeepAmbient(bool hold)
    {
        if (!hold && !_ambientHeld)
            return;
        LevelSettings? level = Singleton<LevelSettings>.Instance;
        if (level == null)
        {
            _ambientHeld = false;
            return;
        }
        if (!hold)
        {
            _ambientHeld = false;
            if (Filter() is { On: true })
                level.AmbientType = AmbientType.NightVision;
            return;
        }
        if (level.AmbientType == AmbientType.Default)
            return;
        _ambientHeld = true;
        level.AmbientType = AmbientType.Default;
    }

    // Each tube's output: struck a moment after the switch, each on its own, up over a moment, and gone like phosphor.
    private static readonly float[] _warm = new float[4], _power = new float[4], _lag = new float[4];
    private static bool _switched;
    private static float _sinceSwitch;

    private static float Power(bool on)
    {
        if (on != _switched)
        {
            _switched = on;
            _sinceSwitch = 0f;
            for (int i = 0; i < 4; i++)
                _lag[i] = UnityEngine.Random.value * Stagger;
        }
        if (on && _alreadyOn)
        {
            Array.Fill(_warm, 1f);
            Array.Clear(_lag);
        }
        _sinceSwitch += Time.deltaTime;
        Vector4 power = Vector4.zero, mottle = Vector4.zero;
        float brightest = 0f;
        for (int i = 0; i < 4; i++)
        {
            bool reached = _sinceSwitch >= _lag[i];
            if (on && reached)
            {
                _warm[i] = Mathf.Min(_warm[i] + Time.deltaTime / WarmUp, 1f);
                _power[i] = _warm[i] < 1f ? (Strike + (1f - Strike) * _warm[i]) * (0.7f + 0.3f * UnityEngine.Random.value) : 1f;
                mottle[i] = 1f - _warm[i];
            }
            else if (on || reached)
            {
                _warm[i] = 0f;
                _power[i] *= Mathf.Exp(-Time.deltaTime / Afterglow);
            }
            power[i] = _power[i];
            brightest = Mathf.Max(brightest, power[i]);
        }
        for (int i = 1; i < 4; i++)
        {
            for (int j = 0; j < i; j++)
            {
                if (_device.Tubes[j].Centre != _device.Tubes[i].Centre)
                    continue;
                power[i] = power[j];   // the same lens listed again
                mottle[i] = mottle[j];
                break;
            }
        }
        Material composite = _binocular!;
        composite.SetVector(TubePowerId, power);
        composite.SetVector(TubeMottleId, mottle);
        composite.SetVector(PowerId, new Vector4(0f, 0f, Time.frameCount, 0f));
        composite.SetVector(LampId, new Vector4(_device.Thermal ? 1f : LensBrightness, EyepieceGlow ? GlowStrength : 0f, _device.Thermal ? 0f : Distortion, FieldEdge * Mathf.Deg2Rad));
        return brightest;
    }

    // The game's own light in the goggles, that lights the wearer's face green: off while this mod draws the lenses.
    private static NightVisionDevice? _darkened;

    private static void KeepGlow(NightVisionDevice? device)
    {
        if (_darkened is not null && !Il2.Same(_darkened, device) && _darkened != null && _darkened._light is { } given && given != null)
            given.enabled = _darkened._nightVision?.Togglable is { On: true };
        _darkened = device;
        if (device != null && device._light is { } light && light != null && light.enabled)
            light.enabled = false;
    }

    // Each camera about to cull: the infrared lights out of its picture, and into the tubes'.
    internal static void PreCull(Camera camera)
    {
        if (!_held && _irFor is null && _sightPlain is null)
            return;
        try
        {
            if (Il2.Same(camera, GameCamera))
                HoldIrLights(camera, FilterOff, Active && !_thermalNow && !_device.Thermal);
            else if (IsSight(camera))
                OnSightPreCull(camera);
        }
        catch (Exception e)
        {
            Il2.Once($"Goggles: the infrared lights failed (said once): {e}");
        }
    }

    internal static void PostRender(Camera camera)
    {
        if (_irFor is null && _sightPoints.Count == 0)
            return;
        GiveIrLightsBack(camera);
        ShowSightPoints();
    }

    // The model about to go: the mount made whole first, and the renderers this mod hung on it and has taken off again off the
    // game's own list, at the first of which the game would stop.
    internal static void SlotModelGoingPrefix(PlayerBody.SlotView __instance)
    {
        GamePatches.Ran[(int)GamePatches.Id.SlotGoing] = true;
        try
        {
            GameObject? model = __instance.Model;
            if (model == null)
                return;
            if (_mountOf != null && _mountOf.IsChildOf(model.transform))
                ReleaseMount();
            Renderer[] listed = Il2.Copy(__instance._renderers);
            if (Array.Exists(listed, r => r == null))
                __instance._renderers = new Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray<Renderer>(listed.Where(r => r != null).ToArray());
        }
        catch (Exception e)
        {
            Il2.Once($"Goggles: a model going not let go of (said once): {e}");
        }
    }
}
