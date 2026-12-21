using System.Text.Json;

namespace Studio500Emulator.MachineSim;

public enum IoWordKind
{
    /// <summary>Discrete points. Forceable (1763-RM001D lines 1233-1253). PointMask = terminals that exist.</summary>
    Discrete,
    /// <summary>Analog value word. Takes field values; not forceable (1763-RM001D lines 1233-1236 describe discrete forcing only).</summary>
    Analog,
    /// <summary>Word exists in the data file but its meaning is not in the manuals we have. Not written by the sim, not forced.</summary>
    Reserved,
}

public readonly record struct IoWord(IoWordKind Kind, ushort PointMask, int RawMin, int RawMax, string Label)
{
    public static IoWord Discrete(ushort pointMask, string label) => new(IoWordKind.Discrete, pointMask, 0, 0, label);
    public static IoWord Analog(int rawMin, int rawMax, string label) => new(IoWordKind.Analog, 0, rawMin, rawMax, label);
    public static IoWord Reserved(string label) => new(IoWordKind.Reserved, 0, 0, 0, label);
    /// <summary>Analog word whose raw range is not known without the module configuration words: RawMin = RawMax = 0.</summary>
    public static IoWord AnalogUnknownRange(string label) => new(IoWordKind.Analog, 0, 0, 0, label);
    /// <summary>False for an analog word with RawMin = RawMax (range unknown, see KnownModules).</summary>
    public bool RangeKnown => Kind != IoWordKind.Analog || RawMin != RawMax;
}

/// <summary>One 1762 expansion module from the project I/O config. Word kinds come from the project / module manual, not from this host.</summary>
public sealed record ExpansionModule(int Slot, string Catalog, IReadOnlyList<IoWord> Inputs, IReadOnlyList<IoWord> Outputs)
{
    /// <summary>Module with the default words for a known catalog (KnownModules). Throws for an unknown catalog.</summary>
    public static ExpansionModule Known(int slot, string catalog)
    {
        var d = KnownModules.Get(catalog) ?? throw new InvalidDataException($"slot {slot}: {catalog} has no default word map; give its inputs and outputs in ioConfig.");
        return new ExpansionModule(slot, catalog, d.Inputs(slot), d.Outputs(slot));
    }
}

/// <summary>
/// Default word maps for 1762 modules, used when ioConfig omits a module's words.
/// Word counts: the owner's RSLogix export captures/expansion-slots-20261124/SLOTS.SLC lines 5-11
/// (SCAN_IN / SCAN_OUT: base 6/4, 1762-IQ16 1/0, 1762-OB16 0/1, 1762-IT4 6/0, 1762-OF4 2/4).
/// Word meanings: 1763-RM001D (line numbers per module below). Anything the manual marks as status
/// or reserved is Reserved here (the sim does not write it in v1).
/// </summary>
public static class KnownModules
{
    public sealed record Def(string Catalog, int InWords, int OutWords, Func<int, IoWord[]> Inputs, Func<int, IoWord[]> Outputs);

