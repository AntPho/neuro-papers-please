using System.Collections.Concurrent;
using System.Reflection;
using HarmonyLib;
using test.auto;
using UnityEngine;

static class Auto
{
    internal static readonly ConcurrentQueue<Command> Decisions = new();
    internal static play.Bootstrap? Bootstrap;
    static AutoInput? input;
    static AutoInput? menuInput; // while clicking through the menus
    static AutoTraveler? hand;   // set while handling a traveller's papers
    static AutoEnv? env;
    static bool calling, clicked; // waiting to call the next traveller; megaphone clicked

    static Inspector? inspector;
    static readonly List<Inspector> findings = new(); // finished inspections of this traveller
    static readonly HashSet<string> compared = new();
    static readonly HashSet<string> unusable = new();          // facts that couldn't be clicked
    static readonly Dictionary<string, bool> glanced = new();  // checks she gets for free, decided once each
    static readonly System.Random random = new();
    // How often she notices something without inspecting it: 0 = never, 1 = always
    const double GlanceChance = 0.25;                           // things that are fine
    const double GlanceWrongChance = 0.8;                      // things that are wrong
    static bool asking, sawWorking;                // waiting for the papers, then ask Neuro
    static long workingSince, quietSince;
    static bool pending;                           // Neuro is deciding
    static string askedAbout = "";                 // what she could do when asked
    static long leavingUntil;                      // detained: give the guards time to come
    static bool stamping;                          // the current steps end this traveller's visit
    static long handDeadline, nextWatch;

    const string HowTo = "## How to check a traveller\n" +
        "- If a rule needs a document that isn't here, inspect Booth/Counter against that rule.\n" +
        "- Compare the same fact on different papers, the papers with the rulebook's lists, and what was said with the papers.\n" +
        "- Papers expire. An expiration date before today's date is a discrepancy: inspect it against Booth/Clock.\n" +
        "- You can't see pictures, faces or seals. Inspect them to find out if they are right.\n" +
        "- Don't inspect everything. You can read text yourself, so only inspect what looks wrong or what you can't see.\n" +
        "- After a discrepancy the traveller is questioned. They may hand over a missing paper or explain it, and " +
        "new options may appear, such as searching, fingerprinting or detaining.\n";

    internal static void NewTraveller()
    {
        findings.Clear();
        compared.Clear();
        unusable.Clear();
        glanced.Clear();
        calling = sawWorking = pending = false;
        asking = true;
        leavingUntil = 0;
    }
    static int updates, lastFrame;
    static long nextStat;

    // The auto-player counts time in frames and expects 20 per second. We run it at 60
    // (with its timings scaled to match) so mouse movement is smooth.
    const int StepsPerSecond = 60;
    static double pendingSteps;
    static int inputFrame;

