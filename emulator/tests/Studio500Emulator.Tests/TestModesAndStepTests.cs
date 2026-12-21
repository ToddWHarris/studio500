using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using Studio500.Ladder;
using Studio500Emulator;
using Studio500Emulator.MachineSim;

namespace Studio500Emulator.Tests;

/// <summary>
/// Remote Test Continuous / Remote Test Single Scan (PLC modes) and Studio 500 step-through (admin API only).
/// Sources cited in ProcessorModes.cs, ScanDebug.cs, PhysicalOutputs.cs, and DownloadController.Mode.
/// </summary>
public static partial class Program
{
    private static void RunTestModeAndStepTests()
    {
        Run("Test modes: faceplate sets S:1 7/8, continuous vs single-scan RunEnabled, physical outputs off, O: updates", TestFaceplateTestModes);
        Run("Test modes: 0F 80 07/08 accepted in Remote, 09 refused STS 0x10, 07 refused in local Run", TestDfiChangeMode);
        Run("Test modes: Go Single Scan runs one cycle in mode 8 and refuses in Remote Run", TestGoSingleScan);
        Run("Step-through debug: step-rung, instruction true/false and holding, step-scan, run-to-end-of-file", TestStepRungAndScan);
        Run("Step-through debug: rung and data breakpoints; timer freeze default vs run", TestBreakpointsAndTimerFreeze);
        Run("Step-through debug: admin /mode and /debug/* on loopback", TestDebugAdminApi);
        Run("Step-through debug: step-through BENCH_R0 (1100) into LAD 3", TestStepThroughBenchR0Lad3);
        Run("Step-through debug: step-rung through a JSR walks every rung of the subroutine once, returns, and ends the scan (no restart of the sub from rung 0)", TestStepRungThroughJsr);
        Run("Step-through debug: run-to-breakpoint, set/clear breakpoint list, /sim/status currentFile currentRung breakpointHit", TestRunToBreakpointAndStatus);
        Run("HMI simulation: whitelist, refused writes, TryMaskedWrite/TryWrite under Gate, sim-file hmiWhitelist key", TestHmiSimulationWrites);
    }

    private static Operand Op(string text) => SlcFormat.ParseOperand(text);
    private static Instruction Ins(string m, params string[] ops) => new(m, ops.Select(Op));
    private static Rung Rg(int n, params LadderElement[] els) => new(n, els);
    private static ProgramFile Lad(int n, params Rung[] rungs) => new(n, "LAD " + n, rungs);

    private static LadderProgram MiniProgram(ProgramFile[] files)
        => new("test", "ML1100", files, new Dictionary<string, DataFile>());

    private static EmulatorHost MiniHost(TimeProvider? clock, params ProgramFile[] files)
    {
        var d = new DataTableImage();
        d.EnsureSize(3, BenchFiles.TypeB, 200);
        d.EnsureSize(7, BenchFiles.TypeN, 40);
        d.EnsureSize(4, BenchFiles.TypeT, 30);
        var h = new EmulatorHost(MiniProgram(files), d, clock ?? new ManualClock());
        h.SetProcessorMode(EmulatorHost.FaceplateMode.RemoteRun);
        return h;
    }

    private static int Low(EmulatorHost h) => h.Data.GetWord(2, BenchFiles.TypeS, 1, 0) & 0x1F;
    private static bool BitB(EmulatorHost h, int elem, int bit) => h.Data.GetBit(3, BenchFiles.TypeB, elem, bit);
    private static void SetB(EmulatorHost h, int elem, int bit, bool v) => h.Data.SetBit(3, BenchFiles.TypeB, elem, bit, v);

