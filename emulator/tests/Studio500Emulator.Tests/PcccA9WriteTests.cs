using System.Net;
using Studio500.Ladder;

namespace Studio500Emulator.Tests;

public static partial class Program
{
    private static void RunPcccA9WriteTests()
    {
        Run("PCCC 0xA9: captured HMI word writes to N7:11 and N7:10 succeed (STS 0) and land in data table", TestPcccA9CapturedWrites);
        Run("PCCC 0xA9: multi-word, B3, extended 0xFF addressing, and flat I/O expansion writes", TestPcccA9ExtendedAndMultiWord);
        Run("PCCC 0xA9: out-of-range, unknown file/type, truncated, extra trailing byte, and zero-size rejected (STS 0x10)", TestPcccA9ValidationRefusals);
        Run("PCCC 0xA9: loopback ENIP connected session writes N7:11 and N7:10", TestPcccA9OverEnipLoopback);
        Run("PCCC 0xA9: data-table writes work alongside DownloadController; online-edit type 0x65 stays on OnlineEditController", TestPcccA9WithDownloadController);
    }

    private static void TestPcccA9CapturedWrites()
    {
        var data = new DataTableImage();
        data.EnsureSize(7, BenchFiles.TypeN, 40); // N7:0..19
        data.SetWord(7, BenchFiles.TypeN, 10, 0, 99);
        data.SetWord(7, BenchFiles.TypeN, 11, 0, 0);

        // Captured HMI frames:
        //   0f 00 00 15 a9 02 07 89 0b 0f 00 -> write 15 to N7:11
        //   0f 00 00 16 a9 02 07 89 0a 00 00 -> write 0 to N7:10
        byte[] req1 = { 0x0F, 0x00, 0x00, 0x15, 0xA9, 0x02, 0x07, 0x89, 0x0B, 0x0F, 0x00 };
        byte[] rep1 = PcccHandler.Handle(req1, data);
        Assert(rep1.Length == 4 && rep1[0] == 0x4F && rep1[1] == 0x00 && rep1[2] == 0x00 && rep1[3] == 0x15,
            "captured A9 N7:11=15 reply STS 0 with echoed TNS");
        Assert(data.GetInt(7, BenchFiles.TypeN, 11) == 15, "N7:11 updated to 15");

        byte[] req2 = { 0x0F, 0x00, 0x00, 0x16, 0xA9, 0x02, 0x07, 0x89, 0x0A, 0x00, 0x00 };
        byte[] rep2 = PcccHandler.Handle(req2, data);
        Assert(rep2.Length == 4 && rep2[0] == 0x4F && rep2[1] == 0x00 && rep2[2] == 0x00 && rep2[3] == 0x16,
            "captured A9 N7:10=0 reply STS 0 with echoed TNS");
        Assert(data.GetInt(7, BenchFiles.TypeN, 10) == 0, "N7:10 updated to 0");

        // Additional captured values on N7:11: 10, 11, 16
        foreach (short v in new short[] { 10, 11, 16 })
        {
            byte[] req = PcccHandler.BuildA9(0x0B0B, 2, 7, BenchFiles.TypeN, 11, BitConverter.GetBytes(v));
            byte[] rep = PcccHandler.Handle(req, data);
            Assert(rep[1] == 0, $"A9 N7:11={v} STS 0");
            Assert(data.GetInt(7, BenchFiles.TypeN, 11) == v, $"N7:11={v}");
        }
    }

