using System.Text.Json.Nodes;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Input;
using Avalonia.LogicalTree;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Studio500.View.Comms;

namespace Studio500.View;

/// <summary>--render-test-v050 DIR. View Designer style objects (Button, Numeric Display, Numeric
/// Input, Slider Horizontal and Vertical, Text Display, Text Input) on a test screen of a project copy: the placed look as
/// the Designer draws it, then the real run-time window with seeded values (poller never started; PLC writes that pass the
/// write check go to a test hook, not the wire). Drives Numeric Input keypad, slider release, Text Input entry, Button
/// Touch Press / Release and Key Press events, Color Table and State Table animations, Visible and Enabled.
/// PNGs and render-v050.log; exit 0 on pass.</summary>
static class RenderV050
{
    public static async Task Run(string projectFolder, string dir, IClassicDesktopStyleApplicationLifetime life)
    {
        int fails = 0;
        var log = new List<string>();
        void Check(bool ok, string what) { var l = (ok ? "PASS " : "FAIL ") + what; log.Add(l); Console.WriteLine(l); if (!ok) fails++; }
        async Task Settle(int ms = 150) { await Task.Delay(ms); Dispatcher.UIThread.RunJobs(); }
        Directory.CreateDirectory(dir);
        var tmp = Path.Combine(Path.GetTempPath(), "studio500-view-render-v050-" + Guid.NewGuid().ToString("N")[..8]);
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
            // Test-only rows on the copy: a writable N word and a writable bit.
            var tags = JsonNode.Parse(File.ReadAllText(Path.Combine(tmp, "tags.json")))!.AsArray();
            tags.Add(new JsonObject { ["address"] = "N7:98", ["name"] = "VD_TEST_WORD", ["type"] = "INT16", ["writable"] = true, ["minRole"] = 0, ["source"] = "render-test-v050 only" });
            tags.Add(new JsonObject { ["address"] = "B3:99/0", ["name"] = "VD_TEST_BIT", ["type"] = "BOOL", ["writable"] = true, ["minRole"] = 0, ["source"] = "render-test-v050 only" });
            File.WriteAllText(Path.Combine(tmp, "tags.json"), tags.ToJsonString());
            new TagDatabase
            {
                Tags =
                [
                    new() { Name = "SPT", DataType = "INT", Access = "ReadWrite", MinRole = 0, InitialValue = JsonValue.Create(25), Min = 0, Max = 100 },
                    new() { Name = "MODE", DataType = "INT", Access = "ReadWrite", MinRole = 0, InitialValue = JsonValue.Create(0) },
                    new() { Name = "FLAG", DataType = "BOOL", Access = "ReadWrite", MinRole = 0, InitialValue = JsonValue.Create(false) },
                    new() { Name = "NAME", DataType = "STRING", Access = "ReadWrite", MinRole = 0, InitialValue = JsonValue.Create("abc") },
                ],
            }.Save(tmp);

            JsonObject Make(string vd, int x, int y)
            {
                var o = VdObjects.Create(VdObjects.Find(vd)!, [], x, y);
                o["minRole"] = 0;
                if (vd == "NumericInput") { o["confirm"] = false; o["confirmWrite"] = false; }
                return o;
            }
            var btn = Make("Button", 40, 40);
            var nd = Make("NumericDisplay", 40, 100); nd["tag"] = "::Tags.SPT";
            var nd2 = Make("NumericDisplay", 140, 100); nd2["id"] = "NumericDisplay_002"; nd2["tag"] = "N7:98"; nd2["decimalPlaces"] = 2; nd2["trailingZeros"] = true;
            var ni = Make("NumericInput", 240, 100); ni["tag"] = "N7:98";
            var sh = Make("SliderHorizontal", 40, 160); sh["tag"] = "::Tags.SPT";
            var sv = Make("SliderVertical", 400, 40); sv["tag"] = "::Tags.SPT";
            var td = Make("TextDisplay", 40, 220);
            var ti = Make("TextInput", 200, 220); ti["tag"] = "::Tags.NAME";
            var hid = Make("TextDisplay", 40, 280); hid["id"] = "TextDisplay_002"; hid["text"] = "Hidden"; hid["visible"] = false;
            var dis = Make("NumericInput", 200, 280); dis["id"] = "NumericInput_002"; dis["tag"] = "N7:98"; dis["enabled"] = false;
            // Button events: Touch Press writes 7 to N7:98, Touch Release toggles FLAG, Key Press F2 increments SPT by 5.
            VdObjects.WriteEvents(btn,
            [
                new("Touch Press", null, [new JsonObject { ["action"] = "write", ["tag"] = "N7:98", ["value"] = "7" }]),
                new("Touch Release", null, [new JsonObject { ["action"] = "toggle", ["tag"] = "::Tags.FLAG" }]),
                new("Key Press", "F2", [new JsonObject { ["action"] = "increment", ["tag"] = "::Tags.SPT", ["by"] = 5 }]),
            ]);
            // Text Display: Color Table on MODE (1 = red text, 2 = green fill); State Table on MODE (1 = text RUNNING).
            var ct = VdObjects.NewAnimation(td, VdObjects.Find("TextDisplay")!, VdObjects.ColorTable, "ColorTable_001", 3, ["fontColor", "fillColor"]);
            ct = ct with { Value = "::Tags.MODE" };
            ct.States[1].Set["fontColor"] = "#ff0000";
            ct.States[2].Set["fillColor"] = "#00aa00";
            var stt = VdObjects.NewAnimation(td, VdObjects.Find("TextDisplay")!, VdObjects.StateTable, "StateTable_001", 2, ["text", "bold"]);
            stt = stt with { Value = "::Tags.MODE" };
            stt.States[1].Set["text"] = "RUNNING"; stt.States[1].Set["bold"] = "false";
            VdObjects.WriteAnimations(td, [ct, stt]);
            var objs = new JsonArray(); foreach (var o in new[] { btn, nd, nd2, ni, sh, sv, td, ti, hid, dis }) objs.Add(o);
            var screen = new JsonObject { ["id"] = "vdtest", ["title"] = "VD TEST", ["number"] = 7, ["objects"] = objs };
            File.WriteAllText(Path.Combine(tmp, "screens", "zz-vdtest.json"), screen.ToJsonString());

            var project = StationProject.Open(tmp);
            var verrs = project.Validate();
            Check(!verrs.Any(e => e.Contains("vdtest")), "Validate: the VD test screen has no errors: " + string.Join(" | ", verrs.Where(e => e.Contains("vdtest"))));
            Check(ScreenTags.WriteTargets(ni).Contains("N7:98") && ScreenTags.WriteTargets(sh).Contains("::Tags.SPT") && ScreenTags.WriteTargets(ti).Contains("::Tags.NAME"),
                "Numeric Input, Slider and Text Input write their own Value / Text");
            Check(ScreenTags.WriteTargets(btn).Contains("N7:98") && ScreenTags.WriteTargets(btn).Contains("::Tags.FLAG"), "Button event commands are write targets (write check applies)");
            Check(ScreenTags.Referenced(td).Contains("::Tags.MODE"), "animation Value bindings are read (subscribed)");

            // ---- Designer look (the Designer canvas draws through the same renderer with no window)
            var rt0 = new Runtime(project, null);
            var dc = new Canvas { Width = 640, Height = 360, Background = Brushes.White };
            var dwin = new Window { Width = 640, Height = 360, Content = dc, Title = "VD design look" };
            life.MainWindow = dwin; dwin.Show();
            var up0 = new List<Action>();
            var r0 = new ScreenRenderer(rt0, null!);
            foreach (var o in project.Screens["vdtest"].Objects) r0.RenderObject(dc, o, up0);
            foreach (var a in up0) a();
            await Settle(200); dwin.UpdateLayout();
            var bmp0 = new RenderTargetBitmap(new PixelSize(640, 360), new Vector(96, 96)); bmp0.Render(dc); bmp0.Save(Path.Combine(dir, "01-designer-look.png"));
            Border BoxOf(Canvas c, string id) => c.Children.OfType<Border>().First(b => (b.Tag as string) == id);
            string TextOf(Border b) => (b.Child as TextBlock)?.Text ?? "";
            Check(TextOf(BoxOf(dc, "NumericDisplay_001")) == "#####", "Designer: Numeric Display shows ##### (DigitsBeforeDecimal 5)");
            Check(TextOf(BoxOf(dc, "NumericInput_001")) == "#####", "Designer: Numeric Input shows #####");
            Check(TextOf(BoxOf(dc, "TextInput_001")) == "Text Input" && TextOf(BoxOf(dc, "TextDisplay_001")) == "Text Display" && TextOf(BoxOf(dc, "Button_001")) == "Button",
                "Designer: Text Input, Text Display and Button show their default text");
            bool Bg(Border b, string hex) => b.Background is ISolidColorBrush s && s.Color == Color.Parse(hex);
            Check(Bg(BoxOf(dc, "NumericInput_001"), "#1e2e3e") && Bg(BoxOf(dc, "TextInput_001"), "#1e2e3e") && Bg(BoxOf(dc, "Button_001"), "#1e2e3e"), "Designer: input and button fill #1e2e3e");
            Check(BoxOf(dc, "NumericInput_001").CornerRadius.TopLeft == 3 && BoxOf(dc, "NumericInput_001").BorderThickness.Left == 1, "Designer: Numeric Input corner radius 3, border 1");
            Check(BoxOf(dc, "NumericDisplay_001").Background == Brushes.Transparent && BoxOf(dc, "NumericDisplay_001").BorderThickness.Left == 0, "Designer: Numeric Display no fill, no border");
            Check(BoxOf(dc, "NumericDisplay_001").Width == 58 && BoxOf(dc, "NumericDisplay_001").Height == 29 && BoxOf(dc, "SliderHorizontal_001").Width == 192 && BoxOf(dc, "TextDisplay_001").Width == 121 && BoxOf(dc, "TextInput_001").Width == 98,
                "Designer: default sizes 58x29, 192x29, 121x29, 98x29");
            Check((BoxOf(dc, "NumericDisplay_001").Child as TextBlock)?.FontWeight == FontWeight.Bold && (BoxOf(dc, "NumericDisplay_001").Child as TextBlock)?.FontSize == 15, "Designer: font size 15, bold");
            Check(BoxOf(dc, "TextDisplay_002").IsVisible && BoxOf(dc, "TextDisplay_002").Opacity < 0.5, "Designer: Visible off stays on the canvas, dimmed");
            rt0.Dispose();

            // ---- Run time
            var rt = new Runtime(project, null);
            rt.TestWire = (a, v) => { lock (wires) wires.Add($"{a}={v}"); return null; };
            var seed = new Dictionary<string, object> { ["N7:10"] = (short)0, ["N7:98"] = (short)12, ["B3:99/0"] = false };
            rt.Poller.SeedForTest(seed, Quality.Good);
            var w = new MainWindow(rt, testRun: false, startPoller: false);
            life.MainWindow = w; w.Show();
            dwin.Close();
            await Settle(500);
            w.Navigate("vdtest"); await Settle(300);
            var cv = w.ContentCanvas;
            void Shot(string name)
            {
                var bmp = new RenderTargetBitmap(new PixelSize(MainWindow.W, MainWindow.H), new Vector(96, 96));
                bmp.Render((Control)w.Content!); bmp.Save(Path.Combine(dir, name + ".png"));
            }
            Shot("02-runtime");
            Check(TextOf(BoxOf(cv, "NumericDisplay_001")) == "25", "Run: Numeric Display ::Tags.SPT shows 25 (" + TextOf(BoxOf(cv, "NumericDisplay_001")) + ")");
            Check(TextOf(BoxOf(cv, "NumericDisplay_002")) == "12.00", "Run: DigitsAfterDecimal 2 with TrailingZeros shows 12.00 (" + TextOf(BoxOf(cv, "NumericDisplay_002")) + ")");
            Check(TextOf(BoxOf(cv, "TextInput_001")) == "abc", "Run: Text Input shows the STRING tag (abc)");
            Check(!BoxOf(cv, "TextDisplay_002").IsVisible, "Run: Visible off is hidden");

            // Numeric Input: keypad writes through the write check.
            Popups.LastKeypad = null;
            w.Renderer!.TapActions["NumericInput_001"](); await Settle();
            Check(Popups.LastKeypad is not null, "Numeric Input tap opens the keypad");
            foreach (var k in new[] { "4", "2", "ENTER" }) Popups.LastKeypad!.Press(k);
            await Settle(300);
            lock (wires) Check(wires.Contains("N7:98=42"), "keypad 42 ENTER writes N7:98 = 42: " + string.Join(",", wires));
            w.ClosePopup();
            Popups.LastKeypad = null;
            w.Renderer!.TapActions["NumericInput_002"](); await Settle();
            Check(Popups.LastKeypad is null && !w.PopupOpen, "Enabled off: a tap opens nothing");

            // Slider: release at 60 % writes 60 to SPT (HMI tag, in memory).
            var err = await w.Renderer!.SliderSet["SliderHorizontal_001"](0.6);
            Check(err is null && rt.Bind.Read("::Tags.SPT") is short s60 && s60 == 60, "Slider release at 60 % writes ::Tags.SPT = 60 (" + err + ")");
            w.Refresh(); await Settle();
            Check(TextOf(BoxOf(cv, "NumericDisplay_001")) == "60", "Numeric Display follows (60)");

            // Text Input: entry popup writes the STRING tag.
            Popups.LastTextEntry = null;
            w.Renderer!.TapActions["TextInput_001"](); await Settle();
            Check(Popups.LastTextEntry is not null, "Text Input tap opens the text entry popup");
            Popups.LastTextEntry!.Text = "Station 10";
            await Popups.LastTextEntryOk!(); await Settle();
            Check(rt.Bind.Read("::Tags.NAME") as string == "Station 10" && !w.PopupOpen, "OK writes ::Tags.NAME = Station 10 and closes");

            // Button events.
            lock (wires) wires.Clear();
            w.Renderer!.TapActions["Button_001"](); await Settle(300);
            lock (wires) Check(wires.Contains("N7:98=7") && rt.Bind.Read("::Tags.FLAG") is true, "Button Touch Press writes N7:98 = 7, Touch Release toggles ::Tags.FLAG to 1: " + string.Join(",", wires));
            foreach (var h in w.VdKeyHandlers.ToList()) { h.Handler(Key.F2, true); h.Handler(Key.F2, true); h.Handler(Key.F2, false); }
            await Settle(200);
            Check(rt.Bind.Read("::Tags.SPT") is short s65 && s65 == 65, "Key Press F2 increments SPT by 5 once (key repeat ignored): " + rt.Bind.Read("::Tags.SPT"));

            // Animations on the Text Display.
            Border TdBox() => BoxOf(cv, "TextDisplay_001");
            await rt.WriteAsync("::Tags.MODE", 1); w.Refresh(); await Settle();
            Shot("03-mode1");
            Check((TdBox().Child as TextBlock)?.Foreground is ISolidColorBrush fr && fr.Color == Color.Parse("#ff0000"), "Color Table state 1: FontColor red");
            Check(TextOf(TdBox()) == "RUNNING" && (TdBox().Child as TextBlock)?.FontWeight == FontWeight.Normal, "State Table state 1: Text RUNNING, Bold off");
            await rt.WriteAsync("::Tags.MODE", 2); w.Refresh(); await Settle();
            Check(Bg(TdBox(), "#00aa00") && TextOf(TdBox()) == "Text Display", "MODE 2: Color Table fill green; no State Table row: own Text");
            await rt.WriteAsync("::Tags.MODE", 9); w.Refresh(); await Settle();
            Check(TdBox().Background == Brushes.Transparent && (TdBox().Child as TextBlock)?.Foreground is ISolidColorBrush fb && fb.Color == Color.Parse("#000000"), "MODE 9 (no row): own colors");

            // No comms: PLC-bound Numeric Input cannot be touched.
            rt.Poller.SeedForTest(seed, Quality.Bad); w.Refresh(); await Settle();
            Popups.LastKeypad = null;
            w.Renderer!.TapActions["NumericInput_001"](); await Settle();
            Check(Popups.LastKeypad is null, "no comms: Numeric Input on N7:98 opens nothing");
            Check(TextOf(BoxOf(cv, "NumericInput_001")) == "#####", "no comms: ##### shown");
            Shot("04-nocomms");
            lock (wires) File.WriteAllLines(Path.Combine(dir, "wires.txt"), wires);
            rt.Dispose(); w.Close();
        }
        catch (Exception e) { Check(false, "render-test-v050 threw: " + e); }
        finally
        {
            try { Directory.Delete(tmp, true); } catch { }
            log.Add(fails == 0 ? "RESULT: PASS" : $"RESULT: FAIL ({fails})");
            Console.WriteLine(log[^1]);
            File.WriteAllLines(Path.Combine(dir, "render-v050.log"), log);
            Environment.ExitCode = fails == 0 ? 0 : 1;
            life.Shutdown(fails == 0 ? 0 : 1);
        }
    }
}
