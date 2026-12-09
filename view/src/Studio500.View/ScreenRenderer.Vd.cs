using System.Text.Json.Nodes;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Studio500.View.Comms;

namespace Studio500.View;

/// <summary>
/// 0.4.6 the View Designer look and behavior for objects placed from the CommonControls Toolbox
/// (VdObjects). Every refresh draws from the object's properties with any matching Color Table / State Table state applied.
/// Writes go through Runtime.WriteAsync (tags.json row, Min role, hard guard), the same path as the Numeric Input keypad.
/// The Designer canvas draws through here too (win is null there: nothing is pressed, no popups).
/// </summary>
public sealed partial class ScreenRenderer
{
    static FontFamily VdFont(string name) => new(string.IsNullOrWhiteSpace(name) || name == VdObjects.FontArial
        ? "Arial Unicode MS, Arial, Liberation Sans, DejaVu Sans, Segoe UI" : name + ", Arial, Liberation Sans, DejaVu Sans, Segoe UI");

    static IBrush? VdBrush(string s) => string.IsNullOrWhiteSpace(s) ? null : Color.TryParse(s.Trim(), out var c) ? new SolidColorBrush(c) : null;

    /// <summary>View Designer's standard disabled look (UsePredefinedDisabled). Exact VD colors are not in the owner's screenshots.</summary>
    static readonly IBrush DisFill = new SolidColorBrush(Color.Parse("#d1d3d4")), DisText = new SolidColorBrush(Color.Parse("#808285")), DisBorder = new SolidColorBrush(Color.Parse("#a7a9ac"));

    sealed class VdLook
    {
        public required Border Box;
        public TextBlock? Text;
    }

    /// <summary>Box, border, fill, corner radius, padding, font, alignment from the effective object.</summary>
    static void ApplyVdLook(VdLook l, JsonObject e, VdObjects.Def d, bool disabled)
    {
        bool predefined = VdObjects.Bool(e, d, "usePredefinedDisabled", false) && disabled;
        l.Box.CornerRadius = new CornerRadius(Math.Max(0, VdObjects.Num(e, d, "cornerRadius")));
        l.Box.Background = predefined ? DisFill : VdBrush(VdObjects.Str(e, d, "fillColor")) ?? Brushes.Transparent;
        bool border = !VdObjects.Str(e, d, "borderStyle").Equals("None", StringComparison.OrdinalIgnoreCase);
        l.Box.BorderThickness = new Thickness(border ? Math.Max(0, VdObjects.Num(e, d, "borderWidth")) : 0);
        l.Box.BorderBrush = predefined ? DisBorder : VdBrush(VdObjects.Str(e, d, "borderColor")) ?? Brushes.Transparent;
        l.Box.Padding = new Thickness(Math.Max(0, VdObjects.Num(e, d, "padding")));
        if (l.Text is { } t)
        {
            t.FontFamily = VdFont(VdObjects.Str(e, d, "fontName"));
            t.FontSize = Math.Max(1, VdObjects.Num(e, d, "fontSize", 15));
            t.FontWeight = VdObjects.Bool(e, d, "bold", true) ? FontWeight.Bold : FontWeight.Normal;
            t.TextDecorations = VdObjects.Bool(e, d, "underline") ? TextDecorations.Underline : null;
            t.Foreground = predefined ? DisText : VdBrush(VdObjects.Str(e, d, "fontColor")) ?? Brushes.Black;
            var (h, v) = VdObjects.Align(VdObjects.Str(e, d, "textAlignment"));
            t.HorizontalAlignment = h switch { "Left" => HorizontalAlignment.Left, "Right" => HorizontalAlignment.Right, _ => HorizontalAlignment.Center };
            t.TextAlignment = h switch { "Left" => TextAlignment.Left, "Right" => TextAlignment.Right, _ => TextAlignment.Center };
            t.VerticalAlignment = v switch { "Top" => VerticalAlignment.Top, "Bottom" => VerticalAlignment.Bottom, _ => VerticalAlignment.Center };
        }
        l.Box.Opacity = Math.Clamp(VdObjects.Num(e, d, "opacity", 100), 0, 100) / 100.0;
    }

    /// <summary>The value to write to a target: a bare SLC address gets its PLC type, a tag its own.</summary>
    static object VdWriteValue(string target, object v) => Binding.LooksLikeAddress(target) ? Runtime.PlcValueFor(target, v) : v;

