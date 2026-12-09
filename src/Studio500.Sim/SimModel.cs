// Copyright (c) Bartlow Enterprises. All rights reserved.
// Machine Sim evaluator (spec sections 6 Tick order, 7.2-7.4, 7.7, 8, 9). the suite owns Tick (spec 7.2).
// Tick: no allocation, no I/O, no logging. Events go to the preallocated sink. All state is built at load.
// The sim is field wiring: it reads the physical outputs (O: terminals) and the data table, and writes
// field I: inputs only, through ISimFieldInputs. It never touches the program, comms or download.
using Studio500.Sim.Contracts;

namespace Studio500.Sim;

public sealed class SimModel
{
    // ---------- load-time data (immutable after Create) ----------
    private readonly SimIoLayout _layout;
    private readonly ISimEventSink? _events;
    private readonly DeviceRt[] _devices;
    private readonly RuleRt[] _rules;
    private readonly FaultRt[] _faults;
    private readonly ushort[] _desired;      // what devices and rules drive, per flat I: word
    private readonly ushort[] _owned;        // bits a device or rule owns, per word
    private readonly ushort[] _faultable;    // bits a fault may override, per word
    private readonly bool[] _analogOwned;    // analog word driven by a device or stuckAt fault
    private readonly ushort[] _fMask, _fValue;
    private readonly bool[] _fWord;          // analog word overridden this tick
    private readonly int[] _touched;         // words written each tick (owned or faultable)

    public IReadOnlyList<string> DeviceIds { get; }
    public IReadOnlyList<string> DeviceNames { get; }
    public IReadOnlyList<string> RuleIds { get; }
    public IReadOnlyList<string> RuleNames { get; }
    public IReadOnlyList<string> FaultIds { get; }
    public IReadOnlyList<string> FaultNames { get; }
    public SimIoLayout Layout => _layout;

    // ---------- run state ----------
    private bool _paused, _resumeZero;
    public bool Paused => _paused;
    public long Ticks { get; private set; }
    /// <summary>Index of the last rule whose WHEN went false to true, or -1.</summary>
    public int LastRuleFired { get; private set; } = -1;

    public const int EvtDeviceStateCode = 0;

    private SimModel(SimIoLayout layout, ISimEventSink? events, DeviceRt[] devices, RuleRt[] rules, FaultRt[] faults, SimDocument doc)
    {
        _layout = layout; _events = events; _devices = devices; _rules = rules; _faults = faults;
        int n = layout.Inputs.Length;
        _desired = new ushort[n]; _owned = new ushort[n]; _faultable = new ushort[n]; _analogOwned = new bool[n];
        _fMask = new ushort[n]; _fValue = new ushort[n]; _fWord = new bool[n];
        foreach (var d in devices) d.Claim(this);
        foreach (var r in rules) r.Claim(this);
        foreach (var f in faults)
        {
            if (f.Word < 0) continue;
            if (f.IsWord) _analogOwned[f.Word] = true; else _faultable[f.Word] |= (ushort)(1 << f.Bit);
        }
        var touched = new List<int>();
        for (int w = 0; w < n; w++) if (_owned[w] != 0 || _faultable[w] != 0 || _analogOwned[w]) touched.Add(w);
        _touched = touched.ToArray();
        DeviceIds = doc.Devices.Where(d => d.Enabled).Select(d => d.Id).ToArray();
        DeviceNames = doc.Devices.Where(d => d.Enabled).Select(d => d.Name).ToArray();
        RuleIds = doc.Rules.Where(r => r.Enabled).Select(r => r.Id).ToArray();
        RuleNames = doc.Rules.Where(r => r.Enabled).Select(r => r.Name).ToArray();
        FaultIds = doc.Faults.Select(f => f.Id).ToArray();
        FaultNames = doc.Faults.Select(f => f.Name).ToArray();
    }

