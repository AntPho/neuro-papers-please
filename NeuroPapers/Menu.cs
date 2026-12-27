// THE MENUS: everything outside the booth.
//

using app.ent;  // Ent: anything the game draws on the screen
using play.screen;  // the different screens
using play.ui;  // Button

// Gets from the title screen into the booth: story, latest save, continue, walk to work.
// The title and load screens are only handled at launch and when Neuro gets control back (see
// Auto.Switch), so you can still use the menus yourself later. The newspaper and the evening (see Night) are handled every day.
static class Menu
{
    // Times in milliseconds: 1000 = one second.
    const int Steady = 150;      // a button must stay in place this long before it is clicked
    const int ReadNews = 6000;   // time to show the newspaper
    const int ReadPage = 2500;   // time to read a page of the ending once its text is complete...
    const int ReadLetter = 25;   // ...and this much more for every letter
    const int AfterClick = 1500; // click again if the same button is still there after this

    // launching: still on the way to the first day. ended: the story is over (already logged).
    static bool launching = true, ended;
    static string target = "";  // the button we want to click
    static double x, y;  // where it was the last time we looked
    static long steadySince, nextLook, retryAt;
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
            Log("skip the title animation");
            nextLook = now + 300;
            return Click(view);
        }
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
        // Not steady for long enough, or clicked just now.
        if (now - steadySince < (name == "walk-to-work" ? Auto.Ms(ReadNews) : Steady) || now < retryAt) return null;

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

        // An old save list can be wide: drag the latest one towards the middle
        var (mx, my) = (view.x + view.w / 2, view.y + view.h / 2);
        Log($"scroll to {name}");
        return test.auto.Action.Drag(0, new app.vis.PointData(mx, my), new app.vis.PointData(
            mx + System.Math.Clamp(mx - cx, -view.w * 0.4, view.w * 0.4),  // Clamp: not further than 40% of the screen
            my + System.Math.Clamp(my - cy, -view.h * 0.4, view.h * 0.4)), null!);
    }

    static int page = -1;  // the page of the ending we are on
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
            if (what == "ends" && page == 0) Auto.StoryEnded(text);
            pageUntil = now + Auto.Ms(ReadPage + ReadLetter * text.Length);
        }
        if (now < pageUntil) return null;
        pageUntil = now + AfterClick;  // click again if it didn't react
        return Click(next.worldRect());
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
        target = "";  // look at the buttons again
    }

    // True once for every new day in the booth
    public static bool DayStarted(Game game)
    {
        var screen = game.gameScreen?.TryCast<DayScreen>();  // null if this isn't the booth
        if (screen == null) day = IntPtr.Zero; // the next day's screen may get the same address
        if (screen == null || screen.Pointer == day) return false;
        day = screen.Pointer;
        launching = ended = false;
        Night.Reset();
        page = -1;
        return true;
    }

    // Whether we are in the booth now.
    public static bool InDay(Game game) => game.gameScreen?.TryCast<DayScreen>() != null;

    // Which button to click on this screen, and a name for it. ("", null) = none.
    static (string, Button?) Choose(GameScreen screen)
    {
        if (screen.TryCast<NewsScreen>() != null) return ("walk-to-work", Find(screen, "walk-to-work"));  // the newspaper
        if (screen.TryCast<EndScreen>() != null)
        {
            if (!ReadAll(screen.Cast<EndScreen>().intro)) return ("", null);  // the ending is still being shown
            if (!ended) Log("the story ended, choose yourself what to do next");
            ended = true;
        }
        if (!launching) return ("", null);  // later the menus are for the player
        if (screen.TryCast<TitleScreen>() != null) return ("story", Find(screen, "story"));

        var load = screen.TryCast<LoadScreen>();
        // Never touch anything while saves are being deleted
        if (load == null || load.mode.ToString() != "NORMAL" || Find(load, "delete") != null) return ("", null);
        var go = Find(load, "continue");
        if (go != null) return ("continue", go);
        if (Find(load, "cancel") != null) return ("", null); // some other question is open

        // For testing: NEURO_TEST_DAY=9 loads the save of day 9 instead of the latest one
        var testDay = Environment.GetEnvironmentVariable("NEURO_TEST_DAY");
        Button? fresh = null;  // the button for a new game
        var saves = 0;
        // Look through the saves for the right one.
        for (var i = 0; i < load.loadButtons.length; i++)
        {
            var save = load.loadButtons.__get(i)?.TryCast<LoadButton>();
            if (save?.saveNode?.header?.id == "NEW") fresh = save.button;
            else saves++;
            if (save?.saveNode is { header: not null } node &&
                (testDay == null ? node.latest : $"{node.header.day}" == testDay))
                return ($"latest save (day {node.header.day}, {node.header.id})", save.button);
        }
        // No save at all: start a new story. If there are saves, that is for the player to do.
        return fresh != null && saves == 0 && testDay == null ? ("new game", fresh) : ("", null);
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
