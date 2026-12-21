using System.Buffers.Binary;
using System.Text;
using System.Text.RegularExpressions;
using Studio500.Core.Plc;
using Studio500.Ladder;
using Studio500Emulator.MachineSim;

namespace Studio500Emulator;

/// <summary>
/// A MicroLogix 1400 processor image: the files of a read only upload of the bench 1766 (PlcImageBackup folder,
/// file00_type03_sys.bin and so on), keyed by (file number, PCCC file type). Emulator 1.4.0.
/// Decode1400 turns the ladder files into the Studio500.Ladder model so the scan engine can run them. It reads only the
/// encodings that BinaryCodec1400 writes and that the 2 Dec 2026 RSLogix captures (cap1, cap2) proved; any other opcode
/// stops the decode, and the emulator then serves the image bytes but does not run the ladder (never a guess).
/// </summary>
public sealed class Image1400
{
    public Dictionary<(int File, int Type), byte[]> Files { get; } = new();
    public string Source { get; init; } = "";

    static readonly Regex NameRx = new(@"^file(\d\d)_type([0-9A-Fa-f]{2})_", RegexOptions.Compiled);

    public static Image1400 LoadFolder(string dir)
    {
        var img = new Image1400 { Source = dir };
        foreach (var path in Directory.GetFiles(dir, "file*_type*.bin").OrderBy(p => p, StringComparer.Ordinal))
        {
            var m = NameRx.Match(Path.GetFileName(path));
            if (!m.Success) continue;
            var b = File.ReadAllBytes(path);
            if (b.Length == 0) continue; // size 0 directory entries carry no data
            img.Files[(int.Parse(m.Groups[1].Value), Convert.ToInt32(m.Groups[2].Value, 16))] = b;
        }
        if (!img.Files.TryGetValue((0, 0x03), out var sys0) || !Sys0Directory.Is1400(sys0))
            throw new InvalidDataException($"{dir} is not a MicroLogix 1400 upload folder (file00_type03_sys.bin with a type 0x03 directory is missing).");
        return img;
    }

    public static bool LooksLike1400Folder(string path)
    {
        if (!Directory.Exists(path)) return false;
        var f = Directory.GetFiles(path, "file00_type03_*.bin");
        return f.Length > 0;
    }

    public byte[] Sys0 => Files[(0, 0x03)];

    /// <summary>The program name stored at the start of SYS 0 ("UNTITLED" on the bench).</summary>
    public static string ProgramName(byte[] sys0)
    {
        int z = Array.IndexOf(sys0, (byte)0, 0, Math.Min(18, sys0.Length)); if (z < 0) z = Math.Min(18, sys0.Length);
        var n = Encoding.ASCII.GetString(sys0, 0, z).Trim();
        return n.Length > 0 ? n : "(unnamed)";
    }

    /// <summary>The 06 03 "program ID" word: SYS 0 at +0x34 (0x7091 as-found, 0xC910 CAP1, 0x8595 CAP2 on the bench).</summary>
    public static ushort ProgramIdWord(byte[] sys0) => sys0.Length >= 0x36 ? BinaryPrimitives.ReadUInt16LittleEndian(sys0.AsSpan(0x34)) : (ushort)0;

    // ---- decode ----

    static readonly Dictionary<ushort, string> Mnemonics = BuildMnemonics();
    static Dictionary<ushort, string> BuildMnemonics()
    {
        var d = new Dictionary<ushort, string>();
        foreach (var kv in BinaryCodec1400.Opcodes) if (kv.Key != "TON") d[kv.Value] = kv.Key;
        return d;
    }
    static readonly Dictionary<ushort, string> TonOps = new()
    {
        [BinaryCodec1400.OpTon001] = "0.01", [BinaryCodec1400.OpTon10] = "1.0", [BinaryCodec1400.OpTon0001] = "0.001",
    };
    static readonly Dictionary<(byte, byte), (string Role, char Type)> QualReverse =
        BinaryCodec1400.Qualifiers.ToDictionary(kv => (kv.Value.Item1, kv.Value.Item2), kv => (kv.Key.Role, kv.Key.Type));

    public sealed record DecodeResult(LadderProgram? Program, string? Problem, int Rungs, int Files);

