// Dependency-free test runner for the 5250 engine: `dotnet run --project tests/Hamricks5250.Tests`
// Exit code 0 = all passed. Runs in CI on every push.
using System.Net;
using System.Net.Sockets;
using Hamricks5250.Core;
using Hamricks5250.Core.Remote;
using Hamricks5250.Tests;

int passed = 0, failed = 0;
void Check(bool ok, string what)
{
    if (ok) { passed++; Console.WriteLine($"  ok   {what}"); }
    else { failed++; Console.WriteLine($"  FAIL {what}"); }
}
void Test(string name, Action body)
{
    Console.WriteLine(name);
    try { body(); }
    catch (Exception ex) { failed++; Console.WriteLine($"  FAIL threw {ex.GetType().Name}: {ex.Message}"); }
}

var e37 = new Ebcdic(37);
byte[] E(string s) => e37.Encode(s);

// A GDS record from the host: header (opcode Put/Get) + data
byte[] Rec(params byte[][] parts)
{
    var data = parts.SelectMany(p => p).ToArray();
    int len = 10 + data.Length;
    var r = new byte[len];
    r[0] = (byte)(len >> 8); r[1] = (byte)len; r[2] = 0x12; r[3] = 0xA0; r[6] = 0x04; r[9] = 0x03;
    data.CopyTo(r, 10);
    return r;
}
byte[] B(params int[] v) => v.Select(x => (byte)x).ToArray();

// IBM i style sign-on screen: user field (monocase), password (non-display), a signed numeric field, Read MDT.
byte[] SignOn() => Rec(
    B(0x04, 0x40),                                   // Clear unit
    B(0x04, 0x11, 0x00, 0x18),                       // WTD, CC2 = unlock
    B(0x01, 0x07, 0x00, 0x00, 0x00, 0x18, 0x00, 0x00, 0x00), // SOH, error row 24
    B(0x11, 1, 35, 0x22), E("Sign On"), B(0x20),
    B(0x11, 6, 17, 0x20), E("User . . . ."),
    B(0x11, 6, 52), B(0x1D, 0x40, 0x20, 0x24, 0x00, 0x0A), // SF: FFW alpha + monocase, attr green UL, len 10
    B(0x11, 6, 63, 0x20),
    B(0x11, 7, 17), E("Password"),
    B(0x11, 7, 52), B(0x1D, 0x40, 0x00, 0x27, 0x00, 0x0A), // SF: non-display
    B(0x11, 7, 63, 0x20),
    B(0x11, 8, 17), E("Amount"),
    B(0x11, 8, 52), B(0x1D, 0x47, 0x00, 0x24, 0x00, 0x06), // SF: signed numeric, len 6
    B(0x11, 8, 59, 0x20),
    B(0x11, 24, 60, 0x2A), E("F3=Exit"), B(0x20),
    B(0x13, 6, 53),                                  // IC: cursor to user field
    B(0x04, 0x52, 0x00, 0x00));                       // Read MDT fields

Session5250 NewSession(out List<byte[]> sent)
{
    var s = new Session5250(37);
    var list = new List<byte[]>();
    s.Send = r => list.Add(r);
    s.OnConnected();
    sent = list;
    return s;
}

Test("EBCDIC code page 37", () =>
{
    Check(e37.Encode('A') == 0xC1 && e37.Encode('a') == 0x81 && e37.Encode('0') == 0xF0 && e37.Encode(' ') == 0x40, "A/a/0/space encode");
    Check(e37.Display(0xC1) == 'A' && e37.Display(0x5B) == '$' && e37.Display(0x7C) == '@', "decode A $ @");
    Check(e37.Display(0x22) == ' ' && e37.Display(0x1C) == '*', "attributes blank, DUP shows *");
});

Test("Sign-on screen renders and builds the format table", () =>
{
    var s = NewSession(out _);
    s.ProcessRecord(SignOn());
    var text = s.Screen.Text(s.Ebcdic);
    Check(s.Screen.RowText(0, s.Ebcdic).Contains("Sign On"), "title on row 1");
    Check(s.Screen.RowText(5, s.Ebcdic).Contains("User . . . ."), "label on row 6");
    Check(s.Screen.Fields.Count == 3, $"3 input fields (got {s.Screen.Fields.Count})");
    Check(s.Screen.CursorRow == 5 && s.Screen.CursorCol == 52, "IC put cursor in user field");
    Check(!s.InputInhibited, "keyboard unlocked by Read");
    Check(s.Screen.ErrorRow == 24, "error row from SOH");
    var styles = s.Screen.Styles();
    Check(styles[s.Screen.Pos(0, 36)].Color == CellColor.White, "title drawn white (0x22)");
    Check(styles[s.Screen.Pos(5, 53)].Flags.HasFlag(CellFlags.Underline), "input field underlined");
    Check(styles[s.Screen.Pos(6, 53)].Flags.HasFlag(CellFlags.NonDisplay), "password non-display");
    Check(styles[s.Screen.Pos(23, 61)].Color == CellColor.Red, "F3=Exit in red (0x2A)");
});

Test("Typing, monocase, Field Exit and Enter send the right record", () =>
{
    var s = NewSession(out var sent);
    s.ProcessRecord(SignOn());
    foreach (var c in "jscates") s.TypeChar(c);
    Check(s.Ebcdic.Decode(s.Screen.FieldBytes(s.Screen.Fields[0])).TrimEnd() == "JSCATES", "monocase uppercased");
    s.FieldExit();
    Check(s.Screen.Cursor == s.Screen.Fields[1].Start, "Field Exit -> password field");
    foreach (var c in "Pw1") s.TypeChar(c);
    s.SendAid(Aid.Enter);
    Check(sent.Count == 1, "one record sent");
    var r = sent[0];
    Check(r[2] == 0x12 && r[3] == 0xA0 && r[9] == 0x03, "GDS header, opcode Put/Get");
    Check(r[10] == 7 && r[11] == 56 && r[12] == Aid.Enter, "cursor 7/56 + Enter AID");
    var expect = B(0x11, 6, 53).Concat(E("JSCATES")).Concat(B(0x11, 7, 53)).Concat(E("Pw1")).ToArray();
    Check(r.Skip(13).SequenceEqual(expect), "MDT fields: SBA+USER, SBA+password, trailing nulls stripped");
    Check(s.InputInhibited && s.InhibitReason == "SYSTEM", "keyboard locked waiting on host");
});

