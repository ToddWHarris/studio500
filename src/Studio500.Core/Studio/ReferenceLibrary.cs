// Copyright (c) Bartlow Enterprises Ltd. All rights reserved.
// Read-only catalog of Studio 500 reference manuals. Built from INDEX.md
// (and, when present, processor-family-matrix.md) plus the files that actually
// exist on disk. Never writes to the library. Never invents a manual that is
// not in the index and on disk.
using System.Text.RegularExpressions;

namespace Studio500.Core.Studio;

public enum ManualBand
{
    /// <summary>Manuals for the processor of the open project.</summary>
    Specific,
    /// <summary>Shared MicroLogix 1100 / 1400 manuals (comms, expansion I/O used by both).</summary>
    Shared1100And1400,
    /// <summary>RSLogix 500, RSLinx, DF1, and other general documents.</summary>
    General,
    /// <summary>Other processor families, shown below and greyed when a project processor is known.</summary>
    OtherFamily
}

public sealed class ManualEntry
{
    public required string Title { get; init; }
    public required string Publication { get; init; }
    public required string Path { get; init; }
    public required string Section { get; init; }
    public required string FamilyKey { get; init; }
    public string? Covers { get; init; }
}

public sealed class ManualSection
{
    public required string Heading { get; init; }
    public required ManualBand Band { get; init; }
    public required bool Dimmed { get; init; }
    public required IReadOnlyList<ManualEntry> Items { get; init; }
}

public static class ReferenceLibrary
{
    public static string? FindRoot()
    {
        foreach (var c in Roots())
        {
            if (c is null) continue;
            try
            {
                var full = System.IO.Path.GetFullPath(c);
                if (Directory.Exists(full) && (File.Exists(System.IO.Path.Combine(full, "INDEX.md")) || HasManuals(full)))
                    return full;
            }
            catch { /* skip bad path */ }
        }
        return null;
    }

    static IEnumerable<string?> Roots()
    {
        // studio500-paths.json "referencesDir" (or STUDIO500_REFERENCES); default <data folder>/References.
        yield return Studio500.Settings.StudioPaths.Get(Studio500.Settings.StudioPaths.ReferencesDir);
        // Locations used by installs made before the rename (LegacyNames).
        yield return Environment.GetEnvironmentVariable(Studio500.Core.LegacyNames.ReferencesEnv);
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (!string.IsNullOrWhiteSpace(home))
            yield return System.IO.Path.Combine(home, Studio500.Core.LegacyNames.ReferencesFolder, "References");
        var docs = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        if (!string.IsNullOrWhiteSpace(docs))
            yield return System.IO.Path.Combine(docs, Studio500.Core.LegacyNames.ReferencesFolder, "References");
        if (!string.IsNullOrWhiteSpace(home))
            yield return System.IO.Path.Combine(home, "Documents", Studio500.Core.LegacyNames.ReferencesFolder, "References");
    }

    static bool HasManuals(string root) =>
        Directory.EnumerateFiles(root, "*.pdf", SearchOption.AllDirectories)
            .Any(p => !p.Replace('\\', '/').Contains("/txt/", StringComparison.OrdinalIgnoreCase));

