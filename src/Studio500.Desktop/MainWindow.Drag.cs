// Copyright (c) Bartlow Enterprises. All rights reserved.
// Instruction move/copy, palette drag-to-insert, and address drag (WinForms + RSLogix 500 style).
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;
using Studio500.Ladder;

namespace Studio500.Desktop;

public sealed partial class MainWindow
{
    bool _showDragDemo;
    bool _paletteDidDrag;

    void WireDrag()
    {
        _view.PaletteDropped += (rung, gap, m) => _ = DropInstruction(rung, gap, m);
        _view.PaletteDropMissed += OnPaletteDropMissed;
        _view.AddressDropped += DropAddressMenu;
        _view.InstructionMoved += OnInstructionMoved;
    }

    void ArmPaletteDrag(Control b, string mnemonic)
    {
        bool armed = false, dragging = false;
        Point start = default;
        b.PointerPressed += (_, e) =>
        {
            if (!e.GetCurrentPoint(b).Properties.IsLeftButtonPressed) return;
            armed = true; dragging = false; _paletteDidDrag = false;
            start = e.GetPosition(null);
            e.Pointer.Capture(b);
        };
        b.PointerMoved += (_, e) =>
        {
            if (!armed && !dragging) return;
            var p = e.GetPosition(null);
            if (!dragging)
            {
                if (Math.Abs(p.X - start.X) < 4 && Math.Abs(p.Y - start.Y) < 4) return;
                dragging = true; armed = false; _paletteDidDrag = true;
                _view.StartPaletteDrag(mnemonic);
            }
            _view.UpdateDrag(e.GetPosition(_view), e.KeyModifiers);
        };
        b.PointerReleased += (_, e) =>
        {
            e.Pointer.Capture(null);
            var was = dragging;
            armed = dragging = false;
            if (was) _view.FinishDrag(e.GetPosition(_view), e.KeyModifiers);
        };
        b.PointerCaptureLost += (_, _) =>
        {
            if (dragging) _view.CancelDrag();
            armed = dragging = false;
        };
    }

    void OnPaletteDropMissed()
    {
        if (_edit is null)
            _ = MessageBox("Drop instruction", "Drag a palette instruction onto a rung that is in Edit mode (Start Rung Edits, or double-click the rung number). A green insert marker shows the drop point. Undo with Ctrl+Z inside the rung edit.");
        else
            _status.Text = "Drop on the green insert marker on the rung in Edit mode.";
    }

    async Task DropInstruction(int rungIdx, int gap, string mnemonic)
    {
        if (_doc is null || !InstructionTable.All.TryGetValue(mnemonic, out var spec)) return;
        if (_edit is null || _edit.File != _file || _edit.Index != rungIdx)
        {
            await MessageBox("Drop instruction", "Drag a palette instruction onto a rung that is in Edit mode (Start Rung Edits, or double-click the rung number).");
            return;
        }
        if (!InstructionSets.Supports(_doc.Program, mnemonic, out var why))
        {
            await MessageBox(mnemonic, why);
            return;
        }
        _view.Select(rungIdx, null);
        if (!BeginRungEdit(out _)) return;
        RefreshCanvas(true);
        var blk = _view.Blocks.FirstOrDefault(x => x.Index == rungIdx && !x.IsEnd);
        if (blk is null || gap >= blk.Drawing.Gaps.Count)
        {
            await MessageBox("Drop instruction", "The drop point moved; drop again.");
            return;
        }
        var g = blk.Drawing.Gaps[gap];
        await PlaceFromDialog(spec, null, (g.Owner, g.Index));
    }

    void DropAddressMenu(int rungIdx, Instruction target, string address)
    {
        if (_doc is null) return;
        if (_edit is null || _edit.File != _file || _edit.Index != rungIdx)
        {
            _ = MessageBox("Drop address", "Addresses can be dropped only on the rung in rung edit mode (Start Rung Edit, or double-click the rung number).");
            return;
        }
        var spec = InstructionTable.For(target);
        if (target.Operands.Count == 1) { DropAddress(rungIdx, target, 0, address); return; }
        var menu = new ContextMenu { Placement = PlacementMode.Pointer, PlacementTarget = _view };
        for (int i = 0; i < target.Operands.Count && i < spec.Roles.Length; i++)
        {
            int k = i;
            var refuse = LadderDocument.CheckOperandDrop(_edit.Work, _file, target, k, address);
            var it = new MenuItem
            {
                Header = $"{address} into operand {k + 1} ({spec.Roles[k]}, now {target.Operands[k].Text()})",
                IsEnabled = refuse is null
            };
            if (refuse is not null) ToolTip.SetTip(it, refuse);
            else it.Click += (_, _) => DropAddress(rungIdx, target, k, address);
            menu.Items.Add(it);
        }
        menu.Open(_view);
    }

