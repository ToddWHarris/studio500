using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Layout;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Studio500.View.Comms;
using Avalonia.Platform.Storage;
using System.Text.Json.Nodes;

namespace Studio500.View.Editor;

sealed partial class PropertyPane : ScrollViewer
{
    // 0.3.8: without this a ScrollViewer subclass gets the plain ContentControl template and never scrolls
    // (everything below the window edge was out of reach).
    protected override Type StyleKeyOverride => typeof(ScrollViewer);

    readonly StackPanel _body = new() { Margin = new Thickness(8), Spacing = 2 };
    Window? _owner;
    EditableProject? _project;
    JsonObject? _obj;
    UndoStack? _undo;
    bool _suppress;

    public event Action? Edited;

    public PropertyPane()
    {
        Content = _body;
        Background = DesignerUi.Panel;
    }

    public void Attach(Window owner, EditableProject project, UndoStack undo)
    {
        _owner = owner; _project = project; _undo = undo;
    }

    Panel? _box;
    // 0.3.12.8: expander state is per object on the open screen; first visit opens General only.
    readonly Dictionary<string, Dictionary<string, bool>> _objectGroupOpen = new(StringComparer.Ordinal);
    string? _groupScope;

    public void ResetGroupMemory()
    {
        _objectGroupOpen.Clear();
        _groupScope = null;
    }

    public void SetScreenScope(string? screenId)
    {
        if (_groupScope == screenId) return;
        _objectGroupOpen.Clear();
        _groupScope = screenId;
    }

    void AddTo(Control c) => (_box ?? (Panel)_body).Children.Add(c);
    StackPanel BeginGroup()
    {
        var p = new StackPanel { Spacing = 2 };
        _box = p;
        return p;
    }
    Expander Group(string name, bool def, Control content)
    {
        var id = (string?)_obj?["id"];
        bool open;
        if (string.IsNullOrEmpty(id))
            open = def;
        else
        {
            if (!_objectGroupOpen.TryGetValue(id, out var map))
            {
                map = new Dictionary<string, bool>(StringComparer.Ordinal) { ["General"] = true };
                _objectGroupOpen[id] = map;
            }
            // First visit: only General is open, even if a caller passed a different default (0.3.12.7 States).
            open = map.TryGetValue(name, out var v) ? v : name == "General";
        }
        var ex = new Expander
        {
            Header = name,
            IsExpanded = open,
            Content = content,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Margin = new Thickness(0, 1, 0, 1)
        };
        ex.Expanded += (_, _) =>
        {
            if (!string.IsNullOrEmpty(id))
            {
                if (!_objectGroupOpen.TryGetValue(id, out var map))
                    _objectGroupOpen[id] = map = new Dictionary<string, bool>(StringComparer.Ordinal);
                map[name] = true;
            }
            // 0.3.12.6: after layout, scroll the header and fields into view (Position & Size at the bottom
            // was expanding into a stale ScrollViewer extent and looking empty).
            Dispatcher.UIThread.Post(() =>
            {
                InvalidateMeasure();
                InvalidateArrange();
                UpdateLayout();
                ex.BringIntoView();
                if (ex.Content is Control c) c.BringIntoView();
            }, DispatcherPriority.Background);
        };
        ex.Collapsed += (_, _) =>
        {
            if (!string.IsNullOrEmpty(id))
            {
                if (!_objectGroupOpen.TryGetValue(id, out var map))
                    _objectGroupOpen[id] = map = new Dictionary<string, bool>(StringComparer.Ordinal);
                map[name] = false;
            }
        };
        return ex;
    }

    /// <summary>Test hook: expanders on the pane body, in order.</summary>
    internal IEnumerable<Expander> Groups() => _body.Children.OfType<Expander>();
    internal Expander? FindGroup(string name) => Groups().FirstOrDefault(e => (e.Header as string) == name);
    internal IReadOnlyList<Control> BodyChildren => _body.Children;

    ScreenDef? _screen;
    BindingContext? _ctx;
    string PlcRef => _project is null ? Binding.DefaultPlcRef : BindingUi.PlcRef(_project);
    BindingContext Ctx => _ctx ??= NewCtx(_project!.ToStationProject());
    static BindingContext NewCtx(StationProject sp) => new(sp) { Sys = new CatalogSystemTags(sp.Station) };

    public void Show(JsonObject? obj, ScreenDef? screen = null)
    {
        _suppress = true;
        try
        {
        _obj = obj;
        _ctx = null;
        _box = null;
        if (screen is not null) _screen = screen;
        _body.Spacing = 1;
        _body.Margin = new Thickness(6, 4);
        _body.Children.Clear();
        if (obj is null)
        {
            if (_screen is not null) ShowScreenProps();
            else _body.Children.Add(DesignerUi.Hint("Select an object on the canvas, or place one from the Toolbox."));
            return;
        }
        _screen ??= _project?.Screens.Select(s => s.Def).FirstOrDefault(d => d.Objects.Any(o => ReferenceEquals(o, obj)));
        // 0.4.6 objects from the View Designer CommonControls get View Designer's pane (tabs, groups, order).
        if (VdObjects.Of(obj) is { } vdDef) { ShowVd(obj, vdDef); return; }
        var type = (string?)obj["type"];
        bool multi = (type == "button" && ButtonStates.Read(obj).Count > 1)
            || (type == "image" && StateTables.Read(obj) is { Rows.Count: > 0 });

        var general = BeginGroup();
        AddTo(DesignerUi.Label("Properties"));
        Field("id", "Id");
        AddTo(DesignerUi.Hint("Type: " + (type ?? "")));
        if (type == "image") ImageNameField();
        else if (type == NumericInputs.Type)
        {
            Field("label", "Label (static)");
            Field("units", "Units (shown after the value)");
        }
        else
        {
            Field("title", "Title");
            Field("text", "Text");
            Field("subText", "Sub text");
            if (type is "indicator" or "numeric" or "state") Field("label", "Label (static)");
        }
        _body.Children.Add(Group("General", true, general));

        var appear = BeginGroup();
        if (type is "panel" or "button" or "numeric" or NumericInputs.Type) ColorField("fillColor", "Fill color");
        if (type is "text" or "numeric" or "button" or NumericInputs.Type) ColorField("fontColor", "Font color");
        if (type is "button" or "numeric" or NumericInputs.Type) ButtonChromeFields();
        if (type == "image") { KeepAspectField(); SetOriginalSizeButton(); }
        if (type == "text") TextStyleField();
        _body.Children.Add(Group("Appearance", false, appear));

        var behav = BeginGroup();
        if (type is "numeric" or NumericInputs.Type)
        {
            IntRangeField("integerDigits", "Digits left of decimal", NumericFormat.DefaultIntegerDigits, NumericFormat.MinIntegerDigits, NumericFormat.MaxIntegerDigits);
            IntRangeField("decimalPlaces", "Digits right of decimal", NumericFormat.DefaultDecimalPlaces, NumericFormat.MinDecimalPlaces, NumericFormat.MaxDecimalPlaces);
            BoolField("leadingZeros", "Leading zeros (00012 instead of 12)", false);
            AddTo(DesignerUi.Hint("Digits left of decimal may be 0 when digits right of decimal is greater than 0 (for example .## or .25). If both are 0, the display uses 1 digit left of the decimal. Range: 16-bit INT: up to 5 digits; 32-bit Long/Float: up to 10. Existing objects with none of these keys keep the historical #### / 0.### look. Overflow of the left-digit width shows the placeholder mask."));
        }
        if (type == NumericInputs.Type)
        {
            RangeField("min", "Min (typed values below are refused; minValue is the same field)", NumericInputs.DefaultMin);
            RangeField("max", "Max (default 32767, the largest preset; maxValue is the same field)", NumericInputs.DefaultMax);
            ConfirmWriteField();
            IntField("digits", "Legacy digits for #### when the new format keys are absent (0 = from the tag's Max, else 4)");
            AddTo(DesignerUi.Hint("Value is read and written. The write goes through the write check: a PLC address needs a writable tags.json row and its Min role, and its file type checked on the Write whitelist (F is off by default); I, O, S, T/C .ACC and status bits and the project never-write list are never written. A T/C .PRE takes 0 to 32767 when the Write Whitelist T or C box is checked."));
            RoleField();
        }
        else
        {
            if (type == "numeric") IntField("digits", "Legacy digits for #### when the new format keys are absent (0 = from the tag's Max, else 4)");
            RoleField();
            if (type == "button")
            {
                PressStyle();
                HoldMsField();
                EventTag("press", "Press tag (write)");
                EventNav();
                EventPopup();
                TagField("textFromTag", "Text from tag");
            }
            else if (type != "image")
            {
                PressStyle();
                EventTag("press", "Press tag (write)");
                EventNav();
                EventPopup();
            }
        }
        _body.Children.Add(Group("Behavior", false, behav));

        var states = BeginGroup();
        if (type == "button") ButtonStatesCard();
        if (type == "image") StateTableCard();
        if (type is "indicator" or "state" or "button")
            AddTo(DesignerUi.Hint("To show a picture that changes with a bit, word, tag or expression, place an Image from the Toolbox, select it, and open Property Pane > States > State Table (picture by state). Use From symbol... to fill the rows from a built-in symbol, or New State Table for a blank table."));
        StateTagNote();
        // 0.3.12.7: States starts open on Image (State Table / From symbol...), Button, Bit lamp and
        // Word lamp so those controls are not hidden inside a collapsed group.
        bool statesOpen = multi || type is "image" or "button" or "indicator" or "state";
        _body.Children.Add(Group("States", statesOpen, states));

        // 0.4.13: Animations (Color Table / State Table) on every element, as View Designer's Animations tab.
        var animG = new StackPanel { Spacing = 2 };
        VdAnimationsTab(obj, VdObjects.DefFor(obj), animG);
        _body.Children.Add(Group("Animations", VdObjects.HasAnimations(obj), animG));

        var binds = BeginGroup();
        BindingRows();
        BindingsList();
        _body.Children.Add(Group("Bindings / Events", true, binds));

        var lay = BeginGroup();
        LayoutGrid();
        _body.Children.Add(Group("Position & Size", false, lay));
        }
        finally { _suppress = false; }
    }

