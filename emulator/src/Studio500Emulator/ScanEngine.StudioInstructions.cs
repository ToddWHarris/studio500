using Studio500.Ladder;

namespace Studio500Emulator;

/// <summary>What DIV does when word sources divide with a remainder and the destination is not S:13.</summary>
public enum DivNonExactPolicy
{
    /// <summary>
    /// Default. 1766-RM001J p. 138 says long-word DIV results "are rounded" and does not say what a word DIV
    /// stores when there is a remainder (UNKNOWN). The two candidates are round to nearest
    /// (1747-RM001G p. 4-9, SLC 500, a different processor family) and truncation toward zero. When both give
    /// the same value (|2 x remainder| &lt; |divisor|) that value is stored. When they differ, the destination
    /// and S:0 are left unchanged and the case is recorded in <see cref="ScanEngine.UnknownSemantics"/>.
    /// </summary>
    RefuseWhenCandidatesDiffer,
    /// <summary>Opt in: round to nearest, half away from zero, as 1747-RM001G p. 4-9 documents for SLC 500 (not ML1400).</summary>
    RoundToNearestSlc1747Rm001g,
    /// <summary>Opt in: truncate toward zero. No ML1400 document states this; offered only for what-if runs.</summary>
    TruncateTowardZero,
}

/// <summary>
/// Instructions added 24 Nov 2026 for the owner's 8 station programs (MicroLogix 1400 Series A, Bul. 1766):
/// EQU (824 uses), NEQ, GRT (54), GEQ (9), LEQ (9), CLR (255), MUL (1), DIV (1); LES (54) moved onto the same
/// compare path so RTC sources work. Semantics are from 1766-RM001J-EN-P (June 2023), printed page numbers:
///   Compare instructions, ch. 9: Table 66 and NAN note p. 127; EQU/NEQ, GRT/LES p. 128; GEQ/LEQ p. 129.
///   Math instructions, ch. 10: "Use the Math Instructions" and Table 69 p. 134; "Updates to Math Status Bits"
///     and "Overflow Trap Bit, S:5/0" p. 135; floating point rules p. 137; MUL/DIV, CLR p. 138.
///   Status file, Appendix B: S:0/0 to S:0/3 pp. 384-385; S:2/14 Math Overflow Selection p. 389;
///     S:5/0 p. 390; Math Register S:13/S:14 p. 393.
///   RTC function file, ch. 3 Table 12 p. 46.
/// For MicroLogix 1100 projects (BENCH_R0), 1763-RM001D-EN-P (Sept 2011) has the same math wording:
///   "Using the Math Instructions" p. 188, "Updates to Math Status Bits" and S:5/0, MUL/DIV/CLR p. 194.
/// Anything those pages do not state is UNKNOWN: the engine records it in <see cref="UnknownSemantics"/> and
/// takes the explicitly documented fallback in the comment at that spot (never a silent choice).
/// Nothing here is verified against a real PLC.
/// </summary>
public sealed partial class ScanEngine
{
    /// <summary>
    /// UNKNOWN execution cases hit at runtime (one line per distinct case). Empty means every executed
    /// instruction stayed on documented behavior.
    /// </summary>
    public List<string> UnknownSemantics { get; } = new();

    /// <summary>
    /// Source for the RTC function file (RTC:0.YR ... RTC:0.DOW). Null = the engine clock's local time
    /// (Clock.GetLocalNow()). This is an emulator choice: a real 1400 keeps its own battery-backed RTC
    /// that RSLogix or a MSG sets (1766-RM001J p. 46-47).
    /// </summary>
    public Func<DateTime>? RtcNow { get; set; }

    /// <summary>EMULATOR-ONLY: feed S:37 to S:42 and S:53 from RtcNow. Default off; on for the 1400 model.</summary>
    public bool FeedRtcStatusWords { get; set; }

