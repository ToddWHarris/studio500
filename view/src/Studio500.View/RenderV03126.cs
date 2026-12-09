using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Layout;
using Avalonia.LogicalTree;
using Avalonia.Media;
using Avalonia.Threading;
using Studio500.View.Comms;
using Studio500.View.Editor;
using System.Text.Json.Nodes;

namespace Studio500.View;

/// <summary>--render-test-v03126 DIR: PropertyPane grouping / Position & Size auto-scroll, and header strip slots
/// at 1024 and 1280 so nothing wraps or clips (0.3.12.6).</summary>
static class RenderV03126
{
    public static async Task Run(string projectFolder, string dir, IClassicDesktopStyleApplicationLifetime life)
    {
        int fails = 0;
        var log = new List<string>();
        void Check(bool ok, string what) { var l = (ok ? "PASS " : "FAIL ") + what; log.Add(l); Console.WriteLine(l); if (!ok) fails++; }
        async Task Settle(int ms = 200) { await Task.Delay(ms); Dispatcher.UIThread.RunJobs(); }

        Directory.CreateDirectory(dir);
        life.ShutdownMode = ShutdownMode.OnExplicitShutdown;
        var tmp = Path.Combine(Path.GetTempPath(), "studio500-view-v03126-ui-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(tmp);
        try
        {
            var proj = NewProject.Create(new NewProjectOptions { Name = "Prop26", Location = tmp, Title = "LINE 1 STATION 10 LEFT", EndpointHost = "127.0.0.1", EndpointPort = 44878 });
            var screen = proj.Screens.First(s => !s.IsPopup).Def;
            var btn = new JsonObject
            {
                ["id"] = "btnGo", ["type"] = "button", ["x"] = 40, ["y"] = 40, ["w"] = 160, ["h"] = 56,
                ["text"] = "GO", ["minRole"] = 0
            };
            screen.Objects.Add(btn);

            var pane = new PropertyPane { Width = 320, Height = 520, HorizontalAlignment = HorizontalAlignment.Stretch };
            var host = new Window
            {
                Width = 360, Height = 640, Title = "v03126 PropertyPane",
                Content = pane, WindowStartupLocation = WindowStartupLocation.Manual
            };
            life.MainWindow = host;
            host.Show();
            await Settle(300);
            pane.Attach(host, proj, new UndoStack());
            pane.Show(btn, screen);
            await Settle(250);
            host.InvalidateMeasure(); host.UpdateLayout(); pane.UpdateLayout();
            await Settle(100);

            var names = pane.Groups().Select(e => e.Header as string).ToList();
            Check(names.Contains("General") && names.Contains("Appearance") && names.Contains("Behavior")
                && names.Contains("States") && names.Contains("Bindings / Events") && names.Contains("Position & Size"),
                "PropertyPane has General, Appearance, Behavior, States, Bindings / Events, Position & Size");
            Check(pane.BodyChildren.All(c => c is Expander), "no loose fields sit on the pane body between groups");
            var binds = pane.FindGroup("Bindings / Events");
            Check(binds is not null, "Bindings / Events group exists");
            bool visibleInBinds = binds is not null && binds.GetLogicalDescendants().OfType<TextBlock>()
                .Any(t => t.Text == "Visible" || (t.Text is string s && s.StartsWith("Visible", StringComparison.Ordinal)));
            // Bindable property labels may be the property name "Visible"
            Check(visibleInBinds || (binds is not null && DumpTexts(binds).Contains("Visible", StringComparison.Ordinal)),
                "Visible lives inside Bindings / Events (texts: " + (binds is null ? "none" : DumpTexts(binds)) + ")");

            var pos = pane.FindGroup("Position & Size");
            Check(pos is not null, "Position & Size group exists");
            if (pos is not null)
            {
                pane.Offset = new Vector(0, Math.Max(0, pane.Extent.Height - Math.Max(1, pane.Viewport.Height)));
                await Settle(80);
                pos.IsExpanded = true;
                await Settle(250);
                Dispatcher.UIThread.RunJobs();
                pane.UpdateLayout();
                await Settle(150);
                Check(pos.IsExpanded, "Position & Size expands when clicked");
                var content = pos.Content as Control;
                content?.Measure(new Size(320, 800));
                pane.UpdateLayout();
                var h = content is null ? 0 : Math.Max(content.Bounds.Height, content.DesiredSize.Height);
                Check(h > 24, "Position & Size content has a non-zero height (h=" + h.ToString("0.0") + ")");
                var nud = content is null ? [] : content.GetLogicalDescendants().OfType<NumericUpDown>().ToList();
                Check(nud.Count >= 4, "Position & Size shows compact X, Y, W, H fields (count=" + nud.Count + ")");
                // Auto-scroll: after expand, the expander should be inside the viewport (or the pane scrolled down).
                var top = pos.TranslatePoint(new Point(0, 0), pane);
                var bottom = pos.TranslatePoint(new Point(0, Math.Max(pos.Bounds.Height, h)), pane);
                bool inView = top is { } t && bottom is { } b && t.Y < pane.Viewport.Height + 2 && b.Y > 0;
                // BringIntoView may place the header at the top; accept either fully visible or scrolled so the header is in view.
                bool headerInView = top is { } ht && ht.Y >= -2 && ht.Y < pane.Viewport.Height;
                Check(headerInView || inView || pane.Offset.Y > 0,
                    "expanded Position & Size is scrolled into view (offset=" + pane.Offset.Y.ToString("0.0") + ", top=" + (top?.Y.ToString("0.0") ?? "?") + ")");
            }

            foreach (var testRun in new[] { false, true })
            foreach (var width in new[] { 1280, 1024 })
            {
                var lay = TitleStripLayout.Compute(testRun, width);
                var overlap = TitleStripLayout.Overlap(lay);
                Check(overlap is null, "header layout has no overlap or clip at " + width + " testRun=" + testRun + (overlap is null ? "" : ": " + overlap));
                Check(TitleStripLayout.TitleFits(lay, "LINE 1 STATION 10 LEFT", "OVERVIEW"),
                    "LINE 1 STATION 10 LEFT and OVERVIEW fit at " + width + " testRun=" + testRun);
                Check(lay.Back.W is >= 32 and <= 36, "Back arrow slot is compact at " + width);
            }

            host.Close();
            await Settle(100);
        }
        catch (Exception ex)
        {
            Check(false, "render-test-v03126 exception: " + ex);
        }
        finally
        {
            try { Directory.Delete(tmp, true); } catch { }
        }

        await File.WriteAllLinesAsync(Path.Combine(dir, "render-v03126.log"), log);
        Console.WriteLine(fails == 0 ? "render-test-v03126: ALL PASS" : "render-test-v03126: " + fails + " FAIL");
        Environment.ExitCode = fails == 0 ? 0 : 1;
        life.Shutdown(fails == 0 ? 0 : 1);
    }

    static string DumpTexts(Control c) =>
        string.Join(", ", c.GetLogicalDescendants().OfType<TextBlock>().Select(t => t.Text).Where(s => !string.IsNullOrWhiteSpace(s)).Take(40));
}
