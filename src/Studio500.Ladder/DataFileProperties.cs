// Copyright (c) Bartlow Enterprises. All rights reserved.
// Data File Properties (item 10), after RSLogix 500 help (RSMicro topics):
//   199345 Change properties of a data table file: "You must be offline when you change data file properties."
//          Resize (expand or shrink elements) and protection.
//   209093 Data File Properties dialog box: File, Debug, Type, Name ("up to 10 alphanumeric characters"),
//          Description ("up to 50 alphanumeric characters"), Elements, Scope Global/Local (Local needs the To File
//          program file), Protection ("can only be changed during offline programming"):
//            MicroLogix 1100/1200/1400/1500 all series: Memory Module/Download; Web View Disable.
//            MicroLogix 1100/1200/1500 Series B or later, and 1400: Static (O I B T C R N L PD MG ST files).
//            MicroLogix 1400: LCD Edit Disable; ASCII files Import/Export HTML/BMP.
//            MicroLogix 1400 Series B, N files: Import/Export Binary File.
//            Constant and Mem Mod are SLC 5/03-5/05 only (not offered on MicroLogix).
//   199672 Global vs. Local: "Default data files are always global in scope."
//   199671 Data file protection details: "Data in the status file cannot be protected."
//   204425 Properties button: "Opens the Data File Properties dialog box to change the file name and description."
// Storage: the .SLC export has no place for these attributes (DATA headers carry only the address), so the name goes in
// the .EAS (DFILE row, column 4, as RSLogix exports it) and the rest go in NAME.fileprops.json, written only for files
// the user changed. Nothing unchanged is written, so an untouched .SLC round-trips byte-identical.
// Where the description lives in an RSLogix .EAS DFILE row is UNCONFIRMED (every sample has columns 5 to 8 empty).
using System.Text;
using System.Text.Json;

namespace Studio500.Ladder;

/// <summary>Data file attributes set in Data File Properties. Null members are "not set": the dialog shows the
/// RSLogix default and nothing is written for them.</summary>
public sealed record DataFileAttributes(
    string? Description = null, bool? Debug = null, bool? Local = null, int? LocalToFile = null,
    bool? MemoryModuleDownload = null, bool? Static = null, bool? WebViewDisable = null, bool? LcdEditDisable = null)
{
    public bool IsEmpty => this == new DataFileAttributes();
}

/// <summary>Which protection options a processor offers (help 209093), by Bul. number and series.</summary>
public sealed record DataFileProtectionOptions(bool MemoryModuleDownload, bool Static, bool WebViewDisable, bool LcdEditDisable,
    bool ImportExportHtmlBmp, bool ImportExportBinary)
{
    public static DataFileProtectionOptions For(LadderProgram p, DataFile f)
    {
        var bul = ControllerIdentityCheck.ProjectBulletin(p);
        var series = ControllerIdentityCheck.ProjectSeries(p);
        bool ml1400 = bul == "1766", ml1100 = bul == "1763", ml1200 = bul == "1762", ml1500 = bul == "1764";
        bool ml = ml1100 || ml1200 || ml1400 || ml1500;
        bool status = f.TypeName == "S";       // 199671: status file cannot be protected
        bool seriesBPlus = series is not null && string.CompareOrdinal(series, "B") >= 0;
        bool staticType = f.TypeName is "O" or "I" or "B" or "T" or "C" or "R" or "N" or "L" or "PD" or "MG" or "ST";
        return new(
            MemoryModuleDownload: ml && !status,
            Static: !status && staticType && (ml1400 || ((ml1100 || ml1200 || ml1500) && seriesBPlus)),
            WebViewDisable: (ml1100 || ml1200 || ml1400 || ml1500) && !status,
            LcdEditDisable: ml1400 && !status,
            ImportExportHtmlBmp: ml1400 && f.TypeName == "A",
            ImportExportBinary: ml1400 && seriesBPlus && f.TypeName == "N");
    }
}

public static class DataFileProperties
{
    public const int NameMax = 10, DescriptionMax = 50;
    public const string OnlineReadOnly = "You must be offline when you change data file properties (RSLogix help 199345). Shown read-only while online.";

    /// <summary>Default data files (help 199672: always Global). MicroLogix default files are O0 I1 S2 B3 T4 C5 R6 N7 F8;
    /// F8 as a default on ML1100/1400 is UNCONFIRMED (it is present in every sample).</summary>
    public static bool IsDefaultFile(DataFile f) => f.FileNumber <= 8;

