// Copyright (c) Bartlow Enterprises. All rights reserved.
// Per-catalog I/O layout for the validator and address picker (spec sections 7.5, 9, 9a).
// Same word model and JSON form as the team's Studio500Emulator.MachineSim.IoLayout so both sides agree.
// Every count and range below is from the manuals; anything not in them is Reserved (never written).
using System.Text.Json;

namespace Studio500.Sim;

public enum SimWordKind { Discrete, Analog, Reserved }

/// <summary>One I: or O: word. PointMask = terminals that exist (discrete). RawMin/RawMax = channel raw range (analog).</summary>
public readonly record struct SimIoWord(SimWordKind Kind, ushort PointMask, int RawMin, int RawMax, string Label)
{
    public static SimIoWord Discrete(ushort mask, string label) => new(SimWordKind.Discrete, mask, 0, 0, label);
    public static SimIoWord Analog(int min, int max, string label) => new(SimWordKind.Analog, 0, min, max, label);
    public static SimIoWord Reserved(string label) => new(SimWordKind.Reserved, 0, 0, 0, label);
    /// <summary>Analog word whose raw range is not known without the module configuration words: RawMin = RawMax = 0.
    /// Same meaning as the team's IoWord.AnalogUnknownRange (emulator IoLayout.cs, 11/24 9:48).</summary>
    public static SimIoWord AnalogUnknownRange(string label) => new(SimWordKind.Analog, 0, 0, 0, label);
    /// <summary>False for an analog word with RawMin = RawMax (range unknown). Same rule as the team's IoWord.RangeKnown.
    /// The sim never drives such a word and the dropdown shows it as "range unknown".</summary>
    public bool RangeKnown => Kind != SimWordKind.Analog || RawMin != RawMax;
}

/// <summary>
/// One expansion module from the project ioConfig. Inputs/Outputs null = take the word list from the module catalog
/// (SimModuleCatalog). When given, the counts must equal the catalog's SCAN_IN / SCAN_OUT; the kinds given override
/// the catalog defaults (project config, for example a raw range taken from the module manual).
/// </summary>
public sealed record SimExpansionModule(int Slot, string Catalog, IReadOnlyList<SimIoWord>? Inputs = null, IReadOnlyList<SimIoWord>? Outputs = null);

/// <summary>A 1762 module the Sim knows. Word counts come from a project capture; words with no manual meaning are Reserved.</summary>
public sealed record SimModuleSpec(string Catalog, string Description, SimIoWord[] Inputs, SimIoWord[] Outputs, string Source);

/// <summary>
/// Known 1762 expansion modules. Word counts (SCAN_IN / SCAN_OUT) are from the owner's RSLogix 500 test project
/// captures/expansion-slots-20261124/SLOTS.SLC lines 7-12 (DATA I:/O: files lines 71-91, FORCE tables 237-286).
/// Word meanings are from 1763-RM001D (lines per module below). Unknown catalogs are refused: word counts are
/// never guessed. Status words are Reserved (the sim does not write them in v1). An analog word whose raw range
/// depends on a module setting our manuals do not give has rawMin = rawMax = 0 (unknown): the validator refuses
/// to drive it until the project ioConfig states the range.
/// </summary>
public static class SimModuleCatalog
{
    static SimIoWord R(string what) => SimIoWord.Reserved(what);
    public static readonly IReadOnlyDictionary<string, SimModuleSpec> Modules;

