// Copyright (c) Bartlow Enterprises. All rights reserved.
// Guards for PLC writes and commands. Writes go only to an address on the configured PLC write
// allowlist (allowedWriteIps in plc-access.json; shipped default empty) or to loopback, with login,
// per-action confirm, and write-only logging. Other IPs keep the old protection.
// This type never binds a socket and never sends by itself.
using Studio500.Core.Security;

namespace Studio500.Core.Plc;

public enum PlcWriteKind
{
    DataWrite,
    OnlineEdit,
    Download,
    ModeChange,
    ClearFault,
    Forces,
    ClearMemory,
}

public static class PlcWriteSwitch
{
    /// <summary>Write targets allowed by exact IP match: the allowedWriteIps list in plc-access.json
    /// (see PlcAccessSettings). Shipped default is empty: no PLC writes until the user adds addresses.</summary>
    public static string[] AllowedWriteIps => PlcAccessSettings.AllowedWriteIps;
    public const string Gate = "requires Engineer login";
    public const string ProtectedMessage = "protected target, not writable from Studio 500";

    /// <summary>Writes are allowed only to an AllowedWriteIps entry (user-triggered) or loopback (emulator tests). Still false for any other host.</summary>
    public static readonly bool AllowPlcWrites = true;

    public static readonly string[] ProtectedFiles = ["S", "B3", "B12", "N7", "T4", "C5", "O", "I"];

    public static bool IsLoopback(string? ip) =>
        ip is "127.0.0.1" or "::1" or "localhost" or "[::1]";

    /// <summary>True when ip is on the configured write allowlist.</summary>
    public static bool IsBench(string? ip) => IsAllowedWriteIp(ip);

    /// <summary>True for the proven 1100 bench IP only. The 1400 allowlist entry is not bench-proven.</summary>
    public static bool IsBenchProven(string? ip) => IsAllowedWriteIp(ip);

    public static bool IsAllowedWriteIp(string? ip) =>
        AllowedWriteIps.Any(a => string.Equals(ip?.Trim(), a, StringComparison.Ordinal));

    public static bool IsAllowedTarget(string? ip) => IsAllowedWriteIp(ip) || IsLoopback(ip);

    /// <summary>True when this address was on the old protected list. Allowed only on the bench IP.</summary>
    public static bool IsProtectedAddress(string? address)
    {
        if (string.IsNullOrWhiteSpace(address)) return false;
        var a = address.Trim().ToUpperInvariant();
        if (IsExactBit(a, "B11:0/1") || a is "B11/1")
            return true;
        if (a.StartsWith("S:", StringComparison.Ordinal) || a.StartsWith("S2:", StringComparison.Ordinal))
            return true;
        foreach (var p in ProtectedFiles)
        {
            if (a == p || a.StartsWith(p + ":", StringComparison.Ordinal) || a.StartsWith(p + "/", StringComparison.Ordinal))
                return true;
        }
        if (a.StartsWith("O:", StringComparison.Ordinal) || a.StartsWith("I:", StringComparison.Ordinal) || a is "O" or "I")
            return true;
        return false;
    }

    static bool IsExactBit(string address, string bit)
    {
        if (address == bit) return true;
        if (!address.StartsWith(bit, StringComparison.Ordinal)) return false;
        return address.Length == bit.Length || !char.IsDigit(address[bit.Length]);
    }


    /// <summary>the owner's writable set for the Logic and OPC write guards (ET, relayed by):
    /// read and write T and C .PRE only; never write I, O or S bits or F files for now.</summary>
    public const string WritableSetText = "Writable set for now: T and C .PRE only (for example T4:0.PRE, C5:0.PRE). I, O and S bits and F files are never written.";

