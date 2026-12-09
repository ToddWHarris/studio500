// Copyright (c) Bartlow Enterprises. All rights reserved.
// Controller Properties vs the PLC's own identity (EtherNet/IP List Identity product name, e.g. "1763-L16BWA B/9.00").
// Nothing here is hard-coded to an expected controller: the project side comes from the .SLC processor line
// ("Bul.1766     MicroLogix 1400 Series A") and NAME.controller.json; the PLC side from the identity read on Go Online.
using System.Text.RegularExpressions;

namespace Studio500.Ladder;

public static partial class ControllerIdentityCheck
{
    [GeneratedRegex(@"Bul\.(\d{4})")] private static partial Regex BulRx();
    [GeneratedRegex(@"Series\s+([A-Z])\b")] private static partial Regex SeriesRx();
    [GeneratedRegex(@"^(\d{4})-")] private static partial Regex CatBulRx();

    /// <summary>"1763" from "Bul.1763     MicroLogix 1100 Series B"; null when the line has no Bul. number.</summary>
    public static string? ProjectBulletin(LadderProgram p) => BulRx().Match(p.Processor ?? "") is { Success: true } m ? m.Groups[1].Value : null;

    /// <summary>"A" from "... Series A"; null when the processor line names no series.</summary>
    public static string? ProjectSeries(LadderProgram p) => SeriesRx().Match(p.Processor ?? "") is { Success: true } m ? m.Groups[1].Value : null;

    public static string? CatalogBulletin(string? catalog) => CatBulRx().Match(catalog ?? "") is { Success: true } m ? m.Groups[1].Value : null;

    /// <summary>
    /// Bul.1763 (MicroLogix 1100) projects have a fixed catalog family: the four 1763-L16 catalogs share the embedded
    /// file sizes (ControllerCatalog Src1100), so Logic shows no catalog choice and Machine Sim uses the 1100 layout.
    /// </summary>
    public static bool IsFixedCatalog(LadderProgram p) => ProjectBulletin(p) == "1763";

    /// <summary>The catalog Machine Sim sizes slot 0 from: the sidecar when set, else the fixed 1100 layout on Bul.1763, else null (choose one).</summary>
    public static string? SimCatalog(LadderProgram p)
        => p.ControllerCatalog ?? (IsFixedCatalog(p) ? ControllerCatalog.NewProjectDefault : null);

    /// <summary>
    /// Differences between the project and the PLC identity, one line each; empty when they agree.
    /// plcCatalog and plcSeries come from PlcIdentityProbe.ParseProductName; a null side is not compared.
    /// </summary>
    /// <summary>Series differences are information only (decision 2026-11-24 3:59 PM).</summary>
    public const string SeriesNote = "Information only; Logic does not block. What RSLogix 500 does here is UNKNOWN.";

    public static IReadOnlyList<string> Mismatches(LadderProgram p, string? plcProductName, string? plcCatalog, string? plcSeries)
    {
        var l = new List<string>();
        if (string.IsNullOrWhiteSpace(plcProductName)) return l;
        string? projBul = ProjectBulletin(p), plcBul = CatalogBulletin(plcCatalog);
        if (projBul is not null && plcBul is not null && projBul != plcBul)
            l.Add($"Processor: the project is Bul.{projBul} (.SLC processor line \"{(p.Processor ?? "").Trim()}\") but the PLC reports {plcProductName} (Bul.{plcBul}).");
        if (p.ControllerCatalog is { } cc && plcCatalog is not null && !string.Equals(cc, plcCatalog, StringComparison.OrdinalIgnoreCase))
            l.Add($"Catalog: NAME.controller.json says {cc} but the PLC reports {plcCatalog}.");
        if (ProjectSeries(p) is { } ps && plcSeries is not null && ps != plcSeries && (projBul is null || projBul == plcBul))
            l.Add($"Series: the .SLC processor line says Series {ps} but the PLC reports series {plcSeries}. " + SeriesNote);
        return l;
    }

    /// <summary>Null when "Use PLC identity" can set the catalog; else why not (it never rewrites the .SLC processor line).</summary>
    public static string? CanUsePlcCatalog(LadderProgram p, string? plcCatalog)
    {
        if (plcCatalog is null) return "The PLC product name does not contain a catalog number.";
        if (ControllerCatalog.Find(plcCatalog) is null) return $"{plcCatalog} is not a catalog this editor knows.";
        return ControllerCatalog.CheckFits(p, plcCatalog);
    }
}
