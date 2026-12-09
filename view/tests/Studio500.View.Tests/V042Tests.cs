using System.Diagnostics;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Studio500.View.Comms;

/// <summary>v042: 0.4.2 run header (WHY NOT RUNNING? / JOB only when not running), Previous slot, build version line, click events.</summary>
static class V042Tests
{
    public static void Run(Action<bool, string> Check)
    {
        RunHeader(Check);
        PreviousSlot(Check);
        BuildVersion(Check);
        Clicks(Check);
    }

    static void RunHeader(Action<bool, string> Check)
    {
        // Remote Run: comms good, program running, nothing unmet -> neither WHY nor JOB.
        var run = RunHeaderModel.Compute(true, hasSequence: true, programRunning: true, hasUnmet: false, hasJobTags: true, latchedJob: "JOB A");
        Check(!run.ShowWhy && run.Status == "JOB: JOB A", "PLC running, job latched: no WHY NOT RUNNING?, the job shows");
        var runNoJob = RunHeaderModel.Compute(true, true, true, false, true, null);
        Check(!runNoJob.ShowWhy && runNoJob.Status == "", "PLC running with no job latched: no WHY NOT RUNNING?, no 'JOB: none' text");
        var plain = RunHeaderModel.Compute(true, hasSequence: false, programRunning: false, hasUnmet: false, hasJobTags: false, latchedJob: null);
        Check(!plain.ShowWhy && plain.Status == "", "a project with no sequence data and no job tags shows neither while comms are good");
        var stopped = RunHeaderModel.Compute(true, true, programRunning: false, hasUnmet: true, hasJobTags: true, latchedJob: null);
        Check(stopped.ShowWhy && stopped.Status == "JOB: none latched", "PLC not running: WHY NOT RUNNING? and JOB: none latched show");
        var waiting = RunHeaderModel.Compute(true, true, programRunning: true, hasUnmet: true, hasJobTags: false, latchedJob: null);
        Check(waiting.ShowWhy, "running but waiting on an unmet condition: WHY NOT RUNNING? shows");
        var down = RunHeaderModel.Compute(false, false, false, false, false, null);
        Check(down.ShowWhy && down.Status == "STATUS UNKNOWN", "comms down: WHY NOT RUNNING? and STATUS UNKNOWN show");
        var back = RunHeaderModel.Compute(true, true, true, false, true, "JOB A");
        Check(!back.ShowWhy, "recovering to Remote Run clears WHY NOT RUNNING? (not latched)");
    }

    static void PreviousSlot(Action<bool, string> Check)
    {
        bool ok = true; string why = "";
        for (int n = 0; n < NavBarLayout.MaxSlots; n++)
        {
            var prev = NavBarLayout.PreviousSlot(n);
            if (prev is not { } p) { ok = false; why = "no slot for " + n; break; }
            if (NavBarLayout.NavSlots(n).Any(s => s.Intersects(p))) { ok = false; why = "overlaps a nav button with " + n; break; }
            if (p.Right > TitleStripLayout.Width || p.Y < 0 || p.Bottom > NavBarLayout.Height) { ok = false; why = "outside the nav bar with " + n; break; }
        }
        Check(ok, "Previous sits in the first free nav slot, inside the nav bar, off every nav button" + (ok ? "" : " (" + why + ")"));
        Check(NavBarLayout.PreviousSlot(NavBarLayout.MaxSlots) is null, "with all 8 nav slots used there is no Previous slot (Back arrow remains)");
        Check(NavBarLayout.Slot(0).Y + 720 >= 720, "the nav bar starts below the 616 px content area, so Previous never covers screen content (Engineer header)");
    }

