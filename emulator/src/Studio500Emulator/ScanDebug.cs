using Studio500.Ladder;

namespace Studio500Emulator;

/// <summary>One instruction evaluation on a rung. Studio 500 addition, not a PLC or RSLogix field.</summary>
public sealed class InstructionEval
{
    public int Index { get; init; }
    public string Mnemonic { get; init; } = "";
    public string[] Operands { get; init; } = Array.Empty<string>();
    public string? Path { get; init; }
    public bool Incoming { get; init; }
    public bool Outgoing { get; init; }
    /// <summary>True when this instruction had power in and dropped the rung (the usual "holding" contact).</summary>
    public bool Holding => Incoming && !Outgoing;
}

/// <summary>The last evaluated rung, with per-instruction true/false state. Studio 500 addition.</summary>
public sealed class LastRungEval
{
    public int File { get; init; }
    public int Rung { get; init; }
    public List<InstructionEval> Instructions { get; init; } = new();
}

/// <summary>Where the engine will execute next, or where it stopped. Studio 500 addition.</summary>
public sealed class DebugPosition
{
    public int File { get; init; }
    public int Rung { get; init; }
    /// <summary>"before" = stopped in front of this rung; "after" = this rung just finished; "idle" = between scans.</summary>
    public string Phase { get; init; } = "idle";
}

public enum DebugBpKind { Rung, Data }
public enum DebugBpCondition { Any, Eq, Ne, Gt, Lt, Rising, Falling }

/// <summary>A Studio 500 breakpoint. Rung breakpoints stop in front of the rung (RSLogix help 199500 wording for SLC S:18/S:19 is "stop in front of"; that help does not apply to MicroLogix). Data breakpoints stop after the rung that produced the change.</summary>
public sealed class DebugBreakpoint
{
    public int Id { get; init; }
    public DebugBpKind Kind { get; init; }
    public int? File { get; init; }
    public int? Rung { get; init; }
    public string? Address { get; init; }
    public DebugBpCondition Condition { get; init; } = DebugBpCondition.Any;
    public int? Value { get; init; }
}

/// <summary>
/// Studio 500 step-through, pause, and breakpoints. Not MicroLogix or RSLogix 500 behavior
/// (RSLogix help 215781: "Test Single Step: Does not apply to MicroLogix controllers").
/// Exposed only on the admin HTTP API, never over DF1 or EtherNet/IP.
/// </summary>
public sealed class ScanDebug
{
    public bool Paused { get; private set; }
    public bool MidScan { get; internal set; }
    /// <summary>Default true: while paused by Studio 500, timer ACC does not include the pause interval. See ConsumeFrozenDt.</summary>
    public bool FreezeTimersWhenPaused { get; set; } = true;
    public DebugPosition Position { get; internal set; } = new() { File = 2, Rung = 0, Phase = "idle" };
    public LastRungEval? LastRung { get; private set; }
    public string? LastStopReason { get; private set; }
    public IReadOnlyList<DebugBreakpoint> Breakpoints => _breakpoints;
    public bool UseInstrumentedScan => MidScan || Paused || _pending != Pending.None || _breakpoints.Count > 0;
    /// <summary>Paused at a scan boundary with no pending command: ScanOnce is a no-op.</summary>
    public bool IsPausedIdle => Paused && !MidScan && _pending == Pending.None;

    internal enum Pending { None, StepRung, StepScan, RunToEndOfFile, GoSingleScan }
    internal Pending _pending;
    internal int _runToFile;
    internal int _rungBudget = -1;
    internal bool Halted;
    internal bool AllowOneScan;
    internal double ScanDt;
    internal bool ScanFirst;
    internal readonly List<(int File, int Rung, int Depth)> Stack = new();
    internal int? UnfinishedFile;
    internal int? UnfinishedRung;
    internal List<LadderElement>? UnfinishedRemaining;
    internal bool UnfinishedIncoming;
    internal int UnfinishedDepth;
    internal List<InstructionEval>? Recording;

