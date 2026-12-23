// Copyright (c) Bartlow Enterprises. All rights reserved.
// MicroLogix 1100 processor image codec: SYS 0 directory, ladder (type 0x22) files, data files.
// Port of ladder-viewer/bin_codec.py. OFFLINE ONLY: nothing here opens a socket or sends PCCC.
// Encodings come from the team's decode (bench/captures/pccc-decode.md) and the BENCH_R0 blobs.
// Rung checksum: CRC-16/ARC (poly 0x8005 reflected = 0xA001, init 0, xorout 0) over the rung body,
// each 16-bit word fed high byte first; stored little-endian (verified on 46/46 rungs plus 0x2F89).
// Anything never seen in a capture raises NotObservedException rather than guessing.
using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using Studio500.Core.Plc;

namespace Studio500.Ladder;

public sealed class NotObservedException(string message) : Exception(message);

public sealed record DirectoryEntry(int Section, int File, int Type, int Size, int Addr, int Lead, string Tail);

public sealed class AddressMap
{
    public const int TypeSt = 0x8D;
    public IReadOnlyList<DirectoryEntry> DataEntries { get; }
    public IReadOnlyList<DirectoryEntry> StEntries { get; }
    public AddressMap(IEnumerable<DirectoryEntry> entries)
    {
        var list = entries as IReadOnlyCollection<DirectoryEntry> ?? entries.ToList();
        DataEntries = list.Where(e => BinaryCodec.TypeLetter.ContainsKey(e.Type) && e.Size > 0).ToList();
        StEntries = list.Where(e => e.Type == TypeSt && e.Size > 0).ToList();
    }

    public (int File, int Element, int Word) ResolveSt(int ptr)
    {
        foreach (var e in StEntries)
        {
            if (e.Addr <= ptr && ptr < e.Addr + e.Size)
            {
                if (((ptr - e.Addr) & 1) != 0) throw new KeyError($"ST pointer 0x{ptr:x4} is odd");
                int wo = (ptr - e.Addr) / 2;
                return (e.File, wo / 42, wo % 42);
            }
        }
        throw new KeyError($"pointer 0x{ptr:x4} not in any ST file");
    }

    public int PointerSt(int fnum, int elem, int word = 0)
    {
        if (elem < 0 || word < 0 || word >= 42) throw new KeyError($"ST{fnum}:{elem}.{word} out of range");
        foreach (var e in StEntries)
        {
            if (e.File == fnum)
            {
                int wo = elem * 42 + word;
                if (2 * wo >= e.Size) throw new KeyError($"ST{fnum} element {elem} word {word} is beyond the file size in this image ({e.Size} bytes)");
                return e.Addr + 2 * wo;
            }
        }
        throw new KeyError($"no data file ST{fnum} in this image");
    }

    public (char Type, int File, int Element, int Word) Resolve(int ptr)
    {
        foreach (var e in DataEntries)
        {
            if (e.Addr <= ptr && ptr < e.Addr + e.Size)
            {
                char t = BinaryCodec.TypeLetter[e.Type]; int wo = (ptr - e.Addr) / 2;
                if (t is 'O' or 'I') return (t, e.File, 0, wo);     // only slot 0 present (embedded I/O)
                int n = FileTypes.WordsPerElement[t];
                return (t, e.File, wo / n, wo % n);
            }
        }
        throw new KeyError($"pointer 0x{ptr:x4} not in any data file");
    }

    public int Pointer(char t, int fnum, int elem, int word)
    {
        foreach (var e in DataEntries)
        {
            if (BinaryCodec.TypeLetter[e.Type] == t && e.File == fnum)
            {
                if (t is 'O' or 'I' && elem != 0) throw new NotObservedException("I/O slot other than 0");
                int wo = t is 'O' or 'I' ? word : elem * FileTypes.WordsPerElement[t] + word;
                // Bounds check added in the C# port (the Python codec did not check): an element the
                // image's data file does not have would point into the next file.
                if (2 * wo >= e.Size) throw new KeyError($"{t}{fnum} element {elem} word {word} is beyond the file size in this image ({e.Size} bytes)");
                return e.Addr + 2 * wo;
            }
        }
        throw new KeyError($"no data file {t}{fnum} in this image");
    }
}

