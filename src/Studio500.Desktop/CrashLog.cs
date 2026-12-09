// Copyright (c) Bartlow Enterprises. All rights reserved.
// Logic crash and error log (25 Nov 2026 retest #41). Writes plain text under $XDG_CACHE_HOME/studio500/logs
// (or ~/.cache/studio500/logs; Windows %LOCALAPPDATA%\Studio500\logs). Local file only, never OneDrive.
// A menu or button action that throws is logged and shown in a message instead of closing Logic.
using Avalonia.Threading;

namespace Studio500.Desktop;

public static class CrashLog
{
    public static string Dir
    {
        get
        {
            if (OperatingSystem.IsWindows())
                return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Studio500", "logs");
            var xdg = Environment.GetEnvironmentVariable("XDG_CACHE_HOME");
            var root = string.IsNullOrWhiteSpace(xdg) ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".cache") : xdg;
            return Path.Combine(root, "studio500", "logs");
        }
    }

    /// <summary>One file per day: logic-errors-YYYYMMDD.log. Returns the path written, or null if the write failed.</summary>
    public static string? Write(string what, Exception ex)
    {
        try
        {
            Directory.CreateDirectory(Dir);
            var path = Path.Combine(Dir, "logic-errors-" + DateTime.Now.ToString("yyyyMMdd") + ".log");
            File.AppendAllText(path, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss zzz") + "  " + what + Environment.NewLine
                + ex + Environment.NewLine + Environment.NewLine);
            return path;
        }
        catch { return null; }
    }

    /// <summary>Hook the UI thread and task scheduler so an unexpected exception is logged and shown, not fatal.</summary>
    public static void Install()
    {
        Dispatcher.UIThread.UnhandledException += (_, e) =>
        {
            var path = Write("Unhandled on the UI thread (kept running)", e.Exception);
            e.Handled = true;
            Show(e.Exception, path);
        };
        TaskScheduler.UnobservedTaskException += (_, e) => { Write("Unobserved task exception", e.Exception); e.SetObserved(); };
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            if (e.ExceptionObject is Exception ex) Write("Fatal unhandled exception", ex);
        };
    }

    public static string Message(Exception ex, string? path)
        => "Studio 500 Logic hit an unexpected error and kept running.\n\n" + ex.GetType().Name + ": " + ex.Message
           + (path is null ? "" : "\n\nDetails were saved to " + path);

    public static Avalonia.Controls.Window? MainWindow
        => (Avalonia.Application.Current?.ApplicationLifetime as Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime)?.MainWindow;

    static void Show(Exception ex, string? path)
    {
        try
        {
            var owner = MainWindow;
            if (owner is not null && owner.IsVisible) _ = Ui.Message(owner, "Studio 500 Logic", Message(ex, path));
        }
        catch { /* never throw from the handler */ }
    }
}
