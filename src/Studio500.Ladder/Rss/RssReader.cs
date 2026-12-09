// Copyright (c) Bartlow Enterprises. All rights reserved.
// RSLogix 500 .RSS project reader, read-only. Scope: program files, ladder rungs, rung
// titles and comments, address symbols and address descriptions. Step 1 of 5 Dec 2026 (complete read): RssSlc adds the
// processor, I/O configuration, data table values, forces, function files and data file names, and builds the .SLC and
// .EAS text RSLogix exports for the same project. Writing .RSS is NOT in scope (step 2, later).
// Compare (compare-gaps-20261205, second round) also reads the processor name, the I/O slots and the force table
// through RssFacts (RssProject.Facts), only where proven against real files.
//
// What is known and where it comes from (all measured on our own files; feasibility report
// lab/weekend-20261205/rss-feasibility.md, prototype rss-evidence/*.py):
// - Container: compound file (CompoundFile). Each section is a storage with one ObjectData stream.
// - ObjectData: 16-byte header u32 kind (0 raw, 2 zlib), u32 header length 16, u32 stored length, u32 unpacked length.
// - Payload: MFC CArchive objects. PROGRAM FILES = CProgHolder, CLadFile, CRung, CBranch, CBranchLeg, CIns.
//   CIns = u16 operand count, operand CStrings, u16 flag, u8 opcode, 5 bytes, then (flag 1) u16 length + token bytes.
//   Structure markers are CIns with opcode 0 (rung start), 1 (rung end), 2/3 (branch start/end), 4/5 (leg start/end).
//   Each CRung is followed by 12 bytes; bytes 8..11 are the id of its rung documentation record in MEM DATABASE.
// - Opcodes: only the ones matched by name against RSLogix's own .SLC exports of the eight station programs are
//   decoded (Opcodes below). Anything else is "not verified" and its rung is shown as text, never guessed.
// - MEM DATABASE rung records: u32 id, CString description, CString title, CString key. Key RUNGffffff-rrrrrr = attached
//   to the rung; key = an address (T0004:010) = attached to that output ("ATTACHED TO:OUTPUT" in the .SLC).
// - MEM DATABASE address records: CString address (normalized, e.g. B0003:000/03), CString symbol, 5 CString
//   description lines. Found by a pattern scan (the record index is not decoded); every record found was checked
//   against RSLogix's .EAS export of the eight stations.
// Nothing here writes a file (RssWriter writes new .RSS files from these structures).
using System.Globalization;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace Studio500.Ladder.Rss;

/// <summary>One instruction as stored in PROGRAM FILES.</summary>
public sealed record RssIns(byte Opcode, IReadOnlyList<string> Operands, int Flag, byte[] Token);

/// <summary>A CIns, CBranch (Legs) or CBranchLeg (Items) node of a rung.</summary>
public sealed record RssNode(char Kind, RssIns? Ins, IReadOnlyList<RssNode> Children);

/// <summary>One decoded rung: SLC-style tokens when every part is verified, plus the reasons it is not verified.</summary>
public sealed class RssRung
{
    public int File { get; init; }
    public int Index { get; init; }
    public RssNode Root { get; init; } = null!;
    public byte[] Trailer { get; init; } = Array.Empty<byte>();
    public uint DocId => Trailer.Length >= 12 ? BitConverter.ToUInt32(Trailer, 8) : 0;
    /// <summary>Offset of the 12 trailer bytes in the unpacked PROGRAM FILES section (RssWriter patches the doc id).</summary>
    public int TrailerOffset { get; init; } = -1;
    /// <summary>"SOR ... EOR" in the .SLC export's form. Unknown parts appear as OPxx with their operands.</summary>
    public string Text { get; set; } = "";
    /// <summary>Empty when every byte of the rung that Logic uses was decoded and matched to a proven form.</summary>
    public List<string> NotVerified { get; } = new();
    /// <summary>True when the instruction list (not counting the start marker) is fully known.</summary>
    public bool BodyVerified { get; set; }
    /// <summary>The rung starts with 0x5A (see RssReader.SorInserted) instead of 0x00.</summary>
    public bool InsertedStart { get; set; }
}

public sealed record RssProgramFile(int Number, string Name, int Type, string Description, List<RssRung> Rungs, bool HasEndRung);

/// <summary>Rung documentation record (title and description), and what it is attached to.</summary>
public sealed record RssRungDoc(string Title, string Description, string Key, bool AttachedToOutput);

/// <summary>Address record from MEM DATABASE: address as stored (B0003:000/03), symbol, five description lines.</summary>
public sealed record RssAddressRecord(string StoredAddress, string Symbol, IReadOnlyList<string> Description);