    /// <summary>Validate and build. Model is null on any Error. table may be null (data table not checked).</summary>
    public static SimModel? Create(SimDocument doc, SimIoLayout layout, ISimTable? table, ISimEventSink? events, out List<SimIssue> issues)
    {
        issues = SimValidator.Validate(doc, layout, table);
        if (SimValidator.HasErrors(issues)) return null;
        SimAddr A(string? t) => SimAddress.TryResolve(t, layout, table, out var a) ? a : default;
        SimAddr Opt(string? t) => string.IsNullOrWhiteSpace(t) ? default : A(t);
        var enabled = doc.Devices.Where(d => d.Enabled).ToList();
        var devs = new List<DeviceRt>();
        foreach (var d in enabled)
        {
            int idx = devs.Count;
            devs.Add(d switch
            {
                CylinderDevice c => new CylinderRt(idx, c, A(c.ExtendOutput), c.Solenoid == "double" ? A(c.RetractOutput) : default, Opt(c.ExtendedSensor), Opt(c.RetractedSensor)),
                MotorDevice m => new MotorRt(idx, m, A(m.RunOutput), A(m.AuxInput)),
                ConveyorDevice cv => new ConveyorRt(idx, cv, A(cv.RunOutput), A(cv.PartPresentInput)),
                PushbuttonDevice pb => new PushbuttonRt(idx, pb, A(pb.Input)),
                SelectorDevice s => new SelectorRt(idx, s, A),
                GenericDevice g => new GenericRt(idx, g, A),
                AnalogDevice an => new AnalogRt(idx, an, A(an.Input), Opt(an.Source), layout),
                _ => throw new NotSupportedException(d.TypeName),
            });
        }
        var rules = doc.Rules.Where(r => r.Enabled).Select((r, i) => new RuleRt(i, r, A)).ToArray();
        var faults = doc.Faults.Select((f, i) =>
        {
            int dev = f.Mode == "deviceJam" ? enabled.FindIndex(d => d.Id == f.Target) : -1;
            return new FaultRt(i, f, f.Mode is "deviceJam" or "master" ? default : A(f.Target), dev, layout);
        }).ToArray();
        return new SimModel(layout, events, devs.ToArray(), rules, faults, doc);
    }

    // ---------- host operations (under the host Gate) ----------

    /// <summary>/sim/reset and load (spec 8: devices to initial state). Writes the initial owned bits to the field.</summary>
    public void Reset(ISimFieldInputs field)
    {
        Array.Clear(_desired);
        foreach (var d in _devices) d.Reset(this);
        foreach (var r in _rules) r.Reset();
        foreach (var f in _faults) f.Reset();
        Ticks = 0; LastRuleFired = -1; _resumeZero = false;
        ComposeFaults();
        WriteOut(field);
    }

    /// <summary>Spec 7.4: devices freeze and the field holds. The host also stops calling Tick while paused.</summary>
    public void Pause() => _paused = true;

    private bool _unloaded;
    public bool Unloaded => _unloaded;
    /// <summary>
    /// Unload: fault enables survive Reset but NOT unload. Every fault is cleared, the model
    /// stops writing (Tick is a no-op) and status lists no active fault. A reload starts from the file as saved.
    /// </summary>
    public void Unload()
    {
        foreach (var f in _faults) f.Enabled = false;
        _unloaded = true;
    }
    /// <summary>The first tick after resume uses Delta = 0, whatever the host passes.</summary>
    public void Resume() { if (_paused) { _paused = false; _resumeZero = true; } }

    /// <summary>the optional master fault-enable (a fault with mode "master"). Off = every other fault is ignored
    /// by ComposeFaults and JamActive, and turning it off clears them all, so one click between scenarios leaves nothing armed.
    /// No master in the file = faults work as before.</summary>
    public bool FaultsArmed { get { foreach (var f in _faults) if (f.Mode == 5) return f.Enabled; return true; } }
    public bool HasFaultMaster { get { foreach (var f in _faults) if (f.Mode == 5) return true; return false; } }

    public bool SetFaultEnabled(string id, bool on)
    {
        if (_unloaded) return false;
        foreach (var f in _faults)
            if (f.Id == id)
            {
                if (f.Mode == 5) { f.Enabled = on; if (!on) foreach (var o in _faults) if (o.Mode != 5) o.Enabled = false; return true; }
                if (on && !FaultsArmed) return false; // master off: a fault cannot be armed
                f.Enabled = on; return true;
            }
        return false;
    }
    public bool FaultEnabled(string id) { foreach (var f in _faults) if (f.Id == id) return f.Enabled; return false; }
    public int ActiveFaultCount { get { int n = 0; foreach (var f in _faults) if (f.Enabled && f.Mode != 5) n++; return n; } }

    /// <summary>Momentary press (pulseMs) or maintained toggle.</summary>
    public bool Press(string id) => Find<PushbuttonRt>(id) is { } p && p.Press();
    public bool SetPressed(string id, bool on) => Find<PushbuttonRt>(id) is { } p && p.SetPressed(on);
    public bool SelectPosition(string id, string position) => Find<SelectorRt>(id) is { } s && s.Select(position);
    public bool PlacePart(string id) => Find<ConveyorRt>(id) is { } c && c.Place();
    public bool RemovePart(string id) => Find<ConveyorRt>(id) is { } c && c.Remove();
    public bool SetAnalog(string id, double value) => Find<AnalogRt>(id) is { } a && a.SetValue(value);

    private T? Find<T>(string id) where T : DeviceRt
    {
        foreach (var d in _devices) if (d.Id == id && d is T t) return t;
        return null;
    }

    public string DeviceStateName(int index) => _devices[index].StateName;
    public int DeviceStateCode(int index) => _devices[index].State;

    /// <summary>The value the model drives on one I: word before faults (for the editor preview).</summary>
    public ushort Desired(int word) => _desired[word];

    // ---------- the tick ----------

