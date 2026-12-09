using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Studio500.View.Comms;
using System.Text.Json.Nodes;

namespace Studio500.View.Editor;

sealed class ScreenCanvas : Canvas
{
    public const int FrameW = 1280, FrameH = 800, ContentTop = 104, ContentH = 616, NavTop = 720;
    const int Grid = 8, Handle = 8;
    readonly UndoStack _undo;
    ScreenDef? _screen;
    public int FrameWidth { get; private set; } = FrameW;
    public int FrameHeight { get; private set; } = FrameH;
    /// <summary>Project screen size (station.json display). Default 1280 x 800. Set by the Designer when a project opens or its
    /// screen size changes; the locked chrome and the content area follow it.</summary>
    public int DisplayW { get; private set; } = FrameW;
    public int DisplayH { get; private set; } = FrameH;
    int DisplayContentH => DisplayH - ContentTop - NavBarLayout.Height;
    /// <summary>Project opted in to the touch nav bar (display.navTouch): the preview draws the same nav buttons as the runtime.</summary>
    public bool NavTouch { get; set; }
    public void SetDisplaySize(int w, int h)
    {
        if (w == DisplayW && h == DisplayH) { RebuildChrome(); return; }
        DisplayW = w; DisplayH = h;
        ApplyFrame(); RebuildChrome();
    }
    public int ContentOffsetY { get; private set; } = ContentTop;
    public int ContentHeight => IsPopupBound ? FrameHeight : DisplayContentH;
    public bool IsPopupBound => string.Equals(_screen?.Kind, "popup", StringComparison.OrdinalIgnoreCase);
    public bool ShowsLockedChrome { get; private set; } = true;
    string? _placeType;
    string? _selectedId;
    Point _dragStart;
    Rect _dragOrig;
    bool _moving, _resizing;
    string _resizeCorner = "se";

    public event Action<JsonObject?>? SelectionChanged;
    public event Action? Edited;
    public event Action<JsonObject>? ObjectPlaced;
    public event Action? PlaceModeChanged;
    public string? ProjectFolder { get; set; }
    /// <summary>Phase 1: badge objects with their binding kinds and dash the outline of objects using a direct PLC address.</summary>
    public bool ShowBindingKinds { get; set; } = true;
    public string PlcRef { get; set; } = Binding.DefaultPlcRef;

    public ScreenCanvas(UndoStack undo)
    {
        _live.Add(this); DetachedFromVisualTree += (_, _) => _live.Remove(this);
        _undo = undo;
        Width = FrameW; Height = FrameH;
        Background = Hc.Screen;
        ClipToBounds = true;
        // 0.3.12.4: tunnel+bubble so a child Border / TextBlock / Image inside a Viewbox cannot swallow the
        // click that places an object (0.3.8 B1/B2: Toolbox buttons appeared to do nothing).
        AddHandler(PointerPressedEvent, OnPressed, RoutingStrategies.Tunnel | RoutingStrategies.Bubble);
        PointerMoved += OnMoved;
        PointerReleased += OnReleased;
        RebuildChrome();
    }

    public ScreenDef? Screen => _screen;
    public string? SelectedId => _selectedId;
    public JsonObject? Selected =>
        _screen?.Objects.FirstOrDefault(o => (string?)o["id"] == _selectedId);

    public string? PlaceType => _placeType;
    public bool IsPlacing => _placeType is not null;

    public void SetPlaceType(string? type)
    {
        _placeType = type;
        Cursor = type is null ? Cursor.Default : new Cursor(StandardCursorType.Cross);
        PlaceModeChanged?.Invoke();
    }

    public void CancelPlace() => SetPlaceType(null);

    /// <summary>Bind a screen. preservePlace keeps Toolbox placement mode when ShowCanvas only brings the canvas
    /// forward (Bind used to always clear _placeType, which made a Toolbox click look like it did nothing if the
    /// canvas was rebound first, or if the Screens root was selected).</summary>
    public void Bind(ScreenDef? screen, bool preservePlace = false)
    {
        _screen = screen;
        _selectedId = null;
        if (!preservePlace) SetPlaceType(null);
        ApplyFrame();
        Redraw();
        SelectionChanged?.Invoke(null);
    }

    public void Select(string? id)
    {
        _selectedId = id;
        Redraw();
        SelectionChanged?.Invoke(Selected);
    }

    public void NotifyPropertyEdit() { Redraw(); Edited?.Invoke(); }