    private static readonly Dictionary<string, Def> Map = new(StringComparer.OrdinalIgnoreCase)
    {
        // 1762-IQ16: one input word, bits 0-15 = terminals 0-15 (1763-RM001D lines 702-705).
        ["1762-IQ16"] = new("1762-IQ16", 1, 0,
            s => new[] { IoWord.Discrete(0xFFFF, $"I:{s}.0 1762-IQ16 DI 0-15") },
            s => Array.Empty<IoWord>()),
        // 1762-OB16: one output word, bits 0-15 = terminals 0-15 (1763-RM001D lines 781-785).
        ["1762-OB16"] = new("1762-OB16", 0, 1,
            s => Array.Empty<IoWord>(),
            s => new[] { IoWord.Discrete(0xFFFF, $"O:{s}.0 1762-OB16 DO 0-15") }),
        // 1762-IT4: words 0-3 analog channel data, words 4-5 open-circuit / status / over- and under-range
        // flags (1763-RM001D lines 1115-1131; 1762-UM002A lines 1477, 1509). The raw range of a channel word
        // depends on that channel's configuration word: data format (bits 14-12) and input type (bits 11-8),
        // 1762-UM002A lines 1656-1725. The emulator does not read configuration words, so the range is unknown:
        // RawMin = RawMax = 0 (the suite's rule). Ranges by format, 1762-UM002A Table 3.1 (lines 1765-1782):
        //   raw/proportional  -32767..+32767 for every type (also lines 1811-1813)
        //   scaled-for-PID    0..+16383 for every type (also lines 1860-1872)
        //   percent range     0..+10000 for every type (also lines 1874-1880)
        //   engineering x1    per type, 0.1 deg or 0.01 mV, e.g. J -2100..+12000 C, K -2700..+13700 C, +/-50 mV -5000..+5000
        //   engineering x10   per type, 1 deg or 0.1 mV, e.g. J -210..+1200 C, K -270..+1370 C, +/-50 mV -500..+500
        // Full per-type table: machine-sim-host-api-notes.md section 9.
        ["1762-IT4"] = new("1762-IT4", 6, 0,
            s => new[]
            {
                IoWord.AnalogUnknownRange($"I:{s}.0 1762-IT4 ch 0 (range set by config word, unknown)"),
                IoWord.AnalogUnknownRange($"I:{s}.1 1762-IT4 ch 1 (range set by config word, unknown)"),
                IoWord.AnalogUnknownRange($"I:{s}.2 1762-IT4 ch 2 (range set by config word, unknown)"),
                IoWord.AnalogUnknownRange($"I:{s}.3 1762-IT4 ch 3 (range set by config word, unknown)"),
                IoWord.Reserved($"I:{s}.4 1762-IT4 status (OC, S)"),
                IoWord.Reserved($"I:{s}.5 1762-IT4 status (U, O)"),
            },
            s => Array.Empty<IoWord>()),
        // 1762-OF4: input words 0-1 are output status (SO, OO, UO), 1763-RM001D lines 975-990;
        // output words 0-3 are channel data, raw/proportional 0 to 32,760 (1763-RM001D lines 1015-1031; bits 0-2 are ignored by the module, lines 1033-1036).
        // Scaled-for-PID (0 to 16,380, RM001D lines 1039-1050) is a module setting; raw/proportional is the default here.
        ["1762-OF4"] = new("1762-OF4", 2, 4,
            s => new[] { IoWord.Reserved($"I:{s}.0 1762-OF4 status (SO)"), IoWord.Reserved($"I:{s}.1 1762-OF4 status (UO, OO)") },
            s => new[]
            {
                IoWord.Analog(0, 32760, $"O:{s}.0 1762-OF4 ch 0"),
                IoWord.Analog(0, 32760, $"O:{s}.1 1762-OF4 ch 1"),
                IoWord.Analog(0, 32760, $"O:{s}.2 1762-OF4 ch 2"),
                IoWord.Analog(0, 32760, $"O:{s}.3 1762-OF4 ch 3"),
            }),

        // ---- 11/24 pass: the other 14 cards Logic 1.4.0 / Studio500.Sim accept. Word counts are inWords / outWords from
        // docs/expansion-module-catalog.json (the team's cited catalog); the cite for each is on its line. No count in the
        // catalog is flagged unknown or conflicting (its "unverified" list covers configWords and bus current only).
        // Discrete masks follow the cited point counts; unused bits are not points.
        // 1762-IA8 and 1762-IQ8: 1 input word, bits 0-7 = terminals 0-7 (1763-RM001D lines 679-699; catalog IA8 / IQ8).
        ["1762-IA8"] = Di("1762-IA8", 0x00FF, "DI 0-7"),
        ["1762-IQ8"] = Di("1762-IQ8", 0x00FF, "DI 0-7"),
        // 1762-IQ32T: 2 input words, word 0 = terminals 0-15, word 1 = 16-31 (1763-RM001D lines 721-737).
        ["1762-IQ32T"] = new("1762-IQ32T", 2, 0,
            s => new[] { IoWord.Discrete(0xFFFF, $"I:{s}.0 1762-IQ32T DI 0-15"), IoWord.Discrete(0xFFFF, $"I:{s}.1 1762-IQ32T DI 16-31") },
            s => Array.Empty<IoWord>()),
        // 1762-OA8, 1762-OB8, 1762-OW8: 1 output word, bits 0-7 = terminals 0-7 (1763-RM001D lines 766-778).
        ["1762-OA8"] = Do("1762-OA8", 0x00FF, "DO 0-7"),
        ["1762-OB8"] = Do("1762-OB8", 0x00FF, "DO 0-7"),
        ["1762-OW8"] = Do("1762-OW8", 0x00FF, "DO 0-7"),
        // 1762-OW16: 1 output word, bits 0-15 = terminals 0-15 (1763-RM001D lines 781-796, same page as OB16).
        ["1762-OW16"] = Do("1762-OW16", 0xFFFF, "DO 0-15"),
        // 1762-OB32T and 1762-OV32T: 2 output words, word 0 = terminals 0-15, word 1 = 16-31 (1763-RM001D lines 800-816).
        ["1762-OB32T"] = new("1762-OB32T", 0, 2, s => Array.Empty<IoWord>(),
            s => new[] { IoWord.Discrete(0xFFFF, $"O:{s}.0 1762-OB32T DO 0-15"), IoWord.Discrete(0xFFFF, $"O:{s}.1 1762-OB32T DO 16-31") }),
        ["1762-OV32T"] = new("1762-OV32T", 0, 2, s => Array.Empty<IoWord>(),
            s => new[] { IoWord.Discrete(0xFFFF, $"O:{s}.0 1762-OV32T DO 0-15"), IoWord.Discrete(0xFFFF, $"O:{s}.1 1762-OV32T DO 16-31") }),
        // 1762-OX6I: 1 output word, bits 0-5 = terminals 0-5 (1763-RM001D lines 740-755).
        ["1762-OX6I"] = Do("1762-OX6I", 0x003F, "DO 0-5"),
        // 1762-IQ8OW6: 1 input word bits 0-7 (1763-RM001D lines 679-699) and 1 output word bits 0-5 (lines 740-755).
        ["1762-IQ8OW6"] = new("1762-IQ8OW6", 1, 1,
            s => new[] { IoWord.Discrete(0x00FF, $"I:{s}.0 1762-IQ8OW6 DI 0-7") },
            s => new[] { IoWord.Discrete(0x003F, $"O:{s}.0 1762-IQ8OW6 DO 0-5") }),
        // 1762-IF4: 7 input words, no outputs (1762-IN012D lines 622-634). Words 0-3 channel data; the module is set to
        // raw/proportional or scaled-for-PID per channel (IN012D line 624; configuration word bits 14-12, lines 672-681),
        // and voltage -10..+10 V or current 4..20 mA (bits 11-8, lines 683-691). IN012D gives no counts per format, so
        // the range is unknown. Word 4 general status S0-S3, word 5 over/under flags, word 6 reserved: all Reserved.
        ["1762-IF4"] = new("1762-IF4", 7, 0,
            s => Enumerable.Range(0, 4).Select(w => IoWord.AnalogUnknownRange($"I:{s}.{w} 1762-IF4 ch {w} (range set by config word, unknown)"))
                .Append(IoWord.Reserved($"I:{s}.4 1762-IF4 status S0-S3"))
                .Append(IoWord.Reserved($"I:{s}.5 1762-IF4 over/under-range O0-O3, U0-U3"))
                .Append(IoWord.Reserved($"I:{s}.6 1762-IF4 reserved")).ToArray(),
            s => Array.Empty<IoWord>()),
        // 1762-IF2OF2: 6 input words and 2 output words (1762-IN005C lines 787-873). Input words 0-1 and output words
        // 0-1 are channel data whose range depends on the configured format (IN005C lines 788-789; data format bits 14-12, line 921):
        // raw/proportional 0..32760, scaled-for-PID 0..16380 (input lines 800-801 and 826-827, output lines 860-861 and 871-872).
        // Input words 2-3 reserved, word 4 status SI/SO, word 5 over/under flags: Reserved.
        ["1762-IF2OF2"] = new("1762-IF2OF2", 6, 2,
            s => new[]
            {
                IoWord.AnalogUnknownRange($"I:{s}.0 1762-IF2OF2 in ch 0 (0..32760 raw or 0..16380 PID, set by config word)"),
                IoWord.AnalogUnknownRange($"I:{s}.1 1762-IF2OF2 in ch 1 (0..32760 raw or 0..16380 PID, set by config word)"),
                IoWord.Reserved($"I:{s}.2 1762-IF2OF2 reserved"),
                IoWord.Reserved($"I:{s}.3 1762-IF2OF2 reserved"),
                IoWord.Reserved($"I:{s}.4 1762-IF2OF2 status SI0-SI1, SO0-SO1"),
                IoWord.Reserved($"I:{s}.5 1762-IF2OF2 over/under-range"),
            },
            s => new[]
            {
                IoWord.AnalogUnknownRange($"O:{s}.0 1762-IF2OF2 out ch 0 (0..32760 raw or 0..16380 PID, set by config word)"),
                IoWord.AnalogUnknownRange($"O:{s}.1 1762-IF2OF2 out ch 1 (0..32760 raw or 0..16380 PID, set by config word)"),
            }),
        // 1762-IR4: 6 input words, no outputs (1762-UM003A lines 1607-1623 and Table 3.1 lines 1679-1688). Words 0-3
        // channel data, range set by the channel configuration word (data format bits 12-14, lines 1980-1984; ranges
        // UM003A Table 3.5 lines 2011-2026, tabled in machine-sim-host-api-notes.md section 9). Word 4 OC and status,
        // word 5 over/under flags: Reserved.
        ["1762-IR4"] = new("1762-IR4", 6, 0,
            s => Enumerable.Range(0, 4).Select(w => IoWord.AnalogUnknownRange($"I:{s}.{w} 1762-IR4 ch {w} (range set by config word, unknown)"))
                .Append(IoWord.Reserved($"I:{s}.4 1762-IR4 status OC0-OC3, S0-S3"))
                .Append(IoWord.Reserved($"I:{s}.5 1762-IR4 over/under-range O0-O3, U0-U3")).ToArray(),
            s => Array.Empty<IoWord>()),
    };

