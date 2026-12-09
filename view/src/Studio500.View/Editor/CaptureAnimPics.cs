using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Studio500.View.Comms;

namespace Studio500.View.Editor;

/// <summary>--design --capture-animpics DIR (0.4.14 picture per state): on an Image element, Animations > State Table offers
/// ImageName (View Designer Help 11.01 image.html: a State Table switches pictures by state), each state row has a Select
/// Image button and a thumbnail, "x" returns a row to the Default picture, the Preview combo shows the picture on the
/// canvas (not saved), and Validate flags a missing picture file. Temp copy of Sample-Station; PNGs and animpics-ui.log;
/// no PLC, no Test Run.</summary>
static class CaptureAnimPics
{
    static string Hash(Bitmap b) { using var ms = new MemoryStream(); b.Save(ms); return Convert.ToHexString(SHA256.HashData(ms.ToArray()))[..12]; }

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

        var tmp = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "studio500-view-animpics-ui-" + Guid.NewGuid().ToString("N")[..8]);
        try
        {
            await Settle(1200);
            var sample = Program.FindSample();
            if (sample is null) { Check(false, "Sample-Station sample found"); return; }
            var saved = ProjectWriter.Save(EditableProject.Load(sample), System.IO.Path.Combine(tmp, Program.SampleName), backupPrev: false);
            w.OpenPath(saved.ManifestPath);
            await Settle(600);
            var p = w.Project!;
            var screen = w.Canvas.Screen!;
            var motor = ImageLibrary.AdoptSymbol(p.SourceFolder!, BuiltinSymbols.FindSymbol("motor_isa")!);
            string Pic(string state) => motor.First(m => m.State == state).ImageName;
            string off = Pic("off"), on = Pic("on"), fault = Pic("fault");
            string H(string name) => Hash(new Bitmap(ImageLibrary.Resolve(p.SourceFolder, name)!));
            var obj = new JsonObject { ["id"] = "imgAnim", ["type"] = "image", ["x"] = 900, ["y"] = 40, ["w"] = 128, ["h"] = 128, ["keepAspect"] = true, ["imageName"] = off };
            screen.Objects.Add(obj);
            w.Canvas.NotifyPropertyEdit();
            w.Canvas.Select("imgAnim");
            await Settle();
            var pane = w.Properties;
            var anExp = All<Expander>(pane).FirstOrDefault(e => e.Header as string == "Animations" || (e.Header as Control) is { } hc && All<TextBlock>(hc).Any(t => t.Text == "Animations"));
            Check(anExp is not null, "an Image has an Animations group in Properties");
            if (anExp is not null) anExp.IsExpanded = true;
            await Settle();

            // State Table Definition: ImageName is offered for an Image
            var add = All<ComboBox>(pane).First(c => c.Tag as string == "addAnimation");
            add.SelectedIndex = 1;
            await Settle(600);
            var dlg = PropertyPane.LastVdDialog;
            Check(dlg is not null && dlg.Title == "State Table Definition - imgAnim", "State Table Definition dialog opens (" + dlg?.Title + ")");
            if (dlg is not null)
            {
                var boxes = All<CheckBox>(dlg).ToList();
                string keys = string.Join(",", boxes.Select(b => b.Tag as string));
                Check(keys == "imageName,opacity,visible,x,y,w,h,angle", "dialog offers ImageName first (General), then Opacity, Visible and Position and Size (" + keys + ")");
                Check(All<Expander>(dlg).Any(e => e.Header as string == "General"), "dialog has a General group holding ImageName");
                foreach (var b in boxes.Where(b => b.Tag as string == "imageName")) b.IsChecked = true;
                All<NumericUpDown>(dlg).First().Value = 3;
                await Shot(dlg, "state-table-definition-imagename");
                All<Button>(dlg).First(b => b.Content as string == "OK").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await Settle(600);
            }
            var anims = VdObjects.ReadAnimations(obj);
            Check(anims.Count == 1 && anims[0].Props.SequenceEqual(["imageName"]) && anims[0].States.Count == 3 && anims[0].States.All(s => s.Set["imageName"] == off),
                "OK adds StateTable_001 driving ImageName with 3 states that start from the current picture");
            anims[0] = anims[0] with { Value = "::PLC.N7:5" };
            VdObjects.WriteAnimations(obj, anims);
            w.Canvas.NotifyPropertyEdit();
            w.Canvas.Select("imgAnim");
            await Settle();

            // Pick a picture per row through the Select Image button (test seam answers the dialog)
            string? asked = null;
            string pickNext = on;
            SelectImageDialog.PickOverride = (_, _, cur) => { asked = cur; return Task.FromResult<string?>(pickNext); };
            Button? PickBtn(int row) => All<Grid>(w.Properties).FirstOrDefault(g => g.Tag as string == $"statePic:StateTable_001:{row}") is { } g ? All<Button>(g).FirstOrDefault(b => b.Content as string == "...") : null;
            Check(PickBtn(0) is not null && PickBtn(1) is not null && PickBtn(2) is not null, "each state row has a picture cell with a Select Image button");
            await Shot(w, "image-state-table-rows");
            PickBtn(1)!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await Settle(500);
            Check(asked == off, "Select Image opens on the row's current picture (asked for " + asked + ")");
            pickNext = fault;
            PickBtn(2)!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await Settle(500);
            SelectImageDialog.PickOverride = null;
            anims = VdObjects.ReadAnimations(obj);
            Check(anims[0].States[0].Set["imageName"] == off && anims[0].States[1].Set["imageName"] == on && anims[0].States[2].Set["imageName"] == fault, "row 1 stays the Default picture, row 2 picture on, row 3 picture fault");
            // State values 0,1,2 are already the defaults of the new table.
            Check(anims[0].States.Select(s => s.Value).SequenceEqual(["0", "1", "2"]), "state values 0, 1, 2");
            var cellTb = All<Grid>(w.Properties).First(g => g.Tag as string == "statePic:StateTable_001:1");
            Check(All<TextBox>(cellTb).Any(t => t.Text == System.IO.Path.GetFileName(on)) && All<Image>(cellTb).Any(), "the picture cell shows a thumbnail and the file name");
            await Shot(w, "rows-with-pictures");

            // Preview combo shows the picture on the canvas
            Control? Drawn() => w.Canvas.Children.OfType<Canvas>().FirstOrDefault(c => c.Tag as string == "imgAnim")?.Children.OfType<Control>().FirstOrDefault();
            bool Shows(string name) => Drawn() is Image im && im.Source is Bitmap b && Hash(b) == H(name);
            var pv = All<ComboBox>(w.Properties).First(c => c.Tag as string == "animPreview:StateTable_001");
            Check(pv.SelectedIndex == 0 && (pv.ItemsSource as IEnumerable<string>)?.SequenceEqual(["Default", "State 0", "State 1", "State 2"]) == true, "Preview combo: Default, State 0, State 1, State 2");
            Check(Shows(off), "canvas: Default shows the Properties picture (motor off)");
            pv.SelectedIndex = 2; await Settle(400);
            Check(Shows(on), "canvas: Preview State 1 shows the on picture");
            await Shot(w, "canvas-preview-state1-on");
            pv = All<ComboBox>(w.Properties).First(c => c.Tag as string == "animPreview:StateTable_001");
            pv.SelectedIndex = 3; await Settle(400);
            Check(Shows(fault), "canvas: Preview State 2 shows the fault picture");
            await Shot(w, "canvas-preview-state2-fault");
            Check(!w.Canvas.Screen!.Objects.Any(o => o.ToJsonString().Contains("preview", StringComparison.OrdinalIgnoreCase)), "the preview pick is not stored in the element");
            Check((string?)obj["imageName"] == off, "the element's own ImageName is still the Default");
            pv = All<ComboBox>(w.Properties).First(c => c.Tag as string == "animPreview:StateTable_001");
            pv.SelectedIndex = 0; await Settle(300);
            Check(Shows(off), "Preview back to Default shows the Default picture");

            // "x" returns a row to the Default picture
            var clr = All<Grid>(w.Properties).First(g => g.Tag as string == "statePic:StateTable_001:2");
            All<Button>(clr).First(b => b.Content as string == "x").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await Settle(400);
            anims = VdObjects.ReadAnimations(obj);
            Check(anims[0].States[2].Set["imageName"] == "", "x on row 3 blanks it (keeps the Default picture)");
            Check(!p.Validate().Errors.Any(e => e.Contains("imgAnim")), "Validate: the Image with a blank row and a named row has no errors (" + string.Join("; ", p.Validate().Errors.Where(e => e.Contains("imgAnim")).Take(2)) + ")");

            // Missing picture file is a Validate error
            anims[0].States[1].Set["imageName"] = "images/Builtin/ISASymbols/not_there.png";
            VdObjects.WriteAnimations(obj, anims);
            var errs = p.Validate().Errors.Where(e => e.Contains("imgAnim")).ToList();
            Check(errs.Any(e => e.Contains("Animation StateTable_001 state 1 picture") && e.Contains("image not found in the project library")), "Validate: a row naming a missing file is an error: " + errs.FirstOrDefault());
            anims[0].States[1].Set["imageName"] = on;
            VdObjects.WriteAnimations(obj, anims);
            Check(!p.Validate().Errors.Any(e => e.Contains("imgAnim")), "Validate: fixed again, no errors");
        }
        catch (Exception e) { Check(false, "capture-animpics threw: " + e); }
        finally
        {
            SelectImageDialog.PickOverride = null;
            try { Directory.Delete(tmp, true); } catch { }
            L(fails == 0 ? "RESULT: PASS" : $"RESULT: FAIL ({fails})");
            File.WriteAllText(System.IO.Path.Combine(dir, "animpics-ui.log"), log.ToString());
            Environment.ExitCode = fails == 0 ? 0 : 1;
            life.Shutdown(fails == 0 ? 0 : 1);
        }
    }
}
