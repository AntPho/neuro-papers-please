// THE CONNECTION WITH NEURO (or with Gary, Tony..., which pretend to be Neuro for testing).
//
// We talk over a websocket: a connection that stays open, so both sides can send messages at any time.
// All messages are JSON text. The usual order is:
//   we send "startup"            the game is running
//   we send "actions/register"   these are the things you can do now
//   we send "actions/force"      here is the situation, please pick one
//   she sends "action"           my choice
//   we send "action/result"      whether that choice was allowed
//
// "async" and "await": sending and receiving take time. "await" waits for that without freezing the
// game: the function is put on hold and carries on when the answer is there.

using System.Net.WebSockets;  // the connection
using System.Text;  // text <-> bytes
using System.Text.Json;  // reading and writing JSON

// One decision of Neuro. A "record" is a small class that only holds values.
// First and Second are what was picked: the fact for "inspect" and "compare_with", the item for "give" and "return_item", the gun and
// target for "shoot".
// Pay is what to pay for, for "end_day". Wires is the order to cut them in, for "cut_wires".
record Command(string Name, string? First = null, string? Second = null, string[]? Pay = null, string[]? Wires = null);

// (static: there is only one connection, so other files write Neuro.Ask(...))
static class Neuro
{
    static volatile ClientWebSocket? socket;  // the connection. Every try to connect needs a new one
    // A lock lets only one task through at a time, so two messages can't get mixed up.
    static readonly SemaphoreSlim SendLock = new(1, 1);
    static volatile bool online;  // we have said hello, and the connection isn't lost
    static volatile bool waiting;  // she still has to answer. volatile = used by several threads
    static int asks;  // how many questions we have asked
    static volatile bool canLeave;  // she doesn't have to answer this question
    static volatile int refused;  // how many answers to this question weren't accepted
    static string? adjusted;  // set when we changed her choice, to tell her
    // What she can fill in as the result of her check, for "approve".
    const string Fine = "nothing is wrong", Wrong = "something is wrong";
    static readonly SemaphoreSlim RegisterLock = new(1, 1);  // the same kind of lock, for Register
    static readonly Dictionary<string, string> registered = new();  // what she has been told she can do, with the JSON of each
    // Reading the rulebook doesn't answer a question, and can be done between two people too.
    const string Book = "check_rulebook";
    static volatile bool book;  // whether she can do that now
    static volatile bool hurry;  // this question can't wait for the rulebook: an attack, the bomb, the second half of inspect
    static string[] Available => book && !hurry ? allowed.Append(Book).ToArray() : allowed;

