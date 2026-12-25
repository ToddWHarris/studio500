using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Studio500Emulator;

/// <summary>
/// Loopback-only HTTP JSON API for the I/O sim / input-force path and for tests.
/// Default listen address: 127.0.0.1:17631 (never 0.0.0.0).
/// Official operator I/O simulation for Studio500 is OPC UA through SIM_SHIM
/// (writes to B10:0 and B11:0/0). This API forces the I image for the
/// real-input side of SIM_SHIM and for offline tests. Shape is documented
/// in README.md so the suite can wire his stub.
/// </summary>
public sealed class AdminServer : IDisposable
{
    public const int DefaultPort = 17631;

    private readonly TcpListener _listener;
    private readonly EmulatorHost _host;
    private CancellationTokenSource? _cts;
    private Task? _loop;

    public IPAddress BindAddress { get; }
    public int Port { get; private set; }

    public AdminServer(IPAddress bind, int port, EmulatorHost host)
    {
        if (!IPAddress.IsLoopback(bind) || bind.Equals(IPAddress.Any) || bind.Equals(IPAddress.IPv6Any))
            throw new InvalidOperationException("Admin API may bind only loopback, never 0.0.0.0.");
        BindAddress = bind;
        _host = host;
        _listener = new TcpListener(bind, port);
        // No ReuseAddress: on Linux .NET it sets SO_REUSEADDR and SO_REUSEPORT, so a second emulator bound the same
        // port silently and the kernel split connections between the two. EmulatorInstanceLock
        // refuses a second instance before it binds.
    }

    public void Start()
    {
        _cts = new CancellationTokenSource();
        _listener.Start();
        Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
        var token = _cts.Token;
        _loop = Task.Run(() => AcceptLoop(token), token);
    }

    private async Task AcceptLoop(CancellationToken token)
    {
        try
        {
            while (!token.IsCancellationRequested)
            {
                var client = await _listener.AcceptTcpClientAsync(token).ConfigureAwait(false);
                _ = Task.Run(() => Handle(client, token), token);
            }
        }
        catch (OperationCanceledException) { }
        catch (ObjectDisposedException) { }
        catch (SocketException) { }
    }

    private void Handle(TcpClient client, CancellationToken token)
    {
        using (client)
        using (var stream = client.GetStream())
        {
            stream.ReadTimeout = 5000;
            stream.WriteTimeout = 5000;
            try
            {
                var req = ReadRequest(stream);
                if (req is null) { WriteResponse(stream, 400, "{\"ok\":false,\"error\":\"bad request\"}"); return; }
                var (status, json) = Dispatch(req.Value.method, req.Value.path, req.Value.body);
                WriteResponse(stream, status, json);
            }
            catch (IOException) { }
        }
    }

