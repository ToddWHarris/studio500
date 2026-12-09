// Copyright (c) Bartlow Enterprises Ltd. All rights reserved.
// Logic 1.7.11 / Launcher 1.1.14 / Emulator 1.1.6: every Studio 500 window opens centered
// on the screen. WindowStartupLocation = CenterScreen alone is not enough: Cinnamon / X11 on Linux Mint often places a
// new window itself. So, once per window, on Opened (and again after the first layout pass) the window is moved to the
// center of the working area of its screen, in physical pixels (frame size x RenderScaling).
// Applies to windows that ask for CenterScreen, and to CenterOwner windows that have no owner. A window placed on
// purpose (Manual, e.g. the Launcher view taking the splash's pixels, or a raised Cross Reference) is left alone.
using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;

namespace Studio500.Desktop;

public static class WindowCentering
{
    static bool s_installed;
    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Window, object> s_done = new();

    /// <summary>Windows centered so far (checks).</summary>
    public static int Centered { get; private set; }

    /// <summary>Hook every window of this process (call once, from the App).</summary>
    public static void Install()
    {
        if (s_installed) return;
        s_installed = true;
        Window.WindowOpenedEvent.AddClassHandler<Window>((w, _) => OnOpened(w));
    }

    public static bool Wants(Window w) =>
        w.WindowStartupLocation == WindowStartupLocation.CenterScreen
        || (w.WindowStartupLocation == WindowStartupLocation.CenterOwner && w.Owner is null);

    static void OnOpened(Window w)
    {
        if (!Wants(w) || s_done.TryGetValue(w, out _)) return;
        s_done.Add(w, new object());
        Center(w);
        Dispatcher.UIThread.Post(() => Center(w), DispatcherPriority.Loaded);
    }

    /// <summary>Top-left that centers a frame of <paramref name="frame"/> pixels in <paramref name="work"/>; never above or
    /// left of the working area (a window larger than the screen keeps its title bar reachable).</summary>
    public static PixelPoint CenteredPosition(PixelRect work, PixelSize frame) =>
        new(work.X + Math.Max(0, (work.Width - frame.Width) / 2), work.Y + Math.Max(0, (work.Height - frame.Height) / 2));

    /// <summary>Move the window to the center of the working area of its screen (primary screen when unknown).</summary>
    public static bool Center(Window w)
    {
        try
        {
            var screens = w.Screens;
            var screen = screens.ScreenFromWindow(w) ?? screens.Primary;
            if (screen is null) return false;
            double scale = w.RenderScaling > 0 ? w.RenderScaling : screen.Scaling;
            var size = w.FrameSize ?? w.ClientSize;
            var px = new PixelSize((int)Math.Ceiling(size.Width * scale), (int)Math.Ceiling(size.Height * scale));
            w.Position = CenteredPosition(screen.WorkingArea, px);
            Centered++;
            return true;
        }
        catch { return false; }
    }
}