    private static Def Di(string cat, ushort mask, string what)
        => new(cat, 1, 0, s => new[] { IoWord.Discrete(mask, $"I:{s}.0 {cat} {what}") }, s => Array.Empty<IoWord>());

    private static Def Do(string cat, ushort mask, string what)
        => new(cat, 0, 1, s => Array.Empty<IoWord>(), s => new[] { IoWord.Discrete(mask, $"O:{s}.0 {cat} {what}") });

    public static Def? Get(string? catalog) => catalog is not null && Map.TryGetValue(catalog.Trim(), out var d) ? d : null;
    public static IReadOnlyCollection<string> Catalogs => Map.Keys;
}

/// <summary>
/// I: and O: word layout for one controller: embedded slot 0 plus expansion slots in slot order.
/// The flat word index (embedded words, then slot 1, then slot 2, ...) is only the index into the
/// field image and IPhysicalOutputs. It is NOT a data-file offset: each slot is its own data area,
/// I:slot.word / O:slot.word, and a slot with no words in a direction has none there (the owner's RSLogix
/// export, captures/expansion-slots-20261124/SLOTS.SLC: SLOT lines 5-11, DATA I:0, I:1, I:3, I:4 and
/// O:0, O:2, O:4). InputMap / OutputMap give (slot, word) for each flat index; the input scan and
/// physical outputs address the data table as element = slot, sub = word (DataTableImage expansion slots).
/// Slot 0 is the I1 / O0 file as before (I:0.4 = sub 4).
/// </summary>
public sealed class IoLayout
{
    /// <summary>1763-UM001G line 500 and 1763-RM001D line 645: up to four 1762 expansion modules. Slots 1-4 (RM001D line 1192).</summary>
    public const int MaxExpansion1100 = 4;

