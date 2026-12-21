// Copyright (c) Bartlow Enterprises. All rights reserved.
using System.Net;
using Studio500Emulator;
using Avalonia;

namespace Studio500Emulator.Ui;

public static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        if (args.Contains("--version") || args.Contains("-V"))
        {
            Console.WriteLine(EmulatorRevision.VersionText());
            return 0;
        }
        if (args.Contains("--help") || args.Contains("-h"))
        {
            Console.WriteLine(EmulatorRevision.VersionText());
            Console.WriteLine("""

                Usage:
                  Studio500Emulator.Ui --version
                  Studio500Emulator.Ui [--slc PATH|UPLOAD_DIR] [--allow-download] [--bind 127.0.0.1] [--port 44818] [--admin-port 17631] [--scan-ms 2] [--io-config IO.json] [--catalog CAT] [--serial HEX]

                --catalog 1766-L32xxx selects the MicroLogix 1400 model.
                --serial HEX sets this instance's CIP serial (eight hex digits). Without it the serial comes from NAME.controller.json,
                or the bench serial 404F03C6 only when a bench1400 image is loaded, or a generated 454Dxxxx value kept across restarts.
                The window is the status/faceplate. View > Log opens the activity log.
                --automation-port N turns on the local automation port for the window (127.0.0.1 only, off by default).
                Launch with run/run-emulator.sh so no terminal stays open.
                Never binds 0.0.0.0. No traffic to any real PLC. No new PCCC features.
                """);
            return 0;
        }

        string slc = GetArg(args, "--slc") ?? FindDefaultSlc();
        string bindText = GetArg(args, "--bind") ?? "127.0.0.1";
        int enipPort = GetInt(args, "--port", 44818);
        int adminPort = GetInt(args, "--admin-port", 17631);
        int period = GetInt(args, "--scan-ms", 2);

        if (bindText is "0.0.0.0" or "*" or "::" or "[::]")
        {
            Console.Error.WriteLine("Refusing bind " + bindText + ". The emulator listens on 127.0.0.1 only, unless the owner says so.");
            return 2;
        }
        if (!IPAddress.TryParse(bindText, out var bind) || !IPAddress.IsLoopback(bind))
        {
            Console.Error.WriteLine("Bind address must be loopback (127.0.0.1). Got: " + bindText);
            return 2;
        }
        if (!File.Exists(slc) && !Directory.Exists(slc))
        {
            Console.Error.WriteLine("SLC file or upload folder not found: " + slc);
            return 2;
        }
        bool allowDownload = args.Contains("--allow-download") || Directory.Exists(slc);
        if (allowDownload && !Directory.Exists(slc))
        {
            Console.Error.WriteLine("--allow-download needs an upload folder as --slc.");
            return 2;
        }

        // G3: one emulator per port, checked before anything is loaded or bound (EmulatorInstanceLock).
        using var instance = EmulatorInstanceLock.TryAcquire(bind, new[] { enipPort, adminPort }, out string? lockMessage);
        if (instance is null)
        {
            Console.Error.WriteLine(lockMessage);
            return EmulatorInstanceLock.AlreadyRunningExitCode;
        }
        // Controller model and I/O from --catalog / --io-config / the .SLC SLOT lines (ModelLoader). Default 1763-L16BWA.
        // A 1766 catalog selects the MicroLogix 1400 model (UNVERIFIED). Alias-hazard addresses are refused.
        string? ioConfigJson = GetArg(args, "--io-config") is string ioConfig ? File.ReadAllText(ioConfig) : null;
        EmulatorHost host;
        uint? serial = null;
        if (GetArg(args, "--serial") is string serialText)
        {
            if (!Studio500Emulator.EmulatorSerial.TryParse(serialText, out uint sv)) { Console.Error.WriteLine("--serial must be eight hex digits (404F03C6 only when you mean the bench unit). Got: " + serialText); return 2; }
            serial = sv;
        }
        try { host = ModelLoader.Load(slc, GetArg(args, "--catalog"), ioConfigJson, null, allowDownload, serial).Host; }
        catch (Exception ex) when (ex is InvalidDataException or NotSupportedException or InvalidOperationException or ArgumentException)
        {
            Console.Error.WriteLine("Refusing to start: " + ex.Message);
            return 2;
        }
        if (allowDownload && !host.Is1400Model) host.Download = new DownloadController(host, slc, enabled: true);
        host.ScanPeriodMs = Math.Max(1, period);
        host.Start(bind, enipPort, adminPort, startScanner: true);
        App.Host = host;
        try
        {
            return AppBuilder.Configure<App>()
                .UsePlatformDetect()
                .WithInterFont()
                .LogToTrace()
                .StartWithClassicDesktopLifetime(args);
        }
        finally
        {
            host.Dispose();
        }
    }

    static string? GetArg(string[] args, string name)
    {
        for (int i = 0; i < args.Length - 1; i++)
            if (args[i] == name) return args[i + 1];
        return null;
    }

    static int GetInt(string[] args, string name, int fallback)
        => int.TryParse(GetArg(args, name), out int v) ? v : fallback;

    static string FindDefaultSlc()
    {
        string[] dirs =
        {
            Path.Combine(AppContext.BaseDirectory, "data", "fixtures", "r4-upload"),
            Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "data", "fixtures", "r4-upload"),
            Path.Combine(Directory.GetCurrentDirectory(), "data", "fixtures", "r4-upload"),
        };
        var dir = dirs.FirstOrDefault(Directory.Exists);
        if (dir is not null) return Path.GetFullPath(dir);
        string[] candidates =
        {
            Path.Combine(AppContext.BaseDirectory, "data", "BENCH_R0_ML1100.SLC"),
            Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "data", "BENCH_R0_ML1100.SLC"),
            Path.Combine(Directory.GetCurrentDirectory(), "data", "BENCH_R0_ML1100.SLC"),
        };
        return candidates.FirstOrDefault(File.Exists) ?? BlankDefaultSlc();
    }

    /// <summary>No program shipped and none given: start on the blank MicroLogix 1100 program (the same one Logic's
    /// New Project writes), in a temp folder, so a fresh install opens the emulator instead of exiting.</summary>
    static string BlankDefaultSlc()
    {
        var dir = Path.Combine(Path.GetTempPath(), "studio500-emulator-blank");
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, "UNTITLED_ML1100.SLC");
        if (!File.Exists(path)) Studio500.Ladder.BlankProgram.WriteFile(path, "ML1100", "UNTITLED");
        return path;
    }
}
