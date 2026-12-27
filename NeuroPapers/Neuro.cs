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
// First and Second are the facts to compare for "inspect", or what was picked for "give" and "shoot".
// Pay is what to pay for, for "end_day". Wires is the order to cut them in, for "cut_wires".
record Command(string Name, string? First = null, string? Second = null, string[]? Pay = null, string[]? Wires = null);

// (static: there is only one connection, so other files write Neuro.Ask(...))
static class Neuro
{
    static readonly ClientWebSocket Socket = new();
    // A lock lets only one task through at a time, so two messages can't get mixed up.
    static readonly SemaphoreSlim SendLock = new(1, 1);
    static Task connected = Task.CompletedTask;  // finished once we are connected
    static volatile bool waiting;  // she still has to answer. volatile = used by several threads
    static int asks;  // how many questions we have asked
    static volatile int refused;  // how many answers to this question weren't accepted
    static string? adjusted;  // set when we changed her choice, to tell her
    // What she can fill in as the result of her check, for "approve".
    const string Fine = "nothing is wrong", Wrong = "something is wrong";
    static readonly SemaphoreSlim RegisterLock = new(1, 1);  // the same kind of lock, for Register
    static string[] registered = System.Array.Empty<string>();  // what she has been told she can do

    // What each action does, in words. Neuro reads these when she chooses.
    static readonly Dictionary<string, string> Descriptions = new()
    {
        ["approve"] = "Stamp APPROVED, hand the papers back and let the traveller in. First write down what you compared, " +
            "with the values: dates, sex, names, numbers and today's rules. Then say if anything is wrong.",
        ["deny"] = "Stamp DENIED, hand the papers back and turn the traveller away.",
        ["inspect"] = "Highlight two facts in inspect mode to see if they match. If they contradict each other, " +
            "the traveller is questioned.",
        ["check_rules"] = "Open the rulebook again and read the rules, and the cities of every country. This takes some time.",
        ["fingerprint"] = "Take the traveller's fingerprints, to compare them with the records.",
        ["search"] = "Search the traveller with the scanner for hidden items.",
        ["detain"] = "Have the guards arrest the traveller, instead of approving or denying.",
        ["give"] = "Hand one of your items to the person in front of you.",
        ["keep"] = "Don't hand anything over for now, and see what they do.",
        ["poison_passport"] = "Put the poison powder on the passport. It kills whoever touches it.",
        ["shoot"] = "Unlock a gun and shoot from the booth.",
        ["hold_fire"] = "Don't shoot. Leave it to the guards.",
        ["unscrew_bomb"] = "Take the four screws out of the bomb's cover.",
        ["cut_wires"] = "Cut the four wires of the bomb, in the order you give. A wrong order makes it explode.",
        ["confiscate_passport"] = "Put the passport in the confiscation drawer instead of giving it back.",
        ["end_day"] = "Pay for the chosen things and go to sleep. Leave the list empty to pay for nothing."
    };
    // Told to her when she tries to deny too early.
    public const string DenyRule = "You can only deny after an inspection has shown a discrepancy.";
    static volatile string[] allowed = System.Array.Empty<string>();         // actions in the current force
    static volatile Dictionary<string, Command> comparable = new();   // what "inspect" accepts
    static volatile Dictionary<string, int> bills = new();            // what "end_day" accepts, with the costs
    static volatile int money;  // what she can spend in the evening
    // What "give" and "shoot" accept: the names of their settings, and the values to pick from
    static volatile Dictionary<string, Dictionary<string, string[]>> choices = new();

    // Called once by Plugin.cs when the game starts.
    public static void Start() => connected = Connect();

    // Whether there is a Neuro server on the other side right now.
    public static bool Connected => connected.IsCompletedSuccessfully && Socket.State == WebSocketState.Open;

    // Connects and says hello.
    static async Task Connect()
    {
        // Port 8000 on this computer, unless the environment variable names another address.
        var url = Environment.GetEnvironmentVariable("NEURO_SDK_WS_URL") ?? "ws://localhost:8000";
        try { await Socket.ConnectAsync(new Uri(url), CancellationToken.None); }
        catch (Exception)
        {
            Plugin.Logger.LogWarning($"Neuro: no server at {url}, so you play yourself. Start the server, then restart the game.");
            throw;  // "connected" has failed now
        }
        await Send("startup", new { });
        _ = Listen();  // start listening, but don't wait for it ("_ =" means: ignore the result)
    }

