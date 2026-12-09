using Avalonia;
using Avalonia.Controls.Shapes;
using Avalonia.Media;

namespace Studio500.View;

/// <summary>Our own line icons, drawn on a 24 x 24 grid as stroked paths. No third-party or Rockwell artwork.</summary>
static class Icons
{
    static readonly Dictionary<string, string> Paths = new()
    {
        ["overview"] = "M3,3 H10 V10 H3 Z M14,3 H21 V10 H14 Z M3,14 H10 V21 H3 Z M14,14 H21 V21 H14 Z",
        ["jobs"] = "M3,5 L5,7 L8,3 M11,5 H21 M3,12 H8 M11,12 H21 M3,19 H8 M11,19 H21",
        ["production"] = "M5,20 V12 M11,20 V5 M17,20 V15 M3,21 H21",
        ["io"] = "M7,7 H17 V17 H7 Z M10,3 V7 M14,3 V7 M10,17 V21 M14,17 V21 M3,10 H7 M3,14 H7 M17,10 H21 M17,14 H21",
        ["alarms"] = "M6,17 V11 A6,6 0 0 1 18,11 V17 L20,19 H4 Z M10,21 H14",
        ["diag"] = "M2,12 H6 L9,5 L14,19 L17,12 H22",
        ["maint"] = "M15,3 A6,6 0 0 0 10,11 L3,18 L6,21 L13,14 A6,6 0 0 0 21,9 L18,12 L15,12 L12,9 L12,6 Z",
        ["login"] = "M12,12 A4,4 0 1 0 12,4 A4,4 0 1 0 12,12 Z M4,21 A8,8 0 0 1 20,21",
        ["warn"] = "M12,3 L22,20 H2 Z M12,9 V14 M12,16.5 V17.5",
        ["ok"] = "M12,2 A10,10 0 1 0 12,22 A10,10 0 1 0 12,2 Z M7,12 L10.5,15.5 L17,9",
        ["lock"] = "M6,11 H18 V21 H6 Z M8,11 V8 A4,4 0 0 1 16,8 V11 M12,15 V17",
        ["link"] = "M9,15 L15,9 M10,6 L12,4 A4,4 0 0 1 20,12 L18,14 M14,18 L12,20 A4,4 0 0 1 4,12 L6,10",
        ["unlink"] = "M10,6 L12,4 A4,4 0 0 1 20,12 L18,14 M14,18 L12,20 A4,4 0 0 1 4,12 L6,10 M3,3 L21,21",
        ["key"] = "M8,15 A4,4 0 1 0 8,7 A4,4 0 1 0 8,15 Z M12,11 H21 M18,11 V14 M21,11 V14",
        ["flag"] = "M5,21 V3 H17 L14,7 L17,11 H5",
    };

    /// <summary>Alarm priority icon: triangle in the priority color with its number (std r3 1: never color alone).</summary>
    public static Avalonia.Controls.Control Priority(int p, double size = 26)
    {
        var g = new Avalonia.Controls.Grid { Width = size, Height = size * 0.9 };
        g.Children.Add(new Avalonia.Controls.Shapes.Path { Data = Geometry.Parse("M12,1 L23,21 H1 Z"), Fill = Hc.Priority(p), Stroke = Hc.Text, StrokeThickness = 1.2, StrokeJoin = PenLineJoin.Round, Stretch = Stretch.Fill });
        g.Children.Add(new Avalonia.Controls.TextBlock { Text = p.ToString(), FontSize = size * 0.44, FontWeight = FontWeight.Bold, Foreground = Hc.PriorityText(p),
            HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Center, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, size * 0.04) });
        return g;
    }

    public static bool Has(string id) => Paths.ContainsKey(id);

    public static Avalonia.Controls.Shapes.Path Make(string id, IBrush stroke, double size = 24, double thickness = 2) => new()
    {
        Data = Geometry.Parse(Paths.TryGetValue(id, out var d) ? d : Paths["flag"]),
        Stroke = stroke, StrokeThickness = thickness, StrokeLineCap = PenLineCap.Round, StrokeJoin = PenLineJoin.Round,
        Width = size, Height = size, Stretch = Stretch.Uniform,
    };
}
