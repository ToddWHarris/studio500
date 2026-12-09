// Copyright (c) Bartlow Enterprises. All rights reserved.
// Program file rename and properties (item 13), OFFLINE ONLY. RSLogix 500 help:
//   215096 Rename a program file: right-click the program file, Rename, "up to 10 alpha-numeric characters".
//   208629 Change Program File Properties: Name; Type (system or ladder logic, read-only); Description "up to 50
//          characters"; Debug; Allow Online Edits ("invalid for the MicroLogix controllers, with the exception of the
//          MicroLogix 1100 and MicroLogix 1400"); View Disable ("MicroLogix 1400 only. Not available while in the Online
//          mode", needs a configured password).
//   209022 Create Program File: Number, Name (10), Description (50), Debug, Allow Online Edits, View Disable.
// The name is written to the .SLC PROJECT block (a station lines 13-25: '     2 "MAIN"'); the other attributes have no
// place in the .SLC and go in NAME.fileprops.json, only when changed. Files 0 and 1 are system files and cannot be renamed.
// Renaming while online is UNKNOWN (no RSLogix capture), so Logic refuses it online.
namespace Studio500.Ladder;

public sealed record ProgramFileAttributes(string? Description = null, bool? Debug = null, bool? AllowOnlineEdits = null)
{
    public bool IsEmpty => this == new ProgramFileAttributes();
}

public static class ProgramFileProperties
{
    public const string OnlineRefused = "Program file rename and properties are offline only in Logic. Whether RSLogix 500 renames a program file while online is UNKNOWN (not captured).";
    public const string ViewDisableNote = "View Disable (MicroLogix 1400 only, help 208629) locks the file behind the processor password. Logic does not support the password yet, so it is shown disabled.";

    /// <summary>Tree label: "LAD 2 MAIN". RSLogix shows "LAD 2 - MAIN" (2080-RM002D migration guide line 9907: 'LAD 2 - MAIN_PROG').</summary>
    public static string TreeLabel(int number, string? name) => "LAD " + number + (string.IsNullOrWhiteSpace(name) ? "" : " " + name);

    public static string? Name(LadderProgram p, int file) => p.ProjectNames.TryGetValue(file, out var n) ? n : p.FindFile(file)?.Name;

    public static bool AllowOnlineEditsApplies(LadderProgram p) => ControllerIdentityCheck.ProjectBulletin(p) is "1763" or "1766";
    public static bool ViewDisableApplies(LadderProgram p) => ControllerIdentityCheck.ProjectBulletin(p) == "1766";

    public static ProgramFileAttributes Get(LadderProgram p, int file) => p.ProgramFileAttributes.GetValueOrDefault(file) ?? new();

    public static string? CheckRename(LadderProgram p, int file, string name, bool online)
    {
        if (online) return OnlineRefused;
        if (file is 0 or 1) return "Program files 0 and 1 are system files and cannot be renamed.";
        if (p.FindFile(file) is null) return $"Program file {file} is not in this project.";
        return DataFileProperties.CheckName(name.Trim(), "215096");
    }

    /// <summary>Rename (215096). Null when applied or unchanged.</summary>
    public static string? Rename(LadderProgram p, int file, string name, bool online = false)
    {
        if (CheckRename(p, file, name, online) is { } e) return e;
        name = name.Trim();
        if (Name(p, file) == name) return null;
        if (name.Length == 0) p.ProjectNames.Remove(file); else p.ProjectNames[file] = name;
        if (name.Length == 0) p.Docs.FileNames.Remove(file); else p.Docs.FileNames[file] = name;
        p.FindFile(file)!.Name = name.Length == 0 ? null : name;
        return null;
    }

    /// <summary>Create Program File (209022): one new empty ladder file. Number 3 to 255, not already used (2 is the main
    /// file). Ranges ("5-9") from the RSLogix dialog are not built; one file at a time.</summary>
    public static string? Create(LadderProgram p, int number, string name, string description, bool online = false)
    {
        if (online) return "Create Program File is offline only in Logic.";
        if (number < 3 || number > 255) return "Number: 3 to 255 (0 and 1 are system files, 2 is the main program).";
        if (p.FindFile(number) is not null) return $"Program file {number} already exists.";
        if (DataFileProperties.CheckName(name.Trim(), "209022") is { } ne) return ne;
        if (DataFileProperties.CheckDescription(description ?? "") is { } de) return de.Replace("209093", "209022");
        name = name.Trim();
        var f = new ProgramFile(number, name.Length == 0 ? null : name, new List<Rung>());
        int at = p.Files.FindIndex(x => x.Number > number);
        if (at < 0) p.Files.Add(f); else p.Files.Insert(at, f);
        if (name.Length > 0) { p.ProjectNames[number] = name; p.Docs.FileNames[number] = name; }
        if (!string.IsNullOrEmpty(description)) p.ProgramFileAttributes[number] = new ProgramFileAttributes(description);
        return null;
    }

    /// <summary>Apply the Properties dialog (208629). Only what differs is written.</summary>
    public static string? Apply(LadderProgram p, int file, string name, ProgramFileAttributes want, bool online = false)
    {
        if (online) return OnlineRefused;
        if (file is 0 or 1) return "Program files 0 and 1 are system files; their properties are read-only.";
        if (DataFileProperties.CheckDescription(want.Description ?? "") is { } de) return de.Replace("209093", "208629");
        if (want.AllowOnlineEdits is not null && !AllowOnlineEditsApplies(p)) return "Allow Online Edits applies to MicroLogix 1100 and 1400 only (help 208629).";
        if (Rename(p, file, name) is { } re) return re;
        var cur = Get(p, file);
        string? desc = cur.Description is null && string.IsNullOrEmpty(want.Description) ? null : want.Description ?? cur.Description;
        bool? dbg = cur.Debug is null && want.Debug != true ? null : want.Debug ?? cur.Debug;
        bool? aoe = cur.AllowOnlineEdits is null && want.AllowOnlineEdits is null or true ? null : want.AllowOnlineEdits ?? cur.AllowOnlineEdits;
        var next = new ProgramFileAttributes(desc, dbg, aoe);
        if (next.IsEmpty) p.ProgramFileAttributes.Remove(file); else p.ProgramFileAttributes[file] = next;
        return null;
    }
}
