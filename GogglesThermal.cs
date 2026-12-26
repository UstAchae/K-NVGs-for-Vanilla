using System;
using BepInEx.Unity.IL2CPP.Configuration;
using EFT;
using EFT.CameraControl;
using EFT.InventoryLogic;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using RenderStackStructure.Core;
using RenderStackStructure.ThermalVisionStructure;
using UnityEngine;
using UnityEngine.Rendering;

namespace KNvgsVanilla;

// The T-7 in its eyepieces: the game's own thermal draws the frame, and the goggles show it on the screen behind their glass,
// dark around it (the eyecups are against the face).
//  - The game's thermal is kept off the frame until the goggles are down before the eyes.
//  - Its noise, its stuck frames, its lag, its blocks and its sharpening are off.
//  - The heat is taken before the game's image effects, 16-bit, put through the fixed curve, and shown at fixed levels on the
//    display (NvgThermalScreen.shader, passes 12 and 2).
// (From K-3PS-C 3.0.0's EyepieceThermal.cs, whose look is agreed. Left there: the camera narrowed to the screen; here it is the
// game's own first-person camera, which draws the hands and the gun by its own numbers.)
internal static partial class VanillaGoggles
{
    internal static bool ThermalBlackHot;
    internal static KeyboardShortcut ThermalNextKey = new(KeyCode.RightArrow), ThermalPreviousKey = new(KeyCode.LeftArrow);
    internal static KeyboardShortcut ThermalZoomInKey = new(KeyCode.UpArrow), ThermalZoomOutKey = new(KeyCode.DownArrow);
    internal static Action? ThermalPolarityTurned;       // a key pressed: the setting turned over (Plugin)

    // ---- The goggles worn and the game's effect for them, night vision or thermal alike. ----

    private readonly struct Goggles
    {
        internal readonly NightVisionComponent? Night;
        internal readonly ThermalVisionComponent? Heat;

        internal Goggles(NightVisionComponent? night, ThermalVisionComponent? heat)
        {
            Night = night;
            Heat = night == null ? heat : null;
        }

        internal bool There => Night != null || Heat != null;
        internal IntPtr Pointer => Night?.Pointer ?? Heat?.Pointer ?? IntPtr.Zero;
        internal TogglableComponent? Togglable => Night != null ? Night.Togglable : Heat?.Togglable;
    }

    private readonly struct GameEffect
    {
        internal readonly NightVisionController? Night;
        internal readonly ThermalVisionController? Heat;

        internal GameEffect(NightVisionController? night, ThermalVisionController? heat)
        {
            Night = night;
            Heat = heat;
        }

        internal bool There => Night != null || Heat != null;
        internal IntPtr Pointer => Night?.Pointer ?? Heat?.Pointer ?? IntPtr.Zero;
        internal bool On => Night != null ? Night.On : Heat is { On: true };
        internal bool Enabled => Night != null ? Night.Enabled : Heat is { Enabled: true };
        internal bool InProcessSwitching => Night != null ? Night.InProcessSwitching : Heat is { InProcessSwitching: true };
    }

    private static ThermalVisionController? HeatFilter() =>
        CameraManager.Exist ? CameraManager.Instance?.EffectsController?.TryCast<EmptyEffectController>()?._thermalVisionController : null;

    private static bool _heat;                            // the goggles worn are thermal ones
    private static bool _thermalNow;                      // their picture is in the eyepieces: the whole frame is theirs

    // The game's thermal over the whole frame, and its goggles' mask, left out: with goggles this mod draws.
    private static bool HeatOff => Overhead || _held && (Time.time < _heatGoingUntil || !_heat || (Active || BinocularOn || _ready || HoldFilter));

    // ---- The game's thermal kept off the main camera, or on it. ----

    private static bool _heatHeld;

    private static void HoldHeat(ThermalVisionController? heat, bool off)
    {
        if (!off && !_heatHeld)
            return;
        RenderStackStructure.ThermalVisionStructure.IThermalVision? effect = heat?._thermalVision;
        if (off)
        {
            // (Each frame: the game puts it on whenever it switches. Asked again it does nothing.)
            _heatHeld = true;
            if (effect != null && heat!.On)
            {
                effect.Deactivate(heat._cameraType);
                Il2.Once("Goggles: the game's thermal is kept off the frame until the goggles are down before the eyes.");
            }
            return;
        }
        _heatHeld = false;
        if (effect != null && heat!.On)
            effect.Activate(heat._cameraType);
    }

