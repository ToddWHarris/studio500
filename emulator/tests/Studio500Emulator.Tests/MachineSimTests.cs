using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using Studio500Emulator;
using Studio500Emulator.MachineSim;

namespace Studio500Emulator.Tests;

/// <summary>Machine Sim host tests (spec machine-sim-interface-v2-agreed.md). Loopback only.</summary>
public static partial class Program
{
    private static void RunMachineSimTests()
    {
        Run("Sim: input scan merges field image with per-word forces; forces win", TestSimInputMerge);
        Run("Sim: no sim loaded keeps legacy input behaviour (I: writes stick, word-0 forces)", TestSimLegacyInputs);
        Run("Sim: analog and reserved words cannot be forced; field writes outside points are rejected", TestSimForceRules);
        Run("Sim: physical outputs off in Program, Fault, Run w/Fault, Suspend; output forces hit terminals not O:", TestSimPhysicalOutputs);
        Run("Sim: pause holds time (Delta 0 on resume), step advances one tick, clamp and overrun counters", TestSimTiming);
        Run("Sim: hook exception detaches and faults the sim, never the PLC", TestSimHookFault);
        Run("Sim: image sizing from 1763-L16 catalog plus expansion ioConfig; 1766 and >4 modules refused", TestSimImageSizing);
        Run("Sim: /sim/load path restriction (project folder or home, .sim.json, no traversal or links out)", TestSimPathPolicy);
        Run("Sim: fake hook toggles I:0/0 from physical O:0/4 in a loop through the real ladder", TestSimFakeHookLoop);
        Run("Sim: /sim endpoints over loopback HTTP (status, load, run, pause, step, reset, unload)", TestSimEndpoints);
        Run("Sim: reset returns devices to initial state and clears the field image; emulator /reset keeps it", TestSimResetSemantics);
        Run("Sim: field image, forces and sim survive a download and an online edit", TestSimSurvivesDownloadAndOnlineEdit);
        Run("Sim: host tick path (context, field writes, physical outputs, event ring) allocates nothing", TestSimTickNoAlloc);
        RunMachineSimIntegrationTests();
    }

    // ---- helpers ----

    private sealed class FakeHook : IScanHook
    {
        public Action<ScanHookContext>? OnTick;
        public readonly List<TimeSpan> Deltas = new();
        public readonly List<ProcessorMode> Modes = new();
        public void AfterScan(in ScanHookContext ctx)
        {
            Deltas.Add(ctx.Delta);
            Modes.Add(ctx.Mode);
            OnTick?.Invoke(ctx);
        }
    }

    /// <summary>A model that owns I:0/7 and sets it to its initial state on Reset, counts ticks.</summary>
    private sealed class InitialStateModel : ISimModel
    {
        public int Resets;
        public long Ticks;
        public void AfterScan(in ScanHookContext ctx) => Ticks++;
        public void Reset(IFieldInputs field) { Resets++; Ticks = 0; field.SetBit(0, 7, true); }
        public SimModelStatus GetStatus() => new(new[] { new SimDeviceState("sel1", "Mode", "Manual") }, Array.Empty<SimFaultState>());
        public string Describe(in SimEvent e) => "e" + e.Code;
    }

    private sealed class FixedLoader : ISimModelLoader
    {
        public readonly ISimModel Model;
        public FixedLoader(ISimModel m) => Model = m;
        public SimLoadResult Load(SimLoadContext ctx) => SimLoadResult.Ok(Model);
    }

    private static EmulatorHost NewSimHost(ManualClock? clock = null)
    {
        var host = EmulatorHost.FromSlc(SlcPath(), clock);
        return host;
    }

    private static ushort I(EmulatorHost h, int w) => h.Data.GetWord(1, BenchFiles.TypeI, 0, w);

    private static void Throws<T>(Action a, string msg) where T : Exception
    {
        try { a(); }
        catch (T) { return; }
        throw new Exception(msg);
    }

    private sealed class NoAllocHook : IScanHook
    {
        public SimEventRing? Ring;
        public void AfterScan(in ScanHookContext ctx)
        {
            bool o = ctx.Outputs.GetBit(0, 4);
            ctx.Field.SetBit(0, 0, !o);
            ctx.Field.SetWord(4, (ushort)(ctx.ScanCount & 1023), 0xFFFF);
            ctx.Table.TryGetBit(3, BenchFiles.TypeB, 0, 0, 0, out _);
            Ring?.TryWrite(new SimEvent(SimEventKind.Info, ctx.ScanCount, ctx.Now, 0, 1, o ? 1 : 0));
        }
    }