    // What each action does, in words. Neuro reads these when she chooses.
    static readonly Dictionary<string, string> Descriptions = new()
    {
        ["approve"] = "Stamp APPROVED. First write down what you compared, then say if anything is wrong. " +
            "The papers stay on your desk until you use return_documents.",
        ["deny"] = "Stamp DENIED. This can't be undone, so inspect first if you aren't sure. The papers stay on your desk until you use return_documents.",
        ["stamp_reason"] = "Put the REASON FOR DENIAL stamp next to the DENIED stamp. You get it by inspecting what is wrong.",
        ["return_documents"] = "Hand all papers back, so the traveller leaves.",
        ["hang_up"] = "Hang one of your own things on the wall of your booth.",
        ["take_down"] = "Take something off the wall of your booth",
        ["inspect"] = "Highlight something that looks wrong in inspect mode. Then you choose what to compare it with. " +
            "If the two contradict each other, the traveller is questioned.",
        ["reread_document"] = "Look at a document on your desk again, and get its text once more. You can do this three times per person.",
        ["compare_with"] = "Highlight the second thing, to compare it with the first.",
        [Book] = "Read the rulebook: all rules, and the cities of every country.",
        ["fingerprint"] = "Take the traveller's fingerprints, to compare them with the records. Use to verify identity to clarify discovered discrepancy.",
        ["search"] = "Search the traveller with the scanner for hidden items. Used to clarify discrepancy.",
        ["detain"] = "Have the guards arrest the traveller, instead of approving or denying.",
        ["return_item"] = "Hand something back to the person in front of you, who gave it to you.",
        ["give"] = "Hand one of your own items to the person in front of you.",
        ["poison_passport"] = "Put the poison powder on the passport. It kills whoever touches it.",
        ["shoot"] = "Unlock a gun and shoot from the booth.",
        ["hold_fire"] = "Don't shoot. Leave it to the guards.",
        ["unscrew_bomb"] = "Take the four screws out of the bomb's cover.",
        ["cut_wires"] = "Cut the four wires of the bomb, in the order you give. A wrong order makes it explode.",
        ["confiscate_passport"] = "Put the passport in the confiscation drawer instead of giving it back.",
        [StartDay] = "Open your booth for today and call the first person. The clock starts then.",
        [CallNext] = "Call the next person to your booth with the megaphone. The clock goes on while nobody is here.",
        ["end_day"] = "Pay for the chosen things and go to sleep. Leave the list empty to pay for nothing."
    };
    // For when nobody is in the booth, see Auto.CallNext().
    public const string StartDay = "start_day", CallNext = "call_next_traveller";
    // The documents have an action each, such as open_entry_permit.
    public const string Open = "open_";
    static string Describe(string name) => name.StartsWith(Open)
        ? $"Put the {name[Open.Length..].Replace('_', ' ')} on your desk and read it."
        : Descriptions[name] + (name == "deny" && ReasonNeeded ? " " + ReasonRule : "") +
            (name == "detain" && DetainPays ? " You will get bonus credits from guard for detaining." : "");
    // From day 9: the first visitor of that day is a guard, who offers a part of his bonus.
    public static volatile bool DetainPays;
    // From day 18 a denial needs a second stamp. The bulletin only says so on that day.
    public static volatile bool ReasonNeeded;
    public const string ReasonRule = "Every denial needs a REASON FOR DENIAL stamp, or you get a citation. That stamp becomes " +
        "available after you match a discrepancy with inspect. Put it on with stamp_reason, before you give the papers back.";
    // Set by Auto.cs with every question: a denial still needs that stamp, and whether it can be used now.
    public static volatile bool ReasonMissing, ReasonReady;
    static bool warned;  // she has heard that the reason is missing, so now it is her choice
    static volatile string[] allowed = System.Array.Empty<string>();         // actions in the current force
    static volatile Dictionary<string, int> bills = new();            // what "end_day" accepts, with the costs
    static volatile int money;  // what she can spend in the evening
    // What "inspect", "give", "shoot" and others accept: the names of their settings, and the values to pick from
    static volatile Dictionary<string, Dictionary<string, string[]>> choices = new();

    // Called once by Plugin.cs when the game starts.
    public static void Start() => _ = StayConnected();  // "_ =" means: don't wait for it

    // Whether there is a Neuro server on the other side right now.
    public static bool Connected => online && IsOpen;
    static bool IsOpen => socket?.State == WebSocketState.Open;

    // Goes up with every new connection. The other side may have been restarted then, and know nothing any more.
    public static volatile int Session;

    // Whether she still has to answer.
    public static bool Waiting => waiting;

    // Connects, says hello and listens. When there is no server, or when it goes away, this tries again every few seconds.
    // Auto.Switch() sees that the connection is there or gone, and gives control to Neuro or to the player.
    static async Task StayConnected()
    {
        // Port 8000 on this computer, unless the environment variable names another address.
        var url = Environment.GetEnvironmentVariable("NEURO_SDK_WS_URL") ?? "ws://localhost:8000";
        var warned = false;  // say it once, and not at every try
        while (true)
        {
            try
            {
                using var next = new ClientWebSocket();
                await next.ConnectAsync(new Uri(url), CancellationToken.None);
                await Forget();
                socket = next;
                await Send("startup", new { });
                Session++;
                online = true;
                warned = false;
                Plugin.Logger.LogInfo($"Neuro: connected to {url}");
                while (IsOpen) await Listen(next);
            }
            catch (Exception) when (!online) { }  // no server there
            catch (Exception e) { Plugin.Logger.LogError($"Neuro: {e.Message}"); }
            if (!warned)
                Plugin.Logger.LogWarning((online ? "Neuro: the connection is lost" : $"Neuro: no server at {url}") +
                    ", so you play yourself. Neuro plays as soon as the server is there.");
            warned = true;
            online = false;
            await Task.Delay(3000);
        }
    }

