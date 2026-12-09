// Copyright (c) Bartlow Enterprises. All rights reserved.
// Controller catalog numbers for Logic (ML1400 job, 11/24/2026). Embedded I/O counts come only from the manuals;
// the embedded I1/O0 file sizes come from the RSLogix 500 exports BlankProgram copies. The .SLC processor type does not
// name the catalog (the ML1400 export says "Bul.1766 MicroLogix 1400 Series B" only), so the chosen catalog lives in a
// small sidecar next to the .SLC: NAME.controller.json. RSLogix 500 never reads it; Machine Sim uses it as --catalog.
using System.Text;
using System.Text.Json;

namespace Studio500.Ladder;

public sealed record ControllerCatalogEntry(
    string Catalog, string Family, string Bulletin, string Power, string DiscreteIo,
    int DigitalIn, int DigitalOut, int AnalogIn, int AnalogOut, string? AnalogRange,
    int EmbeddedInWords, int EmbeddedOutWords, int MaxExpansion, string ProcessorType, string Source)
{
    public bool HasEmbeddedAnalog => AnalogIn > 0 || AnalogOut > 0;

    /// <summary>Where the embedded I:0 / O:0 sizes come from. On every 1400: from RSLogix exports, not real-PLC verified.</summary>
    public string SizesProvenance => Family == "ML1400"
        ? ControllerCatalog.Unverified1400
        : "from SLOTS.SLC and the BENCH_R0 upload of the bench 1763-L16BWA";

    /// <summary>The 1766-UM001P Appendix A "/A" analog heading conflict, shown for every 1400 catalog; null on the 1100.</summary>
    public string? AnalogConflictNote => Family == "ML1400" ? ControllerCatalog.AppendixAAnalogConflict : null;

    /// <summary>One line for menus: "1766-L32BWAA  20 DI, 12 DO, 4 AI, 2 AO".</summary>
    public string Summary => $"{DigitalIn} DI, {DigitalOut} DO" + (HasEmbeddedAnalog ? $", {AnalogIn} AI, {AnalogOut} AO" : ", no embedded analog");

    /// <summary>Embedded I/O addresses on this catalog, as RSLogix text, with their manual lines.</summary>
    public IReadOnlyList<string> EmbeddedAddressLines()
    {
        var l = new List<string>();
        if (Family == "ML1400")
        {
            l.Add("I:0/0 to I:0/15 = inputs I/0 to I/15 (input word 0; 1766-RM001J lines 1362, 1373-1374)");
            l.Add("I:0.1/0 to I:0.1/3 = inputs I/16 to I/19 (input word 1; bit numbers above 15 need the word delimiter, 1766-RM001J lines 1358-1359; " + ControllerCatalog.Unverified1400 + ")");
            l.Add("O:0/0 to O:0/11 = outputs O/0 to O/11 (output word 0; 1766-UM001P lines 1792-1900)");
            if (HasEmbeddedAnalog)
            {
                l.Add("I:0.4 to I:0.7 = analog inputs channels 0 to 3, 0 to 4095 (1766-RM001J lines 1450-1451; 1766-UM001P lines 6568-6570)");
                l.Add("O:0.4 and O:0.5 = analog outputs channels 0 and 1, 0 to 4095 (1766-RM001J lines 1518-1520; 1766-UM001P lines 6592-6596)");
            }
        }
        else
        {
            l.Add("I:0/0 to I:0/9 = inputs I/0 to I/9 (1763-UM001G lines 420, 1601)");
            l.Add("O:0/0 to O:0/5 = outputs O/0 to O/5 (1763-UM001G line 420)");
            l.Add("I:0.4 and I:0.5 = analog inputs channels 0 and 1, 0 to 1023 (1763-RM001D lines 1309-1313; 1763-UM001G lines 5983-5987)");
        }
        return l;
    }
}

public static class ControllerCatalog
{
    /// <summary>Label for 1400 facts that are not in a manual table (the team's ml1400-model-sources.md: UNKNOWN until a real 1400 is on the bench). No 1400 fact here has been checked on a real PLC.</summary>
    public const string Unverified1400 = "from RSLogix exports, not real-PLC verified";

