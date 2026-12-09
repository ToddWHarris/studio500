// Copyright (c) Bartlow Enterprises. All rights reserved.
// MicroLogix 1400 (1766) ladder body encoder. Opcodes, instruction lengths, the 00 00
// rung header, END body 30 00, and the allowed operand qualifiers are taken from
// the owner's 2 Dec 2026 RSLogix 500 capture of Bench1400_CAP1 to the bench PLC
// (cap1/decode.md). The 1100 encoder in BinaryCodec is unchanged.
//
// Proven mnemonics from cap1 plus cap2 (2 Dec 2026 RSS BENCH1400_CAP2): XIC, XIO,
// OTE, OTL, OTU, EQU, GRT, LES, MOV, CLR, CTU, CTD, RES, JSR, TON with time bases
// 0.01, 1.0, and 0.001, I/O and T/C status bits, and END. Anything else is refused.
//
// Decoder (ml1400-upload-20261205): reads an ML1400 upload (SYS 0 type 0x03) with exactly the encodings above. Sources, all
// RSLogix 500 projects with their compiled bytes on the box:
// cap1 = the owner's 2 Dec 2026 RSLogix 500 download of Bench1400_CAP1 to the bench 1400 (pcap, 0xAA writes; bench-1400-20261202/cap1/decode.md,
//          RSS source rungs from Bench1400_CAP1.RSS): XIC, OTE, OTL, OTU, EQU, GRT, CLR, CTU, CTD, TON 0.01, MOV, END.
//   cap2 = BENCH1400_CAP2.RSS (sha256 4af8fefc...), COMPILER stream, its PROGRAM FILES rungs (cap2/decode.md): XIO, LES, RES (T and C),
//          JSR, TON 1.0, TON 0.001, I:0 and O:0 bits, T4 DN/TT and C5 DN bits, B3:1 element addressing.
//   The bench .251 uploads of 4 Dec 2026 (weekend-20261205/bench-backups, three folders) hold LAD 2 and LAD 3 byte-identical to cap2.
// The 1766-RM001 instruction set manual names the instructions and time bases but gives no binary encoding, so no encoding comes from it.
// Only the operand forms seen in those programs are read (qualifier bytes, file numbers, bit numbers, trailing words). A rung with
// anything else is kept as a read-only placeholder: no elements, the raw body bytes and the reason (Rung.RawBody, Rung.NotVerified).
using System.Buffers.Binary;
using System.Globalization;

namespace Studio500.Ladder;

public static class BinaryCodec1400
{
    public const ushort OpXic = 0x00E4, OpXio = 0x00E8, OpOte = 0x00BC, OpOtl = 0x00C0, OpOtu = 0x00C4;
    public const ushort OpEqu = 0x00C8, OpGrt = 0x00D0, OpLes = 0x00D8, OpMov = 0x0070, OpClr = 0x0050;
    public const ushort OpCtu = 0x0044, OpCtd = 0x0048, OpRes = 0x004C, OpJsr = 0x0054;
    public const ushort OpTon001 = 0x003C, OpTon10 = 0x0158, OpTon0001 = 0x029C, OpEnd = 0x0030;

    /// <summary>Bit instructions are opcode (2) plus one 6-byte operand. No length word (cap1 rungs 0,1,2 and the bit half of 3-9).</summary>
    public static readonly HashSet<string> BitOps = new(StringComparer.Ordinal) { "XIC", "XIO", "OTE", "OTL", "OTU" };

    public static readonly IReadOnlyDictionary<string, ushort> Opcodes = new Dictionary<string, ushort>(StringComparer.Ordinal)
    {
        ["XIC"] = OpXic, ["XIO"] = OpXio, ["OTE"] = OpOte, ["OTL"] = OpOtl, ["OTU"] = OpOtu,
        ["EQU"] = OpEqu, ["GRT"] = OpGrt, ["LES"] = OpLes, ["MOV"] = OpMov, ["CLR"] = OpClr,
        ["CTU"] = OpCtu, ["CTD"] = OpCtd, ["RES"] = OpRes, ["JSR"] = OpJsr,
        ["TON"] = OpTon001, // TON opcode is selected by time base in EncodeElements; 0.01 is the default here
    };

