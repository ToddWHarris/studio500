using Studio500Emulator;
using Studio500Emulator.MachineSim;

namespace Studio500Emulator.Tests;

/// <summary>
/// I/O force PCCC from the bench capture bench/captures/20261124-1630-force.pcapng
/// (RSLogix 500 online on the ML1100 FRN 9 at the bench PLC, 4:30:50 to 4:32:22 PM ET).
/// Decode: docs/bench-capture-decode-20261124-force-clearmem.md,
/// section "Force frame semantics for emulation (0F AB, 0F 63)".
/// Request and reply bytes below are copied from tools/pcap/force.jsonl (same capture).
/// Program on the bench was checksum 0x03A2, not R4; diag program-ID bytes are not compared.
/// </summary>
public static partial class Program
{
    // Frame 316 req / 317 rep: A2 read of input force file (file 1, type 0xA2), 24 bytes, all unforced.
    const string F316Req = "0F00A5B4A21801A20000";
    const string F317Rep = "4F00A5B4" + "0000FFFF0000FFFF0000FFFF0000FFFF0000FFFF0000FFFF";

    // Frame 813 req / 814 rep: 0F AB Force I:0/0 ON. Frame 815/816: read-back, pair 0 = 0001 FFFF.
    const string F813Req = "0F005BB5AB0401A20000010001000100";
    const string F814Rep = "4F005BB5";
    const string F815Req = "0F005CB5A21801A20000";
    const string F816Rep = "4F005CB5" + "0100FFFF0000FFFF0000FFFF0000FFFF0000FFFF0000FFFF";

    // Frame 1295 req / 1296 rep: A2 read of output force file (file 0, type 0xA1), 16 bytes, all unforced.
    const string F1295Req = "0F004AB6A21000A10000";
    const string F1296Rep = "4F004AB6" + "0000FFFF0000FFFF0000FFFF0000FFFF";

    // Frame 1502 req / 1504 rep: 0F AB Force O:0/0 ON. Frame 1509/1510: read-back, pair 0 = 0001 FFFF.
    const string F1502Req = "0F00B1B6AB0400A10000010001000100";
    const string F1504Rep = "4F00B1B6";
    const string F1509Req = "0F00B4B6A21000A10000";
    const string F1510Rep = "4F00B4B6" + "0100FFFF0000FFFF0000FFFF0000FFFF";

    // Frame 9172 req / 9175 rep: 0F 63 0F Remove All Forces.
    const string F9172Req = "0F00A7C5630F";
    const string F9175Rep = "4F00A7C5";

    private static void RunForceTests()
    {
        Run("Force: captured 0F AB I:0/0 and O:0/0, A2 read-back, and 0F 63 0F replies match frames 813/814, 815/816, 1502/1504, 1509/1510, 9172/9175", TestForceCapturedRequestReply);
        Run("Force: unforced table reads match frames 316/317 and 1295/1296; 0F 63 0F resets pairs to 0000 FFFF (MEDIUM, no post-clear table read in the capture)", TestForceUnforcedAndRemoveAllTables);
        Run("Force: 0F AB sets diag S2:1 bit 6 (0x26 to 0x66, frame 818); 0F 63 0F clears it (frame 9181, 1763-RM001D p. 469)", TestForceDiagInstalledBit);
        Run("Force: input scan writes the forced state into I: (1763-RM001D p. 27); output force changes the terminals, not O:", TestForceAppliedInScan);
        Run("Force: 0F 63 with a byte other than 0x0F is refused (STS 0x10); not captured, UNKNOWN on the bench", TestForceRemoveAllUnknownByteRefused);
        Run("Force 1.2.1: an admin-API force reads back over 0F A2 the same as a PCCC force (one force store)", TestForceAdminReadsBackOverPccc);
        Run("Force 1.2.1: S2:1 bit 6 Forces Installed read over 0F A2 follows the force tables", TestS21ForcesInstalledInDataFile);
        Run("Force 1.2.1: 0F AB Force OFF (A 0, B 0, UNCONFIRMED layout) and remove one force (A 0, B 1) on the emulator", TestForceOffAndRemoveOne);
    }

    private static void TestForceAdminReadsBackOverPccc()
    {
        var r4 = R4Upload();
        var (h, _) = NewDownloadHost(r4);
        using var _h = h;
        h.ForceInput("{\"word\":0,\"bit\":3,\"value\":true}");
        AssertHex(ForcePccc(h, "0F000100A21801A20000"), "4F000100" + "0800FFFF0000FFFF0000FFFF0000FFFF0000FFFF0000FFFF", "admin Force I:0/3 ON read over 0F A2");
        h.ForceOutput("{\"word\":0,\"bit\":2,\"value\":false}");
        AssertHex(ForcePccc(h, "0F000200A21000A10000"), "4F000200" + "0000FBFF0000FFFF0000FFFF0000FFFF", "admin Force O:0/2 OFF read over 0F A2");
        AssertHex(ForcePccc(h, F9172Req), F9175Rep, "Remove All");
        AssertHex(ForcePccc(h, "0F000300A21801A20000"), "4F000300" + "0000FFFF0000FFFF0000FFFF0000FFFF0000FFFF0000FFFF", "input table after Remove All");
        Assert(!h.Io.AnyInputForce && !h.Io.AnyOutputForce, "Remove All clears the scan forces");
    }