    // A new connection starts with nothing: no actions, and no question that is still open.
    static async Task Forget()
    {
        (waiting, hurry, forcedAt, lastLoud) = (false, false, 0, 0);
        allowed = System.Array.Empty<string>();
        lock (ForceLock) openForce = null;
        await RegisterLock.WaitAsync();
        try { registered.Clear(); }
        finally { RegisterLock.Release(); }
    }

    // Asks Neuro to pick one of the actions. They stay registered until she has chosen.
    //   state       = the situation: papers, rules, conversation
    //   query       = the question
    //   actions     = the names of what she may pick
    //   news        = only what she doesn't know yet. If this is given, she may act freely first: she hears the news,
    //                 is poked now and then, and only gets the question that she has to answer if she does nothing.
    //   loud        = the news isn't silent, so she can react right away. Otherwise a poke follows soon.
    //   optional    = she can also leave it. Then she is poked, but never gets the question that she has to answer.
    //   toPay, credits, toChoose = only for the evening, and for actions with something to pick, such as "inspect"
    public static async void Ask(string state, string query, List<string> actions,
        Dictionary<string, int>? toPay = null, int credits = 0,
        Dictionary<string, Dictionary<string, string[]>>? toChoose = null, string? news = null, bool optional = false, bool loud = false)
    {
        try
        {
            if (!Connected) return;  // Auto.Switch() asks again when the server is back
            // Remember what is allowed, to check her answer in Listen().
            bills = toPay ?? new();
            money = credits;
            choices = toChoose ?? new();
            allowed = actions.ToArray();
            hurry = news == null;
            canLeave = optional;
            forcedAt = 0;
            var ask = ++asks;  // the number of this question
            refused = 0;
            forced = (state, query);
            idleSince = Environment.TickCount64;
            waiting = true;  // before Register, because she can act as soon as she knows the actions
            await Register();
            if (news is { Length: > 0 } && Settings.FreeActions)
            {
                if (loud) lastLoud = Environment.TickCount64;
                await Send("context", new { message = news, silent = !loud });
            }
            await Wait(ask);
        }
        catch (Exception e) { Plugin.Logger.LogError($"Neuro: {e.Message}"); }
    }

    // Waits until she does something: first some pokes, then the question that she has to answer.
    // This only runs while she can act, so stamping papers and people walking in don't count.
    static async Task Wait(int ask)
    {
        var count = refused;
        // Whether this question is still open. After a refused answer, AskOnceMore goes on with it.
        bool Open() => waiting && ask == asks && count == refused;
        if (!hurry && Settings.FreeActions)
        {
            var force = Environment.TickCount64 + Settings.ForceSeconds * 1000;
            // The first poke comes soon after something new. The reminders after that take longer.
            var (since, seconds) = (Environment.TickCount64, Settings.FirstPoke);
            // Nobody waits at the booth between two people, so that is a good moment to talk: she gets more time there.
            var calm = allowed.Contains(CallNext) || allowed.Contains(StartDay) ? 2 : 1;
            while (true)
            {
                // Not every time after exactly as long: 5 to 7 seconds if the setting is 6.
                var random = 0.83 + Random.Shared.NextDouble() * 0.34;
                var next = since + (long)(seconds * 1000 * random);
                // Something that wasn't silent is as good as a poke, so she gets the time to react to that first
                var heard = lastLoud;
                if (heard != 0) next = System.Math.Max(next, heard + (long)(calm * Settings.PokeSeconds * 1000 * random));
                await Task.Delay((int)System.Math.Max(0, System.Math.Min(force, next) - Environment.TickCount64));
                if (!Open()) return;
                if (force < next + 1500) break;  // no poke just before the question itself
                if (lastLoud != heard) continue;  // there was something in the meantime
                if (Auto.FirstTalk && Environment.TickCount64 < force)  // the message with the rules comes right after this
                {
                    await Task.Delay(250);
                    continue;
                }
                Poke();
                // She didn't do anything after the last one, so she may be talking. Then the next one takes twice as long.
                (since, seconds) = (Environment.TickCount64, Settings.NextPoke);
            }
            var rest = force - Environment.TickCount64;
            if (rest > 0) await Task.Delay((int)rest);
            if (!Open() || canLeave) return;
            Plugin.Logger.LogInfo("ASK forced, she didn't act by herself");
        }
        await Force(forced.Query, Open);
        await KeepAsking(ask, count);
    }

