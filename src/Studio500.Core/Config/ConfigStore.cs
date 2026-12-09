// Copyright (c) Bartlow Enterprises. All rights reserved.

using System.Text.Json;
using System.Text.Json.Serialization;

namespace Studio500.Core.Config;

/// <summary>Loads, saves and validates per-project JSON config files.</summary>
public static class ConfigStore
{
    public static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        PropertyNameCaseInsensitive = true,
    };

    /// <summary>Browse name of the per-machine connection-status object. Tags may not use it.</summary>
    public const string ReservedMachineChildName = "Diagnostics";

    public static ProjectConfig Load(string path)
    {
        string json = File.ReadAllText(path);
        ProjectConfig? cfg = JsonSerializer.Deserialize<ProjectConfig>(json, JsonOptions);
        return cfg ?? throw new InvalidDataException($"Config file is empty: {path}");
    }

    /// <summary>Writes to a temp file and then replaces the target, so a watcher never sees half a file.</summary>
    public static void Save(ProjectConfig cfg, string path)
    {
        string json = JsonSerializer.Serialize(cfg, JsonOptions);
        string full = System.IO.Path.GetFullPath(path);
        string tmp = full + ".tmp";
        File.WriteAllText(tmp, json);
        File.Move(tmp, full, overwrite: true);
    }

    /// <summary>Resolves a path from the config relative to the config file's folder.</summary>
    public static string ResolveRelative(string configPath, string value)
    {
        if (System.IO.Path.IsPathRooted(value))
        {
            return value;
        }
        string dir = System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(configPath)) ?? ".";
        return System.IO.Path.GetFullPath(System.IO.Path.Combine(dir, value));
    }

    /// <summary>Returns a list of problems. Empty means valid.</summary>
    public static List<string> Validate(ProjectConfig cfg)
    {
        var errors = new List<string>();
        if (!IsSafeName(cfg.ProjectName))
        {
            errors.Add("projectName is required and may use letters, digits, '_', '-' and '.'.");
        }
        if (string.IsNullOrWhiteSpace(cfg.Server.UsersFile))
        {
            errors.Add("server.usersFile must not be empty.");
        }
        if (string.IsNullOrWhiteSpace(cfg.Server.AuditLogDirectory))
        {
            errors.Add("server.auditLogDirectory must not be empty.");
        }
        if (!Uri.TryCreate(cfg.Server.ResolvedEndpointUrl(), UriKind.Absolute, out Uri? uri) || uri.Scheme != "opc.tcp")
        {
            errors.Add($"server.endpointUrl must be an opc.tcp:// URL: '{cfg.Server.EndpointUrl}'.");
        }
        if (!ListenBind.TryParse(cfg.Server.ListenAddress, out _, out string? listenError) && listenError is not null)
        {
            errors.Add(listenError);
        }
        else if (!string.IsNullOrWhiteSpace(cfg.Server.ListenAddress))
        {
            try
            {
                _ = new Uri(cfg.Server.ResolvedListenUrl());
            }
            catch (Exception ex) when (ex is UriFormatException or ArgumentException)
            {
                errors.Add($"server.listenAddress '{cfg.Server.ListenAddress}' cannot be combined with endpointUrl '{cfg.Server.EndpointUrl}': {ex.Message}");
            }
        }

        var machineNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (MachineConfig m in cfg.Machines)
        {
            string where = $"machine '{m.Name}'";
            if (!IsSafeName(m.Name))
            {
                errors.Add($"{where}: name is required and may use letters, digits, '_', '-' and '.'.");
            }
            else if (!machineNames.Add(m.Name))
            {
                errors.Add($"{where}: duplicate machine name.");
            }
            bool viaRsLinx = Studio500.Core.Plc.CommsPath.IsRsLinx(m.Comms);
            if (!string.IsNullOrWhiteSpace(m.Comms) && !Studio500.Core.Plc.CommsPath.Accepted.Contains(m.Comms.Trim(), StringComparer.OrdinalIgnoreCase))
            {
                errors.Add($"{where}: comms '{m.Comms}' must be \"native\" or \"rslinx-opcda\".");
            }
            if (viaRsLinx && string.IsNullOrWhiteSpace(m.RsLinxTopic))
            {
                errors.Add($"{where}: comms rslinx-opcda needs rsLinxTopic (a topic configured in RSLinx Classic).");
            }
            if (string.IsNullOrWhiteSpace(m.PlcIp))
            {
                // The RSLinx path takes the PLC from the RSLinx topic, so plcIp is optional there.
                if (!viaRsLinx) errors.Add($"{where}: plcIp is required.");
            }
            else if (Uri.CheckHostName(m.PlcIp) == UriHostNameType.Unknown)
            {
                errors.Add($"{where}: plcIp '{m.PlcIp}' is not a valid IP address or host name.");
            }
            if (m.Port is < 1 or > 65535)
            {
                errors.Add($"{where}: port must be 1 to 65535.");
            }
            if (m.PollIntervalMs < 50)
            {
                errors.Add($"{where}: pollIntervalMs must be at least 50.");
            }
            if (m.TimeoutMs < 100)
            {
                errors.Add($"{where}: timeoutMs must be at least 100.");
            }

            var tagNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (TagConfig t in m.Tags)
            {
                if (!IsSafeName(t.BrowseName))
                {
                    errors.Add($"{where}, tag '{t.BrowseName}': browseName is required and may use letters, digits, '_', '-' and '.'.");
                }
                else if (string.Equals(t.BrowseName, ReservedMachineChildName, StringComparison.OrdinalIgnoreCase))
                {
                    errors.Add($"{where}, tag '{t.BrowseName}': '{ReservedMachineChildName}' is reserved for the per-machine status object.");
                }
                else if (!tagNames.Add(t.BrowseName))
                {
                    errors.Add($"{where}, tag '{t.BrowseName}': duplicate browse name.");
                }
                string? tagError = Plc.PcccAddress.ValidateTag(t);
                if (tagError != null)
                {
                    errors.Add($"{where}, tag '{t.BrowseName}': {tagError}");
                }
                else if (t.Writable && Plc.MicroLogixWriter.CheckWritable(t) is string writeError)
                {
                    errors.Add($"{where}, {writeError}");
                }
                if (t.MinValue is not null || t.MaxValue is not null)
                {
                    if (t.DataType != TagDataType.INT16)
                    {
                        errors.Add($"{where}, tag '{t.BrowseName}': minValue and maxValue apply to INT16 tags only.");
                    }
                    int min = t.MinValue ?? short.MinValue, max = t.MaxValue ?? short.MaxValue;
                    if (min < short.MinValue || max > short.MaxValue || min > max)
                    {
                        errors.Add($"{where}, tag '{t.BrowseName}': minValue and maxValue must be within -32768 to 32767 and minValue <= maxValue.");
                    }
                }
            }
        }
        errors.AddRange(TopicPolicy.Validate(cfg));
        return errors;
    }

    public static bool IsSafeName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Length > 64)
        {
            return false;
        }
        foreach (char c in name)
        {
            if (!(char.IsAsciiLetterOrDigit(c) || c is '_' or '-' or '.'))
            {
                return false;
            }
        }
        return true;
    }
}
