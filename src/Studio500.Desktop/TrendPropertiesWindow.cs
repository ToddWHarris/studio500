// Copyright (c) Bartlow Enterprises. All rights reserved.
// Chart Properties for a trend: name, sample rate, time span, Y axis mode and the pens (address, symbol or picker, label,
// color, Min, Max, width, visible). Modeled on the RSLogix 500 / RSTrendX Chart Properties tabs (Pens, X Axis, Y Axis); see
// docs/trend-histogram-20261205.md for what is ours. Works on a copy; OK checks everything, Cancel changes nothing.
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Studio500.Ladder;

namespace Studio500.Desktop;

public sealed class TrendPropertiesWindow : Window
{
    readonly TrendDefinition _def;
    readonly LadderProgram? _program;
    readonly IReadOnlyList<string> _otherNames;
    readonly TextBox _name = new(), _rate = new(), _span = new();
    readonly RadioButton _preset = new() { Content = "Preset: each pen uses its own Min and Max (left axis shows the selected pen)", GroupName = "y" };
    readonly RadioButton _auto = new() { Content = "Automatic: one shared scale fitted to the data in view", GroupName = "y" };
    readonly StackPanel _rows = new() { Spacing = 3 };
    readonly TextBox _add = new() { Width = 220, Watermark = "address or symbol, e.g. T4:0.ACC, B3:0/1" };
    readonly ComboBox _pick = new() { Width = 300, PlaceholderText = "Pick from the program..." };
    readonly TextBlock _err = new() { Foreground = Brushes.Firebrick, TextWrapping = TextWrapping.Wrap };
    readonly List<PenRow> _pens = new();
    List<TrendChoice> _choices = new();

    public bool Accepted { get; private set; }
    public TrendDefinition Result => _def;
    public string ErrorText => _err.Text ?? "";
    public IReadOnlyList<PenRow> Rows => _pens;
    public TextBox AddBox => _add;
    public ComboBox PickBox => _pick;
    public TextBox NameBox => _name;
    public TextBox RateBox => _rate;
    public TextBox SpanBox => _span;

    public sealed class PenRow
    {
        public TextBox Address = new() { Width = 120, FontFamily = StudioUi.Mono }, Label = new() { Width = 130 }, Min = new() { Width = 70 }, Max = new() { Width = 70 }, Width = new() { Width = 45 };
        public ComboBox Color = new() { Width = 100 };
        public CheckBox Visible = new() { Content = "Show", IsChecked = true };
        public Button Remove = new() { Content = "Remove" };
        public Control Row = null!;
    }