public static class BinaryCodec
{
    // ---------------- checksum ----------------
    public static int Crc16Arc(ReadOnlySpan<byte> data)
    {
        int crc = 0;
        foreach (var b in data)
        {
            crc ^= b;
            for (int k = 0; k < 8; k++) crc = (crc & 1) != 0 ? (crc >> 1) ^ 0xA001 : crc >> 1;
        }
        return crc;
    }

    public static int RungChecksum(ReadOnlySpan<byte> body)
    {
        if (body.Length % 2 != 0) throw new ArgumentException("odd rung body length");
        var sw = new byte[body.Length];
        for (int i = 0; i < body.Length; i += 2) { sw[i] = body[i + 1]; sw[i + 1] = body[i]; }
        return Crc16Arc(sw);
    }

    // ---------------- tables (observed in BENCH_R0 only) ----------------
    /// <summary>Opcode to (mnemonic, operand count). Instruction length byte = 2 + 6 * count.</summary>
    public static readonly IReadOnlyDictionary<byte, (string Mnemonic, int Count)> Opcodes = new Dictionary<byte, (string, int)>
    {
        [0x15] = ("JSR", 1), [0x39] = ("XIC", 1), [0x3A] = ("XIO", 1), [0x2F] = ("OTE", 1), [0x31] = ("OTU", 1),
        [0xAB] = ("ONS", 1), [0x0F] = ("TON", 1), [0x11] = ("CTU", 1), [0x13] = ("RES", 1),
        [0x1C] = ("MOV", 2), [0x36] = ("LES", 2), [0x27] = ("ADD", 3),
        // TON carries its time base in the opcode byte (BENCH_R0 r2 compiled image, 2026-11-23):
        [0xA7] = ("TON", 1), [0x56] = ("TON", 1),
    };

    /// <summary>
    /// TON opcode to time base (BENCH_R0_ONLINETEST_r2.RSS compiled image, verified by 2026-11-23):
    /// 0x0F = 0.01 s, 0xA7 = 0.001 s, 0x56 = 1.0 s. The 96 04 struct qualifier is the same for all three.
    /// TOF and RTO opcodes have not been observed: they are not decoded or encoded.
    /// </summary>
    public static readonly IReadOnlyDictionary<byte, string> TonTimeBaseByOpcode = new Dictionary<byte, string>
    { [0x0F] = "0.01", [0xA7] = "0.001", [0x56] = "1.0" };

    /// <summary>TON opcode for a time base given in seconds (0.01, 0.001, 1.0); null when the base is not one of those.</summary>
    public static byte? TonOpcodeFor(string? timeBase)
    {
        var s = FileTypes.TimeBaseSeconds(timeBase);
        if (s is null) return null;
        foreach (var kv in TonTimeBaseByOpcode) if (FileTypes.TimeBaseSeconds(kv.Value) == s) return kv.Key;
        return null;
    }

    /// <summary>Default opcode per mnemonic (first observed). TON here is 0x0F; encoding picks the TON opcode from the time base.</summary>
    public static readonly IReadOnlyDictionary<string, byte> MnemonicToOpcode = Opcodes.GroupBy(kv => kv.Value.Mnemonic)
        .ToDictionary(g => g.Key, g => g.First().Key);

    /// <summary>Message used when a TOF or RTO is met where a processor opcode is needed.</summary>
    public const string TofRtoUnsupported = "TOF and RTO processor opcodes have not been observed in any capture; binary encode/decode of them is unsupported";
    public const byte TokEnd = 0x0C, TokBst = 0x02, TokNxb = 0x04, TokBnd = 0x03, TokB5 = 0xB5, TokB4 = 0xB4;

    /// <summary>PCCC data table type byte to file letter (pccc-decode.md "Data-table files").</summary>
    public static readonly IReadOnlyDictionary<int, char> TypeLetter = new Dictionary<int, char>
    { [0x82] = 'O', [0x83] = 'I', [0x84] = 'S', [0x85] = 'B', [0x86] = 'T', [0x87] = 'C', [0x88] = 'R', [0x89] = 'N', [0x8A] = 'F' };

