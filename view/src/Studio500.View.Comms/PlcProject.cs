using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Studio500.View.Comms;

/// <summary>
/// Address Browser defaults that the owner may change (docs/address-browser.md, "Defaults"). Each one is a single line.
/// (a) Timer and Counter .PRE words can be written (#7 / #18; on since 0.3.9). A .PRE write still needs
///     a writable tags.json row and the row's Min role, and a value from 0 to 32767. .ACC, every T/C status bit and the whole
///     element stay refused, as do I, O, S and F. Flip PresetWritable to false to make every preset read-only again.
/// (b) Re-sync flags missing or changed addresses and deletes nothing. Flip ResyncDeletesMissing to true to remove
///     tags.json rows that are missing from the .s5l AND not bound by any screen, popup, alarm or sequence.
/// (c) DFILE, PFILE, RTC and U documentation rows are hidden. Flip ShowSpecialRows to true to list them
///     (under "Documentation only"; they still cannot be picked because the runtime cannot read them).
/// (d) #20 (0.3.10): only bindable addresses are listed. Rows the runtime cannot read are hidden: .EAS rows with no data
///     table or I/O word ("documented only"), files with no data table, INT32 (L) and STRING (ST) values. Function files
///     (HSC, RTC...) and A files were never listed. Flip ShowUnbindableRows to true to list them again (greyed, not pickable).
/// </summary>
public static class PlcLinkOptions
{
    public static readonly bool PresetWritable = true;
    public static readonly bool ResyncDeletesMissing = false;
    public static readonly bool ShowSpecialRows = false;
    public static readonly bool ShowUnbindableRows = false;

    /// <summary>.EAS row prefixes that (c) hides.</summary>
    public static readonly string[] SpecialPrefixes = ["DFILE", "PFILE", "RTC", "U"];

    /// <summary>Default Write Whitelist checkboxes: Timer .PRE and Counter .PRE both allowed.</summary>
    public static readonly string[] DefaultWritablePresets = ["T", "C"];

    /// <summary>True only for a T/C .PRE word while (a) is on and that letter is enabled on the station whitelist
    /// (null WritablePresets means both on). Used by HardWriteGuard and WritePolicy.</summary>
    public static bool IsPresetWriteException(SlcAddress a, StationFile? station = null) =>
        PresetWritable && IsPreset(a) && IsPresetFileEnabled(station, a.Letter);

    /// <summary>A Timer or Counter .PRE word (not a bit of it), whatever (a) says.</summary>
    public static bool IsPreset(SlcAddress a) => a.Letter is 'T' or 'C' && a.Sub == 1 && !a.IsBit;

    /// <summary>Whether Timer (T) or Counter (C) .PRE writes are enabled for this station. Null list = both on.</summary>
    public static bool IsPresetFileEnabled(StationFile? station, char letter)
    {
        if (letter is not 'T' and not 'C') return false;
        var enabled = EnabledPresetFiles(station);
        return enabled.Contains(char.ToUpperInvariant(letter).ToString(), StringComparer.OrdinalIgnoreCase);
    }

    public static IReadOnlyList<string> EnabledPresetFiles(StationFile? station) =>
        NormalizeWritablePresets(station?.WritablePresets, defaultIfNull: true);

    /// <summary>Keep only T and C. defaultIfNull: a missing list becomes both on; an empty list stays empty (both off).</summary>
    public static List<string> NormalizeWritablePresets(IEnumerable<string>? listed, bool defaultIfNull)
    {
        if (listed is null && defaultIfNull) return [.. DefaultWritablePresets];
        return (listed ?? [])
            .Select(s => (s ?? "").Trim().ToUpperInvariant())
            .Where(s => s is "T" or "C")
            .Distinct()
            .ToList();
    }

    /// <summary>New tags.json / Tag Database rows for a T/C .PRE default to writable. Other new addresses stay read-only
    /// until the user enables them. Existing saved Writable flags are not rewritten on load.</summary>
    public static bool DefaultTagWritable(SlcAddress a) => IsPreset(a);

    /// <summary>Default Min role for a .PRE row made writable (plan section 3.2): Maintenance.</summary>
    public const int PresetMinRole = 2;
    public const int PresetMax = 32767;
}

