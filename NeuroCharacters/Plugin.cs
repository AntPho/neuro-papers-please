// EXTRA CHARACTERS: adds people from the "characters" folder next to this mod to the game.
//
// Every character has a folder with these files:
//   character.txt  when they come, a line with ---, and then the character in the game's own format
//                  (the same as in its Travelers.txt). Without this file they only appear on photos.
//                    days 3-30    the days they can come
//                    chance 20    how likely that is on each of those days, in percent
//                    once no      yes = only one visit in every story, no = they can come back on another day
//   face.png       600 x 480 with a see-through background. The game's own people are 150 x 120.
//   body.png       only if you have it: the whole person, 400 x 736, for the photo of the scanner (100 x 184)
//   back.png       only together with body.png: the same person from the back. Without it the back is a dark shape
//
// A folder with head.txt and head.png only gives one of the game's own people another head. Their body and hat stay:
//   who     the start of the game's name for them, for example PRISON_GUARD for the guard Calensk
//   face    the start of the name of their face, so nobody else gets the head
//   width, left, top   where the head goes, in the game's picture of 150 x 120
//   hat     the first row below the hat. Everything above it stays in front of the new head
//   neck    the first row of the uniform. Between hat and neck, what is left of the old head is removed
// With lines.txt they also say other things:
//   in PRISON_GUARD0   the visit that the next lines are about
//   - Hello.           a line of the game that goes away
//   + Hi!              comes in its place. There can be more of these, or none. @ = the inspector says it
//   + Hi! | hi.wav     the same, with a sound file from the voice folder instead of the game's mumbling
//   +                  an empty one is a short pause
using System.Reflection;
using System.Text;
using BepInEx;
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP;
using HarmonyLib;

[BepInPlugin("you.papers.characters", "Neuro Characters", "0.3.0")]
public class Plugin : BasePlugin
{
    internal static ManualLogSource Logger = null!;

    public override void Load()
    {
        Logger = Log;
        // false = also in the pixel style of the game
        Characters.Smooth = Config.Bind("Look", "Smooth", true, "Show the pictures smooth instead of pixelated.").Value;
        Voice.Volume = Config.Bind("Sound", "VoiceVolume", 0.6f, "How loud the real voices are, 0 to 1. With 0 everybody mumbles like in the normal game.").Value;
        Characters.Load(Path.Combine(Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location)!, "characters"));
        new Harmony("you.papers.characters").PatchAll();
        // Visitors who sign up while the game runs: see Guests.cs
        Guests.Folder = Path.Combine(Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location)!, "guests");
        Guests.Start();
        AddComponent<GuestDoor>();
    }
}

class Character
{
    public string Folder = "";
    public string Id = "", Text = "";  // the game's name for this person, and the whole description
    public int First, Last, Chance;    // the days they can come, and how likely that is on each day
    public bool Once, Guest;           // Guest = signed up while the game was running
    public bool Visits => Id != "";    // false = only used for photos
    public byte[] Png = System.Array.Empty<byte>();
    public byte[]? BodyPng;            // the whole person, if there is a picture of that
    public byte[]? BackPng;            // the same from the back
    app.vis.Image? big, small, photo, body, back;

    // The pictures as the game wants them. Made when they are needed for the first time.
    // As many pixels as it gets on the screen: the game doesn't smooth pictures when it resizes them.
    public app.vis.Image Big => big ??= Resize(Png, Characters.Width * Characters.Scale, Characters.Height * Characters.Scale, false);
    public app.vis.Image Small => small ??= Resize(Png, Characters.Width, Characters.Height, true);
    public app.vis.Image Photo => photo ??= Print(Small);
    public app.vis.Image? Body => BodyPng == null ? null : body ??= Resize(BodyPng, 100, 184, true);
    public app.vis.Image? Back => BackPng == null ? null : back ??= Resize(BackPng, 100, 184, true);