    /// <summary>Operand qualifier observed per (role, file letter).</summary>
    public static readonly IReadOnlyDictionary<(string Role, char Type), (byte, byte)> Qualifiers = new Dictionary<(string, char), (byte, byte)>
    {
        [("bit", 'B')] = (0x01, 0x03), [("bit", 'O')] = (0x00, 0x00), [("bit", 'S')] = (0x09, 0x02),
        [("bit", 'T')] = (0x0a, 0x04), [("bit", 'C')] = (0x0a, 0x05),
        [("word", 'N')] = (0x81, 0x07), [("word", 'B')] = (0x81, 0x03), [("word", 'I')] = (0x80, 0x01),
        [("word", 'T')] = (0x82, 0x04),
        [("struct", 'T')] = (0x96, 0x04), [("struct", 'C')] = (0x96, 0x05),
    };
    public static readonly (byte, byte) QualImm = (0x93, 0x29);
    static readonly Dictionary<(byte, byte), (string Role, char Type)> QualLookup = Qualifiers.ToDictionary(kv => kv.Value, kv => kv.Key);
    /// <summary>Instructions whose single operand names a whole T/C element.</summary>
    public static readonly HashSet<string> StructOps = new() { "TON", "CTU", "RES" };

    // ---------------- SYS 0 directory ----------------
    public const int Sys0Base = 0x4E00;
    public static List<DirectoryEntry> ParseDirectory(byte[] sys0)
    {
        // 1400: live SYS 0 type 0x03, entries at +0x66 (2 Dec 2026 run-1). The 1100 section-count
        // table at +0x2C / +0x3C does not apply to that layout.
        if (Sys0Directory.Is1400(sys0))
        {
            return Sys0Directory.Parse1400(sys0)
                .Select(e => new DirectoryEntry(0, e.File, e.Type, e.Size, e.Addr, e.Lead, e.Tail))
                .ToList();
        }
        var o = new List<DirectoryEntry>();
        for (int sec = 0; sec < 8; sec++)
        {
            int n = BinaryPrimitives.ReadUInt16LittleEndian(sys0.AsSpan(0x2C + 2 * sec));
            long p = BinaryPrimitives.ReadUInt32LittleEndian(sys0.AsSpan(0x3C + 4 * sec));
            if (n == 0) continue;
            int off = (int)(p - Sys0Base);
            for (int i = 0; i < n; i++)
            {
                var e = sys0.AsSpan(off + 10 * i, 10);
                o.Add(new DirectoryEntry(sec, i, e[1], BinaryPrimitives.ReadUInt16LittleEndian(e[2..]),
                    BinaryPrimitives.ReadUInt16LittleEndian(e[4..]), e[0], Convert.ToHexString(e[6..10]).ToLowerInvariant()));
            }
        }
        return o;
    }

    // ---------------- decode ----------------
    static Operand DecodeOperand(ReadOnlySpan<byte> raw, AddressMap amap)
    {
        var qual = (raw[0], raw[1]);
        int ptr = BinaryPrimitives.ReadUInt16LittleEndian(raw[2..]), w = BinaryPrimitives.ReadUInt16LittleEndian(raw[4..]);
        if (qual == QualImm)
        {
            if (ptr != 0) throw new NotObservedException($"immediate with pointer 0x{ptr:x}");
            return Operand.Immediate(FileTypes.S16(w).ToString(CultureInfo.InvariantCulture));
        }
        if (!QualLookup.TryGetValue(qual, out var rl)) throw new NotObservedException($"qualifier {qual.Item1:x2}{qual.Item2:x2}");
        var (t, fnum, elem, word) = amap.Resolve(ptr);
        if (t != rl.Type) throw new NotObservedException($"qualifier says {rl.Type}, pointer is in {t}");
        return rl.Role switch
        {
            "bit" => new Operand(OperandKind.Address, t, fnum, elem, word, w),
            "word" => w != 0 ? throw new NotObservedException("word operand with non-zero trailing word")
                             : new Operand(OperandKind.Address, t, fnum, elem, word),
            // struct: trailing word equals the element number in all 4 samples (inferred)
            _ => w != elem || word != 0 ? throw new NotObservedException($"struct operand trailing {w} elem {elem}")
                                        : new Operand(OperandKind.Address, t, fnum, elem, 0),
        };
    }

