// Copyright (c) Bartlow Enterprises. All rights reserved.
// Non-modal data file windows, Data File Properties, the S2 STATUS window, Force Files windows,
// Controller Properties and Window > Arrange for the OFFLINE ladder editor (the owner's RSLogix 500
// screenshots, 2026-11-23). Nothing here talks to a PLC; PLC-facing actions are present but disabled.
using Studio500.Ladder;

namespace Studio500.Config.Ladder;

static class Gate
{
    public const string RequiresLogin = "requires Engineer login (online/PLC write; not built in the offline editor)";
    public const string NotBuilt = "not built yet in the offline editor";
    public static ToolStripMenuItem Off(string text, string why, Keys keys = Keys.None) =>
        new(text, null, null, keys) { Enabled = false, ToolTipText = why };
}

/// <summary>Open RSLogix 500 help for an instruction from the LOCAL RSLogix install (nothing bundled).
/// Only our own mnemonic to topic-number table is kept (from the help titles).</summary>
static class LocalHelp
{
    public const string Dir = @"C:\Program Files (x86)\Rockwell Software\RSLogix 500 English\Help\SLCINST";
    static readonly Dictionary<string, string> Topic = new()
    {
        ["XIC"] = "201079", ["XIO"] = "201080", ["OTE"] = "201081", ["OTL"] = "201082", ["OTU"] = "201083", ["OSR"] = "201084",
        ["OSF"] = "201304", ["ONS"] = "201310", ["TON"] = "201094", ["TOF"] = "201095", ["RTO"] = "201096", ["CTU"] = "201097",
        ["CTD"] = "201098", ["RES"] = "201099", ["MOV"] = "201069", ["MVM"] = "201070", ["ADD"] = "201038", ["SUB"] = "201039",
        ["MUL"] = "201040", ["DIV"] = "201041", ["EQU"] = "200996", ["NEQ"] = "200997", ["LES"] = "200998", ["GRT"] = "201000",
        ["LEQ"] = "200999", ["GEQ"] = "201001", ["LIM"] = "201003", ["MEQ"] = "201002", ["COP"] = "201029", ["FLL"] = "201030",
        ["JSR"] = "201008",
    };

    public static void Open(IWin32Window owner, string mnemonic)
    {
        if (!Topic.TryGetValue(mnemonic, out var t)) { MessageBox.Show(owner, $"No help topic is mapped for {mnemonic}.", "Instruction help"); return; }
        var path = Path.Combine(Dir, t + ".htm");
        if (!File.Exists(path)) { MessageBox.Show(owner, $"RSLogix 500 help is not installed on this PC:\n{path}\n\n(The editor does not include Rockwell help files.)", "Instruction help"); return; }
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(path) { UseShellExecute = true }); }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException) { MessageBox.Show(owner, ex.Message, "Instruction help"); }
    }
}

/// <summary>Bottom panel shared by data and force windows: Address, Symbol, Desc (docs edit with undo).</summary>
sealed class DocPanel : Panel
{
    readonly LadderDocument _doc;
    readonly Label _addr = new() { AutoSize = true, Font = new Font(FontFamily.GenericMonospace, 10, FontStyle.Bold), Location = new Point(70, 8) };
    readonly TextBox _sym = new() { Location = new Point(70, 32), Width = 200, CharacterCasing = CharacterCasing.Upper, MaxLength = AddressAssist.SymbolMax };
    readonly TextBox _desc = new() { Location = new Point(70, 58), Width = 200, Height = 80, Multiline = true, ScrollBars = ScrollBars.Vertical };
    readonly Button _apply = new() { Text = "Apply", Location = new Point(280, 30), Width = 80 };
    readonly Label _msg = new() { Location = new Point(280, 60), Size = new Size(420, 80), ForeColor = Color.DimGray };
    bool _suppress;
    List<string> _descAtShow = new();
    public string? Address { get; private set; }

