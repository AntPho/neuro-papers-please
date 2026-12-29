// THE EZIC CODE: lays the card with holes on the sheet of letters and reads what shows through.
//

using test.auto;

// Somebody from Ezic gives her a sheet with rows of letters, and on day 10 a card with holes. The dots on both show two ways
// to lay them on each other, and each shows a name. Does it with the fake mouse, so it can be seen. For Auto.cs this is one
// more thing that moves papers.
class Decoder : Mover
{
    public const string Sheet = "EzicGrid", Card = "EzicHoles";

    // Where the corner of the card goes, in the game's pixels from the corner of the sheet, so that the dots are in the small
    // holes. And what can be read then, from top to bottom.
    static readonly (double X, double Y, string Text)[] Spots = { (15, 0, "MIKHAIL* SARATOV"), (3, 9, "STEPHENI GRAIRE*") };
    public static readonly string[] Names = { "Mikhail Saratov", "Stepheni Graire" };

    int spot;  // the next one of Spots. After the last one, both are put away
    int tries, away;
    bool sheetLies;
    long lookUntil;
    readonly long end = Environment.TickCount64 + Auto.Ms(60_000);

    public Decoder(AutoEnv env, AutoInput input) : base(env, input, Card, Where.Away) { }

    // Call when the fake mouse is idle. Returns true when finished.
    public override bool Step()
    {
        if (!env.hasBooth() || Environment.TickCount64 > end) return true;
        if (Environment.TickCount64 < lookUntil || env.isBoothWaitingOnSomething()) return false;  // time to read, or still moving
        var (sheet, card) = (env.get_booth().autoFindPaper(Sheet)?.deskItem, env.get_booth().autoFindPaper(Card)?.deskItem);
        if (sheet == null || card == null) return true;

        if (spot == Spots.Length)
        {
            // The card first, because it is on top
            if (away >= 4) return true;
            foreach (var id in new[] { Card, Sheet })
                if (env.get_booth().autoFindPaper(id) is { } paper && paper.deskItem.get_isOnDesk() && Drag(env, paper) is { } drag)
                {
                    away++;
                    input.run(drag.toInputAction(0, null!));
                    return false;
                }
            return true;
        }

        var (big, small) = (sheet.autoInnerSize(), card.autoInnerSize());
        var desk = env.layout.desk;
        if (!sheetLies)
        {
            // On the right, where it covers the fewest papers
            if (Bring(sheet, desk.x + desk.w - big.x / 2 - 8, env.layout.booth.y + desk.y + desk.h / 2)) return tries > 8;
            (sheetLies, tries) = (true, 0);
        }
        var (x, y, text) = Spots[spot];
        var lies = sheet.autoUnclippedCenter();
        if (Bring(card, lies.x - big.x / 2 + x + small.x / 2, lies.y - big.y / 2 + y + small.y / 2)) return tries > 8;
        tries = 0;
        Auto.Decoded(spot++, text);
        lookUntil = Environment.TickCount64 + Auto.Ms(3500);
        return false;
    }

    // Drags something to this place on the desk. Returns false if it is there already.
    bool Bring(play.day.booth.DeskItem item, double x, double y)
    {
        if (item.get_isOnDesk())
        {
            var now = item.autoUnclippedCenter();
            if (System.Math.Abs(now.x - x) <= 1 && System.Math.Abs(now.y - y) <= 1) return false;
        }
        tries++;
        var drag = env.getDeskItemExposureDrag(item) ?? DeskItemDrag.drag(item, data.DeskItemPlacement.INNER, new app.vis.PointData(x, y));
        input.run(drag.toInputAction(0, null!));
        return true;
    }
}
