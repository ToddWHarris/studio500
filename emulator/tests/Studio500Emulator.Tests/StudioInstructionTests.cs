using Studio500.Ladder;
using Studio500Emulator;

namespace Studio500Emulator.Tests;

/// <summary>
/// Unit tests for the instructions added for the owner's station programs (24 Nov 2026):
/// EQU, NEQ, GRT, GEQ, LEQ, LES (RTC path), CLR, MUL, DIV, and the CTU/CTD shared-counter fix.
/// Expected values come from 1766-RM001J-EN-P (June 2023) pages cited in ScanEngine.StudioInstructions.cs.
/// None of these results is verified on a real PLC.
/// </summary>
public static partial class Program
{
    private static void RunStudioInstructionTests()
    {
        Run("Instruction: EQU true/false, word and immediate (1766-RM001J p. 128)", TestStudioEqu);
        Run("Instruction: NEQ, GRT, LES on C5:x.ACC (p. 128)", TestStudioNeqGrtLes);
        Run("Instruction: GEQ/LEQ boundaries and negatives (p. 129)", TestStudioGeqLeq);
        Run("Instruction: compare does not touch S:0 and ANDs with the incoming rung", TestStudioCompareNoStatus);
        Run("Instruction: RTC:0.YR/MON/DAY/HR/MIN/SEC/DOW are FunctionFile operands and read from RtcNow (p. 46 Table 12)", TestStudioRtc);
        Run("Instruction: writing RTC:0.HR (CLR/MOV Dest) is refused; InstructionTable.All has CLR", TestStudioRtcWriteAndClrTable);
        Run("Instruction: CLR B3:45 sets 0 and S:0 Z=1, C=V=S=0 (pp. 135, 138); false rung no change", TestStudioClr);
        Run("Instruction: MUL N7:52 60 T4:91.PRE = 6300, Z/S from result, S:5/0 untouched (p. 138)", TestStudioMulBasic);
        Run("Instruction: MUL overflow saturates (S:2/14 clear) or truncates (S:2/14 set), sets S:0/1 and S:5/0 (pp. 134, 389)", TestStudioMulOverflow);
        Run("Instruction: MUL carry and S:13/S:14 are UNKNOWN: left unchanged and reported", TestStudioMulUnknowns);
        Run("Instruction: DIV exact, remainder where candidates agree, and S:5/0 stays latched", TestStudioDivBasic);
        Run("Instruction: DIV remainder where round and truncate differ is UNKNOWN (refused by default; policies opt in)", TestStudioDivNonExactPolicy);
        Run("Instruction: DIV by zero sets S:5/0 only; dest UNKNOWN left unchanged (p. 135)", TestStudioDivByZero);
        Run("Instruction: DIV to S:13 puts quotient in S:14, remainder in S:13 (p. 138)", TestStudioDivS13);
        Run("Instruction: DIV -32768 / -1 overflows to 32767 with S:0/1 and S:5/0", TestStudioDivOverflow);
        Run("Instruction: math refuses both-constant sources, F and L operands", TestStudioMathRefusals);
        Run("Instruction: CTU/CTD on one counter keep each other's CU/CD and OV/UN (p. 124 Tables 61, 62)", TestStudioCtuCtdShared);
        Run("Instruction: CTD underflow wraps -32768 to +32767 and latches UN until RES (p. 124)", TestStudioCtdUnderflow);
        Run("Instruction: ProgramLoader.SupportedMnemonics lists the new instructions", TestStudioSupportedList);
    }

    // ---------------------------------------------------------------- helpers

    private static Operand A(string text) => SlcFormat.ParseOperand(text);
    private static Instruction I(string m, params string[] ops) => new(m, ops.Select(A));
    private static Instruction Xic(string bit) => I("XIC", bit);

    /// <summary>Engine with B3 (100 words), N7 (100 words), T4 (100), C5 (20) and one rung.</summary>
    private static (ScanEngine E, DataTableImage D) StudioEngine(params LadderElement[] rung)
    {
        var d = new DataTableImage();
        d.EnsureSize(3, BenchFiles.TypeB, 200);
        d.EnsureSize(7, BenchFiles.TypeN, 200);
        d.EnsureSize(4, BenchFiles.TypeT, 600);
        d.EnsureSize(5, BenchFiles.TypeC, 120);
        var e = new ScanEngine(d, ProgramLoader.OneRung(rung), new ManualClock());
        e.ScanOnce(); // consume first scan where the test needs a clean second scan it calls again
        return (e, d);
    }

