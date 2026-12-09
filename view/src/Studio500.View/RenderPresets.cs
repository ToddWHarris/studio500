using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.LogicalTree;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Studio500.View.Comms;

namespace Studio500.View;

/// <summary>--render-test-presets DIR (0.3.9, #7 / #18 and #14). Opens the real run-time window on a copy of the project with
/// a test screen of Numeric Inputs (T4:3.PRE with a writable test row, C5:3.PRE left read-only, T4:3.ACC, an HMI
/// tag), seeded values and the poller never started (no socket). Drives the keypad: LOG ON below the Min role, range refusal,
/// the confirm step, the write; READ ONLY targets open nothing. Also the screen number report in the 0.3.9 form (Enable and a
/// bound target). PLC writes that pass the write check go to a test hook, not the wire. PNGs and render-presets.log.</summary>
static class RenderPresets
{
    public static async Task Run(string projectFolder, string dir, IClassicDesktopStyleApplicationLifetime life)
    {
        int fails = 0;
        var log = new List<string>();
        void Check(bool ok, string what) { var l = (ok ? "PASS " : "FAIL ") + what; log.Add(l); Console.WriteLine(l); if (!ok) fails++; }
        async Task Settle(int ms = 150) { await Task.Delay(ms); Dispatcher.UIThread.RunJobs(); }
        Directory.CreateDirectory(dir);
        var tmp = Path.Combine(Path.GetTempPath(), "studio500-view-render-pre-" + Guid.NewGuid().ToString("N")[..8]);
        var wires = new List<string>();
        try
        {
            var src = StationProject.Open(projectFolder).Folder;
            foreach (var f in Directory.GetFiles(src, "*", SearchOption.AllDirectories))
            {
                var dest = Path.Combine(tmp, Path.GetRelativePath(src, f));
                Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                File.Copy(f, dest);
            }
            // Test-only additions on the copy: T4:3.PRE writable (Min role 2), a writable N word for the report, an HMI tag,
            // the report in the 0.3.9 form, and a test screen. C5:3.PRE stays read-only.
            var tags = JsonNode.Parse(File.ReadAllText(Path.Combine(tmp, "tags.json")))!.AsArray();
            foreach (var t in tags.OfType<JsonObject>().Where(t => (string?)t["address"] == "T4:3.PRE")) { t["writable"] = true; t["minRole"] = 2; }
            tags.Add(new JsonObject { ["address"] = "N7:99", ["name"] = "SCREEN_NO_TEST", ["type"] = "INT16", ["writable"] = true, ["minRole"] = 0, ["source"] = "render-test-presets only" });
            File.WriteAllText(Path.Combine(tmp, "tags.json"), tags.ToJsonString());
            new TagDatabase { Tags = [new() { Name = "SP", DataType = "INT", Access = "ReadWrite", MinRole = 0, InitialValue = JsonValue.Create(3) }] }.Save(tmp);
            var st = JsonNode.Parse(File.ReadAllText(Path.Combine(tmp, "station.json")))!.AsObject();
            st["reportScreenNumber"] = new JsonObject { ["enabled"] = true, ["target"] = "::PLC.N7:99" };
            File.WriteAllText(Path.Combine(tmp, "station.json"), st.ToJsonString());
            JsonObject Ni(string id, double y, string tag, string label, bool confirm = true, int minRole = 2) => new()
            {
                ["id"] = id, ["type"] = "numericInput", ["x"] = 40, ["y"] = y, ["w"] = 520, ["h"] = 64, ["tag"] = tag, ["label"] = label,
                ["min"] = 0, ["max"] = 32767, ["confirm"] = confirm, ["minRole"] = minRole,
            };
            var screen = new JsonObject
            {
                ["id"] = "pretest", ["title"] = "PRESET TEST", ["number"] = 6,
                ["objects"] = new JsonArray(
                    Ni("niPre", 30, "::PLC.T4:3.PRE", "Pulse duration preset"),
                    Ni("niC", 110, "::PLC.C5:3.PRE", "Cycle counter preset (T/C .PRE whitelist on)"),
                    Ni("niAcc", 190, "::PLC.T4:3.ACC", "Accumulator (never written)"),
                    Ni("niSp", 270, "::Tags.SP", "HMI setpoint (no confirm, View)", confirm: false, minRole: 0)),
            };
            File.WriteAllText(Path.Combine(tmp, "screens", "zz-pretest.json"), screen.ToJsonString());
            var project = StationProject.Open(tmp);
            var verrs = project.Validate();
            Check(verrs.Count == 1 && verrs.Any(e => e.Contains("niAcc") && e.Contains(".ACC")) && !verrs.Any(e => e.Contains("niC")),
                "Validate flags T4:3.ACC only; C5:3.PRE is allowed while the C .PRE whitelist is on: " + string.Join(" | ", verrs));
            Check(project.Station.ReportScreen() == (true, "::PLC.N7:99"), "report setting loads in the 0.3.9 form (Enable on, ::PLC.N7:99)");

            var rt = new Runtime(project, null);
            rt.TestWire = (a, v) => { lock (wires) wires.Add($"{a}={v}"); return null; };
            var seed = new Dictionary<string, object> { ["N7:10"] = (short)0, ["T4:3.PRE"] = (short)150, ["C5:3.PRE"] = (short)10, ["T4:3.ACC"] = (short)5 };
            rt.Poller.SeedForTest(seed, Quality.Good);
            var w = new MainWindow(rt, testRun: false, startPoller: false);
            life.MainWindow = w;
            w.Show();
            await Settle(600);
            await Task.Delay(200);
            lock (wires) Check(wires.Any(x => x.StartsWith("N7:99=")), "screen number report (Enable on): start-up writes N7:99 through the write check: " + string.Join(",", wires));
            w.Navigate("pretest");
            await Settle(300);
            lock (wires) Check(wires.Contains("N7:99=6"), "navigating to the test screen reports 6");
            string State(string id) => w.Renderer!.Props.TryGetValue(id, out var d) && d.TryGetValue("InputState", out var v) ? v as string ?? "" : "";
            List<string> Texts() => w.GetLogicalDescendants().OfType<TextBlock>().Select(t => t.Text ?? "").ToList();
            void Shot(string name)
            {
                var bmp = new RenderTargetBitmap(new PixelSize(MainWindow.W, MainWindow.H), new Vector(96, 96));
                bmp.Render((Control)w.Content!);
                bmp.Save(Path.Combine(dir, name + ".png"));
            }
            Check(Texts().Any(t => t.StartsWith("150")) && Texts().Any(t => t.StartsWith("10")) && Texts().Any(t => t == "3"), "values shown: T4:3.PRE 150, C5:3.PRE 10, SP 3");
            Check(State("niPre").StartsWith("LOGIN"), "nobody logged on (View): T4:3.PRE asks to LOG ON (" + State("niPre") + ")");
            Check(State("niC").StartsWith("LOGIN") && State("niAcc") == "READ ONLY", $"C5:3.PRE asks to LOG ON (whitelist on, Min role 2); T4:3.ACC stays READ ONLY ({State("niC")}, {State("niAcc")})");
            Check(State("niSp") == "TAP TO CHANGE", "HMI tag SP: TAP TO CHANGE");
            Shot("01-presets-view");

            Popups.LastKeypad = null;
            w.Renderer!.TapActions["niPre"]();
            await Settle();
            Check(Popups.LastKeypad is null && w.PopupOpen, "a tap below the Min role opens LOG ON, not the keypad");
            w.ClosePopup();
            w.ClosePopup();
            w.Renderer!.TapActions["niAcc"]();
            await Settle();
            Check(Popups.LastKeypad is null && !w.PopupOpen, "T4:3.ACC is READ ONLY and opens nothing");

            rt.LoginAs("test-maint", 2);
            w.Refresh(); await Settle();
            Check(State("niPre") == "TAP TO CHANGE", "logged on as Maintenance: TAP TO CHANGE");
            w.Renderer!.TapActions["niPre"]();
            await Settle();
            var k = Popups.LastKeypad;
            Check(k is not null && w.PopupOpen && k.Target == "::PLC.T4:3.PRE" && Texts().Any(t => t == "Range 0 to 32767"), "the keypad opens with the range 0 to 32767");
            foreach (var key in "40000") k!.Press(key.ToString());
            k!.Press("ENTER");
            await Settle();
            Check(k.Stage == "entry" && k.Message.Contains("out of range") && k.LastWrite is null, "40000: Not written, out of range (" + k.Message + ")");
            Shot("02-keypad-out-of-range");
            k.Press("CLR"); k.Press("2"); k.Press("5"); k.Press("0"); k.Press("ENTER");
            await Settle();
            Check(k.Stage == "confirm" && k.Message.Contains("from 150 to 250") && k.LastWrite is null, "250: the confirm step shows old and new (" + k.Message + ")");
            Shot("03-keypad-confirm");
            k.Press("BACK");
            Check(k.Stage == "entry" && k.Entry == "250" && k.LastWrite is null, "BACK returns to the entry, nothing written");
            k.Press("ENTER"); k.Press("YES");
            var r = k.LastWrite is { } lw ? await lw : "no write";
            await Settle(300);
            lock (wires) Check(r is null && wires.Contains("T4:3.PRE=250") && !w.PopupOpen, "YES writes T4:3.PRE = 250 through the write check (test hook, no socket) and closes");

            w.Renderer!.TapActions["niSp"]();
            await Settle();
            var k2 = Popups.LastKeypad!;
            k2.Press("7"); k2.Press("ENTER");
            var r2 = k2.LastWrite is { } lw2 ? await lw2 : "no write";
            await Settle(300);
            Check(r2 is null && rt.Bind.Read("::Tags.SP") is { } sp && Convert.ToInt32(sp) == 7, "Confirm off: SP = 7 written at once (HMI tag, in memory)");

            // direct writes through the same path
            Check(await rt.WriteAsync("::PLC.T4:3.PRE", -1) is string neg && neg.Contains("0 to 32767"), "write -1 to T4:3.PRE refused");
            Check(await rt.WriteAsync("::PLC.T4:3.PRE", 32768) is string big && big.Contains("0 to 32767"), "write 32768 to T4:3.PRE refused");
            Check(await rt.WriteAsync("T4:3.ACC", 1) is string acc && acc.Contains(".ACC"), "write T4:3.ACC refused");
            Check(await rt.WriteAsync("T4:3/DN", true) is string dn && dn.Contains("status bit"), "write T4:3/DN refused");
            Check(await rt.WriteAsync("::PLC.C5:3.PRE", 20) is null, "write C5:3.PRE is allowed while the C .PRE whitelist is on");
            Check(await rt.WriteAsync("::PLC.B3:0/5", true) is string && await rt.WriteAsync("::PLC.B3:0/11", true) is string && await rt.WriteAsync("::PLC.B3:0/12", true) is string, "B3:0/5, /11, /12 refused");
            rt.LoginAs("test-operator", 1);
            Check(await rt.WriteAsync("::PLC.T4:3.PRE", 100) is string op && op.Contains("role 2"), "Operator (1): T4:3.PRE refused (needs role 2)");

            // report: Enable off stops the writes, target kept
            project.Station.SetReportScreen(false, "::PLC.N7:99");
            int before; lock (wires) before = wires.Count(x => x.StartsWith("N7:99="));
            w.Navigate(project.Station.HomeScreen); await Settle(300);
            lock (wires) Check(wires.Count(x => x.StartsWith("N7:99=")) == before, "Enable off: a screen change writes nothing");

            lock (wires)
            {
                Check(wires.All(x => x.StartsWith("T4:3.PRE=") || x.StartsWith("C5:3.PRE=") || x.StartsWith("N7:99=")) && wires.Contains("C5:3.PRE=20"),
                    "only T4:3.PRE, C5:3.PRE and N7:99 reached the test hook: " + string.Join(",", wires));
                File.WriteAllLines(Path.Combine(dir, "wires.txt"), wires);
            }
            rt.Dispose();
            w.Close();
        }
        catch (Exception e) { Check(false, "render-test-presets threw: " + e); }
        finally
        {
            try { Directory.Delete(tmp, true); } catch { }
            log.Add(fails == 0 ? "RESULT: PASS" : $"RESULT: FAIL ({fails})");
            Console.WriteLine(log[^1]);
            File.WriteAllLines(Path.Combine(dir, "render-presets.log"), log);
            Environment.ExitCode = fails == 0 ? 0 : 1;
            life.Shutdown(fails == 0 ? 0 : 1);
        }
    }
}