    // ---- tests ----

    private static void TestSimInputMerge()
    {
        var host = NewSimHost();
        var hook = new FakeHook();
        host.SetScanHook(hook);
        Assert(host.Io.FieldActive, "field active with a hook attached");
        var f = host.Io.Field;
        f.SetWord(0, 0x0155, 0x03FF);  // I:0/0,2,4,6,8 on
        f.SetWord(4, 512, 0xFFFF);     // I:0.4 analog channel 0 (1763-RM001D 1312) = 5 V nominal
        host.Data.SetWord(1, BenchFiles.TypeI, 0, 0, 0xFFFF); // a comms write to I: is overwritten by the input scan
        host.Io.SetInputForce(0, 0x0002, 0x0003);             // force I:0/0 off and I:0/1 on
        host.Engine.ScanOnce();
        // I = (field & ~mask) | (force & mask) = (0x0155 & ~3) | (2 & 3) = 0x0156
        Assert(I(host, 0) == 0x0156, "I:0.0 merge, got 0x" + I(host, 0).ToString("X4"));
        Assert(I(host, 4) == 512, "I:0.4 takes the field value, got " + I(host, 4));
        f.SetBit(0, 1, false); f.SetBit(0, 0, true);  // field disagrees with the force
        host.Engine.ScanOnce();
        Assert((I(host, 0) & 0x3) == 0x2, "forces win over the field");
        host.Io.ClearInputForces();
        host.Engine.ScanOnce();
        Assert((I(host, 0) & 0x3) == 0x1, "field returns when forces clear, got 0x" + I(host, 0).ToString("X4"));
        // Legacy word-0 API still works on top of the field.
        host.Engine.ForcedI0 = 0x0000; host.Engine.ForcedIMask = 0x0001;
        host.Engine.ScanOnce();
        Assert((I(host, 0) & 0x1) == 0, "legacy ForcedI0/ForcedIMask forces I:0/0 off");
    }

    private static void TestSimLegacyInputs()
    {
        var host = NewSimHost();
        Assert(!host.Io.FieldActive, "no sim: field inactive");
        host.Data.SetWord(1, BenchFiles.TypeI, 0, 0, 0x0010);
        host.Data.SetWord(1, BenchFiles.TypeI, 0, 4, 300);
        host.Engine.ScanOnce();
        Assert(I(host, 0) == 0x0010 && I(host, 4) == 300, "no sim: I: data written by comms is kept, as before");
        host.Engine.ForcedI0 = 0x0001; host.Engine.ForcedIMask = 0x0001;
        host.Engine.ScanOnce();
        Assert(I(host, 0) == 0x0011, "no sim: force merged over current I:");
        host.Engine.ForcedIMask = 0x0002; host.Engine.ForcedI0 = null; // mask without a value: no force (legacy rule)
        host.Engine.ScanOnce();
        Assert(I(host, 0) == 0x0011, "mask without value does nothing");
    }

    private static void TestSimForceRules()
    {
        var host = NewSimHost();
        Throws<InvalidDataException>(() => host.Io.SetInputForce(4, 100, 0xFFFF), "analog I:0.4 must not be forceable");
        Throws<InvalidDataException>(() => host.Io.SetInputForce(1, 1, 1), "reserved I:0.1 must not be forceable");
        Throws<InvalidDataException>(() => host.Io.SetInputForce(6, 1, 1), "I:0.6 does not exist on a 1763-L16 with no expansion");
        Throws<InvalidDataException>(() => host.ForceInput("{\"word\":5,\"value\":10}"), "admin force on analog I:0.5 refused");
        Throws<InvalidDataException>(() => host.Io.SetOutputForce(1, 1, 1), "reserved O:0.1 output force refused");
        host.SetScanHook(new FakeHook());
        var f = host.Io.Field;
        long before = host.Io.RejectedWrites;
        f.SetBit(0, 12, true);   // I:0/12 is not a terminal (10 DI)
        f.SetBit(2, 0, true);    // reserved word
        f.SetBit(9, 0, true);    // no such word
        f.SetBit(4, 0, true);    // SetBit on an analog word
        Assert(host.Io.RejectedWrites == before + 4, "four rejected writes, got " + (host.Io.RejectedWrites - before));
        Assert(f.Get(0) == 0 && f.Get(2) == 0 && f.Get(4) == 0, "rejected writes change nothing");
    }

