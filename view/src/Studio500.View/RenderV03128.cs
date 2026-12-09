using System.Text.Json.Nodes;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Avalonia.LogicalTree;
using Studio500.View.Comms;
using Studio500.View.Editor;

namespace Studio500.View;

/// <summary>--render-test-v03128 DIR: 0.3.12.8 Designer Dark chrome, color picker sync, Property Pane expanders,
/// popup canvas without title/nav chrome, screen-select tabs, Toolbox, Required security, Style field.</summary>
static class RenderV03128
{
    public static async Task Run(string projectFolder, string dir, IClassicDesktopStyleApplicationLifetime life)
    {
        int fails = 0;
        var log = new List<string>();
        void Check(bool ok, string what) { var l = (ok ? "PASS " : "FAIL ") + what; log.Add(l); Console.WriteLine(l); if (!ok) fails++; }
        async Task Settle(int ms = 150) { await Task.Delay(ms); Dispatcher.UIThread.RunJobs(); }

        Directory.CreateDirectory(dir);
        life.ShutdownMode = ShutdownMode.OnExplicitShutdown;
        var root = Path.Combine(Path.GetTempPath(), "studio500-view-render-v03128-" + Guid.NewGuid().ToString("N")[..8]);
        try
        {
            var p = NewProject.Create(new NewProjectOptions
            {
                Name = "V03128", Location = root, Title = "V03128",
                EndpointHost = "127.0.0.1", EndpointPort = 44878
            });
            var screen = p.Screens.First(s => !s.IsPopup).Def;
            var popup = ScreenOps.NewPopup(p, "Tips").Def;
            popup.Width = 480; popup.Height = 320;
            popup.BackgroundColor = "#E4E4E4";
            popup.Objects.Add(new JsonObject
            {
                ["id"] = "txtHi", ["type"] = "text", ["x"] = 16, ["y"] = 16, ["w"] = 200, ["h"] = 32,
                ["text"] = "Hello", ["style"] = "label"
            });

            var btn = new JsonObject
            {
                ["id"] = "btnGo", ["type"] = "button", ["x"] = 40, ["y"] = 40, ["w"] = 160, ["h"] = 56,
                ["text"] = "GO", ["minRole"] = 0
            };
            var num = new JsonObject
            {
                ["id"] = "num1", ["type"] = "numeric", ["x"] = 40, ["y"] = 120, ["w"] = 160, ["h"] = 40,
                ["integerDigits"] = 5, ["decimalPlaces"] = 0
            };
            var txt = new JsonObject
            {
                ["id"] = "txt1", ["type"] = "text", ["x"] = 40, ["y"] = 180, ["w"] = 200, ["h"] = 32,
                ["text"] = "Note me", ["style"] = "note"
            };
            screen.Objects.Add(btn);
            screen.Objects.Add(num);
            screen.Objects.Add(txt);

            p.Station.PlcScreenSelect = new PlcScreenSelectDef
            {
                Word = "N7:10",
                Follow = true,
                Map = Enumerable.Range(10, 21).ToDictionary(i => i.ToString(), _ => screen.Id)
            };

            // ---- Color picker N34 sync
            var picker = new ColorPickerField();
            var phost = new Window { Width = 400, Height = 200, Content = picker, WindowStartupLocation = WindowStartupLocation.Manual };
            DesignerUi.StyleWindow(phost);
            life.MainWindow = phost;
            phost.Show();
            await Settle();
            picker.OpenFlyout();
            await Settle();
            picker.PickSwatch("#22C55E");
            await Settle();
            picker.LoseFocus();
            await Settle();
            Check(string.Equals(picker.Value, "#22C55E", StringComparison.OrdinalIgnoreCase),
                "color picker model is #22C55E after swatch click (got " + (picker.Value ?? "null") + ")");
            Check(string.Equals(picker.HexText, "#22C55E", StringComparison.OrdinalIgnoreCase),
                "hex text box stays populated with #22C55E after close/unfocus (got '" + picker.HexText + "')");
            Check(IsHex(picker.SwatchFill, "#22C55E"),
                "swatch chip is green #22C55E (got " + HexOf(picker.SwatchFill) + ")");
            phost.Close();

            // ---- Canvas: base screen still has locked chrome; popup does not
            var canvas = new ScreenCanvas(new UndoStack()) { ShowBindingKinds = false };
            var chost = new Window { Width = 1300, Height = 820, Content = canvas, WindowStartupLocation = WindowStartupLocation.Manual };
            life.MainWindow = chost;
            chost.Show();
            await Settle();
            canvas.Bind(screen);
            await Settle();
            Check(canvas.ShowsLockedChrome, "base screen canvas still paints the locked Title strip and Nav bar");
            Check(canvas.ContentOffsetY == ScreenCanvas.ContentTop && canvas.FrameWidth == ScreenCanvas.FrameW,
                "base screen frame is 1280x800 with the content offset below the title strip");

            canvas.Bind(popup);
            await Settle();
            Check(!canvas.ShowsLockedChrome, "popup canvas does not paint the locked Title strip or Nav bar");
            Check(canvas.IsPopupBound && canvas.ContentOffsetY == 0 && canvas.FrameWidth == 480 && canvas.FrameHeight == 320,
                "popup canvas is 480x320 with content origin at 0,0 (got " + canvas.FrameWidth + "x" + canvas.FrameHeight + " offset " + canvas.ContentOffsetY + ")");
            Check(canvas.Children.OfType<Avalonia.Controls.Shapes.Rectangle>().All(r =>
                    r.Fill != Hc.Bar || r.Height < 80),
                "no full-width title-strip / nav-bar chrome bands on the popup canvas");
            var labels = string.Join("|", canvas.Children.OfType<TextBlock>().Select(tb => tb.Text ?? ""));
            Check(!labels.Contains("Title strip") && !labels.Contains("Nav bar"),
                "popup canvas has no Title strip / Nav bar labels (got " + labels + ")");
            Check(IsHex(canvas.Background, "#E4E4E4") || IsHex(canvas.Background, popup.BackgroundColor!),
                "popup canvas background is the popup Background color (got " + HexOf(canvas.Background as IBrush) + ")");
            chost.Close();

            // ---- Property pane: General only on first visit, memory per object, no Style text box, digit labels, Required security
            var pane = new PropertyPane();
            var undo = new UndoStack();
            pane.Attach(new Window(), p, undo);
            var ph = new Window { Width = 320, Height = 800, Content = pane, WindowStartupLocation = WindowStartupLocation.Manual };
            DesignerUi.StyleWindow(ph);
            life.MainWindow = ph;
            ph.Show();
            await Settle();
            pane.SetScreenScope(screen.Id);
            pane.Show(btn, screen);
            await Settle();
            var open0 = pane.Groups().ToDictionary(g => (g.Header as string) ?? "", g => g.IsExpanded);
            Check(open0.GetValueOrDefault("General") && !open0.GetValueOrDefault("Appearance")
                && !open0.GetValueOrDefault("Behavior") && !open0.GetValueOrDefault("States")
                && !open0.GetValueOrDefault("Bindings / Events") && !open0.GetValueOrDefault("Position & Size"),
                "first select of a new object expands only General (got " + string.Join(", ", open0.Select(kv => kv.Key + "=" + kv.Value)) + ")");

            var appear = pane.FindGroup("Appearance");
            Check(appear is not null, "Appearance group is present");
            if (appear is not null) appear.IsExpanded = true;
            await Settle();

            pane.Show(num, screen);
            await Settle();
            var openNum = pane.Groups().ToDictionary(g => (g.Header as string) ?? "", g => g.IsExpanded);
            Check(openNum.GetValueOrDefault("General") && !openNum.GetValueOrDefault("Appearance"),
                "switching to a first-time numeric expands only General (does not inherit the previous object's Appearance)");
            var labelsPane = Descendants(pane).OfType<TextBlock>().Select(tb => tb.Text ?? "").ToList();
            Check(labelsPane.Any(s => s.Contains("Digits left of decimal")), "numeric labels include Digits left of decimal");
            Check(labelsPane.Any(s => s.Contains("Digits right of decimal")), "numeric labels include Digits right of decimal");
            Check(labelsPane.Any(s => s.Contains("16-bit INT") && s.Contains("32-bit")),
                "wrapped helper note mentions 16-bit INT and 32-bit Long/Float ranges");
            Check(!labelsPane.Contains("Integer digits") && !labelsPane.Contains("Decimal places"),
                "old Integer digits / Decimal places labels are gone");
            Check(labelsPane.All(s => s != "Style"), "raw Style text box is gone from Numeric (and is not a free-text Style label)");

            pane.Show(btn, screen);
            await Settle();
            Check(pane.FindGroup("Appearance")?.IsExpanded == true,
                "returning to the button remembers Appearance expanded while this screen is open");

            pane.SetScreenScope("other-screen");
            pane.SetScreenScope(screen.Id);
            pane.Show(btn, screen);
            await Settle();
            Check(pane.FindGroup("Appearance")?.IsExpanded != true,
                "switching screens resets expander memory; button starts with only General open again");

            pane.Show(txt, screen);
            await Settle();
            var txtLabels = Descendants(pane).OfType<TextBlock>().Select(tb => tb.Text ?? "").ToList();
            Check(txtLabels.Contains("Text style"), "Text objects have a Text style dropdown, not a raw Style text box");
            Check(Descendants(pane).OfType<ComboBox>().Any(c => c.Items.OfType<string>().Contains("Label") && c.Items.OfType<string>().Contains("Note")),
                "Text style dropdown lists Label and Note");

            pane.Show(null, screen);
            await Settle();
            var screenLabels = Descendants(pane).OfType<TextBlock>().Select(tb => tb.Text ?? "").ToList();
            Check(screenLabels.Contains("Required security"), "Screen properties expose Required security");
            Check(Descendants(pane).OfType<ComboBox>().Any(c => c.Items.OfType<string>().Contains("None (0)")),
                "Required security dropdown includes None (0)");

            pane.Show(null, popup);
            await Settle();
            var popLabels = Descendants(pane).OfType<TextBlock>().Select(tb => tb.Text ?? "").ToList();
            Check(popLabels.Contains("Required security") && popLabels.Contains("Width") && popLabels.Contains("Height"),
                "Popup properties include Required security, Width and Height (got " + string.Join(", ", popLabels.Where(s => s.Length>0 && s.Length<40).Take(30)) + ")");
            var popChecks = Descendants(pane).OfType<CheckBox>().Select(c => c.Content as string ?? "").ToList();
            Check(popChecks.Contains("Centered") && popChecks.Contains("Modal") && popChecks.Contains("Close on outside tap")
                && popChecks.Contains("Show close button") && popChecks.Contains("Show title bar"),
                "Popup behavior includes Centered, Modal, Close on outside tap, Show close button, Show title bar");
            Check(popLabels.Contains("Background color") && popLabels.Contains("Border color") && popLabels.Contains("Border thickness"),
                "Popup appearance includes Background color, Border color and Border thickness");
            ph.Close();

            // ---- Designer window: Dark theme, no Popup trigger, Project Images node, screen-select tabs
            var s5v = Path.Combine(root, "V03128", "View", "V03128.s5v");
            if (!File.Exists(s5v))
            {
                // NewProject.Create may have used a different folder layout; save explicitly.
                var dest = Path.Combine(root, "View");
                Directory.CreateDirectory(dest);
                s5v = Path.Combine(dest, "V03128.s5v");
                ViewFile.SaveS5v(p, s5v);
            }
            else
            {
                ViewFile.SaveS5v(p, s5v);
            }

            var dw = new DesignerWindow(s5v);
            life.MainWindow = dw;
            dw.Show();
            await Settle(400);
            Check(dw.RequestedThemeVariant == ThemeVariant.Dark || dw.ActualThemeVariant == ThemeVariant.Dark,
                "Designer window requests ThemeVariant.Dark (requested " + dw.RequestedThemeVariant + ", actual " + dw.ActualThemeVariant + ")");
            Check(IsDark(dw.Background) || IsHex(dw.Background, "#0F141A") || IsHex(dw.Background, "#161B22"),
                "Designer window background is a dark chrome color (got " + HexOf(dw.Background) + ")");
            Check(IsLight(DesignerUi.Text) || IsHex(DesignerUi.Text, "#F8FAFC"),
                "DesignerUi.Text is a light color for Dark mode contrast (got " + HexOf(DesignerUi.Text) + ")");
            Check(!dw.ToolboxButtons.Any(b => string.Equals(b.Content as string, "Popup trigger", StringComparison.Ordinal)
                    || Equals(b.Tag, "popupTrigger")),
                "Toolbox no longer lists Popup trigger");
            Check(dw.ToolboxButtons.Any(b => Equals(b.Tag, "button") && (b.Content as string) == "Button"),
                "Toolbox still has Button (Open popup lives on the Button properties)");

            // Project Images node
            var tree = Descendants(dw).OfType<TreeView>().FirstOrDefault();
            var headers = tree is null ? [] : FlattenTree(tree).Select(i => i.Header as string ?? "").ToList();
            Check(headers.Contains("Project Images") && headers.Contains("Built-in"),
                "Project Explorer has Project Images beside Built-in under Images (got " + string.Join(", ", headers) + ")");

            dw.ShowScreenSelect();
            await Settle(300);
            dw.ScreenSelect?.UpdateLayout();
            await Settle(200);
            Check(dw.ScreenSelect is not null, "Screen select page opened");
            if (dw.ScreenSelect is { } ss)
            {
                Check(ss.Tabs.Items.Count == 3, "Screen select has 3 tabs");
                var items = ss.Tabs.Items.OfType<TabItem>().ToList();
                Check(items.Count == 3 && items.All(it => it.Header is Border),
                    "each screen-select tab uses a bordered header (not plain gray text)");
                var first = items[0];
                ScreenSelectPage.PaintTabHeader(first);
                if (first.Header is Border hb && hb.Child is TextBlock tb)
                {
                    Check(hb.BorderBrush is not null && hb.Background is not null,
                        "active/inactive tab header has a visible background and border");
                    Check(IsLight(tb.Foreground) || IsHex(tb.Foreground, "#FFFFFF") || IsHex(tb.Foreground, "#CBD5E1"),
                        "tab header text is a high-contrast light color (got " + HexOf(tb.Foreground) + ")");
                }
                ss.UpdateLayout();
                var bodies = Descendants(ss).OfType<ScrollViewer>()
                    .Where(sv => sv.VerticalScrollBarVisibility == Avalonia.Controls.Primitives.ScrollBarVisibility.Auto
                                 && sv.Content is StackPanel)
                    .ToList();
                Check(bodies.Count >= 1,
                    "PLC Screen Select table lives in an inner Auto ScrollViewer so rows can scroll above Apply (got " + bodies.Count + ")");
                Check(ss is Grid,
                    "the page itself is a Grid (not a ScrollViewer), so it does not steal scrolling from the tab body / Apply dock");
                var bodySv = bodies.OrderByDescending(sv => (sv.Content as StackPanel)?.Children.Count ?? 0).FirstOrDefault();
                if (bodySv is not null)
                {
                    Check(bodySv.Extent.Height > bodySv.Viewport.Height && bodySv.Viewport.Height > 0,
                        "PLC Screen Select rows overflow the tab body so later rows can scroll above Apply (extent " +
                        bodySv.Extent.Height.ToString("0") + ", viewport " + bodySv.Viewport.Height.ToString("0") + ")");
                }
                var applyBtn = Descendants(ss).OfType<Button>().FirstOrDefault(b => b.Content as string == "Apply");
                var applyAt = applyBtn?.TranslatePoint(new Point(0, 0), ss);
                Check(applyBtn is not null && applyBtn.IsVisible && applyBtn.Bounds.Height > 0 && applyAt is { } ap && ap.Y > 0,
                    "Apply stays visible, docked below the scrolling tab body");
            }

            // Contrast: a sample of Designer chrome text vs its background
            foreach (var tb in Descendants(dw).OfType<TextBlock>().Take(40))
            {
                if (string.IsNullOrWhiteSpace(tb.Text)) continue;
                if (tb.Foreground is not ISolidColorBrush fg) continue;
                // Skip HMI-looking samples if any leaked; chrome should not be near-black on near-black.
                if (Luma(fg.Color) < 0.25 && NearBg(tb) is { } bg && Luma(bg) < 0.25)
                    Check(false, "dark-on-dark chrome text \"" + tb.Text + "\" fg=" + HexOf(fg) + " bg=#" + NearBg(tb)?.ToString());
            }

            Directory.CreateDirectory(dir);
            File.WriteAllLines(Path.Combine(dir, "render-v03128.log"), log);
            dw.Close();
        }
        catch (Exception ex)
        {
            Check(false, "render-v03128 threw: " + ex);
            File.WriteAllLines(Path.Combine(dir, "render-v03128.log"), log.Append("EX " + ex));
        }
        finally
        {
            try { Directory.Delete(root, true); } catch { }
            life.Shutdown(fails == 0 ? 0 : 1);
        }
    }

