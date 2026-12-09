using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.VisualTree;
using Studio500.View.Comms;

namespace Studio500.View.Editor;

/// <summary>Compact swatch + hex field that opens a Studio 5000 View Designer style palette flyout (0.3.12.6).</summary>
sealed class ColorPickerField : DockPanel
{
    readonly Border _swatch;
    readonly TextBox _hex;
    readonly Popup _popup;
    bool _suppress;
    string? _value;

    public string? Value
    {
        get => _value;
        set { _value = value; Paint(); }
    }

    public event Action<string?>? Changed;

    public ColorPickerField()
    {
        _swatch = new Border
        {
            Width = 22, Height = 22, CornerRadius = new CornerRadius(3),
            BorderBrush = Dc.Outline, BorderThickness = new Thickness(1),
            Margin = new Thickness(0, 0, 6, 0), Cursor = new Cursor(StandardCursorType.Hand),
            VerticalAlignment = VerticalAlignment.Center
        };
        _swatch.PointerPressed += (_, e) => { Open(); e.Handled = true; };

        _hex = new TextBox { FontFamily = new FontFamily("DejaVu Sans Mono, Cascadia Mono, Consolas, monospace"), MinWidth = 86 };
        _hex.GotFocus += (_, _) => Open();
        _hex.PointerPressed += (_, _) => Open();
        _hex.LostFocus += (_, _) => CommitHex();
        _hex.KeyDown += (_, e) => { if (e.Key == Key.Enter) { CommitHex(); e.Handled = true; } };

        DockPanel.SetDock(_swatch, Dock.Left);
        Children.Add(_swatch);
        Children.Add(_hex);

        _popup = new Popup
        {
            Placement = PlacementMode.Bottom,
            PlacementTarget = this,
            IsLightDismissEnabled = true,
            OverlayDismissEventPassThrough = false
        };
        _popup.Opened += (_, _) =>
        {
            ScreenCanvas.BeginModal();
            RebuildPopup();
        };
        _popup.Closed += (_, _) => ScreenCanvas.EndModal();
        Children.Add(_popup);
        Paint();
    }

    void CommitHex()
    {
        if (_suppress) return;
        var n = ColorPalette.Normalize(_hex.Text);
        if (n is null)
        {
            // Invalid or empty typed text must not clear a good model value (N34: losing focus went blank).
            Paint(forceText: true);
            return;
        }
        Apply(n);
    }

    void Apply(string? hex)
    {
        var v = string.IsNullOrEmpty(hex) ? "" : hex;
        _value = string.IsNullOrEmpty(v) ? "" : ColorPalette.Normalize(v) ?? v;
        // Always write the hex box, even when it still has focus (swatch click while the box is focused).
        Paint(forceText: true);
        Changed?.Invoke(string.IsNullOrEmpty(_value) ? "" : _value);
        _popup.IsOpen = false;
    }

    void Open()
    {
        if (_popup.IsOpen) return;
        RebuildPopup();
        _popup.IsOpen = true;
    }