    // ONE FORCE AT A TIME. Neuro can only handle one question that she has to answer (a force), and a second one causes
    // problems. So this remembers the one that is still open, until she answers it with an action that succeeds. After an
    // action that fails, she repeats it by herself, so then it stays open.
    // When all of its actions are taken away, she drops it, but nothing tells us when. So then it still counts for a while.
    sealed class OpenForce
    {
        public string[] Names = System.Array.Empty<string>();  // what she can answer it with
        public HashSet<string> Left = new();  // the ones that weren't taken away since then
        public long GoneAt;  // when the last one was taken away. 0 = there are still some
    }
    static OpenForce? openForce;
    static readonly object ForceLock = new();
    const int DropSeconds = 20;

    // Whether one is still open. Only use this inside of lock (ForceLock).
    static bool IsForced()
    {
        if (openForce is { GoneAt: not 0 } old && Environment.TickCount64 - old.GoneAt > DropSeconds * 1000)
        {
            Plugin.Logger.LogInfo("FORCE the old one counts as dropped");
            openForce = null;
        }
        return openForce != null;
    }

    // Sends the question that she has to answer, but only when no other one is open. open = whether it is still needed.
    static async Task Force(string query, Func<bool> open)
    {
        var told = false;
        while (true)
        {
            bool sent = false, same = false;
            await SendLock.WaitAsync();  // so her answer or another question can't come in between
            try
            {
                var names = Available;
                lock (ForceLock)
                {
                    if (!open()) return;
                    if (!IsForced())
                    {
                        // The rulebook can be read at any time, so that one doesn't say whether the question is still there
                        openForce = new() { Names = names, Left = names.Where(n => n != Book).ToHashSet() };
                        sent = true;
                    }
                    else same = openForce!.Left.Overlaps(names);
                }
                // ephemeral_context: she doesn't have to remember all this text after answering.
                if (sent) await SendNow("actions/force", new { state = forced.State, query, ephemeral_context = true, action_names = names });
            }
            finally { SendLock.Release(); }
            if (sent || same) forcedAt = Environment.TickCount64;
            if (sent) return;
            // She has to wait for the question, but not for the news: she can use the new actions already.
            if (!told)
            {
                told = true;
                Plugin.Logger.LogInfo($"FORCE not now, another one is still open{(same ? ", and it has the same actions" : "")}");
                if (hurry || !Settings.FreeActions) Tell($"{forced.State}\n{query}\n[Choose your next action: {string.Join(", ", Available)}]");
                else Poke();
            }
            if (same) return;  // she can answer with the one that is open
            await Task.Delay(250);
        }
    }

    // An action with this name has succeeded, so that was her answer.
    static void Answered(string? name)
    {
        lock (ForceLock) { if (openForce != null && openForce.Names.Contains(name)) openForce = null; }
    }

    // These actions were taken away.
    static void Gone(string[] names)
    {
        lock (ForceLock)
        {
            if (openForce == null || openForce.GoneAt != 0) return;
            openForce.Left.ExceptWith(names);
            if (openForce.Left.Count == 0) openForce.GoneAt = Environment.TickCount64;
        }
    }

    // Whether she answers a question that isn't there any more.
    static bool IsLate(string? name)
    {
        lock (ForceLock) return IsForced() && openForce!.Names.Contains(name) && !openForce.Left.Contains(name!);
    }

