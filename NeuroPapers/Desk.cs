// WHAT NEURO CAN SEE: turns the papers in the booth into text.
//
// The game gives everything on a paper a name, a "fact path", such as Passport/Name or Booth/Clock.
// Neuro uses these names to say what she wants to compare.

using System.Text;  // StringBuilder: puts long texts together
using test.auto;

// Reads what is printed on the papers in the booth: rulebook, bulletin, transcript and the
// traveller's documents. A page only counts once it has been open on the desk, see Auto.IsShown.
// Pictures and seals are described in words by Looks.cs.
static class Desk
{
    // The country of the passport. The game has no name of its own for it: there, selecting the whole passport means
    // its country. "Passport" alone would be unclear for Neuro, so she gets this name, and GameName turns it back.
    const string Country = "Passport/Country";
    public static string GameName(string fact) => fact == Country ? "Passport" : fact;

    // What is printed on the cover. The game writes UnitedFed, its rulebook says United Federation.
    static string CountryOf(play.day.booth.Paper paper) => paper.def.nation == "UnitedFed" ? "United Federation" : paper.def.nation;

    // Which passports have to be confiscated today (from day 24, and more of them from day 28). In the rulebook this is on a
    // page of its own, and not with the other rules. The words are from that page, so they are always right for this day.
    static string Confiscation(AutoEnv env)
    {
        var day = env.getDay();
        if (!day.hasFeature(play.day.Feature.FILER) || string.IsNullOrEmpty(day.confiscationId)) return "";
        var rule = env.get_booth().boothEnv().run.db.factLib.getConfiscationRuleDesc(day.confiscationId);
        return string.IsNullOrEmpty(rule) ? "" : $"- {rule} Use confiscate_passport for that, before you detain them or give the papers back.\n";
    }

