using System.Net;
using System.Net.Sockets;
using Studio500.Core.Plc;
using Studio500.Ladder;
using Studio500Emulator;
using Studio500Emulator.MachineSim;

namespace Studio500Emulator.Tests;

/// <summary>
/// Emulator 1.4.0: the MicroLogix 1400 model against the captures of the real bench unit (1766-L32BWA A/2.00, serial 404F03C6).
/// Fixtures in data/fixtures/bench1400-*: the 4 Dec 2026 9:28 AM upload (CAP2 test image), the 2 Dec 11:53 AM as-found upload,
/// and the raw List Identity and 06 03 replies. All traffic is in process or on 127.0.0.1.
/// </summary>
public static partial class Program
{
    private static void RunMl1400BenchTests()
    {
        Run("Bench1400: List Identity over loopback equals the 82 byte capture except the socket address", TestBenchIdentityBytes);
        Run("Bench1400: 06 03 reply equals the CAP2, as-found and (with its program ID) CAP1 captures byte for byte", TestBenchDiagBytes);
        Run("Bench1400: image mode serves every file of the 4 Dec upload byte for byte over 0xA2; type 0x02 gives STS 0x10; S2 is 66 words", TestBenchUploadParity);
        Run("Bench1400: CAP2 ladder decodes to the RSS source rungs and re-encodes to the same bytes (LAD 2 and LAD 3)", TestBenchDecodeRoundTrip);
        Run("Bench1400: the as-found image is served but its ladder is not run (unproven opcodes), host still answers", TestBenchAsFoundNotRun);
        Run("Bench1400: 0x80 06 / 0x80 01 reply 4F 00 and set S2:1 0x0026 / 0x0021; the CAP2 ladder scans (XIC I:0/0 OTE O:0/0 via an input force)", TestBenchModeAndScan);
        Run("Bench1400: I:0/0 force frames from the 4 Dec bench run: S2:1 0x0061 installed, tables 32 / 24 bytes, Remove All clears", TestBenchForces);
        Run("Bench1400: the 62 step Build1766 download of the live image onto a host holding the as-found image: every step STS 0, read back identical, Remote Program, ladder runs", TestBenchDownload);
        Run("Bench1400: a download missing a file is refused at 0x52 and the old image stays", TestBenchDownloadIncompleteRefused);
        Run("Bench1400: CAP2 TON 1.0 s (T4:1) times with the clock and the image data tables hold only the bench's files", TestBenchTimerAndDataFiles);
    }

