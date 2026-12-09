// Copyright (c) Bartlow Enterprises Ltd. All rights reserved.
// Logic 1.7.10 process-exit check. STUDIO500_EXIT_CHECK=OUTDIR only PREPARES the windows a user would have
// open (Logic: a B3 data file window plus a Cross Reference window collapsed to its tab; Machine Sim: Operator Station),
// then writes OUTDIR/<module>-ready.txt. The box script closes the main window through the window manager (a real
// window X) and checks that the process exits within 3 seconds and its run-state file is gone. Writes only into OUTDIR.
using Avalonia.Controls;
using Avalonia.Threading;
using Studio500.Core.Studio;

namespace Studio500.Desktop;

public sealed partial class MainWindow
{
    internal const string ExitCheckEnv = "STUDIO500_EXIT_CHECK";

    async void RunExitCheckPrep(string dir)
    {
        async Task Settle(int ms = 300) { await Task.Delay(ms); Dispatcher.UIThread.RunJobs(); }
        var lines = new List<string> { "pid " + Environment.ProcessId };
        try
        {
            Directory.CreateDirectory(dir);
            OpenDataWindow("B3", newWindow: false); await Settle(500);
            var xw = ShowCrossReference("B3:0/15"); await Settle(300);
            if (xw is not null) { CollapseXref(xw); await Settle(300); }
            lines.Add("data windows " + _children.Count(c => c is DataFileWindow));
            lines.Add("xref collapsed " + (xw is not null && xw.IsCollapsed && !xw.IsVisible));
            lines.Add("run-state " + RunStateFiles.Read(RunStateFiles.Logic, prune: false, selfPid: -1).Any(r => r.Pid == Environment.ProcessId));
            Activate();
        }
        catch (Exception ex) { lines.Add("error " + ex.Message); }
        File.WriteAllLines(Path.Combine(dir, "logic-ready.txt"), lines);
    }
}
