// Copyright (c) Bartlow Enterprises Ltd. All rights reserved.
// Standing Studio 500 rule: in ANY editable module, closing (window X, File > Exit,
// File > Close) or switching project (New, Open, Recent, Import) with unsaved edits asks "Save changes?" with exactly
// three buttons: Save / Don't Save / Cancel. Changes are never discarded silently.
//   Save        saves first; the close or switch goes ahead only when the save succeeded (a cancelled Save As or a
//               failed save keeps the window open with the edits).
//   Don't Save  goes ahead and drops the edits (the user chose it).
//   Cancel      (or closing the prompt itself) stops the close or switch; nothing changes.
// The decision logic lives here with no UI so Verify can drive it; the Avalonia dialog and the Window.Closing guard are in
// Studio500.Desktop/UnsavedGuard.cs (shared by Logic, Machine Sim, Setup and the Launcher).

namespace Studio500.Core.Studio;

public static class UnsavedChanges
{
    public const string Save = "Save";
    public const string DontSave = "Don't Save";
    public const string Cancel = "Cancel";
    public const string Title = "Save changes?";

    /// <summary>The three prompt buttons, in order.</summary>
    public static readonly string[] Buttons = { Save, DontSave, Cancel };

    /// <summary>"Save changes to NAME before you ACTION?"</summary>
    public static string Question(string name, string action)
        => "Save changes to " + (string.IsNullOrWhiteSpace(name) ? "this file" : name) + " before you " + (string.IsNullOrWhiteSpace(action) ? "close" : action) + "?";

    /// <summary>What the caller should do after the prompt.</summary>
    public enum Outcome { Proceed, Stay }

    /// <summary>
    /// The rule itself. Not dirty: proceed with no prompt. Dirty: ask; Save runs <paramref name="save"/> and proceeds only
    /// when it returns true; Don't Save proceeds; Cancel, null (prompt closed) or anything else stays.
    /// </summary>
    public static async Task<Outcome> Resolve(bool dirty, Func<Task<string?>> ask, Func<Task<bool>> save)
    {
        if (!dirty) return Outcome.Proceed;
        var answer = await ask();
        if (answer == Save) return await save() ? Outcome.Proceed : Outcome.Stay;
        return answer == DontSave ? Outcome.Proceed : Outcome.Stay;
    }

    /// <summary>Form dirty check for OK/Cancel style dialogs: the field values when the dialog opened vs now (ordered
    /// "kind#index=value" strings). Differs when any field changed or a field was added or removed.</summary>
    public static bool Differs(IReadOnlyList<string>? opened, IReadOnlyList<string>? now)
    {
        if (opened is null || now is null) return false;
        if (opened.Count != now.Count) return true;
        for (int i = 0; i < opened.Count; i++)
            if (!string.Equals(opened[i], now[i], StringComparison.Ordinal)) return true;
        return false;
    }

    /// <summary>Window title with the dirty marker: "TITLE *" when dirty (one space, one asterisk), else TITLE.</summary>
    public static string DirtyTitle(string title, bool dirty) => dirty ? title + " *" : title;
}
