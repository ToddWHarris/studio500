// Copyright (c) Bartlow Enterprises Ltd. All rights reserved.
// 23 Dec 2026: real-window check that the ladder operand right-click menu offers Toggle Bit for bit addresses only,
// offline flips the project data table bit, and online (loopback emulator only) writes the inverted bit.
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Threading;
using Studio500.Ladder;

namespace Studio500.Desktop;

public sealed partial class MainWindow
{
    public async Task RunToggleBitCheckAsync(IClassicDesktopStyleApplicationLifetime desktop, string? plc)
    {
        var fails = new List<string>();
        void Ok(string name, bool pass, string? detail = null)
        {
            Console.WriteLine((pass ? "PASS: " : "FAIL: ") + name + (string.IsNullOrWhiteSpace(detail) ? "" : "  (" + detail + ")"));
            if (!pass) fails.Add(name);
        }
        async Task Settle(int ms = 300) { await Task.Delay(ms); Dispatcher.UIThread.RunJobs(); }
        List<string> Headers() => _openRungMenu?.Items.Select(i => i is MenuItem m ? m.Header?.ToString() ?? "" : "---").ToList() ?? new List<string>();
        (int Rung, LadderElement? Element, string? Address, bool IsDescription, bool IsEnd, Avalonia.Point At) Find(Func<string, bool> want)
        {
            foreach (var fn in VisibleProgram.Files.Select(f => f.Number).ToList())
            {
                if (fn != _file) { _file = fn; BuildTree(); RefreshCanvas(false); }
                Dispatcher.UIThread.RunJobs();
                foreach (var hp in _view.HitPoints().ToList())
                {
                    if (hp.Element is not Instruction || hp.Address is null || hp.IsDescription) continue;
                    _openRungMenu?.Close(); _openRungMenu = null;
                    _view.RightClickAt(hp.At);
                    if (_view.SelectedAddress == hp.Address && want(hp.Address) && Headers().Any(x => x.StartsWith("Goto DataTable", StringComparison.Ordinal))) { _openRungMenu?.Close(); return hp; }
                }
            }
            return default;
        }
        Ui.DialogOpened += d =>
        {
            Console.WriteLine("INFO: dialog '" + d.Title + "': " + d.Text.Replace("\n", " "));
            Dispatcher.UIThread.Post(() => { if (!d.Press("OK") && !d.Press("Toggle") && !d.Press("Yes")) d.Press(d.Buttons.FirstOrDefault() ?? "OK"); }, DispatcherPriority.Background);
        };
        try
        {
            await Settle(500);
            Ok("project is open", _doc is not null);
            if (_doc is null) { desktop.Shutdown(2); return; }

            var bit = Find(a => a == "B3:19/2");
            Ok("found B3:19/2 on the ladder", bit.Address == "B3:19/2", bit.Address);
            if (bit.Address is null) { desktop.Shutdown(2); return; }

            // ---- offline ----
            _openRungMenu = null;
            _view.RightClickAt(bit.At);
            await Settle(100);
            var h = Headers();
            Console.WriteLine("INFO: offline menu on B3:19/2: " + string.Join(" | ", h));
            int ti = h.IndexOf("Toggle Bit"), gi = h.FindIndex(x => x.StartsWith("Goto DataTable", StringComparison.Ordinal));
            Ok("offline: ladder operand menu on B3:19/2 includes Toggle Bit", ti >= 0);
            Ok("offline: Toggle Bit comes after Goto DataTable", ti > gi && gi >= 0, "goto " + gi + ", toggle " + ti);
            var tItem = _openRungMenu?.Items.OfType<MenuItem>().FirstOrDefault(m => (m.Header as string) == "Toggle Bit");
            Ok("offline: Toggle Bit is enabled", tItem is { IsEnabled: true });
            _openRungMenu?.Close();

            var op = LadderToggleBit.BitOperand("B3:19/2")!;
            bool before = LadderToggleBit.ProjectBit(_doc.Program, op)!.Value;
            var set = await ToggleBitFromLadder("B3:19/2");
            await Settle(100);
            bool after = LadderToggleBit.ProjectBit(_doc.Program, op)!.Value;
            Ok("offline: Toggle Bit flips B3:19/2 in the project data table", after != before && set == (after ? "1" : "0"), "B3:19/2 " + (before ? 1 : 0) + " -> " + (after ? 1 : 0) + "; " + _status.Text);
            _doc.Undo();
            Ok("offline: Undo restores B3:19/2", LadderToggleBit.ProjectBit(_doc.Program, op) == before);

            var word = Find(a => LadderToggleBit.BitOperand(a) is null && RsLogixMenus.DataFileKey(a) is not null);
            if (word.Address is not null)
            {
                _openRungMenu = null;
                _view.RightClickAt(word.At);
                await Settle(100);
                var hw = Headers();
                Console.WriteLine("INFO: menu on word operand " + word.Address + ": " + string.Join(" | ", hw));
                Ok("word operand " + word.Address + ": no Toggle Bit in the menu", !hw.Contains("Toggle Bit"));
                _openRungMenu?.Close();
            }
            else Ok("found a word operand on the ladder", false);

            var io = Find(a => a.StartsWith("O:", StringComparison.Ordinal) && LadderToggleBit.BitOperand(a) is not null);
            if (io.Address is not null)
            {
                _openRungMenu = null;
                _view.RightClickAt(io.At);
                await Settle(100);
                var hi = Headers();
                Console.WriteLine("INFO: menu on " + io.Address + ": " + string.Join(" | ", hi));
                Ok("output bit " + io.Address + ": Toggle Bit is offered and the force items are kept",
                    hi.Contains("Toggle Bit") && hi.Contains("Force On") && hi.Contains("Force Off") && hi.Contains("Remove Force"));
                _openRungMenu?.Close();
            }
            else Console.WriteLine("INFO: no output bit found on the ladder");

            // ---- online to a loopback emulator ----
            if (!string.IsNullOrWhiteSpace(plc))
            {
                var parts = plc.Split(':');
                if (parts[0] != "127.0.0.1") { Ok("online check target is loopback only", false, plc); desktop.Shutdown(1); return; }
                await GoOnlineQuiet(parts[0], int.Parse(parts[1]));
                for (int i = 0; i < 40 && !_monitor.IsOnline; i++) await Task.Delay(100);
                Ok("online to " + plc, _monitor.IsOnline, _status.Text);
                if (_monitor.IsOnline)
                {
                    await Settle(1500);
                    var bit2 = Find(a => a == "B3:19/2");
                    _openRungMenu = null;
                    _view.RightClickAt(bit2.At);
                    await Settle(100);
                    var ho = Headers();
                    Console.WriteLine("INFO: online menu on B3:19/2: " + string.Join(" | ", ho));
                    var tOn = _openRungMenu?.Items.OfType<MenuItem>().FirstOrDefault(m => (m.Header as string) == "Toggle Bit");
                    Ok("online: ladder operand menu on B3:19/2 includes Toggle Bit, enabled", tOn is { IsEnabled: true });
                    _openRungMenu?.Close();

                    bool? live0 = LadderToggleBit.CurrentBit(_doc.Program, _monitor.Live, op);
                    bool proj0 = LadderToggleBit.ProjectBit(_doc.Program, op)!.Value;
                    await ToggleBitFromLadder("B3:19/2");
                    await Settle(1500);
                    bool? live1 = LadderToggleBit.CurrentBit(_doc.Program, _monitor.Live, op);
                    Ok("online: Toggle Bit writes the inverted B3:19/2 to the emulator", live0 is bool a0 && live1 is bool a1 && a1 != a0,
                        "live " + live0 + " -> " + live1 + "; " + _status.Text);
                    Ok("online: the project data table is not changed by the online toggle", LadderToggleBit.ProjectBit(_doc.Program, op) == proj0);
                    await ToggleBitFromLadder("B3:19/2");
                    await Settle(1500);
                    bool? live2 = LadderToggleBit.CurrentBit(_doc.Program, _monitor.Live, op);
                    Ok("online: a second Toggle Bit puts B3:19/2 back", live2 == live0, "live " + live2);
                }
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine("FAIL: check threw  (" + ex + ")");
            fails.Add(ex.Message);
        }
        Console.WriteLine(fails.Count == 0 ? "toggle-bit-check: PASS" : "toggle-bit-check: " + fails.Count + " FAIL");
        desktop.Shutdown(fails.Count == 0 ? 0 : 1);
    }
}