    static readonly Dictionary<string, SimModuleSpec> Seed = new Dictionary<string, SimModuleSpec>(StringComparer.OrdinalIgnoreCase)
    {
        // SLOTS.SLC line 7: SLOT 1 1762-IQ16 "16-Input 10/30 VDC" SCAN_IN 1 SCAN_OUT 0.
        // 1763-RM001D lines 705-706: bit positions 0 through 15 = input terminals 0 through 15.
        ["1762-IQ16"] = new("1762-IQ16", "16-Input 10/30 VDC", new[] { SimIoWord.Discrete(0xFFFF, "DI 0-15") }, Array.Empty<SimIoWord>(), "SLOTS.SLC line 7"),
        // SLOTS.SLC line 8: SLOT 2 1762-OB16 SCAN_IN 0 SCAN_OUT 1, so no I:2 file.
        // 1763-RM001D line 785: bit positions 0 through 15 = output terminals 0 through 15.
        ["1762-OB16"] = new("1762-OB16", "16-Output (TRANS-SRC) 10/50 VDC", Array.Empty<SimIoWord>(), new[] { SimIoWord.Discrete(0xFFFF, "DO 0-15") }, "SLOTS.SLC line 8"),
        // SLOTS.SLC line 9: SLOT 3 1762-IT4 SCAN_IN 6 SCAN_OUT 0. 1763-RM001D lines 1115-1135: words 0-3 analog
        // channel data, word 4 open-circuit + status bits, word 5 over/under-range bits. The raw range depends on the
        // thermocouple type and data format (1762-UM002, not in our library): unknown here.
        ["1762-IT4"] = new("1762-IT4", "4-Channel Thermocouple Input Module",
            Enumerable.Range(0, 4).Select(w => SimIoWord.AnalogUnknownRange($"ch {w} data (raw range per module config, not in our manuals)"))
                .Append(R("status: open-circuit OC0-OC4, status S0-S4 (RM001D lines 1124-1135)"))
                .Append(R("status: over/under-range O0-O4, U0-U4 (RM001D lines 1124-1135)")).ToArray(),
            Array.Empty<SimIoWord>(), "SLOTS.SLC line 9"),
        // SLOTS.SLC line 11: SLOT 4 1762-OF4 SCAN_IN 2 SCAN_OUT 4. Note the 2 input words: output status
        // (1763-RM001D lines 975-990: word 0 SO0-SO3, word 1 OO0-OO3 / UO0-UO3). Output words 0-3 channel data,
        // raw/proportional 0 to 32,760 (lines 1017-1031); scaled-for-PID 0 to 16,380 (lines 1039-1050) is a module setting.
        ["1762-OF4"] = new("1762-OF4", "4-Channel Analog I/V Output Module",
            new[] { R("status SO0-SO3 (RM001D lines 975-990)"), R("status OO0-OO3, UO0-UO3 (RM001D lines 975-990)") },
            Enumerable.Range(0, 4).Select(w => SimIoWord.Analog(0, 32760, $"ch {w} data, raw/proportional 0 to 32,760 (RM001D line 1028)")).ToArray(),
            "SLOTS.SLC line 11"),
    };

    static SimModuleCatalog()
    {
        var d = new Dictionary<string, SimModuleSpec>(Seed, StringComparer.OrdinalIgnoreCase);
        ExpandFromCatalog(d);
        Modules = d;
    }

    /// <summary>
    /// Add every remaining 1762 catalog from the team's cited expansion-module-catalog.json.
    /// Word counts come from inWords/outWords. Discrete point masks come from the catalog point counts.
    /// Analog channel ranges stay unknown unless already cited in Seed (the original four modules).
    /// Status and leftover words are Reserved. Word counts are never guessed.
    /// </summary>
    static void ExpandFromCatalog(Dictionary<string, SimModuleSpec> d)
    {
        if (!Studio500.Expansion.ExpansionCatalog.TryLoad(out var cat, out _)) return;
        foreach (var m in cat.Modules)
        {
            if (d.ContainsKey(m.Catalog)) continue;
            d[m.Catalog] = FromCatalogModule(m);
        }
    }

    static SimModuleSpec FromCatalogModule(Studio500.Expansion.ExpansionModule m)
    {
        bool analogish = m.Type is "AI" or "AO" or "RTD" or "thermocouple"
            || (m.AnalogInputs is > 0) || (m.AnalogOutputs is > 0) || (m.Channels is > 0 && m.Type is not "DI" and not "DO");
        var ins = new List<SimIoWord>();
        var outs = new List<SimIoWord>();
        if (analogish)
        {
            int inCh = m.AnalogInputs ?? (m.Type is "AO" ? 0 : m.Channels ?? 0);
            int outCh = m.AnalogOutputs ?? (m.Type is "AI" or "RTD" or "thermocouple" ? 0 : m.Channels ?? 0);
            for (int i = 0; i < m.InWords; i++)
                ins.Add(i < inCh
                    ? SimIoWord.AnalogUnknownRange($"ch {i} data (raw range per module config, not cited as a single range)")
                    : R("status or reserved (catalog layout)"));
            for (int i = 0; i < m.OutWords; i++)
                outs.Add(i < outCh
                    ? SimIoWord.AnalogUnknownRange($"ch {i} data (raw range per module config, not cited as a single range)")
                    : R("status or reserved (catalog layout)"));
        }
        else
        {
            // Discrete (and the discrete combo 1762-IQ8OW6). Masks from cited point counts.
            AddDiscrete(ins, m.InWords, m.PointsIn, "DI");
            AddDiscrete(outs, m.OutWords, m.PointsOut, "DO");
        }
        string src = m.Sources.Count > 0 ? string.Join("; ", m.Sources) : "expansion-module-catalog.json";
        return new SimModuleSpec(m.Catalog, m.Description, ins.ToArray(), outs.ToArray(), src);
    }