public sealed class RssProject
{
    public string Path { get; init; } = "";
    public string Sha256 { get; init; } = "";
    public long Length { get; init; }
    public string? Version { get; init; }
    public List<RssProgramFile> Files { get; } = new();
    public Dictionary<(int File, int Rung), RssRungDoc> RungDocs { get; } = new();
    public List<RssAddressRecord> Addresses { get; } = new();
    /// <summary>Notes for the user (things in the file that were not decoded).</summary>
    public List<string> Notes { get; } = new();
    public IReadOnlyCollection<string> StreamNames { get; init; } = Array.Empty<string>();
    /// <summary>Processor name, I/O slots and force table read from the sections that were proven (RssFacts).</summary>
    public SourceFacts? Facts { get; set; }
    /// <summary>Unpacked DATA FILES, IO CONFIGURATION and PROCESSOR sections (when present), read by RssSlc.</summary>
    public Dictionary<string, byte[]> Sections { get; } = new(StringComparer.Ordinal);
}

public static class RssReader
{
    /// <summary>Areas of an .RSS Logic does not read yet (7 Dec 2026). Channel configuration and the data file
    /// properties are not in RSLogix's .SLC export either, so a Save As .s5l of a complete read loses nothing the
    /// .SLC/.EAS route keeps. ST and L files have no paired RSLogix export on the box.</summary>
    public static readonly string[] NotAvailable =
    {
        "channel configuration", "data file properties (protection, constant, static)", "ST and L data files",
        "processors other than MicroLogix 1100 Series B, 1400 Series A and B, 1500 LRP Series C",
    };

    /// <summary>Opcode to mnemonic, only those matched by name against RSLogix's own .SLC exports of the same project
    /// (rss-full-read-20261207/learn.py: 3,196 paired rungs, every one identical). First set: the 8 stations.
    /// Second set (7 Dec 2026): the Dec 5 capture project UNTITLED_r1 and the Rockwell PanelBuilder demos PV_DH, PV_DNet,
    /// PV_Enet, Pv_ml1000dh, Pv_ml1200dh, each with its .SLC. 0x0F/0x56/0xA7 are TON 0.01/1.0/0.001 (processor image
    /// bytes too, BinaryCodec.TonTimeBaseByOpcode); TOF is 0x10/0x55/0xA6 and RTO 0x0E/0x54/0xA3 in the same order.</summary>
    public static readonly IReadOnlyDictionary<byte, string> Opcodes = new Dictionary<byte, string>
    {
        [0x0F] = "TON", [0x56] = "TON", [0xA7] = "TON", [0x11] = "CTU", [0x12] = "CTD", [0x13] = "RES", [0x14] = "CLR",
        [0x15] = "JSR", [0x1C] = "MOV", [0x29] = "MUL", [0x2A] = "DIV", [0x2F] = "OTE", [0x30] = "OTL", [0x31] = "OTU",
        [0x32] = "EQU", [0x34] = "GRT", [0x35] = "GEQ", [0x36] = "LES", [0x37] = "LEQ", [0x39] = "XIC", [0x3A] = "XIO",
        [0x10] = "TOF", [0x55] = "TOF", [0xA6] = "TOF", [0x0E] = "RTO", [0x54] = "RTO", [0xA3] = "RTO",
        [0x1B] = "NOT", [0x1E] = "NEG", [0x22] = "COP", [0x23] = "AND", [0x24] = "OR", [0x25] = "XOR", [0x27] = "ADD",
        [0x28] = "SUB", [0x33] = "NEQ", [0x38] = "MEQ", [0x3C] = "OSR", [0x3F] = "LIM", [0x46] = "SQR", [0x52] = "TOD",
        [0x53] = "FRD", [0x8A] = "CPT", [0x95] = "SCP", [0x98] = "ABS", [0xAB] = "ONS",
    };

    /// <summary>END of a program file: the last rung holds only this opcode. Same byte as the processor END token
    /// (BinaryCodec.TokEnd); the .SLC export has no END rung.</summary>
    public const byte EndOpcode = 0x0C;
    const byte Sor = 0, Eor = 1, Bst = 2, Bnd = 3, LegStart = 4, LegEnd = 5;
    /// <summary>Rung start byte 0x5A: seen once (4B LAD 3 rung 23, also in its ONLINEIMAGE). The .SLC shows a plain SOR
    /// and the rung is otherwise identical. 0x5A is the byte the Dec 2026 online-edit capture g puts on an inserted rung
    /// (OnlineEditSession.AcceptInsertData), so it is read as SOR and reported in the project notes.</summary>
    public const byte SorInserted = 0x5A;

