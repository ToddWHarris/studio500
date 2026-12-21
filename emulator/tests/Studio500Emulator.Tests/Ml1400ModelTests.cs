using System.Net;
using System.Net.Sockets;
using Studio500Emulator;
using Studio500Emulator.MachineSim;

namespace Studio500Emulator.Tests;

/// <summary>
/// MicroLogix 1400 (1766) model, UNVERIFIED. Expected values are the cited manual lines in
/// Ml1400Model.cs and RSLogix exports; none come from a real 1400. Loopback only.
/// </summary>
public static partial class Program
{

    private static void RunMl1400ModelTests()
    {
        Run("ML1400: 1766 refused without opt-in; with opt-in I:0 8 / O:0 6 words, DI 0xFFFF+0x000F, DO 0x0FFF, analog only on A catalogs", TestMl1400Embedded);
        Run("ML1400: 7 expansion slots (1766-UM001P 616-618), 8 refused; 5 refused on 1100; unknown 1766 catalog refused", TestMl1400Expansion);
        Run("ML1400: the suite's Studio500.Sim layout and identity guard accept the 1766 layout slot for slot; 1100 sim refused", TestMl1400SimAgreement);
        Run("ML1400: host sizes I1 16 B / O0 12 B; default 1100 host unchanged (12 B / 8 B, 1763-L16BWA)", TestMl1400HostSizing);
        Run("ML1400: Clear Processor Memory and download refused on the 1766 model (UNKNOWN on a 1400)", TestMl1400Refusals);
        Run("ML1400: List Identity over loopback is the captured bench identity (1766-L32BWA A/2.00, product 0x5A) with this instance's serial (not the bench serial by default); other catalogs keep the labelled placeholder", TestMl1400ListIdentity);
        Run("SLC I/O: 1100 SLOTS.SLC export gets its 4 cards from SLOT lines without --io-config", TestSlcSlots1100);
    }

    private static void TestMl1400Embedded()
    {
        Throws<NotSupportedException>(() => IoLayout.ForCatalog("1766-L32BWA", null), "no opt-in: refused as before");
        var l = IoLayout.ForCatalog("1766-l32bwa", null, allowUnverified1400: true);
        Assert(l.Catalog == "1766-L32BWA" && l.Family == "1766" && l.IsUnverified1400, "catalog normalised, family 1766");
        Assert(l.EmbeddedInputWords == 8 && l.EmbeddedOutputWords == 6, $"I:0 8 / O:0 6, got {l.EmbeddedInputWords}/{l.EmbeddedOutputWords}");
        Assert(l.Inputs[0].Kind == IoWordKind.Discrete && l.Inputs[0].PointMask == 0xFFFF, "I:0.0 DI 0-15");
        Assert(l.Inputs[1].Kind == IoWordKind.Discrete && l.Inputs[1].PointMask == 0x000F, "I:0.1 DI 16-19");
        Assert(l.Inputs[2].Kind == IoWordKind.Reserved && l.Inputs[3].Kind == IoWordKind.Reserved, "I:0.2-0.3 reserved");
        Assert(l.Outputs[0].PointMask == 0x0FFF, "O:0.0 DO 0-11");
        Assert(Enumerable.Range(4, 4).All(w => l.Inputs[w].Kind == IoWordKind.Reserved), "BWA: no analog inputs");
        Assert(l.Outputs[4].Kind == IoWordKind.Reserved && l.Outputs[5].Kind == IoWordKind.Reserved, "BWA: no analog outputs");
        var a = IoLayout.ForCatalog("1766-L32BWAA", null, allowUnverified1400: true);
        Assert(Enumerable.Range(4, 4).All(w => a.Inputs[w].Kind == IoWordKind.Analog && a.Inputs[w].RawMin == 0 && a.Inputs[w].RawMax == 4095), "BWAA AI 0-4095 at I:0.4-0.7");
        Assert(a.Outputs[4].Kind == IoWordKind.Analog && a.Outputs[5].RawMax == 4095, "BWAA AO at O:0.4-0.5");
        var j = IoLayout.FromJson("{\"catalog\":\"1766-L32BXBA\",\"modules\":[{\"slot\":1,\"catalog\":\"1762-IQ16\"}]}", allowUnverified1400: true);
        Assert(j.Expansion.Count == 1 && j.InputIndex(1, 0) == 8, "JSON 1766 layout: I:1.0 is flat word 8");
        Throws<NotSupportedException>(() => IoLayout.FromJson("{\"catalog\":\"1766-L32BXBA\"}"), "JSON without opt-in refused");
    }

