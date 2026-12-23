// Copyright (c) Bartlow Enterprises. All rights reserved.
// Program data model for MicroLogix 1100 ladder programs. Port of ladder-viewer/model.py.
// Sources (see ladder-viewer/DESIGN.md): timer element 3 words, CTL bits 15 EN, 14 TT, 13 DN
// (1763-RM001D Sep 2011 p.168); counter element 3 words, CTL bits 15 CU, 14 CD, 13 DN, 12 OV,
// 11 UN (p.175). Documentation (symbols, descriptions, rung comments) is not in the processor
// image; it comes from .EAS and RUNGS.txt sidecar files.
using System.Globalization;
using System.Text;

namespace Studio500.Ladder;

public static class FileTypes
{
    /// <summary>Words per element for the ML1100 data file types seen in BENCH_R0.</summary>
    public static readonly IReadOnlyDictionary<char, int> WordsPerElement = new Dictionary<char, int>
    { ['O'] = 1, ['I'] = 1, ['S'] = 1, ['B'] = 1, ['N'] = 1, ['T'] = 3, ['C'] = 3, ['R'] = 3, ['F'] = 2, ['L'] = 2, ['A'] = 1 };

    /// <summary>Words per element, including two-letter types (ST = 42). Used by data-table edit and SLC I/O.</summary>
    public static int WordsOf(string typeName) => typeName switch
    {
        "O" or "I" or "S" or "B" or "N" or "A" => 1,
        "T" or "C" or "R" => 3,
        "F" or "L" => 2,
        "ST" => 42,
        _ => throw new ArgumentException($"unknown data file type {typeName}"),
    };

    public static bool IsKnownType(string typeName) => typeName is "O" or "I" or "S" or "B" or "N" or "T" or "C" or "R" or "F" or "L" or "A" or "ST";

    /// <summary>RSLogix 500 / ML1100 timer time bases (seconds), the only valid Base column choices.</summary>
    public static readonly string[] TimeBases = { "0.001", "0.01", "1.0" };

    /// <summary>Named sub-words (T and C elements).</summary>
    public static readonly IReadOnlyDictionary<char, Dictionary<string, int>> SubWord = new Dictionary<char, Dictionary<string, int>>
    { ['T'] = new() { ["PRE"] = 1, ["ACC"] = 2 }, ['C'] = new() { ["PRE"] = 1, ["ACC"] = 2 }, ['R'] = new() { ["LEN"] = 1, ["POS"] = 2 } };

    /// <summary>Named status bits in word 0 of T and C elements.</summary>
    public static readonly IReadOnlyDictionary<char, Dictionary<int, string>> BitNames = new Dictionary<char, Dictionary<int, string>>
    {
        ['T'] = new() { [15] = "EN", [14] = "TT", [13] = "DN" },
        ['C'] = new() { [15] = "CU", [14] = "CD", [13] = "DN", [12] = "OV", [11] = "UN" },
        ['R'] = new() { [15] = "EN", [14] = "EU", [13] = "DN", [12] = "EM", [11] = "ER", [10] = "UL", [9] = "IN", [8] = "FD" },
    };

    /// <summary>SLC text omits the file number for these files (O0, I1, S2).</summary>
    public static readonly IReadOnlyDictionary<char, int> ImpliedFileNumber = new Dictionary<char, int>
    { ['O'] = 0, ['I'] = 1, ['S'] = 2 };

    /// <summary>
    /// Timer control word bits 8 and 9 (RM001D pp.167-168, "internal use"). RSLogix sets bit 8 for a
    /// 0.001 s time base and bit 9 for a 1.0 s time base (BENCH_R0 r2: T4:4 CTL 0x0100, T4:5 CTL 0x0200).
    /// These are NOT status bits: EN/TT/DN stay bits 15/14/13 and nothing here reads 8/9 as status.
    /// The TON opcode is the primary source of the time base; these bits are a secondary cross-check.
    /// Whether the processor itself keeps or times from these bits is not verified.
    /// </summary>
    public const int TimerCtlBit001 = 8, TimerCtlBit1s = 9;

