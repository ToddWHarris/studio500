// Copyright (c) Bartlow Enterprises. All rights reserved.
// Download and mode prompts. Order and the quoted RSLogix wording come from the team's bench notes:
//   bench/captures/bench-lad4-20261123.md:30-35 ("confirm", "switch to remote PROG", progress, "Change Back to Run Mode?")
//   bench/download-spec.md:633 (started in Program: no "to PROG" prompt and no "Change back to Run?" prompt)
//   LG500-GR002J-EN-E p.31 ("Click Download > Comms to download ... Click Yes to go online.")
// the owner RSLogix captures 2026-11-24 3:46-3:49 PM (ML1100 bench, unsaved project, PLC in Run) confirm the sequence
// Verify, Save Program As..., Download confirm, RUN to PROG prompt, download, "Change Back to Run Mode?", "Do you want to go
// Online?". Starting in Program (no RUN or Change Back prompt) is UNCONFIRMED. Online, Download shows only
// "You must be offline to download" (OnlineBar.MustBeOfflineToDownload).
namespace Studio500.Core.Plc;

public static class DownloadPrompts
{
    /// <summary>Title for Logic's own message boxes that mirror RSLogix ones (RSLogix titles them "RSLogix 500").</summary>
    /// <summary>Status bar text after Verify passes (RSLogix capture 2026-11-24).</summary>
    public const string VerifyNoErrors = "Verify has completed, no errors found";
    public const string AppTitle = "Studio 500 Logic";

    /// <summary>"EMULATOR 127.0.0.1:44818 (1763-L16BWA B/9.00)" or "PLC <plc-ip>:44818 (...)".</summary>
    public static string TargetName(PlcIdentityInfo id)
        => id.TargetLabel + (string.IsNullOrWhiteSpace(id.ProductName) ? "" : " (" + id.ProductName + ")");

    /// <summary>Old confirm wording (kept for the mode-change prompts and the harness).</summary>
    public static string Confirm(string target, string? project)
        => "Download " + (string.IsNullOrWhiteSpace(project) ? "the open program" : "program " + project) + " to the " + target + "?";

    /// <summary>Download confirmation, exact RSLogix lines (RSLogix capture 2026-11-24; warning icon, Yes default, No):
    /// "Downloading Program" / "  (ML1100) for Bul.1763    MicroLogix 1100 Series B" / "To" / "  (ML1100) Bul.1763 ..." /
    /// "Driver:AB_ETHIP-4 at Node:0" / "" / "Are you sure you want to proceed with Download?". Line 2 is the project,
    /// line 4 the target from the identity read (said plainly when it was not read), driver is Logic's own connection.</summary>
    public static string DownloadConfirm(string? projectName, string? projectType, string? plcName, string? plcType, string driver, int? node)
        => "Downloading Program\n"
         + "  (" + (string.IsNullOrWhiteSpace(projectName) ? "no name" : projectName) + ") for " + (string.IsNullOrWhiteSpace(projectType) ? "processor type not in the project" : projectType) + "\n"
         + "To\n"
         + "  (" + (string.IsNullOrWhiteSpace(plcName) ? "processor name not read" : plcName) + ") " + (string.IsNullOrWhiteSpace(plcType) ? "target identity not read" : plcType) + "\n"
         + "Driver:" + driver + " at Node:" + (node is int n ? n.ToString() : "not read") + "\n"
         + "\n"
         + "Are you sure you want to proceed with Download?";

    /// <summary>Target type for line 4 from the List Identity product name ("1763-L16BWA B/9.00" gives
    /// "Bul.1763     MicroLogix 1100 Series B"). Spacing follows the .SLC START line; RSLogix's own spacing in the box is UNCONFIRMED.
    /// Null when the identity was not read or the bulletin is not a MicroLogix 1100/1400.</summary>
    public static string? TargetType(PlcIdentityInfo? id)
    {
        if (id?.ProductName is not { } pn) return null;
        var (cat, ser, _) = PlcIdentityProbe.ParseProductName(pn);
        if (cat is null) return null;
        string? fam = cat.StartsWith("1763-", StringComparison.Ordinal) ? "MicroLogix 1100" : cat.StartsWith("1766-", StringComparison.Ordinal) ? "MicroLogix 1400" : null;
        if (fam is null) return null;
        return "Bul." + cat[..4] + "     " + fam + (string.IsNullOrEmpty(ser) ? "" : " Series " + ser);
    }

    /// <summary>After Yes on the confirm, only when the PLC is in Run (RSLogix capture 2026-11-24; question icon, Yes default, No).
    /// The capitalization is RSLogix's.</summary>
    public const string RunToProgram = "Processor is in remote RUN MODE.\nProcessor must be switched to remote PROG mode. Continue?";

    public static string SwitchToProgram(string target) => RunToProgram;

    /// <summary>RSLogix text (bench notes, confirmed in the owner's sequence): "Change Back to Run Mode?", asked after a
    /// download that started in Run. Logic draws it with the warning triangle like the other end prompts (icon UNCONFIRMED).</summary>
    public const string ChangeBackToRun = "Change Back to Run Mode?";
    public static string BackToRun(string target) => ChangeBackToRun;

    /// <summary>the owner RSLogix capture 2026-11-24 3:49 PM: warning icon, Yes default, No. Yes goes online to the same target.</summary>
    public const string DoYouWantToGoOnline = "Do you want to go Online?";
    public static string GoOnline(string target) => DoYouWantToGoOnline;

    /// <summary>Asked after a download that started in Program (decision 2026-11-24 3:55 PM). LOGIC'S IMPROVEMENT, not
    /// an RSLogix capture. Warning triangle, title = app name, Yes default; Yes sends the captured 0x80 06.</summary>
    public const string SwitchToRunAfterProgram = "Do you want to switch the PLC to Run mode?";

    /// <summary>The Run-mode question after a download, by the mode read before it.</summary>
    public static string RunQuestion(int preMode) => preMode == 0x06 ? ChangeBackToRun : SwitchToRunAfterProgram;

    public enum Step { Confirm, SwitchToProgram, Progress, BackToRun, SwitchToRun, GoOnline }

    /// <summary>Prompt order for a download from Logic, by the processor mode read before the download (S:1 bits 0-4).
    /// Run (0x06): Confirm, SwitchToProgram, Progress, BackToRun, GoOnline (RSLogix captures 3:46-3:49 PM).
    /// Program (0x01): Confirm, Progress, SwitchToRun, GoOnline (decision 3:55 PM: always ask about Run, then go online).</summary>
    public static IReadOnlyList<Step> Sequence(int preMode, bool alreadyOnline = false)
    {
        var l = new List<Step> { Step.Confirm };
        if (preMode == 0x06) l.Add(Step.SwitchToProgram);
        l.Add(Step.Progress);
        l.Add(preMode == 0x06 ? Step.BackToRun : Step.SwitchToRun);
        if (!alreadyOnline) l.Add(Step.GoOnline);
        return l;
    }

    public static string ModeChange(string target, string modeName) => "Change the " + target + " to " + modeName + "?";
}
