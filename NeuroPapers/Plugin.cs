// THE START OF THE MOD. BepInEx (the mod loader) finds this class and calls Load() once at launch.
using BepInEx;
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP;
using HarmonyLib;

// Tells BepInEx who we are: a unique id, a name and a version.
[BepInPlugin("you.papers.neuro", "Neuro Papers", "0.2.10")]
public class Plugin : BasePlugin
{
    // Writes to BepInEx/LogOutput.log. All files use this one.
    internal static ManualLogSource Logger = null!;

    // Runs once, when the game starts.
    public override void Load()
    {
        Logger = Log;
        Settings.Load();  // before the patches, which need them
        new Harmony("you.papers.neuro").PatchAll();  // switch on every [HarmonyPatch] in this project

        Neuro.Start();  // connect to Neuro
    }
}

// Runs after the game puts a new traveller in the booth. __0 is that traveller (null = nobody).
[HarmonyPatch(typeof(play.day.booth.TravelerEnt), "setTraveler")]
static class NewTravelerPatch
{
    static void Postfix(play.day.Traveler __0)
    {
        if (__0 != null) Auto.NewTraveller(__0);
    }
}