    private static void TestFaceplateTestModes()
    {
        var h = MiniHost(new ManualClock(),
            Lad(2,
                Rg(0, Ins("XIC", "B3:0/0"), Ins("OTE", "O:0/0")),
                Rg(1, Ins("END"))));
        SetB(h, 0, 0, true);
        h.SetProcessorMode(EmulatorHost.FaceplateMode.TestContinuous);
        Assert(Low(h) == ProcessorModes.RemoteTestContinuous, "S:1 low bits 7");
        Assert(EmulatorHost.ModeName((ushort)(h.Data.GetWord(2, BenchFiles.TypeS, 1, 0))).StartsWith("Remote Test Continuous", StringComparison.Ordinal), "mode name");
        Assert(h.Engine.RunEnabled, "Test Continuous free-runs");
        h.Engine.ScanOnce();
        Assert(h.Data.GetBit(0, BenchFiles.TypeO, 0, 0), "O:0/0 set in Test Continuous");
        Assert(h.Sim.Outputs.GetBit(0, 0) == false, "physical O:0/0 off in Test Continuous");
        Assert(h.Engine.ScanCount == 1, "scanned once");

        h.SetProcessorMode(EmulatorHost.FaceplateMode.TestSingleScan);
        Assert(Low(h) == ProcessorModes.RemoteTestSingleScan, "S:1 low bits 8");
        Assert(EmulatorHost.ModeName(h.Data.GetWord(2, BenchFiles.TypeS, 1, 0)).StartsWith("Remote Test Single Scan", StringComparison.Ordinal), "single scan name");
        Assert(!h.Engine.RunEnabled, "Test Single Scan does not free-run");
        long before = h.Engine.ScanCount;
        h.Engine.ScanOnce();
        Assert(h.Engine.ScanCount == before, "ScanOnce is a no-op in mode 8 without Go Single Scan");
        Assert(h.Sim.Outputs.Get(0) == 0, "physical outputs off in Test Single Scan");
    }

    private static void TestDfiChangeMode()
    {
        var (h, _) = NewDownloadHost(R4Upload());
        using (h)
        {
            Assert(Pccc(h, 0x80, 0x01)[1] == 0, "to Remote Program");
            var r7 = Pccc(h, 0x80, 0x07);
            Assert(r7[1] == 0, "0x80 07 STS 0, got 0x" + r7[1].ToString("X2"));
            Assert(Low(h) == 7 && h.Engine.RunEnabled, "Remote Test Continuous after 0x80 07");
            var r8 = Pccc(h, 0x80, 0x08);
            Assert(r8[1] == 0, "0x80 08 STS 0");
            Assert(Low(h) == 8 && !h.Engine.RunEnabled, "Remote Test Single Scan after 0x80 08");
            var r9 = Pccc(h, 0x80, 0x09);
            Assert(r9[1] == 0x10, "0x80 09 refused STS 0x10 (UNKNOWN code; conservative)");
            Assert(Low(h) == 8, "mode 8 unchanged after refused 09");
            h.SetProcessorMode(EmulatorHost.FaceplateMode.Run);
            Assert(Low(h) == ProcessorModes.Run, "local Run 0x1E");
            var r7b = Pccc(h, 0x80, 0x07);
            Assert(r7b[1] == 0x10, "0x80 07 refused in local Run");
            Assert(Low(h) == ProcessorModes.Run, "still local Run");
        }
    }

    private static void TestGoSingleScan()
    {
        var h = MiniHost(new ManualClock(),
            Lad(2, Rg(0, Ins("XIC", "B3:0/0"), Ins("OTE", "B3:0/1")), Rg(1, Ins("END"))));
        SetB(h, 0, 0, true);
        h.SetProcessorMode(EmulatorHost.FaceplateMode.RemoteRun);
        var bad = h.DebugGoSingleScan();
        Assert(bad.Contains("\"ok\":false", StringComparison.Ordinal), "Go Single Scan refused in Remote Run");
        h.SetProcessorMode(EmulatorHost.FaceplateMode.TestSingleScan);
        var ok = JsonDocument.Parse(h.DebugGoSingleScan()).RootElement;
        Assert(ok.GetProperty("ok").GetBoolean(), "Go Single Scan in mode 8");
        Assert(BitB(h, 0, 1), "OTE ran during the single scan");
        Assert(ok.GetProperty("paused").GetBoolean(), "paused after the single scan");
        Assert(h.Engine.ScanCount == 1, "exactly one scan");
        h.Engine.ScanOnce();
        Assert(h.Engine.ScanCount == 1, "no free-run after Go Single Scan");
    }