    private static short N(DataTableImage d, int e) => d.GetInt(7, BenchFiles.TypeN, e, 0);
    private static void SetN(DataTableImage d, int e, int v) => d.SetWord(7, BenchFiles.TypeN, e, 0, unchecked((ushort)(short)v));
    private static ushort S(DataTableImage d, int w) => d.GetWord(2, BenchFiles.TypeS, w, 0);
    private static void SetS(DataTableImage d, int w, ushort v) => d.SetWord(2, BenchFiles.TypeS, w, 0, v);
    private static bool B(DataTableImage d, int e, int bit) => d.GetBit(3, BenchFiles.TypeB, e, bit);
    private static string S0Bits(DataTableImage d) { var s = S(d, 0); return $"C{s & 1}V{(s >> 1) & 1}Z{(s >> 2) & 1}S{(s >> 3) & 1}"; }

    // ---------------------------------------------------------------- compare

    private static void TestStudioEqu()
    {
        var (e, d) = StudioEngine(I("EQU", "N7:0", "5"), I("OTE", "B3:0/0"));
        SetN(d, 0, 5); e.ScanOnce();
        Assert(B(d, 0, 0), "EQU 5=5 should be true");
        SetN(d, 0, 4); e.ScanOnce();
        Assert(!B(d, 0, 0), "EQU 4=5 should be false");
        var (e2, d2) = StudioEngine(I("EQU", "N7:0", "N7:1"), I("OTE", "B3:0/1"));
        SetN(d2, 0, -7); SetN(d2, 1, -7); e2.ScanOnce();
        Assert(B(d2, 0, 1), "EQU N7:0=N7:1 (-7) should be true");
        Assert(e.MappingGaps.Count == 0 && e2.MappingGaps.Count == 0, "no mapping gaps");
    }

    private static void TestStudioNeqGrtLes()
    {
        var (e, d) = StudioEngine(new Branch(new[]
        {
            new List<LadderElement> { I("NEQ", "N7:0", "3"), I("OTE", "B3:0/0") },
            new List<LadderElement> { I("GRT", "C5:1.ACC", "0"), I("OTE", "B3:0/1") },
            new List<LadderElement> { I("LES", "C5:1.ACC", "0"), I("OTE", "B3:0/2") },
        }));
        SetN(d, 0, 3); d.SetCounter(5, 1, 0, 2, 0); e.ScanOnce();
        Assert(!B(d, 0, 0) && !B(d, 0, 1) && !B(d, 0, 2), "NEQ 3!=3 false, GRT 0>0 false, LES 0<0 false");
        SetN(d, 0, 4); d.SetCounter(5, 1, 0, 2, 1); e.ScanOnce();
        Assert(B(d, 0, 0) && B(d, 0, 1) && !B(d, 0, 2), "NEQ 4!=3 true, GRT 1>0 true, LES false");
        d.SetCounter(5, 1, 0, 2, -1); e.ScanOnce();
        Assert(!B(d, 0, 1) && B(d, 0, 2), "GRT -1>0 false, LES -1<0 true");
    }

    private static void TestStudioGeqLeq()
    {
        var (e, d) = StudioEngine(new Branch(new[]
        {
            new List<LadderElement> { I("GEQ", "N7:0", "30"), I("OTE", "B3:0/0") },
            new List<LadderElement> { I("LEQ", "N7:0", "30"), I("OTE", "B3:0/1") },
        }));
        foreach (var (v, geq, leq) in new[] { (29, false, true), (30, true, true), (31, true, false), (-32768, false, true), (32767, true, false) })
        {
            SetN(d, 0, v); e.ScanOnce();
            Assert(B(d, 0, 0) == geq, $"GEQ {v}>=30 should be {geq}");
            Assert(B(d, 0, 1) == leq, $"LEQ {v}<=30 should be {leq}");
        }
    }