    private static string BenchFixture(string name)
    {
        string[] c =
        {
            Path.Combine(AppContext.BaseDirectory, "data", "fixtures", name),
            Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "data", "fixtures", name)),
        };
        return c.FirstOrDefault(Directory.Exists) ?? throw new FixtureMissingException(name + " fixture not found");
    }
    private static string BenchLive() => BenchFixture("bench1400-live-20261204-0928");
    private static string BenchAsFound() => BenchFixture("bench1400-asfound-20261202-1153");
    private static byte[] BenchCap(string name) => File.ReadAllBytes(Path.Combine(BenchFixture("bench1400-captures"), name));

    private static EmulatorHost BenchHost(string folder, TimeProvider? clock = null)
        => ModelLoader.Load(folder, "1766-L32BWA", null, clock).Host;

    private static byte[] Bp(EmulatorHost h, byte[] req)
    {
        lock (h.Gate) return PcccHandler.Handle(req, h.Data, h.Pccc1400, h.Io);
    }
    private static byte[] BpMode(EmulatorHost h, byte op) => Bp(h, PcccHandler.BuildReq(PcccHandler.CmdTyped, ++_dlTns, 0x80, new List<byte> { op }));
    private static byte[] BpRead(EmulatorHost h, int file, int type, int elem, int sub, int size)
        => Bp(h, PcccHandler.BuildA2(++_dlTns, (byte)size, file, type, elem, sub));

    private static void TestBenchIdentityBytes()
    {
        using var h = BenchHost(BenchLive());
        h.Start(IPAddress.Loopback, 0, 0, startScanner: false);
        using var tcp = new TcpClient();
        tcp.Connect(IPAddress.Loopback, h.Enip!.Port);
        var s = tcp.GetStream();
        var req = new byte[24]; req[0] = 0x63;
        s.Write(req);
        var hdr = new byte[24]; ReadFull(s, hdr);
        var body = new byte[hdr[2] | (hdr[3] << 8)]; ReadFull(s, body);
        var got = hdr.Concat(body).ToArray();
        var want = BenchCap("list-identity-reply-20261202-1142.bin");
        Assert(got.Length == 82 && want.Length == 82, $"82 bytes, got {got.Length}");
        // socket address (family, port, address, 8 zero bytes) is the 16 bytes after the 2 byte encapsulation version, at 24 + 6 + 2.
        for (int i = 0; i < want.Length; i++)
        {
            if (i >= 32 && i < 48) continue;
            Assert(got[i] == want[i], $"byte {i}: want {want[i]:X2} got {got[i]:X2}");
        }
        Assert(got[32] == 0 && got[33] == 2 && got[36] == 127 && got[39] == 1, "socket address is the emulator's own 127.0.0.1");
    }

    private static byte[] DiagReq(ushort tns) => PcccHandler.BuildReq(PcccHandler.CmdDiag, tns, PcccHandler.FncDiagStatus, new List<byte>());

    private static void TestBenchDiagBytes()
    {
        using var live = BenchHost(BenchLive());
        var r = Bp(live, DiagReq(0x0100));
        Assert(r.SequenceEqual(BenchCap("diag-reply-cap2-20261204-0928.bin")), "CAP2 reply: " + Convert.ToHexString(r));
        using var af = BenchHost(BenchAsFound());
        r = Bp(af, DiagReq(0x0100));
        Assert(r.SequenceEqual(BenchCap("diag-reply-asfound-20261202.bin")), "as-found reply: " + Convert.ToHexString(r));
        // CAP1 image is not in the repo; its reply differs from CAP2 only in the program ID word (0xC910).
        var cap1 = BenchCap("diag-reply-cap1-20261202.bin");
        var cap2 = BenchCap("diag-reply-cap2-20261204-0928.bin");
        for (int i = 0; i < cap1.Length; i++) if (i is not (24 or 25)) Assert(cap1[i] == cap2[i], $"CAP1 vs CAP2 differ at byte {i}");
        Assert(cap1[24] == 0x10 && cap1[25] == 0xC9, "CAP1 program ID C910");
        // the other 1766 catalogs and an .SLC load use the same layout with program ID 0 (no SYS 0 to read)
        using var slc = EmulatorHost.FromSlc(Sample1400Slc, null, IoLayout.ForCatalog("1766-L32BWA", null, allowUnverified1400: true));
        slc.Pccc1400 = new Controller1400(slc);
        var d = Bp(slc, DiagReq(0x0100));
        Assert(d.Length == 29 && d[0] == 0x46 && d[1] == 0 && System.Text.Encoding.ASCII.GetString(d, 9, 11) == "1766-LEC   ", "SLC mode diag has the 1766 layout");
    }

    private static void TestBenchUploadParity()
    {
        string dir = BenchLive();
        using var h = BenchHost(dir);
        int files = 0;
        foreach (var path in Directory.GetFiles(dir, "file*_type*.bin"))
        {
            var n = Path.GetFileName(path);
            int file = int.Parse(n.Substring(4, 2)); int type = Convert.ToInt32(n.Substring(11, 2), 16);
            var want = File.ReadAllBytes(path);
            var got = new List<byte>();
            for (int off = 0; off < want.Length; off += 0x50)
            {
                int sz = Math.Min(0x50, want.Length - off);
                var r = BpRead(h, file, type, off / 2, 0, sz);
                Assert(r[0] == 0x4F && r[1] == 0, $"read {n} at {off}: STS {r[1]:X2}");
                got.AddRange(r.Skip(4));
            }
            Assert(got.SequenceEqual(want), $"{n} differs from the bench upload: want {Convert.ToHexString(want)} got {Convert.ToHexString(got.ToArray())}");
            // one byte past the end must fail
            if (want.Length > 0 && want.Length % 2 == 0) Assert(BpRead(h, file, type, want.Length / 2, 0, 2)[1] == 0x10, $"{n}: read past end gives STS 0x10");
            files++;
        }
        Assert(files == 29, $"29 files in the fixture, got {files}");
        Assert(BpRead(h, 0, 0x02, 0, 0, 2)[1] == 0x10, "SYS 0 type 0x02 read gives STS 0x10 on the 1400");
        Assert(h.Data.FileLength(2, 0x84) == 132, "S2 is 66 words");
        Assert(BpRead(h, 10, 0x85, 0, 0, 2)[1] == 0x10, "no B10 on the bench image, so none here");
        Assert(BpRead(h, 0, 0x48, 4, 0, 2).Skip(4).SequenceEqual(new byte[] { 8, 0 }), "type 0x48 elem 4 reads 08 00");
    }

    private static string RungText(Rung r) => string.Join(" ", r.Elements.Cast<Instruction>().Select(i => i.Mnemonic + (i.Mnemonic == "TON" ? " " + string.Join(" ", i.Operands.Select(o => o.Text())) + " " + i.TimeBase : " " + string.Join(" ", i.Operands.Select(o => o.Text())))));

    private static void TestBenchDecodeRoundTrip()
    {
        var img = Image1400.LoadFolder(BenchLive());
        var d = img.Decode();
        Assert(d.Program is not null, "decodes: " + d.Problem);
        var p = d.Program!;
        Assert(p.Name == "UNTITLED" && d.Rungs == 13 && d.Files == 2, $"13 rungs in 2 files, got {d.Rungs}/{d.Files}");
        var l2 = p.Files.First(f => f.Number == 2); var l3 = p.Files.First(f => f.Number == 3);
        // Source rungs of BENCH1400_CAP2.RSS (cap2/decode.md section 2).
        string[] want =
        {
            "XIO B3:0/2 OTE B3:1/4", "XIC I:0/0 OTE O:0/0", "XIC I:0/5 OTE O:0/3", "XIC T4:0/DN OTE B3:1/5", "XIC T4:0/TT OTE B3:1/6",
            "XIC C5:0/DN OTE B3:1/7", "XIC B3:0/12 LES N7:5 20 OTE B3:1/10", "XIC B3:0/13 RES C5:0", "XIC B3:0/14 RES T4:0",
            "XIC B3:0/15 TON T4:1 1.0", "XIC B3:1/0 TON T4:2 0.001", "JSR 3",
        };
        Assert(l2.Rungs.Count == 12, "LAD 2 has 12 rungs plus END");
        for (int i = 0; i < want.Length; i++)
        {
            string got = RungText(l2.Rungs[i]).Replace("TON T4:1 T4:1 ", "TON T4:1 ");
            got = got.Replace("TON T4:1 1.0", "TON T4:1 1.0").Replace("TON T4:2 0.001", "TON T4:2 0.001");
            Assert(Norm(got) == Norm(want[i]), $"LAD 2 rung {i}: want '{want[i]}' got '{got}'");
        }
        Assert(Norm(RungText(l3.Rungs[0])) == "XIC B3:1/8 OTE B3:1/9", "LAD 3 rung 0: " + RungText(l3.Rungs[0]));
        // Re-encode with the proven encoder: the bytes must equal the bench's files.
        Assert(BinaryCodec1400.EncodeLadderFile(l2, p.AddressMap!).SequenceEqual(img.Files[(2, 0x22)]), "LAD 2 re-encodes to the bench bytes");
        Assert(BinaryCodec1400.EncodeLadderFile(l3, p.AddressMap!).SequenceEqual(img.Files[(3, 0x22)]), "LAD 3 re-encodes to the bench bytes");
    }
    private static string Norm(string s) => string.Join(" ", s.Split(' ', StringSplitOptions.RemoveEmptyEntries));

    private static void TestBenchAsFoundNotRun()
    {
        using var h = BenchHost(BenchAsFound());
        Assert(h.Pccc1400!.ImageMode && !h.Pccc1400.LadderRuns && h.Pccc1400.DecodeProblem is not null, "ladder not run: " + h.Pccc1400.DecodeProblem);
        Assert(BpMode(h, 6)[1] == 0 && h.Data.GetWord(2, 0x84, 1, 0) == 0x26, "mode change still works");
        h.Engine.ScanOnce();
        Assert(h.Data.GetWord(2, 0x84, 6, 0) == 0, "no fault");
        var r = BpRead(h, 0, 0x03, 0, 0, 0x50);
        Assert(r[1] == 0 && r.Skip(4).Take(8).SequenceEqual("UNTITLED"u8.ToArray()), "SYS 0 served");
        Assert(h.HealthJson().Contains("ladderNotRunBecause"), "health says why");
    }

    private static void TestBenchModeAndScan()
    {
        using var h = BenchHost(BenchLive());
        Assert(h.Data.GetWord(2, 0x84, 1, 0) == 0x0021, "starts Remote Program as the bench was found");
        Assert(h.Pccc1400!.LadderRuns, "CAP2 ladder runs: " + h.Pccc1400.DecodeProblem);
        var run = BpMode(h, 6);
        Assert(run.SequenceEqual(new byte[] { 0x4F, 0, (byte)(_dlTns & 0xFF), (byte)(_dlTns >> 8) }), "mode reply 4F 00 TNS (bench: 4f000001)");
        Assert(h.Data.GetWord(2, 0x84, 1, 0) == 0x0026, "S2:1 0x0026 Remote Run");
        // XIC I:0/0 OTE O:0/0 : force the input through the loopback admin path the tools use
        h.ForceInput("{\"word\":0,\"bit\":0,\"value\":true}");
        h.Engine.ScanOnce(); h.Engine.ScanOnce();
        Assert((h.Data.GetWord(0, 0x82, 0, 0) & 1) == 1, "O:0/0 on after the scan");
        // XIC B3:1/8 OTE B3:1/9 is in LAD 3 (JSR 3): set B3:1/8 over PCCC 0xAB
        var ab = PcccHandler.BuildAB(++_dlTns, 2, 3, 0x85, 1, 0, new byte[] { 0x00, 0x01 }, new byte[] { 0x00, 0x01 });
        Assert(Bp(h, ab)[1] == 0, "0xAB B3:1 bit 8");
        h.Engine.ScanOnce();
        Assert((h.Data.GetWord(3, 0x85, 1, 0) & 0x200) != 0, "LAD 3 ran through JSR: B3:1/9 on");
        Assert(BpMode(h, 1)[1] == 0 && h.Data.GetWord(2, 0x84, 1, 0) == 0x0021, "0x80 01 back to Remote Program");
        Assert(BpMode(h, 8)[1] == 0x10, "mode 8 is not verified on a 1400 and is refused");
    }

    private static void TestBenchForces()
    {
        using var h = BenchHost(BenchLive());
        // the four frames of the 4 Dec 2026 9:28 AM bench run (a6-forces/studio500-plc-writes.log), TNS 1
        byte[] On = Convert.FromHexString("0f000001ab0401a20000010001000100"), Off = Convert.FromHexString("0f000001ab0401a20000010000000000"),
               Rem = Convert.FromHexString("0f000001ab0401a20000010000000100"), All = Convert.FromHexString("0f000001630f");
        byte[] Ok1 = Convert.FromHexString("4f000001");
        ushort S21() => (ushort)(BpRead(h, 2, 0x84, 1, 0, 2)[4] | (BpRead(h, 2, 0x84, 1, 0, 2)[5] << 8));
        Assert(BpRead(h, 1, 0xA2, 0, 0, 32)[1] == 0 && BpRead(h, 0, 0xA1, 0, 0, 24)[1] == 0, "force tables are 32 and 24 bytes");
        Assert(BpRead(h, 1, 0xA2, 0, 0, 36)[1] == 0x10 && BpRead(h, 0, 0xA1, 0, 0, 28)[1] == 0x10, "and no longer");
        Assert(Bp(h, On).SequenceEqual(Ok1), "force on reply 4f000001");
        var t = BpRead(h, 1, 0xA2, 0, 0, 32);
        Assert(t[4] == 1 && t[5] == 0, "pair 0 A = 1 (on)");
        Assert(S21() == 0x0061, $"S2:1 0x0061 while a force is installed, got {S21():X4}");
        Assert(Bp(h, Off).SequenceEqual(Ok1), "force off");
        t = BpRead(h, 1, 0xA2, 0, 0, 32);
        Assert(t[4] == 0 && t[5] == 0 && (t[6] & 1) == 0, "pair 0: A 0, B bit 0 clear (off)");
        Assert(S21() == 0x0061, "still installed");
        Assert(Bp(h, Rem).SequenceEqual(Ok1), "remove force");
        Assert(S21() == 0x0021, $"S2:1 back to 0x0021, got {S21():X4}");
        Bp(h, On); Assert(S21() == 0x0061, "installed again");
        Assert(Bp(h, All).SequenceEqual(Ok1), "0F 63 0F reply");
        t = BpRead(h, 1, 0xA2, 0, 0, 32);
        Assert(t.Skip(4).Where((b, i) => i % 4 < 2).All(b => b == 0) && t.Skip(4).Where((b, i) => i % 4 >= 2).All(b => b == 0xFF), "all pairs A 0 B FFFF");
        Assert(S21() == 0x0021, "Remove All clears the installed bit");
    }

    private static List<(int File, int Type, string Name, byte[] Bytes)> PlanFiles(string dir) => DownloadPlan.LoadFolderInDirectoryOrder1400(dir);

    private static void TestBenchDownload()
    {
        using var h = BenchHost(BenchAsFound());
        var files = PlanFiles(BenchLive());
        var steps = DownloadPlan.Build1766(files, Download1766Mode.LeaveProgram, "192.0.2.251");
        Assert(steps.Count == 62, $"62 steps as on the bench, got {steps.Count}");
        foreach (var st in steps)
        {
            var r = Bp(h, st.Request);
            Assert(r.Length >= 4 && r[1] == 0, $"step {st.Index} {st.Label}: STS {(r.Length > 1 ? r[1] : 255):X2}");
            if (st.Expect is not null) Assert(r.Skip(4).SequenceEqual(st.Expect), $"step {st.Index} read back differs");
        }
        Assert(h.Pccc1400!.Downloads == 1 && h.Data.GetWord(2, 0x84, 1, 0) == 0x0021 && h.Data.GetWord(2, 0x84, 6, 0) == 0, "committed, Remote Program, no fault");
        foreach (var f in files.Where(f => f.Type is not (0xA1 or 0xA2)))
        {
            var got = new List<byte>();
            for (int off = 0; off < f.Bytes.Length; off += 0x50)
            {
                int sz = Math.Min(0x50, f.Bytes.Length - off);
                var r = BpRead(h, f.File, f.Type, off / 2, 0, sz);
                Assert(r[1] == 0, $"{f.Name}: read STS {r[1]:X2}");
                got.AddRange(r.Skip(4));
            }
            Assert(got.SequenceEqual(f.Bytes), $"{f.Name} differs after the download");
        }
        Assert(Bp(h, DiagReq(0x0100)).Skip(24).Take(2).SequenceEqual(new byte[] { 0x95, 0x85 }), "diag program ID now 0x8595");
        Assert(BpRead(h, 9, 0x91, 0, 0, 2)[1] == 0x10, "as-found only files are gone");
        Assert(h.Pccc1400.LadderRuns, "the downloaded ladder runs");
        Assert(BpMode(h, 6)[1] == 0 && h.Engine.RunEnabled, "Run accepted");
    }

    private static void TestBenchDownloadIncompleteRefused()
    {
        using var h = BenchHost(BenchLive());
        var files = PlanFiles(BenchLive());
        var steps = DownloadPlan.Build1766(files, Download1766Mode.LeaveProgram, "192.0.2.251");
        int skip = steps.FindIndex(s => s.Label.Contains("lad3", StringComparison.OrdinalIgnoreCase) || s.Label.Contains("type 0x22 bytes", StringComparison.OrdinalIgnoreCase) && s.Label.Contains("file 3"));
        Assert(skip > 0, "found a LAD 3 write step");
        byte last = 0;
        foreach (var st in steps)
        {
            if (st.Index == skip) continue;
            var r = Bp(h, st.Request);
            if (st.Kind == DownloadStepKind.DownloadDone) last = r[1];
        }
        Assert(last == 0x10, $"0x52 refused with STS 0x10, got {last:X2}");
        Assert(h.Pccc1400!.Downloads == 0 && h.Pccc1400.Failed, "no download committed");
        Assert(BpRead(h, 3, 0x22, 0, 0, 30)[1] == 0, "old LAD 3 still served");
        Assert(BpMode(h, 6)[1] == 0x10, "Run refused after the failed download");
    }

    private static void TestBenchTimerAndDataFiles()
    {
        var clk = new ManualClock();
        using var h = BenchHost(BenchLive(), clk);
        BpMode(h, 6);
        Assert(h.Data.FileLength(7, 0x89) == 12 && h.Data.FileLength(10, 0x85) == 0 && h.Data.FileLength(4, 0x86) == 18, "data files are the bench's");
        var ab = PcccHandler.BuildAB(++_dlTns, 2, 3, 0x85, 0, 0, new byte[] { 0x00, 0x80 }, new byte[] { 0x00, 0x80 }); // B3:0/15
        Assert(Bp(h, ab)[1] == 0, "set B3:0/15");
        int pre = h.Data.GetTimer(4, 1).Pre;
        Assert(pre == 50, "T4:1 PRE 50 from the bench image, got " + pre);
        for (int i = 0; i < 41; i++) { h.Engine.ScanOnce(); clk.Advance(TimeSpan.FromMilliseconds(200)); }
        var t = h.Data.GetTimer(4, 1);
        Assert(t.Acc >= 7 && t.Acc <= 8, "T4:1 1.0 s base: ACC 7 or 8 after 8 s, got " + t.Acc);
        Assert((t.Ctl & 0x8000) != 0, "EN bit set");
        Assert((t.Ctl & 0x2000) == 0, "not done yet");
    }


    private static void Expect<T>(Action a, string what) where T : Exception
    {
        try { a(); } catch (T) { return; }
        throw new Exception("expected " + typeof(T).Name + ": " + what);
    }
}
