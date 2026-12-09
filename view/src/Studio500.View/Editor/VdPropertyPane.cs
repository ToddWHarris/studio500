using System.Globalization;
using System.Text.Json.Nodes;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Studio500.View.Comms;

namespace Studio500.View.Editor;

/// <summary>
/// 0.4.6 the Properties pane for View Designer style objects. Same layout as Studio 5000 View Designer in
/// the owner's screenshots: name and type at the top, tabs Properties | Animations | Events (Events only on Button, Numeric
/// Display and Text Display), groups in View Designer's order with View Designer's property names, Border as a sub group,
/// "Enter binding" boxes with "..." for Value and Text. Every edit is one Undo step.
/// </summary>
sealed partial class PropertyPane
{
    /// <summary>The open tab (kept while you click between objects, like View Designer).</summary>
    string _vdTab = "Properties";
    /// <summary>0.4.13: an Animations Preview pick changed (redraw the canvas only: not an edit, not saved).</summary>
    public event Action? PreviewChanged;
    internal string VdTab => _vdTab;
    internal void SelectVdTab(string tab) { _vdTab = tab; if (_obj is not null) Show(_obj); }

    static readonly IBrush TabOff = Brushes.Transparent, TabLine = new SolidColorBrush(Color.Parse(Dc.TabAccentHex));

    void ShowVd(JsonObject obj, VdObjects.Def d)
    {
        var tabs = new List<string> { "Properties", "Animations" };
        if (d.HasEvents) tabs.Add("Events");
        if (!tabs.Contains(_vdTab)) _vdTab = "Properties";

        // Name and type, as the top of View Designer's pane.
        var name = new TextBox { Text = (string?)obj["id"] ?? "", FontWeight = FontWeight.SemiBold };
        name.LostFocus += (_, _) =>
        {
            var t = (name.Text ?? "").Trim();
            if (t.Length == 0 || t == (string?)obj["id"]) { name.Text = (string?)obj["id"]; return; }
            if (_screen?.Objects.Any(o => !ReferenceEquals(o, obj) && string.Equals((string?)o["id"], t, StringComparison.OrdinalIgnoreCase)) == true)
            { name.Text = (string?)obj["id"]; return; }
            EditObj("Rename " + t, o => o["id"] = t);
        };
        ToolTip.SetTip(name, "Name");
        var ng = new Grid { ColumnDefinitions = new ColumnDefinitions("50,*") };
        ng.Children.Add(new TextBlock { Text = "Name:", VerticalAlignment = VerticalAlignment.Center, Foreground = DesignerUi.Text });
        Grid.SetColumn(name, 1); ng.Children.Add(name);
        _body.Children.Add(ng);
        var tg = new Grid { ColumnDefinitions = new ColumnDefinitions("50,*"), Margin = new Thickness(0, 2, 0, 4) };
        tg.Children.Add(new TextBlock { Text = "Type:", Foreground = DesignerUi.Text });
        var tv = new TextBlock { Text = d.VdType, Foreground = DesignerUi.Text, Tag = "vdType" };
        Grid.SetColumn(tv, 1); tg.Children.Add(tv);
        _body.Children.Add(tg);

        var strip = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 0, Margin = new Thickness(0, 0, 0, 4) };
        foreach (var t in tabs)
        {
            var tab = t;
            bool on = t == _vdTab;
            var b = new Button { Content = t, Padding = new Thickness(10, 4), Background = on ? DesignerUi.Card : TabOff, FontWeight = on ? FontWeight.SemiBold : FontWeight.Normal,
                Foreground = DesignerUi.Text, BorderBrush = on ? TabLine : DesignerUi.Outline, BorderThickness = on ? new Thickness(1, 1, 1, 3) : new Thickness(1), Tag = "vdTab:" + t };
            b.Click += (_, _) => SelectVdTab(tab);
            strip.Children.Add(b);
        }
        _body.Children.Add(strip);