    /// <summary>
    /// One tick. Order (spec 6): devices in file order, then rules, then faults last; then the field write.
    /// No allocation, no I/O.
    /// </summary>
    public void Tick(in SimTickContext ctx)
    {
        if (_paused || _unloaded) return;
        long dt = _resumeZero ? 0 : Math.Max(0, ctx.Delta.Ticks);
        _resumeZero = false;
        Ticks++;
        var env = new Env(this, ctx, dt);
        for (int i = 0; i < _faults.Length; i++) _faults[i].PreTick(this, ref env);
        for (int i = 0; i < _devices.Length; i++) _devices[i].Tick(ref env);
        for (int i = 0; i < _rules.Length; i++) _rules[i].Tick(ref env);
        ComposeFaults();
        WriteOut(ctx.Field);
    }

    private void ComposeFaults()
    {
        for (int i = 0; i < _touched.Length; i++) { int w = _touched[i]; _fMask[w] = 0; _fValue[w] = 0; _fWord[w] = false; }
        if (!FaultsArmed) return; // master fault-enable off: every fault is ignored
        // Two passes so the result does not depend on list order: stuckOff (dead bus dropped) is applied last and wins over stuckOn on the same bit.
        for (int pass = 0; pass < 2; pass++)
            for (int i = 0; i < _faults.Length; i++)
            {
                var f = _faults[i];
                if (!f.Enabled || f.Word < 0 || f.Mode == 5) continue;
                if ((f.Mode == 1 && !f.IsWord) != (pass == 1)) continue;
                if (f.IsWord) { _fWord[f.Word] = true; _fValue[f.Word] = f.WordValue; continue; }
                ushort b = (ushort)(1 << f.Bit);
                _fMask[f.Word] |= b;
                if (f.BitValue) _fValue[f.Word] |= b; else _fValue[f.Word] &= (ushort)~b;
            }
    }

    private void WriteOut(ISimFieldInputs field)
    {
        for (int i = 0; i < _touched.Length; i++)
        {
            int w = _touched[i];
            if (_analogOwned[w])
            {
                field.SetWord(w, _fWord[w] ? _fValue[w] : _desired[w], 0xFFFF);
                continue;
            }
            ushort mask = (ushort)(_owned[w] | _faultable[w]);
            ushort value = (ushort)((_desired[w] & ~_fMask[w]) | (_fValue[w] & _fMask[w]));
            field.SetWord(w, value, mask);
        }
    }

    internal void Emit(SimEventKind kind, in SimTickContext ctx, int source, int code, int value)
        => _events?.TryWrite(new SimEventRecord(kind, ctx.ScanCount, ctx.Now, source, code, value));

    internal void SetBit(in SimAddr a, bool on)
    {
        if (a.Kind != SimAddrKind.InputBit) return;
        ushort b = (ushort)(1 << a.Bit);
        if (on) _desired[a.FlatWord] |= b; else _desired[a.FlatWord] &= (ushort)~b;
    }
    internal void SetWord(in SimAddr a, ushort v) { if (a.Kind == SimAddrKind.InputWord) _desired[a.FlatWord] = v; }
    internal void Own(in SimAddr a)
    {
        if (a.Kind == SimAddrKind.InputBit) _owned[a.FlatWord] |= (ushort)(1 << a.Bit);
        else if (a.Kind == SimAddrKind.InputWord) _analogOwned[a.FlatWord] = true;
    }
    internal bool JamActive(int deviceIndex)
    {
        if (!FaultsArmed) return false;
        foreach (var f in _faults) if (f.Enabled && f.Device == deviceIndex) return true;
        return false;
    }

    // ---------- status and text (may allocate; not on the tick path) ----------

    public IReadOnlyList<(string Id, string Name, string State)> DeviceStates()
        => _devices.Select(d => (d.Id, d.Name, d.StateName)).ToArray();
    public IReadOnlyList<(string Id, string Name, bool Active)> FaultStates()
        => _faults.Select(f => (f.Id, f.Name, f.Enabled)).ToArray();

    /// <summary>Text for one event. Uses only names fixed at load, so it is safe outside the host Gate.</summary>
    public string Describe(in SimEventRecord e) => e.Kind switch
    {
        SimEventKind.RuleFired when (uint)e.Source < (uint)_rules.Length => $"rule {_rules[e.Source].Id} ({_rules[e.Source].Name}) fired",
        SimEventKind.DeviceState when (uint)e.Source < (uint)_devices.Length => $"{_devices[e.Source].Id} ({_devices[e.Source].Name}): {_devices[e.Source].NameOf(e.Code)}",
        SimEventKind.FaultOn when (uint)e.Source < (uint)_faults.Length => $"fault {_faults[e.Source].Id} ({_faults[e.Source].Name}) ON",
        SimEventKind.FaultOff when (uint)e.Source < (uint)_faults.Length => $"fault {_faults[e.Source].Id} ({_faults[e.Source].Name}) off",
        _ => $"{e.Kind} {e.Source}:{e.Code}={e.Value}",
    };

