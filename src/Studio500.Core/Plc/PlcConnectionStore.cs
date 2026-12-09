// Copyright (c) Bartlow Enterprises. All rights reserved.
// Saved RSLinx-style communications list: configured EtherNet/IP drivers and
// their station/IP entries. Stored as local JSON (not OneDrive). This type
// never invents devices and never enables writes to a new IP. Write permission
// stays in PlcWriteSwitch (the configured PLC write allowlist; loopback is for emulator tests).
using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using Studio500.Core.Config;

using Studio500.Core.Plc.OpcDa;

namespace Studio500.Core.Plc;

public sealed class PlcStation
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Ip { get; set; } = "";
    public int Port { get; set; } = 44818;
    public string ProcessorType { get; set; } = "ML1100";
    public string? TagMapFile { get; set; }
    public string? Notes { get; set; }

    /// <summary>Comms path: null or "native" = our own EtherNet/IP stack; "rslinx-opcda" = RSLinx Classic OPC DA (Windows). See CommsPath.</summary>
    public string? Comms { get; set; }

    /// <summary>RSLinx Classic topic for the rslinx-opcda path. Ip is filled from the topic's own RSLinx path.</summary>
    public string? RsLinxTopic { get; set; }

    public bool IsRsLinx => CommsPath.IsRsLinx(Comms);
}

public sealed class PlcDriver
{
    /// <summary>RSLinx Classic "Ethernet/IP driver (AB_ETHIP-x)" (1747-RM001G-EN-P App. A p. A-18; 1761-UM006E-EN-P p. 3-5).
    /// Our auto browse: List Identity over UDP on the chosen interface only (NetworkBrowse).</summary>
    public const string EtherNetIp = "EtherNet/IP Driver";
    /// <summary>RSLinx Classic "Ethernet devices" driver, default name AB_ETH-1, station mapping by Host Name
    /// (1761-UM006E-EN-P pp. 3-5 to 3-7). Our manual browse: unicast TCP List Identity, then Register Session.</summary>
    public const string EthernetDevices = "Ethernet devices";
    public static readonly string[] Types = [EtherNetIp, EthernetDevices];
    public const int MaxNameLength = 15;

    public string Id { get; set; } = "";
    public string Name { get; set; } = "AB_ETHIP-1";
    public string Type { get; set; } = EtherNetIp;
    public List<PlcStation> Stations { get; set; } = new();
    /// <summary>EtherNet/IP Driver auto browse. Null (or no interface) means browse is off; there is no default interface.</summary>
    public BrowseSettings? Browse { get; set; }
}

public sealed class PlcConnectionFile
{
    public int Version { get; set; } = 1;
    /// <summary>Id of the station selected as the OPC server / editor target.</summary>
    public string? SelectedId { get; set; }
    public List<PlcDriver> Drivers { get; set; } = new();
    /// <summary>Browse exclude list. Default: blockIps in plc-access.json (shipped empty); editable. Excluded
    /// addresses are never contacted by a browse and their replies are dropped. Missing in an older file: the default is used.</summary>
    public List<string>? BrowseExclude { get; set; } = new(NetworkBrowse.ShippedExclude);
}

public sealed record StationStatus(string StationId, bool Ok, string Text, ushort? StatusWord = null);

public static class PlcConnectionStore
{
    public const string FileName = "plc-connections.json";
    public const string SeedBenchId = "bench-ml1100";
    public const string SeedEmulatorId = "emulator-127";
    public const string SeedDriverId = "ethip-1";
    public static readonly string[] ProcessorTypes = ["ML1100", "ML1400"];

    public static readonly string[] Aliases = ["bench", "emulator", "plc"];

    /// <summary>The per-user config folder (same folder as settings.json and plc-access.json).</summary>
    public static string UserConfigDir() => Path.GetDirectoryName(Studio500.Core.Studio.ProjectsFolder.SettingsPath()) ?? ".";