    // ---------------------------------------------------------------- Phase 1 bindings

    static readonly string[] Geometry = ["Opacity", "Angle", "X", "Y", "Width", "Height"];

    /// <summary>One row per bindable property (View Designer: every property with a binding cell). Geometry and opacity sit in
    /// an expander that opens when one of them is bound.</summary>
    void BindingRows()
    {
        if (_obj is null || _project is null) return;
        var props = BindableProperties.For((string?)_obj["type"]);
        AddTo(DesignerUi.Label("Bindings"));
        AddTo(DesignerUi.Hint("Type a tag (::Tags.NAME), a PLC address (B3:0/2 shows as ::PLC.B3:0/2), a system tag, an expression or Element.Property, or press ... to build one."));
        foreach (var p in props.Where(p => !Geometry.Contains(p.Name) && p.Name != StateTables.ValueProp)) BindingRow(p, _box ?? (Panel)_body);
        var more = new StackPanel { Spacing = 2 };
        foreach (var p in props.Where(p => Geometry.Contains(p.Name))) BindingRow(p, more);
        bool anyBound = props.Any(p => Geometry.Contains(p.Name) && ObjectBindings.Get(_obj, p) is not null);
        AddTo(new Expander { Header = "Opacity, Angle, Position and Size bindings", IsExpanded = anyBound, Content = more, HorizontalAlignment = HorizontalAlignment.Stretch });
    }

    void BindingRow(BindableProp p, Panel into)
    {
        if (_obj is null || _project is null || _owner is null) return;
        var obj = _obj;
        var stored = ObjectBindings.Get(obj, p) ?? "";
        var b = Binding.Analyze(stored, PlcRef);
        var chip = BindingUi.Chip(b.Kind);
        var box = new TextBox { Text = Binding.Normalize(stored, PlcRef), PlaceholderText = p.LiteralKey is null ? "not bound" : "not bound (uses the static value)" };
        ToolTip.SetTip(box, p.Help);
        var err = new TextBlock { Foreground = DesignerUi.Danger, FontSize = 11, TextWrapping = TextWrapping.Wrap, IsVisible = false };
        void Refresh(string text)
        {
            var a = Binding.Analyze(text, PlcRef);
            BindingUi.ApplyChip(chip, a.Kind);
            box.BorderBrush = a.Kind == BindingKind.Invalid ? DesignerUi.Danger : DesignerUi.Outline;
            err.Text = a.Error ?? ""; err.IsVisible = a.Kind == BindingKind.Invalid;
        }
        box.TextChanged += (_, _) => Refresh(box.Text ?? "");
        box.LostFocus += (_, _) =>
        {
            var t = (box.Text ?? "").Trim();
            SetBinding(obj, p, t);   // 0.3.12.5 U5b: save even when Invalid so Validate / Errors / jump work
            var now = ObjectBindings.Get(obj, p) ?? "";
            box.Text = Binding.Normalize(now, PlcRef);
        };
        var dots = DesignerUi.Btn("...", async (_, _) =>
        {
            var r = await BindingUi.Edit(_owner, _project, _screen, obj, p.Name, p.Type, ObjectBindings.Get(obj, p) ?? "");
            if (r is null) return;
            SetBinding(obj, p, r);
            Show(obj);
        }, 34);
        ToolTip.SetTip(dots, "Binding... (" + p.Name + ")");
        var row = new DockPanel();
        DockPanel.SetDock(chip, Dock.Left);
        DockPanel.SetDock(dots, Dock.Right);
        row.Children.Add(chip); row.Children.Add(dots); row.Children.Add(box);
        var label = DesignerUi.Label(p.Name);
        ToolTip.SetTip(label, p.Help);
        into.Children.Add(label);
        into.Children.Add(row);
        into.Children.Add(err);
        if (p.Name == "Visible")
            into.Children.Add(DesignerUi.Hint("Shown when the value is 1 (a word: nonzero), hidden at 0. With no data the object stays shown with its NO DATA look. Empty = always shown."));
        Refresh(stored);
    }

    /// <summary>0.4.5 automation: bind a property of the selected object through the same path as the Bindings box
    /// (one Undo step). Returns an error or null.</summary>
    internal string? AutomationBind(string prop, string text)
    {
        if (_obj is null) return "select an object first";
        var p = BindableProperties.For((string?)_obj["type"]).FirstOrDefault(x => x.Name.Equals(prop, StringComparison.OrdinalIgnoreCase));
        if (p is null) return "no bindable property '" + prop + "' on a " + (string?)_obj["type"] + "; properties: " + string.Join(", ", BindableProperties.For((string?)_obj["type"]).Select(x => x.Name));
        var obj = _obj;
        SetBinding(obj, p, text.Trim());
        Show(obj);
        return null;
    }

    /// <summary>0.4.5 automation: set one key of the selected object as one Undo step (same as an edit in the pane).</summary>
    internal string? AutomationSet(string key, JsonNode? value)
    {
        if (_obj is null) return "select an object first";
        if (key is "id" or "type") return "id and type are not changed here";
        var obj = _obj;
        EditObj("Set " + key, o => o[key] = value?.DeepClone());
        Show(obj);
        return null;
    }

    /// <summary>Store a binding as one Undo step. A direct address in a 0.3.x key stays bare (0.3.x form); elsewhere ::PLC.ADDR.</summary>
    void SetBinding(JsonObject obj, BindableProp p, string text)
    {
        var next = ObjectBindings.StoredText(p, text, PlcRef);
        var old = ObjectBindings.Get(obj, p) ?? "";
        if (old == next) return;
        // The pane displays Binding.Normalize, so a stored bare N7:250 shows as ::PLC.N7:250. Leaving the box
        // must not rewrite the 0.3.x form (that would change Validate from an error to a warning).
        if (old.Length > 0 && ObjectBindings.SamePlcAddress(old, next, PlcRef)
            && Binding.LooksLikeAddress(old) && next.StartsWith("::", StringComparison.Ordinal))
            return;
        _undo?.RecordAlreadyApplied("Bind " + p.Name,
            () => { ObjectBindings.Set(obj, p, next); Edited?.Invoke(); },
            () => { ObjectBindings.Set(obj, p, old); Edited?.Invoke(); });
        ObjectBindings.Set(obj, p, next);
        _ctx = null;
        Edited?.Invoke();
    }

