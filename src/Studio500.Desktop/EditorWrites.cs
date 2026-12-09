// Copyright (c) Bartlow Enterprises. All rights reserved.
// Confirm dialogs and gated PLC write/command actions for the editor. Logic 1.7.8: no editor login; the
// session is the OS user (LoginSession.Workstation). The write switch, the writable set and the write log still apply.
// Confirmations follow ConfirmPolicy (kept for real-PLC actions, trimmed for reversible local loopback emulator actions).
// Sends only after PlcWriteSwitch.CanSend (configured write allowlist or loopback).
// The assistant must not call these against the bench; the owner triggers them in the UI.
using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Studio500.Core.Config;
using Studio500.Core.Plc;
using Studio500.Core.Studio;
using Studio500.Ladder;
using Studio500.Core.Security;

namespace Studio500.Desktop;

sealed class EditorWrites
{
    public LoginSession Login { get; }
    public PlcCommandService Commands { get; } = new();

    public EditorWrites()
    {
        Login = LoginSession.Workstation(LoginSession.ResolveUsersFile(FindConfigPath()));
        InitWriteLog();
    }

    public static string? FindConfigPath()
    {
        var env = Studio500.Core.LegacyNames.GetEnv("STUDIO500_CONFIG");
        if (!string.IsNullOrWhiteSpace(env) && File.Exists(env)) return env;
        foreach (var c in new[]
        {
            Path.Combine(Directory.GetCurrentDirectory(), "config", "bench-mint.json"),
            Path.Combine(AppContext.BaseDirectory, "config", "bench-mint.json"),
            Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "config", "bench-mint.json"),
        })
        {
            var p = Path.GetFullPath(c);
            if (File.Exists(p)) return p;
        }
        return null;
    }

    public static void InitWriteLog()
    {
        bool? enabled = null;
        string? dir = null;
        int? maxBytes = null, maxFiles = null;
        var cfgPath = FindConfigPath();
        if (cfgPath is not null)
        {
            try
            {
                var cfg = ConfigStore.Load(cfgPath);
                enabled = cfg.Server.WriteLogEnabled;
                var root = Path.GetDirectoryName(Path.GetFullPath(cfgPath)) ?? ".";
                var d = cfg.Server.WriteLogDirectory;
                dir = string.IsNullOrWhiteSpace(d) ? Path.Combine(root, cfg.Server.LogDirectory ?? "logs")
                    : (Path.IsPathRooted(d) ? d : Path.GetFullPath(Path.Combine(root, d)));
                if (cfg.Server.WriteLogMaxBytes > 0) maxBytes = cfg.Server.WriteLogMaxBytes;
                if (cfg.Server.WriteLogMaxFiles > 0) maxFiles = cfg.Server.WriteLogMaxFiles;
            }
            catch { /* keep defaults */ }
        }
        WriteCommandLog.Configure(dir, enabled, maxBytes, maxFiles);
    }

    public string TargetIp(OnlineMonitor monitor)
    {
        var ip = monitor.Live.PlcIp;
        return string.IsNullOrWhiteSpace(ip) ? CommsTargets.Ip : ip;
    }

    public int TargetPort(OnlineMonitor monitor)
    {
        var p = monitor.Live.Port;
        return p != 0 ? p : CommsTargets.Port;
    }

    /// <summary>Last quiet status line from a trimmed confirmation (checks).</summary>
    public string? LastQuietStatus { get; private set; }

    void Quiet(string text) { LastQuietStatus = text; StatusText?.Invoke(text); }

    public async Task<bool> Confirm(Window owner, string title, string host, string action, string? extra = null)
    {
        var body = "Target: " + host + "\nAction: " + action
            + (string.IsNullOrWhiteSpace(extra) ? "" : "\n" + extra)
            + "\n\nThis will send a PLC write or command. Every frame is logged to "
            + WriteCommandLog.Current.Path + " (reads are not logged)."
            + (WriteCommandLog.Current.Enabled ? "" : "\nThe write log is currently OFF.");
        var choice = await Ui.Ask(owner, title, body, "Send", "Cancel");
        return choice == "Send";
    }

    /// <summary>Set by the window: true while online through RSLinx Classic, where Studio 500 sends no writes.</summary>
    public Func<bool>? RsLinxActive { get; set; }

    public string? Refuse(string host, PlcWriteKind kind, string? address, PlcIdentityInfo? id = null)
    {
        if (RsLinxActive?.Invoke() == true) return OnlineMonitor.RsLinxWriteRefusal;
        if (ProofLabels.RefuseUnverified1400(id) is string no) return no;
        return PlcWriteSwitch.CanSend(host, kind, Login.Roles, address, out var reason) ? null : reason;
    }

    public async Task ChangeMode(Window owner, OnlineMonitor monitor, byte operand)
    {
        // 1.6.8: no PCCC capture of a test-mode change exists. Do not send 0x07/0x08.
        // Test Continuous / Test Single Scan go through IEmulatorTestModeApi on the emulator only.
        if (operand is PcccCommands.OperandTestContinuous or PcccCommands.OperandTestSingleScan)
        {
            await Ui.Message(owner, "Change mode",
                StepThroughAccess.TestModeNoCaptureTooltip + ". Test Continuous and Test Single Scan are not sent as PCCC.");
            return;
        }
        var host = TargetIp(monitor);
        var port = TargetPort(monitor);
        var name = PcccCommands.ModeName(operand);
        if (Refuse(host, PlcWriteKind.ModeChange, null) is string why)
        {
            await Ui.Message(owner, "Change mode", why);
            return;
        }
        var mid = monitor.Identity is { } m0 && m0.Host == host && m0.Port == port ? m0 : await PlcIdentityProbe.ProbeAsync(host, port);
        // Logic 1.7.8 (Item 3): no modal for a mode change on the local loopback emulator; status bar instead.
        bool local = !ConfirmPolicy.NeedsConfirm(ConfirmAction.ModeChange, host, port, mid);
        if (!local && !await Confirm(owner, "Change mode", DownloadPrompts.TargetName(mid), "CMD 0x0F FNC 0x80  " + name, DownloadPrompts.ModeChange(DownloadPrompts.TargetName(mid), name)))
            return;
        try
        {
            Commands.SendMode(host, port, operand, Login.Roles);
            if (local) Quiet("Emulator " + host + ":" + port + " mode: " + name + ". Logged to " + WriteCommandLog.Current.Path);
            else await Ui.Message(owner, "Change mode", "Sent " + name + " to " + host + ".\nLogged to " + WriteCommandLog.Current.Path
                + NoteIfTestMode(operand));
        }
        catch (Exception ex)
        {
            await Ui.Message(owner, "Change mode failed", ex.Message + NoteIfTestMode(operand));
        }
    }

    static string NoteIfTestMode(byte operand) =>
        operand is PcccCommands.OperandTestContinuous or PcccCommands.OperandTestSingleScan
            ? "\n\nNote: the loopback emulator only accepts Program (0x01) and Run (0x06). Test mode operands 0x07/0x08 are official (1770-6.5.16 p. 7-5) and will be sent to the bench when you confirm; the emulator is not being extended for them."
            : "";

    /// <summary>Set by MainWindow: Verify message, then Save Program As... for an unsaved or changed project. False = cancelled.</summary>
    public Func<Task<bool>>? SaveBeforeDownload { get; set; }
    /// <summary>Set by MainWindow: writes a line to the status bar.</summary>
    public Action<string>? StatusText { get; set; }

    public async Task DownloadNotAuto(Window owner, OnlineMonitor monitor, LadderDocument? doc)
    {
        var host = TargetIp(monitor);
        var port = TargetPort(monitor);
        // Item 4/8 (RSLogix capture 2026-11-24, REMOTE RUN): Download while online shows only
        // "You must be offline to download" with OK; nothing downloads, mode unchanged. Applied to every online mode
        // (REMOTE PROG online is UNCONFIRMED). Titled with our app name, not "RSLogix 500". The prompt sequence below
        // now runs only for downloads started offline (its RSLogix capture is still to come: UNCONFIRMED).
        if (monitor.IsOnline)
        {
            await Ui.Warning(owner, DownloadPrompts.AppTitle, OnlineBar.MustBeOfflineToDownload);
            return;
        }
        if (doc is null)
        {
            await Ui.Message(owner, "Download", "Open a program first.");
            return;
        }
        if (doc.ReadOnlyReason is { } ro)
        {
            await Ui.Message(owner, "Download", ro);
            return;
        }
        if (doc.IsRssDocument)
        {
            await Ui.Message(owner, "Download", "This project was opened from an RSLogix 500 .RSS. Download needs a Studio 500 project: use File > Save As and choose Studio 500 project (.s5l) first.");
            return;
        }
        if (Refuse(host, PlcWriteKind.Download, null) is string why)
        {
            await Ui.Message(owner, "Download", why);
            return;
        }
        var issues = ProgramVerifier.Verify(doc.Program, doc.BinaryMap);
        int errors = issues.Count(i => i.Severity == Severity.Error);
        if (errors > 0)
        {
            await Ui.Message(owner, "Download", "Verify Project found " + errors + " error(s). Fix them before downloading.");
            return;
        }
        StatusText?.Invoke(DownloadPrompts.VerifyNoErrors);

        // RSLogix 500 sequence (RSLogix captures 2026-11-24 3:46-3:49 PM, unsaved project, PLC in Run):
        // Verify, Save Program As..., Download confirm, RUN to PROG prompt, download, "Change Back to Run Mode?",
        // "Do you want to go Online?". Starting in Program is UNCONFIRMED (no RUN or Change Back prompt).
        if ((doc.Dirty || string.IsNullOrWhiteSpace(doc.CurrentPath)) && SaveBeforeDownload is { } save)
        {
            if (!await save()) return;   // Cancel on Save Program As aborts the download
        }
        var ident = monitor.Identity is { } mid && mid.Host == host && mid.Port == port
            ? mid : await PlcIdentityProbe.ProbeAsync(host, port);
        string target = DownloadPrompts.TargetName(ident);
        int preMode; int? node;
        try { (preMode, node) = PeekModeAndNode(host, port); }
        catch (Exception ex)
        {
            if (EmulatorProgramLoad.ShouldUseAdminLoad(host, port, ident)
                && EmulatorProgramLoad.PeekModeFromAdmin(host, port) is int adminMode)
            {
                preMode = adminMode;
                node = null;
            }
            else
            {
                await Ui.Message(owner, DownloadPrompts.AppTitle, "Could not read the processor mode from " + target + ": " + ex.Message + "\nNothing was written.");
                return;
            }
        }
        // Line 4: the PLC's own processor (program) name is not read by Logic, so it says so; the type comes from List Identity.
        var choice = await Ui.IconAsk(owner, DownloadPrompts.AppTitle,
            DownloadPrompts.DownloadConfirm(doc.Program.Name, doc.Program.Processor, null, DownloadPrompts.TargetType(ident),
                "EtherNet/IP " + host + ":" + port, node) + SeriesInfo(doc.Program, ident) + DownloadProofLabel(ident),
            Ui.Icon.Warning, "Yes", "No");
        if (choice != "Yes") return;
        if (preMode == 0x06)
        {
            var prog = await Ui.IconAsk(owner, DownloadPrompts.AppTitle, DownloadPrompts.RunToProgram, Ui.Icon.Question, "Yes", "No");
            if (prog != "Yes") return;
        }
        bool startedInRun = preMode == 0x06;

        if (EmulatorProgramLoad.ShouldUseAdminLoad(host, port, ident))
        {
            await DownloadToEmulator(owner, monitor, doc, host, port, ident, target, startedInRun);
            return;
        }

        try
        {
            var bak = PlcImageBackup.Run(host, port);
            Commands.RecordBackup(bak);

            var merged = MergeForDownload(doc.Program, bak.Directory);
            DownloadImage image;
            try
            {
                image = LadderApi.BuildDownloadImage(merged, bak.Directory, useBaseForMissingDataFiles: true, allowRungChanges: true, allowLayoutChanges: true);
            }
            catch (DownloadImageException ex)
            {
                await Ui.Message(owner, "Download", "The image could not be built from the open program and the backup. Nothing was written after the backup.\n\n" + string.Join("\n", ex.Reasons));
                return;
            }

            var t49 = image.Find(1, 0x49);
            if (t49 is not null && System.Net.IPAddress.TryParse(host?.Trim(), out var hostIp)
                && hostIp.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork
                && PlcAccessSettings.AllowedWriteIps.Any(a => System.Net.IPAddress.TryParse(a, out var w) && w.Equals(hostIp)))
            {
                var o = hostIp.GetAddressBytes();
                if (!DownloadPlan.Channel1ContainsIp(t49.Bytes, o[0], o[1], o[2], o[3]))
                {
                    await Ui.Message(owner, "Download",
                        "Refused: the type 0x49 image would not keep Channel 1 at " + hostIp + ", an address on the PLC write allowlist. That PLC IP is never changed. Nothing was written after the backup.\nBackup: " + bak.Directory);
                    return;
                }
            }
            if (t49 is not null && doc.Program.ChannelConfig is { } cfg
                && !string.IsNullOrWhiteSpace(cfg.Channel1.IpAddress)
                && cfg.Channel1.IpAddress is not "0.0.0.0"
                && !IpsMatch(cfg.Channel1.IpAddress, t49.Bytes))
            {
                var go = await Ui.Ask(owner, "Channel Configuration",
                    "The Channel Configuration window has a Channel 1 IP (" + cfg.Channel1.IpAddress + ") that differs from the proven 0x49 image in the backup. "
                    + "A changed 0x47/0x49 write is not proven by a capture, so this download will rewrite the backup bytes unchanged. "
                    + "To send a changed channel config, capture an RSLogix 500 download after changing Channel Configuration (especially Channel 1 IP), with before and after 0x47/0x49 uploads.\n\nContinue with the unchanged backup config?",
                    "Continue", "Cancel");
                if (go != "Continue") return;
            }

            var s2 = image.Files.FirstOrDefault(f => f.File == 2 && f.Type == 0x84);
            if (s2 is { Bytes.Length: >= 4 })
            {
                int w1 = s2.Bytes[2] | (s2.Bytes[3] << 8);
                if ((w1 & 0x1F) != 0x06)
                {
                    await Ui.Message(owner, "Download",
                        "Refused: image S2:1 is not Remote Run (low 5 bits must be 0x06, capture i). The editor will not invent a mode-bit patch. Nothing was written after the backup.\nBackup: " + bak.Directory);
                    return;
                }
            }

            var plan = DownloadPlan.Build(image);
            var session = new PlcDownloadSession(host, port, Login.Roles);
            try
            {
                session.CheckTargetAndIdentity();
                session.ConnectAndReadMode();
                // Progress bar from the session's real byte count (UNCONFIRMED look; no Cancel, see DownloadProgressWindow).
                var pw = new DownloadProgressWindow();
                session.Progress = pw.Report; session.Phase = pw.SetPhase;
                if (owner.IsVisible) _ = pw.ShowDialog(owner); else pw.Show();
                try { await Task.Run(() => session.Execute(plan, endInRun: false)); }
                finally { pw.Finish(); }
                // Always ask about Run (decision 3:55 PM): "Change Back to Run Mode?" from Run (RSLogix), or
                // "Do you want to switch the PLC to Run mode?" from Program (Logic's improvement). Yes sends 0x80 06.
                bool back = await Ui.IconAsk(owner, DownloadPrompts.AppTitle, DownloadPrompts.RunQuestion(startedInRun ? 0x06 : 0x01), Ui.Icon.Warning, "Yes", "No") == "Yes";
                session.FinishMode(plan, back);
            }
            finally
            {
                session.DisposeClient();
            }
            doc.Program.UploadSourceFolder = bak.Directory;
            // RSLogix goes straight to "Do you want to go Online?"; Logic's summary goes to the status bar and the write log.
            StatusText?.Invoke("Download finished on " + target + ". Backup " + bak.Directory + ". Token " + DownloadPlan.Token(plan) + ". Logged to " + WriteCommandLog.Current.Path);
            if (!monitor.IsOnline && GoOnlineAfterDownload is { } goOnline
                && await Ui.IconAsk(owner, DownloadPrompts.AppTitle, DownloadPrompts.DoYouWantToGoOnline, Ui.Icon.Warning, "Yes", "No") == "Yes")
                await goOnline(host, port);
        }
        catch (Exception ex)
        {
            await Ui.Message(owner, "Download failed", ex.Message + "\nIf a backup was taken, the processor may be in Program mode. Check Processor Status before changing mode.");
        }
    }

    /// <summary>Set by MainWindow: go online to the same host:port without the Go Online form.</summary>
    public Func<string, int, Task>? GoOnlineAfterDownload { get; set; }

    /// <summary>Series difference between the project line and the PLC identity, as an info line under the confirm text
    /// (decision 3:59 PM). Empty when the identity reports no series or they agree.</summary>
    /// <summary>1.6.6: visible label on the download confirm for any real processor other than the bench 1763-L16BWA FRN 9.</summary>
    public static string DownloadProofLabel(PlcIdentityInfo? id) =>
        ClearProcessorMemory.IsEmu1(id) || ProofLabels.IsBenchProcessor(id?.ProductName) ? "" : "\n\n" + ProofLabels.NotProven;

    static string SeriesInfo(LadderProgram p, PlcIdentityInfo id)
    {
        var (cat, ser, _) = PlcIdentityProbe.ParseProductName(id.ProductName);
        var line = ControllerIdentityCheck.Mismatches(p, id.ProductName, cat, ser).FirstOrDefault(l => l.StartsWith("Series:", StringComparison.Ordinal));
        return line is null ? "" : "\n\n" + line;
    }

    /// <summary>Load the open program into a loopback Studio 500 Emulator through POST /program/load.
    /// Prompts follow the same RSLogix sequence as the PCCC path. The progress phase
    /// <see cref="EmulatorProgramLoad.LoadingPhase"/> is Logic wording (not in the RSLogix library).
    /// Mode changes use POST /mode, not PCCC. Real PLCs never take this path.</summary>
    async Task DownloadToEmulator(Window owner, OnlineMonitor monitor, LadderDocument doc, string host, int port, PlcIdentityInfo ident, string target, bool startedInRun)
    {
        try
        {
            if (startedInRun)
                EmulatorProgramLoad.SetMode(host, port, "RemoteProgram");

            string slc = SlcPathForEmulatorLoad(doc);
            string? io = SimStationFiles.IoConfigPath(doc.CurrentPath) ?? SimStationFiles.IoConfigPath(slc);
            string? catalog = null;
            if (HmiLaunch.LooksLike1766(slc) || (doc.Program.Processor is string pr && pr.Contains("1766", StringComparison.OrdinalIgnoreCase)))
                catalog = "1766-L32BWA";

            var pw = new DownloadProgressWindow();
            pw.SetPhase(EmulatorProgramLoad.LoadingPhase);
            if (owner.IsVisible) _ = pw.ShowDialog(owner); else pw.Show();
            EmulatorProgramLoad.ProgramInfo info;
            try { info = await Task.Run(() => EmulatorProgramLoad.Load(host, port, slc, io, catalog)); }
            finally { pw.Finish(); }

            bool back = await Ui.IconAsk(owner, DownloadPrompts.AppTitle, DownloadPrompts.RunQuestion(startedInRun ? 0x06 : 0x01), Ui.Icon.Warning, "Yes", "No") == "Yes";
            if (back)
                EmulatorProgramLoad.SetMode(host, port, "RemoteRun");

            StatusText?.Invoke("Download finished on " + target + " (emulator admin load). sha256 " + info.Sha256 + ". The 1763 PCCC download was not used.");
            if (!monitor.IsOnline && GoOnlineAfterDownload is { } goOnline
                && await Ui.IconAsk(owner, DownloadPrompts.AppTitle, DownloadPrompts.DoYouWantToGoOnline, Ui.Icon.Warning, "Yes", "No") == "Yes")
                await goOnline(host, port);
        }
        catch (Exception ex)
        {
            await Ui.Message(owner, "Download failed", ex.Message + "\nThe processor may be in Program mode. Check Processor Status before changing mode.");
        }
    }

    static string SlcPathForEmulatorLoad(LadderDocument doc)
    {
        var path = doc.CurrentPath;
        if (string.IsNullOrWhiteSpace(path))
            throw new InvalidOperationException("Save the program first.");
        if (path.EndsWith(".slc", StringComparison.OrdinalIgnoreCase))
            return Path.GetFullPath(path);
        var tmp = Path.Combine(Path.GetTempPath(), "studio500-emu-download-" + DateTime.Now.ToString("yyyyMMdd-HHmmss-fff"));
        Directory.CreateDirectory(tmp);
        if (doc.Project is not null)
        {
            var exported = doc.ExportSlc(tmp);
            var slc = exported.FirstOrDefault(f => f.Path.EndsWith(".slc", StringComparison.OrdinalIgnoreCase))
                ?? throw new InvalidOperationException("Export did not write an .SLC.");
            return slc.Path;
        }
        var dest = Path.Combine(tmp, (doc.Program.Name ?? "program") + ".SLC");
        return doc.SaveAsSlc(dest).Slc;
    }

    /// <summary>Read-only peek of S2:1 (PCCC 0xA2) on its own connection, so the prompts can follow the processor mode.</summary>
    /// <summary>Read-only peek of S2:1 (mode) and S2:15 (node, low byte) on its own connection.</summary>
    static (int Mode, int? Node) PeekModeAndNode(string host, int port)
    {
        using var c = EnipPcccClient.Connect(host, port);
        var w1 = c.ReadA2(2, 0x84, 1, 0, 2);
        int mode = w1.Length >= 2 ? (w1[0] | (w1[1] << 8)) & 0x1F : -1;
        int? node = null;
        try { var w15 = c.ReadA2(2, 0x84, 15, 0, 2); if (w15.Length >= 1) node = w15[0]; } catch (Exception) { }
        return (mode, node);
    }


    static LadderProgram MergeForDownload(LadderProgram open, string baseFolder)
    {
        var p = open.Clone();
        if (p.S2IsOfflineDefault)
            p.Data.Remove("S2");
        if (Directory.Exists(baseFolder) && LadderApi.IsUploadFolder(baseFolder))
        {
            var bas = LadderApi.LoadUpload(baseFolder);
            foreach (var f in bas.Files)
            {
                if (p.FindFile(f.Number) is null)
                    p.Files.Add(f.Clone());
            }
        }
        return p;
    }

    static bool IpsMatch(string ip, byte[] t49)
    {
        var parts = ip.Split('.');
        if (parts.Length != 4) return false;
        if (!byte.TryParse(parts[0], out var a) || !byte.TryParse(parts[1], out var b)
            || !byte.TryParse(parts[2], out var c) || !byte.TryParse(parts[3], out var d))
            return false;
        return DownloadPlan.Channel1ContainsIp(t49, a, b, c, d);
    }

    /// <summary>Called after Clear Fault so the online bar and status refresh at once.</summary>
    public Action? RefreshLive { get; set; }
    /// <summary>Logic 1.9.0: raised after a force is sent so the PLC force table is read again at once.</summary>
    public Action? ForcesChanged { get; set; }
    /// <summary>Set by MainWindow: go offline (Clear Processor Memory step 3).</summary>
    public Action? GoOfflineNow { get; set; }
    /// <summary>Set by MainWindow: close the project to an empty workspace (Clear Processor Memory step 5).</summary>
    public Action? CloseProject { get; set; }
    /// <summary>Set by MainWindow: Save (or Save As for a new project). False when cancelled or failed.</summary>
    public Func<Task<bool>>? SaveProject { get; set; }

    /// <summary>Comms &gt; Clear Fault (Logic 1.6.3): the bench-proven recovery (PlcMaintenance.cs header). Online only,
    /// write switch. Dialog wording is Logic's (RSLogix's Clear Fault box was not captured: UNCONFIRMED).</summary>
    public async Task ClearFault(Window owner, OnlineMonitor monitor, LadderDocument? doc)
    {
        const string title = "Clear Fault";
        if (!monitor.IsOnline) { await Ui.Message(owner, title, "Clear Fault works online only. Go online first."); return; }
        var host = TargetIp(monitor); var port = TargetPort(monitor);
        if (Refuse(host, PlcWriteKind.ClearFault, null) is string why) { await Ui.Message(owner, title, why); return; }
        int s21, s26;
        try { (s21, s26) = await Task.Run(() => PlcFault.Read(host, port)); }
        catch (Exception ex) { await Ui.Message(owner, title, "Could not read S2:1 / S2:6: " + ex.Message + "\nNothing was written."); return; }
        var fid = monitor.Identity is { } fm && fm.Host == host && fm.Port == port ? fm : await PlcIdentityProbe.ProbeAsync(host, port);
        string faultLabel = PlcFault.NotProvenLabel(s26, fid?.ProductName) is string fl ? "\n\n" + fl : "";
        if (PlcFault.CheckRecoverable(s21, s26) is string no) { await Ui.IconAsk(owner, DownloadPrompts.AppTitle, "S2:6 = 0x" + s26.ToString("X4") + " (" + PlcFault.Describe(s26) + ").\n" + no, Ui.Icon.Warning, "OK"); return; }
        string? baseDir = doc?.Program.UploadSourceFolder;
        if (baseDir is null || !Directory.Exists(baseDir) || !LadderApi.IsUploadFolder(baseDir))
        {
            await Ui.Message(owner, title, "Clear Fault downloads the last known-good image, and this project has none (no upload or download backup from a healthy processor in this session). Open the last good upload folder or download once from a healthy processor. Nothing was written.");
            return;
        }
        DownloadImage image;
        try
        {
            var up = LadderApi.LoadUpload(baseDir);
            LadderApi.PrepareUploadedProgramForSave(up, InstructionSets.ProcessorOf(up));
            image = LadderApi.BuildDownloadImage(up, baseDir, useBaseForMissingDataFiles: true, allowRungChanges: false, allowLayoutChanges: false);
        }
        catch (Exception ex) { await Ui.Message(owner, title, "The known-good image could not be built from " + baseDir + ": " + ex.Message + "\nNothing was written."); return; }
        if (image.Find(2, 0x84) is not { } s2f || PlcFault.CheckKnownGoodS2(s2f.Bytes) is string bad)
        { await Ui.Message(owner, title, "Refused: " + (image.Find(2, 0x84) is null ? "the image has no S2 file" : PlcFault.CheckKnownGoodS2(image.Find(2, 0x84)!.Bytes)) + ". Nothing was written."); return; }
        var ok = await Ui.IconAsk(owner, DownloadPrompts.AppTitle,
            "Clear the processor's major fault?\n\n"
            + $"S2:6 = 0x{s26:X4}: {PlcFault.Describe(s26)}\nS2:1 = 0x{s21:X4} (Major Error Halted S:1/13 set, Remote Program)\n\n"
            + "Logic clears it as the bench was recovered on 11/23: it downloads the last known-good image (" + baseDir + ") with 0x80 01 skipped. The processor stays in Remote Program." + faultLabel,
            Ui.Icon.Warning, "OK", "Cancel");
        if (ok != "OK") return;
        var plan = DownloadPlan.Build(image);
        var session = new PlcDownloadSession(host, port, Login.Roles) { RecoverFault = true };
        try
        {
            session.CheckTargetAndIdentity();
            session.ConnectAndReadMode();
            var pw = new DownloadProgressWindow();
            session.Progress = pw.Report; session.Phase = pw.SetPhase;
            if (owner.IsVisible) _ = pw.ShowDialog(owner); else pw.Show();
            try { await Task.Run(() => session.Execute(plan, endInRun: false)); }
            finally { pw.Finish(); }
            session.FinishMode(plan, returnToRun: false);
        }
        catch (Exception ex)
        {
            await Ui.Message(owner, title, "Clear Fault failed: " + ex.Message + "\n" + string.Join("\n", session.Log.TakeLast(6)));
            return;
        }
        finally { session.DisposeClient(); }
        var (a1, a6) = await Task.Run(() => PlcFault.Read(host, port));
        RefreshLive?.Invoke();
        StatusText?.Invoke(a6 == 0 && (a1 & PlcFault.MajorErrorHalted) == 0
            ? $"Fault cleared: S2:1 = 0x{a1:X4}, S2:6 = 0. Remote Program. Logged to {WriteCommandLog.Current.Path}"
            : $"Clear Fault finished but S2:1 = 0x{a1:X4}, S2:6 = 0x{a6:X4}");
    }

    public const string ClearMemoryConfirm = "Clear Online Processor Memory?\nSelect OK to initialize/clear memory\nand close project";
    public static string SaveChangesTo(string project) => "Save changes to " + project + "?";
    public const string ClearedStatus = "0:0000 | 2:00 | READ | Disabled";

    /// <summary>Comms &gt; Clear Processor Memory (RSLogix capture 4:06-4:07 PM, docs/rslogix-captures-20261124.md).
    /// Logic 1.6.6: EMU1 and every ML1100/ML1400; the confirm shows "Not bench-proven on this processor ..." for all but
    /// the bench 1763-L16BWA FRN 9 (a 1400 is never labelled proven). write switch, read-only backup upload, confirm naming target IP,
    /// catalog and current checksum, then the bench-proven sequence (ClearProcessorMemory.Run, shared with
    /// Studio500.BenchProof). Every frame goes to studio500-plc-writes.log.</summary>
    public static string ClearMemoryConfirmFor(ClearMemoryPrep prep) => prep.ConfirmText;
    public async Task ClearMemory(Window owner, OnlineMonitor monitor, LadderDocument? doc)
    {
        const string title = "Clear Processor Memory";
        if (!monitor.IsOnline) { await Ui.Message(owner, title, "Clear Processor Memory works online only. Go online first."); return; }
        var host = TargetIp(monitor); var port = TargetPort(monitor);
        var ident = monitor.Identity is { } mid && mid.Host == host && mid.Port == port ? mid : await PlcIdentityProbe.ProbeAsync(host, port);
        if (Refuse(host, PlcWriteKind.ClearMemory, null) is string blocked) { await Ui.Message(owner, title, blocked); return; }
        // 1.6.6: EMU1 and every ML1100/ML1400 (decision 2026-11-24 5:19 PM); the confirm labels anything not bench-proven.
        if (ClearProcessorMemory.Refuse(ident) is string no) { await Ui.Warning(owner, DownloadPrompts.AppTitle, no); return; }
        ClearMemoryPrep prep;
        try { prep = await Task.Run(() => ClearProcessorMemory.Prepare(host, port, Login.Roles, ident)); }
        catch (Exception ex) { await Ui.Message(owner, title, "Backup upload before the clear failed: " + ex.Message + "\nNothing was sent."); return; }
        if (await Ui.IconAsk(owner, DownloadPrompts.AppTitle, ClearMemoryConfirmFor(prep), Ui.Icon.Warning, "OK", "Cancel") != "OK") return;
        int mode = prep.S21 & 0x1F;
        if (mode == 0x06 && await Ui.IconAsk(owner, DownloadPrompts.AppTitle, DownloadPrompts.RunToProgram, Ui.Icon.Question, "Yes", "No") != "Yes") return;
        List<string> log;
        try { log = await Task.Run(() => ClearProcessorMemory.Run(host, port, Login.Roles, ident)); log.Insert(0, "backup " + prep.Backup.Directory); }
        catch (Exception ex) { await Ui.Message(owner, title, "Clear Processor Memory failed: " + ex.Message + "\nThe project stays open."); return; }
        GoOfflineNow?.Invoke();
        string name = doc?.Program.Name is { Length: > 0 } n ? n : "the project";
        var save = doc is null ? "No" : await Ui.IconAsk(owner, DownloadPrompts.AppTitle, SaveChangesTo(name), Ui.Icon.Warning, "Yes", "No", "Cancel");
        if (save == "Cancel" || save is null)
        {
            // RSLogix's Cancel here is UNCONFIRMED; memory is already cleared, so the project stays open offline.
            StatusText?.Invoke("Processor memory is already cleared. The project stays open, offline. " + string.Join("; ", log));
            return;
        }
        if (save == "Yes" && SaveProject is { } sv && !await sv())
        {
            StatusText?.Invoke("Processor memory is already cleared. Save did not complete, so the project stays open, offline.");
            return;
        }
        CloseProject?.Invoke();
        StatusText?.Invoke(ClearedStatus);
    }

        public async Task ClearFaultUnavailable(Window owner)
    {
        await Ui.Message(owner, "Clear Fault",
            "Clear Fault is allowed on the bench by policy (confirm, write log), but no captured PCCC frame for it is in the ML1100 traces or the 1770-6.5.16 pages used here. The editor will not invent a command. It is not being added to the emulator either.");
    }

    /// <summary>Logic 1.12.1: Enable and Disable Forces are greyed on the MicroLogix 1100 and 1400, as in RSLogix.
    /// If this is still invoked, show why and send nothing.</summary>
    public async Task ForcesUnavailable(Window owner, string name)
    {
        await Ui.Message(owner, name, PlcForces.EnableDisableUnavailable);
    }

    /// <summary>Logic 1.12.1: never sends 0F 41 on a MicroLogix 1100 or 1400 (offline, emulator, or real PLC).
    /// RSLogix greys Disable (no frame in frames.md). Nothing is sent.</summary>
    public async Task<bool> DisableForcesOnline(Window owner, OnlineMonitor monitor)
    {
        _ = monitor;
        await Ui.Message(owner, "Disable Forces", PlcForces.EnableDisableUnavailable);
        return false;
    }

    async Task<(string Host, int Port, PlcIdentityInfo? Id)?> ForceTarget(Window owner, OnlineMonitor monitor, string title)
    {
        if (!monitor.IsOnline) { await Ui.Message(owner, title, "Forces on the PLC work online only."); return null; }
        var host = TargetIp(monitor); var port = TargetPort(monitor);
        if (Refuse(host, PlcWriteKind.Forces, null) is string why) { await Ui.Message(owner, title, why); return null; }
        var id = monitor.Identity is { } mid && mid.Host == host && mid.Port == port ? mid : await PlcIdentityProbe.ProbeAsync(host, port);
        return (host, port, id);
    }

    /// <summary>Online force entry. Force On, Force Off and Remove Force use the 1 Dec 2026 RSLogix capture (frames.md).</summary>
    public async Task<bool> ForceOnline(Window owner, OnlineMonitor monitor, char io, int slot, int word, int bit, string typed)
    {
        string addr = $"{io}:{slot}/{word * 16 + bit}";
        char v = (typed ?? "").Trim() is { Length: 1 } t1 ? t1[0] : '?';
        string verb = v == '1' ? ForceTable.MenuForceOn : v == '0' ? ForceTable.MenuForceOff : ForceTable.MenuRemoveForce;
        string title = verb + " " + addr;
        if (v is not ('1' or '0' or '.')) { await Ui.Message(owner, title, "Type 1 (Force ON), 0 (Force OFF) or . (no force)."); return false; }
        if (await ForceTarget(owner, monitor, title) is not { } t) return false;
        string q = v == '1' ? $"Force {addr} ON in the processor?" : v == '0' ? $"Force {addr} OFF in the processor?" : $"Remove the force on {addr} in the processor?";
        if (await Ui.IconAsk(owner, DownloadPrompts.AppTitle, q + "\n\nImportant: " + ForceTable.HelpWarning, Ui.Icon.Warning, "OK", "Cancel") != "OK") return false;
        try { await Task.Run(() => PlcForceService.Force(t.Host, t.Port, Login.Roles, t.Id, io, slot, word, bit, v)); }
        catch (Exception ex) { await Ui.Message(owner, title, "Force not applied: " + ex.Message); return false; }
        StatusText?.Invoke((v == '1' ? $"Forced {addr} ON" : v == '0' ? $"Forced {addr} OFF" : $"Removed the force on {addr}") + $". Logged to {WriteCommandLog.Current.Path}");
        ForcesChanged?.Invoke();
        RefreshLive?.Invoke();
        return true;
    }

    /// <summary>Online Remove All Forces (24 Nov frame 9172; 1 Dec frame 33750, frames.md). Confirm matches RSLogix
    ///Yes sends 0F 63 0F, No sends nothing.</summary>
    public async Task<bool> RemoveAllForcesOnline(Window owner, OnlineMonitor monitor)
    {
        const string title = "Remove All Forces";
        if (await ForceTarget(owner, monitor, title) is not { } t) return false;
        if (await Ui.IconAsk(owner, title, ForceTable.RemoveAllConfirm, Ui.Icon.Warning, "Yes", "No") != "Yes") return false;
        try { await Task.Run(() => PlcForceService.RemoveAll(t.Host, t.Port, Login.Roles, t.Id)); }
        catch (Exception ex) { await Ui.Message(owner, title, "Forces not removed: " + ex.Message); return false; }
        StatusText?.Invoke($"All forces removed. Logged to {WriteCommandLog.Current.Path}");
        ForcesChanged?.Invoke();
        RefreshLive?.Invoke();
        return true;
    }

    public async Task WriteData(Window owner, OnlineMonitor monitor, string address, string valueText,
        LadderProgram? program = null, LiveTable? live = null)
    {
        var host = TargetIp(monitor);
        var port = TargetPort(monitor);
        string send = address;
        string written = address;
        try
        {
            var op = SlcFormat.ParseOperand(address);
            if (op.IsAddress && (op.IsIndirect || op.HashPrefix))
            {
                written = op.Text();
                var r = AddressDisplay.Resolve(op, program, live);
                if (!r.Ok || r.Target is null)
                {
                    await Ui.Message(owner, "Data write",
                        "This write is through an indirect or indexed address and does not resolve to a valid target.\n\n"
                        + AddressDisplay.Tip(op, program, live));
                    return;
                }
                send = r.Target.Text();
            }
        }
        catch (FormatException) { /* fall through to PcccAddress */ }
        if (!PcccAddress.TryParse(send, out var addr, out var perr) || addr is null)
        {
            await Ui.Message(owner, "Data write", perr ?? "Could not parse " + address);
            return;
        }
        string confirmAddr = send == written ? addr.ToString() : written + "  (resolves to " + send + ")";
        if (Refuse(host, PlcWriteKind.DataWrite, addr.ToString()) is string why)
        {
            await Ui.Message(owner, "Data write", why);
            return;
        }
        // Logic 1.7.8 (Item 3): a data write to the local loopback emulator (still inside the writable set) has no modal.
        bool local = !ConfirmPolicy.NeedsConfirm(ConfirmAction.DataWrite, host, port, monitor.Identity is { } wid && wid.Host == host && wid.Port == port ? wid : null);
        bool isBit = addr.Bit is not null || addr.IsSubElementBit;
        if (isBit)
        {
            if (valueText.Trim() is not "0" and not "1")
            {
                await Ui.Message(owner, "Data write", "Bit writes use 0 or 1. Bits are sent as PCCC 0xAB (masked write).");
                return;
            }
            bool val = valueText.Trim() == "1";
            int bit = addr.Bit ?? addr.SubElementBit;
            if (!local && !await Confirm(owner, "Data write", host + ":" + port, confirmAddr + " = " + (val ? "1" : "0") + "  (PCCC 0xAB masked write, bit " + bit + ")"))
                return;
            try
            {
                var a = addr.Bit is null ? addr with { Bit = bit } : addr;
                Commands.SendMaskedBit(host, port, a, val, Login.Roles);
                if (local) Quiet("Emulator: " + a + " = " + (val ? "1" : "0") + " (0xAB). Logged to " + WriteCommandLog.Current.Path);
                else await Ui.Message(owner, "Data write", "Sent 0xAB " + a + " = " + (val ? "1" : "0") + " to " + host + ".");
            }
            catch (Exception ex) { await Ui.Message(owner, "Data write failed", ex.Message); }
            return;
        }
        if (!short.TryParse(valueText.Trim(), out short word))
        {
            await Ui.Message(owner, "Data write", "Word writes currently accept a 16-bit integer. Float/string/long values are not sent online yet.");
            return;
        }
        if (!local && !await Confirm(owner, "Data write", host + ":" + port, confirmAddr + " = " + word + "  (PCCC 0xAA typed write)"))
            return;
        try
        {
            Commands.SendWord(host, port, addr, word, Login.Roles);
            if (local) Quiet("Emulator: " + addr + " = " + word + " (0xAA). Logged to " + WriteCommandLog.Current.Path);
            else await Ui.Message(owner, "Data write", "Sent 0xAA " + addr + " = " + word + " to " + host + ".");
        }
        catch (Exception ex) { await Ui.Message(owner, "Data write failed", ex.Message); }
    }

    public async Task ToggleWriteLog(Window owner)
    {
        var cur = WriteCommandLog.Current;
        var next = !cur.Enabled;
        var choice = await Ui.Ask(owner, "PLC write log",
            "Current: " + (cur.Enabled ? "ON" : "OFF") + "\nFile: " + cur.Path + "\nRolls at about " + cur.MaxBytes + " bytes, keeps " + cur.MaxFiles + " files.\nOnly PLC writes and commands are logged (not reads or polling).\n\nTurn it " + (next ? "ON" : "OFF") + "?",
            next ? "Turn on" : "Turn off", "Keep as-is");
        if (choice is "Turn on" or "Turn off")
        {
            WriteCommandLog.SetEnabled(next);
            await Ui.Message(owner, "PLC write log", (next ? "ON" : "OFF") + "\n" + WriteCommandLog.Current.Path);
        }
    }
}