    // The photo on documents: a few shades of one colour on a light background, like the game's own photos.
    static app.vis.Image Print(app.vis.Image from)
    {
        uint[] shades = { 0xFF4B3E3F, 0xFF766465, 0xFFA08D8C, 0xFFC6B5B1, 0xFFE9DDD6 };  // dark to light
        var to = from.clone();
        for (var y = 0; y < to.height; y++)
            for (var x = 0; x < to.width; x++)
            {
                var c = from.get(x, y);
                var light = ((c >> 16 & 255) * 30 + (c >> 8 & 255) * 59 + (c & 255) * 11) / 100;  // how bright we see it
                var shade = light < 75 ? 0 : light < 125 ? 1 : light < 165 ? 2 : light < 205 ? 3 : 4;
                to.set_nodirty(x, y, c >> 24 == 0 ? 0xFFD6C8C2 : shades[shade]);
            }
        return to.dirty();
    }

    // Makes a picture w x h. Every new pixel is the average of the old ones it covers.
    // hard = pixels are either there or not, like in the game's own people. Pixels are 0xAARRGGBB.
    internal static app.vis.Image Resize(byte[] png, int w, int h, bool hard)
    {
        var from = app.vis.Image.fromPng(haxe.io.Bytes.ofData(png));
        var (stepX, stepY) = ((double)from.width / w, (double)from.height / h);  // old pixels per new pixel
        var to = from.copy(new app.vis.Rect(0, 0, w, h));
        for (var y = 0; y < h; y++)
            for (var x = 0; x < w; x++)
            {
                double a = 0, r = 0, g = 0, b = 0;
                for (var v = (int)(y * stepY); v < (y + 1) * stepY && v < from.height; v++)
                    for (var u = (int)(x * stepX); u < (x + 1) * stepX && u < from.width; u++)
                    {
                        // How much of the old pixel lies within the new one, 0 to 1
                        var part = (System.Math.Min(u + 1, (x + 1) * stepX) - System.Math.Max(u, x * stepX)) *
                            (System.Math.Min(v + 1, (y + 1) * stepY) - System.Math.Max(v, y * stepY));
                        var c = from.get(u, v);
                        var weight = part * (c >> 24);
                        a += weight;
                        r += (c >> 16 & 255) * weight;
                        g += (c >> 8 & 255) * weight;
                        b += (c & 255) * weight;
                    }
                var alpha = a / (stepX * stepY);  // 0 to 255
                if (hard) alpha = alpha < 128 ? 0 : 255;
                to.set_nodirty(x, y, alpha < 1 ? 0 : (uint)alpha << 24 | (uint)(r / a) << 16 | (uint)(g / a) << 8 | (uint)(b / a));
            }
        return to.dirty();
    }
}

// Another head for one of the game's own people.
class Head
{
    readonly string who, face;
    readonly int width, left, top, hat, neck;
    readonly byte[] png;

    public Head(string folder)
    {
        var settings = File.ReadAllLines(Path.Combine(folder, "head.txt")).Select(l => l.Trim().Split(" ", 2)).Where(l => l.Length == 2).ToDictionary(l => l[0], l => l[1]);
        (who, face) = (settings["who"], settings["face"]);
        int Number(string name) => int.Parse(settings[name]);
        (width, left, top, hat, neck) = (Number("width"), Number("left"), Number("top"), Number("hat"), Number("neck"));
        png = File.ReadAllBytes(Path.Combine(folder, "head.png"));
    }

    public bool Fits(play.day.Traveler traveler) =>
        traveler.specId?.StartsWith(who) == true && traveler.face?.spec?.toString().StartsWith(face + "-") == true;

    // A copy of their picture with the new head on it.
    public app.vis.Image PutOn(app.vis.Image person)
    {
        var size = app.vis.Image.fromPng(haxe.io.Bytes.ofData(png));
        var height = width * size.height / size.width;
        var head = Character.Resize(png, width, height, true);
        var to = person.clone();
        for (var y = hat; y < to.height; y++)
            for (var x = 0; x < to.width; x++)
            {
                var (u, v) = (x - left, y - top);
                var c = u >= 0 && u < width && v >= 0 && v < height ? head.get(u, v) : 0;
                if (c >> 24 != 0 || y < neck) to.set_nodirty(x, y, c);  // 0 = nothing there
            }
        return to.dirty();
    }
}

