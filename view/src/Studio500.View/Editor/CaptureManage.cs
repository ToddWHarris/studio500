using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Studio500.View.Comms;

namespace Studio500.View.Editor;

/// <summary>--design --capture-manage DIR (0.3.11.3, 0.3.12 .s5v): drive the Copy / Rename / Delete Project dialogs on temp folders,
/// write PNGs and PASS/FAIL lines, exit 0 only when all pass. Copies of the repo Sample-Station only; it is never changed.</summary>
static class CaptureManage
{
    static Exception? Record(Action a) { try { a(); return null; } catch (Exception e) { return e; } }

    public static async Task Run(DesignerWindow w, string dir, IClassicDesktopStyleApplicationLifetime life)
    {
        Directory.CreateDirectory(dir);
        int fails = 0, n = 1;
        void Check(bool ok, string what) { Console.WriteLine((ok ? "PASS " : "FAIL ") + what); if (!ok) fails++; }
        async Task Settle() { await Task.Delay(500); Dispatcher.UIThread.RunJobs(); }
        async Task Shot(Control c, string name)
        {
            await Settle();
            c.UpdateLayout();
            var bmp = new RenderTargetBitmap(new PixelSize(Math.Max(16, (int)Math.Ceiling(c.Bounds.Width)), Math.Max(16, (int)Math.Ceiling(c.Bounds.Height))), new Vector(96, 96));
            bmp.Render(c);
            var path = Path.Combine(dir, $"{n++:00}-{name}.png");
            bmp.Save(path);
            Console.WriteLine("wrote " + path);
        }
        var root = Path.Combine(Path.GetTempPath(), "studio500-view-manage-ui-" + Guid.NewGuid().ToString("N")[..8]);
        try
        {
            await Settle();
            Environment.SetEnvironmentVariable("XDG_CACHE_HOME", Path.Combine(root, "cache"));
            var projects = Path.Combine(root, "Projects");
            var machine = Path.Combine(projects, "Plant", "MACHINE 9");
            var view = Path.Combine(machine, "View");
            foreach (var sub in new[] { "Logic", "Sim", "View" }) Directory.CreateDirectory(Path.Combine(machine, sub));
            var s5l = Path.Combine(machine, "Logic", "MACHINE 9.s5l"); File.WriteAllBytes(s5l, System.Security.Cryptography.RandomNumberGenerator.GetBytes(2000));
            var s5s = Path.Combine(machine, "Sim", "MACHINE 9.s5s"); File.WriteAllBytes(s5s, System.Security.Cryptography.RandomNumberGenerator.GetBytes(900));
            string ShaOf(string f) => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(f)));
            var s5lSha = ShaOf(s5l); var s5sSha = ShaOf(s5s);
            var baseS5v = ProjectManager.Copy(Program.DefaultProject(), view, "baseline");
            await Shot(w, "start-page");

            // Copy
            var c = new ProjectManageDialog(ProjectManageDialog.Mode.Copy, baseS5v);
            c.Show(w);
            c.Fill(dest: view, name: "");
            Check(!c.OkEnabled, "Copy: button off with no name");
            c.Fill(name: "COPY-099");
            Check(c.OkEnabled && c.ListText.Contains(Path.Combine(view, "COPY-099.s5v")), "Copy: lists the target NAME.s5v");
            await Shot(c, "copy-dialog");
            await c.RunAsync();
            var copyV = Path.Combine(view, "COPY-099.s5v");
            Check(c.ResultPath == copyV && File.Exists(copyV) && !c.IsVisible, "Copy: made " + c.ResultPath);
            var c2 = new ProjectManageDialog(ProjectManageDialog.Mode.Copy, baseS5v); c2.Show(w); c2.Fill(dest: view, name: "COPY-099");
            await c2.RunAsync();
            Check(c2.ResultPath is null && c2.ErrorText.Contains("already exists"), "Copy: collision shown: " + c2.ErrorText);
            await Shot(c2, "copy-collision"); c2.Close();

