// THE MAIN FILE. Everything that happens while Neuro plays starts here.
//
// How it works, in short:
//   1. The game calls its own Game.update() on every frame (about 60 times per second).
//   2. GameUpdatePatch (at the bottom) makes our Tick() run just before that.
//   3. Tick() looks at what is going on and does ONE small thing: ask Neuro, move the fake mouse, wait...
//   4. The fake mouse replaces the real one for that frame, so the game thinks a player is clicking.
//
// Because it runs every frame, nothing here may wait or sleep: that would freeze the game.
// Instead we remember what we are doing in the variables below, and carry on in the next frame.
//
// Words used in this file:
//   booth    = the room where the player works
//   hand     = a list of mouse actions being carried out, such as "stamp the passport"
//   AutoXyz  = the game's own auto-player. Its makers used it for testing, we use it to move the mouse.
//
// C# signs you will see a lot:
//   Type?      this may be null (= nothing)         a?.b     only read b if a isn't null
//   a ?? b     a, or b if a is null                 a ??= b  fill a with b if a is null
//   a!         "trust me, this isn't null"          x => y   a tiny function: takes x, returns y
//   $"{a}"     text with the value of a in it       is { } a "isn't null, and call it a"
//
// "using" lines: which toolboxes this file needs.

using System.Collections.Concurrent;  // ConcurrentQueue
using System.Reflection;  // MethodBase, for the patches
using HarmonyLib;  // Harmony: runs our code before or after the game's functions
using test.auto;  // the game's built-in auto-player
using UnityEngine;  // Time

// "static" means there is only one of it, so any file can simply write Auto.Something.
static class Auto
{
    // Neuro's answers. They arrive on another thread (the network one), so they go through a queue
    // that is safe to use from two threads: Neuro.cs puts them in, Tick() takes them out.
    internal static readonly ConcurrentQueue<Command> Decisions = new();
    // The game's main object for a day of play. The auto-player needs it to find anything.
    internal static play.Bootstrap? Bootstrap;
    // The fake mouse that is used right now.
    static AutoInput? input;
    static AutoInput? menuInput; // while clicking through the menus
    static AutoTraveler? hand;   // set while handling a traveller's papers
    // The auto-player's view of the game: it finds buttons, papers, the booth...
    static AutoEnv? env;
    static bool briefing;         // new day: show the bulletin before calling anyone
    static long briefUntil;       // stop waiting for the bulletin at this time
    static bool calling, clicked; // waiting to call the next traveller; megaphone clicked

    // Set while two facts are being compared in inspect mode.
    static Inspector? inspector;
    static readonly List<Inspector> findings = new(); // finished inspections of this traveller
    // Comparisons already done for this traveller, so she isn't offered them again.
    static readonly HashSet<string> compared = new();
    static readonly HashSet<string> unusable = new();          // facts that couldn't be clicked
    static readonly Dictionary<string, bool> glanced = new();  // checks she gets for free, decided once each
    static readonly System.Random random = new();
    static bool asking, sawWorking;                // waiting for the papers, then ask Neuro
    static long workingSince, quietSince;
    static bool pending;                           // Neuro is deciding
    static string askedAbout = "";                 // what she could do when asked
    static long leavingUntil;                      // detained: give the guards time to come
    static bool returning;                         // stamped: handing the papers back one by one
    static bool stamped;                           // done with this traveller, unless there is more to stamp
    static long handDeadline, nextWatch, nextAlarm;
    static PaperReader? reader;                    // set while looking at all sides of an item
    static readonly HashSet<string> read = new();  // items she has looked at completely
    static Shooter? shooter;                       // set while shooting
    static bool alarm;                             // Neuro was asked what to do about an attack
    static HashSet<string> before = new();         // items that were already here when this traveller came
    static bool poisonUsed;                        // tried on this traveller
    static readonly HashSet<string> kept = new();  // items she decided not to hand over
    static long keepUntil;
    static bool remarkable;                        // this visitor is worth remembering
    static bool special;                           // one of the game's scripted travellers, some have a story to tell

    const string HowTo = "## How to check a traveller\n" +
        "- If a rule needs a document that isn't here, inspect Booth/Counter against that rule.\n" +
        "- Compare the same fact on different papers, the papers with the rulebook's lists, and what was said with the papers.\n" +
        "- Papers expire. An expiration date before today's date is a discrepancy: inspect it against Booth/Clock.\n" +
        // (HowTo is sent with every question about a traveller. Neuro reads it, the code doesn't.)
        "- If a rule says that people from a country must be searched, inspect Booth/Face against that rule, then search them.\n" +
        "- You can't see pictures, faces or seals. Inspect them to find out if they are right.\n" +
        "- Don't inspect everything. You can read text yourself, so only inspect what looks wrong or what you can't see.\n" +
        "- After a discrepancy the traveller is questioned. They may hand over a missing paper or explain it, and " +
        "new options may appear, such as searching, fingerprinting or detaining.\n";

    // Forgets everything about the last traveller. Called by NewTravelerPatch (in Plugin.cs) when the
    // game brings in a new one.
    internal static void NewTraveller()
    {
        // First let Story.cs decide if the last visitor should be remembered. Special people only count when
        // they said at least 5 things.
        Story.Finish(said, remarkable || special && said.Count(s => s.StartsWith("Them: ")) >= 5);
        kept.Clear();
        keepUntil = 0;
        returning = stamped = remarkable = special = poisonUsed = false;
        // The next traveller's note or photo is a new one, but what she keeps stays known
        before = Papers().Select(p => p.idWithIndex).ToHashSet();
        read.IntersectWith(Papers().Where(p => !IsTheirs(p)).Select(p => Kind(p.idWithIndex)).ToList());
        findings.Clear();
        compared.Clear();
        unusable.Clear();
        glanced.Clear();
        said.Clear();
        // From here on: first wait for the papers (asking), then ask Neuro.
        calling = sawWorking = pending = false;
        asking = true;
        leavingUntil = 0;
    }

