using System.Text.Json.Nodes;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.LogicalTree;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Studio500.View.Comms;

namespace Studio500.View;

/// <summary>--render-test-missing DIR (0.3.10, #19). Opens the real run-time window on a copy of the project with a test
/// screen: numerics on N7:4 (present), N7:5 and N7:21 (marked NotInPlc with the test hook), one with digits 6, and an
/// indicator on B3:0/2. The poller is never started (no socket). Checks the red NOT IN PLC outline, the #### text, the
/// TAGS NOT IN PLC (n) item in the title strip, its list popup (name, description, where used), FailedDataItems, and that
/// the item hides while comms are down. PNGs and render-missing.log.</summary>
static class RenderMissing
{
    public static async Task Run(string projectFolder, string dir, IClassicDesktopStyleApplicationLifetime life)
    {
        int fails = 0;
        var log = new List<string>();
        void Check(bool ok, string what) { var l = (ok ? "PASS " : "FAIL ") + what; log.Add(l); Console.WriteLine(l); if (!ok) fails++; }
        async Task Settle(int ms = 150) { await Task.Delay(ms); Dispatcher.UIThread.RunJobs(); }
        Directory.CreateDirectory(dir);
        var tmp = Path.Combine(Path.GetTempPath(), "studio500-view-render-mis-" + Guid.NewGuid().ToString("N")[..8]);
        try
        {
            var src = StationProject.Open(projectFolder).Folder;
            foreach (var f in Directory.GetFiles(src, "*", SearchOption.AllDirectories))
            {
                var dest = Path.Combine(tmp, Path.GetRelativePath(src, f));
                Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                File.Copy(f, dest);
            }
            // Test-only rows on the copy for the two words the test screen uses (not in the sample tags.json).
            var tags = JsonNode.Parse(File.ReadAllText(Path.Combine(tmp, "tags.json")))!.AsArray();
            tags.Add(new JsonObject { ["address"] = "N7:4", ["name"] = "TEST_PRESENT", ["type"] = "INT16", ["writable"] = false, ["source"] = "render-test-missing only" });
            tags.Add(new JsonObject { ["address"] = "N7:5", ["name"] = "TEST_MISSING", ["description"] = "word the test PLC does not have", ["type"] = "INT16", ["writable"] = false, ["source"] = "render-test-missing only" });
            File.WriteAllText(Path.Combine(tmp, "tags.json"), tags.ToJsonString());
            JsonObject Num(string id, double y, string tag, string label, int? digits = null)
            {
                var o = new JsonObject { ["id"] = id, ["type"] = "numeric", ["x"] = 40, ["y"] = y, ["w"] = 420, ["h"] = 60, ["tag"] = tag, ["label"] = label };
                if (digits is int d) o["digits"] = d;
                return o;
            }
            var screen = new JsonObject
            {
                ["id"] = "mistest", ["title"] = "NOT IN PLC TEST", ["number"] = 7,
                ["objects"] = new JsonArray(
                    Num("numGood", 30, "N7:4", "Present word"),
                    Num("numMiss", 110, "N7:5", "Missing word"),
                    Num("numMiss6", 190, "N7:21", "Missing word, 6 digits", 6),
                    new JsonObject { ["id"] = "indGood", ["type"] = "indicator", ["x"] = 520, ["y"] = 30, ["w"] = 300, ["h"] = 60, ["tag"] = "B3:0/2", ["label"] = "RUN VERIFICATION" }),
            };
            File.WriteAllText(Path.Combine(tmp, "screens", "zz-mistest.json"), screen.ToJsonString());
            var project = StationProject.Open(tmp);
            var verrs = project.Validate();
            Check(verrs.Count == 0, "the test project validates (0 errors): " + string.Join(" | ", verrs));

            var rt = new Runtime(project, null);
            rt.TestWire = (a, v) => "no writes in this test";
            rt.Poller.SeedForTest(new Dictionary<string, object> { ["N7:10"] = (short)0, ["N7:4"] = (short)1234, ["B3:0/2"] = true }, Quality.Good);
            var w = new MainWindow(rt, testRun: false, startPoller: false);
            life.MainWindow = w;
            w.Show();
            await Settle(600);
            Check(w.MissingItem is null, "nothing missing: no TAGS NOT IN PLC item in the title strip");
            w.Navigate("mistest");
            await Settle(300);
            List<string> Texts() => w.GetLogicalDescendants().OfType<TextBlock>().Select(t => t.Text ?? "").ToList();
            bool Prop(string id) => w.Renderer!.Props.TryGetValue(id, out var d) && d.TryGetValue("NotInPlc", out var v) && v is true;
            List<Border> Outlines() => w.GetLogicalDescendants().OfType<Border>().Where(b => b.IsVisible && b.Child is Border { Child: TextBlock { Text: "NOT IN PLC" } }).ToList();
            void Shot(string name)
            {
                var bmp = new RenderTargetBitmap(new PixelSize(MainWindow.W, MainWindow.H), new Vector(96, 96));
                bmp.Render((Control)w.Content!);
                bmp.Save(Path.Combine(dir, name + ".png"));
            }
            Check(Outlines().Count == 0 && !Prop("numGood") && !Prop("numMiss"), "before: no outline on any object (screens draw as before)");
            Check(Texts().Count(t => t == "####") == 1 && Texts().Count(t => t == "######") == 1, "no data yet: #### (default 4 digits) and ###### (digits 6)");
            Shot("01-before");

            rt.Poller.SeedMissingForTest(["N7:5", "N7:21"]);
            w.Refresh();
            await Settle(1300);
            Check(Prop("numMiss") && Prop("numMiss6") && !Prop("numGood") && !Prop("indGood"), "NotInPlc set on numMiss and numMiss6 only");
            var ol = Outlines();
            Check(ol.Count == 2, "two red NOT IN PLC outlines: " + ol.Count);
            Check(ol.Any(b => ToolTip.GetTip(b) as string == "Not in the PLC program: N7:5"), "the outline tooltip names the address (N7:5)");
            Check(Texts().Any(t => t.StartsWith("1234")) && Texts().Count(t => t == "####") == 1 && Texts().Count(t => t == "######") == 1, "the present word still shows 1234; the missing ones show ####/######, no value");
            Check(w.MissingItem == "TAGS NOT IN PLC (2)", "title strip: " + (w.MissingItem ?? "(none)"));
            Check(rt.Sys.TryGet("Controller[0].FailedDataItems", out var fdi) && Convert.ToInt64(fdi) == 2, "Controller[0].FailedDataItems = 2 (" + fdi + ")");
            Shot("02-not-in-plc");

            var list = Popups.NotInPlc(rt, w);
            await Settle(200);
            var lt = list.GetLogicalDescendants().OfType<TextBlock>().Select(t => t.Text ?? "").ToList();
            Check(w.PopupOpen && list.Children.Count == 2, "the list popup shows 2 rows");
            Check(lt.Any(t => t.StartsWith("N7:5") && t.Contains("TEST_MISSING")) && lt.Any(t => t == "word the test PLC does not have") && lt.Any(t => t.StartsWith("N7:21")), "rows N7:21 and N7:5 TEST_MISSING with its description");
            Check(lt.Any(t => t.StartsWith("used by:") && t.Contains("mistest") && t.Contains("numMiss")), "used by names the screen and object: " + string.Join(" / ", lt.Where(t => t.StartsWith("used by"))));
            Check(Texts().Any(t => t.Contains("2 addresses in this project are not in the PLC program")), "the header counts them");
            Shot("03-list");
            w.ClosePopup();

            rt.Poller.SeedForTest(new Dictionary<string, object>(), Quality.Bad);
            w.Refresh();
            await Settle(1300);
            Check(w.MissingItem is null, "comms down: the item hides (NO COMMS covers it)");
            Check(rt.Sys.TryGet("Controller[0].FailedDataItems", out var fdi2) && Convert.ToInt64(fdi2) == rt.Poller.ActiveItems && rt.Poller.ActiveItems > 2, $"comms down: FailedDataItems = every active item ({fdi2})");
            Shot("04-comms-down");

            rt.Poller.SeedMissingForTest([]);
            rt.Poller.SeedForTest(new Dictionary<string, object> { ["N7:10"] = (short)0, ["N7:4"] = (short)1234, ["N7:5"] = (short)5, ["N7:21"] = (short)40 }, Quality.Good);
            w.Refresh();
            await Settle(1300);
            Check(w.MissingItem is null && Outlines().Count == 0 && Texts().Any(t => t == "5") && Texts().Any(t => t == "40"), "found again (program downloaded): outlines gone, values 5 and 40 shown");
            rt.Dispose();
            w.Close();
        }
        catch (Exception e) { Check(false, "render-test-missing threw: " + e); }
        finally
        {
            try { Directory.Delete(tmp, true); } catch { }
            log.Add(fails == 0 ? "RESULT: PASS" : $"RESULT: FAIL ({fails})");
            Console.WriteLine(log[^1]);
            File.WriteAllLines(Path.Combine(dir, "render-missing.log"), log);
            Environment.ExitCode = fails == 0 ? 0 : 1;
            life.Shutdown(fails == 0 ? 0 : 1);
        }
    }
}
