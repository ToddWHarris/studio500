using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Studio500.View.Comms;
using System.Text;
using System.Text.Json.Nodes;

namespace Studio500.View.Editor;

/// <summary>--design --capture-anim DIR (0.4.13 Animations): the Animations group on a classic element (panel) in the
/// Properties pane, the State Table Definition dialog (Position and Size offered, per View Designer Help 11.01 Animations
/// tab), the table card with its Preview pick, the canvas preview, and Save leaving no preview in the file. Temp copy of
/// Sample-Station; PNGs and anim-ui.log; no PLC, no Test Run.</summary>
static class CaptureAnim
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
            await Settle(400);
            c.UpdateLayout();
            int bw = Math.Max(16, (int)Math.Ceiling(c.Bounds.Width)), bh = Math.Max(16, (int)Math.Ceiling(c.Bounds.Height));
            var bmp = new RenderTargetBitmap(new PixelSize(bw, bh), new Vector(96, 96));
            bmp.Render(c);
            var path = System.IO.Path.Combine(dir, $"{n++:00}-{name}.png");
            using (var fs = File.Create(path)) bmp.Save(fs);
            L("wrote " + path);
        }
        static IEnumerable<T> All<T>(Control root) => new[] { root }.Concat(root.GetLogicalDescendants().OfType<Control>()).OfType<T>();

        var tmp = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "studio500-view-anim-ui-" + Guid.NewGuid().ToString("N")[..8]);
        try
        {
            await Settle(1200);
            var sample = Program.FindSample();
            if (sample is null) { Check(false, "Sample-Station sample found"); return; }
            var saved = ProjectWriter.Save(EditableProject.Load(sample), System.IO.Path.Combine(tmp, Program.SampleName), backupPrev: false);
            w.OpenPath(saved.ManifestPath);
            await Settle(600);
            var screen = w.Canvas.Screen!;
            var obj = new JsonObject { ["id"] = "animPanel", ["type"] = "panel", ["title"] = "ANIM", ["x"] = 900, ["y"] = 40, ["w"] = 200, ["h"] = 100, ["fillColor"] = "#334455", ["fontColor"] = "#ffffff" };
            screen.Objects.Add(obj);
            w.Canvas.NotifyPropertyEdit();
            w.Canvas.Select("animPanel");
            await Settle();
            var pane = w.Properties;
            var anExp = All<Expander>(pane).FirstOrDefault(e => e.Header as string == "Animations" || (e.Header as Control) is { } hc && All<TextBlock>(hc).Any(t => t.Text == "Animations"));
            Check(anExp is not null, "a panel (classic element) has an Animations group in Properties");
            if (anExp is not null) anExp.IsExpanded = true;
            await Settle();
            var add = All<ComboBox>(pane).FirstOrDefault(c => c.Tag as string == "addAnimation");
            Check(add is not null && (add.ItemsSource as IEnumerable<string>)?.SequenceEqual(["Color Table", "State Table"]) == true, "Add Animation offers Color Table and State Table");
            await Shot(w, "panel-animations-group");

            // State Table Definition dialog
            add!.SelectedIndex = 1;
            await Settle(600);
            var dlg = PropertyPane.LastVdDialog;
            Check(dlg is not null && dlg.Title == "State Table Definition - animPanel", "State Table Definition dialog opens (" + dlg?.Title + ")");
            if (dlg is not null)
            {
                var boxes = All<CheckBox>(dlg).ToList();
                string keys = string.Join(",", boxes.Select(b => b.Tag as string));
                Check(keys == "fillColor,fontColor,opacity,visible,x,y,w,h,angle", "dialog offers FillColor, FontColor, Opacity, Visible and Position and Size X, Y, Width, Height, Angle (" + keys + ")");
                Check(All<Expander>(dlg).Any(e => e.Header as string == "Position and Size"), "dialog has a Position and Size group (View Designer Help: State Table drives Position and Size)");
                foreach (var b in boxes.Where(b => b.Tag as string is "x" or "angle" or "fillColor")) b.IsChecked = true;
                var cnt = All<NumericUpDown>(dlg).First(); cnt.Value = 2;
                await Shot(dlg, "state-table-definition");
                var ok = All<Button>(dlg).First(b => b.Content as string == "OK");
                ok.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await Settle(600);
            }
            var anims = VdObjects.ReadAnimations(obj);
            Check(anims.Count == 1 && anims[0].Kind == VdObjects.StateTable && anims[0].Props.SequenceEqual(["fillColor", "x", "angle"]) && anims[0].States.Count == 2 && anims[0].States[1].Set["x"] == "900",
                "OK adds StateTable_001 driving FillColor, X, Angle with 2 states that start from the Properties values");
            // Fill the table as a user would: Value N7:5, state 1 moves right, turns 30 degrees, red.
            anims[0] = anims[0] with { Value = "::PLC.N7:5" };
            anims[0].States[1].Set["x"] = "1000"; anims[0].States[1].Set["angle"] = "30"; anims[0].States[1].Set["fillColor"] = "#c62828";
            VdObjects.WriteAnimations(obj, anims);
            w.Canvas.NotifyPropertyEdit();
            w.Canvas.Select("animPanel");
            await Settle();
            var card = All<Border>(pane).FirstOrDefault(b => b.Tag as string == "animation:StateTable_001");
            var pv = All<ComboBox>(pane).FirstOrDefault(c => c.Tag as string == "animPreview:StateTable_001");
            Check(card is not null && pv is not null && pv.SelectedIndex == 0 && (pv.ItemsSource as IEnumerable<string>)?.SequenceEqual(["Default", "State 0", "State 1"]) == true,
                "the card shows the table with Preview: Default, State 0, State 1");
            Control? Drawn() => w.Canvas.Children.OfType<Canvas>().FirstOrDefault(c => c.Tag as string == "animPanel")?.Children.OfType<Control>().FirstOrDefault();
            Check(Drawn() is Border d0 && Canvas.GetLeft(d0) == 900, "canvas: Default draws the panel at X 900");
            pv!.SelectedIndex = 2;
            await Settle(400);
            var d1 = Drawn();
            Check(d1 is Border b1 && Canvas.GetLeft(b1) == 1000 && b1.RenderTransform is RotateTransform r1 && r1.Angle == 30 && b1.Background is ISolidColorBrush sb && sb.Color == Color.Parse("#c62828"),
                "canvas: Preview State 1 draws the panel at X 1000, Angle 30, red");
            await Shot(w, "canvas-preview-state1");
            Check(!w.Canvas.Screen!.Objects.Any(o => o.ToJsonString().Contains("preview", StringComparison.OrdinalIgnoreCase)), "the preview pick is not stored in the object");
            pv.SelectedIndex = 0;
            await Settle(300);
            Check(Drawn() is Border d2 && Canvas.GetLeft(d2) == 900, "Preview back to Default");
        }
        catch (Exception e) { Check(false, "capture-anim threw: " + e); }
        finally
        {
            try { Directory.Delete(tmp, true); } catch { }
            L(fails == 0 ? "RESULT: PASS" : $"RESULT: FAIL ({fails})");
            File.WriteAllText(System.IO.Path.Combine(dir, "anim-ui.log"), log.ToString());
            Environment.ExitCode = fails == 0 ? 0 : 1;
            life.Shutdown(fails == 0 ? 0 : 1);
        }
    }
}