    public void DeleteSelected()
    {
        if (_screen is null || Selected is not { } obj) return;
        var copy = (JsonObject)obj.DeepClone();
        var ix = _screen.Objects.IndexOf(obj);
        var id = _selectedId;
        _undo.Do("Delete " + id, () =>
        {
            _screen.Objects.RemoveAll(o => (string?)o["id"] == id);
            _selectedId = null;
            Redraw(); SelectionChanged?.Invoke(null); Edited?.Invoke();
        }, () =>
        {
            _screen.Objects.Insert(Math.Clamp(ix, 0, _screen.Objects.Count), (JsonObject)copy.DeepClone());
            _selectedId = id;
            Redraw(); SelectionChanged?.Invoke(Selected); Edited?.Invoke();
        });
    }

    public void Align(string how)
    {
        if (Selected is null) return;
        int x = I(Selected, "x"), y = I(Selected, "y"), w = I(Selected, "w"), h = I(Selected, "h");
        var nx = how switch { "left" => 0, "center" => (FrameWidth - w) / 2, "right" => FrameWidth - w, _ => x };
        var ny = how switch { "top" => 0, "middle" => (ContentHeight - h) / 2, "bottom" => ContentHeight - h, _ => y };
        SetRect(nx, ny, w, h, "Align " + how);
    }

    void ApplyFrame()
    {
        if (IsPopupBound && _screen is { } s)
        {
            FrameWidth = Math.Max(80, PopupLayout.Width(s));
            FrameHeight = Math.Max(80, PopupLayout.Height(s));
            ContentOffsetY = 0;
            Width = FrameWidth;
            Height = FrameHeight;
            Background = ColorBrush(s.BackgroundColor) ?? Hc.Screen;
        }
        else
        {
            FrameWidth = DisplayW;
            FrameHeight = DisplayH;
            ContentOffsetY = ContentTop;
            Width = DisplayW;
            Height = DisplayH;
            Background = Hc.Screen;   // the chrome bands paint on this; the screen's own background fills the content area (RebuildChrome)
        }
    }

