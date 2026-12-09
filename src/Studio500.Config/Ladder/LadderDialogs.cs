// Copyright (c) Bartlow Enterprises. All rights reserved.
// Dialogs for the offline ladder editor: instruction operands, rung comment, rung text.
using Studio500.Ladder;

namespace Studio500.Config.Ladder;

/// <summary>Edit the operands of one instruction, with live address validation against the data table,
/// completions from the program (data files and symbols), and the Symbol and Description of each address.</summary>
public sealed class InstructionDialog : Form
{
    sealed class OpRow
    {
        public required TextBox Box; public required Label Status; public required OperandRole Role;
        public required TextBox Sym; public required TextBox Desc; public required LinkLabel DocHint;
        public readonly DocAutofill Auto = new();
        public string? Address; public bool Suppress;
    }

    readonly LadderProgram _p; readonly int _file; readonly InstructionSpec _spec;
    readonly List<OpRow> _ops = new();
    readonly ComboBox _tb = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 120 };
    readonly NumericUpDown _pre = new() { Width = 120 }, _acc = new() { Width = 120 };
    readonly TextBox _expr = new() { Width = 520 };
    readonly Label _exprNote = new() { AutoSize = true, MaximumSize = new Size(640, 0), ForeColor = Color.DimGray };
    readonly CheckBox _extend = new() { Text = "Extend the data file if the element does not exist (B, N, T, C, R only)", AutoSize = true };
    readonly Label _info = new() { AutoSize = true, MaximumSize = new Size(640, 0), ForeColor = Color.DimGray };
    readonly Button _ok = new() { Text = "OK", DialogResult = DialogResult.OK, AutoSize = true };
    readonly ListBox _suggest = new() { Width = 520, Height = 120, IntegralHeight = false };
    readonly Label _suggestLabel = new() { AutoSize = true, ForeColor = Color.DimGray, Text = "Suggestions" };
    int _focus = 0;

    public Instruction? Result { get; private set; }
    public string? TimeBase => _spec.IsTimer ? (string?)_tb.SelectedItem : null;
    public int Preset => (int)_pre.Value;
    public int Accum => (int)_acc.Value;
    public bool ExtendData => _extend.Checked;
    /// <summary>Symbol and Description changes to apply with the instruction (same undo step).</summary>
    public List<(string Address, string Symbol, List<string> Description)> DocEdits { get; } = new();

    readonly Instruction? _existing;

    public InstructionDialog(LadderProgram p, int file, InstructionSpec spec, Instruction? existing)
    {
        _p = p; _file = file; _spec = spec; _existing = existing;
        Text = $"{spec.Mnemonic} {(spec.Title.Length > 0 ? spec.Title : spec.Help)} ({spec.Manual} p.{spec.RmPage})";
        FormBorderStyle = FormBorderStyle.FixedDialog; MinimizeBox = MaximizeBox = false; StartPosition = FormStartPosition.CenterParent;
        AutoSize = true; AutoSizeMode = AutoSizeMode.GrowAndShrink; Padding = new Padding(10);
        var t = new TableLayoutPanel { ColumnCount = 3, AutoSize = true, Dock = DockStyle.Fill };
        int row = 0;
        for (int k = 0; k < spec.Roles.Length; k++)
        {
            var role = spec.Roles[k];
            var label = spec.BoxFields.FirstOrDefault(f => f.Index == k)?.Label ?? RoleName(role);
            var box = new TextBox { Width = 180, Text = existing is not null && k < existing.Operands.Count ? existing.Operands[k].Text() : "", CharacterCasing = CharacterCasing.Normal };
            var st = new Label { AutoSize = true, MaximumSize = new Size(440, 0) };
            var sym = new TextBox { Width = 180, CharacterCasing = CharacterCasing.Upper, MaxLength = AddressAssist.SymbolMax };
            var desc = new TextBox { Width = 180, Height = 72, Multiline = true, ScrollBars = ScrollBars.Vertical, Font = new Font(FontFamily.GenericMonospace, 8.5f), MaxLength = AddressAssist.DescriptionLines * AddressAssist.DescriptionLineMax + 8 };
            var hint = new LinkLabel { AutoSize = true, MaximumSize = new Size(440, 0) };
            var r = new OpRow { Box = box, Status = st, Role = role, Sym = sym, Desc = desc, DocHint = hint };
            int idx = k;
            t.Controls.Add(new Label { Text = label, AutoSize = true, Anchor = AnchorStyles.Left, Font = new Font(Font, FontStyle.Bold) }, 0, row);
            t.Controls.Add(box, 1, row); t.Controls.Add(st, 2, row); row++;
            if (role != OperandRole.ProgramFile)
            {
                t.Controls.Add(new Label { Text = "  Symbol", AutoSize = true, Anchor = AnchorStyles.Left }, 0, row);
                t.Controls.Add(sym, 1, row); t.Controls.Add(hint, 2, row); row++;
                t.Controls.Add(new Label { Text = "  Description\n  (5 x 20)", AutoSize = true, Anchor = AnchorStyles.Left }, 0, row);
                t.Controls.Add(desc, 1, row); row++;
            }
            _ops.Add(r);
            box.TextChanged += (_, _) => { _focus = idx; Revalidate(); FillSuggestions(); };
            box.Enter += (_, _) => { _focus = idx; FillSuggestions(); };
            box.KeyDown += (_, e) =>
            {
                if (e.KeyCode == Keys.Down && _suggest.Items.Count > 0) { _suggest.Focus(); _suggest.SelectedIndex = 0; e.Handled = true; }
            };
            sym.TextChanged += (_, _) => { if (!r.Suppress) { r.Auto.UserEdited(sym.Text, desc.Text); Revalidate(); } };
            desc.TextChanged += (_, _) =>
            {
                if (r.Suppress) return;
                var cur = AddressAssist.DescriptionLinesOf(r.Auto.Description);
                var want = AddressAssist.DescriptionLinesOf(desc.Text);
                var stopped = DocFieldLimits.StopDescriptionAtLimit(cur, want);
                var joined = string.Join("\r\n", stopped);
                if (joined != (desc.Text ?? "").Replace("\n", "\r\n"))
                {
                    int pos = desc.SelectionStart;
                    r.Suppress = true;
                    desc.Text = string.Join(Environment.NewLine, stopped);
                    desc.SelectionStart = Math.Min(pos, desc.TextLength);
                    r.Suppress = false;
                }
                r.Auto.UserEdited(sym.Text, desc.Text);
                Revalidate();
            };
            sym.MaxLength = DocFieldLimits.EditorMaxLength(AddressAssist.SymbolMax, sym.Text);
            sym.TextChanged += (_, _) =>
            {
                var cap = DocFieldLimits.EditorMaxLength(AddressAssist.SymbolMax, sym.Text);
                if (sym.MaxLength != cap) sym.MaxLength = cap;
            };
            hint.LinkClicked += (_, _) => { r.Auto.UseExisting(); ShowAuto(r); Revalidate(); };
        }
        t.Controls.Add(_suggestLabel, 0, row); t.Controls.Add(_suggest, 1, row); t.SetColumnSpan(_suggest, 2); row++;
        _suggest.DoubleClick += (_, _) => PickSuggestion();
        _suggest.KeyDown += (_, e) => { if (e.KeyCode == Keys.Enter) { PickSuggestion(); e.Handled = true; e.SuppressKeyPress = true; } };
        if (spec.HasExpression)
        {
            // CPT Expression (1766-RM001J pp.156-158).
            _expr.Text = existing?.Expression?.Trim() ?? "";
            t.Controls.Add(new Label { Text = "Expression", AutoSize = true, Anchor = AnchorStyles.Left }, 0, row);
            t.Controls.Add(_expr, 1, row); t.SetColumnSpan(_expr, 2); row++;
            t.Controls.Add(_exprNote, 1, row); t.SetColumnSpan(_exprNote, 2); row++;
            _expr.TextChanged += (_, _) => Revalidate();
        }
        if (spec.IsTimer || spec.IsCounter)
        {
            _pre.Minimum = spec.IsTimer ? 0 : -32768; _pre.Maximum = 32767;
            _acc.Minimum = spec.IsTimer ? 0 : -32768; _acc.Maximum = 32767;
            if (spec.IsTimer)
            {
                _tb.Items.AddRange(InstructionTable.TimeBases);
                string? cur = null; existing?.Params.TryGetValue("time_base", out cur);
                if (cur is not null && !_tb.Items.Contains(cur)) _tb.Items.Add(cur);
                _tb.SelectedItem = cur ?? "0.01";
                t.Controls.Add(new Label { Text = "Time Base", AutoSize = true, Anchor = AnchorStyles.Left }, 0, row);
                t.Controls.Add(_tb, 1, row);
                string tbNote = cur is null && existing is not null ? "unknown; pick one (bench uses 0.01)"
                    : existing?.TimeBaseSource == TimeBaseSource.Opcode && existing.Opcode is byte opc ? $"seconds, from opcode 0x{opc:X2} (p.168)"
                    : existing?.TimeBaseSource == TimeBaseSource.SlcText ? "seconds, from the .SLC text (p.168)" : "seconds (p.168)";
                t.Controls.Add(new Label { Text = tbNote, AutoSize = true }, 2, row++);
            }
            t.Controls.Add(new Label { Text = "Preset", AutoSize = true, Anchor = AnchorStyles.Left }, 0, row); t.Controls.Add(_pre, 1, row++);
            t.Controls.Add(new Label { Text = "Accum", AutoSize = true, Anchor = AnchorStyles.Left }, 0, row); t.Controls.Add(_acc, 1, row++);
            if (existing is not null && existing.Operands.Count > 0 && p.Data.TryGetValue(existing.Operands[0].DataKey, out var df) && existing.Operands[0].Element < df.ElementCount)
            {
                var w = df.ElementWords(existing.Operands[0].Element);
                _pre.Value = Math.Clamp(FileTypes.S16(w[1]), (int)_pre.Minimum, 32767); _acc.Value = Math.Clamp(FileTypes.S16(w[2]), (int)_acc.Minimum, 32767);
            }
        }
        t.Controls.Add(_extend, 0, row); t.SetColumnSpan(_extend, 3); row++;
        _extend.CheckedChanged += (_, _) => Revalidate();
        _info.Text = (p.SourceKind == ProgramSourceKind.Slc
            ? "O, I and S addresses are checked for syntax only (the .SLC has no DATA for them). Only slot 0 I/O is modeled."
            : "Addresses are checked against the data files in the upload.") +
            " Type an address or a symbol (any case); Down arrow or double-click picks a suggestion. Symbol and Description belong to the address and are saved in the .EAS on Save As.";
        if (!spec.HasBinaryEncoding) _info.Text += $" {spec.Mnemonic} has no observed processor opcode: binary export will refuse rungs that use it.";
        t.Controls.Add(_info, 0, row); t.SetColumnSpan(_info, 3); row++;
        var buttons = new FlowLayoutPanel { FlowDirection = FlowDirection.RightToLeft, AutoSize = true, Dock = DockStyle.Fill };
        var cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, AutoSize = true };
        buttons.Controls.Add(cancel); buttons.Controls.Add(_ok);
        t.Controls.Add(buttons, 0, row); t.SetColumnSpan(buttons, 3);
        Controls.Add(t);
        AcceptButton = _ok; CancelButton = cancel;
        _ok.Click += (_, _) => { if (!Build()) DialogResult = DialogResult.None; };
        Revalidate(); FillSuggestions();
    }

    static string RoleName(OperandRole r) => r switch
    {
        OperandRole.Bit => "Bit address", OperandRole.Source => "Source", OperandRole.Dest => "Dest",
        OperandRole.Timer => "Timer", OperandRole.Counter => "Counter", OperandRole.ResetTarget => "Address",
        OperandRole.ProgramFile => "SBR File Number", _ => r.ToString(),
    };

    void FillSuggestions()
    {
        if (_focus < 0 || _focus >= _ops.Count) return;
        var r = _ops[_focus];
        _suggest.BeginUpdate(); _suggest.Items.Clear();
        foreach (var c in AddressAssist.Completions(_p, _file, _spec, r.Role, r.Box.Text)) _suggest.Items.Add(new SuggestItem(c));
        _suggest.EndUpdate();
        _suggestLabel.Text = $"Suggestions for\n{(_spec.BoxFields.FirstOrDefault(f => f.Index == _focus)?.Label ?? RoleName(r.Role))}\n({_suggest.Items.Count})";
    }

    sealed record SuggestItem(AddressCompletion C) { public override string ToString() => C.Display; }

    void PickSuggestion()
    {
        if (_suggest.SelectedItem is not SuggestItem si || _focus < 0 || _focus >= _ops.Count) return;
        var box = _ops[_focus].Box;
        box.Text = si.C.Insert; box.Focus(); box.SelectionStart = box.Text.Length;
    }

    /// <summary>Address the operand box resolves to: a valid address, or the address of a typed symbol.</summary>
    string ResolvedText(string txt) =>
        AddressAssist.ResolveSymbol(_p, txt) is { } a && !txt.Contains(':') ? a : txt;

    bool Revalidate()
    {
        bool ok = true;
        if (_spec.HasExpression)
        {
            try { CptExpression.Check(_expr.Text); _exprNote.Text = "Expression OK (1766-RM001J Table 99 words)"; _exprNote.ForeColor = Color.DimGray; }
            catch (FormatException ex) { _exprNote.Text = ex.Message; _exprNote.ForeColor = Color.Firebrick; ok = false; }
        }
        for (int k = 0; k < _ops.Count; k++)
        {
            var r = _ops[k]; var st = r.Status;
            var typed = r.Box.Text.Trim();
            var expected = "expected: " + SlcFormat.ExampleFor(r.Role);
            string? addr = null;
            void Bad(string m) { st.Text = m + (m.Contains("for example", StringComparison.Ordinal) || m.StartsWith("bit addresses", StringComparison.Ordinal) ? "" : $"  ({expected})"); st.ForeColor = Color.Firebrick; ok = false; }
            if (typed.Length == 0) { st.Text = expected; st.ForeColor = Color.DimGray; ok = false; }
            else if (SlcFormat.TypedOperandHint(typed, r.Role) is { } hint) Bad(hint);
            else
            {
                var txt = ResolvedText(typed);
                Operand? op = null;
                try { op = SlcFormat.ParseOperand(txt); }
                catch (FormatException ex) { Bad(ex.Message); }
                if (op is not null)
                {
                    var issues = ProgramVerifier.CheckOperand(_p, _file, _spec, r.Role, op, _p.SourceKind == ProgramSourceKind.Slc);
                    if (_extend.Checked && op.FileType is 'B' or 'N' or 'T' or 'C' or 'R')
                        issues.RemoveAll(i => i.Item2.Contains("beyond", StringComparison.Ordinal));
                    var err = issues.FirstOrDefault(i => i.Item1 == Severity.Error);
                    var warn = issues.FirstOrDefault(i => i.Item1 == Severity.Warning);
                    if (err.Item2 is not null) Bad(err.Item2);
                    else
                    {
                        var inf = LadderLayout.ModelLookup(_p)(op.Text());
                        string sym = txt != typed ? $" (symbol {typed.ToUpperInvariant()} = {op.Text()})" : op.Text() != typed ? $" (as {op.Text()})" : "";
                        st.Text = (warn.Item2 is not null ? warn.Item2 : "OK") + sym + (inf is not null && inf.Symbol.Length > 0 ? $"  <{inf.Symbol}>" : "") +
                                  (inf is not null && inf.Descriptions.Count > 0 ? "  " + string.Join(" / ", inf.Descriptions) : "");
                        st.ForeColor = warn.Item2 is not null ? Color.DarkOrange : Color.DarkGreen;
                        if (op.IsAddress) addr = op.Text();
                    }
                }
            }
            if (addr != r.Address)
            {
                r.Address = addr;
                r.Auto.AddressChanged(_p, addr);
                ShowAuto(r);
            }
            r.Sym.Enabled = r.Desc.Enabled = addr is not null;
            if (!CheckDocs(r)) ok = false;
        }
        if (_spec.Mnemonic is "EQU" or "NEQ" or "LES" or "GRT" or "LEQ" or "GEQ" && _ops.All(o => int.TryParse(o.Box.Text.Trim(), out _)))
        { _ops[1].Status.Text = "both sources cannot be constants (p.180)"; _ops[1].Status.ForeColor = Color.Firebrick; ok = false; }
        _ok.Enabled = ok;
        return ok;
    }

    void ShowAuto(OpRow r)
    {
        r.Suppress = true;
        if (r.Sym.Text != r.Auto.Symbol) r.Sym.Text = r.Auto.Symbol;
        if (r.Desc.Text != r.Auto.Description) r.Desc.Text = r.Auto.Description;
        r.Suppress = false;
    }

    /// <summary>Show the doc hint or the symbol/description problems; false when they block OK.</summary>
    bool CheckDocs(OpRow r)
    {
        if (r.Address is null) { r.DocHint.Text = ""; r.DocHint.Links.Clear(); return true; }
        var probs = AddressAssist.ValidateSymbol(_p, r.Address, r.Sym.Text).Concat(AddressAssist.ValidateDescription(AddressAssist.DescriptionLinesOf(r.Desc.Text))).ToList();
        var err = probs.FirstOrDefault(x => x.Severity == Severity.Error);
        r.DocHint.Links.Clear();
        if (err.Message is not null) { r.DocHint.Text = err.Message; r.DocHint.LinkColor = r.DocHint.ForeColor = Color.Firebrick; return false; }
        if (r.Auto.Hint is { } h)
        {
            r.DocHint.Text = h + "  [Use]"; r.DocHint.ForeColor = Color.DarkOrange;
            r.DocHint.Links.Add(r.DocHint.Text.Length - 5, 5);
            return true;
        }
        var (s0, _) = AddressAssist.ExactDocs(_p, r.Address);
        var ns = r.Sym.Text.Trim().ToUpperInvariant();
        int uses = AddressAssist.UsageCount(_p, r.Address, _existing);
        if (ns != s0 && s0.Length > 0 && uses > 0)
        { r.DocHint.Text = $"notice: {r.Address} is used in {uses} other instruction(s); they show the new symbol too"; r.DocHint.ForeColor = Color.DarkOrange; }
        else r.DocHint.Text = r.Sym.Text.Length > 0 || r.Desc.Text.Length > 0 ? "Symbol and Description of " + r.Address : "";
        if (r.DocHint.ForeColor != Color.DarkOrange) r.DocHint.ForeColor = Color.DimGray;
        return true;
    }

    bool Build()
    {
        if (!Revalidate()) return false;
        var ops = _ops.Select(o => SlcFormat.ParseOperand(ResolvedText(o.Box.Text.Trim()))).ToList();
        var prm = _spec.IsTimer ? new Dictionary<string, string?> { ["time_base"] = (string?)_tb.SelectedItem } : null;
        if (_spec.HasExpression)
        {
            try { CptExpression.Check(_expr.Text); }
            catch (FormatException ex) { _exprNote.Text = ex.Message; _exprNote.ForeColor = Color.Firebrick; return false; }
            prm = new Dictionary<string, string?> { ["expression"] = CptExpression.Stored(_expr.Text) };
        }
        Result = new Instruction(_spec.Mnemonic, ops, prm);
        if (_spec.IsTimer)
        {
            // Keep the original source while the time base is unchanged; otherwise it is an edit.
            bool same = _existing is not null && _existing.Mnemonic == _spec.Mnemonic && _existing.TimeBase == Result.TimeBase;
            Result.TimeBaseSource = same ? _existing!.TimeBaseSource : TimeBaseSource.Edited;
            Result.Opcode = same ? _existing!.Opcode : null;
        }
        DocEdits.Clear();
        foreach (var r in _ops) if (r.Auto.Edit(_p) is { } e && !DocEdits.Any(x => x.Address == e.Address)) DocEdits.Add(e);
        return true;
    }
}

