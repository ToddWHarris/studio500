using System.Diagnostics;
using System.Text.Json;

namespace Studio500Emulator.MachineSim;

public enum SimState
{
    Unloaded,
    Loaded,
    Running,
    Paused,
    Faulted,
}

/// <summary>
/// Host side of the Machine Sim: one hook, emulator time, pause/step, overrun counter, event drain,
/// and the /sim admin operations (spec sections 1, 4, 7.2, 7.4, 7.6).
/// AfterScanUnderGate and StepUnderGate run under EmulatorHost.Gate. Drain runs outside Gate.
/// The PLC is never faulted by the sim.
/// </summary>
public sealed partial class SimRuntime
{
    /// <summary>Same cap as ScanEngine.ScanOnce (dt &gt; 0.25 s is clamped) so sim time and TON agree after a stall.</summary>
    public static readonly TimeSpan MaxDelta = TimeSpan.FromMilliseconds(250);
    public const int MaxStepScans = 10000;
    public const int RecentEventCount = 64;

    private readonly EmulatorHost _host;
    private readonly IoImage _io;
    private readonly PhysicalOutputs _outputs;
    private readonly DataTableView _view;
    private readonly object _drainLock = new();
    private readonly Queue<string> _recent = new();

    private IScanHook? _hook;
    private ISimModel? _model;
    private volatile SimState _state = SimState.Unloaded;
    private string? _file;
    private IReadOnlyList<string> _errors = Array.Empty<string>();
    private string? _faultMessage;
    private string? _pendingLog;
    private string? _lastRule;

    private bool _haveLast;
    private long _lastTs;
    private TimeSpan _now;
    private long _ticks;
    private long _overruns;
    private long _deltaClamps;
    private double _lastTickUs;
    private double _maxTickUs;

    public SimEventRing Events { get; } = new(1024);
    public ISimModelLoader Loader { get; set; } = new StubSimModelLoader();
    public SimPathPolicy PathPolicy { get; set; }
    /// <summary>Per-hook time budget (spec section 7.2). A tick that takes longer counts one overrun.</summary>
    public TimeSpan HookBudget { get; set; } = TimeSpan.FromMilliseconds(1);

    public SimState State => _state;
    public TimeSpan Now => _now;
    public long Ticks => _ticks;
    public long Overruns => _overruns;
    public long DeltaClamps => _deltaClamps;
    public string? File => _file;
    public string? FaultMessage => _faultMessage;
    public IReadOnlyList<string> Errors => _errors;
    public IPhysicalOutputs Outputs => _outputs;
    public IDataTableView Table => _view;
    public bool HookAttached => _hook is not null && _state != SimState.Faulted;
    /// <summary>The loaded model (read-only), or null. For tools such as the suite's HostCheck; mutate it only under Gate.</summary>
    public ISimModel? Model => _model;
    /// <summary>Maps the loaded model to its runtime controls. Default handles Studio500.Sim (StudioSimHook) and any ISimControls model.</summary>
    public Func<ISimModel?, ISimControls?> ControlsResolver { get; set; } = StudioSimControls.For;

    internal SimRuntime(EmulatorHost host, IoImage io, string? projectFolder)
    {
        _host = host;
        _io = io;
        _outputs = new PhysicalOutputs(() => host.Data, io);
        _view = new DataTableView(() => host.Data);
        PathPolicy = SimPathPolicy.ForCurrentUser(projectFolder);
    }

    // ---------------- under Gate ----------------

    /// <summary>EmulatorHost.SetScanHook (spec section 1). Non-null: attach and run. Null: same as unload.</summary>
    internal void SetHookUnderGate(IScanHook? hook)
    {
        if (hook is null) { UnloadUnderGate(); return; }
        Events.Clear();
        _hook = hook;
        _model = hook as ISimModel;
        _file = null;
        _errors = Array.Empty<string>();
        _io.ClearField();
        _io.FieldActive = true;
        _model?.Reset(_io.Field);
        ResetClock();
        _state = SimState.Running;
    }

    /// <summary>
    /// Called once per scan-loop iteration after ScanOnce (or in place of it when not scanning). Every mode.
    /// The caller must hold EmulatorHost.Gate (the scan loop and /scan do). Public for tests and tools.
    /// </summary>
    public void AfterScanUnderGate()
    {
        if (_leaseCount != 0) ExpireLeasesUnderGate(); // every state, paused included (section 10, G1)
        if (_state != SimState.Running || _hook is null) return;
        var clock = _host.Clock;
        long ts = clock.GetTimestamp();
        TimeSpan delta = TimeSpan.Zero;
        if (_haveLast)
        {
            delta = clock.GetElapsedTime(_lastTs, ts);
            if (delta < TimeSpan.Zero) delta = TimeSpan.Zero;
            if (delta > MaxDelta) { delta = MaxDelta; _deltaClamps++; }
        }
        _lastTs = ts;
        _haveLast = true;
        Invoke(delta);
    }

