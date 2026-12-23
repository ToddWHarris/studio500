// Copyright (c) Bartlow Enterprises. All rights reserved.
// Responsive balanced-column (masonry) layout panel for station group boxes on the Operator Station.
// Adapts column count to available width and places each visible child into the shortest column,
// preserving logical group order while eliminating tall empty gaps beneath short station cards.
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace Studio500.Desktop;

public sealed class MasonryPanel : Panel
{
    public double MinColumnWidth { get; set; } = 290;
    public double MaxColumnWidth { get; set; } = 420;
    public double ColumnSpacing { get; set; } = 12;
    public double RowSpacing { get; set; } = 12;

    public MasonryPanel()
    {
        // Transparent background keeps empty space between columns/cards hit-testable for ScrollViewer wheel scrolling.
        Background = Brushes.Transparent;
    }

    public static (int Columns, double ColumnWidth) ComputeColumns(
        double availableWidth, int visibleCount, double minColumnWidth, double maxColumnWidth, double columnSpacing)
    {
        if (visibleCount <= 0) return (1, 0);
        double minW = Math.Max(1, minColumnWidth);
        double maxW = Math.Max(minW, maxColumnWidth);
        double gap = Math.Max(0, columnSpacing);
        if (double.IsInfinity(availableWidth) || double.IsNaN(availableWidth) || availableWidth <= 0)
            return (1, minW);

        int fitCols = Math.Max(1, (int)Math.Floor((availableWidth + gap) / (minW + gap)));
        int cols = Math.Min(fitCols, visibleCount);
        double rawWidth = (availableWidth - (cols - 1) * gap) / cols;
        double colWidth = Math.Min(Math.Max(1, rawWidth), maxW);
        return (cols, colWidth);
    }

    public static (double[] ColumnHeights, (int Column, double Y)[] Placements, double TotalHeight) PackColumns(
        IReadOnlyList<double> itemHeights, int columns, double rowSpacing)
    {
        int cols = Math.Max(1, columns);
        double gap = Math.Max(0, rowSpacing);
        var colHeights = new double[cols];
        var placements = new (int Column, double Y)[itemHeights.Count];

        for (int i = 0; i < itemHeights.Count; i++)
        {
            int bestCol = 0;
            for (int c = 1; c < cols; c++)
            {
                if (colHeights[c] < colHeights[bestCol]) bestCol = c;
            }
            double y = colHeights[bestCol] > 0 ? colHeights[bestCol] + gap : 0;
            placements[i] = (bestCol, y);
            colHeights[bestCol] = y + Math.Max(0, itemHeights[i]);
        }

        double total = 0;
        for (int c = 0; c < cols; c++)
        {
            if (colHeights[c] > total) total = colHeights[c];
        }
        return (colHeights, placements, total);
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var visible = new List<Control>(Children.Count);
        foreach (var child in Children)
        {
            if (child.IsVisible) visible.Add(child);
        }
        if (visible.Count == 0) return new Size(0, 0);

        var (cols, colWidth) = ComputeColumns(availableSize.Width, visible.Count, MinColumnWidth, MaxColumnWidth, ColumnSpacing);
        var heights = new double[visible.Count];
        var childConstraint = new Size(colWidth, double.PositiveInfinity);
        for (int i = 0; i < visible.Count; i++)
        {
            visible[i].Measure(childConstraint);
            heights[i] = visible[i].DesiredSize.Height;
        }

        var (_, _, totalHeight) = PackColumns(heights, cols, RowSpacing);
        double totalWidth = cols * colWidth + (cols - 1) * Math.Max(0, ColumnSpacing);
        double desiredWidth = double.IsInfinity(availableSize.Width) ? totalWidth : Math.Min(totalWidth, availableSize.Width);
        return new Size(desiredWidth, totalHeight);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var visible = new List<Control>(Children.Count);
        foreach (var child in Children)
        {
            if (child.IsVisible) visible.Add(child);
        }
        if (visible.Count == 0) return finalSize;

        var (cols, colWidth) = ComputeColumns(finalSize.Width, visible.Count, MinColumnWidth, MaxColumnWidth, ColumnSpacing);
        var heights = new double[visible.Count];
        for (int i = 0; i < visible.Count; i++) heights[i] = visible[i].DesiredSize.Height;

        var (_, placements, totalHeight) = PackColumns(heights, cols, RowSpacing);
        double gap = Math.Max(0, ColumnSpacing);
        for (int i = 0; i < visible.Count; i++)
        {
            var (col, y) = placements[i];
            double x = col * (colWidth + gap);
            visible[i].Arrange(new Rect(x, y, colWidth, heights[i]));
        }
        return new Size(finalSize.Width, Math.Max(finalSize.Height, totalHeight));
    }
}
