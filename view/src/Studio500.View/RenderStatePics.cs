using System.Text.Json.Nodes;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.LogicalTree;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Studio500.View.Comms;

namespace Studio500.View;

/// <summary>--render-test-statepics DIR (0.3.8, #11). Opens the real run-time window on a copy of the project with a test
/// screen of State Table pictures (a bit, a word, an HMI tag, an expression), seeded values and the poller never started
/// (no socket). Checks that each picture follows its value, that no data shows Default, and that nothing is written.
/// Writes PNGs and render-statepics.log; exit 0 on pass.</summary>
static class RenderStatePics
{
    public static async Task Run(string projectFolder, string dir, IClassicDesktopStyleApplicationLifetime life)
    {
        int fails = 0;
        var log = new List<string>();
        void Check(bool ok, string what) { var l = (ok ? "PASS " : "FAIL ") + what; log.Add(l); Console.WriteLine(l); if (!ok) fails++; }
        async Task Settle(int ms = 150) { await Task.Delay(ms); Dispatcher.UIThread.RunJobs(); }
        Directory.CreateDirectory(dir);
        var tmp = Path.Combine(Path.GetTempPath(), "studio500-view-render-pics-" + Guid.NewGuid().ToString("N")[..8]);
        var wires = new List<string>();
        int shot = 1;
        try
        {
            var src = StationProject.Open(projectFolder).Folder;
            foreach (var f in Directory.GetFiles(src, "*", SearchOption.AllDirectories))
            {
                var dest = Path.Combine(tmp, Path.GetRelativePath(src, f));
                Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                File.Copy(f, dest);
            }
            // Test-only additions on the copy: state pictures from the built-in catalog, an HMI tag, a test screen.
            List<(string State, string ImageName)> Adopt(string id) => ImageLibrary.AdoptSymbol(tmp, BuiltinSymbols.FindSymbol(id) ?? throw new InvalidOperationException("catalog symbol missing: " + id));
            var motor = Adopt("motor_isa");
            var sel = Adopt("selector_3pos");
            var cyl = Adopt("cylinder_pneumatic");
            var red = Adopt("lamp_pilot_red");
            new TagDatabase { Tags = [new() { Name = "CYL_POS", DataType = "INT", Access = "ReadWrite", MinRole = 0, InitialValue = JsonValue.Create(0) }] }.Save(tmp);
            JsonObject Img(string id, double x, string bind, StateTables.Table t)
            {
                var o = new JsonObject { ["id"] = id, ["type"] = "image", ["x"] = x, ["y"] = 60, ["w"] = 128, ["h"] = 128, ["keepAspect"] = true, ["imageName"] = t.Default, ["bindings"] = new JsonObject { ["StateValue"] = bind } };
                StateTables.Write(o, t);
                return o;
            }
            JsonObject Label(string id, double x, string text) => new() { ["id"] = id, ["type"] = "text", ["x"] = x, ["y"] = 200, ["w"] = 220, ["h"] = 40, ["text"] = text };
            var exprTable = new StateTables.Table([new("0", motor[0].ImageName, "off"), new("1", motor[1].ImageName, "on"), new("2", red[1].ImageName, "fault")], motor[0].ImageName, null);
            var screen = new JsonObject
            {
                ["id"] = "pictest", ["title"] = "STATE PICTURES TEST",
                ["objects"] = new JsonArray(
                    Img("imgMotor", 40, "::PLC.B3:0/15", StateTables.FromSymbol("motor_isa", motor)),
                    Img("imgSel", 300, "::PLC.N7:11", StateTables.FromSymbol("selector_3pos", sel)),
                    Img("imgCyl", 560, "::Tags.CYL_POS", StateTables.FromSymbol("cylinder_pneumatic", cyl)),
                    Img("imgExpr", 820, "iif(::PLC.B3:5/8, 2, iif(::PLC.B3:0/15, 1, 0))", exprTable),
                    Label("l1", 40, "B3:0/15 motor"), Label("l2", 300, "N7:11 selector"), Label("l3", 560, "HMI tag CYL_POS"), Label("l4", 820, "expression, fault B3:5/8")),
            };
            File.WriteAllText(Path.Combine(tmp, "screens", "zz-pictest.json"), screen.ToJsonString());
            var project = StationProject.Open(tmp);
            var errs = project.Validate(out _);
            Check(errs.Count == 0, "test copy with 4 State Table pictures validates (" + string.Join("; ", errs.Take(3)) + ")");

            var rt = new Runtime(project, null);
            rt.TestWire = (a, v) => { lock (wires) wires.Add($"{a}={v}"); return null; };
            var seed = new Dictionary<string, object> { ["N7:10"] = (short)0, ["N7:11"] = (short)0, ["B3:0/15"] = false, ["B3:5/8"] = false };
            void Seed(Quality q = Quality.Good) => rt.Poller.SeedForTest(seed, q);
            Seed();
            var w = new MainWindow(rt, testRun: false, startPoller: false);
            life.MainWindow = w;
            w.Show();
            await Settle(600);
            w.Navigate("pictest");
            await Settle(300);
            Check(w.CurrentScreen == "pictest", "on the test screen");
            string? Pic(string id) => rt.Bind.Read(id + ".ImageName") as string;
            string Name(string? n) => Path.GetFileName(n ?? "(none)");
            var images = w.GetLogicalDescendants().OfType<Image>().Where(i => i.Source is Bitmap).ToList();
            Check(images.Count >= 4, $"4 pictures drawn ({images.Count} bitmaps on screen)");
            async Task Png(string name)
            {
                var bmp = new RenderTargetBitmap(new PixelSize(MainWindow.W, MainWindow.H), new Vector(96, 96));
                bmp.Render((Control)w.Content!);
                bmp.Save(Path.Combine(dir, $"{shot++:00}-{name}.png"));
                await Task.CompletedTask;
            }
            Check(Name(Pic("imgMotor")) == "motor_isa_off.png" && Name(Pic("imgSel")) == "selector_3pos_left.png" && Name(Pic("imgCyl")) == "cylinder_pneumatic_off.png" && Name(Pic("imgExpr")) == "motor_isa_off.png",
                $"all at 0: motor off, selector left, cylinder retracted, expression off ({Name(Pic("imgMotor"))}, {Name(Pic("imgSel"))}, {Name(Pic("imgCyl"))}, {Name(Pic("imgExpr"))})");
            await Png("all-off");

            seed["B3:0/15"] = true; seed["N7:11"] = (short)2; Seed(); w.Refresh(); await Settle();
            await rt.WriteAsync("::Tags.CYL_POS", 1); w.Refresh(); await Settle();
            Check(Name(Pic("imgMotor")) == "motor_isa_on.png", "bit B3:0/15 = 1: motor on");
            Check(Name(Pic("imgSel")) == "selector_3pos_right.png", "word N7:11 = 2: selector right (third state)");
            Check(Name(Pic("imgCyl")) == "cylinder_pneumatic_on.png", "HMI tag CYL_POS = 1: cylinder extended");
            Check(Name(Pic("imgExpr")) == "motor_isa_on.png", "expression gives 1: on");
            await Png("running");

            seed["B3:5/8"] = true; seed["N7:11"] = (short)1; Seed(); w.Refresh(); await Settle();
            Check(Name(Pic("imgExpr")) == "lamp_pilot_red_on.png", "expression gives 2 (fault B3:5/8): the fault row picture");
            Check(Name(Pic("imgSel")) == "selector_3pos_center.png", "N7:11 = 1: selector center");
            seed["N7:11"] = (short)9; Seed(); w.Refresh(); await Settle();
            Check(Name(Pic("imgSel")) == "selector_3pos_left.png", "N7:11 = 9 (no row): Default (the first state)");
            await Png("fault");

            Seed(Quality.Bad); w.Refresh(); await Settle();
            Check(Name(Pic("imgMotor")) == "motor_isa_off.png" && Name(Pic("imgExpr")) == "motor_isa_off.png", "comms Bad: PLC pictures show Default, not a stale state");
            Check(Name(Pic("imgCyl")) == "cylinder_pneumatic_on.png", "comms Bad: the HMI tag picture still follows its HMI value");
            await Png("comms-bad");
            Seed(); w.Refresh(); await Settle();
            Check(Name(Pic("imgMotor")) == "motor_isa_on.png", "comms back: motor on again");

            var bitmaps = w.GetLogicalDescendants().OfType<Image>().Select(i => i.Source).OfType<Bitmap>().Select(b => b.PixelSize).ToList();
            Check(bitmaps.Count(s => s.Width == 128 && s.Height == 128) >= 4, "the pictures are the 128 x 128 library PNGs, loaded from the project images/ folder");
            lock (wires) Check(wires.Count == 0, "State Tables write nothing to the PLC (" + wires.Count + " writes)");
            rt.Dispose();
            w.Close();
        }
        catch (Exception e) { Check(false, "render-test-statepics threw: " + e); }
        finally
        {
            try { Directory.Delete(tmp, true); } catch { }
            log.Add(fails == 0 ? "RESULT: PASS" : $"RESULT: FAIL ({fails})");
            Console.WriteLine(log[^1]);
            File.WriteAllLines(Path.Combine(dir, "render-statepics.log"), log);
            Environment.ExitCode = fails == 0 ? 0 : 1;
            life.Shutdown(fails == 0 ? 0 : 1);
        }
    }
}