    /// <summary>Decode a rung body. Returns null for the END rung.</summary>
    public static List<LadderElement>? DecodeRungBody(ReadOnlySpan<byte> body, AddressMap amap)
    {
        int i = 0; var root = new List<LadderElement>();
        var stack = new Stack<List<LadderElement>>(); stack.Push(root);
        var legs = new Stack<List<List<LadderElement>>>();
        bool end = false;
        while (i < body.Length)
        {
            byte op = body[i], ln = body[i + 1];
            if (ln == 2)
            {
                switch (op)
                {
                    case TokBst:
                        if (i + 2 >= body.Length || body[i + 2] != TokB5) throw new NotObservedException("BST not followed by B5");
                        var l0 = new List<LadderElement>(); legs.Push(new List<List<LadderElement>> { l0 }); stack.Push(l0);
                        i += 4; continue;
                    case TokB4: i += 2; continue;                       // end-of-leg marker (inferred)
                    case TokNxb:
                        stack.Pop(); var nl = new List<LadderElement>(); legs.Peek().Add(nl); stack.Push(nl); i += 2; continue;
                    case TokBnd:
                        stack.Pop(); stack.Peek().Add(new Branch(legs.Pop())); i += 2; continue;
                    case TokEnd: end = true; i += 2; continue;
                    default: throw new NotObservedException($"2-byte token 0x{op:x2}");
                }
            }
            if (!Opcodes.TryGetValue(op, out var oc))
                throw new NotObservedException($"opcode 0x{op:x2} (not observed; this may be a TOF or RTO: {TofRtoUnsupported})");
            if (ln != 2 + 6 * oc.Count) throw new NotObservedException($"{oc.Mnemonic} length {ln}");
            var ops = new List<Operand>();
            for (int k = 0; k < oc.Count; k++) ops.Add(DecodeOperand(body.Slice(i + 2 + 6 * k, 6), amap));
            Dictionary<string, string?>? prm = null; var src = TimeBaseSource.None;
            if (InstructionTable.Get(oc.Mnemonic).IsTimer)
            {
                // Only TON opcodes reach here (TOF/RTO have no table entry). The time base comes from the opcode.
                if (!TonTimeBaseByOpcode.TryGetValue(op, out var tb)) throw new NotObservedException($"timer opcode 0x{op:x2} without a known time base");
                prm = new Dictionary<string, string?> { ["time_base"] = tb }; src = TimeBaseSource.Opcode;
            }
            stack.Peek().Add(new Instruction(oc.Mnemonic, ops, prm) { Opcode = op, TimeBaseSource = src });
            i += ln;
        }
        if (end) { if (root.Count != 0) throw new NotObservedException("END token with other elements"); return null; }
        return root;
    }

    public static List<(byte[] Raw, int Checksum)> SplitRungs(byte[] blob)
    {
        int i = 0; var o = new List<(byte[], int)>();
        while (i < blob.Length)
        {
            // Rung header byte 1: 0x06 on the MicroLogix 1100 uploads (BENCH_R0); 0x00 on MicroLogix 1400
            // (live upload of the bench PLC, 2 Dec 2026, 137 of 137 rungs, CRC-16/ARC matches). Any other value is refused.
            if (i + 6 > blob.Length || blob[i] != 0x00 || blob[i + 1] is not (0x06 or 0x00)) throw new FormatException($"bad rung header at {i}");
            int cs = BinaryPrimitives.ReadUInt16LittleEndian(blob.AsSpan(i + 2)), len = BinaryPrimitives.ReadUInt16LittleEndian(blob.AsSpan(i + 4));
            o.Add((blob.AsSpan(i, len).ToArray(), cs)); i += len;
        }
        return o;
    }

    public static ProgramFile LoadLadderFile(byte[] blob, int number, AddressMap amap, bool verify = true)
    {
        var rungs = new List<Rung>(); bool hasEnd = false; int k = 0;
        foreach (var (raw, cs) in SplitRungs(blob))
        {
            var body = raw.AsSpan(6);
            if (verify && RungChecksum(body) != cs) throw new FormatException($"LAD {number} rung {k}: checksum mismatch");
            var els = DecodeRungBody(body, amap);
            if (els is null) hasEnd = true;
            else rungs.Add(new Rung(k, els, storedChecksum: cs));
            k++;
        }
        return new ProgramFile(number, null, rungs, hasEnd);
    }