    /// <summary>
    /// Embedded analog raw range 0 to 1023: 1763-UM001G lines 5983-5987 ("Type of data 10-bit unsigned integer",
    /// "Input coding (0...10.0V DC, - 1 LSB) 0...+1,023") and 1763-RM001D lines 1402-1416 (10V/1023 x input value).
    /// The nominal transfer table N = Vin x 1023/10 (0 V = 0, 5 V = 512, 10 V = 1023) is RM001D lines 1391-1398.
    /// </summary>
    public const int Embedded1100AnalogRawMin = 0;
    public const int Embedded1100AnalogRawMax = 1023;

    public string Catalog { get; }
    public IReadOnlyList<ExpansionModule> Expansion { get; }
    public IoWord[] Inputs { get; }
    public IoWord[] Outputs { get; }
    /// <summary>Per flat word: slot number and word within the slot.</summary>
    public (int Slot, int Word)[] InputMap { get; }
    public (int Slot, int Word)[] OutputMap { get; }

    public int InputWordCount => Inputs.Length;
    public int OutputWordCount => Outputs.Length;
    /// <summary>Slot 0 (embedded) word counts: the size of data files I1 / O0.</summary>
    public int EmbeddedInputWords => InputMap.Count(m => m.Slot == 0);
    public int EmbeddedOutputWords => OutputMap.Count(m => m.Slot == 0);
    /// <summary>"1763" (MicroLogix 1100) or "1766" (MicroLogix 1400, Ml1400Model, UNVERIFIED).</summary>
    public string Family => Ml1400Model.IsFamily(Catalog) ? Ml1400Model.Family : "1763";
    public bool IsUnverified1400 => Family == Ml1400Model.Family;
    public int MaxExpansion => IsUnverified1400 ? Ml1400Model.MaxExpansion : MaxExpansion1100;

