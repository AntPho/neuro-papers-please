// THE MENUS: everything outside the booth.
//

using HarmonyLib;  // changes the game while it runs
using app.ent;  // Ent: anything the game draws on the screen
using play.save;  // SaveNode: one save in the list
using play.screen;  // the different screens
using play.ui;  // Button

// Gets from the title screen into the booth: story, latest save, continue, walk to work.
// The title and load screens are only handled at launch, when Neuro gets control back (see Auto.Switch) and when she has lost,
// so you can still use the menus yourself later. The newspaper and the evening (see Night) are handled every day.
static class Menu
{
    // Times in milliseconds: 1000 = one second.
    const int Steady = 150;      // a button must stay in place this long before it is clicked
    const int ReadNews = 6000;   // time to show the newspaper, and the statistics after an ending
    const int ReadPage = 2500;   // time to read a page of the ending once its text is complete...
    const int ReadLetter = 25;   // ...and this much more for every letter
    const int AfterClick = 1500; // click again if the same button is still there after this

    // These endings are no defeat, but the end of the story. (help-few-ezic is one, but the last day can't change it.)
    static readonly string[] Finished = { "escape", "flee", "help-ezic-hold-fire", "ignore-ezic", "help-few-ezic" };
    // These come when there wasn't enough money.
    static readonly string[] Broke = { "in-debt", "family-dead" };
    // These come at the start of a day, for something she did before it. Playing only that day again would end the same way.
    static readonly string[] Earlier = { "arrested-boss-buddy", "caught-with-ezic-money", "stuff-on-walls" };

    // launching: on the way to a day. ended: the story is over, and that has been handled.
    static bool launching = true, ended;
    public static int Today { get; private set; }  // the number of the day we are in
    static string? saveId;  // the save that this day started from
    static int back = -1;  // she has lost: how many days to go back from there. -1 = she hasn't
    static (int Day, int Times) lost;  // the last day that ended the story, and how often in a row
    // How much slower the clock of the shift goes after she has lost because of money, so she can earn more: 0.1 = 10%.
    // Until she gets past that day, also when the game is closed in between.
    public static double ExtraTime => 0.1 * System.Math.Min(3, Story.Broke?.Times ?? 0);
    static string target = "";  // the button we want to click
    static double x, y;  // where it was the last time we looked
    static long steadySince, nextLook, retryAt;
    static long titleSince;  // when the title animation started, 0 = it isn't running
    static int tries;  // how often we have clicked it
    static IntPtr day;  // the day we are in, by its address in memory

