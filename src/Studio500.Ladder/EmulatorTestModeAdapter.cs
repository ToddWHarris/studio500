// Copyright (c) Bartlow Enterprises. All rights reserved.
// Adapter for the emulator test-mode, step-through, and HMI simulation admin API.
// Wired to docs/machine-sim-host-api-notes.md section 14 only.
// Never invents paths. Never binds anything but 127.0.0.1. Never uses ports 44819 or 17632.
//
// Documented paths and bodies:
//   POST /mode  {"mode":"<name>"} or {"code":<S:1 low bits>}
//     Test Continuous, Test Single Scan, Remote Run, Remote Program (Logic's Run / Program
//     menus are the Remote modes, the same as PCCC operands 0x06 / 0x01). Bare "Run" /
//     "Program" would set the local keyswitch modes 30 / 17 and are not used here.
//   POST /debug/go-single-scan  {}     (mode 8 only)
//   POST /debug/step-rung  {}
//   POST /debug/run-to-breakpoint  {} or {"scans":n}  (cap 10000; refused with no breakpoints)
//   POST /debug/breakpoints  {"breakpoints":[{"file":f,"rung":r},{"address":"..."}]} replaces
//     the list; {"action":"clear"} clears it.
//   GET  /sim/status  adds currentFile, currentRung, breakpointHit, and testModeNote only
//     when mode=Test. mode is Program / Run / Test / Fault and does not split Continuous
//     from Single Scan.
//   GET  /debug/state  mode and s21 distinguish Test Continuous from Test Single Scan.
//   POST /hmi/write  {"address":"...","value":...}
//   POST /sim/step {"scans":n} is unchanged and is not used as a rung step.
// Timers freeze while paused by default (host). Mid-subroutine pause then resume of later
// branch legs of the caller rung (station A LAD 2 rung 17) is UNKNOWN versus a real PLC (s14).

using System.Net.Http;
using System.Text;
using System.Text.Json;
using Studio500.Core.Plc;

namespace Studio500.Ladder;

public sealed class EmulatorTestModeAdapter : IEmulatorTestModeApi, IDisposable
{
    public const string PathMode = "mode";
    public const string PathGoSingleScan = "debug/go-single-scan";
    public const string PathStepRung = "debug/step-rung";
    public const string PathRunToBreakpoint = "debug/run-to-breakpoint";
    public const string PathBreakpoints = "debug/breakpoints";
    public const string PathSimStatus = "sim/status";
    public const string PathDebugState = "debug/state";
    public const string PathHmiWrite = "hmi/write";
    public const string PathHmiWhitelist = "hmi/whitelist";

    public const int ForbiddenEnipPort = 44819;
    public const int ForbiddenAdminPort = 17632;

    /// <summary>Admin ports this adapter will probe, never including 17632. 17651 is the station A / 1400 example.</summary>
    public static readonly int[] SafeAdminPorts = { 17651, 17631, 17633, 17634, 17635 };

    readonly Func<string, CancellationToken, Task<(int Code, string Body)>>? _get;
    readonly Func<string, string, CancellationToken, Task<(int Code, string Body)>>? _post;
    readonly HttpClient? _owned;
    readonly int _adminPort;

    public EmulatorTestModeAdapter(
        Func<string, CancellationToken, Task<(int Code, string Body)>>? get = null,
        Func<string, string, CancellationToken, Task<(int Code, string Body)>>? post = null)
    {
        _get = get;
        _post = post;
    }

    EmulatorTestModeAdapter(HttpClient http, int adminPort)
    {
        _owned = http;
        _adminPort = adminPort;
        _get = async (path, ct) =>
        {
            using var r = await http.GetAsync(path.TrimStart('/'), ct).ConfigureAwait(false);
            return ((int)r.StatusCode, await r.Content.ReadAsStringAsync(ct).ConfigureAwait(false));
        };
        _post = async (path, body, ct) =>
        {
            using var content = new StringContent(body, Encoding.UTF8, "application/json");
            using var r = await http.PostAsync(path.TrimStart('/'), content, ct).ConfigureAwait(false);
            return ((int)r.StatusCode, await r.Content.ReadAsStringAsync(ct).ConfigureAwait(false));
        };
    }