    readonly List<DebugBreakpoint> _breakpoints = new();
    int _nextId = 1;
    bool _freezeNextDt;
    readonly Dictionary<int, int> _watch = new(); // breakpoint id -> last signed value
    (int File, int Rung)? _skipBpOnce;


    void ArmSkipBpAtCurrent()
    {
        if (Position.Phase == "before")
            _skipBpOnce = (Position.File, Position.Rung);
    }

    public void Pause(string reason = "pause")
    {
        Paused = true;
        LastStopReason = reason;
        if (Position.Phase == "idle")
            Position = new DebugPosition { File = Position.File, Rung = Position.Rung, Phase = MidScan ? "before" : "idle" };
    }

    public void Resume()
    {
        ArmSkipBpAtCurrent();
        if (Paused && FreezeTimersWhenPaused)
            _freezeNextDt = true;
        Paused = false;
        LastStopReason = null;
        _pending = Pending.None;
        _rungBudget = -1;
        AllowOneScan = false;
    }

    public void RequestStepRung()
    {
        ArmSkipBpAtCurrent();
        if (Paused && FreezeTimersWhenPaused) _freezeNextDt = true;
        Paused = false;
        _pending = Pending.StepRung;
        _rungBudget = 1;
        LastStopReason = null;
    }

    public void RequestStepScan()
    {
        ArmSkipBpAtCurrent();
        if (Paused && FreezeTimersWhenPaused) _freezeNextDt = true;
        Paused = false;
        _pending = Pending.StepScan;
        _rungBudget = -1;
        LastStopReason = null;
    }

    public void RequestRunToEndOfFile(int file)
    {
        ArmSkipBpAtCurrent();
        if (Paused && FreezeTimersWhenPaused) _freezeNextDt = true;
        Paused = false;
        _pending = Pending.RunToEndOfFile;
        _runToFile = file;
        _rungBudget = -1;
        LastStopReason = null;
    }

    public void RequestGoSingleScan()
    {
        ArmSkipBpAtCurrent();
        if (Paused && FreezeTimersWhenPaused) _freezeNextDt = true;
        Paused = false;
        _pending = Pending.GoSingleScan;
        _rungBudget = -1;
        AllowOneScan = true;
        LastStopReason = null;
    }

    public void SetFreezeTimers(bool freeze)
    {
        FreezeTimersWhenPaused = freeze;
        if (!freeze) _freezeNextDt = false;
    }

    /// <summary>On the first scan after a freeze-pause, return true so the engine uses dt = 0 and restarts the clock. Mid-scan remaining rungs keep the dt computed at the start of that scan.</summary>
    public bool ConsumeFrozenDt()
    {
        if (!_freezeNextDt) return false;
        _freezeNextDt = false;
        return true;
    }

    public void OnProcessorModeChanged()
    {
        ResetExecution("mode change");
    }

    public void ResetExecution(string reason)
    {
        MidScan = false;
        Halted = false;
        _pending = Pending.None;
        _rungBudget = -1;
        AllowOneScan = false;
        Stack.Clear();
        ClearUnfinished();
        Position = new DebugPosition { File = 2, Rung = 0, Phase = "idle" };
        if (Paused) LastStopReason = reason;
    }

    public void ClearUnfinished()
    {
        UnfinishedFile = UnfinishedRung = null;
        UnfinishedRemaining = null;
        UnfinishedDepth = 0;
    }

    public DebugBreakpoint AddRungBreakpoint(int file, int rung)
    {
        var bp = new DebugBreakpoint { Id = _nextId++, Kind = DebugBpKind.Rung, File = file, Rung = rung };
        _breakpoints.Add(bp);
        return bp;
    }

    public DebugBreakpoint AddDataBreakpoint(string address, DebugBpCondition condition, int? value, int current)
    {
        var bp = new DebugBreakpoint
        {
            Id = _nextId++,
            Kind = DebugBpKind.Data,
            Address = address,
            Condition = condition,
            Value = value,
        };
        _breakpoints.Add(bp);
        _watch[bp.Id] = current;
        return bp;
    }

    public bool RemoveBreakpoint(int id)
    {
        int n = _breakpoints.RemoveAll(b => b.Id == id);
        _watch.Remove(id);
        return n > 0;
    }

