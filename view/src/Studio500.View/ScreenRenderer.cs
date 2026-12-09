using System.Text.Json;
using System.Text.Json.Nodes;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.Media.Imaging;
using Studio500.View.Comms;

namespace Studio500.View;

/// <summary>Builds Avalonia controls from screen-file objects and registers per-object update callbacks.</summary>
public sealed partial class ScreenRenderer(Runtime rt, MainWindow win)
{
    /// <summary>Weekend V13: the Designer canvas draws through this renderer. A multi-state button then shows the state picked
    /// in Properties (previewState) with the runtime chrome, not the state its indicator tag resolves to, and does not blink.</summary>
    public bool DesignerPreview { get; set; }
    /// <summary>0.4.14 Designer canvas: the project folder pictures are read from. The canvas preview runtime is a test-run
    /// copy made when the model last changed, so a picture picked afterwards (Select Image, State Table row) is not in it yet;
    /// the open project's own folder always has it. Null at run time: the runtime's project folder.</summary>
    public string? ImageFolder { get; set; }
    string ImageRoot => ImageFolder ?? rt.Project.Folder;
    /// <summary>0.4.15 / popup property values ({PinMask}, {PinMessage}, {Message}) for the ENTER PIN and CONFIRM
    /// popups drawn from their objects. Null everywhere else (texts are shown as typed).</summary>
    public Func<IReadOnlyDictionary<string, string>>? PopupValues { get; set; }
    string Fill(string text) => PopupValues is { } pv ? SecurityPopups.Fill(text, pv()) : text;
    static string? S(JsonObject o, string k) => o[k] is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;
    static double D(JsonObject o, string k, double d = 0) => JNum(o[k]) ?? d;
    /// <summary>0.4.6: a number whether parsed from a file (JsonElement) or set in code (int, long, double). Before, an int set in
    /// code (a just-placed object) read as missing, so the Designer preview drew it at 0,0 until the project was reopened.</summary>
    static double? JNum(JsonNode? n)
    {
        if (n is not JsonValue v) return null;
        if (v.TryGetValue<double>(out var x)) return x;
        if (v.TryGetValue<int>(out var i)) return i;
        if (v.TryGetValue<long>(out var l)) return l;
        return null;
    }
    static bool Bo(JsonObject o, string k) => o[k] is JsonValue v && v.TryGetValue<bool>(out var b) && b;
    static TextBlock T(string text, double size, IBrush fg, FontWeight w = FontWeight.Normal) =>
        new() { Text = text, FontSize = size, Foreground = fg, FontWeight = w, TextWrapping = TextWrapping.Wrap };

    string Label(JsonObject o)
    {
        var l = S(o, "label");
        if (l is not null) return l;
        var tag = S(o, "tag") ?? S(o, "textFromTag");
        if (tag is null) return "";
        if (Binding.LooksLikeAddress(tag)) return rt.Tag(tag)?.Name ?? tag;
        if (rt.Tag(tag) is { } td) return td.Name;
        var b = rt.Bind.Analyze(tag);
        return b.Kind == BindingKind.Tag ? b.Single!.Path : tag;
    }

    // ---------------- bindings (Phase 1, docs/view-designer-parity.md 3.2) ----------------

    /// <summary>Current element property values on this screen, for Element.Property references (VD property-to-property).</summary>
    public readonly Dictionary<string, Dictionary<string, object?>> Props = new(StringComparer.Ordinal);

    void SetProp(JsonObject o, string prop, object? v)
    {
        var id = S(o, "id");
        if (id is null) return;
        if (!Props.TryGetValue(id, out var d)) Props[id] = d = new(StringComparer.OrdinalIgnoreCase);
        d[prop] = v;
    }

    public (bool, object?) PropValue(string element, string prop) =>
        Props.TryGetValue(element, out var d) && d.TryGetValue(prop, out var v) && v is not null ? (true, v) : (false, null);

    /// <summary>Binding text kept under "bindings" (properties that have no 0.3.x key).</summary>
    static string? NewBinding(JsonObject o, string prop) => (o[ObjectBindings.Key] as JsonObject)?[prop] is JsonValue v && v.TryGetValue<string>(out var t) && !string.IsNullOrWhiteSpace(t) ? t : null;

    /// <summary>Value source for the element's Value (the 0.3.x "tag" key). A bare address behaves exactly as in 0.3.x.</summary>
    sealed record Src(Func<object?> Get, string Caption, string? Address);
    Src ValueSrc(JsonObject o)
    {
        var text = S(o, "tag")!;
        if (Binding.LooksLikeAddress(text)) return new(() => rt.Poller.Quality == Quality.Good ? rt.Value(text) : null, text, text);
        var addr = rt.Bind.SingleAddress(text);
        var b = rt.Bind.Analyze(text);
        var cap = b.Kind switch
        {
            BindingKind.Tag => b.Single!.Path + (addr is null ? "  (HMI tag)" : "  " + addr),
            BindingKind.Plc => addr ?? text,
            _ => text,
        };
        return new(() => rt.Bind.Read(text), cap, addr);
    }

    /// <summary>Evaluate a "bindings" entry on every refresh and apply it. No data leaves the last value.</summary>
    void BindNew(JsonObject o, string prop, Action<object> apply, List<Action> up, Action? noData = null)
    {
        var text = NewBinding(o, prop);
        if (text is null) return;
        void Run()
        {
            var v = rt.Bind.Read(text);
            SetProp(o, prop, v);
            if (v is null) { noData?.Invoke(); return; }
            try { apply(v); } catch (ExprNoDataException) { noData?.Invoke(); }
        }
        Run();
        up.Add(Run);
    }

    static IBrush? Brush(object? v)
    {
        if (v is not string s || string.IsNullOrWhiteSpace(s)) return null;
        return Color.TryParse(s.Trim(), out var c) ? new SolidColorBrush(c) : null;
    }

    static double? Num(JsonObject o, string k) => JNum(o[k]);

    static void Place(Canvas c, Control ctl, JsonObject o)
    {
        Canvas.SetLeft(ctl, D(o, "x")); Canvas.SetTop(ctl, D(o, "y"));
        ctl.Width = D(o, "w", 200); ctl.Height = D(o, "h", 48);
        if (S(o, "id") is string id && id.Length > 0) ctl.Tag = id;
        c.Children.Add(ctl);
    }

    public void RenderLocked(ScreenDef s, Canvas c, List<Action> up)
    {
        var role = rt.Project.Station.Roles.FirstOrDefault(r => r.Level == s.MinRole)?.Name ?? s.MinRole.ToString();
        var sp = new StackPanel { Spacing = 16, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Width = 600 };
        var lk = Icons.Make("lock", Hc.Muted, 56, 2.5); lk.HorizontalAlignment = HorizontalAlignment.Center;
        sp.Children.Add(lk);
        var lt = T("LOGIN REQUIRED", 28, Hc.Text, FontWeight.Bold); lt.HorizontalAlignment = HorizontalAlignment.Center; sp.Children.Add(lt);
        var lm = T($"{s.Title} needs the {role} role or higher. You are: {rt.RoleName}.", 18, Hc.Muted); lm.TextAlignment = TextAlignment.Center; sp.Children.Add(lm);
        var b = MakeButtonShell(240, 72, "LOGIN", null, null, false, true); b.HorizontalAlignment = HorizontalAlignment.Center;
        b.PointerPressed += (_, _) => Popups.Pin(rt, win, () => win.Navigate(s.Id));
        sp.Children.Add(b);
        var host = new Border { Width = 1232, Height = 584, Background = Hc.Panel, BorderBrush = Hc.PanelBorder, BorderThickness = new Thickness(1), Child = sp };
        Canvas.SetLeft(host, 24); Canvas.SetTop(host, 16);
        c.Children.Add(host);
    }

    public void Render(ScreenDef s, Canvas c, List<Action> up)
    {
        foreach (var o in s.Objects)
        {
            // 0.4.13: classic elements with Animations draw through their own layer (RenderAnimated).
            if (VdObjects.Of(o) is null && VdObjects.HasAnimations(o)) { RenderAnimated(c, o, up); continue; }
            int first = c.Children.Count;
            RenderOne(c, o, up);
            BindVisible(c, o, first, up);
            BindCommon(c, o, first, up);
            BindNotInPlc(c, o, up);
        }
    }

    /// <summary>#19 (0.3.10): an object that reads an address the PLC does not have (NotInPlc in the poller) gets a red
    /// outline and a "NOT IN PLC" badge, with the address in the tooltip. Its value stays empty (#### on a numeric). The
    /// outline is only created once an address is missing, so screens with every address present draw exactly as before.</summary>
    void BindNotInPlc(Canvas c, JsonObject o, List<Action> up)
    {
        HashSet<string> addrs;
        try { addrs = PlcUses.ObjectAddresses(rt.Project, rt.Bind, o); } catch { return; }
        if (addrs.Count == 0) return;
        var id = S(o, "id") ?? "";
        Border? outline = null;   // created the first time an address is missing, so other screens draw exactly as before
        void Upd()
        {
            var miss = addrs.Where(rt.Poller.IsMissing).OrderBy(a => a, StringComparer.OrdinalIgnoreCase).ToList();
            if (outline is null && miss.Count > 0)
            {
                var badge = new Border
                {
                    Background = Hc.P1, Padding = new Thickness(5, 1), Margin = new Thickness(-3, -20, 0, 0), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
                    Child = new TextBlock { Text = "NOT IN PLC", FontSize = 12, FontWeight = FontWeight.Bold, Foreground = Brushes.White },
                };
                outline = new Border { BorderBrush = Hc.P1, BorderThickness = new Thickness(3), Child = badge, Width = D(o, "w", 200) + 6, Height = D(o, "h", 48) + 6 };
                Canvas.SetLeft(outline, D(o, "x") - 3); Canvas.SetTop(outline, D(o, "y") - 3);
                c.Children.Add(outline);
            }
            bool hidden = Props.TryGetValue(id, out var d) && d.TryGetValue("Visible", out var vis) && vis is false;
            if (outline is not null)
            {
                outline.IsVisible = miss.Count > 0 && !hidden;
                ToolTip.SetTip(outline, miss.Count == 0 ? null : "Not in the PLC program: " + string.Join(", ", miss));
            }
            if (outline is not null) SetProp(o, "NotInPlc", miss.Count > 0);
        }
        Upd(); up.Add(Upd);
    }

    /// <summary>Digits for a numeric's no-data text (#19): the object's "digits", else from the Tag Database Min/Max on
    /// the value's address, else 4 (the 0.3.x "####", so existing screens do not change).</summary>
    string Hashes(JsonObject o)
    {
        int n = 4;
        if (Num(o, "digits") is double dg && dg >= 1) n = (int)Math.Min(dg, 12);
        else if (S(o, "tag") is string tag)
        {
            try
            {
                var t = rt.Bind.ResolveWrite(tag);
                var row = t.Tag ?? (t.PlcAddress is null ? null : rt.Bind.TagDb.ForAddress(t.PlcAddress).FirstOrDefault());
                if (row?.Max is double mx) n = Math.Max(1, Math.Max(((long)Math.Abs(mx)).ToString().Length, row.Min is double mn && mn < 0 ? ((long)Math.Abs(mn)).ToString().Length + 1 : 0));
            }
            catch { }
        }
        return new string('#', n);
    }

    /// <summary>Common VD properties on every element: Enabled, Opacity, Angle, X, Y, Width, Height (literal or binding).
    /// Nothing is applied when the object has neither, so 0.3.x screens render exactly as before.</summary>
    void BindCommon(Canvas c, JsonObject o, int first, List<Action> up)
    {
        var mine = c.Children.Skip(first).ToList();
        if (mine.Count == 0) return;
        SetProp(o, "X", D(o, "x")); SetProp(o, "Y", D(o, "y")); SetProp(o, "Width", D(o, "w", 200)); SetProp(o, "Height", D(o, "h", 48));
        if (S(o, "visibleTag") is null) SetProp(o, "Visible", true);
        void Opacity(double v) { foreach (var ctl in mine) ctl.Opacity = Math.Clamp(v, 0, 100) / 100.0; SetProp(o, "Opacity", v); }
        void Angle(double v) { foreach (var ctl in mine) { ctl.RenderTransformOrigin = RelativePoint.Center; ctl.RenderTransform = new RotateTransform(v); } SetProp(o, "Angle", v); }
        if (Num(o, "opacity") is double op) Opacity(op); else SetProp(o, "Opacity", 100.0);
        if (Num(o, "angle") is double an) Angle(an); else SetProp(o, "Angle", 0.0);
        BindNew(o, "Opacity", v => Opacity(Expr.Num(v)), up);
        BindNew(o, "Angle", v => Angle(Expr.Num(v)), up);
        BindNew(o, "X", v => { foreach (var ctl in mine) Canvas.SetLeft(ctl, Expr.Num(v)); }, up);
        BindNew(o, "Y", v => { foreach (var ctl in mine) Canvas.SetTop(ctl, Expr.Num(v)); }, up);
        BindNew(o, "Width", v => { foreach (var ctl in mine) ctl.Width = Math.Max(0, Expr.Num(v)); }, up);
        BindNew(o, "Height", v => { foreach (var ctl in mine) ctl.Height = Math.Max(0, Expr.Num(v)); }, up);
        // Enabled on non-button elements: 0 or no data = cannot be touched (fail safe). Buttons fold Enabled into their own rule.
        if (S(o, "type") != "button" && NewBinding(o, "Enabled") is string en)
        {
            void Run()
            {
                var v = rt.Bind.Read(en);
                bool on;
                try { on = v is not null && Expr.Truth(v); } catch (ExprNoDataException) { on = false; }
                foreach (var ctl in mine) ctl.IsHitTestVisible = on;
                SetProp(o, "Enabled", on);
            }
            Run(); up.Add(Run);
        }
        else SetProp(o, "Enabled", true);
    }

