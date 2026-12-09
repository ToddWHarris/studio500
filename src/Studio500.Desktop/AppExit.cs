// Copyright (c) Bartlow Enterprises Ltd. All rights reserved.
// Logic 1.7.10 / Launcher 1.1.13: a Studio 500 process ends when its main window closes.
// Root cause of the orphaned Logic pid 78974: Avalonia's default ShutdownMode is OnLastWindowClose, and a HIDDEN window
// still counts as open. Cross Reference collapses to its status bar tab with Hide() (Logic 1.7.7), and a hidden window is
// no longer closed together with its owner, so after the Logic window closed the process kept running with no window on
// screen (it also had already removed its run-state file, so nothing showed it). Fix, for Logic, Machine Sim, Setup and
// the Launcher:
//   1. ShutdownMode = OnMainWindowClose.
//   2. After any window closes: if no window is visible any more, every remaining (hidden) window is closed and the
//      app shuts down; if the main window closed but another top-level module window is still on screen (for example
//      the user chose Cancel for unsaved Machine Sim edits during shutdown), that window becomes the main window.
//   3. Program.Main ends the process with Environment.Exit once the lifetime returns, so no stray thread can hold it.
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Interactivity;
using Avalonia.Threading;

namespace Studio500.Desktop;

internal static class AppExit
{
    static IClassicDesktopStyleApplicationLifetime? s_desktop;
    static bool s_stopping;
    static readonly HashSet<Window> s_opened = new();

    /// <summary>Times the safety net closed hidden windows and shut down (checks).</summary>
    internal static int SafetyShutdowns;

    public static void Install(IClassicDesktopStyleApplicationLifetime desktop)
    {
        if (s_desktop is not null) return;
        s_desktop = desktop;
        desktop.ShutdownMode = ShutdownMode.OnMainWindowClose;
        Window.WindowOpenedEvent.AddClassHandler<Window>((w, _) => s_opened.Add(w));
        Window.WindowClosedEvent.AddClassHandler<Window>((w, _) => Dispatcher.UIThread.Post(() => AfterClosed(w), DispatcherPriority.Background));
        desktop.Exit += (_, _) => s_stopping = true;
    }

    /// <summary>The windows still open (shown or hidden), excluding the one that just closed.</summary>
    static List<Window> Remaining(Window? closed) => s_desktop is null ? new() : s_desktop.Windows.Where(x => !ReferenceEquals(x, closed)).ToList();

    static void AfterClosed(Window closed)
    {
        s_opened.Remove(closed);
        var desktop = s_desktop;
        if (desktop is null || s_stopping) return;
        var left = Remaining(closed);
        var visible = left.Where(x => x.IsVisible).ToList();
        if (visible.Count == 0)
        {
            // The main window exists but was never shown yet (a startup prompt closed first): not an exit.
            if (desktop.MainWindow is { } m && !s_opened.Contains(m) && !ReferenceEquals(m, closed)) return;
            SafetyShutdowns++;
            CloseAll(left);
            desktop.Shutdown(0);
            return;
        }
        if (desktop.MainWindow is null || ReferenceEquals(desktop.MainWindow, closed) || !desktop.Windows.Contains(desktop.MainWindow))
        {
            var next = visible.FirstOrDefault(x => x.Owner is null && x.GetType().Name is "MainWindow" or "MachineSimWindow" or "AdminSettingsWindow" or "IoSimWindow" or "LauncherWindow")
                ?? visible.FirstOrDefault(x => x.Owner is null);
            if (next is not null) desktop.MainWindow = next;
        }
    }

    /// <summary>Close every window still open, hidden ones too (a hidden window never gets a close from its owner).</summary>
    internal static void CloseAll(IEnumerable<Window> windows)
    {
        foreach (var x in windows.ToList())
        {
            try { x.Close(); } catch { }
        }
    }

    /// <summary>Program.Main: end the process once the Avalonia lifetime has returned.</summary>
    internal static void Run(Func<int> start)
    {
        int rc = 0;
        try { rc = start(); }
        finally { Environment.Exit(rc); }
    }
}
