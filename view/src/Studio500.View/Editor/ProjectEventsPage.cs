using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using System.Globalization;
using Studio500.View.Comms;
using AvDock = Avalonia.Controls.Dock;

namespace Studio500.View.Editor;

/// <summary>Phase 3: Project Events (View Designer: Project Explorer > Project Events, New Project Event). When Execute when
/// goes from false to true and Enabled is true, the commands run on any screen. The form edits a copy; Apply stores it as
/// one Undo step. Every write command still ends in the write check at run time.</summary>
sealed class ProjectEventsPage : DockPanel
{
    readonly Window _owner;
    readonly EditableProject _p;
    readonly UndoStack _undo;
    readonly Action _dirty;
    readonly ListBox _list = new() { Width = 300 };
    readonly StackPanel _form = new() { Spacing = 2, Margin = new Thickness(8) };
    readonly TextBlock _status = new() { TextWrapping = TextWrapping.Wrap, Foreground = DesignerUi.Muted, FontSize = 12, Margin = new Thickness(0, 4) };
    string? _selName;
    public ProjectEventDef? Work { get; private set; }
    public string LastMessage => _status.Text ?? "";
    public int Count => _p.Events?.Events.Count ?? 0;

    public ProjectEventsPage(Window owner, EditableProject p, UndoStack undo, Action dirty)
    {
        _owner = owner; _p = p; _undo = undo; _dirty = dirty;
        Margin = new Thickness(8);
        var bar = new WrapPanel { Margin = new Thickness(0, 0, 0, 6) };
        void B(string t, Action a, string tip) { var b = DesignerUi.Btn(t, (_, _) => a(), 60); b.Margin = new Thickness(0, 0, 6, 4); ToolTip.SetTip(b, tip); bar.Children.Add(b); }
        B("New Project Event", () => NewEvent(), "An event that runs commands when its Execute when expression goes from false to true");
        B("Delete", () => DeleteSelected(), "Delete the selected project event");
        SetDock(bar, AvDock.Top); Children.Add(bar);
        var hint = DesignerUi.Hint("Project events run on every screen. Example: Execute when ::PLC.N7:10 == 16, command Screen Navigate to rr. Nothing runs at start-up: the first value read is the starting point. A comms drop keeps the last value. Write commands use the logged-on user's role and the write check (tags.json).");
        SetDock(hint, AvDock.Top); Children.Add(hint);
        SetDock(_status, AvDock.Bottom); Children.Add(_status);
        SetDock(_list, AvDock.Left); Children.Add(_list);
        Children.Add(new ScrollViewer { Content = _form, Background = DesignerUi.Panel, Margin = new Thickness(8, 0, 0, 0) });
        _list.SelectionChanged += (_, _) => { if ((_list.SelectedItem as ListBoxItem)?.Tag is ProjectEventDef e) Show(e); };
        Refresh();
    }

    public void Refresh()
    {
        _list.Items.Clear();
        foreach (var e in _p.Events?.Events ?? [])
            _list.Items.Add(new ListBoxItem { Tag = e, Content = new TextBlock { Text = e.Name + "\n  when " + e.ExecuteWhen, FontSize = 12, Foreground = DesignerUi.Text, TextTrimming = TextTrimming.CharacterEllipsis } });
        var sel = _list.Items.OfType<ListBoxItem>().FirstOrDefault(i => (i.Tag as ProjectEventDef)?.Name == _selName) ?? _list.Items.OfType<ListBoxItem>().FirstOrDefault();
        _list.SelectedItem = sel;
        if (sel is null) { Work = null; _form.Children.Clear(); _form.Children.Add(DesignerUi.Hint("No project events. New Project Event adds one.")); }
    }

    public void Select(string name) { _selName = name; Refresh(); }

