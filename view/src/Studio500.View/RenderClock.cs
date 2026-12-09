using System.Text.Json.Nodes;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.LogicalTree;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Studio500.View.Comms;

namespace Studio500.View;

/// <summary>--render-test-clock DIR (0.3.11, #15 A and B). Opens the real run-time window with an HMI clock that uses a temp
/// offset file (the panel's own file and the Linux clock are never touched) and a poller that is never started (no socket).
/// Drives the Set date and time keypad: LOG ON below Engineer, the set and its confirm, the second ask past a year, Clear
/// offset, an alarm stamped in HMI time with its source, TimeConfig written as a tag; then the PLC source with a fake
/// S:37-S:42 reader (read only): the banner shows the PLC time, the keypad refuses to set, an out-of-range read is shown.
/// PNGs and render-clock.log.</summary>
static class RenderClock
{
    public static async Task Run(string projectFolder, string dir, IClassicDesktopStyleApplicationLifetime life)
    {
        int fails = 0;
        var log = new List<string>();
        void Check(bool ok, string what) { var l = (ok ? "PASS " : "FAIL ") + what; log.Add(l); Console.WriteLine(l); if (!ok) fails++; }
        async Task Settle(int ms = 150) { await Task.Delay(ms); Dispatcher.UIThread.RunJobs(); }
        Directory.CreateDirectory(dir);
        var tmp = Path.Combine(Path.GetTempPath(), "studio500-view-render-clk-" + Guid.NewGuid().ToString("N")[..8]);
        var wires = new List<string>();
        var factory = Runtime.ClockFactory;
        try
        {
            Directory.CreateDirectory(tmp);
            var project = StationProject.Open(projectFolder);
            var file = HmiClock.PathFor(project.Station.Station, tmp);
            var realFile = HmiClock.PathFor(project.Station.Station);
            bool realBefore = File.Exists(realFile);
            string? realSha = realBefore ? Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(realFile))) : null;
            Runtime.ClockFactory = p => new HmiClock(file);
            var rt = new Runtime(project, null);
            rt.TestWire = (a, v) => { lock (wires) wires.Add($"{a}={v}"); return null; };
            rt.Poller.SeedForTest(new Dictionary<string, object> { ["N7:10"] = (short)0, ["B3:3/0"] = false }, Quality.Good);
            var w = new MainWindow(rt, testRun: false, startPoller: false);
            life.MainWindow = w;
            w.Show();
            await Settle(600);
            List<string> Texts() => w.GetLogicalDescendants().OfType<TextBlock>().Select(t => t.Text ?? "").ToList();
            void Shot(string name)
            {
                var bmp = new RenderTargetBitmap(new PixelSize(MainWindow.W, MainWindow.H), new Vector(96, 96));
                bmp.Render((Control)w.Content!);
                bmp.Save(Path.Combine(dir, name + ".png"));
            }
            Check(rt.Clock.Source == "pc" && rt.Clock.Offset == TimeSpan.Zero && w.ClockText.StartsWith(DateTime.Now.ToString("yyyy-MM-dd")), "start: PC clock, banner shows today (" + w.ClockText + ")");

