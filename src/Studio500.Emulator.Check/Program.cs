// Copyright (c) Bartlow Enterprises. All rights reserved.
// Studio500.Emulator.Check: tests for the Studio500 side of the ML1100 emulator plan.
//
// Offline (default, no network):
//   Studio500.Emulator.Check --config <emulator-test.json> [--bench-config <sample-server.json>] [--slc <BENCH_R0_ML1100.SLC>]
//                         [--r4 <r4-upload folder>]
//   Config shape, write whitelist, port handling, compare engine (fake readers),
//   CSV format and America/New_York timestamps, and the shared Studio500.Ladder API.
//   TON time bases (added 23 Nov 2026): opcode table 0x0F 0.01 s, 0xA7 0.001 s, 0x56 1.0 s;
//   timer CTL bits 8/9 (bit 8 = 0.001 s, bit 9 = 1.0 s) are read-only mirrors of the
// opcode, never status and never writable. --r4 also checks the team's r4 upload:
//   T4:3/4/5 opcode, time base, PRE 3000/4000/5, CTL bits and XIO own-DN rungs.
//
// Live (only when or says the emulator service is up):
//   Studio500.Emulator.Check --live --config <emulator-test.json> --machine Emulator_ML1100 [--expect-r4] [--write-test]
//   Refuses any machine that is not loopback, so it can never reach the bench.
//   Reads every tag plus extra words (I:0.0, O:0.0, B11:0, T4:0/T4:1 and C5:0 sub-elements).
//   --expect-r4 (READ-ONLY): T4:3/4/5 PRE, ACC, CTL; PRE 3000/4000/5, CTL bits 8/9 per
//   time base, and wrap-corrected ACC rates over about 3 s (100/s, 1000/s, 1/s).
//   --write-test [--admin-port 17631]: masked bit write of B11:0/0 (PCCC 0xAB, never
//   read-modify-write) and a B10:0 word write, each checked for side effects and restored,
//   plus an input-path check through the emulator's /force/input (loopback admin API).
//   No longer needs B11:0/1 SIM_PERMIT (11/24/2026). Direct libplctag, so it skips the OPC UA server and
//   its audit log; that is why it is loopback only.
using Studio500.Core.Compare;
using Studio500.Core.Config;
using Studio500.Core.Plc;
using Studio500.Ladder;

string? config = Arg("--config");
bool live = args.Contains("--live");
int fails = 0;
void Check(string label, bool ok, string detail = "")
{
    if (!ok) fails++;
    Console.WriteLine($"{(ok ? "PASS" : "FAIL")}: {label}{(detail.Length > 0 ? " " + detail : "")}");
}

try
{
    if (config == null) throw new ArgumentException("--config <emulator-test.json> is required.");
    if (live) return await Live(config, Arg("--machine") ?? "Emulator_ML1100", args.Contains("--write-test"), args.Contains("--expect-r4"));
    await Offline(config);
    Console.WriteLine(fails == 0 ? "RESULT: all offline checks passed." : $"RESULT: {fails} check(s) failed.");
    return fails == 0 ? 0 : 2;
}
catch (Exception ex)
{
    Console.Error.WriteLine(ex.Message);
    return 1;
}