    /// <summary>S:37 RTC Year, S:38 Month, S:39 Day, S:40 Hours, S:41 Minutes, S:42 Seconds, S:53 Day of Week.</summary>
    public static readonly (int Word, string Member)[] RtcStatusWords =
        { (37, "YR"), (38, "MON"), (39, "DAY"), (40, "HR"), (41, "MIN"), (42, "SEC"), (53, "DOW") };

    /// <summary>
    /// EMULATOR-ONLY (Emulator 1.1.2): copy the same clock that feeds RTC:0 (RtcNow, default Clock local time) into
    /// S:37 to S:42 and S:53. 1766-RM001J Appendix B pp. 397-399 (and 1763-RM001D pp. 485-487) list these words
    /// as duplicates of RTC:0.YR/MON/DAY/HR/MIN/SEC/DOW (ranges 1998-2097, 1-12, 1-31, 0-23, 0-59, 0-59, 0-6),
    /// read-only, and note that they "can only be accessed via ladder logic" and "cannot be accessed via
    /// communications". This emulator still answers them over PCCC (file 2, type 0x84) so a client can be
    /// developed against it; a real 1400 may refuse or return other values. Not real-1400 verified.
    /// Called at the start of every scan and before every PCCC request (so Program mode still answers).
    /// Only when <see cref="FeedRtcStatusWords"/> is on (the host turns it on for the 1766 / MicroLogix 1400 model).
    /// The 1100 model leaves S:37 to S:42 and S:53 alone: the 5:08 PM real 1100 bench after-clear S file read
    /// back over PCCC has those words at 0, and the 1100 byte-identical upload test depends on that.
    /// </summary>
    public void RefreshRtcStatusWords()
    {
        if (!FeedRtcStatusWords) return;
        if (Data.ElementCount(2, BenchFiles.TypeS) <= 53) return;
        DateTime now = RtcNow?.Invoke() ?? Clock.GetLocalNow().DateTime;
        foreach (var (w, m) in RtcStatusWords)
            Data.SetWord(2, BenchFiles.TypeS, w, 0, (ushort)RtcWordValue(now, m));
    }

    /// <summary>The RTC:0 word value for a member, the same mapping TryReadRtc uses.</summary>
    public static int RtcWordValue(DateTime now, string member) => member switch
    {
        "YR" => now.Year,
        "MON" => now.Month,
        "DAY" => now.Day,
        "HR" => now.Hour,
        "MIN" => now.Minute,
        "SEC" => now.Second,
        "DOW" => (int)now.DayOfWeek,
        _ => throw new InvalidOperationException("not an RTC word: " + member),
    };

    /// <summary>Word DIV with a remainder (see <see cref="DivNonExactPolicy"/>).</summary>
    public DivNonExactPolicy DivWordNonExact { get; set; } = DivNonExactPolicy.RefuseWhenCandidatesDiffer;

    private const int S0Carry = 0, S0Overflow = 1, S0Zero = 2, S0Sign = 3;

    private void NoteUnknown(string text)
    {
        if (!UnknownSemantics.Contains(text, StringComparer.Ordinal))
            UnknownSemantics.Add(text);
    }

    // ---------------------------------------------------------------- compare (ch. 9)

    /// <summary>
    /// EQU A=B, NEQ A!=B (p. 128 "EQU and NEQ Instruction Operation"); GRT A&gt;B, LES A&lt;B (p. 128);
    /// GEQ A&gt;=B, LEQ A&lt;=B (p. 129). Input instructions: the rung state after the instruction is the table
    /// result ANDed with the incoming rung state. No compare page lists any S:0 update, so none is made.
    /// Word operands only here. Floating point (NAN rule p. 127) and long words are refused, not emulated:
    /// no station uses them in a compare.
    /// </summary>
    private bool Compare(Instruction inst)
    {
        if (inst.Operands.Count < 2) throw new InvalidOperationException(inst.Mnemonic + " needs Source A and Source B");
        var a = inst.Operands[0];
        var b = inst.Operands[1];
        RefuseUnsupportedOperand(inst, a);
        RefuseUnsupportedOperand(inst, b);
        int va = ReadInt(a), vb = ReadInt(b);
        return inst.Mnemonic switch
        {
            "EQU" => va == vb,
            "NEQ" => va != vb,
            "GRT" => va > vb,
            "LES" => va < vb,
            "GEQ" => va >= vb,
            "LEQ" => va <= vb,
            _ => throw new InvalidOperationException("not a compare: " + inst.Mnemonic),
        };
    }

