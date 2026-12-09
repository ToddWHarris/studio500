// Copyright (c) Bartlow Enterprises. All rights reserved.
// Logic 1.9.0: forces online. The processor's slot 0 force tables are read over 0F A2 (capture
// 20261124-1630-force frames 316/1295) while online, so the Force Table cells and the ladder show what the PLC holds.
// The ladder right-click on an I/O bit offers Force On, Force Off and Remove Force (RSLogix help 199549, 204756; the
// items' position in the RSLogix menu is UNCONFIRMED). Offline they edit the project's force table, as the Force Table does.
using Avalonia.Controls;
using Avalonia.Threading;
using Studio500.Core.Plc;
using Studio500.Ladder;

namespace Studio500.Desktop;

public sealed partial class MainWindow
{
    ForceSnapshot? _plcForces;
    string? _plcForcesError;
    DateTime _plcForcesAt = DateTime.MinValue;
    bool _plcForcesReading;

    /// <summary>The PLC force tables as last read (null offline or before the first read).</summary>
    internal ForceSnapshot? PlcForceTable => _monitor.IsOnline ? _plcForces : null;
    internal string? PlcForcesError => _monitor.IsOnline ? _plcForcesError : null;

    /// <summary>Called on every live update; reads the force tables at most every 1.5 s, one read at a time.</summary>
    void MaybeReadForces(bool now = false)
    {
        if (!_monitor.IsOnline) { _plcForces = null; _plcForcesError = null; return; }
        // RSLinx Classic path: the force tables need PCCC frames Studio 500 would send to the PLC itself. Not done on this path.
        if (_monitor.ViaRsLinx) { _plcForces = null; _plcForcesError = "Force tables are not read on the RSLinx Classic path (Studio 500 does not contact the PLC itself)."; return; }
        if (_plcForcesReading || (!now && DateTime.Now - _plcForcesAt < TimeSpan.FromSeconds(1.5))) return;
        _plcForcesReading = true;
        _plcForcesAt = DateTime.Now;
        var host = _writes.TargetIp(_monitor); var port = _writes.TargetPort(_monitor); var id = _monitor.Identity;
        Task.Run(() =>
        {
            var snap = new ForceSnapshot();
            string? err = null;
            try { foreach (var io in new[] { 'I', 'O' }) { var (on, off) = PlcForceService.Read(host, port, id, io); snap.Set(io, on, off); } }
            catch (Exception ex) { err = ex.Message; }
            Dispatcher.UIThread.Post(() =>
            {
                _plcForcesReading = false;
                if (!_monitor.IsOnline) return;
                _plcForcesError = err;
                if (err is null) _plcForces = snap;
                _view.InvalidateVisual();
                foreach (var w in _children.OfType<ForceFileWindow>()) { w.PlcForceTable = _plcForces; w.PlcForcesError = _plcForcesError; w.Refresh(); }
                ForcesRead?.Invoke();
            });
        });
    }

    /// <summary>Checks and the automation port: raised after each force table read.</summary>
    internal event Action? ForcesRead;

    /// <summary>What the ladder shows on an instruction: '1' forced on, '0' forced off, null not forced.</summary>
    char? ForceStateOf(Instruction ins)
    {
        if (_doc is null) return null;
        foreach (var op in ins.Operands)
        {
            if (ForceTable.IoBit(op) is not { } b) continue;
            char c = ForceTable.Cell(_doc.Program, PlcForceTable, b.Io, b.Slot, b.Word, b.Bit);
            if (c != '.') return c;
        }
        return null;
    }

    int ForceWords(char io, int slot)
    {
        if (_doc is null) return 0;
        var p = _doc.Program;
        if (slot == 0) return p.Data.TryGetValue(io == 'O' ? "O0" : "I1", out var f) ? f.Words.Count : 0;
        try
        {
            var s = IoConfiguration.FromProgram(p).Slots.FirstOrDefault(x => x.Number == slot);
            return s is null ? 0 : io == 'I' ? s.InWords : s.OutWords;
        }
        catch (InvalidDataException) { return 0; }
    }

    /// <summary>Ladder right-click Force On / Force Off / Remove Force on an I/O bit ('1', '0', '.').</summary>
    internal async Task ForceFromLadder(string addr, char value)
    {
        if (_doc is null) return;
        Operand op;
        try { op = SlcFormat.ParseOperand(addr); } catch (FormatException) { return; }
        if (ForceTable.IoBit(op) is not { } b) return;
        int words = ForceWords(b.Io, b.Slot);
        string typed = value.ToString();
        var check = ForceTable.Set(_doc.Program.Clone(), b.Io, b.Slot, b.Word, b.Bit, typed, words);
        if (check is not null) { await MessageBox("Force", check); return; }
        if (_monitor.IsOnline)
        {
            if (!await _writes.ForceOnline(this, _monitor, b.Io, b.Slot, b.Word, b.Bit, typed)) return;
        }
        if (ForceTable.Cell(_doc.Program, b.Io, b.Slot, b.Word, b.Bit) == value) { _view.InvalidateVisual(); return; }
        _doc.Edit($"Force {b.Io}:{b.Slot}.{b.Word}/{b.Bit} = {typed}", p => { var e = ForceTable.Set(p, b.Io, b.Slot, b.Word, b.Bit, typed, words); if (e is not null) throw new InvalidOperationException(e); });
        if (!_monitor.IsOnline) _status.Text = (value == '1' ? "Force On " : value == '0' ? "Force Off " : "Remove Force ") + addr + " (project force table).";
    }

    /// <summary>The Force On / Force Off / Remove Force items for an I/O bit operand, or none.</summary>
    IEnumerable<MenuItem> ForceMenuItems(string addr)
    {
        Operand op;
        try { op = SlcFormat.ParseOperand(addr); } catch (FormatException) { yield break; }
        if (ForceTable.IoBit(op) is not { } b || _doc is null) yield break;
        char now = ForceTable.Cell(_doc.Program, PlcForceTable, b.Io, b.Slot, b.Word, b.Bit);
        foreach (var (text, v) in new[] { (ForceTable.MenuForceOn, '1'), (ForceTable.MenuForceOff, '0'), (ForceTable.MenuRemoveForce, '.') })
        {
            var m = new MenuItem { Header = text, IsEnabled = v == '.' ? now != '.' : now != v };
            char vv = v;
            m.Click += (_, _) => _ = ForceFromLadder(addr, vv);
            yield return m;
        }
    }
}
