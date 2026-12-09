using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Studio500.View.Comms;

namespace Studio500.View;

/// <summary>An active alarm. RaisedLocal is HMI time (HmiClock, 0.3.11); ClockSource says where it came from (pc, hmi-set, plc).</summary>
public sealed record ActiveAlarm(AlarmDef Def, string Message, DateTime RaisedLocal, bool Acked, string Detail, string ClockSource = HmiClock.SourcePc);

/// <summary>Everything a screen needs at run time: project, comms, values, user session, alarms, writes.</summary>
public sealed class Runtime : IDisposable
{
    public StationProject Project { get; }
    public PlcEndpoint Endpoint { get; }
    public string EndpointKey { get; }
    public PcccClient Client { get; }
    public Poller Poller { get; }
    public WritePolicy Policy { get; }
    public Dictionary<string, JsonElement> States { get; } = new();
    public string? UserName { get; private set; }
    public int Role { get; private set; }
    public DateTime LastActivityUtc { get; private set; } = DateTime.UtcNow;
    public string? LastWriteError { get; private set; }
    public List<string> WriteLog { get; } = [];
    readonly Dictionary<string, ActiveAlarm> _alarms = new();
    readonly HashSet<string> _acked = new();

    public Runtime(StationProject project, string? endpointKey)
    {
        Project = project;
        (EndpointKey, Endpoint) = project.Station.ResolveEndpoint(endpointKey);
        Client = new PcccClient(Endpoint);
        Poller = new Poller(Client, project.Io, project.Station.PollMs);
        Policy = new WritePolicy(project, Endpoint.ReadOnly);
        Clock = ClockFactory?.Invoke(project) ?? HmiClock.For(project.Station);
        Bind = new BindingContext(project, CreateHmiStore(project))
        {
            PlcValue = a => Poller.TryGet(a, out var v) ? v : null,
            PlcQuality = () => Poller.Quality,
        };
        Sys = new SystemTagValues(project)
        {
            Now = () => Clock.Now,
            Clock = Clock,
            UserName = () => UserName,
            RoleName = () => UserName is null ? "View" : RoleName,
            AlarmCounts = () => { var a = Alarms; return (a.Count(x => !x.Acked), a.Count(x => x.Acked)); },
            CommsGood = () => Poller.Quality == Quality.Good,
            Path = () => $"{Endpoint.Host}:{Endpoint.Port}",
            ActivityCounter = () => Poller.GoodCycles,
            ActiveItems = () => Poller.ActiveItems,
            FailedItems = () => Poller.MissingCount,
            LastActivityUtc = () => LastActivityUtc,
            ControllerName = ControllerNameFor(project),
        };
        Sys.InitAutoLogoff();
        Bind.Sys = Sys;
        Events = new ProjectEventRunner(project.Events, Bind) { Now = () => Clock.Now };
        Seq = Sequences.Load(project.Folder);
        if (Seq is not null) Seq.Word = Value;
        var sp = Path.Combine(project.Folder, "states.json");
        if (File.Exists(sp))
            foreach (var p in JsonDocument.Parse(File.ReadAllText(sp)).RootElement.EnumerateObject()) States[p.Name] = p.Value.Clone();
    }

    /// <summary>#15 (0.3.11): the HMI clock (PC clock plus the HMI offset, or the PLC clock). Every HMI stamp uses it.</summary>
    public HmiClock Clock { get; }
    /// <summary>Test hook: a clock with no file or a fake PC clock. Null in Run and Test Run.</summary>
    public static Func<StationProject, HmiClock>? ClockFactory;
    /// <summary>Test hook for the PLC clock read (S:37-S:42 words). Null: read through the PCCC client.</summary>
    public Func<short[]>? ClockReader { get; set; }
    CancellationTokenSource? _clockCts;

    /// <summary>Option B: with clock source PLC, read S:37-S:42 every ClockPlcSeconds (read only, never written) and set the
    /// HMI clock from it. Started with the poller; does nothing with the default source.</summary>
    public void StartClock()
    {
        if (!Clock.PlcSource || _clockCts is not null) return;
        _clockCts = new CancellationTokenSource();
        var token = _clockCts.Token;
        new Thread(() =>
        {
            while (!token.IsCancellationRequested)
            {
                ReadPlcClockOnce();
                token.WaitHandle.WaitOne(TimeSpan.FromSeconds(Clock.PlcSeconds));
            }
        }) { IsBackground = true, Name = "studio500-view-plc-clock" }.Start();
    }