    void RenderVd(Canvas c, JsonObject o, VdObjects.Def d, List<Action> up)
    {
        bool design = ReferenceEquals(win, null);   // Designer canvas preview (no run-time window)
        var text = new TextBlock { TextWrapping = TextWrapping.NoWrap, TextTrimming = TextTrimming.None, FontFeatures = FontFeatureCollection.Parse("tnum") };
        var box = new Border { ClipToBounds = true };
        var look = new VdLook { Box = box, Text = d.ControlType == VdObjects.SliderType ? null : text };
        Canvas? sl = null;
        if (d.ControlType == VdObjects.SliderType) { sl = new Canvas(); box.Child = sl; }
        else box.Child = text;
        // Opacity and Angle: BindCommon applies the literal keys; the VD box applies Opacity itself so a table state can change it.
        Place(c, box, o);
        var target = S(o, "tag") ?? "";
        var src = target.Length > 0 ? ValueSrc(o) : new Src(() => null, "(no tag)", null);
        int minRole = NumericInputs.MinRole(o);
        string? refused = null;
        bool writes = d.ControlType is NumericInputs.Type or VdObjects.SliderType or VdObjects.TextInputType;
        if (writes && !design)
        {
            if (target.Length == 0) refused = "no tag";
            else try { refused = rt.Bind.CheckWrite(rt.Bind.ResolveWrite(target), int.MaxValue, rt.Policy); } catch (Exception ex) { refused = ex.Message; }
            if (refused is not null) ToolTip.SetTip(box, "Read only: " + refused);
        }
        JsonObject eff = o;
        var driven = VdObjects.DrivenKeys(o);
        driven.IntersectWith(["x", "y", "w", "h", "angle"]);
        object? cur = null;
        bool enabled = true, visible = true;
        double? dragFraction = null;

        string Shown()
        {
            switch (d.VdType)
            {
                case "NumericDisplay": return VdObjects.FormatNumber(cur, eff, d);
                case "NumericInput": { var s = VdObjects.FormatNumber(cur, eff, d); return VdObjects.Bool(eff, d, "maskedValue") && cur is not null ? VdObjects.Mask(s) : s; }
                case "TextInput":
                {
                    if (cur is null) return design || target.Length == 0 ? "Text Input" : "";
                    var s = cur is string st ? st : Convert.ToString(cur, System.Globalization.CultureInfo.InvariantCulture) ?? "";
                    return VdObjects.Bool(eff, d, "maskedValue") && s.Length > 0 ? VdObjects.Mask(s) : s;
                }
                default:   // Button, Text Display: Text (a Text binding under bindings wins)
                    if (NewBinding(o, "Text") is string tb && !design) { var v = rt.Bind.Read(tb); return v is null ? "" : Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture) ?? ""; }
                    return Fill(VdObjects.Str(eff, d, "text"));   // 0.4.15: {PinMask} / {Message} on the PIN and CONFIRM popups
            }
        }

        void Update()
        {
            eff = design ? VdObjects.EffectivePreview(o) : VdObjects.Effective(o, t => rt.Bind.Read(t));
            // 0.4.13: a State Table may drive Position and Size (View Designer Help 11.01, Animations tab).
            if (driven.Count > 0)
            {
                if (driven.Contains("x")) Canvas.SetLeft(box, VdObjects.Num(eff, d, "x"));
                if (driven.Contains("y")) Canvas.SetTop(box, VdObjects.Num(eff, d, "y"));
                if (driven.Contains("w")) box.Width = Math.Max(0, VdObjects.Num(eff, d, "w", d.W));
                if (driven.Contains("h")) box.Height = Math.Max(0, VdObjects.Num(eff, d, "h", d.H));
                if (driven.Contains("angle")) { box.RenderTransformOrigin = RelativePoint.Center; box.RenderTransform = new RotateTransform(VdObjects.Num(eff, d, "angle")); SetProp(o, "Angle", VdObjects.Num(eff, d, "angle")); }
            }
            cur = target.Length == 0 || design ? null : src.Get();
            visible = VdObjects.Bool(eff, d, "visible", true);
            enabled = VdObjects.Bool(eff, d, "enabled", true);
            // Designer: an object with Visible off stays on the canvas (dimmed) so it can be selected; Run hides it.
            box.IsVisible = design || visible;
            bool noTouch = writes && !design && (refused is not null || (src.Address is not null && rt.Poller.Quality != Quality.Good));
            ApplyVdLook(look, eff, d, !enabled);
            if (design && !visible) box.Opacity *= 0.35;
            text.Text = Shown();
            // Designer: the thumb sits in the middle, as View Designer draws a placed slider.
            if (sl is not null) DrawSlider(sl, eff, d, box, dragFraction ?? (design ? 0.5 : VdObjects.SliderFraction(cur is null ? null : Expr.Num(cur), VdObjects.Num(eff, d, "min"), VdObjects.Num(eff, d, "max", 100))));
            box.Cursor = design || !enabled || noTouch ? null : new Cursor(StandardCursorType.Hand);
            SetProp(o, "Value", cur);
            SetProp(o, "Visible", visible);
            SetProp(o, "Enabled", enabled);
            SetProp(o, "Text", text.Text);
        }
        Update();
        up.Add(Update);
        if (design) return;