    static long forcedAt;  // when she got the question that she has to answer. 0 = not yet
    // Whether she still hasn't answered this many seconds after that.
    public static bool Ignores(int seconds) => waiting && forcedAt != 0 && Environment.TickCount64 - forcedAt > seconds * 1000;

    static long idleSince;  // when she got the question, or tried something after that
    // For how many seconds she could have done something, but didn't.
    public static double Idle => waiting ? (Environment.TickCount64 - idleSince) / 1000.0 : 0;

    static long lastLoud;  // when she got the last message that wasn't silent. 0 = she has done something since then
    // Whether she had time to react to that.
    public static bool CanPoke => lastLoud == 0 || Environment.TickCount64 - lastLoud > (Settings.PokeSeconds - 1) * 1000;

    // A short message that isn't silent, so an AI that waits for its turn gets one.
    public static void Poke()
    {
        lastLoud = Environment.TickCount64;
        Plugin.Logger.LogInfo("ASK poke");
        Tell($"[Choose your next action: {string.Join(", ", Available)}]");
    }

    // Whether she can read the rulebook from now on.
    public static async void SetBook(bool on)
    {
        if (book == on) return;
        book = on;
        if (!Connected) return;
        try { await Register(); }
        catch (Exception e) { Plugin.Logger.LogError($"Neuro: {e.Message}"); }
    }

    // She has read the rulebook, which was no answer to the question. So the waiting starts again.
    public static async void GoOn()
    {
        if (!waiting) return;
        forcedAt = 0;
        idleSince = Environment.TickCount64;
        try { await Wait(++asks); }
        catch (Exception e) { Plugin.Logger.LogError($"Neuro: {e.Message}"); }
    }

    // Gary drops a question if the AI fails to answer it a few times. Without this the game would wait forever.
    // This is a message and not the question again, because the first one may still be open, see Force().
    // Only two times: every message can cost tokens. ask and count tell if it is still the same question.
    static async Task KeepAsking(int ask, int count)
    {
        bool Open() => waiting && ask == asks && count == refused;
        await Task.Delay(20_000);
        if (Open())
            Plugin.Logger.LogWarning("Neuro: no answer after 20 s. Check that Gary isn't paused, e.g. because " +
                    "the daily limit of free AI requests is used up. If you use Randy, " +
                    "restart it: it gets stuck when the game closes in the middle of an action.");
        for (var again = 1; again <= 2; again++)
        {
            await Task.Delay(40_000);  // a slow AI may still be thinking
            if (!Open()) return;
            Plugin.Logger.LogInfo($"ASK again, still no answer ({again} of 2)");
            Tell($"You haven't answered yet. {forced.Query} [Choose your next action: {string.Join(", ", Available)}]");
        }
        await Task.Delay(40_000);
        if (Open()) Plugin.Logger.LogWarning("Neuro: still no answer, so I stop asking. In Gary, turn off the option that lets the " +
            $"AI do nothing. Press {Settings.SwitchKey} to play yourself, and once more to let the AI try again.");
    }

    static (string State, string Query) forced;  // the last question, to ask it again

    // Her answer wasn't accepted. If it was the answer to a question that she had to answer, Neuro tries again by herself.
    // Otherwise she gets that question now.
    static async Task AskOnceMore(string error)
    {
        var (ask, count) = (asks, refused);
        await Task.Delay(8000);
        if (canLeave || !waiting || ask != asks || count != refused) return;  // she has answered, or it isn't needed any more
        Plugin.Logger.LogInfo("ASK again, the last answer wasn't accepted");
        try
        {
            await Force($"Your last choice wasn't possible: {error} Choose again. {forced.Query}", () => waiting && ask == asks && count == refused);
            await KeepAsking(ask, count);
        }
        catch (Exception e) { Plugin.Logger.LogError($"Neuro: {e.Message}"); }
    }

    // Tells Neuro something without asking anything, such as the text of the ending.
    // silent = just so she knows, she isn't expected to react to it
    public static async void Tell(string message, bool silent = false)
    {
        if (!silent) lastLoud = Environment.TickCount64;
        try { await Send("context", new { message, silent }); }
        catch (Exception e) { Plugin.Logger.LogError($"Neuro: {e.Message}"); }
    }

