using Studio500Emulator;

namespace Studio500Emulator.Tests;

/// <summary>
/// diagnostic status (06 03) replies compared with the bench captures.
/// Survey of every diag reply on the box: ../../../captures/diag-survey/survey.txt.
/// Layout per 1770-6.5.16 ch. 10 (SLC 5/03 p. 10-4/10-5, MicroLogix 1000 p. 10-6).
/// </summary>
public static partial class Program
{
    private static void RunDiagStatusTests()
    {
        Run("Diag: R4 download restore, byte-identical to capture lad4-n9-restore-r4 f124 (F8 during 0x11..0x12), f153 (FC after 0x12), f159 (Remote Run)", TestDiagDownloadOwnerByte);
        Run("Diag: checksum fault 0x0012 matches recover capture f17 bytes 1-20 and 23-25 (12 00 21 20 .. 30 FC 01); program ID = SYS 0 0x2A (bench 0xAA91 UNKNOWN)", TestDiagFaultMajorError);
        Run("Diag: an installed I/O force sets S2:1 bit 6 (0x0026 -> 0x0066 -> 0x0026) as force capture f4 / f818 / f9181 (1763-RM001D S:1/6)", TestDiagForcesInstalled);
        Run("Diag: online-edit byte 1 and owner byte follow capture g (00/F8, 90/F8, 80/FC, 80/F8, C0/FC, C0/F8, 10/F8, 00/FC)", TestDiagOnlineEditBytes);
    }

    const string DiagHead = "00EE4A9C23313736332D4C4543202020";

    private static byte[] DiagData(EmulatorHost h)
    {
        var r = PcccHandler.Handle(PcccHandler.BuildReq(PcccHandler.CmdDiag, ++_dlTns, PcccHandler.FncDiagStatus, new List<byte>()), h.Data, h.Download);
        Assert(r[0] == 0x46 && r[1] == 0, "diag reply CMD 0x46 STS 0, got " + Convert.ToHexString(r));
        return r.AsSpan(4).ToArray();
    }

    private static string DiagHex(EmulatorHost h) => Convert.ToHexString(DiagData(h));

    /// <summary>Compare with a captured reply, all 25 bytes, or with bytes 21-22 (program ID) replaced by the emulator's SYS 0 0x2A.</summary>
    private static void AssertDiag(EmulatorHost h, string capturedHex, string what, bool samePid = true)
    {
        var got = DiagData(h);
        var want = Convert.FromHexString(capturedHex);
        Assert(got.Length == 25 && want.Length == 25, $"{what}: 25 bytes");
        if (!samePid) { want[20] = got[20]; want[21] = got[21]; }
        Assert(got.AsSpan().SequenceEqual(want), $"{what}: want {Convert.ToHexString(want)} got {Convert.ToHexString(got)}");
    }

    private static void TestDiagDownloadOwnerByte()
    {
        var r4 = R4Upload();
        var (h, _) = NewDownloadHost(r4);
        using var _h = h;
        AssertDiag(h, DiagHead + "00002600D3BA30FC01", "R4 Remote Run idle (f159 shape)");
        Assert(SendImageTo52(h, FolderFiles(r4)) == 0, "R4 0x52 STS 0");
        AssertDiag(h, DiagHead + "00002100D3BA30F801", "between 0x52 and 0x12, edit resource held (f124-146)");
        Assert(Pccc(h, 0x12)[1] == 0, "0x12");
        AssertDiag(h, DiagHead + "00002100D3BA30FC01", "after 0x12, Remote Program (f153)");
        Assert(Pccc(h, 0x80, 0x06)[1] == 0, "0x80 06");
        AssertDiag(h, DiagHead + "00002600D3BA30FC01", "after 0x80 06, Remote Run (f159)");
    }

