using System.Net;
using System.Text;
using System.Text.Json;
using Studio500.Ladder;
using Studio500Emulator;

namespace Studio500Emulator.Tests;

public static partial class Program
{
    private static void RunClearProcessorMemoryTests()
    {
        Run("Clear Processor Memory in Program yields the 4:08 layout (SYS0/SYS1/LAD2 END, O0-N7, no F8/B10-B12, Remote Program)", TestClearMemoryInProgram);
        Run("Clear Processor Memory in Run is refused and leaves the program and data files unchanged", TestClearMemoryInRunRefused);
        Run("PCCC upload after a host-API clear returns the cleared data files and LAD 2 END only", TestClearMemoryUploadLayout);
        Run("Cleared SYS 0 directory = source/ML1100.RSS compiled directory; LAD 2 = its END-only file; checks pass", TestClearedImageMatchesMl1100Rss);
        Run("Clear, then full upload over EtherNet/IP with the suite's PlcImageBackup.Run: cleared layout, every 0xA2 STS 0", TestClearThenSuiteUpload);
        Run("Clear, then re-download BENCH_R0 R4: commits, runs, uploads byte-identical to R4", TestClearThenRedownloadR4);
        Run("Clear R4 in the emulator, then PlcImageBackup upload is byte-identical to the 5:08 PM bench after-clear files (SYS 0 checksum 0xAA91)", TestClearR4MatchesBenchAfterClear);
        Run("PCCC clear over EtherNet/IP with the captured bytes (0F 80 01, 0F 57, 0F 82 FF FF): replies byte-identical to frames 7427/7434/7436, then PlcImageBackup upload is cleared, then R4 re-download", TestPcccClearCapturedSequence);
        Run("0F 57 refused (STS 0x10, nothing cleared) in Run, with a data byte, with the edit resource held, and without --allow-download", TestPcccClearRefusals);
    }

    private static void TestClearMemoryInProgram()
    {
        RequireTemplate();
        using var host = NewHostPaused();
        Assert(host.Data.FileLength(8, BenchFiles.TypeF) > 0, "precondition: BENCH image has F8");
        host.SetProcessorMode(EmulatorHost.FaceplateMode.RemoteProgram);
        using var doc = JsonDocument.Parse(host.ClearProcessorMemory());
        Assert(doc.RootElement.GetProperty("ok").GetBoolean(), "clear ok: " + doc.RootElement.ToString());
        Assert((host.Data.GetWord(2, BenchFiles.TypeS, 1, 0) & 0x1F) == DownloadController.ProgramLow, "mode is Remote Program");
        Assert(!host.Engine.RunEnabled, "scanning off in Program after clear");
        AssertLayoutCleared(host);
        // Admin endpoint, same path the suite will call.
        host.SetProcessorMode(EmulatorHost.FaceplateMode.RemoteRun);
        // reload a full image first
        using var host2 = NewHostPaused();
        host2.SetProcessorMode(EmulatorHost.FaceplateMode.RemoteProgram);
        host2.Start(IPAddress.Loopback, 0, 0, startScanner: false);
        using var http = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{host2.Admin!.Port}/") };
        var resp = http.PostAsync("memory/clear", new StringContent("{}", Encoding.UTF8, "application/json")).GetAwaiter().GetResult();
        Assert(resp.IsSuccessStatusCode, "POST /memory/clear status " + (int)resp.StatusCode);
        var body = resp.Content.ReadAsStringAsync().GetAwaiter().GetResult();
        using var httpDoc = JsonDocument.Parse(body);
        Assert(httpDoc.RootElement.GetProperty("ok").GetBoolean(), "HTTP clear ok: " + body);
        AssertLayoutCleared(host2);
    }

