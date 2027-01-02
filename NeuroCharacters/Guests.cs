// Visitors who sign up while the game is running, for example from a Discord command. Nothing in the game's files changes:
// they only exist in memory. Each one is two files in the guests folder, and the picture has to be there first:
//   <any name>.png    their picture, any size. It becomes the head of a drawn person (.jpg works too)
//   <any name>.json   { "name": "Gary" (without a last name, or without any name, the game makes one up), "country": "Obristan", "line": "...", "approved": "...", "denied": "..." }
//                         and if you want "sex": "M" or "F", what the passport says,
//                         and "mistakes": ["name", "photo"], from the list below. The game uses one that is possible on that day
// The mod writes today.json there: the day, its rules, and which mistakes are possible for foreigners and for people from Arstotzka.
// Once they have been at the booth, both files go to guests/done. Files with a mistake go to guests/failed, and the log says why.
// When they leave, guests/done also gets <the same name>.result: { "result": "approved", "denied", "detained" or "left", "day": 5 }
using System.Text;
using System.Text.Json;
using HarmonyLib;
using UnityEngine;

class GuestDoor : MonoBehaviour
{
    public GuestDoor(IntPtr pointer) : base(pointer) { }

    float next;
    void Update()
    {
        if (Time.realtimeSinceStartup < next) return;
        next = Time.realtimeSinceStartup + 1;
        try { Guests.Look(); }
        catch (Exception e) { Plugin.Logger.LogError($"guests: {e}"); next += 30; }
    }
}

[HarmonyPatch(typeof(play.day.BoothEnv), "clearTraveler")]
static class TravelerLeavesPatch
{
    static void Prefix(play.day.BoothEnv __instance)
    {
        try { Guests.Left(__instance); }
        catch (Exception e) { Plugin.Logger.LogError($"guests: {e}"); }
    }
}

static class Guests
{
    class Form
    {
        public string? name { get; set; }
        public string? country { get; set; }
        public string? line { get; set; }
        public string? approved { get; set; }
        public string? denied { get; set; }
        public string? sex { get; set; }
        public string[]? mistakes { get; set; }
    }

    public static string Folder = "";
    static play.day.Day? day;
    static play.day.DayRun? run;
    static int lastPlace, number;
    static readonly HashSet<string> seen = new();   // files that were read already
    static readonly Dictionary<Character, string> waiting = new();  // who still has to come, and their file
    static readonly HashSet<Character> queued = new();  // who has a place in the queue of today

    static readonly string[] countries = { "Arstotzka", "Antegria", "Impor", "Kolechia", "Obristan", "Republia", "UnitedFed" };

    // What can be wrong with their papers, and the names that the game has for it (Errors.txt).
    static readonly Dictionary<string, string> mistakes = new()
    {
        ["name"] = "-WrongName<",
        ["photo"] = "-WrongFaceError<",
        ["expired"] = "-(Expired|WrongExpiration|WrongUseDate|WrongEndDate)<",
        ["missing"] = "-Missing<",
        ["number"] = "-WrongId<",
        ["story"] = "<speech>",       // says something else than the papers about their trip
        ["hide"] = "<contraband>",    // something under their clothes, as soon as people can be searched
        ["seal"] = "-WrongSeal<",     // as soon as there are forgeries
    };

    // Without a choice it's a surprise, like for the other characters. "honest" is a choice too. Who picks more than one gets one of them.
    static string Mistakes(string[]? chosen)
    {
        var wrong = (chosen ?? System.Array.Empty<string>()).Distinct().Where(mistakes.ContainsKey).Select(m => mistakes[m]).ToList();
        if (chosen?.Contains("honest") != true && wrong.Count == 0) return "\t= error\n\t\tx 1 --\n\t\tx 2 <generic> <missing> <speech>\n";
        var honest = chosen!.Contains("honest") ? "\t\tx 1 --\n" : "";
        return "\t= error\n" + honest + (wrong.Count == 0 ? "" : $"\t\tx {wrong.Count} {string.Join(" ", wrong)}\n");
    }

    // A day starts. Who didn't get their turn yesterday gets a new place.
    public static void NewDay(play.day.Day newDay, play.day.DayRun newRun)
    {
        (day, run, lastPlace) = (newDay, newRun, 0);
        queued.Clear();
        told = false;
        Start();  // the rules of the day before
    }

    static bool told;  // whether today.json is about this day
    static string TodayFile => Path.Combine(Folder, "today.json");
    public static void Start() { if (File.Exists(TodayFile)) File.Delete(TodayFile); }