    /// <summary>Time base implied by timer CTL bits 8/9: "0.001", "1.0", "0.01" (neither set), or null (both set, never observed).</summary>
    public static string? TimeBaseFromTimerCtl(int ctl)
    {
        bool b8 = (ctl & (1 << TimerCtlBit001)) != 0, b9 = (ctl & (1 << TimerCtlBit1s)) != 0;
        return (b8, b9) switch { (true, false) => "0.001", (false, true) => "1.0", (false, false) => "0.01", _ => null };
    }

    /// <summary>Return ctl with bits 8/9 set to match a time base the way RSLogix does (r1/r2 project data).</summary>
    public static int WithTimerCtlTimeBase(int ctl, string? timeBase)
    {
        ctl &= ~((1 << TimerCtlBit001) | (1 << TimerCtlBit1s));
        double? s = TimeBaseSeconds(timeBase);
        if (s == 0.001) ctl |= 1 << TimerCtlBit001;
        else if (s == 1.0) ctl |= 1 << TimerCtlBit1s;
        return ctl;
    }

    /// <summary>Parse a time base string ("0.01", "0.001", "1.0") to seconds (invariant culture); null when unknown.</summary>
    public static double? TimeBaseSeconds(string? timeBase)
        => timeBase is not null && double.TryParse(timeBase, System.Globalization.NumberStyles.Float,
               System.Globalization.CultureInfo.InvariantCulture, out var v) ? v : null;

    public static int S16(int v) => (v & 0x8000) != 0 ? v - 0x10000 : v;
}

/// <summary>
/// Address: data file address (B3:0/1, T4:0.ACC ...). Immediate: integer literal. Constant: a non-integer literal
/// (floating point, e.g. 1.5). FunctionFile: a function file address (RTC:0.HR, HSC:0/DN, CS0:0.4/0), see FunctionFiles.
/// An address that matches none of these is a FormatException, never a silent Constant.
/// NamedFile (7 Dec 2026): a data file address whose type has its own addressing rules and is carried as written:
/// ST string files (STf:e, STf:e.s, STf:e.LEN, STf:e.DATA[n]; 1766-RM001J Table 142, p. 241) and SLC 500 M0/M1
/// specialty module files (Mf:e.s/b; 1747-RM001G p. E-20). Function = "ST" or "M", FileNumber, Element, Word
/// (ST: LEN = word 0, DATA[n] = word n + 1, Table 142), Bit, HashPrefix, Value = the text as written.
/// </summary>
public enum OperandKind { Address, Immediate, Constant, FunctionFile, NamedFile }

/// <summary>One instruction operand. Immutable.</summary>
public sealed record Operand(OperandKind Kind, char FileType = '\0', int FileNumber = 0, int Element = 0,
                             int Word = 0, int? Bit = null, string? Value = null,
                             bool HashPrefix = false, Operand? FilePtr = null, Operand? ElementPtr = null,
                             Operand? BitPtr = null, bool BitOnly = false,
                             string? Function = null, string? Member = null)
{
    /// <summary>Function file address (Kind FunctionFile): Function = "RTC", Element = 0, Member = "HR" or null,
    /// Word = numeric sub-element when written as .4, Bit = bit number or null; BitName = /DN style bit name in Value.</summary>
    public bool IsFunctionFile => Kind == OperandKind.FunctionFile;
    /// <summary>ST or M0/M1 address (OperandKind.NamedFile).</summary>
    public bool IsNamedFile => Kind == OperandKind.NamedFile;
    public bool IsBit => Bit.HasValue || BitPtr is not null || BitOnly;
    public bool IsAddress => Kind == OperandKind.Address;
    /// <summary>True when a file, element, or bit position is a bracketed pointer (1763-RM001D p.84-87).</summary>
    public bool IsIndirect => FilePtr is not null || ElementPtr is not null || BitPtr is not null;

    public static Operand Immediate(string v) => new(OperandKind.Immediate, Value: v);

    /// <summary>SLC text form as written, e.g. B3:0/1, N7:[N10:0], N[N10:1]:5, B3/[N10:2], #N7:2.</summary>
    public string Text()
    {
        if (Kind != OperandKind.Address) return Value ?? "";   // FunctionFile: Value holds the canonical text
        return AddressDisplay.FormatWritten(this);
    }

    /// <summary>Element address without word or bit, e.g. T4:1. Indirect forms stay as written.</summary>
    public string ElementKey()
    {
        if (IsIndirect || HashPrefix) return Text();
        return FileType is 'O' or 'I' or 'S' ? $"{FileType}:{Element}" : $"{FileType}{FileNumber}:{Element}";
    }

    /// <summary>Data table key like T4, B12, O0.</summary>
    public string DataKey => $"{FileType}{FileNumber}";

    public override string ToString() => Text();
}