public enum PlcNodeKind { File, Element, Word, SubElement, StatusBit, Bit, Special }

/// <summary>One browsable address: a data file, an element or word, a sub-element (.PRE/.ACC/.LEN/.POS), or a bit.</summary>
public sealed class PlcAddressNode
{
    public required string Address { get; init; }          // canonical Studio 500 View form (I:0.1/0, T4:3.PRE, B3:0/15)
    public required PlcNodeKind Kind { get; init; }
    public required string FileKey { get; init; }          // "B3", "T4", "I1", "O0", "S2"
    public string? EasAddress { get; set; }                 // as written in the .EAS (I:0/16), when documented
    public string? Symbol { get; set; }
    public string? Description { get; set; }                // .EAS description lines joined with a space
    public List<string> DescriptionLines { get; set; } = [];
    public string DataType { get; init; } = "";             // BOOL, INT16, FLOAT32, INT32, STRING, TIMER, COUNTER, CONTROL
    public bool InDataTable { get; init; } = true;          // false: documented in the .EAS only, not in the SLC data tables or I/O layout
    public PlcAddressNode? Parent { get; set; }
    public List<PlcAddressNode> Children { get; } = [];

    /// <summary>Description to show: its own, else the parent element's with the element suffix (T4:3.PRE gets T4:3's text).</summary>
    public string DisplayDescription =>
        !string.IsNullOrWhiteSpace(Description) ? Description!
        : Parent is { Kind: PlcNodeKind.Element or PlcNodeKind.Word } p && !string.IsNullOrWhiteSpace(p.Description)
            ? p.Description + " " + Suffix
            : "";
    public bool DescriptionInherited => string.IsNullOrWhiteSpace(Description) && DisplayDescription.Length > 0;
    public string Suffix => Kind is PlcNodeKind.SubElement or PlcNodeKind.StatusBit or PlcNodeKind.Bit
        ? Address[(Address.LastIndexOfAny(['.', '/']))..] : "";
    public bool Documented => !string.IsNullOrWhiteSpace(Symbol) || !string.IsNullOrWhiteSpace(Description);

    /// <summary>#20: listed in the Address Browser. A value node when it can be bound; a file or a T/C/R element when
    /// something inside it can.</summary>
    public bool Browsable => PlcLinkOptions.ShowUnbindableRows || (Kind switch
    {
        PlcNodeKind.File => Children.Any(c => c.Browsable),
        PlcNodeKind.Special => false,
        _ when Children.Count > 0 && NotPickableReason is not null => InDataTable && Children.Any(c => c.Browsable),
        _ => NotPickableReason is null,
    });

    /// <summary>Can this node be bound to an object (it is a readable value)? Null = yes, else the reason.</summary>
    public string? NotPickableReason => Kind switch
    {
        PlcNodeKind.File => "Pick an address inside the data file.",
        PlcNodeKind.Special => "Documentation row only: the HMI cannot read this address.",
        PlcNodeKind.Element when DataType is "TIMER" or "COUNTER" or "CONTROL" =>
            $"Pick an element of {Address}: " + string.Join(", ", Children.Select(c => c.Suffix)),
        _ when !InDataTable => $"{Address} is documented in the .EAS but is not in the PLC data tables or I/O configuration.",
        _ when DataType is "INT32" or "STRING" => $"{DataType} ({FileKey}) values are not read by the HMI runtime yet.",
        _ => null,
    };
}

public sealed class PlcDataFile
{
    public required string Key { get; init; }              // "B3", "O0", "I1", "S2", "ST9"
    public required string Prefix { get; init; }           // "B", "O", "ST"
    public required int Number { get; init; }
    public required string TypeName { get; init; }         // BINARY, TIMER, ...
    public string? Description { get; set; }                // DFILE row text (OUTPUT, INPUT, ...)
    public int ElementCount { get; set; }
    public PlcAddressNode Node { get; set; } = null!;
    public string Title => Key + "  " + (string.IsNullOrWhiteSpace(Description) ? TypeName : Description) + $"  ({ElementCount})";
}

/// <summary>.EAS row that is not an HMI address (DFILE, PFILE, RTC, U) or does not parse.</summary>
public sealed record PlcSpecialRow(string Address, string? Symbol, string Description);