    // What the game's thermal of the main camera is drawn with, just before it is: its noise and the rest off while it is the
    // goggles' picture, and given back after.
    private static ThermalVisionState? _stateTaken;
    private static UnsharpParameters? _unsharpTaken;
    private static bool _hadNoise, _hadStuck, _hadLag, _hadBlocks;
    private static float _hadUnsharp;

    internal static bool HeatRenderPrefix(ThermalVisionRenderer __instance)
    {
        GamePatches.Ran[(int)GamePatches.Id.HeatRender] = true;
        bool off = HeatOff && !_thermalNow;
        if (!_thermalNow && !off && _stateTaken is null || !Il2.Same(__instance._featureContext?.Camera, GameCamera))
            return true;
        ThermalVisionState? state = _thermalNow ? __instance._activeState : null;
        UnsharpParameters? sharp = _thermalNow ? __instance._runtimeSettings?.Unsharp : null;
        if (_stateTaken is not null && !Il2.Same(_stateTaken, state))
            GiveHeatBack();
        if (state == null)
            return !off;   // (switched on by the game since the goggles were looked at: not for a frame)
        if (_stateTaken is null)
        {
            _stateTaken = state;
            _hadNoise = state.IsNoisy;
            _hadStuck = state.IsFpsStuck;
            _hadLag = state.IsMotionBlurred;
            _hadBlocks = state.IsPixelated;
            Plugin.Log?.LogInfo($"Goggles: the thermal goggles' picture is the main camera's own thermal (as the game has it: noise {_hadNoise}, stuck frames {_hadStuck}, lag {_hadLag}, blocks {_hadBlocks}, "
                + $"sharpening over {sharp?.RadiusBlur ?? 0f:0.0}; heat times {state.ValuesCoefs?.MainTexColorCoef ?? 0f:0.000} from {state.ValuesCoefs?.MinimumTemperatureValue ?? 0f:0.000}); all of these off.");
        }
        if (sharp != null && !Il2.Same(sharp, _unsharpTaken))
        {
            _unsharpTaken = sharp;
            _hadUnsharp = sharp.RadiusBlur;
        }
        state._IsNoisy_k__BackingField = false;
        state._IsFpsStuck_k__BackingField = false;
        state._IsMotionBlurred_k__BackingField = false;
        state._IsPixelated_k__BackingField = false;
        if (sharp != null)
            sharp._RadiusBlur_k__BackingField = 0f;
        return true;
    }

    private static void GiveHeatBack()
    {
        if (_stateTaken is not null)
        {
            _stateTaken._IsNoisy_k__BackingField = _hadNoise;
            _stateTaken._IsFpsStuck_k__BackingField = _hadStuck;
            _stateTaken._IsMotionBlurred_k__BackingField = _hadLag;
            _stateTaken._IsPixelated_k__BackingField = _hadBlocks;
        }
        if (_unsharpTaken is not null)
            _unsharpTaken._RadiusBlur_k__BackingField = _hadUnsharp;
        _stateTaken = null;
        _unsharpTaken = null;
    }

    // ---- The light in the air left out of the heat. ----

    // The 4.1.6 game puts its volumetric lights out while its thermal is on (ThermalVision.OnPreCull); 5.0.0's render stack
    // does not, and adds a torch's beam to the heat, which shows it as a hot cloud (the user's, 2026-12-24; with this mod
    // off too). So the main camera's are taken off it while it draws the goggles' picture, and put back after.
    private static RenderStackStructure.VolumetricsStructure.VolumetricLightRenderer? _airLights;
    private static int _airLightsFrame = -10;
    private static bool _airLightsOff;