    /// <summary>Operand type/file bytes proven on the cap1 program (B3 bits, N7 words, T4/C5 structures, integer immediate).</summary>
    public static readonly IReadOnlyDictionary<(string Role, char Type), (byte, byte)> Qualifiers = new Dictionary<(string, char), (byte, byte)>
    {
        [("bit", 'B')] = (0x01, 0x03),
        [("bit", 'I')] = (0x00, 0x01), // cap2 rungs 1-2: XIC I:0.0/0 and I:0.0/5
        [("bit", 'O')] = (0x00, 0x00), // cap2 rungs 1-2: OTE O:0.0/0 and O:0.0/3
        [("bit", 'T')] = (0x0A, 0x04), // cap2 rungs 3-4: XIC T4:0/DN (bit 13) and /TT (bit 14)
        [("bit", 'C')] = (0x0A, 0x05), // cap2 rung 5: XIC C5:0/DN (bit 13)
        [("word", 'N')] = (0x81, 0x07),
        [("struct", 'T')] = (0x96, 0x04),
        [("struct", 'C')] = (0x96, 0x05),
    };
    public static readonly (byte, byte) QualImm = (0x93, 0x29);
    public static readonly HashSet<string> StructOps = new(StringComparer.Ordinal) { "TON", "CTU", "CTD", "RES" };

    public const string Unsupported =
        "this 1400 encoding is not in the 2 Dec 2026 cap1 or cap2 captures";

    static void WriteU16(List<byte> o, ushort v)
    {
        o.Add((byte)(v & 0xFF));
        o.Add((byte)(v >> 8));
    }

    public static ushort TonOpcode(double seconds) => seconds switch
    {
        0.01 => OpTon001,
        1.0 => OpTon10,
        0.001 => OpTon0001,
        _ => throw new NotObservedException($"TON time base {seconds} is not a cap1/cap2-proven encoding (0.01, 1.0, 0.001)"),
    };

    /// <summary>Trailing word on the TON structure operand = the timer element number (ml1400-upload-20261205). Proven on all 402 TON
    /// instructions of the eight station .RSS COMPILER images against their .SLC exports (T4:0 to T4:99, all three time bases), and
    /// consistent with cap1 T4:0 (0) and cap2 T4:1 (1), T4:2 (2). The earlier reading (trail follows the time base) matched cap1/cap2 only
    /// by coincidence. CTU, CTD and RES keep trailing word 0 (233 station instructions).</summary>
    public static int TonTrail(int timerElement) => timerElement;

    public static byte[] EncodeOperand(Operand o, string mnemonic, AddressMap amap, int? trailOverride = null)
    {
        if (o.Kind == OperandKind.Immediate)
        {
            int v = int.Parse(o.Value ?? "", CultureInfo.InvariantCulture);
            if (v < short.MinValue || v > short.MaxValue)
                throw new NotObservedException($"immediate {v} is outside a 16-bit integer");
            var b = new byte[6];
            b[0] = QualImm.Item1; b[1] = QualImm.Item2;
            BinaryPrimitives.WriteUInt16LittleEndian(b.AsSpan(4), (ushort)(unchecked((short)v)));
            return b;
        }
        if (o.Kind != OperandKind.Address) throw new NotObservedException($"1400 operand kind {o.Kind}: {Unsupported}");
        if (o.IsIndirect || o.HashPrefix || o.BitOnly)
            throw new NotObservedException($"indirect/indexed address {o.Text()}: {Unsupported}");
        string role = StructOps.Contains(mnemonic) ? "struct" : (o.IsBit ? "bit" : "word");
        if (!Qualifiers.TryGetValue((role, o.FileType), out var q))
            throw new NotObservedException($"1400 qualifier for {role} {o.FileType}: {Unsupported}");
        int ptr = amap.Pointer(o.FileType, o.FileNumber, o.Element, o.Word);
        // Cap1 struct operands (including C5:1) use trailing word 0, not the element number (1100 rule).
        // TON is the exception: its trailing word is the timer element number (see TonTrail).
        int trail = trailOverride ?? (role == "bit" ? o.Bit ?? throw new NotObservedException("bit operand without a bit number") : 0);
        var r = new byte[6];
        r[0] = q.Item1; r[1] = q.Item2;
        BinaryPrimitives.WriteUInt16LittleEndian(r.AsSpan(2), (ushort)ptr);
        BinaryPrimitives.WriteUInt16LittleEndian(r.AsSpan(4), (ushort)trail);
        return r;
    }

