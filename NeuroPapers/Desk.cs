using System.Globalization;
using System.Text;
using test.auto;

// Reads what is printed on the papers in the booth: rulebook, bulletin, transcript and the
// traveller's documents. Only text the player could read is used. Pictures and seals are
// listed without saying whether they are valid; that takes an inspection.
static class Desk
{
    // Returns the text for Neuro. Facts gets the ids that can be selected in inspect mode.
    public static string Describe(AutoEnv env, HashSet<string> facts)
    {
        var booth = env.get_booth();
        var boothEnv = booth.boothEnv();
        var text = new StringBuilder();
        var rules = new List<string>();

        text.AppendLine("## Booth");
        AddBoothFact("Booth/Clock", "today's date: " + boothEnv.getFactValueText("Bulletin/NowDate", ""));
        AddBoothFact("Booth/Weight", "the traveller's measured weight: " + boothEnv.getFactValueText("Booth/Weight", ""));
        AddBoothFact("Booth/Height", "the traveller's height on the wall chart");
        AddBoothFact("Booth/Face", "the traveller's face");
        AddBoothFact("Booth/Counter", "the counter; compare it with a rule or document entry to report a missing document");

        for (var node = booth.papers.h; node != null; node = node.next)
        {
            var paper = node.item?.TryCast<play.day.booth.Paper>();
            if (paper == null) continue;
            var item = paper.deskItem;
            if (item.get_isHidden() || item.get_isHiding() || item.get_isGiving() || item.get_wasGiven()) continue;

            if (paper.def.id == "Transcript") AddTranscript();
            else AddPaper(paper);
        }
        return "## Rules in effect today\n- " + string.Join("\n- ", rules.Distinct()) + "\n" + text;

        void AddBoothFact(string path, string meaning)
        {
            if (!boothEnv.autoCanInspectFactPath(path)) return;
            // Don't print the fact's own value here: for the face and counter it is the
            // game's hidden answer (VALID or not)
            facts.Add(path);
            text.AppendLine($"- [{path}] {meaning}");
        }

        void AddTranscript()
        {
            var paths = boothEnv.transcriptFactPaths;
            if (paths == null || paths.length == 0) return;
            text.AppendLine("## Transcript (what was said in the booth)");
            for (var i = 0; i < paths.length; i++)
            {
                var path = paths.__get(i)?.ToString();
                var value = boothEnv.getFactValueText(path, "");
                // The game stores this as a number of months, e.g. 0.5. The player hears "14 days".
                if (path == "Speech/Duration" && double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var months))
                    value = months < 1 ? $"{System.Math.Round(months * 28)} days" : months == 1 ? "1 month" : $"{value} months";
                AddLine(path, value);
            }
        }

        void AddPaper(play.day.booth.Paper paper)
        {
            var id = paper.idWithIndex;
            var nav = new play.day.PaperNav(boothEnv, paper.def, id);
            var seen = new HashSet<string>();
            var notes = new List<string>(); // things the player sees that aren't text
            if (!string.IsNullOrEmpty(paper.def.nation)) notes.Add($"country on the cover: {paper.def.nation}");
            if (paper.deskItem.get_isInFiler()) notes.Add("in the confiscation drawer");
            else if (paper.def.stampable)
                notes.Add(id == "Passport" ? "has room for your visa stamp" : "blank visa slip to stamp, for denials only");
            if (notes.Count > 0) text.AppendLine($"## {id}\n- {string.Join("\n- ", notes)}");
            for (var p = 0; p < paper.def.pages.length; p++)
            {
                if (!nav.hasPage(p)) continue; // e.g. rulebook pages for later days
                var page = paper.def.pages.__get(p).TryCast<data.Page>()!;
                var about = id.StartsWith("Citation") ? " (your mistake with an EARLIER traveller, not this one)" : "";
                var heading = $"## {id}{about}{(string.IsNullOrEmpty(page.id) ? "" : $" (page {page.id})")}";
                for (var m = 0; m < page.marks.length; m++)
                {
                    var mark = page.marks.__get(m)?.TryCast<data.Mark>();
                    if (mark == null || mark.link is "#next" or "#prev") continue;

                    var fact = mark.getFactId();
                    var value = fact != null
                        ? boothEnv.getLocalizedText(id, boothEnv.getRemappedFactId(fact))
                        : mark.text;
                    if (mark.type.TryCast<data.MarkType_EMBLEM>() != null) value = "(seal)";
                    else if (mark.type.TryCast<data.MarkType_IMAGE>() != null)
                    {
                        if (fact == null) continue; // decoration
                        value = "(picture)";
                    }
                    if (string.IsNullOrWhiteSpace(value)) continue;

                    var target = mark.getProxiedFactId();
                    var path = target == null || !mark.inspectable ? null : $"{id}/{boothEnv.getRemappedFactId(target)}";
                    if (value == "(picture)" && (path == null || !boothEnv.autoCanInspectFactPath(path))) continue;
                    if (!seen.Add($"{p}|{path}|{value}")) continue;
                    if (heading != "") text.AppendLine(heading);
                    heading = "";
                    AddLine(path, value);
                    if (path != null && path.StartsWith("Rules/Rule")) rules.Add($"[{path}] {value}");
                }
            }
        }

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
            var members = facts.Where(f => group.hasPath(f)).ToList();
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
        return all.Where(c => !Pointless(c.Value.First!, c.Value.Second!) && !Pointless(c.Value.Second!, c.Value.First!))
            .OrderByDescending(c => c.Key.Contains("Expiration"))
            .ToDictionary(c => c.Key, c => c.Value);

        bool Pointless(string a, string b)
        {
            var isDate = a is "Booth/Clock" or "Bulletin/NowDate" or "Rules/RuleNeedCurrentDocs";
            if (isDate && b.EndsWith("/Duration")) return true;
            if (isDate && a != "Booth/Clock" && clock) return true; // same check as with the clock
            if (a == "Rules/IssuingCity") return facts.Any(f => f.StartsWith("Rules/") && f.EndsWith("-IssuingCities"));
            // The person in the booth is a better check than the photo
            if (a == "Passport/Face" && b == "Passport/Gender") return face;
            return a == "Booth/Counter" && IsHere(b, facts); // "is it missing?" while it is on the desk
        }
    }

    // Whether the paper that a rule asks for is on the desk, e.g. RuleNeedPassport and Passport
    public static bool IsHere(string rule, HashSet<string> facts)
    {
        const string need = "Rules/RuleNeed";
        return rule.StartsWith(need) && facts.Any(f => f.StartsWith(rule[need.Length..] + "/"));
    }

    static bool AboutTraveller(string fact) =>
        !fact.StartsWith("Rules/") && !fact.StartsWith("Bulletin/") && fact != "Booth/Clock";

    static play.day.BoothEnv boothEnv(this play.day.booth.Booth booth) => booth.get_boothEnv();
}