    // Not on the first days: then the game explains itself
    static bool Fits(play.day.Day day) => day.id >= 3 && day.endless == null && day.travelerIds != null;

    // Writes down what people need to know to choose: the rules of today, as they are in the rulebook, and what can be wrong today.
    static void Tell(play.day.Day day, play.day.DayRun run)
    {
        told = true;
        var book = run.db.factLib.getFacts("Rules");
        var (foreigner, native) = (Somebody("Obristan"), Somebody("Arstotzka"));
        var rules = foreigner.data.get("RULES").ToString()!.Split(';').Where(r => r != "").Select(r => book.getValueText("Rules/" + r, "")).Where(r => r != "").ToList();
        if (day.confiscationId is { Length: > 0 } taken && run.db.factLib.getConfiscationRuleDesc(taken) is { Length: > 0 } rule) rules.Add(rule);
        var today = new { day = day.id, game = Environment.ProcessId, rules, foreign = Possible(foreigner), home = Possible(native) };
        Directory.CreateDirectory(Folder);
        File.WriteAllText(TodayFile + ".part", JsonSerializer.Serialize(today));
        File.Move(TodayFile + ".part", TodayFile, true);
        Plugin.Logger.LogInfo($"guests: told the rules of day {day.id}");

        // What the game would know about somebody from there. They never come.
        data.ErrorContext Somebody(string country)
        {
            var id = "NOBODY_" + country;
            if (run.db.travelerLib.getRootNode().findNode(id) == null) AddPerson(run, id, Describe(id, "", country, "Hello.", "", "", "M", Mistakes(new[] { "honest" })));
            return day.makeErrorContext(new play.day.TravelerContext(run.db, run.storyState, id, day.facts).makeTravelerSpec(new app.Rand(1)));
        }
        string[] Possible(data.ErrorContext person) => mistakes.Where(m => run.db.errorLib.getErrorsForContext(m.Value, person).length > 0).Select(m => m.Key).ToArray();
    }

    // Adds somebody to the game's list of people.
    static void AddPerson(play.day.DayRun run, string id, string text)
    {
        var people = run.db.travelerLib.getRootNode();
        var lines = new Array();
        foreach (var l in text.TrimEnd('\n').Split('\n')) lines.push(l);
        var person = new data.Node();
        person.consume(lines, 0, 0);  // the game's own way to read its list
        people.nodes.add(person);
        if (people.findNode(id) == null) throw new Exception("the game didn't take them");
    }

    public static void Look()
    {
        if (day != null && run != null && !told && Fits(day)) Tell(day, run);
        if (!Directory.Exists(Folder)) return;
        foreach (var file in Directory.GetFiles(Folder, "*.json").Where(f => f != TodayFile).OrderBy(File.GetLastWriteTimeUtc))
            if (seen.Add(file))
                try { Read(file); }
                catch (Exception e)
                {
                    Plugin.Logger.LogError($"guest {Path.GetFileName(file)}: {e.Message}");
                    PutAway(file, "failed");
                }
        // Their form was taken away (/reset in Discord): somebody else gets their place
        foreach (var guest in waiting.Where(w => !File.Exists(w.Value)).Select(w => w.Key).ToList())
        {
            waiting.Remove(guest);
            if (queued.Remove(guest) && day?.travelerIds != null)
                for (var i = day.numMadeTravelers; i < day.travelerIds.length; i++)
                    if (day.travelerIds.__get(i)?.ToString() == guest.Id) day.travelerIds.__set(i, "GENERIC");
            Plugin.Logger.LogInfo($"{guest.Id} doesn't come anymore");
        }
        foreach (var guest in waiting.Keys.Where(g => !queued.Contains(g)).ToList())
            try { Queue(guest); }
            catch (Exception e)
            {
                Plugin.Logger.LogError($"{guest.Id} can't come: {e.Message}");
                if (waiting.Remove(guest, out var file)) PutAway(file, "failed");
            }
    }

