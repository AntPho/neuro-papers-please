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
    static bool briefing;         // new day: show the bulletin and the rulebook before calling anyone
    static long briefUntil;       // stop waiting for the bulletin at this time
    static bool calling, clicked; // waiting to call the next traveller; megaphone clicked
    static bool askedToCall, mayCall;  // she has been asked to call them; she did, or she never answered
    static bool dayOpened;        // the first call of the day has been made

    // Set while two facts are being compared in inspect mode.
    static Inspector? inspector;
    static readonly List<Inspector> findings = new(); // finished inspections of this traveller
    // Comparisons already done for this traveller, so she isn't offered them again.
    static readonly HashSet<string> compared = new();
    static readonly HashSet<string> unusable = new();          // facts that couldn't be clicked
    static bool asking, sawWorking;                // waiting for the papers, then ask Neuro
    static long workingSince, quietSince;
    static bool pending;                           // Neuro is deciding
    static string askedAbout = "";                 // what she could do when asked
    static long leavingUntil;                      // detained: give the guards time to come
    internal static bool Detaining => leavingUntil != 0;
    static bool returning;                         // she chose return_documents: handing the papers back one by one
    static bool stamped;                           // approved or denied, unless there is more to stamp
    static bool handedBack;                        // stamped, and the papers have been given back
    static bool justReasoned;                      // ...and that has only just been done
    static bool reasoned;                          // the reason stamp is on it too
    static string verdict = "", stampedId = "";    // APPROVED or DENIED, and on which paper
    static long handDeadline, nextWatch, nextAlarm;
    static Mover? mover;                           // set while putting something in its place
    static PaperReader? reader;                    // set while looking at all sides of an item
    static int failedReads;                        // how often a paper couldn't be put on the desk
    static bool askAfterReading;                   // reading for a traveller, not for the start of the day
    static readonly HashSet<string> read = new();  // items she has looked at completely
    // Pages that have been open on the desk. She only knows the text of these.
    static readonly HashSet<string> shown = new();
    static readonly HashSet<string> unreachable = new();  // pages that couldn't be opened, so don't keep trying
    static Shooter? shooter;                       // set while shooting
    static Bomb? bomb;                             // set while working on the time bomb
    static bool ticking;                           // the time bomb hasn't been disarmed yet
    static string? blownUp;                        // set when a bomb has destroyed the booth: what happened. The day is lost then
    static bool alarm;                             // Neuro was asked what to do about an attack
    static HashSet<string> before = new();         // items that were already here when this traveller came
    static readonly Dictionary<string, int> origin = new();  // items an earlier traveller left here, and on which day
    static bool someoneToday;                      // the first traveller of the day has come
    static long cameBack;                          // when she returned something to this person
    static bool wantedOut;                         // the wanted list has been put back on the desk, don't keep trying
    static bool wantedMoved;                       // inspecting it has moved it to another place
    static bool poisonUsed;                        // tried on this traveller
    static bool remarkable;                        // this visitor is worth remembering
    static bool special;                           // one of the game's scripted travellers, some have a story to tell

    // How the inspect action works. Only what she can't find out from the game itself. She hears it once a day.
    const string Basics = "How to use inspect:\n" +
        "- To report a missing document, compare Booth/Counter with the rule that asks for it.\n" +
        "- If a paper has no seal, compare the paper itself with Rules/SealRequired.\n" +
        "- Today's date is Booth/Clock.\n" +
        "- What the traveller said is Speech/Purpose and Speech/Duration. Compare it with the papers.\n" +
        "- If a rule says that people must be searched, compare Booth/Face with that rule. Then you can use search.\n" +
        "- Pictures without a description can only be checked by inspecting them.";
    static bool basicsTold;

    // Advice, only with the setting Hints. Sent once a day, and with every question that she has to answer.
    const string HowTo = "## How to check a traveller\n" +
        "- If a rule needs a document that isn't here, inspect Booth/Counter against that rule.\n" +
        "- Compare the same fact on different papers, the papers with the rulebook's lists, and what was said with the papers.\n" +
        "- If a paper has no seal where it needs one, inspect that paper against Rules/SealRequired.\n" +
        "- Papers expire. An expiration date before today's date is a discrepancy: inspect it against Booth/Clock.\n" +
        "- If a rule says that people from a country must be searched, inspect Booth/Face against that rule, then search them.\n" +
        "- Numbers must match exactly, also the weight. Names may be written in another order.\n" +
        "- Pictures are described in words: how the person looks, and what the photos and seals look like. Compare that with the papers too, such as the sex and height.\n" +
        "- Pictures without a description can only be checked by inspecting them.\n" +
        "- You read the bulletin and the rulebook when you opened them. Only the rulebook page of this person's country is repeated here. Use check_rulebook to read everything again, but only if you need it.\n" +
        "- Nobody tells you when something is wrong. Read the papers and find the mistakes yourself.\n" +
        "- You can read text yourself, so don't inspect what is fine. If something looks wrong, inspect that before you approve.\n" +
        "- You don't have to inspect anything if all papers are in order.\n" +
        "- After a discrepancy the traveller is questioned. They may hand over a missing paper or explain it, and " +
        "new options may appear, such as searching, fingerprinting or detaining.\n";

    // Lets Story.cs remember the last visitor, if they were worth it. Special people only count when they
    // said at least 5 things.
    static void FinishVisitor() =>
        Story.Finish(Remembered(), remarkable || special && said.Count(s => !s.StartsWith("You: ")) >= 5);

    // The conversation for her memory. The visitor has the last known name in all of it, and it isn't repeated for every line.
    static List<string> Remembered()
    {
        var lines = new List<string>();
        var before = "";
        foreach (var line in said)
        {
            var name = line.StartsWith("You: ") ? "You" : People.Name;
            var text = line[(line.IndexOf(": ") + 2)..];
            lines.Add(name == before ? text : $"{name}: {text}");
            before = name;
        }
        return lines;
    }

    // Forgets everything about the last traveller. Called by NewTravelerPatch (in Plugin.cs) when the
    // game brings in a new one.
    internal static void NewTraveller(play.day.Traveler traveler)
    {
        FinishVisitor();
        People.New(traveler);
        returning = stamped = handedBack = justReasoned = reasoned = remarkable = special = poisonUsed = false;
        failedReads = 0;
        // What the last traveller left here. Not on the first one of the day: then it can come from home or the ministry.
        if (someoneToday)
            foreach (var left in Papers().Where(p => !IsTheirs(p) && !before.Contains(p.idWithIndex))) origin[left.idWithIndex] = env!.getDayId();
        someoneToday = true;
        cameBack = 0;
        wantedOut = wantedMoved = false;
        // The next traveller's note or photo is a new one, but what she keeps stays known
        before = Papers().Select(p => p.idWithIndex).ToHashSet();
        var mine = Papers().Where(p => !IsTheirs(p)).Select(p => Kind(p.idWithIndex)).ToHashSet();
        read.IntersectWith(mine);
        shown.RemoveWhere(page => !mine.Contains(page.Split("/")[0]));
        unreachable.RemoveWhere(page => !mine.Contains(page.Split("/")[0]));
        findings.Clear();
        compared.Clear();
        unusable.Clear();
        refused.Clear();
        said.Clear();
        again = "";
        bookReads = rereads = 0;
        Neuro.SetBook(true);
        told.Clear();
        introduced = recap = toldCounter = false;
        saidBefore = -1;
        arrived = $"{(People.IsKnown ? People.Name : "A new person")} walks up to your booth.";
        // From here on: first wait for the papers (asking), then ask Neuro.
        if (askedToCall) Neuro.Cancel();  // an official came by himself
        calling = sawWorking = pending = askedToCall = false;
        asking = true;
        leavingUntil = 0;
    }

    // On some days an official is there already, and the game creates him just before we see that a new day has started.
    // So this waits for the main loop: first she hears about the day, and then who is there.
    static string arrived = "";
    static void Arrive()
    {
        if (arrived != "") Happened(arrived);
        arrived = "";
    }

    // The game makes a new one now and then, and empties the old one
    internal static void UseBootstrap(play.Bootstrap? latest)
    {
        // Nothing useful yet, or still the same object: keep what we have. Pointer = its address in memory.
        if (latest?.layout == null || latest.Pointer == Bootstrap?.Pointer) return;
        Bootstrap = latest;
        env = null;  // made for the old one, so make a new one when needed
    }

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

    // For the log when something is stuck: what the booth and the border outside are doing
    static string States(Game game)
    {
        try
        {
            // Two values at once: booth and border.
            if (!Menu.InDay(game) || env == null || !env.hasBooth()) return "";
            var (booth, border) = (env.get_booth(), env.get_border());
            return $"booth={booth.stater.curState?.name} border={border.stater.curState?.name} attack={border.autoIsAttackUnderway()} " +
                $"waiting={env.isBoothWaitingOnSomething()}";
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
        Arrive();
        said.Add($"{(left ? "You" : People.Name)}: {text}");
        Happened(said[^1]);  // [^1] = the last one
        if (left) return;
        People.Said(text);
        if (bossComes)  // too late for the wall now
        {
            bossComes = false;
            if (offeredWall != "" && !pending) Neuro.Cancel();
        }
        Plugin.Logger.LogInfo($"SAID {(left ? "left" : "right")}: {text}");
    }

    // Something can be seen outside, see Outside.cs. The game can report the same thing for several people at once.
    internal static void Outside(string what)
    {
        if (what == lastOutside && Environment.TickCount64 < outsideUntil) return;
        (lastOutside, outsideUntil) = (what, Environment.TickCount64 + 5000);
        Plugin.Logger.LogInfo($"OUTSIDE {what}");
        Happened(what);
    }
    static string lastOutside = "";
    internal static bool Bomber;  // the alarm for somebody with a bomb, see Outside.cs. The day always ends after it
    static long outsideUntil, alarmUntil;  // alarmUntil: the attack is not over before this time

    // Tells Neuro right away what happens in the booth, so she can follow it live. The questions still
    // have the conversation in them too. Silent: she isn't asked to react to every line.
    internal static void Happened(string what)
    {
        if (!playing || !Neuro.Connected) return;
        told.Add("- " + what);  // see OnlyNew
        Neuro.Tell(what, silent: true);
    }

    // The lines Neuro knows already: about this traveller, and those that stay true all day.
    static readonly HashSet<string> told = new(), toldToday = new();
    static bool recap;  // she has just inspected something, so repeat the papers
    static bool introduced;  // she has had a first question about this traveller

    // What she hears after stamping
    const string ReasonThere = "- The REASON FOR DENIAL stamp is available now.", NoReason = "- There is no REASON FOR DENIAL stamp on it.",
        Done = "If you are done, give everything back with return_documents";

    // Things in the booth that are the same for everybody who comes
    static bool SameAllDay(string line) => new[] { "- [Booth/Clock]", "- [Booth/Counter]", "- [Booth/Height]" }.Any(line.StartsWith);

    // Takes everything out of a text that she knows already. Headings stay if there is something new below.
    // today = remember it for the whole day, not only for this traveller
    // whole = the headings of parts that she gets completely, also if she knows them
    static string OnlyNew(string text, bool today = false, Func<string, bool>? whole = null)
    {
        var result = "";
        foreach (var section in ("\n" + text).Split("\n## ").Where(s => s.Trim() != ""))
        {
            var lines = section.Trim('\n').Split('\n').Select(l => l.TrimEnd('\r')).ToList();
            // Add() is false for a line that is in the list already
            var news = lines.Skip(1).Where(l => l != "" && !toldToday.Contains(l) && (today || SameAllDay(l) ? toldToday : told).Add(l)).ToList();
            // Inspections belong together, so if one of them is new she gets all
            if (whole?.Invoke(lines[0]) == true || news.Count > 0 && lines[0].StartsWith("Your inspections")) news = lines.Skip(1).Where(l => l != "").ToList();
            if (news.Count > 0) result += $"## {lines[0]}\n{string.Join("\n", news)}\n";
        }
        return result;
    }

    // Who plays. wanted = Neuro should play (the setting, or the switch key), playing = she does now.
    // Without a Neuro server nobody would decide anything, so then the player keeps control.
    static bool wanted = Settings.StartPlaying, playing;
    static bool wasFast;  // Neuro has played with FastTest since the game started
    static readonly System.Diagnostics.Stopwatch sinceUpdate = System.Diagnostics.Stopwatch.StartNew();
    static bool newDay;  // a day has started that we haven't prepared for yet
    static int session;  // the connection that she plays with, see Neuro.Session
    static long retryAt;  // something went wrong: when to go on. 0 = nothing did

    // Looks at the switch key, and gives control to Neuro or to the player when that has to change.
    static void Switch(Game game)
    {
        if (UnityEngine.Input.GetKeyDown(Settings.SwitchKey))
        {
            wanted = !wanted;
            if (wanted && !Neuro.Connected)
                Plugin.Logger.LogWarning("CONTROL no Neuro server yet. Neuro plays as soon as it is there");
        }
        // After a new connection she starts again, also when it was lost for such a short time that we haven't seen that.
        var play = wanted && Neuro.Connected && (!playing || session == Neuro.Session);
        if (play == playing) return;
        playing = play;
        Plugin.Logger.LogInfo($"CONTROL {(play ? "Neuro" : "the player")} plays now ({Settings.SwitchKey} to switch)");

        // Forget what we were doing, and take back the question if there is one.
        if (!play)
        {
            Neuro.Cancel();
            Neuro.SetBook(false);
        }
        End();
        Decisions.Clear();
        input = menuInput = null;
        Night.Reset();  // in the evening: ask again
        if (!play) wasFast |= FastTest;
        // The server may have been restarted, so tell her everything about today and this traveller again
        if (play && session != Neuro.Session)
        {
            session = Neuro.Session;
            told.Clear();
            toldToday.Clear();
            introduced = recap = basicsTold = false;
        }
        if (!play) return;
        if (!Menu.InDay(game)) Menu.Launch();
        // In the middle of a day. CallNext() calls the next traveller, or asks about the one who is here.
        else if (!newDay)
        {
            env = new AutoEnv(Bootstrap!, null!);
            known = null;
            dayOpened = someoneToday;
            StartCalling();
            // Nobody is here: first read what she hasn't seen today
            if (env.hasBooth() && !env.get_booth().autoIsWorking()) StartBriefing();
        }
    }

    // THE MAIN LOOP: runs every frame, just before the game's own update.
    // "ref current" is the mouse input the game is about to use. When we change it, the game sees our
    // fake mouse. When we don't, the real mouse keeps working.
    internal static void Tick(Game game, ref app.ent.Input current)
    {
        UseBootstrap(game.bootstrap);
        // How long ago the last update of the game was, in seconds
        var elapsed = System.Math.Clamp(sinceUpdate.Elapsed.TotalSeconds, 0.001, 0.1);
        sinceUpdate.Restart();
        // If anything goes wrong here, the player keeps control.
        try
        {
            newDay = Menu.DayStarted(game) || newDay && Menu.InDay(game);  // also while the player plays
            Switch(game);
        }
        catch (Exception e) { Plugin.Logger.LogError($"Switch: {e}"); }
        if (!playing)  // the real mouse does everything
        {
            arrived = "";
            // Normal speed again, but not with 0 (= the real clock): the game's own time is far ahead of that after
            // FastTest, so it would jump back, and everybody would stand still until it has caught up.
            if (wasFast) app.Clock.fixedFrameDelta = elapsed;
            return;
        }
        // The test shortcuts turn on debug output, which the auto-player can only write with a route
        if (skipped || skippedTo) Trace.enabled = false;
        // Tell the game how much time has passed in this frame. Attacks are over in seconds, so those
        // always run at normal speed.
        if (FastTest) app.Clock.fixedFrameDelta = alarm ? elapsed : 1.0 / 20;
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
                if (hand != null || inspector != null || reader != null || mover != null || bomb != null || shooter != null || asking || calling || pending || alarm || blownUp != null)
                {
                    Plugin.Logger.LogInfo($"DAY ended. {blownUp}");
                    arrived = "";
                    if (blownUp == null) Happened("The working day is over.");
                    FinishVisitor();
                    if (blownUp != null) Lost(blownUp);
                    blownUp = null;
                    ticking = false;
                    said.Clear();
                    Neuro.Cancel();
                    Neuro.SetBook(false);
                    End();
                    input = null; // may be in the middle of a click
                }
                Navigate(game, ref current);  // click through the menus
                return;
            }

            Arrive();
            // After an error: look at the booth again, instead of standing still for the rest of the day.
            if (retryAt != 0 && Environment.TickCount64 > retryAt)
            {
                retryAt = 0;
                StartCalling();
            }

            // 3. An attack goes before everything else.
            if (UnderAttack(ref current)) return;

            if (Settings.SlowShift) SlowDown();
            TellCitations();
            TellPutDown();
            OfferWall();

            // She can read the rulebook at any time. While briefing, Brief() opens it.
            if (BookAsked && !briefing) ReadBook();

            // 4. No mouse actions are being carried out: find out what to do next.
            if (hand == null)
            {
                // Neuro has answered: start doing it.
                // She can pick a document while we still do something else, so finish that first.
                if (Bootstrap != null && reader == null && mover == null && inspector == null && bomb == null && Decisions.TryDequeue(out var command))
                {
                    var wasCalling = calling;
                    calling = pending = false;
                    offered = "";
                    // Get a fresh fake mouse. This only fails if the size of the screen can't be found.
                    if (!StartInput(current)) return;
                    // "inspect": Inspector.cs does the clicking, over the next frames.
                    if (command.Name == "inspect") ChooseSecond(command.First!);
                    else if (command.Name.StartsWith(Neuro.Open)) OpenDocument(command.Name);
                    else if (command.Name == "compare_with") Compare(firstPick, command.First!);
                    else if (command.Name is "unscrew_bomb" or "cut_wires")
                    {
                        Story.Did(command.Name == "cut_wires" ? $"cut the wires: {string.Join(", ", command.Wires!)}" : "unscrewed the bomb");
                        bomb = new Bomb(env!, input!, command.Wires);
                    }
                    else if (command.Name == "return_documents")
                    {
                        returning = handedBack = true;
                        quietSince = Environment.TickCount64;
                    }
                    else if (command.Name is "hang_up" or "take_down")
                    {
                        mover = new Mover(env!, input!, command.First!, command.Name == "hang_up" ? Mover.Where.Wall : Mover.Where.Counter);
                        // Before the boss is here, there is nobody to go on with. OfferWall() asks her again.
                        if (bossComes) (calling, offeredWall) = (wasCalling, "");
                        else AskAgain(0.3);
                    }
                    else if (command.Name == "reread_document")
                    {
                        mover = new Looker(env!, input!, command.First!);
                        again = Reread(command.First!);
                        rereads++;
                        AskAgain(0.3);
                    }
                    else if (command.Name is Neuro.StartDay or Neuro.CallNext) (calling, mayCall, askedToCall) = (true, true, false);
                    else Begin(command);  // stamp, search, detain...
                }
                // No new answer: carry on with whatever we were doing. Only one of these runs per frame.
                else if (inspector != null) Inspect(ref current);  // comparing two facts
                else if (reader != null) Read(ref current);  // turning pages
                else if (mover != null) Move(ref current);  // putting something in its place
                else if (bomb != null) Defuse(ref current);  // screws and wires
                else if (asking && AlsoOpen.TryDequeue(out var also) && StartInput(current)) OpenDocument(also);  // she chose more than one
                else if (returning) ReturnPapers();  // giving the papers back
                else if ((asking || pending) && OldCitation() is { } old && StartInput(current))  // a free moment: tidy up
                {
                    citations.Remove(old);  // only one try
                    mover = new Mover(env!, input!, old, Mover.Where.Away);
                }
                else if (asking) TryAsk(current);  // time to ask Neuro
                else if (briefing) Brief(current);  // looking for the bulletin
                else if (calling) CallNext(ref current);  // clicking the megaphone
                else if (pending) WatchBooth();  // Neuro is thinking
                if (hand == null) return;  // still nothing to click
            }

            // 5. Mouse actions are being carried out. When the mouse is idle, start the next one.
            if (!input!.get_running() && !Uncover() && !hand.isDone()) hand.runNextStep();
            StepInput(ref current);  // move the fake mouse a little further

            // 6. Finished, or stuck for too long? Then look at the booth again.
            var timedOut = Environment.TickCount64 > handDeadline;
            if (timedOut) Plugin.Logger.LogWarning(
                $"AUTO steps took too long, asking again. Busy with: {hand.status().join(" | ")} {States(game)}");
            if (timedOut || hand.isDone() && !input.get_running())
            {
                hand = null;
                stampsStuck |= timedOut && stamping;
                stamping = false;
                // The reason stamp needs the passport high up. Put it back where it was, for the next step.
                if (justReasoned && !env!.get_hasCarousel()) mover = new Mover(env, input!, stampedId, Mover.Where.Back);
                justReasoned = false;
                if (timedOut) returning = false;
                if (!returning) AskAgain();
                quietSince = Environment.TickCount64;
            }
        }
        catch (Exception e)
        {
            Plugin.Logger.LogError($"Auto: {e}");
            End();
            retryAt = Environment.TickCount64 + 5000;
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
        var boss = BossSent;
        BossSent = false;
        if (pending) Neuro.Cancel();
        End();
        Decisions.Clear();
        input = menuInput = null; // left over from another screen
        env = null;
        said.Clear();
        ticking = false;
        blownUp = null;
        unreachable.Clear();
        failedReads = 0;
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
        // For testing: NEURO_TEST_VISITORS=TIME_BOMBER,PRISON_GUARD_BOMB puts these at the front of the queue
        if (Environment.GetEnvironmentVariable("NEURO_TEST_VISITORS") is { Length: > 0 } queue && !queued)
        {
            // Some days start with an official, who walks into the checkpoint afterwards. The game waits for that, and nobody can
            // be called if somebody else was first. So then these come second.
            bool Official(string? id) => id != null && new[] { "BOSS", "SECRET_POLICE", "FRIENDLY_GUARD" }.Any(id.StartsWith);
            var ids = env.getDay().travelerIds;
            var at = ids.length > 0 && Official(ids[0]?.ToString()) && !Official(queue) ? 1 : 0;
            foreach (var id in queue.Split(",").Reverse()) ids.insert(at, id);
            queued = true;
        }
        Story.NewDay(env.getDayId());  // Story.cs forgets what it knew of this day and later ones
        Plugin.Logger.LogInfo($"DAY is number {env.getDayId()}, attack planned: {(skipped ? env.getDay()?.attack?.ToString() : "?")}");
        toldToday.Clear();
        citations.Clear();
        someoneToday = Bomber = dayOpened = false;
        known = null;
        decoded = 0;
        rulesChecked = false;
        basicsTold = false;
        // The date is on the screen now too
        var date = env.hasBooth() ? Desk.Date(env) : "";
        Happened($"Day {env.getDayId()} starts.{(string.IsNullOrWhiteSpace(date) ? "" : $" Today is {date}.")} You are in your booth.");
        // On some days the boss comes first. His car is outside already, and he walks to the booth.
        bossComes = boss;
        offeredWall = "";
        if (bossComes) Happened($"You see {(env.getDayId() > 10 ? "your boss" : "an official")} coming towards the booth.");
        // She plays a day again: tell her what went wrong, and let her read the bulletin once more
        if (OnlyNew(Story.Lessons(), true) is { Length: > 0 } lessons) Neuro.Tell(lessons, silent: true);
        if (env.getDayId() <= lastDay)
        {
            shown.RemoveWhere(page => page.StartsWith("Bulletin/"));
            read.Remove("Bulletin");
        }
        lastDay = env.getDayId();
        StartCalling();
        StartBriefing();
    }

    // From now on Brief() will show the bulletin and the rulebook, before anybody is called.
    static void StartBriefing()
    {
        briefing = true;
        bookUntil = 0;
        BookAsked = false;
        bookReads = 0;
        Neuro.SetBook(true);
        briefUntil = Environment.TickCount64 + Ms(10_000);
    }

    // The bulletin tells what is new today, and the rulebook has new pages. A player would read those
    // before opening the booth. Time only starts with the first traveller.
    static void Brief(app.ent.Input current)
    {
        var ready = env!.hasBooth() && env.get_booth().autoFindPaper("Bulletin") != null && !env.isBoothWaitingOnSomething();
        if (!ready && Environment.TickCount64 < briefUntil) return;  // still being delivered
        // First one, and when Read() is finished with it, the other.
        // Then what is still on the desk from other days.
        var next = ready ? new[] { "Bulletin", "Rules" }.Select(env.get_booth().autoFindPaper).Concat(Papers()).FirstOrDefault(p => p != null && IsUnread(p)) : null;
        if (next != null)
        {
            // The first time, she can open the rulebook herself. If she doesn't, we do. On later days only the pages
            // that have changed are opened.
            var whole = next.idWithIndex == "Rules" && !shown.Any(page => page.StartsWith("Rules/"));
            if (whole && Settings.FreeActions && !BookAsked)
            {
                var now = Environment.TickCount64;
                if (bookUntil == 0)
                {
                    Plugin.Logger.LogInfo("ASK check_rulebook");
                    Happened("The rulebook lies in front of you. Read it before the first person comes, with check_rulebook.");
                    bookUntil = now + Settings.ForceSeconds * 1000;
                    nextPoke = now + Settings.FirstPoke * 1000;
                }
                if (now < bookUntil)
                {
                    if (now < nextPoke) return;
                    nextPoke = now + Settings.NextPoke * 1000;
                    if (nextPoke <= bookUntil && Neuro.CanPoke) Neuro.Poke();
                    return;
                }
                Plugin.Logger.LogInfo("DAY she didn't open the rulebook, so we do");
            }
            if (!StartInput(current)) return;
            askAfterReading = false;
            reader = new PaperReader(env, input!, next.idWithIndex, next.idWithIndex switch { "Bulletin" => 2500, "Rules" => 300, _ => 1500 },
                aside: next.idWithIndex is not ("Bulletin" or "Rules") || next.idWithIndex == "Rules" && WantedPage())
            {
                Place = next.idWithIndex == "Rules" ? 0 : next.idWithIndex == "Bulletin" && WantedPage() ? WantedPlace : 0.5,
                // stays there all day
                EndOn = next.idWithIndex == "Bulletin" && WantedPage() ? "criminals" : "",
                EndAt = next.idWithIndex == "Bulletin" && WantedPage() ? WantedEnd : -1
            };
            // Opening the whole book is what she asked for with check_rulebook. If this is something else, such as the
            // bulletin, her request stays: she gets the book when it is opened, or from ReadBook() after this.
            if (whole) BookAsked = false;
            return;
        }
        briefing = false;  // now the first traveller can come
        if (ready) CompareRules();
        // How to do the work, so it isn't in the same message as the first person's papers
        if (Settings.Hints && Settings.FreeActions && OnlyNew(HowTo, true) is { Length: > 0 } how) Neuro.Tell(how, silent: true);
        Plugin.Logger.LogInfo(ready ? "DAY bulletin and rulebook shown" : "DAY no bulletin found");
    }

    // The rules she knew the day before, and whether we have compared them with today's.
    static HashSet<string>? knownRules;
    static bool rulesChecked;

    // Tells her which rules are gone and which are new. Otherwise she may go on with the rules of yesterday, because
    // those are still in her older messages. Uses only the pages that she has seen.
    static void CompareRules()
    {
        if (rulesChecked) return;
        rulesChecked = true;
        var rules = Desk.Rules(env!);
        if (rules.Count == 0) return;
        if (knownRules != null)
        {
            var changes = knownRules.Except(rules).Select(r => $"\n- No longer a rule: {r}")
                .Concat(rules.Except(knownRules).Select(r => $"\n- New rule: {r}")).ToList();
            if (changes.Count > 0)
            {
                var message = "The rules have changed since the last day:" + string.Concat(changes);
                Plugin.Logger.LogInfo($"RULES {message}");
                Neuro.Tell(message, silent: true);
            }
        }
        knownRules = rules;
    }

    static int lastDay;  // the day she played before this one

    // The booth is destroyed, called by BlownUpPatch. Tick() does the rest when the game leaves the booth.
    internal static void BlownUp()
    {
        if (playing) blownUp = ticking ? "The bomb in your booth exploded." : "Your booth was blown up in the attack.";
    }

    // She has lost this day, so she plays it again, or an earlier one (see Menu.PlayAgain). She remembers what she saw,
    // to do better this time.
    // why = what was on the screen, end = the game's name for the ending. Empty if the story hasn't ended.
    internal static void Lost(string why, string end = "")
    {
        var day = Menu.Today;
        var from = Menu.PlayAgain(end);
        Plugin.Logger.LogInfo($"LOST day {day}, going back to the start of day {from}");
        Story.Learn(from, $"You lost on day {day}: {why}");
        Neuro.Tell($"You lost day {day}, but you get another try. You go back to the start of day {from}.");
    }

    // Whether the test shortcuts above were used. Once is enough, or we would skip every day.
    static bool skipped, skippedTo, queued;

    static long bookUntil, nextPoke;  // until when she can open the rulebook herself, and when to poke her

    // From now on CallNext() will call the next traveller.
    static void StartCalling()
    {
        AlsoOpen.Clear();
        if (!pending) Neuro.Cancel();  // the documents she could still open are gone
        calling = true;
        clicked = mayCall = askedToCall = false;
    }

    // From now on TryAsk() will wait until things are quiet, and then ask Neuro again.
    // seconds = how long it has to be quiet. Less if nobody can have said anything.
    static void AskAgain(double seconds = 1)
    {
        asking = true;
        workingSince = Environment.TickCount64;
        quietSince = workingSince - Ms((long)((1 - seconds) * 1000));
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

    // Takes the next thing off the desk. Null if there is nothing to put away.
    internal static DeskItemDrag? Tidy(string except = "")
    {
        if (env!.get_hasCarousel()) return env.getNextDeskItemCleanupDrag();  // small windows have no desk
        return Papers().Where(p => p.deskItem.get_isOnDesk() && !IsOnWall(p) && p.idWithIndex != except)
            .Select(p => Mover.Drag(env, p)).FirstOrDefault(d => d != null);
    }

    // The two papers of the Ezic code, see Decoder.cs. This goes by itself, as soon as both have been seen and nobody
    // is in the booth. Once is enough, because she remembers the names.
    static int decoded;  // how often she has tried. If it doesn't work, it won't work the next time either
    static bool CanDecode => decoded < 2 && !Story.KnowsCode && !env!.get_hasCarousel() &&
        new[] { Decoder.Sheet, Decoder.Card }.All(id => env.get_booth().autoFindPaper(id) is { } paper && !IsUnread(paper) && !paper.deskItem.get_isHidden());

    // The card lies in its place on the sheet, so now this can be read.
    internal static void Decoded(int spot, string text)
    {
        Happened(spot == 0 ? $"You lay {Decoder.Card} on {Decoder.Sheet}, with the dots on top of each other. Through the holes you read: {text}"
            : $"You move it to the other dots. Now you read: {text}");
        if (spot == Decoder.Names.Length - 1) Story.LearnCode();
    }

    // While the boss is on his way, she can still take things off the wall. He only wants his own plaques there, but she has
    // to find that out. This doesn't stop the reading of the bulletin.
    static void OfferWall()
    {
        if (!bossComes || !Settings.FreeActions || mover != null || pending || !Decisions.IsEmpty || env == null || !env.hasBooth() || env.get_hasCarousel()) return;
        if (Environment.TickCount64 < nextWall) return;
        nextWall = Environment.TickCount64 + 250;
        var items = Papers().Where(p => !Mover.IsPlaque(p) && IsOnWall(p)).Select(p => p.idWithIndex).ToArray();
        var names = string.Join(", ", items);
        if (names == offeredWall) return;
        offeredWall = names;
        if (items.Length == 0) return;
        Plugin.Logger.LogInfo($"ASK wall {names}");
        var news = $"On your wall: {names}. You can still take things off with take_down before he is here.";
        Neuro.Ask(news, "Do you take something off your wall?", new() { "take_down" },
            toChoose: new() { ["take_down"] = new() { ["item"] = items } }, news: news, optional: true);
    }
    static bool bossComes;
    internal static bool BossSent;  // see Outside.cs
    static string offeredWall = "";  // what was on the wall when she was asked
    static long nextWall;

    // Runs every frame until the mover (Mover.cs) is finished.
    static void Move(ref app.ent.Input current)
    {
        if (!input!.get_running() && mover!.Step())
        {
            mover = null;
            return;
        }
        StepInput(ref current);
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
    internal static bool IsTheirs(play.day.booth.Paper paper) => paper.def.stay.ToString() == "NONE";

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
        AddGive(player, id);
        hand = player;
    }

    static play.day.booth.DeskItem? giving;  // what is being given to the traveller now
    static readonly HashSet<string> refused = new();  // what this traveller handed right back

    static void AddGive(AutoTraveler player, string id)
    {
        giving = env!.findDeskItemWithId(id);
        player.steps.push(AutoStepTraveler.Give(id));
    }

    // The auto-player gives an item over and over until it is gone. But some people hand it right back, such as the man who
    // wants her to keep his watch: then there is a new item with the same name. She chose to give it once, so stop there.
    internal static bool CameRightBack(AutoStepTraveler step)
    {
        if (giving == null || step.TryCast<AutoStepTraveler_Give>()?.deskItemId is not { } id) return false;
        if (env!.findDeskItemWithId(id) is not { } item || item.Pointer == giving.Pointer) return false;
        Plugin.Logger.LogInfo($"GIVE {id} came right back");
        refused.Add(id);
        Story.Did($"got {id} right back");
        return true;
    }

    // The documents she can open herself: what the traveller put on the counter. Not what the machines in the booth
    // printed, such as the photos of a search. The names of the actions, and which paper it is.
    static Dictionary<string, string> Closed() => Papers()
        .Where(p => IsTheirs(p) && IsUnread(p) && !new[] { "Photo", "Fingerprints", "IdentityRecord", "VisaSlip", "HintMissing" }.Any(p.def.id.StartsWith))
        .ToDictionary(p => OpenName(p.idWithIndex), p => p.idWithIndex);

    // What she can look at again: papers of this person that lie open on the desk. Only the pages that she has seen.
    // Not all the time: everything is in her messages already.
    const int MaxRereads = 3;
    static int rereads;  // how often she has done that with this traveller
    static string[] Rereadable() => !Settings.FreeActions || rereads >= MaxRereads || env!.get_hasCarousel() ? System.Array.Empty<string>() : Papers()
        .Where(p => IsTheirs(p) && p.deskItem.get_isOnDesk() && !IsOnWall(p) && Reread(p.idWithIndex) != "").Select(p => p.idWithIndex).ToArray();

    static string Reread(string id) => env!.get_booth().autoFindPaper(id) is not { } paper ? "" :
        string.Concat(Desk.Pages(env, paper).Where(p => IsShown(paper, p.Page, p.Text)).Select(p => Desk.Read(env, paper, p.Page) + "\n"));
    static string again = "";  // the text that she asked for once more, for the next question

    // Whether today's bulletin has a page with wanted criminals, and there is a desk with room to leave it open.
    static bool WantedPage() => !env!.get_hasCarousel() && env.get_booth().autoFindPaper("Bulletin") is { } bulletin
        && Desk.Pages(env, bulletin).Any(p => bulletin.def.findPageIndex("criminals") == p.Page);

    // Where the bulletin lies then: at the right, but not under the red button in the corner. That would be pressed
    // instead of turning the page.
    const double WantedPlace = 0.86;
    // And after that, a bit over the edge: then the faces are still visible with an entry permit on the desk.
    const double WantedEnd = 306;

    // For example open_entry_permit for EntryPermit
    static string OpenName(string id) => Neuro.Open + string.Concat(id.Select((c, i) =>
        char.IsUpper(c) && i > 0 && id[i - 1] != '_' ? "_" + char.ToLowerInvariant(c) : char.ToLowerInvariant(c).ToString()));

    static void OpenDocument(string name)
    {
        askAfterReading = true;
        if (Closed().TryGetValue(name, out var id)) reader = NewReader(id);
        else AskAgain();
    }

    // Set by Neuro.cs, on the network thread: more documents that she wants to open, one after the other.
    internal static readonly System.Collections.Concurrent.ConcurrentQueue<string> AlsoOpen = new();

    // Opens a paper next to the ones that are on the desk already. Those stay there until the traveller leaves.
    static PaperReader NewReader(string id)
    {
        var theirs = Papers().Where(IsTheirs).ToList();
        var closed = Closed();
        // The passport always lies at the bottom left. The photo is on its lower half, and nothing else is put there.
        if (id.StartsWith("Passport")) return new PaperReader(env!, input!, id, 600, aside: true) { Place = 0, Height = 1 };
        // The fingerprints that were just taken: at the top right, next to the identity record, so both can be seen
        if (id.StartsWith("Fingerprints") && !env!.get_hasCarousel()) return new PaperReader(env!, input!, id, aside: true) { Place = 1, Height = 0 };
        // Notes and other small things: at the top, above the photo
        if (!closed.ContainsValue(id)) return new PaperReader(env!, input!, id, aside: true) { Place = 0.2, Height = 0 };
        // The other documents next to the passport, always in the same order. The narrow one goes last.
        var others = theirs.Where(p => !p.idWithIndex.StartsWith("Passport") && (p.deskItem.get_isOnDesk() || closed.ContainsValue(p.idWithIndex)))
            .Select(p => p.idWithIndex).OrderBy(p => p.StartsWith("IdSupplement") ? 1 : 0).ThenBy(p => p, StringComparer.Ordinal).ToList();
        return new PaperReader(env!, input!, id, 600, aside: true)
        {
            From = 130, Place = others.Count < 2 ? 0 : (double)others.IndexOf(id) / (others.Count - 1)
        };
    }

    // Something that has to be put away before the first document is opened, such as the bulletin or the rulebook.
    internal static play.day.booth.Paper? InTheWay(string except)
    {
        var wanted = WantedPage();  // then the bulletin stays too
        var onDesk = Papers().Where(p => p.deskItem.get_isOnDesk() && !IsOnWall(p) &&
            !(except == "Bulletin" && p.idWithIndex == "Rules") && !(wanted && p.idWithIndex == "Bulletin") && p.idWithIndex != except).ToList();
        return onDesk.Any(IsTheirs) ? null : onDesk.FirstOrDefault();
    }

    // Whether a paper is open on the desk.
    static bool IsOut(string id) => env!.get_booth().autoFindPaper(id)?.deskItem.get_isOnDesk() == true;

    // The next paper that is opened without asking her. The passport goes first.
    static string? Unread()
    {
        var she = Settings.FreeActions && Settings.OpenDocuments;  // she opens the documents herself
        // Something old from the desk can wait while somebody is telling a story
        var talking = env!.get_booth().engine.get_opQueHasItems();
        return Papers().Where(p => IsUnread(p) && !(she && Closed().ContainsValue(p.idWithIndex)) && !(talking && before.Contains(p.idWithIndex)))
            .OrderBy(p => p.def.id == "Passport" ? 0 : 1).FirstOrDefault()?.idWithIndex;
    }

    // Whether this paper is here, and everything on it has been open on the desk.
    internal static bool WasRead(string id) => env?.get_booth().autoFindPaper(id) is { } paper && !paper.deskItem.get_isHidden() &&
        Desk.Pages(env, paper) is { Count: > 0 } pages && pages.All(p => IsShown(paper, p.Page, p.Text));

    // Whether there is something on this paper that hasn't been open on the desk yet: a page with
    // text, or the other side of a photo.
    static bool IsUnread(play.day.booth.Paper paper)
    {
        var item = paper.deskItem;
        if (paper.idWithIndex.StartsWith("Citation")) return false;  // TellCitations does those, and nothing has to wait for it
        if (paper.def.id is "Poison" /* opening it spills the powder */ or Bomb.Paper or "Transcript" /* she heard it all */) return false;
        if (item.get_isHidden() || item.get_isHiding() || item.get_isInFiler() || item.get_isGiving() || item.get_wasGiven() || IsOnWall(paper)) return false;
        return UnreadPages(paper).Count > 0 || !read.Contains(Kind(paper.idWithIndex)) && PaperReader.HasMore(env!, paper);
    }

    // The numbers of the pages with text that still have to be shown.
    internal static List<int> UnreadPages(play.day.booth.Paper paper) => Desk.Pages(env!, paper).Where(p =>
        !shown.Contains(PageKey(paper, p.Page, p.Text)) && !unreachable.Contains(PageKey(paper, p.Page, p.Text))).Select(p => p.Page).ToList();

    // Set by Neuro.cs, on the network thread, when she wants to read the rulebook.
    internal static volatile bool BookAsked;
    static int bookReads;  // how often she did that with this person here

    // Gives her the text of the rulebook pages that she has seen on the desk. That doesn't need the mouse, so it can
    // be done while we are busy with something else.
    static void ReadBook()
    {
        if (env == null || !env.hasBooth()) return;
        BookAsked = false;
        if (env.get_booth().autoFindPaper("Rules") is { } rules)
        {
            var pages = Desk.RulePages(env, rules).Where(p => IsShown(rules, p.Page, p.Text)).Select(p => Desk.Read(env, rules, p.Page)).ToList();
            Plugin.Logger.LogInfo($"BOOK {pages.Count} pages");
            if (env.getDay().hasFeature(play.day.Feature.DENIAL_REASON)) pages.Add(Neuro.ReasonRule);  // the book itself doesn't say it
            if (pages.Count > 0) Neuro.Tell(string.Join("\n", pages), silent: true);
        }
        // Twice per person is enough. An AI that keeps reading would never get anything done.
        if (++bookReads >= 2) Neuro.SetBook(false);
        Neuro.GoOn();
    }

    // What can be compared at the moment, and the text of the last question.
    static List<Command> pairs = new();
    static string lastState = "", firstPick = "";

    // She has picked the first thing to inspect. Now she chooses what to compare it with.
    static void ChooseSecond(string first)
    {
        var others = pairs.Where(p => p.First == first || p.Second == first).Select(p => p.First == first ? p.Second! : p.First!).Distinct().ToArray();
        if (others.Length == 0) { AskAgain(); return; }
        // Only one thing fits, so there is nothing to choose
        if (others.Length == 1) { Compare(first, others[0]); return; }
        firstPick = first;
        // With what it says there, so she doesn't have to look for it in older messages
        string Line(string fact) => lastState.Split('\n').FirstOrDefault(l => l.StartsWith($"- [{fact}]"))?.TrimEnd('\r') ?? $"- [{fact}]";
        var state = $"You highlighted:\n{Line(first)}\nYou can compare it with:\n{string.Join("\n", others.Select(Line))}\n";
        Plugin.Logger.LogInfo($"ASK compare_with\n{state}");
        askedAbout = Options(env!.get_booth());
        pending = true;
        Neuro.Ask(state, $"What do you compare {first} with?", new() { "compare_with" },
            toChoose: new() { ["compare_with"] = new() { ["fact"] = others } });
    }

    // Inspector.cs does the clicking, over the next frames.
    static void Compare(string first, string second)
    {
        if (pairs.FirstOrDefault(p => p.First == first && p.Second == second || p.First == second && p.Second == first) is not { } pair)
        {
            AskAgain();
            return;
        }
        compared.Add($"{pair.First} vs {pair.Second}");
        inspector = new Inspector(env!, input!, pair.First!, pair.Second!);
    }

    // Whether she knows this page. Desk.cs leaves out all others.
    internal static bool IsShown(play.day.booth.Paper paper, int page, string text) =>
        IsOnWall(paper) || shown.Contains(PageKey(paper, page, text));

    // The page is open on the desk now, so this is the moment she gets its text. Returns false if there is nothing new on it.
    internal static bool Show(play.day.booth.Paper paper)
    {
        var page = Desk.Pages(env!, paper).Where(p => p.Page == paper.pageIndex).ToList();
        if (page.Count == 0) return false;
        var key = PageKey(paper, page[0].Page, page[0].Text);
        if (!shown.Add(key)) return false;
        var message = Desk.Read(env!, paper, paper.pageIndex);
        Plugin.Logger.LogInfo($"SHOWN {message}");
        Neuro.Tell(message, silent: true);
        if (IsTheirs(paper))
        {
            People.Showed(message);
            if (Story.KnowsCode && Decoder.Names.FirstOrDefault(n => HasName(message, n)) is { } secret && !told.Contains(secret))
            {
                told.Add(secret);  // once per person
                Happened($"You remember this name: {secret} was in the EZIC code.");
            }
        }
        // What somebody gave her belongs to the memory of that visitor
        if (!IsTheirs(paper) && !before.Contains(paper.idWithIndex) && Desk.Printed(paper, paper.pageIndex) is { } print) Story.Note(paper.idWithIndex, print);
        // Papers that don't leave with the traveller, such as the rulebook, she knows all day
        (IsTheirs(paper) ? told : toldToday).UnionWith(message.Split('\n').Skip(1));
        return true;
    }

    // Whether this name is on the paper. The order can be different: "Saratov, Mikhail".
    static bool HasName(string text, string name) => text.Split('\n').Any(line => line.Contains("/Name]") &&
        name.Split(' ').All(part => line.Contains(part, StringComparison.OrdinalIgnoreCase)));

    // Plaques and drawings on the wall can be seen all the time.
    internal static bool IsOnWall(play.day.booth.Paper paper) => paper.deskItem.placement?.getTag() == "MOUNT";

    // The text is part of it, so a rulebook page with a new rule counts as a new page.
    static string PageKey(play.day.booth.Paper paper, int page, string text) => $"{Kind(paper.idWithIndex)}/{page}/{text}";

    // Several copies of the same thing, such as BizCard_2, only need one look. Every citation is different.
    static string Kind(string id) => id.StartsWith("Citation") ? id : id.Split("_")[0];

    // Looks at all sides of an item. Runs every frame until the reader (PaperReader.cs) is finished.
    static void Read(ref app.ent.Input current)
    {
        if (!input!.get_running() && reader!.Step())
        {
            // Something was in the way, such as a citation that just came out. Try again, but not forever.
            if (!reader.Opened && ++failedReads < 4)
            {
                // She has chosen it already, so don't ask her again
                if (askAfterReading && Closed().ContainsValue(reader.Id)) AlsoOpen.Enqueue(OpenName(reader.Id));
                reader = null;
                if (askAfterReading) AskAgain();
                return;
            }
            read.Add(Kind(reader.Id));
            // Pages that are still unread now can't be reached.
            if (env!.hasBooth() && env.get_booth().autoFindPaper(reader.Id) is { } paper)
                foreach (var (page, text) in Desk.Pages(env, paper).Where(p => !IsShown(paper, p.Page, p.Text)))
                {
                    unreachable.Add(PageKey(paper, page, text));
                    Plugin.Logger.LogWarning($"READ {reader.Id}: page {page} wasn't shown");
                }
            // Something special, such as a note with two sides
            // Her own things don't stay on the desk, where they cover the papers. A plaque goes to the wall.
            if (!env!.get_hasCarousel() && reader.Id is not ("Rules" or "Bulletin") && reader.Opened &&
                Papers().Any(p => p.idWithIndex == reader.Id && !IsTheirs(p)))
                mover = new Mover(env, input, reader.Id, Mover.Where.Away);
            if ((reader.Turned || Print.IsFact(Kind(reader.Id))) && !reader.Id.StartsWith("Photo") && !before.Contains(reader.Id)) remarkable = true;
            reader = null;
            if (askAfterReading) AskAgain(0.3);  // otherwise Brief() goes on
            return;
        }
        StepInput(ref current);
    }

    static double pace = 1;   // how fast the clock of the shift goes. 0.5 = half as fast as normal
    static int clockFrame;    // the last frame of that clock that was slowed down

    // THE CLOCK OF THE SHIFT. Talking takes time, and the working day is short. So while she could do something but doesn't,
    // the clock on the desk slows down step by step. As soon as she acts, it is normal again.
    // After she has lost because of money, it is a bit slower all the time, so she can earn more (see Menu.ExtraTime).
    // Only this clock: people, voices and the border have their own. Never during an attack or with a bomb.
    static void SlowDown()
    {
        if (env == null || !env.hasBooth()) return;
        var booth = env.get_booth();
        var clock = booth.boothClock;
        // How long the last frame took. Don't use clock.dt and clock.time: from here, those are always 0.
        var frame = clock.sysCurTime - clock.sysPreTime;
        // With ForceSeconds = 20: normal for 8 seconds, then 2 times slower, 3 times after 15 and 4 times after 20.
        // While the mouse is busy she has to wait for us, so that doesn't count.
        var idle = ticking || bomb != null || hand != null ? 0 : Neuro.Idle / Settings.ForceSeconds;
        var now = 1.0 / (idle < 0.4 ? 1 : idle < 0.75 ? 2 : idle < 1 ? 3 : 4);
        if (!ticking && bomb == null) now *= 1 - Menu.ExtraTime;
        // After closing time it doesn't matter any more, and going back past it would ring the bell twice.
        // The shift only starts with the first person.
        if (!booth.isBefore6PM() || booth.waitingForFirstTraveler || frame <= 0) now = 1;
        if (now != pace)
        {
            Plugin.Logger.LogInfo($"CLOCK {(now == 1 ? "normal" : $"at {now * 100:0}% speed")}, {clock.sysCurTime - clock.sysStartTime:0.0} s of the shift are over");
            pace = now;
        }
        if (now == 1 || clock.frameCount == clockFrame) return;  // not twice for the same frame, e.g. when the game is paused
        clockFrame = clock.frameCount;
        // Moving the start of the clock takes back a part of the last frame. The game pauses it in the same way.
        clock.sysStartTime += frame * (1 - now);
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
            var attack = env.hasBooth() && (Bomber || env.get_border().autoIsAttackUnderway() || env.canSnipe());
            // A new attack: ask Neuro what to do.
            if (attack && !alarm)
            {
                if (input != null && input.get_running()) return false; // finish the click first
                var guns = Shooter.Guns(env);
                Neuro.Cancel();  // take back the question about the traveller
                Neuro.SetBook(false);  // nobody needs the rulebook now
                End();
                Decisions.Clear();
                alarm = true;
                // No key for any gun, so there is nothing to decide. She can only watch until it is over.
                if (guns.Length == 0 || Bomber)
                {
                    Plugin.Logger.LogInfo("ATTACK without a gun");
                    Neuro.Tell("ALARM: the border is under attack! You can only watch from your booth.");
                    return true;
                }
                pending = true;
                var targets = Shooter.Targets(env);
                var state = "# ALARM: the border is under attack!\n" +
                    $"You can see: {string.Join(" and ", targets)}.\nYou have the key for: {string.Join(" and ", guns)}.\n" +
                    "- The killing rifle kills. The tranquilizer gun only knocks people out.\n" +
                    "- The guards are in danger, but be careful whom you shoot.\n" + Story.Text();
                Plugin.Logger.LogInfo($"ASK attack\n{state}");
                Neuro.Ask(state, "Decide quickly: do you shoot, with which gun and at whom?", new() { "shoot", "hold_fire" },
                    toChoose: new() { ["shoot"] = new() { ["gun"] = guns, ["target"] = targets } });
            }
            // The attack has ended: back to normal work. If she only watches, wait for the explosions first.
            if (attack) alarmUntil = now + (pending || Shooter.Guns(env).Length > 0 ? 0 : 5000);
            else if (alarm && now >= alarmUntil)
            {
                Plugin.Logger.LogInfo("ATTACK is over");
                Happened("The attack is over.");
                if (pending) Neuro.Cancel();
                End();
                alarm = false;
                if (bookReads < 2) Neuro.SetBook(true);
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
            recap = true;
            wantedOut = false;  // it may have been moved away
            wantedMoved = inspector.First.StartsWith("Bulletin/") || inspector.Second.StartsWith("Bulletin/");
            if (inspector.Failed) unusable.UnionWith(new[] { inspector.First, inspector.Second });  // don't try these again
            var talks = inspector.Discrepancy;  // they are questioned about it
            // The rulebook goes back into its slot, and her own note to the side, so they don't cover the papers
            var mine = new[] { inspector.First, inspector.Second }.Select(f => f.Split('/')[0]).FirstOrDefault(p => p is "Rules" or "BrothelHelp");
            if (!env!.get_hasCarousel() && mine != null) mover = new Mover(env, input, mine, Mover.Where.Away);
            inspector = null;
            AskAgain(talks ? 1 : 0.3); // the answers may have changed things, so look again
            return;
        }
        StepInput(ref current);
    }

    // She may open documents as soon as they are on the counter, also while somebody is still talking. Everything else
    // comes when it is quiet: TryAsk goes on after this, and replaces this question with the complete one.
    static string offered = "";  // what she can open since the last question
    static void OfferDocuments()
    {
        if (!Settings.FreeActions || !Settings.OpenDocuments || Environment.TickCount64 < nextOffer) return;
        nextOffer = Environment.TickCount64 + 250;
        // Only the first message about the counter isn't silent. After that she knows it, and it would come together with
        // another one. The first one waits until somebody speaks after the papers were put down. If nobody does, it isn't
        // sent at all: then everything about this person follows within a second.
        var first = !introduced && !toldCounter;
        if (first ? saidBefore < 0 || said.Count <= saidBefore : env!.isBoothWaitingOnSomething()) return;  // something is still moving
        var closed = Closed();
        var names = string.Join(", ", closed.Values);
        if (names == "" || names == offered) return;
        toldCounter = true;
        offered = names;
        var state = $"## On the counter, not opened yet\n- {string.Join("\n- ", closed.Values)}\n";
        Plugin.Logger.LogInfo($"ASK early {string.Join(", ", closed.Keys)}");
        Neuro.Ask(state, "Which document do you open?", closed.Keys.ToList(), news: state, loud: first);
    }
    static long nextOffer;
    static bool toldCounter;  // she has had that message about this person
    // After that message, until the first conversation is over. Then the whole message comes, so a poke isn't needed.
    public static bool FirstTalk => toldCounter && !introduced;
    static int saidBefore = -1;  // how much was said when the papers were put down. -1 = there are none yet

    // What the ministry and the machines in the booth put down, and not the person.
    static readonly string[] fromMachines = { "Citation", "Photo", "Fingerprints", "IdentityRecord", "VisaSlip", "SeizureSlip", "HintMissing",
        "Transcript", "FilerEnvelope", "Rules", "Bulletin" };

    // Tells her what somebody puts on the counter, at the moment it lies there: papers, but also money, notes, cards and tokens.
    // Some of it only comes when they are leaving, after the last question about them.
    static void TellPutDown()
    {
        if (Environment.TickCount64 < nextPutDown || env == null || !env.hasBooth()) return;
        nextPutDown = Environment.TickCount64 + 100;
        var papers = Papers();
        // Before the first person of the day, or when she starts to play in the middle of one: all of this was here already.
        // That person can be here before NewDay() has run, so look at the booth too.
        if (known == null || !someoneToday && said.Count == 0 && !env.get_booth().autoIsWorking())
        {
            known = papers.Select(p => p.Pointer).ToHashSet();
            return;
        }
        known.IntersectWith(papers.Select(p => p.Pointer));  // forget what is gone
        // Something that is handed back is a new item for the game, so that is told too
        var added = papers.Where(p => !known.Contains(p.Pointer) && !p.deskItem.get_isHidden() && !p.deskItem.get_isHiding()).ToList();
        if (added.Count == 0 || added.Any(p => p.deskItem.autoIsAnimating())) return;  // still sliding: then the rest comes with it
        known.UnionWith(added.Select(p => p.Pointer));
        var names = added.Select(p => p.idWithIndex).Where(id => !fromMachines.Any(id.StartsWith)).OrderBy(id => id, StringComparer.Ordinal).ToList();
        if (names.Count == 0) return;
        Plugin.Logger.LogInfo($"PUT DOWN {string.Join(", ", names)}");
        Happened($"They put {string.Join(", ", names)} on the counter.");
        if (saidBefore < 0) saidBefore = said.Count;  // see OfferDocuments
    }
    static long nextPutDown;
    static HashSet<IntPtr>? known;  // the items that she has been told about, or that were here before. Null = look again

    // Tells her about a citation as soon as it has come out of the printer. Meanwhile everything else goes on.
    static void TellCitations()
    {
        if (Environment.TickCount64 < nextCitation || env == null || !env.hasBooth()) return;
        nextCitation = Environment.TickCount64 + 100;
        foreach (var paper in Papers().Where(p => p.idWithIndex.StartsWith("Citation") && !read.Contains(Kind(p.idWithIndex))))
        {
            if (paper.deskItem.get_isHidden() || paper.deskItem.get_isHiding() || paper.deskItem.autoIsAnimating()) continue;  // still printing
            var pages = Desk.Pages(env, paper);
            if (pages.Count == 0) continue;
            read.Add(Kind(paper.idWithIndex));
            foreach (var (page, text) in pages)
            {
                shown.Add(PageKey(paper, page, text));
                var message = Desk.Read(env, paper, page).Replace("You look at", "This is printed for you, about the person before:");
                Plugin.Logger.LogInfo($"CITATION {message}");
                Neuro.Tell(message, silent: true);
            }
            citations[paper.idWithIndex] = Environment.TickCount64 + Ms(2000);
        }
    }
    static long nextCitation;
    static readonly Dictionary<string, long> citations = new();  // those on the desk, and until when people can read them

    // A citation that has been on the desk long enough. It would lie under the papers, or on top of them.
    static string? OldCitation() => citations.Where(c => Environment.TickCount64 > c.Value && IsOut(c.Key)).Select(c => c.Key).FirstOrDefault();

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
            // Left without a stamp. Visitors before opening time can be gone before we ever saw them at the
            // counter, because the bulletin was being read. But then we did hear them.
            if ((sawWorking || said.Count > 0) && booth.get_readyForNextTraveler())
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
        // When the bomb has to be opened everything has been said, so don't lose time then.
        var hurry = booth.autoFindPaper(Bomb.Paper) is { } ticks && Bomb.Side(ticks) == "closed";
        if (env.isBoothWaitingOnSomething() || (!hurry && booth.engine.get_opQueHasItems() && now - workingSince < Ms(8000)))
            quietSince = now;
        if (hurry) quietSince = System.Math.Min(quietSince, now);  // see "look again in a while" below
        if (now - quietSince < Ms(1000))  // wait for one quiet second
        {
            if (!hurry) OfferDocuments();
            return;
        }
        asking = false;  // from here on we are really going to ask
        briefing = false;  // someone came before the rulebook was finished: it is read below
        // There are only 60 seconds for the bomb, so nothing else matters now.
        if (AskAboutBomb(booth)) return;
        // The page with wanted criminals belongs on the desk, so she and the viewers can always compare the faces.
        if (!wantedOut && WantedPage() && (wantedMoved || !IsOut("Bulletin")) && StartInput(current))
        {
            wantedOut = askAfterReading = true;
            wantedMoved = false;
            reader = new PaperReader(env, input!, "Bulletin", 300, aside: true) { Place = WantedPlace, EndOn = "criminals", EndAt = WantedEnd };
            return;
        }
        // Is there a paper she hasn't opened yet? Look at that first, then come back here.
        if (Unread() is { } item)
        {
            askAfterReading = true;
            if (StartInput(current)) reader = NewReader(item);
            else asking = true;
            return;
        }
        // What is on the desk?
        var toStamp = env.getNextStampableDeskItem();
        if (toStamp != null) stamped = handedBack = false;
        var passport = env.findDeskItemWithId("Passport");
        var hasPassport = passport != null && !passport.get_isInFiler();
        // Visitors who come to talk, and travellers with a story of their own
        // Ordinary travellers can forget their passport too, those aren't worth remembering.
        var maybeVisitor = !stamped && !hasPassport && toStamp == null;
        remarkable |= maybeVisitor && special;

        // Build the text for Neuro. "facts" is filled by Desk.cs with everything that can be inspected.
        var facts = new HashSet<string>();
        var state = Desk.Describe(env, facts, out var transcript);
        if (!Settings.RepeatRules) state = state[state.IndexOf("## Booth")..];  // then the ones of this morning are enough
        else state += transcript;
        Neuro.ReasonNeeded = env.getDay().hasFeature(play.day.Feature.DENIAL_REASON);
        Neuro.DetainPays = env.getDayId() >= 9;
        var closed = Closed();
        if (closed.Count > 0) state += $"## On the counter, not opened yet\n- {string.Join("\n- ", closed.Values)}\n";
        // A document that she hasn't opened isn't missing. "real" = without these
        var real = facts.ToHashSet();
        facts.UnionWith(closed.Values.Select(id => id + "/"));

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
        if (Settings.Hints && facts.Any(f => f.StartsWith("IdentityRecord/")))
            state += "## About the identity record\n" +
                "- If it lists a differing name as the traveller's name or alias, the name discrepancy is CLEARED UP: don't deny for it.\n" +
                "- If the photo looked wrong, matching fingerprints and name CLEAR IT UP.\n" +
                "- If the fingerprints don't match the record, or the name isn't on it, deny.\n";
        if (Settings.Hints && searched)
            state += "## About the search photos\n" +
                "- Hidden items have a line of their own (something is taped to...). Inspect those against the contraband rule. If there is no such line, they carry nothing: go on checking the papers.\n";

        // Now make the list of what she may do. Only things that are possible at this moment.
        // Without a passport the game gives a visa slip to stamp. It says "for denial only", but the game takes both stamps.
        var canStamp = toStamp != null;
        var canInspect = env.canInspect();
        var actions = new List<string>();
        // A confiscated passport is replaced by a slip that can get both stamps
        var confiscated = toStamp?.idWithIndex.StartsWith("SeizureSlip") == true;
        if (canStamp) actions.AddRange(new[] { "approve", "deny" });
        actions.AddRange(closed.Keys);
        var toReread = Rereadable();
        if (toReread.Length > 0) actions.Add("reread_document");
        if (hasPassport && booth.filer != null && passport!.get_canConfiscate()) actions.Add("confiscate_passport");
        if (canStamp && hasPassport && !poisonUsed && env.findDeskItemWithId("Poison") != null && env.getNextPoisonDrag() != null)
            actions.Add("poison_passport");
        actions.AddRange(Buttons().Select(b => b.Name));
        // Items she can hand over: what this person gave her, and what she had already.
        var items = HandOver().Select(i => i.idWithIndex).ToList();
        // Stamped, but the papers are still here. She can look further, stamp a reason, or give everything back.
        var deciding = stamped && !handedBack && Papers().Any(p => IsTheirs(p) && CanGive(p));
        if (deciding) items.RemoveAll(i => Papers().Any(p => p.idWithIndex == i && IsTheirs(p)));  // return_documents does those
        var toReturn = items.Where(i => !before.Contains(i)).ToArray();
        var toGive = items.Except(toReturn).ToArray();
        Neuro.ReasonMissing = false;
        Neuro.ReasonReady = !reasoned && (canStamp || deciding) && env.getStampBar()?.TryCast<play.day.booth.StampBar>()?.reasonStampEnabled == true;
        if (deciding)
        {
            var needsReason = verdict == "DENIED" && Neuro.ReasonNeeded && !reasoned;
            // Only when there is something to find. Without that, the search for a reason would never end. If the denial was
            // wrong, nobody tells her: she gets the citation, like always.
            Neuro.ReasonMissing = needsReason && env.hasErrors();
            Plugin.Logger.LogInfo($"STAMPED {verdict} {stampedId}, needs a reason: {needsReason}, reason stamp there: {Neuro.ReasonReady}");
            var stamp = $"- {stampedId}: stamped {verdict}{(reasoned ? ", with a reason" : "")}. It is still on your desk.";
            // A new stamp, for example after she changed her mind: then she also hears again what is missing and how to go on
            if (!told.Contains(stamp)) told.RemoveWhere(l => l is ReasonThere or NoReason or Done);
            state += $"## You have stamped their papers\n{stamp}\n" + (!needsReason ? "" : (Neuro.ReasonReady ? ReasonThere : NoReason) + "\n");
            // She can change her mind, but only like this: with both stamps on it, the game counts it as denied
            if (verdict == "APPROVED") actions.Add("deny");
            actions.Add("return_documents");
        }
        // The game only takes an unstamped passport back when they asked for it, like the man with two passports
        var wantsBack = canStamp && !deciding && toStamp!.get_giveable().ToString() != "NO";
        if (wantsBack) actions.Add("return_documents");
        // The boss only wants his plaques on the wall, so everything else is her choice
        var canHang = Papers().Where(p => !Mover.IsPlaque(p) && !IsTheirs(p) && p.deskItem.get_canHangOnWall() && !p.deskItem.get_isHidden()).ToList();
        var toHang = canHang.Where(p => !IsOnWall(p)).Select(p => p.idWithIndex).ToArray();
        var toTake = canHang.Where(IsOnWall).Select(p => p.idWithIndex).ToArray();
        if (env.get_hasCarousel()) toHang = toTake = System.Array.Empty<string>();
        if (toHang.Length > 0) actions.Add("hang_up");
        if (toTake.Length > 0) actions.Add("take_down");
        // They have everything back, so they are about to leave. Don't ask for her own things in that moment.
        if (cameBack != 0 && toReturn.Length == 0 && !canStamp && Environment.TickCount64 - cameBack < Ms(12_000))
        {
            asking = true;
            quietSince = Environment.TickCount64;
            return;
        }
        if (toReturn.Length > 0) actions.Add("return_item");
        if (toGive.Length > 0) actions.Add("give");
        string Refused(string item) => refused.Contains(item) ? ". You gave it to them, but they handed it right back" : "";
        if (items.Count > 0)
            state += "## Items this person would take from you\n" +
                string.Concat(toReturn.Select(i => $"- {i}, which they gave you{Refused(i)}\n")) + string.Concat(toGive.Select(i =>
                    $"- {i}, which is yours{(origin.TryGetValue(i, out var day) ? $". You got it from somebody at your booth on day {day}" : "")}{Refused(i)}\n")) +
                // People without papers to stamp stay at the counter until they get something
                (canStamp || deciding ? "" : toReturn.Length > 0 ? "They wait at your booth until they have back what they gave you, and nobody else can come until they leave.\n"
                    : "They are waiting at your booth, and nobody else can come until they leave.\n") +
                (toReturn.Length > 0 && toGive.Length > 0 ? "They don't need your own things to leave. It is up to you whether you give those.\n" : "") +
                // Only after it went wrong once: then she knows it, like a player would
                (Story.EzicLesson is { } lesson && toGive.Any(i => i.StartsWith("Ezic")) ? $"- You remember from an earlier try: {lesson}\n" : "");
        // Facts she can compare. The name is what Neuro sees, the Command is what we do.
        var comparisons = new Dictionary<string, Command>();
        if (canInspect && (!stamped || deciding))
        {
            comparisons = Desk.Comparisons(env, real);
            foreach (var done in compared) comparisons.Remove(done);  // already done

            // With nothing to stamp, the only way on is to point out that the passport is
            // missing: the empty counter against the passport rule
            if (!canStamp && !hasPassport && !deciding)
            {
                var missing = comparisons.Where(c =>
                    (c.Value.First is "Booth/Counter" or "Rules/RuleNeedPassport") &&
                    (c.Value.Second is "Booth/Counter" or "Rules/RuleNeedPassport")).ToList();
                // If the passport isn't what is missing, this is a visitor who only wants to talk
                comparisons = missing.ToDictionary(c => c.Key, c => c.Value);
            }
            // A normal traveller: leave out the pointless checks.
            else comparisons = Desk.Useful(comparisons, facts, unusable,
                Papers().FirstOrDefault(p => p.def.id == "Passport")?.def.nation, Desk.Purposes(env, facts));
        }
        if (comparisons.Count > 0) actions.Add("inspect");
        // Always there, also when it can't be used yet: then Neuro.cs tells her to find the reason first
        if (Neuro.ReasonNeeded && !reasoned && (canStamp || deciding || comparisons.Count > 0)) actions.Add("stamp_reason");
        if (stamped && !deciding && actions.Count > 0) state += "## You have stamped their papers, but they are still here\n";
        if (actions.Count == 0) // nothing to do yet, look again in a while
        {
            asking = true;
            quietSince = now + 4000;
            return;
        }

        // Put the parts together: how to check + what she remembers + what is on the desk.
        // The first message about somebody has everything in it, also the rules. Otherwise those get lost between older
        // messages. After that she only gets what is new, and after every inspection the papers she compared.
        CompareRules();  // if somebody came before Brief() could do it
        var last = findings.LastOrDefault();
        var justCompared = last == null ? System.Array.Empty<string>()
            : new[] { last.First, last.Second }.Select(f => f.Split('/')[0]).Where(p => p is not ("Rules" or "Speech")).ToArray();
        // Which parts she gets completely, by their heading.
        bool Whole(string title)
        {
            var first = told.Add(title);  // false if she has had this part already
            // The first message about them. Not what they said: she has heard that just now.
            if (!introduced) return Settings.RepeatRules && !title.StartsWith("The conversation");
            // The rulebook page of their country can come later, because the country may only be known when the passport is open.
            return recap && justCompared.Any(title.StartsWith) || Settings.RepeatRules && first && title.StartsWith("Rules (page");
        }
        var advice = Settings.Hints ? HowTo : "";
        var news = OnlyNew(advice + Story.Text(), true) + OnlyNew(state, whole: Whole);
        // These parts mean that it is her turn, so they aren't silent and she can react right away. Not after a discrepancy:
        // then the person has just been questioned, and she can think about the answer.
        var loud = !introduced || !(recap && last!.Discrepancy) && new[] { "Rules in effect today", "You have stamped their papers",
            "Your inspections of this traveller" }.Any(title => news.Contains($"## {title}"));
        introduced = true;
        recap = false;
        state = advice + Story.Text() + state;
        if (!basicsTold && !Settings.Hints && comparisons.Count > 0)
        {
            basicsTold = true;
            Neuro.Tell(Basics, silent: true);
        }
        // The question itself. Every (a ? b : c) means: b if a is true, or else c.
        // First what is the same for everybody.
        var daily = "You are the border inspector. Check the traveller's papers, then pick your next action. " +
            (!Settings.Hints ? "" :
                "Check the papers against each other, today's date and the rules in effect today. " +
                (hasPassport ? "Read the expiration dates first. " : "") +
                (hasPassport && canStamp ? "Read everything, and approve only if nothing is wrong. " : "") +
                (canStamp && !foundDiscrepancy && canInspect ? "Deny only if you find a discrepancy: you are fined for wrong denials too. " : "") +
                (Story.Text() != "" || remarkable || maybeVisitor ? "People may ask favours of you or offer you something. " +
                    "Think about what you remember and what they say; whether you go along with it is your own choice. " : ""));
        // Then what is about this person.
        var personal =
            (canStamp && items.Except(refused).Any() ? $"This person would take something from you ({string.Join(", ", items.Except(refused))}). " +
                "If you want to give it, do that before you stamp. " : "") +
            (Settings.Hints && foundDiscrepancy && canStamp ? "You found a discrepancy: the ministry expects you to deny the traveller " +
                "unless it was cleared up, and fines you for mistakes. " : "") +
            (wantsBack ? "This person would also take their papers back without a stamp. " : "") +
            (deciding ? $"You have stamped their papers. {Done}. "
                : confiscated ? "The passport is in the drawer, so your stamp goes on the slip that replaces it. "
                : canStamp && !hasPassport ? "There is no passport, so your stamp goes on the visa slip. "
                : comparisons.Count > 0 && !hasPassport ? "There is no passport to stamp, so inspect what is missing. " : "") +
            (Settings.Hints && closed.Count > 0 ? $"You haven't opened these documents yet: {string.Join(", ", closed.Values)}. You can open the ones that you want to read. " : "");
        var query = daily + personal;
        // For when she may act freely: the same sentences, but only those she hasn't had yet.
        string NewSentences(string text, HashSet<string> heard) => string.Concat(text.Split(". ", StringSplitOptions.RemoveEmptyEntries)
            .Where(heard.Add).Select(s => s.TrimEnd(' ', '.') + ". "));
        if (again != "") (news, again, loud) = (again + news, "", true);
        news += NewSentences(daily, Settings.RepeatRules ? told : toldToday) + NewSentences(personal, told);
        Plugin.Logger.LogInfo($"ASK {string.Join(", ", actions)} (to stamp: {toStamp?.idWithIndex ?? "nothing"}, {comparisons.Count} inspections)\n{state}");
        askedAbout = Options(booth);  // WatchBooth compares with this
        pending = true;
        // For ChooseSecond
        pairs = comparisons.Values.ToList();
        lastState = Desk.Describe(env, new(), out transcript) + transcript;  // also the rules and what was said
        // Send it. The answer comes in through Decisions, some time later.
        Neuro.Ask(state, query, actions, toChoose: new()
        {
            ["return_item"] = new() { ["item"] = toReturn },
            ["give"] = new() { ["item"] = toGive },
            ["hang_up"] = new() { ["item"] = toHang },
            ["take_down"] = new() { ["item"] = toTake },
            ["reread_document"] = new() { ["document"] = toReread },
            ["inspect"] = new() { ["fact"] = pairs.SelectMany(p => new[] { p.First!, p.Second! }).Distinct().OrderBy(f => f).ToArray() }
        }, news: news, loud: loud);
    }

    // Asks what to do with the time bomb, if there is something to do. The guard explains it, and Neuro
    // has to remember what he said. Returns false if there is no bomb to work on.
    static bool AskAboutBomb(play.day.booth.Booth booth)
    {
        if (booth.autoFindPaper(Bomb.Paper) is not { } paper) return false;
        var side = Bomb.Side(paper);
        ticking = side == "closed" || side == "open" && Bomb.AnyWire(env!);
        if (!ticking) return false;
        var wires = Bomb.WireNames;
        var action = side == "open" ? "cut_wires" : "unscrew_bomb";
        var state = "# There is a ticking BOMB in your booth!\n" +
            (side == "open" ? $"The cover is open. You see four red wires. Each is connected to a numbered box on the outside. From left to right: {string.Join(", ", wires)}.\n"
                : "It has a cover with four screws.\n") +
            "## The conversation so far\n- " + string.Join("\n- ", said) + "\n" + Story.Lessons();
        Plugin.Logger.LogInfo($"ASK bomb {action}\n{state}");
        askedAbout = Options(booth);
        pending = true;
        Neuro.Ask(state, "Be quick, it can explode any moment! " + (side == "open" ? "In which order do you cut the wires?" : "Open the cover."),
            new() { action }, toChoose: new() { ["cut_wires"] = new[] { "first", "second", "third", "fourth" }.ToDictionary(n => n, _ => wires) });
        return true;
    }

    // Works on the bomb. Runs every frame until Bomb.cs is finished.
    static void Defuse(ref app.ent.Input current)
    {
        if (!input!.get_running() && bomb!.Step())
        {
            bomb = null;
            AskAgain();
            return;
        }
        StepInput(ref current);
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

    // The confiscation drawer opens over the part of the desk where passports are read, so the next one would fall into it
    // and count as confiscated. The game doesn't always close it again. Returns true if it is being closed now.
    internal static bool CloseDrawer()
    {
        if (!DrawerIsOpen())
        {
            drawerTries = 0;
            return false;
        }
        if (drawerTries++ >= 3) return false;  // it doesn't work, so go on
        input!.run(test.auto.Action.Click(0, env!.getFilerHandleCenter()));
        return true;
    }

    static int drawerTries;  // how often we clicked on it, and it was still open

    // There is no drawer before day 24. Small windows show it in another way.
    static bool DrawerIsOpen() => env!.get_booth().filer != null && !env.get_hasCarousel() && env.isFilerOpen();

    // The booth is empty, so she can call somebody. Returns true when it is time to do it. If she never answers, we do it
    // for her: the clock goes on. Without FreeActions she isn't asked, because that would be one more question per person.
    static bool MayCall()
    {
        if (mayCall || clicked || !Settings.FreeActions) return true;
        if (!askedToCall)
        {
            askedToCall = true;
            var action = dayOpened ? Neuro.CallNext : Neuro.StartDay;
            var news = dayOpened ? "Your booth is empty. Call the next person with call_next_traveller."
                : "You are ready to open your booth. Nobody comes before you use start_day.";
            Plugin.Logger.LogInfo($"ASK {action}");
            Neuro.Ask(news, "What do you do?", new() { action }, news: news, loud: true);
        }
        if (!Neuro.Ignores(20)) return false;
        Plugin.Logger.LogInfo("CALL she didn't, so we do");
        Neuro.Cancel();
        askedToCall = false;
        return mayCall = true;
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
                if (askedToCall)  // too late: the day is over, or somebody came by himself
                {
                    Neuro.Cancel();
                    askedToCall = false;
                }
                if (clicked) Plugin.Logger.LogInfo("CALL next traveller called");
                // Someone is here, such as a visitor before opening time. Or the last one of the day, when Neuro takes over from
                // the player: the time can be up while somebody still waits for an answer.
                else if (booth.autoIsWorking()) AskAgain();
                else if (booth.get_timeIsUp()) Plugin.Logger.LogInfo("CALL day is over, not calling");
                else return; // the last traveller is still leaving
                calling = false;
                return;
            }

            // Somebody who runs off leaves their passport here, and the game puts that in the drawer.
            if (!clicked && CloseDrawer())
            {
                StepInput(ref current);
                return;
            }

            // What the last visitor left here, such as a plaque or a note: look at it now, before new papers cover the desk
            if (!clicked && Papers().FirstOrDefault(p => !IsTheirs(p) && IsUnread(p)) is { } left)
            {
                askAfterReading = false;  // go on calling after it
                reader = new PaperReader(env, input, left.idWithIndex, aside: true);
                return;
            }

            if (!clicked && CanDecode)
            {
                Plugin.Logger.LogInfo("DECODE the Ezic papers");
                mover = new Decoder(env, input);  // go on calling after it
                decoded++;
                return;
            }

            if (!MayCall()) return;

            // Scroll the megaphone into view first if it is off screen
            var drag = env.getNextOuterBoothExposeDrag();
            // Drag the outside view, or click the megaphone. null! = "nothing, and that is fine here".
            if (drag != null) input.run(drag.toInputAction(0, null!));
            else if (env.hasButton("outer-booth"))
            {
                input.run(test.auto.Action.Click(0, env.getButtonCenter("outer-booth")));  // 0 = no delay
                clicked = dayOpened = true;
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
        giving = null;
        stamping = false;
        stampWith = null;
        player.steps.push(AutoStepTraveler.WaitForBoothWorking);  // first step: someone must be at the counter
        handDeadline = Environment.TickCount64 + 60_000;  // stuck if it takes more than a minute
        return player;
    }

    // Puts one stamp on stampedId. The auto-player moves the paper first and then takes out the stamps. A player does it the
    // other way around, which looks better: stamps out, paper under them, stamp, stamps away.
    static void AddStamp(AutoTraveler player, data.StampApprovalKind stamp)
    {
        // A paper that isn't open yet goes from the counter to the stamps at once. That is only possible in the old order.
        if (stampsStuck || env!.get_hasCarousel() || env.findDeskItemWithId(stampedId)?.get_isOnDesk() != true)
        {
            player.steps.push(AutoStepTraveler.StampSequence(stampedId, stamp));
            return;
        }
        (stamping, stampWith, uncovered) = (true, stamp, 0);  // Uncover() adds the steps
        handDeadline = Environment.TickCount64 + 30_000;
    }
    static bool stamping, stampsStuck;  // busy with that; it went wrong once, so don't try it again
    static data.StampApprovalKind? stampWith;  // the stamp that still waits for Uncover()
    static int uncovered;

    // The open stamps hang over the desk, so nothing can be moved out of the way then. So this moves away what lies on the
    // paper first, and adds the steps for the stamp after that. Returns true while it is busy.
    static bool Uncover()
    {
        if (stampWith == null) return false;
        if (env!.isBoothWaitingOnSomething()) return true;  // still moving
        var drag = env.findDeskItemWithId(stampedId) is { } item ? env.getDeskItemExposureDrag(item) : null;
        if (drag != null && uncovered++ < 5)
        {
            input!.run(drag.toInputAction(0, null!));
            return true;
        }
        var steps = hand!.steps;
        if (drag != null) steps.push(AutoStepTraveler.StampSequence(stampedId, stampWith));  // it is still covered
        else
        {
            steps.push(AutoStepTraveler.StampSequence_ToggleStampBar(true));
            steps.push(AutoStepTraveler.StampSequence_MoveDeskItemUnderStamp(stampedId, stampWith));
            steps.push(AutoStepTraveler.StampSequence_ClickStamp(stampWith));
            steps.push(AutoStepTraveler.StampSequence_ToggleStampBar(false));
        }
        stampWith = null;
        return false;
    }

    // Turns Neuro's decision into mouse actions.
    static void Begin(Command command)
    {
        var action = command.Name;
        var player = NewHand();
        if (action != "stamp_reason") Story.Did(action == "give" ? $"gave {command.First}" : action == "return_item" ? $"returned {command.First}" : action);  // remember it
        switch (action)
        {
            case "approve":
            case "deny":
                // The passport, or the visa slip if there is none. Only this one stamp: the game's own routine for
                // everything (StampAllPossible) also wants the reason stamp, which may not be there yet.
                var next = env!.getNextStampableDeskItem()?.idWithIndex ?? stampedId;
                reasoned &= next == stampedId;  // she may have stamped the reason first
                stampedId = next;
                stamped = true;
                handedBack = false;
                verdict = action == "approve" ? "APPROVED" : "DENIED";
                refused.Clear();  // this may change what they want
                AddStamp(player, action == "approve" ? data.StampApprovalKind.APPROVED : data.StampApprovalKind.DENIED);
                break; // the papers stay until she chooses return_documents
            case "stamp_reason":
                reasoned = justReasoned = true;
                if (!stamped) stampedId = env!.getNextStampableDeskItem()?.idWithIndex ?? stampedId;
                AddStamp(player, data.StampApprovalKind.REASONED);
                break;
            case "give":
            case "return_item":
                if (action == "return_item") cameBack = Environment.TickCount64;
                var filed = env!.get_booth().autoFindPaper(command.First)?.deskItem.get_isInFiler() == true;
                AddGive(player, command.First!);
                if (filed && !env.get_hasCarousel()) player.steps.push(AutoStepTraveler.ConfiscatePassport_ToggleFiler(false));  // close it again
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
        mover = null;
        AlsoOpen.Clear();
        shooter = null;
        bomb = null;
        asking = calling = pending = returning = alarm = briefing = askedToCall = mayCall = false;
        retryAt = 0;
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

// When a bomb destroys the booth, the game goes to the title screen with a flash. The day is lost then.
[HarmonyPatch(typeof(Game), "applyTransition")]
static class BlownUpPatch
{
    static void Prefix(play.GameTransitionKind __0)
    {
        if (__0?.getTag() == "FLASH_TO_TITLE") Auto.BlownUp();
    }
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

// The auto-player puts every stamp in the middle of the visa. Then the reason stamp covers the DENIED stamp. So for the
// reason stamp we work out ourselves where to drag the passport: that one goes lower, and a bit more to the left.
[HarmonyPatch(typeof(AutoEnv), "getDeskItemDragUnderStamp")]
static class ReasonStampPatch
{
    const double Left = 50, Down = 69;  // where the middle of the stamp goes on the passport. The middle of the visa is 65, 39.
    const double Low = 5;  // the ink comes out this far above the bottom of the stamp

    static bool Prefix(AutoEnv __instance, play.day.booth.DeskItem __0, data.StampApprovalKind __1, ref DeskItemDrag __result)
    {
        // Only on something as big as a passport. There is no room for two stamps on a slip.
        var size = __0.autoGetSizeForPlacement(data.DeskItemPlacement.INNER);
        if (__1.ToString() != "REASONED" || size.y < 120 || !__0.get_isOnDesk()) return true;
        if (__instance.getStampBar()?.TryCast<play.day.booth.StampBar>()?.autoGetOpenStampRect(__1) is not { } stamp) return true;
        var target = new app.vis.PointData(stamp.x + stamp.w / 2 - Left + size.x / 2, stamp.y + stamp.h - Low - Down + size.y / 2);
        var now = __0.autoUnclippedCenter();
        // null = it lies in the right place
        __result = System.Math.Abs(now.x - target.x) < 3 && System.Math.Abs(now.y - target.y) < 3 ? null!
            : __instance.getDeskItemExposureDrag(__0) ?? DeskItemDrag.drag(__0, data.DeskItemPlacement.INNER, target);
        return false;
    }

    // While the stamps are out, they cover the top of the papers. So the mouse holds the paper lower.
    static void Postfix(AutoEnv __instance, play.day.booth.DeskItem __0, ref DeskItemDrag __result)
    {
        if (__result == null || __instance.get_hasCarousel() || __instance.getStampBar()?.TryCast<play.day.booth.StampBar>()?.get_open() != true) return;
        var (now, size) = (__0.autoUnclippedCenter(), __0.autoGetSizeForPlacement(data.DeskItemPlacement.INNER));
        var hold = new app.vis.PointData(now.x, now.y + size.y / 3);
        __result.p1 = new app.vis.PointData(__result.p1.x - __result.p0.x + hold.x, __result.p1.y - __result.p0.y + hold.y);
        __result.p0 = hold;
    }
}

// The auto-player puts the poison at the top left of the desk, and then the passport next to it. Our passport lies at the
// left already, so its top would be under the poison. To reach it, the auto-player would take the poison away again, over
// and over. So the passport goes to its place first.
[HarmonyPatch(typeof(AutoEnv), "getNextPoisonDrag")]
static class PoisonPatch
{
    const int PoisonWidth = 90;  // the room that the auto-player leaves for the poison

    static void Postfix(AutoEnv __instance, ref DeskItemDrag __result)
    {
        // null = there is no powder left, or nothing to put it on
        if (__result == null || __instance.get_hasCarousel() || __instance.findDeskItemWithId("Passport") is not { } passport) return;
        var (booth, desk, space) = (__instance.layout.booth, __instance.layout.desk, __instance.kDeskItemSpacing);
        var place = new app.vis.PointData(desk.x + space + PoisonWidth + space, booth.y + desk.y + space);
        __result = __instance.getDeskItemMoveToInnerDrag(passport, place, null!) ?? __result;  // null = it is there already
    }
}

// An item that they handed right back isn't given again
[HarmonyPatch(typeof(AutoTraveler), "runStep", new[] { typeof(AutoStepTraveler) })]
static class GiveOncePatch
{
    static bool Prefix(AutoStepTraveler __0) => !Auto.CameRightBack(__0);  // false = skip this step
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
