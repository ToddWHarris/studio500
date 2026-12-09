// Copyright (c) Bartlow Enterprises. All rights reserved.
// Offline instruction operand dialog. Uses AddressAssist and InstructionSpec from Studio500.Ladder.
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Studio500.Ladder;

namespace Studio500.Desktop;

public sealed class InstructionEditWindow : Window
{
    readonly LadderProgram _program;
    readonly InstructionSpec _spec;
    readonly Instruction? _existing;
    readonly List<(TextBox Box, OperandRole Role, TextBlock Status)> _ops = new();
    readonly ComboBox? _timeBase;
    readonly NumericUpDown? _preset, _accum;
    readonly TextBox? _expr;
    readonly TextBlock? _exprStatus;
    readonly CheckBox _extend = new() { Content = "Extend the data file if the element does not exist (B, N, T, C, R only)" };

    public Instruction? Result { get; private set; }
    public string? TimeBase => _spec.IsTimer ? _timeBase?.SelectedItem as string : null;
    public int Preset => _preset is null ? 0 : (int)(_preset.Value ?? 0);
    public int Accum => _accum is null ? 0 : (int)(_accum.Value ?? 0);
    public bool ExtendData => _extend.IsChecked == true;

    public InstructionEditWindow(LadderProgram program, InstructionSpec spec, Instruction? existing)
    {
        _program = program; _spec = spec; _existing = existing;
        Title = $"{spec.Mnemonic} {(spec.Title.Length > 0 ? spec.Title : spec.Help)} (RM p.{spec.RmPage})";
        Width = 560; SizeToContent = SizeToContent.Height; WindowStartupLocation = WindowStartupLocation.CenterOwner;
        CanResize = false;

        var root = new StackPanel { Margin = new Avalonia.Thickness(16), Spacing = 8 };
        root.Children.Add(new TextBlock
        {
            Text = "Offline edit only. Addresses are checked against this program's data table.",
            Foreground = StudioUi.MutedBrush, TextWrapping = TextWrapping.Wrap
        });

        for (int k = 0; k < spec.Roles.Length; k++)
        {
            var role = spec.Roles[k];
            var label = spec.BoxFields.FirstOrDefault(f => f.Index == k)?.Label ?? role.ToString();
            var box = new TextBox { Width = 220, Text = existing is not null && k < existing.Operands.Count ? existing.Operands[k].Text() : "" };
            var st = new TextBlock { TextWrapping = TextWrapping.Wrap };
            var row = new StackPanel { Spacing = 2 };
            row.Children.Add(new TextBlock { Text = label, FontWeight = FontWeight.SemiBold });
            row.Children.Add(box);
            row.Children.Add(st);
            root.Children.Add(row);
            box.TextChanged += (_, _) => Validate();
            _ops.Add((box, role, st));
        }

        if (spec.HasExpression)
        {
            // CPT Expression (1766-RM001J pp.156-158): Table 99 words, addresses, numbers and parentheses, up to 255 characters.
            _expr = new TextBox { Width = 480, Text = existing?.Expression?.Trim() ?? "" };
            _exprStatus = new TextBlock { TextWrapping = TextWrapping.Wrap };
            var row = Labeled("Expression", _expr);
            row.Children.Add(_exprStatus);
            root.Children.Add(row);
            _expr.TextChanged += (_, _) => Validate();
        }
        if (spec.IsTimer)
        {
            _timeBase = new ComboBox { Width = 160, ItemsSource = new[] { "0.01", "0.001", "1.0" } };
            _timeBase.SelectedItem = existing?.TimeBase ?? "0.01";
            root.Children.Add(Labeled("Time base", _timeBase));
        }
        if (spec.IsTimer || spec.IsCounter)
        {
            int pre = 0, acc = 0;
            if (existing is not null && existing.Operands.Count > 0
                && program.Data.TryGetValue(existing.Operands[0].DataKey, out var df))
            {
                var w = df.ElementWords(existing.Operands[0].Element);
                if (w.Length > 1) pre = FileTypes.S16(w[1]);
                if (w.Length > 2) acc = FileTypes.S16(w[2]);
            }
            _preset = new NumericUpDown { Width = 160, Minimum = 0, Maximum = 32767, Value = pre };
            _accum = new NumericUpDown { Width = 160, Minimum = 0, Maximum = 32767, Value = acc };
            root.Children.Add(Labeled("Preset", _preset));
            root.Children.Add(Labeled("Accum", _accum));
        }
        root.Children.Add(_extend);

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right };
        var cancel = new Button { Content = "Cancel" };
        var ok = new Button { Content = "OK" };
        cancel.Click += (_, _) => { Close(false); };
        ok.Click += (_, _) => { if (Build()) Close(true); };
        buttons.Children.Add(cancel);
        buttons.Children.Add(ok);
        // the owner window X with changed fields asks Save / Don't Save / Cancel (Save = OK).
        UnsavedGuard.ForForm(this, ok, "this instruction");
        root.Children.Add(buttons);
        Content = root;
        Validate();
    }

    static StackPanel Labeled(string label, Control c)
    {
        var p = new StackPanel { Spacing = 2 };
        p.Children.Add(new TextBlock { Text = label, FontWeight = FontWeight.SemiBold });
        p.Children.Add(c);
        return p;
    }

    void Validate()
    {
        foreach (var (box, _, st) in _ops)
        {
            var t = box.Text?.Trim() ?? "";
            if (t.Length == 0) { st.Text = "Required"; st.Foreground = StudioUi.DangerBrush; continue; }
            try
            {
                SlcFormat.ParseOperand(t);
                st.Text = "OK";
                st.Foreground = StudioUi.OkBrush;
            }
            catch (Exception ex)
            {
                st.Text = ex.Message;
                st.Foreground = StudioUi.DangerBrush;
            }
        }
        if (_expr is not null && _exprStatus is not null)
        {
            try
            {
                CptExpression.Check(_expr.Text ?? "");
                _exprStatus.Text = "OK"; _exprStatus.Foreground = StudioUi.OkBrush;
            }
            catch (FormatException ex) { _exprStatus.Text = ex.Message; _exprStatus.Foreground = StudioUi.DangerBrush; }
        }
    }

    bool Build()
    {
        Validate();
        try
        {
            var ops = new List<Operand>();
            foreach (var (box, _, st) in _ops)
            {
                var t = box.Text?.Trim() ?? "";
                if (string.IsNullOrEmpty(t)) { return false; }
                ops.Add(SlcFormat.ParseOperand(t));
            }
            var prm = _spec.IsTimer ? new Dictionary<string, string?> { ["time_base"] = TimeBase } : null;
            if (_expr is not null)
            {
                CptExpression.Check(_expr.Text ?? "");
                prm = new Dictionary<string, string?> { ["expression"] = CptExpression.Stored(_expr.Text ?? "") };
            }
            Result = new Instruction(_spec.Mnemonic, ops, prm);
            if (_spec.IsTimer)
            {
                bool same = _existing is not null && _existing.Mnemonic == _spec.Mnemonic && _existing.TimeBase == Result.TimeBase;
                Result.TimeBaseSource = same ? _existing!.TimeBaseSource : TimeBaseSource.Edited;
                Result.Opcode = same ? _existing!.Opcode : null;
            }
            return true;
        }
        catch (Exception ex)
        {
            // keep the window open
            Title = _spec.Mnemonic + " - " + ex.Message;
            return false;
        }
    }
}