    // ---------------------------------------------------------------- RTC function file (ch. 3)

    // Logic 1.6.2 models these as OperandKind.FunctionFile (Function, Element, Member, Word, Bit).
    // Word sub-elements and ranges: 1766-RM001J p. 46 Table 12; same words and ranges on 1763-RM001D p. 51.
    // Only RTC:0.YR/MON/DAY/HR/MIN/SEC/DOW word reads are emulated. Values come from RtcNow
    // (default: engine clock local time). This is an emulator choice; a real 1400 keeps its own battery-backed RTC.

    private bool TryReadRtc(Operand a, out int value)
    {
        value = 0;
        if (a.Kind != OperandKind.FunctionFile) return false;
        if (!string.Equals(a.Function, "RTC", StringComparison.Ordinal)) return false;

        // Table 12 / 1763-RM001D p. 51 document only RTC:0, named word members, and bits DS/BL.
        bool isRtcWord = a.Element == 0 && a.Bit is null && a.Member is string m
                         && FunctionFiles.RtcWords.Contains(m);
        if (!isRtcWord)
        {
            string why = a.Element != 0 ? "only RTC:0 is documented"
                       : a.Bit is not null || (a.Member is not null && a.Member.StartsWith("/", StringComparison.Ordinal))
                         ? "RTC:0/DS and RTC:0/BL bits are not emulated"
                       : "only named word members YR/MON/DAY/HR/MIN/SEC/DOW are emulated";
            throw new InvalidOperationException(
                "RTC address " + a.Text() + " is not emulated (" + why + "; 1766-RM001J p. 46 Table 12, 1763-RM001D p. 51)");
        }

        DateTime now = RtcNow?.Invoke() ?? Clock.GetLocalNow().DateTime;
        // YR 1998...2097, MON 1...12, DAY 1...31, HR 0...23 (military time), MIN 0...59, SEC 0...59,
        // DOW 0...6 Sunday to Saturday (.NET DayOfWeek uses the same numbering as Table 12).
        value = RtcWordValue(now, a.Member!);
        return true;
    }

    // ---------------------------------------------------------------- math (ch. 10)

    /// <summary>
    /// CLR: "set the Destination to a value of zero" (p. 138). CLR is a math instruction (p. 133 list, Table 69
    /// p. 134), so the general "Updates to Math Status Bits" table (p. 135) applies to the result 0: S:0/0 carry
    /// resets (no carry), S:0/1 overflow resets (0 fits), S:0/2 zero sets, S:0/3 sign resets. S:5/0 is not
    /// touched because overflow is not set (p. 389-390).
    /// </summary>
    private void DoClr(Instruction inst)
    {
        var d = inst.Operands[0];
        RefuseUnsupportedOperand(inst, d);
        if (!d.IsAddress) throw new InvalidOperationException("CLR destination must be an address");
        WriteInt(d, 0);
        SetS0(carry: false, overflow: false, zero: true, sign: false);
    }