    /// <summary>One PLC clock read: six words from S:37 (read only). No comms keeps the last offset.</summary>
    public string? ReadPlcClockOnce()
    {
        if (!Clock.PlcSource) return "clock source is not the PLC";
        if (ClockReader is null && Poller.Quality != Quality.Good) { Clock.PlcLost("no comms"); return "no comms"; }
        try
        {
            short[] w;
            if (ClockReader is { } r) w = r();
            else
            {
                var raw = Client.ReadRaw(2, 0x84, 37, 0, 12);
                w = Enumerable.Range(0, 6).Select(i => System.Buffers.Binary.BinaryPrimitives.ReadInt16LittleEndian(raw.AsSpan(i * 2, 2))).ToArray();
            }
            return Clock.ApplyPlc(w);
        }
        catch (Exception e) { Clock.PlcLost(e.Message); return e.Message; }
    }

    /// <summary>System tags (::Local:HMIDevice.*, parity doc section 5). The window wires the screen and navigation parts.</summary>
    public SystemTagValues Sys { get; }
    /// <summary>Project events (projectevents.json). The window wires Execute and calls Evaluate on each refresh.</summary>
    public ProjectEventRunner Events { get; }

    static string ControllerNameFor(StationProject p)
    {
        try
        {
            var f = p.Station.PlcProjectFile;
            if (!string.IsNullOrWhiteSpace(f))
                return System.IO.Path.GetFileNameWithoutExtension(System.IO.Path.IsPathRooted(f) ? f : System.IO.Path.Combine(p.Folder, f));
        }
        catch { }
        return p.Station.ProcessorType;
    }

    /// <summary>Cycle-start permissives and Red Rabbit prompts (sequences.json), or null when the project has none.</summary>
    public Sequences? Seq { get; }
    /// <summary>Live bit, or null when unknown (no comms or not polled yet).</summary>
    public bool? Bit(string a) => Poller.Quality == Quality.Good && Value(a) is bool b ? b : null;

    public string RoleName => Project.Station.Roles.FirstOrDefault(r => r.Level == Role)?.Name ?? Role.ToString();

    /// <summary>Bindings: direct PLC addresses, Tag Database tags, system tags, element properties and expressions.</summary>
    public BindingContext Bind { get; }

    /// <summary>HMI tag store: in memory, or the retentive store (set by the Run mode in App).</summary>
    static HmiTagStore CreateHmiStore(StationProject p) => HmiStoreFactory?.Invoke(p) ?? new HmiTagStore(p.TagDb);
    public static Func<StationProject, HmiTagStore>? HmiStoreFactory;

    /// <summary>tags.json row for an address, or for the single PLC address a reference reads (::PLC.X or a PLC tag).</summary>
    public TagDef? Tag(string address)
    {
        if (!Binding.LooksLikeAddress(address)) address = Bind.SingleAddress(address) ?? "";
        try { return Project.Tags.GetValueOrDefault(SlcAddress.Parse(address).Canonical); } catch { return null; }
    }

    /// <summary>A bare 0.3.x address reads the poller cache as before. A :: reference or expression goes through the
    /// binding context (a single PLC reference also reads the cache, so displays look the same).</summary>
    public object? Value(string? address)
    {
        if (address is null) return null;
        if (Binding.LooksLikeAddress(address)) return Poller.TryGet(address, out var v) ? v : null;
        if (Bind.SingleAddress(address) is string a) return Poller.TryGet(a, out var v2) ? v2 : null;
        return Bind.Read(address);
    }

    /// <summary>Bare addresses: true only for a bit that is 1 (as before). References and expressions: VD truth (nonzero).</summary>
    public bool Bool(string? address)
    {
        var v = Value(address);
        if (address is null || Binding.LooksLikeAddress(address) || Bind.SingleAddress(address) is not null) return v is bool b && b;
        try { return v is not null && Expr.Truth(v); } catch (ExprNoDataException) { return false; }
    }

