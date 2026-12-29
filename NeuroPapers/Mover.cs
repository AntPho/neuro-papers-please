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
    readonly string id;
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
        if (Drag(env, paper, where) is not { } drag) return true;
        drags++;
        input.run(drag.toInputAction(0, null!));
        return false;
    }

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