    void RebuildChrome()
    {
        Children.Clear();
        if (IsPopupBound && _screen is { } s)
        {
            ShowsLockedChrome = false;
            int bt = PopupLayout.BorderThickness(s);
            var stroke = ColorBrush(s.BorderColor) ?? Hc.Outline;
            if (bt > 0)
            {
                var r = new Rectangle
                {
                    Width = FrameWidth, Height = FrameHeight, Fill = Brushes.Transparent,
                    Stroke = stroke, StrokeThickness = bt
                };
                Children.Add(r);
            }
            return;
        }
        ShowsLockedChrome = true;
        // 0.4.2: a clean WYSIWYG preview of the locked title strip, alarm line and nav bar (the same slots the Runtime uses).
        // No lock or edit labels on the canvas; the hint lives in a tooltip.
        var info = ChromeProvider?.Invoke();
        string station = info?.Station ?? "", title = info?.Title ?? _screen?.Title ?? "";
        IBrush screenBg = ColorBrush(_screen?.BackgroundColor) ?? Hc.Screen;
        Control Rect(int y, int h, IBrush b, string? tip = null)
        {
            var r = new Rectangle { Width = FrameWidth, Height = h, Fill = b };
            if (tip is not null) ToolTip.SetTip(r, tip);
            SetTop(r, y); Children.Add(r); return r;
        }
        TextBlock Txt(string text, double x, double y, double w, double size, IBrush fg, FontWeight weight, TextAlignment align = TextAlignment.Left)
        {
            var tb = new TextBlock { Text = text, FontSize = size, Foreground = fg, FontWeight = weight, Width = w, TextAlignment = align,
                TextWrapping = TextWrapping.NoWrap, TextTrimming = TextTrimming.CharacterEllipsis, IsHitTestVisible = false };
            SetLeft(tb, x); SetTop(tb, y); Children.Add(tb); return tb;
        }
        Border Btn(TitleStripLayout.Slot s, string text, double size, IBrush fill, IBrush fg)
        {
            var b = new Border { Width = s.W, Height = s.H, Background = fill, CornerRadius = new CornerRadius(Hc.BtnRadius),
                BorderBrush = Hc.HdrBorder, BorderThickness = new Thickness(1), IsHitTestVisible = false,
                Child = new TextBlock { Text = text, FontSize = size, FontWeight = FontWeight.Bold, Foreground = fg, TextAlignment = TextAlignment.Center,
                    HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.NoWrap } };
            SetLeft(b, s.X); SetTop(b, s.Y); Children.Add(b); return b;
        }
        Rect(ContentTop, DisplayContentH, screenBg);
        Rect(0, 64, Hc.Bar, "Title strip: locked chrome, the same on every screen. The station name comes from Station.");
        var L = TitleStripLayout.Compute(false, FrameWidth);
        Txt(station, L.Name.X, L.Name.Y, L.Name.W, TitleStripLayout.NameFont, Hc.BarMuted, FontWeight.SemiBold);
        Txt(title, L.Title.X, L.Title.Y, L.Title.W, TitleStripLayout.TitleFont, Hc.BarText, FontWeight.Bold);
        // 0.4.4: no WHY NOT RUNNING? badge. The preview shows the chrome as it looks while running, where it is hidden.
        Btn(L.Back, "<", 20, Hc.HdrFill, Hc.HdrText);
        Btn(L.Forward, ">", 20, Hc.HdrFill, Hc.HdrText);
        Btn(L.Help, "Help", 14, Hc.HdrFill, Hc.HdrText);
        for (int i = 0; i < 4; i++)
        {
            var cell = new Rectangle { Width = 12, Height = 12, RadiusX = 3, RadiusY = 3, Fill = new SolidColorBrush(Color.Parse(i is 0 or 3 ? "#2ECC71" : "#1F8A4C")), IsHitTestVisible = false };
            SetLeft(cell, L.Run.X + 1.5 + (i % 2) * 14); SetTop(cell, L.Run.Y + 1.5 + (i / 2) * 14); Children.Add(cell);
        }
        var pill = Btn(L.Pill, "EMULATOR", 15, Hc.Bar2, Hc.BarText); pill.CornerRadius = new CornerRadius(0);
        Txt(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"), L.Date.X, L.Date.Y, L.Date.W, 14, Hc.BarText, FontWeight.Bold, TextAlignment.Right);
        Txt("Not logged in (View)", L.Date.X, L.Date.Y + 22, L.Date.W, 14, Hc.BarMuted, FontWeight.Normal, TextAlignment.Right);
        Rect(64, 40, Hc.BannerFill);
        Txt("No active alarms", 14, 72, 400, 17, Hc.BannerText, FontWeight.Normal);
        int navTop = DisplayH - NavBarLayout.Height;
        Rect(navTop, NavBarLayout.Height, Hc.Bar, "Nav bar: locked chrome. Choose its buttons under Station / nav.");
        var nav = info?.Nav ?? [];
        for (int i = 0; i < Math.Min(nav.Count, NavBarLayout.MaxSlots); i++)
        {
            var ns = NavTouch ? NavBarLayout.SlotTouch(i, nav.Count, FrameWidth) : NavBarLayout.Slot(i, FrameWidth);
            bool cur = string.Equals(nav[i].Id, _screen?.Id, StringComparison.OrdinalIgnoreCase);
            Btn(ns with { Y = navTop + ns.Y }, nav[i].Title, Hc.ButtonText, cur ? Hc.TabSel : Hc.TabFill, Hc.TabText);
        }
    }

    /// <summary>What the locked chrome preview shows: the station name, the screen title and the nav bar buttons.</summary>
    public sealed record ChromeInfo(string Station, string Title, IReadOnlyList<(string Id, string Title)> Nav);
    public Func<ChromeInfo?>? ChromeProvider { get; set; }
    /// <summary>0.4.4: an offline Runtime (never connected, seeded values) built from the open project. When set, the canvas draws
    /// every object with the runtime ScreenRenderer, so it looks like Test Run. Null (tests, no project) uses the plain preview.</summary>
    public Runtime? Preview { get; set; }

    /// <summary>Draw one object with the shared runtime renderer. Returns false (nothing left on the canvas) when it cannot.</summary>
    bool TryPreview(JsonObject o, string id)
    {
        if (Preview is not { } rt) return false;
        var type = (string?)o["type"];
        // Weekend V13: multi-state buttons go through the runtime renderer too; DesignerPreview makes it show previewState.
        int first = Children.Count;
        var up = new List<Action>();
        try
        {
            new ScreenRenderer(rt, null!) { DesignerPreview = true, ImageFolder = ProjectFolder }.RenderObject(this, o, up);
            foreach (var a in up) a();
        }
        catch
        {
            while (Children.Count > first) Children.RemoveAt(Children.Count - 1);
            return false;
        }
        for (int i = first; i < Children.Count; i++)
        {
            var ch = Children[i];
            SetTop(ch, GetTop(ch) + ContentOffsetY);
            ch.IsHitTestVisible = false;
            if (ch is Control c && c.Tag is null) c.Tag = id;
        }
        return Children.Count > first;
    }

    public void Redraw()
    {
        ApplyFrame();
        RebuildChrome();
        if (_screen is null) return;
        Hc.SetScreenBackground(_screen.BackgroundColor);
        foreach (var o in _screen.Objects)
        {
            int x = I(o, "x"), y = I(o, "y"), w = Math.Max(8, I(o, "w")), h = Math.Max(8, I(o, "h"));
            var type = (string?)o["type"] ?? "object";
            var id = (string?)o["id"] ?? "";
            var label = (string?)o["text"] ?? (string?)o["title"] ?? id;
            var selected = id == _selectedId;
            // 0.3.12.7: live WYSIWYG. Fill / font come from the object (and the preview state when
            // multi-state is on), not the flat type default. NotifyPropertyEdit already rebuilds the
            // canvas; the previous paint path ignored fillColor / fontColor, so the button stayed gray.
            IBrush fill = ColorBrush((string?)o["fillColor"]) ?? FillFor(type);
            IBrush font = ColorBrush((string?)o["fontColor"]) ?? Hc.Text;
            if (type == "button")
            {
                var rows = ButtonStates.Read(o);
                if (rows.Count > 0)
                {
                    int preview = o["previewState"] is System.Text.Json.Nodes.JsonValue pv && pv.TryGetValue<int>(out var psi) ? psi : 0;
                    var st = rows[Math.Clamp(preview, 0, rows.Count - 1)];
                    if (!string.IsNullOrWhiteSpace(st.Text)) label = st.Text!;
                    if (ColorBrush(st.Bg) is { } sbg) fill = sbg;
                    if (ColorBrush(st.Fg) is { } sfg) font = sfg;
                }
            }
            bool previewed = id.Length > 0 && TryPreview(o, id);
            if (!previewed)
            {
                Control inner;
                if (type == "image") inner = ImagePreview(VdObjects.EffectivePreview(o), w, h);   // 0.4.14: the picture of the Animations preview state
                else if (type == "button")
                    inner = new TextBlock
                    {
                        Text = label,
                        FontSize = w < 200 ? 15 : Hc.ButtonText,
                        FontWeight = FontWeight.Bold,
                        Foreground = font,
                        TextAlignment = TextAlignment.Center,
                        TextWrapping = TextWrapping.Wrap,
                        HorizontalAlignment = HorizontalAlignment.Center,
                        VerticalAlignment = VerticalAlignment.Center,
                        TextTrimming = TextTrimming.CharacterEllipsis,
                        Margin = new Thickness(6, 4)
                    };
                else if (type is "text" or "numeric" or NumericInputs.Type)
                {
                    string shown = string.IsNullOrWhiteSpace(label) ? id : label;
                    if (type is "numeric" or NumericInputs.Type)
                        shown = NumericFormat.UsesFormat(o) ? NumericFormat.Placeholder(o) : (string.IsNullOrWhiteSpace(label) || label == id ? "####" : label);
                    inner = new TextBlock
                    {
                        Text = shown,
                        FontSize = 16,
                        Foreground = font,
                        TextWrapping = TextWrapping.Wrap,
                        Margin = new Thickness(4),
                        TextTrimming = TextTrimming.CharacterEllipsis,
                        HorizontalAlignment = type is "numeric" or NumericInputs.Type ? HorizontalAlignment.Right : HorizontalAlignment.Left,
                        VerticalAlignment = VerticalAlignment.Center
                    };
                }
                else
                    inner = new TextBlock
                    {
                        Text = type + (string.IsNullOrWhiteSpace(label) ? "" : ": " + label),
                        FontSize = 12, Foreground = font, TextWrapping = TextWrapping.Wrap,
                        Margin = new Thickness(4), TextTrimming = TextTrimming.CharacterEllipsis
                    };
                bool numericChrome = type is "numeric" or NumericInputs.Type;
                var border = new Border
                {
                    Width = w, Height = h,
                    Background = type == "image" ? Brushes.Transparent : fill,
                    BorderBrush = type == "button" || numericChrome ? Hc.ButtonBorder : Hc.Outline,
                    BorderThickness = new Thickness(type == "button" || numericChrome ? ButtonChrome.BorderThickness(o) : 1),
                    Child = inner
                };
                if (type == "button" || numericChrome)
                    ScreenRenderer.ApplyButtonChrome(border, o, pressed: false, fill: type == "image" ? null : fill);
                border.Tag = id;
                SetLeft(border, x);
                SetTop(border, ContentOffsetY + y);
                Children.Add(border);
            }
            if (ShowBindingKinds) AddBindingMarks(o, x, ContentOffsetY + y, w, h, selected);
            if (selected)
            {
                // Selection outline and handles sit above the widget so a colored / beveled button
                // keeps its own chrome and is still obviously selected and draggable.
                var outline = new Rectangle
                {
                    Width = w + 4, Height = h + 4,
                    Stroke = Hc.ScreenText, StrokeThickness = 2, Fill = Brushes.Transparent,
                    IsHitTestVisible = false, Tag = "sel:" + id
                };
                SetLeft(outline, x - 2); SetTop(outline, ContentOffsetY + y - 2); Children.Add(outline);
                foreach (var (cx, cy, corner) in new[] { (x, ContentOffsetY + y, "nw"), (x + w - Handle, ContentOffsetY + y, "ne"), (x, ContentOffsetY + y + h - Handle, "sw"), (x + w - Handle, ContentOffsetY + y + h - Handle, "se") })
                {
                    var hnd = new Rectangle { Width = Handle, Height = Handle, Fill = Hc.ScreenText, Tag = "h:" + corner };
                    SetLeft(hnd, cx); SetTop(hnd, cy); Children.Add(hnd);
                }
            }
        }
        // 0.4.1: Designer-only empty-canvas hint (not saved, not shown in Runtime). Hit-test off so Toolbox
        // placement still works. No sample GO button or other widgets sit on top of it.
        if (!IsPopupBound && _screen.Objects.Count == 0)
        {
            var hint = new TextBlock
            {
                Text = "Place objects from the Toolbox, then bind tags in the Properties pane.",
                FontSize = 16, Foreground = Hc.Muted, TextWrapping = TextWrapping.Wrap,
                Width = 720, IsHitTestVisible = false, Tag = "empty-hint"
            };
            SetLeft(hint, 40);
            SetTop(hint, ContentOffsetY + 40);
            Children.Add(hint);
        }
    }

    /// <summary>Test hook: the widget Border for this object id, or null.</summary>
    internal Border? WidgetVisual(string id) =>
        Children.OfType<Border>().FirstOrDefault(b => (b.Tag as string) == id);

    /// <summary>Test hook: the first control drawn for this object id (any type), or null.</summary>
    internal Control? PreviewVisual(string id) => Children.OfType<Control>().FirstOrDefault(b => (b.Tag as string) == id);

    internal bool HasSelectionChrome(string id) =>
        Children.OfType<Rectangle>().Any(r => (r.Tag as string) == "sel:" + id)
        && Children.OfType<Rectangle>().Count(r => (r.Tag as string)?.StartsWith("h:", StringComparison.Ordinal) == true) >= 4;

    static IBrush? ColorBrush(string? hex)
    {
        if (!ColorPalette.TryParse(hex, out var r, out var g, out var b)) return null;
        return new SolidColorBrush(Color.FromRgb((byte)r, (byte)g, (byte)b));
    }

    void AddBindingMarks(JsonObject o, int x, int y, int w, int h, bool selected)
    {
        var kinds = BindingUi.Kinds(o, PlcRef).ToList();
        if (kinds.Count == 0) return;
        if (!selected && BindingUi.HasDirect(o, PlcRef))
        {
            var dash = new Rectangle
            {
                Width = w, Height = h, Stroke = BindingUi.DirectOutline, StrokeThickness = 2, StrokeDashArray = [4, 3], IsHitTestVisible = false,
                Tag = "mark:direct",
            };
            SetLeft(dash, x); SetTop(dash, y); Children.Add(dash);
        }
        var badge = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2, IsHitTestVisible = false, Tag = "mark:kinds" };
        foreach (var k in kinds)
            badge.Children.Add(new Border
            {
                Background = BindingUi.ChipBrush(k), CornerRadius = new CornerRadius(2), Padding = new Thickness(3, 0),
                Child = new TextBlock { Text = BindingUi.ChipText(k), FontSize = 9, FontWeight = FontWeight.Bold, Foreground = BindingUi.ChipTextBrush(k) },
                IsHitTestVisible = false,
            });
        badge.Measure(Size.Infinity);
        SetLeft(badge, Math.Max(x, x + w - badge.DesiredSize.Width - 1)); SetTop(badge, y + 1);
        Children.Add(badge);
    }

