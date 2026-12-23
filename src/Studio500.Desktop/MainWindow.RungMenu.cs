// Copyright (c) Bartlow Enterprises. All rights reserved.
// Rung right-click menu (RSLogix 500 style) and insert/delete rung, matching the WinForms editor.
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Layout;
using Avalonia.Controls.Primitives.PopupPositioning;
using Studio500.Ladder;

namespace Studio500.Desktop;

public sealed partial class MainWindow
{
    const string NotBuiltYet = "not built yet in the Avalonia editor";
    bool _showRungMenu;
    ContextMenu? _openRungMenu;

    void WireRungMenu()
    {
        _view.RungContextRequested += (rung, isEnd, pt) => ShowRungMenu(isEnd, pt);
        _view.OperandContextRequested += (rung, ins, addr, pt) => ShowOperandMenu(ins, addr, pt);
        // Ctrl+E still starts an edit (used in earlier Avalonia builds); WinForms/RSLogix is Ctrl+Shift+E.
        KeyBindings.Add(new KeyBinding { Gesture = new KeyGesture(Key.E, KeyModifiers.Control), Command = new Relay(() => StartRungEdit()) });
        // Escape still cancels (in addition to the WinForms Ctrl+Shift+X on the Edit menu).
        KeyBindings.Add(new KeyBinding { Gesture = new KeyGesture(Key.Escape, KeyModifiers.None), Command = new Relay(() => CancelEdit()) });
    }

    public void ShowRungMenu(bool isEnd, Point? at = null)
    {
        _openRungMenu?.Close();
        var menu = BuildRungMenu(isEnd);
        menu.PlacementTarget = _view;
        if (at is { } pt)
        {
            menu.Placement = PlacementMode.AnchorAndGravity;
            menu.PlacementAnchor = PopupAnchor.TopLeft;
            menu.PlacementGravity = PopupGravity.BottomRight;
            menu.PlacementRect = new Rect(pt.X, pt.Y, 1, 1);
        }
        else
            menu.Placement = PlacementMode.Pointer;
        _openRungMenu = menu;
        menu.Open(_view);
    }