    /// <summary>Name rule (209093): up to 10 alphanumeric characters. Underscore is allowed as RSLogix symbols allow it
    /// (UNCONFIRMED for data file names; the samples use letters, digits and "_").</summary>
    public static string? CheckName(string name) => CheckName(name, "209093");

    /// <summary>Help 209093 / 215096 / 209022: up to 10 alphanumeric characters. The station exports also use spaces
    /// and "_" in names ("760 COVER", "MAIN_PROG"), so those are accepted too; the exact RSLogix character set is UNCONFIRMED.</summary>
    public static string? CheckName(string name, string topic)
    {
        if (name.Length > NameMax) return $"Name: up to {NameMax} alphanumeric characters (help {topic}).";
        if (name.Any(ch => !(char.IsAsciiLetterOrDigit(ch) || ch is '_' or ' '))) return $"Name: letters, digits, space and _ only (help {topic}: alphanumeric).";
        return null;
    }

    public static string? CheckDescription(string d)
    {
        if (d.Length > DescriptionMax) return $"Description: up to {DescriptionMax} characters (help 209093).";
        if (d.Any(ch => ch < ' ' || ch > '~' || ch == '"')) return "Description: printable characters only, no quotes.";
        return null;
    }

    public static DataFileAttributes Get(LadderProgram p, int file) => p.DataFileAttributes.GetValueOrDefault(file) ?? new();

    /// <summary>Highest element of the file used in the ladder (direct addresses; COP/FLL #file ranges add the length).
    /// -1 when the ladder does not use the file.</summary>
    public static int HighestUsedElement(LadderProgram p, DataFile f)
    {
        int hi = -1;
        foreach (var pf in p.Files)
            foreach (var r in pf.Rungs)
                foreach (var (ins, _) in ProgramVerifier.Walk(r.Elements))
                {
                    for (int i = 0; i < ins.Operands.Count; i++)
                    {
                        var op = ins.Operands[i];
                        if (op.Kind != OperandKind.Address || op.IsIndirect) continue;
                        if (op.DataKey != f.Key) continue;
                        int e = op.Element;
                        if (op.HashPrefix && ins.Mnemonic is "COP" or "FLL" && ins.Operands.Count >= 3
                            && ins.Operands[^1] is { Kind: OperandKind.Immediate, Value: { } lv } && int.TryParse(lv, out int len) && len > 0)
                            e += len - 1;
                        hi = Math.Max(hi, e);
                    }
                }
        return hi;
    }

    /// <summary>Resize (199345: expand or shrink). Refuses to shrink below an element the ladder uses. I, O, S and
    /// function files are sized by the processor and I/O configuration, not here. Null when applied.</summary>
    public static string? Resize(LadderProgram p, string key, int elements)
    {
        if (!p.Data.TryGetValue(key, out var f)) return $"{key} is not in this program.";
        if (f.TypeName is "I" or "O" or "S") return $"{key}: the size of the {f.TypeName} file comes from the processor and I/O configuration.";
        if (elements < 1 || elements > 256) return "Elements: 1 to 256.";
        if (elements == f.ElementCount) return null;
        int used = HighestUsedElement(p, f);
        if (elements <= used)
            return $"{key} cannot shrink to {elements} elements: the ladder uses {key}:{used}. Remove or readdress those instructions first.";
        int n = f.WordsPerElement;
        if (elements > f.ElementCount) f.Words.AddRange(Enumerable.Repeat(0, (elements - f.ElementCount) * n));
        else f.Words.RemoveRange(elements * n, f.Words.Count - elements * n);
        return null;
    }