async Task Offline(string path)
{
    // 1. Config
    ProjectConfig cfg = ConfigStore.Load(path);
    Check("emulator config validates", ConfigStore.Validate(cfg).Count == 0, string.Join("; ", ConfigStore.Validate(cfg)));
    MachineConfig? emu = cfg.Machines.FirstOrDefault(m => m.Enabled);
    Check("one enabled machine", cfg.Machines.Count(m => m.Enabled) == 1);
    Check("machine is loopback 127.0.0.1:44818, empty path", emu is { PlcIp: "127.0.0.1", Port: 44818 } && string.IsNullOrEmpty(emu.Path), $"({emu?.PlcIp}:{emu?.Port})");
    Check("no machine points at a non-loopback address", cfg.Machines.All(m => MachineCompare.IsLoopback(m.PlcIp)));
    Check("16 tags", emu?.Tags.Count == 16, $"({emu?.Tags.Count})");
    Check("writesEnabled kept on", cfg.Server.WritesEnabled);
    Check("listenAddress is loopback 127.0.0.1", cfg.Server.ListenAddress == "127.0.0.1", cfg.Server.ListenAddress ?? "(null)");
    Check("listen URL is opc.tcp://127.0.0.1:4841/Studio500", cfg.Server.ResolvedListenUrl() == "opc.tcp://127.0.0.1:4841/Studio500", cfg.Server.ResolvedListenUrl());
    var serverWritable = emu?.Tags.Where(t => t.Writable && WritePolicy.CheckServerWritable(t) is null).Select(t => t.Address + " " + t.DataType).OrderBy(s => s).ToList() ?? new();
    Check("server-writable tags are exactly B10:0 INT16 and B11:0/0 BOOL", serverWritable.SequenceEqual(new[] { "B10:0 INT16", "B11:0/0 BOOL" }), "(" + string.Join(", ", serverWritable) + ")");
    Check("every other tag is read-only", emu?.Tags.Count(t => t.Writable) == 2);
    Check("permissive B11:0/1 is in the map and read-only", emu?.Tags.Any(t => t.Address == WritePolicy.PermissiveAddress && !t.Writable) == true);
    Check("SIM_Inputs range 0 to 1023", emu?.Tags.Any(t => t.Address == "B10:0" && t.MinValue == 0 && t.MaxValue == 1023) == true);
    Check("whitelist in code unchanged", WritePolicy.HardWhitelist.Count == 2 && WritePolicy.HardWhitelist[0] == ("B10:0", TagDataType.INT16) && WritePolicy.HardWhitelist[1] == ("B11:0/0", TagDataType.BOOL));
    foreach (string bad in new[] { "S:0", "B3:0", "B12:0", "N7:0", "T4:0.PRE", "C5:0.ACC", "I:0.0", "O:0.0" })
    {
        var t = new TagConfig { BrowseName = "x", Address = bad, DataType = TagDataType.INT16, Writable = true };
        Check($"server refuses a write to {bad}", WritePolicy.CheckServerWritable(t) is not null);
    }
    Check("server refuses a write to B11:0/1", WritePolicy.CheckServerWritable(new TagConfig { BrowseName = "p", Address = "B11:0/1", DataType = TagDataType.BOOL, Writable = true }) is not null);

    string? bench = Arg("--bench-config");
    if (bench != null)
    {
        MachineConfig b = ConfigStore.Load(bench).Machines[0];
        bool same = emu != null && b.Tags.Count == emu.Tags.Count && b.Tags.Zip(emu.Tags).All(p => p.First.BrowseName == p.Second.BrowseName && MachineCompare.SameTag(p.First, p.Second) && p.First.Writable == p.Second.Writable && p.First.MinValue == p.Second.MinValue && p.First.MaxValue == p.Second.MaxValue);
        Check("tag map identical to " + Path.GetFileName(bench), same);
    }

    // 2. Port handling (gateway string handed to libplctag; no connection is made here)
    using (var r = new MicroLogixReader("127.0.0.1", 44818, null, 2000)) Check("port 44818 gives gateway 127.0.0.1", r.Gateway == "127.0.0.1", $"({r.Gateway})");
    using (var r = new MicroLogixReader("127.0.0.1", 44819, null, 2000)) Check("port 44819 gives gateway 127.0.0.1:44819", r.Gateway == "127.0.0.1:44819", $"({r.Gateway})");

    // 3. Compare engine with fake readers
    TagConfig T(string name, string addr, TagDataType type) => new() { BrowseName = name, Address = addr, DataType = type };
    var left = new MachineConfig { Name = "L", PlcIp = "127.0.0.1", Tags = { T("Same", "N7:0", TagDataType.INT16), T("Flicker", "B3:0", TagDataType.INT16), T("Diff", "B12:0", TagDataType.INT16),
        T("Acc", "T4:1.ACC", TagDataType.INT16), T("Err", "C5:0.ACC", TagDataType.INT16), T("OnlyLeft", "N7:1", TagDataType.INT16), T("Bit", "B11:0/0", TagDataType.BOOL) } };
    var right = new MachineConfig { Name = "R", PlcIp = "127.0.0.2", Tags = left.Tags.Where(t => t.BrowseName != "OnlyLeft").Select(t => T(t.BrowseName, t.Address, t.DataType)).Append(T("OnlyRight", "N7:2", TagDataType.INT16)).ToList() };
    (List<ComparePair> pairs, List<TagConfig> rightOnly) = MachineCompare.Pair(left, right);
    Check("pairing by address and type", pairs.Count == 7 && pairs.Count(p => p.Right == null) == 1 && rightOnly.Count == 1);
    int flickerReads = 0;
    Task<TagReadResult> L(TagConfig t, CancellationToken ct) => Task.FromResult(new TagReadResult(true, t.BrowseName switch { "Diff" => (object)(short)1, "Acc" => (short)50, "Bit" => true, _ => (short)7 }, "Good", DateTime.UtcNow, 0));
    Task<TagReadResult> R(TagConfig t, CancellationToken ct) => Task.FromResult(t.BrowseName switch
    {
        "Err" => new TagReadResult(false, null, "ErrorTimeout", DateTime.UtcNow, 0),
        "Flicker" => new TagReadResult(true, (short)(++flickerReads == 1 ? 8 : 7), "Good", DateTime.UtcNow, 0),
        "Diff" => new TagReadResult(true, (short)2, "Good", DateTime.UtcNow, 0),
        "Acc" => new TagReadResult(true, (short)51, "Good", DateTime.UtcNow, 0),
        "Bit" => new TagReadResult(true, true, "Good", DateTime.UtcNow, 0),
        _ => new TagReadResult(true, (short)7, "Good", DateTime.UtcNow, 0),
    });
    var fixedTime = new DateTimeOffset(2026, 11, 23, 8, 0, 0, TimeSpan.FromHours(-5));
    var pass = new ComparePass("L", L, "R", R, new[] { "Same" }, defaultIgnore: true, TimeSpan.FromMilliseconds(10), () => fixedTime);
    Dictionary<string, CompareOutcome> got = (await pass.RunAsync(pairs, CancellationToken.None)).ToDictionary(r => r.Pair.Name, r => r.Outcome);
    Check("equal values -> ignored when listed by --ignore", got["Same"] == CompareOutcome.Ignored);
    Check("difference that clears on the settle read -> settled", got["Flicker"] == CompareOutcome.Settled);
    Check("persistent difference -> false", got["Diff"] == CompareOutcome.False);
    Check("T4:1.ACC ignored by default", got["Acc"] == CompareOutcome.Ignored);
    Check("read failure -> read_error", got["Err"] == CompareOutcome.ReadError);
    Check("left-only tag -> missing", got["OnlyLeft"] == CompareOutcome.Missing);
    Check("equal bits -> true", got["Bit"] == CompareOutcome.True);
    var strict = new ComparePass("L", L, "R", R, Array.Empty<string>(), defaultIgnore: false, TimeSpan.Zero, () => fixedTime);
    Check("--no-default-ignore compares T4:1.ACC", (await strict.RunAsync(pairs.Where(p => p.Name == "Acc").ToList(), CancellationToken.None))[0].Outcome == CompareOutcome.False);
    Check("failure set is false, read_error, missing", new[] { CompareOutcome.False, CompareOutcome.ReadError, CompareOutcome.Missing }.All(MachineCompare.IsFailure)
        && !new[] { CompareOutcome.True, CompareOutcome.Settled, CompareOutcome.Ignored }.Any(MachineCompare.IsFailure));

    // 4. CSV and time zone
    Check("CSV header", MachineCompare.CsvHeader == "timestamp_et,tag,address,left_machine,left_value,right_machine,right_value,match");
    var row = new CompareRow(fixedTime, pairs.First(p => p.Name == "Diff"), "Bench_ML1100", "1", "Emulator, test", "2", CompareOutcome.False);
    string csv = MachineCompare.Csv(row);
    Check("CSV row and quoting", csv == "2026-11-23T08:00:00.000-05:00,Diff,B12:0,Bench_ML1100,1,\"Emulator, test\",2,false", $"({csv})");
    TimeSpan off = MachineCompare.Eastern.GetUtcOffset(new DateTime(2026, 11, 23, 13, 0, 0, DateTimeKind.Utc));
    Check("America/New_York offset on 23 Nov 2026 is -05:00", off == TimeSpan.FromHours(-5), $"({MachineCompare.Eastern.Id})");
    Check("loopback detection", MachineCompare.IsLoopback("127.0.0.1") && MachineCompare.IsLoopback("localhost") && MachineCompare.IsLoopback("::1") && !MachineCompare.IsLoopback("192.0.2.10"));

    // 5. Shared ladder model
    Check("LadderApi version 1", LadderApi.Version == 1);
    Check("instruction table has XIC, OTE, TON, CTU, RES", new[] { "XIC", "OTE", "TON", "CTU", "RES" }.All(LadderApi.Instructions.ContainsKey));
    if (Arg("--slc") is string slc)
    {
        LadderProgram p = LadderApi.Load(slc);
        int rungs = p.Files.Sum(f => f.Rungs.Count);
        var errors = LadderApi.Verify(p).Where(i => i.Severity == Severity.Error).ToList();
        Check($"LadderApi.Load({Path.GetFileName(slc)})", rungs > 0 && p.Data.ContainsKey("T4") && p.Data.ContainsKey("B10"), $"({p.Files.Count} files, {rungs} rungs, data {string.Join(" ", p.Data.Keys)})");
        Check("Verify finds no errors", errors.Count == 0, string.Join("; ", errors));
        Check("Walk sees every instruction", p.Files.Sum(f => f.Rungs.Sum(r => LadderApi.Walk(r.Elements).Count())) > 0);
    }

    // 6. TON time bases and timer CTL bits 8/9 (read-only mirrors of the opcode)
    var tbo = LadderApi.TonTimeBaseOpcodes;
    Check("TON opcode table: 0x0F 0.01 s, 0xA7 0.001 s, 0x56 1.0 s", tbo.Count == 3 && tbo.GetValueOrDefault((byte)0x0F) == "0.01" && tbo.GetValueOrDefault((byte)0xA7) == "0.001" && tbo.GetValueOrDefault((byte)0x56) == "1.0");
    foreach ((int ctl, string tb) in new[] { (0x0000, "0.01"), (0xC000, "0.01"), (0x0100, "0.001"), (0xC100, "0.001"), (0x0200, "1.0"), (0xE200, "1.0") })
        Check($"CTL 0x{ctl:X4} gives time base {tb}", LadderApi.TimerCtlTimeBase(ctl) == tb, $"({LadderApi.TimerCtlTimeBase(ctl) ?? "null"})");
    Check("CTL with bits 8 and 9 both set is unknown (never observed)", LadderApi.TimerCtlTimeBase(0x0300) is null);
    foreach (string a in new[] { "T4:3.CTL", "T4:4.CTL", "T4:5.CTL", "C5:0.CTL" })
    {
        bool parsed = PcccAddress.TryParse(a, out PcccAddress? pa, out string? perr);
        Check($"{a} parses as a word at byte 0 (whole-element read)", parsed && pa!.HasSubElement && !pa.IsSubElementBit && pa.SubElementByteOffset == 0 && pa.LibPlcTagName == a[..a.IndexOf('.')], perr ?? "");
        Check($"{a} is INT16 only", PcccAddress.ValidateTag(new TagConfig { BrowseName = "c", Address = a, DataType = TagDataType.INT16 }) is null
            && PcccAddress.ValidateTag(new TagConfig { BrowseName = "c", Address = a, DataType = TagDataType.BOOL }) is not null);
        var wt = new TagConfig { BrowseName = "c", Address = a, DataType = TagDataType.INT16, Writable = true };
        Check($"{a} is not writable (server and writer refuse)", WritePolicy.CheckServerWritable(wt) is not null && MicroLogixWriter.CheckWritable(wt) is not null);
    }
    foreach (string a in new[] { "T4:4.PRE", "T4:4.ACC", "T4:4.EN", "T4:5.DN" })
        Check($"server refuses a write to {a}", WritePolicy.CheckServerWritable(new TagConfig { BrowseName = "x", Address = a, DataType = a.EndsWith("PRE") || a.EndsWith("ACC") ? TagDataType.INT16 : TagDataType.BOOL, Writable = true }) is not null);
    foreach (string a in new[] { "T4:3", "T4:4", "T4:5", "C5:0", "T4:3/8", "T4:4/9" })
        Check($"bare or /bit timer/counter address {a} rejected", !PcccAddress.TryParse(a, out _, out _));
    // Status bits come from bits 15/14/13 only; bits 8/9 never leak into EN/TT/DN.
    foreach ((int ctl, bool en, bool tt, bool dn) in new[] { (0xC100, true, true, false), (0xC200, true, true, false), (0x0300, false, false, false), (0x2100, false, false, true) })
    {
        PcccAddress.TryParse("T4:4.EN", out var e, out _); PcccAddress.TryParse("T4:4.TT", out var t, out _); PcccAddress.TryParse("T4:4.DN", out var d, out _);
        bool gen = ((ctl >> e!.SubElementBit) & 1) == 1, gtt = ((ctl >> t!.SubElementBit) & 1) == 1, gdn = ((ctl >> d!.SubElementBit) & 1) == 1;
        Check($"CTL 0x{ctl:X4} decodes EN {(en ? 1 : 0)} TT {(tt ? 1 : 0)} DN {(dn ? 1 : 0)}", gen == en && gtt == tt && gdn == dn);
    }

    if (Arg("--r4") is string r4)
    {
        LadderProgram p = LadderApi.LoadUpload(r4);
        var errors = LadderApi.Verify(p).Where(i => i.Severity == Severity.Error).ToList();
        Check($"LadderApi.LoadUpload({Path.GetFileName(r4.TrimEnd('/', '\\'))})", p.Data.ContainsKey("T4"), $"({p.Files.Count} files, {p.Files.Sum(f => f.Rungs.Count)} rungs)");
        Check("r4 Verify finds no errors", errors.Count == 0, string.Join("; ", errors));
        List<TimerInfo> timers = LadderApi.Timers(p);
        foreach ((string addr, string tb, byte op, int pre, int bits) in new[] { ("T4:3", "0.01", (byte)0x0F, 3000, 0), ("T4:4", "0.001", (byte)0xA7, 4000, 0x0100), ("T4:5", "1.0", (byte)0x56, 5, 0x0200) })
        {
            TimerInfo? ti = timers.SingleOrDefault(x => x.Address == addr);
            Check($"r4 {addr} is one TON, opcode 0x{op:X2}, time base {tb} s from the opcode", ti is { Mnemonic: "TON" } && ti.Opcode == op && ti.TimeBase == tb && ti.Source == TimeBaseSource.Opcode,
                ti is null ? "(not found)" : $"({ti.Mnemonic} 0x{ti.Opcode:X2} {ti.TimeBase} {ti.Source}, LAD {ti.File} rung {ti.Rung})");
            if (ti is null) continue;
            int el = int.Parse(addr[3..]);
            int[] w = p.Data["T4"].ElementWords(el);
            Check($"r4 {addr} PRE {pre}", w[1] == pre, $"({w[1]})");
            Check($"r4 {addr} CTL bits 8/9 = 0x{bits:X4}, same time base as the opcode", (w[0] & 0x0300) == bits && ti.CtlTimeBase == tb, $"(CTL 0x{w[0]:X4}, {ti.CtlTimeBase})");
            var rung = p.Files.First(f => f.Number == ti.File).Rungs.First(r => r.Number == ti.Rung);
            var ins = LadderApi.Walk(rung.Elements).Select(x => x.Ins).ToList();
            int xio = ins.FindIndex(x => x.Mnemonic == "XIO" && x.Operands.Count == 1 && x.Operands[0].Text() == addr + "/DN");
            int ton = ins.FindIndex(x => x.Mnemonic == "TON");
            Check($"r4 {addr} rung is XIO {addr}/DN then TON (free-running)", xio >= 0 && ton > xio, "(" + string.Join(" ", ins.Select(x => x.Mnemonic + " " + string.Join(",", x.Operands.Select(o => o.Text())))) + ")");
        }
        Check("every r4 timer: CTL bits 8/9 agree with the opcode", timers.Count > 0 && timers.All(x => x.CtlTimeBase == x.TimeBase),
            "(" + string.Join(", ", timers.Select(x => $"{x.Address} {x.TimeBase}/{x.CtlTimeBase}")) + ")");
    }
}