    /// <summary>Default location of the communications list: plc-connections.json in the per-user config folder.</summary>
    public static string UserPath() => Path.GetFullPath(Path.Combine(UserConfigDir(), FileName));

    /// <summary>Marker written next to the per-user file after the one-time migration, so it never runs twice.</summary>
    public const string MigratedMarker = "plc-connections.json.migrated";

    /// <summary>
    /// Where the communications list lives. STUDIO500_CONNECTIONS_FILE wins, then an explicit configDir, then the
    /// per-user config folder. If the per-user file is missing and a list exists at an old location (a config folder
    /// next to the working directory or the program, or the STUDIO500_CONFIG folder), it is copied there once; the old
    /// file is left untouched. If the copy cannot be made the old file is used.
    /// </summary>
    public static string ResolvePath(string? configDir = null)
    {
        var env = Studio500.Core.LegacyNames.GetEnv("STUDIO500_CONNECTIONS_FILE");
        if (!string.IsNullOrWhiteSpace(env)) return Path.GetFullPath(env);
        if (!string.IsNullOrWhiteSpace(configDir))
        {
            var p = Path.GetFullPath(Path.Combine(configDir, FileName));
            if (File.Exists(p) || Directory.Exists(configDir)) return p;
        }
        var user = UserPath();
        if (File.Exists(user)) return user;
        if (File.Exists(Path.Combine(UserConfigDir(), MigratedMarker))) return user;   // migrated before: never look at the old places again
        var old = LegacyCandidates().FirstOrDefault(File.Exists);
        if (old is null) return user;
        return TryMigrate(old, user) ? user : old;
    }

    /// <summary>One-time, non-destructive copy of an old-location list into the per-user folder. False when it was not copied.</summary>
    public static bool TryMigrate(string oldPath, string userPath)
    {
        try
        {
            var dir = Path.GetDirectoryName(userPath) ?? ".";
            var marker = Path.Combine(dir, MigratedMarker);
            if (File.Exists(marker) || File.Exists(userPath)) return File.Exists(userPath);
            Directory.CreateDirectory(dir);
            File.Copy(oldPath, userPath, overwrite: false);
            File.WriteAllText(marker, "Copied once from " + Path.GetFullPath(oldPath) + ". The old file was left in place and is no longer read.\n");
            return true;
        }
        catch { return false; }
    }

    /// <summary>Old places the list used to be read from (before it moved to the per-user config folder).</summary>
    public static IEnumerable<string> LegacyCandidates()
    {
        string cwd = Directory.GetCurrentDirectory();
        yield return Path.GetFullPath(Path.Combine(cwd, "config", FileName));
        yield return Path.GetFullPath(Path.Combine(cwd, FileName));
        var bin = AppContext.BaseDirectory;
        yield return Path.GetFullPath(Path.Combine(bin, "config", FileName));
        yield return Path.GetFullPath(Path.Combine(bin, "..", "..", "..", "..", "config", FileName));
        var cfg = EditorConfigDir();
        if (cfg is not null) yield return Path.Combine(cfg, FileName);
    }

    static string? EditorConfigDir()
    {
        var env = Studio500.Core.LegacyNames.GetEnv("STUDIO500_CONFIG");
        if (!string.IsNullOrWhiteSpace(env)) return Path.GetDirectoryName(Path.GetFullPath(env));
        return null;
    }

    public static PlcConnectionFile Seed()
    {
        var bench = new PlcStation
        {
            Id = SeedBenchId,
            Name = "Example PLC 192.0.2.10",
            Ip = "192.0.2.10", // placeholder; set it to your own PLC address
            Port = 44818,
            ProcessorType = "ML1100",
            TagMapFile = null,
            Notes = "Example PLC entry. Set the address to your own PLC. Writes stay gated by the PLC write allowlist, login, confirm, and the write log."
        };
        var emu = new PlcStation
        {
            Id = SeedEmulatorId,
            Name = "Emulator 127.0.0.1",
            Ip = "127.0.0.1",
            Port = 44818,
            ProcessorType = "ML1100",
            TagMapFile = null,
            Notes = "Loopback ML1100 emulator. Not a real PLC."
        };
        return new PlcConnectionFile
        {
            Version = 1,
            BrowseExclude = new(NetworkBrowse.ShippedExclude),
            SelectedId = SeedEmulatorId,
            Drivers =
            [
                new PlcDriver
                {
                    Id = SeedDriverId,
                    Name = "AB_ETHIP-1",
                    Type = PlcDriver.EtherNetIp,
                    Stations = [bench, emu]
                }
            ]
        };
    }

