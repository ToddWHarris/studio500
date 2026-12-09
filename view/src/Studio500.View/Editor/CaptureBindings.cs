using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Controls.Shapes;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Studio500.View.Comms;
using System.Text;
using System.Text.Json.Nodes;

namespace Studio500.View.Editor;

/// <summary>--design --capture-bindings DIR (Phase 1): drive the binding UI on a temp copy of Sample-Station. Property pane chips,
/// Binding dialog (valid and invalid), Select tag, Convert to tag through its dialog, Undo, the canvas badges and dashed
/// outlines, and the Show binding kinds toggle. Writes PNGs and bindings-ui.log; no PLC connection, no Test Run.</summary>
static class CaptureBindings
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

        var tmp = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "studio500-view-bindings-ui-" + Guid.NewGuid().ToString("N")[..8]);
        try
        {
            await Settle(1200);
            var sample = Program.FindSample();
            if (sample is null) { Check(false, "Sample-Station sample found"); return; }
            var loaded = EditableProject.Load(sample);
            var saved = ProjectWriter.Save(loaded, System.IO.Path.Combine(tmp, Program.SampleName), backupPrev: false);
            w.OpenPath(saved.ManifestPath);
            await Settle(600);
            var p = w.Project!;
            var screen = w.Canvas.Screen!;
            Check(w.Canvas.ShowBindingKinds, "Show binding kinds is on by default");
            int dashed = w.Canvas.Children.OfType<Rectangle>().Count(r => r.Tag as string == "mark:direct");
            Check(dashed > 0, $"canvas: {dashed} objects with direct PLC addresses have a dashed outline");
            Check(w.Canvas.Children.OfType<StackPanel>().Any(s => s.Tag as string == "mark:kinds"), "canvas: binding kind badges drawn");
            await Shot(w, "canvas-binding-kinds");

            // An object with a bare address in its 0.3.x tag key.
            var obj = screen.Objects.First(o => (string?)o["type"] is "indicator" or "numeric" && o["tag"] is JsonValue);
            var id = (string)obj["id"]!;
            var addr = SlcAddress.Parse((string)obj["tag"]!).Canonical;
            w.Canvas.Select(id);
            await Settle();
            var pane = w.Properties;
            Check(All<TextBox>(pane).Any(t => t.Text == "::PLC." + addr), $"Value shows ::PLC.{addr} (stored bare {addr}, the 0.3.x form)");
            Check(All<TextBlock>(pane).Any(t => t.Text == "PLC"), "PLC chip shown");
            Check(All<TextBlock>(pane).Any(t => t.Text?.StartsWith("Bindings on this object") == true), "per-object Bindings list shown");
            Check(Btn(pane, "To tag...") is not null, "Bindings list offers To tag... for the direct address");
            await Shot(w, "property-pane-bindings");

            // Binding dialog
            var vprop = BindableProperties.Find((string?)obj["type"], "Value")!;
            _ = BindingUi.Edit(w, p, screen, obj, "Value", vprop.Type, (string)obj["tag"]!);
            await Settle(500);
            var dlg = BindingUi.LastDialog!;
            var box = All<TextBox>(dlg).First();
            Check(box.Text == "::PLC." + addr, "Binding dialog opens on ::PLC." + addr);
            await Shot(dlg, "binding-dialog");
            box.Text = "::PLC." + addr + " +";
            await Settle();
            Check(Btn(dlg, "OK")?.IsEnabled == false, "invalid expression: OK disabled");
            Check(box.BorderBrush == DesignerUi.Danger, "invalid expression: red outline");
            await Shot(dlg, "binding-dialog-syntax-error");
            box.Text = "iif(::PLC." + addr + ", 1, 0) && ::Local:HMIDevice.Display.CurrentScreenName == \"overview\"";
            await Settle();
            Check(Btn(dlg, "OK")?.IsEnabled == true, "valid expression: OK enabled");
            Check(All<TextBlock>(dlg).Any(t => t.Text == "fx"), "fx chip for an expression");
            await Shot(dlg, "binding-dialog-expression");
            dlg.Close();
            await Settle();
            Check((string?)obj["tag"] == (string)loaded.Screens.First(s => s.Def.Id == screen.Id).Def.Objects.First(o => (string?)o["id"] == id)["tag"]!, "Cancel leaves the object unchanged");

            // Select tag
            _ = BindingUi.SelectRef(w, p, write: false);
            await Settle(500);
            await Shot(BindingUi.LastDialog!, "select-tag");
            BindingUi.LastDialog!.Close();

            // Convert to tag through the dialog
            int uses = TagRefactor.CountAddressUses(p, addr, new ScopeTarget(RefScope.Project));
            _ = BindingUi.ConvertToTag(w, p, w.Undo, addr, screen.Id, id, "tag");
            await Settle(500);
            var cdlg = BindingUi.LastDialog!;
            Check(All<RadioButton>(cdlg).Count() == 4, "Convert dialog has 4 scopes");
            Check(All<RadioButton>(cdlg).Any(r => (r.Content as string)?.Contains($"Whole project  ({uses} use") == true), $"Whole project shows {uses} use(s)");
            await Shot(cdlg, "convert-to-tag");
            var tagName = All<TextBox>(cdlg).First().Text!;
            Btn(cdlg, "Convert")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await Settle();
            Check(p.TagDb?.Find(tagName)?.PlcAddress == addr, $"tag {tagName} created on {addr}");
            Check((string?)obj["tag"] == "::Tags." + tagName, "object now reads ::Tags." + tagName);
            Check(TagRefactor.CountAddressUses(p, addr, new ScopeTarget(RefScope.Project)) == 0, "no direct uses of " + addr + " left");
            Check(w.Undo.UndoName?.StartsWith("Convert") == true, "one Undo step: " + w.Undo.UndoName);
            Check(!p.Validate().HasErrors, "converted project validates");
            w.Canvas.Redraw(); w.Properties.Show(obj);
            await Settle();
            Check(All<TextBlock>(w.Properties).Any(t => t.Text == "TAG"), "TAG chip after Convert");
            Check(Btn(w.Properties, "Direct...") is not null, "Bindings list offers Direct... for the PLC tag");
            await Shot(w, "after-convert");

            // Undo
            w.UndoForTest();
            await Settle();
            Check((string?)obj["tag"] == addr || SlcAddress.Parse((string?)obj["tag"] ?? "X9:0").Canonical == addr, "Undo restores the bare address");
            Check(p.TagDb is null, "Undo removes the Tag Database created by Convert");
            await Shot(w, "after-undo");

            // Toggle badges off
            w.Canvas.ShowBindingKinds = false; w.Canvas.Redraw();
            await Settle();
            Check(!w.Canvas.Children.OfType<Rectangle>().Any(r => r.Tag as string == "mark:direct"), "Show binding kinds off: no dashed outlines");
            await Shot(w, "binding-kinds-off");
            w.Canvas.ShowBindingKinds = true; w.Canvas.Redraw();
        }
        catch (Exception e) { Check(false, "capture-bindings threw: " + e); }
        finally
        {
            try { Directory.Delete(tmp, true); } catch { }
            L(fails == 0 ? "RESULT: PASS" : $"RESULT: FAIL ({fails})");
            File.WriteAllText(System.IO.Path.Combine(dir, "bindings-ui.log"), log.ToString());
            Environment.ExitCode = fails == 0 ? 0 : 1;
            life.Shutdown(fails == 0 ? 0 : 1);
        }
    }
}
