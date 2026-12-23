// Copyright (c) Bartlow Enterprises Ltd. All rights reserved.
// Toggle Bit on the ladder operand right-click menu (23 Dec 2026).
// Offered only for bit addresses. Online it is the data file Toggle Bit write (0xAB masked write through
// EditorWrites.WriteData: write switch, PLC write allowlist or loopback emulator, write log). Offline it flips the bit
// in the project data table, as the data file Toggle Bit does offline.
using Avalonia.Controls;
using Studio500.Core.Plc;
using Studio500.Ladder;

namespace Studio500.Desktop;

public sealed partial class MainWindow
{
    /// <summary>The Toggle Bit item for a ladder bit address, or null when the address is not a bit.</summary>
    MenuItem? ToggleBitMenuItem(string addr)
    {
        if (LadderToggleBit.BitOperand(addr) is null) return null;
        bool offlineReadOnly = !_monitor.IsOnline && _doc?.ReadOnlyReason is not null;
        var m = new MenuItem { Header = LadderToggleBit.MenuText, IsEnabled = _doc is not null && !offlineReadOnly };
        ToolTip.SetTip(m, _monitor.IsOnline
            ? "Flip " + addr + " on the connected PLC or emulator (same as Toggle Bit in the data file, help 210708)."
            : offlineReadOnly ? _doc!.ReadOnlyReason : "Flip " + addr + " in the project data table (same as Toggle Bit in the data file, help 210708).");
        ToolTip.SetShowOnDisabled(m, true);
        if (m.IsEnabled) m.Click += (_, _) => _ = ToggleBitFromLadder(addr);
        return m;
    }

    /// <summary>Toggle Bit chosen on the ladder. Returns the value written or set ("0"/"1"), or null when nothing changed.</summary>
    internal async Task<string?> ToggleBitFromLadder(string addr)
    {
        if (_doc is null || LadderToggleBit.BitOperand(addr) is not { } op) return null;
        var cur = LadderToggleBit.CurrentBit(_doc.Program, _monitor.IsOnline ? _monitor.Live : null, op);
        if (cur is not bool now)
        {
            _status.Text = "Toggle Bit " + addr + ": the bit is not in the project data table.";
            return null;
        }
        string next = now ? "0" : "1";
        if (_monitor.IsOnline)
        {
            bool local = ConfirmPolicy.IsLocalEmulator(_writes.TargetIp(_monitor), _writes.TargetPort(_monitor), _monitor.Identity);
            if (LadderToggleBit.IsIo(op) && !local)
            {
                var go = await Ui.Ask(this, "Toggle Bit", "Important: " + DataTableToggle.IoWarning + "\n\n" + addr + " = " + next, "Toggle", "Cancel");
                if (go != "Toggle") return null;
            }
            await _writes.WriteData(this, _monitor, addr, next, _doc.Program, _monitor.Live);
            return next;
        }
        if (_doc.ReadOnlyReason is { } ro) { _status.Text = "Toggle Bit " + addr + ": " + ro; return null; }
        string? err = null, set = null;
        try { _doc.Edit("Toggle Bit " + addr, p => { set = LadderToggleBit.FlipOffline(p, op, out err); }); }
        catch (Exception ex) { _status.Text = "Toggle Bit " + addr + ": " + ex.Message; return null; }
        if (set is null) { _status.Text = "Toggle Bit " + addr + ": " + (err ?? "not changed"); return null; }
        RefreshCanvas(true);
        _view.InvalidateVisual();
        _status.Text = "Toggle Bit " + addr + " = " + set + " in the project data table. Save writes it into the data table. Undo with Ctrl+Z.";
        return set;
    }
}
