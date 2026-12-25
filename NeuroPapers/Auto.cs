using System.Collections.Concurrent;
using System.Reflection;
using HarmonyLib;
using test.auto;
using UnityEngine;

static class Auto
{
    internal static readonly ConcurrentQueue<bool> Decisions = new();
    internal static play.Bootstrap? Bootstrap;
    static AutoInput? input;
    static AutoTraveler? hand;   // set while handling a traveller's papers
    static AutoEnv? env;
    static bool calling, clicked; // waiting to call the next traveller; megaphone clicked
    static int updates, lastFrame;
    static long nextStat;

    // The auto-player counts time in frames and expects 20 per second. We run it at 60
    // (with its timings scaled to match) so mouse movement is smooth.
    const int StepsPerSecond = 60;
    static double pendingSteps;
    static int inputFrame;

    internal static void Tick(ref app.ent.Input current)
    {
        updates++;
        if (Environment.TickCount64 >= nextStat)
        {
            nextStat = Environment.TickCount64 + 1000;
            var status = hand == null ? "-" : hand.status().join(" | ");
            Plugin.Logger.LogInfo($"SPEED updates={updates} frames={Time.frameCount - lastFrame} " +
                $"fixedDelta={app.Clock.fixedFrameDelta} auto={hand != null} status={status}");
            updates = 0;
            lastFrame = Time.frameCount;
        }
        try
        {
            if (hand == null)
            {
                if (Bootstrap != null && Decisions.TryDequeue(out var approve))
                {
                    calling = false;
                    Begin(current, approve);
                }
                else if (calling) CallNext(ref current);
                if (hand == null) return;
            }

            if (!input!.get_running() && !hand.isDone()) hand.runNextStep();
            StepInput(ref current);

            if (hand.isDone() && !input.get_running())
            {
                hand = null;
                calling = true;
                clicked = false;
            }
        }
        catch (Exception e)
        {
            Plugin.Logger.LogError($"Auto: {e}");
            End();
        }
    }

    static void StepInput(ref app.ent.Input current)
    {
        // Advance the fake input by real time, whatever the monitor's refresh rate.
        // At most one step per update, so a slow frame can't skip over a click.
        pendingSteps = System.Math.Min(pendingSteps + Time.unscaledDeltaTime * StepsPerSecond, 2);
        if (pendingSteps >= 1)
        {
            pendingSteps--;
            inputFrame++;
        }
        input!.clock.frameCount = inputFrame - 1; // stepAndGetInput adds 1
        current = input.stepAndGetInput();
    }

    // Clicks the megaphone once the booth is empty. The real mouse keeps working while we wait.
    static void CallNext(ref app.ent.Input current)
    {
        if (!input!.get_running())
        {
            if (!env!.hasBooth()) { calling = false; return; }
            var booth = env.get_booth();

            // The game ignores the megaphone unless both of these are true
            var ready = booth.get_readyForNextTraveler() && env.get_border().tutorIsReadyToCallNextTraveler();
            if (!ready)
            {
                if (clicked) Plugin.Logger.LogInfo("CALL next traveller called");
                else if (booth.get_timeIsUp()) Plugin.Logger.LogInfo("CALL day is over, not calling");
                else return; // the last traveller is still leaving
                calling = false;
                return;
            }

            // Scroll the megaphone into view first if it is off screen
            var drag = env.getNextOuterBoothExposeDrag();
            if (drag != null) input.run(drag.toInputAction(0, null!));
            else if (env.hasButton("outer-booth"))
            {
                input.run(test.auto.Action.Click(0, env.getButtonCenter("outer-booth")));
                clicked = true;
            }
            else return;
        }
        StepInput(ref current);
    }

    static void Begin(app.ent.Input real, bool approve)
    {
        var prop = real.GetType().GetProperties()
            .Where(p => p.PropertyType == typeof(app.vis.Rect))
            .OrderByDescending(p => p.Name.Contains("limit", StringComparison.OrdinalIgnoreCase))
            .FirstOrDefault();
        if (prop?.GetValue(real) is not app.vis.Rect rect) return;

        // Creating an AutoInput makes every clock in the game advance 1/20 s per frame, for
        // good. Put the old value back, or the game runs 3x too fast at 60 FPS.
        var oldDelta = app.Clock.fixedFrameDelta;
        try { input = new AutoInput(rect); }
        finally { app.Clock.fixedFrameDelta = oldDelta; }

        var scale = StepsPerSecond / 20;
        input.kDragPixelsPerFrame /= scale;
        input.kSwipeFrameCount *= scale;
        input.kSwipeCooldownFrameCount *= scale;
        input.kDefaultButtonDownFrameCount *= scale;
        input.kButtonUpFrameCount *= scale;
        input.kDefaultCooldownFrameCount *= scale;
        pendingSteps = 0;
        inputFrame = 1;

        env = new AutoEnv(Bootstrap!, null!);
        var player = new AutoTraveler(env, input, new haxe.ds.StringMap(), null!);

        data.StampApprovalKind kind = approve
            ? new data.StampApprovalKind_APPROVED()
            : new data.StampApprovalKind_DENIED();
        // Replace the built-in routine (which inspects every paper) with our own steps.
        // Push to steps, not queue(): queue() is only for use inside runStep, and
        // runNextStep() discards anything queued before it.
        player.clearSteps();
        player.steps.push(AutoStepTraveler.WaitForBoothWorking);
        player.steps.push(AutoStepTraveler.WaitForDeskItemToAppear("Passport"));
        player.steps.push(AutoStepTraveler.StampSequence("Passport", kind));
        player.steps.push(AutoStepTraveler.GiveAllPossible);

        hand = player;
    }

    static void End()
    {
        hand = null;
        calling = false;
    }
}

[HarmonyPatch]
static class GameUpdatePatch
{
    static MethodBase TargetMethod() => AccessTools.Method(AccessTools.TypeByName("Game"), "update");
    static void Prefix(ref app.ent.Input __0) => Auto.Tick(ref __0);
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
        return false;
    }
}

// Diagnostic: logs each step once, not on every retry
[HarmonyPatch(typeof(AutoTraveler), "runStep", new[] { typeof(AutoStepTraveler) })]
static class StepLogPatch
{
    static string? last;

    static void Prefix(AutoStepTraveler __0)
    {
        var step = __0.ToString();
        if (step == last) return;
        last = step;
        Plugin.Logger.LogInfo($"STEP {step}");
    }
}
