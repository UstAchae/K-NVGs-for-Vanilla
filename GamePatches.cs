using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using EFT;
using EFT.CameraControl;
using EFT.InventoryLogic;
using HarmonyLib;
using UnityEngine;

namespace KNvgsVanilla;

// Every game method patched. One whose machine code other methods share is left out and said.
internal static class GamePatches
{
    internal enum Id { ImageEffects, NightFilter, NightMask, NightBlur, SlotGoing, Laser, IrLight, IrLightOn, IrLightOff, HeatRender, HeatTone, AirLights, Upscale, UpscaleMade, FlareOn, HeldWeapon, HideoutNight, HideoutThermal, HideoutNightHandler, HideoutThermalHandler, HideoutNightButton,
        DovetailTemplates, DovetailBone, DovetailInsert, DovetailRemove, DovetailCheck, DovetailShow, AimDot, Count }

    internal static readonly bool[] Ran = new bool[(int)Id.Count];

    // `beside`: K-3PS-C is there too.
    internal static void Install(bool beside)
    {
        Harmony harmony = new(Plugin.PluginGuid);
        Type own = typeof(VanillaGoggles);
        Patch(harmony, typeof(EFT.UI.ActionPanel), "SetInteractionButtonsPosition", new[] { typeof(bool) }, postfix: new HarmonyMethod(typeof(AimDot), nameof(AimDot.MovedPostfix)));
        Patch(harmony, typeof(RenderStackStructure.Core.ImageEffects), "Render", Type.EmptyTypes, postfix: new HarmonyMethod(own, nameof(VanillaGoggles.ImageEffectsPostfix)));
        Patch(harmony, typeof(RenderStackStructure.ImageEffects.NightVisionStructure.NightVision), "Render", null, new HarmonyMethod(own, nameof(VanillaGoggles.FilterPrefix)));
        Patch(harmony, typeof(RenderStackStructure.ImageEffects.TextureMaskStructure.TextureMask), "Render", null, new HarmonyMethod(own, nameof(VanillaGoggles.MaskPrefix)));
        Patch(harmony, typeof(DepthOfFieldController), "Apply", new[] { typeof(bool) }, new HarmonyMethod(own, nameof(VanillaGoggles.BlurPrefix)));
        Patch(harmony, typeof(PlayerBody.SlotView), "DestroyCurrentModel", Type.EmptyTypes, new HarmonyMethod(own, nameof(VanillaGoggles.SlotModelGoingPrefix)));
        // Infrared, for the tubes alone: every laser lit, the lights there are, and each camera's own say over them.
        Patch(harmony, typeof(LaserBeam), "LateUpdate", Type.EmptyTypes, new HarmonyMethod(own, nameof(VanillaGoggles.LaserPrefix)));
        Patch(harmony, typeof(EFT.Visual.IkLight), "OnPreCullLight", new[] { typeof(Camera) }, new HarmonyMethod(own, nameof(VanillaGoggles.IrLightPrefix)));
        Patch(harmony, typeof(EFT.Visual.IkLight), "OnEnable", Type.EmptyTypes, postfix: new HarmonyMethod(own, nameof(VanillaGoggles.IrLightOnPostfix)));
        Patch(harmony, typeof(EFT.Visual.IkLight), "OnDisable", Type.EmptyTypes, new HarmonyMethod(own, nameof(VanillaGoggles.IrLightOffPrefix)));
        // The thermal in the eyepieces.
        Patch(harmony, typeof(RenderStackStructure.ThermalVisionStructure.ThermalVisionRenderer), "Render", Type.EmptyTypes, new HarmonyMethod(own, nameof(VanillaGoggles.HeatRenderPrefix)));
        Patch(harmony, typeof(RenderStackStructure.ImageEffects.TonemappingStructure.Tonemapping), "Render", null, new HarmonyMethod(own, nameof(VanillaGoggles.TonePrefix)));
        Patch(harmony, typeof(RenderStackStructure.VolumetricsStructure.VolumetricLightRenderer), "Render", Type.EmptyTypes, new HarmonyMethod(own, nameof(VanillaGoggles.AirLightsPrefix)));
        Patch(harmony, typeof(RenderStackStructure.DLSS.DlssUpscaler), "Render", null, new HarmonyMethod(own, nameof(VanillaGoggles.UpscalePrefix)), new HarmonyMethod(own, nameof(VanillaGoggles.UpscalePostfix)));
        Patch(harmony, typeof(RenderStackStructure.DLSS.DlssRenderer), "Evaluate", null, postfix: new HarmonyMethod(own, nameof(VanillaGoggles.EvaluatePostfix)));
        Patch(harmony, typeof(Il2CppSystems.Effects.FlareShotEffectAnimator), "OnEnable", Type.EmptyTypes, postfix: new HarmonyMethod(own, nameof(VanillaGoggles.FlareOnPostfix)));
        // The hideout: the goggles worn, wherever in it. (Two choices are compiler-made methods, found by what they take and give.)
        Type night = typeof(HideoutNight), shoes = typeof(DovetailShoes);
        List<MethodInfo> held = typeof(PlayerBody.SlotView).GetNestedTypes(AccessTools.all)
            .SelectMany(t => t.GetMethods(AccessTools.all | BindingFlags.DeclaredOnly))
            .Where(m => m.ReturnType == typeof(Item) && m.GetParameters() is { Length: 2 } p && p[0].ParameterType == typeof(Item) && p[1].ParameterType == typeof(Item)).ToList();
        Patch(harmony, held.Count == 1 ? held[0] : null, "SlotView's held-weapon choice", postfix: new HarmonyMethod(typeof(HideoutGear), nameof(HideoutGear.HeldPostfix)));
        Patch(harmony, HideoutNight.Choice(typeof(NightVisionComponent)), "HideoutPlayer's night-vision choice", new HarmonyMethod(night, nameof(HideoutNight.NightVisionPrefix)));
        Patch(harmony, HideoutNight.Choice(typeof(ThermalVisionComponent)), "HideoutPlayer's thermal choice", new HarmonyMethod(night, nameof(HideoutNight.ThermalPrefix)));
        Patch(harmony, typeof(HideoutPlayer), "NightVisionHandler", Type.EmptyTypes, new HarmonyMethod(night, nameof(HideoutNight.HandlerPrefix)));
        Patch(harmony, typeof(HideoutPlayer), "ThermalVisionHandler", Type.EmptyTypes, new HarmonyMethod(night, nameof(HideoutNight.ThermalHandlerPrefix)));
        Patch(harmony, typeof(EFT.Hideout.HideoutScreenOverlay), "EnableNightVisionButton", Type.EmptyTypes, new HarmonyMethod(night, nameof(HideoutNight.ButtonPrefix)));
        // The dual dovetail's left shoe, where the server has a slot for it. (K-3PS-C sees to it itself, its master switch off too.)
        if (beside)
            return;
        Patch(harmony, typeof(JsonType.ItemTemplates), "Init", Type.EmptyTypes, new HarmonyMethod(shoes, nameof(DovetailShoes.TemplatesPrefix)));
        Patch(harmony, typeof(ContainerCollectionView), "AddBone", null, postfix: new HarmonyMethod(shoes, nameof(DovetailShoes.BonePostfix)));
        Patch(harmony, typeof(ContainerCollectionView.SlotView), "InsertItem", null, postfix: new HarmonyMethod(shoes, nameof(DovetailShoes.InsertItemPostfix)));
        Patch(harmony, typeof(ContainerCollectionView.SlotView), "RemoveItem", null, new HarmonyMethod(shoes, nameof(DovetailShoes.RemoveItemPrefix)));
        Patch(harmony, typeof(Slot), "CheckConditions", null, postfix: new HarmonyMethod(shoes, nameof(DovetailShoes.CheckConditionsPostfix)));
        Patch(harmony, typeof(EFT.UI.DragAndDrop.ModSlotView), "Show", new[] { typeof(Slot), typeof(ItemContext), typeof(ItemController), typeof(EFT.UI.ItemUiContext) }, postfix: new HarmonyMethod(shoes, nameof(DovetailShoes.ShowPostfix)));
    }

    private static void Patch(Harmony harmony, Type type, string method, Type[]? parameters, HarmonyMethod? prefix = null, HarmonyMethod? postfix = null) =>
        Patch(harmony, AccessTools.DeclaredMethod(type, method, parameters), type.Name + "." + method, prefix, postfix);

    private static void Patch(Harmony harmony, MethodInfo? target, string name, HarmonyMethod? prefix = null, HarmonyMethod? postfix = null)
    {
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