    static void AddDiscrete(List<SimIoWord> list, int wordCount, int? points, string label)
    {
        if (wordCount <= 0) return;
        int pts = points ?? (wordCount * 16);
        for (int w = 0; w < wordCount; w++)
        {
            int start = w * 16;
            int remain = Math.Max(0, pts - start);
            int bits = Math.Min(16, remain);
            ushort mask = bits >= 16 ? (ushort)0xFFFF : (ushort)((1 << Math.Max(bits, 0)) - 1);
            int last = start + Math.Max(bits, 1) - 1;
            list.Add(SimIoWord.Discrete(mask, $"{label} {start}-{last}"));
        }
    }

    public static bool TryGet(string? catalog, out SimModuleSpec spec) { spec = null!; return catalog is not null && Modules.TryGetValue(catalog.Trim(), out spec!); }
}

/// <summary>One configured slot. Slot 0 = embedded. A direction with 0 words has no file (no I:s / O:s data).</summary>
public sealed record SimSlotInfo(int Slot, string Catalog, string Description, int InputWords, int OutputWords);

/// <summary>A point the address picker can offer.</summary>
public sealed record SimIoPoint(string Address, bool IsInput, SimWordKind Kind, int FlatWord, int Bit, string Label, int Slot = 0, int SlotWord = 0, bool RangeKnown = true)
{
    public bool IsBit => Bit >= 0;
}

public sealed class SimIoLayout
{
    /// <summary>1763-UM001G lines 499-500: up to four 1762 expansion I/O modules on the MicroLogix 1100.</summary>
    public const int MaxExpansion1100 = 4;

    /// <summary>
    /// Embedded 1100 analog raw range 0 to 1023: 1763-UM001G lines 5983-5987 ("Type of data 10-bit unsigned integer",
    /// "Input coding (0...10.0V DC, - 1 LSB) 0...+1,023") and 1763-RM001D lines 1402-1416 (10V/1023 x input value).
    /// </summary>
    public const int Embedded1100AnalogRawMin = 0, Embedded1100AnalogRawMax = 1023;

    /// <summary>1763-RM001D lines 1186-1196: I:s.w/b, slot 0 embedded, expansion slots 1 to 4 on the 1100, word 0 to 255, bit 0 to 15.</summary>
    public const int MaxSlot1100 = 4;

    public string Catalog { get; }
    public IReadOnlyList<SimExpansionModule> Expansion { get; }
    /// <summary>Slot 0 plus each configured expansion slot, in slot order.</summary>
    public IReadOnlyList<SimSlotInfo> Slots { get; }
    public SimSlotInfo? Slot(int slot) => Slots.FirstOrDefault(s => s.Slot == slot);
    public SimIoWord[] Inputs { get; }
    public SimIoWord[] Outputs { get; }
    public (int Slot, int Word)[] InputMap { get; }
    public (int Slot, int Word)[] OutputMap { get; }

    private SimIoLayout(string catalog, IReadOnlyList<SimExpansionModule> exp, IReadOnlyList<SimSlotInfo> slots, List<SimIoWord> ins, List<(int, int)> inMap, List<SimIoWord> outs, List<(int, int)> outMap)
    {
        Catalog = catalog; Expansion = exp; Slots = slots;
        Inputs = ins.ToArray(); Outputs = outs.ToArray(); InputMap = inMap.ToArray(); OutputMap = outMap.ToArray();
    }

