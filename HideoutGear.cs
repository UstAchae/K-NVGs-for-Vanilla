using Comfort.Common;
using EFT;
using EFT.InventoryLogic;

namespace KNvgsVanilla;

// The hideout's player model dressed from the gear worn, as in a raid. The game dresses it from the shooting range's copy of the
// gear, filled on entering the range and emptied on leaving it: elsewhere in the hideout there were no goggles on the head. The
// model's slots watch the worn gear itself, in the range and out of it: put on, taken off or changed in part, the model follows
// at once. In the range the player holds a copy of a weapon worn, which is then not shown on the body. With this mod off, the
// game's copy again. Per frame only two references are compared. (From K-3PS-C 3.0.0's HideoutGear.cs.)
internal static class HideoutGear
{
    private static HideoutPlayer? _bound;

    // A copy of the worn item held (the range's): not shown worn either.
    // (After PlayerBody.SlotView's choice of what to show: the item worn, or none while it is held.)
    internal static void HeldPostfix(Item? __0, Item? __1, ref Item? __result)
    {
        GamePatches.Ran[(int)GamePatches.Id.HeldWeapon] = true;
        if (__result == null || __1 == null || _bound == null || !Il2.Same(VanillaGoggles.MainPlayer, _bound))
            return;
        if (__1.TemplateId == __0!.TemplateId && HeldIn(__1) is Slot held && HeldIn(__0) is Slot worn && held.ID == worn.ID)
            __result = null;
    }

    private static Slot? HeldIn(Item item) => item.CurrentAddress?.Container?.TryCast<Slot>();

    internal static void Update(Player player)
    {
        if (player.TryCast<HideoutPlayer>() is HideoutPlayer hideout && Dress(hideout, hideout.OriginalInventory?.Inventory?.Equipment))
            _bound = hideout;
    }

    // This mod let go of the player: the model back on the range's copy, as the game has it.
    internal static void Release(Player? player)
    {
        if (_bound != null && Il2.Same(player, _bound))
            Dress(_bound, _bound.ShootingRangeInventory?.Inventory?.Equipment);
        _bound = null;
    }

    // The model's slots made to watch the gear given, as PlayerBody.Init makes them. True when it was done.
    private static bool Dress(HideoutPlayer hideout, InventoryEquipment? equipment)
    {
        PlayerBody? body = hideout.PlayerBody;
        if (body == null || equipment == null || Il2.Same(body.Equipment, equipment))
            return false;
        body.Equipment = equipment;
        body._equipment = equipment;
        Slot backpack = equipment.GetSlot(EquipmentSlot.Backpack);
        foreach (EquipmentSlot name in PlayerBody.SlotNames)
        {
            PlayerBody.SlotView view = new PlayerBody.SlotView(body, equipment.GetSlot(name), body.GetSlotBone(name), name, backpack, body.GetAlternativeHolsterBone(name));
            // (a view whose model is gone already throws as it is let go of: 2026-12-20 09:42:35, going into the hideout,
            // out of a night-vision device's Deinit. It cut off the frame, and the rest of what this mod hands back.)
            try
            {
                body.SlotViews.AddOrReplace(name, view)?.Dispose();
            }
            catch (System.Exception e)
            {
                Plugin.Log?.LogInfo($"Hideout gear: the old view of {name} could not be let go of ({e.GetType().Name}).");
            }
        }
        return true;
    }
}
