using System.Windows.Threading;
using Hamricks5250.Core;
using Hamricks5250.Core.Remote;

namespace Hamricks5250.App;

/// <summary>
/// Gives the Claude connector its view of the open sessions. Every call runs on the UI thread,
/// exactly where a real keystroke would run, so Claude can never touch a session from the side.
/// </summary>
internal sealed class TerminalAccess : ITerminalAccess
{
    private readonly Dispatcher _ui;
    private readonly Func<IReadOnlyList<SessionTab>> _tabs;

    public TerminalAccess(Dispatcher ui, Func<IReadOnlyList<SessionTab>> tabs)
    {
        _ui = ui;
        _tabs = tabs;
    }

    public IReadOnlyList<SessionInfo> Sessions() => _ui.Invoke(() =>
        (IReadOnlyList<SessionInfo>)_tabs()
            .Select(t => new SessionInfo(t.Number, t.Title, t.DeviceName, t.Session.Connected))
            .OrderBy(s => s.Number).ToList());

    public ScreenSnapshot? Read(int session) => _ui.Invoke(() =>
    {
        var tab = _tabs().FirstOrDefault(t => t.Number == session);
        return tab == null ? null : Build(tab);
    });

    public void MoveCursor(int session, int row, int col) => _ui.Invoke(() => Find(session).Session.SetCursor(row, col));

    public void TypeText(int session, string text) => _ui.Invoke(() =>
    {
        var s = Find(session).Session;
        foreach (var ch in text) s.TypeChar(ch);
    });

    public void PressKey(int session, string key) => _ui.Invoke(() =>
    {
        var s = Find(session).Session;
        switch (key)
        {
            case "Enter": s.SendAid(Aid.Enter); break;
            case "PageUp": s.SendAid(Aid.RollDown); break;      // 5250 "roll down" is the Page Up key
            case "PageDown": s.SendAid(Aid.RollUp); break;
            case "Help": s.SendAid(Aid.Help); break;
            case "Tab": s.NextField(); break;
            case "BackTab": s.PreviousField(); break;
            case "FieldExit": s.FieldExit(false); break;
            case "Reset": s.ResetKey(); break;
            default:
                if (key.Length >= 2 && key[0] == 'F' && int.TryParse(key.AsSpan(1), out int n) && n is >= 1 and <= 24)
                    s.SendAid(Aid.Function(n));
                else throw new InvalidOperationException($"Key '{key}' is not allowed.");
                break;
        }
    });

    private SessionTab Find(int session) =>
        _tabs().FirstOrDefault(t => t.Number == session) ?? throw new InvalidOperationException($"No session {session}.");

    private static ScreenSnapshot Build(SessionTab tab)
    {
        var s = tab.Session;
        var scr = s.Screen;
        var styles = scr.Styles();
        // RowText already blanks hidden cells, so a password never reaches Claude.
        var lines = Enumerable.Range(0, scr.Rows).Select(r => scr.RowText(r, s.Ebcdic)).ToList();

        bool HiddenAt(int pos) => (styles[((pos % styles.Length) + styles.Length) % styles.Length].Flags & CellFlags.NonDisplay) != 0;
        var fields = scr.Fields
            .Where(f => f.Enterable && f.Length > 0)
            .Select(f =>
            {
                bool hidden = (CellStyle.FromAttribute(f.Attribute).Flags & CellFlags.NonDisplay) != 0
                              || Enumerable.Range(f.Start, f.Length).Any(HiddenAt);   // any hidden cell hides the whole field
                return new FieldInfo(f.Start / scr.Cols, f.Start % scr.Cols, f.Length, hidden);
            })
            .ToList();

        return new ScreenSnapshot(tab.Number, tab.Title, scr.Rows, scr.Cols, lines, scr.CursorRow, scr.CursorCol,
            s.Connected, s.InputInhibited, s.InhibitReason, s.Message, fields);
    }
}
