// Copyright (c) Bartlow Enterprises. All rights reserved.
// Offline: re-encode the cap1 Bench1400_CAP1 image (2 Dec 2026 RSLogix download to
// the bench PLC) and rebuild the 1766 DownloadPlan. No network. No invented opcodes.
using System.Security.Cryptography;
using Studio500.Core.Plc;
using Studio500.Core.Security;
using Studio500.Ladder;
using Ins = Studio500.Ladder.Instruction;

namespace Studio500.Ladder.Verify;

public static class Cap1EncodeChecks
{
    public static string? FixtureDir()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d is not null)
        {
            var p = Path.Combine(d.FullName, "src", "Studio500.Ladder.Verify", "fixtures", "bench-1400-20261202-cap1");
            if (Directory.Exists(p) && File.Exists(Path.Combine(p, "file00_type03_SYS0.bin"))) return p;
            d = d.Parent;
        }
        return null;
    }

    static Operand BitB(int bit) => new(OperandKind.Address, 'B', 3, 0, 0, Bit: bit);
    static Operand WordN(int elem) => new(OperandKind.Address, 'N', 7, elem, 0);
    static Operand StructT(int elem = 0) => new(OperandKind.Address, 'T', 4, elem, 0);
    static Operand StructC(int elem) => new(OperandKind.Address, 'C', 5, elem, 0);
    static Operand Imm(int v) => Operand.Immediate(v.ToString(System.Globalization.CultureInfo.InvariantCulture));
    static Ins Op(string mn, params Operand[] ops) => new(mn, ops);
    static Ins Ton(Operand t) => new("TON", new[] { t }, new Dictionary<string, string?> { ["time_base"] = "0.01" });
    static Rung R(int n, params LadderElement[] els) => new(n, els);

    /// <summary>The 10 logic rungs of Bench1400_CAP1, from the identical PROGRAM FILES streams in both .RSS files.</summary>
    public static ProgramFile Cap1Ladder2() => new(2, "MAIN", new[]
    {
        R(0, Op("XIC", BitB(0)), Op("OTE", BitB(1))),
        R(1, Op("XIC", BitB(2)), Op("OTL", BitB(3))),
        R(2, Op("XIC", BitB(4)), Op("OTU", BitB(3))),
        R(3, Op("EQU", WordN(0), Imm(5)), Op("OTE", BitB(5))),
        R(4, Op("GRT", WordN(1), Imm(10)), Op("OTE", BitB(6))),
        R(5, Op("XIC", BitB(7)), Op("CLR", WordN(2))),
        R(6, Op("XIC", BitB(8)), Op("CTU", StructC(0))),
        R(7, Op("XIC", BitB(9)), Op("CTD", StructC(1))),
        R(8, Op("XIC", BitB(10)), Ton(StructT(0))),
        R(9, Op("XIC", BitB(11)), Op("MOV", Imm(7), WordN(3))),
    }, hasEndRung: true);

    /// <summary>Proven-instruction subset used as BENCH_1400_R0 for a 1400 download (no XIO, JSR, LES, RES, or I/O or T/C bits).</summary>
    public static ProgramFile ProvenR0Ladder2() => new(2, "MAIN", new[]
    {
        R(0, Op("XIC", BitB(0)), Ton(StructT(0))),
        R(1, Op("XIC", BitB(1)), Op("OTE", BitB(2))),
        R(2, Op("MOV", Imm(123), WordN(0))),
        R(3, Op("CLR", WordN(1))),
        R(4, Op("EQU", WordN(0), Imm(123)), Op("OTE", BitB(3))),
        R(5, Op("GRT", WordN(0), Imm(0)), Op("OTE", BitB(4))),
        R(6, Op("XIC", BitB(5)), Op("CTU", StructC(0))),
        R(7, Op("XIC", BitB(6)), Op("CTD", StructC(1))),
        R(8, Op("XIC", BitB(7)), Op("OTL", BitB(8))),
        R(9, Op("XIC", BitB(9)), Op("OTU", BitB(8))),
    }, hasEndRung: true);

    public static void Run(Action<string, bool, string> check, Action<string> info)
    {
        void C(string l, bool c, string d = "") => check(l, c, d);
        var dir = FixtureDir();
        if (dir is null)
        {
            info("- SKIP: cap1 fixture checks (fixture not present: fixtures/bench-1400-20261202-cap1)");
            return;
        }
        info("cap1 fixture " + dir);

        var sys0 = File.ReadAllBytes(Path.Combine(dir, "file00_type03_SYS0.bin"));
        var wantLad = File.ReadAllBytes(Path.Combine(dir, "file02_type22_LAD.bin"));
        var wantT24 = File.ReadAllBytes(Path.Combine(dir, "file00_type24_TYPE24.bin"));
        var wantT49 = File.ReadAllBytes(Path.Combine(dir, "file01_type49_T49.bin"));
        var wantT = File.ReadAllBytes(Path.Combine(dir, "file04_type86_T.bin"));
        var wantC = File.ReadAllBytes(Path.Combine(dir, "file05_type87_C.bin"));
        var wantN = File.ReadAllBytes(Path.Combine(dir, "file07_type89_N.bin"));
        var wantB = File.ReadAllBytes(Path.Combine(dir, "file03_type85_B.bin"));
        var wantO = File.ReadAllBytes(Path.Combine(dir, "file00_type82_O.bin"));
        var wantI = File.ReadAllBytes(Path.Combine(dir, "file01_type83_I.bin"));

        C("cap1 SYS 0 is 392 bytes, Is1400, name UNTITLED",
            sys0.Length == 392 && Sys0Directory.Is1400(sys0)
            && System.Text.Encoding.ASCII.GetString(sys0, 0, 8) == "UNTITLED");
        C("cap1 T49 contains word-swapped 192.0.2.251 at offset 38 (00 c0 fb 02) and not .250/.70/.71",
            wantT49.Length == 266 && wantT49[38] == 0xA8 && wantT49[39] == 0xC0 && wantT49[40] == 0xFB && wantT49[41] == 0x01
            && DownloadPlan.Channel1ContainsIp(wantT49, 192, 0, 2, 251)
            && !DownloadPlan.Channel1ContainsIp(wantT49, 192, 0, 2, 250)
            && !DownloadPlan.Channel1ContainsIp(wantT49, 192, 0, 2, 70)
            && !DownloadPlan.Channel1ContainsIp(wantT49, 192, 0, 2, 71));

        var ents = Sys0Directory.Parse1400(sys0);
        C("cap1 directory: second 0x47 is file 2, 0x4D is file 3, 0xED/EE are files 1/2, LAD is file 2 size 260",
            ents.Count(e => e.Type == 0x47 && e.File == 0 && e.SkipReason is null) == 1
            && ents.Count(e => e.Type == 0x47 && e.File == 2 && e.SkipReason is null) == 1
            && ents.Any(e => e.Type == 0x4D && e.File == 3 && e.Size == 102)
            && ents.Any(e => e.Type == 0xED && e.File == 1)
            && ents.Any(e => e.Type == 0xEE && e.File == 2)
            && ents.Any(e => e.Type == 0x22 && e.File == 2 && e.Size == 260));

        var amap = new AddressMap(BinaryCodec.ParseDirectory(sys0));
        byte[] gotLad;
        try { gotLad = BinaryCodec1400.EncodeLadderFile(Cap1Ladder2(), amap); }
        catch (Exception ex)
        {
            C("encode cap1 LAD 2 does not throw", false, ex.GetType().Name + ": " + ex.Message);
            return;
        }
        C("re-encoded cap1 LAD 2 is 260 bytes and byte-identical to the 0xAA write image",
            gotLad.Length == 260 && gotLad.SequenceEqual(wantLad),
            gotLad.Length != wantLad.Length
                ? $"got {gotLad.Length} want {wantLad.Length}"
                : FirstDiff(gotLad, wantLad));

        var gotT = BinaryCodec1400.TimerOrCounter(100);
        var gotC = BinaryCodec1400.TimerOrCounter(10).Concat(BinaryCodec1400.TimerOrCounter(10)).ToArray();
        var gotN = BinaryCodec1400.Integers(0, 0, 0, 0);
        var gotB = BinaryCodec1400.Zeros(2);
        var gotO = BinaryCodec1400.Zeros(12);
        var gotI = BinaryCodec1400.Zeros(16);
        C("re-encoded cap1 T4:0 (PRE 100, ACC 0, CTL 0) matches the write image", gotT.SequenceEqual(wantT));
        C("re-encoded cap1 C5:0 and C5:1 (PRE 10) match the write image", gotC.SequenceEqual(wantC));
        C("re-encoded cap1 N7:0-3, B3, O, and I (zeros, cap1 sizes) match the write images",
            gotN.SequenceEqual(wantN) && gotB.SequenceEqual(wantB) && gotO.SequenceEqual(wantO) && gotI.SequenceEqual(wantI));
        C("cap1 SYS 0 (392) and T49 (266) fixture hashes match the captured write images (template, not rebuilt)",
            Sha(sys0) == "995231bdb0b04e958795b3bb9de50b318b71df304b8628e83e1431cd27193e92"
            && Sha(wantT49) == "bc680439f567022c3eff156d00ecc67beda07ebb34b3233272df2e93ff70d5b4");

        // Directory tail for LAD 2 = CRC-16/ARC word-swapped over the 6-byte rung headers (1100 rule, confirmed on cap1).
        var ladEnt = ents.First(e => e.Type == 0x22 && e.File == 2);
        int tail = Convert.ToInt32(ladEnt.Tail[6..8] + ladEnt.Tail[4..6], 16);
        C("cap1 SYS 0 type 0x22 tail matches LadderTail of the captured (and re-encoded) LAD 2",
            Sys0Image.LadderTail(wantLad) == tail && Sys0Image.LadderTail(gotLad) == tail,
            $"want 0x{tail:X4} captured 0x{Sys0Image.LadderTail(wantLad):X4} encoded 0x{Sys0Image.LadderTail(gotLad):X4}");
        C("cap1 type 0x24 tail is CRC-16/ARC word-swapped over the 64-byte file; word 8 is the image end 0x5378",
            Sys0Image.ArcWordSwapped(wantT24) == Convert.ToInt32("1ee9", 16)
            && System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(wantT24.AsSpan(16)) == 0x5274 + 260);

        var files = DownloadPlan.LoadFolderInDirectoryOrder1400(dir);
        C("LoadFolderInDirectoryOrder1400: SYS 0 first, then directory order, 27 files (SYS0 + 26 written types)",
            files.Count >= 27 && files[0].Type == 0x03 && files[0].Bytes.Length == 392
            && files.Any(f => f.File == 2 && f.Type == 0x22 && f.Bytes.SequenceEqual(wantLad))
            && files.Any(f => f.File == 2 && f.Type == 0x47 && f.Bytes.Length == 90),
            "count=" + files.Count);

        List<DownloadStep> plan;
        try { plan = DownloadPlan.Build1766(files, Download1766Mode.Cap1Replay, "192.0.2.251"); }
        catch (Exception ex)
        {
            C("Build1766 cap1 replay does not throw", false, ex.Message);
            return;
        }
        var gotKeys = plan.Select(st => DownloadPlan.RequestKey(st.Request)).ToList();
        var wantKeys = File.ReadAllLines(Path.Combine(dir, "cap1-download-requests.txt"))
            .Select(l => l.Trim()).Where(l => l.Length > 0).ToList();
        int mism = -1;
        if (gotKeys.Count == wantKeys.Count)
        {
            for (int i = 0; i < gotKeys.Count; i++)
                if (!string.Equals(gotKeys[i], wantKeys[i], StringComparison.OrdinalIgnoreCase)) { mism = i; break; }
        }
        C("Build1766 Cap1Replay produces the same 60 TNS-zeroed PCCC requests as the capture (0x88 through 0x80 06, no 0x8F)",
            gotKeys.Count == wantKeys.Count && mism < 0,
            gotKeys.Count != wantKeys.Count
                ? $"got {gotKeys.Count} want {wantKeys.Count}"
                : mism >= 0
                    ? $"first mismatch step {mism} {plan[mism].Label} got {gotKeys[mism]} want {wantKeys[mism]}"
                    : "");
        int writes = plan.Count(st => st.Kind == DownloadStepKind.Write);
        int reads = plan.Count(st => st.Kind == DownloadStepKind.ReadCheck);
        int infoReads = plan.Count(st => st.Kind == DownloadStepKind.ReadInfo);
        C("Build1766 Cap1Replay: 46 typed writes, 8 channel read-checks (0x47/0x49/0x47, each 2 bytes short), one type 0x48 ReadInfo, no 0x8F",
            writes == 46 && reads == 8 && infoReads == 1 && plan.Any(st => st.Kind == DownloadStepKind.ModeRun)
            && plan.All(st => st.Kind != DownloadStepKind.ModeProgram)
            && plan.All(st => st.Kind != DownloadStepKind.ApplyPort),
            $"writes={writes} reads={reads}");

        var live = DownloadPlan.Build1766(files, Download1766Mode.LeaveProgram, "192.0.2.251");
        C("Build1766 LeaveProgram starts with 0x80 01, has no 0x80 06 and no 0x8F, and the middle matches Cap1Replay without those mode steps",
            live[0].Kind == DownloadStepKind.ModeProgram
            && live.All(st => st.Kind != DownloadStepKind.ModeRun)
            && live.All(st => st.Kind != DownloadStepKind.ApplyPort)
            && live.Count == plan.Count // cap1 has ModeRun, live has ModeProgram, same length
            && DownloadPlan.RequestKey(live[0].Request) == "0f0000008001");

        // 1100 Build must still refuse a 1400 image (type 0x03, no type 0x02).
        bool threw1100 = false;
        try { DownloadPlan.Build(files); }
        catch (InvalidDataException) { threw1100 = true; }
        C("1100 DownloadPlan.Build still refuses a type 0x03 image (does not silently use the 1100 SYS 0 path)", threw1100);

        // Still-unproven refusals (cap2 added XIO, LES, JSR, RES, TON 1.0/0.001, and I/O and T/C bits).
        C("1400 encoder still refuses TOF and TON 0.1 (not in cap1 or cap2)",
            Refuses(() => BinaryCodec1400.EncodeRung(new[] { Op("TOF", StructT()) }, amap))
            && Refuses(() => BinaryCodec1400.EncodeRung(new[] { new Ins("TON", new[] { StructT() }, new Dictionary<string, string?> { ["time_base"] = "0.1" }) }, amap)));

        byte[] r0;
        try { r0 = BinaryCodec1400.EncodeLadderFile(ProvenR0Ladder2(), amap); }
        catch (Exception ex)
        {
            C("proven-instruction BENCH_1400_R0 LAD 2 encodes", false, ex.Message);
            return;
        }
        var r0Split = BinaryCodec.SplitRungs(r0);
        C("proven-instruction BENCH_1400_R0 LAD 2: 11 rungs, headers 00 00, CRC-16/ARC, last body 30 00, not equal to cap1 (different program)",
            r0Split.Count == 11
            && r0Split.All(x => x.Raw[0] == 0x00 && x.Raw[1] == 0x00 && BinaryCodec.RungChecksum(x.Raw.AsSpan(6)) == x.Checksum)
            && r0Split[^1].Raw.AsSpan(6).SequenceEqual(new byte[] { 0x30, 0x00 })
            && !r0.SequenceEqual(wantLad),
            $"bytes={r0.Length} rungs={r0Split.Count}");

        var eng = new[] { UserStore.EngineerRole };
        C("write switch refuses Engineer download to PLC addresses not on the configured allowlist (.70/.71/.252/.25)",
            !PlcWriteSwitch.CanSend("192.0.2.70", PlcWriteKind.Download, eng, null, out _)
            && !PlcWriteSwitch.CanSend("192.0.2.71", PlcWriteKind.Download, eng, null, out _)
            && !PlcWriteSwitch.CanSend("192.0.2.252", PlcWriteKind.Download, eng, null, out _)
            && !PlcWriteSwitch.CanSend("192.0.2.25", PlcWriteKind.Download, eng, null, out _));

        C("1100 mnemonic table is unchanged (CLR/EQU/GRT/CTD/OTL still absent there; 1400 uses BinaryCodec1400)",
            !BinaryCodec.MnemonicToOpcode.ContainsKey("CLR")
            && !BinaryCodec.MnemonicToOpcode.ContainsKey("EQU")
            && !BinaryCodec.MnemonicToOpcode.ContainsKey("GRT")
            && !BinaryCodec.MnemonicToOpcode.ContainsKey("CTD")
            && !BinaryCodec.MnemonicToOpcode.ContainsKey("OTL")
            && BinaryCodec1400.Opcodes.ContainsKey("CLR")
            && BinaryCodec1400.Opcodes.ContainsKey("OTL"));
    }

    static bool Refuses(Action a)
    {
        try { a(); return false; }
        catch (NotObservedException) { return true; }
    }

    static string Sha(byte[] b) => Convert.ToHexString(SHA256.HashData(b)).ToLowerInvariant();

    static string FirstDiff(byte[] a, byte[] b)
    {
        int n = Math.Min(a.Length, b.Length);
        for (int i = 0; i < n; i++)
            if (a[i] != b[i]) return $"first diff at {i}: got {a[i]:X2} want {b[i]:X2}";
        return a.Length == b.Length ? "" : "length differs, common prefix equal";
    }
}
