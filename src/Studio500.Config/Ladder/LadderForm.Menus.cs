// Copyright (c) Bartlow Enterprises. All rights reserved.
// RSLogix 500 style menus, tree context menus, status panel, tabbed instruction bar, child windows and
// Window > Arrange for the OFFLINE ladder editor (the owner's review notes, 2026-11-23 1:15-1:30 PM ET).
// PLC-facing items exist but are disabled ("requires Engineer login"). No network code.
using Studio500.Ladder;

namespace Studio500.Config.Ladder;

public sealed partial class LadderForm
{
    const string DataFolderTag = "#data", ProgramFolderTag = "#prog", ControllerPropsTag = "#ctlprops", StatusTag = "#status", ForceOTag = "#forceO", ForceITag = "#forceI";
    SplitContainer? _center, _right;
    readonly TabControl _tabBar = new() { Dock = DockStyle.Fill };
    readonly ToolStripMenuItem _viewTabs = new("&Tabbed Instruction Bar", null, null, Keys.Alt | Keys.D3) { CheckOnClick = true, Checked = true };
    readonly ToolStripMenuItem _viewPalette = new("Instruction &Palette", null, null, Keys.Alt | Keys.D4) { CheckOnClick = true, Checked = true };
    readonly ToolStripMenuItem _viewResults = new("&Results", null, null, Keys.Alt | Keys.D1) { CheckOnClick = true, Checked = true };
    readonly ToolStripMenuItem _windowMenu = new("&Window");
    readonly Label _stMode = new(), _stForces = new(), _stEdits = new(), _stForcesEnabled = new(), _stDriver = new();
    readonly List<Form> _children = new();
    string _find = ""; (int File, int Rung)? _lastFind;
    string? _paletteFor;