    internal static bool AirLightsPrefix(RenderStackStructure.VolumetricsStructure.VolumetricLightRenderer __instance)
    {
        GamePatches.Ran[(int)GamePatches.Id.AirLights] = true;
        if (!Il2.Same(__instance._featureContext?.Camera, GameCamera))
            return true;
        if (!Il2.Same(_airLights, __instance))
        {
            _airLights = __instance;
            _airLightsOff = false;   // (another scene's: its own are as the game has them)
        }
        _airLightsFrame = Time.frameCount;
        KeepAirLightsOff(_thermalNow);
        return !_airLightsOff;
    }

    private static void KeepAirLightsOff(bool off)
    {
        if (!off && !_airLightsOff || _airLights is not { } lights)
            return;
        if (Time.frameCount - _airLightsFrame > 2)
        {
            // (Not drawn with any more: gone with its scene, or its camera is off.)
            _airLights = null;
            _airLightsOff = false;
            return;
        }
        if (off)
        {
            lights.SetBuffers(false);
            Il2.Once("Goggles: the game's volumetric lights are kept out of the thermal goggles' picture.");
        }
        else
            lights.SetBuffers(lights._feature is { IsEnabled: true });
        _airLightsOff = off;
    }

    // ---- The picture: the heat, and the display it is shown on. ----

    // White hot: the mean at the grey of the game's own T-7; black hot: half grey, so that what is hot has dark to go to.
    // Fixed levels: 0.29 of the display's range is the mean the display used to follow to.
    private const float ScreenMiddle = 0.263f, ScreenMiddleBlack = 0.5f, ScreenContrast = 3f, ScreenSpread = 0.16f, ScreenFixedMean = 0.29f;
    private const int ScreenShowPass = 2, HeatCurvePass = 12;
    private static readonly Color ScreenWhite = new(0.89f, 0.96f, 1f);
    private static readonly int ScreenId = Shader.PropertyToID("_Screen"), ScreenTintId = Shader.PropertyToID("_ScreenTint"), ScreenFixedId = Shader.PropertyToID("_ScreenFixed");
    private static readonly int ScreenCurveId = Shader.PropertyToID("_ScreenCurve"), ThermalDdeId = Shader.PropertyToID("_ThermalDde"), ScreenMarksId = Shader.PropertyToID("_ScreenMarks");
    private static readonly int ScreenOnId = Shader.PropertyToID("_ScreenOn"), ScreenZoomId = Shader.PropertyToID("_ScreenZoom"), SceneOffId = Shader.PropertyToID("_SceneOff");
    private static readonly int[] ScreenAxisIds = Ids("_ScreenAxis0", "_ScreenAxis1");

    private static Material? _thermalScreen;
    private static RenderTexture? _heatFrame;             // the frame's heat through the curve
    private static int _heatTaken = -10;
    private static Texture2D? _heatToDisplay, _screenMarks;
    private static bool _screenMarksBlack;
    private static int _screenMarksZoom, _screenZoom = 1;
    private const int ScreenZoomMost = 2;