    private void Invoke(TimeSpan delta)
    {
        var hook = _hook;
        if (hook is null) return;
        _now += delta;
        _ticks++;
        var mode = PhysicalOutputs.ModeOf(_host.Data, out _);
        var ctx = new ScanHookContext(_host.Engine.ScanCount, _now, delta, mode, _view, _outputs, _io.Field);
        long start = Stopwatch.GetTimestamp();
        try
        {
            hook.AfterScan(in ctx);
        }
        catch (Exception ex)
        {
            // Spec section 1: catch, detach, log, sim status Faulted. The PLC is not faulted.
            _state = SimState.Faulted;
            _faultMessage = ex.GetType().Name + ": " + ex.Message;
            _pendingLog = "Machine Sim faulted and detached: " + _faultMessage;
        }
        double us = Stopwatch.GetElapsedTime(start).TotalMilliseconds * 1000.0;
        _lastTickUs = us;
        if (us > _maxTickUs) _maxTickUs = us;
        if (us > HookBudget.TotalMilliseconds * 1000.0) _overruns++;
    }

    private void ResetClock()
    {
        _haveLast = false;
        _now = TimeSpan.Zero;
        _ticks = 0;
        _overruns = 0;
        _deltaClamps = 0;
        _lastTickUs = 0;
        _maxTickUs = 0;
        _faultMessage = null;
        _lastRule = null;
        lock (_drainLock) _recent.Clear();
    }

    /// <summary>Dispose a model that owns resources (the suite's StudioSimHook clears its faults on Dispose). Never throws; an error is logged outside Gate.</summary>
    private void DisposeModelUnderGate(ISimModel? model)
    {
        try { (model as IDisposable)?.Dispose(); }
        catch (Exception ex) { _pendingLog = "Machine Sim model Dispose threw: " + ex.Message; }
    }

    private void UnloadUnderGate()
    {
        DisposeModelUnderGate(_model);
        ClearLeases();
        _hook = null;
        _model = null;
        _file = null;
        _errors = Array.Empty<string>();
        _io.ClearField();
        _io.FieldActive = false;
        Events.Clear();
        ResetClock();
        _state = SimState.Unloaded;
        _host.Hmi.Clear();
    }

    // ---------------- /sim operations (take Gate themselves) ----------------

