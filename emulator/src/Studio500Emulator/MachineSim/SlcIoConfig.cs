using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Studio500.Ladder;

namespace Studio500Emulator.MachineSim;

/// <summary>
/// Processor and I/O configuration read from an RSLogix 500 .SLC export: the START line, the SLOT lines
/// ("SLOT n CATALOG % text % SCAN_IN a SCAN_OUT b ...") and the DATA I:n / O:n section word counts.
/// Format as in the owner's exports: station A SLC lines 1-9 and 1106-1121; captures/expansion-slots-20261124/SLOTS.SLC lines 5-11.
/// Used when the emulator loads an .SLC without --io-config, so a station's expansion cards are configured from
/// its own file and I:slot / O:slot addresses cannot silently alias into the embedded I1 / O0 files.
/// </summary>
public sealed class SlcIoConfig
{
    public sealed record Slot(int Number, string Catalog, int ScanIn, int ScanOut, int Line);

    public string? Processor { get; private init; }
    public IReadOnlyList<Slot> Slots { get; private init; } = Array.Empty<Slot>();
    /// <summary>DATA I:n / O:n sections: (letter, slot) to word count.</summary>
    public IReadOnlyDictionary<(char Io, int Slot), int> IoDataWords { get; private init; } = new Dictionary<(char, int), int>();
    /// <summary>DATA S:0 words (S:0 upward), empty when the export has none.</summary>
    public IReadOnlyList<int> StatusWords { get; private init; } = Array.Empty<int>();

    public bool Is1400 => Ml1400Model.IsFamily(Processor);
    public Slot? Slot0 => Slots.FirstOrDefault(s => s.Number == 0);
    public IEnumerable<Slot> Expansion => Slots.Where(s => s.Number >= 1).OrderBy(s => s.Number);

    private static readonly Regex SlotRx = new(@"^SLOT (\d+) (\S+).*?SCAN_IN (\d+) SCAN_OUT (\d+)", RegexOptions.Compiled);
    private static readonly Regex IoDataRx = new(@"^DATA ([IO]):(\d+)\s*$", RegexOptions.Compiled);

    /// <summary>Null when the path is not an .SLC file (an upload folder has no SLOT lines).</summary>
    public static SlcIoConfig? TryRead(string path)
    {
        if (!File.Exists(path) || !path.EndsWith(".SLC", StringComparison.OrdinalIgnoreCase)) return null;
        return Parse(File.ReadAllLines(path, Encoding.Latin1));
    }

    public static SlcIoConfig Parse(IReadOnlyList<string> lines)
    {
        string? processor = null;
        var slots = new List<Slot>();
        var io = new Dictionary<(char, int), int>();
        var status = new List<int>();
        for (int i = 0; i < lines.Count; i++)
        {
            string ln = lines[i];
            if (processor is null && ln.StartsWith("START ", StringComparison.Ordinal))
            {
                // "START Bul.1766    % Bul.1766     MicroLogix 1400 Series A %"
                int a = ln.IndexOf('%'), b = a >= 0 ? ln.IndexOf('%', a + 1) : -1;
                processor = (a >= 0 && b > a ? ln[(a + 1)..b] : ln[6..]).Trim();
                processor = Regex.Replace(processor, @"\s+", " ");
                continue;
            }
            var sm = SlotRx.Match(ln);
            if (sm.Success)
            {
                slots.Add(new Slot(int.Parse(sm.Groups[1].Value, CultureInfo.InvariantCulture), sm.Groups[2].Value,
                    int.Parse(sm.Groups[3].Value, CultureInfo.InvariantCulture), int.Parse(sm.Groups[4].Value, CultureInfo.InvariantCulture), i + 1));
                continue;
            }
            var dm = IoDataRx.Match(ln);
            if (dm.Success)
            {
                // "% I:0.0 % 0X0089 0X0001 ..." one or more lines, ended by a blank line.
                int words = 0;
                for (int j = i + 1; j < lines.Count && lines[j].Trim().Length > 0; j++)
                {
                    var segs = lines[j].Split('%');
                    if (segs.Length < 3) continue;
                    words += segs[2].Split(' ', StringSplitOptions.RemoveEmptyEntries).Count(t => t.StartsWith("0X", StringComparison.OrdinalIgnoreCase));
                }
                io[(dm.Groups[1].Value[0], int.Parse(dm.Groups[2].Value, CultureInfo.InvariantCulture))] = words;
                continue;
            }
            if (ln.TrimEnd() == "DATA S:0")
            {
                for (int j = i + 1; j < lines.Count && lines[j].Trim().Length > 0; j++)
                {
                    var segs = lines[j].Split('%');
                    if (segs.Length < 3) continue;
                    foreach (var t in segs[2].Split(' ', StringSplitOptions.RemoveEmptyEntries))
                        if (int.TryParse(t, NumberStyles.Integer, CultureInfo.InvariantCulture, out int v)) status.Add(v);
                }
            }
        }
        return new SlcIoConfig { Processor = processor, Slots = slots, IoDataWords = io, StatusWords = status };
    }

