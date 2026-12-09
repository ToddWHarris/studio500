// Copyright (c) Bartlow Enterprises. All rights reserved.
// Machine Sim v1 checks (Studio500.Sim): validator, evaluator, templates, JSON. Fake host, deterministic time.
// No emulator, no network, no files outside a temp folder.
using Studio500.Core.Studio;
using Studio500.Sim;
using Studio500.Sim.Contracts;

namespace Studio500.Ladder.Verify;

public static class SimChecks
{
    // ---------- fakes ----------
    public sealed class FakeField : ISimFieldInputs
    {
        public readonly ushort[] W;
        private readonly SimIoLayout _l;
        public long Rejected;
        public FakeField(SimIoLayout l) { _l = l; W = new ushort[l.Inputs.Length]; }
        public int WordCount => W.Length;
        public ushort Get(int w) => (uint)w < (uint)W.Length ? W[w] : (ushort)0;
        public void SetBit(int w, int b, bool on) => SetWord(w, on ? (ushort)(1 << b) : (ushort)0, (ushort)(1 << b));
        public void SetWord(int w, ushort v, ushort m)
        {
            if ((uint)w >= (uint)W.Length || _l.Inputs[w].Kind == SimWordKind.Reserved) { Rejected++; return; }
            if (_l.Inputs[w].Kind == SimWordKind.Discrete && (m & ~_l.Inputs[w].PointMask) != 0) { Rejected++; m &= _l.Inputs[w].PointMask; }
            W[w] = (ushort)((W[w] & ~m) | (v & m));
        }
        public bool Bit(int w, int b) => (W[w] & (1 << b)) != 0;
    }

    /// <summary>Terminals. Program/Fault zeroing is the host's job; the fake applies it from Mode.</summary>
    public sealed class FakeOutputs : ISimPhysicalOutputs
    {
        public readonly ushort[] O;
        public SimProcessorMode Mode = SimProcessorMode.Run;
        public FakeOutputs(int n) => O = new ushort[n];
        public int WordCount => O.Length;
        public ushort Get(int w) => Mode is SimProcessorMode.Program or SimProcessorMode.Fault || (uint)w >= (uint)O.Length ? (ushort)0 : O[w];
        public bool GetBit(int w, int b) => (Get(w) & (1 << b)) != 0;
        public void Set(int w, int b, bool on) { if (on) O[w] |= (ushort)(1 << b); else O[w] &= (ushort)~(1 << b); }
    }

    public sealed class FakeTable : ISimTable
    {
        public readonly Dictionary<(int, int), ushort[]> Files = new();
        public static int Words(int type) => type is SimFileTypes.T or SimFileTypes.C or SimFileTypes.R ? 3 : 1;
        public void Add(int file, int type, int elements) => Files[(file, type)] = new ushort[elements * Words(type)];
        public bool TryGetWord(int file, int type, int element, int sub, out ushort value)
        {
            value = 0;
            if (!Files.TryGetValue((file, type), out var d)) return false;
            int i = element * Words(type) + sub;
            if (i < 0 || i >= d.Length) return false;
            value = d[i]; return true;
        }
        public bool TryGetBit(int file, int type, int element, int sub, int bit, out bool value)
        { value = false; if (!TryGetWord(file, type, element, sub, out var w)) return false; value = (w & (1 << bit)) != 0; return true; }
        public int ElementCount(int file, int type) => Files.TryGetValue((file, type), out var d) ? d.Length / Words(type) : 0;
    }

    public sealed class Rig
    {
        public readonly SimIoLayout L;
        public readonly FakeField F;
        public readonly FakeOutputs O;
        public readonly FakeTable T = new();
        public readonly SimEventBuffer E = new(256);
        public SimModel? M;
        public List<SimIssue> Issues = new();
        public long Scan;
        public TimeSpan Now;
        public Rig(string catalog = "1763-L16BWA", IReadOnlyList<SimExpansionModule>? exp = null)
        {
            L = SimIoLayout.Create(catalog, exp);
            F = new FakeField(L); O = new FakeOutputs(L.Outputs.Length);
            T.Add(3, SimFileTypes.B, 4); T.Add(4, SimFileTypes.T, 6); T.Add(5, SimFileTypes.C, 2); T.Add(7, SimFileTypes.N, 10);
        }
        public bool Load(SimDocument d)
        {
            M = SimModel.Create(d, L, T, E, out Issues);
            if (M is null) return false;
            M.Reset(F); return true;
        }
        public void Tick(int ms = 2, int n = 1)
        {
            for (int i = 0; i < n; i++)
            {
                var dt = TimeSpan.FromMilliseconds(ms); Now += dt; Scan++;
                M!.Tick(new SimTickContext(Scan, Now, dt, O.Mode, T, O, F));
            }
        }
        /// <summary>Run 2 ms ticks until pred or limit; returns elapsed ms or -1.</summary>
        public int Until(Func<bool> pred, int limitMs)
        {
            for (int t = 2; t <= limitMs; t += 2) { Tick(); if (pred()) return t; }
            return -1;
        }
    }

    static SimDocument Doc(params SimDevice[] devs) { var d = new SimDocument { Processor = "1763-L16BWA" }; d.Devices.AddRange(devs); return d; }
    static bool Err(List<SimIssue> i, string contains) => i.Any(x => x.Severity == SimSeverity.Error && x.Message.Contains(contains, StringComparison.OrdinalIgnoreCase));
    static bool Ok(List<SimIssue> i) => !SimValidator.HasErrors(i);

