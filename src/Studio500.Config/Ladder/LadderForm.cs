// Copyright (c) Bartlow Enterprises. All rights reserved.
// OFFLINE ladder editor window for the OPC Setup app. Opens RSLogix 500 .SLC exports and
// PcccUpload binary upload folders, draws rungs RSLogix style, edits a copy, saves As .SLC only.
// This window has no network code and never talks to a PLC.
using Studio500.Ladder;
using Studio500.Core;

namespace Studio500.Config.Ladder;

public sealed partial class LadderForm : Form
{
    const string OfflineNote = "OFFLINE: this window never connects to a PLC";
    LadderDocument? _doc;
    readonly LadderCanvas _canvas = new() { Location = new Point(0, 0) };
    readonly Panel _scroll = new() { Dock = DockStyle.Fill, AutoScroll = true, BackColor = Color.White };
    readonly TreeView _tree = new() { Dock = DockStyle.Fill, HideSelection = false };
    readonly FlowLayoutPanel _palette = new() { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true };
    readonly ListView _issues = new() { Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true };
    readonly TextBox _details = new() { Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, Font = new Font(FontFamily.GenericMonospace, 9) };
    readonly ToolStripStatusLabel _status = new() { Spring = true, TextAlign = ContentAlignment.MiddleLeft };
    readonly ToolStripStatusLabel _zoomLabel = new();
    readonly ToolStripMenuItem _accept = new("&Accept Rung Edit", null, null, Keys.Control | Keys.Enter), _cancel = new("Cance&l Rung Edit", null, null, Keys.Control | Keys.Shift | Keys.X);
    readonly ToolStripMenuItem _undo = new("&Undo"), _redo = new("&Redo"), _embed = new("Embed rung comments in .SLC") { CheckOnClick = true };
    readonly ToolStripMenuItem _showComments = new("Show rung &comments") { CheckOnClick = true, Checked = true };
    int _file = 2;

    public LadderForm(string? path = null)
    {
        Text = StudioProduct.Title(StudioProduct.AppLogic) + " (offline)";
        try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch (ArgumentException) { }
        Width = 1400; Height = 900; StartPosition = FormStartPosition.CenterScreen; KeyPreview = true;
        BuildLayout();
        FormClosing += (_, e) => { if (!ConfirmDiscard()) e.Cancel = true; };
        if (path is not null) Open(path);
        else UpdateUi();
    }

    // ---------------- layout ----------------
    void BuildLayout()
    {
        var menu = BuildMenus();
        MainMenuStrip = menu;

        _scroll.Controls.Add(_canvas);
        _scroll.Resize += (_, _) => _canvas.OnViewportResized();
        _scroll.MouseWheel += (_, e) => { if (ModifierKeys.HasFlag(Keys.Control)) SetZoom(_canvas.Zoom * (e.Delta > 0 ? 1.1f : 1 / 1.1f)); };
        _canvas.MouseWheel += (_, e) => { if (ModifierKeys.HasFlag(Keys.Control)) SetZoom(_canvas.Zoom * (e.Delta > 0 ? 1.1f : 1 / 1.1f)); };
        _canvas.SelectionChanged += ShowDetails;
        _canvas.RungNumberDoubleClicked += _ => StartRungEdit();
        _canvas.PaletteDropped += DropInstruction;
        _canvas.AddressDropped += DropAddressMenu;
        _canvas.ElementDoubleClicked += (r, el) => { if (el is Instruction) EditInstruction(); else if (el is null) EditComment(); };

        WireTree();
        _tree.AfterSelect += (_, e) => { if (e.Node?.Tag is int n && n != _file) { _file = n; _canvas.EditRung = _edit?.File == _file ? _edit.Index : null; _canvas.SetProgram(CurrentProgram, _file); _scroll.AutoScrollPosition = Point.Empty; RunVerify(false); UpdateUi(); } };

        BuildPalette();

        _issues.Columns.Add("Severity", 80); _issues.Columns.Add("File", 60); _issues.Columns.Add("Rung", 60); _issues.Columns.Add("Message", 900);
        _issues.DoubleClick += (_, _) =>
        {
            if (_issues.SelectedItems.Count == 0 || _issues.SelectedItems[0].Tag is not VerifyIssue vi || vi.File is null) return;
            SelectFileNode(vi.File.Value);
            if (vi.Rung is not null) { _canvas.Select(vi.Rung.Value, null); ScrollToRung(vi.Rung.Value); }
        };

        var bottom = new SplitContainer { Dock = DockStyle.Fill, Orientation = Orientation.Vertical, SplitterDistance = 800 };
        bottom.Panel1.Controls.Add(_issues); bottom.Panel2.Controls.Add(_details);
        var center = _center = new SplitContainer { Dock = DockStyle.Fill, Orientation = Orientation.Horizontal };
        center.Panel1.Controls.Add(_scroll); center.Panel2.Controls.Add(bottom);
        var right = _right = new SplitContainer { Dock = DockStyle.Fill, Orientation = Orientation.Vertical, FixedPanel = FixedPanel.Panel2 };
        right.Panel1.Controls.Add(center); right.Panel2.Controls.Add(_palette);
        var main = new SplitContainer { Dock = DockStyle.Fill, Orientation = Orientation.Vertical, FixedPanel = FixedPanel.Panel1 };
        main.Panel1.Controls.Add(_tree); main.Panel2.Controls.Add(right);
        var strip = new StatusStrip();
        strip.Items.Add(_status); strip.Items.Add(_zoomLabel); strip.Items.Add(new ToolStripStatusLabel(OfflineNote) { ForeColor = Color.DarkGreen });
        Controls.Add(main); Controls.Add(BuildTopBar()); Controls.Add(strip); Controls.Add(menu);
        Load += (_, _) =>
        {
            main.SplitterDistance = 200; right.SplitterDistance = Math.Max(100, right.Width - 140);
            center.SplitterDistance = Math.Max(100, center.Height - 190); bottom.SplitterDistance = Math.Max(100, bottom.Width - 420);
        };
    }