    // The game makes a new one now and then, and empties the old one
    internal static void UseBootstrap(play.Bootstrap? latest)
    {
        // Nothing useful yet, or still the same object: keep what we have. Pointer = its address in memory.
        if (latest?.layout == null || latest.Pointer == Bootstrap?.Pointer) return;
        Bootstrap = latest;
        env = null;  // made for the old one, so make a new one when needed
    }

    // Only for the SPEED line in the log: how often we ran, and when to write the next line.
    static int updates, lastFrame;
    static long nextStat;

    // TESTING ONLY, a setting in NeuroPapers.cfg. Off = normal speed.
    // Brings the old speed bug back on purpose: every frame counts as 1/20 s, so the whole game
    // runs 3x too fast at 60 FPS, and the mouse with it.
    static bool FastTest => Settings.FastTest;

    // Waiting times are written in game time. This turns them into real time.
    internal static long Ms(long gameTime) => FastTest ? gameTime / 3 : gameTime;

    // The auto-player counts time in frames and expects 20 per second. We run it at 60
    // (with its timings scaled to match) so mouse movement is smooth.
    const int StepsPerSecond = 60;
    static double pendingSteps;  // part of a step that is left over for the next frame
    static int inputFrame;  // the frame number we tell the fake mouse

    // Diagnostic: what the booth and the border outside are doing
    static string States(Game game)
    {
        try
        {
            // Two values at once: booth and border.
            if (!Menu.InDay(game) || env == null || !env.hasBooth()) return "";
            var (booth, border) = (env.get_booth(), env.get_border());
            return $"booth={booth.stater.curState?.name} border={border.stater.curState?.name} attack={border.autoIsAttackUnderway()} " +
                $"waiting={env.isBoothWaitingOnSomething()} asking={asking} calling={calling} pending={pending}";
        }
        catch (Exception e) { return e.Message; }
    }

    // What was said to and by this traveller, as shown in the speech bubbles
    static readonly List<string> said = new();
    // Called by SpeechPatch for every speech bubble. left = the bubble of the inspector (us).
    internal static void Said(string text, bool left)
    {
        // <br> and \n are line breaks. Put everything on one line.
        text = text.Replace("<br>", " ").Replace("\n", " ").Trim();
        if (text == "") return;
        said.Add((left ? "You: " : "Them: ") + text);
        Plugin.Logger.LogInfo($"SAID {(left ? "left" : "right")}: {text}");
    }

    // Who plays. wanted = Neuro should play (the setting, or the switch key), playing = she does now.
    // Without a Neuro server nobody would decide anything, so then the player keeps control.
    static bool wanted = Settings.StartPlaying, playing;
    static bool newDay;  // a day has started that we haven't prepared for yet

    // Looks at the switch key, and gives control to Neuro or to the player when that has to change.
    static void Switch(Game game)
    {
        if (UnityEngine.Input.GetKeyDown(Settings.SwitchKey))
        {
            wanted = !wanted;
            if (wanted && !Neuro.Connected)
                Plugin.Logger.LogWarning("CONTROL no Neuro server. Start it, then restart the game");
        }
        var play = wanted && Neuro.Connected;
        if (play == playing) return;
        playing = play;
        Plugin.Logger.LogInfo($"CONTROL {(play ? "Neuro" : "the player")} plays now ({Settings.SwitchKey} to switch)");

        // Forget what we were doing, and take back the question if there is one.
        if (!play) Neuro.Cancel();
        End();
        Decisions.Clear();
        input = menuInput = null;
        Night.Reset();  // in the evening: ask again
        if (!play)
        {
            if (FastTest) app.Clock.fixedFrameDelta = 0;  // 0 = normal speed
        }
        else if (!Menu.InDay(game)) Menu.Launch();
        // In the middle of a day. CallNext() calls the next traveller, or asks about the one who is here.
        else if (!newDay)
        {
            env = null;
            StartCalling();
        }
    }

