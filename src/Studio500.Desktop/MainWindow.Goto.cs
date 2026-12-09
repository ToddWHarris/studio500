// Copyright (c) Bartlow Enterprises. All rights reserved.
// Search > Goto (Ctrl+G), 5 Dec 2026. Logic: GotoWindow + Studio500.Ladder.GotoResolver. See those files for what is cited from
// RSLogix 500 (help 199716; LG500-GR002J-EN-E p. 31 and 36) and what is our design.
using Avalonia.Controls;
using Avalonia.Input;
using Studio500.Ladder;

namespace Studio500.Desktop;

public sealed partial class MainWindow
{
    readonly GotoState _gotoState = new();

    /// <summary>The Search &gt; Goto menu item (Ctrl+G). Added to BuildSearchMenu in MainWindow.FindReplace.cs.</summary>
    MenuItem GotoMenuItem() => Item("_Goto...", () => ShowGoto(), Key.G, KeyModifiers.Control);

    /// <summary>Open the Goto window. Not available while a rung edit is open, and with no project open it says so.</summary>
    internal GotoWindow? ShowGoto(string? text = null)
    {
        if (_doc is null) { _status.Text = "Goto: open a program first."; return null; }
        var existing = _children.OfType<GotoWindow>().FirstOrDefault(c => c.IsVisible);
        if (existing is not null) { existing.Activate(); return existing; }
        if (text is not null) { _gotoState.Text = text; _gotoState.LastKey = ""; }
        var w = new GotoWindow(VisibleProgram, _file, _gotoState, (t, occ) => GotoTo(t));
        w.Closed += (_, _) => _gotoState.Text = w.Entry.Text ?? "";
        ShowChild(w);
        return w;
    }

    /// <summary>Carry out a resolved Goto target in the editor.</summary>
    internal bool GotoTo(GotoTarget t)
    {
        if (_doc is null || !t.Ok) return false;
        switch (t.Kind)
        {
            case GotoKind.Rung:
                JumpToRung(t.File, t.Rung, 0, null);
                _status.Text = "Goto: " + t.Message;
                return true;
            case GotoKind.Address:
                JumpToRung(t.File, t.Rung, t.Instruction, t.Address, t.Mnemonic);
                _status.Text = "Goto: " + t.Message;
                return true;
            default:
                return GotoDataTarget(t);
        }
    }

    bool GotoDataTarget(GotoTarget t)
    {
        if (t.DataKey is not { } key) return false;
        if (!_doc!.Program.Data.ContainsKey(key) && key != "S2") { _status.Text = "Goto: data file " + key + " is not in the project."; return false; }
        OpenDataWindow(key, newWindow: false);
        var w = _children.OfType<DataFileWindow>().FirstOrDefault(c => c.Key == key);
        bool cell = key == "S2" || w is null;
        if (w is not null && t.CellCandidates is { Count: > 0 } c)
            foreach (var cand in c) if (w.GotoAddress(cand)) { cell = true; break; }
        if (w is not null && t.CellCandidates is { Count: 0 }) cell = true;   // data file only
        _status.Text = "Goto: " + t.Message + (cell ? "" : "; the element is not a cell in this view (select it by hand).");
        return true;
    }
}
