using System;
using System.Collections.Generic;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP;
using BepInEx.Unity.IL2CPP.Configuration;
using UnityEngine;

namespace KNvgsVanilla;

// K-3PS-C's goggles before the game's own first-person camera (SPT 5.0.0): only where they stand from the eyes is taken from
// there. Nothing moves them against the view here, so they are a mask: drawn once from the real model, and again only when
// something of it changes (flipped, its mount set, the field of view). With K-3PS-C installed too, this mod works while that one's
// master switch is off.
[BepInPlugin(PluginGuid, PluginName, PluginVersion)]
[BepInDependency(ThirdPersonGuid, BepInDependency.DependencyFlags.SoftDependency)]
public sealed class Plugin : BasePlugin
{
    public const string PluginGuid = "justachae.nvgsvanilla";
    public const string PluginName = "K-3PS-C's NVGs for Vanilla";
    public const string PluginVersion = "1.1.0";
    private const string ThirdPersonGuid = "justachae.thirdpersoncamera";

    internal new static ManualLogSource? Log;

    public override void Load()
    {
        Log = base.Log;
        // (Loaded by now: a dependency.)
        bool beside = IL2CPPChainloader.Instance.Plugins.TryGetValue(ThirdPersonGuid, out PluginInfo? other);
        if (beside && !FollowOther(other!))
        {
            Log.LogWarning("K-3PS-C is installed and its master switch was not found: this mod stays off.");
            return;
        }
        Bind();
        GamePatches.Install(beside);
        AddComponent<Host>();
        Log.LogInfo($"K-NVGs-for-Vanilla {PluginVersion} loaded.");
    }

    // K-3PS-C's master switch ("总开关", in no section): on, the goggles are its own; off, this mod's. False when there is none.
    private static bool FollowOther(PluginInfo other)
    {
        if (other.Instance is not BasePlugin plugin || !plugin.Config.TryGetEntry("", "总开关", out ConfigEntry<bool> on))
            return false;
        VanillaGoggles.OtherIs(on.Value, true);
        // (After K-3PS-C's own handler, which was there first.)
        on.SettingChanged += (_, _) => VanillaGoggles.OtherIs(on.Value, false);
        Log?.LogInfo($"K-3PS-C is installed too, its master switch {(on.Value ? "on: this mod waits" : "off: this mod draws the goggles")}.");
        return true;
    }

    private void Follow<T>(string section, int order, string key, T value, string description, Action<T> set, AcceptableValueBase? range = null)
    {
        ConfigEntry<T> entry = Config.Bind(section, key, value, new ConfigDescription(description, range, new ConfigurationManagerAttributes
        {
            Order = 100 - order, DispName = Lang.T(key), Category = Lang.T(section), Description = Lang.T(description),
        }));
        entry.SettingChanged += (_, _) => set(entry.Value);
        set(entry.Value);
    }

