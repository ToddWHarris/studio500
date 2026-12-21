// Copyright (c) Bartlow Enterprises. All rights reserved.
// Logic 1.7.7 / Launcher 1.1.10 / Server 1.0.4 / Emulator 1.1.5:
//  1. The 2x2 green running-status indicator (Logic EditorChrome glyph) shared by Logic, Machine Sim, Operator Station,
//     Emulator, Launcher tiles and the Server tray status window.
//  2. Launcher View launches: .s5v always --design, .s5r never --design, the View tile opens the Designer with no project.
//  3. L3: Cross Reference double-click / Go to Rung jumps, then folds into a docked "Cross Reference: ADDR (N)" tab.
//  4. L5: a .s5s keeps the station A Operator Station to the 4 operator inputs.
// Offline only; no network use.
using Studio500.Core.Studio;
using Studio500.Sim;
using Studio500.IO;

namespace Studio500.Ladder.Verify;

static class StatusIndicatorChecks
{
    public static void Run(Action<string, bool, string?> C3, Action<string> Info, string? repoRoot)
    {
        void C(string l, bool c, string? d = "") => C3(l, c, d);
        var root = repoRoot ?? "";
        string Src(string rel) { var p = Path.Combine(root, "src", rel); return File.Exists(p) ? File.ReadAllText(p) : ""; }
        Info("Logic 1.7.7 / Launcher 1.1.10 / Server 1.0.4 / Emulator 1.1.5: running indicator, View launch, Cross Reference tab, station A sim");

        // ---------------- versions ----------------
        C("1.7.7+: LogicRevision.Version is 1.7.7 or later (now 1.8.0)", PunchListChecks.VersionAtLeast(Src("Studio500.Desktop/LogicRevision.cs"), "1.8.0"));
        C("1.1.10+: LauncherRevision.Version is 1.1.10 or later (now 1.2.0)", PunchListChecks.VersionAtLeast(Src("Studio500.Launcher/LauncherRevision.cs"), "1.2.0"));
        C("Server 1.0.4+: ServerRevision.Version is 1.0.4 or later (now 1.1.0)", PunchListChecks.VersionAtLeast(Src("Studio500.Server/ServerRevision.cs"), "1.1.0"));
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        string? EmuFile(string rel) => new[]
        {
            Path.Combine(home, "Bartlow", "Tools", "Studio500Emulator", rel),
            Path.Combine(VerifyPaths.Bench + "/emulator", rel),
        }.FirstOrDefault(File.Exists);
        var emuRev = EmuFile("src/Studio500Emulator/EmulatorRevision.cs");
        if (emuRev is null) Info("- SKIP: EmulatorRevision.cs not found on this machine (Emulator 1.1.5)");
        else C("Emulator 1.1.5+ (EmulatorRevision.Version, now 1.2.0)", PunchListChecks.VersionAtLeast(File.ReadAllText(emuRev), "1.2.0"), emuRev);

        // ---------------- 1. indicator model: exact Logic glyph ----------------
        var d = RunningStatusIndicator.Default;
        C("geometry default: 28x28, margin 1.5, corner radius 3 -> 11x11 squares with a 3 px gap",
            d.Size == 28 && d.Margin == 1.5 && d.CornerRadius == 3 && d.Square == 11 && d.Gap == 3);
        var cpt = RunningStatusIndicator.Compact; var med = RunningStatusIndicator.Medium;
        C("geometry compact 20x20 margin 1 radius 2; medium 24x24 margin 1.25 radius 2.5",
            cpt.Size == 20 && cpt.Margin == 1 && cpt.CornerRadius == 2 && med.Size == 24 && med.Margin == 1.25 && med.CornerRadius == 2.5);
        C("colors: EmeraldBright #2ECC71, Emerald #1F8A4C, fault gray #8A94A1",
            RunningStatusIndicator.EmeraldBrightHex == "#2ECC71" && RunningStatusIndicator.EmeraldHex == "#1F8A4C" && RunningStatusIndicator.FaultGrayHex == "#8A94A1");
        C("timing: 250 ms per step, 0 -> 1 -> 2 -> 3 -> 0",
            RunningStatusIndicator.StepMs == 250 && RunningStatusIndicator.Next(0) == 1 && RunningStatusIndicator.Next(1) == 2 && RunningStatusIndicator.Next(2) == 3 && RunningStatusIndicator.Next(3) == 0);
        bool runOk = true; var runDetail = new System.Text.StringBuilder();
        for (int step = 0; step < 8; step++)
            for (int i = 0; i < 4; i++)
            {
                var c = RunningStatusIndicator.Cell(RunState.Running, step, i);
                bool lit = i == step % 4;
                bool ok = c.Opacity == 1.0 && (lit ? (c.A, c.R, c.G, c.B) == (255, 46, 204, 113) : (c.A, c.R, c.G, c.B) == (110, 31, 138, 76));
                if (!ok) { runOk = false; runDetail.Append($"step {step} cell {i} {c.Hex} {c.Opacity}; "); }
            }
        C("running: opacity 1.0; cell step % 4 is #2ECC71, the other three ARGB(110, 31, 138, 76), steps 0..7", runOk, runDetail.ToString());
        var stop = RunningStatusIndicator.Frame(RunState.Stopped, 2);
        C("stopped / paused / offline: opacity 0.55, diagonal checkerboard #2ECC71, ARGB(178,31,138,76), ARGB(140,31,138,76), #2ECC71 (static)",
            stop.All(c => c.Opacity == 0.55)
            && (stop[0].A, stop[0].R, stop[0].G, stop[0].B) == (255, 46, 204, 113) && (stop[1].A, stop[1].R, stop[1].G, stop[1].B) == (178, 31, 138, 76)
            && (stop[2].A, stop[2].R, stop[2].G, stop[2].B) == (140, 31, 138, 76) && (stop[3].A, stop[3].R, stop[3].G, stop[3].B) == (255, 46, 204, 113)
            && RunningStatusIndicator.Frame(RunState.Stopped, 0).SequenceEqual(RunningStatusIndicator.Frame(RunState.Stopped, 3)),
            string.Join(" ", stop.Select(c => c.Hex + "@" + c.Opacity)));
        var fault = RunningStatusIndicator.Frame(RunState.Fault, 1);
        C("fault / comms lost: opacity 1.0, all four #8A94A1", fault.All(c => c.Hex == "#8A94A1" && c.Opacity == 1.0));
        C("Logic state rule: offline dim, online + good poll + RUN running, online PROG dim, online + no reply fault",
            RunningStatusIndicator.ForLogic(false, true, 6) == RunState.Stopped && RunningStatusIndicator.ForLogic(true, true, 6) == RunState.Running
            && RunningStatusIndicator.ForLogic(true, true, 1) == RunState.Stopped && RunningStatusIndicator.ForLogic(true, false, 6) == RunState.Fault
            && RunningStatusIndicator.ActiveCell(RunState.Running, 5) == CommsIndicator.ActiveCell(true, true, 5));
        C("Emulator state rule: RUN animates, PROG / stopped dim, major fault gray",
            RunningStatusIndicator.ForEmulator(true, false) == RunState.Running && RunningStatusIndicator.ForEmulator(false, false) == RunState.Stopped && RunningStatusIndicator.ForEmulator(true, true) == RunState.Fault);
        C("Machine Sim state rule: running animates; paused / loaded / unloaded / no emulator dim; faulted or comms lost after a connection gray",
            RunningStatusIndicator.ForSim("running", true, false) == RunState.Running && RunningStatusIndicator.ForSim("paused", true, true) == RunState.Stopped
            && RunningStatusIndicator.ForSim("loaded", true, true) == RunState.Stopped && RunningStatusIndicator.ForSim(null, false, false) == RunState.Stopped
            && RunningStatusIndicator.ForSim("faulted", true, true) == RunState.Fault && RunningStatusIndicator.ForSim(null, false, true) == RunState.Fault);
        C("Server / Launcher state rule: running animates, not running dim, a fault/error status gray",
            RunningStatusIndicator.ForService(true) == RunState.Running && RunningStatusIndicator.ForService(false) == RunState.Stopped && RunningStatusIndicator.ForService(true, "Fault: PLC unreachable") == RunState.Fault);
        var cmds = new (int, string)[]
        {
            (10, "dotnet /home/user/Bartlow/Studio500/src/Studio500.Desktop/bin/Release/net10.0/Studio500.Desktop.dll --ladder x.s5l"),
            (11, "dotnet Studio500.Desktop.dll --admin"),
            (18, "dotnet Studio500.Desktop.dll --io-sim"),
            (19, "dotnet Studio500.Desktop.dll --setup"),
            (12, "dotnet Studio500.Desktop.dll --machine-sim --admin-port 17651"),
            (13, "dotnet Studio500.Server.dll --target emulator"),
            (14, "/home/user/Bartlow/Tools/Studio500Emulator/publish-linux/Studio500Emulator.Ui --port 44838"),
            (15, "dotnet /home/user/Bartlow/View/app/Studio500.Hmi.App.dll --design --window"),
            (16, "dotnet Studio500.Launcher.dll"),
            (17, "dotnet Studio500.Server.dll --set-user demo"),
        };
        var running = SuiteModules.Running(cmds, 16);
        C("Launcher tiles: process classification Logic / Admin Settings / Machine Sim / Server / Emulator / View (Launcher and --set-user ignored)",
            running.SetEquals(new[] { SuiteModule.Logic, SuiteModule.Admin, SuiteModule.MachineSim, SuiteModule.Server, SuiteModule.Emulator, SuiteModule.View })
            && SuiteModules.Classify("dotnet Studio500.Server.dll --set-user demo") == SuiteModule.None && SuiteModules.Classify("dotnet Studio500.Launcher.dll") == SuiteModule.None
            && SuiteModules.Running(Array.Empty<(int, string)>(), 1).Count == 0, string.Join(",", running));

        // ---------------- 1. wiring in every module ----------------
        var badge = Src("Studio500.Desktop/RunningStatusBadge.cs");
        C("shared control RunningStatusBadge: 2x2 Grid of Borders from RunningStatusIndicator.Cell, 250 ms DispatcherTimer only while Running and attached, stopped on detach",
            badge.Contains("class RunningStatusBadge : Grid", StringComparison.Ordinal) && badge.Contains("RunningStatusIndicator.Cell(State, Step, i)", StringComparison.Ordinal)
            && badge.Contains("TimeSpan.FromMilliseconds(RunningStatusIndicator.StepMs)", StringComparison.Ordinal)
            && badge.Contains("OnDetachedFromVisualTree", StringComparison.Ordinal) && badge.Contains("StopTimer();\n        base.OnDetachedFromVisualTree", StringComparison.Ordinal));
        var chrome = Src("Studio500.Desktop/EditorChrome.cs");
        C("Logic: the editor glyph is the shared badge (28x28) and SetComms drives it from ForLogic + poll count",
            chrome.Contains("new RunningStatusBadge(Studio500.Core.Studio.RunningStatusIndicator.Default)", StringComparison.Ordinal)
            && chrome.Contains("_badge.Show(Studio500.Core.Studio.RunningStatusIndicator.ForLogic(online, lastPollOk, modeCode), polls);", StringComparison.Ordinal)
            && !chrome.Contains("_badgeCells", StringComparison.Ordinal));
        var ms = Src("Studio500.Desktop/MachineSimWindow.cs");
        C("Machine Sim: header badge polls GET /sim/status on 127.0.0.1 once a second, starts on Opened, stops on Closing (no leaked timer), never 17632",
            ms.Contains("SimRunBadge", StringComparison.Ordinal) && ms.Contains("Opened += (_, _) => StartSimRunPoll();", StringComparison.Ordinal)
            && ms.Contains("Closed += (_, _) => { StopSimRunPoll(); _runState.Stop();", StringComparison.Ordinal) && ms.Contains("RunningStatusIndicator.ForSim(simState, reachable, _simRunWasConnected)", StringComparison.Ordinal)
            && ms.Contains("port == EmulatorTestModeAdapter.ForbiddenAdminPort", StringComparison.Ordinal) && ms.Contains("top.Children.Add(runRow)", StringComparison.Ordinal));
        var os = Src("Studio500.Desktop/OperatorStationWindow.cs");
        C("Operator Station: the same badge in its toolbar, driven by the 250 ms /sim/status poll (ForSim), stopped with the window timer",
            os.Contains("public RunningStatusBadge RunBadge", StringComparison.Ordinal) && os.Contains("bar.Children.Insert(0, RunBadge);", StringComparison.Ordinal)
            && os.Contains("RunBadge.SetState(Studio500.Core.Studio.RunningStatusIndicator.ForSim(st?.State, st is not null, _everConnected));", StringComparison.Ordinal));
        var emuWin = EmuFile("src/Studio500Emulator.Ui/StatusWindow.cs");
        var emuProj = EmuFile("src/Studio500Emulator.Ui/Studio500Emulator.Ui.csproj");
        if (emuWin is null || emuProj is null) Info("- SKIP: Emulator UI sources not found on this machine");
        else
        {
            var ew = File.ReadAllText(emuWin); var ep = File.ReadAllText(emuProj);
            C("Emulator window: the shared badge in the header, ForEmulator(RunEnabled, MajorFault) each refresh; csproj links Studio500.Desktop/RunningStatusBadge.cs",
                ew.Contains("public RunningStatusBadge RunBadge", StringComparison.Ordinal) && ew.Contains("header.Children.Add(RunBadge);", StringComparison.Ordinal)
                && ew.Contains("RunBadge.SetState(RunningStatusIndicator.ForEmulator(s.RunEnabled, s.MajorFault));", StringComparison.Ordinal)
                && ep.Contains("Studio500.Desktop/RunningStatusBadge.cs", StringComparison.Ordinal) && System.Text.RegularExpressions.Regex.IsMatch(ep, "<Version>1\\.([2-9]|[1-9][0-9])\\.[0-9]+</Version>"));
        }
        var lw = Src("Studio500.Launcher/LauncherWindow.cs");
        var lproj = Src("Studio500.Launcher/Studio500.Launcher.csproj");
        C("Launcher: a compact 20x20 badge on the Logic, Server, Emulator, Machine Sim and View tiles; /proc scan every 1.5 s off the UI thread; stopped on Closed",
            lproj.Contains("RunningStatusBadge.cs", StringComparison.Ordinal) && lw.Contains("new RunningStatusBadge(RunningStatusIndicator.Compact)", StringComparison.Ordinal)
            && new[] { "SuiteModule.Logic)", "SuiteModule.Server)", "SuiteModule.Emulator)", "SuiteModule.MachineSim)", "module: SuiteModule.View)" }.All(t => lw.Contains(t, StringComparison.Ordinal))
            && lw.Contains("Closed += (_, _) => StopStatusPoll();", StringComparison.Ordinal) && lw.Contains("await Task.Run(() => { try { return SuiteLaunch.RunningModules(); }", StringComparison.Ordinal));
        var tray = Src("Studio500.Server.Tray/App.cs");
        var statusWin = Src("Studio500.Server.Tray/ServerStatusWindow.cs");
        C("Server: status window uses the shared badge (ForService on live listener state); csproj links the badge; tray menu still has Server status",
            Src("Studio500.Server.Tray/Studio500.Server.Tray.csproj").Contains("RunningStatusBadge.cs", StringComparison.Ordinal)
            && tray.Contains("new NativeMenuItem(\"Server status\")", StringComparison.Ordinal)
            && statusWin.Contains("RunningStatusIndicator.ForService(running, status)", StringComparison.Ordinal)
            && statusWin.Contains("new RunningStatusBadge(RunningStatusIndicator.Default)", StringComparison.Ordinal));

        // ---------------- 2. Launcher View launch contract ----------------
        var tmp = Path.Combine(Path.GetTempPath(), "studio500-verify-viewargs-" + Environment.ProcessId);
        try
        {
            Directory.CreateDirectory(tmp);
            var s5v = Path.Combine(tmp, "SAMPLE-101.s5v"); File.WriteAllBytes(s5v, new byte[] { 1 });
            var s5r = Path.Combine(tmp, "SAMPLE-101.s5r"); File.WriteAllBytes(s5r, new byte[] { 1 });
            var vOff = HmiLaunch.ViewArgumentsForFile(s5v, null);
            var vLive = HmiLaunch.ViewArgumentsForFile(s5v, 44838);
            var rOff = HmiLaunch.ViewArgumentsForFile(s5r, null);
            var rLive = HmiLaunch.ViewArgumentsForFile(s5r, 44838);
            C(".s5v offline: --design --window --project <path> (Designer)", vOff.SequenceEqual(new[] { "--design", "--window", "--project", Path.GetFullPath(s5v) }), string.Join(" ", vOff));
            C(".s5v with a running emulator: --design --window --endpoint 127.0.0.1:44838 --project <path> (always --design)",
                vLive.SequenceEqual(new[] { "--design", "--window", "--endpoint", "127.0.0.1:44838", "--project", Path.GetFullPath(s5v) }), string.Join(" ", vLive));
            C(".s5r offline: --window --project <path>, never --design (View Runtime panel)", rOff.SequenceEqual(new[] { "--window", "--project", Path.GetFullPath(s5r) }), string.Join(" ", rOff));
            C(".s5r with a running emulator: --endpoint 127.0.0.1:44838 --window --project <path>, never --design",
                rLive.SequenceEqual(new[] { "--endpoint", "127.0.0.1:44838", "--window", "--project", Path.GetFullPath(s5r) }), string.Join(" ", rLive));
            C("StartHmiProject builds the same arguments (BuildArgumentsForProject live, BuildOfflineArgumentsForProject offline)",
                HmiLaunch.BuildArgumentsForProject(s5v, 44838).SequenceEqual(vLive) && HmiLaunch.BuildOfflineArgumentsForProject(s5r).SequenceEqual(rOff));
        }
        finally { try { Directory.Delete(tmp, true); } catch { } }
        var dOff = HmiLaunch.BuildDesignerArguments(null); var dLive = HmiLaunch.BuildDesignerArguments(44838);
        C("View tile: --design --window, no --project; with a running emulator --endpoint 127.0.0.1:44838 added",
            dOff.SequenceEqual(new[] { "--design", "--window" }) && dLive.SequenceEqual(new[] { "--design", "--window", "--endpoint", "127.0.0.1:44838" }) && !dLive.Contains("--project"));
        C("Recent Projects lists .s5r as a View file (RecentStore native kind View)",
            RecentStore.IsNativeProject("x/SAMPLE-101.s5r") && RecentStore.NativeKind("x/SAMPLE-101.s5r") == RecentKind.View && RecentStore.NativeKind("x/SAMPLE-101.s5v") == RecentKind.View);
        var sl = Src("Studio500.Launcher/SuiteLaunch.cs");
        C("View tile calls SuiteLaunch.StartViewDesigner (BuildDesignerArguments), not the project chooser",
            lw.Contains("() => _ = OpenViewDesigner(), tip: tip, module: SuiteModule.View)", StringComparison.Ordinal) && lw.Contains("await RunAfterDialog(() => SuiteLaunch.StartViewDesigner());", StringComparison.Ordinal)
            && sl.Contains("var args = HmiLaunch.BuildDesignerArguments(mode == HmiLaunch.ViewLaunchMode.Live ? port : null);", StringComparison.Ordinal));
        C("Recent Projects and Open > Existing Project route .s5v and .s5r through OpenPath -> StartHmiProject (args by extension); .s5r is no longer refused",
            lw.Contains("HmiLaunch.IsViewSource(path) || HmiLaunch.IsViewRuntime(path)", StringComparison.Ordinal) && lw.Contains("_ = RunAfterDialog(() => SuiteLaunch.StartHmiProject(path));", StringComparison.Ordinal)
            && lw.Contains("Extensions = new[] { \".s5l\", \".s5s\", \".s5v\", \".s5r\" }", StringComparison.Ordinal) && !lw.Contains("HelpDialog.Alert(this, \"View runtime\", HmiLaunch.RuntimeNotEditableMessage)", StringComparison.Ordinal)
            && lw.Contains("OpenPath(it.Path, it.Kind)", StringComparison.Ordinal));
        C("New Project > View and Open > View Project open the chosen .s5v through StartHmiProject (so --design)",
            lw.Contains("async Task NewViewProject()", StringComparison.Ordinal) && lw.Contains("Line(\"View Project\"", StringComparison.Ordinal)
            && lw.Split("await RunAfterDialog(() => SuiteLaunch.StartHmiProject(path));").Length - 1 >= 2);

        // ---------------- 3. L3 Cross Reference folds into a docked tab ----------------
        C("L3: docked tab label is \"Cross Reference: ADDR (N)\"", CrossReference.DockedTabText("B3:0/15", 4) == "Cross Reference: B3:0/15 (4)");
        var xw = Src("Studio500.Desktop/CrossReferenceWindow.cs");
        var xm = Src("Studio500.Desktop/MainWindow.Xref.cs");
        C("L3: a click selects a row; double-click, Go to Rung (button, right-click) and Enter go to the rung and fold the window",
            xw.Contains("row.DoubleTapped += (_, e) => { GoTo(index); e.Handled = true; };", StringComparison.Ordinal) && xw.Contains("go.Click += (_, _) => GoTo(index);", StringComparison.Ordinal)
            && xw.Contains("_goBtn.Click += (_, _) => { if (_selected >= 0) GoTo(_selected); };", StringComparison.Ordinal)
            && xw.Contains("            Select(index);\n        };", StringComparison.Ordinal) && xw.Contains("CollapseRequested?.Invoke(this);", StringComparison.Ordinal));
        C("L3: Refresh and Close stay; Close closes the window", xw.Contains("Content = \"Refresh\"", StringComparison.Ordinal) && xw.Contains("close.Click += (_, _) => Close();", StringComparison.Ordinal)
            && xw.Contains("Children = { _goBtn, refresh, close }", StringComparison.Ordinal));
        C("L3: Logic hides the window and adds the status bar tab; the tab restores it; Close removes the tab; folded windows still close with Logic",
            xm.Contains("w.CollapseRequested += CollapseXref;", StringComparison.Ordinal) && xm.Contains("w.Hide();", StringComparison.Ordinal)
            && xm.Contains("_statusBar.AddDockTab(w.DockedTabText, CrossReference.DockedTabTip, () => RestoreXref(w))", StringComparison.Ordinal)
            && xm.Contains("w.Closed += (_, _) => { if (_xrefTabs.Remove(made, out var t2)) _statusBar.RemoveDockTab(t2); };", StringComparison.Ordinal)
            && Src("Studio500.Desktop/MainWindow.Shell.cs").Contains("c is not CrossReferenceWindow { IsCollapsed: true }", StringComparison.Ordinal));

        // ---------------- 4. L5: .s5s keeps the 4 operator inputs ----------------
        var sample = Path.Combine(root, "samples", "SAMPLE-101", "SAMPLE-101.sim.json");
        if (!File.Exists(sample)) Info("- SKIP: samples/SAMPLE-101/SAMPLE-101.sim.json not found");
        else
        {
            var t5 = Path.Combine(Path.GetTempPath(), "studio500-verify-l5-" + Environment.ProcessId);
            try
            {
                Directory.CreateDirectory(Path.Combine(t5, "Sim"));
                var s5s = Path.Combine(t5, "Sim", "SAMPLE-101.s5s");
                S5Bin.Write(s5s, S5Kind.Sim, new[] { ("sim.json", File.ReadAllBytes(sample)) });
                var doc = SimJson.Load(s5s, out var errs);
                var inputs = doc?.OperatorStation?.Items.Where(i => i.Kind != "pilot").ToList() ?? new();
                string Lbl(int i) => i < inputs.Count ? inputs[i].Label ?? "" : "";
                C("L5: SAMPLE-101.s5s (S5BIN) loads the Operator Station with exactly 4 operator inputs: E-STOP I:0/0, START_SIGNAL I:0/1, FIXTURE SELECT selector (I:0/15 + I:0.1/0), KEY_RESET I:0.1/1",
                    doc is not null && errs.Count == 0 && inputs.Count == 4
                    && inputs[0].Kind == "estop" && Lbl(0).Contains("I:0/0", StringComparison.Ordinal)
                    && Lbl(1).StartsWith("START_SIGNAL", StringComparison.Ordinal) && inputs[2].Kind == "selector" && Lbl(2).StartsWith("FIXTURE SELECT", StringComparison.Ordinal)
                    && Lbl(3).StartsWith("KEY_RESET", StringComparison.Ordinal),
                    string.Join(" | ", inputs.Select(i => i.Kind + ":" + i.Label)));
                var sel = doc?.Devices.OfType<SelectorDevice>().FirstOrDefault();
                C("L5: FIXTURE SELECT is one 4-position selector device", sel is not null && sel.Positions.Count == 4, sel is null ? "none" : sel.Positions.Count.ToString());
                C("L5: the .s5s sim.json entry is byte-identical to the sample (no conversion drift)", S5Bin.Read(s5s, S5Kind.Sim).Get("sim.json")!.AsSpan().SequenceEqual(File.ReadAllBytes(sample)));
            }
            finally { try { Directory.Delete(t5, true); } catch { } }
        }

        var newFiles = new[] { "Studio500.Core/Studio/RunningStatusIndicator.cs", "Studio500.Desktop/RunningStatusBadge.cs", "Studio500.Ladder.Verify/StatusIndicatorChecks.cs", "Studio500.Desktop/CrossReferenceWindow.cs", "Studio500.Desktop/MainWindow.Xref.cs" };
        C("no em dash in the new sources", newFiles.All(f => !Src(f).Contains('\u2014')), string.Join(",", newFiles.Where(f => Src(f).Contains('\u2014'))));
    }
}