    public static byte[] EncodeElements(IEnumerable<LadderElement> els, AddressMap amap)
    {
        var o = new List<byte>();
        foreach (var e in els)
        {
            if (e is Branch) throw new NotObservedException("1400 branch: " + Unsupported);
            var ins = (Instruction)e;
            if (ins.Mnemonic is "TOF" or "RTO") throw new NotObservedException($"{ins.Mnemonic}: {BinaryCodec.TofRtoUnsupported}");
            ushort opc;
            int? trailOverride = null;
            if (ins.Mnemonic == "TON")
            {
                if (ins.TimeBase is null) throw new NotObservedException("TON time base unknown; cap1/cap2 prove 0.01, 1.0, and 0.001 only");
                var sec = FileTypes.TimeBaseSeconds(ins.TimeBase)
                    ?? throw new NotObservedException($"TON time base {ins.TimeBase} is not a cap1/cap2-proven encoding");
                opc = TonOpcode(sec);
                trailOverride = TonTrail(ins.Operands.Count > 0 ? ins.Operands[0].Element : 0);
            }
            else if (!Opcodes.TryGetValue(ins.Mnemonic, out opc))
                throw new NotObservedException($"1400 opcode for {ins.Mnemonic}: {Unsupported}");
            var ops = ins.Operands.Select(x => EncodeOperand(x, ins.Mnemonic, amap, trailOverride)).ToArray();
            int bodyLen = 2 + (BitOps.Contains(ins.Mnemonic) ? 0 : 2) + ops.Sum(x => x.Length);
            WriteU16(o, opc);
            if (!BitOps.Contains(ins.Mnemonic)) WriteU16(o, (ushort)bodyLen);
            foreach (var op in ops) o.AddRange(op);
        }
        return o.ToArray();
    }

    static byte[] Frame(byte[] body)
    {
        var r = new byte[6 + body.Length];
        r[0] = 0x00; r[1] = 0x00;
        BinaryPrimitives.WriteUInt16LittleEndian(r.AsSpan(2), (ushort)BinaryCodec.RungChecksum(body));
        BinaryPrimitives.WriteUInt16LittleEndian(r.AsSpan(4), (ushort)r.Length);
        body.CopyTo(r, 6);
        return r;
    }

    public static byte[] EncodeRung(IEnumerable<LadderElement> els, AddressMap amap)
    {
        var list = els as IReadOnlyCollection<LadderElement> ?? els.ToList();
        if (list.Count == 0) throw new NotObservedException(BinaryCodec.EmptyRungUnsupported);
        return Frame(EncodeElements(list, amap));
    }

    /// <summary>END body is 30 00 (cap1 rung 10 and the nine as-found END rungs).</summary>
    public static byte[] EncodeEndRung() => Frame(new byte[] { (byte)(OpEnd & 0xFF), (byte)(OpEnd >> 8) });

    public static byte[] EncodeLadderFile(ProgramFile pf, AddressMap amap)
    {
        var o = new List<byte>();
        foreach (var r in pf.Rungs) o.AddRange(EncodeRung(r.Elements, amap));
        o.AddRange(EncodeEndRung());
        return o.ToArray();
    }

    /// <summary>Timer/counter element: CTL, PRE, ACC, little-endian, 6 bytes (cap1 T4:0 and C5:0/C5:1).</summary>
    public static byte[] TimerOrCounter(int pre, int acc = 0, int ctl = 0)
    {
        var b = new byte[6];
        BinaryPrimitives.WriteUInt16LittleEndian(b.AsSpan(0), (ushort)ctl);
        BinaryPrimitives.WriteUInt16LittleEndian(b.AsSpan(2), (ushort)pre);
        BinaryPrimitives.WriteUInt16LittleEndian(b.AsSpan(4), (ushort)acc);
        return b;
    }

