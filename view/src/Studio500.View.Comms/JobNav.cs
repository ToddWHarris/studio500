// Copyright (c) Bartlow Enterprises Ltd. All rights reserved.
namespace Studio500.View.Comms;

/// <summary>
/// Optional job-follow nav (station.json jobNav): nav slots such as "assembly" and "sensor" open the loaded job's
/// screens instead of one fixed screen. The active job is the first ON latch bit in the jobs list (each job names its
/// own latch address, for example a B3 bit the PLC sets while that job runs). All addresses and screen ids come from
/// the project file; nothing is built in. Null JobNav on a station means nav ids
/// are fixed screens (the default).
/// </summary>
public sealed class JobNavDef
{
    public string? Source { get; set; }
    /// <summary>Nav bar slot ids that follow the job (typically "assembly" and "sensor").</summary>
    public List<string> Slots { get; set; } = [];
    public List<JobNavJobDef> Jobs { get; set; } = [];

    public bool IsFollowSlot(string? id) =>
        !string.IsNullOrEmpty(id) && Slots.Any(s => s.Equals(id, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// The loaded job: the first ON latch in list order, else the job that owns hintScreen
    /// (current or last PLC-followed screen) so a page the PLC already opened still resolves.
    /// </summary>
    public JobNavJobDef? ActiveJob(Func<string, bool?> bit, string? hintScreen = null)
    {
        foreach (var job in Jobs)
            if (!string.IsNullOrEmpty(job.Latch) && bit(job.Latch) == true)
                return job;
        if (!string.IsNullOrEmpty(hintScreen))
        {
            foreach (var job in Jobs)
                if (Owns(job, hintScreen)) return job;
        }
        return null;
    }

    /// <summary>Screen id for a follow slot, or null when the button should stay put.</summary>
    public (string? Target, string Reason) Resolve(string slot, Func<string, bool?> bit, params string?[] hints)
    {
        if (!IsFollowSlot(slot)) return (null, "not a job-follow slot");
        string? hint = hints.FirstOrDefault(s => !string.IsNullOrEmpty(s));
        var job = ActiveJob(bit, hint);
        if (job is null) return (null, "Select a job first.");
        var target = TargetFor(job, slot);
        if (string.IsNullOrEmpty(target))
            return (null, job.Note is { Length: > 0 } n ? n : $"{job.Name} has no {slot} screen.");
        return (target, "");
    }

    public static string? TargetFor(JobNavJobDef job, string slot)
    {
        if (slot.Equals("assembly", StringComparison.OrdinalIgnoreCase))
            return string.IsNullOrEmpty(job.Assembly) ? null : job.Assembly;
        if (slot.Equals("sensor", StringComparison.OrdinalIgnoreCase))
            return string.IsNullOrEmpty(job.Sensor) ? null : job.Sensor;
        return null;
    }

    /// <summary>True when currentScreen is this slot's job window (or a listed assemblyAlso alternate).</summary>
    public bool SlotShows(string slot, string? currentScreen)
    {
        if (string.IsNullOrEmpty(currentScreen)) return false;
        if (currentScreen.Equals(slot, StringComparison.OrdinalIgnoreCase)) return true;
        foreach (var job in Jobs)
        {
            var t = TargetFor(job, slot);
            if (t is not null && t.Equals(currentScreen, StringComparison.OrdinalIgnoreCase)) return true;
            if (slot.Equals("assembly", StringComparison.OrdinalIgnoreCase) && job.AssemblyAlso is { } alts
                && alts.Any(a => a.Equals(currentScreen, StringComparison.OrdinalIgnoreCase)))
                return true;
        }
        return false;
    }

    public bool IsFollowScreen(string? currentScreen) =>
        Slots.Any(s => SlotShows(s, currentScreen));

    public static bool Owns(JobNavJobDef job, string? screen)
    {
        if (string.IsNullOrEmpty(screen)) return false;
        if (screen.Equals(job.Assembly, StringComparison.OrdinalIgnoreCase)) return true;
        if (screen.Equals(job.Sensor, StringComparison.OrdinalIgnoreCase)) return true;
        if (job.AssemblyAlso is { } alts && alts.Any(a => a.Equals(screen, StringComparison.OrdinalIgnoreCase))) return true;
        if (job.Also is { } also && also.Any(a => a.Equals(screen, StringComparison.OrdinalIgnoreCase))) return true;
        return false;
    }
}

/// <summary>One job latch bit and the View screens the PLC opens for it.</summary>
public sealed class JobNavJobDef
{
    public string Latch { get; set; } = "";
    public string Name { get; set; } = "";
    /// <summary>Default assembly / production screen for this job.</summary>
    public string? Assembly { get; set; }
    /// <summary>Sensor status screen for this job.</summary>
    public string? Sensor { get; set; }
    /// <summary>Other PLC production windows for this job, highlight only (not nav click targets).</summary>
    public List<string>? AssemblyAlso { get; set; }
    /// <summary>Other screens of this job (verification, production alternates) used to infer the job.</summary>
    public List<string>? Also { get; set; }
    public string? Note { get; set; }
}
