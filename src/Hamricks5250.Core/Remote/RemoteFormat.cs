using System.Text;

namespace Hamricks5250.Core.Remote;

/// <summary>Turns a screen into plain text for Claude. Rows and columns are 1-based, like the numbers on a 5250 display.</summary>
public static class RemoteFormat
{
    public static string Screen(ScreenSnapshot s)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"Session {s.Session} \"{s.Name}\" - {(s.Connected ? "connected" : "NOT connected")}");
        sb.AppendLine(s.InputInhibited
            ? $"Keyboard: LOCKED{(string.IsNullOrWhiteSpace(s.InhibitReason) ? "" : " (" + s.InhibitReason + ")")}. Only the Reset key will work."
            : "Keyboard: ready");
        sb.AppendLine($"Cursor: row {s.CursorRow + 1}, column {s.CursorCol + 1}");
        if (!string.IsNullOrWhiteSpace(s.Message)) sb.AppendLine("Host message: " + s.Message.Trim());
        sb.AppendLine($"Screen ({s.Rows} rows x {s.Cols} columns), row number then text:");
        for (int r = 0; r < s.Lines.Count; r++)
            sb.AppendLine($"{r + 1,2}| {s.Lines[r].TrimEnd()}");
        sb.AppendLine("Input fields (row, column, length):");
        if (s.Fields.Count == 0) sb.AppendLine("- none on this screen");
        int cursorPos = s.CursorRow * s.Cols + s.CursorCol;
        foreach (var f in s.Fields.Take(60))
        {
            int start = f.Row * s.Cols + f.Col;
            bool here = cursorPos >= start && cursorPos < start + f.Length;
            sb.AppendLine($"- row {f.Row + 1}, column {f.Col + 1}, length {f.Length}"
                + (f.Hidden ? " [hidden: password-style, you cannot read or fill this one]" : "")
                + (here ? " [cursor is here]" : ""));
        }
        if (s.Fields.Count > 60) sb.AppendLine($"- ... and {s.Fields.Count - 60} more");
        return sb.ToString().TrimEnd();
    }

    public static string Sessions(IReadOnlyList<SessionInfo> list)
    {
        if (list.Count == 0) return "No sessions are open in Ham 5250.";
        return string.Join("\n", list.Select(s =>
            $"Session {s.Number}: \"{s.Name}\" device {(string.IsNullOrWhiteSpace(s.Device) ? "(none yet)" : s.Device)} - {(s.Connected ? "connected" : "not connected")}"));
    }

    public static string Clip(string text, int max)
    {
        text = text.Trim();
        return text.Length <= max ? text : text[..(max - 1)] + "…";
    }
}