    bool Step(string name, Func<string?> change)
    {
        var before = new ProjectSnapshot(_p);
        string? err;
        try { err = change(); } catch (Exception e) when (e is InvalidOperationException or FormatException or ArgumentException) { err = e.Message; }
        if (err is not null) { before.Restore(); Refresh(); _status.Text = err; _status.Foreground = DesignerUi.Danger; return false; }
        var after = new ProjectSnapshot(_p);
        _undo.RecordAlreadyApplied(name, after.Restore, before.Restore);
        _p.Dirty = true; _dirty();
        _status.Foreground = DesignerUi.Muted;
        return true;
    }

    public ProjectEventDef? NewEvent(string? name = null)
    {
        ProjectEventDef? ev = null;
        if (!Step("New project event", () =>
        {
            _p.Events ??= new ProjectEventFile();
            var n = name ?? "Event" + (_p.Events.Events.Count + 1);
            while (_p.Events.Events.Any(e => e.Name.Equals(n, StringComparison.OrdinalIgnoreCase))) n += "_1";
            var first = _p.Screens.FirstOrDefault(s => !s.IsPopup)?.Def.Id;
            ev = new ProjectEventDef { Name = n, ExecuteWhen = "", Commands = [new ProjectEventCommand { Type = "screenNavigate", Screen = first }] };
            _p.Events.Events.Add(ev);
            return null;
        })) return null;
        Select(ev!.Name);
        _status.Text = $"New project event {ev.Name}. Fill in Execute when, then Apply.";
        return ev;
    }

    public bool DeleteSelected()
    {
        if ((_list.SelectedItem as ListBoxItem)?.Tag is not ProjectEventDef e) return false;
        if (!Step("Delete project event " + e.Name, () => { _p.Events!.Events.Remove(e); if (_p.Events.Events.Count == 0) _p.Events = null; return null; })) return false;
        _selName = null; Refresh(); _status.Text = "Deleted " + e.Name + ".";
        return true;
    }

    /// <summary>Check the copy and store it. Syntax errors and unknown screens are refused here; Validate also checks writes.</summary>
    public string? ApplyNow()
    {
        if (Work is null || (_list.SelectedItem as ListBoxItem)?.Tag is not ProjectEventDef orig) return "nothing selected";
        var w = Work;
        var plcRef = BindingUi.PlcRef(_p);
        string? Check()
        {
            if (string.IsNullOrWhiteSpace(w.Name)) return "a project event needs a name";
            if (_p.Events!.Events.Any(e => e != orig && e.Name.Equals(w.Name.Trim(), StringComparison.OrdinalIgnoreCase))) return $"another project event is named {w.Name}";
            if (string.IsNullOrWhiteSpace(w.ExecuteWhen)) return "Execute when is empty";
            foreach (var (what, text) in new[] { ("Execute when", w.ExecuteWhen), ("Enabled", w.Enabled) })
                if (!string.IsNullOrWhiteSpace(text) && Binding.Analyze(text, plcRef) is { Kind: BindingKind.Invalid } b) return $"{what}: {b.Error}";
            for (int i = 0; i < w.Commands.Count; i++)
            {
                var c = w.Commands[i];
                var at = $"command {i + 1} ({ProjectEventCommand.Label(c.Type)})";
                if (c.Type == "screenNavigate" && !_p.Screens.Any(s => !s.IsPopup && s.Def.Id.Equals(c.Screen ?? "", StringComparison.OrdinalIgnoreCase))) return $"{at}: choose a screen";
                if (c.Type is "write" or "toggle" or "increment")
                {
                    if (string.IsNullOrWhiteSpace(c.Target)) return $"{at}: choose a target";
                    var bt = Binding.Analyze(c.Target, plcRef);
                    if (bt.Kind is not (BindingKind.Plc or BindingKind.Tag or BindingKind.Sys)) return $"{at}: the target must be one reference (::PLC.X, ::Tags.NAME or a writable system tag)";
                    if (c.Type == "write" && (string.IsNullOrWhiteSpace(c.Value) || Binding.Analyze(c.Value, plcRef).Kind == BindingKind.Invalid)) return $"{at}: the value is not a valid expression";
                }
            }
            return null;
        }
        var bad = Check();
        if (bad is not null) { _status.Text = bad; _status.Foreground = DesignerUi.Danger; return bad; }
        var name = w.Name.Trim();
        if (!Step("Edit project event " + name, () =>
        {
            orig.Name = name; orig.ExecuteWhen = Binding.Normalize(w.ExecuteWhen, plcRef);
            orig.Enabled = string.IsNullOrWhiteSpace(w.Enabled) ? null : Binding.Normalize(w.Enabled, plcRef);
            orig.Note = string.IsNullOrWhiteSpace(w.Note) ? null : w.Note.Trim();
            orig.Commands = w.Commands.Select(c => c.Clone()).ToList();
            foreach (var c in orig.Commands) if (!string.IsNullOrWhiteSpace(c.Target)) c.Target = Binding.Normalize(c.Target, plcRef);
            return null;
        })) return LastMessage;
        Select(name);
        var errs = new List<string>(); var warns = new List<string>();
        var sp = _p.ToStationProject();
        ProjectEvents.Validate(sp, sp.Events, new BindingContext(sp) { Sys = new CatalogSystemTags(sp.Station) }, new WritePolicy(sp), errs, warns);
        var mine = errs.Concat(warns).Where(x => x.StartsWith("project event " + name + " ", StringComparison.OrdinalIgnoreCase) || x.StartsWith("project event " + name + ":", StringComparison.OrdinalIgnoreCase)).ToList();
        _status.Text = "Saved " + name + "." + (mine.Count > 0 ? " Validate: " + string.Join("; ", mine) : "");
        _status.Foreground = errs.Any(mine.Contains) ? DesignerUi.Danger : DesignerUi.Muted;
        return null;
    }