    private static void TestStudioCompareNoStatus()
    {
        var (e, d) = StudioEngine(Xic("B3:1/0"), I("EQU", "N7:0", "0"), I("OTE", "B3:0/0"));
        SetS(d, 0, 0x000B); // C, V, S set; Z clear
        SetN(d, 0, 0); d.SetBit(3, BenchFiles.TypeB, 1, 0, false); e.ScanOnce();
        Assert(!B(d, 0, 0), "EQU true but incoming rung false: output false");
        d.SetBit(3, BenchFiles.TypeB, 1, 0, true); e.ScanOnce();
        Assert(B(d, 0, 0), "EQU true with incoming true: output true");
        Assert((S(d, 0) & 0x000F) == 0x000B, "compare must not change S:0/0-3, got " + S0Bits(d));
    }

    private static void TestStudioRtc()
    {
        foreach (var name in new[] { "YR", "MON", "DAY", "HR", "MIN", "SEC", "DOW" })
        {
            var op = SlcFormat.ParseOperand("RTC:0." + name);
            Assert(op.Kind == OperandKind.FunctionFile && op.Function == "RTC" && op.Element == 0 && op.Member == name && !op.IsAddress,
                "RTC:0." + name + " should be FunctionFile (Function RTC, Element 0, Member " + name + "); got Kind=" + op.Kind + " Function=" + op.Function + " Member=" + op.Member);
        }
        var (e, d) = StudioEngine(new Branch(new[]
        {
            new List<LadderElement> { I("EQU", "RTC:0.YR", "2026"), I("EQU", "RTC:0.MON", "11"), I("EQU", "RTC:0.DAY", "24"), I("OTE", "B3:0/0") },
            new List<LadderElement> { I("EQU", "RTC:0.HR", "6"), I("EQU", "RTC:0.MIN", "15"), I("EQU", "RTC:0.SEC", "0"), I("OTE", "B3:0/1") },
            new List<LadderElement> { I("GEQ", "RTC:0.MIN", "10"), I("LEQ", "RTC:0.MIN", "20"), I("OTE", "B3:0/2") },
            new List<LadderElement> { I("EQU", "RTC:0.DOW", "2"), I("OTE", "B3:0/3") },
        }));
        e.RtcNow = () => new DateTime(2026, 11, 24, 6, 15, 0); // a Tuesday (DOW 2, p. 46: 0 = Sunday)
        e.ScanOnce();
        Assert(B(d, 0, 0), "date 2026-11-24 matches");
        Assert(B(d, 0, 1), "06:15:00 matches");
        Assert(B(d, 0, 2), "MIN 15 within 10..20");
        Assert(B(d, 0, 3), "DOW Tuesday = 2");
        Assert(e.UnknownSemantics.Count == 0, "RTC word reads must not log UNKNOWN, got " + string.Join("; ", e.UnknownSemantics));
        e.RtcNow = () => new DateTime(2026, 11, 24, 6, 15, 1);
        e.ScanOnce();
        Assert(!B(d, 0, 1), "06:15:01 no longer matches SEC 0");
        // A second fixed time, including Sunday (DOW 0) and year/hour edges from Table 12 ranges.
        e.RtcNow = () => new DateTime(1998, 1, 4, 23, 59, 59); // Sunday
        var (e2, d2) = StudioEngine(new Branch(new[]
        {
            new List<LadderElement> { I("EQU", "RTC:0.YR", "1998"), I("EQU", "RTC:0.MON", "1"), I("EQU", "RTC:0.DAY", "4"), I("OTE", "B3:0/0") },
            new List<LadderElement> { I("EQU", "RTC:0.HR", "23"), I("EQU", "RTC:0.MIN", "59"), I("EQU", "RTC:0.SEC", "59"), I("OTE", "B3:0/1") },
            new List<LadderElement> { I("EQU", "RTC:0.DOW", "0"), I("OTE", "B3:0/2") },
        }));
        e2.RtcNow = () => new DateTime(1998, 1, 4, 23, 59, 59);
        e2.ScanOnce();
        Assert(B(d2, 0, 0) && B(d2, 0, 1) && B(d2, 0, 2), "1998-01-04 Sunday 23:59:59 matches Table 12 ranges (YR 1998, DOW 0 = Sunday)");
        bool threw = false;
        try { var (e3, _) = StudioEngine(I("EQU", "RTC:0/BL", "0"), I("OTE", "B3:0/0")); e3.ScanOnce(); } catch (InvalidOperationException) { threw = true; }
        Assert(threw, "RTC:0/BL (bit) is refused, not read as 0");
        threw = false;
        try { var (e4, _) = StudioEngine(I("EQU", "RTC:0/DS", "0"), I("OTE", "B3:0/0")); e4.ScanOnce(); } catch (InvalidOperationException) { threw = true; }
        Assert(threw, "RTC:0/DS (bit) is refused, not read as 0");
    }