    public bool Login(string pin)
    {
        var hash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(pin)));
        var u = Project.Users.FirstOrDefault(x => x.PinSha256 == hash);
        if (u is null) return false;
        UserName = u.Name; Role = u.Level; Touch();
        return true;
    }

    public void LoginAs(string name, int role) { UserName = name; Role = role; Touch(); }
    public void Logout() { UserName = null; Role = 0; }
    public void Touch() => LastActivityUtc = DateTime.UtcNow;

    /// <summary>True when this call logged the user out (the caller re-renders a role-locked screen).</summary>
    public bool CheckAutoLogout()
    {
        // Device.AutoLogoffEnable / AutoLogoffDelay (system tags) start from station autoLogoutMinutes; an Engineer can change
        // them for this run.
        if (UserName is null || !Sys.AutoLogoffEnable || (DateTime.UtcNow - LastActivityUtc).TotalMinutes < Sys.AutoLogoffMinutes) return false;
        Logout(); return true;
    }

    /// <summary>Write to a target: a bare address, ::PLC.X, ::Tags.NAME or a writable system tag. Every PLC address ends in
    /// WritePolicy.Check (via WriteAddressAsync). Tags first apply their own Access and Min role (they can only tighten).
    /// HMI tags are written in memory and never touch the PLC. Expressions cannot be written.</summary>
    public Task<string?> WriteAsync(string target, object value)
    {
        if (Binding.LooksLikeAddress(target)) return WriteAddressAsync(target, value);
        Touch();
        var t = Bind.ResolveWrite(target);
        var why = Bind.CheckWrite(t, Role, Policy);
        if (why is not null) return Task.FromResult(Log(target, value, "refused: " + why));
        switch (t.Kind)
        {
            case BindingKind.Plc:
            case BindingKind.Tag when t.Tag!.IsPlc:
                if (HardWriteGuard.CheckValue(t.PlcAddress!, value, Project.Io) is string bad) return Task.FromResult(Log(target, value, "refused: " + bad));
                return WriteAddressAsync(t.PlcAddress!, PlcValueFor(t.PlcAddress!, value), target);
            case BindingKind.Tag:
                return Task.FromResult(Log(target, value, Bind.Hmi.Set(t.Tag!.Name, value)));
            case BindingKind.Sys:
                return Task.FromResult(Log(target, value, Bind.Sys!.Write(t.SysPath!, value, Role)));
        }
        return Task.FromResult(Log(target, value, "refused: not writable"));
    }

    /// <summary>bool for a bit address, short for a word, float for F (from a number or bool).</summary>
    public static object PlcValueFor(string address, object value)
    {
        var a = SlcAddress.Parse(address);
        if (a.IsBit) return value is bool b ? b : Expr.Num(value) != 0;
        if (a.IsFloat) return (float)Expr.Num(value);
        return value is short sh ? sh : (short)Math.Clamp(Math.Truncate(Expr.Num(value)), short.MinValue, short.MaxValue);
    }

    /// <summary>The value a "set" action writes: a bit gets value != 0, a word the number, an HMI tag its own type.</summary>
    public object SetValueFor(string target, int v)
    {
        if (Binding.LooksLikeAddress(target)) return target.Contains('/') ? v != 0 : (object)(short)v;
        var t = Bind.ResolveWrite(target);
        if (t.PlcAddress is not null) return PlcValueFor(t.PlcAddress, v);
        return v;
    }

    /// <summary>Policy-checked write over PCCC (0xAB for bits, 0xAA for words). Never the admin API.</summary>
    public Task<string?> WriteAddressAsync(string address, object value, string? via = null) => Task.Run(() =>
    {
        Touch();
        var label = via is null ? address : $"{via} ({address})";
        var why = Policy.Check(address, Role) ?? HardWriteGuard.CheckValue(address, value, Project.Io);
        if (why is not null) return Log(label, value, "refused: " + why);
        try
        {
            if (TestWire is not null) { var e = TestWire(address, value); return Log(label, value, e); }
            Client.Write(SlcAddress.Parse(address, Project.Io), value);
            return Log(label, value, null);
        }
        catch (Exception e) { return Log(label, value, e.Message); }
    });

    /// <summary>Self-test hook only (--render-test-systags): takes the place of the PCCC write AFTER the write check passed,
    /// so a test sees what would be written without opening a socket. Never set in Run or Test Run.</summary>
    internal Func<string, object, string?>? TestWire;

    public async Task<string?> ToggleAsync(string address)
    {
        if (!Binding.LooksLikeAddress(address))
        {
            Touch();
            var t = Bind.ResolveWrite(address);
            var why0 = Bind.CheckWrite(t, Role, Policy);
            if (why0 is not null) return Log(address, "toggle", "refused: " + why0);
            if (t.PlcAddress is not null) return await ToggleAsync(t.PlcAddress);
            if (t.IsHmiTag) { Bind.Hmi.TryGet(t.Tag!.Name, out var cur0); return await WriteAsync(address, !(cur0 is bool cb && cb)); }
            return Log(address, "toggle", "refused: not a bit");
        }
        Touch();
        var why = Policy.Check(address, Role);
        if (why is not null) return Log(address, "toggle", "refused: " + why);
        bool cur;
        try { cur = (bool)Client.Read(SlcAddress.Parse(address, Project.Io)); }
        catch (Exception e) { return Log(address, "toggle", e.Message); }
        return await WriteAsync(address, !cur);
    }

    string? Log(string a, object v, string? err)
    {
        var line = $"{Clock.Now:HH:mm:ss} {UserName ?? "-"} {a}={v} {(err is null ? "OK" : err)}";
        lock (WriteLog) { WriteLog.Add(line); if (WriteLog.Count > 200) WriteLog.RemoveAt(0); }
        LastWriteError = err;
        return err;
    }

    // ---- alarms ----
    public IReadOnlyList<ActiveAlarm> Alarms
    {
        get { lock (_alarms) return _alarms.Values.OrderBy(a => a.Def.Priority).ThenByDescending(a => a.RaisedLocal).ToList(); }
    }

    public void EvaluateAlarms()
    {
        var commsKey = "COMMS";
        lock (_alarms)
        {
            if (Poller.Quality == Quality.Bad)
            {
                if (!_alarms.ContainsKey(commsKey))
                    _alarms[commsKey] = new ActiveAlarm(new AlarmDef { Id = commsKey, Priority = 1, Source = "HMI runtime" },
                        "Communication lost: " + Endpoint.Host + ":" + Endpoint.Port, Clock.Now, false, Client.LastError ?? "", Clock.Source);
                return; // values are stale; keep other alarms as they were
            }
            _alarms.Remove(commsKey); _acked.Remove(commsKey);
            var lad = Seq?.ActiveLadders(Bit) ?? [];
            var bitAlarms = Project.Alarms.Where(a => a.Condition == "true").Select(a => a.Trigger).ToHashSet();
            foreach (var d in Project.Alarms)
            {
                var v = Value(d.Trigger);
                bool on = d.Condition switch
                {
                    "true" => v is bool b && b,
                    "false" => v is bool b2 && !b2,
                    _ => v is short s && s != 0,
                };
                // Phase 1: a trigger that is a tag or expression uses VD truth (nonzero); no data = not active.
                if (!Binding.LooksLikeAddress(d.Trigger) && v is not null && !(v is short && d.Condition == "nonzero"))
                {
                    bool t;
                    try { t = Expr.Truth(v); } catch (ExprNoDataException) { t = false; }
                    on = d.Condition == "false" ? !t : t;
                }
                string? text = null; string detail = d.Trigger;
                if (on && d.ValueText is not null && v is short code)
                {
                    var all = d.ValueText.GetValueOrDefault(code.ToString()) ?? [];
                    var mine = all.Where(e => lad.Contains(e.Ladder)).ToList();
                    // The same fault already shows as its own bit alarm: do not count it twice.
                    if (mine.Count > 0 && mine.All(e => e.Bit is not null && bitAlarms.Contains(e.Bit) && Bit(e.Bit) == true)) on = false;
                    text = mine.Count > 0
                        ? string.Join(" / ", mine.Select(e => (e.RedRabbit ? "Red Rabbit check: " : "") + e.Text))
                        : "code not used by the running program" + (all.Count > 0 ? " (" + string.Join(", ", all.Select(e => e.Rung)) + ")" : "");
                    detail = mine.Count > 0 ? "Set at " + string.Join(", ", mine.Select(e => $"{e.Rung} {e.LadderName} ({e.Bit})")) : detail;
                }
                else if (d.ValueRungs is not null && v is short c2 && d.ValueRungs.TryGetValue(c2.ToString(), out var r)) detail = "Set at " + string.Join(", ", r);
                var key = d.Id + (v is short sv ? ":" + sv : "");
                foreach (var k in _alarms.Keys.Where(k => (k == d.Id || k.StartsWith(d.Id + ":")) && k != key).ToList()) { _alarms.Remove(k); _acked.Remove(k); }
                if (!on) { _alarms.Remove(key); _acked.Remove(key); continue; }
                if (!_alarms.ContainsKey(key))
                {
                    var msg = d.Message.Replace("{value}", v?.ToString()).Replace("{text}", text ?? "");
                    _alarms[key] = new ActiveAlarm(d, msg, Clock.Now, false, detail, Clock.Source);
                }
                if (_acked.Contains(key) && !_alarms[key].Acked) _alarms[key] = _alarms[key] with { Acked = true };
            }
        }
    }

    public void AckAll()
    {
        lock (_alarms)
            foreach (var k in _alarms.Keys.ToList()) { _acked.Add(k); _alarms[k] = _alarms[k] with { Acked = true }; }
    }

    public void Dispose() { _clockCts?.Cancel(); (Bind.Hmi as IDisposable)?.Dispose(); Poller.Dispose(); Client.Dispose(); }
}
