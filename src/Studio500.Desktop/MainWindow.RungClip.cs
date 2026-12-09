// Copyright (c) Bartlow Enterprises. All rights reserved.
// Logic 1.14.0 (weekend 5 Dec 2026): rung text edit / insert, rung Cut / Copy / Paste, instruction Paste and
// Replace instruction in the offline editor. Every change is one undo step (Ctrl+Z). Online and emulator online
// edits keep their own flow; these items are offline only.
using Avalonia.Controls;
using Avalonia.Input.Platform;
using Studio500.Ladder;

namespace Studio500.Desktop;

public sealed partial class MainWindow
{
    RungClip? _rungClip;
    Instruction? _insClip;

    const string OfflineOnly = "Offline only (go offline, or use Start Rung Edits for an online edit)";

    bool OfflineDoc => _doc is not null && !_monitor.IsOnline && _online is null;

    internal async Task EditRungAsText()
    {
        if (!OfflineDoc) { _status.Text = OfflineOnly; return; }
        if (!await FinishEdit("Edit the rung as text?")) return;
        var f = _doc!.Program.FindFile(_file);
        int idx = _view.SelectedRung;
        if (f is null || idx < 0 || idx >= f.Rungs.Count) { await MessageBox(RungText.EditTitle, "Select a rung first (the END rung cannot be edited)."); return; }
        var dlg = new RungTextWindow($"{RungText.EditTitle}: rung {idx:0000}", RungText.ToText(f.Rungs[idx], _doc.Program),
            t => RungText.Check(_doc.Program, _file, idx, t, insert: false));
        if (await dlg.ShowDialog<bool?>(this) != true || !dlg.Confirmed) return;
        ApplyRungText(idx, dlg.Value, insert: false);
    }

    internal async Task InsertRungFromText()
    {
        if (!OfflineDoc) { _status.Text = OfflineOnly; return; }
        if (!await FinishEdit("Insert a rung from text?")) return;
        var f = _doc!.Program.FindFile(_file);
        if (f is null) return;
        int at = LadderDocument.InsertIndex(f.Rungs.Count, _view.SelectedRung, below: true);
        var dlg = new RungTextWindow($"{RungText.InsertTitle}: new rung {at:0000}", "",
            t => RungText.Check(_doc.Program, _file, at, t, insert: true));
        if (await dlg.ShowDialog<bool?>(this) != true || !dlg.Confirmed) return;
        ApplyRungText(at, dlg.Value, insert: true);
    }

    /// <summary>Checks and the dialogs: apply typed rung text (one undo step). False with the reason in the status line.</summary>
    internal bool ApplyRungText(int index, string text, bool insert)
    {
        if (!OfflineDoc) { _status.Text = OfflineOnly; return false; }
        try { RungText.Apply(_doc!, _file, index, text, insert); }
        catch (InvalidOperationException ex) { _status.Text = ex.Message.Replace("\n", " "); return false; }
        _view.Select(index, null);
        RefreshCanvas(true);
        ScrollToRung(index);
        _status.Text = (insert ? $"Rung {index:0000} inserted from text." : $"Rung {index:0000} changed from text.") + " Undo with Ctrl+Z. Save (Ctrl+S) writes it.";
        return true;
    }

    internal async Task<bool> CopyRungs(bool cut)
    {
        if (!OfflineDoc) { _status.Text = OfflineOnly; return false; }
        if (cut && !await FinishEdit("Cut this rung?")) return false;
        int idx = _view.SelectedRung;
        try { _rungClip = cut ? RungClipboard.Cut(_doc!, _file, new[] { idx }) : RungClipboard.Copy(_doc!.Program, _file, new[] { idx }); }
        catch (InvalidOperationException ex) { _status.Text = ex.Message; return false; }
        try { if (TopLevel.GetTopLevel(this)?.Clipboard is { } cb) await cb.SetTextAsync(_rungClip.Text); }
        catch (Exception ex) { CrashLog.Write("Rung copy: system clipboard not set (Logic's own clip is kept)", ex); }
        if (cut) { RefreshCanvas(true); _view.Select(Math.Min(idx, _doc!.Program.File(_file).Rungs.Count - 1), null); }
        _status.Text = (cut ? "Cut " : "Copied ") + _rungClip.What + ". Paste rung puts it above the selected rung (or above END)." + (cut ? " Undo with Ctrl+Z." : "");
        return true;
    }

