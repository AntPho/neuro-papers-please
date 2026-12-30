// NEURO'S MEMORY of special visitors, and of the days she lost.
//

using System.Text.Json;

// Remembers visitors who came to talk, such as the guard who shares his bonus or an agent with a
// mission, so Neuro can think about it when a later traveller arrives. It holds only what was said
// or shown in the booth, and what she did. Kept in a file, because the game may be closed in between.
static class Story
{
    // One memory: on which day, and what happened.
    // Lasting = why she lost this day. She still remembers that when she plays it again.
    record Memory(int Day, string Text, bool Lasting = false);

    // How many memories Neuro gets to see, how many letters of each, and how many lost tries of the same day.
    const int Shown = 10, MaxLength = 700, Tries = 3;

    // Where they are kept. The environment variable is for tests, so those use a file of their own.
    static readonly string FileName = Environment.GetEnvironmentVariable("NEURO_STORY_FILE")
        ?? Path.Combine(BepInEx.Paths.ConfigPath, "neuro-story.json");
    static readonly List<Memory> memories = Load();  // read from the file when the game starts
    static readonly Dictionary<string, List<string>> notes = new(); // notes this visitor put on the desk
    static readonly List<string> done = new();                      // what Neuro did
    static int day;  // today
    static string last = "";  // the last thing that happened: a visitor, or the bills she paid

    // A day can be played again: forget what happened from this day on
    public static void NewDay(int id)
    {
        // Forget today and later, and start with empty notes.
        day = id;
        memories.RemoveAll(m => m.Day >= day && !m.Lasting);
        notes.Clear();
        done.Clear();
        last = "";
        Save();
    }

    // Remembers a line that was on a note. Called by Desk.cs, which may see the same line many times.
    public static void Note(string paper, string line)
    {
        if (!notes.TryGetValue(paper, out var lines)) notes[paper] = lines = new();  // first line of this note: make a list
        // Turn line breaks and double spaces into single spaces.
        line = string.Join(" ", line.Split(new[] { '\n', '\r', ' ' }, StringSplitOptions.RemoveEmptyEntries));
        if (!lines.Contains(line)) lines.Add(line);
    }

    // She has lost. Remembers why, for when she plays again. from = the day where she starts again.
    public static void Learn(int from, string text)
    {
        if (last != "") text += $" Just before that: {last}";
        var tries = memories.Where(m => m.Lasting && m.Day == from).ToList();
        foreach (var old in tries.Take(tries.Count - Tries + 1)) memories.Remove(old);  // the newest ones are enough
        memories.Add(new Memory(from, text, true));
        Plugin.Logger.LogInfo($"STORY learned for day {from}: {text}");
        Save();
    }

    // She has read the names in the Ezic code. They come later, so this memory stays when there are many newer ones.
    static bool IsCode(Memory memory) => memory.Text.StartsWith("The EZIC code");
    public static bool KnowsCode => memories.Any(IsCode);
    public static void LearnCode()
    {
        memories.Add(new Memory(day, $"The EZIC code: you laid {Decoder.Card} on {Decoder.Sheet} and read the names {string.Join(" and ", Decoder.Names)}."));
        Plugin.Logger.LogInfo($"STORY day {day}: {memories[^1].Text}");
        Save();
    }

    // Why she lost earlier tries of today, or nothing.
    public static string Lessons() => Section("You have played this day before, and lost", memories.Where(m => m.Lasting && m.Day == day).Select(m => m.Text));

    // The same for another day, if she gave away one of the secret papers then. Those can be asked for on any day.
    public static string? EzicLesson => memories.LastOrDefault(m => m.Lasting && m.Day != day && m.Text.Contains("gave Ezic"))?.Text;

    // Remembers what Neuro did with this visitor, such as "approve" or "gave ...".
    public static void Did(string text) => done.Add(text);

    // Whether she has given something to this visitor.
    public static bool Gave => done.Any(d => d.StartsWith("gave"));

    // The day is over and the bills are paid.
    public static void Evening(string text) => last = $"[You: {text}]";

    // Call when a visitor is gone. Ordinary travellers aren't worth remembering.
    // said = the conversation. remarkable = worth remembering (decided in Auto.cs).
    public static void Finish(List<string> said, bool remarkable)
    {
        // Everything in one text: what was said, what the notes said, and what Neuro did.
        var text = string.Join(" / ", said);
        foreach (var (paper, lines) in notes) text += $" / {paper}: {string.Join(" ", lines)}";
        var acts = done.Count > 0 ? $" [You: {string.Join(", ", done)}]" : "";
        // If she loses the day now, the end of it matters most. [^n..] = the last n letters
        if (text + acts != "") last = (text.Length > MaxLength ? "..." + text[^MaxLength..] : text) + acts;
        if (remarkable && said.Count > 0)
        {
            if (text.Length > MaxLength) text = text[..MaxLength] + "...";  // [..n] = the first n letters
            text += acts;
            memories.Add(new Memory(day, text));
            Plugin.Logger.LogInfo($"STORY day {day}: {text}");
            Save();
        }
        // Ready for the next visitor.
        notes.Clear();
        done.Clear();
    }

    // The days she lost because of money, for the slower clock (see Menu.ExtraTime). This isn't told to her, so it has its own file.
    // Day = the last day she lost like that, Times = how often, From = the earliest day she went back to.
    internal record Money(int Day, int Times, int From);
    static readonly string MoneyFile = Path.ChangeExtension(FileName, ".money.json");
    static Money? broke = LoadMoney();
    internal static Money? Broke
    {
        get => broke;
        set
        {
            if (value == broke) return;
            broke = value;
            try
            {
                if (value == null) File.Delete(MoneyFile);
                else File.WriteAllText(MoneyFile, JsonSerializer.Serialize(value));
            }
            catch (Exception e) { Plugin.Logger.LogWarning($"STORY not saved: {e.Message}"); }
        }
    }

    static Money? LoadMoney()
    {
        try { return JsonSerializer.Deserialize<Money>(File.ReadAllText(MoneyFile)); }
        catch (Exception) { return null; }  // she hasn't lost like that
    }

    // The memories as text for Neuro, or nothing if there are none.
    public static string Text() => Lessons() +
        Section("What you remember of earlier visitors", memories.Where(IsCode).Concat(memories.Where(m => !m.Lasting && !IsCode(m)).TakeLast(Shown)).Select(m => $"Day {m.Day}: {m.Text}"));

    // A heading with lines below it, or nothing if there are no lines.
    static string Section(string title, IEnumerable<string> lines) => lines.Any() ? $"## {title}\n{string.Concat(lines.Select(l => $"- {l}\n"))}" : "";

    // Reads the memories from the file.
    static List<Memory> Load()
    {
        try { return JsonSerializer.Deserialize<List<Memory>>(File.ReadAllText(FileName)) ?? new(); }
        catch (Exception) { return new(); } // nothing remembered yet
    }

    // Writes them to the file.
    static void Save()
    {
        try { File.WriteAllText(FileName, JsonSerializer.Serialize(memories)); }
        catch (Exception e) { Plugin.Logger.LogWarning($"STORY not saved: {e.Message}"); }
    }
}