    private static void TestSimPhysicalOutputs()
    {
        var host = NewSimHost();
        var po = host.Sim.Outputs;
        host.Data.SetWord(0, BenchFiles.TypeO, 0, 0, 0x0015);
        void Mode(ushort s21, ushort s6) { host.Data.SetWord(2, BenchFiles.TypeS, 1, 0, s21); host.Data.SetWord(2, BenchFiles.TypeS, 6, 0, s6); }
        Mode(0x0026, 0); // Remote Run
        Assert(po.Get(0) == 0x0015, "Run: terminals = O:");
        Assert(PhysicalOutputs.ModeOf(host.Data, out _) == ProcessorMode.Run, "mode Run");
        Mode(0x001E, 0);
        Assert(po.Get(0) == 0x0015, "local Run: terminals = O:");
        Mode(0x0021, 0); // Remote Program
        Assert(po.Get(0) == 0, "Program: all outputs de-energized (1763-UM001G line 9395)");
        Assert(PhysicalOutputs.ModeOf(host.Data, out _) == ProcessorMode.Program, "mode Program");
        Mode(0x0011, 0);
        Assert(po.Get(0) == 0, "local Program: 0");
        Mode(0x2026, 0x0012); // Run w/Fault
        Assert(po.Get(0) == 0, "Run w/Fault: outputs reset (1763-RM001D line 26670)");
        Assert(PhysicalOutputs.ModeOf(host.Data, out _) == ProcessorMode.Fault, "mode Fault");
        Mode(0x0026, 0x0012); // fault code without the bit
        Assert(po.Get(0) == 0, "S2:6 fault code: outputs off (1763-RM001D line 7552)");
        Mode(0x0023, 0); // Remote Suspend
        Assert(po.Get(0) == 0, "Suspend: all outputs de-energized (1763-RM001D 14654-14656)");
        Mode(0x0027, 0); // Remote Test Continuous: terminals off (RSLogix help 215781; 1747-UM011G pp. 129-130)
        Assert(PhysicalOutputs.ModeOf(host.Data, out _) == ProcessorMode.Test, "mode Test");
        Assert(po.Get(0) == 0, "Test Continuous: physical outputs off, O: file unchanged");
        Assert(host.Data.GetWord(0, BenchFiles.TypeO, 0, 0) == 0x0015, "O: still 0x0015 in Test Continuous");
        Mode(0x0028, 0); // Remote Test Single Scan
        Assert(po.Get(0) == 0, "Test Single Scan: physical outputs off");
        // Output forces: terminal state changes, O: file does not (1763-RM001D 1247-1253).
        Mode(0x0026, 0);
        host.ForceOutput("{\"word\":0,\"bit\":0,\"value\":false}");
        host.ForceOutput("{\"word\":0,\"bit\":5,\"value\":true}");
        Assert(po.Get(0) == 0x0034, "forced terminals 0x0034, got 0x" + po.Get(0).ToString("X4"));
        Assert(host.Data.GetWord(0, BenchFiles.TypeO, 0, 0) == 0x0015, "O: data file unaffected by the force");
        Mode(0x0021, 0);
        Assert(po.Get(0) == 0, "Program beats an output force (all outputs de-energized)");
        Mode(0x0026, 0);
        host.ClearOutputForce();
        Assert(po.Get(0) == 0x0015, "forces cleared");
        Assert(po.Get(1) == 0 && po.Get(9) == 0, "reserved / missing words read 0");
        Assert(po.WordCount == 4, "1763-L16 O: words = 4");
    }

