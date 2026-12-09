// Copyright (c) Bartlow Enterprises. All rights reserved.
// Who is on the other end of Go Online: EtherNet/IP List Identity (ENIP 0x0063, read-only) and, for loopback
// targets only, the emulator admin /health page. Used by Controller Properties (catalog from the PLC) and by the
// EMULATOR vs real PLC indicator. Never writes, never binds, never contacts anything but host:port and loopback.
using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Studio500.Core.Plc;

public enum PlcTargetKind { Unknown, RealPlc, Emulator }

public sealed record PlcIdentityInfo(
    string Host, int Port, PlcTargetKind Kind, string Source, DateTime ReadUtc,
    ushort? Vendor, ushort? ProductCode, string? Revision, uint? Serial, string? ProductName,
    string? Catalog, string? Series, string? Frn, string? Error)
{
    public bool IsEmulator => Kind == PlcTargetKind.Emulator;
    /// <summary>"EMULATOR 127.0.0.1:44818" or "PLC <plc-ip>:44818" for prompts and banners.</summary>
    public string TargetLabel => (IsEmulator ? "EMULATOR " : Kind == PlcTargetKind.RealPlc ? "PLC " : "PLC (identity not read) ") + Host + ":" + Port;
    public string SerialText => Serial is uint s ? s.ToString("X8", CultureInfo.InvariantCulture) + (PlcIdentityProbe.SerialIsEmulator(s) ? " (\"EMU1\")" : "") : "not read";
}

public static partial class PlcIdentityProbe
{
    /// <summary>the team's emulator answers List Identity with serial bytes "EMU1" (DownloadController.EmulatorSerial). Never a real serial.</summary>
    public static bool SerialIsEmulator(uint serial) => Encoding.ASCII.GetString(BitConverter.GetBytes(serial)) == "EMU1";

    [GeneratedRegex(@"^\s*(?<cat>\d{4}-[A-Z0-9]+)\s+(?<ser>[A-Z])/(?<frn>[0-9.]+)\s*$")] private static partial Regex NameRx();

    /// <summary>Split a List Identity product name like "1763-L16BWA B/9.00" into catalog, series and FRN. Nulls when the name has another shape.</summary>
    public static (string? Catalog, string? Series, string? Frn) ParseProductName(string? name)
    {
        var m = NameRx().Match(name ?? "");
        return m.Success ? (m.Groups["cat"].Value, m.Groups["ser"].Value, m.Groups["frn"].Value) : (null, null, null);
    }

    public static bool IsLoopbackHost(string host) => IPAddress.TryParse(host, out var a) && IPAddress.IsLoopback(a);

    /// <summary>Pure decision used by Probe and Verify. healthJson is the emulator admin /health body (loopback only) or null.</summary>
    public static PlcIdentityInfo Classify(string host, int port, EnipIdentity? id, string? idError, string? healthJson, DateTime? utc = null)
    {
        var now = utc ?? DateTime.UtcNow;
        if (id is EnipIdentity e)
        {
            var (cat, ser, frn) = ParseProductName(e.ProductName);
            var kind = SerialIsEmulator(e.Serial) ? PlcTargetKind.Emulator : PlcTargetKind.RealPlc;
            return new(host, port, kind, "EtherNet/IP List Identity", now, e.Vendor, e.ProductCode,
                e.RevMajor.ToString(CultureInfo.InvariantCulture) + "." + e.RevMinor.ToString("00", CultureInfo.InvariantCulture),
                e.Serial, e.ProductName, cat, ser, frn, null);
        }
        if (IsLoopbackHost(host) && HealthMatches(healthJson, host, port, out var name))
            return new(host, port, PlcTargetKind.Emulator, "loopback + emulator admin /health (List Identity not answered: " + (idError ?? "no reply") + ")",
                now, null, null, null, null, name, null, null, null, idError);
        return new(host, port, PlcTargetKind.Unknown, "List Identity not answered", now, null, null, null, null, null, null, null, null, idError);
    }

    /// <summary>True when /health says it is the emulator serving exactly host:port.</summary>
    public static bool HealthMatches(string? healthJson, string host, int port, out string? name)
    {
        name = null;
        if (string.IsNullOrWhiteSpace(healthJson)) return false;
        try
        {
            using var d = JsonDocument.Parse(healthJson);
            var r = d.RootElement;
            if (!r.TryGetProperty("ok", out var ok) || ok.ValueKind != JsonValueKind.True) return false;
            if (!r.TryGetProperty("enip", out var en) || en.ValueKind != JsonValueKind.String) return false;
            name = r.TryGetProperty("name", out var n) && n.ValueKind == JsonValueKind.String ? n.GetString() : null;
            string want = host + ":" + port.ToString(CultureInfo.InvariantCulture);
            return string.Equals(en.GetString(), want, StringComparison.Ordinal)
                || (IsLoopbackHost(host) && string.Equals(en.GetString(), "127.0.0.1:" + port.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal));
        }
        catch (JsonException) { return false; }
    }

    /// <summary>Default emulator admin ports probed on loopback (17631 is the emulator default; a few after it for test instances).</summary>
    public static readonly int[] AdminPorts = { 17631, 17632, 17633, 17634, 17635 };

    /// <summary>Read-only probe with an overall time limit. List Identity first; loopback falls back to admin /health.</summary>
    public static async Task<PlcIdentityInfo> ProbeAsync(string host, int port, TimeSpan? limit = null, CancellationToken ct = default)
    {
        var lim = limit ?? TimeSpan.FromSeconds(3);
        if (PlcContactGuard.Refusal(host) is string refused)
            return new(host, port, PlcTargetKind.Unknown, "Exclude List (not contacted)", DateTime.UtcNow, null, null, null, null, null, null, null, null, refused);
        EnipIdentity? id = null; string? err = null;
        try
        {
            var t = Task.Run(() => EnipPcccClient.ListIdentity(host, port), ct);
            if (await Task.WhenAny(t, Task.Delay(lim, ct)).ConfigureAwait(false) == t) id = await t.ConfigureAwait(false);
            else err = "timed out after " + lim.TotalSeconds.ToString("0", CultureInfo.InvariantCulture) + " s";
        }
        catch (Exception ex) when (ex is not OperationCanceledException) { err = ex.Message; }
        string? health = null;
        if (id is null && IsLoopbackHost(host))
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromMilliseconds(600) };
            foreach (var ap in AdminPorts)
            {
                try
                {
                    var body = await http.GetStringAsync("http://127.0.0.1:" + ap + "/health", ct).ConfigureAwait(false);
                    if (HealthMatches(body, host, port, out _)) { health = body; break; }
                }
                catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException) { }
            }
        }
        return Classify(host, port, id, err, health);
    }
}
