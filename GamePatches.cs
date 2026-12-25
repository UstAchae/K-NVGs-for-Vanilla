using System;
using System.Linq;
using System.Reflection;
using EFT;
using EFT.CameraControl;
using HarmonyLib;
using UnityEngine;

namespace KNvgsLite;

// Every game method patched. One whose machine code other methods share is left out and said.
internal static class GamePatches
{
    internal enum Id { ImageEffects, NightFilter, NightMask, NightBlur, SlotGoing, Laser, IrLight, IrLightOn, IrLightOff, HeatRender, HeatTone, AirLights, Upscale, UpscaleMade, FlareOn, Count }

    internal static readonly bool[] Ran = new bool[(int)Id.Count];

    internal static void Install()
    {
        Harmony harmony = new(Plugin.PluginGuid);
        Type own = typeof(LiteGoggles);
        Patch(harmony, typeof(RenderStackStructure.Core.ImageEffects), "Render", Type.EmptyTypes, postfix: new HarmonyMethod(own, nameof(LiteGoggles.ImageEffectsPostfix)));
        Patch(harmony, typeof(RenderStackStructure.ImageEffects.NightVisionStructure.NightVision), "Render", null, new HarmonyMethod(own, nameof(LiteGoggles.FilterPrefix)));
        Patch(harmony, typeof(RenderStackStructure.ImageEffects.TextureMaskStructure.TextureMask), "Render", null, new HarmonyMethod(own, nameof(LiteGoggles.MaskPrefix)));
        Patch(harmony, typeof(DepthOfFieldController), "Apply", new[] { typeof(bool) }, new HarmonyMethod(own, nameof(LiteGoggles.BlurPrefix)));
        Patch(harmony, typeof(PlayerBody.SlotView), "DestroyCurrentModel", Type.EmptyTypes, new HarmonyMethod(own, nameof(LiteGoggles.SlotModelGoingPrefix)));
        // Infrared, for the tubes alone: every laser lit, the lights there are, and each camera's own say over them.
        Patch(harmony, typeof(LaserBeam), "LateUpdate", Type.EmptyTypes, new HarmonyMethod(own, nameof(LiteGoggles.LaserPrefix)));
        Patch(harmony, typeof(EFT.Visual.IkLight), "OnPreCullLight", new[] { typeof(Camera) }, new HarmonyMethod(own, nameof(LiteGoggles.IrLightPrefix)));
        Patch(harmony, typeof(EFT.Visual.IkLight), "OnEnable", Type.EmptyTypes, postfix: new HarmonyMethod(own, nameof(LiteGoggles.IrLightOnPostfix)));
        Patch(harmony, typeof(EFT.Visual.IkLight), "OnDisable", Type.EmptyTypes, new HarmonyMethod(own, nameof(LiteGoggles.IrLightOffPrefix)));
        // The thermal in the eyepieces.
        Patch(harmony, typeof(RenderStackStructure.ThermalVisionStructure.ThermalVisionRenderer), "Render", Type.EmptyTypes, new HarmonyMethod(own, nameof(LiteGoggles.HeatRenderPrefix)));
        Patch(harmony, typeof(RenderStackStructure.ImageEffects.TonemappingStructure.Tonemapping), "Render", null, new HarmonyMethod(own, nameof(LiteGoggles.TonePrefix)));
        Patch(harmony, typeof(RenderStackStructure.VolumetricsStructure.VolumetricLightRenderer), "Render", Type.EmptyTypes, new HarmonyMethod(own, nameof(LiteGoggles.AirLightsPrefix)));
        Patch(harmony, typeof(RenderStackStructure.DLSS.DlssUpscaler), "Render", null, new HarmonyMethod(own, nameof(LiteGoggles.UpscalePrefix)), new HarmonyMethod(own, nameof(LiteGoggles.UpscalePostfix)));
        Patch(harmony, typeof(RenderStackStructure.DLSS.DlssRenderer), "Evaluate", null, postfix: new HarmonyMethod(own, nameof(LiteGoggles.EvaluatePostfix)));
        Patch(harmony, typeof(Il2CppSystems.Effects.FlareShotEffectAnimator), "OnEnable", Type.EmptyTypes, postfix: new HarmonyMethod(own, nameof(LiteGoggles.FlareOnPostfix)));
    }

    private static void Patch(Harmony harmony, Type type, string method, Type[]? parameters, HarmonyMethod? prefix = null, HarmonyMethod? postfix = null)
    {
        string name = type.Name + "." + method;
        MethodInfo? target = AccessTools.DeclaredMethod(type, method, parameters);
        if (target == null || target.CustomAttributes.Any(a => a.AttributeType.Name == "SharedBodyAttribute"))
        {
            Plugin.Log?.LogWarning($"Not patched ({name}): {(target == null ? "the game method was not found" : "other game methods share its machine code")}.");
            return;
        }
        try
        {
            harmony.Patch(target, prefix, postfix);
        }
        catch (Exception e)
        {
            Plugin.Log?.LogError($"Patching {name} failed: {e}");
        }
    }
}