            // Rename
            var r = new ProjectManageDialog(ProjectManageDialog.Mode.Rename, copyV); r.Show(w); r.Fill(name: "COPY-099B");
            Check(r.OkEnabled && r.ListText.Contains("COPY-099B.s5v"), "Rename: lists COPY-099.s5v -> COPY-099B.s5v");
            await Shot(r, "rename-dialog");
            await r.RunAsync();
            var renV = Path.Combine(view, "COPY-099B.s5v");
            Check(r.ResultPath == renV && File.Exists(renV) && !File.Exists(copyV), "Rename: " + r.ResultPath);
            var rl = new ProjectManageDialog(ProjectManageDialog.Mode.Rename, Program.DefaultProject()); rl.Show(w); rl.Fill(name: "X9");
            Check(!rl.OkEnabled && rl.ErrorText.Length > 0, "Rename: a legacy .hmi.json is refused: " + rl.ErrorText);
            await Shot(rl, "rename-legacy-refused"); rl.Close();

            // Delete: open it in the Designer first, then close back to the Start page (what Delete does for the open project)
            w.OpenPath(renV);
            await Settle();
            Check(w.HasProject, "Designer opened the renamed .s5v");
            w.CloseProjectForTest();
            await Settle();
            Check(!w.HasProject && w.Title!.EndsWith("HMI Designer"), "Close back to the Start page: " + w.Title);
            var d = new ProjectManageDialog(ProjectManageDialog.Mode.Delete, renV); d.Show(w);
            Check(d.ListText.Contains(renV) && !d.ListText.Contains("Logic") && !d.ListText.Contains("Sim"), "Delete: shows the exact path " + renV + " only (no Logic/, Sim/)");
            Check(!d.HasTypedNameBox, "Delete: no type-the-name box (0.3.12.3)");
            Check(d.OkEnabled, "Delete: button on for a valid, non-protected .s5v");
            await Settle();
            Check(d.CancelButton.IsDefault && d.CancelButton.IsCancel && d.CancelButton.IsFocused, "Delete: Cancel is the default (Enter), Escape and has the focus");
            await Shot(d, "delete-dialog");
            await d.RunAsync();
            Check(!File.Exists(renV) && File.Exists(baseS5v), "Delete: removed COPY-099B.s5v (baseline.s5v kept)");
            Check(ShaOf(s5l) == s5lSha && ShaOf(s5s) == s5sSha, "Logic/ .s5l and Sim/ .s5s byte-identical");

            // Delete refused: a legacy .hmi.json pair
            var dr = new ProjectManageDialog(ProjectManageDialog.Mode.Delete, Program.DefaultProject()); dr.Show(w);
            Check(!dr.OkEnabled && dr.ErrorText.Length > 0, "Delete: refused for a legacy / shipped project: " + dr.ErrorText);
            await Shot(dr, "delete-refused"); dr.Close();

            // Legacy open status, and the Designer refusing a compiled runtime
            w.OpenPath(Program.DefaultProject());
            await Settle();
            Check(w.HasProject && w.StatusText == ViewFile.LegacyOpenedNote, "legacy open status: " + w.StatusText);
            await Shot(w, "legacy-opened");
            var s5r = ViewFile.Compile(baseS5v, null, Program.Version).Path;
            Check(s5r == Path.Combine(machine, "Runtime", "baseline.s5r") && File.Exists(s5r), "Compile Runtime wrote <Machine>/Runtime/baseline.s5r");
            var rex = Record(() => EditableProject.Load(s5r));
            Check(rex is not null && rex.Message.Contains("compiled runtime") && rex.Message.Contains("open the .s5v source"), "the Designer refuses the .s5r: " + rex?.Message);
        }
        catch (Exception ex) { Check(false, "exception: " + ex); }
        finally { try { Directory.Delete(root, true); } catch { } }
        Console.WriteLine(fails == 0 ? "RESULT: PASS" : $"RESULT: FAIL ({fails})");
        Environment.Exit(fails == 0 ? 0 : 1);
    }
}