/// <summary>
/// The PLC address database of a Studio 500 Logic project file (.s5l). The ONLY address source for the Address
/// Browser. The .s5l is a zip of project.json, program/NAME.SLC and the .EAS/.NAM sidecars.
/// The file is opened read-only and never written. A .RSS is refused.
/// </summary>
public sealed class PlcProjectDb
{
    public required string Path { get; init; }
    public required string Sha256 { get; init; }
    public string ProjectName { get; init; } = "";
    public string Processor { get; init; } = "";
    public string SlcEntry { get; init; } = "";
    public string? EasEntry { get; init; }
    public List<PlcDataFile> Files { get; } = [];
    public List<PlcSpecialRow> SpecialRows { get; } = [];
    public List<string> UnsupportedFiles { get; } = [];     // function files (HSC0, RTC0, ...) and A files
    public List<string> Warnings { get; } = [];
    public IoLayout Io { get; private set; } = new();
    readonly Dictionary<string, PlcAddressNode> _by = new(StringComparer.OrdinalIgnoreCase);
    public IReadOnlyDictionary<string, PlcAddressNode> ByAddress => _by;

    public IEnumerable<PlcAddressNode> AllNodes => _by.Values;

    /// <summary>Find by any accepted spelling (b3:0/2, I:0/16, T4:38/DN).</summary>
    public PlcAddressNode? Find(string address)
    {
        if (_by.TryGetValue(address.Trim(), out var n)) return n;
        try { return _by.GetValueOrDefault(SlcAddress.Parse(address).Canonical); } catch { return null; }
    }