    // The game's curve: the display's value (0-1, gamma) for heats from 0.1 to 1.6, evenly by their log.
    private static readonly float[] HeatToDisplay =
    {
        0.08563f, 0.09634f, 0.10588f, 0.11457f, 0.12262f, 0.13016f, 0.13728f, 0.14406f,
        0.15054f, 0.15677f, 0.16277f, 0.16859f, 0.17423f, 0.17972f, 0.18507f, 0.19030f,
        0.19541f, 0.20043f, 0.20534f, 0.21018f, 0.21493f, 0.21961f, 0.22422f, 0.22877f,
        0.23326f, 0.23770f, 0.24239f, 0.24722f, 0.25137f, 0.25535f, 0.25932f, 0.26314f,
        0.26677f, 0.27040f, 0.27418f, 0.27856f, 0.28295f, 0.28734f, 0.29181f, 0.29629f,
        0.30076f, 0.30524f, 0.30971f, 0.31409f, 0.31759f, 0.32109f, 0.32460f, 0.32810f,
        0.33160f, 0.33446f, 0.33669f, 0.33892f, 0.34115f, 0.34338f, 0.34617f, 0.35089f,
        0.35560f, 0.36031f, 0.36503f, 0.37000f, 0.37579f, 0.38159f, 0.38738f, 0.39318f,
        0.39869f, 0.40391f, 0.40914f, 0.41436f, 0.41958f, 0.42506f, 0.43054f, 0.43601f,
        0.44149f, 0.44715f, 0.45288f, 0.45861f, 0.46435f, 0.47023f, 0.47622f, 0.48221f,
        0.48819f, 0.49435f, 0.50059f, 0.50684f, 0.51308f, 0.51955f, 0.52605f, 0.53255f,
        0.53880f, 0.54443f, 0.55006f, 0.55568f, 0.56056f, 0.56523f, 0.56990f, 0.57517f,
        0.58122f, 0.58727f, 0.59288f, 0.59664f, 0.60040f, 0.60424f, 0.60943f, 0.61461f,
        0.61979f, 0.62515f, 0.63050f, 0.63558f, 0.63834f, 0.64110f, 0.64463f, 0.65032f,
        0.65601f, 0.66116f, 0.66578f, 0.67042f, 0.67507f, 0.67973f, 0.68440f, 0.68909f,
        0.69378f, 0.69849f, 0.70322f, 0.70795f, 0.71270f, 0.71746f, 0.72224f, 0.72703f,
        0.73183f, 0.73665f, 0.74148f, 0.74633f, 0.75119f, 0.75607f, 0.76096f, 0.76586f,
        0.77079f, 0.77572f, 0.78068f, 0.78565f, 0.79063f, 0.79563f, 0.80065f, 0.80568f,
        0.81074f, 0.81580f, 0.82089f, 0.82599f, 0.83111f, 0.83625f, 0.84140f, 0.84658f,
        0.85177f, 0.85698f, 0.86220f, 0.86745f, 0.87272f, 0.87800f, 0.88330f, 0.88862f,
        0.89397f, 0.89933f, 0.90471f, 0.91011f, 0.91553f, 0.92097f, 0.92643f, 0.93191f,
        0.93741f, 0.94293f, 0.94848f, 0.95404f, 0.95963f, 0.96524f, 0.97087f, 0.97652f,
        0.98219f, 0.98789f, 0.99360f, 0.99934f, 1.00000f, 1.00000f, 1.00000f, 1.00000f,
        1.00000f, 1.00000f, 1.00000f, 1.00000f, 1.00000f, 1.00000f, 1.00000f, 1.00000f,
        1.00000f, 1.00000f, 1.00000f, 1.00000f, 1.00000f, 1.00000f, 1.00000f, 1.00000f,
        1.00000f, 1.00000f, 1.00000f, 1.00000f, 1.00000f, 1.00000f, 1.00000f, 1.00000f,
        1.00000f, 1.00000f, 1.00000f, 1.00000f, 1.00000f, 1.00000f, 1.00000f, 1.00000f,
        1.00000f, 1.00000f, 1.00000f, 1.00000f, 1.00000f, 1.00000f, 1.00000f, 1.00000f,
        1.00000f, 1.00000f, 1.00000f, 1.00000f, 1.00000f, 1.00000f, 1.00000f, 1.00000f,
        1.00000f, 1.00000f, 1.00000f, 1.00000f, 1.00000f, 1.00000f, 1.00000f, 1.00000f,
        1.00000f, 1.00000f, 1.00000f, 1.00000f, 1.00000f, 1.00000f, 1.00000f, 1.00000f,
        1.00000f, 1.00000f, 1.00000f, 1.00000f, 1.00000f, 1.00000f, 1.00000f, 1.00000f
    };

    private static void SetScreen(Material screen)
    {
        bool linear = QualitySettings.activeColorSpace == ColorSpace.Linear;
        screen.SetVector(ScreenId, new Vector4(ThermalBlackHot ? ScreenMiddleBlack : ScreenMiddle, ScreenContrast, ScreenSpread, ThermalBlackHot ? 1f : 0f));
        screen.SetVector(ScreenTintId, new Vector4(ScreenWhite.r, ScreenWhite.g, ScreenWhite.b, linear ? 1f : 0f));
        screen.SetVector(ScreenFixedId, new Vector4(ScreenFixedMean, ScreenContrast, 1f, 0f));
        screen.SetFloat(ThermalDdeId, 1f);
        if (_heatToDisplay == null)
        {
            _heatToDisplay = new Texture2D(HeatToDisplay.Length, 1, TextureFormat.RGBAFloat, false, true)
            {
                name = "K-NVGs-for-Vanilla T-7 curve", filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.DontSave,
            };
            Il2CppStructArray<Color> values = new(HeatToDisplay.Length);
            for (int i = 0; i < HeatToDisplay.Length; i++)
                values[i] = new Color(HeatToDisplay[i], HeatToDisplay[i], HeatToDisplay[i], 1f);
            _heatToDisplay.SetPixels(values);
            _heatToDisplay.Apply(false, true);
        }
        screen.SetTexture(ScreenCurveId, _heatToDisplay);
    }