    private void Bind()
    {
        const string look = "01 夜视仪", mount = "02 夜视仪挂架", heat = "03 T-7 热成像";
        Follow(look, 0, "总开关", true, "关掉后夜视仪完全按游戏原样显示。同时装了 K-3PS-C 时，要先关掉 K-3PS-C 的总开关，这个模组才会工作。", v => VanillaGoggles.Enabled = v);
        Follow(look, 1, "遮罩亮度", 1f, "夜视仪外壳的亮度。它本来就会跟着周围环境变亮变暗，这里是在那之上再乘的倍数。", v => VanillaGoggles.MaskBrightness = v, new AcceptableValueRange<float>(0f, 3f));
        Follow(look, 2, "目镜光晕", false, "目镜的光散到镜片边缘和眼罩上的一圈柔光。", v => VanillaGoggles.EyepieceGlow = v);
        Follow(look, 3, "近处虚化", false, "夜视仪对焦在远处，近处的手、枪和机瞄是虚的，越近越虚，几米外是清楚的。倍镜里的画面不会虚。关掉后近处也是清楚的。只影响夜视仪，T-7 另有开关。", v => VanillaGoggles.NearBlurOn = v);
        const string only = "只在夜视仪开着、并且没有瞄准时有效。每个支架各自记住自己调好的位置。";
        void Key(int order, string key, KeyCode main, KeyCode with, Action<KeyboardShortcut> set) => Follow(mount, order, key, new KeyboardShortcut(main, with), only, set);
        Key(0, "挂架升高", KeyCode.Equals, KeyCode.LeftAlt, v => VanillaGoggles.RaiseMount = v);
        Key(1, "挂架降低", KeyCode.Minus, KeyCode.LeftAlt, v => VanillaGoggles.LowerMount = v);
        Key(2, "挂架仰起", KeyCode.Equals, KeyCode.LeftShift, v => VanillaGoggles.TiltUp = v);
        Key(3, "挂架俯下", KeyCode.Minus, KeyCode.LeftShift, v => VanillaGoggles.TiltDown = v);
        Key(4, "挂架往前", KeyCode.Equals, KeyCode.LeftControl, v => VanillaGoggles.SlideForward = v);
        Key(5, "挂架往后", KeyCode.Minus, KeyCode.LeftControl, v => VanillaGoggles.SlideBack = v);
        void Turned(string v) => VanillaGoggles.ThermalBlackHot = v == "黑热";
        ConfigEntry<string> polarity = Config.Bind(heat, "T-7 画面", "白热", new ConfigDescription("白热是越热越亮，黑热是越热越暗。也可以用下面的快捷键切换。", new AcceptableValueList<string>("白热", "黑热"), new ConfigurationManagerAttributes
        {
            Order = 100, DispName = Lang.T("T-7 画面"), Category = Lang.T(heat), Description = Lang.T("白热是越热越亮，黑热是越热越暗。也可以用下面的快捷键切换。"),
            CustomDrawer = Lang.ChoiceDrawer(new object[] { "白热", "黑热" }),
        }));
        polarity.SettingChanged += (_, _) => Turned(polarity.Value);
        Turned(polarity.Value);
        VanillaGoggles.ThermalPolarityTurned = () => polarity.Value = polarity.Value == "黑热" ? "白热" : "黑热";
        const string down = "只在 T-7 翻下并打开时有效。";
        Follow(heat, 1, "切换白热黑热", new KeyboardShortcut(KeyCode.RightArrow), down, v => VanillaGoggles.ThermalNextKey = v);
        Follow(heat, 2, "切换白热黑热（第二个键）", new KeyboardShortcut(KeyCode.LeftArrow), down, v => VanillaGoggles.ThermalPreviousKey = v);
        Follow(heat, 3, "T-7 放大", new KeyboardShortcut(KeyCode.UpArrow), "只在 T-7 翻下并打开时有效。放大到 2 倍，只是把中间拉大，不会更清楚。", v => VanillaGoggles.ThermalZoomInKey = v);
        Follow(heat, 4, "T-7 缩小", new KeyboardShortcut(KeyCode.DownArrow), "按一下回到 1 倍。", v => VanillaGoggles.ThermalZoomOutKey = v);
        Follow(heat, 5, "热成像近处虚化", false, "T-7 的镜头对焦在远处，近处的手和枪是虚的，越近越虚，几米外是清楚的。关掉后近处也是清楚的。", v => VanillaGoggles.ThermalNearOn = v);
    }
}

