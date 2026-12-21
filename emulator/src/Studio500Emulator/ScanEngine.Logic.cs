using Studio500.Ladder;

namespace Studio500Emulator;

/// <summary>
/// Instructions added 7 Dec 2026 so the 141 .RSS rungs Logic now loads also run here: AND, OR, XOR, NOT, NEG, ABS,
/// SQR, TOD, FRD, SCP, CPT. Semantics come from 1766-RM001J-EN-P (June 2023, printed pages) unless a line says
/// otherwise:
///   Logical, ch. 12: "Using Logical Instructions" p. 171, "Updates to Math Status Bits" p. 172, AND/OR/XOR/NOT p. 172-173.
///   Math, ch. 10: general status table p. 135, NEG p. 138, ABS Tables 71/72 pp. 138-139, SCP p. 140,
///     SQR p. 141, CPT pp. 156-158. SCP special cases: 1763-RM001D p. 198 "Other Considerations".
///   Conversion, ch. 11: FRD pp. 165-166, TOD p. 168.
/// Word operands only (F, L, indirect, ST, M and function files other than RTC word reads are refused as for MUL/DIV).
/// Anything those pages leave open is UNKNOWN: recorded in UnknownSemantics, with the fallback stated at that spot.
/// Nothing here is verified against a real PLC.
/// </summary>
public sealed partial class ScanEngine
{
    // ---------------------------------------------------------------- logical (ch. 12)

    /// <summary>
    /// AND, OR, XOR: Dest = A op B, bit by bit. NOT: Dest = one's complement of Source. Status (p. 172):
    /// carry always resets, overflow always resets, zero if result is zero, sign if the MSB is set. The page lists no
    /// S:5/0 effect and overflow is always reset, so S:5/0 is never touched. Both sources cannot be constants (p. 171).
    /// </summary>
    private void DoLogical(Instruction inst)
    {
        int result;
        Operand d;
        if (inst.Mnemonic == "NOT")
        {
            var (s, dd) = UnaryOperands(inst);
            d = dd;
            result = ~ReadInt(s) & 0xFFFF;
        }
        else
        {
            var (a, b, dd) = MathOperands(inst);
            d = dd;
            int va = ReadInt(a) & 0xFFFF, vb = ReadInt(b) & 0xFFFF;
            result = inst.Mnemonic switch
            {
                "AND" => va & vb,
                "OR" => va | vb,
                "XOR" => va ^ vb,
                _ => throw new InvalidOperationException("not a logical instruction: " + inst.Mnemonic),
            };
        }
        short stored = unchecked((short)(ushort)result);
        WriteInt(d, stored);
        SetS0(carry: false, overflow: false, zero: stored == 0, sign: stored < 0);
    }

    // ---------------------------------------------------------------- NEG, ABS, SQR, SCP (ch. 10)

    /// <summary>
    /// NEG: change the sign of Source into Dest (p. 138). -(-32768) does not fit a word: overflow, S:5/0, and the
    /// p. 134 / S:2/14 rule (saturate 32767, or the truncated low 16 bits) via StoreMathResult. Zero and sign follow
    /// Dest (p. 135). UNKNOWN: whether NEG generates a carry (p. 135 says only "sets if carry is generated"); S:0/0
    /// is left unchanged. 1747-RM001G (SLC 500, other family) sets carry when the source is zero.
    /// </summary>
    private void DoNeg(Instruction inst)
    {
        var (s, d) = UnaryOperands(inst);
        StoreMathResult(d, -(long)ReadInt(s), out short stored, out bool overflow);
        SetS0(carry: null, overflow: overflow, zero: stored == 0, sign: stored < 0);
        NoteUnknown("NEG: S:0/0 carry is not documented in 1766-RM001J (p. 135 says only 'sets if carry is generated'); left unchanged.");
    }

    /// <summary>
    /// ABS (Tables 71/72, pp. 138-139, integer operands): carry sets if the input is negative, otherwise resets;
    /// overflow if the signed result cannot fit (only |-32768|); then 32767 when S:2/14 is clear, else the unsigned
    /// truncated value; zero and sign from Dest; S:5/0 only set when overflow is set.
    /// </summary>
    private void DoAbs(Instruction inst)
    {
        var (s, d) = UnaryOperands(inst);
        int v = ReadInt(s);
        StoreMathResult(d, Math.Abs((long)v), out short stored, out bool overflow);
        SetS0(carry: v < 0, overflow: overflow, zero: stored == 0, sign: stored < 0);
    }

