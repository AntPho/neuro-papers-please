// WHAT NEURO CAN SEE: turns the papers in the booth into text.
//
// The game gives everything on a paper a name, a "fact path", such as Passport/Name or Booth/Clock.
// Neuro uses these names to say what she wants to compare.

using System.Globalization;  // numbers with a point, also on a French computer
using System.Text;  // StringBuilder: puts long texts together
using test.auto;

// Reads what is printed on the papers in the booth: rulebook, bulletin, transcript and the
// traveller's documents. Only text the player could read is used. Pictures and seals are
// listed without saying whether they are valid; that takes an inspection.
static class Desk
{
    // Example of the result: "## Passport" and then "- [Passport/Name] Costava, Jorji".
    // Returns the text for Neuro. Facts gets the ids that can be selected in inspect mode.
    public static string Describe(AutoEnv env, HashSet<string> facts)
    {
        var booth = env.get_booth();
        var boothEnv = booth.boothEnv();  // knows the value of every fact
        var text = new StringBuilder();
        var rules = new List<string>();

        // Things in the booth that aren't papers.
        text.AppendLine("## Booth");
        AddBoothFact("Booth/Clock", "today's date: " + boothEnv.getFactValueText("Bulletin/NowDate", ""));
        AddBoothFact("Booth/Weight", "the traveller's measured weight: " + boothEnv.getFactValueText("Booth/Weight", ""));
        AddBoothFact("Booth/Height", "the traveller's height on the wall chart");
        AddBoothFact("Booth/Face", "the traveller's face");
        AddBoothFact("Booth/Counter", "the counter; compare it with a rule or document entry to report a missing document");

        // Go through all papers, from node to node.
        for (var node = booth.papers.h; node != null; node = node.next)
        {
            var paper = node.item?.TryCast<play.day.booth.Paper>();
            if (paper == null) continue;
            var item = paper.deskItem;
            // Skip what the player can't see: hidden, or already handed over.
            if (item.get_isHidden() || item.get_isHiding() || item.get_isGiving() || item.get_wasGiven()) continue;

            if (paper.def.id == "Transcript") AddTranscript();
            else AddPaper(paper);
        }
        // The rules come first, then the rest. Distinct = no doubles.
        return "## Rules in effect today\n- " + string.Join("\n- ", rules.Distinct()) + "\n" + text;

        // (The functions below only exist inside Describe, so they can use its variables, such as text.)
        // Adds one thing in the booth, if the game lets the player select it now.
        void AddBoothFact(string path, string meaning)
        {
            if (!boothEnv.autoCanInspectFactPath(path)) return;
            // Don't print the fact's own value here: for the face and counter it is the
            // game's hidden answer (VALID or not)
            facts.Add(path);
            text.AppendLine($"- [{path}] {meaning}");
        }

        // Adds what was said, as the machine in the booth prints it.
        void AddTranscript()
        {
            var paths = boothEnv.transcriptFactPaths;
            if (paths == null || paths.length == 0) return;
            text.AppendLine("## Transcript (what was said in the booth)");
            for (var i = 0; i < paths.length; i++)
            {
                var path = paths.__get(i)?.ToString();  // __get(i) is how the game's own lists are read
                var value = boothEnv.getFactValueText(path, "");
                // The game stores this as a number of months, e.g. 0.5. The player hears "14 days".
                if ((path is "Speech/Duration" or "Traveler/Duration") && double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var months))
                    value = months < 1 ? $"{System.Math.Round(months * 28)} days" : months == 1 ? "1 month" : $"{value} months";
                AddLine(path, value);
            }
        }