    /// <summary>honor the Designer's Visible tag on every object type (see Studio500.View.Comms.VisibleBinding).
    /// Applies to the controls this object added to the canvas. Runs before the object's own updater draws the value.</summary>
    void BindVisible(Canvas c, JsonObject o, int first, List<Action> up)
    {
        var tag = VisibleBinding.TagOf(o);
        if (tag is null) return;
        var mine = c.Children.Skip(first).ToList();
        if (mine.Count == 0) return;
        bool bare = Binding.LooksLikeAddress(tag);
        void Apply()
        {
            // Phase 1: the Visible tag may be any binding (tag, system tag, expression). A bare address is the 0.3.4 rule.
            var st = bare ? VisibleBinding.Evaluate(rt.Value(tag), rt.Poller.Quality) : VisibleBinding.EvaluateBinding(rt.Bind.Read(tag));
            bool show = VisibleBinding.IsShown(st);
            foreach (var ctl in mine) ctl.IsVisible = show;
            SetProp(o, "Visible", show);
        }
        Apply();
        up.Add(Apply);
    }

    /// <summary>0.4.4: one object through the same path Render uses (Designer canvas preview shares the runtime renderer).</summary>
    public void RenderObject(Canvas c, JsonObject o, List<Action> up)
    {
        // 0.4.13 Animations on every element: a classic object with a Color Table or State Table is drawn through
        // RenderAnimated. CommonControls apply their tables inside RenderVd. Objects without "animations" take the
        // unchanged path below, so existing projects render exactly as before.
        if (VdObjects.Of(o) is null && VdObjects.HasAnimations(o)) { RenderAnimated(c, o, up); return; }
        int first = c.Children.Count;
        RenderOne(c, o, up);
        BindVisible(c, o, first, up);
        BindCommon(c, o, first, up);
        BindNotInPlc(c, o, up);
    }

    /// <summary>0.4.13: a classic element with Animations (Color Table / State Table, View Designer Help 11.01 Animations
    /// tab). The element is drawn into its own layer from the effective object (the Properties values with the matched
    /// row of each table applied; first match wins, else Default). When a matched row changes the layer is redrawn from
    /// the new effective object, so every renderer honors FillColor, FontColor, LabelColor, Text, Opacity, Visible, X, Y,
    /// Width, Height and Angle without its own code. Read only: table values are read through the binding reader and
    /// nothing here writes. Designer canvas: the preview rows picked in the Animations tab (Default when none).</summary>
    void RenderAnimated(Canvas c, JsonObject o, List<Action> up)
    {
        bool design = ReferenceEquals(win, null);
        var layer = new Canvas { ClipToBounds = false };
        Canvas.SetLeft(layer, 0); Canvas.SetTop(layer, 0);
        if (S(o, "id") is string lid && lid.Length > 0) layer.Tag = lid;
        c.Children.Add(layer);
        string? key = null;
        var inner = new List<Action>();
        void Build(JsonObject eff)
        {
            layer.Children.Clear();
            inner = new List<Action>();
            if (!ReferenceEquals(eff, o)) eff.Remove(VdObjects.AnimKey);
            RenderOne(layer, eff, inner);
            BindVisible(layer, eff, 0, inner);
            BindCommon(layer, eff, 0, inner);
            BindNotInPlc(layer, eff, inner);
            bool visible = eff["visible"] is not JsonValue vv || !vv.TryGetValue<bool>(out var vb) || vb;
            // Designer: Visible off stays on the canvas, dimmed, so it can be selected (same as CommonControls).
            layer.IsVisible = design || visible;
            layer.Opacity = design && !visible ? 0.35 : 1;
            if (S(o, "visibleTag") is null) SetProp(o, "Visible", visible);
        }
        (JsonObject, string) Eval() => design ? VdObjects.EvaluatePreview(o) : VdObjects.Evaluate(o, t => rt.Bind.Read(t));
        var (e0, k0) = Eval();
        key = k0; Build(e0);
        up.Add(() =>
        {
            var (e, k) = Eval();
            if (k != key) { key = k; Build(e); }
            foreach (var a in inner.ToArray()) a();
        });
    }

    void RenderOne(Canvas c, JsonObject o, List<Action> up)
    {
        // 0.4.6 objects placed from the View Designer style Toolbox (CommonControls) draw the View Designer look.
        if (VdObjects.Of(o) is { } vd) { RenderVd(c, o, vd, up); return; }
        switch (S(o, "type"))
        {
            case "panel": Panel(c, o, up); break;
            case "text": Text(c, o, up); break;
            case "indicator": Indicator(c, o, up); break;
            case "numeric": Numeric(c, o, up); break;
            case NumericInputs.Type: NumericInput(c, o, up); break;
            case "state": State(c, o, up); break;
            case "multiState": MultiState(c, o, up); break;
            case "button": Button(c, o, up); break;
            case "image": Picture(c, o, up); break;
            case "ioMonitor": IoMonitor(c, o, up); break;
            case "alarmSummary": AlarmSummary(c, o, up); break;
            case "commsStatus": CommsStatus(c, o, up); break;
            case "issueList": IssueList(c, o); break;
            case "userPanel": UserPanel(c, o, up); break;
            case "rrPrompt": RrPrompt(c, o, up); break;
            case "rrSteps": RrSteps(c, o, up); break;
        }
    }

    // Red Rabbit current prompt (sequences.json redRabbit.prompts, our text naming the plate). Largest text on the screen.
    void RrPrompt(Canvas c, JsonObject o, List<Action> up)
    {
        var rr = rt.Seq?.Rr;
        var sp = new StackPanel { Margin = new Thickness(20, 12), Spacing = 8 };
        var head = T("", Hc.Label, Hc.Muted, FontWeight.Bold);
        var plate = new Border { Background = Hc.Active, Padding = new Thickness(14, 4), HorizontalAlignment = HorizontalAlignment.Left,
            Child = new TextBlock { FontSize = Hc.Value, FontWeight = FontWeight.Bold, Foreground = Hc.BarText } };
        var main = new TextBlock { FontSize = Hc.Prompt, FontWeight = FontWeight.Bold, Foreground = Hc.Live, TextWrapping = TextWrapping.Wrap, LineHeight = Hc.Prompt * 1.25 };
        var rss = new TextBlock { FontSize = Hc.Note, Foreground = Hc.Muted, TextWrapping = TextWrapping.Wrap };
        sp.Children.Add(head); sp.Children.Add(plate); sp.Children.Add(main); sp.Children.Add(rss);
        var b = new Border { Background = Hc.Field, BorderBrush = Hc.Outline, BorderThickness = new Thickness(1), Child = sp };
        Place(c, b, o);
        up.Add(() =>
        {
            bool good = rt.Poller.Quality == Quality.Good;
            Func<string, bool?> bit = rt.Bit;
            var p = rt.Seq?.ActivePrompt(bit);
            bool inRr = rr is not null && rt.Seq!.ActiveLadders(bit).Contains((int)rr["ladder"]!);
            var csfDef = rr?["clearSensorFault"] as JsonObject;
            bool csf = csfDef?["bit"] is JsonNode csfBit && rt.Bit((string)csfBit!) == true;
            var pw = (string?)rr?["promptWord"] ?? "N7:11";
            var n7 = rt.Value(pw);
            if (!good) { head.Text = "NO DATA"; main.Text = "No data from the PLC."; plate.IsVisible = false; rss.Text = ""; return; }
            if (csf && inRr && rt.Seq!.ActivePrompt(bit) is null)
            {
                head.Text = $"{pw} = {n7}" + ((string?)csfDef!["rung"] is string cr ? $"   rung {cr}" : "");
                main.Text = (string?)csfDef["text"] ?? "A sensor is on before the verification started. Clear it.";
                var cpl = (string?)csfDef["plate"] ?? "";
                plate.IsVisible = cpl != ""; ((TextBlock)plate.Child!).Text = cpl; rss.Text = ""; return;
            }
            if (p is null)
            {
                bool req = rt.Bit((string)rr!["enter"]!) == true;
                int lad = (int)rr!["ladder"]!;
                head.Text = inRr ? $"VERIFICATION RUNNING (LAD {lad})   {pw} = {n7}" : req ? $"Verification is requested, but MAIN is not running LAD {lad}" : "Verification is not requested";
                main.Text = inRr ? "Waiting for the verification to start. Press WHY NOT RUNNING? to see which condition is not met."
                    : req ? ((string?)rr["notRunningText"] ?? "The PLC is not running the verification program yet. Press WHY NOT RUNNING?")
                    : ((string?)rr["startText"] ?? "Turn the verification request on to start the verification.");
                plate.IsVisible = false; rss.Text = ""; return;
            }
            head.Text = $"PROMPT {(int)p["n"]!} ({pw} = {n7})   {(string)p["bit"]!}   rung {(string)p["rung"]!}";
            var pl = (string?)p["plate"] ?? "";
            plate.IsVisible = pl != ""; ((TextBlock)plate.Child!).Text = "PLATE " + pl;
            main.Text = (string)p["text"]!;
            rss.Text = "PLC text (RSS): " + (string?)p["rss"];
        });
    }

    // All Red Rabbit prompts in program order, the current one marked with the live bar.
    void RrSteps(Canvas c, JsonObject o, List<Action> up)
    {
        var rr = rt.Seq?.Rr; if (rr is null) return;
        var sp = new StackPanel { Spacing = 2, Margin = new Thickness(8) };
        var rows = new List<(Border b, TextBlock t, string bit)>();
        foreach (var p in ((JsonArray)rr["prompts"]!).OfType<JsonObject>().Take(10))
        {
            var t = new TextBlock { Text = $"{(int)p["n"]!,2}  {((string)p["text"]!).Split('\n')[0]}", FontSize = Hc.Note, Foreground = Hc.Text, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
            var b = new Border { Height = 40, Padding = new Thickness(8, 0), BorderThickness = new Thickness(6, 0, 0, 0), BorderBrush = Brushes.Transparent, Child = t };
            sp.Children.Add(b); rows.Add((b, t, (string)p["bit"]!));
        }
        Place(c, new Border { Background = Hc.Panel, BorderBrush = Hc.PanelBorder, BorderThickness = new Thickness(1), Child = sp }, o);
        up.Add(() =>
        {
            // Highlight only the prompt the PLC is showing (redRabbit.promptWord); the PLC can keep an earlier prompt bit ON.
            var act = (string?)rt.Seq?.ActivePrompt(a => rt.Bit(a))?["bit"];
            foreach (var (b, t, bit) in rows)
            {
                bool on = bit == act;
                b.BorderBrush = on ? Hc.Active : Brushes.Transparent; b.Background = on ? Hc.Field : Brushes.Transparent;
                t.FontWeight = on ? FontWeight.Bold : FontWeight.Normal; t.Foreground = on ? Hc.Live : Hc.Text;
            }
        });
    }

    // r27 group panel (S01 L33-L55): #E4E4E4, 1 px #6E6E6E, square corners, bold title on the panel.
    void Panel(Canvas c, JsonObject o, List<Action> up)
    {
        bool ex = Bo(o, "example");
        var g = new Grid { RowDefinitions = new RowDefinitions("38,*") };
        var hp = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(10, 4, 10, 0), Spacing = 10, VerticalAlignment = VerticalAlignment.Center };
        var title = S(o, "title") ?? "";
        if (ex) title = title.Replace("(NOT CONFIRMED)", "").Trim();
        var ht = T(title, Hc.Section, Hc.Text, FontWeight.Bold);
        ht.VerticalAlignment = VerticalAlignment.Center; ht.TextWrapping = TextWrapping.NoWrap; ht.TextTrimming = TextTrimming.CharacterEllipsis;
        hp.Children.Add(ht);
        if (ex) hp.Children.Add(new Border { Background = Hc.Example, Padding = new Thickness(8, 2), VerticalAlignment = VerticalAlignment.Center,
            Child = new TextBlock { Text = "EXAMPLE, NOT CONFIRMED", FontSize = 12, FontWeight = FontWeight.Bold, Foreground = Hc.BarText } });
        g.Children.Add(hp);
        var b = new Border { Background = Hc.Panel, BorderBrush = ex ? Hc.Example : Hc.PanelBorder, BorderThickness = new Thickness(ex ? 2 : 1), Child = g };
        Place(c, b, o);
        SetProp(o, "Title", title);
        if (Brush(S(o, "fillColor")) is { } fill) b.Background = fill;
        if (Brush(S(o, "fontColor")) is { } pfc) ht.Foreground = pfc;   // 0.4.2: panel title color (dark panels)
        BindNew(o, "Title", v => ht.Text = Expr.Text(v), up, () => ht.Text = "####");
        BindNew(o, "FillColor", v => { if (Brush(v) is { } br) b.Background = br; }, up);
    }