    /// <summary>
    /// SQR (p. 141): square root of the absolute value of Source, rounded, into Dest. Carry sets if the source is
    /// negative (p. 141), otherwise resets (p. 135 "otherwise resets"). The root of a word is at most 182, so no
    /// overflow is possible (overflow resets). sqrt of an integer is never exactly n + 0.5, so "rounded" has one answer.
    /// </summary>
    private void DoSqr(Instruction inst)
    {
        var (s, d) = UnaryOperands(inst);
        int v = ReadInt(s);
        long a = Math.Abs((long)v);
        long r = (long)Math.Floor(Math.Sqrt(a));
        while ((r + 1) * (r + 1) <= a) r++;
        while (r * r > a) r--;
        if (a - r * r > r) r++; // a > (r + 0.5)^2 = r^2 + r + 0.25 exactly when a - r^2 > r (integers)
        StoreMathResult(d, r, out short stored, out bool overflow);
        SetS0(carry: v < 0, overflow: overflow, zero: stored == 0, sign: stored < 0);
    }

    /// <summary>
    /// SCP (p. 140): y = [(y1 - y0)/(x1 - x0)](x - x0) + y0. Special cases, 1763-RM001D p. 198: y1 - y0 = 0 gives y0;
    /// x1 - x0 = 0 and x = x0 gives y0; x1 - x0 = 0 and x != x0 gives "a negative overflow" (integer): S:0/1, S:5/0
    /// and Dest -32768 when S:2/14 is clear; with S:2/14 set the stored value is UNKNOWN (Dest and S:0 unchanged).
    /// Results that do not fit a word follow p. 134 (StoreMathResult). UNKNOWN: how a non-integer result is rounded
    /// for word operands; as for DIV, the value is stored only when rounding to nearest and truncation agree,
    /// otherwise Dest and S:0 are left unchanged and the case is recorded. UNKNOWN: carry (left unchanged).
    /// </summary>
    private void DoScp(Instruction inst)
    {
        if (inst.Operands.Count < 6) throw new InvalidOperationException("SCP needs Input, Input Min., Input Max., Scaled Min., Scaled Max. and Output");
        for (int k = 0; k < 6; k++) RefuseUnsupportedOperand(inst, inst.Operands[k]);
        var d = inst.Operands[5];
        if (!d.IsAddress) throw new InvalidOperationException("SCP Output must be an address");
        long x = ReadInt(inst.Operands[0]), x0 = ReadInt(inst.Operands[1]), x1 = ReadInt(inst.Operands[2]);
        long y0 = ReadInt(inst.Operands[3]), y1 = ReadInt(inst.Operands[4]);
        long result;
        if (y1 - y0 == 0 || (x1 - x0 == 0 && x == x0)) result = y0;
        else if (x1 - x0 == 0)
        {
            bool s214 = (Data.GetWord(2, BenchFiles.TypeS, 2, 0) & (1 << 14)) != 0;
            if (s214)
            {
                NoteUnknown("SCP with Input Min. = Input Max. and Input != Input Min.: 1763-RM001D p. 198 says 'a negative overflow'; with S:2/14 set the stored value is not documented, so Dest and S:0 were left unchanged.");
                return;
            }
            WriteInt(d, short.MinValue);
            SetOverflowTrap();
            SetS0(carry: null, overflow: true, zero: false, sign: true);
            return;
        }
        else
        {
            long num = (y1 - y0) * (x - x0), den = x1 - x0;
            if (den < 0) { num = -num; den = -den; }
            long q = num / den, r = num % den; // truncates toward zero
            long trunc = q + y0;
            long nearest = (2 * Math.Abs(r) >= den ? q + (num < 0 ? -1 : 1) : q) + y0;
            if (r != 0 && trunc != nearest)
            {
                NoteUnknown($"SCP: (({y1}-{y0})/({x1}-{x0}))*({x}-{x0})+{y0} is not a whole number and 1766-RM001J p. 140 does not say how a word result is rounded; candidates {nearest} (round) and {trunc} (truncate) differ, so {d.Text()} and S:0 were left unchanged.");
                return;
            }
            result = trunc;
        }
        StoreMathResult(d, result, out short stored, out bool overflow);
        SetS0(carry: null, overflow: overflow, zero: stored == 0, sign: stored < 0);
        NoteUnknown("SCP: S:0/0 carry is not documented in 1766-RM001J; left unchanged.");
    }

    // ---------------------------------------------------------------- TOD, FRD (ch. 11)

