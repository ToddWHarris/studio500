// Copyright (c) Bartlow Enterprises. All rights reserved.
// Guard for running an SLC in the emulator with --slc. If the SLC has expansion I/O files
// and no --io-config is given, the emulator's default 1100 I/O sizes alias those files
// into the embedded I/O image (station-a-end-to-end-gap-20261124.md). This helper refuses
// that case, or allows it only with an explicit flag. It does not start the emulator and
// does not edit emulator source.

namespace Studio500.Ladder;

/// <summary>
/// Preflight for an emulator --slc launch. Expansion data files such as I:1, I:3 and O:2
/// must not be run without --io-config, because they would alias into embedded I:0 / O:0.
/// </summary>
public static class EmulatorSlcLaunch
{
    public const string AllowUnconfiguredExpansionFlag = "--allow-unconfigured-expansion";

    /// <summary>
    /// Expansion I/O files on this program that would alias into the embedded I/O image
    /// if the emulator is started with --slc and no --io-config (for station A: I:1, I:3, O:2).
    /// </summary>
    public static IReadOnlyList<string> AliasedExpansionFiles(LadderProgram program)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        if (program.SlcHeaderText is not null && program.SlcHeaderText.Length > 0)
        {
            var cfg = IoConfiguration.FromProgram(program);
            foreach (var s in cfg.ExpansionSlots)
            {
                if (s.InWords > 0) names.Add($"I:{s.Number}");
                if (s.OutWords > 0) names.Add($"O:{s.Number}");
            }
        }
        foreach (var key in program.Data.Keys)
        {
            if (IoConfiguration.TryParseIoName(key, out var dir, out var slot) && slot != 0)
                names.Add($"{dir}:{slot}");
        }
        return names
            .OrderBy(n => n[0])
            .ThenBy(n => int.Parse(n.AsSpan(2), System.Globalization.CultureInfo.InvariantCulture))
            .ToList();
    }

    /// <summary>
    /// Null when a --slc run is allowed. Otherwise a refusal that names the aliased files
    /// and tells the caller to pass --io-config or <see cref="AllowUnconfiguredExpansionFlag"/>.
    /// </summary>
    public static string? RefuseWithoutIoConfig(LadderProgram program, string? ioConfigPath, bool allowUnconfiguredExpansion = false)
    {
        var aliased = AliasedExpansionFiles(program);
        if (aliased.Count == 0) return null;
        if (allowUnconfiguredExpansion) return null;
        if (!string.IsNullOrWhiteSpace(ioConfigPath)) return null;
        return "this SLC has expansion I/O files (" + string.Join(", ", aliased)
            + "). Running it with --slc and no --io-config would alias those files into the embedded I/O image. "
            + "Pass --io-config for those slots, or pass " + AllowUnconfiguredExpansionFlag
            + " (do not treat that as a station A I/O run).";
    }
}