public abstract class LadderElement
{
    public abstract LadderElement Clone();
}

/// <summary>Where an instruction's time base came from.</summary>
public enum TimeBaseSource
{
    /// <summary>Not a timer, or the time base is not known.</summary>
    None,
    /// <summary>Operand text of a .SLC export (e.g. "TON T4:0 0.01 100 0").</summary>
    SlcText,
    /// <summary>Processor opcode of a binary/upload image (TON 0x0F = 0.01, 0xA7 = 0.001, 0x56 = 1.0).</summary>
    Opcode,
    /// <summary>Set in the editor.</summary>
    Edited,
}

public sealed class Instruction : LadderElement
{
    public string Mnemonic { get; set; }
    public List<Operand> Operands { get; }
    /// <summary>Extra parameters, e.g. time_base for TON/TOF/RTO (null when unknown).
    /// time_base is an invariant-culture string: "0.01", "0.001" or "1.0".</summary>
    public Dictionary<string, string?> Params { get; }
    /// <summary>Processor opcode byte when decoded from a binary image (null for .SLC text or edits).</summary>
    public byte? Opcode { get; set; }
    /// <summary>Where Params["time_base"] came from.</summary>
    public TimeBaseSource TimeBaseSource { get; set; }

    public Instruction(string mnemonic, IEnumerable<Operand> operands, Dictionary<string, string?>? prms = null)
    {
        Mnemonic = mnemonic; Operands = operands.ToList(); Params = prms ?? new Dictionary<string, string?>();
    }
    /// <summary>Time base text ("0.01", "0.001", "1.0"), or null when not a timer or unknown.</summary>
    public string? TimeBase => Params.TryGetValue("time_base", out var v) ? v : null;
    /// <summary>Time base in seconds, or null when not a timer or unknown.</summary>
    public double? TimeBaseSeconds => FileTypes.TimeBaseSeconds(TimeBase);
    public override LadderElement Clone() => new Instruction(Mnemonic, Operands, new Dictionary<string, string?>(Params))
    { Opcode = Opcode, TimeBaseSource = TimeBaseSource };
    public override string ToString() => Mnemonic + " " + string.Join(" ", Operands.Select(o => o.Text())) + (Expression is { } x ? " " + x.Trim() : "");

    /// <summary>CPT Expression exactly as stored (with its surrounding spaces), or null for every other instruction.</summary>
    public string? Expression => Mnemonic == "CPT" && Params.TryGetValue("expression", out var x) ? x : null;
}

public sealed class Branch : LadderElement
{
    public List<List<LadderElement>> Legs { get; }
    public Branch(IEnumerable<List<LadderElement>> legs) { Legs = legs.ToList(); }
    public override LadderElement Clone() => new Branch(Legs.Select(l => l.Select(e => e.Clone()).ToList()));
}

public sealed class Rung
{
    public int Number { get; set; }
    public List<LadderElement> Elements { get; }
    public string? Comment { get; set; }
    /// <summary>Checksum as read from a binary image, for audit only.</summary>
    public int? StoredChecksum { get; set; }
    public Rung(int number, IEnumerable<LadderElement> elements, string? comment = null, int? storedChecksum = null)
    { Number = number; Elements = elements.ToList(); Comment = comment; StoredChecksum = storedChecksum; }

