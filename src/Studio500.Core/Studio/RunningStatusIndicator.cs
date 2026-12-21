// Copyright (c) Bartlow Enterprises Ltd. All rights reserved.
// The 2x2 green running-status indicator: the exact four-square glyph from Studio 500 Logic
// (EditorChrome OfflineBadge / SetComms), shared by every Studio 500 module so the running state reads the same everywhere.
// Pure rules only (no Avalonia) so Verify can test colors, opacity, geometry and timing without a window.
// The Avalonia control is Studio500.Desktop/RunningStatusBadge.cs (linked into Launcher, Server tray and Emulator).
namespace Studio500.Core.Studio;

/// <summary>Running: animating green. Stopped: static dim checkerboard (stopped, paused, offline, PROG). Fault: all gray.</summary>
public enum RunState { Stopped = 0, Running = 1, Fault = 2 }

/// <summary>One square: color as ARGB bytes, plus the opacity applied to the square.</summary>
public readonly record struct RunCell(byte A, byte R, byte G, byte B, double Opacity)
{
    public string Hex => A == 255 ? $"#{R:X2}{G:X2}{B:X2}" : $"#{A:X2}{R:X2}{G:X2}{B:X2}";
}

/// <summary>Size preset: grid width/height, square margin and corner radius (2x2, equal star rows and columns).</summary>
public readonly record struct RunGeometry(double Size, double Margin, double CornerRadius)
{
    /// <summary>One square's side: (Size / 2) - 2 * Margin.</summary>
    public double Square => Size / 2 - 2 * Margin;
    /// <summary>Gap between two squares: 2 * Margin.</summary>
    public double Gap => 2 * Margin;
}

public static class RunningStatusIndicator
{
    /// <summary>Default (Logic editor band): 28x28, margin 1.5 (11x11 squares, 3 px gap), corner radius 3.</summary>
    public static readonly RunGeometry Default = new(28, 1.5, 3);
    /// <summary>Compact (Launcher tiles, tight status bars): 20x20, margin 1, corner radius 2.</summary>
    public static readonly RunGeometry Compact = new(20, 1, 2);
    /// <summary>Medium: 24x24, margin 1.25, corner radius 2.5.</summary>
    public static readonly RunGeometry Medium = new(24, 1.25, 2.5);

    /// <summary>250 ms per step, 0 -> 1 -> 2 -> 3 -> 0.</summary>
    public const int StepMs = 250;
    public const int Cells = 4;

    public const string EmeraldBrightHex = "#2ECC71";   // rgb(46, 204, 113)
    public const string EmeraldHex = "#1F8A4C";         // rgb(31, 138, 76)
    public const string FaultGrayHex = "#8A94A1";

    public static readonly RunCell EmeraldBright = new(255, 46, 204, 113, 1.0);
    public const double RunningOpacity = 1.0;
    public const double StoppedOpacity = 0.55;
    public const double FaultOpacity = 1.0;

    /// <summary>Next step after <paramref name="step"/> (wraps 3 -> 0).</summary>
    public static int Next(int step) => (step + 1) % Cells;

    /// <summary>Lit square while running: step % 4. -1 when not running.</summary>
    public static int ActiveCell(RunState state, long step) => state == RunState.Running ? (int)(((step % Cells) + Cells) % Cells) : -1;

    /// <summary>Exact look of square <paramref name="index"/> (0 top-left, 1 top-right, 2 bottom-left, 3 bottom-right).</summary>
    public static RunCell Cell(RunState state, long step, int index)
    {
        if (index is < 0 or >= Cells) throw new ArgumentOutOfRangeException(nameof(index));
        switch (state)
        {
            case RunState.Running:
                return index == ActiveCell(state, step)
                    ? new RunCell(255, 46, 204, 113, RunningOpacity)
                    : new RunCell(110, 31, 138, 76, RunningOpacity);
            case RunState.Fault:
                return new RunCell(255, 0x8A, 0x94, 0xA1, FaultOpacity);
            default:
                // Diagonal checkerboard, dim: 0 bright, 1 alpha 178, 2 alpha 140, 3 bright.
                return index switch
                {
                    0 or 3 => new RunCell(255, 46, 204, 113, StoppedOpacity),
                    1 => new RunCell(178, 31, 138, 76, StoppedOpacity),
                    _ => new RunCell(140, 31, 138, 76, StoppedOpacity),
                };
        }
    }

    /// <summary>All four squares for one frame.</summary>
    public static RunCell[] Frame(RunState state, long step) => Enumerable.Range(0, Cells).Select(i => Cell(state, step, i)).ToArray();

    public static string Word(RunState state) => state switch
    {
        RunState.Running => "Running",
        RunState.Fault => "Fault",
        _ => "Stopped",
    };

    // ---------------- state rules per module ----------------

    /// <summary>Logic 1.7.9: animates ONLY online with a good last poll AND the processor in RUN (S:1 mode 6
    /// Remote Run or 30 Run). Offline, PROG, REM PROG, test and download modes are dim; online with no reply is gray.</summary>
    public static RunState ForLogic(bool online, bool lastPollOk, int? modeCode) =>
        !online ? RunState.Stopped : !lastPollOk ? RunState.Fault : IsRunMode(modeCode) ? RunState.Running : RunState.Stopped;