    // Example of the result: "## Passport" and then "- [Passport/Name] Costava, Jorji".
    // Returns the text for Neuro. Facts gets the ids that can be selected in inspect mode.
    // The transcript is apart, because she has heard everything that is on it.
    public static string Describe(AutoEnv env, HashSet<string> facts) => Describe(env, facts, out _);
    public static string Describe(AutoEnv env, HashSet<string> facts, out string transcript)
    {
        var spoken = new StringBuilder();
        var booth = env.get_booth();
        var boothEnv = booth.boothEnv();  // knows the value of every fact
        var text = new StringBuilder();
        var rules = new List<string>();

        // Things in the booth that aren't papers.
        text.AppendLine("## Booth");
        AddBoothFact("Booth/Clock", "today's date: " + boothEnv.getFactValueText("Bulletin/NowDate", ""));
        AddBoothFact("Booth/Weight", "the traveller's measured weight: " + boothEnv.getFactValueText("Booth/Weight", ""));
        AddBoothFact("Booth/Height", "the traveller's height on the wall chart");
        AddBoothFact("Booth/Face", Looks.Person(boothEnv));
        AddBoothFact("Booth/Counter", "the counter; compare it with a rule or document entry to report a missing document");

        // Which country the papers here are from, and the number of the newest citation. See Repeat below.
        var nations = new HashSet<string>();
        var citation = -1;
        for (var node = booth.papers.h; node != null; node = node.next)
        {
            if (node.item?.TryCast<play.day.booth.Paper>() is not { } paper) continue;
            if (!string.IsNullOrEmpty(paper.def.nation)) nations.Add(paper.def.nation);
            citation = System.Math.Max(citation, CitationNumber(paper.idWithIndex));
        }

        // Go through all papers, from node to node.
        for (var node = booth.papers.h; node != null; node = node.next)
        {
            var paper = node.item?.TryCast<play.day.booth.Paper>();
            if (paper == null) continue;
            var item = paper.deskItem;
            // Skip what the player can't see: hidden, or already handed over.
            if (item.get_isHidden() || item.get_isHiding() || item.get_isGiving() || item.get_wasGiven()) continue;

            if (paper.def.id == "Transcript") AddTranscript(paper);
            else AddPaper(paper);
        }
        transcript = spoken.ToString().Replace("\r", "");  // AppendLine adds an extra character on Windows
        // The rules come first, then the rest. Distinct = no doubles.
        return "## Rules in effect today\n" + Confiscation(env) + "- " + string.Join("\n- ", rules.Distinct()) + "\n" + text.ToString().Replace("\r", "");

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

        // Adds what was said, as the machine in the booth prints it. Only the sentences that can be compared with
        // something: the others are in the conversation already. It has to be their own words. The game also knows
        // what they mean ("a few weeks" is 1 month), but a player isn't told that.
        void AddTranscript(play.day.booth.Paper paper)
        {
            var sentences = new List<(string Path, string Text)>();
            for (var p = 0; p < paper.def.pages.length; p++)
            {
                var marks = paper.def.pages.__get(p).TryCast<data.Page>()!.marks;  // __get(p) is how the game's own lists are read
                for (var m = 0; m < marks.length; m++)
                {
                    // Every line is a fact with a number (Speech3). The game knows which ones are an answer, e.g. Speech/Purpose.
                    if (marks.__get(m)?.TryCast<data.Mark>()?.getFactId() is not { } line || !line.StartsWith("Speech")) continue;
                    var path = boothEnv.getTranscriptFactPath(line);
                    var words = boothEnv.getLocalizedText(paper.idWithIndex, line);
                    if (string.IsNullOrEmpty(path) || string.IsNullOrWhiteSpace(words)) continue;
                    if (words.StartsWith("@")) continue;  // the inspector's own words, e.g. "This entry permit purpose does not match."
                    sentences.Add((path, words));
                }
            }
            if (sentences.Count == 0) return;
            spoken.AppendLine("## Transcript (what was said in the booth)");
            foreach (var (path, words) in sentences) AddLine(path, words, spoken);
        }

        // Whether to print this page in every question. She got every page once, when it was opened, so the
        // whole bulletin and rulebook aren't repeated. Only what is needed for this traveller is.
        bool Repeat(string id, string page) => id switch
        {
            "Bulletin" => page == "criminals",
            // Its rules are at the top of the text already
            "Rules" => Settings.RepeatRules && nations.Any(n => PageOf(n) == page),
            // She hears about a citation when it is printed, unless she hears nothing but the questions
            _ => CitationNumber(id) == -1 || (Settings.Hints || !Settings.FreeActions) && CitationNumber(id) == citation  // only the newest citation
        };

        // The rulebook page of a country, e.g. region-ar for Arstotzka
        static string PageOf(string nation) => "region-" + nation[..2].ToLowerInvariant();

        // Adds everything that can be read on one paper.
        void AddPaper(play.day.booth.Paper paper)
        {
            var id = paper.idWithIndex;
            var nav = new play.day.PaperNav(boothEnv, paper.def, id);  // knows which pages it has
            var notes = new List<string>(); // things the player sees that aren't text
            // An opened passport gets its country as a line of its own, see below
            var opensWithCountry = id == "Passport" && !string.IsNullOrEmpty(paper.def.nation) && !paper.deskItem.get_isInFiler() &&
                Pages(env, paper).Any(p => Auto.IsShown(paper, p.Page, p.Text));
            if (!string.IsNullOrEmpty(paper.def.nation) && !opensWithCountry) notes.Add($"country on the cover: {CountryOf(paper)}");
            if (paper.deskItem.get_isInFiler()) notes.Add("in the confiscation drawer");
            else if (paper.def.stampable)
                notes.Add(id == "Passport" ? "has room for your visa stamp" : id.StartsWith("SeizureSlip") ? "slip to stamp instead of the confiscated passport" : "blank visa slip to stamp, for denials only");
            if (notes.Count > 0) text.AppendLine($"## {id}\n- {string.Join("\n- ", notes)}");
            var heading = notes.Count > 0 ? id : "";  // the last heading, so the same one isn't printed twice
            var (opened, closed) = (false, false);  // are there pages with text that she has seen, and that she hasn't?
            // Go through the pages...
            for (var p = 0; p < paper.def.pages.length; p++)
            {
                if (!nav.hasPage(p)) continue; // e.g. rulebook pages for later days
                var lines = Lines(boothEnv, paper, p);
                if (lines.Count == 0) continue;
                if (!Auto.IsShown(paper, p, PageText(lines))) { closed = true; continue; }
                opened = true;
                var about = id.StartsWith("Citation") ? " (your mistake with an EARLIER traveller, not this one)" : "";
                // Words on her own things, such as a flyer, she has read when she got it
                var print = Repeat(id, PageName(paper, p)) && (Auto.IsTheirs(paper) || lines.Any(l => l.Path != null));
                if (print && heading != Title(paper, p) + about) text.AppendLine($"## {heading = Title(paper, p) + about}");
                if (opensWithCountry) AddLine(Country, CountryOf(paper));
                foreach (var (name, value) in Tidy(lines))
                {
                    // The drawer is closed, so nothing in there can be selected
                    var path = paper.deskItem.get_isInFiler() ? null : name;
                    // What is in the drawer belongs to somebody else
                    var look = paper.deskItem.get_isInFiler() ? null : Looks.Picture(boothEnv, path, value);
                    // A seal that isn't there can't be selected, so then the paper itself is compared with the rule
                    if (look == Looks.NoSeal && boothEnv.autoCanInspectFactPath(id)) facts.Add(id);
                    // Without its name she can't see which date is which, so then the last part of it comes in front
                    var label = path == null && name != null && value != "(picture)" ? name[(name.LastIndexOf('/') + 1)..] + ": " : "";
                    if (print) AddLine(path, label + (look ?? value));
                    else if (path != null && boothEnv.autoCanInspectFactPath(path)) facts.Add(path);  // she can still inspect it
                    // Story.cs may want to remember what a note said.
                    if (about == "" && (id.Contains("Note") || path != null && path.EndsWith("/Message"))) Story.Note(id, value);
                    if (path != null && path.StartsWith("Rules/Rule")) rules.Add($"[{path}] {value}");
                }
            }
            if (opened && closed) text.AppendLine($"- {id}: not opened completely, so you don't know everything that is on it");
        }

        // Adds one line. With its [name] in front if it can be selected in inspect mode.
        void AddLine(string? path, string? value, StringBuilder? to = null)
        {
            to ??= text;
            if (string.IsNullOrWhiteSpace(value)) return;
            value = OneLine(value);
            if (path != null && boothEnv.autoCanInspectFactPath(GameName(path)))
            {
                facts.Add(path);
                to.AppendLine($"- [{path}] {value}");
            }
            else to.AppendLine($"- {value}");
        }
    }