    private IoLayout(string catalog, IReadOnlyList<ExpansionModule> expansion, List<IoWord> ins, List<(int, int)> inMap, List<IoWord> outs, List<(int, int)> outMap)
    {
        Catalog = catalog;
        Expansion = expansion;
        Inputs = ins.ToArray();
        Outputs = outs.ToArray();
        InputMap = inMap.ToArray();
        OutputMap = outMap.ToArray();
    }

    /// <summary>Default for this emulator: the bench controller, 1763-L16BWA (README), no expansion.</summary>
    public static IoLayout Default1100 => _default ??= ForCatalog("1763-L16BWA", null);
    private static IoLayout? _default;

    /// <summary>
    /// Build the layout from the full catalog number plus the project's expansion modules.
    /// 1763-L16 catalogs are the default model. 1766-L32 (ML1400) is refused unless allowUnverified1400 is set
    /// (Ml1400Model, 11/24: build it labelled UNVERIFIED). Without the flag the old refusal
    /// stands, so callers that never opt in behave exactly as before.
    /// </summary>
    public static IoLayout ForCatalog(string catalog, IReadOnlyList<ExpansionModule>? expansion, bool allowUnverified1400 = false)
    {
        if (string.IsNullOrWhiteSpace(catalog)) throw new ArgumentException("catalog number is required");
        string cat = catalog.Trim().ToUpperInvariant();
        (IoWord[] In, IoWord[] Out) emb;
        bool is1400 = cat.StartsWith("1766-", StringComparison.Ordinal);
        if (is1400)
        {
            if (!allowUnverified1400)
                throw new NotSupportedException(catalog + ": MicroLogix 1400 needs the 1766 emulator model. Select it with --catalog 1766-L32xxx (Ml1400Model, UNVERIFIED).");
            if (!Ml1400Model.IsKnownCatalog(cat))
                throw new NotSupportedException(catalog + ": not a 1766-L32 catalog in 1766-RM001J Table 1 lines 847-874 (" + string.Join(", ", Ml1400Model.Catalogs) + ").");
            emb = Ml1400Model.Embedded(cat);
        }
        else if (!Embedded1100.TryGetValue(cat, out emb))
            throw new NotSupportedException(catalog + ": not a 1763-L16 catalog this emulator knows (1763-L16AWA, BWA, BBB, DWD per 1763-RM001D lines 594-610).");

        int maxExp = is1400 ? Ml1400Model.MaxExpansion : MaxExpansion1100;
        var mods = (expansion ?? Array.Empty<ExpansionModule>()).OrderBy(m => m.Slot).ToList();
        if (mods.Count > maxExp)
            throw new InvalidDataException(is1400
                ? $"{mods.Count} expansion modules; the MicroLogix 1400 takes at most {maxExp} (1766-UM001P lines 616-618)."
                : $"{mods.Count} expansion modules; the MicroLogix 1100 takes at most {MaxExpansion1100} (1763-UM001G line 500).");
        for (int i = 0; i < mods.Count; i++)
        {
            if (mods[i].Slot != i + 1)
                throw new InvalidDataException(is1400
                    ? $"expansion slots must be 1..{mods.Count} with no gaps (1766-RM001J lines 900-901, slots 1 through 7 counted from left to right); got slot {mods[i].Slot}."
                    : $"expansion slots must be 1..{mods.Count} with no gaps (1763-RM001D lines 654-656, slots 1 through 4 counted from left to right); got slot {mods[i].Slot}.");
            if (mods[i].Inputs.Count > 256 || mods[i].Outputs.Count > 256)
                throw new InvalidDataException(is1400
                    ? $"slot {mods[i].Slot}: word number range is 0 to 255 (1766-RM001J Table 8 line 1360)."
                    : $"slot {mods[i].Slot}: word number range is 0 to 255 (1763-RM001D line 1196).");
        }

        var ins = new List<IoWord>(); var inMap = new List<(int, int)>();
        var outs = new List<IoWord>(); var outMap = new List<(int, int)>();
        for (int w = 0; w < emb.In.Length; w++) { ins.Add(emb.In[w]); inMap.Add((0, w)); }
        for (int w = 0; w < emb.Out.Length; w++) { outs.Add(emb.Out[w]); outMap.Add((0, w)); }
        foreach (var m in mods)
        {
            for (int w = 0; w < m.Inputs.Count; w++) { ins.Add(m.Inputs[w]); inMap.Add((m.Slot, w)); }
            for (int w = 0; w < m.Outputs.Count; w++) { outs.Add(m.Outputs[w]); outMap.Add((m.Slot, w)); }
        }
        return new IoLayout(is1400 ? cat : catalog.Trim(), mods, ins, inMap, outs, outMap);
    }