    public static byte[] Integers(params int[] values)
    {
        var b = new byte[checked(values.Length * 2)];
        for (int i = 0; i < values.Length; i++)
            BinaryPrimitives.WriteInt16LittleEndian(b.AsSpan(i * 2), (short)values[i]);
        return b;
    }

    // ---------------- decode (ml1400-upload-20261205) ----------------
    // Two kinds of source, both RSLogix 500 compiled ladder in the PLC's own format:
    //  * cap1 / cap2 (2 Dec 2026 bench captures, see the file header);
    //  * the eight station .RSS COMPILER images paired with RSLogix's .SLC export of the same project (stations source-20261124 and
    //    slc-20261124). An encoding is taken from them only when every station rung that uses it decodes to exactly the .SLC rung text.
    //    The COMPILER stream is the PLC image: for four program pairs (ML1400 cap1 vs the run-6/7/8 bench uploads, ML1400 cap2 vs the
    //    4 Dec .251 uploads, ML1100 BENCH_R0 vs PcccUpload/live/20261122-221016, ML1100 R4 vs rev4/plc-upload-20261123b) every uploaded
    //    ladder file is a byte-identical substring of the .RSS COMPILER stream, and every station rung passes the PLC rung checksum.
    /// <summary>Bit qualifier to (file letter, file number).</summary>
    static readonly Dictionary<(byte, byte), (char T, int F)> BitQual = new()
    {
        [(0x01, 0x03)] = ('B', 3), [(0x00, 0x01)] = ('I', 1), [(0x00, 0x00)] = ('O', 0), [(0x0A, 0x04)] = ('T', 4), [(0x0A, 0x05)] = ('C', 5),
    };
    /// <summary>T and C status bits seen: DN (13) and TT (14) on T4, DN (13) on C5 (cap2; stations: 451 T4 and 53 C5 bit operands, DN and TT only).</summary>
    static readonly Dictionary<char, int[]> StatusBits = new() { ['T'] = new[] { 13, 14 }, ['C'] = new[] { 13 } };
    static readonly Dictionary<ushort, string> BitMn = new() { [OpXic] = "XIC", [OpXio] = "XIO", [OpOte] = "OTE", [OpOtl] = "OTL", [OpOtu] = "OTU" };
    /// <summary>Two-operand compares, length 0x10: EQU, GRT, LES (cap1/cap2), GEQ 0x00D4 and LEQ 0x00DC (stations, 9 rungs each).</summary>
    static readonly Dictionary<ushort, string> CmpMn = new() { [OpEqu] = "EQU", [OpGrt] = "GRT", [OpLes] = "LES", [0x00D4] = "GEQ", [0x00DC] = "LEQ" };
    /// <summary>Three-operand math, length 0x16 (source A, source B, destination): MUL 0x00A4 and DIV 0x00A8 (stations, one rung each).</summary>
    static readonly Dictionary<ushort, string> MathMn = new() { [0x00A4] = "MUL", [0x00A8] = "DIV" };
    /// <summary>TON opcode by time base (cap1 0.01, cap2 1.0 and 0.001; stations: 355, 36 and 11 TONs, every one matching its .SLC time base).</summary>
    static readonly Dictionary<ushort, string> TonBase = new() { [OpTon001] = "0.01", [OpTon10] = "1.0", [OpTon0001] = "0.001" };
    /// <summary>Branch tokens, 4 bytes each (stations: all 2483 placeholder rungs of the first pass align with the .SLC BST/NXB/BND exactly).
    /// BST is 0x0008 0x02D4 (3242x). NXB is X 0x0010 and BND is X 0x000C with X = 0x02D0 or 0x0014 (NXB 3566 / 559, BND 1515 / 1727).
    /// X does not change the rung text; what it encodes is not settled, so these rungs are read but never re-encoded.</summary>
    const ushort OpBst = 0x0008, BstWord = 0x02D4, LegA = 0x02D0, LegB = 0x0014, NxbWord = 0x0010, BndWord = 0x000C;
    /// <summary>Word qualifiers to the operand text, each proven against .SLC operands (stations) or cap1.</summary>
    /// 81 07 N7 word (cap1; 1083 station operands), 81 03 B3 element word (CLR, 255), 82 04 T4 .PRE (1), 82 05 C5 .ACC (54), 88 17 RTC:0 (YR to SEC, 893).
    static readonly string[] RtcWords = { "YR", "MON", "DAY", "HR", "MIN", "SEC" };
    const int RtcBase = 0x4240; // all eight stations: RTC:0.YR = 0x4240 ... RTC:0.SEC = 0x424A