    /// <summary>Address, symbol or description contains every space-separated term (case-insensitive).</summary>
    public IEnumerable<PlcAddressNode> Search(string query, bool documentedOnly = false)
    {
        var terms = (query ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        foreach (var f in Files)
            foreach (var n in Walk(f.Node))
            {
                if (n.Kind == PlcNodeKind.File) continue;
                if (!n.Browsable) continue;
                if (documentedOnly && !n.Documented) continue;
                if (terms.Length == 0 || terms.All(t => Matches(n, t))) yield return n;
            }
    }

    static bool Matches(PlcAddressNode n, string t) =>
        n.Address.Contains(t, StringComparison.OrdinalIgnoreCase)
        || (n.EasAddress?.Contains(t, StringComparison.OrdinalIgnoreCase) ?? false)
        || (n.Symbol?.Contains(t, StringComparison.OrdinalIgnoreCase) ?? false)
        || n.DisplayDescription.Contains(t, StringComparison.OrdinalIgnoreCase);

    public static IEnumerable<PlcAddressNode> Walk(PlcAddressNode n)
    {
        yield return n;
        foreach (var c in n.Children) foreach (var d in Walk(c)) yield return d;
    }

    public static string FileSha256(string path)
    {
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        return Convert.ToHexString(SHA256.HashData(fs)).ToLowerInvariant();
    }

    /// <summary>Why this path cannot be a PLC project file, or null. Only a Studio 500 Logic .s5l is accepted.</summary>
    public static string? RefusePath(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return "No PLC project file selected.";
        var ext = System.IO.Path.GetExtension(path);
        if (ext.Equals(".rss", StringComparison.OrdinalIgnoreCase))
            return "A .RSS is never read. Select the Studio 500 Logic project file (.s5l).";
        if (!ext.Equals(".s5l", StringComparison.OrdinalIgnoreCase))
            return "Select a Studio 500 Logic project file (.s5l). Addresses come only from the .s5l.";
        if (!File.Exists(path)) return "PLC project file not found: " + path;
        return null;
    }

    /// <summary>0.3.12: "S5BIN v1" or "legacy zip" (the suite's Logic 1.7.x .s5l).</summary>
    public string Container { get; init; } = "";

    public static PlcProjectDb Load(string s5lPath)
    {
        if (RefusePath(s5lPath) is string why) throw new InvalidOperationException(why);
        var full = System.IO.Path.GetFullPath(s5lPath);
        byte[] bytes;
        // Read-only: one read of the bytes, then parse from memory. Nothing is ever written back.
        using (var fs = new FileStream(full, FileMode.Open, FileAccess.Read, FileShare.Read)) { bytes = new byte[fs.Length]; fs.ReadExactly(bytes); }
        var sha = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
        // 0.3.12: S5BIN v1 kind 1 (spec section 5.1), or the suite's legacy zip .s5l (backward compatible). Read-only either way.
        var entries = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        bool s5bin = bytes.Length >= 8 && bytes.AsSpan(0, 8).SequenceEqual(S5Bin.Magic);
        if (s5bin)
        {
            var pay = S5Bin.ReadBytes(bytes);
            if (pay.Kind != S5Kind.Logic)
                throw new InvalidDataException($"{System.IO.Path.GetFileName(full)} holds a {S5Bin.KindName(pay.Kind)}, not a Studio 500 Logic project. Wrong or corrupt file; refused.");
            foreach (var (n, c) in pay.Files) entries[n] = c;
        }
        else if (bytes.Length >= 4 && bytes[0] == 0x50 && bytes[1] == 0x4B && bytes[2] == 3 && bytes[3] == 4)
        {
            using var zip = new ZipArchive(new MemoryStream(bytes, writable: false), ZipArchiveMode.Read);
            foreach (var e in zip.Entries)
            {
                if (e.FullName.EndsWith('/')) continue;
                using var es = e.Open(); using var ms = new MemoryStream(); es.CopyTo(ms);
                entries[e.FullName] = ms.ToArray();
            }
        }
        else
            throw new InvalidDataException($"{System.IO.Path.GetFileName(full)} is not a Studio 500 Logic project (.s5l): it is neither S5BIN v1 nor a legacy zip .s5l.");
        string Text(string entry, bool utf8 = false)
        {
            if (!entries.TryGetValue(entry, out var b)) throw new InvalidDataException($"{System.IO.Path.GetFileName(full)}: no {entry} in the .s5l");
            return (utf8 ? Encoding.UTF8 : Encoding.Latin1).GetString(b);
        }
        JsonNode? pj = null;
        try { pj = JsonNode.Parse(Text("project.json", utf8: s5bin)); }
        catch (Exception ex) { throw new InvalidDataException("not a Studio 500 Logic project (.s5l): " + ex.Message); }
        if ((string?)pj?["format"] is string fmt && fmt != "studio500.logicproject")
            throw new InvalidDataException("not a Studio 500 Logic project: format " + fmt);
        var prog = pj?["program"];
        var names = entries.Keys.OrderBy(k => k, StringComparer.Ordinal).ToList();
        var slcEntry = (string?)prog?["slc"] ?? names.FirstOrDefault(n => n.StartsWith("program/") && n.EndsWith(".SLC", StringComparison.OrdinalIgnoreCase))
            ?? throw new InvalidDataException("the .s5l has no program/*.SLC");
        var easEntry = (string?)prog?["eas"];
        if (easEntry is not null && !entries.ContainsKey(easEntry)) easEntry = null;
        easEntry ??= names.FirstOrDefault(n => n.StartsWith("program/") && n.EndsWith(".EAS", StringComparison.OrdinalIgnoreCase));

        var db = new PlcProjectDb
        {
            Path = full, Sha256 = sha,
            ProjectName = (string?)pj?["name"] ?? System.IO.Path.GetFileNameWithoutExtension(full),
            Processor = (string?)prog?["processor"] ?? "",
            SlcEntry = slcEntry, EasEntry = easEntry,
            Container = s5bin ? "S5BIN v1" : "legacy zip",
        };
        db.ParseDataTables(Text(slcEntry));
        if (easEntry is not null) db.ApplyEas(Text(easEntry));
        else db.Warnings.Add("the .s5l has no .EAS: no symbols or descriptions");
        return db;
    }

    // ---------- SLC data tables ----------

    static readonly Regex RxSlot = new(@"^SLOT\s+(\d+)\s.*?SCAN_IN\s+(\d+)\s+SCAN_OUT\s+(\d+)", RegexOptions.Compiled);
    static readonly Regex RxDataHeader = new(@"^DATA\s+([A-Z]+)(\d*):(\d+)\s*$", RegexOptions.Compiled);
    static readonly Regex RxLabel = new(@"%\s*([A-Z]+)(\d*):(\d+)(?:\.(\d+))?\s*%", RegexOptions.Compiled);
    static readonly Regex RxNum = new(@"(?<![\w.])-?(?:0X[0-9A-F]+|\d+(?:\.\d+)?(?:E[-+]?\d+)?)(?![\w.])", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    static readonly Dictionary<string, (string Type, int DefaultFile)> DataTypes = new()
    {
        ["O"] = ("OUTPUT", 0), ["I"] = ("INPUT", 1), ["S"] = ("STATUS", 2), ["B"] = ("BINARY", 3), ["T"] = ("TIMER", 4),
        ["C"] = ("COUNTER", 5), ["R"] = ("CONTROL", 6), ["N"] = ("INTEGER", 7), ["F"] = ("FLOAT", 8), ["L"] = ("LONG", -1), ["ST"] = ("STRING", -1),
    };

    void ParseDataTables(string slc)
    {
        var lines = slc.Replace("\r", "").Split('\n');
        string? prefix = null; int fileNo = 0; PlcDataFile? file = null;
        var ioIn = new SortedDictionary<int, int>(); var ioOut = new SortedDictionary<int, int>();
        for (int i = 0; i < lines.Length; i++)
        {
            var line = lines[i].TrimEnd();
            if (line.StartsWith("DATA ") || line.StartsWith("FORCE ") || line.StartsWith("LADDER ") || line.StartsWith("PROJECT "))
            {
                prefix = null; file = null;
                var h = RxDataHeader.Match(line);
                if (!h.Success) continue;
                var pre = h.Groups[1].Value;
                if (!DataTypes.TryGetValue(pre, out var dt)) { UnsupportedFiles.Add(pre + h.Groups[2].Value); continue; }
                if (pre is "O" or "I") { prefix = pre; fileNo = dt.DefaultFile; file = GetFile(pre, fileNo, dt.Type); continue; }
                if (pre == "S") { prefix = pre; fileNo = 2; file = GetFile(pre, 2, dt.Type); continue; }
                if (h.Groups[2].Value.Length == 0) { Warnings.Add("data file without a number: " + line); continue; }
                prefix = pre; fileNo = int.Parse(h.Groups[2].Value);
                file = GetFile(pre, fileNo, dt.Type);
                continue;
            }
            if (file is null || prefix is null) continue;
            var m = RxLabel.Match(line);
            if (!m.Success) continue;
            if (m.Groups[1].Value != prefix) continue;
            int elem = int.Parse(m.Groups[3].Value);
            if (prefix is "T" or "C" or "R" or "ST")
            {
                // One element per line, label at the end: 0X0200 3 0 % T4:0 %
                file.ElementCount = Math.Max(file.ElementCount, elem + 1);
                continue;
            }
            // Word rows: % B3:10 % v v v ... (label first), one value per word.
            var rest = line[(m.Index + m.Length)..];
            int count = RxNum.Matches(rest).Count;
            if (prefix is "O" or "I")
            {
                int slot = elem, start = m.Groups[4].Success ? int.Parse(m.Groups[4].Value) : 0;
                var map = prefix == "I" ? ioIn : ioOut;
                map[slot] = Math.Max(map.GetValueOrDefault(slot), start + count);
                file.ElementCount += count;
            }
            else file.ElementCount = Math.Max(file.ElementCount, elem + count);
        }
        // Slot count and words per slot: the SLOT lines (SCAN_IN / SCAN_OUT) when present, else the I/O data tables.
        var slots = new SortedDictionary<int, (int In, int Out)>();
        foreach (var line in lines)
        {
            var sm = RxSlot.Match(line);
            if (sm.Success) slots[int.Parse(sm.Groups[1].Value)] = (int.Parse(sm.Groups[2].Value), int.Parse(sm.Groups[3].Value));
        }
        int n = Math.Max(slots.Count == 0 ? 0 : slots.Keys.Max() + 1, Math.Max(ioIn.Count == 0 ? 0 : ioIn.Keys.Max() + 1, ioOut.Count == 0 ? 0 : ioOut.Keys.Max() + 1));
        int[] Words(SortedDictionary<int, int> d, bool input) => Enumerable.Range(0, n).Select(s =>
        {
            int fromData = d.GetValueOrDefault(s);
            if (!slots.TryGetValue(s, out var sl)) return fromData;
            int fromSlot = input ? sl.In : sl.Out;
            if (fromSlot != fromData) Warnings.Add($"{(input ? "I" : "O")}: slot {s}: SLOT line has {fromSlot} words, data table has {fromData}; using {Math.Max(fromSlot, fromData)}");
            return Math.Max(fromSlot, fromData);
        }).ToArray();
        Io = new IoLayout { InputWords = Words(ioIn, true), OutputWords = Words(ioOut, false) };
        foreach (var f in Files) BuildTree(f);
        Files.Sort((a, b) => Order(a).CompareTo(Order(b)));
    }

    static (int, int, string) Order(PlcDataFile f) => (f.Prefix switch { "O" => 0, "I" => 1, "S" => 2, _ => 3 }, f.Number, f.Prefix);

    PlcDataFile GetFile(string prefix, int number, string type)
    {
        var key = prefix + number;
        var f = Files.FirstOrDefault(x => x.Key == key);
        if (f is not null) return f;
        f = new PlcDataFile { Key = key, Prefix = prefix, Number = number, TypeName = type };
        Files.Add(f);
        return f;
    }

    void Add(PlcAddressNode parent, PlcAddressNode child)
    {
        child.Parent = parent;
        parent.Children.Add(child);
        _by[child.Address] = child;
    }

    void BuildTree(PlcDataFile f)
    {
        f.Node = new PlcAddressNode { Address = f.Key, Kind = PlcNodeKind.File, FileKey = f.Key, DataType = f.TypeName };
        string key = f.Key;
        switch (f.Prefix)
        {
            case "O" or "I":
            {
                var words = f.Prefix == "I" ? Io.InputWords : Io.OutputWords;
                for (int slot = 0; slot < words.Length; slot++)
                    for (int w = 0; w < words[slot]; w++)
                    {
                        var e = new PlcAddressNode { Address = $"{f.Prefix}:{slot}.{w}", Kind = PlcNodeKind.Word, FileKey = key, DataType = "INT16" };
                        Add(f.Node, e);
                        for (int b = 0; b < 16; b++)
                            Add(e, new PlcAddressNode { Address = $"{e.Address}/{b}", Kind = PlcNodeKind.Bit, FileKey = key, DataType = "BOOL" });
                    }
                break;
            }
            case "T" or "C" or "R":
            {
                var (dt, subs, bits) = f.Prefix switch
                {
                    "T" => ("TIMER", new[] { "PRE", "ACC" }, new[] { "EN", "TT", "DN" }),
                    "C" => ("COUNTER", new[] { "PRE", "ACC" }, new[] { "CU", "CD", "DN", "OV", "UN", "UA" }),
                    _ => ("CONTROL", new[] { "LEN", "POS" }, new[] { "EN", "EU", "DN", "EM", "ER", "UL", "IN", "FD" }),
                };
                for (int i = 0; i < f.ElementCount; i++)
                {
                    var e = new PlcAddressNode { Address = $"{key}:{i}", Kind = PlcNodeKind.Element, FileKey = key, DataType = dt };
                    Add(f.Node, e);
                    foreach (var s in subs) Add(e, new PlcAddressNode { Address = $"{key}:{i}.{s}", Kind = PlcNodeKind.SubElement, FileKey = key, DataType = "INT16" });
                    foreach (var b in bits) Add(e, new PlcAddressNode { Address = $"{key}:{i}/{b}", Kind = PlcNodeKind.StatusBit, FileKey = key, DataType = "BOOL" });
                }
                break;
            }
            default:
            {
                string addrFile = f.Prefix == "S" ? "S" : key;     // S:1, not S2:1 (the form tags.json and RSLogix use)
                string dt = f.Prefix switch { "F" => "FLOAT32", "L" => "INT32", "ST" => "STRING", _ => "INT16" };
                int nbits = f.Prefix switch { "F" or "ST" => 0, "L" => 32, _ => 16 };
                for (int i = 0; i < f.ElementCount; i++)
                {
                    var e = new PlcAddressNode { Address = $"{addrFile}:{i}", Kind = PlcNodeKind.Word, FileKey = key, DataType = dt };
                    Add(f.Node, e);
                    for (int b = 0; b < nbits; b++)
                        Add(e, new PlcAddressNode { Address = $"{e.Address}/{b}", Kind = PlcNodeKind.Bit, FileKey = key, DataType = "BOOL" });
                }
                break;
            }
        }
    }

    // ---------- .EAS documentation ----------

    /// <summary>Split one .EAS CSV line ("a","b",...), quotes doubled inside fields.</summary>
    public static List<string> SplitCsv(string line)
    {
        var res = new List<string>(); var sb = new StringBuilder(); bool q = false;
        for (int i = 0; i < line.Length; i++)
        {
            char c = line[i];
            if (q)
            {
                if (c == '"') { if (i + 1 < line.Length && line[i + 1] == '"') { sb.Append('"'); i++; } else q = false; }
                else sb.Append(c);
            }
            else if (c == '"') q = true;
            else if (c == ',') { res.Add(sb.ToString()); sb.Clear(); }
            else sb.Append(c);
        }
        res.Add(sb.ToString());
        return res;
    }

    void ApplyEas(string eas)
    {
        foreach (var raw in eas.Replace("\r", "").Split('\n'))
        {
            if (raw.Trim().Length == 0) continue;
            var f = SplitCsv(raw);
            if (f.Count < 3) { Warnings.Add("short .EAS row: " + raw); continue; }
            var addr = f[0].Trim();
            var sym = f[2].Trim();
            var lines = f.Skip(3).Take(5).Select(s => s.Trim()).Where(s => s.Length > 0).ToList();
            var desc = string.Join(" ", lines);
            var head = addr.Split(':')[0];
            var headLetters = new string(head.TakeWhile(char.IsLetter).ToArray());
            if (PlcLinkOptions.SpecialPrefixes.Contains(headLetters, StringComparer.OrdinalIgnoreCase))
            {
                SpecialRows.Add(new PlcSpecialRow(addr, sym.Length > 0 ? sym : null, desc));
                if (headLetters.Equals("DFILE", StringComparison.OrdinalIgnoreCase) && int.TryParse(addr.Split(':')[1], out var fn))
                    foreach (var df in Files.Where(x => x.Number == fn))
                        df.Description ??= desc.Length > 0 ? desc : null;
                continue;
            }
            SlcAddress a;
            try { a = SlcAddress.Parse(addr); }
            catch { SpecialRows.Add(new PlcSpecialRow(addr, sym.Length > 0 ? sym : null, desc)); Warnings.Add(".EAS address not parsed: " + addr); continue; }
            var canon = a.Canonical;
            if (!_by.TryGetValue(canon, out var node))
            {
                // Documented but not in the data tables (for example I:2/0 when slot 2 has no inputs): keep it visible, flagged.
                var fileKey = a.IsIo ? a.Letter + DataTypes[a.Letter.ToString()].DefaultFile.ToString() : a.FilePrefix + a.File;
                var file = Files.FirstOrDefault(x => x.Key == fileKey) ?? AddOrphanFile(a, fileKey);
                node = new PlcAddressNode
                {
                    Address = canon, FileKey = fileKey, InDataTable = false,
                    Kind = a.IsBit ? PlcNodeKind.Bit : a.IsRecord && a.Sub > 0 ? PlcNodeKind.SubElement : PlcNodeKind.Word,
                    DataType = a.IsBit ? "BOOL" : a.IsFloat ? "FLOAT32" : "INT16",
                };
                Add(file.Node, node);
            }
            node.EasAddress = addr;
            if (sym.Length > 0) node.Symbol = sym;
            if (desc.Length > 0) { node.Description = desc; node.DescriptionLines = lines; }
        }
    }

    PlcDataFile AddOrphanFile(SlcAddress a, string key)
    {
        var f = new PlcDataFile { Key = key, Prefix = a.FilePrefix, Number = a.File, TypeName = DataTypes.GetValueOrDefault(a.FilePrefix).Type ?? "?" };
        f.Node = new PlcAddressNode { Address = key, Kind = PlcNodeKind.File, FileKey = key, DataType = f.TypeName, InDataTable = false };
        Files.Add(f);
        Warnings.Add($"{key} is documented in the .EAS but has no data table in the SLC");
        return f;
    }

    /// <summary>Tag type for tags.json (TagDef.Type).</summary>
    public static string TagType(PlcAddressNode n) => n.DataType switch { "BOOL" => "BOOL", "FLOAT32" => "FLOAT32", _ => "INT16" };
}
