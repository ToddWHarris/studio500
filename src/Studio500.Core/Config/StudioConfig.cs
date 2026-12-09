// Copyright (c) Bartlow Enterprises. All rights reserved.
// Per-project configuration for the OPC UA server. Everything about a
// machine (IP, port, path, timing, tag map) lives in the JSON file. Nothing is
// hard-coded in the server.

using System.Text.Json.Serialization;

namespace Studio500.Core.Config;

/// <summary>Root of a per-project config file.</summary>
public sealed class ProjectConfig
{
    /// <summary>Project name. Becomes the top folder under Objects.</summary>
    public string ProjectName { get; set; } = "";

    /// <summary>Free text notes. Ignored by the server.</summary>
    public string? Notes { get; set; }

    public ServerSettings Server { get; set; } = new();

    public List<MachineConfig> Machines { get; set; } = new();

    /// <summary>
    /// Topics (Studio 500 Dec 2026). A Topic names the PLC addresses that outside OPC UA clients can see on one machine.
    /// Outside clients are read-only unless a Topic item grants write (and the server's write policy allows it).
    /// No Topics in the file: the machine tag maps are published as before (see <see cref="TopicPolicy"/>).
    /// </summary>
    public List<TopicConfig> Topics { get; set; } = new();
}

/// <summary>A named set of PLC addresses published to outside OPC UA clients for one machine.</summary>
public sealed class TopicConfig
{
    /// <summary>Topic name. Becomes a folder under the machine in the OPC UA address space.</summary>
    public string Name { get; set; } = "";

    /// <summary>Machine (PLC) name from the machines list that this Topic reads.</summary>
    public string Machine { get; set; } = "";

    public string? Description { get; set; }

    public List<TopicItem> Items { get; set; } = new();
}

/// <summary>One address in a Topic.</summary>
public sealed class TopicItem
{
    /// <summary>RSLinx-style address, for example N7:0, B3:0/5, T4:0.PRE, F8:0, I:0/3.</summary>
    public string Address { get; set; } = "";

    /// <summary>Name outside clients see. Empty: made from the address (N7:0 becomes N7_0).</summary>
    public string? Name { get; set; }

    public string? Description { get; set; }

    /// <summary>Count of consecutive INT16 words (arrays). 1 for a single value.</summary>
    public int Count { get; set; } = 1;

    /// <summary>Grants outside clients write on this one address. Default false (read-only).
    /// Writes still need server.writesEnabled, the server's write policy and an Operator user.</summary>
    public bool Write { get; set; }

    public int? MinValue { get; set; }

    public int? MaxValue { get; set; }
}

/// <summary>OPC UA server settings.</summary>
public sealed class ServerSettings
{
    /// <summary>Advertised OPC UA URL. {hostname} expands at startup to this machine's DNS name.
    /// Use a resolvable host name for certificate name validation, not 0.0.0.0.
    /// The socket bind uses ListenAddress when that is set; otherwise the host in this URL.</summary>
    public string EndpointUrl { get; set; } = "opc.tcp://{hostname}:4840/Studio500";

    public string ResolvedEndpointUrl() => EndpointUrl.Replace("{hostname}", System.Net.Dns.GetHostName(), StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// IP address the OPC UA stack binds. Empty: bind using the host in EndpointUrl
    /// (legacy). A literal unicast IP otherwise. 0.0.0.0 and [::] are refused.
    /// 127.0.0.1 or ::1 bind loopback only. Same meaning on Windows and Linux.
    /// </summary>
    public string? ListenAddress { get; set; }

    public string ResolvedListenUrl() => ListenBind.ResolvedUrl(this);

    /// <summary>
    /// When true, the server also offers SecurityPolicy None. Local bench test
    /// only. Default false.
    /// </summary>
    public bool AllowInsecureForLocalTest { get; set; }

    /// <summary>
    /// When true, the server trusts any client certificate it has not seen
    /// before. Local bench test only. Default false: move the client's .der from
    /// pki/rejected/certs to pki/trusted/certs instead.
    /// </summary>
    public bool AutoAcceptClientCertificatesForLocalTest { get; set; }

    /// <summary>Certificate store root, relative to the config file folder unless absolute.</summary>
    public string PkiRoot { get; set; } = "pki";

    /// <summary>Extra DNS names or IP addresses for the server certificate, on top of this
    /// PC's host name and current IPv4 addresses. Used only by --regenerate-cert and the
    /// setup app's Regenerate certificate button. Example: ["studio500-opc.example.com"].</summary>
    public List<string> CertificateExtraDomains { get; set; } = new();

    /// <summary>Log folder, relative to the config file folder unless absolute.</summary>
    public string LogDirectory { get; set; } = "logs";

    /// <summary>Rolling log: max bytes per file before rolling to a new file.</summary>
    public long LogMaxFileBytes { get; set; } = 10 * 1024 * 1024;

    /// <summary>Rolling log: number of files to keep.</summary>
    public int LogMaxFiles { get; set; } = 10;

    /// <summary>When true, the server restarts its address space when this config file changes.</summary>
    public bool WatchConfigFile { get; set; } = true;

    /// <summary>
    /// Master switch for OPC UA writes. Default false: every node is read-only.
    /// When true, a node is writable only if its tag is marked writable, is on
    /// the server's hard whitelist (Plc.WritePolicy) and the session's user has
    /// the Operator role.
    /// </summary>
    public bool WritesEnabled { get; set; }

    /// <summary>User file (hashed passwords and roles), relative to the config file folder unless absolute.</summary>
    public string UsersFile { get; set; } = "users.json";

    /// <summary>Folder for the append-only write audit log (writes-YYYYMMDD.csv), relative to the config file folder unless absolute.</summary>
    public string AuditLogDirectory { get; set; } = "logs";

    /// <summary>Log only PLC writes and commands (not reads or polling) to a small rolling file. Set false to turn it off.</summary>
    public bool WriteLogEnabled { get; set; } = true;

    /// <summary>Folder for studio500-plc-writes.log, relative to the config file folder unless absolute. Empty uses the temp directory.</summary>
    public string? WriteLogDirectory { get; set; }

    /// <summary>Rolling write-log file size in bytes (about 1 MB).</summary>
    public int WriteLogMaxBytes { get; set; } = 1_000_000;

    /// <summary>Number of write-log files to keep (current plus rollovers).</summary>
    public int WriteLogMaxFiles { get; set; } = 4;
}

/// <summary>One PLC (one machine).</summary>
public sealed class MachineConfig
{
    /// <summary>Machine name. Becomes a folder under the project folder.</summary>
    public string Name { get; set; } = "";

