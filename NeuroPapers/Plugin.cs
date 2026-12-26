// THE START OF THE MOD. BepInEx (the mod loader) finds this class and calls Load() once at launch.
using System.Reflection;
using BepInEx;
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP;
using HarmonyLib;

// Tells BepInEx who we are: a unique id, a name and a version.
[BepInPlugin("you.papers.neuro", "Neuro Papers", "0.1.0")]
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
        
        
        // Old code, switched off: it was used to find out how the game's auto-player works.
        // foreach (var c in AccessTools.GetDeclaredConstructors(typeof(test.auto.AutoRoute)))
        // Log.LogInfo($"ROUTE ({string.Join(", ", c.GetParameters().Select(p => p.ParameterType.FullName))})");
        // var flags = BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
        // var names = new[] { "AutoPlayer", "AutoTraveler", "AutoInput", "AutoEnv", "AutoGame", "Input" };

        // foreach (var type in AccessTools.GetTypesFromAssembly(Assembly.Load("Assembly-CSharp")))
        // {
        //     if (type.Namespace == "test.auto" && names.Contains(type.Name))
        //         foreach (var c in AccessTools.GetDeclaredConstructors(type))
        //             Log.LogInfo($"&&& NEW {type.Name}({string.Join(", ", c.GetParameters().Select(p => p.ParameterType.FullName))})");

        //     foreach (var m in AccessTools.GetDeclaredMethods(type))
        //     {
        //         if (m.Name.StartsWith("__hx") || m.Name.StartsWith("set_")) continue;
        //         var used = m.GetParameters().Select(p => p.ParameterType).Append(m.ReturnType);
        //         if (!used.Any(t => names.Contains(t.Name))) continue;
        //         var args = string.Join(", ", m.GetParameters().Select(p => p.ParameterType.Name));
        //         Log.LogInfo($"&&& {type.FullName}: {m.ReturnType.Name} {m.Name}({args})");
        //     }
        // }
    }
}

// Only for exploring, not used while playing: writes all values of an object to the log.
static class Dump
{
    public static void Object(string label, object? obj)
    {
        if (obj == null) return;
        Plugin.Logger.LogInfo($"--- {label} ---");
        // Which ones: public, belonging to an object, and made by this class itself.
        var flags = BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly;
        foreach (var p in obj.GetType().GetProperties(flags))
        {
            try { Plugin.Logger.LogInfo($"{p.Name} ({p.PropertyType.FullName}) = {p.GetValue(obj)}"); }
            catch (Exception e) { Plugin.Logger.LogWarning($"{p.Name}: {e.Message}"); }
        }
    }
}

// Only for exploring, not used while playing: writes what an object can do to the log.
static class Members
{
    static readonly HashSet<string> Seen = new();  // so every type is listed only once

    public static void List(object? obj)
    {
        if (obj == null) return;
        var type = obj.GetType();
        if (!Seen.Add(type.FullName!)) return;

        Plugin.Logger.LogInfo($"### {type.FullName}");
        var flags = BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly;
        foreach (var p in type.GetProperties(flags))
            Plugin.Logger.LogInfo($"###   prop {p.PropertyType.Name} {p.Name}");
        foreach (var m in type.GetMethods(flags).Where(m => !m.IsSpecialName))
        {
            var args = string.Join(", ", m.GetParameters().Select(a => a.ParameterType.Name));
            Plugin.Logger.LogInfo($"###   method {m.ReturnType.Name} {m.Name}({args})");
        }
    }
}

// Runs after the game puts a new traveller in the booth. __0 is that traveller (null = nobody).
[HarmonyPatch(typeof(play.day.booth.TravelerEnt), "setTraveler")]
static class NewTravelerPatch
{
    static void Postfix(play.day.Traveler __0)
    {
        if (__0 != null) Auto.NewTraveller();
    }
}