    // =====================================================================
    // Runtime pieces
    // =====================================================================

    internal ref struct Env
    {
        public readonly SimModel M;
        public readonly SimTickContext Ctx;
        public readonly long Dt; // 100 ns ticks
        public Env(SimModel m, in SimTickContext ctx, long dt) { M = m; Ctx = ctx; Dt = dt; }

        /// <summary>
        /// I: reads the field image (what the machine is doing, as of the last write; one tick behind the model).
        /// O: reads the physical output terminals (dead in Program and Fault). Other files read the data table.
        /// </summary>
        public bool Bit(in SimAddr a)
        {
            switch (a.Kind)
            {
                case SimAddrKind.InputBit: return (Ctx.Field.Get(a.FlatWord) & (1 << a.Bit)) != 0;
                case SimAddrKind.OutputBit: return Ctx.Outputs.GetBit(a.FlatWord, a.Bit);
                case SimAddrKind.TableBit: return Ctx.Table.TryGetBit(a.File, a.Type, a.Element, a.Sub, a.Bit, out bool v) && v;
                default: return false;
            }
        }

        public int Word(in SimAddr a)
        {
            switch (a.Kind)
            {
                case SimAddrKind.InputWord: return Ctx.Field.Get(a.FlatWord);
                case SimAddrKind.OutputWord: return Ctx.Outputs.Get(a.FlatWord);
                case SimAddrKind.TableWord: return Ctx.Table.TryGetWord(a.File, a.Type, a.Element, a.Sub, out ushort v) ? unchecked((short)v) : 0;
                default: return 0;
            }
        }
    }

    internal const long TicksPerMs = TimeSpan.TicksPerMillisecond;

    /// <summary>One condition with its edge and forMs state (spec 6, 8, 9).</summary>
    internal sealed class CondRt
    {
        private readonly SimAddr _a;
        private readonly int _op; // 0 on, 1 off, 2 rising, 3 falling, 4 above, 5 below, 6 between
        private readonly long _for;
        private readonly double _lo, _hi, _db;
        private bool _prev, _primed, _active;
        private long _acc;
        /// <summary>Result this tick (edge true for one tick; level after forMs).</summary>
        public bool Result { get; private set; }
        /// <summary>The level behind the condition (for edges: the bit is still in its new state). Used for generic delay cancel.</summary>
        public bool Holding { get; private set; }

        public CondRt(SimCondition c, Func<string?, SimAddr> resolve)
        {
            _a = resolve(c.Address);
            _op = c.Op switch { "on" => 0, "off" => 1, "rising" => 2, "falling" => 3, "above" => 4, "below" => 5, _ => 6 };
            _for = (c.ForMs ?? 0) * TicksPerMs;
            _lo = c.Value ?? 0; _hi = c.High ?? _lo; _db = c.Deadband ?? 0;
        }

        public void Reset() { _primed = false; _active = false; _acc = 0; Result = false; Holding = false; }

        public bool Eval(ref Env env)
        {
            bool level;
            if (_op <= 3)
            {
                bool cur = env.Bit(_a);
                if (!_primed) { _prev = cur; _primed = true; }
                bool edge = _op == 2 ? !_prev && cur : _op == 3 ? _prev && !cur : false;
                _prev = cur;
                if (_op == 2) { Holding = cur; Result = edge; return Result; }
                if (_op == 3) { Holding = !cur; Result = edge; return Result; }
                level = _op == 0 ? cur : !cur;
            }
            else
            {
                double v = env.Word(_a);
                switch (_op)
                {
                    case 4: _active = _active ? v > _lo - _db : v > _lo; break;
                    case 5: _active = _active ? v < _lo + _db : v < _lo; break;
                    default: _active = _active ? v >= _lo - _db && v <= _hi + _db : v >= _lo && v <= _hi; break;
                }
                level = _active;
            }
            if (level) { if (_acc < _for) _acc += env.Dt; } else _acc = 0;
            Result = level && _acc >= _for;
            Holding = Result;
            return Result;
        }
    }

    internal abstract class DeviceRt
    {
        public readonly int Index;
        public readonly string Id, Name;
        protected readonly string[] StateNames;
        public int State { get; protected set; }
        private int _reported = -1;
        protected DeviceRt(int index, SimDevice d, string[] names) { Index = index; Id = d.Id; Name = d.Name; StateNames = names; }
        public string StateName => NameOf(State);
        public string NameOf(int code) => (uint)code < (uint)StateNames.Length ? StateNames[code] : code.ToString();
        public abstract void Claim(SimModel m);
        public virtual void Reset(SimModel m) { _reported = -1; }
        public abstract void Tick(ref Env env);
        protected void Report(ref Env env)
        {
            if (State == _reported) return;
            _reported = State;
            env.M.Emit(SimEventKind.DeviceState, env.Ctx, Index, State, 0);
        }
    }

