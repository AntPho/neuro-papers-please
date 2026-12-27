// THE SETTINGS: everything players can change without building the mod again.

using BepInEx;
using BepInEx.Configuration;
using UnityEngine;  // KeyCode

// Kept in BepInEx/config/NeuroPapers.cfg. BepInEx makes that file the first time the game starts, with
// the descriptions below in it. Changes count from the next start of the game.
static class Settings
{
    // Called once by Plugin.cs, before anything else needs a setting.
    public static void Load()
    {
        var file = new ConfigFile(Path.Combine(Paths.ConfigPath, "NeuroPapers.cfg"), true);  // true = save it right away
        var chance = new AcceptableValueRange<double>(0, 1);

        GlanceChance = file.Bind("Hints", "GlanceChance", 0.1, new ConfigDescription(
            "How often Neuro is told that something looks fine, without inspecting it. 0 = never, 1 = always.", chance)).Value;
        GlanceWrongChance = file.Bind("Hints", "GlanceWrongChance", 0.1, new ConfigDescription(
            "How often Neuro is told that something looks wrong, without inspecting it. 0 = never, 1 = always. " +
            "Expiration dates are always noticed.", chance)).Value;
        StartPlaying = file.Bind("Control", "StartPlaying", true,
            "Whether Neuro takes control when the game starts. false = you play, until you press the key below.").Value;
        // As text, because BepInEx would write all 300 possible keys in the file otherwise.
        var key = file.Bind("Control", "SwitchKey", "F8",
            "Press this key in the game to play yourself, and again to let Neuro play. Examples: F8, Home, Insert.").Value;
        if (Enum.TryParse<KeyCode>(key, true, out var code)) SwitchKey = code;
        else Plugin.Logger.LogWarning($"SwitchKey '{key}' isn't a key, using {SwitchKey}");
        FastTest = file.Bind("Testing", "FastTest", false,
            "Runs the game about 3x too fast, to test several days quickly. Keep it off for normal play.").Value;
    }

    // Others can read these, only this class can change them ("private set").
    public static double GlanceChance { get; private set; }
    public static double GlanceWrongChance { get; private set; }
    public static bool StartPlaying { get; private set; }
    public static KeyCode SwitchKey { get; private set; } = KeyCode.F8;
    public static bool FastTest { get; private set; }
}
