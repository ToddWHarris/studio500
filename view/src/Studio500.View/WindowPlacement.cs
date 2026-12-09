// Copyright (c) Bartlow Enterprises Ltd. All rights reserved.
// 0.3.12.5: center the Designer and Runtime windows on the working area (reliable on Cinnamon/X11).
using Avalonia;
using Avalonia.Controls;

namespace Studio500.View;

public static class WindowPlacement
{
    /// <summary>Center a window on startup: CenterScreen plus an Opened handler that sets Position from the
    /// working area (ScreenFromWindow or Primary), accounting for scaling and clamping to the working area.</summary>
    public static void CenterWindowOnScreen(Window win) => CenterOnScreen(win);

    public static void CenterOnScreen(Window win)
    {
        win.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        win.Opened += (_, _) => Place(win);
    }

    /// <summary>0.4.7 --geometry: client size w x h and frame position x,y in physical pixels. The 1280 x 800 shell is
    /// scaled into the client area by the root Viewbox, so 800 x 500 shows the whole HMI at panel size.</summary>
    public static void PlaceAt(Window win, int w, int h, int x, int y)
    {
        win.WindowStartupLocation = WindowStartupLocation.Manual;
        win.Position = new PixelPoint(x, y);
        void Apply()
        {
            double scale = win.RenderScaling > 0 ? win.RenderScaling : 1;
            win.Width = w / scale; win.Height = h / scale;
            win.Position = new PixelPoint(x, y);
        }
        Apply();
        win.Opened += (_, _) => Apply();
    }

    public static void Place(Window win)
    {
        var screen = win.Screens.ScreenFromWindow(win) ?? win.Screens.Primary;
        if (screen is null) return;
        var wa = screen.WorkingArea;
        double scale = win.RenderScaling > 0 ? win.RenderScaling : (screen.Scaling <= 0 ? 1 : screen.Scaling);
        var size = win.FrameSize ?? win.ClientSize;
        int pw = Pixel(size.Width, win.Width, scale, 1280);
        int ph = Pixel(size.Height, win.Height, scale, 800);
        int x = wa.X + (wa.Width - pw) / 2;
        int y = wa.Y + (wa.Height - ph) / 2;
        int maxX = wa.X + Math.Max(0, wa.Width - pw);
        int maxY = wa.Y + Math.Max(0, wa.Height - ph);
        if (x < wa.X) x = wa.X;
        if (y < wa.Y) y = wa.Y;
        if (x > maxX) x = maxX;
        if (y > maxY) y = maxY;
        win.Position = new PixelPoint(x, y);
    }

    static int Pixel(double size, double fallback, double scale, int last)
    {
        double dip = size > 1 && !double.IsNaN(size) && !double.IsInfinity(size) ? size
            : fallback > 1 && !double.IsNaN(fallback) && !double.IsInfinity(fallback) ? fallback
            : last;
        return Math.Max(1, (int)Math.Round(dip * scale));
    }
}