        bool CanTouch(out bool login)
        {
            login = false;
            if (!enabled || !visible) return false;
            if (writes && refused is not null) return false;
            if (src.Address is not null && rt.Poller.Quality != Quality.Good && writes) return false;
            if (rt.Role < minRole) { login = true; return false; }
            return true;
        }
        void LoginThen(Action then) => Popups.Pin(rt, win, () => { win.Navigate(win.CurrentScreen); if (rt.Role >= minRole) then(); });

        switch (d.VdType)
        {
            case "NumericInput":
            {
                void Press()
                {
                    Update();
                    if (CanTouch(out var login)) Popups.Keypad(rt, win, o, cur);
                    else if (login) LoginThen(() => Popups.Keypad(rt, win, o, cur));
                }
                box.PointerPressed += (_, _) => Press();
                TapActions[S(o, "id") ?? ""] = Press;
                break;
            }
            case "TextInput":
            {
                void Press()
                {
                    Update();
                    if (CanTouch(out var login)) Popups.TextEntry(rt, win, target, cur as string ?? (cur?.ToString() ?? ""), VdObjects.Bool(o, d, "maskedValue"));
                    else if (login) LoginThen(() => Popups.TextEntry(rt, win, target, cur as string ?? "", VdObjects.Bool(o, d, "maskedValue")));
                }
                box.PointerPressed += (_, _) => Press();
                TapActions[S(o, "id") ?? ""] = Press;
                break;
            }
            case "SliderHorizontal":
            case "SliderVertical":
            {
                bool vertical = d.VdType == "SliderVertical";
                double Frac(PointerEventArgs e)
                {
                    var p = e.GetPosition(box);
                    double thumb = Math.Max(1, VdObjects.Num(eff, d, "thumbThickness", 24));
                    double len = (vertical ? box.Bounds.Height : box.Bounds.Width) - thumb;
                    if (len <= 0) return 0;
                    return vertical ? 1 - Math.Clamp((p.Y - thumb / 2) / len, 0, 1) : Math.Clamp((p.X - thumb / 2) / len, 0, 1);
                }
                bool dragging = false;
                box.PointerPressed += (_, e) =>
                {
                    if (!CanTouch(out var login)) { if (login) LoginThen(() => { }); return; }
                    dragging = true; e.Pointer.Capture(box); dragFraction = Frac(e); Update();
                };
                box.PointerMoved += (_, e) => { if (dragging) { dragFraction = Frac(e); Update(); } };
                box.PointerReleased += (_, e) =>
                {
                    if (!dragging) return;
                    dragging = false; e.Pointer.Capture(null);
                    // WriteMode Update on Release: one write when the thumb is let go.
                    var v = VdObjects.SliderValue(Frac(e), VdObjects.Num(eff, d, "min"), VdObjects.Num(eff, d, "max", 100));
                    dragFraction = null;
                    _ = rt.WriteAsync(target, VdWriteValue(target, v)).ContinueWith(_ => Avalonia.Threading.Dispatcher.UIThread.Post(Update));
                };
                box.PointerCaptureLost += (_, _) => { if (dragging) { dragging = false; dragFraction = null; Update(); } };
                // Self tests and the automation port: a tap at a fraction writes that value.
                SliderSet[S(o, "id") ?? ""] = f =>
                {
                    if (!CanTouch(out _)) return Task.FromResult<string?>("not touchable");
                    var v = VdObjects.SliderValue(f, VdObjects.Num(eff, d, "min"), VdObjects.Num(eff, d, "max", 100));
                    return rt.WriteAsync(target, VdWriteValue(target, v));
                };
                break;
            }
        }