    /// <summary>Cylinder with travel times. Position is exact fixed point: full stroke = extendMs * retractMs * 10000.</summary>
    internal sealed class CylinderRt : DeviceRt
    {
        private static readonly string[] Names = { "Retracted", "Extending", "Extended", "Retracting", "Stopped mid-stroke", "Jammed" };
        private readonly SimAddr _ext, _ret, _extS, _retS;
        private readonly bool _double, _startExtended;
        private readonly int _both; // 0 hold, 1 extend, -1 retract
        private readonly long _full, _extStep, _retStep;
        private long _pos;
        public CylinderRt(int i, CylinderDevice c, SimAddr ext, SimAddr ret, SimAddr extS, SimAddr retS) : base(i, c, Names)
        {
            _ext = ext; _ret = ret; _extS = extS; _retS = retS;
            _double = c.Solenoid == "double"; _startExtended = c.Initial == "extended";
            _both = c.BothOutputsOn switch { "extend" => 1, "retract" => -1, _ => 0 };
            _full = (long)c.ExtendMs * c.RetractMs * TicksPerMs;
            _extStep = c.RetractMs; _retStep = c.ExtendMs;
        }
        public override void Claim(SimModel m) { m.Own(_extS); m.Own(_retS); }
        public override void Reset(SimModel m)
        {
            base.Reset(m);
            _pos = _startExtended ? _full : 0;
            State = _startExtended ? 2 : 0;
            Write(m);
        }
        public override void Tick(ref Env env)
        {
            bool e = env.Bit(_ext), r = _double && env.Bit(_ret);
            int dir = !_double ? (e ? 1 : -1) : e && !r ? 1 : r && !e ? -1 : e && r ? _both : 0;
            bool jam = env.M.JamActive(Index);
            if (dir > 0) _pos = Math.Min(_full, _pos + env.Dt * _extStep);
            else if (dir < 0) _pos = Math.Max(0, _pos - env.Dt * _retStep);
            if (jam && dir != 0) _pos = Math.Clamp(_pos, 1, _full - 1);
            State = _pos >= _full ? 2 : _pos <= 0 ? 0 : jam && dir != 0 ? 5 : dir > 0 ? 1 : dir < 0 ? 3 : 4;
            Write(env.M);
            Report(ref env);
        }
        private void Write(SimModel m) { m.SetBit(_extS, _pos >= _full); m.SetBit(_retS, _pos <= 0); }
    }

    /// <summary>Motor with an aux (feedback) contact: on startMs after the run output, off stopMs after it drops.</summary>
    internal sealed class MotorRt : DeviceRt
    {
        private static readonly string[] Names = { "Stopped", "Starting", "Running", "Stopping", "Jammed" };
        private readonly SimAddr _run, _aux;
        private readonly long _start, _stop;
        private long _acc;
        private bool _auxOn;
        public MotorRt(int i, MotorDevice m, SimAddr run, SimAddr aux) : base(i, m, Names)
        { _run = run; _aux = aux; _start = m.StartMs * TicksPerMs; _stop = m.StopMs * TicksPerMs; }
        public override void Claim(SimModel m) => m.Own(_aux);
        public override void Reset(SimModel m) { base.Reset(m); _acc = 0; _auxOn = false; State = 0; m.SetBit(_aux, false); }
        public override void Tick(ref Env env)
        {
            bool run = env.Bit(_run), jam = env.M.JamActive(Index);
            if (jam) { _auxOn = false; _acc = 0; State = run ? 4 : 0; }
            else if (run)
            {
                if (_auxOn) { _acc = 0; State = 2; }
                else { _acc += env.Dt; if (_acc >= _start) { _auxOn = true; _acc = 0; State = 2; } else State = 1; }
            }
            else
            {
                if (!_auxOn) { _acc = 0; State = 0; }
                else { _acc += env.Dt; if (_acc >= _stop) { _auxOn = false; _acc = 0; State = 0; } else State = 3; }
            }
            env.M.SetBit(_aux, _auxOn);
            Report(ref env);
        }
    }

    /// <summary>Conveyor with manual parts: a placed part travels while the run output is on and arrives after travelMs.</summary>
    internal sealed class ConveyorRt : DeviceRt
    {
        private static readonly string[] Names = { "Empty", "Part moving", "Part waiting", "Part at end", "Jammed" };
        private readonly SimAddr _run, _present;
        private readonly long _travel;
        private bool _part, _placeReq, _removeReq;
        private long _pos;
        public ConveyorRt(int i, ConveyorDevice c, SimAddr run, SimAddr present) : base(i, c, Names)
        { _run = run; _present = present; _travel = c.TravelMs * TicksPerMs; }
        public bool Place() { _placeReq = true; return true; }
        public bool Remove() { _removeReq = true; return true; }
        public override void Claim(SimModel m) => m.Own(_present);
        public override void Reset(SimModel m) { base.Reset(m); _part = _placeReq = _removeReq = false; _pos = 0; State = 0; m.SetBit(_present, false); }
        public override void Tick(ref Env env)
        {
            if (_removeReq) { _part = false; _removeReq = false; _pos = 0; }
            if (_placeReq && !_part) { _part = true; _pos = 0; }
            _placeReq = false;
            bool run = env.Bit(_run), jam = env.M.JamActive(Index);
            if (_part && run && !jam && _pos < _travel) _pos = Math.Min(_travel, _pos + env.Dt);
            bool atEnd = _part && _pos >= _travel;
            State = !_part ? 0 : atEnd ? 3 : jam && run ? 4 : run ? 1 : 2;
            env.M.SetBit(_present, atEnd);
            Report(ref env);
        }
    }

