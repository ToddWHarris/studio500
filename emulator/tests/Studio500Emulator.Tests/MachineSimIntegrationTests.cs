using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using Studio500.Sim.Ml1100Host;
using Studio500Emulator;
using Studio500Emulator.MachineSim;

namespace Studio500Emulator.Tests;

// Integration pass (11/24 9:32 AM): the suite's Studio500.Sim loader as the default, /sim/device and /sim/fault,
// SimRuntime.Model, per-word force clear, expansion slot mapping from SLOTS.SLC.
public static partial class Program
{
    private static void RunMachineSimIntegrationTests()
    {
        Run("Sim: default loader is Studio500.Sim; Model exposes the loaded StudioSimHook", TestStudioDefaultLoaderAndModel);
        Run("Sim: /sim/device and /sim/fault pass through to the model under Gate, refused with no sim", TestSimControlEndpoints);
        Run("Force: per-word /force/input/clear and /force/output/clear", TestForceClearPerWord);
        Run("IoLayout: module word defaults from SLOTS.SLC SCAN_IN/SCAN_OUT", TestKnownModuleDefaults);
        Run("Expansion: each slot is its own I:/O: data area; ladder, PCCC and the field image agree", TestExpansionSlotMapping);
        Run("Expansion: no expansion configured = legacy I1/O0 addressing unchanged", TestNoExpansionLegacyAddressing);
        Run("Sim: unload and a load over a loaded sim Dispose the old model", TestSimDisposeOnUnload);
        RunG123Tests();
        RunKnownModules14Tests();
    }

    internal const string StudioGoodSim = """
    {"schema":"studio500.sim","version":1,"processor":"1763-L16BWA",
     "devices":[
       {"type":"cylinder","id":"cyl1","name":"Clamp","solenoid":"single","extendOutput":"O:0/2",
        "extendedSensor":"I:0/5","retractedSensor":"I:0/4","extendMs":400,"retractMs":350,"initial":"retracted"},
       {"type":"pushbutton","id":"pb1","name":"Start","input":"I:0/0","kind":"maintained"},
       {"type":"selector","id":"sel1","name":"Mode","initial":"Manual",
        "positions":[{"name":"Manual","inputs":{"I:0/1":false}},{"name":"Auto","inputs":{"I:0/1":true}}]},
       {"type":"conveyor","id":"cv1","name":"Infeed","runOutput":"O:0/3","partPresentInput":"I:0/2","travelMs":200},
       {"type":"analog","id":"ai1","name":"Level","input":"I:0.4","mode":"constant","value":512}],
     "faults":[{"id":"f1","name":"Clamp extended stuck off","enabled":false,"mode":"stuckOff","target":"I:0/5"}]}
    """;

    private static void SimScan(EmulatorHost h, ManualClock clock, int n = 1)
    {
        for (int i = 0; i < n; i++)
        {
            clock.Advance(TimeSpan.FromMilliseconds(2));
            lock (h.Gate) { h.Engine.ScanOnce(); h.Sim.AfterScanUnderGate(); }
        }
        h.Sim.Drain();
    }