    void DropAddress(int rungIdx, Instruction target, int operand, string address)
    {
        if (_edit is null || _edit.File != _file || _edit.Index != rungIdx)
        {
            _ = MessageBox("Drop address", "Addresses can be dropped only on the rung in rung edit mode.");
            return;
        }
        if (LadderDocument.CheckOperandDrop(_edit.Work, _file, target, operand, address) is { } why)
        {
            _ = MessageBox("Drop address refused", why);
            return;
        }
        Instruction? repl = null;
        try
        {
            _edit.Change($"Set {target.Mnemonic} operand to {address}", (_, r) =>
                repl = LadderDocument.SetOperand(r, target, operand, address));
            RefreshCanvas(true);
            if (repl is not null) _view.Select(rungIdx, repl);
            _status.Text = $"Set {target.Mnemonic} operand to {address} (Undo with Ctrl+Z inside this rung edit).";
        }
        catch (Exception ex)
        {
            _ = MessageBox("Drop address", ex.Message);
        }
    }

    void OnInstructionMoved(int from, Instruction ins, int to, int gap, bool copy)
    {
        if (_edit is null || _edit.File != _file || (_edit.Index != from && _edit.Index != to))
        {
            _ = MessageBox("Move instruction", "Drag an instruction only while its rung is in rung edit mode (Start Rung Edit, or double-click the rung number).");
            return;
        }
        if (_edit.Index != to)
        {
            _ = MessageBox("Move instruction", "Drop on a rung that is in rung edit mode (the same rung, a branch leg, or another rung already in edit).");
            return;
        }
        var blk = _view.Blocks.FirstOrDefault(x => x.Index == to && !x.IsEnd);
        if (blk is null || gap >= blk.Drawing.Gaps.Count) return;
        var g = blk.Drawing.Gaps[gap];
        try
        {
            Instruction? placed = null;
            _edit.Change(copy ? $"Copy {ins.Mnemonic}" : $"Move {ins.Mnemonic}", (_, r) =>
            {
                placed = LadderDocument.MoveOrCopy(r, ins, r, g.Owner, g.Index, copy);
            });
            RefreshCanvas(true);
            if (placed is not null) _view.Select(to, placed);
            _status.Text = copy
                ? $"Copied {ins.Mnemonic} (Undo with Ctrl+Z inside this rung edit)."
                : $"Moved {ins.Mnemonic} (Undo with Ctrl+Z inside this rung edit). Accept Rung Edit (Ctrl+Enter) still checks the one-output rule and Verify.";
        }
        catch (Exception ex)
        {
            _ = MessageBox(copy ? "Copy instruction" : "Move instruction", ex.Message);
        }
    }

    void OpenDragDemo()
    {
        if (_doc is null) return;
        var f = VisibleProgram.FindFile(_file);
        if (f is null || f.Rungs.Count == 0) return;
        int r = f.Rungs.Count > 2 ? 2 : 0;
        _view.Select(r, null);
        ScrollToRung(r);
        StartRungEdit();
        var work = _edit?.Work.FindFile(_file);
        if (_edit is null || work is null || r >= work.Rungs.Count) return;
        var rung = work.Rungs[r];
        var ins = rung.Elements.OfType<Instruction>().Skip(1).FirstOrDefault(i => !RungRules.IsOutput(i))
                  ?? rung.Elements.OfType<Instruction>().FirstOrDefault(i => !RungRules.IsOutput(i));
        if (ins is not null)
        {
            try
            {
                _edit.Change($"Move {ins.Mnemonic}", (_, rr) => LadderDocument.MoveOrCopy(rr, ins, rr, rr.Elements, 0, false));
                RefreshCanvas(true);
                _view.Select(r, ins);
            }
            catch (Exception ex)
            {
                _status.Text = "Demo move: " + ex.Message;
            }
        }
        ScrollToRung(r);
        var blk = _view.Blocks.FirstOrDefault(b => b.Index == r && !b.IsEnd);
        if (blk is not null && blk.Drawing.Gaps.Count > 1)
            _view.PreviewGap(r, Math.Min(1, blk.Drawing.Gaps.Count - 1));
        if (string.IsNullOrEmpty(_status.Text) || _status.Text.StartsWith("Rung ", StringComparison.Ordinal) || _status.Text.StartsWith("No Edits", StringComparison.Ordinal))
            _status.Text = "Rung edit: drag an instruction to a green insert point (Ctrl+drag copies). Shift+drag drops the first address on another instruction.";
    }

    void AfterShown(Action act)
    {
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        timer.Tick += (_, _) => { timer.Stop(); act(); };
        timer.Start();
    }
}