    static IEnumerable<Control> Descendants(Control root)
    {
        var stack = new Stack<Control>();
        stack.Push(root);
        while (stack.Count > 0)
        {
            var c = stack.Pop();
            yield return c;
            foreach (var ch in c.GetVisualChildren().OfType<Control>())
                stack.Push(ch);
            foreach (var ch in c.GetLogicalChildren().OfType<Control>())
                if (!stack.Contains(ch)) stack.Push(ch);
        }
    }

    static IEnumerable<TreeViewItem> FlattenTree(TreeView tree)
    {
        IEnumerable<TreeViewItem> Walk(System.Collections.IEnumerable items)
        {
            foreach (var it in items)
            {
                if (it is not TreeViewItem tvi) continue;
                yield return tvi;
                foreach (var k in Walk(tvi.Items)) yield return k;
            }
        }
        return Walk(tree.Items);
    }

    static bool IsHex(IBrush? b, string hex)
    {
        if (b is not ISolidColorBrush s) return false;
        return string.Equals(HexOf(s), hex, StringComparison.OrdinalIgnoreCase);
    }

    static string HexOf(IBrush? b)
    {
        if (b is not ISolidColorBrush s) return b?.ToString() ?? "null";
        var c = s.Color;
        return $"#{c.R:X2}{c.G:X2}{c.B:X2}";
    }

    static bool IsDark(IBrush? b) => b is ISolidColorBrush s && Luma(s.Color) < 0.45;
    static bool IsLight(IBrush? b) => b is ISolidColorBrush s && Luma(s.Color) > 0.55;
    static double Luma(Color c) => (0.2126 * c.R + 0.7152 * c.G + 0.0722 * c.B) / 255.0;

    static Color? NearBg(Control c)
    {
        Avalonia.Visual? v = c;
        while (v is not null)
        {
            if (v is Panel p && p.Background is ISolidColorBrush s) return s.Color;
            if (v is Border b && b.Background is ISolidColorBrush sb) return sb.Color;
            if (v is Window w && w.Background is ISolidColorBrush sw) return sw.Color;
            if (v is TemplatedControl tc && tc.Background is ISolidColorBrush st) return st.Color;
            v = v.GetVisualParent();
        }
        return null;
    }
}