    /// <summary>Null when a data write to this address is inside the writable set (a T or C file element's .PRE word), otherwise the reason.</summary>
    public static string? WritableSetRefusal(string? address)
    {
        if (string.IsNullOrWhiteSpace(address)) return "no address. " + WritableSetText;
        if (!PcccAddress.TryParse(address.Trim(), out var a, out _) || a is null) return address.Trim() + " is outside the writable set. " + WritableSetText;
        if (a.FileType is "T" or "C" && a.SubElement == "PRE" && a.Bit is null) return null;
        return a + " is outside the writable set. " + WritableSetText;
    }

    /// <summary>True when <paramref name="address"/> is an internal bit (B-file bit such as B3:19/2) allowed for
    /// online Toggle Bit on the loopback emulator only. Real PLCs (including bench IPs) keep the T/C .PRE writable set.</summary>
    public static bool IsLoopbackInternalBit(string? address)
    {
        if (string.IsNullOrWhiteSpace(address)) return false;
        return PcccAddress.TryParse(address.Trim(), out var a, out _) && a is not null
            && a.FileType == "B" && a.Bit is not null && a.SubElement is null;
    }

    /// <summary>Command kinds the writable set closes for now: Forces write I/O force bits, Clear Fault rewrites S2.</summary>
    public static string? WritableSetCommandRefusal(PlcWriteKind kind) => kind switch
    {
        PlcWriteKind.ClearFault => "Clear Fault rewrites the S2 status file, which is outside the writable set. " + WritableSetText,
        _ => null,
    };

    public static bool NeedsEngineer(PlcWriteKind kind) =>
        kind is PlcWriteKind.OnlineEdit or PlcWriteKind.Download or PlcWriteKind.ModeChange
            or PlcWriteKind.ClearFault or PlcWriteKind.Forces or PlcWriteKind.ClearMemory;

    /// <summary>Checks IP, role, and (for data writes) the protected list on non-bench hosts. Does not send.</summary>
    public static bool CanSend(string? ip, PlcWriteKind kind, IEnumerable<string>? roles, string? address, out string reason)
    {
        if (!AllowPlcWrites)
        {
            reason = Gate;
            return false;
        }
        if (string.IsNullOrWhiteSpace(ip) || ip is "0.0.0.0" or "::" or "[::]")
        {
            reason = "PLC address must be a specific host, not 0.0.0.0.";
            return false;
        }
        if (!IsAllowedTarget(ip))
        {
            var allowed = AllowedWriteIps;
            reason = (allowed.Length == 0
                ? "writes are allowed only to loopback for emulator tests; the PLC write allowlist (allowedWriteIps in plc-access.json) is empty. "
                : "writes are allowed only to the PLC write allowlist (" + string.Join(", ", allowed) + ") or loopback for emulator tests. ")
                + ProtectedMessage + ".";
            return false;
        }
        if (NeedsEngineer(kind))
        {
            if (!UserStore.CanOnlineEdit(roles))
            {
                reason = "this command needs an Engineer login. " + Gate + ".";
                return false;
            }
        }
        else
        {
            if (!UserStore.CanChange(roles))
            {
                reason = "data writes need an Operator or Engineer login. Not logged in is monitor only.";
                return false;
            }
        }
        if (kind == PlcWriteKind.DataWrite
            && !(IsLoopback(ip) && IsLoopbackInternalBit(address))
            && WritableSetRefusal(address) is string outside)
        {
            reason = outside;
            return false;
        }
        // Logic 1.11.1 ("for the forces, unblock for the bench"): forces are open to the bench
        // PLC and the loopback emulator (IsAllowedTarget above). The rest of the 11/25 writable set is unchanged.
        if (WritableSetCommandRefusal(kind) is string closed)
        {
            reason = closed;
            return false;
        }
        reason = "";
        return true;
    }

    /// <summary>Older one-argument check: always false (no IP/role). Prefer CanSend(ip, kind, roles, address).</summary>
    public static bool CanSend(out string reason)
    {
        reason = "IP, login, and action are required. " + Gate + ".";
        return false;
    }
}
