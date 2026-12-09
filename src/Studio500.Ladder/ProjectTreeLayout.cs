// Copyright (c) Bartlow Enterprises. All rights reserved.
// Project tree layout (Logic 1.6.3), matched to the owner's RSLogix 500 capture of an upload from a cleared ML1100
// (4:08 PM 2026-11-24, attachment b10e3ef3...png):
//   Project > Help; Controller (Controller Properties, Processor Status, Function Files, IO Configuration, Channel
//   Configuration); Program Files (SYS 0 -, SYS 1 -, LAD 2 -); Data Files (Cross Reference, O0 - OUTPUT, I1 - INPUT,
//   S2 - STATUS, B3 - BINARY, T4 - TIMER, C5 - COUNTER, R6 - CONTROL, N7 - INTEGER); Data Logging (Configuration,
//   Status); RCP Configuration Files; Force Files (O0 - OUTPUT, I1 - INPUT); Custom Data Monitors (CDM 0 - Untitled);
//   Custom Graphical Monitors; Recipe Monitors. One more node below Recipe Monitors is cut off in the capture (UNKNOWN).
// Nodes Logic has no editor for are display nodes (greyed, "Not yet supported").
// LAD labels keep the item 13 decision "LAD # NAME" (ProgramFileProperties.TreeLabel); RSLogix shows "LAD 2 -".
namespace Studio500.Ladder;

public sealed record TreeSpec(string Header, string Kind, int? Number = null, string? Key = null, bool Display = false)
{
    public List<TreeSpec> Children { get; } = new();
    public TreeSpec Add(TreeSpec c) { Children.Add(c); return this; }
}

public static class ProjectTreeLayout
{
    /// <summary>Default data file names shown when a file has no name (capture 4:08 PM). Types not in the capture
    /// (F, L, ST, A, MG, PD, ...) show "X# -" (their RSLogix default name is UNCONFIRMED).</summary>
    public static readonly IReadOnlyDictionary<string, string> CapturedDefaultNames = new Dictionary<string, string>
    {
        ["O"] = "OUTPUT", ["I"] = "INPUT", ["S"] = "STATUS", ["B"] = "BINARY",
        ["T"] = "TIMER", ["C"] = "COUNTER", ["R"] = "CONTROL", ["N"] = "INTEGER",
    };

    public static readonly string[] TopLevel =
    {
        "Help", "Controller", "Program Files", "Data Files", "Data Logging", "RCP Configuration Files",
        "Force Files", "Custom Data Monitors", "Custom Graphical Monitors", "Recipe Monitors",
    };

    public static readonly string[] ControllerChildren =
        { "Controller Properties", "Processor Status", "Function Files", "IO Configuration", "Channel Configuration" };

    public static string SysLabel(int n) => "SYS " + n + " -";

    public static string DataLabel(LadderProgram p, DataFile df)
    {
        var name = p.Docs.DataFileComments.GetValueOrDefault(df.FileNumber);
        if (string.IsNullOrWhiteSpace(name)) name = CapturedDefaultNames.GetValueOrDefault(df.TypeName, "");
        return (df.TypeName + df.FileNumber + " - " + name).TrimEnd();
    }

    public static TreeSpec Build(LadderProgram p)
    {
        var root = new TreeSpec("Project", "project");
        root.Add(new TreeSpec("Help", "help", Display: true));
        var ctrl = new TreeSpec("Controller", "folder");
        ctrl.Add(new("Controller Properties", "ctrlProps")).Add(new("Processor Status", "status"))
            .Add(new("Function Files", "funcFiles")).Add(new("IO Configuration", "ioCfg")).Add(new("Channel Configuration", "chanCfg"));
        root.Add(ctrl);
        var progs = new TreeSpec("Program Files", "folder");
        progs.Add(new(SysLabel(0), "sys", 0, Display: true)).Add(new(SysLabel(1), "sys", 1, Display: true));
        foreach (var f in p.Files.Where(f => f.Number >= 2).OrderBy(f => f.Number))
            progs.Add(new(ProgramFileProperties.TreeLabel(f.Number, ProgramFileProperties.Name(p, f.Number)), "lad", f.Number));
        root.Add(progs);
        var data = new TreeSpec("Data Files", "folder");
        data.Add(new("Cross Reference", "xref", Display: true));
        foreach (var df in p.Data.Values.OrderBy(d => d.FileNumber))
            data.Add(new(DataLabel(p, df), "data", df.FileNumber, df.Key));
        root.Add(data);
        root.Add(new TreeSpec("Data Logging", "folder", Display: true)
            .Add(new("Configuration", "dlogCfg", Display: true)).Add(new("Status", "dlogStatus", Display: true)));
        root.Add(new TreeSpec("RCP Configuration Files", "rcp", Display: true));
        root.Add(new TreeSpec("Force Files", "folder").Add(new("O0 - OUTPUT", "forceO")).Add(new("I1 - INPUT", "forceI")));
        root.Add(new TreeSpec("Custom Data Monitors", "folder", Display: true).Add(new("CDM 0 - Untitled", "cdm", 0, Display: true)));
        root.Add(new TreeSpec("Custom Graphical Monitors", "cgm", Display: true));
        root.Add(new TreeSpec("Recipe Monitors", "recipe", Display: true));
        return root;
    }

    /// <summary>Indented text of the tree (for checks and the report).</summary>
    public static string Text(TreeSpec t, int depth = 0)
        => new string(' ', depth * 2) + t.Header + "\n" + string.Concat(t.Children.Select(c => Text(c, depth + 1)));

    /// <summary>Status bar after opening a cleared upload offline: '000:0000 | 2:00 | READ | Disabled' (capture 4:08 PM).
    /// After Clear Processor Memory closes the project the capture shows '0:0000 | 2:00 | READ | Disabled'.</summary>
    /// <summary>Data table bytes after Clear Processor Memory (, /memory/clear rewrite of SYS 0 332 B, 0x24 and
    /// LAD 2 END only; SYS 0 checksum 0x4137), re-proven by batch2-check with a real A2 upload of a cleared EMU1 copy.
    /// The tree shows the element counts the upload reports, which equal these bytes / 2 (T4, C5, R6: 3 words each).</summary>
    public static readonly IReadOnlyDictionary<string, int> ClearedDataBytes = new Dictionary<string, int>
    {
        ["O0"] = 8, ["I1"] = 12, ["S2"] = 132, ["B3"] = 2, ["T4"] = 6, ["C5"] = 6, ["R6"] = 6, ["N7"] = 2,
    };
    /// <summary>SYS 0 checksum after a clear: 0xAA91 on the bench ML1100 (Studio500-sent clear, 2026-11-24 5:08 PM ET) and in
    /// the team's emulator since his 5:28 PM ClearedProcessorMemory template (ML1100.RSS COMPILER_ObjectData). His earlier
    /// /memory/clear gave 0x4137, which did not match the bench.</summary>
    public const int ClearedSys0Checksum = 0xAA91;

    public const string ClearedUploadStatus = "000:0000 | 2:00 | READ | Disabled";
}
