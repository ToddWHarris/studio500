// Copyright (c) Bartlow Enterprises Ltd. All rights reserved.
// Logic Comms > Download to a loopback Studio 500 Emulator. Loads the open
// program through the emulator's loopback admin POST /program/load (same
// ModelLoader path as --slc). This is not the 1763 type 0x02 PCCC download,
// and it is never sent to a real PLC (host must be loopback; identity must be
// the emulator). Real 1766/1763 targets keep the existing PCCC path and
// refusals. Ports 44819 and 17632 are not used.

using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Studio500.Core.Plc;

public static class EmulatorProgramLoad
{
    /// <summary>Official ENIP-admin offset for the published port pairs (44818/17631, 44838/17651, 44858/17671).</summary>
    public const int EnipAdminOffset = 27187;
    public const int ForbiddenEnipPort = 44819;
    public const int ForbiddenAdminPort = 17632;

    /// <summary>
    /// Progress phase shown while POST /program/load runs. This wording is not in the RSLogix 500
    /// string library (DownloadPrompts / captured phase strings). Flagged: Logic wording, not an RSLogix capture.
    /// </summary>
    public const string LoadingPhase = "Loading the program into the emulator";

    public static bool IsLoopbackHost(string? host)
    {
        if (string.IsNullOrWhiteSpace(host)) return false;
        var h = host.Trim();
        if (h.Equals("localhost", StringComparison.OrdinalIgnoreCase)) return true;
        return IPAddress.TryParse(h, out var a) && IPAddress.IsLoopback(a);
    }

    /// <summary>Admin port for a loopback emulator ENIP port, or null when the port is forbidden or out of range.</summary>
    public static int? AdminPortForEnip(int enipPort)
    {
        if (enipPort is ForbiddenEnipPort or ForbiddenAdminPort) return null;
        int admin = enipPort switch
        {
            44818 => 17631,
            44838 => 17651,
            44858 => 17671,
            _ => enipPort - EnipAdminOffset,
        };
        if (admin is < 1 or > 65535) return null;
        if (admin is ForbiddenAdminPort or ForbiddenEnipPort) return null;
        return admin;
    }

    /// <summary>True when Comms > Download should use the admin load, not PCCC. Loopback emulator only.</summary>
    public static bool ShouldUseAdminLoad(string host, int enipPort, PlcIdentityInfo? ident)
    {
        if (!IsLoopbackHost(host)) return false;
        if (enipPort is ForbiddenEnipPort or ForbiddenAdminPort) return false;
        if (AdminPortForEnip(enipPort) is null) return false;
        if (ident is null) return false;
        if (ident.Kind != PlcTargetKind.Emulator) return false;
        if (ident.Serial is uint s && !PlcIdentityProbe.SerialIsEmulator(s)) return false;
        return true;
    }

    public static string? RefusalForAdminLoad(string host, int enipPort, PlcIdentityInfo? ident)
    {
        if (!IsLoopbackHost(host))
            return "Download to the emulator is only allowed on loopback (127.0.0.1). This target was not contacted.";
        if (enipPort is ForbiddenEnipPort or ForbiddenAdminPort)
            return "Ports 44819 and 17632 are not used.";
        if (AdminPortForEnip(enipPort) is null)
            return "No admin port is defined for EtherNet/IP port " + enipPort + ".";
        if (ident is null || ident.Kind != PlcTargetKind.Emulator)
            return "Download to the emulator needs a Studio 500 Emulator identity on loopback. This target is not the emulator.";
        return null;
    }