    // F2: the embedded comment travels with the rung object, not with its number, so inserting,
    // deleting or moving rungs never shifts a comment onto another rung.
    /// <summary>Rung title (SLC "TITLE:" line of the embedded comment block).</summary>
    public string? Title { get; set; }
    /// <summary>SLC only: the exact text after this rung's SOR ... EOR line up to the next section line (embedded
    /// "ATTACHED TO:OUTPUT" / "ATTACHED TO:RUNG" blocks and blank lines), as read. Null for other sources.</summary>
    public string? SlcTrailer { get; set; }
    /// <summary>SLC only: the SOR ... EOR line as read (with its line end) and the writer's tokens for it at load.</summary>
    public string? SlcSorLine { get; set; }
    public string? SlcTokensAtLoad { get; set; }
    /// <summary>SLC only: the raw "ATTACHED TO:OUTPUT" block inside <see cref="SlcTrailer"/>, if any.</summary>
    public string? SlcOutputBlock { get; set; }
    /// <summary>SLC only: true when <see cref="SlcTrailer"/> holds an "ATTACHED TO:RUNG" block (even an empty one).</summary>
    public bool SlcHadRungBlock { get; set; }
    /// <summary>Comment and title right after load; a change means the comment block is written from the model.</summary>
    public string? CommentAtLoad { get; set; }
    public string? TitleAtLoad { get; set; }
    /// <summary>The imported .ERP record for this rung (RUNGffffff-rrrrrr), which follows the rung object.</summary>
    public ErpRecord? Erp { get; set; }
    /// <summary>.RSS only: why part of this rung could not be verified (unknown opcode, odd start byte, unmatched
    /// comment record). Logic shows it on the rung; nothing in it is guessed. Null when fully verified.</summary>
    public string? NotVerified { get; set; }
    /// <summary>Binary upload only (ML1400): the rung body exactly as read when Logic could not decode it. The rung then has no
    /// elements and is a read-only placeholder; nothing in it is guessed. Null for every decoded rung.</summary>
    public byte[]? RawBody { get; set; }
    public bool CommentChanged =>
        !string.Equals(Norm(Comment), Norm(CommentAtLoad), StringComparison.Ordinal) || !string.Equals(Norm(Title), Norm(TitleAtLoad), StringComparison.Ordinal);
    static string Norm(string? s) => string.IsNullOrWhiteSpace(s) ? "" : s.Replace("\r\n", "\n").Trim();

    public Rung Clone() => new(Number, Elements.Select(e => e.Clone()), Comment, StoredChecksum)
    {
        Title = Title, SlcTrailer = SlcTrailer, SlcSorLine = SlcSorLine, SlcTokensAtLoad = SlcTokensAtLoad, SlcOutputBlock = SlcOutputBlock, SlcHadRungBlock = SlcHadRungBlock,
        CommentAtLoad = CommentAtLoad, TitleAtLoad = TitleAtLoad, Erp = Erp, NotVerified = NotVerified, RawBody = RawBody,
    };
}

public sealed class ProgramFile
{
    public int Number { get; }
    public string? Name { get; set; }
    public List<Rung> Rungs { get; }
    /// <summary>Binary images carry an END rung; SLC text does not.</summary>
    public bool HasEndRung { get; set; }
    public ProgramFile(int number, string? name, IEnumerable<Rung> rungs, bool hasEndRung = false)
    { Number = number; Name = name; Rungs = rungs.ToList(); HasEndRung = hasEndRung; }
    public ProgramFile Clone() => new(Number, Name, Rungs.Select(r => r.Clone()), HasEndRung);
    public void Renumber() { for (int i = 0; i < Rungs.Count; i++) Rungs[i].Number = i; }
}

