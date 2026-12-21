using Studio500.Ladder;
using Studio500Emulator;

namespace Studio500Emulator.Tests;

/// <summary>
/// AND, OR, XOR, NOT, NEG, ABS, SQR, SCP, TOD, FRD, CPT (7 Dec 2026). Expected values come from the 1766-RM001J-EN-P
/// pages cited in ScanEngine.Logic.cs (SCP special cases 1763-RM001D p. 198). Not verified on a real PLC.
/// </summary>
public static partial class Program
{
    private static void RunLogicInstructionTests()
    {
        Run("Logic: AND/OR/XOR/NOT results; C and V reset, Z and S from the result; S:5/0 untouched (1766-RM001J p. 172)", TestLogicBitwise);
        Run("Logic: AND with two constant sources is refused (p. 171)", TestLogicBothConstants);
        Run("Logic: NEG, and NEG -32768 overflow saturates / truncates with S:5/0; carry UNKNOWN left unchanged (pp. 134-138)", TestLogicNeg);
        Run("Logic: ABS carry from a negative input, -32768 overflow (Tables 71/72 pp. 138-139)", TestLogicAbs);
        Run("Logic: SQR of |source| rounded, carry when negative (p. 141)", TestLogicSqr);
        Run("Logic: SCP exact, special cases, rounding refusal (p. 140; 1763-RM001D p. 198)", TestLogicScp);
        Run("Logic: TOD 1234 -> 0x1234, >9999 overflow + S:5/0, negative UNKNOWN (p. 168)", TestLogicTod);
        Run("Logic: FRD 0x1234 -> 1234, non-BCD overflow + S:5/0 (pp. 165-166)", TestLogicFrd);
        Run("Logic: CPT single operations; overflow never cleared; multi-operation refused (pp. 156-158)", TestLogicCpt);
        Run("Logic: CPT rung text from RSLogix (UNTITLED_R1.SLC rung 41) runs through ParseRungText", TestLogicCptFromSlc);
        Run("Logic: ST and M operands and F8 are refused, not read as zero", TestLogicNamedFileRefused);
        Run("Logic: false rung leaves Dest and S:0 unchanged", TestLogicFalseRung);
    }

    private static Instruction Cpt(string dest, string expr) =>
        new("CPT", new[] { A(dest) }, new Dictionary<string, string?> { ["expression"] = CptExpression.Stored(expr) });

    private static (ScanEngine E, DataTableImage D) Prep(Instruction ins, params (int E, int V)[] n)
    {
        var (e, d) = StudioEngine(ins);
        foreach (var (el, v) in n) SetN(d, el, v);
        SetS(d, 0, 0); SetS(d, 5, 0); SetS(d, 2, 0);
        return (e, d);
    }

    private static void TestLogicBitwise()
    {
        var cases = new (string M, int A, int B, int Want)[]
        {
            ("AND", 0x0F0F, 0x00FF, 0x000F),
            ("OR", 0x0F00, 0x00F0, 0x0FF0),
            ("XOR", unchecked((short)0xFFFF), 0x00FF, unchecked((short)0xFF00)),
            ("AND", 0x00F0, 0x000F, 0),
        };
        foreach (var (m, a, b, want) in cases)
        {
            var (e, d) = Prep(I(m, "N7:0", "N7:1", "N7:2"), (0, a), (1, b));
            SetS(d, 0, 0x3); // C=1 V=1 before: both must reset
            e.ScanOnce();
            Assert(N(d, 2) == (short)want, $"{m} {a:X4} {b:X4} = {(ushort)N(d, 2):X4}, want {(ushort)want:X4}");
            string exp = $"C0V0Z{(want == 0 ? 1 : 0)}S{((short)want < 0 ? 1 : 0)}";
            Assert(S0Bits(d) == exp, $"{m} S:0 {S0Bits(d)} want {exp}");
            Assert(S(d, 5) == 0, m + " must not touch S:5/0");
            Assert(e.MappingGaps.Count == 0, m + " mapping gap");
        }
        var (e2, d2) = Prep(I("NOT", "N7:0", "N7:1"), (0, 0x00FF));
        e2.ScanOnce();
        Assert(N(d2, 1) == unchecked((short)0xFF00), "NOT 00FF = FF00");
        Assert(S0Bits(d2) == "C0V0Z0S1", "NOT S:0 " + S0Bits(d2));
        var (e3, d3) = Prep(I("AND", "N7:0", "255", "N7:1"), (0, 0x1234));
        e3.ScanOnce();
        Assert(N(d3, 1) == 0x34, "AND with one constant source");
    }

