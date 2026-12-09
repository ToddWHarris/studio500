// Studio 500 HMI runtime. Bartlow Enterprises, all rights reserved.
using Avalonia;

namespace Studio500.View;

internal static class Program
{
    public static string ProjectFolder = "";
    public static string? EndpointKey;
    public static bool FullScreen;
    public static string? CaptureDir;
    public static bool DesignMode;
    public static string? CaptureEditorDir;
    public static string? CaptureManageDir;
    public static string? CaptureEditorLiveDir;
    public static string? CaptureProjectDir;
    public static string? CaptureBindingsDir;
    public static string? CaptureTagDbDir;
    public static bool ProjectExplicit;
    public static string? RenderTestVisibilityDir;
    public static string? RenderTestScreensDir;
    public static string? RenderTestBindingsDir;
    public static string? RenderTestSysTagsDir;
    public static string? RenderTestStatePicsDir;
    public static string? RenderTestPresetsDir;
    public static string? RenderTestMissingDir;
    public static string? RenderTestClockDir;
    public static string? RenderTestIndicatorDir;
    public static string? RenderTestCloseDir;
    public static string? RenderTestV03126Dir;
    public static string? RenderTestWysiwygDir;
    public static string? RenderTestV03128Dir;
    public static string? RenderTestV040Dir;
    public static string? RenderTestV050Dir;
    /// <summary>0.3.12.3: a render test or capture mode is running (no run-state file).</summary>
    public static bool Harness;
    public static string? CaptureStatePicsDir;
    public static string? CaptureAnimDir;
    public static string? CaptureSysTagsDir;
    public static string? CaptureV13Dir;
    /// <summary>0.4.5 automation port from --automation-port N or STUDIO500_AUTOMATION_PORT=N (1025-65535); null = off.</summary>
    public static int? AutomationPort;
    /// <summary>0.4.7: --geometry WxH+X+Y, the runtime window's client size and frame position in physical screen pixels
    /// (Windows display scaling included). Used to lay out the HMI beside the Operator Station for test runs and video.</summary>
    public static (int W, int H, int X, int Y)? Geometry;
    public static string? RenderTestContrastDir;
    public static bool RenderScreenSizeMode;
    public static string? RenderTestJh21Dir;
    public static string? RenderTestImgScaleDir;
    public static string? RenderTestAnimDir;
    public static string? RenderTestAnimPicsDir;
    public static string? CaptureAnimPicsDir;
    public static string? RenderTestV0415Dir;
    public static string? CaptureV0415Dir;
    public static string? CaptureV0416Dir;

