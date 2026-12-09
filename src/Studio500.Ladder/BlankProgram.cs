// Copyright (c) Bartlow Enterprises Ltd. All rights reserved.
// Blank .SLC for a new Studio 500 project. START/SLOT headers are taken from
// real RSLogix 500 exports (ML1100: BENCH_R0_ML1100.SLC; ML1400: source/1121
// untitled). Ladder 2 is a single empty rung (SOR EOR). Data tables are the
// usual default files; no program logic is invented.

namespace Studio500.Ladder;

public static class BlankProgram
{
    // Verbatim START/SLOT from bench/rev0/BENCH_R0_ML1100.SLC
    const string HeaderMl1100 =
        "START Bul.1763    % Bul.1763     MicroLogix 1100 Series B %\r\n" +
        "\r\n" +
        "% PROCESSOR RACK CONFIGURATION INFORMATION %\r\n" +
        "% SLOT CONFIGURATION INFORMATION %\r\n" +
        "SLOT 0 Bul.1763    % Bul.1763     MicroLogix 1100 Series B %  SCAN_IN 8 SCAN_OUT 6  G_FILE 17\r\n" +
        "     526 0 0 0 0 0 0 0 0 0 0 0 0 0 0 255 255 IOCARD 4096 0 8 0 0 6 0 0 0 2 0 0\r\n" +
        "\r\n" +
        "\r\n";

    // Verbatim START/SLOT from bench/source/1121/backup_1400/UNTITLED.SLC
    const string HeaderMl1400 =
        "START Bul.1766    % Bul.1766     MicroLogix 1400 Series B %\r\n" +
        "\r\n" +
        "% PROCESSOR RACK CONFIGURATION INFORMATION %\r\n" +
        "% SLOT CONFIGURATION INFORMATION %\r\n" +
        "SLOT 0 Bul.1766    % Bul.1766     MicroLogix 1400 Series B %  SCAN_IN 8 SCAN_OUT 6  G_FILE 17\r\n" +
        "     526 0 0 0 0 0 0 0 0 0 0 0 0 0 0 255 255 IOCARD 4096 0 8 0 0 6 0 0 0 2 0 0\r\n" +
        "\r\n" +
        "\r\n";

    // Status file words from that same ML1400 untitled export (S:57 is 1400).
    static readonly int[] StatusMl1400 =
    [
        0, 1, 0, 2560, 0, 0, 0, 0, 0, 0,
        0, -1, -1, 0, 0, 0, 0, 0, 0, 0,
        0, 0, 0, 0, 0, 0, 0, 0, 0, 0,
        0, 0, 0, 0, 0, 0, 0, 0, 0, 0,
        0, 0, 0, 0, 0, 0, 0, 0, 0, 0,
        0, 0, 0, 0, 0, 0, 0, 1400, 0, 0,
        17221, 0, 0, -28408, 1324, 0
    ];

    public static LadderProgram Create(string processorId, string projectName)
    {
        if (string.IsNullOrWhiteSpace(projectName))
            throw new ArgumentException("Project name is required.");
        var id = processorId.Trim().ToUpperInvariant();
        return id switch
        {
            "ML1100" => Build(projectName, "Bul.1763     MicroLogix 1100 Series B", HeaderMl1100, includeIoStatus: false),
            "ML1400" => Build(projectName, "Bul.1766     MicroLogix 1400 Series B", HeaderMl1400, includeIoStatus: true),
            _ => throw new ArgumentException("New Project currently offers MicroLogix 1100 and MicroLogix 1400 only.")
        };
    }

    public static void WriteFile(string path, string processorId, string projectName)
    {
        var p = Create(processorId, projectName);
        File.WriteAllText(path, SlcFormat.Write(p));
    }

