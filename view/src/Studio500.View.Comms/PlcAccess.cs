// Copyright (c) Bartlow Enterprises Ltd. All rights reserved.
// View's PLC address safety lists, read from the same per-user file as the rest of Studio 500 (plc-access.json, see the
// suite docs/plc-access.md). Nothing about a real PLC address is built into the code:
//   allowedWriteIps          real PLC addresses View may write to (exact IP match). Default: empty, so no PLC writes.
//                            Loopback (the emulator and Machine Sim) is always allowed.
//   blockIps                 addresses View never contacts at all (no read, no write). Default: empty.
//   hmiBlockedRealPlcHosts   real-PLC placeholder endpoints a new project lists blocked and read only; also never contacted.
//                            Default: empty, so a new project has no placeholder endpoint.
// File: STUDIO500_PLC_ACCESS when set, else Windows %APPDATA%\Studio500\plc-access.json, Linux
// $XDG_CONFIG_HOME/studio500/plc-access.json or ~/.config/studio500/plc-access.json. A missing or unreadable file means the
// defaults (fail safe: no real PLC writes).
using System.Net;
using System.Text.Json;

namespace Studio500.View.Comms;

public sealed class PlcAccessFile
{
    public List<string>? AllowedWriteIps { get; set; }
    public List<string>? BlockIps { get; set; }
    public List<string>? HmiBlockedRealPlcHosts { get; set; }
}

public static class PlcAccess
{
    public const string FileName = "plc-access.json";
    public const string EnvName = "STUDIO500_PLC_ACCESS";

    static readonly object Gate = new();
    static string? _overridePath;
    static (string Path, DateTime Mtime, PlcAccessFile File)? _cache;
    static readonly JsonSerializerOptions Json = new() { PropertyNameCaseInsensitive = true, ReadCommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };

    /// <summary>Test hook: read this file instead of the default location (null = default).</summary>
    public static string? PathOverride
    {
        get { lock (Gate) return _overridePath; }
        set { lock (Gate) { _overridePath = value; _cache = null; } }
    }

    public static string ResolvePath()
    {
        if (!string.IsNullOrWhiteSpace(_overridePath)) return Path.GetFullPath(_overridePath);
        var env = Environment.GetEnvironmentVariable(EnvName);
        if (!string.IsNullOrWhiteSpace(env)) return Path.GetFullPath(env);
        if (OperatingSystem.IsWindows())
        {
            var app = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            if (string.IsNullOrWhiteSpace(app))
                app = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "AppData", "Roaming");
            return Path.GetFullPath(Path.Combine(app, "Studio500", FileName));
        }
        var xdg = Environment.GetEnvironmentVariable("XDG_CONFIG_HOME");
        var root = !string.IsNullOrWhiteSpace(xdg) ? xdg : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".config");
        return Path.GetFullPath(Path.Combine(root, "studio500", FileName));
    }

    public static PlcAccessFile Current()
    {
        lock (Gate)
        {
            string path;
            try { path = ResolvePath(); } catch { return new PlcAccessFile(); }
            if (!File.Exists(path)) return new PlcAccessFile();
            DateTime mt;
            try { mt = File.GetLastWriteTimeUtc(path); } catch { return new PlcAccessFile(); }
            if (_cache is { } c && c.Path == path && c.Mtime == mt) return c.File;
            PlcAccessFile f;
            try { f = JsonSerializer.Deserialize<PlcAccessFile>(File.ReadAllText(path), Json) ?? new PlcAccessFile(); }
            catch { f = new PlcAccessFile(); }   // unreadable: defaults (no real PLC writes)
            _cache = (path, mt, f);
            return f;
        }
    }

    static HashSet<string> Clean(List<string>? list)
    {
        var set = new HashSet<string>(StringComparer.Ordinal);
        foreach (var s in list ?? [])
        {
            var t = (s ?? "").Trim();
            if (t.Length == 0) continue;
            set.Add(IPAddress.TryParse(t, out var ip) ? ip.ToString() : t);
        }
        return set;
    }

    /// <summary>Real PLC addresses View may write to. Empty by default.</summary>
    public static HashSet<string> AllowedWriteIps => Clean(Current().AllowedWriteIps);

    /// <summary>Addresses never contacted: blockIps plus hmiBlockedRealPlcHosts. Empty by default.</summary>
    public static HashSet<string> NeverContact
    {
        get
        {
            var f = Current();
            var s = Clean(f.BlockIps);
            s.UnionWith(Clean(f.HmiBlockedRealPlcHosts));
            return s;
        }
    }

    /// <summary>Placeholder real-PLC hosts for a new project's station.json, in file order. Empty by default.</summary>
    public static string[] HmiBlockedRealPlcHosts =>
        (Current().HmiBlockedRealPlcHosts ?? []).Select(s => (s ?? "").Trim()).Where(s => s.Length > 0).Distinct(StringComparer.Ordinal).ToArray();

    static string Norm(string? host) =>
        string.IsNullOrWhiteSpace(host) ? "" : IPAddress.TryParse(host.Trim(), out var ip) ? ip.ToString() : host.Trim();

    public static bool IsLoopback(string? host) =>
        !string.IsNullOrWhiteSpace(host) && IPAddress.TryParse(host.Trim(), out var ip) && IPAddress.IsLoopback(ip);

    /// <summary>True when plc-access.json says this address is never contacted.</summary>
    public static bool IsBlocked(string? host)
    {
        var h = Norm(host);
        return h.Length > 0 && NeverContact.Contains(h);
    }

    /// <summary>True when View may write to this host: loopback always, a real PLC only when it is in allowedWriteIps
    /// and not blocked.</summary>
    public static bool WriteAllowed(string? host)
    {
        if (IsLoopback(host)) return true;
        var h = Norm(host);
        return h.Length > 0 && !IsBlocked(h) && AllowedWriteIps.Contains(h);
    }

    public static string WriteRefusedText(string? host) =>
        $"{host} is not in allowedWriteIps in {FileName} ({ResolvePath()}), so View does not write to it. With no file, no real PLC is written to.";
}