    static void Read(string file)
    {
        var form = JsonSerializer.Deserialize<Form>(File.ReadAllText(file)) ?? throw new Exception("empty");
        var country = countries.FirstOrDefault(c => c.Equals(form.country?.Replace(" ", "").Replace("UnitedFederation", "UnitedFed"), StringComparison.OrdinalIgnoreCase)) ?? throw new Exception($"unknown country {form.country}");
        // The game writes names as First-Last, so there can't be another - in them
        var names = Clean(form.name, 25).Replace("-", " ").Split(" ", 2, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        names = names.Select(n => new string(n.Where(c => char.IsLetter(c) || c is ' ' or '\'').Take(12).ToArray()).Trim()).Where(n => n != "").ToArray();
        var line = Clean(form.line, 70);
        if (line == "") throw new Exception("no line");
        var picture = new[] { ".png", ".jpg" }.Select(e => Path.ChangeExtension(file, e)).FirstOrDefault(File.Exists) ?? throw new Exception("no picture");
        var (face, body, back) = Draw(File.ReadAllBytes(picture));
        var id = $"GUEST_{++number}";
        var text = Describe(id, names.Length == 0 ? "" : $"{names[0]}-{(names.Length > 1 ? names[1] : "")}", country, line, Clean(form.approved, 70), Clean(form.denied, 70), form.sex is "M" or "F" ? form.sex : number % 2 == 0 ? "F" : "M", Mistakes(form.mistakes));
        waiting[new Character { Folder = id, Id = id, Text = text, Guest = true, Last = -1, Png = face, BodyPng = body, BackPng = back }] = file;
        Plugin.Logger.LogInfo($"{id} signed up: {string.Join(" ", names)} from {country}");
    }

    // Only what is normal text. Signs like $ ; @ # and new lines are commands in the game's list of people.
    static string Clean(string? text, int longest)
    {
        var clean = new string((text ?? "").Select(c => char.IsWhiteSpace(c) ? ' ' : c).Where(c => c < 0x180 && char.IsLetterOrDigit(c) || " .,!?'-:()%+".Contains(c)).ToArray());
        clean = string.Join(" ", clean.Split(' ', StringSplitOptions.RemoveEmptyEntries));
        return clean.Length <= longest ? clean : clean[..longest].TrimEnd();
    }

    // The same as in the character.txt files. The game makes their papers, which can be right or wrong.
    static string Describe(string id, string name, string country, string line, string approved, string denied, string sex, string error)
    {
        var text = new StringBuilder($"{id}\n\t= nation {country}\n\t= gender {sex}\n{(name == "" ? "" : $"\t= name {name}\n")}{error}");
        if (country == "Kolechia") text.Append("\t? Day/Rules has RuleSearchKolechia\n\t\t= error Rules-SearchKolechia\n");
        if (country != "Arstotzka") text.Append("\t= purpose visit\n");
        text.Append("\t> Intro-Replace\n");
        // Their own words first, so the last thing they say about their trip is what the game compares with their papers
        text.Append($"\t\t\" {line}\n");
        if (country != "Arstotzka") text.Append("\t\t\" $ask-purpose\n\t\t\" $state-purpose\n\t\t\" $ask-duration\n\t\t\" $state-duration\n");
        if (approved != "") text.Append($"\t> Approved\n\t\t\" {approved}\n");
        if (denied != "") text.Append($"\t> Denied\n\t\t\" {denied}\n");
        return text.ToString();
    }

    // Adds them to the game's list of people and to the queue of today.
    static void Queue(Character guest)
    {
        if (day == null || run == null || !Fits(day)) return;
        if (run.db.travelerLib.getRootNode().findNode(guest.Id) == null) AddPerson(run, guest.Id, guest.Text);
        if (!Characters.All.Contains(guest)) Characters.All.Add(guest);
        // One behind the next person, with somebody else between two guests. Not between the bomb and the guard who helps with it.
        var place = System.Math.Max(day.numMadeTravelers + 1, lastPlace + 2);
        while (day.travelerIds.length < place) day.travelerIds.push("GENERIC");
        if (place < day.travelerIds.length && day.travelerIds.__get(place)?.ToString() == "PRISON_GUARD_BOMB") place++;
        day.travelerIds.insert(place, guest.Id);
        lastPlace = place;
        queued.Add(guest);
        Plugin.Logger.LogInfo($"{guest.Id} comes on day {day.id}, number {place + 1} in the queue. {day.numMadeTravelers} were here already");
    }

    // They are at the booth.
    public static void Came(Character guest)
    {
        if (!waiting.Remove(guest, out var file)) return;
        PutAway(file, "done");
        atBooth = (guest.Id, Path.Combine(Folder, "done", Path.GetFileNameWithoutExtension(file)));
    }

    static (string Id, string File) atBooth = ("", "");

    // They leave the booth. Anybody can see this: a stamp, or the guards who take them away.
    public static void Left(play.day.BoothEnv env)
    {
        if (atBooth.Id == "" || env.traveler?.specId != atBooth.Id) return;
        var stamp = env.facts.getValueText("Traveler/Approval", "");
        var result = env.traveler.detained ? "detained" : stamp == "APPROVED" ? "approved" : stamp == "DENIED" ? "denied" : "left";
        // Under another name until it is complete, because the bot may be looking
        File.WriteAllText(atBooth.File + ".part", JsonSerializer.Serialize(new { result, day = env.day.id }));
        File.Move(atBooth.File + ".part", atBooth.File + ".result", true);
        Plugin.Logger.LogInfo($"{atBooth.Id} was here: {result}");
        atBooth = ("", "");
    }

    static void PutAway(string file, string where)
    {
        var to = Directory.CreateDirectory(Path.Combine(Folder, where)).FullName;
        foreach (var old in Directory.GetFiles(Folder, Path.GetFileNameWithoutExtension(file) + ".*")) File.Move(old, Path.Combine(to, Path.GetFileName(old)), true);
    }

    static Color32 Colour(byte r, byte g, byte b, byte a) => new() { r = r, g = g, b = b, a = a };

    // A person with the picture as their head: the face at the booth, and the whole person from the front and the back.
    static (byte[] Face, byte[] Body, byte[] Back) Draw(byte[] picture)
    {
        var texture = new Texture2D(2, 2, TextureFormat.RGBA32, false, false);
        if (!ImageConversion.LoadImage(texture, picture)) throw new Exception("the picture can't be read");
        var (w, h) = (texture.width, texture.height);
        Color32[] pixels = texture.GetPixels32();  // the first row is the bottom one
        UnityEngine.Object.Destroy(texture);
        var size = System.Math.Min(w, h);
        // Their clothes get the colour of the picture, but darker
        double r = 0, g = 0, b = 0, n = 1;
        foreach (var p in pixels) if (p.a > 128) (r, g, b, n) = (r + p.r, g + p.g, b + p.b, n + 1);
        Color32 Shade(double part) => Colour((byte)(r / n * part + 15), (byte)(g / n * part + 15), (byte)(b / n * part + 15), 255);
        var (coat, dark, edge) = (Shade(.5), Shade(.3), Colour(40, 32, 34, 255));

        // u and v are -1 to 1 within the head
        Color32 Head(double u, double v, bool front)
        {
            if (u * u + v * v > .9) return edge;
            if (!front) return dark;
            var x = (int)(w / 2.0 + u * size / 2);
            var y = (int)(h / 2.0 - v * size / 2);
            var p = pixels[System.Math.Clamp(y, 0, h - 1) * w + System.Math.Clamp(x, 0, w - 1)];
            byte Mix(byte c, byte under) => (byte)((c * p.a + under * (255 - p.a)) / 255);  // see-through pictures get a background
            return Colour(Mix(p.r, 214), Mix(p.g, 200), Mix(p.b, 194), 255);
        }

        byte[] Paint(int width, int height, Func<double, double, Color32> colour)
        {
            var to = new Color32[width * height];
            for (var y = 0; y < height; y++)
                for (var x = 0; x < width; x++) to[(height - 1 - y) * width + x] = colour(x + .5, y + .5);
            var result = new Texture2D(width, height, TextureFormat.RGBA32, false, false);
            result.SetPixels32(to);
            byte[] png = ImageConversion.EncodeToPNG(result);
            UnityEngine.Object.Destroy(result);
            return png;
        }

        var nothing = Colour(0, 0, 0, 0);
        var face = Paint(600, 480, (x, y) =>
        {
            var (u, v) = ((x - 300) / 150, (y - 190) / 150);
            if (u * u + v * v <= 1) return Head(u, v, true);
            var side = System.Math.Abs(x - 300);
            var top = 335 + 70 * System.Math.Pow(side / 215, 3);  // the shoulders go down to the sides
            if (side > 215 || y < top) return nothing;
            if (side > 207 || y < top + 8) return edge;
            if (side < (y - 300) * .35) return side < 5 ? edge : dark;  // the open collar
            return coat;
        });
        byte[] Whole(bool front) => Paint(400, 736, (x, y) =>
        {
            var (u, v) = ((x - 208) / 90, (y - 100) / 90);
            if (u * u + v * v <= 1) return Head(u, v, front);
            var side = System.Math.Abs(x - 208);
            if (y > 185 && y < 460 && side < System.Math.Min(110, 60 + (y - 185) * 1.2)) return side is > 72 and < 77 ? edge : front && side < 3 ? edge : coat;
            if (y >= 460 && y < 700 && side is > 5 and < 70) return dark;
            return y >= 700 && y < 725 && side is > 3 and < 82 ? edge : nothing;
        });
        return (face, Whole(true), Whole(false));
    }
}