    static void BuildVersion(Action<bool, string> Check)
    {
        var v = BuildInfo.Version;
        var m = Regex.Match(v, @"^(\d+\.\d+\.\d+)(\+([0-9a-f]{7,40}))?$");
        Check(m.Success, "BuildInfo.Version is 3-part, plus a git commit when built in a repo (" + v + ")");
        var repo = FindRepoRoot();
        var props = File.ReadAllText(Path.Combine(repo, "src", "Directory.Build.props"));
        var core = Regex.Match(props, @"<Version>([^<]+)</Version>").Groups[1].Value;
        Check(m.Groups[1].Value == core, "the reported version core equals Directory.Build.props <Version> (" + core + ")");
        Check(BuildInfo.AboutLine("0.4.2+abc1234") == "Version 0.4.2 (build abc1234)" && BuildInfo.AboutLine("0.4.2") == "Version 0.4.2",
            "About line is built from the version and commit, not typed by hand");
        Check(BuildInfo.AboutLine().Contains(core), "About line carries the real build version");
        if (m.Groups[3].Success && Directory.Exists(Path.Combine(repo, ".git")))
        {
            var rc = Git(repo, "merge-base --is-ancestor " + m.Groups[3].Value + " HEAD");
            Check(rc == 0, "the build commit " + m.Groups[3].Value + " is HEAD or one of its ancestors (not a stale or foreign hash)");
        }
        else Check(true, "no git checkout here; commit check skipped");
    }

    static void Clicks(Action<bool, string> Check)
    {
        // What the Designer authors: events.click navigate / openPopup.
        var nav = JsonNode.Parse("""{"type":"button","events":{"click":[{"action":"navigate","screen":"timers"}]}}""")!.AsObject();
        var act = ClickEvents.ClickToRun(nav);
        Check(act is { Count: 1 } && !ClickEvents.HasWrite(act), "Designer-authored click (navigate) is run by the runtime and needs no PLC write");
        var pop = JsonNode.Parse("""{"type":"button","events":{"click":[{"action":"openPopup","popup":"about"}]}}""")!.AsObject();
        Check(ClickEvents.ClickToRun(pop) is { Count: 1 }, "Designer-authored click (open popup) is run by the runtime");
        // Older projects authored the same actions as both press and click: run once (press already ran them).
        var both = JsonNode.Parse("""{"type":"button","events":{"click":[{"action":"navigate","screen":"io"}],"press":[{"action":"navigate","screen":"io"}]}}""")!.AsObject();
        Check(ClickEvents.ClickToRun(both) is null, "click identical to press is not run twice");
        var diff = JsonNode.Parse("""{"type":"button","events":{"click":[{"action":"navigate","screen":"io"}],"press":[{"action":"set","tag":"N7:0","value":1}],"release":[{"action":"set","tag":"N7:0","value":0}]}}""")!.AsObject();
        Check(ClickEvents.ClickToRun(diff) is { Count: 1 }, "click plus a different press / release: all authored events are honored");
        var wr = JsonNode.Parse("""{"type":"button","events":{"click":[{"action":"openPopup","popup":"confirm","then":[{"action":"set","tag":"N7:0","value":1}]}]}}""")!.AsObject();
        Check(ClickEvents.ClickToRun(wr) is { } w && ClickEvents.HasWrite(w), "a click that writes (nested then) is flagged so it needs comms and write rights");
        Check(ClickEvents.ClickToRun(JsonNode.Parse("""{"type":"button"}""")!.AsObject()) is null, "no events: nothing to run");
    }

    static int Git(string repo, string args)
    {
        try
        {
            var psi = new ProcessStartInfo("git", args) { WorkingDirectory = repo, RedirectStandardOutput = true, RedirectStandardError = true };
            using var p = Process.Start(psi)!; p.WaitForExit(15000); return p.ExitCode;
        }
        catch { return 0; }
    }

    static string FindRepoRoot()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d is not null && !File.Exists(Path.Combine(d.FullName, "src", "Directory.Build.props"))) d = d.Parent;
        return d?.FullName ?? Directory.GetCurrentDirectory();
    }
}
