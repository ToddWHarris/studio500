using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Studio500.View.Comms;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;

namespace Studio500.View.Editor;

/// <summary>--design --capture-editor DIR: walk the designer surfaces and write PNGs, then exit.</summary>
static class CaptureEditor
{
    public static async Task Run(DesignerWindow w, string dir, IClassicDesktopStyleApplicationLifetime life)
    {
        Directory.CreateDirectory(dir);
        await Task.Delay(1500);
        Dispatcher.UIThread.RunJobs();
        int n = 1;
        async Task Shot(Control c, string name, int width, int height)
        {
            await Task.Delay(400);
            Dispatcher.UIThread.RunJobs();
            c.UpdateLayout();
            var bw = (int)Math.Ceiling(Math.Max(c.Bounds.Width, width > 0 ? 1 : 0));
            var bh = (int)Math.Ceiling(Math.Max(c.Bounds.Height, height > 0 ? 1 : 0));
            if (bw < 16 || bh < 16) { bw = width; bh = height; }
            // Prefer the laid-out size so SizeToContent windows are not padded with black.
            if (c.Bounds.Width >= 16 && c.Bounds.Height >= 16) { bw = (int)Math.Ceiling(c.Bounds.Width); bh = (int)Math.Ceiling(c.Bounds.Height); }
            var bmp = new RenderTargetBitmap(new PixelSize(bw, bh), new Vector(96, 96));
            bmp.Render(c);
            var path = Path.Combine(dir, $"{n++:00}-{name}.png");
            bmp.Save(path);
            Console.WriteLine("wrote " + path);
        }

        // 1. Wizard
        var wiz = new NewProjectWizard();
        wiz.Show(w);
        await Task.Delay(300);
        await Shot(wiz, "wizard", 580, 720);
        wiz.Close();

        // 2-5. Open a temp copy of Sample-Station so the repo project is not written.
        var src = FindSample();
        if (src is null)
        {
            Console.Error.WriteLine("capture-editor: no Sample-Station sample found");
            life.Shutdown();
            return;
        }
        var tmp = Path.Combine(Path.GetTempPath(), "studio500-view-editor-capture-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(tmp);
        var loaded = EditableProject.Load(src);
        var saved = ProjectWriter.Save(loaded, Path.Combine(tmp, loaded.Manifest.Station ?? Program.SampleName), backupPrev: false);
        w.OpenPath(saved.ManifestPath);
        await Task.Delay(500);

        await Shot(w, "canvas", 1480, 900);

        // Select the first object so the Properties pane fills.
        var screen = w.Canvas.Screen;
        var firstId = screen?.Objects.Select(o => (string?)o["id"]).FirstOrDefault(s => !string.IsNullOrWhiteSpace(s));
        if (firstId is not null) w.Canvas.Select(firstId);
        await Task.Delay(200);
        await Shot(w, "property-grid", 1480, 900);

        var pick = new TagBrowser(w.Project!, firstId is null ? "B3:0/2" : null);
        pick.Show(w);
        await Task.Delay(300);
        await Shot(pick, "tag-picker", 560, 480);
        pick.Close();

        w.ShowAlarmsPage();
        await Task.Delay(300);
        await Shot(w, "alarm-editor", 1480, 900);

        // Test Run (may show NO COMMS if the emulator is not on the selected port). STUDIO500_VIEW_CAPTURE_NO_TESTRUN=1 skips it, so
        // the capture opens no socket at all (used when no emulator window is open).
        if (Studio500.View.Comms.ViewEnv.Get("CAPTURE_NO_TESTRUN") == "1")
        {
            Console.WriteLine("capture-editor: Test Run skipped (STUDIO500_VIEW_CAPTURE_NO_TESTRUN=1)");
            try { Directory.Delete(tmp, recursive: true); } catch { /* ignore */ }
            life.Shutdown();
            return;
        }
        await TestRunHost.Start(w, w.Project!, Program.EndpointKey ?? "127.0.0.1:44878");
        await Task.Delay(1200);
        // The Test Run window is a MainWindow; grab every open window titled TEST RUN.
        foreach (var win in w.OwnedWindows.OfType<Window>().ToList())
        {
            if (win.Title?.StartsWith("TEST RUN", StringComparison.OrdinalIgnoreCase) == true)
            {
                await Shot(win, "testrun", MainWindow.W, MainWindow.H);
                break;
            }
        }
        // Fallback: search the lifetime windows.
        if (!Directory.GetFiles(dir, "*-testrun.png").Any() && life.Windows.OfType<MainWindow>().FirstOrDefault() is { } run)
            await Shot(run, "testrun", MainWindow.W, MainWindow.H);

        TestRunHost.Stop();
        try { Directory.Delete(tmp, recursive: true); } catch { /* ignore */ }
        life.Shutdown();
    }

    /// <summary>
    /// --design --capture-editor-live DIR --endpoint 127.0.0.1:44878:
    /// open a temp copy of Sample-Station, make a small unsaved edit, Test Run against a live emulator,
    /// write 06-testrun-live.png, then confirm the edit is still in the editor and the repo source is untouched.
    /// </summary>
    public static async Task RunLive(DesignerWindow w, string dir, IClassicDesktopStyleApplicationLifetime life)
    {
        Directory.CreateDirectory(dir);
        await Task.Delay(1500);
        Dispatcher.UIThread.RunJobs();
        var log = new StringBuilder();
        void L(string s) { log.AppendLine(s); Console.WriteLine(s); }

        var src = FindSample();
        if (src is null)
        {
            L("FAIL no Sample-Station sample found");
            File.WriteAllText(Path.Combine(dir, "06-testrun-live.log"), log.ToString());
            life.Shutdown();
            return;
        }
        var sourceRoot = Path.GetDirectoryName(src)!;
        var sourceFolder = Path.Combine(sourceRoot, Program.SampleName);
        var before = Fingerprint(sourceRoot, sourceFolder);
        L("source " + src);
        L("source fingerprint before " + before);

        var tmp = Path.Combine(Path.GetTempPath(), "studio500-view-editor-live-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(tmp);
        var loaded = EditableProject.Load(src);
        var saved = ProjectWriter.Save(loaded, Path.Combine(tmp, loaded.Manifest.Station ?? Program.SampleName), backupPrev: false);
        w.OpenPath(saved.ManifestPath);
        await Task.Delay(500);

        var overview = w.Project!.Screens.First(s => s.Def.Id.Equals("overview", StringComparison.OrdinalIgnoreCase));
        var lamp = overview.Def.Objects.FirstOrDefault(o => Str(o, "type") == "indicator")
                   ?? throw new InvalidOperationException("overview has no indicator to move");
        var panel = overview.Def.Objects.FirstOrDefault(o => Str(o, "type") == "panel" && !string.IsNullOrWhiteSpace(Str(o, "title")))
                    ?? throw new InvalidOperationException("overview has no titled panel to edit");
        var lampId = Str(lamp, "id");
        var panelId = Str(panel, "id");
        var oldX = Num(lamp, "x");
        var oldY = Num(lamp, "y");
        var oldTitle = Str(panel, "title");
        var newX = oldX + 24;
        var newTitle = oldTitle + " (EDIT)";
        lamp["x"] = newX;
        panel["title"] = newTitle;
        w.Canvas.Bind(overview.Def);
        w.Canvas.Select(lampId);
        w.Canvas.NotifyPropertyEdit();
        L($"edit lamp {lampId} x {oldX} -> {newX}, y stays {oldY}");
        L($"edit panel {panelId} title '{oldTitle}' -> '{newTitle}'");

        var endpoint = Program.EndpointKey ?? "127.0.0.1:44878";
        await TestRunHost.Start(w, w.Project!, endpoint);
        MainWindow? run = null;
        for (int i = 0; i < 50 && run is null; i++)
        {
            await Task.Delay(200);
            Dispatcher.UIThread.RunJobs();
            run = life.Windows.OfType<MainWindow>().FirstOrDefault(m => m.Title?.StartsWith("TEST RUN", StringComparison.OrdinalIgnoreCase) == true)
                  ?? w.OwnedWindows.OfType<MainWindow>().FirstOrDefault();
        }
        if (run is null)
        {
            L("FAIL Test Run window did not open");
            File.WriteAllText(Path.Combine(dir, "06-testrun-live.log"), log.ToString());
            TestRunHost.Stop();
            life.Shutdown();
            return;
        }

        // Wait for a good PCCC session (live values).
        var good = false;
        object? n711 = null, b300 = null;
        for (int i = 0; i < 40; i++)
        {
            await Task.Delay(250);
            Dispatcher.UIThread.RunJobs();
            if (run.Runtime.Poller.Quality == Quality.Good)
            {
                good = true;
                n711 = run.Runtime.Value("N7:11");
                b300 = run.Runtime.Value("B3:0/0");
                if (n711 is not null) break;
            }
        }
        L($"poller quality {run.Runtime.Poller.Quality} endpoint {run.Runtime.Endpoint.Host}:{run.Runtime.Endpoint.Port} good={good}");
        L($"live N7:11={n711} B3:0/0={b300}");

        run.Runtime.LoginAs("capture-engineer", 3);
        var guard = await run.Runtime.WriteAsync("B3:0/5", true);
        L("write B3:0/5 as Engineer (must be refused): " + (guard ?? "OK (UNEXPECTED)"));
        var also11 = await run.Runtime.WriteAsync("B3:0/11", true);
        var also12 = await run.Runtime.WriteAsync("B3:0/12", true);
        L("write B3:0/11 as Engineer (must be refused): " + (also11 ?? "OK (UNEXPECTED)"));
        L("write B3:0/12 as Engineer (must be refused): " + (also12 ?? "OK (UNEXPECTED)"));

        await Task.Delay(400);
        Dispatcher.UIThread.RunJobs();
        run.UpdateLayout();
        var bmp = new RenderTargetBitmap(new PixelSize(MainWindow.W, MainWindow.H), new Vector(96, 96));
        bmp.Render(run);
        var shot = Path.Combine(dir, "06-testrun-live.png");
        bmp.Save(shot);
        L("wrote " + shot);

        TestRunHost.Stop();
        await Task.Delay(300);
        Dispatcher.UIThread.RunJobs();

        var afterOverview = w.Project!.Screens.First(s => s.Def.Id.Equals("overview", StringComparison.OrdinalIgnoreCase)).Def;
        var lamp2 = afterOverview.Objects.First(o => Str(o, "id") == lampId);
        var panel2 = afterOverview.Objects.First(o => Str(o, "id") == panelId);
        var keptX = Num(lamp2, "x") == newX;
        var keptTitle = Str(panel2, "title") == newTitle;
        L($"edit still in editor: lamp x={Num(lamp2, "x")} ({(keptX ? "PASS" : "FAIL")}), title='{Str(panel2, "title")}' ({(keptTitle ? "PASS" : "FAIL")})");
        var dirty = w.Project.Dirty;
        L("project Dirty after Stop (expected true): " + dirty);

        var after = Fingerprint(sourceRoot, sourceFolder);
        var sourceUntouched = after == before;
        L("source fingerprint after  " + after);
        L("source untouched: " + (sourceUntouched ? "PASS" : "FAIL"));

        var guardOk = guard is not null && also11 is not null && also12 is not null
                      && guard.Contains("refused", StringComparison.OrdinalIgnoreCase)
                      && also11.Contains("refused", StringComparison.OrdinalIgnoreCase)
                      && also12.Contains("refused", StringComparison.OrdinalIgnoreCase);
        L("live values: " + (good && n711 is not null ? "PASS" : "FAIL"));
        L("hard guard during Test Run: " + (guardOk ? "PASS" : "FAIL"));
        L("RESULT: " + (good && n711 is not null && guardOk && keptX && keptTitle && sourceUntouched && dirty ? "PASS" : "FAIL"));

        File.WriteAllText(Path.Combine(dir, "06-testrun-live.log"), log.ToString());
        try { Directory.Delete(tmp, recursive: true); } catch { /* ignore */ }
        life.Shutdown();
    }

    static string Str(JsonObject o, string key) =>
        o[key] is JsonValue v && v.TryGetValue<string>(out var s) ? s : o[key]?.ToString() ?? "";

    static int Num(JsonObject o, string key)
    {
        if (o[key] is JsonValue v)
        {
            if (v.TryGetValue<int>(out var i)) return i;
            if (v.TryGetValue<double>(out var d)) return (int)d;
        }
        return 0;
    }

    static string Fingerprint(string manifestDir, string folder)
    {
        using var sha = SHA256.Create();
        var files = new List<string>();
        var man = Path.Combine(manifestDir, "Sample-Station.hmi.json");
        if (File.Exists(man)) files.Add(man);
        if (Directory.Exists(folder))
            files.AddRange(Directory.GetFiles(folder, "*", SearchOption.AllDirectories));
        foreach (var f in files.OrderBy(x => x, StringComparer.Ordinal))
        {
            var rel = Path.GetRelativePath(manifestDir, f);
            sha.TransformBlock(Encoding.UTF8.GetBytes(rel + "\n"), 0, rel.Length + 1, null, 0);
            var bytes = File.ReadAllBytes(f);
            sha.TransformBlock(bytes, 0, bytes.Length, null, 0);
        }
        sha.TransformFinalBlock(Array.Empty<byte>(), 0, 0);
        return Convert.ToHexString(sha.Hash!).ToLowerInvariant();
    }

    static string? FindSample()
    {
        foreach (var c in new[]
        {
            Path.Combine(AppContext.BaseDirectory, "projects", "Sample-Station.hmi.json"),
            Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "projects", "Sample-Station.hmi.json"))
        })
            if (File.Exists(c)) return c;
        return null;
    }
}