    /// <summary>
    /// TOD (p. 168), word Dest: integer Source to BCD, at most 9999. Carry always resets; overflow sets when the
    /// BCD result is larger than 9999 and the minor error flag S:5/0 is also set; zero if the result is zero; sign if the
    /// source word is negative. UNKNOWN: Dest after an overflow and the BCD form of a negative source (Dest left
    /// unchanged; zero left unchanged). Not emulated: Dest S:13 (5-digit math register form), refused.
    /// </summary>
    private void DoTod(Instruction inst)
    {
        var (s, d) = UnaryOperands(inst, allowS13: false);
        int v = ReadInt(s);
        if (v < 0)
        {
            SetS0(carry: false, overflow: null, zero: null, sign: true);
            NoteUnknown("TOD with a negative source: 1766-RM001J p. 168 sets the sign bit but does not say what BCD value (if any) is stored or whether overflow sets; Dest, S:0/1 and S:0/2 were left unchanged.");
            return;
        }
        if (v > 9999)
        {
            SetOverflowTrap();
            SetS0(carry: false, overflow: true, zero: null, sign: false);
            NoteUnknown("TOD overflow (source > 9999, word Dest): 1766-RM001J p. 168 documents S:0/1 and the minor error flag only; Dest and S:0/2 were left unchanged.");
            return;
        }
        int bcd = 0;
        for (int shift = 0, n = v; n > 0; shift += 4, n /= 10) bcd |= (n % 10) << shift;
        short stored = unchecked((short)(ushort)bcd);
        WriteInt(d, stored);
        SetS0(carry: false, overflow: false, zero: stored == 0, sign: false);
    }

    /// <summary>
    /// FRD (pp. 165-166), word Source: BCD to integer. Carry always resets; overflow sets if the source holds a
    /// non-BCD digit (a word source is at most 9999, so "greater than 32,767" cannot happen) and the minor error flag
    /// S:5/0 is also set; zero if the result is zero; sign always resets. UNKNOWN: Dest after an overflow (left
    /// unchanged, zero left unchanged). Not emulated: Source S:13 (5-digit math register form), refused.
    /// </summary>
    private void DoFrd(Instruction inst)
    {
        var (s, d) = UnaryOperands(inst, allowS13: false);
        int w = ReadInt(s) & 0xFFFF;
        int value = 0;
        for (int shift = 12; shift >= 0; shift -= 4)
        {
            int digit = (w >> shift) & 0xF;
            if (digit > 9)
            {
                SetOverflowTrap();
                SetS0(carry: false, overflow: true, zero: null, sign: false);
                NoteUnknown("FRD with a non-BCD source: 1766-RM001J p. 166 documents S:0/1 and the minor error flag only; Dest and S:0/2 were left unchanged.");
                return;
            }
            value = value * 10 + digit;
        }
        WriteInt(d, value);
        SetS0(carry: false, overflow: false, zero: value == 0, sign: false);
    }

    // ---------------------------------------------------------------- CPT (ch. 10, pp. 156-158)

