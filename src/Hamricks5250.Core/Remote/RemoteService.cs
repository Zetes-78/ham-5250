using System.Diagnostics;
using System.Text.Json.Nodes;

namespace Hamricks5250.Core.Remote;

/// <summary>
/// The rules for what Claude may do in a 5250 session. Reading is allowed while the connector is on.
/// Typing and key presses each need the person's approval, on the exact screen Claude saw.
/// Hidden (password) fields can never be read or typed into.
/// </summary>
public sealed class RemoteService
{
    private readonly ITerminalAccess _terminal;
    private readonly Func<string, CancellationToken, Task<bool>> _approve;
    private readonly Func<bool> _enabled;
    private readonly Action<string>? _audit;
    private readonly SemaphoreSlim _writeLock = new(1, 1);

    public int SettleMs { get; set; } = 450;
    public int MaxWaitMs { get; set; } = 6000;
    public int ApprovalTimeoutSeconds { get; set; } = 60;
    public int MaxTypeLength { get; set; } = 200;

    /// <summary>Short status text for the Ham 5250 status bar ("Claude read the screen").</summary>
    public event Action<string>? Activity;

    public RemoteService(ITerminalAccess terminal, Func<string, CancellationToken, Task<bool>> approve,
        Func<bool> enabled, Action<string>? audit = null)
    {
        _terminal = terminal;
        _approve = approve;
        _enabled = enabled;
        _audit = audit;
    }

    public async Task<RemoteReply> HandleAsync(string tool, JsonObject? args, CancellationToken ct)
    {
        args ??= new JsonObject();
        if (!_enabled())
            return Fail("The Claude connector is turned off in Ham 5250. Ask the person to turn it on under Settings.");
        try
        {
            return tool switch
            {
                RemoteTools.ListSessions => Log(tool, "", Ok(RemoteFormat.Sessions(_terminal.Sessions()))),
                RemoteTools.ReadScreen => ReadScreen(args),
                RemoteTools.ReadTable => ReadTable(args),
                RemoteTools.TypeText => await Locked(() => TypeText(args, ct), ct),
                RemoteTools.PressKey => await Locked(() => PressKey(args, ct), ct),
                _ => Fail($"Unknown tool '{tool}'."),
            };
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex) { return Fail("Ham 5250 hit a problem: " + ex.Message); }
    }

    // ---------------------------------------------------------------- reading

    private RemoteReply ReadScreen(JsonObject args)
    {
        if (!TryGetScreen(args, out var snap, out var error)) return Fail(error!);
        Activity?.Invoke("Claude read the screen");
        return Log(RemoteTools.ReadScreen, $"session {snap!.Session}", Ok(RemoteFormat.Screen(snap)));
    }

    private RemoteReply ReadTable(JsonObject args)
    {
        if (!TryGetScreen(args, out var snap, out var error)) return Fail(error!);
        var tsv = ScreenTools.ToTable(snap!.Lines);
        Activity?.Invoke("Claude read a table from the screen");
        var text = string.IsNullOrWhiteSpace(tsv)
            ? "There is no list or table on this screen."
            : "Tab-separated rows found on the screen (the first row is usually the column headings):\r\n" + tsv.TrimEnd();
        return Log(RemoteTools.ReadTable, $"session {snap.Session}", Ok(text));
    }

    // ---------------------------------------------------------------- typing

