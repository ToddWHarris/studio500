// Copyright (c) Bartlow Enterprises. All rights reserved.
// Offline: re-encode BENCH1400_CAP2 compiled LAD 2 and LAD 3 (2 Dec 2026 RSS)
// and confirm BENCH_1400_R0 now encodes with only cap1/cap2-proven instructions.
// No network. No invented opcodes.
using Studio500.Core.Plc;
using Studio500.Ladder;
using Ins = Studio500.Ladder.Instruction;

namespace Studio500.Ladder.Verify;

public static class Cap2EncodeChecks
{
    public static string? FixtureDir()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d is not null)
        {
            var p = Path.Combine(d.FullName, "src", "Studio500.Ladder.Verify", "fixtures", "bench-1400-20261202-cap2");
            if (Directory.Exists(p) && File.Exists(Path.Combine(p, "file02_type22_LAD.bin"))) return p;
            d = d.Parent;
        }
        return null;
    }

    static Operand BitB(int elem, int bit) => new(OperandKind.Address, 'B', 3, elem, 0, Bit: bit);
    static Operand BitI(int bit) => new(OperandKind.Address, 'I', 1, 0, 0, Bit: bit);
    static Operand BitO(int bit) => new(OperandKind.Address, 'O', 0, 0, 0, Bit: bit);
    static Operand BitT(int elem, int bit) => new(OperandKind.Address, 'T', 4, elem, 0, Bit: bit);
    static Operand BitC(int elem, int bit) => new(OperandKind.Address, 'C', 5, elem, 0, Bit: bit);
    static Operand WordN(int elem) => new(OperandKind.Address, 'N', 7, elem, 0);
    static Operand StructT(int elem) => new(OperandKind.Address, 'T', 4, elem, 0);
    static Operand StructC(int elem) => new(OperandKind.Address, 'C', 5, elem, 0);
    static Operand Imm(int v) => Operand.Immediate(v.ToString(System.Globalization.CultureInfo.InvariantCulture));
    static Ins Op(string mn, params Operand[] ops) => new(mn, ops);
    static Ins Ton(Operand t, string timeBase) => new("TON", new[] { t }, new Dictionary<string, string?> { ["time_base"] = timeBase });
    static Rung R(int n, params LadderElement[] els) => new(n, els);

    /// <summary>CAP2 LAD 2 source rungs from rssprog.py on BENCH1400_CAP2.RSS, minus END.</summary>
    public static ProgramFile Cap2Ladder2() => new(2, "MAIN", new[]
    {
        R(0, Op("XIO", BitB(0, 2)), Op("OTE", BitB(1, 4))),
        R(1, Op("XIC", BitI(0)), Op("OTE", BitO(0))),
        R(2, Op("XIC", BitI(5)), Op("OTE", BitO(3))),
        R(3, Op("XIC", BitT(0, 13)), Op("OTE", BitB(1, 5))),
        R(4, Op("XIC", BitT(0, 14)), Op("OTE", BitB(1, 6))),
        R(5, Op("XIC", BitC(0, 13)), Op("OTE", BitB(1, 7))),
        R(6, Op("XIC", BitB(0, 12)), Op("LES", WordN(5), Imm(20)), Op("OTE", BitB(1, 10))),
        R(7, Op("XIC", BitB(0, 13)), Op("RES", StructC(0))),
        R(8, Op("XIC", BitB(0, 14)), Op("RES", StructT(0))),
        R(9, Op("XIC", BitB(0, 15)), Ton(StructT(1), "1.0")),
        R(10, Op("XIC", BitB(1, 0)), Ton(StructT(2), "0.001")),
        R(11, Op("JSR", Imm(3))),
    }, hasEndRung: true);

    /// <summary>CAP2 LAD 3: XIC B3:1/8 OTE B3:1/9 plus END.</summary>
    public static ProgramFile Cap2Ladder3() => new(3, "SUB", new[]
    {
        R(0, Op("XIC", BitB(1, 8)), Op("OTE", BitB(1, 9))),
    }, hasEndRung: true);

    /// <summary>Original BENCH_1400_R0.SLC / R0_RUNGS.txt, now fully inside the cap1+cap2 proven set.</summary>
    public static ProgramFile R0Ladder2() => new(2, "MAIN", new[]
    {
        R(0, Op("JSR", Imm(3))),
        R(1, Op("XIC", BitI(0)), Ton(StructT(0), "0.01")),
        R(2, Op("XIC", BitT(0, 13)), Op("OTE", BitO(0))),
        R(3, Op("MOV", Imm(123), WordN(0))),
        R(4, Op("CLR", WordN(1))),
        R(5, Op("EQU", WordN(0), Imm(123)), Op("OTE", BitB(0, 0))),
        R(6, Op("GRT", WordN(0), Imm(0)), Op("OTE", BitB(0, 1))),
        R(7, Op("LES", WordN(0), Imm(200)), Op("OTE", BitB(0, 2))),
        R(8, Op("XIC", BitI(1)), Op("CTU", StructC(0))),
        R(9, Op("XIC", BitI(2)), Op("CTD", StructC(1))),
        R(10, Op("XIC", BitI(3)), Op("RES", StructC(0))),
        R(11, Op("XIC", BitC(0, 13)), Op("OTL", BitB(0, 3))),
        R(12, Op("XIC", BitI(4)), Op("OTU", BitB(0, 3))),
    }, hasEndRung: true);

    public static ProgramFile R0Ladder3() => new(3, "SUB", new[]
    {
        R(0, Op("XIC", BitI(5)), Op("OTE", BitO(1))),
    }, hasEndRung: true);

    public static void Run(Action<string, bool, string> check, Action<string> info)
    {
        void C(string l, bool c, string d = "") => check(l, c, d);
        var dir = FixtureDir();
        if (dir is null)
        {
            info("- SKIP: cap2 fixture checks (fixture not present: fixtures/bench-1400-20261202-cap2)");
            return;
        }
        info("cap2 fixture " + dir);

        var sys0 = File.ReadAllBytes(Path.Combine(dir, "file00_type03_SYS0.bin"));
        var want2 = File.ReadAllBytes(Path.Combine(dir, "file02_type22_LAD.bin"));
        var want3 = File.ReadAllBytes(Path.Combine(dir, "file03_type22_LAD.bin"));
        var wantT = File.ReadAllBytes(Path.Combine(dir, "file04_type86_T.bin"));
        var wantC = File.ReadAllBytes(Path.Combine(dir, "file05_type87_C.bin"));

        C("cap2 SYS 0 is 402 bytes, Is1400, name UNTITLED, two type 0x22 files",
            sys0.Length == 402 && Sys0Directory.Is1400(sys0)
            && System.Text.Encoding.ASCII.GetString(sys0, 0, 8) == "UNTITLED"
            && Sys0Directory.Parse1400(sys0).Count(e => e.Type == 0x22 && e.Size > 0) == 2);

        var ents = Sys0Directory.Parse1400(sys0);
        C("cap2 directory: LAD 2 size 290, LAD 3 size 30, T size 18, B size 4, N size 12",
            ents.Any(e => e.Type == 0x22 && e.File == 2 && e.Size == 290)
            && ents.Any(e => e.Type == 0x22 && e.File == 3 && e.Size == 30)
            && ents.Any(e => e.Type == 0x86 && e.Size == 18)
            && ents.Any(e => e.Type == 0x85 && e.Size == 4)
            && ents.Any(e => e.Type == 0x89 && e.Size == 12));

        var amap = new AddressMap(BinaryCodec.ParseDirectory(sys0));
        byte[] got2, got3;
        try
        {
            got2 = BinaryCodec1400.EncodeLadderFile(Cap2Ladder2(), amap);
            got3 = BinaryCodec1400.EncodeLadderFile(Cap2Ladder3(), amap);
        }
        catch (Exception ex)
        {
            C("encode cap2 LAD 2 and LAD 3 does not throw", false, ex.GetType().Name + ": " + ex.Message);
            return;
        }

        C("re-encoded cap2 LAD 2 is 290 bytes and byte-identical to the COMPILER image",
            got2.Length == 290 && got2.SequenceEqual(want2),
            got2.Length != want2.Length ? $"got {got2.Length} want {want2.Length}" : FirstDiff(got2, want2));
        C("re-encoded cap2 LAD 3 is 30 bytes and byte-identical to the COMPILER image",
            got3.Length == 30 && got3.SequenceEqual(want3),
            got3.Length != want3.Length ? $"got {got3.Length} want {want3.Length}" : FirstDiff(got3, want3));

        var split2 = BinaryCodec.SplitRungs(got2);
        var split3 = BinaryCodec.SplitRungs(got3);
        C("cap2 LAD 2: 13 rungs, headers 00 00, CRC-16/ARC, last body 30 00, first body starts e8 00 (XIO)",
            split2.Count == 13
            && split2.All(x => x.Raw[0] == 0x00 && x.Raw[1] == 0x00 && BinaryCodec.RungChecksum(x.Raw.AsSpan(6)) == x.Checksum)
            && split2[^1].Raw.AsSpan(6).SequenceEqual(new byte[] { 0x30, 0x00 })
            && split2[0].Raw[6] == 0xE8 && split2[0].Raw[7] == 0x00);
        C("cap2 LAD 3: 2 rungs, headers 00 00, CRC-16/ARC, last body 30 00",
            split3.Count == 2
            && split3.All(x => x.Raw[0] == 0x00 && x.Raw[1] == 0x00 && BinaryCodec.RungChecksum(x.Raw.AsSpan(6)) == x.Checksum)
            && split3[^1].Raw.AsSpan(6).SequenceEqual(new byte[] { 0x30, 0x00 }));

        var tail2 = Sys0Image.LadderTail(got2);
        var tail3 = Sys0Image.LadderTail(got3);
        C("cap2 SYS 0 type 0x22 tails match LadderTail of the re-encoded (and compiled) LAD 2 and LAD 3",
            tail2 == 0x5D78 && tail3 == 0xF831,
            $"lad2=0x{tail2:X4} lad3=0x{tail3:X4}");

        var t0 = BinaryCodec1400.TimerOrCounter(100);
        var t1 = BinaryCodec1400.TimerOrCounter(50, 0, FileTypes.WithTimerCtlTimeBase(0, "1.0"));
        var t2 = BinaryCodec1400.TimerOrCounter(50, 0, FileTypes.WithTimerCtlTimeBase(0, "0.001"));
        var gotT = t0.Concat(t1).Concat(t2).ToArray();
        C("rebuilt cap2 T file: T4:0 CTL 0 PRE 100, T4:1 CTL 0x0200 PRE 50, T4:2 CTL 0x0100 PRE 50, matches COMPILER",
            wantT.Length == 18 && gotT.SequenceEqual(wantT)
            && FileTypes.TimeBaseFromTimerCtl(0x0200) == "1.0"
            && FileTypes.TimeBaseFromTimerCtl(0x0100) == "0.001"
            && FileTypes.TimeBaseFromTimerCtl(0) == "0.01",
            FirstDiff(gotT, wantT));
        var gotC = BinaryCodec1400.TimerOrCounter(10).Concat(BinaryCodec1400.TimerOrCounter(10)).ToArray();
        C("rebuilt cap2 C5:0 and C5:1 (PRE 10, CTL 0) match the COMPILER image",
            wantC.Length == 12 && gotC.SequenceEqual(wantC));

        C("TON opcodes: 0.01 is 0x003C, 1.0 is 0x0158, 0.001 is 0x029C; the trailing word is the timer element (T4:0 0, T4:1 1, T4:2 2)",
            BinaryCodec1400.TonOpcode(0.01) == BinaryCodec1400.OpTon001 && BinaryCodec1400.TonTrail(0) == 0
            && BinaryCodec1400.TonOpcode(1.0) == BinaryCodec1400.OpTon10 && BinaryCodec1400.TonTrail(1) == 1
            && BinaryCodec1400.TonOpcode(0.001) == BinaryCodec1400.OpTon0001 && BinaryCodec1400.TonTrail(2) == 2);

        byte[] r0_2, r0_3;
        try
        {
            r0_2 = BinaryCodec1400.EncodeLadderFile(R0Ladder2(), amap);
            r0_3 = BinaryCodec1400.EncodeLadderFile(R0Ladder3(), amap);
        }
        catch (Exception ex)
        {
            C("BENCH_1400_R0 LAD 2 and LAD 3 now encode with cap1+cap2 proven instructions", false, ex.Message);
            return;
        }
        var s2 = BinaryCodec.SplitRungs(r0_2);
        var s3 = BinaryCodec.SplitRungs(r0_3);
        C("BENCH_1400_R0 encodes in full: LAD 2 has 14 rungs (13+END), LAD 3 has 2, headers 00 00, CRC-16/ARC, END 30 00; not equal to cap2 (different program)",
            s2.Count == 14 && s3.Count == 2
            && s2.All(x => x.Raw[0] == 0x00 && x.Raw[1] == 0x00 && BinaryCodec.RungChecksum(x.Raw.AsSpan(6)) == x.Checksum)
            && s3.All(x => x.Raw[0] == 0x00 && x.Raw[1] == 0x00 && BinaryCodec.RungChecksum(x.Raw.AsSpan(6)) == x.Checksum)
            && s2[^1].Raw.AsSpan(6).SequenceEqual(new byte[] { 0x30, 0x00 })
            && s3[^1].Raw.AsSpan(6).SequenceEqual(new byte[] { 0x30, 0x00 })
            && !r0_2.SequenceEqual(want2) && !r0_3.SequenceEqual(want3),
            $"lad2={r0_2.Length}B rungs={s2.Count} lad3={r0_3.Length}B rungs={s3.Count}");

        C("cap2 SYS 0 word at 0x34 is 0x8595, not a proven checksum rule (cap1 was 0xC910; 0x2A is 0 in both)",
            sys0[0x34] == 0x95 && sys0[0x35] == 0x85
            && sys0[0x2A] == 0x00 && sys0[0x2B] == 0x00);
    }

    static string FirstDiff(byte[] a, byte[] b)
    {
        int n = Math.Min(a.Length, b.Length);
        for (int i = 0; i < n; i++)
            if (a[i] != b[i]) return $"first diff at {i}: got {a[i]:X2} want {b[i]:X2}";
        return a.Length == b.Length ? "" : "length differs, common prefix equal";
    }
}