    public static string FileSha256(string path) =>
        Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))).ToLowerInvariant();

    public sealed record ProgramInfo(
        bool Ok, string? Path, string? Sha256, string? Name, string? Processor,
        string? Catalog, string? Family, int Files, int Rungs, bool Model1400, string? Error);

    public static ProgramInfo ParseProgramJson(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var r = doc.RootElement;
        bool ok = r.TryGetProperty("ok", out var o) && o.ValueKind == JsonValueKind.True;
        string? Err() => r.TryGetProperty("error", out var e) ? e.GetString() : null;
        int N(string n) => r.TryGetProperty(n, out var v) && v.TryGetInt32(out var i) ? i : 0;
        string? S(string n) => r.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
        bool B(string n) => r.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.True;
        return new ProgramInfo(ok, S("path"), S("sha256"), S("name"), S("processor"), S("catalog"), S("family"), N("files"), N("rungs"), B("model1400"), ok ? null : (Err() ?? "load failed"));
    }

    public static ProgramInfo GetProgram(string host, int enipPort, TimeSpan? timeout = null)
    {
        EnsureLoopback(host, enipPort, out var admin);
        return ParseProgramJson(Get(admin, "/program", timeout ?? TimeSpan.FromSeconds(5)));
    }

    public static ProgramInfo Load(string host, int enipPort, string slcPath, string? ioConfigPath = null, string? catalog = null, TimeSpan? timeout = null)
    {
        EnsureLoopback(host, enipPort, out var admin);
        if (string.IsNullOrWhiteSpace(slcPath) || !File.Exists(slcPath))
            throw new InvalidOperationException("program file not found: " + slcPath);
        slcPath = Path.GetFullPath(slcPath);
        var body = new Dictionary<string, string> { ["path"] = slcPath };
        if (!string.IsNullOrWhiteSpace(ioConfigPath))
        {
            ioConfigPath = Path.GetFullPath(ioConfigPath);
            if (!File.Exists(ioConfigPath))
                throw new InvalidOperationException("io-config file not found: " + ioConfigPath);
            body["ioConfig"] = ioConfigPath;
        }
        if (!string.IsNullOrWhiteSpace(catalog)) body["catalog"] = catalog;
        var json = Post(admin, "/program/load", JsonSerializer.Serialize(body), timeout ?? TimeSpan.FromSeconds(60));
        var info = ParseProgramJson(json);
        if (!info.Ok)
            throw new InvalidOperationException(info.Error ?? "the emulator refused the program load");
        return info;
    }

    /// <summary>POST /mode on the loopback admin port. Uses the existing emulator mode API, not PCCC.</summary>
    public static void SetMode(string host, int enipPort, string mode, TimeSpan? timeout = null)
    {
        EnsureLoopback(host, enipPort, out var admin);
        var json = Post(admin, "/mode", JsonSerializer.Serialize(new { mode }), timeout ?? TimeSpan.FromSeconds(5));
        using var doc = JsonDocument.Parse(json);
        if (!(doc.RootElement.TryGetProperty("ok", out var o) && o.ValueKind == JsonValueKind.True))
        {
            string err = doc.RootElement.TryGetProperty("error", out var e) ? e.GetString() ?? json : json;
            throw new InvalidOperationException(err);
        }
    }

    /// <summary>S2:1 low 5 bits from GET /state (loopback admin). Fallback when a PCCC peek is not used.</summary>
    public static int? PeekModeFromAdmin(string host, int enipPort, TimeSpan? timeout = null)
    {
        EnsureLoopback(host, enipPort, out var admin);
        var json = Get(admin, "/state", timeout ?? TimeSpan.FromSeconds(5));
        using var doc = JsonDocument.Parse(json);
        if (doc.RootElement.TryGetProperty("s21", out var s) && s.TryGetInt32(out var v))
            return v & 0x1F;
        return null;
    }

    /// <summary>GET an admin route on the loopback emulator (online edits). Loopback only.</summary>
    public static string AdminGet(string host, int enipPort, string path, TimeSpan? timeout = null)
    {
        EnsureLoopback(host, enipPort, out var admin);
        return Get(admin, path, timeout ?? TimeSpan.FromSeconds(10));
    }

    /// <summary>POST to an admin route on the loopback emulator (online edits). Returns the body, also for a 409 refusal.</summary>
    public static string AdminPost(string host, int enipPort, string path, string body, TimeSpan? timeout = null)
    {
        EnsureLoopback(host, enipPort, out var admin);
        return Post(admin, path, body, timeout ?? TimeSpan.FromSeconds(10));
    }

    static void EnsureLoopback(string host, int enipPort, out int admin)
    {
        if (!IsLoopbackHost(host))
            throw new InvalidOperationException("the emulator admin API is loopback only; " + host + " was not contacted");
        if (enipPort is ForbiddenEnipPort or ForbiddenAdminPort)
            throw new InvalidOperationException("ports 44819 and 17632 are not used");
        admin = AdminPortForEnip(enipPort) ?? throw new InvalidOperationException("no admin port for EtherNet/IP port " + enipPort);
        if (admin is ForbiddenAdminPort or ForbiddenEnipPort)
            throw new InvalidOperationException("ports 44819 and 17632 are not used");
    }

    static string Get(int admin, string path, TimeSpan timeout)
    {
        using var http = new HttpClient { Timeout = timeout };
        return http.GetStringAsync("http://127.0.0.1:" + admin + path).GetAwaiter().GetResult();
    }

    static string Post(int admin, string path, string body, TimeSpan timeout)
    {
        using var http = new HttpClient { Timeout = timeout };
        var rep = http.PostAsync("http://127.0.0.1:" + admin + path, new StringContent(body, Encoding.UTF8, "application/json")).GetAwaiter().GetResult();
        var text = rep.Content.ReadAsStringAsync().GetAwaiter().GetResult();
        if (!rep.IsSuccessStatusCode && string.IsNullOrWhiteSpace(text))
            throw new InvalidOperationException("HTTP " + (int)rep.StatusCode + " from " + path);
        return text;
    }
}