    /// <summary>
    /// MUL: Source A x Source B into Dest (p. 138). Sources evaluated at the highest precision of the operands,
    /// result converted to the destination size (p. 134). If it does not fit: S:0/1 sets, S:5/0 sets, and the
    /// destination is +32,767/-32,768 when S:2/14 is clear, or the unsigned truncated low 16 bits when S:2/14
    /// is set (p. 389; same rule p. 134). Zero and sign follow the value stored (p. 135, S:0/3 "MSB is set").
    /// UNKNOWN (not stated for ML1400): whether MUL generates a carry (S:0/0 left unchanged), and what MUL
    /// writes to the math register S:13/S:14 when Dest is not S:13 (p. 393 says only that MUL uses them;
    /// left unchanged).
    /// </summary>
    private void DoMul(Instruction inst)
    {
        var (a, b, d) = MathOperands(inst);
        long product = (long)ReadInt(a) * ReadInt(b);
        StoreMathResult(d, product, out short stored, out bool overflow);
        SetS0(carry: null, overflow: overflow, zero: stored == 0, sign: stored < 0);
        NoteUnknown("MUL: S:0/0 carry for multiply is not documented in 1766-RM001J (p. 135 says only 'sets if carry is generated'); left unchanged. 1747-RM001G p. 4-9 (SLC 500) says always resets.");
        NoteUnknown("MUL: S:13/S:14 contents after MUL are not documented in 1766-RM001J (p. 393 says only that MUL uses the math register); left unchanged. 1747-RM001G p. 4-9 (SLC 500) says the 32-bit product.");
    }

    /// <summary>
    /// DIV: Source A / Source B into Dest (p. 138). Word sources with Dest directly S:13: quotient to S:14,
    /// remainder to S:13 (p. 138). Overflow rule as MUL (p. 134, p. 389). Divide by zero sets S:5/0 (p. 135
    /// "Overflow Trap Bit, S:5/0": "set upon detection of a mathematical overflow or division by zero").
    /// UNKNOWN for ML1400: the stored result of a word DIV with a remainder (see DivNonExactPolicy), the
    /// destination and S:0 after a divide by zero, S:0/0 carry, S:13/S:14 when Dest is not S:13, status bits
    /// and negative-operand signs in the S:13 form.
    /// </summary>
    private void DoDiv(Instruction inst)
    {
        var (a, b, d) = MathOperands(inst);
        int va = ReadInt(a), vb = ReadInt(b);
        if (vb == 0)
        {
            SetOverflowTrap();
            NoteUnknown("DIV by zero: 1766-RM001J p. 135 documents only S:5/0 (set). Destination, S:0/0 to S:0/3 and S:13/S:14 are not documented; left unchanged. 1747-RM001G p. 4-10 (SLC 500) sets S:0/1 and stores 32767.");
            return;
        }
        bool destIsS13 = d.IsAddress && d.FileType == 'S' && d.FileNumber == 2 && d.Element == 13 && d.Word == 0
                         && !d.IsBit && !d.IsIndirect && !d.HashPrefix;
        if (destIsS13)
        {
            if (va < 0 || vb < 0)
            {
                NoteUnknown("DIV to S:13 with a negative source: sign of quotient/remainder is not documented in 1766-RM001J p. 138; S:13/S:14 left unchanged.");
                return;
            }
            Data.SetWord(2, BenchFiles.TypeS, 14, 0, unchecked((ushort)(short)(va / vb)));
            Data.SetWord(2, BenchFiles.TypeS, 13, 0, unchecked((ushort)(short)(va % vb)));
            NoteUnknown("DIV to S:13: S:0 status bits for this form are not documented in 1766-RM001J; left unchanged.");
            return;
        }

        long result;
        long q = va / vb, r = va % vb; // C# truncates toward zero
        if (r == 0) result = q; // exact quotient: no rounding question
        else
        {
            long trunc = q;
            long nearest = 2 * Math.Abs(r) >= Math.Abs((long)vb) ? q + ((va < 0) ^ (vb < 0) ? -1 : 1) : q;
            switch (DivWordNonExact)
            {
                case DivNonExactPolicy.RoundToNearestSlc1747Rm001g: result = nearest; break;
                case DivNonExactPolicy.TruncateTowardZero: result = trunc; break;
                default:
                    if (trunc != nearest)
                    {
                        NoteUnknown($"DIV {va}/{vb}: word DIV with a remainder is not documented in 1766-RM001J p. 138 (only long words 'are rounded'); candidates {nearest} (round, 1747-RM001G p. 4-9) and {trunc} (truncate) differ, so {d.Text()} and S:0 were left unchanged. Set DivWordNonExact to choose.");
                        return;
                    }
                    result = trunc;
                    break;
            }
        }
        StoreMathResult(d, result, out short stored, out bool overflow);
        SetS0(carry: null, overflow: overflow, zero: stored == 0, sign: stored < 0);
        NoteUnknown("DIV: S:0/0 carry for divide is not documented in 1766-RM001J; left unchanged. 1747-RM001G p. 4-10 (SLC 500) says always resets.");
        NoteUnknown("DIV: S:13/S:14 contents when Dest is not S:13 are not documented in 1766-RM001J (p. 393); left unchanged. 1747-RM001G p. 4-10 (SLC 500) says unrounded quotient in S:14, remainder in S:13.");
    }