    // 1763-L16 embedded I/O (spec section 9 table):
    // - 10 digital inputs, 6 digital outputs, 2 analog inputs: 1763-UM001G lines 420, 456-472; terminals I/0..I/9 (line 1601).
    // - Analog inputs are input words 4 and 5 (word 4 = channel 0, word 5 = channel 1): 1763-RM001D lines 1309-1313.
    // - Slot 0 SCAN_IN 6 SCAN_OUT 4 in SLOTS.SLC line 5 (DATA I:0 6 words line 82, O:0 4 words line 72).
    // - I1 is 6 words and O0 is 4 words in the BENCH_R0 upload (captures/pccc-decode.md). Words 1-3 are not
    //   described in our manuals, so they are Reserved and the sim never writes them.
    // - No embedded analog outputs on the 1100 (1763-UM001G line 420 lists none).
    private static (SimIoWord[] In, SimIoWord[] Out) L16() => (
        new[]
        {
            SimIoWord.Discrete(0x03FF, "I:0.0 embedded DI 0-9"),
            SimIoWord.Reserved("I:0.1 (not in manuals)"),
            SimIoWord.Reserved("I:0.2 (not in manuals)"),
            SimIoWord.Reserved("I:0.3 (not in manuals)"),
            SimIoWord.Analog(Embedded1100AnalogRawMin, Embedded1100AnalogRawMax, "I:0.4 embedded AI channel 0 (input word 4)"),
            SimIoWord.Analog(Embedded1100AnalogRawMin, Embedded1100AnalogRawMax, "I:0.5 embedded AI channel 1 (input word 5)"),
        },
        new[]
        {
            SimIoWord.Discrete(0x003F, "O:0.0 embedded DO 0-5"),
            SimIoWord.Reserved("O:0.1 (not in manuals)"),
            SimIoWord.Reserved("O:0.2 (not in manuals)"),
            SimIoWord.Reserved("O:0.3 (not in manuals)"),
        });

    public static readonly string[] Catalogs1100 = { "1763-L16AWA", "1763-L16BWA", "1763-L16BBB", "1763-L16DWD" };

    // ---- MicroLogix 1400 (1766-L32) ----
    /// <summary>1766-UM001P line 616 and 1766-RM001J lines 894-895: up to seven 1762 expansion I/O modules on the MicroLogix 1400.</summary>
    public const int MaxExpansion1400 = 7;
    /// <summary>1766-RM001J lines 900 and 1357: expansion I/O is addressed as slots 1 to 7, embedded I/O is slot 0.</summary>
    public const int MaxSlot1400 = 7;
    /// <summary>
    /// Embedded 1400 analog raw range 0 to 4095, inputs and outputs: 1766-UM001P lines 6568-6570 ("12-bit unsigned integer",
    /// "Input coding ... 0...4095") and 6592-6596 ("Output coding (0...10V DC) 0...4095"); 1766-RM001J lines 1492-1506 (N = Vin x 4095/10)
    /// and 1526-1527 (10V x output value / 4095).
    /// </summary>
    public const int Embedded1400AnalogRawMin = 0, Embedded1400AnalogRawMax = 4095;
    /// <summary>1766-UM001P lines 512-514 and 560-580, 1766-RM001J lines 846-873: 20 DI and 12 DO on every 1766-L32; no embedded analog.</summary>
    public static readonly string[] Catalogs1400 = { "1766-L32BWA", "1766-L32AWA", "1766-L32BXB" };
    /// <summary>Same lines: the three "A" catalogs add 4 analog inputs and 2 analog outputs (0 to 10V DC).</summary>
    public static readonly string[] Catalogs1400Analog = { "1766-L32BWAA", "1766-L32AWAA", "1766-L32BXBA" };

