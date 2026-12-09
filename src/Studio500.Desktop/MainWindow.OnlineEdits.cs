// Copyright (c) Bartlow Enterprises. All rights reserved.
// (Logic 1.12.0): online edits against the loopback Studio 500 Emulator (1766 MicroLogix 1400 and 1763
// MicroLogix 1100 models). Same transport as Comms > Download, forces and mode on the emulator: the loopback admin API,
// never a real PLC. The processor keeps the I/R/D edit zones (EmulatorHost.OnlineEdits.cs, shared model
// OnlineEditZones); Logic shows lowercase markers for the rung under edit and upper case for the processor's zones
// (RSLogix 500 help 199378). The real bench 1100 keeps the PCCC 0xA9 session (OnlineEditSession), unchanged.
using Avalonia.Controls;
using Studio500.Core.Plc;
using Studio500.Ladder;

namespace Studio500.Desktop;

public partial class MainWindow
{
    OnlineEditor? _oe;

    /// <summary>True when online to a local emulator that keeps edit zones: online edits use OnlineEditor.</summary>
    bool EmulatorEdits => _monitor.IsOnline && !_monitor.ViaRsLinx
        && OnlineEditTargetPolicy.IsEmulatorTarget(_writes.TargetIp(_monitor), _writes.TargetPort(_monitor), _monitor.Identity);

    /// <summary>Logic 1.17.0: a real PLC takes online edits only when its catalog / serial pair is on the allow list (empty by
    /// default). Null when allowed; otherwise the refusal, which is logged. The emulator never gets here.</summary>
    string? RealPlcOnlineEditRefusal(string op)
    {
        var host = _writes.TargetIp(_monitor); var port = _writes.TargetPort(_monitor);
        // RSLinx Classic path (monitor only): no online edit of any kind, whatever the allow list says. Logged like any other refusal.
        if (_monitor.ViaRsLinx || CommsTargets.Route.IsRsLinx)
        {
            OnlineEditLog.Shared.Write(host + ":" + port, op + " REFUSED", "RSLinx Classic path is monitor only");
            return OnlineMonitor.RsLinxWriteRefusal;
        }
        var why = OnlineEditTargetPolicy.Refuse(host, port, _monitor.Identity);
        OnlineEditLog.Shared.Write(host + ":" + port, op + (why is null ? " (allow-listed PLC)" : " REFUSED"), why ?? "catalog/serial on the online edit allow list");
        return why;
    }

    string OeTarget => _writes.TargetIp(_monitor) + ":" + _writes.TargetPort(_monitor);

    /// <summary>Login and loopback rules (PlcWriteSwitch.CanSend: Engineer, loopback or bench host). The 1400 PCCC refusal
    /// (ProofLabels.Unverified1400Emulator) does not apply here: no PCCC online edit frame is sent.</summary>
    string? OeRefuse() =>
        _monitor.ViaRsLinx ? OnlineMonitor.RsLinxWriteRefusal : PlcWriteSwitch.CanSend(_writes.TargetIp(_monitor), PlcWriteKind.OnlineEdit, _writes.Login.Roles, null, out var why) ? null : why;

    /// <summary>The editor for the connected emulator, read from it on first use. Null (with a message) when online editing
    /// is not available: login, project does not match the processor, or the emulator has no online edit route.</summary>
    OnlineEditor? EnsureOe(string title)
    {
        if (_doc is null) return null;
        if (OeRefuse() is string no) { _ = MessageBox(title, no); return null; }
        if (_oe is not null) return _oe;
        try
        {
            var target = new EmulatorOnlineEditTarget(_writes.TargetIp(_monitor), _writes.TargetPort(_monitor));
            var oe = OnlineEditor.Connect(target, _doc.Program, "Logic " + Environment.MachineName + " " + Environment.ProcessId, out var mismatch);
            if (mismatch is not null)
            {
                _ = MessageBox(title, "The open project does not match the program in the processor (" + mismatch + ").\n"
                    + "Download the project or upload the processor program before online editing.\n"
                    + "(1766-UM001P ch. 7: at least one download is required before you can start online editing.)");
                return null;
            }
            _oe = oe;
            return oe;
        }
        catch (Exception ex)
        {
            _ = MessageBox(title, "Online editing is not available on " + OeTarget + ": " + ex.Message
                + "\n(Online edits on the emulator need Studio 500 Emulator 1.3.0 or later.)");
            return null;
        }
    }