    /// <summary>Load a PcccUpload output folder (file00_type02_sys.bin, fileNN_type22_*.bin, data files).</summary>
    public static LadderProgram LoadImage(string dir, Documentation? docs = null)
    {
        var names = Directory.GetFiles(dir).Select(Path.GetFileName).Where(n => n is not null).Cast<string>().ToList();
        byte[] Rd(string n) => File.ReadAllBytes(Path.Combine(dir, n));
        var sysName = names.FirstOrDefault(n => n.StartsWith("file00_type03", StringComparison.OrdinalIgnoreCase))
                      ?? names.FirstOrDefault(n => n.StartsWith("file00_type02", StringComparison.OrdinalIgnoreCase))
                      ?? throw new FileNotFoundException("file00_type03_sys.bin or file00_type02_sys.bin not found in " + dir);
        var sys0 = Rd(sysName);
        var entries = ParseDirectory(sys0);
        var amap = new AddressMap(entries);
        bool ml1400 = Sys0Directory.Is1400(sys0);
        var files = new List<ProgramFile>(); var data = new Dictionary<string, DataFile>();
        foreach (var e in entries)
        {
            if (e.Type == 0x22 && e.Size > 0)
            {
                if (e.File < 0) continue;
                var fn = names.FirstOrDefault(n => n.StartsWith($"file{e.File:00}_type22", StringComparison.OrdinalIgnoreCase))
                         ?? throw new FileNotFoundException($"ladder file {e.File} listed in SYS 0 but not in the folder");
                files.Add(ml1400 ? BinaryCodec1400.LoadLadderFile(Rd(fn), e.File, amap) : LoadLadderFile(Rd(fn), e.File, amap));
            }
            if (TypeLetter.TryGetValue(e.Type, out var t) && e.Size > 0)
            {
                var fn = names.FirstOrDefault(n => n.StartsWith($"file{e.File:00}_type{e.Type:x2}", StringComparison.OrdinalIgnoreCase));
                if (fn is null) continue;
                var b = Rd(fn);
                var words = new int[b.Length / 2];
                for (int k = 0; k < words.Length; k++) words[k] = BinaryPrimitives.ReadUInt16LittleEndian(b.AsSpan(2 * k));
                data[$"{t}{e.File}"] = new DataFile(t, e.File, words);
            }
        }
        int z = Array.IndexOf(sys0, (byte)0, 0, 18); if (z < 0) z = 18;
        var name = Encoding.ASCII.GetString(sys0, 0, z).Trim();
        var p = new LadderProgram(name.Length > 0 ? name : null, null, files, data)
        {
            Source = dir, SourceKind = ProgramSourceKind.BinaryUpload, Directory = entries, AddressMap = amap,
        };
        if (ml1400)
        {
            int ph = files.Sum(f => f.Rungs.Count(r => r.RawBody is not null));
            p.Notes.Add("ML1400 upload (SYS 0 type 0x03): rungs decoded with the cap1/cap2 encodings only (BinaryCodec1400); TON time base from the opcode (0x003C = 0.01 s, 0x0158 = 1.0 s, 0x029C = 0.001 s)");
            if (ph > 0) p.Notes.Add(ph + " rung(s) are read-only placeholders (an opcode or operand form not in cap1 or cap2), kept with their raw bytes");
        }
        else
        {
            p.Notes.Add("processor type not decoded from the image (SYS 0 bytes 0x12..0x15 = 3D 00 38 05 are unassigned)");
            p.Notes.Add("TON time base taken from the opcode (0x0F = 0.01 s, 0xA7 = 0.001 s, 0x56 = 1.0 s); TOF/RTO opcodes unknown");
        }
        p.UploadSourceFolder = dir;
        p.Facts = UploadFacts.Read(dir, entries, sys0, name);
        p.ChannelConfig = ChannelConfigImage.TryFromUploadFolder(dir, InstructionSets.ProcessorOf(p) ?? "ML1100");
        if (docs is not null) { p.Docs = docs; p.ApplyDocs(); }
        return p;
    }

