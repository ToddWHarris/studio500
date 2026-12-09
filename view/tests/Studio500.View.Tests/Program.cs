// Studio 500 View acceptance tests. Usage: Studio500.View.Tests <test> [host:port] [projectFolder]
//   twoclient  two PCCC sessions writing and reading at the same time
//   roundtrip  read/write round trip on N7, B3 (masked bit), F8, T4, C5, then restore
//   endpoint   same build against several endpoints (pass several host:port)
//   guard      refuses 192.0.2.20/.21 always (even with allowRealPlc); readOnly blocks every PCCC write; never opens a socket
//   project    loads and validates the station project
//   editor     Designer new-project / save / publish regressions
//   bindings   Phase 1: expressions, binding kinds, storage, resolve/read/write checks, Convert to tag round trip
//   systags    Phase 3: system tags (catalog, values, writes), screen numbers, station settings, Project Events
//   tagdb      Phase 2: Tag Database create/rename/address/delete/references, CSV import and export, retentive store
//   statepics  0.3.8: Image State Table, symbol catalog per-state files, the art set merge, #9/#16/#21 checks
// v0416 0.4.16 offline Help (library, parser, per-element topics, contextual map, search, facts checked against the code)
// v0415 0.4.15 ..project never-write list, F writable, tag tree, Min role choices, PIN / CONFIRM objects
//   animpics   0.4.14 picture per State Table row on an Image (Animations), refs, Validate, Save, rename, delete
//   anim       0.4.13 Animations: Color Table and State Table on every element, VD matching, preview, Validate, read only
//   screensize project screen size: presets 7-15 in, aspect, fit maths, resize with backup
//   presets    0.3.9: T/C .PRE writes, Numeric Input, screen number report setting
//   missing    0.3.10: addresses not in the PLC (#19), only bindable rows in the Address Browser (#20)
//   clock      0.3.11: HMI clock (#15 A and B): offset, set role, ask twice, DateConfig/TimeConfig, PLC S:37-S:42
//   layout     0.3.11.2: missing station.json defaults, work/NAME.hmi.json + work/NAME/ layout beside .s5l/.s5s
//   s5bin      0.3.12: S5BIN v1 container (golden vector, every-byte flip refused, round trip, names, sniff)
//   s5v        0.3.12: .s5v migrate/open/save/backups, .s5r compile/runtime.json/runtime load/Designer refusal, S5BIN .s5l
//   manage     0.3.11.3: Copy, Rename and Delete View projects (temp folders, machine files untouched)
//   images     project image library, adopt, packaging, delete-in-use, publish validation
using System.Diagnostics;
using Studio500.View.Comms;
using System.Text.Json.Nodes;

int fails = 0;
void Check(bool ok, string what) { Console.WriteLine((ok ? "PASS " : "FAIL ") + what); if (!ok) fails++; }
PlcEndpoint Ep(string hp) { var p = hp.Split(':'); return new PlcEndpoint(hp, p[0], int.Parse(p[1]), 1500); }
var io = new IoLayout { InputWords = [8, 1, 0, 1], OutputWords = [6, 0, 1, 0] };
SlcAddress A(string s) => SlcAddress.Parse(s, io);
string test = args.Length > 0 ? args[0] : "roundtrip";
string hostPort = args.Length > 1 ? args[1] : "127.0.0.1:44838";
Console.WriteLine($"Studio500.View.Tests {test} {string.Join(' ', args.Skip(1))} at {DateTime.Now:yyyy-MM-dd HH:mm:ss} (box local, America/New_York)");

// The tests read their own plc-access.json (RFC 5737 documentation addresses stand in for blocked real PLCs; 192.0.2.10 is the
// Sample-Station example plc endpoint), never the user's.
{
    var accessDir = Path.Combine(Path.GetTempPath(), "studio500-view-tests-access-" + Environment.ProcessId);
    Directory.CreateDirectory(accessDir);
    var accessFile = Path.Combine(accessDir, PlcAccess.FileName);
    File.WriteAllText(accessFile, "{\"allowedWriteIps\": [], \"blockIps\": [], \"hmiBlockedRealPlcHosts\": [\"192.0.2.20\", \"192.0.2.21\", \"192.0.2.10\"]}");
    PlcAccess.PathOverride = accessFile;
    Environment.SetEnvironmentVariable(PlcAccess.EnvName, accessFile);
}

// A PLC project file (.s5l) for the tests that link one. None ships with the repo; the tests that need it skip without it.
static string TestS5l() => Environment.GetEnvironmentVariable("STUDIO500_VIEW_TEST_S5L") ?? "";

