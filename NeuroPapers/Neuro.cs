using System.Net.WebSockets;
using System.Text;
using System.Text.Json;

// First and Second are the facts to compare, for "inspect". Pay is what to pay for, for "end_day".
record Command(string Name, string? First = null, string? Second = null, string[]? Pay = null);

static class Neuro
{
    static readonly ClientWebSocket Socket = new();
    static readonly SemaphoreSlim SendLock = new(1, 1);
    static Task connected = Task.CompletedTask;
    static volatile bool waiting;
    static int asks;
    static readonly SemaphoreSlim RegisterLock = new(1, 1);
    static string[] registered = System.Array.Empty<string>();

    static readonly Dictionary<string, string> Descriptions = new()
    {
        ["approve"] = "Stamp APPROVED, hand the papers back and let the traveller in.",
        ["deny"] = "Stamp DENIED, hand the papers back and turn the traveller away.",
        ["inspect"] = "Highlight two facts in inspect mode to see if they match. If they contradict each other, " +
            "the traveller is questioned.",
        ["fingerprint"] = "Take the traveller's fingerprints, to compare them with the records.",
        ["search"] = "Search the traveller with the scanner for hidden items.",
        ["detain"] = "Have the guards arrest the traveller.",
        ["confiscate_passport"] = "Put the passport in the confiscation drawer instead of giving it back.",
        ["end_day"] = "Pay for the chosen things and go to sleep. Leave the list empty to pay for nothing."
    };
    public const string DenyRule = "You can only deny after an inspection has shown a discrepancy.";
    static volatile string[] allowed = System.Array.Empty<string>();         // actions in the current force
    static volatile Dictionary<string, Command> comparable = new();   // what "inspect" accepts
    static volatile Dictionary<string, int> bills = new();            // what "end_day" accepts, with the costs
    static volatile int money;

    public static void Start() => connected = Connect();

    static async Task Connect()
    {
        var url = Environment.GetEnvironmentVariable("NEURO_SDK_WS_URL") ?? "ws://localhost:8000";
        await Socket.ConnectAsync(new Uri(url), CancellationToken.None);
        await Send("startup", new { });
        _ = Listen();
    }

    // Asks Neuro to pick one of the actions. Only those are registered while she decides.
    public static async void Ask(string state, string query, List<string> actions, Dictionary<string, Command> comparisons,
        Dictionary<string, int>? toPay = null, int credits = 0)
    {
        try
        {
            await connected;
            comparable = comparisons;
            bills = toPay ?? new();
            money = credits;
            await Register(actions, comparisons.Keys.ToArray());
            allowed = actions.ToArray();
            var ask = ++asks;
            waiting = true;
            await Send("actions/force", new { state, query, ephemeral_context = true, action_names = allowed });

            await Task.Delay(20_000);
            if (waiting && ask == asks)
                Plugin.Logger.LogWarning("Neuro: no answer after 20 s. Check that Gary isn't paused, e.g. because " +
                    "the daily limit of free AI requests is used up. If you use Randy, " +
                    "restart it: it gets stuck when the game closes in the middle of an action.");
        }
        catch (Exception e) { Plugin.Logger.LogError($"Neuro: {e.Message}"); }
    }

    // Takes the question back, e.g. because the traveller left
    public static async void Cancel()
    {
        waiting = false;
        try { await Register(new(), System.Array.Empty<string>()); }
        catch (Exception e) { Plugin.Logger.LogError($"Neuro: {e.Message}"); }
    }

    // Replaces all registered actions with these
    static async Task Register(List<string> actions, string[] comparisons)
    {
        await RegisterLock.WaitAsync();
        try
        {
            if (registered.Length > 0) await Send("actions/unregister", new { action_names = registered });
            registered = actions.ToArray();
            if (registered.Length == 0) return;
            await Send("actions/register", new { actions = actions.Select(name => name switch
            {
                "inspect" => new {
                    name,
                    description = Descriptions[name],
                    schema = new {
                        type = "object",
                        properties = new { compare = new { type = "string", @enum = comparisons } },
                        required = new[] { "compare" }
                    }
                },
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
                _ => (object)new { name, description = Descriptions[name] }
            }).ToArray() });
        }
        finally { RegisterLock.Release(); }
    }

    static async Task Send(string command, object data)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(new { command, game = "Papers, Please", data });
        await SendLock.WaitAsync();
        try { await Socket.SendAsync(new ArraySegment<byte>(bytes), WebSocketMessageType.Text, true, CancellationToken.None); }
        finally { SendLock.Release(); }
    }

    static async Task Listen()
    {
        var buffer = new byte[4096];
        try
        {
            while (Socket.State == WebSocketState.Open)
            {
                using var message = new MemoryStream();
                WebSocketReceiveResult part;
                do
                {
                    part = await Socket.ReceiveAsync(new ArraySegment<byte>(buffer), CancellationToken.None);
                    message.Write(buffer, 0, part.Count);
                } while (!part.EndOfMessage);
                if (part.MessageType == WebSocketMessageType.Close) break;

                using var json = JsonDocument.Parse(Encoding.UTF8.GetString(message.ToArray()));
                var root = json.RootElement;
                if (root.GetProperty("command").GetString() != "action") continue;

                var data = root.GetProperty("data");
                var id = data.GetProperty("id").GetString();
                var name = data.GetProperty("name").GetString();
                var command = new Command(name ?? "");
                var error = !waiting || allowed.Contains(name) ? null
                    : name == "deny" ? DenyRule : "That action isn't available right now.";
                if (waiting && error == null && name == "inspect") error = ParseInspect(data, ref command);
                if (waiting && error == null && name == "end_day") error = ParsePay(data, ref command);

                var accepted = waiting && error == null;
                if (accepted)
                {
                    waiting = false;
                    Auto.Decisions.Enqueue(command);
                }

                Plugin.Logger.LogInfo($"DECISION {command} (accepted: {accepted}) {error}");
                await Send("action/result", new {
                    id,
                    success = error == null, // false makes Neuro try again
                    message = error ?? (accepted ? "Decision received." : "There is nothing to decide right now.")
                });
                if (accepted) await Register(new(), System.Array.Empty<string>());
            }
        }
        catch (Exception e) { Plugin.Logger.LogError($"Neuro: {e.Message}"); }
    }

    // Looks up what to compare. Returns an error message, or null if it is fine.
    static string? ParseInspect(JsonElement data, ref Command command)
    {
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

    // Checks what to pay for. Returns an error message, or null if it is fine.
    static string? ParsePay(JsonElement data, ref Command command)
    {
        try
        {
            using var args = JsonDocument.Parse(data.GetProperty("data").GetString() ?? "");
            var pay = args.RootElement.GetProperty("pay").EnumerateArray().Select(p => p.GetString() ?? "").Distinct().ToArray();
            if (pay.FirstOrDefault(p => !bills.ContainsKey(p)) is { } unknown) return $"'{unknown}' isn't on the list.";
            var cost = pay.Sum(p => bills[p]);
            if (pay.Length > 0 && cost > money) return $"That costs {cost}, but you only have {money}. Pick less.";
            command = command with { Pay = pay };
            return null;
        }
        catch (Exception) { return "Give the list of things to pay for. It may be empty."; }
    }
}