    static IBrush FillFor(string type) => type switch
    {
        "panel" => Hc.Panel,
        "button" => Hc.Button,
        "indicator" => Hc.OffFill,
        "numeric" or "numericInput" => Hc.Field,
        "state" or "multiState" => Hc.Field,
        _ => Hc.HelpArea
    };

    /// <summary>0.3.12.5: drop an in-progress drag so a modal (Select Image, and others) cannot move widgets behind it.</summary>
    public void CancelPointerWork()
    {
        _moving = _resizing = false;
        _resizeCorner = "se";
    }

    static int _modals;
    public static void BeginModal() { _modals++; foreach (var c in _live) c.CancelPointerWork(); }
    public static void EndModal() { if (_modals > 0) _modals--; }
    public static bool ModalOpen => _modals > 0;
    static readonly List<ScreenCanvas> _live = [];

    void OnPressed(object? sender, PointerPressedEventArgs e)
    {
        if (ModalOpen) { e.Handled = true; return; }
        var pt = e.GetPosition(this);

        // 0.3.12.4: a click anywhere on the frame while placing puts the object in the content area
        // (clicks on the title strip or nav bar no longer silently do nothing).
        if (_placeType is not null && _screen is not null)
        {
            int x = Snap((int)Math.Clamp(pt.X, 0, FrameWidth - 8));
            int y = Snap((int)Math.Clamp(pt.Y - ContentOffsetY, 0, ContentHeight - 8));
            PlaceAt(x, y);
            e.Pointer.Capture(this);
            e.Handled = true;
            return;
        }
        // handles first
        foreach (var c in Children.OfType<Rectangle>().Reverse())
        {
            if (c.Tag is string s && s.StartsWith("h:") && Hit(c, pt))
            {
                _resizing = true; _resizeCorner = s[2..]; _dragStart = pt;
                if (Selected is { } o) _dragOrig = new Rect(I(o, "x"), I(o, "y"), I(o, "w"), I(o, "h"));
                e.Pointer.Capture(this); e.Handled = true; return;
            }
        }
        string? hit = null;
        var objIds = _screen?.Objects.Select(o => (string?)o["id"]).Where(s => !string.IsNullOrEmpty(s)).ToHashSet() ?? [];
        foreach (var b in Children.OfType<Control>().Reverse())
        {
            if (b.Tag is string id && objIds.Contains(id) && Hit(b, pt)) { hit = id; break; }
        }
        Select(hit);
        if (hit is not null && Selected is { } obj)
        {
            _moving = true; _dragStart = pt;
            _dragOrig = new Rect(I(obj, "x"), I(obj, "y"), I(obj, "w"), I(obj, "h"));
            e.Pointer.Capture(this);
        }
        e.Handled = true;
    }

