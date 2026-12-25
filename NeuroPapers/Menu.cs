using app.ent;
using play.screen;
using play.ui;

// Gets from the title screen into the booth: story, latest save, continue, walk to work.
// The title and load screens are only handled once, at launch, so you can still use the menus
// yourself later. The newspaper and the evening (see Night) are handled every day.
static class Menu
{
    const int Steady = 150;      // a button must stay in place this long before it is clicked
    const int ReadNews = 1500;   // time to show the newspaper
    const int AfterClick = 1500; // click again if the same button is still there after this

    static bool launching = true, ended;
    static string target = "";
    static double x, y;
    static long steadySince, nextLook, retryAt;
    static int tries;
    static IntPtr day;

    // What to do now. Null if there is nothing to click.
    public static test.auto.Action? Next(Game game, app.vis.Rect view)
    {
        var now = Environment.TickCount64;
        if (now < nextLook) return null;
        nextLook = now + 50;

        var screen = game.gameScreen;
        if (screen == null) return null;
        if (screen.TryCast<NightScreen>() is { } night) return Night.Next(night);

        // Any click skips the title animation
        if (launching && screen.TryCast<TitleScreen>() is { rising: true, skipped: false })
        {
            Log("skip the title animation");
            nextLook = now + 300;
            return test.auto.Action.Click(0, new app.vis.PointData(view.x + view.w / 2, view.y + view.h / 2));
        }
        var (name, button) = Choose(screen);
        if (button == null) { target = ""; return null; }

        // Wait until the screen has finished moving
        var rect = button.worldRect();
        var (cx, cy) = (rect.x + rect.w / 2, rect.y + rect.h / 2);
        if (name != target || System.Math.Abs(cx - x) > 1 || System.Math.Abs(cy - y) > 1)
        {
            if (name != target) (tries, retryAt) = (0, 0);
            (target, x, y, steadySince) = (name, cx, cy, now);
            return null;
        }
        if (now - steadySince < (name == "walk-to-work" ? ReadNews : Steady) || now < retryAt) return null;

        if (++tries > 8)
        {
            if (tries == 9) Plugin.Logger.LogWarning($"MENU '{name}' doesn't react, please click it yourself");
            return null;
        }
        retryAt = now + AfterClick;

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
            mx + System.Math.Clamp(mx - cx, -view.w * 0.4, view.w * 0.4),
            my + System.Math.Clamp(my - cy, -view.h * 0.4, view.h * 0.4)), null!);
    }

    static void Log(string text) =>
        Plugin.Logger.LogInfo($"MENU {text} ({UnityEngine.Time.realtimeSinceStartup:0.0} s after launch)");

    // True once for every new day in the booth
    public static bool DayStarted(Game game)
    {
        var screen = game.gameScreen?.TryCast<DayScreen>();
        if (screen == null) day = IntPtr.Zero; // the next day's screen may get the same address
        if (screen == null || screen.Pointer == day) return false;
        day = screen.Pointer;
        launching = ended = false;
        return true;
    }

    public static bool InDay(Game game) => game.gameScreen?.TryCast<DayScreen>() != null;

    static (string, Button?) Choose(GameScreen screen)
    {
        if (screen.TryCast<NewsScreen>() != null) return ("walk-to-work", Find(screen, "walk-to-work"));
        if (screen.TryCast<EndScreen>() != null)
        {
            if (!ended) Log("the story ended, choose yourself what to do next");
            ended = true;
        }
        if (!launching) return ("", null);
        if (screen.TryCast<TitleScreen>() != null) return ("story", Find(screen, "story"));

        var load = screen.TryCast<LoadScreen>();
        // Never touch anything while saves are being deleted
        if (load == null || load.mode.ToString() != "NORMAL" || Find(load, "delete") != null) return ("", null);
        var go = Find(load, "continue");
        if (go != null) return ("continue", go);
        if (Find(load, "cancel") != null) return ("", null); // some other question is open

        for (var i = 0; i < load.loadButtons.length; i++)
        {
            var save = load.loadButtons.__get(i)?.TryCast<LoadButton>();
            if (save?.saveNode is { latest: true, header: not null } node)
                return ($"latest save (day {node.header.day}, {node.header.id})", save.button);
        }
        return ("", null); // no save yet: leave starting a new story to the player
    }

    // A button that can be seen and clicked. The game's own lookup also finds hidden ones.
    public static Button? Find(Ent parent, string id)
    {
        for (var i = 0; i < parent.children.length; i++)
        {
            var child = parent.children.__get(i)?.TryCast<Ent>();
            if (child == null || !child.get_active()) continue;
            var button = child.TryCast<Button>();
            if (button != null && button.id == id && button.buttonVisible && button.get_enabled()) return button;
            if (Find(child, id) is { } found) return found;
        }
        return null;
    }
}
