// OPENING PAPERS: puts a paper on the desk and looks at all its pages.
//

using test.auto;

// Opens one paper in the middle of the desk, like a player would, and turns its pages. Neuro gets
// the text of a page at the moment it is open on screen, not before.
class PaperReader
{
    readonly int look; // time for each page, so viewers can see it too

    readonly AutoEnv env;
    readonly AutoInput input;
    long deadline = Environment.TickCount64 + Auto.Ms(30_000);  // give up after 30 seconds without a new page
    readonly HashSet<int> seen = new();  // pages we have already looked at
    int page = -1;  // the page we are on, -1 = not started
    long lookUntil;  // stay on this page until then
    int tidied, dragged;  // how often we moved other papers away, and this one to the middle
    int uncovered;  // how many of these drags took something away that lay on top of it
    bool allSides;  // it has more sides than those with text, such as a photo: look at every one

    readonly bool aside;  // leave the traveller's other papers on the desk, instead of putting them away first
    // Where on the desk: 0 = left, 1 = right
    public double Place { get; init; } = 0.5;
    public double Height { get; init; } = 0.5;  // 0 = top, 1 = bottom
    // The part of the desk that Place is about, in the game's pixels from the left. The whole desk is 392 wide.
    public double From { get; init; }
    public double To { get; init; } = 392;

    // The page it should be open on at the end, such as "criminals". Empty = doesn't matter
    public string EndOn { get; init; } = "";
    // Where it should lie at the end, in pixels from the left of the desk. Turning pages can move it. -1 = doesn't matter
    public double EndAt { get; init; } = -1;
    bool moved;  // it has been put there

    // Which item this is. Others can read it, but not change it.
    public string Id { get; }
    // Whether it could be put on the desk
    public bool Opened { get; private set; }
    // Whether it had more than one page
    public bool Turned => seen.Count > 1;

    // "Constructor": runs when Auto.cs writes new PaperReader(...).
    public PaperReader(AutoEnv env, AutoInput input, string id, int look = 1500, bool aside = false) =>
        (this.env, this.input, Id, this.look, this.aside) = (env, input, id, look, aside);

    // Whether there is another page to look at
    public static bool HasMore(AutoEnv env, play.day.booth.Paper paper) => !string.IsNullOrEmpty(NextLink(env, paper));

    // The game's name for the link to the next page, or nothing if this is the last one.
    static string? NextLink(AutoEnv env, play.day.booth.Paper paper) =>
        new play.day.PaperNav(env.get_booth().get_boothEnv(), paper.def, paper.idWithIndex).autoGetNavLink(paper.pageIndex, true);

    // How long this page stays open. A note is put away after this, so people who are watching get time to read it.
    int LookTime(play.day.booth.Paper paper) => Auto.IsTheirs(paper) || Id is "Rules" or "Bulletin" ? look
        : System.Math.Max(look, 25 * Desk.Pages(env, paper).Where(p => p.Page == page).Sum(p => p.Text.Length));  // 25 ms per letter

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
        if (now < lookUntil) return false;  // give people time to read

        var paper = env.get_booth().autoFindPaper(Id);
        // The booth also counts as waiting while somebody is talking. A player can already take the papers then, so for those
        // only wait until this one lies still.
        if (paper != null && Auto.IsTheirs(paper) ? paper.deskItem.autoIsAnimating() || paper.deskItem.get_isHiding()
            : env.isBoothWaitingOnSomething()) return false;
        if (paper == null) return true; // gone again
        if (!Opened) return Open(paper);