    private static void TestLogicBothConstants()
    {
        bool threw = false;
        try { var (e, _) = StudioEngine(I("AND", "1", "3", "N7:0")); e.ScanOnce(); } catch (InvalidOperationException) { threw = true; }
        Assert(threw, "AND 1 3 N7:0 should be refused");
    }

    private static void TestLogicNeg()
    {
        var (e, d) = Prep(I("NEG", "N7:0", "N7:1"), (0, 5));
        SetS(d, 0, 1); // carry set before: NEG leaves it (UNKNOWN)
        e.ScanOnce();
        Assert(N(d, 1) == -5, "NEG 5 = -5");
        Assert(S0Bits(d) == "C1V0Z0S1", "NEG S:0 " + S0Bits(d));
        Assert(e.UnknownSemantics.Any(u => u.StartsWith("NEG: S:0/0", StringComparison.Ordinal)), "NEG carry reported UNKNOWN");
        SetN(d, 0, -32768); SetS(d, 0, 0); e.ScanOnce();
        Assert(N(d, 1) == 32767 && (S(d, 0) & 2) != 0 && (S(d, 5) & 1) != 0, "NEG -32768 saturates 32767 with V and S:5/0");
        SetS(d, 2, 1 << 14); SetS(d, 5, 0); e.ScanOnce();
        Assert(N(d, 1) == -32768 && (S(d, 5) & 1) != 0, "NEG -32768 with S:2/14 set stores truncated 0x8000");
    }

    private static void TestLogicAbs()
    {
        var (e, d) = Prep(I("ABS", "N7:0", "N7:1"), (0, -7));
        e.ScanOnce();
        Assert(N(d, 1) == 7 && S0Bits(d) == "C1V0Z0S0", "ABS -7 = 7, C=1: " + S0Bits(d));
        SetN(d, 0, 9); e.ScanOnce();
        Assert(N(d, 1) == 9 && S0Bits(d) == "C0V0Z0S0", "ABS 9, C=0: " + S0Bits(d));
        SetN(d, 0, -32768); e.ScanOnce();
        Assert(N(d, 1) == 32767 && S0Bits(d) == "C1V1Z0S0" && (S(d, 5) & 1) != 0, "ABS -32768 saturates with V and S:5/0: " + S0Bits(d));
        Assert(e.UnknownSemantics.Count == 0, "ABS has no UNKNOWN case: " + string.Join("; ", e.UnknownSemantics));
    }

    private static void TestLogicSqr()
    {
        foreach (var (src, want) in new[] { (16, 4), (17, 4), (20, 4), (21, 5), (-25, 5), (0, 0), (32767, 181) })
        {
            var (e, d) = Prep(I("SQR", "N7:0", "N7:1"), (0, src));
            e.ScanOnce();
            Assert(N(d, 1) == want, $"SQR {src} = {N(d, 1)}, want {want}");
            Assert((S(d, 0) & 1) == (src < 0 ? 1 : 0), $"SQR {src} carry");
            Assert((S(d, 0) & 4) == (want == 0 ? 4 : 0), $"SQR {src} zero");
        }
    }