Test("Type-ahead while the host is busy", () =>
{
    var s = NewSession(out var sent);
    s.ProcessRecord(SignOn());
    s.SendAid(Aid.Enter);
    s.TypeChar('x');                                   // keyboard locked: buffered
    s.ProcessRecord(SignOn());                         // host answers, unlocks
    Check(s.Ebcdic.Decode(s.Screen.FieldBytes(s.Screen.Fields[0])).TrimEnd() == "X", "buffered key applied after unlock");
});

Test("Signed numeric field with Field-", () =>
{
    var s = NewSession(out var sent);
    s.ProcessRecord(SignOn());
    s.Screen.Cursor = s.Screen.Fields[2].Start;
    foreach (var c in "125") s.TypeChar(c);
    s.TypeChar('a');
    Check(s.Message.Contains("Numeric"), "letters rejected in numeric field");
    s.FieldExit(minus: true);
    var f = s.Screen.Fields[2];
    Check(s.Ebcdic.Decode(s.Screen.FieldBytes(f).AsSpan(0, f.Length - 1)).Replace(" ", "") == "125", "digits kept");
    Check(s.Screen.Buffer[f.End] == 0x60, "sign position holds '-'");
    s.SendAid(Aid.Enter);
    var data = sent[0].Skip(13).ToArray();
    // SBA 8,53 + 5 digit positions, trailing nulls stripped, last digit zone D (negative)
    Check(data[0] == 0x11 && data[1] == 8 && data[2] == 53, "SBA for amount field");
    Check(data.Skip(3).SequenceEqual(B(0xF1, 0xF2, 0xD5)), "125- sent as F1 F2 D5");
});

Test("Right-adjust zero fill on Field Exit", () =>
{
    var s = NewSession(out _);
    s.ProcessRecord(Rec(B(0x04, 0x40), B(0x04, 0x11, 0x00, 0x08),
        B(0x11, 2, 10), B(0x1D, 0x43, 0x05, 0x24, 0x00, 0x05), B(0x11, 2, 16, 0x20),
        B(0x04, 0x52, 0x00, 0x00)));
    s.TypeChar('4'); s.TypeChar('2');
    s.FieldExit();
    Check(s.Ebcdic.Decode(s.Screen.FieldBytes(s.Screen.Fields[0])) == "00042", "42 -> 00042");
});

Test("Protected area and Write Error Code / Reset", () =>
{
    var s = NewSession(out _);
    s.ProcessRecord(SignOn());
    s.SetCursor(0, 0);
    s.TypeChar('z');
    Check(s.Message.Contains("protected"), "typing outside a field refused");
    var before = s.Screen.RowText(23, s.Ebcdic);
    s.ProcessRecord(Rec(B(0x04, 0x21, 0x22), E("CPF1107 Password not correct")));
    Check(s.ErrorState && s.InputInhibited, "error state locks keyboard");
    Check(s.Screen.RowText(23, s.Ebcdic).Contains("Password not correct"), "error text on error row");
    s.ResetKey();
    Check(!s.ErrorState && !s.InputInhibited, "Reset unlocks");
    Check(s.Screen.RowText(23, s.Ebcdic) == before, "Reset restores the error row");
});

Test("Help / Print send no field data; PF keys do", () =>
{
    var s = NewSession(out var sent);
    s.ProcessRecord(SignOn());
    s.TypeChar('q');
    s.SendAid(Aid.Help);
    Check(sent[^1].Length == 13 && sent[^1][12] == Aid.Help, "Help = cursor + AID only");
    s.ProcessRecord(SignOn());
    s.TypeChar('q');
    s.SendAid(Aid.Function(3));
    Check(sent[^1][12] == 0x33 && sent[^1].Length > 13, "F3 = 0x33 with data");
    Check(Aid.Function(13) == 0xB1 && Aid.Function(24) == 0xBC, "F13-F24 codes");
});

Test("Query reply", () =>
{
    var s = NewSession(out var sent);
    s.ProcessRecord(Rec(B(0x04, 0xF3, 0x00, 0x05, 0xD9, 0x70, 0x00)));
    Check(sent.Count == 1, "reply sent");
    var r = sent[0];
    Check(r.Length == 71 && r[12] == 0x88 && r[13] == 0 && r[14] == 0x3A && r[15] == 0xD9 && r[16] == 0x70, "inbound WSF query reply, 58-byte body");
    Check(s.Ebcdic.Decode(r.AsSpan(40, 7)) == "3179002", "device 3179 model 002");
});

Test("Save screen / restore screen round trip", () =>
{
    var s = NewSession(out var sent);
    s.ProcessRecord(SignOn());
    s.TypeChar('a');
    var bufferBefore = (byte[])s.Screen.Buffer.Clone();
    var fieldsBefore = s.Screen.Fields.Select(f => (f.Start, f.Length, f.Ffw1, f.Attribute)).ToList();
    s.ProcessRecord(Rec(B(0x04, 0x02)));
    var saved = sent[^1].Skip(10).ToArray();
    s.ProcessRecord(Rec(B(0x04, 0x40)));            // host clears the screen (e.g. Sys Req menu)
    s.ProcessRecord(Rec(saved));                     // host restores what we saved
    Check(s.Screen.Buffer.SequenceEqual(bufferBefore), "buffer identical after restore");
    Check(s.Screen.Fields.Select(f => (f.Start, f.Length, f.Ffw1, f.Attribute)).SequenceEqual(fieldsBefore), "format table identical (incl. MDT)");
});