    void OnMoved(object? sender, PointerEventArgs e)
    {
        if (ModalOpen) { CancelPointerWork(); return; }
        if (!_moving && !_resizing) return;
        if (Selected is null) return;
        var pt = e.GetPosition(this);
        var dx = (int)(pt.X - _dragStart.X);
        var dy = (int)(pt.Y - _dragStart.Y);
        int x = (int)_dragOrig.X, y = (int)_dragOrig.Y, w = (int)_dragOrig.Width, h = (int)_dragOrig.Height;
        if (_moving)
        {
            x = Snap(x + dx); y = Snap(y + dy);
        }
        else
        {
            if (_resizeCorner.Contains('e')) w = Math.Max(16, Snap(w + dx));
            if (_resizeCorner.Contains('s')) h = Math.Max(16, Snap(h + dy));
            if (_resizeCorner.Contains('w')) { var nx = Snap(x + dx); w = Math.Max(16, w + (x - nx)); x = nx; }
            if (_resizeCorner.Contains('n')) { var ny = Snap(y + dy); h = Math.Max(16, h + (y - ny)); y = ny; }
            if (KeepAspect(Selected) && _dragOrig.Width > 0 && _dragOrig.Height > 0)
            {
                double aspect = _dragOrig.Width / _dragOrig.Height;
                bool horiz = _resizeCorner.Contains('e') || _resizeCorner.Contains('w');
                bool vert = _resizeCorner.Contains('n') || _resizeCorner.Contains('s');
                if (horiz && !vert) h = Math.Max(16, Snap((int)Math.Round(w / aspect)));
                else if (vert && !horiz) w = Math.Max(16, Snap((int)Math.Round(h * aspect)));
                else
                {
                    // Corner: use the larger scale from the drag origin.
                    var sw = w / _dragOrig.Width; var sh = h / _dragOrig.Height;
                    var sc = Math.Abs(sw - 1) >= Math.Abs(sh - 1) ? sw : sh;
                    if (sc <= 0) sc = 1;
                    w = Math.Max(16, Snap((int)Math.Round(_dragOrig.Width * sc)));
                    h = Math.Max(16, Snap((int)Math.Round(_dragOrig.Height * sc)));
                    if (_resizeCorner.Contains('w')) x = (int)_dragOrig.X + (int)_dragOrig.Width - w;
                    if (_resizeCorner.Contains('n')) y = (int)_dragOrig.Y + (int)_dragOrig.Height - h;
                }
            }
        }
        Selected["x"] = x; Selected["y"] = y; Selected["w"] = w; Selected["h"] = h;
        Redraw();
    }

