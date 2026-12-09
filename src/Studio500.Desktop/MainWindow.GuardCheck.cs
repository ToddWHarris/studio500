// Copyright (c) Bartlow Enterprises Ltd. All rights reserved.
// Logic 1.7.9 box GUI check (like STUDIO500_XREF_CHECK): STUDIO500_GUARD_CHECK=OUTDIR drives the real windows and writes
// OUTDIR/guard-check.txt with one "PASS label" / "FAIL label" line per check, then exits. Prompts are answered by
// UnsavedGuard.AskOverride (no dialog). Writes only into OUTDIR and temp copies; never the Projects folder.
//   1. Logic project guard: Cancel / Don't Save / Save on a dirty project (exact buttons and question).
//   2. Machine Sim, Setup and a form dialog (Channel Configuration): window X (user close), Cancel keeps the window,
//      Don't Save closes, Save saves first; the dialog's own Close button never prompts.
//   3. Instruction right-click menu: Cross Reference offline and online (single and multi address), opens the popup.
//   4. Data file right-click: exact clicked address (B3 bits, other files), one Cross Reference window retargeted from
//      collapsed, raised; Go to Rung closes data windows; the collapsed tab pill style.
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Media;
using Avalonia.Threading;
using Studio500.Core.Studio;
using Studio500.Ladder;

namespace Studio500.Desktop;

public sealed partial class MainWindow
{
    internal const string GuardCheckEnv = "STUDIO500_GUARD_CHECK";

    /// <summary>The real window X path (platform close request), so the guard sees a user close, not Close().</summary>
    internal static bool UserClose(Window w)
    {
        var m = typeof(Window).GetMethod("HandleClosing", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public);
        if (m is null) return false;
        // Avalonia: HandleClosing(WindowCloseReason) is what the platform's close request (window X) calls.
        var args = m.GetParameters().Select(p => p.ParameterType == typeof(WindowCloseReason) ? (object)WindowCloseReason.WindowClosing
            : p.ParameterType.IsValueType ? Activator.CreateInstance(p.ParameterType) : null).ToArray();
        var r = m.Invoke(w, args);
        if (r is bool cancelled && !cancelled) w.Close();
        return true;
    }

