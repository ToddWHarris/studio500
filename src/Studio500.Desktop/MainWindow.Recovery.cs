// Copyright (c) Bartlow Enterprises. All rights reserved.
// .s5l auto-backup and crash recovery, window side (5 Dec 2026). The rules and what is cited live in Studio500.Ladder/AutoRecovery.cs.
using Avalonia.Controls;
using Avalonia.Threading;
using Studio500.Core.Studio;
using Studio500.Ladder;

namespace Studio500.Desktop;

public sealed partial class MainWindow
{
    DispatcherTimer? _autoTimer;
    readonly HashSet<string> _recoveryResolved = new(StringComparer.OrdinalIgnoreCase);
    RecoveryOffer? _recoverNext;
    /// <summary>Last auto-recovery result text (status, refusals), for the status bar and checks.</summary>
    internal string AutoRecoveryNote { get; private set; } = "";
    internal int AutoRecoveryWrites { get; private set; }

    void StartAutoRecovery()
    {
        var (on, sec) = AutoRecovery.Settings();
        if (!on || _autoTimer is not null) return;
        _autoTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(sec) };
        _autoTimer.Tick += (_, _) => AutoRecoveryNow();
        _autoTimer.Start();
        Closed += (_, _) => _autoTimer?.Stop();
    }

    /// <summary>One auto-recovery pass: write the recovery file when the open project has unsaved edits. Never throws.</summary>
    internal string AutoRecoveryNow()
    {
        try
        {
            if (_doc is null || !_doc.Dirty) return AutoRecoveryNote = "nothing to auto-save";
            var side = AutoRecovery.Write(_doc, LogicRevision.Version, out var why);
            if (side is null) { AutoRecoveryNote = "Auto-recovery not written: " + why; return AutoRecoveryNote; }
            AutoRecoveryWrites++;
            AutoRecoveryNote = "Auto-recovery file saved " + DateTime.Now.ToString("h:mm:ss tt");
            _status.Text = AutoRecoveryNote + " (local, not the project file)";
            return AutoRecoveryNote;
        }
        catch (Exception ex)
        {
            CrashLog.Write("Auto-recovery", ex);
            return AutoRecoveryNote = "Auto-recovery failed: " + ex.Message;
        }
    }

    /// <summary>OpenPath gate: when a project has a fresh recovery file, ask first. True when the prompt took over (it re-enters OpenPath).</summary>
    bool RecoveryGate(string path)
    {
        if (!LogicProjectArchive.IsProjectPath(path) || _recoveryResolved.Remove(path)) return false;
        if (AutoRecovery.Find(path, out _) is not { } offer) return false;
        _ = PromptRecoveryAsync(path, offer);
        return true;
    }

    async Task PromptRecoveryAsync(string path, RecoveryOffer offer)
    {
        var w = new RecoveryPromptWindow(offer);
        if (IsVisible) await w.ShowDialog(this); else { w.Show(); var tcs = new TaskCompletionSource(); w.Closed += (_, _) => tcs.TrySetResult(); await tcs.Task; }
        switch (w.Choice)
        {
            case RecoveryChoice.Recover: _recoverNext = offer; break;
            case RecoveryChoice.Discard: AutoRecovery.Discard(path); break;
        }
        _recoveryResolved.Add(path);
        OpenPath(path);
    }
}
