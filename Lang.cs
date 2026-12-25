using System;
using System.IO;
using System.Linq;
using BepInEx.Configuration;
using UnityEngine;

namespace KNvgsVanilla;

// The language of the F12 window and of this mod's own on-screen words: Chinese when the game is set to Chinese, English
// otherwise (read once at start from the game's own settings file, so a change in game applies on the next start).
// Settings keep their Chinese names in the config file: only what is shown changes, so saved values stay.
internal static partial class Lang
{
    internal static readonly bool Zh = ReadZh();

    private static bool ReadZh()
    {
        try
        {
            // SPT keeps the game's settings in its own folder (SPT_Runtime/user/sptSettings), not in the player's AppData:
            // the AppData file is the live game's, read only when SPT's is not there.
            string path = new[]
            {
                Path.Combine(BepInEx.Paths.GameRootPath, "SPT_Runtime", "user", "sptSettings", "Game.ini"),
                Path.Combine(BepInEx.Paths.GameRootPath, "user", "sptSettings", "Game.ini"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Battlestate Games", "Escape from Tarkov", "Settings", "Game.ini"),
            }.FirstOrDefault(File.Exists);
            if (path == null)
                return false;
            System.Text.RegularExpressions.Match m = System.Text.RegularExpressions.Regex.Match(File.ReadAllText(path), "\"Language\"\\s*:\\s*\"([^\"]*)\"");
            bool zh = m.Success && (m.Groups[1].Value.StartsWith("ch", StringComparison.OrdinalIgnoreCase) || m.Groups[1].Value.StartsWith("zh", StringComparison.OrdinalIgnoreCase));
            Plugin.Log?.LogInfo("F12 language: " + (zh ? "Chinese" : "English") + " (the game's \"" + (m.Success ? m.Groups[1].Value : "?") + "\", " + path + ")");
            return zh;
        }
        catch { return false; }
    }

    private const string NotInstalledZh = " [未安装]";

    // The text to show for a Chinese text: itself in Chinese, else its English (text with no entry, e.g. already English,
    // as it is). A "[未安装]" after a name is said too.
    internal static string T(string? zh)
    {
        if (zh == null || Zh) return zh ?? "";
        if (En.TryGetValue(zh, out string en)) return en;
        if (zh.EndsWith(NotInstalledZh, StringComparison.Ordinal))
            return T(zh.Substring(0, zh.Length - NotInstalledZh.Length)) + En[NotInstalledZh];
        if (zh.Any(c => c >= '\u4e00' && c <= '\u9fff'))
            Plugin.Log?.LogWarning("No English for: " + zh);
        return zh;
    }

    // A list of words to choose from, drawn as buttons showing each one's text (the F12 window shows a list's values as
    // they are stored, which stay Chinese).
    // At most two to a row, the words wrapped in the button: wider, they widened the whole F12 window (six ECOTI modes in
    // one row, the user's, 2026-12-22).
    internal static Action<ConfigEntryBase> ChoiceDrawer(object[] values) => entry =>
    {
        _choice ??= new GUIStyle(GUI.skin.button) { wordWrap = true };
        GUILayout.BeginVertical();
        for (int row = 0; row < values.Length; row += 2)
        {
            GUILayout.BeginHorizontal();
            for (int i = row; i < Math.Min(row + 2, values.Length); i++)
            {
                bool on = Equals(entry.BoxedValue, values[i]);
                if (GUILayout.Toggle(on, T(values[i] as string ?? values[i].ToString()), _choice, GUILayout.MinWidth(0f), GUILayout.ExpandWidth(true)) && !on)
                    entry.BoxedValue = values[i];
            }
            GUILayout.EndHorizontal();
        }
        GUILayout.EndVertical();
    };

    private static GUIStyle? _choice;
}