    ContextMenu BuildRungMenu(bool isEnd)
    {
        // a right-click on a branch (a leg's left corner, or the right leg) opens the branch menu (help 199352).
        if (!isEnd && _doc is not null && _view.SelectedElement is Branch && _view.SelectedRung >= 0) return BuildBranchMenu();
        bool hasDoc = _doc is not null;
        bool editing = _edit is not null;
        bool real = hasDoc && !isEnd && _view.SelectedRung >= 0;
        var menu = new ContextMenu();

        bool onlineEdit = _online is not null && _online.Phase != OnlineEditPhase.Idle;
        if (EmulatorEdits)
        {
            // online edits on the emulator (help 199373 / 199379 / 199381).
            var eo = _oe;
            bool local = eo?.HasLocalEdit == true, pend = eo?.Proc.HasEdits == true, testing = eo?.Proc.Testing == true;
            if (local) menu.Items.Add(Act("Accept Rung\tCtrl+Enter", () => _ = AcceptEditAsync(), true));
            else menu.Items.Add(Act("Start Rung Edits\tCtrl+Shift+E", () => StartRungEdit(), real, real ? "Or double-click the rung number" : "Select a rung first (the END rung cannot be edited)"));
            if (local) menu.Items.Add(Act("Cancel Rung Edits\tCtrl+Shift+X", () => _ = CancelEditAsync(), true));
            menu.Items.Add(Act("Test Edits", () => _ = TestEditsAsync(), !local && pend && !testing, "Accept Rung first"));
            menu.Items.Add(Act("Untest Edits", () => _ = UntestEditsAsync(), !local && testing, "Test Edits first"));
            menu.Items.Add(Act("Assemble Edits", () => _ = AssembleEditsAsync(), !local && pend, "Accept Rung first"));
            menu.Items.Add(Act("Cancel Edits", () => _ = CancelEditsAsync(), !local && pend, "No edits present"));
        }
        else if (editing || onlineEdit)
        {
            menu.Items.Add(Act("Accept Rung\tCtrl+Enter", () => _ = AcceptEditAsync(), true));
            if (onlineEdit)
            {
                menu.Items.Add(Act("Test Edits", () => _ = TestEditsAsync(), _online!.Phase == OnlineEditPhase.Accepted));
                menu.Items.Add(Act("Assemble Edits", () => _ = AssembleEditsAsync(), _online.Phase is OnlineEditPhase.Accepted or OnlineEditPhase.Tested));
            }
            menu.Items.Add(Act("Cancel Rung Edit\tCtrl+Shift+X", () => _ = CancelEditAsync(), true));
        }
        else
            menu.Items.Add(Act("Start Rung Edits\tCtrl+Shift+E", () => StartRungEdit(), real, real ? "Or double-click the rung number" : "Select a rung first (the END rung cannot be edited)"));

        menu.Items.Add(new Separator());
        menu.Items.Add(Act("Insert (rung below)\tIns", () => _ = InsertEmptyRung(true), hasDoc));
        menu.Items.Add(Act("Insert rung above", () => _ = InsertEmptyRung(false), hasDoc));
        menu.Items.Add(Act("Append (rung at the end)", () => _ = AppendRung(), hasDoc));
        menu.Items.Add(Act("Delete rung\tCtrl+Del", () => _ = DeleteRung(), real, real ? "Undo with Ctrl+Z" : "Select a rung first (the END rung cannot be deleted)"));
        bool offline = hasDoc && OfflineDoc;
        menu.Items.Add(Act("Insert rung from text...", () => _ = InsertRungFromText(), offline, offline ? "Type the rung (XIC I:0/0 OTE O:0/0); checked as you type. Undo with Ctrl+Z." : OfflineOnly));
        menu.Items.Add(Act("Edit rung comment...", () => _ = EditRungComment(), real,
            real ? "Documentation only. Saved in _RUNGS.txt with Save (Ctrl+S). Undo with Ctrl+Z." : "Select a rung first"));
        menu.Items.Add(Act("Edit rung as text...", () => _ = EditRungAsText(), real && offline, real ? (offline ? "Edit the whole rung as text; checked as you type. Undo with Ctrl+Z." : OfflineOnly) : "Select a rung first (the END rung cannot be edited)"));
        menu.Items.Add(new Separator());
        menu.Items.Add(Act("Cut rung", () => _ = CopyRungs(cut: true), real && offline, real ? (offline ? "Copy the rung, then delete it. Undo with Ctrl+Z." : OfflineOnly) : "Select a rung first (the END rung cannot be cut)"));
        menu.Items.Add(Act("Copy rung", () => _ = CopyRungs(cut: false), real && offline, real ? "Copies the rung (logic, comment, page title) and puts its text on the clipboard" : "Select a rung first"));
        menu.Items.Add(Act("Paste rung", () => _ = PasteRungs(), offline, _rungClip is null ? "Pastes rung text from the clipboard (checked first), above the selected rung" : "Paste the copied " + _rungClip.What + " above the selected rung (or above END)"));
        // Paste puts a copied branch or branch leg in front of the selected instruction (help 199352, 199349).
        if (_insClip is not null) menu.Items.Add(Act("Paste instruction (" + _insClip.Mnemonic + ")", () => PasteInstructionClip(), real && offline, "In front of the selected instruction, or at the end of the rung"));
        menu.Items.Add(_branchClip is null ? Off("Paste", "Copy a branch or branch leg first (for rungs use Paste rung)")
            : Act("Paste\tCtrl+V", () => PasteBranch(), hasDoc && _view.SelectedRung >= 0, "Paste the copied " + _branchClip.What + " in front of the selected instruction"));
        menu.Items.Add(Act("Delete instruction\tDel", () => DeleteInstruction(), editing && _view.SelectedElement is Instruction));
        menu.Items.Add(Act("Edit instruction...", () => _ = EditInstruction(), real));
        bool hasAddr = hasDoc && AddressToEdit() is not null;
        menu.Items.Add(Act("Edit Description...", () => _ = EditAddressDoc(), hasAddr,
            hasAddr ? "Symbol and description. Documentation only; Save (Ctrl+S) writes the .EAS. Undo with Ctrl+Z." : "Right-click an instruction address"));
        AddXrefItems(menu);
        bool canReplace = real && offline && _view.SelectedElement is Instruction ri && InstructionReplace.Candidates(_doc!.Program, ri.Mnemonic).Count > 0;
        menu.Items.Add(Act("Replace instruction...", () => _ = ReplaceInstruction(), canReplace, canReplace ? "Change to another instruction with the same operands (XIC to XIO, TON to RTO, EQU to NEQ ...)" : "Select an instruction that has a same-operand alternative (offline)"));
        menu.Items.Add(Off("Instruction help", "Opens the page from the local RSLogix 500 install (not bundled; not hooked up in the Avalonia editor yet)"));
        menu.Items.Add(new Separator());
        AddNewBranchItems(menu, real);
        menu.Items.Add(new Separator());
        menu.Items.Add(Off("Hide", "not built yet in the offline editor"));
        menu.Items.Add(Off("UnHide", "not built yet in the offline editor"));
        bool menuOnline = MenuOnlineForCheck ?? _monitor.IsOnline;
        menu.Items.Add(Act("Rename", () => ShowProgramFileProps(_file, renameOnly: true), hasDoc && !menuOnline,
            menuOnline ? ProgramFileProperties.OnlineRefused : "Rename this program file (help 215096). Offline only."));
        menu.Items.Add(Act("Verify File", () => VerifyFile(), hasDoc));
        return menu;
    }