    private static void TestSimTiming()
    {
        var clock = new ManualClock();
        var host = NewSimHost(clock);
        var hook = new FakeHook();
        host.SetScanHook(hook);
        host.Sim.AfterScanUnderGate();                // first tick: Delta 0
        clock.Advance(TimeSpan.FromMilliseconds(10));
        host.Sim.AfterScanUnderGate();
        Assert(hook.Deltas.Count == 2 && hook.Deltas[0] == TimeSpan.Zero && hook.Deltas[1] == TimeSpan.FromMilliseconds(10), "deltas 0, 10 ms");
        Assert(host.Sim.Now == TimeSpan.FromMilliseconds(10), "Now 10 ms");
        host.Sim.Pause();
        clock.Advance(TimeSpan.FromSeconds(5));
        host.Sim.AfterScanUnderGate();                // paused: no call
        Assert(hook.Deltas.Count == 2, "paused: hook not called");
        host.Sim.Step("{\"scans\":3}");               // 3 ticks of one scan period each
        Assert(hook.Deltas.Count == 5, "step 3 calls the hook 3 times");
        var tick = TimeSpan.FromMilliseconds(host.ScanPeriodMs);
        Assert(hook.Deltas.Skip(2).All(d => d == tick), "each step Delta = one scan period");
        Assert(host.Sim.Now == TimeSpan.FromMilliseconds(10) + 3 * tick, "Now advanced by 3 ticks only, not by the 5 s pause");
        Assert(host.Sim.State == SimState.Paused, "still paused after step");
        clock.Advance(TimeSpan.FromSeconds(2));
        host.Sim.Run();
        host.Sim.AfterScanUnderGate();
        Assert(hook.Deltas[^1] == TimeSpan.Zero, "first tick after resume has Delta 0");
        clock.Advance(TimeSpan.FromSeconds(3));       // a stall
        host.Sim.AfterScanUnderGate();
        Assert(hook.Deltas[^1] == SimRuntime.MaxDelta && host.Sim.DeltaClamps == 1, "stall clamped to 250 ms and counted");
        Throws<InvalidOperationException>(() => host.Sim.Step("{}"), "step while running is refused");
        // Overrun: a hook slower than the budget.
        host.Sim.HookBudget = TimeSpan.FromTicks(1);
        hook.OnTick = _ => Thread.SpinWait(20000);
        long before = host.Sim.Overruns;
        host.Sim.AfterScanUnderGate();
        Assert(host.Sim.Overruns == before + 1, "overrun counted");
        var status = host.Sim.StatusJson();
        Assert(status.Contains("\"overruns\":", StringComparison.Ordinal), "overruns in /sim/status");
    }

    private static void TestSimHookFault()
    {
        var host = NewSimHost();
        var hook = new FakeHook { OnTick = _ => throw new InvalidOperationException("boom") };
        host.SetScanHook(hook);
        host.Engine.ScanOnce();
        host.Sim.AfterScanUnderGate();
        Assert(host.Sim.State == SimState.Faulted, "sim faulted");
        Assert(host.Sim.FaultMessage!.Contains("boom"), "fault message kept");
        host.Sim.AfterScanUnderGate();
        Assert(hook.Deltas.Count == 1, "detached: not called again");
        Assert(host.Data.GetWord(2, BenchFiles.TypeS, 6, 0) == 0 && (host.Data.GetWord(2, BenchFiles.TypeS, 1, 0) & 0x2000) == 0, "PLC not faulted");
        Assert(host.Engine.RunEnabled, "PLC still scanning");
        Throws<InvalidOperationException>(() => host.Sim.Run(), "run refused until reset");
        hook.OnTick = null;
        host.Sim.Reset();
        Assert(host.Sim.State == SimState.Loaded, "reset clears the sim fault");
        host.Sim.Run();
        host.Sim.AfterScanUnderGate();
        Assert(hook.Deltas.Count == 2, "re-attached after reset");
        host.Sim.Drain();
    }

