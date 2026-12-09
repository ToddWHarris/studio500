// Copyright (c) Bartlow Enterprises. All rights reserved.
// Enablement for RSLogix Test modes and Studio 500 step-through extras.
// Emulator identity is serial EMU1 or an EMU / EMU1 / EMULATOR token in the product name.
// IP address and loopback are never used. No PLC frames are built here.
using System.Text.RegularExpressions;
using Studio500.Core.Plc;

namespace Studio500.Ladder;

public static class StepThroughAccess
{
    /// <summary> 7:00 PM: extras stay visible but greyed unless online to the emulator.</summary>
    public const string ExtraLabel = "Studio 500 extra (emulator only)";
    public const string ExtraTooltip = "Studio 500 extra: emulator only";
    /// <summary>RSLogix Test Single Scan / Test Continuous on a real PLC (no PCCC capture of a test-mode change).</summary>
    public const string TestModeNoCaptureTooltip = "No capture yet";

    // Exact Comms > Mode and online-bar text from the owner's RSLogix 500 capture (ML1100, 24 November 2026).
    // DLL string tables in the repo did not contain "Test - Single Scan" or "Test - Continuous".
    public const string MenuTestContinuous = "Test Continuous";
    public const string MenuTestSingleEllipsis = "Test Single ...";
    public const string MenuTestSingleScan = "Test Single Scan";
    public const string MenuTestSingleDot = "Test Single...";
    /// <summary>RSLogix wording (help 215781). Sent only through POST /debug/go-single-scan on the emulator (DF1 path is UNKNOWN).</summary>
    public const string MenuGoSingleScan = "Go Single Scan";

    public const string ExtraRungStep = "Rung Step";
    public const string ExtraRunToBreakpoint = "Run to Breakpoint";
    public const string ExtraBreakWhenBitChanges = "Break when this bit changes";

    static readonly Regex NameTok = new(@"[A-Za-z0-9]+", RegexOptions.CultureInvariant);

    /// <summary>True when List Identity (or a product name already in hand) marks the target as the Studio 500 emulator.
    /// Serial bytes "EMU1", or a name token EMU / EMU1 / EMULATOR (the 1400 placeholder is "1766-L32BWA EMU UNVERIFIED").
    /// Does not use Kind, host, or loopback: a /health fallback with no identity stays false.</summary>
    public static bool IdentityIsEmulator(PlcIdentityInfo? id)
    {
        if (id is null) return false;
        if (id.Serial is uint s && PlcIdentityProbe.SerialIsEmulator(s)) return true;
        return ProductNameMarksEmulator(id.ProductName);
    }

    public static bool ProductNameMarksEmulator(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return false;
        foreach (Match m in NameTok.Matches(name))
        {
            var t = m.Value.ToUpperInvariant();
            if (t is "EMU" or "EMU1" or "EMULATOR") return true;
        }
        return false;
    }

    /// <summary>Rung Step, Run to Breakpoint, rung and bit-change breakpoints, and sequence-view stepping.</summary>
    public static bool ExtrasEnabled(bool online, PlcIdentityInfo? id) => online && IdentityIsEmulator(id);

    /// <summary>Tooltip for an extra. Always ExtraTooltip when the extra is greyed; null when it is enabled.</summary>
    public static string? ExtrasDisabledTooltip(bool online, PlcIdentityInfo? id) =>
        ExtrasEnabled(online, id) ? null : ExtraTooltip;

    /// <summary>RSLogix Test Continuous / Test Single Scan: emulator admin API only, never a PCCC mode change.</summary>
    public static bool RsLogixTestModeEnabled(bool online, PlcIdentityInfo? id) => online && IdentityIsEmulator(id);

    /// <summary>Offline or a real PLC (or unknown identity): "No capture yet". Null when the test mode may run.</summary>
    public static string? RsLogixTestModeTooltip(bool online, PlcIdentityInfo? id) =>
        RsLogixTestModeEnabled(online, id) ? null : TestModeNoCaptureTooltip;

    public static bool IsRsLogixTestModeItem(string name) =>
        name is MenuTestContinuous or MenuTestSingleEllipsis or MenuTestSingleScan or MenuTestSingleDot;

    public static bool IsStudioExtraItem(string name) =>
        name is ExtraRungStep or ExtraRunToBreakpoint or ExtraBreakWhenBitChanges
            || name.StartsWith("Break when this bit changes", StringComparison.Ordinal);
}