        switch (_vdTab)
        {
            case "Animations": VdAnimationsTab(obj, d); break;
            case "Events": VdEventsTab(obj, d); break;
            default: VdPropertiesTab(obj, d); break;
        }
    }

    // ---------------------------------------------------------------- Properties tab

    void VdPropertiesTab(JsonObject obj, VdObjects.Def d)
    {
        foreach (var g in d.Groups)
        {
            var panel = BeginGroup();
            Expander? sub = null; StackPanel? subPanel = null;
            foreach (var p in g.Props)
            {
                Panel into = panel;
                if (p.SubGroup is not null)
                {
                    if (sub is null || (string?)sub.Header != p.SubGroup)
                    {
                        subPanel = new StackPanel { Spacing = 2 };
                        sub = new Expander { Header = p.SubGroup, IsExpanded = false, Content = subPanel, HorizontalAlignment = HorizontalAlignment.Stretch };
                        panel.Children.Add(sub);
                    }
                    into = subPanel!;
                }
                into.Children.Add(VdRow(obj, d, p));
            }
            if (g.Name == "Security")
            {
                panel.Children.Add(DesignerUi.Hint("Studio 500 also keeps a Min role on the object: a touch below it opens LOG ON."));
                RoleField();
            }
            if (g.Name == "General" && d.Note is { } note) panel.Children.Add(DesignerUi.Hint(note));
            _body.Children.Add(Group(g.Name, g.Name == "General", panel));
        }
    }

    Control VdRow(JsonObject obj, VdObjects.Def d, VdObjects.Prop p)
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("118,*"), Margin = new Thickness(0, 1), Tag = "vdProp:" + p.Name };
        var lab = new TextBlock { Text = p.Name, VerticalAlignment = VerticalAlignment.Center, Foreground = DesignerUi.Text, TextTrimming = TextTrimming.CharacterEllipsis };
        ToolTip.SetTip(lab, HelpProperties.Tip(d, p));   // 0.4.16 every property explains itself (the text of the Help topic)
        grid.Children.Add(lab);
        var ed = VdEditor(obj, d, p);
        Grid.SetColumn(ed, 1);
        grid.Children.Add(ed);
        return grid;
    }

    void VdSet(string key, JsonNode? v, string label) => EditObj("Set " + label, o => { if (v is null) o[key] = ""; else o[key] = v.DeepClone(); });
    void Later(Action a) => Dispatcher.UIThread.Post(a, DispatcherPriority.Background);

    Control VdEditor(JsonObject obj, VdObjects.Def d, VdObjects.Prop p)
    {
        switch (p.Kind)
        {
            case VdObjects.Kind.Binding:
                return VdBindingBox(obj, (string?)obj["type"], p.Name, p.Help);
            case VdObjects.Kind.Bool:
            {
                var cb = new CheckBox { IsChecked = VdObjects.Bool(obj, d, p.Key, p.Default is JsonValue jb && jb.TryGetValue<bool>(out var bb) && bb) };
                cb.IsCheckedChanged += (_, _) => { if (!_suppress) VdSet(p.Key, JsonValue.Create(cb.IsChecked == true), p.Name); };
                return cb;
            }
            case VdObjects.Kind.Int:
            {
                var tb = new TextBox { Text = VdObjects.Num(obj, d, p.Key).ToString(CultureInfo.InvariantCulture) };
                void Commit()
                {
                    if (double.TryParse((tb.Text ?? "").Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var n))
                    {
                        n = Math.Round(n);
                        if (VdObjects.Num(obj, d, p.Key) != n) VdSet(p.Key, JsonValue.Create((int)Math.Clamp(n, int.MinValue, int.MaxValue)), p.Name);
                    }
                    tb.Text = VdObjects.Num(obj, d, p.Key).ToString(CultureInfo.InvariantCulture);
                }
                tb.LostFocus += (_, _) => Commit();
                tb.KeyDown += (_, e) => { if (e.Key == Avalonia.Input.Key.Enter) Commit(); };
                return tb;
            }
            case VdObjects.Kind.Text:
            {
                var tb = new TextBox { Text = VdObjects.Str(obj, d, p.Key) };
                tb.LostFocus += (_, _) => { if ((tb.Text ?? "") != VdObjects.Str(obj, d, p.Key)) VdSet(p.Key, JsonValue.Create(tb.Text ?? ""), p.Name); };
                return tb;
            }
            case VdObjects.Kind.Color:
                return VdColorBox(obj, d, p);
            case VdObjects.Kind.Choice:
            case VdObjects.Kind.BorderStyle:
            {
                var cur = VdObjects.Str(obj, d, p.Key);
                var items = (p.Choices ?? []).ToList();
                if (!items.Contains(cur, StringComparer.OrdinalIgnoreCase) && cur.Length > 0) items.Add(cur);
                var box = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch, ItemsSource = items };
                box.SelectedIndex = items.FindIndex(x => x.Equals(cur, StringComparison.OrdinalIgnoreCase));
                box.SelectionChanged += (_, _) => { if (!_suppress && box.SelectedItem is string s && s != cur) VdSet(p.Key, JsonValue.Create(s), p.Name); };
                if (p.Help is not null) ToolTip.SetTip(box, p.Help);
                return box;
            }
            case VdObjects.Kind.Align:
            {
                var (h, v) = VdObjects.Align(VdObjects.Str(obj, d, p.Key));
                var row = new WrapPanel { Orientation = Orientation.Horizontal };
                void Add(string what, bool horizontal, string glyph)
                {
                    bool on = horizontal ? h == what : v == what;
                    var b = new ToggleButton { Content = glyph, IsChecked = on, MinWidth = 22, Padding = new Thickness(3, 1), Margin = new Thickness(0, 0, 2, 2), Tag = "align:" + what };
                    ToolTip.SetTip(b, (horizontal ? "Align " : "Align ") + what.ToLowerInvariant());
                    b.Click += (_, _) =>
                    {
                        var nh = horizontal ? what : h; var nv = horizontal ? v : what;
                        VdSet(p.Key, JsonValue.Create(nh + "," + nv), p.Name);
                        Later(() => Show(obj));
                    };
                    row.Children.Add(b);
                }
                Add("Left", true, "L"); Add("Center", true, "C"); Add("Right", true, "R");
                row.Children.Add(new Border { Width = 4 });
                Add("Top", false, "T"); Add("Middle", false, "M"); Add("Bottom", false, "B");
                return row;
            }
        }
        return new TextBlock { Text = "" };
    }

    Control VdColorBox(JsonObject obj, VdObjects.Def d, VdObjects.Prop p)
    {
        var cur = VdObjects.Str(obj, d, p.Key);
        var sw = new Border { Width = 22, Height = 18, BorderBrush = DesignerUi.Outline, BorderThickness = new Thickness(1), VerticalAlignment = VerticalAlignment.Center };
        void Paint(string s)
        {
            if (Color.TryParse(s, out var c)) { sw.Background = new SolidColorBrush(c); sw.Child = null; }
            else
            {
                // No fill: View Designer's swatch with a red slash.
                sw.Background = Brushes.Transparent;
                sw.Child = new Avalonia.Controls.Shapes.Line { StartPoint = new Point(0, 16), EndPoint = new Point(20, 0), Stroke = Brushes.Red, StrokeThickness = 1.5 };
            }
        }
        Paint(cur);
        var tb = new TextBox { Text = cur, PlaceholderText = "none", MinWidth = 80 };
        void Commit()
        {
            var t = (tb.Text ?? "").Trim().ToLowerInvariant();
            if (t.Length > 0 && !t.StartsWith('#')) t = "#" + t;
            if (t.Length > 0 && !Color.TryParse(t, out _)) { tb.Text = cur; return; }
            if (t != cur) { VdSet(p.Key, JsonValue.Create(t), p.Name); cur = t; }
            Paint(t);
        }
        tb.LostFocus += (_, _) => Commit();
        tb.KeyDown += (_, e) => { if (e.Key == Avalonia.Input.Key.Enter) Commit(); };
        ToolTip.SetTip(tb, "#rrggbb" + (p.Key == "fillColor" ? ". Empty = no fill." : ""));
        var row = new DockPanel();
        DockPanel.SetDock(sw, Dock.Left);
        sw.Margin = new Thickness(0, 0, 4, 0);
        row.Children.Add(sw); row.Children.Add(tb);
        return row;
    }

    /// <summary>"Enter binding" box with "..." (the Binding dialog), stored like every other binding (bare address kept bare).</summary>
    Control VdBindingBox(JsonObject obj, string? type, string propName, string? help)
    {
        var bp = BindableProperties.Find(type, propName);
        if (bp is null) return new TextBlock { Text = "(not bindable)" };
        var stored = ObjectBindings.Get(obj, bp) ?? "";
        var box = new TextBox { Text = Binding.Normalize(stored, PlcRef), PlaceholderText = "Enter binding" };
        if (help is not null) ToolTip.SetTip(box, help + " A bit, word or tag name, or an expression.");
        box.LostFocus += (_, _) =>
        {
            var t = (box.Text ?? "").Trim();
            SetBinding(obj, bp, t);
            box.Text = Binding.Normalize(ObjectBindings.Get(obj, bp) ?? "", PlcRef);
        };
        var dots = DesignerUi.Btn("...", async (_, _) =>
        {
            if (_owner is null || _project is null) return;
            var r = await BindingUi.Edit(_owner, _project, _screen, obj, bp.Name, bp.Type, ObjectBindings.Get(obj, bp) ?? "", write: VdObjects.WritesOwnTag(obj) || NumericInputs.Is(obj));
            if (r is null) return;
            SetBinding(obj, bp, r);
            Show(obj);
        }, 30);
        ToolTip.SetTip(dots, "Binding... (" + propName + ")");
        var row = new DockPanel();
        DockPanel.SetDock(dots, Dock.Right);
        row.Children.Add(dots); row.Children.Add(box);
        return row;
    }

    /// <summary>A binding text box for an animation Value or a command tag (not an object property).</summary>
    Control VdFreeBinding(JsonObject obj, string label, string current, PropType type, bool write, Action<string> set)
    {
        var box = new TextBox { Text = Binding.Normalize(current, PlcRef), PlaceholderText = "Enter binding" };
        box.LostFocus += (_, _) => { var t = (box.Text ?? "").Trim(); if (t != current) { current = t; set(t); } };
        var dots = DesignerUi.Btn("...", async (_, _) =>
        {
            if (_owner is null || _project is null) return;
            var r = await BindingUi.Edit(_owner, _project, _screen, obj, label, type, current, write);
            if (r is null) return;
            current = r; set(r);
            Show(obj);
        }, 30);
        ToolTip.SetTip(dots, "Binding... (" + label + ")");
        var row = new DockPanel();
        DockPanel.SetDock(dots, Dock.Right);
        row.Children.Add(dots); row.Children.Add(box);
        return row;
    }

    // ---------------------------------------------------------------- Animations tab

    void VdAnimationsTab(JsonObject obj, VdObjects.Def d, Panel? into = null)
    {
        into ??= _body;
        var add = new ComboBox { PlaceholderText = "Add Animation", ItemsSource = new[] { "Color Table", "State Table" }, HorizontalAlignment = HorizontalAlignment.Left, MinWidth = 160, Tag = "addAnimation" };
        add.SelectionChanged += async (_, _) =>
        {
            if (_suppress || add.SelectedItem is not string k) return;
            var kind = k == "Color Table" ? VdObjects.ColorTable : VdObjects.StateTable;
            Later(() => { _suppress = true; add.SelectedIndex = -1; _suppress = false; });
            var a = await VdAnimationDialog(obj, d, kind);
            if (a is null) return;
            var list = VdObjects.ReadAnimations(obj); list.Add(a);
            EditObj("Add " + a.Name, o => VdObjects.WriteAnimations(o, list));
            Show(obj);
        };
        into.Children.Add(add);
        var anims = VdObjects.ReadAnimations(obj);
        if (anims.Count == 0)
        {
            into.Children.Add(DesignerUi.Hint("No animations. A Color Table changes colors, a State Table changes other properties, by the value of a binding."));
            return;
        }
        for (int i = 0; i < anims.Count; i++) into.Children.Add(VdAnimationCard(obj, d, anims, i));
        into.Children.Add(DesignerUi.Hint("At run time the states are searched top to bottom and the first whose Value matches the binding applies (a whole number, a float to 5 significant digits, a range low..high, or a quoted \"string\"). No match, or no data: the object's own properties show (Default). Tables only read; they never write. Do not also bind a property a table drives. Preview picks the state the canvas shows (not saved)."));
    }

    Control VdAnimationCard(JsonObject obj, VdObjects.Def d, List<VdObjects.Animation> anims, int index)
    {
        var a = anims[index];
        void Save(string label) => EditObj(label, o => VdObjects.WriteAnimations(o, anims));
        var sp = new StackPanel { Spacing = 3 };
        var head = new DockPanel();
        var x = DesignerUi.Btn("X", (_, _) => { anims.RemoveAt(index); Save("Remove " + a.Name); Show(obj); }, 26);
        ToolTip.SetTip(x, "Remove " + a.Name);
        DockPanel.SetDock(x, Dock.Right);
        head.Children.Add(x);
        head.Children.Add(new TextBlock { Text = (a.Kind == VdObjects.ColorTable ? "Color Table: " : "State Table: ") + a.Name, FontWeight = FontWeight.SemiBold, Foreground = DesignerUi.Text, VerticalAlignment = VerticalAlignment.Center });
        sp.Children.Add(head);
        var vg = new Grid { ColumnDefinitions = new ColumnDefinitions("60,*") };
        vg.Children.Add(new TextBlock { Text = "Value", VerticalAlignment = VerticalAlignment.Center, Foreground = DesignerUi.Text });
        var vb = VdFreeBinding(obj, a.Name + " Value", a.Value, PropType.Number, false, t =>
        {
            anims[index] = anims[index] with { Value = ObjectBindings.StoredText(new BindableProp("Value", PropType.Number, null, null, ""), t, PlcRef) };
            Save(a.Name + " Value");
        });
        Grid.SetColumn(vb, 1); vg.Children.Add(vb);
        sp.Children.Add(vg);
        // 0.4.13: Designer preview of one state (not saved; Default = the Properties values, as View Designer's canvas).
        var pg = new Grid { ColumnDefinitions = new ColumnDefinitions("60,*") };
        pg.Children.Add(new TextBlock { Text = "Preview", VerticalAlignment = VerticalAlignment.Center, Foreground = DesignerUi.Text });
        var pv = new ComboBox { ItemsSource = new[] { "Default" }.Concat(a.States.Select(st0 => "State " + st0.Value)).ToList(), MinWidth = 120, Tag = "animPreview:" + a.Name };
        pv.SelectedIndex = Math.Clamp(VdObjects.PreviewIndex(obj, a.Name) + 1, 0, a.States.Count);
        pv.SelectionChanged += (_, _) => { if (_suppress) return; VdObjects.SetPreview(obj, a.Name, pv.SelectedIndex - 1); PreviewChanged?.Invoke(); };
        Grid.SetColumn(pv, 1); pg.Children.Add(pv);
        sp.Children.Add(pg);

        // State rows: Value then one column per property.
        var cols = "70" + string.Concat(a.Props.Select(_ => ",*")) + ",34";
        var hdr = new Grid { ColumnDefinitions = new ColumnDefinitions(cols) };
        hdr.Children.Add(new TextBlock { Text = "State value", FontSize = 11, Foreground = DesignerUi.Muted });
        for (int c = 0; c < a.Props.Count; c++)
        {
            var t = new TextBlock { Text = VdObjects.FindProp(d, a.Props[c])?.Name ?? a.Props[c], FontSize = 11, Foreground = DesignerUi.Muted, TextTrimming = TextTrimming.CharacterEllipsis };
            Grid.SetColumn(t, c + 1); hdr.Children.Add(t);
        }
        sp.Children.Add(hdr);
        for (int r = 0; r < a.States.Count; r++)
        {
            int ri = r;
            var st = a.States[r];
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions(cols), Tag = $"state:{a.Name}:{r}" };
            var val = new TextBox { Text = st.Value };
            val.LostFocus += (_, _) => { var t = (val.Text ?? "").Trim(); if (t != st.Value) { a.States[ri] = st = st with { Value = t }; Save(a.Name + " state value"); } };
            row.Children.Add(val);
            for (int c = 0; c < a.Props.Count; c++)
            {
                var key = a.Props[c];
                var prop = VdObjects.FindProp(d, key);
                Control ed;
                if (prop?.Kind == VdObjects.Kind.Bool)
                {
                    var cb = new CheckBox { IsChecked = st.Set.TryGetValue(key, out var bv) && (bv is "True" or "true" or "1") };
                    cb.IsCheckedChanged += (_, _) => { if (_suppress) return; st.Set[key] = cb.IsChecked == true ? "true" : "false"; Save(a.Name + " " + key); };
                    ed = cb;
                }
                else if (prop?.Kind == VdObjects.Kind.Image && _owner is not null && _project is not null)
                {
                    // 0.4.14 picture per state: Select Image (project Assets > Images), "x" back to Default (blank row).
                    var pg2 = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto,Auto"), Tag = $"statePic:{a.Name}:{r}" };
                    var cur = st.Set.GetValueOrDefault(key) ?? "";
                    Control thumb = new Border { Width = 24, Height = 24, Background = Dc.Card };
                    if (ImageLibrary.Resolve(_project.SourceFolder, cur) is string tp && File.Exists(tp))
                        try { thumb = Hc.Smooth(new Image { Source = new Avalonia.Media.Imaging.Bitmap(tp), Width = 24, Height = 24, Stretch = Stretch.Uniform }); } catch { }
                    pg2.Children.Add(thumb);
                    var nameTb = new TextBox { Text = cur.Length == 0 ? "" : System.IO.Path.GetFileName(cur), PlaceholderText = "(Default picture)", IsReadOnly = true, Margin = new Thickness(2, 0) };
                    ToolTip.SetTip(nameTb, cur.Length == 0 ? "Blank: this state keeps the Default picture (the ImageName on the Properties tab)." : cur);
                    Grid.SetColumn(nameTb, 1); pg2.Children.Add(nameTb);
                    var pick2 = DesignerUi.Btn("...", async (_, _) =>
                    {
                        var n = await SelectImageDialog.Pick(_owner!, _project!, string.IsNullOrEmpty(cur) ? (string?)obj["imageName"] : cur);
                        if (n is null) return;
                        st.Set[key] = n; Save(a.Name + " picture");
                        Show(obj);
                    }, 26);
                    ToolTip.SetTip(pick2, "Select Image for this state");
                    Grid.SetColumn(pick2, 2); pg2.Children.Add(pick2);
                    var clr = DesignerUi.Btn("x", (_, _) => { st.Set[key] = ""; Save(a.Name + " picture default"); Show(obj); }, 22);
                    ToolTip.SetTip(clr, "Use the Default picture in this state");
                    Grid.SetColumn(clr, 3); pg2.Children.Add(clr);
                    ed = pg2;
                }
                else
                {
                    var tb = new TextBox { Text = st.Set.GetValueOrDefault(key) ?? "" };
                    if (prop?.Kind == VdObjects.Kind.Color && Color.TryParse(tb.Text, out var cc)) tb.BorderBrush = new SolidColorBrush(cc);
                    tb.LostFocus += (_, _) =>
                    {
                        var t = (tb.Text ?? "").Trim();
                        if (prop?.Kind == VdObjects.Kind.Color && t.Length > 0) { if (!t.StartsWith('#')) t = "#" + t; if (!Color.TryParse(t, out _)) { tb.Text = st.Set.GetValueOrDefault(key); return; } tb.BorderBrush = new SolidColorBrush(Color.Parse(t)); }
                        if (t != st.Set.GetValueOrDefault(key)) { st.Set[key] = t; Save(a.Name + " " + key); }
                        tb.Text = t;
                    };
                    ed = tb;
                }
                Grid.SetColumn(ed, c + 1); row.Children.Add(ed);
            }
            var del = DesignerUi.Btn("X", (_, _) => { if (a.States.Count <= 1) return; a.States.RemoveAt(ri); Save("Remove state"); Show(obj); }, 22);
            ToolTip.SetTip(del, "Remove this state");
            Grid.SetColumn(del, a.Props.Count + 1); row.Children.Add(del);
            sp.Children.Add(row);
        }
        var addState = DesignerUi.Btn("Add state", (_, _) =>
        {
            var set = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var k in a.Props) set[k] = VdObjects.Str(obj, d, k);
            int next = a.States.Select(s => int.TryParse(s.Value, out var n) ? n : -1).DefaultIfEmpty(-1).Max() + 1;
            a.States.Add(new VdObjects.AnimState(next.ToString(CultureInfo.InvariantCulture), set));
            Save("Add state"); Show(obj);
        }, 90);
        addState.HorizontalAlignment = HorizontalAlignment.Left;
        sp.Children.Add(addState);
        return new Border { Background = Dc.Card, Padding = new Thickness(6), Margin = new Thickness(0, 4), Child = sp, Tag = "animation:" + a.Name };
    }

    /// <summary>Color Table Definition / State Table Definition: Table name, Number of states, the properties to drive
    /// (a tree with check boxes, grouped like the Properties tab). OK stays off until a property is checked.</summary>
    async Task<VdObjects.Animation?> VdAnimationDialog(JsonObject obj, VdObjects.Def d, string kind)
    {
        if (_owner is null) return null;
        var id = (string?)obj["id"] ?? "";
        var title = (kind == VdObjects.ColorTable ? "Color Table Definition - " : "State Table Definition - ") + id;
        var w = new Window { Title = title, Width = 440, Height = 520, CanResize = false, WindowStartupLocation = WindowStartupLocation.CenterOwner, Background = DesignerUi.Panel };
        DesignerUi.StyleWindow(w);
        var nameBox = new TextBox { Text = VdObjects.NextTableName(obj, kind) };
        var count = new NumericUpDown { Value = 1, Minimum = 1, Maximum = 2500, Increment = 1, FormatString = "0" };   // VD Help: max 2500 states per element
        var checks = new List<(CheckBox Box, string Key)>();
        var tree = new StackPanel { Spacing = 1 };
        tree.Children.Add(new TextBlock { Text = id, FontWeight = FontWeight.SemiBold, Foreground = DesignerUi.Text });
        Button ok = new() { Content = "OK", MinWidth = 80, IsEnabled = false, IsDefault = true };
        foreach (var grp in VdObjects.Animatable(d, kind).GroupBy(t => t.Group))
        {
            var items = new StackPanel { Margin = new Thickness(18, 0, 0, 0) };
            foreach (var (_, p) in grp)
            {
                var cb = new CheckBox { Content = p.SubGroup is null ? p.Name : p.SubGroup + " " + p.Name, Tag = p.Key };
                cb.IsCheckedChanged += (_, _) => ok.IsEnabled = checks.Any(c => c.Box.IsChecked == true);
                checks.Add((cb, p.Key));
                items.Children.Add(cb);
            }
            tree.Children.Add(new Expander { Header = grp.Key, IsExpanded = true, Content = items, Margin = new Thickness(10, 0, 0, 0), HorizontalAlignment = HorizontalAlignment.Stretch });
        }
        VdObjects.Animation? result = null;
        ok.Click += (_, _) =>
        {
            var name = (nameBox.Text ?? "").Trim();
            if (name.Length == 0) name = VdObjects.NextTableName(obj, kind);
            result = VdObjects.NewAnimation(obj, d, kind, name, (int)(count.Value ?? 1), checks.Where(c => c.Box.IsChecked == true).Select(c => c.Key));
            w.Close();
        };
        var cancel = new Button { Content = "Cancel", MinWidth = 80, IsCancel = true };
        cancel.Click += (_, _) => w.Close();
        var sp = new DockPanel { Margin = new Thickness(12) };
        var top = new StackPanel { Spacing = 4 };
        top.Children.Add(new TextBlock { Text = "Table name", Foreground = DesignerUi.Text }); top.Children.Add(nameBox);
        top.Children.Add(new TextBlock { Text = "Number of states", Foreground = DesignerUi.Text }); top.Children.Add(count);
        top.Children.Add(new TextBlock { Text = "Properties", Foreground = DesignerUi.Text, Margin = new Thickness(0, 6, 0, 0) });
        DockPanel.SetDock(top, Dock.Top);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 8, 0, 0) };
        buttons.Children.Add(ok); buttons.Children.Add(cancel);
        DockPanel.SetDock(buttons, Dock.Bottom);
        sp.Children.Add(top); sp.Children.Add(buttons);
        sp.Children.Add(new ScrollViewer { Content = tree, BorderBrush = DesignerUi.Outline });
        w.Content = sp;
        LastVdDialog = w;
        await w.ShowDialog(_owner);
        LastVdDialog = null;
        return result;
    }

    /// <summary>The open Color / State Table Definition dialog (self tests).</summary>
    internal static Window? LastVdDialog;

    // ---------------------------------------------------------------- Events tab

    void VdEventsTab(JsonObject obj, VdObjects.Def d)
    {
        var evs = VdObjects.ReadEvents(obj);
        var add = new ComboBox { PlaceholderText = "Add Event", ItemsSource = VdObjects.EventTypes, HorizontalAlignment = HorizontalAlignment.Left, MinWidth = 160, Tag = "addEvent" };
        add.SelectionChanged += (_, _) =>
        {
            if (_suppress || add.SelectedItem is not string t) return;
            evs.Add(new VdObjects.VdEvent(t, null, []));
            EditObj("Add " + t, o => VdObjects.WriteEvents(o, evs));
            Later(() => Show(obj));
        };
        _body.Children.Add(add);
        if (evs.Count == 0) { _body.Children.Add(DesignerUi.Hint("No events. Add an event, then add the commands it runs.")); return; }
        for (int i = 0; i < evs.Count; i++) _body.Children.Add(VdEventCard(obj, evs, i));
    }

    Control VdEventCard(JsonObject obj, List<VdObjects.VdEvent> evs, int index)
    {
        var e = evs[index];
        void Save(string label) => EditObj(label, o => VdObjects.WriteEvents(o, evs));
        var sp = new StackPanel { Spacing = 3 };
        var head = new DockPanel();
        var x = DesignerUi.Btn("X", (_, _) => { evs.RemoveAt(index); Save("Remove " + e.Type); Show(obj); }, 26);
        ToolTip.SetTip(x, "Remove this event");
        DockPanel.SetDock(x, Dock.Right);
        head.Children.Add(x);
        head.Children.Add(new TextBlock { Text = e.Type, FontWeight = FontWeight.SemiBold, Foreground = DesignerUi.Text, VerticalAlignment = VerticalAlignment.Center });
        sp.Children.Add(head);
        if (e.Type.StartsWith("Key", StringComparison.Ordinal))
        {
            var kg = new Grid { ColumnDefinitions = new ColumnDefinitions("40,*") };
            kg.Children.Add(new TextBlock { Text = "Key:", VerticalAlignment = VerticalAlignment.Center, Foreground = DesignerUi.Text });
            var keys = new ComboBox { PlaceholderText = "Select Key", ItemsSource = VdObjects.Keys, HorizontalAlignment = HorizontalAlignment.Stretch };
            if (e.Key is not null) keys.SelectedItem = VdObjects.Keys.FirstOrDefault(k => k.Equals(e.Key, StringComparison.OrdinalIgnoreCase));
            keys.SelectionChanged += (_, _) => { if (_suppress || keys.SelectedItem is not string k) return; evs[index] = e = e with { Key = k }; Save("Key " + k); };
            Grid.SetColumn(keys, 1); kg.Children.Add(keys);
            sp.Children.Add(kg);
        }
        for (int c = 0; c < e.Commands.Count; c++) sp.Children.Add(VdCommandRow(obj, e, c, () => Save(e.Type + " command"), () => Show(obj)));
        // Add Command: View Designer's command tree. Categories Studio 500 does not run are shown greyed.
        var menu = new MenuFlyout();
        foreach (var cat in VdObjects.Commands.GroupBy(c => c.Category))
        {
            var built = cat.Any(c => c.Built);
            var mi = new MenuItem { Header = built ? cat.Key : cat.Key + " (not built in Studio 500)", IsEnabled = built };
            foreach (var cmd in cat.Where(c => c.Name.Length > 0))
            {
                var cc = cmd;
                var item = new MenuItem { Header = cmd.Built ? cmd.Name : cmd.Name + " (not built)", IsEnabled = cmd.Built };
                item.Click += (_, _) =>
                {
                    var o = new JsonObject { ["action"] = cc.Action };
                    if (cc.Action == "increment") o["by"] = 1;
                    if (cc.Action == SecurityPopups.PinKeyAction) o["key"] = "1";
                    e.Commands.Add(o);
                    Save("Add " + cc.Name);
                    Later(() => Show(obj));
                };
                mi.Items.Add(item);
            }
            menu.Items.Add(mi);
        }
        var addCmd = new Button { Content = "Add Command", Flyout = menu, HorizontalAlignment = HorizontalAlignment.Left, Tag = "addCommand" };
        sp.Children.Add(addCmd);
        return new Border { Background = Dc.Card, Padding = new Thickness(6), Margin = new Thickness(0, 4), Child = sp, Tag = "event:" + e.Type };
    }

    Control VdCommandRow(JsonObject obj, VdObjects.VdEvent e, int ci, Action save, Action reshow)
    {
        var c = e.Commands[ci];
        var act = (string?)c["action"] ?? "";
        var def = VdObjects.CommandFor(act);
        var sp = new StackPanel { Spacing = 2, Margin = new Thickness(8, 2, 0, 2) };
        var head = new DockPanel();
        var x = DesignerUi.Btn("X", (_, _) => { e.Commands.RemoveAt(ci); save(); reshow(); }, 24);
        DockPanel.SetDock(x, Dock.Right);
        head.Children.Add(x);
        head.Children.Add(new TextBlock { Text = def is null ? act : def.Category + ": " + def.Name, Foreground = DesignerUi.Text, VerticalAlignment = VerticalAlignment.Center });
        sp.Children.Add(head);
        Grid Row(string label, Control ed)
        {
            var g = new Grid { ColumnDefinitions = new ColumnDefinitions("60,*") };
            g.Children.Add(new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center, Foreground = DesignerUi.Text });
            Grid.SetColumn(ed, 1); g.Children.Add(ed);
            return g;
        }
        string Str(string k) => (string?)c[k] ?? "";
        switch (act)
        {
            case "write":
            case "toggle":
            case "increment":
                sp.Children.Add(Row("Tag", VdFreeBinding(obj, (def?.Name ?? act) + " tag", Str("tag"), act == "toggle" ? PropType.Bool : PropType.Number, true, t =>
                {
                    c["tag"] = ObjectBindings.StoredText(new BindableProp("tag", PropType.Number, "tag", null, ""), t, PlcRef); save();
                })));
                if (act == "write")
                {
                    var v = new TextBox { Text = Str("value"), PlaceholderText = "value or expression" };
                    v.LostFocus += (_, _) => { if ((v.Text ?? "").Trim() != Str("value")) { c["value"] = (v.Text ?? "").Trim(); save(); } };
                    sp.Children.Add(Row("Value", v));
                }
                if (act == "increment")
                {
                    var v = new TextBox { Text = c["by"]?.ToJsonString() ?? "1" };
                    v.LostFocus += (_, _) => { if (double.TryParse(v.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out var n)) { c["by"] = n; save(); } else v.Text = c["by"]?.ToJsonString() ?? "1"; };
                    sp.Children.Add(Row("By", v));
                }
                break;
            case SecurityPopups.PinKeyAction:
            {
                // 0.4.15 the digit this ENTER PIN key adds (the PIN itself is never stored in the popup).
                var digits = Enumerable.Range(0, 10).Select(i => i.ToString(CultureInfo.InvariantCulture)).ToList();
                var cb = new ComboBox { ItemsSource = digits, SelectedItem = digits.FirstOrDefault(x => x == Str("key")), PlaceholderText = "Digit", HorizontalAlignment = HorizontalAlignment.Stretch };
                cb.SelectionChanged += (_, _) => { if (!_suppress && cb.SelectedItem is string k) { c["key"] = k; save(); } };
                sp.Children.Add(Row("Digit", cb));
                break;
            }
            case "navigate":
            case "openPopup":
            {
                bool pop = act == "openPopup";
                var ids = _project?.Screens.Where(s => s.IsPopup == pop).Select(s => s.Def.Id).ToList() ?? [];
                var key = pop ? "popup" : "screen";
                var cb = new ComboBox { ItemsSource = ids, SelectedItem = ids.FirstOrDefault(i => i == Str(key)), PlaceholderText = pop ? "Select popup" : "Select screen", HorizontalAlignment = HorizontalAlignment.Stretch };
                cb.SelectionChanged += (_, _) => { if (!_suppress && cb.SelectedItem is string s) { c[key] = s; save(); } };
                sp.Children.Add(Row(pop ? "Popup" : "Screen", cb));
                break;
            }
        }
        return sp;
    }
}