/// <summary>Multi-line text dialog (rung comment, rung text).</summary>
public sealed class TextDialog : Form
{
    readonly TextBox _text;
    readonly Label _status = new() { AutoSize = true, MaximumSize = new Size(640, 0) };
    readonly Func<string, string?>? _validate;
    readonly Button _ok = new() { Text = "OK", DialogResult = DialogResult.OK, AutoSize = true };
    public string Value => _text.Text;

    public TextDialog(string title, string prompt, string initial, bool multiline, Func<string, string?>? validate = null)
    {
        Text = title; _validate = validate;
        FormBorderStyle = FormBorderStyle.Sizable; MinimizeBox = MaximizeBox = false; StartPosition = FormStartPosition.CenterParent;
        Width = 700; Height = multiline ? 300 : 200;
        _text = new TextBox { Text = initial, Multiline = multiline, Dock = DockStyle.Fill, ScrollBars = multiline ? ScrollBars.Vertical : ScrollBars.None, Font = new Font(FontFamily.GenericMonospace, 10), AcceptsReturn = multiline };
        var t = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 4, Padding = new Padding(8) };
        t.RowStyles.Add(new RowStyle(SizeType.AutoSize)); t.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        t.RowStyles.Add(new RowStyle(SizeType.AutoSize)); t.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        t.Controls.Add(new Label { Text = prompt, AutoSize = true, MaximumSize = new Size(660, 0) }, 0, 0);
        t.Controls.Add(_text, 0, 1); t.Controls.Add(_status, 0, 2);
        var buttons = new FlowLayoutPanel { FlowDirection = FlowDirection.RightToLeft, AutoSize = true, Dock = DockStyle.Fill };
        var cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, AutoSize = true };
        buttons.Controls.Add(cancel); buttons.Controls.Add(_ok);
        t.Controls.Add(buttons, 0, 3);
        Controls.Add(t);
        if (!multiline) AcceptButton = _ok;
        CancelButton = cancel;
        _text.TextChanged += (_, _) => Check();
        _ok.Click += (_, _) => { if (!Check()) DialogResult = DialogResult.None; };
        Check();
    }

    bool Check()
    {
        var err = _validate?.Invoke(_text.Text);
        _status.Text = err ?? ""; _status.ForeColor = Color.Firebrick;
        _ok.Enabled = err is null;
        return err is null;
    }
}
