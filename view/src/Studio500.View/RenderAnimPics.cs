using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Studio500.View.Comms;

namespace Studio500.View;

/// <summary>--render-test-animpics DIR (0.4.14 picture per state; View Designer Help 11.01 image.html: ImageName "driven by a
/// State Table to switch pictures by state"; Animation using a Color Table or State Table: first match wins, otherwise the
/// Default row; the View designer help topics). Image elements whose Animations State Table names a
/// project image per row, on a test screen of a project copy: Designer Default and Designer preview, then the run-time
/// window with seeded values (poller never started; any PLC write would go to a test hook, and the test requires none).
/// Covers a word with a range and a blank row, a read-only bit B3:0/15, a quoted string tag, no comms, and a missing
/// picture file (Validate error). PNGs and render-animpics.log; exit 0 on pass.</summary>
static class RenderAnimPics
{
    static VdObjects.AnimState St(string v, params (string K, string V)[] set) => new(v, set.ToDictionary(x => x.K, x => x.V, StringComparer.OrdinalIgnoreCase));

    static string Hash(Bitmap b) { using var ms = new MemoryStream(); b.Save(ms); return Convert.ToHexString(SHA256.HashData(ms.ToArray()))[..12]; }

    public static async Task Run(string projectFolder, string dir, IClassicDesktopStyleApplicationLifetime life)
    {
        int fails = 0;
        var log = new List<string>();
        void Check(bool ok, string what) { var l = (ok ? "PASS " : "FAIL ") + what; log.Add(l); Console.WriteLine(l); if (!ok) fails++; }
        async Task Settle(int ms = 150) { await Task.Delay(ms); Dispatcher.UIThread.RunJobs(); }
        Directory.CreateDirectory(dir);
        var tmp = Path.Combine(Path.GetTempPath(), "studio500-view-render-animpics-" + Guid.NewGuid().ToString("N")[..8]);
        var wires = new List<string>();
        try
        {
            var src = StationProject.Open(projectFolder).Folder;
            foreach (var f in Directory.GetFiles(src, "*", SearchOption.AllDirectories))
            {
                var dest = Path.Combine(tmp, Path.GetRelativePath(src, f));
                Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                File.Copy(f, dest);
            }
            // Test-only additions on the copy: a READ-ONLY word and an HMI string tag to drive the tables, pictures from the catalog.
            var tags = JsonNode.Parse(File.ReadAllText(Path.Combine(tmp, "tags.json")))!.AsArray();
            tags.Add(new JsonObject { ["address"] = "N7:98", ["name"] = "ANIM_TEST_WORD", ["type"] = "INT16", ["writable"] = false, ["minRole"] = 0, ["source"] = "render-test-animpics only" });
            File.WriteAllText(Path.Combine(tmp, "tags.json"), tags.ToJsonString());
            var db = TagDatabase.Load(tmp) ?? new TagDatabase();
            db.Tags.Add(new() { Name = "ANIM_NAME", DataType = "STRING", Access = "ReadWrite", MinRole = 0, InitialValue = JsonValue.Create("") });
            db.Save(tmp);
            List<(string State, string ImageName)> Adopt(string id) => ImageLibrary.AdoptSymbol(tmp, BuiltinSymbols.FindSymbol(id) ?? throw new InvalidOperationException("catalog symbol missing: " + id));
            var motor = Adopt("motor_isa");
            string P(string state) => motor.First(m => m.State == state).ImageName;
            string off = P("off"), on = P("on"), fault = P("fault"), run2 = P("run2");

            JsonObject Img(string id, double x, string value, params VdObjects.AnimState[] rows)
            {
                var o = new JsonObject { ["id"] = id, ["type"] = "image", ["x"] = x, ["y"] = 60, ["w"] = 128, ["h"] = 128, ["keepAspect"] = true, ["imageName"] = off };
                VdObjects.WriteAnimations(o, [new(VdObjects.StateTable, "StateTable_001", value, ["imageName"], rows.ToList())]);
                return o;
            }
            JsonObject Label(string id, double x, string text) => new() { ["id"] = id, ["type"] = "text", ["x"] = x, ["y"] = 200, ["w"] = 240, ["h"] = 40, ["text"] = text };
            var word = Img("picWord", 40, "N7:98", St("1", ("imageName", on)), St("2", ("imageName", fault)), St("3..5", ("imageName", run2)), St("7", ("imageName", "")));
            var bit = Img("picBit", 300, "B3:0/15", St("1", ("imageName", on)));
            var str = Img("picStr", 560, "::Tags.ANIM_NAME", St("\"RUN\"", ("imageName", on)), St("\"FAULT\"", ("imageName", fault)));
            // A State Table that also moves and resizes: the picture and the geometry change together from one row.
            var combo = Img("picCombo", 820, "N7:98", St("1", ("imageName", on), ("w", "128"), ("x", "820")), St("2", ("imageName", fault), ("w", "200"), ("x", "780")));
            combo["animations"]![0]!["props"] = new JsonArray("imageName", "w", "x");
            JsonObject Note(string id, double y, string text) => new() { ["id"] = id, ["type"] = "text", ["x"] = 40, ["y"] = y, ["w"] = 1200, ["h"] = 36, ["text"] = text };
            var objs = new JsonArray(word, bit, str, combo, Label("l1", 40, "N7:98 word"), Label("l2", 300, "B3:0/15 bit (read)"), Label("l3", 560, "string tag"), Label("l4", 820, "N7:98 + size"),
                Note("n1", 270, "N7:98 word: 1 on, 2 fault, 3..5 run2, 7 blank row (Default).  B3:0/15 read only: 1 on."),
                Note("n2", 310, "String tag: \"RUN\" on, \"FAULT\" fault (exact match).  Last picture: 1 on, 2 fault and wider, moved left."));
            var screen = new JsonObject { ["id"] = "picanimtest", ["title"] = "PICTURE PER STATE TEST", ["number"] = 78, ["objects"] = objs };
            File.WriteAllText(Path.Combine(tmp, "screens", "zz-picanimtest.json"), screen.ToJsonString());

            var project = StationProject.Open(tmp);
            var verrs = project.Validate(out _);
            Check(!verrs.Any(e => e.Contains("picanimtest")) && verrs.Count == 0, "Validate: the picture-per-state test screen has no errors: " + string.Join(" | ", verrs.Take(3)));
            Check(project.Screens["picanimtest"].Objects.All(o => !ScreenTags.WriteTargets(o).Any()) && ScreenTags.Referenced(bit).Contains("B3:0/15"), "B3:0/15 is read by the table; no object on the screen has a write target");

            // Missing file = Validate error (a second copy of the screen with a bad row is refused and then removed)
            var badScreen = (JsonObject)screen.DeepClone();
            badScreen["id"] = "picbad"; badScreen["number"] = 79;
            badScreen["objects"]!.AsArray()[0]!["animations"]![0]!["states"]![1]!["set"]!["imageName"] = "images/Builtin/ISASymbols/not_there.png";
            File.WriteAllText(Path.Combine(tmp, "screens", "zz-picbad.json"), badScreen.ToJsonString());
            var bad = StationProject.Open(tmp).Validate(out _);
            Check(bad.Any(e => e.Contains("picWord") && e.Contains("state 2 picture") && e.Contains("image not found")), "Validate: a row naming a missing file is an error: " + bad.FirstOrDefault(e => e.Contains("not_there")));
            File.Delete(Path.Combine(tmp, "screens", "zz-picbad.json"));

            Image Pic(Canvas c, string id) => c.Children.OfType<Canvas>().First(x => (x.Tag as string) == id).Children.OfType<Control>().First() is Image i ? i : throw new InvalidOperationException(id + " draws no Image");
            Canvas Layer(Canvas c, string id) => c.Children.OfType<Canvas>().First(x => (x.Tag as string) == id);
            string Of(string name) => Hash(new Bitmap(ImageLibrary.Resolve(tmp, name)!));
            // Drawn larger than 128 px a picture uses its @2x companion (0.3.9), so picCombo at Width 200 shows the 256 px fault art.
            var hFault2x = Hash(new Bitmap(ImageLibrary.ResolveForSize(tmp, fault, 200)!));
            var hOff = Of(off); var hOn = Of(on); var hFault = Of(fault); var hRun2 = Of(run2);
            Check(new[] { hOff, hOn, hFault, hRun2 }.Distinct().Count() == 4 && hFault2x != hFault, "the four test pictures are different images (off, on, fault, run2), and the 256 px @2x fault art differs from the 128 px one");
            bool Shows(Canvas c, string id, string h) => Pic(c, id).Source is Bitmap b && Hash(b) == h;

            // ---- Designer canvas (same renderer, no window): Default, then preview rows (memory only)
            var rt0 = new Runtime(project, null);
            var dc = new Canvas { Width = 1280, Height = 300, Background = new SolidColorBrush(Color.Parse("#1b1f24")) };
            var dwin = new Window { Width = 1280, Height = 300, Content = dc, Title = "animpics design" };
            life.MainWindow = dwin; dwin.Show();
            async Task DrawDesign(string png)
            {
                dc.Children.Clear();
                var up0 = new List<Action>();
                var r0 = new ScreenRenderer(rt0, null!) { DesignerPreview = true };
                foreach (var o in project.Screens["picanimtest"].Objects) r0.RenderObject(dc, o, up0);
                foreach (var a in up0) a();
                await Settle(200); dwin.UpdateLayout();
                var bmp = new RenderTargetBitmap(new PixelSize(1280, 300), new Vector(96, 96)); bmp.Render(dc); bmp.Save(Path.Combine(dir, png));
            }
            var fileBefore = File.ReadAllText(Path.Combine(tmp, "screens", "zz-picanimtest.json"));
            var wObj = project.Screens["picanimtest"].Objects.First(o => (string?)o["id"] == "picWord");
            var cObj = project.Screens["picanimtest"].Objects.First(o => (string?)o["id"] == "picCombo");
            await DrawDesign("01-designer-default.png");
            Check(Shows(dc, "picWord", hOff) && Shows(dc, "picBit", hOff) && Shows(dc, "picStr", hOff) && Shows(dc, "picCombo", hOff), "Designer Default: every Image shows its own picture (motor off), as View Designer's canvas shows the Properties values");
            VdObjects.SetPreview(wObj, "StateTable_001", 1);   // row 2 (value 2): fault
            VdObjects.SetPreview(cObj, "StateTable_001", 1);   // row 2: fault, wider
            await DrawDesign("02-designer-preview-row2.png");
            Check(Shows(dc, "picWord", hFault) && Shows(dc, "picCombo", hFault2x) && Layer(dc, "picCombo").Children.OfType<Control>().First().Width == 200, "Designer preview row 2: picWord and picCombo show the fault picture (picCombo also Width 200, @2x art)");
            VdObjects.SetPreview(wObj, "StateTable_001", 3);   // blank row: Default picture
            await DrawDesign("03-designer-preview-blank-row.png");
            Check(Shows(dc, "picWord", hOff), "Designer preview of the blank row (value 7): the Default picture");
            Check(File.ReadAllText(Path.Combine(tmp, "screens", "zz-picanimtest.json")) == fileBefore && !fileBefore.Contains("preview", StringComparison.OrdinalIgnoreCase), "preview is not saved (the screen file is unchanged and holds no preview)");
            VdObjects.ClearPreview(wObj); VdObjects.ClearPreview(cObj);
            rt0.Dispose();

            // ---- Run time
            var rt = new Runtime(project, null);
            rt.TestWire = (a, v) => { lock (wires) wires.Add($"{a}={v}"); return null; };
            var seed = new Dictionary<string, object> { ["N7:10"] = (short)0, ["N7:98"] = (short)0, ["B3:0/15"] = false };
            rt.Poller.SeedForTest(seed, Quality.Good);
            var w = new MainWindow(rt, testRun: false, startPoller: false);
            life.MainWindow = w; w.Show();
            dwin.Close();
            await Settle(500);
            w.Navigate("picanimtest"); await Settle(300);
            var cv = w.ContentCanvas;
            void Shot(string name)
            {
                var bmp = new RenderTargetBitmap(new PixelSize(MainWindow.W, MainWindow.H), new Vector(96, 96));
                bmp.Render((Control)w.Content!); bmp.Save(Path.Combine(dir, name + ".png"));
            }
            async Task SetWord(short v) { seed["N7:98"] = v; rt.Poller.SeedForTest(seed, Quality.Good); w.Refresh(); await Settle(); }
            string? Name(string id) => rt.Bind.Read(id + ".ImageName") as string;

            Shot("04-run-default");
            Check(Shows(cv, "picWord", hOff) && Shows(cv, "picBit", hOff) && Shows(cv, "picStr", hOff) && Name("picWord") == off, "N7:98 = 0 (no row), B3:0/15 = 0, string empty: Default picture on all four (ImageName reads " + Name("picWord") + ")");
            await SetWord(1); Shot("05-run-word-1");
            Check(Shows(cv, "picWord", hOn) && Name("picWord") == on && Shows(cv, "picCombo", hOn) && Pic(cv, "picCombo").Width == 128, "N7:98 = 1: row 1 picture (on); picCombo on at Width 128");
            await SetWord(2); Shot("06-run-word-2");
            Check(Shows(cv, "picWord", hFault) && Shows(cv, "picCombo", hFault2x) && Pic(cv, "picCombo").Width == 200, "N7:98 = 2: fault picture; picCombo also goes to Width 200 and draws the @2x art (one row drives picture and size)");
            await SetWord(4); Shot("07-run-word-range");
            Check(Shows(cv, "picWord", hRun2) && Shows(cv, "picCombo", hOff), "N7:98 = 4 (range 3..5): run2 picture; picCombo has no row for 4, so Default");
            await SetWord(7); Shot("08-run-word-blank-row");
            Check(Shows(cv, "picWord", hOff) && Name("picWord") == off, "N7:98 = 7 (row with a blank picture): the Default picture");
            await SetWord(2);
            Check(Shows(cv, "picWord", hFault), "N7:98 back to 2: the fault picture again (the layer rebuilds on a state change)");
            seed["B3:0/15"] = true; rt.Poller.SeedForTest(seed, Quality.Good);
            await rt.WriteAsync("::Tags.ANIM_NAME", "RUN");
            w.Refresh(); await Settle(); Shot("09-run-bit-and-string");
            Check(Shows(cv, "picBit", hOn), "B3:0/15 = 1 (read): picBit shows the on picture");
            Check(Shows(cv, "picStr", hOn), "string tag RUN matches \"RUN\": on picture");
            await rt.WriteAsync("::Tags.ANIM_NAME", "run"); w.Refresh(); await Settle();
            Check(Shows(cv, "picStr", hOff), "string tag run does not match the quoted \"RUN\" (exact): Default picture");
            await rt.WriteAsync("::Tags.ANIM_NAME", "FAULT"); w.Refresh(); await Settle();
            Check(Shows(cv, "picStr", hFault), "string tag FAULT: fault picture");

            // No comms: PLC-driven tables fall back to Default.
            rt.Poller.SeedForTest(seed, Quality.Bad); w.Refresh(); await Settle(); Shot("10-run-nocomms");
            Check(Shows(cv, "picWord", hOff) && Shows(cv, "picBit", hOff) && Shows(cv, "picCombo", hOff), "no comms: the PLC-driven Images show the Default picture");

            lock (wires)
            {
                File.WriteAllLines(Path.Combine(dir, "wires.txt"), wires);
                // The test's own HMI tag writes (::Tags.ANIM_NAME) never reach a PLC address.
                Check(wires.Count == 0, "no PLC write at all during the picture-per-state run (wires: " + string.Join(",", wires) + ")");
                Check(!wires.Any(x => x.StartsWith("B3:0/15", StringComparison.OrdinalIgnoreCase)), "B3:0/15 is never written");
            }
            rt.Dispose(); w.Close();
        }
        catch (Exception e) { Check(false, "render-test-animpics threw: " + e); }
        finally
        {
            try { Directory.Delete(tmp, true); } catch { }
            log.Add(fails == 0 ? "RESULT: PASS" : $"RESULT: FAIL ({fails})");
            Console.WriteLine(log[^1]);
            File.WriteAllLines(Path.Combine(dir, "render-animpics.log"), log);
            Environment.ExitCode = fails == 0 ? 0 : 1;
            life.Shutdown(fails == 0 ? 0 : 1);
        }
    }
}
