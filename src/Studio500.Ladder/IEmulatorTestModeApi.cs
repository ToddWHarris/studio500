// Copyright (c) Bartlow Enterprises. All rights reserved.
// Contract for emulator admin test-mode, step-through, and HMI simulation calls.
// 127.0.0.1 admin HTTP only. Never a PCCC frame. The adapter uses only the paths
// and bodies in docs/machine-sim-host-api-notes.md section 14.

namespace Studio500.Ladder;

public enum EmulatorTestModeKind
{
    Program,
    Run,
    TestContinuous,
    TestSingleScan,
}

public sealed record EmulatorTestModeStatus(
    string? Mode,
    string? TestModeNote,
    int? CurrentFile,
    int? CurrentRung,
    bool BreakpointHit,
    string? Raw,
    string? DebugMode = null,
    int? S21 = null,
    bool? Run = null);

public sealed record EmulatorTestModeResult(bool Ok, bool Published, string Message, string? Body = null)
{
    public static EmulatorTestModeResult NotPublished(string endpoint, string purpose) =>
        new(false, false, "Emulator test-mode API is not published yet. Needed: " + endpoint + " (" + purpose + ").");

    public static EmulatorTestModeResult Done(string message, string? body = null) =>
        new(true, true, message, body);

    public static EmulatorTestModeResult Failed(string message, string? body = null) =>
        new(false, true, message, body);
}

/// <summary>Logic and Machine Sim call this for test modes, step-through extras, and HMI simulation writes.
/// The adapter is the only place that knows the admin paths from section 14.</summary>
public interface IEmulatorTestModeApi
{
    bool EndpointsPublished { get; }

    Task<EmulatorTestModeStatus?> GetStatus(CancellationToken ct = default);
    Task<EmulatorTestModeResult> SetMode(EmulatorTestModeKind mode, CancellationToken ct = default);
    Task<EmulatorTestModeResult> SingleScan(CancellationToken ct = default);
    Task<EmulatorTestModeResult> RungStep(CancellationToken ct = default);
    Task<EmulatorTestModeResult> RunToBreakpoint(CancellationToken ct = default);
    Task<EmulatorTestModeResult> RunToBreakpoint(int? scans, CancellationToken ct = default);
    Task<EmulatorTestModeResult> SetBreakpoints(IReadOnlyList<(int File, int Rung)> rungs, IReadOnlyList<string> addresses, CancellationToken ct = default);
    Task<EmulatorTestModeResult> SetRungBreakpoints(IReadOnlyList<(int File, int Rung)> rungs, CancellationToken ct = default);
    Task<EmulatorTestModeResult> SetBitBreakpoints(IReadOnlyList<string> addresses, CancellationToken ct = default);
    Task<EmulatorTestModeResult> ClearBreakpoints(CancellationToken ct = default);
    Task<EmulatorTestModeResult> HmiWrite(string address, object value, CancellationToken ct = default);
}
