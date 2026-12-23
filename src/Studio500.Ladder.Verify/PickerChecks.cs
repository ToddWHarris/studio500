// Copyright (c) Bartlow Enterprises. All rights reserved.
// Logic 1.7.10 / Launcher 1.1.13 (spec agreed with): the Studio 500 Project Picker
// (src/Studio500.Desktop/ProjectPickerWindow.cs). The UI-free rules (ProjectPicker) on a temp folder, plus the wiring in
// Logic, Machine Sim and the Launcher. The real windows run in the box check STUDIO500_PICKER_CHECK. Offline, temp only.
using Studio500.Core.Studio;
using Studio500.Desktop;

namespace Studio500.Ladder.Verify;

static class PickerChecks
{
    public static void Run(Action<string, bool, string?> C3, Action<string> Info, string? repoRoot)
    {
        void C(string l, bool c, string? d = "") => C3(l, c, d);
        var root = repoRoot ?? "";
        string Src(string rel) { var p = Path.Combine(root, "src", rel); return File.Exists(p) ? File.ReadAllText(p) : ""; }
        Info("Logic 1.7.10 / Launcher 1.1.13: Studio 500 Project Picker");
        C("1.7.10+: LogicRevision.Version is 1.8.0", PunchListChecks.VersionAtLeast(Src("Studio500.Desktop/LogicRevision.cs"), "1.8.0"));
        C("1.1.13+: LauncherRevision.Version is 1.2.0", PunchListChecks.VersionAtLeast(Src("Studio500.Launcher/LauncherRevision.cs"), "1.2.0"));

        // D04: Machine Sim opened on a file that fails to load.
        {
            var bad = Path.Combine(Path.GetTempPath(), "s5-verify-d04-" + Environment.ProcessId + ".sim.json");
            try
            {
                File.WriteAllText(bad, "{ this is not a sim file");
                var d = Studio500.Sim.SimJson.Load(bad, out var errs);
                var lbl = MachineSimWindow.FailedLoadLabel(Path.GetFileName(bad));
                C("D04: a corrupt sim file does not load and reports at least one error", d is null && errs.Count > 0, string.Join(";", errs));
                C("D04: the title text for a failed load names the file and says it could not be loaded, not untitled", lbl.Contains(Path.GetFileName(bad), StringComparison.Ordinal) && lbl.Contains("could not be loaded", StringComparison.Ordinal) && !lbl.Contains("untitled", StringComparison.Ordinal), lbl);
                var w = Src("Studio500.Desktop/MachineSimWindow.cs");
                C("D04: the constructor remembers the failed file and the window shows an 'Could not open' dialog when it opens; New and a good Open clear it",
                    w.Contains("_failedLoadName = Path.GetFileName(path)", StringComparison.Ordinal) && w.Contains("\"Could not open \" + _failedLoadName", StringComparison.Ordinal)
                    && w.Contains("_loadErrors = null; _failedLoadName = null; ShowEditor();", StringComparison.Ordinal) && w.Contains("_loadErrors = null; _failedLoadName = null; _sel = null;", StringComparison.Ordinal));
                C("D04: the failed file is never written (Save path stays null, so Save asks for a name)", w.Contains("else { _loadErrors = errs; _failedLoadName", StringComparison.Ordinal) && !w.Contains("_failedLoadName; _path", StringComparison.Ordinal));
            }
            finally { try { File.Delete(bad); } catch { } }
        }
        var exts = new[] { ".s5l" };
        var tmp = Path.Combine(Path.GetTempPath(), "s5-verify-picker-" + Environment.ProcessId);
        var savedRecent = RecentStore.PathOverride;
        try
        {
            if (Directory.Exists(tmp)) Directory.Delete(tmp, true);
            string Put(string rel) { var p = Path.Combine(tmp, rel); Directory.CreateDirectory(Path.GetDirectoryName(p)!); File.WriteAllText(p, "data-" + rel); return p; }
            var a = Put("b/A.s5l"); Put("b/c.S5L"); Put("b/x.txt"); Put("zeta/q.s5l"); Put("Alpha/q.s5l"); Put(".hid/h.s5l"); var keep = Put("original/keep.s5l"); Put("top.s5l");
            RecentStore.PathOverride = Path.Combine(tmp, ".r", "recent.json");
            var top = ProjectPicker.List(tmp, exts).Select(e => e.Name).ToList();
            C("list: folders first then files, each case-insensitive alphabetical, hidden left out", top.SequenceEqual(new[] { "Alpha", "b", "original", "zeta", "top.s5l" }), string.Join(",", top));
            var inB = ProjectPicker.List(Path.Combine(tmp, "b"), exts);
            C("list: only the caller's extensions (case-insensitive); Type is the lower-case extension",
                inB.Select(e => e.Name).SequenceEqual(new[] { "A.s5l", "c.S5L" }) && inB.All(e => e.Type == ".s5l") && inB.All(e => e.Size > 0));
            C("filter: case-insensitive contains", ProjectPicker.List(tmp, exts, "ALP").Select(e => e.Name).SequenceEqual(new[] { "Alpha" }));
            C("types: Folder, .s5s, longest extension (.hmi.json)", ProjectPicker.TypeOf("/x", true, exts) == "Folder"
                && ProjectPicker.TypeOf("/x/a.hmi.json", false, new[] { ".json", ".hmi.json" }) == ".hmi.json");
            C("size text: B, KB, MB", ProjectPicker.FormatSize(12) == "12 B" && ProjectPicker.FormatSize(2048) == "2 KB" && ProjectPicker.FormatSize(3 * 1024 * 1024) == "3 MB");
            var crumbs = ProjectPicker.Crumbs(tmp, Path.Combine(tmp, "b"));
            C("breadcrumb: root then each folder below it", crumbs.Count == 2 && crumbs[0].Path == tmp && crumbs[1] == ("b", Path.Combine(tmp, "b")));
            var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            C("breadcrumb: the Projects root shows as ~/Bartlow/Projects", ProjectPicker.Tilde(Path.Combine(home, "Bartlow", "Projects")) == "~" + Path.DirectorySeparatorChar + "Bartlow" + Path.DirectorySeparatorChar + "Projects");
            C("names: extension kept (B or B.s5l -> B.s5l)", ProjectPicker.TargetName(a, "B", exts) == "B.s5l" && ProjectPicker.TargetName(a, "B.s5l", exts) == "B.s5l");
            C("names: copy suggestion \"A - Copy\"", ProjectPicker.SuggestCopyName(a, exts) == "A - Copy");
            C("copy: new file in the same folder, source kept", ProjectPicker.Copy(a, "A2", exts, out var t1) is null && File.Exists(t1) && File.Exists(a)
                && Path.GetDirectoryName(t1) == Path.GetDirectoryName(a) && File.ReadAllText(t1) == File.ReadAllText(a));
            C("copy / rename refuse an existing target, empty or path names", ProjectPicker.Copy(a, "c", exts, out _)!.Contains("already exists")
                && ProjectPicker.Rename(a, "A2", exts, null, out _)!.Contains("already exists") && ProjectPicker.Copy(a, "", exts, out _) is not null
                && ProjectPicker.Copy(a, "../up", exts, out _) is not null && File.ReadAllText(Path.Combine(tmp, "b", "c.S5L")) == "data-b/c.S5L");
            RecentStore.Record(a, RecentKind.Logic);
            C("rename: moves in the same folder and the recent list follows", ProjectPicker.Rename(a, "Z", exts, null, out var t2) is null && File.Exists(t2) && !File.Exists(a)
                && RecentStore.Load().Any(i => i.Path == t2) && !RecentStore.Load().Any(i => i.Path == a));
            C("rename / delete refuse the file open in the module", ProjectPicker.Rename(t2, "Y", exts, new[] { t2 }, out _) is not null && ProjectPicker.Delete(t2, new[] { t2 }) is not null && File.Exists(t2));
            C("original/: copy, rename and delete refused", ProjectPicker.Delete(keep, null)!.Contains("original/") && ProjectPicker.Rename(keep, "k2", exts, null, out _) is not null
                && ProjectPicker.Copy(keep, "k3", exts, out _) is not null && File.Exists(keep) && Directory.GetFiles(Path.Combine(tmp, "original")).Length == 1);
            C("References, the legacy references folder and the legacy View install folder are never changed", ProjectPicker.ProtectedReason("/x/References/a.s5l") is not null
                && ProjectPicker.ProtectedReason(Path.Combine(home, Studio500.Core.LegacyNames.ReferencesFolder, "a.s5l")) is not null && ProjectPicker.ProtectedReason(Path.Combine(home, "Bartlow", Studio500.Core.LegacyNames.ViewInstallFolder, "a.s5l")) is not null);
            C("folders are never deleted", ProjectPicker.Delete(Path.Combine(tmp, "zeta"), null) is not null && Directory.Exists(Path.Combine(tmp, "zeta")));
            C("delete: removes the file and its recent entry", ProjectPicker.Delete(t2, null) is null && !File.Exists(t2) && !RecentStore.Load().Any(i => i.Path == t2));
            var (f, args) = ProjectPicker.ShowInFolderCommand(t1);
            C("Show in Folder: xdg-open on the parent folder (Linux)", !OperatingSystem.IsLinux() || (f == "xdg-open" && args == "\"" + Path.Combine(tmp, "b") + "\""), f + " " + args);
        }
        catch (Exception ex) { C("picker rules", false, ex.Message); }
        finally { RecentStore.PathOverride = savedRecent; try { Directory.Delete(tmp, true); } catch { } }
        C("cleanup: the temp folder is removed", !Directory.Exists(tmp));

        var pw = Src("Studio500.Desktop/ProjectPickerWindow.cs");
        C("window: 760x500, resizable, \"Open <Module> Project\" / \"Open Project\", Studio 500 theme",
            pw.Contains("Width = 760; Height = 500;", StringComparison.Ordinal) && pw.Contains("CanResize = true", StringComparison.Ordinal)
            && pw.Contains("\"Open Project\" : \"Open \" + Module + \" Project\"", StringComparison.Ordinal) && pw.Contains("RequestedThemeVariant = StudioUi.CurrentVariant", StringComparison.Ordinal));
        C("window: Up, Projects, breadcrumb, Filter..., Browse system..., Open, Cancel; menu Open / Copy... / Rename... / Delete... / Show in Folder",
            new[] { "\"Up\"", "\"Projects\"", "\"Filter...\"", "\"Browse system...\"", "\"Open\"", "\"Cancel\"", "\"Copy...\"", "\"Rename...\"", "\"Delete...\"", "\"Show in Folder\"" }.All(t => pw.Contains(t, StringComparison.Ordinal)));
        C("keys: Enter, Escape, Backspace (not in Filter), Delete (not in Filter)", pw.Contains("case Key.Enter:", StringComparison.Ordinal) && pw.Contains("case Key.Escape:", StringComparison.Ordinal)
            && pw.Contains("case Key.Back when !inFilter:", StringComparison.Ordinal) && pw.Contains("case Key.Delete when !inFilter:", StringComparison.Ordinal));
        C("delete confirmation: exact path, Delete and Cancel, Cancel focused and default, no typed name",
            pw.Contains("new Button { Content = \"Cancel\", MinWidth = 90, IsCancel = true, IsDefault = true }", StringComparison.Ordinal)
            && pw.Contains("cancel.Focus()", StringComparison.Ordinal) && !pw.Contains("Type the project name", StringComparison.OrdinalIgnoreCase));
        C("no em or en dashes in ProjectPickerWindow.cs", !pw.Contains('\u2014') && !pw.Contains('\u2013'));
        var mw = Src("Studio500.Desktop/MainWindow.cs");
        C("Logic File > Open / toolbar / Ctrl+O / palette: picker (.s5l, plus RSLogix .RSS read-only since rss-read-20261205), then Save / Don't Save / Cancel before replacing",
            mw.Contains("ProjectPickerWindow.Pick(this, LogicPickerOptions(current))", StringComparison.Ordinal)
            && mw.Contains("if (path is null) return;\n        if (!await ConfirmSave(\"open another file\")) return;\n        OpenPath(path);", StringComparison.Ordinal)
            && mw.Contains("Extensions = new[] { \".s5l\", \".rss\" }", StringComparison.Ordinal));
        var sim = Src("Studio500.Desktop/MachineSimWindow.cs");
        C("Machine Sim File > Open / toolbar: picker (.s5s), then Save / Don't Save / Cancel; open stays stopped",
            sim.Contains("ProjectPickerWindow.Pick(this, SimPickerOptions(_path))", StringComparison.Ordinal) && sim.Contains("ConfirmSwitch(\"open another sim\")", StringComparison.Ordinal)
            && sim.Contains("Extensions = new[] { \".s5s\" }", StringComparison.Ordinal) && !sim.Replace("stop ? await c.Pause() : await c.Run()", "", StringComparison.Ordinal).Contains(".Run(", StringComparison.Ordinal));
        var lw = Src("Studio500.Launcher/LauncherWindow.cs");
        C("Launcher Existing Project (.s5l .s5s .s5v .s5r) and View Project (.s5v .s5r) open the picker; picker linked into the Launcher",
            lw.Contains("ProjectPickerWindow.Pick(this, ExistingPickerOptions)", StringComparison.Ordinal) && lw.Contains("ProjectPickerWindow.Pick(this, ViewPickerOptions)", StringComparison.Ordinal)
            && lw.Contains("Extensions = new[] { \".s5l\", \".s5s\", \".s5v\", \".s5r\" }", StringComparison.Ordinal) && lw.Contains("Extensions = new[] { \".s5v\", \".s5r\" }", StringComparison.Ordinal)
            && Src("Studio500.Launcher/Studio500.Launcher.csproj").Contains("ProjectPickerWindow.cs", StringComparison.Ordinal));
    }
}