    private static void TestStepRungAndScan()
    {
        var h = MiniHost(new ManualClock(),
            Lad(2,
                Rg(0, Ins("XIC", "B3:0/0"), Ins("OTE", "B3:0/1")),
                Rg(1, Ins("XIC", "B3:0/1"), Ins("OTE", "B3:0/2")),
                Rg(2, Ins("OTE", "B3:0/3")),
                Rg(3, Ins("END"))));

        // Holding: B3:0/0 is false, first contact drops the rung.
        var s0 = JsonDocument.Parse(h.DebugStepRung()).RootElement;
        Assert(s0.GetProperty("paused").GetBoolean(), "paused after step-rung");
        Assert(s0.GetProperty("studioAddition").GetBoolean(), "labeled Studio 500 addition");
        var last = s0.GetProperty("lastRung");
        Assert(last.GetProperty("file").GetInt32() == 2 && last.GetProperty("rung").GetInt32() == 0, "last rung 2:0");
        var xic = last.GetProperty("instructions")[0];
        Assert(xic.GetProperty("mnemonic").GetString() == "XIC" && xic.GetProperty("incoming").GetBoolean() && !xic.GetProperty("outgoing").GetBoolean(), "XIC holding");
        Assert(xic.GetProperty("holding").GetBoolean(), "holding flag");
        Assert(!BitB(h, 0, 1), "OTE stayed false");

        SetB(h, 0, 0, true);
        h.DebugStepRung(); // still on the way to 2:1? After first step, position is before 2:1. Step executes 2:1 with B3:0/1 still false.
        // Reset to a clean scan and step 2:0 with the bit on.
        h.Engine.Debug.Resume();
        h.Engine.Debug.ResetExecution("test");
        var s1 = JsonDocument.Parse(h.DebugStepRung()).RootElement;
        Assert(s1.GetProperty("lastRung").GetProperty("rung").GetInt32() == 0, "stepped 2:0 again");
        Assert(BitB(h, 0, 1), "OTE B3:0/1 true");
        var s2 = JsonDocument.Parse(h.DebugStepRung()).RootElement;
        Assert(s2.GetProperty("lastRung").GetProperty("rung").GetInt32() == 1, "stepped 2:1");
        Assert(BitB(h, 0, 2), "OTE B3:0/2 true");

        // Run to end of file 2 from mid-file: executes 2:2 and END, then pauses.
        var eof = JsonDocument.Parse(h.DebugRunToEndOfFile("{\"file\":2}")).RootElement;
        Assert(BitB(h, 0, 3), "2:2 OTE ran");
        Assert(eof.GetProperty("paused").GetBoolean(), "paused at end of file");
        Assert(eof.GetProperty("lastStopReason").GetString()!.Contains("run-to-end-of-file", StringComparison.Ordinal)
            || eof.GetProperty("midScan").GetBoolean() == false, "stop reason or scan complete");

        // Fresh host: step-scan runs the whole file once.
        var h2 = MiniHost(new ManualClock(),
            Lad(2, Rg(0, Ins("OTE", "B3:1/0")), Rg(1, Ins("END"))));
        var sc = JsonDocument.Parse(h2.DebugStepScan()).RootElement;
        Assert(BitB(h2, 1, 0), "step-scan executed the file");
        Assert(h2.Engine.ScanCount == 1, "one scan");
        Assert(sc.GetProperty("paused").GetBoolean(), "paused after step-scan");
        h2.Engine.ScanOnce();
        Assert(h2.Engine.ScanCount == 1, "stays paused");
    }