    void Show(ProjectEventDef e)
    {
        _selName = e.Name;
        Work = e.Clone();
        BuildForm();
    }

    void BuildForm()
    {
        _form.Children.Clear();
        var w = Work!;
        TextBox Box(string? text, Action<string> set, string? ph = null) { var b = new TextBox { Text = text ?? "", PlaceholderText = ph }; b.TextChanged += (_, _) => set(b.Text ?? ""); return b; }
        DockPanel WithButton(Control fill, Button btn) { var d = new DockPanel(); SetDock(btn, AvDock.Right); d.Children.Add(btn); d.Children.Add(fill); return d; }
        _form.Children.Add(DesignerUi.Label("Name"));
        _form.Children.Add(Box(w.Name, v => w.Name = v));
        _form.Children.Add(DesignerUi.Label("Execute when (runs when this goes from false to true)"));
        var ex = Box(w.ExecuteWhen, v => w.ExecuteWhen = v, "::PLC.N7:10 == 16");
        _form.Children.Add(WithButton(ex, DesignerUi.Btn("...", async (_, _) => { var r = await BindingUi.Edit(_owner, _p, null, null, "ExecuteWhen", PropType.Bool, ex.Text ?? ""); if (r is not null) ex.Text = r; }, 36)));
        _form.Children.Add(DesignerUi.Label("Enabled (blank = always)"));
        var en = Box(w.Enabled, v => w.Enabled = v, "true");
        _form.Children.Add(WithButton(en, DesignerUi.Btn("...", async (_, _) => { var r = await BindingUi.Edit(_owner, _p, null, null, "Enabled", PropType.Bool, en.Text ?? ""); if (r is not null) en.Text = r; }, 36)));
        _form.Children.Add(DesignerUi.Label("Note"));
        _form.Children.Add(Box(w.Note, v => w.Note = v));
        _form.Children.Add(DesignerUi.Label("Commands (run top to bottom)"));
        for (int i = 0; i < w.Commands.Count; i++) _form.Children.Add(CommandRow(w, w.Commands[i], i));
        var add = DesignerUi.Btn("Add command", (_, _) => { w.Commands.Add(new ProjectEventCommand { Type = "screenNavigate", Screen = _p.Screens.FirstOrDefault(s => !s.IsPopup)?.Def.Id }); BuildForm(); }, 120);
        _form.Children.Add(add);
        _form.Children.Add(new Border { Height = 8 });
        _form.Children.Add(DesignerUi.Btn("Apply", (_, _) => ApplyNow(), 90));
    }