    private static void TestMl1400Expansion()
    {
        List<ExpansionModule> Mods(int n) => Enumerable.Range(1, n).Select(s => ExpansionModule.Known(s, "1762-IQ16")).ToList();
        var seven = IoLayout.ForCatalog("1766-L32BWA", Mods(7), allowUnverified1400: true);
        Assert(seven.Expansion.Count == 7 && seven.MaxExpansion == 7 && seven.InputIndex(7, 0) == 14, "7 slots accepted, I:7.0 flat 14");
        Throws<InvalidDataException>(() => IoLayout.ForCatalog("1766-L32BWA", Mods(8), allowUnverified1400: true), "8 modules refused on 1766");
        Throws<InvalidDataException>(() => IoLayout.ForCatalog("1763-L16BWA", Mods(5)), "5 modules still refused on 1100");
        Throws<NotSupportedException>(() => IoLayout.ForCatalog("1766-L32BBB", null, allowUnverified1400: true), "historical L32BBB not accepted (UNKNOWN)");
        Throws<InvalidDataException>(() => IoLayout.ForCatalog("1766-L32BWA", new[] { ExpansionModule.Known(2, "1762-IQ16") }, allowUnverified1400: true), "gap at slot 1 refused");
    }

    private static void TestMl1400SimAgreement()
    {
        var mods = new[] { ExpansionModule.Known(1, "1762-IQ16"), ExpansionModule.Known(2, "1762-OW16"), ExpansionModule.Known(3, "1762-IQ16") };
        foreach (var cat in Ml1400Model.Catalogs)
        {
            var l = IoLayout.ForCatalog(cat, mods, allowUnverified1400: true);
            var sl = Studio500.Sim.Ml1100Host.StudioSimModelLoader.ToSimLayout(l, out var err);
            Assert(sl is not null, cat + ": Studio500.Sim refuses the emulator layout: " + err);
            Assert(Studio500.Sim.SimHostIdentity.Check(cat, l.Catalog, guard: true) is null, cat + ": identity guard accepts a 1766 sim");
            Assert(Studio500.Sim.SimHostIdentity.Check("1763-L16BWA", l.Catalog, guard: true) is not null, cat + ": 1100 sim refused on the 1766 model");
            Assert(Studio500.Sim.SimHostIdentity.Check(cat, Ml1400Model.ProductNamePlaceholder(cat), guard: true) is null, cat + ": placeholder ENIP name parses as 1766");
        }
    }

    private static void TestMl1400HostSizing()
    {
        using (var d = EmulatorHost.FromSlc(SlcPath()))
        {
            Assert(d.Io.Layout.Catalog == "1763-L16BWA" && !d.Is1400Model, "default catalog");
            Assert(d.Data.FileLength(1, BenchFiles.TypeI) == 12 && d.Data.FileLength(0, BenchFiles.TypeO) == 8, "1100 I1 12 B / O0 8 B unchanged");
        }
        var l = IoLayout.ForCatalog("1766-L32BWA", null, allowUnverified1400: true);
        using var h = EmulatorHost.FromSlc(SlcPath(), null, l);
        Assert(h.Is1400Model, "1766 model");
        Assert(h.Data.FileLength(1, BenchFiles.TypeI) == 16 && h.Data.FileLength(0, BenchFiles.TypeO) == 12, "1766 I1 16 B / O0 12 B");
        Assert(h.Data.TryGetWord(1, BenchFiles.TypeI, 0, 7, out _) && h.Data.TryGetWord(0, BenchFiles.TypeO, 0, 5, out _), "I:0.7 and O:0.5 addressable");
        Assert(!h.Data.TryGetWord(1, BenchFiles.TypeI, 0, 8, out _), "I:0.8 does not exist");
        // ConfigureIo on an 1100 host grows I1 / O0 too.
        using var g = EmulatorHost.FromSlc(SlcPath());
        g.ConfigureIo(l);
        Assert(g.Data.FileLength(1, BenchFiles.TypeI) == 16 && g.Data.FileLength(0, BenchFiles.TypeO) == 12, "ConfigureIo grows I1/O0");
    }

    private static void TestMl1400Refusals()
    {
        var l = IoLayout.ForCatalog("1766-L32BWA", null, allowUnverified1400: true);
        using var h = EmulatorHost.FromSlc(SlcPath(), null, l);
        h.SetRun("{\"run\":false}");
        h.SetProcessorMode(EmulatorHost.FaceplateMode.RemoteProgram);
        string r = h.ClearProcessorMemory();
        Assert(r.Contains("\"ok\":false") && r.Contains("UNKNOWN"), "clear refused: " + r);
        using var h2 = EmulatorHost.FromSlc(SlcPath(), null, l);
        h2.Download = new DownloadController(h2, FindR4Upload(), enabled: true);
        Throws<InvalidOperationException>(() => h2.Start(IPAddress.Loopback, 0, 0, startScanner: false), "download emulation refused on 1766");
        Throws<InvalidDataException>(() => ModelLoader.Load(Sample1400Slc, "1766-L32BWA", null, null, allowDownload: true), "ModelLoader refuses --allow-download on 1766");
        Throws<InvalidDataException>(() => ModelLoader.Load(FindR4Upload(), "1766-L32BWA"), "upload folder refused on 1766 (SYS 0 type 0x03 path UNKNOWN)");
    }