    // 1766-L32 embedded I/O (spec section 9 table):
    // - 20 DI, 12 DO; 4 AI and 2 AO on the A catalogs: 1766-UM001P lines 512-514, 560-580; 1766-RM001J lines 846-873.
    // - Terminals I/0..I/19 and O/0..O/11: 1766-UM001P Figures 13-15 (lines 1792-1900) and lines 2241-2246, 2278.
    // - Bit numbers are 0 to 15 in a word, and the word delimiter is required "if the discrete bit number is above 15"
    //   (1766-RM001J lines 1358-1362; I:0/15 is word 0 bit 15, lines 1373-1374). So terminals I/16..I/19 are I:0.1/0..I:0.1/3.
    //   That word 1 placement follows from those lines; it is not printed as a table, so docs/ml1400-model-sim-side.md
    // lists it as a point to confirm on the team's 1766 model.
    // - Analog inputs are input words 4 to 7 (word 4 = channel 0 ... word 7 = channel 3): 1766-RM001J lines 1450-1451.
    // - Analog outputs are output words 4 and 5 (word 4 = channel 0, word 5 = channel 1): 1766-RM001J lines 1518-1520.
    // - Slot 0 SCAN_IN 8 SCAN_OUT 6, DATA I:0 8 words and O:0 6 words in the RSLogix 500 MicroLogix 1400 Series B export
    //   (bench/source/1121/backup_1400/UNTITLED.SLC lines 5, 16-21; the same header as BlankProgram). Input words 2-3
    //   and output words 1-3 are not described in our manuals, so they are Reserved and the sim never writes them. On the
    //   catalogs without embedded analog, input words 4-7 and output words 4-5 are Reserved too. The 8/6 counts and the reserved
    // words are labelled Unverified1400 in the UI (the team's ml1400-model-sources.md lists them UNKNOWN until a real 1400 is on the bench).
    private static (SimIoWord[] In, SimIoWord[] Out) L32(bool analog)
    {
        SimIoWord Ai(int ch) => analog
            ? SimIoWord.Analog(Embedded1400AnalogRawMin, Embedded1400AnalogRawMax, $"I:0.{4 + ch} embedded AI channel {ch} (input word {4 + ch})")
            : SimIoWord.Reserved($"I:0.{4 + ch} (this catalog has no embedded analog inputs)");
        SimIoWord Ao(int ch) => analog
            ? SimIoWord.Analog(Embedded1400AnalogRawMin, Embedded1400AnalogRawMax, $"O:0.{4 + ch} embedded AO channel {ch} (output word {4 + ch})")
            : SimIoWord.Reserved($"O:0.{4 + ch} (this catalog has no embedded analog outputs)");
        return (
            new[]
            {
                SimIoWord.Discrete(0xFFFF, "I:0.0 embedded DI 0-15"),
                SimIoWord.Discrete(0x000F, $"I:0.1 embedded DI 16-19 (terminals I/16 to I/19; {Unverified1400})"),
                SimIoWord.Reserved("I:0.2 (not in manuals; unknown until a real 1400 is checked)"),
                SimIoWord.Reserved("I:0.3 (not in manuals; unknown until a real 1400 is checked)"),
                Ai(0), Ai(1), Ai(2), Ai(3),
            },
            new[]
            {
                SimIoWord.Discrete(0x0FFF, "O:0.0 embedded DO 0-11"),
                SimIoWord.Reserved("O:0.1 (not in manuals; unknown until a real 1400 is checked)"),
                SimIoWord.Reserved("O:0.2 (not in manuals; unknown until a real 1400 is checked)"),
                SimIoWord.Reserved("O:0.3 (not in manuals; unknown until a real 1400 is checked)"),
                Ao(0), Ao(1),
            });
    }

    /// <summary>
    /// Provenance label for 1400 facts that are not in a manual table (the team, ml1400-model-sources.md sections 1.3 and 10: the
    /// I:0 / O:0 word counts and reserved words are UNKNOWN until a real 1400 is on the bench). No 1400 fact here has been checked on a real PLC.
    /// </summary>
    public const string Unverified1400 = "from RSLogix exports, not real-PLC verified";

    /// <summary>
    /// 1766-UM001P Appendix A heads the analog specifications (lines 6567-6619) and the "Number of I/O ... 4 analog ... 2 analog"
    /// row (lines 6521-6525) "1766-L32AWA/A, 1766-L32BWA/A, 1766-L32BXB/A"; Chapter 1 (lines 512-514, 560-580) and 1766-RM001J
    /// (lines 846-873, 1446-1520) give embedded analog only to AWAA, BWAA and BXBA. The Sim follows Chapter 1 and RM001J.
    /// </summary>
    public const string AppendixAAnalogConflict1400 =
        "Conflict: 1766-UM001P Appendix A (lines 6521-6525, 6567-6619) heads the analog specifications and the 4 analog in / 2 analog out row \"1766-L32AWA/A, 1766-L32BWA/A, 1766-L32BXB/A\"; "
        + "Chapter 1 (lines 512-514, 560-580) and 1766-RM001J (lines 846-873, 1446-1520) give embedded analog only to 1766-L32AWAA, BWAA and BXBA. Studio 500 follows Chapter 1 and RM001J; the \"/A\" heading is unresolved.";

    /// <summary>Note for the UI about this controller's slot 0: null on the 1100; on the 1400 the unverified sizes, C1 and the Appendix A conflict.</summary>
    public string? Slot0Note => Family != "1766" ? null
        : $"Slot 0 sizes I:0 8 words and O:0 6 words: {Unverified1400}. Inputs I/16 to I/19 at I:0.1/0 to I:0.1/3 (derived from 1766-RM001J lines 1358-1359): {Unverified1400}. "
          + "Reserved words I:0.2, I:0.3 and O:0.1 to O:0.3 are unknown in the manuals. " + AppendixAAnalogConflict1400;