    sealed class Unproven(string message) : Exception(message);

    static ushort U16(ReadOnlySpan<byte> b, int o) => BinaryPrimitives.ReadUInt16LittleEndian(b[o..]);

    static Operand BitOperand(ReadOnlySpan<byte> raw, AddressMap amap)
    {
        var q = (raw[0], raw[1]); int ptr = U16(raw, 2), bit = U16(raw, 4);
        if (!BitQual.TryGetValue(q, out var tf)) throw new Unproven($"bit operand qualifier {q.Item1:x2} {q.Item2:x2} is not in cap1, cap2 or the station .RSS/.SLC pairs");
        var (t, f, e, w) = Resolve(amap, ptr);
        if (t != tf.T || f != tf.F) throw new Unproven($"bit qualifier says {tf.T}{tf.F}, the address 0x{ptr:x4} is in {t}{f}");
        if (bit > 15) throw new Unproven($"bit number {bit}");
        // I:0 words 0 and 1 (I:0.1/0 to /3 in the stations, 2298 bit operands); O:0 word 0 only. Other words would need the I/O slot map.
        if (t == 'I' && w > 1) throw new Unproven($"I file word {w} (only I:0 words 0 and 1 are proven; the I/O slot map is not)");
        if (t == 'O' && w != 0) throw new Unproven($"O file word {w} (only O:0 word 0 is proven; the I/O slot map is not)");
        if (StatusBits.TryGetValue(t, out var ok) && (w != 0 || !ok.Contains(bit))) throw new Unproven($"{t}{f}:{e} bit {bit} word {w} (only DN/TT on word 0 are proven)");
        if (t is 'I' or 'O') return SlcFormat.ParseOperand($"{t}:0.{w}/{bit}");
        return new Operand(OperandKind.Address, t, f, e, w, bit);
    }

    /// <summary>A word operand: integer immediate (93 29 00 00 value) or one of the proven word qualifiers.</summary>
    static Operand WordOrImmediate(ReadOnlySpan<byte> raw, AddressMap amap, bool immediateAllowed)
    {
        var q = (raw[0], raw[1]); int ptr = U16(raw, 2), tr = U16(raw, 4);
        if (q == QualImm)
        {
            if (!immediateAllowed) throw new Unproven("an immediate as a destination");
            if (ptr != 0) throw new Unproven($"immediate with pointer word 0x{ptr:x4}");
            return Operand.Immediate(unchecked((short)tr).ToString(CultureInfo.InvariantCulture));
        }
        if (tr != 0) throw new Unproven($"word operand with trailing word {tr}");
        if (q == (0x88, 0x17))
        {
            int k = (ptr - RtcBase) / 2;
            if ((ptr - RtcBase) % 2 != 0 || k < 0 || k >= RtcWords.Length) throw new Unproven($"RTC qualifier with address 0x{ptr:x4} (only RTC:0.YR to .SEC are proven)");
            return SlcFormat.ParseOperand("RTC:0." + RtcWords[k]);
        }
        (char T, int F, string? Sub)? want = q switch
        {
            (0x81, 0x07) => ('N', 7, null),
            (0x81, 0x03) => ('B', 3, null),
            (0x82, 0x04) => ('T', 4, "PRE"),
            (0x82, 0x05) => ('C', 5, "ACC"),
            _ => null,
        };
        if (want is null) throw new Unproven($"word operand qualifier {q.Item1:x2} {q.Item2:x2} is not in cap1, cap2 or the station .RSS/.SLC pairs");
        var (t, f, e, w) = Resolve(amap, ptr);
        if (t != want.Value.T || f != want.Value.F) throw new Unproven($"word qualifier says {want.Value.T}{want.Value.F}, address 0x{ptr:x4} is in {t}{f}");
        if (want.Value.Sub is string sub)
        {
            int need = sub == "PRE" ? 1 : 2;
            if (w != need) throw new Unproven($"{t}{f}:{e} word {w} with qualifier {q.Item1:x2} {q.Item2:x2} (only .{sub} is proven)");
            return SlcFormat.ParseOperand($"{t}{f}:{e}.{sub}");
        }
        if (w != 0) throw new Unproven($"{t}{f}:{e} word {w}");
        return new Operand(OperandKind.Address, t, f, e, w);
    }