    internal sealed class PushbuttonRt : DeviceRt
    {
        private static readonly string[] Names = { "Released", "Pressed" };
        private readonly SimAddr _in;
        private readonly bool _nc, _momentary;
        private readonly long _pulse;
        private bool _pressed, _pressReq;
        private int _setReq = -1;
        private long _left;
        public PushbuttonRt(int i, PushbuttonDevice p, SimAddr input) : base(i, p, Names)
        { _in = input; _nc = p.NormallyClosed; _momentary = p.Kind == "momentary"; _pulse = p.PulseMs * TicksPerMs; }
        public bool Press() { if (_momentary) _pressReq = true; else _setReq = _pressed ? 0 : 1; return true; }
        public bool SetPressed(bool on) { _setReq = on ? 1 : 0; return true; }
        public override void Claim(SimModel m) => m.Own(_in);
        public override void Reset(SimModel m) { base.Reset(m); _pressed = _pressReq = false; _setReq = -1; _left = 0; State = 0; m.SetBit(_in, _nc); }
        public override void Tick(ref Env env)
        {
            if (_momentary)
            {
                if (_pressReq) { _pressReq = false; _left = _pulse; _pressed = true; }
                else if (_pressed) { _left -= env.Dt; if (_left <= 0) _pressed = false; }
            }
            if (_setReq >= 0) { _pressed = _setReq == 1; _setReq = -1; _left = _pressed ? long.MaxValue : 0; }
            State = _pressed ? 1 : 0;
            env.M.SetBit(_in, _pressed ^ _nc);
            Report(ref env);
        }
    }

    internal sealed class SelectorRt : DeviceRt
    {
        private readonly SimAddr[] _bits;
        private readonly bool[][] _values; // [position][bit]
        private readonly int _initial;
        private int _req = -1;
        public SelectorRt(int i, SelectorDevice s, Func<string?, SimAddr> A) : base(i, s, s.Positions.Select(p => p.Name).ToArray())
        {
            var all = s.Positions.SelectMany(p => p.Inputs.Keys).Select(A).GroupBy(a => a.Text).Select(g => g.First()).ToArray();
            _bits = all;
            _values = s.Positions.Select(p => all.Select(a => p.Inputs.Any(kv => A(kv.Key).Text == a.Text && kv.Value)).ToArray()).ToArray();
            _initial = s.Positions.FindIndex(p => p.Name == s.Initial);
        }
        public bool Select(string name)
        {
            int k = Array.IndexOf(StateNames, name);
            if (k < 0) return false;
            _req = k; return true;
        }
        public override void Claim(SimModel m) { foreach (var b in _bits) m.Own(b); }
        public override void Reset(SimModel m) { base.Reset(m); _req = -1; State = _initial; Write(m); }
        public override void Tick(ref Env env)
        {
            if (_req >= 0) { State = _req; _req = -1; }
            Write(env.M);
            Report(ref env);
        }
        private void Write(SimModel m) { var v = _values[State]; for (int i = 0; i < _bits.Length; i++) m.SetBit(_bits[i], v[i]); }
    }

