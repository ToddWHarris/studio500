using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Text.Json;
using Studio500.Ladder;
using Studio500Emulator.MachineSim;

namespace Studio500Emulator;

/// <summary>Owns the data tables, scan engine, and loopback servers. Thread-safe.</summary>
public sealed partial class EmulatorHost : IDisposable
{
    public static string ProcessTitle => Studio500.Core.StudioProduct.Title(Studio500.Core.StudioProduct.AppEmulator) + " " + EmulatorRevision.Version + " (built " + EmulatorRevision.BuildDate + ", loopback, not a real PLC)";

    public DataTableImage Data { get; }
    public ScanEngine Engine { get; private set; }
    public LadderProgram Program { get; private set; }
    public string? LoadedProgramPath { get; private set; }
    public string? LoadedProgramSha256 { get; private set; }
    /// <summary>Emulator 1.1.6: true after Clear Processor Memory (no user program until the next load).</summary>
    public bool ProgramCleared { get; private set; }

    /// <summary>Emulator 1.1.6: the loaded program for the header, title bar and /health, e.g.
    /// "STATION-01  ·  STATION-01.s5l  ·  1763-L16BWA", or "(no program loaded)".</summary>
    public string LoadedProgramText() => EmulatorRevision.LoadedProgramText(ProgramCleared, Program.Name, LoadedProgramPath, Io.Layout.Catalog ?? Program.Processor);
    /// <summary>Download emulation (--allow-download). Null keeps v1 behaviour. See DownloadController.</summary>
    public DownloadController? Download { get; set; }
    /// <summary>Emulator 1.4.0: PCCC behavior of the 1766 model (diag reply; upload, mode and download in image mode). Null on the 1763 model.</summary>
    public Controller1400? Pccc1400 { get; set; }
    /// <summary>Serial reported in List Identity on the 1766 model. Set by <see cref="BindSerial"/>; never defaults to the bench serial.</summary>
    public uint? Serial1400 { get; set; }
    /// <summary>When set before <see cref="Start"/>, treated as <c>--serial</c> (highest priority).</summary>
    public uint? PendingSerialFlag { get; set; }
    public string SerialSource { get; private set; } = "";
    public string SerialKey { get; private set; } = "";
    public bool SerialGenerated { get; private set; }
    /// <summary>True when an image of the real bench 1400 is loaded: the engine does not overwrite the clock words S:37 to S:42 (the captured S2 holds zeros there).</summary>
    public bool Image1400Mode => Pccc1400?.ImageMode == true;
    bool FeedRtc => Io.Layout.IsUnverified1400 && !Image1400Mode;
    public object Gate { get; } = new();

    public EnipServer? Enip { get; private set; }
    public AdminServer? Admin { get; private set; }

    private CancellationTokenSource? _scanCts;
    private Task? _scanLoop;
    public int ScanPeriodMs { get; set; } = 2;
    public double LastScanMs { get; private set; }
    public DateTime StartedAt { get; private set; } = DateTime.Now;
    public bool CommsOnline => Enip?.IsListening == true;

    /// <summary>The TimeProvider that accrues TON; the Machine Sim's emulator time uses the same one (spec section 1).</summary>
    public TimeProvider Clock { get; }

    // Free-running RTC offset (admin /clock/set). Default off: Engine.RtcNow stays null and
    // TryReadRtc uses Clock.GetLocalNow() exactly as before. Stopwatch elapsed is added to the
    // start, so the clock ticks; it is not pinned. Survives /reset and ReplaceProgram. Cleared
    // only by POST /clock/clear (or a process restart).
    private DateTime? _rtcStart;
    private Stopwatch? _rtcWatch;
    /// <summary>Field wiring image and per-word I/O forces. Survives ReplaceProgram, online edits, mode changes and /reset.</summary>
    public IoImage Io { get; }
    /// <summary>Machine Sim host runtime (hook, timing, /sim endpoints).</summary>
    public SimRuntime Sim { get; }
    /// <summary>Studio 500 HMI simulation writes (whitelist plus TryWrite/TryMaskedWrite under Gate).</summary>
    public HmiSimulation Hmi { get; } = new();
    /// <summary>Folder of the loaded .SLC (or the upload folder). /sim/load accepts files under it.</summary>
    public string? ProjectFolder { get; }

    public EmulatorHost(LadderProgram program, DataTableImage? data = null, TimeProvider? clock = null, string? projectFolder = null, IoLayout? layout = null)
    {
        Program = program;
        Data = data ?? new DataTableImage();
        Clock = clock ?? TimeProvider.System;
        Io = new IoImage(layout);
        ProjectFolder = projectFolder;
        Engine = new ScanEngine(Data, Program, Clock) { Io = Io, FeedRtcStatusWords = FeedRtc };
        Sim = new SimRuntime(this, Io, projectFolder);
        SizeEmbeddedIo(Io.Layout);
        Data.ConfigureIoSlots(SlotWords(Io.Layout));
        // the suite's Studio500.Sim (compiled in via Ml1100SimLoader.cs). StubSimModelLoader stays available for tests.
        Sim.Loader = new Studio500.Sim.Ml1100Host.StudioSimModelLoader();
    }

    public static EmulatorHost FromSlc(string slcPath, TimeProvider? clock = null, IoLayout? layout = null)
    {
        var program = ProgramLoader.Load(slcPath);
        string full = Path.GetFullPath(slcPath);
        string? folder = Directory.Exists(full) ? full : Path.GetDirectoryName(full);
        var host = new EmulatorHost(program, null, clock, folder, layout);
        ProgramLoader.ImportData(program, host.Data);
        host.RememberLoadedFile(full);
        return host;
    }

    /// <summary>
    /// Emulator 1.4.0: a MicroLogix 1400 from an upload folder (the files of a read only upload of the bench 1766).
    /// The files are served over PCCC, the ladder runs when it decodes (Image1400.Decode), and download is accepted.
    /// </summary>
    public static EmulatorHost FromImage1400(string folder, TimeProvider? clock, IoLayout layout, uint? serial = null)
    {
        var image = Image1400.LoadFolder(folder);
        var empty = new LadderProgram(Image1400.ProgramName(image.Sys0), "ML1400", Array.Empty<ProgramFile>(), new Dictionary<string, DataFile>());
        var host = new EmulatorHost(empty, null, clock, Path.GetFullPath(folder), layout) { PendingSerialFlag = serial };
        host.Pccc1400 = new Controller1400(host, image);
        host.Pccc1400.LoadLadder(image);
        host.RememberLoadedFile(Path.GetFullPath(folder));
        return host;
    }