    private (int status, string json) Dispatch(string method, string path, string body)
    {
        method = method.ToUpperInvariant();
        path = path.Split('?')[0].TrimEnd('/');
        if (path.Length == 0) path = "/";

        try
        {
            if (method == "GET" && path == "/health")
                return (200, _host.HealthJson());
            if (method == "GET" && (path == "/state" || path == "/status"))
                return (200, _host.StateJson());
            // Emulator 1.4.0: the configured I/O slots (embedded plus the loaded program's expansion modules) and a simulated input write.
            if (method == "GET" && path == "/io")
                return (200, _host.IoJson());
            if (method == "POST" && (path == "/serial" || path == "/identity/serial"))
                return (200, _host.SetSerialJson(body));
            if (method == "POST" && path == "/io/input")
                return (200, _host.SetSimInputJson(body));
            if (method == "POST" && path == "/force/input")
                return (200, _host.ForceInput(body));
            if (method == "POST" && (path == "/force/input/clear" || path == "/force/clear"))
                return (200, _host.ClearForce(body));
            if (method == "POST" && path == "/run")
                return (200, _host.SetRun(body));
            if (method == "POST" && path == "/reset")
                return (200, _host.Reset());
            // Clear Processor Memory: host API (ML1100 PCCC frame is UNKNOWN). See ClearedProcessorMemory.
            if (method == "POST" && (path == "/memory/clear" || path == "/processor/clear-memory"))
            {
                var json = _host.ClearProcessorMemory();
                return (json.StartsWith("{\"ok\":true", StringComparison.Ordinal) ? 200 : 400, json);
            }
            if (method == "POST" && path == "/scan")
                return (200, _host.ScanNow());
            if (method == "POST" && path == "/force/output")
                return (200, _host.ForceOutput(body));
            if (method == "POST" && path == "/force/output/clear")
                return (200, _host.ClearOutputForce(body));
            // Machine Sim (spec section 4). Loopback only, like everything here.
            if (method == "GET" && path == "/sim/outputs")
                return (200, _host.Sim.OutputsJson());
            if (method == "GET" && path == "/sim/status")
                return (200, _host.Sim.StatusJson());
            if (method == "POST" && path == "/sim/load")
            {
                var json = _host.Sim.Load(ReadPath(body));
                return (json.StartsWith("{\"ok\":true", StringComparison.Ordinal) ? 200 : 400, json);
            }
            if (method == "POST" && path == "/sim/run")
                return (200, _host.Sim.Run());
            if (method == "POST" && path == "/sim/pause")
                return (200, _host.Sim.Pause());
            if (method == "POST" && path == "/sim/step")
                return (200, _host.Sim.Step(body));
            if (method == "POST" && path == "/sim/reset")
                return (200, _host.Sim.Reset());
            if (method == "POST" && path == "/sim/unload")
                return (200, _host.Sim.Unload());
            if (method == "POST" && path.StartsWith("/sim/device/", StringComparison.Ordinal))
                return (200, _host.Sim.DeviceControl(Uri.UnescapeDataString(path["/sim/device/".Length..]), body));
            if (method == "POST" && path.StartsWith("/sim/fault/", StringComparison.Ordinal))
                return (200, _host.Sim.FaultControl(Uri.UnescapeDataString(path["/sim/fault/".Length..]), body));
            // Processor mode (faceplate / admin). DF1 0F 80 is the PCCC path and stays behind --allow-download.
            if (method == "POST" && path == "/mode")
            {
                var json = _host.SetModeJson(body);
                return (json.Contains("\"ok\":true", StringComparison.Ordinal) ? 200 : 400, json);
            }
            // Studio 500 step-through and breakpoints. Not MicroLogix / RSLogix behavior; never sent over DF1 or EtherNet/IP.
            if (method == "GET" && path == "/debug/state")
                return (200, _host.DebugStateJson());
            if (method == "GET" && path == "/debug/breakpoints")
                return (200, _host.DebugBreakpointsJson());
            if (method == "POST" && path == "/debug/pause")
                return (200, _host.DebugPause());
            if (method == "POST" && path == "/debug/resume")
                return (200, _host.DebugResume());
            if (method == "POST" && path == "/debug/step-rung")
                return (200, _host.DebugStepRung());
            if (method == "POST" && path == "/debug/step-scan")
                return (200, _host.DebugStepScan());
            if (method == "POST" && path == "/debug/run-to-end-of-file")
                return (200, _host.DebugRunToEndOfFile(body));
            if (method == "POST" && path == "/debug/run-to-breakpoint")
            {
                var json = _host.DebugRunToBreakpoint(body);
                return (json.Contains("\"ok\":true", StringComparison.Ordinal) ? 200 : 400, json);
            }
            if (method == "POST" && path == "/debug/go-single-scan")
            {
                var json = _host.DebugGoSingleScan();
                return (json.Contains("\"ok\":true", StringComparison.Ordinal) ? 200 : 400, json);
            }
            if (method == "POST" && path == "/debug/timer-freeze")
                return (200, _host.DebugTimerFreeze(body));
            if (method == "POST" && path == "/debug/breakpoints")
            {
                var json = _host.DebugBreakpointsPost(body);
                return (json.Contains("\"ok\":true", StringComparison.Ordinal) ? 200 : 400, json);
            }
            if (method == "GET" && path == "/hmi/whitelist")
                return (200, _host.HmiWhitelistJson());
            if (method == "POST" && path == "/hmi/whitelist")
            {
                var json = _host.HmiWhitelistPost(body);
                return (json.Contains("\"ok\":true", StringComparison.Ordinal) ? 200 : 400, json);
            }
            // Read-only data table read for read-only Operator Station indicators (B: bits, N: words). Never writes.
            if ((method == "POST" || method == "GET") && path == "/data/read")
                return (200, _host.DataReadJson(body));
            if (method == "POST" && path == "/hmi/write")
            {
                var json = _host.HmiWrite(body);
                return (json.Contains("\"ok\":true", StringComparison.Ordinal) ? 200 : 400, json);
            }
            // Free-running RTC start time (default off). Loopback admin only. Does not change /health or /state.
            if (method == "GET" && (path == "/clock" || path == "/clock/status"))
                return (200, _host.RtcClockJson());
            if (method == "POST" && path == "/clock/set")
                return (200, _host.SetRtcClock(body));
            if (method == "POST" && path == "/clock/clear")
                return (200, _host.ClearRtcClock());
            // Load an .SLC into the running instance (same ModelLoader path as --slc). Loopback admin only.
            // Not the 1763 PCCC download; 1766 PCCC download stays UNKNOWN.
            if (method == "GET" && path == "/program")
                return (200, _host.ProgramJson());
            // online edits (EmulatorHost.OnlineEdits.cs). Loopback admin only, like every route here.
            if (method == "GET" && path == "/program/slc")
                return (200, _host.ProgramSlcJson());
            if (method == "GET" && path == "/online-edit")
                return (200, _host.OnlineEditStateJson());
            if (method == "POST" && path.StartsWith("/online-edit/", StringComparison.Ordinal))
            {
                var (okEdit, jsonEdit) = _host.OnlineEditCommand(path["/online-edit/".Length..], body);
                return (okEdit ? 200 : 409, jsonEdit);
            }
            if (method == "POST" && path == "/power-cycle")
                return (200, _host.PowerCycle());
            if (method == "POST" && path == "/program/load")
            {
                var json = _host.LoadProgramJson(body);
                return (json.Contains("\"ok\":true", StringComparison.Ordinal) ? 200 : 400, json);
            }
            return (404, "{\"ok\":false,\"error\":\"not found\"}");
        }
        catch (Exception ex)
        {
            var err = JsonSerializer.Serialize(new { ok = false, error = ex.Message });
            return (400, err);
        }
    }