    /// <summary>Instructions whose stored operands are (operand, shown value) pairs: the .SLC shows every other one
    /// (0, 2, 4...). The shown value is RSLogix's cached display of the data, not used. All others show every operand.</summary>
    static readonly HashSet<string> Paired = new()
    {
        "MOV", "EQU", "NEQ", "GRT", "GEQ", "LES", "LEQ", "MEQ", "LIM", "MUL", "DIV", "ADD", "SUB", "AND", "OR", "XOR", "NOT",
        "NEG", "ABS", "SQR", "TOD", "FRD", "SCP", "CPT", "CLR",
    };
    /// <summary>Stored operand counts proven for each mnemonic on the paired exports; any other count is not verified.</summary>
    static readonly IReadOnlyDictionary<string, int[]> StoredCounts = new Dictionary<string, int[]>
    {
        ["TON"] = new[] { 4 }, ["TOF"] = new[] { 4 }, ["RTO"] = new[] { 4 }, ["CTU"] = new[] { 3 }, ["CTD"] = new[] { 3 },
        ["RES"] = new[] { 1 }, ["CLR"] = new[] { 2 }, ["JSR"] = new[] { 1 }, ["MOV"] = new[] { 4 }, ["MUL"] = new[] { 6 },
        ["DIV"] = new[] { 6 }, ["ADD"] = new[] { 6 }, ["SUB"] = new[] { 6 }, ["AND"] = new[] { 6 }, ["OR"] = new[] { 6 },
        ["XOR"] = new[] { 6 }, ["NOT"] = new[] { 4 }, ["NEG"] = new[] { 4 }, ["ABS"] = new[] { 4 }, ["SQR"] = new[] { 4 },
        ["TOD"] = new[] { 4 }, ["FRD"] = new[] { 4 }, ["SCP"] = new[] { 12 }, ["CPT"] = new[] { 3 }, ["COP"] = new[] { 3 },
        ["OTE"] = new[] { 1 }, ["OTL"] = new[] { 1 }, ["OTU"] = new[] { 1 }, ["OSR"] = new[] { 1 }, ["ONS"] = new[] { 1 },
        ["EQU"] = new[] { 4 }, ["NEQ"] = new[] { 4 }, ["GRT"] = new[] { 4 }, ["GEQ"] = new[] { 4 }, ["LES"] = new[] { 4 },
        ["LEQ"] = new[] { 4 }, ["MEQ"] = new[] { 6 }, ["LIM"] = new[] { 6 }, ["XIC"] = new[] { 1 }, ["XIO"] = new[] { 1 },
    };
    static readonly IReadOnlyDictionary<byte, string> TimeBaseByOpcode = new Dictionary<byte, string>
    {
        [0x0F] = "0.01", [0x56] = "1.0", [0xA7] = "0.001", [0x10] = "0.01", [0x55] = "1.0", [0xA6] = "0.001",
        [0x0E] = "0.01", [0x54] = "1.0", [0xA3] = "0.001",
    };