        // Adds everything that can be read on one paper.
        void AddPaper(play.day.booth.Paper paper)
        {
            var id = paper.idWithIndex;
            var nav = new play.day.PaperNav(boothEnv, paper.def, id);  // knows which pages it has
            var seen = new HashSet<string>();  // to leave out doubles
            var notes = new List<string>(); // things the player sees that aren't text
            if (!string.IsNullOrEmpty(paper.def.nation)) notes.Add($"country on the cover: {paper.def.nation}");
            if (paper.deskItem.get_isInFiler()) notes.Add("in the confiscation drawer");
            else if (paper.def.stampable)
                notes.Add(id == "Passport" ? "has room for your visa stamp" : "blank visa slip to stamp, for denials only");
            if (notes.Count > 0) text.AppendLine($"## {id}\n- {string.Join("\n- ", notes)}");
            // Go through the pages...
            for (var p = 0; p < paper.def.pages.length; p++)
            {
                if (!nav.hasPage(p)) continue; // e.g. rulebook pages for later days
                if (p != paper.pageIndex && !Auto.IsRead(paper)) continue; // she hasn't seen this side
                var page = paper.def.pages.__get(p).TryCast<data.Page>()!;
                var about = id.StartsWith("Citation") ? " (your mistake with an EARLIER traveller, not this one)" : "";
                var heading = $"## {id}{about}{(string.IsNullOrEmpty(page.id) ? "" : $" (page {page.id})")}";
                // ...and through the "marks" on each page: every text, picture or seal is one mark.
                for (var m = 0; m < page.marks.length; m++)
                {
                    var mark = page.marks.__get(m)?.TryCast<data.Mark>();
                    if (mark == null || mark.link is "#next" or "#prev") continue;  // links to turn the page

                    // The text of a mark is a fact about this traveller (a name, a date), or fixed text.
                    var fact = mark.getFactId();
                    var value = fact != null
                        ? boothEnv.getLocalizedText(id, boothEnv.getRemappedFactId(fact))
                        : mark.text;
                    // For seals and pictures, only say that they are there.
                    if (mark.type.TryCast<data.MarkType_EMBLEM>() != null) value = "(seal)";
                    else if (mark.type.TryCast<data.MarkType_IMAGE>() != null)
                    {
                        if (fact == null) continue; // decoration
                        value = "(picture)";
                    }
                    if (string.IsNullOrWhiteSpace(value)) continue;

                    // The name to use in inspect mode, or null if this can't be selected.
                    var target = mark.getProxiedFactId();
                    var path = target == null || !mark.inspectable ? null : $"{id}/{boothEnv.getRemappedFactId(target)}";
                    if (value == "(picture)" && (path == null || !boothEnv.autoCanInspectFactPath(path))) continue;
                    if (!seen.Add($"{p}|{path}|{value}")) continue;
                    // Write the heading above the first line only.
                    if (heading != "") text.AppendLine(heading);
                    heading = "";
                    AddLine(path, value);
                    // Story.cs may want to remember what a note said.
                    if (about == "" && (id.Contains("Note") || path != null && path.EndsWith("/Message"))) Story.Note(id, value);
                    if (path != null && path.StartsWith("Rules/Rule")) rules.Add($"[{path}] {value}");
                }
            }
        }

