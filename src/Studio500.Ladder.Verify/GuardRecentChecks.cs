// Copyright (c) Bartlow Enterprises. All rights reserved.
// Logic 1.7.9 / Launcher 1.1.12 / Server 1.0.5:
// 1. Save / Don't Save / Cancel on close or project switch in every editable module.
// 2. Cross Reference in the ladder instruction right-click menu; one raised, retargeted Cross Reference window,
// data file close on jump, the emerald collapsed pill.
// 3. 2x2 indicator animates only while RUNNING; shared run-state files ~/.local/state/studio500/run-state.
// 4. File > Recent Files with Clear Recent and "(No recent files)" on Logic, Machine Sim and Setup.
// 5. File > Close Project on Logic and Machine Sim.
// 6. No typed-name delete confirmation in Logic, Machine Sim or Launcher.
// Offline only; temp folders only; no network use. The GUI paths run in the box check STUDIO500_GUARD_CHECK.
using Studio500.Core.Studio;

namespace Studio500.Ladder.Verify;

static class GuardRecentChecks
{
    public static void Run(Action<string, bool, string?> C3, Action<string> Info, string? repoRoot)
    {
        void C(string l, bool c, string? d = "") => C3(l, c, d);
        var root = repoRoot ?? "";
        string Src(string rel) { var p = Path.Combine(root, "src", rel); return File.Exists(p) ? File.ReadAllText(p) : ""; }
        Info("Logic 1.7.9 / Launcher 1.1.12 / Server 1.0.5: unsaved-changes prompt, Cross Reference, run-state files, Recent Files, Close Project");

        C("1.7.9+: LogicRevision.Version is 1.7.9 or later (now 1.8.0)", PunchListChecks.VersionAtLeast(Src("Studio500.Desktop/LogicRevision.cs"), "1.8.0"));
        C("1.1.12+: LauncherRevision.Version is 1.1.12 or later (now 1.2.0)", PunchListChecks.VersionAtLeast(Src("Studio500.Launcher/LauncherRevision.cs"), "1.2.0"));
        C("Server 1.0.5: ServerRevision.Version is 1.1.0 (server-<pid>.json)", PunchListChecks.VersionAtLeast(Src("Studio500.Server/ServerRevision.cs"), "1.1.0"));

        // ---------------- 1. Save / Don't Save / Cancel ----------------
        C("prompt: title \"Save changes?\", buttons exactly Save / Don't Save / Cancel in that order",
            UnsavedChanges.Title == "Save changes?" && UnsavedChanges.Buttons.SequenceEqual(new[] { "Save", "Don't Save", "Cancel" }));
        C("prompt: question names the file and the action", UnsavedChanges.Question("A.s5l", "exit") == "Save changes to A.s5l before you exit?"
            && UnsavedChanges.Question("", "") == "Save changes to this file before you close?");
        int asks = 0, saves = 0;
        UnsavedChanges.Outcome R(bool dirty, string? answer, bool saveOk)
        {
            return UnsavedChanges.Resolve(dirty, () => { asks++; return Task.FromResult(answer); }, () => { saves++; return Task.FromResult(saveOk); }).GetAwaiter().GetResult();
        }
        asks = saves = 0;
        C("resolve: not dirty proceeds with no prompt and no save", R(false, "Cancel", true) == UnsavedChanges.Outcome.Proceed && asks == 0 && saves == 0);
        asks = saves = 0;
        C("resolve: Save that succeeds saves once, then proceeds", R(true, "Save", true) == UnsavedChanges.Outcome.Proceed && asks == 1 && saves == 1);
        asks = saves = 0;
        C("resolve: Save that fails or is cancelled (Save As) stays", R(true, "Save", false) == UnsavedChanges.Outcome.Stay && saves == 1);
        asks = saves = 0;
        C("resolve: Don't Save proceeds without saving", R(true, "Don't Save", true) == UnsavedChanges.Outcome.Proceed && saves == 0);
        asks = saves = 0;
        C("resolve: Cancel stays, no save", R(true, "Cancel", true) == UnsavedChanges.Outcome.Stay && saves == 0);
        C("resolve: closing the prompt (null) stays", R(true, null, true) == UnsavedChanges.Outcome.Stay);
        C("form dirty: Differs compares the open snapshot with now (changed, added, same, unknown)",
            UnsavedChanges.Differs(new[] { "a=1" }, new[] { "a=2" }) && UnsavedChanges.Differs(new[] { "a=1" }, new[] { "a=1", "b=2" })
            && !UnsavedChanges.Differs(new[] { "a=1" }, new[] { "a=1" }) && !UnsavedChanges.Differs(null, new[] { "a" }));
        C("title marker: \"TITLE *\" only when dirty", UnsavedChanges.DirtyTitle("X", true) == "X *" && UnsavedChanges.DirtyTitle("X", false) == "X");
        var guard = Src("Studio500.Desktop/UnsavedGuard.cs");
        C("guard: Window.Closing cancels the first close, asks once, then closes (no silent discard)",
            guard.Contains("e.Cancel = true;", StringComparison.Ordinal) && guard.Contains("if (_asking) return;", StringComparison.Ordinal)
            && guard.Contains("UnsavedChanges.Resolve(IsDirty", StringComparison.Ordinal) && guard.Contains("IsCancel = cap == UnsavedChanges.Cancel", StringComparison.Ordinal));
        var mw = Src("Studio500.Desktop/MainWindow.cs");
        C("Logic: window X / File > Exit / Open / Recent / Import / Close Project go through ConfirmSave (child editors first)",
            mw.Contains("ConfirmClose(", StringComparison.Ordinal) && mw.Contains("UnsavedGuard.Open.Where(g => _children.Contains(g.Window))", StringComparison.Ordinal)
            && mw.Contains("ConfirmSave(\"close the project\")", StringComparison.Ordinal));
        var sim = Src("Studio500.Desktop/MachineSimWindow.cs");
        C("Machine Sim: UnsavedGuard.Attach (X, File > Close, shutdown) and ConfirmSwitch on New / Open / Recent / Import / picker",
            sim.Contains("UnsavedGuard.Attach(this, () => IsDirty, () => Save(false)", StringComparison.Ordinal) && sim.Contains("ConfirmSwitch(\"start a new sim\")", StringComparison.Ordinal)
            && sim.Contains("Task<bool> Save(bool saveAs)", StringComparison.Ordinal));
        var setup = Src("Studio500.Desktop/AdminSettingsWindow.cs");
        C("Admin Settings and PLC List: UnsavedGuard.Attach (X, Cancel, shutdown); dirty = config JSON differs from last open/save",
            setup.Contains("UnsavedGuard.Attach(this,", StringComparison.Ordinal) && setup.Contains("_doc.IsDirty", StringComparison.Ordinal)
            && Src("Studio500.Desktop/PlcListWindow.cs").Contains("UnsavedGuard.Attach(this,", StringComparison.Ordinal) && Src("Studio500.Core/Studio/ServerConfigDoc.cs").Contains("Json() != _clean", StringComparison.Ordinal));
        foreach (var (file, what) in new[]
        {
            ("Studio500.Desktop/ChannelConfigurationWindow.cs", "Channel Configuration"), ("Studio500.Desktop/IoConfigurationWindow.cs", "I/O Configuration"),
            ("Studio500.Desktop/ControllerPropertiesWindow.cs", "Controller Properties"), ("Studio500.Desktop/ConfigureDriversWindow.cs", "Configure Drivers"),
            ("Studio500.Desktop/ProgramFileWindows.cs", "program file properties / create"), ("Studio500.Desktop/DataWindows.cs", "data file properties"),
            ("Studio500.Desktop/DocEditWindows.cs", "address description / rung comment"), ("Studio500.Desktop/InstructionEditWindow.cs", "instruction editor"),
            ("Studio500.Desktop/StationEditDialog.cs", "station editor"), ("Studio500.Desktop/UsersWindows.cs", "users"), ("Studio500.Launcher/SettingsDialog.cs", "Launcher settings"),
        })
            C("form guard: " + what + " window X asks Save / Don't Save / Cancel (UnsavedGuard.ForForm)", Src(file).Contains("UnsavedGuard.ForForm(", StringComparison.Ordinal), file);

        // ---------------- 2. Cross Reference ----------------
        Instruction Ins(string text) => ProgramVerifier.Walk(SlcFormat.ParseRungText(text)).First().Ins;
        var xic = RsLogixMenus.InstructionXrefAddresses(Ins("XIC B3:0/15"));
        C("rung menu: XIC B3:0/15 offers one address", xic.SequenceEqual(new[] { "B3:0/15" }), string.Join(",", xic));
        var mov = RsLogixMenus.InstructionXrefAddresses(Ins("MOV N7:0 N7:1"));
        C("rung menu: MOV N7:0 N7:1 offers both addresses (submenu)", mov.SequenceEqual(new[] { "N7:0", "N7:1" }), string.Join(",", mov));
        var movClicked = RsLogixMenus.InstructionXrefAddresses(Ins("MOV N7:0 N7:1"), "N7:1");
        C("rung menu: the clicked operand comes first, no duplicates", movClicked.SequenceEqual(new[] { "N7:1", "N7:0" }), string.Join(",", movClicked));
        var imm = RsLogixMenus.InstructionXrefAddresses(Ins("MOV 5 N7:1"));
        C("rung menu: immediate operands are left out", imm.SequenceEqual(new[] { "N7:1" }), string.Join(",", imm));
        C("rung menu: item text \"Cross Reference - ADDR\"", RsLogixMenus.XrefItemText("T4:0") == "Cross Reference - T4:0");
        var rm = Src("Studio500.Desktop/MainWindow.RungMenu.cs");
        C("rung menu: AddXrefItems is called offline and online right after Edit Description", rm.Contains("AddXrefItems(menu)", StringComparison.Ordinal));
        var xr = Src("Studio500.Desktop/MainWindow.Xref.cs");
        C("one Cross Reference window: reused (Retarget), extras closed, raised above data windows",
            xr.Contains("w.Retarget(addr);", StringComparison.Ordinal) && xr.Contains("foreach (var extra in all.Skip(1)) extra.Close();", StringComparison.Ordinal)
            && xr.Contains("RaiseAboveDataWindows(w);", StringComparison.Ordinal));
        C("jump from Cross Reference closes data file, S2 and force windows", xr.Contains("HideDataWindowsForJump(); JumpToRung(", StringComparison.Ordinal));
        var dw = Src("Studio500.Desktop/DataWindows.cs");
        C("data file right-click uses the clicked cell's own address", dw.Contains("CrossReferenceItem(CellMenuAddress(row, col))", StringComparison.Ordinal));
        var sb = Src("Studio500.Desktop/EditorStatusBar.cs");
        C("collapsed tab: emerald pill, 1.5 px emerald border, bold, Restore marker",
            sb.Contains("BorderPx = 1.5", StringComparison.Ordinal) && sb.Contains("BorderBrush = new SolidColorBrush(StudioUi.EmeraldBright)", StringComparison.Ordinal)
            && sb.Contains("FontWeight = FontWeight.Bold", StringComparison.Ordinal) && sb.Contains("Restore", StringComparison.Ordinal));

        // ---------------- 3. indicator rule + run-state files ----------------
        C("Logic indicator: running only online + good poll + RUN (6 Remote Run / 30 Run)",
            RunningStatusIndicator.ForLogic(true, true, 6) == RunState.Running && RunningStatusIndicator.ForLogic(true, true, 30) == RunState.Running
            && RunningStatusIndicator.ForLogic(true, true, 1) == RunState.Stopped && RunningStatusIndicator.ForLogic(true, true, null) == RunState.Stopped
            && RunningStatusIndicator.ForLogic(false, true, 6) == RunState.Stopped && RunningStatusIndicator.ForLogic(true, false, 6) == RunState.Fault);
        C("Logic run-state mode text: offline / run / prog / no-reply",
            RunningStatusIndicator.LogicModeText(false, true, 6) == "offline" && RunningStatusIndicator.LogicModeText(true, true, 6) == "run"
            && RunningStatusIndicator.LogicModeText(true, true, 1) == "prog" && RunningStatusIndicator.LogicModeText(true, false, 6) == "no-reply");
        var tmpRs = Path.Combine(Path.GetTempPath(), "s5-verify-runstate-" + Environment.ProcessId);
        var savedDir = RunStateFiles.DirectoryOverride;
        try
        {
            if (Directory.Exists(tmpRs)) Directory.Delete(tmpRs, true);
            RunStateFiles.DirectoryOverride = tmpRs;
            C("run-state dir default ~/.local/state/studio500/run-state", Src("Studio500.Core/Studio/RunStateFiles.cs").Contains("\"studio500\", \"run-state\"", StringComparison.Ordinal)
                || Src("Studio500.Core/Studio/RunStateFiles.cs").Contains("studio500/run-state", StringComparison.Ordinal));
            C("run-state file name MODULE-PID.json", RunStateFiles.FileName("logic", 42) == "logic-42.json");
            var now = DateTime.UtcNow;
            RunStateFiles.Write("sim", true, "running", 111, now);
            var json = File.ReadAllText(Path.Combine(tmpRs, "sim-111.json"));
            C("run-state JSON schema: module, pid, running, mode, updated_utc", json.Contains("\"module\":\"sim\"") && json.Contains("\"pid\":111")
                && json.Contains("\"running\":true") && json.Contains("\"mode\":\"running\"") && json.Contains("\"updated_utc\":"), json);
            Func<int, bool> alive = p => p is 111 or 222 or 333;
            C("run-state: live fresh file reads as running", RunStateFiles.AnyRunning("sim", now, alive, 999));
            RunStateFiles.Write("logic", true, "run", 222, now - TimeSpan.FromSeconds(60));
            C("run-state: stale heartbeat (over 15 s) is ignored and pruned", !RunStateFiles.AnyRunning("logic", now, alive, 999) && !File.Exists(Path.Combine(tmpRs, "logic-222.json")));
            RunStateFiles.Write("logic", true, "run", 444, now);
            C("run-state: dead pid ignored and pruned", !RunStateFiles.AnyRunning("logic", now, alive, 999) && !File.Exists(Path.Combine(tmpRs, "logic-444.json")));
            RunStateFiles.Write("logic", true, "run", 333, now);
            C("run-state: the reader's own pid never counts", !RunStateFiles.AnyRunning("logic", now, alive, 333) && RunStateFiles.AnyRunning("logic", now, alive, 999));
            RunStateFiles.Write("logic", false, "prog", 333, now);
            C("run-state: running false (PROG / offline) is a file but not running", RunStateFiles.AnyFile("logic", now, alive, 999) && !RunStateFiles.AnyRunning("logic", now, alive, 999));
        }
        catch (Exception ex) { C("run-state files", false, ex.Message); }
        finally { RunStateFiles.DirectoryOverride = savedDir; try { Directory.Delete(tmpRs, true); } catch { } }
        HashSet<SuiteModule> Tiles(IEnumerable<(int, string)> procs, Func<string, bool> run, Func<string, bool> exists, Func<int, bool>? listen = null, Func<int, bool>? health = null)
            => LauncherTileState.Running(procs, 1, new LauncherTileState.Probes(run, exists, listen ?? (_ => false), health ?? (_ => false)));
        C("tiles: open Logic, Sim, Server, Emulator, View processes with no RUNNING evidence are all dim",
            Tiles(new[] { (10, "dotnet Studio500.Desktop.dll a.s5l"), (11, "Studio500.Server"), (12, "Studio500Emulator.dll --admin-port 17651"), (13, "Studio500.Hmi --design x.s5v") }, _ => false, _ => false).Count == 0);
        C("tiles: Logic / Machine Sim light only from a running run-state file",
            Tiles(Array.Empty<(int, string)>(), m => m is "logic" or "sim", _ => true).SetEquals(new[] { SuiteModule.Logic, SuiteModule.MachineSim }));
        C("tiles: Emulator lights from GET /health run = true on its admin port",
            Tiles(new[] { (12, "dotnet Studio500Emulator.dll --admin-port 17651") }, _ => false, _ => false, health: p => p == 17651).Contains(SuiteModule.Emulator)
            && LauncherTileState.HealthSaysRun("{\"run\":true}") && !LauncherTileState.HealthSaysRun("{\"run\":false}"));
        C("tiles: the Launcher's own pid never counts", Tiles(new[] { (1, "dotnet Studio500Emulator.dll --admin-port 17651") }, _ => false, _ => false, health: _ => true).Count == 0);
        C("Server, Logic, Machine Sim write their run-state file", Src("Studio500.Server/Program.cs").Contains("RunStateFiles.Server", StringComparison.Ordinal)
            && mw.Contains("RunStateFiles.Logic", StringComparison.Ordinal) && sim.Contains("RunStateFiles.Sim", StringComparison.Ordinal));
        C("Machine Sim never starts the sim on open (Run only on the explicit Run / Start Station buttons)",
            !sim.Replace("stop ? await c.Pause() : await c.Run()", "", StringComparison.Ordinal).Contains(".Run(", StringComparison.Ordinal) && !Src("Studio500.Desktop/MachineSimLaunch.cs").Contains(".Run(", StringComparison.Ordinal));

        // ---------------- 4. File > Recent Files (MRU persistence + menu population) ----------------
        var savedRecent = RecentStore.PathOverride;
        var tmp = Path.Combine(Path.GetTempPath(), "s5-verify-recent-" + Environment.ProcessId);
        try
        {
            if (Directory.Exists(tmp)) Directory.Delete(tmp, true);
            Directory.CreateDirectory(tmp);
            RecentStore.PathOverride = Path.Combine(tmp, "recent-projects.json");
            string F(string n) { var p = Path.Combine(tmp, n); File.WriteAllText(p, "x"); return p; }
            for (int i = 1; i <= 7; i++) { RecentStore.Record(F("L" + i + ".s5l"), RecentKind.Logic); Thread.Sleep(2); }
            RecentStore.Record(F("S1.s5s"), RecentKind.Sim); Thread.Sleep(2);
            RecentStore.Record(F("cfg.json"), RecentKind.Setup); Thread.Sleep(2);
            RecentStore.Record(F("old.SLC"), RecentKind.Logic);
            RecentStore.SetPinned(Path.Combine(tmp, "L1.s5l"), true);
            var logic = RecentStore.ModuleRecent(RecentKind.Logic);
            C("MRU: Logic lists its 5 newest .s5l files only, newest first",
                logic.Select(i => Path.GetFileName(i.Path)).SequenceEqual(new[] { "L7.s5l", "L6.s5l", "L5.s5l", "L4.s5l", "L3.s5l" }), string.Join(",", logic.Select(i => Path.GetFileName(i.Path))));
            C("MRU: Machine Sim lists .s5s only; Setup lists its configs only",
                RecentStore.ModuleRecent(RecentKind.Sim).Select(i => Path.GetFileName(i.Path)).SequenceEqual(new[] { "S1.s5s" })
                && RecentStore.ModuleRecent(RecentKind.Setup).Select(i => Path.GetFileName(i.Path)).SequenceEqual(new[] { "cfg.json" }));
            C("MRU: persisted (a fresh read of the file gives the same list)", File.Exists(RecentStore.PathOverride)
                && RecentStore.ModuleRecent(RecentKind.Logic, 5, RecentStore.Load()).Select(i => i.Path).SequenceEqual(logic.Select(i => i.Path)));
            int removed = RecentStore.ClearModule(RecentKind.Logic);
            C("Clear Recent: drops that module's unpinned files only (Sim, Setup and Launcher pins stay)",
                removed == 6 && RecentStore.ModuleRecent(RecentKind.Logic).Select(i => Path.GetFileName(i.Path)).SequenceEqual(new[] { "L1.s5l" })
                && RecentStore.ModuleRecent(RecentKind.Sim).Count == 1 && RecentStore.ModuleRecent(RecentKind.Setup).Count == 1, "removed " + removed);
            RecentStore.ClearModule(RecentKind.Sim);
            C("Clear Recent: Machine Sim empty afterwards", RecentStore.ModuleRecent(RecentKind.Sim).Count == 0);
            C("menu text: \"(No recent files)\" placeholder, \"Clear Recent\" item", RecentStore.NoRecentText == "(No recent files)" && RecentStore.ClearRecentText == "Clear Recent");
            var menu = Src("Studio500.Desktop/RecentMenu.cs");
            C("menu: RecentMenu.Fill lists ModuleRecent, a separator, Clear Recent; empty shows the disabled placeholder",
                menu.Contains("RecentStore.ModuleRecent(module)", StringComparison.Ordinal) && menu.Contains("Header = RecentStore.NoRecentText, IsEnabled = false", StringComparison.Ordinal)
                && menu.Contains("RecentStore.ClearModule(module)", StringComparison.Ordinal));
            C("menu: Logic and Machine Sim fill Recent Files from RecentMenu and open through the unsaved-changes prompt",
                mw.Contains("RecentMenu.Fill(menu.Items, RecentKind.Logic, async path => { if (await ConfirmSave(", StringComparison.Ordinal)
                && sim.Contains("RecentMenu.Fill(list, RecentKind.Sim, path => SwitchTo(path", StringComparison.Ordinal));
        }
        catch (Exception ex) { C("MRU", false, ex.Message); }
        finally { RecentStore.PathOverride = savedRecent; try { Directory.Delete(tmp, true); } catch { } }

        // ---------------- 5. File > Close Project ----------------
        C("Logic: File > Close Project (disabled with no project) asks, goes offline, clears the editor, window stays",
            mw.Contains("Item(\"_Close Project\"", StringComparison.Ordinal) && mw.Contains("_closeProjectItem.IsEnabled = _doc is not null", StringComparison.Ordinal)
            && mw.Contains("GoOffline();\n        _online = null;\n        _edit = null;\n        CloseProjectToEmpty();", StringComparison.Ordinal));
        C("Machine Sim: File > Close Project (disabled with no project) asks, pauses the sim, closes the station, clears to untitled",
            sim.Contains("Mi(\"Close _Project\"", StringComparison.Ordinal) && sim.Contains("closeProject.IsEnabled = HasProject", StringComparison.Ordinal)
            && sim.Contains("ConfirmSwitch(\"close the project\")", StringComparison.Ordinal) && sim.Contains("c.Pause()", StringComparison.Ordinal) && sim.Contains("NewDocNow();", StringComparison.Ordinal));

        // ---------------- 6. no typed-name delete confirmation ----------------
        var offenders = new List<string>();
        foreach (var dir in new[] { "Studio500.Desktop", "Studio500.Launcher", "Studio500.Client", "Studio500.Sim", "Studio500.Core" })
        {
            var d = Path.Combine(root, "src", dir);
            if (!Directory.Exists(d)) continue;
            foreach (var f in Directory.EnumerateFiles(d, "*.cs", SearchOption.AllDirectories))
            {
                if (f.Contains("/bin/") || f.Contains("/obj/")) continue;
                var t = File.ReadAllText(f);
                if (t.Contains("Type the project name", StringComparison.OrdinalIgnoreCase) || t.Contains("type the name", StringComparison.OrdinalIgnoreCase)
                    || t.Contains("NameConfirmed", StringComparison.Ordinal)) offenders.Add(Path.GetRelativePath(root, f));
            }
        }
        C("no Logic, Machine Sim, Launcher or Client dialog asks to type the project name to delete", offenders.Count == 0, string.Join(", ", offenders));
    }
}
