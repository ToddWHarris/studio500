// Copyright (c) Bartlow Enterprises. All rights reserved.
// Zoom limits and the scroll adjustment that keeps a point (cursor or pinch center) fixed.
// Shared so Verify can check the math without opening a window. No UI, no PLC.
namespace Studio500.Ladder;

public static class LadderZoom
{
    public const double Min = 0.5;
    public const double Max = 3.0;
    public const double Step = 0.1;

    public static double Clamp(double zoom) => Math.Clamp(zoom, Min, Max);

    public static double Add(double zoom, double delta) => Clamp(zoom + delta);

    public static int Percent(double zoom) => (int)Math.Round(Clamp(zoom) * 100, MidpointRounding.AwayFromZero);

    /// <summary>New scroll offset so the content point at origin (in pre-zoom view coordinates) stays under the same viewport pixel.</summary>
    public static (double X, double Y) KeepPoint(double offsetX, double offsetY, double originX, double originY, double oldZoom, double newZoom)
    {
        if (oldZoom <= 0 || Math.Abs(newZoom - oldZoom) < 1e-9) return (offsetX, offsetY);
        double f = newZoom / oldZoom;
        return (offsetX + originX * (f - 1), offsetY + originY * (f - 1));
    }
}
