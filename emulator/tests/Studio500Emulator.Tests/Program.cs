using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using Studio500.Ladder;
using Studio500Emulator;

namespace Studio500Emulator.Tests;

public static partial class Program
{
    private static int _passed;
    private static int _failed;
    private static int _skipped;
    private static readonly List<string> Failures = new();

    public static int Main(string[] args)
    {
        Console.WriteLine("Studio500Emulator tests (loopback only, no traffic to any real PLC)");
        EmulatorSerial.DirectoryOverride = Path.Combine(Path.GetTempPath(), "emu-serial-tests-" + Guid.NewGuid().ToString("N")[..8]);
        try { Directory.CreateDirectory(EmulatorSerial.DirectoryOverride); } catch { }
        Run("Parse BENCH_R0 SLC via LadderApi", TestParseSlc);
        Run("First scan clears SIM_MODE and SIM_PERMIT; no emulator default for B11:0/1 ", TestFirstScan);
        Run("Effective input 0 echoes to B3:0/0 and O:0/4", TestInputEcho);
        Run("N7 increments once per rising edge of B12:0/1", TestN7Ons);
        Run("TON T4:0 done after 1.00 s at 0.01 s base", TestTon);
        Run("CTU C5:0 done after 10 rising edges", TestCtu);
        Run("CTD counts down on rising edges", TestCtd);
        Run("TOF and RTO are refused (opcodes not decoded)", TestTofRtoRefused);
        Run("TON time bases 0.001, 0.01 and 1.0 s vs scan time", TestTonTimeBases);
        Run("TON PRE 0 is DN on the first true scan", TestTonPre0);
        Run("XIO-own-DN free-running TON pattern", TestXioOwnDnFreeRunning);
        Run("TON does not bank time while the rung stays false", TestTonDoesNotBankTimeWhileRungStaysFalse);
        Run("0.001 s XIO-own-DN rate across wraps stays within 0.1% at 2 ms and 10 ms scans", TestTon001RateAcrossXioOwnDnWraps);
        Run("PCCC writes to T4 CTL bits 8/9 ignored on a loopback ENIP host", TestTimerCtl89WritesIgnoredOnLoopbackHost);
        Run("CTL bits 8 and 9 follow the TON opcode through EN/TT/DN changes", TestCtlBits89Preserved);
        Run("PCCC writes to T4 CTL bits 8/9 are accepted but ignored", TestTimerCtl89WritesIgnored);
        Run("Load r3 and r4 fixtures (TON opcodes and time bases)", TestLoadR3R4Fixtures);
        Run("PCCC 0xA2 read and 0xAA word write", TestA2Aa);
        Run("PCCC 0xAB changes only the masked bit", TestAbMasked);
        Run("Refuse download / online-edit PCCC", TestRefuseDownload);
        Run("Download commit zeroes S2:0 flags and S2:4 clock (bytes 0, 8, 9)", TestS2ZeroedAfterDownload);
        Run("ENIP RegisterSession + Forward Open + 0xA2 on loopback", TestEnipA2);
        Run("ENIP 0xAB through connected session", TestEnipAb);
        Run("Admin force-input API on 127.0.0.1", TestAdminForce);
        Run("Bind 0.0.0.0 is refused", TestRefuseAnyBind);
        Run("Download: r4 SYS 0 passes CheckProgramIntegrity (seed 0x04EC)", TestIntegrityR4);
        Run("Download: ladder grows by one rung, commits, then shrinks back to r4 (checksum 0xBAD3)", TestDownloadRungGrowShrink);
        Run("Download: corrupted SYS 0 checksum refused at 0x52, stays Remote Program, Run refused", TestDownloadBadChecksumRefused);
        Run("Download: LAD tail wrong (checksum recomputed) refused at 0x52", TestDownloadBadLadTailRefused);
        Run("File set: RSLogix LAD 4 download (capture image) commits 0x44E6, file set rebuilt; R4 restore removes LAD 4 (0xBAD3)", TestRslogixLad4RoundTrip);
        Run("File set: RSLogix N9 download (capture image) commits 0xBE8D, N9 readable; R4 restore removes N9 (0xBAD3)", TestRslogixN9RoundTrip);
        Run("File set: BuildDownloadImage(allowLayoutChanges) LAD 4 and N9 images are accepted and equal the RSLogix capture images", TestBuilderLayoutImagesAccepted);
        Run("File set: LAD 4 image with a corrupted checksum refused at 0x52, file set unchanged, Run refused", TestLayoutBadChecksumRefused);
        Run("File set: LAD 4 image breaking a 0x24 layout word (tail and checksum recomputed) refused at 0x52", TestLayoutBad24Refused);
        Run("Resize: RSLogix N7GROW download (capture image) commits 0xA94B, N7 is 10 B; R4 restore shrinks N7 to 2 B (0xBAD3)", TestRslogixN7GrowRoundTrip);
        Run("New slot: RSLogix NEWSLOT download (capture image) commits 0x38D2, N13 in slot 13; R4 restore removes it (0xBAD3)", TestRslogixNewSlotRoundTrip);
        Run("Resize/new slot: BuildDownloadImage N7:5 and N13 images equal the RSLogix capture images (SYS 0, 0x24, LADs, B/N/F) and are accepted", TestBuilderResizeImagesAccepted);
        Run("Bench parity: corrupted checksum -> 0x52 STS 0xF0 EXT 0x0E, major fault 0x0012 (S2:1 0x2021); a good R4 download clears it", TestChecksumFault0012BenchParity);
        Run("Online edit: Accept/Test/Assemble bursts (captures g insert, g2 delete) reply STS 0 in Remote Run; no mode change, no fault", TestOnlineEditHandshake);
        Run("Online edit: unknown control word, Program mode, wrong target, and bad ordering are refused (STS 0x10)", TestOnlineEditRefusals);
        RunClearProcessorMemoryTests();
        RunDiagStatusTests();
        RunForceTests();
        RunStudioInstructionTests();
        RunLogicInstructionTests();
        RunMachineSimTests();
        RunMl1400ModelTests();
        RunMl1400BenchTests();
        RunEmulatorSerialTests();
        RunRtcClockAdminTests();
        RunRtcStatusWordTests();
        RunSelectorSwitchTests();
        RunLoadedProgramTests();
        RunTestModeAndStepTests();
        RunOnlineEditZoneTests();
        RunLibPlcTagIfPresent();
        RunStFileTests();
        RunPcccA9WriteTests();

        Console.WriteLine();
        Console.WriteLine($"Passed: {_passed}  Failed: {_failed}  Skipped: {_skipped}");
        foreach (var f in Failures) Console.WriteLine("  FAIL " + f);
        return _failed == 0 ? 0 : 1;
    }

    private static void Run(string name, Action test)
    {
        try
        {
            test();
            _passed++;
            Console.WriteLine("  ok  " + name);
        }
        catch (FixtureMissingException ex)
        {
            _skipped++;
            Console.WriteLine("  SKIP  " + name + "  (fixture not present: " + ex.Message + ")");
        }
        catch (Exception ex) when (FixtureMissingException.LooksLikeMissingFixture(ex))
        {
            _skipped++;
            Console.WriteLine("  SKIP  " + name + "  (fixture not present: " + ex.Message + ")");
        }
        catch (Exception ex)
        {
            _failed++;
            Failures.Add(name + ": " + ex.Message);
            Console.WriteLine("  FAIL  " + name + "  " + ex.GetType().Name + ": " + ex.Message);
            if (Environment.GetEnvironmentVariable("EMU_TEST_STACK") == "1") Console.WriteLine(ex.StackTrace);
        }
    }

