using System.Text.Json;
using System.Text.Json.Nodes;

namespace Hamricks5250.Core.Remote;

/// <summary>
/// A minimal MCP server over stdio (newline-delimited JSON-RPC), which is how Claude Desktop talks to a local connector.
/// stdout carries only protocol messages; nothing else may ever be written to it.
/// </summary>
public sealed class McpStdioServer
{
    private static readonly string[] KnownVersions = { "2024-11-05", "2025-03-26", "2025-06-18" };
    private const string LatestVersion = "2025-06-18";

    private readonly TextReader _in;
    private readonly TextWriter _out;
    private readonly Func<string, JsonObject, CancellationToken, Task<RemoteReply>> _call;
    private readonly string _version;
    private readonly object _writeLock = new();

    public McpStdioServer(TextReader input, TextWriter output,
        Func<string, JsonObject, CancellationToken, Task<RemoteReply>> call, string version)
    {
        _in = input;
        _out = output;
        _call = call;
        _version = version;
    }

    public async Task RunAsync(CancellationToken ct)
    {
        var running = new List<Task>();
        string? line;
        while (!ct.IsCancellationRequested && (line = await _in.ReadLineAsync(ct)) != null)
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            var l = line;
            running.Add(Task.Run(() => HandleLineAsync(l, ct), ct));
            running.RemoveAll(t => t.IsCompleted);
        }
        try { await Task.WhenAll(running); } catch (OperationCanceledException) { }
    }

    private async Task HandleLineAsync(string line, CancellationToken ct)
    {
        JsonNode? id = null;
        try
        {
            JsonNode? node;
            try { node = JsonNode.Parse(line); }
            catch (JsonException) { Error(null, -32700, "Parse error"); return; }
            if (node is not JsonObject msg) { Error(null, -32600, "Invalid request"); return; }

            id = msg["id"]?.DeepClone();
            string? method = msg["method"] is JsonValue m && m.TryGetValue<string>(out var ms) ? ms : null;
            if (method == null) return;                       // a response from the client: nothing for us to do
            bool isNotification = !msg.ContainsKey("id");

            switch (method)
            {
                case "initialize":
                    Result(id, Initialize(msg["params"] as JsonObject));
                    break;
                case "ping":
                    Result(id, new JsonObject());
                    break;
                case "tools/list":
                    Result(id, new JsonObject { ["tools"] = RemoteTools.Definitions() });
                    break;
                case "tools/call":
                    await CallTool(id, msg["params"] as JsonObject, ct);
                    break;
                default:
                    if (!isNotification) Error(id, -32601, $"Method not found: {method}");
                    break;
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            if (id != null) Error(id, -32603, "Internal error: " + ex.Message);
        }
    }

    private JsonObject Initialize(JsonObject? p)
    {
        string? asked = p?["protocolVersion"] is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;
        return new JsonObject
        {
            ["protocolVersion"] = asked != null && KnownVersions.Contains(asked) ? asked : LatestVersion,
            ["capabilities"] = new JsonObject { ["tools"] = new JsonObject() },
            ["serverInfo"] = new JsonObject { ["name"] = "ham-5250", ["title"] = "Ham 5250 terminal", ["version"] = _version },
            ["instructions"] = RemoteTools.ServerInstructions,
        };
    }

    private async Task CallTool(JsonNode? id, JsonObject? p, CancellationToken ct)
    {
        string? name = p?["name"] is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;
        if (name == null || !RemoteTools.Names.Contains(name))
        {
            Error(id, -32602, $"Unknown tool: {name}");
            return;
        }
        var args = p?["arguments"] as JsonObject ?? new JsonObject();
        RemoteReply reply;
        try { reply = await _call(name, args, ct); }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex) { reply = new RemoteReply(false, "Ham 5250 hit a problem: " + ex.Message); }
        Result(id, new JsonObject
        {
            ["content"] = new JsonArray(new JsonObject { ["type"] = "text", ["text"] = reply.Text }),
            ["isError"] = !reply.Ok,
        });
    }

    private void Result(JsonNode? id, JsonObject result) =>
        Write(new JsonObject { ["jsonrpc"] = "2.0", ["id"] = id?.DeepClone(), ["result"] = result });

    private void Error(JsonNode? id, int code, string message) =>
        Write(new JsonObject
        {
            ["jsonrpc"] = "2.0",
            ["id"] = id?.DeepClone(),
            ["error"] = new JsonObject { ["code"] = code, ["message"] = message },
        });

    private void Write(JsonObject obj)
    {
        var text = obj.ToJsonString();   // compact, single line
        lock (_writeLock) { _out.WriteLine(text); _out.Flush(); }
    }
}