public sealed class DataFile
{
    /// <summary>Type name as in the SLC DATA header: "N", "T", "ST", ...</summary>
    public string TypeName { get; }
    /// <summary>First letter for single-letter types; '\0' for ST so it is not confused with S (status).</summary>
    public char FileType { get; }
    public int FileNumber { get; }
    /// <summary>Raw 16-bit words, unsigned.</summary>
    public List<int> Words { get; }
    public DataFile(char type, int number, IEnumerable<int> words) : this(type.ToString(), number, words) { }
    public DataFile(string type, int number, IEnumerable<int> words)
    {
        if (string.IsNullOrEmpty(type) || !FileTypes.IsKnownType(type))
            throw new ArgumentException($"unknown data file type {type}");
        TypeName = type;
        FileType = type.Length == 1 ? type[0] : '\0';
        FileNumber = number;
        Words = words.ToList();
    }
    public int WordsPerElement => FileTypes.WordsOf(TypeName);
    public int ElementCount => WordsPerElement == 0 ? 0 : Words.Count / WordsPerElement;
    public int[] ElementWords(int elem)
    {
        int n = WordsPerElement;
        return Words.Skip(elem * n).Take(n).ToArray();
    }
    public string Key => TypeName + FileNumber;
    public DataFile Clone() => new(TypeName, FileNumber, Words);
}

public sealed class Documentation
{
    public Dictionary<string, string> Symbols { get; } = new();
    public Dictionary<string, List<string>> Descriptions { get; } = new();
    public Dictionary<(int File, int Rung), string> RungComments { get; } = new();
    public Dictionary<int, string> FileNames { get; } = new();
    /// <summary>Data file comments from DFILE rows, keyed by data file number.</summary>
    public Dictionary<int, string> DataFileComments { get; } = new();
    /// <summary>All fields of each .EAS row as read (keyed by address), so a rewritten row keeps scope, device code,
    /// device descriptions, the xref flag and the symbol group name (fields 2 and 9 to 13, GR002J p. 47-48).</summary>
    public Dictionary<string, List<string>> EasFields { get; } = new();
    /// <summary>Row keys of the imported .EAS in file order (addresses, PFILE:, DFILE:), so a rewrite keeps the order.</summary>
    public List<string> EasOrder { get; } = new();
    /// <summary>The other documentation database sidecars (.EIC, .ERP, .ESG, .NAM); see DocDatabase.</summary>
    public Dictionary<DocDbKind, DocDbFile> Database { get; } = new();
    public Documentation Clone()
    {
        var d = new Documentation();
        foreach (var kv in EasFields) d.EasFields[kv.Key] = kv.Value.ToList();
        d.EasOrder.AddRange(EasOrder);
        foreach (var kv in Database) d.Database[kv.Key] = kv.Value.Clone();
        foreach (var kv in Symbols) d.Symbols[kv.Key] = kv.Value;
        foreach (var kv in Descriptions) d.Descriptions[kv.Key] = kv.Value.ToList();
        foreach (var kv in RungComments) d.RungComments[kv.Key] = kv.Value;
        foreach (var kv in FileNames) d.FileNames[kv.Key] = kv.Value;
        foreach (var kv in DataFileComments) d.DataFileComments[kv.Key] = kv.Value;
        return d;
    }
}

/// <summary>Rss: opened read-only from an RSLogix 500 .RSS (ladder and documentation only; no data values).</summary>
public enum ProgramSourceKind { Slc, BinaryUpload, Rss }

