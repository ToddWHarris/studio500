// Copyright (c) Bartlow Enterprises. All rights reserved.
// Local PLC access lists for Studio 500, read from one per-user config file (plc-access.json):
//   allowedWriteIps          PLC addresses Studio 500 may write to (exact match). Shipped default: empty, so no PLC
//                            writes until the user adds addresses. Loopback (the emulator) stays allowed.
//   blockIps                 Addresses never contacted by a browse or any PLC contact (the default Exclude List).
//                            Shipped default: empty.
//   hmiBlockedRealPlcHosts   Real-PLC placeholder endpoints written blocked into a new View project's station.json.
//                            Shipped default: empty (no placeholder endpoint is written).
//   stationIdPattern         Optional regex; group 1 is the station id taken from a program file name.
//                            Shipped default: none (generic rule: the part before the first space or underscore).
//   toolsRoot                Optional folder that holds the emulator install (Studio500Emulator/...).
//   ml1400Channel1Ip         The one Channel 1 address a MicroLogix 1400 (1766) download image must keep. Your own
//                            PLC's address. Shipped default: unset, so the 1766 download plan is blocked until you set it.
// File location: STUDIO500_PLC_ACCESS when set, else next to the suite settings.json
// (Windows %APPDATA%\Studio500\plc-access.json, Linux $XDG_CONFIG_HOME/studio500/plc-access.json or ~/.config/studio500/).
// A missing file means the shipped defaults. An unreadable file keeps the shipped defaults (fail safe: no writes).
using System.Text.Json;
using System.Text.RegularExpressions;
using Studio500.Core.Config;
using Studio500.Core.Studio;

namespace Studio500.Core.Plc;

public sealed class PlcAccessFile
{
    public List<string>? AllowedWriteIps { get; set; }
    public List<string>? BlockIps { get; set; }
    public List<string>? HmiBlockedRealPlcHosts { get; set; }
    public string? StationIdPattern { get; set; }
    public string? ToolsRoot { get; set; }
    public string? Ml1400Channel1Ip { get; set; }
}

public static class PlcAccessSettings
{
    public const string FileName = "plc-access.json";
    public const string EnvName = "STUDIO500_PLC_ACCESS";

    static readonly object Gate = new();
    static string? _overridePath;
    static (string Path, DateTime Mtime, PlcAccessFile File)? _cache;

    /// <summary>Test hook: read this file instead of the default location.</summary>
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
        var dir = Path.GetDirectoryName(ProjectsFolder.SettingsPath()) ?? ".";
        return Path.Combine(dir, FileName);
    }

    public static PlcAccessFile Current()
    {
        lock (Gate)
        {
            string path;
            try { path = ResolvePath(); } catch { return new PlcAccessFile(); }
            if (!File.Exists(path)) return new PlcAccessFile();
            var mt = File.GetLastWriteTimeUtc(path);
            if (_cache is { } c && c.Path == path && c.Mtime == mt) return c.File;
            PlcAccessFile f;
            try { f = JsonSerializer.Deserialize<PlcAccessFile>(File.ReadAllText(path), ConfigStore.JsonOptions) ?? new PlcAccessFile(); }
            catch { f = new PlcAccessFile(); } // unreadable: shipped defaults (no PLC writes)
            _cache = (path, mt, f);
            return f;
        }
    }

    static string[] Clean(List<string>? list) =>
        (list ?? new List<string>()).Select(s => s?.Trim() ?? "").Where(s => s.Length > 0).Distinct(StringComparer.Ordinal).ToArray();

    /// <summary>Write allowlist (exact IP strings). Empty when not configured.</summary>
    public static string[] AllowedWriteIps => Clean(Current().AllowedWriteIps);

    /// <summary>Default Exclude List. Empty when not configured.</summary>
    public static string[] BlockIps => Clean(Current().BlockIps);

    /// <summary>Blocked real-PLC placeholder hosts for new View projects. Empty when not configured.</summary>
    public static string[] HmiBlockedRealPlcHosts => Clean(Current().HmiBlockedRealPlcHosts);

    public static string? ToolsRoot
    {
        get
        {
            var t = Current().ToolsRoot;
            return string.IsNullOrWhiteSpace(t) ? null : t.Trim();
        }
    }

    /// <summary>Configured station id regex, or null. An invalid regex is ignored.</summary>
    public static Regex? StationIdPattern
    {
        get
        {
            var p = Current().StationIdPattern;
            if (string.IsNullOrWhiteSpace(p)) return null;
            try { return new Regex(p, RegexOptions.IgnoreCase, TimeSpan.FromSeconds(1)); }
            catch (ArgumentException) { return null; }
        }
    }

    /// <summary>The ML1400 download write-lock address (ml1400Channel1Ip), or null when unset or not a dotted IPv4 address.</summary>
    public static string? Ml1400Channel1Ip
    {
        get
        {
            var v = Current().Ml1400Channel1Ip?.Trim();
            return !string.IsNullOrEmpty(v) && TryParseIpv4(v, out _) ? v : null;
        }
    }

    /// <summary>Strict dotted IPv4: exactly four decimal parts 0 to 255.</summary>
    public static bool TryParseIpv4(string s, out byte[] octets)
    {
        octets = new byte[4];
        var parts = s.Split('.');
        if (parts.Length != 4) return false;
        for (int i = 0; i < 4; i++)
        {
            if (parts[i].Length == 0 || parts[i].Length > 3 || !parts[i].All(char.IsAsciiDigit)) return false;
            if (!byte.TryParse(parts[i], out octets[i])) return false;
        }
        return true;
    }
}