    /// <summary>Same text as Studio500.Sim.SimIoLayout.AppendixAAnalogConflict1400 (Verify checks they match).</summary>
    public const string AppendixAAnalogConflict =
        "Conflict: 1766-UM001P Appendix A (lines 6521-6525, 6567-6619) heads the analog specifications and the 4 analog in / 2 analog out row \"1766-L32AWA/A, 1766-L32BWA/A, 1766-L32BXB/A\"; "
        + "Chapter 1 (lines 512-514, 560-580) and 1766-RM001J (lines 846-873, 1446-1520) give embedded analog only to 1766-L32AWAA, BWAA and BXBA. Studio 500 follows Chapter 1 and RM001J; the \"/A\" heading is unresolved.";

    // No series here: the series comes from the .SLC processor line or the PLC identity (the 8 1400 SLCs say Series A).
    const string Ml1400Type = "Bul.1766     MicroLogix 1400";
    const string Ml1100Type = "Bul.1763     MicroLogix 1100";
    const string Src1400 = "1766-UM001P lines 512-514, 560-580; 1766-RM001J lines 846-873; analog words 1766-RM001J lines 1450-1451, 1518-1520; 7 modules 1766-UM001P line 616; I:0 8 and O:0 6 words (from RSLogix exports, not real-PLC verified): SLOT 0 SCAN_IN 8 SCAN_OUT 6 in both ML1400 Series B exports (bench rev0/BENCH_R0.SLC line 5, source/1121/backup_1400/UNTITLED.SLC line 5).";
    const string Src1100 = "1763-UM001G lines 420, 457-472, 500; analog words 1763-RM001D lines 1309-1313; I:0 6 and O:0 4 words: SLOT 0 SCAN_IN 6 SCAN_OUT 4 in SLOTS.SLC line 5 and the BENCH_R0 upload. BENCH_R0_ML1100.SLC line 5 says SCAN_IN 8 SCAN_OUT 6; the two exports disagree, so Logic always shows the program's own SLOT 0 line.";

    public static readonly IReadOnlyList<ControllerCatalogEntry> All = new[]
    {
        new ControllerCatalogEntry("1763-L16AWA", "ML1100", "1763", "120/240V AC", "10 120V AC inputs, 6 relay outputs", 10, 6, 2, 0, "0 to 1023", 6, 4, 4, Ml1100Type, Src1100),
        new ControllerCatalogEntry("1763-L16BWA", "ML1100", "1763", "120/240V AC", "6 24V DC and 4 high-speed 24V DC inputs, 6 relay outputs", 10, 6, 2, 0, "0 to 1023", 6, 4, 4, Ml1100Type, Src1100),
        new ControllerCatalogEntry("1763-L16BBB", "ML1100", "1763", "24V DC", "6 24V DC and 4 high-speed 24V DC inputs, 2 relay, 2 24V DC FET and 2 high-speed 24V DC FET outputs", 10, 6, 2, 0, "0 to 1023", 6, 4, 4, Ml1100Type, Src1100),
        new ControllerCatalogEntry("1763-L16DWD", "ML1100", "1763", "12 to 24V DC", "6 12 to 24V DC and 4 high-speed 12/24V DC inputs, 6 relay outputs", 10, 6, 2, 0, "0 to 1023", 6, 4, 4, Ml1100Type, Src1100),
        new ControllerCatalogEntry("1766-L32BWA", "ML1400", "1766", "100/240V AC", "12 fast 24V DC inputs, 8 normal 24V DC inputs, 12 relay outputs", 20, 12, 0, 0, null, 8, 6, 7, Ml1400Type, Src1400),
        new ControllerCatalogEntry("1766-L32AWA", "ML1400", "1766", "100/240V AC", "20 120V AC inputs, 12 relay outputs", 20, 12, 0, 0, null, 8, 6, 7, Ml1400Type, Src1400),
        new ControllerCatalogEntry("1766-L32BXB", "ML1400", "1766", "24V DC", "12 fast 24V DC inputs, 8 normal 24V DC inputs, 6 relay outputs, 3 fast DC outputs, 3 normal DC outputs", 20, 12, 0, 0, null, 8, 6, 7, Ml1400Type, Src1400),
        new ControllerCatalogEntry("1766-L32BWAA", "ML1400", "1766", "100/240V AC", "12 fast 24V DC inputs, 8 normal 24V DC inputs, 12 relay outputs", 20, 12, 4, 2, "0 to 4095", 8, 6, 7, Ml1400Type, Src1400),
        new ControllerCatalogEntry("1766-L32AWAA", "ML1400", "1766", "100/240V AC", "20 120V AC inputs, 12 relay outputs", 20, 12, 4, 2, "0 to 4095", 8, 6, 7, Ml1400Type, Src1400),
        new ControllerCatalogEntry("1766-L32BXBA", "ML1400", "1766", "24V DC", "12 fast 24V DC inputs, 8 normal 24V DC inputs, 6 relay outputs, 3 fast DC outputs, 3 normal DC outputs", 20, 12, 4, 2, "0 to 4095", 8, 6, 7, Ml1400Type, Src1400),
    };

