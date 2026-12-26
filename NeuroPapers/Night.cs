// THE EVENING: paying for food, heat, medicine...
//

using app.vis;
using play.night;
using play.screen;

// The evening between two days: Neuro picks which bills to pay, we tick them and go to sleep.
static class Night
{
    const int Pause = 500; // time between clicks, so viewers can follow

    static IntPtr current;  // the evening we are in, by its address in memory
    static bool asked;  // whether we have asked Neuro already
    static string[]? pay;  // what she wants to pay, null until she has answered
    static int clicks;  // how many bills we have clicked
    static long nextClick;  // not before this time

    // Forgets the last evening. Called at the start of every day, because the next evening's screen
    // may get the same address in memory, and would then look like one we have already done.
    public static void Reset() => current = IntPtr.Zero;

    // The next click, or null if there is nothing to do right now
    public static test.auto.Action? Next(NightScreen screen)
    {
        // A new evening: forget the last one.
        if (screen.Pointer != current)
        {
            current = screen.Pointer;
            asked = false;
            pay = null;
            clicks = 0;
        }
        // The sheet with the bills. Wait until it is there and has stopped moving.
        var sheet = screen.budgetEnt;
        if (screen.haveClickedSleep || sheet == null || sheet.autoIsAnimating()) return null;

        // Collect all lines on the sheet.
        var budget = sheet.family.budget;
        var lines = new List<play.night.ent.BudgetLineEnt>();
        for (var i = 0; i < sheet.budgetLineEnts.length; i++)
            if (sheet.budgetLineEnts.__get(i)?.TryCast<play.night.ent.BudgetLineEnt>() is { } line) lines.Add(line);
        var optional = lines.Where(l => l.budgetLine.mustPay.ToString() != "YES").ToList();  // the lines she can choose

        // First time: ask Neuro what to pay for.
        if (!asked)
        {
            asked = true;
            Auto.Decisions.Clear();
            // What is left after everything that has to be paid
            // Costs are negative numbers here, so "- cost" adds the money back.
            var money = budget.get_total() - optional.Where(l => l.budgetLine.enabled).Sum(l => l.budgetLine.cost);
            if (optional.Any(l => -l.budgetLine.cost <= money)) Ask(sheet, money, lines, optional);  // she can afford something
            else
            {
                Plugin.Logger.LogInfo($"NIGHT nothing to choose with {money} credits");
                pay = System.Array.Empty<string>();  // pay for nothing
            }
            nextClick = Environment.TickCount64 + Pause;
            return null;
        }
        // Wait for her answer.
        while (pay == null && Auto.Decisions.TryDequeue(out var command)) pay = command.Pay;
        if (pay == null || Environment.TickCount64 < nextClick) return null;
        nextClick = Environment.TickCount64 + Pause;

        // Untick first: the game refuses to tick what the remaining money can't pay for
        // Find a line that isn't the way she wants it, and click it. One per call.
        var wrong = optional.Where(l => l.budgetLine.enabled != pay.Contains(l.budgetLine.name))
            .OrderByDescending(l => l.budgetLine.enabled).FirstOrDefault();
        if (wrong != null && clicks++ < optional.Count + 5)  // clicks: don't try forever
        {
            Plugin.Logger.LogInfo($"NIGHT {(wrong.budgetLine.enabled ? "untick" : "tick")} {wrong.budgetLine.name}");
            return Click(wrong.worldRect());
        }
        if (wrong != null) Plugin.Logger.LogWarning($"NIGHT couldn't change {wrong.budgetLine.name}");

        // Everything is right: go to sleep.
        var sleep = Menu.Find(sheet, "sleep");
        if (sleep == null) return null;
        Plugin.Logger.LogInfo($"NIGHT sleep, {budget.get_total()} credits left");
        nextClick = Environment.TickCount64 + 3000; // only click again if it didn't react
        return Click(sleep.worldRect());
    }

    // A click in the middle of a rectangle.
    static test.auto.Action Click(Rect rect) =>
        test.auto.Action.Click(0, new PointData(rect.x + rect.w / 2, rect.y + rect.h / 2));

    // Only tells her what is on the screen
    // money = what she can spend, lines = everything on the sheet, optional = what she can choose.
    static void Ask(play.night.ent.BudgetEnt sheet, int money,
        List<play.night.ent.BudgetLineEnt> lines, List<play.night.ent.BudgetLineEnt> optional)
    {
        // The name of each bill, and what it costs as a normal (positive) number.
        var bills = new Dictionary<string, int>();
        foreach (var line in optional) bills[line.budgetLine.name] = -line.budgetLine.cost;

        var state = $"# Evening\n{sheet.dayTextField?.text}\n" +
            Messages(sheet.messageTextFields) +
            "## Your family\n" + Members(sheet.family) +
            "## Money\n" + string.Concat(lines.Except(optional)
                .Select(l => $"- {l.budgetLine.name}: {l.budgetLine.cost:+0;-0;0}\n")) +  // +5, -5 or 0
            $"You have {money} credits to spend on these:\n" +
            string.Concat(bills.Select(b => $"- {b.Key}: {(b.Value < 0 ? $"gives you {-b.Value}, if you accept it" : $"costs {b.Value}")}\n")) +
            Story.Text() +
            "## Good to know\n" +
            "- What you don't spend is saved for tomorrow. Rent has to be paid every evening, and debt ends the game.\n" +
            "- Without food they get hungry, without heat they get cold, and either can make them sick.\n" +
            "- One evening without food or heat is usually fine if everyone is OK, two in a row is dangerous.\n" +
            "- Sick family members need medicine soon, or they die.\n";
        var query = "The working day is over. Decide what to pay for this evening: buy what your family needs, " +
            "and save money when they can do without. The total can't be more than the credits you have.";
        Plugin.Logger.LogInfo($"ASK evening\n{state}");
        Neuro.Ask(state, query, new() { "end_day" }, new(), bills, money);  // the answer is checked in Neuro.cs
    }

    // The messages on the sheet, one per line. Some are plain text, some appear letter by letter.
    static string Messages(Array fields)
    {
        var text = "";
        for (var i = 0; i < fields.length; i++)
        {
            var field = fields.__get(i);
            var line = field?.TryCast<Text>()?.text ?? field?.TryCast<play.ui.RevealTextEnt>()?.get_text();
            if (!string.IsNullOrEmpty(line)) text += $"- {line.Replace("\n", " ").Replace("<br>", " ")}\n";
        }
        return text == "" ? "" : "## Messages\n" + text;
    }

    // The game shows how everyone is doing as badges, one for each bit in emotionFlags
    // The order matters: the first is bit 1, the second bit 2, the third bit 4...
    static readonly string[] Badges = { "HAPPY", "OK", "SAD", "COLD", "SICK", "VERY SICK", "DEAD", "HUNGRY" };

    // Everyone in the family and how they are.
    static string Members(Family family)
    {
        var text = "";
        for (var i = 0; i < family.members.length; i++)
            if (family.members.__get(i)?.TryCast<FamilyMember>() is { } member)
                text += $"- {member.statusName}: " + string.Join(", ",
                    Badges.Where((_, bit) => (member.get_emotionFlags() & 1 << bit) != 0)) + "\n";  // is this bit on?
        return text;
    }
}
