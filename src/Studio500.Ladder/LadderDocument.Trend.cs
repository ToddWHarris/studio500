// Copyright (c) Bartlow Enterprises. All rights reserved.
// Trend definitions of an open Logic project (project.json member "trends"). Kept in a separate file so the trend work
// does not touch LadderDocument.cs. Saving the definitions writes the manifest and marks the document changed, so the next
// Save writes them with the program. Trend sample data is never saved (RSLogix 500 does not retain it either).
using System.Text.Json.Nodes;

namespace Studio500.Ladder;

public sealed partial class LadderDocument
{
    /// <summary>The trends saved in this project (a copy; use SetTrends to change them).</summary>
    public List<TrendDefinition> GetTrends() => Project is null ? new() : TrendStore.Load(Project.Manifest);

    /// <summary>Replace the project's trends. Creates the native project container first when the document is still an
    /// imported .SLC (the same container Save As would create). Marks the document as having unsaved changes.</summary>
    public void SetTrends(IReadOnlyList<TrendDefinition> trends)
    {
        if (Project is null)
        {
            if (trends.Count == 0) return;
            Project = LogicProject.FromProgram(Program, SafeName());
        }
        var before = Project.Manifest[TrendStore.Key]?.ToJsonString();
        TrendStore.Save(Project.Manifest, trends);
        if (before != Project.Manifest[TrendStore.Key]?.ToJsonString()) Dirty = true;
    }

    string SafeName() => LadderApi.SafeProjectName(Program.Name) is { Length: > 0 } nm ? nm : "Program";
}