    public DocPanel(LadderDocument doc)
    {
        _doc = doc; Height = 146; Dock = DockStyle.Bottom; BorderStyle = BorderStyle.FixedSingle;
        Controls.Add(new Label { Text = "Address", Location = new Point(6, 10), AutoSize = true });
        Controls.Add(new Label { Text = "Symbol", Location = new Point(6, 35), AutoSize = true });
        Controls.Add(new Label { Text = "Desc", Location = new Point(6, 60), AutoSize = true });
        Controls.AddRange(new Control[] { _addr, _sym, _desc, _apply, _msg });
        _apply.Click += (_, _) => Apply();
        _sym.TextChanged += (_, _) =>
        {
            var cap = DocFieldLimits.EditorMaxLength(AddressAssist.SymbolMax, _sym.Text);
            if (_sym.MaxLength != cap) _sym.MaxLength = cap;
        };
        _desc.TextChanged += (_, _) =>
        {
            if (_suppress) return;
            var want = AddressAssist.DescriptionLinesOf(_desc.Text);
            var stopped = DocFieldLimits.StopDescriptionAtLimit(_descAtShow, want);
            var joined = string.Join(Environment.NewLine, stopped);
            if (joined != (_desc.Text ?? ""))
            {
                int pos = _desc.SelectionStart;
                _suppress = true;
                _desc.Text = joined;
                _desc.SelectionStart = Math.Min(pos, _desc.TextLength);
                _suppress = false;
            }
        };
        Show(null);
    }

    public void Show(string? address)
    {
        Address = address; _addr.Text = address ?? "(select a cell)";
        bool on = address is not null; _sym.Enabled = _desc.Enabled = _apply.Enabled = on;
        if (!on) { _sym.Text = _desc.Text = ""; _msg.Text = ""; _descAtShow = new(); return; }
        var (s, d) = AddressAssist.ExactDocs(_doc.Program, address!);
        _descAtShow = d.ToList();
        _suppress = true;
        _sym.MaxLength = DocFieldLimits.EditorMaxLength(AddressAssist.SymbolMax, s);
        _sym.Text = s; _desc.Text = string.Join(Environment.NewLine, d);
        _suppress = false;
        _msg.Text = "Symbol and description are documentation only (saved in the .EAS with Save As). Undo with Ctrl+Z in the ladder window.";
        _msg.ForeColor = Color.DimGray;
    }

    void Apply()
    {
        if (Address is not { } a) return;
        var lines = AddressAssist.DescriptionLinesOf(_desc.Text);
        bool unchanged = string.Equals((_sym.Text ?? "").Trim().ToUpperInvariant(), AddressAssist.ExactDocs(_doc.Program, a).Symbol, StringComparison.Ordinal)
            && lines.SequenceEqual(_descAtShow);
        if (unchanged) { _msg.Text = "No change. Over-limit imported text is kept as-is (not cut)."; _msg.ForeColor = Color.DimGray; return; }
        var errs = AddressAssist.ValidateSymbol(_doc.Program, a, _sym.Text).Concat(AddressAssist.ValidateDescription(lines))
            .Where(x => x.Severity == Severity.Error).Select(x => x.Message).ToList();
        if (errs.Count > 0) { _msg.Text = string.Join("\n", errs); _msg.ForeColor = Color.Firebrick; return; }
        _doc.Edit($"Doc {a}", p => LadderDocument.SetAddressDoc(p, a, _sym.Text, lines));
        _msg.Text = $"{a}: saved in the document (shows on the rungs now)."; _msg.ForeColor = Color.DarkGreen;
    }
}

