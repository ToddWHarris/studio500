// Copyright (c) Bartlow Enterprises. All rights reserved.
// Retest fixes from the owner's 25 Nov 2026 6:25 PM ET run (steps 31-46): Host Name / Port entry (#35), Go Online fail fast
// and Close during connect without a crash (#41/#42), Device Browser rename (#37) and layout (#36-#40), run-launcher.sh
// STUDIO500_EMULATOR, and the owner's writable set (5:56 PM ET: T and C .PRE only). Loopback only: an ephemeral 127.0.0.1
// listener and, when found, a loopback emulator on 44868 / 17681. Never 0.0.0.0, 44819 or 17632; no LAN contact.
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text.RegularExpressions;
using Studio500.Core.Config;
using Studio500.Core.Plc;
using Studio500.Core.Security;
using Studio500.Desktop;

namespace Studio500.Ladder.Verify;

static class RetestChecks
{
    public const int EmuEnip = 44868, EmuAdmin = 17681;

    public static void Run(Action<string, bool, string?> C3, Action<string> Info, string? repoRoot)
    {
        void C(string l, bool c, string? d = "") => C3(l, c, d);
        var root = repoRoot ?? "";
        string Src(string rel) { var p = Path.Combine(root, "src", rel); return File.Exists(p) ? File.ReadAllText(p) : ""; }

        // ---- #35 Host Name / Port ----
        var a = PlcConnectionStore.SplitHostPort("127.0.0.1:44838");
        C("retest #35: Host Name 127.0.0.1:44838 splits into host 127.0.0.1 and port 44838", a.Host == "127.0.0.1" && a.Port == 44838 && a.Error is null, a.ToString());
        C("retest #35: a plain Host Name keeps the Port field value", PlcConnectionStore.SplitHostPort("127.0.0.1") is { Host: "127.0.0.1", Port: null, Error: null });
        C("retest #35: [::1]:44838 splits; bare ::1 is left alone", PlcConnectionStore.SplitHostPort("[::1]:44838") is { Host: "[::1]", Port: 44838 } && PlcConnectionStore.SplitHostPort("::1") is { Host: "::1", Port: null });
        C("retest #35: host:99999 and host:abc are refused with the 1 to 65535 message", PlcConnectionStore.SplitHostPort("127.0.0.1:99999").Error is string e1 && e1.Contains("1 to 65535") && PlcConnectionStore.SplitHostPort("127.0.0.1:abc").Error is not null);
        C("retest #35: Port field takes five digits (44838, 65535) and is wide enough to show them", StationEditDialog.PortMaxDigits == 5 && StationEditDialog.PortBoxWidth >= 100
            && StationEditDialog.ParsePort("44838") == 44838 && StationEditDialog.ParsePort("65535") == 65535 && StationEditDialog.ParsePort("65536") is null && StationEditDialog.ParsePort("0") is null);
        var sed = Src("Studio500.Desktop/StationEditDialog.cs");
        C("retest #35: Add Station / Edit Station no longer uses the 120 px spin box", sed.Length > 0 && !sed.Contains("new NumericUpDown") && sed.Contains("PortBox(") && sed.Contains("SplitHostPort(ip.Text)"));
        var mw = Src("Studio500.Desktop/MainWindow.cs");
        C("retest #35: the Go Online form also accepts host:port in PLC IP", mw.Contains("PlcConnectionStore.SplitHostPort(ipBox.Text)"));

        // ---- #41 / #42 Go Online: fail fast, Close during connect, no crash ----
        var lp = new LadderProgram("empty", null, Array.Empty<ProgramFile>(), new Dictionary<string, DataFile>());
        try { lp = LadderApi.Load(Environment.GetEnvironmentVariable("STUDIO500_VERIFY_STATION_SLC") is { Length: > 0 } envSlc && File.Exists(envSlc) ? envSlc : Path.Combine(root, "samples", "SAMPLE-101", "SAMPLE-101 STATION A LEFT_261110.SLC")); } catch (Exception ex) { Info("  station A sample not loaded (" + ex.Message + "); poll plan checks use an empty program"); }

        int closedPort;
        { var l = new TcpListener(IPAddress.Loopback, 0); l.Start(); closedPort = ((IPEndPoint)l.LocalEndpoint).Port; l.Stop(); }
        var mon = new OnlineMonitor();
        var sw = Stopwatch.StartNew();
        string? closedErr = null; Exception? closedEx = null;
        try { closedErr = mon.StartAsync("127.0.0.1", closedPort, lp).GetAwaiter().GetResult(); } catch (Exception ex) { closedEx = ex; }
        sw.Stop();
        C("retest #42: Go Online to a closed loopback port fails in under 5 s with \"Nothing is answering\" (was 278 s, one timeout per T/C/R item)",
            closedEx is null && closedErr is string ce && ce.StartsWith("Nothing is answering at 127.0.0.1:" + closedPort, StringComparison.Ordinal) && sw.ElapsedMilliseconds < 5000 && !mon.IsOnline,
            (closedErr ?? closedEx?.ToString() ?? "") + " (" + sw.ElapsedMilliseconds + " ms)");

        // A listener that accepts and never answers: the first poll waits, then Stop() (Close / Go Offline / Exit) arrives.
        var silent = new TcpListener(IPAddress.Loopback, 0);
        silent.Start();
        int silentPort = ((IPEndPoint)silent.LocalEndpoint).Port;
        var held = new List<TcpClient>();
        var acceptLoop = Task.Run(async () => { try { while (true) held.Add(await silent.AcceptTcpClientAsync()); } catch { } });
        try
        {
            var mon2 = new OnlineMonitor();
            var start = mon2.StartAsync("127.0.0.1", silentPort, lp);
            Thread.Sleep(700);
            bool connecting = mon2.IsConnecting;
            string? second = mon2.StartAsync("127.0.0.1", silentPort, lp).GetAwaiter().GetResult();
            C("retest #41: a second Go Online while the first is connecting is refused, not stacked (the Mint crash path)", connecting && second is string s2 && s2.StartsWith("Go Online is still connecting", StringComparison.Ordinal), second ?? "null");
            sw.Restart();
            mon2.Stop();
            string? r = null; Exception? rx = null;
            try { r = start.GetAwaiter().GetResult(); } catch (Exception ex) { rx = ex; }
            C("retest #41: Close (Stop) during the first poll returns a cancelled message; no TaskCanceledException escapes", rx is null && r is string rr && rr.Contains("was cancelled before the first reply") && !mon2.IsOnline && !mon2.IsConnecting,
                (r ?? rx?.GetType().Name + ": " + rx?.Message) + " (" + sw.ElapsedMilliseconds + " ms)");
        }
        finally { silent.Stop(); foreach (var h in held) h.Dispose(); }

        var om = Src("Studio500.Desktop/OnlineMonitor.cs");
        C("retest #41: OnlineMonitor.StartAsync catches OperationCanceledException and checks TCP before polling",
            om.Contains("catch (OperationCanceledException)") && om.Contains("ConnectCheckAsync(ip, port)") && om.Contains("++linkDown >= 2"));
        C("retest #41: a menu action that throws is logged and shown, not fatal (MainWindow.Item try/catch, CrashLog)",
            mw.Contains("try { await act(); }") && mw.Contains("CrashLog.Write(\"Menu \" + header, ex)") && Src("Studio500.Desktop/Program.cs").Contains("CrashLog.Install();"));
        C("retest #41: Logic error log goes to ~/.cache/studio500/logs (local, not OneDrive)",
            CrashLog.Dir.Replace('\\', '/').Contains("studio500/logs", StringComparison.OrdinalIgnoreCase) && !CrashLog.Dir.Contains("OneDrive", StringComparison.OrdinalIgnoreCase), CrashLog.Dir);
        C("retest #42: Go Online shows Connecting to host:port while it waits, and the reason in the status bar when it fails",
            mw.Contains("_status.Text = \"Connecting to \" + ip + \":\" + port + \"...\";") && mw.Contains("_status.Text = \"Offline. \" + err;"));

        RunEmulator(C3, Info, root, lp);

        // ---- #37 rename, #36-#40 layout ----
        var hits = new List<string>();
        var rx37 = new Regex("(?<![a-z])rs[_-]?who", RegexOptions.IgnoreCase);
        foreach (var dir in new[] { Path.Combine(root, "src"), Path.Combine(root, "run") })
        {
            if (!Directory.Exists(dir)) continue;
            foreach (var f in Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories))
            {
                var rel = Path.GetRelativePath(root, f).Replace('\\', '/');
                if (rel.Contains("/bin/") || rel.Contains("/obj/")) continue;
                if (Path.GetExtension(f) is not (".cs" or ".md" or ".json" or ".sh" or ".cmd" or ".ps1" or ".desktop" or ".csproj" or ".txt")) continue;
                if (rel.EndsWith("RetestChecks.cs", StringComparison.Ordinal)) continue;
                // Generated output (old Verify reports) and the live connection list (its header comment is rewritten by Logic on the next save) are data, not product text.
                if (rel.Contains("/verify-out")) continue;
                if (rel == "src/config/plc-connections.json") { if (rx37.IsMatch(File.ReadAllText(f))) Info("  retest #37: live src/config/plc-connections.json still has the old header comment; Logic rewrites it on the next save"); continue; }
                if (rx37.IsMatch(File.ReadAllText(f))) hits.Add(rel);
            }
        }
        C("retest #37: no \"RSWho\" left in src/ or run/ (UI, code, Verify, server help); renamed to Device Browser", hits.Count == 0 && Directory.Exists(Path.Combine(root, "src")), string.Join(", ", hits));
        C("retest #37: the browse window is titled Device Browser", DeviceBrowserWindow.WindowTitle == "Device Browser" && Src("Studio500.Desktop/DeviceBrowserWindow.cs").Contains("Title = WindowTitle;"));
        C("retest #38/#39: list columns start Address, Status, Product Name, Source (Status was off the right edge)",
            NetworkBrowse.Head.Take(4).Select(h => h.Text).SequenceEqual(new[] { "Address", "Status", "Product Name", "Source" }));
        var dbw = Src("Studio500.Desktop/DeviceBrowserWindow.cs");
        C("retest #38/#40: the list says which driver it shows, opens on the driver holding the target, and keeps it after Refresh / Use as target",
            DeviceBrowserWindow.ListTitleText(new PlcDriver { Name = "AB_ETH-1", Type = PlcDriver.EthernetDevices }) == "Devices on AB_ETH-1 (Ethernet devices)"
            && dbw.Contains("d.Stations.Any(st => st.Id == _file.SelectedId)") && dbw.Contains("n.Tag is PlcDriver d && d.Id == _selectedDriverId"));
        C("retest #36: Autobrowse state is shown in words next to the check box",
            DeviceBrowserWindow.AutobrowseOffText == "Autobrowse is off: Refresh browses once." && dbw.Contains("_autoNote.Text = on ? AutobrowseOnText : AutobrowseOffText;"));
        C("retest #36: the browse-off note names the real menu path (Configure Drivers..., Configure..., Interface), not Communications",
            NetworkBrowse.BrowseOffText.Contains("Configure Drivers..., select this EtherNet/IP Driver, click Configure..., and choose an Interface") && !NetworkBrowse.BrowseOffText.Contains("Communications"));