    public TrendPropertiesWindow(TrendDefinition def, LadderProgram? program, IReadOnlyList<string> otherNames)
    {
        _def = def.Clone(); _program = program; _otherNames = otherNames;
        Title = "Trend Chart Properties";
        Width = 900; Height = 560; MinWidth = 760; MinHeight = 420;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        _name.Text = _def.Name;
        _rate.Text = (_def.SampleMs / 1000.0).ToString("0.###", CultureInfo.InvariantCulture);
        _span.Text = _def.SpanSeconds.ToString(CultureInfo.InvariantCulture);
        _preset.IsChecked = _def.YMode == TrendYMode.Preset; _auto.IsChecked = _def.YMode == TrendYMode.Auto;
        if (program is not null) { _choices = TrendPick.Choices(program); _pick.ItemsSource = _choices.Select(c => c.Display).ToList(); }

        var general = new StackPanel { Spacing = 6, Margin = new Thickness(0, 0, 0, 8) };
        general.Children.Add(Ui.LabeledRow("Name", _name, 150));
        general.Children.Add(Ui.LabeledRow("Sample rate (seconds)", _rate, 150));
        general.Children.Add(Ui.LabeledRow("Time span (seconds)", _span, 150));
        general.Children.Add(new TextBlock { Text = "Sample rate " + (TrendDefinition.MinSampleMs / 1000.0).ToString("0.#", CultureInfo.InvariantCulture) + " s to 3600 s. Time span 1 s to 24 h (the mouse wheel also zooms the span).", Foreground = StudioUi.MutedBrush, TextWrapping = TextWrapping.Wrap });
        general.Children.Add(new TextBlock { Text = "Y axis", FontWeight = FontWeight.SemiBold, Margin = new Thickness(0, 6, 0, 0) });
        general.Children.Add(_preset); general.Children.Add(_auto);
        general.Children.Add(new TextBlock { Text = "Pens (up to " + TrendDefinition.MaxPens + ")", FontWeight = FontWeight.SemiBold, Margin = new Thickness(0, 6, 0, 0) });

        var add = new Button { Content = "Add pen" };
        var addRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Margin = new Thickness(0, 6, 0, 0) };
        addRow.Children.Add(_add); addRow.Children.Add(add); addRow.Children.Add(_pick);
        var ok = new Button { Content = "OK", MinWidth = 80, IsDefault = true };
        var cancel = new Button { Content = "Cancel", MinWidth = 80, IsCancel = true };
        var bar = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 8, 0, 0) };
        bar.Children.Add(ok); bar.Children.Add(cancel);

        var body = new StackPanel { Margin = new Thickness(14) };
        body.Children.Add(general);
        body.Children.Add(HeaderRow());
        body.Children.Add(_rows);
        body.Children.Add(addRow);
        body.Children.Add(_err);
        var dock = new DockPanel();
        DockPanel.SetDock(bar, Dock.Bottom); bar.Margin = new Thickness(14, 4, 14, 12);
        dock.Children.Add(bar);
        dock.Children.Add(new ScrollViewer { Content = body });
        Content = dock;

        foreach (var p in _def.Pens) AddRow(p);
        add.Click += (_, _) => AddTyped();
        _add.KeyDown += (_, e) => { if (e.Key == Avalonia.Input.Key.Enter) { AddTyped(); e.Handled = true; } };
        _pick.SelectionChanged += (_, _) =>
        {
            if (_pick.SelectedIndex >= 0 && _pick.SelectedIndex < _choices.Count) { _add.Text = _choices[_pick.SelectedIndex].Address; AddTyped(); _pick.SelectedIndex = -1; }
        };
        ok.Click += (_, _) => Confirm();
        cancel.Click += (_, _) => Close();
    }

    static Control HeaderRow()
    {
        var h = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        foreach (var (t, w) in new[] { ("Address", 120), ("Label (legend, CSV)", 130), ("Color", 100), ("Min", 70), ("Max", 70), ("Width", 45) })
            h.Children.Add(new TextBlock { Text = t, Width = w, FontWeight = FontWeight.SemiBold, Foreground = StudioUi.MutedBrush });
        return h;
    }

    public PenRow AddRow(TrendPen p)
    {
        var r = new PenRow();
        r.Address.Text = p.Address; r.Label.Text = p.Label;
        r.Min.Text = p.Min.ToString("R", CultureInfo.InvariantCulture); r.Max.Text = p.Max.ToString("R", CultureInfo.InvariantCulture);
        r.Width.Text = p.Width.ToString("0.#", CultureInfo.InvariantCulture);
        r.Visible.IsChecked = p.Visible;
        var colors = TrendPalette.Colors.ToList();
        if (!colors.Contains(p.Color, StringComparer.OrdinalIgnoreCase)) colors.Add(p.Color);
        r.Color.ItemsSource = colors.Select(c => new ColorItem(c)).ToList();
        r.Color.SelectedIndex = colors.FindIndex(c => string.Equals(c, p.Color, StringComparison.OrdinalIgnoreCase));
        r.Color.ItemTemplate = new Avalonia.Controls.Templates.FuncDataTemplate<ColorItem>((ci, _) =>
        {
            var sp = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
            sp.Children.Add(new Border { Width = 14, Height = 14, Background = new SolidColorBrush(Color.Parse(ci?.Hex ?? "#000000")) });
            sp.Children.Add(new TextBlock { Text = ci?.Hex ?? "" });
            return sp;
        });
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        foreach (Control c in new Control[] { r.Address, r.Label, r.Color, r.Min, r.Max, r.Width, r.Visible, r.Remove }) row.Children.Add(c);
        r.Row = row;
        r.Remove.Click += (_, _) => { _pens.Remove(r); _rows.Children.Remove(row); };
        _pens.Add(r); _rows.Children.Add(row);
        return r;
    }

    sealed record ColorItem(string Hex);

    public void AddTyped()
    {
        _err.Text = "";
        string t = (_add.Text ?? "").Trim();
        if (t.Length == 0) return;
        if (_pens.Count >= TrendDefinition.MaxPens) { _err.Text = "A trend has at most " + TrendDefinition.MaxPens + " pens."; return; }
        var existing = CollectPens(false);
        var pen = TrendAddress.NewPen(t, _program, existing, out var error);
        if (error is not null) { _err.Text = error; return; }
        if (existing.Any(e => e.Address == pen.Address)) { _err.Text = pen.Address + " is already a pen."; return; }
        AddRow(pen);
        _add.Text = "";
    }

    List<TrendPen> CollectPens(bool resolve)
    {
        var o = new List<TrendPen>();
        foreach (var r in _pens)
        {
            var p = new TrendPen { Address = (r.Address.Text ?? "").Trim(), Label = (r.Label.Text ?? "").Trim(), Visible = r.Visible.IsChecked == true };
            if (r.Color.SelectedItem is ColorItem ci) p.Color = ci.Hex;
            double.TryParse(r.Min.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out var mn); p.Min = mn;
            p.Max = double.TryParse(r.Max.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out var mx) ? mx : double.NaN;
            p.Width = double.TryParse(r.Width.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out var w) ? Math.Clamp(w, 0.5, 6) : 1.5;
            if (resolve)
            {
                var info = TrendAddress.Resolve(p.Address, _program);
                if (info.Ok) { p.Address = info.Address; if (p.Label.Length == 0) p.Label = info.Symbol ?? info.Address; }
            }
            o.Add(p);
        }
        return o;
    }

    /// <summary>What OK does: check everything, then close with the new definition. Shows the problems and stays open otherwise.</summary>
    public bool Confirm() { if (!Apply()) return false; Accepted = true; Close(); return true; }

    public bool Apply()
    {
        _err.Text = "";
        var d = new TrendDefinition { Name = (_name.Text ?? "").Trim(), YMode = _auto.IsChecked == true ? TrendYMode.Auto : TrendYMode.Preset, Pens = CollectPens(true) };
        if (!double.TryParse(_rate.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out var rs)) { _err.Text = "Sample rate must be a number of seconds."; return false; }
        if (!int.TryParse(_span.Text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var sp)) { _err.Text = "Time span must be a whole number of seconds."; return false; }
        d.SampleMs = (int)Math.Round(rs * 1000); d.SpanSeconds = sp;
        var problems = d.Problems(_program);
        if (_otherNames.Contains(d.Name, StringComparer.OrdinalIgnoreCase)) problems.Add("Another trend is already named " + d.Name + ".");
        if (problems.Count > 0) { _err.Text = string.Join("\n", problems); return false; }
        _def.Name = d.Name; _def.SampleMs = d.SampleMs; _def.SpanSeconds = d.SpanSeconds; _def.YMode = d.YMode; _def.Pens = d.Pens;
        return true;
    }
}