async Task<int> Live(string path, string machineName, bool writeTest, bool expectR4)
{
    ProjectConfig cfg = ConfigStore.Load(path);
    if (ConfigStore.Validate(cfg) is { Count: > 0 } errs) throw new ArgumentException(string.Join(Environment.NewLine, errs));
    MachineConfig m = cfg.Machines.SingleOrDefault(x => x.Name == machineName) ?? throw new ArgumentException($"Machine {machineName} not in {path}.");
    if (!MachineCompare.IsLoopback(m.PlcIp))
        throw new ArgumentException($"Refused: {m.Name} is at {m.PlcIp}, not loopback. The live check is for the emulator on this PC only.");
    Console.WriteLine($"Live emulator check against {m.Name} {m.PlcIp}:{m.Port} (loopback). libplctag {MicroLogixReader.NativeVersion}.");
    using var reader = MicroLogixReader.For(m);
    using var cts = new CancellationTokenSource(TimeSpan.FromMinutes(2));
    foreach (TagConfig t in m.Tags)
    {
        TagReadResult r = await reader.ReadAsync(t, cts.Token);
        Check($"read {t.BrowseName} ({t.Address} {t.DataType})", r.Ok, $"= {MachineCompare.FormatValue(r.Value)} {r.Status} {r.ElapsedMs:0} ms");
    }
    // Word reads as libplctag sends them (0xA2). Timer and counter sub-elements make Studio500
    // read the whole 3-word element (T4:1, C5:0) and pick the word or bit from it.
    foreach ((string addr, TagDataType type) in new[] { ("I:0.0", TagDataType.INT16), ("O:0.0", TagDataType.INT16), ("B11:0", TagDataType.INT16),
                 ("T4:0.ACC", TagDataType.INT16), ("T4:1.PRE", TagDataType.INT16), ("T4:1.ACC", TagDataType.INT16), ("T4:1.EN", TagDataType.BOOL),
                 ("T4:1.TT", TagDataType.BOOL), ("T4:1.DN", TagDataType.BOOL), ("C5:0.ACC", TagDataType.INT16), ("C5:0.CU", TagDataType.BOOL) })
    {
        var t = new TagConfig { BrowseName = "raw", Address = addr, DataType = type };
        TagReadResult r = await reader.ReadAsync(t, cts.Token);
        Check($"extra read {addr} ({type}, 0xA2)", r.Ok, $"= {MachineCompare.FormatValue(r.Value)} {r.Status}");
    }
    if (expectR4)
    {
        // READ-ONLY. r4 free-running TONs (XIO own-DN): PRE, CTL bits 8/9, ACC rate.
        async Task<short> I16(string a)
        {
            TagReadResult r = await reader.ReadAsync(new TagConfig { BrowseName = "raw", Address = a, DataType = TagDataType.INT16 }, cts.Token);
            if (!r.Ok) throw new InvalidOperationException($"read {a} failed: {r.Status}");
            return Convert.ToInt16(r.Value);
        }
        var exp = new[] { (n: 3, tb: "0.01", sec: 0.01, pre: 3000, bits: 0), (n: 4, tb: "0.001", sec: 0.001, pre: 4000, bits: 0x0100), (n: 5, tb: "1.0", sec: 1.0, pre: 5, bits: 0x0200) };
        var first = new Dictionary<int, (short acc, long ticks)>();
        foreach (var e in exp)
        {
            short pre = await I16($"T4:{e.n}.PRE");
            short ctl = await I16($"T4:{e.n}.CTL");
            Check($"live T4:{e.n}.PRE = {e.pre}", pre == e.pre, $"({pre})");
            Check($"live T4:{e.n}.CTL bits 8/9 = 0x{e.bits:X4} ({e.tb} s)", (ctl & 0x0300) == e.bits && LadderApi.TimerCtlTimeBase(ctl) == e.tb, $"(CTL 0x{(ushort)ctl:X4}, EN {(ctl >> 15) & 1} TT {(ctl >> 14) & 1} DN {(ctl >> 13) & 1})");
            first[e.n] = (await I16($"T4:{e.n}.ACC"), System.Diagnostics.Stopwatch.GetTimestamp());
        }
        await Task.Delay(3000, cts.Token);
        foreach (var e in exp)
        {
            short acc = await I16($"T4:{e.n}.ACC");
            long now = System.Diagnostics.Stopwatch.GetTimestamp();
            double s = (now - first[e.n].ticks) / (double)System.Diagnostics.Stopwatch.Frequency;
            int a0 = first[e.n].acc;
            int delta = acc >= a0 ? acc - a0 : (e.pre - a0) + acc; // one wrap at most in 3 s
            double expected = s / e.sec;
            bool ok = e.sec >= 1.0 ? Math.Abs(delta - expected) <= 1.5 : Math.Abs(delta - expected) <= 0.10 * expected;
            Check($"live T4:{e.n} ACC advances at the {e.tb} s base", ok, $"({a0} -> {acc} in {s:0.000} s: {delta} counts, {delta / s:0.00}/s, expected {1 / e.sec:0.##}/s)");
        }
    }
    if (writeTest)
    {
        // 11/24/2026: no longer gated on B11:0/1 SIM_PERMIT. The emulator stopped defaulting it (Machine Sim
        // design Rev 1 decision 4), so the program owns it like a real PLC. The masked-write check now asserts
        // that B11:0/1 is unchanged, whatever its value, and the input path is checked through the emulator's
        // field side (/force/input) instead of SIM_SHIM. Loopback emulator only (checked above).
        TagConfig perm = WritePolicy.PermissiveTag;
        TagReadResult p = await reader.ReadAsync(perm, cts.Token);
        Check("read permissive B11:0/1 (informational, not a gate)", p.Ok, $"= {MachineCompare.FormatValue(p.Value)} {p.Status}");
        TagConfig mode = m.Tags.Single(t => t.Address == "B11:0/0" && t.Writable);
        TagConfig word = new() { BrowseName = "B11_Word", Address = "B11:0", DataType = TagDataType.INT16 };
        short before = (short)(await reader.ReadAsync(word, cts.Token)).Value!;
        bool was = ((before >> 0) & 1) == 1;
        await MicroLogixWriter.WriteBitAsync(m, mode, !was, BitWriteMethod.Native, cts.Token);
        short after = (short)(await reader.ReadAsync(word, cts.Token)).Value!;
        // Bit 2 (SIM_ACTIVE) is ladder output from B11:0/0 AND B11:0/1, so it may follow; only bit 1 must not move.
        Check("masked bit write B11:0/0 (0xAB) flips bit 0 and leaves B11:0/1 alone", ((after ^ before) & 1) == 1 && ((after ^ before) & 2) == 0, $"(B11:0 0x{(ushort)before:X4} -> 0x{(ushort)after:X4})");
        await MicroLogixWriter.WriteBitAsync(m, mode, was, BitWriteMethod.Native, cts.Token);
        await Task.Delay(50, cts.Token);
        short restored = (short)(await reader.ReadAsync(word, cts.Token)).Value!;
        Check("B11:0/0 restored, B11:0/1 unchanged", ((restored ^ before) & 3) == 0, $"(0x{(ushort)restored:X4})");

        TagConfig sim = m.Tags.Single(t => t.Address == "B10:0" && t.Writable);
        short simBefore = (short)(await reader.ReadAsync(sim, cts.Token)).Value!;
        short probe = (short)(simBefore == 0x155 ? 0x2AA : 0x155);
        await MicroLogixWriter.WriteInt16Async(m, sim, probe, cts.Token);
        short simAfter = (short)(await reader.ReadAsync(sim, cts.Token)).Value!;
        Check($"word write B10:0 = {probe}", simAfter == probe, $"(read back {simAfter})");
        await MicroLogixWriter.WriteInt16Async(m, sim, simBefore, cts.Token);
        Check("B10:0 restored", (short)(await reader.ReadAsync(sim, cts.Token)).Value! == simBefore);

        await FieldInputCheck(m, reader, cts.Token);
    }
    Console.WriteLine(fails == 0 ? "RESULT: live emulator checks passed." : $"RESULT: {fails} live check(s) failed.");
    return fails == 0 ? 0 : 2;
}