switch (test)
{
    case "roundtrip":
    {
        using var c = new PcccClient(Ep(hostPort));
        // Scratch addresses: N7:49 and N7:50 (descriptions only, no rung uses them in the program), B3:5 is PLC-written so not used;
        // B100:0 (file has no rung references); F8:0 (no rung references); T4:63.PRE and C5:5.PRE are restored after.
        var orig = new Dictionary<string, object>();
        foreach (var t in new[] { "N7:49", "B100:0", "F8:0", "T4:63.PRE", "C5:5.PRE" }) orig[t] = c.Read(A(t));
        Console.WriteLine("before: " + string.Join(", ", orig.Select(kv => kv.Key + "=" + kv.Value)));
        c.Write(A("N7:49"), (short)12345); Check((short)c.Read(A("N7:49")) == 12345, "N7:49 word write 12345 (0xAA) read back (0xA2)");
        c.Write(A("N7:49"), (short)-321); Check((short)c.Read(A("N7:49")) == -321, "N7:49 negative INT16 -321");
        c.Write(A("B100:0"), (short)0b0101_0000_0000_0001);
        c.Write(A("B100:0/3"), true);
        Check((short)c.Read(A("B100:0")) == 0b0101_0000_0000_1001, "B100:0/3 masked bit set (0xAB) keeps bits 0, 12, 14");
        c.Write(A("B100:0/0"), false);
        Check((short)c.Read(A("B100:0")) == 0b0101_0000_0000_1000, "B100:0/0 masked bit clear keeps bits 3, 12, 14");
        c.Write(A("F8:0"), 3.25f); Check(Math.Abs((float)c.Read(A("F8:0")) - 3.25f) < 1e-6, "F8:0 float write 3.25 read back");
        c.Write(A("T4:63.PRE"), (short)301); Check((short)c.Read(A("T4:63.PRE")) == 301, "T4:63.PRE sub-element write 301");
        c.Write(A("C5:5.PRE"), (short)998); Check((short)c.Read(A("C5:5.PRE")) == 998, "C5:5.PRE sub-element write 998");
        var t4 = c.ReadRaw(4, 0x86, 63, 0, 6);
        Check(BitConverter.ToInt16(t4, 2) == 301, "T4:63 whole element read (6 bytes) PRE word = 301");
        foreach (var kv in orig) c.Write(A(kv.Key), kv.Value);
        var after = orig.Keys.ToDictionary(k => k, k => c.Read(A(k)));
        Check(orig.All(kv => Equals(kv.Value, after[kv.Key])), "restored: " + string.Join(", ", after.Select(kv => kv.Key + "=" + kv.Value)));
        var sw = Stopwatch.StartNew(); for (int i = 0; i < 200; i++) c.Read(A("N7:11"));
        Console.WriteLine($"200 reads of N7:11: {sw.Elapsed.TotalMilliseconds / 200:F3} ms avg, errors {c.Errors}");
        break;
    }
    case "twoclient":
    {
        using var a = new PcccClient(Ep(hostPort));
        using var b = new PcccClient(Ep(hostPort));
        var origA = c0(a, "N7:49"); var origB = c0(a, "N7:50"); var origBits = c0(a, "B100:1");
        int errA = 0, errB = 0, mismatchA = 0, mismatchB = 0, n = 500;
        var tA = Task.Run(() => { for (short i = 1; i <= n; i++) { try { a.Write(A("N7:49"), i); if ((short)a.Read(A("N7:49")) != i) mismatchA++; a.Write(A("B100:1/0"), i % 2 == 0); } catch { errA++; } } });
        var tB = Task.Run(() => { for (short i = 1; i <= n; i++) { try { b.Write(A("N7:50"), (short)-i); if ((short)b.Read(A("N7:50")) != -i) mismatchB++; b.Write(A("B100:1/15"), i % 2 == 1); } catch { errB++; } } });
        var sw = Stopwatch.StartNew();
        Task.WaitAll(tA, tB);
        Console.WriteLine($"{2 * n * 3} PCCC requests over 2 sessions in {sw.ElapsedMilliseconds} ms");
        Check(errA == 0 && errB == 0, $"no comms errors (A {errA}, B {errB})");
        Check(mismatchA == 0 && mismatchB == 0, $"each client reads back its own word (mismatch A {mismatchA}, B {mismatchB})");
        Check((short)b.Read(A("N7:49")) == n && (short)a.Read(A("N7:50")) == -n, $"cross-read: B sees N7:49={n}, A sees N7:50={-n}");
        var bits = (short)a.Read(A("B100:1"));
        Check((bits & 1) == 1 && (bits & unchecked((short)0x8000)) == 0, $"masked bit writes from both sessions did not clobber each other (B100:1=0x{(ushort)bits:X4})");
        a.Write(A("N7:49"), origA); a.Write(A("N7:50"), origB); a.Write(A("B100:1"), origBits);
        Check(Equals(a.Read(A("N7:49")), origA) && Equals(a.Read(A("N7:50")), origB) && Equals(a.Read(A("B100:1")), origBits), "restored N7:49, N7:50, B100:1");
        Console.WriteLine($"sessions: A connects {a.Connects}, B connects {b.Connects}");
        break;
    }
    case "endpoint":
        foreach (var hp in args.Skip(1))
        {
            try
            {
                using var c = new PcccClient(Ep(hp));
                var v0 = (short)c.Read(A("N7:49"));
                c.Write(A("N7:49"), (short)4242);
                var v1 = (short)c.Read(A("N7:49"));
                c.Write(A("N7:49"), v0);
                Check(v1 == 4242 && (short)c.Read(A("N7:49")) == v0, $"{hp}: N7:49 write/read/restore (was {v0})");
            }
            catch (Exception e) { Check(false, $"{hp}: {e.Message}"); }
        }
        break;
    case "e2e":
    {
        // Precondition (set by tests/run-e2e.sh through the Sim device API, test setup only): fixture select
        // I:0.0/15 held on and KEY_RESET pulsed so B3:0/15 (team lead job select window, rung 2:4) is on.
        using var c = new PcccClient(Ep(hostPort));
        Check((bool)c.Read(A("I:0.0/15")), "I:0.0/15 FIXTURE_SEL_BIT_1 on (sim)");
        Check((bool)c.Read(A("B3:0/15")), "B3:0/15 job select window open");
        c.Write(A("B3:70/0"), true); Thread.Sleep(150); c.Write(A("B3:70/0"), false);   // momentary press, like the JOBS button
        Thread.Sleep(150);
        Check((bool)c.Read(A("B3:69/0")), "B3:69/0 RUNNING JOB A latched by the PLC after the HMI pulse on B3:70/0 (rung 2:9)");
        Check(!(bool)c.Read(A("B3:70/0")), "B3:70/0 back to 0 after release");
        Console.WriteLine($"N7:10={c.Read(A("N7:10"))} N7:11={c.Read(A("N7:11"))} N7:8={c.Read(A("N7:8"))} C5:3.ACC={c.Read(A("C5:3.ACC"))}");
        break;
    }
    case "guard":
        foreach (var h in new[] { "192.0.2.20", "192.0.2.21", "10.0.0.5" })
        {
            try { PcccClient.CheckEndpoint(new PlcEndpoint("x", h, 44818)); Check(false, "should refuse " + h); }
            catch (EndpointRefusedException e) { Check(true, $"refused {h}: {e.Message}"); }
        }
        // allowRealPlc does not bypass ProtectedHosts. .20 and .21 are always refused.
        foreach (var h in new[] { "192.0.2.20", "192.0.2.21" })
        {
            try { PcccClient.CheckEndpoint(new PlcEndpoint("x", h, 44818, 1500, AllowRealPlc: true)); Check(false, "should refuse " + h + " even with allowRealPlc"); }
            catch (EndpointRefusedException e) { Check(true, $"refused {h} with allowRealPlc=true: {e.Message}"); }
        }
        try { PcccClient.CheckEndpoint(new PlcEndpoint("x", "10.0.0.5", 44818, 1500, AllowRealPlc: true)); Check(true, "allowRealPlc still allows a non-protected non-loopback host (10.0.0.5)"); }
        catch (EndpointRefusedException e) { Check(false, "10.0.0.5 with allowRealPlc should be allowed: " + e.Message); }
        try { PcccClient.CheckEndpoint(new PlcEndpoint("x", "192.0.2.30", 44818)); Check(false, "should refuse 192.0.2.30 without allowRealPlc"); }
        catch (EndpointRefusedException e) { Check(true, "refused 192.0.2.30 without allowRealPlc: " + e.Message); }
        try
        {
            var ip = PcccClient.CheckEndpoint(new PlcEndpoint("x", "192.0.2.30", 44818, 1500, AllowRealPlc: true));
            Check(ip.ToString() == "192.0.2.30", "CheckEndpoint allows 192.0.2.30 with allowRealPlc (no socket opened)");
        }
        catch (EndpointRefusedException e) { Check(false, "192.0.2.30 with allowRealPlc should pass CheckEndpoint: " + e.Message); }
        try { PcccClient.CheckEndpoint(new PlcEndpoint("x", "192.0.2.30", 44818, 1500, AllowRealPlc: true, ReadOnly: true)); Check(true, "CheckEndpoint allows readOnly 192.0.2.30 with allowRealPlc (no socket)"); }
        catch (EndpointRefusedException e) { Check(false, "readOnly 192.0.2.30 with allowRealPlc should pass CheckEndpoint: " + e.Message); }
        try { using var c = new PcccClient(new PlcEndpoint("x", "192.0.2.20", 44818)); c.Read(A("N7:0")); Check(false, "read on .20 should throw"); }
        catch (EndpointRefusedException) { Check(true, "PcccClient.Read on 192.0.2.20 throws before any socket"); }
        try { using var c = new PcccClient(new PlcEndpoint("x", "192.0.2.20", 44818, 1500, AllowRealPlc: true)); c.Read(A("N7:0")); Check(false, "read on .20 with allowRealPlc should throw"); }
        catch (EndpointRefusedException) { Check(true, "PcccClient.Read on 192.0.2.20 with allowRealPlc=true throws before any socket"); }
        // readOnly refuses every PCCC write, including a tag WritePolicy would allow. Loopback host; no socket should open.
        try
        {
            using var c = new PcccClient(new PlcEndpoint("x", "127.0.0.1", 44858, 1500, AllowRealPlc: false, ReadOnly: true));
            c.Write(A("B3:70/0"), true);
            Check(false, "readOnly write of B3:70/0 should throw");
        }
        catch (EndpointRefusedException e) { Check(true, $"readOnly refuses B3:70/0 write before any socket: {e.Message}"); }
        break;
    case "project":
    {
        var p = StationProject.Open(args.Length > 2 ? args[2] : hostPort);
        var errs = p.Validate();
        foreach (var e in errs) Console.WriteLine("  " + e);
        Check(errs.Count == 0, $"project {p.Station.Station}: {p.Tags.Count} tags, {p.Screens.Count} screens, {p.Alarms.Count} alarms valid");
        var pol = new WritePolicy(p);
        foreach (var bad in new[] { "B3:0/5", "B3:0/11", "B3:0/12", "I:0.0/1", "O:2.0/14", "S:1", "C5:3.ACC" })
            Check(pol.Check(bad, 3) is not null, $"write policy refuses {bad}: {pol.Check(bad, 3)}");
        Check(pol.Check("B3:70/0", 1) is null, "write policy allows B3:70/0 for Operator");
        Check(pol.Check("B3:0/9", 1) is not null, "write policy refuses B3:0/9 for Operator (needs Maintenance)");
        // 23:06: any operator can start Red Rabbit (B3:0/2 at Operator). Only that rule changed.
        Check(pol.Check("B3:0/2", 1) is null, "write policy allows B3:0/2 RUN VERIFICATION for Operator");
        Check(pol.Check("B3:0/2", 0) is not null, $"write policy refuses B3:0/2 for View (not logged in): {pol.Check("B3:0/2", 0)}");
        Check(pol.Check("B3:70/0", 0) is not null, "write policy refuses B3:70/0 for View (not logged in)");
        foreach (var bad in new[] { "B3:0/5", "B3:0/11", "B3:0/12", "I:0.0/1", "O:2.0/14", "S:1", "C5:3.ACC", "B3:0/1", "B3:0/9" })
            Check(pol.Check(bad, 1) is not null, $"write policy still refuses {bad} for Operator: {pol.Check(bad, 1)}");
        var polRo = new WritePolicy(p, readOnly: true);
        Check(polRo.Check("B3:70/0", 3) is not null, $"write policy readOnly refuses B3:70/0 for Engineer: {polRo.Check("B3:70/0", 3)}");
        Check(polRo.Check("B3:0/2", 3) is not null, "write policy readOnly refuses B3:0/2 RUN VERIFICATION for Engineer");
        break;
    }
    case "bindings":
        // Studio500.View.Tests bindings [projectFolder]: Phase 1 expressions, binding kinds, storage, resolve/read/write checks, Convert round trip.
        BindingTests.Run(Check, args.Length > 1 ? args[1] : FindProjectFolder());
        break;
    case "systags":
        // Studio500.View.Tests systags [projectFolder]: Phase 3 system tags, screen numbers, Project Events.
        SysTagTests.Run(Check, args.Length > 1 ? args[1] : FindProjectFolder());
        break;
    case "statepics":
        // Studio500.View.Tests statepics [projectFolder]: 0.3.8 state-driven pictures and the #9/#16/#21 checks.
        StatePicTests.Run(Check, args.Length > 1 ? args[1] : FindProjectFolder());
        break;
    case "screensize":
        // Studio500.View.Tests screensize [projectFolder]: project screen size presets, aspect, fit maths, resize with backup (temp copy).
        ScreenSizeTests.Run(Check, args.Length > 1 ? args[1] : FindProjectFolder());
        break;
    case "presets":
        // Studio500.View.Tests presets [projectFolder]: 0.3.9 #7/#18 presets and Numeric Input, #14 screen number report.
        PresetTests.Run(Check, args.Length > 1 ? args[1] : FindProjectFolder());
        break;
    case "clock":
        // Studio500.View.Tests clock [projectFolder]: 0.3.11 #15 HMI clock (temp folder, fake PC clock; no system clock change).
        ClockTests.Run(Check, args.Length > 1 ? args[1] : FindProjectFolder());
        break;
    case "s5bin":
        // Studio500.View.Tests s5bin: 0.3.12 S5BIN v1 container, golden vector 850c3e02...50a257, tamper, round trip.
        S5BinTests.Run(Check);
        break;
    case "recent":
        // Studio500.View.Tests recent: 0.3.12.3 File > Recent list (temp files only).
        RecentTests.Run(Check);
        break;
    case "runstate":
        // Studio500.View.Tests runstate: 0.3.12.3 shared run-state file view-<pid>.json (temp directories only).
        RunStateTests.Run(Check);
        break;
    case "dirty":
        if (!File.Exists(args.Length > 2 ? args[2] : TestS5l())) { Console.WriteLine("SKIP dirty: needs a .s5l (set STUDIO500_VIEW_TEST_S5L or pass it as the third argument)"); break; }
        // Studio500.View.Tests dirty [projectFolder] [path.s5l]: 0.3.12.3 unsaved-edit tracking in the model.
        DirtyTests.Run(Check, args.Length > 1 ? args[1] : FindProjectFolder(), args.Length > 2 ? args[2] : TestS5l());
        break;
    case "ux":
        if (!File.Exists(args.Length > 2 ? args[2] : TestS5l())) { Console.WriteLine("SKIP ux: needs a .s5l (set STUDIO500_VIEW_TEST_S5L or pass it as the third argument)"); break; }
        // Studio500.View.Tests ux [projectFolder] [path.s5l]: 0.3.12.2 one-click Compile, Logic/ auto-link, pill, jump, Test Run endpoint.
        UxTests.Run(Check, args.Length > 1 ? args[1] : FindProjectFolder(), args.Length > 2 ? args[2] : TestS5l());
        break;
    case "indicator":
        // Studio500.View.Tests indicator: 0.3.12.1 2x2 running-status indicator model and title strip slot.
        IndicatorTests.Run(Check);
        break;
    case "s5v":
        // Studio500.View.Tests s5v [projectFolder] [path.s5l]: 0.3.12 .s5v / .s5r / --migrate / --compile / S5BIN .s5l reader.
        S5vTests.Run(Check, args.Length > 1 ? args[1] : FindProjectFolder(), args.Length > 2 ? args[2] : TestS5l());
        break;
    case "manage":
        // Studio500.View.Tests manage [projectFolder]: 0.3.11.3 Copy, Rename and Delete View projects.
        ManageTests.Run(Check, args.Length > 1 ? args[1] : FindProjectFolder());
        break;
    case "screenops":
        // Studio500.View.Tests screenops [projectFolder]: 0.3.12.4 numbered screens, screen ops, no Red Rabbit in New Project, D2.
        ScreenOpsTests.Run(Check, args.Length > 1 ? args[1] : FindProjectFolder());
        break;
    case "picker":
        // Studio500.View.Tests picker [projectFolder]: 0.3.12.4 Project Picker rules (temp folders only).
        ProjectPickerTests.Run(Check, args.Length > 1 ? args[1] : FindProjectFolder());
        break;
    case "layout":
        // Studio500.View.Tests layout [projectFolder]: 0.3.11.2 missing station.json, machine work/ folder layout, .s5l/.s5s untouched.
        LayoutTests.Run(Check, args.Length > 1 ? args[1] : FindProjectFolder());
        break;
    case "missing":
        // Studio500.View.Tests missing [projectFolder]: 0.3.10 #19 NotInPlc poller split and where-used, #20 bindable rows.
        MissingTests.Run(Check, args.Length > 1 ? args[1] : FindProjectFolder());
        break;
    case "tagdb":
        // Studio500.View.Tests tagdb [projectFolder]: Phase 2 Tag Database operations, CSV, retentive store.
        TagDbTests.Run(Check, args.Length > 1 ? args[1] : FindProjectFolder());
        break;
    case "v03125":
        // Studio500.View.Tests v03125 [projectFolder]: 0.3.12.5 Analyze, chrome, states, history, help, folders, layout.
        V03125Tests.Run(Check, args.Length > 1 ? args[1] : FindProjectFolder());
        break;
    case "v03126":
        // Studio500.View.Tests v03126 [projectFolder]: 0.3.12.6 color, security, press visual, nav lists, s5l lookup, header, U5b tags.
        V03126Tests.Run(Check, args.Length > 1 ? args[1] : FindProjectFolder());
        break;
    case "v03127":
        // Studio500.View.Tests v03127 [projectFolder]: 0.3.12.7 Assets Images vs Built-in, MinRole 0 on new items.
        V03127Tests.Run(Check, args.Length > 1 ? args[1] : FindProjectFolder());
        break;
    case "v03128":
        // Studio500.View.Tests v03128 [projectFolder]: 0.3.12.8 Project Images, compile prune, numeric 0 digits, popup layout, chrome audit.
        V03128Tests.Run(Check, args.Length > 1 ? args[1] : FindProjectFolder());
        break;
    case "v040":
        // Studio500.View.Tests v040 [projectFolder]: 0.4.0 TIA Portal Dark Mode palette, 3-part version, contrast, chrome audit.
        V040Tests.Run(Check, args.Length > 1 ? args[1] : FindProjectFolder());
        break;
    case "v041":
        // Studio500.View.Tests v041 [projectFolder]: 0.4.1 generic New Project (Main only, no example users), legacy warning.
        V041Tests.Run(Check, args.Length > 1 ? args[1] : FindProjectFolder());
        break;
    case "v042":
        // Studio500.View.Tests v042: 0.4.2 run header, Previous slot, build version line, click events.
        V042Tests.Run(Check);
        break;
    case "v043":
        // Studio500.View.Tests v043: 0.4.3 themeable runtime chrome, dark defaults, contrast, overrides.
        V043Tests.Run(Check);
        break;
    case "v044":
        // Studio500.View.Tests v044: 0.4.4 themed idle alarm strip and indicator squares, Designer preview.
        V044Tests.Run(Check);
        break;
    case "v045":
        // Studio500.View.Tests v045: 0.4.5 automation port (View and HMI runtime).
        V045Tests.Run(Check);
        break;
    case "anim":
        // Studio500.View.Tests anim [x] [projectsDir]: 0.4.13 Animations (Color Table / State Table on every element).
        AnimTests.Run(Check, args.Length > 2 ? args[2] : "projects");
        break;
    case "animpics":
        // Studio500.View.Tests animpics [projectFolder]: 0.4.14 picture per State Table row (Animations on an Image).
        AnimPicsTests.Run(Check, args.Length > 1 ? args[1] : FindProjectFolder());
        break;
    case "v0415":
        // Studio500.View.Tests v0415 [projectsFolder]: View 0.4.15 .. (never-write list, F writable, tag tree, PIN / CONFIRM popups).
        V0415Tests.Run(Check, args.Length > 1 ? args[1] : Path.GetDirectoryName(FindProjectFolder())!);
        break;
    case "v0416":
        // Studio500.View.Tests v0416 [projectsFolder]: View 0.4.16 the expanded offline Help.
        V0416Tests.Run(Check, args.Length > 1 ? args[1] : Path.GetDirectoryName(FindProjectFolder())!);
        break;
    case "v0415-write-popups":
        V0415Tests.WritePopups(args[1]);
        break;
    case "v050":
        // Studio500.View.Tests v050: 0.4.6 View Designer style objects (Button, Numeric Display / Input, sliders, Text Display / Input).
        V050Tests.Run(Check);
        break;
    case "editor":
    {
        var root = Path.Combine(Path.GetTempPath(), "studio500-view-editor-test-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(root);
        try
        {
            Check(ProjectWriter.Refuse(Path.Combine(root, "OneDrive", "x")) is not null, "Refuse OneDrive path");
            Check(ProjectWriter.Refuse(Path.Combine(root, "original", "x")) is not null, "Refuse original/ folder");
            Check(ProjectWriter.IsSafeName("Sample-Station"), "safe name Sample-Station");
            Check(!ProjectWriter.IsSafeName(""), "empty name is not safe");

            var opt = new NewProjectOptions { Name = "DemoSta", Location = root, Title = "DEMO", EndpointHost = "127.0.0.1", EndpointPort = 44878 };
            var proj = NewProject.Create(opt);
            Check(proj.Screens.Count(s => !s.IsPopup) == 1 && proj.Screens[0].Def.Id == "main" && proj.Screens[0].Def.Title == "Main" && proj.Screens[0].Def.Number == 1 && proj.Screens[0].Def.MinRole == 0,
                "new project has one blank Main screen (number 1, MinRole 0)");
            Check(!proj.Screens.Any(s => s.IsPopup), "new project has no popups");
            Check(proj.Station.NeverWrite.Count == 0, "0.4.15 a new project starts with an empty never-write list (no built-in blocked addresses)");
            Check(proj.Station.Endpoints["plc"].ReadOnly, "new project plc endpoint is readOnly");
            Check(!proj.Station.Endpoints["plc"].AllowRealPlc, "new project plc endpoint allowRealPlc is false");
            Check(EndpointFloor.IsProtectedHost(proj.Station.Endpoints["plc"].Host), "new project plc host is protected");
            Check(proj.Station.Endpoints["emulator"].Host == "127.0.0.1" && proj.Station.Endpoints["emulator"].Port == 44878, "new project emulator stays on the requested loopback port");
            Check(!proj.Station.Endpoints["emulator"].AllowRealPlc && !proj.Station.Endpoints["emulator"].ReadOnly, "new project emulator AllowRealPlc is off and not readOnly");
            Check(proj.Users.Count == 0, "new project default seeds no users");
            var none = NewProject.Create(new NewProjectOptions { Name = "NoUsers", Location = root, UserSeed = NewProjectUserSeed.None });
            Check(none.Users.Count == 0, "UserSeed None creates no users");
            var admin = NewProject.Create(new NewProjectOptions { Name = "AdminOnly", Location = root, UserSeed = NewProjectUserSeed.DefaultAdmin });
            Check(admin.Users.Count == 1 && admin.Users[0].Name == "admin" && admin.Users[0].Level == 3 && admin.Users[0].PinSha256 == SlcTagImport.HashPin("0000") && admin.Users[0].Example, "UserSeed DefaultAdmin is admin/0000 Engineer");

            var saved = ProjectWriter.Save(proj, Path.Combine(root, "DemoSta"), backupPrev: false);
            Check(File.Exists(saved.ManifestPath), "manifest written");
            Check(File.Exists(Path.Combine(saved.Folder, "station.json")), "station.json written");

            // Second save should write .prev
            proj.Station.Title = "DEMO 2";
            var saved2 = ProjectWriter.Save(proj, saved.Folder, backupPrev: true);
            Check(saved2.PrevFolder is not null && Directory.Exists(saved2.PrevFolder), ".prev folder written on second save");

            var re = EditableProject.Load(saved.ManifestPath);
            var report = re.Validate();
            foreach (var e in report.Errors) Console.WriteLine("  validate: " + e);
            Check(!report.HasErrors, "new project validates (warnings allowed): " + report.Warnings.Count + " warning(s)");
            Check(!report.Warnings.Any(w => w.Contains("example users", StringComparison.Ordinal)), "fresh project has no example-users warning");

            // 0.4.15 no address is blocked by the app itself; the project's never-write list decides.
            re.Station.NeverWrite = [];
            re.Tags.RemoveAll(x => x.Address == "B3:0/5");
            re.Tags.Add(new TagDef { Address = "B3:0/5", Name = "VERIFICATION COMPLETE", Type = "BOOL", Writable = true, Source = "test", MinRole = 3 });
            var pol2 = new WritePolicy(re.ToStationProject());
            Check(pol2.Check("B3:0/5", 3) is null, "in a generic project with an empty never-write list a writable B3:0/5 row is writable (nothing built in): " + pol2.Check("B3:0/5", 3));
            Check(HardWriteGuard.Check("B3:0/5") is null && HardWriteGuard.Check("B3:0/11") is null && HardWriteGuard.Check("B3:0/12") is null, "the file-type guard has no address list");
            re.Station.NeverWrite = ["B3:0/5"];
            var pol3 = new WritePolicy(re.ToStationProject());
            Check(pol3.Check("B3:0/5", 3) is string nw3 && nw3.Contains("never-write"), "listed in the project never-write list, B3:0/5 is refused: " + pol3.Check("B3:0/5", 3));
            Check(HardWriteGuard.Check("I:0.0/1") is not null, "hard guard refuses I: file type");

            // Designer cannot loosen readOnly or allowRealPlc, even if memory is edited before Save.
            re.Station.Endpoints["plc"] = re.Station.Endpoints["plc"] with { ReadOnly = false, AllowRealPlc = true };
            var savedLock = ProjectWriter.Save(re, Path.Combine(root, "DemoSta-lock"), backupPrev: false);
            var reLock = EditableProject.Load(savedLock.ManifestPath);
            Check(reLock.Station.Endpoints["plc"].ReadOnly, "Save keeps plc readOnly after an attempt to clear it");
            Check(!reLock.Station.Endpoints["plc"].AllowRealPlc, "Save keeps plc allowRealPlc false after an attempt to set it");
            reLock.Station.Endpoints["emulator"] = reLock.Station.Endpoints["emulator"] with { ReadOnly = true };
            EndpointFloor.Apply(reLock);
            Check(reLock.Station.Endpoints["emulator"].ReadOnly, "emulator readOnly can be turned on");
            reLock.Station.Endpoints["emulator"] = reLock.Station.Endpoints["emulator"] with { ReadOnly = false };
            EndpointFloor.Apply(reLock);
            Check(reLock.Station.Endpoints["emulator"].ReadOnly, "emulator readOnly cannot be turned back off");

            // Visible tag (View Designer Visible property bound to a tag). 1/nonzero shown, 0 hidden, no data shown.
            Check(VisibleBinding.Evaluate(true, Quality.Good) == VisibleBinding.State.Visible, "visible: bit 1 is Visible");
            Check(VisibleBinding.Evaluate(false, Quality.Good) == VisibleBinding.State.Hidden, "visible: bit 0 is Hidden");
            Check(VisibleBinding.Evaluate((short)5, Quality.Good) == VisibleBinding.State.Visible, "visible: word 5 is Visible");
            Check(VisibleBinding.Evaluate((short)-1, Quality.Good) == VisibleBinding.State.Visible, "visible: word -1 is Visible");
            Check(VisibleBinding.Evaluate((short)0, Quality.Good) == VisibleBinding.State.Hidden, "visible: word 0 is Hidden");
            Check(VisibleBinding.Evaluate(true, Quality.Bad) == VisibleBinding.State.NoData, "visible: Bad quality is NoData even with a cached 1");
            Check(VisibleBinding.Evaluate(false, Quality.Unknown) == VisibleBinding.State.NoData, "visible: Unknown quality is NoData even with a cached 0");
            Check(VisibleBinding.Evaluate(null, Quality.Good) == VisibleBinding.State.NoData, "visible: missing value is NoData");
            Check(VisibleBinding.Evaluate("x", Quality.Good) == VisibleBinding.State.NoData, "visible: unexpected value type is NoData");
            Check(VisibleBinding.IsShown(VisibleBinding.State.Visible) && !VisibleBinding.IsShown(VisibleBinding.State.Hidden), "visible: IsShown follows Visible/Hidden");
            Check(VisibleBinding.IsShown(VisibleBinding.State.NoData), "visible: NoData is shown (object draws its own no-data look)");
            Check(VisibleBinding.TagOf(new JsonObject { ["visibleTag"] = " B3:5/0 " }) == "B3:5/0", "visible: TagOf trims");
            Check(VisibleBinding.TagOf(new JsonObject { ["visibleTag"] = "  " }) is null && VisibleBinding.TagOf(new JsonObject()) is null, "visible: empty or missing visibleTag means always shown");
            Check(VisibleBinding.TagOf(new JsonObject { ["visibleTag"] = 3 }) is null, "visible: non-string visibleTag is ignored");
            {
                var vo = new JsonObject { ["id"] = "vis1", ["type"] = "indicator", ["tag"] = "B3:0/2", ["visibleTag"] = "B3:5/0" };
                Check(ScreenTags.Referenced(vo).Contains("B3:5/0"), "visible: visibleTag is polled (ScreenTags.Referenced)");
                Check(!ScreenTags.WriteTargets(vo).Contains("B3:5/0"), "visible: visibleTag is never a write target");
                var vre = EditableProject.Load(saved.ManifestPath);
                var scr = vre.Screens.First(x => !x.IsPopup);
                var bad = new JsonObject { ["id"] = "visBad", ["type"] = "text", ["text"] = "X", ["x"] = 10, ["y"] = 10, ["w"] = 50, ["h"] = 20, ["visibleTag"] = "B3:99/9" };
                scr.Def.Objects.Add(bad);
                var vrep = vre.Validate();
                Check(vrep.Errors.Any(e => e.Contains("B3:99/9")), "visible: a visibleTag not in tags.json is a Validate error: " + string.Join(" | ", vrep.Errors.Where(e => e.Contains("B3:99/9"))));
                var known = vre.Tags.First(t => t.Address.StartsWith("B3:")).Address;
                bad["visibleTag"] = known;
                var vrep2 = vre.Validate();
                Check(!vrep2.Errors.Any(e => e.Contains("visBad")) && !vrep2.HasErrors, "visible: a visibleTag in tags.json validates (" + known + ")");
                var vsaved = ProjectWriter.Save(vre, Path.Combine(root, "DemoSta-vis"), backupPrev: false);
                var vback = EditableProject.Load(vsaved.ManifestPath);
                var o2 = vback.Screens.SelectMany(x => x.Def.Objects).FirstOrDefault(x => (string?)x["id"] == "visBad");
                Check(o2 is not null && VisibleBinding.TagOf(o2) == known, "visible: visibleTag round-trips through Save and Load");
                bad["stateTag"] = known;
                var vrep3 = vre.Validate();
                Check(!vrep3.HasErrors && vrep3.Warnings.Any(w => w.Contains("visBad") && w.Contains("State tag")), "state tag: an unused State tag is a Validate warning, not an error");
            }

            // title strip. The 0.3.0 positions overlapped; the new layout must not, including Test Run
            // and the longest pill text (PLC READ ONLY). Chrome is shared, so this covers every screen.
            var oldHelp = new TitleStripLayout.Slot("help", 762, 8, 64, 48);
            var oldPill = new TitleStripLayout.Slot("pill", 813, 13, 168, 38);
            Check(oldHelp.Intersects(oldPill), "pre-fix 0.3.0 help ? at 762-826 overlaps EMULATOR pill at 813-981");
            var oldStop = new TitleStripLayout.Slot("stop", 564, 8, 64, 48);
            var oldWhy = new TitleStripLayout.Slot("why", 600, 8, 150, 48);
            Check(oldStop.Intersects(oldWhy), "pre-fix Test Run STOP at 564-628 overlaps WHY NOT RUNNING? at 600-750");
            foreach (var testRun in new[] { false, true })
            {
                var lay = TitleStripLayout.Compute(testRun);
                var whyO = TitleStripLayout.Overlap(lay);
                Check(whyO is null, "title strip has no overlap testRun=" + testRun + (whyO is null ? "" : ": " + whyO));
                Check(lay.Help.Right + TitleStripLayout.Gap <= lay.Run.X && lay.Run.Right + TitleStripLayout.Gap <= lay.Pill.X, "gap between Help, run indicator and comms pill testRun=" + testRun);
                Check(lay.Why.Right + TitleStripLayout.Gap <= lay.Back.X && lay.Back.Right + TitleStripLayout.Gap <= lay.Forward.X && lay.Forward.Right + TitleStripLayout.Gap <= lay.Help.X, "gap between WHY NOT RUNNING?, Back, Forward and Help testRun=" + testRun);
                Check(lay.Pill.W >= TitleStripLayout.PillW, "pill is wide enough for PLC READ ONLY");
                foreach (var label in TitleStripLayout.PillLabels)
                    Check(label.Length <= "PLC READ ONLY".Length, "pill label '" + label + "' is not longer than PLC READ ONLY");
                Check(lay.Title.W >= TitleStripLayout.TitleMinW, "screen title still has room testRun=" + testRun);
            }

            // switch the same device from 127.0.0.1:44838 to 192.0.2.30:44818.
            // Confirm required, defaults ReadOnly, write opt-in is separate. Never connects.
            var switchProj = NewProject.Create(new NewProjectOptions { Name = "Switch251", Location = root, EndpointHost = "127.0.0.1", EndpointPort = 44838 });
            var st = switchProj.Station;
            var floor = switchProj.ReadOnlyFloor;
            Check(DeviceEndpoints.TrySetHostPort(st, "emulator", "192.0.2.30", 44818, confirmRealPlc: false, floor) == DeviceEndpoints.NeedsRealPlcConfirm, "switching to 192.0.2.30 without confirm is refused");
            Check(st.Endpoints["emulator"].Host == "127.0.0.1" && st.Endpoints["emulator"].Port == 44838 && !st.Endpoints["emulator"].AllowRealPlc, "refused switch leaves the emulator on loopback");
            Check(DeviceEndpoints.TrySetHostPort(st, "emulator", "192.0.2.20", 44818, confirmRealPlc: true, floor) is not null, "confirm cannot store 192.0.2.20");
            Check(DeviceEndpoints.TrySetHostPort(st, "emulator", "192.0.2.21", 44818, confirmRealPlc: true, floor) is not null, "confirm cannot store 192.0.2.21");
            Check(DeviceEndpoints.TrySetHostPort(st, "plc", "192.0.2.30", 44818, confirmRealPlc: true, floor) is not null, "the plc placeholder cannot be retargeted");
            Check(DeviceEndpoints.TrySetHostPort(st, "emulator", "192.0.2.30", 44818, confirmRealPlc: true, floor) is null, "confirm Real PLC stores 192.0.2.30:44818");
            var benchEp = st.Endpoints["emulator"];
            Check(benchEp.Host == "192.0.2.30" && benchEp.Port == 44818 && benchEp.AllowRealPlc && benchEp.ReadOnly, "confirmed bench device is AllowRealPlc and ReadOnly");
            try
            {
                var ip = PcccClient.CheckEndpoint(benchEp);
                Check(ip.ToString() == "192.0.2.30", "CheckEndpoint accepts the confirmed bench device (no socket)");
            }
            catch (Exception ex) { Check(false, "confirmed bench CheckEndpoint should pass: " + ex.Message); }
            Check(DeviceEndpoints.TryAllowWrites(st, "emulator", confirmed: false, floor) is not null, "write opt-in without confirm is refused");
            Check(st.Endpoints["emulator"].ReadOnly, "refused write opt-in leaves ReadOnly on");
            Check(DeviceEndpoints.TryAllowWrites(st, "emulator", confirmed: true, floor) is null, "confirmed write opt-in succeeds");
            Check(!st.Endpoints["emulator"].ReadOnly && st.Endpoints["emulator"].AllowRealPlc, "write opt-in clears ReadOnly and keeps AllowRealPlc");
            var savedBench = ProjectWriter.Save(switchProj, Path.Combine(root, "Switch251"), backupPrev: false);
            var reBench = EditableProject.Load(savedBench.ManifestPath);
            Check(reBench.Station.Endpoints["emulator"].Host == "192.0.2.30" && reBench.Station.Endpoints["emulator"].Port == 44818, "Save keeps the bench host and port");
            Check(reBench.Station.Endpoints["emulator"].AllowRealPlc && !reBench.Station.Endpoints["emulator"].ReadOnly, "Save keeps AllowRealPlc and the write opt-in");
            Check(DeviceEndpoints.TrySetHostPort(reBench.Station, "emulator", "127.0.0.1", 44838, confirmRealPlc: false, reBench.ReadOnlyFloor) is null, "switching back to the emulator does not need Real PLC confirm");
            Check(reBench.Station.Endpoints["emulator"].Host == "127.0.0.1" && reBench.Station.Endpoints["emulator"].Port == 44838 && !reBench.Station.Endpoints["emulator"].AllowRealPlc && !reBench.Station.Endpoints["emulator"].ReadOnly, "switching back restores loopback with AllowRealPlc off");

            // Press tag edits preserve toggle vs momentary and a confirm-popup wrapper.
            var mom = new System.Text.Json.Nodes.JsonObject { ["id"] = "btn1", ["type"] = "button", ["pressStyle"] = "momentary" };
            PressEvents.SetStyle(mom, PressEvents.Style.Momentary, "B3:70/0");
            Check(PressEvents.Detect(mom) == PressEvents.Style.Momentary && PressEvents.Tag(mom) == "B3:70/0", "momentary Set style writes B3:70/0");
            Check(mom["events"] is System.Text.Json.Nodes.JsonObject evM && evM["release"] is System.Text.Json.Nodes.JsonArray, "momentary has a release set 0");
            PressEvents.SetTag(mom, "B3:70/1");
            Check(PressEvents.Detect(mom) == PressEvents.Style.Momentary && PressEvents.Tag(mom) == "B3:70/1", "editing Press tag keeps momentary");
            var tog = new System.Text.Json.Nodes.JsonObject { ["id"] = "btnToggle1", ["type"] = "button", ["pressStyle"] = "toggle" };
            PressEvents.SetStyle(tog, PressEvents.Style.Toggle, "B3:0/2");
            Check(PressEvents.Detect(tog) == PressEvents.Style.Toggle && PressEvents.Tag(tog) == "B3:0/2", "toggle Set style writes B3:0/2");
            Check(tog["indicatorTag"]?.ToString() == "B3:0/2", "toggle sets indicatorTag to the same bit (EBPro Bit Lamp + Set Bit)");
            Check(tog["events"] is System.Text.Json.Nodes.JsonObject evT && evT["release"] is null, "toggle has no release event");
            PressEvents.SetTag(tog, "B3:0/2");
            Check((string?)PressEvents.FindWriteAction(tog)!["action"] == "toggle", "editing Press tag keeps action toggle");
            var wrapped = new System.Text.Json.Nodes.JsonObject
            {
                ["id"] = "btnRun",
                ["type"] = "button",
                ["events"] = new System.Text.Json.Nodes.JsonObject
                {
                    ["press"] = new System.Text.Json.Nodes.JsonArray
                    {
                        new System.Text.Json.Nodes.JsonObject
                        {
                            ["action"] = "openPopup", ["popup"] = "confirm",
                            ["then"] = new System.Text.Json.Nodes.JsonArray
                            {
                                new System.Text.Json.Nodes.JsonObject { ["action"] = "toggle", ["tag"] = "B3:0/2" }
                            }
                        }
                    }
                }
            };
            Check(PressEvents.Detect(wrapped) == PressEvents.Style.Toggle && PressEvents.Tag(wrapped) == "B3:0/2", "classic confirm+toggle is detected as Toggle");
            PressEvents.SetTag(wrapped, "B3:0/2");
            var press0 = (System.Text.Json.Nodes.JsonObject)((System.Text.Json.Nodes.JsonArray)((System.Text.Json.Nodes.JsonObject)wrapped["events"]!)["press"]!)[0]!;
            Check((string?)press0["action"] == "openPopup" && (string?)press0["popup"] == "confirm", "editing Press tag does not flatten the confirm popup");
            Check((string?)PressEvents.FindWriteAction(wrapped)!["action"] == "toggle" && PressEvents.Tag(wrapped) == "B3:0/2", "inner toggle action is preserved");

            // Test Run copy must not create .prev in the source folder and must not change the source title on disk.
            var before = File.ReadAllText(Path.Combine(saved.Folder, "station.json"));
            re.Dirty = true;
            var authorFolder = re.SourceFolder;
            var authorManifest = re.ManifestPath;
            var tmp = ProjectWriter.WriteTestRunCopy(re);
            Check(Directory.Exists(tmp.Folder) && tmp.Folder.Contains("studio500-view-testrun-"), "Test Run copy is under a temp folder");
            Check(tmp.PrevFolder is null, "Test Run copy does not write .prev");
            Check(File.ReadAllText(Path.Combine(saved.Folder, "station.json")) == before, "Test Run copy did not change the source project");
            Check(re.Dirty, "Test Run copy leaves the author project Dirty");
            Check(re.SourceFolder == authorFolder, "Test Run copy does not retarget SourceFolder");
            Check(re.ManifestPath == authorManifest, "Test Run copy does not retarget ManifestPath");
            try { if (tmp.Folder.Contains("studio500-view-testrun-")) Directory.Delete(Path.GetDirectoryName(tmp.Folder)!, true); } catch { }

            // Publish writes version
            re.Manifest.ProjectVersion = 3;
            re.Manifest.RevisionNote = "editor test";
            var pub = ProjectWriter.Save(re, Path.Combine(root, "DemoSta-pub"), backupPrev: true, publish: true);
            var loadedMan = System.Text.Json.JsonSerializer.Deserialize<HmiManifest>(File.ReadAllText(pub.ManifestPath), StationProject.Json);
            Check(loadedMan?.ProjectVersion == 3, "Publish stored projectVersion 3");

            // Sample project still validates and still refuses the guard (regression)
            var sample = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "projects", "Sample-Station.hmi.json"));
            if (!File.Exists(sample))
                sample = Path.GetFullPath(Path.Combine(Directory.GetCurrentDirectory(), "projects", "Sample-Station.hmi.json"));
            if (File.Exists(sample))
            {
                var na = StationProject.Open(sample);
                var nerr = na.Validate();
                Check(nerr.Count == 0, "Sample-Station still validates (" + nerr.Count + " errors)");
                var npol = new WritePolicy(na);
                Check(npol.Check("B3:0/5", 3) is not null, "Sample-Station still refuses B3:0/5");
                Check(npol.Check("B3:0/2", 1) is null, "Sample-Station still allows B3:0/2 for Operator");
                var naEd = EditableProject.Load(sample);
                Check(naEd.Station.Endpoints["plc"].ReadOnly, "Sample-Station plc endpoint is readOnly");
                Check(!naEd.Station.Endpoints["plc"].AllowRealPlc, "Sample-Station plc allowRealPlc is false");
                naEd.Station.Endpoints["plc"] = naEd.Station.Endpoints["plc"] with { ReadOnly = false, AllowRealPlc = true };
                EndpointFloor.Apply(naEd);
                Check(naEd.Station.Endpoints["plc"].ReadOnly && !naEd.Station.Endpoints["plc"].AllowRealPlc, "Designer cannot loosen Sample-Station plc readOnly or allowRealPlc");
                Check(naEd.Station.Endpoints["emulator"].Host == "127.0.0.1" && naEd.Station.Endpoints["emulator"].Port == 44838, "Sample-Station emulator stays 127.0.0.1:44838");
                Check(!naEd.Station.Endpoints["emulator"].AllowRealPlc, "Sample-Station emulator AllowRealPlc stays off");
            }
            else Check(false, "Sample-Station sample not found at " + sample);
        }
        finally
        {
            try { Directory.Delete(root, true); } catch { }
        }
        break;
    }

    case "images":
    {
        var root = Path.Combine(Path.GetTempPath(), "studio500-view-images-test-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(root);
        var lib = Path.Combine(root, "module-library");
        var prevRoot = BuiltinSymbols.RootOverride;
        try
        {
            BuiltinSymbols.WriteAll(lib);
            BuiltinSymbols.UseRootForTests(lib);
            Check(File.Exists(Path.Combine(lib, "ButtonsAndSwitches", "lamp_on.png")), "first-cut lamp_on.png written to catalog");

            var opt = new NewProjectOptions { Name = "ImgSta", Location = root, Title = "IMAGES", EndpointHost = "127.0.0.1", EndpointPort = 44878 };
            var proj = NewProject.Create(opt);
            var saved0 = ProjectWriter.Save(proj, Path.Combine(root, "ImgSta"), backupPrev: false);
            Check(!Directory.Exists(Path.Combine(saved0.Folder, "images")), "new project with no pictures does not get an empty images/ folder");

            // Small PNG import into a custom folder
            var srcPng = Path.Combine(root, "photo.png");
            var pix = new uint[16 * 16];
            Array.Fill(pix, 0xFF336699u);
            ImageCodec.WritePngFile(srcPng, 16, 16, pix);
            var folder = ImageLibrary.NewFolder(saved0.Folder, "StationPhotos");
            var imported = ImageLibrary.Import(saved0.Folder, folder, srcPng);
            Check(imported == "images/StationPhotos/photo.png", "Import Images uses images/<folder>/<name>: " + imported);
            Check(ImageLibrary.Resolve(saved0.Folder, imported) is not null, "imported file resolves from the project library");

            // 6 MP reject (header only, not a full 3000x3000 file)
            var big = Path.Combine(root, "too-big.png");
            var hdr = new byte[] {
                0x89, (byte)'P', (byte)'N', (byte)'G', 0x0D, 0x0A, 0x1A, 0x0A,
                0, 0, 0, 13, (byte)'I', (byte)'H', (byte)'D', (byte)'R',
                0, 0, 0x0B, 0xB8, // 3000
                0, 0, 0x0B, 0xB8, // 3000
                8, 2, 0, 0, 0, 0, 0, 0, 0
            };
            File.WriteAllBytes(big, hdr);
            var bigErr = ImageCodec.CheckForImport(big, out var bw, out var bh);
            Check(bigErr is not null && bw == 3000 && bh == 3000, "6 MP check refuses 3000x3000: " + bigErr);
            try { ImageLibrary.Import(saved0.Folder, folder, big); Check(false, "Import should refuse 6 MP"); }
            catch (InvalidOperationException ex) { Check(ex.Message.Contains("6 megapixel") || ex.Message.Contains("megapixels"), "Import throws on 6 MP: " + ex.Message); }

            // Place a built-in symbol (catalog name adopted into the project)
            var overview = proj.Screens.First(s => s.Def.Id == "main");
            var lampCat = "builtin/ButtonsAndSwitches/lamp_on.png";
            var lamp = ImageLibrary.Adopt(saved0.Folder, lampCat);
            Check(lamp.StartsWith("images/Builtin/", StringComparison.Ordinal), "adopted ImageName is under images/Builtin/: " + lamp);
            Check(File.Exists(Path.Combine(saved0.Folder, lamp.Replace('/', Path.DirectorySeparatorChar))), "adopted file is in the project folder");
            Check(File.Exists(Path.Combine(saved0.Folder, "images", "Builtin", "manifest.json")), "adopted manifest written");
            var lamp2 = ImageLibrary.Adopt(saved0.Folder, lampCat);
            Check(lamp2 == lamp, "second adopt of the same symbol is deduped by sha256: " + lamp2);
            overview.Def.Objects.Add(new JsonObject
            {
                ["id"] = "imgLamp",
                ["type"] = "image",
                ["x"] = 10, ["y"] = 10, ["w"] = 100, ["h"] = 100,
                ["keepAspect"] = true,
                ["imageName"] = lamp
            });
            overview.Def.Objects.Add(new JsonObject
            {
                ["id"] = "imgPhoto",
                ["type"] = "image",
                ["x"] = 120, ["y"] = 10, ["w"] = 16, ["h"] = 16,
                ["keepAspect"] = true,
                ["imageName"] = imported
            });

            var saved = ProjectWriter.Save(proj, saved0.Folder, backupPrev: false);
            Check((string?)overview.Def.Objects.First(o => (string?)o["id"] == "imgLamp")!["imageName"] == lamp, "Save keeps the project ImageName, not builtin/");
            var rpt = EditableProject.Load(saved.ManifestPath).Validate();
            foreach (var e in rpt.Errors) Console.WriteLine("  validate: " + e);
            Check(!rpt.HasErrors, "project with placed images validates");

            // Test Run copy packages the images tree
            var tr = ProjectWriter.WriteTestRunCopy(proj);
            Check(File.Exists(Path.Combine(tr.Folder, lamp.Replace('/', Path.DirectorySeparatorChar))), "Test Run copy includes the adopted built-in");
            Check(File.Exists(Path.Combine(tr.Folder, imported.Replace('/', Path.DirectorySeparatorChar))), "Test Run copy includes the custom-folder import");

            // Publish packages the same tree
            var pub = ProjectWriter.Save(proj, Path.Combine(root, "ImgSta-pub"), backupPrev: false, publish: true);
            Check(File.Exists(Path.Combine(pub.Folder, lamp.Replace('/', Path.DirectorySeparatorChar))), "Publish packages the adopted built-in");
            Check(File.Exists(Path.Combine(pub.Folder, imported.Replace('/', Path.DirectorySeparatorChar))), "Publish packages the custom-folder import");
            Check(ImageLibrary.Resolve(pub.Folder, lamp) is not null, "published project resolves the built-in from its own images/");

            // After the app catalog is removed, the saved project still resolves
            var gone = lib + ".gone";
            Directory.Move(lib, gone);
            BuiltinSymbols.UseRootForTests(Path.Combine(root, "catalog-missing"));
            Check(BuiltinSymbols.Resolve(lampCat) is null, "module catalog is gone");
            var pathAfter = ImageLibrary.Resolve(saved.Folder, lamp);
            Check(pathAfter is not null && File.Exists(pathAfter), "saved project still resolves the placed built-in after the catalog is removed");
            Check(ImageCodec.TryGetSize(pathAfter!, out var lw, out var lh) && lw == 128 && lh == 128, "placed built-in is still a readable 128 px PNG");
            // restore catalog for later adopt tests
            Directory.Move(gone, lib);
            BuiltinSymbols.UseRootForTests(lib);

            // Delete in use is blocked and lists the object
            var refs = proj.ImageRefs();
            try
            {
                ImageLibrary.DeleteImage(saved.Folder, lamp, refs);
                Check(false, "DeleteImage should refuse an in-use file");
            }
            catch (InvalidOperationException ex)
            {
                Check(ex.Message.Contains("in use") && ex.Message.Contains("imgLamp"), "delete-in-use lists the object: " + ex.Message);
            }
            Check(File.Exists(Path.Combine(saved.Folder, lamp.Replace('/', Path.DirectorySeparatorChar))), "in-use file was not deleted");

            // Rename updates every reference
            var renamed = ImageLibrary.RenameImage(saved.Folder, imported, "station_photo.png", proj.Screens.SelectMany(s => s.Def.Objects), proj.Sequences);
            Check(renamed.EndsWith("/station_photo.png", StringComparison.Ordinal), "renamed file keeps the folder: " + renamed);
            Check((string?)overview.Def.Objects.First(o => (string?)o["id"] == "imgPhoto")!["imageName"] == renamed, "rename updated the screen ImageName");
            Check(ImageLibrary.Resolve(saved.Folder, renamed) is not null, "renamed file resolves");

            // After the placement is removed, delete is allowed
            overview.Def.Objects.RemoveAll(o => (string?)o["id"] == "imgPhoto");
            ImageLibrary.DeleteImage(saved.Folder, renamed, proj.ImageRefs());
            Check(ImageLibrary.Resolve(saved.Folder, renamed) is null, "file is gone after a not-in-use delete");

            // Empty ImageName is refused on Save
            overview.Def.Objects.Add(new JsonObject { ["id"] = "imgEmpty", ["type"] = "image", ["x"] = 1, ["y"] = 1, ["w"] = 10, ["h"] = 10, ["imageName"] = "" });
            try
            {
                ProjectWriter.Save(proj, Path.Combine(root, "ImgSta-empty"), backupPrev: false);
                Check(false, "Save should refuse an empty ImageName");
            }
            catch (MissingImagesException ex)
            {
                Check(ex.Problems.Any(e => e.Contains("imgEmpty") && e.Contains("empty")), "Save lists the empty ImageName: " + ex.Message);
            }
            overview.Def.Objects.RemoveAll(o => (string?)o["id"] == "imgEmpty");

            // Publish validation refuses a missing packaged file.
            // Reload so SourceFolder is the author project (the earlier Publish retargeted it).
            var reMissing = EditableProject.Load(saved.ManifestPath);
            var missingDest = Path.Combine(root, "ImgSta-missing");
            var lampName = (string?)reMissing.Screens.First(s => s.Def.Id == "main").Def.Objects.First(o => (string?)o["id"] == "imgLamp")!["imageName"];
            var lampPath = ImageLibrary.Resolve(reMissing.SourceFolder, lampName);
            var hidden = lampPath + ".hidden";
            File.Move(lampPath!, hidden);
            try
            {
                ProjectWriter.Save(reMissing, missingDest, backupPrev: false, publish: true);
                Check(false, "Publish should refuse when a referenced image is missing");
            }
            catch (MissingImagesException ex)
            {
                Check(ex.Problems.Any(e => e.Contains("imgLamp") && e.Contains("lamp_on")), "Publish lists the missing file: " + ex.Message);
            }
            File.Move(hidden, lampPath!);

            // Folder delete refused when not empty (Builtin still has lamp)
            try
            {
                ImageLibrary.DeleteEmptyFolder(saved.Folder, "Builtin");
                Check(false, "DeleteEmptyFolder should refuse a folder that still has files");
            }
            catch (InvalidOperationException ex) { Check(ex.Message.Contains("not empty"), "non-empty folder delete is refused: " + ex.Message); }

            // an image object honors the Visible tag the same way as other objects (Visible tag field in the image pane).
            {
                var imgObj = new JsonObject { ["id"] = "imgVis", ["type"] = "image", ["imageName"] = "images/Builtin/x.png", ["visibleTag"] = "B3:5/1" };
                Check(VisibleBinding.TagOf(imgObj) == "B3:5/1", "image visibleTag is read by VisibleBinding");
                Check(ScreenTags.Referenced(imgObj).Contains("B3:5/1"), "image visibleTag is polled");
                Check(!ScreenTags.WriteTargets(imgObj).Any(), "image object has no write targets");
            }

            // Sample-Station still validates and is not given an images/ folder by Open
            var sample = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "projects", "Sample-Station.hmi.json"));
            if (!File.Exists(sample))
                sample = Path.GetFullPath(Path.Combine(Directory.GetCurrentDirectory(), "projects", "Sample-Station.hmi.json"));
            if (File.Exists(sample))
            {
                var na = StationProject.Open(sample);
                var nerr = na.Validate();
                foreach (var e in nerr) Console.WriteLine("  sample: " + e);
                Check(nerr.Count == 0, "Sample-Station still validates (" + nerr.Count + " errors)");
                Check(!Directory.Exists(Path.Combine(na.Folder, "images")), "validating Sample-Station does not create images/");
            }
            else Check(false, "Sample-Station sample not found at " + sample);
        }
        finally
        {
            BuiltinSymbols.UseRootForTests(prevRoot);
            try { Directory.Delete(root, true); } catch { }
        }
        break;
    }
}
Console.WriteLine(fails == 0 ? "RESULT: PASS" : $"RESULT: FAIL ({fails})");
return fails == 0 ? 0 : 1;

object c0(PcccClient c, string t) => c.Read(A(t));

static string FindProjectFolder()
{
    for (var d = new DirectoryInfo(AppContext.BaseDirectory); d is not null; d = d.Parent)
        if (Directory.Exists(Path.Combine(d.FullName, "projects", "Sample-Station"))) return Path.Combine(d.FullName, "projects", "Sample-Station");
    return Path.Combine("projects", "Sample-Station");
}