    private static string? ReadPath(string body)
    {
        if (string.IsNullOrWhiteSpace(body)) return null;
        using var doc = JsonDocument.Parse(body);
        return doc.RootElement.ValueKind == JsonValueKind.Object && doc.RootElement.TryGetProperty("path", out var p) ? p.GetString() : null;
    }

    private static (string method, string path, string body)? ReadRequest(NetworkStream stream)
    {
        var buf = new MemoryStream();
        var tmp = new byte[1024];
        // Read until headers end, then body.
        string? text = null;
        while (buf.Length < 65536)
        {
            int n = stream.Read(tmp, 0, tmp.Length);
            if (n <= 0) break;
            buf.Write(tmp, 0, n);
            text = Encoding.ASCII.GetString(buf.ToArray());
            if (text.Contains("\r\n\r\n", StringComparison.Ordinal)) break;
        }
        if (text is null) return null;
        int hdrEnd = text.IndexOf("\r\n\r\n", StringComparison.Ordinal);
        if (hdrEnd < 0) return null;
        string headers = text[..hdrEnd];
        string already = text[(hdrEnd + 4)..];
        var first = headers.Split('\r', '\n')[0].Split(' ', 3, StringSplitOptions.RemoveEmptyEntries);
        if (first.Length < 2) return null;
        string method = first[0];
        string path = first[1];
        int contentLength = 0;
        foreach (var line in headers.Split("\r\n"))
        {
            if (line.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase)
                && int.TryParse(line["Content-Length:".Length..].Trim(), out int cl))
                contentLength = cl;
        }
        var body = new StringBuilder(already);
        while (body.Length < contentLength)
        {
            int n = stream.Read(tmp, 0, tmp.Length);
            if (n <= 0) break;
            body.Append(Encoding.ASCII.GetString(tmp, 0, n));
        }
        return (method, path, body.ToString());
    }

    private static void WriteResponse(NetworkStream stream, int status, string json)
    {
        string reason = status switch { 200 => "OK", 400 => "Bad Request", 404 => "Not Found", _ => "Error" };
        byte[] payload = Encoding.UTF8.GetBytes(json);
        var hdr = Encoding.ASCII.GetBytes(
            $"HTTP/1.1 {status} {reason}\r\n" +
            "Content-Type: application/json; charset=utf-8\r\n" +
            $"Content-Length: {payload.Length}\r\n" +
            "Connection: close\r\n\r\n");
        stream.Write(hdr, 0, hdr.Length);
        stream.Write(payload, 0, payload.Length);
    }

    public void Dispose()
    {
        try { _cts?.Cancel(); } catch { /* ignore */ }
        try { _listener.Stop(); } catch { /* ignore */ }
        try { _loop?.Wait(500); } catch { /* ignore */ }
        _cts?.Dispose();
    }
}

public sealed class ForceInputRequest
{
    [JsonPropertyName("word")] public int? Word { get; set; }
    [JsonPropertyName("mask")] public int? Mask { get; set; }
    [JsonPropertyName("value")] public JsonElement? Value { get; set; }
    [JsonPropertyName("bit")] public int? Bit { get; set; }
}

public sealed class RtcClockRequest
{
    [JsonPropertyName("start")] public string? Start { get; set; }
    [JsonPropertyName("year")] public int? Year { get; set; }
    [JsonPropertyName("month")] public int? Month { get; set; }
    [JsonPropertyName("day")] public int? Day { get; set; }
    [JsonPropertyName("hour")] public int? Hour { get; set; }
    [JsonPropertyName("minute")] public int? Minute { get; set; }
    [JsonPropertyName("second")] public int? Second { get; set; }
    [JsonPropertyName("millisecond")] public int? Millisecond { get; set; }
}