internal static partial class Lang
{
    private static readonly Dictionary<string, string> En = new()
    {
        [NotInstalledZh] = " [not installed]",
        ["01 夜视仪"] = "01 Night vision goggles",
        ["02 夜视仪挂架"] = "02 Goggle mount",
        ["总开关"] = "Enabled",
        ["关掉后夜视仪完全按游戏原样显示。同时装了 K-3PS-C 时，要先关掉 K-3PS-C 的总开关，这个模组才会工作。"] = "Off: the goggles are shown exactly as the game has them. With K-3PS-C installed too, this mod works only while K-3PS-C's own master switch is off.",
        ["遮罩亮度"] = "Mask brightness",
        ["夜视仪外壳的亮度。它本来就会跟着周围环境变亮变暗，这里是在那之上再乘的倍数。"] = "How bright the goggles' housing is. It already follows the light around you; this multiplies it.",
        ["目镜光晕"] = "Eyepiece glow",
        ["目镜的光散到镜片边缘和眼罩上的一圈柔光。"] = "A soft glow of the eyepieces' light on the lens edges and the eyecups.",
        ["近处虚化"] = "Near blur",
        ["热成像近处虚化"] = "Thermal near blur",
        ["T-7 的镜头对焦在远处，近处的手和枪是虚的，越近越虚，几米外是清楚的。关掉后近处也是清楚的。"] = "The T-7's lens is focused far away: your hands and gun are blurred, the nearer the more, and from a few metres on it is sharp. Off: what is near is sharp too.",
        ["夜视仪对焦在远处，近处的手、枪和机瞄是虚的，越近越虚，几米外是清楚的。倍镜里的画面不会虚。关掉后近处也是清楚的。只影响夜视仪，T-7 另有开关。"] = "The goggles are focused far away: your hands, gun and iron sights are blurred, the nearer the more, and from a few metres on it is sharp. The picture in a magnified sight stays sharp. Off: what is near is sharp too. For the night vision goggles only; the T-7 has a switch of its own.",
        ["只在夜视仪开着、并且没有瞄准时有效。每个支架各自记住自己调好的位置。"] = "Works only while the goggles are on and you are not aiming. Each mount remembers its own position.",
        ["挂架升高"] = "Raise mount",
        ["挂架降低"] = "Lower mount",
        ["挂架仰起"] = "Tilt up",
        ["挂架俯下"] = "Tilt down",
        ["挂架往前"] = "Slide forward",
        ["挂架往后"] = "Slide back",
        ["03 T-7 热成像"] = "03 T-7 thermal",
        ["T-7 画面"] = "T-7 picture",
        ["白热是越热越亮，黑热是越热越暗。也可以用下面的快捷键切换。"] = "White hot is brighter the hotter, black hot is darker the hotter. Can also be switched with the keys below.",
        ["白热"] = "White hot",
        ["黑热"] = "Black hot",
        ["只在 T-7 翻下并打开时有效。"] = "Works only while the T-7 is down and on.",
        ["切换白热黑热"] = "Switch white hot / black hot",
        ["切换白热黑热（第二个键）"] = "Switch white hot / black hot (second key)",
        ["T-7 放大"] = "T-7 zoom in",
        ["只在 T-7 翻下并打开时有效。放大到 2 倍，只是把中间拉大，不会更清楚。"] = "Works only while the T-7 is down and on. Zooms to 2x: the middle is enlarged, not made clearer.",
        ["T-7 缩小"] = "T-7 zoom out",
        ["按一下回到 1 倍。"] = "Back to 1x.",
    };
}

// The per-frame part, on an object of BepInEx's own that lives as long as the game.
public sealed class Host : MonoBehaviour
{
    public Host(IntPtr pointer) : base(pointer) { }

    // Kept: the game holds only the native side of them. Ahead of the game's own, which light the infrared lamps.
    private static Camera.CameraCallback? _preCull, _postRender;

    public void Start()
    {
        _preCull = (Camera.CameraCallback)new Action<Camera>(VanillaGoggles.PreCull);
        Camera.onPreCull = Il2CppSystem.Delegate.Combine(_preCull, Camera.onPreCull).Cast<Camera.CameraCallback>();
        _postRender = (Camera.CameraCallback)new Action<Camera>(VanillaGoggles.PostRender);
        Camera.onPostRender = Il2CppSystem.Delegate.Combine(Camera.onPostRender, _postRender).Cast<Camera.CameraCallback>();
    }

    public void LateUpdate()
    {
        try
        {
            Early.Update(static text => Plugin.Log?.LogInfo(text));
            VanillaGoggles.LateUpdate();
            AimDot.Update();
        }
        catch (Exception e)
        {
            Il2.Once($"The frame's update failed (said once): {e}");
        }
    }
}