    /// <summary>Generic state machine (spec 8). One transition per tick, first in list order. Delay cancels if the condition drops.</summary>
    internal sealed class GenericRt : DeviceRt
    {
        private readonly SimAddr[] _bits;
        private readonly bool[][] _values;
        private readonly int _initial;
        private readonly int[] _from, _to;
        private readonly long[] _delay;
        private readonly CondRt[] _cond;
        private readonly bool[] _pending;
        private readonly long[] _acc;
        public GenericRt(int i, GenericDevice g, Func<string?, SimAddr> A) : base(i, g, g.States.Select(s => s.Name).ToArray())
        {
            var all = g.States.SelectMany(s => s.Set).Select(s => A(s.Address)).GroupBy(a => a.Text).Select(x => x.First()).ToArray();
            _bits = all;
            // A state that does not name a bit drives it off (the device owns every bit named in any state).
            _values = g.States.Select(s => all.Select(a => s.Set.Any(x => A(x.Address).Text == a.Text && x.Value == 1)).ToArray()).ToArray();
            _initial = g.States.FindIndex(s => s.Name == g.InitialState);
            var names = g.States.Select(s => s.Name).ToList();
            _from = g.Transitions.Select(t => names.IndexOf(t.From)).ToArray();
            _to = g.Transitions.Select(t => names.IndexOf(t.To)).ToArray();
            _delay = g.Transitions.Select(t => t.DelayMs * TicksPerMs).ToArray();
            _cond = g.Transitions.Select(t => new CondRt(t.When, A)).ToArray();
            _pending = new bool[_cond.Length]; _acc = new long[_cond.Length];
        }
        public override void Claim(SimModel m) { foreach (var b in _bits) m.Own(b); }
        public override void Reset(SimModel m)
        {
            base.Reset(m);
            State = _initial;
            foreach (var c in _cond) c.Reset();
            Array.Clear(_pending); Array.Clear(_acc);
            Write(m);
        }
        public override void Tick(ref Env env)
        {
            bool jam = env.M.JamActive(Index);
            int fire = -1;
            // Evaluate every condition every tick so edges and forMs stay current.
            for (int t = 0; t < _cond.Length; t++)
            {
                bool r = _cond[t].Eval(ref env);
                if (_from[t] != State || jam) { _pending[t] = false; _acc[t] = 0; continue; }
                if (!_pending[t])
                {
                    // Same convention as forMs: the tick in which the condition became true counts.
                    if (r) { _pending[t] = true; _acc[t] = env.Dt; }
                }
                else if (!_cond[t].Holding) { _pending[t] = false; _acc[t] = 0; continue; } // cancelled
                else _acc[t] += env.Dt;
                if (_pending[t] && _acc[t] >= _delay[t] && fire < 0) fire = t;
            }
            if (fire >= 0)
            {
                State = _to[fire];
                Array.Clear(_pending); Array.Clear(_acc);
            }
            Write(env.M);
            Report(ref env);
        }
        private void Write(SimModel m) { var v = _values[State]; for (int i = 0; i < _bits.Length; i++) m.SetBit(_bits[i], v[i]); }
    }

    /// <summary>Analog input word (spec 9): constant, ramp, follow (scale, offset, first-order lag) or sensor (engineering units). Clamped to the channel raw range.</summary>
    internal sealed class AnalogRt : DeviceRt
    {
        private static readonly string[] Names = { "Constant", "Ramping", "At target", "Following", "Sensor" };
        private readonly SimAddr _in, _src;
        private readonly int _mode; // 0 constant 1 ramp 2 follow 3 sensor
        private readonly int _rawMin, _rawMax;
        private readonly double _start, _target, _scale, _offset, _euMin, _euMax, _euInit;
        private readonly long _ramp, _lag;
        private double _value, _eu, _y;
        private long _acc;
        private bool _setReq; private double _setVal;
        public AnalogRt(int i, AnalogDevice a, SimAddr input, SimAddr src, SimIoLayout layout) : base(i, a, Names)
        {
            _in = input; _src = src;
            _mode = a.Mode switch { "ramp" => 1, "follow" => 2, "sensor" => 3, _ => 0 };
            var w = layout.Inputs[input.FlatWord];
            _rawMin = w.RawMin; _rawMax = w.RawMax;
            _start = a.Value; _target = a.Target; _scale = a.Scale; _offset = a.Offset;
            _euMin = a.EuMin; _euMax = a.EuMax; _euInit = a.Eu;
            _ramp = Math.Max(1, a.RampMs * TicksPerMs); _lag = a.LagMs * TicksPerMs;
        }
        /// <summary>constant: raw value; sensor: engineering value. Ignored for ramp and follow.</summary>
        public bool SetValue(double v) { if (_mode is 1 or 2 || !double.IsFinite(v)) return false; _setVal = v; _setReq = true; return true; }
        public override void Claim(SimModel m) => m.Own(_in);
        public override void Reset(SimModel m)
        {
            base.Reset(m);
            _value = _start; _eu = _euInit; _acc = 0; _y = 0; _setReq = false;
            State = _mode switch { 0 => 0, 1 => 1, 2 => 3, _ => 4 };
            m.SetWord(_in, Clamp(Raw()));
        }
        private double Raw() => _mode switch
        {
            0 => _value,
            1 => _start + (_target - _start) * Math.Min(1.0, (double)_acc / _ramp),
            2 => _y,
            _ => _rawMin + (Math.Clamp(_eu, _euMin, _euMax) - _euMin) / (_euMax - _euMin) * (_rawMax - _rawMin),
        };
        public ushort Clamp(double raw)
        {
            if (double.IsNaN(raw)) raw = _rawMin;
            double r = Math.Round(Math.Clamp(raw, _rawMin, _rawMax), MidpointRounding.AwayFromZero);
            return unchecked((ushort)(int)r);
        }
        public override void Tick(ref Env env)
        {
            if (_setReq) { _setReq = false; if (_mode == 0) _value = _setVal; else if (_mode == 3) _eu = _setVal; }
            switch (_mode)
            {
                case 1:
                    if (_acc < _ramp) _acc = Math.Min(_ramp, _acc + env.Dt);
                    State = _acc >= _ramp ? 2 : 1;
                    break;
                case 2:
                    double target = env.Word(_src) * _scale + _offset;
                    if (_lag <= 0) _y = target;
                    else if (env.Dt > 0) _y += (target - _y) * (1.0 - Math.Exp(-(double)env.Dt / _lag));
                    break;
            }
            env.M.SetWord(_in, Clamp(Raw()));
            Report(ref env);
        }
    }