    /// <summary>Per-object Bindings list (parity 3.5): property, kind, reference, what it resolves to, R or W. Direct PLC
    /// references offer Convert to tag; PLC tags offer Use direct address.</summary>
    void BindingsList()
    {
        if (_obj is null || _project is null || _owner is null) return;
        var obj = _obj;
        var type = (string?)obj["type"];
        var names = BindableProperties.For(type).ToDictionary(ObjectBindings.SlotName, p => p.Name);
        var slots = ObjectBindings.Slots(obj).Where(s => s.Where is not "stateTag").ToList();
        var card = new StackPanel { Spacing = 4 };
        AddTo(DesignerUi.Label($"Bindings on this object ({slots.Count})"));
        if (slots.Count == 0) { AddTo(DesignerUi.Hint("None. Every property uses its static value.")); return; }
        foreach (var slot in slots)
        {
            var text = slot.Read() ?? "";
            var b = Ctx.Analyze(text);
            var prop = names.GetValueOrDefault(slot.Where) ?? SlotLabel(slot.Where);
            var head = new DockPanel();
            var chip = BindingUi.Chip(b.Kind);
            DockPanel.SetDock(chip, Dock.Left);
            head.Children.Add(chip);
            Button? act = null;
            if (b.Kind == BindingKind.Plc && b.Single is { Extended: null } r && Ctx.Resolve(r).PlcAddress is string addr && _screen is not null)
            {
                var w = slot.Where;
                act = DesignerUi.Btn("To tag...", async (_, _) =>
                {
                    var rep = await BindingUi.ConvertToTag(_owner, _project, _undo!, addr, _screen.Id, (string?)obj["id"] ?? "", w);
                    if (rep is null) return;
                    _ctx = null; Edited?.Invoke(); Show(obj);
                }, 70);
                ToolTip.SetTip(act, "Convert to tag: replace " + addr + " with a Tag Database tag");
            }
            else if (b.Kind == BindingKind.Tag && b.Single is { Extended: null } tr && Ctx.Resolve(tr).Tag is { IsPlc: true } tg && _screen is not null)
            {
                var w = slot.Where;
                act = DesignerUi.Btn("Direct...", async (_, _) =>
                {
                    var rep = await BindingUi.UseDirectAddress(_owner, _project, _undo!, tg.Name, _screen.Id, (string?)obj["id"] ?? "", w);
                    if (rep is null) return;
                    _ctx = null; Edited?.Invoke(); Show(obj);
                }, 70);
                ToolTip.SetTip(act, "Use direct address " + tg.PlcAddress);
            }
            if (act is not null) { act.MinHeight = 22; act.Padding = new Thickness(4, 0); DockPanel.SetDock(act, Dock.Right); head.Children.Add(act); }
            head.Children.Add(new TextBlock { Text = prop + (slot.Write ? "  (W)" : "  (R)"), FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center, Foreground = DesignerUi.Text });
            card.Children.Add(head);
            card.Children.Add(new TextBlock { Text = Binding.Normalize(text, PlcRef), FontFamily = new FontFamily("DejaVu Sans Mono, Consolas, monospace"), FontSize = 11, TextWrapping = TextWrapping.Wrap, Foreground = DesignerUi.Text, Margin = new Thickness(42, 0, 0, 0) });
            var desc = BindingUi.Describe(Ctx, text, slot.Write);
            if (desc.Length > 0)
                card.Children.Add(new TextBlock { Text = desc, FontSize = 11, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(42, 0, 0, 4),
                    Foreground = desc.Contains("refused") || desc.Contains("Syntax") || desc.Contains("not in") ? DesignerUi.Danger : DesignerUi.Muted });
        }
        AddTo(new Border { Background = Dc.Card, Padding = new Thickness(6), Child = card });
    }

    static string SlotLabel(string where)
    {
        if (where.StartsWith("events.")) return "Event " + where["events.".Length..].Replace(".tag", "").Replace("[0]", "");
        if (where.StartsWith("enableWhen")) return "Enable condition " + where["enableWhen".Length..];
        if (where.StartsWith("states[")) return "State " + where["states".Length..].Replace(".tag", "");
        if (where.StartsWith("points[")) return "Point " + where["points".Length..].Replace(".tag", "");
        if (where.StartsWith("bindings.")) return where["bindings.".Length..];
        return where == "textFromTag" ? "Text from tag" : where;
    }

    void ImageNameField()
    {
        if (_obj is null || _owner is null || _project is null) return;
        var box = new TextBox { Text = (string?)_obj["imageName"] ?? "", IsReadOnly = true };
        var pick = DesignerUi.Btn("Select Image...", async (_, _) =>
        {
            var n = await SelectImageDialog.Pick(_owner, _project, (string?)_obj["imageName"]);
            if (n is null) return;
            SetString("imageName", n);
            ImageLibrary.ApplyDefaultSize(_obj, _project.SourceFolder);
            Edited?.Invoke();
            Show(_obj);
        }, 140);
        var row = new DockPanel();
        DockPanel.SetDock(pick, Dock.Right);
        row.Children.Add(pick); row.Children.Add(box);
        AddTo(DesignerUi.Label("ImageName"));
        AddTo(row);
    }

    // ---------------------------------------------------------------- 0.3.8 State Table (#11)

    /// <summary>Apply an object edit as one Undo step (whole-object snapshot, same object instance kept).</summary>
    void EditObj(string label, Action<JsonObject> mutate)
    {
        if (_obj is null) return;
        var obj = _obj;
        var before = (JsonObject)obj.DeepClone();
        mutate(obj);
        var after = (JsonObject)obj.DeepClone();
        if (JsonNode.DeepEquals(before, after)) return;
        _undo?.RecordAlreadyApplied(label, () => { CopyInto(obj, after); Edited?.Invoke(); }, () => { CopyInto(obj, before); Edited?.Invoke(); });
        _ctx = null;
        Edited?.Invoke();
    }

    static void CopyInto(JsonObject target, JsonObject src)
    {
        foreach (var k in target.Select(kv => kv.Key).ToList()) target.Remove(k);
        foreach (var kv in src) target[kv.Key] = kv.Value?.DeepClone();
    }

    /// <summary>"From symbol...": copy every state of the symbol into the project and fill the State Table (values 0, 1, 2...
    /// in state order, Default = first state). Keeps an existing State value binding. One Undo step. Returns an error or null.</summary>
    internal string? ApplySymbol(BuiltinSymbols.CatalogSymbol sym)
    {
        if (_obj is null || _project is null) return "no Image selected";
        var obj = _obj;
        if (ObjectBindings.Get(obj, "ImageName") is not null) return "This Image has an ImageName binding. Remove it first, then use a State Table.";
        List<(string State, string ImageName)> states;
        try { states = ImageLibrary.AdoptSymbol(_project.SourceFolder ?? "", sym); }
        catch (Exception ex) { return ex.Message; }
        var t = StateTables.FromSymbol(sym.Id, states);
        EditObj("State Table from " + sym.Id, o =>
        {
            StateTables.Write(o, t);
            o["imageName"] = t.Default;
        });
        var oid = (string?)obj["id"];
        if (!string.IsNullOrEmpty(oid))
        {
            if (!_objectGroupOpen.TryGetValue(oid, out var map))
                _objectGroupOpen[oid] = map = new Dictionary<string, bool>(StringComparer.Ordinal) { ["General"] = true };
            map["States"] = true;
        }
        Show(obj);   // the object keeps its size; Set to original size is one click away
        if (FindGroup("States") is { } statesEx)
        {
            statesEx.IsExpanded = true;
            Dispatcher.UIThread.Post(() =>
            {
                InvalidateMeasure();
                InvalidateArrange();
                UpdateLayout();
                statesEx.BringIntoView();
                if (statesEx.Content is Control c) c.BringIntoView();
            }, DispatcherPriority.Background);
        }
        return null;
    }

