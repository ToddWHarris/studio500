using System.Text.Json.Nodes;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Input;
using Avalonia.VisualTree;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Studio500.View.Comms;

namespace Studio500.View;

/// <summary>--render-test-visibility DIR. Renders a synthetic screen with the real ScreenRenderer, seeds the poller
/// read cache (no PLC, the poller is never started, nothing is written), and checks that objects with a Visible tag are
/// shown at 1 or nonzero, hidden at 0, shown when there is no data, and that hidden objects cannot be clicked.
/// Writes PNGs and render-test.log to DIR, exits 0 on pass and 1 on fail.</summary>
static class RenderTest
{
    const string On = "B3:5/0", Off = "B3:5/1", W5 = "N7:11", W0 = "N7:12";

    static JsonObject Obj(string id, string type, double x, double y, double w, double h, string? vis, params (string k, JsonNode v)[] more)
    {
        var o = new JsonObject { ["id"] = id, ["type"] = type, ["x"] = x, ["y"] = y, ["w"] = w, ["h"] = h };
        if (vis is not null) o["visibleTag"] = vis;
        foreach (var (k, v) in more) o[k] = v;
        return o;
    }

    public static async Task Run(string projectFolder, string dir, IClassicDesktopStyleApplicationLifetime life)
    {
        int fails = 0;
        var log = new List<string>();
        void Check(bool ok, string what) { var l = (ok ? "PASS " : "FAIL ") + what; log.Add(l); Console.WriteLine(l); if (!ok) fails++; }
        Directory.CreateDirectory(dir);
        var tmp = Path.Combine(Path.GetTempPath(), "studio500-view-render-test-" + Guid.NewGuid().ToString("N")[..8]);
        try
        {
            // Work on a copy so the test picture never lands in the real project.
            var src = StationProject.Open(projectFolder).Folder;
            foreach (var f in Directory.GetFiles(src, "*", SearchOption.AllDirectories))
            {
                var dest = Path.Combine(tmp, Path.GetRelativePath(src, f));
                Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                File.Copy(f, dest);
            }
            var imgDir = Path.Combine(tmp, "images", "RenderTest");
            Directory.CreateDirectory(imgDir);
            var pix = new uint[32 * 32]; Array.Fill(pix, 0xFF2266AAu);
            ImageCodec.WritePngFile(Path.Combine(imgDir, "square.png"), 32, 32, pix);
            const string img = "images/RenderTest/square.png";

            var project = StationProject.Open(tmp);
            var rt = new Runtime(project, null);   // never connects: the poller is not started
            var screen = new ScreenDef { Id = "vistest", Title = "VISIBLE TEST" };
            screen.Objects.AddRange([
                Obj("indOn", "indicator", 20, 20, 300, 56, On, ("tag", "B3:0/2"), ("label", "IND VIS=1")),
                Obj("indOff", "indicator", 340, 20, 300, 56, Off, ("tag", "B3:0/2"), ("label", "IND VIS=0")),
                Obj("numW5", "numeric", 20, 96, 300, 56, W5, ("tag", "N7:0"), ("label", "NUM VIS=5")),
                Obj("numW0", "numeric", 340, 96, 300, 56, W0, ("tag", "N7:0"), ("label", "NUM VIS=0")),
                Obj("txtOn", "text", 20, 172, 300, 40, On, ("text", "TEXT VIS=1")),
                Obj("txtOff", "text", 340, 172, 300, 40, Off, ("text", "TEXT VIS=0")),
                Obj("panOff", "panel", 660, 20, 280, 200, Off, ("title", "PANEL VIS=0")),
                Obj("btnOn", "button", 20, 232, 240, 72, On, ("text", "BTN VIS=1")),
                Obj("btnOff", "button", 340, 232, 240, 72, Off, ("text", "BTN VIS=0")),
                Obj("stOff", "state", 660, 240, 280, 64, Off, ("tag", "N7:0"), ("label", "STATE VIS=0")),
                Obj("imgOn", "image", 20, 324, 96, 96, On, ("imageName", img)),
                Obj("imgOff", "image", 340, 324, 96, 96, Off, ("imageName", img)),
                Obj("always", "text", 660, 324, 280, 40, null, ("text", "NO VISIBLE TAG")),
            ]);

            var canvas = new Canvas { Width = 1280, Height = 616, Background = Brushes.White };
            var win = new Window { Width = 1280, Height = 616, Content = canvas, Title = "Studio 500 View render test", CanResize = false };
            life.MainWindow = win;
            win.Show();
            var up = new List<Action>();
            var cmap = new Dictionary<string, List<Control>>();
            var renderer = new ScreenRenderer(rt, null!);
            // Render through the public entry point, then map each object id to the controls it added.
            int before = 0;
            foreach (var o in screen.Objects)
            {
                renderer.Render(new ScreenDef { Id = screen.Id, Objects = [o] }, canvas, up);
                cmap[(string)o["id"]!] = canvas.Children.Skip(before).ToList();
                before = canvas.Children.Count;
            }

            async Task Phase(string name, Dictionary<string, object> values, Quality q)
            {
                rt.Poller.SeedForTest(values, q);
                foreach (var a in up) a();
                await Task.Delay(300);
                Dispatcher.UIThread.RunJobs();
                win.UpdateLayout();
                var bmp = new RenderTargetBitmap(new PixelSize(1280, 616), new Vector(96, 96));
                bmp.Render(canvas);
                var path = Path.Combine(dir, $"render-visibility-{name}.png");
                bmp.Save(path);
                Console.WriteLine("wrote " + path);
            }

            bool Shown(string id) => cmap[id].Count > 0 && cmap[id].All(x => x.IsVisible && x.IsEffectivelyVisible);
            bool Hidden(string id) => cmap[id].Count > 0 && cmap[id].All(x => !x.IsVisible);
            bool Hit(string id)
            {
                var ctl = cmap[id][0];
                var p = new Point(Canvas.GetLeft(ctl) + ctl.Bounds.Width / 2, Canvas.GetTop(ctl) + ctl.Bounds.Height / 2);
                var h = canvas.InputHitTest(p) as Visual;
                for (var v = h; v is not null; v = v.GetVisualParent()) if (cmap[id].Contains(v)) return true;
                return false;
            }

            // The hit-test scene can update after layout has finished. Wait up to 3 seconds for the button
            // that this phase makes visible; the assertions below still determine whether the test passes.
            async Task WaitForHit(string id)
            {
                var clock = System.Diagnostics.Stopwatch.StartNew();
                while (!Hit(id) && clock.Elapsed < TimeSpan.FromSeconds(3))
                {
                    await Task.Delay(50);
                    Dispatcher.UIThread.RunJobs();
                    win.UpdateLayout();
                }
            }

            string[] onIds = ["indOn", "numW5", "txtOn", "btnOn", "imgOn"];
            string[] offIds = ["indOff", "numW0", "txtOff", "panOff", "btnOff", "stOff", "imgOff"];
            var good = new Dictionary<string, object> { [On] = true, [Off] = false, [W5] = (short)5, [W0] = (short)0, ["B3:0/2"] = true, ["N7:0"] = (short)7 };

            await Phase("1-good", good, Quality.Good);
            foreach (var id in onIds) Check(Shown(id), $"good data: {id} is shown (visible tag 1 or nonzero)");
            foreach (var id in offIds) Check(Hidden(id), $"good data: {id} is hidden (visible tag 0)");
            Check(Shown("always"), "good data: object with no Visible tag is shown");
            await WaitForHit("btnOn");
            Check(Hit("btnOn"), "good data: shown button is hit-testable");
            Check(!Hit("btnOff"), "good data: hidden button is not hit-testable");
            Check(!Hit("indOff"), "good data: hidden indicator is not hit-testable (no faceplate popup)");

            var flipped = new Dictionary<string, object>(good) { [On] = false, [Off] = true, [W5] = (short)0, [W0] = (short)-3 };
            await Phase("2-flipped", flipped, Quality.Good);
            foreach (var id in onIds) Check(Hidden(id), $"flipped: {id} is now hidden (tag went to 0)");
            foreach (var id in offIds) Check(Shown(id), $"flipped: {id} is now shown (tag went to 1 or nonzero)");
            await WaitForHit("btnOff");
            Check(Hit("btnOff") && !Hit("btnOn"), "flipped: hit testing follows visibility");

            await Phase("3-nodata-bad", good, Quality.Bad);
            foreach (var id in onIds.Concat(offIds)) Check(Shown(id), $"Bad quality: {id} is shown (no data, draws its own no-data look)");

            await Phase("4-nodata-unknown", new Dictionary<string, object>(), Quality.Unknown);
            foreach (var id in onIds.Concat(offIds)) Check(Shown(id), $"no values yet (Unknown): {id} is shown");
            Check(Shown("always"), "no data: object with no Visible tag is shown");

            rt.Dispose();
        }
        catch (Exception e) { Check(false, "render test threw: " + e); }
        finally { try { Directory.Delete(tmp, true); } catch { } }
        log.Add(fails == 0 ? "RESULT: PASS" : $"RESULT: FAIL ({fails})");
        Console.WriteLine(log[^1]);
        File.WriteAllLines(Path.Combine(dir, "render-test.log"), log);
        Environment.ExitCode = fails == 0 ? 0 : 1;
        life.Shutdown(fails == 0 ? 0 : 1);
    }
}
