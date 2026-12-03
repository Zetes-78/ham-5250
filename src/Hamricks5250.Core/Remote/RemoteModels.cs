using System.Text.Json.Nodes;

namespace Hamricks5250.Core.Remote;

/// <summary>One open 5250 session (a tab in Ham 5250).</summary>
public sealed record SessionInfo(int Number, string Name, string Device, bool Connected);

/// <summary>An input field. Row and Col are 0-based here; the text shown to Claude is 1-based.</summary>
public sealed record FieldInfo(int Row, int Col, int Length, bool Hidden);

/// <summary>A point-in-time copy of one screen. Hidden (password) fields are already blank in Lines.</summary>
public sealed record ScreenSnapshot(
    int Session, string Name, int Rows, int Cols, IReadOnlyList<string> Lines,
    int CursorRow, int CursorCol, bool Connected, bool InputInhibited, string InhibitReason,
    string Message, IReadOnlyList<FieldInfo> Fields)
{
    /// <summary>Everything that can change what an action would do. Used to notice the screen moved while waiting for approval.</summary>
    public string Fingerprint =>
        string.Join("\n", Lines) + $"\n{CursorRow},{CursorCol},{Connected},{InputInhibited},{InhibitReason}";
}

/// <summary>What the app side provides. All members may be called from a background thread.</summary>
public interface ITerminalAccess
{
    IReadOnlyList<SessionInfo> Sessions();
    /// <summary>Null when there is no such session.</summary>
    ScreenSnapshot? Read(int session);
    void MoveCursor(int session, int row, int col);
    void TypeText(int session, string text);
    /// <summary>Key is one of the names from <see cref="RemoteKeys"/>.</summary>
    void PressKey(int session, string key);
}

public sealed record RemoteReply(bool Ok, string Text)
{
    public JsonObject ToJson(JsonNode? id) => new() { ["id"] = id?.DeepClone(), ["ok"] = Ok, ["text"] = Text };
}

/// <summary>The only keys Claude may ask for. Attention, System Request, Clear and Print are deliberately left out.</summary>
public static class RemoteKeys
{
    public static readonly string[] Allowed =
    {
        "Enter", "F1", "F2", "F3", "F4", "F5", "F6", "F7", "F8", "F9", "F10", "F11", "F12",
        "F13", "F14", "F15", "F16", "F17", "F18", "F19", "F20", "F21", "F22", "F23", "F24",
        "PageUp", "PageDown", "Tab", "BackTab", "FieldExit", "Reset", "Help",
    };

    /// <summary>Accepts "enter", "F3", "f3", "page up", "pgdn", "shift+tab", "field exit"... Returns null for anything not allowed.</summary>
    public static string? Parse(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return null;
        var k = new string(name.Where(c => c is not (' ' or '-' or '_' or '+')).ToArray()).ToLowerInvariant();
        switch (k)
        {
            case "enter" or "return": return "Enter";
            case "pageup" or "pgup" or "rolldown": return "PageUp";
            case "pagedown" or "pgdn" or "rollup": return "PageDown";
            case "tab": return "Tab";
            case "backtab" or "shifttab": return "BackTab";
            case "fieldexit": return "FieldExit";
            case "reset": return "Reset";
            case "help": return "Help";
        }
        if (k.Length is >= 2 and <= 3 && k[0] == 'f' && int.TryParse(k.AsSpan(1), out int n) && n is >= 1 and <= 24)
            return "F" + n;
        return null;
    }
}