    private static void TestS21ForcesInstalledInDataFile()
    {
        var r4 = R4Upload();
        var (h, _) = NewDownloadHost(r4);
        using var _h = h;
        static int S21(byte[] rep) => rep[4] | (rep[5] << 8);
        Assert((S21(ForcePccc(h, "0F000900A20202840100")) & 0x40) == 0, "S2:1/6 clear before any force");
        AssertHex(ForcePccc(h, "0F000A00AB0401A20000010001000100"), "4F000A00", "Force I:0/0 ON");
        Assert((S21(ForcePccc(h, "0F000B00A20202840100")) & 0x40) != 0, "S2:1/6 set while a force is installed");
        AssertHex(ForcePccc(h, F9172Req), F9175Rep, "Remove All");
        Assert((S21(ForcePccc(h, "0F000C00A20202840100")) & 0x40) == 0, "S2:1/6 clear after Remove All");
    }

    private static void TestForceOffAndRemoveOne()
    {
        var r4 = R4Upload();
        var (h, _) = NewDownloadHost(r4);
        using var _h = h;
        // Force I:0/1 OFF: mask 0x0002, A 0x0000, B 0x0000.
        AssertHex(ForcePccc(h, "0F000400AB0401A20000020000000000"), "4F000400", "Force I:0/1 OFF");
        AssertHex(ForcePccc(h, "0F000500A21801A20000"), "4F000500" + "0000FDFF0000FFFF0000FFFF0000FFFF0000FFFF0000FFFF", "I table after Force OFF");
        Assert(h.Io.InputForceMask(0) == 0x0002 && h.Io.InputForceValue(0) == 0, "scan force: I:0/1 forced OFF");
        // Force I:0/0 ON, then remove only I:0/1 (mask 0x0002, A 0, B 0x0002).
        AssertHex(ForcePccc(h, "0F000600AB0401A20000010001000100"), "4F000600", "Force I:0/0 ON");
        AssertHex(ForcePccc(h, "0F000700AB0401A20000020000000200"), "4F000700", "remove force I:0/1");
        AssertHex(ForcePccc(h, "0F000800A21801A20000"), "4F000800" + "0100FFFF0000FFFF0000FFFF0000FFFF0000FFFF0000FFFF", "I table: only I:0/0 ON left");
        Assert(h.Io.InputForceMask(0) == 0x0001 && h.Io.InputForceValue(0) == 0x0001, "scan force: only I:0/0 ON");
    }

    private static byte[] ForcePccc(EmulatorHost h, string hex)
        => PcccHandler.Handle(Convert.FromHexString(hex), h.Data, h.Download, h.Io);

    private static void AssertHex(byte[] got, string wantHex, string what)
    {
        string gotHex = Convert.ToHexString(got);
        Assert(gotHex.Equals(wantHex, StringComparison.OrdinalIgnoreCase), $"{what}: want {wantHex} got {gotHex}");
    }

    private static void TestForceCapturedRequestReply()
    {
        var r4 = R4Upload();
        var (h, _) = NewDownloadHost(r4);
        using var _h = h;

        AssertHex(ForcePccc(h, F813Req), F814Rep, "f813/f814 Force I:0/0 ON");
        AssertHex(ForcePccc(h, F815Req), F816Rep, "f815/f816 input force-table read-back");

        AssertHex(ForcePccc(h, F1502Req), F1504Rep, "f1502/f1504 Force O:0/0 ON");
        AssertHex(ForcePccc(h, F1509Req), F1510Rep, "f1509/f1510 output force-table read-back");

        AssertHex(ForcePccc(h, F9172Req), F9175Rep, "f9172/f9175 Remove All Forces");
        // After Remove All, a table read was not in the capture (MEDIUM expected reset).
        var afterI = ForcePccc(h, F316Req);
        AssertHex(afterI, F317Rep, "input force table after 0F 63 0F (MEDIUM)");
        var afterO = ForcePccc(h, F1295Req);
        AssertHex(afterO, F1296Rep, "output force table after 0F 63 0F (MEDIUM)");
    }

