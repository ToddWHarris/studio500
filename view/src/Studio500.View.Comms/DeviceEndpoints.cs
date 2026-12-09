using System.Net;

namespace Studio500.View.Comms;

/// <summary>
/// Station / System Parameter Settings &gt; Device (EBPro: Home &gt; System Parameters &gt; Device).
/// Host and port can be changed after the project is created, including switching the
/// comm link from 127.0.0.1:44838 (emulator) to a real PLC such as 192.0.2.10:44818 (placeholder address).
/// A non-loopback address requires an explicit Real PLC confirmation (AllowRealPlc),
/// defaults to ReadOnly, and needs a separate opt-in to allow writes. Writes still go
/// through WritePolicy and HardWriteGuard, and a real PLC is written only when its address is in allowedWriteIps in
/// plc-access.json (PlcAccess; default none). Addresses in blockIps or hmiBlockedRealPlcHosts are always refused.
/// This class never opens a socket and never connects to a PLC.
/// </summary>
public static class DeviceEndpoints
{
    /// <summary>Default EtherNet/IP port of a real MicroLogix 1100/1400.</summary>
    public const int RealPlcPort = 44818;
    /// <summary>Example address shown in hints (a placeholder, not a real PLC).</summary>
    public const string ExampleHost = "192.0.2.10";
    public const string EmulatorName = "Studio 500 emulator (loopback)";

    public const string NeedsRealPlcConfirm =
        "This address is a real PLC, not the loopback emulator. Confirm Real PLC (AllowRealPlc) to store it. The link will default to ReadOnly. A separate opt-in is required to allow writes, and the address must also be in allowedWriteIps in plc-access.json. Blocked addresses (blockIps, hmiBlockedRealPlcHosts) stay refused.";

    public const string RealPlcConfirmText =
        "You are pointing this device at a real PLC, not the loopback emulator. This turns on AllowRealPlc. The link will default to ReadOnly: the HMI will not write, even to tags that are otherwise writable. Blocked addresses in plc-access.json stay refused. Continue?";

    public const string AllowWritesConfirmText =
        "Allow writes to this real PLC? Writes still go through WritePolicy and the write guard (the project never-write list, the I/O/S refusals, T/C .PRE only, F only when checked stay in place), and the address must be in allowedWriteIps in plc-access.json. The default is ReadOnly. Continue?";

    /// <summary>Error message, or null if the host/port may be stored (Real PLC confirm is a separate check).</summary>
    public static string? ValidateHostPort(string host, int port)
    {
        if (port < 1 || port > 65535) return "Port must be between 1 and 65535.";
        if (string.IsNullOrWhiteSpace(host)) return "Enter a host address.";
        host = host.Trim();
        if (!IPAddress.TryParse(host, out var ip))
            return "Host must be an IP address (for example 127.0.0.1 or " + ExampleHost + ").";
        if (ip.Equals(IPAddress.Any) || ip.Equals(IPAddress.IPv6Any))
            return "Refusing 0.0.0.0.";
        if (PcccClient.ProtectedHosts.Contains(ip.ToString()))
            return "Refusing protected host " + ip + ". It is blocked in plc-access.json (blockIps or hmiBlockedRealPlcHosts).";
        return null;
    }

    /// <summary>
    /// Apply a host/port edit. For a non-loopback host, confirmRealPlc must be true;
    /// AllowRealPlc is then set and ReadOnly defaults to true. Switching back to loopback
    /// clears AllowRealPlc and ReadOnly. Never connects.
    /// </summary>
    public static string? TrySetHostPort(StationFile station, string key, string host, int port, bool confirmRealPlc, IDictionary<string, bool>? floor = null)
    {
        if (!station.Endpoints.TryGetValue(key, out var ep))
            return "Unknown device key " + key + ".";
        if (key.Equals("plc", StringComparison.OrdinalIgnoreCase) || EndpointFloor.IsProtectedHost(ep.Host))
            return "The plc device is a blocked real-PLC placeholder and cannot be edited. Change the emulator (or sim) device host and port to your PLC's address instead.";
        if (ValidateHostPort(host, port) is string why) return why;

        host = host.Trim();
        bool loopback = EndpointFloor.IsLoopbackHost(host);
        if (!loopback && !confirmRealPlc)
            return NeedsRealPlcConfirm;

        PlcEndpoint updated;
        if (loopback)
        {
            if (floor is not null) floor[key] = false;
            updated = ep with
            {
                Name = string.IsNullOrWhiteSpace(ep.Name) || ep.Name.StartsWith("Real MicroLogix", StringComparison.Ordinal) ? EmulatorName : ep.Name,
                Host = host,
                Port = port,
                AllowRealPlc = false,
                ReadOnly = false
            };
        }
        else
        {
            if (floor is not null) floor[key] = true;
            updated = ep with
            {
                Name = "Real MicroLogix 1400 (" + host + ")",
                Host = host,
                Port = port,
                AllowRealPlc = true,
                ReadOnly = true
            };
        }

        if (EndpointFloor.IsProtectedHost(updated.Host))
            return "Refusing protected host " + updated.Host + ".";
        station.Endpoints[key] = EndpointFloor.Lock(key, updated, floor);
        return null;
    }

    /// <summary>Clear ReadOnly on a confirmed real-PLC device after an explicit opt-in. Does not connect.</summary>
    public static string? TryAllowWrites(StationFile station, string key, bool confirmed, IDictionary<string, bool>? floor = null)
    {
        if (!confirmed) return "Allowing writes to a real PLC requires an explicit confirmation.";
        if (!station.Endpoints.TryGetValue(key, out var ep))
            return "Unknown device key " + key + ".";
        if (EndpointFloor.IsProtectedHost(ep.Host))
            return "Refusing protected host " + ep.Host + ". It is blocked in plc-access.json.";
        if (!ep.AllowRealPlc || EndpointFloor.IsLoopbackHost(ep.Host))
            return "Write opt-in applies only after a Real PLC confirmation on a non-loopback device.";
        if (floor is not null) floor[key] = false;
        station.Endpoints[key] = ep with { AllowRealPlc = true, ReadOnly = false };
        return null;
    }
}