    void Text(Canvas c, JsonObject o, List<Action> up)
    {
        var style = S(o, "style") ?? "label";
        var raw = S(o, "text") ?? "";
        var t = T(Fill(raw), style == "note" ? Hc.Note : Hc.Label, style == "note" ? Hc.Muted : Hc.Text);
        Place(c, t, o);
        if (PopupValues is not null && raw.Contains('{')) up.Add(() => t.Text = Fill(raw));
        SetProp(o, "Text", t.Text);
        if (Brush(S(o, "fontColor")) is { } fc) t.Foreground = fc;
        BindNew(o, "Text", v => t.Text = Expr.Text(v), up, () => t.Text = "####");
        BindNew(o, "FontColor", v => { if (Brush(v) is { } br) t.Foreground = br; }, up);
    }

    readonly Dictionary<string, Bitmap> _picCache = new(StringComparer.OrdinalIgnoreCase);

    void Picture(Canvas c, JsonObject o, List<Action> up)
    {
        var name = S(o, "imageName") ?? "";
        SetProp(o, "ImageName", name);
        bool keep = o["keepAspect"] is not System.Text.Json.Nodes.JsonValue kv || !kv.TryGetValue<bool>(out var ka) || ka;
        // 0.3.9: drawn larger than 128 px, a picture with an @2x companion (the 256 px art) uses it.
        double drawn = Math.Max(D(o, "w", 0), D(o, "h", 0));
        var path = ImageLibrary.ResolveForSize(ImageRoot, name, drawn);
        Control child;
        try
        {
            if (path is null || !File.Exists(path)) child = ImageLoadError(name);
            else
            {
                // 0.4.14: shared per renderer, so a picture-per-state element that flips state (Blink as the Value) does not
                // reread the file each time.
                if (!_picCache.TryGetValue(path, out var bmp)) _picCache[path] = bmp = new Bitmap(path);
                child = Hc.Smooth(new Image { Source = bmp, Stretch = keep ? Stretch.Uniform : Stretch.Fill });
            }
        }
        catch (Exception)
        {
            child = ImageLoadError(name);
        }
        Place(c, child, o);
        // 0.3.8 (#11) State Table: one Image element, the picture picked by bindings.StateValue. Every row's bitmap is
        // preloaded from the project's images/ tree; no data (comms Bad, missing value) shows the Default picture.
        if (StateTables.Read(o) is { } table && (NewBinding(o, StateTables.ValueProp) is not null || StateTables.IsBits(table) || StateTables.IsInteger(table)))
        {
            var cache = new Dictionary<string, Bitmap?>(StringComparer.OrdinalIgnoreCase);
            Bitmap? Load(string n)
            {
                if (cache.TryGetValue(n, out var bmp)) return bmp;
                var pth = ImageLibrary.ResolveForSize(ImageRoot, n, drawn);
                try { bmp = pth is not null && File.Exists(pth) ? new Bitmap(pth) : null; } catch { bmp = null; }
                return cache[n] = bmp;
            }
            foreach (var n in table.Rows.Select(r => r.ImageName).Append(table.Default).Distinct(StringComparer.OrdinalIgnoreCase)) Load(n);
            var img2 = child as Image;
            if (img2 is null && Load(table.Default) is { } first)
            {
                // The static ImageName failed to load but the table has pictures: draw the table instead of the error tile.
                c.Children.Remove(child);
                img2 = Hc.Smooth(new Image { Source = first, Stretch = keep ? Stretch.Uniform : Stretch.Fill });
                Place(c, img2, o);
            }
            if (img2 is not null)
            {
                var target = img2;
                var stateText = NewBinding(o, StateTables.ValueProp);
                object? ReadOne(string expr)
                {
                    try { return expr.StartsWith("::", StringComparison.Ordinal) || !Binding.LooksLikeAddress(expr) ? rt.Bind.Read(expr) : rt.Value(expr); }
                    catch (ExprNoDataException) { return null; }
                    catch { return null; }
                }
                void Run()
                {
                    string n;
                    object? v = null;
                    if (StateTables.IsBits(table)) n = StateTables.PickBits(table, ReadOne);
                    else
                    {
                        var src = StateTables.IsInteger(table) && !string.IsNullOrWhiteSpace(table.Source) ? table.Source : stateText;
                        if (src is not null) v = ReadOne(src);
                        SetProp(o, StateTables.ValueProp, v);
                        n = StateTables.Pick(table, v);
                    }
                    SetProp(o, "ImageName", n);
                    if (Load(n) is { } bmp && !ReferenceEquals(target.Source, bmp)) target.Source = bmp;
                }
                Run();
                up.Add(Run);
            }
            return;
        }
        // ImageName binding: switch between project pictures. Only files inside the project's images/ tree are loaded.
        if (NewBinding(o, "ImageName") is not null && child is Image img)
        {
            var cache = new Dictionary<string, Bitmap?>(StringComparer.OrdinalIgnoreCase);
            BindNew(o, "ImageName", v =>
            {
                var n = Expr.Text(v);
                if (!cache.TryGetValue(n, out var bmp))
                {
                    var pth = ImageLibrary.ResolveForSize(ImageRoot, n, drawn);
                    try { bmp = pth is not null && File.Exists(pth) ? new Bitmap(pth) : null; } catch { bmp = null; }
                    cache[n] = bmp;
                }
                if (bmp is not null) img.Source = bmp;
            }, up);
        }
    }

    // Internal error path only (corrupt or unexpectedly missing file). Not a normal authoring state:
    // Save, Test Run, and Publish refuse a project that references a missing image.
    static Control ImageLoadError(string name)
    {
        var x = new Canvas();
        x.Children.Add(new Avalonia.Controls.Shapes.Line { StartPoint = new Point(8, 8), EndPoint = new Point(88, 88), Stroke = Hc.P1, StrokeThickness = 4 });
        x.Children.Add(new Avalonia.Controls.Shapes.Line { StartPoint = new Point(88, 8), EndPoint = new Point(8, 88), Stroke = Hc.P1, StrokeThickness = 4 });
        var label = new TextBlock { Text = "Image error" + (string.IsNullOrEmpty(name) ? "" : ": " + name), FontSize = Hc.Small, Foreground = Hc.Text, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(4), VerticalAlignment = VerticalAlignment.Bottom };
        var g = new Grid();
        g.Children.Add(new Border { Background = Hc.HelpArea, BorderBrush = Hc.P1, BorderThickness = new Thickness(2), Child = x });
        g.Children.Add(label);
        return g;
    }

    Border Cell(out Grid g, string cols)
    {
        g = new Grid { ColumnDefinitions = new ColumnDefinitions(cols), Margin = new Thickness(12, 4) };
        // r27 lamps and values sit directly on the panel (S01 L215-L289): no cell box.
        return new Border { Background = Brushes.Transparent, Child = g };
    }

    /// <summary>Label binding (indicator, numeric, state): replaces the caption's first line.</summary>
    void BindLabel(JsonObject o, StackPanel ls, List<Action> up)
    {
        var first = ls.Children.OfType<TextBlock>().First();
        SetProp(o, "Label", first.Text);
        BindNew(o, "Label", v => first.Text = Expr.Text(v), up, () => first.Text = "####");
    }

    static object? SafeTruth(object v) { try { return Expr.Truth(v); } catch (ExprNoDataException) { return null; } }

    StackPanel LabelStack(string label, string address, JsonObject? o = null)
    {
        var sp = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        // 0.4.2: optional labelColor (label and caption text) so labels read on a dark panel; unset keeps the panel default.
        var lc = o is null ? null : Brush(S(o, "labelColor"));
        sp.Children.Add(new TextBlock { Text = label, FontSize = Hc.Label, Foreground = lc ?? Hc.Text, TextTrimming = TextTrimming.CharacterEllipsis });
        sp.Children.Add(new TextBlock { Text = address, FontSize = Hc.Small, Foreground = lc ?? Hc.Muted, Opacity = lc is null ? 1 : 0.8, FontFeatures = FontFeatureCollection.Parse("tnum") });
        return sp;
    }

