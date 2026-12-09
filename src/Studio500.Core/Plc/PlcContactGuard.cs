// Copyright (c) Bartlow Enterprises. All rights reserved.
// One check before ANY contact with a PLC address (Test Connection, Go Online reads, identity probe, Download,
// command and force sessions, image backup, PLC probe, OPC server reads and writes) and before Use as target:
// an address on the connections file's Exclude List (default: blockIps in plc-access.json, shipped empty) is refused
// before a socket is opened. The list is read from plc-connections.json (read only; the only write is the one-time copy of an old-location list into the per-user folder).
using System.Net;
using System.Text.Json;
using Studio500.Core.Config;

namespace Studio500.Core.Plc;

public sealed class ExcludedAddressException : InvalidOperationException
{
    public string Address { get; }
    public ExcludedAddressException(string address) : base(PlcContactGuard.RefusalText(address)) => Address = address;
}

public static class PlcContactGuard
{
    static readonly object Gate = new();
    static string? _path;
    static (string Path, DateTime Mtime, List<string> List)? _cache;

    /// <summary>Connections file the Exclude List is read from. Null means PlcConnectionStore.ResolvePath().</summary>
    public static string? ConnectionsPath { get => _path; set { lock (Gate) { _path = value; _cache = null; } } }

    /// <summary>Test hook: when set, this list is used instead of the connections file.</summary>
    public static IReadOnlyList<string>? Override { get; set; }

    public static string RefusalText(string address) =>
        address + " is on the Exclude List (Comms > Configure Drivers > Exclude List...). Studio 500 did not contact it. Remove it from the Exclude List only if it should be contacted.";

    public static IReadOnlyList<string> CurrentList()
    {
        if (Override is { } o) return o;
        lock (Gate)
        {
            string path;
            try { path = _path ?? PlcConnectionStore.ResolvePath(); } catch { return NetworkBrowse.ShippedExclude; }
            if (!File.Exists(path)) return NetworkBrowse.ShippedExclude;
            var mt = File.GetLastWriteTimeUtc(path);
            if (_cache is { } c && c.Path == path && c.Mtime == mt) return c.List;
            List<string> list;
            try
            {
                var f = JsonSerializer.Deserialize<PlcConnectionFile>(File.ReadAllText(path), ConfigStore.JsonOptions);
                list = f?.BrowseExclude ?? new(NetworkBrowse.ShippedExclude);
            }
            catch { list = new(NetworkBrowse.ShippedExclude); } // unreadable file: keep the safe default
            _cache = (path, mt, list);
            return list;
        }
    }

    /// <summary>True when host (an IP literal) is on the Exclude List. Host names are not resolved here.</summary>
    public static bool IsExcluded(string? host) =>
        NetworkBrowse.TryIp(host, out var a) && NetworkBrowse.ExcludeFilter(CurrentList())(a);

    /// <summary>The refusal message, or null when the host may be contacted.</summary>
    public static string? Refusal(string? host) => IsExcluded(host) ? RefusalText(NetworkBrowse.TryIp(host, out var a) ? a.ToString() : host!.Trim()) : null;

    /// <summary>Throw ExcludedAddressException before any contact with an excluded host.</summary>
    public static void Check(string? host)
    {
        if (IsExcluded(host)) { NetworkBrowse.TryIp(host, out var a); throw new ExcludedAddressException(a.ToString()); }
    }

    /// <summary>Gateway text "ip" or "ip:port" (libplctag form) to the host part.</summary>
    public static string HostOfGateway(string gateway)
    {
        var g = gateway.Trim();
        if (g.StartsWith('[')) { int e = g.IndexOf(']'); return e > 0 ? g[1..e] : g; }
        int i = g.LastIndexOf(':');
        return i > 0 && g.IndexOf(':') == i ? g[..i] : g;
    }
}
