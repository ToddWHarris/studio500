// Copyright (c) Bartlow Enterprises. All rights reserved.
// Read-only view of the RSLinx Classic configuration: installed version and edition text, and the OPC/DDE topics
// (HKLM\SOFTWARE\WOW6432Node\Rockwell Software\RSLinx\Project\Default\<topic>). Topic names come from here, never invented.
// Nothing in this file writes to the registry or to RSLinx. A topic's PLC IP comes from its HarmonyPath ("HOST!Driver\ip").
using System.Net;
using System.Runtime.Versioning;
using Microsoft.Win32;

namespace Studio500.Core.Plc.OpcDa;

public sealed record RsLinxTopic(string Name, string HarmonyPath, string Driver, string? Ip, string? PlcType)
{
    /// <summary>One line for pick lists: name, driver and IP.</summary>
    public string Display => Name + "  (" + (Driver.Length > 0 ? Driver : "no driver") + (Ip is null ? ", no Ethernet IP" : ", " + Ip) + ")";
}

public sealed class RsLinxConfig
{
    public const string DefaultProgId = "RSLinx OPC Server";

    /// <summary>Why the configuration could not be read (not Windows, RSLinx not installed), or null.</summary>
    public string? Unavailable { get; init; }
    public string? InstalledVersion { get; init; }
    /// <summary>The raw "Installation Version" text RSLinx stores (for example "LiteR"). Not interpreted here.</summary>
    public string? InstallationVersionText { get; init; }
    public IReadOnlyList<RsLinxTopic> Topics { get; init; } = [];

    public RsLinxTopic? FindTopic(string? name)
        => string.IsNullOrWhiteSpace(name) ? null : Topics.FirstOrDefault(t => string.Equals(t.Name, name.Trim(), StringComparison.OrdinalIgnoreCase));

    /// <summary>"<plc-ip>" from "PC-2!AB_ETHIP-2\<plc-ip>", or null when no IP literal ends the path.</summary>
    public static string? IpOfHarmonyPath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;
        int i = path.LastIndexOf('\\');
        if (i < 0 || i == path.Length - 1) return null;
        string tail = path[(i + 1)..].Trim();
        return IPAddress.TryParse(tail, out var a) && a.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork && tail.Count(c => c == '.') == 3 ? tail : null;
    }

    public static string? DriverOfHarmonyPath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;
        int bang = path.IndexOf('!');
        string rest = bang >= 0 ? path[(bang + 1)..] : path;
        int bs = rest.IndexOf('\\');
        string d = bs >= 0 ? rest[..bs] : rest;
        return string.IsNullOrWhiteSpace(d) ? null : d;
    }

    static readonly object Gate = new();
    static RsLinxConfig? _current;
    static Func<RsLinxConfig>? _loader;

    /// <summary>Test hook: replaces the registry reader.</summary>
    public static void SetLoaderForTest(Func<RsLinxConfig>? loader) { lock (Gate) { _loader = loader; _current = null; } }

    /// <summary>Cached read. Call Refresh() to read again (the RSLinx topic list can change while Studio 500 runs).</summary>
    public static RsLinxConfig Current { get { lock (Gate) { return _current ??= (_loader ?? ReadRegistry)(); } } }

    public static RsLinxConfig Refresh() { lock (Gate) { _current = null; } return Current; }

    public static RsLinxConfig ReadRegistry()
    {
        if (!OperatingSystem.IsWindows()) return new RsLinxConfig { Unavailable = "RSLinx Classic is a Windows program. This computer is not Windows." };
        return ReadRegistryWindows();
    }

    [SupportedOSPlatform("windows")]
    static RsLinxConfig ReadRegistryWindows()
    {
        try
        {
            using var hklm = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry32);
            using var root = hklm.OpenSubKey(@"SOFTWARE\Rockwell Software\RSLinx");
            if (root is null) return new RsLinxConfig { Unavailable = "RSLinx Classic is not installed on this computer (no RSLinx key in the registry)." };
            string? ver = null, edition = null;
            using (var lv = root.OpenSubKey("Last Version"))
            {
                ver = lv?.GetValue("Base Version") as string;
                edition = lv?.GetValue("Installation Version") as string;
            }
            var topics = new List<RsLinxTopic>();
            using (var proj = root.OpenSubKey(@"Project\Default"))
            {
                foreach (var name in proj?.GetSubKeyNames() ?? [])
                {
                    using var t = proj!.OpenSubKey(name);
                    string hp = t?.GetValue("HarmonyPath") as string ?? "";
                    string? plc = t?.GetValue("PlcType") is int pt ? pt.ToString() : null;
                    topics.Add(new RsLinxTopic(name, hp, DriverOfHarmonyPath(hp) ?? "", IpOfHarmonyPath(hp), plc));
                }
            }
            topics.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
            return new RsLinxConfig { InstalledVersion = ver, InstallationVersionText = edition, Topics = topics };
        }
        catch (Exception ex)
        {
            return new RsLinxConfig { Unavailable = "Could not read the RSLinx configuration: " + ex.Message };
        }
    }
}
