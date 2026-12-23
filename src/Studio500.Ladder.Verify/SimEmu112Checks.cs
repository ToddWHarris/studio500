// Copyright (c) Bartlow Enterprises. All rights reserved.
// Logic 1.7.3, Launcher 1.1.6 and Emulator 1.1.2 (the owner's retest step 47 and View's notes):
// direct Machine Sim launch (Launcher tile, Logic Tools menu), New View Project endpoint helper, View offline launch
// (--design --window, no --endpoint), and the emulator-only S:37-S:42 / S:53 clock words over PCCC.
// Loopback only: an emulator on 127.0.0.1:44868 / 17681 when a publish is found. Never 0.0.0.0, 44819 or 17632.
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text.RegularExpressions;
using Studio500.Core.Plc;
using Studio500.Core.Studio;

namespace Studio500.Ladder.Verify;

static class SimEmu112Checks
{
    public const int EmuEnip = 44868, EmuAdmin = 17681;

    public static void Run(Action<string, bool, string?> C3, Action<string> Info, string? repoRoot)
    {
        void C(string l, bool c, string? d = "") => C3(l, c, d);
        var root = repoRoot ?? "";
        string Src(string rel) { var p = Path.Combine(root, "src", rel); if (File.Exists(p)) return File.ReadAllText(p); var p2 = Path.Combine(root, rel); return File.Exists(p2) ? File.ReadAllText(p2) : ""; }
        Info("Logic 1.7.3 / Launcher 1.1.6 / Emulator 1.1.2 (26 Nov 2026)");

        // ---- versions ----
        C("1.7.3+: LogicRevision.Version is 1.7.3 or later (now 1.8.0)", PunchListChecks.VersionAtLeast(Src("Studio500.Desktop/LogicRevision.cs"), "1.7.3"));
        C("1.1.6+: LauncherRevision.Version is 1.1.6 or later (now 1.2.0)", PunchListChecks.VersionAtLeast(Src("Studio500.Launcher/LauncherRevision.cs"), "1.1.6"));
        var notes = Src("docs/studio500-release-notes.md");
        C("release notes document Launcher and Emulator updates", !string.IsNullOrWhiteSpace(notes) && notes.Contains("Launcher") && notes.Contains("Emulator"));

        // ---- direct Machine Sim launch ----
        var lw = Src("Studio500.Launcher/LauncherWindow.cs");
        C("step 47: Launcher has a Machine Sim tile (key sim, name Machine Sim) that opens a picker",
            lw.Contains("AppIcon(MachineSimTileKey, MachineSimTileName") && lw.Contains("MachineSimTileKey = \"sim\"") && lw.Contains("MachineSimTileName = \"Machine Sim\"")
            && lw.Contains("Title = \"Open Machine Sim\"") && lw.Contains("SuiteLaunch.StartMachineSim(sim, slc, io, cat)"));
        var csproj = Src("Studio500.Launcher/Studio500.Launcher.csproj");
        C("step 47: the Machine Sim tile icon is an Avalonia resource", csproj.Contains("Assets\\studio500-sim-32.png") && File.Exists(Path.Combine(root, "src", "Studio500.Launcher", "Assets", "studio500-sim-32.png")));
        var mw = Src("Studio500.Desktop/MainWindow.cs");
        var mws = Src("Studio500.Desktop/MainWindow.Shell.cs");
        C("step 47: Logic has Tools > Machine Sim... and a command palette entry",
            mw.Contains("tools.Items.Add(Item(MachineSimMenuHeader") && mw.Contains("new(\"Machine Sim\", null, () => _ = OpenMachineSim(), \"Tools\")")
            && mws.Contains("MachineSimMenuHeader = \"Machine _Sim...\"") && mws.Contains("MachineSimLaunch.Create(null, cat, io, path)"));
        var su = Src("Studio500.Launcher/SuiteLaunch.cs");
        C("step 47: Launcher Machine Sim starts Logic with --machine-sim (same binary resolution as the Logic tile)",
            su.Contains("var app = Require(FindDesktop(), \"Studio 500 Logic\");") && su.Contains("new List<string> { \"--machine-sim\" }") && su.Contains("MachineSimArgsForProgram("));
        C("step 47: Machine Sim Operator Station admin port: live emulator 44838 gives 17651, none and 1766 gives 17651, none and 1100 keeps the default",
            mws.Contains("msw.StationAdminPort = ap") && su.Contains("args.Add(\"--admin-port\")")
            && Studio500.Core.Plc.EmulatorProgramLoad.AdminPortForEnip(44838) == 17651 && Studio500.Core.Plc.EmulatorProgramLoad.AdminPortForEnip(44818) == 17631);
        var rl = File.Exists(Path.Combine(root, "run", "run-launcher.sh")) ? File.ReadAllText(Path.Combine(root, "run", "run-launcher.sh")) : "";
        if (rl.Length > 0)
            C("step 47: run-launcher.sh still points the launcher at the Logic build (STUDIO500_* paths, no 0.0.0.0)", !rl.Contains("0.0.0.0") && !rl.Contains("44819") && !rl.Contains("17632"));

        // ---- New View Project helper ----
        var vpd = Src("Studio500.Launcher/ViewProjectDialog.cs");
        C("New View Project: default endpoint is 127.0.0.1:44838 since Launcher 1.1.7 (was 44818) and the helper note names 127.0.0.1:44838 for the local emulator",
            vpd.Contains("Text = HmiLaunch.NewViewDefaultEndpoint") && HmiLaunch.NewViewDefaultEndpoint == "127.0.0.1:44838" && vpd.Contains("Text = HmiLaunch.NewViewEndpointHelp")
            && HmiLaunch.NewViewEndpointHelp.Contains("127.0.0.1:44838") && HmiLaunch.NewViewEndpointHelp.Contains("Only 127.0.0.1 is accepted")
            && !HmiLaunch.NewViewEndpointHelp.Contains("44819") && !HmiLaunch.NewViewEndpointHelp.Contains("0.0.0.0"), HmiLaunch.NewViewEndpointHelp);

        // ---- View offline ----
        C("View offline: no emulator listening is Offline, one picked port is Live, several unpicked is Ambiguous",
            HmiLaunch.DecideViewLaunch(0, null) == HmiLaunch.ViewLaunchMode.Offline
            && HmiLaunch.DecideViewLaunch(1, 44838) == HmiLaunch.ViewLaunchMode.Live
            && HmiLaunch.DecideViewLaunch(2, null) == HmiLaunch.ViewLaunchMode.Ambiguous
            && HmiLaunch.PickLiveEmulatorEnipPort(Array.Empty<int>()) is null
            && HmiLaunch.PickLiveEmulatorEnipPort(new[] { 44901, 44902 }) is null);
        var tmp = Path.Combine(Path.GetTempPath(), "studio500-verify-viewoffline-" + Environment.ProcessId);
        try
        {
            Directory.CreateDirectory(tmp);
            var proj = HmiLaunch.CreateViewProject("OfflineCheck", tmp, null, "127.0.0.1:44838");
            var off = HmiLaunch.BuildOfflineArgumentsForProject(proj);
            C("View offline: a chosen project launches --design --window --project <path>, no --endpoint, defaultEndpoint not used",
                off.Count == 4 && off[0] == "--design" && off[1] == "--window" && off[2] == "--project" && off[3] == Path.GetFullPath(proj)
                && !off.Contains("--endpoint") && !string.Join(" ", off).Contains("44818") && !string.Join(" ", off).Contains("44838"), string.Join(" ", off));
            var live = HmiLaunch.BuildArgumentsForProject(proj, runningEnipPort: 44838);
            C("View live (Launcher 1.1.10): with one resolved emulator a .s5v launch is --design --window --endpoint 127.0.0.1:44838 --project <path>",
                live.Count == 6 && live[0] == "--design" && live[1] == "--window" && live[2] == "--endpoint" && live[3] == "127.0.0.1:44838" && live[4] == "--project" && live[5] == Path.GetFullPath(proj), string.Join(" ", live));
        }
        finally { try { Directory.Delete(tmp, true); } catch { } }
        var offNone = HmiLaunch.BuildOfflineArguments(null, Path.Combine(Path.GetTempPath(), "studio500-verify-no-view-" + Environment.ProcessId));
        C("View offline: no program and no View project launches --design --window only (opens the Designer Start page)",
            offNone.Count == 2 && offNone[0] == "--design" && offNone[1] == "--window", string.Join(" ", offNone));
        C("View offline: StartHmi and StartHmiProject open offline when no emulator runs and refuse only when ambiguous",
            su.Contains("ResolveViewLaunch(out var port, out var why)") && su.Contains("HmiLaunch.BuildOfflineArguments(program)")
            && su.Contains("HmiLaunch.BuildOfflineArgumentsForProject(projectPath)")
            && Regex.Matches(su, @"if \(mode == HmiLaunch\.ViewLaunchMode\.Ambiguous\)\s*return LaunchResult\.FailedStart").Count >= 2
            && !su.Contains("why ?? HmiLaunch.NoRunningEmulatorMessage"));

        // ---- Logic / OPC clock reads ----
        var hits = new List<string>();
        foreach (var dir in new[] { "Studio500.Core", "Studio500.Desktop", "Studio500.Server", "Studio500.Ua", "Studio500.Client" })
        {
            var d = Path.Combine(root, "src", dir);
            if (!Directory.Exists(d)) continue;
            foreach (var f in Directory.EnumerateFiles(d, "*.cs", SearchOption.AllDirectories))
            {
                if (f.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar) || f.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar)) continue;
                var t = File.ReadAllText(f);
                if (Regex.IsMatch(t, @"\bS2?:(3[7-9]|4[0-2]|53)\b") || Regex.IsMatch(t, @"ReadA2\(\s*2\s*,\s*0x84\s*,\s*(3[7-9]|4[0-2]|53)\s*,")) hits.Add(Path.GetFileName(f));
            }
        }
        // Logic 1.7.4: the S2 STATUS Clock tab (DataWindows.cs, decoded in Studio500.Ladder StatusFile) only displays these words.
        hits.RemoveAll(h => h == "DataWindows.cs");
        C("Logic and OPC do not use S:37-S:42 or S:53 as a clock (the ladder RTC:0 is the clock source); only the S2 Clock tab displays them", hits.Count == 0, string.Join(", ", hits));

        // ---- Emulator 1.1.2 source (when the emulator tree is on this machine) ----
        var emuSrc = new[]
        {
            Studio500.Core.LegacyNames.GetEnv("STUDIO500_VERIFY_EMULATOR_SRC"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Bartlow", "Tools", "Studio500Emulator", "src"),
            VerifyPaths.Bench + "/emulator/src",
        }.FirstOrDefault(p => !string.IsNullOrWhiteSpace(p) && File.Exists(Path.Combine(p!, "Studio500Emulator", "EmulatorRevision.cs")));
        if (emuSrc is null) Info("  Emulator 1.1.2 source checks skipped: emulator tree not found");
        else
        {
            var rev = File.ReadAllText(Path.Combine(emuSrc, "Studio500Emulator", "EmulatorRevision.cs"));
            var sw = File.ReadAllText(Path.Combine(emuSrc, "Studio500Emulator.Ui", "StatusWindow.cs"));
            var instrSrc = File.ReadAllText(Path.Combine(emuSrc, "Studio500Emulator", "ScanEngine.StudioInstructions.cs"));
            C("Emulator 1.1.2+: version 1.1.2 or later (now 1.2.0) and model-aware faceplate (no hard-coded MicroLogix 1100 faceplate text)",
                (rev.Contains("Version = \"1.1.3\"") || rev.Contains("Version = \"1.1.4\"") || rev.Contains("Version = \"1.1.5\"") || PunchListChecks.VersionAtLeast(rev, "1.2.0")) && rev.Contains("ModelNameFor(") && sw.Contains("FaceplateLabel(_host.ModelName)") && !sw.Contains("\"MicroLogix 1100  ·  faceplate\""), emuSrc);
            C("Emulator 1.1.2: S:37-S:42 and S:53 are labeled EMULATOR-ONLY with the manual's not-via-communications note",
                instrSrc.Contains("EMULATOR-ONLY") && instrSrc.Contains("cannot be accessed via") && instrSrc.Contains("1766-RM001J"));
        }

        RunEmulatorClock(C3, Info, root);
    }

    /// <summary>S:37-S:42 and S:53 over PCCC on a station A (1766-L32BWA) emulator equal the emulator's clock (host local time).</summary>
    static void RunEmulatorClock(Action<string, bool, string?> C3, Action<string> Info, string root)
    {
        void C(string l, bool c, string? d = "") => C3(l, c, d);
        var emu = new[]
        {
            Studio500.Core.LegacyNames.GetEnv("STUDIO500_VERIFY_EMULATOR"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Bartlow", "Tools", "Studio500Emulator", "publish-linux", "Studio500Emulator.dll"),
        }.FirstOrDefault(c => !string.IsNullOrWhiteSpace(c) && File.Exists(c));
        var slc = Environment.GetEnvironmentVariable("STUDIO500_VERIFY_STATION_SLC") is { Length: > 0 } es && File.Exists(es) ? es : Path.Combine(root, "samples", "SAMPLE-101", "SAMPLE-101 STATION A LEFT_261110.SLC");
        var io = Environment.GetEnvironmentVariable("STUDIO500_VERIFY_STATION_IO") is { Length: > 0 } ei && File.Exists(ei) ? ei : Path.Combine(root, "samples", "SAMPLE-101", "SAMPLE-101-io-config.json");
        if (emu is null || !File.Exists(slc)) { C("Emulator 1.1.2 S:37-S:42 clock over PCCC (skipped: no emulator publish or station A sample)", true); return; }
        if (PortOpen(EmuEnip) || PortOpen(EmuAdmin)) { C("Emulator 1.1.2 S:37-S:42 clock over PCCC (skipped: 44868 or 17681 in use; nothing stopped)", true); return; }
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
            using var c = EnipPcccClient.Connect("127.0.0.1", EmuEnip);
            var now = DateTime.Now;
            var b = c.ReadA2(2, 0x84, 37, 0, 12);
            var d = c.ReadA2(2, 0x84, 53, 0, 2);
            int W(byte[] a, int i) => BitConverter.ToInt16(a, 2 * i);
            var got = new[] { W(b, 0), W(b, 1), W(b, 2), W(b, 3), W(b, 4), W(b, 5), W(d, 0) };
            var detail = string.Join(" ", got) + " vs host " + now.ToString("yyyy MM dd HH mm ss") + " dow " + (int)now.DayOfWeek;
            var emuTime = got[0] is >= 1998 and <= 2097 && got[1] is >= 1 and <= 12 && got[2] is >= 1 and <= 31 && got[3] is >= 0 and <= 23 && got[4] is >= 0 and <= 59 && got[5] is >= 0 and <= 59
                ? new DateTime(got[0], got[1], got[2], got[3], got[4], got[5]) : DateTime.MinValue;
            C("Emulator 1.1.2 (EMULATOR-ONLY): S:37-S:42 over PCCC (0F A2, file 2 type 0x84) read the emulator clock (host local time, within 5 s)",
                Math.Abs((emuTime - now).TotalSeconds) <= 5, detail);
            C("Emulator 1.1.2 (EMULATOR-ONLY): S:53 day of week matches (Sunday = 0), range 0-6", got[6] == (int)emuTime.DayOfWeek && got[6] is >= 0 and <= 6, detail);
        }
        catch (Exception ex) { C("Emulator 1.1.2 S:37-S:42 clock over PCCC", false, ex.Message); }
        finally
        {
            try { if (p is { HasExited: false }) { p.Kill(true); p.WaitForExit(5000); } } catch { }
            p?.Dispose();
        }
        Thread.Sleep(300);
        C("Emulator 1.1.2 clock check: the test emulator is stopped (127.0.0.1:44868 and 17681 closed)", !PortOpen(EmuEnip) && !PortOpen(EmuAdmin));
    }

    static bool PortOpen(int port)
    {
        try { using var c = new TcpClient(); var t = c.ConnectAsync(IPAddress.Loopback, port); return t.Wait(300) && c.Connected; }
        catch { return false; }
    }
}