    internal sealed class RuleRt
    {
        public readonly int Index;
        public readonly string Id, Name;
        private readonly CondRt[] _when;
        private readonly bool _any;
        private readonly SimAddr[] _then;
        private readonly int[] _act; // 0 follow 1 latch 2 unlatch
        private bool _prev;
        public RuleRt(int i, SimRule r, Func<string?, SimAddr> A)
        {
            Index = i; Id = r.Id; Name = r.Name;
            _when = r.When.Select(c => new CondRt(c, A)).ToArray();
            _any = r.Combine == "any";
            _then = r.Then.Select(t => A(t.Address)).ToArray();
            _act = r.Then.Select(t => t.Action switch { "latch" => 1, "unlatch" => 2, _ => 0 }).ToArray();
        }
        public void Claim(SimModel m) { foreach (var a in _then) m.Own(a); }
        /// <summary>After reset the WHEN result counts as false, so a latch fires on the first true tick.</summary>
        public void Reset() { _prev = false; foreach (var c in _when) c.Reset(); }
        public void Tick(ref Env env)
        {
            bool all = true, any = false;
            for (int i = 0; i < _when.Length; i++) { bool r = _when[i].Eval(ref env); all &= r; any |= r; }
            bool res = _any ? any : all;
            bool rise = res && !_prev;
            _prev = res;
            for (int i = 0; i < _then.Length; i++)
            {
                switch (_act[i])
                {
                    case 0: env.M.SetBit(_then[i], res); break;
                    case 1: if (rise) env.M.SetBit(_then[i], true); break;
                    default: if (rise) env.M.SetBit(_then[i], false); break;
                }
            }
            if (rise) { env.M.LastRuleFired = Index; env.M.Emit(SimEventKind.RuleFired, env.Ctx, Index, 1, 0); }
        }
    }

    internal sealed class FaultRt
    {
        public readonly int Index;
        public readonly string Id, Name;
        public readonly int Mode; // 0 stuckOn 1 stuckOff 2 chatter 3 deviceJam 4 stuckAt 5 master (fault enable)
        public readonly int Word, Bit, Device;
        public readonly bool IsWord;
        public readonly ushort WordValue;
        private readonly long _period;
        private readonly bool _initialEnabled;
        public bool Enabled;
        private bool _was;
        private long _acc;
        public bool BitValue { get; private set; }
        public FaultRt(int i, SimFault f, SimAddr target, int device, SimIoLayout layout)
        {
            Index = i; Id = f.Id; Name = f.Name;
            Mode = f.Mode switch { "stuckOn" => 0, "stuckOff" => 1, "chatter" => 2, "deviceJam" => 3, "master" => 5, _ => 4 };
            Device = device;
            Word = target.Kind is SimAddrKind.InputBit or SimAddrKind.InputWord ? target.FlatWord : -1;
            Bit = target.Bit; IsWord = target.Kind == SimAddrKind.InputWord;
            if (IsWord)
            {
                var w = layout.Inputs[Word];
                WordValue = unchecked((ushort)(int)Math.Round(Math.Clamp(f.Value ?? w.RawMin, w.RawMin, w.RawMax), MidpointRounding.AwayFromZero));
            }
            _period = Math.Max(1, (f.PeriodMs ?? 1)) * TicksPerMs;
            _initialEnabled = Enabled = f.Enabled;
        }
        /// <summary>Reset keeps the user's current enable (a stuck sensor survives /sim/reset) and restarts chatter.</summary>
        public void Reset() { _was = false; _acc = 0; BitValue = Mode == 0 || Mode == 2; }
        public void PreTick(SimModel m, ref Env env)
        {
            if (Enabled != _was)
            {
                _was = Enabled;
                m.Emit(Enabled ? SimEventKind.FaultOn : SimEventKind.FaultOff, env.Ctx, Index, Mode, 0);
                if (Enabled) { _acc = 0; BitValue = Mode == 0 || Mode == 2; }
            }
            if (!Enabled) return;
            if (Mode == 2)
            {
                // chatter: the bit toggles every periodMs.
                _acc += env.Dt;
                while (_acc >= _period) { _acc -= _period; BitValue = !BitValue; }
            }
            else BitValue = Mode == 0;
        }
        public bool InitialEnabled => _initialEnabled;
    }
}