    /// <summary>Logic 1.7.9: Cross Reference in the instruction right-click menu, right after Edit Description,
    /// enabled offline and online (it only reads the program). One address: "Cross Reference - ADDR". Several (MOV, EQU,
    /// ADD, ...): a "Cross Reference" submenu with one item per address, the clicked one first.</summary>
    void AddXrefItems(ContextMenu menu)
    {
        var ins = _view.SelectedElement as Instruction;
        var addrs = _doc is null ? Array.Empty<string>() : RsLogixMenus.InstructionXrefAddresses(ins, _view.SelectedAddress);
        if (addrs.Count == 0)
        {
            menu.Items.Add(Off(CrossReference.TabName, ins is null ? "Right-click an instruction" : "This instruction has no data table address to cross reference"));
            return;
        }
        if (addrs.Count == 1)
        {
            var a = addrs[0];
            menu.Items.Add(Act(RsLogixMenus.XrefItemText(a), () => ShowCrossReference(a), true, "Every use of " + a + " in the ladder program files"));
            return;
        }
        var sub = new MenuItem { Header = CrossReference.TabName };
        foreach (var a in addrs)
        {
            var addr = a;
            sub.Items.Add(Act(RsLogixMenus.XrefItemText(addr), () => ShowCrossReference(addr), true, "Every use of " + addr + " in the ladder program files"));
        }
        menu.Items.Add(sub);
    }

    /// <summary>Checks only: build the instruction menu as if online (true) or offline (false); null = the real state.</summary>
    internal bool? MenuOnlineForCheck { get; set; }

    /// <summary>Checks: the instruction menu Logic would show now (online or offline as it is).</summary>
    internal ContextMenu BuildRungMenuForCheck() => BuildRungMenu(false);