    private static void TestStudioRtcWriteAndClrTable()
    {
        Assert(InstructionTable.All.TryGetValue("CLR", out var clr) && clr.SlcArgs == 1,
            "CLR must resolve through InstructionTable.All with 1 Dest arg (Logic 1.6.2, 1763-RM001D p. 194 / 1766-RM001J p. 138)");
        bool clrThrew = false, movThrew = false;
        try { var (e, _) = StudioEngine(I("CLR", "RTC:0.HR")); e.ScanOnce(); } catch (InvalidOperationException) { clrThrew = true; }
        try { var (e, _) = StudioEngine(I("MOV", "0", "RTC:0.HR")); e.ScanOnce(); } catch (InvalidOperationException) { movThrew = true; }
        Assert(clrThrew && movThrew, "CLR/MOV Dest RTC:0.HR must be refused (1766-RM001J p. 46: user-program RTC writes use CPW/MSG/software; 1763-RM001D p. 51: read-only in the user program)");
        var (em, dm) = StudioEngine(I("MOV", "RTC:0.HR", "N7:0"));
        em.RtcNow = () => new DateTime(2026, 11, 24, 6, 15, 0);
        em.ScanOnce();
        Assert(N(dm, 0) == 6, "MOV RTC:0.HR to N7:0 should store 6, got " + N(dm, 0));
        Assert(em.UnknownSemantics.Count == 0, "MOV from an RTC word must not log UNKNOWN");
    }

    // ---------------------------------------------------------------- CLR

    private static void TestStudioClr()
    {
        var (e, d) = StudioEngine(Xic("B3:1/0"), I("CLR", "B3:45"));
        d.SetWord(3, BenchFiles.TypeB, 45, 0, 0xBEEF);
        SetS(d, 0, 0x000B);
        e.ScanOnce();
        Assert(d.GetWord(3, BenchFiles.TypeB, 45, 0) == 0xBEEF, "CLR on a false rung must not clear");
        Assert((S(d, 0) & 0xF) == 0xB, "false rung leaves S:0");
        d.SetBit(3, BenchFiles.TypeB, 1, 0, true);
        SetS(d, 5, 0);
        e.ScanOnce();
        Assert(d.GetWord(3, BenchFiles.TypeB, 45, 0) == 0, "CLR B3:45 -> 0");
        Assert((S(d, 0) & 0xF) == 0x4, "CLR: C=0 V=0 Z=1 S=0, got " + S0Bits(d));
        Assert((S(d, 5) & 1) == 0, "CLR does not set S:5/0");
        var (e2, d2) = StudioEngine(I("CLR", "N7:3"));
        SetN(d2, 3, -9); e2.ScanOnce();
        Assert(N(d2, 3) == 0, "CLR N7:3 -> 0");
    }

    // ---------------------------------------------------------------- MUL

    private static void TestStudioMulBasic()
    {
        var (e, d) = StudioEngine(I("MUL", "N7:52", "60", "T4:91.PRE"));
        SetN(d, 52, 105); SetS(d, 5, 0);
        e.ScanOnce();
        Assert(d.GetTimer(4, 91).Pre == 6300, "T4:91.PRE should be 6300, got " + d.GetTimer(4, 91).Pre);
        Assert(((S(d, 0) >> 1) & 7) == 0, "V=0 Z=0 S=0, got " + S0Bits(d));
        Assert((S(d, 5) & 1) == 0, "no overflow: S:5/0 untouched");
        SetN(d, 52, 0); e.ScanOnce();
        Assert(d.GetTimer(4, 91).Pre == 0 && (S(d, 0) & 4) != 0, "0 x 60 = 0 sets Z");
        SetN(d, 52, -2); e.ScanOnce();
        Assert(d.GetTimer(4, 91).Pre == -120 && (S(d, 0) & 8) != 0 && (S(d, 0) & 4) == 0, "-2 x 60 = -120 sets S, clears Z");
    }

