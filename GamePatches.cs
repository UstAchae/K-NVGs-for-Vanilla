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
    internal enum Id { ImageEffects, NightFilter, NightMask, NightBlur, SlotGoing, Count }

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
