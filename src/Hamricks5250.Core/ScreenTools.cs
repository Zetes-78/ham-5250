using System.Text;
using System.Text.RegularExpressions;

namespace Hamricks5250.Core;

public enum HotspotKind { FunctionKey, Option, Url }

/// <summary>Clickable text on a 5250 screen: "F3=Exit", "2=Change", or a web address.</summary>
public sealed record Hotspot(HotspotKind Kind, int Start, int End, string Value)
{
    /// <summary>For FunctionKey: the F-key number (1-24).</summary>
    public int Number => Kind == HotspotKind.FunctionKey && int.TryParse(Value, out var n) ? n : 0;
}

/// <summary>Screen helpers that don't need Windows: hotspots and copying a list as a table.</summary>
public static class ScreenTools
{
    // "F3=Exit", "F12=Cancel", "PF3 - End", "CMD3=..."
    private static readonly Regex FKey = new(@"\b(?:F|PF|CMD)(\d{1,2})\s?[=-]", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    // "2=Change", "4=Delete", "12=Work with" (option legends above a list). Not part of a longer token like "A2=" or "F2=".
    private static readonly Regex Option = new(@"(?<![\w=/-])(\d{1,2})=(?=[A-Za-z*])", RegexOptions.Compiled);
    private static readonly Regex Url = new(@"\bhttps?://[^\s'""<>]+", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    /// <summary>All hotspots on one row of text. Each runs to the next double space (or end of line).</summary>
    public static List<Hotspot> FindHotspots(string row)
    {
        var list = new List<Hotspot>();
        foreach (Match m in Url.Matches(row))
            list.Add(new Hotspot(HotspotKind.Url, m.Index, m.Index + m.Length - 1, m.Value.TrimEnd('.', ',', ')', ';')));
        foreach (Match m in FKey.Matches(row))
        {
            if (Overlaps(list, m.Index)) continue;
            if (!int.TryParse(m.Groups[1].Value, out int n) || n is < 1 or > 24) continue;
            list.Add(new Hotspot(HotspotKind.FunctionKey, m.Index, LegendEnd(row, m.Index + m.Length), n.ToString()));
        }
        foreach (Match m in Option.Matches(row))
        {
            if (Overlaps(list, m.Index)) continue;
            list.Add(new Hotspot(HotspotKind.Option, m.Index, LegendEnd(row, m.Index + m.Length), m.Groups[1].Value));
        }
        list.Sort((a, b) => a.Start.CompareTo(b.Start));
        return list;
    }

    /// <summary>The hotspot under a column, if any.</summary>
    public static Hotspot? HotspotAt(string row, int col) =>
        FindHotspots(row).FirstOrDefault(h => col >= h.Start && col <= h.End);

    private static bool Overlaps(List<Hotspot> list, int pos) => list.Any(h => pos >= h.Start && pos <= h.End);

    private static int LegendEnd(string row, int from)
    {
        int end = row.IndexOf("  ", from, StringComparison.Ordinal);
        if (end < 0) end = row.Length;
        return Math.Max(from, end) - 1;
    }

    // =====================================================================================
    // Copy as table: turn a list on screen into tab-separated text that pastes into Excel.
    // =====================================================================================

    /// <summary>
    /// Finds the list on the screen (the longest run of lines that have two or more columns), splits it into
    /// columns at gaps of 2+ spaces shared by every line, and returns tab-separated rows.
    /// Pass explicit lines (e.g. a selection) to use them as-is instead of searching the whole screen.
    /// </summary>
    public static string ToTable(IReadOnlyList<string> lines, bool searchForList = true)
    {
        var block = searchForList ? FindListBlock(lines) : lines.Where(l => l.Trim().Length > 0).ToList();
        if (block.Count == 0) return "";
        int width = block.Max(l => l.Length);
        var padded = block.Select(l => l.PadRight(width)).ToList();

        // A column position is a gap if it is blank on every line.
        var blank = new bool[width];
        for (int c = 0; c < width; c++) blank[c] = padded.All(l => l[c] == ' ');

        // Columns: runs of non-blank positions. A single blank between runs is inside a value ("NEW YORK"), so merge.
        var cuts = new List<(int from, int to)>();
        int i = 0;
        while (i < width)
        {
            if (blank[i]) { i++; continue; }
            int s = i; while (i < width && !blank[i]) i++;
            if (cuts.Count > 0 && s - cuts[^1].to == 2) cuts[^1] = (cuts[^1].from, i - 1);
            else cuts.Add((s, i - 1));
        }

        var sb = new StringBuilder();
        foreach (var line in padded)
        {
            sb.Append(string.Join('\t', cuts.Select(cut => line.Substring(cut.from, cut.to - cut.from + 1).Trim())));
            sb.Append("\r\n");
        }
        return sb.ToString();
    }

    /// <summary>The longest run of consecutive lines that each have 2+ columns (gaps of 2+ spaces), plus its heading line.</summary>
    public static List<string> FindListBlock(IReadOnlyList<string> lines)
    {
        bool IsListLine(string l)
        {
            var t = l.Trim();
            if (t.Length == 0) return false;
            if (FKey.IsMatch(l) && !Option.IsMatch(l)) return false;          // "F3=Exit  F12=Cancel" footer
            return Regex.Split(t, @"\s{2,}").Length >= 2;
        }
        int bestStart = -1, bestLen = 0;
        for (int i = 0; i < lines.Count; i++)
        {
            if (!IsListLine(lines[i])) continue;
            int j = i;
            while (j < lines.Count && IsListLine(lines[j])) j++;
            if (j - i > bestLen) { bestStart = i; bestLen = j - i; }
            i = j;
        }
        if (bestLen < 2) return lines.Where(l => l.Trim().Length > 0).ToList();   // no obvious list: whole screen
        return lines.Skip(bestStart).Take(bestLen).ToList();
    }
}