    private static void TestPcccA9ExtendedAndMultiWord()
    {
        var data = new DataTableImage();
        data.EnsureSize(7, BenchFiles.TypeN, 620); // N7:0..309
        data.EnsureSize(3, BenchFiles.TypeB, 40);

        // Multi-word write: 4 bytes to N7:10 and N7:11
        byte[] twoWords = { 0x34, 0x12, 0x78, 0x56 };
        byte[] repMulti = PcccHandler.Handle(PcccHandler.BuildA9(1, 4, 7, BenchFiles.TypeN, 10, twoWords), data);
        Assert(repMulti[1] == 0, "4-byte A9 write STS 0");
        Assert(data.GetWord(7, BenchFiles.TypeN, 10) == 0x1234 && data.GetWord(7, BenchFiles.TypeN, 11) == 0x5678,
            "N7:10 and N7:11 updated");

        // B3 word write
        byte[] repB3 = PcccHandler.Handle(PcccHandler.BuildA9(2, 2, 3, BenchFiles.TypeB, 5, BitConverter.GetBytes((ushort)0xA55A)), data);
        Assert(repB3[1] == 0 && data.GetWord(3, BenchFiles.TypeB, 5) == 0xA55A, "B3:5 updated via A9");

        // Extended 0xFF element addressing: N7:300 (300 = 0x012C -> FF 2C 01)
        byte[] extReq = PcccHandler.BuildA9(3, 2, 7, BenchFiles.TypeN, 300, BitConverter.GetBytes((short)1234));
        Assert(extReq[8] == 0xFF && extReq[9] == 0x2C && extReq[10] == 0x01, "BuildA9 encodes elem >= 0xFF with 0xFF prefix");
        byte[] repExt = PcccHandler.Handle(extReq, data);
        Assert(repExt[1] == 0 && data.GetInt(7, BenchFiles.TypeN, 300) == 1234, "extended 0xFF element write landed");

        // Extended 0xFF file addressing: N300:1 (file 300 = 0x012C)
        data.EnsureSize(300, BenchFiles.TypeN, 8);
        byte[] extFileReq = PcccHandler.BuildA9(4, 2, 300, BenchFiles.TypeN, 1, BitConverter.GetBytes((short)777));
        byte[] repExtFile = PcccHandler.Handle(extFileReq, data);
        Assert(repExtFile[1] == 0 && data.GetInt(300, BenchFiles.TypeN, 1) == 777, "extended 0xFF file write landed");

        // Flat I/O expansion slot write via A9 (reuses TryWritePccc)
        data.ConfigureIoSlots(new[] { (1, 1, 0), (2, 0, 1) }); // O0 embedded = 4 words (O0Bytes=8), Slot 2 = flat word 4
        int flatOutWord = BenchFiles.O0Bytes / 2;
        byte[] repIo = PcccHandler.Handle(PcccHandler.BuildA9(5, 2, 0, BenchFiles.TypeO, flatOutWord, BitConverter.GetBytes((ushort)0x00F0)), data);
        Assert(repIo[1] == 0 && data.GetWord(0, BenchFiles.TypeO, 2, 0) == 0x00F0, "flat O0 expansion write via A9 landed");
    }

    private static void TestPcccA9ValidationRefusals()
    {
        var data = new DataTableImage();
        data.EnsureSize(7, BenchFiles.TypeN, 24); // N7:0..11

        // Out-of-range element (N7:12)
        var repOor = PcccHandler.Handle(PcccHandler.BuildA9(1, 2, 7, BenchFiles.TypeN, 12, new byte[] { 1, 0 }), data);
        Assert(repOor[1] == 0x10, "out-of-range element rejected");

        // Unknown file
        var repFile = PcccHandler.Handle(PcccHandler.BuildA9(2, 2, 99, BenchFiles.TypeN, 0, new byte[] { 1, 0 }), data);
        Assert(repFile[1] == 0x10, "unknown file rejected");

        // Unknown type (0x66)
        var repType = PcccHandler.Handle(PcccHandler.BuildA9(3, 2, 0, 0x66, 0, new byte[] { 1, 0 }), data);
        Assert(repType[1] == 0x10, "unknown type rejected");

        // Truncated data (size=2, only 1 data byte)
        byte[] trunc = { 0x0F, 0x00, 0x04, 0x00, 0xA9, 0x02, 0x07, 0x89, 0x0B, 0x0F };
        Assert(PcccHandler.Handle(trunc, data)[1] == 0x10, "truncated data rejected");

        // Extra trailing byte (e.g. 3-address-field packet sent as A9)
        byte[] extra = { 0x0F, 0x00, 0x05, 0x00, 0xA9, 0x02, 0x07, 0x89, 0x0B, 0x00, 0x0F, 0x00 };
        Assert(PcccHandler.Handle(extra, data)[1] == 0x10, "extra trailing byte rejected");

        // Zero size
        byte[] zero = { 0x0F, 0x00, 0x06, 0x00, 0xA9, 0x00, 0x07, 0x89, 0x0B };
        Assert(PcccHandler.Handle(zero, data)[1] == 0x10, "zero size rejected");

        // Truncated 0xFF extended address
        byte[] badExt = { 0x0F, 0x00, 0x07, 0x00, 0xA9, 0x02, 0x07, 0x89, 0xFF, 0x01 };
        Assert(PcccHandler.Handle(badExt, data)[1] == 0x10, "truncated 0xFF extended address rejected");

        // Online-edit type 0x65 without DownloadController -> refused
        byte[] oeNoDl = PcccHandler.BuildA9(8, 6, 0, 0x65, 0, EdOpen);
        Assert(PcccHandler.Handle(oeNoDl, data)[1] == 0x10, "online-edit 0x65 refused when download controller not attached");
    }