static class Characters
{
    public const int Width = 150, Height = 120;  // the size of the game's people
    // How many pixels on the screen one pixel of the game gets. The game itself is 320 pixels high.
    public static readonly int Scale = System.Math.Clamp((int)System.Math.Round(UnityEngine.Screen.height / 320.0), 1, 4);
    public static bool Smooth;
    public static readonly List<Character> All = new();
    public static readonly List<Head> Heads = new();

    public static void Load(string folder)
    {
        if (!Directory.Exists(folder)) { Plugin.Logger.LogWarning($"no folder {folder}"); return; }
        foreach (var dir in Directory.GetDirectories(folder))
            try
            {
                if (File.Exists(Path.Combine(dir, "head.txt")))
                {
                    Heads.Add(new Head(dir));
                    if (File.Exists(Path.Combine(dir, "lines.txt"))) ReadLines(Path.Combine(dir, "lines.txt"));
                    Plugin.Logger.LogInfo($"{Path.GetFileName(dir)} gets another head");
                    continue;
                }
                var character = new Character { Folder = Path.GetFileName(dir), Png = File.ReadAllBytes(Path.Combine(dir, "face.png")) };
                All.Add(character);
                var body = Path.Combine(dir, "body.png");
                if (File.Exists(body)) character.BodyPng = File.ReadAllBytes(body);
                var back = Path.Combine(dir, "back.png");
                if (File.Exists(body) && File.Exists(back)) character.BackPng = File.ReadAllBytes(back);
                var file = Path.Combine(dir, "character.txt");
                if (!File.Exists(file)) { Plugin.Logger.LogInfo($"{Path.GetFileName(dir)} is only used for photos"); continue; }
                var parts = File.ReadAllText(file).Replace("\r", "").Split("\n---\n", 2);
                var settings = parts[0].Split("\n").Select(l => l.Split(" ", 2)).Where(l => l.Length == 2).ToDictionary(l => l[0], l => l[1].Trim());
                var days = settings["days"].Split("-").Select(int.Parse).ToArray();
                (character.First, character.Last, character.Chance) = (days[0], days[^1], int.Parse(settings["chance"]));
                character.Once = settings.GetValueOrDefault("once") == "yes";
                (character.Text, character.Id) = (parts[1].Trim('\n'), parts[1].Trim('\n').Split("\n")[0].Trim());
                Plugin.Logger.LogInfo($"{character.Id} can come on day {character.First}-{character.Last}");
            }
            catch (Exception e) { Plugin.Logger.LogError($"{dir}: {e.Message}"); }
    }

    public static Character? Find(play.day.Traveler? traveler) =>
        traveler == null ? null : All.FirstOrDefault(c => c.Id == traveler.specId);

    // What lines.txt changes: the visit, the old line, and the new ones.
    static readonly List<(string Visit, string Old, List<string> New)> swaps = new();
    static void ReadLines(string file)
    {
        var visit = "";
        foreach (var line in File.ReadAllLines(file).Select(l => l.Trim()))
            if (line.StartsWith("in ")) visit = line[3..];
            else if (line.StartsWith("- ")) swaps.Add((visit, line[2..], new()));
            else if (line == "+") swaps[^1].New.Add("");
            else if (line.StartsWith("+ "))
            {
                var parts = line[2..].Split(" | ", 2);
                swaps[^1].New.Add(parts[0]);
                if (parts.Length == 2) Voice.Add(visit, parts[0].TrimStart('@'), Path.Combine(Path.GetDirectoryName(file)!, "voice", parts[1]));
            }
    }