    void Indicator(Canvas c, JsonObject o, List<Action> up)
    {
        var src = ValueSrc(o);
        var b = Cell(out var g, "34,*,Auto");
        var sq = new Rectangle { Width = 22, Height = 22, Stroke = Hc.IndOutline, StrokeThickness = 1, VerticalAlignment = VerticalAlignment.Center };
        g.Children.Add(sq);
        var ls = LabelStack(Label(o), src.Caption, o); Grid.SetColumn(ls, 1); g.Children.Add(ls);
        BindLabel(o, ls, up);
        var st = new TextBlock { FontSize = Hc.Label, FontWeight = FontWeight.Bold, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) };
        Grid.SetColumn(st, 2); g.Children.Add(st);
        bool abnormal = Bo(o, "abnormal");
        // 0.4.2: optional fill / font color for the indicator box. Weekend V13: with no fill of its own, the box follows the
        // screen: the light r27 field on a light screen (older projects look unchanged), the theme widget fill on a dark
        // screen, with light label, caption and state text, instead of the legacy white box.
        bool themedBox = Brush(S(o, "fillColor")) is null && !Hc.ScreenIsLight;
        IBrush boxFill = Brush(S(o, "fillColor")) ?? (themedBox ? Hc.WFill : Hc.Field);
        IBrush? boxFont = Brush(S(o, "fontColor"));
        IBrush liveText = themedBox ? Hc.WText : Hc.Live, mutedText = themedBox ? Hc.WMuted : Hc.Muted;
        if (themedBox && Brush(S(o, "labelColor")) is null)
        {
            var lbls = ls.Children.OfType<TextBlock>().ToList();
            if (lbls.Count > 0) lbls[0].Foreground = Hc.WText;
            if (lbls.Count > 1) lbls[1].Foreground = Hc.WMuted;
        }
        Place(c, b, o);
        b.Cursor = new Cursor(StandardCursorType.Hand);
        if (src.Address is string pa) b.PointerPressed += (_, _) => Popups.Point(rt, win, pa);
        up.Add(() =>
        {
            var raw = src.Get();
            object? v = raw is bool || raw is null || raw is string ? raw : SafeTruth(raw);
            SetProp(o, "Value", v);
            if (v is not bool on)
            { sq.Fill = Hc.IndOff; st.Text = "?"; st.Foreground = boxFont ?? mutedText; b.Background = boxFill; return; }
            sq.Fill = on ? Hc.IndOn : Hc.IndOff;
            st.Text = on ? "ON" : "OFF";
            st.Foreground = boxFont ?? liveText;
            b.Background = abnormal && on ? Hc.Manual : boxFill;
            if (abnormal && on) { st.Foreground = Hc.BarText; st.Text = "ON  MAN"; b.Background = Hc.Manual; }
        });
    }

    void Numeric(Canvas c, JsonObject o, List<Action> up)
    {
        var src = ValueSrc(o);
        bool big = S(o, "size") == "large";
        var b = Cell(out var g, "*,Auto");
        if (big) { g.ColumnDefinitions = new ColumnDefinitions("*"); g.RowDefinitions = new RowDefinitions("Auto,*"); }
        var ls = LabelStack(Label(o), src.Caption, o);
        BindLabel(o, ls, up);
        g.Children.Add(ls);
        var val = new TextBlock { FontSize = big ? Hc.Big : Hc.Value, FontWeight = FontWeight.Bold, Foreground = Hc.Live, FontFeatures = FontFeatureCollection.Parse("tnum"),
            HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
        // r27 NumericDisplay (S01 L115): #E4E4E4 fill, #6E6E6E border, bold live text, right aligned.
        var vb = new Border { Background = Hc.Panel, BorderBrush = Hc.Outline, BorderThickness = new Thickness(1), Padding = new Thickness(10, 2), MinWidth = big ? 200 : 96,
            HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center, Child = val };
        if (big) Grid.SetRow(vb, 1); else Grid.SetColumn(vb, 1);
        g.Children.Add(vb);
        var units = S(o, "units");
        Place(c, b, o);
        ApplyNumericChrome(vb, o);
        if (Brush(S(o, "fontColor")) is { } fc) val.Foreground = fc;
        up.Add(() =>
        {
            var v = src.Get();
            SetProp(o, "Value", v);
            val.Text = NumericFormat.Display(v, o, units, Hashes, x => x is float f ? f.ToString("0.###") : x is double d ? Expr.Text(d) : x.ToString() ?? "");
        });
        BindNew(o, "FontColor", v => { if (Brush(v) is { } br) val.Foreground = br; }, up);
    }

    /// <summary>Numeric Input (0.3.9, #7 / #18): the value in a field with a blue input edge; a tap opens the keypad. Below the
    /// object's Min role a tap opens LOG ON. A target the write check refuses (for example a .PRE whose tags.json row is not
    /// writable) shows READ ONLY and opens nothing. No comms: NO COMMS, nothing opens.</summary>
    void NumericInput(Canvas c, JsonObject o, List<Action> up)
    {
        var target = S(o, "tag") ?? "";
        var src = target.Length > 0 ? ValueSrc(o) : new Src(() => null, "(no tag)", null);
        var b = Cell(out var g, "*,Auto");
        var ls = LabelStack(Label(o), src.Caption, o);
        BindLabel(o, ls, up);
        var reason = new TextBlock { FontSize = Hc.Small, Foreground = Hc.Muted };
        ls.Children.Add(reason);
        g.Children.Add(ls);
        var val = new TextBlock { FontSize = Hc.Value, FontWeight = FontWeight.Bold, Foreground = Hc.Live, FontFeatures = FontFeatureCollection.Parse("tnum"),
            HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
        var vb = new Border { Background = Hc.Panel, BorderBrush = Hc.Active, BorderThickness = new Thickness(1, 1, 1, 4), Padding = new Thickness(10, 2), MinWidth = 110,
            HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center, Child = val };
        Grid.SetColumn(vb, 1); g.Children.Add(vb);
        Place(c, b, o);
        ApplyNumericChrome(vb, o);
        if (Brush(S(o, "fontColor")) is { } fc) val.Foreground = fc;
        var units = S(o, "units");
        int minRole = NumericInputs.MinRole(o);
        bool isPlc = target.Length > 0 && (Binding.LooksLikeAddress(target) || rt.Bind.ResolveWrite(target).PlcAddress is not null);
        string? Refused()
        {
            if (target.Length == 0) return "no tag";
            var t = rt.Bind.ResolveWrite(target);
            return rt.Bind.CheckWrite(t, int.MaxValue, rt.Policy);
        }
        var refused = Refused();
        object? cur = null;
        string state = "";
        void Update()
        {
            cur = target.Length == 0 ? null : src.Get();
            SetProp(o, "Value", cur);
            val.Text = NumericFormat.Display(cur, o, units, Hashes, x => x is float f ? f.ToString("0.###") : x is double d ? Expr.Text(d) : x.ToString() ?? "");
            state = refused is not null ? "READ ONLY" : isPlc && rt.Poller.Quality != Quality.Good ? "NO COMMS" : rt.Role < minRole ? "LOGIN: " + (rt.Project.Station.Roles.FirstOrDefault(r => r.Level == minRole)?.Name ?? minRole.ToString()) : "TAP TO CHANGE";
            reason.Text = state;
            vb.BorderBrush = state == "TAP TO CHANGE" ? Hc.Active : Hc.Outline;
            SetProp(o, "InputState", state);
        }
        Update();
        up.Add(Update);
        if (refused is not null) ToolTip.SetTip(b, "Read only: " + refused);
        b.PointerPressed += (_, _) => Press();
        void Press()
        {
            Update();
            if (state == "TAP TO CHANGE") Popups.Keypad(rt, win, o, cur);
            else if (state.StartsWith("LOGIN")) Popups.Pin(rt, win, () => { win.Navigate(win.CurrentScreen); if (rt.Role >= minRole) Popups.Keypad(rt, win, o, cur); });
        }
        TapActions[S(o, "id") ?? ""] = Press;
    }

    /// <summary>Tap handlers by object id (self tests drive a Numeric Input without a pointer).</summary>
    public readonly Dictionary<string, Action> TapActions = new(StringComparer.Ordinal);

    string StateDetail(string table, short code)
    {
        if (!rt.States.TryGetValue(table, out var t) || !t.TryGetProperty("values", out var vals)) return "";
        if (!vals.TryGetProperty(code.ToString(), out var rungs)) return "not set by any rung";
        var list = rungs.EnumerateArray().Select(x => x.GetString()!.Split(' ')[0]).ToList();
        return "set at " + string.Join(", ", list.Take(4)) + (list.Count > 4 ? $" +{list.Count - 4}" : "");
    }

    void State(Canvas c, JsonObject o, List<Action> up)
    {
        var src = ValueSrc(o);
        var tag = S(o, "tag")!;
        var table = S(o, "table") ?? tag;
        var b = Cell(out var g, "*,Auto");
        var ls = LabelStack(Label(o), src.Caption, o);
        BindLabel(o, ls, up);
        var detail = new TextBlock { FontSize = Hc.Small, Foreground = Hc.Muted };
        // Short rows (under 64 px) keep the detail in a tooltip so the bigger type does not overlap.
        if ((double?)o["h"] is double hh && hh < 64) ToolTip.SetTip(b, detail); else ls.Children.Add(detail);
        g.Children.Add(ls);
        var val = new TextBlock { FontSize = Hc.Value, FontWeight = FontWeight.Bold, Foreground = Hc.Live, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Right };
        var vb = new Border { Background = Hc.Panel, BorderBrush = Hc.Outline, BorderThickness = new Thickness(1), Padding = new Thickness(10, 2), MinWidth = 120, VerticalAlignment = VerticalAlignment.Center, Child = val };
        Grid.SetColumn(vb, 1); g.Children.Add(vb);
        Place(c, b, o);
        up.Add(() =>
        {
            var raw = src.Get();
            SetProp(o, "Value", raw);
            short? code = raw is short sv ? sv : raw is double or int or float ? (short?)Math.Clamp(Math.Truncate(Expr.Num(raw)), short.MinValue, short.MaxValue) : null;
            if (code is short v) { val.Text = "Code " + v; detail.Text = StateDetail(table, v) + "  (code text: placeholder)"; }
            else { val.Text = "####"; detail.Text = ""; }
        });
    }

    void MultiState(Canvas c, JsonObject o, List<Action> up)
    {
        var states = (o["states"] as JsonArray)!.OfType<JsonObject>().Select(x => S(x, "tag")!).ToList();
        var b = new Border { Background = Hc.Panel, BorderBrush = Hc.Outline, BorderThickness = new Thickness(1) };
        var sp = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(18, 0) };
        var main = new TextBlock { FontSize = 30, FontWeight = FontWeight.Bold, Foreground = Hc.Live, TextTrimming = TextTrimming.CharacterEllipsis };
        var sub = new TextBlock { FontSize = Hc.Small, Foreground = Hc.Muted };
        sp.Children.Add(main); sp.Children.Add(sub); b.Child = sp;
        Place(c, b, o);
        var none = S(o, "noneText") ?? "NONE";
        up.Add(() =>
        {
            if (rt.Poller.Quality != Quality.Good) { main.Text = "####"; sub.Text = ""; return; }
            var on = states.FirstOrDefault(t => rt.Bool(t));
            main.Text = on is null ? none : rt.Tag(on)?.Name ?? on;
            main.Foreground = on is null ? Hc.Muted : Hc.Live;
            b.BorderBrush = on is null ? Hc.Outline : Hc.Active;
            b.BorderThickness = new Thickness(on is null ? 1 : 6, 1, 1, 1);
            sub.Text = on is null ? "B3:69/0-7 all off" : on + "  (latched in LAD 2 rungs 9-16)";
        });
    }

    public static Border MakeButtonShell(double w, double h, string text, string? sub, JsonObject? style = null, bool pressed = false, bool chrome = false)
    {
        var sp = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center, Spacing = 2 };
        sp.Children.Add(new TextBlock { Text = text, FontSize = w < 200 ? 15 : Hc.ButtonText, FontWeight = FontWeight.Bold, Foreground = Hc.Text, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(8, 0) });
        if (sub is not null) sp.Children.Add(new TextBlock { Text = sub, FontSize = Hc.Small, Foreground = Hc.Muted, TextAlignment = TextAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center, TextWrapping = TextWrapping.Wrap });
        var b = new Border { Width = w, Height = Math.Max(h, 48), Background = Hc.Button, BorderBrush = Hc.ButtonBorder, Child = sp, Cursor = new Cursor(StandardCursorType.Hand) };
        ApplyButtonChrome(b, style, pressed);
        if (chrome)
        {
            // 0.4.3: themed runtime chrome button (VIEW, I/O monitor modules), not a project button.
            b.Background = Hc.HdrFill; b.BorderBrush = Hc.HdrBorder; b.BoxShadow = new BoxShadows();
            foreach (var tb in sp.Children.OfType<TextBlock>()) tb.Foreground = tb.FontWeight == FontWeight.Bold ? Hc.HdrText : Hc.WMuted;
        }
        return b;
    }

    static void ApplyNumericChrome(Border box, JsonObject o)
    {
        bool custom = o["fillColor"] is not null || o["borderThickness"] is not null || o["cornerRadius"] is not null || o["bevel3d"] is not null;
        if (Brush(S(o, "fillColor")) is { } fill) box.Background = fill;
        if (!custom) return;
        ApplyButtonChrome(box, o, pressed: false, fill: Brush(S(o, "fillColor")));
    }

    public static void ApplyButtonChrome(Border shell, JsonObject? o, bool pressed, IBrush? fill = null)
    {
        int border = o is null ? ButtonChrome.DefaultBorder : ButtonChrome.BorderThickness(o);
        int radius = o is null ? ButtonChrome.DefaultRadius : ButtonChrome.CornerRadius(o);
        bool bevel = o is null ? ButtonChrome.DefaultBevel : ButtonChrome.Bevel3d(o);
        shell.CornerRadius = new CornerRadius(radius);
        if (shell.BorderThickness.Left <= 2) shell.BorderThickness = new Thickness(border);
        shell.BorderBrush = Hc.ButtonBorder;
        if (fill is not null) shell.Background = fill;
        else if (pressed) shell.Background = Hc.ButtonPressed;
        if (bevel)
        {
            var light = Color.FromArgb((byte)(pressed ? 80 : 200), 255, 255, 255);
            var dark = Color.FromArgb((byte)(pressed ? 160 : 120), 0, 0, 0);
            int ox = pressed ? 1 : -1, oy = pressed ? 1 : -1;
            shell.BoxShadow = new BoxShadows(
                new BoxShadow { OffsetX = ox, OffsetY = oy, Blur = 0, Spread = 0, Color = light },
                [new BoxShadow { OffsetX = -ox, OffsetY = -oy, Blur = pressed ? 0 : 1, Spread = 0, Color = dark }]);
        }
        else shell.BoxShadow = new BoxShadows();
    }

    /// <summary>Pressed inset fill: darken a solid color so a custom fill stays visible; otherwise the stock pressed gray.</summary>
    public static IBrush PressedFill(IBrush fill)
    {
        if (fill is ISolidColorBrush s)
            return new SolidColorBrush(Color.FromArgb(s.Color.A, (byte)(s.Color.R * 3 / 4), (byte)(s.Color.G * 3 / 4), (byte)(s.Color.B * 3 / 4)));
        return Hc.ButtonPressed;
    }

    void Button(Canvas c, JsonObject o, List<Action> up)
    {
        var text = S(o, "text") ?? Label(o);
        var sub = S(o, "subText");
        bool ex = Bo(o, "example"), disabled = Bo(o, "disabled");
        var flag = S(o, "flag");
        var w = D(o, "w", 200); var h = D(o, "h", 64);
        var grid = new Grid { RowDefinitions = new RowDefinitions("*,Auto") };
        var shell = MakeButtonShell(w, h, text, sub, o);
        var inner = shell.Child!; shell.Child = null;
        grid.Children.Add(inner);
        var textTb = (inner as StackPanel)?.Children.OfType<TextBlock>().FirstOrDefault();
        SetProp(o, "Text", text);
        BindNew(o, "Text", v => { if (textTb is not null) textTb.Text = Expr.Text(v); SetProp(o, "Text", Expr.Text(v)); }, up);
        IBrush? fillLit = Brush(S(o, "fillColor")), fontLit = Brush(S(o, "fontColor"));
        var fillB = NewBinding(o, "FillColor"); var fontB = NewBinding(o, "FontColor");
        // 0.3.12.7: static fillColor / fontColor (and a live binding when it has a color) always win over the
        // type default. A bound color that has no data (offline) falls back to the static color, not the hatch.
        // style "command" is only a Toolbox default; it must not replace these colors.
        IBrush? BoundColor(string? expr)
        {
            if (expr is null) return null;
            try { return Brush(rt.Bind.Read(expr)); }
            catch (ExprNoDataException) { return null; }
            catch { return null; }
        }
        IBrush Fill() => BoundColor(fillB) ?? fillLit ?? Hc.Button;
        IBrush Font() => BoundColor(fontB) ?? fontLit ?? Hc.Text;
        if (fillLit is not null) shell.Background = fillLit;
        if (fontLit is not null && textTb is not null) textTb.Foreground = fontLit;
        var stateBar = new Border { Height = 24, CornerRadius = new CornerRadius(0, 0, 2, 2), Child = new TextBlock { FontSize = 12, FontWeight = FontWeight.Bold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } };
        Grid.SetRow(stateBar, 1);
        grid.Children.Add(stateBar);
        shell.Child = grid;
        if (ex) { shell.BorderBrush = Hc.Example; shell.BorderThickness = new Thickness(2.5); }
        var outer = new Panel();
        outer.Children.Add(shell);
        if (ex) outer.Children.Add(new Border { Background = Hc.Example, CornerRadius = new CornerRadius(0, 3, 0, 3), Padding = new Thickness(6, 1), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Child = new TextBlock { Text = "EXAMPLE", FontSize = 10, FontWeight = FontWeight.Bold, Foreground = Hc.BarText } });
        // NO JSR flag: neutral tag (yellow is for alarms only, std r3 1).
        if (flag is not null) outer.Children.Add(new Border { Background = Hc.Bar, CornerRadius = new CornerRadius(3, 0, 3, 0), Padding = new Thickness(6, 1), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Child = new TextBlock { Text = "NO JSR", FontSize = 11, FontWeight = FontWeight.Bold, Foreground = Hc.BarText } });
        Place(c, outer, o);
        ToolTip.SetTip(outer, flag ?? sub);

        var enableTag = S(o, "enableTag");
        // enableWhen = PLC conditions without which the PLC would undo the write (for example a rung that unlatches a bit when no job is selected).
        var enableWhen = (o["enableWhen"] as JsonArray)?.OfType<JsonArray>().Select(g => g.Select(x => (string)x!).ToList()).ToList();
        var enableReason = S(o, "enableReason") ?? "WAITING: PLC conditions";
        var indTag = S(o, "indicatorTag");
        int minRole = WidgetSecurity.EffectiveMinRole(o);
        bool enabled = false, pressed = false;
        var pressVis = new ButtonPressState();
        var events = o["events"] as JsonObject;
        bool active0() => indTag is not null && rt.Bool(indTag);

        void Run(string ev)
        {
            if (events?[ev] is not JsonArray acts) return;
            foreach (var a in acts.OfType<JsonObject>()) Actions.Run(rt, win, a);
        }
        long pressedAt = 0;
        DispatcherTimer? holdTimer = null;
        // Visual fill / font are independent of PLC write capability when the object actually has a color
        // (0.3.12.7). Offline / unbound / NO COMMS still shows static, bound, or multi-state colors.
        // Buttons with no color of their own keep the previous hatch + disabled text when they cannot write.
        // Only the object's disabled flag forces the hatch even when a color is set.
        bool CustomLook() => fillLit is not null || fontLit is not null || fillB is not null || fontB is not null || ButtonStates.Read(o).Count > 0;
        IBrush AppearanceFill() => disabled || (!enabled && !CustomLook()) ? Hc.Disabled : Fill();
        IBrush AppearanceFont() => disabled || (!enabled && !CustomLook()) ? Hc.DisabledText : Font();
        void Paint(bool down) { ApplyButtonChrome(shell, o, down, down ? PressedFill(AppearanceFill()) : AppearanceFill()); }
        shell.PointerPressed += (_, e) =>
        {
            // 0.3.12.6: the inset / holdMs animation is independent of PLC comms and of whether a write tag is bound.
            // A PIN prompt still runs when security is actually enabled. Writes run only when CanWrite is true.
            if (disabled) return;
            if (WidgetSecurity.RequiresPin(minRole, rt.Role, disabled)) { Popups.Pin(rt, win, null); return; }
            if (!ButtonPress.CanAnimate(disabled, minRole, rt.Role)) return;
            holdTimer?.Stop(); holdTimer = null;
            long now = Environment.TickCount64;
            pressVis.Down(now);
            pressed = true; pressedAt = now; Paint(true); e.Pointer.Capture(shell);
            if (enabled) Run("press");
        };
        void Release(bool click = false)
        {
            if (!pressed) return;
            int hold = ButtonChrome.HoldMs(o);
            long now = Environment.TickCount64;
            long left = pressVis.Up(now, hold);
            pressed = pressVis.Pressed; // stays visually pressed until holdMs elapses
            bool write = enabled;
            void Up()
            {
                pressVis.HoldElapsed();
                pressed = false;
                Paint(false);
                if (write) Run("release");
                // 0.4.2: the Designer authors click (Navigate, Open popup). Run it on a full click (pressed and released over
                // the button). Navigation needs no PLC comms; a click that writes a tag needs the same rights as a press.
                if (click && !disabled && ClickEvents.ClickToRun(o) is { } acts && (write || !ClickEvents.HasWrite(acts)))
                    foreach (var a in acts.OfType<JsonObject>()) Actions.Run(rt, win, a);
            }
            if (left > 0)
            {
                // release write (if any) happens after the visual hold, matching the previous holdMs behavior
                holdTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(left) };
                holdTimer.Tick += (_, _) => { holdTimer?.Stop(); holdTimer = null; Up(); };
                holdTimer.Start();
            }
            else Up();
        }
        shell.PointerReleased += (_, e) => Release(new Rect(shell.Bounds.Size).Contains(e.GetPosition(shell)));
        shell.PointerCaptureLost += (_, _) => Release();
        // if the Visible tag hides a button while it is held, run its release actions now (a momentary bit goes back to 0).
        outer.PropertyChanged += (_, e) => { if (e.Property == Visual.IsVisibleProperty && !outer.IsVisible) Release(); };

        var reasonTb = (TextBlock)stateBar.Child!;
        up.Add(() =>
        {
            bool good = rt.Poller.Quality == Quality.Good;
            bool windowOpen = enableTag is null || rt.Bool(enableTag);
            bool plcOk = enableWhen is null || enableWhen.All(g => g.Any(rt.Bool)) || (indTag is not null && rt.Bool(indTag));
            enabled = !disabled && good && rt.Role >= minRole && windowOpen && plcOk;
            var states = ButtonStates.Read(o);
            var ind = ButtonStates.IndicatorTag(o);
            IBrush fillNow = AppearanceFill();
            IBrush fontNow = AppearanceFont();
            if (states.Count > 0 && !disabled)
            {
                object? sv = null;
                if (ind is not null)
                {
                    try { sv = ind.StartsWith("::", StringComparison.Ordinal) || !Binding.LooksLikeAddress(ind) ? rt.Bind.Read(ind) : rt.Value(ind); }
                    catch (ExprNoDataException) { sv = null; }
                    catch { sv = null; }
                }
                int idx = DesignerPreview
                    ? Math.Clamp(o["previewState"] is JsonValue pv && pv.TryGetValue<int>(out var psi) ? psi : 0, 0, states.Count - 1)
                    : ButtonStates.ResolveIndex(states, sv);
                var st = states[idx];
                if (!string.IsNullOrWhiteSpace(st.Text) && textTb is not null) textTb.Text = st.Text;
                if (Brush(st.Bg) is { } sbg) fillNow = sbg;
                if (Brush(st.Fg) is { } sfg) fontNow = sfg;
                if (!DesignerPreview && ButtonStates.BlinkPhase(st, (Environment.TickCount64 / 500) % 2 == 0) && fillNow is ISolidColorBrush sc)
                    fillNow = new SolidColorBrush(Color.FromArgb(sc.Color.A, (byte)(sc.Color.R / 2), (byte)(sc.Color.G / 2), (byte)(sc.Color.B / 2)));
            }
            if (!pressed) ApplyButtonChrome(shell, o, false, fillNow);
            foreach (var tb in inner is StackPanel isp ? isp.Children.OfType<TextBlock>().Take(1) : []) tb.Foreground = fontNow;
            SetProp(o, "Enabled", enabled); SetProp(o, "Active", active0());
            bool active = indTag is not null && rt.Bool(indTag);
            shell.BorderBrush = active ? Hc.Active : ex ? Hc.Example : Hc.ButtonBorder;
            // Keep the object's chrome border; an active indicator only thickens the left edge, it does not
            // wipe a user-set borderThickness back to 1.
            // Honor a stored borderThickness; if the key is missing, keep the historical 1 px (6 px when active)
            // so existing screens do not change.
            bool hasBorder = o["borderThickness"] is JsonValue;
            int chromeBorder = hasBorder ? ButtonChrome.BorderThickness(o) : 1;
            if (active) shell.BorderThickness = new Thickness(Math.Max(6, hasBorder ? ButtonChrome.BorderThickness(o) : 6), Math.Max(2, hasBorder ? ButtonChrome.BorderThickness(o) : 2), Math.Max(2, hasBorder ? ButtonChrome.BorderThickness(o) : 2), Math.Max(2, hasBorder ? ButtonChrome.BorderThickness(o) : 2));
            else if (ex) shell.BorderThickness = new Thickness(2.5);
            else shell.BorderThickness = new Thickness(chromeBorder);
            if (active) { stateBar.Background = Hc.Active; reasonTb.Foreground = Hc.BarText; reasonTb.Text = "ACTIVE  " + indTag; }
            else
            {
                stateBar.Background = Brushes.Transparent; reasonTb.Foreground = Hc.Muted;
                reasonTb.Text = disabled ? "DISABLED: no PLC subroutine" : !good ? "NO COMMS" : rt.Role < minRole ? "LOGIN: " + (rt.Project.Station.Roles.FirstOrDefault(r => r.Level == minRole)?.Name ?? "") : !windowOpen ? "WAITING: " + enableTag + " off" : !plcOk ? enableReason : "";
            }
            stateBar.IsVisible = active || !string.IsNullOrEmpty(reasonTb.Text);
        });
    }

    void IoMonitor(Canvas c, JsonObject o, List<Action> up)
    {
        var mods = (o["modules"] as JsonArray)!.OfType<JsonObject>().ToList();
        int sel = 0;
        var root = new Grid { ColumnDefinitions = new ColumnDefinitions("300,16,*") };
        var left = new StackPanel { Spacing = 8 };
        var right = new Grid { RowDefinitions = new RowDefinitions("56,*,40") };
        Grid.SetColumn(right, 2);
        root.Children.Add(left); root.Children.Add(right);
        var head = new StackPanel(); right.Children.Add(head);
        var tiles = new UniformGrid { Columns = 4, Rows = 4 }; Grid.SetRow(tiles, 1); right.Children.Add(tiles);
        var note = T(S(o, "note") ?? "", Hc.Note, Hc.ScreenMuted); Grid.SetRow(note, 2); right.Children.Add(note);
        var modButtons = new List<Border>();
        List<(Rectangle sq, TextBlock st, Border tile, string addr, bool used)> pts = [];
        void Build()
        {
            var m = mods[sel];
            head.Children.Clear();
            head.Children.Add(T(S(m, "name")!, 20, Hc.ScreenText, FontWeight.Bold));
            head.Children.Add(T(S(m, "catalog") + "   " + ((string)m["word"]!).Replace(".", " word ") , 13, Hc.ScreenMuted));
            tiles.Children.Clear(); pts.Clear();
            var word = (string)m["word"]!;
            for (int i = 0; i < 16; i++)
            {
                var addr = word + "/" + i;
                var td = rt.Tag(addr);
                bool exists = i < (int)D(m, "points", 16);
                var tile = new Border { Margin = new Thickness(3), BorderBrush = Hc.WBorder, BorderThickness = new Thickness(1), Background = exists ? Hc.WTile : Hc.WTileOff, Padding = new Thickness(8, 6), Cursor = new Cursor(StandardCursorType.Hand) };
                if (exists) { var pa = addr; tile.PointerPressed += (_, _) => Popups.Point(rt, win, pa); }
                var g = new Grid { ColumnDefinitions = new ColumnDefinitions("26,*,Auto"), RowDefinitions = new RowDefinitions("Auto,*") };
                var sq = new Rectangle { Width = 20, Height = 20, Stroke = Hc.WBorder, StrokeThickness = 1, Fill = Hc.WOff };
                var num = T("/" + i, 14, Hc.WText, FontWeight.Bold); Grid.SetColumn(num, 1);
                var st = new TextBlock { FontSize = 13, FontWeight = FontWeight.Bold }; Grid.SetColumn(st, 2);
                var desc = T(exists ? td?.Name ?? "(no description)" : "(no point)", 12, td is null || td.Unused ? Hc.WMuted : Hc.WText);
                desc.MaxLines = 3; desc.TextTrimming = TextTrimming.CharacterEllipsis;
                if (td is { Unused: true }) desc.Text += "  [no rung]";
                Grid.SetRow(desc, 1); Grid.SetColumnSpan(desc, 3);
                g.Children.Add(sq); g.Children.Add(num); g.Children.Add(st); g.Children.Add(desc);
                tile.Child = g;
                tiles.Children.Add(tile);
                if (exists) pts.Add((sq, st, tile, addr, td is { Unused: false }));
            }
            for (int k = 0; k < modButtons.Count; k++)
            {
                modButtons[k].Background = k == sel ? Hc.TabSel : Hc.HdrFill;
                modButtons[k].BorderBrush = k == sel ? Hc.WOn : Hc.TabBorder;
                modButtons[k].BorderThickness = new Thickness(k == sel ? 6 : 1, 1, 1, 1);
            }
        }
        for (int k = 0; k < mods.Count; k++)
        {
            var mb = MakeButtonShell(300, 80, S(mods[k], "name")!, S(mods[k], "catalog"), null, false, chrome: true);
            var idx = k;
            mb.PointerPressed += (_, _) => { sel = idx; Build(); win.Refresh(); };
            modButtons.Add(mb); left.Children.Add(mb);
        }
        Build();
        var host = new Border { Child = root };
        Place(c, host, o);
        up.Add(() =>
        {
            var m = mods[sel];
            var wv = rt.Value((string)m["word"]!);
            foreach (var (sq, st, tile, addr, used) in pts)
            {
                if (wv is not short w || rt.Poller.Quality != Quality.Good) { sq.Fill = Hc.WTileOff; st.Text = "?"; continue; }
                int bit = int.Parse(addr[(addr.LastIndexOf('/') + 1)..]);
                bool on = ((w >> bit) & 1) == 1;
                sq.Fill = on ? Hc.WOn : Hc.WOff;
                st.Text = on ? "ON" : "OFF"; st.Foreground = Hc.WText;
            }
        });
    }

    void AlarmSummary(Canvas c, JsonObject o, List<Action> up)
    {
        var sp = new StackPanel { Spacing = 4 };
        var hdr = new Grid { ColumnDefinitions = new ColumnDefinitions("70,110,*,380,110"), Background = Hc.WHead, Height = 40 };
        string[] cols = ["PRI", "TIME", "MESSAGE", "SOURCE", "STATE"];
        for (int i = 0; i < cols.Length; i++) { var t = T(cols[i], 15, Hc.WHeadText, FontWeight.Bold); t.VerticalAlignment = VerticalAlignment.Center; t.Margin = new Thickness(10, 0); Grid.SetColumn(t, i); hdr.Children.Add(t); }
        var rows = new StackPanel { Spacing = 4 };
        sp.Children.Add(hdr); sp.Children.Add(new ScrollViewer { Content = rows, Height = D(o, "h") - 40 });
        var host = new Border { Background = Hc.WFill, BorderBrush = Hc.WBorder, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(Hc.Radius), Child = sp, ClipToBounds = true };
        Place(c, host, o);
        string last = "";
        up.Add(() =>
        {
            var al = rt.Alarms;
            var sig = string.Join("|", al.Select(a => a.Def.Id + a.Message + a.Acked));
            if (sig == last) return;
            last = sig;
            rows.Children.Clear();
            if (al.Count == 0) rows.Children.Add(new Border { Height = 48, Child = new TextBlock { Text = "No active alarms", FontSize = 16, Foreground = Hc.WMuted, Margin = new Thickness(12), VerticalAlignment = VerticalAlignment.Center } });
            foreach (var a in al)
            {
                var g = new Grid { ColumnDefinitions = new ColumnDefinitions("70,110,*,380,110"), Height = 56 };
                var chip = new ContentControl { Content = Icons.Priority(a.Def.Priority, 30), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
                g.Children.Add(chip);
                void Col(int i, string text, IBrush fg, double size = 15, FontWeight w = FontWeight.Normal) { var t = T(text, size, fg, w); t.VerticalAlignment = VerticalAlignment.Center; t.Margin = new Thickness(10, 0); Grid.SetColumn(t, i); g.Children.Add(t); }
                Col(1, a.RaisedLocal.ToString("HH:mm:ss"), Hc.WText);
                ToolTip.SetTip(g.Children[^1], $"{a.RaisedLocal:yyyy-MM-dd HH:mm:ss} HMI time ({a.ClockSource switch { HmiClock.SourceHmi => "set on the HMI", HmiClock.SourcePlc => "from the PLC clock", _ => "PC clock" }})");
                Col(2, a.Message, Hc.WText, 16, a.Acked ? FontWeight.Normal : FontWeight.Bold);
                Col(3, a.Detail, Hc.WMuted, 12);
                Col(4, a.Acked ? "ACKED" : "UNACKED", a.Acked ? Hc.WMuted : Hc.WText, 14, FontWeight.Bold);
                var stripe = new Border { Width = 6, HorizontalAlignment = HorizontalAlignment.Left, Background = a.Acked ? Hc.WBorder : Hc.Priority(a.Def.Priority) };
                var row = new Panel(); row.Children.Add(g); row.Children.Add(stripe);
                rows.Children.Add(new Border { Background = Hc.WRow, BorderBrush = Hc.WBorder, BorderThickness = new Thickness(0, 0, 0, 1), Child = row });
            }
        });
    }

    void CommsStatus(Canvas c, JsonObject o, List<Action> up)
    {
        var sp = new StackPanel { Spacing = 6, Margin = new Thickness(16, 12) };
        var lines = Enumerable.Range(0, 8).Select(_ => T("", 15, Hc.WText)).ToList();
        sp.Children.Add(T("COMMUNICATIONS (PCCC over EtherNet/IP)", Hc.Section, Hc.WText, FontWeight.Bold));
        foreach (var l in lines) sp.Children.Add(l);
        var host = new Border { Background = Hc.WFill, BorderBrush = Hc.WBorder, BorderThickness = new Thickness(1), Child = sp };
        Place(c, host, o);
        up.Add(() =>
        {
            var cl = rt.Client; var p = rt.Poller;
            lines[0].Text = $"Endpoint: {rt.Endpoint.Name}";
            lines[1].Text = $"Address: {rt.Endpoint.Host}:{rt.Endpoint.Port}   key: {rt.EndpointKey}";
            lines[2].Text = $"Quality: {p.Quality}   poll {rt.Project.Station.PollMs} ms   last cycle {p.LastCycleMs:F1} ms";
            lines[3].Text = $"Requests {cl.Requests}   errors {cl.Errors}   connects {cl.Connects}   last request {cl.LastMs:F2} ms";
            lines[4].Text = $"Last error: {cl.LastError ?? "none"}";
            lines[5].Text = "Path: CIP Execute PCCC 0x4B, reads 0xA2, word writes 0xAA, bit writes 0xAB (masked)";
            string[] wl; lock (rt.WriteLog) wl = rt.WriteLog.TakeLast(2).ToArray();
            lines[6].Text = "Writes: " + (wl.Length == 0 ? "none this session" : wl[^1]);
            lines[7].Text = wl.Length > 1 ? "        " + wl[0] : "";
            lines[4].Foreground = cl.LastError is null ? Hc.WMuted : Hc.P1;
        });
    }

    void IssueList(Canvas c, JsonObject o)
    {
        var path = System.IO.Path.Combine(rt.Project.Folder, "flags.json");
        var grid = new UniformGrid { Columns = 3 };
        if (File.Exists(path))
            foreach (var f in JsonDocument.Parse(File.ReadAllText(path)).RootElement.EnumerateArray())
            {
                var sp = new StackPanel { Spacing = 4 };
                sp.Children.Add(T(f.GetProperty("id").GetString() + "  " + f.GetProperty("title").GetString(), 15, Hc.Text, FontWeight.Bold));
                sp.Children.Add(T(f.GetProperty("text").GetString()!, 12, Hc.Text));
                grid.Children.Add(new Border { Margin = new Thickness(4), Padding = new Thickness(10, 8), Background = Hc.Field, BorderBrush = Hc.P3, BorderThickness = new Thickness(3, 0, 0, 0), Child = sp });
            }
        var outer = new Grid { RowDefinitions = new RowDefinitions("32,*") };
        outer.Children.Add(T("ENGINEERING FLAGS (from the PLC program)", Hc.Section, Hc.Text, FontWeight.Bold));
        Grid.SetRow(grid, 1); outer.Children.Add(grid);
        Place(c, outer, o);
    }

    void UserPanel(Canvas c, JsonObject o, List<Action> up)
    {
        var sp = new StackPanel { Spacing = 18, Margin = new Thickness(32) };
        var who = T("", 26, Hc.Text, FontWeight.Bold);
        sp.Children.Add(who);
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 16 };
        var login = MakeButtonShell(220, 72, "LOGIN", "PIN keypad", null, false, true);
        login.PointerPressed += (_, _) => Popups.Pin(rt, win, () => win.Navigate("login"));
        var logout = MakeButtonShell(220, 72, "LOGOUT", null, null, false, true);
        logout.PointerPressed += (_, _) => { rt.Logout(); win.Navigate("login"); };
        row.Children.Add(login); row.Children.Add(logout);
        sp.Children.Add(row);
        sp.Children.Add(T("Roles", Hc.Section, Hc.Text, FontWeight.Bold));
        foreach (var r in rt.Project.Station.Roles)
            sp.Children.Add(T($"{r.Level}  {r.Name}" + r.Level switch
            {
                0 => ": view every screen, acknowledge alarms",
                1 => ": operator controls such as job select and starting a verification",
                2 => ": example mode controls, maintenance screen",
                _ => ": everything above; user management later",
            }, 16, Hc.Text));
        sp.Children.Add(T($"Users come from users.json (PIN stored as SHA-256). The three users shipped are EXAMPLE users (operator 1111, maint 2222, engineer 3333); replace them before any real use. Auto logout after {rt.Project.Station.AutoLogoutMinutes} min idle.", 14, Hc.Muted));
        var host = new Border { Background = Hc.Panel, BorderBrush = Hc.PanelBorder, BorderThickness = new Thickness(1), Child = sp };
        Place(c, host, o);
        up.Add(() => who.Text = rt.UserName is null ? "Not logged in (View)" : $"Logged in: {rt.UserName}  ({rt.RoleName})");
    }
}