            ClockKeypad.Last = null;
            ClockKeypad.Open(rt, w);
            await Settle();
            Check(ClockKeypad.Last is null && w.PopupOpen, "nobody logged on: a tap on the clock opens LOG ON, not the keypad");
            w.ClosePopup();
            rt.LoginAs("op", 2);
            ClockKeypad.Open(rt, w);
            await Settle();
            var k0 = ClockKeypad.Last!;
            Check(k0 is not null && k0.Stage == "plc" && k0.Message.Contains("role 3"), "Maintenance: the keypad opens but refuses (needs role 3)");
            k0!.Press("CANCEL");
            rt.LoginAs("eng", 3);
            ClockKeypad.Open(rt, w);
            await Settle(300);
            var k = ClockKeypad.Last!;
            Check(k.Stage == "entry" && k.Digits.Length == 14 && Texts().Any(t => t.StartsWith("HMI time ") && t.Contains("PC clock") && t.Contains("The PC (Linux) clock is not changed")), "Engineer: the keypad opens with the HMI time filled in and says the Linux clock is not changed");
            Shot("01-keypad");
            k.Press("CLR");
            foreach (var ch in "202611250930") k.Press(ch.ToString());
            k.Press("ENTER");
            Check(k.Stage == "entry" && k.Message.Contains("14 digits"), "12 digits: asks for all 14");
            foreach (var ch in "00") k.Press(ch.ToString());
            k.Press("ENTER");
            await Settle();
            Check(k.Stage == "confirm" && k.Message.Contains("to 2026-11-25 09:30:00?"), "ENTER: confirm step (" + k.Message + ")");
            Shot("02-confirm");
            k.Press("YES");
            await Settle(1200);
            Check(k.Stage == "done" && !w.PopupOpen && rt.Clock.Source == "hmi-set", "YES, SET: the HMI clock is set (source hmi-set) and the keypad closes");
            Check(w.ClockText.StartsWith("2026-11-25 09:3"), "the banner clock shows the HMI time: " + w.ClockText);
            Check(File.Exists(file) && rt.Clock.Log.Last().Contains("set by eng"), "offset saved to the (temp) offset file and the set is logged");
            rt.Sys.TryGet("DateTime.TimeConfig", out var tc1);
            Check(((string?)tc1 ?? "").StartsWith("09:3"), "DateTime.TimeConfig follows: " + tc1);
            rt.Poller.SeedForTest(new Dictionary<string, object> { ["N7:10"] = (short)0, ["B3:3/0"] = true }, Quality.Good);
            rt.EvaluateAlarms();
            var al = rt.Alarms.FirstOrDefault(a => a.Def.Id == "CLAMP_FAULT");
            Check(al is not null && al.ClockSource == "hmi-set" && al.RaisedLocal.ToString("yyyy-MM-dd HH:mm").StartsWith("2026-11-25 09:3"), $"an alarm raised now is stamped in HMI time with its source ({al?.RaisedLocal:yyyy-MM-dd HH:mm:ss}, {al?.ClockSource})");
            w.Refresh(); await Settle(1100);
            Shot("03-banner-alarm-hmi-time");

            ClockKeypad.Open(rt, w); await Settle();
            k = ClockKeypad.Last!;
            k.Press("CLR");
            var farY = DateTime.Now.Year + 3;
            foreach (var ch in $"{farY}0101120000") k.Press(ch.ToString());
            k.Press("ENTER"); k.Press("YES");
            await Settle();
            Check(k.Stage == "far" && k.Message.Contains("more than 1 year"), "more than a year from the PC clock: asks a second time");
            Shot("04-far");
            k.Press("YES");
            await Settle(1100);
            Check(rt.Clock.Now.Year == farY && w.ClockText.StartsWith($"{farY}-01-01"), "YES, SET ANYWAY: set (" + w.ClockText + ")");
            ClockKeypad.Open(rt, w); await Settle();
            ClockKeypad.Last!.Press("CLEAROFFSET");
            await Settle(1100);
            Check(rt.Clock.Source == "pc" && rt.Clock.Offset == TimeSpan.Zero && w.ClockText.StartsWith(DateTime.Now.ToString("yyyy-MM-dd")), "CLEAR OFFSET: back to the PC time");
            Check(rt.Sys.Write("DateTime.TimeConfig", "23:59:00", 3) is null && rt.Clock.Now.ToString("HH:mm") == "23:59" && rt.Clock.Clear(3, "eng") is null, "DateTime.TimeConfig written as a tag (Engineer) sets the HMI clock");
            lock (wires) Check(wires.Count == 0, "nothing was written to the PLC: " + string.Join(",", wires));
            rt.Dispose();