        // Events tab (Button, Numeric Display, Text Display): Touch Press / Release on the object, Key Press / Release on the window.
        var evs = d.HasEvents ? VdObjects.ReadEvents(o) : [];
        if (evs.Count == 0) return;
        void Fire(string type, Key? key = null)
        {
            if (!CanTouch(out var login)) { if (login && type == "Touch Press") LoginThen(() => { }); return; }
            foreach (var ev in evs.Where(x => x.Type == type && (key is null || string.Equals(x.Key, key.ToString(), StringComparison.OrdinalIgnoreCase))))
                foreach (var cmd in ev.Commands) Actions.Run(rt, win, cmd);
        }
        if (d.VdType == "Button")
        {
            // Pressed look: a darker fill while the button is held (View Designer's pressed state color is not in the screenshots).
            box.PointerPressed += (_, _) => { if (enabled) box.Background = new SolidColorBrush(Color.Parse("#0f1923")); };
            box.PointerReleased += (_, _) => Update();
        }
        // 0.4.7: the press captures the pointer, so Touch Release always reaches the object that saw Touch Press, even when
        // the finger or mouse slides off before letting go (a momentary bit written 1 on press is always written 0 again).
        bool down = false;
        box.PointerPressed += (_, e) => { down = true; e.Pointer.Capture(box); Fire("Touch Press"); };
        box.PointerReleased += (_, e) => { if (!down) return; down = false; e.Pointer.Capture(null); Fire("Touch Release"); };
        box.PointerCaptureLost += (_, _) => { if (!down) return; down = false; Fire("Touch Release"); };
        TapActions[S(o, "id") ?? ""] = () => { Fire("Touch Press"); Fire("Touch Release"); };
        if (evs.Any(x => x.Type.StartsWith("Key", StringComparison.Ordinal)))
        {
            var held = new HashSet<Key>();
            win.VdKeyHandlers.Add((this, (k, down) =>
            {
                if (down) { if (!held.Add(k)) return; Fire("Key Press", k); }   // key repeat fires once
                else { held.Remove(k); Fire("Key Release", k); }
            }));
        }
    }

    /// <summary>Slider writes by object id (self tests drive a slider without a pointer). Fraction 0..1 of the travel.</summary>
    public readonly Dictionary<string, Func<double, Task<string?>>> SliderSet = new(StringComparer.Ordinal);

    /// <summary>Track (TrackThickness percent of the cross size, TrackCornerRadius), optional limit band, square thumb.</summary>
    static void DrawSlider(Canvas sl, JsonObject e, VdObjects.Def d, Border box, double frac)
    {
        sl.Children.Clear();
        bool vertical = d.VdType == "SliderVertical";
        double w = box.Width, h = box.Height;
        if (double.IsNaN(w) || double.IsNaN(h)) return;
        double len = vertical ? h : w, cross = vertical ? w : h;
        double thumb = Math.Clamp(VdObjects.Num(e, d, "thumbThickness", 24), 1, len);
        double trackT = Math.Clamp(VdObjects.Num(e, d, "trackThickness", 30), 0, 100) / 100.0 * cross;
        double min = VdObjects.Num(e, d, "min"), max = VdObjects.Num(e, d, "max", 100);
        void Bar(double from, double to, IBrush fill, double radius)
        {
            if (to <= from) return;
            var r = new Rectangle { Fill = fill, RadiusX = radius, RadiusY = radius, IsHitTestVisible = false };
            if (vertical) { r.Width = trackT; r.Height = to - from; Canvas.SetLeft(r, (cross - trackT) / 2); Canvas.SetTop(r, len - to); }
            else { r.Width = to - from; r.Height = trackT; Canvas.SetLeft(r, from); Canvas.SetTop(r, (cross - trackT) / 2); }
            sl.Children.Add(r);
        }
        if (VdObjects.Bool(e, d, "trackVisible", true) && trackT > 0)
        {
            double radius = Math.Max(0, VdObjects.Num(e, d, "trackCornerRadius"));
            Bar(0, len, VdBrush(VdObjects.Str(e, d, "trackFillColor")) ?? Brushes.LightGray, radius);
            if (VdObjects.Bool(e, d, "limitVisible") && max > min)
            {
                double P(double v) => Math.Clamp((v - min) / (max - min), 0, 1) * len;
                double lo = P(VdObjects.Num(e, d, "lowLimit", 10)), hi = P(VdObjects.Num(e, d, "highLimit", 90));
                var inside = VdBrush(VdObjects.Str(e, d, "limitFillColor")) ?? Brushes.Gray;
                var outside = VdBrush(VdObjects.Str(e, d, "outOfLimitFillColor")) ?? Brushes.Red;
                Bar(0, lo, outside, 0); Bar(lo, hi, inside, 0); Bar(hi, len, outside, 0);
            }
        }
        var th = new Rectangle
        {
            Fill = VdBrush(VdObjects.Str(e, d, "thumbFillColor")) ?? Brushes.SteelBlue,
            Stroke = VdBrush(VdObjects.Str(e, d, "thumbBorderColor")), StrokeThickness = 1, IsHitTestVisible = false,
        };
        double pos = Math.Clamp(frac, 0, 1) * (len - thumb);
        if (vertical) { th.Width = cross; th.Height = thumb; Canvas.SetLeft(th, 0); Canvas.SetTop(th, len - thumb - pos); }
        else { th.Width = thumb; th.Height = cross; Canvas.SetLeft(th, pos); Canvas.SetTop(th, 0); }
        sl.Children.Add(th);
    }
}