public sealed class LadderProgram
{
    public string? Name { get; set; }
    /// <summary>Processor text as found in the source; null when unknown (binary image).</summary>
    public string? Processor { get; set; }
    /// <summary>Processor chosen by the user (ML1100 or ML1400) when the source does not say; editor setting only.</summary>
    public string? ProcessorOverride { get; set; }
    /// <summary>Full controller catalog number (1766-L32BWAA etc.), from NAME.controller.json or Controller Properties; null when not chosen.</summary>
    public string? ControllerCatalog { get; set; }
    public List<ProgramFile> Files { get; }
    /// <summary>Data table, keyed like T4, B12, O0.</summary>
    public SortedDictionary<string, DataFile> Data { get; }
    public Documentation Docs { get; set; } = new();
    public string Source { get; set; } = "";
    public ProgramSourceKind SourceKind { get; set; }
    public List<string> Notes { get; } = new();
    /// <summary>SLC only: verbatim text before PROJECT (START and SLOT lines), re-emitted on save.</summary>
    public string? SlcHeaderText { get; set; }
    /// <summary>SLC only: DATA sections this port does not parse (kept verbatim, in order).</summary>
    public List<(string Name, string RawBody)> UnparsedDataSections { get; } = new();
    /// <summary>SLC only: original DATA section order.</summary>
    public List<string> DataOrder { get; } = new();
    /// <summary>SLC only: names listed in the PROJECT block (file number to name).</summary>
    public SortedDictionary<int, string> ProjectNames { get; } = new();
    /// <summary>SLC only: rung titles from embedded comment blocks, keyed by (file, rung).</summary>
    public Dictionary<(int File, int Rung), string> RungTitles { get; } = new();
    /// <summary>SLC only: words and raw body of each parsed DATA section as loaded, to re-emit unchanged bodies.</summary>
    public Dictionary<string, (List<int> Words, string RawBody)> DataRaw { get; } = new();
    /// <summary>SLC only: the file text exactly as loaded. Write re-emits each unchanged section from it (SlcSections).</summary>
    public string? SlcOriginalText { get; set; }
    /// <summary>SLC only: fingerprint of each section as generated right after load; a section whose fingerprint is unchanged is written from SlcOriginalText.</summary>
    public Dictionary<string, string>? SlcLoadFingerprints { get; set; }
    /// <summary>SLC only: comment blocks "% TITLE/RUNG DESCRIPTION  ATTACHED TO:OUTPUT" (title, description), keyed by (file, rung).
    /// RSLogix export keeps them after the rung; Logic shows them and keeps them on save.</summary>
    public Dictionary<(int File, int Rung), (string Title, string Description)> OutputComments { get; } = new();
    /// <summary>SLC only: FORCE sections (FORCE O:00, FORCE I:01 ...), parsed, kept on save. See SlcForces.</summary>
    public List<SlcForceSection> ForceSections { get; } = new();
    /// <summary>Data File Properties settings the .SLC cannot carry (debug, scope, protection, description), keyed by file
    /// number; only files the user changed. Saved in NAME.fileprops.json (DataFileSidecar).</summary>
    public Dictionary<int, DataFileAttributes> DataFileAttributes { get; } = new();
    /// <summary>Program File Properties settings the .SLC cannot carry (description, debug, allow online edits), keyed by
    /// program file number; only files the user changed. Saved in NAME.fileprops.json.</summary>
    public Dictionary<int, ProgramFileAttributes> ProgramFileAttributes { get; } = new();
    /// <summary>Save Program As "Revision Note" and "Version" (RSLogix capture 2026-11-24). The .SLC has no
    /// place for them, so they are new fields saved in NAME.fileprops.json. Null when never set.</summary>
    public string? RevisionNote { get; set; }
    public int? RevisionVersion { get; set; }
    /// <summary>Per-slot I: and O: image words from DATA I:n / DATA O:n. Slot 0 also mirrors I1 / O0.
    /// Expansion slots cannot use those keys (I1 is the embedded input file number).</summary>
    public Dictionary<string, List<int>> IoSlotImages { get; } = new(StringComparer.Ordinal);
    /// <summary>Binary only: SYS 0 directory and the pointer map built from it.</summary>
    public List<DirectoryEntry>? Directory { get; set; }
    public AddressMap? AddressMap { get; set; }
    /// <summary>True when S2 was filled with documented 1766-RM001J offline defaults, not a live or exported S file.</summary>
    public bool S2IsOfflineDefault { get; set; }
    /// <summary>Channel 0 / Channel 1 settings edited in Channel Configuration. Null until the window is used or a sidecar is loaded.</summary>
    public ChannelConfig? ChannelConfig { get; set; }
    /// <summary>Folder of the proven 0xA2 upload or backup used as the download base. Null for a plain .SLC.</summary>
    public string? UploadSourceFolder { get; set; }
    /// <summary>What an upload folder or a read-only .RSS holds about the processor name, the I/O slots and the force table, read
    /// only where the field was proven against real files (SourceFacts). Null for an .SLC based project, which carries them in its
    /// own text. Used by Compare; nothing writes it back to the source and Save As does not copy it.</summary>
    public SourceFacts? Facts { get; set; }