    Control CommandRow(ProjectEventDef w, ProjectEventCommand c, int i)
    {
        var box = new StackPanel { Spacing = 2 };
        var type = new ComboBox { ItemsSource = ProjectEventCommand.Types.Select(ProjectEventCommand.Label).ToList(), SelectedIndex = Math.Max(0, Array.IndexOf(ProjectEventCommand.Types, c.Type)), Width = 230 };
        type.SelectionChanged += (_, _) => { if (type.SelectedIndex >= 0 && ProjectEventCommand.Types[type.SelectedIndex] != c.Type) { c.Type = ProjectEventCommand.Types[type.SelectedIndex]; BuildForm(); } };
        var up = DesignerUi.Btn("Up", (_, _) => { if (i > 0) { (w.Commands[i - 1], w.Commands[i]) = (w.Commands[i], w.Commands[i - 1]); BuildForm(); } }, 44);
        var rm = DesignerUi.Btn("Remove", (_, _) => { w.Commands.RemoveAt(i); BuildForm(); }, 70);
        box.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = { new TextBlock { Text = $"{i + 1}.", VerticalAlignment = VerticalAlignment.Center, Foreground = DesignerUi.Text }, type, up, rm } });
        switch (c.Type)
        {
            case "screenNavigate":
                var sc = new ComboBox { ItemsSource = _p.Screens.Where(s => !s.IsPopup).Select(s => s.Def.Id).ToList(), SelectedItem = c.Screen, Width = 230 };
                sc.SelectionChanged += (_, _) => c.Screen = sc.SelectedItem as string;
                box.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = { new TextBlock { Text = "Screen", Width = 60, VerticalAlignment = VerticalAlignment.Center, Foreground = DesignerUi.Text }, sc } });
                break;
            case "write": case "toggle": case "increment":
                var tb = new TextBox { Text = c.Target ?? "", PlaceholderText = "::Tags.NAME or ::PLC.B3:70/0", Width = 300 };
                tb.TextChanged += (_, _) => c.Target = tb.Text;
                var pick = DesignerUi.Btn("Select...", async (_, _) => { var r = await BindingUi.SelectRef(_owner, _p, write: true); if (r is not null) tb.Text = r; }, 70);
                box.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = { new TextBlock { Text = "Target", Width = 60, VerticalAlignment = VerticalAlignment.Center, Foreground = DesignerUi.Text }, tb, pick } });
                if (c.Type == "write")
                {
                    var vb = new TextBox { Text = c.Value ?? "", PlaceholderText = "1, or an expression", Width = 300 };
                    vb.TextChanged += (_, _) => c.Value = vb.Text;
                    box.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = { new TextBlock { Text = "Value", Width = 60, VerticalAlignment = VerticalAlignment.Center, Foreground = DesignerUi.Text }, vb } });
                }
                if (c.Type == "increment")
                {
                    var by = new TextBox { Text = (c.By ?? 1).ToString(CultureInfo.InvariantCulture), Width = 80 };
                    by.TextChanged += (_, _) => c.By = double.TryParse(by.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : c.By;
                    box.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = { new TextBlock { Text = "By", Width = 60, VerticalAlignment = VerticalAlignment.Center, Foreground = DesignerUi.Text }, by } });
                }
                break;
        }
        return new Border { Child = box, BorderBrush = DesignerUi.Outline, BorderThickness = new Thickness(1), Padding = new Thickness(6), Margin = new Thickness(0, 2), Background = DesignerUi.Field };
    }
}