    // The game's first image effect, its tone mapping, about to be drawn: what it is given is the heat as the thermal left it.
    internal static void TonePrefix(ImageEffectContext context)
    {
        GamePatches.Ran[(int)GamePatches.Id.HeatTone] = true;
        if (!_thermalNow || _thermalScreen == null || context == null || !Il2.Same(context.Camera, GameCamera))
            return;
        RenderTexture? source = context.Source;
        CommandBuffer? buffer = context.CommandBuffer;
        if (source == null || buffer == null)
            return;
        if (_heatFrame == null || _heatFrame.width != source.width || _heatFrame.height != source.height)
        {
            Drop(ref _heatFrame);
            _heatFrame = new RenderTexture(source.width, source.height, 0, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear)
            {
                name = "K-NVGs-for-Vanilla T-7 frame", filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.DontSave,
            };
            _heatFrame.Create();
        }
        SetScreen(_thermalScreen);
        buffer.Blit(new RenderTargetIdentifier(source), new RenderTargetIdentifier(_heatFrame), _thermalScreen, HeatCurvePass);
        DrawHotFar(buffer, context.Camera, _heatFrame);
        _heatTaken = Time.frameCount;
        if (Il2.First(ref _saidHeat))
            Il2.Once($"Goggles: the heat taken before the game's image effects, {source.width}x{source.height} {source.format}.");
    }

    // The goggles' picture as their screen shows it, in PictureId.
    private static void ComposeHeat(CommandBuffer buffer, RenderTargetIdentifier frame, RenderTextureDescriptor size, Camera camera)
    {
        bool taken = _heatTaken == Time.frameCount && _heatFrame != null;
        if (!taken)
            Il2.Once("Goggles: a frame's heat was not taken before the game's image effects; the finished frame is shown for it.");
        RenderTargetIdentifier heat = taken ? new RenderTargetIdentifier(_heatFrame) : frame, picture = new RenderTargetIdentifier(PictureId);
        SetScreen(_thermalScreen!);
        bool blurred = NearBlurred(buffer, heat, size, camera, out RenderTargetIdentifier seen, out Pic cover);
        buffer.GetTemporaryRT(PictureId, size.width, size.height, 0, FilterMode.Bilinear, RenderTextureFormat.ARGBHalf);
        buffer.Blit(seen, picture, _thermalScreen, ScreenShowPass);
        if (blurred)
            NearDone(buffer, cover);
        buffer.SetGlobalTexture(NightVisionId, picture);
    }

    // For the composite: the screen's marks, and nothing of the frame around the eyepieces.
    private static void SetThermalMarks(Material composite, int leftTube, int rightTube)
    {
        composite.SetFloat(SceneOffId, _thermalNow ? 1f : 0f);
        composite.SetFloat(ScreenOnId, _thermalNow ? 1f : 0f);
        if (!_thermalNow)
            return;
        composite.SetVector(ScreenAxisIds[0], -Forward(leftTube));
        composite.SetVector(ScreenAxisIds[1], -Forward(rightTube));
        composite.SetFloat(ScreenZoomId, _screenZoom);
        if (_screenMarks == null || _screenMarksBlack != ThermalBlackHot || _screenMarksZoom != _screenZoom)
            DrawMarks();
        composite.SetTexture(ScreenMarksId, _screenMarks);
    }