    public static void Run(Action<string, bool, string> check, Action<string> info)
    {
        void C(string l, bool c, string d = "") => check(l, c, d);
        var L = SimIoLayout.Create("1763-L16BWA");
        var tbl = new Rig().T;
        string? E(string a) => SimAddress.TryResolve(a, L, tbl, out _, out var e) ? null : e;

        // ---------- addresses and per-catalog I/O ----------
        C("Sim address: 1763-L16 embedded I:0/0 to I:0/9 and O:0/0 to O:0/5 resolve (1763-UM001G line 420)",
            Enumerable.Range(0, 10).All(b => E($"I:0/{b}") is null) && Enumerable.Range(0, 6).All(b => E($"O:0/{b}") is null));
        C("Sim address: I:0/10 and O:0/6 are refused (no terminal)", E("I:0/10") is not null && E("O:0/6") is not null, E("I:0/10") ?? "");
        C("Sim address: reserved I:0.1, I:0.2, I:0.3, O:0.1, O:0.2, O:0.3 are refused",
            new[] { "I:0.1/0", "I:0.2", "I:0.3/4", "O:0.1/0", "O:0.2", "O:0.3/1" }.All(a => E(a) is not null), E("I:0.1/0") ?? "");
        C("Sim address: analog I:0.4 and I:0.5 are words (1763-RM001D lines 1309-1313); I:0.6 and I:0.4/0 are refused",
            SimAddress.TryResolve("I:0.4", L, null, out var ai0) && ai0.Kind == SimAddrKind.InputWord && ai0.FlatWord == 4
            && SimAddress.TryResolve("I:0.5", L, null, out var ai1) && ai1.FlatWord == 5 && E("I:0.6") is not null && E("I:0.4/0") is not null);
        C("Sim layout: embedded analog raw range 0 to 1023 (1763-UM001G lines 5983-5987)",
            L.Inputs[4].RawMin == 0 && L.Inputs[4].RawMax == 1023 && L.Inputs[5].RawMax == 1023);
        C("Sim address: data table bits and words (B3:0/1, B3/17, T4:0/DN bit 13, C5:1/OV bit 12, T4:2.ACC, N7:3/4)",
            SimAddress.TryResolve("B3:0/1", L, tbl, out var b1) && b1.Bit == 1 && b1.Element == 0
            && SimAddress.TryResolve("B3/17", L, tbl, out var b17) && b17.Element == 1 && b17.Bit == 1
            && SimAddress.TryResolve("T4:0/DN", L, tbl, out var dn) && dn.Bit == 13 && dn.Sub == 0
            && SimAddress.TryResolve("C5:1/OV", L, tbl, out var ov) && ov.Bit == 12 && ov.Element == 1
            && SimAddress.TryResolve("T4:2.ACC", L, tbl, out var acc) && acc.Kind == SimAddrKind.TableWord && acc.Sub == 2
            && SimAddress.TryResolve("N7:3/4", L, tbl, out var n7) && n7.Bit == 4);
        C("Sim address: files and elements not in the project table are refused (B9:0/0, N7:10, T4:0/XX)",
            E("B9:0/0") is not null && E("N7:10") is not null && E("T4:0/XX") is not null, E("N7:10") ?? "");
        C("Sim layout: unknown 1766 catalogs are refused with the known list (1766-L32XYZ)",
            !SimIoLayout.TryCreate("1766-L32XYZ", null, out _, out var e1766) && e1766!.Contains("1766-L32BWAA"), e1766 ?? "");
        var iq16 = new SimExpansionModule(1, "1762-IQ16");
        var Lx = SimIoLayout.Create("1763-L16BWA", new[] { iq16 });
        C("Sim layout: expansion from ioConfig (1762-IQ16 slot 1): I:1/0 to I:1/15 resolve, I:1.1 and I:2/0 refused",
            SimAddress.TryResolve("I:1/15", Lx, null, out var x15) && x15.FlatWord == 6 && !SimAddress.TryResolve("I:1.1/0", Lx, null, out _) && !SimAddress.TryResolve("I:2/0", Lx, null, out _));
        C("Sim layout: more than 4 expansion modules refused (1763-UM001G lines 499-500)",
            !SimIoLayout.TryCreate("1763-L16BWA", Enumerable.Range(1, 5).Select(s => iq16 with { Slot = s }).ToArray(), out _, out _));
        C("Sim layout: ioConfig JSON is the same form as the emulator --io-config (OF4 with explicit words)",
            SimIoLayout.TryFromJson("{\"catalog\":\"1763-L16BWA\",\"modules\":[{\"slot\":1,\"catalog\":\"1762-OF4\",\"inputs\":[{\"kind\":\"reserved\"},{\"kind\":\"reserved\"}],\"outputs\":[{\"kind\":\"analog\",\"rawMin\":0,\"rawMax\":16380},{\"kind\":\"reserved\"},{\"kind\":\"reserved\"},{\"kind\":\"reserved\"}]}]}", out var lj, out var lje)
            && lj!.Outputs[4].Kind == SimWordKind.Analog && lj.Outputs[4].RawMax == 16380 && lj.Inputs.Length == 8, lje ?? "");
        SlotChecks(check);
        DirtyChecks(check);
        OperatorChecks(check);
        StationFileChecks(check);
        C("Sim picker: points offered are exactly the catalog plus ioConfig (10 DI + 2 AI + 6 DO on 1763-L16)",
            L.Points().Count() == 18 && L.Points().Count(p => p.Kind == SimWordKind.Analog) == 2 && !L.Points().Any(p => p.Address.StartsWith("I:0.1")));

        // ---------- validator ----------
        var cyl = new CylinderDevice { Id = "c1", Name = "Clamp", Solenoid = "single", ExtendOutput = "O:0/2", ExtendedSensor = "I:0/5", RetractedSensor = "I:0/4", ExtendMs = 400, RetractMs = 350 };
        C("Sim validator: a good single-solenoid cylinder passes", Ok(SimValidator.Validate(Doc(cyl), L, tbl)));
        C("Sim validator: device outputs must be O: bits and sensors I: bits",
            Err(SimValidator.Validate(Doc(new CylinderDevice { Id = "c", ExtendOutput = "I:0/2", ExtendedSensor = "O:0/1" }), L, tbl), "must be an O: bit")
            && Err(SimValidator.Validate(Doc(new CylinderDevice { Id = "c", ExtendOutput = "O:0/2", ExtendedSensor = "O:0/1" }), L, tbl), "must be an I: bit"));
        C("Sim validator: processor in the file must match the project controller",
            Err(SimValidator.Validate(new SimDocument { Processor = "1763-L16AWA" }, L, tbl), "project controller"));
        C("Sim validator: a 1766 sim file against an 1100 project controller is refused",
            Err(SimValidator.Validate(new SimDocument { Processor = "1766-L32BWAA" }, L, tbl), "project controller"));
        C("Sim validator: duplicate ids refused", Err(SimValidator.Validate(Doc(cyl, new MotorDevice { Id = "c1", RunOutput = "O:0/1", AuxInput = "I:0/6" }), L, tbl), "more than once"));
        {
            var m2 = new MotorDevice { Id = "m1", RunOutput = "O:0/1", AuxInput = "I:0/5" };
            var two = SimValidator.Validate(Doc(cyl, m2), L, tbl);
            C("Sim one-writer: two devices on I:0/5 is an error on both", two.Count(i => i.Message.Contains("more than one writer")) == 2, two.FirstOrDefault(i => i.Message.Contains("writer"))?.ToString() ?? "");
            var d = Doc(cyl); d.Rules.Add(new SimRule { Id = "r1", When = { new SimCondition { Address = "O:0/4", Is = "on" } }, Then = { new SimAction { Address = "I:0/5", Action = "latch" } } });
            C("Sim one-writer: a device plus a latch rule on the same bit is an error", Err(SimValidator.Validate(d, L, tbl), "more than one writer"));
            var d2 = Doc();
            d2.Rules.Add(new SimRule { Id = "r1", When = { new SimCondition { Address = "O:0/4", Is = "rising" } }, Then = { new SimAction { Address = "I:0/8", Action = "latch" } } });
            d2.Rules.Add(new SimRule { Id = "r2", When = { new SimCondition { Address = "O:0/3", Is = "rising" } }, Then = { new SimAction { Address = "I:0/8", Action = "unlatch" } } });
            C("Sim one-writer: any number of latch/unlatch rules on one bit is allowed", Ok(SimValidator.Validate(d2, L, tbl)));
            d2.Rules.Add(new SimRule { Id = "r3", When = { new SimCondition { Address = "O:0/1", Is = "on" } }, Then = { new SimAction { Address = "I:0/8" } } });
            C("Sim one-writer: a follow rule mixed with latch rules is an error", Err(SimValidator.Validate(d2, L, tbl), "more than one writer"));
            m2.Enabled = false;
            C("Sim one-writer: a disabled device does not count", Ok(SimValidator.Validate(Doc(cyl, m2), L, tbl)));
            var an1 = new AnalogDevice { Id = "a1", Input = "I:0.4", Mode = "constant", Value = 10 };
            var an2 = new AnalogDevice { Id = "a2", Input = "I:0.4", Mode = "constant", Value = 20 };
            C("Sim one-writer: per analog word (two analog devices on I:0.4)", Err(SimValidator.Validate(Doc(an1, an2), L, tbl), "more than one writer"));
        }
        {
            var g = new GenericDevice
            {
                Id = "g1", InitialState = "Nope",
                States = { new GenericState { Name = "Idle" }, new GenericState { Name = "Idle" } },
                Transitions = { new GenericTransition { From = "Idle", To = "Gone", When = new SimCondition { Address = "O:0/2", Cond = "rising", ForMs = 10 } } },
            };
            var gi = SimValidator.Validate(Doc(g), L, tbl);
            C("Sim generic: missing initial state, duplicate state, unknown to-state, forMs on an edge are all errors",
                Err(gi, "initial state") && Err(gi, "duplicate state") && Err(gi, "\"Gone\" does not exist") && Err(gi, "not for edges"), string.Join(" | ", gi));
        }
        {
            var hi = SimValidator.Validate(Doc(new AnalogDevice { Id = "a1", Input = "I:0.4", Mode = "constant", Value = 2000 }), L, tbl);
            C("Sim analog: a value above 1023 on I:0.4 is a clamp warning, not an error", Ok(hi) && hi.Any(i => i.Severity == SimSeverity.Warning && i.Message.Contains("clamped")));
            C("Sim analog: analog device must target an analog I: word", Err(SimValidator.Validate(Doc(new AnalogDevice { Id = "a1", Input = "I:0/3" }), L, tbl), "analog I: word"));
            var Lunk = SimIoLayout.Create("1763-L16BWA", new[] { new SimExpansionModule(1, "1762-IT4") });
            C("Sim analog: a 1762-IT4 channel (raw range per module config, not in our manuals) fails validation (no guessing)",
                Err(SimValidator.Validate(Doc(new AnalogDevice { Id = "a1", Input = "I:1.0", Value = 5 }), Lunk, null), "range unknown"));
            C("Sim analog: every analog mode (constant, ramp, sensor, follow) is refused on a range-unknown word (RangeKnown false)",
                new[] { "constant", "ramp", "sensor", "follow" }.All(m => Err(SimValidator.Validate(Doc(new AnalogDevice { Id = "a1", Input = "I:1.0", Mode = m, Source = "O:0.0", EuMax = 100 }), Lunk, null), "range unknown")));
            var dz = Doc(); dz.Faults.Add(new SimFault { Id = "f9", Mode = "stuckAt", Target = "I:1.0", Value = 5 });
            C("Sim analog: a stuckAt fault on a range-unknown word is refused", Err(SimValidator.Validate(dz, Lunk, null), "range unknown"));
            var dis = SimValidator.Validate(Doc(new AnalogDevice { Id = "a1", Input = "I:1.0", Value = 5, Enabled = false }), Lunk, null);
            C("Sim analog: a disabled device on a range-unknown word is only a warning (it writes nothing)",
                !Err(dis, "range unknown") && dis.Any(i => i.Severity == SimSeverity.Warning && i.Message.Contains("range unknown")), string.Join(" | ", dis));
            C("Sim analog: RangeKnown follows the emulator rule (analog with rawMin = rawMax is unknown; discrete and reserved are known)",
                !SimIoWord.AnalogUnknownRange("x").RangeKnown && SimIoWord.Analog(0, 1023, "x").RangeKnown && SimIoWord.Discrete(1, "x").RangeKnown
                && SimIoWord.Reserved("x").RangeKnown && !SimIoWord.Analog(5, 5, "x").RangeKnown);
            var d = Doc(); d.Faults.Add(new SimFault { Id = "f1", Mode = "overRange", Target = "I:0.4" });
            C("Sim analog: overRange / openWire faults refused until the manual confirms how the 1100 reports them", Err(SimValidator.Validate(d, L, tbl), "not confirmed"));
        }
        {
            var d = Doc(cyl, new MotorDevice { Id = "m1", RunOutput = "O:0/1", AuxInput = "I:0/6" });
            var sw = SimIoLayout.Create("1763-L16BWA"); // same layout; break an address to simulate a controller change
            ((MotorDevice)d.Devices[1]).AuxInput = "I:0/12";
            var off = SimValidator.DisableMissingPoints(d, sw, tbl);
            C("Sim controller change: rows with points that no longer exist are disabled and listed, never dropped",
                off.SequenceEqual(new[] { "m1" }) && d.Devices.Count == 2 && !d.Devices[1].Enabled && d.Devices[0].Enabled);
        }

        // ---------- JSON ----------
        {
            string spec = """
            { "schema": "studio500.sim", "version": 1, "processor": "1763-L16BWA",
              "devices": [
                { "id": "cyl1", "name": "Clamp cylinder", "type": "cylinder", "enabled": true, "solenoid": "double",
                  "extendOutput": "O:0/2", "retractOutput": "O:0/3", "extendedSensor": "I:0/5", "retractedSensor": "I:0/4",
                  "extendMs": 400, "retractMs": 350, "bothOutputsOn": "hold", "initial": "retracted" },
                { "type": "generic", "id": "g1", "name": "example", "initialState": "Idle",
                  "states": [ { "name": "Idle", "set": [ { "address": "I:0/8", "value": 0 } ] },
                              { "name": "Active", "set": [ { "address": "I:0/8", "value": 1 } ] } ],
                  "transitions": [ { "from": "Idle", "to": "Active", "when": { "address": "O:0/1", "cond": "rising" }, "delayMs": 500 },
                                   { "from": "Active", "to": "Idle", "when": { "address": "O:0/1", "cond": "off", "forMs": 200 }, "delayMs": 0 } ] }
              ],
              "rules": [ { "id": "r1", "name": "Part ejected sensor", "enabled": true, "combine": "all",
                           "when": [ { "address": "O:0/4", "is": "on", "forMs": 300 } ], "then": [ { "address": "I:0/9", "action": "follow" } ] } ],
              "faults": [ { "id": "f1", "name": "Clamp extended sensor stuck off", "enabled": false, "mode": "stuckOff", "target": "I:0/5" } ],
              "scenarios": [] }
            """;
            var doc = SimJson.TryParse(spec, out var pe);
            C("Sim JSON: the spec section 6 and 8 shape parses (type discriminator not first, generic \"cond\")",
                doc is not null && doc.Devices.Count == 2 && doc.Devices[1] is GenericDevice gd && gd.Transitions[0].When.Op == "rising", string.Join("; ", pe));
            C("Sim JSON: that file validates clean on 1763-L16BWA", doc is not null && Ok(SimValidator.Validate(doc, L, tbl)), doc is null ? "" : string.Join(" | ", SimValidator.Validate(doc, L, tbl)));
            string dir = Path.Combine(Path.GetTempPath(), "studio500-sim-verify-" + Environment.ProcessId);
            Directory.CreateDirectory(dir);
            string p = Path.Combine(dir, "t.sim.json");
            if (doc is not null) SimJson.Save(doc, p);
            var back = SimJson.Load(p, out _);
            C("Sim JSON: save then load round-trips byte for byte", back is not null && doc is not null && SimJson.Serialize(back) == SimJson.Serialize(doc));
            C("Sim JSON: a newer major version is refused", SimJson.TryParse("{\"schema\":\"studio500.sim\",\"version\":2,\"processor\":\"1763-L16BWA\"}", out var ve) is null && ve.Any(x => x.Contains("newer")));
            C("Sim JSON: an unknown device type is refused", SimJson.TryParse("{\"schema\":\"studio500.sim\",\"version\":1,\"devices\":[{\"type\":\"robot\",\"id\":\"x\"}]}", out var te) is null && te.Count > 0, te.FirstOrDefault() ?? "");
            C("Sim JSON: a file not named .sim.json is refused", SimJson.Load(Path.Combine(dir, "t.json"), out var ne) is null && ne[0].Contains(".sim.json"));
            try { Directory.Delete(dir, true); } catch { }
        }

        // ---------- evaluator: cylinder ----------
        {
            var r = new Rig();
            C("Sim tick: model builds", r.Load(Doc(cyl)), string.Join(" | ", r.Issues));
            C("Sim tick: reset writes the initial state (retracted: I:0/4 on, I:0/5 off)", r.F.Bit(0, 4) && !r.F.Bit(0, 5));
            r.O.Set(0, 2, true);
            r.Tick(); bool leftRetracted = !r.F.Bit(0, 4);
            int t = r.Until(() => r.F.Bit(0, 5), 1000) + 2;
            C("Sim cylinder: retracted sensor drops on the first moving tick", leftRetracted);
            C("Sim cylinder: extended sensor comes on at exactly 400 ms of extend (2 ms ticks)", t == 400, $"({t} ms)");
            r.O.Mode = SimProcessorMode.Program; // terminals dead: single solenoid springs back
            int back = r.Until(() => r.F.Bit(0, 4), 1000);
            C("Sim cylinder: in Program mode (outputs dead) a single solenoid springs back in 350 ms", back == 350 && !r.F.Bit(0, 5), $"({back} ms)");
            C("Sim cylinder: device state events were queued", r.E.Count > 0);
            r.F.W[0] |= 1 << 9; r.Tick();
            C("Sim field: bits the sim does not own are left alone (external I:0/9 kept)", r.F.Bit(0, 9));
            C("Sim field: no write was outside the layout", r.F.Rejected == 0);
        }
        {
            var d = new CylinderDevice { Id = "c2", Solenoid = "double", ExtendOutput = "O:0/2", RetractOutput = "O:0/3", ExtendedSensor = "I:0/5", RetractedSensor = "I:0/4", ExtendMs = 100, RetractMs = 100 };
            var r = new Rig(); r.Load(Doc(d));
            r.O.Set(0, 2, true); r.Tick(2, 25); r.O.Set(0, 2, false); r.Tick(2, 100);
            C("Sim cylinder: double solenoid holds mid-stroke with both coils off", !r.F.Bit(0, 4) && !r.F.Bit(0, 5) && r.M!.DeviceStateName(0) == "Stopped mid-stroke");
            r.O.Set(0, 3, true); r.Tick(2, 25);
            C("Sim cylinder: retract output returns it (50 ms back from the 50 ms point)", r.F.Bit(0, 4));
        }
        // ---------- motor ----------
        {
            var r = new Rig(); r.Load(Doc(new MotorDevice { Id = "m1", RunOutput = "O:0/1", AuxInput = "I:0/6", StartMs = 100, StopMs = 60 }));
            r.O.Set(0, 1, true);
            int on = r.Until(() => r.F.Bit(0, 6), 500);
            r.O.Set(0, 1, false);
            int off = r.Until(() => !r.F.Bit(0, 6), 500);
            C("Sim motor: aux on 100 ms after run, off 60 ms after run drops", on == 100 && off == 60, $"(on {on} ms, off {off} ms)");
        }
        // ---------- rules: follow with forMs, latch/unlatch edges ----------
        {
            var d = Doc();
            d.Rules.Add(new SimRule { Id = "r1", When = { new SimCondition { Address = "O:0/4", Is = "on", ForMs = 300 } }, Then = { new SimAction { Address = "I:0/8" } } });
            d.Rules.Add(new SimRule { Id = "r2", When = { new SimCondition { Address = "O:0/0", Is = "rising" } }, Then = { new SimAction { Address = "I:0/7", Action = "latch" } } });
            d.Rules.Add(new SimRule { Id = "r3", When = { new SimCondition { Address = "O:0/1", Is = "rising" } }, Then = { new SimAction { Address = "I:0/7", Action = "unlatch" } } });
            d.Rules.Add(new SimRule { Id = "r4", Combine = "any", When = { new SimCondition { Address = "T4:0/DN", Is = "on" }, new SimCondition { Address = "N7:0", Is = "above", Value = 100, Deadband = 10 } }, Then = { new SimAction { Address = "I:0/3" } } });
            var r = new Rig(); C("Sim rules: model builds", r.Load(d), string.Join(" | ", r.Issues));
            r.O.Set(0, 4, true);
            int f = r.Until(() => r.F.Bit(0, 8), 1000);
            C("Sim rule follow: I:0/8 follows O:0/4 after it has been on 300 ms", f == 300, $"({f} ms)");
            r.O.Set(0, 4, false); r.Tick();
            C("Sim rule follow: I:0/8 drops as soon as WHEN is false", !r.F.Bit(0, 8));
            r.O.Set(0, 0, true); r.Tick(); r.O.Set(0, 0, false); r.Tick(2, 5);
            C("Sim rule latch: I:0/7 stays on after the rising edge is gone", r.F.Bit(0, 7));
            r.O.Set(0, 1, true); r.Tick(); r.O.Set(0, 1, false); r.Tick();
            C("Sim rule unlatch: a rising edge on O:0/1 turns I:0/7 off", !r.F.Bit(0, 7));
            C("Sim rule: last rule fired is r3", r.M!.LastRuleFired >= 0 && r.M.RuleIds[r.M.LastRuleFired] == "r3");
            r.T.Files[(7, SimFileTypes.N)][0] = 105; r.Tick();
            bool above = r.F.Bit(0, 3);
            r.T.Files[(7, SimFileTypes.N)][0] = 95; r.Tick();
            bool inBand = r.F.Bit(0, 3);
            r.T.Files[(7, SimFileTypes.N)][0] = 89; r.Tick();
            bool belowBand = r.F.Bit(0, 3);
            C("Sim rule above with deadband: on at 105, stays on at 95, off below 90", above && inBand && !belowBand);
            r.T.Files[(4, SimFileTypes.T)][0] = 1 << 13; r.Tick();
            C("Sim rule any: T4:0/DN from the data table turns I:0/3 on", r.F.Bit(0, 3));
        }
        // ---------- pause ----------
        {
            var r = new Rig(); r.Load(Doc(new MotorDevice { Id = "m1", RunOutput = "O:0/1", AuxInput = "I:0/6", StartMs = 100, StopMs = 100 }));
            r.O.Set(0, 1, true); r.Tick(2, 25); // 50 ms in
            r.M!.Pause();
            r.Tick(2, 100);
            bool held = !r.F.Bit(0, 6);
            r.M.Resume();
            r.Tick(250, 1); // the host passes a big Delta on the first tick; the model must use 0
            bool stillOff = !r.F.Bit(0, 6);
            int rest = r.Until(() => r.F.Bit(0, 6), 500);
            C("Sim pause: devices freeze and the field holds while paused", held);
            C("Sim pause: the first tick after resume uses Delta 0", stillOff);
            C("Sim pause: timing resumes where it stopped (50 ms left)", rest == 50, $"({rest} ms)");
        }
        // ---------- faults ----------
        {
            var d = Doc(cyl, new MotorDevice { Id = "m1", RunOutput = "O:0/1", AuxInput = "I:0/6", StartMs = 20, StopMs = 20 },
                new AnalogDevice { Id = "a1", Input = "I:0.4", Mode = "constant", Value = 300 });
            d.Faults.Add(new SimFault { Id = "f1", Mode = "stuckOff", Target = "I:0/4", Enabled = true });
            d.Faults.Add(new SimFault { Id = "f2", Mode = "stuckOn", Target = "I:0/9" });
            d.Faults.Add(new SimFault { Id = "f3", Mode = "chatter", Target = "I:0/0", PeriodMs = 10 });
            d.Faults.Add(new SimFault { Id = "f4", Mode = "deviceJam", Target = "c1" });
            d.Faults.Add(new SimFault { Id = "f5", Mode = "stuckAt", Target = "I:0.4", Value = 1000 });
            d.Faults.Add(new SimFault { Id = "f6", Mode = "deviceJam", Target = "m1" });
            var r = new Rig(); C("Sim faults: model builds", r.Load(d), string.Join(" | ", r.Issues));
            C("Sim fault stuckOff: applied last, overrides the device (retracted sensor reads off)", !r.F.Bit(0, 4));
            r.Tick();
            C("Sim fault: FaultOn event for the enabled fault", Drain(r.E).Any(e => e.Kind == SimEventKind.FaultOn && e.Source == 0));
            r.M!.SetFaultEnabled("f1", false); r.Tick();
            C("Sim fault: clearing it gives the device's value back (I:0/4 on)", r.F.Bit(0, 4));
            r.M.SetFaultEnabled("f2", true); r.Tick();
            C("Sim fault stuckOn on an otherwise unused input", r.F.Bit(0, 9));
            r.M.SetFaultEnabled("f3", true);
            var seen = new List<bool>(); for (int i = 0; i < 20; i++) { r.Tick(); seen.Add(r.F.Bit(0, 0)); }
            int toggles = seen.Zip(seen.Skip(1)).Count(p => p.First != p.Second);
            C("Sim fault chatter: toggles every 10 ms (3 or 4 changes over 38 ms of 2 ms ticks)", toggles is 3 or 4, $"({toggles} changes over 38 ms)");
            r.M.SetFaultEnabled("f4", true); r.O.Set(0, 2, true); r.Tick(2, 400);
            C("Sim fault deviceJam: a jammed cylinder never reaches end of stroke", !r.F.Bit(0, 5) && !r.F.Bit(0, 4) && r.M.DeviceStateName(0) == "Jammed");
            r.M.SetFaultEnabled("f4", false);
            int fin = r.Until(() => r.F.Bit(0, 5), 1000);
            C("Sim fault deviceJam: clearing it lets the stroke finish", fin > 0 && fin <= 2, $"({fin} ms)");
            C("Sim analog constant writes 300 to I:0.4", r.F.W[4] == 300);
            r.M.SetFaultEnabled("f5", true); r.Tick();
            C("Sim fault stuckAt: I:0.4 reads 1000", r.F.W[4] == 1000);
            r.M.SetFaultEnabled("f6", true); r.O.Set(0, 1, true); r.Tick(2, 50);
            C("Sim fault deviceJam on a motor: aux never comes on", !r.F.Bit(0, 6));
            C("Sim faults: active count is 4 (f2, f3, f5, f6)", r.M.ActiveFaultCount == 4, $"({r.M.ActiveFaultCount})");
            r.M.Reset(r.F);
            C("Sim reset: devices back to initial, faults keep their enable", r.F.Bit(0, 9) && r.M.ActiveFaultCount == 4 && r.M.DeviceStateName(0) == "Retracted");
            ushort beforeUnload = r.F.W[0];
            r.M.Unload();
            r.F.W[0] = 0; r.Tick(2, 50);
            C("Sim unload: clears every fault (count 0, status lists none active) and stops writing the field",
                r.M.ActiveFaultCount == 0 && r.M.FaultStates().All(f => !f.Active) && r.F.W[0] == 0, $"(count {r.M.ActiveFaultCount}, field 0x{r.F.W[0]:X4}, before 0x{beforeUnload:X4})");
            C("Sim unload: fault toggles are refused after unload", !r.M.SetFaultEnabled("f2", true) && r.M.ActiveFaultCount == 0);
        }
        // ---------- generic ----------
        {
            var g = new GenericDevice
            {
                Id = "g1", Name = "Door", InitialState = "Closed",
                States = { new GenericState { Name = "Closed", Set = { new GenericSet { Address = "I:0/1", Value = 1 } } },
                           new GenericState { Name = "Open", Set = { new GenericSet { Address = "I:0/2", Value = 1 } } },
                           new GenericState { Name = "Other" } },
                Transitions =
                {
                    new GenericTransition { From = "Closed", To = "Open", When = new SimCondition { Address = "O:0/3", Cond = "rising" }, DelayMs = 500 },
                    new GenericTransition { From = "Closed", To = "Other", When = new SimCondition { Address = "O:0/3", Cond = "on" }, DelayMs = 500 },
                    new GenericTransition { From = "Open", To = "Closed", When = new SimCondition { Address = "O:0/3", Cond = "off", ForMs = 200 }, DelayMs = 0 },
                },
            };
            var r = new Rig(); C("Sim generic: model builds", r.Load(Doc(g)), string.Join(" | ", r.Issues));
            C("Sim generic: initial state sets its bits (Closed: I:0/1 on, I:0/2 off)", r.F.Bit(0, 1) && !r.F.Bit(0, 2));
            r.O.Set(0, 3, true); r.Tick(); r.Tick();
            C("Sim edges: an output already on at the first tick after load is not a rising edge", r.M!.DeviceStateName(0) == "Closed");
            r.O.Set(0, 3, false); r.Tick(2, 5);
            r.O.Set(0, 3, true);
            int open = r.Until(() => r.F.Bit(0, 2), 2000);
            C("Sim generic: rising edge then 500 ms delay fires (bits follow the new state)", open == 500 && !r.F.Bit(0, 1), $"({open} ms)");
            C("Sim generic: first match in list order wins (Open, not Other)", r.M!.DeviceStateName(0) == "Open");
            r.O.Set(0, 3, false);
            int closed = r.Until(() => r.F.Bit(0, 1), 1000);
            C("Sim generic: off for 200 ms then back to Closed", closed == 200, $"({closed} ms)");
            r.O.Set(0, 3, true); r.Tick(2, 100); r.O.Set(0, 3, false); r.Tick(2, 300);
            C("Sim generic: the delay is cancelled when the condition drops first", r.M.DeviceStateName(0) == "Closed");
            r.O.Set(0, 3, true); r.Tick(2, 300);
            r.M.Reset(r.F);
            C("Sim generic: reset returns to the initial state", r.M.DeviceStateName(0) == "Closed" && r.F.Bit(0, 1));
        }
        // ---------- analog ----------
        {
            var Lf = SimIoLayout.Create("1763-L16BWA", new[] { new SimExpansionModule(1, "1762-OF4") }); // O:1.0 raw/proportional 0 to 32,760
            var d = Doc(new AnalogDevice { Id = "a1", Input = "I:0.4", Mode = "ramp", Value = 0, Target = 1000, RampMs = 100 },
                new AnalogDevice { Id = "a2", Input = "I:0.5", Mode = "follow", Source = "O:1.0", Scale = 0.5, Offset = 10, LagMs = 0 });
            var r = new Rig("1763-L16BWA", Lf.Expansion);
            C("Sim analog: model builds (ramp on I:0.4, follow O:1.0 on I:0.5)", r.Load(d), string.Join(" | ", r.Issues));
            r.Tick(2, 25);
            C("Sim analog ramp: halfway at 50 ms (500)", r.F.W[4] == 500, $"({r.F.W[4]})");
            r.Tick(2, 50);
            C("Sim analog ramp: holds the target after the ramp time", r.F.W[4] == 1000);
            r.O.O[4] = 3000; r.Tick();
            C("Sim analog follow: 3000 x 0.5 + 10 clamps to 1023 (embedded raw max)", r.F.W[5] == 1023, $"({r.F.W[5]})");
            r.O.O[4] = 400; r.Tick();
            C("Sim analog follow: 400 x 0.5 + 10 = 210", r.F.W[5] == 210);
            r.O.Mode = SimProcessorMode.Program; r.Tick();
            C("Sim analog follow: analog outputs dead in Program give the offset (10)", r.F.W[5] == 10);
            var lagD = Doc(new AnalogDevice { Id = "a3", Input = "I:0.4", Mode = "follow", Source = "O:1.0", Scale = 1, LagMs = 100 },
                new AnalogDevice { Id = "a4", Input = "I:0.5", Mode = "sensor", EuMin = 0, EuMax = 200, Eu = 50, Units = "psi" });
            var r2 = new Rig("1763-L16BWA", Lf.Expansion); r2.Load(lagD);
            r2.O.O[4] = 1000; r2.Tick(2, 50);
            C("Sim analog lag: one time constant (100 ms) reaches about 63 percent (632)", Math.Abs(r2.F.W[4] - 632) <= 1, $"({r2.F.W[4]})");
            C("Sim analog sensor: 50 of 0 to 200 psi is 256 raw (1023 x 0.25, rounded)", r2.F.W[5] == 256, $"({r2.F.W[5]})");
            r2.M!.SetAnalog("a4", 500); r2.Tick();
            C("Sim analog sensor: above euMax clamps to raw 1023", r2.F.W[5] == 1023);
            var r3 = new Rig(); r3.Load(Doc(new AnalogDevice { Id = "a5", Input = "I:0.4", Mode = "constant", Value = -50 }));
            C("Sim analog clamp: below 0 writes 0", r3.F.W[4] == 0);
        }
        // ---------- buttons, selector, conveyor ----------
        {
            var d = Doc(new PushbuttonDevice { Id = "pb1", Input = "I:0/0", Kind = "momentary", PulseMs = 20 },
                new PushbuttonDevice { Id = "pb2", Input = "I:0/1", Kind = "maintained", NormallyClosed = true },
                new SelectorDevice { Id = "s1", Initial = "Manual", Positions = { new SelectorPosition { Name = "Auto", Inputs = { ["I:0/7"] = true } }, new SelectorPosition { Name = "Manual", Inputs = { ["I:0/7"] = false } } } },
                new ConveyorDevice { Id = "cv1", RunOutput = "O:0/5", PartPresentInput = "I:0/3", TravelMs = 40 });
            var r = new Rig(); C("Sim panel devices: model builds", r.Load(d), string.Join(" | ", r.Issues));
            C("Sim pushbutton: NC maintained reads on when released", r.F.Bit(0, 1) && !r.F.Bit(0, 0));
            r.M!.Press("pb1"); r.Tick(); bool p1 = r.F.Bit(0, 0); r.Tick(2, 10); bool p2 = r.F.Bit(0, 0);
            C("Sim pushbutton: momentary press lasts pulseMs", p1 && !p2);
            r.M.Press("pb2"); r.Tick();
            C("Sim pushbutton: maintained NC pressed opens the contact", !r.F.Bit(0, 1));
            r.M.SelectPosition("s1", "Auto"); r.Tick();
            C("Sim selector: Auto sets I:0/7", r.F.Bit(0, 7));
            r.M.PlacePart("cv1"); r.O.Set(0, 5, true);
            int arr = r.Until(() => r.F.Bit(0, 3), 200);
            C("Sim conveyor: a placed part arrives after 40 ms of running", arr == 40, $"({arr} ms)");
        }
        // ---------- no allocation ----------
        {
            var d = Doc(cyl, new MotorDevice { Id = "m1", RunOutput = "O:0/1", AuxInput = "I:0/6" },
                new AnalogDevice { Id = "a1", Input = "I:0.4", Mode = "sensor", EuMax = 10, Eu = 5 });
            d.Devices.Add(new GenericDevice { Id = "g1", InitialState = "A", States = { new GenericState { Name = "A", Set = { new GenericSet { Address = "I:0/8", Value = 1 } } }, new GenericState { Name = "B" } },
                Transitions = { new GenericTransition { From = "A", To = "B", When = new SimCondition { Address = "O:0/3", Cond = "rising" }, DelayMs = 4 }, new GenericTransition { From = "B", To = "A", When = new SimCondition { Address = "O:0/3", Cond = "off" } } } });
            d.Rules.Add(new SimRule { Id = "r1", When = { new SimCondition { Address = "N7:0", Is = "between", Value = 1, High = 5 } }, Then = { new SimAction { Address = "I:0/9" } } });
            d.Faults.Add(new SimFault { Id = "f1", Mode = "chatter", Target = "I:0/0", PeriodMs = 6, Enabled = true });
            var r = new Rig(); r.Load(d);
            for (int i = 0; i < 100; i++) { r.O.Set(0, 2, i % 50 < 25); r.O.Set(0, 3, i % 20 < 10); r.Tick(); while (r.E.TryRead(out _)) { } }
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 2000; i++) { r.O.Set(0, 2, i % 400 < 200); r.O.Set(0, 3, i % 20 < 10); r.Tick(); while (r.E.TryRead(out _)) { } }
            long bytes = GC.GetAllocatedBytesForCurrentThread() - before;
            C("Sim tick: 2000 ticks with every device kind, rules and a fault allocate 0 bytes", bytes == 0, $"({bytes} bytes)");
        }
        // ---------- templates and summaries ----------
        {
            var doc = new SimDocument { Processor = "1763-L16BWA" };
            foreach (var t in SimTemplates.All) doc.Devices.Add(SimTemplates.Create(t.Key, doc));
            C("Sim templates: every template creates a device with a unique id and no address filled in",
                doc.Devices.Select(x => x.Id).Distinct().Count() == SimTemplates.All.Count
                && SimJson.Serialize(doc).IndexOf("\"I:", StringComparison.Ordinal) < 0 && SimJson.Serialize(doc).IndexOf("\"O:", StringComparison.Ordinal) < 0);
            C("Sim templates: an unfilled template is reported (live validation), not silently accepted", SimValidator.HasErrors(SimValidator.Validate(doc, L, tbl)));
            var lines = doc.Devices.Select(d => SimSummary.Of(d)).ToList();
            lines.Add(SimSummary.Of(new SimRule { When = { new SimCondition { Address = "o:0/4", Is = "on", ForMs = 300 } }, Then = { new SimAction { Address = "i:0/8" } } }));
            lines.Add(SimSummary.Of(new GenericTransition { From = "Idle", To = "Active", When = new SimCondition { Address = "O:0/2", Cond = "rising" }, DelayMs = 500 }));
            C("Sim summaries: one line each, plain text, no em dash", lines.All(s => s.Length > 0 && !s.Contains('\n') && !s.Contains('\u2014')),
                "(" + lines[^2] + " / " + lines[^1] + ")");
        }
    }

    // ---------- expansion slots: the owner's SLOTS.SLC (captures/expansion-slots-20261124) ----------
    // Lines 5-12: base 1763 SCAN_IN 6 SCAN_OUT 4, 1762-IQ16 1/0, 1762-OB16 0/1, 1762-IT4 6/0, 1762-OF4 2/4.
    // DATA I:0, I:1, I:3, I:4 and O:0, O:2, O:4 (lines 71-91): no I:2, O:1 or O:3 file.
    public static SimIoLayout SlotsLayout() => SimIoLayout.Create("1763-L16BWA", new[]
    {
        new SimExpansionModule(1, "1762-IQ16"), new SimExpansionModule(2, "1762-OB16"),
        new SimExpansionModule(3, "1762-IT4"), new SimExpansionModule(4, "1762-OF4"),
    });

    static void SlotChecks(Action<string, bool, string> check)
    {
        void C(string l, bool c, string d = "") => check(l, c, d);
        var S = SlotsLayout();
        string? E(string a) => SimAddress.TryResolve(a, S, null, out _, out var e) ? null : e;
        C("Sim slots: SLOTS layout word counts per slot (I 6/1/0/6/2, O 4/0/1/0/4; SLOTS.SLC lines 5-12)",
            S.Slots.Select(x => $"{x.InputWords}/{x.OutputWords}").SequenceEqual(new[] { "6/4", "1/0", "0/1", "6/0", "2/4" }) && S.Inputs.Length == 15 && S.Outputs.Length == 9, "");
        C("Sim slots: I:1/0 to I:1/15 (IQ16) and O:2/0 to O:2/15 (OB16) resolve at their slot's own words",
            Enumerable.Range(0, 16).All(b => E($"I:1/{b}") is null && E($"O:2/{b}") is null)
            && SimAddress.TryResolve("I:1/3", S, null, out var a1, out _) && S.InputMap[a1.FlatWord] == (1, 0)
            && SimAddress.TryResolve("O:2/5", S, null, out var a2, out _) && S.OutputMap[a2.FlatWord] == (2, 0), "");
        C("Sim slots: data-table location is per slot (I:1/3 = I1 element 1 sub 0, O:4.2 = O0 element 4 sub 2, I:0.4 = element 0 sub 4); the flat index is field-image only",
            SimAddress.TryResolve("I:1/3", S, null, out var i13, out _) && i13.File == 1 && i13.Element == 1 && i13.Sub == 0 && i13.FlatWord == 6
            && SimAddress.TryResolve("O:4.2", S, null, out var o42, out _) && o42.File == 0 && o42.Element == 4 && o42.Sub == 2 && o42.FlatWord == 7
            && SimAddress.TryResolve("I:0.4", S, null, out var i04, out _) && i04.Element == 0 && i04.Sub == 4, "");
        string? noIn = E("I:2/0");
        C("Sim slots: slot 2 (1762-OB16) has no input file: I:2/0 refused with that reason", noIn is not null && noIn.Contains("no input words") && noIn.Contains("1762-OB16"), noIn ?? "");
        string? noOut = E("O:1/0"), noOut3 = E("O:3.0");
        C("Sim slots: no O:1 (IQ16) or O:3 (IT4) file", noOut is not null && noOut.Contains("no output words") && noOut3 is not null && noOut3.Contains("1762-IT4"), noOut ?? "");
        C("Sim slots: the OF4 has 2 input words: I:4.0 and I:4.1 exist (status, not driven by the sim), I:4.2 refused as out of range",
            S.InputIndex(4, 0) >= 0 && S.InputIndex(4, 1) >= 0 && S.InputIndex(4, 2) < 0
            && E("I:4.0") is { } r0 && r0.Contains("status") && E("I:4.2") is { } r2 && r2.Contains("input words 0 to 1"), E("I:4.2") ?? "");
        C("Sim slots: OF4 output words O:4.0 to O:4.3 are analog 0 to 32,760 (1763-RM001D line 1028); O:4.4 refused",
            Enumerable.Range(0, 4).All(w => SimAddress.TryResolve($"O:4.{w}", S, null, out var o, out _) && o.Kind == SimAddrKind.OutputWord && S.Outputs[o.FlatWord].RawMax == 32760) && E("O:4.4") is not null, "");
        C("Sim slots: IT4 I:3.0 to I:3.3 are analog with no known raw range; I:3.4 and I:3.5 are status (reserved)",
            Enumerable.Range(0, 4).All(w => S.Inputs[S.InputIndex(3, w)].Kind == SimWordKind.Analog && !S.Inputs[S.InputIndex(3, w)].RangeKnown)
            && E("I:3.4") is not null && E("I:3.5") is not null && E("I:3.6") is not null, "");
        string? s5 = E("I:5/0"), w256 = E("I:1.256");
        C("Sim slots: slot 5 refused (slots 1 to 4, 1763-RM001D line 1192); word 256 refused (0 to 255, line 1196)",
            s5 is not null && s5.Contains("1 to 4") && w256 is not null && w256.Contains("0 to 255"), s5 ?? "");
        C("Sim slots: 1762-IQ8 from the cited catalog is accepted (1 input word, 0 output words, bits 0-7)",
            SimIoLayout.TryCreate("1763-L16BWA", new[] { new SimExpansionModule(1, "1762-IQ8") }, out var iq8, out var eu)
            && iq8!.Slot(1) is { InputWords: 1, OutputWords: 0 }
            && iq8.Inputs[iq8.InputIndex(1, 0)].Kind == SimWordKind.Discrete
            && iq8.Inputs[iq8.InputIndex(1, 0)].PointMask == 0x00FF, eu ?? "");
        C("Sim slots: an unknown module catalog is refused with a clear message (word counts never guessed)",
            !SimIoLayout.TryCreate("1763-L16BWA", new[] { new SimExpansionModule(1, "1762-XX99") }, out _, out var eunk) && eunk!.Contains("not in the Sim module catalog") && eunk.Contains("not guess"), eunk ?? "");
        C("Sim slots: ioConfig word lists must match the module's SCAN_IN / SCAN_OUT",
            !SimIoLayout.TryCreate("1763-L16BWA", new[] { new SimExpansionModule(1, "1762-OF4", Array.Empty<SimIoWord>(), null) }, out _, out var ec) && ec!.Contains("SCAN_IN 2"), ec ?? "");
        C("Sim slots: ioConfig JSON with catalog only takes the catalog words",
            SimIoLayout.TryFromJson("{\"catalog\":\"1763-L16BWA\",\"modules\":[{\"slot\":1,\"catalog\":\"1762-IQ16\"},{\"slot\":2,\"catalog\":\"1762-OB16\"},{\"slot\":3,\"catalog\":\"1762-IT4\"},{\"slot\":4,\"catalog\":\"1762-OF4\"}]}", out var lj, out var lje)
            && lj!.Inputs.Length == 15 && lj.Outputs.Length == 9, lje ?? "");
        C("Sim slots: a full 16-bit placeholder range on an IT4 channel stays unknown (not driven on a guess)",
            SimIoLayout.Create("1763-L16BWA", new[] { new SimExpansionModule(1, "1762-IT4",
                Enumerable.Range(0, 4).Select(_ => SimIoWord.Analog(short.MinValue, short.MaxValue, "x")).Concat(new[] { SimIoWord.Reserved("s"), SimIoWord.Reserved("s") }).ToArray(), null) }).Inputs[6].RawMax == 0, "");
        C("Sim slots: summaries name the slot module for expansion points",
            SimSummary.Of(new MotorDevice { Name = "M", RunOutput = "O:2/5", AuxInput = "I:1/3", StartMs = 10, StopMs = 10 }, S).Contains("I:1/3 (slot 1 1762-IQ16)")
            && SimSummary.Of(new MotorDevice { Name = "M", RunOutput = "O:2/5", AuxInput = "I:1/3" }, S).Contains("O:2/5 (slot 2 1762-OB16)")
            && !SimSummary.Of(new MotorDevice { Name = "M", RunOutput = "O:0/1", AuxInput = "I:0/3" }, S).Contains("slot"), "");

        // ---- address dropdown contents ----
        var doc = new SimDocument { Processor = "1763-L16BWA" };
        doc.Devices.Add(new MotorDevice { Id = "m1", Name = "Feed motor", RunOutput = "O:2/0", AuxInput = "I:1/3" });
        doc.Rules.Add(new SimRule { Id = "r1", Name = "Latch part", When = { new SimCondition { Address = "O:0/1", Is = "on" } }, Then = { new SimAction { Address = "I:1/7", Action = "latch" } } });
        (string?, string?) Docs(string a) => a == "I:1/3" ? ("FEED_AUX", "Feed motor aux contact") : a == "B3:0/1" ? ("PART_OK", null) : (null, null);
        var inBits = SimPicker.Options(S, SimPickKind.InputBit, SimPickList.Inputs, new SimPickContext("device cyl9", true), doc, null, Docs);
        C("Sim dropdown: input bits = 10 embedded + 16 IQ16, grouped by slot, nothing from OB16/IT4/OF4 or reserved words",
            inBits.Count == 26 && inBits.Count(o => o.Slot == 0) == 10 && inBits.Count(o => o.Slot == 1) == 16
            && inBits.All(o => o.Address.StartsWith("I:")) && inBits.Where(o => o.Slot == 1).All(o => o.Group == "Slot 1 1762-IQ16 (16-Input 10/30 VDC)")
            && inBits.Where(o => o.Slot == 0).All(o => o.Group == "Slot 0 embedded (1763-L16BWA)") && !inBits.Any(o => o.Address.StartsWith("I:0.1") || o.Address.StartsWith("I:4")),
            $"({inBits.Count})");
        var outBits = SimPicker.Options(S, SimPickKind.OutputBit, SimPickList.Outputs, default, doc, null, Docs);
        C("Sim dropdown: output bits = 6 embedded + 16 OB16 (separate list); the input list is empty for an output field",
            outBits.Count == 22 && outBits.All(o => o.Address.StartsWith("O:")) && outBits.Count(o => o.Slot == 2) == 16
            && SimPicker.Options(S, SimPickKind.OutputBit, SimPickList.Inputs, default, doc, null, Docs).Count == 0, $"({outBits.Count})");
        var inWords = SimPicker.Options(S, SimPickKind.InputWord, SimPickList.Inputs, new SimPickContext("device a9", true), doc, null, Docs);
        C("Sim dropdown: analog input words = I:0.4, I:0.5 and IT4 I:3.0 to I:3.3; no OF4 status words",
            inWords.Select(o => o.Address).SequenceEqual(new[] { "I:0.4", "I:0.5", "I:3.0", "I:3.1", "I:3.2", "I:3.3" }), string.Join(",", inWords.Select(o => o.Address)));
        C("Sim dropdown: IT4 I:3.0 to I:3.3 show 'range unknown' and cannot be picked by a field that drives them; I:0.4/I:0.5 can",
            inWords.Where(o => o.Slot == 3).All(o => o.Note == SimPickOption.RangeUnknown && !o.Selectable)
            && inWords.Where(o => o.Slot == 0).All(o => o.Note is null && o.Selectable), string.Join(",", inWords.Select(o => $"{o.Address}:{o.Selectable}:{o.Note}")));
        var condWords = SimPicker.Options(S, SimPickKind.ConditionWord, SimPickList.Inputs, default, doc, null, Docs);
        C("Sim dropdown: a WHEN condition may read a range-unknown word (shown 'range unknown', still selectable)",
            condWords.Where(o => o.Slot == 3).All(o => o.Note == SimPickOption.RangeUnknown && o.Selectable) && condWords.Count(o => o.Slot == 3) == 4, "");
        var outWords = SimPicker.Options(S, SimPickKind.OutputWord, SimPickList.Outputs, default, doc, null, Docs);
        C("Sim dropdown: analog output words = OF4 O:4.0 to O:4.3 only", outWords.Select(o => o.Address).SequenceEqual(new[] { "O:4.0", "O:4.1", "O:4.2", "O:4.3" }), string.Join(",", outWords.Select(o => o.Address)));
        var aux = inBits.Single(o => o.Address == "I:1/3");
        C("Sim dropdown: a point owned by another writer is greyed with the owner name (one-writer rule)",
            !aux.Selectable && aux.Owner == "Feed motor (device m1)", aux.Owner ?? "");
        var mine = SimPicker.Options(S, SimPickKind.InputBit, SimPickList.Inputs, new SimPickContext("device m1", true), doc, null, Docs).Single(o => o.Address == "I:1/3");
        C("Sim dropdown: the owner itself still sees its own point as selectable", mine.Selectable);
        var latchPick = SimPicker.Options(S, SimPickKind.InputBit, SimPickList.Inputs, new SimPickContext("rule r2", true, SelfIsLatch: true), doc, null, Docs).Single(o => o.Address == "I:1/7");
        var followPick = SimPicker.Options(S, SimPickKind.InputBit, SimPickList.Inputs, new SimPickContext("rule r2", true), doc, null, Docs).Single(o => o.Address == "I:1/7");
        C("Sim dropdown: a latched point is open to another latch rule but greyed for a follow writer",
            latchPick.Selectable && !followPick.Selectable && followPick.Owner!.Contains("Latch part (rule r1) (latch/unlatch)"), followPick.Owner ?? "");
        var faultPick = SimPicker.Options(S, SimPickKind.InputBit, SimPickList.Inputs, new SimPickContext("fault f1", false), doc, null, Docs).Single(o => o.Address == "I:1/3");
        C("Sim dropdown: fault targets are not writers, so owned points stay selectable there", faultPick.Selectable);
        C("Sim dropdown: the project .EAS symbol and description show beside the address",
            aux.Symbol == "FEED_AUX" && aux.Description == "Feed motor aux contact" && inBits.Single(o => o.Address == "I:0/0").Symbol is null);
        C("Sim dropdown: type-to-filter matches address, symbol, description and slot heading",
            SimPicker.Filter(inBits, "feed_aux").Single().Address == "I:1/3" && SimPicker.Filter(inBits, "IQ16").Count() == 16 && SimPicker.Filter(inBits, "I:1/1").Count() == 7);
        var condLists = SimPicker.ListsFor(SimPickKind.ConditionBit);
        var condOut = SimPicker.Options(S, SimPickKind.ConditionBit, SimPickList.Outputs, default, doc, null, Docs);
        var tblT = new FakeTable(); tblT.Add(3, SimFileTypes.B, 4);
        var condTbl = SimPicker.Options(S, SimPickKind.ConditionBit, SimPickList.DataTable, default, doc, tblT, Docs, new[] { "B3:0/1", "I:1/3", "N7:0" });
        C("Sim dropdown: WHEN conditions offer O:, I: and documented data-table bits as separate lists (O: first)",
            condLists.SequenceEqual(new[] { SimPickList.Outputs, SimPickList.Inputs, SimPickList.DataTable }) && condOut.Count == 22
            && condTbl.Select(o => o.Address).SequenceEqual(new[] { "B3:0/1" }) && condTbl[0].Symbol == "PART_OK", string.Join(",", condTbl.Select(o => o.Address)));
        C("Sim dropdown: embedded-only controller offers 10 DI / 6 DO / 2 AI, nothing else",
            SimPicker.Options(SimIoLayout.Create("1763-L16BWA"), SimPickKind.InputBit, SimPickList.Inputs, default, null, null, null).Count == 10
            && SimPicker.Options(SimIoLayout.Create("1763-L16BWA"), SimPickKind.OutputBit, SimPickList.Outputs, default, null, null, null).Count == 6
            && SimPicker.Options(SimIoLayout.Create("1763-L16BWA"), SimPickKind.InputWord, SimPickList.Inputs, default, null, null, null).Count == 2
            && SimPicker.Options(SimIoLayout.Create("1763-L16BWA"), SimPickKind.OutputWord, SimPickList.Outputs, default, null, null, null).Count == 0, "");
    }

    /// <summary>Folder holding sim-samples (repo tree or an installed Studio500 tree), found by walking up from the Verify binary.</summary>
    static string? SamplesDir()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d is not null; d = d.Parent)
            if (File.Exists(Path.Combine(d.FullName, "sim-samples", "sample-operator-station.sim.json"))) return Path.Combine(d.FullName, "sim-samples");
        return null;
    }

    /// <summary>Operator Station (design agreed with). Storage, validation, panel model.</summary>
    static void OperatorChecks(Action<string, bool, string> check)
    {
        void C(string l, bool ok, string d = "") => check(l, ok, d);
        var S = SlotsLayout();

        // Sample file: only addresses already in sample-embedded.sim.json or the editor example (never invented).
        string? dir = SamplesDir();
        if (dir is null) Console.WriteLine("- SKIP: Operator Station sample checks (fixture not present: sim-samples/sample-operator-station.sim.json)");
        else C("Operator Station: sim-samples/sample-operator-station.sim.json is found next to the build", true, dir);
        if (dir is not null)
        {
            var sd = SimJson.Load(Path.Combine(dir, "sample-operator-station.sim.json"), out var se);
            var issues = sd is null ? new List<SimIssue>() : SimValidator.Validate(sd, S, null);
            C("Operator Station: the sample parses and validates with 0 errors on the slots layout (slots-ioconfig.json)",
                sd is not null && Ok(issues), string.Join(" | ", se.Concat(issues.Select(i => i.ToString()))));
            C("Operator Station: the sample has 7 controls in order: E-stop, momentary, maintained, 2-pos, 3-pos, 2 pilot lights",
                sd?.OperatorStation?.Items.Select(i => i.Kind).SequenceEqual(new[] { "estop", "momentary", "maintained", "selector2", "selector3", "pilot", "pilot" }) == true);
            var allowed = new HashSet<string> { "I:0/0", "I:0/4", "I:0/5", "O:0/4", /* sample-embedded */ "I:0/6", "I:0/8", "I:1/0", "I:1/1", "I:1/7", "O:2/5", /* editor example */ };
            var used = new HashSet<string>();
            if (sd is not null)
            {
                foreach (var d in sd.Devices)
                    switch (d)
                    {
                        case CylinderDevice c: used.Add(c.ExtendOutput); if (c.ExtendedSensor is { } x) used.Add(x); if (c.RetractedSensor is { } y) used.Add(y); break;
                        case PushbuttonDevice pb: used.Add(pb.Input); break;
                        case SelectorDevice sel: foreach (var b in SimOperator.SelectorBits(sel)) used.Add(b); break;
                    }
                foreach (var it in sd.OperatorStation!.Items) if (it.Output is { } o) used.Add(o);
                foreach (var f in sd.Faults) if (f.Target is { } t) used.Add(t);
            }
            C("Operator Station: every sample address is already in sample-embedded.sim.json or the editor example", used.Count > 0 && used.IsSubsetOf(allowed),
                string.Join(",", used.Except(allowed)));
            if (File.Exists(Path.Combine(dir, "sample-embedded.sim.json")))
            {
                var emb = SimJson.Load(Path.Combine(dir, "sample-embedded.sim.json"), out _);
                C("Operator Station: sample-embedded.sim.json (no station) still loads and has no operatorStation", emb is not null && emb.OperatorStation is null);
            }
            if (sd is not null)
            {
                var cards = SimOperator.Cards(sd, S, null, a => a == "I:0/8" ? ("IN_08", "Embedded input I/8") : (null, null));
                C("Operator Station: one card per control, in layout order, no problems on the sample", cards.Count == 7 && cards.All(c => c.Problem is null) && cards.Select(c => c.Index).SequenceEqual(Enumerable.Range(0, 7)),
                    string.Join(" | ", cards.Where(c => c.Problem is not null).Select(c => c.Caption + ": " + c.Problem)));
                C("Operator Station: a card shows the address, the .EAS symbol and the description (E-stop I:0/8 IN_08)",
                    cards[0].Addresses.SequenceEqual(new[] { "I:0/8" }) && cards[0].Symbols[0] == "IN_08" && cards[0].Descriptions[0] == "Embedded input I/8");
                C("Operator Station: the 3-position card lists both bits (I:1/0, I:1/1) and the 3 positions",
                    cards[4].Addresses.SequenceEqual(new[] { "I:1/0", "I:1/1" }) && cards[4].Positions.SequenceEqual(new[] { "Hand", "Off", "Auto" }));
            }
        }

        // Validation of the station layout.
        SimDocument D()
        {
            var d = Doc(new PushbuttonDevice { Id = "pb1", Input = "I:0/0", Kind = "momentary", PulseMs = 200 },
                new PushbuttonDevice { Id = "pb2", Input = "I:0/1", Kind = "maintained" },
                new PushbuttonDevice { Id = "es1", Input = "I:0/2", Kind = "maintained", NormallyClosed = true },
                new SelectorDevice { Id = "sel1", Initial = "Off", Positions = { new() { Name = "Off", Inputs = { ["I:0/3"] = false } }, new() { Name = "On", Inputs = { ["I:0/3"] = true } } } });
            d.OperatorStation = new SimOperatorStation();
            return d;
        }
        List<SimIssue> V(Action<SimDocument> f) { var d = D(); f(d); return SimValidator.Validate(d, S, null); }
        static SimOperatorItem I(string k, string? dev = null, string? o = null) => new() { Kind = k, Device = dev, Output = o };
        C("Operator Station: a valid station (momentary, maintained, E-stop, 2-pos, pilot) has no errors",
            Ok(V(d => d.OperatorStation!.Items.AddRange(new[] { I("momentary", "pb1"), I("maintained", "pb2"), I("estop", "es1"), I("selector2", "sel1"), I("pilot", null, "O:0/4") }))));
        C("Operator Station: an unknown kind is refused", Err(V(d => d.OperatorStation!.Items.Add(I("lever", "pb1"))), "kind is momentary"));
        C("Operator Station: a pilot light needs an O: bit", Err(V(d => d.OperatorStation!.Items.Add(I("pilot"))), "needs an O: bit"));
        C("Operator Station: a pilot light on an I: point is refused (read-only O: only)", Err(V(d => d.OperatorStation!.Items.Add(I("pilot", null, "I:0/5"))), "must be an O: bit"));
        C("Operator Station: a pilot light with a device is refused (it writes nothing)", Err(V(d => d.OperatorStation!.Items.Add(I("pilot", "pb1", "O:0/4"))), "has no device"));
        C("Operator Station: a pilot light on a point not on this controller is refused", Err(V(d => d.OperatorStation!.Items.Add(I("pilot", null, "O:0/15"))), "O:0/15")
            || V(d => d.OperatorStation!.Items.Add(I("pilot", null, "O:0/15"))).Any(i => i.MissingPoint));
        C("Operator Station: momentary on a maintained device is refused with the reason", Err(V(d => d.OperatorStation!.Items.Add(I("momentary", "pb2"))), "needs a momentary pushbutton"));
        C("Operator Station: an E-stop on a normally open button is refused (released must be 1)", Err(V(d => d.OperatorStation!.Items.Add(I("estop", "pb2"))), "normally closed contact (released = 1)"));
        C("Operator Station: a 3-position selector on a 1-bit selector is refused", Err(V(d => d.OperatorStation!.Items.Add(I("selector3", "sel1"))), "3 positions on 2 input bits"));
        C("Operator Station: a missing device is refused", Err(V(d => d.OperatorStation!.Items.Add(I("momentary", "pb9"))), "no device with id pb9"));
        C("Operator Station: the same device twice is refused", Err(V(d => d.OperatorStation!.Items.AddRange(new[] { I("momentary", "pb1"), I("momentary", "pb1") })), "already on the station as control 1"));
        C("Operator Station: a disabled device is a warning, not an error",
            V(d => { d.Devices[0].Enabled = false; d.OperatorStation!.Items.Add(I("momentary", "pb1")); }) is var dw && Ok(dw) && dw.Any(i => i.Severity == SimSeverity.Warning && i.Message.Contains("disabled")));

        // One-writer rule: the operator device owns its I: point; conflicts are refused with the owner's name.
        var ow = V(d =>
        {
            d.OperatorStation!.Items.Add(I("momentary", "pb1"));
            d.Rules.Add(new SimRule { Id = "r1", When = { new SimCondition { Address = "O:0/4", Is = "on" } }, Then = { new SimAction { Address = "I:0/0", Action = "follow" } } });
        });
        C("Operator Station: a rule that also writes the operator input I:0/0 is refused, naming device pb1 and rule r1",
            ow.Any(i => i.Severity == SimSeverity.Error && i.Message.Contains("I:0/0 has more than one writer") && i.Message.Contains("device pb1") && i.Message.Contains("rule r1")));
        var od = D(); od.OperatorStation!.Items.Add(I("momentary", "pb1"));
        var opts = SimPicker.Options(S, SimPickKind.InputBit, SimPickList.Inputs, new SimPickContext("device cyl9", true), od, null, null);
        var o00 = opts.FirstOrDefault(o => o.Address == "I:0/0");
        C("Operator Station: the dropdown greys I:0/0 for another writer with the owner (device pb1)", o00 is { Selectable: false, Owner: "device pb1" }, $"{o00}");
        var own = SimPicker.Options(S, SimPickKind.InputBit, SimPickList.Inputs, new SimPickContext("device pb1", true), od, null, null).FirstOrDefault(o => o.Address == "I:0/0");
        C("Operator Station: the owning device can still pick its own point", own is { Selectable: true });

        // Authoring helpers.
        var ad = new SimDocument { Processor = "1763-L16BWA" };
        var es = SimOperator.Add(ad, "estop");
        var esd = ad.Devices.OfType<PushbuttonDevice>().FirstOrDefault(x => x.Id == es.Device);
        C("Operator Station: Add E-stop makes a maintained NC pushbutton with no address filled in (the user picks it)",
            esd is { Kind: "maintained", NormallyClosed: true, Input: "" } && es.Device == "es1");
        var s3 = SimOperator.Add(ad, "selector3");
        var s3d = ad.Devices.OfType<SelectorDevice>().First(x => x.Id == s3.Device);
        SimOperator.SetInput(s3d, 0, "I:1/0"); SimOperator.SetInput(s3d, 1, "I:1/1");
        C("Operator Station: a new 3-position selector has 3 positions on 2 bits (A, both off, B) and starts at center",
            s3d.Positions.Count == 3 && SimOperator.SelectorBits(s3d).SequenceEqual(new[] { "I:1/0", "I:1/1" }) && s3d.Initial == "Center"
            && s3d.Positions[0].Inputs["I:1/0"] && !s3d.Positions[0].Inputs["I:1/1"] && !s3d.Positions[1].Inputs.Values.Any(v => v) && s3d.Positions[2].Inputs["I:1/1"]);
        C("Operator Station: picking an address for one bit re-keys it in every position", s3d.Positions.All(p => p.Inputs.ContainsKey("I:1/0") && !p.Inputs.ContainsKey("?A")));
        SimOperator.SetInput(s3d, 1, "I:1/0");
        C("Operator Station: the same address for both bits is not accepted", SimOperator.SelectorBits(s3d).SequenceEqual(new[] { "I:1/0", "I:1/1" }));
        C("Operator Station: kind change 3-pos to 2-pos keeps bit A", SimOperator.SetKind(ad, s3, "selector2") && SimOperator.SelectorBits(s3d).SequenceEqual(new[] { "I:1/0" }) && s3d.Positions.Count == 2);
        C("Operator Station: kind change across families (pushbutton to selector) is refused", !SimOperator.SetKind(ad, es, "selector2") && es.Kind == "estop");
        var pl = SimOperator.Add(ad, "pilot");
        C("Operator Station: a new pilot light has no device and defaults to green", pl.Device is null && pl.Color == "green");
        SimOperator.Move(ad, pl, -2);
        C("Operator Station: Move changes the layout order", ad.OperatorStation!.Items.IndexOf(pl) == 0);
        int devs = ad.Devices.Count;
        SimOperator.Remove(ad, es, removeDevice: false);
        C("Operator Station: Remove from station keeps the device (it still owns its input)", ad.Devices.Count == devs && !ad.OperatorStation!.Items.Contains(es));
        SimOperator.Remove(ad, s3, removeDevice: true);
        C("Operator Station: Remove control and device removes both", ad.Devices.Count == devs - 1 && ad.Devices.All(x => x.Id != s3.Device));
        var pbx = new PushbuttonDevice { Id = "pbx", Input = "I:0/0", Kind = "maintained", NormallyClosed = true };
        ad.Devices.Add(pbx);
        var ex = SimOperator.AddExisting(ad, pbx, out _);
        C("Operator Station: Show on Operator Station picks the kind from the device (maintained NC = E-stop)", ex?.Kind == "estop");
        C("Operator Station: the same device cannot be added twice", SimOperator.AddExisting(ad, pbx, out var why2) is null && why2!.Contains("already"));
        C("Operator Station: a cylinder cannot go on the station", SimOperator.AddExisting(ad, new CylinderDevice { Id = "c" }, out var why3) is null && why3!.Contains("takes pushbuttons"));

        // JSON storage.
        var rt = SimJson.TryParse(SimJson.Serialize(ad), out _);
        C("Operator Station: the station round-trips through .sim.json (kinds, devices, order, color)",
            rt?.OperatorStation?.Items.Select(i => (i.Kind, i.Device, i.Output, i.Color)).SequenceEqual(ad.OperatorStation!.Items.Select(i => (i.Kind, i.Device, i.Output, i.Color))) == true);
        C("Operator Station: a file without a station does not gain an operatorStation key (old files stay byte-stable)",
            !SimJson.Serialize(new SimDocument { Processor = "1763-L16BWA" }).Contains("operatorStation"));

        // Runtime: request bodies match the host parser (SimControlRequests.Device) and are idempotent.
        C("Operator Station: momentary hold = {\"pressed\":true,\"holdMs\":500} on press and every 250 ms, {\"pressed\":false} on release (never the press toggle)",
            SimOperator.Body("momentary", "down") == "{\"pressed\":true,\"holdMs\":500}" && SimOperator.Body("momentary", "up") == "{\"pressed\":false}"
            && SimOperator.HoldMs == 500 && SimOperator.HoldRenewMs == 250);
        C("Operator Station: E-stop push = pressed true, pull out = pressed false", SimOperator.Body("estop", "push") == "{\"pressed\":true}" && SimOperator.Body("estop", "pull") == "{\"pressed\":false}");
        C("Operator Station: a selector sends one {\"select\":name}, JSON-escaped", SimOperator.Body("selector3", "select", "Hand \"H\"") == "{\"select\":\"Hand \\u0022H\\u0022\"}" || SimOperator.Body("selector3", "select", "Hand \"H\"") == "{\"select\":\"Hand \\\"H\\\"\"}",
            SimOperator.Body("selector3", "select", "Hand \"H\""));
        bool threw = false; try { SimOperator.Body("pilot", "on"); } catch (ArgumentException) { threw = true; }
        C("Operator Station: a pilot light has no action (read-only)", threw);

        // Runtime behaviour through SimModel (the same calls /sim/device makes).
        var rg = new Rig(exp: new[] { new SimExpansionModule(1, "1762-IQ16"), new SimExpansionModule(2, "1762-OB16"), new SimExpansionModule(3, "1762-IT4"), new SimExpansionModule(4, "1762-OF4") });
        var rd = Doc(new PushbuttonDevice { Id = "pb1", Input = "I:0/0", Kind = "momentary", PulseMs = 200 },
            new PushbuttonDevice { Id = "es1", Input = "I:0/8", Kind = "maintained", NormallyClosed = true },
            new SelectorDevice { Id = "sel2", Initial = "Off", Positions = {
                new() { Name = "Hand", Inputs = { ["I:1/0"] = true, ["I:1/1"] = false } },
                new() { Name = "Off", Inputs = { ["I:1/0"] = false, ["I:1/1"] = false } },
                new() { Name = "Auto", Inputs = { ["I:1/0"] = false, ["I:1/1"] = true } } } });
        bool loaded = rg.Load(rd);
        C("Operator Station runtime: the station devices load in SimModel", loaded, string.Join(" | ", rg.Issues));
        if (loaded)
        {
            SimAddress.TryResolve("I:1/0", rg.L, null, out var a10);
            rg.Tick();
            C("Operator Station runtime: E-stop released writes 1 (NC) from Reset", rg.F.Bit(0, 8));
            rg.M!.SetPressed("es1", true); rg.Tick();
            bool esIn = !rg.F.Bit(0, 8);
            rg.Tick(2, 500);
            bool esHeld = !rg.F.Bit(0, 8);
            rg.M.SetPressed("es1", false); rg.Tick();
            C("Operator Station runtime: E-stop pushed writes 0, stays in for 1 s, pull out writes 1 again", esIn && esHeld && rg.F.Bit(0, 8));
            rg.M.SetPressed("pb1", true); rg.Tick(2, 500);
            bool held = rg.F.Bit(0, 0);
            rg.M.SetPressed("pb1", false); rg.Tick();
            C("Operator Station runtime: momentary press-and-hold stays on past pulseMs (1 s held) and goes off on release", held && !rg.F.Bit(0, 0));
            rg.M.SelectPosition("sel2", "Hand"); rg.Tick();
            bool hand = rg.F.Bit(a10.FlatWord, 0) && !rg.F.Bit(a10.FlatWord, 1);
            rg.M.SelectPosition("sel2", "Auto"); rg.Tick();
            bool auto = !rg.F.Bit(a10.FlatWord, 0) && rg.F.Bit(a10.FlatWord, 1);
            C("Operator Station runtime: 3-position Hand to Auto changes both bits in the same tick (one select, no in-between state)", hand && auto,
                $"(I:1.0 0x{rg.F.Get(a10.FlatWord):X4})");
            C("Operator Station runtime: an unknown position is refused (host answers 400)", !rg.M.SelectPosition("sel2", "Manual"));
            C("Operator Station runtime: pressed on a selector is refused (wrong device type)", !rg.M.SetPressed("sel2", true));
        }

        // Status parsing and the pilot-light fallback (host gap G2).
        const string status = """{"ok":true,"state":"running","file":"/tmp/x.sim.json","devices":[{"id":"pb1","name":"P","state":"Pressed"},{"id":"sel2","name":"S","state":"Auto"}],"mode":"Run","fault":null,"errors":[]}""";
        var hs = SimOperator.ParseStatus(status);
        C("Operator Station: /sim/status parse gives state, mode and device states", hs is { State: "running", Mode: "Run", Active: true } && hs.Devices["pb1"] == "Pressed" && hs.Devices["sel2"] == "Auto");
        C("Operator Station: a body that is not sim status is rejected", SimOperator.ParseStatus("{\"ok\":false,\"error\":\"not found\"}") is null && SimOperator.ParseStatus("<html>") is null);
        SimAddress.TryResolve("O:0/4", S, null, out var o04); SimAddress.TryResolve("O:2/5", S, null, out var o25);
        C("Operator Station pilot: O:0/4 on from /state o0 = 16", SimOperator.PilotFromState("""{"o0":16,"outputForces":[]}""", o04) == true);
        C("Operator Station pilot: an output force on O:0/4 wins, the same as at the terminals", SimOperator.PilotFromState("""{"o0":16,"outputForces":[{"word":0,"mask":16,"value":0}]}""", o04) == false);
        C("Operator Station pilot: expansion O:2/5 has no host read from /state, so null (older emulator fallback, never a guess)", SimOperator.PilotFromState("""{"o0":65535,"outputForces":[]}""", o25) is null);
        const string outputsJson = """
        {"ok":true,"mode":"Run","terminalsLive":true,"testModeNote":null,"sim":"running",
         "slots":[{"slot":0,"catalog":"1763-L16BWA","words":[{"word":0,"index":0,"kind":"discrete","value":25},
                   {"word":1,"index":1,"kind":"reserved","value":0},{"word":2,"index":2,"kind":"reserved","value":0},{"word":3,"index":3,"kind":"reserved","value":0}]},
                  {"slot":1,"catalog":"1762-IQ16","words":[]},
                  {"slot":2,"catalog":"1762-OB16","words":[{"word":0,"index":4,"kind":"discrete","value":32}]},
                  {"slot":3,"catalog":"1762-IT4","words":[]},
                  {"slot":4,"catalog":"1762-OF4","words":[{"word":0,"index":5,"kind":"analog","value":0},{"word":1,"index":6,"kind":"analog","value":10000},
                   {"word":2,"index":7,"kind":"analog","value":0},{"word":3,"index":8,"kind":"analog","value":0}]}]}
        """;
        var outs = SimOperator.ParseOutputs(outputsJson);
        C("Operator Station pilot: GET /sim/outputs parses mode, terminalsLive, and five SLOTS slots",
            outs is { Mode: "Run", TerminalsLive: true } && outs.Slots.Count == 5 && outs.Slots[2].Catalog == "1762-OB16" && outs.Slots[1].Words.Count == 0);
        C("Operator Station pilot: O:0/4 and expansion O:2/5 both read from /sim/outputs (value 25 bit 4, value 32 bit 5)",
            SimOperator.PilotFromOutputs(outs!, o04) == true && SimOperator.PilotFromOutputs(outs!, o25) == true);
        C("Operator Station pilot: O:0/1 is off in the same word (value 25 has bits 0, 3 and 4 on)",
            SimAddress.TryResolve("O:0/1", S, null, out var o01) && SimOperator.PilotFromOutputs(outs!, o01) == false);
        C("Operator Station pilot: /sim/status outputs array parses the same way as GET /sim/outputs",
            SimOperator.ParseOutputs("""{"ok":true,"state":"running","outputs":[{"slot":2,"catalog":"1762-OB16","words":[{"word":0,"index":4,"kind":"discrete","value":32}]}]}""") is { } fromStatus
            && SimOperator.PilotFromOutputs(fromStatus, o25) == true);
        C("Operator Station pilot: when /sim/outputs exists, PilotValue uses it and does not fall back to /state (O:2/5 is on, /state would be null)",
            SimOperator.PilotValue(o25, outs, """{"o0":65535,"outputForces":[]}""") == true);
        C("Operator Station pilot: when /sim/outputs is missing, PilotValue falls back to /state for O:0/4 only",
            SimOperator.PilotValue(o04, null, """{"o0":16,"outputForces":[]}""") == true && SimOperator.PilotValue(o25, null, """{"o0":65535,"outputForces":[]}""") is null);
        C("Operator Station: a body that is not /sim/outputs is rejected", SimOperator.ParseOutputs("{\"ok\":false,\"error\":\"not found\"}") is null && SimOperator.ParseOutputs("<html>") is null);
        var es1 = rd.Devices[1]; var sel2 = rd.Devices[2];
        C("Operator Station: the card shows what the sim writes (E-stop Released = 1, 3-pos Auto = 0,1)",
            SimOperator.Written(es1, "Released")!.SequenceEqual(new[] { true }) && SimOperator.Written(es1, "Pressed")!.SequenceEqual(new[] { false })
            && SimOperator.Written(sel2, "Auto")!.SequenceEqual(new[] { false, true }));

        // Loopback only.
        bool bad = false; try { using var _ = new SimHostClient(0); } catch (ArgumentOutOfRangeException) { bad = true; }
        using (var cl = new SimHostClient(17631))
            C("Operator Station: the panel client is fixed to 127.0.0.1 (no host setting) and refuses port 0", bad && SimHostClient.IsLoopback("127.0.0.1") && !SimHostClient.IsLoopback("192.0.2.250") && !SimHostClient.IsLoopback("0.0.0.0") && cl.Port == 17631);
    }

    /// <summary>the owner the editor shows * only after a real edit (SimDirtyTracker, used by MachineSimWindow.IsDirty).</summary>
    static void DirtyChecks(Action<string, bool, string> check)
    {
        void C(string l, bool c, string d = "") => check(l, c, d);
        string json = "{\"schema\":\"studio500.sim\",\"version\":1,\"processor\":\"1763-L16BWA\",\"devices\":[{\"type\":\"cylinder\",\"id\":\"cyl1\",\"name\":\"C\",\"solenoid\":\"single\",\"extendOutput\":\"O:0/4\",\"extendedSensor\":\"I:0/5\",\"retractedSensor\":\"I:0/4\",\"extendMs\":400,\"retractMs\":350}]}";
        var d = SimJson.TryParse(json, out var pe)!;
        var t = new SimDirtyTracker(); t.MarkClean(d);
        C("Sim editor dirty: a file just opened is not dirty", d is not null && !t.IsDirty(d), string.Join(" | ", pe));
        var cy = (CylinderDevice)d!.Devices[0];
        cy.ExtendMs = 400; cy.Name = "C"; cy.Enabled = true;
        C("Sim editor dirty: controls writing back the value they were given (open, select, layout) do not make it dirty", !t.IsDirty(d));
        cy.ExtendMs = 450;
        C("Sim editor dirty: a real edit makes it dirty", t.IsDirty(d));
        cy.ExtendMs = 400;
        C("Sim editor dirty: editing back to the saved value is clean again", !t.IsDirty(d));
        d.Faults.Add(new SimFault { Id = "f1", Mode = "stuckOff", Target = "I:0/5" });
        bool added = t.IsDirty(d);
        t.MarkClean(d);
        C("Sim editor dirty: adding a fault is dirty; save (MarkClean) clears it", added && !t.IsDirty(d));
        var n = new SimDocument { Processor = "1763-L16BWA" }; var tn = new SimDirtyTracker(); tn.MarkClean(n);
        C("Sim editor dirty: New is not dirty", !tn.IsDirty(n));
    }

    static List<SimEventRecord> Drain(SimEventBuffer b) { var l = new List<SimEventRecord>(); while (b.TryRead(out var e)) l.Add(e); return l; }

    static void StationFileChecks(Action<string, bool, string> check)
    {
        void C(string l, bool c, string d = "") => check(l, c, d);
        string dir = Path.Combine(Path.GetTempPath(), "studio500-sim-station-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            string slc = Path.Combine(dir, "SAMPLE-101 STATION A LEFT_261110.SLC");
            File.WriteAllText(slc, "PROCESSOR MicroLogix 1400\n");
            C("Sim station files: StationId from a station A program name is SAMPLE-101", SimStationFiles.StationId(slc) == "SAMPLE-101");
            string def = SimStationFiles.DefaultSimPath(slc)!;
            C("Sim station files: default sim is SAMPLE-101.sim.json beside the program", Path.GetFileName(def) == "SAMPLE-101.sim.json" && Path.GetDirectoryName(def) == dir);
            C("Sim station files: ExistingDefaultSim is null when the file is missing", SimStationFiles.ExistingDefaultSim(slc) is null);
            var empty = new SimDocument { Processor = "1766-L32BWA" };
            SimJson.Save(empty, def);
            string faults = Path.Combine(dir, "SAMPLE-101-faults.sim.json");
            SimJson.Save(empty, faults);
            C("Sim station files: ExistingDefaultSim finds the default file", SimStationFiles.ExistingDefaultSim(slc) == def);
            var listed = SimStationFiles.ListSims(slc);
            C("Sim station files: ListSims returns the default first, then the other sibling",
                listed.Count == 2 && listed[0] == def && listed.Contains(faults));
            string bak = SimStationFiles.BackupOnSave(def)!;
            C("Sim station files: BackupOnSave copies into sim-backups and leaves the original",
                File.Exists(bak) && bak.Contains(Path.Combine(dir, SimStationFiles.BackupFolderName)) && File.Exists(def)
                && !SimStationFiles.ListSims(slc).Any(p => p.Contains(SimStationFiles.BackupFolderName)));
        }
        finally { try { Directory.Delete(dir, true); } catch { } }

        string? repo = null;
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d is not null; d = d.Parent)
            if (Directory.Exists(Path.Combine(d.FullName, "src", "Studio500.Sim")) && Directory.Exists(Path.Combine(d.FullName, "samples")))
            { repo = d.FullName; break; }
        string sample = repo is null ? "" : Path.Combine(repo, "samples", "SAMPLE-101", "SAMPLE-101.sim.json");
        string faultsSample = repo is null ? "" : Path.Combine(repo, "samples", "SAMPLE-101", "SAMPLE-101-faults.sim.json");
        // a station sim/seq files stay repo-only and are not deployed.
        if (string.IsNullOrEmpty(sample) || !File.Exists(sample) || !File.Exists(faultsSample))
        {
            C("Sim station files: SAMPLE-101 DRAFT sims are box-only and are not on this machine (skipped)", true, sample);
            return;
        }
        var n = SimJson.Load(sample, out var ne);
        var f = SimJson.Load(faultsSample, out var fe);
        C("Sim station files: DRAFT SAMPLE-101.sim.json loads (JOB-A, 30 rules, 13 devices, 4 operator inputs, no faults, 1766-L32BWA)",
            n is not null && n.Processor == "1766-L32BWA" && n.Rules.Count == 30 && n.Faults.Count == 0
            && n.Devices.Count == 13 && n.OperatorStation is { Items: { Count: 4 } },
            string.Join(" | ", ne) + (n is null ? "" : $" rules={n.Rules.Count} faults={n.Faults.Count} devices={n.Devices.Count} items={n.OperatorStation?.Items.Count}"));
        C("Sim station files: DRAFT SAMPLE-101-faults.sim.json has the JOB-A rules plus cover-finish and 8 faults",
            f is not null && f.Processor == "1766-L32BWA" && f.Rules.Count == 35 && f.Faults.Count == 8 && f.Devices.Count == 14
            && f.Rules.Any(r => r.Id == "rr-cover-on") && f.Rules.Any(r => r.Id == "rr-cover-off-1s")
            && f.Rules.Any(r => r.Id == "rr-cover-back") && f.Rules.Any(r => r.Id == "rr-clear-when-leaving")
            && f.Rules.Any(r => r.Id == "p-st1-pad-support-reload")
            && f.Rules.Any(r => r.Id == "rr-cover-no-foam" && !r.Enabled)
            && f.Faults.Where(x => x.Id is "f-st1-ext-never" or "f-st1-vac-never" or "f-st3-ext-never" or "f-atlas-ok-never").All(x => !x.Enabled),
            string.Join(" | ", fe) + (f is null ? "" : $" rules={f.Rules.Count} faults={f.Faults.Count} devices={f.Devices.Count}"));
        C("Sim station files: neither DRAFT sim drives leftover I:2 or O:1 documentation records",
            n is not null && f is not null
            && !n.Devices.OfType<PushbuttonDevice>().Any(d => d.Input.StartsWith("I:2/", StringComparison.Ordinal) || d.Input.StartsWith("O:1/", StringComparison.Ordinal))
            && (n.OperatorStation?.Items.All(i => i.Output is null || !(i.Output.StartsWith("O:1/") || i.Output.StartsWith("I:2/"))) ?? false));
        C("Sim station files: both DRAFT sims have hmiWhitelist B3:70/0-7 and B3:0/2",
            n is not null && f is not null
            && n.HmiWhitelist is { Count: 2 } && f.HmiWhitelist is { Count: 2 }
            && n.HmiWhitelist.SequenceEqual(new[] { "B3:70/0-7", "B3:0/2" })
            && f.HmiWhitelist.SequenceEqual(new[] { "B3:70/0-7", "B3:0/2" }));
        C("Sim station files: hmiWhitelist B3:70/0-7 covers B3:70/0..7 and not B3:70/8 or B3:0/3",
            HmiSimulation.Allows(new[] { "B3:70/0-7", "B3:0/2" }, "B3:70/0")
            && HmiSimulation.Allows(new[] { "B3:70/0-7", "B3:0/2" }, "B3:70/7")
            && HmiSimulation.Allows(new[] { "B3:70/0-7", "B3:0/2" }, "B3:0/2")
            && !HmiSimulation.Allows(new[] { "B3:70/0-7", "B3:0/2" }, "B3:70/8")
            && !HmiSimulation.Allows(new[] { "B3:70/0-7", "B3:0/2" }, "B3:0/3")
            && !HmiSimulation.Allows(Array.Empty<string>(), "B3:70/0"));
        C("Sim station files: faults DRAFT keeps Job Select JOB-A and Red Rabbit Mode HMI simulation buttons (INFERRED); SAMPLE-101.sim.json has none (HMI controls belong in the HMI)",
            n is not null && f is not null
            && (n.HmiButtons is null || n.HmiButtons.Count == 0) && f.HmiButtons is { Count: 2 }
            && f.HmiButtons[0].Label == "Job Select JOB-A (B3:70/0, HMI INFERRED)" && f.HmiButtons[0].Address == "B3:70/0" && f.HmiButtons[0].Flag == "INFERRED"
            && f.HmiButtons[1].Label == "Red Rabbit Mode (B3:0/2, HMI INFERRED)" && f.HmiButtons[1].Address == "B3:0/2" && f.HmiButtons[1].Flag == "INFERRED"
            && HmiSimulation.Allows(n.HmiWhitelist, "B3:70/0") && HmiSimulation.Allows(n.HmiWhitelist, "B3:0/2")
            && !HmiSimulation.Allows(n.HmiWhitelist, "B3:0/3"),
            n is null ? "n null" : $"nButtons={n.HmiButtons?.Count} fButtons={f?.HmiButtons?.Count}");

        string remainingDir = Path.GetDirectoryName(sample)!;
        void CheckRemaining(string file, Action<SimDocument> assert, string label)
        {
            string path = Path.Combine(remainingDir, file);
            if (!File.Exists(path))
            {
                C("Sim station files: " + label + " is box-only and is not on this machine (skipped)", true, path);
                return;
            }
            var doc = SimJson.Load(path, out var err);
            bool ok = doc is not null;
            if (ok)
            {
                try { assert(doc!); }
                catch (Exception ex) { ok = false; err.Add(ex.Message); }
            }
            C("Sim station files: " + label, ok && doc is not null,
                string.Join(" | ", err) + (doc is null ? "" : $" rules={doc.Rules.Count} faults={doc.Faults.Count} devices={doc.Devices.Count}"));
        }
        CheckRemaining("SAMPLE-101-job-a-input-faults.sim.json", doc =>
        {
            if (doc.Processor != "1766-L32BWA") throw new Exception("processor");
            if (!doc.Rules.Any(r => r.Id == "p-operator-clears-nest" && r.Enabled)) throw new Exception("missing p-operator-clears-nest");
            if (!doc.Rules.Any(r => r.Id == "p-st1-pad-support-reload")) throw new Exception("missing reload");
            if (!doc.Rules.Any(r => r.Id == "rr-cover-on")) throw new Exception("missing rr-cover-on");
            string[] needed = { "f-sensor-latch", "f-pad-missing", "f-clamp-preassembled", "f-vac-off",
                "f-barrel-nut-missing", "f-sticker-missing", "f-pad-not-seated", "f-pad-not-seated-2",
                "f-anti-rotation-missing", "f-cover-lock-clip-missing", "f-remove-cover-foam", "f-light-curtain" };
            if (needed.Any(id => !doc.Faults.Any(f => f.Id == id && !f.Enabled))) throw new Exception("fault ids");
            if (doc.HmiWhitelist is null || !doc.HmiWhitelist.SequenceEqual(new[] { "B3:70/0-7", "B3:0/2" })) throw new Exception("whitelist");
        }, "DRAFT SAMPLE-101-job-a-input-faults.sim.json loads (v2 rules plus nest-clear and 12 disabled input faults)");
        CheckRemaining("SAMPLE-101-032b-crossbar.sim.json", doc =>
        {
            if (doc.HmiWhitelist is null || !doc.HmiWhitelist.Contains("B3:45/3-4") || !HmiSimulation.Allows(doc.HmiWhitelist, "B3:45/4"))
                throw new Exception("B3:45/4 not whitelisted");
            if (doc.HmiButtons is null || !doc.HmiButtons.Any(b => b.Address == "B3:45/4")) throw new Exception("032B button");
            if (!HmiSimulation.Allows(doc.HmiWhitelist, "B3:70/0") || HmiSimulation.Allows(doc.HmiWhitelist, "B3:0/5"))
                throw new Exception("whitelist range");
        }, "DRAFT SAMPLE-101-032b-crossbar.sim.json loads with B3:45/3-4 whitelist and SWITCH TO 032B button");
        CheckRemaining("SAMPLE-101-other-jobs.sim.json", doc =>
        {
            if (doc.HmiButtons is null || doc.HmiButtons.All(b => b.Address != "B3:70/1")
                || doc.HmiButtons.All(b => b.Address != "B3:70/3")
                || doc.HmiButtons.All(b => b.Address != "B3:70/6")
                || doc.HmiButtons.All(b => b.Address != "B3:70/7"))
                throw new Exception("job buttons");
            if (!doc.Rules.Any(r => r.Id == "r-job-c-o20-ext") || !doc.Rules.Any(r => r.Id == "r-job-c-o21-ret"))
                throw new Exception("JOB-C I:1/4 follow rules");
            if (doc.Rules.Any(r => r.Id == "r-job-c-o22-ext") || doc.Rules.Any(r => r.Id == "r-job-c-o23-ret"))
                throw new Exception("I:1/3 must not follow O:2/2 (9:13 wants it off)");
            if (!doc.Devices.Any(d => d.Id == "pb-i1-3"))
                throw new Exception("missing pb-i1-3");
            if (doc.HmiWhitelist is null || HmiSimulation.Allows(doc.HmiWhitelist, "B3:0/5")
                || HmiSimulation.Allows(doc.HmiWhitelist, "B3:0/11")
                || HmiSimulation.Allows(doc.HmiWhitelist, "B3:0/12"))
                throw new Exception("must not whitelist RR-complete seals");
        }, "DRAFT SAMPLE-101-other-jobs.sim.json loads (JOB-B, JOB-C, JOB-D, JOB-E buttons; JOB-C cylinder follow; no B3:0/5/11/12 writes)");
    }
}