/// <summary>Event actions from the screen file: set, toggle, pulse, navigate, openPopup, closePopup, ackAll.</summary>
public static class Actions
{
    public static void Run(Runtime rt, MainWindow win, JsonObject a)
    {
        var act = (string?)a["action"];
        var tag = (string?)a["tag"];
        switch (act)
        {
            case "set":
            {
                int v = ((JsonValue)a["value"]!).GetValue<int>();
                _ = rt.WriteAsync(tag!, rt.SetValueFor(tag!, v));
                break;
            }
            case "toggle": _ = rt.ToggleAsync(tag!); break;
            case "pulse": _ = Pulse(rt, tag!, (int?)a["ms"] ?? 500); break;
            case "navigate": win.Navigate((string)a["screen"]!); break;
            case "ackAll": rt.AckAll(); win.Refresh(); break;
            case "closePopup": win.ClosePopup(); break;
            case "waitingOn": Popups.WaitingOn(rt, win, auto: false); break;
            case "setClock": ClockKeypad.Open(rt, win); break;
            // 0.4.6 View Designer Events commands (Value Write / Increment, Navigation Back / Forward, Security Logon).
            case "write":
            {
                var v = rt.Bind.Read((string?)a["value"] ?? "");
                if (v is not null && !string.IsNullOrWhiteSpace(tag)) _ = rt.WriteAsync(tag!, Binding.LooksLikeAddress(tag!) ? Runtime.PlcValueFor(tag!, v) : v);
                break;
            }
            case "increment":
            {
                if (string.IsNullOrWhiteSpace(tag)) break;
                var cur = rt.Bind.Read(tag!);
                if (cur is null) break;
                double by = a["by"] is JsonValue bv && bv.TryGetValue<double>(out var bd) ? bd : 1;
                object nv = Expr.Num(cur) + by;
                _ = rt.WriteAsync(tag!, Binding.LooksLikeAddress(tag!) ? Runtime.PlcValueFor(tag!, nv) : nv);
                break;
            }
            case "navigateBack": win.NavigateBack(); break;
            case "navigateForward": win.NavigateForward(); break;
            case "logon": Popups.Pin(rt, win, null); break;
            // 0.4.15 ENTER PIN popup commands (pin.json objects). The PIN check is Runtime.Login (users.json SHA-256).
            case SecurityPopups.PinKeyAction:
                if (win.Session is { Kind: SecurityPopups.PinId } pk && (string?)a["key"] is { Length: 1 } dk && char.IsDigit(dk[0]) && pk.Pin.Length < SecurityPopups.MaxPinDigits)
                { pk.Pin += dk; pk.PinError = false; win.RefreshOverlay(); }
                break;
            case SecurityPopups.PinClearAction:
                if (win.Session is { Kind: SecurityPopups.PinId } pc) { pc.Pin = ""; win.RefreshOverlay(); }
                break;
            case SecurityPopups.PinEnterAction:
                if (win.Session is { Kind: SecurityPopups.PinId } pe)
                {
                    if (rt.Login(pe.Pin)) { var ok = pe.OnOk; win.ClosePopup(); if (ok is not null) ok(); else win.Navigate(win.CurrentScreen); }
                    else { pe.Pin = ""; pe.PinError = true; win.RefreshOverlay(); }
                }
                break;
            // 0.4.15 CONFIRM popup Yes runs the caller's then-actions (only Yes; CANCEL / Popup Close runs nothing).
            case SecurityPopups.ConfirmYesAction:
                if (win.Session is { Kind: SecurityPopups.ConfirmId } cy)
                {
                    var then = cy.Then;
                    win.ClosePopup();
                    foreach (var x in then?.OfType<JsonObject>() ?? []) Run(rt, win, x);
                }
                break;
            case "logoff": rt.Logout(); win.Navigate(win.CurrentScreen); break;
            case "openPopup":
            {
                var pop = (string?)a["popup"];
                // confirm / pin: drawn from popups/confirm.json / pin.json objects (0.4.15), or the code-built dialog when empty.
                if (pop == "confirm")
                    Popups.Confirm(rt, win, (string?)a["confirmText"] ?? "Confirm?", a["then"] as JsonArray);
                else if (pop == "pin") Popups.Pin(rt, win, null);
                else if (!string.IsNullOrWhiteSpace(pop)
                    && rt.Project.Screens.TryGetValue(pop, out var def) && PopupLayout.IsPopup(def))
                    win.ShowProjectPopup(def);
                else if (!string.IsNullOrWhiteSpace(pop))
                {
                    var found = rt.Project.Screens.Values.FirstOrDefault(s =>
                        PopupLayout.IsPopup(s) && s.Id.Equals(pop, StringComparison.OrdinalIgnoreCase));
                    if (found is not null) win.ShowProjectPopup(found);
                }
                break;
            }
        }
    }

