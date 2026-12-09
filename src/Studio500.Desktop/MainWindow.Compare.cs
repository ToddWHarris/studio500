// Copyright (c) Bartlow Enterprises. All rights reserved.
// Tools > Compare (5 Dec 2026). RSLogix 500: Tools > Compare opens Compare Projects (help 199331). Read-only; see CompareWindow.
using Avalonia.Controls;
using Studio500.Ladder;

namespace Studio500.Desktop;

public sealed partial class MainWindow
{
    MenuItem CompareMenuItem() => Item("_Compare...", () => ShowCompare());

    /// <summary>Open the Compare window. The base project defaults to the project open now (a snapshot of what Logic shows).</summary>
    internal CompareWindow ShowCompare()
    {
        var existing = _children.OfType<CompareWindow>().FirstOrDefault(c => c.IsVisible);
        if (existing is not null) { existing.Activate(); return existing; }
        var w = new CompareWindow(() => _doc is null ? null : VisibleProgram.Clone(), () => _doc?.CurrentPath, CompareJumpTo);
        ShowChild(w);
        return w;
    }

    /// <summary>Carry out a Compare row jump in the Logic editor (base side, which is the open project).</summary>
    bool CompareJumpTo(CompareJump j)
    {
        if (_doc is null) return false;
        switch (j.Kind)
        {
            case CompareJumpKind.Rung:
                JumpToRung(j.File, j.Rung, 0, null);
                _status.Text = "Compare: " + CrossReference.GoToRungLabel(j.File, j.Rung);
                return true;
            case CompareJumpKind.DataElement:
                return GotoTo(GotoResolver.Resolve(VisibleProgram, j.Text ?? "", GotoMode.DataFile, _file));
            case CompareJumpKind.DataFile:
                return GotoTo(GotoResolver.Resolve(VisibleProgram, j.Text ?? "", GotoMode.DataFile, _file));
            default:
            {
                // An address from a data element, symbol or description row: the ladder use when there is one, else the data file cell.
                var prog = VisibleProgram;
                var t = GotoResolver.Resolve(prog, j.Text ?? "", GotoMode.Auto, _file);
                if (!t.Ok) _status.Text = "Compare: " + t.Message;
                return GotoTo(t);
            }
        }
    }
}