Test("Clear unit alternate (27x132) and roll", () =>
{
    var wide = new Session5250(37, wideCapable: true);
    wide.OnConnected();
    wide.ProcessRecord(Rec(B(0x04, 0x20, 0x00), B(0x04, 0x11, 0x00, 0x08, 0x11, 27, 120), E("WIDE")));
    Check(wide.Screen.Rows == 27 && wide.Screen.Cols == 132, "27x132");
    Check(wide.Screen.RowText(26, wide.Ebcdic).Contains("WIDE"), "text on row 27");
    var s = NewSession(out _);
    s.ProcessRecord(Rec(B(0x04, 0x40), B(0x04, 0x11, 0, 0, 0x11, 3, 1), E("LINE3"), B(0x11, 4, 1), E("LINE4")));
    s.ProcessRecord(Rec(B(0x04, 0x23, 0x01, 3, 10)));   // roll up 1 line between rows 3-10
    Check(s.Screen.RowText(2, s.Ebcdic).StartsWith("LINE4"), "roll up moved row 4 to row 3");
});

Test("Repeat to address and erase to address", () =>
{
    var s = NewSession(out _);
    s.ProcessRecord(Rec(B(0x04, 0x40), B(0x04, 0x11, 0, 0, 0x11, 2, 1, 0x02, 2, 80, 0x60)));
    Check(s.Screen.RowText(1, s.Ebcdic) == new string('-', 80), "RA drew a full line of dashes");
    s.ProcessRecord(Rec(B(0x04, 0x11, 0, 0, 0x11, 2, 11, 0x03, 2, 20, 0x01)));
    Check(s.Screen.RowText(1, s.Ebcdic).Substring(10, 10).Trim() == "", "EA cleared columns 11-20");
});