    /// <summary>
    /// Build the I/O layout for this export on the given catalog. Checks, each a refusal:
    /// - catalog family matches the export's processor (a 1766 export on a 1763 catalog is the alias hazard);
    /// - on a 1766: SLOT 0 SCAN_IN / SCAN_OUT equal the 1766 embedded word counts (8 / 6). On a 1763 the export's SLOT 0
    ///   counts are not checked: BENCH_R0_ML1100.SLC line 5 says 8 / 6 while the 1100 bench upload has I1 6 / O0 4 words;
    /// - each expansion card is in KnownModules and its SCAN_IN / SCAN_OUT equal the KnownModules word counts;
    /// - each DATA I:n / O:n section is for a slot that has words in that direction, with no more words than the layout.
    /// </summary>
    public IoLayout BuildLayout(string catalog, bool allowUnverified1400)
    {
        bool cat1400 = Ml1400Model.IsFamily(catalog);
        if (Processor is not null && cat1400 != Is1400)
            throw new InvalidDataException($"the program is for {Processor} but the emulator catalog is {catalog}. "
                + (Is1400 ? "Start the 1766 model with --catalog 1766-L32xxx (" + string.Join(", ", Ml1400Model.Catalogs) + ")." : "Use a 1763-L16 catalog."));
        var mods = new List<ExpansionModule>();
        foreach (var s in Expansion)
        {
            var known = KnownModules.Get(s.Catalog)
                ?? throw new InvalidDataException($"SLOT {s.Number} {s.Catalog} (SLC line {s.Line}) has no word map in KnownModules; give it in --io-config.");
            if (known.InWords != s.ScanIn || known.OutWords != s.ScanOut)
                throw new InvalidDataException($"SLOT {s.Number} {s.Catalog} (SLC line {s.Line}): SCAN_IN {s.ScanIn} SCAN_OUT {s.ScanOut} disagrees with KnownModules {known.InWords}/{known.OutWords}.");
            mods.Add(ExpansionModule.Known(s.Number, s.Catalog));
        }
        var layout = IoLayout.ForCatalog(catalog, mods, allowUnverified1400);
        if (layout.IsUnverified1400 && Slot0 is { } s0 && (s0.ScanIn != layout.EmbeddedInputWords || s0.ScanOut != layout.EmbeddedOutputWords))
            throw new InvalidDataException($"SLOT 0 (SLC line {s0.Line}) SCAN_IN {s0.ScanIn} SCAN_OUT {s0.ScanOut} disagrees with the 1766 model I:0 {layout.EmbeddedInputWords} / O:0 {layout.EmbeddedOutputWords} words.");
        CheckIoData(layout);
        return layout;
    }

