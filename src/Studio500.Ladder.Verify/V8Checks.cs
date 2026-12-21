// Copyright (c) Bartlow Enterprises. All rights reserved.
// Logic 1.7.11 / Emulator 1.1.6: L3a ladder arrow keys and Cross Reference element focus,
// L5b momentary Minimum Hold Time and a station START_SIGNAL momentary, I1 Run sim / Stop sim toggle, Emulator
// loaded program display. Rules and source checks; offline, temp only.
using Studio500.Core.Studio;
using Studio500.Desktop;
using Studio500.Sim;
using Studio500.IO;

namespace Studio500.Ladder.Verify;

static class V8Checks
{
    public static void Run(Action<string, bool, string?> C3, Action<string> Info, string? repoRoot)
    {
        void C(string l, bool c, string? d = "") => C3(l, c, d);
        var root = repoRoot ?? "";
        string Src(string rel) { var p = Path.Combine(root, "src", rel); return File.Exists(p) ? File.ReadAllText(p) : ""; }
        Info("Logic 1.7.11 / Emulator 1.1.6 ");
        C("1.8.0: LogicRevision.Version is 1.8.0", PunchListChecks.VersionAtLeast(Src("Studio500.Desktop/LogicRevision.cs"), "1.8.0"));

        // ---- L3a ----
        C("L3a: Up / Down step one rung, clamp at the ends; no selection: Down = first rung, Up = last",
            MainWindow.NextRung(3, 10, 1) == 4 && MainWindow.NextRung(3, 10, -1) == 2 && MainWindow.NextRung(9, 10, 1) == 9 && MainWindow.NextRung(0, 10, -1) == 0
            && MainWindow.NextRung(-1, 10, 1) == 0 && MainWindow.NextRung(-1, 10, -1) == 9 && MainWindow.NextRung(-1, 0, 1) == -1);
        var mw = Src("Studio500.Desktop/MainWindow.cs");
        C("L3a: the arrow handler runs only while the ladder view / scroller has focus (not a text box, combo, list, tree, dialog or search bar)",
            mw.Contains("AddHandler(KeyDownEvent, OnLadderArrowKey, Avalonia.Interactivity.RoutingStrategies.Tunnel);", StringComparison.Ordinal)
            && mw.Contains("if (ReferenceEquals(f, _view) || ReferenceEquals(f, _scroll) || ReferenceEquals(f, this)) return true;\n        return false;", StringComparison.Ordinal)
            && mw.Contains("e.KeyModifiers != KeyModifiers.None", StringComparison.Ordinal) && mw.Contains("if (!RungInView(next)) ScrollToRung(next);", StringComparison.Ordinal));
        var p = XrefLauncherChecks.Synthetic();
        var hits = CrossReference.Find(p, "B3:0/15").Exact.Concat(CrossReference.Find(p, "T4:0").Exact).ToList();
        bool same = hits.Count > 0 && hits.All(h => CrossReference.JumpIndex(p.FindFile(h.File)!.Rungs[h.Rung], h.Instruction, h.Mnemonic, h.Address) == h.Instruction);
        bool fixedUp = hits.All(h =>
        {
            var rung = p.FindFile(h.File)!.Rungs[h.Rung];
            int i = CrossReference.JumpIndex(rung, h.Instruction + 50, h.Mnemonic, h.Address);
            var ins = ProgramVerifier.Walk(rung.Elements).Select(x => x.Ins).ElementAtOrDefault(i);
            return ins is not null && ins.Mnemonic == h.Mnemonic && ins.Operands.SelectMany(CrossReference.Uses).Any(o => string.Equals(o.Text(), h.Address, StringComparison.OrdinalIgnoreCase));
        });
        C("L3a: a Cross Reference jump lands on the hit's own instruction (address + mnemonic); a stale index is resolved to the matching instruction",
            same && fixedUp, hits.Count + " hits");
        var xr = Src("Studio500.Desktop/MainWindow.Xref.cs");
        C("L3a: Go to Rung / double-click selects that instruction, scrolls it into view both ways and focuses the ladder",
            xr.Contains("JumpToRung(h.File, h.Rung, h.Instruction, h.Address, h.Mnemonic)", StringComparison.Ordinal)
            && xr.Contains("CrossReference.JumpIndex(pf.Rungs[rung], instruction, mnemonic, address)", StringComparison.Ordinal)
            && xr.Contains("ScrollElementIntoView(rung, el);", StringComparison.Ordinal) && xr.Contains("_view.Focus();", StringComparison.Ordinal)
            && xr.Contains("ApplyJumpSelection(", StringComparison.Ordinal)
            && Src("Studio500.Desktop/LadderView.cs").Contains("InstructionSelectionBorderVisible", StringComparison.Ordinal)
            && Src("Studio500.Desktop/LadderView.cs").Contains("!x.IsDescription", StringComparison.Ordinal)
            && Src("Studio500.Desktop/LadderView.cs").Contains("StudioUi.IsDark ? StudioUi.AccentBrush : Brushes.Black", StringComparison.Ordinal));
        var t4 = CrossReference.Find(p, "T4:0").Exact.FirstOrDefault();
        Instruction? t4ins = t4 is { } th ? ProgramVerifier.Walk(p.FindFile(th.File)!.Rungs[th.Rung].Elements).Select(x => x.Ins).ElementAtOrDefault(th.Instruction) : null;
        C("L3a: JumpIndex / AddressMatches treat T4:0/DN as the TON (or similar) on T4:0, not only an exact string",
            t4ins is not null && CrossReference.AddressMatches(t4ins, "T4:0/DN")
            && CrossReference.JumpIndex(p.FindFile(t4!.File)!.Rungs[t4.Rung], 99, t4.Mnemonic, "T4:0/DN") == t4.Instruction,
            t4ins is null ? "no T4:0 hit" : t4ins.Mnemonic);

        // ---- L5b ----
        C("L5b: Minimum Hold Time choices 0, 50, 100, 250, 500 ms (500 ms maximum), default 250 ms",
            SimOperator.HoldTimeChoices.SequenceEqual(new[] { 0, 50, 100, 250, 500 }) && SimOperator.DefaultHoldTimeMs == 250 && SimOperator.MaxHoldTimeMs == 500
            && SimOperator.HoldTimeOf(new SimOperatorItem { Kind = "momentary" }) == 250 && SimOperator.HoldTimeOf(new SimOperatorItem { Kind = "momentary", HoldTimeMs = 50 }) == 50
            && SimOperator.HoldTimeOf(new SimOperatorItem { Kind = "momentary", HoldTimeMs = 333 }) == 250);
        C("L5b: the input stays 1 for max(held, hold time): a 20 ms click waits 230 ms, a 600 ms hold releases at once, 0 ms never waits",
            SimOperator.ReleaseDelayMs(250, 20) == 230 && SimOperator.ReleaseDelayMs(250, 600) == 0 && SimOperator.ReleaseDelayMs(0, 5) == 0 && SimOperator.ReleaseDelayMs(900, 0) == 500);
        var os = Src("Studio500.Desktop/OperatorStationWindow.cs");
        C("L5b: Operator Station delays the release by the hold time and takes no new press until it runs out",
            os.Contains("int wait = SimOperator.ReleaseDelayMs(card.HoldTimeMs, heldMs);", StringComparison.Ordinal)
            && os.Contains("if (_releasing.Contains(id) || _held.Contains(id)) return;", StringComparison.Ordinal));
        C("L5b: Machine Sim has a Hold time dropdown for a momentary control", Src("Studio500.Desktop/MachineSimWindow.cs").Contains("FieldRow(\"Hold time\", Combo(", StringComparison.Ordinal));
        var doc = new SimDocument();
        var it = new SimOperatorItem { Kind = "momentary", Device = "pb", HoldTimeMs = 500 };
        doc.OperatorStation = new SimOperatorStation { Items = { it } };
        var json = SimJson.Serialize(doc);
        C("L5b: holdTimeMs is saved in the sim file (camelCase) and read back", json.Contains("\"holdTimeMs\": 500", StringComparison.Ordinal)
            && System.Text.Json.JsonSerializer.Deserialize<SimDocument>(json, SimJson.Options)?.OperatorStation?.Items[0].HoldTimeMs == 500);
        var sample = Path.Combine(root, "samples", "SAMPLE-101", "SAMPLE-101.sim.json");
        if (!File.Exists(sample)) Info("- SKIP: samples/SAMPLE-101/SAMPLE-101.sim.json not found");
        else
        {
            var t = Path.Combine(Path.GetTempPath(), "studio500-verify-v8-" + Environment.ProcessId);
            try
            {
                Directory.CreateDirectory(t);
                var s5s = Path.Combine(t, "SAMPLE-101.s5s");
                S5Bin.Write(s5s, S5Kind.Sim, new[] { ("sim.json", File.ReadAllBytes(sample)) });
                var d = SimJson.Load(s5s, out var errs);
                var pb = d?.Devices.OfType<PushbuttonDevice>().FirstOrDefault(x => x.Id == "pb-i0-1");
                var st = d?.OperatorStation?.Items.FirstOrDefault(x => x.Device == "pb-i0-1");
                C("L5b: SAMPLE-101 START_SIGNAL (I:0/1) is MOMENTARY with the default 250 ms hold time (sample and its .s5s load with no errors)",
                    d is not null && errs.Count == 0 && pb is { Kind: "momentary", Input: "I:0/1" } && st is { Kind: "momentary", HoldTimeMs: 250 },
                    pb?.Kind + " / " + st?.Kind + " " + st?.HoldTimeMs + (errs.Count > 0 ? " errors: " + string.Join("; ", errs) : ""));
            }
            finally { try { Directory.Delete(t, true); } catch { } }
        }
        var gen1a = Path.Combine(root, "samples", "SAMPLE-101", "make-operator-only-station-a.py");
        if (!File.Exists(gen1a)) Info("- SKIP: L5b station A generator check: samples/SAMPLE-101/make-operator-only-station-a.py not on this machine");
        else if (!Directory.Exists(Path.Combine(root, "tools"))) Info("- SKIP: L5b station A generator check: the repo tools folder is not on this machine (packaged Verify tree)");
        else C("L5b: the station A generator and tools/start-signal-momentary.py make START_SIGNAL momentary",
            File.ReadAllText(Path.Combine(root, "samples", "SAMPLE-101", "make-operator-only-station-a.py")).Contains("{\"kind\": \"momentary\", \"holdTimeMs\": 250, \"device\": \"pb-i0-1\"", StringComparison.Ordinal)
            && File.Exists(Path.Combine(root, "tools", "start-signal-momentary.py")));

        // ---- I1 ----
        C("I1: Run sim / Stop sim toggle: running shows Stop sim (POST /sim/pause); loaded or paused shows Run sim; no sim / no emulator disables it",
            SimOperator.RunToggle("running") == ("Stop sim", true, true) && SimOperator.RunToggle("paused") == ("Run sim", false, true)
            && SimOperator.RunToggle("loaded") == ("Run sim", false, true) && SimOperator.RunToggle(null) == ("Run sim", false, false) && SimOperator.RunToggle("unloaded").Enabled == false);
        var ms = Src("Studio500.Desktop/MachineSimWindow.cs");
        C("I1: Machine Sim main toolbar has the toggle beside the 2x2 indicator; Operator Station's Run sim button is the same toggle",
            ms.Contains("Children = { SimRunBadge, _simRunText, _simRunBtn }", StringComparison.Ordinal) && ms.Contains("var (code, body) = stop ? await c.Pause() : await c.Run();", StringComparison.Ordinal)
            && os.Contains("if (SimOperator.RunToggle(_status?.State).Stop) await Act(c => c.Pause(), \"stop sim\");", StringComparison.Ordinal));
        C("I1: after Stop sim the poll sees paused: the indicator dims and sim-<pid>.json says running false",
            Studio500.Core.Studio.RunningStatusIndicator.ForSim("paused", true, true) != Studio500.Core.Studio.RunState.Running
            && ms.Contains("_runState.Set(state == Studio500.Core.Studio.RunState.Running", StringComparison.Ordinal));

        // ---- Emulator ----
        var emuSrc = new[]
        {
            Studio500.Core.LegacyNames.GetEnv("STUDIO500_VERIFY_EMULATOR_SRC"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Bartlow", "Tools", "Studio500Emulator", "src"),
            VerifyPaths.Bench + "/emulator/src",
        }.FirstOrDefault(x => !string.IsNullOrWhiteSpace(x) && File.Exists(Path.Combine(x!, "Studio500Emulator", "EmulatorRevision.cs")));
        if (emuSrc is null) Info("- SKIP: Emulator 1.1.6 source checks: emulator tree not found");
        else
        {
            var rev = File.ReadAllText(Path.Combine(emuSrc, "Studio500Emulator", "EmulatorRevision.cs"));
            var host = File.ReadAllText(Path.Combine(emuSrc, "Studio500Emulator", "EmulatorHost.cs"));
            var sw = File.ReadAllText(Path.Combine(emuSrc, "Studio500Emulator.Ui", "StatusWindow.cs"));
            C("Emulator 1.1.6 names the loaded program (name, file, catalog) or (no program loaded)",
                PunchListChecks.VersionAtLeast(rev, "1.2.0") && rev.Contains("public const string NoProgramText = \"(no program loaded)\";", StringComparison.Ordinal));
            C("shown in the header, the Program row and the title bar; /health has a program block",
                sw.Contains("_loadedProgram.Text = \"Program: \" + s.LoadedProgram;", StringComparison.Ordinal) && sw.Contains("EmulatorRevision.WindowTitle(", StringComparison.Ordinal)
                && host.Contains("program = new { loaded = !ProgramCleared, text = LoadedProgramText()", StringComparison.Ordinal) && host.Contains("ProgramCleared = true;", StringComparison.Ordinal));
            var emuApp = File.ReadAllText(Path.Combine(emuSrc, "Studio500Emulator.Ui", "App.cs"));
            var emuProj = File.ReadAllText(Path.Combine(emuSrc, "Studio500Emulator.Ui", "Studio500Emulator.Ui.csproj"));
            C("8:35 PM: Emulator Expand / Condense toggle in the header; Condensed hides only the faceplate, I/O modules panel (Emulator 1.4.0), Last write and details (indicator, program, mode, keyswitch stay)",
                sw.Contains("_sizeToggle.Click += (_, _) => SetCondensed(!IsCondensed);", StringComparison.Ordinal) && (sw.Contains("_fullOnly.AddRange(new Control[] { faceplate, lastWrap, grid });", StringComparison.Ordinal) || sw.Contains("_fullOnly.AddRange(new Control[] { faceplate, _ioPanel, lastWrap, grid });", StringComparison.Ordinal))
                && (sw.Contains("condensed ? \"Expand\" : \"Condense\"", StringComparison.Ordinal)) && sw.Contains("Height = condensed ? CondensedHeight", StringComparison.Ordinal));
            C("8:35 PM: the Emulator window stays shown in both views (no Hide, restores from Minimized)",
                !sw.Contains("Hide()", StringComparison.Ordinal) && sw.Contains("if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;", StringComparison.Ordinal));
            C("8:34 PM: the Emulator opens centered (CenterScreen + WindowCentering)",
                emuApp.Contains("Studio500.Desktop.WindowCentering.Install();", StringComparison.Ordinal) && emuProj.Contains("Studio500.Desktop/WindowCentering.cs", StringComparison.Ordinal)
                && sw.Contains("WindowStartupLocation = WindowStartupLocation.CenterScreen;", StringComparison.Ordinal));
        }

        // ---- 8:34 PM: every Studio 500 window opens centered on the screen ----
        var wc = Src("Studio500.Desktop/WindowCentering.cs");
        var app = Src("Studio500.Desktop/App.cs");
        C("8:34 PM: WindowCentering moves CenterScreen windows to the center of ScreenFromWindow ?? Primary WorkingArea, in pixels (x RenderScaling), on Opened",
            wc.Contains("Window.WindowOpenedEvent.AddClassHandler<Window>", StringComparison.Ordinal) && wc.Contains("screens.ScreenFromWindow(w) ?? screens.Primary", StringComparison.Ordinal)
            && wc.Contains("screen.WorkingArea", StringComparison.Ordinal) && wc.Contains("RenderScaling", StringComparison.Ordinal) && wc.Contains("w.Position = CenteredPosition(", StringComparison.Ordinal));
        var cp = Studio500.Desktop.WindowCentering.CenteredPosition(new Avalonia.PixelRect(0, 32, 1920, 1048), new Avalonia.PixelSize(1000, 600));
        var big = Studio500.Desktop.WindowCentering.CenteredPosition(new Avalonia.PixelRect(0, 0, 1280, 720), new Avalonia.PixelSize(1600, 900));
        C("8:34 PM: CenteredPosition: 1000x600 in 1920x1048+32 -> (460, 256); larger than the screen keeps the title bar at the top-left", cp == new Avalonia.PixelPoint(460, 256) && big == new Avalonia.PixelPoint(0, 0), $"{cp} {big}");
        C("8:34 PM: Logic, Machine Sim and Admin Settings ask for CenterScreen and install WindowCentering",
            app.Contains("WindowCentering.Install();", StringComparison.Ordinal) && app.Contains("simWin.WindowStartupLocation = Avalonia.Controls.WindowStartupLocation.CenterScreen;", StringComparison.Ordinal)
            && app.Contains("new AdminSettingsWindow(doc) { WindowStartupLocation = Avalonia.Controls.WindowStartupLocation.CenterScreen }", StringComparison.Ordinal)
            && app.Contains("uploadAtStart) { WindowStartupLocation = Avalonia.Controls.WindowStartupLocation.CenterScreen }", StringComparison.Ordinal));
        C("8:34 PM: Launcher 1.1.14 opens centered (saved size kept, saved X/Y not used at startup)",
            Src("Studio500.Launcher/SplashStartup.cs").Contains("Studio500.Desktop.WindowCentering.Install();", StringComparison.Ordinal) && Src("Studio500.Launcher/SplashStartup.cs").Contains("LauncherBounds.ForStartup()", StringComparison.Ordinal)
            && Src("Studio500.Launcher/LauncherBounds.cs").Contains("b.X = int.MinValue; b.Y = int.MinValue;", StringComparison.Ordinal) && Src("Studio500.Launcher/Studio500.Launcher.csproj").Contains("WindowCentering.cs", StringComparison.Ordinal));
            // ---- 8:39 PM: Launcher 1.1.14 collapsible station groups ----
        {
            StationRow R(string c, string m, bool files) => new(c, m, "/p/" + c + "/" + m, files ? "/p/" + c + "/" + m + "/Logic/a.s5l" : null, null, null, null);
            var rows = new[] { R("SampleCo", "A", false), R("SampleCo", "B", true), R("SampleCo", "C", false), R("SampleCo", "D", false), R("SampleCo", "E", false), R("SampleCo", "F", false), R("SampleCo", "G", false), R("ZED", "Q", false), R("ZED", "R", false) };
            var gs = StationFolders.Group(rows);
            var sampleCo = gs[0]; var zed = gs[1];
            C("1.1.14: stations grouped by customer folder with a count header: SampleCo (7 stations, 1 ready)", gs.Count == 2 && sampleCo.Header == "SampleCo (7 stations, 1 ready)" && zed.Header == "ZED (2 stations, 0 ready)", sampleCo.Header + " | " + zed.Header);
            C("1.1.14: collapsed shows the ready stations (or the top station when none has files); expanded shows all",
                sampleCo.Visible(false).Select(r => r.Machine).SequenceEqual(new[] { "B" }) && zed.Visible(false).Select(r => r.Machine).SequenceEqual(new[] { "Q" }) && sampleCo.Visible(true).Count == 7 && sampleCo.HiddenWhenCollapsed == 6);
            var lw = Src("Studio500.Launcher/LauncherWindow.cs");
            C("1.1.14: Launcher draws a chevron group header (collapsed by default, click toggles) and a \"No files yet\" badge on stations without files",
                lw.Contains("StationGroups = StationGroupStore.Group(_groupConfig, StationRows);", StringComparison.Ordinal) && lw.Contains("bool expanded = _expandedGroups.Contains(g.Key);", StringComparison.Ordinal)
                && lw.Contains("b.Click += (_, _) => ToggleGroup(g.Key);", StringComparison.Ordinal) && lw.Contains("if (!r.HasFiles)", StringComparison.Ordinal) && StationRow.NoFilesText == "No files yet");

            // 8:41 PM: group management in the Launcher config only.
            var cfg = new StationGroupConfig();
            var key = StationGroupStore.Create(cfg, "Rear Line");
            StationGroupStore.Move(cfg, rows[1], key); StationGroupStore.Move(cfg, rows[7], key);
            var g2 = StationGroupStore.Group(cfg, rows);
            bool moved = g2.Any(g => g.Key == key && g.Customer == "Rear Line" && g.Rows.Select(r => r.Machine).SequenceEqual(new[] { "B", "Q" })) && g2.First(g => g.Key == "folder:SampleCo").Rows.Count == 6;
            StationGroupStore.Rename(cfg, "folder:SampleCo", "Sample Plant"); StationGroupStore.Rename(cfg, key, "Rear");
            bool renamed = StationGroupStore.Group(cfg, rows).Select(g => g.Customer).SequenceEqual(new[] { "Sample Plant", "ZED", "Rear" }) && StationGroupStore.NameProblem(cfg, rows, "zed", key) is not null && StationGroupStore.NameProblem(cfg, rows, "New", null) is null;
            StationGroupStore.SetMembers(cfg, rows, key, new[] { rows[0].MachineDir });
            bool edited = StationGroupStore.Group(cfg, rows).First(g => g.Key == key).Rows.Select(r => r.Machine).SequenceEqual(new[] { "A" });
            StationGroupStore.Delete(cfg, key);
            bool deleted = cfg.Groups.Count == 0 && cfg.Assign.Count == 0 && StationGroupStore.Group(cfg, rows).Select(g => g.Rows.Count).SequenceEqual(new[] { 7, 2 });
            var tmpCfg = Path.Combine(Path.GetTempPath(), "s5-groups-" + Environment.ProcessId + ".json");
            var oldOv = StationGroupStore.PathOverride; StationGroupStore.PathOverride = tmpCfg;
            StationGroupStore.Create(cfg, "Saved"); StationGroupStore.Save(cfg); bool saved = StationGroupStore.Load().Groups.Any(g => g.Name == "Saved");
            StationGroupStore.PathOverride = oldOv; try { File.Delete(tmpCfg); } catch { }
            C("1.1.14: New / Move to Group / Rename / Edit / Delete Group work on the Launcher config (~/.config/studio500/launcher-groups.json); Delete returns stations to their folder group",
                moved && renamed && edited && deleted && saved && Src("Studio500.Core/Studio/StationGroupStore.cs").Contains("\"studio500\", \"launcher-groups.json\"", StringComparison.Ordinal), $"{moved} {renamed} {edited} {deleted} {saved}");
            var store = Src("Studio500.Core/Studio/StationGroupStore.cs");
            C("1.1.14: group code never touches project files (no File.Delete / Directory.Delete / Move outside its own config)",
                !store.Contains("File.Delete", StringComparison.Ordinal) && !store.Contains("Directory.Delete", StringComparison.Ordinal) && store.Contains("File.Move(tmp, FilePath, overwrite: true);", StringComparison.Ordinal)
                && !Src("Studio500.Launcher/StationGroupDialogs.cs").Contains("File.", StringComparison.Ordinal));
            var dlg = Src("Studio500.Launcher/StationGroupDialogs.cs");
            var sd = Src("Studio500.Launcher/SettingsDialog.cs");
            C("1.1.14 (8:45 PM): Settings > Station groups has + New Group, Rename / Edit / Delete per group and Move a station to a group",
                sd.Contains("Groups = new StationGroupsPanel(() => this);", StringComparison.Ordinal) && sd.Contains("                Groups,", StringComparison.Ordinal)
                && dlg.Contains("new Button { Content = \"+ New Group\"", StringComparison.Ordinal) && dlg.Contains("B(\"Rename...\"", StringComparison.Ordinal) && dlg.Contains("B(\"Edit...\"", StringComparison.Ordinal)
                && dlg.Contains("B(\"Delete...\"", StringComparison.Ordinal) && dlg.Contains("StationGroupStore.Move(_cfg, r, key);", StringComparison.Ordinal));
            C("1.1.14 (8:45 PM): main STATIONS stays clean: no + New Group; group header right-click is Rename Group... and Manage Groups... (opens Settings)",
                !lw.Contains("+ New Group", StringComparison.Ordinal) && lw.Contains("Header = \"Rename Group...\"", StringComparison.Ordinal) && lw.Contains("Header = \"Manage Groups...\"", StringComparison.Ordinal)
                && lw.Contains("manage.Click += (_, _) => _ = OpenSettings();", StringComparison.Ordinal) && lw.Contains("b.ContextMenu = GroupMenu(g);", StringComparison.Ordinal));
            C("1.1.14: Delete Group asks Delete Group / Cancel with Cancel focused, no typing, and says no project files are deleted",
                dlg.Contains("new Button { Content = \"Cancel\", IsCancel = true, IsDefault = true }", StringComparison.Ordinal) && dlg.Contains("w.Opened += (_, _) => cancel.Focus();", StringComparison.Ordinal)
                && StationGroupStore.DeleteNote.Contains("does NOT delete, move or change any project files on disk", StringComparison.Ordinal) && !dlg[dlg.IndexOf("ConfirmDelete", StringComparison.Ordinal)..].Contains("TextBox", StringComparison.Ordinal));

            // 8:42 / 8:43 PM: Recent Files under OPEN, no bottom Recent panel.
            C("1.1.14: OPEN has Recent Files (flyout of recent .s5l/.s5s/.s5v/.s5r, disabled (No recent projects), Clear Recent); bottom Recent Projects panel removed",
                lw.Contains("RecentFilesLine(),", StringComparison.Ordinal) && lw.Contains("internal const string RecentFilesTitle = \"Recent Files\";", StringComparison.Ordinal)
                && lw.Contains("internal const string NoRecentText = \"(No recent projects)\";", StringComparison.Ordinal) && lw.Contains("new MenuItem { Header = \"Clear Recent\"", StringComparison.Ordinal)
                && !lw.Contains("body.Children.Add(recent);", StringComparison.Ordinal) && Src("Studio500.Core/Studio/RecentStore.cs").Contains("public static int ClearNative()", StringComparison.Ordinal));
        }
    }
}