    private static string SlcPath()
    {
        string[] c = FixturePaths.Candidates(
            Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "data", "BENCH_R0_ML1100.SLC")),
            Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "data", "BENCH_R0_ML1100.SLC")),
            FixturePaths.Bench("emulator/data/BENCH_R0_ML1100.SLC"),
            FixturePaths.Bench("rev0/BENCH_R0_ML1100.SLC"));
        return c.FirstOrDefault(File.Exists) ?? throw new FixtureMissingException("BENCH_R0_ML1100.SLC not found");
    }

    private static void TestParseSlc()
    {
        var p = ProgramLoader.Load(SlcPath());
        Assert(p.FindFile(2) is not null, "missing LAD 2");
        Assert(p.FindFile(3) is not null, "missing LAD 3");
        Assert(p.FindFile(2)!.Rungs.Count >= 17, "LAD 2 rung count");
        Assert(p.FindFile(3)!.Rungs.Count == 4, "LAD 3 has 4 rungs (no END rung in the .SLC body)");
        var gaps = ProgramLoader.UnmappedMnemonics(p);
        Assert(gaps.Count == 0, "mapping gaps in BENCH_R0: " + string.Join(",", gaps));
        Assert(LadderApi.Version == 1, "LadderApi.Version");
    }

    private static void TestFirstScan()
    {
        // the owner, Machine Sim design Rev 1 decision 4 (11/24/2026): the emulator no longer forces
        // B11:0/1 SIM_PERMIT to 1. The program owns it, as on the real PLC.
        var host = NewHostPaused();
        ushort start = host.Data.GetWord(11, BenchFiles.TypeB, 0, 0);
        Assert((start & 0x0002) == 0, "SIM_PERMIT should not be set by the emulator at start, got 0x" + start.ToString("X4"));
        Assert((start & 0x0001) == 0, "SIM_MODE should be 0 at start");
        // Pre-set both SIM bits as if a previous run left them on.
        host.Data.SetWord(11, BenchFiles.TypeB, 0, 0, 0x0003);
        host.Engine.ScanOnce();
        ushort b11 = host.Data.GetWord(11, BenchFiles.TypeB, 0, 0);
        Assert((b11 & 0x0001) == 0, "B11:0/0 SIM_MODE should be cleared on first scan, got 0x" + b11.ToString("X4"));
        Assert((b11 & 0x0002) == 0, "B11:0/1 SIM_PERMIT should stay as the first-scan OTU left it (0), got 0x" + b11.ToString("X4"));
        Assert(!host.Engine.FirstScanPending, "first scan should be consumed");
        host.Reset();
        ushort after = host.Data.GetWord(11, BenchFiles.TypeB, 0, 0);
        Assert((after & 0x0002) == 0, "SIM_PERMIT should not be set by /reset");
    }

    private static void TestInputEcho()
    {
        var host = NewHostPaused();
        host.Engine.ForcedI0 = 0x0001;
        host.Engine.ForcedIMask = 0x0001;
        host.Engine.ScanOnce(); // first scan, real inputs
        host.Engine.ScanOnce();
        Assert(host.Data.GetBit(12, BenchFiles.TypeB, 0, 0), "B12:0/0 should follow I:0/0");
        Assert(host.Data.GetBit(3, BenchFiles.TypeB, 0, 0), "B3:0/0 echo");
        Assert(host.Data.GetBit(0, BenchFiles.TypeO, 0, 4), "O:0/4 echo");
    }

    private static void TestN7Ons()
    {
        var host = NewHostPaused();
        host.Engine.ScanOnce(); // consume first scan
        host.Engine.ForcedI0 = 0;
        host.Engine.ForcedIMask = 0x0002;
        host.Engine.ScanOnce();
        Assert(host.Data.GetInt(7, BenchFiles.TypeN, 0, 0) == 0, "N7 starts 0");
        host.Engine.ForcedI0 = 0x0002; // I:0/1
        host.Engine.ScanOnce();
        Assert(host.Data.GetInt(7, BenchFiles.TypeN, 0, 0) == 1, "N7 +1 on rising edge");
        host.Engine.ScanOnce();
        Assert(host.Data.GetInt(7, BenchFiles.TypeN, 0, 0) == 1, "N7 held while input stays true");
        host.Engine.ForcedI0 = 0;
        host.Engine.ScanOnce();
        host.Engine.ForcedI0 = 0x0002;
        host.Engine.ScanOnce();
        Assert(host.Data.GetInt(7, BenchFiles.TypeN, 0, 0) == 2, "N7 +1 on second edge");
        // reset on I:0/5
        host.Engine.ForcedIMask = 0x0020;
        host.Engine.ForcedI0 = 0x0020;
        host.Engine.ScanOnce();
        Assert(host.Data.GetInt(7, BenchFiles.TypeN, 0, 0) == 0, "N7 reset on B12:0/5");
    }

    private static void TestTon()
    {
        var clock = new ManualClock();
        var data = new DataTableImage();
        data.ApplyBenchR0Presets();
        var engine = new ScanEngine(data, ProgramLoader.Load(SlcPath()), clock);
        engine.ForcedIMask = 1 << 2;
        engine.ForcedI0 = 0;
        engine.ScanOnce();
        engine.ForcedI0 = 1 << 2; // I:0/2 enables T4:0
        engine.ScanOnce(); // dt is 0; ACC must stay 0 on the enabling scan
        Assert(data.GetTimer(4, 0).Acc == 0, "ACC starts 0");
        // 100 ticks of 0.01 s = 1.00 s
        for (int i = 0; i < 100; i++)
        {
            clock.Advance(TimeSpan.FromMilliseconds(10));
            engine.ScanOnce();
        }
        var t = data.GetTimer(4, 0);
        Assert(t.Acc >= 100, "T4:0 ACC should reach PRE 100, got " + t.Acc);
        Assert((t.Ctl & (1 << StatusBits.TimerDn)) != 0, "T4:0/DN should be set");
        Assert(data.GetBit(3, BenchFiles.TypeB, 0, 1), "B3:0/1 follows T4:0/DN");
        Assert(data.GetBit(0, BenchFiles.TypeO, 0, 1), "O:0/1 follows T4 done");
    }

    private static void TestCtu()
    {
        var host = NewHostPaused();
        host.Engine.ScanOnce();
        host.Engine.ForcedIMask = 1 << 3;
        for (int i = 0; i < 10; i++)
        {
            host.Engine.ForcedI0 = 0;
            host.Engine.ScanOnce();
            host.Engine.ForcedI0 = 1 << 3;
            host.Engine.ScanOnce();
        }
        var c = host.Data.GetCounter(5, 0);
        Assert(c.Acc == 10, "C5:0 ACC should be 10, got " + c.Acc);
        Assert((c.Ctl & (1 << StatusBits.CounterDn)) != 0, "C5:0/DN");
        Assert(host.Data.GetBit(3, BenchFiles.TypeB, 0, 2), "B3:0/2 follows C5:0/DN");
    }

    private static void TestCtd()
    {
        var data3 = new DataTableImage();
        data3.SetCounter(5, 0, 0, 0, 3);
        var p3 = ProgramLoader.OneRung(
            new Instruction("XIC", new[] { new Operand(OperandKind.Address, 'B', 3, 0, 0, 0) }),
            new Instruction("CTD", new[] { new Operand(OperandKind.Address, 'C', 5, 0) }));
        var e3 = new ScanEngine(data3, p3);
        for (int i = 0; i < 2; i++)
        {
            data3.SetBit(3, BenchFiles.TypeB, 0, 0, false);
            e3.ScanOnce();
            data3.SetBit(3, BenchFiles.TypeB, 0, 0, true);
            e3.ScanOnce();
        }
        Assert(data3.GetCounter(5, 0).Acc == 1, "CTD ACC should be 1 after two counts from 3, got " + data3.GetCounter(5, 0).Acc);
    }

    private static void TestTofRtoRefused()
    {
        foreach (var mnemonic in new[] { "TOF", "RTO" })
        {
            var data = new DataTableImage();
            data.SetTimer(4, 0, 0, 10, 0);
            var program = ProgramLoader.OneRung(
                new Instruction("XIC", new[] { new Operand(OperandKind.Address, 'B', 3, 0, 0, 0) }),
                new Instruction(mnemonic, new[] { new Operand(OperandKind.Address, 'T', 4, 0) }, new Dictionary<string, string?> { ["time_base"] = "0.01" }));
            var engine = new ScanEngine(data, program);
            data.SetBit(3, BenchFiles.TypeB, 0, 0, true);
            try
            {
                engine.ScanOnce();
                throw new Exception(mnemonic + " should have been refused");
            }
            catch (InvalidOperationException ex)
            {
                Assert(ex.Message.Contains(mnemonic, StringComparison.Ordinal), mnemonic + " error should name the instruction: " + ex.Message);
                Assert(ex.Message.Contains("not been decoded", StringComparison.Ordinal), mnemonic + " error should say the opcode is not decoded: " + ex.Message);
            }
        }
    }

    private static void TestTonTimeBases()
    {
        // After N steps of `step`, total scan time is N * step (first enable scan is dt=0).
        RunTonAgainstScanTime("0.01", 100, TimeSpan.FromMilliseconds(10), 100);
        RunTonAgainstScanTime("0.001", 100, TimeSpan.FromMilliseconds(1), 100);
        // dt is capped at 0.25 s per scan (stall guard), so 1.0 s base uses 250 ms steps.
        RunTonAgainstScanTime("1.0", 2, TimeSpan.FromMilliseconds(250), 8);
    }

    private static void RunTonAgainstScanTime(string timeBase, short pre, TimeSpan step, int steps)
    {
        var data = new DataTableImage();
        data.SetTimer(4, 0, 0, pre, 0);
        var clock = new ManualClock();
        var engine = new ScanEngine(data, TonRung(timeBase), clock);
        data.SetBit(3, BenchFiles.TypeB, 0, 0, true);
        engine.ScanOnce(); // dt = 0
        Assert(data.GetTimer(4, 0).Acc == 0, timeBase + " ACC starts 0");
        double seconds = double.Parse(timeBase, System.Globalization.CultureInfo.InvariantCulture);
        // Midpoint (skip when only 2 steps): ACC should match elapsed / time base.
        int mid = steps / 2;
        if (mid > 0 && mid < steps)
        {
            for (int i = 0; i < mid; i++) { clock.Advance(step); engine.ScanOnce(); }
            short midAcc = data.GetTimer(4, 0).Acc;
            int expectMid = (int)((mid * step.TotalSeconds) / seconds);
            Assert(midAcc == expectMid, timeBase + " mid ACC should be " + expectMid + " after " + (mid * step.TotalSeconds) + " s, got " + midAcc);
            Assert((data.GetTimer(4, 0).Ctl & (1 << StatusBits.TimerTt)) != 0, timeBase + " TT at midpoint");
            Assert((data.GetTimer(4, 0).Ctl & (1 << StatusBits.TimerDn)) == 0, timeBase + " DN clear at midpoint");
            for (int i = mid; i < steps; i++) { clock.Advance(step); engine.ScanOnce(); }
        }
        else
        {
            for (int i = 0; i < steps; i++) { clock.Advance(step); engine.ScanOnce(); }
        }
        var t = data.GetTimer(4, 0);
        Assert(t.Acc == pre, timeBase + " ACC should be PRE " + pre + " after " + (steps * step.TotalSeconds) + " s, got " + t.Acc);
        Assert((t.Ctl & (1 << StatusBits.TimerDn)) != 0, timeBase + " DN after " + (steps * step.TotalSeconds) + " s");
        Assert(LadderApi.TimeBaseSeconds(((Instruction)engine.Program.Files[0].Rungs[0].Elements[1])) == seconds, timeBase + " LadderApi.TimeBaseSeconds");
    }

    private static void TestTonPre0()
    {
        var data = new DataTableImage();
        data.SetTimer(4, 0, 0, 0, 0);
        var engine = new ScanEngine(data, TonRung("0.01"));
        data.SetBit(3, BenchFiles.TypeB, 0, 0, true);
        engine.ScanOnce();
        var t = data.GetTimer(4, 0);
        Assert(t.Acc == 0, "PRE 0 ACC stays 0");
        Assert((t.Ctl & (1 << StatusBits.TimerDn)) != 0, "PRE 0 should be DN on the first true scan");
        Assert((t.Ctl & (1 << StatusBits.TimerEn)) != 0, "PRE 0 EN on the first true scan");
        Assert((t.Ctl & (1 << StatusBits.TimerTt)) == 0, "PRE 0 TT should be clear once DN");
    }

    private static void TestXioOwnDnFreeRunning()
    {
        // XIO T4:0/DN TON T4:0 PRE 10 at 0.01 s: times, self-resets one scan, times again.
        var data = new DataTableImage();
        data.SetTimer(4, 0, 0, 10, 0);
        var clock = new ManualClock();
        var program = ProgramLoader.OneRung(
            new Instruction("XIO", new[] { new Operand(OperandKind.Address, 'T', 4, 0, 0, 13) }),
            new Instruction("TON", new[] { new Operand(OperandKind.Address, 'T', 4, 0) }, new Dictionary<string, string?> { ["time_base"] = "0.01" }));
        var engine = new ScanEngine(data, program, clock);
        engine.ScanOnce(); // dt=0, XIO true, ACC 0, TT
        Assert((data.GetTimer(4, 0).Ctl & (1 << StatusBits.TimerDn)) == 0, "free-run DN clear at start");
        for (int i = 0; i < 10; i++) { clock.Advance(TimeSpan.FromMilliseconds(10)); engine.ScanOnce(); }
        var done = data.GetTimer(4, 0);
        Assert(done.Acc == 10, "free-run ACC PRE after 0.10 s, got " + done.Acc);
        Assert((done.Ctl & (1 << StatusBits.TimerDn)) != 0, "free-run DN set after PRE");
        clock.Advance(TimeSpan.FromMilliseconds(10));
        engine.ScanOnce(); // XIO false, TON resets
        var reset = data.GetTimer(4, 0);
        Assert(reset.Acc == 0, "free-run ACC cleared on the reset scan, got " + reset.Acc);
        Assert((reset.Ctl & (1 << StatusBits.TimerDn)) == 0, "free-run DN cleared on the reset scan");
        clock.Advance(TimeSpan.FromMilliseconds(10));
        engine.ScanOnce(); // XIO true again: parked reset-scan 10 ms plus this 10 ms
        var again = data.GetTimer(4, 0);
        Assert(again.Acc == 2, "free-run restarts with reset-scan time carried, ACC 2, got " + again.Acc);
        Assert((again.Ctl & (1 << StatusBits.TimerTt)) != 0, "free-run TT after restart");
    }

    private static void TestTonDoesNotBankTimeWhileRungStaysFalse()
    {
        // A completed TON whose input stays false must not keep parking dt.
        var data = new DataTableImage();
        data.SetTimer(4, 0, 0, 5, 0);
        var clock = new ManualClock();
        var engine = new ScanEngine(data, TonRung("0.01"), clock);
        data.SetBit(3, BenchFiles.TypeB, 0, 0, true);
        engine.ScanOnce();
        for (int i = 0; i < 5; i++) { clock.Advance(TimeSpan.FromMilliseconds(10)); engine.ScanOnce(); }
        Assert((data.GetTimer(4, 0).Ctl & (1 << StatusBits.TimerDn)) != 0, "TON should be DN");
        data.SetBit(3, BenchFiles.TypeB, 0, 0, false);
        clock.Advance(TimeSpan.FromMilliseconds(10));
        engine.ScanOnce(); // reset scan, may park 10 ms
        for (int i = 0; i < 20; i++) { clock.Advance(TimeSpan.FromMilliseconds(10)); engine.ScanOnce(); }
        data.SetBit(3, BenchFiles.TypeB, 0, 0, true);
        clock.Advance(TimeSpan.FromMilliseconds(10));
        engine.ScanOnce();
        short acc = data.GetTimer(4, 0).Acc;
        Assert(acc == 1, "after a long false period the first true scan should accrue only this dt, ACC 1, got " + acc);
    }

    private static LadderProgram XioOwnDnTon(string timeBase)
    {
        return ProgramLoader.OneRung(
            new Instruction("XIO", new[] { new Operand(OperandKind.Address, 'T', 4, 0, 0, 13) }),
            new Instruction("TON", new[] { new Operand(OperandKind.Address, 'T', 4, 0) }, new Dictionary<string, string?> { ["time_base"] = timeBase }));
    }

    /// <summary>
    /// Reset-scan dt is parked and applied on the next true scan, so a 0.001 s
    /// XIO-own-DN TON stays within 0.1% of wall clock at 2 ms or 10 ms steps
    /// (bench T4:4 999.87/s and 999.438/s across wraps).
    /// </summary>
    private static void TestTon001RateAcrossXioOwnDnWraps()
    {
        foreach (var stepMs in new[] { 2, 10 })
        {
            double rate = CountXioOwnDnRate("0.001", pre: 4000, step: TimeSpan.FromMilliseconds(stepMs), wall: TimeSpan.FromSeconds(8));
            Assert(rate >= 999.0 && rate <= 1001.0, stepMs + " ms scans should stay within 0.1% of 1000/s across wraps, got " + rate.ToString("0.###") + "/s");
        }
    }

    private static double CountXioOwnDnRate(string timeBase, short pre, TimeSpan step, TimeSpan wall)
    {
        var data = new DataTableImage();
        data.SetTimer(4, 0, 0, pre, 0);
        var clock = new ManualClock();
        var engine = new ScanEngine(data, XioOwnDnTon(timeBase), clock);
        engine.ScanOnce(); // dt = 0
        short last = data.GetTimer(4, 0).Acc;
        int increments = 0;
        int steps = (int)Math.Round(wall.TotalSeconds / step.TotalSeconds);
        for (int i = 0; i < steps; i++)
        {
            clock.Advance(step);
            engine.ScanOnce();
            short acc = data.GetTimer(4, 0).Acc;
            if (acc >= last)
                increments += acc - last;
            // else: XIO-own-DN reset scan, ACC goes to 0, no counts this scan
            last = acc;
        }
        return increments / wall.TotalSeconds;
    }

    private static void TestTimerCtl89WritesIgnoredOnLoopbackHost()
    {
        // Separate loopback ENIP instance (ephemeral port). Never the bench.
        var data = new DataTableImage();
        data.SetTimer(4, 0, 0, 10, 0);
        var program = TonRung("0.001");
        ProgramLoader.ApplyTimerOpcodeCtl(program, data);
        using var host = new EmulatorHost(program, data);
        host.Start(IPAddress.Loopback, 0, 0, startScanner: false);
        using var c = LoopbackClient.Connect("127.0.0.1", host.Enip!.Port);
        c.ForwardOpen();
        var before = c.ReadA2(4, BenchFiles.TypeT, 0, 0, 6);
        Assert(BitConverter.ToUInt16(before, 0) == 0x0100, "0.001 s TON should show CTL bit 8, got 0x" + BitConverter.ToUInt16(before, 0).ToString("X4"));
        c.WriteAB(4, BenchFiles.TypeT, 0, 0, BitConverter.GetBytes((ushort)0x0100), BitConverter.GetBytes((ushort)0x0000));
        var afterAb = c.ReadA2(4, BenchFiles.TypeT, 0, 0, 6);
        Assert(BitConverter.ToUInt16(afterAb, 0) == 0x0100, "0xAB clear bit 8 must be ignored on the loopback host, ctl=0x" + BitConverter.ToUInt16(afterAb, 0).ToString("X4"));
        c.WriteAA(4, BenchFiles.TypeT, 0, 0, BitConverter.GetBytes((ushort)0xC000));
        var afterAa = c.ReadA2(4, BenchFiles.TypeT, 0, 0, 6);
        Assert(BitConverter.ToUInt16(afterAa, 0) == 0xC100, "0xAA should take EN/TT but keep bit 8, ctl=0x" + BitConverter.ToUInt16(afterAa, 0).ToString("X4"));
    }

    private static void TestCtlBits89Preserved()
    {
        // Bits 8/9 mirror the TON opcode, not a comms-writable value (bench 23 Nov 2026).
        foreach (var (tb, expect) in new (string, ushort)[] { ("0.01", 0x0000), ("0.001", 0x0100), ("1.0", 0x0200) })
        {
            var data = new DataTableImage();
            short pre = tb == "1.0" ? (short)2 : (short)5;
            data.SetTimer(4, 0, 0x0300, pre, 0); // try to preload both flags
            var clock = new ManualClock();
            var engine = new ScanEngine(data, TonRung(tb), clock);
            Assert((data.GetTimer(4, 0).Ctl & StatusBits.TimerCtlInternalMask) == expect, tb + " bits 8/9 should follow opcode at start, ctl=0x" + data.GetTimer(4, 0).Ctl.ToString("X4"));
            data.SetBit(3, BenchFiles.TypeB, 0, 0, true);
            engine.ScanOnce();
            Assert((data.GetTimer(4, 0).Ctl & StatusBits.TimerCtlInternalMask) == expect, tb + " bits 8/9 on EN/TT, ctl=0x" + data.GetTimer(4, 0).Ctl.ToString("X4"));
            Assert((data.GetTimer(4, 0).Ctl & (1 << StatusBits.TimerEn)) != 0, "EN is bit 15");
            TimeSpan step = tb == "1.0" ? TimeSpan.FromMilliseconds(250) : TimeSpan.FromMilliseconds(10);
            int steps = tb == "1.0" ? 8 : 5;
            for (int i = 0; i < steps; i++) { clock.Advance(step); engine.ScanOnce(); }
            var dn = data.GetTimer(4, 0);
            Assert((dn.Ctl & (1 << StatusBits.TimerDn)) != 0, tb + " DN is bit 13");
            Assert((dn.Ctl & StatusBits.TimerCtlInternalMask) == expect, tb + " bits 8/9 on DN, ctl=0x" + dn.Ctl.ToString("X4"));
            data.SetBit(3, BenchFiles.TypeB, 0, 0, false);
            clock.Advance(step);
            engine.ScanOnce();
            var off = data.GetTimer(4, 0);
            Assert((off.Ctl & (1 << StatusBits.TimerEn)) == 0, "EN cleared");
            Assert((off.Ctl & (1 << StatusBits.TimerDn)) == 0, "DN cleared");
            Assert((off.Ctl & StatusBits.TimerCtlInternalMask) == expect, tb + " bits 8/9 after EN/TT/DN clear, ctl=0x" + off.Ctl.ToString("X4"));
        }
    }

    private static void TestTimerCtl89WritesIgnored()
    {
        // Bench 23 Nov 2026: 0xAA and 0xAB to T4 word 0 bits 8/9 return STS 0, read-back unchanged.
        var program = TonRung("0.001");
        var data = new DataTableImage();
        data.SetTimer(4, 0, 0, 10, 0);
        ProgramLoader.ApplyTimerOpcodeCtl(program, data);
        Assert((data.GetTimer(4, 0).Ctl & 0x0300) == 0x0100, "0.001 s TON should have CTL bit 8 set");

        // 0xAB try to clear bit 8
        var abClear = PcccHandler.BuildAB(1, 2, 4, BenchFiles.TypeT, 0, 0, BitConverter.GetBytes((ushort)0x0100), BitConverter.GetBytes((ushort)0x0000));
        var abRep = PcccHandler.Handle(abClear, data);
        Assert(abRep.Length >= 2 && abRep[1] == 0, "0xAB should return STS 0, got STS=" + (abRep.Length > 1 ? abRep[1] : -1));
        Assert(data.GetTimer(4, 0).Ctl == 0x0100, "0xAB clear bit 8 must be ignored, ctl=0x" + data.GetTimer(4, 0).Ctl.ToString("X4"));

        // 0xAA overwrite CTL with EN+TT only (0xC000)
        var aa = PcccHandler.BuildAA(2, 2, 4, BenchFiles.TypeT, 0, 0, BitConverter.GetBytes((ushort)0xC000));
        var aaRep = PcccHandler.Handle(aa, data);
        Assert(aaRep.Length >= 2 && aaRep[1] == 0, "0xAA should return STS 0");
        Assert(data.GetTimer(4, 0).Ctl == 0xC100, "0xAA should take EN/TT but keep bit 8, ctl=0x" + data.GetTimer(4, 0).Ctl.ToString("X4"));

        // 0.01 s TON: both flags stay clear even if 0xAB sets bit 9
        var p01 = TonRung("0.01");
        var d01 = new DataTableImage();
        d01.SetTimer(4, 0, 0, 10, 0);
        ProgramLoader.ApplyTimerOpcodeCtl(p01, d01);
        var abSet9 = PcccHandler.BuildAB(3, 2, 4, BenchFiles.TypeT, 0, 0, BitConverter.GetBytes((ushort)0x0200), BitConverter.GetBytes((ushort)0x0200));
        var r9 = PcccHandler.Handle(abSet9, d01);
        Assert(r9.Length >= 2 && r9[1] == 0, "0xAB set bit 9 STS 0");
        Assert((d01.GetTimer(4, 0).Ctl & 0x0300) == 0, "0.01 s TON must not show bit 8 or 9 after 0xAB, ctl=0x" + d01.GetTimer(4, 0).Ctl.ToString("X4"));
    }

    private static void TestLoadR3R4Fixtures()
    {
        string? r3 = FindDir("rev3", "plc-upload-20261123");
        string? r4 = FindDir("rev4", "plc-upload-20261123b");
        Assert(r3 is not null, "r3 fixture not found (data/fixtures/r3-upload or STUDIO500_BENCH_DIR/rev3/plc-upload-20261123)");
        Assert(r4 is not null, "r4 fixture not found (data/fixtures/r4-upload or STUDIO500_BENCH_DIR/rev4/plc-upload-20261123b)");

        var p3 = LadderApi.Load(r3!);
        var r3Timers = LadderApi.Timers(p3);
        Assert(r3Timers.Any(x => x.Address.StartsWith("T4:0", StringComparison.Ordinal) && x.Opcode == 0x0F && x.Seconds == 0.01), "r3 upload should have TON T4:0 at 0.01 s / 0x0F");
        Assert(r3Timers.Any(x => x.Address.StartsWith("T4:1", StringComparison.Ordinal) && x.Opcode == 0x0F), "r3 upload should have TON T4:1 / 0x0F");
        Assert(!r3Timers.Any(x => x.Address.StartsWith("T4:3", StringComparison.Ordinal)), "r3 live upload T file is 12 bytes and LAD 2 has no T4:3-5 (those rungs are in the RSS / r3.rungs.txt only)");
        var rungsTxt = FindFile("r3.rungs.txt");
        Assert(rungsTxt is not null, "r3.rungs.txt not found");
        var rungs = File.ReadAllText(rungsTxt!);
        Assert(rungs.Contains("op0f[0100] T4:3 0.01", StringComparison.Ordinal), "r3 RSS decode should show T4:3 TON 0.01 opcode 0x0F");
        Assert(rungs.Contains("opa7[0100] T4:4 0.001", StringComparison.Ordinal), "r3 RSS decode should show T4:4 TON 0.001 opcode 0xA7");
        Assert(rungs.Contains("op56[0100] T4:5 1.0", StringComparison.Ordinal), "r3 RSS decode should show T4:5 TON 1.0 opcode 0x56");
        var data3 = new DataTableImage();
        ProgramLoader.ImportData(p3, data3);
        Assert(data3.FileLength(4, BenchFiles.TypeT) >= 12, "r3 T4 upload is 12 bytes");

        var p4 = ProgramLoader.Load(r4!);
        AssertTonBases(p4, "r4");
        var t4 = LadderApi.Timers(p4).Where(x => x.Address.StartsWith("T4:3", StringComparison.Ordinal) || x.Address.StartsWith("T4:4", StringComparison.Ordinal) || x.Address.StartsWith("T4:5", StringComparison.Ordinal)).ToList();
        Assert(t4.Count >= 3, "r4 should have T4:3, T4:4, T4:5 timers");
        var data4 = new DataTableImage();
        ProgramLoader.ImportData(p4, data4);
        Assert(data4.FileLength(4, BenchFiles.TypeT) >= 60, "r4 T4 is 60 bytes, got " + data4.FileLength(4, BenchFiles.TypeT));
        // r4 snapshot: T4:4 bit 8 (0.001), T4:5 bit 9 (1.0).
        Assert((data4.GetTimer(4, 4).Ctl & (1 << StatusBits.TimerCtlBit001)) != 0, "r4 T4:4 CTL bit 8 set (0.001 s flag)");
        Assert((data4.GetTimer(4, 5).Ctl & (1 << StatusBits.TimerCtlBit1s)) != 0, "r4 T4:5 CTL bit 9 set (1.0 s flag)");

        // Rate check against scan time on the r4 XIO-own-DN TONs, after ACC reset, bits 8/9 kept.
        ushort keep4 = (ushort)(data4.GetTimer(4, 4).Ctl & StatusBits.TimerCtlInternalMask);
        ushort keep5 = (ushort)(data4.GetTimer(4, 5).Ctl & StatusBits.TimerCtlInternalMask);
        ushort keep3 = (ushort)(data4.GetTimer(4, 3).Ctl & StatusBits.TimerCtlInternalMask);
        data4.SetTimer(4, 3, keep3, data4.GetTimer(4, 3).Pre, 0);
        data4.SetTimer(4, 4, keep4, data4.GetTimer(4, 4).Pre, 0);
        data4.SetTimer(4, 5, keep5, data4.GetTimer(4, 5).Pre, 0);
        var clock = new ManualClock();
        var engine = new ScanEngine(data4, p4, clock);
        engine.ScanOnce(); // first scan, dt=0
        for (int i = 0; i < 10; i++) { clock.Advance(TimeSpan.FromMilliseconds(10)); engine.ScanOnce(); }
        // 0.10 s of scan time: 0.01 s TON +10 ticks, 0.001 s TON +100 ticks, 1.0 s TON still 0.
        Assert(data4.GetTimer(4, 3).Acc == 10, "r4 T4:3 (0.01) ACC after 0.10 s should be 10, got " + data4.GetTimer(4, 3).Acc);
        Assert(data4.GetTimer(4, 4).Acc == 100, "r4 T4:4 (0.001) ACC after 0.10 s should be 100, got " + data4.GetTimer(4, 4).Acc);
        Assert(data4.GetTimer(4, 5).Acc == 0, "r4 T4:5 (1.0) ACC after 0.10 s should still be 0, got " + data4.GetTimer(4, 5).Acc);
        Assert((data4.GetTimer(4, 4).Ctl & StatusBits.TimerCtlInternalMask) == keep4, "r4 T4:4 bits 8/9 preserved while timing");
        Assert((data4.GetTimer(4, 5).Ctl & StatusBits.TimerCtlInternalMask) == keep5, "r4 T4:5 bits 8/9 preserved while timing");
    }

    private static void AssertTonBases(LadderProgram program, string label)
    {
        var timers = LadderApi.Timers(program);
        var byAddr = timers.GroupBy(t => t.Address.Split('/')[0]).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        Assert(byAddr.ContainsKey("T4:3"), label + " missing T4:3");
        Assert(byAddr.ContainsKey("T4:4"), label + " missing T4:4");
        Assert(byAddr.ContainsKey("T4:5"), label + " missing T4:5");
        Assert(byAddr["T4:3"].Seconds == 0.01 && byAddr["T4:3"].Opcode == 0x0F, label + " T4:3 should be 0.01 s opcode 0x0F, got " + byAddr["T4:3"].TimeBase + " op=" + byAddr["T4:3"].Opcode);
        Assert(byAddr["T4:4"].Seconds == 0.001 && byAddr["T4:4"].Opcode == 0xA7, label + " T4:4 should be 0.001 s opcode 0xA7, got " + byAddr["T4:4"].TimeBase + " op=" + byAddr["T4:4"].Opcode);
        Assert(byAddr["T4:5"].Seconds == 1.0 && byAddr["T4:5"].Opcode == 0x56, label + " T4:5 should be 1.0 s opcode 0x56, got " + byAddr["T4:5"].TimeBase + " op=" + byAddr["T4:5"].Opcode);
        Assert(LadderApi.TonTimeBaseOpcodes[0x0F] == "0.01", "0x0F map");
        Assert(LadderApi.TonTimeBaseOpcodes[0xA7] == "0.001", "0xA7 map");
        Assert(LadderApi.TonTimeBaseOpcodes[0x56] == "1.0", "0x56 map");
    }

    private static LadderProgram TonRung(string timeBase)
        => ProgramLoader.OneRung(
            new Instruction("XIC", new[] { new Operand(OperandKind.Address, 'B', 3, 0, 0, 0) }),
            new Instruction("TON", new[] { new Operand(OperandKind.Address, 'T', 4, 0) }, new Dictionary<string, string?> { ["time_base"] = timeBase }));

    private static string? FindDir(string rev, string upload)
    {
        string fixture = rev == "rev3" ? "r3-upload" : "r4-upload";
        string[] c =
        FixturePaths.Candidates(
Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "data", "fixtures", fixture)),
            Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "data", "fixtures", fixture)),
            FixturePaths.Bench(Path.Combine("emulator/data/fixtures", fixture)),
            FixturePaths.Bench(Path.Combine(rev, upload)),
            Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", rev, upload)));
        return c.FirstOrDefault(Directory.Exists);
    }

    private static string? FindFile(string name)
    {
        string[] c =
        FixturePaths.Candidates(
Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "data", "fixtures", name)),
            Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "data", "fixtures", name)),
            FixturePaths.Bench(Path.Combine("emulator/data/fixtures", name)),
            FixturePaths.Bench(Path.Combine("rev3", name)));
        return c.FirstOrDefault(File.Exists);
    }

    private static void TestA2Aa()
    {
        var data = new DataTableImage();
        data.ApplyBenchR0Presets();
        data.SetWord(7, BenchFiles.TypeN, 0, 0, 42);
        var req = PcccHandler.BuildA2(1, 2, 7, BenchFiles.TypeN, 0, 0);
        var rep = PcccHandler.Handle(req, data);
        Assert(rep[0] == 0x4F && rep[1] == 0, "A2 success");
        Assert(rep.Length == 6 && BitConverter.ToInt16(rep, 4) == 42, "A2 data");

        var write = PcccHandler.BuildAA(2, 2, 7, BenchFiles.TypeN, 0, 0, BitConverter.GetBytes((short)99));
        var wrep = PcccHandler.Handle(write, data);
        Assert(wrep[1] == 0, "AA success");
        Assert(data.GetInt(7, BenchFiles.TypeN, 0, 0) == 99, "AA wrote N7");

        var treq = PcccHandler.BuildA2(3, 6, 4, BenchFiles.TypeT, 0, 0);
        var trep = PcccHandler.Handle(treq, data);
        Assert(trep.Length == 10 && trep[1] == 0, "A2 whole T4:0 is 6 data bytes");
        Assert(BitConverter.ToInt16(trep, 6) == 100, "T4:0.PRE");
    }

    private static void TestAbMasked()
    {
        var data = new DataTableImage();
        data.SetWord(11, BenchFiles.TypeB, 0, 0, 0x0002); // B11:0/1 already set
        // Set B11:0/0 only: mask 0x0001, value 0x0001
        var req = PcccHandler.BuildAB(1, 2, 11, BenchFiles.TypeB, 0, 0, new byte[] { 0x01, 0x00 }, new byte[] { 0x01, 0x00 });
        var rep = PcccHandler.Handle(req, data);
        Assert(rep[1] == 0, "AB success");
        ushort w = data.GetWord(11, BenchFiles.TypeB, 0, 0);
        Assert(w == 0x0003, "AB should set bit 0 and leave bit 1, got 0x" + w.ToString("X4"));
        // Clear bit 0 only
        var req2 = PcccHandler.BuildAB(2, 2, 11, BenchFiles.TypeB, 0, 0, new byte[] { 0x01, 0x00 }, new byte[] { 0x00, 0x00 });
        PcccHandler.Handle(req2, data);
        w = data.GetWord(11, BenchFiles.TypeB, 0, 0);
        Assert(w == 0x0002, "AB should clear bit 0 only, got 0x" + w.ToString("X4"));
    }

    private static void TestS2ZeroedAfterDownload()
    {
        // Bench (captures/bench-download-pre-20261123.md): after a download, S2 byte 0
        // (S2:0 flags) and bytes 8, 9 (S2:4 free-running clock) read 0. Neighboring
        // bytes, including S2:0 high and S2:1 mode, stay as they were (mode is then
        // set separately). This is the same clear DownloadController runs at 0x52 commit.
        var data = new DataTableImage();
        data.SetWord(2, BenchFiles.TypeS, 0, 0, 0xA5E4); // byte 0 = 0xE4, byte 1 = 0xA5
        data.SetWord(2, BenchFiles.TypeS, 1, 0, BenchFiles.RemoteRunS21); // 0x0026, bytes 2-3
        data.SetWord(2, BenchFiles.TypeS, 3, 0, 0x1111); // bytes 6-7, must stay
        data.SetWord(2, BenchFiles.TypeS, 4, 0, 0xBEEF); // bytes 8-9, clock
        data.SetWord(2, BenchFiles.TypeS, 5, 0, 0x2222); // bytes 10-11, must stay
        data.SetWord(2, BenchFiles.TypeS, 6, 0, 0x3333);
        data.ZeroS2RuntimeAfterDownload();
        Assert(data.GetWord(2, BenchFiles.TypeS, 0, 0) == 0xA500, "S2:0 low byte (flags) must clear, high byte kept, got 0x" + data.GetWord(2, BenchFiles.TypeS, 0, 0).ToString("X4"));
        Assert(data.GetWord(2, BenchFiles.TypeS, 1, 0) == BenchFiles.RemoteRunS21, "S2:1 mode must be left alone");
        Assert(data.GetWord(2, BenchFiles.TypeS, 3, 0) == 0x1111, "S2:3 must be left alone");
        Assert(data.GetWord(2, BenchFiles.TypeS, 4, 0) == 0, "S2:4 clock (bytes 8, 9) must read 0, got 0x" + data.GetWord(2, BenchFiles.TypeS, 4, 0).ToString("X4"));
        Assert(data.GetWord(2, BenchFiles.TypeS, 5, 0) == 0x2222, "S2:5 must be left alone");
        Assert(data.GetWord(2, BenchFiles.TypeS, 6, 0) == 0x3333, "S2:6 must be left alone");
    }

    private static void TestRefuseDownload()
    {
        var data = new DataTableImage();
        foreach (byte fnc in new byte[] { 0x80, 0x88, 0xA9, 0x11, 0x12, 0x52, 0x8F })
        {
            var req = PcccHandler.BuildReq(PcccHandler.CmdTyped, 1, fnc, new List<byte>());
            var rep = PcccHandler.Handle(req, data);
            Assert(rep[1] != 0, "FNC 0x" + fnc.ToString("X2") + " should be refused in v1");
        }
    }

    private static void TestEnipA2()
    {
        using var host = NewHostPaused();
        host.Data.SetWord(7, BenchFiles.TypeN, 0, 0, 123);
        host.Start(IPAddress.Loopback, 0, 0, startScanner: false);
        using var c = LoopbackClient.Connect("127.0.0.1", host.Enip!.Port);
        c.ForwardOpen();
        var bytes = c.ReadA2(7, BenchFiles.TypeN, 0, 0, 2);
        Assert(bytes.Length == 2 && BitConverter.ToInt16(bytes, 0) == 123, "connected A2 N7");
        var t = c.ReadA2(4, BenchFiles.TypeT, 0, 0, 6);
        Assert(t.Length == 6, "T4:0 whole element");
        Assert(BitConverter.ToInt16(t, 2) == 100, "T4:0.PRE via ENIP");
    }

    private static void TestEnipAb()
    {
        using var host = NewHostPaused();
        host.Data.SetWord(3, BenchFiles.TypeB, 0, 0, 0x0002);
        host.Start(IPAddress.Loopback, 0, 0, startScanner: false);
        using var c = LoopbackClient.Connect("127.0.0.1", host.Enip!.Port);
        c.ForwardOpen();
        c.WriteAB(3, BenchFiles.TypeB, 0, 0, new byte[] { 0x01, 0x00 }, new byte[] { 0x01, 0x00 });
        var b = c.ReadA2(3, BenchFiles.TypeB, 0, 0, 2);
        Assert(BitConverter.ToUInt16(b, 0) == 0x0003, "B3 after AB, got 0x" + BitConverter.ToUInt16(b, 0).ToString("X4"));
        c.WriteAA(7, BenchFiles.TypeN, 0, 0, BitConverter.GetBytes((short)55));
        var n = c.ReadA2(7, BenchFiles.TypeN, 0, 0, 2);
        Assert(BitConverter.ToInt16(n, 0) == 55, "N7 after AA");
    }

    private static void TestAdminForce()
    {
        using var host = NewHostPaused();
        host.Start(IPAddress.Loopback, 0, 0, startScanner: false);
        using var http = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{host.Admin!.Port}/") };
        var health = http.GetStringAsync("health").GetAwaiter().GetResult();
        Assert(health.Contains("\"ok\":true", StringComparison.Ordinal), "health");
        var content = new StringContent("{\"bit\":2,\"value\":true}", Encoding.UTF8, "application/json");
        var resp = http.PostAsync("force/input", content).GetAwaiter().GetResult();
        resp.EnsureSuccessStatusCode();
        var body = resp.Content.ReadAsStringAsync().GetAwaiter().GetResult();
        using var doc = JsonDocument.Parse(body);
        Assert(doc.RootElement.GetProperty("ok").GetBoolean(), "force ok");
        Assert((doc.RootElement.GetProperty("mask").GetInt32() & 4) != 0, "mask bit 2");
        http.PostAsync("force/input/clear", new StringContent("{}")).GetAwaiter().GetResult();
    }

    private static void TestRefuseAnyBind()
    {
        var host = NewHostPaused();
        bool threw = false;
        try { host.Start(IPAddress.Any, 44818, 17631, startScanner: false); }
        catch (InvalidOperationException) { threw = true; }
        Assert(threw, "0.0.0.0 must be refused");
    }

    private static void RunLibPlcTagIfPresent()
    {
        string? so = LibPlcTagNative.FindLibrary();
        if (so is null)
        {
            Console.WriteLine("  skip  libplctag integration (no libplctag.so on this box; set LIBPLCTAG_SO to run it)");
            return;
        }
        Run("libplctag read/write B3 N7 T4 on loopback", () => LibPlcTagNative.RunAgainst(so, SlcPath()));
        Run("libplctag I:1.0 / I:3.2 / O:2.0 reach expansion slot data (element = slot)", () => LibPlcTagNative.RunExpansionAgainst(so, SlcPath(), SlotsLayout()));
    }


    // ---- Rung-change download parity (download-spec.md section 10) ----
    private const string AddedRung = "XIC B3:0/15 OTE B3:0/14";

    private static string R4Upload() => FindDir("rev4", "plc-upload-20261123b") ?? throw new FixtureMissingException("r4 upload fixture not found");

    private static (EmulatorHost Host, DownloadController Dl) NewDownloadHost(string upload)
    {
        var host = EmulatorHost.FromSlc(upload);
        host.Download = new DownloadController(host, upload, enabled: true);
        return (host, host.Download);
    }

    private static List<(int File, int Type, byte[] Bytes)> R4WithAddedRung(string r4)
    {
        var p = LadderApi.LoadUpload(r4);
        LadderDocument.InsertRung(p, 2, p.File(2).Rungs.Count, SlcFormat.ParseRungText(AddedRung), "emulator test rung");
        var img = LadderApi.BuildDownloadImage(p, r4, false, true);
        return img.Files.Select(f => (f.File, f.Type, f.Bytes.ToArray())).ToList();
    }

    private static List<(int File, int Type, byte[] Bytes)> FolderFiles(string folder)
    {
        var img = LadderApi.BuildDownloadImage(LadderApi.LoadUpload(folder), folder);
        return img.Files.Select(f => (f.File, f.Type, f.Bytes.ToArray())).ToList();
    }

    private static ushort _dlTns = 0x4000;
    private static byte[] Pccc(EmulatorHost h, byte fnc, params byte[] after)
        => PcccHandler.Handle(PcccHandler.BuildReq(PcccHandler.CmdTyped, ++_dlTns, fnc, after.ToList()), h.Data, h.Download);

    /// <summary>The capture-i sequence up to 0x52 (no config rewrite, no 0x12). Returns the 0x52 reply STS.</summary>
    private static byte SendImageTo52(EmulatorHost h, List<(int File, int Type, byte[] Bytes)> files)
    {
        Assert(Pccc(h, 0x80, 0x01)[1] == 0, "0x80 01");
        var sys0 = files.First(f => f.File == 0 && f.Type == 0x02).Bytes;
        var t24 = files.First(f => f.File == 0 && f.Type == 0x24).Bytes;
        var exec = new List<byte> { 2, 12, 0xAA, 0x06, 0x00, 0x63, 0x00, 0x00 };
        exec.AddRange(t24.AsSpan(2, 6).ToArray()); exec.Add(1); exec.Add(0x56);
        var r88 = Pccc(h, 0x88, exec.ToArray());
        Assert(r88[1] == 0 && r88.AsSpan(4).SequenceEqual(new byte[] { 2, 1, 0, 1, 0 }), "0x88 reply " + Convert.ToHexString(r88));
        Assert(Pccc(h, 0x11)[1] == 0, "0x11");
        var len = PcccHandler.BuildAA(++_dlTns, 2, 0, 0x02, 0x23, 0, BitConverter.GetBytes((ushort)sys0.Length));
        Assert(PcccHandler.Handle(len, h.Data, h.Download)[1] == 0, "SYS 0 length write");
        foreach (var (file, type, bytes) in files)
            for (int off = 0; off < bytes.Length; off += 80)
            {
                int n = Math.Min(80, bytes.Length - off);
                var w = PcccHandler.BuildAA(++_dlTns, (byte)n, file, type, off / 2, 0, bytes.AsSpan(off, n));
                var r = PcccHandler.Handle(w, h.Data, h.Download);
                Assert(r[1] == 0, $"0xAA file {file} type 0x{type:X2} @{off}");
            }
        return Pccc(h, 0x52)[1];
    }

    private static byte[] ReadAll(EmulatorHost h, int file, int type, int length)
    {
        var o = new List<byte>();
        for (int off = 0; off < length; off += 80)
        {
            int n = Math.Min(80, length - off);
            var r = PcccHandler.Handle(PcccHandler.BuildA2(++_dlTns, (byte)n, file, type, off / 2, 0), h.Data, h.Download);
            Assert(r[1] == 0, $"read file {file} type 0x{type:X2} @{off}");
            o.AddRange(r.AsSpan(4).ToArray());
        }
        return o.ToArray();
    }

    private static void FinishAndRun(EmulatorHost h)
    {
        Assert(Pccc(h, 0x12)[1] == 0, "0x12");
        Assert(Pccc(h, 0x80, 0x06)[1] == 0, "0x80 06 after a committed download");
        Assert((h.Data.GetWord(2, BenchFiles.TypeS, 1, 0) & 0x1F) == 0x06, "Remote Run");
    }

    private static int FolderRungCount(string folder) => LadderApi.LoadUpload(folder).File(2).Rungs.Count;

    private static int Word(byte[] b, int off) => b[off] | (b[off + 1] << 8);

    private static void TestIntegrityR4()
    {
        var r4 = R4Upload();
        var files = FolderFiles(r4);
        var st = files.ToDictionary(f => (f.File, f.Type), f => f.Bytes);
        var sys0 = st[(0, 0x02)];
        Assert(Sys0Image.DeriveSeed(sys0) == Sys0Image.BenchSeed, "r4 seed 0x" + Sys0Image.DeriveSeed(sys0).ToString("X4"));
        var p = DownloadController.CheckProgramIntegrity(sys0, st);
        Assert(p.Count == 0, string.Join("; ", p));
    }

    private static void TestDownloadRungGrowShrink()
    {
        var r4 = R4Upload();
        var (h, dl) = NewDownloadHost(r4);
        using var _ = h;
        var orig = FolderFiles(r4);
        int lad2 = orig.First(f => f.File == 2 && f.Type == 0x22).Bytes.Length;
        var grown = R4WithAddedRung(r4);
        var g2 = grown.First(f => f.File == 2 && f.Type == 0x22).Bytes;
        Assert(g2.Length > lad2, $"LAD 2 should grow ({lad2} -> {g2.Length})");
        var gsys = grown.First(f => f.Type == 0x02).Bytes;
        Assert(Word(gsys, 0x2A) != Word(orig.First(f => f.Type == 0x02).Bytes, 0x2A), "checksum should change");
        byte sts = SendImageTo52(h, grown);
        Assert(sts == 0, "grown 0x52 refused: " + string.Join(" | ", dl.Log.TakeLast(4)));
        Assert(ReadAll(h, 0, 0x02, gsys.Length).SequenceEqual(gsys), "SYS 0 read-back = grown SYS 0");
        Assert(ReadAll(h, 2, 0x22, g2.Length).SequenceEqual(g2), "LAD 2 read-back = grown LAD 2");
        var rungs = h.Program.File(2).Rungs;
        Assert(rungs.Count == FolderRungCount(r4) + 1, $"new program has one more LAD 2 rung ({rungs.Count})");
        Assert(LadderApi.Walk(rungs[^1].Elements).Any(w => w.Ins.Mnemonic == "OTE" && w.Ins.Operands[0].Text() == "B3:0/14"), "last rung is the added OTE B3:0/14");
        FinishAndRun(h);
        // Shrink back: original r4 ladder on the grown processor.
        var back = LadderApi.BuildDownloadImage(LadderApi.LoadUpload(r4), r4, false, true).Files.Select(f => (f.File, f.Type, f.Bytes.ToArray())).ToList();
        sts = SendImageTo52(h, back);
        Assert(sts == 0, "shrink 0x52 refused: " + string.Join(" | ", dl.Log.TakeLast(4)));
        var bsys = ReadAll(h, 0, 0x02, gsys.Length);
        Assert(Word(bsys, 0x2A) == 0xBAD3, "restored checksum 0x" + Word(bsys, 0x2A).ToString("X4"));
        Assert(ReadAll(h, 2, 0x22, lad2).SequenceEqual(orig.First(f => f.File == 2 && f.Type == 0x22).Bytes), "LAD 2 back to r4");
        FinishAndRun(h);
        Assert(dl.Downloads == 2, "two downloads committed");
    }

    private static void TestDownloadBadChecksumRefused()
    {
        var r4 = R4Upload();
        var (h, dl) = NewDownloadHost(r4);
        using var _ = h;
        var grown = R4WithAddedRung(r4);
        var sys0 = grown.First(f => f.Type == 0x02).Bytes;
        sys0[0x2A] ^= 0x01;
        byte sts = SendImageTo52(h, grown);
        Assert(sts != 0, "corrupted checksum must be refused");
        Assert(dl.Failed, "download marked failed");
        Assert(dl.Log.Any(l => l.Contains("program checksum")), "log names the checksum: " + string.Join(" | ", dl.Log.TakeLast(3)));
        Assert(Pccc(h, 0x12)[1] == 0, "0x12 after refusal");
        Assert(Pccc(h, 0x80, 0x06)[1] != 0, "Run refused after a failed download");
        Assert((h.Data.GetWord(2, BenchFiles.TypeS, 1, 0) & 0x1F) == 0x01, "stays Remote Program");
        Assert(Word(ReadAll(h, 0, 0x02, sys0.Length), 0x2A) == 0xBAD3, "processor still holds r4 (0xBAD3)");
        Assert(dl.Downloads == 0, "nothing committed");
    }

    private static void TestDownloadBadLadTailRefused()
    {
        var r4 = R4Upload();
        var (h, dl) = NewDownloadHost(r4);
        using var _ = h;
        var grown = R4WithAddedRung(r4);
        var sys0 = grown.First(f => f.Type == 0x02).Bytes;
        var lad2 = Sys0Image.EntryOffsets(sys0).First(e => e.Entry.File == 2 && e.Entry.Type == 0x22);
        sys0[lad2.Offset + 8] ^= 0x01; // tail word (entry bytes 8-9)
        int c = Sys0Image.ProgramChecksum(sys0, Sys0Image.BenchSeed);
        sys0[0x2A] = (byte)c; sys0[0x2B] = (byte)(c >> 8);
        Assert(SendImageTo52(h, grown) != 0, "bad LAD tail must be refused");
        Assert(dl.Log.Any(l => l.Contains("LAD 2 tail")), "log names the LAD tail: " + string.Join(" | ", dl.Log.TakeLast(3)));
        Assert(h.Data.GetWord(2, BenchFiles.TypeS, 6, 0) == 0x0012, "bench parity (12:06 ET): bad LAD tail -> major fault 0x0012");
    }

    // ---- File-set changes (download-spec.md sections 12-13; captures 20261123-rslogix-download-lad4*.pcapng) ----
    private static string CaptureImage(string tag) => FixturePaths.Candidates(
            Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "data", "fixtures", "rslogix-" + tag)),
            Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "data", "fixtures", "rslogix-" + tag)),
            FixturePaths.Bench(Path.Combine("emulator/data/fixtures", "rslogix-" + tag))
          ).FirstOrDefault(Directory.Exists) ?? throw new FixtureMissingException("capture image fixture rslogix-" + tag + " not found");

    /// <summary>Files of an image folder, SYS 0 first, then the rest in SYS 0 directory order (as RSLogix writes them).</summary>
    private static List<(int File, int Type, byte[] Bytes)> ImageFolder(string dir)
    {
        var sys0 = File.ReadAllBytes(Path.Combine(dir, "file00_type02_sys.bin"));
        var l = new List<(int, int, byte[])> { (0, 0x02, sys0) };
        foreach (var e in BinaryCodec.ParseDirectory(sys0).Where(e => e.Size > 0 && e.Type != 0x02))
            l.Add((e.File, e.Type, File.ReadAllBytes(Directory.GetFiles(dir, $"file{e.File:00}_type{e.Type:X2}_*.bin").Single())));
        return l;
    }

    private static byte ReadSts(EmulatorHost h, int file, int type, int n = 2)
        => PcccHandler.Handle(PcccHandler.BuildA2(++_dlTns, (byte)n, file, type, 0, 0), h.Data, h.Download)[1];

    private static void TestRslogixLad4RoundTrip()
    {
        var r4 = R4Upload();
        var (h, dl) = NewDownloadHost(r4);
        using var _ = h;
        Assert(ReadSts(h, 4, 0x22) != 0, "r4 has no LAD 4");
        var lad4 = ImageFolder(CaptureImage("lad4"));
        Assert(lad4.Count == 31, "31 files in the LAD 4 capture image");
        Assert(SendImageTo52(h, lad4) == 0, "LAD 4 0x52 refused: " + string.Join(" | ", dl.Log.TakeLast(4)));
        Assert(dl.Log.Any(l => l.Contains("file set rebuilt") && l.Contains("+[file 4 type 0x22]")), "log: file set rebuilt +LAD 4");
        var s = ReadAll(h, 0, 0x02, 422);
        Assert(Word(s, 0x2A) == 0x44E6, "checksum 0x" + Word(s, 0x2A).ToString("X4"));
        Assert(ReadAll(h, 4, 0x22, 8).SequenceEqual(new byte[] { 0x00, 0x06, 0x01, 0x65, 0x08, 0x00, 0x0C, 0x02 }), "LAD 4 read-back");
        Assert(h.Program.Files.Any(f => f.Number == 4), "new program has LAD 4");
        FinishAndRun(h);
        var back = ImageFolder(CaptureImage("lad4-restore-r4"));
        Assert(SendImageTo52(h, back) == 0, "restore 0x52 refused: " + string.Join(" | ", dl.Log.TakeLast(4)));
        Assert(dl.Log.Any(l => l.Contains("-[file 4 type 0x22]")), "log: LAD 4 removed");
        Assert(Word(ReadAll(h, 0, 0x02, 412), 0x2A) == 0xBAD3, "restored 0xBAD3");
        Assert(ReadSts(h, 4, 0x22) != 0, "LAD 4 gone after restore");
        Assert(!h.Program.Files.Any(f => f.Number == 4), "program has no LAD 4");
        FinishAndRun(h);
        Assert(dl.Downloads == 2, "two downloads committed");
    }

    private static void TestRslogixN9RoundTrip()
    {
        var r4 = R4Upload();
        var (h, dl) = NewDownloadHost(r4);
        using var _ = h;
        Assert(h.Data.FileLength(9, 0x89) == 0, "r4 has no N9");
        Assert(SendImageTo52(h, ImageFolder(CaptureImage("n9"))) == 0, "N9 0x52 refused: " + string.Join(" | ", dl.Log.TakeLast(4)));
        Assert(Word(ReadAll(h, 0, 0x02, 412), 0x2A) == 0xBE8D, "checksum 0xBE8D");
        Assert(h.Data.FileLength(9, 0x89) == 2, "N9 is 2 B");
        Assert(ReadSts(h, 9, 0x89) == 0, "N9 readable over PCCC");
        FinishAndRun(h);
        Assert(SendImageTo52(h, ImageFolder(CaptureImage("n9-restore-r4"))) == 0, "restore 0x52 refused: " + string.Join(" | ", dl.Log.TakeLast(4)));
        Assert(Word(ReadAll(h, 0, 0x02, 412), 0x2A) == 0xBAD3, "restored 0xBAD3");
        Assert(h.Data.FileLength(9, 0x89) == 0 && ReadSts(h, 9, 0x89) != 0, "N9 gone after restore");
        FinishAndRun(h);
    }

    private static void TestRslogixN7GrowRoundTrip()
    {
        var r4 = R4Upload();
        var (h, dl) = NewDownloadHost(r4);
        using var _ = h;
        Assert(h.Data.FileLength(7, 0x89) == 2, "r4 N7 is 2 B");
        Assert(SendImageTo52(h, ImageFolder(CaptureImage("n7grow"))) == 0, "N7GROW 0x52 refused: " + string.Join(" | ", dl.Log.TakeLast(4)));
        Assert(Word(ReadAll(h, 0, 0x02, 412), 0x2A) == 0xA94B, "checksum 0xA94B");
        Assert(h.Data.FileLength(7, 0x89) == 10, "N7 is 10 B");
        Assert(ReadSts(h, 7, 0x89, 10) == 0, "N7 10 B readable over PCCC");
        Assert(dl.Log.Any(l => l.Contains("resized [7/0x89 2->10 B]")), "log: N7 resized");
        FinishAndRun(h);
        Assert(SendImageTo52(h, ImageFolder(CaptureImage("n7grow-restore-r4"))) == 0, "restore 0x52 refused: " + string.Join(" | ", dl.Log.TakeLast(4)));
        Assert(Word(ReadAll(h, 0, 0x02, 412), 0x2A) == 0xBAD3, "restored 0xBAD3");
        Assert(h.Data.FileLength(7, 0x89) == 2, "N7 back to 2 B");
        FinishAndRun(h);
    }

    private static void TestRslogixNewSlotRoundTrip()
    {
        var r4 = R4Upload();
        var (h, dl) = NewDownloadHost(r4);
        using var _ = h;
        Assert(h.Data.FileLength(13, 0x89) == 0, "r4 has no N13");
        Assert(SendImageTo52(h, ImageFolder(CaptureImage("newslot"))) == 0, "NEWSLOT 0x52 refused: " + string.Join(" | ", dl.Log.TakeLast(4)));
        Assert(Word(ReadAll(h, 0, 0x02, 422), 0x2A) == 0x38D2, "checksum 0x38D2");
        Assert(h.Data.FileLength(13, 0x89) == 2 && ReadSts(h, 13, 0x89) == 0, "N13 readable");
        FinishAndRun(h);
        Assert(SendImageTo52(h, ImageFolder(CaptureImage("newslot-restore-r4"))) == 0, "restore 0x52 refused: " + string.Join(" | ", dl.Log.TakeLast(4)));
        Assert(Word(ReadAll(h, 0, 0x02, 412), 0x2A) == 0xBAD3, "restored 0xBAD3");
        Assert(h.Data.FileLength(13, 0x89) == 0 && ReadSts(h, 13, 0x89) != 0, "N13 gone after restore");
        FinishAndRun(h);
    }

    private static void TestBuilderResizeImagesAccepted()
    {
        var r4 = R4Upload();
        foreach (var (what, chk) in new[] { ("n7grow", 0xA94B), ("newslot", 0x38D2) })
        {
            var (h, dl) = NewDownloadHost(r4);
            using var _ = h;
            var img = LayoutImage(r4, what);
            var cap = ImageFolder(CaptureImage(what)).ToDictionary(f => (f.File, f.Type), f => f.Bytes);
            foreach (var f in img.Where(f => f.Type is 0x02 or 0x24 or 0x22 or 0x85 or 0x89 or 0x8A))
                Assert(cap.TryGetValue((f.File, f.Type), out var c) && c.SequenceEqual(f.Bytes), $"{what}: builder file {f.File} type 0x{f.Type:X2} = RSLogix capture");
            Assert(img.Count == cap.Count, $"{what}: {img.Count} files vs {cap.Count}");
            Assert(SendImageTo52(h, img) == 0, what + " 0x52 refused: " + string.Join(" | ", dl.Log.TakeLast(4)));
            Assert(Word(ReadAll(h, 0, 0x02, img[0].Bytes.Length), 0x2A) == chk, $"{what} checksum");
            FinishAndRun(h);
        }
    }

    private static List<(int File, int Type, byte[] Bytes)> LayoutImage(string r4, string what)
    {
        var p = LadderApi.LoadUpload(r4);
        if (what == "lad4") p.Files.Add(new ProgramFile(4, "SEEDTEST", Array.Empty<Rung>(), hasEndRung: true));
        else if (what == "n7grow") { while (p.Data["N7"].Words.Count < 5) p.Data["N7"].Words.Add(0); }
        else if (what == "newslot") p.Data["N13"] = new DataFile('N', 13, new[] { 0 });
        else p.Data["N9"] = new DataFile('N', 9, new[] { 0 });
        return LadderApi.BuildDownloadImage(p, r4, false, true, true).Files.Select(f => (f.File, f.Type, f.Bytes.ToArray())).ToList();
    }

    private static void TestBuilderLayoutImagesAccepted()
    {
        var r4 = R4Upload();
        foreach (var (what, chk) in new[] { ("lad4", 0x44E6), ("n9", 0xBE8D) })
        {
            var (h, dl) = NewDownloadHost(r4);
            using var _ = h;
            var img = LayoutImage(r4, what);
            var cap = ImageFolder(CaptureImage(what)).ToDictionary(f => (f.File, f.Type), f => f.Bytes);
            foreach (var f in img.Where(f => !DownloadController.IsDataType(f.Type) && f.Type < 0xE0)) // E* function files carry the base upload's run-time values
                Assert(cap.TryGetValue((f.File, f.Type), out var c) && c.SequenceEqual(f.Bytes), $"{what}: builder file {f.File} type 0x{f.Type:X2} = RSLogix capture");
            Assert(img.Count == cap.Count, $"{what}: {img.Count} files vs {cap.Count}");
            Assert(SendImageTo52(h, img) == 0, what + " 0x52 refused: " + string.Join(" | ", dl.Log.TakeLast(4)));
            Assert(Word(ReadAll(h, 0, 0x02, img[0].Bytes.Length), 0x2A) == chk, $"{what} checksum");
            FinishAndRun(h);
        }
    }

    private static void TestChecksumFault0012BenchParity()
    {
        var r4 = R4Upload();
        var (h, dl) = NewDownloadHost(r4);
        using var _ = h;
        var bad = FolderFiles(r4);
        bad.First(f => f.Type == 0x02).Bytes[0x2A] ^= 0x01;
        Assert(SendImageTo52(h, bad) == 0xF0, "0x52 STS 0xF0 as on the bench");
        Assert(h.Data.GetWord(2, BenchFiles.TypeS, 6, 0) == 0x0012, "S2:6 = 0x0012");
        Assert(h.Data.GetWord(2, BenchFiles.TypeS, 1, 0) == 0x2021, "S2:1 = 0x2021, got 0x" + h.Data.GetWord(2, BenchFiles.TypeS, 1, 0).ToString("X4"));
        Assert(Pccc(h, 0x12)[1] == 0, "0x12");
        Assert(Pccc(h, 0x80, 0x06)[1] != 0, "Run refused while faulted");
        Assert(SendImageTo52(h, FolderFiles(r4)) == 0, "a good R4 download is accepted");
        Assert(Pccc(h, 0x12)[1] == 0, "0x12 after the good download");
        Assert(h.Data.GetWord(2, BenchFiles.TypeS, 6, 0) == 0 && (h.Data.GetWord(2, BenchFiles.TypeS, 1, 0) & 0x2000) == 0, "fault cleared by the download");
    }

    private static void TestLayoutBadChecksumRefused()
    {
        var r4 = R4Upload();
        var (h, dl) = NewDownloadHost(r4);
        using var _ = h;
        var img = LayoutImage(r4, "lad4");
        img[0].Bytes[0x2A] ^= 0x01;
        Assert(SendImageTo52(h, img) != 0, "corrupted checksum must be refused");
        Assert(dl.Log.Any(l => l.Contains("program checksum")), "log names the checksum");
        Assert(Pccc(h, 0x12)[1] == 0, "0x12");
        Assert(Pccc(h, 0x80, 0x06)[1] != 0, "Run refused after a failed download");
        Assert(Word(ReadAll(h, 0, 0x02, 412), 0x2A) == 0xBAD3 && ReadSts(h, 4, 0x22) != 0, "still r4, no LAD 4");
    }

    private static void TestLayoutBad24Refused()
    {
        var r4 = R4Upload();
        var (h, dl) = NewDownloadHost(r4);
        using var _ = h;
        var img = LayoutImage(r4, "lad4");
        var sys0 = img[0].Bytes;
        var t24 = img.First(f => f.Type == 0x24).Bytes;
        t24[8] ^= 0x02; // 0x24 word 4 (end of the section-5 files); tail and checksum recomputed so only the layout rule fails
        var e24 = Sys0Image.EntryOffsets(sys0).First(e => e.Entry.File == 0 && e.Entry.Type == 0x24);
        int tail = Sys0Image.ArcWordSwapped(t24);
        sys0[e24.Offset + 8] = (byte)tail; sys0[e24.Offset + 9] = (byte)(tail >> 8);
        int c = Sys0Image.ProgramChecksum(sys0, Sys0Image.BenchSeed); sys0[0x2A] = (byte)c; sys0[0x2B] = (byte)(c >> 8);
        var bad = img;
        Assert(SendImageTo52(h, bad) != 0, "broken 0x24 word must be refused");
        Assert(dl.Log.Any(l => l.Contains("layout") || l.Contains("0x24")), "log names the layout rule: " + string.Join(" | ", dl.Log.TakeLast(3)));
    }

    // --- Online edit handshake (captures g insert, g2 delete; FNC 0xA9 to file 0 type 0x65) ---
    private static byte[] A9(EmulatorHost h, params byte[] data)
    {
        var after = new List<byte> { (byte)data.Length, 0x00, 0x65, 0x00 };
        after.AddRange(data);
        return PcccHandler.Handle(PcccHandler.BuildReq(PcccHandler.CmdTyped, ++_dlTns, 0xA9, after), h.Data, h.Download);
    }

    // Exact bytes observed in the bench captures (pccc-decode.md "Online edit").
    private static readonly byte[] EdOpen   = { 0x01, 0x01, 0x01, 0x00, 0x11, 0x00 };
    private static readonly byte[] EdClose  = { 0x01, 0x01, 0x01, 0x00, 0x12, 0x00 };
    private static readonly byte[] EdTest   = { 0x01, 0x01, 0x01, 0x00, 0x14, 0x00 };
    private static readonly byte[] EdAsm    = { 0x01, 0x01, 0x01, 0x00, 0x0A, 0x02, 0x27, 0xF7 };
    private static readonly byte[] EdInsert = { 0x01, 0x01, 0x02, 0x03, 0x90, 0x1A, 0x04, 0x00, 0x16, 0x00, 0x5A, 0x06, 0x89, 0x2F, 0x16, 0x00, 0x39, 0x08, 0x01, 0x03, 0xB0, 0x4F, 0x0F, 0x00, 0x2F, 0x08, 0x01, 0x03, 0xB0, 0x4F, 0x0E, 0x00, 0x6D, 0x02, 0x31, 0x59 };
    private static readonly byte[] EdDelete = { 0x01, 0x01, 0x02, 0x03, 0x1D, 0x04, 0x04, 0x00, 0x01, 0x00, 0x6D, 0x02, 0x0E, 0x66 };

    private static void TestOnlineEditHandshake()
    {
        var r4 = R4Upload();
        var (h, dl) = NewDownloadHost(r4);
        using var _ = h;
        // Bench starts in Remote Run (S2:1 0x0026), S2:6 = 0.
        Assert((h.Data.GetWord(2, BenchFiles.TypeS, 1, 0) & 0x1F) == 0x06, "starts in Remote Run");
        Assert(h.Data.GetWord(2, BenchFiles.TypeS, 6, 0) == 0, "no fault at start");

        // Accept burst: open, rung image (insert), close.
        Assert(A9(h, EdOpen)[1] == 0, "Accept open STS 0");
        Assert(A9(h, EdInsert)[1] == 0, "Accept rung image STS 0");
        Assert(A9(h, EdClose)[1] == 0, "Accept close STS 0");
        Assert(dl.Online.EditsPending && dl.Online.Accepts == 1, "one Accept, edits pending");

        // Test burst.
        Assert(A9(h, EdOpen)[1] == 0, "Test open STS 0");
        Assert(A9(h, EdTest)[1] == 0, "Test middle STS 0");
        Assert(A9(h, EdClose)[1] == 0, "Test close STS 0");
        Assert(dl.Online.State == OnlineEditController.EditState.Testing && dl.Online.Tests == 1, "testing");

        // Assemble burst.
        Assert(A9(h, EdOpen)[1] == 0, "Assemble open STS 0");
        Assert(A9(h, EdAsm)[1] == 0, "Assemble middle STS 0");
        Assert(A9(h, EdClose)[1] == 0, "Assemble close STS 0");
        Assert(!dl.Online.EditsPending && dl.Online.Assembles == 1, "assembled, no pending edits");

        // Throughout: still Remote Run, no fault, no mode change (bench g/g2).
        Assert((h.Data.GetWord(2, BenchFiles.TypeS, 1, 0) & 0x1F) == 0x06, "still Remote Run after the edit");
        Assert(h.Data.GetWord(2, BenchFiles.TypeS, 6, 0) == 0, "no fault after the edit");

        // The delete-rung image (g2) is also accepted as an Accept body.
        Assert(A9(h, EdOpen)[1] == 0, "delete open STS 0");
        Assert(A9(h, EdDelete)[1] == 0, "delete rung image STS 0");
        Assert(A9(h, EdClose)[1] == 0, "delete close STS 0");
        Assert(dl.Online.Accepts == 2, "two Accept bursts total");
    }

    private static void TestOnlineEditRefusals()
    {
        var r4 = R4Upload();
        var (h, dl) = NewDownloadHost(r4);
        using var _ = h;

        // Unknown control word (Untest / Cancel were never captured): refused, stays unproven/disabled.
        Assert(A9(h, EdOpen)[1] == 0, "open");
        Assert(A9(h, new byte[] { 0x01, 0x01, 0x01, 0x00, 0x1D, 0x00 })[1] != 0, "unknown control word refused");
        // Close without a middle also refused.
        Assert(A9(h, EdClose)[1] != 0, "close with no middle refused");

        // Wrong target file/type refused.
        var (h2, _d2) = NewDownloadHost(r4); using var __ = h2;
        var wrong = new List<byte> { (byte)EdOpen.Length, 0x00, 0x66, 0x00 }; wrong.AddRange(EdOpen);
        Assert(PcccHandler.Handle(PcccHandler.BuildReq(PcccHandler.CmdTyped, ++_dlTns, 0xA9, wrong), h2.Data, h2.Download)[1] != 0, "type 0x66 target refused");

        // Online edit in Remote Program is refused (bench never changed mode for edits).
        var (h3, _d3) = NewDownloadHost(r4); using var ___ = h3;
        Assert(Pccc(h3, 0x80, 0x01)[1] == 0, "to Program");
        Assert(A9(h3, EdOpen)[1] != 0, "online edit refused in Program mode");

        // Close before open is refused.
        var (h4, _d4) = NewDownloadHost(r4); using var ____ = h4;
        Assert(A9(h4, EdClose)[1] != 0, "close before open refused");
    }


    private static EmulatorHost NewHostPaused()
    {
        var host = EmulatorHost.FromSlc(SlcPath());
        return host;
    }

    private static void Assert(bool cond, string msg)
    {
        if (cond) return;
        if (FixtureMissingException.IsFixtureMessage(msg)) throw new FixtureMissingException(msg);
        throw new Exception(msg);
    }
}

/// <summary>Thrown by fixture locators when a bench or station program file is not in this tree. Run counts it as SKIP.</summary>
sealed class FixtureMissingException : Exception
{
    public FixtureMissingException(string message) : base(message) { }

    public static bool IsFixtureMessage(string msg) =>
        msg.Contains("fixture not found", StringComparison.OrdinalIgnoreCase)
        || msg.Contains("SLC not present", StringComparison.OrdinalIgnoreCase)
        || msg.Contains("sample not present", StringComparison.OrdinalIgnoreCase);

    public static bool LooksLikeMissingFixture(Exception ex)
    {
        if (IsFixtureMessage(ex.Message) && ex is not InvalidDataException) return true;
        // A loader that cannot open a missing bench or station program file (path under data/fixtures or a box fixture folder).
        if (ex is FileNotFoundException fnf && fnf.FileName is { } f && (f.Contains("fixtures") || f.Contains("BENCH_R0"))) return true;
        if (ex is DirectoryNotFoundException && ex.Message.Contains("fixtures")) return true;
        return false;
    }
}