    // What to do now. Null if there is nothing to click.
    // view = the part of the screen that can be seen.
    public static test.auto.Action? Next(Game game, app.vis.Rect view)
    {
        var now = Environment.TickCount64;
        if (now < nextLook) return null;  // look 20 times per second at most
        nextLook = now + 50;

        var screen = game.gameScreen;
        if (screen == null) return null;
        if (screen.TryCast<NightScreen>() is { } night) return Night.Next(night);  // the evening has its own file

        if (screen.TryCast<EndScreen>() is { intro: { } story } && ReadPages(screen, story, now, "ends") is { } turn) return turn;
        // A new game starts with pages like that too
        if (screen.TryCast<IntroScreen>() is { intro: { } start }) return ReadPages(screen, start, now, "begins");

        // Any click skips the title animation
        if (launching && screen.TryCast<TitleScreen>() is { rising: true, skipped: false })
        {
            if (titleSince == 0) titleSince = now;
            if (now - titleSince < MenuWait) return null;
            titleSince = 0;
            Log("skip the title animation");
            nextLook = now + 300;
            return Click(view);
        }
        if (screen.TryCast<NewsScreen>() is { } paper) TellNews(paper);

        // Which button is next on this screen?
        var (name, button) = Choose(screen);
        if (button == null) { target = ""; return null; }

        // Wait until the screen has finished moving
        var rect = button.worldRect();
        var (cx, cy) = (rect.x + rect.w / 2, rect.y + rect.h / 2);  // its middle
        if (name != target || System.Math.Abs(cx - x) > 1 || System.Math.Abs(cy - y) > 1)
        {
            if (name != target) (tries, retryAt) = (0, 0);  // another button: count from zero
            (target, x, y, steadySince) = (name, cx, cy, now);
            return null;
        }
        // Not steady for long enough, or clicked just now. A button that still has to be scrolled to needs no extra time.
        var wait = name is "walk-to-work" or "main-menu" ? Auto.Ms(ReadNews) : view.containsXY(cx, cy) ? System.Math.Max(Steady, MenuWait) : Steady;
        if (now - steadySince < wait || now < retryAt) return null;

        // Clicked 8 times and nothing happens: stop, and say so once.
        if (++tries > 8)
        {
            if (tries == 9) Plugin.Logger.LogWarning($"MENU '{name}' doesn't react, please click it yourself");
            return null;
        }
        retryAt = now + AfterClick;

        // The button is in view: click it.
        if (view.containsXY(cx, cy))
        {
            Log($"click {name}");
            return test.auto.Action.Click(0, new app.vis.PointData(cx, cy));
        }
        if (screen.TryCast<LoadScreen>() == null) { tries--; retryAt = 0; return null; } // still sliding in

        // An old save list can be wide: drag the right one towards the middle
        var (mx, my) = (view.x + view.w / 2, view.y + view.h / 2);
        Log($"scroll to {name}");
        return test.auto.Action.Drag(0, new app.vis.PointData(mx, my), new app.vis.PointData(
            mx + System.Math.Clamp(mx - cx, -view.w * 0.4, view.w * 0.4),  // Clamp: not further than 40% of the screen
            my + System.Math.Clamp(my - cy, -view.h * 0.4, view.h * 0.4)), null!);
    }

    static long MenuWait => Auto.Ms(Settings.MenuSeconds * 1000);

    static int page = -1;  // the page of the ending we are on
    static string ending = "";  // the text of all pages so far
    static long pageUntil;  // turn it at this time, 0 = the text isn't complete yet

    // After the last page the number goes up once more, and the statistics appear.
    static bool ReadAll(Intro? story) => story == null || story.pageIndex >= story.pages.length;

    // The start and the end of the story: pictures with text, which appears letter by letter. Reads every page and clicks "next".
    // what = "begins" or "ends"
    static test.auto.Action? ReadPages(GameScreen screen, Intro story, long now, string what)
    {
        var next = story.nexButton;
        if (ReadAll(story)) return null;
        // The button is hidden while a page turns.
        if (next == null || Find(screen, next.id)?.Pointer != next.Pointer) return null;
        if (story.pageIndex != page)
        {
            page = story.pageIndex;
            pageUntil = 0;
        }
        if (!story.textField.isFullyRevealed()) return null;
        if (pageUntil == 0)
        {
            var text = story.textField.get_text().Replace("<br>", " ").Replace("\n", " ").Trim();
            Log($"the story {what}, page {page + 1}: {text}");
            // Only the first page says that this is the story
            if (text != "") Neuro.Tell(page == 0 ? $"The story {what}: {text}" : text, silent: what == "begins");
            ending = page == 0 ? text : $"{ending} {text}";
            pageUntil = now + Auto.Ms(ReadPage + ReadLetter * text.Length);
        }
        if (now < pageUntil) return null;
        pageUntil = now + AfterClick;  // click again if it didn't react
        return Click(next.worldRect());
    }

    static IntPtr newspaper;  // the one she has heard already, by its address in memory