    /// <summary>Read an .RSS. The file is opened for reading only (FileAccess.Read, others may read too).</summary>
    public static RssProject Read(string path)
    {
        var full = System.IO.Path.GetFullPath(path);
        byte[] bytes;
        try
        {
            using var fs = new FileStream(full, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (fs.Length > CompoundFile.MaxFileBytes) throw new RssFormatException("The file is larger than " + (CompoundFile.MaxFileBytes >> 20) + " MB; RSLogix 500 projects are much smaller.");
            bytes = new byte[fs.Length];
            fs.ReadExactly(bytes);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new RssFormatException("Could not read " + System.IO.Path.GetFileName(full) + ": " + ex.Message);
        }
        return Read(bytes, full);
    }

    /// <summary>Read an .RSS from its bytes. Any damage is an RssFormatException with a plain message.</summary>
    public static RssProject Read(byte[] bytes, string path = "")
    {
        try { return ReadCore(bytes, path); }
        catch (RssFormatException) { throw; }
        catch (Exception ex) when (ex is ArgumentException or IndexOutOfRangeException or InvalidDataException or OverflowException
                                   or KeyNotFoundException or InvalidOperationException or EndOfStreamException or OutOfMemoryException)
        {
            throw new RssFormatException("The project is damaged or uses a layout Logic does not know (" + ex.GetType().Name + ": " + ex.Message + ").");
        }
    }

    static RssProject ReadCore(byte[] bytes, string path)
    {
        var cf = new CompoundFile(bytes);
        var streams = cf.Streams;
        byte[] Section(string name)
        {
            if (!streams.TryGetValue(name + "/ObjectData", out var raw))
                throw new RssFormatException("This compound file has no \"" + name + "\" section, so it is not an RSLogix 500 project Logic can read.");
            return Unpack(raw, name);
        }
        var pf = Section("PROGRAM FILES");
        var mem = Section("MEM DATABASE");
        string? version = null;
        if (streams.ContainsKey("Version/ObjectData"))
        {
            try
            {
                var v = Unpack(streams["Version/ObjectData"], "Version");
                var m = Regex.Match(Encoding.Latin1.GetString(v), @"\d{1,2}\.\d{2}\.\d{2}\.\d{2}");
                if (m.Success) version = m.Value;
            }
            catch (RssFormatException) { }
        }
        var proj = new RssProject
        {
            Path = path, Length = bytes.Length, Sha256 = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant(),
            Version = version, StreamNames = streams.Keys.ToList(),
        };
        if (streams.Keys.Any(k => k.StartsWith("ONLINEIMAGE/", StringComparison.Ordinal)))
            proj.Notes.Add("The project also holds an ONLINEIMAGE (the last image matched to a processor). Logic shows the offline program only.");
        byte[]? Opt(string name)
        {
            if (!streams.TryGetValue(name + "/ObjectData", out var raw)) return null;
            try { return Unpack(raw, name); } catch (RssFormatException) { return null; }
        }
        proj.Facts = RssFacts.Read(Opt);
        foreach (var name in RssSlc.SectionNames)
            if (streams.TryGetValue(name + "/ObjectData", out var raw))
            {
                try { proj.Sections[name] = Unpack(raw, name); }
                catch (RssFormatException ex) { proj.Notes.Add(ex.Message); }
            }
        ReadProgramFiles(pf, proj);
        ReadRungDocs(mem, proj);
        proj.Addresses.AddRange(AddressRecords(mem));
        return proj;
    }

    /// <summary>ObjectData: 16-byte header, then raw (kind 0) or zlib (kind 2) payload of the stated length.</summary>
    public static byte[] Unpack(byte[] raw, string name)
    {
        if (raw.Length < 16) throw new RssFormatException("The \"" + name + "\" section is too short (" + raw.Length + " bytes).");
        uint kind = BitConverter.ToUInt32(raw, 0), hl = BitConverter.ToUInt32(raw, 4), stored = BitConverter.ToUInt32(raw, 8), plain = BitConverter.ToUInt32(raw, 12);
        if (hl != 16 || stored != raw.Length - 16) throw new RssFormatException("The \"" + name + "\" section header is damaged.");
        if (plain > CompoundFile.MaxFileBytes) throw new RssFormatException("The \"" + name + "\" section claims an unpacked size of " + plain + " bytes.");
        if (kind == 0)
        {
            if (plain != stored) throw new RssFormatException("The \"" + name + "\" section header is damaged (lengths differ).");
            return raw[16..];
        }
        if (kind != 2) throw new RssFormatException("The \"" + name + "\" section uses packing kind " + kind + ", which Logic does not know.");
        var o = new byte[plain];
        try
        {
            using var z = new ZLibStream(new MemoryStream(raw, 16, raw.Length - 16), CompressionMode.Decompress);
            int got = 0, n;
            while (got < o.Length && (n = z.Read(o, got, o.Length - got)) > 0) got += n;
            if (got != o.Length || z.ReadByte() != -1) throw new RssFormatException("The \"" + name + "\" section does not unpack to its stated size.");
        }
        catch (InvalidDataException ex) { throw new RssFormatException("The \"" + name + "\" section is damaged (zlib: " + ex.Message + ")."); }
        return o;
    }

    // ---------------- PROGRAM FILES ----------------

    static void ReadProgramFiles(byte[] pf, RssProject proj)
    {
        var r = new CArchive(pf, "PROGRAM FILES");
        if (r.Tag() != "CProgHolder") throw new RssFormatException("The PROGRAM FILES section does not start with a program list.");
        int n = r.U16();
        for (int f = 0; f < n; f++)
        {
            if (r.Tag() != "CLadFile") throw new RssFormatException("PROGRAM FILES: program file " + f + " is not a ladder file.");
            int count = r.U16(), typ = r.U16();
            var nameBytes = r.Bytes(10);
            int z = Array.IndexOf(nameBytes, (byte)0);
            string name = Encoding.Latin1.GetString(nameBytes, 0, z < 0 ? 10 : z);
            int num = r.U16();
            string desc = r.CString();
            int nr = r.U16();
            if (nr != count) throw new RssFormatException($"PROGRAM FILES: file {num} rung counts disagree ({count} and {nr}).");
            var rungs = new List<RssRung>();
            for (int k = 0; k < nr; k++)
            {
                if (r.Tag() != "CRung") throw new RssFormatException($"PROGRAM FILES: file {num} rung {k} is not a rung object.");
                var root = Node(r, 0);
                int tOff = r.Pos;
                var trailer = r.Bytes(12);
                rungs.Add(new RssRung { File = num, Index = k, Root = root, Trailer = trailer, TrailerOffset = tOff });
            }
            bool hasEnd = false;
            if (rungs.Count > 0 && IsEndRung(rungs[^1].Root)) { rungs.RemoveAt(rungs.Count - 1); hasEnd = true; }
            else if (rungs.Count > 0) proj.Notes.Add($"LAD {num}: the last rung is not the END rung Logic knows (opcode 0x0C).");
            foreach (var rg in rungs) Emit(rg);
            proj.Files.Add(new RssProgramFile(num, name, typ, desc, rungs, hasEnd));
        }
        if (r.Pos != pf.Length) proj.Notes.Add($"PROGRAM FILES: {pf.Length - r.Pos} byte(s) after the last program file were not decoded.");
    }

    static RssNode Node(CArchive r, int depth)
    {
        if (depth > 64) throw new RssFormatException("PROGRAM FILES: branches nested deeper than 64.");
        var t = r.Tag();
        switch (t)
        {
            case "CIns":
            {
                int n = r.U16();
                if (n > 64) throw new RssFormatException("PROGRAM FILES: an instruction claims " + n + " operands.");
                var ops = new string[n];
                for (int i = 0; i < n; i++) ops[i] = r.CString();
                int flag = r.U16(); byte opc = r.U8(); r.Bytes(5);
                byte[] tok;
                if (flag == 1) tok = r.Bytes(r.U16());
                else if (flag == 0) tok = Array.Empty<byte>();
                else throw new RssFormatException($"PROGRAM FILES: instruction flag {flag} is not known (opcode 0x{opc:X2}).");
                return new RssNode('I', new RssIns(opc, ops, flag, tok), Array.Empty<RssNode>());
            }
            case "CBranch":
            case "CBranchLeg":
            {
                int n = r.U16();
                var kids = new List<RssNode>(n);
                for (int i = 0; i < n; i++) kids.Add(Node(r, depth + 1));
                return new RssNode(t == "CBranch" ? 'B' : 'L', null, kids);
            }
            default: throw new RssFormatException("PROGRAM FILES: object " + t + " inside a rung is not known.");
        }
    }

    static bool IsEndRung(RssNode root) =>
        root.Kind == 'L' && root.Children.Count == 3 && root.Children.All(c => c.Kind == 'I')
        && root.Children[0].Ins!.Opcode == Sor && root.Children[1].Ins!.Opcode == EndOpcode && root.Children[2].Ins!.Opcode == Eor
        && root.Children.All(c => c.Ins!.Operands.Count == 0);

    /// <summary>Build the .SLC-style text of a rung and record anything not verified.</summary>
    static void Emit(RssRung rg)
    {
        var o = new List<string>();
        bool body = true;
        var kids = rg.Root.Children;
        if (rg.Root.Kind != 'L' || kids.Count < 2 || kids[0].Kind != 'I' || kids[^1].Kind != 'I' || kids[^1].Ins!.Opcode != Eor)
        {
            rg.NotVerified.Add("the rung's start or end marker is not in the known form");
            body = false;
        }
        else if (kids[0].Ins!.Opcode == SorInserted && kids[0].Ins!.Operands.Count == 0) rg.InsertedStart = true;
        else if (kids[0].Ins!.Opcode != Sor)
            rg.NotVerified.Add($"the rung starts with byte 0x{kids[0].Ins!.Opcode:X2} where 0x00 is expected, and its meaning is not known (the instructions after it are decoded)");
        o.Add("SOR");
        int from = rg.Root.Kind == 'L' && kids.Count >= 2 && kids[0].Kind == 'I' ? 1 : 0;
        int to = rg.Root.Kind == 'L' && kids.Count >= 2 && kids[^1].Kind == 'I' && kids[^1].Ins!.Opcode == Eor ? kids.Count - 1 : kids.Count;
        for (int i = from; i < to; i++) body &= Element(kids[i], o, rg.NotVerified);
        o.Add("EOR");
        rg.Text = string.Join(" ", o);
        rg.BodyVerified = body;
    }

    static bool Element(RssNode n, List<string> o, List<string> nv)
    {
        if (n.Kind == 'B')
        {
            var k = n.Children;
            bool ok = k.Count >= 3 && IsMarker(k[0], Bst) && IsMarker(k[^1], Bnd) && k.Skip(1).Take(k.Count - 2).All(x => x.Kind == 'L');
            if (!ok) nv.Add("a branch is not in the known form (branch start, legs, branch end)");
            o.Add("BST");
            bool first = true, good = ok;
            foreach (var leg in k.Where(x => x.Kind == 'L'))
            {
                if (!first) o.Add("NXB");
                first = false;
                var lk = leg.Children;
                bool lok = lk.Count >= 2 && IsMarker(lk[0], LegStart) && IsMarker(lk[^1], LegEnd);
                if (!lok) { nv.Add("a branch leg is not in the known form (leg start, items, leg end)"); good = false; }
                foreach (var x in lk.Skip(lok ? 1 : 0).Take(lok ? lk.Count - 2 : lk.Count)) good &= Element(x, o, nv);
            }
            foreach (var x in k.Where(x => x.Kind == 'I' && !IsMarker(x, Bst) && !IsMarker(x, Bnd))) good &= Element(x, o, nv);
            o.Add("BND");
            return good;
        }
        if (n.Kind == 'L')
        {
            nv.Add("a branch leg appears outside a branch");
            bool g = false;
            foreach (var x in n.Children) Element(x, o, nv);
            return g;
        }
        var ins = n.Ins!;
        if (ins.Opcode is Sor or Eor or Bst or Bnd or LegStart or LegEnd or EndOpcode)
        {
            nv.Add($"a structure marker (opcode 0x{ins.Opcode:X2}) is in an unexpected place");
            o.Add($"OP{ins.Opcode:X2}");
            o.AddRange(ins.Operands);
            return false;
        }
        if (!Opcodes.TryGetValue(ins.Opcode, out var mn))
        {
            nv.Add($"opcode 0x{ins.Opcode:X2} is not verified (no RSLogix export has proven which instruction it is)");
            o.Add($"OP{ins.Opcode:X2}");
            o.AddRange(ins.Operands);
            return false;
        }
        if (!StoredCounts[mn].Contains(ins.Operands.Count))
        {
            nv.Add($"{mn} (opcode 0x{ins.Opcode:X2}) has {ins.Operands.Count} stored operands; only {string.Join(" or ", StoredCounts[mn])} is proven");
            o.Add($"OP{ins.Opcode:X2}");
            o.AddRange(ins.Operands);
            return false;
        }
        var ops = Paired.Contains(mn) ? ins.Operands.Where((_, i) => i % 2 == 0).ToList() : ins.Operands.ToList();
        if (mn == "JSR")
        {
            if (!ops[0].StartsWith("U:", StringComparison.Ordinal)) { nv.Add("JSR operand " + ops[0] + " is not in the proven U:n form"); o.Add($"OP{ins.Opcode:X2}"); o.AddRange(ins.Operands); return false; }
            ops[0] = ops[0][2..];
        }
        if (TimeBaseByOpcode.TryGetValue(ins.Opcode, out var tb) && ops[1] != tb)
        {
            nv.Add($"{mn} opcode 0x{ins.Opcode:X2} means time base {tb} but the stored text says {ops[1]}");
            o.Add($"OP{ins.Opcode:X2}"); o.AddRange(ins.Operands);
            return false;
        }
        // CPT's expression (operand 1 of the shown list) keeps its spaces, as in the .SLC: "CPT N7:2  N7:0 + N7:1 ".
        if (ops.Where((x, i) => !(mn == "CPT" && i == 1)).Any(x => x.Length == 0 || x.Any(c => c <= ' ' || c > '~'))
            || (mn == "CPT" && ops[1].Any(c => c < ' ' || c > '~')))
        {
            nv.Add($"{mn} has an empty or non-printable operand");
            o.Add($"OP{ins.Opcode:X2}"); o.AddRange(ins.Operands.Select(x => x.Length == 0 ? "?" : x));
            return false;
        }
        o.Add(mn);
        o.AddRange(ops);
        return true;
    }

    static bool IsMarker(RssNode n, byte op) => n.Kind == 'I' && n.Ins!.Opcode == op && n.Ins.Operands.Count == 0;

    // ---------------- MEM DATABASE ----------------

    static readonly Regex RungKey = new(@"^RUNG(\d{6})-(\d{6})$", RegexOptions.CultureInvariant);
    static readonly Regex StoredAddr = new(@"^([A-Z]{1,2}\d{4}:\d{3}(\.\d{3})?(/\d{2})?|RTC\d{4}:\d{3}\.\d{3}|U:\d{5}|DFILE:\d{5}|PFILE:\d{5})$", RegexOptions.CultureInvariant);

    static void ReadRungDocs(byte[] mem, RssProject proj)
    {
        int amb = 0, wrongKey = 0;
        foreach (var f in proj.Files)
            foreach (var rg in f.Rungs)
            {
                uint id = rg.DocId;
                if (id == 0) continue;
                var hits = RungDocHits(mem, id);
                if (hits.Count != 1)
                {
                    amb++;
                    rg.NotVerified.Add(hits.Count == 0 ? $"its title/comment record (id 0x{id:X}) was not found" : $"{hits.Count} title/comment records carry its id 0x{id:X}; none is shown");
                    continue;
                }
                var h = hits[0];
                if (!h.AttachedToOutput)
                {
                    var m = RungKey.Match(h.Key);
                    if (int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) != f.Number || int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture) != rg.Index)
                    {
                        wrongKey++;
                        rg.NotVerified.Add($"its title/comment record is keyed {h.Key}, not this rung; it is not shown");
                        continue;
                    }
                }
                proj.RungDocs[(f.Number, rg.Index)] = h;
            }
        if (amb + wrongKey > 0) proj.Notes.Add($"{amb + wrongKey} rung title/comment record(s) could not be matched to their rung; those rungs are marked not verified.");
    }

    static List<RssRungDoc> RungDocHits(byte[] mem, uint id)
    {
        var o = new List<RssRungDoc>();
        Span<byte> pat = stackalloc byte[4];
        BitConverter.TryWriteBytes(pat, id);
        int i = 0;
        while (i <= mem.Length - 4)
        {
            int at = mem.AsSpan(i).IndexOf(pat);
            if (at < 0) break;
            at += i;
            try
            {
                var r = new CArchive(mem, "MEM DATABASE") { Pos = at + 4 };
                string desc = r.CString(), title = r.CString(), key = r.CString();
                if (RungKey.IsMatch(key)) o.Add(new RssRungDoc(title, desc, key, false));
                else if (key.Length is >= 5 and <= 24 && StoredAddr.IsMatch(key) && !key.StartsWith("DFILE:", StringComparison.Ordinal) && !key.StartsWith("PFILE:", StringComparison.Ordinal) && !key.StartsWith("U:", StringComparison.Ordinal))
                    o.Add(new RssRungDoc(title, desc, key, true));
            }
            catch (RssFormatException) { }
            i = at + 1;
        }
        return o;
    }

    /// <summary>Address records by pattern scan: a CString holding a stored address, then six printable CStrings
    /// (symbol, five description lines). Observed layout (rss-evidence/memdb.py), not a decoded index.</summary>
    public static List<RssAddressRecord> AddressRecords(byte[] d)
    {
        var o = new List<RssAddressRecord>();
        int i = 0;
        while (i < d.Length - 2)
        {
            int len = d[i];
            if (len is >= 5 and <= 24 && i + 1 + len <= d.Length)
            {
                var s = Encoding.Latin1.GetString(d, i + 1, len);
                if (StoredAddr.IsMatch(s))
                {
                    int j = i + 1 + len; var f = new List<string>(6); bool ok = true;
                    for (int k = 0; k < 6; k++)
                    {
                        if (j >= d.Length) { ok = false; break; }
                        int l = d[j];
                        if (j + 1 + l > d.Length) { ok = false; break; }
                        var v = Encoding.Latin1.GetString(d, j + 1, l);
                        if (v.Any(c => c < ' ' || c > '~')) { ok = false; break; }
                        f.Add(v); j += 1 + l;
                    }
                    if (ok) { o.Add(new RssAddressRecord(s, f[0], f.Skip(1).ToList())); i = j; continue; }
                }
            }
            i++;
        }
        return o;
    }

    /// <summary>Stored address (B0003:000/03, I0001:000.000/04, T0004:010/13, C0005:002.002) to the .EAS / .SLC text
    /// form (B3:0/3, I:0/4, T4:10/DN, C5:2.ACC). Null for a form not proven on the 8 station .EAS exports.</summary>
    public static string? EasAddress(string stored)
    {
        // U:00010 is the .EAS row U:10 (subroutine file 10; station A .EAS rows U:4, U:10, U:13).
        var um = Regex.Match(stored, @"^U:(\d{5})$", RegexOptions.CultureInvariant);
        if (um.Success) return "U:" + int.Parse(um.Groups[1].Value, CultureInfo.InvariantCulture).ToString(CultureInfo.InvariantCulture);
        // RTC0000:000.003 is RTC:0.HR and .004 RTC:0.MIN (station A .EAS rows). Other RTC words are not seen in any .EAS.
        var rm = Regex.Match(stored, @"^RTC0000:000\.00([34])$", RegexOptions.CultureInvariant);
        if (rm.Success) return rm.Groups[1].Value == "3" ? "RTC:0.HR" : "RTC:0.MIN";
        var m = Regex.Match(stored, @"^([A-Z]{1,2})(\d{4}):(\d{3})(?:\.(\d{3}))?(?:/(\d{2}))?$", RegexOptions.CultureInvariant);
        if (!m.Success) return null;
        string t = m.Groups[1].Value;
        int f = int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture), e = int.Parse(m.Groups[3].Value, CultureInfo.InvariantCulture);
        int w = m.Groups[4].Success ? int.Parse(m.Groups[4].Value, CultureInfo.InvariantCulture) : 0;
        int? b = m.Groups[5].Success ? int.Parse(m.Groups[5].Value, CultureInfo.InvariantCulture) : null;
        if (t.Length != 1) return null;
        char c = t[0];
        string file;
        if (c is 'O' or 'I' or 'S')
        {
            if (f != FileTypes.ImpliedFileNumber[c]) return null;
            file = c.ToString();
        }
        else if (c is 'B' or 'N' or 'T' or 'C' or 'R' or 'F') file = c + f.ToString(CultureInfo.InvariantCulture);
        else return null;
        var sb = new StringBuilder(file).Append(':').Append(e);
        if (c is 'T' or 'C' or 'R')
        {
            if (b is int bit)
            {
                if (w != 0 || !FileTypes.BitNames[c].TryGetValue(bit, out var bn)) return null;
                return sb.Append('/').Append(bn).ToString();
            }
            if (w == 0) return sb.ToString();
            var sub = FileTypes.SubWord[c].FirstOrDefault(kv => kv.Value == w).Key;
            return sub is null ? null : sb.Append('.').Append(sub).ToString();
        }
        if (c is 'O' or 'I')
        {
            // I0001:000.000/04 is I:0/4 in the .EAS, and word 1 counts on: I0001:000.001/00 is I:0/16 (a station to
            // 086 .EAS rows I:0/16 to I:0/19). A word with no bit is not seen in any .EAS row.
            if (b is not int ib) return w == 0 ? sb.ToString() : null;
            return sb.Append('/').Append(w * 16 + ib).ToString();
        }
        if (w != 0) return null;   // B/N/S/F with a word part: not seen
        if (b is int bb) sb.Append('/').Append(bb);
        return sb.ToString();
    }
}