    // ---------------- menus ----------------
    MenuStrip BuildMenus()
    {
        var menu = new MenuStrip();
        _accept.Click += (_, _) => AcceptEdit(); _cancel.Click += (_, _) => CancelEdit();
        _undo.ShortcutKeys = Keys.Control | Keys.Z; _undo.Click += (_, _) => UndoAny();
        _redo.ShortcutKeys = Keys.Control | Keys.Y; _redo.Click += (_, _) => RedoAny();
        ToolStripMenuItem I(string t, Action a, Keys k = Keys.None, string? tip = null) { var m = new ToolStripMenuItem(t, null, (_, _) => a(), k); if (tip is not null) m.ToolTipText = tip; return m; }
        ToolStripSeparator S() => new();
        var nb = Gate.NotBuilt;

        var file = new ToolStripMenuItem("&File");
        file.DropDownItems.AddRange(new ToolStripItem[] {
            Gate.Off("&New", nb, Keys.Control | Keys.N),
            I("&Open .SLC...", OpenSlcDialog, Keys.Control | Keys.O),
            I("Open &upload folder...", OpenFolderDialog),
            I("Load &documentation (.EAS, RUNGS.txt)...", LoadDocsDialog),
            I("&Reference upload folder for binary check...", ReferenceFolderDialog),
            I("&Close", () => Close()), S(),
            I("&Save", SaveAs, Keys.Control | Keys.S, "Source files are never overwritten: Save asks for a new .SLC file (Save As)."),
            I("Save &As .SLC...", SaveAs, Keys.Control | Keys.Shift | Keys.S),
            _embed,
            Gate.Off("&Backup Project", nb, Keys.Control | Keys.B),
            Gate.Off("Load Workspace...", nb), Gate.Off("Save Workspace...", nb), Gate.Off("Source Control", nb), S(),
            I("&Export rung bytes for review...", ExportBinary), S(),
            Gate.Off("&Print View", nb, Keys.Control | Keys.P), Gate.Off("Print Pre&view", nb), Gate.Off("Report Options...", nb),
            Gate.Off("Report Preview", nb), Gate.Off("Print &Report", nb, Keys.Control | Keys.R), Gate.Off("Print Setup...", nb), Gate.Off("Page Setup...", nb), S(),
            Gate.Off("Summary &Info...", nb), S(),
            I("E&xit", () => Close()),
        });

        var edit = new ToolStripMenuItem("&Edit");
        edit.DropDownItems.AddRange(new ToolStripItem[] {
            _undo, _redo, S(),
            Gate.Off("Cu&t", nb, Keys.Control | Keys.X), Gate.Off("&Copy", nb, Keys.Control | Keys.C), Gate.Off("&Paste", nb, Keys.Control | Keys.V), S(),
            I("&Delete", DeleteInstruction, Keys.Delete, "Delete the selected instruction (Ctrl+Del deletes the rung)"),
            I("&Insert (rung below)", () => InsertEmptyRung(true), Keys.Insert),
            I("A&ppend (rung at the end)", AppendRung), S(),
            I("&Start Rung Edit", StartRungEdit, Keys.Control | Keys.Shift | Keys.E, "Or double-click the rung number"),
            _accept, _cancel, S(),
            I("Insert rung &above", () => InsertEmptyRung(false)),
            I("Insert rung from te&xt...", () => InsertRung(true)),
            I("Delete r&ung", DeleteRung, Keys.Control | Keys.Delete),
            I("Edit rung c&omment...", EditComment, Keys.Control | Keys.Shift | Keys.D),
            I("Edit rung as te&xt...", EditRungText, Keys.Control | Keys.T), S(),
            I("Edit i&nstruction...", EditInstruction, Keys.F2),
            I("Re&place instruction...", ReplaceInstruction),
            I("Instruction &help", InstructionHelp, Keys.F1, "Opens the page from the local RSLogix 500 install"), S(),
            I("&Branch around selection", BranchAround, Keys.Control | Keys.Shift | Keys.B),
            I("Add branch &leg", AddLeg), I("Delete branch le&g", DeleteLeg),
            I("Move branch end &right", () => MoveBranchEnd(true)), I("Move branch end le&ft", () => MoveBranchEnd(false)), S(),
            Gate.Off("Hide", nb), Gate.Off("UnHide", nb), Gate.Off("Rename", nb), S(),
            I("&Verify File", VerifyFile, Keys.Control | Keys.L),
            I("Verify Pro&ject", () => RunVerify(true), Keys.F7),
            Gate.Off("Revision Notes...", nb),
            I("P&roperties", ShowProperties),
        });

        var view = new ToolStripMenuItem("&View");
        _showComments.CheckedChanged += (_, _) => { _canvas.ShowComments = _showComments.Checked; _canvas.Relayout(); };
        _viewResults.CheckedChanged += (_, _) => { if (_center is not null) _center.Panel2Collapsed = !_viewResults.Checked; };
        _viewTabs.CheckedChanged += (_, _) => { if (_tabBar.Parent is { } tp) tp.Visible = _viewTabs.Checked; };
        _viewPalette.CheckedChanged += (_, _) => { if (_right is not null) _right.Panel2Collapsed = !_viewPalette.Checked; };
        view.DropDownItems.AddRange(new ToolStripItem[] {
            Gate.Off("&Standard", nb, Keys.Alt | Keys.D0), _viewResults, Gate.Off("&Online", Gate.RequiresLogin, Keys.Alt | Keys.D2), _viewTabs, _viewPalette,
            Gate.Off("Add-Ins", "not built"), Gate.Off("Visual Basic", "not built"), S(),
            I("Zoom &in", () => SetZoom(_canvas.Zoom * 1.2f), Keys.Control | Keys.Oemplus),
            I("Zoom &out", () => SetZoom(_canvas.Zoom / 1.2f), Keys.Control | Keys.OemMinus),
            I("&100%", () => SetZoom(1f), Keys.Control | Keys.D0),
            _showComments,
        });

        var search = new ToolStripMenuItem("&Search");
        search.DropDownItems.AddRange(new ToolStripItem[] {
            I("&Find...", FindDialog, Keys.Control | Keys.F), I("Find &Next", FindNext, Keys.F3),
            Gate.Off("&Replace...", nb, Keys.Control | Keys.H), Gate.Off("&Advanced Diagnostics...", nb, Keys.Control | Keys.D),
            I("&Goto...", GotoDialog, Keys.Control | Keys.G), S(),
            I("Ne&xt Error", () => StepError(1), Keys.F4), I("Pre&v Error", () => StepError(-1), Keys.Shift | Keys.F4),
        });

        var comms = new ToolStripMenuItem("&Comms");
        // Same order, text and separators as Studio500.Ladder.RsLogixMenus.Comms (RSLogix captures 2026-11-24 3:45 and).
        foreach (var it in Studio500.Ladder.RsLogixMenus.Comms)
        {
            if (it.IsSeparator) { comms.DropDownItems.Add(S()); continue; }
            var mi = Gate.Off(it.Text, Gate.RequiresLogin);
            if (it.Children is { Length: > 0 } ch)
                foreach (var c in ch) mi.DropDownItems.Add(Gate.Off(c.Text, Gate.RequiresLogin));
            comms.DropDownItems.Add(mi);
        }

        var tools = new ToolStripMenuItem("&Tools");
        tools.DropDownItems.AddRange(new ToolStripItem[] {
            Gate.Off("&Options...", nb), Gate.Off("Delete Unused Memory", nb), Gate.Off("Database", nb), Gate.Off("Security", nb), S(),
            Gate.Off("Visual Basic", "not built"), Gate.Off("Compare...", nb), Gate.Off("FactoryTalk Diagnostics...", "not built"), Gate.Off("Add-In Manager...", "not built"), S(),
            I("&Verify project", () => RunVerify(true)),
            I("&Controller Properties...", ControllerProps),
        });

        _windowMenu.DropDownOpening += (_, _) => FillWindowMenu();
        FillWindowMenu();

        var help = new ToolStripMenuItem("&Help");
        help.DropDownItems.Add(I("Instruction help (local RSLogix 500 install)", InstructionHelp));
        help.DropDownItems.Add(I("About the ladder editor", () => MessageBox.Show(this,
            "Offline ladder editor for MicroLogix 1100 and 1400 programs.\n\n" +
            "Opens RSLogix 500 .SLC exports and PcccUpload folders. Edits are made to a copy in memory and saved with Save As .SLC to a new file only; source files are never overwritten.\n\n" +
            "Instruction lists per processor come from 1763-RM001D (ML1100) and 1766-RM001J (ML1400). Instruction help opens the page of the RSLogix 500 install on this PC; no Rockwell help is included.\n\n" +
            "This window never connects to a PLC. Online, download, mode, clear fault, clear memory, forces and passwords are disabled (requires Engineer login).", "Ladder editor", MessageBoxButtons.OK, MessageBoxIcon.Information)));

        menu.Items.AddRange(new ToolStripItem[] { file, edit, view, search, comms, tools, _windowMenu, help });
        return menu;
    }