/// <summary>RSLogix-style data file window (non-modal). Offline values of the loaded program, read-only.</summary>
sealed class DataFileWindow : Form
{
    readonly LadderDocument _doc; readonly string _key;
    readonly DataGridView _grid = new()
    {
        Dock = DockStyle.Fill, ReadOnly = true, AllowUserToAddRows = false, AllowUserToDeleteRows = false, RowHeadersVisible = false,
        SelectionMode = DataGridViewSelectionMode.CellSelect, MultiSelect = false, AllowUserToResizeRows = false,
        Font = new Font(FontFamily.GenericMonospace, 9),
    };
    readonly ComboBox _radix = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 100 };
    readonly DocPanel _panel;
    readonly Label _note = new() { AutoSize = true, ForeColor = Color.DimGray, Padding = new Padding(8, 6, 0, 0) };
    Point _down; bool _armed;

    public string Key => _key;

    public DataFileWindow(LadderDocument doc, string key)
    {
        _doc = doc; _key = key; _panel = new DocPanel(doc);
        Width = 760; Height = 560; StartPosition = FormStartPosition.Manual; ShowInTaskbar = false;
        _radix.Items.AddRange(new object[] { "Decimal", "Hex/BCD", "Binary" }); _radix.SelectedIndex = 0;
        _radix.SelectedIndexChanged += (_, _) => Fill();
        var top = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 34, Padding = new Padding(4) };
        top.Controls.Add(new Label { Text = "Radix:", AutoSize = true, Padding = new Padding(0, 6, 0, 0) });
        top.Controls.Add(_radix);
        var props = new Button { Text = "Properties", Width = 90 }; props.Click += (_, _) => new DataFilePropertiesDialog(_doc, _key).ShowDialog(this);
        top.Controls.Add(props); top.Controls.Add(_note);
        Controls.Add(_grid); Controls.Add(top); Controls.Add(_panel);
        _grid.CellEnter += (_, e) => _panel.Show(AddressAt(e.RowIndex, e.ColumnIndex));
        _grid.CellMouseDown += (_, e) => { if (e.Button == MouseButtons.Left && e.RowIndex >= 0) { _down = Cursor.Position; _armed = true; } };
        _grid.MouseUp += (_, _) => _armed = false;
        _grid.MouseMove += (_, e) =>
        {
            if (!_armed || e.Button != MouseButtons.Left) return;
            var ds = SystemInformation.DragSize;
            if (Math.Abs(Cursor.Position.X - _down.X) < ds.Width && Math.Abs(Cursor.Position.Y - _down.Y) < ds.Height) return;
            _armed = false;
            var c = _grid.CurrentCell; if (c is null) return;
            if (AddressAt(c.RowIndex, c.ColumnIndex) is { } a) _grid.DoDragDrop(new DataObject(LadderCanvas.AddressFormat, a), DragDropEffects.Link | DragDropEffects.Copy);
        };
        doc.Changed += OnChanged;
        FormClosed += (_, _) => doc.Changed -= OnChanged;
        Fill();
    }

    void OnChanged() { if (!IsDisposed) { Fill(); _panel.Show(_panel.Address); } }

    DataFile? File => _doc.Program.Data.TryGetValue(_key, out var f) ? f : null;

    string Val(int v) => _radix.SelectedIndex switch { 1 => $"{v:X4}", 2 => Convert.ToString(v, 2).PadLeft(16, '0'), _ => ((short)v).ToString() };

    static string WordAddr(DataFile f, int w) => f.FileType switch
    {
        'O' or 'I' => $"{f.FileType}:0.{w}",
        'S' => $"S:{w}",
        _ => $"{f.Key}:{w}",
    };

    static string Canon(string s) { try { return SlcFormat.ParseOperand(s).Text(); } catch (FormatException) { return s; } }

    /// <summary>Offset cell: the WORD (B3:0); a bit cell: that BIT (B3:0/5); T/C status cells: the named bit.</summary>
    string? AddressAt(int row, int col)
    {
        if (File is not { } f || row < 0 || col < 0) return null;
        var name = _grid.Columns[col].Name;
        if (f.FileType is 'B' or 'I' or 'O' or 'N' or 'S' or 'R' or 'F')
        {
            if (f.FileType is 'R' or 'F') return Canon($"{f.Key}:{row}");
            var w = WordAddr(f, row);
            return name.StartsWith("b", StringComparison.Ordinal) ? Canon($"{w}/{name[1..]}") : Canon(w);
        }
        var el = $"{f.Key}:{row}";
        return name switch
        {
            "PRE" or "ACC" => Canon($"{el}.{name}"),
            "Offset" or "Base" => Canon(el),
            _ => Canon($"{el}/{name}"),
        };
    }

    void Fill()
    {
        var f = File;
        var cn = _doc.Program.Docs.DataFileComments.TryGetValue(f?.FileNumber ?? -1, out var c) ? c : "";
        Text = f is null ? $"Data File {_key} (not in the program)" : $"Data File {(f.FileType is 'O' or 'I' or 'S' ? $"{f.FileType}{f.FileNumber}" : f.Key)} {cn}  (offline values, read-only)";
        _grid.SuspendLayout(); _grid.Rows.Clear(); _grid.Columns.Clear();
        if (f is null) { _grid.ResumeLayout(); return; }
        void Col(string n, string h, int w) => _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = n, HeaderText = h, Width = w, SortMode = DataGridViewColumnSortMode.NotSortable });
        Col("Offset", "Offset", 90);
        _radix.Enabled = f.FileType is 'N' or 'S' or 'R' or 'F';
        _note.Text = "";
        switch (f.FileType)
        {
            case 'B' or 'I' or 'O':
                for (int b = 15; b >= 0; b--) Col("b" + b, b.ToString(), 26);
                for (int w = 0; w < f.Words.Count; w++)
                {
                    var row = new List<object> { WordAddr(f, w) };
                    for (int b = 15; b >= 0; b--) row.Add(((f.Words[w] >> b) & 1).ToString());
                    _grid.Rows.Add(row.ToArray());
                }
                if (f.FileType is 'I' or 'O') _note.Text = "Words shown as slot 0 (embedded I/O); expansion slot layout is not decoded.";
                break;
            case 'N' or 'S':
                Col("Value", "Value", 160);
                for (int w = 0; w < f.Words.Count; w++) _grid.Rows.Add(WordAddr(f, w), Val(f.Words[w]));
                break;
            case 'T':
                foreach (var n in new[] { "EN", "TT", "DN" }) Col(n, n, 34);
                Col("PRE", "PRE", 70); Col("ACC", "ACC", 70); Col("Base", "Base", 70);
                for (int e = 0; e < f.ElementCount; e++)
                {
                    var w = f.ElementWords(e);
                    _grid.Rows.Add($"{f.Key}:{e}", (w[0] >> 15) & 1, (w[0] >> 14) & 1, (w[0] >> 13) & 1, (short)w[1], (short)w[2], FileTypes.TimeBaseFromTimerCtl(w[0]) ?? "?");
                }
                break;
            case 'C':
                foreach (var n in new[] { "CU", "CD", "DN", "OV", "UN" }) Col(n, n, 34);
                Col("PRE", "PRE", 70); Col("ACC", "ACC", 70);
                for (int e = 0; e < f.ElementCount; e++)
                {
                    var w = f.ElementWords(e);
                    _grid.Rows.Add($"{f.Key}:{e}", (w[0] >> 15) & 1, (w[0] >> 14) & 1, (w[0] >> 13) & 1, (w[0] >> 12) & 1, (w[0] >> 11) & 1, (short)w[1], (short)w[2]);
                }
                break;
            default:
                for (int k = 0; k < f.WordsPerElement; k++) Col("w" + k, $"word {k}", 120);
                for (int e = 0; e < f.ElementCount; e++)
                {
                    var row = new List<object> { $"{f.Key}:{e}" };
                    row.AddRange(f.ElementWords(e).Select(v => (object)Val(v)));
                    _grid.Rows.Add(row.ToArray());
                }
                _note.Text = $"{f.FileType} file: raw words; the element layout is not decoded here.";
                break;
        }
        _grid.ResumeLayout();
    }
}