    // Takes the question back, e.g. because the traveller left
    public static async void Cancel()
    {
        waiting = false;
        allowed = System.Array.Empty<string>();  // no actions any more
        hurry = false;
        try { await Register(); }
        catch (Exception e) { Plugin.Logger.LogError($"Neuro: {e.Message}"); }
    }

    // Tells her what she can do now. Actions that stay the same aren't sent again.
    static async Task Register()
    {
        await RegisterLock.WaitAsync();  // wait for our turn
        try
        {
            // A "schema" describes what has to be filled in with an action.
            // "name switch" picks the right description for each action:
            var wanted = Available.Select(name => (Name: name, Action: name switch
            {
                // approve: what she compared, and only then the result. Writing it down makes AIs look before they decide.
                "approve" => new {
                    name,
                    description = Describe(name),
                    schema = new {
                        type = "object",
                        properties = new {
                            compared = (object)new { type = "string" },
                            result = (object)new { type = "string", @enum = new[] { Fine, Wrong } }
                        },
                        required = new[] { "compared", "result" }
                    }
                },
                // end_day: a list with any number of bills
                "end_day" => new {
                    name,
                    description = Describe(name),
                    schema = new {
                        type = "object",
                        properties = new { pay = new {
                            type = "array",
                            items = new { type = "string", @enum = bills.Keys.ToArray() }
                        } },
                        required = new[] { "pay" }
                    }
                },
                // inspect, give, shoot...: pick one value for each setting
                _ when choices.TryGetValue(name, out var settings) => new {
                    name,
                    description = Describe(name),
                    schema = new {
                        type = "object",
                        properties = settings.ToDictionary(s => s.Key, s => new { type = "string", @enum = s.Value }),
                        required = settings.Keys.ToArray()
                    }
                },
                // everything else: only a name, nothing to fill in
                _ => (object)new { name, description = Describe(name) }
            })).ToDictionary(a => a.Name, a => (a.Action, Json: JsonSerializer.Serialize(a.Action)));
            // First take away what is gone or different...
            var old = registered.Where(r => !wanted.TryGetValue(r.Key, out var same) || same.Json != r.Value).Select(r => r.Key).ToArray();
            if (old.Length > 0) await Send("actions/unregister", new { action_names = old });
            Gone(old);
            foreach (var name in old) registered.Remove(name);
            // ...then send what is new.
            var added = wanted.Where(w => !registered.ContainsKey(w.Key)).ToArray();
            if (added.Length > 0) await Send("actions/register", new { actions = added.Select(a => a.Value.Action).ToArray() });
            foreach (var (name, action) in added) registered[name] = action.Json;
        }
        finally { RegisterLock.Release(); }  // always, also after an error
    }

    // Sends one message, as JSON.
    static async Task Send(string command, object data)
    {
        await SendLock.WaitAsync();
        try { if (IsOpen) await SendNow(command, data); }
        catch (Exception) when (!IsOpen) { }  // the connection was lost just now, StayConnected() sees that too
        finally { SendLock.Release(); }
    }