    /// <summary>Help 208629: Allow Online Edits. Null when the file may be edited online.</summary>
    string? OeFileRefused(int file) =>
        _doc is not null && ProgramFileProperties.AllowOnlineEditsApplies(_doc.Program) && ProgramFileProperties.Get(_doc.Program, file).AllowOnlineEdits == false
            ? $"Program file {file} does not allow online edits (Program File Properties: Allow Online Edits is cleared)."
            : null;

    void OeAfterChange(bool refresh = true)
    {
        _edit = _oe?.Local;
        if (_oe is not null && _doc is not null && !_oe.Proc.HasEdits && !_oe.HasLocalEdit && OnlineEditor.Difference(_doc.Program, _oe.Proc.Program) is not null)
        {
            // No edits pending: the processor program is the program (after Assemble, Cancel, or a program mode edit).
            var oe = _oe;
            _doc.Edit("Online edits", p => oe.ApplyToProject(p));
        }
        if (refresh) RefreshCanvas(true);
        if (_oe is not null) _status.Text = _oe.Status;
    }

    bool BeginEmulatorRungEdit(out Rung? rung)
    {
        rung = null;
        if (_doc is null) return false;
        int idx = _view.SelectedRung;
        var vf = VisibleProgram.FindFile(_file);
        if (vf is null) return false;
        if (idx < 0 || idx >= vf.Rungs.Count)
        {
            _ = MessageBox("Rung edit", "Select a rung first (click it, or double-click the rung number).");
            return false;
        }
        if (_oe is { HasLocalEdit: true } cur)
        {
            if (cur.LocalFile == _file && cur.LocalKind is OnlineAcceptKind.Modify or OnlineAcceptKind.Insert && cur.LocalIndex == idx)
            {
                rung = cur.Local!.Rung;
                _edit = cur.Local;
                return true;
            }
            _ = MessageBox("Rung edit", "Accept Rung or Cancel Rung Edits for the current online edit first.");
            return false;
        }
        var oe = EnsureOe("Start Rung Edits");
        if (oe is null) return false;
        if (OeFileRefused(_file) is string nf) { _ = MessageBox("Start Rung Edits", nf); return false; }
        try
        {
            int p = oe.ProcIndex(_file, idx);
            _edit = oe.StartModify(_file, p);
            rung = _edit.Rung;
            OeAfterChange();
            return true;
        }
        catch (Exception ex) { _ = MessageBox("Start Rung Edits", ex.Message); return false; }
    }

    /// <summary>Insert a rung online (lowercase i until Accept Rung). above: insert above the selected rung.</summary>
    internal bool EmulatorInsertRung(int viewIndex)
    {
        var oe = EnsureOe("Insert Rung");
        if (oe is null) return false;
        if (oe.HasLocalEdit) { _ = MessageBox("Insert Rung", "Accept Rung or Cancel Rung Edits for the current online edit first."); return false; }
        if (OeFileRefused(_file) is string nf) { _ = MessageBox("Insert Rung", nf); return false; }
        try
        {
            int p = viewIndex < 0 ? oe.Proc.Program.File(_file).Rungs.Count : oe.ProcIndex(_file, viewIndex);
            oe.StartInsert(_file, p);
            OeAfterChange();
            _view.Select(oe.LocalIndex, null);
            return true;
        }
        catch (Exception ex) { _ = MessageBox("Insert Rung", ex.Message); return false; }
    }