    private static void TestClearMemoryInRunRefused()
    {
        using var host = NewHostPaused();
        host.SetProcessorMode(EmulatorHost.FaceplateMode.RemoteRun);
        int f8 = host.Data.FileLength(8, BenchFiles.TypeF);
        int files = host.Program.Files.Count;
        using var doc = JsonDocument.Parse(host.ClearProcessorMemory());
        Assert(!doc.RootElement.GetProperty("ok").GetBoolean(), "clear in Run must be refused");
        Assert(host.Data.FileLength(8, BenchFiles.TypeF) == f8, "F8 left in place when clear is refused");
        Assert(host.Program.Files.Count == files, "program files unchanged when clear is refused");
        Assert((host.Data.GetWord(2, BenchFiles.TypeS, 1, 0) & 0x1F) == DownloadController.RunLow, "still Remote Run");
        // 0F/57 is not treated as a clear (frame UNKNOWN).
        host.SetProcessorMode(EmulatorHost.FaceplateMode.RemoteProgram);
        var r57 = PcccHandler.Handle(PcccHandler.BuildReq(PcccHandler.CmdTyped, 1, 0x57, new List<byte>()), host.Data, host.Download);
        Assert(r57[1] != 0, "0F/57 without an upload image / --allow-download is refused");
        Assert(host.Data.FileLength(8, BenchFiles.TypeF) == f8, "0F/57 must not wipe F8");
    }

    private static void TestClearMemoryUploadLayout()
    {
        RequireTemplate();
        string r4 = R4Upload();
        var (host, _) = NewDownloadHost(r4);
        using (host)
        {
            Assert(host.Download!.HasImageFile(3, 0x22), "precondition: r4 image has LAD 3");
            Assert(Pccc(host, 0x80, 0x01)[1] == 0, "switch to Remote Program");
            using var doc = JsonDocument.Parse(host.ClearProcessorMemory());
            Assert(doc.RootElement.GetProperty("ok").GetBoolean(), "clear ok");
            AssertLayoutCleared(host);
            byte[] end = BinaryCodec.EncodeEndRung();
            var lad2 = PcccHandler.Handle(PcccHandler.BuildA2(2, (byte)end.Length, 2, 0x22, 0, 0), host.Data, host.Download);
            Assert(lad2[1] == 0, "0xA2 LAD 2 STS");
            Assert(lad2.AsSpan(4).SequenceEqual(end), "uploaded LAD 2 is EncodeEndRung, got " + Convert.ToHexString(lad2.AsSpan(4)));
            var lad3 = PcccHandler.Handle(PcccHandler.BuildA2(3, 2, 3, 0x22, 0, 0), host.Data, host.Download);
            Assert(lad3[1] != 0, "0xA2 of LAD 3 after clear must fail");
            var n7 = PcccHandler.Handle(PcccHandler.BuildA2(4, 2, 7, BenchFiles.TypeN, 0, 0), host.Data, host.Download);
            Assert(n7[1] == 0 && n7.Length == 6, "0xA2 N7: 1 element (2 bytes) readable");
            var f8 = PcccHandler.Handle(PcccHandler.BuildA2(5, 4, 8, BenchFiles.TypeF, 0, 0), host.Data, host.Download);
            Assert(f8[1] != 0, "0xA2 F8 after clear must fail");
            var b10 = PcccHandler.Handle(PcccHandler.BuildA2(6, 2, 10, BenchFiles.TypeB, 0, 0), host.Data, host.Download);
            Assert(b10[1] != 0, "0xA2 B10 after clear must fail");
            var s2 = PcccHandler.Handle(PcccHandler.BuildA2(7, (byte)BenchFiles.ClearedS2Bytes, 2, BenchFiles.TypeS, 0, 0), host.Data, host.Download);
            Assert(s2[1] == 0 && s2.Length == 4 + BenchFiles.ClearedS2Bytes, "0xA2 S2 is 66 words");
        }
    }

    private static string Ml1100RssTemplate()
    {
        string[] c =
        FixturePaths.Candidates(
            Studio500.Settings.StudioPaths.Get(Studio500.Settings.StudioPaths.EmulatorTemplateDir) ?? "",
Path.Combine(AppContext.BaseDirectory, "data", "fixtures", "ml1100-rss-template"),
            FixturePaths.Bench("emulator/data/fixtures/ml1100-rss-template"));
        return c.FirstOrDefault(d => d.Length > 0 && Directory.Exists(d)) ?? throw new FixtureMissingException("ml1100-rss-template fixture not found");
    }