    // Swaps those lines in the game's list. A visit starts with its name at the beginning of a line.
    public static string SwapLines(string text)
    {
        var newline = text.Contains('\r') ? "\r\n" : "\n";
        var lines = text.Replace("\r", "").Split('\n').ToList();
        foreach (var (visit, old, instead) in swaps)
        {
            var start = lines.FindIndex(l => l.TrimEnd() == visit);
            var end = start < 0 ? -1 : lines.FindIndex(start + 1, l => l != "" && !char.IsWhiteSpace(l[0]));
            var at = start < 0 ? -1 : lines.FindIndex(start, l => l.Trim() == "\" " + old);
            if (at < 0 || end >= 0 && at > end) { Plugin.Logger.LogWarning($"{visit} doesn't say: {old}"); continue; }
            var indent = lines[at][..lines[at].IndexOf('"')];
            lines.RemoveAt(at);
            lines.InsertRange(at, instead.Select(l => l == "" ? $"{indent}\"" : $"{indent}\" {l}"));
        }
        return string.Join(newline, lines);
    }

    // Adds the characters to the game's own list of characters, while it is reading that.
    public static string Add(string text)
    {
        var newline = text.Contains('\r') ? "\r\n" : "\n";
        foreach (var c in All.Where(c => c.Visits)) text = text.TrimEnd() + newline + newline + c.Text.Replace("\n", newline) + newline;
        return text;
    }

    // Throws dice for a day: a number from 0 up to (not including) the limit. The same story, person and day
    // always give the same number, so loading a save again doesn't change who comes.
    static int Roll(int story, string id, int day, string what, int limit)
    {
        var hash = 2166136261;
        foreach (var letter in $"{story}/{id}/{day}/{what}") hash = (hash ^ letter) * 16777619;
        hash = (hash ^ hash >> 16) * 2246822507;
        hash = (hash ^ hash >> 13) * 3266489909;
        return (int)((hash ^ hash >> 16) % (uint)limit);
    }

    // What the game writes in the save. We add the number of the story, and the day on which each character came.
    static data.FactSet? facts;
    static int today;
    const string StoryFact = "Game/CharactersStory", CameFact = "Game/CharactersCame-";
    static int? Fact(string name) => facts!.has(name) && int.TryParse(facts.getValueText(name, ""), out var number) ? number : null;

    // Puts everyone who comes today somewhere in the queue.
    public static void Invite(play.day.Day day, play.day.DayRun run)
    {
        (facts, today) = (run.storyState.facts, day.id);
        // The game picks a new storySeed every time it starts, so keep the first one. A save from before this mod
        // doesn't have it yet: then its number comes from the name of the save, which stays the same too.
        if (Fact(StoryFact) is not { } story)
        {
            story = run.storyState.saveId is { Length: > 0 } save ? Roll(0, save, 0, "story", int.MaxValue) : run.storySeed;
            facts.setValueInt(StoryFact, story);
        }
        // For testing: NEURO_TEST_ROW=1 puts them at the front of the queue, in the order of their folders
        var row = Environment.GetEnvironmentVariable("NEURO_TEST_ROW") == "1" ? 0 : -1;
        foreach (var c in All.Where(c => c.Visits && !c.Guest && day.id >= c.First && day.id <= c.Last))
        {
            if (Roll(story, c.Id, day.id, "come", 100) >= c.Chance) continue;
            if (c.Once && Fact(CameFact + c.Id) < day.id) { Plugin.Logger.LogInfo($"{c.Id} was already here on day {Fact(CameFact + c.Id)}"); continue; }
            // Within the first 6, because the day may be over before the later ones get their turn. Never the very first:
            // on some days that is a guard or the boss, who comes in before the booth opens. If somebody with papers
            // takes that place, the game never calls the next person. And not between the bomb and the guard who helps with it.
            var places = Enumerable.Range(1, System.Math.Min(day.travelerIds.length, 5))
                .Where(p => p == day.travelerIds.length || day.travelerIds.__get(p)?.ToString() != "PRISON_GUARD_BOMB").ToArray();
            if (places.Length == 0) continue;
            var place = row >= 0 ? row++ : places[Roll(story, c.Id, day.id, "place", places.Length)];
            day.travelerIds.insert(place, c.Id);
            Plugin.Logger.LogInfo($"{c.Id} comes on day {day.id}, number {place + 1} in the queue (story {story})");
        }
    }

    // Which face belongs to which character. The scanner only gets the face, not the person.
    public static readonly Dictionary<IntPtr, Character> Faces = new();