    internal bool EmulatorDeleteRung(int viewIndex)
    {
        var oe = EnsureOe("Delete Rung");
        if (oe is null) return false;
        if (oe.HasLocalEdit) { _ = MessageBox("Delete Rung", "Accept Rung or Cancel Rung Edits for the current online edit first."); return false; }
        if (OeFileRefused(_file) is string nf) { _ = MessageBox("Delete Rung", nf); return false; }
        try
        {
            oe.StartDelete(_file, oe.ProcIndex(_file, viewIndex));
            OeAfterChange();
            return true;
        }
        catch (Exception ex) { _ = MessageBox("Delete Rung", ex.Message); return false; }
    }

    async Task EmulatorAcceptAsync()
    {
        var oe = _oe;
        if (oe is null || !oe.HasLocalEdit) { await MessageBox("Accept Rung", "No rung edit to accept."); return; }
        if (OeRefuse() is string no) { await MessageBox("Accept Rung", no); return; }
        if (!await _writes.Confirm(this, "Accept Rung", OeTarget, "Accept Rung (online edit, emulator admin API)."))
            return;
        try { oe.AcceptRung(); OeAfterChange(); }
        catch (Exception ex) { OeAfterChange(); await MessageBox("Accept refused", ex.Message); }
    }

    async Task EmulatorCommandAsync(string title)
    {
        var oe = EnsureOe(title);
        if (oe is null) return;
        if (!await _writes.Confirm(this, title, OeTarget, title + " (online edit, emulator admin API)."
            + (title == "Assemble Edits" ? " Assemble removes the edit markers; it cannot be undone (help 199373)." : "")))
            return;
        try
        {
            switch (title)
            {
                case "Test Edits": oe.Test(); break;
                case "Untest Edits": oe.Untest(); break;
                case "Assemble Edits": oe.Assemble(); break;
                default: oe.CancelEdits(); break;
            }
            OeAfterChange();
        }
        catch (Exception ex) { OeAfterChange(); await MessageBox(title, ex.Message); }
    }

    void EmulatorCancelRungEdits()
    {
        if (_oe is not { HasLocalEdit: true } oe) return;
        oe.CancelRungEdits();
        OeAfterChange();
    }

    /// <summary>Go Online to an emulator that already holds edit zones (another Logic, or a reconnect): show them.</summary>
    void OeAfterGoOnline()
    {
        _oe = null;
        if (!EmulatorEdits || _doc is null) return;
        try
        {
            var target = new EmulatorOnlineEditTarget(_writes.TargetIp(_monitor), _writes.TargetPort(_monitor));
            var st = target.State();
            if (!st.EditsPresent) return;
            var oe = OnlineEditor.Connect(target, _doc.Program, "Logic " + Environment.MachineName + " " + Environment.ProcessId, out var mismatch);
            if (mismatch is null) { _oe = oe; RefreshCanvas(true); }
        }
        catch { /* older emulator without the route: online edits report it when used */ }
    }

    /// <summary>Download replaces the processor program and clears its edit zones: drop Logic's copy.</summary>
    void OeBeforeDownload()
    {
        if (_oe is { HasLocalEdit: true }) _edit = null;
        _oe = null;
    }

    /// <summary>Automation state for online edits.</summary>
    object OeAutomationState() => _oe is null ? new { active = false, emulator = EmulatorEdits }
        : new
        {
            active = true, emulator = EmulatorEdits, editsPresent = _oe.Proc.HasEdits, testing = _oe.Proc.Testing,
            status = _oe.EditsText, editing = _oe.Editing, local = _oe.LocalKind?.ToString(), localFile = _oe.LocalFile, localIndex = _oe.LocalIndex,
            markers = _oe.Markers(_file).OrderBy(k => k.Key).ToDictionary(k => k.Key.ToString(), k => k.Value.ToString()),
            zones = _oe.Proc.ZoneLetters().ToDictionary(k => k.Key.ToString(), k => k.Value),
            message = _oe.Status,
        };
}