    static async Task Pulse(Runtime rt, string tag, int ms)
    {
        if (await rt.WriteAsync(tag, true) is not null) return;
        await Task.Delay(ms);
        await rt.WriteAsync(tag, false);
    }
}

public static partial class Popups
{
    static Border Btn(string text, double w, double h, Action onPress)
    {
        var b = ScreenRenderer.MakeButtonShell(w, h, text, null, null, false, true);
        b.PointerPressed += (_, _) => onPress();
        return b;
    }

    /// <summary>0.4.15 the project's confirm popup when it has objects (confirm.json), else the code-built one.</summary>
    public static void Confirm(Runtime rt, MainWindow win, string text, JsonArray? then)
    {
        if (rt.Project.Screens.TryGetValue(SecurityPopups.ConfirmId, out var def) && SecurityPopups.HasObjects(def) && PopupLayout.IsPopup(def))
        {
            win.ShowProjectPopup(def, new PopupSession(SecurityPopups.ConfirmId) { Message = text, Then = then });
            return;
        }
        ConfirmBuiltIn(rt, win, text, then);
    }

    /// <summary>The code-built CONFIRM (fallback for a confirm.json with no objects; same behavior as before 0.4.15).</summary>
    public static void ConfirmBuiltIn(Runtime rt, MainWindow win, string text, JsonArray? then)
    {
        var sp = new StackPanel { Margin = new Thickness(28, 24), Spacing = 28 };
        sp.Children.Add(new TextBlock { Text = text, FontSize = 20, Foreground = Hc.WText, TextWrapping = TextWrapping.Wrap, MinHeight = 60 });
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 16, HorizontalAlignment = HorizontalAlignment.Right };
        row.Children.Add(Btn("CANCEL", 160, 64, win.ClosePopup));
        row.Children.Add(Btn("YES", 160, 64, () =>
        {
            win.ClosePopup();
            foreach (var a in then?.OfType<JsonObject>() ?? []) Actions.Run(rt, win, a);
        }));
        sp.Children.Add(row);
        win.ShowPopup(win.PopupFrame("ARE YOU SURE?", sp, close: false), 576, 300);
    }

    /// <summary>The last keypad opened (self tests press its keys).</summary>
    public static NumericKeypad? LastKeypad;

    /// <summary>Numeric Input keypad (0.3.9): digits, BKSP, CLR, CANCEL, ENTER; then (confirm on) an old / new step with YES and
    /// BACK. The write goes through Runtime.WriteAsync (tags.json row, Min role, hard guard, .PRE value rule).</summary>
    public static NumericKeypad Keypad(Runtime rt, MainWindow win, JsonObject o, object? current)
    {
        var k = new NumericKeypad(rt, win, o, current);
        LastKeypad = k;
        win.ShowPopup(win.PopupFrame("ENTER VALUE", k.View, close: false), 520, 660);
        return k;
    }

    /// <summary>0.4.15 the project's pin popup when it has objects (pin.json), else the code-built LOG ON keypad.</summary>
    public static void Pin(Runtime rt, MainWindow win, Action? onOk)
    {
        if (rt.Project.Screens.TryGetValue(SecurityPopups.PinId, out var def) && SecurityPopups.HasObjects(def) && PopupLayout.IsPopup(def))
        {
            win.ShowProjectPopup(def, new PopupSession(SecurityPopups.PinId) { OnOk = onOk });
            return;
        }
        PinBuiltIn(rt, win, onOk);
    }

    /// <summary>The code-built LOG ON keypad (fallback for a pin.json with no objects; same behavior as before 0.4.15).</summary>
    public static void PinBuiltIn(Runtime rt, MainWindow win, Action? onOk)
    {
        string pin = "";
        var display = new TextBlock { FontSize = 30, FontWeight = FontWeight.Bold, Foreground = Hc.WText, HorizontalAlignment = HorizontalAlignment.Center };
        var msg = new TextBlock { FontSize = 14, Foreground = Hc.WMuted, HorizontalAlignment = HorizontalAlignment.Center, Text = "Enter PIN" };
        void Show() => display.Text = pin.Length == 0 ? " " : new string('*', pin.Length);
        var sp = new StackPanel { Margin = new Thickness(24, 14), Spacing = 8 };
        sp.Children.Add(new Border { Height = 52, Background = Hc.WRow, BorderBrush = Hc.HdrBorder, BorderThickness = new Thickness(1.5), CornerRadius = new CornerRadius(8), Child = display });
        sp.Children.Add(msg);
        var keys = new UniformGrid { Columns = 3, HorizontalAlignment = HorizontalAlignment.Center };
        foreach (var k in new[] { "1", "2", "3", "4", "5", "6", "7", "8", "9", "CLR", "0", "OK" })
        {
            var key = k;
            var b = Btn(k, 140, 62, () =>
            {
                if (key == "CLR") pin = "";
                else if (key == "OK")
                {
                    if (rt.Login(pin)) { win.ClosePopup(); if (onOk is not null) onOk(); else win.Navigate(win.CurrentScreen); return; }
                    msg.Text = "PIN not recognized"; msg.Foreground = Hc.P1; pin = "";
                }
                else if (pin.Length < 8) pin += key;
                Show();
            });
            b.Margin = new Thickness(4);
            keys.Children.Add(b);
        }
        sp.Children.Add(keys);
        var cancel = Btn("CANCEL", 160, 52, win.ClosePopup); cancel.HorizontalAlignment = HorizontalAlignment.Center;
        sp.Children.Add(cancel);
        Show();
        win.ShowPopup(win.PopupFrame("LOG ON", sp, close: false), 520, 600);
    }

    /// <summary>r27 help popup pattern (P_Help_S01_Overview L11-L159): large popup, text column, CLOSE. Our own text from help.json.</summary>
    public static void Help(Runtime rt, MainWindow win, string screenId)
    {
        string title = rt.Project.Screens.TryGetValue(screenId, out var sd) ? sd.Title : screenId.ToUpperInvariant();
        string body = "No help text for this screen yet.";
        if (sd is not null)
        {
            var lines = ScreenHelp.Lines(sd);
            if (lines.Count > 0) body = string.Join("\n", lines);
        }
        else
        {
            var path = System.IO.Path.Combine(rt.Project.Folder, "help.json");
            if (File.Exists(path))
            {
                var root = JsonNode.Parse(File.ReadAllText(path)) as JsonObject;
                if (root?[screenId] is JsonArray fileLines) body = string.Join("\n", fileLines.Select(l => (string?)l));
            }
        }
        var g = new Grid { ColumnDefinitions = new ColumnDefinitions("*,360"), Margin = new Thickness(18, 14) };
        g.Children.Add(new TextBlock { Text = body, FontSize = 17, Foreground = Hc.WText, TextWrapping = TextWrapping.Wrap, LineHeight = 26, Margin = new Thickness(0, 0, 18, 0) });
        var side = new StackPanel { Spacing = 10 };
        side.Children.Add(new TextBlock { Text = "COLORS AND STATES", FontSize = 15, FontWeight = FontWeight.Bold, Foreground = Hc.WText });
        void Key(Control sw, string text) { var r = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 }; r.Children.Add(sw); r.Children.Add(new TextBlock { Text = text, FontSize = 15, Foreground = Hc.WText, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap, Width = 290 }); side.Children.Add(r); }
        Key(new Rectangle { Width = 20, Height = 20, Fill = Hc.IndOn, Stroke = Hc.IndOutline }, "Filled square: ON");
        Key(new Rectangle { Width = 20, Height = 20, Fill = Hc.IndOff, Stroke = Hc.IndOutline }, "Outline square: OFF");
        for (int p = 1; p <= 4; p++) Key(Icons.Priority(p, 24), p switch { 1 => "Priority 1, urgent", 2 => "Priority 2, high", 3 => "Priority 3, medium", _ => "Priority 4, low" });
        Key(new Border { Width = 20, Height = 20, Background = Hc.Manual }, "Teal with MAN: a mode bit is on");
        Key(new Border { Width = 20, Height = 20, Background = Hc.Disabled, BorderBrush = Hc.WBorder, BorderThickness = new Thickness(1) }, "Hatched: not available");
        Key(new Border { Width = 20, Height = 20, Background = Hc.WRow, BorderBrush = Hc.WOn, BorderThickness = new Thickness(6, 1, 1, 1) }, "Accent left bar: active or selected");
        var sb = new Border { Background = Hc.WRow, Padding = new Thickness(14), Child = side };
        Grid.SetColumn(sb, 1); g.Children.Add(sb);
        win.ShowPopup(win.PopupFrame("HELP: " + title, g), 1152, 700);
    }

    /// <summary>Point faceplate (r27 faceplate pattern, std r3 7.2): one read-only popup for any bit, data passed in.</summary>
    public static void Point(Runtime rt, MainWindow win, string tag)
    {
        var td = rt.Tag(tag);
        var sp = new StackPanel { Margin = new Thickness(20, 16), Spacing = 12 };
        var state = new TextBlock { FontSize = Hc.Faceplate, FontWeight = FontWeight.Bold, Foreground = Hc.WText };
        var sq = new Rectangle { Width = 30, Height = 30, Stroke = Hc.WBorder, StrokeThickness = 1 };
        var top = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 16 }; top.Children.Add(sq); top.Children.Add(state);
        sp.Children.Add(top);
        sp.Children.Add(new Border { Height = 1, Background = Hc.WBorder });
        void Row(string k, string v) { var g = new Grid { ColumnDefinitions = new ColumnDefinitions("170,*") }; g.Children.Add(new TextBlock { Text = k, FontSize = Hc.Label, Foreground = Hc.WText });
            var vt = new TextBlock { Text = v, FontSize = Hc.Label, FontWeight = FontWeight.Bold, Foreground = Hc.WText, TextWrapping = TextWrapping.Wrap }; Grid.SetColumn(vt, 1); g.Children.Add(vt); sp.Children.Add(g); }
        Row("Address", tag);
        Row("Description", td?.Name ?? "(none)");
        Row("Used in rungs", td is null ? "-" : td.Rungs.Count == 0 ? "none" : string.Join(", ", td.Rungs.Take(12)) + (td.Rungs.Count > 12 ? $" +{td.Rungs.Count - 12}" : ""));
        Row("Source", td?.Source ?? "-");
        sp.Children.Add(new TextBlock { Text = tag.StartsWith('I') || tag.StartsWith('O') ? "Read only. The HMI never writes I/O; the PLC and the field devices own these points." : "Read only here.",
            FontSize = Hc.Note, Foreground = Hc.WMuted, TextWrapping = TextWrapping.Wrap });
        var up = new List<Action> { () =>
        {
            bool good = rt.Poller.Quality == Quality.Good;
            bool on = good && rt.Bool(tag);
            sq.Fill = !good ? Hc.Disabled : on ? Hc.WOn : Hc.WOff;
            state.Text = !good ? "NO DATA" : on ? "ON" : "OFF";
        } };
        win.ShowPopup(win.PopupFrame("FACEPLATE: " + tag, sp), 768, 580, up);
        up[0]();
    }

    /// <summary>"Waiting on": unmet conditions from the project's PLC rungs (sequences.json), live. Big plain words, address and rung small.</summary>
    public static void WaitingOn(Runtime rt, MainWindow win, bool auto)
    {
        var sq = rt.Seq;
        var outer = new Grid { RowDefinitions = new RowDefinitions("Auto,*"), Margin = new Thickness(18, 12) };
        var head = new TextBlock { FontSize = Hc.Label, Foreground = Hc.WMuted, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8) };
        outer.Children.Add(head);
        var list = new StackPanel { Spacing = 8 };
        var sv = new ScrollViewer { Content = list, VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto };
        Grid.SetRow(sv, 1); outer.Children.Add(sv);
        string last = "";
        void Update()
        {
            List<WaitItem> items; string h;
            if (sq is null) { items = [new WaitItem("This project has no sequences.json.", null, null, null, null, true)]; h = ""; }
            else if (rt.Poller.Quality != Quality.Good) { items = [new WaitItem("No data from the PLC. Check comms (DIAG).", null, null, null, null, true)]; h = ""; }
            else items = sq.WaitingOn(rt.Bit, out h);
            var key = h + "|" + string.Join("|", items.Select(i => i.Text + i.Rung));
            if (key == last) return; last = key;
            head.Text = (auto ? "START was pressed but the machine did not move on.   " : "") + h;
            list.Children.Clear();
            foreach (var it in items)
            {
                var g = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto") };
                g.Children.Add(new Border { Width = 26, Height = 26, Margin = new Thickness(0, 6, 14, 0), VerticalAlignment = VerticalAlignment.Top,
                    Background = it.Info ? Hc.WOn : Hc.Field, BorderBrush = Hc.WBorder, BorderThickness = new Thickness(1) });
                var col = new StackPanel { Spacing = 2 };
                col.Children.Add(new TextBlock { Text = it.Text, FontSize = Hc.Value, FontWeight = FontWeight.Bold, Foreground = Hc.WText, TextWrapping = TextWrapping.Wrap });
                var small = string.Join("   ", new[] { it.Address, it.Rung is null ? null : "rung " + it.Rung }.Where(x => x is not null));
                if (small != "") col.Children.Add(new TextBlock { Text = small, FontSize = Hc.Small, Foreground = Hc.WMuted });
                if (it.Unclear is not null) col.Children.Add(new Border { Background = Hc.Bar, Padding = new Thickness(6, 1), HorizontalAlignment = HorizontalAlignment.Left,
                    Child = new TextBlock { Text = "MEANING NOT CONFIRMED: " + it.Unclear, FontSize = Hc.Small, FontWeight = FontWeight.Bold, Foreground = Hc.BarText } });
                Grid.SetColumn(col, 1); g.Children.Add(col);
                if (sq?.PhotoPath(it.Point) is string ph)
                {
                    var pb = ScreenRenderer.MakeButtonShell(120, 56, "PHOTO", null, null, false, true);
                    var p = it.Point!; var title = it.Address ?? "";
                    pb.PointerPressed += (_, _) => Photo(rt, win, title, ph, (double?)p["markerX"], (double?)p["markerY"]);
                    Grid.SetColumn(pb, 2); g.Children.Add(pb);
                }
                list.Children.Add(new Border { BorderBrush = Hc.WBorder, BorderThickness = new Thickness(0, 0, 0, 1), Padding = new Thickness(0, 4, 0, 8), Child = g });
            }
        }
        win.ShowPopup(win.PopupFrame("WAITING ON", outer, helpFor: "waiting"), 1152, 690, [Update]);
        Update();
    }

    /// <summary>#19 (0.3.10): TAGS NOT IN PLC list from the title strip. Address, name and description (tags.json from the
    /// .s5l link, or the Tag Database), and where each one is used. The addresses are tried again every minute.</summary>
    public static StackPanel NotInPlc(Runtime rt, MainWindow win)
    {
        var outer = new Grid { RowDefinitions = new RowDefinitions("Auto,*"), Margin = new Thickness(18, 12) };
        var head = new TextBlock { FontSize = Hc.Label, Foreground = Hc.WMuted, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8) };
        outer.Children.Add(head);
        var list = new StackPanel { Spacing = 8 };
        var sv = new ScrollViewer { Content = list, VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto };
        Grid.SetRow(sv, 1); outer.Children.Add(sv);
        string last = "";
        void Update()
        {
            var miss = rt.Poller.Missing.ToList();
            var key = string.Join("|", miss);
            if (key == last && list.Children.Count > 0) return; last = key;
            head.Text = miss.Count == 0 ? "Every PLC address in this project is in the PLC program."
                : $"{miss.Count} address{(miss.Count == 1 ? "" : "es")} in this project are not in the PLC program (the PLC answered an address error). Objects that read them show a red NOT IN PLC outline. They are tried again every minute.";
            list.Children.Clear();
            foreach (var a in miss)
            {
                var (name, desc) = PlcUses.Describe(rt.Project, a);
                var col = new StackPanel { Spacing = 2 };
                col.Children.Add(new TextBlock { Text = a + (name.Length > 0 ? "   " + name : ""), FontSize = Hc.Value, FontWeight = FontWeight.Bold, Foreground = Hc.WText, TextWrapping = TextWrapping.Wrap });
                if (desc.Length > 0) col.Children.Add(new TextBlock { Text = desc, FontSize = Hc.Small, Foreground = Hc.WMuted, TextWrapping = TextWrapping.Wrap });
                var where = PlcUses.Where(rt.Project, rt.Bind, a);
                col.Children.Add(new TextBlock { Text = where.Count == 0 ? "used by: (status only)" : "used by: " + string.Join("; ", where), FontSize = Hc.Small, Foreground = Hc.WMuted, TextWrapping = TextWrapping.Wrap });
                list.Children.Add(new Border { BorderBrush = Hc.WBorder, BorderThickness = new Thickness(0, 0, 0, 1), Padding = new Thickness(0, 4, 0, 8), Child = col });
            }
        }
        win.ShowPopup(win.PopupFrame("TAGS NOT IN PLC", outer), 1152, 600, [Update]);
        Update();
        return list;
    }

    /// <summary>Optional machine photo with a marker (sequences.json points[].image, markerX/Y 0-1). No photos exist yet.</summary>
    public static void Photo(Runtime rt, MainWindow win, string title, string path, double? mx, double? my)
    {
        var c = new Grid { Margin = new Thickness(12) };
        try
        {
            var bmp = new Avalonia.Media.Imaging.Bitmap(path);
            var img = Hc.Smooth(new Image { Source = bmp, Stretch = Stretch.Uniform });
            var cv = new Canvas();
            var holder = new Grid(); holder.Children.Add(img); holder.Children.Add(cv);
            if (mx is double x && my is double y)
                img.LayoutUpdated += (_, _) =>
                {
                    cv.Children.Clear();
                    var b = img.Bounds; double s = Math.Min(b.Width / bmp.Size.Width, b.Height / bmp.Size.Height);
                    double ox = (b.Width - bmp.Size.Width * s) / 2, oy = (b.Height - bmp.Size.Height * s) / 2;
                    var ring = new Ellipse { Width = 56, Height = 56, Stroke = Hc.P1, StrokeThickness = 5 };
                    Canvas.SetLeft(ring, ox + x * bmp.Size.Width * s - 28); Canvas.SetTop(ring, oy + y * bmp.Size.Height * s - 28);
                    cv.Children.Add(ring);
                };
            c.Children.Add(holder);
        }
        catch (Exception e) { c.Children.Add(new TextBlock { Text = "Photo not found: " + path + "\n" + e.Message, FontSize = Hc.Label, Foreground = Hc.WText, TextWrapping = TextWrapping.Wrap }); }
        win.ShowPopup(win.PopupFrame("PHOTO: " + title, c), 1152, 700);
    }
}

