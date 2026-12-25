using System.Net.WebSockets;
using System.Text;
using System.Text.Json;

static class Neuro
{
    static readonly ClientWebSocket Socket = new();
    static readonly SemaphoreSlim SendLock = new(1, 1);
    static Task connected = Task.CompletedTask;
    static volatile bool waiting;

    public static void Start() => connected = Connect();

    static async Task Connect()
    {
        var url = Environment.GetEnvironmentVariable("NEURO_SDK_WS_URL") ?? "ws://localhost:8000";
        await Socket.ConnectAsync(new Uri(url), CancellationToken.None);
        await Send("startup", new { });
        await Send("actions/register", new { actions = new[] {
            new { name = "approve", description = "Stamp APPROVED and let the traveller in." },
            new { name = "deny", description = "Stamp DENIED and turn the traveller away." }
        }});
        _ = Listen();
    }

    public static async void Ask(string state)
    {
        try
        {
            await connected;
            waiting = true;
            await Send("actions/force", new {
                state,
                query = "Check the documents, then approve or deny this traveller.",
                ephemeral_context = true,
                action_names = new[] { "approve", "deny" }
            });
        }
        catch (Exception e) { Plugin.Logger.LogError($"Neuro: {e.Message}"); }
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
                var valid = name is "approve" or "deny";
                var accepted = valid && waiting;
                if (accepted) waiting = false;
                if (accepted) Auto.Decisions.Enqueue(name == "approve");

                Plugin.Logger.LogInfo($"DECISION {name} (accepted: {accepted})");
                await Send("action/result", new {
                    id,
                    success = valid,
                    message = !valid ? "Unknown action." : accepted ? "Decision received." : "No traveller is waiting."
                });
            }
        }
        catch (Exception e) { Plugin.Logger.LogError($"Neuro: {e.Message}"); }
    }
}