    static Character? impostor;  // whose picture is used if the photo has to be wrong
    static readonly System.Random random = new();
    public static void Making(string? id)
    {
        (OwnFace, WrongPhoto) = (null, null);
        var current = All.FirstOrDefault(c => c.Visits && c.Id == id);
        var others = All.Where(c => current != null && !c.Guest && !c.Png.SequenceEqual(current.Png)).ToList();
        // For testing: NEURO_TEST_PHOTO=turtle always uses that one for wrong photos
        if (Environment.GetEnvironmentVariable("NEURO_TEST_PHOTO") is { Length: > 0 } wanted) others.RemoveAll(c => c.Folder != wanted);
        impostor = others.Count == 0 ? null : others[random.Next(others.Count)];
    }

    // Set once they are made: the game's name for their face, and the photo if theirs has to be wrong.
    public static string? OwnFace { get; private set; }
    public static app.vis.Image? WrongPhoto { get; private set; }
    public static void Made(play.day.Traveler traveler)
    {
        if (Find(traveler) is { Guest: true } guest) Guests.Came(guest);
        else facts?.setValueInt(CameFact + traveler.specId, today);
        OwnFace = traveler.face.spec.toString();
        if (traveler.modifiedError?.id.Contains("WrongFace") == true) WrongPhoto = impostor?.Photo;
    }
}

// Real voices: plays a sound file when a line appears, and keeps the game's mumbling quiet for that line.
static class Voice
{
    static readonly Dictionary<string, string> files = new();  // "visit/line" -> the sound file
    static readonly Dictionary<string, UnityEngine.AudioClip> clips = new();
    static UnityEngine.GameObject? player;
    static float busyUntil;  // when the last one is finished, in seconds
    public static HostUnity.UnityPlatformAudio? Game;  // what plays the sounds of the game
    public static string Visitor = "";  // who is at the booth
    public static float Volume;
    public static int? Mumble;  // the number of the last mumbling. The game starts it just before the text appears

    // The game may put line breaks in a line, so compare without spaces
    static string Key(string visit, string line) => visit + "/" + string.Concat(line.Replace("<br>", "").Where(c => !char.IsWhiteSpace(c)));

    public static void Add(string visit, string line, string file)
    {
        if (File.Exists(file)) files[Key(visit, line)] = file;
        else Plugin.Logger.LogWarning($"no sound file {file}");
    }

    // A line appears.
    public static void Say(string line)
    {
        var mumble = Mumble;
        Mumble = null;
        if (Volume <= 0 || !files.TryGetValue(Key(Visitor, line), out var file)) return;
        var now = UnityEngine.Time.realtimeSinceStartup;
        var wait = System.Math.Max(0, busyUntil - now);
        if (wait > 2.5f) return;  // too far behind the text, for example when the game runs faster
        var clip = Clip(file);
        if (player == null)
        {
            player = new UnityEngine.GameObject("NeuroCharactersVoice");
            UnityEngine.Object.DontDestroyOnLoad(player);
        }
        var source = player.AddComponent<UnityEngine.AudioSource>();
        source.clip = clip;
        source.volume = System.Math.Min(Volume, 1);
        source.spatialBlend = 0;  // the same from both sides
        // Like the other effects of the game, so its volume setting counts here too
        if (Game?.effectsMixerGroup is { } effects) source.outputAudioMixerGroup = effects;
        source.PlayDelayed(wait);
        busyUntil = now + wait + clip.length;
        UnityEngine.Object.Destroy(source, wait + clip.length + 1);
        if (mumble is { } number) Game?.setVolume(number, 0);
        Plugin.Logger.LogInfo($"VOICE {Path.GetFileName(file)}, {clip.length:0.0} s, waits {wait:0.0} s");
    }

