using System.Collections.Concurrent;
using System.Reflection;
using HarmonyLib;
using test.auto;

static class Auto
{
    internal static readonly ConcurrentQueue<bool> Decisions = new();
    internal static play.Bootstrap? Bootstrap;
    internal static app.ent.Input? Fake;
    static AutoInput? input;
    static AutoTraveler? hand;
    static long nextLog;

    internal static void Tick(object[] args)
    {
        try
        {
            if (hand == null)
            {
                if (Bootstrap == null || !Decisions.TryDequeue(out var approve)) return;
                var real = args[0];
                var prop = real.GetType().GetProperties()
                    .Where(p => p.PropertyType == typeof(app.vis.Rect))
                    .OrderByDescending(p => p.Name.Contains("limit", StringComparison.OrdinalIgnoreCase))
                    .FirstOrDefault();
                var rect = prop?.GetValue(real) as app.vis.Rect;
                Plugin.Logger.LogInfo($"Auto: rect from {prop?.Name} = {rect}");
                if (rect == null) return;
                input = new AutoInput(rect);
                hand = new AutoTraveler(new AutoEnv(Bootstrap, null!), input, new haxe.ds.StringMap(), null!);

                data.StampApprovalKind kind = approve
                    ? new data.StampApprovalKind_APPROVED()
                    : new data.StampApprovalKind_DENIED();
                hand.queue(AutoStepTraveler.WaitForDeskItemToAppear("Passport"));
                hand.queue(AutoStepTraveler.StampSequence("Passport", kind));
                hand.queue(AutoStepTraveler.GiveAllPossible);
            }

            if (Environment.TickCount64 >= nextLog)
            {
                nextLog = Environment.TickCount64 + 1000;
                Plugin.Logger.LogInfo($"Auto: running={input.get_running()} done={hand.isDone()} " +
                    $"status={hand.status().join(" | ")}");
            }

            if (!input!.get_running() && !hand.isDone()) hand.runNextStep();
            args[0] = input.stepAndGetInput();
            if (hand.isDone() && !input.get_running()) hand = null;
        }
        catch (Exception e)
        {
            Plugin.Logger.LogError($"Auto: {e}");
            hand = null;
        }
    }
    
}

[HarmonyPatch]
static class GameUpdatePatch
{
    static MethodBase TargetMethod() => AccessTools.Method(AccessTools.TypeByName("Game"), "update");
    static void Prefix(ref app.ent.Input __0)
    {
        var args = new object[] { __0 };
        Auto.Tick(args);
        Auto.Fake = ReferenceEquals(args[0], __0) ? null : (app.ent.Input)args[0];
        __0 = (app.ent.Input)args[0];
    }
}

[HarmonyPatch]
static class BootstrapPatch
{
    static IEnumerable<MethodBase> TargetMethods() =>
        AccessTools.GetDeclaredMethods(typeof(play.Bootstrap))
            .Where(m => !m.IsStatic && !m.IsSpecialName && !m.Name.StartsWith("__hx"));

    static void Postfix(object __instance) => Auto.Bootstrap ??= __instance as play.Bootstrap;
}

[HarmonyPatch(typeof(AutoEnv), "getRouteTabNode")]
static class NoRoutePatch
{
    static bool Prefix(ref object __result)
    {
        __result = null!;
        return false; // skip the original method
    }
}

[HarmonyPatch(typeof(play.day.booth.Booth), "react")]
static class ReachPatch
{
    static long next;

    static void Prefix(app.ent.Input __0)
    {
        if (Auto.Fake == null || Environment.TickCount64 < next) return;
        next = Environment.TickCount64 + 1000;
        Plugin.Logger.LogInfo($"REACH booth gets fake input: {__0.Pointer == Auto.Fake.Pointer}");
    }
}

[HarmonyPatch(typeof(AutoTraveler), "runStep")]
static class AutoRunStepTracePatch
{
    static void Prefix(AutoStepTraveler __0)
    {
        try
        {
            var step = __0;
            var type = step.GetType();

            Plugin.Logger.LogInfo(
                $"AUTO STEP: {type.FullName}");

            foreach (var field in type.GetFields(
                BindingFlags.Instance |
                BindingFlags.Public |
                BindingFlags.NonPublic))
            {
                try
                {
                    var value = field.GetValue(step);
                    Plugin.Logger.LogInfo(
                        $"  FIELD {field.Name} = {value ?? "<null>"}");
                }
                catch (Exception e)
                {
                    Plugin.Logger.LogInfo(
                        $"  FIELD {field.Name} = <read error: {e.GetType().Name}>");
                }
            }
        }
        catch (Exception e)
        {
            Plugin.Logger.LogError($"AUTO STEP TRACE: {e}");
        }
    }
}