    /// <summary>Operand right-click menu in RSLogix order, text and shortcuts (RSLogix capture 2026-11-24).
    /// Online with no online edits: edit items greyed, as captured. Offline: Logic's edit rules (UNCONFIRMED vs RSLogix).
    /// Items Logic does not have are disabled with "Not yet supported".</summary>
    void ShowOperandMenu(Instruction ins, string addr, Point pt)
    {
        try { ShowOperandMenuCore(ins, addr, pt); }
        catch (Exception ex)
        {
            // a menu build problem must never leave the user with no menu. Log it and show the rung menu instead.
            CrashLog.Write("Instruction right-click menu for " + ins.Mnemonic + " " + addr + " failed; rung menu shown instead", ex);
            ShowRungMenu(false, pt);
        }
    }

    /// <summary>Checks only: the last right-click menu Logic opened (null if none).</summary>
    internal ContextMenu? OpenMenuForCheck => _openRungMenu;

    void ShowOperandMenuCore(Instruction ins, string addr, Point pt)
    {
        _openRungMenu?.Close();
        _status.Text = RsLogixMenus.EntryIsValid;
        bool online = _monitor.IsOnline;
        bool onlineEdit = (_online is not null && _online.Phase != OnlineEditPhase.Idle) || _oe?.HasLocalEdit == true;
        bool editing = _edit is not null;
        var menu = new ContextMenu { PlacementTarget = _view, Placement = PlacementMode.AnchorAndGravity,
            PlacementAnchor = PopupAnchor.TopLeft, PlacementGravity = PopupGravity.BottomRight, PlacementRect = new Rect(pt.X, pt.Y, 1, 1) };
        foreach (var it in RsLogixMenus.OperandMenu(addr))
        {
            if (it.IsSeparator) { menu.Items.Add(new Separator()); continue; }
            string name = it.Name.Split(" - ")[0];
            Action? act = name switch
            {
                "Copy" => () => _ = CopyInstruction(ins),
                "Delete" => () => DeleteInstruction(),
                "Edit Symbol" or "Edit Description" => () => _ = EditAddressDoc(),
                "Goto DataTable" => () => GotoDataTable(addr),
                // Logic 1.7.6: help 199661 "right-click and select Cross Reference" (menu text "Cross Reference - N7:0").
                "Cross Reference" => () => ShowCrossReference(addr),
                // Logic 1.11.0: an empty branch to the left / right of this instruction.
                "Insert New Branch" => () => NewBranch(append: false),
                "Paste" when _branchClip is not null => () => PasteBranch(),
                "Append New Branch" => () => NewBranch(append: true),
                _ => null
            };
            bool ruleOk = online && !onlineEdit ? RsLogixMenus.OperandEnabledOnlineNoEdits(it)
                : name == "Delete" ? editing : true;
            if (name == "Goto DataTable" && RsLogixMenus.DataFileKey(addr) is not { } k0) act = null;
            if (name == "Cross Reference" && !CrossReference.TryKey(addr, out _, out _)) act = null;
            var m = new MenuItem { Header = it.Text, InputGesture = SafeGesture(it.Shortcut), IsEnabled = act is not null && ruleOk };
            if (act is null) { ToolTip.SetTip(m, RsLogixMenus.NotYetSupported); ToolTip.SetShowOnDisabled(m, true); }
            else if (!ruleOk) ToolTip.SetTip(m, online ? "Greyed online without online edits (as in RSLogix 500)" : "Start a rung edit first");
            else m.Click += (_, _) => act();
            menu.Items.Add(m);
        }
        // 23 Dec 2026: Toggle Bit for bit addresses, after Goto DataTable and before the force items.
        if (ToggleBitMenuItem(addr) is { } tb) { menu.Items.Add(new Separator()); menu.Items.Add(tb); }
        // Logic 1.9.0: help 199549 / 204756 "Right-click the I/O bit ... Force On or Force Off" / "Remove Force".
        var forceItems = ForceMenuItems(addr).ToList();
        if (forceItems.Count > 0) { menu.Items.Add(new Separator()); foreach (var fi in forceItems) menu.Items.Add(fi); }
        menu.Items.Add(new Separator());
        bool extraOn = StepThroughAccess.ExtrasEnabled(_monitor.IsOnline, _monitor.Identity);
        bool hasBp = _step.HasBitBreakpoint(addr);
        var brk = new MenuItem
        {
            Header = StepThroughAccess.ExtraBreakWhenBitChanges,
            IsEnabled = extraOn,
        };
        ToolTip.SetTip(brk, extraOn
            ? (StepThroughAccess.ExtraLabel + (hasBp ? " (on for " + addr + ")" : " for " + addr))
            : StepThroughAccess.ExtraTooltip);
        ToolTip.SetShowOnDisabled(brk, true);
        if (extraOn) brk.Click += (_, _) => ToggleBitBreakpoint(addr);
        menu.Items.Add(brk);
        _openRungMenu = menu;
        menu.Open(_view);
    }