    /// <summary>Apply the dialog. Returns null when applied, else the reason (program unchanged). Only fields that differ
    /// from what the program has are written; a dialog closed with no changes changes nothing.</summary>
    public static string? Apply(LadderProgram p, string key, string name, int elements, DataFileAttributes attrs)
    {
        if (!p.Data.TryGetValue(key, out var f)) return $"{key} is not in this program.";
        name = (name ?? "").Trim();
        if (CheckName(name) is { } ne) return ne;
        if (CheckDescription(attrs.Description ?? "") is { } de) return de;
        var opt = DataFileProtectionOptions.For(p, f);
        if (attrs.Local == true)
        {
            if (IsDefaultFile(f)) return "Default data files are always global in scope (help 199672).";
            if (attrs.LocalToFile is not int tf || p.FindFile(tf) is null || tf < 2) return "Local scope needs the program file in To File (help 209093).";
        }
        if (attrs.MemoryModuleDownload == true && !opt.MemoryModuleDownload) return f.TypeName == "S" ? "Data in the status file cannot be protected (help 199671)." : "Memory Module/Download protection does not apply to this processor (help 209093).";
        if (attrs.Static == true && !opt.Static) return "Static protection does not apply to this file on this processor (help 209093).";
        if (attrs.WebViewDisable == true && !opt.WebViewDisable) return "Web View Disable does not apply here (help 209093).";
        if (attrs.LcdEditDisable == true && !opt.LcdEditDisable) return "LCD Edit Disable is MicroLogix 1400 only (help 209093).";
        if (Resize(p, key, elements) is { } re) return re;
        var oldName = p.Docs.DataFileComments.GetValueOrDefault(f.FileNumber, "");
        if (name != oldName)
        {
            if (name.Length == 0) p.Docs.DataFileComments.Remove(f.FileNumber); else p.Docs.DataFileComments[f.FileNumber] = name;
        }
        var cur = Get(p, f.FileNumber);
        var next = Normalize(cur, attrs);
        if (next.IsEmpty) p.DataFileAttributes.Remove(f.FileNumber);
        else if (next != cur) p.DataFileAttributes[f.FileNumber] = next;
        return null;
    }

    /// <summary>True when Apply changed anything the project saves (name, size, words, attributes).</summary>
    public static bool Changed(LadderProgram before, LadderProgram after, string key)
    {
        var f0 = before.Data[key]; var f1 = after.Data[key];
        return !f0.Words.SequenceEqual(f1.Words)
            || before.Docs.DataFileComments.GetValueOrDefault(f0.FileNumber) != after.Docs.DataFileComments.GetValueOrDefault(f1.FileNumber)
            || !Equals(before.DataFileAttributes.GetValueOrDefault(f0.FileNumber), after.DataFileAttributes.GetValueOrDefault(f1.FileNumber));
    }

    /// <summary>A value equal to the RSLogix default and not previously set stays unset (so nothing unchanged is written).</summary>
    static DataFileAttributes Normalize(DataFileAttributes cur, DataFileAttributes want)
    {
        T? Keep<T>(T? c, T? w, T dflt) where T : struct => c is null && (w is null || w.Equals(dflt)) ? null : w ?? c;
        string? desc = cur.Description is null && string.IsNullOrEmpty(want.Description) ? null : want.Description ?? cur.Description;
        bool local = (want.Local ?? cur.Local) == true;
        return new DataFileAttributes(desc,
            Keep(cur.Debug, want.Debug, false), Keep(cur.Local, want.Local, false), local ? (want.LocalToFile ?? cur.LocalToFile) : (cur.LocalToFile is null ? null : (int?)null),
            Keep(cur.MemoryModuleDownload, want.MemoryModuleDownload, false), Keep(cur.Static, want.Static, false),
            Keep(cur.WebViewDisable, want.WebViewDisable, false), Keep(cur.LcdEditDisable, want.LcdEditDisable, false));
    }
}

/// <summary>NAME.fileprops.json: data file and program file attributes the .SLC cannot carry (Data File Properties,
/// Program File Properties). Written only when at least one file has a setting.</summary>
public static class DataFileSidecar
{
    public const string SchemaName = "studio500.fileprops";
    public static string PathFor(string slcPath)
        => Path.Combine(Path.GetDirectoryName(Path.GetFullPath(slcPath)) ?? "", Path.GetFileNameWithoutExtension(slcPath) + ".fileprops.json");