            // Option B: clock source PLC
            var st = JsonNode.Parse(File.ReadAllText(Path.Combine(project.Folder, "station.json")))!.AsObject();
            var copy = Path.Combine(tmp, "proj");
            foreach (var f in Directory.GetFiles(project.Folder, "*", SearchOption.AllDirectories))
            {
                var dest = Path.Combine(copy, Path.GetRelativePath(project.Folder, f));
                Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                File.Copy(f, dest);
            }
            st["clockSource"] = "plc";
            File.WriteAllText(Path.Combine(copy, "station.json"), st.ToJsonString());
            var p2 = StationProject.Open(copy);
            Runtime.ClockFactory = p => HmiClock.For(p.Station, tmp);
            var rt2 = new Runtime(p2, null);
            rt2.TestWire = (a, v) => { lock (wires) wires.Add($"{a}={v}"); return null; };
            rt2.Poller.SeedForTest(new Dictionary<string, object> { ["N7:10"] = (short)0 }, Quality.Good);
            var plcNow = DateTime.Now.AddMinutes(-42);
            short[] words = [(short)(plcNow.Year % 100), (short)plcNow.Month, (short)plcNow.Day, (short)plcNow.Hour, (short)plcNow.Minute, (short)plcNow.Second];
            var reads = 0;
            rt2.ClockReader = () => { reads++; return words; };
            var w2 = new MainWindow(rt2, testRun: false, startPoller: false);
            life.MainWindow = w2;
            w2.Show();
            w.Close();   // after w2 is the main window, so the app keeps running
            await Settle(600);
            Check(rt2.Clock.PlcSource && rt2.Clock.Offset == TimeSpan.Zero, "clock source PLC: the saved HMI offset is not used");
            Check(rt2.ReadPlcClockOnce() is null && reads == 1 && rt2.Clock.Source == "plc", "a PLC clock read (fake S:37-S:42, 2-digit year) sets the HMI time, source plc");
            w2.Refresh(); await Settle(1100);
            Check(w2.ClockText.StartsWith(plcNow.ToString("yyyy-MM-dd HH:mm")), $"the banner shows the PLC time ({w2.ClockText}, PLC {plcNow:HH:mm:ss})");
            rt2.LoginAs("eng", 3);
            ClockKeypad.Open(rt2, w2); await Settle(300);
            var kp = ClockKeypad.Last!;
            kp.Press("1"); kp.Press("ENTER");
            Check(kp.Stage == "plc" && kp.Digits == "" && Texts2().Any(t => t.Contains("Time comes from the PLC")), "the keypad shows Time comes from the PLC and sets nothing");
            words = [(short)plcNow.Year, 13, 1, 0, 0, 0];
            Check(rt2.ReadPlcClockOnce() is string bad && bad.Contains("month 13"), "an out-of-range read (month 13) is ignored: " + rt2.Clock.PlcError);
            w2.Refresh(); await Settle(300);
            Check(Texts2().Any(t => t.Contains("Last PLC clock read ignored: month 13")), "and shown on the keypad");
            Shot2("05-plc-source");
            // TF-1 (0.3.11.1): an all-zero read (emulator 1.1.1) is "PLC clock not set"; the banner keeps the last good time.
            var offZ = rt2.Clock.Offset;
            words = [0, 0, 0, 0, 0, 0];
            Check(rt2.ReadPlcClockOnce() == HmiClock.PlcClockNotSet && rt2.Clock.Offset == offZ, "an all-zero read is ignored as: " + rt2.Clock.PlcError);
            w2.Refresh(); await Settle(300);
            Check(Texts2().Any(t => t.Contains("Last PLC clock read ignored: " + HmiClock.PlcClockNotSet)) && !Texts2().Any(t => t.Contains("month 0")), "and shown on the keypad as PLC clock not set (no month 0)");
            Check(rt2.Clock.Now.Year >= 2026 && !w2.ClockText.StartsWith("0000") && !w2.ClockText.StartsWith("2000"), "the banner never shows 0000 or 2000 for an unset PLC clock (" + w2.ClockText + ")");
            Shot2("06-plc-not-set");
            Check(rt2.Sys.Write("DateTime.TimeConfig", "01:00:00", 3) is string r3 && r3.Contains("PLC"), "TimeConfig write refused: time comes from the PLC");
            rt2.ClockReader = null;
            rt2.Poller.SeedForTest(new Dictionary<string, object>(), Quality.Bad);
            var offB = rt2.Clock.Offset;
            Check(rt2.ReadPlcClockOnce() == "no comms" && rt2.Clock.Offset == offB, "no comms: no read is attempted and the last offset is kept");
            lock (wires) Check(wires.Count == 0, "nothing was written to the PLC (S is never written)");
            kp.Press("CANCEL");
            rt2.Dispose(); w2.Close();
            bool realAfter = File.Exists(realFile);
            string? realSha2 = realAfter ? Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(realFile))) : null;
            Check(realBefore == realAfter && realSha == realSha2, "the panel's own offset file is untouched (" + realFile + ")");

            List<string> Texts2() => w2.GetLogicalDescendants().OfType<TextBlock>().Select(t => t.Text ?? "").ToList();
            void Shot2(string name)
            {
                var bmp = new RenderTargetBitmap(new PixelSize(MainWindow.W, MainWindow.H), new Vector(96, 96));
                bmp.Render((Control)w2.Content!);
                bmp.Save(Path.Combine(dir, name + ".png"));
            }
        }
        catch (Exception e) { Check(false, "render-test-clock threw: " + e); }
        finally
        {
            Runtime.ClockFactory = factory;
            try { Directory.Delete(tmp, true); } catch { }
            log.Add(fails == 0 ? "RESULT: PASS" : $"RESULT: FAIL ({fails})");
            Console.WriteLine(log[^1]);
            File.WriteAllLines(Path.Combine(dir, "render-clock.log"), log);
            Environment.ExitCode = fails == 0 ? 0 : 1;
            life.Shutdown(fails == 0 ? 0 : 1);
        }
    }
}
