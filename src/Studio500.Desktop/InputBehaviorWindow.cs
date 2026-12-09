// Copyright (c) Bartlow Enterprises. All rights reserved.
// "Add input behavior" wizard of the Machine Sim (Dec 2026, a human must be able to build and edit the simulator program,
// and it must be intuitive). One window, three plain questions: which input (every input of the program, embedded and expansion
// slots), what drives it (a switch, follows a PLC output or bit, blinks, one pulse after a trigger, a PLC step number), and the
// times. A sentence under the form says what the sim will do, problems are shown in plain words, and Add / Save builds the ordinary
// devices and rules through SimBehaviors. No JSON is typed. No PLC or emulator contact happens here.
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Studio500.Sim;
using Studio500.Sim.Contracts;

namespace Studio500.Desktop;

public sealed class InputBehaviorWindow : Window
{
    readonly SimDocument _doc;
    readonly SimIoLayout _layout;
    readonly ISimTable? _table;
    readonly Func<string, (string?, string?)> _docOf;
    readonly IEnumerable<string> _documented;
    readonly SimBehavior? _editing;
    readonly string _id;
    bool _suppress;

    readonly ComboBox _input = new() { Name = "bh-input", Width = 520 };
    readonly TextBox _inputFilter = new() { Name = "bh-input-filter", Width = 200, Watermark = "type to filter, for example 1762 or PAD" };
    readonly TextBox _label = new() { Name = "bh-label", Width = 520, Watermark = "optional name, for example PART CYL EXT" };
    readonly StackPanel _kindPanel = new() { Spacing = 4 };
    readonly Dictionary<string, RadioButton> _kinds = new();
    readonly ComboBox _source = new() { Name = "bh-source", Width = 520 };
    readonly TextBox _sourceFilter = new() { Name = "bh-source-filter", Width = 200, Watermark = "type to filter" };
    readonly CheckBox _invert = new() { Name = "bh-invert" };
    readonly TextBox _delayOn = new() { Name = "bh-delay-on", Width = 90, Text = "0" };
    readonly TextBox _delayOff = new() { Name = "bh-delay-off", Width = 90, Text = "0" };
    readonly TextBox _onMs = new() { Name = "bh-on-ms", Width = 90, Text = "500" };
    readonly TextBox _offMs = new() { Name = "bh-off-ms", Width = 90, Text = "500" };
    readonly TextBox _pulseMs = new() { Name = "bh-pulse-ms", Width = 90, Text = "500" };
    readonly CheckBox _momentary = new() { Name = "bh-momentary", Content = "A pushbutton: on only while I hold it" };
    readonly CheckBox _onStation = new() { Name = "bh-on-station", Content = "Also show it on the Operator Station" };
    readonly ComboBox _stepWord = new() { Name = "bh-step-word", Width = 300 };
    readonly TextBox _stepValue = new() { Name = "bh-step-value", Width = 90, Text = "1" };
    readonly TextBlock _sentence = new() { Name = "bh-sentence", TextWrapping = TextWrapping.Wrap, FontStyle = FontStyle.Italic, Foreground = StudioUi.InfoBrush };
    readonly TextBlock _problems = new() { Name = "bh-problems", TextWrapping = TextWrapping.Wrap, Foreground = StudioUi.DangerBrush };
    readonly TextBlock _warnings = new() { Name = "bh-warnings", TextWrapping = TextWrapping.Wrap, Foreground = StudioUi.AmberTextBrush };
    readonly Button _ok = new() { Name = "bh-ok", Padding = new Thickness(18, 6) };
    readonly Dictionary<string, Control> _rows = new();
    List<SimPickOption> _inputOptions = new(), _sourceOptions = new(), _stepOptions = new();

    /// <summary>True when the behavior was added or changed in the document.</summary>
    public bool Applied { get; private set; }
    /// <summary>The behavior id that was added or changed.</summary>
    public string? AppliedId { get; private set; }