    // ---------------- encode ----------------
    static byte[] EncodeOperand(Operand o, string mn, AddressMap amap)
    {
        var b = new byte[6];
        if (o.Kind == OperandKind.Immediate)
        {
            if (!int.TryParse(o.Value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var v) || v < -32768 || v > 65535)
                throw new NotObservedException($"immediate {o.Value} outside 16 bits");
            b[0] = QualImm.Item1; b[1] = QualImm.Item2;
            BinaryPrimitives.WriteUInt16LittleEndian(b.AsSpan(4), (ushort)(v & 0xFFFF));
            return b;
        }
        if (o.Kind != OperandKind.Address) throw new NotObservedException($"operand kind {o.Kind} ({o.Value})");
        if (o.IsIndirect || o.HashPrefix || o.BitOnly)
            throw new NotObservedException($"indirect/indexed address {o.Text()}: no observed processor encoding, binary export refuses it");
        string role = StructOps.Contains(mn) ? "struct" : (o.IsBit ? "bit" : "word");
        if (!Qualifiers.TryGetValue((role, o.FileType), out var q)) throw new NotObservedException($"qualifier for {role} operand in {o.FileType} file");
        int ptr = amap.Pointer(o.FileType, o.FileNumber, o.Element, o.Word);
        int trail = role == "bit" ? o.Bit!.Value : (role == "struct" ? o.Element : 0);
        b[0] = q.Item1; b[1] = q.Item2;
        BinaryPrimitives.WriteUInt16LittleEndian(b.AsSpan(2), (ushort)ptr);
        BinaryPrimitives.WriteUInt16LittleEndian(b.AsSpan(4), (ushort)trail);
        return b;
    }

    public static byte[] EncodeElements(IEnumerable<LadderElement> els, AddressMap amap)
    {
        var o = new List<byte>();
        foreach (var e in els)
        {
            if (e is Branch br)
            {
                if (br.Legs.Count != 2) throw new NotObservedException("branch with other than 2 legs");
                if (br.Legs.Any(l => l.Count == 0)) throw new NotObservedException(EmptyLegUnsupported);
                o.AddRange(new byte[] { TokBst, 2, TokB5, 2 });
                for (int k = 0; k < br.Legs.Count; k++)
                {
                    if (k > 0) o.AddRange(new byte[] { TokNxb, 2 });
                    o.AddRange(EncodeElements(br.Legs[k], amap)); o.AddRange(new byte[] { TokB4, 2 });
                }
                o.AddRange(new byte[] { TokBnd, 2 }); continue;
            }
            var ins = (Instruction)e;
            byte opc;
            if (ins.Mnemonic is "TOF" or "RTO") throw new NotObservedException($"{ins.Mnemonic}: {TofRtoUnsupported}");
            if (ins.Mnemonic == "TON")
            {
                // Opcode from the time base; never guess a base that is missing.
                if (ins.TimeBase is null) throw new NotObservedException("TON time base unknown; set it before writing a binary image");
                opc = TonOpcodeFor(ins.TimeBase) ?? throw new NotObservedException($"TON time base {ins.TimeBase} has no observed opcode");
            }
            else if (!MnemonicToOpcode.TryGetValue(ins.Mnemonic, out opc)) throw new NotObservedException($"no observed opcode for {ins.Mnemonic}");
            var ops = ins.Operands.SelectMany(x => EncodeOperand(x, ins.Mnemonic, amap)).ToArray();
            o.Add(opc); o.Add((byte)(2 + ops.Length)); o.AddRange(ops);
        }
        return o.ToArray();
    }

    static byte[] Frame(byte[] body)
    {
        var r = new byte[6 + body.Length];
        r[0] = 0x00; r[1] = 0x06;
        BinaryPrimitives.WriteUInt16LittleEndian(r.AsSpan(2), (ushort)RungChecksum(body));
        BinaryPrimitives.WriteUInt16LittleEndian(r.AsSpan(4), (ushort)r.Length);
        body.CopyTo(r, 6);
        return r;
    }

    /// <summary>Refusal text for an empty rung: no capture shows how the processor stores one.</summary>
    public const string EmptyRungUnsupported = "empty rung: no observed processor encoding for a rung with no instructions; add instructions or delete the rung";
    /// <summary>Refusal text for a branch leg with no instructions.</summary>
    public const string EmptyLegUnsupported = "empty branch leg: no observed processor encoding; add an instruction to the leg or delete the leg";

    public static byte[] EncodeRung(IEnumerable<LadderElement> els, AddressMap amap)
    {
        var list = els as IReadOnlyCollection<LadderElement> ?? els.ToList();
        if (list.Count == 0) throw new NotObservedException(EmptyRungUnsupported);
        return Frame(EncodeElements(list, amap));
    }
    public static byte[] EncodeEndRung() => Frame(new byte[] { TokEnd, 2 });

    public static byte[] EncodeLadderFile(ProgramFile pf, AddressMap amap)
    {
        var o = new List<byte>();
        foreach (var r in pf.Rungs) o.AddRange(EncodeRung(r.Elements, amap));
        o.AddRange(EncodeEndRung());
        return o.ToArray();
    }
}