// Input path without SIM_SHIM: force I:0/3 on the emulator's field side (admin API, loopback), read I:0.0 over
// PCCC, check the ladder copy (BENCH_R0 rung "XIO B11:0/2 MOV I:0.0 B12:0"), then put I:0/3 back and clear.
// Leaves any existing user forces alone: if a force is already set, the check refuses to touch it and fails loudly.
async Task FieldInputCheck(MachineConfig m, MicroLogixReader reader, CancellationToken ct)
{
    int adminPort = int.TryParse(Arg("--admin-port"), out var ap) ? ap : 17631;
    var baseUri = new Uri($"http://127.0.0.1:{adminPort}/");
    using var http = new HttpClient { BaseAddress = baseUri, Timeout = TimeSpan.FromSeconds(5) };
    async Task<System.Text.Json.JsonElement> Get(string path)
    {
        using var doc = System.Text.Json.JsonDocument.Parse(await http.GetStringAsync(path, ct));
        return doc.RootElement.Clone();
    }
    async Task<bool> Post(string path, string body)
    {
        using var resp = await http.PostAsync(path, new StringContent(body, System.Text.Encoding.ASCII, "application/json"), ct);
        return resp.IsSuccessStatusCode;
    }
    async Task<short> Read(string a) => Convert.ToInt16((await reader.ReadAsync(new TagConfig { BrowseName = "raw", Address = a, DataType = TagDataType.INT16 }, ct)).Value);
    System.Text.Json.JsonElement st;
    try { st = await Get("state"); }
    catch (Exception ex) { Check($"field input check: emulator admin API at {baseUri}", false, "(" + ex.Message + ")"); return; }
    // /state (EmulatorHost.StateJson): forcedIMask (word 0) and inputForces [{word, mask, value}] for every forced word.
    int maskBefore = st.TryGetProperty("forcedIMask", out var fm) && fm.TryGetInt32(out int fmv) ? fmv : 0;
    if (st.TryGetProperty("inputForces", out var lf) && lf.ValueKind == System.Text.Json.JsonValueKind.Array && lf.GetArrayLength() > 0) maskBefore |= 0x10000;
    if (maskBefore != 0) { Check("field input check: no input forces set before the test (refusing to change someone's forces)", false, $"(mask 0x{maskBefore:X4})"); return; }
    short i0 = await Read("I:0.0");
    bool had = (i0 & 0x8) != 0;
    bool ok = await Post("force/input", "{\"word\":0,\"value\":" + (had ? 0 : 8) + ",\"mask\":8}");
    await Task.Delay(100, ct);
    short i1 = await Read("I:0.0");
    Check($"field input: /force/input I:0/3 = {(had ? 0 : 1)} reaches I:0.0 over PCCC", ok && ((i1 ^ i0) & 0x8) != 0, $"(I:0.0 0x{(ushort)i0:X4} -> 0x{(ushort)i1:X4})");
    short b11 = await Read("B11:0");
    if ((b11 & 0x4) == 0)
    {
        short b12 = await Read("B12:0");
        Check("field input: the ladder sees it (B12:0 = I:0.0 while SIM_ACTIVE B11:0/2 is off)", ((b12 ^ i1) & 0x8) == 0, $"(B12:0 0x{(ushort)b12:X4})");
    }
    else Console.WriteLine("INFO: B11:0/2 SIM_ACTIVE is on, so B12:0 carries B10:0; ladder copy of I:0.0 not checked.");
    await Post("force/input", "{\"word\":0,\"value\":" + (had ? 8 : 0) + ",\"mask\":8}");
    await Task.Delay(100, ct);
    bool cleared = await Post("force/input/clear", "{}");
    await Task.Delay(50, ct);
    short i2 = await Read("I:0.0");
    Check("field input: I:0/3 put back and forces cleared", cleared && ((i2 ^ i0) & 0x8) == 0, $"(I:0.0 0x{(ushort)i2:X4})");
}

string? Arg(string name)
{
    int i = Array.IndexOf(args, name);
    return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
}
