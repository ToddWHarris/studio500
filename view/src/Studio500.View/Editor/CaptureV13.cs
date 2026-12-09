using System.Text;
using System.Text.Json.Nodes;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.LogicalTree;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Studio500.View.Comms;

namespace Studio500.View.Editor;

/// <summary>--design --capture-v13 DIR (weekend, open issue V13, View's queue): on a temp copy of Sample-Station in the real
/// Designer window. (1) a multi-state button on the canvas is drawn by the shared runtime renderer and shows the Preview
/// state picked in Properties; (2) an indicator with no fill of its own uses the theme widget fill on a dark screen and the
/// r27 light field on a light screen; (3) adding an HMI tag in the Tag Database refreshes the canvas preview without a
/// screen switch. PNGs and capture-v13.log; no PLC, no Test Run.</summary>
static class CaptureV13
{
    public static async Task Run(DesignerWindow w, string dir, IClassicDesktopStyleApplicationLifetime life)
    {
        Directory.CreateDirectory(dir);
        var log = new StringBuilder();
        int fails = 0, n = 1;
        void L(string s) { log.AppendLine(s); Console.WriteLine(s); }
        void Check(bool ok, string what) { L((ok ? "PASS " : "FAIL ") + what); if (!ok) fails++; }
        async Task Settle(int ms = 300) { await Task.Delay(ms); Dispatcher.UIThread.RunJobs(); }
        async Task Shot(Control c, string name)
        {
            await Settle(300);
            c.UpdateLayout();
            int bw = Math.Max(16, (int)Math.Ceiling(c.Bounds.Width)), bh = Math.Max(16, (int)Math.Ceiling(c.Bounds.Height));
            var bmp = new RenderTargetBitmap(new PixelSize(bw, bh), new Vector(96, 96));
            bmp.Render(c);
            var path = System.IO.Path.Combine(dir, $"{n++:00}-{name}.png");
            using (var fs = File.Create(path)) bmp.Save(fs);
            L("wrote " + path);
        }
        static string Hex(IBrush? b) => b is ISolidColorBrush s ? $"#{s.Color.R:X2}{s.Color.G:X2}{s.Color.B:X2}" : "(none)";
        var tmp = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "studio500-view-v13-" + Guid.NewGuid().ToString("N")[..8]);
        try
        {
            await Settle(1200);
            var sample = Program.FindSample();
            if (sample is null) { Check(false, "Sample-Station sample found"); return; }
            var saved = ProjectWriter.Save(EditableProject.Load(sample), System.IO.Path.Combine(tmp, Program.SampleName), backupPrev: false);
            w.OpenPath(saved.ManifestPath);
            await Settle(800);
            var p = w.Project!;
            Check(w.ShowScreenById("overview"), "overview screen open on the canvas");
            await Settle(400);
            var canvas = w.Canvas;
            Check(canvas.Preview is not null, "the canvas has its offline preview runtime");
            var screen = canvas.Screen!;

            // (1) multi-state button through the runtime renderer
            var btn = new JsonObject { ["id"] = "v13Btn", ["type"] = "button", ["x"] = 40, ["y"] = 420, ["w"] = 180, ["h"] = 60, ["text"] = "GO" };
            ButtonStates.Write(btn, [new ButtonStateRow(0, "READY", "#16A34A", "#FFFFFF", false), new ButtonStateRow(1, "FAULT", "#DC2626", "#FFFFFF", true)]);
            btn["previewState"] = 0;
            screen.Objects.Add(btn);
            canvas.NotifyPropertyEdit();
            await Settle();
            Control? Vis(string id) => canvas.PreviewVisual(id);
            List<Control> Desc(Control? c) => c is null ? [] : c.GetVisualDescendants().OfType<Control>().Prepend(c).ToList();
            var v0 = Desc(Vis("v13Btn"));
            Check(canvas.WidgetVisual("v13Btn") is null || v0.Count > 3, "the multi-state button is drawn by the runtime renderer, not the plain Designer box (" + v0.Count + " visuals)");
            Check(v0.OfType<TextBlock>().Any(t => t.Text == "READY") && v0.OfType<Border>().Any(b => Hex(b.Background) == "#16A34A"), "Preview state 0 shows READY on #16A34A with the runtime chrome");
            await Shot(canvas, "multistate-preview-state0");
            btn["previewState"] = 1;
            canvas.NotifyPropertyEdit();
            await Settle(700);
            var v1 = Desc(Vis("v13Btn"));
            Check(v1.OfType<TextBlock>().Any(t => t.Text == "FAULT") && v1.OfType<Border>().Any(b => Hex(b.Background) == "#DC2626"), "Preview state 1 shows FAULT on #DC2626 (the blink row is drawn steady in the Designer, not dimmed)");
            await Shot(canvas, "multistate-preview-state1");

            // (2) default indicator fill follows the screen
            var ind = new JsonObject { ["id"] = "v13Ind", ["type"] = "indicator", ["x"] = 260, ["y"] = 420, ["w"] = 360, ["h"] = 56, ["label"] = "V13 LAMP", ["tag"] = "::Tags.V13_LAMP" };
            screen.Objects.Add(ind);
            var oldBg = screen.BackgroundColor;
            canvas.NotifyPropertyEdit();
            await Settle();
            var lightBox = Desc(Vis("v13Ind")).OfType<Border>().FirstOrDefault();
            Check(Hex(lightBox?.Background) == "#FFFFFF", "light screen: an indicator with no fill keeps the r27 white field (" + Hex(lightBox?.Background) + ")");
            var stLight = Desc(Vis("v13Ind")).OfType<TextBlock>().LastOrDefault();
            Check(stLight?.Text is "?" or "####" or "", "before the HMI tag exists the indicator shows no data (" + stLight?.Text + ")");
            screen.BackgroundColor = "#1B2030";
            canvas.NotifyPropertyEdit();
            await Settle();
            var darkBox = Desc(Vis("v13Ind")).OfType<Border>().FirstOrDefault();
            Check(Hex(darkBox?.Background) == Hex(Hc.WFill) && Hex(darkBox?.Background) != "#FFFFFF", "dark screen: an indicator with no fill uses the theme widget fill " + Hex(Hc.WFill) + " (" + Hex(darkBox?.Background) + "), not the legacy white box");
            var lbl = Desc(Vis("v13Ind")).OfType<TextBlock>().FirstOrDefault(t => t.Text == "V13 LAMP");
            Check(lbl is not null && Hex(lbl.Foreground) == Hex(Hc.WText), "dark screen: the indicator label is the theme widget text " + Hex(Hc.WText) + " (" + Hex(lbl?.Foreground) + ")");
            ind["fillColor"] = "#FFFF00";
            canvas.NotifyPropertyEdit();
            await Settle();
            Check(Hex(Desc(Vis("v13Ind")).OfType<Border>().FirstOrDefault()?.Background) == "#FFFF00", "an indicator with its own fill keeps it on a dark screen");
            ind.Remove("fillColor");
            canvas.NotifyPropertyEdit();
            await Settle();
            await Shot(canvas, "indicator-dark-screen");

            // (3) live preview refresh after a Tag Database edit (no screen switch)
            int before = w.PreviewRefreshCount;
            w.MarkDirty();
            await Settle(DesignerWindow.PreviewRefreshDelayMs + 400);
            Check(w.PreviewRefreshCount == before, "an edit that does not change tags or station does not rebuild the preview");
            p.TagDb ??= new TagDatabase();
            p.TagDb.Tags.Add(new() { Name = "V13_LAMP", DataType = "BOOL", Access = "ReadWrite", MinRole = 0, InitialValue = JsonValue.Create(true) });
            w.MarkDirty();
            await Settle(150);
            Check(w.PreviewRefreshCount == before, "the refresh waits for the edit to settle (debounced)");
            await Settle(DesignerWindow.PreviewRefreshDelayMs + 600);
            Check(w.PreviewRefreshCount == before + 1, $"after the Tag Database edit the preview runtime rebuilt once ({w.PreviewRefreshCount - before})");
            Check(w.Canvas.Screen?.Id == "overview", "still on the same screen (no screen switch needed)");
            var stOn = Desc(Vis("v13Ind")).OfType<TextBlock>().LastOrDefault();
            Check(stOn?.Text == "ON", "the indicator bound to the new HMI tag now shows ON from its initial value (" + stOn?.Text + ")");
            await Shot(canvas, "live-refresh-after-tag-add");
            screen.BackgroundColor = oldBg;
            screen.Objects.Remove(btn); screen.Objects.Remove(ind);
            Check(!System.IO.Directory.EnumerateFiles(System.IO.Path.Combine(System.IO.Path.GetDirectoryName(sample)!, Program.SampleName), "*", SearchOption.AllDirectories).Append(sample).Any(f => File.GetLastWriteTime(f) > DateTime.Now.AddMinutes(-2)), "the sample project folder was not written");
        }
        catch (Exception e) { Check(false, "capture-v13 threw: " + e); }
        finally
        {
            L(fails == 0 ? "RESULT: PASS" : $"RESULT: FAIL ({fails})");
            File.WriteAllText(System.IO.Path.Combine(dir, "capture-v13.log"), log.ToString());
            try { Directory.Delete(tmp, true); } catch { }
            Environment.ExitCode = fails == 0 ? 0 : 1;
            life.Shutdown(fails == 0 ? 0 : 1);
        }
    }
}