        // Adds one line. With its [name] in front if it can be selected in inspect mode.
        void AddLine(string? path, string? value)
        {
            if (string.IsNullOrWhiteSpace(value)) return;
            value = value.Replace("<br>", " ").Replace("\r", "").Replace("\n", " ").Trim();
            if (path != null && boothEnv.autoCanInspectFactPath(path))
            {
                facts.Add(path);
                text.AppendLine($"- [{path}] {value}");
            }
            else text.AppendLine($"- {value}");
        }
    }

    // The comparisons that make sense, by name. The game keeps groups of facts that belong
    // together (all names, all dates...). This only looks at the groups, never at whether
    // the facts agree.
    public static Dictionary<string, Command> Comparisons(AutoEnv env, HashSet<string> facts)
    {
        var result = new Dictionary<string, Command>();
        var groups = env.get_booth().boothEnv().factGroups;
        for (var g = 0; g < groups.length; g++)
        {
            var group = groups.__get(g)?.TryCast<data.FactGroup>();
            if (group == null) continue;
            var members = facts.Where(f => group.hasPath(f)).ToList();  // the facts of this group that are here
            // Every fact with every other one, each pair only once.
            for (var i = 0; i < members.Count; i++)
                for (var j = i + 1; j < members.Count; j++)
                {
                    var (a, b) = (members[i], members[j]);
                    if (!AboutTraveller(a) && !AboutTraveller(b)) continue; // e.g. rulebook vs rulebook
                    // Always the same order, so a check keeps its name when papers move
                    if (string.CompareOrdinal(a, b) > 0) (a, b) = (b, a);
                    result[$"{a} vs {b}"] = new Command("inspect", a, b);
                }
        }
        return result;
    }

    // Leaves out checks that are pointless or repeat another one, and puts dates first.
    // Unusable: facts that couldn't be clicked before, so their stand-ins are kept.
    public static Dictionary<string, Command> Useful(Dictionary<string, Command> all, HashSet<string> facts, HashSet<string> unusable)
    {
        var clock = facts.Contains("Booth/Clock") && !unusable.Contains("Booth/Clock");
        var face = facts.Contains("Booth/Face");
        var searched = facts.Any(f => f.StartsWith("Photo/"));
        // Check both ways round, because a pair has no fixed order.
        return all.Where(c => !Pointless(c.Value.First!, c.Value.Second!) && !Pointless(c.Value.Second!, c.Value.First!))
            .OrderByDescending(c => c.Key.Contains("Expiration"))  // dates first
            .ToDictionary(c => c.Key, c => c.Value);

        // Whether it makes no sense to compare a with b.
        bool Pointless(string a, string b)
        {
            var isDate = a is "Booth/Clock" or "Bulletin/NowDate" or "Rules/RuleNeedCurrentDocs";
            if (isDate && b.EndsWith("/Duration")) return true;
            // What they said first, and how they corrected it after a question
            if (a.StartsWith("Speech/") && b.StartsWith("Traveler/")) return true;
            if (isDate && a != "Booth/Clock" && clock) return true; // same check as with the clock
            if (IsSearchRule(a)) return searched || b != "Booth/Face";  // only useful with the face, and only before the search
            if (a == "IdentityRecord/Alias" && b == "IdentityRecord/Name") return true; // always differ
            if (a == "Rules/IssuingCity") return facts.Any(f => f.StartsWith("Rules/") && f.EndsWith("-IssuingCities"));  // the list per country is better
            // The person in the booth is a better check than the photo
            if (a == "Passport/Face" && b == "Passport/Gender") return face;
            return a == "Booth/Counter" && IsHere(b, facts); // "is it missing?" while it is on the desk
        }
    }

    // Whether the paper that a rule asks for is on the desk, e.g. RuleNeedPassport and Passport
    public static bool IsHere(string rule, HashSet<string> facts)
    {
        const string need = "Rules/RuleNeed";
        return rule.StartsWith(need) && facts.Any(f => f.StartsWith(rule[need.Length..] + "/"));  // [need.Length..] = the rest of the text, e.g. "Passport"
    }

    // When questioned, travellers sometimes correct what they said: "Right. I just pass through."
    // The transcript then gets an extra line with the new answer, such as Traveler/Purpose.
    // True if one of these two facts was corrected like that, and the new answer fits the other one.
    public static bool IsCorrected(AutoEnv env, string first, string second, HashSet<string> facts)
    {
        return Fits(first, second) || Fits(second, first);

        bool Fits(string said, string other)
        {
            const string speech = "Speech/";
            if (!said.StartsWith(speech)) return false;
            var corrected = "Traveler/" + said[speech.Length..];
            return facts.Contains(corrected) && env.get_booth().boothEnv().getFactRelationship(other, corrected)
                ?.TryCast<data.FactRelationship_AGREE>() != null;
        }
    }

    // "All Kolechians must be searched"
    public static bool IsSearchRule(string fact) => fact.StartsWith("Rules/RuleSearch");

    // True if this belongs to the traveller, and not to the rulebook, the news or the clock.
    static bool AboutTraveller(string fact) =>
        !fact.StartsWith("Rules/") && !fact.StartsWith("Bulletin/") && fact != "Booth/Clock";

    // A shortcut: lets us write booth.boothEnv(). "this" adds a function to someone else's class.
    static play.day.BoothEnv boothEnv(this play.day.booth.Booth booth) => booth.get_boothEnv();
}