    private static void TestStudioDefaultLoaderAndModel()
    {
        string root = Path.Combine(Path.GetTempPath(), "studio500-simrun-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(root);
        try
        {
            using var host = EmulatorHost.FromSlc(SlcPath(), new ManualClock());
            Assert(host.Sim.Loader is StudioSimModelLoader, "default loader is StudioSimModelLoader");
            Assert(host.Sim.Model is null, "Model null when unloaded");
            host.Sim.PathPolicy = new SimPathPolicy(root, null);
            File.WriteAllText(Path.Combine(root, "g.sim.json"), StudioGoodSim);
            host.Sim.Load("g.sim.json");
            Assert(host.Sim.State == SimState.Loaded, "Studio500.Sim file loads: " + string.Join(" | ", host.Sim.Errors));
            Assert(host.Sim.Model is StudioSimHook, "Model is the StudioSimHook");
            Assert(((StudioSimHook)host.Sim.Model!).Model.DeviceStateName(0) == "Retracted", "model readable without reflection");
            File.WriteAllText(Path.Combine(root, "b.sim.json"), "{\"schema\":\"studio500.sim\",\"version\":1,\"processor\":\"1766-L32BWAA\"}");
            host.Sim.Load("b.sim.json");
            Assert(host.Sim.State == SimState.Loaded && host.Sim.Errors.Count > 0 && host.Sim.Model is StudioSimHook, "1766 file refused; the loaded sim is left as it was (spec section 6)");
            host.Sim.Unload();
            Assert(host.Sim.Model is null, "Model null after unload");
            host.Sim.Load("b.sim.json");
            Assert(host.Sim.State == SimState.Unloaded && host.Sim.Errors.Count > 0, "1766 file refused from unloaded");
        }
        finally { try { Directory.Delete(root, true); } catch { } }
    }

    private static void TestSimControlEndpoints()
    {
        string root = Path.Combine(Path.GetTempPath(), "studio500-simctl-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(root);
        try
        {
            var clock = new ManualClock();
            using var host = EmulatorHost.FromSlc(SlcPath(), clock);
            host.Sim.PathPolicy = new SimPathPolicy(root, null);
            File.WriteAllText(Path.Combine(root, "g.sim.json"), StudioGoodSim);
            host.Start(IPAddress.Loopback, 0, 0, startScanner: false);
            using var http = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{host.Admin!.Port}/") };
            (int code, string text) Post(string path, string body)
            {
                var r = http.PostAsync(path, new StringContent(body, Encoding.UTF8, "application/json")).GetAwaiter().GetResult();
                return ((int)r.StatusCode, r.Content.ReadAsStringAsync().GetAwaiter().GetResult());
            }
            var none = Post("sim/device/pb1", "{\"press\":true}");
            Assert(none.code == 400 && none.text.Contains("no sim loaded"), "device control refused with no sim: " + none.text);
            Assert(Post("sim/fault/f1", "{\"toggle\":true}").code == 400, "fault control refused with no sim");
            Assert(Post("sim/load", "{\"path\":\"g.sim.json\"}").code == 200, "load");
            Assert(Post("sim/run", "{}").code == 200, "run");
            SimScan(host, clock, 2);
            var f = host.Io.Field;
            Assert((f.Get(0) & 0x0001) == 0 && (f.Get(0) & 0x0002) == 0 && (f.Get(0) & 0x0004) == 0, $"initial field 0x{f.Get(0):X4}");

            var p = Post("sim/device/pb1", "{\"press\":true}");
            Assert(p.code == 200 && p.text.Contains("\"action\":\"press\""), "press: " + p.text);
            SimScan(host, clock, 2);
            Assert((f.Get(0) & 0x0001) != 0, "maintained pushbutton press sets I:0/0 in the field image");
            Assert(Post("sim/device/pb1", "{\"pressed\":false}").code == 200, "pressed=false");
            SimScan(host, clock, 2);
            Assert((f.Get(0) & 0x0001) == 0, "pressed=false clears I:0/0");

            Assert(Post("sim/device/sel1", "{\"select\":\"Auto\"}").code == 200, "select Auto");
            SimScan(host, clock, 2);
            Assert((f.Get(0) & 0x0002) != 0, "selector Auto sets I:0/1");
            Assert(Post("sim/device/sel1", "{\"select\":\"Nope\"}").code == 400, "unknown position 400");

            Assert(Post("sim/device/cv1", "{\"part\":\"place\"}").code == 200, "place part");
            SimScan(host, clock, 2);
            Assert((f.Get(0) & 0x0004) == 0, "placed part is not at the end yet");
            lock (host.Gate) host.Data.SetWord(2, BenchFiles.TypeS, 1, 0, BenchFiles.RemoteRunS21);
            Assert(Post("force/output", "{\"word\":0,\"bit\":3,\"value\":true}").code == 200, "conveyor run terminal O:0/3 forced on");
            SimScan(host, clock, 110); // travelMs 200 at 2 ms per scan
            Assert((f.Get(0) & 0x0004) != 0, "part reaches the end: I:0/2 (part present) on");
            Assert(Post("force/output/clear", "{\"word\":0}").code == 200, "clear O:0 force");
            lock (host.Gate) host.Data.SetWord(2, BenchFiles.TypeS, 1, 0, 0x0021);
            Assert(Post("sim/device/cv1", "{\"part\":\"remove\"}").code == 200, "remove part");
            SimScan(host, clock, 2);
            Assert((f.Get(0) & 0x0004) == 0, "removed part clears I:0/2");

            Assert(Post("sim/device/ai1", "{\"analog\":700}").code == 200, "set analog");
            SimScan(host, clock, 2);
            Assert(f.Get(4) == 700 && host.Data.GetWord(1, BenchFiles.TypeI, 0, 4) == 700, $"analog I:0.4 = 700 (field {f.Get(4)})");

            var ft = Post("sim/fault/f1", "{\"toggle\":true}");
            Assert(ft.code == 200 && ft.text.Contains("enable"), "fault toggle on: " + ft.text);
            Assert(((StudioSimHook)host.Sim.Model!).Model.FaultEnabled("f1"), "fault enabled in the model");
            Assert(Post("sim/fault/f1", "{\"enabled\":false}").code == 200 && !((StudioSimHook)host.Sim.Model!).Model.FaultEnabled("f1"), "fault disabled");

            Assert(Post("sim/device/nope", "{\"press\":true}").code == 400, "unknown device 400");
            Assert(Post("sim/device/cyl1", "{\"press\":true}").code == 400, "press on a cylinder 400");
            Assert(Post("sim/device/pb1", "{\"bogus\":1}").code == 400, "bad body 400");
            Assert(Post("sim/fault/nope", "{\"enabled\":true}").code == 400, "unknown fault 400");
            Assert(Post("sim/unload", "{}").code == 200, "unload");
            Assert(Post("sim/device/pb1", "{\"press\":true}").code == 400, "refused after unload");
        }
        finally { try { Directory.Delete(root, true); } catch { } }
    }

    private static IoLayout SlotsLayout() => IoLayout.FromJson("""
        {"catalog":"1763-L16BWA","modules":[
          {"slot":1,"catalog":"1762-IQ16"},{"slot":2,"catalog":"1762-OB16"},
          {"slot":3,"catalog":"1762-IT4"},{"slot":4,"catalog":"1762-OF4"}]}
        """);

    private static void TestForceClearPerWord()
    {
        using var host = EmulatorHost.FromSlc(SlcPath(), new ManualClock(), SlotsLayout());
        int iq16 = host.Io.Layout.InputIndex(1, 0), ob16 = host.Io.Layout.OutputIndex(2, 0);
        host.ForceInput("{\"word\":0,\"value\":3,\"mask\":3}");
        host.ForceInput($"{{\"word\":{iq16},\"value\":255,\"mask\":255}}");
        Assert(host.Io.InputForceMask(0) == 3 && host.Io.InputForceMask(iq16) == 255, "two input words forced");
        host.ClearForce("{\"word\":0,\"bit\":0}");
        Assert(host.Io.InputForceMask(0) == 2 && host.Io.InputForceMask(iq16) == 255, "bit clear on word 0 only");
        host.ClearForce($"{{\"word\":{iq16}}}");
        Assert(host.Io.InputForceMask(iq16) == 0 && host.Io.InputForceMask(0) == 2, "word clear leaves the other word");
        host.ClearForce("{\"word\":0}");
        Assert(host.Engine.ForcedI0 is null, "word 0 fully cleared = legacy ForcedI0 null");
        host.ForceInput("{\"word\":0,\"value\":1,\"mask\":1}");
        Assert(host.ClearForce("{}") == "{\"ok\":true,\"cleared\":true}" && !host.Io.AnyInputForce, "{} clears all (old response)");
        Throws<InvalidDataException>(() => host.ClearForce("{\"word\":99}"), "missing word refused");

        host.ForceOutput("{\"word\":0,\"bit\":3,\"value\":true}");
        host.ForceOutput($"{{\"word\":{ob16},\"bit\":5,\"value\":true}}");
        host.ClearOutputForce("{\"word\":0}");
        Assert(host.Io.OutputForceMask(0) == 0 && host.Io.OutputForceMask(ob16) == 0x20, "output word clear leaves the other word");
        host.ClearOutputForce("");
        Assert(!host.Io.AnyOutputForce, "empty body clears all output forces");
    }

    private static void TestKnownModuleDefaults()
    {
        var l = SlotsLayout();
        // SLOTS.SLC lines 5-11: base 6/4, IQ16 1/0, OB16 0/1, IT4 6/0, OF4 2/4.
        Assert(l.Inputs.Length == 6 + 1 + 0 + 6 + 2 && l.Outputs.Length == 4 + 0 + 1 + 0 + 4, $"counts {l.Inputs.Length}/{l.Outputs.Length}");
        Assert(l.InputMap[6] == (1, 0) && l.InputMap[7] == (3, 0) && l.InputMap[13] == (4, 0), "input map skips OB16");
        Assert(l.OutputMap[4] == (2, 0) && l.OutputMap[5] == (4, 0), "output map skips IQ16 and IT4");
        Assert(l.Inputs[6].Kind == IoWordKind.Discrete && l.Outputs[4].Kind == IoWordKind.Discrete, "IQ16 / OB16 discrete");
        Assert(l.Inputs[7].Kind == IoWordKind.Analog && l.Inputs[11].Kind == IoWordKind.Reserved, "IT4 ch0 analog, word 4 status");
        for (int w = 7; w <= 10; w++)
            Assert(l.Inputs[w].Kind == IoWordKind.Analog && l.Inputs[w].RawMin == 0 && l.Inputs[w].RawMax == 0 && !l.Inputs[w].RangeKnown, $"IT4 word {w - 7}: range unknown (0/0), set by config word (1762-UM002A Table 3.1)");
        Assert(l.Inputs[4].RangeKnown && l.Outputs[5].RangeKnown, "embedded AI and OF4 ranges known");
        Assert(l.Inputs[13].Kind == IoWordKind.Reserved && l.Outputs[5].Kind == IoWordKind.Analog && l.Outputs[5].RawMax == 32760, "OF4 status in, 0..32760 out");
        Throws<InvalidDataException>(() => IoLayout.FromJson("{\"catalog\":\"1763-L16BWA\",\"modules\":[{\"slot\":1,\"catalog\":\"1762-XX99\"}]}"), "unknown catalog without words refused (1762-XX99; IF2OF2 is known since the 11/24 11:09 pass)");
        var given = IoLayout.FromJson("{\"catalog\":\"1763-L16BWA\",\"modules\":[{\"slot\":1,\"catalog\":\"1762-IQ8\",\"inputs\":[{\"kind\":\"discrete\",\"mask\":255}],\"outputs\":[]}]}");
        Assert(given.Inputs.Length == 7 && given.Outputs.Length == 4, "explicit words still accepted");
    }

    private static void TestExpansionSlotMapping()
    {
        using var host = EmulatorHost.FromSlc(SlcPath(), new ManualClock(), SlotsLayout());
        var d = host.Data;
        Assert(d.IoSlotWords(BenchFiles.TypeI, 1) == 1 && d.IoSlotWords(BenchFiles.TypeO, 1) == 0, "IQ16: I:1 1 word, no O:1");
        Assert(d.IoSlotWords(BenchFiles.TypeI, 2) == 0 && d.IoSlotWords(BenchFiles.TypeO, 2) == 1, "OB16: O:2 1 word, no I:2");
        Assert(d.IoSlotWords(BenchFiles.TypeI, 3) == 6 && d.IoSlotWords(BenchFiles.TypeI, 4) == 2 && d.IoSlotWords(BenchFiles.TypeO, 4) == 4, "IT4 / OF4 words");

        // Ladder operand form: I:1/3 and I:3.2 parse to element = slot, word = sub (Studio500.Ladder SlcFormat).
        var a = Studio500.Ladder.SlcFormat.ParseOperand("I:1/3");
        Assert(a.FileNumber == 1 && a.Element == 1 && a.Word == 0 && a.Bit == 3, $"I:1/3 -> {a}");
        var b = Studio500.Ladder.SlcFormat.ParseOperand("I:3.2");
        Assert(b.Element == 3 && b.Word == 2, $"I:3.2 -> {b}");
        var o = Studio500.Ladder.SlcFormat.ParseOperand("O:2.0/5");
        Assert(o.FileNumber == 0 && o.Element == 2 && o.Word == 0 && o.Bit == 5, $"O:2.0/5 -> {o}");

        // Field image -> input scan -> slot data, read the way the ladder (GetWord) and PCCC (TryRead) read it.
        host.Io.FieldActive = true;
        int iq = host.Io.Layout.InputIndex(1, 0), it2 = host.Io.Layout.InputIndex(3, 2);
        host.Io.Field.SetWord(iq, 0x0008, 0xFFFF);
        host.Io.Field.SetWord(it2, 1234, 0xFFFF);
        host.Io.Field.SetWord(0, 0x0001, 0x03FF);
        lock (host.Gate) host.Io.ApplyInputScan(d);
        Assert(d.GetBit(1, BenchFiles.TypeI, 1, 3), "ladder view I:1/3 on");
        Assert(d.GetWord(1, BenchFiles.TypeI, 3, 2) == 1234, "ladder view I:3.2 = 1234");
        Assert(d.GetWord(1, BenchFiles.TypeI, 0, 0) == 0x0001 && d.GetWord(1, BenchFiles.TypeI, 0, 1) == 0, "slot 0 untouched by slot data (I:0.1 still reserved 0)");
        Span<byte> buf = stackalloc byte[4];
        Assert(d.TryRead(1, BenchFiles.TypeI, 1, 0, 2, buf) && buf[0] == 0x08, "PCCC read I:1.0 (element 1, sub 0)");
        Assert(d.TryRead(1, BenchFiles.TypeI, 3, 2, 2, buf) && (buf[0] | buf[1] << 8) == 1234, "PCCC read I:3.2");
        Assert(!d.TryRead(1, BenchFiles.TypeI, 2, 0, 2, buf), "PCCC read I:2.0 refused (OB16 has no inputs)");
        Assert(!d.TryRead(0, BenchFiles.TypeO, 1, 0, 2, buf), "PCCC read O:1.0 refused (IQ16 has no outputs)");
        Assert(!d.TryRead(1, BenchFiles.TypeI, 1, 1, 2, buf), "PCCC read past I:1 refused");

        // PCCC write O:2.0 -> physical outputs flat index of slot 2 in Run.
        Assert(d.TryWrite(0, BenchFiles.TypeO, 2, 0, new byte[] { 0x20, 0x00 }), "PCCC write O:2.0");
        Assert(d.TryMaskedWrite(0, BenchFiles.TypeO, 4, 1, new byte[] { 0xFF, 0xFF }, new byte[] { 0x10, 0x27 }), "PCCC masked write O:4.1 = 10000");
        lock (host.Gate) d.SetWord(2, BenchFiles.TypeS, 1, 0, BenchFiles.RemoteRunS21);
        var phys = new PhysicalOutputs(() => host.Data, host.Io);
        int ob = host.Io.Layout.OutputIndex(2, 0), of1 = host.Io.Layout.OutputIndex(4, 1);
        Assert(phys.Get(ob) == 0x20 && phys.GetBit(ob, 5), "terminal O:2/5 on in Run");
        Assert(phys.Get(of1) == 10000, $"OF4 ch1 terminal word {phys.Get(of1)}");

        // Emulator /reset zeroes slot data like the I1 / O0 files.
        host.Reset();
        Assert(d.GetWord(0, BenchFiles.TypeO, 2, 0) == 0, "reset clears O:2.0");
    }

    private static void TestNoExpansionLegacyAddressing()
    {
        using var host = EmulatorHost.FromSlc(SlcPath(), new ManualClock());
        var d = host.Data;
        d.SetWord(1, BenchFiles.TypeI, 0, 4, 321);
        Span<byte> buf = stackalloc byte[2];
        // Before this pass, element was a word offset in I1 for every element; with no expansion configured that is unchanged.
        Assert(d.TryRead(1, BenchFiles.TypeI, 4, 0, 2, buf) && (buf[0] | buf[1] << 8) == 321, "legacy: element 4 = word 4 of I1");
        Assert(d.IoSlotWords(BenchFiles.TypeI, 1) == 0, "no slot storage");
    }

    private sealed class DisposableModel : ISimModel, IDisposable
    {
        public int Disposed;
        public void AfterScan(in ScanHookContext ctx) { }
        public void Reset(IFieldInputs field) { }
        public SimModelStatus GetStatus() => new(Array.Empty<SimDeviceState>(), Array.Empty<SimFaultState>());
        public string Describe(in SimEvent e) => "";
        public void Dispose() => Disposed++;
    }

    private sealed class QueueLoader : ISimModelLoader
    {
        public readonly Queue<ISimModel> Models = new();
        public SimLoadResult Load(SimLoadContext ctx) => SimLoadResult.Ok(Models.Dequeue());
    }

    private static void TestSimDisposeOnUnload()
    {
        string root = Path.Combine(Path.GetTempPath(), "studio500-simdisp-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(root);
        try
        {
            File.WriteAllText(Path.Combine(root, "d.sim.json"), "{}");
            using var host = EmulatorHost.FromSlc(SlcPath(), new ManualClock());
            host.Sim.PathPolicy = new SimPathPolicy(root, null);
            var a = new DisposableModel(); var b = new DisposableModel();
            var q = new QueueLoader(); q.Models.Enqueue(a); q.Models.Enqueue(b);
            host.Sim.Loader = q;
            host.Sim.Load("d.sim.json");
            Assert(a.Disposed == 0, "loaded model not disposed");
            host.Sim.Load("d.sim.json");
            Assert(a.Disposed == 1 && b.Disposed == 0, "load over a loaded sim disposes the old model once");
            host.Sim.Unload();
            Assert(b.Disposed == 1 && host.Sim.Model is null, "unload disposes the model");
            host.Sim.Unload();
            Assert(a.Disposed == 1 && b.Disposed == 1, "second unload disposes nothing");
        }
        finally { try { Directory.Delete(root, true); } catch { } }
    }
}