    [STAThread]
    public static int Main(string[] args)
    {
        // Every non-GUI mode returns before Avalonia starts, so the launcher probes (--resolve, --version) never open a window.
        string mode = "gui";
        var reads = new List<string>();
        string? migrateSrc = null, compileSrc = null, restoreSrc = null, outPath = null;
        for (int i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--project" when i + 1 < args.Length: ProjectFolder = args[++i]; ProjectExplicit = true; break;
                case "--endpoint" when i + 1 < args.Length: EndpointKey = args[++i]; break;
                case "--fullscreen": FullScreen = true; break;
                case "--geometry" when i + 1 < args.Length:
                    if (ParseGeometry(args[++i]) is not { } g) { Console.Error.WriteLine("Studio500.View: --geometry needs WxH+X+Y in screen pixels, for example 1000x625+0+0."); return 2; }
                    Geometry = g; break;
                case "--window": FullScreen = false; break;   // passed by the Studio 500 launcher HMI tile
                case "--capture" when i + 1 < args.Length: CaptureDir = args[++i]; break;
                case "--design": DesignMode = true; break;
                case "--automation-port" when i + 1 < args.Length:
                    if (!int.TryParse(args[++i], out var ap) || ap is <= 1024 or >= 65536)
                    {
                        Console.Error.WriteLine("Studio500.View: --automation-port needs a port number from 1025 to 65535.");
                        return 2;
                    }
                    AutomationPort = ap; break;
                case "--reset-retentive": mode = "reset-retentive"; break;
                case "--capture-manage" when i + 1 < args.Length: CaptureManageDir = args[++i]; DesignMode = true; break;
                case "--capture-editor" when i + 1 < args.Length: CaptureEditorDir = args[++i]; DesignMode = true; break;
                case "--capture-project" when i + 1 < args.Length: CaptureProjectDir = args[++i]; DesignMode = true; break;
                case "--capture-editor-live" when i + 1 < args.Length: CaptureEditorLiveDir = args[++i]; DesignMode = true; break;
                case "--capture-bindings" when i + 1 < args.Length: CaptureBindingsDir = args[++i]; DesignMode = true; break;
                case "--capture-tagdb" when i + 1 < args.Length: CaptureTagDbDir = args[++i]; DesignMode = true; break;
                case "--render-test-visibility" when i + 1 < args.Length: RenderTestVisibilityDir = args[++i]; break;
                case "--render-test-screens" when i + 1 < args.Length: RenderTestScreensDir = args[++i]; break;
                case "--render-test-bindings" when i + 1 < args.Length: RenderTestBindingsDir = args[++i]; break;
                case "--render-test-systags" when i + 1 < args.Length: RenderTestSysTagsDir = args[++i]; break;
                case "--render-test-statepics" when i + 1 < args.Length: RenderTestStatePicsDir = args[++i]; break;
                case "--render-test-presets" when i + 1 < args.Length: RenderTestPresetsDir = args[++i]; break;
                case "--render-test-missing" when i + 1 < args.Length: RenderTestMissingDir = args[++i]; break;
                case "--render-test-clock" when i + 1 < args.Length: RenderTestClockDir = args[++i]; break;
                case "--render-test-indicator" when i + 1 < args.Length: RenderTestIndicatorDir = args[++i]; break;
                case "--render-test-close" when i + 1 < args.Length: RenderTestCloseDir = args[++i]; break;
                case "--render-test-v03126" when i + 1 < args.Length: RenderTestV03126Dir = args[++i]; break;
                case "--render-test-wysiwyg" when i + 1 < args.Length: RenderTestWysiwygDir = args[++i]; break;
                case "--render-test-v03128" when i + 1 < args.Length: RenderTestV03128Dir = args[++i]; break;
                case "--render-test-v040" when i + 1 < args.Length: RenderTestV040Dir = args[++i]; break;
                case "--render-test-v050" when i + 1 < args.Length: RenderTestV050Dir = args[++i]; break;
                case "--render-test-contrast" when i + 1 < args.Length: RenderTestContrastDir = args[++i]; break;
                case "--render-test-imgscale" when i + 1 < args.Length: RenderTestImgScaleDir = args[++i]; break;
                case "--render-test-anim" when i + 1 < args.Length: RenderTestAnimDir = args[++i]; break;
                case "--render-test-animpics" when i + 1 < args.Length: RenderTestAnimPicsDir = args[++i]; break;
                case "--capture-animpics" when i + 1 < args.Length: CaptureAnimPicsDir = args[++i]; DesignMode = true; break;
                case "--render-test-v0415" when i + 1 < args.Length: RenderTestV0415Dir = args[++i]; break;
                case "--capture-v0415" when i + 1 < args.Length: CaptureV0415Dir = args[++i]; DesignMode = true; break;
                case "--capture-v0416" when i + 1 < args.Length: CaptureV0416Dir = args[++i]; DesignMode = true; break;
                case "--render-test-jh21" when i + 1 < args.Length: RenderTestJh21Dir = args[++i]; break;
                case "--capture-statepics" when i + 1 < args.Length: CaptureStatePicsDir = args[++i]; DesignMode = true; break;
                case "--capture-anim" when i + 1 < args.Length: CaptureAnimDir = args[++i]; DesignMode = true; break;
                case "--capture-systags" when i + 1 < args.Length: CaptureSysTagsDir = args[++i]; DesignMode = true; break;
                case "--capture-v13" when i + 1 < args.Length: CaptureV13Dir = args[++i]; DesignMode = true; break;
                case "--validate": mode = "validate"; break;
                case "--resolve": mode = "resolve"; break;
                case "--version": mode = "version"; break;
                case "--waiting": mode = "waiting"; break;
                case "--read": mode = "read"; while (i + 1 < args.Length && !args[i + 1].StartsWith("--")) reads.Add(args[++i]); break;
                case "--help" or "-h": mode = "help"; break;
                // 0.3.12 (S5BIN v1): --migrate LEGACY --out DEST.s5v, --compile PROJECT.s5v [--out DEST.s5r]
                case "--migrate" when i + 1 < args.Length: mode = "migrate"; migrateSrc = args[++i]; break;
                case "--compile" when i + 1 < args.Length: mode = "compile"; compileSrc = args[++i]; break;
                case "--restore" when i + 1 < args.Length: mode = "restore"; restoreSrc = args[++i]; break;
                case "--out" when i + 1 < args.Length: outPath = args[++i]; break;
                // 0.3.12: a project file may be given without --project (Studio500.View Line1.s5r --window)
                case var a when !a.StartsWith('-') && !ProjectExplicit: ProjectFolder = a; ProjectExplicit = true; break;
                default:
                    Console.Error.WriteLine($"Studio500.View: unknown or incomplete argument '{args[i]}'. See --help.");
                    return 2;
            }
        }
        if (ProjectFolder == "") ProjectFolder = Environment.GetEnvironmentVariable("STUDIO500_HMI_PROJECT") ?? "";
        if (ProjectFolder == "" && !DesignMode) ProjectFolder = DefaultProject();
        EndpointKey ??= Environment.GetEnvironmentVariable("STUDIO500_HMI_ENDPOINT");
        if (AutomationPort is null && int.TryParse(Environment.GetEnvironmentVariable("STUDIO500_AUTOMATION_PORT"), out var envPort) && envPort is > 1024 and < 65536)
            AutomationPort = envPort;
        if (DesignMode && FullScreen)
        {
            Console.Error.WriteLine("Studio500.View: --design cannot be used with --fullscreen (the panel stays Run only).");
            return 1;
        }
        try
        {
            switch (mode)
            {
                case "help": Help(); return 0;
                case "version": Console.WriteLine(Version); return 0;
                case "validate": return Validate();
                case "reset-retentive": return ResetRetentive();
                case "resolve": return Resolve();
                case "read": return ReadCheck(reads);
                case "waiting": return WaitingCheck();
                case "migrate": return Migrate(migrateSrc!, outPath);
                case "compile": return Compile(compileSrc!, outPath);
                case "restore": return Restore(restoreSrc!, outPath);
            }
        }
        catch (Exception e) { Console.Error.WriteLine("Studio500.View: " + e.Message); return 1; }
        if (outPath is not null)
        {
            Console.Error.WriteLine("Studio500.View: --out is used only with --migrate, --compile or --restore.");
            return 2;
        }
        // 0.3.12 (spec 5.4): the panel runs only a compiled .s5r; the Designer edits only the .s5v source.
        if (DesignMode && Studio500.View.Comms.ViewFile.IsS5r(ProjectFolder))
        {
            Console.Error.WriteLine("Studio500.View: " + Path.GetFileName(ProjectFolder) + " " + Studio500.View.Comms.ViewFile.RuntimeRefused);
            return 1;
        }
        if (!DesignMode && Studio500.View.Comms.ViewFile.IsS5v(ProjectFolder))
        {
            Console.Error.WriteLine($"Studio500.View: {Path.GetFileName(ProjectFolder)} is a View project (the editable source). The panel runs the compiled runtime: compile it with --compile \"{ProjectFolder}\" (or Designer File > Compile Runtime) and run the .s5r. Open the .s5v with --design to edit it.");
            return 1;
        }
        if (RenderTestVisibilityDir is not null && DesignMode)
        {
            Console.Error.WriteLine("Studio500.View: --render-test-visibility cannot be combined with --design.");
            return 1;
        }
        if (RenderTestVisibilityDir is not null || RenderTestScreensDir is not null || RenderTestBindingsDir is not null || CaptureDir is not null || CaptureEditorDir is not null || CaptureManageDir is not null || CaptureEditorLiveDir is not null || CaptureProjectDir is not null || CaptureBindingsDir is not null || CaptureTagDbDir is not null || RenderTestSysTagsDir is not null || CaptureSysTagsDir is not null || CaptureV13Dir is not null || RenderTestStatePicsDir is not null || CaptureStatePicsDir is not null || CaptureAnimDir is not null || CaptureAnimPicsDir is not null || RenderTestAnimPicsDir is not null || RenderTestV0415Dir is not null || CaptureV0415Dir is not null || CaptureV0416Dir is not null || RenderTestPresetsDir is not null || RenderTestMissingDir is not null || RenderTestClockDir is not null || RenderTestIndicatorDir is not null || RenderTestCloseDir is not null || RenderTestV03126Dir is not null || RenderTestWysiwygDir is not null || RenderTestV03128Dir is not null || RenderTestV040Dir is not null || RenderTestV050Dir is not null || RenderTestContrastDir is not null || RenderTestJh21Dir is not null || RenderTestImgScaleDir is not null || RenderTestAnimDir is not null)
        {
            // 0.3.12.3: tests and captures never write the run-state file under ~/.local/state.
            Harness = true;
            // Tests and captures never read or write the panel's HMI clock offset file (0.3.11).
            Runtime.ClockFactory ??= p => new Studio500.View.Comms.HmiClock(null);
            // Watchdog: capture modes must always exit by themselves (headless use under xvfb), even if rendering stalls.
            var t = new Thread(() => { Thread.Sleep(TimeSpan.FromSeconds(180)); Console.Error.WriteLine("capture watchdog: exiting after 180 s"); Environment.Exit(3); }) { IsBackground = true };
            t.Start();
        }
        var rc = BuildAvaloniaApp().StartWithClassicDesktopLifetime([]);
        return RenderTestVisibilityDir is not null || RenderTestScreensDir is not null || RenderTestBindingsDir is not null || RenderTestSysTagsDir is not null || RenderTestStatePicsDir is not null || RenderTestPresetsDir is not null || RenderTestMissingDir is not null || RenderTestClockDir is not null || RenderTestIndicatorDir is not null || RenderTestCloseDir is not null || RenderTestV03126Dir is not null || RenderTestWysiwygDir is not null || RenderTestV03128Dir is not null || RenderTestV040Dir is not null || RenderTestV050Dir is not null || RenderTestContrastDir is not null || RenderTestJh21Dir is not null || RenderTestImgScaleDir is not null || RenderTestAnimDir is not null || RenderTestAnimPicsDir is not null || RenderTestV0415Dir is not null ? rc : 0;
    }

    /// <summary>SemVer plus git short hash, e.g. 0.1.0+03ee26d (from AssemblyInformationalVersion).</summary>
    public static string Version => Studio500.View.Comms.BuildInfo.Version;

    static void Help()
    {
        Console.WriteLine("Studio500.View [--project] FILE.s5r [--endpoint key|host:port] [--fullscreen|--window] [--geometry WxH+X+Y] [--capture DIR]   (panel: runs a compiled .s5r; legacy FILE.hmi.json|DIR still runs)");
        Console.WriteLine("Studio500.View --compile PROJECT.s5v [--out DEST.s5r]   (validate, then write the compiled runtime; default <Machine>/Runtime/NAME.s5r)");
        Console.WriteLine("Studio500.View --restore FILE.s5r --out DEST.s5v   (Runtime Restore: a compiled runtime back to an editable .s5v, lossless; never overwrites)");
        Console.WriteLine("Studio500.View --migrate LEGACY.hmi.json|DIR --out DEST.s5v   (one-time import of a legacy View project; legacy files are only read)");
        Console.WriteLine("Studio500.View --design [--project FILE.s5v|FILE.hmi.json|DIR] [--capture-editor DIR] [--capture-editor-live DIR] [--capture-bindings DIR] [--capture-tagdb DIR] [--capture-systags DIR] [--capture-statepics DIR] [--capture-anim DIR] [--capture-animpics DIR] [--endpoint host:port]");
        Console.WriteLine("Add --automation-port N (or STUDIO500_AUTOMATION_PORT=N) to Designer (--design) or runtime: local automation port on 127.0.0.1:N, off by default; GET http://127.0.0.1:N/help lists the commands.");
        Console.WriteLine("Studio500.View --reset-retentive [--project ...]   (delete this station's retentive HMI tag values; next start uses the initial values)");
        Console.WriteLine("Studio500.View --render-test-contrast DIR [--project ...]    (contrast: Re-sync, From symbol, SET DATE AND TIME, Binding dialog, chips, P4 banner text)");
        Console.WriteLine("Studio500.View --render-test-animpics DIR [--project ...]   (0.4.14 picture per State Table row on an Image: Designer preview, run time, Validate, no writes; no PLC)");
        Console.WriteLine("Studio500.View --render-test-anim DIR [--project ...]       (0.4.13 Animations: Color Table / State Table on any element, Designer preview, run time, no writes; no PLC)");
        Console.WriteLine("Studio500.View --render-test-imgscale DIR [--project ...]    (weekend #29: motor_isa at 256 to 32 px, @2x pick, high-quality scaling; no PLC)");
        Console.WriteLine("Studio500.View --render-test-jh21 DIR [--project ...] (v3 items: F2 write, Add Command flyout, N7:250 validate and NOT IN PLC)");
        Console.WriteLine("Studio500.View --render-test-v050 DIR [--project ...]       (0.4.6 View Designer style objects: look, keypad, slider, text entry, events, animations; no PLC)");
        Console.WriteLine("Studio500.View --render-test-statepics DIR [--project ...]   (0.3.8 State Table pictures with seeded values, no PLC)");
        Console.WriteLine("Studio500.View --render-test-v0415 DIR [--project ...]       (0.4.15 ENTER PIN / CONFIRM popups from their objects, F8 float keypad; no PLC)");
        Console.WriteLine("Studio500.View --design --capture-v0415 DIR                 (0.4.15 Write whitelist, tag browser, Min role dropdown, popups in the Designer)");
        Console.WriteLine("Studio500.View --design --capture-v0416 DIR                 (0.4.16 offline Help: every topic, F1 / button context help, search, links; no PLC)");
        Console.WriteLine("Studio500.View --render-test-presets DIR [--project ...]     (0.3.9 Numeric Input keypad, .PRE writes, screen number report; no PLC)");
        Console.WriteLine("Studio500.View --render-test-missing DIR [--project ...]     (0.3.10 TAGS NOT IN PLC: outline, list, FailedDataItems; no PLC)");
        Console.WriteLine("Studio500.View --render-test-clock DIR [--project ...]       (0.3.11 HMI clock: Set date and time keypad, offset, PLC source; no PLC, no clock change)");
        Console.WriteLine("Studio500.View --render-test-systags DIR [--project ...]   (Phase 3 system tags, screen tags, project events with seeded values, no PLC)");
        Console.WriteLine("Studio500.View --render-test-bindings DIR [--project ...]   (Phase 1 bindings with seeded values and refused writes, no PLC)");
        Console.WriteLine("Studio500.View --render-test-visibility DIR [--project FILE.hmi.json|DIR]   (self test: Visible tag rendering, no PLC)");
        Console.WriteLine("Studio500.View --render-test-screens DIR [--project FILE.hmi.json|DIR]   (render every screen with seeded values, PNG + text signature, no PLC)");
        Console.WriteLine("Studio500.View --resolve | --version | --validate | --read ADDR [ADDR...]   (no GUI, exit at once)");
        Console.WriteLine("  Env: STUDIO500_HMI_PROJECT, STUDIO500_HMI_ENDPOINT. Endpoints are loopback only.");
        Console.WriteLine("  --design opens the HMI project editor. --fullscreen (the panel) cannot be combined with --design.");
    }

    /// <summary>--migrate LEGACY --out DEST.s5v: one-time import of a NAME.hmi.json + NAME/ (or its folder) into a .s5v.
    /// The legacy files are only read. An existing DEST is refused.</summary>
    static int Migrate(string src, string? dest)
    {
        if (string.IsNullOrWhiteSpace(dest)) { Console.Error.WriteLine("Studio500.View: --migrate needs --out DEST.s5v"); return 2; }
        var (path, n) = Studio500.View.Comms.ViewFile.Migrate(src, dest);
        var sha = Studio500.View.Comms.PlcProjectDb.FileSha256(path);
        Console.WriteLine($"migrated {Path.GetFullPath(src)} -> {path} ({n} entries, {new FileInfo(path).Length} bytes, sha256 {sha}). The legacy files were not changed.");
        return 0;
    }

    /// <summary>--compile PROJECT.s5v [--out DEST.s5r]: validate (refuse on errors) and write the compiled runtime.
    /// Default DEST: &lt;Machine&gt;/Runtime/NAME.s5r.</summary>
    static int Compile(string src, string? dest)
    {
        var r = Studio500.View.Comms.ViewFile.Compile(src, dest, Version);
        Console.WriteLine($"compiled {Path.GetFullPath(src)} -> {r.Path} ({r.Entries} entries, {new FileInfo(r.Path).Length} bytes)");
        Console.WriteLine($"builtUtc={r.BuiltUtc} sourceSha256={r.SourceSha256} sourcePaySha256={r.SourcePaySha256}");
        if (r.Backup is not null) Console.WriteLine("previous runtime backed up to " + r.Backup);
        if (r.Warnings.Count > 0) Console.WriteLine($"{r.Warnings.Count} warning(s) (not errors; compiled anyway)");
        return 0;
    }

    /// <summary>--restore FILE.s5r --out DEST.s5v: Runtime Restore, a compiled runtime back to an editable .s5v (lossless).</summary>
    static int Restore(string src, string? dest)
    {
        if (string.IsNullOrWhiteSpace(dest)) { Console.Error.WriteLine("Studio500.View: --restore needs --out DEST.s5v"); return 2; }
        var r = Studio500.View.Comms.ViewFile.Restore(src, dest);
        Console.WriteLine($"restored {Path.GetFullPath(src)} -> {r.Path} ({r.Entries} entries, {new FileInfo(r.Path).Length} bytes). Built {r.BuiltUtc} from {r.SourceName}.");
        Console.WriteLine(r.PayMatchesSource ? $"lossless: the restored project content matches the source .s5v exactly (sourcePaySha256 {r.SourcePaySha256})."
            : "note: the restored content does not match runtime.json sourcePaySha256 (the runtime was not built from an unchanged .s5v).");
        return 0;
    }

    /// <summary>Launcher probe. key=value lines, exit 0. Format read by Studio 500 HmiLaunch.TryReadVersion (version=).</summary>
    static int Resolve()
    {
        // The running executable; under "dotnet X.dll" (dev) report the dll instead of the dotnet host.
        var exe = Environment.ProcessPath ?? "";
        if (exe == "" || Path.GetFileNameWithoutExtension(exe).Equals("dotnet", StringComparison.OrdinalIgnoreCase))
            exe = typeof(Program).Assembly.Location;
        Console.WriteLine("hmi=" + exe);
        Console.WriteLine("version=" + Version);
        var proj = Path.GetFullPath(ProjectFolder);
        Console.WriteLine("project=" + proj);
        try
        {
            var p = Studio500.View.Comms.StationProject.Open(ProjectFolder);
            var (key, ep) = p.Station.ResolveEndpoint(EndpointKey);
            Console.WriteLine("station=" + p.Station.Station);
            Console.WriteLine($"endpoint={ep.Host}:{ep.Port}");
            Console.WriteLine("endpointKey=" + key);
        }
        catch (Exception e)
        {
            Console.WriteLine("endpoint=");
            Console.WriteLine("error=" + e.Message.Replace('\n', ' '));
        }
        return 0;
    }

    /// <summary>Read-only PCCC check: --read N7:11 B3:0/15 ... against the resolved endpoint. Same guarded client as the HMI.</summary>
    static int ReadCheck(List<string> addrs)
    {
        var p = Studio500.View.Comms.StationProject.Open(ProjectFolder);
        var (_, ep) = p.Station.ResolveEndpoint(EndpointKey);
        if (addrs.Count == 0) addrs = ["N7:0", "N7:10", "N7:11", "B3:0/0"];
        using var c = new Studio500.View.Comms.PcccClient(ep);
        int bad = 0;
        foreach (var a in addrs)
        {
            try { Console.WriteLine($"{a}={c.Read(Studio500.View.Comms.SlcAddress.Parse(a, p.Io))}"); }
            catch (Exception e) { bad++; Console.WriteLine($"{a}=ERROR {e.Message}"); }
        }
        Console.WriteLine($"read {ep.Host}:{ep.Port}: {addrs.Count - bad}/{addrs.Count} ok, {c.LastMs:F2} ms last request");
        return bad == 0 ? 0 : 1;
    }

    /// <summary>--waiting: one PCCC poll of the sequences.json addresses, then print the "Waiting on" list (no GUI).</summary>
    static int WaitingCheck()
    {
        var p = Studio500.View.Comms.StationProject.Open(ProjectFolder);
        var rt = new Runtime(p, EndpointKey);
        if (rt.Seq is null) { Console.WriteLine("no sequences.json"); return 2; }
        try
        {
            rt.Poller.Subscribe(rt.Seq.Addresses().Append(rt.Seq.PromptWord));
            rt.Poller.PollOnce();
        }
        catch (Exception e) { Console.WriteLine("comms error: " + e.Message); return 1; }
        Func<string, bool?> bit = a => rt.Value(a) as bool?;   // one good poll above; the GUI uses rt.Bit (quality-gated)
        var items = rt.Seq.WaitingOn(bit, out var h);
        var pr = rt.Seq.ActivePrompt(bit);
        Console.WriteLine($"endpoint={rt.Endpoint.Host}:{rt.Endpoint.Port} {rt.Seq.PromptWord}={rt.Value(rt.Seq.PromptWord)}");
        Console.WriteLine("header=" + h);
        if (pr is not null) Console.WriteLine($"rrPrompt={(int)pr["n"]!} plate={(string?)pr["plate"]} text={((string)pr["text"]!).Replace('\n', ' ')}");
        foreach (var i in items) Console.WriteLine($"wait: {i.Text}  [{i.Address} rung {i.Rung}]" + (i.Unclear is null ? "" : $"  UNCLEAR: {i.Unclear}"));
        rt.Dispose();
        return 0;
    }

    /// <summary>"1000x625+0+0" to (1000, 625, 0, 0). Null when malformed or too small.</summary>
    internal static (int W, int H, int X, int Y)? ParseGeometry(string s)
    {
        var m = System.Text.RegularExpressions.Regex.Match(s ?? "", @"^(\d+)x(\d+)([+-]\d+)([+-]\d+)$");
        if (!m.Success) return null;
        int w = int.Parse(m.Groups[1].Value), h = int.Parse(m.Groups[2].Value);
        if (w < 320 || h < 200) return null;
        return (w, h, int.Parse(m.Groups[3].Value), int.Parse(m.Groups[4].Value));
    }

    /// <summary>The generic sample project shipped with View (projects/Sample-Station.hmi.json).</summary>
    public const string SampleName = "Sample-Station";

    /// <summary>projects/Sample-Station.hmi.json beside the app (a published folder), else the repo copy found by walking up
    /// from the build output. Null when neither exists.</summary>
    internal static string? FindSample()
    {
        var file = SampleName + ".hmi.json";
        var c = Path.Combine(AppContext.BaseDirectory, "projects", file);
        if (File.Exists(c)) return Path.GetFullPath(c);
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        for (int i = 0; i < 8 && dir is not null; i++, dir = dir.Parent)
        {
            var p = Path.Combine(dir.FullName, "projects", file);
            if (File.Exists(p)) return Path.GetFullPath(p);
        }
        return null;
    }

    internal static string DefaultProject() =>
        FindSample() ?? Path.Combine(AppContext.BaseDirectory, "projects", SampleName + ".hmi.json");

    static int ResetRetentive()
    {
        var p = Studio500.View.Comms.StationProject.Open(ProjectFolder);
        var path = Studio500.View.Comms.RetentiveHmiTagStore.PathFor(p.Station.Station);
        if (!File.Exists(path)) { Console.WriteLine($"no retentive values for {p.Station.Station} ({path})"); return 0; }
        File.Delete(path);
        Console.WriteLine($"deleted {path}; {p.Station.Station} starts from the initial values");
        return 0;
    }

    static int Validate()
    {
        var p = Studio500.View.Comms.StationProject.Open(ProjectFolder);
        foreach (var n in p.LoadNotes) Console.WriteLine("  note: " + n);
        var errs = p.Validate();
        Console.WriteLine($"{p.Station.Station}: {p.Tags.Count} tags, {p.Screens.Count} screens/popups, {p.Alarms.Count} alarm defs, {errs.Count} errors");
        foreach (var e in errs) Console.WriteLine("  " + e);
        return errs.Count == 0 ? 0 : 1;
    }

    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>().UsePlatformDetect().WithInterFont().LogToTrace();
}
