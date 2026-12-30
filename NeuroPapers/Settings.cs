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
        StartPlaying = file.Bind("Control", "StartPlaying", true,
            "Whether Neuro takes control when the game starts. false = you play, until you press the key below.").Value;
        // As text, because BepInEx would write all 300 possible keys in the file otherwise.
        var key = file.Bind("Control", "SwitchKey", "F8",
            "Press this key in the game to play yourself, and again to let Neuro play. Examples: F8, Home, Insert.").Value;
        if (Enum.TryParse<KeyCode>(key, true, out var code)) SwitchKey = code;
        else Plugin.Logger.LogWarning($"SwitchKey '{key}' isn't a key, using {SwitchKey}");
        FreeActions = file.Bind("Control", "FreeActions", true,
            "true = Neuro hears what is new and acts when she wants. If she does nothing she is poked now and then, and in " +
            "the end she has to choose. false = she has to choose right away, every time.").Value;
        OpenDocuments = file.Bind("Control", "OpenDocuments", true,
            "With FreeActions: true = Neuro opens every document herself. false = they are opened for her, which costs fewer AI requests.").Value;
        PokeSeconds = System.Math.Max(2, file.Bind("Control", "PokeSeconds", 6,
            "With FreeActions: about how many seconds Neuro gets to react before she is poked. After something silent, such as a " +
            "paper, the first poke already comes after about 2 seconds. While she does nothing, the next ones take twice as " +
            "long. Every poke can cost an AI request.").Value);
        ForceSeconds = System.Math.Max(3, file.Bind("Control", "ForceSeconds", 20,
            "With FreeActions: seconds without an action until she has to choose.").Value);
        MenuSeconds = System.Math.Max(0, file.Bind("Control", "MenuSeconds", 2,
            "How many seconds the main menu waits before every click, so people can follow it. 0 = as fast as possible.").Value);
        SlowShift = file.Bind("Control", "SlowShift", true,
            "true = the clock of the working day slows down step by step while Neuro could do something but doesn't, so talking " +
            "costs less of the day. It is normal again as soon as she acts. After losing because of money, it is also 10 to 30% slower until she gets " +
            "past that day. People and attacks don't slow down.").Value;
        // Without FreeActions she hears nothing but the questions, so then they always have everything in them.
        RepeatRules = file.Bind("Control", "RepeatRules", true,
            "With FreeActions: true = every traveller comes with the whole message again: the rules of today, the date, the wanted list, " +
            "the papers. false = only with what is new, which costs fewer tokens.").Value || !FreeActions;
        Hints = file.Bind("Control", "Hints", false,
            "Gives advice on how to check people. Meant for smaller AIs that need more help.").Value;
        FastTest = file.Bind("Testing", "FastTest", false,
            "Runs the game about 3x too fast, to test several days quickly. Keep it off for normal play.").Value;
    }

    // Others can read these, only this class can change them ("private set").
    public static bool StartPlaying { get; private set; }
    public static KeyCode SwitchKey { get; private set; } = KeyCode.F8;
    public static bool FreeActions { get; private set; }
    public static bool OpenDocuments { get; private set; }
    public static int PokeSeconds { get; private set; }
    public static int FirstPoke => System.Math.Min(2, PokeSeconds);
    public static int NextPoke => 2 * PokeSeconds;  // after a poke that she didn't react to
    public static int ForceSeconds { get; private set; }
    public static int MenuSeconds { get; private set; }
    public static bool SlowShift { get; private set; }
    public static bool RepeatRules { get; private set; }
    public static bool Hints { get; private set; }
    public static bool FastTest { get; private set; }
}