    private static void TestStudioMulOverflow()
    {
        var (e, d) = StudioEngine(I("MUL", "N7:0", "N7:1", "N7:2"));
        SetN(d, 0, 300); SetN(d, 1, 300); SetS(d, 5, 0); SetS(d, 2, 0);
        e.ScanOnce();
        Assert(N(d, 2) == 32767, "S:2/14 clear: 90000 saturates to 32767, got " + N(d, 2));
        Assert((S(d, 0) & 2) != 0, "S:0/1 set on overflow");
        Assert((S(d, 5) & 1) != 0, "S:5/0 set on overflow");
        SetN(d, 1, -300); e.ScanOnce();
        Assert(N(d, 2) == -32768, "negative overflow saturates to -32768, got " + N(d, 2));
        Assert((S(d, 0) & 8) != 0, "sign follows stored -32768");
        SetS(d, 2, 1 << 14); SetN(d, 1, 300); SetS(d, 5, 0);
        e.ScanOnce();
        Assert(N(d, 2) == unchecked((short)(90000 & 0xFFFF)), "S:2/14 set: low 16 bits of 90000 (24464), got " + N(d, 2));
        Assert((S(d, 0) & 2) != 0 && (S(d, 5) & 1) != 0, "S:0/1 and S:5/0 still set with S:2/14 set (p. 389)");
        SetN(d, 0, 2); SetN(d, 1, 3); e.ScanOnce();
        Assert(N(d, 2) == 6 && (S(d, 0) & 2) == 0, "no overflow clears S:0/1");
        Assert((S(d, 5) & 1) != 0, "S:5/0 stays set until the program clears it (pp. 137, 390)");
    }

    private static void TestStudioMulUnknowns()
    {
        var (e, d) = StudioEngine(I("MUL", "N7:0", "2", "N7:1"));
        SetS(d, 0, 0x0001); SetS(d, 13, 0x1111); SetS(d, 14, 0x2222);
        SetN(d, 0, 7); e.ScanOnce();
        Assert(N(d, 1) == 14, "7 x 2 = 14");
        Assert((S(d, 0) & 1) == 1, "carry UNKNOWN: left unchanged");
        Assert(S(d, 13) == 0x1111 && S(d, 14) == 0x2222, "S:13/S:14 UNKNOWN for MUL: left unchanged");
        Assert(e.UnknownSemantics.Any(u => u.StartsWith("MUL: S:0/0")) && e.UnknownSemantics.Any(u => u.StartsWith("MUL: S:13")), "both UNKNOWNs reported");
    }

    // ---------------------------------------------------------------- DIV

    private static void TestStudioDivBasic()
    {
        var (e, d) = StudioEngine(I("DIV", "6000", "N7:51", "N7:52"));
        SetN(d, 51, 50); e.ScanOnce();
        Assert(N(d, 52) == 120, "6000/50 = 120, got " + N(d, 52));
        SetN(d, 51, 57); e.ScanOnce();
        Assert(N(d, 52) == 105, "6000/57 = 105.26: round and truncate agree on 105, got " + N(d, 52));
        Assert(!e.UnknownSemantics.Any(u => u.StartsWith("DIV 6000/57")), "agreeing candidates are not flagged");
        SetN(d, 51, -50); e.ScanOnce();
        Assert(N(d, 52) == -120 && (S(d, 0) & 8) != 0, "6000/-50 = -120 sets S");
        SetS(d, 5, 1); SetN(d, 51, 60); e.ScanOnce();
        Assert(N(d, 52) == 100 && (S(d, 5) & 1) == 1, "S:5/0 is not cleared by a DIV without overflow");
    }

