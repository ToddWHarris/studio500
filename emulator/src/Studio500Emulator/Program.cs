using System.Net;

namespace Studio500Emulator;

public static class Program
{
    public static int Main(string[] args)
    {
        Console.Title = EmulatorHost.ProcessTitle;
        if (args.Contains("--version") || args.Contains("-V"))
        {
            Console.WriteLine(EmulatorRevision.VersionText());
            return 0;
        }
        if (args.Contains("--help") || args.Contains("-h"))
        {
            PrintHelp();
            return 0;
        }
        if (args.Contains("--self-test"))
            return SelfTest();

        string slc = GetArg(args, "--slc") ?? FindDefaultSlc();
        string bindText = GetArg(args, "--bind") ?? "127.0.0.1";
        int enipPort = GetInt(args, "--port", 44818);
        int adminPort = GetInt(args, "--admin-port", AdminServer.DefaultPort);
        int period = GetInt(args, "--scan-ms", 2);

        if (bindText == "0.0.0.0" || bindText == "*" || bindText == "::" || bindText == "[::]")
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
            Console.Error.WriteLine("--allow-download needs an upload folder as --slc (SYS 0, LAD and config files come from it).");
            return 2;
        }
        // G3: one emulator per port. Checked before the program is loaded, before any bind and before download state.
        using var instance = EmulatorInstanceLock.TryAcquire(bind, new[] { enipPort, adminPort }, out string? lockMessage);
        if (instance is null)
        {
            Console.Error.WriteLine(lockMessage);
            return EmulatorInstanceLock.AlreadyRunningExitCode;
        }
        // Controller model: --catalog selects it, default 1763-L16BWA. A 1766 catalog selects the
        // MicroLogix 1400 model, labelled UNVERIFIED. --model ml1100|ml1400 is a family check on --catalog.
        string? catalog = GetArg(args, "--catalog");
        if (GetArg(args, "--model") is string model)
        {
            string m = model.Trim().ToLowerInvariant();
            bool want1400 = m is "ml1400" or "1400" or "1766";
            if (!want1400 && m is not ("ml1100" or "1100" or "1763"))
            {
                Console.Error.WriteLine("--model must be ml1100 or ml1400. Got: " + model);
                return 2;
            }
            if (want1400 && catalog is null)
            {
                Console.Error.WriteLine("--model ml1400 needs --catalog with the full catalog number: " + string.Join(", ", Studio500Emulator.MachineSim.Ml1400Model.Catalogs) + ". The emulator does not guess the suffix.");
                return 2;
            }
            if (catalog is not null && Studio500Emulator.MachineSim.Ml1400Model.IsFamily(catalog) != want1400)
            {
                Console.Error.WriteLine("--model " + model + " disagrees with --catalog " + catalog + ".");
                return 2;
            }
        }
        string? ioConfigJson = GetArg(args, "--io-config") is string ioConfig ? File.ReadAllText(ioConfig) : null;
        ModelLoader.Result loaded;
        uint? serial = null;
        if (GetArg(args, "--serial") is string serialText)
        {
            if (!EmulatorSerial.TryParse(serialText, out uint sv)) { Console.Error.WriteLine("--serial must be eight hex digits (for example 404F03C6 only when you mean the bench unit). Got: " + serialText); return 2; }
            serial = sv;
        }
        try { loaded = ModelLoader.Load(slc, catalog, ioConfigJson, null, allowDownload, serial); }
        catch (Exception ex) when (ex is InvalidDataException or NotSupportedException or InvalidOperationException or ArgumentException)
        {
            Console.Error.WriteLine("Refusing to start: " + ex.Message);
            return 2;
        }
        using var host = loaded.Host;
        if (allowDownload && !host.Is1400Model) host.Download = new DownloadController(host, slc, enabled: true);
        host.ScanPeriodMs = Math.Max(1, period);
        host.Start(bind, enipPort, adminPort, startScanner: true);
        Console.WriteLine(EmulatorHost.ProcessTitle);
        Console.WriteLine("Program: " + slc);
        var lay = host.Io.Layout;
        Console.WriteLine("Controller: " + lay.Catalog + " (" + (lay.IsUnverified1400 ? "MicroLogix 1400 model, " + Studio500Emulator.MachineSim.Ml1400Model.Label : "MicroLogix 1100") + ")");
        Console.WriteLine("I/O: I:0 " + lay.EmbeddedInputWords + " words, O:0 " + lay.EmbeddedOutputWords + " words; expansion "
            + (lay.Expansion.Count == 0 ? "none" : string.Join(", ", lay.Expansion.Select(x => $"slot {x.Slot} {x.Catalog} {x.Inputs.Count}/{x.Outputs.Count}"))) + " (from " + loaded.LayoutSource + ")");
        foreach (var w in loaded.Warnings.Take(20)) Console.WriteLine("Warning: " + w);
        if (loaded.SeededStatus.Count > 0) Console.WriteLine("S2 words from the .SLC (encoding UNKNOWN): " + string.Join(", ", loaded.SeededStatus.Select(x => $"S:{x.Word}={x.Value}")));
        Console.WriteLine("ENIP/PCCC: " + bind + ":" + host.Enip!.Port + "  (Studio500 gateway 127.0.0.1" + (host.Enip.Port == 44818 ? "" : ":" + host.Enip.Port) + ")");
        Console.WriteLine("Admin API: http://" + bind + ":" + host.Admin!.Port + "/  (loopback only)");
        Console.WriteLine("TON time base: LadderApi.TimeBaseSeconds (0x0F=0.01, 0xA7=0.001, 0x56=1.0). TOF/RTO refused.");
        if (host.Image1400Mode) Console.WriteLine("MicroLogix 1400 image loaded from " + slc + (host.Pccc1400!.LadderRuns ? "; ladder runs." : "; ladder NOT run: " + host.Pccc1400.DecodeProblem) + " Identity: " + host.Identity1400.Name + " serial " + host.Identity1400.SerialNumber.ToString("X8") + " (" + host.SerialSource + ")" + ". Download and mode change accepted.");
        else if (allowDownload) Console.WriteLine("Download emulation ON (0x80/0x88/0x11/0xAA/0x52/0x8F/0x12, List Identity serial EMU1). See download-spec.md.");
        Console.WriteLine("Loopback only, no traffic to any real PLC. Ctrl+C to stop.");
        var done = new ManualResetEventSlim(false);
        Console.CancelKeyPress += (_, e) => { e.Cancel = true; done.Set(); };
        // SIGTERM (kill, systemd stop) also exits through here, so the instance lock's .pid file is removed.
        using var term = System.Runtime.InteropServices.PosixSignalRegistration.Create(System.Runtime.InteropServices.PosixSignal.SIGTERM, c => { c.Cancel = true; done.Set(); });
        done.Wait();
        return 0;
    }

    private static int SelfTest()
    {
        // Thin wrapper so `dotnet run -- --self-test` works without the test project.
        Console.WriteLine("Run the test project: dotnet run --project tests/Studio500Emulator.Tests/Studio500Emulator.Tests.csproj");
        return 0;
    }

    private static string? GetArg(string[] args, string name)
    {
        for (int i = 0; i < args.Length - 1; i++)
            if (args[i] == name) return args[i + 1];
        return null;
    }

    private static int GetInt(string[] args, string name, int fallback)
        => int.TryParse(GetArg(args, name), out int v) ? v : fallback;

    private static string FindDefaultSlc()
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

    private static void PrintHelp()
    {
        Console.WriteLine(EmulatorRevision.VersionText());
        Console.WriteLine("""

            Usage:
              Studio500Emulator --version
              Studio500Emulator [--slc PATH|UPLOAD_DIR] [--allow-download] [--bind 127.0.0.1] [--port 44818] [--admin-port 17631] [--scan-ms 2] [--io-config IO.json]
                             [--catalog 1763-L16BWA|1766-L32BWA|...] [--model ml1100|ml1400] [--serial HEX]

            --catalog 1766-L32xxx selects the MicroLogix 1400 model. For 1766-L32BWA the identity (List Identity, 06 03 reply), S2 size,
            force table sizes, mode change, upload and download follow captures of the bench unit. The bench serial 404F03C6 is used only for a bench 1400 image (data/fixtures/bench1400-*) or --serial 404F03C6; otherwise each instance has its own serial (--serial, NAME.controller.json, or a generated 454Dxxxx value kept in the Studio 500 state directory);
            other catalogs and everything not captured stay labelled UNVERIFIED. --slc FOLDER with a 1400 upload (file00_type03_sys.bin)
            loads that image: served over PCCC 0xA2, mode change and the 62 step download accepted, ladder run when it decodes. Without --io-config the expansion cards come from the .SLC SLOT lines. I:slot / O:slot addresses that the I/O
            configuration does not have are refused (alias hazard). With an .SLC the 1766 model refuses download, upload, online edit and
            Clear Processor Memory (UNKNOWN on a 1400); with an upload folder it accepts upload, mode 01/06 and download.

            Exit codes: 0 stopped, 2 bad arguments, 3 another emulator already holds --port or --admin-port
            (lock <XDG_RUNTIME_DIR or /tmp>/studio500-ml1100-emulator-<port>.lock).

            Studio500: add a machine entry plcIp=127.0.0.1 port=44818 (or --port), same tag map. Do not use --offline.
            Admin API: see README.md (http://127.0.0.1:17631/). Never binds 0.0.0.0. No traffic to any real PLC.
            """);
    }
}