    private static void TestLogicScp()
    {
        // UNTITLED_R1.SLC rung 37: SCP N7:0 0 100 0 600 N7:1
        var ins = I("SCP", "N7:0", "0", "100", "0", "600", "N7:1");
        var (e, d) = Prep(ins, (0, 50));
        e.ScanOnce();
        Assert(N(d, 1) == 300, "SCP 50 in 0..100 -> 300, got " + N(d, 1));
        SetN(d, 0, 200); e.ScanOnce();
        Assert(N(d, 1) == 1200, "SCP 200 extrapolates to 1200");
        // 1/3 step: (600/90)*10 = 66.67, round 67 vs truncate 66 differ -> refused
        var (e2, d2) = Prep(I("SCP", "N7:0", "0", "90", "0", "600", "N7:1"), (0, 10), (1, 1234));
        e2.ScanOnce();
        Assert(N(d2, 1) == 1234 && e2.UnknownSemantics.Any(u => u.StartsWith("SCP: ((", StringComparison.Ordinal)), "SCP non-whole result refused");
        // y1 - y0 = 0 -> y0
        var (e3, d3) = Prep(I("SCP", "N7:0", "0", "100", "42", "42", "N7:1"), (0, 77));
        e3.ScanOnce();
        Assert(N(d3, 1) == 42, "SCP y1 = y0 gives y0");
        // x1 - x0 = 0, x = x0 -> y0; x != x0 -> negative overflow
        var (e4, d4) = Prep(I("SCP", "N7:0", "5", "5", "10", "20", "N7:1"), (0, 5));
        e4.ScanOnce();
        Assert(N(d4, 1) == 10, "SCP x1 = x0 = x gives y0");
        SetN(d4, 0, 6); e4.ScanOnce();
        Assert(N(d4, 1) == -32768 && (S(d4, 0) & 2) != 0 && (S(d4, 5) & 1) != 0, "SCP x1 = x0 != x is a negative overflow");
    }

    private static void TestLogicTod()
    {
        var (e, d) = Prep(I("TOD", "N7:0", "N7:1"), (0, 1234));
        SetS(d, 0, 0xF);
        e.ScanOnce();
        Assert((ushort)N(d, 1) == 0x1234 && S0Bits(d) == "C0V0Z0S0", $"TOD 1234 = {(ushort)N(d, 1):X4} {S0Bits(d)}");
        SetN(d, 0, 0); e.ScanOnce();
        Assert(N(d, 1) == 0 && S0Bits(d) == "C0V0Z1S0", "TOD 0 zero bit");
        SetN(d, 0, 10000); SetN(d, 1, 77); e.ScanOnce();
        Assert(N(d, 1) == 77 && (S(d, 0) & 2) != 0 && (S(d, 5) & 1) != 0, "TOD 10000 overflow sets V and S:5/0, Dest UNKNOWN left");
        SetN(d, 0, -5); e.ScanOnce();
        Assert(N(d, 1) == 77 && (S(d, 0) & 8) != 0 && e.UnknownSemantics.Any(u => u.StartsWith("TOD with a negative", StringComparison.Ordinal)), "TOD negative: sign set, rest UNKNOWN");
        bool threw = false;
        try { var (e2, _) = StudioEngine(I("TOD", "N7:0", "S:13")); e2.ScanOnce(); } catch (InvalidOperationException) { threw = true; }
        Assert(threw, "TOD to S:13 (math register form) refused");
    }

    private static void TestLogicFrd()
    {
        var (e, d) = Prep(I("FRD", "N7:0", "N7:1"), (0, 0x1234));
        SetS(d, 0, 0xF);
        e.ScanOnce();
        Assert(N(d, 1) == 1234 && S0Bits(d) == "C0V0Z0S0", "FRD 0x1234 = 1234 " + S0Bits(d));
        SetN(d, 0, 0x9999); e.ScanOnce();
        Assert(N(d, 1) == 9999, "FRD 0x9999 = 9999");
        SetN(d, 0, 0x12A4); SetN(d, 1, 55); e.ScanOnce();
        Assert(N(d, 1) == 55 && (S(d, 0) & 2) != 0 && (S(d, 5) & 1) != 0, "FRD non-BCD overflow sets V and S:5/0");
    }