    /// <summary>Copy puts the instruction's RSLogix text (e.g. "ADD N7:0 N7:1 N7:2") on the clipboard. RSLogix's own
    /// clipboard format is not known. Logic 1.14.0 also keeps the instruction for Paste instruction (rung menu).</summary>
    async Task CopyInstruction(Instruction ins)
    {
        if (_doc is null) return;
        var text = string.Join(" ", Canon.Tokens(new List<LadderElement> { ins }, _doc.Program));
        _insClip = RungClipboard.CopyInstruction(ins);
        if (TopLevel.GetTopLevel(this)?.Clipboard is { } cb) await cb.SetTextAsync(text);
        _status.Text = "Copied " + text + ". Paste instruction is on the rung menu.";
    }

    /// <summary>Goto DataTable: open the data file and select the element (help: data table window).</summary>
    void GotoDataTable(string addr)
    {
        if (RsLogixMenus.DataFileKey(addr) is not { } key || _doc is null) return;
        if (!_doc.Program.Data.ContainsKey(key) && key != "S2") { _status.Text = addr + ": data file " + key + " is not in the project."; return; }
        OpenDataWindow(key, newWindow: false);
        var w = _children.OfType<DataFileWindow>().FirstOrDefault(c => c.Key == key);
        if (w is not null && !w.GotoAddress(addr)) _status.Text = "Opened " + key + "; " + addr + " is not a cell in this view (pick the element or bit by hand).";
    }

    /// <summary>Logic 1.8.1: RSLogix shortcut text to a menu gesture. "Del"/"Ins" become Delete/Insert for the parser
    /// (the RSLogix wording stays in the capture list). A shortcut that still will not parse is logged and dropped, so the
    /// menu always opens.</summary>
    internal static KeyGesture? SafeGesture(string? shortcut)
    {
        if (string.IsNullOrWhiteSpace(shortcut)) return null;
        try { return KeyGesture.Parse(RsLogixMenus.GestureKeyText(shortcut)); }
        catch (Exception ex)
        {
            CrashLog.Write("Menu shortcut '" + shortcut + "' not shown (menu still opens)", ex);
            return null;
        }
    }

    static MenuItem Act(string header, Action act, bool enabled, string? tip = null)
    {
        var m = new MenuItem { Header = header, IsEnabled = enabled };
        if (!string.IsNullOrWhiteSpace(tip)) ToolTip.SetTip(m, tip);
        if (enabled) m.Click += (_, _) => act();
        return m;
    }

    static MenuItem Off(string header, string why)
    {
        var m = new MenuItem { Header = header, IsEnabled = false };
        ToolTip.SetTip(m, why);
        return m;
    }

    async Task<bool> FinishEdit(string why)
    {
        if (_edit is null) return true;
        var ans = await Ui.Ask(this, "Rung edit",
            $"Rung {_edit.Index:0000} is in rung edit mode. {why}\n\nYes: Accept Rung Edit\nNo: Cancel Rung Edit (discard its changes)\nCancel: keep editing",
            "Yes", "No", "Cancel");
        if (ans == "Yes") { AcceptEdit(); return _edit is null; }
        if (ans == "No") { CancelEdit(); return true; }
        return false;
    }