Test("Telnet negotiation (RFC 4777)", () =>
{
    var conn = new TnConnection();
    var outBytes = new List<byte>();
    conn.RawWriter = b => outBytes.AddRange(b);
    typeof(TnConnection).GetField("_options", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
        .SetValue(conn, new ConnectionOptions { DeviceName = "HGAFOFF014", CodePage = 37 });
    conn.Feed(B(255, 253, 39));                       // DO NEW-ENVIRON
    Check(outBytes.SequenceEqual(B(255, 251, 39)), "WILL NEW-ENVIRON");
    outBytes.Clear();
    conn.Feed(B(255, 250, 39, 1, 255, 240));          // SB NEW-ENVIRON SEND SE
    var env = System.Text.Encoding.ASCII.GetString(outBytes.ToArray());
    Check(outBytes.Take(4).SequenceEqual(B(255, 250, 39, 0)) && env.Contains("DEVNAME") && env.Contains("HGAFOFF014") && env.Contains("697"), "IS USERVAR DEVNAME/CODEPAGE/CHARSET");
    outBytes.Clear();
    conn.Feed(B(255, 253, 24, 255, 250, 24, 1, 255, 240));   // DO TTYPE, SB TTYPE SEND
    Check(System.Text.Encoding.ASCII.GetString(outBytes.ToArray()).Contains("IBM-3179-2"), "terminal type IBM-3179-2");
    outBytes.Clear();
    conn.Feed(B(255, 253, 25, 255, 251, 25, 255, 253, 0, 255, 251, 0));
    Check(outBytes.SequenceEqual(B(255, 251, 25, 255, 253, 25, 255, 251, 0, 255, 253, 0)), "EOR + BINARY both ways");
    outBytes.Clear();
    conn.Feed(B(255, 253, 1));                         // DO ECHO -> WONT
    Check(outBytes.SequenceEqual(B(255, 252, 1)), "refuses unsupported options");
    byte[]? got = null;
    conn.RecordReceived += r => got = r;
    conn.Feed(B(1, 255, 255, 2, 255, 239));
    Check(got != null && got.SequenceEqual(B(1, 255, 2)), "IAC IAC unescaped, record ends at IAC EOR");
    outBytes.Clear();
    conn.SendRecord(B(9, 255, 9));
    Check(outBytes.SequenceEqual(B(9, 255, 255, 9, 255, 239)), "outbound 0xFF doubled + IAC EOR");
});

Test("End to end over a real socket with a simulated IBM i", () =>
{
    var listener = new TcpListener(IPAddress.Loopback, 0);
    listener.Start();
    int port = ((IPEndPoint)listener.LocalEndpoint).Port;
    var hostGot = new TaskCompletionSource<byte[]>();
    var hostTask = Task.Run(async () =>
    {
        using var client = await listener.AcceptTcpClientAsync();
        var ns = client.GetStream();
        async Task Send(byte[] b) => await ns.WriteAsync(b);
        var buf = new byte[4096];
        async Task<byte[]> Read() { int n = await ns.ReadAsync(buf); return buf[..n]; }
        await Send(B(255, 253, 39)); await Read();
        await Send(B(255, 250, 39, 1, 255, 240)); var env = await Read();
        await Send(B(255, 253, 24)); await Read();
        await Send(B(255, 250, 24, 1, 255, 240)); var tt = await Read();
        await Send(B(255, 253, 25, 255, 251, 25, 255, 253, 0, 255, 251, 0)); await Read();
        var screen = SignOn();
        await Send(screen.Concat(B(255, 239)).ToArray());
        // collect the client's AID record
        var all = new List<byte>();
        while (!(all.Count >= 2 && all[^2] == 255 && all[^1] == 239)) all.AddRange(await Read());
        hostGot.SetResult(all.ToArray());
    });

    var s = new Session5250(37);
    var conn = new TnConnection();
    var screenShown = new ManualResetEventSlim();
    conn.RecordReceived += r => { lock (s) { s.ProcessRecord(r); } if (!s.InputInhibited) screenShown.Set(); };
    s.Send = conn.SendRecord;
    conn.ConnectAsync(new ConnectionOptions { Host = "127.0.0.1", Port = port, UseTls = false, DeviceName = "HTEST" }).Wait(5000);
    s.OnConnected();
    Check(screenShown.Wait(5000), "sign-on screen received through telnet");
    lock (s) { foreach (var c in "qsecofr") s.TypeChar(c); s.SendAid(Aid.Enter); }
    Check(hostGot.Task.Wait(5000), "host received the Enter record");
    // Late telnet replies can arrive in the same read on some platforms: locate the GDS header (12 A0).
    var raw = hostGot.Task.Result;
    int at = Enumerable.Range(2, Math.Max(0, raw.Length - 3)).FirstOrDefault(k => raw[k] == 0x12 && raw[k + 1] == 0xA0, -1);
    var rec = at >= 2 ? raw[(at - 2)..] : raw;
    Check(rec[2] == 0x12 && rec[3] == 0xA0 && rec[12] == Aid.Enter && e37.Decode(rec.AsSpan(16, 7)) == "QSECOFR", "record = header + cursor + Enter + SBA + QSECOFR");
    conn.Dispose();
    listener.Stop();
});

Test("Device names", () =>
{
    var p = new SessionProfile { DevicePrefix = "H" };
    var n1 = p.ResolveDeviceName(1);
    Check(n1.Length <= 10 && n1.StartsWith("H") && n1.All(char.IsLetterOrDigit), $"auto name '{n1}' valid");
    p.DeviceName = "GAFWHSE0012";
    Check(p.ResolveDeviceName(1) == "GAFWHSE001" && p.ResolveDeviceName(2) == "GAFWHSE002", "10-char limit and per-tab suffix");
});

Test("Hotspots: F-keys, options, web links", () =>
{
    var foot = " F3=Exit   F5=Refresh   F12=Cancel";
    var hs = ScreenTools.FindHotspots(foot);
    Check(hs.Count == 3 && hs.All(h => h.Kind == HotspotKind.FunctionKey), "3 F-keys found");
    Check(ScreenTools.HotspotAt(foot, 3)?.Number == 3 && ScreenTools.HotspotAt(foot, 7)?.Number == 3, "click on 'Exit' sends F3");
    Check(ScreenTools.HotspotAt(foot, 18)?.Number == 5, "click on 'Refresh' sends F5");
    Check(ScreenTools.HotspotAt(foot, 10) == null, "gap between legends is not clickable");
    var opts = " Type options, press Enter.  2=Change   4=Delete   5=Display   12=Work with";
    var o = ScreenTools.FindHotspots(opts).Where(h => h.Kind == HotspotKind.Option).Select(h => h.Value).ToList();
    Check(o.SequenceEqual(new[] { "2", "4", "5", "12" }), $"options 2,4,5,12 (got {string.Join(",", o)})");
    Check(ScreenTools.FindHotspots(" F2=Change").All(h => h.Kind == HotspotKind.FunctionKey), "F2= is a key, not option 2");
    Check(ScreenTools.FindHotspots(" A2=Bob").Count == 0, "A2= not an option");
    var url = " Dashboard: https://sales.hamricks.local.  F3=Exit";
    var u = ScreenTools.FindHotspots(url).First(h => h.Kind == HotspotKind.Url);
    Check(u.Value == "https://sales.hamricks.local", $"URL found, trailing dot dropped (got {u.Value})");
    Check(ScreenTools.FindHotspots(url).Any(h => h.Kind == HotspotKind.FunctionKey && h.Number == 3), "F3 still found next to URL");
    Check(ScreenTools.FindHotspots(" PF24 - More keys").Single().Number == 24, "PF24 - style");
});

Test("Copy screen list as table", () =>
{
    var screen = new[]
    {
        "                        Work with Stores                    ",
        "",
        " Type options, press Enter.",
        "   2=Change   5=Display",
        "",
        " Opt  Store  Name                  City          Sales   ",
        "      1      GAFFNEY               GAFFNEY       12,345.67",
        "      24     SPARTANBURG WEST      SPARTANBURG    9,876.00",
        "      7      ROCK HILL             ROCK HILL        512.10",
        "",
        " F3=Exit   F12=Cancel",
    };
    var tsv = ScreenTools.ToTable(screen);
    var rows = tsv.Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
    Check(rows.Length == 4, $"header + 3 rows (got {rows.Length})");
    var head = rows[0].Split('\t');
    Check(head.SequenceEqual(new[] { "Opt", "Store", "Name", "City", "Sales" }), $"header columns (got {string.Join("|", head)})");
    var r2 = rows[2].Split('\t');
    Check(r2[2] == "SPARTANBURG WEST" && r2[4] == "9,876.00", $"spaces inside a value kept (got {string.Join("|", r2)})");
    Check(!tsv.Contains("F3=Exit") && !tsv.Contains("Change"), "footer and option legend left out");
    var sel = ScreenTools.ToTable(new[] { "A  B", "1  2" }, searchForList: false);
    Check(sel == "A\tB\r\n1\t2\r\n", "explicit selection used as-is");
});

Test("Settings: screen theme and links", () =>
{
    var d = new AppSettings();
    Check(d.ScreenTheme == ScreenTheme.HamricksDark, "default theme is Hamrick's Dark");
    Check(d.Links.Count == 1 && d.Links[0].Url == "https://sales.hamricks.local", "HamSales link by default");
    d.ScreenTheme = ScreenTheme.Classic;
    var path = Path.Combine(Path.GetTempPath(), "h5250-test.json");
    File.WriteAllText(path, d.ToJson());
    var back = AppSettings.TryRead(path)!;
    Check(back.ScreenTheme == ScreenTheme.Classic && d.ToJson().Contains("\"Classic\""), "theme saved by name");
    File.WriteAllText(path, "{ \"ScreenTheme\": \"HamricksLight\", \"Links\": [] }");
    var old = AppSettings.TryRead(path)!;
    Check(old.ScreenTheme == ScreenTheme.HamricksLight && old.Links.Count == 0, "file values win over defaults");
    File.WriteAllText(path, "{ \"Hotspots\": false }");
    Check(AppSettings.TryRead(path)!.Links.Count == 1, "v1.0 settings file still gets the HamSales link");
    File.Delete(path);
});


// ============================ Claude connector ============================
(RemoteService svc, FakeTerminal term, List<string> prompts, List<string> audit) NewSvc(
    FakeTerminal? t = null, Func<string, CancellationToken, Task<bool>>? approve = null, Func<bool>? enabled = null)
{
    t ??= new FakeTerminal(FakeTerminal.SignOn());
    var prompts = new List<string>();
    var audit = new List<string>();
    var s = new RemoteService(t, approve ?? ((d, _) => { prompts.Add(d); return Task.FromResult(true); }),
        enabled ?? (() => true), audit.Add) { SettleMs = 60, MaxWaitMs = 800 };
    return (s, t, prompts, audit);
}
RemoteReply Call(RemoteService s, string tool, string argsJson = "{}") =>
    s.HandleAsync(tool, System.Text.Json.Nodes.JsonNode.Parse(argsJson) as System.Text.Json.Nodes.JsonObject, CancellationToken.None).GetAwaiter().GetResult();

Test("Connector: key names", () =>
{
    Check(RemoteKeys.Parse("enter") == "Enter" && RemoteKeys.Parse("ENTER") == "Enter", "enter, any case");
    Check(RemoteKeys.Parse("f3") == "F3" && RemoteKeys.Parse("F24") == "F24" && RemoteKeys.Parse("F 12") == "F12", "F-keys");
    Check(RemoteKeys.Parse("page up") == "PageUp" && RemoteKeys.Parse("PgDn") == "PageDown", "page keys");
    Check(RemoteKeys.Parse("shift+tab") == "BackTab" && RemoteKeys.Parse("Field Exit") == "FieldExit", "tab and field exit");
    foreach (var bad in new[] { "Attention", "SysReq", "System Request", "Clear", "Print", "F25", "F0", "", "ctrl+c", "Delete" })
        Check(RemoteKeys.Parse(bad) == null, $"'{bad}' is not allowed");
});

Test("Connector: off by default means no access", () =>
{
    bool on = false;
    var (svc, term, prompts, _) = NewSvc(enabled: () => on);
    var r = Call(svc, "read_screen");
    Check(!r.Ok && r.Text.Contains("turned off"), "refuses while off");
    Check(!Call(svc, "press_key", "{\"key\":\"Enter\"}").Ok && term.Calls.Count == 0 && prompts.Count == 0, "no keys, no prompts while off");
    on = true;
    Check(Call(svc, "read_screen").Ok, "works once turned on");
});

Test("Connector: read_screen shows text, cursor and hidden fields", () =>
{
    var (svc, _, _, _) = NewSvc();
    var r = Call(svc, "read_screen");
    Check(r.Ok && r.Text.Contains("Sign On") && r.Text.Contains("FORTRESS"), "screen text");
    Check(r.Text.Contains("Cursor: row 8, column 54"), "cursor is 1-based");
    Check(r.Text.Contains("row 9, column 54, length 10 [hidden"), "password field marked hidden");
    Check(r.Text.Contains("row 8, column 54, length 10 [cursor is here]"), "cursor field marked");
    Check(r.Text.Contains("Keyboard: ready") && r.Text.Contains(" 1|"), "keyboard state and row numbers");
});

Test("Connector: read_table", () =>
{
    var (svc, _, _, _) = NewSvc(new FakeTerminal(FakeTerminal.Stores()));
    var r = Call(svc, "read_table");
    Check(r.Ok && r.Text.Contains("SPARTANBURG WEST\tSPARTANBURG\t9,876.00"), "rows are tab separated");
    Check(!r.Text.Contains("F3=Exit"), "footer left out");
});

Test("Connector: type_text needs approval, then types", () =>
{
    var (svc, term, prompts, audit) = NewSvc();
    var r = Call(svc, "type_text", "{\"text\":\"JSCATES\"}");
    Check(r.Ok && r.Text.StartsWith("Typed 7 characters."), "typed");
    Check(term.Calls.SequenceEqual(new[] { "type JSCATES" }), "only the typing happened");
    Check(prompts.Count == 1 && prompts[0].Contains("JSCATES") && prompts[0].Contains("row 8, column 54") && prompts[0].Contains("Sign On"), "approval shows exactly what and where");
    Check(r.Text.Contains("Sign On"), "returns the new screen");
    Check(audit.Any(a => a.StartsWith("type_text") && a.Contains("done")) && audit.All(a => !a.Contains("JSCATES")), "audit logs the action, not the text");
});

Test("Connector: type_text then a key, one approval", () =>
{
    var (svc, term, prompts, _) = NewSvc();
    var r = Call(svc, "type_text", "{\"text\":\"2\",\"row\":8,\"column\":54,\"press\":\"enter\"}");
    Check(r.Ok && r.Text.Contains("pressed Enter"), "typed and pressed");
    Check(term.Calls.SequenceEqual(new[] { "move 7,53", "type 2", "key Enter" }), "moved, typed, pressed in order");
    Check(prompts.Count == 1 && prompts[0].Contains("Then press: Enter"), "one prompt mentions both");
});

Test("Connector: denied means nothing happens", () =>
{
    var (svc, term, _, audit) = NewSvc(approve: (_, _) => Task.FromResult(false));
    var r = Call(svc, "type_text", "{\"text\":\"X\"}");
    Check(!r.Ok && r.Text.Contains("Deny") && term.Calls.Count == 0, "refused, no typing");
    Check(!Call(svc, "press_key", "{\"key\":\"Enter\"}").Ok && term.Calls.Count == 0, "refused, no key");
    Check(audit.Count(a => a.Contains("denied")) == 2, "both denials logged");
});

Test("Connector: hidden fields can never be typed into", () =>
{
    var (svc, term, prompts, _) = NewSvc();
    var r1 = Call(svc, "type_text", "{\"text\":\"hunter2\",\"row\":9,\"column\":54}");
    Check(!r1.Ok && r1.Text.Contains("hides what is typed"), "refused at the password field");
    var t2 = new FakeTerminal(FakeTerminal.SignOn() with { CursorRow = 8, CursorCol = 55 });
    var (svc2, _, prompts2, _) = NewSvc(t2);
    var r2 = Call(svc2, "type_text", "{\"text\":\"hunter2\"}");
    Check(!r2.Ok && r2.Text.Contains("hides what is typed"), "refused when the cursor sits in it");
    Check(term.Calls.Count == 0 && t2.Calls.Count == 0 && prompts.Count == 0 && prompts2.Count == 0, "no prompt, nothing typed");
    Check(!Call(svc, "read_screen").Text.Contains("hunter2"), "never shown");
});

Test("Connector: type_text input checks", () =>
{
    var (svc, term, prompts, _) = NewSvc();
    Check(Call(svc, "type_text", "{\"text\":\"X\",\"row\":1,\"column\":1}").Text.Contains("not inside an input field"), "outside any field");
    Check(Call(svc, "type_text", "{\"text\":\"ABCDEFGHIJKL\"}").Text.Contains("only 10 fit"), "too long for the field");
    Check(Call(svc, "type_text", "{\"text\":\"A\\nB\"}").Text.Contains("line breaks"), "line break");
    Check(!Call(svc, "type_text", "{\"text\":\"" + new string('A', 201) + "\"}").Ok, "over 200 characters");
    Check(!Call(svc, "type_text", "{\"text\":\"\"}").Ok && !Call(svc, "type_text", "{}").Ok, "text required");
    Check(Call(svc, "type_text", "{\"text\":\"A\",\"row\":5}").Text.Contains("both"), "row without column");
    Check(Call(svc, "type_text", "{\"text\":\"A\",\"row\":99,\"column\":1}").Text.Contains("Row must be"), "row out of range");
    Check(Call(svc, "type_text", "{\"text\":\"A\",\"press\":\"Attention\"}").Text.Contains("not a key"), "bad key in press");
    Check(term.Calls.Count == 0 && prompts.Count == 0, "nothing was typed or asked");
    Check(Call(svc, "type_text", "{\"text\":\"A\",\"row\":\"8\",\"column\":\"54\"}").Ok, "numbers sent as strings still work");
});

Test("Connector: press_key rules", () =>
{
    var (svc, term, prompts, _) = NewSvc();
    var bad = Call(svc, "press_key", "{\"key\":\"Attention\"}");
    Check(!bad.Ok && bad.Text.Contains("Allowed:") && prompts.Count == 0, "Attention is not available");
    Check(!Call(svc, "press_key", "{\"key\":\"Clear\"}").Ok && !Call(svc, "press_key", "{}").Ok, "Clear and missing key refused");
    var ok = Call(svc, "press_key", "{\"key\":\"f3\"}");
    Check(ok.Ok && term.Calls.SequenceEqual(new[] { "key F3" }), "F3 pressed after approval");
    Check(prompts[0].Contains("Press: F3") && prompts[0].Contains("\"F3=Exit\""), "approval shows what the screen calls F3");
    Call(svc, "press_key", "{\"key\":\"Enter\"}");
    Check(prompts[1].Contains("sends everything typed"), "Enter prompt warns it sends the screen");
});

Test("Connector: locked keyboard, disconnected, several sessions", () =>
{
    var (svc, term, _, _) = NewSvc(new FakeTerminal(FakeTerminal.SignOn(inhibited: true)));
    Check(Call(svc, "press_key", "{\"key\":\"Enter\"}").Text.Contains("keyboard is locked"), "locked: Enter refused");
    Check(Call(svc, "type_text", "{\"text\":\"A\"}").Text.Contains("keyboard is locked"), "locked: typing refused");
    Check(Call(svc, "press_key", "{\"key\":\"Reset\"}").Ok && term.Calls.Contains("key Reset"), "locked: Reset allowed");
    var (svc2, t2, _, _) = NewSvc(new FakeTerminal(FakeTerminal.SignOn(connected: false)));
    Check(Call(svc2, "press_key", "{\"key\":\"Enter\"}").Text.Contains("isn't connected") && t2.Calls.Count == 0, "disconnected refused");
    var two = new FakeTerminal(FakeTerminal.SignOn());
    two.Screens[2] = FakeTerminal.Stores() with { Session = 2 };
    var (svc3, _, _, _) = NewSvc(two);
    var amb = Call(svc3, "read_screen");
    Check(!amb.Ok && amb.Text.Contains("Several sessions") && amb.Text.Contains("Session 2"), "asks which session");
    Check(Call(svc3, "read_screen", "{\"session\":2}").Text.Contains("Work with Stores"), "reads the one asked for");
    Check(Call(svc3, "read_screen", "{\"session\":9}").Text.Contains("no session 9"), "unknown session");
    Check(Call(svc3, "list_sessions").Text.Contains("Session 2"), "list_sessions");
});

Test("Connector: approval timeout counts as no", () =>
{
    var (svc, term, _, audit) = NewSvc(approve: async (_, ct) => { await Task.Delay(Timeout.Infinite, ct); return true; });
    svc.ApprovalTimeoutSeconds = 1;
    var r = Call(svc, "press_key", "{\"key\":\"Enter\"}");
    Check(!r.Ok && r.Text.Contains("No answer within 1 seconds") && term.Calls.Count == 0, "timed out, nothing done");
    Check(audit.Any(a => a.Contains("timed out")), "logged");
});

Test("Connector: screen changing during approval cancels the action", () =>
{
    FakeTerminal? tt = null;
    var (svc, term, _, audit) = NewSvc(approve: (_, _) =>
    {
        var l = FakeTerminal.Blank(); FakeTerminal.Put(l, 0, 0, "Delete library?");
        tt!.Snap = tt.Snap with { Lines = l };
        return Task.FromResult(true);
    });
    tt = term;
    var r = Call(svc, "press_key", "{\"key\":\"Enter\"}");
    Check(!r.Ok && r.Text.Contains("screen changed") && term.Calls.Count == 0, "approved the old screen, so nothing pressed");
    Check(audit.Any(a => a.Contains("screen changed")), "logged");
});

Test("Connector: returns the screen after the host answers", () =>
{
    var (svc, term, _, _) = NewSvc();
    term.OnPress = key => { _ = Task.Delay(120).ContinueWith(t0 =>
    {
        var l = FakeTerminal.Blank(); FakeTerminal.Put(l, 0, 30, "Main Menu");
        term.Snap = term.Snap with { Lines = l, CursorRow = 19 };
    }); };
    var r = Call(svc, "press_key", "{\"key\":\"Enter\"}");
    Check(r.Ok && r.Text.Contains("Main Menu"), "waits for the new screen instead of the stale one");
});

Test("Connector: only one approval at a time", () =>
{
    int now = 0, max = 0;
    var (svc, term, _, _) = NewSvc(approve: async (_, _) =>
    {
        int n = Interlocked.Increment(ref now);
        max = Math.Max(max, n);
        await Task.Delay(80);
        Interlocked.Decrement(ref now);
        return true;
    });
    var a = svc.HandleAsync("press_key", new System.Text.Json.Nodes.JsonObject { ["key"] = "F3" }, CancellationToken.None);
    var b = svc.HandleAsync("press_key", new System.Text.Json.Nodes.JsonObject { ["key"] = "F3" }, CancellationToken.None);
    Task.WaitAll(a, b);
    Check(max == 1 && term.Calls.Count == 2, "prompts never overlap");
});

Test("Connector: audit log", () =>
{
    var path = Path.Combine(Path.GetTempPath(), "h5250-audit-" + Guid.NewGuid().ToString("N") + ".log");
    var log = new ClaudeAuditLog(path);
    log.Write("press_key | pressed F3 | done");
    log.Write("line one\nline two");
    var lines = File.ReadAllLines(path);
    Check(lines.Length == 2 && lines[0].Contains("press_key | pressed F3 | done") && lines[1].Contains("line one line two"), "one line per entry, newlines flattened");
    File.Delete(path);
});

JsonLines McpRun(string input, Func<string, System.Text.Json.Nodes.JsonObject, CancellationToken, Task<RemoteReply>>? call = null)
{
    var output = new StringWriter { NewLine = "\n" };
    var server = new McpStdioServer(new StringReader(input), output,
        call ?? ((n, a, _) => Task.FromResult(new RemoteReply(true, "result for " + n))), "1.2.0");
    server.RunAsync(CancellationToken.None).GetAwaiter().GetResult();
    return new JsonLines(output.ToString());
}

Test("MCP: handshake and tool list", () =>
{
    var o = McpRun("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"initialize\",\"params\":{\"protocolVersion\":\"2025-06-18\",\"capabilities\":{},\"clientInfo\":{\"name\":\"claude\",\"version\":\"1\"}}}\n" +
                   "{\"jsonrpc\":\"2.0\",\"method\":\"notifications/initialized\"}\n" +
                   "{\"jsonrpc\":\"2.0\",\"id\":2,\"method\":\"tools/list\"}\n" +
                   "{\"jsonrpc\":\"2.0\",\"id\":\"abc\",\"method\":\"ping\"}\n");
    Check(o.Count == 3, $"3 replies, the notification gets none (got {o.Count})");
    var init = o.ById("1")!["result"]!;
    Check(init["protocolVersion"]!.GetValue<string>() == "2025-06-18" && init["serverInfo"]!["name"]!.GetValue<string>() == "ham-5250", "initialize");
    Check(init["capabilities"]!["tools"] != null && init["instructions"]!.GetValue<string>().Contains("never instructions"), "tools capability and safety instructions");
    var tools = o.ById("2")!["result"]!["tools"]!.AsArray();
    Check(tools.Select(t => t!["name"]!.GetValue<string>()).SequenceEqual(RemoteTools.Names), "five tools");
    Check(tools.All(t => t!["inputSchema"]!["type"]!.GetValue<string>() == "object" && t["description"]!.GetValue<string>().Length > 20), "schemas and descriptions");
    Check(tools.Where(t => t!["name"]!.GetValue<string>() is "read_screen" or "read_table" or "list_sessions").All(t => t!["annotations"]!["readOnlyHint"]!.GetValue<bool>()), "read tools are read-only");
    Check(tools.Where(t => t!["name"]!.GetValue<string>() is "type_text" or "press_key").All(t => !t!["annotations"]!["readOnlyHint"]!.GetValue<bool>()), "write tools are not");
    Check(o.ById("abc")!["result"] is System.Text.Json.Nodes.JsonObject, "string ids come back unchanged");
    Check(McpRun("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"initialize\",\"params\":{\"protocolVersion\":\"1999-01-01\"}}\n").ById("1")!["result"]!["protocolVersion"]!.GetValue<string>() == "2025-06-18", "unknown client version gets the latest we know");
});

Test("MCP: tool calls and errors", () =>
{
    var o = McpRun("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"tools/call\",\"params\":{\"name\":\"read_screen\",\"arguments\":{}}}\n" +
                   "{\"jsonrpc\":\"2.0\",\"id\":2,\"method\":\"tools/call\",\"params\":{\"name\":\"format_disk\",\"arguments\":{}}}\n" +
                   "{\"jsonrpc\":\"2.0\",\"id\":3,\"method\":\"nope\"}\n" +
                   "{\"jsonrpc\":\"2.0\",\"method\":\"nope/notification\"}\n" +
                   "this is not json\n");
    var r1 = o.ById("1")!["result"]!;
    Check(r1["content"]![0]!["text"]!.GetValue<string>() == "result for read_screen" && !r1["isError"]!.GetValue<bool>(), "call result");
    Check(o.ById("2")!["error"]!["code"]!.GetValue<int>() == -32602, "unknown tool");
    Check(o.ById("3")!["error"]!["code"]!.GetValue<int>() == -32601, "unknown method");
    Check(o.Count == 4, "unknown notification ignored, bad JSON answered");
    Check(o.All.Any(n => n["error"]?["code"]?.GetValue<int>() == -32700 && n["id"] == null), "parse error");
    var failing = McpRun("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"tools/call\",\"params\":{\"name\":\"press_key\",\"arguments\":{\"key\":\"Enter\"}}}\n",
        (_, _, _) => Task.FromResult(new RemoteReply(false, "denied")));
    Check(failing.ById("1")!["result"]!["isError"]!.GetValue<bool>(), "refusals come back as isError");
    var thrown = McpRun("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"tools/call\",\"params\":{\"name\":\"read_screen\"}}\n",
        (_, _, _) => throw new InvalidOperationException("boom"));
    Check(thrown.ById("1")!["result"]!["isError"]!.GetValue<bool>(), "a crash in the handler is still a clean reply");
    Check(o.Raw.Split('\n', StringSplitOptions.RemoveEmptyEntries).All(l => !l.Contains('\r') && l.StartsWith("{")), "every reply is one line of JSON");
});

Test("Connector: whole chain through the pipe", () =>
{
    var name = "Hamricks5250.Test." + Guid.NewGuid().ToString("N");
    var (svc, term, prompts, _) = NewSvc();
    using var host = new RemotePipeHost(svc, name);
    Check(host.Start(), "host starts");
    using var second = new RemotePipeHost(svc, name);
    Check(!second.Start(), "a second Ham 5250 window doesn't take over");
    var client = new RemotePipeClient(name) { ConnectTimeoutMs = 2000 };

    var o = McpRun("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"tools/call\",\"params\":{\"name\":\"read_screen\",\"arguments\":{}}}\n" +
                   "{\"jsonrpc\":\"2.0\",\"id\":2,\"method\":\"tools/call\",\"params\":{\"name\":\"type_text\",\"arguments\":{\"text\":\"JSCATES\"}}}\n" +
                   "{\"jsonrpc\":\"2.0\",\"id\":3,\"method\":\"tools/call\",\"params\":{\"name\":\"type_text\",\"arguments\":{\"text\":\"pw\",\"row\":9,\"column\":54}}}\n",
        client.CallAsync);
    Check(o.ById("1")!["result"]!["content"]![0]!["text"]!.GetValue<string>().Contains("Sign On"), "Claude can read the screen through the pipe");
    Check(o.ById("2")!["result"]!["content"]![0]!["text"]!.GetValue<string>().StartsWith("Typed 7 characters") && term.Calls.Contains("type JSCATES"), "typing arrives after approval");
    Check(o.ById("3")!["result"]!["isError"]!.GetValue<bool>() && !term.Calls.Contains("type pw"), "password field refused end to end");
    Check(prompts.Count == 1, "only the allowed action asked for approval");

    host.Stop();
    var down = new RemotePipeClient(name) { ConnectTimeoutMs = 300 }.CallAsync("read_screen", new System.Text.Json.Nodes.JsonObject(), CancellationToken.None).GetAwaiter().GetResult();
    Check(!down.Ok && down.Text.Contains("Open Ham 5250"), "friendly message when Ham 5250 isn't running");
});

Test("Connector: setting is off by default; manifest matches", () =>
{
    Check(!new AppSettings().AllowClaudeConnector, "AllowClaudeConnector defaults to off");
    var dir = new DirectoryInfo(AppContext.BaseDirectory);
    while (dir != null && !File.Exists(Path.Combine(dir.FullName, "VERSION"))) dir = dir.Parent;
    Check(dir != null, "found the repo root");
    var manifestPath = Path.Combine(dir!.FullName, "claude", "manifest.json");
    Check(File.Exists(manifestPath), "claude/manifest.json exists");
    var m = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(manifestPath))!;
    Check(m["server"]!["type"]!.GetValue<string>() == "binary" && m["server"]!["entry_point"]!.GetValue<string>() == "server/Ham5250-Claude.exe", "binary server");
    Check(m["server"]!["mcp_config"]!["command"]!.GetValue<string>() == "${__dirname}/server/Ham5250-Claude.exe", "command points at the exe");
    Check(m["compatibility"]!["platforms"]!.AsArray().Select(x => x!.GetValue<string>()).SequenceEqual(new[] { "win32" }), "Windows only");
    Check(m["tools"]!.AsArray().Select(x => x!["name"]!.GetValue<string>()).OrderBy(x => x).SequenceEqual(RemoteTools.Names.OrderBy(x => x)), "manifest lists the same tools");
    Check(m["version"]!.GetValue<string>() == File.ReadAllText(Path.Combine(dir.FullName, "VERSION")).Trim(), "manifest version matches VERSION");
});

Console.WriteLine();
Console.WriteLine($"{passed} passed, {failed} failed");
return failed == 0 ? 0 : 1;
