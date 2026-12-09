// Copyright (c) Bartlow Enterprises. All rights reserved.
// Logic 1.7.6: right-click Cross Reference (ladder operand menu and data file tables) and jump to rung.
// RSLogix 500 help 199661 / 199684 / 199662 / 209037, LG500-GR002J-EN-E p. 54 (see Studio500.Ladder/CrossReference.cs).
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Studio500.Ladder;

namespace Studio500.Desktop;

public sealed partial class MainWindow
{
    /// <summary>Box check aid (like STUDIO500_SHOW_FILE_MENU): "ADDRESS|OUTDIR|ROW|DATAKEY" opens Cross Reference for ADDRESS
    /// through the operand menu path, saves screenshots, clicks row ROW, records where the editor went, then runs the
    /// data file path (DATAKEY window, right-click menu item) and exits. Offline only; writes only into OUTDIR.</summary>
    internal const string XrefCheckEnv = "STUDIO500_XREF_CHECK";

    /// <summary>Open the Cross Reference window for one address (ladder operand menu, ladder instruction menu or a data file
    /// table). Logic 1.7.9: there is only ever ONE Cross Reference window. A second request reuses it
    /// (retargeted to the new address, brought back from its docked tab if collapsed), any stray extra window is closed, and
    /// the window is raised above every open data file window (Activate plus a one-shot Topmost pulse).</summary>
    internal CrossReferenceWindow? ShowCrossReference(string addr)
    {
        if (_doc is null || string.IsNullOrWhiteSpace(addr)) return null;
        var all = _children.OfType<CrossReferenceWindow>().ToList();
        var w = all.FirstOrDefault();
        foreach (var extra in all.Skip(1)) extra.Close();
        if (w is not null)
        {
            if (_xrefTabs.Remove(w, out var tab)) _statusBar.RemoveDockTab(tab);
            w.IsCollapsed = false;
            w.Retarget(addr);
            if (!_children.Contains(w)) _children.Add(w);
            if (!w.IsVisible) w.Show();
        }
        else
        {
            w = new CrossReferenceWindow(() => VisibleProgram, addr, h => { HideDataWindowsForJump(); JumpToRung(h.File, h.Rung, h.Instruction, h.Address, h.Mnemonic); });
            w.CollapseRequested += CollapseXref;
            var made = w;
            w.Closed += (_, _) => { if (_xrefTabs.Remove(made, out var t2)) _statusBar.RemoveDockTab(t2); };
            ShowChild(w);
        }
        RaiseAboveDataWindows(w);
        _status.Text = w.Result.Error is null
            ? CrossReference.TabName + " " + w.Address + ": " + w.Result.Exact.Count + " found"
            : CrossReference.TabName + " " + w.Address + ": " + w.Result.Error;
        return w;
    }

    /// <summary>The Cross Reference window (at most one), for checks.</summary>
    internal IReadOnlyList<CrossReferenceWindow> XrefWindows => _children.OfType<CrossReferenceWindow>().ToList();

    /// <summary>Data file, S2 status and force windows are owned by Logic like Cross Reference; a sibling can stay above a
    /// newly shown window on some window managers. Activate, then pulse Topmost so it lands on top.</summary>
    internal static int XrefRaiseCount;
    static void RaiseAboveDataWindows(Window w)
    {
        XrefRaiseCount++;
        w.Activate();
        w.Topmost = true;
        Dispatcher.UIThread.Post(() => { w.Topmost = false; w.Activate(); }, DispatcherPriority.Background);
    }

    /// <summary>Logic 1.7.9: a jump from Cross Reference closes the open data file, S2 status and force
    /// windows (their edits are already in the project; nothing is lost) and brings the ladder to the front.</summary>
    internal int HideDataWindowsForJump()
    {
        var data = _children.Where(c => c is DataFileWindow or StatusFileWindow or ForceFileWindow).ToList();
        foreach (var d in data) d.Close();
        Activate();
        return data.Count;
    }

    // ---------------- Logic 1.7.7: fold Cross Reference into a docked status bar tab after a jump ----------------
    readonly Dictionary<CrossReferenceWindow, Control> _xrefTabs = new();

    /// <summary>Docked Cross Reference tabs now shown, by window (checks).</summary>
    internal IReadOnlyDictionary<CrossReferenceWindow, Control> XrefTabs => _xrefTabs;
    internal EditorStatusBar StatusBarForChecks => _statusBar;

    /// <summary>After a double-click / Go to Rung jump: hide the window (not closed) and show "Cross Reference: ADDR (N)" in
    /// the status bar. Logic keeps focus on the rung it jumped to.</summary>
    internal void CollapseXref(CrossReferenceWindow w)
    {
        if (_xrefTabs.Remove(w, out var old)) _statusBar.RemoveDockTab(old);
        w.IsCollapsed = true;
        w.Hide();
        _xrefTabs[w] = _statusBar.AddDockTab(w.DockedTabText, CrossReference.DockedTabTip, () => RestoreXref(w));
        Activate();
    }