    public static PlcConnectionFile LoadOrSeed(string? path = null)
    {
        path ??= ResolvePath();
        if (!File.Exists(path))
        {
            var seed = Seed();
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path) ?? ".");
                Save(seed, path);
            }
            catch { /* still return the seed in memory */ }
            return seed;
        }
        var json = File.ReadAllText(path);
        var file = JsonSerializer.Deserialize<PlcConnectionFile>(json, ConfigStore.JsonOptions) ?? Seed();
        if (file.Drivers.Count == 0) file.Drivers = Seed().Drivers;
        if (string.IsNullOrWhiteSpace(file.SelectedId) || FindStation(file, file.SelectedId) is null)
            file.SelectedId = FindStation(file, SeedEmulatorId) is not null ? SeedEmulatorId : FirstStation(file)?.Id;
        NetworkBrowse.EnsureShippedExclude(file);
        return file;
    }

    public static void Save(PlcConnectionFile file, string? path = null)
    {
        path ??= ResolvePath();
        NetworkBrowse.EnsureShippedExclude(file);
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path)) ?? ".");
        var json = JsonSerializer.Serialize(file, ConfigStore.JsonOptions);
        var header =
            "// Studio 500 communications list (RSLinx-style EtherNet/IP driver + station/IP entries).\n" +
            "// Local file only (not OneDrive). Do not invent devices; add stations by IP.\n" +
            "// Writes stay per IP in PlcWriteSwitch: only addresses on the PLC write allowlist (allowedWriteIps in plc-access.json).\n" +
            "// New stations are read-only. This file does not grant write permission.\n" +
            "// browseExclude: never contacted by Device Browser browse (default: blockIps in plc-access.json, shipped empty; editable).\n";
        var full = Path.GetFullPath(path);
        var tmp = full + ".tmp";
        File.WriteAllText(tmp, header + json);
        File.Move(tmp, full, overwrite: true);
    }

    public static IEnumerable<PlcStation> AllStations(PlcConnectionFile file) =>
        file.Drivers.SelectMany(d => d.Stations);

    public static PlcStation? FirstStation(PlcConnectionFile file) => AllStations(file).FirstOrDefault();

    public static PlcStation? FindStation(PlcConnectionFile file, string? idOrAlias)
    {
        if (string.IsNullOrWhiteSpace(idOrAlias)) return null;
        var key = idOrAlias.Trim();
        if (key is "bench" or "plc") key = SeedBenchId;
        else if (key is "emulator" or "emu") key = SeedEmulatorId;
        return AllStations(file).FirstOrDefault(s =>
            string.Equals(s.Id, key, StringComparison.OrdinalIgnoreCase)
            || string.Equals(s.Name, idOrAlias.Trim(), StringComparison.OrdinalIgnoreCase));
    }

    public static PlcDriver? FindDriverOf(PlcConnectionFile file, string stationId) =>
        file.Drivers.FirstOrDefault(d => d.Stations.Any(s => s.Id == stationId));

    public static PlcStation? Selected(PlcConnectionFile file) => FindStation(file, file.SelectedId) ?? FirstStation(file);

    public static void Select(PlcConnectionFile file, string stationId)
    {
        if (FindStation(file, stationId) is not PlcStation st) throw new ArgumentException("Unknown station " + stationId);
        if (NetworkBrowse.IsExcluded(file, st.Ip)) throw new ExcludedAddressException(NetworkBrowse.TryIp(st.Ip, out var a) ? a.ToString() : st.Ip);
        file.SelectedId = FindStation(file, stationId)!.Id;
    }

    /// <summary>True when this station's IP is on the configured PLC write allowlist. New entries never become writable through this list.</summary>
    public static bool IsBenchWriteTarget(PlcStation s) => PlcWriteSwitch.IsBench(s.Ip);

    public static string WritePolicyText(PlcStation s) =>
        s.IsRsLinx
            ? "Comms path: " + CommsPath.RsLinxLabel + ", topic [" + s.RsLinxTopic + "]. Read-only in this build: writes are not sent through RSLinx."
        : IsBenchWriteTarget(s)
            ? "On the PLC write allowlist (" + s.Ip + "): writes still need a confirm dialog and go to the write log."
            : PlcWriteSwitch.IsLoopback(s.Ip)
                ? "Loopback: used for emulator tests. Other IPs stay read-only unless on the PLC write allowlist."
                : "Read-only. Writes are allowed only to addresses on the PLC write allowlist (allowedWriteIps in plc-access.json). This entry cannot enable writes.";

    public static string? ValidateStation(PlcStation s, IEnumerable<PlcStation>? siblings = null)
    {
        if (string.IsNullOrWhiteSpace(s.Name)) return "Enter a station name.";
        if (ValidateIp(s.Ip) is string ipErr) return ipErr;
        if (s.Port is < 1 or > 65535) return "Port must be 1 to 65535 (default 44818).";
        if (!ProcessorTypes.Contains(s.ProcessorType, StringComparer.OrdinalIgnoreCase)
            && !string.IsNullOrWhiteSpace(s.ProcessorType))
            return "Processor type must be ML1100 or ML1400 (do not invent a type).";
        if (string.IsNullOrWhiteSpace(s.ProcessorType)) s.ProcessorType = "ML1100";
        if (siblings is not null
            && siblings.Any(o => !ReferenceEquals(o, s) && o.Id != s.Id
                && string.Equals(o.Ip, s.Ip, StringComparison.OrdinalIgnoreCase) && o.Port == s.Port
                && string.Equals(o.Name, s.Name, StringComparison.OrdinalIgnoreCase)))
            return "A station with that name and address already exists.";
        return null;
    }

    /// <summary>Split a Host Name typed as "host:port" (127.0.0.1:44838) or "[::1]:44838". Returns the host and the port,
    /// or the text unchanged with port null when no port is attached. Error when the port part is not 1 to 65535.</summary>
    public static (string Host, int? Port, string? Error) SplitHostPort(string? text)
    {
        var t = (text ?? "").Trim();
        if (t.Length == 0) return ("", null, null);
        int colon = t.LastIndexOf(':');
        bool bracketed = t.StartsWith('[');
        if (colon <= 0 || (!bracketed && t.IndexOf(':') != colon) || (bracketed && colon < t.IndexOf(']'))) return (t, null, null);
        var host = t[..colon].Trim();
        var portText = t[(colon + 1)..].Trim();
        if (!int.TryParse(portText, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out int port) || port is < 1 or > 65535)
            return (host, null, "Port after the colon must be 1 to 65535 (for example 127.0.0.1:44838).");
        return (host, port, null);
    }

    public static string? ValidateIp(string? ip)
    {
        if (string.IsNullOrWhiteSpace(ip)) return "Enter an IP address.";
        var t = ip.Trim();
        if (t is "0.0.0.0" or "::" or "[::]" or "*") return "PLC address must be a specific host, not 0.0.0.0.";
        if (t.Contains("onedrive", StringComparison.OrdinalIgnoreCase)) return "Use a local IP, not a OneDrive path.";
        if (IPAddress.TryParse(t.Trim('[', ']'), out var addr))
        {
            if (IPAddress.IsLoopback(addr)) return null;
            if (addr.AddressFamily == AddressFamily.InterNetwork
                && addr.Equals(IPAddress.Parse("255.255.255.255")))
                return "Broadcast addresses are not allowed.";
            if (addr.AddressFamily == AddressFamily.InterNetwork
                && addr.GetAddressBytes()[0] >= 224)
                return "Multicast addresses are not allowed.";
            return null;
        }
        return "Enter a valid IPv4 or IPv6 address (not a device name this app invented).";
    }

    public static string? ValidateDriverName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return "Enter a driver name.";
        if (name.Trim().Length > PlcDriver.MaxNameLength)
            return "Driver name is 15 characters at most (RSLinx Classic limit).";
        return null;
    }

    public static string NewStationId() => "station-" + Guid.NewGuid().ToString("N")[..10];
    public static string NewDriverId() => "driver-" + Guid.NewGuid().ToString("N")[..10];

    public static PlcStation Duplicate(PlcStation s) => new()
    {
        Id = NewStationId(),
        Name = NextCopyName(s.Name),
        Ip = s.Ip,
        Port = s.Port,
        ProcessorType = s.ProcessorType,
        TagMapFile = s.TagMapFile,
        Notes = s.Notes,
        Comms = s.Comms,
        RsLinxTopic = s.RsLinxTopic
    };

    static string NextCopyName(string name)
    {
        var baseName = name.EndsWith(" copy", StringComparison.OrdinalIgnoreCase) ? name : name + " copy";
        return baseName;
    }

    /// <summary>Read-only 0xA2 of S2:1 (status file). No writes.</summary>
    public static StationStatus TestConnection(PlcStation station)
    {
        if (station.IsRsLinx)
        {
            // No direct PLC contact on the RSLinx path: ask RSLinx (this starts RSLinx Classic if needed). No PLC item is read.
            if (RsLinxOpcReader.PreflightRefusal(PlcReaders.Connector, RsLinxConfig.Current, station.RsLinxTopic ?? "") is string no)
                return new StationStatus(station.Id, false, no);
            var a = RsLinxAvailability.CheckLive(PlcReaders.Connector, RsLinxConfig.Current);
            return new StationStatus(station.Id, a.Ok, a.Ok ? "OK  " + a.Text + " (no PLC item was read)" : a.Text);
        }
        if (ValidateIp(station.Ip) is string err)
            return new StationStatus(station.Id, false, err);
        if (PlcContactGuard.Refusal(station.Ip) is string refused)
            return new StationStatus(station.Id, false, refused);
        try
        {
            using var c = EnipPcccClient.Connect(station.Ip, station.Port <= 0 ? 44818 : station.Port);
            // Status file S2, type 0x84, element 1 (S:1 processor mode / status).
            var data = c.ReadA2(2, 0x84, 1, 0, 2);
            ushort word = data.Length >= 2 ? (ushort)(data[0] | (data[1] << 8)) : (ushort)0;
            return new StationStatus(station.Id, true, "OK  S:1=0x" + word.ToString("X4") + " (" + ModeText(word) + ")", word);
        }
        catch (Exception ex)
        {
            return new StationStatus(station.Id, false, "Unrecognized or not responding: " + OneLine(ex.Message));
        }
    }

    public static string ModeText(ushort s21)
    {
        return (s21 & 0x1F) switch
        {
            0x01 => ((s21 & 0x20) != 0 ? "Remote Program" : "Program"),
            0x06 => ((s21 & 0x20) != 0 ? "Remote Run" : "Run"),
            0x07 => "Test Continuous Scan",
            0x08 => "Test Single Scan",
            _ => "mode 0x" + (s21 & 0x1F).ToString("X2")
        };
    }

    static string OneLine(string s)
    {
        s = s.Replace('\n', ' ').Replace('\r', ' ').Trim();
        return s.Length > 180 ? s[..177] + "..." : s;
    }

    public static string ResolveTagMap(PlcStation station, string connectionsPath)
        => Studio500.Core.Studio.StationProjectMap.Resolve(station, connectionsPath);
}