    async Task InsertEmptyRung(bool below)
    {
        if (_doc is null) return;
        if (_monitor.IsOnline && !EmulatorEdits && RealPlcOnlineEditRefusal("Insert Rung") is string realNo) { await MessageBox("Insert Rung", realNo); return; }
        if (EmulatorEdits)
        {
            var vf = VisibleProgram.FindFile(_file);
            if (vf is null) return;
            int at0 = LadderDocument.InsertIndex(vf.Rungs.Count, _view.SelectedRung, below);
            if (EmulatorInsertRung(at0)) { _view.Select(_oe!.LocalIndex, null); RefreshCanvas(true); ScrollToRung(_oe.LocalIndex); }
            return;
        }
        if (!await FinishEdit("Insert a new rung?")) return;
        var f = _doc.Program.FindFile(_file);
        if (f is null) return;
        int at = LadderDocument.InsertIndex(f.Rungs.Count, _view.SelectedRung, below);
        _edit = RungEditSession.StartNew(_doc, _file, at);
        _view.Select(at, null);
        RefreshCanvas(true);
        ScrollToRung(at);
        _status.Text = $"New rung {at:0000} in rung edit mode. Click instructions in the palette (one output), then Accept Rung Edit (Ctrl+Enter).";
    }

    async Task AppendRung()
    {
        if (_doc is null) return;
        if (_monitor.IsOnline && !EmulatorEdits && RealPlcOnlineEditRefusal("Insert Rung") is string realNo) { await MessageBox("Insert Rung", realNo); return; }
        if (EmulatorEdits)
        {
            if (EmulatorInsertRung(-1)) { _view.Select(_oe!.LocalIndex, null); RefreshCanvas(true); ScrollToRung(_oe.LocalIndex); }
            return;
        }
        if (!await FinishEdit("Insert a new rung?")) return;
        var f = _doc.Program.FindFile(_file);
        if (f is null) return;
        int at = f.Rungs.Count;
        _edit = RungEditSession.StartNew(_doc, _file, at);
        _view.Select(at, null);
        RefreshCanvas(true);
        ScrollToRung(at);
        _status.Text = $"New rung {at:0000} in rung edit mode (appended). Accept Rung Edit (Ctrl+Enter) commits it.";
    }

    async Task DeleteRung()
    {
        if (_doc is null) return;
        if (_monitor.IsOnline && !EmulatorEdits && RealPlcOnlineEditRefusal("Delete Rung") is string realNo) { await MessageBox("Delete Rung", realNo); return; }
        if (EmulatorEdits)
        {
            if (_oe is { HasLocalEdit: true, LocalKind: OnlineAcceptKind.Insert } ni && ni.LocalFile == _file && ni.LocalIndex == _view.SelectedRung)
            { EmulatorCancelRungEdits(); return; }
            int sel = _view.SelectedRung;
            var vf = VisibleProgram.FindFile(_file);
            if (vf is null || sel < 0 || sel >= vf.Rungs.Count) { await MessageBox("Delete rung", "Select a rung first (the END rung cannot be deleted)."); return; }
            EmulatorDeleteRung(sel);
            return;
        }
        if (_edit is { IsNew: true } ne && ne.Index == _view.SelectedRung)
        {
            CancelEdit();
            return;
        }
        if (!await FinishEdit("Delete a rung?")) return;
        var f = _doc.Program.FindFile(_file);
        int idx = _view.SelectedRung;
        if (f is null || idx < 0 || idx >= f.Rungs.Count)
        {
            await MessageBox("Delete rung", "Select a rung first (the END rung cannot be deleted).");
            return;
        }
        var ans = await Ui.Ask(this, "Delete rung", $"Delete rung {idx:0000}? (Undo with Ctrl+Z)", "Yes", "No");
        if (ans != "Yes") return;
        try { _doc.Edit("Delete rung", p => LadderDocument.DeleteRung(p, _file, idx)); }
        catch (Exception ex)
        {
            await MessageBox("Delete rung", ex.Message);
            return;
        }
        int next = Math.Min(idx, (_doc.Program.FindFile(_file)?.Rungs.Count ?? 1) - 1);
        RefreshCanvas(true);
        BuildTree();
        if (next >= 0) _view.Select(next, null);
    }