/// <summary>Data File Properties (General), for every data file. Only the name is editable (the DFILE .EAS row);
/// fields the loaded program does not carry are shown greyed rather than guessed.</summary>
sealed class DataFilePropertiesDialog : Form
{
    public DataFilePropertiesDialog(LadderDocument doc, string key)
    {
        var p = doc.Program; var f = p.Data[key];
        Text = $"Data File Properties: {key}"; FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = MinimizeBox = false;
        StartPosition = FormStartPosition.CenterParent; Width = 460; Height = 400;
        int y = 14;
        Label L(string t, int x, int yy) { var l = new Label { Text = t, Location = new Point(x, yy + 3), AutoSize = true }; Controls.Add(l); return l; }
        TextBox T(string t, int x, int yy, int w, bool en) { var b = new TextBox { Text = t, Location = new Point(x, yy), Width = w, Enabled = en }; Controls.Add(b); return b; }
        L("File:", 12, y); T(f.FileNumber.ToString(), 80, y, 60, false); L("Type:", 160, y); T(f.FileType.ToString(), 210, y, 40, false); y += 30;
        L("Name:", 12, y); var name = T(p.Docs.DataFileComments.GetValueOrDefault(f.FileNumber, ""), 80, y, 200, f.FileType is not ('O' or 'I' or 'S')); y += 30;
        L("Desc:", 12, y); var desc = T("", 80, y, 330, false); desc.PlaceholderText = "not in the loaded documentation"; y += 30;
        L("Elements:", 12, y); T(f.ElementCount.ToString(), 80, y, 60, false); L("Last:", 160, y);
        T(f.ElementCount == 0 ? "" : (f.FileType is 'O' or 'I' ? $"{f.FileType}:0.{f.Words.Count - 1}" : f.FileType == 'S' ? $"S:{f.Words.Count - 1}" : $"{f.Key}:{f.ElementCount - 1}"), 210, y, 100, false); y += 36;
        var attr = new GroupBox { Text = "Attributes / Scope / Protection", Location = new Point(12, y), Size = new Size(420, 110), Enabled = false };
        attr.Controls.Add(new CheckBox { Text = "Debug", Location = new Point(10, 22), AutoSize = true });
        attr.Controls.Add(new RadioButton { Text = "Global", Location = new Point(110, 22), AutoSize = true });
        attr.Controls.Add(new RadioButton { Text = "Local", Location = new Point(190, 22), AutoSize = true });
        attr.Controls.Add(new RadioButton { Text = "Constant", Location = new Point(10, 50), AutoSize = true });
        attr.Controls.Add(new RadioButton { Text = "Static", Location = new Point(110, 50), AutoSize = true });
        attr.Controls.Add(new RadioButton { Text = "None", Location = new Point(190, 50), AutoSize = true });
        attr.Controls.Add(new CheckBox { Text = "Web View Disable", Location = new Point(270, 50), AutoSize = true });
        attr.Controls.Add(new Label { Text = "Not in the loaded .SLC/upload data; shown greyed, not guessed.", Location = new Point(10, 80), AutoSize = true });
        Controls.Add(attr); y += 120;
        var ok = new Button { Text = "OK", Location = new Point(250, y), DialogResult = DialogResult.OK };
        var cancel = new Button { Text = "Cancel", Location = new Point(340, y), DialogResult = DialogResult.Cancel };
        Controls.Add(ok); Controls.Add(cancel); AcceptButton = ok; CancelButton = cancel;
        FormClosing += (_, e) =>
        {
            if (DialogResult != DialogResult.OK || !name.Enabled) return;
            var n = name.Text.Trim();
            if (n.Any(ch => ch is '"' or ',' || ch < ' ' || ch > '~')) { MessageBox.Show(this, "Name: printable ASCII only, no quotes or commas.", Text); e.Cancel = true; return; }
            if (n == p.Docs.DataFileComments.GetValueOrDefault(f.FileNumber, "")) return;
            doc.Edit($"Rename data file {key}", q => { if (n.Length == 0) q.Docs.DataFileComments.Remove(f.FileNumber); else q.Docs.DataFileComments[f.FileNumber] = n; });
        };
    }
}