    private static void TestDiagFaultMajorError()
    {
        var r4 = R4Upload();
        var (h, _) = NewDownloadHost(r4);
        using var _h = h;
        var bad = FolderFiles(r4);
        bad.First(f => f.Type == 0x02).Bytes[0x2A] ^= 0x01;
        Assert(SendImageTo52(h, bad) == 0xF0, "0x52 STS 0xF0");
        Assert(Pccc(h, 0x12)[1] == 0, "0x12");
        AssertDiag(h, DiagHead + "1200212091AA30FC01", "faulted 0x0012 (recover f17)", samePid: false);
        var d = DiagData(h);
        Assert(Word(d, 20) == 0xBAD3, "emulator keeps R4 and reports SYS 0 0x2A 0xBAD3 (bench reported 0xAA91: UNKNOWN)");
        Assert(SendImageTo52(h, FolderFiles(r4)) == 0 && Pccc(h, 0x12)[1] == 0, "good R4 download clears the fault");
        AssertDiag(h, DiagHead + "00002100D3BA30FC01", "after recovery, Remote Program (recover f145)");
    }

    private static void TestDiagForcesInstalled()
    {
        var r4 = R4Upload();
        var (h, _) = NewDownloadHost(r4);
        using var _h = h;
        AssertDiag(h, DiagHead + "00002600A20330FC01", "no force (force capture f4-810)", samePid: false);
        h.Io.SetInputForce(0, 0x0001, 0x0001);
        AssertDiag(h, DiagHead + "00006600A20330FC01", "input force installed (f818-9173)", samePid: false);
        Assert((h.Data.GetWord(2, BenchFiles.TypeS, 1, 0) & 0x40) == 0, "S2:1 data word itself is unchanged (diag-only, see notes)");
        h.Io.SetInputForce(0, 0, 0);
        AssertDiag(h, DiagHead + "00002600A20330FC01", "forces removed (f9181-10979)", samePid: false);
        h.Io.SetOutputForce(0, 0x0001, 0x0001);
        Assert(DiagData(h)[18] == 0x66, "an output force also sets bit 6 (RM001D S:1/6: inputs or outputs)");
        h.Io.SetOutputForce(0, 0, 0);
        Assert(DiagData(h)[18] == 0x26, "output force removed");
    }

    private static void TestDiagOnlineEditBytes()
    {
        var r4 = R4Upload();
        var (h, _) = NewDownloadHost(r4);
        using var _h = h;
        byte[] Raw(string hex) => PcccHandler.Handle(Convert.FromHexString(hex), h.Data, h.Download);
        void Ok(string hex, string what) { var r = Raw(hex); Assert(r[0] == 0x4F && r[1] == 0, what + " STS 0, got " + Convert.ToHexString(r)); }
        // Program IDs in g change as the real PLC applies the edit (D80C -> 3159 -> 27F7); the emulator does not
        // apply type 0x65 records, so bytes 21-22 are compared against its own SYS 0 0x2A.
        Ok("0F008C91A906006500010101001100", "f64232 open");
        AssertDiag(h, DiagHead + "00002600D80C30F801", "f64235", samePid: false);
        Ok("0F008F91A92400650001010203901A040016005A06892F160039080103B04F0F002F080103B04F0E006D023159", "f64239 accept body");
        AssertDiag(h, "90" + DiagHead[2..] + "00002600315930F801", "f64242", samePid: false);
        Ok("0F009191A906006500010101001200", "f64243 close");
        AssertDiag(h, "80" + DiagHead[2..] + "00002600315930FC01", "f64246", samePid: false);
        Ok("0F008DA0A906006500010101001100", "f71942 open");
        AssertDiag(h, "80" + DiagHead[2..] + "00002600315930F801", "f71951", samePid: false);
        Ok("0F0090A0A906006500010101001400", "f71952 test");
        Ok("0F0091A0A906006500010101001200", "f71954 close");
        AssertDiag(h, "C0" + DiagHead[2..] + "00002600315930FC01", "f71957", samePid: false);
        Ok("0F00BCABA906006500010101001100", "f77681 open");
        AssertDiag(h, "C0" + DiagHead[2..] + "00002600315930F801", "f77684", samePid: false);
        Ok("0F00BFABA908006500010101000A0227F7", "f77688 assemble");
        AssertDiag(h, "10" + DiagHead[2..] + "0000260027F730F801", "f77691", samePid: false);
        Ok("0F00C1ABA906006500010101001200", "f77692 close");
        AssertDiag(h, DiagHead + "0000260027F730FC01", "f77695", samePid: false);
    }
}
