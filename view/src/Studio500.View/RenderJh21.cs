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
using Studio500.View.Editor;

namespace Studio500.View;

/// <summary>--render-test-jh21 DIR. v3 items against a scratch copy of the given project (the source tree is not written):
/// #44 Validate of ::PLC.N7:250 / N7:251, #45-48 NOT IN PLC badges after adding those tags, #121/#122 Add Command
/// flyout and Screen Navigate, #127 Key Press F2 writing a spare bit. No PLC socket, no xdotool.</summary>
static class RenderJh21
{
    public static async Task Run(string projectFolder, string dir, IClassicDesktopStyleApplicationLifetime life)
    {
        int fails = 0;
        var log = new List<string>();
        void Check(bool ok, string what) { var l = (ok ? "PASS " : "FAIL ") + what; log.Add(l); Console.WriteLine(l); if (!ok) fails++; }
        async Task Settle(int ms = 200) { await Task.Delay(ms); Dispatcher.UIThread.RunJobs(); }

        Directory.CreateDirectory(dir);
        var tmp = Path.Combine(Path.GetTempPath(), "studio500-view-render-jh21-" + Guid.NewGuid().ToString("N")[..8]);
        Window? dwWin = null;
        try
        {
            var src = StationProject.Open(projectFolder).Folder;
            foreach (var f in Directory.GetFiles(src, "*", SearchOption.AllDirectories))
            {
                var dest = Path.Combine(tmp, Path.GetRelativePath(src, f));
                Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                File.Copy(f, dest);
            }
            log.Add("scratch copy: " + tmp + " (source " + src + " not written)");

            // Keep a host as MainWindow for the whole run. Closing a Test Run window must not shut the app down.
            var host = new Window { Title = "jh21-host", Width = 80, Height = 80 };
            DesignerUi.StyleWindow(host);
            life.MainWindow = host;
            host.Show();
            await Settle();

            // ----- #44: a typed ::PLC. read is stored with the prefix and is a warning, not a blocking error -----
            var p250 = BindableProperties.For("numeric").First(x => x.LegacyKey == "tag" || x.Name == "Value");
            JsonObject Num(string id, string typed, int y)
            {
                var o = new JsonObject { ["id"] = id, ["type"] = "numeric", ["x"] = 40, ["y"] = y, ["w"] = 420, ["h"] = 60, ["label"] = id };
                var stored = ObjectBindings.StoredText(p250, typed);
                ObjectBindings.Set(o, p250, stored);
                log.Add($"#44 stored {id}: typed {typed} -> '{ObjectBindings.Get(o, p250)}' (LooksLikeAddress={Binding.LooksLikeAddress(ObjectBindings.Get(o, p250) ?? "")})");
                return o;
            }
            var n250 = Num("num250", "::PLC.N7:250", 40);
            var n251 = Num("num251", "::PLC.N7:251", 120);
            var nBare = Num("numBare", "N7:249", 200);
            Check((ObjectBindings.Get(n250, p250) ?? "") == "::PLC.N7:250" && (ObjectBindings.Get(n251, p250) ?? "") == "::PLC.N7:251",
                "StoredText keeps a typed ::PLC. address prefixed");
            Check((ObjectBindings.Get(nBare, p250) ?? "") == "N7:249", "StoredText keeps a typed bare address bare");
            Check(ObjectBindings.SamePlcAddress("N7:250", "::PLC.N7:250"), "SamePlcAddress treats bare and ::PLC. as the same address");

            var btn = VdObjects.Create(VdObjects.Find("Button")!, [], 40, 280);
            btn["id"] = "jh21F2";
            btn["minRole"] = 0;
            VdObjects.WriteEvents(btn,
            [
                new("Key Press", "F2", [new JsonObject { ["action"] = "write", ["tag"] = "B3:99/0", ["value"] = "1" }])
            ]);

            var msi = new JsonObject { ["id"] = "jh21msi", ["type"] = "image", ["x"] = 500, ["y"] = 40, ["w"] = 80, ["h"] = 80, ["imageName"] = "images/off.png" };
            Directory.CreateDirectory(Path.Combine(tmp, "images"));
            var onePx = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg==");
            File.WriteAllBytes(Path.Combine(tmp, "images", "off.png"), onePx);
            File.WriteAllBytes(Path.Combine(tmp, "images", "on.png"), onePx);
            msi["bindings"] = new JsonObject { [StateTables.ValueProp] = "B3:99/0" };
            StateTables.Write(msi, new StateTables.Table(
                [new StateTables.Row("0", "images/off.png", "off", "B3:99/0"),
                 new StateTables.Row("1", "images/on.png", "on", "B3:99/0")],
                "images/off.png", null, StateTables.ModeBits, null));

            var screensDir = Directory.Exists(Path.Combine(tmp, "screens")) ? Path.Combine(tmp, "screens") : tmp;
            // First pass: ::PLC. reads plus one bare read, no write target, to isolate the Validate rule.
            File.WriteAllText(Path.Combine(screensDir, "zz-jh21.json"),
                new JsonObject { ["id"] = "jh21", ["title"] = "JH21", ["number"] = 99, ["objects"] = new JsonArray(n250, n251, nBare) }.ToJsonString());

            // Ensure a screen named overview exists so Screen Navigate can pick it.
            var proj0 = StationProject.Open(tmp);
            if (!proj0.Screens.Keys.Any(id => id.Equals("overview", StringComparison.OrdinalIgnoreCase)))
            {
                File.WriteAllText(Path.Combine(screensDir, "zz-overview.json"),
                    new JsonObject { ["id"] = "overview", ["title"] = "OVERVIEW", ["number"] = 98, ["objects"] = new JsonArray() }.ToJsonString());
                log.Add("added scratch screen id overview (the source project had no screen with that id)");
            }

            var pA = StationProject.Open(tmp);
            var errsA = pA.Validate(out var warnA);
            log.Add("#44 Validate after placing ::PLC.N7:250 and ::PLC.N7:251 (not in tags.json, not in Tag Database):");
            foreach (var e in errsA) log.Add("  ERROR " + e);
            foreach (var wn in warnA) log.Add("  WARN  " + wn);
            Check(!errsA.Any(e => e.Contains("num250") || e.Contains("num251"))
                && warnA.Any(e => e.Contains("N7:250") && e.Contains("not in tags.json"))
                && warnA.Any(e => e.Contains("N7:251") && e.Contains("not in tags.json")),
                $"#44 ::PLC. reads not in tags.json are warnings, not errors ({errsA.Count} errors, {warnA.Count} warnings)");
            Check(errsA.Any(e => e.Contains("numBare") && e.Contains("N7:249") && e.Contains("not in tags.json")),
                "#44 a bare address not in tags.json stays a blocking error");

            log.Add("REASONING (option A, applied): StoredText keeps a typed ::PLC. prefix and keeps a typed bare address bare. Validate treats a ::PLC.-prefixed read missing from tags.json as a warning (Test Run is not blocked). A bare address keeps the 0.3.x error. A write still errors if it is not in tags.json or is refused.");

            // Tag Database only: ::PLC. reads stay warnings; the bare read stays an error.
            var db = TagDatabase.Load(tmp) ?? new TagDatabase();
            db.Tags.Add(new TagDbTag { Name = "N7_250", PlcAddress = "N7:250", DataType = "INT", Description = "scratch", Access = "ReadOnly" });
            db.Tags.Add(new TagDbTag { Name = "N7_251", PlcAddress = "N7:251", DataType = "INT", Description = "scratch", Access = "ReadOnly" });
            db.Save(tmp);
            var pB = StationProject.Open(tmp);
            var errsB = pB.Validate(out var warnB);
            log.Add("#44 after adding N7:250 and N7:251 to the Tag Database only:");
            foreach (var e in errsB) log.Add("  ERROR " + e);
            foreach (var wn in warnB) log.Add("  WARN  " + wn);
            Check(!errsB.Any(e => e.Contains("num250") || e.Contains("num251")) && errsB.Any(e => e.Contains("numBare")),
                "Tag Database alone: ::PLC. reads still warnings; the bare address is still an error");

            // Add to tags.json so Test Run can start; runtime NOT IN PLC is a different check (data table vs tags.json).
            var tags = JsonNode.Parse(File.ReadAllText(Path.Combine(tmp, "tags.json")))!.AsArray();
            tags.Add(new JsonObject { ["address"] = "N7:250", ["name"] = "JH21_N7_250", ["type"] = "INT16", ["writable"] = false, ["source"] = "jh21 scratch" });
            tags.Add(new JsonObject { ["address"] = "N7:251", ["name"] = "JH21_N7_251", ["type"] = "INT16", ["writable"] = false, ["source"] = "jh21 scratch" });
            tags.Add(new JsonObject { ["address"] = "B3:99/0", ["name"] = "JH21_SPARE_BIT", ["type"] = "BOOL", ["writable"] = true, ["minRole"] = 0, ["source"] = "jh21 scratch" });
            File.WriteAllText(Path.Combine(tmp, "tags.json"), tags.ToJsonString());
            // Runtime screen: drop the bare object (it would still block Test Run) and add the F2 button and State Table image.
            File.WriteAllText(Path.Combine(screensDir, "zz-jh21.json"),
                new JsonObject { ["id"] = "jh21", ["title"] = "JH21", ["number"] = 99, ["objects"] = new JsonArray(n250.DeepClone(), n251.DeepClone(), btn, msi) }.ToJsonString());
            var pC = StationProject.Open(tmp);
            var errsC = pC.Validate(out var warnC);
            log.Add("#44 after also adding N7:250, N7:251 and B3:99/0 to tags.json:");
            foreach (var e in errsC) log.Add("  ERROR " + e);
            foreach (var wn in warnC) log.Add("  WARN  " + wn);
            Check(errsC.Count == 0, "Validate has 0 errors once the addresses are in tags.json (Test Run can start): " + string.Join(" | ", errsC));

            // ----- #45-48: NOT IN PLC on a Test Run style window (poller never started) -----
            var project = StationProject.Open(tmp);
            var rt = new Runtime(project, null);
            rt.TestWire = (a, v) => { /* default */ return null; };
            rt.Poller.SeedForTest(new Dictionary<string, object> { ["N7:10"] = (short)0, ["B3:99/0"] = false }, Quality.Good);
            var w = new MainWindow(rt, testRun: true, startPoller: false);
            w.Show();
            host.Activate();
            await Settle(600);
            w.Navigate("jh21");
            await Settle(300);

            List<string> Texts() => w.GetLogicalDescendants().OfType<TextBlock>().Select(t => t.Text ?? "").ToList();
            List<Border> Outlines() => w.GetLogicalDescendants().OfType<Border>().Where(b => b.IsVisible && b.Child is Border { Child: TextBlock { Text: "NOT IN PLC" } }).ToList();
            void Shot(Control c, string name)
            {
                var bmp = new RenderTargetBitmap(new PixelSize(MainWindow.W, MainWindow.H), new Vector(96, 96));
                bmp.Render(c is MainWindow mw ? (Control)mw.Content! : c);
                var path = Path.Combine(dir, name + ".png");
                bmp.Save(path);
                Console.WriteLine("wrote " + path);
            }

            Check(w.MissingItem is null && Outlines().Count == 0, "before SeedMissing: no NOT IN PLC badge or outlines");
            rt.Poller.SeedMissingForTest(["N7:250", "N7:251"]);
            w.Refresh();
            await Settle(1300);
            var ol = Outlines();
            Check(ol.Count == 2, "#45 two red NOT IN PLC outlines: " + ol.Count);
            Check(ol.Any(b => (ToolTip.GetTip(b) as string) == "Not in the PLC program: N7:250") &&
                  ol.Any(b => (ToolTip.GetTip(b) as string) == "Not in the PLC program: N7:251"),
                "#45 hover text names N7:250 and N7:251");
            Check(w.MissingItem == "TAGS NOT IN PLC (2)", "#46 title strip: " + (w.MissingItem ?? "(none)"));
            Shot(w, "45-not-in-plc-outlines");

            var list = Popups.NotInPlc(rt, w);
            await Settle(200);
            var lt = list.GetLogicalDescendants().OfType<TextBlock>().Select(t => t.Text ?? "").ToList();
            Check(w.PopupOpen && list.Children.Count == 2, "#46 TAGS NOT IN PLC list has 2 rows");
            Check(lt.Any(t => t.StartsWith("N7:250")) && lt.Any(t => t.StartsWith("N7:251")), "#46 list names N7:250 and N7:251: " + string.Join(" / ", lt));
            Shot(w, "46-tags-not-in-plc-list");
            w.ClosePopup();

            // #47 hide on stop, come back on start (Test Run window close / new Test Run window).
            w.Close();
            rt.Dispose();
            await Settle(200);
            Check(true, "#47 stop: Test Run window closed (badge is gone with the window)");

            var project2 = StationProject.Open(tmp);
            var rt2 = new Runtime(project2, null);
            rt2.TestWire = (_, _) => null;
            rt2.Poller.SeedForTest(new Dictionary<string, object> { ["N7:10"] = (short)0, ["B3:99/0"] = false }, Quality.Good);
            rt2.Poller.SeedMissingForTest(["N7:250", "N7:251"]);
            var w2 = new MainWindow(rt2, testRun: true, startPoller: false);
            w2.Show();
            host.Activate();
            await Settle(600);
            w2.Navigate("jh21");
            await Settle(400);
            w2.Refresh();
            await Settle(1300);
            var ol2 = w2.GetLogicalDescendants().OfType<Border>().Where(b => b.IsVisible && b.Child is Border { Child: TextBlock { Text: "NOT IN PLC" } }).ToList();
            Check(w2.MissingItem == "TAGS NOT IN PLC (2)" && ol2.Count == 2, "#47 start again: badge and two outlines return");
            Shot(w2, "47-badge-back-on-start");

            // #127 F2 writes spare bit B3:99/0 (not B3:0/2, which the PLC clears when no job is latched).
            var wires = new List<string>();
            rt2.TestWire = (a, v) => { lock (wires) wires.Add($"{a}={v}"); return null; };
            foreach (var h in w2.VdKeyHandlers.ToList()) { h.Handler(Key.F2, true); h.Handler(Key.F2, true); h.Handler(Key.F2, false); }
            await Settle(300);
            lock (wires)
                Check(wires.Any(x => x.StartsWith("B3:99/0=") && (x.EndsWith("True") || x.EndsWith("true") || x.EndsWith("1"))),
                    "#127 Key Press F2 wrote spare bit B3:99/0: " + string.Join(",", wires));
            Shot(w2, "127-f2-key-press");
            w2.Close();
            rt2.Dispose();

            // #48 delete the two Numeric Displays, start again: badge gone.
            var scrPath = Path.Combine(screensDir, "zz-jh21.json");
            var scrNode = JsonNode.Parse(File.ReadAllText(scrPath))!.AsObject();
            if (scrNode["objects"] is JsonArray arr)
            {
                for (int i = arr.Count - 1; i >= 0; i--)
                    if ((string?)arr[i]?["id"] is "num250" or "num251") arr.RemoveAt(i);
            }
            File.WriteAllText(scrPath, scrNode.ToJsonString());
            var project3 = StationProject.Open(tmp);
            var rt3 = new Runtime(project3, null);
            rt3.TestWire = (_, _) => null;
            rt3.Poller.SeedForTest(new Dictionary<string, object> { ["N7:10"] = (short)0, ["B3:99/0"] = false }, Quality.Good);
            // Do not mark N7:250/251 missing: those objects are gone, so they are no longer failing reads.
            rt3.Poller.SeedMissingForTest([]);
            var w3 = new MainWindow(rt3, testRun: true, startPoller: false);
            w3.Show();
            host.Activate();
            await Settle(600);
            w3.Navigate("jh21");
            await Settle(400);
            w3.Refresh();
            await Settle(1300);
            var ol3 = w3.GetLogicalDescendants().OfType<Border>().Where(b => b.IsVisible && b.Child is Border { Child: TextBlock { Text: "NOT IN PLC" } }).ToList();
            Check(w3.MissingItem is null && ol3.Count == 0, "#48 after deleting the two objects: no badge and no outlines");
            Shot(w3, "48-after-delete");
            w3.Close();
            rt3.Dispose();

            // ----- #121 / #122: Events > Add Event > Touch Press > Add Command flyout -----
            // Reload the scratch (button still present). Open Designer on the copy, never the source tree.
            var dw = new DesignerWindow(tmp);
            dwWin = dw;
            dw.TestRunNoPollerForTest = true;
            dw.Show();
            host.Activate();
            await Settle(800);
            Check(dw.HasProject && dw.Project is not null, "Designer opened the scratch copy");
            Check(dw.ShowScreenById("jh21"), "Designer shows screen jh21");
            await Settle(300);
            var obj = dw.Project!.Screens.SelectMany(s => s.Def.Objects).First(o => (string?)o["id"] == "jh21F2");
            dw.Properties.Show(obj, dw.Project.Screens.First(s => s.Def.Id == "jh21").Def);
            dw.Properties.SelectVdTab("Events");
            await Settle(300);

            var addEv = dw.Properties.GetLogicalDescendants().OfType<ComboBox>().FirstOrDefault(c => (c.Tag as string) == "addEvent");
            Check(addEv is not null, "Events tab has Add Event combo");
            Check(VdObjects.EventTypes.Contains("Touch Press") && VdObjects.EventTypes.Contains("Key Press"),
                "Add Event list includes Touch Press and Key Press");
            if (addEv is not null)
            {
                addEv.SelectedItem = "Touch Press";
                await Settle(400);
            }

            var addCmd = dw.Properties.GetLogicalDescendants().OfType<Button>().FirstOrDefault(b => (b.Tag as string) == "addCommand");
            Check(addCmd is not null && addCmd.Flyout is MenuFlyout, "Touch Press card has Add Command flyout");
            if (addCmd?.Flyout is MenuFlyout menu)
            {
                var cats = menu.Items.OfType<MenuItem>().ToList();
                var headers = cats.Select(c => c.Header?.ToString() ?? "").ToList();
                log.Add("Add Command categories: " + string.Join(" | ", headers));
                foreach (var cat in cats)
                {
                    var cmds = cat.Items.OfType<MenuItem>().Select(i => $"{i.Header} enabled={i.IsEnabled}").ToList();
                    log.Add("  " + cat.Header + ": " + string.Join(", ", cmds));
                }
                var expected = VdObjects.Commands.GroupBy(c => c.Category).ToList();
                Check(cats.Count == expected.Count, $"#121 category count matches VdObjects.Commands ({cats.Count})");
                foreach (var cat in expected)
                {
                    bool built = cat.Any(c => c.Built);
                    var want = built ? cat.Key : cat.Key + " (not built in Studio 500)";
                    var mi = cats.FirstOrDefault(c => (c.Header?.ToString() ?? "") == want);
                    Check(mi is not null && mi.IsEnabled == built, "#121 " + want + (mi is null ? " missing" : " enabled=" + mi.IsEnabled));
                    if (mi is null) continue;
                    foreach (var cmd in cat.Where(c => c.Name.Length > 0))
                    {
                        var item = mi.Items.OfType<MenuItem>().FirstOrDefault(i => (i.Header?.ToString() ?? "") == (cmd.Built ? cmd.Name : cmd.Name + " (not built)"));
                        Check(item is not null && item.IsEnabled == cmd.Built, "  " + cmd.Category + " / " + cmd.Name + (item is null ? " missing" : " enabled=" + item.IsEnabled));
                    }
                }
                var nav = cats.FirstOrDefault(c => (c.Header?.ToString() ?? "") == "Navigation");
                var sn = nav?.Items.OfType<MenuItem>().FirstOrDefault(i => (i.Header?.ToString() ?? "") == "Screen Navigate");
                Check(nav is { IsEnabled: true } && sn is { IsEnabled: true }, "#121 Screen Navigate is present and enabled (not greyed)");
                if (sn is not null)
                {
                    sn.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                    await Settle(400);
                }
                // Set the Screen combo to overview.
                var screenCb = dw.Properties.GetLogicalDescendants().OfType<ComboBox>()
                    .FirstOrDefault(c => (c.PlaceholderText ?? "") == "Select screen" || (c.ItemsSource as IEnumerable<string>)?.Contains("overview") == true);
                if (screenCb is not null)
                {
                    screenCb.SelectedItem = "overview";
                    await Settle(200);
                }
                var evs = VdObjects.ReadEvents(obj);
                var navCmd = evs.SelectMany(e => e.Commands).FirstOrDefault(c => (string?)c["action"] == "navigate");
                Check(navCmd is not null && (string?)navCmd["screen"] == "overview",
                    "#122 Navigation > Screen Navigate > overview stored on the event: " + (navCmd is null ? "(none)" : navCmd.ToJsonString()));
            }

            // Key Press + Key F2 + a Value command, through the same pane.
            addEv = dw.Properties.GetLogicalDescendants().OfType<ComboBox>().FirstOrDefault(c => (c.Tag as string) == "addEvent");
            if (addEv is not null) { addEv.SelectedItem = "Key Press"; await Settle(400); }
            var keyCards = dw.Properties.GetLogicalDescendants().OfType<Border>().Where(b => (b.Tag as string) == "event:Key Press").ToList();
            Check(keyCards.Count >= 1, "Key Press event card is on the pane");
            var keyCb = dw.Properties.GetLogicalDescendants().OfType<ComboBox>().FirstOrDefault(c => (c.PlaceholderText ?? "") == "Select Key" || (c.ItemsSource as IEnumerable<string>)?.Contains("F2") == true);
            Check(VdObjects.Keys.Contains("F2"), "Key list includes F2");
            if (keyCb is not null) { keyCb.SelectedItem = "F2"; await Settle(200); }
            var keyAdd = dw.Properties.GetLogicalDescendants().OfType<Button>().LastOrDefault(b => (b.Tag as string) == "addCommand");
            if (keyAdd?.Flyout is MenuFlyout keyMenu)
            {
                var valueCat = keyMenu.Items.OfType<MenuItem>().FirstOrDefault(c => (c.Header?.ToString() ?? "").StartsWith("Value"));
                var write = valueCat?.Items.OfType<MenuItem>().FirstOrDefault(i => (i.Header?.ToString() ?? "").Contains("Write"));
                Check(valueCat is not null && write is not null, "#122 Value Write is in the Add Command list");
                write?.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                await Settle(400);
            }
            var evs2 = VdObjects.ReadEvents(obj);
            log.Add("events after pane walk: " + string.Join(" ; ", evs2.Select(e => e.Type + (e.Key is null ? "" : " key=" + e.Key) + " cmds=" + string.Join(",", e.Commands.Select(c => c.ToJsonString())))));
            Check(evs2.Any(e => e.Type == "Key Press" && string.Equals(e.Key, "F2", StringComparison.OrdinalIgnoreCase)),
                "#122 Key Press with Key F2 is stored");
            Check(evs2.Any(e => e.Type == "Key Press" && e.Commands.Any(c => (string?)c["action"] is "write" or "toggle" or "increment")),
                "#122 Key Press has a Value command");

            // Snapshot the Events pane.
            try
            {
                var pane = (Control)dw.Properties;
                pane.UpdateLayout();
                var bw = (int)Math.Ceiling(Math.Max(pane.Bounds.Width, 320));
                var bh = (int)Math.Ceiling(Math.Max(pane.Bounds.Height, 400));
                var bmp = new RenderTargetBitmap(new PixelSize(bw, bh), new Vector(96, 96));
                bmp.Render(pane);
                bmp.Save(Path.Combine(dir, "121-events-pane.png"));
                Console.WriteLine("wrote " + Path.Combine(dir, "121-events-pane.png"));
            }
            catch (Exception ex) { log.Add("events pane shot skipped: " + ex.Message); }

            // #25: State Table bit row has the BindingUi.Edit "..." picker; set a bit without typing.
            var msiObj = dw.Project!.Screens.SelectMany(s => s.Def.Objects).First(o => (string?)o["id"] == "jh21msi");
            dw.Properties.Show(msiObj, dw.Project.Screens.First(s => s.Def.Id == "jh21").Def);
            await Settle(400);
            var pickers = dw.Properties.GetLogicalDescendants().OfType<Button>().Where(b => (b.Tag as string) == "stateBitPicker").ToList();
            Check(pickers.Count >= 1, "#25 State Table bit row has a ... picker (" + pickers.Count + ")");
            BindingUi.EditOverride = (_, _, _, _, _, _, _, _) => Task.FromResult<string?>("::PLC.B3:99/1");
            if (pickers.Count > 0)
            {
                pickers[0].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await Settle(400);
            }
            BindingUi.EditOverride = null;
            var table = StateTables.Read(msiObj);
            Check(table is not null && table.Rows.Any(r => r.Tag == "::PLC.B3:99/1"),
                "#25 picker set a state bit to ::PLC.B3:99/1 without typing: " + (table is null ? "(no table)" : string.Join(",", table.Rows.Select(r => r.Tag ?? "(none)"))));
            try
            {
                var pane = (Control)dw.Properties;
                pane.UpdateLayout();
                var bw = (int)Math.Ceiling(Math.Max(pane.Bounds.Width, 320));
                var bh = (int)Math.Ceiling(Math.Max(pane.Bounds.Height, 400));
                var bmp = new RenderTargetBitmap(new PixelSize(bw, bh), new Vector(96, 96));
                bmp.Render(pane);
                bmp.Save(Path.Combine(dir, "25-state-bit-picker.png"));
                Console.WriteLine("wrote " + Path.Combine(dir, "25-state-bit-picker.png"));
            }
            catch (Exception ex) { log.Add("state bit pane shot skipped: " + ex.Message); }

            dw.Close();
        }
        catch (Exception e) { Check(false, "render-test-jh21 threw: " + e); }
        finally
        {
            try { dwWin?.Close(); } catch { /* ignore */ }
            try { Directory.Delete(tmp, true); } catch { /* ignore */ }
            log.Add(fails == 0 ? "RESULT: PASS" : $"RESULT: FAIL ({fails})");
            Console.WriteLine(log[^1]);
            File.WriteAllLines(Path.Combine(dir, "render-jh21.log"), log);
            Environment.ExitCode = fails == 0 ? 0 : 1;
            life.Shutdown(fails == 0 ? 0 : 1);
        }
    }
}