    private (Operand A, Operand B, Operand D) MathOperands(Instruction inst)
    {
        if (inst.Operands.Count < 3) throw new InvalidOperationException(inst.Mnemonic + " needs Source A, Source B and Dest");
        var a = inst.Operands[0];
        var b = inst.Operands[1];
        var d = inst.Operands[2];
        RefuseUnsupportedOperand(inst, a);
        RefuseUnsupportedOperand(inst, b);
        RefuseUnsupportedOperand(inst, d);
        if (!d.IsAddress) throw new InvalidOperationException(inst.Mnemonic + " destination must be an address");
        // p. 134: "Sources can be constants or an address, but both sources cannot be constants."
        if (!a.IsAddress && !b.IsAddress && !IsRtc(a) && !IsRtc(b))
            throw new InvalidOperationException(inst.Mnemonic + ": both sources cannot be constants (1766-RM001J p. 134)");
        return (a, b, d);
    }

    /// <summary>True for an emulated RTC word source (RTC:0.YR ... RTC:0.DOW), not a constant.</summary>
    private static bool IsRtc(Operand o)
        => o.Kind == OperandKind.FunctionFile
           && string.Equals(o.Function, "RTC", StringComparison.Ordinal)
           && o.Element == 0 && o.Bit is null
           && o.Member is string m && FunctionFiles.RtcWords.Contains(m);

    /// <summary>
    /// Word destination store with the documented overflow rule (p. 134; S:2/14 p. 389): when the value does
    /// not fit in a word, S:0/1 sets, S:5/0 sets, and the destination gets +32,767 / -32,768 (S:2/14 clear) or
    /// the unsigned truncated least significant 16 bits (S:2/14 set).
    /// </summary>
    private void StoreMathResult(Operand dest, long value, out short stored, out bool overflow)
    {
        overflow = value > short.MaxValue || value < short.MinValue;
        if (!overflow) stored = (short)value;
        else
        {
            bool s214 = (Data.GetWord(2, BenchFiles.TypeS, 2, 0) & (1 << 14)) != 0;
            stored = s214 ? unchecked((short)(ushort)(value & 0xFFFF)) : (value > 0 ? short.MaxValue : short.MinValue);
            SetOverflowTrap();
        }
        WriteInt(dest, stored);
    }

