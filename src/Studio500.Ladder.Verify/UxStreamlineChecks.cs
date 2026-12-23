// Copyright (c) Bartlow Enterprises. All rights reserved.
// Logic 1.7.8 / Launcher 1.1.11: UX streamlining.
//  1. One-click Start Station (Launcher row button and Logic Comms / Tools > Start Station).
//  2. Machine-grouped STATIONS list in the Launcher (Customer / Machine rows, Logic / Sim / View / Runtime pills).
//  3. Trimmed confirmations: reversible local loopback emulator actions skip the modal; real-PLC actions and destructive
//     deletes keep it.
//  4. No editor-side login in Logic, Launcher, Machine Sim, Emulator or Server; the writable set, the write switch, the
//     write log and real-PLC confirmations stay.
// Offline: temp folders and a fake Start Station backend; no process, no socket, no PLC.
using System.Security.Cryptography;
using System.Text;
using Studio500.Core.Plc;
using Studio500.Core.Security;
using Studio500.Core.Studio;

namespace Studio500.Ladder.Verify;

static class UxStreamlineChecks
{
    sealed class FakeBackend : IStationBackend
    {
        public bool AdminUp; public bool UpAfterStart = true; public bool EnipBusy;
        public string? LoadedSha; public bool ProgramLoadOk = true; public bool SimLoadOk = true;
        public int? Pid = 4242;
        public readonly List<string> Calls = new();
        public IReadOnlyList<string>? StartArgs;
        public bool AdminAnswers(int adminPort) { Calls.Add("health " + adminPort); return AdminUp; }
        public bool EnipPortBusy(int enipPort) { Calls.Add("enip? " + enipPort); return EnipBusy; }
        public int? StartEmulator(IReadOnlyList<string> args) { Calls.Add("start"); StartArgs = args; if (UpAfterStart) AdminUp = true; return Pid; }
        public (int Code, string Body) Get(int adminPort, string path)
        {
            Calls.Add("GET " + path);
            return path == "/program" ? (200, "{\"ok\":true,\"sha256\":\"" + (LoadedSha ?? "none") + "\"}") : (404, "{}");
        }
        public (int Code, string Body) Post(int adminPort, string path, string jsonBody)
        {
            Calls.Add("POST " + path + " " + jsonBody);
            return path switch
            {
                "/program/load" => ProgramLoadOk ? (200, "{\"ok\":true}") : (400, "{\"ok\":false,\"error\":\"download not allowed\"}"),
                "/sim/load" => SimLoadOk ? (200, "{\"ok\":true,\"state\":\"loaded\"}") : (400, "{\"ok\":false,\"error\":\"bad sim\"}"),
                "/sim/run" => (200, "{\"ok\":true,\"state\":\"running\"}"),
                "/mode" => (200, "{\"ok\":true,\"mode\":\"Remote Run\"}"),
                _ => (404, "{}"),
            };
        }
        public void Sleep(int ms) { }
    }