    private static string FindR4Upload()
    {
        string[] c =
        {
            Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "data", "fixtures", "r4-upload")),
            Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "data", "fixtures", "r4-upload")),
        };
        return c.FirstOrDefault(Directory.Exists) ?? throw new FixtureMissingException("r4-upload fixture not found");
    }

    private static void TestMl1400ListIdentity()
    {
        var l = IoLayout.ForCatalog("1766-L32BWA", null, allowUnverified1400: true);
        using var h = EmulatorHost.FromSlc(SlcPath(), null, l);
        h.Start(IPAddress.Loopback, 0, 0, startScanner: false);
        using var tcp = new TcpClient();
        tcp.Connect(IPAddress.Loopback, h.Enip!.Port);
        var s = tcp.GetStream();
        var req = new byte[24]; req[0] = 0x63;
        s.Write(req);
        var hdr = new byte[24]; ReadFull(s, hdr);
        int len = hdr[2] | (hdr[3] << 8);
        var body = new byte[len]; ReadFull(s, body);
        Assert(hdr[0] == 0x63 && hdr[8] == 0, "List Identity status 0");
        // body: item count(2) type(2) len(2), then proto(2) sockaddr(16) vendor(2) devtype(2) product(2) rev(2) status(2) serial(4) namelen(1) name
        int p = 6 + 2 + 16;
        ushort product = (ushort)(body[p + 4] | (body[p + 5] << 8));
        int nameLen = body[p + 14];
        string name = System.Text.Encoding.ASCII.GetString(body, p + 15, nameLen);
        Assert(name == "1766-L32BWA A/2.00", "captured name, got " + name);
        Assert(product == 0x005A, "captured product code 0x5A");
        uint serial = (uint)(body[p + 10] | (body[p + 11] << 8) | (body[p + 12] << 16) | (body[p + 13] << 24));
        Assert(serial != Ml1400Bench.BenchSerial, "a station/SLC load must not present the bench serial 404F03C6, got " + serial.ToString("X8"));
        Assert(h.SerialGenerated && EmulatorSerial.IsEmulatorPattern(serial), "generated 454Dxxxx serial, got " + serial.ToString("X8") + " source " + h.SerialSource);
        Assert(Ml1400Bench.IdentityFor("1766-L32AWA", 0x11223344).Name == "1766-L32AWA EMU UNVERIFIED" && !Ml1400Bench.IdentityFor("1766-L32AWA", 0x11223344).Verified, "other catalogs keep the placeholder");
    }

    private static void ReadFull(Stream s, byte[] b)
    {
        int n = 0;
        while (n < b.Length) { int r = s.Read(b, n, b.Length - n); if (r <= 0) throw new EndOfStreamException(); n += r; }
    }



    private static void TestSlcSlots1100()
    {
        string slots = FixturePaths.Candidates(FixturePaths.Bench("captures/expansion-slots-20261124/SLOTS.SLC")).FirstOrDefault() ?? "SLOTS.SLC";
        if (!File.Exists(slots)) { Console.WriteLine("        (skipped: SLOTS.SLC not present)"); return; }
        var r = ModelLoader.Load(slots);
        using var h = r.Host;
        Assert(h.Io.Layout.Catalog == "1763-L16BWA" && h.Io.Layout.Expansion.Count == 4 && r.LayoutSource == "SLC SLOT lines", "4 cards from SLOT lines: " + r.LayoutSource);
        Assert(h.Data.FileLength(1, BenchFiles.TypeI) == 12 && h.Data.FileLength(0, BenchFiles.TypeO) == 8, "1100 I1/O0 sizes unchanged");
        Assert(r.SeededStatus.Count == 0, "no S2 seeding on the 1100 model");
        // Default program, default model: unchanged.
        var d = ModelLoader.Load(SlcPath());
        using var dh = d.Host;
        Assert(dh.Io.Layout.Catalog == "1763-L16BWA" && dh.Io.Layout.Expansion.Count == 0, "BENCH_R0_ML1100 default layout");
        var u = ModelLoader.Load(FindR4Upload());
        using var uh = u.Host;
        Assert(uh.Io.Layout.Catalog == "1763-L16BWA" && u.LayoutSource.StartsWith("default", StringComparison.Ordinal), "r4-upload default layout");
    }
}