    /// <summary>
    /// Clear Processor Memory needs the ML1100 cleared-memory template, which is not in the repository. Skip when it is
    /// missing; when the test finds it (for example a development box fallback) hand it to the emulator through
    /// STUDIO500_EMULATOR_TEMPLATE, since the emulator itself only reads the configured location.
    /// </summary>
    private static void RequireTemplate()
    {
        var t = Ml1100RssTemplate();
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("STUDIO500_EMULATOR_TEMPLATE")))
            Environment.SetEnvironmentVariable("STUDIO500_EMULATOR_TEMPLATE", t);
    }

    private static void TestClearedImageMatchesMl1100Rss()
    {
        RequireTemplate();
        string t = Ml1100RssTemplate();
        var tSys0 = File.ReadAllBytes(Path.Combine(t, "file00_type02_sys.bin"));
        var tT24 = File.ReadAllBytes(Path.Combine(t, "file00_type24_type24.bin"));
        var tLad2 = File.ReadAllBytes(Path.Combine(t, "file02_type22_lad2.bin"));
        Assert(BinaryCodec.EncodeEndRung().AsSpan().SequenceEqual(tLad2), "EncodeEndRung = ML1100.RSS LAD 2 (" + Convert.ToHexString(tLad2) + ")");
        Assert(Sys0Layout.CheckBase(tSys0, tT24).Count == 0, "ML1100.RSS obeys the layout rules: " + string.Join("; ", Sys0Layout.CheckBase(tSys0, tT24)));
        Assert(Word(tT24, 10) == ClearedProcessorMemory.TemplateT24Word5, "template 0x24 word 5");
        var tDir = BinaryCodec.ParseDirectory(tSys0);
        Assert(tDir.Count == ClearedProcessorMemory.Template.Length, "template entry count");
        for (int i = 0; i < tDir.Count; i++)
        {
            var a = tDir[i]; var b = ClearedProcessorMemory.Template[i];
            Assert(a.Section == b.Section && a.Type == b.Type && a.Size == b.Size && a.Addr == b.Addr, $"template entry {i}: RSS {a}, table {b}");
        }
        var (host, _) = NewDownloadHost(R4Upload());
        using (host)
        {
            Assert(Pccc(host, 0x80, 0x01)[1] == 0, "Remote Program");
            using var doc = JsonDocument.Parse(host.ClearProcessorMemory());
            Assert(doc.RootElement.GetProperty("ok").GetBoolean(), "clear ok: " + doc.RootElement);
            var sys0 = host.Download!.TryCopyImageFile(0, 0x02)!;
            var t24 = host.Download.TryCopyImageFile(0, 0x24)!;
            Assert(sys0.Length == tSys0.Length, "cleared SYS 0 length " + sys0.Length);
            Assert(sys0.AsSpan().SequenceEqual(tSys0), "cleared SYS 0 is byte-identical to ML1100.RSS (and to the 5:08 PM bench clear)");
            Assert(t24.AsSpan().SequenceEqual(tT24), "cleared type 0x24 is byte-identical to ML1100.RSS");
            Assert(Word(sys0, 0x2A) == ClearedProcessorMemory.TemplateChecksum, "cleared SYS 0 checksum 0xAA91, got 0x" + Word(sys0, 0x2A).ToString("X4"));
            var dir = BinaryCodec.ParseDirectory(sys0);
            for (int i = 0; i < dir.Count; i++)
                Assert(dir[i].Type == tDir[i].Type && dir[i].Size == tDir[i].Size && dir[i].Addr == tDir[i].Addr, $"cleared entry {i}: {dir[i]} vs RSS {tDir[i]}");
            Console.WriteLine($"        cleared image: SYS 0 {sys0.Length} B, checksum 0x{Word(sys0, 0x2A):X4}, seed 0x{Sys0Image.DeriveSeed(sys0):X4} (ML1100.RSS, not BENCH_R0 0x04EC), 0x24 tail word 0x{Sys0Image.ArcWordSwapped(t24):X4}, image end 0x{Word(t24, 16):X4}");
            var lads = new Dictionary<int, byte[]> { [2] = host.Download.TryCopyImageFile(2, 0x22)! };
            var consist = Sys0Image.CheckConsistent(sys0, t24, lads).Where(q => !q.Contains("is not the BENCH_R0 seed", StringComparison.Ordinal)).ToList();
            Assert(consist.Count == 0, "cleared image consistent except the expected non-BENCH_R0 seed: " + string.Join("; ", consist));
            Assert(Sys0Layout.CheckBase(sys0, t24).Count == 0, "cleared layout: " + string.Join("; ", Sys0Layout.CheckBase(sys0, t24)));
            Assert(!host.Download.HasImageFile(3, 0x22) && !host.Download.HasImageFile(2, 0x61) && !host.Download.HasImageFile(3, 0x6C), "LAD 3, 0x61, 0x6C dropped");
            Assert(host.Download.HasImageFile(0, 0x47) && host.Download.HasImageFile(1, 0x49), "channel config kept");
            // Diagnostic status reports the new checksum.
            var diag = PcccHandler.Handle(PcccHandler.BuildReq(PcccHandler.CmdDiag, 9, PcccHandler.FncDiagStatus, new List<byte>()), host.Data, host.Download);
            Assert(diag[1] == 0 && Word(diag, diag.Length - 5) == Word(sys0, 0x2A), "diag carries the cleared checksum");
            // Clearing an already-cleared processor gives the same image.
            using var again = JsonDocument.Parse(host.ClearProcessorMemory());
            Assert(again.RootElement.GetProperty("ok").GetBoolean(), "second clear ok: " + again.RootElement);
            Assert(host.Download.TryCopyImageFile(0, 0x02)!.AsSpan().SequenceEqual(sys0) && host.Download.TryCopyImageFile(0, 0x24)!.AsSpan().SequenceEqual(t24), "second clear: same SYS 0 and 0x24");
        }
    }

    private static void TestClearThenSuiteUpload()
    {
        RequireTemplate();
        string r4 = R4Upload();
        var (host, dl) = NewDownloadHost(r4);
        string root = Path.Combine(Path.GetTempPath(), "emu-clear-upload-" + Guid.NewGuid().ToString("N")[..8]);
        try
        {
            using (host)
            {
                host.Start(IPAddress.Loopback, 0, 0, startScanner: false);
                int port = host.Enip!.Port;
                Assert(port > 0, "ENIP port bound");
                Assert(Pccc(host, 0x80, 0x01)[1] == 0, "Remote Program");
                var http = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{host.Admin!.Port}/") };
                var resp = http.PostAsync("memory/clear", new StringContent("{}", Encoding.UTF8, "application/json")).GetAwaiter().GetResult();
                var body = resp.Content.ReadAsStringAsync().GetAwaiter().GetResult();
                using (var d = JsonDocument.Parse(body)) Assert(d.RootElement.GetProperty("ok").GetBoolean(), "POST /memory/clear: " + body);
                var bak = Studio500.Core.Plc.PlcImageBackup.Run("127.0.0.1", port, root);
                var names = AssertClearedUploadDir(bak.Directory);
                // PlcImageBackup probes SYS 0 type 0x03 (MicroLogix 1400) first; a 1100 refuses it and the tool falls back to 0x02. That probe is expected.
                var refused = dl.Log.Where(l => l.Contains("refused", StringComparison.Ordinal) && !l.Contains("missing file 0 type 0x03", StringComparison.Ordinal)).ToList();
                Assert(refused.Count == 0, "no refused PCCC during upload: " + string.Join(" | ", refused));
                // The uploaded image is a usable base for a download build (RSLogix-style round trip).
                var p = LadderApi.LoadUpload(bak.Directory);
                var img = LadderApi.BuildDownloadImage(p, bak.Directory);
                Assert(img.Files.Count == names.Count, "download image from the cleared upload: " + img.Files.Count + " files, upload had " + names.Count);
            }
        }
        finally { try { Directory.Delete(root, true); } catch { } }
    }

    /// <summary>Checks a PlcImageBackup folder of a cleared emulator; returns the uploaded file names.</summary>
    private static List<string> AssertClearedUploadDir(string dir)
    {
        var names = Directory.GetFiles(dir, "file*.bin").Select(f => Path.GetFileName(f)!).OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList();
        // PlcImageBackup comes from Studio500.Core (referenced through Studio500.Sim), the same assembly Studio 500 Logic uses.
        var want = new[]
        {
            "file00_type02_sys.bin", "file00_type24_type24.bin", "file02_type22_lad2.bin",
            "file00_type47_t47.bin", "file01_type49_t49.bin", "file00_type60_t60.bin", "file01_type69_t69.bin",
            "file00_type82_O.bin", "file01_type83_I.bin", "file02_type84_S.bin", "file03_type85_B.bin",
            "file04_type86_T.bin", "file05_type87_C.bin", "file06_type88_R.bin", "file07_type89_N.bin",
            "file00_typea1_ta1.bin", "file01_typea2_ta2.bin",
            "file00_typee0_te0.bin", "file01_typee1_te1.bin", "file02_typee9_te9.bin", "file03_typee2_te2.bin",
            "file04_typee3_te3.bin", "file05_typeec_tec.bin",
        }.OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList();
        Assert(names.SequenceEqual(want, StringComparer.OrdinalIgnoreCase), "uploaded files: " + string.Join(", ", names));
        byte[] F(string n) => File.ReadAllBytes(Path.Combine(dir, n));
        Assert(F("file00_type02_sys.bin").Length == 332, "SYS 0 332 B");
        Assert(F("file02_type22_lad2.bin").AsSpan().SequenceEqual(BinaryCodec.EncodeEndRung()), "LAD 2 = END only");
        var sizes = new (string N, int Len)[] { ("O", 8), ("I", 12), ("S", 132), ("B", 2), ("T", 6), ("C", 6), ("R", 6), ("N", 2) };
        foreach (var (n, len) in sizes)
        {
            var f = names.Single(x => x.EndsWith("_" + n + ".bin", StringComparison.Ordinal));
            Assert(F(f).Length == len, $"{f} {F(f).Length} B, want {len}");
        }
        Assert((Word(F("file02_type84_S.bin"), 2) & 0x1F) == DownloadController.ProgramLow, "uploaded S2:1 is Remote Program");
        // Load the upload the way Studio 500 Logic does.
        var p = LadderApi.LoadUpload(dir);
        Assert(p.Files.Count == 1 && p.Files[0].Number == 2 && p.Files[0].Rungs.Count == 0, "uploaded program: LAD 2 with only END");
        var keys = p.Data.Keys.OrderBy(k => k).ToArray();
        Assert(keys.SequenceEqual(new[] { "B3", "C5", "I1", "N7", "O0", "R6", "S2", "T4" }), "uploaded data files: " + string.Join(",", keys));
        Assert(!LadderApi.Verify(p).Any(i => i.Severity == Severity.Error), "uploaded program verifies with no errors");
        return names;
    }

    private static void TestClearThenRedownloadR4()
    {
        RequireTemplate();
        string r4 = R4Upload();
        var (host, dl) = NewDownloadHost(r4);
        using (host)
        {
            Assert(Pccc(host, 0x80, 0x01)[1] == 0, "Remote Program");
            using (var doc = JsonDocument.Parse(host.ClearProcessorMemory()))
                Assert(doc.RootElement.GetProperty("ok").GetBoolean(), "clear ok");
            byte sts = SendImageTo52(host, FolderFiles(r4));
            Assert(sts == 0, "R4 download after clear committed: " + string.Join(" | ", dl.Log.TakeLast(4)));
            FinishAndRun(host);
            Assert(host.Program.Files.Count == 2 && host.Program.FindFile(3) is not null, "LAD 2 and LAD 3 back");
            Assert(host.Data.FileLength(8, BenchFiles.TypeF) == 4 && host.Data.FileLength(12, BenchFiles.TypeB) == 2 && host.Data.FileLength(4, BenchFiles.TypeT) == 60, "F8, B12, T4 (10 timers) back");
            host.Engine.ScanOnce();
            // Upload SYS 0 and the program files; they must equal the R4 fixture.
            var r4Sys0 = File.ReadAllBytes(Directory.GetFiles(r4, "file00_type02_*.bin").Single());
            var probe = PcccHandler.Handle(PcccHandler.BuildA2(1, 2, 0, 0x02, 0x2F, 0), host.Data, host.Download);
            Assert(probe[1] == 0 && Word(probe, 4) == r4Sys0.Length, "SYS 0 size probe = 412");
            Assert(ReadAll(host, 0, 0x02, r4Sys0.Length).AsSpan().SequenceEqual(r4Sys0), "SYS 0 = R4");
            foreach (var (file, type) in new[] { (0, 0x24), (2, 0x22), (3, 0x22), (2, 0x61), (3, 0x6C), (0, 0x47), (1, 0x49) })
            {
                var want = File.ReadAllBytes(Directory.GetFiles(r4, $"file{file:00}_type{type:X2}_*.bin").Single());
                Assert(ReadAll(host, file, type, want.Length).AsSpan().SequenceEqual(want), $"file {file} type 0x{type:X2} = R4");
            }
        }
    }

    private static void AssertLayoutCleared(EmulatorHost host)
    {
        var sizes = host.Data.FileSizes().OrderBy(f => f.File).ThenBy(f => f.Type).ToList();
        var expect = new (int File, int Type, int Len)[]
        {
            (0, BenchFiles.TypeO, BenchFiles.O0Bytes),
            (1, BenchFiles.TypeI, BenchFiles.I1Bytes),
            (2, BenchFiles.TypeS, BenchFiles.ClearedS2Bytes),
            (3, BenchFiles.TypeB, BenchFiles.ClearedB3Bytes),
            (4, BenchFiles.TypeT, BenchFiles.ClearedT4Bytes),
            (5, BenchFiles.TypeC, BenchFiles.ClearedC5Bytes),
            (6, BenchFiles.TypeR, BenchFiles.ClearedR6Bytes),
            (7, BenchFiles.TypeN, BenchFiles.ClearedN7Bytes),
        };
        Assert(sizes.Count == expect.Length, "data file count " + sizes.Count + " [" + string.Join(",", sizes.Select(s => $"{s.File:X}/{s.Type:X2}:{s.Length}")) + "]");
        for (int i = 0; i < expect.Length; i++)
            Assert(sizes[i].File == expect[i].File && sizes[i].Type == expect[i].Type && sizes[i].Length == expect[i].Len,
                $"file {i}: got {sizes[i].File} type 0x{sizes[i].Type:X2} {sizes[i].Length} B, want {expect[i].File} type 0x{expect[i].Type:X2} {expect[i].Len} B");
        Assert(host.Program.Files.Count == 1 && host.Program.Files[0].Number == 2, "only LAD 2");
        Assert(host.Program.Files[0].Rungs.Count == 0 && host.Program.Files[0].HasEndRung, "LAD 2 has only END");
        Assert(host.Data.FileLength(8, BenchFiles.TypeF) == 0, "no F8");
        Assert(host.Data.FileLength(10, BenchFiles.TypeB) == 0, "no B10");
        Assert(host.Data.IoSlotWords(BenchFiles.TypeI, 1) == 0 && host.Data.IoSlotWords(BenchFiles.TypeO, 1) == 0, "no expansion slots");
    }

    private static string BenchClearedR4Upload()
    {
        string[] c =
        FixturePaths.Candidates(
            Path.Combine(AppContext.BaseDirectory, "data", "fixtures", "bench-cleared-r4-20261124"),
            FixturePaths.Bench("emulator/data/fixtures/bench-cleared-r4-20261124"));
        return c.FirstOrDefault(Directory.Exists) ?? throw new FixtureMissingException("bench after-clear fixture not found");
    }

    private static (int File, int Type) FileKey(string name)
    {
        // file00_type02_sys.bin or file00_typee0_te0.bin or file00_typeE0_fnE0.bin
        int file = int.Parse(name.Substring(4, 2));
        int typOff = name.IndexOf("_type", StringComparison.OrdinalIgnoreCase) + 5;
        int typEnd = typOff;
        while (typEnd < name.Length && "0123456789abcdefABCDEF".Contains(name[typEnd])) typEnd++;
        int typ = Convert.ToInt32(name[typOff..typEnd], 16);
        return (file, typ);
    }

    private static void TestClearR4MatchesBenchAfterClear()
    {
        RequireTemplate();
        string wantDir = BenchClearedR4Upload();
        var want = Directory.GetFiles(wantDir, "file*.bin")
            .ToDictionary(f => FileKey(Path.GetFileName(f)!), f => File.ReadAllBytes(f));
        Assert(want.Count == 23, "ground truth has 23 files, got " + want.Count);
        Assert(Word(want[(0, 0x02)], 0x2A) == ClearedProcessorMemory.TemplateChecksum, "ground truth SYS 0 checksum 0xAA91");
        string r4 = R4Upload();
        var (host, dl) = NewDownloadHost(r4);
        string root = Path.Combine(Path.GetTempPath(), "emu-clear-bench-" + Guid.NewGuid().ToString("N")[..8]);
        try
        {
            using (host)
            {
                host.Start(IPAddress.Loopback, 0, 0, startScanner: false);
                int port = host.Enip!.Port;
                Assert(Pccc(host, 0x80, 0x01)[1] == 0, "Remote Program");
                using var doc = JsonDocument.Parse(host.ClearProcessorMemory());
                Assert(doc.RootElement.GetProperty("ok").GetBoolean(), "clear ok: " + doc.RootElement);
                Assert(Word(host.Download!.TryCopyImageFile(0, 0x02)!, 0x2A) == ClearedProcessorMemory.TemplateChecksum, "cleared SYS 0 checksum 0xAA91");
                var bak = Studio500.Core.Plc.PlcImageBackup.Run("127.0.0.1", port, root);
                var names = AssertClearedUploadDir(bak.Directory);
                Assert(names.Count == 23, "23 files uploaded after clearing R4");
                var got = Directory.GetFiles(bak.Directory, "file*.bin")
                    .ToDictionary(f => FileKey(Path.GetFileName(f)!), f => File.ReadAllBytes(f));
                Assert(got.Keys.OrderBy(k => k.Type).ThenBy(k => k.File).SequenceEqual(want.Keys.OrderBy(k => k.Type).ThenBy(k => k.File)),
                    "uploaded key set: got " + string.Join(",", got.Keys.Select(k => $"{k.File}:0x{k.Type:X2}")) +
                    " want " + string.Join(",", want.Keys.Select(k => $"{k.File}:0x{k.Type:X2}")));
                foreach (var key in want.Keys.OrderBy(k => k.Type).ThenBy(k => k.File))
                {
                    var a = got[key]; var b = want[key];
                    if (a.AsSpan().SequenceEqual(b)) continue;
                    var diffs = new List<string>();
                    int n = Math.Min(a.Length, b.Length);
                    for (int i = 0; i < n && diffs.Count < 12; i++)
                        if (a[i] != b[i]) diffs.Add($"0x{i:X2} emu={a[i]:X2} bench={b[i]:X2}");
                    Assert(false, $"file {key.File} type 0x{key.Type:X2}: emu {a.Length} B vs bench {b.Length} B; diffs {string.Join(", ", diffs)}");
                }
            }
        }
        finally { try { Directory.Delete(root, true); } catch { } }
    }

    private static void TestPcccClearCapturedSequence()
    {
        RequireTemplate();
        string r4 = R4Upload();
        var (host, dl) = NewDownloadHost(r4);
        string root = Path.Combine(Path.GetTempPath(), "emu-pccc-clear-" + Guid.NewGuid().ToString("N")[..8]);
        try
        {
            using (host)
            {
                host.Start(IPAddress.Loopback, 0, 0, startScanner: false);
                int port = host.Enip!.Port;
                Assert((host.Data.GetWord(2, BenchFiles.TypeS, 1, 0) & 0x1F) == DownloadController.RunLow, "starts in Remote Run like the bench (S2:1 0x0026)");
                Assert(host.Data.FileLength(8, BenchFiles.TypeF) > 0, "precondition: F8 present");
                // Frames 7425-7436 of bench/captures/20261124-1632-clearmem.pcapng, connected Execute PCCC as on the bench.
                using (var c = Studio500.Core.Plc.EnipPcccClient.Connect("127.0.0.1", port))
                {
                    byte[] X(string hex) => c.ExecutePccc(Convert.FromHexString(hex), "test", "", logWrites: false);
                    var r80 = X("0F0014DC8001");
                    Assert(Convert.ToHexString(r80) == "4F0014DC", "0x80 01 reply = frame 7427, got " + Convert.ToHexString(r80));
                    using (var u = LoopbackClient.Connect("127.0.0.1", port))
                    {
                        var diag = u.ExecuteUnconnected(Convert.FromHexString("060015DC03"));
                        Assert(Convert.ToHexString(diag.AsSpan(0, 4)) == "460015DC" && diag[22] == 0x21 && diag[23] == 0x00, "diag after 0x80 01: S2:1 0x0021 as frame 7430, got " + Convert.ToHexString(diag));
                    }
                    var r57 = X("0F0017DC57");
                    Assert(Convert.ToHexString(r57) == "4F0017DC", "0F 57 reply = frame 7434, got " + Convert.ToHexString(r57));
                    var r82 = X("0F0018DC82FFFF");
                    Assert(Convert.ToHexString(r82) == "4F1018DC", "0F 82 FF FF reply = frame 7436, got " + Convert.ToHexString(r82));
                }
                Assert(dl.Log.Any(l => l.Contains("0F 57 initialize memory: processor memory cleared", StringComparison.Ordinal)), "clear logged");
                Assert(dl.Log.Any(l => l.Contains("0F 82 close file tag 0xFFFF", StringComparison.Ordinal)), "close file logged");
                AssertLayoutCleared(host);
                Assert((host.Data.GetWord(2, BenchFiles.TypeS, 1, 0) & 0x1F) == DownloadController.ProgramLow, "Remote Program after the clear");
                var bak = Studio500.Core.Plc.PlcImageBackup.Run("127.0.0.1", port, root);
                var names = AssertClearedUploadDir(bak.Directory);
                Assert(names.Count == 23, "23 files uploaded after the PCCC clear");
                // RSLogix then re-downloads R4.
                byte sts = SendImageTo52(host, FolderFiles(r4));
                Assert(sts == 0, "R4 download after the PCCC clear: " + string.Join(" | ", dl.Log.TakeLast(4)));
                FinishAndRun(host);
                var bak2 = Studio500.Core.Plc.PlcImageBackup.Run("127.0.0.1", port, root);
                foreach (var n in new[] { "file00_type02_sys.bin", "file00_type24_type24.bin", "file02_type22_lad2.bin", "file03_type22_lad3.bin", "file02_type61_t61.bin", "file03_type6c_t6c.bin" })
                {
                    var got = File.ReadAllBytes(Path.Combine(bak2.Directory, n));
                    var want = File.ReadAllBytes(Directory.GetFiles(r4).Single(f => Path.GetFileName(f).StartsWith(n[..13], StringComparison.OrdinalIgnoreCase)));
                    Assert(got.AsSpan().SequenceEqual(want), n + " after re-download = R4");
                }
                Assert(bak2.Files == 32 - 2, "R4 upload after re-download: " + bak2.Files + " directory files (32 minus 0x48/0x4A)");
            }
        }
        finally { try { Directory.Delete(root, true); } catch { } }
    }

    private static void TestPcccClearRefusals()
    {
        string r4 = R4Upload();
        var (host, dl) = NewDownloadHost(r4);
        using (host)
        {
            int f8 = host.Data.FileLength(8, BenchFiles.TypeF);
            var run = Pccc(host, 0x57);
            Assert(run.Length == 4 && run[0] == 0x4F && run[1] == 0x10, "0F 57 in Run: STS 0x10, got " + Convert.ToHexString(run));
            Assert(host.Data.FileLength(8, BenchFiles.TypeF) == f8 && host.Download!.HasImageFile(3, 0x22), "nothing cleared in Run");
            Assert(dl.Log.Any(l => l.Contains("outside Program mode: UNKNOWN", StringComparison.Ordinal)), "Run refusal logged as UNKNOWN");
            Assert(Pccc(host, 0x80, 0x01)[1] == 0, "Remote Program");
            Assert(Pccc(host, 0x57, 0x00)[1] == 0x10, "0F 57 with a data byte refused");
            Assert(Pccc(host, 0x11)[1] == 0, "take edit resource");
            Assert(Pccc(host, 0x57)[1] == 0x10, "0F 57 with the edit resource held refused");
            Assert(Pccc(host, 0x12)[1] == 0, "return edit resource");
            Assert(host.Data.FileLength(8, BenchFiles.TypeF) == f8, "still not cleared");
            var c82 = Pccc(host, 0x82, 0xFF, 0xFF);
            Assert(c82.Length == 4 && c82[1] == 0x10, "0F 82 FF FF STS 0x10");
            Assert(host.Data.FileLength(8, BenchFiles.TypeF) == f8, "0F 82 changes nothing");
        }
        var h2 = EmulatorHost.FromSlc(r4);
        using (h2)
        {
            h2.Download = new DownloadController(h2, r4, enabled: false);
            h2.SetProcessorMode(EmulatorHost.FaceplateMode.RemoteProgram);
            int f8 = h2.Data.FileLength(8, BenchFiles.TypeF);
            var r = PcccHandler.Handle(PcccHandler.BuildReq(PcccHandler.CmdTyped, 0x77, 0x57, new List<byte>()), h2.Data, h2.Download);
            Assert(r[1] == 0x10 && h2.Data.FileLength(8, BenchFiles.TypeF) == f8, "0F 57 without --allow-download refused, nothing cleared");
        }
    }
}
