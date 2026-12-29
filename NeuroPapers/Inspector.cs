// INSPECT MODE: compares two facts, by clicking on both.
//

using test.auto;

// Compares two facts in the game's inspect mode, using the fake mouse. If the game shows a
// discrepancy, it also presses INTERROGATE.
class Inspector
{
    // The four steps: tidy the desk, select both facts, read the result, close inspect mode.
    enum Phase { Tidy, Select, Read, Close }

    readonly AutoEnv env;
    readonly AutoInput input;
    readonly string first, second;
    // What other files can read ("=>" returns the value each time someone asks for it).
    public string First => first;
    public string Second => second;
    readonly data.CorrelationPair pair;  // the same two facts, in the game's own form
    Phase phase;  // the step we are at
    bool tidied;  // the desk has been cleared
    string[] onDesk = System.Array.Empty<string>();  // which of the two papers are on the desk
    int pushedAway;  // how often one of them left it
    long deadline;
    long readUntil;  // keep the result on screen until then
    long pressAt;  // when to press INTERROGATE. 0 = the button isn't there yet
    bool leave;  // the result has been read, so inspect mode can be closed right away

    // The outcome. Everyone can read it, only this class can change it ("private set").
    public string Result { get; private set; }
    public bool Discrepancy { get; private set; }
    public bool Failed { get; private set; } = true; // the two facts couldn't be selected

    // "Constructor": runs when Auto.cs writes new Inspector(...).
    public Inspector(AutoEnv env, AutoInput input, string first, string second)
    {
        (this.env, this.input, this.first, this.second) = (env, input, first, second);
        pair = new data.CorrelationPair(Desk.GameName(first), Desk.GameName(second));
        Result = $"{first} vs {second}: could not be compared.";  // until we know better
        // The papers can stay on the desk: the auto-player gets the one it needs to the front. Only if that doesn't
        // work, or in small windows, everything is put away first.
        tidied = env.get_hasCarousel();
        phase = tidied ? Phase.Tidy : Phase.Select;
        deadline = Environment.TickCount64 + (tidied ? 45_000 : Auto.Ms(20_000));
    }

    // Call when the fake mouse is idle. Returns true when finished.
    // Each call does at most one click or drag. Auto.cs calls it again when the mouse is finished.
    public bool Step()
    {
        if (!env.hasBooth()) return true;
        var now = Environment.TickCount64;
        // It takes too long: close inspect mode, and give that 10 seconds at most.
        if (now > deadline)
        {
            if (phase == Phase.Close) return true;
            Plugin.Logger.LogWarning($"INSPECT timed out in {phase}");
            Go(Phase.Close);
            deadline = now + 10_000;
        }
        // Both are highlighted, so the result comes on screen now. The game stays busy for more than 3 seconds after that,
        // but a player can read it and go on much sooner.
        if (phase == Phase.Select && IsSelected())
        {
            readUntil = now + Auto.Ms(1500);  // it takes almost a second to appear
            Go(Phase.Read);
        }
        if (phase != Phase.Read && !leave && env.isBoothWaitingOnSomething()) return false; // something is still moving

        switch (phase)
        {
            // Step 1: papers lying over each other can't be clicked, so put them in order.
            case Phase.Tidy:
                var tidy = env.carouselHasFloatingDeskItems()
                    ? env.carouselGetNextDeskItemUnfloatClick()
                    : Auto.Tidy();
                if (tidy != null) Run(tidy);
                else Go(Phase.Select);
                return false;

            // Step 2: the game tells us the next click or drag, or null when both are selected.
            case Phase.Select: // opens inspect mode, turns pages and clicks both facts
                // On a full desk, making room for one paper can push the other one away, over and over. Then clear it.
                var papers = new[] { first, second }.Select(f => f.Split('/')[0]).Where(id => env.findDeskItemWithId(id)?.get_isOnDesk() == true).ToArray();
                pushedAway += onDesk.Except(papers).Count();
                onDesk = papers;
                if (!tidied && pushedAway >= 2) { Go(Phase.Close); return false; }
                var drag = env.getNextInspectDrag(pair);
                if (drag != null) Run(drag);
                else
                {
                    readUntil = now + Auto.Ms(500);
                    Go(Phase.Read);
                }
                return false;

            // Step 3: what does the game say about these two?
            case Phase.Read:
                var ui = env.get_booth().inspectUi;
                var selected = ui.selectedInspectables;
                // Not both selected (yet): wait a little, then give up.
                if (selected == null || selected.length < 2 || selected.__get(0) == null || selected.__get(1) == null)
                {
                    if (now > readUntil) Go(Phase.Close);
                    return false;
                }
                Failed = false;  // both could be selected
                var relation = ui.getSelectedInspectableFactRelationship();
                var discrepancy = Discrepancy = relation?.TryCast<data.FactRelationship_DISAGREE>() != null;
                var matching = relation?.TryCast<data.FactRelationship_AGREE>() != null;
                Result = $"{first} vs {second}: " + (discrepancy ? "DISCREPANCY" : matching ? "matching" : "these two are not related") + ".";

                // A discrepancy gives an INTERROGATE button: press it to question the traveller.
                if (discrepancy && env.isInterrogateButtonVisible())
                {
                    if (pressAt == 0) pressAt = now + Auto.Ms(500);  // so that viewers see it too
                    if (now < pressAt) return false;
                    Click(env.getInterrogateButtonCenter());
                    Result += " The traveller was questioned about it.";
                    Go(Phase.Close);
                }
                // Leaves the result on screen for a moment. The button for a discrepancy can take longer.
                else if (now > readUntil && !(discrepancy && env.isBoothWaitingOnSomething()))
                {
                    leave = !discrepancy;
                    Go(Phase.Close);
                }
                return false;

            // Step 4 (Close): press the inspect button until inspect mode is closed.
            default:
                if (!env.isInspectUiOpen())
                {
                    if (!Failed || tidied) return true;
                    // Try once more with an empty desk.
                    tidied = true;
                    deadline = now + 45_000;
                    Go(Phase.Tidy);
                    return false;
                }
                leave = false;  // one click, and then wait until it is closed
                Click(env.getInspectButtonCenter());
                return false;
        }
    }

    // Whether these two are highlighted, and not something else.
    bool IsSelected()
    {
        if (!env.isInspectUiOpen() || env.get_booth().inspectUi.getSelectedInspectableFactPaths() is not { length: 2 } paths) return false;
        var now = new[] { paths.__get(0)?.ToString(), paths.__get(1)?.ToString() };
        return now.Contains(Desk.GameName(first)) && now.Contains(Desk.GameName(second));
    }

    // Goes to another step.
    void Go(Phase next)
    {
        phase = next;
        Plugin.Logger.LogInfo($"INSPECT {next}");
    }

    // Shortcuts: let the fake mouse do a drag, or a click.
    void Run(DeskItemDrag drag) => input.run(drag.toInputAction(0, null!));
    void Click(app.vis.PointData point) => input.run(test.auto.Action.Click(0, point));
}
