// Copyright (c) Bartlow Enterprises. All rights reserved.
// (Logic 1.11.0): branches as in RSLogix 500 (help 199367, 199352, 199640, 199349, 199875). See BranchEdit.
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Studio500.Ladder;

namespace Studio500.Desktop;

public sealed partial class MainWindow
{
    BranchEdit.Clip? _branchClip;

    void WireBranches()
    {
        _view.BranchDropped += OnBranchDropped;
    }

    /// <summary>One branch change inside the rung edit (started if needed), with the selection it leaves.</summary>
    bool BranchChange(string label, Func<Rung, LadderElement?, int?, (LadderElement? Sel, int? Leg)> change)
    {
        if (_doc is null || !BeginRungEdit(out _) || _edit is null) return false;
        int idx = _view.SelectedRung;
        var selEl = _view.SelectedElement; var selLeg = _view.SelectedLeg;
        (LadderElement? Sel, int? Leg) after = (null, null);
        try { _edit.Change(label, (_, r) => after = change(r, selEl, selLeg)); }
        catch (Exception ex)
        {
            RefreshCanvas(true);
            _ = MessageBox(label, ex.Message);
            return false;
        }
        RefreshCanvas(true);
        _view.Select(idx, after.Sel, after.Leg);
        _status.Text = label + ". Accept Rung (Ctrl+Enter) keeps it; Ctrl+Z undoes it.";
        return true;
    }

    /// <summary>Insert New Branch / Append New Branch on an instruction (help 199349), the Branch icon (help 199367).</summary>
    internal bool NewBranch(bool append) =>
        BranchChange(append ? BranchEdit.AppendNewBranch : BranchEdit.InsertNewBranch, (r, sel, leg) =>
        {
            if (sel is Branch ob && leg is int k) return (BranchEdit.AppendNestedBranch(r, ob, k), 1);
            return (BranchEdit.AddNewBranch(r, sel, append), 1);
        });

    /// <summary>The Branch icon: "Click the Branch icon to place an empty branch to the right of the highlighted
    /// instruction" and, on a leg, "click the point where a branch intersects the main rung, and then click the branch
    /// icon" for a nested branch (help 199367).</summary>
    void BranchFromIcon()
    {
        if (_doc is null) return;
        if (_view.SelectedRung < 0) { _ = MessageBox(BranchEdit.BranchIcon, "Select an instruction first (or a branch leg for a nested branch)."); return; }
        NewBranch(append: true);
    }

    internal bool ExtendLeg(bool up) =>
        BranchChange(up ? BranchEdit.ExtendUp : BranchEdit.ExtendDown, (r, sel, leg) =>
        {
            if (sel is not Branch b || leg is not int k) throw new InvalidOperationException("Click the left corner of a branch leg first.");
            return (b, BranchEdit.ExtendLeg(r, b, k, up));
        });

    internal bool DeleteBranchSelection() =>
        BranchChange(_view.SelectedLeg is null ? "Delete branch" : "Delete branch leg", (r, sel, leg) =>
        {
            if (sel is not Branch b) throw new InvalidOperationException("Select a branch first.");
            if (leg is int k) BranchEdit.DeleteLeg(r, b, k); else BranchEdit.DeleteStructure(r, b);
            return (null, null);
        });

    internal bool CopyBranchSelection()
    {
        if (_view.SelectedElement is not Branch b) return false;
        _branchClip = _view.SelectedLeg is int k ? BranchEdit.CopyLeg(b, k) : BranchEdit.CopyStructure(b);
        _status.Text = "Copied the " + _branchClip.What + ". Select an instruction and Paste puts it in front of it.";
        return true;
    }

    internal bool PasteBranch() =>
        _branchClip is { } clip && BranchChange("Paste " + clip.What, (r, sel, leg) => { BranchEdit.Paste(r, clip, sel, leg); return (sel, leg); });

    internal bool MoveBranchEndTo(string letter)
    {
        int idx = _view.SelectedRung;
        return BranchChange(BranchEdit.MoveEndPoint, (r, sel, _) =>
        {
            if (sel is not Branch b) throw new InvalidOperationException("Click the right leg of the branch first.");
            var ep = BranchEdit.EndPoints(r, b).FirstOrDefault(x => string.Equals(x.Letter, letter.Trim(), StringComparison.OrdinalIgnoreCase))
                     ?? throw new InvalidOperationException("'" + letter + "' is not one of the letters shown.");
            BranchEdit.MoveEnd(r, b, ep);
            return (b, null);
        });
    }

    /// <summary>Move Branch End Point (help 199640): letters on the rung, a dialog asks which letter.</summary>
    async Task MoveBranchEndPointAsync()
    {
        if (_doc is null || !BeginRungEdit(out var rung) || rung is null) return;
        if (_view.SelectedElement is not Branch b) return;
        int idx = _view.SelectedRung;
        var eps = BranchEdit.EndPoints(rung, b);
        _view.ShowBranchLetters(idx, b);
        string? letter;
        try { letter = await AskTargetLetter(eps); }
        finally { _view.ShowBranchLetters(idx, null); }
        if (!string.IsNullOrWhiteSpace(letter)) MoveBranchEndTo(letter);
    }

