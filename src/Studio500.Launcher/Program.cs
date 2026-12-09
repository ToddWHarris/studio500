// Copyright (c) Bartlow Enterprises Ltd. All rights reserved.
// Studio 500 launcher entry. Linux and Windows. Starts other apps as separate
// processes and stays open. Single-instance: a second launch shows a message
// and exits; it never kills the running launcher or a running server.
using Avalonia;
using Studio500.Core;
using Studio500.Core.Studio;

namespace Studio500.Launcher;

internal static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        if (args.Length > 0 && args[0] is "--help" or "-h")
        {
            Console.WriteLine(StudioProduct.Title(StudioProduct.AppLauncher));
            Console.WriteLine("Usage: Studio500.Launcher");
            Console.WriteLine("Starts the Studio 500 applications, creates a project folder, and opens recent work.");
            Console.WriteLine("The launcher stays open after it starts an app.");
            Console.WriteLine("  --version        Print the launcher revision and build date.");
            Console.WriteLine("  --resolve        Print desktop=, server=, emulator= and hmi= paths. Exit 0 only when desktop, server and emulator exist.");
            Console.WriteLine("  --start-server   Start the server, or reuse the one already on 127.0.0.1:4840. Never kills it.");
            Console.WriteLine("  --capture <dir>  Write dark and light screenshots into <dir> and exit. Does not kill a running launcher or server.");
            Console.WriteLine("  --no-splash      Skip the 4 s splash and show the launch view immediately.");
            Console.WriteLine(" --automation-port N (or STUDIO500_AUTOMATION_PORT=N) Local automation port on 127.0.0.1:N, off by default.");
            Console.WriteLine("                   Apps started from the tiles then get their own port: N+1 Logic, N+2 Emulator, N+3 Server status window,");
            Console.WriteLine(" N+4 Machine Sim, N+5 View, N+6 Admin Settings, N+7 I/O Sim Panel. GET http://127.0.0.1:N/children lists them.");
            return;
        }
        if (args.Length > 0 && args[0] == "--version")
        {
            Console.WriteLine(StudioProduct.Title(StudioProduct.AppLauncher) + " " + LauncherRevision.Version + " built " + LauncherRevision.BuildDate);
            return;
        }
        if (args.Length > 0 && args[0] == "--resolve")
        {
            Environment.Exit(SuiteLaunch.PrintResolve());
            return;
        }
        if (args.Length > 0 && args[0] == "--start-server")
        {
            var result = SuiteLaunch.StartServer();
            if (result.AlreadyRunning)
            {
                SuiteLaunch.ShowVisibleMessage("Studio 500", result.Message);
                return;
            }
            Console.WriteLine("Started Studio500 Server.");
            return;
        }

        string? captureDir = null;
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i] == "--capture" && i + 1 < args.Length)
            {
                captureDir = args[i + 1];
                break;
            }
        }
        App.CaptureDirectory = captureDir;

        if (SuiteLaunch.FindOtherLauncherPid() is int pid)
        {
            var msg = "Studio 500 launcher already running (pid " + pid + ")";
            if (captureDir is not null)
            {
                Console.Error.WriteLine(msg);
                Environment.Exit(2);
                return;
            }
            if (!SuiteLaunch.ActivateExistingLauncher(pid))
                SuiteLaunch.ShowVisibleMessage("Studio 500", msg);
            return;
        }

        // the owner end the process once the lifetime returns (no thread can keep it alive).
        // stop the Server and the status window when the Launcher exits, so the listen port is not left bound.
        AppDomain.CurrentDomain.ProcessExit += (_, _) => ServerTraySupport.StopSuiteServer();
        Studio500.Desktop.AppExit.Run(() => BuildAvaloniaApp().StartWithClassicDesktopLifetime(args));
    }

    public static AppBuilder BuildAvaloniaApp()
        => AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .WithInterFont()
            .LogToTrace();
}