    private static void TestBreakpointsAndTimerFreeze()
    {
        var clock = new ManualClock();
        var ton = new Instruction("TON", new[] { Op("T4:0") }, new Dictionary<string, string?> { ["time_base"] = "0.01" });
        var h = MiniHost(clock,
            Lad(2,
                Rg(0, Ins("XIC", "B3:0/0"), Ins("OTE", "B3:0/1")),
                Rg(1, ton),
                Rg(2, Ins("END"))));
        h.Data.SetTimer(4, 0, 0, 1000, 0); // PRE 1000 * 0.01 s
        SetB(h, 0, 0, true);
        h.Engine.Debug.AddRungBreakpoint(2, 1);
        h.Engine.ScanOnce();
        Assert(h.Engine.Debug.Paused && h.Engine.Debug.Position.File == 2 && h.Engine.Debug.Position.Rung == 1, "stopped in front of 2:1");
        Assert(BitB(h, 0, 1), "2:0 ran before the breakpoint");
        Assert(h.Data.GetTimer(4, 0).Acc == 0, "TON not yet run");

        // Data breakpoint: stop after B3:0/2 turns on.
        // Data breakpoint: a scan that turns B3:0/4 off should stop after that rung.
        h.Engine.Debug.Resume();
        h.Engine.Debug.ClearBreakpoints();
        h.Engine.Debug.ResetExecution("test");
        var clock2 = new ManualClock();
        var hDrop = MiniHost(clock2,
            Lad(2,
                Rg(0, Ins("XIC", "B3:0/4"), Ins("OTU", "B3:0/4")),
                Rg(1, Ins("END"))));
        SetB(hDrop, 0, 4, true);
        hDrop.Engine.Debug.AddDataBreakpoint("B3:0/4", DebugBpCondition.Falling, null, 1);
        hDrop.Engine.ScanOnce();
        Assert(hDrop.Engine.Debug.Paused, "paused on B3:0/4 falling, reason=" + hDrop.Engine.Debug.LastStopReason);
        Assert(hDrop.Engine.Debug.LastStopReason != null && hDrop.Engine.Debug.LastStopReason.Contains("data breakpoint", StringComparison.Ordinal), "data stop reason");

        // Timer freeze, on a fresh host. First scan has dt = 0; a second scan after 20 ms accrues TON.
        var clockT = new ManualClock();
        var ton2 = new Instruction("TON", new[] { Op("T4:0") }, new Dictionary<string, string?> { ["time_base"] = "0.01" });
        var ht = MiniHost(clockT, Lad(2, Rg(0, ton2), Rg(1, Ins("END"))));
        ht.Data.SetTimer(4, 0, 0, 1000, 0);
        ht.Engine.ScanOnce();
        clockT.Advance(TimeSpan.FromMilliseconds(20));
        ht.Engine.ScanOnce();
        short acc1 = ht.Data.GetTimer(4, 0).Acc;
        Assert(acc1 > 0, "TON accrued 20 ms, acc=" + acc1);
        ht.DebugPause();
        clockT.Advance(TimeSpan.FromSeconds(2));
        ht.Engine.ScanOnce();
        Assert(ht.Data.GetTimer(4, 0).Acc == acc1, "paused: TON does not run");
        Assert(ht.Engine.Debug.FreezeTimersWhenPaused, "default freeze");
        ht.DebugResume();
        ht.Engine.ScanOnce();
        Assert(ht.Data.GetTimer(4, 0).Acc == acc1, "freeze: pause interval is not added to TON");

        ht.DebugTimerFreeze("{\"freeze\":false}");
        ht.DebugPause();
        clockT.Advance(TimeSpan.FromSeconds(2));
        ht.DebugResume();
        ht.Engine.ScanOnce();
        short acc2 = ht.Data.GetTimer(4, 0).Acc;
        Assert(acc2 > acc1, "freeze off: next scan includes pause time (capped 0.25 s), acc " + acc1 + " -> " + acc2);
        Assert(acc2 - acc1 <= 25, "dt cap 0.25 s, delta=" + (acc2 - acc1));
    }

