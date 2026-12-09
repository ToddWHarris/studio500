using System.Text.Json;
using Studio500.View.Comms;

/// <summary>runstate: 0.3.12.3 shared Studio 500 run-state file (Launcher 1.1.12 contract). Temp directories only;
/// the real ~/.local/state is never touched (checked).
/// Usage: Studio500.View.Tests runstate</summary>
static class RunStateTests
{
    public static void Run(Action<bool, string> Check)
    {
        var root = Path.Combine(Path.GetTempPath(), "studio500-view-runstate-" + Guid.NewGuid().ToString("N")[..8]);
        var real = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "state", "studio500", "run-state");
        string[] RealFiles() => Directory.Exists(real) ? Directory.GetFiles(real, "view-*") : [];
        var realBefore = string.Join("|", RealFiles().OrderBy(x => x));
        var oldEnv = Environment.GetEnvironmentVariable(RunStateFile.DirEnv);
        try
        {
            // Mapping (exact contract strings).
            Check(RunStateModes.ForRuntime(RunIndicatorState.Running) == (true, "runtime"), "Runtime polling with good polls -> running true, mode runtime");
            Check(RunStateModes.ForRuntime(RunIndicatorState.Fault) == (false, "fault"), "Runtime comms lost -> running false, mode fault");
            Check(RunStateModes.ForRuntime(RunIndicatorState.Stopped) == (false, "stopped"), "Runtime not polling -> running false, mode stopped");
            Check(RunStateModes.ForRuntime(RunIndicatorModel.FromComms(true, Quality.Good)) == (true, "runtime"), "FromComms(polling, Good) -> runtime");
            Check(RunStateModes.ForRuntime(RunIndicatorModel.FromComms(true, Quality.Bad)) == (false, "fault"), "FromComms(polling, Bad) -> fault");
            Check(RunStateModes.ForRuntime(RunIndicatorModel.FromComms(false, Quality.Good)) == (false, "stopped"), "FromComms(not polling) -> stopped");
            Check(RunStateModes.ForRuntime(RunIndicatorModel.FromComms(true, Quality.Unknown)) == (false, "stopped"), "FromComms(polling, no result yet) -> stopped");
            Check(RunStateModes.ForDesigner(true) == (true, "test_run"), "Designer with Test Run running -> running true, mode test_run");
            Check(RunStateModes.ForDesigner(false) == (false, "edit"), "Designer idle / edit -> running false, mode edit");

            // Default directory and override.
            Environment.SetEnvironmentVariable(RunStateFile.DirEnv, null);
            var dflt = RunStateFile.DefaultDirectory();
            Check(OperatingSystem.IsWindows() ? dflt.EndsWith(Path.Combine("studio500", "run-state")) : dflt == real,
                "default directory is ~/.local/state/studio500/run-state (" + dflt + ")");
            var envDir = Path.Combine(root, "env");
            Environment.SetEnvironmentVariable(RunStateFile.DirEnv, envDir);
            Check(RunStateFile.DefaultDirectory() == envDir, "STUDIO500_RUN_STATE_DIR overrides the directory");
            using (var e = new RunStateFile(heartbeat: false))
                Check(e.FilePath == Path.Combine(envDir, $"view-{Environment.ProcessId}.json") && File.Exists(e.FilePath), "override: view-<this pid>.json written there");
            Check(!File.Exists(Path.Combine(envDir, $"view-{Environment.ProcessId}.json")), "override file deleted on Dispose");

            // Exact JSON.
            var t0 = new DateTime(2026, 11, 26, 22, 0, 0, DateTimeKind.Utc);
            var now = t0;
            var dir = Path.Combine(root, "rs");
            var f = new RunStateFile(dir, pid: 12345, running: true, mode: "runtime", utcNow: () => now, heartbeat: false);
            Check(f.FilePath == Path.Combine(dir, "view-12345.json"), "file name view-<pid>.json");
            Check(File.Exists(f.FilePath) && f.Writes == 1, "written at once on creation (directory created)");
            using (var doc = JsonDocument.Parse(File.ReadAllText(f.FilePath)))
            {
                var r = doc.RootElement;
                var names = r.EnumerateObject().Select(x => x.Name).ToArray();
                Check(names.SequenceEqual(new[] { "module", "pid", "running", "mode", "updated_utc" }), "fields exactly module, pid, running, mode, updated_utc (" + string.Join(",", names) + ")");
                Check(r.GetProperty("module").GetString() == "view", "module \"view\"");
                Check(r.GetProperty("pid").ValueKind == JsonValueKind.Number && r.GetProperty("pid").GetInt32() == 12345, "pid is a number");
                Check(r.GetProperty("running").ValueKind == JsonValueKind.True, "running is a JSON boolean");
                Check(r.GetProperty("mode").GetString() == "runtime", "mode \"runtime\"");
                Check(r.GetProperty("updated_utc").GetString() == "2026-11-26T22:00:00Z", "updated_utc ISO 8601 UTC with Z (" + r.GetProperty("updated_utc").GetString() + ")");
            }
            Check(!File.Exists(f.FilePath + ".tmp"), "no .tmp left after the atomic write");

            // State changes.
            now = t0.AddSeconds(1);
            f.Set(false, "fault");
            Check(f.Writes == 2 && Read(f.FilePath) == (false, "fault", "2026-11-26T22:00:01Z"), "state change written at once (fault)");
            f.Set(false, "fault");
            Check(f.Writes == 2, "same state: no extra write");
            f.Set(RunStateModes.ForRuntime(RunIndicatorState.Stopped));
            Check(Read(f.FilePath).Mode == "stopped" && !Read(f.FilePath).Running, "stopped written");
            f.Set(RunStateModes.ForDesigner(true));
            Check(Read(f.FilePath) is (true, "test_run", _), "test_run written");
            f.Set(RunStateModes.ForDesigner(false));
            Check(Read(f.FilePath) is (false, "edit", _), "edit written");

            // Heartbeat.
            now = t0.AddSeconds(4);
            f.Heartbeat();
            Check(Read(f.FilePath) == (false, "edit", "2026-11-26T22:00:04Z"), "Heartbeat refreshes updated_utc, keeps state");
            Check(RunStateFile.HeartbeatMs is >= 2000 and <= 3000, "heartbeat every 2 to 3 s (" + RunStateFile.HeartbeatMs + " ms)");

            // Atomic: a stale .tmp (crash mid-write) and an existing file are replaced by rename, never appended.
            File.WriteAllText(f.FilePath + ".tmp", "garbage{");
            now = t0.AddSeconds(5);
            f.Heartbeat();
            Check(Read(f.FilePath).Utc == "2026-11-26T22:00:05Z" && !File.Exists(f.FilePath + ".tmp"), "stale .tmp overwritten and renamed over the file");
            var ins = File.ReadAllText(f.FilePath);
            Check(ins.TrimEnd().EndsWith("}") && ins.Split('{').Length == 2, "file holds one JSON object");

            // Two processes do not clobber each other.
            var g = new RunStateFile(dir, pid: 23456, running: false, mode: "edit", utcNow: () => now, heartbeat: false);
            Check(File.Exists(f.FilePath) && File.Exists(g.FilePath) && Read(f.FilePath).Mode == "edit" && Read(g.FilePath).Mode == "edit", "two pids, two files");
            g.Dispose();
            Check(!File.Exists(g.FilePath) && File.Exists(f.FilePath), "Dispose deletes only its own file");

            // Delete on dispose; no writes after.
            f.Dispose();
            Check(!File.Exists(f.FilePath), "Dispose deletes view-<pid>.json");
            f.Set(true, "runtime"); f.Heartbeat(); f.Dispose();
            Check(!File.Exists(f.FilePath), "no write after Dispose; double Dispose is safe");

            // Timer heartbeat (real timer, short wait).
            var h = new RunStateFile(dir, pid: 34567, running: false, mode: "stopped");
            Thread.Sleep(RunStateFile.HeartbeatMs + 700);
            Check(h.Writes >= 2, "timer heartbeat wrote again within 2.5 s (" + h.Writes + " writes)");
            h.Dispose();
            Check(!File.Exists(h.FilePath), "timer file deleted on Dispose");

            // I/O errors are swallowed: directory path is a file.
            var blocker = Path.Combine(root, "blocker");
            File.WriteAllText(blocker, "x");
            bool threw = false;
            try { using var bad = new RunStateFile(blocker, pid: 45678, heartbeat: false); bad.Set(true, "runtime"); bad.Heartbeat(); Check(bad.Writes == 0, "unwritable directory: no writes, no exception"); }
            catch { threw = true; }
            Check(!threw, "I/O errors never throw");

            Check(string.Join("|", RealFiles().OrderBy(x => x)) == realBefore, "real ~/.local/state/studio500/run-state not touched by the tests");
        }
        finally
        {
            Environment.SetEnvironmentVariable(RunStateFile.DirEnv, oldEnv);
            try { Directory.Delete(root, true); } catch { /* ignore */ }
        }
    }

    static (bool Running, string Mode, string Utc) Read(string path)
    {
        using var d = JsonDocument.Parse(File.ReadAllText(path));
        var r = d.RootElement;
        return (r.GetProperty("running").GetBoolean(), r.GetProperty("mode").GetString()!, r.GetProperty("updated_utc").GetString()!);
    }
}
