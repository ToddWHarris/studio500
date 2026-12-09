// Copyright (c) Bartlow Enterprises Ltd. All rights reserved.
// 0.3.12.1: the Studio 500 Logic 2x2 running-status indicator (EditorChrome.cs / StudioUi.cs / CommsIndicator.cs),
// as a pure model so tests need no display server. The Avalonia control is Studio500.View.RunningStatusIndicator.
namespace Studio500.View.Comms;

public enum RunIndicatorState { Running, Stopped, Fault }

public readonly record struct Rgba(byte A, byte R, byte G, byte B)
{
    public string Hex => A == 255 ? $"#{R:X2}{G:X2}{B:X2}" : $"#{A:X2}{R:X2}{G:X2}{B:X2}";
}

public readonly record struct RunIndicatorGeometry(double Size, double CellMargin, double CornerRadius);

public static class RunIndicatorModel
{
    /// <summary>EmeraldBright #2ECC71.</summary>
    public static readonly Rgba EmeraldBright = new(255, 46, 204, 113);
    /// <summary>Emerald #1F8A4C.</summary>
    public static readonly Rgba Emerald = new(255, 31, 138, 76);
    /// <summary>Fault / comms lost #8A94A1.</summary>
    public static readonly Rgba FaultGray = new(255, 0x8A, 0x94, 0xA1);
    public static readonly Rgba RunningDim = new(110, 31, 138, 76);      // #6E1F8A4C
    public static readonly Rgba StoppedTopRight = new(178, 31, 138, 76); // #B21F8A4C
    public static readonly Rgba StoppedBottomLeft = new(140, 31, 138, 76); // #8C1F8A4C

    public const int StepMs = 250;
    public const int Cells = 4;
    public static readonly RunIndicatorGeometry Default = new(28, 1.5, 3);
    public static readonly RunIndicatorGeometry Compact = new(20, 1, 2);
    public static RunIndicatorGeometry Geometry(bool compact) => compact ? Compact : Default;

    /// <summary>Cell index 0..3 to (row, column): 0 top-left, 1 top-right, 2 bottom-left, 3 bottom-right.</summary>
    public static (int Row, int Col) Cell(int index) => (index / 2, index % 2);

    /// <summary>Running steps 0 -> 1 -> 2 -> 3 -> 0 every 250 ms.</summary>
    public static int Next(int active) => (active + 1) % Cells;

    public static double Opacity(RunIndicatorState s) => s == RunIndicatorState.Stopped ? 0.55 : 1.0;

    public static Rgba CellColor(RunIndicatorState s, int index, int active) => s switch
    {
        RunIndicatorState.Running => index == active ? EmeraldBright : RunningDim,
        RunIndicatorState.Fault => FaultGray,
        _ => index switch { 0 => EmeraldBright, 1 => StoppedTopRight, 2 => StoppedBottomLeft, _ => EmeraldBright },
    };

    /// <summary>Runtime wiring: polling and good = Running; polling and bad = Fault; not polling (or no result yet) = Stopped.</summary>
    public static RunIndicatorState FromComms(bool polling, Quality q) =>
        !polling ? RunIndicatorState.Stopped : q == Quality.Good ? RunIndicatorState.Running : q == Quality.Bad ? RunIndicatorState.Fault : RunIndicatorState.Stopped;

    public static string RuntimeTip(RunIndicatorState s, string endpoint) => s switch
    {
        RunIndicatorState.Running => "Running: live PLC comms with " + endpoint + " (good polls)",
        RunIndicatorState.Fault => "Comms lost: no good poll from " + endpoint + " (retrying)",
        _ => "Stopped: not polling the PLC",
    };

    public static string DesignerTip(RunIndicatorState s) =>
        s == RunIndicatorState.Running ? "Test Run is running" : "Stopped: no Test Run (F5 starts one)";
}