    private static void TestSimImageSizing()
    {
        var bare = IoLayout.ForCatalog("1763-L16BWA", null);
        Assert(bare.InputWordCount == 6 && bare.OutputWordCount == 4, "1763-L16: 6 I words, 4 O words");
        Assert(bare.Inputs[0].PointMask == 0x03FF && bare.Outputs[0].PointMask == 0x003F, "10 DI, 6 DO");
        Assert(bare.Inputs[4].Kind == IoWordKind.Analog && bare.Inputs[5].Kind == IoWordKind.Analog, "I:0.4, I:0.5 analog");
        Assert(bare.Inputs[4].RawMax == 1023, "10-bit 0..1023");
        foreach (var cat in new[] { "1763-L16AWA", "1763-L16BBB", "1763-L16DWD" })
            Assert(IoLayout.ForCatalog(cat, null).InputWordCount == 6, cat);
        // Expansion: slot 1 = 1762-IQ8 (one input word, bits 0-7: 1763-RM001D lines 679-682),
        // slot 2 = a module with 2 analog in words and 1 discrete out word (shape only; real word maps come from the project).
        var json = "{\"catalog\":\"1763-L16BWA\",\"modules\":[" +
                   "{\"slot\":1,\"catalog\":\"1762-IQ8\",\"inputs\":[{\"kind\":\"discrete\",\"mask\":255}],\"outputs\":[]}," +
                   "{\"slot\":2,\"catalog\":\"TEST-MOD\",\"inputs\":[{\"kind\":\"analog\",\"rawMin\":0,\"rawMax\":4095},{\"kind\":\"analog\",\"rawMin\":0,\"rawMax\":4095}],\"outputs\":[{\"kind\":\"discrete\",\"mask\":255}]}]}";
        var exp = IoLayout.FromJson(json);
        Assert(exp.InputWordCount == 9 && exp.OutputWordCount == 5, $"6+1+2 I words, 4+1 O words (got {exp.InputWordCount}, {exp.OutputWordCount})");
        Assert(exp.InputIndex(1, 0) == 6 && exp.InputIndex(2, 1) == 8 && exp.OutputIndex(2, 0) == 4, "flat index map");
        Assert(exp.InputIndex(3, 0) == -1, "no slot 3");
        var host = NewSimHost();
        host.ConfigureIo(exp);
        Assert(host.Io.Field.WordCount == 9 && host.Sim.Outputs.WordCount == 5, "field and outputs sized from the layout");
        host.SetScanHook(new FakeHook());
        host.Io.Field.SetBit(6, 3, true);
        Assert(host.Io.Field.Get(6) == 0x0008, "I:1/3 settable in the field image");
        host.Io.SetInputForce(6, 0x0001, 0x0001); // discrete expansion word forceable
        Throws<InvalidDataException>(() => host.Io.SetInputForce(7, 1, 1), "expansion analog word not forceable");
        Throws<InvalidOperationException>(() => host.ConfigureIo(bare), "reconfigure refused while a sim is loaded");
        Throws<NotSupportedException>(() => IoLayout.ForCatalog("1766-L32BWAA", null), "1766 refused until the 1766 model exists");
        Throws<NotSupportedException>(() => IoLayout.ForCatalog("1764-LSP", null), "unknown catalog refused");
        var five = Enumerable.Range(1, 5).Select(s => new ExpansionModule(s, "1762-IQ8", new[] { IoWord.Discrete(0xFF, "") }, Array.Empty<IoWord>())).ToList();
        Throws<InvalidDataException>(() => IoLayout.ForCatalog("1763-L16BWA", five), "5 modules refused (max 4, 1763-UM001G line 500)");
        var gap = new List<ExpansionModule> { new(2, "1762-IQ8", new[] { IoWord.Discrete(0xFF, "") }, Array.Empty<IoWord>()) };
        Throws<InvalidDataException>(() => IoLayout.ForCatalog("1763-L16BWA", gap), "slot gap refused");
    }

