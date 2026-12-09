// Copyright (c) Bartlow Enterprises Ltd. All rights reserved.
// Launcher 1.1.9: the app a Launcher dialog starts (View / Designer, Logic) keeps focus; the Launcher stays behind it.
// Root cause of the 1.1.8 bug (reproduced on the box under xfwm4, 26 Nov 2026): Avalonia's Window.ShowDialog completion calls
// owner.Activate() when the dialog closes, and the Launcher then started the app on the UI thread and blocked in
// StartAndWatch for up to 2.5 s. The dialog close and the Launcher activation were only sent to the X server after that
// block, so they landed after the View window had mapped and raised the Launcher over it (View kept keyboard focus, the
// Launcher sat on top). Fix: let the dialog close and the owner activation finish first (settle), start the app off the UI
// thread, then raise the new app's window once it maps, and re-raise it if the Launcher is re-activated without any user
// input in the guard window. The Launcher never calls Activate() on itself after a launch.
namespace Studio500.Core.Studio;

public static class LaunchFocus
{
    /// <summary>Wait after a dialog closes so Avalonia's owner.Activate() is processed before the app starts.</summary>
    public const int SettleMs = 150;
    /// <summary>How long to wait for the started app's first window.</summary>
    public const int RaiseTimeoutMs = 10000;
    public const int PollMs = 150;
    /// <summary>After the raise, a Launcher activation with no user input in this window re-raises the app.</summary>
    public const int GuardMs = 2500;

    /// <summary>Order of a launch from a Launcher dialog (Verify reads it; LauncherWindow.RunAfterDialog follows it).</summary>
    public static readonly string[] AfterDialogSteps =
    {
        "dialog closed (Avalonia activates the owner)",
        "settle " + SettleMs + " ms on the UI thread",
        "start the app off the UI thread (StartAndWatch no longer blocks the Launcher)",
        "raise the started app's window when it maps",
        "guard " + GuardMs + " ms: re-raise the app if the Launcher is activated without user input",
    };

    /// <summary>Window ids from `wmctrl -lp` lines ("0x0180000f  0 1209992 host Title") whose pid is in <paramref name="pids"/>.</summary>
    public static List<string> WmctrlWindows(string listing, ISet<int> pids)
    {
        var ids = new List<string>();
        foreach (var line in (listing ?? "").Split('\n'))
        {
            var parts = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length >= 3 && int.TryParse(parts[2], out var p) && pids.Contains(p) && parts[1] != "-1")
                ids.Add(parts[0]);
        }
        return ids;
    }

    /// <summary>The pid and every descendant (a wrapper script or dotnet host may own the window through a child).</summary>
    public static HashSet<int> WithDescendants(int pid, IEnumerable<(int Pid, int ParentPid)> table)
    {
        var all = table.ToList();
        var set = new HashSet<int> { pid };
        bool grew = true;
        while (grew)
        {
            grew = false;
            foreach (var (p, pp) in all)
                if (set.Contains(pp) && set.Add(p)) grew = true;
        }
        return set;
    }

    /// <summary>Linux process table from /proc/[pid]/stat (field 4 is the parent pid). Empty elsewhere.</summary>
    public static List<(int Pid, int ParentPid)> ProcTable()
    {
        var list = new List<(int, int)>();
        if (!Directory.Exists("/proc")) return list;
        foreach (var dir in Directory.EnumerateDirectories("/proc"))
        {
            if (!int.TryParse(Path.GetFileName(dir), out var pid)) continue;
            try
            {
                var stat = File.ReadAllText(Path.Combine(dir, "stat"));
                int close = stat.LastIndexOf(')');
                var rest = stat[(close + 2)..].Split(' ');
                if (rest.Length > 1 && int.TryParse(rest[1], out var ppid)) list.Add((pid, ppid));
            }
            catch { /* process went away */ }
        }
        return list;
    }

    /// <summary>True when an activation of the Launcher inside the guard window should hand focus back to the app.</summary>
    public static bool ShouldReRaise(DateTime nowUtc, DateTime guardUntilUtc, bool userInputSinceLaunch) =>
        nowUtc < guardUntilUtc && !userInputSinceLaunch;
}
