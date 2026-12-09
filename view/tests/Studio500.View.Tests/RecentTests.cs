using System.Text.Json;
using Studio500.View.Comms;

/// <summary>recent: 0.3.12.3 File > Recent list (RecentProjects). Temp files only; the real
/// ~/.local/state/studio500/view-recent.json is never touched (checked).
/// Usage: Studio500.View.Tests recent</summary>
static class RecentTests
{
    public static void Run(Action<bool, string> Check)
    {
        var root = Path.Combine(Path.GetTempPath(), "studio500-view-recent-" + Guid.NewGuid().ToString("N")[..8]);
        var real = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "state", "studio500", "view-recent.json");
        string RealSig() => File.Exists(real) ? File.GetLastWriteTimeUtc(real).Ticks + ":" + new FileInfo(real).Length : "none";
        var realBefore = RealSig();
        var oldEnv = Environment.GetEnvironmentVariable(RecentProjects.PathEnv);
        try
        {
            Directory.CreateDirectory(root);
            string P(string n) => Path.Combine(root, "M" + n, "View", n + ".s5v");
            var file = Path.Combine(root, "state", "view-recent.json");

            Environment.SetEnvironmentVariable(RecentProjects.PathEnv, null);
            Check(OperatingSystem.IsWindows() || RecentProjects.DefaultPath() == real, "default file ~/.local/state/studio500/view-recent.json (" + RecentProjects.DefaultPath() + ")");
            Environment.SetEnvironmentVariable(RecentProjects.PathEnv, file);
            Check(RecentProjects.DefaultPath() == file, "STUDIO500_VIEW_RECENT overrides the file");

            var r = new RecentProjects(file);
            Check(r.Items.Count == 0 && !File.Exists(file), "starts empty; nothing written until a change");
            int changed = 0; r.Changed += () => changed++;
            r.Add(P("A")); r.Add(P("B")); r.Add(P("C"));
            Check(r.Items.SequenceEqual(new[] { P("C"), P("B"), P("A") }), "newest first");
            Check(changed == 3 && File.Exists(file) && !File.Exists(file + ".tmp"), "each change persisted atomically (no .tmp left), Changed raised");
            r.Add(P("A"));
            Check(r.Items.SequenceEqual(new[] { P("A"), P("C"), P("B") }), "re-adding moves to the top (no duplicate)");
            r.Add(Path.Combine(root, "MA", "View", "..", "View", "A.s5v"));
            Check(r.Items.Count == 3 && r.Items[0] == P("A"), "dedup by full path (.. normalized)");
            var n0 = changed; r.Add(P("A"));
            Check(changed == n0, "adding the top entry again: no write");
            r.Add(Path.Combine(root, "x.hmi.json")); r.Add(Path.Combine(root, "x.s5r")); r.Add(null); r.Add("");
            Check(r.Items.Count == 3, "only .s5v files are recorded (legacy .hmi.json, .s5r, empty ignored)");

            var r2 = new RecentProjects(file);
            Check(r2.Items.SequenceEqual(r.Items), "persisted: a new instance reads the same list in order");
            using (var d = JsonDocument.Parse(File.ReadAllText(file)))
                Check(d.RootElement.GetProperty("version").GetInt32() == 1 && d.RootElement.GetProperty("recent").GetArrayLength() == 3, "file is {version: 1, recent: [...]}");

            for (int i = 0; i < 14; i++) r.Add(P("N" + i));
            Check(r.Items.Count == RecentProjects.Max && RecentProjects.Max == 10 && r.Items[0] == P("N13") && r.Items[9] == P("N4"), "capped at 10, oldest dropped");
            Check(new RecentProjects(file).Items.Count == 10, "cap persisted");

            r.Rename(P("N8"), P("R8"));
            Check(r.Items.ToList().IndexOf(P("R8")) == 5 && !r.Items.Contains(P("N8")), "Rename keeps the entry's place under the new path");
            r.Rename(P("nope"), P("X"));
            Check(!r.Items.Contains(P("X")), "Rename of an unlisted path adds nothing");
            Check(r.Remove(P("N10")) && !r.Items.Contains(P("N10")) && r.Items.Count == 9, "Remove (Delete Project / stale entry)");
            Check(!r.Remove(P("N10")), "Remove of an unlisted path is a no-op");

            r.Clear();
            Check(r.Items.Count == 0 && new RecentProjects(file).Items.Count == 0, "Clear Recent empties and persists");

            File.WriteAllText(file, "{ not json");
            Check(new RecentProjects(file).Items.Count == 0, "damaged file reads as empty (no exception)");
            File.WriteAllText(file, "{\"version\":1,\"recent\":[\"" + P("A").Replace("\\", "\\\\") + "\",\"" + P("A").Replace("\\", "\\\\") + "\",\"/x/legacy.hmi.json\",5]}");
            var r3 = new RecentProjects(file);
            Check(r3.Items.Count == 1 && r3.Items[0] == P("A"), "load drops duplicates, non-.s5v and non-string entries");

            var mem = new RecentProjects(null);
            mem.Add(P("A"));
            Check(mem.Items.Count == 1 && mem.FilePath is null, "null path: memory only (render tests, captures)");

            var blocker = Path.Combine(root, "blocker"); File.WriteAllText(blocker, "x");
            bool threw = false;
            try { var bad = new RecentProjects(Path.Combine(blocker, "r.json")); bad.Add(P("A")); Check(bad.Items.Count == 1, "unwritable file: list still works in memory"); }
            catch { threw = true; }
            Check(!threw, "I/O errors never throw");

            var lbl = RecentProjects.Label("/home/user/Bartlow/Projects/MACHINE 1/View/Sample-Station.s5v");
            Check(lbl == "Sample-Station.s5v   (.../MACHINE 1/View)", "label: " + lbl);
            Check(!lbl.Contains('\u2014') && !lbl.Contains('\u2013'), "label has no em or en dash");

            Check(RealSig() == realBefore, "real ~/.local/state/studio500/view-recent.json not touched");
        }
        finally
        {
            Environment.SetEnvironmentVariable(RecentProjects.PathEnv, oldEnv);
            try { Directory.Delete(root, true); } catch { /* ignore */ }
        }
    }
}
