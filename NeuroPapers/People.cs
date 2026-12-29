// WHO IS TALKING. Gives the person in the booth a name, instead of "Them".
//

using System.Text.RegularExpressions;
using BepInEx.Unity.IL2CPP;  // to see which other mods are there

// Only names that a player would know too: somebody said it, showed it, or has been here before.
static class People
{
    public const string Unknown = "Them";
    static string kind = "";        // the game's word for people in a uniform: guardleft, guardright, boss, police
    static bool hooded;             // the messenger of Ezic, always the same face
    static bool introduced;         // she knows who this is
    static string passport = "";    // the name on the passport, once she has read it

    // The characters mod gives this guard another name and another head.
    static string Guard => IL2CPPChainloader.Instance.Plugins.ContainsKey("you.papers.characters") ? "Vedal" : "Calensk";

    // What to call the person in the booth right now.
    public static string Name => (kind, introduced) switch
    {
        ("guardleft", true) => $"{Guard} (guard)",
        ("guardright", true) => "Sergiu (guard)",
        ("guardleft" or "guardright", false) => "Military Person",
        ("boss", true) => "Your Boss",
        ("police", true) => "Vonel (investigator)",  // not "inspector", because that is what they call her
        ("boss" or "police", false) => "Official",
        _ when hooded && introduced => "Ezic Agent",
        _ => passport != "" ? passport : Unknown
    };

    // She has met them on an earlier day.
    public static bool IsKnown => introduced;

    // Somebody new is in the booth. The last visit of these people isn't always used: when a guard has died, an ordinary
    // person comes instead. So this looks at the person, and only uses the game's name of the visit to see if it is the first.
    public static void New(play.day.Traveler traveler)
    {
        kind = traveler.special ?? "";
        hooded = traveler.face?.spec?.toString()?.StartsWith("M-23-23-23-23") == true;
        introduced = (kind != "" || hooded) && traveler.specId is not ("PRISON_GUARD0" or "FRIENDLY_GUARD0" or "BOSS0" or "SECRET_POLICE_INTRO" or "EZIC_INTRO");
        passport = "";
        Plugin.Logger.LogInfo($"PERSON is called {Name}");
    }

    // They said something. From the next line on she knows their name.
    public static void Said(string text) => introduced |= kind switch
    {
        "guardleft" => text.Contains("My name is"),
        "guardright" => text.Contains("I am Sergiu"),
        "boss" => text.Contains("my responsibility"),
        _ => false
    };

    // She has read something that they put down.
    public static void Showed(string text)
    {
        if (kind == "police" && text.Contains("Vonel")) introduced = true;
        // "Baehlerov, Alan" becomes "Alan Baehlerov". Only the first passport: somebody may hand over the one of another person.
        if (kind != "" || hooded || passport != "" || Story.Gave) return;
        if (Regex.Match(text, @"\[Passport/Name\] ([^\n]+)") is { Success: true } found)
            passport = string.Join(" ", found.Groups[1].Value.Split(", ").Reverse()).Trim();
    }
}