    public bool Enabled { get; set; } = true;

    /// <summary>PLC IP address or host name. Set per project. Never hard-coded.</summary>
    public string PlcIp { get; set; } = "";

    /// <summary>EtherNet/IP TCP port. Default 44818.</summary>
    public int Port { get; set; } = 44818;

    /// <summary>
    /// Optional libplctag routing path. Leave empty for a MicroLogix 1400 on the
    /// local Ethernet. Only needed for DH+ bridging.
    /// </summary>
    public string? Path { get; set; }

    /// <summary>Poll interval in milliseconds.</summary>
    public int PollIntervalMs { get; set; } = 1000;

    /// <summary>Per-request timeout in milliseconds.</summary>
    public int TimeoutMs { get; set; } = 2000;

    /// <summary>Longest wait between reconnect attempts after a comms failure.</summary>
    public int MaxBackoffMs { get; set; } = 30000;

    public List<TagConfig> Tags { get; set; } = new();

    /// <summary>
    /// Comms path: "native" (default, our own EtherNet/IP stack) or "rslinx-opcda" (RSLinx Classic OPC DA, Windows only).
    /// Missing or unknown (including the value older builds wrote) means "native". See CommsPath.
    /// </summary>
    public string? Comms { get; set; }

    /// <summary>RSLinx Classic topic name for the rslinx-opcda path. Must be a topic configured in RSLinx; never invented.</summary>
    public string? RsLinxTopic { get; set; }
}

/// <summary>One entry in a machine's tag map.</summary>
public sealed class TagConfig
{
    /// <summary>OPC UA browse name.</summary>
    public string BrowseName { get; set; } = "";

    /// <summary>MicroLogix data-file address, for example N7:0, F8:0, B3:0/0.</summary>
    public string Address { get; set; } = "";

    [JsonConverter(typeof(JsonStringEnumConverter<TagDataType>))]
    public TagDataType DataType { get; set; } = TagDataType.INT16;

    /// <summary>Element count for INT16_ARRAY. Ignored for other types.</summary>
    public int Count { get; set; } = 1;

    public string? Description { get; set; }

    /// <summary>
    /// Allows writes to this tag. Default false. Only INT16 words in N or B
    /// files and BOOL bits in B files may be writable (checked by
    /// ConfigStore.Validate). Used by the console client's plc-write command
    /// (with --confirm-write) and by the OPC UA server, which also requires
    /// server.writesEnabled, its hard address whitelist and an Operator user.
    /// The setup app shows it but cannot change it.
    /// </summary>
    public bool Writable { get; set; }

    /// <summary>Optional lowest value an INT16 write may set. Default -32768.</summary>
    public int? MinValue { get; set; }

    /// <summary>Optional highest value an INT16 write may set. Default 32767.</summary>
    public int? MaxValue { get; set; }

    /// <summary>Runtime only, never saved: the Topic this published tag came from (null for a plain tag map entry).</summary>
    [JsonIgnore]
    public string? Topic { get; set; }

    /// <summary>Runtime key inside a machine: the browse name, or Topic/browse name for a Topic item.</summary>
    [JsonIgnore]
    public string NodeKey => Topic is null ? BrowseName : Topic + "/" + BrowseName;
}

/// <summary>Supported data types.</summary>
public enum TagDataType
{
    /// <summary>One 16-bit word (N, B, S, I, O files).</summary>
    INT16,
    /// <summary>One 32-bit float (F file).</summary>
    FLOAT32,
    /// <summary>One bit, written as file:element/bit, for example B3:0/0.</summary>
    BOOL,
    /// <summary>Contiguous 16-bit words starting at Address, Count elements.</summary>
    INT16_ARRAY,
}