    /// <summary>Decode every type 0x22 ladder file. Program is null and Problem says why when an opcode or operand is not one of the proven encodings.</summary>
    public DecodeResult Decode()
    {
        try
        {
            var entries = BinaryCodec.ParseDirectory(Sys0);
            var amap = new AddressMap(entries);
            var files = new List<ProgramFile>(); int rungs = 0;
            foreach (var e in entries.Where(x => x.Type == 0x22 && x.Size > 0 && x.File >= 0).OrderBy(x => x.File))
            {
                if (!Files.TryGetValue((e.File, 0x22), out var blob)) throw new InvalidDataException($"ladder file {e.File} is in SYS 0 but not in the image");
                var rl = new List<Rung>(); bool end = false; int k = 0;
                foreach (var (raw, cs) in BinaryCodec.SplitRungs(blob))
                {
                    var body = raw.AsSpan(6);
                    if (BinaryCodec.RungChecksum(body) != cs) throw new InvalidDataException($"LAD {e.File} rung {k}: checksum mismatch");
                    var els = DecodeBody(body, amap);
                    if (els is null) end = true; else { rl.Add(new Rung(k, els, storedChecksum: cs)); rungs++; }
                    k++;
                }
                files.Add(new ProgramFile(e.File, null, rl, end));
            }
            var data = new Dictionary<string, DataFile>();
            foreach (var e in entries.Where(x => BinaryCodec.TypeLetter.ContainsKey(x.Type) && x.Size > 0))
            {
                if (!Files.TryGetValue((e.File, e.Type), out var b)) continue;
                var t = BinaryCodec.TypeLetter[e.Type];
                var words = new int[b.Length / 2];
                for (int i = 0; i < words.Length; i++) words[i] = BinaryPrimitives.ReadUInt16LittleEndian(b.AsSpan(2 * i));
                data[$"{t}{e.File}"] = new DataFile(t, e.File, words);
            }
            var prog = new LadderProgram(ProgramName(Sys0), "ML1400", files, data)
            {
                Source = Source, SourceKind = ProgramSourceKind.BinaryUpload, Directory = entries, AddressMap = amap,
            };
            return new DecodeResult(prog, null, rungs, files.Count);
        }
        catch (Exception ex) when (ex is NotObservedException or InvalidDataException or FormatException or KeyError or KeyNotFoundException or IndexOutOfRangeException or ArgumentException)
        {
            return new DecodeResult(null, ex.Message, 0, 0);
        }
    }

    static List<LadderElement>? DecodeBody(ReadOnlySpan<byte> body, AddressMap amap)
    {
        var list = new List<LadderElement>();
        int i = 0;
        while (i < body.Length)
        {
            if (i + 2 > body.Length) throw new InvalidDataException("rung body ends inside an opcode");
            ushort op = BinaryPrimitives.ReadUInt16LittleEndian(body[i..]);
            if (op == BinaryCodec1400.OpEnd)
            {
                if (list.Count != 0 || i + 2 != body.Length) throw new NotObservedException("END with other elements in the rung");
                return null;
            }
            string? tb = null; string mn;
            if (TonOps.TryGetValue(op, out tb)) mn = "TON";
            else if (!Mnemonics.TryGetValue(op, out mn!)) throw new NotObservedException($"1400 opcode 0x{op:X4} is not one of the proven encodings (cap1, cap2)");
            int len, first;
            if (BinaryCodec1400.BitOps.Contains(mn)) { len = 8; first = i + 2; }
            else
            {
                if (i + 4 > body.Length) throw new InvalidDataException("rung body ends inside an instruction length");
                len = BinaryPrimitives.ReadUInt16LittleEndian(body[(i + 2)..]); first = i + 4;
                if (len < 4 || (len - 4) % 6 != 0) throw new NotObservedException($"{mn} length {len}");
            }
            if (i + len > body.Length) throw new InvalidDataException($"{mn} runs past the rung body");
            var ops = new List<Operand>();
            for (int p = first; p + 6 <= i + len; p += 6) ops.Add(DecodeOperand(body.Slice(p, 6), mn, amap, tb));
            Dictionary<string, string?>? prm = tb is null ? null : new Dictionary<string, string?> { ["time_base"] = tb };
            list.Add(new Instruction(mn, ops, prm) { TimeBaseSource = tb is null ? TimeBaseSource.None : TimeBaseSource.Opcode });
            i += len;
        }
        if (list.Count == 0) throw new InvalidDataException("rung without an END or instructions");
        return list;
    }

    static Operand DecodeOperand(ReadOnlySpan<byte> raw, string mnemonic, AddressMap amap, string? tonBase)
    {
        var q = (raw[0], raw[1]);
        int ptr = BinaryPrimitives.ReadUInt16LittleEndian(raw[2..]), w = BinaryPrimitives.ReadUInt16LittleEndian(raw[4..]);
        if (q == BinaryCodec1400.QualImm)
        {
            if (ptr != 0) throw new NotObservedException($"immediate with pointer 0x{ptr:X4}");
            return Operand.Immediate(FileTypes.S16(w).ToString(System.Globalization.CultureInfo.InvariantCulture));
        }
        if (!QualReverse.TryGetValue(q, out var rt)) throw new NotObservedException($"operand qualifier {q.Item1:X2} {q.Item2:X2} is not a proven 1400 encoding");
        var (t, fnum, elem, word) = amap.Resolve(ptr);
        if (t != rt.Type) throw new NotObservedException($"qualifier says {rt.Type}, pointer 0x{ptr:X4} is in {t}");
        switch (rt.Role)
        {
            case "bit": return new Operand(OperandKind.Address, t, fnum, elem, word, w);
            case "word":
                if (w != 0) throw new NotObservedException("word operand with a non-zero trailing word");
                return new Operand(OperandKind.Address, t, fnum, elem, word);
            default:
                if (word != 0) throw new NotObservedException("structure operand not at a structure boundary");
                if (mnemonic == "TON")
                {
                    if (w != BinaryCodec1400.TonTrail(elem)) throw new NotObservedException($"TON trailing word {w} does not match its timer element");
                }
                else if (w != 0) throw new NotObservedException($"{mnemonic} structure operand with trailing word {w}");
                return new Operand(OperandKind.Address, t, fnum, elem, 0);
        }
    }
}