    // Tells Neuro what is in the newspaper, as soon as it is on the screen.
    static void TellNews(NewsScreen screen)
    {
        if (screen.Pointer == newspaper) return;
        newspaper = screen.Pointer;
        var articles = screen.day?.news?.articles;
        if (articles == null) return;
        // A headline and the line below it. Some don't fit on the page, so only what is printed.
        var lines = Enumerable.Range(0, articles.length).Select(i => articles.__get(i)?.TryCast<data.NewsArticle>())
            .Select(a => string.Join(" / ", new[] { a?.title, a?.sub }.Where(t => !string.IsNullOrWhiteSpace(t) && NewspaperPatches.Printed.Contains(t!))))
            .Where(l => l != "").ToList();
        if (lines.Count == 0) return;
        var message = "You read the newspaper before work. It says:" + string.Concat(lines.Select(l => $"\n- {l}"));
        Log(message);
        Neuro.Tell(message, silent: true);
    }

    // A click in the middle of a rectangle. 0 = no delay.
    public static test.auto.Action Click(app.vis.Rect rect) =>
        test.auto.Action.Click(0, new app.vis.PointData(rect.x + rect.w / 2, rect.y + rect.h / 2));

    // Writes a line in the log, with the time since the game was started.
    static void Log(string text) =>
        Plugin.Logger.LogInfo($"MENU {text} ({UnityEngine.Time.realtimeSinceStartup:0.0} s after launch)");

    // Neuro gets control in a menu: find the way to the booth from here.
    public static void Launch()
    {
        launching = true;
        titleSince = 0;
        target = "";  // look at the buttons again
    }

    // She has lost, so go back and play again. Returns the day where she starts.
    // end = the game's name for the ending, or empty if a bomb destroyed the booth.
    public static int PlayAgain(string end)
    {
        back = 0;
        if (end != "")
        {
            // Some days can't be won any more, for example without money. So go back one day further every time that the
            // story ends on the same day again.
            lost = (Today, lost.Day == Today ? lost.Times + 1 : 1);
            back = System.Math.Clamp(lost.Times - 1 + (Earlier.Contains(end) ? 1 : 0), 0, System.Math.Max(0, Today - 1));
            var old = Story.Broke;
            if (Broke.Contains(end)) Story.Broke = new(System.Math.Max(Today, old?.Day ?? 0), (old?.Times ?? 0) + 1, System.Math.Min(Today - back, old?.From ?? Today));
            else if (old != null) Story.Broke = old with { From = System.Math.Min(Today - back, old.From) };
        }
        Launch();
        return Today - back;
    }

    // True once for every new day in the booth
    public static bool DayStarted(Game game)
    {
        var screen = game.gameScreen?.TryCast<DayScreen>();  // null if this isn't the booth
        if (screen == null) day = IntPtr.Zero; // the next day's screen may get the same address
        if (screen == null || screen.Pointer == day) return false;
        day = screen.Pointer;
        launching = ended = false;
        back = -1;
        (Today, saveId) = (screen.day.id, screen.day.get_storyState()?.saveId);
        if (Today > lost.Day) lost = default;  // she got past it
        // The same here. Or this is another story: an older save, or a new game.
        if (Story.Broke is { } broke && (Today > broke.Day || Today < broke.From)) Story.Broke = null;
        Log($"day {Today}, save {saveId}");
        Night.Reset();
        page = -1;
        target = "";  // the next newspaper has the same button again: don't add up the clicks of all days
        newspaper = IntPtr.Zero;  // and it may get the same address
        return true;
    }

    // Whether we are in the booth now.
    public static bool InDay(Game game) => game.gameScreen?.TryCast<DayScreen>() != null;