        // The page has changed since last time (or this is the first one).
        if (paper.pageIndex != page)
        {
            page = paper.pageIndex;
            Plugin.Logger.LogInfo($"READ {Id}: page {page}");
            if (seen.Add(page)) deadline = now + Auto.Ms(30_000);
            else if (allSides) return true; // back where we started
            // Here she gets the text. A page she knows already can be turned right away.
            if (Auto.Show(paper) || allSides) lookUntil = now + Auto.Ms(LookTime(paper));
            return false;
        }
        // Turn to the next page, by clicking or dragging like a player would.
        var unread = Auto.UnreadPages(paper);
        if (!allSides && unread.Count == 0)  // nothing new on the other pages
        {
            var end = EndOn == "" ? -1 : paper.def.findPageIndex(EndOn);
            if (end < 0 || end == paper.pageIndex)
            {
                if (EndAt < 0 || moved) return true;
                moved = true;
                var desk = env.layout.desk;
                var size = paper.deskItem.autoGetSizeForPlacement(data.DeskItemPlacement.INNER);
                // The middle of the paper goes to the middle of its place
                input.run(DeskItemDrag.drag(paper.deskItem, data.DeskItemPlacement.INNER, new app.vis.PointData(desk.x + EndAt + size.x / 2,
                    env.layout.booth.y + desk.y + desk.h / 2)).toInputAction(0, null!));
                return false;
            }
            unread.Add(end);  // go there
        }
        // In order, like in a book: the first unread page after this one, or else the first of all. If there is no way
        // to that page, any other.
        var following = unread.Where(p => p > page).DefaultIfEmpty(unread.DefaultIfEmpty(-1).Min()).Min();
        var link = allSides ? NextLink(env, paper) : LinkTo(paper, new() { following }) ?? LinkTo(paper, unread);
        if (string.IsNullOrEmpty(link)) return true;
        // The auto-player confuses the two page corners, so point it to the right one.
        var drag = link == "#next"
            ? env.getDeskItemExposeAndClickAt(paper.deskItem, env.getDeskItemNavLinkCenter(paper.deskItem, true))
            : env.getNextFollowLinkDrag(Id, link);
        if (drag != null) input.run(drag.toInputAction(0, null!));
        return false;
    }

    // The link to click on this page to get to the nearest of these pages. The rulebook has a table of
    // contents, so the way there can go through other pages.
    string? LinkTo(play.day.booth.Paper paper, List<int> targets)
    {
        var nav = new play.day.PaperNav(env.get_booth().get_boothEnv(), paper.def, Id);
        // Look at all pages that are one click away, then those two clicks away, and so on. For every
        // page we remember the first click that leads to it.
        var firstClick = new Dictionary<int, string?> { [paper.pageIndex] = null };
        var next = new Queue<int>(firstClick.Keys);
        while (next.TryDequeue(out var from))
        {
            if (targets.Contains(from) && from != paper.pageIndex) return firstClick[from];
            var marks = paper.def.pages.__get(from).TryCast<data.Page>()!.marks;
            // The page corners and the links in the text. The auto-player can't find the tabs at the side.
            var links = Enumerable.Range(0, marks.length).Select(m => marks.__get(m)?.TryCast<data.Mark>())
                .Where(m => !string.IsNullOrEmpty(m?.link) && (m!.link.StartsWith("#") || !string.IsNullOrEmpty(m.text)))
                .Select(m => m!.link).OrderBy(l => l == "#prev");  // rather go forward than back
            foreach (var link in links)
            {
                var to = link == "#next" ? nav.getNextPageIndex(from) : link == "#prev" ? nav.getPrevPageIndex(from)
                    : link.StartsWith("#") || !nav.hasPageFromId(link) ? -1 : paper.def.findPageIndex(link);
                if (to < 0 || !nav.hasPage(to) || firstClick.ContainsKey(to)) continue;
                firstClick[to] = firstClick[from] ?? link;
                next.Enqueue(to);
            }
        }
        return null;
    }

    // Puts the paper on its place on the desk. Returns true if that isn't possible.
    bool Open(play.day.booth.Paper paper)
    {
        if (dragged == 0 && Auto.CloseDrawer()) return false;
        // First put away what is lying around, so there is room.
        var tidy = dragged > 0 || tidied >= 8 ? null : !aside ? Auto.Tidy(Id) : Auto.InTheWay(Id) is { } old ? Mover.Drag(env, old) : null;
        if (tidy != null)
        {
            tidied++;
            input.run(tidy.toInputAction(0, null!));
            return false;
        }
        // The auto-player gives us the drag, or null when the paper is already there.
        var item = paper.deskItem;
        var desk = env.layout.desk;
        var size = item.autoGetSizeForPlacement(data.DeskItemPlacement.INNER);
        var middle = new app.vis.PointData(desk.x + System.Math.Min(desk.w - size.x, From + System.Math.Max(0, To - From - size.x) * Place),
            env.layout.booth.y + desk.y + (desk.h - size.y) * Height);
        if (dragged - uncovered < 3 && env.getDeskItemMoveToInnerDrag(item, middle, null!) is { } drag)
        {
            dragged++;
            // It takes what lies on top away first, one by one. Those drags are no failed tries.
            if (uncovered < 8 && env.getDeskItemExposureDrag(item) != null) uncovered++;
            input.run(drag.toInputAction(0, null!));
            return false;
        }
        // Small windows have a row of papers to scroll through instead of a desk.
        if (!(env.get_hasCarousel() ? item.carouselIsInner() : item.get_isOnDesk()))
        {
            Plugin.Logger.LogWarning($"READ {Id}: couldn't put it on the desk");
            return true;
        }
        Opened = true;
        // No text on the other sides, but there is more to see.
        allSides = Id is not ("Rules" or "Bulletin") && HasMore(env, paper);
        return false;
    }
}