    public InputBehaviorWindow(SimDocument doc, SimIoLayout layout, ISimTable? table, Func<string, (string?, string?)> docOf, IEnumerable<string> documentedTable, SimBehavior? edit = null, string? preInput = null)
    {
        _doc = doc; _layout = layout; _table = table; _docOf = docOf; _documented = documentedTable.ToList(); _editing = edit;
        _id = edit?.Id ?? SimBehaviors.NewId(doc);
        Title = edit is null ? "Studio 500 Machine Sim - Add input behavior" : "Studio 500 Machine Sim - Change input behavior " + edit.Id;
        Width = 780; Height = 900; MinWidth = 640; MinHeight = 520;
        Background = StudioUi.RegionBrush; Foreground = StudioUi.TextBrush; FontFamily = StudioUi.Sans;

        var p = new StackPanel { Margin = new Thickness(16, 12), Spacing = 8 };
        p.Children.Add(new TextBlock { Text = edit is null ? "Add input behavior" : "Change input behavior", FontSize = 18, FontWeight = FontWeight.Bold });
        p.Children.Add(new TextBlock
        {
            TextWrapping = TextWrapping.Wrap, Foreground = StudioUi.MutedBrush,
            Text = "Three steps: pick the input, say what drives it, set the times. The sentence at the bottom says what the sim will do. Nothing is written until you press the button.",
        });

        p.Children.Add(Step("1. Which input?"));
        _inputOptions = SimPicker.Options(_layout, SimPickKind.InputBit, SimPickList.Inputs, new SimPickContext(null, false), _doc, _table, a => _docOf(a));
        FillCombo(_input, _inputOptions, _inputFilter.Text, owners: true);
        _input.SelectionChanged += (_, _) => Changed();
        _inputFilter.TextChanged += (_, _) => { if (!_suppress) { var keep = Sel(_input); FillCombo(_input, _inputOptions, _inputFilter.Text, owners: true, keep); } };
        ToolTip.SetTip(_input, "Every input of the program: the controller's own inputs and the inputs of each expansion module slot. An input that something else already drives is greyed with its owner.");
        p.Children.Add(Row("Input", _input));
        p.Children.Add(Row("Find", _inputFilter));
        p.Children.Add(Row("Name (optional)", _label));
        _label.TextChanged += (_, _) => Changed();

        p.Children.Add(Step("2. What drives it?"));
        foreach (var k in SimBehaviors.Kinds)
        {
            var rb = new RadioButton { Name = "bh-kind-" + k.Key, GroupName = "bhkind", Content = k.Title, IsChecked = k.Key == "manual" };
            ToolTip.SetTip(rb, k.Help);
            rb.IsCheckedChanged += (_, _) => { if (rb.IsChecked == true) ShowKind(k.Key); };
            _kinds[k.Key] = rb;
            var sp = new StackPanel { Spacing = 0 };
            sp.Children.Add(rb);
            sp.Children.Add(new TextBlock { Text = k.Help, TextWrapping = TextWrapping.Wrap, FontSize = 12, Foreground = StudioUi.MutedBrush, Margin = new Thickness(26, 0, 0, 4) });
            _kindPanel.Children.Add(sp);
        }
        p.Children.Add(_kindPanel);

        p.Children.Add(Step("3. Details and times"));
        _sourceOptions = SimPicker.Options(_layout, SimPickKind.ConditionBit, SimPickList.Outputs, new SimPickContext(null, false), _doc, _table, a => _docOf(a), _documented)
            .Concat(SimPicker.Options(_layout, SimPickKind.ConditionBit, SimPickList.Inputs, new SimPickContext(null, false), _doc, _table, a => _docOf(a), _documented))
            .Concat(SimPicker.Options(_layout, SimPickKind.ConditionBit, SimPickList.DataTable, new SimPickContext(null, false), _doc, _table, a => _docOf(a), _documented)).ToList();
        FillCombo(_source, _sourceOptions, "", owners: false);
        _source.SelectionChanged += (_, _) => Changed();
        _sourceFilter.TextChanged += (_, _) => { if (!_suppress) { var keep = Sel(_source); FillCombo(_source, _sourceOptions, _sourceFilter.Text, owners: false, keep); } };
        _stepOptions = SimPicker.Options(_layout, SimPickKind.ConditionWord, SimPickList.DataTable, new SimPickContext(null, false), _doc, _table, a => _docOf(a), _documented).ToList();
        FillCombo(_stepWord, _stepOptions, "", owners: false);
        _stepWord.SelectionChanged += (_, _) => Changed();
        void Num(TextBox t) => t.TextChanged += (_, _) => Changed();
        foreach (var t in new[] { _delayOn, _delayOff, _onMs, _offMs, _pulseMs, _stepValue }) Num(t);
        foreach (var c in new[] { _invert, _momentary, _onStation }) c.IsCheckedChanged += (_, _) => { if (c == _momentary) ShowKind(Kind()); Changed(); };

        var srcRow = Row("PLC bit", _source); _rows["source"] = srcRow; p.Children.Add(srcRow);
        var srcFind = Row("Find", _sourceFilter); _rows["sourcefind"] = srcFind; p.Children.Add(srcFind);
        var inv = Row("", _invert); _rows["invert"] = inv; p.Children.Add(inv);
        var stepRow = Row("PLC step word", _stepWord); _rows["stepword"] = stepRow; p.Children.Add(stepRow);
        var stepVal = Row("Step number", _stepValue, "the input is on while the step word equals this number"); _rows["stepvalue"] = stepVal; p.Children.Add(stepVal);
        var don = Row("", _delayOn, "ms before turning on (0 = at once)"); _rows["delayon"] = don; p.Children.Add(don);
        var dof = Row("", _delayOff, "ms before turning off (0 = at once)"); _rows["delayoff"] = dof; p.Children.Add(dof);
        var on = Row("On for", _onMs, "ms in each cycle"); _rows["onms"] = on; p.Children.Add(on);
        var off = Row("Off for", _offMs, "ms in each cycle"); _rows["offms"] = off; p.Children.Add(off);
        var pul = Row("", _pulseMs, "ms"); _rows["pulsems"] = pul; p.Children.Add(pul);
        var mom = Row("", _momentary); _rows["momentary"] = mom; p.Children.Add(mom);
        var ons = Row("", _onStation); _rows["onstation"] = ons; p.Children.Add(ons);

        var bottom = new StackPanel { Margin = new Thickness(16, 6), Spacing = 6 };
        bottom.Children.Add(new Border { Background = StudioUi.InfoBgBrush, CornerRadius = new CornerRadius(4), Padding = new Thickness(10, 8), Child = _sentence });
        bottom.Children.Add(_problems); bottom.Children.Add(_warnings);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, HorizontalAlignment = HorizontalAlignment.Right };
        _ok.Content = edit is null ? "Add to sim" : "Save changes";
        _ok.Click += (_, _) => Commit();
        var cancel = new Button { Name = "bh-cancel", Content = "Cancel", Padding = new Thickness(18, 6) };
        cancel.Click += (_, _) => Close();
        buttons.Children.Add(cancel); buttons.Children.Add(_ok);
        bottom.Children.Add(buttons);
        var root = new DockPanel();
        DockPanel.SetDock(bottom, Dock.Bottom);
        root.Children.Add(bottom);
        root.Children.Add(new ScrollViewer { Content = p, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled });
        Content = root;