    void FillWindowMenu()
    {
        _windowMenu.DropDownItems.Clear();
        _windowMenu.DropDownItems.Add(new ToolStripMenuItem("&Arrange...", null, (_, _) => ArrangeDialogShow()));
        _windowMenu.DropDownItems.Add(new ToolStripMenuItem("Default &Project", null, (_, _) => Arrange("Default Project")));
        _children.RemoveAll(c => c.IsDisposed);
        if (_children.Count > 0) _windowMenu.DropDownItems.Add(new ToolStripSeparator());
        foreach (var c in _children.ToList())
        { var w = c; _windowMenu.DropDownItems.Add(new ToolStripMenuItem(w.Text, null, (_, _) => { w.Show(); w.Activate(); })); }
    }

    // ---------------- top bar: status panel + tabbed instruction bar ----------------
    Control BuildTopBar()
    {
        var top = new Panel { Dock = DockStyle.Top, Height = 84 };
        var st = new TableLayoutPanel { Dock = DockStyle.Left, Width = 400, ColumnCount = 2, RowCount = 3, BorderStyle = BorderStyle.FixedSingle, Padding = new Padding(2) };
        foreach (var l in new[] { _stMode, _stForces, _stEdits, _stForcesEnabled, _stDriver }) { l.AutoSize = false; l.Dock = DockStyle.Fill; l.TextAlign = ContentAlignment.MiddleLeft; l.BorderStyle = BorderStyle.Fixed3D; l.Margin = new Padding(1); }
        _stMode.Font = new Font(Font, FontStyle.Bold);
        st.Controls.Add(_stMode, 0, 0); st.Controls.Add(_stForces, 1, 0); st.Controls.Add(_stEdits, 0, 1); st.Controls.Add(_stForcesEnabled, 1, 1);
        st.Controls.Add(_stDriver, 0, 2); st.SetColumnSpan(_stDriver, 2);
        st.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50)); st.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        for (int r = 0; r < 3; r++) st.RowStyles.Add(new RowStyle(SizeType.Percent, 33.3f));
        top.Controls.Add(_tabBar); top.Controls.Add(st);
        UpdateStatusPanel();
        return top;
    }

    void UpdateStatusPanel()
    {
        _stMode.Text = "OFFLINE"; _stMode.ForeColor = Color.DarkGreen;
        _stForces.Text = "No Forces";
        _stEdits.Text = _edit is null ? (_doc?.Dirty == true ? "Edits (not saved)" : "No Edits") : $"Rung Edit {_edit.Index:0000}{(_edit.Dirty ? " (changed)" : "")}";
        _stEdits.BackColor = _edit is null ? SystemColors.Control : Color.FromArgb(220, 240, 220);
        int? s1 = _doc?.Program.Data.TryGetValue("S2", out var s2) == true && s2!.Words.Count > 1 ? s2.Words[1] : null;
        _stForcesEnabled.Text = s1 is int v ? (((v >> 5) & 1) == 1 ? "Forces Enabled (S:1/5)" : "Forces Disabled (S:1/5)") : "Forces: no S2 data";
        _stForcesEnabled.BackColor = s1 is int v2 && ((v2 >> 5) & 1) == 1 ? Color.Gold : SystemColors.Control;
        var proc = _doc is null ? null : InstructionSets.ProcessorOf(_doc.Program);
        _stDriver.Text = $"Driver: none (offline)  Node: -  Processor: {proc ?? (_doc is null ? "-" : "unknown")}";
        _stDriver.ForeColor = _doc is not null && proc is null ? Color.Firebrick : SystemColors.ControlText;
    }

    /// <summary>Side palette and tabbed bar, filtered by the program's processor instruction list.</summary>
    void BuildPalette()
    {
        _palette.SuspendLayout(); _palette.Controls.Clear();
        var p = _doc?.Program;
        var proc = p is null ? null : InstructionSets.ProcessorOf(p);
        _palette.Controls.Add(new Label { Text = $"Instructions\n{(p is null ? "(open a program)" : proc is null ? "processor unknown:\nset it in Controller\nProperties" : proc + " list")}", AutoSize = true, Font = new Font(Font, FontStyle.Bold), Margin = new Padding(3, 6, 3, 6) });
        foreach (var s in InstructionTable.Palette)
            _palette.Controls.Add(InstructionButton(s.Mnemonic, 110));
        _palette.Controls.Add(new Label { Text = "Branches", AutoSize = true, Font = new Font(Font, FontStyle.Bold), Margin = new Padding(3, 10, 3, 3) });
        foreach (var (text, tip, act) in new (string, string, Action)[] {
            ("BST around", "Branch around selection: wrap the selected instruction in a 2-leg branch with an empty second leg (Ctrl+Shift+B)", BranchAround),
            ("+ Leg", "Add branch leg: add an empty leg to the selected branch, or to the branch around the selected instruction", AddLeg),
            ("- Leg", "Delete branch leg: delete the selected leg (and its instructions)", DeleteLeg),
            ("End >", "Move branch end right: take the next instruction into the first leg", () => MoveBranchEnd(true)),
            ("< End", "Move branch end left: move the first leg's last instruction out after the branch", () => MoveBranchEnd(false)) })
        {
            var b = new Button { Text = text, Width = 110, Height = 26 };
            new ToolTip().SetToolTip(b, tip);
            b.Click += (_, _) => act();
            _palette.Controls.Add(b);
        }
        _palette.Controls.Add(new Label { Text = "* not in the 12 observed\nopcodes (SLC only)\nGrey: not available\n(click for the reason)", AutoSize = true, ForeColor = Color.DimGray, Margin = new Padding(3, 8, 3, 3) });
        _palette.Controls.Add(new Label { Text = "Click: insert after the\nselection. Drag: drop\nbetween instructions or\nin a branch leg.", AutoSize = true, ForeColor = Color.DimGray, Margin = new Padding(3, 8, 3, 3) });
        _palette.ResumeLayout();

        _tabBar.SuspendLayout(); _tabBar.TabPages.Clear();
        foreach (var t in InstructionSets.Tabs)
        {
            var page = new TabPage(t.Name);
            var flow = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false, AutoScroll = true };
            foreach (var m in t.Mnemonics) flow.Controls.Add(InstructionButton(m, 52));
            page.Controls.Add(flow); _tabBar.TabPages.Add(page);
        }
        _tabBar.ResumeLayout();
        _paletteFor = proc;
    }

    /// <summary>One instruction button: enabled look when supported and drawable; grey with the reason otherwise.</summary>
    Button InstructionButton(string mnemonic, int width)
    {
        InstructionTable.All.TryGetValue(mnemonic, out var spec);
        string? why = null;
        if (_doc is null) why = "Open a program first.";
        else if (!InstructionSets.Supports(_doc.Program, mnemonic, out var w)) why = w;
        else if (spec is not null && !spec.InPalette) why = $"{mnemonic}: the drawing layout is not verified yet, so it is not offered for insert.";
        var b = new Button { Text = mnemonic + (spec is { HasBinaryEncoding: false } && why is null ? " *" : ""), Width = width, Height = 26, Tag = mnemonic, ForeColor = why is null ? SystemColors.ControlText : Color.Silver, Margin = new Padding(2) };
        var proc = _doc is null ? null : InstructionSets.ProcessorOf(_doc.Program);
        new ToolTip().SetToolTip(b, why ?? $"{mnemonic}: {(spec!.Title.Length > 0 ? spec.Title : spec.Help)} ({InstructionSets.ManualOf(proc!)}){(spec.HasBinaryEncoding ? "" : "\n* no observed processor opcode: binary export refuses it")}\nF1 on a selected instruction opens the RSLogix 500 help page.");
        if (why is null && spec is not null)
        {
            b.Click += (_, _) => InsertFromPalette(spec);
            MakeDragSource(b, mnemonic);
        }
        else b.Click += (_, _) => MessageBox.Show(this, why, mnemonic, MessageBoxButtons.OK, MessageBoxIcon.Information);
        return b;
    }

    void RefreshPaletteIfNeeded()
    {
        var proc = _doc is null ? null : InstructionSets.ProcessorOf(_doc.Program);
        if (proc != _paletteFor || _palette.Controls.Count == 0) BuildPalette();
    }

    // ---------------- tree: controller nodes, context menus, child windows ----------------
    void AddControllerNodes(TreeNode root)
    {
        var c = root.Nodes.Insert(0, "Controller");
        c.Nodes.Add("Controller Properties").Tag = ControllerPropsTag;
        c.Nodes.Add("Processor Status").Tag = StatusTag;
        c.Nodes.Add("Function Files (deferred)").ForeColor = Color.Gray;
        var forces = root.Nodes.Add("Force Files");
        forces.Nodes.Add("O0 - OUTPUT").Tag = ForceOTag;
        forces.Nodes.Add("I1 - INPUT").Tag = ForceITag;
    }

    void WireTree()
    {
        _tree.NodeMouseDoubleClick += (_, e) => OpenNode(e.Node);
        _tree.NodeMouseClick += (_, e) =>
        {
            if (e.Button != MouseButtons.Right || e.Node is null) return;
            _tree.SelectedNode = e.Node;
            TreeMenu(e.Node).Show(_tree, e.Location);
        };
        _tree.KeyDown += (_, e) => { if (e.KeyCode == Keys.Enter && _tree.SelectedNode is { } n) { OpenNode(n); e.Handled = true; } };
    }

    ContextMenuStrip TreeMenu(TreeNode n)
    {
        var m = new ContextMenuStrip(); var nb = Gate.NotBuilt;
        ToolStripMenuItem I(string t, Action a) => new(t, null, (_, _) => a());
        switch (n.Tag)
        {
            case int f:
                m.Items.AddRange(new ToolStripItem[] { I("Open", () => OpenNode(n)), Gate.Off("New Window", nb), new ToolStripSeparator(),
                    Gate.Off("Cut", nb), Gate.Off("Copy", nb), Gate.Off("Paste", nb), new ToolStripSeparator(), Gate.Off("Hide", nb), Gate.Off("UnHide", nb),
                    Gate.Off("Delete", nb), Gate.Off("Rename", nb), new ToolStripSeparator(), I("Verify File", () => { OpenNode(n); VerifyFile(); }), I("Properties", () => ProgramFileProps(f)) });
                break;
            case string k when k == DataFolderTag:
                m.Items.AddRange(new ToolStripItem[] { Gate.Off("New...", nb), Gate.Off("UnHide", nb), Gate.Off("Properties", nb) });
                break;
            case string k when k.StartsWith('#'):
                m.Items.Add(I("Open", () => OpenNode(n)));
                break;
            case string k:
                m.Items.AddRange(new ToolStripItem[] { I("Open", () => OpenNode(n)), I("New Window", () => OpenDataWindow(k, true)), new ToolStripSeparator(),
                    Gate.Off("Cut", nb), Gate.Off("Copy", nb), Gate.Off("Paste", nb), new ToolStripSeparator(), Gate.Off("Hide", nb), Gate.Off("UnHide", nb),
                    Gate.Off("Delete", nb), I("Rename", () => DataProps(k)), new ToolStripSeparator(), Gate.Off("Verify File", "not applicable to a data file"), I("Properties", () => DataProps(k)) });
                break;
            default:
                m.Items.Add(Gate.Off("(no actions)", ""));
                break;
        }
        return m;
    }

    void OpenNode(TreeNode? n)
    {
        if (_doc is null || n is null) return;
        switch (n.Tag)
        {
            case int f: if (f != _file) _tree.SelectedNode = n; break;
            case string k when k == ControllerPropsTag: ControllerProps(); break;
            case string k when k == StatusTag: OpenDataWindow("S2", false); break;
            case string k when k == ForceOTag: ShowChild(new ForceFileWindow(_doc, 'O')); break;
            case string k when k == ForceITag: ShowChild(new ForceFileWindow(_doc, 'I')); break;
            case string k when !k.StartsWith('#'): OpenDataWindow(k, false); break;
        }
    }

    void OpenDataWindow(string key, bool newWindow)
    {
        if (_doc is null) return;
        if (!newWindow && _children.FirstOrDefault(c => !c.IsDisposed && ((c is DataFileWindow d && d.Key == key) || (c is StatusFileWindow && key == "S2"))) is { } open) { open.Show(); open.Activate(); return; }
        ShowChild(key == "S2" ? new StatusFileWindow(_doc) : new DataFileWindow(_doc, key));
    }

    void ShowChild(Form f)
    {
        _children.RemoveAll(c => c.IsDisposed);
        var wa = Screen.FromControl(this).WorkingArea;
        int k = _children.Count;
        f.Location = new Point(Math.Min(wa.Right - f.Width, Left + 220 + 28 * k), Math.Min(wa.Bottom - f.Height, Top + 120 + 28 * k));
        _children.Add(f); f.FormClosed += (_, _) => _children.Remove(f);
        f.Show(this);
    }

    void CloseChildWindows() { foreach (var c in _children.ToList()) c.Close(); _children.Clear(); }

    void DataProps(string key) { if (_doc is null) return; using var d = new DataFilePropertiesDialog(_doc, key); d.ShowDialog(this); }

    void ControllerProps()
    {
        if (_doc is null) return;
        using var d = new ControllerPropertiesDialog(_doc); d.ShowDialog(this);
        RefreshPaletteIfNeeded(); UpdateUi();
    }

    void ProgramFileProps(int f)
    {
        var pf = CurrentProgram?.FindFile(f); if (pf is null) return;
        MessageBox.Show(this, $"Program file {pf.Number}\nName: {pf.Name ?? "(none)"}\nRungs: {pf.Rungs.Count} (plus END)\nType: ladder", "Program File Properties");
    }

    void ShowProperties()
    {
        if (_tree.Focused && _tree.SelectedNode?.Tag is string k && !k.StartsWith('#')) DataProps(k);
        else if (_tree.Focused && _tree.SelectedNode?.Tag is int f) ProgramFileProps(f);
        else ControllerProps();
    }

    // ---------------- Window > Arrange ----------------
    void ArrangeDialogShow()
    {
        using var d = new ArrangeDialog();
        if (d.ShowDialog(this) == DialogResult.OK) Arrange(d.Choice);
    }

    void Arrange(string how)
    {
        _children.RemoveAll(c => c.IsDisposed);
        var wa = Screen.FromControl(this).WorkingArea;
        if (WindowState != FormWindowState.Normal) WindowState = FormWindowState.Normal;
        var all = new List<Form> { this }; all.AddRange(_children.Where(c => c.Visible));
        switch (how)
        {
            case "Horizontal":
                for (int i = 0; i < all.Count; i++) all[i].Bounds = new Rectangle(wa.Left, wa.Top + i * wa.Height / all.Count, wa.Width, wa.Height / all.Count);
                break;
            case "Vertical":
                for (int i = 0; i < all.Count; i++) all[i].Bounds = new Rectangle(wa.Left + i * wa.Width / all.Count, wa.Top, wa.Width / all.Count, wa.Height);
                break;
            case "Cascade":
                for (int i = 0; i < all.Count; i++) all[i].Bounds = new Rectangle(wa.Left + 30 * i, wa.Top + 30 * i, wa.Width * 2 / 3, wa.Height * 2 / 3);
                break;
            case "Default Toolbars":
                _viewTabs.Checked = true; _viewPalette.Checked = true; _viewResults.Checked = true;
                break;
            default: // Default Project: tree expanded, editor on the left, open windows stacked on the right
                _tree.ExpandAll();
                var kids = all.Skip(1).ToList();
                Bounds = kids.Count == 0 ? wa : new Rectangle(wa.Left, wa.Top, wa.Width * 2 / 3, wa.Height);
                for (int i = 0; i < kids.Count; i++)
                    kids[i].Bounds = new Rectangle(wa.Left + wa.Width * 2 / 3, wa.Top + i * wa.Height / kids.Count, wa.Width / 3, wa.Height / kids.Count);
                break;
        }
    }

    // ---------------- search ----------------
    void FindDialog()
    {
        if (_doc is null) return;
        using var d = new TextDialog("Find", "Find an address, symbol or instruction (for example B3:0/1, T4:0, MOV):", _find, false);
        if (d.ShowDialog(this) != DialogResult.OK || d.Value.Trim().Length == 0) return;
        _find = d.Value.Trim(); _lastFind = null; FindNext();
    }

    void FindNext()
    {
        var p = CurrentProgram; if (p is null || _find.Length == 0) { FindDialog(); return; }
        var look = LadderLayout.ModelLookup(p);
        var hits = new List<(int File, int Rung)>();
        foreach (var f in p.Files)
            for (int r = 0; r < f.Rungs.Count; r++)
            {
                var text = Canon.RungMnemonic(f.Rungs[r], p);
                bool sym = f.Rungs[r].Elements.SelectMany(LadderDocument.Instructions).SelectMany(i => i.Operands).Where(o => o.IsAddress)
                    .Any(o => look(o.Text()) is { Symbol.Length: > 0 } inf && inf.Symbol.Equals(_find, StringComparison.OrdinalIgnoreCase));
                if (sym || text.Contains(" " + _find.ToUpperInvariant() + " ", StringComparison.Ordinal) || text.Contains(_find, StringComparison.OrdinalIgnoreCase)) hits.Add((f.Number, r));
            }
        if (hits.Count == 0) { _status.Text = $"Find: \"{_find}\" not found."; return; }
        var start = _lastFind ?? (_file, _canvas.SelectedRung);
        var next = hits.FirstOrDefault(h => h.File > start.File || (h.File == start.File && h.Rung > start.Rung));
        if (next == default) next = hits[0];
        _lastFind = next;
        GoTo(next.File, next.Rung);
        _status.Text = $"Find: \"{_find}\" in LAD {next.File} rung {next.Rung:0000} ({hits.Count} rung(s)). F3: next.";
    }

    void GotoDialog()
    {
        if (_doc is null) return;
        using var d = new TextDialog("Goto", "Rung number in this file (for example 12), or file:rung (for example 3:0):", "", false);
        if (d.ShowDialog(this) != DialogResult.OK) return;
        var v = d.Value.Trim(); int f = _file, r;
        var parts = v.Split(':');
        if (parts.Length == 2 && int.TryParse(parts[0], out var ff) && int.TryParse(parts[1], out r)) f = ff;
        else if (!int.TryParse(v, out r)) { MessageBox.Show(this, "Not a rung number.", "Goto"); return; }
        if (CurrentProgram?.FindFile(f) is not { } pf || r < 0 || r >= pf.Rungs.Count) { MessageBox.Show(this, $"LAD {f} has no rung {r}.", "Goto"); return; }
        GoTo(f, r);
    }

    void GoTo(int file, int rung)
    {
        if (file != _file) SelectFileNode(file);
        _canvas.Select(rung, null); ScrollToRung(rung);
    }

    void StepError(int dir)
    {
        var items = _issues.Items.Cast<ListViewItem>().Where(i => i.Tag is VerifyIssue { File: not null } v && v.Severity == Severity.Error || i.Tag is VerifyIssue { File: not null, Severity: Severity.Warning }).ToList();
        if (items.Count == 0) { _status.Text = "No Verify errors or warnings with a rung."; return; }
        int cur = _issues.SelectedIndices.Count > 0 ? items.FindIndex(i => i.Index == _issues.SelectedIndices[0]) : -1;
        int n = ((cur < 0 ? (dir > 0 ? -1 : 0) : cur) + dir + items.Count) % items.Count;
        _issues.SelectedItems.Clear(); items[n].Selected = true; items[n].EnsureVisible();
        var vi = (VerifyIssue)items[n].Tag!;
        if (vi.File is int f) { if (vi.Rung is int r) GoTo(f, r); else SelectFileNode(f); }
        _status.Text = $"{vi.Severity} {n + 1}/{items.Count}: {vi.Message}";
    }

    void VerifyFile()
    {
        var list = RunVerify(false).Where(i => i.File == _file).ToList();
        _status.Text = $"Verify File LAD {_file}: {list.Count(i => i.Severity == Severity.Error)} error(s), {list.Count(i => i.Severity == Severity.Warning)} warning(s)";
    }

    void AppendRung()
    {
        var f = CurrentProgram?.FindFile(_file); if (f is null) return;
        _canvas.Select(f.Rungs.Count - 1, null);
        InsertEmptyRung(true);
    }

    void InstructionHelp()
    {
        if (_canvas.SelectedElement is Instruction i) LocalHelp.Open(this, i.Mnemonic);
        else if (ActiveControl is Button { Tag: string m }) LocalHelp.Open(this, m);
        else MessageBox.Show(this, "Select an instruction, then press F1.", "Instruction help");
    }
}