    // Reads a .wav file with 16 bits per sample.
    static UnityEngine.AudioClip Clip(string file)
    {
        if (clips.TryGetValue(file, out var known) && known != null) return known;
        var wav = File.ReadAllBytes(file);
        int channels = 0, rate = 0, at = 12;
        while (Encoding.ASCII.GetString(wav, at, 4) != "data")
        {
            if (Encoding.ASCII.GetString(wav, at, 4) == "fmt ")
            {
                (channels, rate) = (BitConverter.ToInt16(wav, at + 10), BitConverter.ToInt32(wav, at + 12));
                if (BitConverter.ToInt16(wav, at + 22) != 16) throw new Exception($"{file} isn't a 16 bit wav");
            }
            at += 8 + BitConverter.ToInt32(wav, at + 4);
        }
        var samples = new float[System.Math.Min(BitConverter.ToInt32(wav, at + 4), wav.Length - at - 8) / 2];
        for (var i = 0; i < samples.Length; i++) samples[i] = BitConverter.ToInt16(wav, at + 8 + i * 2) / 32768f;
        var clip = UnityEngine.AudioClip.Create(Path.GetFileName(file), samples.Length / channels, channels, rate, false);
        clip.SetData(samples, 0);
        clip.hideFlags = UnityEngine.HideFlags.DontUnloadUnusedAsset;
        return clips[file] = clip;
    }
}

// A speech bubble appears. __0 = its text.
[HarmonyPatch(typeof(play.day.booth.SpeechChat), "addText")]
static class SpeechBubblePatch
{
    static void Prefix(string __0)
    {
        try { Voice.Say(__0); }
        catch (Exception e) { Plugin.Logger.LogError($"voice: {e}"); }  // then they mumble like before
    }
}

// The game plays a sound. __0 = its number, __2 = its file.
[HarmonyPatch(typeof(HostUnity.UnityPlatformAudio), "start")]
static class PlaySoundPatch
{
    static void Prefix(HostUnity.UnityPlatformAudio __instance, int __0, string __2)
    {
        Voice.Game = __instance;
        if (__2.StartsWith("speech-")) Voice.Mumble = __0;
    }
}

// The game reads one of its files. __0 = its name, __1 = what is in it.
[HarmonyPatch(typeof(Res), "toAsset")]
static class ReadFilePatch
{
    static void Prefix(string __0, ref haxe.io.Bytes __1)
    {
        if (__0 != "assets/data/Travelers.txt" || __1 == null) return;
        try
        {
            var text = Encoding.UTF8.GetString(((byte[])__1.b)[..__1.length]);
            __1 = haxe.io.Bytes.ofData(Encoding.UTF8.GetBytes(Characters.Add(Characters.SwapLines(text))));
            Plugin.Logger.LogInfo($"added to {__0}");
        }
        catch (Exception e) { Plugin.Logger.LogError($"{__0}: {e}"); }  // then the game goes on without them
    }
}

// A day starts, or is loaded from a save. __1 = the story it belongs to, __3 = set in endless mode.
[HarmonyPatch(typeof(play.day.Day), "__hx_ctor_play_day_Day")]
static class NewDayPatch
{
    static void Postfix(play.day.Day __0, play.day.DayRun __1, play.day.Endless __3)
    {
        Characters.Making(null);
        Guests.NewDay(__0, __1);
        try { if (__3 == null && __0.travelerIds != null) Characters.Invite(__0, __1); }
        catch (Exception e) { Plugin.Logger.LogError(e); }
    }
}

// The game makes a face. __0 = which one, __1 = whether it is for a photo. If one of our people has a wrong
// photo as their mistake, the game makes a stranger's face for it: use another character's photo instead.
[HarmonyPatch(typeof(data.FaceLib), "makeFace")]
static class NewFacePatch
{
    static void Postfix(data.FaceSpec __0, bool __1, data.Face __result)
    {
        if (!__1 || __0 == null || __result == null || __0.toString() == Characters.OwnFace) return;
        if (Characters.WrongPhoto is { } photo) __result.image = __result.headOnlyImage = photo.clone();
    }
}

// A traveller has been made: give ours their own face, also on their documents.
[HarmonyPatch(typeof(play.day.Traveler), "__hx_ctor_play_day_Traveler")]
static class NewTravelerPatch
{
    static void Prefix(data.TravelerSpec __5) => Characters.Making(__5?.id);

