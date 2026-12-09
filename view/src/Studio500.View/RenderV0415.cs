using System.Text.Json.Nodes;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.LogicalTree;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Studio500.View.Comms;

namespace Studio500.View;

/// <summary>--render-test-v0415 DIR (View 0.4.15 / / at run time): the ENTER PIN popup drawn from
/// popups/pin.json (keys, * mask, wrong PIN message, CLR, CANCEL, OK logs on and runs the caller's next step), the CONFIRM
/// popup from popups/confirm.json (message, CANCEL runs nothing, YES runs the then-actions), the code-built fallback when a
/// file has no objects, and an F8 float written from the keypad. Temp copy of the project with a test F8:3 tag; every write
/// goes to the TestWire hook (no socket, no PLC).</summary>
static class RenderV0415
{
    public static async Task Run(string projectFolder, string dir, IClassicDesktopStyleApplicationLifetime life)
    {
        int fails = 0;
        var log = new List<string>();
        void Check(bool ok, string what) { var l = (ok ? "PASS " : "FAIL ") + what; log.Add(l); Console.WriteLine(l); if (!ok) fails++; }
        async Task Settle(int ms = 150) { await Task.Delay(ms); Dispatcher.UIThread.RunJobs(); }
        Directory.CreateDirectory(dir);
        var tmp = Path.Combine(Path.GetTempPath(), "studio500-view-render-v0415-" + Guid.NewGuid().ToString("N")[..8]);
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
            var tags = JsonNode.Parse(File.ReadAllText(Path.Combine(tmp, "tags.json")))!.AsArray();
            tags.Add(new JsonObject { ["address"] = "F8:3", ["name"] = "SPEED_SP", ["type"] = "FLOAT32", ["writable"] = true, ["minRole"] = 2, ["source"] = "render-test-v0415 only" });
            File.WriteAllText(Path.Combine(tmp, "tags.json"), tags.ToJsonString());
            // an example Maintenance user for the LOG ON keypad (temp copy only)
            var users = JsonNode.Parse(File.ReadAllText(Path.Combine(tmp, "users.json")))!.AsArray();
            if (!users.OfType<JsonObject>().Any(u => (string?)u["name"] == "maint"))
                users.Add(new JsonObject { ["name"] = "maint", ["level"] = 2, ["pinSha256"] = SlcTagImport.HashPin("2222"), ["example"] = true });
            File.WriteAllText(Path.Combine(tmp, "users.json"), users.ToJsonString());
            var st = JsonNode.Parse(File.ReadAllText(Path.Combine(tmp, "station.json")))!.AsObject();
            st["writableFiles"] = new JsonArray("B", "N", "F");
            File.WriteAllText(Path.Combine(tmp, "station.json"), st.ToJsonString());
            var screen = new JsonObject
            {
                ["id"] = "v0415", ["title"] = "0.4.15 TEST", ["number"] = 7,
                ["objects"] = new JsonArray(new JsonObject
                {
                    ["id"] = "niF", ["type"] = "numericInput", ["x"] = 40, ["y"] = 40, ["w"] = 520, ["h"] = 64, ["tag"] = "::PLC.F8:3",
                    ["label"] = "Speed set point (F8:3, float)", ["min"] = -1000, ["max"] = 1000, ["confirm"] = false, ["minRole"] = 2,
                }),
            };
            File.WriteAllText(Path.Combine(tmp, "screens", "zz-v0415.json"), screen.ToJsonString());
            var project = StationProject.Open(tmp);
            Check(SecurityPopups.HasObjects(project.Screens["pin"]) && SecurityPopups.HasObjects(project.Screens["confirm"]), "the shipped pin.json and confirm.json have objects");

            var rt = new Runtime(project, null);
            rt.TestWire = (a, v) => { lock (wires) wires.Add($"{a}={v}"); return null; };
            rt.Poller.SeedForTest(new Dictionary<string, object> { ["F8:3"] = 0f }, Quality.Good);
            var w = new MainWindow(rt, testRun: false, startPoller: false);
            life.MainWindow = w;
            w.Show();
            await Settle(400);
            List<string> Texts() => w.GetLogicalDescendants().OfType<TextBlock>().Select(t => t.Text ?? "").ToList();
            void Shot(string name)
            {
                var bmp = new RenderTargetBitmap(new PixelSize(MainWindow.W, MainWindow.H), new Vector(96, 96));
                bmp.Render((Control)w.Content!);
                bmp.Save(Path.Combine(dir, name + ".png"));
                log.Add("wrote " + Path.Combine(dir, name + ".png"));
            }
            async Task Tap(string id)
            {
                if (w.PopupRenderer?.TapActions.TryGetValue(id, out var a) == true) a(); else Check(false, "popup object " + id + " found");
                await Settle();
            }

            // ---- ENTER PIN
            Popups.Pin(rt, w, null);
            await Settle(300);
            Check(w.PopupOpen && w.Session?.Kind == SecurityPopups.PinId, "LOG ON opens the project ENTER PIN popup (pin.json objects)");
            Check(Texts().Contains("Enter PIN") && Texts().Contains("ENTER PIN"), "prompt Enter PIN under the ENTER PIN title");
            Shot("01-pin-empty");
            foreach (var _ in "1234") await Tap("PinKey_1");
            Check(Texts().Contains("****") && !Texts().Any(t => t.Contains("1111")), "four key presses show **** (the digits are never shown)");
            Shot("02-pin-typed");
            await Tap("PinClear");
            Check(w.Session?.Pin == "" && !Texts().Contains("****"), "CLR empties the PIN");
            foreach (var d in "9876") await Tap("PinKey_" + d);
            await Tap("PinOk");
            Check(w.PopupOpen && rt.Role == 0 && Texts().Contains("PIN not recognized") && w.Session?.Pin == "", "a wrong PIN: PIN not recognized, still View, PIN cleared, popup stays open");
            Shot("03-pin-wrong");
            for (int i = 0; i < 10; i++) await Tap("PinKey_5");
            Check(w.Session?.Pin.Length == SecurityPopups.MaxPinDigits && Texts().Contains(new string('*', SecurityPopups.MaxPinDigits)), "at most 8 digits");
            await Tap("PinCancel");
            Check(!w.PopupOpen && rt.Role == 0 && w.Session is null, "CANCEL closes, nobody logged on");
            bool next = false;
            Popups.Pin(rt, w, () => next = true);
            await Settle(300);
            foreach (var d in "2222") await Tap("PinKey_" + d);
            await Tap("PinOk");
            Check(!w.PopupOpen && rt.Role == 2 && rt.UserName == "maint" && next, "PIN 2222 (example maint) logs on as Maintenance (2), closes and runs the caller's next step");
            Shot("04-pin-logged-on");

            // ---- CONFIRM
            var then = new JsonArray(new JsonObject { ["action"] = "write", ["tag"] = "::PLC.F8:3", ["value"] = "12.5" });
            Actions.Run(rt, w, new JsonObject { ["action"] = "openPopup", ["popup"] = "confirm", ["confirmText"] = "Set the speed set point F8:3 to 12.5?", ["then"] = then.DeepClone() });
            await Settle(300);
            Check(w.PopupOpen && w.Session?.Kind == SecurityPopups.ConfirmId && Texts().Contains("Set the speed set point F8:3 to 12.5?"), "Open Popup confirm shows the project CONFIRM popup with the caller's message");
            Shot("05-confirm");
            await Tap("ConfirmNo");
            await Settle(300);
            lock (wires) Check(!w.PopupOpen && wires.Count == 0, "CANCEL closes and writes nothing");
            Actions.Run(rt, w, new JsonObject { ["action"] = "openPopup", ["popup"] = "confirm", ["confirmText"] = "Set the speed set point F8:3 to 12.5?", ["then"] = then.DeepClone() });
            await Settle(300);
            await Tap("ConfirmYes");
            await Settle(400);
            lock (wires) Check(!w.PopupOpen && wires.Contains("F8:3=12.5"), "YES closes and runs the then-action: F8:3 = 12.5 through the write check (" + string.Join(",", wires) + ")");

            // ---- float keypad and value rule
            w.Navigate("v0415"); await Settle(300);
            Popups.LastKeypad = null;
            w.Renderer!.TapActions["niF"]();
            await Settle();
            var k = Popups.LastKeypad;
            Check(k is not null && Texts().Contains("."), "the keypad on an F8 tag has a decimal point key");
            Shot("06-float-keypad");
            if (k is not null)
            {
                foreach (var key in new[] { "1", "2", ".", "7", "5" }) k.Press(key);
                k.Press("ENTER");
                var r = k.LastWrite is { } lw ? await lw : "no write";
                await Settle(300);
                lock (wires) Check(r is null && wires.Contains("F8:3=12.75"), "keypad 12.75 ENTER writes F8:3 = 12.75 (" + r + ")");
            }
            Check(await rt.WriteAsync("::PLC.F8:3", double.NaN) is string nan && nan.Contains("NaN"), "NaN refused at run time");
            Check(await rt.WriteAsync("::PLC.F8:3", 1e39) is string big && big.Contains("range"), "1E+39 refused at run time");
            rt.LoginAs("test-operator", 1);
            Check(await rt.WriteAsync("::PLC.F8:3", 1.0) is string op && op.Contains("role 2"), "Operator (1) refused for F8:3 (Min role 2)");
            rt.LoginAs("test-engineer", 3);
            foreach (var a in new[] { "B3:0/5", "B3:0/11", "B3:0/12", "B3:0/15" })
                Check(await rt.WriteAsync("::PLC." + a, true) is string, a + " refused for an Engineer");

            // ---- fallback: files with no objects use the code-built dialogs
            rt.Logout();
            project.Screens["pin"].Objects.Clear();
            project.Screens["confirm"].Objects.Clear();
            Popups.Pin(rt, w, null); await Settle(300);
            Check(w.PopupOpen && w.Session is null && Texts().Contains("LOG ON"), "an empty pin.json falls back to the code-built LOG ON keypad");
            Shot("07-pin-fallback");
            w.ClosePopup();
            Popups.Confirm(rt, w, "Fallback confirm?", null); await Settle(300);
            Check(w.PopupOpen && w.Session is null && Texts().Contains("ARE YOU SURE?"), "an empty confirm.json falls back to the code-built ARE YOU SURE? dialog");
            Shot("08-confirm-fallback");
            w.ClosePopup();

            lock (wires)
            {
                Check(wires.All(x => x.StartsWith("F8:3=")), "only F8:3 reached the test hook (nothing to B3:0/5, /11, /12, /15, I, O or S): " + string.Join(",", wires));
                File.WriteAllLines(Path.Combine(dir, "wires.txt"), wires);
            }
            rt.Dispose();
            w.Close();
        }
        catch (Exception e) { Check(false, "render-test-v0415 threw: " + e); }
        finally
        {
            try { Directory.Delete(tmp, true); } catch { }
            log.Add(fails == 0 ? "RESULT: PASS" : $"RESULT: FAIL ({fails})");
            Console.WriteLine(log[^1]);
            File.WriteAllLines(Path.Combine(dir, "render-v0415.log"), log);
            Environment.ExitCode = fails == 0 ? 0 : 1;
            life.Shutdown(fails == 0 ? 0 : 1);
        }
    }
}
