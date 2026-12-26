using EFT.UI;
using UnityEngine.UI;

namespace KNvgsVanilla;

// The white dot in the middle of the screen (the game's sign that something near can be used, ActionPanel's pointer) not shown
// while aiming with the goggles before the eyes: it stood in the sight's picture (the user's, 2026-12-26). The game itself only
// puts its whole panel 200 units lower as one aims, the dot with it; the list of what can be done still goes there. With the
// goggles up or off it is the game's own.
internal static class AimDot
{
    private static Image? _dot, _hidden;
    private static bool _aimed;

    // (Also asked as something to use comes into reach or goes, aimed or not.)
    internal static void MovedPostfix(ActionPanel __instance, bool __0)
    {
        GamePatches.Ran[(int)GamePatches.Id.AimDot] = true;
        _dot = __instance._pointer?.Image;
        _aimed = !__0;
        Update();
    }

    // Each frame: the goggles may be switched while aiming.
    internal static void Update()
    {
        bool hide = _aimed && VanillaGoggles.On && VanillaGoggles.Active;
        if (!hide && _hidden is null)
            return;
        if (_hidden is not null && (!hide || !Il2.Same(_hidden, _dot)))
        {
            if (_hidden != null)
                _hidden.enabled = true;
            _hidden = null;
        }
        if (!hide || _hidden is not null || _dot == null)
            return;
        _dot.enabled = false;
        _hidden = _dot;
        Il2.Once("Aiming: the dot in the middle of the screen is not shown.");
    }
}