    public static string Text(LadderProgram p)
    {
        var files = p.DataFileAttributes.Where(kv => !kv.Value.IsEmpty).OrderBy(kv => kv.Key)
            .Select(kv => new Dictionary<string, object?>
            {
                ["file"] = kv.Key, ["description"] = kv.Value.Description, ["debug"] = kv.Value.Debug, ["local"] = kv.Value.Local,
                ["toFile"] = kv.Value.LocalToFile, ["memoryModuleDownload"] = kv.Value.MemoryModuleDownload, ["static"] = kv.Value.Static,
                ["webViewDisable"] = kv.Value.WebViewDisable, ["lcdEditDisable"] = kv.Value.LcdEditDisable,
            }.Where(x => x.Value is not null).ToDictionary(x => x.Key, x => x.Value)).ToList();
        var progs = p.ProgramFileAttributes.Where(kv => !kv.Value.IsEmpty).OrderBy(kv => kv.Key)
            .Select(kv => new Dictionary<string, object?>
            {
                ["file"] = kv.Key, ["description"] = kv.Value.Description, ["debug"] = kv.Value.Debug, ["allowOnlineEdits"] = kv.Value.AllowOnlineEdits,
            }.Where(x => x.Value is not null).ToDictionary(x => x.Key, x => x.Value)).ToList();
        var root = new Dictionary<string, object> { ["schema"] = SchemaName, ["version"] = 1, ["dataFiles"] = files, ["programFiles"] = progs };
        if (p.RevisionNote is not null || p.RevisionVersion is not null)
            root["project"] = new Dictionary<string, object?> { ["revisionNote"] = p.RevisionNote, ["revisionVersion"] = p.RevisionVersion }
                .Where(x => x.Value is not null).ToDictionary(x => x.Key, x => x.Value);
        return JsonSerializer.Serialize(root,
            new JsonSerializerOptions { WriteIndented = true }) + "\n";
    }

    public static void Load(LadderProgram p, string slcPath)
    {
        string text;
        try
        {
            var path = PathFor(slcPath);
            if (!File.Exists(path)) return;
            text = File.ReadAllText(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return; }
        LoadText(p, text);
    }

    /// <summary>Same as Load, from the sidecar text (used by the .s5l project). Never throws.</summary>
    public static void LoadText(LadderProgram p, string text)
    {
        try
        {
            using var d = JsonDocument.Parse(text);
            var r = d.RootElement;
            if (!r.TryGetProperty("schema", out var s) || s.GetString() != SchemaName) return;
            if (r.TryGetProperty("project", out var pj))
            {
                if (pj.TryGetProperty("revisionNote", out var rn) && rn.ValueKind == JsonValueKind.String) p.RevisionNote = rn.GetString();
                if (pj.TryGetProperty("revisionVersion", out var rv) && rv.ValueKind == JsonValueKind.Number) p.RevisionVersion = rv.GetInt32();
            }
            if (r.TryGetProperty("programFiles", out var pfs))
                foreach (var e in pfs.EnumerateArray())
                {
                    bool? PB(string n) => e.TryGetProperty(n, out var v) && v.ValueKind is JsonValueKind.True or JsonValueKind.False ? v.GetBoolean() : null;
                    var pa = new ProgramFileAttributes(e.TryGetProperty("description", out var pd) ? pd.GetString() : null, PB("debug"), PB("allowOnlineEdits"));
                    if (!pa.IsEmpty) p.ProgramFileAttributes[e.GetProperty("file").GetInt32()] = pa;
                }
            foreach (var e in r.GetProperty("dataFiles").EnumerateArray())
            {
                bool? B(string n) => e.TryGetProperty(n, out var v) && v.ValueKind is JsonValueKind.True or JsonValueKind.False ? v.GetBoolean() : null;
                int file = e.GetProperty("file").GetInt32();
                var a = new DataFileAttributes(e.TryGetProperty("description", out var dv) ? dv.GetString() : null, B("debug"), B("local"),
                    e.TryGetProperty("toFile", out var tf) && tf.ValueKind == JsonValueKind.Number ? tf.GetInt32() : null,
                    B("memoryModuleDownload"), B("static"), B("webViewDisable"), B("lcdEditDisable"));
                if (!a.IsEmpty) p.DataFileAttributes[file] = a;
            }
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException or InvalidOperationException or KeyNotFoundException) { }
    }

    /// <summary>Write when the program has attributes; rewrite an existing sidecar (never delete) so a cleared setting is saved.</summary>
    public static void Save(LadderProgram p, string slcPath, bool createNew)
    {
        var path = PathFor(slcPath);
        if (p.DataFileAttributes.Count == 0 && p.ProgramFileAttributes.Count == 0 && p.RevisionNote is null && p.RevisionVersion is null && !File.Exists(path)) return;
        var bytes = Encoding.UTF8.GetBytes(Text(p));
        if (createNew) { using var fs = new FileStream(path, FileMode.CreateNew, FileAccess.Write); fs.Write(bytes); }
        else File.WriteAllBytes(path, bytes);
    }
}