    // The same, for when we have the lock already.
    static Task SendNow(string command, object data)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(new { command, game = "Papers, Please", data });
        return socket!.SendAsync(new ArraySegment<byte>(bytes), WebSocketMessageType.Text, true, CancellationToken.None);
    }

    // Waits for messages from Neuro for as long as the connection is open.
    static async Task Listen(ClientWebSocket from)
    {
        var buffer = new byte[4096];  // room for 4096 bytes at a time
        try
        {
            while (from.State == WebSocketState.Open)
            {
                // A long message comes in parts: put them together until it is complete.
                using var message = new MemoryStream();
                WebSocketReceiveResult part;
                do
                {
                    part = await from.ReceiveAsync(new ArraySegment<byte>(buffer), CancellationToken.None);
                    message.Write(buffer, 0, part.Count);
                } while (!part.EndOfMessage);
                if (part.MessageType == WebSocketMessageType.Close) break;

                // Text -> JSON.
                using var json = JsonDocument.Parse(Encoding.UTF8.GetString(message.ToArray()));
                var root = json.RootElement;
                var kind = root.GetProperty("command").GetString();
                if (kind == "actions/reregister_all")  // the server has forgotten what she can do, so send everything again
                {
                    registered.Clear();
                    await Register();
                }
                if (kind != "action") continue;  // from here on it is about her choices
                idleSince = Environment.TickCount64;

                var data = root.GetProperty("data");
                var id = data.GetProperty("id").GetString();  // must be sent back with the result
                var name = data.GetProperty("name").GetString();
                if (name == Book)
                {
                    var open = Available.Contains(Book);
                    Plugin.Logger.LogInfo($"DECISION {Book} (accepted: {open})");
                    await Send("action/result", new { id, success = true, message = open ? "You read the rulebook." : "You can't read the rulebook right now." });
                    Answered(name);
                    if (open) (Auto.BookAsked, lastLoud) = (true, 0);  // Auto.Tick() does the rest
                    continue;
                }
                // She has just opened a document, and wants to open another one too. That one is next.
                if (!waiting && name != null && name.StartsWith(Open) && allowed.Contains(name))
                {
                    Plugin.Logger.LogInfo($"DECISION {name} (accepted: True, next)");
                    lastLoud = 0;
                    allowed = allowed.Where(a => a != name).ToArray();
                    await Send("action/result", new { id, success = true, message = "You open it next." });
                    Answered(name);
                    Auto.AlsoOpen.Enqueue(name);
                    await Register();
                    continue;
                }
                // An answer to an old question, while there is a new one already. With false she would try the old one again.
                if (waiting && !allowed.Contains(name) && IsLate(name))
                {
                    Plugin.Logger.LogInfo($"DECISION {name} (too late)");
                    await Send("action/result", new { id, success = true, message = "Too late, that isn't possible any more." });
                    Answered(name);
                    continue;
                }
                var command = new Command(name ?? "");
                // Is it allowed? error stays null if everything is fine.
                var error = !waiting || allowed.Contains(name) ? null
                    : "That action isn't available right now.";
                adjusted = null;
                // Actions with something to fill in: check that too. "ref" lets the function change our command.
                if (waiting && error == null && name == "approve") error = ParseApprove(data);
                if (waiting && error == null && name == "deny") warned = false;
                if (waiting && error == null && name == "stamp_reason" && !ReasonReady)
                {
                    error = "The REASON FOR DENIAL stamp isn't there yet. Find the reason first: inspect what is wrong.";
                    // There is little to inspect while the papers are still closed
                    var closed = allowed.Where(a => a.StartsWith(Open)).Select(a => a[Open.Length..].Replace('_', ' ')).ToArray();
                    if (closed.Length > 0) error += $" You haven't opened these yet: {string.Join(", ", closed)}.";
                }
                if (waiting && error == null && name == "return_documents" && ReasonMissing && !warned)
                {
                    warned = true;
                    error = "The denial has no reason stamp yet, and that gets you a citation. " + (ReasonReady ? "Use stamp_reason first"
                        : "Inspect what is wrong to get the stamp") + ", or choose return_documents again to give the papers back anyway.";
                }
                if (waiting && error == null && name == "end_day") error = ParsePay(data, ref command);
                if (waiting && error == null && choices.TryGetValue(name ?? "", out var settings))
                    error = ParseChoice(data, settings, ref command);

                var accepted = waiting && error == null;
                if (accepted)
                {
                    waiting = false;
                    lastLoud = 0;
                    // She has chosen, so take the actions away. Only the other documents can still be opened.
                    allowed = command.Name.StartsWith(Open) ? allowed.Where(a => a.StartsWith(Open) && a != name).ToArray() : System.Array.Empty<string>();
                    hurry = false;
                }

                Plugin.Logger.LogInfo($"DECISION {command} (accepted: {accepted}) {error}");
                // Tell her whether it worked.
                await Send("action/result", new {
                    id,
                    success = error == null, // false makes Neuro try again
                    message = error ?? (accepted ? adjusted ?? "Decision received." : "There is nothing to decide right now.")
                });
                if (error == null) Answered(name);
                if (waiting && error != null)
                {
                    refused++;
                    _ = AskOnceMore(error);
                }
                if (accepted)
                {
                    await Register();  // before the next line, because that may lead to a new question
                    Auto.Decisions.Enqueue(command);  // Auto.Tick() picks it up in the next frame
                }
            }
        }
        // Only this message made no sense, so StayConnected() goes on with the next one. Otherwise the connection is lost.
        catch (Exception e) { if (from.State == WebSocketState.Open) Plugin.Logger.LogError($"Neuro: {e.Message}"); }
    }

    // She can't approve while she says herself that something is wrong. We don't tell her whether she is right.
    // Returns an error message, or null if it is fine. Without a text we just accept it.
    static string? ParseApprove(JsonElement data)
    {
        try
        {
            using var args = JsonDocument.Parse(data.GetProperty("data").GetString() ?? "");
            Plugin.Logger.LogInfo($"COMPARED {args.RootElement}");
            // After two times, or if she can't do anything about it, it is her choice.
            if (args.RootElement.GetProperty("result").GetString() != Wrong || refused >= 2) return null;
            if (allowed.Contains("inspect")) return "You say that something is wrong. Inspect that first, or approve if nothing is wrong after all.";
            return allowed.Contains("deny") ? "You say that something is wrong. Deny, or approve if nothing is wrong after all." : null;
        }
        catch (Exception) { return null; }
    }

    // Reads what was picked for "give" or "shoot". Returns an error message, or null if it is fine.
    static string? ParseChoice(JsonElement data, Dictionary<string, string[]> settings, ref Command command)
    {
        try
        {
            using var args = JsonDocument.Parse(data.GetProperty("data").GetString() ?? "");
            var picked = new List<string>();
            // Check every setting: is it there, and is the value on the list?
            foreach (var (setting, values) in settings)
            {
                var value = args.RootElement.GetProperty(setting).GetString() ?? "";
                if (!values.Contains(value)) return $"'{value}' isn't possible. Pick one of: {string.Join(", ", values)}.";
                picked.Add(value);
            }
            // "with" makes a copy with some values changed. Second stays null if there is only one setting.
            if (picked.Distinct().Count() < picked.Count) return "Use each one only once.";
            command = command with { First = picked[0], Second = picked.ElementAtOrDefault(1), Wires = command.Name == "cut_wires" ? picked.ToArray() : null };
            return null;
        }
        catch (Exception) { return $"This needs: {string.Join(", ", settings.Keys)}."; }
    }

    // Checks what to pay for. Returns an error message, or null if it is fine.
    static string? ParsePay(JsonElement data, ref Command command)
    {
        try
        {
            using var args = JsonDocument.Parse(data.GetProperty("data").GetString() ?? "");
            // The list she sent, without doubles.
            var pay = args.RootElement.GetProperty("pay").EnumerateArray().Select(p => p.GetString() ?? "").Distinct().ToArray();
            if (pay.FirstOrDefault(p => !bills.ContainsKey(p)) is { } unknown) return $"'{unknown}' isn't on the list.";
            // Add up the costs and see if she can afford it.
            var cost = pay.Sum(p => bills[p]);
            if (pay.Length > 0 && cost > money)
            {
                if (refused < 2)
                    return $"{string.Join(" + ", pay.Select(p => $"{p} {bills[p]}"))} = {cost}, but you only have {money}. " +
                        $"Leave out bills of at least {cost - money} together.";
                // The third time: pay in the order she gave, until the money is gone.
                var left = money;
                pay = pay.Where(p => { if (bills[p] > left) return false; left -= bills[p]; return true; }).ToArray();
                adjusted = $"There wasn't enough money for everything. Paid: {(pay.Length == 0 ? "nothing" : string.Join(", ", pay))}.";
            }
            command = command with { Pay = pay };
            return null;
        }
        catch (Exception) { return "Give the list of things to pay for. It may be empty."; }
    }
}
