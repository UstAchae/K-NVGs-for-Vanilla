using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using EFT;
using EFT.Hideout;
using EFT.InventoryLogic;
using HarmonyLib;

namespace KNvgsVanilla;

// In the hideout the night vision is the worn goggles', as in a raid, also outside the shooting range. The game leaves the worn
// ones out there and has a filter of its own, on a button of the hideout's screen, which also came on in place of goggles changed
// for others. Seen from above there are no goggles before anyone's eyes: none then. (From K-3PS-C 3.0.0's HideoutNight.cs.)
internal static class HideoutNight
{
    // The choice of the component the player's observer follows: compiler-made methods, found by what they take and give.
    internal static MethodInfo? Choice(Type component)
    {
        List<MethodInfo> found = typeof(HideoutPlayer).GetNestedTypes(AccessTools.all)
            .SelectMany(t => t.GetMethods(AccessTools.all | BindingFlags.DeclaredOnly))
            .Where(m => m.ReturnType == component && m.GetParameters() is { Length: 1 } p && p[0].ParameterType == component).ToList();
        return found.Count == 1 ? found[0] : null;
    }

    private static HideoutPlayer? Hideout() => VanillaGoggles.On ? VanillaGoggles.MainPlayer?.TryCast<HideoutPlayer>() : null;

    private static T? Worn<T>(Player player) where T : Il2CppSystem.Object =>
        In<T>(EquipmentIds.Worn(player)?.GetSlot(EquipmentSlot.Headwear)?.ContainedItem);

    private static T? In<T>(Item? item) where T : Il2CppSystem.Object
    {
        if (item == null)
            return null;
        if (item.Components is { } components)
        {
            for (int i = 0; i < components.Count; i++)
            {
                if (components[i]?.TryCast<T>() is T component)
                    return component;
            }
        }
        if (item.TryCast<CompoundItem>() is not CompoundItem compound || compound.Slots == null)
            return null;
        foreach (Slot slot in compound.Slots)
        {
            if (In<T>(slot?.ContainedItem) is T deeper)
                return deeper;
        }
        return null;
    }

    internal static bool NightVisionPrefix(ref NightVisionComponent? __result)
    {
        GamePatches.Ran[(int)GamePatches.Id.HideoutNight] = true;
        if (Hideout() is not HideoutPlayer hideout)
            return true;
        __result = hideout.PointOfView == EPointOfView.FirstPerson ? Worn<NightVisionComponent>(hideout) : null;
        return false;
    }

    internal static bool ThermalPrefix(ref ThermalVisionComponent? __result)
    {
        GamePatches.Ran[(int)GamePatches.Id.HideoutThermal] = true;
        if (Hideout() is not HideoutPlayer hideout)
            return true;
        __result = hideout.PointOfView == EPointOfView.FirstPerson ? Worn<ThermalVisionComponent>(hideout) : null;
        return false;
    }

    // What keeps the hideout's own filter, the one on the button, in step with the goggles: not run, for the goggles are
    // switched as in a raid.
    internal static bool HandlerPrefix(HideoutPlayer __instance)
    {
        GamePatches.Ran[(int)GamePatches.Id.HideoutNightHandler] = true;
        return !VanillaGoggles.On;
    }

    internal static bool ThermalHandlerPrefix(HideoutPlayer __instance)
    {
        GamePatches.Ran[(int)GamePatches.Id.HideoutThermalHandler] = true;
        return !VanillaGoggles.On;
    }

    internal static bool ButtonPrefix(HideoutScreenOverlay __instance)
    {
        GamePatches.Ran[(int)GamePatches.Id.HideoutNightButton] = true;
        if (!VanillaGoggles.On)
            return true;
        __instance._nightVisionButton?.Close();
        return false;
    }

    private static bool Heard(HideoutPlayer hideout) =>
        (hideout.NightVisionObserver?.CurrentValue?.Pointer ?? IntPtr.Zero) == (Worn<NightVisionComponent>(hideout)?.Pointer ?? IntPtr.Zero)
        && (hideout.ThermalVisionObserver?.CurrentValue?.Pointer ?? IntPtr.Zero) == (Worn<ThermalVisionComponent>(hideout)?.Pointer ?? IntPtr.Zero);

    private static IntPtr _of, _headwear;
    private static int _nextLook, _closeUntil;
    private const int CloseFrames = 300;

    // Just walked in: looked at each frame for a while, the game making its observers anew about now.
    internal static void LookNow() => _closeUntil = UnityEngine.Time.frameCount + CloseFrames;

    // The goggles worn are looked at again when the headgear is another, and twice a second for what is put on it.
    internal static void Update(Player player)
    {
        if (UnityEngine.Time.frameCount < _nextLook && UnityEngine.Time.frameCount > _closeUntil && player.Pointer == _of)
            return;
        _nextLook = UnityEngine.Time.frameCount + 30;
        if (player.TryCast<HideoutPlayer>() is not HideoutPlayer hideout)
        {
            _of = player.Pointer;
            return;
        }
        IntPtr worn = (Worn<NightVisionComponent>(hideout)?.Pointer ?? IntPtr.Zero) ^ (Worn<ThermalVisionComponent>(hideout)?.Pointer ?? IntPtr.Zero);
        // (Also when what the observers follow is not what is worn: the hideout makes them anew as it is entered, before the
        // worn goggles can be told, and their switching was then heard by nobody.)
        bool heard = Heard(hideout);
        if (player.Pointer == _of && worn == _headwear && heard)
            return;
        _of = player.Pointer;
        _headwear = worn;
        hideout.ThermalVisionObserver?.Update();
        hideout.NightVisionObserver?.Update();
        Il2.Once($"Hideout: {(heard ? "" : "the observers followed another pair; ")}goggles worn {(worn != IntPtr.Zero ? "found" : "none")}; the observer has {(hideout.NightVisionObserver?.Component != null ? "night vision" : "no night vision")}.");
    }
}