    void ScrollToRung(int index)
    {
        _scroll.Offset = new Vector(_scroll.Offset.X, Math.Max(0, _view.RungTop(index) - 24));
    }

    void OpenRungMenuForShot()
    {
        if (_doc is null) return;
        // Rung 0001 is visible under the comments in BENCH_R0 LAD 2.
        int n = _doc.Program.FindFile(_file)?.Rungs.Count ?? 0;
        if (n <= 0) return;
        int r = n > 1 ? 1 : 0;
        _view.Select(r, null);
        ScrollToRung(r);
        ShowRungMenu(false, _view.RungMenuPoint(r));
    }


    string? AddressToEdit()
    {
        if (!string.IsNullOrEmpty(_view.SelectedAddress)) return _view.SelectedAddress;
        if (_view.SelectedElement is Instruction ins)
            return ins.Operands.FirstOrDefault(o => o.IsAddress)?.Text();
        return null;
    }

    async Task EditAddressDoc()
    {
        if (_doc is null) return;
        if (!await FinishEdit("Edit the address description?")) return;
        var addr = AddressToEdit();
        if (addr is null)
        {
            await MessageBox("Edit Description", "Right-click an instruction address (or select an instruction that has one).");
            return;
        }
        var dlg = new AddressDocWindow(_doc.Program, addr);
        var ok = await dlg.ShowDialog<bool?>(this);
        if (ok != true || !dlg.Confirmed) return;
        var (oldSym, oldDesc) = AddressAssist.ExactDocs(_doc.Program, addr);
        var symbol = dlg.Symbol;
        var lines = dlg.Description;
        if (string.Equals((symbol ?? "").Trim().ToUpperInvariant(), oldSym, StringComparison.Ordinal)
            && lines.SequenceEqual(oldDesc))
            return;
        _doc.Edit("Doc " + addr, p => LadderDocument.SetAddressDoc(p, addr, symbol, lines));
        _status.Text = addr + ": documentation updated. Save (Ctrl+S) writes the .EAS. Undo with Ctrl+Z.";
    }

    async Task EditRungComment()
    {
        if (_doc is null) return;
        if (!await FinishEdit("Edit the rung comment?")) return;
        var f = _doc.Program.FindFile(_file);
        int idx = _view.SelectedRung;
        if (f is null || idx < 0 || idx >= f.Rungs.Count)
        {
            await MessageBox("Edit rung comment", "Select a rung first (the END rung has no comment).");
            return;
        }
        var rung = f.Rungs[idx];
        var dlg = new RungCommentWindow(idx, rung.Comment, rung.Title);
        var ok = await dlg.ShowDialog<bool?>(this);
        if (ok != true || !dlg.Confirmed) return;
        var next = dlg.Value;
        var nextTitle = dlg.PageTitle;
        var prev = rung.Comment ?? "";
        var prevTitle = rung.Title ?? "";
        bool commentSame = string.Equals((next ?? "").Trim(), prev.Trim(), StringComparison.Ordinal);
        bool titleSame = string.Equals((nextTitle ?? "").Trim(), prevTitle.Trim(), StringComparison.Ordinal);
        if (commentSame && titleSame) return;
        _doc.Edit("Rung comment / page title", p =>
        {
            if (!commentSame) LadderDocument.SetComment(p, _file, idx, next);
            if (!titleSame) LadderDocument.SetPageTitle(p, _file, idx, nextTitle);
        });
        _status.Text = $"Rung {idx:0000} comment or page title updated. Save (Ctrl+S) writes it with the program. Undo with Ctrl+Z.";
    }
}