        // ---- run-launcher.sh ----
        var rl = File.Exists(Path.Combine(root, "run", "run-launcher.sh")) ? File.ReadAllText(Path.Combine(root, "run", "run-launcher.sh")) : "";
        C("known issue fixed: run-launcher.sh no longer sets STUDIO500_EMULATOR to the Tools src build",
            rl.Length > 0 && !rl.Contains("export STUDIO500_EMULATOR") && !rl.Contains("Studio500Emulator.Ui/bin/Release"));

        // ---- writable set ----
        var prevAccess = PlcAccessSettings.PathOverride;
        var tmpAccess = Path.Combine(Path.GetTempPath(), "s5-verify-retest-" + Environment.ProcessId + ".json");
        File.WriteAllText(tmpAccess, """{"allowedWriteIps":["192.0.2.250"]}""");
        PlcAccessSettings.PathOverride = tmpAccess;
        try {
        var op = new[] { UserStore.OperatorRole };
        var eng = new[] { UserStore.EngineerRole };
        bool Can(string ip, PlcWriteKind k, string[] roles, string? addr) => PlcWriteSwitch.CanSend(ip, k, roles, addr, out _);
        C("writable set: T and C .PRE may be written (loopback and bench 192.0.2.250, with login)",
            Can("127.0.0.1", PlcWriteKind.DataWrite, op, "T4:0.PRE") && Can("127.0.0.1", PlcWriteKind.DataWrite, op, "C5:3.PRE") && Can("192.0.2.250", PlcWriteKind.DataWrite, op, "T4:1.PRE")
            && Can("127.0.0.1", PlcWriteKind.DataWrite, op, "T9:2.PRE"));
        var refusedSet = new[] { "T4:0.ACC", "T4:0/DN", "C5:0.ACC", "N7:0", "B3:0/0", "B10:0", "B11:0/0", "I:0/0", "I:0.1/1", "O:0/0", "S:1/5", "S2:1", "F8:0", "ST9:0", "R6:0.LEN" };
        var openList = refusedSet.Where(x => Can("127.0.0.1", PlcWriteKind.DataWrite, eng, x) || Can("192.0.2.250", PlcWriteKind.DataWrite, eng, x)).ToList();
        C("writable set: I, O, S, F, N, B, .ACC and bits are refused on every host, bench included", openList.Count == 0, string.Join(", ", openList));
        PlcWriteSwitch.CanSend("127.0.0.1", PlcWriteKind.DataWrite, eng, "S:1/5", out var whyS);
        C("writable set: the refusal says what is writable", whyS.Contains("T and C .PRE only"), whyS);
        C("writable set: Clear Fault (S2) refused even for Engineer on loopback; Forces open to the emulator and, since Logic 1.11.1, the bench PLC",
            Can("127.0.0.1", PlcWriteKind.Forces, eng, null) && !Can("127.0.0.1", PlcWriteKind.ClearFault, eng, null) && Can("192.0.2.250", PlcWriteKind.Forces, eng, null));
        C("writable set: Download, mode change and online edit to loopback are unchanged (Engineer)",
            Can("127.0.0.1", PlcWriteKind.Download, eng, null) && Can("127.0.0.1", PlcWriteKind.ModeChange, eng, null) && Can("127.0.0.1", PlcWriteKind.OnlineEdit, eng, null));
        C("writable set: OPC server whitelist is empty; B10:0 and B11:0/0 are no longer server-writable",
            WritePolicy.HardWhitelist.Count == 0
            && WritePolicy.CheckServerWritable(new TagConfig { BrowseName = "SIM_Inputs", Address = "B10:0", DataType = TagDataType.INT16, Writable = true }) is string w1 && w1.Contains("T and C .PRE only"));
        Exception? we = null;
        var swW = Stopwatch.StartNew();
        try { MicroLogixWriter.WriteInt16Async(new MachineConfig { Name = "m", PlcIp = "127.0.0.1", Port = closedPort }, new TagConfig { BrowseName = "w", Address = "N7:0", DataType = TagDataType.INT16, Writable = true }, 1, CancellationToken.None).GetAwaiter().GetResult(); }
        catch (Exception ex) { we = ex; }
        C("writable set: an OPC / client write to N7:0 is refused before any tag is created (no network wait)",
            we is InvalidOperationException && we.Message.Contains("outside the writable set") && swW.ElapsedMilliseconds < 500, we?.Message ?? "no exception");
        }
        finally { PlcAccessSettings.PathOverride = prevAccess; try { File.Delete(tmpAccess); } catch { } }
    }

    /// <summary>Go Online to a loopback emulator (station A program, 1766-L32BWA) on 44868 / 17681, then Stop. Skipped with a note
    /// when no emulator publish is found (STUDIO500_VERIFY_EMULATOR, or ~/Bartlow/Tools/Studio500Emulator/publish-linux).</summary>
    static void RunEmulator(Action<string, bool, string?> C3, Action<string> Info, string root, LadderProgram lp)
    {
        void C(string l, bool c, string? d = "") => C3(l, c, d);
        var cands = new[]
        {
            Studio500.Core.LegacyNames.GetEnv("STUDIO500_VERIFY_EMULATOR"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Bartlow", "Tools", "Studio500Emulator", "publish-linux", "Studio500Emulator.dll"),
        };
        var emu = cands.FirstOrDefault(c => !string.IsNullOrWhiteSpace(c) && File.Exists(c));
        var slc = Environment.GetEnvironmentVariable("STUDIO500_VERIFY_STATION_SLC") is { Length: > 0 } es && File.Exists(es) ? es : Path.Combine(root, "samples", "SAMPLE-101", "SAMPLE-101 STATION A LEFT_261110.SLC");
        var io = Environment.GetEnvironmentVariable("STUDIO500_VERIFY_STATION_IO") is { Length: > 0 } ei && File.Exists(ei) ? ei : Path.Combine(root, "samples", "SAMPLE-101", "SAMPLE-101-io-config.json");
        if (emu is null || !File.Exists(slc))
        {
            C("retest #42: Go Online to a loopback emulator (skipped: no emulator publish or station A sample on this machine)", true, "");
            Info("  Emulator go-online check skipped: emulator " + (emu ?? "not found") + ", station A sample " + File.Exists(slc));
            return;
        }
        if (PortOpen(EmuEnip) || PortOpen(EmuAdmin))
        {
            C("retest #42: Go Online to a loopback emulator (skipped: 127.0.0.1:" + EmuEnip + " or " + EmuAdmin + " already in use; nothing was stopped)", true, "");
            return;
        }
        var dotnet = Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") is { Length: > 0 } dh ? dh : "dotnet";
        var psi = new ProcessStartInfo(dotnet) { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var x in new[] { emu, "--slc", slc, "--catalog", "1766-L32BWA", "--bind", "127.0.0.1", "--port", EmuEnip.ToString(), "--admin-port", EmuAdmin.ToString() }) psi.ArgumentList.Add(x);
        if (File.Exists(io)) { psi.ArgumentList.Add("--io-config"); psi.ArgumentList.Add(io); }
        Process? p = null;
        try
        {
            p = Process.Start(psi);
            p!.OutputDataReceived += (_, _) => { }; p.ErrorDataReceived += (_, _) => { };
            p.BeginOutputReadLine(); p.BeginErrorReadLine();
            var t0 = Stopwatch.StartNew();
            while (!PortOpen(EmuEnip) && t0.ElapsedMilliseconds < 20000 && !p.HasExited) Thread.Sleep(200);
            var mon = new OnlineMonitor();
            var sw = Stopwatch.StartNew();
            string? err = mon.StartAsync("127.0.0.1", EmuEnip, lp).GetAwaiter().GetResult();
            sw.Stop();
            C("retest #42: Go Online to the loopback emulator (station A, 1766-L32BWA, 127.0.0.1:" + EmuEnip + ") succeeds and reads it as EMULATOR",
                err is null && mon.IsOnline && (mon.Identity?.IsEmulator == true || Studio500.Core.Plc.OnlineEditTargetPolicy.IsEmulatorTarget("127.0.0.1", EmuEnip, mon.Identity)), (err ?? "online") + " (" + sw.ElapsedMilliseconds + " ms)");
            Thread.Sleep(1200);
            C("retest #42: live polling continues after Go Online (at least one more good poll)", mon.Live.Polls >= 2 && mon.LastPollOk, "polls " + mon.Live.Polls);
            Exception? sx = null;
            try { mon.Stop(); } catch (Exception ex) { sx = ex; }
            C("retest #41: Go Offline / Close while online returns cleanly", sx is null && !mon.IsOnline, sx?.Message ?? "");
        }
        finally
        {
            try { if (p is { HasExited: false }) { p.Kill(true); p.WaitForExit(5000); } } catch { }
            p?.Dispose();
        }
        Thread.Sleep(300);
        C("retest #42: the test emulator is stopped (127.0.0.1:" + EmuEnip + " and " + EmuAdmin + " closed)", !PortOpen(EmuEnip) && !PortOpen(EmuAdmin));
    }

    static bool PortOpen(int port)
    {
        try { using var c = new TcpClient(); var t = c.ConnectAsync(IPAddress.Loopback, port); return t.Wait(300) && c.Connected; }
        catch { return false; }
    }
}