    private async Task<RemoteReply> TypeText(JsonObject args, CancellationToken ct)
    {
        string? text = Args.Str(args, "text");
        if (string.IsNullOrEmpty(text)) return Fail("'text' is required.");
        if (text.Length > MaxTypeLength) return Fail($"Type at most {MaxTypeLength} characters at a time.");
        if (text.Any(char.IsControl))
            return Fail("The text can't contain line breaks or control characters. Use 'press' to send Enter or another key.");

        string? pressName = Args.Str(args, "press");
        string? key = null;
        if (!string.IsNullOrWhiteSpace(pressName))
        {
            key = RemoteKeys.Parse(pressName);
            if (key == null) return Fail(NotAllowedKey(pressName));
        }

        if (!TryGetScreen(args, out var snap, out var error)) return Fail(error!);
        if (!snap!.Connected) return Fail("This session isn't connected to the IBM i.");
        if (snap.InputInhibited) return Fail(LockedMessage(snap));

        int? row = Args.Int(args, "row"), col = Args.Int(args, "column") ?? Args.Int(args, "col");
        if ((row == null) != (col == null)) return Fail("Give both 'row' and 'column', or neither to type at the cursor.");
        int targetRow = snap.CursorRow, targetCol = snap.CursorCol;
        if (row != null)
        {
            if (row < 1 || row > snap.Rows || col < 1 || col > snap.Cols)
                return Fail($"Row must be 1-{snap.Rows} and column 1-{snap.Cols}.");
            targetRow = row.Value - 1;
            targetCol = col!.Value - 1;
        }

        int pos = targetRow * snap.Cols + targetCol;
        var field = snap.Fields.FirstOrDefault(f =>
        {
            int start = f.Row * snap.Cols + f.Col;
            return pos >= start && pos < start + f.Length;
        });
        if (field == null)
            return Fail($"Row {targetRow + 1}, column {targetCol + 1} is not inside an input field. Fields on this screen:\n"
                        + string.Join("\n", snap.Fields.Where(f => !f.Hidden).Take(12)
                            .Select(f => $"- row {f.Row + 1}, column {f.Col + 1}, length {f.Length}")));
        if (field.Hidden)
            return Fail("That field hides what is typed (like a password). Claude may not read or fill it. Ask the person to type it themselves.");

        int room = field.Row * snap.Cols + field.Col + field.Length - pos;
        if (text.Length > room)
            return Fail($"That is {text.Length} characters but only {room} fit from there to the end of the field.");

        var desc = $"Type:  {text}\n"
                   + $"Where: row {targetRow + 1}, column {targetCol + 1} (a {field.Length}-character field)\n"
                   + (key != null ? $"Then press: {key}\n" : "")
                   + ScreenContext(snap, targetRow);
        bool explicitSpot = row != null;
        string done = key == null ? $"Typed {text.Length} characters." : $"Typed {text.Length} characters and pressed {key}.";
        return await ApproveAndRun(RemoteTools.TypeText, snap, desc, $"typed {text.Length} chars" + (key != null ? " + " + key : ""),
            () =>
            {
                if (explicitSpot) _terminal.MoveCursor(snap.Session, targetRow, targetCol);
                _terminal.TypeText(snap.Session, text);
                if (key != null) _terminal.PressKey(snap.Session, key);
            }, done, ct);
    }

    // ---------------------------------------------------------------- keys

    private async Task<RemoteReply> PressKey(JsonObject args, CancellationToken ct)
    {
        string? name = Args.Str(args, "key");
        var key = RemoteKeys.Parse(name);
        if (key == null) return Fail(NotAllowedKey(name));

        if (!TryGetScreen(args, out var snap, out var error)) return Fail(error!);
        if (!snap!.Connected) return Fail("This session isn't connected to the IBM i.");
        if (snap.InputInhibited && key != "Reset") return Fail(LockedMessage(snap));

        var desc = $"Press: {key}\n";
        if (key.Length >= 2 && key[0] == 'F' && int.TryParse(key.AsSpan(1), out int n))
        {
            var label = snap.Lines.Select(l => ScreenTools.FindHotspots(l)
                    .Where(h => h.Kind == HotspotKind.FunctionKey && h.Number == n)
                    .Select(h => l.Substring(h.Start, h.End - h.Start + 1).Trim()).FirstOrDefault())
                .FirstOrDefault(s => s != null);
            if (label != null) desc += $"The screen shows: \"{label}\"\n";
        }
        if (key == "Enter") desc += "(Enter sends everything typed on this screen to the IBM i.)\n";
        desc += $"Cursor: row {snap.CursorRow + 1}, column {snap.CursorCol + 1}\n" + ScreenContext(snap, snap.CursorRow);

        return await ApproveAndRun(RemoteTools.PressKey, snap, desc, "pressed " + key,
            () => _terminal.PressKey(snap.Session, key), $"Pressed {key}.", ct);
    }

    // ---------------------------------------------------------------- shared

    private async Task<RemoteReply> ApproveAndRun(string tool, ScreenSnapshot before, string description, string summary,
        Action perform, string done, CancellationToken ct)
    {
        Activity?.Invoke("Claude is asking to " + summary.Replace("typed", "type").Replace("pressed", "press") + " - waiting for you");
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(TimeSpan.FromSeconds(ApprovalTimeoutSeconds));
        bool approved;
        try { approved = await _approve(description, cts.Token); }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            Activity?.Invoke("Claude's request timed out");
            return Log(tool, summary, Fail($"No answer within {ApprovalTimeoutSeconds} seconds, so it was treated as No. Nothing was done."), "timed out");
        }
        if (!approved)
        {
            Activity?.Invoke("You denied Claude's request");
            return Log(tool, summary, Fail("The person chose Deny in Ham 5250. Nothing was done. Do not ask again unless they tell you to."), "denied");
        }

