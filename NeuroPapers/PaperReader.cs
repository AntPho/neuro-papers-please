// TURNING PAGES: looks at all sides of a note or photo.
//

using test.auto;

// Puts an item on the desk and looks at every side of it: opens a note, or turns the photo of a
// search over to check the traveller's back.
class PaperReader
{
    readonly int look; // time for each page, so viewers can see it too

    readonly AutoEnv env;
    readonly AutoInput input;
    readonly long deadline = Environment.TickCount64 + Auto.Ms(30_000);  // give up after 30 seconds
    readonly HashSet<int> seen = new();  // pages we have already looked at
    int page = -1;  // the page we are on, -1 = not started
    long lookUntil;  // stay on this page until then

    // Which item this is. Others can read it, but not change it.
    public string Id { get; }

    // "Constructor": runs when Auto.cs writes new PaperReader(...).
    public PaperReader(AutoEnv env, AutoInput input, string id, int look = 1500) =>
        (this.env, this.input, Id, this.look) = (env, input, id, look);

    // Whether there is another page to look at
    public static bool HasMore(AutoEnv env, play.day.booth.Paper paper) => !string.IsNullOrEmpty(NextLink(env, paper));

    // The game's name for the link to the next page, or nothing if this is the last one.
    static string? NextLink(AutoEnv env, play.day.booth.Paper paper) =>
        new play.day.PaperNav(env.get_booth().get_boothEnv(), paper.def, paper.idWithIndex).autoGetNavLink(paper.pageIndex, true);

    // Call when the fake mouse is idle. Returns true when finished.
    public bool Step()
    {
        var now = Environment.TickCount64;
        if (!env.hasBooth()) return true;
        if (now > deadline)
        {
            Plugin.Logger.LogWarning($"READ {Id}: couldn't see everything");
            return true;
        }
        if (now < lookUntil || env.isBoothWaitingOnSomething()) return false;  // give people time to read

        var paper = env.get_booth().autoFindPaper(Id);
        if (paper == null) return true; // gone again
        // The page has changed since last time.
        if (paper.pageIndex != page)
        {
            if (page >= 0) Plugin.Logger.LogInfo($"READ {Id}: turned to page {paper.pageIndex}");
            page = paper.pageIndex;
            if (!seen.Add(page)) return true; // back where we started
            if (seen.Count > 1) lookUntil = now + Auto.Ms(look);
            return false;
        }
        // Turn to the next page, by clicking or dragging like a player would.
        var link = NextLink(env, paper);
        if (string.IsNullOrEmpty(link)) return true;
        var drag = env.getNextFollowLinkDrag(Id, link);
        if (drag == null) return false;
        input.run(drag.toInputAction(0, null!));
        if (drag.get_hasMovement()) lookUntil = now + Auto.Ms(look); // it was put on the desk: look at this side first
        return false;
    }
}