    void RebuildPopup()
    {
        var body = new StackPanel { Spacing = 8, Margin = new Thickness(10), Width = 280 };
        body.Children.Add(new TextBlock { Text = "Industrial HMI Swatches", FontWeight = FontWeight.SemiBold, FontSize = 12, Foreground = Dc.Text });
        var ind = new WrapPanel { ItemWidth = 28, ItemHeight = 28 };
        foreach (var s in ColorPalette.Industrial)
            ind.Children.Add(SwatchButton(s.Hex, s.Name));
        body.Children.Add(ind);

        body.Children.Add(new TextBlock { Text = "Standard Palette", FontWeight = FontWeight.SemiBold, FontSize = 12, Foreground = Dc.Text, Margin = new Thickness(0, 4, 0, 0) });
        var grid = new UniformGrid { Columns = ColorPalette.StandardColumns, Rows = ColorPalette.StandardRows };
        foreach (var hex in ColorPalette.Standard)
            grid.Children.Add(SwatchButton(hex, hex));
        body.Children.Add(grid);

        body.Children.Add(new TextBlock { Text = "Custom Hex / RGB", FontWeight = FontWeight.SemiBold, FontSize = 12, Foreground = Dc.Text, Margin = new Thickness(0, 4, 0, 0) });
        var preview = new Border { Width = 36, Height = 28, CornerRadius = new CornerRadius(3), BorderBrush = Dc.Outline, BorderThickness = new Thickness(1), VerticalAlignment = VerticalAlignment.Center };
        var customHex = new TextBox { Text = ColorPalette.Normalize(_value) ?? _value ?? "", MinWidth = 90, Watermark = "#RRGGBB" };
        var rBox = Num("R"); var gBox = Num("G"); var bBox = Num("B");
        void SyncFromHex()
        {
            if (ColorPalette.TryParse(customHex.Text, out var r, out var g, out var b))
            {
                rBox.Value = r; gBox.Value = g; bBox.Value = b;
                preview.Background = new SolidColorBrush(Color.FromRgb((byte)r, (byte)g, (byte)b));
            }
        }
        void SyncFromRgb()
        {
            int r = (int)(rBox.Value ?? 0), g = (int)(gBox.Value ?? 0), b = (int)(bBox.Value ?? 0);
            var hex = ColorPalette.Format(r, g, b);
            customHex.Text = hex;
            preview.Background = new SolidColorBrush(Color.FromRgb((byte)r, (byte)g, (byte)b));
        }
        if (ColorPalette.TryParse(_value, out var cr, out var cg, out var cb))
        { rBox.Value = cr; gBox.Value = cg; bBox.Value = cb; preview.Background = new SolidColorBrush(Color.FromRgb((byte)cr, (byte)cg, (byte)cb)); }
        customHex.TextChanged += (_, _) => SyncFromHex();
        rBox.ValueChanged += (_, _) => SyncFromRgb();
        gBox.ValueChanged += (_, _) => SyncFromRgb();
        bBox.ValueChanged += (_, _) => SyncFromRgb();
        customHex.LostFocus += (_, _) =>
        {
            var n = ColorPalette.Normalize(customHex.Text);
            if (n is not null) Apply(n);
        };
        customHex.KeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter) return;
            var n = ColorPalette.Normalize(customHex.Text);
            if (n is not null) { Apply(n); e.Handled = true; }
        };
        var rgbRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
        rgbRow.Children.Add(preview);
        rgbRow.Children.Add(customHex);
        rgbRow.Children.Add(rBox); rgbRow.Children.Add(gBox); rgbRow.Children.Add(bBox);
        body.Children.Add(rgbRow);

        var clear = new Button { Content = "Clear / Default", HorizontalAlignment = HorizontalAlignment.Left, Padding = new Thickness(8, 4) };
        clear.Click += (_, _) => Apply("");
        body.Children.Add(clear);

        _popup.Child = new Border
        {
            Background = Dc.Card, BorderBrush = Dc.Outline, BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(4), BoxShadow = new BoxShadows(new BoxShadow { Blur = 12, OffsetY = 4, Color = Color.FromArgb(60, 0, 0, 0) }),
            Child = new ScrollViewer { Content = body, MaxHeight = 420 }
        };
    }

    Control SwatchButton(string hex, string tip)
    {
        ColorPalette.TryParse(hex, out var r, out var g, out var b);
        var bdr = new Border
        {
            Width = 22, Height = 22, Margin = new Thickness(2), CornerRadius = new CornerRadius(3),
            Background = new SolidColorBrush(Color.FromRgb((byte)r, (byte)g, (byte)b)),
            BorderBrush = Dc.Outline, BorderThickness = new Thickness(1),
            Cursor = new Cursor(StandardCursorType.Hand)
        };
        ToolTip.SetTip(bdr, tip);
        bdr.PointerPressed += (_, e) => { Apply(ColorPalette.Normalize(hex) ?? hex); e.Handled = true; };
        return bdr;
    }

    static NumericUpDown Num(string label) => new()
    {
        Minimum = 0, Maximum = 255, Increment = 1, FormatString = "0", Width = 56,
        Watermark = label
    };

    internal string HexText => _hex.Text ?? "";
    internal IBrush? SwatchFill => _swatch.Background;
    internal void PickSwatch(string hex) => Apply(ColorPalette.Normalize(hex) ?? hex);
    internal void LoseFocus() => CommitHex();
    internal void OpenFlyout() => Open();
    internal bool FlyoutOpen => _popup.IsOpen;

    void Paint(bool forceText = false)
    {
        _suppress = true;
        var shown = ColorPalette.Normalize(_value);
        if (forceText || !_hex.IsFocused) _hex.Text = shown ?? _value ?? "";
        if (shown is { Length: > 0 } && ColorPalette.TryParse(shown, out var r, out var g, out var b))
        {
            _swatch.Child = null;
            _swatch.Background = new SolidColorBrush(Color.FromRgb((byte)r, (byte)g, (byte)b));
        }
        else
        {
            // Empty / default: checkerboard with a diagonal slash so "no color" is obvious.
            _swatch.Background = Checker();
            _swatch.Child = new Avalonia.Controls.Shapes.Path
            {
                Data = StreamGeometry.Parse("M 3,19 L 19,3"),
                Stroke = Brushes.IndianRed,
                StrokeThickness = 1.6,
                Stretch = Stretch.Fill,
                Margin = new Thickness(2)
            };
        }
        _suppress = false;
    }

    static IBrush Checker()
    {
        var g = new DrawingGroup();
        g.Children.Add(new GeometryDrawing { Brush = Brushes.White, Geometry = new RectangleGeometry(new Rect(0, 0, 8, 8)) });
        g.Children.Add(new GeometryDrawing { Brush = new SolidColorBrush(Color.FromRgb(200, 200, 200)), Geometry = StreamGeometry.Parse("M0,0 H4 V4 H0 Z M4,4 H8 V8 H4 Z") });
        return new DrawingBrush(g) { Stretch = Stretch.None, TileMode = TileMode.Tile, DestinationRect = new RelativeRect(0, 0, 8, 8, RelativeUnit.Absolute) };
    }
}