    /// <summary>
    /// CPT: computes the Expression into Dest and "takes on the attributes of the instruction that it is computing"
    /// (p. 157). Math flags (p. 158): carry from the last instruction in the Expression; overflow is set when any
    /// overflow occurs and is never cleared by CPT; zero and sign from Dest; S:5/0 only when overflow is set.
    /// The manual does not state operator precedence or the precision of intermediate results, so only an Expression
    /// with exactly one Table 99 operation on word operands is run:
    ///   a + b, a - b, a * b (as ADD/SUB/MUL into Dest; carry UNKNOWN, left unchanged),
    ///   a AND b, a OR b, a XOR b, NOT a (logical; carry reset),
    ///   - a (NEG), ABS a, SQR a (as NEG/ABS/SQR above).
    /// Anything else (parentheses, more than one operation, /, TOD, FRD, LN, LOG, trig, DEG, RAD, **, a bare copy) is
    /// refused: Dest and S:0 are left unchanged and the case is recorded in UnknownSemantics.
    /// Products that overflow with S:2/14 set are refused too: CPT evaluates at floating point level (p. 158 zero bit
    /// "lower 31 bits of float result"), so the truncated low 16 bits of an inexact float product are not known.
    /// </summary>
    private void DoCpt(Instruction inst)
    {
        if (inst.Operands.Count < 1) throw new InvalidOperationException("CPT needs Dest");
        var d = inst.Operands[0];
        RefuseUnsupportedOperand(inst, d);
        if (!d.IsAddress) throw new InvalidOperationException("CPT Dest must be an address");
        var expr = inst.Expression ?? throw new InvalidOperationException("CPT has no Expression");
        var t = CptExpression.Lex(expr);
        void Refuse(string why) => NoteUnknown($"CPT {d.Text()} \"{expr.Trim()}\": {why}; Dest and S:0 were left unchanged (1766-RM001J pp. 156-158 do not state precedence or intermediate precision).");

        static bool IsOp(CptExpression.Token x) => x.Kind == CptExpression.Kind.Operand;
        string? op = null; Operand? a = null, b = null;
        if (t.Count == 3 && IsOp(t[0]) && IsOp(t[2]) && t[1].Kind is CptExpression.Kind.Symbol or CptExpression.Kind.Word)
        { a = t[0].Operand; b = t[2].Operand; op = t[1].Text; }
        else if (t.Count == 2 && IsOp(t[1]) && t[0].Kind is CptExpression.Kind.Symbol or CptExpression.Kind.Word)
        { a = t[1].Operand; op = t[0].Text == "-" ? "NEG" : t[0].Text; }
        if (op is null) { Refuse("only a single operation is emulated"); return; }
        bool binary = b is not null;
        if (binary && op is not ("+" or "-" or "*" or "AND" or "OR" or "XOR")) { Refuse($"'{op}' between two operands is not emulated"); return; }
        if (!binary && op is not ("NEG" or "NOT" or "ABS" or "SQR")) { Refuse($"'{op}' is not emulated"); return; }
        RefuseUnsupportedOperand(inst, a!);
        if (b is not null) RefuseUnsupportedOperand(inst, b);

        long va = ReadInt(a!), vb = b is null ? 0 : ReadInt(b);
        bool s214 = (Data.GetWord(2, BenchFiles.TypeS, 2, 0) & (1 << 14)) != 0;
        bool? carry;
        long value;
        switch (op)
        {
            case "AND": value = (short)((va & vb) & 0xFFFF); carry = false; break;
            case "OR": value = (short)((va | vb) & 0xFFFF); carry = false; break;
            case "XOR": value = (short)((va ^ vb) & 0xFFFF); carry = false; break;
            case "NOT": value = (short)(~va & 0xFFFF); carry = false; break;
            case "+": value = va + vb; carry = null; break;
            case "-": value = va - vb; carry = null; break;
            case "*":
                value = va * vb;
                if (s214 && (value > short.MaxValue || value < short.MinValue) && Math.Abs(value) > (1 << 24))
                { Refuse("product overflows a word with S:2/14 set and is not exact as a float"); return; }
                carry = null; break;
            case "NEG": value = -va; carry = null; break;
            case "ABS": value = Math.Abs(va); carry = va < 0; break;
            case "SQR":
            {
                long m = Math.Abs(va), r = (long)Math.Floor(Math.Sqrt(m));
                while ((r + 1) * (r + 1) <= m) r++;
                while (r * r > m) r--;
                if (m - r * r > r) r++;
                value = r; carry = va < 0; break;
            }
            default: Refuse($"'{op}' is not emulated"); return;
        }
        StoreMathResult(d, value, out short stored, out bool overflow);
        // p. 158: overflow set when it occurs and never cleared by CPT.
        SetS0(carry: carry, overflow: overflow ? true : null, zero: stored == 0, sign: stored < 0);
        if (carry is null) NoteUnknown($"CPT '{op}': S:0/0 carry for this sub instruction is not documented in 1766-RM001J; left unchanged.");
    }

    // ---------------------------------------------------------------- helpers

    private (Operand S, Operand D) UnaryOperands(Instruction inst, bool allowS13 = true)
    {
        if (inst.Operands.Count < 2) throw new InvalidOperationException(inst.Mnemonic + " needs Source and Dest");
        var s = inst.Operands[0];
        var d = inst.Operands[1];
        RefuseUnsupportedOperand(inst, s);
        RefuseUnsupportedOperand(inst, d);
        if (!d.IsAddress) throw new InvalidOperationException(inst.Mnemonic + " destination must be an address");
        if (!allowS13)
            foreach (var o in new[] { s, d })
                if (o.IsAddress && o.FileType == 'S' && o.Element == 13)
                    throw new InvalidOperationException($"{inst.Mnemonic} {o.Text()}: the math register (S:13/S:14) form is not emulated (1766-RM001J pp. 165-168, S:13 'must be directly addressed')");
        return (s, d);
    }
}