    /// <summary>Catalog preselected in the Launcher's New Project dialog (the bench controller).</summary>
    public const string NewProjectDefault = "1763-L16BWA";

    /// <summary>Series offered for Bul.1763 projects (decision 2026-11-24 3:59 PM: RSLogix offers both "Bul.1763
    /// MicroLogix 1100 Series A" and "... Series B"; each project stores and shows its own). New Project default stays B
    /// (the existing template). The catalog type text itself carries no series; the series lives in the .SLC line.</summary>
    public static readonly string[] Series1763 = { "A", "B" };
    public const string DefaultSeries1763 = "B";

    /// <summary>"Bul.1763     MicroLogix 1100 Series A" (the .SLC processor line form).</summary>
    public static string ProcessorTypeWithSeries(ControllerCatalogEntry e, string series) => e.ProcessorType + " Series " + series;

    /// <summary>One line for a catalog dropdown, e.g. "1766-L32BWAA (MicroLogix 1400: 20 DI, 12 DO, 4 AI, 2 AO)".</summary>
    public static string PickerText(ControllerCatalogEntry e)
        => $"{e.Catalog} ({(e.Family == "ML1400" ? "MicroLogix 1400" : "MicroLogix 1100")}: {e.DigitalIn} DI, {e.DigitalOut} DO"
           + (e.AnalogIn > 0 ? $", {e.AnalogIn} AI" : "") + (e.AnalogOut > 0 ? $", {e.AnalogOut} AO" : "") + ")";

    public static ControllerCatalogEntry? Find(string? catalog)
        => All.FirstOrDefault(c => string.Equals(c.Catalog, (catalog ?? "").Trim(), StringComparison.OrdinalIgnoreCase));

    /// <summary>Catalogs for ML1100 or ML1400.</summary>
    public static IReadOnlyList<ControllerCatalogEntry> ForFamily(string? family)
        => All.Where(c => string.Equals(c.Family, family, StringComparison.OrdinalIgnoreCase)).ToList();

    /// <summary>Null when the catalog fits the program's processor; else the reason.</summary>
    public static string? CheckFits(LadderProgram p, string? catalog)
    {
        if (string.IsNullOrWhiteSpace(catalog)) return null;
        var e = Find(catalog);
        if (e is null) return $"{catalog} is not a MicroLogix 1100 or 1400 catalog this editor knows ({string.Join(", ", All.Select(c => c.Catalog))}).";
        var proc = InstructionSets.ProcessorOf(p);
        if (proc is not null && proc != e.Family) return $"{e.Catalog} is a {(e.Family == "ML1400" ? "MicroLogix 1400" : "MicroLogix 1100")} but this program's processor is {proc}.";
        return null;
    }