    private static void TestSimPathPolicy()
    {
        string root = Path.Combine(Path.GetTempPath(), "studio500-simpath-" + Guid.NewGuid().ToString("N")[..8]);
        string proj = Path.Combine(root, "proj"), home = Path.Combine(root, "home"), other = Path.Combine(root, "other");
        Directory.CreateDirectory(proj); Directory.CreateDirectory(Path.Combine(proj, "sims")); Directory.CreateDirectory(home); Directory.CreateDirectory(other);
        try
        {
            void W(string p) => File.WriteAllText(p, "{}");
            W(Path.Combine(proj, "a.sim.json")); W(Path.Combine(proj, "sims", "b.sim.json")); W(Path.Combine(home, "c.sim.json"));
            W(Path.Combine(other, "d.sim.json")); W(Path.Combine(proj, "e.json")); W(Path.Combine(home, "f.txt"));
            var pol = new SimPathPolicy(proj, home);
            Assert(pol.Check(Path.Combine(proj, "a.sim.json")) == Path.Combine(proj, "a.sim.json"), "project file ok");
            Assert(pol.Check("a.sim.json") == Path.Combine(proj, "a.sim.json"), "relative to project ok");
            Assert(pol.Check(Path.Combine(proj, "sims", "b.sim.json")).EndsWith("b.sim.json"), "project subfolder ok");
            Assert(pol.Check(Path.Combine(home, "c.sim.json")).EndsWith("c.sim.json"), "absolute under home ok");
            Throws<InvalidDataException>(() => pol.Check(Path.Combine(other, "d.sim.json")), "outside refused");
            Throws<InvalidDataException>(() => pol.Check(Path.Combine(proj, "e.json")), "wrong extension refused");
            Throws<InvalidDataException>(() => pol.Check(Path.Combine(home, "f.txt")), "home non-.sim.json refused");
            Throws<InvalidDataException>(() => pol.Check("../other/d.sim.json"), "traversal refused");
            Throws<InvalidDataException>(() => pol.Check(Path.Combine(proj, "..", "other", "d.sim.json")), "absolute traversal refused");
            Throws<InvalidDataException>(() => pol.Check(Path.Combine(proj, "missing.sim.json")), "missing refused");
            Throws<InvalidDataException>(() => pol.Check(""), "empty refused");
            Throws<InvalidDataException>(() => pol.Check("/etc/passwd"), "system file refused");
            File.CreateSymbolicLink(Path.Combine(proj, "link.sim.json"), Path.Combine(other, "d.sim.json"));
            Throws<InvalidDataException>(() => pol.Check(Path.Combine(proj, "link.sim.json")), "file link out refused");
            Directory.CreateSymbolicLink(Path.Combine(proj, "lnkdir"), other);
            Throws<InvalidDataException>(() => pol.Check(Path.Combine(proj, "lnkdir", "d.sim.json")), "folder link out refused");
            // And through the host: /sim/load refuses before the loader is called.
            var host = NewSimHost();
            host.Sim.PathPolicy = pol;
            Throws<InvalidDataException>(() => host.Sim.Load(Path.Combine(other, "d.sim.json")), "host Load refuses outside path");
            Assert(host.Sim.State == SimState.Unloaded, "nothing loaded");
        }
        finally { try { Directory.Delete(root, true); } catch { } }
    }

    private static void TestSimFakeHookLoop()
    {
        // BENCH_R0: with B11:0/2 off, B12:0 = I:0.0 (LAD 3), and O:0/4 = B12:0/0 (LAD 2).
        // The hook drives I:0/0 = NOT physical O:0/4, so the input toggles every scan through real logic.
        var host = NewSimHost();
        var hook = new FakeHook { OnTick = c => c.Field.SetBit(0, 0, !c.Outputs.GetBit(0, 4)) };
        host.SetScanHook(hook);
        var seen = new List<bool>();
        for (int i = 0; i < 12; i++)
        {
            lock (host.Gate) { host.Engine.ScanOnce(); host.Sim.AfterScanUnderGate(); }
            seen.Add(host.Data.GetBit(0, BenchFiles.TypeO, 0, 4));
        }
        int toggles = seen.Zip(seen.Skip(1), (a, b) => a != b).Count(x => x);
        Assert(toggles >= 9, "O:0/4 should toggle about every scan, toggles=" + toggles + " [" + string.Join("", seen.Select(b => b ? '1' : '0')) + "]");
        // Program mode: terminals are dead, so the hook sees O:0/4 off and holds I:0/0 on (spring-return style).
        host.SetProcessorMode(EmulatorHost.FaceplateMode.RemoteProgram);
        for (int i = 0; i < 3; i++) { lock (host.Gate) { host.Engine.ScanOnce(); host.Sim.AfterScanUnderGate(); } }
        Assert(host.Io.Field.Get(0) == 0x0001, "Program: physical O:0/4 off, hook keeps I:0/0 on");
        Assert(hook.Modes[^1] == ProcessorMode.Program, "hook keeps running in Program mode");
        Assert(hook.Deltas.Count == 15, "hook called every iteration in every mode");
    }