/// <summary>State and view of one Numeric Input keypad. Keys are pressed by touch or, in self tests, by Press(key).</summary>
public sealed class NumericKeypad
{
    readonly Runtime _rt; readonly MainWindow _win; readonly JsonObject _o;
    public string Entry { get; private set; } = "";
    public string Stage { get; private set; } = "entry";       // entry, confirm, writing, done
    public string Message { get; private set; } = "";
    public object? Current { get; }
    public string Target { get; }
    public Task<string?>? LastWrite { get; private set; }
    public StackPanel View { get; } = new() { Margin = new Thickness(24, 14), Spacing = 8 };
    readonly TextBlock _display = new() { FontSize = 30, FontWeight = FontWeight.Bold, Foreground = Hc.WText, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(12, 0) };
    readonly TextBlock _msg = new() { FontSize = 15, Foreground = Hc.WMuted, HorizontalAlignment = HorizontalAlignment.Center, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center };
    readonly TextBlock _range = new() { FontSize = 14, Foreground = Hc.WText, HorizontalAlignment = HorizontalAlignment.Center };
    readonly UniformGrid _keys = new() { Columns = 3, HorizontalAlignment = HorizontalAlignment.Center };
    readonly StackPanel _confirmRow = new() { Orientation = Orientation.Horizontal, Spacing = 16, HorizontalAlignment = HorizontalAlignment.Center, IsVisible = false };
    readonly StackPanel _entryRow = new() { Orientation = Orientation.Horizontal, Spacing = 16, HorizontalAlignment = HorizontalAlignment.Center };