    /// <summary>View Designer style State Table on an Image: State value binding, Value / Image rows matched top to bottom,
    /// a Default row, "From symbol..." to fill the rows from a built-in symbol's states.</summary>
    void StateTableCard()
    {
        if (_obj is null || _project is null || _owner is null) return;
        var obj = _obj;
        var owner = _owner;
        var project = _project;
        var card = new StackPanel { Spacing = 3 };
        var border = new Border { BorderBrush = DesignerUi.Outline, BorderThickness = new Thickness(1), Padding = new Thickness(6), Margin = new Thickness(0, 6, 0, 6), Child = card };
        AddTo(border);
        card.Children.Add(DesignerUi.Label("State Table (picture by state)"));
        card.Children.Add(DesignerUi.Hint("This is the State Table. Use From symbol... (below) to fill rows from a built-in multi-state symbol, or New State Table for a blank table."));
        var table = StateTables.Read(obj);

        async Task FromSymbol()
        {
            if (ObjectBindings.Get(obj, "ImageName") is not null)
            {
                await DesignerUi.Alert(owner, "State Table", "This Image has an ImageName binding. Remove it first (Bindings, ImageName), then use a State Table.");
                return;
            }
            var sym = await SelectImageDialog.PickSymbol(owner);
            if (sym is null) return;
            if (ApplySymbol(sym) is string err) await DesignerUi.Alert(owner, "From symbol", err);
        }

        if (table is null)
        {
            card.Children.Add(DesignerUi.Hint("Switch this picture from a bit, word, tag or expression. \"From symbol...\" fills the rows from a built-in symbol's states (off = 0, on = 1, ...)."));
            var row0 = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
            row0.Children.Add(DesignerUi.Btn("From symbol...", async (_, _) => await FromSymbol(), 120));
            row0.Children.Add(DesignerUi.Btn("New State Table", async (_, _) =>
            {
                if (ObjectBindings.Get(obj, "ImageName") is not null)
                {
                    await DesignerUi.Alert(owner, "State Table", "This Image has an ImageName binding. Remove it first, then use a State Table.");
                    return;
                }
                var cur = (string?)obj["imageName"] ?? "";
                EditObj("New State Table", o => StateTables.Write(o, new StateTables.Table(
                    [new("0", cur, null), new("1", cur, null)], cur, null)));
                Show(obj);
            }, 130));
            card.Children.Add(row0);
            return;
        }

        var valueProp = BindableProperties.Find("image", StateTables.ValueProp)!;
        BindingRow(valueProp, card);
        if (table.Symbol is not null) card.Children.Add(DesignerUi.Hint("Symbol: " + table.Symbol));
        var modeBox = new ComboBox { ItemsSource = new[] { "State value (expression)", "Integer / word", "Per-state PLC bits" } };
        modeBox.SelectedIndex = StateTables.IsBits(table) ? 2 : StateTables.IsInteger(table) ? 1 : 0;
        modeBox.SelectionChanged += (_, _) =>
        {
            if (_suppress || modeBox.SelectedIndex < 0) return;
            string? mode = modeBox.SelectedIndex switch { 1 => StateTables.ModeInteger, 2 => StateTables.ModeBits, _ => null };
            EditObj("State Table mode", o =>
            {
                var cur = StateTables.Read(o)!;
                StateTables.Write(o, cur with { Mode = mode });
            });
            Show(obj);
        };
        card.Children.Add(DesignerUi.Label("Match mode"));
        card.Children.Add(modeBox);
        if (StateTables.IsInteger(table) || StateTables.IsBits(table))
        {
            var src = new TextBox { Text = table.Source ?? "", PlaceholderText = StateTables.IsBits(table) ? "Fallback when no bit is on" : "Integer / word tag" };
            src.LostFocus += (_, _) =>
            {
                var v = (src.Text ?? "").Trim();
                EditObj("State Table source", o =>
                {
                    var cur = StateTables.Read(o)!;
                    StateTables.Write(o, cur with { Source = v.Length == 0 ? null : v });
                });
            };
            card.Children.Add(src);
        }
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("70,36,*,Auto,Auto"), Margin = new Thickness(0, 4, 0, 0) };
        int r = 0;
        void Header(string t, int col) { var tb = new TextBlock { Text = t, FontWeight = FontWeight.SemiBold, FontSize = 12 }; Grid.SetRow(tb, 0); Grid.SetColumn(tb, col); grid.Children.Add(tb); }
        grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
        Header("Value", 0); Header("Image", 2);
        Control Thumb(string name)
        {
            var path = ImageLibrary.Resolve(project.SourceFolder, name);
            try
            {
                if (path is not null && File.Exists(path))
                    return Hc.Smooth(new Image { Source = new Avalonia.Media.Imaging.Bitmap(path), Width = 32, Height = 32, Stretch = Stretch.Uniform });
            }
            catch { }
            return new Border { Width = 32, Height = 32, Background = Dc.Card };
        }
        void Cell(Control ctl, int row, int col) { Grid.SetRow(ctl, row); Grid.SetColumn(ctl, col); ctl.Margin = new Thickness(1, 2); grid.Children.Add(ctl); }
        for (int i = 0; i < table.Rows.Count; i++)
        {
            int ix = i;
            var rowDef = table.Rows[i];
            r++;
            grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            var val = new TextBox { Text = rowDef.Value };
            ToolTip.SetTip(val, "Row value. A bit gives 0 or 1; a word gives its number; text compares ignoring case.");
            val.LostFocus += (_, _) =>
            {
                var t = (val.Text ?? "").Trim();
                if (t == rowDef.Value) return;
                EditObj("State Table value", o =>
                {
                    var cur = StateTables.Read(o)!;
                    cur.Rows[ix] = cur.Rows[ix] with { Value = t };
                    StateTables.Write(o, cur);
                });
            };
            if (StateTables.IsBits(table))
            {
                var tagBox = new TextBox { Text = rowDef.Tag ?? "", PlaceholderText = "Bit / tag" };
                tagBox.LostFocus += (_, _) =>
                {
                    var t = (tagBox.Text ?? "").Trim();
                    EditObj("State Table bit", o =>
                    {
                        var cur = StateTables.Read(o)!;
                        cur.Rows[ix] = cur.Rows[ix] with { Tag = t.Length == 0 ? null : t };
                        StateTables.Write(o, cur);
                    });
                };
                var dots = DesignerUi.Btn("...", async (_, _) =>
                {
                    if (_owner is null || _project is null) return;
                    var r = await BindingUi.Edit(_owner, _project, _screen, obj, "State bit", PropType.Bool, rowDef.Tag ?? "");
                    if (r is null) return;
                    var t = r.Trim();
                    EditObj("State Table bit", o =>
                    {
                        var cur = StateTables.Read(o)!;
                        cur.Rows[ix] = cur.Rows[ix] with { Tag = t.Length == 0 ? null : t };
                        StateTables.Write(o, cur);
                    });
                    Show(obj);
                }, 34);
                dots.Tag = "stateBitPicker";
                dots.MinHeight = 22;
                dots.Padding = new Thickness(4, 0);
                ToolTip.SetTip(dots, "Binding... (State bit)");
                var tagRow = new DockPanel();
                DockPanel.SetDock(dots, Dock.Right);
                tagRow.Children.Add(dots);
                tagRow.Children.Add(tagBox);
                var stack = new StackPanel { Spacing = 1, Children = { val, tagRow } };
                Cell(stack, r, 0);
            }
            else Cell(val, r, 0);
            Cell(Thumb(rowDef.ImageName), r, 1);
            var nameText = (rowDef.Label is { Length: > 0 } lb ? lb + "  " : "") + System.IO.Path.GetFileName(rowDef.ImageName);
            var nm = new TextBlock { Text = nameText, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, FontSize = 12 };
            ToolTip.SetTip(nm, rowDef.ImageName);
            Cell(nm, r, 2);
            Cell(DesignerUi.Btn("Image...", async (_, _) =>
            {
                var n = await SelectImageDialog.Pick(owner, project, rowDef.ImageName);
                if (n is null) return;
                EditObj("State Table image", o =>
                {
                    var cur = StateTables.Read(o)!;
                    cur.Rows[ix] = cur.Rows[ix] with { ImageName = n };
                    StateTables.Write(o, cur);
                });
                Show(obj);
            }, 64), r, 3);
            Cell(DesignerUi.Btn("X", (_, _) =>
            {
                EditObj("Remove State Table row", o =>
                {
                    var cur = StateTables.Read(o)!;
                    cur.Rows.RemoveAt(ix);
                    StateTables.Write(o, cur);
                });
                Show(obj);
            }, 28), r, 4);
        }
        r++;
        grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
        var defLabel = new TextBlock { Text = "Default", FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center, FontSize = 12 };
        Cell(defLabel, r, 0);
        Cell(Thumb(table.Default), r, 1);
        var dn = new TextBlock { Text = System.IO.Path.GetFileName(table.Default), VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, FontSize = 12 };
        ToolTip.SetTip(dn, "Shown when no row matches, and when the value has no data. " + table.Default);
        Cell(dn, r, 2);
        Cell(DesignerUi.Btn("Image...", async (_, _) =>
        {
            var n = await SelectImageDialog.Pick(owner, project, table.Default);
            if (n is null) return;
            EditObj("State Table default", o => { var cur = StateTables.Read(o)!; StateTables.Write(o, cur with { Default = n }); });
            Show(obj);
        }, 64), r, 3);
        card.Children.Add(grid);
        var buttons = new WrapPanel { Orientation = Orientation.Horizontal };
        buttons.Children.Add(DesignerUi.Btn("Add row", (_, _) =>
        {
            EditObj("Add State Table row", o =>
            {
                var cur = StateTables.Read(o)!;
                var next = cur.Rows.Select(x => int.TryParse(x.Value, out var n) ? n : -1).DefaultIfEmpty(-1).Max() + 1;
                cur.Rows.Add(new(next.ToString(System.Globalization.CultureInfo.InvariantCulture), cur.Default, null));
                StateTables.Write(o, cur);
            });
            Show(obj);
        }, 80));
        buttons.Children.Add(DesignerUi.Btn("From symbol...", async (_, _) => await FromSymbol(), 110));
        buttons.Children.Add(DesignerUi.Btn("Remove State Table", (_, _) =>
        {
            EditObj("Remove State Table", o => StateTables.Remove(o));
            Show(obj);
        }, 140));
        card.Children.Add(buttons);
        card.Children.Add(DesignerUi.Hint("Rows are matched top to bottom; the first equal value wins. Reads only: a State Table never writes the PLC."));
    }

    void KeepAspectField()
    {
        if (_obj is null) return;
        bool on = _obj["keepAspect"] is not System.Text.Json.Nodes.JsonValue v || !v.TryGetValue<bool>(out var b) || b;
        var box = new CheckBox { Content = "Keep aspect ratio", IsChecked = on };
        box.IsCheckedChanged += (_, _) =>
        {
            if (_suppress) return;
            var val = box.IsChecked == true;
            _obj["keepAspect"] = val;
            Edited?.Invoke();
        };
        AddTo(box);
    }

    void SetOriginalSizeButton()
    {
        if (_obj is null || _project is null) return;
        AddTo(DesignerUi.Btn("Set to original size", (_, _) =>
        {
            ImageLibrary.ApplyOriginalSize(_obj, _project.SourceFolder, 1280, 616);
            Edited?.Invoke();
            Show(_obj);
        }, 180));
    }


    void ShowScreenProps()
    {
        if (_screen is null || _project is null) return;
        var s = _screen;
        var p = _project;
        AddTo(DesignerUi.Label("Screen properties"));
        AddTo(DesignerUi.Hint(s.Kind == "popup" ? "Popup: " + s.Id : "Screen " + ScreenNumbering.Label(s)));
        var title = new TextBox { Text = s.Title };
        title.LostFocus += (_, _) =>
        {
            var t = (title.Text ?? "").Trim();
            if (t.Length == 0 || t == s.Title) { title.Text = s.Title; return; }
            s.Title = t;
            Edited?.Invoke();
        };
        AddTo(DesignerUi.Label("Title"));
        AddTo(title);
        if (s.Kind != "popup")
        {
            var num = new TextBox { Text = (s.Number ?? 0).ToString(System.Globalization.CultureInfo.InvariantCulture), Width = 100 };
            var err = new TextBlock { Foreground = DesignerUi.Danger, FontSize = 11, TextWrapping = TextWrapping.Wrap, IsVisible = false };
            num.LostFocus += (_, _) =>
            {
                if (!ScreenNumbering.TryParse(num.Text, out var n))
                {
                    err.Text = "Screen number must be 1 to 32767."; err.IsVisible = true;
                    num.Text = (s.Number ?? 0).ToString(System.Globalization.CultureInfo.InvariantCulture);
                    return;
                }
                var msg = ScreenNumbering.Check(p.Screens.Select(x => x.Def), p.Station.PlcScreenSelect, n, s.Id);
                if (msg is not null)
                {
                    err.Text = msg; err.IsVisible = true;
                    num.Text = (s.Number ?? 0).ToString(System.Globalization.CultureInfo.InvariantCulture);
                    return;
                }
                err.IsVisible = false;
                if (s.Number == n) return;
                s.Number = n;
                Edited?.Invoke();
            };
            AddTo(DesignerUi.Label("Screen number"));
            AddTo(num);
            AddTo(err);
        }
        bool enabled = ScreenHelp.IsEnabled(s, p.Help);
        var helpOn = new CheckBox { Content = "Enable Help button", IsChecked = enabled };
        helpOn.IsCheckedChanged += (_, _) =>
        {
            s.EnableHelp = helpOn.IsChecked == true;
            Edited?.Invoke();
        };
        AddTo(helpOn);
        AddTo(DesignerUi.Hint("When off, the Runtime Help button is hidden and Validate does not warn about missing help text."));
        ScreenRoleField(s);
        var body = new TextBox { Text = string.Join("\n", ScreenHelp.Lines(s, p.Help)), AcceptsReturn = true, Height = 140, TextWrapping = TextWrapping.Wrap };
        body.LostFocus += (_, _) =>
        {
            s.HelpText = body.Text ?? "";
            ScreenHelp.PushToHelpJson(p.Screens.Select(x => x.Def), p.Help);
            Edited?.Invoke();
        };
        AddTo(DesignerUi.Label("Help text"));
        AddTo(body);
        if (PopupLayout.IsPopup(s)) ShowPopupProps(s);
        else
        {
            AddTo(DesignerUi.Label("Appearance"));
            ScreenColorField("Background color", s.BackgroundColor, v => { var p0 = s.BackgroundColor; s.BackgroundColor = v; return p0; }, v => s.BackgroundColor = v);
        }
    }

    void ScreenRoleField(ScreenDef s)
    {
        if (_project is null) return;
        var choices = WidgetSecurity.RequiredSecurityChoices(_project.Station.Roles);
        var box = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch };
        int sel = 0;
        for (int i = 0; i < choices.Count; i++)
        {
            box.Items.Add(choices[i].Label);
            if (choices[i].Level == s.MinRole) sel = i;
        }
        if (choices.All(c => c.Level != s.MinRole))
        {
            box.Items.Add("Role " + s.MinRole + " (" + s.MinRole + ")");
            choices.Add((s.MinRole, "Role " + s.MinRole));
            sel = choices.Count - 1;
        }
        box.SelectedIndex = sel;
        box.SelectionChanged += (_, _) =>
        {
            if (_suppress || box.SelectedIndex < 0 || box.SelectedIndex >= choices.Count) return;
            int val = choices[box.SelectedIndex].Level;
            if (val == s.MinRole) return;
            int prev = s.MinRole;
            _undo?.RecordAlreadyApplied("Required security",
                () => { s.MinRole = val; Edited?.Invoke(); },
                () => { s.MinRole = prev; Edited?.Invoke(); });
            s.MinRole = val;
            Edited?.Invoke();
        };
        var secLabel = DesignerUi.Label("Required security");
        ToolTip.SetTip(secLabel, HelpProperties.RequiredSecurity);   // 0.4.16
        AddTo(secLabel);
        AddTo(box);
    }

    void ShowPopupProps(ScreenDef s)
    {
        AddTo(DesignerUi.Label("Size"));
        ScreenIntField("Width", s.Width > 0 ? s.Width : PopupLayout.DefaultWidth, 80, 1280, v =>
        {
            int prev = s.Width; s.Width = v; return prev;
        }, (v) => s.Width = v, "Popup width");
        ScreenIntField("Height", s.Height > 0 ? s.Height : PopupLayout.DefaultHeight, 80, 800, v =>
        {
            int prev = s.Height; s.Height = v; return prev;
        }, (v) => s.Height = v, "Popup height");

        AddTo(DesignerUi.Label("Position"));
        ScreenBoolNullableField("Centered", s.Centered ?? true, v => { var p = s.Centered; s.Centered = v; return p; }, v => s.Centered = v);
        ScreenIntField("X", s.X ?? 0, 0, 1280, v => { var p = s.X; s.X = v; return p ?? 0; }, v => s.X = v, "X (when not centered)");
        ScreenIntField("Y", s.Y ?? 0, 0, 800, v => { var p = s.Y; s.Y = v; return p ?? 0; }, v => s.Y = v, "Y (when not centered)");

        AddTo(DesignerUi.Label("Behavior"));
        ScreenBoolNullableField("Modal", s.Modal ?? true, v => { var p = s.Modal; s.Modal = v; return p; }, v => s.Modal = v);
        ScreenBoolNullableField("Close on outside tap", s.CloseOnOutsideTap ?? false, v => { var p = s.CloseOnOutsideTap; s.CloseOnOutsideTap = v; return p; }, v => s.CloseOnOutsideTap = v);
        ScreenBoolNullableField("Show close button", s.ShowCloseButton ?? true, v => { var p = s.ShowCloseButton; s.ShowCloseButton = v; return p; }, v => s.ShowCloseButton = v);
        ScreenBoolNullableField("Show title bar", s.ShowTitleBar ?? true, v => { var p = s.ShowTitleBar; s.ShowTitleBar = v; return p; }, v => s.ShowTitleBar = v);

        AddTo(DesignerUi.Label("Appearance"));
        ScreenColorField("Background color", s.BackgroundColor, v => { var p = s.BackgroundColor; s.BackgroundColor = v; return p; }, v => s.BackgroundColor = v);
        ScreenColorField("Border color", s.BorderColor, v => { var p = s.BorderColor; s.BorderColor = v; return p; }, v => s.BorderColor = v);
        ScreenIntField("Border thickness", s.BorderThickness ?? 1, 0, 12, v => { var p = s.BorderThickness; s.BorderThickness = v; return p ?? 1; }, v => s.BorderThickness = v, "Border thickness");
    }

    void ScreenIntField(string label, int cur, int min, int max, Func<int, int> applyAndPrev, Action<int> restore, string undoName)
    {
        var box = new NumericUpDown { Value = cur, Increment = 1, FormatString = "0", Minimum = min, Maximum = max };
        box.ValueChanged += (_, _) =>
        {
            if (_suppress) return;
            int val = (int)(box.Value ?? cur);
            int prev = applyAndPrev(val);
            if (prev == val) return;
            _undo?.RecordAlreadyApplied(undoName,
                () => { applyAndPrev(val); Edited?.Invoke(); },
                () => { restore(prev); Edited?.Invoke(); });
            Edited?.Invoke();
        };
        AddTo(DesignerUi.Label(label));
        AddTo(box);
    }

    void ScreenBoolNullableField(string label, bool cur, Func<bool, bool?> applyAndPrev, Action<bool?> restore)
    {
        var box = new CheckBox { Content = label, IsChecked = cur };
        box.IsCheckedChanged += (_, _) =>
        {
            if (_suppress) return;
            bool val = box.IsChecked == true;
            var prev = applyAndPrev(val);
            if (prev == val) return;
            _undo?.RecordAlreadyApplied(label,
                () => { applyAndPrev(val); Edited?.Invoke(); },
                () => { restore(prev); Edited?.Invoke(); });
            Edited?.Invoke();
        };
        AddTo(box);
    }

    void ScreenColorField(string label, string? cur, Func<string?, string?> applyAndPrev, Action<string?> restore)
    {
        var field = new ColorPickerField { Value = cur };
        field.Changed += v =>
        {
            if (_suppress) return;
            var val = string.IsNullOrEmpty(v) ? null : v;
            var prev = applyAndPrev(val);
            if (string.Equals(prev, val, StringComparison.OrdinalIgnoreCase)) return;
            _undo?.RecordAlreadyApplied(label,
                () => { applyAndPrev(val); Edited?.Invoke(); },
                () => { restore(prev); Edited?.Invoke(); });
            Edited?.Invoke();
        };
        AddTo(DesignerUi.Label(label));
        AddTo(field);
    }

    void LayoutGrid()
    {
        if (_obj is null) return;
        var g = new Grid { ColumnDefinitions = new ColumnDefinitions("*,8,*"), Margin = new Thickness(0, 2) };
        for (int i = 0; i < 2; i++) g.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
        void Cell(int r, int c, string key, string label)
        {
            var col = new StackPanel { Spacing = 1 };
            var box = new NumericUpDown { Value = GetInt(_obj, key), Increment = 1, FormatString = "0", Minimum = -100, Maximum = 2000 };
            var captured = key;
            box.ValueChanged += (_, _) => { if (_suppress) return; SetInt(captured, (int)(box.Value ?? 0)); };
            col.Children.Add(DesignerUi.Label(label));
            col.Children.Add(box);
            Grid.SetRow(col, r); Grid.SetColumn(col, c);
            g.Children.Add(col);
        }
        Cell(0, 0, "x", "X"); Cell(0, 2, "y", "Y");
        Cell(1, 0, "w", "Width"); Cell(1, 2, "h", "Height");
        AddTo(g);
    }

    void ButtonChromeFields()
    {
        if (_obj is null) return;
        IntRangeField("borderThickness", "Border thickness (0 to 12)", ButtonChrome.DefaultBorder, ButtonChrome.MinBorder, ButtonChrome.MaxBorder);
        IntRangeField("cornerRadius", "Corner radius (0 to 32)", ButtonChrome.DefaultRadius, ButtonChrome.MinRadius, ButtonChrome.MaxRadius);
        BoolField("bevel3d", "3D bevel (raised at rest, inset when pressed)", ButtonChrome.DefaultBevel);
    }

    void IntRangeField(string key, string label, int dflt, int min, int max)
    {
        if (_obj is null) return;
        int cur = _obj[key] is null ? dflt : Math.Clamp(GetInt(_obj, key), min, max);
        var box = new NumericUpDown { Value = cur, Increment = 1, FormatString = "0", Minimum = min, Maximum = max };
        box.ValueChanged += (_, _) =>
        {
            if (_suppress) return;
            SetInt(key, (int)(box.Value ?? dflt));
        };
        AddTo(DesignerUi.Label(label));
        AddTo(box);
    }

    void HoldMsField()
    {
        if (_obj is null) return;
        var cur = ButtonChrome.HoldMs(_obj);
        var box = new ComboBox { ItemsSource = ButtonChrome.HoldChoices.Select(ms => ms == 0 ? "0 ms (immediate)" : ms + " ms").ToList() };
        box.SelectedIndex = Array.IndexOf(ButtonChrome.HoldChoices, cur);
        if (box.SelectedIndex < 0) box.SelectedIndex = 0;
        box.SelectionChanged += (_, _) =>
        {
            if (_suppress || box.SelectedIndex < 0) return;
            SetInt("holdMs", ButtonChrome.HoldChoices[box.SelectedIndex]);
        };
        AddTo(DesignerUi.Label("Momentary hold time"));
        AddTo(DesignerUi.Hint("Press writes 1. A quick release keeps 1 until this time, then writes 0. If held longer, 0 is written on release. New momentary buttons default to 250 ms; existing buttons with no holdMs stay at 0."));
        AddTo(box);
    }

    void ButtonStatesCard()
    {
        if (_obj is null || _project is null || _owner is null) return;
        var obj = _obj;
        var rows = ButtonStates.Read(obj).ToList();
        int count = ButtonStates.StateCount(obj);
        AddTo(DesignerUi.Label("Multi-state (Indicator / State tag)"));
        AddTo(DesignerUi.Hint("Leave State count at 1 for a plain button. A bit (0/1) or integer word selects the state; unmatched values use state 0. Blink uses a shared 500 ms phase."));
        var tagBox = new TextBox { Text = ButtonStates.IndicatorTag(obj) ?? "" };
        var tagErr = InlineError();
        void CommitIndicator()
        {
            var t = (tagBox.Text ?? "").Trim();
            EditObj("Indicator tag", o =>
            {
                if (t.Length == 0) { o.Remove("indicatorTag"); o.Remove("stateBinding"); }
                else { o["indicatorTag"] = t; o.Remove("stateBinding"); }
            });
            ShowTagError(tagBox, tagErr, t);
        }
        tagBox.LostFocus += (_, _) => CommitIndicator();
        tagBox.TextChanged += (_, _) => ShowTagError(tagBox, tagErr, tagBox.Text, live: true);
        ShowTagError(tagBox, tagErr, tagBox.Text ?? "", live: true);
        AddTo(DesignerUi.Label("Indicator tag / state binding"));
        AddTo(tagBox);
        AddTo(tagErr);
        var countBox = new NumericUpDown { Value = count, Increment = 1, FormatString = "0", Minimum = ButtonStates.MinCount, Maximum = ButtonStates.MaxCount };
        countBox.ValueChanged += (_, _) =>
        {
            if (_suppress) return;
            int n = (int)(countBox.Value ?? 1);
            EditObj("State count", o =>
            {
                var next = ButtonStates.EnsureCount(ButtonStates.Read(o), n);
                if (n <= 1) ButtonStates.Write(o, []);
                else ButtonStates.Write(o, next);
            });
            Show(obj);
        };
        AddTo(DesignerUi.Label("State count (1 to 8)"));
        AddTo(countBox);
        if (count <= 1 && rows.Count == 0) return;
        if (rows.Count == 0) rows = ButtonStates.EnsureCount(rows, count);
        var preview = obj["previewState"] is System.Text.Json.Nodes.JsonValue pv && pv.TryGetValue<int>(out var psi) ? psi : 0;
        preview = Math.Clamp(preview, 0, Math.Max(0, rows.Count - 1));
        var prevBox = new ComboBox();
        for (int i = 0; i < rows.Count; i++)
            prevBox.Items.Add("Preview state " + i + " (value " + rows[i].Value + ")");
        prevBox.SelectedIndex = preview;
        prevBox.SelectionChanged += (_, _) =>
        {
            if (_suppress || prevBox.SelectedIndex < 0) return;
            EditObj("Preview state", o => o["previewState"] = prevBox.SelectedIndex);
            Show(obj);
        };
        AddTo(prevBox);
        for (int i = 0; i < rows.Count; i++)
        {
            int ix = i;
            var r = rows[i];
            AddTo(DesignerUi.Label("State " + i));
            var val = new NumericUpDown { Value = r.Value, Increment = 1, FormatString = "0", Minimum = -32768, Maximum = 32767 };
            var text = new TextBox { Text = r.Text ?? "", PlaceholderText = "Text" };
            var bg = new ColorPickerField { Value = r.Bg };
            var fg = new ColorPickerField { Value = r.Fg };
            var blink = new CheckBox { Content = "Blink", IsChecked = r.Blink };
            void Commit()
            {
                EditObj("Button state " + ix, o =>
                {
                    var cur = ButtonStates.EnsureCount(ButtonStates.Read(o), rows.Count);
                    cur[ix] = new ButtonStateRow((int)(val.Value ?? ix), text.Text, bg.Value, fg.Value, blink.IsChecked == true);
                    ButtonStates.Write(o, cur);
                });
            }
            val.LostFocus += (_, _) => Commit();
            text.LostFocus += (_, _) => Commit();
            bg.Changed += _ => Commit();
            fg.Changed += _ => Commit();
            blink.IsCheckedChanged += (_, _) => Commit();
            AddTo(DesignerUi.Label("Value"));
            AddTo(val);
            AddTo(text);
            AddTo(DesignerUi.Label("Fill color"));
            AddTo(bg);
            AddTo(DesignerUi.Label("Font color"));
            AddTo(fg);
            AddTo(blink);
        }
    }

    void TextStyleField()
    {
        if (_obj is null) return;
        var cur = ((string?)_obj["style"] ?? "label").Trim();
        if (string.IsNullOrEmpty(cur)) cur = "label";
        var labels = new List<string> { "Label", "Note" };
        var values = new List<string> { "label", "note" };
        if (cur is not "label" and not "note")
        {
            // Preserve an unexpected stored style so load/save stays intact; do not show a free-text box.
            labels.Add(cur);
            values.Add(cur);
        }
        var box = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch };
        int sel = 0;
        for (int i = 0; i < labels.Count; i++)
        {
            box.Items.Add(labels[i]);
            if (values[i].Equals(cur, StringComparison.OrdinalIgnoreCase)) sel = i;
        }
        box.SelectedIndex = sel;
        box.SelectionChanged += (_, _) =>
        {
            if (_suppress || box.SelectedIndex < 0) return;
            SetString("style", values[box.SelectedIndex]);
        };
        AddTo(DesignerUi.Label("Text style"));
        AddTo(box);
    }

    void Field(string key, string label)
    {
        if (_obj is null) return;
        var box = new TextBox { Text = (string?)_obj[key] ?? "" };
        box.LostFocus += (_, _) => SetString(key, box.Text ?? "");
        AddTo(DesignerUi.Label(label));
        AddTo(box);
    }

    void RangeField(string key, string label, int dflt)
    {
        if (_obj is null) return;
        var cur = _obj[key] is null ? dflt : GetInt(_obj, key);
        var box = new NumericUpDown { Value = cur, Increment = 1, FormatString = "0", Minimum = -32768, Maximum = 32767 };
        box.ValueChanged += (_, _) =>
        {
            if (_suppress) return;
            SetInt(key, (int)(box.Value ?? dflt));
        };
        AddTo(DesignerUi.Label(label));
        AddTo(box);
    }

    void ConfirmWriteField()
    {
        if (_obj is null) return;
        var obj = _obj;
        bool on = NumericInputs.Confirm(obj);
        var box = new CheckBox { Content = "Confirm write (show old and new value before writing). Off for new Numeric Inputs; existing objects with no confirm field stay on.", IsChecked = on };
        box.IsCheckedChanged += (_, _) =>
        {
            if (_suppress) return;
            var val = box.IsChecked == true;
            var oldW = obj["confirmWrite"] is JsonValue wv && wv.TryGetValue<bool>(out var wb) ? (bool?)wb : null;
            var oldC = obj["confirm"] is JsonValue cv && cv.TryGetValue<bool>(out var cb) ? (bool?)cb : null;
            _undo?.RecordAlreadyApplied("Edit confirmWrite",
                () => { obj["confirmWrite"] = val; obj["confirm"] = val; Edited?.Invoke(); },
                () =>
                {
                    if (oldW is null) obj.Remove("confirmWrite"); else obj["confirmWrite"] = oldW;
                    if (oldC is null) obj.Remove("confirm"); else obj["confirm"] = oldC;
                    Edited?.Invoke();
                });
            obj["confirmWrite"] = val;
            obj["confirm"] = val;
            Edited?.Invoke();
        };
        AddTo(box);
    }

    void BoolField(string key, string label, bool dflt)
    {
        if (_obj is null) return;
        var obj = _obj;
        bool on = obj[key] is JsonValue v && v.TryGetValue<bool>(out var b) ? b : dflt;
        var box = new CheckBox { Content = label, IsChecked = on };
        box.IsCheckedChanged += (_, _) =>
        {
            if (_suppress) return;
            var val = box.IsChecked == true;
            var old = obj[key] is JsonValue ov && ov.TryGetValue<bool>(out var ob) ? (bool?)ob : null;
            _undo?.RecordAlreadyApplied("Edit " + key,
                () => { obj[key] = val; Edited?.Invoke(); },
                () => { if (old is null) obj.Remove(key); else obj[key] = old; Edited?.Invoke(); });
            obj[key] = val;
            Edited?.Invoke();
        };
        AddTo(box);
    }

    void IntField(string key, string label)
    {
        if (_obj is null) return;
        var box = new NumericUpDown { Value = GetInt(_obj, key), Increment = 1, FormatString = "0", Minimum = -100, Maximum = 2000 };
        box.ValueChanged += (_, _) =>
        {
            if (_suppress) return;
            SetInt(key, (int)(box.Value ?? 0));
        };
        AddTo(DesignerUi.Label(label));
        AddTo(box);
    }

    /// <summary>Visible tag, as View Designer's Visible property bound to a tag (Studio500.View.Comms.VisibleBinding).</summary>
    void VisibleTagField()
    {
        TagField(VisibleBinding.Key, "Visible tag");
        if (_obj is null || _project is null || _owner is null) return;
        AddTo(DesignerUi.Hint("Shown when the bit is 1 (a word: nonzero), hidden at 0. With no data the object stays shown with its NO DATA look. Empty = always shown."));
    }

    /// <summary>the old "State tag" field had no runtime meaning, so it is no longer offered. View Designer drives states
    /// with State Tables (Animations tab), planned in docs/view-designer-parity.md Phase 4. A value saved by 0.3.3 is shown here.</summary>
    void StateTagNote()
    {
        if (_obj is null) return;
        if ((string?)_obj["stateTag"] is not { Length: > 0 } st) return;
        AddTo(DesignerUi.Label("State tag (not used)"));
        AddTo(DesignerUi.Hint($"{st} is saved on this object but the runtime does not use it. States come with State Tables (Animations tab), a later phase."));
        AddTo(DesignerUi.Btn("Remove State tag", (_, _) => { SetString("stateTag", ""); Show(_obj); }, 160));
    }

    void TagField(string key, string label)
    {
        if (_obj is null || _project is null || _owner is null) return;
        var box = new TextBox { Text = (string?)_obj[key] ?? "" };
        var err = InlineError();
        var pick = DesignerUi.Btn("Tag Browser...", async (_, _) =>
        {
            var a = await TagBrowser.Pick(_owner, _project, box.Text);
            if (a is not null) { box.Text = a; SetString(key, a); ShowTagError(box, err, a); }
        }, 120);
        box.LostFocus += (_, _) =>
        {
            var t = (box.Text ?? "").Trim();
            // 0.3.12.6 U5b: commit even when invalid (red border + inline error, no modal, no revert).
            SetString(key, t);
            ShowTagError(box, err, t);
        };
        box.TextChanged += (_, _) => ShowTagError(box, err, box.Text, live: true);
        ShowTagError(box, err, box.Text ?? "", live: true);
        var row = new DockPanel();
        DockPanel.SetDock(pick, Dock.Right);
        row.Children.Add(pick); row.Children.Add(box);
        AddTo(DesignerUi.Label(label));
        AddTo(row);
        AddTo(err);
    }

    void PressStyle()
    {
        if (_obj is null) return;
        var style = PressEvents.Detect(_obj);
        var box = new ComboBox
        {
            ItemsSource = new[] { PressEvents.MomentaryLabel, PressEvents.ToggleLabel },
            SelectedIndex = style == PressEvents.Style.Toggle ? 1 : 0
        };
        box.SelectionChanged += (_, _) =>
        {
            if (_suppress) return;
            var next = box.SelectedIndex == 1 ? PressEvents.Style.Toggle : PressEvents.Style.Momentary;
            if (PressEvents.Detect(_obj) == next) return;
            PressEvents.SetStyle(_obj, next);
            Edited?.Invoke();
            Show(_obj);
        };
        AddTo(DesignerUi.Label("Set style (EBPro: Momentary / Toggle)"));
        AddTo(DesignerUi.Hint("Momentary holds the bit ON only while pressed. Toggle alternates the bit state each time pressed. Changing the Press tag keeps the current style."));
        AddTo(box);
    }

    void EventTag(string evName, string label)
    {
        if (_obj is null) return;
        var obj = _obj;
        string current = PressEvents.Tag(obj);
        if (current.Length == 0) current = EventTagValue(evName);
        var b = Binding.Analyze(current, PlcRef);
        var chip = BindingUi.Chip(b.Kind);
        var box = new TextBox { Text = Binding.Normalize(current, PlcRef) };
        var pick = DesignerUi.Btn("...", async (_, _) =>
        {
            if (_owner is null || _project is null) return;
            var r = await BindingUi.Edit(_owner, _project, _screen, obj, label, PropType.Bool, PressEvents.Tag(obj), write: true);
            if (r is not null) { SetPressTag(r); Show(obj); }
        }, 34);
        ToolTip.SetTip(pick, "Write target: a PLC address, a Tag Database tag or a writable system tag");
        var err = InlineError();
        void RefreshPress(string text)
        {
            var a = Binding.Analyze(text, PlcRef);
            BindingUi.ApplyChip(chip, a.Kind);
            ShowTagError(box, err, text, live: true);
        }
        box.LostFocus += (_, _) =>
        {
            var t = (box.Text ?? "").Trim();
            SetPressTag(t);   // 0.3.12.6 U5b: commit even when Invalid so Validate / Errors / jump work
            RefreshPress(t);
        };
        box.TextChanged += (_, _) => RefreshPress(box.Text ?? "");
        RefreshPress(box.Text ?? "");
        var row = new DockPanel();
        DockPanel.SetDock(chip, Dock.Left);
        DockPanel.SetDock(pick, Dock.Right);
        row.Children.Add(chip); row.Children.Add(pick); row.Children.Add(box);
        AddTo(DesignerUi.Label(label));
        AddTo(row);
        AddTo(err);
    }

    void EventNav()
    {
        if (_obj is null || _project is null) return;
        var cur = FirstEvent("click", "navigate") ?? FirstEvent("press", "navigate");
        var items = ScreenPickList.Screens(_project.Screens.Select(s => s.Def), cur);
        NavCombo("Navigate to screen", items, cur, id => SetAction("click", "navigate", "screen", id ?? ""));
    }

    void EventPopup()
    {
        if (_obj is null || _project is null) return;
        var cur = FirstEvent("click", "openPopup");
        var items = ScreenPickList.Popups(_project.Screens.Select(s => s.Def), cur);
        NavCombo("Open popup", items, cur, id => SetAction("click", "openPopup", "popup", id ?? ""));
    }

    void NavCombo(string label, List<(string Id, string Label)> items, string? current, Action<string?> set)
    {
        var box = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch };
        int sel = 0;
        for (int i = 0; i < items.Count; i++)
        {
            box.Items.Add(items[i].Label);
            if (string.Equals(items[i].Id, current ?? "", StringComparison.OrdinalIgnoreCase)) sel = i;
        }
        box.SelectedIndex = sel;
        box.SelectionChanged += (_, _) =>
        {
            if (_suppress || box.SelectedIndex < 0 || box.SelectedIndex >= items.Count) return;
            set(items[box.SelectedIndex].Id);
        };
        AddTo(DesignerUi.Label(label));
        AddTo(box);
    }

    string EventTagValue(string evName)
    {
        if (_obj?["events"] is not JsonObject ev) return "";
        if (ev[evName] is not JsonArray arr) return "";
        foreach (var a in arr.OfType<JsonObject>())
            if ((string?)a["action"] is "set" or "toggle" or "pulse") return (string?)a["tag"] ?? "";
        return "";
    }

    string? FirstEvent(string evName, string action)
    {
        if (_obj?["events"] is not JsonObject ev) return null;
        if (ev[evName] is not JsonArray arr) return null;
        foreach (var a in arr.OfType<JsonObject>())
            if ((string?)a["action"] == action) return (string?)a["screen"] ?? (string?)a["popup"];
        return null;
    }

    void SetPressTag(string tag)
    {
        if (_obj is null) return;
        // 0.3.12.6 U5b: store the typed value even when it is Invalid so Validate / Errors / jump work.
        // Canonicalize only a valid bare / ::PLC. address; do not pop a modal or revert the box.
        if (!string.IsNullOrWhiteSpace(tag))
        {
            var b = Binding.Analyze(tag, PlcRef);
            if (b.Kind != BindingKind.Invalid && b.Kind is not BindingKind.Expression and not BindingKind.Prop
                && b.Single?.Extended is null
                && b.Kind == BindingKind.Plc && b.Single!.RefName.Equals(PlcRef, StringComparison.OrdinalIgnoreCase))
                tag = b.Single.Path;
        }
        EditObj("Press tag", o => PressEvents.SetTag(o, tag ?? ""));
    }

    static TextBlock InlineError() => new()
    {
        Foreground = DesignerUi.Danger, FontSize = 11, TextWrapping = TextWrapping.Wrap, IsVisible = false
    };

    void ShowTagError(TextBox box, TextBlock err, string? text, bool live = false)
    {
        var t = (text ?? "").Trim();
        if (t.Length == 0)
        {
            err.Text = ""; err.IsVisible = false;
            box.BorderBrush = DesignerUi.Outline;
            return;
        }
        var a = Binding.Analyze(t, PlcRef);
        err.Text = a.Error ?? "";
        err.IsVisible = a.Kind == BindingKind.Invalid;
        box.BorderBrush = a.Kind == BindingKind.Invalid ? DesignerUi.Danger : DesignerUi.Outline;
    }

    void ColorField(string key, string label)
    {
        if (_obj is null) return;
        var field = new ColorPickerField { Value = (string?)_obj[key] };
        field.Changed += v => SetString(key, v ?? "");
        AddTo(DesignerUi.Label(label));
        AddTo(field);
    }

    void RoleField()
    {
        if (_obj is null) return;
        int cur = WidgetSecurity.HasMinRole(_obj, out var stored) ? stored : WidgetSecurity.EffectiveMinRole(_obj);
        var choices = WidgetSecurity.RoleChoices(_project?.Station.Roles);
        if (choices.All(c => c.Level != cur))
            choices.Add((cur, "Role " + cur));
        var box = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch };
        int sel = 0;
        for (int i = 0; i < choices.Count; i++)
        {
            box.Items.Add(choices[i].Label);
            if (choices[i].Level == cur) sel = i;
        }
        box.SelectedIndex = sel;
        box.SelectionChanged += (_, _) =>
        {
            if (_suppress || box.SelectedIndex < 0 || box.SelectedIndex >= choices.Count) return;
            SetInt("minRole", choices[box.SelectedIndex].Level);
        };
        var secLabel = DesignerUi.Label("Required security");
        ToolTip.SetTip(secLabel, HelpProperties.RequiredSecurity);   // 0.4.16
        AddTo(secLabel);
        AddTo(box);
    }

    void SetAction(string evName, string action, string key, string value)
    {
        if (_obj is null) return;
        EditObj("Edit " + action, o => EventActions.Set(o, evName, action, key, value));
    }

    void SetString(string key, string value)
    {
        if (_obj is null || _suppress) return;
        var old = (string?)_obj[key] ?? "";
        if (old == value)
        {
            if (value.Length == 0) _obj.Remove(key);
            return;
        }
        var obj = _obj;
        _undo?.RecordAlreadyApplied("Edit " + key,
            () => { if (value.Length == 0) obj.Remove(key); else obj[key] = value; Edited?.Invoke(); },
            () => { if (old.Length == 0) obj.Remove(key); else obj[key] = old; Edited?.Invoke(); });
        if (value.Length == 0) obj.Remove(key); else obj[key] = value;
        Edited?.Invoke();
    }

    void SetInt(string key, int value)
    {
        if (_obj is null) return;
        var old = GetInt(_obj, key);
        if (old == value) return;
        var obj = _obj;
        _undo?.RecordAlreadyApplied("Edit " + key,
            () => { obj[key] = value; Edited?.Invoke(); },
            () => { obj[key] = old; Edited?.Invoke(); });
        obj[key] = value;
        Edited?.Invoke();
    }

    static int GetInt(JsonObject o, string k) =>
        o[k] is JsonValue v && v.TryGetValue<int>(out var n) ? n : o[k] is JsonValue d && d.TryGetValue<double>(out var x) ? (int)x : 0;
}
