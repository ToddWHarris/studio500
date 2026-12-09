// Copyright (c) Bartlow Enterprises. All rights reserved.

namespace Studio500.Core.Plc;

/// <summary>Result of one read. Value is short, float, bool or short[].</summary>
public sealed record TagReadResult(bool Ok, object? Value, string Status, DateTime SourceTimestampUtc, double ElapsedMs);

/// <summary>Connection state of one machine, as published per machine in the address space.</summary>
public enum MachineState
{
    Starting,
    Connected,
    Disconnected,
    Disabled,
}

public sealed record MachineStatus(MachineState State, string LastError, DateTime? LastGoodReadUtc, double LastPollMs, int ConsecutiveFailures);