/// <summary>Data File S2 STATUS window: the 10 RSLogix tabs, read-only, decoded from the loaded S2 words.
/// Clear Major Error is an S-file write and stays disabled.</summary>
sealed class StatusFileWindow : Form
{
    public StatusFileWindow(LadderDocument doc)
    {
        Text = "Data File S2: STATUS (offline values, read-only)"; Width = 640; Height = 480; ShowInTaskbar = false; StartPosition = FormStartPosition.Manual;
        var tabs = new TabControl { Dock = DockStyle.Fill };
        doc.Program.Data.TryGetValue("S2", out var s2);
        foreach (var t in StatusFile.Decode(s2))
        {
            var page = new TabPage(t.Name);
            var lv = new ListView { Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true };
            lv.Columns.Add("Item", 260); lv.Columns.Add("Address", 130); lv.Columns.Add("Value", 220);
            foreach (var i in t.Items) lv.Items.Add(new ListViewItem(new[] { i.Label, i.Address, i.Value }));
            page.Controls.Add(lv);
            if (t.Name == "Errors")
            {
                var b = new Button { Text = "Clear Major Error", Dock = DockStyle.Bottom, Enabled = false };
                page.Controls.Add(b);
                page.Controls.Add(new Label { Text = "Clear Major Error writes the S file: " + Gate.RequiresLogin, Dock = DockStyle.Bottom, Height = 22, ForeColor = Color.DimGray });
            }
            tabs.TabPages.Add(page);
        }
        Controls.Add(tabs);
        if (s2 is null) Controls.Add(new Label { Text = "This program has no S2 data (an .SLC export does not carry O, I or S). Open an upload folder to see S2.", Dock = DockStyle.Top, Height = 34, ForeColor = Color.Firebrick });
    }
}