    // Today's date, as on the clock.
    public static string Date(AutoEnv env) => env.get_booth().boothEnv().getFactValueText("Bulletin/NowDate", "");

    // Only the rules, without the names for inspect mode.
    public static HashSet<string> Rules(AutoEnv env) => Describe(env, new()).Split("\n## Booth")[0].Split('\n')
        .Where(l => l.StartsWith("- [Rules/")).Select(l => l[(l.IndexOf(']') + 1)..].Trim()).ToHashSet();

    // 0 for "Citation", 2 for "Citation_2", and -1 for other papers.
    static int CitationNumber(string id) => !id.StartsWith("Citation") ? -1
        : int.TryParse(id[(id.LastIndexOf('_') + 1)..], out var number) ? number : 0;

    // Everything that can be read on one page: the text, and the name to use in inspect mode (or null).
    static List<(string? Path, string Value)> Lines(play.day.BoothEnv boothEnv, play.day.booth.Paper paper, int p)
    {
        var id = paper.idWithIndex;
        var lines = new List<(string?, string)>();
        var page = paper.def.pages.__get(p).TryCast<data.Page>()!;
        var nav = new play.day.PaperNav(boothEnv, paper.def, id);
        // Every text, picture or seal on a page is one "mark".
        for (var m = 0; m < page.marks.length; m++)
        {
            var mark = page.marks.__get(m)?.TryCast<data.Mark>();
            if (mark == null || mark.link is "#next" or "#prev") continue;  // links to turn the page
            if (!string.IsNullOrEmpty(mark.link) && !mark.link.StartsWith("#") && !nav.hasPageFromId(mark.link)) continue;  // not in the book yet, so not printed either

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
                value = Print.Text(paper.def.id, fact) ?? "(picture)";
            }
            if (string.IsNullOrWhiteSpace(value)) continue;

            // The name to use in inspect mode, or null if this can't be selected.
            var target = mark.getProxiedFactId();
            var path = target == null || !mark.inspectable ? null : $"{id}/{boothEnv.getRemappedFactId(target)}";
            // The title of a plaque has a name of the game itself (%Game/PlaqueOneTitle), and says nothing about a traveller
            if (path != null && path.Contains('%')) path = null;
            if (value == "(picture)" && (path == null || !boothEnv.autoCanInspectFactPath(path))) continue;
            if (!lines.Contains((path, value))) lines.Add((path, value));
        }
        // The words that are drawn into the page itself
        if (Print.Text(paper.def.id, page.id) is { } print) lines.Add((Print.IsFact(paper.def.id) ? id : null, print));
        return lines;
    }

    // The text of a page without the names, to recognise a page she has seen before.
    static string PageText(List<(string? Path, string Value)> lines) => string.Join("|", lines.Select(l => l.Value));

    // What to tell her of a page: without page numbers such as 1/2, and with words that are printed under each other in one line.
    static List<(string? Path, string Value)> Tidy(List<(string? Path, string Value)> lines)
    {
        var result = new List<(string? Path, string Value)>();
        foreach (var (path, value) in lines)
        {
            if (path == null && System.Text.RegularExpressions.Regex.IsMatch(value.Trim(), @"^\d+ ?/ ?\d+$")) continue;
            // On the map of the rulebook this name takes two lines
            if (path == null && value.Trim() == "Federation" && result.Count > 0 && result[^1] is (null, var last) && last.Trim() == "United")
                result[^1] = (null, "United Federation");
            else result.Add((path, value));
        }
        return result;
    }

    // The numbers and texts of all pages of this paper that have something to read.
    public static List<(int Page, string Text)> Pages(AutoEnv env, play.day.booth.Paper paper)
    {
        var boothEnv = env.get_booth().boothEnv();
        var nav = new play.day.PaperNav(boothEnv, paper.def, paper.idWithIndex);
        return Enumerable.Range(0, paper.def.pages.length).Where(p => nav.hasPage(p))
            .Select(p => (p, PageText(Lines(boothEnv, paper, p)))).Where(p => p.Item2 != "").ToList();
    }

    // The pages of the rulebook with real rules on them: no pictures, and no table of contents.
    public static List<(int Page, string Text)> RulePages(AutoEnv env, play.day.booth.Paper rules) => Pages(env, rules).Where(p =>
        Printed(rules, p.Page) != null || Lines(env.get_booth().boothEnv(), rules, p.Page).Any(l => l.Path != null && l.Value != "(picture)")).ToList();

    // What Neuro is told when a page appears on the desk.
    public static string Read(AutoEnv env, play.day.booth.Paper paper, int page)
    {
        var boothEnv = env.get_booth().boothEnv();
        var country = paper.idWithIndex == "Passport" && !string.IsNullOrEmpty(paper.def.nation) ? $"- [{Country}] {CountryOf(paper)}\n" : "";
        return $"You look at {Title(paper, page)}. It says:\n{country}" + string.Join("\n", Tidy(Lines(boothEnv, paper, page))
            .Select(l => $"- {(l.Path == null ? "" : $"[{l.Path}] ")}{OneLine(Looks.Picture(boothEnv, l.Path, l.Value) ?? l.Value)}"));
    }

    // The game's name for a page, such as "basic". Empty or "none" if there is only one.
    static string PageName(play.day.booth.Paper paper, int page) => paper.def.pages.__get(page).TryCast<data.Page>()!.id;

    // The words that are drawn into this page, or null.
    public static string? Printed(play.day.booth.Paper paper, int page) => Print.Text(paper.def.id, PageName(paper, page));

    // For example "Rules (page basic)".
    static string Title(play.day.booth.Paper paper, int page)
    {
        var name = PageName(paper, page);
        return paper.idWithIndex + (string.IsNullOrEmpty(name) || name == "none" ? "" : $" (page {name})");
    }

    // Takes the line breaks out of a text.
    static string OneLine(string text) => text.Replace("<br>", " ").Replace("\r", "").Replace("\n", " ").Trim();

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
            var members = facts.Where(f => group.hasPath(GameName(f))).ToList();  // the facts of this group that are here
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
    // nation: the country on the passport. purposes: why they come, as they said and as on their papers.
    public static Dictionary<string, Command> Useful(Dictionary<string, Command> all, HashSet<string> facts, HashSet<string> unusable,
        string? nation, List<string> purposes)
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
            // The country only says something about rules for a country, and about the country on another paper
            if (a == Country && !IsCountryRule(b) && !b.EndsWith("/Nation") && b != "SecondPassport") return true;
            var isDate = a is "Booth/Clock" or "Bulletin/NowDate" or "Rules/RuleNeedCurrentDocs";
            if (isDate && b.EndsWith("/Duration")) return true;
            // What they said first, and how they corrected it after a question
            if (a.StartsWith("Speech/") && b.StartsWith("Traveler/")) return true;
            if (isDate && a != "Booth/Clock" && clock) return true; // same check as with the clock
            if (IsSearchRule(a)) return searched || b != "Booth/Face";  // only useful with the face, and only before the search
            if (a == "IdentityRecord/Alias" && b == "IdentityRecord/Name") return true; // always differ
            // "Workers must have a work pass" says nothing about a tourist
            if (a == "Booth/Counter" && !AppliesTo(b)) return true;
            if (a == "DiplomaticAuth/AccessNations" && b == "Rules/RuleNeedDiplomaticAuth") return true; // the list of countries is the better check
            // A whole paper: only for a missing seal, and for the few that say something as a whole
            if (!a.Contains('/') && b != "Rules/SealRequired" && (!Print.IsFact(a) || b == "Booth/Counter")) return true;
            if (a.StartsWith("Photo/") && b.StartsWith("Photo/")) return true; // two sides of the same person
            if (a.StartsWith("Ezic")) return true; // a secret note, not a document
            // Every picture is compared with the person, so not with each other too
            if (face && IsPicture(a) && (IsPicture(b) || b == "Passport/Gender")) return true;
            // The same for names and numbers, with the passport
            if (!a.StartsWith("Passport/") && !b.StartsWith("Passport/") && !Special(a) && !Special(b) &&
                Field(a) is "Name" or "IdNumber" or "BirthDate" && Field(a) == Field(b) && facts.Contains("Passport/" + Field(a))) return true;
            if (a == "Rules/IssuingCity") return facts.Any(f => f.StartsWith("Rules/") && f.EndsWith("-IssuingCities"));  // the list per country is better
            // The person in the booth is a better check than the photo
            if (a == "Passport/Face" && b == "Passport/Gender") return face;
            return a == "Booth/Counter" && IsHere(b, facts); // "is it missing?" while it is on the desk
        }

        // Whether a rule is about people like this one, going by its text in the rulebook. If in doubt: yes.
        bool AppliesTo(string rule)
        {
            var native = nation == "Arstotzka";
            bool Comes(string purpose) => !native && (purposes.Count == 0 || purposes.Contains(purpose));
            if (string.IsNullOrEmpty(nation)) return true;
            return rule switch
            {
                "Rules/RuleNeedIdCard" => native,
                "Rules/RuleNeedWorkPermit" => Comes("work"),
                "Rules/RuleNeedDiplomaticAuth" => Comes("diplomat"),
                "Rules/RuleNeedAsylumGrant" => Comes("asylum"),
                // Diplomats and asylum seekers have their own papers instead of these
                "Rules/RuleNeedEntryPermit" or "Rules/RuleNeedEntryTicket" or "Rules/RuleNeedAccessPermit" or "Rules/RuleNeedIdSupplement"
                    => !native && !purposes.Contains("diplomat") && !purposes.Contains("asylum"),
                _ => true
            };
        }

        static string Field(string fact) => fact[(fact.LastIndexOf('/') + 1)..];  // the part after the last /
        static bool Special(string fact) => fact.StartsWith("Speech/") || fact.StartsWith("IdentityRecord/");
        // A picture or description of the traveller, but not the traveller
        static bool IsPicture(string fact) => fact != "Booth/Face" && (Field(fact) is "Face" or "HeadFront" or "Description" || fact.StartsWith("Bulletin/Criminal"));
    }

    // Why this person comes, in small letters: what they said and what is on their papers.
    public static List<string> Purposes(AutoEnv env, HashSet<string> facts) => facts.Where(f => f.EndsWith("/Purpose"))
        .Select(f => env.get_booth().boothEnv().getFactValueText(f, "")?.Trim().ToLowerInvariant() ?? "").Where(p => p != "").Distinct().ToList();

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

    // "No entry from Impor", "Arstotzkan citizens only", "Detain all Kolechians"
    static bool IsCountryRule(string fact) => fact == "Rules/RuleArstotzkaOnly" ||
        fact.StartsWith("Rules/RuleNo") && fact != "Rules/RuleNoContraband" || fact.StartsWith("Rules/RuleDetain");

    // "All Kolechians must be searched"
    public static bool IsSearchRule(string fact) => fact.StartsWith("Rules/RuleSearch");

    // True if this belongs to the traveller, and not to the rulebook, the news or the clock.
    static bool AboutTraveller(string fact) =>
        !fact.StartsWith("Rules/") && !fact.StartsWith("Bulletin/") && fact != "Booth/Clock";

    // A shortcut: lets us write booth.boothEnv(). "this" adds a function to someone else's class.
    static play.day.BoothEnv boothEnv(this play.day.booth.Booth booth) => booth.get_boothEnv();
}