    internal async Task<bool> PasteRungs()
    {
        if (!OfflineDoc) { _status.Text = OfflineOnly; return false; }
        if (!await FinishEdit("Paste rungs?")) return false;
        var clip = _rungClip;
        if (clip is null)
        {
            // From the system clipboard: rung text from an .SLC, a report or another Logic (checked line by line first).
            string? text = null;
            try { if (TopLevel.GetTopLevel(this)?.Clipboard is { } cb) text = await cb.TryGetTextAsync(); } catch (Exception ex) { CrashLog.Write("Paste rung: clipboard read failed", ex); }
            var (c, probs) = RungClipboard.FromText(_doc!.Program, _file, text ?? "");
            if (c is null) { await MessageBox("Paste rung", "Nothing pasted:\n- " + string.Join("\n- ", probs)); return false; }
            clip = c;
        }
        var f = _doc!.Program.File(_file);
        int at = RungClipboard.PasteIndex(f.Rungs.Count, _view.SelectedRung);
        try { RungClipboard.Paste(_doc, _file, at, clip); }
        catch (InvalidOperationException ex) { await MessageBox("Paste rung", ex.Message); return false; }
        _view.Select(at, null);
        RefreshCanvas(true);
        ScrollToRung(at);
        _status.Text = $"Pasted {clip.What} at rung {at:0000}. Undo with Ctrl+Z.";
        return true;
    }

    internal bool PasteInstructionClip()
    {
        if (_insClip is not { } clip) return false;
        if (!BeginRungEdit(out _)) return false;
        int idx = _view.SelectedRung;
        var anchor = _view.SelectedElement as Instruction;
        try { _edit!.Change($"Paste {clip.Mnemonic}", (p, r) => RungClipboard.PasteInstruction(p, r, anchor, clip)); }
        catch (InvalidOperationException ex) { _status.Text = ex.Message; return false; }
        RefreshCanvas(true);
        _view.Select(idx, null);
        _status.Text = $"Pasted {clip.Mnemonic} " + (anchor is null ? "at the end of the rung" : "in front of " + anchor.Mnemonic) + ". Accept Rung (Ctrl+Enter) when done.";
        return true;
    }

    internal async Task ReplaceInstruction()
    {
        if (_doc is null || _view.SelectedElement is not Instruction cur) { await MessageBox("Replace instruction", "Select an instruction first."); return; }
        var cands = InstructionReplace.Candidates(_doc.Program, cur.Mnemonic);
        if (cands.Count == 0) { await MessageBox("Replace instruction", $"No instruction in this processor's list takes the same operands as {cur.Mnemonic}."); return; }
        var pick = await Ui.Ask(this, "Replace instruction", $"Replace {cur.Mnemonic} with (the operands are kept):", cands.Append("Cancel").ToArray());
        if (pick is null || pick == "Cancel") return;
        ReplaceSelectedWith(pick);
    }

    /// <summary>Checks and the dialog: replace the selected instruction inside a rung edit.</summary>
    internal bool ReplaceSelectedWith(string mnemonic)
    {
        if (_view.SelectedElement is not Instruction cur || !BeginRungEdit(out _)) return false;
        int idx = _view.SelectedRung;
        Instruction? made = null;
        try { _edit!.Change($"Replace {cur.Mnemonic} with {mnemonic}", (p, r) => made = InstructionReplace.Replace(p, r, FindSame(r, cur) ?? cur, mnemonic)); }
        catch (InvalidOperationException ex) { _status.Text = ex.Message; return false; }
        RefreshCanvas(true);
        _view.Select(idx, made);
        _status.Text = $"{cur.Mnemonic} replaced with {mnemonic}. Accept Rung (Ctrl+Enter) when done, or Undo.";
        return true;
    }

    /// <summary>The instruction in the edit copy at the same walk position as <paramref name="cur"/>.</summary>
    static Instruction? FindSame(Rung r, Instruction cur)
    {
        var list = ProgramVerifier.Walk(r.Elements).Select(x => x.Ins).ToList();
        if (list.Contains(cur)) return cur;
        return list.FirstOrDefault(i => i.Mnemonic == cur.Mnemonic && i.Operands.SequenceEqual(cur.Operands));
    }
}

public sealed partial class MainWindow
{
    const string UserTabHelp = "User tab: type the instruction mnemonics in the order you want them, separated by spaces (for example XIC XIO OTE OTL OTU ONS TON CTU MOV EQU). "
        + "Only instructions in Logic's instruction table can go on it. An instruction the open processor does not have shows greyed. Saved for this Windows user, not in the project.";

    internal async Task CustomizeUserTab()
    {
        var dlg = new RungTextWindow("Customize User tab", string.Join(" ", UserTab.Current), t =>
        {
            var (list, probs) = UserTab.Parse(t);
            var r = new RungTextResult { Text = string.Join(" ", list) };
            foreach (var pr in probs) r.Problems.Add(new RungTextProblem(Severity.Error, pr));
            return r;
        }, UserTabHelp);
        if (await dlg.ShowDialog<bool?>(this) != true || !dlg.Confirmed) return;
        var (l, p2) = UserTab.Parse(dlg.Value);
        if (p2.Count > 0) return;
        _chrome.Bar.ChangeUserTab(l, "User tab set to " + string.Join(" ", l) + ".");
    }
}