/// <summary>O0 OUTPUT / I1 INPUT Forces window: offset x bits 15..0; each cell 0, 1 or blank ('.' no force).
/// The loaded program carries no force table, so every cell is blank. Applying forces is an online write.</summary>
sealed class ForceFileWindow : Form
{
    public ForceFileWindow(LadderDocument doc, char type)
    {
        string key = type == 'O' ? "O0" : "I1";
        Text = $"{key} {(type == 'O' ? "OUTPUT" : "INPUT")} Forces (offline, view only)"; Width = 720; Height = 420; ShowInTaskbar = false; StartPosition = FormStartPosition.Manual;
        var grid = new DataGridView { Dock = DockStyle.Fill, ReadOnly = true, AllowUserToAddRows = false, RowHeadersVisible = false, Font = new Font(FontFamily.GenericMonospace, 9), SelectionMode = DataGridViewSelectionMode.CellSelect };
        grid.Columns.Add("Offset", "Offset");
        for (int b = 15; b >= 0; b--) grid.Columns.Add("b" + b, b.ToString());
        foreach (DataGridViewColumn c in grid.Columns) { c.Width = c.Name == "Offset" ? 80 : 26; c.SortMode = DataGridViewColumnSortMode.NotSortable; }
        int words = doc.Program.Data.TryGetValue(key, out var f) ? f.Words.Count : 0;
        for (int w = 0; w < words; w++) grid.Rows.Add(new object[] { $"{type}:0.{w}" }.Concat(Enumerable.Repeat((object)".", 16)).ToArray());
        var panel = new DocPanel(doc);
        grid.CellEnter += (_, e) =>
        {
            if (e.RowIndex < 0) return;
            var name = grid.Columns[e.ColumnIndex].Name; var w = $"{type}:0.{e.RowIndex}";
            string s = name.StartsWith("b", StringComparison.Ordinal) ? $"{w}/{name[1..]}" : w;
            try { s = SlcFormat.ParseOperand(s).Text(); } catch (FormatException) { }
            panel.Show(s);
        };
        var bar = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 34 };
        foreach (var t in new[] { "Enable", "Disable", "Remove All" })
        {
            var b = new Button { Text = t, Enabled = false, Width = 90 };
            new ToolTip().SetToolTip(b, Gate.RequiresLogin); bar.Controls.Add(b);
        }
        bar.Controls.Add(new Label { Text = "No force data in the loaded program ('.' = no force). Applying forces " + Gate.RequiresLogin + ".", AutoSize = true, ForeColor = Color.DimGray, Padding = new Padding(4, 8, 0, 0) });
        Controls.Add(grid); Controls.Add(bar); Controls.Add(panel);
        if (words == 0) bar.Controls.Add(new Label { Text = $"{key} is not in this program.", AutoSize = true, ForeColor = Color.Firebrick, Padding = new Padding(4, 8, 0, 0) });
    }
}

