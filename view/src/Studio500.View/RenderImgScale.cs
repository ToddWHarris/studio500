using System.Text.Json.Nodes;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.LogicalTree;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Studio500.View.Comms;

namespace Studio500.View;

/// <summary>--render-test-imgscale DIR (weekend, v4 item 29 / 0.3.9 B3): motor_isa drawn at 256, 128, 96, 64, 48 and 32 px
/// in the real runtime window (no socket, nothing written). Checks the @2x drawing is used above 128 px and the 1x file at
/// 128 px and below, that every picture is scaled with high-quality filtering (Studio 5000 View Designer pictures stay clean
/// when shrunk), and that Select Image lists motor_isa once. Writes the screen, a 3x zoom of each size, and the same zoom
/// with the old low-quality filter for comparison.</summary>
static class RenderImgScale
{
    static readonly int[] Sizes = [256, 128, 96, 64, 48, 32];

    public static async Task Run(string projectFolder, string dir, IClassicDesktopStyleApplicationLifetime life)
    {
        int fails = 0;
        var log = new List<string>();
        void L(string s) { log.Add(s); Console.WriteLine(s); }
        void Check(bool ok, string what) { L((ok ? "PASS " : "FAIL ") + what); if (!ok) fails++; }
        async Task Settle(int ms = 200) { await Task.Delay(ms); Dispatcher.UIThread.RunJobs(); }
        Directory.CreateDirectory(dir);
        var tmp = Path.Combine(Path.GetTempPath(), "studio500-view-render-imgscale-" + Guid.NewGuid().ToString("N")[..8]);
        try
        {
            var src = StationProject.Open(projectFolder).Folder;
            foreach (var f in Directory.GetFiles(src, "*", SearchOption.AllDirectories))
            {
                var dest = Path.Combine(tmp, Path.GetRelativePath(src, f));
                Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                File.Copy(f, dest);
            }
            var motor = ImageLibrary.AdoptSymbol(tmp, BuiltinSymbols.FindSymbol("motor_isa") ?? throw new InvalidOperationException("motor_isa missing"));
            var on = motor.First(m => m.ImageName.Contains("motor_isa_on", StringComparison.OrdinalIgnoreCase)).ImageName;
            var objs = new JsonArray();
            double x = 20;
            foreach (var s in Sizes)
            {
                objs.Add(new JsonObject { ["id"] = "m" + s, ["type"] = "image", ["x"] = x, ["y"] = 80, ["w"] = s, ["h"] = s, ["keepAspect"] = true, ["imageName"] = on });
                objs.Add(new JsonObject { ["id"] = "t" + s, ["type"] = "text", ["x"] = x, ["y"] = 350, ["w"] = Math.Max(s, 70), ["h"] = 30, ["text"] = s + " px" });
                x += s + 30;
            }
            File.WriteAllText(Path.Combine(tmp, "screens", "zz-imgscale.json"), new JsonObject { ["id"] = "imgscale", ["title"] = "PICTURE SCALE TEST", ["objects"] = objs }.ToJsonString());
            var project = StationProject.Open(tmp);
            var errs = project.Validate(out _);
            Check(errs.Count == 0, "test copy with motor_isa at 6 sizes validates (" + string.Join("; ", errs.Take(3)) + ")");

            foreach (var s in Sizes)
            {
                var p = ImageLibrary.ResolveForSize(tmp, on, s);
                bool want2x = s > 128;
                Check(p is not null && Path.GetFileNameWithoutExtension(p).EndsWith("@2x") == want2x, $"{s} px uses {(want2x ? "the 256 px @2x drawing" : "the 128 px file")} ({Path.GetFileName(p)})");
            }
            var listed = ImageLibrary.ProjectImages(tmp).Where(n => Path.GetFileName(n).StartsWith("motor_isa_on", StringComparison.OrdinalIgnoreCase)).ToList();
            Check(listed.Count == 1, "Select Image lists motor_isa_on once, not its @2x companion (" + string.Join(", ", listed) + ")");

            var rt = new Runtime(project, null);
            var wires = new List<string>();
            rt.TestWire = (a, v) => { lock (wires) wires.Add($"{a}={v}"); return null; };
            rt.Poller.SeedForTest(new Dictionary<string, object> { ["N7:10"] = (short)0 }, Quality.Good);
            var w = new MainWindow(rt, testRun: false, startPoller: false);
            life.MainWindow = w;
            w.Show();
            await Settle(600);
            w.Navigate("imgscale");
            await Settle(400);
            Check(w.CurrentScreen == "imgscale", "on the test screen");
            var imgs = w.GetLogicalDescendants().OfType<Image>().Where(i => i.Source is Bitmap).ToList();
            Check(imgs.Count >= Sizes.Length, $"{Sizes.Length} pictures drawn ({imgs.Count})");
            Check(imgs.All(i => RenderOptions.GetBitmapInterpolationMode(i) == BitmapInterpolationMode.HighQuality), "every runtime picture uses high-quality scaling");
            var root = (Control)w.Content!;
            RenderTargetBitmap Snap()
            {
                var bmp = new RenderTargetBitmap(new PixelSize(MainWindow.W, MainWindow.H), new Vector(96, 96));
                bmp.Render(root);
                return bmp;
            }
            Snap().Save(Path.Combine(dir, "01-imgscale-high-quality.png"));
            foreach (var i in imgs) RenderOptions.SetBitmapInterpolationMode(i, BitmapInterpolationMode.LowQuality);
            root.InvalidateVisual(); await Settle();
            Snap().Save(Path.Combine(dir, "02-imgscale-old-low-quality.png"));
            foreach (var i in imgs) RenderOptions.SetBitmapInterpolationMode(i, BitmapInterpolationMode.HighQuality);
            root.InvalidateVisual(); await Settle();
            lock (wires) Check(wires.Count == 0, "pictures write nothing to the PLC (" + wires.Count + " writes)");
            rt.Dispose();
            w.Close();
        }
        catch (Exception e) { Check(false, "render-test-imgscale threw: " + e); }
        finally
        {
            try { Directory.Delete(tmp, true); } catch { }
            log.Add(fails == 0 ? "RESULT: PASS" : $"RESULT: FAIL ({fails})");
            Console.WriteLine(log[^1]);
            File.WriteAllLines(Path.Combine(dir, "render-imgscale.log"), log);
            Environment.ExitCode = fails == 0 ? 0 : 1;
            life.Shutdown(fails == 0 ? 0 : 1);
        }
    }
}
