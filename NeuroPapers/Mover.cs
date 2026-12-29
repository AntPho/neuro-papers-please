// MOVING THINGS: puts one item away, hangs it on the wall, or takes it down.
//

using test.auto;

// Moves one thing in the booth with the fake mouse. The game's own auto-player hangs everything on the wall that can
// hang there, but the boss only allows his plaques. So we choose the place ourselves.
class Mover
{
    // Away: off the desk, and plaques on the wall. Wall and Counter: exactly there.
    public enum Where { Away, Wall, Counter, Back }

    protected readonly AutoEnv env;  // protected = Decoder.cs, which is a Mover too, can use it
    protected readonly AutoInput input;
    protected readonly string id;
    readonly Where where;
    int drags;  // something that can't be moved shouldn't keep us busy
    readonly long deadline = Environment.TickCount64 + Auto.Ms(15_000);

    public Mover(AutoEnv env, AutoInput input, string id, Where where) =>
        (this.env, this.input, this.id, this.where) = (env, input, id, where);

    // Call when the fake mouse is idle. Returns true when finished.
    public virtual bool Step()
    {
        if (!env.hasBooth() || Environment.TickCount64 > deadline) return true;
        var paper = env.get_booth().autoFindPaper(id);
        // The booth also counts as waiting while somebody talks. A citation can be put away meanwhile.
        if (paper != null && id.StartsWith("Citation") ? paper.deskItem.autoIsAnimating() : env.isBoothWaitingOnSomething()) return false;  // still moving
        if (paper == null || drags >= 6) return true;
        if (where == Where.Back)
        {
            if (Back(env, paper) is not { } back) return true;
            drags++;
            input.run(back.toInputAction(0, null!));
            return false;
        }
        var wall = Auto.IsOnWall(paper);
        if (where == Where.Wall ? wall : where == Where.Counter ? !wall : wall || !paper.deskItem.get_isOnDesk()) return true;
        if ((wall || where == Where.Wall || where == Where.Away && IsPlaque(paper)) && !ShutterIsUp()) return false;
        if (Drag(env, paper, where) is not { } drag) return true;
        drags++;
        input.run(drag.toInputAction(0, null!));
        return false;
    }

    // The wall is behind the shutter, which is down until the first person comes. So it is opened before something is hung up
    // or taken down. Returns true when it is up, or when it can't be opened.
    bool ShutterIsUp()
    {
        var (shutter, button) = (env.get_booth().shutter, env.get_booth().shutterSwitchButton);
        if (shutter == null || button == null || env.get_hasCarousel()) return true;
        if (shutter.get_isFullyRaised()) return Environment.TickCount64 > lookUntil;
        lookUntil = Environment.TickCount64 + Auto.Ms(600);  // a moment to see what hangs there
        if (shutter.get_open()) return false;  // on its way up
        if (clicks++ >= 2 || !button.get_enabled()) return true;
        Plugin.Logger.LogInfo("SHUTTER open");
        input.run(test.auto.Action.Click(0, env.getButtonCenter(button.id)));
        return false;
    }
    int clicks;
    long lookUntil;

    // The next drag to bring a paper to its place. If something lies on top of it, that is moved first.
    public static DeskItemDrag? Drag(AutoEnv env, play.day.booth.Paper paper, Where where = Where.Away)
    {
        var item = paper.deskItem;
        if (env.getDeskItemExposureDrag(item) is { } expose) return expose;
        // The game knows a place for everything
        if (env.getDeskItemParkingSpot(item, null!) is not { } spot) return null;
        var rect = Reflect.field(spot, "rect").Cast<app.vis.Rect>();
        var placement = Reflect.field(spot, "placement").Cast<data.DeskItemPlacement>();
        if (placement.getTag() == "MOUNT" && where != Where.Wall && !(where == Where.Away && IsPlaque(paper)))
        {
            var (booth, counter) = (env.layout.booth, env.layout.counter);
            return DeskItemDrag.drag(item, data.DeskItemPlacement.OUTER,
                new app.vis.PointData(booth.x + counter.x + counter.w * 0.8, booth.y + counter.y + counter.h * 0.5));
        }
        return DeskItemDrag.drag(item, placement, new app.vis.PointData(rect.x + rect.w / 2, rect.y + rect.h / 2));
    }

    // The drag that brings the passport to the bottom left of the desk, where it is opened. Null if it is there already.
    // After the reason stamp its top is behind that stamp, where the auto-player can't pick it up. So hold it lower.
    static DeskItemDrag? Back(AutoEnv env, play.day.booth.Paper paper)
    {
        var item = paper.deskItem;
        if (!item.get_isOnDesk()) return null;
        var (desk, now) = (env.layout.desk, item.autoUnclippedCenter());
        var size = item.autoGetSizeForPlacement(data.DeskItemPlacement.INNER);
        var target = new app.vis.PointData(desk.x + size.x / 2, env.layout.booth.y + desk.y + desk.h - size.y / 2);
        if (System.Math.Abs(now.x - target.x) < 6 && System.Math.Abs(now.y - target.y) < 6) return null;
        var drag = DeskItemDrag.drag(item, data.DeskItemPlacement.INNER, target);
        drag.p0 = new app.vis.PointData(now.x, now.y + size.y / 3);
        drag.p1 = new app.vis.PointData(target.x, target.y + size.y / 3);
        return drag;
    }

    // The boss gives these to hang on the wall. It says so on them.
    public static bool IsPlaque(play.day.booth.Paper paper) => paper.def.id.StartsWith("Plaque");
}

// Looks at a paper on the desk again: lifts it a bit, and after a moment puts it back in the same place. The game shows
// nothing new then, but this way viewers can see what she is reading.
class Looker : Mover
{
    const double Up = 14;  // in the game's pixels
    app.vis.PointData? place;  // where it lay
    bool lifted;
    int tries;
    long lookUntil;
    readonly long end = Environment.TickCount64 + Auto.Ms(8000);

    public Looker(AutoEnv env, AutoInput input, string id) : base(env, input, id, Where.Away) { }

    public override bool Step()
    {
        if (!env.hasBooth() || Environment.TickCount64 > end) return true;
        if (Environment.TickCount64 < lookUntil || env.isBoothWaitingOnSomething()) return false;  // time to read, or still moving
        if (env.get_booth().autoFindPaper(id)?.deskItem is not { } item || !item.get_isOnDesk()) return true;
        var now = item.autoUnclippedCenter();
        place ??= new app.vis.PointData(now.x, now.y);
        if (!lifted)
        {
            if (now.y > place.y - Up / 2 && tries++ < 5)
            {
                Drag(item, place.y - Up);
                return false;
            }
            (lifted, tries) = (true, 0);
            lookUntil = Environment.TickCount64 + Auto.Ms(900);
            return false;
        }
        // The game doesn't always put it exactly where the mouse lets go, so look where it is
        if (System.Math.Abs(now.x - place.x) <= 1 && System.Math.Abs(now.y - place.y) <= 1 || tries++ >= 5) return true;
        Drag(item, place.y);
        return false;
    }

    // If something lies on it, that is moved first.
    void Drag(play.day.booth.DeskItem item, double y)
    {
        var drag = env.getDeskItemExposureDrag(item) ?? DeskItemDrag.drag(item, data.DeskItemPlacement.INNER, new app.vis.PointData(place!.x, y));
        input.run(drag.toInputAction(0, null!));
    }
}