/// <summary>Controller Properties: General, Compiler, Passwords (and Controller Communications, disabled).</summary>
sealed class ControllerPropertiesDialog : Form
{
    public ControllerPropertiesDialog(LadderDocument doc)
    {
        var p = doc.Program;
        Text = "Controller Properties"; FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = MinimizeBox = false; StartPosition = FormStartPosition.CenterParent;
        Width = 520; Height = 430;
        var tabs = new TabControl { Dock = DockStyle.Fill };
        var gen = new TabPage("General"); int y = 14;
        void Row(TabPage pg, string l, string v) { pg.Controls.Add(new Label { Text = l, Location = new Point(12, y + 3), AutoSize = true }); pg.Controls.Add(new TextBox { Text = v, Location = new Point(170, y), Width = 300, ReadOnly = true }); y += 28; }
        Row(gen, "Processor Type:", p.Processor ?? "not in the source");
        gen.Controls.Add(new Label { Text = "Instruction set:", Location = new Point(12, y + 3), AutoSize = true });
        var proc = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Location = new Point(170, y), Width = 120 };
        proc.Items.Add("(from the program)"); foreach (var k in InstructionSets.Processors) proc.Items.Add(k);
        proc.SelectedIndex = p.ProcessorOverride is { } o ? proc.Items.IndexOf(o) : 0;
        gen.Controls.Add(proc);
        var procNote = new Label { Location = new Point(300, y + 3), AutoSize = true, ForeColor = Color.DimGray, Text = $"{InstructionSets.ProcessorOf(p) ?? "unknown"} ({InstructionSets.ProcessorSource(p)})" };
        gen.Controls.Add(procNote); y += 28;
        Row(gen, "Processor Name:", p.Name ?? "");
        Row(gen, "Program Checksum:", "not computed (needs a documented calculation or the PLC)");
        Row(gen, "Program Files:", p.Files.Count.ToString());
        Row(gen, "Data Files:", p.Data.Count.ToString());
        Row(gen, "Memory Used:", "not computed (no documented calculation yet)");
        Row(gen, "Memory Left:", "not computed (no documented calculation yet)");
        tabs.TabPages.Add(gen);

        var comp = new TabPage("Compiler"); y = 14;
        bool? deny = p.Data.TryGetValue("S2", out var s2) && s2.Words.Count > 1 ? ((s2.Words[1] >> 14) & 1) == 1 : null;
        comp.Controls.Add(new CheckBox { Text = "Allow Future Access", Location = new Point(12, y), AutoSize = true, Enabled = false, Checked = deny == false });
        comp.Controls.Add(new Label { Text = deny is null ? "(S:1/14 Deny Future Access not in this program)" : $"(from S:1/14 Deny Future Access = {(deny.Value ? 1 : 0)}; changing it needs a download)", Location = new Point(180, y + 3), AutoSize = true, ForeColor = Color.DimGray }); y += 30;
        foreach (var t in new[] { "Allow Indexing Across Files", "Enable Single Step Test", "Enable Force Protection" })
        { comp.Controls.Add(new CheckBox { Text = t, Location = new Point(12, y), AutoSize = true, Enabled = false }); y += 26; }
        comp.Controls.Add(new Label { Text = "Greyed for ML1100 as in RSLogix 500 (the owner's screenshot).", Location = new Point(12, y + 6), AutoSize = true, ForeColor = Color.DimGray });
        tabs.TabPages.Add(comp);