    /// <summary>Refuse DATA I:n / O:n sections that the layout has no room for (they would alias or be dropped).</summary>
    public void CheckIoData(IoLayout layout)
    {
        foreach (var ((io, slot), words) in IoDataWords)
        {
            int have = WordsIn(layout, io == 'I', slot);
            if (slot == 0 && !layout.IsUnverified1400) continue; // 1100 SLC slot 0 counts are not checked (see BuildLayout)
            if (have == 0)
                throw new InvalidDataException($"DATA {io}:{slot} is in the program but the {layout.Catalog} I/O configuration has no {(io == 'I' ? "input" : "output")} words in slot {slot}. Expansion data would alias into the embedded file.");
            if (words > have)
                throw new InvalidDataException($"DATA {io}:{slot} has {words} words; the {layout.Catalog} I/O configuration has {have}.");
        }
    }

    /// <summary>
    /// Compare this export's expansion slots with an explicit --io-config layout. Empty when they agree, or when the export
    /// has no SLOT lines for slots 1 and up and no DATA I/O sections for them.
    /// </summary>
    public List<string> CompareWith(IoLayout layout)
    {
        var problems = new List<string>();
        var exp = Expansion.ToList();
        if (exp.Count == 0) return problems;
        if (exp.Count != layout.Expansion.Count)
            problems.Add($"the program has {exp.Count} expansion slots (SLOT lines) but --io-config has {layout.Expansion.Count}");
        foreach (var s in exp)
        {
            var m = layout.Expansion.FirstOrDefault(x => x.Slot == s.Number);
            if (m is null) { problems.Add($"SLOT {s.Number} {s.Catalog} is not in --io-config"); continue; }
            if (!string.Equals(m.Catalog, s.Catalog, StringComparison.OrdinalIgnoreCase))
                problems.Add($"slot {s.Number}: program {s.Catalog}, --io-config {m.Catalog}");
            if (m.Inputs.Count != s.ScanIn || m.Outputs.Count != s.ScanOut)
                problems.Add($"slot {s.Number}: program SCAN_IN {s.ScanIn} SCAN_OUT {s.ScanOut}, --io-config {m.Inputs.Count}/{m.Outputs.Count}");
        }
        return problems;
    }

    private static int WordsIn(IoLayout layout, bool input, int slot)
        => (input ? layout.InputMap : layout.OutputMap).Count(m => m.Slot == slot);

    /// <summary>
    /// Alias check on the ladder: every direct I: / O: operand (file 1 / file 0) must name a slot and word that exist in the
    /// layout. With no expansion configured, I:1.0 would otherwise read I1 element 1 (= I:0.1) and never show as a gap.
    /// Errors: missing slot or word. Warnings: discrete bit outside the word's point mask (bit exists in the file, no terminal).
    /// </summary>
    public static (List<string> Errors, List<string> Warnings) CheckProgramAddresses(LadderProgram program, IoLayout layout)
    {
        var errors = new SortedSet<string>(StringComparer.Ordinal);
        var warnings = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var file in program.Files)
            foreach (var rung in file.Rungs)
                foreach (var (ins, _) in LadderApi.Walk(rung.Elements))
                    foreach (var op in ins.Operands)
                    {
                        if (!op.IsAddress || op.IsIndirect || op.FileType is not ('I' or 'O')) continue;
                        bool input = op.FileType == 'I';
                        int idx = input ? layout.InputIndex(op.Element, op.Word) : layout.OutputIndex(op.Element, op.Word);
                        string where = $"{op.Text()} (LAD {file.Number} rung {rung.Number})";
                        if (idx < 0) { errors.Add($"{where}: slot {op.Element} word {op.Word} does not exist on {layout.Catalog} with this I/O configuration"); continue; }
                        var w = input ? layout.Inputs[idx] : layout.Outputs[idx];
                        if (op.Bit is int b && w.Kind == IoWordKind.Discrete && (w.PointMask & (1 << b)) == 0)
                            warnings.Add($"{op.Text()}: bit {b} is not a terminal of {w.Label}");
                    }
        return (errors.ToList(), warnings.ToList());
    }
}
