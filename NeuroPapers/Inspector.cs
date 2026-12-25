using test.auto;

// Compares two facts in the game's inspect mode, using the fake mouse. If the game shows a
// discrepancy, it also presses INTERROGATE.
class Inspector
{
    enum Phase { Tidy, Select, Read, Close }

    readonly AutoEnv env;
    readonly AutoInput input;
    readonly string first, second;
    public string First => first;
    public string Second => second;
    readonly data.CorrelationPair pair;
    Phase phase = Phase.Tidy;
    long deadline = Environment.TickCount64 + 45_000;
    long readUntil;

    public string Result { get; private set; }
    public bool Discrepancy { get; private set; }
    public bool Failed { get; private set; } = true; // the two facts couldn't be selected

    public Inspector(AutoEnv env, AutoInput input, string first, string second)
    {
        (this.env, this.input, this.first, this.second) = (env, input, first, second);
        pair = new data.CorrelationPair(first, second);
        Result = $"{first} vs {second}: could not be compared.";
    }

    // Call when the fake mouse is idle. Returns true when finished.
    public bool Step()
    {
        if (!env.hasBooth()) return true;
        var now = Environment.TickCount64;
        if (now > deadline)
        {
            if (phase == Phase.Close) return true;
            Plugin.Logger.LogWarning($"INSPECT timed out in {phase}");
            Go(Phase.Close);
            deadline = now + 10_000;
        }
        if (env.isBoothWaitingOnSomething()) return false; // something is still moving

        switch (phase)
        {
            case Phase.Tidy:
                var tidy = env.carouselHasFloatingDeskItems()
                    ? env.carouselGetNextDeskItemUnfloatClick()
                    : env.getNextDeskItemCleanupDrag();
                if (tidy != null) Run(tidy);
                else Go(Phase.Select);
                return false;

            case Phase.Select: // opens inspect mode, turns pages and clicks both facts
                var drag = env.getNextInspectDrag(pair);
                if (drag != null) Run(drag);
                else
                {
                    readUntil = now + 1500;
                    Go(Phase.Read);
                }
                return false;

            case Phase.Read:
                var ui = env.get_booth().inspectUi;
                var selected = ui.selectedInspectables;
                if (selected == null || selected.length < 2 || selected.__get(0) == null || selected.__get(1) == null)
                {
                    if (now > readUntil) Go(Phase.Close);
                    return false;
                }
                Failed = false;
                var relation = ui.getSelectedInspectableFactRelationship();
                var discrepancy = Discrepancy = relation?.TryCast<data.FactRelationship_DISAGREE>() != null;
                var matching = relation?.TryCast<data.FactRelationship_AGREE>() != null;
                Result = $"{first} vs {second}: " + (discrepancy ? "DISCREPANCY" : matching ? "matching" : "these two are not related") + ".";

                if (discrepancy && env.isInterrogateButtonVisible())
                {
                    Click(env.getInterrogateButtonCenter());
                    Result += " The traveller was questioned about it.";
                    Go(Phase.Close);
                }
                else if (now > readUntil) Go(Phase.Close); // leaves the result on screen for a moment
                return false;

            default:
                if (!env.isInspectUiOpen()) return true;
                Click(env.getInspectButtonCenter());
                return false;
        }
    }

    void Go(Phase next)
    {
        phase = next;
        Plugin.Logger.LogInfo($"INSPECT {next}");
    }

    void Run(DeskItemDrag drag) => input.run(drag.toInputAction(0, null!));
    void Click(app.vis.PointData point) => input.run(test.auto.Action.Click(0, point));
}
