// Copyright (c) Bartlow Enterprises. All rights reserved.
namespace Studio500Emulator;

public sealed class EmulatorSnapshot
{
    public required string Mode { get; init; }
    public required ushort S21 { get; init; }
    public required ushort FaultCode { get; init; }
    public required bool MajorFault { get; init; }
    public required string ProgramName { get; init; }
    /// <summary>Emulator 1.1.6: "NAME  ·  file  ·  catalog" or "(no program loaded)".</summary>
    public string LoadedProgram { get; init; } = "(no program loaded)";
    public required string Processor { get; init; }
    public required string Endpoint { get; init; }
    public required bool CommsOnline { get; init; }
    public required string? LastClient { get; init; }
    public required DateTime? LastCommsUtc { get; init; }
    public required long Packets { get; init; }
    public required int ScanPeriodMs { get; init; }
    public required double LastScanMs { get; init; }
    public required long ScanCount { get; init; }
    public required bool RunEnabled { get; init; }
    public required ushort Inputs { get; init; }
    public required ushort Outputs { get; init; }
    public required bool ForcesOn { get; init; }
    public required ushort ForcesMask { get; init; }
    public required TimeSpan Uptime { get; init; }
    public required string? LastWrite { get; init; }
    public required DateTime? LastWriteAt { get; init; }
    public required string Admin { get; init; }
    /// <summary>Emulator 1.4.1: eight hex digits of the instance serial, empty on the 1100 model.</summary>
    public string Serial { get; init; } = "";
    public string SerialSource { get; init; } = "";
    public bool SerialGenerated { get; init; }
}

