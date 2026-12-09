using Studio500.View.Comms;

/// <summary>dirty: 0.3.12.3 unsaved-edit tracking in the model (no display). EditableProject.Dirty raises DirtyChanged
/// on every change (so the Designer * and "unsaved" never miss an edit that sets Dirty directly), the library edits that
/// set Dirty (PLC link, tag adds, auto-link) mark it, and Save clears it. Temp folders only.
/// Usage: Studio500.View.Tests dirty [projectFolder] [path.s5l]</summary>
static class DirtyTests
{
    public static void Run(Action<bool, string> Check, string projectFolder, string s5l1a)
    {
        var root = Path.Combine(Path.GetTempPath(), "studio500-view-dirty-" + Guid.NewGuid().ToString("N")[..8]);
        var oldCache = Environment.GetEnvironmentVariable("XDG_CACHE_HOME");
        Environment.SetEnvironmentVariable("XDG_CACHE_HOME", Path.Combine(root, "cache"));
        try
        {
            var machine = Path.Combine(root, "M"); var view = Path.Combine(machine, "View"); var logic = Path.Combine(machine, "Logic");
            Directory.CreateDirectory(view); Directory.CreateDirectory(logic);
            var s5v = Path.Combine(view, "D.s5v");
            ViewFile.Migrate(Path.GetFullPath(Path.Combine(projectFolder, "..", "Sample-Station.hmi.json")), s5v);
            var p = EditableProject.Load(s5v);
            int n = 0; p.DirtyChanged += () => n++;
            Check(!p.Dirty && n == 0, "loaded clean");
            p.Dirty = true; p.Dirty = true;
            Check(p.Dirty && n == 1, "Dirty = true raises DirtyChanged once (no repeat for the same value)");
            p.Dirty = false;
            Check(!p.Dirty && n == 2, "Dirty = false raises it again");
            File.Copy(s5l1a, Path.Combine(logic, "A.s5l"));
            p.Station.PlcProjectFile = null;
            n = 0;
            Check(PlcAutoLink.Apply(p).Kind == AutoLinkKind.Linked && p.Dirty && n == 1, "auto-link marks the project unsaved (event raised)");
            p.Dirty = false; n = 0;
            Check(PlcLink.SetPlcProjectFile(p, Path.Combine(logic, "A.s5l")) is null && p.Dirty && n == 1, "PLC project file change marks it unsaved");
            ViewFile.SaveS5v(p, s5v);
            Check(!p.Dirty && n == 2, "Save clears Dirty (event raised)");
            var re = EditableProject.Load(s5v);
            Check(!re.Dirty, "reloaded project is clean");
        }
        catch (Exception ex) { Check(false, "dirty threw: " + ex); }
        finally
        {
            Environment.SetEnvironmentVariable("XDG_CACHE_HOME", oldCache);
            try { Directory.Delete(root, true); } catch { }
        }
    }
}
