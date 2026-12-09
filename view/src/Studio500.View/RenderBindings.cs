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

/// <summary>--render-test-bindings DIR (Phase 1). Renders a synthetic screen whose objects use Tag Database tags, ::PLC
/// addresses, expressions and element properties, with the real ScreenRenderer and seeded values (no PLC; the poller is
/// never started). Also drives Runtime.WriteAsync for HMI tags and refused targets, which never reach a socket.
/// Writes PNGs and render-bindings.log to DIR; exit 0 on pass.</summary>
static class RenderBindings
{
    static JsonObject Obj(string id, string type, double x, double y, double w, double h, params (string k, JsonNode v)[] more)
    {
        var o = new JsonObject { ["id"] = id, ["type"] = type, ["x"] = x, ["y"] = y, ["w"] = w, ["h"] = h };
        foreach (var (k, v) in more) o[k] = v;
        return o;
    }
    static JsonObject B(params (string k, string v)[] kv) { var o = new JsonObject(); foreach (var (k, v) in kv) o[k] = v; return o; }

    public static async Task Run(string projectFolder, string dir, IClassicDesktopStyleApplicationLifetime life)
    {
        int fails = 0;
        var log = new List<string>();
        void Check(bool ok, string what) { var l = (ok ? "PASS " : "FAIL ") + what; log.Add(l); Console.WriteLine(l); if (!ok) fails++; }
        Directory.CreateDirectory(dir);
        var tmp = Path.Combine(Path.GetTempPath(), "studio500-view-render-bind-" + Guid.NewGuid().ToString("N")[..8]);
        try
        {
            var src = StationProject.Open(projectFolder).Folder;
            foreach (var f in Directory.GetFiles(src, "*", SearchOption.AllDirectories))
            {
                var dest = Path.Combine(tmp, Path.GetRelativePath(src, f));
                Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                File.Copy(f, dest);
            }
            new TagDatabase
            {
                Tags =
                [
                    new() { Name = "RUN_VER", PlcAddress = "B3:0/2", DataType = "BOOL", Access = "ReadWrite", MinRole = 1 },
                    new() { Name = "PART_COUNT", PlcAddress = "N7:0", DataType = "INT", Units = "parts" },
                    new() { Name = "REMOTE_RESET", PlcAddress = "B3:70/0", DataType = "BOOL", Access = "ReadWrite" },
                    new() { Name = "SAFETY5", PlcAddress = "B3:0/5", DataType = "BOOL", Access = "ReadOnly" },
                    new() { Name = "SETPOINT", DataType = "INT", Access = "ReadWrite", InitialValue = JsonValue.Create(5), Min = 0, Max = 100 },
                    new() { Name = "HMI_FLAG", DataType = "BOOL", Access = "ReadWrite", InitialValue = JsonValue.Create(false) },
                    new() { Name = "HMI_RO", DataType = "INT", Access = "ReadOnly", InitialValue = JsonValue.Create(3) },
                ],
            }.Save(tmp);
            var project = StationProject.Open(tmp);
            Check(project.TagDb?.Tags.Count == 7, "project copy loads tagdb.json (7 tags)");
            var rt = new Runtime(project, null);   // never connects: Poller.Start is not called
            var screen = new ScreenDef { Id = "bindtest", Title = "BINDING TEST" };
            screen.Objects.AddRange([
                Obj("txtExpr", "text", 20, 20, 300, 40, ("text", "static"), ("bindings", B(("Text", "\"Count \" + ::Tags.PART_COUNT")))),
                Obj("numTag", "numeric", 340, 20, 300, 56, ("tag", "::Tags.PART_COUNT")),
                Obj("numBare", "numeric", 660, 20, 300, 56, ("tag", "N7:0"), ("label", "BARE N7:0")),
                Obj("indTag", "indicator", 20, 90, 300, 56, ("tag", "::Tags.RUN_VER")),
                Obj("txtHide", "text", 340, 90, 300, 40, ("text", "HIDDEN WHEN COUNT <= 100"), ("visibleTag", "::Tags.PART_COUNT > 100")),
                Obj("txtProp", "text", 660, 90, 300, 40, ("text", "FOLLOWS txtHide.Visible"), ("visibleTag", "txtHide.Visible")),
                Obj("txtOpac", "text", 20, 160, 300, 40, ("text", "OPACITY = SETPOINT*10 %"), ("bindings", B(("Opacity", "::Tags.SETPOINT * 10")))),
                Obj("txtX", "text", 0, 220, 300, 40, ("text", "X = N7:0 * 10"), ("bindings", B(("X", "::PLC.N7:0 * 10")))),
                Obj("panFill", "panel", 340, 280, 300, 120, ("title", "FILL BY RUN_VER"), ("bindings", B(("FillColor", "iif(::Tags.RUN_VER, \"#00AA00\", \"#AA0000\")"), ("Title", "\"RUN \" + iif(::Tags.RUN_VER, \"ON\", \"OFF\")")))),
                Obj("btnEn", "button", 20, 280, 240, 72, ("text", "ENABLED BY HMI_FLAG"), ("enableTag", "::Tags.HMI_FLAG"),
                    ("bindings", B(("Text", "iif(::Tags.HMI_FLAG, \"STOP\", \"START\")")))),
                Obj("txtColor", "text", 660, 160, 300, 40, ("text", "COLOR"), ("bindings", B(("FontColor", "iif(::Tags.PART_COUNT > 10, \"#C80000\", \"#000000\")")))),
                Obj("txtEnab", "text", 660, 220, 300, 40, ("text", "TOUCH ONLY WHEN HMI_FLAG"), ("bindings", B(("Enabled", "::Tags.HMI_FLAG")))),
                Obj("txtUnits", "text", 660, 420, 300, 40, ("text", "u"), ("bindings", B(("Text", "::Tags.PART_COUNT.@Units")))),
            ]);
            var canvas = new Canvas { Width = 1280, Height = 616, Background = Brushes.White };
            var win = new Window { Width = 1280, Height = 616, Content = canvas, Title = "Studio 500 View render bindings", CanResize = false };
            life.MainWindow = win;
            win.Show();
            var up = new List<Action>();
            var cmap = new Dictionary<string, List<Control>>();
            var renderer = new ScreenRenderer(rt, null!);
            rt.Bind.PropValue = renderer.PropValue;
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
                for (int i = 0; i < 2; i++) foreach (var a in up) a();   // twice: element properties settle in one pass
                await Task.Delay(200);
                Dispatcher.UIThread.RunJobs();
                win.UpdateLayout();
                var bmp = new RenderTargetBitmap(new PixelSize(1280, 616), new Vector(96, 96));
                bmp.Render(canvas);
                bmp.Save(Path.Combine(dir, $"render-bindings-{name}.png"));
            }
            IEnumerable<TextBlock> Texts(string id) => cmap[id].SelectMany(c => new[] { c }.Concat(c.GetLogicalDescendants().OfType<Control>())).OfType<TextBlock>();
            bool HasText(string id, string t) => Texts(id).Any(x => x.Text == t);
            string AllText(string id) => string.Join(" | ", Texts(id).Select(x => x.Text));
            bool Shown(string id) => cmap[id].All(x => x.IsVisible);
            object? P(string id, string prop) => renderer.Props.TryGetValue(id, out var d) ? d.GetValueOrDefault(prop) : null;
            IEnumerable<IBrush?> Backgrounds(string id) => cmap[id].SelectMany(c => new[] { c }.Concat(c.GetLogicalDescendants().OfType<Control>())).OfType<Border>().Select(b => b.Background);
            bool HasBg(string id, string hex) => Backgrounds(id).OfType<ISolidColorBrush>().Any(b => b.Color == Color.Parse(hex));

            var good = new Dictionary<string, object> { ["B3:0/2"] = true, ["N7:0"] = (short)42, ["B3:70/0"] = false };
            await Phase("1-good", good, Quality.Good);
            Check(HasText("txtExpr", "Count 42"), "Text bound to an expression: \"Count 42\" (" + AllText("txtExpr") + ")");
            Check(Texts("numTag").Any(t => t.Text?.StartsWith("42") == true), "Numeric Value ::Tags.PART_COUNT shows 42 (" + AllText("numTag") + ")");
            Check(Texts("numTag").Any(t => t.Text?.Contains("PART_COUNT") == true), "Numeric caption defaults to the tag name");
            Check(Texts("numBare").Any(t => t.Text?.StartsWith("42") == true), "0.3.x bare N7:0 still shows 42");
            Check(HasText("indTag", "ON"), "Indicator Value ::Tags.RUN_VER is ON (" + AllText("indTag") + ")");
            Check(P("indTag", "Value") is true, "Indicator Value property is true (for Element.Property use)");
            Check(!Shown("txtHide"), "Visible bound to ::Tags.PART_COUNT > 100 hides at 42");
            Check(!Shown("txtProp"), "Visible bound to txtHide.Visible follows the other element (hidden)");
            Check(Math.Abs(cmap["txtOpac"][0].Opacity - 0.5) < 1e-6, $"Opacity bound to ::Tags.SETPOINT * 10 = 50 % (got {cmap["txtOpac"][0].Opacity})");
            Check(Math.Abs(Canvas.GetLeft(cmap["txtX"][0]) - 420) < 1e-6, $"X bound to ::PLC.N7:0 * 10 = 420 (got {Canvas.GetLeft(cmap["txtX"][0])})");
            Check(HasBg("panFill", "#00AA00"), "Panel FillColor iif(::Tags.RUN_VER, green, red) is green");
            Check(HasText("panFill", "RUN ON"), "Panel Title expression \"RUN ON\"");
            Check(P("btnEn", "Enabled") is false, "Button Enabled bound to HMI tag HMI_FLAG (false) is disabled");
            Check(HasText("btnEn", "START"), "Button Text expression shows START (" + AllText("btnEn") + ")");
            Check(Texts("txtColor").Any(t => t.Foreground is ISolidColorBrush b && b.Color == Color.Parse("#C80000")), "Text FontColor expression is red at 42");
            Check(cmap["txtEnab"].All(c => !c.IsHitTestVisible), "Enabled binding 0 on a text element: cannot be touched");
            Check(HasText("txtUnits", "parts"), ".@Units shows \"parts\"");

            // Writes: none of these reach a socket (HMI tags are in memory; refusals happen before the client).
            rt.LoginAs("eng", 3);
            Check(await rt.WriteAsync("::Tags.HMI_FLAG", true) is null, "Runtime write ::Tags.HMI_FLAG = 1 (HMI tag, in memory)");
            Check(await rt.WriteAsync("::Tags.SETPOINT", 8) is null && rt.Bind.Read("::Tags.SETPOINT") is short s8 && s8 == 8, "Runtime write ::Tags.SETPOINT = 8");
            Check(await rt.WriteAsync("::Tags.SETPOINT", 500) is string e500, "Runtime write above Max is refused");
            Check(await rt.WriteAsync("::Tags.HMI_RO", 1) is string ro && ro.Contains("Read only"), "Runtime write to a Read only HMI tag is refused");
            Check(await rt.WriteAsync("::Tags.SAFETY5", true) is string s5, "Runtime write ::Tags.SAFETY5 (B3:0/5) is refused before any socket");
            Check(await rt.WriteAsync("::PLC.B3:0/5", true) is string s5b, "Runtime write ::PLC.B3:0/5 is refused");
            Check(await rt.WriteAsync("::PLC.B3:0/11", true) is string && await rt.WriteAsync("::PLC.B3:0/12", true) is string, "Runtime writes to B3:0/11 and B3:0/12 are refused");
            Check(await rt.WriteAsync("::PLC.N7:0 + 1", 1) is string ex && ex.Contains("expression"), "Runtime write to an expression is refused");
            Check(await rt.WriteAsync("::PLC.I:0.0/1", true) is string io && await rt.WriteAsync("::PLC.F8:0", 1) is string, "Runtime writes to I: and F8 are refused");
            Check(await rt.ToggleAsync("::Tags.HMI_FLAG") is null && rt.Bind.Read("::Tags.HMI_FLAG") is false, "Toggle an HMI BOOL tag (true -> false), in memory");
            await rt.WriteAsync("::Tags.HMI_FLAG", true);
            await Phase("2-after-writes", good, Quality.Good);
            Check(P("btnEn", "Enabled") is true && HasText("btnEn", "STOP"), "after HMI_FLAG = 1: button enabled, text STOP");
            Check(cmap["txtEnab"].All(c => c.IsHitTestVisible), "after HMI_FLAG = 1: text element can be touched");
            Check(Math.Abs(cmap["txtOpac"][0].Opacity - 0.8) < 1e-6, "after SETPOINT = 8: opacity 80 %");

            var big = new Dictionary<string, object>(good) { ["N7:0"] = (short)150, ["B3:0/2"] = false };
            await Phase("3-count150", big, Quality.Good);
            Check(Shown("txtHide") && Shown("txtProp"), "count 150: txtHide shown, and txtProp follows it");
            Check(HasBg("panFill", "#AA0000") && HasText("panFill", "RUN OFF"), "RUN_VER 0: panel red, RUN OFF");
            Check(Math.Abs(Canvas.GetLeft(cmap["txtX"][0]) - 1500) < 1e-6, "X follows N7:0 (1500)");

            await Phase("4-comms-bad", big, Quality.Bad);
            Check(HasText("txtExpr", "####"), "comms Bad: PLC-based text shows ####");
            Check(Texts("numTag").Any(t => t.Text == "####"), "comms Bad: numeric through a PLC tag shows ####");
            Check(Shown("txtHide"), "comms Bad: Visible with no data stays shown (fail visible)");
            Check(Math.Abs(cmap["txtOpac"][0].Opacity - 0.8) < 1e-6, "comms Bad: HMI-tag opacity still applies");
            Check(P("btnEn", "Enabled") is false, "comms Bad: button Enabled is false (the button's comms rule blocks presses even with HMI_FLAG = 1)");
            Check(HasText("txtUnits", "parts"), "comms Bad: .@Units still shows");
            rt.Dispose();
        }
        catch (Exception e) { Check(false, "render bindings threw: " + e); }
        finally { try { Directory.Delete(tmp, true); } catch { } }
        log.Add(fails == 0 ? "RESULT: PASS" : $"RESULT: FAIL ({fails})");
        Console.WriteLine(log[^1]);
        File.WriteAllLines(Path.Combine(dir, "render-bindings.log"), log);
        Environment.ExitCode = fails == 0 ? 0 : 1;
        life.Shutdown(fails == 0 ? 0 : 1);
    }
}