    // Which button to click on this screen, and a name for it. ("", null) = none.
    static (string, Button?) Choose(GameScreen screen)
    {
        if (screen.TryCast<NewsScreen>() != null) return ("walk-to-work", Find(screen, "walk-to-work"));  // the newspaper
        if (screen.TryCast<EndScreen>() is { } end)
        {
            if (!ReadAll(end.intro)) return ("", null);  // the ending is still being shown
            var finished = Finished.Contains(end.endId);
            if (!ended)
            {
                ended = true;
                if (finished) Log("the story ended, choose yourself what to do next");
                else Auto.Lost(ending, end.endId);
            }
            return finished || !launching ? ("", null) : ("main-menu", Find(end, end.mainMenuButton?.id ?? ""));
        }
        if (!launching) return ("", null);  // later the menus are for the player
        if (screen.TryCast<TitleScreen>() != null) return ("story", Find(screen, "story"));

        var load = screen.TryCast<LoadScreen>();
        // Never touch anything while saves are being deleted
        if (load == null || load.mode.ToString() != "NORMAL" || Find(load, "delete") != null) return ("", null);
        var go = Find(load, "continue");
        if (go != null) return ("continue", go);
        if (Find(load, "cancel") != null) return ("", null); // some other question is open

        // For testing: NEURO_TEST_DAY=9 loads the save of day 9 instead of the latest one, until she loses. 1 starts a new story.
        var testDay = back >= 0 ? null : Environment.GetEnvironmentVariable("NEURO_TEST_DAY");
        var saves = Enumerable.Range(0, load.loadButtons.length).Select(i => load.loadButtons.__get(i)?.TryCast<LoadButton>())
            .Where(b => b?.saveNode?.header != null).Select(b => b!).ToList();
        var fresh = saves.FirstOrDefault(b => b.saveNode.header.id == "NEW");  // the button for a new game
        if (fresh != null) saves.Remove(fresh);
        if (fresh != null && testDay == "1") return ("new game", fresh.button);
        // The day that she lost, or some days before it. Every save hangs on the one of the day before.
        var again = back < 0 ? null : saves.FirstOrDefault(b => b.saveNode.header.id == saveId)?.saveNode;
        for (var i = 0; i < back && again?.parent?.header is { id: not "NEW" }; i++) again = again.parent;
        // Look through the saves for the right one. Usually that is the latest.
        if (saves.FirstOrDefault(b => again != null ? b.saveNode.header.id == again.header.id
            : testDay != null ? $"{b.saveNode.header.day}" == testDay : b.saveNode.latest) is { } save)
            return ($"{(again == null ? "latest save" : "save to play again")} (day {save.saveNode.header.day}, {save.saveNode.header.id})", save.button);
        // No save at all: start a new story. If there are saves, that is for the player to do.
        return fresh != null && saves.Count == 0 && testDay == null ? ("new game", fresh.button) : ("", null);
    }

    // A button that can be seen and clicked. The game's own lookup also finds hidden ones.
    // A screen is a tree: things with other things inside. So this function also calls itself, to look
    // inside everything it finds.
    // parent = where to look, id = the game's name for the button.
    public static Button? Find(Ent parent, string id)
    {
        for (var i = 0; i < parent.children.length; i++)
        {
            var child = parent.children.__get(i)?.TryCast<Ent>();
            if (child == null || !child.get_active()) continue;
            var button = child.TryCast<Button>();
            if (button != null && button.id == id && button.buttonVisible && button.get_enabled()) return button;  // found it
            if (Find(child, id) is { } found) return found;  // or somewhere inside this one
        }
        return null;
    }
}

// The game makes one picture of the newspaper. These patches remember the texts that it puts on there.
[HarmonyPatch]
static class NewspaperPatches
{
    internal static readonly HashSet<string> Printed = new();
    static bool printing;

    [HarmonyPrefix, HarmonyPatch(typeof(play.day.DayNewsImage), "make")]
    static void Start()
    {
        printing = true;
        Printed.Clear();
    }

    [HarmonyFinalizer, HarmonyPatch(typeof(play.day.DayNewsImage), "make")]
    static void Stop() => printing = false;

    [HarmonyPostfix, HarmonyPatch(typeof(app.vis.Visual), "renderToImage")]
    static void Print(app.vis.Visual __instance)
    {
        if (printing && __instance.TryCast<app.vis.Text>()?.text is { } text) Printed.Add(text);
    }
}
