// Copyright (c) Bartlow Enterprises. All rights reserved.
// Logic 1.7.10 / Launcher 1.1.13: a Studio 500 process ends when its main window closes (the orphaned
// Logic pid 78974). Source checks here; the real process-exit test (wmctrl close, PID gone within 3 s, run-state file
// gone) is the box script exit-check.sh.
namespace Studio500.Ladder.Verify;

static class ExitChecks
{
    public static void Run(Action<string, bool, string?> C3, Action<string> Info, string? repoRoot)
    {
        void C(string l, bool c, string? d = "") => C3(l, c, d);
        var root = repoRoot ?? "";
        string Src(string rel) { var p = Path.Combine(root, "src", rel); return File.Exists(p) ? File.ReadAllText(p) : ""; }
        Info("Logic 1.7.10 / Launcher 1.1.13: clean process exit ");
        var ax = Src("Studio500.Desktop/AppExit.cs");
        C("AppExit sets ShutdownMode.OnMainWindowClose", ax.Contains("desktop.ShutdownMode = ShutdownMode.OnMainWindowClose;", StringComparison.Ordinal));
        C("AppExit closes hidden windows and shuts down when no window is visible",
            ax.Contains("if (visible.Count == 0)", StringComparison.Ordinal) && ax.Contains("CloseAll(left);", StringComparison.Ordinal) && ax.Contains("desktop.Shutdown(0);", StringComparison.Ordinal));
        C("AppExit.Run ends the process with Environment.Exit after the lifetime returns", ax.Contains("finally { Environment.Exit(rc); }", StringComparison.Ordinal));
        C("Logic, Machine Sim and Setup install AppExit (not the capture modes)", Src("Studio500.Desktop/App.cs").Contains("AppExit.Install(desktop);", StringComparison.Ordinal));
        C("Desktop and Launcher Program.Main run through AppExit.Run",
            Src("Studio500.Desktop/Program.cs").Contains("AppExit.Run(() => builder.StartWithClassicDesktopLifetime(args));", StringComparison.Ordinal)
            && Src("Studio500.Launcher/Program.cs").Contains("AppExit.Run(() => BuildAvaloniaApp().StartWithClassicDesktopLifetime(args));", StringComparison.Ordinal));
        var sp = Src("Studio500.Launcher/SplashStartup.cs");
        C("Launcher installs AppExit after the splash hand-off and with --no-splash", sp.Split("AppExit.Install(desktop);").Length == 3);
        C("Launcher links AppExit.cs", Src("Studio500.Launcher/Studio500.Launcher.csproj").Contains("AppExit.cs", StringComparison.Ordinal));
        var mw = Src("Studio500.Desktop/MainWindow.cs");
        C("Logic Closed closes every child window (collapsed Cross Reference, data files) and removes logic-<pid>.json",
            mw.Contains("Closed += (_, _) => { _monitor.Stop(); CloseChildWindowsOnExit(); if (!AnyOtherLogicWindow(this)) StopLogicRunState(); };", StringComparison.Ordinal)
            && mw.Contains("_xrefTabs.Clear();", StringComparison.Ordinal));
        C("Machine Sim Closed stops polling, removes sim-<pid>.json and closes Operator Station and Sequence View",
            Src("Studio500.Desktop/MachineSimWindow.cs").Contains("StopSimRunPoll(); _runState.Stop(); try { _station?.Close(); }", StringComparison.Ordinal));
        // every new Thread in the shipped sources is a background thread (none today)
        var bad = new List<string>();
        foreach (var dir in new[] { "Studio500.Desktop", "Studio500.Launcher", "Studio500.Core", "Studio500.Ladder" })
        {
            var d = Path.Combine(root, "src", dir);
            if (!Directory.Exists(d)) continue;
            foreach (var f in Directory.EnumerateFiles(d, "*.cs", SearchOption.AllDirectories))
            {
                if (f.Contains("/bin/") || f.Contains("/obj/")) continue;
                var t = File.ReadAllText(f);
                if (t.Contains("new Thread(", StringComparison.Ordinal) && !t.Contains("IsBackground = true", StringComparison.Ordinal)) bad.Add(Path.GetFileName(f));
            }
        }
        C("no foreground Thread in Desktop, Launcher, Core or Ladder", bad.Count == 0, string.Join(", ", bad));
        var rs = Src("Studio500.Core/Studio/RunStateFiles.cs");
        C("run-state heartbeat is a System.Threading.Timer (background) and is deleted on ProcessExit too",
            rs.Contains("_timer = new Timer(_ => Flush(), null, TimeSpan.Zero, RunStateFiles.Heartbeat);", StringComparison.Ordinal)
            && rs.Contains("AppDomain.CurrentDomain.ProcessExit += (_, _) => Stop();", StringComparison.Ordinal));
    }
}