    // ---------------- open ----------------
    bool ConfirmDiscard() =>
        FinishEdit("Close or open another program?") && (_doc is null || !_doc.Dirty ||
        MessageBox.Show(this, "Discard unsaved ladder edits? (Use Save As .SLC to keep them in a new file.)", "Ladder editor", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) == DialogResult.Yes);

    void OpenSlcDialog()
    {
        if (!ConfirmDiscard()) return;
        using var d = new OpenFileDialog { Filter = "RSLogix 500 library (*.SLC)|*.slc|All files|*.*", Title = "Open .SLC (read only)" };
        if (d.ShowDialog(this) == DialogResult.OK) Open(d.FileName);
    }

    void OpenFolderDialog()
    {
        if (!ConfirmDiscard()) return;
        using var d = new FolderBrowserDialog { Description = "PcccUpload output folder (file00_type02_sys.bin, file02_type22_lad2.bin, ...)", UseDescriptionForTitle = true };
        if (d.ShowDialog(this) == DialogResult.OK) Open(d.SelectedPath);
    }

    /// <summary>Find .EAS and RUNGS.txt next to an .SLC. Shared with Studio500.Desktop (DocsLoader.FindSidecars).</summary>
    public static (string? Eas, string? Rungs) FindSidecars(string slcPath) => DocsLoader.FindSidecars(slcPath);