    /// <summary>Docked tab click: bring the Cross Reference window back (same rows and selection) and remove the tab.</summary>
    internal void RestoreXref(CrossReferenceWindow w)
    {
        if (_xrefTabs.Remove(w, out var tab)) _statusBar.RemoveDockTab(tab);
        w.IsCollapsed = false;
        if (!_children.Contains(w)) _children.Add(w);
        w.Show();
        w.Activate();
    }

    /// <summary>Go to a program file and rung: switch the file if needed, select the instruction (and its operand), and
    /// scroll the rung into view. Used by Cross Reference rows (click, double-click, Go to Rung).</summary>
    internal void JumpToRung(int file, int rung, int instruction, string? address, string? mnemonic = null)
    {
        if (_doc is null) return;
        if (!ApplyJumpSelection(file, rung, instruction, address, mnemonic, out var el)) return;
        ScrollToRung(rung);
        ScrollElementIntoView(rung, el);
        _view.Focus();
        // After a file switch the layout may not be measured yet. CollapseXref also calls Activate() after this method
        // returns, which can take focus off the ladder. Re-apply selection, scroll and focus once the layout is ready
        // and again in the background so the instruction border stays visible.
        void Again()
        {
            ApplyJumpSelection(file, rung, instruction, address, mnemonic, out var again);
            ScrollToRung(rung);
            ScrollElementIntoView(rung, again);
            Activate();
            _view.Focus();
        }
        Dispatcher.UIThread.Post(Again, DispatcherPriority.Loaded);
        Dispatcher.UIThread.Post(Again, DispatcherPriority.Background);
        _status.Text = CrossReference.GoToRungLabel(file, rung) + (address is null ? "" : " (" + address + ")");
    }

    /// <summary>Switch file if needed, resolve the Cross Reference hit to an instruction, and select it. Returns false when the rung is missing.</summary>
    bool ApplyJumpSelection(int file, int rung, int instruction, string? address, string? mnemonic, out LadderElement? el)
    {
        el = null;
        if (_doc is null) return false;
        if (file != _file)
        {
            _file = file;
            BuildTree();
            RefreshCanvas(true);
            FillIssues(false);
        }
        var pf = VisibleProgram.FindFile(_file);
        if (pf is null || rung < 0 || rung >= pf.Rungs.Count)
        {
            _status.Text = "File " + file + " rung " + rung + " is not in the program.";
            return false;
        }
        int at = CrossReference.JumpIndex(pf.Rungs[rung], instruction, mnemonic, address);
        el = at < 0 ? null : ProgramVerifier.Walk(pf.Rungs[rung].Elements).Select(x => (LadderElement)x.Ins).ElementAtOrDefault(at);
        _view.SelectOperand(rung, el, address);
        return true;
    }

    /// <summary>Horizontal scroll so the jumped-to instruction is on screen (wide rungs, high zoom).</summary>
    void ScrollElementIntoView(int rung, LadderElement? el)
    {
        if (el is null || _view.ElementBounds(rung, el) is not { } r) return;
        double x = _scroll.Offset.X, w = _scroll.Viewport.Width;
        if (w <= 0) return;
        if (r.X < x || r.Right > x + w) _scroll.Offset = new Vector(Math.Max(0, r.X - 40), _scroll.Offset.Y);
    }

    /// <summary>True when the rung's top is inside the visible part of the ladder (checks).</summary>
    internal bool RungInView(int rung)
    {
        double top = _view.RungTop(rung);
        double y = _scroll.Offset.Y, h = _scroll.Viewport.Height;
        return h > 0 && top >= y - 1 && top < y + h;
    }