    private const int MarksWide = 240, MarksHigh = 168;
    private static void DrawMarks()
    {
        _screenMarks ??= new Texture2D(MarksWide, MarksHigh, TextureFormat.RGBA32, false)
        {
            name = "K-NVGs-for-Vanilla thermal screen marks", filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.DontSave,
        };
        _screenMarksBlack = ThermalBlackHot;
        _screenMarksZoom = _screenZoom;
        Il2CppStructArray<Color32> pixels = new(MarksWide * MarksHigh);
        // (Clear of the marks' own colour, so that their edges do not darken as they are sampled between pixels.)
        Color32 yellow = new Color32(255, 236, 120, 255), clear = new Color32(255, 236, 120, 0);
        for (int i = 0; i < pixels.Length; i++)
            pixels[i] = clear;
        void Dot(int x, int y, Color32 colour) => pixels[y * MarksWide + x] = colour;
        // (No cross in the middle: taken out at the user's word, 2026-12-20.)
        // Top right: the picture's kind, 5 by 7 letters.
        string[][] word = ThermalBlackHot
            ? new[]
            {
                new[] { "####.", "#...#", "#...#", "####.", "#...#", "#...#", "####." },
                new[] { "#....", "#....", "#....", "#....", "#....", "#....", "#####" },
                new[] { "#...#", "#..#.", "#.#..", "##...", "#.#..", "#..#.", "#...#" },
            }
            : new[]
            {
                new[] { "#...#", "#...#", "#...#", "#.#.#", "#.#.#", "##.##", "#...#" },
                new[] { "#...#", "#...#", "#...#", "#####", "#...#", "#...#", "#...#" },
                new[] { "#####", "..#..", "..#..", "..#..", "..#..", "..#..", "..#.." },
            };
        void Write(string[][] letters, int left, int top)
        {
            for (int letter = 0; letter < letters.Length; letter++)
                for (int row = 0; row < 7; row++)
                    for (int column = 0; column < 5; column++)
                        if (letters[letter][row][column] == '#')
                            Dot(left + letter * 7 + column, top - row, yellow);
        }
        Write(word, 203, MarksHigh - 11);
        // Under it, level with its right end: how many times the picture is drawn out.
        Write(new[]
        {
            new[] { ".....", ".....", "#...#", ".#.#.", "..#..", ".#.#.", "#...#" },
            _screenZoom > 1
                ? new[] { ".###.", "#...#", "....#", "...#.", "..#..", ".#...", "#####" }
                : new[] { "..#..", ".##..", "..#..", "..#..", "..#..", "..#..", ".###." },
        }, 210, MarksHigh - 22);
        // Bottom right: the bar, green over yellow.
        for (int x = 197; x < 228; x++)
            for (int y = 8; y < 14; y++)
                Dot(x, y, y >= 11 ? new Color32(30, 225, 120, 255) : new Color32(190, 225, 40, 255));
        _screenMarks.SetPixels32(pixels);
        _screenMarks.Apply(false);
    }

    // The arrows, while the goggles show: white hot or black hot, the screen's own zoom. Not while a menu has the cursor.
    private static void UpdateThermalKeys(bool shown)
    {
        if (!shown || Cursor.visible)
            return;
        if (PressedNow(ThermalNextKey) || PressedNow(ThermalPreviousKey))
            ThermalPolarityTurned?.Invoke();
        if (PressedNow(ThermalZoomInKey))
            _screenZoom = ScreenZoomMost;
        else if (PressedNow(ThermalZoomOutKey))
            _screenZoom = 1;
    }

    // (Not KeyboardShortcut.IsDown, which any other key held, walking, stops.)
    private static bool PressedNow(KeyboardShortcut key)
    {
        if (key.MainKey == KeyCode.None || !Input.GetKeyDown(key.MainKey))
            return false;
        foreach (KeyCode[] group in ModifierKeys)
        {
            bool wanted = false;
            foreach (KeyCode modifier in key.Modifiers)
                wanted |= modifier == group[0] || modifier == group[1];
            if (wanted != (Input.GetKey(group[0]) || Input.GetKey(group[1])))
                return false;
        }
        return true;
    }

    private static void ReleaseThermal()
    {
        _thermalNow = false;
        _heatTaken = -10;
        KeepAirLightsOff(false);
        GiveHeatBack();
        HoldHeat(HeatFilter(), false);
        WarmMachines(false);
        ReleaseTrails();
        Drop(ref _heatFrame);
    }
}
