// Copyright (c) Bartlow Enterprises. All rights reserved.
// LadderDocument and the native Logic project: open, import an .SLC, save, export.
using Studio500.Core.Studio;

namespace Studio500.Ladder;

public sealed partial class LadderDocument
{
    /// <summary>The native project behind this document, or null for a program opened the legacy way (upload folder).</summary>
    public LogicProject? Project { get; set; }

    /// <summary>True when CurrentPath is a .s5l project file.</summary>
    public bool IsProjectFile => LogicProjectArchive.IsProjectPath(CurrentPath);

    /// <summary>Open a .s5l project.</summary>
    public static LadderDocument OpenProject(string s5lPath)
    {
        var (lp, program) = LogicProject.Open(s5lPath);
        var d = new LadderDocument(program) { Project = lp };
        d.CurrentPath = Path.GetFullPath(s5lPath);
        d.ProtectedPaths.Remove(d.CurrentPath);   // the project file itself is ours to save (with a backup)
        return d;
    }

    /// <summary>File &gt; Import &gt; RSLogix 500 (.SLC): a new, not yet saved project (CurrentPath null, so Save asks
    /// Save As). The .SLC and its text files are protected and only read.</summary>
    public static LadderDocument ImportSlc(string slcPath, string appVersion)
    {
        var (lp, program) = LogicProject.Import(slcPath, appVersion);
        var d = new LadderDocument(program) { Project = lp };
        d.CurrentPath = null;
        foreach (var s in lp.Sources) d.ProtectedPaths.Add(Path.Combine(Path.GetDirectoryName(Path.GetFullPath(slcPath))!, s.Name));
        return d;
    }

    /// <summary>Save the project to path (or CurrentPath). A program without a project yet gets one named after the file.
    /// Returns the backup of the previous file, or null.</summary>
    public string? SaveProject(string? path, string appVersion, DateTime? now = null)
    {
        var dest = path ?? CurrentPath;
        if (string.IsNullOrWhiteSpace(dest) || !LogicProjectArchive.IsProjectPath(dest))
            throw new InvalidOperationException("Save needs a .s5l path; use Save As.");
        var full = Path.GetFullPath(LogicProjectArchive.LowercaseExtension(dest));
        if (ProtectedPaths.Contains(full)) throw new InvalidOperationException("refusing to overwrite a source file");
        Project ??= LogicProject.FromProgram(Program, Path.GetFileNameWithoutExtension(full), now);
        var bak = Project.Save(Program, full, appVersion, now);
        _savedByUs.Add(full);
        var before = CurrentPath;
        CurrentPath = full;
        Dirty = false;
        // Auto-recovery files (AutoRecovery) are only for unsaved edits: a successful Save or Save As ends them.
        AutoRecovery.Discard(full);
        if (before is not null) AutoRecovery.Discard(before);
        return bak;
    }

    /// <summary>File &gt; Export &gt; RSLogix 500 (.SLC). Needs a project (import or open one first).</summary>
    public List<ExportedFile> ExportSlc(string folder, DateTime? now = null)
    {
        if (Project is null) throw new InvalidOperationException("Export needs a Studio 500 Logic project: import the .SLC or open a .s5l first.");
        return Project.Export(Program, folder, now);
    }
}
