// Copyright (c) Bartlow Enterprises. All rights reserved.
// Logic 1.7.8: which actions still show a confirmation modal.
// Kept: every real-PLC write or command (target not a loopback emulator), Download, online rung edits, Clear Fault,
// Clear Processor Memory, forces, and destructive file deletes or overwrites.
// Trimmed (quiet status-bar feedback instead): reversible actions on the local loopback emulator, that is a mode change
// (RUN / PROG / REM), a data write (still inside the writable set), Machine Sim load / reload / run / pause / unload and
// opening Operator Station. The writable-set guard and the write log are not changed by this policy.
namespace Studio500.Core.Plc;

public enum ConfirmAction
{
    ModeChange, DataWrite, SimLoad, SimRunPause, SimUnload, OpenOperatorStation,
    Download, OnlineEdit, ClearFault, ClearMemory, Forces, DeleteFile, OverwriteFile,
}

public static class ConfirmPolicy
{
    /// <summary>Actions that skip the modal on the local loopback emulator.</summary>
    public static readonly ConfirmAction[] TrimmedOnLocalEmulator =
        [ConfirmAction.ModeChange, ConfirmAction.DataWrite, ConfirmAction.SimLoad, ConfirmAction.SimRunPause, ConfirmAction.SimUnload, ConfirmAction.OpenOperatorStation];

    /// <summary>Actions that always keep the modal, emulator or not.</summary>
    public static readonly ConfirmAction[] AlwaysConfirm =
        [ConfirmAction.Download, ConfirmAction.OnlineEdit, ConfirmAction.ClearFault, ConfirmAction.ClearMemory, ConfirmAction.Forces, ConfirmAction.DeleteFile, ConfirmAction.OverwriteFile];

    /// <summary>True for a loopback host on a usable emulator port whose identity is not a real PLC. An identity that was
    /// read as a real PLC (or a serial that is not the emulator's) is never treated as local, even on loopback.</summary>
    public static bool IsLocalEmulator(string? host, int enipPort, PlcIdentityInfo? identity)
    {
        if (!EmulatorProgramLoad.IsLoopbackHost(host)) return false;
        if (enipPort is EmulatorProgramLoad.ForbiddenEnipPort or EmulatorProgramLoad.ForbiddenAdminPort) return false;
        if (EmulatorProgramLoad.AdminPortForEnip(enipPort) is null) return false;
        if (identity is null) return false;
        if (identity.Kind != PlcTargetKind.Emulator) return false;
        if (identity.Serial is uint s && !PlcIdentityProbe.SerialIsEmulator(s)) return false;
        return true;
    }

    /// <summary>Pure rule: does this action need a confirmation modal on this target?</summary>
    public static bool NeedsConfirm(ConfirmAction action, bool localEmulator) =>
        !(localEmulator && Array.IndexOf(TrimmedOnLocalEmulator, action) >= 0);

    public static bool NeedsConfirm(ConfirmAction action, string? host, int enipPort, PlcIdentityInfo? identity) =>
        NeedsConfirm(action, IsLocalEmulator(host, enipPort, identity));
}