    private static void TestForceUnforcedAndRemoveAllTables()
    {
        var r4 = R4Upload();
        var (h, _) = NewDownloadHost(r4);
        using var _h = h;
        AssertHex(ForcePccc(h, F316Req), F317Rep, "f316/f317 unforced input force file");
        AssertHex(ForcePccc(h, F1295Req), F1296Rep, "f1295/f1296 unforced output force file");
    }

    private static void TestForceDiagInstalledBit()
    {
        var r4 = R4Upload();
        var (h, _) = NewDownloadHost(r4);
        using var _h = h;
        AssertDiag(h, DiagHead + "00002600D3BA30FC01", "no force (force capture f4 shape, R4 program ID)");
        Assert(ForcePccc(h, F813Req)[1] == 0, "I:0/0 force STS 0");
        AssertDiag(h, DiagHead + "00006600D3BA30FC01", "after 0F AB to input force table (f818 shape)");
        Assert((h.Data.GetWord(2, BenchFiles.TypeS, 1, 0) & 0x40) == 0,
            "S2:1 data word itself is unchanged (no A2 read of S2:1 with a force in the capture; diag-only, same as TestDiagForcesInstalled)");
        Assert(ForcePccc(h, F9172Req)[1] == 0, "Remove All STS 0");
        AssertDiag(h, DiagHead + "00002600D3BA30FC01", "after 0F 63 0F (f9181 shape)");

        Assert(ForcePccc(h, F1502Req)[1] == 0, "O:0/0 force STS 0");
        Assert(DiagData(h)[18] == 0x66, "an output force also sets diag bit 6 (RM001D p. 469: inputs or outputs)");
        Assert(ForcePccc(h, F9172Req)[1] == 0, "Remove All after output force");
        Assert(DiagData(h)[18] == 0x26, "diag bit 6 clear after Remove All");
    }

    private static void TestForceAppliedInScan()
    {
        var r4 = R4Upload();
        var (h, _) = NewDownloadHost(r4);
        using var _h = h;

        // Input: 1763-RM001D p. 27 (lines 1233-1237): when an input is forced, the value in the
        // input data file is set to the user-defined state. Bit 1 is left unforced.
        h.Data.SetWord(1, BenchFiles.TypeI, 0, 0, 0x0002);
        Assert(ForcePccc(h, F813Req)[1] == 0, "I force STS 0");
        h.Io.ApplyInputScan(h.Data);
        ushort i0 = h.Data.GetWord(1, BenchFiles.TypeI, 0, 0);
        Assert(i0 == 0x0003, "I:0/0 forced ON, I:0/1 left at 1, got 0x" + i0.ToString("X4"));

        // Output: 1763-RM001D p. 27 (lines 1248-1253): the output file is unaffected; the
        // physical output is set to the forced state. Host is in Remote Run (NewDownloadHost).
        h.Data.SetWord(0, BenchFiles.TypeO, 0, 0, 0x0002);
        Assert(ForcePccc(h, F1502Req)[1] == 0, "O force STS 0");
        Assert(h.Data.GetWord(0, BenchFiles.TypeO, 0, 0) == 0x0002, "O: file unchanged by the force");
        ushort phys = h.Sim.Outputs.Get(0);
        Assert((phys & 0x0001) != 0, "physical O:0/0 forced ON, got 0x" + phys.ToString("X4"));
        Assert((phys & 0x0002) != 0, "unforced O:0/1 follows the output file");

        Assert(ForcePccc(h, F9172Req)[1] == 0, "Remove All");
        h.Data.SetWord(1, BenchFiles.TypeI, 0, 0, 0x0002);
        h.Io.ApplyInputScan(h.Data);
        Assert(h.Data.GetWord(1, BenchFiles.TypeI, 0, 0) == 0x0002, "after Remove All, I: follows the unforced value");
        Assert(h.Sim.Outputs.Get(0) == 0x0002, "after Remove All, physical outputs follow O:");
    }

    private static void TestForceRemoveAllUnknownByteRefused()
    {
        var r4 = R4Upload();
        var (h, _) = NewDownloadHost(r4);
        using var _h = h;
        Assert(ForcePccc(h, F813Req)[1] == 0, "install a force first");
        // Not in the capture. the suite's decode: emulate only the captured 0x0F and refuse anything else.
        var r = ForcePccc(h, "0F00A7C56300");
        Assert(r.Length == 4 && r[0] == 0x4F && r[1] == 0x10, "0F 63 00 STS 0x10, got " + Convert.ToHexString(r));
        Assert(DiagData(h)[18] == 0x66, "refused 0F 63 left the installed force alone");
        var r2 = ForcePccc(h, "0F00A7C563");
        Assert(r2.Length == 4 && r2[1] == 0x10, "0F 63 with no data byte STS 0x10");
        Assert(ForcePccc(h, F9172Req)[1] == 0, "captured 0F 63 0F still works");
        Assert(DiagData(h)[18] == 0x26, "captured Remove All cleared the force");
    }
}
