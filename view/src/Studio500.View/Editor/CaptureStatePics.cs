using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.LogicalTree;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Studio500.View.Comms;
using System.Text;
using System.Text.Json.Nodes;

namespace Studio500.View.Editor;

/// <summary>--design --capture-statepics DIR (0.3.8, #11): the Image State Table card, "From symbol..." (picker and apply,
/// one Undo step), the Select Image state labels, Save and reload, on a temp copy of Sample-Station. PNGs and statepics-ui.log;
/// no PLC, no Test Run.</summary>
static class CaptureStatePics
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
        static Button? Btn(Control root, string content) => All<Button>(root).FirstOrDefault(b => b.Content as string == content);

        var tmp = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "studio500-view-statepics-ui-" + Guid.NewGuid().ToString("N")[..8]);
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
            var first = ImageLibrary.Adopt(p.SourceFolder!, "builtin/ButtonsAndSwitches/lamp_pilot_green_off.png");
            var obj = new JsonObject { ["id"] = "imgState", ["type"] = "image", ["x"] = 1100, ["y"] = 20, ["w"] = 128, ["h"] = 128, ["keepAspect"] = true, ["imageName"] = first };
            screen.Objects.Add(obj);
            w.Canvas.NotifyPropertyEdit();
            w.Canvas.Select("imgState");
            await Settle();
            var pane = w.Properties;
            Check(All<TextBlock>(pane).Any(t => t.Text == "State Table (picture by state)") && Btn(pane, "From symbol...") is not null && Btn(pane, "New State Table") is not null,
                "Image properties show the State Table card with From symbol... and New State Table");
            await Shot(w, "image-no-state-table");

            // From symbol picker
            _ = SelectImageDialog.PickSymbol(w);
            await Settle(500);
            var dlg = SelectImageDialog.LastDialog!;
            var items = All<ListBoxItem>(dlg).Where(i => i.Tag is BuiltinSymbols.CatalogSymbol).ToList();
            int multi = BuiltinSymbols.Catalog().Count(s => s.IsMultiState);
            Check(items.Count == multi && multi == 34, $"From symbol lists the {multi} multi-state symbols, each with its state strip ({items.Count} rows)");
            Check(All<TextBlock>(dlg).Count(t => t.Text?.Contains("[interim") == true) == 6, "the 6 stepped bar sets are marked [interim] in the picker");
            Check(All<TextBlock>(dlg).Any(t => t.Text?.Contains("frames: on > run2 > run3") == true), "running frames (frames.cycle) are shown");
            Check(All<TextBlock>(dlg).Any(t => t.Text?.Contains("selector_3pos") == true || t.Text?.Contains("(0 left, 1 center, 2 right)") == true), "the selector shows its value order 0 left, 1 center, 2 right");
            await Shot(dlg, "from-symbol-picker");
            dlg.Close(); await Settle();

            // Apply motor_isa, bind the value, check the card
            var sym = BuiltinSymbols.FindSymbol("motor_isa")!;
            Check(pane.ApplySymbol(sym) is null, "From symbol motor_isa applies");
            await Settle();
            var t = StateTables.Read(obj);
            Check(t is { Rows.Count: 5, Symbol: "motor_isa" } && t.Rows[0].Value == "0" && t.Rows[1].Value == "1" && t.Default.EndsWith("motor_isa_off.png") && (string?)obj["imageName"] == t.Default,
                "State Table rows 0 off, 1 on, Default off; ImageName shows the Default in the Designer");
            Check(t!.Rows.All(r => ImageLibrary.Resolve(p.SourceFolder, r.ImageName) is not null), "both state files were copied into images/Builtin/ISASymbols/");
            Check((int?)obj["w"] == 128 && (int?)obj["h"] == 128, "the object keeps its size");
            ObjectBindings.Set(obj, BindableProperties.Find("image", StateTables.ValueProp)!, "::PLC.B3:0/15");
            pane.Show(obj);
            await Settle();
            Check(All<TextBox>(pane).Any(x => x.Text == "::PLC.B3:0/15") && All<TextBlock>(pane).Any(x => x.Text == StateTables.ValueProp), "the card shows the State value binding (::PLC.B3:0/15)");
            Check(All<TextBox>(pane).Count(x => x.Text is "0" or "1") >= 2 && Btn(pane, "Add row") is not null && Btn(pane, "Remove State Table") is not null, "the card shows the Value / Image rows, Default, Add row and Remove State Table");
            Check(!p.Validate().HasErrors, "the project validates with the State Table");
            await Shot(w, "state-table-card");
            {
                var head = All<TextBlock>(pane).FirstOrDefault(x => x.Text == "State Table (picture by state)");
                var at = head?.TranslatePoint(new Point(0, 0), pane);
                pane.Offset = new Vector(0, Math.Max(0, (at?.Y ?? 0) - 8));
                await Settle(500);
                Check(pane.Presenter is Avalonia.Controls.Presenters.ScrollContentPresenter && pane.Extent.Height > pane.Viewport.Height && pane.Offset.Y > 0, "the Properties pane scrolls down to the State Table card (0.3.8 fix)");
                L($"probe: template {pane.Template is not null}, visual children {Avalonia.VisualTree.VisualExtensions.GetVisualChildren(pane).Count()}, presenter {pane.Presenter?.GetType().Name}, extent {pane.Extent.Height:0}, viewport {pane.Viewport.Height:0}, offset {pane.Offset.Y:0}, bounds {pane.Bounds.Height:0}, card at {at?.Y:0}");
                await Shot(w, "state-table-card-scrolled");
                pane.Offset = default;
            }
            // Undo, redo by applying again
            w.UndoForTest(); await Settle();
            Check(!StateTables.Has(obj) && (string?)obj["imageName"] == first, "Undo removes the State Table and restores the picture (one step)");
            Check(pane.ApplySymbol(sym) is null && StateTables.Has(obj), "apply again");
            Check(p.Validate().Errors.Any(e => e.Contains("no State value binding")), "without its value binding the project does not validate (State Table has no State value binding)");
            ObjectBindings.Set(obj, BindableProperties.Find("image", StateTables.ValueProp)!, "::PLC.B3:0/15");

            // Select Image labels
            _ = SelectImageDialog.Pick(w, p, (string?)obj["imageName"]);
            await Settle(600);
            var si = SelectImageDialog.LastDialog!;
            var labels = All<TextBlock>(si).Select(x => x.Text ?? "").ToList();
            Check(labels.Any(x => x.EndsWith("Motor ISA  (on)")) && labels.Any(x => x.Contains("[placeholder]")) && labels.Any(x => x.StartsWith("TanksAndContainers")),
                "Select Image labels state files (Motor ISA (on)), marks placeholders, lists the new categories");
            await Shot(si, "select-image-states");
            si.Close(); await Settle();

            // ImageName binding blocks From symbol
            var copy = new JsonObject { ["id"] = "imgBound", ["type"] = "image", ["x"] = 1100, ["y"] = 200, ["w"] = 64, ["h"] = 64, ["imageName"] = first,
                ["bindings"] = new JsonObject { ["ImageName"] = "iif(::PLC.B3:0/15, \"" + first + "\", \"" + first + "\")" } };
            screen.Objects.Add(copy);
            w.Canvas.NotifyPropertyEdit(); w.Canvas.Select("imgBound"); await Settle();
            Check(pane.ApplySymbol(sym) is string blocked && blocked.Contains("ImageName binding") && !StateTables.Has(copy), "From symbol is refused while the Image has an ImageName binding");
            screen.Objects.Remove(copy);

            var folder = System.IO.Path.Combine(tmp, Program.SampleName);
            ProjectWriter.Save(p, folder, backupPrev: false);
            var re = EditableProject.Load(folder);
            L("saved to " + folder + "; screens " + re.Screens.Count + "; imgState in " + string.Join(",", re.Screens.Where(s => s.Def.Objects.Any(o => (string?)o["id"] == "imgState")).Select(s => s.Def.Id)));
            var ro = re.Screens.SelectMany(s => s.Def.Objects).First(o => (string?)o["id"] == "imgState");
            L("reloaded: " + ro.ToJsonString());
            Check(StateTables.Read(ro) is { Rows.Count: 5 } && ObjectBindings.Get(ro, StateTables.ValueProp) == "::PLC.B3:0/15", "Save and reload keeps the State Table and its value");
            var rv = re.Validate(); L("format " + ProjectFormat.For(re) + "; " + string.Join("; ", rv.Errors.Take(5)));
            Check(ProjectFormat.For(re) == "jachmi-project/2" && !rv.HasErrors, "the saved project is format 2 and validates");
        }
        catch (Exception x) { Check(false, "capture-statepics threw: " + x); }
        finally
        {
            try { Directory.Delete(tmp, true); } catch { }
            L(fails == 0 ? "RESULT: PASS" : $"RESULT: FAIL ({fails})");
            File.WriteAllText(System.IO.Path.Combine(dir, "statepics-ui.log"), log.ToString());
            Environment.ExitCode = fails == 0 ? 0 : 1;
            life.Shutdown(fails == 0 ? 0 : 1);
        }
    }
}