    private static void TestStudioDivNonExactPolicy()
    {
        var (e, d) = StudioEngine(I("DIV", "6000", "N7:51", "N7:52"));
        SetN(d, 52, 999); SetN(d, 51, 71); // 84.507: round 85, truncate 84
        SetS(d, 0, 0x0008);
        e.ScanOnce();
        Assert(N(d, 52) == 999, "default policy: candidates differ, destination left unchanged, got " + N(d, 52));
        Assert((S(d, 0) & 0xF) == 0x8, "default policy: S:0 left unchanged");
        Assert(e.UnknownSemantics.Any(u => u.StartsWith("DIV 6000/71")), "UNKNOWN reported for 6000/71");
        e.DivWordNonExact = DivNonExactPolicy.RoundToNearestSlc1747Rm001g; e.ScanOnce();
        Assert(N(d, 52) == 85, "SLC rounding policy: 85, got " + N(d, 52));
        e.DivWordNonExact = DivNonExactPolicy.TruncateTowardZero; e.ScanOnce();
        Assert(N(d, 52) == 84, "truncate policy: 84, got " + N(d, 52));
        e.DivWordNonExact = DivNonExactPolicy.RoundToNearestSlc1747Rm001g; SetN(d, 51, -71); e.ScanOnce();
        Assert(N(d, 52) == -85, "SLC rounding policy, negative: -85 (half away from zero), got " + N(d, 52));
    }

    private static void TestStudioDivByZero()
    {
        var (e, d) = StudioEngine(I("DIV", "N7:0", "N7:1", "N7:2"));
        SetN(d, 0, 10); SetN(d, 1, 0); SetN(d, 2, 77); SetS(d, 5, 0); SetS(d, 0, 0);
        e.ScanOnce();
        Assert((S(d, 5) & 1) == 1, "S:5/0 set on divide by zero (p. 135)");
        Assert(N(d, 2) == 77, "destination UNKNOWN: left unchanged");
        Assert((S(d, 0) & 0xF) == 0, "S:0 UNKNOWN: left unchanged");
        Assert(e.UnknownSemantics.Any(u => u.StartsWith("DIV by zero")), "UNKNOWN reported");
    }

    private static void TestStudioDivS13()
    {
        var (e, d) = StudioEngine(I("DIV", "N7:0", "N7:1", "S:13"));
        SetN(d, 0, 11); SetN(d, 1, 2);
        e.ScanOnce();
        Assert(S(d, 14) == 5 && S(d, 13) == 1, $"11/2 -> S:14 = 5, S:13 = 1; got S:14={S(d, 14)} S:13={S(d, 13)}");
    }

    private static void TestStudioDivOverflow()
    {
        var (e, d) = StudioEngine(I("DIV", "N7:0", "-1", "N7:2"));
        SetN(d, 0, -32768); SetS(d, 5, 0); SetS(d, 2, 0);
        e.ScanOnce();
        Assert(N(d, 2) == 32767, "-32768/-1 = 32768 saturates to 32767, got " + N(d, 2));
        Assert((S(d, 0) & 2) != 0 && (S(d, 5) & 1) != 0, "S:0/1 and S:5/0 set");
    }

    private static void TestStudioMathRefusals()
    {
        void Expect(string label, Instruction ins)
        {
            bool threw = false;
            try { var (e, _) = StudioEngine(ins); e.ScanOnce(); } catch (InvalidOperationException) { threw = true; }
            Assert(threw, label + " should be refused");
        }
        Expect("MUL 2 3 N7:0 (both sources constant, p. 134)", I("MUL", "2", "3", "N7:0"));
        Expect("MUL F8:0 2 N7:0 (floating point not emulated)", I("MUL", "F8:0", "2", "N7:0"));
        Expect("CLR F8:0", I("CLR", "F8:0"));
        Expect("EQU F8:0 0", I("EQU", "F8:0", "0"));
        Expect("DIV N7:0 1.5 N7:1 (float constant)", I("DIV", "N7:0", "1.5", "N7:1"));
    }

    // ---------------------------------------------------------------- counters