    async void RunXrefCheck(string spec)
    {
        var parts = spec.Split('|');
        string addr = parts[0], dir = parts.Length > 1 ? parts[1] : "xref-check";
        int row = parts.Length > 2 && int.TryParse(parts[2], out var rr) ? rr : 0;
        string? dataKey = parts.Length > 3 ? parts[3] : RsLogixMenus.DataFileKey(addr);
        var log = new System.Text.StringBuilder();
        try
        {
            Directory.CreateDirectory(dir);
            var safe = addr.Replace(':', '_').Replace('/', '_').Replace('.', '_');
            // 1. Ladder operand menu path: the menu item text and the handler it runs.
            var menuText = RsLogixMenus.OperandMenu(addr).Select(i => i.Text).FirstOrDefault(t => t.StartsWith(CrossReference.TabName, StringComparison.Ordinal));
            log.Append("operand menu item: ").Append(menuText).Append('\n');
            var w = ShowCrossReference(addr);
            if (w is null) throw new InvalidOperationException("no program open");
            w.Width = 700; w.Height = 460;
            await Task.Delay(900);
            await Shot(w, Path.Combine(dir, "xref-" + safe + ".png"));
            log.Append(CrossReference.Text(w.Result));
            log.Append("window title: ").Append(w.Title).Append('\n');
            log.Append("rows: ").Append(w.RowHits.Count).Append('\n');
            if (row < w.RowHits.Count)
            {
                var h = w.RowHits[row];
                int before = _file;
                w.Activate(row);
                await Task.Delay(700);
                Dispatcher.UIThread.RunJobs();
                log.Append($"clicked row {row}: {h.Address} {h.Mnemonic} file {h.File} rung {h.Rung}\n");
                log.Append($"editor file before {before} after {_file}; selected rung {_view.SelectedRung}; selected instruction {(_view.SelectedElement as Instruction)?.ToString()}; selected address {_view.SelectedAddress}\n");
                log.Append($"rung top {_view.RungTop(h.Rung):0} scroll {_scroll.Offset.Y:0} viewport {_scroll.Viewport.Height:0} in view {RungInView(h.Rung)}\n");
                log.Append($"JUMP {(_file == h.File && _view.SelectedRung == h.Rung && RungInView(h.Rung) ? "OK" : "FAIL")}\n");
                // 1.7.7: double-click path folds the window into the docked tab; the tab brings it back; Close removes both.
                w.GoTo(row);
                await Task.Delay(400);
                Dispatcher.UIThread.RunJobs();
                bool tabShown = _xrefTabs.TryGetValue(w, out var tabCtl) && _statusBar.DockTabs.Contains(tabCtl);
                string tabText = tabCtl is null ? "" : EditorStatusBar.DockTabText(tabCtl) ?? "";
                log.Append($"COLLAPSE {(w.IsCollapsed && !w.IsVisible && tabShown && tabText == w.DockedTabText ? "OK" : "FAIL")} tab \"{tabText}\"\n");
                await ShotSelf(Path.Combine(dir, "xref-collapsed-tab.png"));
                if (tabCtl is not null) EditorStatusBar.ClickDockTab(tabCtl);
                await Task.Delay(400);
                Dispatcher.UIThread.RunJobs();
                log.Append($"RESTORE {(w.IsVisible && !w.IsCollapsed && !_xrefTabs.ContainsKey(w) && _statusBar.DockTabs.Count == 0 ? "OK" : "FAIL")}\n");
                w.GoTo(row);
                await Task.Delay(300);
                w.Close();
                await Task.Delay(300);
                Dispatcher.UIThread.RunJobs();
                log.Append($"CLOSE {(!_xrefTabs.ContainsKey(w) && _statusBar.DockTabs.Count == 0 ? "OK" : "FAIL")}\n");
                await Task.Delay(200);
                await ShotSelf(Path.Combine(dir, "xref-jump-main.png"));
            }
            // 2. Data file table path: right-click menu in the data file window, item "Cross Reference".
            if (dataKey is not null && _doc is not null && (_doc.Program.Data.ContainsKey(dataKey) || dataKey == "S2"))
            {
                OpenDataWindow(dataKey, newWindow: false);
                await Task.Delay(500);
                Window? dw = dataKey == "S2" ? _children.OfType<StatusFileWindow>().FirstOrDefault() : _children.OfType<DataFileWindow>().FirstOrDefault(c => c.Key == dataKey);
                MenuItem? item = dw switch
                {
                    DataFileWindow d => d.CrossReferenceItemFor(addr),
                    StatusFileWindow s => s.CrossReferenceItemFor(addr),
                    _ => null
                };
                log.Append($"data file {dataKey} window: {(dw is null ? "not opened" : dw.Title)}; menu item: {item?.Header} enabled {item?.IsEnabled}\n");
                int before = _children.OfType<CrossReferenceWindow>().Count();
                item?.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                await Task.Delay(700);
                var x2 = _children.OfType<CrossReferenceWindow>().LastOrDefault();
                log.Append($"data file menu opened Cross Reference: {(x2 is not null && _children.OfType<CrossReferenceWindow>().Count() > before ? x2.Title + ", " + x2.Result.Exact.Count + " found" : "no")}\n");
                if (x2 is not null) await Shot(x2, Path.Combine(dir, "xref-from-datafile-" + safe + ".png"));
            }
            log.Append("DONE\n");
        }
        catch (Exception ex) { log.Append("ERROR ").Append(ex).Append('\n'); }
        try { File.WriteAllText(Path.Combine(dir, "xref-check-" + addr.Replace(':', '_').Replace('/', '_').Replace('.', '_') + ".txt"), log.ToString()); } catch { }
        CloseChildWindows();
        if (Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime lt) lt.Shutdown(0);
    }

    static async Task Shot(Window w, string path)
    {
        Dispatcher.UIThread.RunJobs();
        w.UpdateLayout();
        var scale = Math.Max(1.0, w.RenderScaling);
        int px = Math.Max(1, (int)Math.Ceiling(w.Bounds.Width * scale)), py = Math.Max(1, (int)Math.Ceiling(w.Bounds.Height * scale));
        var bmp = new RenderTargetBitmap(new PixelSize(px, py), new Vector(96 * scale, 96 * scale));
        bmp.Render(w);
        bmp.Save(path);
        await Task.Delay(50);
    }

    Task ShotSelf(string path) => Shot(this, path);
}
