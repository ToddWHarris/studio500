// Copyright (c) Bartlow Enterprises. All rights reserved.
// Logic 1.6.9 / Launcher 1.1.2: HMI tile resolution, endpoint arguments, and Not installed.
// Offline, no network.
using Studio500.Core.Studio;

namespace Studio500.Ladder.Verify;

public static class HmiLaunchChecks
{
    public static void Run(Action<string, bool, string> check, Action<string> info, string? outDir, string? repoRoot)
    {
        void C(string l, bool c, string d = "") => check(l, c, d);

        C("1.6.9: HmiLaunch name list starts with Studio500.Hmi.App, then View, Studio500.Hmi, Studio500.Hmi",
            HmiLaunch.ExecutableNames.Length == 4
            && HmiLaunch.ExecutableNames[0] == "Studio500.Hmi.App"
            && HmiLaunch.ExecutableNames[1] == "View"
            && HmiLaunch.ExecutableNames[2] == "Studio500.Hmi"
            && HmiLaunch.ExecutableNames[3] == "Studio500.Hmi",
            string.Join(", ", HmiLaunch.ExecutableNames));

        C("1.6.9: candidate file names try apphost, then .exe, then .dll for Studio500.Hmi.App first",
            HmiLaunch.CandidateFileNames() is { } names
            && names.Count >= 3
            && names[0] == "Studio500.Hmi.App"
            && names[1] == "Studio500.Hmi.App.exe"
            && names[2] == "Studio500.Hmi.App.dll");

        C("1.6.9: default endpoint is 127.0.0.1:44818; 1766 port is 44838; 44819 is forbidden",
            HmiLaunch.DefaultEnipPort == 44818
            && HmiLaunch.Station1400EnipPort == 44838
            && HmiLaunch.ForbiddenEnipPort == 44819
            && HmiLaunch.EndpointHost == "127.0.0.1"
            && HmiLaunch.EndpointValue(44818) == "127.0.0.1:44818"
            && HmiLaunch.EndpointValue(44838) == "127.0.0.1:44838");

        bool threw44819 = false;
        try { _ = HmiLaunch.EndpointValue(44819); }
        catch (ArgumentOutOfRangeException) { threw44819 = true; }
        C("1.6.9: EndpointValue refuses port 44819", threw44819);

        C("1.6.9: EndpointValue never returns 0.0.0.0",
            !HmiLaunch.EndpointValue(44818).Contains("0.0.0.0", StringComparison.Ordinal)
            && !HmiLaunch.EndpointValue(44838).Contains("0.0.0.0", StringComparison.Ordinal));

        var work = Path.Combine(string.IsNullOrWhiteSpace(outDir) ? Path.GetTempPath() : outDir, "hmi-launch-check");
        if (Directory.Exists(work)) Directory.Delete(work, true);
        Directory.CreateDirectory(work);

        var home = Path.Combine(work, "home");
        var legacyView = Path.Combine(home, "Bartlow", "View");
        Directory.CreateDirectory(legacyView);
        var fake = Path.Combine(legacyView, "Studio500.Hmi.App");
        File.WriteAllText(fake, "fake-hmi");
        var foundRoot = HmiLaunch.FindHmi(envPath: "", userProfile: home, launcherDir: Path.Combine(work, "none"), repoRoot: Path.Combine(work, "none-repo"), readEnv: false);
        C("1.6.9: FindHmi finds a fake HMI in a temp the legacy View install folder-like folder (root first)",
            foundRoot == Path.GetFullPath(fake), foundRoot ?? "");

        var pubDir = Path.Combine(legacyView, "publish-linux");
        Directory.CreateDirectory(pubDir);
        // A fallback name only in publish-linux should be found when the root file is absent.
        File.Delete(fake);
        var pubFake = Path.Combine(pubDir, "View");
        File.WriteAllText(pubFake, "fake-hmi-pub");
        var foundPub = HmiLaunch.FindHmi(envPath: "", userProfile: home, launcherDir: Path.Combine(work, "none"), repoRoot: Path.Combine(work, "none-repo"), readEnv: false);
        C("1.6.9: FindHmi searches publish-linux/ under View when the root has no match",
            foundPub == Path.GetFullPath(pubFake), foundPub ?? "");

        var envFile = Path.Combine(work, "env-override");
        File.WriteAllText(envFile, "env-hmi");
        // Recreate the root file too, so the override has something to beat.
        File.WriteAllText(fake, "fake-hmi");
        var foundEnv = HmiLaunch.FindHmi(envPath: envFile, userProfile: home, launcherDir: Path.Combine(work, "none"), repoRoot: Path.Combine(work, "none-repo"), readEnv: false);
        C("1.6.9: STUDIO500_HMI env override wins over the legacy View install folder",
            foundEnv == Path.GetFullPath(envFile), foundEnv ?? "");

        var missingHome = Path.Combine(work, "empty-home");
        Directory.CreateDirectory(missingHome);
        var missing = HmiLaunch.FindHmi(envPath: "", userProfile: missingHome, launcherDir: Path.Combine(work, "none-launch"), repoRoot: Path.Combine(work, "none-repo"), readEnv: false);
        C("1.6.9: FindHmi returns null when the HMI is absent", missing is null, missing ?? "");

        var tip = HmiLaunch.NotInstalledTooltip(userProfile: missingHome, launcherDir: "/tmp/launcher-dir", repoRoot: null);
        C("1.6.9: Not installed tooltip lists the View folder, STUDIO500_HMI, and Studio500.Hmi.App",
            tip.Contains("Not installed", StringComparison.Ordinal)
            && tip.Contains("STUDIO500_HMI", StringComparison.Ordinal)
            && tip.Contains(Path.Combine(missingHome, "Bartlow", "View"), StringComparison.Ordinal)
            && tip.Contains("Studio500.Hmi.App", StringComparison.Ordinal)
            && tip.Contains("beside the launcher", StringComparison.Ordinal),
            tip);

        if (repoRoot is not null)
        {
            var win = Path.Combine(repoRoot, "src", "Studio500.Launcher", "LauncherWindow.cs");
            if (File.Exists(win))
            {
                var src = File.ReadAllText(win);
                C("1.6.9: LauncherWindow HMI tile uses Not installed when absent, not Coming",
                    src.Contains("statusText: \"Not installed\"", StringComparison.Ordinal)
                    && src.Contains("HmiTile()", StringComparison.Ordinal)
                    && !src.Contains("AppIcon(\"hmi\"", StringComparison.Ordinal) == false
                    && !src.Contains("AppIcon(\"hmi\", StudioProduct.AppHmi, StudioProduct.Title(StudioProduct.AppHmi), null, coming: true)", StringComparison.Ordinal),
                    win);
                C("1.6.9 / 1.1.3 / 1.1.13: LauncherWindow starts the HMI through SuiteLaunch.StartHmiProject after the View chooser (Project Picker since 1.1.13)",
                    src.Contains("SuiteLaunch.StartHmiProject(", StringComparison.Ordinal)
                    && src.Contains("ProjectPickerWindow.Pick(this, ViewPickerOptions)", StringComparison.Ordinal)
                    && !src.Contains("SuiteLaunch.StartHmi()", StringComparison.Ordinal), win);
                C("1.6.9: LauncherWindow Emulator tile uses StartEmulatorForCurrentProgram",
                    src.Contains("StartEmulatorForCurrentProgram()", StringComparison.Ordinal), win);
            }
            else info("- SKIP: LauncherWindow.cs not next to the repo");

            var notes = Path.Combine(repoRoot, "docs", "studio500-release-notes.md");
            if (File.Exists(notes))
            {
                var text = File.ReadAllText(notes);
                C("1.6.9: release notes still name Logic 1.6.9 and Launcher 1.1.2",
                    text.Contains("Logic 1.6.9", StringComparison.Ordinal)
                    && text.Contains("Launcher 1.1.2", StringComparison.Ordinal));
                C("1.6.10: release notes name Logic 1.6.10, Launcher 1.1.3 and Server 1.0.3",
                    text.Contains("Logic 1.6.10", StringComparison.Ordinal)
                    && text.Contains("Launcher 1.1.3", StringComparison.Ordinal)
                    && text.Contains("Server 1.0.3", StringComparison.Ordinal));
            }
        }

        // Endpoint and --project arguments, using temp programs and a fake View/projects folder.
        var viewRoot = Path.Combine(work, "view-projects");
        var projDir = Path.Combine(viewRoot, "projects");
        Directory.CreateDirectory(projDir);
        var slc1100 = Path.Combine(work, "BENCH_R0_ML1100.SLC");
        File.WriteAllText(slc1100, "PROCESSOR 1763-L16BWA\n");
        var slc1400 = Path.Combine(work, "SAMPLE-101 STATION A LEFT_261110.SLC");
        File.WriteAllText(slc1400, "PROCESSOR 1766-L32BWA\nSLOT 1\n");

        C("1.6.9: StationId for the station A program is SAMPLE-101 (same as sim.json auto-load)",
            SimStationFiles.StationId(slc1400) == "SAMPLE-101",
            SimStationFiles.StationId(slc1400) ?? "");

        var args1100 = HmiLaunch.BuildArguments(slc1100, viewRoot);
        C("1.6.9: bench program arguments are --endpoint 127.0.0.1:44818 --window, with no --project when the file is missing",
            args1100.Count == 3
            && args1100[0] == "--endpoint"
            && args1100[1] == "127.0.0.1:44818"
            && args1100[2] == "--window"
            && !args1100.Contains("--project"),
            string.Join(" ", args1100));

        var benchProj = Path.Combine(projDir, "BENCH_R0.hmi.json");
        File.WriteAllText(benchProj, "{}");
        var args1100p = HmiLaunch.BuildArguments(slc1100, viewRoot);
        C("1.6.9: bench program passes --project .../projects/BENCH_R0.hmi.json when that file exists",
            args1100p.Count == 5
            && args1100p[0] == "--endpoint" && args1100p[1] == "127.0.0.1:44818" && args1100p[2] == "--window"
            && args1100p[3] == "--project"
            && args1100p[4] == Path.GetFullPath(benchProj),
            string.Join(" ", args1100p));

        var args1400 = HmiLaunch.BuildArguments(slc1400, viewRoot);
        C("1.6.9: station A (1766) program arguments are --endpoint 127.0.0.1:44838 --window, with no --project when missing",
            args1400.Count == 3
            && args1400[0] == "--endpoint"
            && args1400[1] == "127.0.0.1:44838"
            && args1400[2] == "--window"
            && !args1400.Contains("--project")
            && !string.Join(" ", args1400).Contains("44819", StringComparison.Ordinal)
            && !string.Join(" ", args1400).Contains("0.0.0.0", StringComparison.Ordinal),
            string.Join(" ", args1400));

        var a1proj = Path.Combine(projDir, "SAMPLE-101.hmi.json");
        File.WriteAllText(a1proj, "{}");
        var args1400p = HmiLaunch.BuildArguments(slc1400, viewRoot);
        C("1.6.9: station A program passes --project .../projects/SAMPLE-101.hmi.json when that file exists",
            args1400p.Count == 5
            && args1400p[1] == "127.0.0.1:44838"
            && args1400p[3] == "--project"
            && args1400p[4] == Path.GetFullPath(a1proj),
            string.Join(" ", args1400p));

        C("1.6.9: EnipPortForProgram is 44838 only for a 1766 program, else 44818",
            HmiLaunch.EnipPortForProgram(slc1400) == 44838
            && HmiLaunch.EnipPortForProgram(slc1100) == 44818
            && HmiLaunch.EnipPortForProgram(null) == 44818);

        if (repoRoot is not null)
        {
            var revL = Path.Combine(repoRoot, "src", "Studio500.Desktop", "LogicRevision.cs");
            var revA = Path.Combine(repoRoot, "src", "Studio500.Launcher", "LauncherRevision.cs");
            if (File.Exists(revL))
            {
                var s = File.ReadAllText(revL);
                C("1.7.4+: LogicRevision.Version is 1.7.4 or later (now 1.8.0: running indicator)",
                    PunchListChecks.VersionAtLeast(s, "1.8.0"), revL);
            }
            if (File.Exists(revA))
            {
                var s = File.ReadAllText(revA);
                C("1.1.6+: LauncherRevision.Version is 1.1.6 or later (now 1.2.0)",
                    PunchListChecks.VersionAtLeast(s, "1.2.0"), revA);
            }
            var locate = Path.Combine(repoRoot, "src", "Studio500.Core", "Studio", "EmulatorLocate.cs");
            var suite = Path.Combine(repoRoot, "src", "Studio500.Launcher", "SuiteLaunch.cs");
            if (File.Exists(locate) && File.Exists(suite))
            {
                var loc = File.ReadAllText(locate);
                var su = File.ReadAllText(suite);
                C("1.1.5: SuiteLaunch.FindEmulator uses EmulatorLocate (STUDIO500_EMULATOR, then search paths)",
                    su.Contains("EmulatorLocate.Find(", StringComparison.Ordinal)
                    && su.Contains("EmulatorLocate.SearchPaths(", StringComparison.Ordinal)
                    && loc.Contains("EnvPathName = \"STUDIO500_EMULATOR\"", StringComparison.Ordinal), suite);
            }
        }

        // Emulator binary search order: publish-linux before a stale src tree copy.
        var emuWork = Path.Combine(work, "emu-locate");
        Directory.CreateDirectory(emuWork);
        var tools = Path.Combine(emuWork, "Tools");
        var stale = Path.Combine(tools, "Studio500Emulator", "src", "Studio500Emulator.Ui", "bin", "Release", "net10.0");
        var fresh = Path.Combine(tools, "Studio500Emulator", "publish-linux");
        Directory.CreateDirectory(stale);
        Directory.CreateDirectory(fresh);
        var staleDll = Path.Combine(stale, "Studio500Emulator.Ui.dll");
        var freshDll = Path.Combine(fresh, "Studio500Emulator.Ui.dll");
        File.WriteAllText(staleDll, "stale-src");
        File.WriteAllText(freshDll, "publish-linux");
        var paths = EmulatorLocate.SearchPaths(launcherDir: Path.Combine(emuWork, "none-launch"), repoRoot: Path.Combine(emuWork, "none-repo"), toolsRoot: tools);
        C("1.1.5: EmulatorLocate lists publish-linux before the Tools src tree",
            EmulatorLocate.PublishLinuxComesBeforeSrc(paths), string.Join(" | ", paths));
        var foundBoth = EmulatorLocate.Find(null, paths);
        C("1.1.5: FindEmulator prefers Tools publish-linux over a stale src Studio500Emulator.Ui.dll",
            foundBoth == Path.GetFullPath(freshDll), foundBoth ?? "");
        var envDll = Path.Combine(emuWork, "override", "Studio500Emulator.Ui.dll");
        Directory.CreateDirectory(Path.GetDirectoryName(envDll)!);
        File.WriteAllText(envDll, "env");
        var foundEnvEmu = EmulatorLocate.Find(envDll, paths);
        C("1.1.5: STUDIO500_EMULATOR still overrides publish-linux and src",
            foundEnvEmu == Path.GetFullPath(envDll), foundEnvEmu ?? "");
        File.Delete(freshDll);
        var foundSrc = EmulatorLocate.Find(null, paths);
        C("1.1.5: FindEmulator falls back to the src tree when publish-linux is absent",
            foundSrc == Path.GetFullPath(staleDll), foundSrc ?? "");
        File.WriteAllText(freshDll, "publish-linux");

        C("1.1.5: PickLiveEmulatorEnipPort is null when none are running (no silent 44818)",
            HmiLaunch.PickLiveEmulatorEnipPort(Array.Empty<int>()) is null
            && HmiLaunch.PickLiveEmulatorEnipPort(Array.Empty<int>(), lastStartedByLauncher: 44818) is null);
        C("1.1.5: a single live loopback emulator is used, including a non-default port",
            HmiLaunch.PickLiveEmulatorEnipPort(new[] { 44858 }) == 44858
            && HmiLaunch.PickLiveEmulatorEnipPort(new[] { 44818 }) == 44818
            && HmiLaunch.PickLiveEmulatorEnipPort(new[] { 44838 }) == 44838);
        C("1.1.5: when 44818 and 44838 are both up, the 1766 station port 44838 is preferred unless the Emulator tile started 44818",
            HmiLaunch.PickLiveEmulatorEnipPort(new[] { 44818, 44838 }) == 44838
            && HmiLaunch.PickLiveEmulatorEnipPort(new[] { 44818, 44838 }, lastStartedByLauncher: 44818) == 44818
            && HmiLaunch.PickLiveEmulatorEnipPort(new[] { 44818, 44838, 44858 }, lastStartedByLauncher: 44858) == 44858);
        C("1.1.5: PickLiveEmulatorEnipPort never returns 44819 or 17632",
            HmiLaunch.PickLiveEmulatorEnipPort(new[] { 44819, 17632 }) is null
            && HmiLaunch.PickLiveEmulatorEnipPort(new[] { 44819, 44838 }) == 44838);
        C("1.1.5: several non-standard ports with no last-started pick are ambiguous (null, not 44818)",
            HmiLaunch.PickLiveEmulatorEnipPort(new[] { 44858, 44868 }) is null);

        bool threw17632 = false;
        try { _ = HmiLaunch.EndpointValue(17632); }
        catch (ArgumentOutOfRangeException) { threw17632 = true; }
        C("1.1.5: EndpointValue refuses port 17632", threw17632);

        var liveProj = Path.Combine(projDir, "SAMPLE-101.hmi.json");
        if (!File.Exists(liveProj)) File.WriteAllText(liveProj, "{}");
        // Give the project a 44818 defaultEndpoint so the live port must override it.
        File.WriteAllText(liveProj, "{\n  \"defaultEndpoint\": \"127.0.0.1:44818\"\n}\n");
        var argsLive = HmiLaunch.BuildArgumentsForProject(liveProj, runningEnipPort: 44838);
        C("1.1.5: BuildArgumentsForProject uses the running emulator port, not defaultEndpoint or 44818",
            argsLive.Count >= 5
            && argsLive[0] == "--endpoint"
            && argsLive[1] == "127.0.0.1:44838"
            && argsLive[3] == "--project",
            string.Join(" ", argsLive));
        var argsNone = HmiLaunch.BuildArguments(slc1400, viewRoot, runningEnipPort: 44858);
        C("1.1.5: BuildArguments uses the running emulator port even when the open program is a 1766 file",
            argsNone[0] == "--endpoint" && argsNone[1] == "127.0.0.1:44858",
            string.Join(" ", argsNone));

        if (repoRoot is not null)
        {
            var suPath = Path.Combine(repoRoot, "src", "Studio500.Launcher", "SuiteLaunch.cs");
            if (File.Exists(suPath))
            {
                var su = File.ReadAllText(suPath);
                C("1.1.6: StartHmi and StartHmiProject pass the running emulator port when one is resolved, open offline (--design --window, no --endpoint) when none runs, and never fall back to 44818",
                    su.Contains("ResolveViewLaunch(", StringComparison.Ordinal)
                    && su.Contains("HmiLaunch.BuildOfflineArgumentsForProject(projectPath)", StringComparison.Ordinal)
                    && su.Contains("runningEnipPort: port", StringComparison.Ordinal), suPath);
            }
        }

        info("1.6.9 HMI launch checks done.");
    }
}