    // Asks Neuro to pick one of the actions. Only those are registered while she decides.
    //   state       = the situation: papers, rules, conversation
    //   query       = the question
    //   actions     = the names of what she may pick
    //   comparisons = what "inspect" can compare
    //   news        = only what she doesn't know yet. If this is given, she may act freely first: she hears the
    //                 news, then gets a reminder, and only then the question that she has to answer.
    //   toPay, credits, toChoose = only for the evening, and for "give" and "shoot"
    public static async void Ask(string state, string query, List<string> actions, Dictionary<string, Command> comparisons,
        Dictionary<string, int>? toPay = null, int credits = 0,
        Dictionary<string, Dictionary<string, string[]>>? toChoose = null, string? news = null)
    {
        try
        {
            await connected;  // in case we aren't connected yet
            // Remember what is allowed, to check her answer in Listen().
            comparable = comparisons;
            bills = toPay ?? new();
            money = credits;
            choices = toChoose ?? new();
            allowed = actions.ToArray();
            var ask = ++asks;  // the number of this question
            refused = 0;
            forced = (state, query);
            waiting = true;  // before Register, because she can act as soon as she knows the actions
            await Register(actions, comparisons.Keys.ToArray());

            // Whether this question is still open. After a refused answer, AskOnceMore goes on with it.
            bool Open() => waiting && ask == asks && refused == 0;
            if (news != null && Settings.FreeActions)
            {
                if (!Open()) return;
                await Send("context", new { message = news, silent = false });
                await Task.Delay(Settings.NudgeSeconds * 1000);
                if (!Open()) return;
                Plugin.Logger.LogInfo("ASK reminder");
                await Send("context", new { message = "The person at your booth is still waiting. Use one of your actions: " +
                    string.Join(", ", allowed) + ".", silent = false });
                await Task.Delay(Settings.NudgeSeconds * 1000);
                if (!Open()) return;
                Plugin.Logger.LogInfo("ASK forced, she didn't act by herself");
            }
            // ephemeral_context: she doesn't have to remember all this text after answering.
            await Send("actions/force", new { state, query, ephemeral_context = true, action_names = allowed });

            await KeepAsking(ask, refused);
        }
        catch (Exception e) { Plugin.Logger.LogError($"Neuro: {e.Message}"); }
    }

