// Copyright (c) Bartlow Enterprises Ltd. All rights reserved.
// `Studio500.Client station ...` (Logic 1.7.8 / Launcher 1.1.11): the Start Station backend without a window, for checks and
// the headless live test. Loopback only: 127.0.0.1:44838 / admin 17651. Never 0.0.0.0, 44819 or 17632.
//   station list [<projects root>]                 machine rows (Customer / Machine, Logic, Sim, View, Runtime); read-only
//   station plan <machine dir | file>              what Start Station would do; no process, no network
//   station start <machine dir | file> [--emulator <Studio500Emulator(.Ui).dll>] [--log <file>]
//                                                  start or reuse the emulator, /sim/load + /sim/run, /mode RemoteRun;
//                                                  prints started_pid=N (or reused=true) for cleanup by the caller
using Studio500.Core.Studio;

static class StationCommand
{
    public static int Run(string[] args)
    {
        if (args.Length < 1) { Console.Error.WriteLine("usage: station list [root] | station plan <machine dir> | station start <machine dir> [--emulator <dll>] [--log <file>]"); return 1; }
        try
        {
            switch (args[0])
            {
                case "list":
                {
                    var root = args.Length > 1 ? args[1] : ProjectsFolder.Current();
                    var rows = StationFolders.Scan(root);
                    Console.WriteLine("root: " + root + "  (" + rows.Count + " stations)");
                    foreach (var r in rows)
                        Console.WriteLine(r.Title + "  | start=" + (r.CanStart ? "yes" : "no") + "  | " + string.Join("  ", r.Pills.Select(p => p.Pill + "=" + Path.GetFileName(p.Path))));
                    return 0;
                }
                case "plan":
                {
                    if (args.Length < 2) return 1;
                    var p = StartStation.Plan(args[1]);
                    Console.WriteLine("station: " + p.Title);
                    Console.WriteLine("logic: " + p.LogicPath);
                    Console.WriteLine("sim: " + (p.SimPath ?? "(none)"));
                    Console.WriteLine("io-config: " + (p.IoConfig ?? "(none)"));
                    Console.WriteLine("catalog: " + (p.Catalog ?? "(from program)"));
                    Console.WriteLine("endpoint: " + p.Endpoint + " admin " + p.AdminPort);
                    Console.WriteLine("logic args: " + string.Join(" ", StartStation.LogicArgs(p)));
                    return 0;
                }
                case "start":
                {
                    if (args.Length < 2) return 1;
                    string? emu = null, log = null;
                    for (int i = 2; i < args.Length; i++)
                    {
                        if (args[i] == "--emulator" && i + 1 < args.Length) emu = args[++i];
                        else if (args[i] == "--log" && i + 1 < args.Length) log = args[++i];
                        else { Console.Error.WriteLine("unknown option " + args[i]); return 1; }
                    }
                    emu ??= StationProcess.FindEmulator();
                    log ??= Path.Combine(LogicProjectArchive.RunCacheRoot(), "station-emulator.log");
                    Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(log))!);
                    var plan = StartStation.Plan(args[1]);
                    var backend = new HttpStationBackend(a =>
                    {
                        if (emu is null || !File.Exists(emu)) return null;
                        Console.WriteLine("emulator: " + emu + " " + string.Join(" ", a));
                        return StationProcess.Start(emu, a, log);
                    });
                    var r = StartStation.Run(plan, backend);
                    foreach (var s in r.Steps) Console.WriteLine("  " + s);
                    if (r.StartedPid is int pid) Console.WriteLine("started_pid=" + pid);
                    Console.WriteLine("reused=" + (r.Reused ? "true" : "false"));
                    Console.WriteLine((r.Ok ? "OK: " : "FAILED: ") + r.Message);
                    Console.WriteLine("logic args: " + string.Join(" ", StartStation.LogicArgs(plan)));
                    // Detached: the emulator keeps running after this command exits (the caller stops it by pid).
                    return r.Ok ? 0 : 2;
                }
            }
        }
        catch (InvalidOperationException ex) { Console.Error.WriteLine(ex.Message); return 2; }
        Console.Error.WriteLine("unknown station command " + args[0]);
        return 1;
    }
}