    /// <summary>"1763" for the MicroLogix 1100, "1766" for the MicroLogix 1400, null when the text names neither.</summary>
    public static string? FamilyOf(string? catalogOrIdentity)
    {
        string t = (catalogOrIdentity ?? "").Trim().ToUpperInvariant();
        if (t.StartsWith("1763", StringComparison.Ordinal) || t.StartsWith("BUL.1763", StringComparison.Ordinal) || t.Contains("MICROLOGIX 1100", StringComparison.Ordinal)) return "1763";
        if (t.StartsWith("1766", StringComparison.Ordinal) || t.StartsWith("BUL.1766", StringComparison.Ordinal) || t.Contains("MICROLOGIX 1400", StringComparison.Ordinal)) return "1766";
        return null;
    }

    public static string FamilyName(string? family) => family == "1766" ? "MicroLogix 1400" : family == "1763" ? "MicroLogix 1100" : "unknown controller";

    /// <summary>Family of this layout's controller: "1763" or "1766".</summary>
    public string Family => FamilyOf(Catalog) ?? "1763";
    /// <summary>Highest expansion slot number on this controller (4 on the 1100, 7 on the 1400).</summary>
    public int MaxSlot => Family == "1766" ? MaxSlot1400 : MaxSlot1100;
    /// <summary>Citation for the slot range, for error text.</summary>
    public string SlotRangeSource => Family == "1766" ? "1766-RM001J line 900" : "1763-RM001D line 1192";
    /// <summary>True on the 1766-L32 catalogs with embedded analog (BWAA, AWAA, BXBA).</summary>
    public bool HasEmbeddedAnalogOutputs => Array.IndexOf(Catalogs1400Analog, Catalog) >= 0;

    /// <summary>Build a layout or return an error. 1763-L16 and 1766-L32 catalogs (spec section 9).</summary>
    public static bool TryCreate(string? catalog, IReadOnlyList<SimExpansionModule>? expansion, out SimIoLayout? layout, out string? error)
    {
        layout = null; error = null;
        string cat = (catalog ?? "").Trim().ToUpperInvariant();
        if (cat.Length == 0) { error = "processor catalog number is required (read from the project)"; return false; }
        bool is1400 = cat.StartsWith("1766", StringComparison.Ordinal);
        bool analog1400 = Array.IndexOf(Catalogs1400Analog, cat) >= 0;
        if (is1400 && !analog1400 && Array.IndexOf(Catalogs1400, cat) < 0)
        { error = $"processor {catalog} is not a MicroLogix 1400 catalog the Sim knows ({string.Join(", ", Catalogs1400.Concat(Catalogs1400Analog))}, 1766-UM001P lines 560-580)"; return false; }
        if (!is1400 && Array.IndexOf(Catalogs1100, cat) < 0)
        { error = $"processor {catalog} is not a MicroLogix 1100 or 1400 catalog the Sim knows ({string.Join(", ", Catalogs1100.Concat(Catalogs1400).Concat(Catalogs1400Analog))})"; return false; }
        int maxExp = is1400 ? MaxExpansion1400 : MaxExpansion1100;
        string fam = is1400 ? "MicroLogix 1400" : "MicroLogix 1100";
        var mods = (expansion ?? Array.Empty<SimExpansionModule>()).OrderBy(m => m.Slot).ToList();
        if (mods.Count > maxExp) { error = $"{mods.Count} expansion modules; the {fam} takes at most {maxExp} ({(is1400 ? "1766-UM001P line 616" : "1763-UM001G line 500")})"; return false; }
        for (int i = 0; i < mods.Count; i++)
            if (mods[i].Slot != i + 1) { error = $"expansion slots must be 1..{mods.Count} with no gaps (slots 1 to {maxExp}, {(is1400 ? "1766-RM001J line 900" : "1763-RM001D line 1192")}); got slot {mods[i].Slot}"; return false; }
        foreach (var m in mods)
            if (!SupportedOn(m.Catalog, is1400 ? "1766" : "1763"))
            { error = $"slot {m.Slot}: {m.Catalog} is not listed for bulletin {(is1400 ? "1766" : "1763")} in the expansion catalog (docs/expansion-module-catalog.md)"; return false; }
        var emb = is1400 ? L32(analog1400) : L16();
        var ins = new List<SimIoWord>(); var inMap = new List<(int, int)>();
        var outs = new List<SimIoWord>(); var outMap = new List<(int, int)>();
        var slots = new List<SimSlotInfo> { new(0, cat, "embedded I/O", emb.In.Length, emb.Out.Length) };
        for (int w = 0; w < emb.In.Length; w++) { ins.Add(emb.In[w]); inMap.Add((0, w)); }
        for (int w = 0; w < emb.Out.Length; w++) { outs.Add(emb.Out[w]); outMap.Add((0, w)); }
        var resolved = new List<SimExpansionModule>();
        foreach (var m in mods)
        {
            if (!SimModuleCatalog.TryGet(m.Catalog, out var spec))
            {
                error = $"slot {m.Slot}: module '{m.Catalog}' is not in the Sim module catalog ({string.Join(", ", SimModuleCatalog.Modules.Keys)}). "
                      + "Its word counts are not known, so the Sim will not guess them; add it from a project capture or the module manual.";
                return false;
            }
            var mi = Merge(m, spec, 'I', m.Inputs, spec.Inputs, ref error);
            var mo = Merge(m, spec, 'O', m.Outputs, spec.Outputs, ref error);
            if (mi is null || mo is null) return false;
            for (int w = 0; w < mi.Length; w++) { ins.Add(mi[w]); inMap.Add((m.Slot, w)); }
            for (int w = 0; w < mo.Length; w++) { outs.Add(mo[w]); outMap.Add((m.Slot, w)); }
            slots.Add(new SimSlotInfo(m.Slot, spec.Catalog, spec.Description, mi.Length, mo.Length));
            resolved.Add(new SimExpansionModule(m.Slot, spec.Catalog, mi, mo));
        }
        layout = new SimIoLayout(cat, resolved, slots, ins, inMap, outs, outMap);
        return true;
    }