    internal void RememberLoadedFile(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return;
        LoadedProgramPath = path;
        if (File.Exists(path) && !Directory.Exists(path))
            LoadedProgramSha256 = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(path))).ToLowerInvariant();
        else
            LoadedProgramSha256 = null;
    }

    /// <summary>
    /// Register the single scan hook (spec section 1). Non-null attaches it with a cleared field image
    /// and starts it running; null detaches it (same as /sim/unload). /sim/load uses the same slot.
    /// </summary>
    public void SetScanHook(IScanHook? hook)
    {
        lock (Gate) Sim.SetHookUnderGate(hook);
    }

    /// <summary>Change the emulated catalog / expansion I/O (spec section 9). Refused while a sim is loaded.</summary>
    public void ConfigureIo(IoLayout layout)
    {
        lock (Gate)
        {
            if (Sim.State != SimState.Unloaded) throw new InvalidOperationException("unload the sim before changing the I/O configuration");
            Io.Reconfigure(layout);
            SizeEmbeddedIo(layout);
            Data.ConfigureIoSlots(SlotWords(layout));
        }
    }

    /// <summary>
    /// Grow data files I1 / O0 to the layout's embedded word count. No-op on the 1763-L16 layout (6 / 4 words, the
    /// default 12 / 8 bytes). On the 1766 model: 8 / 6 words (Ml1400Model, from RSLogix exports, UNVERIFIED).
    /// </summary>
    private void SizeEmbeddedIo(IoLayout layout)
    {
        Data.EnsureSize(1, BenchFiles.TypeI, layout.EmbeddedInputWords * 2);
        Data.EnsureSize(0, BenchFiles.TypeO, layout.EmbeddedOutputWords * 2);
    }

    private List<(int Word, int Value)> _statusSeed = new();

    /// <summary>The List Identity the 1766 model presents (captured for 1766-L32BWA, placeholder for other catalogs).</summary>
    public Ml1400Bench.Identity Identity1400 => Ml1400Bench.IdentityFor(Io.Layout.Catalog, Serial1400 ?? 0);

    /// <summary>Resolve and persist the instance serial, then refresh List Identity. Called from <see cref="Start"/> once the bind port is known.</summary>
    public void BindSerial(string? bind = null, int? port = null)
    {
        if (!Is1400Model) return;
        string b = bind ?? Enip?.BindAddress?.ToString() ?? "127.0.0.1";
        int p = port ?? Enip?.Port ?? 0;
        var r = EmulatorSerial.Resolve(LoadedProgramPath, b, p, PendingSerialFlag, Environment.ProcessId);
        Serial1400 = r.Value;
        SerialSource = r.Source;
        SerialKey = r.Key;
        SerialGenerated = r.Generated;
        EmulatorSerial.RegisterLive(r.Key, r.Value);
        RefreshListIdentity();
    }

    public void RefreshListIdentity()
    {
        if (Enip is null || !Is1400Model || Download is not null) return;
        int enipPort = Enip.Port;
        var id = Identity1400;
        Enip.ListIdentityReply = hdr => Ml1400Bench.ListIdentityReply(hdr, enipPort, id);
    }

    /// <summary>Body: {"serial":"454D3A91"}. Human edit: persists in the Studio 500 state file and, for an .SLC, in NAME.controller.json.</summary>
    public string SetSerialJson(string body)
    {
        using var doc = System.Text.Json.JsonDocument.Parse(string.IsNullOrWhiteSpace(body) ? "{}" : body);
        var r = doc.RootElement;
        string? text = r.TryGetProperty("serial", out var sp) ? sp.GetString() ?? sp.ToString() : null;
        if (!EmulatorSerial.TryParse(text, out uint serial))
            throw new InvalidDataException("{\"serial\":\"HEX\"} is required (eight hex digits).");
        lock (Gate)
        {
            string b = Enip?.BindAddress?.ToString() ?? "127.0.0.1";
            int p = Enip?.Port ?? 0;
            var got = EmulatorSerial.Set(LoadedProgramPath, b, p, serial, Environment.ProcessId);
            PendingSerialFlag = null;
            Serial1400 = got.Value;
            SerialSource = got.Source;
            SerialKey = got.Key;
            SerialGenerated = got.Generated;
            if (!string.IsNullOrEmpty(got.Key)) EmulatorSerial.RegisterLive(got.Key, got.Value);
            RefreshListIdentity();
            return System.Text.Json.JsonSerializer.Serialize(new { ok = true, serial = EmulatorSerial.Format(got.Value), source = got.Source, generated = got.Generated, editable = true });
        }
    }

    /// <summary>True when the emulated controller is the MicroLogix 1400 model (UNVERIFIED unless an image of the bench unit is loaded; see Ml1400Bench).</summary>
    public bool Is1400Model => Io.Layout.IsUnverified1400;

    /// <summary>Processor family of the loaded model, for the faceplate label and Help > Contents (Emulator 1.1.2).
    /// "MicroLogix 1400" for a 1766 layout (an UNVERIFIED model), else "MicroLogix 1100".</summary>
    public string ModelName => EmulatorRevision.ModelNameFor(Is1400Model);

    /// <summary>
    /// 1766 model only: copy S:1 and S:57-S:64 from the program's .SLC DATA S:0 (Ml1400Model.SeededStatusWords).
    /// Values are what RSLogix saved in the owner's export; their 1766 encoding is UNKNOWN. Returns the words copied.
    /// </summary>
    public List<(int Word, int Value)> SeedStatusFromSlc(SlcIoConfig slc)
    {
        var done = new List<(int, int)>();
        if (!Is1400Model) return done;
        lock (Gate)
        {
            Data.EnsureSize(2, BenchFiles.TypeS, Ml1400Model.S2Bytes);
            foreach (int w in Ml1400Model.SeededStatusWords)
            {
                if (w >= slc.StatusWords.Count || (w + 1) * 2 > Data.FileLength(2, BenchFiles.TypeS)) continue;
                ushort v = unchecked((ushort)slc.StatusWords[w]);
                if (w == 1) v = (ushort)(v & ~(1 << StatusBits.FirstScan)); // first-scan bit is the engine's
                Data.SetWord(2, BenchFiles.TypeS, w, 0, v);
                done.Add((w, slc.StatusWords[w]));
            }
            _statusSeed = done;
        }
        return done;
    }
    /// <summary>Per-slot input/output word counts for DataTableImage expansion storage (slot 0 is the I1 / O0 file).</summary>
    private static IEnumerable<(int, int, int)> SlotWords(IoLayout layout)
        => layout.Expansion.Select(m => (m.Slot, m.Inputs.Count, m.Outputs.Count));

    public void Start(IPAddress bind, int enipPort, int adminPort, bool startScanner = true)
    {
        if (!IPAddress.IsLoopback(bind))
            throw new InvalidOperationException("Refusing non-loopback bind.");
        Enip = new EnipServer(bind, enipPort, pccc =>
        {
            lock (Gate) { Engine?.RefreshRtcStatusWords(); return PcccHandler.Handle(pccc.Span, Data, (IPcccController?)Download ?? Pccc1400, Io); }
        }, Gate);
        if (Download is not null && Is1400Model)
            throw new InvalidOperationException("DownloadController is the 1763 path. The 1766 model has its own (Controller1400, image mode).");
        if (Is1400Model) Pccc1400 ??= new Controller1400(this);
        if (Download is not null) Enip.ListIdentityReply = hdr => DownloadController.ListIdentityReply(hdr, enipPort);
        // 1766 model (Emulator 1.4.0): the captured identity of the bench 1766-L32BWA A/2.00; other 1766 catalogs keep the labelled placeholder.
        StartedAt = DateTime.Now;
        Enip.Start();
        if (Is1400Model) BindSerial(bind.ToString(), Enip.Port);
        Admin = new AdminServer(bind, adminPort, this);
        Admin.Start();
        EmulatorLog.Write(ProcessTitle + " started. Program: " + (Program.Name ?? "(unnamed)"));
        if (startScanner)
        {
            _scanCts = new CancellationTokenSource();
            var token = _scanCts.Token;
            _scanLoop = Task.Run(() => ScanLoop(token), token);
        }
    }

    /// <summary>Swap in a downloaded program (called by DownloadController under Gate). Scanning stays off until Run.</summary>
    internal void ReplaceProgram(LadderProgram program)
    {
        // Field image, forces and the sim live in Io / Sim, not in the engine, so they carry over (spec section 2).
        Program = program;
        ResetOnlineEdits(); // a download replaces the processor program, so no edit zones survive it
        // Emulator 1.1.6: a new program has no file until RememberLoadedFile (a PCCC download shows its program name only).
        LoadedProgramPath = null; LoadedProgramSha256 = null; ProgramCleared = false;
        Engine = new ScanEngine(Data, program, Clock) { RunEnabled = false, Io = Io, FeedRtcStatusWords = FeedRtc };
        ApplyRtcNow();
    }

    /// <summary>
    /// Sleep the remainder of the scan period. No busy-spin (a 1 ms spin held a
    /// full core on a laptop). Timer accuracy does not depend on hitting the
    /// period exactly: ScanOnce accrues TON from TimeProvider elapsed time, and
    /// an XIO-own-DN reset scan parks its dt for the next true scan, matching
    /// the bench (T4:4 within about 0.1% of 1000/s across wraps). Default 2 ms.
    /// </summary>
    private void ScanLoop(CancellationToken token)
    {
        var clock = TimeProvider.System;
        long freq = clock.TimestampFrequency;
        while (!token.IsCancellationRequested)
        {
            long start = clock.GetTimestamp();
            try
            {
                lock (Gate)
                {
                    try { Engine.ScanOnce(); }
                    catch (Exception) { /* Keep the server up; scan errors must not kill ENIP. */ }
                    // Called in every mode, after ScanOnce or in place of it when not scanning (spec section 1).
                    Sim.AfterScanUnderGate();
                }
                Sim.Drain(); // outside Gate (spec section 7.2)
            }
            catch (Exception)
            {
                // Keep the server up; scan errors must not kill ENIP.
            }
            double periodS = Math.Max(1, ScanPeriodMs) / 1000.0;
            double elapsedS = (double)(clock.GetTimestamp() - start) / freq;
            LastScanMs = elapsedS * 1000.0;
            double remainS = periodS - elapsedS;
            if (remainS > 0)
            {
                try { Task.Delay(TimeSpan.FromSeconds(remainS), token).GetAwaiter().GetResult(); }
                catch (OperationCanceledException) { break; }
            }
        }
    }


    /// <summary>
    /// POST /clock/set. Body is {"start":"2026-03-08T01:59:50"} or year/month/day plus optional
    /// hour/minute/second/millisecond (missing time parts default to 0). Components are used as
    /// RTC wall time (YR/MON/DAY/HR/MIN/SEC), not converted from UTC. A second set replaces the
    /// start and restarts the monotonic elapsed time.
    /// </summary>
    public string SetRtcClock(string body)
    {
        var start = ParseRtcStart(body);
        lock (Gate)
        {
            _rtcStart = start;
            _rtcWatch = Stopwatch.StartNew();
            ApplyRtcNow();
            return RtcClockJsonLocked();
        }
    }

    /// <summary>POST /clock/clear. Turns the offset off so RTC reads fall back to Clock.GetLocalNow().</summary>
    public string ClearRtcClock()
    {
        lock (Gate)
        {
            _rtcStart = null;
            _rtcWatch = null;
            ApplyRtcNow();
            return RtcClockJsonLocked();
        }
    }

    /// <summary>GET /clock or /clock/status. enabled is false when no start has been set (the default).</summary>
    public string RtcClockJson()
    {
        lock (Gate) return RtcClockJsonLocked();
    }

    private void ApplyRtcNow()
    {
        if (_rtcStart is DateTime start && _rtcWatch is Stopwatch sw)
            Engine.RtcNow = () => start + sw.Elapsed;
        else
            Engine.RtcNow = null;
    }

    private string RtcClockJsonLocked()
    {
        bool enabled = _rtcStart is not null && _rtcWatch is not null;
        DateTime now = enabled ? _rtcStart!.Value + _rtcWatch!.Elapsed : Clock.GetLocalNow().DateTime;
        return JsonSerializer.Serialize(new
        {
            ok = true,
            enabled,
            start = enabled ? FmtRtc(_rtcStart!.Value) : null,
            now = FmtRtc(now),
            elapsedSeconds = enabled ? _rtcWatch!.Elapsed.TotalSeconds : 0.0,
        });
    }

    private static string FmtRtc(DateTime dt) =>
        dt.ToString("yyyy-MM-ddTHH:mm:ss.fffffff", CultureInfo.InvariantCulture);

    private static DateTime ParseRtcStart(string body)
    {
        if (string.IsNullOrWhiteSpace(body))
            throw new InvalidDataException("JSON body required: {\"start\":\"YYYY-MM-DDTHH:MM:SS\"} or year, month, day fields.");
        var req = JsonSerializer.Deserialize<RtcClockRequest>(body)
                  ?? throw new InvalidDataException("JSON body required");
        if (!string.IsNullOrWhiteSpace(req.Start))
            return ParseRtcStartString(req.Start.Trim());
        if (req.Year is int y && req.Month is int mo && req.Day is int d)
        {
            try
            {
                return new DateTime(y, mo, d, req.Hour ?? 0, req.Minute ?? 0, req.Second ?? 0, req.Millisecond ?? 0, DateTimeKind.Unspecified);
            }
            catch (ArgumentOutOfRangeException ex)
            {
                throw new InvalidDataException("start date/time is out of range: " + ex.Message);
            }
        }
        throw new InvalidDataException("Provide {\"start\":\"YYYY-MM-DDTHH:MM:SS\"} or {\"year\":n,\"month\":n,\"day\":n} with optional hour, minute, second.");
    }

    private static DateTime ParseRtcStartString(string s)
    {
        // Digits are RTC wall-clock components. A trailing Z or offset is not converted to local time.
        string trimmed = s;
        if (trimmed.EndsWith("Z", StringComparison.OrdinalIgnoreCase))
            trimmed = trimmed[..^1];
        else
        {
            // Strip a trailing +/-HH:MM or +/-HHMM offset if present after the time.
            int plus = trimmed.LastIndexOf('+');
            int minus = trimmed.LastIndexOf('-');
            int tPos = trimmed.IndexOf('T');
            if (tPos < 0) tPos = trimmed.IndexOf(' ');
            int off = -1;
            if (plus > tPos && tPos >= 0) off = plus;
            else if (minus > tPos + 2 && tPos >= 0) off = minus; // do not eat the date hyphen
            if (off > 0) trimmed = trimmed[..off];
        }
        string[] formats =
        {
            "yyyy-MM-ddTHH:mm:ss.FFFFFFF",
            "yyyy-MM-ddTHH:mm:ss",
            "yyyy-MM-ddTHH:mm",
            "yyyy-MM-dd HH:mm:ss.FFFFFFF",
            "yyyy-MM-dd HH:mm:ss",
            "yyyy-MM-dd HH:mm",
            "yyyy-MM-dd",
        };
        if (DateTime.TryParseExact(trimmed, formats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var dt))
            return DateTime.SpecifyKind(dt, DateTimeKind.Unspecified);
        throw new InvalidDataException("start is not a recognizable local timestamp: " + s);
    }

    public string HealthJson()
    {
        lock (Gate)
        {
            return JsonSerializer.Serialize(new
            {
                ok = true,
                name = ProcessTitle,
                enip = Enip is null ? null : $"{Enip.BindAddress}:{Enip.Port}",
                admin = Admin is null ? null : $"{Admin.BindAddress}:{Admin.Port}",
                scans = Engine.ScanCount,
                run = Engine.RunEnabled,
                scanPeriodMs = ScanPeriodMs,
                model = ModelInfo(),
                program = new { loaded = !ProgramCleared, text = LoadedProgramText(), name = Program.Name, file = LoadedProgramPath is null ? null : Path.GetFileName(LoadedProgramPath), path = LoadedProgramPath },
                timeBaseSeconds = BenchFiles.TimeBaseSeconds,
                timeBaseNote = "TON time base comes from the TON opcode via LadderApi.TimeBaseSeconds (0x0F=0.01 s, 0xA7=0.001 s, 0x56=1.0 s). TOF/RTO are refused.",
            });
        }
    }

    /// <summary>Emulated controller for /health (catalog, family, I/O sizes; 1766 adds the UNVERIFIED label and UNKNOWN list).</summary>
    private object ModelInfo()
    {
        var l = Io.Layout;
        return new
        {
            catalog = l.Catalog,
            family = l.Family,
            name = EmulatorRevision.ModelNameFor(l.IsUnverified1400),
            verified = l.IsUnverified1400 ? (Ml1400Bench.IsBenchCatalog(l.Catalog) ? Ml1400Model.LabelBench : Ml1400Model.Label) : "1763-L16BWA FRN 9 bench captures (see README coverage table)",
            embeddedInputWords = l.EmbeddedInputWords,
            embeddedOutputWords = l.EmbeddedOutputWords,
            maxExpansion = l.MaxExpansion,
            expansion = l.Expansion.Select(m => new { slot = m.Slot, catalog = m.Catalog, inputWords = m.Inputs.Count, outputWords = m.Outputs.Count }).ToArray(),
            identityName = l.IsUnverified1400 ? Identity1400.Name : (Download is not null ? "1763-L16BWA B/9.00" : null),
            identity = l.IsUnverified1400 ? new
            {
                vendor = Identity1400.VendorId, deviceType = Identity1400.DeviceTypeId, productCode = Identity1400.ProductCodeId,
                revision = Identity1400.RevMaj + "." + Identity1400.RevMin, status = Identity1400.StatusWord,
                serial = Identity1400.SerialNumber.ToString("X8"), source = SerialSource, generated = SerialGenerated, set = !SerialGenerated && Serial1400 is not null, editable = true, name = Identity1400.Name, verified = Identity1400.Verified, note = Identity1400.Note,
            } : null,
            image1400 = l.IsUnverified1400 ? new
            {
                loaded = Image1400Mode,
                ladderRuns = Pccc1400?.LadderRuns,
                ladderNotRunBecause = Pccc1400?.DecodeProblem,
                downloads = Pccc1400?.Downloads,
            } : null,
            functionFiles = l.IsUnverified1400 ? Ml1400Model.FunctionFiles : null,
            unknowns = l.IsUnverified1400 ? Ml1400Model.Unknowns : null,
        };
    }

    public string StateJson()
    {
        lock (Gate)
        {
            var t0 = Data.GetTimer(4, 0);
            var t1 = Data.GetTimer(4, 1);
            var c0 = Data.GetCounter(5, 0);
            return JsonSerializer.Serialize(new
            {
                ok = true,
                scans = Engine.ScanCount,
                run = Engine.RunEnabled,
                s21 = Data.GetWord(2, BenchFiles.TypeS, 1, 0),
                i0 = Data.GetWord(1, BenchFiles.TypeI, 0, 0),
                o0 = Data.GetWord(0, BenchFiles.TypeO, 0, 0),
                b3_0 = Data.GetWord(3, BenchFiles.TypeB, 0, 0),
                b3_1 = Data.GetWord(3, BenchFiles.TypeB, 1, 0),
                b10 = Data.GetWord(10, BenchFiles.TypeB, 0, 0),
                b11 = Data.GetWord(11, BenchFiles.TypeB, 0, 0),
                b12 = Data.GetWord(12, BenchFiles.TypeB, 0, 0),
                n7 = Data.GetInt(7, BenchFiles.TypeN, 0, 0),
                t4_0 = new { ctl = t0.Ctl, pre = t0.Pre, acc = t0.Acc },
                t4_1 = new { ctl = t1.Ctl, pre = t1.Pre, acc = t1.Acc },
                c5_0 = new { ctl = c0.Ctl, pre = c0.Pre, acc = c0.Acc },
                forcedI0 = Engine.ForcedI0,
                forcedIMask = Engine.ForcedIMask,
                inputForces = ForceList(Io.Layout.InputWordCount, Io.InputForceMask, Io.InputForceValue),
                outputForces = ForceList(Io.Layout.OutputWordCount, Io.OutputForceMask, Io.OutputForceValue),
                sim = SimRuntime.Name(Sim.State),
            });
        }
    }

    public string ForceInput(string body)
    {
        var req = JsonSerializer.Deserialize<ForceInputRequest>(string.IsNullOrWhiteSpace(body) ? "{}" : body)
                  ?? throw new InvalidDataException("JSON body required");
        lock (Gate)
        {
            if (req.Bit is int bit)
            {
                if (bit < 0 || bit > 15) throw new InvalidDataException("bit must be 0..15");
                bool on = ReadBool(req.Value, defaultTrue: true);
                ushort cur = Engine.ForcedI0 ?? Data.GetWord(1, BenchFiles.TypeI, 0, 0);
                if (on) cur = (ushort)(cur | (1 << bit));
                else cur = (ushort)(cur & ~(1 << bit));
                Engine.ForcedI0 = cur;
                Engine.ForcedIMask = (ushort)(Engine.ForcedIMask | (1 << bit));
            }
            else if (req.Word is int word && word == 0)
            {
                int value = ReadInt(req.Value);
                int mask = req.Mask ?? 0xFFFF;
                Engine.ForcedI0 = (ushort)value;
                Engine.ForcedIMask = (ushort)mask;
            }
            else if (req.Word is int w)
            {
                // Per-word forces (spec section 2). Discrete words only; IoImage refuses analog / reserved words.
                int value = ReadInt(req.Value);
                int mask = req.Mask ?? 0xFFFF;
                Io.SetInputForce(w, (ushort)value, (ushort)mask);
                return JsonSerializer.Serialize(new { ok = true, word = w, value = Io.InputForceValue(w), mask = Io.InputForceMask(w) });
            }
            else
            {
                throw new InvalidDataException("Provide {\"bit\": n, \"value\": true|false} or {\"word\": n, \"value\": n, \"mask\": optional}.");
            }
            return JsonSerializer.Serialize(new
            {
                ok = true,
                i0 = Engine.ForcedI0,
                mask = Engine.ForcedIMask,
            });
        }
    }

    public string ClearForce() => ClearForce("");

    /// <summary>/force/input/clear. Empty body or {} clears every input force; {"word": n, "mask": m} clears only those bits (mask default 0xFFFF).</summary>
    public string ClearForce(string body)
    {
        var (word, mask) = ReadClear(body);
        lock (Gate)
        {
            if (word is int w) Io.ClearInputForce(w, mask);
            else Io.ClearInputForces();
            return word is null ? "{\"ok\":true,\"cleared\":true}" : JsonSerializer.Serialize(new { ok = true, cleared = true, word, mask });
        }
    }

    private static (int? word, ushort mask) ReadClear(string body)
    {
        if (string.IsNullOrWhiteSpace(body)) return (null, 0xFFFF);
        var req = JsonSerializer.Deserialize<ForceInputRequest>(body) ?? new ForceInputRequest();
        if (req.Bit is int b)
        {
            if (b < 0 || b > 15) throw new InvalidDataException("bit must be 0..15");
            return (req.Word ?? 0, (ushort)(1 << b));
        }
        return (req.Word, (ushort)(req.Mask ?? 0xFFFF));
    }

    /// <summary>
    /// Output force on the terminals (IPhysicalOutputs), not on O: (1763-RM001D lines 1247-1253).
    /// Body {"word": n, "bit": b, "value": true|false} or {"word": n, "value": v, "mask": m}. Discrete words only.
    /// </summary>
    public string ForceOutput(string body)
    {
        var req = JsonSerializer.Deserialize<ForceInputRequest>(string.IsNullOrWhiteSpace(body) ? "{}" : body)
                  ?? throw new InvalidDataException("JSON body required");
        lock (Gate)
        {
            int word = req.Word ?? 0;
            if (req.Bit is int bit)
            {
                if (bit < 0 || bit > 15) throw new InvalidDataException("bit must be 0..15");
                bool on = ReadBool(req.Value, defaultTrue: true);
                ushort b = (ushort)(1 << bit);
                ushort v = Io.OutputForceValue(word);
                v = on ? (ushort)(v | b) : (ushort)(v & ~b);
                Io.SetOutputForce(word, v, (ushort)(Io.OutputForceMask(word) | b));
            }
            else if (req.Word is int)
            {
                Io.SetOutputForce(word, (ushort)ReadInt(req.Value), (ushort)(req.Mask ?? 0xFFFF));
            }
            else throw new InvalidDataException("Provide {\"word\": n, \"bit\": b, \"value\": true|false} or {\"word\": n, \"value\": n, \"mask\": optional}.");
            return JsonSerializer.Serialize(new { ok = true, word, value = Io.OutputForceValue(word), mask = Io.OutputForceMask(word) });
        }
    }

    public string ClearOutputForce() => ClearOutputForce("");

    /// <summary>/force/output/clear, same body forms as /force/input/clear.</summary>
    public string ClearOutputForce(string body)
    {
        var (word, mask) = ReadClear(body);
        lock (Gate)
        {
            if (word is int w) Io.ClearOutputForce(w, mask);
            else Io.ClearOutputForces();
            return word is null ? "{\"ok\":true,\"cleared\":true}" : JsonSerializer.Serialize(new { ok = true, cleared = true, word, mask });
        }
    }

    private static object[] ForceList(int count, Func<int, ushort> mask, Func<int, ushort> value)
    {
        var list = new List<object>();
        for (int w = 0; w < count; w++)
            if (mask(w) != 0) list.Add(new { word = w, mask = mask(w), value = value(w) });
        return list.ToArray();
    }

    public string SetRun(string body)
    {
        using var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(body) ? "{\"enabled\":true}" : body);
        bool enabled = !doc.RootElement.TryGetProperty("enabled", out var e) || e.GetBoolean();
        lock (Gate)
        {
            Engine.RunEnabled = enabled;
            return JsonSerializer.Serialize(new { ok = true, run = Engine.RunEnabled });
        }
    }

    /// <summary>
    /// Clear Processor Memory (host API; the ML1100 PCCC frame is UNKNOWN, see
    /// <see cref="ClearedProcessorMemory"/>). Requires Program or Remote Program
    /// (1763-RM001D p. 468 mode 1 or 17). Refused in Run, matching the RSLogix
    /// prompt that switches to PROG first. Applies the 4:08 PM ET cleared layout.
    /// </summary>
    public string ClearProcessorMemory()
    {
        lock (Gate)
        {
            ushort s21 = Data.GetWord(2, BenchFiles.TypeS, 1, 0);
            if (Is1400Model)
                return JsonSerializer.Serialize(new
                {
                    ok = false,
                    error = "Clear Processor Memory on the MicroLogix 1400 model is UNKNOWN (the cleared layout is a 1763 bench capture); needs a capture from a real 1400",
                    mode = ModeName(s21),
                });
            int low = s21 & 0x1F;
            bool inProgram = low == DownloadController.ProgramLow || low == 0x11; // remote or local Program
            if (!inProgram)
            {
                return JsonSerializer.Serialize(new
                {
                    ok = false,
                    error = "Clear Processor Memory requires Program mode (refuse in Run; RSLogix switches to PROG first)",
                    mode = ModeName(s21),
                });
            }
            // Build the cleared upload image first so a refusal changes nothing.
            byte[] lad2 = Studio500.Ladder.BinaryCodec.EncodeEndRung();
            ClearedProcessorMemory.ClearedImage? image = null;
            if (Download is not null)
            {
                try { image = Download.PrepareClearedImage(lad2); }
                catch (InvalidDataException ex)
                {
                    return JsonSerializer.Serialize(new { ok = false, error = ex.Message, mode = ModeName(s21) });
                }
            }
            byte[]? priorS2 = Data.TryGetFile(2, BenchFiles.TypeS, out var s2Now) ? (byte[])s2Now.Clone() : null;
            Data.ApplyCleared1100();
            if (Sim.State == MachineSim.SimState.Unloaded)
            {
                var layout = MachineSim.IoLayout.Default1100;
                Io.Reconfigure(layout);
                Data.ConfigureIoSlots(SlotWords(layout));
            }
            var program = ClearedProcessorMemory.Program();
            ReplaceProgram(program);
            ProgramCleared = true;
            Engine.ResetRuntime();
            Engine.RunEnabled = false;
            Io.ClearInputForces();
            Io.ClearOutputForces();
            if (image is not null)
            {
                Download!.ApplyClearedImage(image);
                ClearedProcessorMemory.ApplyClearedS2(Data, priorS2, image.Sys0, image.T24);
            }
            var files = Data.FileSizes()
                .Select(f => new { file = f.File, type = f.Type, bytes = f.Length })
                .OrderBy(f => f.file).ThenBy(f => f.type)
                .ToArray();
            var ladders = program.Files.Select(f => new { number = f.Number, rungs = f.Rungs.Count, hasEnd = f.HasEndRung }).ToArray();
            return JsonSerializer.Serialize(new
            {
                ok = true,
                cleared = true,
                mode = ModeName(Data.GetWord(2, BenchFiles.TypeS, 1, 0)),
                pccc = "host-api",
                dataFiles = files,
                programFiles = ladders,
                uploadImage = image is null ? null : new
                {
                    sys0Bytes = image.Sys0.Length,
                    checksum = "0x" + image.Checksum.ToString("X4"),
                    directory = image.Directory.Select(d => $"file {d.File} type 0x{d.Type:X2}").ToArray(),
                    dropped = image.Dropped.Select(d => $"file {d.File} type 0x{d.Type:X2}").ToArray(),
                },
                unknowns = ClearedProcessorMemory.Unknowns,
            });
        }
    }

    public string Reset()
    {
        lock (Gate)
        {
            // Re-apply presets and first-scan; I/O images cleared.
            var fresh = new DataTableImage();
            ProgramLoader.ImportData(Program, fresh);
            // Copy into existing Data object so PCCC handlers keep the same reference.
            CopyAll(fresh, Data);
            if (Is1400Model)
            {
                // 1766 I1 / O0 are larger than the fresh 1763 files: clear the whole embedded image, then put back the
                // S:1 / S:57-S:64 words seeded from the .SLC (Ml1400Model.SeededStatusWords).
                Data.TryWrite(1, BenchFiles.TypeI, 0, 0, new byte[Data.FileLength(1, BenchFiles.TypeI)]);
                Data.TryWrite(0, BenchFiles.TypeO, 0, 0, new byte[Data.FileLength(0, BenchFiles.TypeO)]);
                foreach (var (w, v) in _statusSeed)
                {
                    ushort u = unchecked((ushort)v);
                    if (w == 1) u = (ushort)(u & ~(1 << StatusBits.FirstScan));
                    Data.SetWord(2, BenchFiles.TypeS, w, 0, u);
                }
            }
            Data.ClearIoSlots(); // expansion I/O words cleared like the I1 / O0 files
            Engine.ResetRuntime();
            // Forces are cleared as before. The field image and the sim survive /reset (spec section 2).
            Io.ClearInputForces();
            Io.ClearOutputForces();
            Engine.RunEnabled = true;
            return "{\"ok\":true,\"reset\":true}";
        }
    }

    public string ScanNow()
    {
        lock (Gate)
        {
            Engine.ScanOnce();
            // Spec section 1: /scan runs ScanOnce plus the hook once. A paused sim stays frozen.
            Sim.AfterScanUnderGate();
            return JsonSerializer.Serialize(new { ok = true, scans = Engine.ScanCount });
        }
    }

    private static void CopyAll(DataTableImage src, DataTableImage dst)
    {
        dst.CopyTimerOpcodeCtlFrom(src);
        foreach (var (file, type, size) in src.FileSizes())
        {
            dst.EnsureSize(file, type, size);
            var buf = new byte[size];
            if (src.TryRead(file, type, 0, 0, size, buf))
                dst.TryWrite(file, type, 0, 0, buf);
        }
    }

    private static bool ReadBool(JsonElement? value, bool defaultTrue)
    {
        if (value is null) return defaultTrue;
        var v = value.Value;
        return v.ValueKind switch
        {
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            JsonValueKind.Number => v.GetInt32() != 0,
            JsonValueKind.String => v.GetString() is "1" or "true" or "True",
            _ => defaultTrue,
        };
    }

    private static int ReadInt(JsonElement? value)
    {
        if (value is null) throw new InvalidDataException("value is required");
        var v = value.Value;
        if (v.ValueKind == JsonValueKind.Number) return v.GetInt32();
        if (v.ValueKind == JsonValueKind.String && int.TryParse(v.GetString(), out int n)) return n;
        throw new InvalidDataException("value must be an integer");
    }


    /// <summary>Faceplate mode selector. Sets S2:1 (and S2:6 for Fault) locally. Not a new PCCC command.
    /// Test is an alias of TestContinuous (S:1 low bits 7). TestSingleScan is S:1 low bits 8.
    /// Names: 1763-RM001D / 1766-RM001J S:1 tables; RSLogix help 199473 / 199499.</summary>
    public enum FaceplateMode { Program, RemoteProgram, Run, RemoteRun, Test, TestContinuous = Test, TestSingleScan, Fault }

    public void SetProcessorMode(FaceplateMode mode)
    {
        lock (Gate)
        {
            ushort cur = Data.GetWord(2, BenchFiles.TypeS, 1, 0);
            ushort keep = (ushort)(cur & ~0x1F & ~0x2000);
            ushort s21 = mode switch
            {
                FaceplateMode.Program => (ushort)(keep | 0x11),       // 1763-RM001D local Program
                FaceplateMode.RemoteProgram => (ushort)(keep | 0x21), // bench-style 0x0021
                FaceplateMode.Run => (ushort)(keep | 0x1E),           // 1763-RM001D local Run
                FaceplateMode.RemoteRun => (ushort)(keep | 0x26),     // bench-style 0x0026
                FaceplateMode.Test => (ushort)(keep | 0x27),          // Remote Test Continuous (S:1 = 7)
                FaceplateMode.TestSingleScan => (ushort)(keep | 0x28), // Remote Test Single Scan (S:1 = 8)
                FaceplateMode.Fault => (ushort)(cur | 0x2000),        // major fault bit S:1/13; keep current mode
                _ => cur
            };
            Data.SetWord(2, BenchFiles.TypeS, 1, 0, s21);
            if (mode == FaceplateMode.Fault)
            {
                // 0x0012 is the ladder-program-error code already used by DownloadController. Local only.
                Data.SetWord(2, BenchFiles.TypeS, 6, 0, 0x0012);
                Engine.RunEnabled = false;
            }
            else
            {
                Data.SetWord(2, BenchFiles.TypeS, 6, 0, 0);
                int low = s21 & 0x1F;
                Engine.RunEnabled = ProcessorModes.ContinuousScan(low);
            }
            Engine.Debug.OnProcessorModeChanged();
            EmulatorLog.Write("Mode -> " + ModeName(s21) + " (S:1=0x" + s21.ToString("X4") + ", S:6=0x" + Data.GetWord(2, BenchFiles.TypeS, 6, 0).ToString("X4") + ")");
        }
    }

    public void SetCommsOnline(bool on)
    {
        if (Enip is null) return;
        if (on) Enip.StartListening();
        else Enip.StopListening();
    }

    public static string ModeName(ushort s21)
    {
        int low = s21 & 0x1F;
        string name = Studio500.Ladder.StatusFile.Modes.TryGetValue(low, out var m) ? m : ("mode " + low);
        if ((s21 & 0x2000) != 0) name += " + Major Fault";
        return name;
    }

    public EmulatorSnapshot TakeSnapshot()
    {
        lock (Gate)
        {
            ushort s21 = Data.GetWord(2, BenchFiles.TypeS, 1, 0);
            ushort s6 = Data.GetWord(2, BenchFiles.TypeS, 6, 0);
            ushort i0 = Data.GetWord(1, BenchFiles.TypeI, 0, 0);
            ushort o0 = Data.GetWord(0, BenchFiles.TypeO, 0, 0);
            return new EmulatorSnapshot
            {
                Mode = ModeName(s21),
                S21 = s21,
                FaultCode = s6,
                MajorFault = (s21 & 0x2000) != 0 || s6 != 0,
                ProgramName = Program.Name ?? "(unnamed)",
                LoadedProgram = LoadedProgramText(),
                Processor = string.IsNullOrWhiteSpace(Program.Processor) ? "MicroLogix 1100" : Program.Processor,
                Endpoint = Enip is null ? "" : Enip.BindAddress + ":" + Enip.Port,
                CommsOnline = Enip?.IsListening == true,
                LastClient = Enip?.LastClient,
                LastCommsUtc = Enip?.LastClientUtc,
                Packets = Enip?.Packets ?? 0,
                ScanPeriodMs = ScanPeriodMs,
                LastScanMs = LastScanMs,
                ScanCount = Engine.ScanCount,
                RunEnabled = Engine.RunEnabled,
                Inputs = i0,
                Outputs = o0,
                ForcesOn = Io.AnyInputForce || Io.AnyOutputForce,
                ForcesMask = Engine.ForcedIMask,
                Uptime = DateTime.Now - StartedAt,
                LastWrite = EmulatorLog.LastWrite,
                LastWriteAt = EmulatorLog.LastWriteAt,
                Admin = Admin is null ? "" : "http://" + Admin.BindAddress + ":" + Admin.Port + "/",
                Serial = Is1400Model && Serial1400 is uint ser ? EmulatorSerial.Format(ser) : "",
                SerialSource = Is1400Model ? SerialSource : "",
                SerialGenerated = Is1400Model && SerialGenerated,
            };
        }
    }

    /// <summary>
    /// Admin-API mode change. Accepts an S:1 code, a StatusFile / RSLogix help name, or a FaceplateMode name.
    /// Not a DF1 command (0F 80 stays on the PCCC path).
    /// </summary>
    public string SetModeJson(string body)
    {
        lock (Gate)
        {
            if (!TryParseModeBody(body, out var face, out string? err))
                return JsonSerializer.Serialize(new { ok = false, error = err });
            SetProcessorMode(face);
            ushort s21 = Data.GetWord(2, BenchFiles.TypeS, 1, 0);
            return JsonSerializer.Serialize(new
            {
                ok = true,
                mode = ModeName(s21),
                s21,
                run = Engine.RunEnabled,
                menu = ModeMenuNames(s21 & 0x1F),
            });
        }
    }

    static bool TryParseModeBody(string body, out FaceplateMode mode, out string? error)
    {
        mode = FaceplateMode.RemoteProgram;
        error = null;
        using var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(body) ? "{}" : body);
        var root = doc.RootElement;
        if (root.TryGetProperty("code", out var c) && c.ValueKind == JsonValueKind.Number)
            return TryModeFromCode(c.GetInt32(), out mode, out error);
        if (root.TryGetProperty("mode", out var m) || root.TryGetProperty("faceplate", out m))
        {
            string s = m.GetString() ?? "";
            if (int.TryParse(s, out int n))
                return TryModeFromCode(n, out mode, out error);
            if (Enum.TryParse(s, ignoreCase: true, out FaceplateMode f) && f != FaceplateMode.TestContinuous)
            {
                mode = f;
                return true;
            }
            if (Enum.TryParse(s.Replace(" ", ""), ignoreCase: true, out f))
            {
                mode = f;
                return true;
            }
            return TryModeFromName(s, out mode, out error);
        }
        error = "body needs mode (name) or code (S:1 low bits)";
        return false;
    }

    static bool TryModeFromCode(int low, out FaceplateMode mode, out string? error)
    {
        error = null;
        mode = low switch
        {
            0x11 => FaceplateMode.Program,
            0x01 => FaceplateMode.RemoteProgram,
            0x1E => FaceplateMode.Run,
            0x06 => FaceplateMode.RemoteRun,
            0x07 => FaceplateMode.TestContinuous,
            0x08 => FaceplateMode.TestSingleScan,
            _ => FaceplateMode.RemoteProgram,
        };
        if (low is 0x11 or 0x01 or 0x1E or 0x06 or 0x07 or 0x08) return true;
        error = "unsupported S:1 mode code " + low;
        return false;
    }

    static bool TryModeFromName(string s, out FaceplateMode mode, out string? error)
    {
        error = null;
        mode = FaceplateMode.RemoteProgram;
        s = s.Trim();
        // RSLogix help 199473 / 199499 processor-mode list; help 215781 "Test Single Scan" / "Test Continuous";
        // Comms > Mode menu text (RsLogixMenus.ModeChanges): "Test Continuous", "Test Single ...".
        string k = s.Replace(" ", "").Replace("-", "").Replace(".", "").ToLowerInvariant();
        if (k is "program") { mode = FaceplateMode.Program; return true; }
        if (k is "remoteprogram" or "remoteprogrammode") { mode = FaceplateMode.RemoteProgram; return true; }
        if (k is "run") { mode = FaceplateMode.Run; return true; }
        if (k is "remoterun") { mode = FaceplateMode.RemoteRun; return true; }
        if (k is "test" or "testcontinuous" or "remotetestcontinuous" or "remotetest" or "testcontscan" or "testcontinuousscan")
        { mode = FaceplateMode.TestContinuous; return true; }
        if (k is "testsinglescan" or "remotetestsinglescan" or "testsingle" or "testsinglescanmode")
        { mode = FaceplateMode.TestSingleScan; return true; }
        if (k is "fault") { mode = FaceplateMode.Fault; return true; }
        error = "unknown mode name '" + s + "'";
        return false;
    }

    /// <summary>RSLogix wording for the mode: S2 dialog / help 199473 list when present, else 1763-RM001D name.</summary>
    public static object ModeMenuNames(int low) => new
    {
        s2Dialog = StatusFile.S2DialogModeName(low),
        s1Table = ProcessorModes.Name(low),
        // Quoted from RSLogix 500 help 215781 and the Comms > Mode menu (help 199384 "Remote Test. Changes the processor mode to Test Continuous.").
        commsMode = low == 7 ? "Test Continuous" : low == 8 ? "Test Single Scan" : ProcessorModes.Name(low),
    };

    static readonly JsonSerializerOptions DebugJsonOpts = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    public string DebugStateJson()
    {
        lock (Gate)
        {
            var d = Engine.Debug;
            ushort s21 = Data.GetWord(2, BenchFiles.TypeS, 1, 0);
            return JsonSerializer.Serialize(new
            {
                ok = true,
                studioAddition = true,
                note = "Pause, step-rung, step-scan, run-to-end-of-file, breakpoints, and per-instruction true/false are Studio 500 additions, not MicroLogix or RSLogix 500 behavior (help 215781: 'Test Single Step: Does not apply to MicroLogix controllers'). Remote Test Continuous and Remote Test Single Scan are processor modes.",
                paused = d.Paused,
                midScan = d.MidScan,
                freezeTimersWhenPaused = d.FreezeTimersWhenPaused,
                position = d.Position,
                lastStopReason = d.LastStopReason,
                lastRung = d.LastRung,
                breakpoints = d.Breakpoints,
                scanCount = Engine.ScanCount,
                mode = ModeName(s21),
                s21,
                runEnabled = Engine.RunEnabled,
            }, DebugJsonOpts);
        }
    }

    public string DebugPause() { lock (Gate) { Engine.Debug.Pause(); return DebugStateJsonUnlocked(); } }
    public string DebugResume() { lock (Gate) { Engine.Debug.Resume(); return DebugStateJsonUnlocked(); } }
    public string DebugStepRung()
    {
        lock (Gate)
        {
            Engine.Debug.RequestStepRung();
            Engine.ScanOnce();
            return DebugStateJsonUnlocked();
        }
    }
    public string DebugStepScan()
    {
        lock (Gate)
        {
            Engine.Debug.RequestStepScan();
            Engine.ScanOnce();
            return DebugStateJsonUnlocked();
        }
    }
    public string DebugRunToEndOfFile(string body)
    {
        lock (Gate)
        {
            int file = 2;
            if (!string.IsNullOrWhiteSpace(body))
            {
                using var doc = JsonDocument.Parse(body);
                if (doc.RootElement.TryGetProperty("file", out var f))
                    file = f.GetInt32();
            }
            else if (Engine.Debug.Position.File != 0)
                file = Engine.Debug.Position.File;
            Engine.Debug.RequestRunToEndOfFile(file);
            Engine.ScanOnce();
            return DebugStateJsonUnlocked();
        }
    }

    /// <summary>
    /// Trigger one Test Single Scan cycle (RSLogix help 215781 "Go Single Scan": "Start a single scan of the ladder program.").
    /// How RSLogix sends this over DF1 is UNKNOWN; this is the admin-API trigger only. Requires S:1 mode 8.
    /// Timer increment of "a minimum of 10 milliseconds each single scan" is documented for SLC (1747-UM011G p. 129),
    /// not for MicroLogix; this path uses the ordinary ScanEngine dt (elapsed, cap 0.25 s, freeze flag honored).
    /// </summary>
    public string DebugGoSingleScan()
    {
        lock (Gate)
        {
            int low = Data.GetWord(2, BenchFiles.TypeS, 1, 0) & 0x1F;
            if (low != ProcessorModes.RemoteTestSingleScan)
                return JsonSerializer.Serialize(new
                {
                    ok = false,
                    error = "Go Single Scan requires Remote Test Single Scan (S:1 low bits 8). Current mode is " + ModeName(Data.GetWord(2, BenchFiles.TypeS, 1, 0)),
                });
            if (Engine.Debug.MidScan)
                return JsonSerializer.Serialize(new
                {
                    ok = false,
                    error = "Go Single Scan refused while a Studio 500 mid-scan pause is active; resume or step out first",
                });
            Engine.Debug.RequestGoSingleScan();
            Engine.ScanOnce();
            return DebugStateJsonUnlocked();
        }
    }

    public string DebugTimerFreeze(string body)
    {
        lock (Gate)
        {
            bool freeze = true;
            if (!string.IsNullOrWhiteSpace(body))
            {
                using var doc = JsonDocument.Parse(body);
                if (doc.RootElement.TryGetProperty("freeze", out var f))
                    freeze = f.ValueKind switch
                    {
                        JsonValueKind.True => true,
                        JsonValueKind.False => false,
                        JsonValueKind.Number => f.GetInt32() != 0,
                        _ => true,
                    };
            }
            Engine.Debug.SetFreezeTimers(freeze);
            return DebugStateJsonUnlocked();
        }
    }

    public string DebugBreakpointsJson()
    {
        lock (Gate) return DebugBreakpointsJsonUnlocked();
    }

    public string DebugBreakpointsPost(string body)
    {
        lock (Gate)
        {
            using var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(body) ? "{}" : body);
            var root = doc.RootElement;
            bool hasList = root.TryGetProperty("breakpoints", out var listEl) && listEl.ValueKind == JsonValueKind.Array;
            string action = root.TryGetProperty("action", out var a) ? (a.GetString() ?? (hasList ? "set" : "add")) : (hasList ? "set" : "add");
            if (action == "clear")
            {
                Engine.Debug.ClearBreakpoints();
                return DebugBreakpointsJsonUnlocked();
            }
            if (action == "set")
            {
                if (!hasList)
                    return JsonSerializer.Serialize(new { ok = false, error = "set needs breakpoints []" });
                Engine.Debug.ClearBreakpoints();
                string? err = AddBreakpointsFromList(listEl);
                if (err is not null)
                {
                    Engine.Debug.ClearBreakpoints();
                    return JsonSerializer.Serialize(new { ok = false, error = err });
                }
                return DebugBreakpointsJsonUnlocked();
            }
            if (action == "remove")
            {
                if (!root.TryGetProperty("id", out var idEl))
                    return JsonSerializer.Serialize(new { ok = false, error = "remove needs id" });
                if (!Engine.Debug.RemoveBreakpoint(idEl.GetInt32()))
                    return JsonSerializer.Serialize(new { ok = false, error = "no breakpoint " + idEl.GetInt32() });
                return DebugBreakpointsJsonUnlocked();
            }
            string kind = root.TryGetProperty("kind", out var k) ? (k.GetString() ?? "rung") : "rung";
            if (kind == "rung")
            {
                if (!root.TryGetProperty("file", out var f) || !root.TryGetProperty("rung", out var r))
                    return JsonSerializer.Serialize(new { ok = false, error = "rung breakpoint needs file and rung" });
                var bp = Engine.Debug.AddRungBreakpoint(f.GetInt32(), r.GetInt32());
                return JsonSerializer.Serialize(new { ok = true, breakpoint = bp, breakpoints = Engine.Debug.Breakpoints }, DebugJsonOpts);
            }
            if (kind == "data")
            {
                string? addr = root.TryGetProperty("address", out var ad) ? ad.GetString() : null;
                if (string.IsNullOrWhiteSpace(addr))
                    return JsonSerializer.Serialize(new { ok = false, error = "data breakpoint needs address" });
                var cond = DebugBpCondition.Any;
                if (root.TryGetProperty("condition", out var ce) && ce.GetString() is string cs
                    && !Enum.TryParse(cs, ignoreCase: true, out cond))
                    return JsonSerializer.Serialize(new { ok = false, error = "unknown condition '" + cs + "'" });
                int? value = null;
                if (root.TryGetProperty("value", out var ve) && ve.ValueKind == JsonValueKind.Number)
                    value = ve.GetInt32();
                if (cond is DebugBpCondition.Eq or DebugBpCondition.Ne or DebugBpCondition.Gt or DebugBpCondition.Lt && value is null)
                    return JsonSerializer.Serialize(new { ok = false, error = "condition " + cond + " needs value" });
                int current;
                try { current = Engine.ReadDebugAddress(addr); }
                catch (Exception ex) { return JsonSerializer.Serialize(new { ok = false, error = ex.Message }); }
                var bp = Engine.Debug.AddDataBreakpoint(addr, cond, value, current);
                return JsonSerializer.Serialize(new { ok = true, breakpoint = bp, current, breakpoints = Engine.Debug.Breakpoints }, DebugJsonOpts);
            }
            return JsonSerializer.Serialize(new { ok = false, error = "kind must be rung or data" });
        }
    }


    public const int RunToBreakpointMaxScans = 10000;

    /// <summary>
    /// Studio 500 addition: resume and scan until a breakpoint is hit, the processor stops scanning, or a scan cap is reached.
    /// Refused when no breakpoints are set. When the scan loop is running, Resume is enough and this still
    /// ScanOnce-loops while Gate is held (the loop waits), so tests with startScanner false work the same.
    /// </summary>
    public string DebugRunToBreakpoint(string body)
    {
        lock (Gate)
        {
            if (Engine.Debug.Breakpoints.Count == 0)
                return JsonSerializer.Serialize(new { ok = false, error = "run-to-breakpoint needs at least one breakpoint" });
            int cap = RunToBreakpointMaxScans;
            if (!string.IsNullOrWhiteSpace(body))
            {
                using var doc = JsonDocument.Parse(body);
                if (doc.RootElement.TryGetProperty("scans", out var s) && s.ValueKind == JsonValueKind.Number)
                    cap = s.GetInt32();
            }
            if (cap < 1 || cap > RunToBreakpointMaxScans)
                return JsonSerializer.Serialize(new { ok = false, error = "scans must be 1.." + RunToBreakpointMaxScans });
            Engine.Debug.Resume();
            for (int i = 0; i < cap && !Engine.Debug.Paused; i++)
            {
                long before = Engine.ScanCount;
                Engine.ScanOnce();
                if (Engine.Debug.Paused) break;
                if (!Engine.Debug.MidScan && Engine.ScanCount == before) break;
            }
            return DebugStateJsonUnlocked();
        }
    }

    public string HmiWhitelistJson()
    {
        lock (Gate) return HmiWhitelistJsonUnlocked();
    }

    string HmiWhitelistJsonUnlocked() => JsonSerializer.Serialize(new
    {
        ok = true,
        studioAddition = true,
        note = HmiSimulation.Note,
        source = Hmi.Source,
        whitelist = Hmi.Allow.Select(a => a.Text).ToArray(),
    }, DebugJsonOpts);

    public string HmiWhitelistPost(string body)
    {
        lock (Gate)
        {
            using var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(body) ? "{}" : body);
            var root = doc.RootElement;
            string action = root.TryGetProperty("action", out var a) ? (a.GetString() ?? "replace") : "replace";
            if (action == "clear")
            {
                Hmi.Clear();
                return HmiWhitelistJsonUnlocked();
            }
            var addrs = new List<string>();
            if (root.TryGetProperty("whitelist", out var w) && w.ValueKind == JsonValueKind.Array)
            {
                foreach (var e in w.EnumerateArray())
                    addrs.Add(e.GetString() ?? throw new InvalidDataException("whitelist entries must be address strings"));
            }
            else if (root.TryGetProperty("addresses", out var ad) && ad.ValueKind == JsonValueKind.Array)
            {
                foreach (var e in ad.EnumerateArray())
                    addrs.Add(e.GetString() ?? throw new InvalidDataException("addresses entries must be address strings"));
            }
            else
                return JsonSerializer.Serialize(new { ok = false, error = "body needs whitelist (or addresses) array, or action clear" });
            if (action == "add") Hmi.Add(addrs, "session");
            else Hmi.Replace(addrs, "session");
            return HmiWhitelistJsonUnlocked();
        }
    }

    /// <summary>
    /// POST /data/read {"addresses":["B3:0/2","N7:11"]}: read-only data table values for read-only panel indicators.
    /// A bit address returns 0 or 1, a word address its signed value. Nothing is written. An address that does not
    /// parse or is not in the data table gets ok:false and its own error; the others are still read.
    /// </summary>
    public string DataReadJson(string body)
    {
        var list = new List<string>();
        try
        {
            using var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(body) ? "{}" : body);
            if (doc.RootElement.ValueKind == JsonValueKind.Object && doc.RootElement.TryGetProperty("addresses", out var arr) && arr.ValueKind == JsonValueKind.Array)
                foreach (var e in arr.EnumerateArray())
                    if (e.ValueKind == JsonValueKind.String && e.GetString() is { Length: > 0 } a) list.Add(a);
        }
        catch (JsonException) { return JsonSerializer.Serialize(new { ok = false, error = "body must be JSON with addresses []" }); }
        if (list.Count == 0) return JsonSerializer.Serialize(new { ok = false, error = "addresses [] is empty" });
        if (list.Count > 256) return JsonSerializer.Serialize(new { ok = false, error = "at most 256 addresses per read" });
        var values = new List<object>();
        lock (Gate)
        {
            foreach (var a in list)
            {
                try { values.Add(new { address = a, ok = true, value = Engine.ReadDebugAddress(a) }); }
                catch (Exception ex) { values.Add(new { address = a, ok = false, error = ex.Message }); }
            }
        }
        return JsonSerializer.Serialize(new { ok = true, readOnly = true, values }, DebugJsonOpts);
    }

    public string HmiWrite(string body)
    {
        lock (Gate)
        {
            using var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(body) ? "{}" : body);
            var root = doc.RootElement;
            var items = new List<(string Address, JsonElement Value)>();
            if (root.TryGetProperty("writes", out var arr) && arr.ValueKind == JsonValueKind.Array)
            {
                foreach (var e in arr.EnumerateArray())
                {
                    string? addr = e.TryGetProperty("address", out var a) ? a.GetString() : null;
                    if (string.IsNullOrWhiteSpace(addr) || !e.TryGetProperty("value", out var v))
                        return JsonSerializer.Serialize(new { ok = false, error = "each write needs address and value" });
                    items.Add((addr, v));
                }
            }
            else
            {
                string? addr = root.TryGetProperty("address", out var a) ? a.GetString() : null;
                if (string.IsNullOrWhiteSpace(addr) || !root.TryGetProperty("value", out var v))
                    return JsonSerializer.Serialize(new { ok = false, error = "body needs address and value, or writes []" });
                items.Add((addr, v));
            }
            if (items.Count == 0)
                return JsonSerializer.Serialize(new { ok = false, error = "no writes" });
            foreach (var (addr, _) in items)
            {
                if (!Hmi.IsAllowed(addr, out _))
                    return JsonSerializer.Serialize(new { ok = false, error = addr + " is not on the HMI simulation whitelist", studioAddition = true, whitelist = Hmi.Allow.Select(x => x.Text).ToArray() });
            }
            var written = new List<object>();
            foreach (var (addr, val) in items)
            {
                var w = Hmi.ApplyWrite(Data, addr, val);
                written.Add(new { address = w.Address, value = w.Value, bit = w.Bit });
            }
            return JsonSerializer.Serialize(new { ok = true, studioAddition = true, note = HmiSimulation.Note, written }, DebugJsonOpts);
        }
    }

    string DebugStateJsonUnlocked()
    {
        // Caller holds Gate. Rebuild via the public method would deadlock on the same lock? lock is reentrant in C# (Monitor). Fine.
        // Still, avoid leaving the lock: just call DebugStateJson which re-enters. OK for this codebase.
        // To keep it simple, call the locked method: reentrant.
        return DebugStateJson();
    }


    string? AddBreakpointsFromList(JsonElement list)
    {
        foreach (var e in list.EnumerateArray())
        {
            if (e.ValueKind != JsonValueKind.Object)
                return "each breakpoint must be an object";
            if (e.TryGetProperty("file", out var f) && e.TryGetProperty("rung", out var r))
            {
                Engine.Debug.AddRungBreakpoint(f.GetInt32(), r.GetInt32());
                continue;
            }
            if (e.TryGetProperty("address", out var ad) && ad.GetString() is string addr && addr.Length > 0)
            {
                var cond = DebugBpCondition.Any;
                if (e.TryGetProperty("condition", out var ce) && ce.GetString() is string cs
                    && !Enum.TryParse(cs, ignoreCase: true, out cond))
                    return "unknown condition '" + cs + "'";
                int? value = null;
                if (e.TryGetProperty("value", out var ve) && ve.ValueKind == JsonValueKind.Number)
                    value = ve.GetInt32();
                int current;
                try { current = Engine.ReadDebugAddress(addr); }
                catch (Exception ex) { return ex.Message; }
                Engine.Debug.AddDataBreakpoint(addr, cond, value, current);
                continue;
            }
            return "each breakpoint needs file and rung, or address";
        }
        return null;
    }

    string DebugBreakpointsJsonUnlocked() => JsonSerializer.Serialize(new { ok = true, studioAddition = true, breakpoints = Engine.Debug.Breakpoints }, DebugJsonOpts);

    /// <summary>
    /// Load an RSLogix .SLC into this running instance (loopback admin only). Uses the same
    /// ModelLoader path as --slc at start. This is not the 1763 PCCC download, and it does not
    /// enable --allow-download on a 1766 model. The family (1100 vs 1400) must already match.
    /// A loaded Machine Sim is unloaded if the I/O layout has to change.
    /// </summary>
    public string LoadProgramJson(string body)
    {
        if (string.IsNullOrWhiteSpace(body))
            return System.Text.Json.JsonSerializer.Serialize(new { ok = false, error = "JSON body required" });
        string? path = null, catalog = null, ioConfigPath = null, ioConfigJson = null;
        using (var doc = System.Text.Json.JsonDocument.Parse(body))
        {
            var root = doc.RootElement;
            if (root.TryGetProperty("path", out var p)) path = p.GetString();
            if (root.TryGetProperty("catalog", out var c)) catalog = c.GetString();
            if (root.TryGetProperty("ioConfig", out var io) && io.ValueKind == System.Text.Json.JsonValueKind.String)
            {
                var s = io.GetString();
                if (!string.IsNullOrWhiteSpace(s) && (s.Contains('{', StringComparison.Ordinal) || s.TrimStart().StartsWith("{", StringComparison.Ordinal)))
                    ioConfigJson = s;
                else ioConfigPath = s;
            }
        }
        if (string.IsNullOrWhiteSpace(path))
            return System.Text.Json.JsonSerializer.Serialize(new { ok = false, error = "path is required" });
        try { path = Path.GetFullPath(path); }
        catch (Exception ex) { return System.Text.Json.JsonSerializer.Serialize(new { ok = false, error = ex.Message }); }
        if (!File.Exists(path))
            return System.Text.Json.JsonSerializer.Serialize(new { ok = false, error = "program file not found" });
        if (!string.IsNullOrWhiteSpace(ioConfigPath))
        {
            try { ioConfigPath = Path.GetFullPath(ioConfigPath); }
            catch (Exception ex) { return System.Text.Json.JsonSerializer.Serialize(new { ok = false, error = ex.Message }); }
            if (!File.Exists(ioConfigPath))
                return System.Text.Json.JsonSerializer.Serialize(new { ok = false, error = "io-config file not found" });
            ioConfigJson = File.ReadAllText(ioConfigPath);
        }
        if (string.IsNullOrWhiteSpace(catalog) && Is1400Model)
            catalog = Io.Layout.Catalog;
        ModelLoader.Result loaded;
        try { loaded = ModelLoader.Load(path, catalog, ioConfigJson); }
        catch (Exception ex)
        {
            return System.Text.Json.JsonSerializer.Serialize(new { ok = false, error = ex.Message });
        }
        try
        {
            if (loaded.Host.Is1400Model != Is1400Model)
            {
                return System.Text.Json.JsonSerializer.Serialize(new
                {
                    ok = false,
                    error = "the running emulator model is " + (Is1400Model ? "1766" : "1763")
                        + " and the program needs " + (loaded.Host.Is1400Model ? "1766" : "1763")
                        + ". Start the matching emulator, then load the program."
                });
            }
            lock (Gate)
            {
                bool layoutChanged = !string.Equals(Io.Layout.Catalog, loaded.Host.Io.Layout.Catalog, StringComparison.OrdinalIgnoreCase)
                    || Io.Layout.Expansion.Count != loaded.Host.Io.Layout.Expansion.Count;
                if (layoutChanged && Sim.State != Studio500Emulator.MachineSim.SimState.Unloaded)
                    Sim.Unload();
                if (layoutChanged)
                {
                    Io.Reconfigure(loaded.Host.Io.Layout);
                    SizeEmbeddedIo(Io.Layout);
                }
                Data.ReplaceAllFrom(loaded.Host.Data);
                ReplaceProgram(loaded.Host.Program);
                if (loaded.SeededStatus.Count > 0)
                    _statusSeed = loaded.SeededStatus.ToList();
                RememberLoadedFile(path);
            }
            return ProgramJson(ok: true);
        }
        finally
        {
            loaded.Host.Dispose();
        }
    }

    public string ProgramJson(bool ok = true)
    {
        lock (Gate)
        {
            int files = Program.Files.Count;
            int rungs = Program.Files.Sum(f => f.Rungs.Count);
            return System.Text.Json.JsonSerializer.Serialize(new
            {
                ok,
                path = LoadedProgramPath,
                sha256 = LoadedProgramSha256,
                name = Program.Name,
                processor = Program.Processor,
                catalog = Io.Layout.Catalog,
                family = Io.Layout.Family,
                files,
                rungs,
                model1400 = Is1400Model,
            });
        }
    }

    public void Dispose()
    {
        if (!string.IsNullOrEmpty(SerialKey)) EmulatorSerial.UnregisterLive(SerialKey);
        try { _scanCts?.Cancel(); } catch { /* ignore */ }
        try { _scanLoop?.Wait(1000); } catch { /* ignore */ }
        Admin?.Dispose();
        Enip?.Dispose();
        _scanCts?.Dispose();
    }
}