    static void Postfix(play.day.Traveler __0)
    {
        Voice.Visitor = __0.specId ?? "";
        if (__0.face != null) Characters.Faces.Remove(__0.face.Pointer);
        try
        {
            if (Characters.Heads.FirstOrDefault(h => h.Fits(__0)) is { } head)
            {
                __0.face!.image = head.PutOn(__0.face.image);
                Plugin.Logger.LogInfo($"{__0.specId} has another head");
            }
        }
        catch (Exception e) { Plugin.Logger.LogError(e); }
        if (Characters.Find(__0) is not { } c) return;
        Characters.Faces[__0.face!.Pointer] = c;
        try
        {
            Plugin.Logger.LogInfo($"{c.Id} is here: height {__0.heightInMeters}, {__0.face.heightInPixels} px, from {__0.nationality}, error {__0.modifiedError?.id}");
            __0.face.image = __0.face.headOnlyImage = c.Small.clone();
            if (__0.docFace != null) __0.docFace.image = __0.docFace.headOnlyImage = c.Photo.clone();
            Characters.Made(__0);
        }
        catch (Exception e) { Plugin.Logger.LogError(e); }
    }
}

// A traveller walks up to the counter: swap the small picture for the big one, drawn smaller.
[HarmonyPatch(typeof(play.day.booth.TravelerEnt), "setTraveler")]
static class ShowTravelerPatch
{
    // Back to the normal size BEFORE the game places the next person, because it measures the sprite for that.
    static void Prefix(play.day.booth.TravelerEnt __instance) => __instance.colorSprite?.set_scale(1);

    static void Postfix(play.day.booth.TravelerEnt __instance, play.day.Traveler __0)
    {
        var sprite = __instance.colorSprite;
        if (sprite == null) return;
        try
        {
            var c = Characters.Smooth ? Characters.Find(__0) : null;
            if (c == null) return;
            sprite.set_scale(1.0 / Characters.Scale);
            sprite.set_image(c.Big);
            Plugin.Logger.LogInfo($"{c.Id}: shown at {Characters.Scale}x, window {UnityEngine.Screen.width}x{UnityEngine.Screen.height}, takes {sprite.width()}x{sprite.height()}");
        }
        catch (Exception e) { Plugin.Logger.LogError(e); }
    }
}

// The photos of the scanner show people undressed. Ours keep their clothes on: from the front you see body.png,
// from the back you see back.png, and without those pictures only a dark shape. Hidden items are separate pictures that the game
// puts on top, so those can still be found. __1 = from the front.
// The game puts a photo together from a body (100 x 160) and a head (50 x 50) that starts 24 higher and 27 to the right.
[HarmonyPatch(typeof(play.day.Traveler), "getBodyImage")]
static class ScanBodyPatch
{
    static void Postfix(play.day.Traveler __instance, bool __1, ref app.vis.Image __result)
    {
        if (__result == null || Characters.Find(__instance) is not { } c) return;
        if (!__1 && c.Back != null) { __result = c.Back.copy(new app.vis.Rect(0, 24, 100, 160)); return; }
        var body = c.Body?.copy(new app.vis.Rect(0, 24, 100, 160));
        __result = body != null && __1 ? body : (body ?? __result.clone()).replaceNonTransparent(Dark);
    }

    public const uint Dark = 0xFF4B3E3F;
}

[HarmonyPatch(typeof(data.Face), "getPhotoHeadImage")]
static class ScanHeadPatch
{
    static void Postfix(data.Face __instance, bool __1, ref app.vis.Image __result)
    {
        if (!Characters.Faces.TryGetValue(__instance.Pointer, out var c) || c.Body == null) return;
        if (!__1 && c.Back != null) { __result = c.Back.copy(new app.vis.Rect(27, 0, 50, 50)); return; }
        var head = c.Body.copy(new app.vis.Rect(27, 0, 50, 50));
        __result = __1 ? head : head.replaceNonTransparent(ScanBodyPatch.Dark);
    }
}