    /// <summary>HTTP client for 127.0.0.1:{adminPort} only. Refuses 17632.</summary>
    public static EmulatorTestModeAdapter ForLoopback(int adminPort, TimeSpan? timeout = null)
    {
        if (adminPort is < 1 or > 65535) throw new ArgumentOutOfRangeException(nameof(adminPort));
        if (adminPort == ForbiddenAdminPort)
            throw new ArgumentOutOfRangeException(nameof(adminPort), "admin port 17632 is reserved and is never used by this adapter");
        var http = new HttpClient
        {
            BaseAddress = new Uri("http://127.0.0.1:" + adminPort + "/"),
            Timeout = timeout ?? TimeSpan.FromSeconds(30),
        };
        return new EmulatorTestModeAdapter(http, adminPort);
    }

    public void Dispose() => _owned?.Dispose();

    public bool EndpointsPublished => true;

    public int AdminPort => _adminPort;

    public static bool IsForbiddenAdminPort(int port) => port == ForbiddenAdminPort;
    public static bool IsForbiddenEnipPort(int port) => port == ForbiddenEnipPort;
    public static bool IsLoopbackHost(string? host) =>
        host is "127.0.0.1" or "localhost" or "::1" or "[::1]";

    /// <summary>Prefer the known ENIP-to-admin pairing, then probe SafeAdminPorts (never 17632).</summary>
    public static int? PreferredAdminPort(int enipPort) =>
        enipPort == ForbiddenEnipPort ? null
        : enipPort == 44838 ? 17651
        : enipPort == 44818 ? 17631
        : null;


    /// <summary>Find the admin port for an emulator already listening on 127.0.0.1:{enipPort}.
    /// Probes SafeAdminPorts only (never 17632). Matches GET /health enip to that port.</summary>
    public static int? TryResolveAdminPort(string? host, int enipPort, int timeoutMs = 400)
    {
        if (!IsLoopbackHost(host) || IsForbiddenEnipPort(enipPort) || enipPort is < 1 or > 65535) return null;
        var list = new List<int>();
        if (PreferredAdminPort(enipPort) is int pref) list.Add(pref);
        foreach (var p in SafeAdminPorts)
            if (!list.Contains(p) && p != ForbiddenAdminPort) list.Add(p);
        using var http = new HttpClient { Timeout = TimeSpan.FromMilliseconds(Math.Max(100, timeoutMs)) };
        foreach (var p in list)
        {
            try
            {
                string body = http.GetStringAsync("http://127.0.0.1:" + p + "/health").GetAwaiter().GetResult();
                if (PlcIdentityProbe.HealthMatches(body, "127.0.0.1", enipPort, out _)) return p;
            }
            catch (Exception) { /* next port */ }
        }
        return PreferredAdminPort(enipPort);
    }

    public static string ModeBody(EmulatorTestModeKind mode)
    {
        string name = mode switch
        {
            EmulatorTestModeKind.TestContinuous => "Test Continuous",
            EmulatorTestModeKind.TestSingleScan => "Test Single Scan",
            // Logic's Run / Program are Remote modes (PCCC 0x06 / 0x01), not local 30 / 17.
            EmulatorTestModeKind.Run => "Remote Run",
            EmulatorTestModeKind.Program => "Remote Program",
            _ => throw new ArgumentOutOfRangeException(nameof(mode)),
        };
        return "{\"mode\":\"" + name + "\"}";
    }

    public static string EmptyBody => "{}";

    public static string RunToBreakpointBody(int? scans)
    {
        if (scans is int n)
        {
            if (n < 1) n = 1;
            if (n > 10000) n = 10000;
            return "{\"scans\":" + n.ToString(System.Globalization.CultureInfo.InvariantCulture) + "}";
        }
        return "{}";
    }

    public static string BreakpointsBody(IReadOnlyList<(int File, int Rung)> rungs, IReadOnlyList<string> addresses)
    {
        var parts = new List<string>();
        if (rungs is not null)
        {
            foreach (var (file, rung) in rungs)
                parts.Add("{\"file\":" + file.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + ",\"rung\":" + rung.ToString(System.Globalization.CultureInfo.InvariantCulture) + "}");
        }
        if (addresses is not null)
        {
            foreach (var a in addresses)
            {
                if (string.IsNullOrWhiteSpace(a)) continue;
                parts.Add("{\"address\":" + JsonSerializer.Serialize(a) + "}");
            }
        }
        return "{\"breakpoints\":[" + string.Join(",", parts) + "]}";
    }

    public static string ClearBreakpointsBody => "{\"action\":\"clear\"}";

    public static string HmiWriteBody(string address, object value)
    {
        using var stream = new MemoryStream();
        using (var w = new Utf8JsonWriter(stream))
        {
            w.WriteStartObject();
            w.WriteString("address", address);
            w.WritePropertyName("value");
            WriteValue(w, value);
            w.WriteEndObject();
        }
        return Encoding.UTF8.GetString(stream.ToArray());
    }