    private static void TestStudioCtuCtdShared()
    {
        // Studio 500 pattern: CTU C5:1 on one rung, "GRT C5:1.ACC 0 CTD C5:1" on another.
        var d = new DataTableImage();
        d.EnsureSize(3, BenchFiles.TypeB, 20);
        d.EnsureSize(5, BenchFiles.TypeC, 60);
        d.SetCounter(5, 1, 0, 2, 0);
        var up = new Rung(0, new LadderElement[] { Xic("B3:0/0"), I("CTU", "C5:1") });
        var dn = new Rung(1, new LadderElement[] { Xic("B3:0/1"), I("GRT", "C5:1.ACC", "0"), I("CTD", "C5:1") });
        var prog = new LadderProgram("t", "ML1400", new[] { new ProgramFile(2, "MAIN", new[] { up, dn }) }, new Dictionary<string, DataFile>());
        var e = new ScanEngine(d, prog, new ManualClock());
        void Scan(bool u, bool dw) { d.SetBit(3, BenchFiles.TypeB, 0, 0, u); d.SetBit(3, BenchFiles.TypeB, 0, 1, dw); e.ScanOnce(); }
        const int CU = 1 << 15, CD = 1 << 14, DN = 1 << 13;
        Scan(false, false);
        Scan(true, false); Scan(false, false); Scan(true, false); // two up counts, CU left on
        var c = d.GetCounter(5, 1);
        Assert(c.Acc == 2 && (c.Ctl & DN) != 0 && (c.Ctl & CU) != 0, $"after 2 up: ACC 2, DN, CU (ctl 0x{c.Ctl:X4})");
        Scan(true, true); // CU stays true (no new edge), CD rising: count down to 1
        c = d.GetCounter(5, 1);
        Assert(c.Acc == 1, "CTD counts 2 -> 1, got " + c.Acc);
        Assert((c.Ctl & CU) != 0, "CTD must keep CU while the CTU rung is true (was cleared before this fix)");
        Assert((c.Ctl & CD) != 0, "CD set while CTD rung true");
        Assert((c.Ctl & DN) == 0, "DN clears when ACC < PRE");
        Scan(false, false);
        c = d.GetCounter(5, 1);
        Assert((c.Ctl & (CU | CD)) == 0, "CU and CD clear with their rungs false");
        d.SetCounter(5, 1, 1 << StatusBits.CounterOv, 2, 1);
        Scan(false, true);
        c = d.GetCounter(5, 1);
        Assert((c.Ctl & (1 << StatusBits.CounterOv)) != 0, "CTD keeps CTU's OV until RES (p. 124 Table 61)");
        Assert(c.Acc == 0, "1 -> 0");
        Scan(false, false); Scan(false, true);
        Assert(d.GetCounter(5, 1).Acc == 0, "GRT C5:1.ACC 0 blocks counting below 0");
    }

    private static void TestStudioCtdUnderflow()
    {
        var d = new DataTableImage();
        d.EnsureSize(3, BenchFiles.TypeB, 20);
        d.SetCounter(5, 0, 0, 0, short.MinValue);
        var e = new ScanEngine(d, ProgramLoader.OneRung(Xic("B3:0/0"), I("CTD", "C5:0")), new ManualClock());
        d.SetBit(3, BenchFiles.TypeB, 0, 0, false); e.ScanOnce();
        d.SetBit(3, BenchFiles.TypeB, 0, 0, true); e.ScanOnce();
        var c = d.GetCounter(5, 0);
        Assert(c.Acc == short.MaxValue && (c.Ctl & (1 << StatusBits.CounterUn)) != 0, "wrap to +32767 with UN");
        d.SetBit(3, BenchFiles.TypeB, 0, 0, false); e.ScanOnce();
        d.SetBit(3, BenchFiles.TypeB, 0, 0, true); e.ScanOnce();
        c = d.GetCounter(5, 0);
        Assert(c.Acc == 32766 && (c.Ctl & (1 << StatusBits.CounterUn)) != 0, "UN latched until RES");
        var e2 = new ScanEngine(d, ProgramLoader.OneRung(I("RES", "C5:0")), new ManualClock());
        e2.ScanOnce();
        c = d.GetCounter(5, 0);
        Assert(c.Acc == 0 && c.Ctl == 0, "RES clears ACC and UN");
    }

    private static void TestStudioSupportedList()
    {
        foreach (var m in new[] { "EQU", "NEQ", "GRT", "GEQ", "LEQ", "LES", "CLR", "MUL", "DIV", "CTD" })
            Assert(ProgramLoader.SupportedMnemonics.Contains(m), m + " missing from SupportedMnemonics");
    }
}