    internal static void Tick(Game game, ref app.ent.Input current)
    {
        Bootstrap ??= game.bootstrap;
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
            if (Menu.DayStarted(game)) NewDay();
            if (!Menu.InDay(game))
            {
                if (hand != null || inspector != null || asking || calling || pending)
                {
                    Plugin.Logger.LogInfo("DAY ended");
                    if (pending) Neuro.Cancel();
                    End();
                    input = null; // may be in the middle of a click
                }
                Navigate(game, ref current);
                return;
            }

            if (hand == null)
            {
                if (Bootstrap != null && Decisions.TryDequeue(out var command))
                {
                    calling = pending = false;
                    if (!StartInput(current)) return;
                    if (command.Name == "inspect")
                    {
                        compared.Add($"{command.First} vs {command.Second}");
                        inspector = new Inspector(env!, input!, command.First!, command.Second!);
                    }
                    else Begin(command.Name);
                }
                else if (inspector != null) Inspect(ref current);
                else if (asking) TryAsk();
                else if (calling) CallNext(ref current);
                else if (pending) WatchBooth();
                if (hand == null) return;
            }

            if (!input!.get_running() && !hand.isDone()) hand.runNextStep();
            StepInput(ref current);

            var timedOut = Environment.TickCount64 > handDeadline;
            if (timedOut) Plugin.Logger.LogWarning("AUTO steps took too long, asking again");
            if (timedOut || hand.isDone() && !input.get_running())
            {
                hand = null;
                if (stamping && !timedOut) StartCalling();
                else AskAgain();
            }
        }
        catch (Exception e)
        {
            Plugin.Logger.LogError($"Auto: {e}");
            End();
        }
    }

    // Clicks through the menus. The real mouse keeps working between clicks.
    static void Navigate(Game game, ref app.ent.Input current)
    {
        if (menuInput == null || !menuInput.get_running())
        {
            menuInput = null;
            var next = Menu.Next(game, current.limitRect);
            if (next == null || !StartInput(current, false)) return;
            menuInput = input;
            menuInput!.run(next);
        }
        StepInput(ref current);
    }

    static void NewDay()
    {
        Plugin.Logger.LogInfo("DAY started, opening the booth");
        if (pending) Neuro.Cancel();
        End();
        Decisions.Clear();
        input = menuInput = null; // left over from another screen
        env = null;
        StartCalling();
    }

    static void StartCalling()
    {
        calling = true;
        clicked = false;
    }

    static void AskAgain()
    {
        asking = true;
        workingSince = quietSince = Environment.TickCount64;
    }

    // While Neuro decides: the traveller may leave, or new papers or buttons may appear
    static void WatchBooth()
    {
        if (Environment.TickCount64 < nextWatch) return; // searching the screen is slow
        nextWatch = Environment.TickCount64 + 500;
        if (!env!.hasBooth()) return;
        var booth = env.get_booth();
        if (!booth.autoIsWorking())
        {
            if (!booth.get_readyForNextTraveler()) return;
            Plugin.Logger.LogInfo("ASK withdrawn, the traveller left");
            pending = false;
            Neuro.Cancel();
            StartCalling();
        }
        else if (!env.isBoothWaitingOnSomething() && Options(booth) != askedAbout)
        {
            Plugin.Logger.LogInfo("ASK withdrawn, something new in the booth");
            pending = false;
            Neuro.Cancel();
            AskAgain();
        }
    }

    // Everything here is visible to the player: papers, the paper to stamp, lit buttons
    static string Options(play.day.booth.Booth booth) =>
        $"{booth.papers.length} {env!.getNextStampableDeskItem()?.idWithIndex} {string.Join(" ", Buttons().Select(b => b.Name))}";

    static IEnumerable<(string Name, play.day.EngineAction Action)> Buttons() => new[]
    {
        ("fingerprint", play.day.EngineAction.FINGERPRINT),
        ("search", play.day.EngineAction.SEARCH),
        ("detain", play.day.EngineAction.DETAIN)
    }.Where(b => env!.isEngineActionEnabled(b.Item2));

    static void Inspect(ref app.ent.Input current)
    {
        if (!input!.get_running() && inspector!.Step())
        {
            Plugin.Logger.LogInfo($"INSPECT {inspector.Result}");
            findings.Add(inspector);
            if (inspector.Failed) unusable.UnionWith(new[] { inspector.First, inspector.Second });
            inspector = null;
            AskAgain(); // the answers may have changed things, so look again
            return;
        }
        StepInput(ref current);
    }

    // Asks Neuro once the traveller has stopped talking and the papers are on the counter
    static void TryAsk()
    {
        if (Bootstrap == null) return;
        env ??= new AutoEnv(Bootstrap, null!);
        if (!env.hasBooth()) return;
        var booth = env.get_booth();
        var now = Environment.TickCount64;

        if (!booth.autoIsWorking())
        {
            if (sawWorking && booth.get_readyForNextTraveler()) // left without a stamp
            {
                asking = false;
                StartCalling();
            }
            return;
        }
        if (!sawWorking)
        {
            sawWorking = true;
            workingSince = quietSince = now;
        }

        if (now < leavingUntil) return;

        // Scripted lines can stay queued for a long time, so only wait for those up to 8 s
        if (env.isBoothWaitingOnSomething() || (booth.engine.get_opQueHasItems() && now - workingSince < 8000))
            quietSince = now;
        if (now - quietSince < 1000) return;
        asking = false;

        var facts = new HashSet<string>();
        var state = Desk.Describe(env, facts);

        // A missing paper that was handed over after all is no reason to deny any more
        bool ClearedUp(Inspector i) => Desk.IsHere(i.First, facts) || Desk.IsHere(i.Second, facts);
        var foundDiscrepancy = findings.Any(i => i.Discrepancy && !ClearedUp(i));
        if (findings.Count > 0)
            state += "## Your inspections of this traveller so far\n" + string.Concat(findings.Select(i =>
                $"- {i.Result}{(i.Discrepancy && ClearedUp(i) ? " CLEARED UP: they handed over the missing paper." : "")}\n"));

        // Without a passport the game gives a visa slip to stamp, for denials only
        var toStamp = env.getNextStampableDeskItem();
        var canStamp = toStamp != null;
        var passport = env.findDeskItemWithId("Passport");
        var hasPassport = passport != null && !passport.get_isInFiler();
        var canInspect = env.canInspect();
        var actions = new List<string>();
        if (canStamp && hasPassport) actions.Add("approve");
        if (canStamp && (foundDiscrepancy || !canInspect)) actions.Add("deny"); // no inspect mode on day 1
        if (hasPassport && booth.filer != null && passport!.get_canConfiscate()) actions.Add("confiscate_passport");
        actions.AddRange(Buttons().Select(b => b.Name));
        var comparisons = new Dictionary<string, Command>();
        if (canInspect)
        {
            comparisons = Desk.Comparisons(env, facts);
            foreach (var done in compared) comparisons.Remove(done);

            // With nothing to stamp, the only way on is to point out that the passport is
            // missing: the empty counter against the passport rule
            if (!canStamp && !hasPassport)
            {
                var missing = comparisons.Where(c =>
                    (c.Value.First is "Booth/Counter" or "Rules/RuleNeedPassport") &&
                    (c.Value.Second is "Booth/Counter" or "Rules/RuleNeedPassport")).ToList();
                if (missing.Count > 0) comparisons = missing.ToDictionary(c => c.Key, c => c.Value);
            }
            else
            {
                comparisons = Desk.Useful(comparisons, facts, unusable);
                state += Glance(booth, comparisons);
            }
        }
        if (comparisons.Count > 0) actions.Add("inspect");
        if (actions.Count == 0) // nothing to do yet, look again in a while
        {
            asking = true;
            quietSince = now + 4000;
            return;
        }

        // Also in the text, not only in the action's list, so she thinks about them before approving
        if (hasPassport && comparisons.Count > 0)
            state += "## Not checked yet: read and compare these yourself\n- " + string.Join("\n- ", comparisons.Keys) + "\n";

        state = HowTo + state;
        var query = "You are the border inspector. Check the traveller's papers against each other, today's date and the " +
            "rules in effect today, then pick your next action. " +
            "Read the expiration dates first. " +
            (hasPassport && canStamp ? "Approve if everything seems in order. " : "") +
            (foundDiscrepancy && canStamp ? "You found a discrepancy: deny the traveller unless it was cleared up. " : "") +
            (canStamp && !hasPassport ? "There is no passport to stamp, only a visa slip: deny the traveller with it. "
                : !canStamp && !hasPassport ? "There is no passport to stamp, so inspect what is missing. " : "") +
            (canStamp && !actions.Contains("deny") ? Neuro.DenyRule : "");
        Plugin.Logger.LogInfo($"ASK {string.Join(", ", actions)} (to stamp: {toStamp?.idWithIndex ?? "nothing"}, {comparisons.Count} inspections)\n{state}");
        askedAbout = Options(booth);
        pending = true;
        Neuro.Ask(state, query, actions, comparisons);
    }

    // Like an experienced inspector, she notices some things without inspect mode. Which ones is
    // random, except that she always reads the expiration dates. What is fine is taken off the
    // list; what is wrong still has to be inspected.
    static string Glance(play.day.booth.Booth booth, Dictionary<string, Command> comparisons)
    {
        var text = "";
        foreach (var (name, pair) in comparisons.ToList())
        {
            var relation = booth.get_boothEnv().getFactRelationship(pair.First, pair.Second);
            var wrong = relation?.TryCast<data.FactRelationship_DISAGREE>() != null;
            if (!glanced.TryGetValue(name, out var noticed))
                glanced[name] = noticed = name.Contains("Expiration") ||
                    random.NextDouble() < (wrong ? GlanceWrongChance : GlanceChance);
            if (!noticed) continue;

            if (wrong)
                text += $"- {name}: looks WRONG, inspect it to confirm\n";
            else
            {
                comparisons.Remove(name);
                if (relation?.TryCast<data.FactRelationship_AGREE>() != null) text += $"- {name}: looks fine\n";
            }
        }
        return text == "" ? "" : "## What you notice at a glance\n" + text;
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
        if (input == null && !StartInput(current)) return; // left before anything was clicked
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

    static bool StartInput(app.ent.Input real, bool inBooth = true)
    {
        var prop = real.GetType().GetProperties()
            .Where(p => p.PropertyType == typeof(app.vis.Rect))
            .OrderByDescending(p => p.Name.Contains("limit", StringComparison.OrdinalIgnoreCase))
            .FirstOrDefault();
        if (prop?.GetValue(real) is not app.vis.Rect rect) return false;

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
        if (inBooth) env = new AutoEnv(Bootstrap!, null!);
        return true;
    }

    static void Begin(string action)
    {
        var player = new AutoTraveler(env, input, new haxe.ds.StringMap(), null!);

        // Replace the built-in routine (which inspects every paper) with our own steps.
        // Push to steps, not queue(): queue() is only for use inside runStep, and
        // runNextStep() discards anything queued before it.
        player.clearSteps();
        player.steps.push(AutoStepTraveler.WaitForBoothWorking);
        stamping = action is "approve" or "deny";
        switch (action)
        {
            case "approve":
            case "deny":
                // Stamps whatever needs it: the passport, or the visa slip if there is none.
                // Use the game's own DENIED object, or it skips the reason stamp on later days.
                player.steps.push(AutoStepTraveler.StampAllPossible(
                    action == "approve" ? data.StampApprovalKind.APPROVED : data.StampApprovalKind.DENIED));
                player.steps.push(AutoStepTraveler.GiveAllPossible);
                break;
            case "fingerprint":
                player.steps.push(AutoStepTraveler.ClickEngineAction(play.day.EngineAction.FINGERPRINT));
                player.steps.push(AutoStepTraveler.WaitForDeskItemToAppear("FingerprintsBlank"));
                player.steps.push(AutoStepTraveler.Give("FingerprintsBlank"));
                player.steps.push(AutoStepTraveler.WaitForDeskItemToAppear("Fingerprints"));
                break;
            case "search":
                player.steps.push(AutoStepTraveler.ClickEngineAction(play.day.EngineAction.SEARCH));
                break;
            case "detain":
                player.steps.push(AutoStepTraveler.ClickEngineAction(play.day.EngineAction.DETAIN));
                leavingUntil = Environment.TickCount64 + 20_000;
                break;
            case "confiscate_passport":
                player.steps.push(AutoStepTraveler.ConfiscatePassport);
                break;
        }

        handDeadline = Environment.TickCount64 + 60_000;
        hand = player;
    }

    static void End()
    {
        hand = null;
        inspector = null;
        asking = calling = pending = false;
    }
}

[HarmonyPatch]
static class GameUpdatePatch
{
    static MethodBase TargetMethod() => AccessTools.Method(AccessTools.TypeByName("Game"), "update");
    static void Prefix(Game __instance, ref app.ent.Input __0) => Auto.Tick(__instance, ref __0);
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