    static void WriteValue(Utf8JsonWriter w, object value)
    {
        switch (value)
        {
            case bool b: w.WriteBooleanValue(b); break;
            case int i: w.WriteNumberValue(i); break;
            case long l: w.WriteNumberValue(l); break;
            case byte by: w.WriteNumberValue(by); break;
            case short s: w.WriteNumberValue(s); break;
            case ushort us: w.WriteNumberValue(us); break;
            case uint ui: w.WriteNumberValue(ui); break;
            case string str: w.WriteStringValue(str); break;
            case JsonElement el: el.WriteTo(w); break;
            default: w.WriteStringValue(value?.ToString() ?? ""); break;
        }
    }

    public async Task<EmulatorTestModeStatus?> GetStatus(CancellationToken ct = default)
    {
        if (_get is null) return null;
        try
        {
            var (code, body) = await _get(PathSimStatus, ct).ConfigureAwait(false);
            if (code != 200 || string.IsNullOrWhiteSpace(body)) return null;
            var st = ParseStatus(body);
            if (st is null) return null;
            // GET /sim/status mode does not split Test Continuous from Test Single Scan (s14).
            string? debugJson = null;
            try
            {
                var (dcode, dbody) = await _get(PathDebugState, ct).ConfigureAwait(false);
                if (dcode == 200 && !string.IsNullOrWhiteSpace(dbody)) debugJson = dbody;
            }
            catch (Exception)
            {
                // /debug/state is used when present; sim/status fields still stand.
            }
            return MergeDebugState(st, debugJson);
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>Reads GET /sim/status fields: mode, testModeNote, currentFile, currentRung, breakpointHit.
    /// mode=Test means either test mode; use ParseDebugState / MergeDebugState for S:1 names.</summary>
    public static EmulatorTestModeStatus? ParseStatus(string json)
    {
        try
        {
            using var d = JsonDocument.Parse(json);
            var r = d.RootElement;
            if (r.ValueKind != JsonValueKind.Object) return null;
            string? mode = Str(r, "mode");
            string? note = Str(r, "testModeNote");
            int? file = Int(r, "currentFile");
            int? rung = Int(r, "currentRung");
            bool hit = Bool(r, "breakpointHit") == true;
            return new EmulatorTestModeStatus(mode, note, file, rung, hit, json);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>Reads GET /debug/state (or any debug-state response) fields mode and s21.</summary>
    public static (string? Mode, int? S21, bool? Run) ParseDebugState(string json)
    {
        try
        {
            using var d = JsonDocument.Parse(json);
            var r = d.RootElement;
            if (r.ValueKind != JsonValueKind.Object) return (null, null, null);
            return (Str(r, "mode"), Int(r, "s21"), Bool(r, "run") ?? Bool(r, "runEnabled"));
        }
        catch (JsonException)
        {
            return (null, null, null);
        }
    }

    public static EmulatorTestModeStatus MergeDebugState(EmulatorTestModeStatus status, string? debugJson)
    {
        if (string.IsNullOrWhiteSpace(debugJson)) return status;
        var (mode, s21, run) = ParseDebugState(debugJson);
        return status with { DebugMode = mode, S21 = s21, Run = run };
    }

    static string? Str(JsonElement r, string name) =>
        r.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.String ? p.GetString() : null;

    static int? Int(JsonElement r, string name)
    {
        if (!r.TryGetProperty(name, out var p)) return null;
        if (p.ValueKind == JsonValueKind.Number && p.TryGetInt32(out var n)) return n;
        return null;
    }

    static bool? Bool(JsonElement r, string name)
    {
        if (!r.TryGetProperty(name, out var p)) return null;
        if (p.ValueKind == JsonValueKind.True) return true;
        if (p.ValueKind == JsonValueKind.False) return false;
        return null;
    }

    static string MessageFrom(string? body, string fallback)
    {
        if (string.IsNullOrWhiteSpace(body)) return fallback;
        try
        {
            using var d = JsonDocument.Parse(body);
            var r = d.RootElement;
            if (r.TryGetProperty("error", out var e) && e.ValueKind == JsonValueKind.String && e.GetString() is { Length: > 0 } err)
                return err;
            if (r.TryGetProperty("mode", out var m) && m.ValueKind == JsonValueKind.String && m.GetString() is { Length: > 0 } mode)
            {
                string extra = "";
                if (r.TryGetProperty("s21", out var s) && s.ValueKind == JsonValueKind.Number && s.TryGetInt32(out var n))
                    extra = " (s21=" + n.ToString(System.Globalization.CultureInfo.InvariantCulture) + ")";
                return mode + extra;
            }
            if (r.TryGetProperty("lastStopReason", out var stop) && stop.ValueKind == JsonValueKind.String && stop.GetString() is { Length: > 0 } reason)
                return reason;
            if (r.TryGetProperty("ok", out var ok) && ok.ValueKind == JsonValueKind.True)
                return fallback;
        }
        catch (JsonException) { }
        return fallback;
    }

    static bool BodyOk(string? body, int code)
    {
        if (code is >= 200 and < 300)
        {
            if (string.IsNullOrWhiteSpace(body)) return true;
            try
            {
                using var d = JsonDocument.Parse(body);
                if (d.RootElement.TryGetProperty("ok", out var ok))
                {
                    if (ok.ValueKind == JsonValueKind.False) return false;
                    if (ok.ValueKind == JsonValueKind.True) return true;
                }
            }
            catch (JsonException) { }
            return true;
        }
        return false;
    }

    Task<EmulatorTestModeResult> NoClient(string purpose) =>
        Task.FromResult(EmulatorTestModeResult.Failed(
            "No emulator admin HTTP client is bound. Use ForLoopback(adminPort) on 127.0.0.1 (never port 17632). Needed for " + purpose + "."));

    async Task<EmulatorTestModeResult> Post(string path, string body, string purpose, CancellationToken ct, TimeSpan? timeout = null)
    {
        if (_post is null) return await NoClient(purpose).ConfigureAwait(false);
        try
        {
            CancellationToken token = ct;
            CancellationTokenSource? cts = null;
            if (timeout is TimeSpan t)
            {
                cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                cts.CancelAfter(t);
                token = cts.Token;
            }
            try
            {
                var (code, resp) = await _post(path, body, token).ConfigureAwait(false);
                bool ok = BodyOk(resp, code);
                string msg = MessageFrom(resp, ok ? purpose + " ok" : purpose + " failed (HTTP " + code + ")");
                return ok ? EmulatorTestModeResult.Done(msg, resp) : EmulatorTestModeResult.Failed(msg, resp);
            }
            finally { cts?.Dispose(); }
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or OperationCanceledException)
        {
            return EmulatorTestModeResult.Failed(purpose + " failed: " + ex.Message);
        }
    }

    public Task<EmulatorTestModeResult> SetMode(EmulatorTestModeKind mode, CancellationToken ct = default) =>
        Post(PathMode, ModeBody(mode), "POST /mode", ct);

    public Task<EmulatorTestModeResult> SingleScan(CancellationToken ct = default) =>
        Post(PathGoSingleScan, EmptyBody, "POST /debug/go-single-scan", ct);

    public Task<EmulatorTestModeResult> RungStep(CancellationToken ct = default) =>
        Post(PathStepRung, EmptyBody, "POST /debug/step-rung", ct);

    public Task<EmulatorTestModeResult> RunToBreakpoint(CancellationToken ct = default) =>
        RunToBreakpoint(null, ct);

    public Task<EmulatorTestModeResult> RunToBreakpoint(int? scans, CancellationToken ct = default) =>
        Post(PathRunToBreakpoint, RunToBreakpointBody(scans), "POST /debug/run-to-breakpoint", ct, TimeSpan.FromSeconds(120));

    public Task<EmulatorTestModeResult> SetBreakpoints(IReadOnlyList<(int File, int Rung)> rungs, IReadOnlyList<string> addresses, CancellationToken ct = default) =>
        Post(PathBreakpoints, BreakpointsBody(rungs, addresses), "POST /debug/breakpoints", ct);

    public Task<EmulatorTestModeResult> SetRungBreakpoints(IReadOnlyList<(int File, int Rung)> rungs, CancellationToken ct = default) =>
        SetBreakpoints(rungs, Array.Empty<string>(), ct);

    public Task<EmulatorTestModeResult> SetBitBreakpoints(IReadOnlyList<string> addresses, CancellationToken ct = default) =>
        SetBreakpoints(Array.Empty<(int, int)>(), addresses, ct);

    public Task<EmulatorTestModeResult> ClearBreakpoints(CancellationToken ct = default) =>
        Post(PathBreakpoints, ClearBreakpointsBody, "POST /debug/breakpoints clear", ct);

    public Task<EmulatorTestModeResult> HmiWrite(string address, object value, CancellationToken ct = default) =>
        Post(PathHmiWrite, HmiWriteBody(address, value), "POST /hmi/write", ct);
}