    private static void TestDebugAdminApi()
    {
        var h = MiniHost(new ManualClock(),
            Lad(2, Rg(0, Ins("OTE", "B3:0/7")), Rg(1, Ins("END"))));
        h.Start(IPAddress.Loopback, 0, 0, startScanner: false);
        using var http = new HttpClient { BaseAddress = new Uri("http://127.0.0.1:" + h.Admin!.Port + "/") };
        string Post(string path, string body)
        {
            var r = http.PostAsync(path, new StringContent(body, Encoding.UTF8, "application/json")).GetAwaiter().GetResult();
            return r.Content.ReadAsStringAsync().GetAwaiter().GetResult();
        }
        string Get(string path) => http.GetStringAsync(path).GetAwaiter().GetResult();

        var mode = JsonDocument.Parse(Post("mode", "{\"mode\":\"Remote Test Continuous\"}")).RootElement;
        Assert(mode.GetProperty("ok").GetBoolean() && Low(h) == 7, "POST /mode Test Continuous");
        Assert(mode.GetProperty("menu").GetProperty("commsMode").GetString() == "Test Continuous", "RSLogix Comms > Mode wording");
        var m8 = JsonDocument.Parse(Post("mode", "{\"code\":8}")).RootElement;
        Assert(m8.GetProperty("ok").GetBoolean() && Low(h) == 8, "POST /mode code 8");
        Post("mode", "{\"mode\":\"Remote Run\"}");

        var st = JsonDocument.Parse(Get("debug/state")).RootElement;
        Assert(st.GetProperty("studioAddition").GetBoolean(), "/debug/state labeled");
        var bp = JsonDocument.Parse(Post("debug/breakpoints", "{\"action\":\"add\",\"kind\":\"rung\",\"file\":2,\"rung\":0}")).RootElement;
        Assert(bp.GetProperty("ok").GetBoolean(), "add rung bp");
        var step = JsonDocument.Parse(Post("debug/step-scan", "{}")).RootElement;
        Assert(step.GetProperty("paused").GetBoolean(), "hit bp or finished");
        // Clear and step-rung via HTTP.
        Post("debug/breakpoints", "{\"action\":\"clear\"}");
        h.Engine.Debug.ResetExecution("test");
        h.Engine.Debug.Resume();
        SetB(h, 0, 7, false);
        var sr = JsonDocument.Parse(Post("debug/step-rung", "{}")).RootElement;
        Assert(sr.GetProperty("lastRung").GetProperty("rung").GetInt32() == 0, "HTTP step-rung");
        Assert(BitB(h, 0, 7), "OTE via HTTP step-rung");
    }

    private static void TestStepThroughBenchR0Lad3()
    {
        using var h = EmulatorHost.FromSlc(SlcPath(), new ManualClock());
        h.SetProcessorMode(EmulatorHost.FaceplateMode.RemoteRun);
        Assert(h.Program.FindFile(3) is not null, "BENCH_R0 has LAD 3");
        h.Engine.Debug.AddRungBreakpoint(3, 0);
        h.Engine.ScanOnce();
        Assert(h.Engine.Debug.Paused, "paused");
        Assert(h.Engine.Debug.Position.File == 3 && h.Engine.Debug.Position.Rung == 0, "stopped in front of LAD 3 rung 0, at " + h.Engine.Debug.Position.File + ":" + h.Engine.Debug.Position.Rung);
        Assert(h.Engine.Debug.Position.Phase == "before", "phase before");
        Assert(h.Engine.Debug.MidScan, "mid-scan inside the JSR");
        var after = JsonDocument.Parse(h.DebugStepRung()).RootElement;
        Assert(after.GetProperty("lastRung").GetProperty("file").GetInt32() == 3, "stepped a LAD 3 rung");
        Console.WriteLine("        BENCH_R0: stopped at 3:0, then stepped LAD 3 rung " + after.GetProperty("lastRung").GetProperty("rung").GetInt32() + ", instructions " + after.GetProperty("lastRung").GetProperty("instructions").GetArrayLength());
    }