    static Operand Struct(ReadOnlySpan<byte> raw, AddressMap amap, string allowed, bool trailIsElement)
    {
        var q = (raw[0], raw[1]); int ptr = U16(raw, 2), tr = U16(raw, 4);
        char want = q == (0x96, 0x04) ? 'T' : q == (0x96, 0x05) ? 'C' : '?';
        if (want == '?' || !allowed.Contains(want)) throw new Unproven($"structure qualifier {q.Item1:x2} {q.Item2:x2} here is not proven");
        var (t, f, e, w) = Resolve(amap, ptr);
        if (t != want || f != (want == 'T' ? 4 : 5) || w != 0) throw new Unproven($"structure qualifier says {want}, address 0x{ptr:x4} is {t}{f}:{e} word {w}");
        int need = trailIsElement ? e : 0;
        if (tr != need) throw new Unproven($"structure trailing word {tr} (proven: {(trailIsElement ? "the timer element number, " + e : "0")})");
        return new Operand(OperandKind.Address, t, f, e, 0);
    }

    static (char, int, int, int) Resolve(AddressMap amap, int ptr)
    {
        try { return amap.Resolve(ptr); }
        catch (KeyError) { throw new Unproven($"address 0x{ptr:x4} is not in any data file of this image"); }
    }

    /// <summary>Decode one 1400 rung body. Elements null and End true for the END rung; Unknown set (and Elements null) when any part is not proven.</summary>
    public static (List<LadderElement>? Elements, bool End, string? Unknown) DecodeRungBody(ReadOnlySpan<byte> body, AddressMap amap)
    {
        if (body.Length == 2 && U16(body, 0) == OpEnd) return (null, true, null);
        var top = new List<LadderElement>();
        // Open branches: each has its legs; the current list is the last leg of the innermost branch (or the rung).
        var stack = new Stack<List<List<LadderElement>>>();
        List<LadderElement> Cur() => stack.Count == 0 ? top : stack.Peek()[^1];
        int i = 0;
        try
        {
            while (i < body.Length)
            {
                if (i + 2 > body.Length) throw new Unproven("odd byte at the end of the rung");
                ushort op = U16(body, i);
                if (BitMn.TryGetValue(op, out var bm))
                {
                    if (i + 8 > body.Length) throw new Unproven($"{bm} cut short");
                    Cur().Add(new Instruction(bm, new[] { BitOperand(body.Slice(i + 2, 6), amap) }));
                    i += 8; continue;
                }
                if (i + 4 > body.Length) throw new Unproven($"word 0x{op:x4} at byte {i}");
                int len = U16(body, i + 2);
                if (op == OpBst)
                {
                    if (len != BstWord) throw new Unproven($"opcode 0x0008 with second word 0x{len:x4} (BST is 0x0008 0x02D4)");
                    stack.Push(new List<List<LadderElement>> { new() });
                    i += 4; continue;
                }
                if ((op == LegA || op == LegB) && (len == NxbWord || len == BndWord))
                {
                    if (stack.Count == 0) throw new Unproven($"branch token 0x{op:x4} 0x{len:x4} outside a branch");
                    if (Cur().Count == 0) throw new Unproven("empty branch leg");
                    if (len == NxbWord) stack.Peek().Add(new List<LadderElement>());
                    else
                    {
                        var legs = stack.Pop();
                        if (legs.Count < 2) throw new Unproven("branch with one leg");
                        Cur().Add(new Branch(legs));
                    }
                    i += 4; continue;
                }
                string mn = op switch
                {
                    OpMov => "MOV", OpClr => "CLR", OpCtu => "CTU", OpCtd => "CTD", OpRes => "RES", OpJsr => "JSR",
                    _ => CmpMn.TryGetValue(op, out var m) ? m : MathMn.TryGetValue(op, out var mm) ? mm : TonBase.ContainsKey(op) ? "TON" : "",
                };
                if (mn.Length == 0) throw new Unproven($"opcode 0x{op:x4} at byte {i} is not in cap1, cap2 or the station .RSS/.SLC pairs");
                int want = CmpMn.ContainsValue(mn) || mn == "MOV" ? 0x10 : MathMn.ContainsValue(mn) ? 0x16 : 0x0A;
                if (len != want || i + len > body.Length) throw new Unproven($"{mn} with length {len} (proven: {want})");
                var cur = body.Slice(i, len);
                Instruction ins = mn switch
                {
                    "EQU" or "GRT" or "LES" or "GEQ" or "LEQ" => new Instruction(mn, new[] { WordOrImmediate(cur.Slice(4, 6), amap, true), WordOrImmediate(cur.Slice(10, 6), amap, true) }),
                    "MUL" or "DIV" => new Instruction(mn, new[] { WordOrImmediate(cur.Slice(4, 6), amap, true), WordOrImmediate(cur.Slice(10, 6), amap, true), WordOrImmediate(cur.Slice(16, 6), amap, false) }),
                    "MOV" => new Instruction(mn, new[] { WordOrImmediate(cur.Slice(4, 6), amap, true), WordOrImmediate(cur.Slice(10, 6), amap, false) }),
                    "CLR" => new Instruction(mn, new[] { WordOrImmediate(cur.Slice(4, 6), amap, false) }),
                    "CTU" or "CTD" => new Instruction(mn, new[] { Struct(cur.Slice(4, 6), amap, "C", false) }),
                    "RES" => new Instruction(mn, new[] { Struct(cur.Slice(4, 6), amap, "TC", false) }),
                    "JSR" => new Instruction(mn, new[] { JsrTarget(cur.Slice(4, 6)) }),
                    _ => new Instruction("TON", new[] { Struct(cur.Slice(4, 6), amap, "T", true) },
                            new Dictionary<string, string?> { ["time_base"] = TonBase[op] }) { TimeBaseSource = TimeBaseSource.Opcode },
                };
                Cur().Add(ins);
                i += len;
            }
            if (stack.Count != 0) throw new Unproven("branch not closed at the end of the rung");
        }
        catch (Unproven ex) { return (null, false, ex.Message); }
        if (top.Count == 0) return (null, false, "empty rung body");
        return (top, false, null);
    }

