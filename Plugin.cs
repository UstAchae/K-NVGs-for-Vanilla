using System;
using System.Collections.Generic;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP;
using BepInEx.Unity.IL2CPP.Configuration;
using UnityEngine;

namespace KNvgsLite;

// K-3PS-C's goggles before the game's own first-person camera (SPT 5.0.0): only where they stand from the eyes is taken from
// there. Nothing moves them against the view here, so they are a mask: drawn once from the real model, and again only when
// something of it changes (flipped, its mount set, the field of view). With K-3PS-C installed this mod does nothing.
[BepInPlugin(PluginGuid, PluginName, PluginVersion)]
[BepInDependency(ThirdPersonGuid, BepInDependency.DependencyFlags.SoftDependency)]
public sealed class Plugin : BasePlugin
{
    public const string PluginGuid = "justachae.nvgslite";
    public const string PluginName = "K-3PS-C's NVGs Lite";
    public const string PluginVersion = "0.1.0";
    private const string ThirdPersonGuid = "justachae.thirdpersoncamera";

    internal new static ManualLogSource? Log;

    public override void Load()
    {
        Log = base.Log;
        if (IL2CPPChainloader.Instance.Plugins.ContainsKey(ThirdPersonGuid))
        {
            Log.LogWarning("K-3PS-C is installed and draws the goggles itself: this mod stays off. Use one of the two.");
            return;
        }
        Bind();
        GamePatches.Install();
        AddComponent<Host>();
        Log.LogInfo($"K-NVGs-Lite {PluginVersion} loaded.");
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
        const string look = "01 夜视仪", mount = "02 夜视仪挂架";
        Follow(look, 0, "总开关", true, "关掉后夜视仪完全按游戏原样显示。", v => LiteGoggles.Enabled = v);
        Follow(look, 1, "遮罩亮度", 1f, "夜视仪外壳的亮度。它本来就会跟着周围环境变亮变暗，这里是在那之上再乘的倍数。", v => LiteGoggles.MaskBrightness = v, new AcceptableValueRange<float>(0f, 3f));
        Follow(look, 2, "目镜光晕", false, "目镜的光散到镜片边缘和眼罩上的一圈柔光。", v => LiteGoggles.EyepieceGlow = v);
        const string only = "只在夜视仪开着、并且没有瞄准时有效。每个支架各自记住自己调好的位置。";
        void Key(int order, string key, KeyCode main, KeyCode with, Action<KeyboardShortcut> set) => Follow(mount, order, key, new KeyboardShortcut(main, with), only, set);
        Key(0, "挂架升高", KeyCode.Equals, KeyCode.LeftAlt, v => LiteGoggles.RaiseMount = v);
        Key(1, "挂架降低", KeyCode.Minus, KeyCode.LeftAlt, v => LiteGoggles.LowerMount = v);
        Key(2, "挂架仰起", KeyCode.Equals, KeyCode.LeftShift, v => LiteGoggles.TiltUp = v);
        Key(3, "挂架俯下", KeyCode.Minus, KeyCode.LeftShift, v => LiteGoggles.TiltDown = v);
        Key(4, "挂架往前", KeyCode.Equals, KeyCode.LeftControl, v => LiteGoggles.SlideForward = v);
        Key(5, "挂架往后", KeyCode.Minus, KeyCode.LeftControl, v => LiteGoggles.SlideBack = v);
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
        ["关掉后夜视仪完全按游戏原样显示。"] = "Off: the goggles are shown exactly as the game has them.",
        ["遮罩亮度"] = "Mask brightness",
        ["夜视仪外壳的亮度。它本来就会跟着周围环境变亮变暗，这里是在那之上再乘的倍数。"] = "How bright the goggles' housing is. It already follows the light around you; this multiplies it.",
        ["目镜光晕"] = "Eyepiece glow",
        ["目镜的光散到镜片边缘和眼罩上的一圈柔光。"] = "A soft glow of the eyepieces' light on the lens edges and the eyecups.",
        ["只在夜视仪开着、并且没有瞄准时有效。每个支架各自记住自己调好的位置。"] = "Works only while the goggles are on and you are not aiming. Each mount remembers its own position.",
        ["挂架升高"] = "Raise mount",
        ["挂架降低"] = "Lower mount",
        ["挂架仰起"] = "Tilt up",
        ["挂架俯下"] = "Tilt down",
        ["挂架往前"] = "Slide forward",
        ["挂架往后"] = "Slide back",
    };
}

// The per-frame part, on an object of BepInEx's own that lives as long as the game.
public sealed class Host : MonoBehaviour
{
    public Host(IntPtr pointer) : base(pointer) { }

    public void LateUpdate()
    {
        try
        {
            LiteGoggles.LateUpdate();
        }
        catch (Exception e)
        {
            Il2.Once($"The frame's update failed (said once): {e}");
        }
    }
}
