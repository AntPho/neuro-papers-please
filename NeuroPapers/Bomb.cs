// THE TIME BOMB of day 15: unscrews the cover and cuts the wires.
//

using test.auto;

// Clicks on parts of the bomb one after the other, using the fake mouse. Neuro chooses in Auto.cs what
// to do and in which order the wires are cut. A wrong wire makes it explode, like for any player.
class Bomb
{
    public const string Paper = "TimeBomb";  // the game treats it as a paper with three pages

    // The wires from left to right, with their number in the game. They all look the same, but a player
    // can see which numbered box on the outside each one is connected to.
    static readonly (string Name, int Number)[] Wires =
        { ("wire to box 2", 1), ("wire to box 1", 0), ("wire to box 4", 3), ("wire to box 3", 2) };
    public static string[] WireNames => Wires.Select(w => w.Name).ToArray();

    readonly AutoEnv env;
    readonly AutoInput input;
    readonly Queue<string> parts;  // what still has to be clicked, such as Screw0
    readonly long deadline = Environment.TickCount64 + Auto.Ms(30_000);
    long nextStep;  // not before this time

    // "Constructor". parts = the names of the wires, or nothing for the four screws.
    public Bomb(AutoEnv env, AutoInput input, string[]? wires)
    {
        (this.env, this.input) = (env, input);
        parts = new(wires == null ? new[] { "Screw0", "Screw1", "Screw2", "Screw3" }
            : wires.Select(name => $"Wire{Wires.First(w => w.Name == name).Number}"));
    }

    // Which side of the bomb is up: "sealed" (nothing to do), "closed" (the screws) or "open" (the wires).
    public static string Side(play.day.booth.Paper bomb) => bomb.def.pages.__get(bomb.pageIndex).TryCast<data.Page>()!.id;

    // Whether this screw or wire is still there.
    static bool IsThere(AutoEnv env, string part) => !string.IsNullOrEmpty(env.get_booth().get_boothEnv().getFactValueText($"{Paper}/{part}", ""));
    public static bool AnyWire(AutoEnv env) => Wires.Any(w => IsThere(env, $"Wire{w.Number}"));

    // Call when the fake mouse is idle. Returns true when finished.
    public bool Step()
    {
        var now = Environment.TickCount64;
        if (!env.hasBooth() || now > deadline) return true;
        if (now < nextStep || env.isBoothWaitingOnSomething()) return false;
        var bomb = env.get_booth().autoFindPaper(Paper);
        if (bomb == null || !parts.TryPeek(out var part)) return true;
        if (!IsThere(env, part))
        {
            Plugin.Logger.LogInfo($"BOMB {part} is out");
            parts.Dequeue();
            return false;
        }
        // Put it on the desk, or click the part.
        var item = bomb.deskItem;
        var center = env.getDeskItemLinkCenter(item, $"#timebomb-{part.ToLower()}");
        var drag = item.get_isOnDesk() && center != null
            ? env.getDeskItemExposeAndClickAt(item, center)
            : env.getNextFollowLinkDrag(Paper, $"#timebomb-{part.ToLower()}");
        if (drag == null) return false;
        input.run(drag.toInputAction(0, null!));
        nextStep = now + Auto.Ms(500);
        return false;
    }
}