    private static void TestPcccA9OverEnipLoopback()
    {
        using var host = new EmulatorHost(new LadderProgram("A9TEST", "1766-L32BWA", Array.Empty<ProgramFile>(), new Dictionary<string, DataFile>()));
        host.Data.EnsureSize(7, BenchFiles.TypeN, 40);
        host.Data.SetWord(7, BenchFiles.TypeN, 10, 0, 42);
        host.Start(IPAddress.Loopback, 0, 0, startScanner: false);
        using var c = LoopbackClient.Connect("127.0.0.1", host.Enip!.Port);
        c.ForwardOpen();

        byte[] rep1 = c.ExecuteConnected(new byte[] { 0x0F, 0x00, 0x00, 0x15, 0xA9, 0x02, 0x07, 0x89, 0x0B, 0x0F, 0x00 });
        Assert(rep1.Length >= 4 && rep1[0] == 0x4F && rep1[1] == 0x00, "ENIP A9 N7:11=15 STS 0");
        byte[] rep2 = c.ExecuteConnected(new byte[] { 0x0F, 0x00, 0x00, 0x16, 0xA9, 0x02, 0x07, 0x89, 0x0A, 0x00, 0x00 });
        Assert(rep2.Length >= 4 && rep2[0] == 0x4F && rep2[1] == 0x00, "ENIP A9 N7:10=0 STS 0");

        var n11 = c.ReadA2(7, BenchFiles.TypeN, 11, 0, 2);
        var n10 = c.ReadA2(7, BenchFiles.TypeN, 10, 0, 2);
        Assert(BitConverter.ToInt16(n11, 0) == 15, "ENIP A2 readback N7:11 == 15");
        Assert(BitConverter.ToInt16(n10, 0) == 0, "ENIP A2 readback N7:10 == 0");
    }

    private static void TestPcccA9WithDownloadController()
    {
        string tmpDir = Path.Combine(Path.GetTempPath(), "emu-a9-dl-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(tmpDir);
        try
        {
            File.WriteAllBytes(Path.Combine(tmpDir, "file00_type02_sys0.bin"), new byte[64]);
            using var h = new EmulatorHost(new LadderProgram("A9DLTEST", "1763-L16BWA", Array.Empty<ProgramFile>(), new Dictionary<string, DataFile>()));
            var dl = new DownloadController(h, tmpDir, enabled: true);
            h.Download = dl;
            h.Data.EnsureSize(7, BenchFiles.TypeN, 40);

            // Data-table 0xA9 write succeeds even when DownloadController is enabled.
            byte[] dtReq = { 0x0F, 0x00, 0x00, 0x15, 0xA9, 0x02, 0x07, 0x89, 0x0B, 0x0F, 0x00 };
            byte[] dtRep = PcccHandler.Handle(dtReq, h.Data, h.Download);
            Assert(dtRep[1] == 0 && h.Data.GetInt(7, BenchFiles.TypeN, 11) == 15, "data-table A9 succeeds with DownloadController enabled");

            // Online-edit 0xA9 burst still routes to OnlineEditController.
            Assert(A9(h, EdOpen)[1] == 0, "online-edit open STS 0");
            Assert(A9(h, EdInsert)[1] == 0, "online-edit insert STS 0");
            Assert(A9(h, EdClose)[1] == 0, "online-edit close STS 0");
            Assert(dl.Online.EditsPending && dl.Online.Accepts == 1, "online-edit state updated");

            // Non-data, non-0x65 target (type 0x66) is still refused.
            var wrong = new List<byte> { (byte)EdOpen.Length, 0x00, 0x66, 0x00 };
            wrong.AddRange(EdOpen);
            Assert(PcccHandler.Handle(PcccHandler.BuildReq(PcccHandler.CmdTyped, ++_dlTns, 0xA9, wrong), h.Data, h.Download)[1] == 0x10,
                "type 0x66 target refused");

            // While a download is open (0x80 01 -> 0x88 [0x56]), data-table 0xA9 is refused (like 0xAB).
            Assert(Pccc(h, 0x80, 0x01)[1] == 0, "switch to Program");
            Assert(Pccc(h, 0x88, 0x01, 0x01, 0x56)[1] == 0, "open download via 0x88/0x56");
            Assert(dl.DownloadOpen, "download is open");
            Assert(PcccHandler.Handle(dtReq, h.Data, h.Download)[1] == 0x10, "data-table A9 refused during open download");
        }
        finally
        {
            try { Directory.Delete(tmpDir, recursive: true); } catch { }
        }
    }
}