    void OnReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (ModalOpen) { CancelPointerWork(); e.Pointer.Capture(null); return; }
        e.Pointer.Capture(null);
        if ((_moving || _resizing) && Selected is { } o)
        {
            ApplyFinishedDrag(_dragOrig, new Rect(I(o, "x"), I(o, "y"), I(o, "w"), I(o, "h")), _moving ? "Move" : "Resize");
            Edited?.Invoke();
            SelectionChanged?.Invoke(Selected);
        }
        _moving = _resizing = false;
    }

    void ApplyFinishedDrag(Rect start, Rect end, string name)
    {
        if (start == end || _selectedId is null || _screen is null) return;
        var id = _selectedId;
        _undo.RecordAlreadyApplied(name,
            () => SetRectOn(id, (int)end.X, (int)end.Y, (int)end.Width, (int)end.Height),
            () => SetRectOn(id, (int)start.X, (int)start.Y, (int)start.Width, (int)start.Height));
    }

    void SetRectOn(string id, int x, int y, int w, int h)
    {
        var o = _screen?.Objects.FirstOrDefault(n => (string?)n["id"] == id);
        if (o is null) return;
        o["x"] = x; o["y"] = y; o["w"] = w; o["h"] = h;
        Redraw(); SelectionChanged?.Invoke(Selected); Edited?.Invoke();
    }

    void SetRect(int x, int y, int w, int h, string name)
    {
        if (Selected is null || _selectedId is null) return;
        var id = _selectedId;
        int ox = I(Selected, "x"), oy = I(Selected, "y"), ow = I(Selected, "w"), oh = I(Selected, "h");
        _undo.Do(name,
            () => SetRectOn(id, x, y, w, h),
            () => SetRectOn(id, ox, oy, ow, oh));
    }

    /// <summary>Place the active Toolbox type at content coordinates and select it. Tests call this as a canvas click.</summary>
    public void PlaceAt(int x, int y)
    {
        if (_screen is null || _placeType is null) return;
        var type = _placeType;
        SetPlaceType(null);
        var obj = ObjectFactory.Create(type, _screen, x, y);
        var copy = (JsonObject)obj.DeepClone();
        var id = (string?)obj["id"];
        _undo.Do("Place " + type, () =>
        {
            _screen.Objects.Add((JsonObject)copy.DeepClone());
            _selectedId = id;
            Redraw(); SelectionChanged?.Invoke(Selected); Edited?.Invoke();
        }, () =>
        {
            _screen.Objects.RemoveAll(o => (string?)o["id"] == id);
            if (_selectedId == id) _selectedId = null;
            Redraw(); SelectionChanged?.Invoke(Selected); Edited?.Invoke();
        });
        if (Selected is { } placed) ObjectPlaced?.Invoke(placed);
    }

    /// <summary>0.3.12.4: double-click a Toolbox button places the object near the centre of the current screen.</summary>
    public void PlaceAtCenter()
    {
        if (_screen is null || _placeType is null) return;
        var probe = ObjectFactory.Create(_placeType, _screen, 0, 0);
        int w = probe["w"] is System.Text.Json.Nodes.JsonValue vw && vw.TryGetValue<int>(out var wi) ? wi : 160;
        int h = probe["h"] is System.Text.Json.Nodes.JsonValue vh && vh.TryGetValue<int>(out var hi) ? hi : 40;
        PlaceAt(Snap((FrameWidth - w) / 2), Snap((ContentHeight - h) / 2));
    }

    static bool Hit(Control c, Point p)
    {
        var l = GetLeft(c); var t = GetTop(c);
        if (double.IsNaN(l) || double.IsNaN(t)) return false;
        return p.X >= l && p.X <= l + c.Bounds.Width && p.Y >= t && p.Y <= t + c.Bounds.Height;
    }
    static int Snap(int v) => (int)Math.Round(v / (double)Grid) * Grid;
    static int I(JsonObject o, string k) => o[k] is JsonValue v && v.TryGetValue<int>(out var n) ? n : o[k] is JsonValue d && d.TryGetValue<double>(out var x) ? (int)x : 0;
    static bool KeepAspect(JsonObject o) =>
        (string?)o["type"] == "image" && (o["keepAspect"] is not JsonValue v || !v.TryGetValue<bool>(out var b) || b);

    Control ImagePreview(JsonObject o, int w, int h)
    {
        var name = (string?)o["imageName"] ?? "";
        var path = ImageLibrary.ResolveForSize(ProjectFolder, name, Math.Max(w, h));
        try
        {
            if (path is not null && File.Exists(path))
            {
                bool keep = KeepAspect(o);
                return Hc.Smooth(new Image { Source = new Bitmap(path), Stretch = keep ? Stretch.Uniform : Stretch.Fill, Width = w, Height = h });
            }
        }
        catch { /* missing preview */ }
        return new Grid
        {
            Children =
            {
                new TextBlock { Text = string.IsNullOrEmpty(name) ? "Image error" : ("Image error: " + name), FontSize = 11, Foreground = Hc.P1, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(4) }
            }
        };
    }
}