        _suppress = true;
        if (edit is not null) Load(edit);
        else if (preInput is not null) SelectAddr(_input, preInput);
        _suppress = false;
        ShowKind(Kind());
        Changed();
    }

    // ---------------------------------------------------------------- layout helpers

    static TextBlock Step(string t) => new() { Text = t, FontWeight = FontWeight.Bold, FontSize = 15, Margin = new Thickness(0, 10, 0, 0) };

    static Control Row(string label, Control c, string? hint = null)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        row.Children.Add(new TextBlock { Text = label, Width = 130, VerticalAlignment = VerticalAlignment.Center });
        row.Children.Add(c);
        if (hint is not null) row.Children.Add(new TextBlock { Text = hint, Foreground = StudioUi.MutedBrush, VerticalAlignment = VerticalAlignment.Center });
        return row;
    }

    static string? Sel(ComboBox c) => (c.SelectedItem as ComboBoxItem)?.Tag as string;

    void FillCombo(ComboBox c, List<SimPickOption> options, string? filter, bool owners, string? keep = null)
    {
        _suppress = true;
        var items = new List<ComboBoxItem>();
        string? lastGroup = null;
        foreach (var o in SimPicker.Filter(options, filter))
        {
            string text = $"{o.Address}   {o.Group}" + (string.IsNullOrWhiteSpace(o.Symbol) ? "" : "   " + o.Symbol) + (string.IsNullOrWhiteSpace(o.Description) ? "" : "   " + o.Description)
                + (o.Owner is not null && owners ? $"   (already driven by {Short(o.Owner)})" : "");
            bool pick = o.Selectable || !owners;
            items.Add(new ComboBoxItem { Content = text, Tag = o.Address, IsEnabled = pick, Opacity = pick ? 1 : 0.5 });
            lastGroup = o.Group;
        }
        c.ItemsSource = items;
        if (keep is not null) c.SelectedItem = items.FirstOrDefault(i => (string?)i.Tag == keep);
        _suppress = false;
    }

    static string Short(string s) => s.Length > 50 ? s[..47] + "..." : s;

    void SelectAddr(ComboBox c, string addr)
    {
        if (!SimAddress.TryResolve(addr, _layout, _table, out var r, out _)) return;
        if (c.ItemsSource is IEnumerable<ComboBoxItem> its) c.SelectedItem = its.FirstOrDefault(i => string.Equals((string?)i.Tag, r.Text, StringComparison.OrdinalIgnoreCase));
    }

    string Kind() => _kinds.FirstOrDefault(k => k.Value.IsChecked == true).Key ?? "manual";

    void ShowKind(string k)
    {
        void Vis(string row, bool v) { if (_rows.TryGetValue(row, out var c)) c.IsVisible = v; }
        bool src = k is "follow" or "pulse" || k == "blink";
        Vis("source", src); Vis("sourcefind", src);
        Vis("invert", k is "follow" or "blink" or "pulse" || k == "manual");
        Vis("stepword", k == "step"); Vis("stepvalue", k == "step");
        Vis("delayon", k is "follow" or "pulse" or "step"); Vis("delayoff", k == "follow");
        Vis("onms", k == "blink"); Vis("offms", k == "blink");
        Vis("pulsems", k == "pulse" || (k == "manual" && _momentary.IsChecked == true));
        Vis("momentary", k == "manual"); Vis("onstation", k == "manual");
        // labels that depend on the kind
        SetLabel("source", k == "blink" ? "Only while this bit" : k == "pulse" ? "Trigger bit" : "PLC output or bit");
        SetLabel("invert", "");
        _invert.Content = k switch
        {
            "manual" => "Normally closed contact (reads 1 until I open it)",
            "blink" => "Blink while that bit is OFF (instead of ON); leave empty for always",
            _ => "Act when that bit is OFF (instead of ON)",
        };
        SetLabel("delayon", k == "step" ? "Delay" : "Delay on");
        SetLabel("pulsems", k == "manual" ? "Hold time" : "Pulse length");
        Changed();
    }

    void SetLabel(string row, string text)
    {
        if (_rows.TryGetValue(row, out var c) && c is StackPanel sp && sp.Children.Count > 0 && sp.Children[0] is TextBlock tb) tb.Text = text;
    }

    void Load(SimBehavior b)
    {
        _kinds[b.Kind].IsChecked = true;
        SelectAddr(_input, b.Input);
        if (b.Source is not null) SelectAddr(_source, b.Source);
        if (b.StepWord is not null) SelectAddr(_stepWord, b.StepWord);
        _label.Text = b.Label ?? "";
        _invert.IsChecked = b.Invert; _momentary.IsChecked = b.Momentary; _onStation.IsChecked = b.OnStation;
        _delayOn.Text = b.DelayOnMs.ToString(); _delayOff.Text = b.DelayOffMs.ToString(); _onMs.Text = b.OnMs.ToString(); _offMs.Text = b.OffMs.ToString(); _pulseMs.Text = b.PulseMs.ToString();
        _stepValue.Text = b.StepValue.ToString();
    }

    // ---------------------------------------------------------------- spec <-> form

    int Num(TextBox t, out bool ok)
    {
        ok = int.TryParse((t.Text ?? "").Trim(), out int v);
        return v;
    }
    readonly List<string> _typing = new();

    SimBehavior Spec()
    {
        _typing.Clear();
        int N(TextBox t, string what, int dflt)
        {
            if (string.IsNullOrWhiteSpace(t.Text)) return dflt;
            if (int.TryParse(t.Text.Trim(), out int v)) return v;
            _typing.Add($"{what} must be a whole number of milliseconds, for example 500. You typed \"{t.Text.Trim()}\".");
            return dflt;
        }
        string k = Kind();
        return new SimBehavior
        {
            Id = _id, Kind = k, Input = Sel(_input) ?? "", Label = string.IsNullOrWhiteSpace(_label.Text) ? null : _label.Text.Trim(),
            Source = k is "follow" or "pulse" or "blink" ? Sel(_source) : null,
            Invert = _invert.IsChecked == true && (k != "step"),
            DelayOnMs = k is "follow" or "pulse" or "step" ? N(_delayOn, "The delay before turning on", 0) : 0,
            DelayOffMs = k == "follow" ? N(_delayOff, "The delay before turning off", 0) : 0,
            OnMs = k == "blink" ? N(_onMs, "The on time", 500) : 500,
            OffMs = k == "blink" ? N(_offMs, "The off time", 500) : 500,
            PulseMs = k == "pulse" || (k == "manual" && _momentary.IsChecked == true) ? N(_pulseMs, "The pulse or hold time", 500) : 500,
            Momentary = k == "manual" && _momentary.IsChecked == true,
            OnStation = k == "manual" && _onStation.IsChecked == true,
            StepWord = k == "step" ? Sel(_stepWord) : null,
            StepValue = k == "step" ? N(_stepValue, "The step number", 1) : 0,
        };
    }

    void Changed()
    {
        if (_suppress) return;
        var spec = Spec();
        var probs = new List<string>(_typing);
        probs.AddRange(SimBehaviors.Check(spec, _doc, _layout, _table));
        _sentence.Text = SimBehaviors.Describe(spec, _layout, a => _docOf(a).Item1);
        _problems.Text = probs.Count == 0 ? "" : "To fix before you can add it:\n" + string.Join("\n", probs.Select(x => "- " + x));
        _warnings.Text = "";
        _ok.IsEnabled = probs.Count == 0;
    }

    void Commit()
    {
        var spec = Spec();
        if (_typing.Count > 0) { Changed(); return; }
        var r = SimBehaviors.Apply(_doc, spec, _layout, _table);
        if (!r.Ok) { _problems.Text = "To fix before you can add it:\n" + string.Join("\n", r.Errors.Select(x => "- " + x)); return; }
        Applied = true; AppliedId = r.Behavior!.Id;
        if (r.Warnings.Count > 0) _warnings.Text = "Note: " + string.Join(" ", r.Warnings);
        Close();
    }
}