        var pw = new TabPage("Passwords"); y = 14;
        pw.Controls.Add(new CheckBox { Text = "Encrypt Password", Location = new Point(12, y), AutoSize = true, Enabled = false }); y += 30;
        foreach (var g in new[] { "Password", "Master Password" })
        {
            var gb = new GroupBox { Text = g, Location = new Point(12, y), Size = new Size(460, 60), Enabled = false };
            gb.Controls.Add(new Label { Text = "New:", Location = new Point(10, 26), AutoSize = true });
            gb.Controls.Add(new TextBox { Location = new Point(60, 22), Width = 200, UseSystemPasswordChar = true });
            gb.Controls.Add(new Button { Text = "Remove", Location = new Point(280, 20) });
            pw.Controls.Add(gb); y += 70;
        }
        pw.Controls.Add(new Label { Text = "Passwords are not read or stored by this editor. Password apply " + Gate.RequiresLogin + ".", Location = new Point(12, y), Size = new Size(460, 40), ForeColor = Color.DimGray });
        tabs.TabPages.Add(pw);
        var cc = new TabPage("Controller Communications");
        cc.Controls.Add(new Label { Text = "Offline editor: no driver, no node. " + Gate.RequiresLogin + ".", Location = new Point(12, 14), Size = new Size(460, 40), ForeColor = Color.DimGray });
        tabs.TabPages.Add(cc);

        var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 40, FlowDirection = FlowDirection.RightToLeft };
        var cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel }; var ok = new Button { Text = "OK", DialogResult = DialogResult.OK };
        buttons.Controls.Add(cancel); buttons.Controls.Add(ok);
        Controls.Add(tabs); Controls.Add(buttons); AcceptButton = ok; CancelButton = cancel;
        FormClosing += (_, _) =>
        {
            if (DialogResult != DialogResult.OK) return;
            string? sel = proc.SelectedIndex <= 0 ? null : (string)proc.SelectedItem!;
            if (sel != p.ProcessorOverride) doc.Edit(sel is null ? "Processor from the program" : $"Processor {sel}", q => q.ProcessorOverride = sel);
        };
    }
}

/// <summary>Window > Arrange Windows: Horizontal, Vertical, Cascade, Default Project, Default Toolbars.</summary>
sealed class ArrangeDialog : Form
{
    public string Choice { get; private set; } = "";
    public ArrangeDialog()
    {
        Text = "Arrange Windows"; FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = MinimizeBox = false; StartPosition = FormStartPosition.CenterParent;
        Width = 300; Height = 260;
        int y = 12; RadioButton? first = null;
        var radios = new List<RadioButton>();
        foreach (var t in new[] { "Horizontal", "Vertical", "Cascade", "Default Project", "Default Toolbars" })
        {
            var r = new RadioButton { Text = t, Location = new Point(16, y), AutoSize = true }; first ??= r; radios.Add(r); Controls.Add(r); y += 26;
        }
        first!.Checked = false; radios[3].Checked = true;
        var ok = new Button { Text = "OK", Location = new Point(110, y + 8), DialogResult = DialogResult.OK };
        var cancel = new Button { Text = "Cancel", Location = new Point(195, y + 8), DialogResult = DialogResult.Cancel };
        Controls.Add(ok); Controls.Add(cancel); AcceptButton = ok; CancelButton = cancel;
        FormClosing += (_, _) => Choice = radios.First(r => r.Checked).Text;
    }
}