static class ObjectFactory
{
    public static JsonObject Create(string type, ScreenDef screen, int x, int y)
    {
        // 0.4.6 View Designer CommonControls (Toolbox "vd:<Type>"): View Designer defaults and names (NumericDisplay_001).
        if (type.StartsWith(DesignerWindow.VdToolboxPrefix, StringComparison.Ordinal) && VdObjects.Find(type[DesignerWindow.VdToolboxPrefix.Length..]) is { } vd)
        {
            var v = VdObjects.Create(vd, screen.Objects.Select(x => (string?)x["id"] ?? ""), x, y);
            v["minRole"] = WidgetSecurity.NewPlacementMinRole;   // every touchable VD object (inputs, events) starts open to all roles
            if (vd.ControlType == "numericInput") { v["confirm"] = false; v["confirmWrite"] = false; }
            return v;
        }
        var id = Unique(screen, Prefix(type));
        var o = new JsonObject { ["id"] = id, ["type"] = TypeName(type), ["x"] = x, ["y"] = y };
        switch (type)
        {
            case "button":
            case "toggleSwitch":
            case "popupTrigger":
                o["w"] = 200; o["h"] = 64; o["style"] = "command"; o["minRole"] = WidgetSecurity.NewPlacementMinRole;
                o["text"] = type == "popupTrigger" ? "POPUP" : type == "toggleSwitch" ? "TOGGLE SWITCH" : "BUTTON";
                o["borderThickness"] = ButtonChrome.DefaultBorder;
                o["cornerRadius"] = ButtonChrome.DefaultRadius;
                o["bevel3d"] = ButtonChrome.DefaultBevel;
                if (type == "popupTrigger")
                    o["events"] = new JsonObject { ["click"] = new JsonArray { new JsonObject { ["action"] = "openPopup", ["popup"] = "" } } };
                if (type == "toggleSwitch")
                    o["pressStyle"] = "toggle";
                else if (type == "button")
                {
                    o["pressStyle"] = "momentary";
                    o["holdMs"] = ButtonChrome.NewMomentaryHoldMs;
                }
                break;
            case "indicator":
                o["w"] = 48; o["h"] = 48; o["text"] = "LAMP"; break;
            case "numeric":
                o["w"] = 160; o["h"] = 40;
                o["integerDigits"] = NumericFormat.DefaultIntegerDigits;
                o["decimalPlaces"] = NumericFormat.DefaultDecimalPlaces;
                o["leadingZeros"] = false;
                break;
            case "numericInput":
                o["type"] = "numericInput"; o["w"] = 300; o["h"] = 56;
                o["min"] = NumericInputs.DefaultMin; o["max"] = NumericInputs.DefaultMax;
                o["confirm"] = false; o["confirmWrite"] = false;
                o["integerDigits"] = NumericFormat.DefaultIntegerDigits;
                o["decimalPlaces"] = NumericFormat.DefaultDecimalPlaces;
                o["leadingZeros"] = false;
                o["minRole"] = WidgetSecurity.NewPlacementMinRole; break;
            case "text":
                o["w"] = 200; o["h"] = 32; o["text"] = "TEXT"; break;
            case "state":
                o["w"] = 240; o["h"] = 40; o["type"] = "state"; break;
            case "panel":
                o["w"] = 400; o["h"] = 200; o["title"] = "PANEL"; break;
            case "image":
                o["type"] = "image"; o["w"] = 100; o["h"] = 100; o["keepAspect"] = true; break;
            default:
                o["w"] = 160; o["h"] = 40; o["type"] = type; break;
        }
        return o;
    }

    static string TypeName(string t) => t is "popupTrigger" or "toggleSwitch" ? "button" : t == "indicator" ? "indicator" : t;
    static string Prefix(string t) => t switch { "indicator" => "lamp", "popupTrigger" => "btnPopup", "toggleSwitch" => "btnToggle", "numeric" => "num", "numericInput" => "numIn", "state" => "st", "panel" => "pnl", "text" => "txt", "image" => "img", _ => "btn" };
    static string Unique(ScreenDef s, string prefix)
    {
        int n = 1;
        var used = new HashSet<string>(s.Objects.Select(o => (string?)o["id"] ?? ""), StringComparer.OrdinalIgnoreCase);
        while (used.Contains(prefix + n)) n++;
        return prefix + n;
    }
}
