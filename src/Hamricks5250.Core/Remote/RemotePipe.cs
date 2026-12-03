using System.IO.Pipes;
using System.Text;
using System.Text.Json.Nodes;

namespace Hamricks5250.Core.Remote;

public static class RemotePipe
{
    /// <summary>One pipe per Windows user, so two people on a shared PC never see each other's sessions.</summary>
    public static string DefaultName => "Hamricks5250.Claude." + Environment.UserName.ToLowerInvariant();
    internal const int MaxLine = 1_000_000;
}

/// <summary>
/// Listens on a pipe that only the signed-in Windows user can open. The Claude connector program talks to it.
/// Each request is one JSON line: {"id":1,"tool":"read_screen","args":{}}. Each reply is one JSON line.
/// </summary>
public sealed class RemotePipeHost : IDisposable
{
    private readonly RemoteService _service;
    private readonly string _name;
    private CancellationTokenSource? _cts;
    private Mutex? _owner;

    public RemotePipeHost(RemoteService service, string? pipeName = null)
    {
        _service = service;
        _name = pipeName ?? RemotePipe.DefaultName;
    }

    public bool Running => _cts != null;

    /// <summary>Returns false when another Ham 5250 window of this user is already serving the connector.</summary>
    public bool Start()
    {
        if (_cts != null) return true;
        _owner = new Mutex(true, "Hamricks5250.ClaudeHost." + _name, out bool created);
        if (!created) { _owner.Dispose(); _owner = null; return false; }
        _cts = new CancellationTokenSource();
        _ = Task.Run(() => AcceptLoop(_cts.Token));
        return true;
    }

    public void Stop()
    {
        _cts?.Cancel();
        _cts = null;
        try { _owner?.ReleaseMutex(); } catch { }
        _owner?.Dispose();
        _owner = null;
    }

    public void Dispose() => Stop();

    private async Task AcceptLoop(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            NamedPipeServerStream? server = null;
            try
            {
                server = new NamedPipeServerStream(_name, PipeDirection.InOut, 8, PipeTransmissionMode.Byte,
                    PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                await server.WaitForConnectionAsync(ct);
                var s = server;
                server = null;
                _ = Task.Run(() => Serve(s, ct), ct);
            }
            catch (OperationCanceledException) { server?.Dispose(); return; }
            catch { server?.Dispose(); try { await Task.Delay(500, ct); } catch { return; } }
        }
    }

    private async Task Serve(NamedPipeServerStream pipe, CancellationToken ct)
    {
        using (pipe)
        {
            try
            {
                using var reader = new StreamReader(pipe, new UTF8Encoding(false), false, 4096, leaveOpen: true);
                using var writer = new StreamWriter(pipe, new UTF8Encoding(false), 4096, leaveOpen: true) { AutoFlush = true };
                var line = await reader.ReadLineAsync(ct);
                if (line == null || line.Length > RemotePipe.MaxLine) return;

                JsonNode? id = null;
                RemoteReply reply;
                try
                {
                    var msg = JsonNode.Parse(line) as JsonObject ?? throw new FormatException("not an object");
                    id = msg["id"]?.DeepClone();
                    var tool = msg["tool"]?.GetValue<string>() ?? "";
                    reply = await _service.HandleAsync(tool, msg["args"] as JsonObject, ct);
                }
                catch (OperationCanceledException) { return; }
                catch (Exception ex) when (ex is FormatException or System.Text.Json.JsonException or InvalidOperationException)
                {
                    reply = new RemoteReply(false, "Bad request to Ham 5250.");
                }
                await writer.WriteLineAsync(reply.ToJson(id).ToJsonString());
            }
            catch (IOException) { }
        }
    }
}

/// <summary>Used by the connector program: sends one request to the running Ham 5250 and returns its answer.</summary>
public sealed class RemotePipeClient
{
    private readonly string _name;
    public int ConnectTimeoutMs { get; set; } = 2500;
    public int ReplyTimeoutSeconds { get; set; } = 150;   // longer than the 60 s approval wait plus settling

    public RemotePipeClient(string? pipeName = null) => _name = pipeName ?? RemotePipe.DefaultName;

    public const string NotRunning =
        "Ham 5250 isn't reachable. Open Ham 5250 on this PC, go to Settings, and turn on " +
        "\"Let Claude Desktop use my 5250 sessions\". Then try again.";

    public async Task<RemoteReply> CallAsync(string tool, JsonObject args, CancellationToken ct)
    {
        try
        {
            using var pipe = new NamedPipeClientStream(".", _name, PipeDirection.InOut,
                PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
            await pipe.ConnectAsync(ConnectTimeoutMs, ct);
            using var reader = new StreamReader(pipe, new UTF8Encoding(false), false, 4096, leaveOpen: true);
            using var writer = new StreamWriter(pipe, new UTF8Encoding(false), 4096, leaveOpen: true) { AutoFlush = true };

            var req = new JsonObject { ["id"] = 1, ["tool"] = tool, ["args"] = args.DeepClone() };
            await writer.WriteLineAsync(req.ToJsonString());

            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(ReplyTimeoutSeconds));
            var line = await reader.ReadLineAsync(timeout.Token);
            if (line == null) return new RemoteReply(false, "Ham 5250 closed the connection without answering.");
            var obj = JsonNode.Parse(line) as JsonObject;
            return new RemoteReply(obj?["ok"]?.GetValue<bool>() ?? false, obj?["text"]?.GetValue<string>() ?? "");
        }
        catch (TimeoutException) { return new RemoteReply(false, NotRunning); }
        catch (IOException) { return new RemoteReply(false, NotRunning); }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return new RemoteReply(false, "Ham 5250 didn't answer in time.");
        }
    }
}