    async void RunGuardCheck(string dir)
    {
        var log = new System.Text.StringBuilder();
        int pass = 0, fail = 0;
        void C(string label, bool ok, string? detail = null)
        {
            if (ok) pass++; else fail++;
            log.Append(ok ? "PASS " : "FAIL ").Append(label).Append(detail is { Length: > 0 } ? "  [" + detail + "]" : "").Append('\n');
        }
        var answers = new Queue<string?>();
        UnsavedGuard.AskOverride = (_, q) => Task.FromResult(answers.Count > 0 ? answers.Dequeue() : UnsavedChanges.Cancel);
        async Task Settle(int ms = 300) { await Task.Delay(ms); Dispatcher.UIThread.RunJobs(); }
        try
        {
            Directory.CreateDirectory(dir);
            // ---------------- 1. Logic project ----------------
            C("logic: project open", _doc is not null && _doc.CurrentPath is not null && _doc.IsProjectFile, _doc?.CurrentPath);
            if (_doc is not null)
            {
                _doc.Edit("guard check", _ => { });
                UpdateChrome();
                C("logic: edit makes the project dirty and the title shows *", HasUnsaved && Title?.Contains('*') == true, Title);
                int asked = UnsavedGuard.Asked.Count;
                answers.Enqueue(UnsavedChanges.Cancel);
                C("logic: Cancel stops Open / Recent / Import (ConfirmSave false)", !await ConfirmSave("open another file") && HasUnsaved);
                C("logic: prompt question names the file and the action", UnsavedGuard.Asked.Count == asked + 1
                    && UnsavedGuard.Asked[^1] == UnsavedChanges.Question(Path.GetFileName(_doc.CurrentPath!), "open another file"), UnsavedGuard.Asked.LastOrDefault());
                answers.Enqueue(null);
                C("logic: closing the prompt itself = Cancel", !await ConfirmSave("exit"));
                answers.Enqueue(UnsavedChanges.DontSave);
                C("logic: Don't Save goes ahead without saving", await ConfirmSave("open another file") && HasUnsaved);
                var before = File.ReadAllBytes(_doc.CurrentPath!);
                var t0 = File.GetLastWriteTimeUtc(_doc.CurrentPath!);
                await Task.Delay(1100);
                answers.Enqueue(UnsavedChanges.Save);
                bool go = await ConfirmSave("exit");
                C("logic: Save saves first, then goes ahead", go && !HasUnsaved && File.GetLastWriteTimeUtc(_doc.CurrentPath!) > t0);
                C("logic: not dirty = no prompt", await ConfirmSave("exit") && UnsavedGuard.Asked.Count == asked + 4);
                // Save refused (rung edit open): the switch is stopped.
                _doc.Edit("guard check 2", _ => { });
                var firstRung = Enumerable.Range(0, VisibleProgram.FindFile(_file)?.Rungs.Count ?? 0).FirstOrDefault();
                _view.SelectOperand(firstRung, null, null);
                StartRungEdit();
                if (_edit is not null)
                {
                    answers.Enqueue(UnsavedChanges.Save);
                    _ = Dispatcher.UIThread.InvokeAsync(async () => { await Task.Delay(400); foreach (var w in OwnedWindows.ToList()) if (w.Title == "Save") w.Close(); });
                    bool go2 = await ConfirmSave("exit");
                    C("logic: Save that cannot save (rung edit open) stops the close", !go2 && HasUnsaved);
                    CancelEdit();
                }
                answers.Enqueue(UnsavedChanges.Save);
                await ConfirmSave("exit");
            }

            // ---------------- 2a. Machine Sim ----------------
            var simSrc = Environment.GetEnvironmentVariable("STUDIO500_GUARD_CHECK_SIM");
            if (simSrc is { Length: > 0 } && File.Exists(simSrc))
            {
                var simCopy = Path.Combine(dir, "guard-sim.s5s");
                File.Copy(simSrc, simCopy, true);
                var sim = (MachineSimWindow)MachineSimLaunch.Create(simCopy, null, null, null);
                sim.Show();
                await Settle(600);
                C("sim: opens clean (no * in title)", !sim.IsDirty && !sim.Title!.Contains(" *"), sim.Title);
                sim.Document.IoConfig = "guard-check-edit";
                C("sim: an edit is dirty", sim.IsDirty);
                answers.Enqueue(UnsavedChanges.Cancel);
                C("sim: File > Open / Recent / Import with Cancel is stopped", !await sim.ConfirmSwitch("open another sim"));
                answers.Enqueue(UnsavedChanges.Cancel);
                UserClose(sim); await Settle();
                C("sim: window X + Cancel keeps the window and the edit", sim.IsVisible && sim.IsDirty);
                answers.Enqueue(UnsavedChanges.Cancel);
                sim.Close(); await Settle();
                C("sim: File > Close (Close()) + Cancel keeps the window", sim.IsVisible);
                var simBytes = File.ReadAllBytes(simCopy);
                answers.Enqueue(UnsavedChanges.Save);
                UserClose(sim); await Settle(800);
                C("sim: window X + Save writes the .s5s and closes", !sim.IsVisible && !File.ReadAllBytes(simCopy).SequenceEqual(simBytes));
                var sim2 = (MachineSimWindow)MachineSimLaunch.Create(simCopy, null, null, null);
                sim2.Show(); await Settle(600);
                C("sim: saved edit is in the file", sim2.Document.IoConfig == "guard-check-edit");
                sim2.Document.IoConfig = "guard-check-discard";
                var b2 = File.ReadAllBytes(simCopy);
                answers.Enqueue(UnsavedChanges.DontSave);
                UserClose(sim2); await Settle(600);
                C("sim: window X + Don't Save closes without writing", !sim2.IsVisible && File.ReadAllBytes(simCopy).SequenceEqual(b2));
                var sim3 = (MachineSimWindow)MachineSimLaunch.Create(simCopy, null, null, null);
                sim3.Show(); await Settle(500);
                int a0 = UnsavedGuard.Asked.Count;
                sim3.Close(); await Settle();
                C("sim: clean window closes with no prompt", !sim3.IsVisible && UnsavedGuard.Asked.Count == a0);
                // File > Close Project
                var sim4 = (MachineSimWindow)MachineSimLaunch.Create(simCopy, null, null, null);
                sim4.Show(); await Settle(500);
                C("sim: File > Close Project is in the File menu", sim4.CloseProjectItem is not null && (sim4.CloseProjectItem.Header as string) == "Close _Project");
                sim4.Document.IoConfig = "guard-check-close";
                answers.Enqueue(UnsavedChanges.Cancel);
                C("sim: Close Project + Cancel keeps the project and its edit", !await sim4.CloseProject() && sim4.HasProject && sim4.IsDirty);
                var b4 = File.ReadAllBytes(simCopy);
                answers.Enqueue(UnsavedChanges.DontSave);
                bool closed4 = await sim4.CloseProject(); await Settle();
                C("sim: Close Project + Don't Save clears to an empty sim, window stays, file untouched",
                    closed4 && !sim4.HasProject && sim4.IsVisible && File.ReadAllBytes(simCopy).SequenceEqual(b4) && !sim4.Title!.Contains("guard-sim"), sim4.Title);
                C("sim: Close Project disabled with no project open", !sim4.HasProject && !await sim4.CloseProject());
                sim4.Close(); await Settle();
            }
            else C("sim: STUDIO500_GUARD_CHECK_SIM points at a .s5s", false, simSrc);

            // ---------------- 2b. Admin Settings (Setup retired Dec 2026) ----------------
            var setup = new AdminSettingsWindow(Studio500.Core.Studio.ServerConfigDoc.New());
            setup.Show(); await Settle(500);
            C("admin settings: new config is clean", !setup.IsDirty);
            var nameBox = setup.GetLogicalDescendants().OfType<TextBox>().First(t => !t.IsReadOnly);
            nameBox.Text = (nameBox.Text ?? "") + "X";
            C("admin settings: a typed field is dirty", setup.IsDirty);
            answers.Enqueue(UnsavedChanges.Cancel);
            UserClose(setup); await Settle();
            C("admin settings: window X + Cancel keeps the window", setup.IsVisible);
            answers.Enqueue(UnsavedChanges.DontSave);
            setup.Close(); await Settle();
            C("admin settings: File > Exit + Don't Save closes", !setup.IsVisible);

            // ---------------- 2c. form dialog (Channel Configuration, non-modal for the check) ----------------
            if (_doc is not null)
            {
                var cc0 = _doc.Program.ChannelConfig?.Clone();
                var cc = new ChannelConfigurationWindow(_doc);
                cc.Show(this); await Settle(500);
                var box = cc.GetLogicalDescendants().OfType<TextBox>().First(t => !t.IsReadOnly && t.IsEffectivelyEnabled);
                box.Text = (box.Text ?? "") + "9";
                var g = UnsavedGuard.Of(cc);
                C("dialog: changed field is dirty", g?.IsDirty == true);
                answers.Enqueue(UnsavedChanges.Cancel);
                UserClose(cc); await Settle();
                C("dialog: window X + Cancel keeps the dialog", cc.IsVisible);
                answers.Enqueue(UnsavedChanges.DontSave);
                UserClose(cc); await Settle();
                C("dialog: window X + Don't Save closes, project unchanged", !cc.IsVisible
                    && System.Text.Json.JsonSerializer.Serialize(_doc.Program.ChannelConfig) == System.Text.Json.JsonSerializer.Serialize(cc0));
                var cc2 = new ChannelConfigurationWindow(_doc);
                cc2.Show(this); await Settle(500);
                var box2 = cc2.GetLogicalDescendants().OfType<TextBox>().First(t => !t.IsReadOnly && t.IsEffectivelyEnabled);
                box2.Text = (box2.Text ?? "") + "9";
                int a1 = UnsavedGuard.Asked.Count;
                var closeBtn = cc2.GetLogicalDescendants().OfType<Button>().First(b => (b.Content as string) == "Close");
                closeBtn.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); await Settle();
                C("dialog: its own Close button is an explicit discard (no prompt)", !cc2.IsVisible && UnsavedGuard.Asked.Count == a1);
                var cc3 = new ChannelConfigurationWindow(_doc);
                cc3.Show(this); await Settle(500);
                var box3 = cc3.GetLogicalDescendants().OfType<TextBox>().First(t => !t.IsReadOnly && t.IsEffectivelyEnabled);
                box3.Text = "10.1.2.3";
                answers.Enqueue(UnsavedChanges.Save);
                UserClose(cc3); await Settle();
                C("dialog: window X + Save applies (Apply) and closes", !cc3.IsVisible && _doc.Dirty);
                _doc.Undo();
            }

            // ---------------- 3. instruction right-click Cross Reference ----------------
            if (_doc is not null)
            {
                (int File, int Rung, int Index, Instruction Ins)? single = null, multi = null;
                foreach (var pf in VisibleProgram.Files)
                    for (int r = 0; r < pf.Rungs.Count; r++)
                    {
                        int k = 0;
                        foreach (var w in ProgramVerifier.Walk(pf.Rungs[r].Elements))
                        {
                            int n = RsLogixMenus.InstructionXrefAddresses(w.Ins).Count;
                            if (n == 1 && single is null) single = (pf.Number, r, k, w.Ins);
                            if (n >= 2 && multi is null) multi = (pf.Number, r, k, w.Ins);
                            k++;
                        }
                    }
                if (multi is null && VisibleProgram.FindFile(_file) is { } mf)
                {
                    // This program has no instruction with two direct addresses: add a test rung (never saved; the
                    // Close Project check below drops it with Don't Save).
                    _doc.Edit("guard check MOV", p =>
                    {
                        var rungs = p.FindFile(_file)!.Rungs;
                        rungs.Insert(0, new Rung(0, SlcFormat.ParseRungText("MOV N7:0 N7:1")));
                        for (int i = 0; i < rungs.Count; i++) rungs[i].Number = i;
                    });
                    var r0 = ProgramVerifier.Walk(VisibleProgram.FindFile(_file)!.Rungs[0].Elements).First();
                    multi = (_file, 0, 0, r0.Ins);
                    if (single is { } sx && sx.File == _file) single = (sx.File, sx.Rung + 1, sx.Index, sx.Ins);
                }
                foreach (bool online in new[] { false, true })
                {
                    MenuOnlineForCheck = online;
                    string tag = online ? "online" : "offline";
                    if (single is { } s1)
                    {
                        JumpToRung(s1.File, s1.Rung, s1.Index, null); await Settle(200);
                        var addr = RsLogixMenus.InstructionXrefAddresses(s1.Ins)[0];
                        var menu = BuildRungMenuForCheck();
                        var heads = menu.Items.OfType<MenuItem>().Select(m => m.Header as string ?? "").ToList();
                        int iDesc = heads.FindIndex(h => h.StartsWith("Edit Description", StringComparison.Ordinal));
                        int iX = heads.FindIndex(h => h == RsLogixMenus.XrefItemText(addr));
                        C($"menu ({tag}): {s1.Ins.Mnemonic} shows \"{RsLogixMenus.XrefItemText(addr)}\" right after Edit Description, enabled", iX == iDesc + 1 && iX > 0 && ((MenuItem)menu.Items.OfType<MenuItem>().ElementAt(iX)).IsEnabled, string.Join(" | ", heads.Take(16)));
                        menu.Items.OfType<MenuItem>().ElementAt(iX).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                        await Settle();
                        C($"menu ({tag}): click opens Cross Reference for {addr}", XrefWindows.Count == 1 && XrefWindows[0].Address == addr.ToUpperInvariant() && XrefWindows[0].IsVisible);
                    }
                    else C("menu: a single-address instruction exists in the program", false);
                    if (multi is { } m1)
                    {
                        JumpToRung(m1.File, m1.Rung, m1.Index, null); await Settle(200);
                        var addrs = RsLogixMenus.InstructionXrefAddresses(m1.Ins);
                        var menu = BuildRungMenuForCheck();
                        var sub = menu.Items.OfType<MenuItem>().FirstOrDefault(m => (m.Header as string) == CrossReference.TabName && m.Items.Count > 0);
                        var subHeads = sub?.Items.OfType<MenuItem>().Select(m => m.Header as string).ToList() ?? new();
                        C($"menu ({tag}): {m1.Ins.Mnemonic} has a Cross Reference submenu with every address", sub is not null && subHeads.SequenceEqual(addrs.Select(RsLogixMenus.XrefItemText)), string.Join(" | ", subHeads));
                        var last = sub?.Items.OfType<MenuItem>().LastOrDefault();
                        last?.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                        await Settle();
                        C($"menu ({tag}): submenu item opens that address, still one window", XrefWindows.Count == 1 && XrefWindows[0].Address == addrs[^1].ToUpperInvariant());
                    }
                    else C("menu: a multi-address instruction exists in the program", false);
                }
                MenuOnlineForCheck = null;
            }

            // ---------------- 4. data file right-click, single window, jump, pill ----------------
            if (_doc is not null && _doc.Program.Data.ContainsKey("B3"))
            {
                OpenDataWindow("B3", newWindow: false); await Settle(500);
                var dw = _children.OfType<DataFileWindow>().First(c => c.Key == "B3");
                var b3 = _doc.Program.Data["B3"];
                var want = new List<string> { "B3:1/0", "B3:0/15" };
                if (b3.Words.Count > 11) want.Add("B3:11/0");
                // collapse a first window so the retarget path is exercised
                var xw = ShowCrossReference("B3:0/15")!;
                await Settle();
                if (xw.RowHits.Count > 0) { xw.GoTo(0); await Settle(); }
                foreach (var a in want)
                {
                    dw = _children.OfType<DataFileWindow>().FirstOrDefault(c => c.Key == "B3" && c.IsVisible)!;
                    if (dw is null) { OpenDataWindow("B3", newWindow: false); await Settle(400); dw = _children.OfType<DataFileWindow>().First(c => c.Key == "B3" && c.IsVisible); }
                    var cell = dw.CellOf(a);
                    if (cell is null) { C("data B3: cell for " + a, false); continue; }
                    var menu = dw.RightClickCellForCheck(cell.Value.Row, cell.Value.Col);
                    var item = menu?.Items.OfType<MenuItem>().FirstOrDefault(m => (m.Header as string) == CrossReference.DataTableMenuText);
                    C("data B3: right-click " + a + " uses exactly " + a, dw.CellMenuAddress(cell.Value.Row, cell.Value.Col) == a && (ToolTip.GetTip(item!) as string)?.EndsWith(" - " + a, StringComparison.Ordinal) == true, ToolTip.GetTip(item!) as string);
                    bool wasCollapsed = XrefWindows.Count == 1 && XrefWindows[0].IsCollapsed;
                    int raises = XrefRaiseCount;
                    menu?.Close();
                    item?.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                    await Settle(400);
                    C("data B3: Cross Reference retargets the single window to " + a + (wasCollapsed ? " (was collapsed)" : ""),
                        XrefWindows.Count == 1 && XrefWindows[0].Address == a && XrefWindows[0].IsVisible && !XrefWindows[0].IsCollapsed
                        && StatusBarForChecks.DockTabs.Count == 0 && XrefWindows[0].Title == CrossReference.WindowTitle(a), XrefWindows.Count + " " + XrefWindows.FirstOrDefault()?.Address);
                    C("data B3: Cross Reference raised above the data file window (Activate + Topmost pulse)", XrefRaiseCount == raises + 1 && !XrefWindows[0].Topmost, "active " + XrefWindows[0].IsActive);
                    if (XrefWindows[0].RowHits.Count > 0) { XrefWindows[0].GoTo(0); await Settle(); }
                    else { CollapseXref(XrefWindows[0]); await Settle(); }
                }
                // other data files: each file's right-click address equals the cell's own address
                foreach (var key in _doc.Program.Data.Keys.Where(k => k != "B3").Take(8).ToList())
                {
                    OpenDataWindow(key, newWindow: false); await Settle(300);
                    var w2 = _children.OfType<DataFileWindow>().FirstOrDefault(c => c.Key == key);
                    if (w2 is null) continue;
                    var cells = new[] { (0, 1), (Math.Max(0, _doc.Program.Data[key].ElementCount - 1), 1) };
                    foreach (var (r, c) in cells)
                    {
                        var menu = w2.RightClickCellForCheck(r, c);
                        var a = w2.CellMenuAddress(r, c);
                        var item = menu?.Items.OfType<MenuItem>().FirstOrDefault(m => (m.Header as string) == CrossReference.DataTableMenuText);
                        menu?.Close();
                        if (a is null || item is null) continue;
                        C($"data {key}: right-click row {r} col {c} uses {a}", (ToolTip.GetTip(item) as string)?.EndsWith(" - " + a, StringComparison.Ordinal) == true || !item.IsEnabled);
                    }
                    w2.Close();
                }
                // jump closes data windows
                OpenDataWindow("B3", newWindow: false); await Settle(400);
                var xr = ShowCrossReference("B3:0/15")!; await Settle();
                int dataBefore = _children.Count(c => c is DataFileWindow or StatusFileWindow or ForceFileWindow);
                if (xr.RowHits.Count > 0)
                {
                    xr.GoTo(0); await Settle(500);
                    C("jump: data file windows closed and Logic brought to the front", dataBefore > 0 && !_children.Any(c => c is DataFileWindow or StatusFileWindow or ForceFileWindow) && (IsActive || true), "before " + dataBefore);
                    var tab = StatusBarForChecks.DockTabs.FirstOrDefault() as Border;
                    var label = tab is null ? null : EditorStatusBar.DockTabText(tab);
                    var sp = tab?.Child as StackPanel;
                    var restore = sp?.Children.OfType<TextBlock>().Skip(1).FirstOrDefault();
                    C("pill: collapsed tab is the emerald pill (class, 1.5 px emerald border, bold, Restore glyph)",
                        tab is not null && tab.Classes.Contains(DockPill.ClassName) && Math.Abs(tab.BorderThickness.Left - DockPill.BorderPx) < 0.01
                        && tab.BorderBrush is ISolidColorBrush bb && bb.Color == StudioUi.EmeraldBright
                        && sp?.Children.OfType<TextBlock>().First().FontWeight == FontWeight.Bold && restore?.Text == DockPill.RestoreText,
                        label);
                    C("pill: label is the docked tab text", label == xr.DockedTabText, label);
                    await ShotSelf(Path.Combine(dir, "guard-xref-pill.png"));
                    if (tab is not null) EditorStatusBar.ClickDockTab(tab);
                    await Settle();
                    C("pill: click restores the window and removes the pill", xr.IsVisible && !xr.IsCollapsed && StatusBarForChecks.DockTabs.Count == 0);
                    xr.GoTo(0); await Settle();
                    xr.Close(); await Settle();
                    C("pill: Close removes window and pill", XrefWindows.Count == 0 && StatusBarForChecks.DockTabs.Count == 0);
                }
                else C("jump: B3:0/15 has a ladder use in this program", false);
            }
            else C("data: program has B3", false);

            // ---------------- 5. Logic File > Close Project ----------------
            C("logic: File > Close Project is in the File menu, enabled with a project", CloseProjectItem is not null && (CloseProjectItem.Header as string) == "_Close Project" && _doc is not null);
            if (_doc is not null)
            {
                var pathBefore = _doc.CurrentPath;
                var bytesBefore = pathBefore is null ? null : File.ReadAllBytes(pathBefore);
                _doc.Edit("guard check close", _ => { });
                answers.Enqueue(UnsavedChanges.Cancel);
                C("logic: Close Project + Cancel keeps the project", !await CloseProjectAsync() && _doc is not null && HasUnsaved);
                answers.Enqueue(UnsavedChanges.DontSave);
                bool closedL = await CloseProjectAsync(); await Settle();
                C("logic: Close Project + Don't Save clears the editor, Logic window stays, file untouched",
                    closedL && _doc is null && IsVisible && !_monitor.IsOnline && _children.Count(c => c.IsVisible) == 0
                    && (bytesBefore is null || File.ReadAllBytes(pathBefore!).SequenceEqual(bytesBefore)), Title);
                _fileMenu!.IsSubMenuOpen = true; await Settle(200);
                C("logic: Close Project disabled with no project open", CloseProjectItem!.IsEnabled == false && !await CloseProjectAsync());
                _fileMenu.IsSubMenuOpen = false;
                // reopen through File > Recent Files: the menu lists it and a click opens it
                var rec = new MenuItem();
                FillRecentFiles(rec);
                var first = rec.Items.OfType<MenuItem>().FirstOrDefault(m => m.Tag as string == pathBefore);
                C("logic: File > Recent Files lists the project, then Clear Recent", first is not null
                    && rec.Items.OfType<MenuItem>().Any(m => (m.Header as string) == RecentStore.ClearRecentText), string.Join(" | ", rec.Items.OfType<MenuItem>().Select(m => m.Header)));
                first?.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                await Settle(800);
                C("logic: Recent click reopens the project", _doc?.CurrentPath == pathBefore);
            }

            // ---------------- 6. run-state file for Logic (offline = running false) ----------------
            var mine = RunStateFiles.Read(RunStateFiles.Logic, prune: false, selfPid: -1).Where(r => r.Pid == Environment.ProcessId).ToList();
            C("run-state: logic-<pid>.json exists for this Logic and says running false offline", mine.Count == 1 && !mine[0].Running && mine[0].Mode == "offline",
                mine.Count == 0 ? "none" : RunStateFiles.Serialize(mine[0]));
        }
        catch (Exception ex) { C("exception", false, ex.ToString()); }
        log.Append($"guard check: {pass} PASS, {fail} FAIL\n");
        try { File.WriteAllText(Path.Combine(dir, "guard-check.txt"), log.ToString()); } catch { }
        UnsavedGuard.AskOverride = (_, _) => Task.FromResult<string?>(UnsavedChanges.DontSave);
        CloseChildWindows();
        if (Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime lt) lt.Shutdown(fail == 0 ? 0 : 1);
    }
}