    /// <summary>True when the expansion catalog lists the module for this bulletin, or lists no bulletins, or cannot be loaded.</summary>
    static bool SupportedOn(string? module, string bulletin)
    {
        if (!Studio500.Expansion.ExpansionCatalog.TryLoad(out var cat, out _) || cat is null) return true;
        var m = cat.Module(module ?? "");
        return m is null || m.SupportedOn.Count == 0 || m.SupportedOn.Contains(bulletin);
    }

    static SimIoWord[]? Merge(SimExpansionModule m, SimModuleSpec spec, char letter, IReadOnlyList<SimIoWord>? given, SimIoWord[] def, ref string? error)
    {
        string dir = letter == 'I' ? "input" : "output";
        if (given is not null && given.Count != def.Length)
        {
            error = $"slot {m.Slot} {spec.Catalog}: ioConfig lists {given.Count} {dir} word(s) but the module has {def.Length} "
                  + $"(SCAN_{(letter == 'I' ? "IN" : "OUT")} {def.Length}, {spec.Source})";
            return null;
        }
        var r = new SimIoWord[def.Length];
        for (int w = 0; w < def.Length; w++)
        {
            var src = given is null ? def[w] : given[w];
            // A full signed 16-bit range is a placeholder, not a module range (the emulator's IT4 default, IoLayout.cs
            // 09:37 11/24, "range per module config, TODO"). Keep the catalog's "unknown" so nothing is driven on a guess.
            if (src.Kind == SimWordKind.Analog && def[w].Kind == SimWordKind.Analog && !def[w].RangeKnown
                && src.RawMin == short.MinValue && src.RawMax == short.MaxValue)
                src = def[w];
            bool same = given is null || src.Kind == def[w].Kind && src.RawMin == def[w].RawMin && src.RawMax == def[w].RawMax && src.PointMask == def[w].PointMask;
            string label = $"{WordText(letter, m.Slot, w)} slot {m.Slot} {spec.Catalog} " + (same ? def[w].Label : src.Kind switch
            {
                SimWordKind.Analog => $"analog {src.RawMin} to {src.RawMax} (from the project I/O config; catalog: {def[w].Label})",
                SimWordKind.Discrete => $"discrete mask 0x{src.PointMask:X4} (from the project I/O config; catalog: {def[w].Label})",
                _ => $"reserved (from the project I/O config; catalog: {def[w].Label})",
            });
            r[w] = src with { Label = label };
        }
        return r;
    }


    public static SimIoLayout Create(string catalog, IReadOnlyList<SimExpansionModule>? expansion = null)
        => TryCreate(catalog, expansion, out var l, out var e) ? l! : throw new InvalidDataException(e);