    readonly bool _float;

    public NumericKeypad(Runtime rt, MainWindow win, JsonObject o, object? current)
    {
        _rt = rt; _win = win; _o = o; Current = current;
        Target = (string?)o["tag"] ?? "";
        var label = (string?)o["label"] ?? Target;
        View.Children.Add(new TextBlock { Text = label, FontSize = 18, FontWeight = FontWeight.SemiBold, Foreground = Hc.WText, HorizontalAlignment = HorizontalAlignment.Center });
        View.Children.Add(new TextBlock { Text = $"{Target}   now {(current is null ? "no data" : Show(current))}", FontSize = 14, Foreground = Hc.WMuted, HorizontalAlignment = HorizontalAlignment.Center });
        _range.Text = $"Range {NumericInputs.Fmt(NumericInputs.Min(o))} to {NumericInputs.Fmt(NumericInputs.Max(o))}";
        View.Children.Add(_range);
        View.Children.Add(new Border { Height = 56, Background = Hc.WRow, BorderBrush = Hc.HdrBorder, BorderThickness = new Thickness(1.5), CornerRadius = new CornerRadius(8), Child = _display });
        View.Children.Add(_msg);
        var keys = new List<string> { "1", "2", "3", "4", "5", "6", "7", "8", "9", "CLR", "0", "BKSP" };
        // 0.4.15 an F (Float) target with no number format also gets the decimal point.
        try { _float = !NumericFormat.UsesFormat(o) && rt.Bind.ResolveWrite(Target).PlcAddress is string pa && SlcAddress.Parse(pa).IsFloat; } catch { _float = false; }
        if ((NumericFormat.UsesFormat(o) && NumericFormat.DecimalPlaces(o) > 0) || _float) keys.Add(".");
        keys.Add("+/-");
        foreach (var key in keys)
        {
            var kk = key;
            var b = ScreenRenderer.MakeButtonShell(140, 60, kk, null, null, false, true);
            b.Margin = new Thickness(4);
            b.PointerPressed += (_, _) => Press(kk);
            _keys.Children.Add(b);
        }
        View.Children.Add(_keys);
        Btn(_entryRow, "CANCEL", "CANCEL"); Btn(_entryRow, "ENTER", "ENTER");
        Btn(_confirmRow, "BACK", "BACK"); Btn(_confirmRow, "YES, WRITE", "YES");
        View.Children.Add(_entryRow);
        View.Children.Add(_confirmRow);
        Refresh();
    }

    void Btn(Panel row, string text, string key) { var b = ScreenRenderer.MakeButtonShell(180, 60, text, null, null, false, true); b.PointerPressed += (_, _) => Press(key); row.Children.Add(b); }

    static string Show(object v) => v is float f ? f.ToString("0.###") : v is double d ? Expr.Text(d) : v.ToString() ?? "";

    void Refresh()
    {
        _display.Text = Entry.Length == 0 ? " " : Entry;
        _msg.Text = Message;
        bool confirm = Stage == "confirm";
        _keys.IsVisible = !confirm; _entryRow.IsVisible = !confirm; _confirmRow.IsVisible = confirm;
    }

    public void Press(string key)
    {
        if (Stage is "writing" or "done") return;
        switch (key)
        {
            case "CANCEL": Stage = "done"; _win.ClosePopup(); return;
            case "CLR": Entry = ""; Message = ""; break;
            case "BKSP": if (Entry.Length > 0) Entry = Entry[..^1]; break;
            case "+/-": Entry = Entry.StartsWith('-') ? Entry[1..] : "-" + Entry; break;
            case "BACK": Stage = "entry"; Message = ""; break;
            case ".":
            {
                if (!(NumericFormat.UsesFormat(_o) && NumericFormat.DecimalPlaces(_o) > 0) && !_float) break;
                if (!Entry.Contains('.')) Entry += Entry.Length == 0 || Entry == "-" ? "0." : ".";
                Message = RangeHint(Entry); _msg.Foreground = string.IsNullOrEmpty(Message) ? Hc.WMuted : Hc.P1;
                break;
            }
            case "ENTER":
            {
                if (!double.TryParse(Entry, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var v)) { Message = "Type a value"; break; }
                if (NumericInputs.CheckRange(_o, v) is string bad) { Message = "Not written: " + bad; _msg.Foreground = Hc.P1; break; }
                if (NumericInputs.Confirm(_o))
                {
                    Stage = "confirm";
                    Message = $"Change {Target} from {(Current is null ? "no data" : Show(Current))} to {NumericInputs.Fmt(v)}?";
                    _msg.Foreground = Hc.WText;
                    break;
                }
                Write(v); return;
            }
            case "YES":
                if (Stage == "confirm" && double.TryParse(Entry, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var cv)) { Write(cv); return; }
                break;
            default:
                if (key.Length == 1 && char.IsDigit(key[0]) && CanAddDigit(Entry, key[0]))
                { Entry += key; Message = RangeHint(Entry); _msg.Foreground = string.IsNullOrEmpty(Message) ? Hc.WMuted : Hc.P1; }
                break;
        }
        Refresh();
    }

    bool CanAddDigit(string entry, char d)
    {
        string body = entry.TrimStart('-');
        if (_float) return body.Replace(".", "").Length < 7;   // 0.4.15: a float keeps about 7 significant digits
        if (!NumericFormat.UsesFormat(_o)) return body.Length < 6;
        int intDigs = NumericFormat.IntegerDigits(_o), dec = NumericFormat.DecimalPlaces(_o);
        int dot = body.IndexOf('.');
        if (dot < 0) return body.Length < intDigs;
        return body.Length - dot - 1 < dec;
    }

    string RangeHint(string entry)
    {
        if (!double.TryParse(entry, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var v)) return "";
        return NumericInputs.CheckRange(_o, v) is string bad ? bad : "";
    }

    void Write(double v)
    {
        Stage = "writing";
        Message = "Writing...";
        Refresh();
        object value = v == Math.Truncate(v) && Math.Abs(v) <= int.MaxValue ? (int)v : v;
        var task = _rt.WriteAsync(Target, value);
        LastWrite = task;
        task.ContinueWith(t => Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            var err = t.IsFaulted ? t.Exception?.GetBaseException().Message : t.Result;
            if (err is null) { Stage = "done"; _win.ClosePopup(); _win.Refresh(); return; }
            Stage = "entry";
            Message = "Not written: " + err;
            _msg.Foreground = Hc.P1;
            Refresh();
        }));
    }
}


/// <summary>0.4.15 / state of an ENTER PIN or CONFIRM popup drawn from its project objects. The PIN digits live
/// only here (never in a property a Text Display can show: {PinMask} is one * per digit).</summary>
public sealed class PopupSession(string kind)
{
    public string Kind { get; } = kind;
    public string Pin { get; set; } = "";
    public bool PinError { get; set; }
    public Action? OnOk { get; init; }
    public string Message { get; init; } = "";
    public JsonArray? Then { get; init; }
    public IReadOnlyDictionary<string, string> Values => new Dictionary<string, string>
    {
        [SecurityPopups.PinMask] = SecurityPopups.Mask(Pin),
        [SecurityPopups.PinMessage] = PinError ? "PIN not recognized" : "Enter PIN",
        [SecurityPopups.Message] = Message,
    };
}