    public LadderProgram(string? name, string? processor, IEnumerable<ProgramFile> files, IDictionary<string, DataFile> data)
    {
        Name = name; Processor = processor; Files = files.ToList();
        Data = new SortedDictionary<string, DataFile>(data, StringComparer.Ordinal);
    }

    public ProgramFile File(int n) => Files.First(f => f.Number == n);
    public ProgramFile? FindFile(int n) => Files.FirstOrDefault(f => f.Number == n);

    public int? DataValue(Operand op)
    {
        if (op.Kind == OperandKind.NamedFile)
        {
            // ST words (1766-RM001J Table 141): 42 words per element. M0/M1 have no image in the processor (1747-RM001G E-19).
            if (op.Function != "ST" || op.HashPrefix || op.IsIndirect || op.Bit.HasValue || !Data.TryGetValue("ST" + op.FileNumber, out var sdf)) return null;
            int si = op.Element * 42 + op.Word;
            return si < sdf.Words.Count ? sdf.Words[si] : null;
        }
        if (op.Kind != OperandKind.Address) return null;
        if (op.IsIndirect || op.HashPrefix || op.BitOnly) return null;
        if (!Data.TryGetValue(op.DataKey, out var df)) return null;
        int idx = op.Element * FileTypes.WordsPerElement[op.FileType] + op.Word;
        return idx < df.Words.Count ? df.Words[idx] : null;
    }

    public LadderProgram Clone()
    {
        var p = new LadderProgram(Name, Processor, Files.Select(f => f.Clone()),
                                  Data.ToDictionary(kv => kv.Key, kv => kv.Value.Clone()))
        {
            Docs = Docs.Clone(), Source = Source, SourceKind = SourceKind, SlcHeaderText = SlcHeaderText,
            Directory = Directory, AddressMap = AddressMap, ProcessorOverride = ProcessorOverride, ControllerCatalog = ControllerCatalog,
            S2IsOfflineDefault = S2IsOfflineDefault, ChannelConfig = ChannelConfig?.Clone(),
            UploadSourceFolder = UploadSourceFolder,
            SlcOriginalText = SlcOriginalText, SlcLoadFingerprints = SlcLoadFingerprints,
            RevisionNote = RevisionNote, RevisionVersion = RevisionVersion, Facts = Facts,
        };
        foreach (var kv in OutputComments) p.OutputComments[kv.Key] = kv.Value;
        foreach (var kv in DataFileAttributes) p.DataFileAttributes[kv.Key] = kv.Value;
        foreach (var kv in ProgramFileAttributes) p.ProgramFileAttributes[kv.Key] = kv.Value;
        p.ForceSections.AddRange(ForceSections.Select(f => f with { Words = f.Words.ToList() }));
        p.Notes.AddRange(Notes); p.UnparsedDataSections.AddRange(UnparsedDataSections); p.DataOrder.AddRange(DataOrder);
        foreach (var kv in ProjectNames) p.ProjectNames[kv.Key] = kv.Value;
        foreach (var kv in RungTitles) p.RungTitles[kv.Key] = kv.Value;
        foreach (var kv in DataRaw) p.DataRaw[kv.Key] = kv.Value;
        foreach (var kv in IoSlotImages) p.IoSlotImages[kv.Key] = kv.Value.ToList();
        return p;
    }

    /// <summary>Sync rung comments from Docs into the rungs (after load).</summary>
    public void ApplyDocs()
    {
        foreach (var f in Files)
        {
            if (f.Name is null && Docs.FileNames.TryGetValue(f.Number, out var nm)) f.Name = nm;
            foreach (var r in f.Rungs) r.Comment = Docs.RungComments.TryGetValue((f.Number, r.Number), out var c) ? c : null;
        }
    }
}