    /// <summary>S:1/0-4 processor mode codes that are RUN: 6 Remote Run and 30 Run (1763-RM001D; StatusFile.Modes).</summary>
    public static bool IsRunMode(int? modeCode) => modeCode is 6 or 30;

    /// <summary>Run-state file mode text for Logic: "offline", "run", "prog" (any other online mode), "no-reply".</summary>
    public static string LogicModeText(bool online, bool lastPollOk, int? modeCode) =>
        !online ? "offline" : !lastPollOk ? "no-reply" : IsRunMode(modeCode) ? "run" : "prog";

    /// <summary>Emulator window: RUN (run enabled, no major fault) animates; PROG / stopped is dim; a major fault is gray.</summary>
    public static RunState ForEmulator(bool runEnabled, bool majorFault) => majorFault ? RunState.Fault : runEnabled ? RunState.Running : RunState.Stopped;

    /// <summary>Machine Sim / Operator Station from GET /sim/status: "running" animates; paused, loaded, unloaded or no emulator
    /// is dim; "faulted", or comms lost after a good connection, is gray.</summary>
    public static RunState ForSim(string? simState, bool reachable, bool wasConnected)
    {
        if (!reachable) return wasConnected ? RunState.Fault : RunState.Stopped;
        return simState switch
        {
            "running" => RunState.Running,
            "faulted" => RunState.Fault,
            _ => RunState.Stopped,
        };
    }

    /// <summary>Server tray / Launcher: running process animates, not running is dim, a status text with fault/error is gray.</summary>
    public static RunState ForService(bool running, string? statusText = null)
    {
        if (!running) return RunState.Stopped;
        if (statusText is not null && (statusText.Contains("fault", StringComparison.OrdinalIgnoreCase) || statusText.Contains("error", StringComparison.OrdinalIgnoreCase)))
            return RunState.Fault;
        return RunState.Running;
    }
}

/// <summary>Launcher: which Studio 500 module a process command line belongs to (for the per-tile running indicator).</summary>
public enum SuiteModule { None, Logic, Admin, MachineSim, Server, Emulator, View }

public static class SuiteModules
{
    static bool Has(string cmd, string token) => cmd.IndexOf(token, StringComparison.OrdinalIgnoreCase) >= 0;

    /// <summary>A whole flag, so "--admin" does not match the Machine Sim "--admin-port 17651".</summary>
    public static bool HasFlag(string cmd, string flag)
    {
        int i = 0;
        while ((i = cmd.IndexOf(flag, i, StringComparison.OrdinalIgnoreCase)) >= 0)
        {
            bool startOk = i == 0 || char.IsWhiteSpace(cmd[i - 1]);
            int e = i + flag.Length;
            bool endOk = e >= cmd.Length || char.IsWhiteSpace(cmd[e]);
            if (startOk && endOk) return true;
            i = e;
        }
        return false;
    }

    /// <summary>Classify one process command line. Studio500.Desktop is Logic unless it carries --admin or --setup (Admin Settings), --io-sim (the Emulator's I/O sim panel, no tile) or
    /// --machine-sim (Machine Sim). Server excludes the --set-user helper. The Launcher itself is None.</summary>
    public static SuiteModule Classify(string? cmd, IEnumerable<string>? viewNames = null)
    {
        if (string.IsNullOrWhiteSpace(cmd)) return SuiteModule.None;
        if (Has(cmd, "Studio500.Launcher")) return SuiteModule.None;
        if (SuiteLayout.CommandRuns(cmd, "Studio500.Desktop"))
            return HasFlag(cmd, "--admin") || HasFlag(cmd, "--setup") ? SuiteModule.Admin : HasFlag(cmd, "--io-sim") ? SuiteModule.None : Has(cmd, "--machine-sim") ? SuiteModule.MachineSim : SuiteModule.Logic;
        if (SuiteLayout.CommandRuns(cmd, "Studio500.Server") && !Has(cmd, "--set-user")) return SuiteModule.Server;
        // Old Ml1100Emulator* names kept as a transition fallback after the 2026-12-21 rename.
        if (Has(cmd, "Studio500Emulator.Ui") || Has(cmd, "Studio500Emulator.dll")
            || Has(cmd, "Ml1100Emulator.Ui") || Has(cmd, "Ml1100Emulator.dll")) return SuiteModule.Emulator;
        foreach (var n in viewNames ?? HmiLaunch.ExecutableNames)
            if (Has(cmd, n + ".dll") || Has(cmd, n + ".exe") || Has(cmd, "/" + n + " ") || cmd.TrimEnd().EndsWith("/" + n, StringComparison.OrdinalIgnoreCase))
                return SuiteModule.View;
        return SuiteModule.None;
    }

    /// <summary>Set of running modules from (pid, command line) pairs, skipping <paramref name="selfPid"/>.</summary>
    public static HashSet<SuiteModule> Running(IEnumerable<(int Pid, string Cmd)> commands, int selfPid, IEnumerable<string>? viewNames = null)
    {
        var set = new HashSet<SuiteModule>();
        foreach (var (pid, cmd) in commands)
        {
            if (pid == selfPid) continue;
            var m = Classify(cmd, viewNames);
            if (m != SuiteModule.None) set.Add(m);
        }
        return set;
    }
}
