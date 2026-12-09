using System.Text;
using System.Text.Json.Nodes;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Studio500.View.Comms;

namespace Studio500.View.Editor;

/// <summary>--design --capture-v0416 DIR (View 0.4.16, the offline Help): the Help menu, F1 and the Help buttons open the
/// topic for the page or element in use, every topic renders (one PNG each), search, See also links and Back / Forward work, and
/// the property labels carry the same explanations as the topics. Temp copy of Sample-Station; PNGs and v0416-ui.log; no PLC.</summary>
static class CaptureV0416
{
    public static async Task Run(DesignerWindow w, string dir, IClassicDesktopStyleApplicationLifetime life)
    {
        Directory.CreateDirectory(dir);
        var log = new StringBuilder();
        int fails = 0, n = 1;
        void L(string s) { log.AppendLine(s); Console.WriteLine(s); }
        void Check(bool ok, string what) { L((ok ? "PASS " : "FAIL ") + what); if (!ok) fails++; }
        async Task Settle(int ms = 300) { await Task.Delay(ms); Dispatcher.UIThread.RunJobs(); }
        async Task Shot(Visual c, string name)
        {
            await Settle(350);
            if (c is Control cc) cc.UpdateLayout();
            int bw = Math.Max(16, (int)Math.Ceiling(c.Bounds.Width)), bh = Math.Max(16, (int)Math.Ceiling(c.Bounds.Height));
            var bmp = new RenderTargetBitmap(new PixelSize(bw, bh), new Vector(96, 96));
            bmp.Render(c);
            var path = System.IO.Path.Combine(dir, $"{n++:00}-{name}.png");
            using (var fs = File.Create(path)) bmp.Save(fs);
            L("wrote " + path);
        }
        static IEnumerable<T> All<T>(Control root) => new[] { root }.Concat(root.GetLogicalDescendants().OfType<Control>()).OfType<T>();
        T Named<T>(string name) where T : Control => All<T>(w).First(c => c.Name == name);
        static void Click(Button b) => b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        static void ClickItem(MenuItem m) => m.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        static void CloseHelp() { if (HelpWindow.Open is { } h) h.Close(); }

        var tmp = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "studio500-view-v0416-ui-" + Guid.NewGuid().ToString("N")[..8]);
        try
        {
            w.Width = 1440; w.Height = 900;
            await Settle(1200);
            var sample = Program.FindSample();
            if (sample is null) { Check(false, "Sample-Station sample found"); return; }
            var saved = ProjectWriter.Save(EditableProject.Load(sample), System.IO.Path.Combine(tmp, Program.SampleName), backupPrev: false);
            w.OpenPath(saved.ManifestPath);
            w.Width = 1440; w.Height = 900;
            await Settle(600);
            var p = w.Project!;

            // ---- the library itself
            var problems = HelpLibrary.Problems();
            Check(problems.Count == 0, "Help library self check: no problems" + (problems.Count == 0 ? "" : " (" + string.Join("; ", problems.Take(3)) + ")"));
            Check(new[] { "Getting started", "Tag browser", "Pop-ups", "Security and roles", "Animations" }.All(c => HelpLibrary.InCategory(c).Any()), "the five confirmed topic areas all have topics");
            L($"topics: {HelpLibrary.All.Count}");

            // ---- a screen holding one of every View Designer element and one classic element (temp copy only)
            var screen = p.Screens.First(s => !s.IsPopup).Def;
            var ids = screen.Objects.Select(o => (string?)o["id"] ?? "").ToList();
            var madeIds = new Dictionary<string, string>();
            int x = 20;
            foreach (var d in VdObjects.All)
            {
                var o = VdObjects.Create(d, ids, x, 600);
                screen.Objects.Add(o); ids.Add((string)o["id"]!); madeIds[d.VdType] = (string)o["id"]!;
                x += 120;
            }
            w.ShowPageForTest(("screen", screen.Id)); await Settle(900);
            var classicId = screen.Objects.Select(o => o).First(o => VdObjects.Of(o) is null && (string?)o["type"] is "indicator" or "numeric" or "panel" or "text" or "button" && (string?)o["id"] is not null)["id"]!.ToString();

            // ---- Help menu and the buttons
            var menuContext = Named<MenuItem>("helpMenuContext");
            Check(menuContext.InputGesture?.Key == Key.F1, "Help > Help Topics shows the F1 shortcut");
            foreach (var (id, topic) in new[] { ("gs-overview", "Getting started"), ("tb-overview", "Tag browser"), ("pu-overview", "Pop-ups"), ("sec-roles", "Security and roles"), ("an-overview", "Animations"), ("el-Button", "Graphic elements") })
            {
                CloseHelp(); await Settle(200);
                ClickItem(Named<MenuItem>("helpMenu_" + id)); await Settle(500);
                Check(HelpWindow.Open?.CurrentTopicId == id, $"Help > {topic} opens topic {id}");
            }
            Check(All<MenuItem>(w).Any(m => m.Header as string == "About Designer..."), "Help > About Designer... is kept");
            CloseHelp(); await Settle(200);
            var first = w.OpenHelp("gs-overview"); await Settle(500);
            var again = w.OpenHelp("sec-write"); await Settle(300);
            Check(ReferenceEquals(first, again) && again.CurrentTopicId == "sec-write", "asking for Help again reuses the one Help window");
            await Shot(again, "help-window-sec-write");
            CloseHelp(); await Settle(200);

            // ---- contextual help: F1 and both Help buttons
            Check(w.KeyBindings.Any(k => k.Gesture.Key == Key.F1 && k.Command is not null), "F1 is a key binding of the Designer window");
            void F1() { var kb = w.KeyBindings.First(k => k.Gesture.Key == Key.F1); kb.Command!.Execute(kb.CommandParameter); }
            string Current() => HelpWindow.Open?.CurrentTopicId ?? "(none)";
            async Task Context(string what, string expect)
            {
                CloseHelp(); await Settle(150);
                F1(); await Settle(450);
                Check(Current() == expect, $"F1 on {what} opens {expect} (got {Current()})");
            }
            await Context("an empty screen canvas", "gs-screens");
            foreach (var d in VdObjects.All)
            {
                w.Canvas.Select(madeIds[d.VdType]); await Settle(350);
                await Context(d.VdType + " selected", "el-" + d.VdType);
            }
            w.Canvas.Select(classicId); await Settle(350);
            await Context("a classic element selected", "el-classic");
            w.Canvas.Select(madeIds["Button"]); await Settle(350);
            CloseHelp(); await Settle(150);
            Click(Named<Button>("propsHelp")); await Settle(450);
            Check(Current() == "el-Button", "the Help button above the Properties pane opens the topic for the selected element (got " + Current() + ")");
            CloseHelp(); await Settle(150);
            Click(Named<Button>("toolbarHelp")); await Settle(450);
            Check(Current() == "el-Button", "the toolbar Help button opens the same topic (got " + Current() + ")");
            await Shot(w, "designer-help-buttons");
            CloseHelp(); await Settle(150);

            foreach (var (page, expect, show) in new (string, string, Action)[]
            {
                ("PLC addresses", "tb-overview", () => w.ShowPageForTest("tags")),
                ("Tag Database", "tb-tagdb", () => w.ShowTagDatabase()),
                ("Write whitelist", "sec-never", () => w.ShowPageForTest("whitelist")),
                ("Users", "sec-users", () => w.ShowPageForTest("users")),
                ("Project Events", "gs-events", () => w.ShowProjectEvents()),
                ("Screen select", "gs-screens", () => w.ShowScreenSelect()),
                ("Station", "gs-station", () => w.ShowPageForTest("station")),
                ("Alarms", "gs-overview", () => w.ShowPageForTest("alarms")),
                ("Help text editor", "gs-screens", () => w.ShowPageForTest("help")),
                ("pin popup", "pu-pin", () => w.ShowPageForTest(("popup", "pin"))),
                ("confirm popup", "pu-confirm", () => w.ShowPageForTest(("popup", "confirm"))),
            })
            {
                show(); await Settle(600);
                await Context("the " + page + " page", expect);
            }
            CloseHelp(); await Settle(150);

            // ---- the property labels explain themselves
            w.ShowPageForTest(("screen", screen.Id)); await Settle(700);
            w.Canvas.Select(madeIds["Button"]); await Settle(500);
            var tips = new List<string>();
            foreach (var g in All<Grid>(w).Where(g => g.Tag is string t && t.StartsWith("vdProp:")))
                if (g.Children.OfType<TextBlock>().FirstOrDefault() is { } lab) tips.Add(ToolTip.GetTip(lab) as string ?? "");
            Check(tips.Count >= 15 && tips.All(t => t.Length > 10), $"every property label of a Button carries an explanation ({tips.Count} labels, shortest tip {(tips.Count == 0 ? 0 : tips.Min(t => t.Length))} characters)");
            var fillTip = All<Grid>(w).Where(g => g.Tag as string == "vdProp:FillColor").Select(g => ToolTip.GetTip(g.Children.OfType<TextBlock>().First()) as string).FirstOrDefault();
            Check(fillTip is not null && fillTip == HelpProperties.Tip(VdObjects.Find("Button")!, VdObjects.FindProp(VdObjects.Find("Button")!, "fillColor")!), "a property tooltip is the same sentence the Help topic shows");
            await Shot(w, "designer-property-tooltips");

            // ---- every topic renders
            int shown = 0, missingTitle = 0;
            foreach (var t in HelpLibrary.All)
            {
                var hw = w.OpenHelp(t.Id); await Settle(160);
                var text = hw.RenderedText();
                if (hw.CurrentTopicId == t.Id && text.Contains(t.Title)) shown++; else missingTitle++;
                if (t.Id is "gs-overview" or "tb-overview" or "pu-pin" or "sec-never" or "an-overview" or "el-Button" or "about")
                    await Shot(hw, "help-window-" + t.Id);
                else await Task.CompletedTask;
            }
            Check(shown == HelpLibrary.All.Count && missingTitle == 0, $"all {HelpLibrary.All.Count} topics render with their title ({shown} shown)");
            // full-length picture of each topic (the whole topic, not only the part that fits the window)
            foreach (var t in HelpLibrary.All)
            {
                var hw = w.OpenHelp(t.Id); await Settle(200);
                await Shot(hw.TopicVisual, "topic-" + t.Id);
            }

            // ---- text that matters to the plant
            var hwn = w.OpenHelp("sec-never"); await Settle(300);
            var nt = hwn.RenderedText();
            Check(nt.Contains("empty list") && !nt.Contains("B3:0/5"), "the never-write topic says a new project starts with an empty list and names no plant address");

            // ---- search, See also and Back / Forward
            hwn.SetSearch("float"); await Settle(300);
            Check(hwn.ListedIds.Contains("sec-float"), "search 'float' lists the F Float topic");
            hwn.SetSearch("zzzzqq"); await Settle(300);
            Check(hwn.ListedIds.Count == 0, "search for nonsense lists nothing");
            hwn.SetSearch("keypad pin"); await Settle(300);
            Check(hwn.ListedIds.Contains("pu-pin"), "a two word search needs every word and finds the PIN popup");
            await Shot(hwn, "help-window-search");
            hwn.SetSearch(""); await Settle(300);
            hwn.Navigate("sec-write"); await Settle(300);
            hwn.ClickSeeAlso("sec-never"); await Settle(300);
            Check(hwn.CurrentTopicId == "sec-never", "a See also link opens its topic");
            hwn.GoBack(); await Settle(300);
            Check(hwn.CurrentTopicId == "sec-write", "Back returns to the earlier topic");
            hwn.GoForward(); await Settle(300);
            Check(hwn.CurrentTopicId == "sec-never", "Forward goes on again");

            // ---- offline
            Check(HelpLibrary.All.All(t => !t.PlainText().Contains("http", StringComparison.OrdinalIgnoreCase)), "no topic contains a web address (Help needs no network)");
            CloseHelp(); await Settle(200);
            Check(HelpWindow.Open is null, "the Help window closes");
        }
        catch (Exception e) { Check(false, "capture-v0416 threw: " + e); }
        finally
        {
            try { CloseHelp(); } catch { }
            try { Directory.Delete(tmp, true); } catch { }
            L(fails == 0 ? "RESULT: PASS" : $"RESULT: FAIL ({fails})");
            File.WriteAllText(System.IO.Path.Combine(dir, "v0416-ui.log"), log.ToString());
            Environment.ExitCode = fails == 0 ? 0 : 1;
            life.Shutdown(fails == 0 ? 0 : 1);
        }
    }
}
