using System.Text.Json;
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

/// <summary>--render-test-systags DIR (Phase 3). Opens the real run-time window on a copy of the project with seeded values
/// and the poller never started (no socket). Checks the banner clock binding, system tags on a screen, writes to the screen
/// tags (navigate; popup and LOGIN rules; read-only setting), project events from a PLC word and from an HMI tag, refused
/// guarded writes, and the screen number report. PLC writes that pass the write check go to a test hook, not the wire.
/// Writes PNGs and render-systags.log; exit 0 on pass.</summary>
static class RenderSysTags
{
    const string S = "::Local:HMIDevice.";

    public static async Task Run(string projectFolder, string dir, IClassicDesktopStyleApplicationLifetime life)
    {
        int fails = 0;
        var log = new List<string>();
        void Check(bool ok, string what) { var l = (ok ? "PASS " : "FAIL ") + what; log.Add(l); Console.WriteLine(l); if (!ok) fails++; }
        async Task Settle(int ms = 150) { await Task.Delay(ms); Dispatcher.UIThread.RunJobs(); }
        Directory.CreateDirectory(dir);
        var tmp = Path.Combine(Path.GetTempPath(), "studio500-view-render-sys-" + Guid.NewGuid().ToString("N")[..8]);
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
            // Test-only additions on the copy: an HMI tag, a writable N word for the screen number report, a test screen and
            // three project events.
            new TagDatabase { Tags = [new() { Name = "GO", DataType = "BOOL", Access = "ReadWrite", MinRole = 0, InitialValue = JsonValue.Create(false) }] }.Save(tmp);
            var tags = JsonNode.Parse(File.ReadAllText(Path.Combine(tmp, "tags.json")))!.AsArray();
            tags.Add(new JsonObject { ["address"] = "N7:99", ["name"] = "SCREEN_NO_TEST", ["type"] = "INT16", ["writable"] = true, ["minRole"] = 0, ["source"] = "render-test-systags only" });
            File.WriteAllText(Path.Combine(tmp, "tags.json"), tags.ToJsonString());
            var st = JsonNode.Parse(File.ReadAllText(Path.Combine(tmp, "station.json")))!.AsObject();
            st["reportScreenNumberTo"] = "N7:99";
            File.WriteAllText(Path.Combine(tmp, "station.json"), st.ToJsonString());
            JsonObject T(string id, double y, string bind) => new() { ["id"] = id, ["type"] = "text", ["x"] = 40, ["y"] = y, ["w"] = 900, ["h"] = 40, ["text"] = "?", ["bindings"] = new JsonObject { ["Text"] = bind } };
            var screen = new JsonObject
            {
                ["id"] = "systest", ["title"] = "SYSTEM TAG TEST", ["number"] = 5,
                ["objects"] = new JsonArray(
                    T("name", 20, "\"Screen: \" + " + S + "Display.CurrentScreenName"),
                    T("num", 70, "\"Number: \" + " + S + "Display.CurrentScreenNumber"),
                    T("date", 120, "\"Date: \" + " + S + "DateTime.DateConfig + \" \" + " + S + "DateTime.TimeConfig"),
                    T("user", 170, "\"Role: \" + " + S + "Security.CurrentUserRole"),
                    T("comms", 220, "iif(" + S + "Controller[0].Present, \"PLC present\", \"PLC not present\")"),
                    T("alarms", 270, "\"Unack alarms: \" + " + S + "Alarms.InAlarmUnackCount")),
            };
            File.WriteAllText(Path.Combine(tmp, "screens", "zz-systest.json"), screen.ToJsonString());
            new ProjectEventFile
            {
                Events =
                [
                    new() { Name = "PlcToIo", ExecuteWhen = "::PLC.N7:11 == 3", Commands = [new() { Type = "screenNavigate", Screen = "io" }] },
                    new() { Name = "HmiGo", ExecuteWhen = "::Tags.GO", Commands = [new() { Type = "screenNavigate", Screen = "jobs" }, new() { Type = "write", Target = "::PLC.B3:0/5", Value = "1" }, new() { Type = "write", Target = "::PLC.B3:70/0", Value = "1" }, new() { Type = "write", Target = "::Tags.GO", Value = "0" }] },
                    new() { Name = "Disabled", ExecuteWhen = "::PLC.N7:11 == 4", Enabled = "0", Commands = [new() { Type = "screenNavigate", Screen = "rr" }] },
                ],
            }.Save(tmp);
            var project = StationProject.Open(tmp);
            Check(project.Screens["systest"].Number == 5 && project.Events?.Events.Count == 3, "test copy: screen systest number 5, 3 project events");

            var rt = new Runtime(project, null);
            rt.TestWire = (a, v) => { lock (wires) wires.Add($"{a}={v}"); return null; };
            var seed = new Dictionary<string, object> { ["N7:10"] = (short)0, ["N7:11"] = (short)0 };
            void Seed() => rt.Poller.SeedForTest(seed, Quality.Good);
            Seed();
            var w = new MainWindow(rt, testRun: false, startPoller: false);
            life.MainWindow = w;
            w.Show();
            await Settle(600);
            Check(w.CurrentScreen == project.Station.HomeScreen, "starts on the home screen " + project.Station.HomeScreen);
            List<string> Texts() => w.GetLogicalDescendants().OfType<TextBlock>().Select(t => t.Text ?? "").ToList();
            var clock = Texts().FirstOrDefault(t => Regex.IsMatch(t, @"^\d{4}-\d\d-\d\d \d\d:\d\d:\d\d$"));
            Check(clock is not null && Math.Abs((DateTime.ParseExact(clock, "yyyy-MM-dd HH:mm:ss", null) - DateTime.Now).TotalSeconds) < 5, $"banner clock is bound to DateTime.CurrentValue and shows now ({clock})");
            async Task<string?> Wr(string target, object v) { var r = await rt.WriteAsync(target, v); await Settle(); return r; }
            await Task.Delay(200);
            var homeId = project.Station.HomeScreen;
            var homeNo = project.Screens[homeId].Number ?? 0;
            lock (wires) Check(homeNo > 0 && wires.Contains($"N7:99={homeNo}"), $"screen number report: start-up on {homeId} writes N7:99 = {homeNo} (the screen's Number, through the write check)");

            // screen tags
            Check(await Wr(S + "Display.CurrentScreenId", "systest") is null && w.CurrentScreen == "systest", "write CurrentScreenId systest navigates");
            await Task.Delay(200);
            lock (wires) Check(wires.Contains("N7:99=5"), "the report writes N7:99 = 5 for systest");
            var tx = Texts();
            Check(tx.Contains("Screen: SYSTEM TAG TEST") && tx.Contains("Number: 5"), "screen shows CurrentScreenName and CurrentScreenNumber");
            Check(tx.Any(t => t == $"Date: {DateTime.Now:yyyy-MM-dd} " + t.Split(' ').Last() && Regex.IsMatch(t, @"\d\d:\d\d:\d\d$")), "DateConfig and TimeConfig on screen");
            Check(tx.Contains("Role: View") && tx.Contains("PLC present") && tx.Any(t => t.StartsWith("Unack alarms: ")), "role, controller and alarm tags on screen");
            var bmp = new RenderTargetBitmap(new PixelSize(MainWindow.W, MainWindow.H), new Vector(96, 96));
            bmp.Render((Control)w.Content!);
            bmp.Save(Path.Combine(dir, "01-systest-screen.png"));
            Check(await Wr(S + "Display.CurrentScreenNumber", 16) is null && w.CurrentScreen == "rr", "write CurrentScreenNumber 16 navigates to rr (the N7:10 table)");
            Check(await Wr(S + "Display.CurrentScreenNumber", 99) is string e99 && e99.Contains("no screen") && w.CurrentScreen == "rr", "number 99: refused, stays on rr");
            Check(await Wr(S + "Display.CurrentScreenName", "jobs") is string ro && ro.Contains("read-only") && w.CurrentScreen == "rr", "CurrentScreenName write refused (read-only, as in VD)");
            Check(await Wr(S + "DateTime.TimeZoneConfig", "UTC") is string tc && tc.Contains("read-only"), "TimeZoneConfig write refused (set on the PC); DateConfig / TimeConfig are covered by --render-test-clock");
            w.ShowPopup(new TextBlock { Text = "test popup" }, 300, 120);
            Check(await Wr(S + "Display.CurrentScreenId", "jobs") is string pop && pop.Contains("popup") && w.CurrentScreen == "rr", "not while a popup is open");
            w.ClosePopup();
            w.Navigate("login");
            Check(await Wr(S + "Display.CurrentScreenId", "jobs") is string lg && lg.Contains("LOGIN") && w.CurrentScreen == "login", "not away from LOGIN");
            w.Navigate("overview");
            project.Station.ScreenTagsWritable = false;
            Check(await Wr(S + "Display.CurrentScreenId", "jobs") is string off && off.Contains("read-only") && w.CurrentScreen == "overview", "screenTagsWritable false: refused");
            project.Station.ScreenTagsWritable = null;

            // project events
            seed["N7:11"] = (short)3; Seed(); w.Refresh(); await Settle();
            Check(w.CurrentScreen == "io", "project event: N7:11 0 -> 3 navigates to io");
            seed["N7:11"] = (short)4; Seed(); w.Refresh(); await Settle();
            Check(w.CurrentScreen == "io", "project event with Enabled 0 does not run");
            await Wr("::Tags.GO", true); w.Refresh(); await Settle(400);
            Check(w.CurrentScreen == "jobs", "HMI tag event navigates to jobs");
            lock (rt.WriteLog)
            {
                Check(rt.WriteLog.Any(l => l.Contains("B3:0/5") && l.Contains("refused")), "its write to B3:0/5 is refused by the write check");
                Check(rt.WriteLog.Any(l => l.Contains("B3:70/0") && l.Contains("refused") && l.Contains("role")), "its write to B3:70/0 is refused while nobody is logged on (Min role 1)");
            }
            Check(rt.Bind.Read("::Tags.GO") is false, "its last command reset GO (HMI tag, never the PLC)");
            rt.LoginAs("test-operator", 1);
            w.Refresh(); await Settle();   // the next poll sees GO back at false (edges are sampled once per refresh)
            await Wr("::Tags.GO", true); w.Refresh(); await Settle(400);
            lock (wires) Check(wires.Contains("B3:70/0=True"), "logged on as Operator: the B3:70/0 write passes the write check (test hook, no socket)");
            Check(rt.Bind.Read(S + "Security.CurrentUserName") as string == "test-operator", "Security.CurrentUserName follows the log on");
            Check(rt.Events.Log.Any(l => l.Contains("HmiGo")), "the runner logs what it ran");
            lock (wires)
            {
                Check(!wires.Any(x => x.StartsWith("B3:0/5") || x.StartsWith("B3:0/11") || x.StartsWith("B3:0/12")), "nothing reached B3:0/5, /11 or /12");
                Check(!wires.Any(x => Regex.IsMatch(x, @"^(I|O|S|T|C|F)\d*:")), "nothing reached an I, O, S, T, C or F address");
                File.WriteAllLines(Path.Combine(dir, "wires.txt"), wires);
            }
            rt.Dispose();
            w.Close();
        }
        catch (Exception e) { Check(false, "render-test-systags threw: " + e); }
        finally
        {
            try { Directory.Delete(tmp, true); } catch { }
            log.Add(fails == 0 ? "RESULT: PASS" : $"RESULT: FAIL ({fails})");
            Console.WriteLine(log[^1]);
            File.WriteAllLines(Path.Combine(dir, "render-systags.log"), log);
            Environment.ExitCode = fails == 0 ? 0 : 1;
            life.Shutdown(fails == 0 ? 0 : 1);
        }
    }
}