    static Operand JsrTarget(ReadOnlySpan<byte> raw)
    {
        if ((raw[0], raw[1]) != QualImm || U16(raw, 2) != 0) throw new Unproven("JSR operand is not the immediate form");
        return Operand.Immediate(U16(raw, 4).ToString(CultureInfo.InvariantCulture));
    }

    public const string PlaceholderNote = "ML1400 upload: Logic could not decode this rung from the proven encodings, so it is shown as a read-only placeholder and kept exactly as read";

    /// <summary>Load one 1400 ladder file. Every rung is kept: decoded, END, or a read-only placeholder with its raw body bytes.</summary>
    public static ProgramFile LoadLadderFile(byte[] blob, int number, AddressMap amap, bool verify = true)
    {
        var rungs = new List<Rung>(); bool hasEnd = false; int k = 0;
        foreach (var (raw, cs) in BinaryCodec.SplitRungs(blob))
        {
            if (raw.Length < 6 || raw[0] != 0 || raw[1] != 0) throw new FormatException($"LAD {number} rung {k}: header is not 00 00 (the ML1400 rung header)");
            var body = raw.AsSpan(6);
            if (verify && BinaryCodec.RungChecksum(body) != cs) throw new FormatException($"LAD {number} rung {k}: checksum mismatch");
            var (els, end, unknown) = DecodeRungBody(body, amap);
            if (end) hasEnd = true;
            else if (els is not null) rungs.Add(new Rung(k, els, storedChecksum: cs));
            else rungs.Add(new Rung(k, Array.Empty<LadderElement>(), storedChecksum: cs)
            {
                RawBody = body.ToArray(),
                NotVerified = PlaceholderNote + " (" + unknown + "). Raw bytes: " + Convert.ToHexString(body).ToLowerInvariant(),
            });
            k++;
        }
        return new ProgramFile(number, null, rungs, hasEnd);
    }

    public static byte[] Zeros(int n) => new byte[n];
}