    private static void TestLogicCpt()
    {
        var (e, d) = Prep(Cpt("N7:2", "N7:0 + N7:1"), (0, 30000), (1, 1000));
        e.ScanOnce();
        Assert(N(d, 2) == 31000, "CPT N7:0 + N7:1");
        SetN(d, 1, 5000); e.ScanOnce();
        Assert(N(d, 2) == 32767 && (S(d, 0) & 2) != 0 && (S(d, 5) & 1) != 0, "CPT + overflow saturates, V and S:5/0");
        SetN(d, 1, 1); e.ScanOnce();
        Assert(N(d, 2) == 30001 && (S(d, 0) & 2) != 0, "CPT never clears overflow (p. 158)");
        foreach (var (expr, a, b, want, s0) in new[]
        {
            ("N7:0 AND N7:1", 0x0F0F, 0x00FF, 0x000F, "C0V0Z0S0"),
            ("N7:0 - N7:1", 5, 7, -2, "C0V0Z0S1"),
            ("N7:0 * N7:1", 12, 11, 132, "C0V0Z0S0"),
            ("- N7:0", 9, 0, -9, "C0V0Z0S1"),
            ("ABS N7:0", -9, 0, 9, "C1V0Z0S0"),
            ("SQR N7:0", 50, 0, 7, "C0V0Z0S0"),
            ("NOT N7:0", -1, 0, 0, "C0V0Z1S0"),
        })
        {
            var (e2, d2) = Prep(Cpt("N7:2", expr), (0, a), (1, b));
            e2.ScanOnce();
            Assert(N(d2, 2) == want, $"CPT {expr} = {N(d2, 2)}, want {want}");
            Assert(S0Bits(d2) == s0, $"CPT {expr} S:0 {S0Bits(d2)} want {s0}");
        }
        foreach (var expr in new[] { "(N7:0 + N7:1) * N7:0", "N7:0 + N7:1 + N7:0", "N7:0 / N7:1", "TOD N7:0", "N7:0", "N7:0 ** 2" })
        {
            var (e3, d3) = Prep(Cpt("N7:2", expr), (0, 4), (1, 2), (2, 99));
            e3.ScanOnce();
            Assert(N(d3, 2) == 99 && e3.UnknownSemantics.Any(u => u.StartsWith("CPT N7:2", StringComparison.Ordinal)), $"CPT {expr} refused, Dest unchanged");
        }
    }

    private static void TestLogicCptFromSlc()
    {
        var rung = SlcFormat.ParseRungText("SOR CPT N7:2  N7:0 + N7:1  EOR");
        var ins = (Instruction)rung.Single();
        Assert(ins.Mnemonic == "CPT" && ins.Expression == " N7:0 + N7:1 ", "parsed CPT expression kept verbatim");
        var (e, d) = Prep(ins, (0, 2), (1, 3));
        e.ScanOnce();
        Assert(N(d, 2) == 5, "CPT from .SLC text runs");
    }

    private static void TestLogicNamedFileRefused()
    {
        foreach (var ins in new[] { I("MOV", "ST9:0.LEN", "N7:0"), I("AND", "ST9:0.DATA[1]", "255", "N7:0"), I("NEG", "M1:1.0", "N7:0"), I("SQR", "F8:0", "F8:0") })
        {
            bool threw = false;
            try { var (e, _) = StudioEngine(ins); e.ScanOnce(); } catch (InvalidOperationException) { threw = true; }
            Assert(threw, ins + " should be refused");
        }
    }

    private static void TestLogicFalseRung()
    {
        var d = new DataTableImage();
        d.EnsureSize(3, BenchFiles.TypeB, 200);
        d.EnsureSize(7, BenchFiles.TypeN, 200);
        var e = new ScanEngine(d, ProgramLoader.OneRung(Xic("B3:0/0"), I("XOR", "N7:0", "N7:1", "N7:2")), new ManualClock());
        SetN(d, 0, 1); SetN(d, 1, 2); SetN(d, 2, 99); SetS(d, 0, 0xF);
        e.ScanOnce();
        Assert(N(d, 2) == 99 && S(d, 0) == 0xF, "false rung: no write");
    }
}
