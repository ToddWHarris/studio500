// Copyright (c) Bartlow Enterprises Ltd. All rights reserved.
// 0.4.2: small pure models for the runtime header, the Previous button slot, the build version line and click events,
// so tests need no display server.
using System.Reflection;
using System.Text.Json.Nodes;

namespace Studio500.View.Comms;

/// <summary>When the title strip shows WHY NOT RUNNING? and the alarm line shows the JOB status.
/// Rule: show them only when the PLC is actually not running (or comms are down, which explains why nothing runs).
/// A project with no sequence data and no job tags has nothing to explain while comms are good, so it shows neither.</summary>
public static class RunHeaderModel
{
    public readonly record struct State(bool ShowWhy, string Status);

    /// <param name="commsGood">Last poll was good.</param>
    /// <param name="hasSequence">The project carries sequence data (a program that can wait on conditions).</param>
    /// <param name="programRunning">A program is active in the PLC (sequence data says so).</param>
    /// <param name="hasUnmet">The sequence is waiting on something that is not met right now.</param>
    /// <param name="hasJobTags">The project defines job-latch status tags.</param>
    /// <param name="latchedJob">Name of the latched job, or null.</param>
    public static State Compute(bool commsGood, bool hasSequence, bool programRunning, bool hasUnmet, bool hasJobTags, string? latchedJob)
    {
        if (!commsGood) return new State(true, "STATUS UNKNOWN");
        bool showWhy = hasSequence && (!programRunning || hasUnmet);
        string status = latchedJob is not null ? "JOB: " + latchedJob
            : hasJobTags && hasSequence && !programRunning ? "JOB: none latched"
            : hasJobTags && !hasSequence ? "JOB: none latched"
            : "";
        return new State(showWhy, status);
    }
}

/// <summary>Nav bar slots (152 x 64, 58 px step, 11 px margin, 8 slots). The Previous button takes the first free slot,
/// so it never sits on the screen content (0.4.2: it used to float over the Engineer screen header).</summary>
public static class NavBarLayout
{
    public const int Margin = 11, ButtonW = 152, ButtonH = 64, Step = 158, Top = 8, MaxSlots = 8, Height = 80;

    /// <summary>Slot for a nav button on a bar of the given width. 1280 gives the original 152 x 64 buttons at a 158 px step;
    /// other widths share the space in 8 equal steps (6 px gaps).</summary>
    public static TitleStripLayout.Slot Slot(int index, int width = TitleStripLayout.Width)
    {
        int step = Step, bw = ButtonW;
        if (width != TitleStripLayout.Width) { step = (width - 2 * Margin + 6) / MaxSlots; bw = step - 6; }
        return new("nav" + index, Margin + step * index, Top, bw, ButtonH);
    }

    public const int TouchH = 72, TouchTop = 4;

    /// <summary>Touch nav bar: the buttons (and the Previous slot when it is free) share the whole bar, 72 px high.</summary>
    public static TitleStripLayout.Slot SlotTouch(int index, int navCount, int width)
    {
        int total = Math.Clamp(navCount + (navCount >= MaxSlots ? 0 : 1), 1, MaxSlots);
        int step = (width - 2 * Margin + 6) / total;
        return new("nav" + index, Margin + step * index, TouchTop, step - 6, TouchH);
    }

    public static IEnumerable<TitleStripLayout.Slot> NavSlots(int navCount, int width = TitleStripLayout.Width) =>
        Enumerable.Range(0, Math.Clamp(navCount, 0, MaxSlots)).Select(i => Slot(i, width));

    /// <summary>Null when all 8 slots are taken (the title strip Back arrow still goes back).</summary>
    public static TitleStripLayout.Slot? PreviousSlot(int navCount, int width = TitleStripLayout.Width) =>
        navCount >= MaxSlots ? null : Slot(Math.Max(0, navCount), width) with { Id = "previous" };
}

/// <summary>The version the app reports (--version, About, compiled-runtime builder). Derived from the assembly's
/// informational version (Directory.Build.props Version plus the git short hash the SDK adds at build time), never typed by hand.</summary>
public static class BuildInfo
{
    public static string Version =>
        typeof(BuildInfo).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "0.0.0";

    /// <summary>"0.4.2+abc1234" to ("0.4.2", "abc1234"); a version with no commit returns a null commit.</summary>
    public static (string Core, string? Commit) Split(string version)
    {
        int i = version.IndexOf('+');
        return i < 0 ? (version, null) : (version[..i], version[(i + 1)..]);
    }

    public static string AboutLine(string? version = null)
    {
        var (core, commit) = Split(version ?? Version);
        return commit is null ? "Version " + core : $"Version {core} (build {commit})";
    }
}

public static class ClickEvents
{
    /// <summary>The "click" actions the runtime runs when a button is pressed and released over itself (what the Designer
    /// authors for Navigate and Open popup). Null when there are none, or when click only repeats press (older
    /// projects authored both with the same actions; press already ran them).</summary>
    public static JsonArray? ClickToRun(JsonObject obj)
    {
        if (obj["events"] is not JsonObject ev || ev["click"] is not JsonArray click || click.Count == 0) return null;
        if (ev["press"] is JsonArray press && JsonNode.DeepEquals(press, click)) return null;
        return click;
    }

    /// <summary>True when any action (or nested then) writes a PLC tag; those need comms and write rights, navigation does not.</summary>
    public static bool HasWrite(JsonArray actions)
    {
        foreach (var a in actions.OfType<JsonObject>())
        {
            if ((string?)a["action"] is "set" or "toggle" or "pulse") return true;
            if (a["then"] is JsonArray then && HasWrite(then)) return true;
        }
        return false;
    }
}
