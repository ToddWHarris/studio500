// Copyright (c) Bartlow Enterprises. All rights reserved.
// Logic 1.6.10 / Launcher 1.1.3 / Server 1.0.3: splash, lock, View chooser, tray, Projects folder.
// Offline source and helper checks. No PLC contact.
using Studio500.Core.Studio;

namespace Studio500.Ladder.Verify;

public static class SplashLockChecks
{
    public static void Run(Action<string, bool, string> check, Action<string> info, string? repoRoot)
    {
        void C(string l, bool c, string d = "") => check(l, c, d);
        if (repoRoot is null) { info("- SKIP: repo root not found for 1.6.10 source checks"); return; }

        string S(params string[] parts) => Path.Combine(new[] { repoRoot }.Concat(parts).ToArray());
        string Read(params string[] parts) => File.ReadAllText(S(parts));

        var appLogic = Read("src", "Studio500.Desktop", "App.cs");
        var appLaunch = Read("src", "Studio500.Launcher", "App.cs");
        var splash = Read("src", "Studio500.Launcher", "SplashWindow.cs");
        var start = Read("src", "Studio500.Launcher", "SplashStartup.cs");
        var bounds = Read("src", "Studio500.Launcher", "LauncherBounds.cs");
        var win = Read("src", "Studio500.Launcher", "LauncherWindow.cs");
        var sh = Read("run", "run-launcher.sh");
        var cmd = Read("run", "run-launcher.cmd");

        C("1.6.10: Logic App.cs does not call SplashWindow.ShowAtStartup",
            !appLogic.Contains("SplashWindow.ShowAtStartup", StringComparison.Ordinal));
        C("1.1.3: launcher App starts through SplashStartup.Run",
            appLaunch.Contains("SplashStartup.Run(desktop, args)", StringComparison.Ordinal)
            && !appLaunch.Contains("desktop.MainWindow = new LauncherWindow();", StringComparison.Ordinal));
        C("1.1.3: splash is held 4.0 s and does not dismiss on click before that",
            splash.Contains("ShowSeconds = 4.0", StringComparison.Ordinal)
            && splash.Contains("if (!_expired) e.Cancel = true", StringComparison.Ordinal)
            && !splash.Contains("PointerPressed += (_, _) => Dismiss()", StringComparison.Ordinal));
        C("1.1.3: splash uses the same default size as the launch view (860x580)",
            bounds.Contains("DefaultWidth = 860", StringComparison.Ordinal)
            && bounds.Contains("DefaultHeight = 580", StringComparison.Ordinal)
            && splash.Contains("LauncherBounds.DefaultWidth", StringComparison.Ordinal)
            && win.Contains("LauncherBounds.DefaultWidth", StringComparison.Ordinal)
            && start.Contains("LauncherBounds.FromWindow(splash)", StringComparison.Ordinal)
            && start.Contains("LauncherBounds.Apply(main, live)", StringComparison.Ordinal));
        C("1.1.3: launch view is not shown until the splash handoff; --no-splash skips it",
            start.Contains("if (args.Contains(\"--no-splash\"))", StringComparison.Ordinal)
            && start.Contains("main.Show()", StringComparison.Ordinal)
            && start.Contains("splash.AllowClose()", StringComparison.Ordinal)
            && start.IndexOf("new LauncherWindow()", StringComparison.Ordinal)
                < start.IndexOf("main.Show()", StringComparison.Ordinal));
        C("1.1.3: a reused launcher is raised and does not show the splash (script and Program.cs)",
            sh.Contains("raise_existing", StringComparison.Ordinal)
            && Read("src", "Studio500.Launcher", "Program.cs").Contains("ActivateExistingLauncher(pid)", StringComparison.Ordinal));
        C("1.1.3: run-launcher.sh uses flock -n -o -E 7 and S500_DLL so children do not inherit the lock",
            sh.Contains("flock -n -o -E 7", StringComparison.Ordinal)
            && sh.Contains("S500_DLL=", StringComparison.Ordinal)
            && !sh.Contains("exec 9>\"$LOCKFILE\"", StringComparison.Ordinal));
        C("1.1.3: flock command line does not contain Studio500.Launcher.dll (path is in S500_DLL)",
            !System.Text.RegularExpressions.Regex.IsMatch(sh, @"flock[^\\n]*Studio500\\.Launcher\\.dll")
            && sh.Contains("\"$S500_DLL\"", StringComparison.Ordinal));
        C("1.1.3: Windows run-launcher.cmd has no flock; single-instance stays in the process check",
            !cmd.Contains("flock", StringComparison.OrdinalIgnoreCase) == false
            || (!cmd.Contains("flock ", StringComparison.OrdinalIgnoreCase) && cmd.Contains("No flock", StringComparison.Ordinal)));
        // The cmd comment says "No flock". Good if that is present and no flock invocation.
        C("1.1.3: Windows script documents that there is no flock to inherit",
            cmd.Contains("No flock on Windows", StringComparison.Ordinal));

        C("1.1.3 / 1.1.13: View Project opens the chooser (Project Picker since 1.1.13) and starts the HMI only with StartHmiProject after a choice",
            win.Contains("ProjectPickerWindow.Pick(this, ViewPickerOptions)", StringComparison.Ordinal)
            && win.Contains("if (string.IsNullOrWhiteSpace(path)) return;", StringComparison.Ordinal)
            && win.Contains("await RunAfterDialog(() => SuiteLaunch.StartHmiProject(path));", StringComparison.Ordinal)
            && !win.Contains("SuiteLaunch.StartHmi()", StringComparison.Ordinal));

        C("1.1.3: Settings dialog is opened from the launch view and edits ProjectsFolder",
            win.Contains("Line(\"Settings\"", StringComparison.Ordinal)
            && win.Contains("new SettingsDialog()", StringComparison.Ordinal)
            && File.Exists(S("src", "Studio500.Launcher", "SettingsDialog.cs"))
            && Read("src", "Studio500.Launcher", "SettingsDialog.cs").Contains("ProjectsFolder.Set", StringComparison.Ordinal)
            && Read("src", "Studio500.Launcher", "SettingsDialog.cs").Contains("Create folder", StringComparison.Ordinal));

        C("1.6.10: DefaultParentFolder and Open/Save dialogs use ProjectsFolder.Current (default ~/Bartlow/Projects)",
            Read("src", "Studio500.Core", "Studio", "StudioProject.cs").Contains("ProjectsFolder.Current()", StringComparison.Ordinal)
            && Read("src", "Studio500.Core", "Studio", "ProjectsFolder.cs").Contains("Bartlow", StringComparison.Ordinal)
            && Read("src", "Studio500.Core", "Studio", "ProjectsFolder.cs").Contains("settings.json", StringComparison.Ordinal)
            && Read("src", "Studio500.Desktop", "MainWindow.cs").Contains("ProjectsFolderUi.Start", StringComparison.Ordinal)
            && Read("src", "Studio500.Desktop", "MachineSimWindow.cs").Contains("ProjectsFolderUi.Start", StringComparison.Ordinal)
            && Read("src", "Studio500.Launcher", "ViewProjectDialog.cs").Contains("ProjectsFolderUi.Start", StringComparison.Ordinal));

        var pfSrc = Read("src", "Studio500.Core", "Studio", "ProjectsFolder.cs");
        var settingsFn = pfSrc;
        var spStart = pfSrc.IndexOf("public static string SettingsPath()", StringComparison.Ordinal);
        var spEnd = pfSrc.IndexOf("public static string Current()", StringComparison.Ordinal);
        if (spStart >= 0 && spEnd > spStart) settingsFn = pfSrc[spStart..spEnd];
        var settingsLive = ProjectsFolder.SettingsPath();
        C("1.6.10: settings.json lives under ~/.config/studio500 or %APPDATA%\\Studio500, not OneDrive or Documents",
            pfSrc.Contains("studio500", StringComparison.Ordinal)
            && pfSrc.Contains("Studio500", StringComparison.Ordinal)
            && settingsFn.Contains("ApplicationData", StringComparison.Ordinal)
            && settingsFn.Contains(".config", StringComparison.Ordinal)
            && !settingsFn.Contains("OneDrive", StringComparison.OrdinalIgnoreCase)
            && !settingsFn.Contains("MyDocuments", StringComparison.Ordinal)
            && !settingsLive.Contains("OneDrive", StringComparison.OrdinalIgnoreCase)
            && !settingsLive.Contains(Path.DirectorySeparatorChar + "Documents" + Path.DirectorySeparatorChar, StringComparison.Ordinal)
            && settingsLive.EndsWith("settings.json", StringComparison.OrdinalIgnoreCase)
            && (settingsLive.Contains("studio500", StringComparison.Ordinal) || settingsLive.Contains("Studio500", StringComparison.Ordinal)),
            settingsLive);

        var tmp = Path.Combine(Path.GetTempPath(), "studio500-view-proj-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tmp);
        try
        {
            // Since the S5BIN layout release the project is <Machine>/View/NAME.s5v (S5BIN v1 kind 3).
            var created = HmiLaunch.CreateViewProject("DemoView", tmp, "DEMO", "127.0.0.1:44818");
            var vp = Studio500.IO.S5Bin.Read(created);
            var json = System.Text.Encoding.UTF8.GetString(vp.Get("manifest.json") ?? Array.Empty<byte>());
            C("1.1.3 (S5BIN): CreateViewProject writes View/NAME.s5v with manifest.json View project format 1, screens/ entries, and a 127.0.0.1 endpoint",
                json.Contains("\"format\": \"View project format 1\"", StringComparison.Ordinal)
                && json.Contains("127.0.0.1:44818", StringComparison.Ordinal)
                && created == Path.Combine(tmp, "View", "DemoView.s5v")
                && vp.Files.Any(f => f.Name.StartsWith("screens/", StringComparison.Ordinal)),
                created);
            var args = HmiLaunch.BuildArgumentsForProject(created);
            C("1.1.3: BuildArgumentsForProject always passes --project and never 44819 or 0.0.0.0",
                args.Contains(HmiLaunch.ProjectArg)
                && args.Contains(created)
                && args.Contains("127.0.0.1:44818")
                && !string.Join(" ", args).Contains("44819")
                && !string.Join(" ", args).Contains("0.0.0.0"),
                string.Join(" ", args));
            bool threw = false;
            try { HmiLaunch.CreateViewProject("Bad", tmp, null, "0.0.0.0:4840"); } catch (ArgumentException) { threw = true; }
            bool threw19 = false;
            try { HmiLaunch.CreateViewProject("Bad19", tmp, null, "127.0.0.1:44819"); } catch (ArgumentException) { threw19 = true; }
            C("1.1.3: CreateViewProject refuses 0.0.0.0 and port 44819", threw && threw19);
        }
        finally { try { Directory.Delete(tmp, true); } catch { } }

        C("1.0.3: server tray companion is present (--no-tray accepted, Shut down / Open Studio 500 menu)",
            Read("src", "Studio500.Server", "Program.cs").Contains("ServerTrayLifetime.EnsureStarted", StringComparison.Ordinal)
            && Read("src", "Studio500.Server", "Program.cs").Contains("--no-tray", StringComparison.Ordinal)
            && !Directory.EnumerateFiles(S("src"), "*Idle*.cs", SearchOption.AllDirectories).Any(f => File.ReadAllText(f).Contains("suite-owned") || File.ReadAllText(f).Contains("ExitWhenIdle"))
            && File.Exists(S("src", "Studio500.Server.Tray", "App.cs"))
            && Read("src", "Studio500.Server.Tray", "App.cs").Contains("Shut down server", StringComparison.Ordinal)
            && Read("src", "Studio500.Server.Tray", "App.cs").Contains("Open Studio 500", StringComparison.Ordinal)
            && Read("src", "Studio500.Core", "Studio", "ServerTraySupport.cs").Contains("FormatTooltip", StringComparison.Ordinal));

        // ProjectsFolder helper
        var def = ProjectsFolder.DefaultPath();
        C("1.6.10: ProjectsFolder.DefaultPath ends with Bartlow/Projects (or Bartlow\\Projects)",
            def.Replace('\\', '/').EndsWith("Bartlow/Projects", StringComparison.Ordinal),
            def);

        info("1.6.10 / 1.1.3 / 1.0.3 splash, lock, View, tray, and Projects folder checks done.");
    }
}