    // THE MAIN LOOP: runs every frame, just before the game's own update.
    // "ref current" is the mouse input the game is about to use. When we change it, the game sees our
    // fake mouse. When we don't, the real mouse keeps working.
    internal static void Tick(Game game, ref app.ent.Input current)
    {
        UseBootstrap(game.bootstrap);
        // If anything goes wrong here, the player keeps control.
        try
        {
            newDay = Menu.DayStarted(game) || newDay && Menu.InDay(game);  // also while the player plays
            Switch(game);
        }
        catch (Exception e) { Plugin.Logger.LogError($"Switch: {e}"); }
        if (!playing) return;  // the real mouse does everything
        // The test shortcuts turn on debug output, which the auto-player can only write with a route
        if (skipped || skippedTo) Trace.enabled = false;
        updates++;
        // Attacks are over in seconds, so those always run at normal speed
        // Tell the game how much time has passed in this frame (0 or real time = normal speed).
        if (FastTest) app.Clock.fixedFrameDelta = alarm ? Time.unscaledDeltaTime : 1.0 / 20;
        // Once per second, write a line in the log about what is going on.
        if (Environment.TickCount64 >= nextStat)
        {
            nextStat = Environment.TickCount64 + 1000;
            var status = hand == null ? "-" : hand.status().join(" | ");
            Plugin.Logger.LogInfo($"SPEED updates={updates} frames={Time.frameCount - lastFrame} " +
                $"fixedDelta={app.Clock.fixedFrameDelta} auto={hand != null} status={status} {States(game)}");
            updates = 0;
            lastFrame = Time.frameCount;
        }
        // If anything goes wrong below, "catch" writes it in the log, so the game doesn't crash.
        try
        {
            // 1. Is this the first frame of a new day?
            if (newDay)
            {
                newDay = false;
                NewDay();
            }
            // 2. Not in the booth: we are in a menu, the newspaper or the evening.
            if (!Menu.InDay(game))
            {
                // The day has just ended while we were still busy: drop everything.
                if (hand != null || inspector != null || reader != null || shooter != null || asking || calling || pending)
                {
                    Plugin.Logger.LogInfo("DAY ended");
                    Story.Finish(said, remarkable || special && said.Count(s => s.StartsWith("Them: ")) >= 5);
                    said.Clear();
                    if (pending) Neuro.Cancel();
                    End();
                    input = null; // may be in the middle of a click
                }
                Navigate(game, ref current);  // click through the menus
                return;
            }

            // 3. An attack goes before everything else.
            if (UnderAttack(ref current)) return;

            // 4. No mouse actions are being carried out: find out what to do next.
            if (hand == null)
            {
                // Neuro has answered: start doing it.
                if (Bootstrap != null && Decisions.TryDequeue(out var command))
                {
                    calling = pending = false;
                    // Get a fresh fake mouse. This only fails if the size of the screen can't be found.
                    if (!StartInput(current)) return;
                    // "keep": hold on to the items for now, and don't offer them again for 15 seconds.
                    if (command.Name == "keep")
                    {
                        kept.UnionWith(HandOver().Select(i => i.idWithIndex));
                        keepUntil = Environment.TickCount64 + Ms(15_000);
                        Story.Did($"kept {string.Join(" and ", kept)}");
                        AskAgain();
                    }
                    // "inspect": Inspector.cs does the clicking, over the next frames.
                    else if (command.Name == "inspect")
                    {
                        compared.Add($"{command.First} vs {command.Second}");
                        inspector = new Inspector(env!, input!, command.First!, command.Second!);
                    }
                    else Begin(command);  // stamp, search, detain...
                }
                // No new answer: carry on with whatever we were doing. Only one of these runs per frame.
                else if (inspector != null) Inspect(ref current);  // comparing two facts
                else if (reader != null) Read(ref current);  // turning pages
                else if (returning) ReturnPapers();  // giving the papers back
                else if (asking) TryAsk(current);  // time to ask Neuro
                else if (briefing) Brief(current);  // looking for the bulletin
                else if (calling) CallNext(ref current);  // clicking the megaphone
                else if (pending) WatchBooth();  // Neuro is thinking
                if (hand == null) return;  // still nothing to click
            }

            // 5. Mouse actions are being carried out. When the mouse is idle, start the next one.
            if (!input!.get_running() && !hand.isDone()) hand.runNextStep();
            StepInput(ref current);  // move the fake mouse a little further

            // 6. Finished, or stuck for too long? Then look at the booth again.
            var timedOut = Environment.TickCount64 > handDeadline;
            if (timedOut) Plugin.Logger.LogWarning("AUTO steps took too long, asking again");
            if (timedOut || hand.isDone() && !input.get_running())
            {
                hand = null;
                if (timedOut) returning = false;
                if (!returning) AskAgain();
                quietSince = Environment.TickCount64;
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
        // Only look for a new click when the last one is finished.
        if (menuInput == null || !menuInput.get_running())
        {
            menuInput = null;
            // Menu.cs decides what to click. Null = nothing right now.
            var next = Menu.Next(game, current.limitRect);
            if (next == null || !StartInput(current, false)) return;
            menuInput = input;
            menuInput!.run(next);
        }
        StepInput(ref current);
    }

    // Start of a working day: clean up what is left of the day before and open the booth.
    static void NewDay()
    {
        Plugin.Logger.LogInfo("DAY started, opening the booth");
        if (pending) Neuro.Cancel();
        End();
        Decisions.Clear();
        input = menuInput = null; // left over from another screen
        env = null;
        said.Clear();
        env = new AutoEnv(Bootstrap!, null!);
        // For testing: NEURO_SKIP_DAY=12 jumps to that day right after loading
        if (!skipped && int.TryParse(Environment.GetEnvironmentVariable("NEURO_SKIP_DAY"), out var skipTo))
        {
            Plugin.Logger.LogInfo($"DAY skipping to {skipTo}");
            env.skipToDay(skipTo);
            skipped = true;
            return;
        }
        // For testing: NEURO_SKIP_END=1 jumps to that ending
        if (!skipped && Environment.GetEnvironmentVariable("NEURO_SKIP_END") is { Length: > 0 } end)
        {
            var ends = env.getEndIds();
            Plugin.Logger.LogInfo($"DAY skipping to ending {end}, possible: {ends.join(" ")}");
            skipped = true;
            env.skipToEnd(end);
            return;
        }
        // For testing: NEURO_SKIP_TRAVELER=RESISTER jumps to that visitor
        if (Environment.GetEnvironmentVariable("NEURO_SKIP_TRAVELER") is { Length: > 0 } visitor && !skippedTo)
        {
            Plugin.Logger.LogInfo($"DAY skipping to {visitor}");
            env.skipToTraveler(visitor);
            skippedTo = true;
        }
        Story.NewDay(env.getDayId());  // Story.cs forgets what it knew of this day and later ones
        Plugin.Logger.LogInfo($"DAY is number {env.getDayId()}, attack planned: {(skipped ? env.getDay()?.attack?.ToString() : "?")}");
        StartCalling();
        briefing = true;
        briefUntil = Environment.TickCount64 + Ms(10_000);
    }

    // The bulletin tells what is new today. Neuro gets it as text with every question, but a player would
    // read it before opening the booth, and viewers want to see it too. Time only starts with the first traveller.
    static void Brief(app.ent.Input current)
    {
        var ready = env!.hasBooth() && env.get_booth().autoFindPaper("Bulletin") != null && !env.isBoothWaitingOnSomething();
        if (!ready && Environment.TickCount64 < briefUntil) return;  // still being delivered
        if (ready && !StartInput(current)) return;
        briefing = false;
        if (ready) reader = new PaperReader(env, input!, "Bulletin", 4000);  // Read() goes on from here
        else Plugin.Logger.LogWarning("DAY no bulletin found");
    }

    // Whether the test shortcuts above were used. Once is enough, or we would skip every day.
    static bool skipped, skippedTo;

    // From now on CallNext() will call the next traveller.
    static void StartCalling()
    {
        calling = true;
        clicked = false;
    }

    // From now on TryAsk() will wait until things are quiet, and then ask Neuro again.
    static void AskAgain()
    {
        asking = true;
        workingSince = quietSince = Environment.TickCount64;
    }

    // While Neuro decides: the traveller may leave, or new papers or buttons may appear
    static void WatchBooth()
    {
        // Look twice per second.
        if (Environment.TickCount64 < nextWatch) return; // searching the screen is slow
        nextWatch = Environment.TickCount64 + 500;
        if (!env!.hasBooth()) return;
        var booth = env.get_booth();
        // Nobody is being handled any more.
        if (!booth.autoIsWorking())
        {
            if (!booth.get_readyForNextTraveler()) return;  // still walking out
            Plugin.Logger.LogInfo("ASK withdrawn, the traveller left");
            pending = false;
            Neuro.Cancel();
            StartCalling();
        }
        // What she can do has changed since we asked, so the question is out of date.
        else if (!env.isBoothWaitingOnSomething() && Options(booth) != askedAbout)
        {
            Plugin.Logger.LogInfo("ASK withdrawn, something new in the booth");
            pending = false;
            Neuro.Cancel();
            AskAgain();
        }
    }

    // Everything here is visible to the player: papers, the paper to stamp, lit buttons
    // All of it in one line of text. If this text changes, something new has appeared.
    static string Options(play.day.booth.Booth booth) =>
        $"{booth.papers.length} {env!.getNextStampableDeskItem()?.idWithIndex} {string.Join(" ", Buttons().Select(b => b.Name))} " +
        string.Join(" ", HandOver().Select(i => i.idWithIndex));

    // All papers and items in the booth. The game keeps them in a "linked list": every node holds one
    // item and points to the next node, so we walk from node to node until there are no more.
    static List<play.day.booth.Paper> Papers()
    {
        var papers = new List<play.day.booth.Paper>();
        if (env == null || !env.hasBooth()) return papers;
        for (var node = env.get_booth().papers.h; node != null; node = node.next)
            if (node.item?.TryCast<play.day.booth.Paper>() is { } paper) papers.Add(paper);  // TryCast: null if it isn't a Paper
        return papers;
    }

    // The items this person would take, except their own papers as long as those need a stamp
    static List<play.day.booth.Paper> HandOver()
    {
        // Still something to stamp? Then the traveller's own papers must wait.
        var unstamped = env!.getNextStampableDeskItem() != null;
        return Papers().Where(p => CanGive(p) && !(unstamped && IsTheirs(p)) && p.def.id != "FingerprintsBlank").ToList();
    }

    // The game shows this with an icon when you hold an item in front of the traveller
    static bool CanGive(play.day.booth.Paper paper) => paper.deskItem.get_giveable().ToString() != "NO";

    // Papers that leave with the traveller. Anything else is the player's to keep or give away.
    static bool IsTheirs(play.day.booth.Paper paper) => paper.def.stay.ToString() == "NONE";

    // After the stamp: gives the traveller's papers back. They may still refuse to leave, or want
    // something else, so afterwards we look at the booth again.
    static void ReturnPapers()
    {
        var now = Environment.TickCount64;
        // They have left (or were taken away): done.
        if (!env!.hasBooth() || !env.get_booth().autoIsWorking()) { returning = false; AskAgain(); return; }
        // Give one paper. When that is finished, Tick() comes back here for the next one.
        if (Papers().FirstOrDefault(p => IsTheirs(p) && CanGive(p)) is { } next)
        {
            Give(next.idWithIndex);
            return;
        }
        // Nothing left to give. Wait a second before looking again, in case something new appears.
        if (now - quietSince < Ms(1000)) return;
        returning = false;
        AskAgain();
    }

    // Lets the mouse hand one item to the traveller.
    static void Give(string id)
    {
        var player = NewHand();
        player.steps.push(AutoStepTraveler.Give(id));
        hand = player;
    }

    // A note, photo or other item with more than one side that she hasn't looked at yet
    static string? Unread() => Papers().FirstOrDefault(p =>
        !IsRead(p) && p.def.id != "Poison" /* opening it spills the powder */ && !p.deskItem.get_isHidden() &&
        !p.deskItem.get_isInFiler() && !p.deskItem.get_wasGiven() && PaperReader.HasMore(env!, p))?.idWithIndex;

    // She knows the rulebook, the bulletin and the transcript without paging through them each time
    internal static bool IsRead(play.day.booth.Paper paper) =>
        paper.def.id is "Rules" or "Bulletin" or "Transcript" or "Citation" || read.Contains(Kind(paper.idWithIndex));

    // Several copies of the same thing, such as BizCard_2, only need one look
    static string Kind(string id) => id.Split("_")[0];

    // Looks at all sides of an item. Runs every frame until the reader (PaperReader.cs) is finished.
    static void Read(ref app.ent.Input current)
    {
        if (!input!.get_running() && reader!.Step())
        {
            if (reader.Id == "Bulletin")  // see Brief: now the first traveller can come
            {
                Plugin.Logger.LogInfo("DAY bulletin shown");
                reader = null;
                return;
            }
            read.Add(Kind(reader.Id));
            if (!reader.Id.StartsWith("Photo") && !before.Contains(reader.Id)) remarkable = true; // showed her something special
            reader = null;
            AskAgain();
            return;
        }
        StepInput(ref current);
    }

    // During an attack, Neuro decides whether to shoot. Everything else has to wait.
    // Returns true while an attack is going on, which tells Tick() to skip everything else.
    static bool UnderAttack(ref app.ent.Input current)
    {
        var now = Environment.TickCount64;
        // We are shooting: let Shooter.cs do its next step.
        if (shooter != null)
        {
            if (!input!.get_running() && shooter.Step())
            {
                Plugin.Logger.LogInfo("SHOOT finished");
                shooter = null;
            }
            else StepInput(ref current);
            return true;
        }
        // Look for an attack about three times per second.
        if (now >= nextAlarm)
        {
            nextAlarm = now + 300;
            env ??= new AutoEnv(Bootstrap!, null!);
            // Ask at the first sign of it: there are only a few seconds
            var attack = env.hasBooth() && (env.get_border().autoIsAttackUnderway() || env.canSnipe());
            // A new attack: ask Neuro what to do.
            if (attack && !alarm)
            {
                if (input != null && input.get_running()) return false; // finish the click first
                var guns = Shooter.Guns(env);
                if (guns.Length == 0) return false;  // no key for any gun, so nothing to decide
                if (pending) Neuro.Cancel();  // take back the question about the traveller
                End();
                Decisions.Clear();
                alarm = pending = true;
                var targets = Shooter.Targets(env);
                var state = "# ALARM: the border is under attack!\n" +
                    $"You can see: {string.Join(" and ", targets)}.\nYou have the key for: {string.Join(" and ", guns)}.\n" +
                    "- The killing rifle kills. The tranquilizer gun only knocks people out.\n" +
                    "- The guards are in danger, but be careful whom you shoot.\n" + Story.Text();
                Plugin.Logger.LogInfo($"ASK attack\n{state}");
                Neuro.Ask(state, "Decide quickly: do you shoot, with which gun and at whom?", new() { "shoot", "hold_fire" }, new(),
                    toChoose: new() { ["shoot"] = new() { ["gun"] = guns, ["target"] = targets } });
            }
            // The attack has ended: back to normal work.
            else if (!attack && alarm)
            {
                Plugin.Logger.LogInfo("ATTACK is over");
                if (pending) Neuro.Cancel();
                End();
                alarm = false;
                sawWorking = true; // nobody may be in the booth now
                AskAgain();
            }
        }
        if (!alarm) return false;
        // Neuro has answered.
        if (Decisions.TryDequeue(out var command))
        {
            pending = false;
            Story.Did(command.Name == "shoot" ? $"shot at the {command.Second} with the {command.First}" : "held fire in the attack");
            if (command.Name == "shoot" && StartInput(current)) shooter = new Shooter(env!, input!, command.First!, command.Second!);
        }
        return true;
    }

    // The special buttons that are lit right now, with the name Neuro knows them by.
    static IEnumerable<(string Name, play.day.EngineAction Action)> Buttons() => new[]
    {
        ("fingerprint", play.day.EngineAction.FINGERPRINT),
        ("search", play.day.EngineAction.SEARCH),
        ("detain", play.day.EngineAction.DETAIN)
    }.Where(b => env!.isEngineActionEnabled(b.Item2));  // keep only the enabled ones

    // Compares two facts in inspect mode. Runs every frame until the inspector is finished.
    static void Inspect(ref app.ent.Input current)
    {
        if (!input!.get_running() && inspector!.Step())
        {
            Plugin.Logger.LogInfo($"INSPECT {inspector.Result}");
            findings.Add(inspector);
            if (inspector.Failed) unusable.UnionWith(new[] { inspector.First, inspector.Second });  // don't try these again
            inspector = null;
            AskAgain(); // the answers may have changed things, so look again
            return;
        }
        StepInput(ref current);
    }

    // Asks Neuro once the traveller has stopped talking and the papers are on the counter
    static void TryAsk(app.ent.Input current)
    {
        if (Bootstrap == null) return;
        env ??= new AutoEnv(Bootstrap, null!);
        if (!env.hasBooth()) return;  // the booth isn't there yet
        var booth = env.get_booth();
        var now = Environment.TickCount64;  // milliseconds since the computer was started

        // Nobody is being handled right now.
        if (!booth.autoIsWorking())
        {
            if (sawWorking && booth.get_readyForNextTraveler()) // left without a stamp
            {
                remarkable |= !stamped && leavingUntil == 0; // came only to talk
                asking = false;
                StartCalling();
            }
            return;
        }
        // First time we see this traveller at the counter.
        if (!sawWorking)
        {
            sawWorking = true;
            workingSince = quietSince = now;
            special = env.getTraveler()?.get_isSpecial() == true;
        }

        if (now < leavingUntil) return;  // detained: wait for the guards

        // Scripted lines can stay queued for a long time, so only wait for those up to 8 s
        // Something is still moving or being said, so start counting again.
        if (env.isBoothWaitingOnSomething() || (booth.engine.get_opQueHasItems() && now - workingSince < Ms(8000)))
            quietSince = now;
        if (now - quietSince < Ms(1000)) return;  // wait for one quiet second
        asking = false;  // from here on we are really going to ask
        // Is there a note or photo she hasn't seen completely? Look at that first, then come back here.
        if (Unread() is { } item)
        {
            if (StartInput(current)) reader = new PaperReader(env, input!, item);
            else asking = true;
            return;
        }
        // What is on the desk?
        var toStamp = env.getNextStampableDeskItem();
        if (toStamp != null) stamped = false;
        var passport = env.findDeskItemWithId("Passport");
        var hasPassport = passport != null && !passport.get_isInFiler();
        // Visitors who come to talk, and travellers with a story of their own
        // Ordinary travellers can forget their passport too, those aren't worth remembering.
        var maybeVisitor = !stamped && !hasPassport && toStamp == null;
        remarkable |= maybeVisitor && special;

        // Build the text for Neuro. "facts" is filled by Desk.cs with everything that can be inspected.
        var facts = new HashSet<string>();
        var state = Desk.Describe(env, facts);

        if (said.Count > 0) state += "## The conversation so far\n- " + string.Join("\n- ", said) + "\n";

        // (ClearedUp, Corrected, OnlySearch and Note are small functions that only exist inside this one.)
        // A missing paper that was handed over after all is no reason to deny any more
        bool ClearedUp(Inspector i) => Desk.IsHere(i.First, facts) || Desk.IsHere(i.Second, facts);
        // They said something wrong, but corrected it when they were questioned
        bool Corrected(Inspector i) => Desk.IsCorrected(env!, i.First, i.Second, facts);
        // "All Kolechians must be searched" shows up as a discrepancy, but it only asks for a search
        bool OnlySearch(Inspector i) => Desk.IsSearchRule(i.First) || Desk.IsSearchRule(i.Second);
        var searched = facts.Any(f => f.StartsWith("Photo/"));  // there are photos of a search
        // Is there still a good reason to deny?
        var foundDiscrepancy = findings.Any(i => i.Discrepancy && !ClearedUp(i) && !Corrected(i) && !OnlySearch(i));
        // What to write behind an inspection. Read it as: if... else if... else if...
        string Note(Inspector i) => !i.Discrepancy ? ""
            : ClearedUp(i) ? " CLEARED UP: they handed over the missing paper."
            : Corrected(i) ? " CLEARED UP: they corrected what they said, and it matches now."
            : !OnlySearch(i) ? ""
            : searched ? " CLEARED UP: they have been searched."
            : " This is no reason to deny, they only have to be searched.";
        if (findings.Count > 0)
            state += "## Your inspections of this traveller so far\n" + string.Concat(findings.Select(i =>
                $"- {i.Result}{Note(i)}\n"));
        if (facts.Any(f => f.StartsWith("IdentityRecord/")))
            state += "## About the identity record\n" +
                "- If it lists a differing name as the traveller's name or alias, the name discrepancy is CLEARED UP: don't deny for it.\n" +
                "- If the photo looked wrong, matching fingerprints and name CLEAR IT UP.\n" +
                "- If the fingerprints don't match the record, or the name isn't on it, deny.\n";
        if (searched)
            state += "## About the search photos\n" +
                "- If they show a weapon or contraband, inspect it against the rule. If they show nothing, go on checking the papers.\n";

        // Now make the list of what she may do. Only things that are possible at this moment.
        // Without a passport the game gives a visa slip to stamp, for denials only
        var canStamp = toStamp != null;
        var canInspect = env.canInspect();
        var actions = new List<string>();
        if (canStamp && hasPassport) actions.Add("approve");
        if (canStamp && (foundDiscrepancy || !canInspect)) actions.Add("deny"); // no inspect mode on day 1
        if (hasPassport && booth.filer != null && passport!.get_canConfiscate()) actions.Add("confiscate_passport");
        if (canStamp && hasPassport && !poisonUsed && env.findDeskItemWithId("Poison") != null && env.getNextPoisonDrag() != null)
            actions.Add("poison_passport");
        actions.AddRange(Buttons().Select(b => b.Name));
        // Items she can hand over, unless she has just decided to keep them.
        var items = now < keepUntil ? new() : HandOver().Select(i => i.idWithIndex).ToList();
        if (items.Count > 0)
        {
            actions.Add("give");
            state += $"## Items this person would take from you\n- {string.Join("\n- ", items)}\n" +
                (kept.Count > 0 ? "You kept them for now, and they are still here waiting.\n" : "");
        }
        // Facts she can compare. The name is what Neuro sees, the Command is what we do.
        var comparisons = new Dictionary<string, Command>();
        if (canInspect && !stamped)
        {
            comparisons = Desk.Comparisons(env, facts);
            foreach (var done in compared) comparisons.Remove(done);  // already done

            // With nothing to stamp, the only way on is to point out that the passport is
            // missing: the empty counter against the passport rule
            if (!canStamp && !hasPassport && kept.Count > 0) comparisons = new();
            // No passport and nothing to stamp:
            else if (!canStamp && !hasPassport)
            {
                var missing = comparisons.Where(c =>
                    (c.Value.First is "Booth/Counter" or "Rules/RuleNeedPassport") &&
                    (c.Value.Second is "Booth/Counter" or "Rules/RuleNeedPassport")).ToList();
                // If the passport isn't what is missing, this is a visitor who only wants to talk
                comparisons = missing.ToDictionary(c => c.Key, c => c.Value);
            }
            // A normal traveller: leave out the pointless checks, and tell her what she notices by herself.
            else
            {
                comparisons = Desk.Useful(comparisons, facts, unusable);
                state += Glance(booth, comparisons);
            }
        }
        if (comparisons.Count > 0) actions.Add("inspect");
        if (items.Count > 0 && !canStamp) actions.Add("keep");
        if (stamped && actions.Count > 0) state += "## You have stamped their papers, but they are still here\n";
        if (actions.Count == 0) // nothing to do yet, look again in a while
        {
            asking = true;
            quietSince = now + 4000;
            return;
        }

        // Also in the text, not only in the action's list, so she thinks about them before approving
        if (hasPassport && comparisons.Count > 0)
            state += "## Not checked yet: read and compare these yourself\n- " + string.Join("\n- ", comparisons.Keys) + "\n";

        // Put the parts together: how to check + what she remembers + what is on the desk.
        state = HowTo + Story.Text() + state;
        // The question itself. Every (a ? b : c) means: b if a is true, or else c.
        var query = "You are the border inspector. Check the traveller's papers against each other, today's date and the " +
            "rules in effect today, then pick your next action. " +
            (hasPassport ? "Read the expiration dates first. " : "") +
            (hasPassport && canStamp ? "Approve if everything seems in order. " : "") +
            (foundDiscrepancy && canStamp ? "You found a discrepancy: the ministry expects you to deny the traveller " +
                "unless it was cleared up, and fines you for mistakes. " : "") +
            (Story.Text() != "" || remarkable || maybeVisitor ? "People may ask favours of you or offer you something. " +
                "Think about what you remember and what they say; whether you go along with it is your own choice. " : "") +
            (canStamp && !hasPassport ? "There is no passport to stamp, only a visa slip: deny the traveller with it. "
                : comparisons.Count > 0 && !hasPassport ? "There is no passport to stamp, so inspect what is missing. " : "") +
            (canStamp && !actions.Contains("deny") ? Neuro.DenyRule : "");
        Plugin.Logger.LogInfo($"ASK {string.Join(", ", actions)} (to stamp: {toStamp?.idWithIndex ?? "nothing"}, {comparisons.Count} inspections)\n{state}");
        askedAbout = Options(booth);  // WatchBooth compares with this
        pending = true;
        // Send it. The answer comes in through Decisions, some time later.
        Neuro.Ask(state, query, actions, comparisons,
            toChoose: new() { ["give"] = new() { ["item"] = items.ToArray() } });
    }

    // Like an experienced inspector, she notices some things without inspect mode. Which ones is
    // random, except that she always reads the expiration dates. What is fine is taken off the
    // list; what is wrong still has to be inspected.
    // Returns the text about what she notices, and takes the things that are fine off the list.
    static string Glance(play.day.booth.Booth booth, Dictionary<string, Command> comparisons)
    {
        var text = "";
        foreach (var (name, pair) in comparisons.ToList())
        {
            // The game knows whether two facts agree. We only use it for the checks she "notices".
            var relation = booth.get_boothEnv().getFactRelationship(pair.First, pair.Second);
            var wrong = relation?.TryCast<data.FactRelationship_DISAGREE>() != null;
            // Roll the dice only once per check, so the answer stays the same when we ask again.
            if (!glanced.TryGetValue(name, out var noticed))
                glanced[name] = noticed = name.Contains("Expiration") ||
                    random.NextDouble() < (wrong ? Settings.GlanceWrongChance : Settings.GlanceChance);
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

    // Moves the fake mouse one step and gives the result to the game. Call it every frame while busy.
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
        current = input.stepAndGetInput();  // from now on the game sees our mouse
    }

    // Clicks the megaphone once the booth is empty. The real mouse keeps working while we wait.
    // "ready" becomes false again once the megaphone was clicked, so that is how we know it worked.
    static void CallNext(ref app.ent.Input current)
    {
        if (input == null && !StartInput(current)) return; // left before anything was clicked
        if (!input!.get_running())
        {
            if (!env!.hasBooth()) { calling = false; return; }  // the booth is gone
            var booth = env.get_booth();

            // The player may have left inspect mode open: close it, or nothing else can be clicked
            if (env.isInspectUiOpen())
            {
                if (env.isBoothWaitingOnSomething()) return;  // still opening or closing
                input.run(test.auto.Action.Click(0, env.getInspectButtonCenter()));
                StepInput(ref current);
                return;
            }

            // The game ignores the megaphone unless both of these are true
            var ready = booth.get_readyForNextTraveler() && env.get_border().tutorIsReadyToCallNextTraveler();
            if (!ready)
            {
                if (clicked) Plugin.Logger.LogInfo("CALL next traveller called");
                else if (booth.get_timeIsUp()) Plugin.Logger.LogInfo("CALL day is over, not calling");
                else if (booth.autoIsWorking()) AskAgain(); // someone is here, e.g. a visitor before opening time
                else return; // the last traveller is still leaving
                calling = false;
                return;
            }

            // Scroll the megaphone into view first if it is off screen
            var drag = env.getNextOuterBoothExposeDrag();
            // Drag the outside view, or click the megaphone. null! = "nothing, and that is fine here".
            if (drag != null) input.run(drag.toInputAction(0, null!));
            else if (env.hasButton("outer-booth"))
            {
                input.run(test.auto.Action.Click(0, env.getButtonCenter("outer-booth")));  // 0 = no delay
                clicked = true;
            }
            else return;  // the megaphone can't be seen yet
        }
        StepInput(ref current);
    }

    // Makes a new fake mouse. Returns false if that isn't possible yet.
    // real = the real mouse input, which knows the size of the screen (limitRect).
    static bool StartInput(app.ent.Input real, bool inBooth = true)
    {
        // Look through all properties of the input for the one with the screen's rectangle. Doing it by
        // type ("reflection") still works if the name is a little different.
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

        // The auto-player counts in frames of 1/20 s. At 60 steps per second everything needs 3x as many
        // frames, and the mouse has to move 3x less per frame.
        var scale = FastTest ? 1 : StepsPerSecond / 20;
        input.kDragPixelsPerFrame /= scale;  // how fast it drags
        input.kSwipeFrameCount *= scale;  // how long a swipe takes
        input.kSwipeCooldownFrameCount *= scale;  // pause after a swipe
        input.kDefaultButtonDownFrameCount *= scale;  // how long the button stays down
        input.kButtonUpFrameCount *= scale;  // ...and up again
        input.kDefaultCooldownFrameCount *= scale;  // pause after each action
        pendingSteps = 0;
        inputFrame = 1;
        if (inBooth) env = new AutoEnv(Bootstrap!, null!);  // a fresh look at the booth
        return true;
    }

    // Makes a new, empty list of mouse actions. Add steps to it, then put it in "hand" to start.
    static AutoTraveler NewHand()
    {
        var player = new AutoTraveler(env, input, new haxe.ds.StringMap(), null!);

        // Replace the built-in routine (which inspects every paper) with our own steps.
        // Push to steps, not queue(): queue() is only for use inside runStep, and
        // runNextStep() discards anything queued before it.
        player.clearSteps();
        player.steps.push(AutoStepTraveler.WaitForBoothWorking);  // first step: someone must be at the counter
        handDeadline = Environment.TickCount64 + 60_000;  // stuck if it takes more than a minute
        return player;
    }

    // Turns Neuro's decision into mouse actions.
    static void Begin(Command command)
    {
        var action = command.Name;
        var player = NewHand();
        returning = stamped = action is "approve" or "deny";  // after a stamp the papers go back
        Story.Did(action == "give" ? $"gave {command.First}" : action);  // remember it
        switch (action)
        {
            case "approve":
            case "deny":
                // Stamps whatever needs it: the passport, or the visa slip if there is none.
                // Use the game's own DENIED object, or it skips the reason stamp on later days.
                player.steps.push(AutoStepTraveler.StampAllPossible(
                    action == "approve" ? data.StampApprovalKind.APPROVED : data.StampApprovalKind.DENIED));
                break; // then ReturnPapers
            case "give":
                player.steps.push(AutoStepTraveler.Give(command.First));
                break;
            case "poison_passport":
                poisonUsed = true;
                player.steps.push(AutoStepTraveler.ApplyPoison);
                break;
            // Press the button, wait for the blank card, give it to the traveller, wait for the prints.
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
                leavingUntil = Environment.TickCount64 + Ms(30_000);
                break;
            case "confiscate_passport":
                player.steps.push(AutoStepTraveler.ConfiscatePassport);
                break;
        }

        hand = player;  // Tick() carries it out from the next frame on
    }

    // Stops everything we were doing.
    static void End()
    {
        hand = null;
        inspector = null;
        reader = null;
        shooter = null;
        asking = calling = pending = returning = alarm = briefing = false;
    }
}

// === PATCHES ===
// A patch hooks our code into one of the game's functions. Prefix = runs before it, Postfix = after.
// __instance is the object the function belongs to, __0 its first parameter, __1 the second,
// and __result what it returns. Plugin.cs switches all patches on when the game starts.
//
// Runs Tick() just before every update of the game. This is what keeps the whole mod going.
[HarmonyPatch]
static class GameUpdatePatch
{
    static MethodBase TargetMethod() => AccessTools.Method(AccessTools.TypeByName("Game"), "update");  // which function to hook into
    static void Prefix(Game __instance, ref app.ent.Input __0) => Auto.Tick(__instance, ref __0);
}

// Whenever a speech bubble appears, remember its text.
[HarmonyPatch(typeof(play.day.booth.SpeechChat), "addText")]
static class SpeechPatch
{
    static void Postfix(string __0, bool __1) => Auto.Said(__0, __1);
}

// The game doesn't tell us where its Bootstrap object is. So we hook into all of its functions:
// whenever one of them runs, we learn which object is in use.
[HarmonyPatch]
static class BootstrapPatch
{
    static IEnumerable<MethodBase> TargetMethods() =>
        AccessTools.GetDeclaredMethods(typeof(play.Bootstrap))
            .Where(m => !m.IsStatic && !m.IsSpecialName && !m.Name.StartsWith("__hx"));  // skip the technical ones

    static void Postfix(object __instance) => Auto.UseBootstrap(__instance as play.Bootstrap);
}

// The auto-player normally follows a "route" (a list of planned decisions) and looks up the next one.
// We have no route, because Neuro decides. So always answer "nothing".
[HarmonyPatch(typeof(AutoEnv), "getRouteTabNode")]
static class NoRoutePatch
{
    static bool Prefix(ref object __result)
    {
        __result = null!;
        return false;  // false = don't run the game's own version
    }
}

// Diagnostic: logs each step once, not on every retry
[HarmonyPatch(typeof(AutoTraveler), "runStep", new[] { typeof(AutoStepTraveler) })]
static class StepLogPatch
{
    static string? last;  // the last step we logged

    static void Prefix(AutoStepTraveler __0)
    {
        var step = __0.ToString();
        if (step == last) return;
        last = step;
        Plugin.Logger.LogInfo($"STEP {step}");
    }
}