    /// <summary>
    /// Function and data file differences between the 1100 and the 1400 that the manuals state (Table 10 in 1766-RM001J,
    /// the matching table in 1763-RM001D). Listed for the record; Logic does not add any of them in this build.
    /// </summary>
    public static readonly IReadOnlyList<string> FileDifferences = new[]
    {
        "Function files PTO and PWM on the 1100 are PTOX and PWMX on the 1400: 1763-RM001D lines 1682-1683, 2209-2211; 1766-RM001J lines 1705-1706, 2315-2317.",
        "Communications status: one CS file on the 1100; CS0 and CS2 on the 1400: 1763-RM001D line 1695; 1766-RM001J lines 1716-1721, 2330-2331.",
        "Ethernet status: ES on the 1100, ES1 (Channel 1) on the 1400: 1763-RM001D line 1699; 1766-RM001J lines 1730, 2334.",
        "Data file type (A) ASCII is listed for files 9 to 255 on the 1400 and is not in the 1100 table: 1766-RM001J line 1723; 1763-RM001D lines 1693-1718.",
        "RIX extended routing information: both tables list it; the 1100 table adds OS Series B FRN 4 or later: 1763-RM001D lines 1716-1718; 1766-RM001J lines 1731-1732.",
        "Status file S2: Logic already uses the 1766-RM001J Table 209 offline defaults (words 0 to 65) for both families (StatusFile.cs); no change in this build.",
    };
}

/// <summary>NAME.controller.json next to NAME.SLC: {"schema":"studio500.controller","version":1,"catalog":"1766-L32BWAA"}.</summary>
public static class ControllerSidecar
{
    public const string SchemaName = "studio500.controller";

    public static string PathFor(string slcPath)
        => System.IO.Path.Combine(System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(slcPath)) ?? "", System.IO.Path.GetFileNameWithoutExtension(slcPath) + ".controller.json");

    /// <summary>The catalog in the sidecar, or null when there is none or it is not ours. Never throws.</summary>
    public static string? TryRead(string slcPath)
    {
        try
        {
            var path = PathFor(slcPath);
            if (!File.Exists(path)) return null;
            using var d = JsonDocument.Parse(File.ReadAllText(path));
            var r = d.RootElement;
            if (!r.TryGetProperty("schema", out var s) || s.GetString() != SchemaName) return null;
            var cat = r.TryGetProperty("catalog", out var c) ? c.GetString() : null;
            return ControllerCatalog.Find(cat)?.Catalog;
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException or InvalidOperationException) { return null; }
    }

    /// <summary>The catalog in sidecar text (used by the .s5l project), or null when it is not ours. Never throws.</summary>
    public static string? TryParseText(string text)
    {
        try
        {
            using var d = JsonDocument.Parse(text);
            var r = d.RootElement;
            if (!r.TryGetProperty("schema", out var s) || s.GetString() != SchemaName) return null;
            var cat = r.TryGetProperty("catalog", out var c) ? c.GetString() : null;
            return ControllerCatalog.Find(cat)?.Catalog;
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException) { return null; }
    }

    public static string Text(string catalog, string? serial = null)
        => serial is { Length: > 0 }
            ? "{\n  \"schema\": \"" + SchemaName + "\",\n  \"version\": 1,\n  \"catalog\": \"" + catalog + "\",\n  \"serial\": \"" + serial + "\"\n}\n"
            : "{\n  \"schema\": \"" + SchemaName + "\",\n  \"version\": 1,\n  \"catalog\": \"" + catalog + "\"\n}\n";

    /// <summary>Optional CIP serial in the sidecar (eight hex digits), or null. Never throws. Used by the emulator; Logic does not edit it and Write preserves it.</summary>
    public static string? TryReadSerial(string slcPath)
    {
        try
        {
            var path = PathFor(slcPath);
            if (!File.Exists(path)) return null;
            using var d = JsonDocument.Parse(File.ReadAllText(path));
            var r = d.RootElement;
            if (!r.TryGetProperty("schema", out var s) || s.GetString() != SchemaName) return null;
            var ser = r.TryGetProperty("serial", out var c) ? c.GetString() : null;
            return string.IsNullOrWhiteSpace(ser) ? null : ser.Trim();
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException or InvalidOperationException) { return null; }
    }

    public static void Write(string slcPath, string catalog, bool createNew)
    {
        var path = PathFor(slcPath);
        string? serial = createNew ? null : TryReadSerial(slcPath);
        var bytes = Encoding.UTF8.GetBytes(Text(catalog, serial));
        if (createNew) { using var fs = new FileStream(path, FileMode.CreateNew, FileAccess.Write); fs.Write(bytes); }
        else File.WriteAllBytes(path, bytes);
    }
}