    public void ClearBreakpoints()
    {
        _breakpoints.Clear();
        _watch.Clear();
    }

    internal void StopBefore(int file, int rung, string reason)
    {
        Paused = true;
        Halted = true;
        _pending = Pending.None;
        _rungBudget = 0;
        LastStopReason = reason;
        Position = new DebugPosition { File = file, Rung = rung, Phase = "before" };
    }

    internal void StopAfter(int file, int rung, string reason, bool moreInFile)
    {
        Paused = true;
        Halted = true;
        _pending = Pending.None;
        _rungBudget = 0;
        LastStopReason = reason;
        Position = moreInFile
            ? new DebugPosition { File = file, Rung = rung + 1, Phase = "before" }
            : new DebugPosition { File = file, Rung = rung, Phase = "after" };
    }

    internal void AtScanBoundary()
    {
        MidScan = false;
        Halted = false;
        AllowOneScan = false;
        Stack.Clear();
        ClearUnfinished();
        Position = new DebugPosition { File = 2, Rung = 0, Phase = Paused ? "idle" : "idle" };
        if (_pending is Pending.StepScan or Pending.GoSingleScan)
        {
            Paused = true;
            LastStopReason = _pending == Pending.GoSingleScan ? "go-single-scan" : "step-scan";
            _pending = Pending.None;
        }
        else if (_pending == Pending.RunToEndOfFile)
        {
            // File was not reached this scan. Stay pending only if still running; step-style commands end.
            _pending = Pending.None;
            Paused = true;
            LastStopReason = "run-to-end-of-file: file not completed in this scan";
        }
        else
            _pending = Pending.None;
        _rungBudget = -1;
    }

    internal bool ShouldStopBefore(int file, int rung)
    {
        if (_skipBpOnce is { } skip && skip.File == file && skip.Rung == rung)
        {
            _skipBpOnce = null;
            return false;
        }
        foreach (var bp in _breakpoints)
        {
            if (bp.Kind == DebugBpKind.Rung && bp.File == file && bp.Rung == rung)
                return true;
        }
        return false;
    }

    internal bool ConsumeRungBudget()
    {
        if (_rungBudget < 0) return false;
        if (_rungBudget <= 1)
        {
            _rungBudget = 0;
            return true;
        }
        _rungBudget--;
        return false;
    }

    internal bool ShouldStopAfterFile(int file, int rung, bool lastInFile)
        => _pending == Pending.RunToEndOfFile && file == _runToFile && lastInFile;

    internal void CommitLastRung(int file, int rung, List<InstructionEval> ev)
    {
        LastRung = new LastRungEval { File = file, Rung = rung, Instructions = ev };
        Position = new DebugPosition { File = file, Rung = rung, Phase = "after" };
    }

    internal void SnapshotWatches(Func<string, int> read)
    {
        foreach (var bp in _breakpoints)
        {
            if (bp.Kind != DebugBpKind.Data || bp.Address is null) continue;
            _watch[bp.Id] = read(bp.Address);
        }
    }

    internal DebugBreakpoint? DataHit(Func<string, int> read)
    {
        foreach (var bp in _breakpoints)
        {
            if (bp.Kind != DebugBpKind.Data || bp.Address is null) continue;
            int now = read(bp.Address);
            _watch.TryGetValue(bp.Id, out int prev);
            bool hit = bp.Condition switch
            {
                DebugBpCondition.Any => now != prev,
                DebugBpCondition.Eq => bp.Value is int v && now == v && now != prev,
                DebugBpCondition.Ne => bp.Value is int v && now != v && now != prev,
                DebugBpCondition.Gt => bp.Value is int v && now > v && !(prev > v),
                DebugBpCondition.Lt => bp.Value is int v && now < v && !(prev < v),
                DebugBpCondition.Rising => prev == 0 && now != 0,
                DebugBpCondition.Falling => prev != 0 && now == 0,
                _ => false,
            };
            _watch[bp.Id] = now;
            if (hit) return bp;
        }
        return null;
    }
}