/// <summary>Canonical text forms used for model equality checks (port of canon_logic / rung_mnemonic).</summary>
public static class Canon
{
    public static string Element(LadderElement e) => e switch
    {
        Branch b => "BR(" + string.Join("|", b.Legs.Select(l => string.Join(",", l.Select(Element)))) + ")",
        Instruction i => i.Mnemonic + "[" + string.Join(" ", i.Operands.Select(o => o.Text()))
                         + (i.Expression is { } x ? " {" + x + "}" : "") + "]",
        _ => throw new InvalidOperationException(),
    };

    public static string Logic(LadderProgram p)
    {
        var sb = new StringBuilder();
        foreach (var f in p.Files.OrderBy(f => f.Number))
        {
            sb.Append("F").Append(f.Number).Append('{');
            foreach (var r in f.Rungs) sb.Append(r.Number).Append(':').Append(string.Join(",", r.Elements.Select(Element))).Append(';');
            sb.Append('}');
        }
        return sb.ToString();
    }

    /// <summary>SLC style "SOR ... EOR" text; TON/CTU parameters re-expanded from the data table.
    /// An unknown time base prints as None (as the Python model does).</summary>
    public static string RungMnemonic(Rung r, LadderProgram p) => "SOR " + string.Join(" ", Tokens(r.Elements, p)) + " EOR";

    public static List<string> Tokens(IEnumerable<LadderElement> els, LadderProgram p, string unknownTimeBase = "None")
    {
        var o = new List<string>();
        void Emit(LadderElement e)
        {
            if (e is Branch b)
            {
                o.Add("BST");
                for (int i = 0; i < b.Legs.Count; i++) { if (i > 0) o.Add("NXB"); foreach (var x in b.Legs[i]) Emit(x); }
                o.Add("BND"); return;
            }
            var ins = (Instruction)e;
            o.Add(ins.Mnemonic);
            o.AddRange(ins.Operands.Select(x => x.Text()));
            // CPT: the Expression as stored (it carries its own leading and trailing space, so the joined text has the
            // two spaces RSLogix writes: "CPT N7:2  N7:0 + N7:1  EOR").
            if (ins.Mnemonic == "CPT") o.Add(ins.Expression ?? throw new InvalidOperationException("CPT without an Expression"));
            if (ins.Mnemonic is "TON" or "TOF" or "RTO" or "CTU" or "CTD")
            {
                var op = ins.Operands[0];
                var w = p.Data.TryGetValue(op.DataKey, out var df) ? df.ElementWords(op.Element) : Array.Empty<int>();
                string pre = w.Length > 1 ? FileTypes.S16(w[1]).ToString(CultureInfo.InvariantCulture) : "0";
                string acc = w.Length > 2 ? FileTypes.S16(w[2]).ToString(CultureInfo.InvariantCulture) : "0";
                if (ins.Mnemonic is "TON" or "TOF" or "RTO")
                    o.Add(ins.Params.TryGetValue("time_base", out var tb) && tb is not null ? tb : unknownTimeBase);
                o.Add(pre); o.Add(acc);
            }
        }
        foreach (var e in els) Emit(e);
        return o;
    }
}

/// <summary>One FORCE section of an RSLogix .SLC export: "FORCE O:02" then "% ON     OFF  %" and one line per word,
/// "0X0000 0XFFFF % FORCE O:2.0 %". Every sample on hand (8 station SLCs, PanelBuilder demos, 1121 UNTITLED) has
/// ON 0x0000 and OFF 0xFFFF on every word. Reading: ON = bits forced on; OFF = inverted mask of bits forced off
/// (0xFFFF = none). That reading is UNCONFIRMED until an export with a real force is captured.</summary>
public sealed record SlcForceSection(string Name, char Io, int Slot, List<(int Word, int On, int Off)> Words)
{
    public int ForcedOn(int word) => Words.FirstOrDefault(w => w.Word == word).On;
    public int ForcedOff(int word) => Words.Any(w => w.Word == word) ? ~Words.First(w => w.Word == word).Off & 0xFFFF : 0;
    public bool AnyForce => Words.Any(w => w.On != 0 || (w.Off & 0xFFFF) != 0xFFFF);
}
