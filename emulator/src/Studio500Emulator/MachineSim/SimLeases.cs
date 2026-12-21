using System.Text.Json;

namespace Studio500Emulator.MachineSim;

// G1 (Operator Station): hold lease for {"pressed":true,"holdMs":n}.
// - holdMs is clamped to MinHoldMs..MaxHoldMs (100..10000 ms). A repeat {"pressed":true,"holdMs":n} renews it.
// - Lease time is wall-clock: EmulatorHost.Clock, the same TimeProvider as the scan loop and TON. It keeps counting while
//   the sim is paused. Reason: the panel keeps renewing while it is alive, so pausing never drops a held button; when
//   the panel is dead the lease must still run out, and sim time (which stops in pause) would hold the input forever.
// - Expiry is handled under Gate in AfterScanUnderGate (every scan-loop iteration, every sim state) and before each
//   /sim/step scan. The release is SetPressed(id, false) on the model, which the model applies on its next tick:
//   while paused the field image is frozen (section 5), so I: drops on /sim/step or on the first tick after /sim/run.
// - Stall rule: renewals need Gate, so time when the scan loop could not run (Gate held by a download, an online
//   edit or a long request) must not count against the panel. If two lease checks are more than StallMs apart,
//   every deadline moves out by the gap. Seen live 11/24: an r4 download held Gate past a 500 ms lease.
// - Expiry allocates only when a lease actually expires (one log line). The per-scan check is a loop over a fixed array.
public sealed partial class SimRuntime
{
    public const int MinHoldMs = 100;
    public const int MaxHoldMs = 10000;
    public const int MaxLeases = 64;

    private readonly string?[] _leaseIds = new string?[MaxLeases];
    private readonly long[] _leaseDeadline = new long[MaxLeases];
    private int _leaseCount;
    private long _leaseExpiries;
    private long _leaseLastCheck;

    /// <summary>A gap between lease checks longer than this is a stall and is not counted (scan period is 1-10 ms).</summary>
    public const int StallMs = 50;

    /// <summary>Leases that ran out since load (shown in /sim/status).</summary>
    public long LeaseExpiries => _leaseExpiries;

    /// <summary>Active lease count (tests).</summary>
    public int LeaseCount => _leaseCount;

    private void SetLease(string id, int holdMs)
    {
        var clock = _host.Clock;
        long deadline = clock.GetTimestamp() + (long)(holdMs / 1000.0 * clock.TimestampFrequency);
        int free = -1;
        for (int i = 0; i < MaxLeases; i++)
        {
            if (_leaseIds[i] == id) { _leaseDeadline[i] = deadline; return; }
            if (free < 0 && _leaseIds[i] is null) free = i;
        }
        if (free < 0) throw new InvalidDataException($"too many held buttons (max {MaxLeases} leases)");
        if (_leaseCount == 0) _leaseLastCheck = clock.GetTimestamp();
        _leaseIds[free] = id;
        _leaseDeadline[free] = deadline;
        _leaseCount++;
    }

    private void DropLease(string id)
    {
        if (_leaseCount == 0) return;
        for (int i = 0; i < MaxLeases; i++)
            if (_leaseIds[i] == id) { _leaseIds[i] = null; _leaseCount--; return; }
    }

    private void ClearLeases()
    {
        Array.Clear(_leaseIds);
        _leaseCount = 0;
    }

    private void ExpireLeasesUnderGate()
    {
        var clock = _host.Clock;
        long now = clock.GetTimestamp();
        long gap = now - _leaseLastCheck;
        _leaseLastCheck = now;
        if (gap > StallMs * clock.TimestampFrequency / 1000)
            for (int i = 0; i < MaxLeases; i++) if (_leaseIds[i] is not null) _leaseDeadline[i] += gap;
        for (int i = 0; i < MaxLeases; i++)
        {
            string? id = _leaseIds[i];
            if (id is null || now < _leaseDeadline[i]) continue;
            _leaseIds[i] = null;
            _leaseCount--;
            _leaseExpiries++;
            bool released = false;
            try { released = ControlsResolver(_model)?.SetPressed(id, false) ?? false; }
            catch (Exception ex) { _pendingLog = $"Machine Sim lease release of '{id}' threw: {ex.Message}"; continue; }
            _pendingLog = released
                ? $"Machine Sim: hold lease on '{id}' ran out with no renewal; released."
                : $"Machine Sim: hold lease on '{id}' ran out, but the model refused the release.";
        }
    }

    private object[] LeasesForStatus()
    {
        if (_leaseCount == 0) return Array.Empty<object>();
        var clock = _host.Clock;
        long now = clock.GetTimestamp();
        var list = new List<object>();
        for (int i = 0; i < MaxLeases; i++)
            if (_leaseIds[i] is string id)
                list.Add(new { id, msLeft = Math.Max(0, Math.Round((_leaseDeadline[i] - now) * 1000.0 / clock.TimestampFrequency)) });
        return list.ToArray();
    }

    // ---------------- G2: physical output terminals ----------------

    /// <summary>
    /// Terminal words per slot, the IPhysicalOutputs view the sim's O: conditions read: 0 in Program, Fault and Suspend,
    /// output forces applied, reserved words 0. Slot 0 is the embedded O:0; then every configured expansion slot,
    /// with an empty words list when the module has no outputs. Caller holds Gate.
    /// </summary>
    private object[] OutputSlotsUnderGate()
    {
        var layout = _io.Layout;
        var slots = new List<object>();
        object Words(int slot)
        {
            var words = new List<object>();
            for (int f = 0; f < layout.OutputWordCount; f++)
            {
                var (s, w) = layout.OutputMap[f];
                if (s != slot) continue;
                var k = layout.Outputs[f].Kind;
                words.Add(new { word = w, index = f, kind = k.ToString().ToLowerInvariant(), value = _outputs.Get(f) });
            }
            return words.ToArray();
        }
        slots.Add(new { slot = 0, catalog = layout.Catalog, words = Words(0) });
        foreach (var m in layout.Expansion)
            slots.Add(new { slot = m.Slot, catalog = m.Catalog, words = Words(m.Slot) });
        return slots.ToArray();
    }

    /// <summary>GET /sim/outputs. Works with or without a sim loaded (the terminals exist either way).</summary>
    public string OutputsJson()
    {
        lock (_host.Gate)
        {
            var mode = PhysicalOutputs.ModeOf(_host.Data, out bool suspend);
            bool live = !(mode is ProcessorMode.Program or ProcessorMode.Fault or ProcessorMode.Test || suspend);
            return JsonSerializer.Serialize(new
            {
                ok = true,
                mode = suspend ? "Suspend" : mode.ToString(),
                terminalsLive = live,
                testModeNote = mode == ProcessorMode.Test ? PhysicalOutputs.TestModeNote : null,
                sim = Name(_state),
                slots = OutputSlotsUnderGate(),
            });
        }
    }
}