    /// <summary>
    /// S:5/0 is set, never cleared, by a math instruction: p. 389 (S:2/14 lists "The overflow trap bit S:5/0 is
    /// set"), p. 384 (S:0/1 "Whenever this bit is set (1), the overflow trap bit S:5/0 is also set"), p. 137
    /// ("only set if the Overflow bit is set. Otherwise, it remains in its last state"), p. 390 (user clears it
    /// with OTU S:5/0). The p. 135 table row "Sets if the Overflow Bit is set, otherwise resets" conflicts with
    /// those pages; the set-only reading matches the three other pages and the existing ADD.
    /// Not emulated: the recoverable major error 0020 that p. 135 / p. 390 declare when S:5/0 is still set at
    /// END or TND (the existing ADD does not emulate it either).
    /// </summary>
    private void SetOverflowTrap()
    {
        ushort s5 = Data.GetWord(2, BenchFiles.TypeS, 5, 0);
        Data.SetWord(2, BenchFiles.TypeS, 5, 0, (ushort)(s5 | 1));
    }

    /// <summary>Write S:0/0 to S:0/3 (p. 135 table; pp. 384-385). A null argument leaves that bit unchanged.</summary>
    private void SetS0(bool? carry, bool? overflow, bool? zero, bool? sign)
    {
        ushort s0 = Data.GetWord(2, BenchFiles.TypeS, 0, 0);
        static ushort Put(ushort w, int bit, bool? v) => v is null ? w : v.Value ? (ushort)(w | (1 << bit)) : (ushort)(w & ~(1 << bit));
        s0 = Put(s0, S0Carry, carry);
        s0 = Put(s0, S0Overflow, overflow);
        s0 = Put(s0, S0Zero, zero);
        s0 = Put(s0, S0Sign, sign);
        Data.SetWord(2, BenchFiles.TypeS, 0, 0, s0);
    }

    /// <summary>
    /// Refuse operands the emulator does not model for these instructions: F (floating point, rules on p. 127
    /// and p. 137 are documented but not implemented here), L (long word, no L file in the emulator image),
    /// indirect / indexed addresses, and function files other than RTC word reads. None occur in the station programs
    /// station programs.
    /// </summary>
    private void RefuseUnsupportedOperand(Instruction inst, Operand o)
    {
        if (o.Kind == OperandKind.Address)
        {
            if (o.FileType is 'F' or 'L')
                throw new InvalidOperationException($"{inst.Mnemonic} {o.Text()}: {(o.FileType == 'F' ? "floating point" : "long word")} operands are not emulated yet (1766-RM001J p. 127 / p. 137 rules not implemented)");
            if (o.IsIndirect || o.HashPrefix)
                throw new InvalidOperationException($"{inst.Mnemonic} {o.Text()}: indirect or indexed operands are not emulated for this instruction");
            if (o.IsBit)
                throw new InvalidOperationException($"{inst.Mnemonic} {o.Text()}: word operand required");
        }
        else if (o.Kind == OperandKind.NamedFile)
        {
            // ST (1766-RM001J Table 142) and SLC 500 M0/M1 files: the emulator image has no ST or M file.
            throw new InvalidOperationException($"{inst.Mnemonic} {o.Text()}: ST and M file operands are not emulated");
        }
        else if (o.Kind == OperandKind.FunctionFile)
        {
            if (IsRtc(o)) return;
            string msg = $"{inst.Mnemonic} {o.Text()}: function-file operand not emulated (only RTC:0.YR/MON/DAY/HR/MIN/SEC/DOW word reads, 1766-RM001J p. 46 Table 12 / 1763-RM001D p. 51)";
            // RTC bits DS/BL and other RTC forms in Table 12 / p. 51 are documented but not emulated
            // (same refusal as before). Other function files (HSC, PTOX, ...) have no emulator field
            // mapping, so they are UNKNOWN (never a silent 0).
            if (!string.Equals(o.Function, "RTC", StringComparison.Ordinal))
                NoteUnknown(msg);
            throw new InvalidOperationException(msg);
        }
        else if (o.Kind == OperandKind.Constant
                 && !int.TryParse(o.Value, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out _))
        {
            throw new InvalidOperationException($"{inst.Mnemonic} {o.Text()}: operand form not emulated (floating point constant)");
        }
    }
}