    public int InputIndex(int slot, int word) => Find(InputMap, slot, word);
    public int OutputIndex(int slot, int word) => Find(OutputMap, slot, word);
    private static int Find((int Slot, int Word)[] map, int slot, int word)
    {
        for (int i = 0; i < map.Length; i++) if (map[i].Slot == slot && map[i].Word == word) return i;
        return -1;
    }

    /// <summary>Canonical RSLogix text: I:0/5 for word 0 bits, I:1.2/3 otherwise; words as I:0.4.</summary>
    /// <summary>Group heading for the address picker: "Slot 0 embedded (1763-L16BWA)", "Slot 1 1762-IQ16 (16-Input 10/30 VDC)".</summary>
    public string SlotTitle(int slot)
    {
        var s = Slot(slot);
        if (s is null) return $"Slot {slot}";
        return slot == 0 ? $"Slot 0 embedded ({Catalog})" : $"Slot {slot} {s.Catalog} ({s.Description})";
    }

    public static string BitText(char letter, int slot, int word, int bit) => word == 0 ? $"{letter}:{slot}/{bit}" : $"{letter}:{slot}.{word}/{bit}";
    public static string WordText(char letter, int slot, int word) => $"{letter}:{slot}.{word}";

    /// <summary>Every point that exists on this catalog plus ioConfig (address picker source). Reserved words are not offered.</summary>
    public IEnumerable<SimIoPoint> Points()
    {
        foreach (var (words, map, letter) in new[] { (Inputs, InputMap, 'I'), (Outputs, OutputMap, 'O') })
            for (int i = 0; i < words.Length; i++)
            {
                var w = words[i]; var (slot, sw) = map[i];
                if (w.Kind == SimWordKind.Discrete)
                {
                    for (int b = 0; b < 16; b++)
                        if ((w.PointMask & (1 << b)) != 0)
                            yield return new SimIoPoint(BitText(letter, slot, sw, b), letter == 'I', w.Kind, i, b, w.Label, slot, sw);
                }
                else if (w.Kind == SimWordKind.Analog)
                    yield return new SimIoPoint(WordText(letter, slot, sw), letter == 'I', w.Kind, i, -1, w.Label, slot, sw, w.RangeKnown);
            }
    }

    // ---- JSON form, same as the team's IoLayout.FromJson ----
    // {"catalog":"1763-L16BWA","modules":[{"slot":1,"catalog":"1762-IQ8","inputs":[{"kind":"discrete","mask":255}],"outputs":[]}]}
    public static bool TryFromJson(string json, out SimIoLayout? layout, out string? error)
    {
        layout = null; error = null;
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            string catalog = root.TryGetProperty("catalog", out var c) ? c.GetString() ?? "" : "";
            var mods = new List<SimExpansionModule>();
            if (root.TryGetProperty("modules", out var ms) && ms.ValueKind == JsonValueKind.Array)
                foreach (var m in ms.EnumerateArray())
                {
                    int slot = m.GetProperty("slot").GetInt32();
                    string mc = m.TryGetProperty("catalog", out var mcat) ? mcat.GetString() ?? "" : "";
                    mods.Add(new SimExpansionModule(slot, mc, Words(m, "inputs", slot, 'I'), Words(m, "outputs", slot, 'O')));
                }
            return TryCreate(catalog, mods, out layout, out error);
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException or InvalidDataException)
        {
            error = "ioConfig: " + ex.Message;
            return false;
        }
    }

    private static List<SimIoWord>? Words(JsonElement m, string name, int slot, char letter)
    {
        var list = new List<SimIoWord>();
        if (!m.TryGetProperty(name, out var arr) || arr.ValueKind != JsonValueKind.Array) return null; // catalog defaults
        int w = 0;
        foreach (var e in arr.EnumerateArray())
        {
            string kind = e.TryGetProperty("kind", out var k) ? k.GetString() ?? "" : "";
            string label = WordText(letter, slot, w);
            list.Add(kind switch
            {
                "discrete" => SimIoWord.Discrete((ushort)(e.TryGetProperty("mask", out var mk) ? mk.GetInt32() : 0xFFFF), label),
                "analog" => SimIoWord.Analog(e.GetProperty("rawMin").GetInt32(), e.GetProperty("rawMax").GetInt32(), label),
                "reserved" => SimIoWord.Reserved(label),
                _ => throw new InvalidDataException($"{label}: kind must be discrete, analog or reserved"),
            });
            w++;
        }
        return list;
    }
}