    public void Open(string path)
    {
        try
        {
            LadderProgram p; string docsNote;
            if (Directory.Exists(path))
            {
                p = BinaryCodec.LoadImage(path);
                docsNote = "no documentation (File > Load documentation)";
            }
            else
            {
                var (eas, rungs) = FindSidecars(path);
                p = SlcFormat.Load(path, eas, rungs);
                docsNote = $"docs: {(eas is null ? "no .EAS" : Path.GetFileName(eas))}, {(rungs is null ? "no RUNGS.txt" : Path.GetFileName(rungs))}";
                if (eas is not null) _docPaths.Add(Path.GetFullPath(eas));
                if (rungs is not null) _docPaths.Add(Path.GetFullPath(rungs));
            }
            CloseChildWindows(); _edit = null;
            _doc = new LadderDocument(p);
            foreach (var dp in _docPaths) _doc.ProtectedPaths.Add(dp);
            _doc.Changed += OnDocChanged;
            _file = p.Files.Any(f => f.Number == 2) ? 2 : p.Files.FirstOrDefault()?.Number ?? 2;
            BuildTree();
            _canvas.SetProgram(p, _file);
            _scroll.AutoScrollPosition = Point.Empty;
            _status.Text = $"{path}  ({docsNote})";
            RunVerify(false);
            UpdateUi();
        }
        catch (Exception ex) when (ex is IOException or FormatException or NotObservedException or KeyError or UnauthorizedAccessException or ArgumentException)
        {
            MessageBox.Show(this, $"Could not open {path}:\n\n{ex.Message}", "Ladder editor", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }
    readonly HashSet<string> _docPaths = new(StringComparer.OrdinalIgnoreCase);

    void LoadDocsDialog()
    {
        if (_doc is null) return;
        using var d = new OpenFileDialog { Filter = "Documentation (*.EAS;*_RUNGS.txt)|*.eas;*_rungs.txt|All files|*.*", Multiselect = true, Title = "Load .EAS and/or RUNGS.txt (read only)" };
        if (d.ShowDialog(this) != DialogResult.OK) return;
        string? eas = d.FileNames.FirstOrDefault(f => f.EndsWith(".eas", StringComparison.OrdinalIgnoreCase));
        string? rt = d.FileNames.FirstOrDefault(f => f.EndsWith(".txt", StringComparison.OrdinalIgnoreCase));
        var docs = DocsLoader.Load(eas, rt, _doc.Program.Docs);
        foreach (var f in d.FileNames) _doc.ProtectedPaths.Add(Path.GetFullPath(f));
        _doc.Edit("Load documentation", p => { p.Docs = docs; p.ApplyDocs(); });
        BuildTree();
    }

    void ReferenceFolderDialog()
    {
        if (_doc is null) return;
        using var d = new FolderBrowserDialog { Description = "Upload folder whose SYS 0 directory gives the data pointers for the binary check", UseDescriptionForTitle = true };
        if (d.ShowDialog(this) != DialogResult.OK) return;
        try
        {
            var img = BinaryCodec.LoadImage(d.SelectedPath);
            _doc.BinaryMap = img.AddressMap; _doc.BinaryMapSource = d.SelectedPath;
            RunVerify(true);
        }
        catch (Exception ex) when (ex is IOException or FormatException or NotObservedException or KeyError)
        { MessageBox.Show(this, ex.Message, "Reference upload folder", MessageBoxButtons.OK, MessageBoxIcon.Error); }
    }

    void BuildTree()
    {
        _tree.BeginUpdate(); _tree.Nodes.Clear();
        if (_doc is not null)
        {
            var p = _doc.Program;
            var procText = p.Processor ?? (InstructionSets.ProcessorOf(p) is { } pr ? $"{pr} ({InstructionSets.ProcessorSource(p)})" : "processor unknown");
            var root = _tree.Nodes.Add($"{p.Name ?? "(no name)"}  {procText}");
            var progs = root.Nodes.Add("Program files"); progs.Tag = ProgramFolderTag;
            foreach (var f in p.Files)
            {
                var n = progs.Nodes.Add($"LAD {f.Number} {f.Name ?? ""}  ({f.Rungs.Count} rungs)"); n.Tag = f.Number;
                if (f.Number == _file) _tree.SelectedNode = n;
            }
            var data = root.Nodes.Add("Data files"); data.Tag = DataFolderTag;
            foreach (var df in p.Data.Values)
            {
                var lbl = df.FileType is 'O' or 'I' or 'S' ? $"{df.FileType}{df.FileNumber}" : df.Key;
                data.Nodes.Add($"{lbl}  {df.ElementCount} element(s)" + (p.Docs.DataFileComments.TryGetValue(df.FileNumber, out var c) ? $"  {c}" : "")).Tag = df.Key;
            }
            if (p.SourceKind == ProgramSourceKind.Slc) data.Nodes.Add("O, I, S: not in the .SLC DATA sections");
            AddControllerNodes(root);
            root.ExpandAll();
        }
        _tree.EndUpdate();
    }

    void SelectFileNode(int file)
    {
        foreach (TreeNode r in _tree.Nodes) foreach (TreeNode g in r.Nodes) foreach (TreeNode n in g.Nodes)
            if (n.Tag is int k && k == file) { _tree.SelectedNode = n; return; }
    }

    void OnDocChanged() => Refresh();

    void UpdateUi()
    {
        var ul = _edit is not null ? _edit.UndoLabel : _doc?.UndoLabel; var rl = _edit is not null ? _edit.RedoLabel : _doc?.RedoLabel;
        _undo.Enabled = _edit is not null ? ul is not null : _doc?.CanUndo == true; _undo.Text = ul is { } u ? $"&Undo {u}" : "&Undo";
        _redo.Enabled = _edit is not null ? rl is not null : _doc?.CanRedo == true; _redo.Text = rl is { } r ? $"&Redo {r}" : "&Redo";
        _accept.Enabled = _cancel.Enabled = _edit is not null;
        _zoomLabel.Text = $"Zoom {_canvas.Zoom * 100:0}%";
        UpdateStatusPanel(); RefreshPaletteIfNeeded();
        Text = StudioProduct.Title(StudioProduct.AppLogic) + " (offline)" + (_doc is null ? "" : $"  {Path.GetFileName(_doc.Program.Source.TrimEnd('\\', '/'))}{(_doc.Dirty ? " (edited, not saved)" : "")}");
        ShowDetails();
    }

    void SetZoom(float z)
    {
        var pos = _scroll.AutoScrollPosition; float old = _canvas.Zoom;
        _canvas.Zoom = z;
        _scroll.AutoScrollPosition = new Point((int)(-pos.X * _canvas.Zoom / old), (int)(-pos.Y * _canvas.Zoom / old));
        UpdateUi();
    }

    void ScrollToRung(int rung)
    {
        var b = _canvas.RungBounds(rung);
        if (!b.IsEmpty) _scroll.AutoScrollPosition = new Point(-_scroll.AutoScrollPosition.X, Math.Max(0, b.Top - 20));
    }

    void ShowDetails()
    {
        if (_doc is null) { _details.Text = OfflineNote; return; }
        var p = CurrentProgram!; var f = p.FindFile(_file);
        var lines = new List<string>();
        if (f is not null && _canvas.SelectedRung >= 0 && _canvas.SelectedRung < f.Rungs.Count)
        {
            var r = f.Rungs[_canvas.SelectedRung];
            lines.Add($"LAD {f.Number} rung {r.Number:0000}");
            lines.Add(Canon.RungMnemonic(r, p).Replace("None", "?"));
            if (r.Comment is not null) lines.Add("Comment: " + r.Comment);
            if (_canvas.Unhealthy.TryGetValue(_canvas.SelectedRung, out var probs)) { lines.Add("NOT HEALTHY (shown red):"); lines.AddRange(probs.Select(x => "  " + x)); }
            if (r.Elements.Count == 0) { lines.Add(""); lines.Add("Empty rung. Click an instruction in the palette to add it here."); }
            if (_canvas.SelectedElement is Branch sb)
            {
                lines.Add("");
                lines.Add($"Branch with {sb.Legs.Count} legs" + (_canvas.SelectedLeg is int sl && sl < sb.Legs.Count
                    ? $", leg {sl + 1} selected ({(sb.Legs[sl].Count == 0 ? "empty: palette clicks go into this leg" : sb.Legs[sl].Count + " element(s): palette clicks go at the end of this leg")})"
                    : " selected (palette clicks go after the branch)"));
            }
            if (_canvas.SelectedElement is Instruction ins)
            {
                var spec = InstructionTable.For(ins);
                lines.Add("");
                lines.Add($"{ins.Mnemonic}  {(spec.Title.Length > 0 ? spec.Title : spec.Help)}  ({spec.Manual} p.{spec.RmPage})" + (ins.Opcode is byte io ? $"  opcode 0x{io:X2}" : ins.Mnemonic == "TON" ? (BinaryCodec.TonOpcodeFor(ins.TimeBase) is byte to ? $"  opcode 0x{to:X2}" : "  opcode depends on time base")
                          : spec.HasBinaryEncoding ? $"  opcode 0x{spec.Opcode:X2}" : "  no observed opcode"));
                if (spec.IsTimer)
                    lines.Add("  Time Base " + (ins.TimeBase is null ? "unknown" : ins.TimeBase + " s") + ins.TimeBaseSource switch
                    {
                        TimeBaseSource.Opcode => ins.Opcode is byte oc ? $"  (from opcode 0x{oc:X2})" : "  (from opcode)",
                        TimeBaseSource.SlcText => "  (from the .SLC text)",
                        TimeBaseSource.Edited => "  (edited)",
                        _ => "",
                    });
                var look = LadderLayout.ModelLookup(p);
                foreach (var o in ins.Operands)
                {
                    var inf = o.IsAddress ? look(o.Text()) : null;
                    lines.Add($"  {o.Text(),-12} {(inf is { Symbol.Length: > 0 } ? "<" + inf.Symbol + ">" : "")} {(inf is not null ? string.Join(" / ", inf.Descriptions) : "")}" +
                              (inf?.Value is not null ? $"  value {inf.Value}" : ""));
                }
            }
        }
        else if (_canvas.SelectedRung >= 0) lines.Add("END rung (fixed)");
        else lines.Add("Click a rung or an instruction. Double-click to edit.");
        lines.Add(""); lines.Add(OfflineNote);
        _details.Text = string.Join(Environment.NewLine, lines);
    }

    // ---------------- rung edit mode ----------------
    // Start Rung Edit copies the program; instruction and branch edits go to that copy (marked 'e' on the canvas)
    // and reach the document only on Accept Rung Edit, as one undo step. Cancel Rung Edit discards them.
    RungEditSession? _edit;

    /// <summary>The program the canvas shows: the rung-edit copy while editing, else the document.</summary>
    LadderProgram? CurrentProgram => _edit?.Work ?? _doc?.Program;

    /// <summary>Redraw from CurrentProgram, keeping the selection by path.</summary>
    void Refresh(bool tree = true)
    {
        if (_doc is null) return;
        int sel = _canvas.SelectedRung; int? leg = _canvas.SelectedLeg;
        List<int>? path = null;
        var f = _canvas.Program?.FindFile(_file);
        if (_canvas.SelectedElement is not null && f is not null && sel >= 0 && sel < f.Rungs.Count)
            path = LadderDocument.PathOf(f.Rungs[sel].Elements, _canvas.SelectedElement);
        _canvas.EditRung = _edit?.File == _file ? _edit.Index : null;
        _canvas.SetProgram(CurrentProgram, _file, keepSelection: true);
        var nf = CurrentProgram!.FindFile(_file);
        if (nf is not null && sel >= 0 && sel < nf.Rungs.Count)
            _canvas.Select(sel, path is null ? null : LadderDocument.AtPath(nf.Rungs[sel].Elements, path), leg);
        else _canvas.Select(-1, null);
        if (tree) BuildTree();
        RunVerify(false); UpdateUi();
    }

    /// <summary>Finish the current rung edit before working elsewhere: an unchanged edit just ends; otherwise ask.</summary>
    bool FinishEdit(string why)
    {
        if (_edit is null) return true;
        if (!_edit.Dirty) { _edit = null; Refresh(false); return true; }
        var r = MessageBox.Show(this, $"Rung {_edit.Index:0000} is in rung edit mode. {why}\n\nYes: Accept Rung Edit\nNo: Cancel Rung Edit (discard its changes)\nCancel: keep editing",
            "Rung edit", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);
        if (r == DialogResult.Yes) return AcceptEdit();
        if (r == DialogResult.No) { CancelEdit(); return true; }
        return false;
    }

    /// <summary>Start Rung Edit on the selected rung (or keep the current edit when it is the same rung).</summary>
    bool BeginRungEdit(out Rung rung)
    {
        rung = null!;
        if (_doc is null) return false;
        int idx = _canvas.SelectedRung;
        if (_edit is not null && _edit.File == _file && _edit.Index == idx) { rung = _edit.Rung; return true; }
        var f = _doc.Program.FindFile(_file);
        if (f is null || idx < 0 || idx >= f.Rungs.Count) { MessageBox.Show(this, "Select a rung first (the END rung cannot be edited).", "Ladder editor"); return false; }
        // map the selection into the new edit copy
        var path = _canvas.SelectedElement is null ? null : LadderDocument.PathOf(_canvas.Program!.File(_file).Rungs[idx].Elements, _canvas.SelectedElement);
        int? leg = _canvas.SelectedLeg;
        if (!FinishEdit($"Start editing rung {idx:0000}?")) return false;
        if (idx >= _doc.Program.File(_file).Rungs.Count) return false;
        _edit = RungEditSession.Start(_doc, _file, idx);
        _canvas.EditRung = idx;
        _canvas.SetProgram(_edit.Work, _file, keepSelection: true);
        _canvas.Select(idx, path is null ? null : LadderDocument.AtPath(_edit.Rung.Elements, path), leg);
        _status.Text = $"Rung {idx:0000}: rung edit mode. Edit > Accept Rung Edit (Ctrl+Enter) commits, Cancel Rung Edit (Ctrl+Shift+X) discards.";
        rung = _edit.Rung; UpdateUi();
        return true;
    }

    void StartRungEdit() { if (BeginRungEdit(out _)) Refresh(false); }

    /// <summary>Apply one change inside the rung edit; refusals (output rule and so on) leave the rung as it was.</summary>
    bool EditChange(string label, Action<LadderProgram, Rung> change)
    {
        if (_edit is null) return false;
        try { _edit.Change(label, change); Refresh(false); return true; }
        catch (Exception ex) when (ex is InvalidOperationException or FormatException or KeyError or ArgumentException)
        { Refresh(false); MessageBox.Show(this, ex.Message, label, MessageBoxButtons.OK, MessageBoxIcon.Warning); return false; }
    }

    bool AcceptEdit()
    {
        if (_edit is null || _doc is null) return true;
        var e = _edit; int idx = e.Index;
        try { e.Accept(_doc.BinaryMap); }
        catch (InvalidOperationException ex) { MessageBox.Show(this, ex.Message, "Accept Rung Edit", MessageBoxButtons.OK, MessageBoxIcon.Warning); return false; }
        _edit = null; Refresh();
        _status.Text = $"Rung {idx:0000} accepted (Undo with Ctrl+Z).";
        return true;
    }

    void CancelEdit()
    {
        if (_edit is null) return;
        int idx = _edit.Index; bool isNew = _edit.IsNew;
        _edit = null;
        if (isNew) _canvas.Select(Math.Max(0, idx - 1), null);
        Refresh(false);
        _status.Text = isNew ? $"New rung {idx:0000} discarded." : $"Rung {idx:0000} edit cancelled; the rung is as it was.";
    }

    void UndoAny() { if (_edit is not null) { if (_edit.Undo()) Refresh(false); } else _doc?.Undo(); }
    void RedoAny() { if (_edit is not null) { if (_edit.Redo()) Refresh(false); } else _doc?.Redo(); }

    // ---------------- edits ----------------
    bool HasRung(out Rung rung)
    {
        rung = null!;
        var f = CurrentProgram?.FindFile(_file);
        if (f is null || _canvas.SelectedRung < 0 || _canvas.SelectedRung >= f.Rungs.Count)
        {
            if (_doc is not null) MessageBox.Show(this, "Select a rung first (the END rung cannot be edited).", "Ladder editor");
            return false;
        }
        rung = f.Rungs[_canvas.SelectedRung]; return true;
    }

    /// <summary>Rung-level change straight to the document (insert/delete rung, comments): ends a rung edit first.</summary>
    void Guard(string label, Action<LadderProgram> change)
    {
        try { _doc!.Edit(label, change); }
        catch (Exception ex) when (ex is InvalidOperationException or FormatException or KeyError or ArgumentException)
        { MessageBox.Show(this, ex.Message, label, MessageBoxButtons.OK, MessageBoxIcon.Warning); }
    }

    /// <summary>Empty text is allowed: it means an empty rung (Verify warns on it).</summary>
    static string? ValidateRungText(string s, LadderProgram p)
    {
        if (string.IsNullOrWhiteSpace(s)) return null;
        try
        {
            SlcFormat.ParseRungText(s.Replace("\r", " ").Replace("\n", " "), typed: true);
            return null;
        }
        catch (Exception ex) when (ex is FormatException or KeyError) { return ex.Message; }
    }

    /// <summary>Insert an empty rung above or below the selection (no dialog), in rung edit mode, selected and scrolled to.
    /// It reaches the document when Accept Rung Edit succeeds (it needs one output).</summary>
    void InsertEmptyRung(bool below)
    {
        if (_doc is null) return;
        if (!FinishEdit("Insert a new rung?")) return;
        var f = _doc.Program.FindFile(_file); if (f is null) return;
        int at = LadderDocument.InsertIndex(f.Rungs.Count, _canvas.SelectedRung, below);
        _edit = RungEditSession.StartNew(_doc, _file, at);
        _canvas.Select(at, null);
        Refresh(false); ScrollToRung(at);
        _status.Text = $"New rung {at:0000} in rung edit mode. Click instructions in the palette (one output), then Edit > Accept Rung Edit (Ctrl+Enter).";
    }

    void InsertRung(bool below)
    {
        if (_doc is null) return;
        if (!FinishEdit("Insert a new rung?")) return;
        var f = _doc.Program.FindFile(_file); if (f is null) return;
        int at = LadderDocument.InsertIndex(f.Rungs.Count, _canvas.SelectedRung, below);
        using var d = new TextDialog("Insert rung from text", "Rung in SLC text (as RSLogix ASCII edit), for example: XIC B3:0/0 OTE B3:0/1\n" +
            "Timers: TON T4:0 0.01 100 0 (time base, preset, accum). Counters: CTU C5:0 10 0. The rung opens in rung edit mode; Accept Rung Edit commits it.",
            "XIC B3:0/0 OTE B3:0/1", false, s => ValidateRungText(s, _doc.Program));
        if (d.ShowDialog(this) != DialogResult.OK) return;
        _edit = RungEditSession.StartNew(_doc, _file, at);
        _canvas.Select(at, null);
        if (!EditChange("Rung text", (p, _) => ApplyRungText(p, _file, at, d.Value, insert: false))) { }
        ScrollToRung(at);
    }

    /// <summary>Parse rung text and put it in (insert or replace). TON/CTU preset and accum go to the data table.</summary>
    static void ApplyRungText(LadderProgram p, int file, int index, string text, bool insert)
    {
        var extra = new List<SlcFormat.InlineParams>();
        var els = SlcFormat.ParseRungText(text.Replace("\r", " ").Replace("\n", " "), extra, typed: true);
        foreach (var ip in extra)
        {
            LadderDocument.EnsureElement(p, ip.Target);
            if (!p.Data.ContainsKey(ip.Target.DataKey)) throw new InvalidOperationException($"data file {ip.Target.DataKey} does not exist");
            LadderDocument.SetPresetAccum(p, ip.Target, ip.Preset, ip.Accum);
        }
        if (insert) LadderDocument.InsertRung(p, file, index, els);
        else { var r = p.File(file).Rungs[index]; r.Elements.Clear(); r.Elements.AddRange(els); }
    }

    void EditRungText()
    {
        if (!BeginRungEdit(out var r)) return;
        int idx = _canvas.SelectedRung;
        var txt = string.Join(" ", Canon.Tokens(r.Elements, _edit!.Work, "?"));
        using var d = new TextDialog($"Edit rung {idx:0000} as text", "SLC rung text. Timer time base must be 0.001, 0.01 or 1.0. Applies inside rung edit mode; Accept Rung Edit commits.", txt, true, s => ValidateRungText(s, _edit.Work));
        if (d.ShowDialog(this) != DialogResult.OK) { Refresh(false); return; }
        EditChange("Edit rung text", (p, _) => ApplyRungText(p, _file, idx, d.Value, insert: false));
    }

    void DeleteRung()
    {
        if (_doc is null) return;
        if (_edit is { IsNew: true } ne && ne.Index == _canvas.SelectedRung) { CancelEdit(); return; }
        if (!FinishEdit("Delete a rung?")) return;
        if (!HasRung(out _)) return;
        int idx = _canvas.SelectedRung;
        if (MessageBox.Show(this, $"Delete rung {idx:0000}? (Undo with Ctrl+Z)", "Delete rung", MessageBoxButtons.YesNo) != DialogResult.Yes) return;
        Guard("Delete rung", p => LadderDocument.DeleteRung(p, _file, idx));
        _canvas.Select(Math.Min(idx, (_doc!.Program.FindFile(_file)?.Rungs.Count ?? 1) - 1), null);
    }

    void EditComment()
    {
        if (!FinishEdit("Edit the rung comment?")) return;
        if (!HasRung(out var r)) return;
        int idx = _canvas.SelectedRung;
        using var d = new TextDialog($"Rung {idx:0000} comment", "Rung comment. Saved in the RUNGS.txt sidecar (and inside the .SLC when File > Embed rung comments is on).", r.Comment ?? "", true,
            s => s.Contains('%') ? "the % character is the SLC comment delimiter; please leave it out" : null);
        if (d.ShowDialog(this) != DialogResult.OK) return;
        Guard("Edit comment", p => LadderDocument.SetComment(p, _file, idx, d.Value));
    }

    void InsertFromPalette(InstructionSpec spec) => PlaceFromPalette(spec, null);

    /// <summary>Palette click (target null: after the selection) or drop (target: a gap or an empty leg).</summary>
    void PlaceFromPalette(InstructionSpec spec, (List<LadderElement> Owner, int Index)? target)
    {
        if (_doc is null || !BeginRungEdit(out var rung)) return;
        if (!InstructionSets.Supports(_doc.Program, spec.Mnemonic, out var why)) { MessageBox.Show(this, why, spec.Mnemonic); return; }
        using var d = new InstructionDialog(_edit!.Work, _file, spec, null);
        if (d.ShowDialog(this) != DialogResult.OK || d.Result is null) return;
        var anchor = _canvas.SelectedElement; var leg = _canvas.SelectedLeg; var ins = d.Result;
        int rungIdx = _canvas.SelectedRung;
        if (EditChange($"Insert {spec.Mnemonic}", (p, r) =>
        {
            ApplyOperandSideEffects(p, d, ins);
            if (target is { } t) LadderDocument.PlaceAt(r, t.Owner, t.Index, ins);
            else LadderDocument.PlaceInstruction(r, anchor, leg, ins);
        }))
            _canvas.Select(rungIdx, ins);
    }

    // ---------------- branches ----------------
    void BranchAround()
    {
        if (!BeginRungEdit(out _)) return;
        if (_canvas.SelectedElement is null) { MessageBox.Show(this, "Select an instruction (or a branch) to put a branch around.", "Branch around selection"); return; }
        var target = _canvas.SelectedElement; int idx = _canvas.SelectedRung; Branch? b = null;
        if (EditChange("Branch around selection", (_, r) => b = LadderDocument.WrapInBranch(r, target)) && b is not null)
        { _canvas.Select(idx, b, 1); _status.Text = "Branch added. Its empty second leg is selected: click an instruction in the palette to add it there."; }
    }

    (Branch Branch, int? Leg)? SelectedBranch(Rung rung)
    {
        if (_canvas.SelectedElement is Branch b) return (b, _canvas.SelectedLeg);
        if (_canvas.SelectedElement is { } el && LadderDocument.EnclosingBranch(rung.Elements, el) is { } e) return (e.Branch, e.Leg);
        return null;
    }

    void AddLeg()
    {
        if (!BeginRungEdit(out var rung)) return;
        if (SelectedBranch(rung) is not { } sb) { MessageBox.Show(this, "Select a branch (click its rail), a branch leg, or an instruction inside a branch.", "Add branch leg"); return; }
        int idx = _canvas.SelectedRung; int leg = -1;
        if (EditChange("Add branch leg", (_, r) => leg = LadderDocument.AddBranchLeg(r, sb.Branch)) && leg >= 0) _canvas.Select(idx, sb.Branch, leg);
    }

    void DeleteLeg()
    {
        if (!BeginRungEdit(out var rung)) return;
        if (SelectedBranch(rung) is not { Leg: int leg } sb) { MessageBox.Show(this, "Select a branch leg (click the start of the leg, or an empty leg's wire), or an instruction on that leg.", "Delete branch leg"); return; }
        int idx = _canvas.SelectedRung; int n = sb.Branch.Legs[leg].Count;
        if (n > 0 && MessageBox.Show(this, $"Delete leg {leg + 1} and its {n} element(s)? (Undo with Ctrl+Z)", "Delete branch leg", MessageBoxButtons.YesNo) != DialogResult.Yes) return;
        if (EditChange("Delete branch leg", (_, r) => LadderDocument.DeleteBranchLeg(r, sb.Branch, leg))) _canvas.Select(idx, null);
    }

    /// <summary>Move the selected branch's end one element right (take in the next element) or left (give back its last).</summary>
    void MoveBranchEnd(bool right)
    {
        if (!BeginRungEdit(out var rung)) return;
        if (SelectedBranch(rung) is not { } sb) { MessageBox.Show(this, "Select a branch (click its rail) first.", "Move branch end"); return; }
        int idx = _canvas.SelectedRung;
        if (EditChange(right ? "Extend branch end" : "Shrink branch end", (_, r) => LadderDocument.MoveBranchEnd(r, sb.Branch, right))) _canvas.Select(idx, sb.Branch);
    }

    static void ApplyOperandSideEffects(LadderProgram p, InstructionDialog d, Instruction ins)
    {
        foreach (var (a, sym, desc) in d.DocEdits) LadderDocument.SetAddressDoc(p, a, sym, desc);
        if (d.ExtendData) foreach (var o in ins.Operands) LadderDocument.EnsureElement(p, o);
        var spec = InstructionTable.Get(ins.Mnemonic);
        if (spec.IsTimer || spec.IsCounter)
        {
            if (!p.Data.TryGetValue(ins.Operands[0].DataKey, out var df) || ins.Operands[0].Element >= df.ElementCount)
                throw new InvalidOperationException($"{ins.Operands[0].Text()} does not exist; tick Extend the data file");
            LadderDocument.SetPresetAccum(p, ins.Operands[0], d.Preset, d.Accum);
            if (spec.IsTimer) LadderDocument.SetTimerCtlTimeBase(p, ins.Operands[0], ins.TimeBase);
        }
    }

    void EditInstruction()
    {
        if (!BeginRungEdit(out _)) return;
        if (_canvas.SelectedElement is not Instruction cur) { MessageBox.Show(this, "Select an instruction first.", "Ladder editor"); return; }
        using var d = new InstructionDialog(_edit!.Work, _file, InstructionTable.For(cur), cur);
        if (d.ShowDialog(this) != DialogResult.OK || d.Result is null) return;
        var ins = d.Result; int idx = _canvas.SelectedRung;
        if (EditChange($"Edit {cur.Mnemonic}", (p, r) => { ApplyOperandSideEffects(p, d, ins); LadderDocument.ReplaceElement(r, cur, ins); }))
            _canvas.Select(idx, ins);
    }

    void ReplaceInstruction()
    {
        if (!BeginRungEdit(out _)) return;
        if (_canvas.SelectedElement is not Instruction cur) { MessageBox.Show(this, "Select an instruction first.", "Ladder editor"); return; }
        var menu = new ContextMenuStrip();
        foreach (var s in InstructionTable.Palette.Where(s => InstructionSets.Supports(_doc!.Program, s.Mnemonic, out _)))
        {
            var spec = s;
            menu.Items.Add(spec.Mnemonic, null, (_, _) =>
            {
                var seed = spec.Roles.Length == cur.Operands.Count ? new Instruction(spec.Mnemonic, cur.Operands, new Dictionary<string, string?>(cur.Params)) : null;
                using var d = new InstructionDialog(_edit!.Work, _file, spec, seed);
                if (d.ShowDialog(this) != DialogResult.OK || d.Result is null) return;
                var ins = d.Result; int idx = _canvas.SelectedRung;
                if (EditChange($"Replace {cur.Mnemonic} with {spec.Mnemonic}", (p, r) =>
                {
                    ApplyOperandSideEffects(p, d, ins);
                    LadderDocument.ReplaceElement(r, cur, ins);
                    if (RungRules.PlacementProblem(r.Elements) is { } why) throw new InvalidOperationException($"{spec.Mnemonic} not placed: {why}.");
                }))
                    _canvas.Select(idx, ins);
            });
        }
        menu.Show(Cursor.Position);
    }

    void DeleteInstruction()
    {
        if (!BeginRungEdit(out _)) return;
        if (_canvas.SelectedElement is not Instruction cur) { MessageBox.Show(this, "Select an instruction first.", "Ladder editor"); return; }
        int idx = _canvas.SelectedRung;
        if (EditChange($"Delete {cur.Mnemonic}", (_, r) => LadderDocument.DeleteElement(r, cur))) _canvas.Select(idx, null);
    }

    /// <summary>Drop an address on an operand of an instruction on the rung being edited (type-checked).</summary>
    /// <summary>Palette buttons: click inserts after the selection; drag drops at an insert point on the canvas.</summary>
    static void MakeDragSource(Control b, string mnemonic)
    {
        Point down = Point.Empty; bool armed = false;
        b.MouseDown += (_, e) => { if (e.Button == MouseButtons.Left) { down = e.Location; armed = true; } };
        b.MouseUp += (_, _) => armed = false;
        b.MouseMove += (_, e) =>
        {
            if (!armed || e.Button != MouseButtons.Left) return;
            var ds = SystemInformation.DragSize;
            if (Math.Abs(e.X - down.X) < ds.Width && Math.Abs(e.Y - down.Y) < ds.Height) return;
            armed = false;
            b.DoDragDrop(new DataObject(LadderCanvas.InstructionFormat, mnemonic), DragDropEffects.Copy);
        };
    }

    /// <summary>Palette drop: start (or keep) rung edit on that rung, then insert at the same insert point.</summary>
    void DropInstruction(int rungIdx, int gap, string mnemonic)
    {
        if (_doc is null || !InstructionTable.All.TryGetValue(mnemonic, out var spec)) return;
        var path = GapPath(rungIdx, gap);
        _canvas.Select(rungIdx, null);
        if (!BeginRungEdit(out _)) return;
        Refresh(false);
        // the edit copy has the same structure, so the same gap index names the same insert point
        var blk = _canvas.Blocks.FirstOrDefault(x => x.Index == rungIdx && !x.IsEnd);
        if (blk is null || gap >= blk.Drawing.Gaps.Count || GapPath(rungIdx, gap) != path) { MessageBox.Show(this, "The drop point moved; drop again.", "Drop instruction"); return; }
        var g = blk.Drawing.Gaps[gap];
        PlaceFromPalette(spec, (g.Owner, g.Index));
    }

    string GapPath(int rungIdx, int gap)
    {
        var blk = _canvas.Blocks.FirstOrDefault(x => x.Index == rungIdx && !x.IsEnd);
        return blk is null || gap >= blk.Drawing.Gaps.Count ? "" : $"{blk.Drawing.Gaps[gap].Index}/{blk.Drawing.Gaps[gap].Owner.Count}/{blk.Drawing.Gaps.Count}";
    }

    /// <summary>Address drop on an instruction: one operand takes it; several ask which (refused ones greyed with the reason).</summary>
    void DropAddressMenu(int rungIdx, Instruction target, string address)
    {
        if (_doc is null) return;
        if (_edit is null || _edit.File != _file || _edit.Index != rungIdx)
        { MessageBox.Show(this, "Addresses can be dropped only on the rung in rung edit mode (Edit > Start Rung Edit, or double-click the rung number).", "Drop address"); return; }
        var spec = InstructionTable.Get(target.Mnemonic);
        if (target.Operands.Count == 1) { DropAddress(rungIdx, target, 0, address); return; }
        var menu = new ContextMenuStrip();
        for (int i = 0; i < target.Operands.Count && i < spec.Roles.Length; i++)
        {
            int k = i;
            var why = LadderDocument.CheckOperandDrop(_edit.Work, _file, target, k, address);
            var it = new ToolStripMenuItem($"{address} into operand {k + 1} ({spec.Roles[k]}, now {target.Operands[k].Text()})", null, (_, _) => DropAddress(rungIdx, target, k, address))
            { Enabled = why is null, ToolTipText = why ?? "" };
            menu.Items.Add(it);
        }
        menu.Show(Cursor.Position);
    }

    void DropAddress(int rungIdx, Instruction target, int operand, string address)
    {
        if (_doc is null) return;
        if (_edit is null || _edit.File != _file || _edit.Index != rungIdx)
        { MessageBox.Show(this, "Addresses can be dropped only on the rung in rung edit mode (Edit > Start Rung Edit).", "Drop address"); return; }
        if (LadderDocument.CheckOperandDrop(_edit.Work, _file, target, operand, address) is { } why)
        { MessageBox.Show(this, why, "Drop address refused", MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }
        Instruction? repl = null;
        if (EditChange($"Set {target.Mnemonic} operand to {address}", (_, r) => repl = LadderDocument.SetOperand(r, target, operand, address)) && repl is not null)
            _canvas.Select(rungIdx, repl);
    }

    // ---------------- verify, save, export ----------------
    List<VerifyIssue> RunVerify(bool show)
    {
        _issues.BeginUpdate(); _issues.Items.Clear();
        var list = _doc is null ? new List<VerifyIssue>() : ProgramVerifier.Verify(CurrentProgram!, _doc.BinaryMap);
        _canvas.Unhealthy = _doc is null ? new Dictionary<int, List<string>>() : RungHealth.Problems(CurrentProgram!, _file, _doc.BinaryMap);
        _canvas.Invalidate();
        foreach (var i in list)
        {
            var it = new ListViewItem(new[] { i.Severity.ToString(), i.File?.ToString() ?? "", i.Rung?.ToString("0000") ?? "", i.Message }) { Tag = i };
            it.ForeColor = i.Severity switch { Severity.Error => Color.Firebrick, Severity.Warning => Color.DarkOrange, _ => Color.DimGray };
            _issues.Items.Add(it);
        }
        if (list.All(i => i.Severity != Severity.Error))
            _issues.Items.Insert(0, new ListViewItem(new[] { "OK", "", "", $"Verify: 0 errors, {list.Count(i => i.Severity == Severity.Warning)} warning(s). Every rung serializes to SLC text." + (_doc?.BinaryMap is null ? "" : " Binary check uses " + _doc.BinaryMapSource) }) { ForeColor = Color.DarkGreen });
        _issues.EndUpdate();
        if (show && _doc is not null)
            _status.Text = $"Verify: {list.Count(i => i.Severity == Severity.Error)} error(s), {list.Count(i => i.Severity == Severity.Warning)} warning(s)";
        return list;
    }

    void SaveAs()
    {
        if (_doc is null || !FinishEdit("Save As writes the accepted program only.")) return;
        var errs = RunVerify(true).Where(i => i.Severity == Severity.Error).ToList();
        var missingTb = _doc.Program.Files.SelectMany(f => f.Rungs).Select(r => SlcFormat.MissingTimeBase(r.Elements)).FirstOrDefault(x => x is not null);
        if (errs.Count > 0 || missingTb is not null)
        {
            MessageBox.Show(this, "Fix these before saving:\n\n" + string.Join("\n", errs.Take(15).Select(e => e.ToString())) +
                (missingTb is null ? "" : $"\nTime base of {missingTb} is unknown (binary uploads do not carry it). Edit the timer and pick a time base."),
                "Save As .SLC", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        var empties = LadderDocument.EmptyPlaces(_doc.Program);
        if (empties.Count > 0 && MessageBox.Show(this, "These are written as they are: an empty rung as SOR EOR, an empty branch leg as NXB with nothing after it.\n\n" +
                string.Join("\n", empties.Take(15)) + "\n\nThe RSLogix 500 references on this computer do not say whether RSLogix accepts them when importing. Save anyway?",
                "Save As .SLC", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;
        if (_doc.Program.SlcHeaderText is null)
        {
            if (MessageBox.Show(this, "This program came from a binary upload, which does not record the processor type or the SLC header.\n\nChoose an .SLC whose START/SLOT header and PROJECT names should be reused (for the bench: BENCH_R0_ML1100.SLC).",
                    "Save As .SLC", MessageBoxButtons.OKCancel, MessageBoxIcon.Information) != DialogResult.OK) return;
            using var od = new OpenFileDialog { Filter = "RSLogix 500 library (*.SLC)|*.slc", Title = "Header template .SLC (read only)" };
            if (od.ShowDialog(this) != DialogResult.OK) return;
            try { var tpl = SlcFormat.Load(od.FileName); _doc.ProtectedPaths.Add(Path.GetFullPath(od.FileName)); SlcFormat.AdoptHeader(_doc.Program, tpl); }
            catch (Exception ex) when (ex is IOException or FormatException) { MessageBox.Show(this, ex.Message, "Header template"); return; }
        }
        var src = _doc.Program.Source;
        var suggested = LadderDocument.DefaultSaveName(src, DateTime.Now);
        using var d = new SaveFileDialog
        {
            Filter = "RSLogix 500 library (*.SLC)|*.slc", Title = "Save As .SLC (new file only)", OverwritePrompt = false,
            InitialDirectory = Path.GetDirectoryName(suggested), FileName = Path.GetFileName(suggested), AddExtension = true, DefaultExt = "SLC",
        };
        if (d.ShowDialog(this) != DialogResult.OK) return;
        try
        {
            var (slc, side) = _doc.SaveAsSlc(d.FileName, new SlcFormat.WriteOptions { EmbedRungComments = _embed.Checked });
            _doc.ProtectedPaths.Add(slc); _doc.ProtectedPaths.Add(side);
            _status.Text = $"Saved {slc} and {Path.GetFileName(side)} (source files untouched)";
            UpdateUi();
            if (MessageBox.Show(this, $"Saved:\n{slc}\n{side}\n\nReload the saved file now to check it?", "Save As .SLC", MessageBoxButtons.YesNo, MessageBoxIcon.Information) == DialogResult.Yes)
                Open(slc);
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or UnauthorizedAccessException)
        { MessageBox.Show(this, ex.Message, "Save As .SLC", MessageBoxButtons.OK, MessageBoxIcon.Error); }
    }

    void ExportBinary()
    {
        if (_doc is null || !FinishEdit("Export uses the accepted program only.")) return;
        if (_doc.BinaryMap is null) { MessageBox.Show(this, "Open an upload folder, or set File > Reference upload folder, first. Its SYS 0 directory gives the data pointers.", "Export rung bytes"); return; }
        using var d = new FolderBrowserDialog { Description = "Parent folder for the export (a new timestamped subfolder is created)", UseDescriptionForTitle = true };
        if (d.ShowDialog(this) != DialogResult.OK) return;
        var target = Path.Combine(d.SelectedPath, $"ladder-bytes-{DateTime.Now:yyyyMMdd-HHmmss}");
        try
        {
            var dir = _doc.ExportBinary(target);
            MessageBox.Show(this, $"Rung bytes written for review to\n{dir}\n\nNothing was sent anywhere. These files are not a downloadable image.", "Export rung bytes", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (NotObservedException ex) { MessageBox.Show(this, ex.Message, "Export refused", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or KeyError) { MessageBox.Show(this, ex.Message, "Export rung bytes", MessageBoxButtons.OK, MessageBoxIcon.Error); }
    }

    // ---------------- snapshot (for testing without clicking) ----------------
    public Bitmap SnapshotCanvas() => _canvas.RenderToBitmap();
    public void SelectForSnapshot(int file, int rung, int elementIndex)
    {
        SelectFileNode(file); _file = file; _canvas.SetProgram(CurrentProgram, file);
        var f = CurrentProgram?.FindFile(file);
        if (f is null || rung >= f.Rungs.Count) return;
        _canvas.Select(rung, elementIndex >= 0 && elementIndex < f.Rungs[rung].Elements.Count ? f.Rungs[rung].Elements[elementIndex] : null);
    }
    public LadderDocument? Document => _doc;
}
