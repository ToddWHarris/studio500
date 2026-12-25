// Copyright (c) Bartlow Enterprises. All rights reserved.
// Wrapping horizontal row panel for full-width Operator Station groups laid out as a row.
// Places visible children left to right, wraps to the next line when the next child does not fit,
// and stretches every child in a line to that line's height so the cards line up.
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace Studio500.Desktop;

public sealed class EqualRowWrapPanel : Panel
{
    public double ItemSpacing { get; set; } = 8;
    public double LineSpacing { get; set; } = 8;

    public EqualRowWrapPanel()
    {
        Background = Brushes.Transparent;
    }

    List<Control> VisibleChildren()
    {
        var list = new List<Control>(Children.Count);
        foreach (var c in Children) if (c.IsVisible) list.Add(c);
        return list;
    }

    /// <summary>Lines of child indexes for the given width, using each child's desired width.</summary>
    List<List<int>> Lines(List<Control> visible, double width)
    {
        var lines = new List<List<int>>();
        var cur = new List<int>();
        double x = 0;
        double gap = Math.Max(0, ItemSpacing);
        for (int i = 0; i < visible.Count; i++)
        {
            double w = visible[i].DesiredSize.Width;
            double need = cur.Count == 0 ? w : x + gap + w;
            if (cur.Count > 0 && !double.IsInfinity(width) && need > width + 0.5)
            {
                lines.Add(cur);
                cur = new List<int>();
                need = w;
            }
            cur.Add(i);
            x = need;
        }
        if (cur.Count > 0) lines.Add(cur);
        return lines;
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var visible = VisibleChildren();
        if (visible.Count == 0) return new Size(0, 0);
        double avail = availableSize.Width;
        foreach (var c in visible) c.Measure(new Size(double.IsInfinity(avail) ? double.PositiveInfinity : avail, double.PositiveInfinity));
        double total = 0, widest = 0;
        var lines = Lines(visible, avail);
        for (int l = 0; l < lines.Count; l++)
        {
            double h = 0, w = 0;
            for (int k = 0; k < lines[l].Count; k++)
            {
                var d = visible[lines[l][k]].DesiredSize;
                h = Math.Max(h, d.Height);
                w += d.Width + (k > 0 ? Math.Max(0, ItemSpacing) : 0);
            }
            total += h + (l > 0 ? Math.Max(0, LineSpacing) : 0);
            widest = Math.Max(widest, w);
        }
        return new Size(double.IsInfinity(avail) ? widest : Math.Min(widest, avail), total);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var visible = VisibleChildren();
        if (visible.Count == 0) return finalSize;
        double y = 0;
        double gap = Math.Max(0, ItemSpacing);
        foreach (var line in Lines(visible, finalSize.Width))
        {
            double h = 0;
            foreach (int i in line) h = Math.Max(h, visible[i].DesiredSize.Height);
            double x = 0;
            foreach (int i in line)
            {
                var c = visible[i];
                double w = c.DesiredSize.Width;
                c.Arrange(new Rect(x, y, w, h));
                x += w + gap;
            }
            y += h + Math.Max(0, LineSpacing);
        }
        return finalSize;
    }
}