    /// <summary>Index entries whose file exists in this library. Empty if the library is not found.</summary>
    public static IReadOnlyList<ManualEntry> Load()
    {
        var root = FindRoot();
        if (root is null) return [];
        var index = System.IO.Path.Combine(root, "INDEX.md");
        if (!File.Exists(index)) return [];
        string text;
        try { text = File.ReadAllText(index); }
        catch { return []; }
        var entries = new List<ManualEntry>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        string section = "";
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.TrimEnd('\r');
            if (line.StartsWith("## ", StringComparison.Ordinal))
            {
                section = line[3..].Trim();
                continue;
            }
            if (!line.StartsWith("| ", StringComparison.Ordinal) || line.StartsWith("| ---", StringComparison.Ordinal) || line.StartsWith("| Title", StringComparison.Ordinal))
                continue;
            var cells = SplitRow(line);
            if (cells.Count < 4) continue;
            var title = cells[0].Trim();
            var pub = cells[1].Trim();
            if (string.IsNullOrWhiteSpace(title) || title is "Title") continue;
            var path = ResolveExisting(root, cells[2], cells[3]);
            if (path is null) continue;
            if (!seen.Add(path)) continue;
            var covers = cells.Count > 5 ? cells[5].Trim() : null;
            entries.Add(new ManualEntry
            {
                Title = title,
                Publication = pub,
                Path = path,
                Section = section,
                FamilyKey = FamilyOf(section, path, title, pub, covers),
                Covers = string.IsNullOrWhiteSpace(covers) ? null : covers
            });
        }
        return entries;
    }

    /// <summary>
    /// Group manuals for the open project processor (ML1100, ML1400, or null).
    /// Specific first, then shared 1100/1400, then general, then other families (greyed when the processor is known).
    /// </summary>
    public static IReadOnlyList<ManualSection> ForProcessor(string? processorId, IReadOnlyList<ManualEntry>? all = null)
    {
        var items = all ?? Load();
        var proc = NormalizeProcessor(processorId);
        var groups = new List<ManualSection>();

        void Add(string heading, ManualBand band, bool dim, IEnumerable<ManualEntry> list)
        {
            var arr = list.ToList();
            if (arr.Count == 0) return;
            groups.Add(new ManualSection { Heading = heading, Band = band, Dimmed = dim, Items = arr });
        }

        if (proc == "ML1100")
        {
            Add("MicroLogix 1100", ManualBand.Specific, false, items.Where(e => e.FamilyKey == "ML1100"));
            Add("Shared MicroLogix 1100 and 1400", ManualBand.Shared1100And1400, false, items.Where(e => e.FamilyKey == "Shared1100_1400"));
            Add("General", ManualBand.General, false, items.Where(e => e.FamilyKey == "General"));
            foreach (var fam in OtherFamilies("ML1100"))
                Add(FamilyHeading(fam), ManualBand.OtherFamily, true, items.Where(e => e.FamilyKey == fam));
        }
        else if (proc == "ML1400")
        {
            Add("MicroLogix 1400", ManualBand.Specific, false, items.Where(e => e.FamilyKey == "ML1400"));
            Add("Shared MicroLogix 1100 and 1400", ManualBand.Shared1100And1400, false, items.Where(e => e.FamilyKey == "Shared1100_1400"));
            Add("General", ManualBand.General, false, items.Where(e => e.FamilyKey == "General"));
            foreach (var fam in OtherFamilies("ML1400"))
                Add(FamilyHeading(fam), ManualBand.OtherFamily, true, items.Where(e => e.FamilyKey == fam));
        }
        else
        {
            Add("MicroLogix 1100", ManualBand.Specific, false, items.Where(e => e.FamilyKey == "ML1100"));
            Add("MicroLogix 1400", ManualBand.Specific, false, items.Where(e => e.FamilyKey == "ML1400"));
            Add("Shared MicroLogix 1100 and 1400", ManualBand.Shared1100And1400, false, items.Where(e => e.FamilyKey == "Shared1100_1400"));
            Add("General", ManualBand.General, false, items.Where(e => e.FamilyKey == "General"));
            foreach (var fam in OtherFamilies(null))
                Add(FamilyHeading(fam), ManualBand.OtherFamily, false, items.Where(e => e.FamilyKey == fam));
        }
        return groups;
    }

    public static string? NormalizeProcessor(string? id)
    {
        if (string.IsNullOrWhiteSpace(id)) return null;
        var t = id.Trim().ToUpperInvariant();
        if (t.Contains("1100", StringComparison.Ordinal) || t.Contains("1763", StringComparison.Ordinal)) return "ML1100";
        if (t.Contains("1400", StringComparison.Ordinal) || t.Contains("1766", StringComparison.Ordinal)) return "ML1400";
        if (t is "ML1100" or "ML1400") return t;
        return null;
    }

    static IEnumerable<string> OtherFamilies(string? except)
    {
        string[] all = ["ML1000", "ML1200", "ML1500", "SLC500", "Logix5000", "Maple", "Other"];
        foreach (var k in all)
        {
            if (except == "ML1100" && k == "ML1400") { /* 1400 is an other family for an 1100 project; insert first */ }
        }
        if (except == "ML1100") yield return "ML1400";
        if (except == "ML1400") yield return "ML1100";
        foreach (var k in all)
            if (k != except) yield return k;
    }

    static string FamilyHeading(string key) => key switch
    {
        "ML1100" => "MicroLogix 1100",
        "ML1400" => "MicroLogix 1400",
        "ML1000" => "MicroLogix 1000",
        "ML1200" => "MicroLogix 1200",
        "ML1500" => "MicroLogix 1500",
        "SLC500" => "SLC 500",
        "Logix5000" => "Logix 5000 / ControlLogix",
        "Maple" => "Maple Systems HMI",
        _ => "Other"
    };

    static string FamilyOf(string section, string path, string title, string pub, string? covers)
    {
        var p = path.Replace('\\', '/').ToLowerInvariant();
        var s = section + " " + title + " " + pub + " " + (covers ?? "");
        var sl = s.ToLowerInvariant();

        // Shared 1100/1400: dedicated comms section, or a document the index says covers both,
        // including 1762 expansion I/O used with 1100/1200/1400.
        if (section.StartsWith("1h", StringComparison.OrdinalIgnoreCase)
            || p.Contains("/communications/", StringComparison.Ordinal))
            return "Shared1100_1400";
        // 1762 expansion I/O is listed under the 1400 section but the index says it is used with 1100/1200/1400.
        // Do not treat "does not cover MicroLogix 1100 or 1400" as shared.
        var coverText = sl;
        bool usedWithBoth = coverText.Contains("used with micrologix 1100", StringComparison.Ordinal)
            && coverText.Contains("1400", StringComparison.Ordinal)
            && !coverText.Contains("does not cover", StringComparison.Ordinal)
            && !coverText.Contains("does not include", StringComparison.Ordinal);
        if (pub.StartsWith("1762-PC010", StringComparison.OrdinalIgnoreCase) || usedWithBoth)
            return "Shared1100_1400";

        if (p.Contains("/micrologix-1100/") || pub.StartsWith("1763-", StringComparison.OrdinalIgnoreCase)
            || section.Contains("MicroLogix 1100", StringComparison.OrdinalIgnoreCase))
            return "ML1100";
        if (p.Contains("/micrologix-1400/") || pub.StartsWith("1766-", StringComparison.OrdinalIgnoreCase)
            || (section.StartsWith("## 1.") == false && section.StartsWith("1.", StringComparison.Ordinal) && section.Contains("1400")))
            return "ML1400";
        if (section.Contains("MicroLogix 1400", StringComparison.OrdinalIgnoreCase) && !section.Contains("1100"))
            return "ML1400";
        if (p.Contains("/micrologix-1000/") || pub.StartsWith("1761-UM003", StringComparison.OrdinalIgnoreCase)
            || pub.StartsWith("1761-IN001", StringComparison.OrdinalIgnoreCase)
            || section.Contains("MicroLogix 1000", StringComparison.OrdinalIgnoreCase))
            return "ML1000";
        if (p.Contains("/micrologix-1500/") || pub.StartsWith("1764-", StringComparison.OrdinalIgnoreCase))
            return "ML1500";
        if (p.Contains("/micrologix-1200/") || (pub.StartsWith("1762-", StringComparison.OrdinalIgnoreCase) && !pub.StartsWith("1762-PC010", StringComparison.OrdinalIgnoreCase)))
            return "ML1200";
        if (p.Contains("/slc-500/") || section.Contains("SLC 500", StringComparison.OrdinalIgnoreCase) || pub.StartsWith("1747-", StringComparison.OrdinalIgnoreCase))
            return "SLC500";
        if (p.Contains("/logix-5000/") || section.Contains("Logix", StringComparison.OrdinalIgnoreCase) && sl.Contains("1756"))
            return "Logix5000";
        if (p.Contains("/maple-systems/") || section.Contains("Maple", StringComparison.OrdinalIgnoreCase))
            return "Maple";
        if (p.Contains("/df1-protocol/") || p.Contains("/rslogix-500/") || p.Contains("/rslinx-classic/")
            || section.Contains("DF1", StringComparison.OrdinalIgnoreCase)
            || section.Contains("RSLogix 500", StringComparison.OrdinalIgnoreCase)
            || section.Contains("RSLinx", StringComparison.OrdinalIgnoreCase)
            || section.Contains("family matrix", StringComparison.OrdinalIgnoreCase))
            return "General";
        return "Other";
    }

    static bool IsSingleFamilyManual(string pub, string pathLower)
    {
        // 1763-* and 1766-* user/reference manuals belong to one family even if the covers
        // sentence mentions expansion I/O shared with others.
        return pub.StartsWith("1763-", StringComparison.OrdinalIgnoreCase)
            || pub.StartsWith("1766-", StringComparison.OrdinalIgnoreCase)
            || pathLower.Contains("/micrologix-1100/")
            || pathLower.Contains("/micrologix-1400/");
    }

    static List<string> SplitRow(string line)
    {
        var s = line.Trim();
        if (s.StartsWith('|')) s = s[1..];
        if (s.EndsWith('|')) s = s[..^1];
        return s.Split('|').Select(c => c.Trim()).ToList();
    }

    static string? ResolveExisting(string root, string boxCell, string ownerCell)
    {
        foreach (var raw in Candidates(root, boxCell, ownerCell))
        {
            try
            {
                if (File.Exists(raw)) return System.IO.Path.GetFullPath(raw);
            }
            catch { /* skip */ }
        }
        return null;
    }

    static IEnumerable<string> Candidates(string root, string boxCell, string ownerCell)
    {
        var box = CleanPath(boxCell);
        var ownerPath = CleanPath(ownerCell);
        if (box is not null)
        {
            yield return box;
            var rel = RelFromMarker(box, "/references/");
            if (rel is not null) yield return System.IO.Path.Combine(root, rel);
            yield return System.IO.Path.Combine(root, System.IO.Path.GetFileName(box));
        }
        if (ownerPath is not null)
        {
            yield return ownerPath;
            var rel = RelFromMarker(ownerPath, "\\References\\") ?? RelFromMarker(ownerPath, "/References/");
            if (rel is not null) yield return System.IO.Path.Combine(root, rel);
            var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            if (!string.IsNullOrWhiteSpace(home) && rel is not null)
                yield return System.IO.Path.Combine(home, Studio500.Core.LegacyNames.ReferencesFolder, "References", rel);
            yield return System.IO.Path.Combine(root, System.IO.Path.GetFileName(ownerPath));
        }
        // Filename search only under the library root, not inventing a different manual.
        var name = System.IO.Path.GetFileName(box ?? ownerPath ?? "");
        if (!string.IsNullOrWhiteSpace(name))
        {
            IEnumerable<string> hits;
            try { hits = Directory.EnumerateFiles(root, name, SearchOption.AllDirectories); }
            catch { hits = []; }
            foreach (var h in hits)
            {
                if (h.Replace('\\', '/').Contains("/txt/", StringComparison.OrdinalIgnoreCase)) continue;
                yield return h;
            }
        }
    }

    static string? CleanPath(string cell)
    {
        var s = cell.Trim();
        if (string.IsNullOrWhiteSpace(s) || s is "-" or "n/a" or "N/A") return null;
        int cut = s.IndexOf(" (txt", StringComparison.OrdinalIgnoreCase);
        if (cut >= 0) s = s[..cut].Trim();
        s = s.Trim().Trim('`').Trim();
        return string.IsNullOrWhiteSpace(s) ? null : s;
    }

    static string? RelFromMarker(string path, string marker)
    {
        var p = path.Replace('\\', '/');
        var m = marker.Replace('\\', '/');
        int i = p.IndexOf(m, StringComparison.OrdinalIgnoreCase);
        if (i < 0) return null;
        return p[(i + m.Length)..].Replace('/', System.IO.Path.DirectorySeparatorChar);
    }
}