/// <summary>MFC CArchive reader with bounds checks (class tags 0xFFFF new class, 0x8000 | index, 0x7FFF + u32).</summary>
public sealed class CArchive
{
    readonly byte[] _d; readonly string _what;
    readonly Dictionary<int, string> _classes = new();
    int _n = 1;
    public int Pos { get; set; }
    public CArchive(byte[] d, string what) { _d = d; _what = what; }

    void Need(int n)
    {
        if (n < 0 || Pos < 0 || Pos + n > _d.Length)
            throw new RssFormatException($"The {_what} section ends early (needed {n} byte(s) at offset {Pos}, length {_d.Length}).");
    }
    public byte U8() { Need(1); return _d[Pos++]; }
    public int U16() { Need(2); int v = BitConverter.ToUInt16(_d, Pos); Pos += 2; return v; }
    public uint U32() { Need(4); uint v = BitConverter.ToUInt32(_d, Pos); Pos += 4; return v; }
    public byte[] Bytes(int n) { Need(n); var b = _d.AsSpan(Pos, n).ToArray(); Pos += n; return b; }
    public string CString()
    {
        int len = U8();
        if (len == 0xFF) { len = U16(); if (len == 0xFFFF) { uint l = U32(); if (l > int.MaxValue) throw new RssFormatException($"The {_what} section has a text of {l} bytes."); len = (int)l; } }
        Need(len);
        var s = Encoding.Latin1.GetString(_d, Pos, len); Pos += len; return s;
    }
    public string Tag()
    {
        int t = U16();
        if (t == 0xFFFF)
        {
            U16();   // schema
            int len = U16();
            if (len > 64) throw new RssFormatException($"The {_what} section has a class name of {len} bytes.");
            var name = Encoding.Latin1.GetString(Bytes(len));
            _classes[_n] = name; _n += 2;
            return name;
        }
        int idx;
        if (t == 0x7FFF) { uint big = U32(); if ((big & 0x80000000) == 0) throw new RssFormatException($"The {_what} section has an object reference Logic does not read."); idx = (int)(big & 0x7FFFFFFF); }
        else if ((t & 0x8000) != 0) idx = t & 0x7FFF;
        else throw new RssFormatException($"The {_what} section has an object reference ({t}) Logic does not read.");
        _n++;
        if (!_classes.TryGetValue(idx, out var c)) throw new RssFormatException($"The {_what} section names class {idx}, which was never defined.");
        return c;
    }
}