    public string Load(string? path)
    {
        string full = PathPolicy.Check(path);
        // Emulator 1.1.4: a .s5s (S5BIN v1 kind 2) is authenticated and its sim.json is written to the run cache
        // (~/.cache/studio500/run, never the Projects folder); the loader and HMI whitelist read that copy. A damaged,
        // tampered or wrong-kind file is refused and the current sim stays as it was. /sim/status reports the .s5s.
        string loadPath = full;
        if (SimPathPolicy.IsNative(full))
        {
            try { loadPath = S5sRunCache.Extract(full); }
            catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException)
            {
                lock (_host.Gate)
                {
                    _errors = new[] { Path.GetFileName(full) + ": " + ex.Message };
                    return JsonSerializer.Serialize(new { ok = false, state = Name(_state), file = full, errors = _errors });
                }
            }
        }
        lock (_host.Gate)
        {
            var ctx = new SimLoadContext(loadPath, _io.Layout, _view, Events, PathPolicy.ProjectFolder);
            SimLoadResult result;
            try { result = Loader.Load(ctx); }
            catch (Exception ex) { result = SimLoadResult.Fail("loader: " + ex.Message); }
            if (result.Model is null || result.Errors.Count > 0)
            {
                // Refuse to start on any error (spec section 6). The current sim, if any, is left as it was.
                _errors = result.Errors.Count > 0 ? result.Errors : new[] { "loader returned no model" };
                return JsonSerializer.Serialize(new { ok = false, state = Name(_state), file = full, errors = _errors });
            }
            Events.Clear();
            if (!ReferenceEquals(_model, result.Model)) DisposeModelUnderGate(_model); // a load over a loaded sim replaces it
            ClearLeases();
            _hook = result.Model;
            _model = result.Model;
            _file = full;
            _errors = Array.Empty<string>();
            _io.ClearField();
            _io.FieldActive = true;
            ResetClock();
            _model.Reset(_io.Field);
            _state = SimState.Loaded;
            try { _host.Hmi.ApplyFromSimFile(loadPath); }
            catch (InvalidDataException ex)
            {
                UnloadUnderGate();
                return JsonSerializer.Serialize(new { ok = false, state = Name(_state), file = full, errors = new[] { ex.Message } });
            }
            return JsonSerializer.Serialize(new { ok = true, state = Name(_state), file = _file, hmiWhitelist = _host.Hmi.Allow.Select(a => a.Text).ToArray() });
        }
    }

    public string Run()
    {
        lock (_host.Gate)
        {
            if (_hook is null) throw new InvalidOperationException("no sim loaded");
            if (_state == SimState.Faulted) throw new InvalidOperationException("sim is faulted (" + _faultMessage + "); POST /sim/reset first");
            if (_state != SimState.Running) { _haveLast = false; _state = SimState.Running; } // first tick after resume: Delta = 0
            return Ok();
        }
    }

    public string Pause()
    {
        lock (_host.Gate)
        {
            if (_hook is null) throw new InvalidOperationException("no sim loaded");
            if (_state == SimState.Running) { _state = SimState.Paused; _haveLast = false; }
            return Ok();
        }
    }

    /// <summary>Spec section 1: a step runs ScanOnce plus the hook once. Each step advances emulator time by one scan period.</summary>
    public string Step(string body)
    {
        int scans = 1;
        if (!string.IsNullOrWhiteSpace(body))
        {
            using var doc = JsonDocument.Parse(body);
            if (doc.RootElement.ValueKind == JsonValueKind.Object && doc.RootElement.TryGetProperty("scans", out var s)) scans = s.GetInt32();
        }
        if (scans < 1 || scans > MaxStepScans) throw new InvalidDataException($"scans must be 1..{MaxStepScans}");
        lock (_host.Gate)
        {
            StepUnderGate(scans);
            return Ok();
        }
    }

    internal void StepUnderGate(int scans)
    {
        if (_hook is null) throw new InvalidOperationException("no sim loaded");
        if (_state == SimState.Running) throw new InvalidOperationException("sim is running; POST /sim/pause before stepping");
        if (_state == SimState.Faulted) throw new InvalidOperationException("sim is faulted; POST /sim/reset first");
        var tick = TimeSpan.FromMilliseconds(Math.Max(1, _host.ScanPeriodMs));
        for (int i = 0; i < scans && _state != SimState.Faulted; i++)
        {
            if (_leaseCount != 0) ExpireLeasesUnderGate();
            _host.Engine.ScanOnce();
            Invoke(tick);
        }
        if (_state != SimState.Faulted) _state = SimState.Paused;
        _haveLast = false;
    }

    /// <summary>/sim/reset: clear the field image, devices back to initial state, emulator time 0. Clears a sim fault.</summary>
    public string Reset()
    {
        lock (_host.Gate)
        {
            if (_hook is null) throw new InvalidOperationException("no sim loaded");
            var keep = _state;
            Events.Clear();
            ClearLeases(); // Reset releases every button anyway
            _io.ClearField();
            ResetClock();
            _model?.Reset(_io.Field);
            _state = keep == SimState.Faulted ? SimState.Loaded : keep;
            return Ok();
        }
    }

    /// <summary>POST /sim/device/{id}: press, select, place or remove a part, set an analog value. Under Gate. Refused with no sim.</summary>
    public string DeviceControl(string id, string body) => Control(id, body, device: true);

    /// <summary>POST /sim/fault/{id}: enable, disable or toggle a fault. Under Gate. Refused with no sim.</summary>
    public string FaultControl(string id, string body) => Control(id, body, device: false);

    private string Control(string id, string body, bool device)
    {
        if (string.IsNullOrWhiteSpace(id)) throw new InvalidDataException((device ? "device" : "fault") + " id is required");
        int? holdMs = device ? SimControlRequests.HoldMs(body, out _) : null;
        lock (_host.Gate)
        {
            if (_hook is null || _state == SimState.Unloaded) throw new InvalidOperationException("no sim loaded");
            var c = ControlsResolver(_model) ?? throw new InvalidOperationException("the loaded model has no runtime controls");
            var (ok, action) = device ? SimControlRequests.Device(c, id, body) : SimControlRequests.Fault(c, id, body);
            if (!ok) throw new InvalidDataException($"{action}: no {(device ? "device" : "fault")} '{id}' that accepts it");
            if (!device) return JsonSerializer.Serialize(new { ok = true, id, action, state = Name(_state) });
            // Lease bookkeeping (G1): pressed:true with holdMs sets or renews; pressed:true without it, pressed:false
            // and press (pulse / toggle) drop any lease so the old behaviour is unchanged.
            if (action == "pressed=true" && holdMs is int h)
            {
                int eff = Math.Clamp(h, MinHoldMs, MaxHoldMs);
                SetLease(id, eff);
                return JsonSerializer.Serialize(new { ok = true, id, action, state = Name(_state), holdMs = eff, clamped = eff != h });
            }
            DropLease(id);
            return JsonSerializer.Serialize(new { ok = true, id, action, state = Name(_state) });
        }
    }

    public string Unload()
    {
        lock (_host.Gate)
        {
            UnloadUnderGate();
            return Ok();
        }
    }

    // ---------------- outside Gate ----------------

    /// <summary>Drain the event ring. Called by the scan loop after it leaves Gate, and by /sim/status. No allocation when empty.</summary>
    public void Drain()
    {
        var log = Interlocked.Exchange(ref _pendingLog, null);
        if (log is not null) EmulatorLog.Write(log);
        if (Events.Count == 0) return;
        lock (_drainLock)
        {
            var model = _model;
            while (Events.TryRead(out var e))
            {
                string text;
                try { text = model?.Describe(in e) ?? e.Kind.ToString(); }
                catch (Exception ex) { text = e.Kind + " (describe failed: " + ex.Message + ")"; }
                string line = $"{e.Now.TotalMilliseconds:0} ms: {text}";
                _recent.Enqueue(line);
                while (_recent.Count > RecentEventCount) _recent.Dequeue();
                if (e.Kind == SimEventKind.RuleFired) _lastRule = text;
                if (e.Kind is SimEventKind.FaultOn or SimEventKind.FaultOff) EmulatorLog.Write("Machine Sim " + line);
            }
        }
    }

    public string StatusJson()
    {
        Drain();
        lock (_host.Gate)
        {
            SimModelStatus? ms = null;
            string? statusError = null;
            if (_model is not null)
            {
                try { ms = _model.GetStatus(); }
                catch (Exception ex) { statusError = ex.Message; }
            }
            string[] recent;
            lock (_drainLock) recent = _recent.ToArray();
            var layout = _io.Layout;
            return JsonSerializer.Serialize(new
            {
                ok = true,
                state = Name(_state),
                file = _file,
                errors = _errors,
                fault = _faultMessage,
                devices = ms?.Devices.Select(d => new { id = d.Id, name = d.Name, state = d.State }).ToArray() ?? Array.Empty<object>(),
                lastRule = _lastRule,
                faults = ms?.Faults.Select(f => new { id = f.Id, name = f.Name, active = f.Active }).ToArray() ?? Array.Empty<object>(),
                activeFaults = ms?.Faults.Count(f => f.Active) ?? 0,
                statusError,
                nowMs = _now.TotalMilliseconds,
                ticks = _ticks,
                overruns = _overruns,
                budgetUs = HookBudget.TotalMilliseconds * 1000.0,
                lastTickUs = Math.Round(_lastTickUs, 1),
                maxTickUs = Math.Round(_maxTickUs, 1),
                deltaClamps = _deltaClamps,
                droppedEvents = Events.Dropped,
                rejectedWrites = _io.RejectedWrites,
                recentEvents = recent,
                catalog = layout.Catalog,
                inputWords = layout.InputWordCount,
                outputWords = layout.OutputWordCount,
                fieldActive = _io.FieldActive,
                mode = PhysicalOutputs.ModeOf(_host.Data, out _).ToString(),
                testModeNote = PhysicalOutputs.ModeOf(_host.Data, out _) == ProcessorMode.Test ? PhysicalOutputs.TestModeNote : null,
                currentFile = _host.Engine.Debug.Position.File,
                currentRung = _host.Engine.Debug.Position.Rung,
                breakpointHit = _host.Engine.Debug.Paused && _host.Engine.Debug.LastStopReason is string rs && rs.Contains("breakpoint", StringComparison.Ordinal),
                leases = LeasesForStatus(),
                leaseExpiries = _leaseExpiries,
                outputs = OutputSlotsUnderGate(),
            });
        }
    }

    private string Ok() => JsonSerializer.Serialize(new { ok = true, state = Name(_state), file = _file, nowMs = _now.TotalMilliseconds, ticks = _ticks });

    public static string Name(SimState s) => s.ToString().ToLowerInvariant();
}