        var now = _terminal.Read(before.Session);
        if (now == null || now.Fingerprint != before.Fingerprint)
            return Log(tool, summary, Fail("The screen changed while waiting for approval, so nothing was done. Read the screen again, and ask again if it is still needed."), "screen changed");

        perform();
        var after = await Settle(before.Session, ct) ?? now;
        var text = done;
        if (after.InputInhibited && !string.IsNullOrWhiteSpace(after.InhibitReason))
            text += $" Warning: the keyboard is now locked ({after.InhibitReason}).";
        Activity?.Invoke("Claude: " + done.TrimEnd('.').ToLowerInvariant());
        return Log(tool, summary, Ok(text + "\n\n" + RemoteFormat.Screen(after)), "done");
    }

    private async Task<ScreenSnapshot?> Settle(int session, CancellationToken ct)
    {
        var sw = Stopwatch.StartNew();
        await Task.Delay(Math.Min(150, SettleMs), ct);
        var last = _terminal.Read(session);
        long lastChange = sw.ElapsedMilliseconds;
        while (sw.ElapsedMilliseconds < MaxWaitMs)
        {
            await Task.Delay(80, ct);
            var cur = _terminal.Read(session);
            if (cur == null) return last;
            if (last == null || cur.Fingerprint != last.Fingerprint) { last = cur; lastChange = sw.ElapsedMilliseconds; }
            else if (sw.ElapsedMilliseconds - lastChange >= SettleMs) break;
        }
        return last;
    }

    private async Task<RemoteReply> Locked(Func<Task<RemoteReply>> body, CancellationToken ct)
    {
        await _writeLock.WaitAsync(ct);   // one prompt at a time
        try { return await body(); }
        finally { _writeLock.Release(); }
    }

    private bool TryGetScreen(JsonObject args, out ScreenSnapshot? snap, out string? error)
    {
        snap = null;
        var list = _terminal.Sessions();
        int number;
        var asked = Args.Int(args, "session");
        if (asked != null)
        {
            if (!list.Any(s => s.Number == asked)) { error = $"There is no session {asked}.\n" + RemoteFormat.Sessions(list); return false; }
            number = asked.Value;
        }
        else if (list.Count == 1) number = list[0].Number;
        else if (list.Count == 0) { error = "No sessions are open in Ham 5250."; return false; }
        else { error = "Several sessions are open. Say which one with 'session'.\n" + RemoteFormat.Sessions(list); return false; }

        snap = _terminal.Read(number);
        error = snap == null ? $"Could not read session {number}." : null;
        return snap != null;
    }

    private static string ScreenContext(ScreenSnapshot s, int row)
    {
        var title = s.Lines.Select(l => l.Trim()).FirstOrDefault(l => l.Length > 0) ?? "";
        var line = row >= 0 && row < s.Lines.Count ? s.Lines[row] : "";
        return $"Screen: \"{RemoteFormat.Clip(title, 60)}\"\nThat line reads: \"{RemoteFormat.Clip(line, 70)}\"";
    }

    private static string LockedMessage(ScreenSnapshot s) =>
        "The keyboard is locked" + (string.IsNullOrWhiteSpace(s.InhibitReason) ? "" : $" ({s.InhibitReason})") +
        ". Only the Reset key will work until it is cleared.";

    private static string NotAllowedKey(string? name) =>
        $"'{name}' is not a key Claude may press. Allowed: {string.Join(", ", RemoteKeys.Allowed)}.";

    private static RemoteReply Ok(string text) => new(true, text);
    private static RemoteReply Fail(string text) => new(false, text);

    private RemoteReply Log(string tool, string summary, RemoteReply reply, string? outcome = null)
    {
        _audit?.Invoke($"{tool} | {summary} | {outcome ?? (reply.Ok ? "ok" : "refused")}");
        return reply;
    }
}

/// <summary>Forgiving readers for tool arguments (clients sometimes send numbers as strings).</summary>
internal static class Args
{
    public static string? Str(JsonObject o, string name) =>
        o[name] is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;

    public static int? Int(JsonObject o, string name)
    {
        if (o[name] is not JsonValue v) return null;
        if (v.TryGetValue<int>(out var i)) return i;
        if (v.TryGetValue<double>(out var d) && d == Math.Floor(d)) return (int)d;
        if (v.TryGetValue<string>(out var s) && int.TryParse(s, out var p)) return p;
        return null;
    }
}
