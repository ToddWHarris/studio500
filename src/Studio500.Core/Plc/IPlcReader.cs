// Copyright (c) Bartlow Enterprises. All rights reserved.
// Comms path abstraction (ET: "Should be able to use RSLinx Classic with Studio 500 on windows
// as an alternative to our own OPC server"). Two read paths share these interfaces:
//   CommsPath.Native     our own EtherNet/IP PCCC stack (MicroLogixReader, libplctag), the default everywhere
//   CommsPath.RsLinxOpcDa RSLinx Classic OPC DA on Windows (RsLinxOpcReader), items written as [Topic]N7:0
// Readers never write. The RSLinx write path is separate (RsLinxOpcReader.WriteAsync) and goes through WritePolicy and
// PlcWriteSwitch, exactly like the server's own write path.
using Studio500.Core.Config;
using Studio500.Core.Plc.OpcDa;
using Microsoft.Extensions.Logging;

namespace Studio500.Core.Plc;

/// <summary>Reads one tag map entry. Never throws for PLC errors; returns Ok=false with the status text.</summary>
public interface IPlcTagReader : IDisposable
{
    /// <summary>Human text for logs and status lines, for example a PLC IP or RSLinx [BENCH_R0].</summary>
    string Gateway { get; }
    Task<TagReadResult> ReadAsync(TagConfig tag, CancellationToken ct);
    /// <summary>Drops the connection so the next read opens a new one (used after comms failures).</summary>
    void Reset();
}

/// <summary>Raw 16-bit word reads used by the Logic online monitor (OnlinePollPlan).</summary>
public interface IPlcWordReader : IDisposable
{
    string Gateway { get; }
    Task<(bool Ok, short[]? Words, string Status, double Ms)> ReadWordsAsync(string libPlcTagName, int count, CancellationToken ct);
    Task<(bool Ok, short[]? Words, string Status, double Ms)> ReadRecordWordsAsync(string libPlcTagName, int words, CancellationToken ct);
}

/// <summary>The selectable comms path, stored per PLC (PlcStation.Comms) and per server machine (MachineConfig.Comms).</summary>
public static class CommsPath
{
    public const string Native = "native";
    public const string RsLinxOpcDa = "rslinx-opcda";
    public static readonly string[] All = [Native, RsLinxOpcDa];
    /// <summary>Values accepted when reading a file: All plus the value written before the rename.</summary>
    public static readonly string[] Accepted = [Native, RsLinxOpcDa, Studio500.Core.LegacyNames.CommsNative];

    public const string StudioLabel = "Studio 500 OPC Server (ours)";
    public const string RsLinxLabel = "RSLinx Classic (OPC DA)";

    public const string StudioHelp = "Studio 500 talks to the PLC itself (EtherNet/IP, PCCC). Works on Windows and Linux. Default.";
    public const string RsLinxHelp = "Studio 500 reads through RSLinx Classic's OPC DA server on this Windows PC, using an RSLinx topic. "
        + "Needs RSLinx Classic Single Node, OEM or Gateway (Lite has no OPC). Windows only.";

    /// <summary>Null, blank or unknown text means our own path, so old files keep working unchanged.</summary>
    public static string Normalize(string? value)
        => string.Equals(value?.Trim(), RsLinxOpcDa, StringComparison.OrdinalIgnoreCase) ? RsLinxOpcDa : Native;

    public static bool IsRsLinx(string? value) => Normalize(value) == RsLinxOpcDa;

    public static string Label(string? value) => IsRsLinx(value) ? RsLinxLabel : StudioLabel;

    public static string FromLabel(string? label) => label == RsLinxLabel ? RsLinxOpcDa : Native;
}

/// <summary>The comms path chosen for one online session: our own stack (Topic null) or RSLinx Classic through a topic.</summary>
public sealed record CommsRoute(string Path, string? Topic)
{
    public static readonly CommsRoute Native = new(CommsPath.Native, null);
    public bool IsRsLinx => CommsPath.IsRsLinx(Path);
    public static CommsRoute RsLinx(string topic) => new(CommsPath.RsLinxOpcDa, topic);
    public static CommsRoute Of(PlcStation? s) => s is { IsRsLinx: true } ? RsLinx(s.RsLinxTopic ?? "") : Native;
    public string Text => IsRsLinx ? CommsPath.RsLinxLabel + " [" + Topic + "]" : CommsPath.StudioLabel;
}

/// <summary>Picks the reader for a machine by its comms path.</summary>
public static class PlcReaders
{
    /// <summary>Test hook: replaces the Windows COM connector (null = real COM on Windows).</summary>
    public static IOpcDaConnector? ConnectorOverride { get; set; }

    public static IOpcDaConnector Connector => ConnectorOverride ?? OpcDaComConnector.Instance;

    public static IPlcTagReader For(MachineConfig m, ILogger? log = null)
        => CommsPath.IsRsLinx(m.Comms)
            ? new RsLinxOpcReader(m.RsLinxTopic ?? "", Connector, RsLinxConfig.Current, m.TimeoutMs, log)
            : MicroLogixReader.For(m, log);
}