    private static void TestStepRungThroughJsr()
    {
        var h = MiniHost(new ManualClock(),
            Lad(2,
                Rg(0, Ins("JSR", "10")),
                Rg(1, Ins("OTE", "B3:0/6")),
                Rg(2, Ins("END"))),
            Lad(10,
                Rg(0, Ins("OTE", "B3:0/1")),
                Rg(1, Ins("OTE", "B3:0/2")),
                Rg(2, Ins("OTE", "B3:0/3"))));
        h.Engine.Debug.Pause();
        var seen = new List<string>();
        bool finished = false;
        for (int i = 0; i < 20 && !finished; i++)
        {
            var st = JsonDocument.Parse(h.DebugStepRung()).RootElement;
            var lr = st.GetProperty("lastRung");
            seen.Add(lr.GetProperty("file").GetInt32() + ":" + lr.GetProperty("rung").GetInt32());
            finished = !st.GetProperty("midScan").GetBoolean();
        }
        string trail = string.Join(" ", seen);
        Assert(finished, "the scan ended within 20 rung steps, steps: " + trail);
        Assert(trail.StartsWith("10:0 10:1 10:2 2:1", StringComparison.Ordinal), "each subroutine rung once, in order, steps: " + trail);
        Assert(BitB(h, 0, 1) && BitB(h, 0, 2) && BitB(h, 0, 3) && BitB(h, 0, 6), "all four OTE bits were set");
    }

    private static void TestRunToBreakpointAndStatus()
    {
        var h = MiniHost(new ManualClock(),
            Lad(2,
                Rg(0, Ins("OTE", "B3:0/5")),
                Rg(1, Ins("OTE", "B3:0/6")),
                Rg(2, Ins("END"))));
        var set = JsonDocument.Parse(h.DebugBreakpointsPost(
            "{\"breakpoints\":[{\"file\":2,\"rung\":1},{\"address\":\"B3:0/5\"}]}")).RootElement;
        Assert(set.GetProperty("ok").GetBoolean(), "set list");
        Assert(set.GetProperty("breakpoints").GetArrayLength() == 2, "one rung and one bit address");
        var hit = JsonDocument.Parse(h.DebugRunToBreakpoint("{}")).RootElement;
        Assert(hit.GetProperty("ok").GetBoolean() && hit.GetProperty("paused").GetBoolean(), "ran to a breakpoint");
        Assert(hit.GetProperty("position").GetProperty("file").GetInt32() == 2, "stopped in file 2");
        Assert(h.Engine.Debug.LastStopReason != null && h.Engine.Debug.LastStopReason.Contains("breakpoint", StringComparison.Ordinal), "stop reason");

        h.Start(IPAddress.Loopback, 0, 0, startScanner: false);
        using var http = new HttpClient { BaseAddress = new Uri("http://127.0.0.1:" + h.Admin!.Port + "/") };
        var st = JsonDocument.Parse(http.GetStringAsync("sim/status").GetAwaiter().GetResult()).RootElement;
        Assert(st.TryGetProperty("currentFile", out var cf) && cf.GetInt32() == h.Engine.Debug.Position.File, "currentFile");
        Assert(st.TryGetProperty("currentRung", out var cr) && cr.GetInt32() == h.Engine.Debug.Position.Rung, "currentRung");
        Assert(st.GetProperty("breakpointHit").GetBoolean(), "breakpointHit true while paused on a bp");
        Assert(st.TryGetProperty("mode", out _) && st.TryGetProperty("testModeNote", out _), "mode and testModeNote present");

        var clr = JsonDocument.Parse(h.DebugBreakpointsPost("{\"action\":\"clear\"}")).RootElement;
        Assert(clr.GetProperty("ok").GetBoolean() && clr.GetProperty("breakpoints").GetArrayLength() == 0, "cleared");
        h.Engine.Debug.Resume();
        var refused = h.DebugRunToBreakpoint("{}");
        Assert(refused.Contains("\"ok\":false", StringComparison.Ordinal), "run-to-breakpoint refused with no breakpoints");
    }

