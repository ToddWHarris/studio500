// Copyright (c) Bartlow Enterprises Ltd. All rights reserved.
// 0.3.12.3: the one run-state file of this process (Studio500.View.Comms.RunStateFile, Launcher 1.1.12 contract).
// Started only by a real Designer or Runtime window; never by --render-test-*, captures or the CLI modes
// (--version, --validate, --migrate, --compile, --restore exit before any window opens).
using Studio500.View.Comms;

namespace Studio500.View;

public static class RunStateHost
{
    static RunStateFile? _file;
    static bool _exitHooked;
    static readonly List<System.Runtime.InteropServices.PosixSignalRegistration> _signals = new();

    /// <summary>The live file, or null when none is written (harness modes).</summary>
    public static RunStateFile? File => _file;

    public static void Start((bool Running, string Mode) s)
    {
        if (Program.Harness || _file is not null) return;
        Attach(new RunStateFile(running: s.Running, mode: s.Mode));
    }

    /// <summary>Tests: use a file in a temp directory (render tests pass their own RunStateFile).</summary>
    internal static void Attach(RunStateFile f)
    {
        _file?.Dispose();
        _file = f;
        if (!_exitHooked)
        {
            _exitHooked = true;
            AppDomain.CurrentDomain.ProcessExit += (_, _) => Stop();
            // SIGTERM / SIGINT / SIGHUP (logout, kill): delete the file, then the default handling ends the process.
            foreach (var sig in new[] { System.Runtime.InteropServices.PosixSignal.SIGTERM, System.Runtime.InteropServices.PosixSignal.SIGINT, System.Runtime.InteropServices.PosixSignal.SIGHUP })
                try { _signals.Add(System.Runtime.InteropServices.PosixSignalRegistration.Create(sig, _ => Stop())); } catch { /* unsupported platform */ }
        }
    }

    public static void Set((bool Running, string Mode) s) => _file?.Set(s);

    /// <summary>Clean exit: deletes view-&lt;pid&gt;.json.</summary>
    public static void Stop()
    {
        var f = _file;
        _file = null;
        f?.Dispose();
    }
}