    /// <summary>
    /// New project for a chosen catalog number (1763-L16xxx or 1766-L32xxx). The .SLC is the same RSLogix header as
    /// Create(processorId): the processor type line does not name the catalog, so the catalog goes into
    /// NAME.controller.json beside it (ControllerSidecar). Throws when the catalog does not fit the processor.
    /// </summary>
    public static LadderProgram Create(string processorId, string projectName, string? catalog)
    {
        var p = Create(processorId, projectName);
        if (catalog is null) return p;
        var why = ControllerCatalog.CheckFits(p, catalog);
        if (why is not null) throw new ArgumentException(why);
        p.ControllerCatalog = ControllerCatalog.Find(catalog)!.Catalog;
        return p;
    }

    /// <summary>Bul.1763 only: set the series letter in the processor line and in the START / SLOT 0 header lines.
    /// Only the letter changes; whether RSLogix's Series A template differs in any other header field is UNCONFIRMED.</summary>
    public static void SetSeries1763(LadderProgram p, string series)
    {
        if (!ControllerCatalog.Series1763.Contains(series)) throw new ArgumentException("Series must be A or B for MicroLogix 1100.");
        if (ControllerIdentityCheck.ProjectBulletin(p) != "1763") throw new ArgumentException("Series choice applies to Bul.1763 (MicroLogix 1100) projects only.");
        const string from = "MicroLogix 1100 Series B";
        string to = "MicroLogix 1100 Series " + series;
        p.Processor = p.Processor?.Replace(from, to, StringComparison.Ordinal);
        p.SlcHeaderText = p.SlcHeaderText?.Replace(from, to, StringComparison.Ordinal);
    }

    public static void WriteFile(string path, string processorId, string projectName, string? catalog, string? series = null)
    {
        var p = Create(processorId, projectName, catalog);
        if (series is not null && series != ControllerCatalog.DefaultSeries1763) SetSeries1763(p, series);
        File.WriteAllText(path, SlcFormat.Write(p));
        if (p.ControllerCatalog is { } c) ControllerSidecar.Write(path, c, createNew: false);
    }

    static LadderProgram Build(string name, string processor, string header, bool includeIoStatus)
    {
        var files = new[] { new ProgramFile(2, "MAIN_PROG", [new Rung(0, Array.Empty<LadderElement>())]) };
        var data = new Dictionary<string, DataFile>(StringComparer.Ordinal);
        if (includeIoStatus)
        {
            data["O0"] = new DataFile("O", 0, new int[6]);
            data["I1"] = new DataFile("I", 1, new int[8]);
        }
        data["B3"] = new DataFile("B", 3, [0]);
        data["T4"] = new DataFile("T", 4, [0, 0, 0]);
        data["C5"] = new DataFile("C", 5, [0, 0, 0]);
        data["R6"] = new DataFile("R", 6, [0, 0, 0]);
        data["N7"] = new DataFile("N", 7, [0]);
        if (includeIoStatus)
            data["F8"] = new DataFile("F", 8, [0, 0]);

        var p = new LadderProgram(name, processor, files, data)
        {
            SourceKind = ProgramSourceKind.Slc,
            SlcHeaderText = header,
            ProcessorOverride = includeIoStatus ? "ML1400" : "ML1100"
        };
        p.ProjectNames[2] = "MAIN_PROG";
        if (includeIoStatus)
        {
            // O and I stay in the .SLC DATA list for ML1400 as before. S2 is in-memory only
            // (RSLogix .SLC exports do not carry a DATA S section) with documented defaults.
            foreach (var key in new[] { "O:0", "I:0", "B3:0", "T4:0", "C5:0", "R6:0", "N7:0", "F8:0" })
                p.DataOrder.Add(key);
        }
        else
        {
            foreach (var key in new[] { "B3:0", "T4:0", "C5:0", "R6:0", "N7:0" })
                p.DataOrder.Add(key);
        }
        StatusFile.EnsureOfflineDefaults(p);
        p.ChannelConfig = ChannelConfig.OfflineDefaults(includeIoStatus ? "ML1400" : "ML1100");
        return p;
    }
}