public static partial class Popups
{
    /// <summary>0.4.6 Text Input: a text entry popup with an on-screen keyboard (a hardware keyboard types too).
    /// OK writes the text to the Text binding through Runtime.WriteAsync. HMI STRING tags only: a PLC address is refused
    /// (Studio 500 does not write PLC ST strings yet).</summary>
    public static void TextEntry(Runtime rt, MainWindow win, string target, string current, bool masked)
    {
        var t = rt.Bind.ResolveWrite(target);
        var msg = new TextBlock { FontSize = 14, Foreground = Hc.WMuted, TextWrapping = TextWrapping.Wrap, Text = "Type the new text, then OK." };
        if (t.PlcAddress is not null) { msg.Text = "Text Input writes HMI STRING tags only. Writing a PLC string is not built."; msg.Foreground = Hc.P1; }
        var box = new TextBox { Text = current, FontSize = 22, Height = 48, MaxLength = 82, PasswordChar = masked ? '*' : default, Foreground = Hc.WText, Background = Hc.WRow };
        var sp = new StackPanel { Margin = new Thickness(18, 12), Spacing = 8 };
        sp.Children.Add(box); sp.Children.Add(msg);
        bool shift = false;
        var keyRows = new List<StackPanel>();
        void Type(string k)
        {
            var s = box.Text ?? "";
            int at = Math.Clamp(box.CaretIndex, 0, s.Length);
            if (k == "BKSP") { if (at > 0) { box.Text = s.Remove(at - 1, 1); box.CaretIndex = at - 1; } return; }
            if (k == "SPACE") k = " ";
            if (s.Length >= 82) return;
            var ch = shift ? k.ToUpperInvariant() : k.ToLowerInvariant();
            box.Text = s.Insert(at, ch); box.CaretIndex = at + ch.Length;
        }
        foreach (var row in new[] { "1234567890", "QWERTYUIOP", "ASDFGHJKL-", "ZXCVBNM._/" })
        {
            var r = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, HorizontalAlignment = HorizontalAlignment.Center };
            foreach (var ch in row) { var k = ch.ToString(); r.Children.Add(Btn(k, 56, 48, () => Type(k))); }
            sp.Children.Add(r);
        }
        var last = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, HorizontalAlignment = HorizontalAlignment.Center };
        last.Children.Add(Btn("SHIFT", 110, 48, () => shift = !shift));
        last.Children.Add(Btn("SPACE", 290, 48, () => Type("SPACE")));
        last.Children.Add(Btn("BKSP", 110, 48, () => Type("BKSP")));
        sp.Children.Add(last);
        var row2 = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 16, HorizontalAlignment = HorizontalAlignment.Right };
        row2.Children.Add(Btn("CANCEL", 160, 56, win.ClosePopup));
        async Task Ok()
        {
            if (t.PlcAddress is not null) return;
            var why = await rt.WriteAsync(target, box.Text ?? "");
            if (why is null) { win.ClosePopup(); win.Refresh(); }
            else { msg.Text = "Not written: " + why; msg.Foreground = Hc.P1; }
        }
        row2.Children.Add(Btn("OK", 160, 56, () => _ = Ok()));
        LastTextEntryOk = Ok;
        sp.Children.Add(row2);
        LastTextEntry = box;
        win.ShowPopup(win.PopupFrame("ENTER TEXT", sp, close: false), 680, 520);
        box.Focus();
    }

    /// <summary>The last text entry box opened (self tests type into it).</summary>
    public static TextBox? LastTextEntry;
    /// <summary>OK of the last text entry popup (self tests).</summary>
    public static Func<Task>? LastTextEntryOk;
}