    private static void TestHmiSimulationWrites()
    {
        var h = MiniHost(new ManualClock(),
            Lad(2, Rg(0, Ins("XIC", "B3:0/2"), Ins("OTE", "B3:0/3")), Rg(1, Ins("END"))));
        var denied = JsonDocument.Parse(h.HmiWrite("{\"address\":\"B3:0/2\",\"value\":1}")).RootElement;
        Assert(!denied.GetProperty("ok").GetBoolean() && denied.GetProperty("error").GetString()!.Contains("whitelist", StringComparison.Ordinal), "empty whitelist refuses");

        var wl = JsonDocument.Parse(h.HmiWhitelistPost(
            "{\"whitelist\":[\"B3:70/0-15\",\"B3:0/2\"]}")).RootElement;
        Assert(wl.GetProperty("ok").GetBoolean() && wl.GetProperty("whitelist").GetArrayLength() == 2, "session whitelist");
        Assert(wl.GetProperty("source").GetString() == "session", "source session");

        var bad = JsonDocument.Parse(h.HmiWrite("{\"address\":\"B3:0/3\",\"value\":1}")).RootElement;
        Assert(!bad.GetProperty("ok").GetBoolean(), "B3:0/3 refused");
        var ok70 = JsonDocument.Parse(h.HmiWrite("{\"address\":\"B3:70/0\",\"value\":1}")).RootElement;
        Assert(ok70.GetProperty("ok").GetBoolean() && BitB(h, 70, 0), "B3:70/0 written via TryMaskedWrite");
        var ok2 = JsonDocument.Parse(h.HmiWrite("{\"address\":\"B3:0/2\",\"value\":true}")).RootElement;
        Assert(ok2.GetProperty("ok").GetBoolean() && BitB(h, 0, 2), "B3:0/2 written");
        // Between scans: the bit is already in the data table; the next scan sees it like a PCCC write.
        h.Engine.ScanOnce();
        Assert(BitB(h, 0, 3), "XIC B3:0/2 saw the HMI write on the next scan");

        var wordDenied = JsonDocument.Parse(h.HmiWrite("{\"address\":\"B3:0\",\"value\":7}")).RootElement;
        Assert(!wordDenied.GetProperty("ok").GetBoolean(), "word write to B3:0 refused (only bit 2 is listed)");
        var wordOk = JsonDocument.Parse(h.HmiWrite("{\"address\":\"B3:70\",\"value\":5}")).RootElement;
        Assert(wordOk.GetProperty("ok").GetBoolean(), "word write to B3:70 allowed by 0-15 range");
        Assert(h.Data.GetInt(3, BenchFiles.TypeB, 70, 0) == 5, "B3:70 = 5");

        // Per sim file: key name is hmiWhitelist.
        string root = Path.Combine(Path.GetTempPath(), "studio500-hmi-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(root);
        try
        {
            string path = Path.Combine(root, "station.sim.json");
            File.WriteAllText(path, "{\"schema\":\"studio500.sim\",\"version\":1,\"processor\":\"1763-L16BWA\",\"ioConfig\":\"x\",\"devices\":[],\"rules\":[],\"faults\":[],\"scenarios\":[],\"hmiWhitelist\":[\"B3:70/0-15\",\"B3:0/2\"]}");
            using var host = EmulatorHost.FromSlc(SlcPath(), new ManualClock());
            host.Sim.PathPolicy = new SimPathPolicy(root, null);
            host.Sim.Loader = new StubSimModelLoader();
            var loaded = JsonDocument.Parse(host.Sim.Load(path)).RootElement;
            Assert(loaded.GetProperty("ok").GetBoolean(), "sim loaded: " + loaded);
            var list = loaded.GetProperty("hmiWhitelist");
            Assert(list.GetArrayLength() == 2 && list[0].GetString() == "B3:70/0-15" && list[1].GetString() == "B3:0/2", "hmiWhitelist from sim file");
            var wr = JsonDocument.Parse(host.HmiWrite("{\"address\":\"B3:0/2\",\"value\":1}")).RootElement;
            Assert(wr.GetProperty("ok").GetBoolean(), "write allowed after sim-file whitelist");
            host.Sim.Unload();
            var after = JsonDocument.Parse(host.HmiWrite("{\"address\":\"B3:0/2\",\"value\":1}")).RootElement;
            Assert(!after.GetProperty("ok").GetBoolean(), "whitelist cleared on unload");
        }
        finally { try { Directory.Delete(root, true); } catch { } }
    }
}