    public int InputIndex(int slot, int word) => Find(InputMap, slot, word);
    public int OutputIndex(int slot, int word) => Find(OutputMap, slot, word);

    private static int Find((int Slot, int Word)[] map, int slot, int word)
    {
        for (int i = 0; i < map.Length; i++)
            if (map[i].Slot == slot && map[i].Word == word) return i;
        return -1;
    }

    // ---- 1763-L16 embedded I/O ----
    // Points: 10 inputs (word 0 bits 0-9) and 6 outputs (word 0 bits 0-5): 1763-RM001D lines 594-610,
    // 1763-UM001G lines 420, 456-472 (spec section 9 table). Bit numbering follows the terminal labels
    // I/0..I/9 (1763-UM001G line 1601).
    // Word counts: I1 = 12 bytes (6 words), O0 = 8 bytes (4 words), from the BENCH_R0 upload
    // (captures/pccc-decode.md, BenchFiles.I1Bytes / O0Bytes). Analog inputs are input words 4 and 5
    // (word 4 = channel 0, word 5 = channel 1): 1763-RM001D lines 1309-1313. No embedded analog outputs.
    // TODO: meaning of I:0.1-I:0.3 and O:0.1-O:0.3 is not in our manuals; they are Reserved here.
    // 1763-L16BBB: 2 relay, 2 FET, 2 high-speed FET outputs (RM001D 603-608), still 6 points in word 0.
    private static readonly (IoWord[] In, IoWord[] Out) L16 = (
        new[]
        {
            IoWord.Discrete(0x03FF, "I:0.0 embedded DI 0-9"),
            IoWord.Reserved("I:0.1 (TODO: not in manuals)"),
            IoWord.Reserved("I:0.2 (TODO: not in manuals)"),
            IoWord.Reserved("I:0.3 (TODO: not in manuals)"),
            IoWord.Analog(Embedded1100AnalogRawMin, Embedded1100AnalogRawMax, "I:0.4 embedded AI channel 0"),
            IoWord.Analog(Embedded1100AnalogRawMin, Embedded1100AnalogRawMax, "I:0.5 embedded AI channel 1"),
        },
        new[]
        {
            IoWord.Discrete(0x003F, "O:0.0 embedded DO 0-5"),
            IoWord.Reserved("O:0.1 (TODO: not in manuals)"),
            IoWord.Reserved("O:0.2 (TODO: not in manuals)"),
            IoWord.Reserved("O:0.3 (TODO: not in manuals)"),
        });