    static string TreeHash(string root)
    {
        var sb = new StringBuilder();
        foreach (var f in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories).OrderBy(x => x, StringComparer.Ordinal))
            sb.Append(Path.GetRelativePath(root, f)).Append(' ').Append(Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(f)))).Append('\n');
        foreach (var d in Directory.EnumerateDirectories(root, "*", SearchOption.AllDirectories).OrderBy(x => x, StringComparer.Ordinal))
            sb.Append(Path.GetRelativePath(root, d)).Append("/\n");
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(sb.ToString())));
    }

    public static void Run(Action<string, bool, string?> C3, Action<string> Info, string? repoRoot)
    {
        void C(string l, bool c, string? d = "") => C3(l, c, d);
        var root = repoRoot ?? "";
        string Src(string rel) { var p = Path.Combine(root, "src", rel); return File.Exists(p) ? File.ReadAllText(p) : ""; }
        Info("Logic 1.7.8 / Launcher 1.1.11: Start Station, STATIONS list, trimmed loopback confirmations, no editor login");

        // ---------------- versions ----------------
        C("1.7.8+: LogicRevision.Version is 1.7.8 or later (now 1.8.0)", PunchListChecks.VersionAtLeast(Src("Studio500.Desktop/LogicRevision.cs"), "1.8.0"));
        C("1.1.11+: LauncherRevision.Version is 1.1.11 or later (now 1.2.0)", PunchListChecks.VersionAtLeast(Src("Studio500.Launcher/LauncherRevision.cs"), "1.2.0"));
        C("Server 1.0.4+ (now 1.1.0: run-state file)", PunchListChecks.VersionAtLeast(Src("Studio500.Server/ServerRevision.cs"), "1.1.0"));
        var notes = Src("docs/studio500-release-notes.md");
        if (notes.Length == 0) notes = File.Exists(Path.Combine(root, "docs", "studio500-release-notes.md")) ? File.ReadAllText(Path.Combine(root, "docs", "studio500-release-notes.md")) : "";
        C("release notes name Logic 1.7.8 and Launcher 1.1.11", notes.Contains("1.7.8", StringComparison.Ordinal) && notes.Contains("1.1.11", StringComparison.Ordinal));

        var tmp = Path.Combine(Path.GetTempPath(), "studio500-ux-verify-" + Guid.NewGuid().ToString("N")[..8]);
        try
        {
            // ---------------- 2. machine-folder discovery and grouping ----------------
            var projects = Path.Combine(tmp, "Projects");
            var m1 = Path.Combine(projects, "Acme Tooling", "SAMPLE-101");
            foreach (var sub in new[] { "original", "Logic", "Sim", "Sim/backups", "View", "Runtime", "Exports" }) Directory.CreateDirectory(Path.Combine(m1, sub));
            File.WriteAllText(Path.Combine(m1, "original", "SAMPLE-101 STATION A.SLC"), "x");
            File.WriteAllText(Path.Combine(m1, "Logic", "SAMPLE-101.s5l"), "not a real s5l");
            File.WriteAllText(Path.Combine(m1, "Sim", "AAA-other.s5s"), "{}");
            File.WriteAllText(Path.Combine(m1, "Sim", "SAMPLE-101.s5s"), "{\"format\":\"studio500.sim\"}");
            File.WriteAllText(Path.Combine(m1, "Sim", "backups", "SAMPLE-101.s5s.20261126-100000.bak"), "{}");
            File.WriteAllText(Path.Combine(m1, "View", "SAMPLE-101.s5v"), "v");
            File.WriteAllText(Path.Combine(m1, "Runtime", "SAMPLE-101.s5r"), "r");
            var m2 = Path.Combine(projects, "Acme Tooling", "Press 2");
            Directory.CreateDirectory(Path.Combine(m2, "View"));
            File.WriteAllText(Path.Combine(m2, "View", "Press2.s5v"), "v");
            var m3 = Path.Combine(projects, "Beta Co", "Line 7");
            Directory.CreateDirectory(Path.Combine(m3, "Logic"));
            File.WriteAllText(Path.Combine(m3, "Logic", "Line7.s5l"), "l");
            Directory.CreateDirectory(Path.Combine(projects, "Beta Co", "notes-only"));
            Directory.CreateDirectory(Path.Combine(projects, ".hidden", "x", "Logic"));
            var before = TreeHash(projects);

            var rows = StationFolders.Scan(projects);
            C("discovery: 3 Customer / Machine rows (folders with no Logic/Sim/View/Runtime and dot folders skipped)",
                rows.Count == 3, string.Join(" | ", rows.Select(r => r.Title)));
            C("discovery: rows sorted and titled Customer / Machine with no paths",
                rows.Select(r => r.Title).SequenceEqual(new[] { "Acme Tooling / Press 2", "Acme Tooling / SAMPLE-101", "Beta Co / Line 7" }));
            var r1 = rows.FirstOrDefault(r => r.Machine == "SAMPLE-101");
            C("grouping: SAMPLE-101 pills Logic, Sim, View, Runtime in that order",
                r1 is not null && r1.Pills.Select(p => p.Pill).SequenceEqual(new[] { "Logic", "Sim", "View", "Runtime" }), r1 is null ? "" : string.Join(",", r1.Pills.Select(p => p.Pill)));
            C("grouping: Logic pill is Logic/SAMPLE-101.s5l, View pill View/SAMPLE-101.s5v, Runtime pill Runtime/SAMPLE-101.s5r",
                r1 is not null && r1.Logic == Path.Combine(m1, "Logic", "SAMPLE-101.s5l") && r1.View == Path.Combine(m1, "View", "SAMPLE-101.s5v") && r1.Runtime == Path.Combine(m1, "Runtime", "SAMPLE-101.s5r"));
            C("grouping: Sim pill prefers the station id (SAMPLE-101.s5s over AAA-other.s5s) and never a backups/ file",
                r1?.Sim == Path.Combine(m1, "Sim", "SAMPLE-101.s5s"), r1?.Sim);
            var r2 = rows.FirstOrDefault(r => r.Machine == "Press 2");
            C("grouping: a View-only machine shows only the View pill and no Start Station (no .s5l)",
                r2 is not null && r2.Pills.Count == 1 && r2.Pills[0].Pill == "View" && !r2.CanStart);
            C("grouping: a Logic-only machine can Start Station (Sim is optional)", rows.FirstOrDefault(r => r.Machine == "Line 7") is { CanStart: true, Sim: null });
            C("discovery: a missing or empty Projects root gives no rows (falls back to the empty message)",
                StationFolders.Scan(Path.Combine(tmp, "nope")).Count == 0 && StationFolders.Scan(null).Count == 0);
            C("discovery: machine folder from a Logic file, from the Logic folder, and from the machine folder",
                StationFolders.MachineDirFor(Path.Combine(m1, "Logic", "SAMPLE-101.s5l")) == m1 && StationFolders.MachineDirFor(Path.Combine(m1, "Logic")) == m1 && StationFolders.MachineDirFor(m1) == m1);
            var view = HmiLaunch.BuildOfflineArgumentsForProject(r1!.View!);
            var rt = HmiLaunch.BuildOfflineArgumentsForProject(r1.Runtime!);
            C("pills: View pill launches with --design, Runtime pill without --design (existing launch rules)",
                view.Contains("--design") && !rt.Contains("--design"), string.Join(" ", view) + " | " + string.Join(" ", rt));
            var live = HmiLaunch.BuildArgumentsForProject(r1.View!, runningEnipPort: 44838);
            C("pills: with an emulator on 44838 the View pill adds --endpoint 127.0.0.1:44838", string.Join(" ", live).Contains("--endpoint 127.0.0.1:44838", StringComparison.Ordinal), string.Join(" ", live));
            var lw = Src("Studio500.Launcher/LauncherWindow.cs");
            C("Launcher: STATIONS section built from StationFolders.Scan(ProjectsFolder.Current()), the bottom section (1.1.14: recent projects are OPEN > Recent Files)",
                lw.Contains("Section(\"Stations\")", StringComparison.Ordinal) && lw.Contains("StationFolders.Scan(root)", StringComparison.Ordinal)
                && lw.IndexOf("body.Children.Add(stations);", StringComparison.Ordinal) > 0 && !lw.Contains("body.Children.Add(recent);", StringComparison.Ordinal)
                && lw.Contains("RecentFilesLine(),", StringComparison.Ordinal));
            C("Launcher: pills go through OpenPath / RunAfterDialog (same rules as Recent and Open, launched app keeps focus); tooltip shows the file name",
                lw.Contains("OpenPath(path, pill is \"View\" or \"Runtime\"", StringComparison.Ordinal) && lw.Contains("RunAfterDialog(() => SuiteLaunch.StartLogic(path))", StringComparison.Ordinal)
                && lw.Contains("ToolTip.SetTip(b, System.IO.Path.GetFileName(path)", StringComparison.Ordinal));
            C("Launcher: Recent Projects and Open are still built", lw.Contains("Section(\"Recent Projects\")", StringComparison.Ordinal) && lw.Contains("OpenExisting()", StringComparison.Ordinal));

            // ---------------- 1. Start Station orchestration ----------------
            var plan = StartStation.Plan(m1);
            C("plan: resolves Logic/SAMPLE-101.s5l and Sim/SAMPLE-101.s5s on 127.0.0.1:44838 admin 17651",
                plan.LogicPath == r1.Logic && plan.SimPath == r1.Sim && plan.Endpoint == "127.0.0.1:44838" && plan.AdminPort == 17651);
            bool noLogic = false; try { StartStation.Plan(m2); } catch (InvalidOperationException ex) { noLogic = ex.Message.Contains(".s5l", StringComparison.Ordinal); }
            C("plan: a machine folder with no Logic/*.s5l is refused with a short reason", noLogic);
            var cache = Path.Combine(tmp, "cache", "studio500", "run");
            string Extract(string s5l) { Directory.CreateDirectory(cache); var p = Path.Combine(cache, "SAMPLE-101 STATION A.SLC"); File.WriteAllText(p, "slc " + s5l.Length); return p; }
            string SimFor(string s) => SimStationFiles.EmulatorSimPath(s, cache);
            var fresh = new FakeBackend();
            var res = StartStation.Run(plan, fresh, Extract, SimFor);
            var a = fresh.StartArgs ?? [];
            string A(string flag) { int i = a.ToList().IndexOf(flag); return i >= 0 && i + 1 < a.Count ? a[i + 1] : ""; }
            C("start: nothing on 17651 -> one emulator started, Ok, pid reported", res.Ok && !res.Reused && res.StartedPid == 4242 && fresh.Calls.Count(c => c == "start") == 1, res.Message);
            C("start: emulator args --port 44838 --admin-port 17651 --bind 127.0.0.1, --slc from the run cache, never 0.0.0.0 / 44819 / 17632",
                A("--port") == "44838" && A("--admin-port") == "17651" && A("--bind") == "127.0.0.1" && A("--slc").StartsWith(cache, StringComparison.Ordinal)
                && !a.Any(x => x is "0.0.0.0" or "44819" or "17632"), string.Join(" ", a));
            var posts = fresh.Calls.Where(c => c.StartsWith("POST ", StringComparison.Ordinal)).ToList();
            C("start: POST /sim/load (run cache copy), then /sim/run, then /mode RemoteRun, in that order",
                posts.Count == 3 && posts[0].StartsWith("POST /sim/load", StringComparison.Ordinal) && posts[1].StartsWith("POST /sim/run", StringComparison.Ordinal)
                && posts[2] == "POST /mode {\"mode\":\"RemoteRun\"}", string.Join(" | ", posts));
            C("start: /sim/load path is under the run cache, not the Projects folder",
                posts.Count > 0 && posts[0].Contains(cache.Replace("\\", "\\\\"), StringComparison.Ordinal) && !posts[0].Contains("Projects", StringComparison.Ordinal), posts.FirstOrDefault());
            var same = new FakeBackend { AdminUp = true, LoadedSha = EmulatorProgramLoad.FileSha256(Extract(plan.LogicPath)) };
            var resSame = StartStation.Run(plan, same, Extract, SimFor);
            C("reuse: an emulator already on 17651 with the same program is reused (no second process, no /program/load)",
                resSame.Ok && resSame.Reused && !same.Calls.Contains("start") && !same.Calls.Any(c => c.StartsWith("POST /program/load", StringComparison.Ordinal)), string.Join(" | ", same.Calls));
            var other = new FakeBackend { AdminUp = true, LoadedSha = "different" };
            var resOther = StartStation.Run(plan, other, Extract, SimFor);
            C("reuse: a running emulator with another program gets /program/load (no second process)",
                resOther.Ok && !other.Calls.Contains("start") && other.Calls.Any(c => c.StartsWith("POST /program/load", StringComparison.Ordinal)));
            var refuse = new FakeBackend { AdminUp = true, LoadedSha = "different", ProgramLoadOk = false };
            var resRefuse = StartStation.Run(plan, refuse, Extract, SimFor);
            C("reuse: a refused /program/load is reported cleanly and nothing is started or sent after it",
                !resRefuse.Ok && !refuse.Calls.Contains("start") && !refuse.Calls.Any(c => c.StartsWith("POST /sim", StringComparison.Ordinal) || c.StartsWith("POST /mode", StringComparison.Ordinal))
                && resRefuse.Message.Contains("already running", StringComparison.Ordinal), resRefuse.Message);
            var busy = new FakeBackend { EnipBusy = true };
            var resBusy = StartStation.Run(plan, busy, Extract, SimFor);
            C("start: 44838 busy with no admin API -> refused, no emulator started", !resBusy.Ok && !busy.Calls.Contains("start"), resBusy.Message);
            var planNoSim = plan with { SimPath = null };
            var nosim = new FakeBackend();
            var resNoSim = StartStation.Run(planNoSim, nosim, Extract, SimFor);
            C("start: no Sim/*.s5s -> no /sim/load, still RUN", resNoSim.Ok && !nosim.Calls.Any(c => c.StartsWith("POST /sim", StringComparison.Ordinal)) && nosim.Calls.Any(c => c.StartsWith("POST /mode", StringComparison.Ordinal)));
            var badSim = new FakeBackend { SimLoadOk = false };
            var resBad = StartStation.Run(plan, badSim, Extract, SimFor);
            C("start: a refused /sim/load is reported (not RUN), started pid still reported for cleanup", !resBad.Ok && resBad.StartedPid == 4242 && !badSim.Calls.Any(c => c.StartsWith("POST /mode", StringComparison.Ordinal)), resBad.Message);
            var neverUp = new FakeBackend { UpAfterStart = false };
            var resNever = StartStation.Run(plan, neverUp, Extract, SimFor, waitMs: 1000);
            C("start: an emulator that never answers is reported with its pid", !resNever.Ok && resNever.StartedPid == 4242);
            C("Logic wiring: Launcher Start Station opens Logic with --ladder <s5l> --online 127.0.0.1:44838",
                StartStation.LogicArgs(plan).SequenceEqual(new[] { "--ladder", plan.LogicPath, "--online", "127.0.0.1:44838" }));
            C("--online accepts loopback host:port only (192.0.2.250, 0.0.0.0 and 44819 refused)",
                StartStation.ParseOnlineTarget("127.0.0.1:44838") == ("127.0.0.1", 44838) && StartStation.ParseOnlineTarget("192.0.2.250:44818") is null
                && StartStation.ParseOnlineTarget("0.0.0.0:44838") is null && StartStation.ParseOnlineTarget("127.0.0.1:44819") is null && StartStation.ParseOnlineTarget(null) is null);
            var app = Src("Studio500.Desktop/App.cs"); var mw = Src("Studio500.Desktop/MainWindow.cs"); var ss = Src("Studio500.Desktop/MainWindow.StartStation.cs");
            C("Logic: App reads --online into MainWindow.StartupOnline and AutoGoOnline goes online there with no form (status bar)",
                app.Contains("StartStation.OnlineFlag", StringComparison.Ordinal) && app.Contains("MainWindow.StartupOnline = onlineAt", StringComparison.Ordinal)
                && mw.Contains("if (StartupOnline is { } at) { await GoOnlineQuiet(at.Host, at.Port", StringComparison.Ordinal));
            C("Logic: Comms > Start Station, Tools > Start Station and the command palette call StartStationFromLogic",
                mw.Contains("Item(StartStationText, () => _ = StartStationFromLogic())", StringComparison.Ordinal) && mw.Contains("Item(\"Start S_tation\", () => _ = StartStationFromLogic())", StringComparison.Ordinal)
                && mw.Contains("new(StartStationText, null, () => _ = StartStationFromLogic(), \"Tools\")", StringComparison.Ordinal));
            C("Logic: StartStationFromLogic runs StartStation.Run off the UI thread, then GoOnlineQuiet (status bar, no modal)",
                ss.Contains("await Task.Run(() => StartStation.Run(plan, backend))", StringComparison.Ordinal) && ss.Contains("await GoOnlineQuiet(plan.Host, plan.EnipPort, r.Message)", StringComparison.Ordinal)
                && !ss.Contains("MessageBox(", StringComparison.Ordinal) && !ss.Contains("Ui.Message(", StringComparison.Ordinal));
            var sl = Src("Studio500.Launcher/SuiteLaunch.cs");
            C("Launcher: StartStationFor runs StartStation.Run then StartApp(Logic, StartStation.LogicArgs) and the row button goes through RunAfterDialog (focus fix)",
                sl.Contains("var r = StartStation.Run(plan, backend);", StringComparison.Ordinal) && (sl.Contains("StartApp(app, StartStation.LogicArgs(plan))", StringComparison.Ordinal) || sl.Contains("StartChild(ChildPorts.Logic, app, StartStation.LogicArgs(plan))", StringComparison.Ordinal) /* */)
                && lw.Contains("await RunAfterDialog(() => SuiteLaunch.StartStationFor(r.MachineDir, out station))", StringComparison.Ordinal));
            var after = TreeHash(projects);
            C("no writes: the Projects tree is byte-identical after Scan, Plan and every Start Station run (run cache only)", before == after, before[..16] + " vs " + after[..16]);
        }
        finally { try { Directory.Delete(tmp, true); } catch { } }

        // ---------------- 3. trimmed confirmations ----------------
        PlcIdentityInfo Id(string host, int port, PlcTargetKind kind, uint? serial) => new(host, port, kind, "verify", DateTime.UtcNow, 1, 90, "1.1", serial, "1766-L32BWA", "1766-L32BWA", "A", "1", null);
        uint emu1 = BitConverter.ToUInt32(Encoding.ASCII.GetBytes("EMU1"));
        var emuId = Id("127.0.0.1", 44838, PlcTargetKind.Emulator, emu1);
        var realId = Id("192.0.2.250", 44818, PlcTargetKind.RealPlc, 0x12345678);
        C("policy: 127.0.0.1:44838 with the EMU1 identity is the local emulator; 192.0.2.250, an unread identity, a real identity on loopback and 44819 are not",
            ConfirmPolicy.IsLocalEmulator("127.0.0.1", 44838, emuId) && !ConfirmPolicy.IsLocalEmulator("192.0.2.250", 44818, realId)
            && !ConfirmPolicy.IsLocalEmulator("127.0.0.1", 44838, null) && !ConfirmPolicy.IsLocalEmulator("127.0.0.1", 44838, Id("127.0.0.1", 44838, PlcTargetKind.RealPlc, 0x1))
            && !ConfirmPolicy.IsLocalEmulator("127.0.0.1", 44819, emuId));
        C("policy: local emulator mode change, data write, sim load / run / unload and Operator Station skip the modal",
            ConfirmPolicy.TrimmedOnLocalEmulator.All(x => !ConfirmPolicy.NeedsConfirm(x, "127.0.0.1", 44838, emuId)), string.Join(",", ConfirmPolicy.TrimmedOnLocalEmulator));
        C("policy: Download, online edits, Clear Fault, Clear Processor Memory, forces, deletes and overwrites keep the modal even on the emulator",
            ConfirmPolicy.AlwaysConfirm.All(x => ConfirmPolicy.NeedsConfirm(x, "127.0.0.1", 44838, emuId)));
        C("policy: every action keeps the modal on a real PLC (192.0.2.250)",
            Enum.GetValues<ConfirmAction>().All(x => ConfirmPolicy.NeedsConfirm(x, "192.0.2.250", 44818, realId)));
        var ew = Src("Studio500.Desktop/EditorWrites.cs");
        C("Logic: Change mode and data writes use ConfirmPolicy and still call Confirm(...) when the target is not the local emulator",
            ew.Contains("ConfirmPolicy.NeedsConfirm(ConfirmAction.ModeChange", StringComparison.Ordinal) && ew.Contains("ConfirmPolicy.NeedsConfirm(ConfirmAction.DataWrite", StringComparison.Ordinal)
            && ew.Contains("if (!local && !await Confirm(owner, \"Change mode\"", StringComparison.Ordinal) && ew.Contains("if (!local && !await Confirm(owner, \"Data write\"", StringComparison.Ordinal));
        C("Logic: Download, Clear Processor Memory and forces keep their confirm prompts",
            ew.Contains("DownloadPrompts.DownloadConfirm(", StringComparison.Ordinal) && ew.Contains("ClearMemoryConfirmFor(prep), Ui.Icon.Warning, \"OK\", \"Cancel\"", StringComparison.Ordinal)
            && ew.Contains("Force {addr} ON in the processor?", StringComparison.Ordinal)
            && ew.Contains("ForceTable.RemoveAllConfirm, Ui.Icon.Warning, \"Yes\", \"No\") != \"Yes\"", StringComparison.Ordinal)
            && ew.Contains("ForceTable.RemoveAllConfirm", StringComparison.Ordinal));
        C("Logic: Delete rung and driver / station deletes keep their confirm prompts",
            Src("Studio500.Desktop/MainWindow.RungMenu.cs").Contains("Ui.Ask(this, \"Delete rung\"", StringComparison.Ordinal)
            && Src("Studio500.Desktop/ConfigureDriversWindow.cs").Contains("Ui.Ask(this, \"Delete driver\"", StringComparison.Ordinal)
            && Src("Studio500.Desktop/ConfigureDriversWindow.cs").Contains("Ui.Ask(this, \"Delete station\"", StringComparison.Ordinal));
        var st = Src("Studio500.Desktop/MainWindow.StepThrough.cs");
        C("Logic: emulator admin mode change (Program / Run) reports in the status bar, a modal only on failure",
            st.Contains("if (r.Ok) _status.Text = \"Emulator mode: \"", StringComparison.Ordinal));
        C("Logic: Toggle Bit real-I/O warning is skipped only on the local emulator",
            Src("Studio500.Desktop/DataWindows.cs").Contains("DataTableToggle.IsIo(f) && LocalEmulator?.Invoke() != true", StringComparison.Ordinal));
        C("Machine Sim / Operator Station: no confirmation modal on sim load, run, pause, unload or opening Operator Station",
            !Src("Studio500.Desktop/MachineSimWindow.cs").Contains("Ui.Ask(", StringComparison.Ordinal) && !Src("Studio500.Desktop/OperatorStationWindow.cs").Contains("Ui.Ask(", StringComparison.Ordinal)
            && !Src("Studio500.Desktop/MachineSimWindow.cs").Contains("IconAsk(", StringComparison.Ordinal) && !Src("Studio500.Desktop/OperatorStationWindow.cs").Contains("IconAsk(", StringComparison.Ordinal));

        // ---------------- 4. no editor-side login ----------------
        var ws = LoginSession.Workstation(Path.Combine(Path.GetTempPath(), "no-users.json"));
        C("login: the editor session is the OS user with Engineer + Operator, no prompt (LoginSession.Workstation)",
            ws.IsWorkstation && ws.IsLoggedIn && ws.CanOnlineEdit && ws.CanChange && ws.UserName == LoginSession.WorkstationUser());
        C("login: Logic builds its session with LoginSession.Workstation", ew.Contains("Login = LoginSession.Workstation(", StringComparison.Ordinal));
        var desktop = Path.Combine(root, "src", "Studio500.Desktop");
        var editorFiles = Directory.Exists(desktop) ? Directory.GetFiles(desktop, "*.cs")
            .Where(f => Path.GetFileName(f) is not ("UsersWindows.cs" or "IoSimWindow.cs" or "DarkCapture.cs" or "AdminSettingsWindow.cs" or "PlcListWindow.cs")).ToList() : [];
        var prompts = new[] { "ShowLogin(", "LoginAsync(", "\"_Log in...\"", "\"Log _out\"", "Manage users", "(Tools > Log in)", "needs an Engineer login", "Online edits need an Engineer login" };
        var hits = editorFiles.SelectMany(f => prompts.Where(p => File.ReadAllText(f).Contains(p, StringComparison.Ordinal)).Select(p => Path.GetFileName(f) + ": " + p)).ToList();
        C("login: no Log in / Log out / Manage users menu items, login prompts or Engineer-login gates in Logic and Machine Sim", editorFiles.Count > 20 && hits.Count == 0, string.Join("; ", hits));
        var mw2 = Src("Studio500.Desktop/MainWindow.cs");
        C("login: no Engineer-login gate before Download, Clear Fault, Clear Processor Memory, forces, rung edits or test modes",
            !ew.Contains("Login.CanOnlineEdit", StringComparison.Ordinal) && !mw2.Contains("_writes.Login.CanOnlineEdit", StringComparison.Ordinal) && !st.Contains("_writes.Login.CanOnlineEdit", StringComparison.Ordinal));
        C("login: status bar shows Online / Offline, no user or role badge", mw2.Contains("var s = _monitor.IsOnline ? \"Online\" : \"Offline\";", StringComparison.Ordinal) && !mw2.Contains("_writes.LoginLine", StringComparison.Ordinal));
        var launcherDir = Path.Combine(root, "src", "Studio500.Launcher");
        var launcherLogin = Directory.Exists(launcherDir) && Directory.GetFiles(launcherDir, "*.cs").Any(f => { var t = File.ReadAllText(f); return t.Contains("LoginSession", StringComparison.Ordinal) || t.Contains("Log in", StringComparison.Ordinal) || t.Contains("password", StringComparison.OrdinalIgnoreCase); });
        C("login: Launcher has no login (no LoginSession, Log in or password)", Directory.Exists(launcherDir) && !launcherLogin);
        var trayDir = Path.Combine(root, "src", "Studio500.Server.Tray");
        C("login: Server tray has no login prompt", Directory.Exists(trayDir) && !Directory.GetFiles(trayDir, "*.cs").Any(f => File.ReadAllText(f).Contains("Log in", StringComparison.Ordinal) || File.ReadAllText(f).Contains("LoginSession", StringComparison.Ordinal)));
        var emuUi = new[] { Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Bartlow", "Tools", "Studio500Emulator", "src", "Studio500Emulator.Ui"), VerifyPaths.Bench + "/emulator/src/Studio500Emulator.Ui" }.FirstOrDefault(Directory.Exists);
        if (emuUi is null) Info("- SKIP: emulator UI source not on this machine (login check)");
        else C("login: Emulator window has no login prompt", !Directory.GetFiles(emuUi, "*.cs").Any(f => { var t = File.ReadAllText(f); return t.Contains("Log in", StringComparison.Ordinal) || t.Contains("password", StringComparison.OrdinalIgnoreCase); }), emuUi);
        C("login: Admin Settings > Users (shop-floor accounts) opens with the workstation session, no sign-in prompt",
            Src("Studio500.Desktop/AdminSettingsWindow.cs").Contains("UsersWindows.ShowManageUsers(this, LoginSession.Workstation(", StringComparison.Ordinal));

        // ---------------- guards kept ----------------
        var roles = ws.Roles;
        C("guard: writable set kept with no login: T4:0.PRE and C5:0.PRE allowed on loopback; I, O, S and F refused",
            PlcWriteSwitch.CanSend("127.0.0.1", PlcWriteKind.DataWrite, roles, "T4:0.PRE", out _) && PlcWriteSwitch.CanSend("127.0.0.1", PlcWriteKind.DataWrite, roles, "C5:0.PRE", out _)
            && !PlcWriteSwitch.CanSend("127.0.0.1", PlcWriteKind.DataWrite, roles, "I:0/0", out _) && !PlcWriteSwitch.CanSend("127.0.0.1", PlcWriteKind.DataWrite, roles, "O:0/0", out _)
            && !PlcWriteSwitch.CanSend("127.0.0.1", PlcWriteKind.DataWrite, roles, "S:1/5", out _) && !PlcWriteSwitch.CanSend("127.0.0.1", PlcWriteKind.DataWrite, roles, "F8:0", out _)
            && !PlcWriteSwitch.CanSend("127.0.0.1", PlcWriteKind.DataWrite, roles, "N7:0", out _));
        C("guard: writes to any host other than the allowlisted bench IPs or loopback are still refused", !PlcWriteSwitch.CanSend("192.0.2.70", PlcWriteKind.DataWrite, roles, "T4:0.PRE", out _) && !PlcWriteSwitch.CanSend("192.0.2.71", PlcWriteKind.DataWrite, roles, "T4:0.PRE", out _));
        C("guard: a PLC address that is not on the configured write allowlist (shipped empty) is refused",
            !PlcWriteSwitch.CanSend("192.0.2.251", PlcWriteKind.DataWrite, roles, "T4:0.PRE", out _)
            && !PlcWriteSwitch.IsBench("192.0.2.251") && !PlcWriteSwitch.IsBenchProven("192.0.2.251"));
        C("guard: Clear Fault stays closed by the writable set; forces open to the bench PLC since Logic 1.11.1 ", PlcWriteSwitch.CanSend("127.0.0.1", PlcWriteKind.Forces, roles, null, out _) && !PlcWriteSwitch.CanSend("127.0.0.1", PlcWriteKind.ClearFault, roles, null, out _));
        C("guard: the core write switch still needs roles (the OPC UA server path is unchanged)", !PlcWriteSwitch.CanSend("127.0.0.1", PlcWriteKind.DataWrite, null, "T4:0.PRE", out _));
        var prev = WriteCommandLog.Current;
        var logDir = Path.Combine(Path.GetTempPath(), "studio500-ux-verify-log-" + Guid.NewGuid().ToString("N")[..8]);
        try
        {
            WriteCommandLog.Configure(logDir, true, 100000, 2);
            WriteCommandLog.Write("127.0.0.1", "verify", "T4:0.PRE = 5", new byte[] { 0xAA });
            var line = File.Exists(WriteCommandLog.Current.Path) ? File.ReadAllText(WriteCommandLog.Current.Path) : "";
            C("write log: each line records user=<OS user> (Environment.UserName) with no login", line.Contains(" user=" + WriteCommandLog.User, StringComparison.Ordinal) && WriteCommandLog.User.Length > 0, line.Trim());
        }
        finally
        {
            WriteCommandLog.Configure(Path.GetDirectoryName(prev.Path), prev.Enabled, prev.MaxBytes, prev.MaxFiles);
            try { Directory.Delete(logDir, true); } catch { }
        }
    }
}