    async Task<string?> AskTargetLetter(List<BranchEdit.EndPoint> eps)
    {
        string? result = null;
        string list = string.Join("\n", eps.Select(e => e.Letter + "   " + e.Describe(_doc?.Program)));
        var box = new TextBox { Width = 80, HorizontalAlignment = HorizontalAlignment.Left };
        var ok = new Button { Content = "OK", MinWidth = 80, IsDefault = true };
        var cancel = new Button { Content = "Cancel", MinWidth = 80, IsCancel = true };
        var w = new Window
        {
            Title = BranchEdit.TargetLetterTitle,
            Width = 420,
            SizeToContent = SizeToContent.Height,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            CanResize = false,
        };
        ok.Click += (_, _) => { result = box.Text; w.Close(); };
        cancel.Click += (_, _) => w.Close();
        var bar = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Children = { ok, cancel } };
        w.Content = new StackPanel
        {
            Margin = new Thickness(16), Spacing = 10,
            Children =
            {
                new TextBlock { Text = "Type the letter where the branch end goes, then click OK.", TextWrapping = TextWrapping.Wrap },
                new TextBlock { Text = list, FontFamily = new FontFamily("monospace") },
                box, bar
            }
        };
        w.Opened += (_, _) => box.Focus();
        Ui.Track(w, BranchEdit.TargetLetterTitle, "Letters: " + string.Join(", ", eps.Select(e => e.Letter)));
        await w.ShowDialog(this);
        return result;
    }

    void OnBranchDropped(int rung, Branch b, int? leg, BranchTarget t)
    {
        if (_view.SelectedRung != rung) _view.Select(rung, b, leg);
        if (t.EndPoint is { } ep) { MoveBranchEndTo(ep.Letter); return; }
        if (leg is not int k) return;
        BranchChange(t.ToLeg is int to ? "Move branch leg" : "Move branch leg into series", (r, sel, _) =>
        {
            var bb = sel as Branch ?? b;
            if (t.ToLeg is int toLeg) { BranchEdit.MoveLeg(r, bb, k, toLeg); return (bb, toLeg); }
            BranchEdit.MoveLegToSeries(r, bb, k, t.Owner!, t.Index);
            return (null, null);
        });
    }

    /// <summary>The rung menu's branch items for an instruction or the rung (help 199349): Insert New Branch, Append New Branch.</summary>
    void AddNewBranchItems(ContextMenu menu, bool real)
    {
        bool onIns = _view.SelectedElement is Instruction;
        menu.Items.Add(Act("Insert New _Branch", () => NewBranch(append: false), real && onIns, onIns ? "An empty branch to the left of this instruction" : "Select an instruction first"));
        menu.Items.Add(Act("Append New Bra_nch", () => NewBranch(append: true), real, onIns ? "An empty branch to the right of this instruction" : "An empty branch at the start of the rung"));
    }

    /// <summary>Right-click on a branch (help 199352). Left corner of a leg: Cut, Copy, Paste, Delete, Append Instruction,
    /// Append New Branch, Extend Branch Leg Up, Extend Branch Leg Down. Right leg: Cut, Copy, Paste, Delete, Move Branch
    /// End Point. Order UNCONFIRMED (no RSLogix capture of this menu).</summary>
    ContextMenu BuildBranchMenu()
    {
        var menu = new ContextMenu();
        bool editing = _edit is not null;
        if (editing) menu.Items.Add(Act("Accept Rung\tCtrl+Enter", () => _ = AcceptEditAsync(), true));
        if (editing) menu.Items.Add(Act("Cancel Rung Edit\tCtrl+Shift+X", () => _ = CancelEditAsync(), true));
        if (editing) menu.Items.Add(new Separator());
        int? leg = _view.SelectedLeg;
        var b = (Branch)_view.SelectedElement!;
        menu.Items.Add(Act("Cut\tCtrl+X", () => { if (CopyBranchSelection()) DeleteBranchSelection(); }, true));
        menu.Items.Add(Act("Copy\tCtrl+C", () => CopyBranchSelection(), true));
        menu.Items.Add(Act("Paste\tCtrl+V", () => PasteBranch(), _branchClip is not null, _branchClip is null ? "Copy a branch or branch leg first" : "Paste the " + _branchClip.What));
        menu.Items.Add(Act("_Delete", () => DeleteBranchSelection(), true,
            leg is null ? "Deletes the entire branch structure, including any nested or parallel branches" : "Deletes this leg and all instructions on it"));
        if (leg is int k)
        {
            menu.Items.Add(new Separator());
            menu.Items.Add(Act(BranchEdit.AppendInstruction, () =>
                _status.Text = "Click an instruction in the instruction bar (or drag it onto the leg); it goes at the end of this leg.", true,
                "Logic has no Instruction Selection dialog: use the instruction bar"));
            menu.Items.Add(Act("Append New Bra_nch", () => NewBranch(append: true), true, "A nested branch inside this leg (" + BranchEdit.NestedLimit + ")"));
            menu.Items.Add(Act("Extend Branch Leg _Up", () => ExtendLeg(up: true), k > 0, k > 0 ? "A parallel leg above this one" : BranchEdit.TopLegIsRung));
            menu.Items.Add(Act("_Extend Branch Leg Down", () => ExtendLeg(up: false), true, "A parallel leg below this one (" + BranchEdit.ParallelLimit + ")"));
        }
        else
        {
            menu.Items.Add(new Separator());
            menu.Items.Add(Act(BranchEdit.MoveEndPoint, () => _ = MoveBranchEndPointAsync(), true, "Letters show where the branch end can go; type one. Or drag the right leg."));
        }
        _ = b;
        return menu;
    }
}
