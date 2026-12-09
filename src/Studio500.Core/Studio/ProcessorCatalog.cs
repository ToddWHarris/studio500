// Copyright (c) Bartlow Enterprises Ltd. All rights reserved.
// Extensible processor list for Studio 500 projects. New Project currently
// offers only MicroLogix 1100 and MicroLogix 1400. Later families are
// documented here so the format can grow without a redesign: Ethernet
// (SLC 5/05) next, then DF1 serial, and ControlLogix / CompactLogix someday.
// Do not implement those other families in the picker until they are ready.

namespace Studio500.Core.Studio;

/// <summary>
/// Communications style for a processor family. New values can be added
/// without changing existing project files (the JSON stores the name).
/// </summary>
public static class ProcessorCommunications
{
    public const string Ethernet = "Ethernet";
    public const string Df1 = "DF1";
}

/// <summary>
/// Processor family name as stored in a project file. Keep these stable.
/// </summary>
public static class ProcessorFamily
{
    public const string MicroLogix = "MicroLogix";
    public const string Slc500 = "Slc500";
    public const string ControlLogix = "ControlLogix";
    public const string CompactLogix = "CompactLogix";
}

/// <summary>One processor a Studio 500 project can name.</summary>
public sealed class ProcessorKind
{
    public required string Id { get; init; }
    public required string Family { get; init; }
    public required string DisplayName { get; init; }
    public required string Bulletin { get; init; }
    public string? Series { get; init; }
    public required string Communications { get; init; }
    /// <summary>Priority group: micrologix-current, ethernet-next, df1-later, logix-someday.</summary>
    public required string PriorityGroup { get; init; }
    /// <summary>When true, New Project lists this processor.</summary>
    public bool OfferedInNewProject { get; init; }
}

public static class ProcessorCatalog
{
    /// <summary>
    /// Known processors. Only entries with <see cref="ProcessorKind.OfferedInNewProject"/>
    /// appear in the New Project picker. Other families stay listed in comments
    /// and can be added here when work on them starts.
    /// </summary>
    public static readonly ProcessorKind[] All =
    [
        new()
        {
            Id = "ML1100",
            Family = ProcessorFamily.MicroLogix,
            DisplayName = "MicroLogix 1100",
            Bulletin = "1763",
            Series = "B",
            Communications = ProcessorCommunications.Ethernet,
            PriorityGroup = "micrologix-current",
            OfferedInNewProject = true
        },
        new()
        {
            Id = "ML1400",
            Family = ProcessorFamily.MicroLogix,
            DisplayName = "MicroLogix 1400",
            Bulletin = "1766",
            Series = "B",
            Communications = ProcessorCommunications.Ethernet,
            PriorityGroup = "micrologix-current",
            OfferedInNewProject = true
        },
        // Next: Ethernet families (SLC 5/05). Not offered in New Project yet.
        // Then: DF1 serial. Not offered yet.
        // Someday: ControlLogix and CompactLogix. Not offered yet.
    ];

    public static IReadOnlyList<ProcessorKind> OfferedInNewProject =>
        All.Where(p => p.OfferedInNewProject).ToList();

    public static ProcessorKind? Find(string? id) =>
        All.FirstOrDefault(p => string.Equals(p.Id, id, StringComparison.OrdinalIgnoreCase));
}
