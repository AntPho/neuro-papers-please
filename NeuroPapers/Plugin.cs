using System.Reflection;
using BepInEx;
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP;
using HarmonyLib;

[BepInPlugin("you.papers.neuro", "Neuro Papers", "0.1.0")]
public class Plugin : BasePlugin
{
    internal static ManualLogSource Logger = null!;

    public override void Load()
    {
        Logger = Log;
        new Harmony("you.papers.neuro").PatchAll();

        Neuro.Start();
        
        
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

static class Dump
{
    public static void Object(string label, object? obj)
    {
        if (obj == null) return;
        Plugin.Logger.LogInfo($"--- {label} ---");
        var flags = BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly;
        foreach (var p in obj.GetType().GetProperties(flags))
        {
            try { Plugin.Logger.LogInfo($"{p.Name} ({p.PropertyType.FullName}) = {p.GetValue(obj)}"); }
            catch (Exception e) { Plugin.Logger.LogWarning($"{p.Name}: {e.Message}"); }
        }
    }
}

static class Members
{
    static readonly HashSet<string> Seen = new();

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

[HarmonyPatch(typeof(play.day.booth.TravelerEnt), "setTraveler")]
static class NewTravelerPatch
{
    static void Postfix(play.day.Traveler __0)
    {
        // if (__0 == null) return;
        // Dump.Object("NAME", __0.name);
        // Dump.Object("BOOTHENV", BoothEnvPatch.Env);
        // var env = BoothEnvPatch.Env;
        
        // if (env == null) return;
        // Plugin.Logger.LogInfo("@@@ PAPERS");
        // foreach (var key in Keys(env.paperInfos))
        //     Plugin.Logger.LogInfo($"@@@ paper: {key}");

        // Plugin.Logger.LogInfo("@@@ FACTS");
        // foreach (var key in Keys(env.facts.facts))
        // {
        //     try { Plugin.Logger.LogInfo($"@@@ {key} = {env.facts.getValueText(key, "")}"); }
        //     catch (Exception e) { Plugin.Logger.LogWarning($"@@@ {key}: {e.Message.Split('\n')[0]}"); }
        // }

        var env = BoothEnvPatch.Env;
        if (__0 == null || env == null) return;
        Neuro.Ask(BuildState(env));
        
    }

    static string BuildState(play.day.BoothEnv env)
    {
        var text = new System.Text.StringBuilder();
        text.AppendLine($"Today: {env.facts.getValueText("Bulletin/NowDate", "")}");

        foreach (var doc in new[] { "Passport", "EntryPermit" })
        {
            var fields = Keys(env.facts.facts)
                .Where(k => k.StartsWith(doc + "/"))
                .Select(k => k.Substring(doc.Length + 1))
                .Where(f => f is not ("Visible" or "Exists" or "Face") && !f.StartsWith("Emblem"))
                .ToList();
            if (fields.Count == 0) continue;

            text.AppendLine($"## {doc}");
            foreach (var f in fields)
                text.AppendLine($"- {f}: {env.facts.getValueText($"{doc}/{f}", "")}");
        }
        return text.ToString();

        static IEnumerable<string> Keys(haxe.ds.StringMap map)
        {
            var keys = map._keys;
            if (keys == null) yield break;
            for (var i = 0; i < keys.Length; i++)
                if (keys[i] != null) yield return keys[i];
        }
    }
}

[HarmonyPatch(typeof(play.day.BoothEnv), "clearTraveler")]
static class BoothEnvPatch
{
    internal static play.day.BoothEnv? Env;
    static void Prefix(play.day.BoothEnv __instance) => Env = __instance;
}
