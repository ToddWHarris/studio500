using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.LogicalTree;
using Avalonia.Media;
using Avalonia.Threading;
using Studio500.View.Comms;
using Studio500.View.Editor;
using System.Text.Json.Nodes;

namespace Studio500.View;

/// <summary>--render-test-wysiwyg DIR: Designer ScreenCanvas and Runtime/Test Run live fillColor / fontColor / chrome (0.3.12.7).</summary>
static class RenderWysiwyg
{
    public static async Task Run(string projectFolder, string dir, IClassicDesktopStyleApplicationLifetime life)
    {
        int fails = 0;
        var log = new List<string>();
        void Check(bool ok, string what) { var l = (ok ? "PASS " : "FAIL ") + what; log.Add(l); Console.WriteLine(l); if (!ok) fails++; }
        async Task Settle(int ms = 150) { await Task.Delay(ms); Dispatcher.UIThread.RunJobs(); }

        Directory.CreateDirectory(dir);
        life.ShutdownMode = ShutdownMode.OnExplicitShutdown;
        try
        {
            var canvas = new ScreenCanvas(new UndoStack()) { ShowBindingKinds = false };
            var host = new Window
            {
                Width = 1280, Height = 800, Title = "v03127 WYSIWYG",
                Content = canvas, WindowStartupLocation = WindowStartupLocation.Manual
            };
            life.MainWindow = host;
            host.Show();
            await Settle();

            var screen = new ScreenDef { Id = "overview", Title = "OVERVIEW", Kind = "screen", Width = 1280, Height = 616, Objects = [] };
            var btn = new JsonObject
            {
                ["id"] = "btnGo", ["type"] = "button", ["x"] = 40, ["y"] = 40, ["w"] = 160, ["h"] = 56, ["text"] = "GO"
            };
            screen.Objects.Add(btn);
            canvas.Bind(screen);
            canvas.Select("btnGo");
            await Settle();

            var vis0 = canvas.WidgetVisual("btnGo");
            Check(vis0 is not null, "default button is on the canvas");
            Check(IsHex(vis0?.Background, "#C8C8C8"),
                "default button fill is the type gray #C8C8C8, not a leftover color (got " + HexOf(vis0?.Background) + ")");

            btn["fillColor"] = "#22C55E";
            btn["fontColor"] = "#1F2937";
            btn["borderThickness"] = 4;
            btn["cornerRadius"] = 12;
            btn["bevel3d"] = true;
            canvas.NotifyPropertyEdit();
            await Settle();

            var vis = canvas.WidgetVisual("btnGo");
            Check(vis is not null, "button is still on the canvas after NotifyPropertyEdit");
            Check(IsHex(vis?.Background, "#22C55E"),
                "live fillColor #22C55E is on the canvas visual (got " + HexOf(vis?.Background) + ", must not stay gray)");
            Check(!IsHex(vis?.Background, "#C8C8C8"), "canvas fill is no longer the default gray #C8C8C8");
            var tb = TextOf(vis);
            Check(tb is not null && tb.Text == "GO", "button caption is the live text (got " + (tb?.Text ?? "null") + ")");
            Check(IsHex(tb?.Foreground, "#1F2937"),
                "live fontColor #1F2937 is on the canvas text (got " + HexOf(tb?.Foreground) + ")");
            Check(vis is not null && vis.BorderThickness.Left == 4, "live borderThickness 4 is on the canvas (got " + (vis?.BorderThickness.Left.ToString() ?? "?") + ")");
            Check(vis is not null && vis.CornerRadius.TopLeft == 12, "live cornerRadius 12 is on the canvas (got " + (vis?.CornerRadius.TopLeft.ToString() ?? "?") + ")");
            Check(vis is not null && vis.BoxShadow.Count > 0, "bevel3d paints a raised BoxShadow on the canvas");
            Check(canvas.HasSelectionChrome("btnGo"), "selection outline and handles stay visible on top of the colored button");

            btn["fillColor"] = "";
            btn["fontColor"] = "";
            canvas.NotifyPropertyEdit();
            await Settle();
            var visClear = canvas.WidgetVisual("btnGo");
            Check(IsHex(visClear?.Background, "#C8C8C8"),
                "Clear / Default fill returns the type gray #C8C8C8 (got " + HexOf(visClear?.Background) + ")");

            btn["fillColor"] = "#22C55E";
            btn["fontColor"] = "#1F2937";
            ButtonStates.Write(btn, [new ButtonStateRow(0, "READY", "#16A34A", "#FFFFFF", false), new ButtonStateRow(1, "FAULT", "#DC2626", "#FFFFFF", false)]);
            btn["previewState"] = 0;
            canvas.NotifyPropertyEdit();
            await Settle();
            var visS0 = canvas.WidgetVisual("btnGo");
            var tb0 = TextOf(visS0);
            Check(IsHex(visS0?.Background, "#16A34A") && tb0?.Text == "READY" && IsHex(tb0?.Foreground, "#FFFFFF"),
                "multi-state preview State 0 shows READY / #16A34A / #FFFFFF (fill=" + HexOf(visS0?.Background) + ", text=" + (tb0?.Text ?? "?") + ")");
            btn["previewState"] = 1;
            canvas.NotifyPropertyEdit();
            await Settle();
            var visS1 = canvas.WidgetVisual("btnGo");
            var tb1 = TextOf(visS1);
            Check(IsHex(visS1?.Background, "#DC2626") && tb1?.Text == "FAULT",
                "switching preview to State 1 updates the canvas to FAULT / #DC2626");

            var panel = new JsonObject { ["id"] = "pnl", ["type"] = "panel", ["x"] = 220, ["y"] = 40, ["w"] = 80, ["h"] = 40, ["fillColor"] = "#22C55E" };
            screen.Objects.Add(panel);
            canvas.NotifyPropertyEdit();
            await Settle();
            Check(IsHex(canvas.WidgetVisual("pnl")?.Background, "#22C55E"),
                "a panel fillColor also paints live on the canvas");

            host.Close();
            await Settle();
        }
        catch (Exception ex)
        {
            Check(false, "render-test-wysiwyg Designer exception: " + ex);
        }

        // 0.4.4: Designer canvas shares the runtime renderer (ScreenCanvas.Preview): real indicator lamps and labels, themed squares,
        // no generic "indicator: id" placeholder text, no WHY NOT RUNNING? badge in the chrome preview.
        try
        {
            var pproject = StationProject.Open(projectFolder);
            var prt = new Runtime(pproject, null);
            prt.Poller.SeedForTest(new Dictionary<string, object> { ["B3:5/0"] = true, ["B3:5/1"] = false }, Quality.Good);
            var pcanvas = new ScreenCanvas(new UndoStack()) { ShowBindingKinds = false, Preview = prt };
            var phost = new Window { Width = 1280, Height = 800, Title = "v044 preview", Content = pcanvas, WindowStartupLocation = WindowStartupLocation.Manual };
            life.MainWindow = phost;
            phost.Show();
            await Settle();
            var pscreen = new ScreenDef { Id = "overview", Title = "OVERVIEW", Kind = "screen", Width = 1280, Height = 616, Objects = [] };
            pscreen.Objects.Add(new JsonObject { ["id"] = "indOn", ["type"] = "indicator", ["x"] = 40, ["y"] = 40, ["w"] = 260, ["h"] = 48, ["label"] = "PAD LAMP", ["tag"] = "B3:5/0", ["fillColor"] = "#3C4561", ["fontColor"] = "#F0F2F7" });
            pscreen.Objects.Add(new JsonObject { ["id"] = "indOff", ["type"] = "indicator", ["x"] = 40, ["y"] = 110, ["w"] = 260, ["h"] = 48, ["label"] = "SPARE LAMP", ["tag"] = "B3:5/1", ["fillColor"] = "#3C4561", ["fontColor"] = "#F0F2F7" });
            pscreen.Objects.Add(new JsonObject { ["id"] = "num1", ["type"] = "numeric", ["x"] = 40, ["y"] = 180, ["w"] = 360, ["h"] = 56, ["label"] = "COUNT", ["tag"] = "N7:0", ["fillColor"] = "#1B2030" });
            pcanvas.Bind(pscreen);
            pcanvas.Select("indOn");
            await Settle(300);
            var all = pcanvas.GetLogicalDescendants().OfType<Control>().ToList();
            var texts = all.OfType<TextBlock>().Select(x => x.Text ?? "").ToList();
            Check(texts.Contains("PAD LAMP") && texts.Contains("SPARE LAMP") && texts.Contains("COUNT"), "preview shows the real labels (PAD LAMP, SPARE LAMP, COUNT)");
            Check(!texts.Any(x => x.StartsWith("indicator", StringComparison.OrdinalIgnoreCase) || x.StartsWith("numeric:", StringComparison.OrdinalIgnoreCase)), "no generic 'indicator: id' placeholder text on the canvas");
            Check(texts.Contains("ON") && texts.Contains("OFF"), "indicators preview ON and OFF like Test Run");
            bool Sq(string hex, bool stroke = false) => all.OfType<Avalonia.Controls.Shapes.Rectangle>().Any(r => (stroke ? r.Stroke : r.Fill) is ISolidColorBrush s && s.Color == Color.Parse(hex));
            Check(Sq(RuntimeTheme.Default.IndicatorOn) && Sq(RuntimeTheme.Default.IndicatorOff), "ON square is the themed orange and OFF square the themed dark (not white)");
            Check(Sq(RuntimeTheme.Default.IndicatorOutline, stroke: true), "indicator squares use the themed outline");
            Check(!texts.Any(x => x.Contains("WHY NOT RUNNING", StringComparison.OrdinalIgnoreCase)), "no WHY NOT RUNNING? badge in the Designer chrome preview");
            Check(texts.Contains("No active alarms") && all.OfType<Avalonia.Controls.Shapes.Rectangle>().Any(r => r.Fill is ISolidColorBrush s && s.Color == Color.Parse(RuntimeTheme.Default.BannerFill)), "idle alarm strip uses the themed fill");
            Check(pcanvas.HasSelectionChrome("indOn"), "selection outline and handles still work on a runtime-rendered widget");
            Check(pcanvas.PreviewVisual("indOn") is not null && pcanvas.PreviewVisual("num1") is not null, "each object has a visual tagged with its id (hit testing)");
            phost.Close();
            prt.Dispose();
            await Settle();
        }
        catch (Exception ex)
        {
            Check(false, "render-test-wysiwyg Designer preview exception: " + ex);
        }

        // Runtime / Test Run: static colors must stay visible when the poller is down and no write tag is bound.
        // Opening MainWindow with startPoller: false leaves Quality = Unknown (not Good), which used to paint Hc.Disabled.
        try
        {
            var project = StationProject.Open(projectFolder);
            var home = project.Screens[project.Station.HomeScreen];
            var saved = home.Objects.ToList();
            MainWindow? w = null;
            try
            {
                var rtBtn = new JsonObject
                {
                    ["id"] = "btnWysiwygRt", ["type"] = "button", ["style"] = "command",
                    ["x"] = 24, ["y"] = 24, ["w"] = 180, ["h"] = 64, ["text"] = "GO RT",
                    ["fillColor"] = "#22C55E", ["fontColor"] = "#1F2937",
                    ["borderThickness"] = 4, ["cornerRadius"] = 12, ["bevel3d"] = true,
                    ["minRole"] = 0
                };
                var stBtn = new JsonObject
                {
                    ["id"] = "btnWysiwygSt", ["type"] = "button", ["style"] = "command",
                    ["x"] = 220, ["y"] = 24, ["w"] = 180, ["h"] = 64, ["text"] = "STATE",
                    ["minRole"] = 0
                };
                ButtonStates.Write(stBtn, [new ButtonStateRow(0, "READY", "#16A34A", "#FFFFFF", false), new ButtonStateRow(1, "FAULT", "#DC2626", "#FFFFFF", false)]);
                var pnl = new JsonObject { ["id"] = "pnlWysiwygRt", ["type"] = "panel", ["x"] = 24, ["y"] = 100, ["w"] = 120, ["h"] = 48, ["title"] = "P", ["fillColor"] = "#22C55E" };
                var lbl = new JsonObject { ["id"] = "lblWysiwygRt", ["type"] = "text", ["x"] = 160, ["y"] = 110, ["w"] = 200, ["h"] = 32, ["text"] = "HELLO", ["fontColor"] = "#1F2937" };
                home.Objects.Add(rtBtn); home.Objects.Add(stBtn); home.Objects.Add(pnl); home.Objects.Add(lbl);

                var rt = new Runtime(project, null);
                Check(rt.Poller.Quality != Quality.Good, "Test Run starts offline (poller not started, Quality=" + rt.Poller.Quality + ")");
                w = new MainWindow(rt, testRun: true, startPoller: false);
                life.MainWindow = w;
                w.Show();
                await Settle(300);

                var shell = RuntimeShell(w.ContentCanvas, "btnWysiwygRt");
                Check(shell is not null, "Runtime/Test Run: the unbound command button is on the screen");
                Check(shell?.Background is ISolidColorBrush,
                    "Runtime/Test Run offline: fill is a solid color, not the NO COMMS Disabled hatch (got " + (shell?.Background?.GetType().Name ?? "null") + ")");
                Check(IsHex(shell?.Background, "#22C55E"),
                    "Runtime/Test Run offline: static fillColor #22C55E is on the button (got " + HexOf(shell?.Background) + ", must not be gray or hatch)");
                var rttb = TextOf(shell);
                Check(rttb is not null && (rttb.Text ?? "").Contains("GO RT"),
                    "Runtime/Test Run: caption is present (got " + (rttb?.Text ?? "null") + ")");
                Check(IsHex(rttb?.Foreground, "#1F2937"),
                    "Runtime/Test Run offline: static fontColor #1F2937 is on the button text (got " + HexOf(rttb?.Foreground) + ")");
                Check(shell is not null && shell.BorderThickness.Left == 4,
                    "Runtime/Test Run: borderThickness 4 is kept (got " + (shell?.BorderThickness.Left.ToString() ?? "?") + ")");
                Check(shell is not null && shell.CornerRadius.TopLeft == 12,
                    "Runtime/Test Run: cornerRadius 12 is on the button (got " + (shell?.CornerRadius.TopLeft.ToString() ?? "?") + ")");
                Check(shell is not null && shell.BoxShadow.Count > 0, "Runtime/Test Run: bevel3d paints a raised BoxShadow");

                var stShell = RuntimeShell(w.ContentCanvas, "btnWysiwygSt");
                var stTb = TextOf(stShell);
                Check(IsHex(stShell?.Background, "#16A34A") && stTb?.Text == "READY" && IsHex(stTb?.Foreground, "#FFFFFF"),
                    "Runtime/Test Run offline: multi-state with no indicator tag shows State 0 READY / #16A34A / #FFFFFF (fill=" + HexOf(stShell?.Background) + ", text=" + (stTb?.Text ?? "?") + ")");

                var pnlVis = w.ContentCanvas.Children.OfType<Border>().FirstOrDefault(b => (b.Tag as string) == "pnlWysiwygRt");
                Check(IsHex(pnlVis?.Background, "#22C55E"), "Runtime/Test Run: panel fillColor #22C55E is visible");
                var lblVis = w.ContentCanvas.Children.OfType<TextBlock>().FirstOrDefault(b => (b.Tag as string) == "lblWysiwygRt")
                    ?? w.GetLogicalDescendants().OfType<TextBlock>().FirstOrDefault(b => b.Text == "HELLO");
                Check(IsHex(lblVis?.Foreground, "#1F2937"), "Runtime/Test Run: label fontColor #1F2937 is visible (got " + HexOf(lblVis?.Foreground) + ")");

                // Quality.Bad must not revert the static colors either.
                rt.Poller.SeedForTest(new Dictionary<string, object>(), Quality.Bad);
                w.Refresh();
                await Settle();
                var shellBad = RuntimeShell(w.ContentCanvas, "btnWysiwygRt");
                Check(IsHex(shellBad?.Background, "#22C55E") && IsHex(TextOf(shellBad)?.Foreground, "#1F2937"),
                    "Runtime/Test Run Quality.Bad: static fill/font stay #22C55E / #1F2937 (got " + HexOf(shellBad?.Background) + " / " + HexOf(TextOf(shellBad)?.Foreground) + ")");
            }
            finally
            {
                w?.Close();
                home.Objects.Clear();
                foreach (var o in saved) home.Objects.Add(o);
            }
            await Settle();
        }
        catch (Exception ex)
        {
            Check(false, "render-test-wysiwyg Runtime/Test Run exception: " + ex);
        }

        await File.WriteAllLinesAsync(Path.Combine(dir, "render-wysiwyg.log"), log);
        Console.WriteLine(fails == 0 ? "render-test-wysiwyg: ALL PASS" : "render-test-wysiwyg: " + fails + " FAIL");
        Environment.ExitCode = fails == 0 ? 0 : 1;
        life.Shutdown(fails == 0 ? 0 : 1);
    }

    static Border? RuntimeShell(Canvas c, string id)
    {
        var host = c.Children.FirstOrDefault(ch => (ch.Tag as string) == id);
        if (host is Panel p) return p.Children.OfType<Border>().FirstOrDefault();
        return host as Border;
    }

    static TextBlock? TextOf(Border? b) =>
        b?.Child as TextBlock ?? b?.GetLogicalDescendants().OfType<TextBlock>().FirstOrDefault();

    static bool IsHex(IBrush? brush, string hex)
    {
        if (brush is not ISolidColorBrush s || !ColorPalette.TryParse(hex, out var r, out var g, out var b)) return false;
        return s.Color.R == r && s.Color.G == g && s.Color.B == b;
    }

    static string HexOf(IBrush? brush) =>
        brush is ISolidColorBrush s ? $"#{s.Color.R:X2}{s.Color.G:X2}{s.Color.B:X2}" : brush?.ToString() ?? "null";
}