    // Gary drops a question if the AI fails to answer it a few times. Without this the game would wait forever.
    // Only two more times: every question can cost tokens. ask and count tell if it is still the same question.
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
            await Send("actions/force", new { state = forced.State, query = $"You haven't answered yet. {forced.Query}",
                ephemeral_context = true, action_names = allowed });
        }
        await Task.Delay(40_000);
        if (Open()) Plugin.Logger.LogWarning("Neuro: still no answer, so I stop asking. In Gary, turn off the option that lets the " +
            $"AI do nothing. Press {Settings.SwitchKey} to play yourself, and once more to let the AI try again.");
    }

    static (string State, string Query) forced;  // the last question, to ask it again

    // Her answer wasn't accepted. Neuro tries again by herself, but other AIs may wait for a new question.
    static async Task AskOnceMore(string error)
    {
        var (ask, count) = (asks, refused);
        await Task.Delay(8000);
        if (!waiting || ask != asks || count != refused) return;  // she has answered, or it isn't needed any more
        Plugin.Logger.LogInfo("ASK again, the last answer wasn't accepted");
        try
        {
            await Send("actions/force", new { state = forced.State, query = $"Your last choice wasn't possible: {error} Choose again. {forced.Query}",
                ephemeral_context = true, action_names = allowed });
            await KeepAsking(ask, count);
        }
        catch (Exception e) { Plugin.Logger.LogError($"Neuro: {e.Message}"); }
    }

    // Tells Neuro something without asking anything, such as the text of the ending.
    // silent = just so she knows, she isn't expected to react to it
    public static async void Tell(string message, bool silent = false)
    {
        try { await Send("context", new { message, silent }); }
        catch (Exception e) { Plugin.Logger.LogError($"Neuro: {e.Message}"); }
    }

    // Takes the question back, e.g. because the traveller left
    public static async void Cancel()
    {
        waiting = false;
        try { await Register(new(), System.Array.Empty<string>()); }  // no actions any more
        catch (Exception e) { Plugin.Logger.LogError($"Neuro: {e.Message}"); }
    }

    // Replaces all registered actions with these
    static async Task Register(List<string> actions, string[] comparisons)
    {
        await RegisterLock.WaitAsync();  // wait for our turn
        try
        {
            // First take away the old actions...
            if (registered.Length > 0) await Send("actions/unregister", new { action_names = registered });
            registered = actions.ToArray();
            if (registered.Length == 0) return;
            // ...then send the new ones. A "schema" describes what has to be filled in with an action.
            // "name switch" picks the right description for each action:
            await Send("actions/register", new { actions = actions.Select(name => name switch
            {
                // inspect: pick one comparison ("enum" = a list to pick from)
                "inspect" => new {
                    name,
                    description = Descriptions[name],
                    schema = new {
                        type = "object",
                        properties = new { compare = new { type = "string", @enum = comparisons } },
                        required = new[] { "compare" }
                    }
                },
                // approve: what she compared, and only then the result. Writing it down makes AIs look before they decide.
                "approve" => new {
                    name,
                    description = Descriptions[name],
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
                    description = Descriptions[name],
                    schema = new {
                        type = "object",
                        properties = new { pay = new {
                            type = "array",
                            items = new { type = "string", @enum = bills.Keys.ToArray() }
                        } },
                        required = new[] { "pay" }
                    }
                },
                // give and shoot: pick one value for each setting
                _ when choices.TryGetValue(name, out var settings) => new {
                    name,
                    description = Descriptions[name],
                    schema = new {
                        type = "object",
                        properties = settings.ToDictionary(s => s.Key, s => new { type = "string", @enum = s.Value }),
                        required = settings.Keys.ToArray()
                    }
                },
                // everything else: only a name, nothing to fill in
                _ => (object)new { name, description = Descriptions[name] }
            }).ToArray() });
        }
        finally { RegisterLock.Release(); }  // always, also after an error
    }

    // Sends one message, as JSON.
    static async Task Send(string command, object data)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(new { command, game = "Papers, Please", data });
        await SendLock.WaitAsync();
        try { await Socket.SendAsync(new ArraySegment<byte>(bytes), WebSocketMessageType.Text, true, CancellationToken.None); }
        finally { SendLock.Release(); }
    }

    // Waits for messages from Neuro for as long as the connection is open.
    static async Task Listen()
    {
        var buffer = new byte[4096];  // room for 4096 bytes at a time
        try
        {
            while (Socket.State == WebSocketState.Open)
            {
                // A long message comes in parts: put them together until it is complete.
                using var message = new MemoryStream();
                WebSocketReceiveResult part;
                do
                {
                    part = await Socket.ReceiveAsync(new ArraySegment<byte>(buffer), CancellationToken.None);
                    message.Write(buffer, 0, part.Count);
                } while (!part.EndOfMessage);
                if (part.MessageType == WebSocketMessageType.Close) break;

                // Text -> JSON.
                using var json = JsonDocument.Parse(Encoding.UTF8.GetString(message.ToArray()));
                var root = json.RootElement;
                if (root.GetProperty("command").GetString() != "action") continue;  // we only care about her choices

                var data = root.GetProperty("data");
                var id = data.GetProperty("id").GetString();  // must be sent back with the result
                var name = data.GetProperty("name").GetString();
                var command = new Command(name ?? "");
                // Is it allowed? error stays null if everything is fine.
                var error = !waiting || allowed.Contains(name) ? null
                    : name == "deny" ? DenyRule : "That action isn't available right now.";
                adjusted = null;
                // Actions with something to fill in: check that too. "ref" lets the function change our command.
                if (waiting && error == null && name == "inspect") error = ParseInspect(data, ref command);
                if (waiting && error == null && name == "approve") error = ParseApprove(data);
                if (waiting && error == null && name == "end_day") error = ParsePay(data, ref command);
                if (waiting && error == null && choices.TryGetValue(name ?? "", out var settings))
                    error = ParseChoice(data, settings, ref command);

                var accepted = waiting && error == null;
                if (accepted)
                {
                    waiting = false;
                    Auto.Decisions.Enqueue(command);  // Auto.Tick() picks it up in the next frame
                }

                Plugin.Logger.LogInfo($"DECISION {command} (accepted: {accepted}) {error}");
                // Tell her whether it worked.
                await Send("action/result", new {
                    id,
                    success = error == null, // false makes Neuro try again
                    message = error ?? (accepted ? adjusted ?? "Decision received." : "There is nothing to decide right now.")
                });
                if (waiting && error != null)
                {
                    refused++;
                    _ = AskOnceMore(error);
                }
                if (accepted) await Register(new(), System.Array.Empty<string>());  // she has chosen, so take the actions away
            }
        }
        catch (Exception e) { Plugin.Logger.LogError($"Neuro: {e.Message}"); }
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

    // Looks up what to compare. Returns an error message, or null if it is fine.
    static string? ParseInspect(JsonElement data, ref Command command)
    {
        // What she filled in is itself JSON, as text inside the message. So read it once more.
        try
        {
            using var args = JsonDocument.Parse(data.GetProperty("data").GetString() ?? "");
            var name = args.RootElement.GetProperty("compare").GetString() ?? "";
            if (!comparable.TryGetValue(name, out var found)) return "Pick a comparison from the list, copied exactly.";
            command = found;
            return null;
        }
        catch (Exception) { return "Inspecting needs a comparison from the list."; }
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
