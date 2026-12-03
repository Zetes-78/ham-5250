using Hamricks5250.Core.Remote;

namespace Hamricks5250.Tests;

/// <summary>A pretend 5250 session for testing the connector rules without a host.</summary>
public sealed class FakeTerminal : ITerminalAccess
{
    public Dictionary<int, ScreenSnapshot> Screens = new();
    public List<string> Calls = new();
    public Action<string>? OnPress;

    public FakeTerminal(ScreenSnapshot? first = null)
    {
        if (first != null) Screens[first.Session] = first;
    }

    public ScreenSnapshot Snap { get => Screens[1]; set => Screens[1] = value; }

    public IReadOnlyList<SessionInfo> Sessions() =>
        Screens.Values.Select(s => new SessionInfo(s.Session, s.Name, "HGAF000" + s.Session, s.Connected)).OrderBy(s => s.Number).ToList();

    public ScreenSnapshot? Read(int session) => Screens.TryGetValue(session, out var s) ? s : null;

    public void MoveCursor(int session, int row, int col)
    {
        Calls.Add($"move {row},{col}");
        Screens[session] = Screens[session] with { CursorRow = row, CursorCol = col };
    }

    public void TypeText(int session, string text) => Calls.Add("type " + text);

    public void PressKey(int session, string key)
    {
        Calls.Add("key " + key);
        OnPress?.Invoke(key);
    }

    // ---- screen builders -------------------------------------------------

    public static ScreenSnapshot SignOn(int session = 1, bool connected = true, bool inhibited = false)
    {
        var lines = Blank();
        Put(lines, 0, 60, "Sign On");
        Put(lines, 2, 45, "System  . . . . :   FORTRESS");
        Put(lines, 7, 17, "User  . . . . . . . . . . . . . .");
        Put(lines, 8, 17, "Password  . . . . . . . . . . . .");
        Put(lines, 9, 17, "Program/procedure . . . . . . . .");
        Put(lines, 23, 1, "F3=Exit   F12=Cancel");
        return new ScreenSnapshot(session, "Hamrick's IBM i", 24, 80, lines, 7, 53, connected, inhibited,
            inhibited ? "X II" : "", "",
            new[] { new FieldInfo(7, 53, 10, false), new FieldInfo(8, 53, 10, true), new FieldInfo(9, 53, 10, false) });
    }

    public static ScreenSnapshot Stores()
    {
        var lines = Blank();
        Put(lines, 0, 30, "Work with Stores");
        Put(lines, 3, 3, "2=Change   5=Display");
        Put(lines, 5, 1, "Opt  Store  Name                  City             Today Sales");
        Put(lines, 6, 6, "1      GAFFNEY               GAFFNEY            12,345.67");
        Put(lines, 7, 6, "24     SPARTANBURG WEST      SPARTANBURG         9,876.00");
        Put(lines, 8, 6, "7      ROCK HILL             ROCK HILL             512.10");
        Put(lines, 23, 1, "F3=Exit   F5=Refresh   F12=Cancel");
        return new ScreenSnapshot(1, "Hamrick's IBM i", 24, 80, lines, 6, 2, true, false, "", "",
            new[] { new FieldInfo(6, 2, 2, false), new FieldInfo(7, 2, 2, false), new FieldInfo(8, 2, 2, false) });
    }

    public static List<string> Blank() => Enumerable.Repeat(new string(' ', 80), 24).ToList();

    public static void Put(List<string> lines, int row, int col, string text)
    {
        var chars = lines[row].ToCharArray();
        for (int i = 0; i < text.Length && col + i < 80; i++) chars[col + i] = text[i];
        lines[row] = new string(chars);
    }
}

/// <summary>Reads a block of newline-delimited JSON replies.</summary>
public sealed class JsonLines
{
    public string Raw { get; }
    public List<System.Text.Json.Nodes.JsonObject> All { get; }
    public int Count => All.Count;

    public JsonLines(string raw)
    {
        Raw = raw;
        All = raw.Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(l => (System.Text.Json.Nodes.JsonObject)System.Text.Json.Nodes.JsonNode.Parse(l)!).ToList();
    }

    public System.Text.Json.Nodes.JsonObject? ById(string id) =>
        All.FirstOrDefault(o => o["id"] != null && o["id"]!.ToString() == id);
}
