using System.Text.Json.Nodes;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Studio500.View.Comms;

namespace Studio500.View;

/// <summary>--render-test-anim DIR (0.4.13 Animations; plan section 11 entry 0.3.13; ET). Color Table and
/// State Table on classic elements (panel, text, bit lamp) and a CommonControl, on a test screen of a project copy:
/// Designer Default and Designer preview, then the run-time window with seeded values (poller never started; any PLC write
/// would go to a test hook, and the test requires none). Covers color/fill, position (move), width, rotation, visibility,
/// opacity, float match to 5 significant digits, range, quoted string, a B3:0/15 read, and no comms.
/// View Designer Help 11.01 topics: Animations tab; Configure an animation using a State Table; Animation using a Color
/// Table or State Table (the View designer help topics). PNGs and render-anim.log; exit 0 on pass.</summary>
static class RenderAnim
{
    static VdObjects.AnimState St(string v, params (string K, string V)[] set) => new(v, set.ToDictionary(x => x.K, x => x.V, StringComparer.OrdinalIgnoreCase));

    public static async Task Run(string projectFolder, string dir, IClassicDesktopStyleApplicationLifetime life)
    {
        int fails = 0;
        var log = new List<string>();
        void Check(bool ok, string what) { var l = (ok ? "PASS " : "FAIL ") + what; log.Add(l); Console.WriteLine(l); if (!ok) fails++; }
        async Task Settle(int ms = 150) { await Task.Delay(ms); Dispatcher.UIThread.RunJobs(); }
        Directory.CreateDirectory(dir);
        var tmp = Path.Combine(Path.GetTempPath(), "studio500-view-render-anim-" + Guid.NewGuid().ToString("N")[..8]);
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
            // Test-only row on the copy: a READ-ONLY word to drive the tables.
            var tags = JsonNode.Parse(File.ReadAllText(Path.Combine(tmp, "tags.json")))!.AsArray();
            tags.Add(new JsonObject { ["address"] = "N7:98", ["name"] = "ANIM_TEST_WORD", ["type"] = "INT16", ["writable"] = false, ["minRole"] = 0, ["source"] = "render-test-anim only" });
            File.WriteAllText(Path.Combine(tmp, "tags.json"), tags.ToJsonString());
            var db = TagDatabase.Load(tmp) ?? new TagDatabase();
            db.Tags.Add(new() { Name = "ANIM_FV", DataType = "REAL", Access = "ReadWrite", MinRole = 0, InitialValue = JsonValue.Create(0.0) });
            db.Tags.Add(new() { Name = "ANIM_NAME", DataType = "STRING", Access = "ReadWrite", MinRole = 0, InitialValue = JsonValue.Create("") });
            db.Save(tmp);

            var panel = new JsonObject { ["id"] = "animPanel", ["type"] = "panel", ["title"] = "PANEL", ["x"] = 40, ["y"] = 60, ["w"] = 200, ["h"] = 100, ["fillColor"] = "#334455", ["fontColor"] = "#ffffff" };
            VdObjects.WriteAnimations(panel,
            [
                new(VdObjects.ColorTable, "ColorTable_001", "N7:98", ["fillColor"], [St("1", ("fillColor", "#c62828")), St("2", ("fillColor", "#2e7d32"))]),
                new(VdObjects.StateTable, "StateTable_001", "N7:98", ["x", "w", "angle", "visible", "opacity"],
                [
                    St("3..5", ("x", "300"), ("w", "120"), ("angle", "0"), ("visible", "true"), ("opacity", "100")),
                    St("6", ("x", "40"), ("w", "200"), ("angle", "45"), ("visible", "true"), ("opacity", "100")),
                    St("7", ("x", "40"), ("w", "200"), ("angle", "0"), ("visible", "false"), ("opacity", "100")),
                    St("8", ("x", "40"), ("w", "200"), ("angle", "0"), ("visible", "true"), ("opacity", "40")),
                ]),
            ]);
            var txt = new JsonObject { ["id"] = "animFloat", ["type"] = "text", ["text"] = "FLOAT IDLE", ["x"] = 40, ["y"] = 220, ["w"] = 300, ["h"] = 40, ["fontColor"] = "#1b1f24" };
            VdObjects.WriteAnimations(txt, [new(VdObjects.StateTable, "StateTable_001", "::Tags.ANIM_FV", ["text", "fontColor"], [St("1.23456", ("text", "FLOAT MATCH"), ("fontColor", "#b71c1c"))])]);
            var txt2 = new JsonObject { ["id"] = "animString", ["type"] = "text", ["text"] = "STRING IDLE", ["x"] = 40, ["y"] = 270, ["w"] = 300, ["h"] = 40, ["fontColor"] = "#1b1f24" };
            VdObjects.WriteAnimations(txt2, [new(VdObjects.StateTable, "StateTable_001", "::Tags.ANIM_NAME", ["text"], [St("\"RUN\"", ("text", "RUN STATE"))])]);
            var lamp = new JsonObject { ["id"] = "animLamp", ["type"] = "indicator", ["tag"] = "B3:0/15", ["label"] = "B3:0/15 (read only)", ["x"] = 40, ["y"] = 330, ["w"] = 360, ["h"] = 60 };
            VdObjects.WriteAnimations(lamp, [new(VdObjects.ColorTable, "ColorTable_001", "B3:0/15", ["labelColor", "fillColor"], [St("1", ("labelColor", "#ffeb3b"), ("fillColor", "#3a2f00"))])]);
            var vd = VdObjects.Create(VdObjects.Find("TextDisplay")!, [], 40, 420);
            vd["text"] = "VD MOVE"; vd["fontColor"] = "#ffffff"; vd["fillColor"] = "#1e2e3e";
            var vdt = VdObjects.NewAnimation(vd, VdObjects.Find("TextDisplay")!, VdObjects.StateTable, "StateTable_001", 1, ["x", "angle"]) with { Value = "N7:98" };
            vdt.States[0] = St("6", ("x", "500"), ("angle", "30"));
            VdObjects.WriteAnimations(vd, [vdt]);
            var objs = new JsonArray(); foreach (var o in new[] { panel, txt, txt2, lamp, vd }) objs.Add(o);
            var screen = new JsonObject { ["id"] = "animtest", ["title"] = "ANIMATION TEST", ["number"] = 77, ["objects"] = objs };
            File.WriteAllText(Path.Combine(tmp, "screens", "zz-animtest.json"), screen.ToJsonString());

            var project = StationProject.Open(tmp);
            var verrs = project.Validate();
            Check(!verrs.Any(e => e.Contains("animtest")), "Validate: the animation test screen has no errors: " + string.Join(" | ", verrs.Where(e => e.Contains("animtest"))));
            Check(ScreenTags.Referenced(lamp).Contains("B3:0/15") && !ScreenTags.WriteTargets(lamp).Contains("B3:0/15"), "B3:0/15 is read by the Color Table, never a write target");
            Check(project.Screens["animtest"].Objects.All(o => !ScreenTags.WriteTargets(o).Any()), "no object on the test screen has any write target");

            Control Inner(Canvas c, string id)
            {
                var layer = c.Children.OfType<Canvas>().First(x => (x.Tag as string) == id);
                return layer.Children.OfType<Control>().First();
            }
            Canvas Layer(Canvas c, string id) => c.Children.OfType<Canvas>().First(x => (x.Tag as string) == id);
            Border VdBox(Canvas c) => c.Children.OfType<Border>().First(b => (b.Tag as string) == "TextDisplay_001");
            bool Bg(Control b, string hex) => b is Border bb && bb.Background is ISolidColorBrush s && s.Color == Color.Parse(hex);
            double Angle(Control c) => c.RenderTransform is RotateTransform rtf ? rtf.Angle : 0;

            // ---- Designer canvas (same renderer, no window): Default, then a preview row (memory only)
            var rt0 = new Runtime(project, null);
            var dc = new Canvas { Width = 800, Height = 480, Background = new SolidColorBrush(Color.Parse("#1b1f24")) };
            var dwin = new Window { Width = 800, Height = 480, Content = dc, Title = "anim design" };
            life.MainWindow = dwin; dwin.Show();
            async Task DrawDesign(string png)
            {
                dc.Children.Clear();
                var up0 = new List<Action>();
                var r0 = new ScreenRenderer(rt0, null!) { DesignerPreview = true };
                foreach (var o in project.Screens["animtest"].Objects) r0.RenderObject(dc, o, up0);
                foreach (var a in up0) a();
                await Settle(200); dwin.UpdateLayout();
                var bmp = new RenderTargetBitmap(new PixelSize(800, 480), new Vector(96, 96)); bmp.Render(dc); bmp.Save(Path.Combine(dir, png));
            }
            var pObj = project.Screens["animtest"].Objects.First(o => (string?)o["id"] == "animPanel");
            var fileBefore = File.ReadAllText(Path.Combine(tmp, "screens", "zz-animtest.json"));
            await DrawDesign("01-designer-default.png");
            Check(Bg(Inner(dc, "animPanel"), "#334455") && Canvas.GetLeft(Inner(dc, "animPanel")) == 40, "Designer Default: the panel shows its own fill #334455 at X 40 (View Designer canvas shows the Properties values)");
            VdObjects.SetPreview(pObj, "ColorTable_001", 0);
            VdObjects.SetPreview(pObj, "StateTable_001", 0);
            await DrawDesign("02-designer-preview.png");
            Check(Bg(Inner(dc, "animPanel"), "#c62828") && Canvas.GetLeft(Inner(dc, "animPanel")) == 300 && Inner(dc, "animPanel").Width == 120, "Designer preview (Color row 1, State row 3..5): red fill at X 300, Width 120");
            Check(File.ReadAllText(Path.Combine(tmp, "screens", "zz-animtest.json")) == fileBefore, "preview is not saved (the screen file is unchanged)");
            VdObjects.ClearPreview(pObj);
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
            w.Navigate("animtest"); await Settle(300);
            var cv = w.ContentCanvas;
            void Shot(string name)
            {
                var bmp = new RenderTargetBitmap(new PixelSize(MainWindow.W, MainWindow.H), new Vector(96, 96));
                bmp.Render((Control)w.Content!); bmp.Save(Path.Combine(dir, name + ".png"));
            }
            async Task SetWord(short v) { seed["N7:98"] = v; rt.Poller.SeedForTest(seed, Quality.Good); w.Refresh(); await Settle(); }

            Shot("03-run-default");
            Check(Bg(Inner(cv, "animPanel"), "#334455") && Canvas.GetLeft(Inner(cv, "animPanel")) == 40 && Layer(cv, "animPanel").IsVisible, "N7:98 = 0 (no row): Default fill, X 40, visible");
            await SetWord(1); Shot("04-run-color");
            Check(Bg(Inner(cv, "animPanel"), "#c62828"), "N7:98 = 1: Color Table fill red (#c62828)");
            await SetWord(2);
            Check(Bg(Inner(cv, "animPanel"), "#2e7d32"), "N7:98 = 2: Color Table fill green (#2e7d32)");
            await SetWord(4); Shot("05-run-move-size");
            Check(Canvas.GetLeft(Inner(cv, "animPanel")) == 300 && Inner(cv, "animPanel").Width == 120 && Bg(Inner(cv, "animPanel"), "#334455"), "N7:98 = 4 (range 3..5): moved to X 300, Width 120, own fill");
            await SetWord(6); Shot("06-run-rotate");
            Check(Angle(Inner(cv, "animPanel")) == 45 && Canvas.GetLeft(Inner(cv, "animPanel")) == 40, "N7:98 = 6: panel Angle 45");
            Check(Canvas.GetLeft(VdBox(cv)) == 500 && Angle(VdBox(cv)) == 30, "N7:98 = 6: CommonControl Text Display moved to X 500, Angle 30 (State Table Position and Size)");
            await SetWord(7);
            Check(!Layer(cv, "animPanel").IsVisible, "N7:98 = 7: Visible false hides the panel at run time");
            Check(Canvas.GetLeft(VdBox(cv)) == 40 && Angle(VdBox(cv)) == 0, "N7:98 = 7: the Text Display is back at its own X 40, Angle 0 (Default)");
            await SetWord(8); Shot("07-run-opacity");
            Check(Layer(cv, "animPanel").IsVisible && Math.Abs(Inner(cv, "animPanel").Opacity - 0.4) < 1e-9, "N7:98 = 8: Opacity 40");

            seed["B3:0/15"] = true; rt.Poller.SeedForTest(seed, Quality.Good);
            await rt.WriteAsync("::Tags.ANIM_FV", 1.234561);
            await rt.WriteAsync("::Tags.ANIM_NAME", "RUN");
            w.Refresh(); await Settle();
            Shot("08-run-float-string-bit");
            var ft = Inner(cv, "animFloat") as TextBlock;
            Check(ft?.Text == "FLOAT MATCH" && ft.Foreground is ISolidColorBrush fy && fy.Color == Color.Parse("#b71c1c"), "::Tags.ANIM_FV = 1.234561 matches 1.23456 (5 significant digits): FLOAT MATCH in red");
            Check((Inner(cv, "animString") as TextBlock)?.Text == "RUN STATE", "::Tags.ANIM_NAME = RUN matches \"RUN\": RUN STATE");
            Check(Bg(Inner(cv, "animLamp"), "#3a2f00"), "B3:0/15 = 1 (read): lamp Color Table row applies");
            await rt.WriteAsync("::Tags.ANIM_NAME", "run"); w.Refresh(); await Settle();
            Check((Inner(cv, "animString") as TextBlock)?.Text == "STRING IDLE", "ANIM_NAME = run does not match the quoted \"RUN\" (exact): Default text");

            // No comms: PLC-driven tables fall back to Default.
            rt.Poller.SeedForTest(seed, Quality.Bad); w.Refresh(); await Settle();
            Shot("09-run-nocomms");
            Check(Bg(Inner(cv, "animPanel"), "#334455") && Layer(cv, "animPanel").IsVisible && Math.Abs(Inner(cv, "animPanel").Opacity - 1) < 1e-9, "no comms: the panel shows Default (own fill, visible, solid)");

            lock (wires)
            {
                File.WriteAllLines(Path.Combine(dir, "wires.txt"), wires);
                Check(wires.Count == 0, "no PLC write at all during the animation run (wires: " + string.Join(",", wires) + ")");
                Check(!wires.Any(x => x.StartsWith("B3:0/15", StringComparison.OrdinalIgnoreCase)), "B3:0/15 is never written");
            }
            rt.Dispose(); w.Close();
        }
        catch (Exception e) { Check(false, "render-test-anim threw: " + e); }
        finally
        {
            try { Directory.Delete(tmp, true); } catch { }
            log.Add(fails == 0 ? "RESULT: PASS" : $"RESULT: FAIL ({fails})");
            Console.WriteLine(log[^1]);
            File.WriteAllLines(Path.Combine(dir, "render-anim.log"), log);
            Environment.ExitCode = fails == 0 ? 0 : 1;
            life.Shutdown(fails == 0 ? 0 : 1);
        }
    }
}
