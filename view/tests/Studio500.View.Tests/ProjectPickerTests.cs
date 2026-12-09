using Studio500.View.Comms;

/// <summary>picker: 0.3.12.4 Studio 500 Project Picker rules (list, filter, crumbs, Copy / Rename / Delete through
/// ProjectManager, protected paths, File > Recent). No window. Usage: Studio500.View.Tests picker [projectFolder]</summary>
static class ProjectPickerTests
{
    static readonly string[] Exts = [".s5v", ".s5r", ".hmi.json"];

    public static void Run(Action<bool, string> Check, string projectFolder)
    {
        var root = Path.Combine(Path.GetTempPath(), "studio500-view-picker-" + Guid.NewGuid().ToString("N")[..8]);
        var projects = Path.Combine(root, "Bartlow", "Projects");
        var shipped = Path.Combine(root, "Bartlow", ViewLegacyNames.InstallFolder, "projects");
        var logic = Path.Combine(root, "Bartlow", "Projects", "MACH", "Logic");
        Directory.CreateDirectory(projects);
        Directory.CreateDirectory(shipped);
        Directory.CreateDirectory(logic);
        Directory.CreateDirectory(Path.Combine(projects, "Sub"));
        var recentPath = Path.Combine(root, "view-recent.json");
        var recent = new RecentProjects(recentPath);
        try
        {
            var src = NewProject.Create(new NewProjectOptions { Name = "Alpha", Location = projects, Title = "ALPHA", EndpointHost = "127.0.0.1", EndpointPort = 44878 });
            var s5v = Path.Combine(projects, "Alpha.s5v");
            ViewFile.SaveS5v(src, s5v);
            Check(File.Exists(s5v), "picker fixture Alpha.s5v exists: " + s5v);
            recent.Add(s5v);

            File.WriteAllText(Path.Combine(projects, "notes.txt"), "ignore");
            File.WriteAllText(Path.Combine(projects, "Beta.s5r"), "not-a-real-runtime");
            var list = ProjectPicker.List(projects, Exts);
            var folders = list.TakeWhile(e => e.IsFolder).ToList();
            var files = list.SkipWhile(e => e.IsFolder).ToList();
            Check(folders.Count == list.Count(e => e.IsFolder) && folders.Any(e => e.Name == "Sub") && files.Any(e => e.Name == Path.GetFileName(s5v) && e.Type == ".s5v") && files.All(e => !e.IsFolder),
                "folders first, then .s5v: " + string.Join(", ", list.Select(e => e.Type + " " + e.Name)));
            Check(list.Any(e => e.Name == "Beta.s5r" && e.Type == ".s5r") && list.All(e => e.Name != "notes.txt"),
                "the extension filter keeps .s5r and drops notes.txt");
            var filtered = ProjectPicker.List(projects, Exts, "alp");
            Check(filtered.Any(e => e.Name.StartsWith("Alpha", StringComparison.OrdinalIgnoreCase)) && filtered.All(e => !e.Name.Contains("Beta", StringComparison.OrdinalIgnoreCase)),
                "Filter... is a case-insensitive name contains");
            Check(ProjectPicker.FormatSize(512) == "512 B" && ProjectPicker.FormatSize(2048).EndsWith("KB"), "size column formatting");

            var crumbs = ProjectPicker.Crumbs(projects, Path.Combine(projects, "Sub"));
            Check(crumbs[0].Path == Path.GetFullPath(projects) && crumbs[^1].Label == "Sub", "breadcrumb starts at Projects and ends at Sub");
            Check(ProjectPicker.Tilde(projects).Replace('\\', '/').EndsWith("Bartlow/Projects") || ProjectPicker.Tilde(projects).Contains("Bartlow"),
                "Tilde path: " + ProjectPicker.Tilde(projects));

            Check(ProjectPicker.SuggestCopyName(s5v, Exts) == "Alpha-Copy", "copy suggestion is a safe name Alpha-Copy");
            var err = ProjectPicker.Copy(s5v, "Alpha-Copy", Exts, out var copy);
            Check(err is null && File.Exists(copy) && Path.GetFileName(copy) == "Alpha-Copy.s5v", "Copy writes Alpha-Copy.s5v in the same folder: " + (err ?? copy));
            err = ProjectPicker.Copy(s5v, "Alpha-Copy", Exts, out _);
            Check(err is not null && err.Contains("already exists"), "Copy never overwrites: " + err);

            err = ProjectPicker.Rename(copy, "Alpha-Two", Exts, openFiles: null, out var renamed, recent);
            Check(err is null && File.Exists(renamed) && !File.Exists(copy) && Path.GetFileName(renamed) == "Alpha-Two.s5v", "Rename to Alpha-Two.s5v: " + (err ?? renamed));

            // protected: open file, Logic/, shipped, .s5r
            err = ProjectPicker.Rename(s5v, "Nope", Exts, openFiles: [s5v], out _, recent);
            Check(err is not null && err.Contains("open now"), "Rename refuses a file that is open: " + err);
            var logicFile = Path.Combine(logic, "x.s5v");
            File.WriteAllText(logicFile, "x");
            var lg = ProjectPicker.ProtectedReason(logicFile);
            Check(lg is not null && lg.Contains("Logic/"), "Logic/ is refused: " + lg);
            var ship = Path.Combine(shipped, "Shipped.s5v");
            File.Copy(s5v, ship);
            var sh = ProjectPicker.ProtectedReason(ship, appDir: Path.Combine(root, "Bartlow", ViewLegacyNames.InstallFolder));
            Check(sh is not null && sh.Contains("shipped", StringComparison.OrdinalIgnoreCase), "the legacy install folder projects/ is refused: " + sh);
            var rPlan = ProjectPicker.DeletePlan(Path.Combine(projects, "Beta.s5r"));
            Check(rPlan.Refusal is not null && rPlan.Refusal.Contains(".s5r"), "Delete of a .s5r is refused: " + rPlan.Refusal);

            var plan = ProjectPicker.DeletePlan(renamed);
            Check(plan.Refusal is null && plan.Paths.Any(x => x.EndsWith("Alpha-Two.s5v", StringComparison.OrdinalIgnoreCase)),
                "Delete plan lists the exact .s5v path: " + string.Join(", ", plan.Paths));
            err = ProjectPicker.Delete(renamed, openFiles: null, recent);
            Check(err is null && !File.Exists(renamed), "Delete removes Alpha-Two.s5v");
            Check(!recent.Items.Any(i => i.EndsWith("Alpha-Two.s5v", StringComparison.OrdinalIgnoreCase)),
                "Delete removes the File > Recent entry");

            var folderWhy = ProjectPicker.ProtectedReason(Path.Combine(projects, "Sub"));
            Check(folderWhy is not null && folderWhy.Contains("Folders"), "folders are never deleted from the picker: " + folderWhy);

            var (cmd, args) = ProjectPicker.ShowInFolderCommand(s5v);
            Check(cmd == "xdg-open" && args.Contains(Path.GetDirectoryName(s5v)!), "Show in Folder is xdg-open on the parent folder");

            // the suite a8999b6: case-insensitive Copy/Rename collision; Delete refuses original/ and the file open now.
            var clashErr = ProjectPicker.CheckNewName(s5v, "ALPHA", Exts, out _);
            Check(clashErr is not null && clashErr.Contains("already exists") && clashErr.Contains(Path.GetFileName(s5v)),
                "Copy/Rename refuses alpha vs ALPHA case-insensitively: " + clashErr);
            var origDir = Path.Combine(projects, "original");
            Directory.CreateDirectory(origDir);
            var orig = Path.Combine(origDir, "Kept.s5v");
            File.Copy(s5v, orig);
            var origWhy = ProjectPicker.ProtectedReason(orig);
            Check(origWhy is not null && origWhy.Contains("original/"), "Delete/Copy/Rename refuse original/: " + origWhy);
            var delOpen = ProjectPicker.DeletePlan(s5v, openFiles: [s5v]);
            Check(delOpen.Refusal is not null && delOpen.Refusal.Contains("open now"), "Delete refuses the file that is open now: " + delOpen.Refusal);
        }
        finally
        {
            try { Directory.Delete(root, true); } catch { }
        }
    }
}