    private static void TestSimEndpoints()
    {
        string root = Path.Combine(Path.GetTempPath(), "studio500-simhttp-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(root);
        try
        {
            string good = Path.Combine(root, "m.sim.json");
            File.WriteAllText(good, "{\"schema\":\"studio500.sim\",\"version\":1,\"processor\":\"1763-L16BWA\",\"ioConfig\":\"x\",\"devices\":[],\"rules\":[],\"faults\":[],\"scenarios\":[]}");
            string bad = Path.Combine(root, "bad.sim.json");
            File.WriteAllText(bad, "{\"schema\":\"studio500.sim\",\"version\":2,\"processor\":\"1766-L32BWAA\"}");
            using var host = NewSimHost();
            host.Sim.PathPolicy = new SimPathPolicy(root, null);
            host.Sim.Loader = new StubSimModelLoader(); // route test; the Studio500.Sim loader is covered in MachineSimIntegrationTests
            host.Start(IPAddress.Loopback, 0, 0, startScanner: false);
            using var http = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{host.Admin!.Port}/") };
            (int code, JsonElement json) Post(string path, string body)
            {
                var r = http.PostAsync(path, new StringContent(body, Encoding.UTF8, "application/json")).GetAwaiter().GetResult();
                var t = r.Content.ReadAsStringAsync().GetAwaiter().GetResult();
                return ((int)r.StatusCode, JsonDocument.Parse(t).RootElement.Clone());
            }
            JsonElement Status() => JsonDocument.Parse(http.GetStringAsync("sim/status").GetAwaiter().GetResult()).RootElement.Clone();
            Assert(Status().GetProperty("state").GetString() == "unloaded", "starts unloaded");
            Assert(Post("sim/load", "{\"path\":\"/etc/passwd\"}").code == 400, "outside path 400");
            var b = Post("sim/load", JsonSerializer.Serialize(new { path = bad }));
            Assert(b.code == 400 && b.json.GetProperty("errors").GetArrayLength() >= 2, "bad file: errors listed");
            Assert(Status().GetProperty("errors").GetArrayLength() >= 2, "errors in status");
            var l = Post("sim/load", JsonSerializer.Serialize(new { path = "m.sim.json" }));
            Assert(l.code == 200 && l.json.GetProperty("state").GetString() == "loaded", "load ok");
            var st = Status();
            Assert(st.GetProperty("file").GetString() == good && st.GetProperty("fieldActive").GetBoolean(), "status file + fieldActive");
            Assert(st.GetProperty("inputWords").GetInt32() == 6 && st.GetProperty("catalog").GetString() == "1763-L16BWA", "status layout");
            foreach (var k in new[] { "devices", "lastRule", "faults", "overruns", "nowMs", "errors" })
                Assert(st.TryGetProperty(k, out _), "status has " + k);
            Assert(Post("sim/step", "{\"scans\":4}").json.GetProperty("ticks").GetInt64() == 4, "step 4");
            Assert(Post("sim/run", "{}").json.GetProperty("state").GetString() == "running", "run");
            Assert(Post("scan", "{}").code == 200, "/scan with hook");
            Assert(Post("sim/step", "{}").code == 400, "step while running 400");
            Assert(Post("sim/pause", "{}").json.GetProperty("state").GetString() == "paused", "pause");
            Assert(Post("sim/step", "{\"scans\":0}").code == 400, "scans 0 refused");
            Assert(Post("sim/reset", "{}").json.GetProperty("ticks").GetInt64() == 0, "reset zeroes time");
            Assert(Post("force/input", "{\"word\":4,\"value\":1}").code == 400, "analog force refused over HTTP");
            Assert(Post("force/output", "{\"word\":0,\"bit\":3,\"value\":true}").code == 200, "output force over HTTP");
            Assert(Post("force/output/clear", "{}").code == 200, "output force clear");
            Assert(Post("sim/unload", "{}").json.GetProperty("state").GetString() == "unloaded", "unload");
            Assert(!host.Io.FieldActive, "unload returns to legacy inputs");
            Assert(Post("sim/run", "{}").code == 400, "run with nothing loaded 400");
        }
        finally { try { Directory.Delete(root, true); } catch { } }
    }

    private static void TestSimResetSemantics()
    {
        string root = Path.Combine(Path.GetTempPath(), "studio500-simreset-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(root);
        try
        {
            File.WriteAllText(Path.Combine(root, "r.sim.json"), "{}");
            var model = new InitialStateModel();
            var host = NewSimHost();
            host.Sim.PathPolicy = new SimPathPolicy(root, null);
            host.Sim.Loader = new FixedLoader(model);
            host.Sim.Load("r.sim.json");
            Assert(model.Resets == 1 && host.Io.Field.Get(0) == 0x0080, "load applies the initial state (I:0/7)");
            host.Sim.Run();
            host.Io.Field.SetWord(0, 0x0003, 0x03FF); // devices moved: I:0/7 off, I:0/0-1 on
            host.Io.Field.SetWord(4, 700, 0xFFFF);
            host.Reset(); // emulator /reset: field wiring stays
            Assert(host.Io.Field.Get(0) == 0x0003 && host.Io.Field.Get(4) == 700, "emulator /reset keeps the field image");
            host.Engine.ScanOnce();
            Assert(I(host, 0) == 0x0003 && I(host, 4) == 700, "I: follows the field after /reset");
            host.Sim.Reset();
            Assert(model.Resets == 2 && host.Io.Field.Get(0) == 0x0080 && host.Io.Field.Get(4) == 0, "/sim/reset clears the field and reapplies initial states");
            Assert(host.Sim.State == SimState.Running, "/sim/reset keeps run state");
            var st = host.Sim.StatusJson();
            Assert(st.Contains("\"sel1\"", StringComparison.Ordinal), "device states in status");
        }
        finally { try { Directory.Delete(root, true); } catch { } }
    }

    private static void TestSimSurvivesDownloadAndOnlineEdit()
    {
        var r4 = R4Upload();
        var (h, dl) = NewDownloadHost(r4);
        using var _ = h;
        var hook = new FakeHook();
        h.SetScanHook(hook);
        h.Io.Field.SetWord(0, 0x0021, 0x03FF);
        h.Io.SetInputForce(0, 0x0004, 0x0004);
        h.Io.SetOutputForce(0, 0x0001, 0x0001);
        var engineBefore = h.Engine;
        byte sts = SendImageTo52(h, R4WithAddedRung(r4));
        Assert(sts == 0, "download committed: " + string.Join(" | ", dl.Log.TakeLast(3)));
        Assert(!ReferenceEquals(engineBefore, h.Engine), "download replaced the engine");
        Assert(ReferenceEquals(h.Engine.Io, h.Io), "new engine shares the host field image");
        Assert(h.Sim.State == SimState.Running && h.Sim.HookAttached, "sim still running after download");
        Assert(h.Io.Field.Get(0) == 0x0021, "field image survives download");
        Assert(h.Io.InputForceMask(0) == 0x0004 && h.Io.OutputForceMask(0) == 0x0001, "forces survive download");
        // Program mode during download: the hook still runs, terminals dead.
        lock (h.Gate) h.Sim.AfterScanUnderGate();
        Assert(hook.Modes[^1] == ProcessorMode.Program, "hook ran in Program mode during download");
        FinishAndRun(h);
        lock (h.Gate) { h.Engine.ScanOnce(); h.Sim.AfterScanUnderGate(); }
        Assert(I(h, 0) == 0x0025, "after download + Run: I = field | force, got 0x" + I(h, 0).ToString("X4"));
        // Online edit burst in Remote Run.
        Assert(A9(h, EdOpen)[1] == 0 && A9(h, EdInsert)[1] == 0 && A9(h, EdClose)[1] == 0, "online edit accept");
        lock (h.Gate) { h.Engine.ScanOnce(); h.Sim.AfterScanUnderGate(); }
        Assert(h.Sim.State == SimState.Running && h.Io.Field.Get(0) == 0x0021 && I(h, 0) == 0x0025, "sim and field survive online edit");
    }

    private static void TestSimTickNoAlloc()
    {
        var host = NewSimHost();
        var hook = new NoAllocHook { Ring = host.Sim.Events };
        host.SetScanHook(hook);
        for (int i = 0; i < 50; i++) { host.Sim.AfterScanUnderGate(); host.Sim.Events.TryRead(out _); } // warm up / JIT
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 2000; i++)
        {
            host.Sim.AfterScanUnderGate();
            host.Sim.Events.TryRead(out _);
        }
        long bytes = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert(bytes == 0, "tick path allocated " + bytes + " bytes over 2000 ticks");
    }
}