    private static readonly Dictionary<string, (IoWord[] In, IoWord[] Out)> Embedded1100 = new(StringComparer.Ordinal)
    {
        ["1763-L16AWA"] = L16,
        ["1763-L16BWA"] = L16,
        ["1763-L16BBB"] = L16,
        ["1763-L16DWD"] = L16,
    };

    // ---- JSON form (for --io-config and tests) ----
    // A module may omit "inputs" / "outputs" when its catalog is in KnownModules (word counts from SLOTS.SLC).
    // {"catalog":"1763-L16BWA","modules":[{"slot":1,"catalog":"1762-IQ8",
    //   "inputs":[{"kind":"discrete","mask":255}],"outputs":[]}]}
    // analog word: {"kind":"analog","rawMin":0,"rawMax":4095}; reserved word: {"kind":"reserved"}
    public static IoLayout FromJson(string json, bool allowUnverified1400 = false)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        string catalog = root.TryGetProperty("catalog", out var c) ? c.GetString() ?? "" : "";
        var mods = new List<ExpansionModule>();
        if (root.TryGetProperty("modules", out var ms) && ms.ValueKind == JsonValueKind.Array)
        {
            foreach (var m in ms.EnumerateArray())
            {
                int slot = m.GetProperty("slot").GetInt32();
                string mc = m.TryGetProperty("catalog", out var mcat) ? mcat.GetString() ?? "" : "";
                bool hasIn = m.TryGetProperty("inputs", out _), hasOut = m.TryGetProperty("outputs", out _);
                var known = KnownModules.Get(mc);
                if ((!hasIn || !hasOut) && known is null)
                    throw new InvalidDataException($"slot {slot}: {mc} has no default word map; give its inputs and outputs in ioConfig.");
                var ins = hasIn ? Words(m, "inputs", slot, "I") : known!.Inputs(slot).ToList();
                var outs = hasOut ? Words(m, "outputs", slot, "O") : known!.Outputs(slot).ToList();
                mods.Add(new ExpansionModule(slot, mc, ins, outs));
            }
        }
        return ForCatalog(catalog, mods, allowUnverified1400);
    }

    private static List<IoWord> Words(JsonElement m, string name, int slot, string letter)
    {
        var list = new List<IoWord>();
        if (!m.TryGetProperty(name, out var arr) || arr.ValueKind != JsonValueKind.Array) return list;
        int w = 0;
        foreach (var e in arr.EnumerateArray())
        {
            string kind = e.TryGetProperty("kind", out var k) ? k.GetString() ?? "" : "";
            string label = $"{letter}:{slot}.{w}";
            list.Add(kind switch
            {
                "discrete" => IoWord.Discrete((ushort)(e.TryGetProperty("mask", out var mk) ? mk.GetInt32() : 0xFFFF), label),
                "analog" => IoWord.Analog(e.GetProperty("rawMin").GetInt32(), e.GetProperty("rawMax").GetInt32(), label),
                "reserved" => IoWord.Reserved(label),
                _ => throw new InvalidDataException($"{label}: kind must be discrete, analog or reserved"),
            });
            w++;
        }
        return list;
    }
}
