// Copyright (c) Bartlow Enterprises Ltd. All rights reserved.
// Logic 1.12.1: real-window force check against a running emulator (EMU1). Offline: Force Table status line is
// short (no capture or frame notes), ladder right-click Force On / Force Off / Remove Force edit the project table and the
// ladder shows the force. Online: Force On, Force Off, Remove Force and Remove All Forces reach the emulator, the PLC
// force table read (0F A2) shows each one in the Force Table and on the ladder. Enable / Disable Forces are greyed
// (MicroLogix 1100/1400, as in RSLogix) and 0F 41 is never sent. Message boxes are answered through Ui.OpenDialogs.
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Threading;
using Studio500.Core.Plc;
using Studio500.Ladder;

namespace Studio500.Desktop;

public sealed partial class MainWindow
{
    public async Task RunForceCheckAsync(IClassicDesktopStyleApplicationLifetime desktop, string plc, string? shotDir)
    {
        var fails = new List<string>();
        void Ok(string name, bool pass, string? detail = null)
        {
            Console.WriteLine((pass ? "PASS: " : "FAIL: ") + name + (string.IsNullOrWhiteSpace(detail) ? "" : "  (" + detail + ")"));
            if (!pass) fails.Add(name);
        }
        var seen = new List<Ui.OpenDialog>();
        string answer = "OK";
        void OnDialog(Ui.OpenDialog d)
        {
            seen.Add(d);
            Console.WriteLine("INFO: dialog '" + d.Title + "': " + d.Text.Replace("\n", " "));
            Dispatcher.UIThread.Post(() => { if (!d.Press(answer)) d.Press(d.Buttons.FirstOrDefault() ?? "OK"); }, DispatcherPriority.Background);
        }
        Ui.DialogOpened += OnDialog;
        static bool Clean(string s) => !(s.Contains("capture 2026", StringComparison.OrdinalIgnoreCase) || s.Contains("frame", StringComparison.OrdinalIgnoreCase)
            || s.Contains("0F ", StringComparison.Ordinal) || s.Contains("PCCC", StringComparison.Ordinal) || s.Contains('\u2014'));
        async Task WaitRead(int ms = 6000)
        {
            int n = 0; void H() => n++;
            ForcesRead += H;
            MaybeReadForces(now: true);
            var sw = System.Diagnostics.Stopwatch.StartNew();
            while (n == 0 && sw.ElapsedMilliseconds < ms) await Task.Delay(50);
            ForcesRead -= H;
            await Task.Delay(100);
        }
        try
        {
            await Task.Delay(400);
            Ok("project is open", _doc is not null);
            if (_doc is null) { desktop.Shutdown(2); return; }
            Instruction? ote = null;
            IEnumerable<Instruction> Walk(IEnumerable<LadderElement> els) => els.SelectMany(e => e is Instruction i ? new[] { i } : e is Branch b ? b.Legs.SelectMany(Walk) : Array.Empty<Instruction>());
            foreach (var f in _doc.Program.Files)
                foreach (var r in f.Rungs)
                    ote ??= Walk(r.Elements).FirstOrDefault(i => i.Operands.Any(o => ForceTable.IoBit(o) is { Io: 'O', Slot: 0 }));
            int oteFile = -1, oteRung = -1;
            foreach (var f in _doc.Program.Files)
                for (int ri = 0; ri < f.Rungs.Count && oteRung < 0; ri++)
                    if (ote is not null && Walk(f.Rungs[ri].Elements).Contains(ote)) { oteFile = f.Number; oteRung = ri; }
            Ok("program has an O:0 bit instruction", ote is not null, ote is null ? null : ote.Mnemonic + " " + ote.Operands[0].Text());
            if (ote is null) { desktop.Shutdown(2); return; }
            string oAddr = ote.Operands.First(o => ForceTable.IoBit(o) is not null).Text();
            var ob = ForceTable.IoBit(SlcFormat.ParseOperand(oAddr))!.Value;

            // ---- Offline ----
            var fw = NewForceWindow('I'); _children.Add(fw); fw.Show(this); await Task.Delay(300);
            Ok("offline Force Table status line is short and plain", fw.StatusText.StartsWith("Offline. Forces", StringComparison.Ordinal) && fw.StatusText.Length < 90 && Clean(fw.StatusText), fw.StatusText);
            var texts = AllText(fw);
            Ok("Force Table shows the RSLogix caution", texts.Any(t => t == "Important: " + ForceTable.HelpWarning));
            Ok("Force Table has no capture or frame notes anywhere", texts.All(Clean), string.Join(" | ", texts.Where(t => !Clean(t))));
            fw.Close(); await Task.Delay(150);

            var items = ForceMenuItems(oAddr).ToList();
            Ok("right-click an O: bit offers Force On, Force Off, Remove Force", items.Select(i => i.Header?.ToString()).SequenceEqual(new[] { "Force On", "Force Off", "Remove Force" }));
            Ok("Remove Force is greyed when the bit is not forced", items.Count == 3 && !items[2].IsEnabled && items[0].IsEnabled);
            Ok("no force items on a B3 bit", !ForceMenuItems("B3:0/1").Any());
            await ForceFromLadder(oAddr, '1');
            Ok("offline Force On puts 1 in the project force table", ForceTable.Cell(_doc.Program, 'O', 0, ob.Word, ob.Bit) == '1');
            Ok("ladder shows Forced On (offline)", ForceStateOf(ote) == '1');
            if (shotDir is not null) { JumpToRung(oteFile, oteRung, 0, oAddr); await Task.Delay(400); await ShotSelf(Path.Combine(shotDir, "pl1-offline-forced-on.png")); }
            await ForceFromLadder(oAddr, '0');
            Ok("offline Force Off puts 0 in the project force table", ForceTable.Cell(_doc.Program, 'O', 0, ob.Word, ob.Bit) == '0' && ForceStateOf(ote) == '0');
            await ForceFromLadder(oAddr, '.');
            Ok("offline Remove Force clears it", ForceTable.Cell(_doc.Program, 'O', 0, ob.Word, ob.Bit) == '.' && ForceStateOf(ote) is null);

            // ---- Online to the emulator ----
            var parts = plc.Split(':');
            await GoOnlineQuiet(parts[0], int.Parse(parts[1]));
            for (int i = 0; i < 40 && !_monitor.IsOnline; i++) await Task.Delay(100);
            Ok("online to " + plc, _monitor.IsOnline, _status.Text);
            if (!_monitor.IsOnline) { desktop.Shutdown(1); return; }
            Ok("target is the emulator (EMU1)", ClearProcessorMemory.IsEmu1(_monitor.Identity), _monitor.Identity?.ToString());
            await WaitRead();
            Ok("PLC force table read over 0F A2", PlcForceTable is not null, PlcForcesError);

            int before = seen.Count;
            await ForceFromLadder(oAddr, '1');
            await WaitRead();
            Ok("online Force On asked with the caution", seen.Skip(before).Any(d => d.Text.Contains(ForceTable.HelpWarning)), string.Join(" | ", seen.Skip(before).Select(d => d.Title)));
            Ok("online Force On reached the emulator (read back 1)", PlcForceTable?.Cell('O', ob.Word, ob.Bit) == '1', PlcForcesError);
            Ok("ladder shows Forced On (online)", ForceStateOf(ote) == '1');
            for (int i = 0; i < 30 && _monitor.Live.ForcesInstalled != true; i++) await Task.Delay(100);
            ApplyLive(); UpdateChrome(); await Task.Delay(100);
            Ok("online bar shows Forces Installed / Forces Enabled", _chrome.ForcesReadout == "Forces Installed / Forces Enabled", _chrome.ForcesReadout);
            fw = NewForceWindow('O'); _children.Add(fw); fw.Show(this); await Task.Delay(300); fw.Refresh();
            Ok("online Force Table has slot 0 rows and shows the PLC force", fw.Shown?.Cell('O', ob.Word, ob.Bit) == '1' && fw.RowCount > 0, "rows " + fw.RowCount);
            Ok("online Force Table status line", fw.StatusText == "Online. Forces Installed / Forces Enabled", fw.StatusText);
            if (shotDir is not null) { await Task.Delay(200); await Shot(fw, Path.Combine(shotDir, "pl1-online-force-table.png")); JumpToRung(oteFile, oteRung, 0, oAddr); await Task.Delay(400); await ShotSelf(Path.Combine(shotDir, "pl1-online-forced-on.png")); }

            await ForceFromLadder(oAddr, '0');
            await WaitRead();
            Ok("online Force Off reached the emulator (read back 0)", PlcForceTable?.Cell('O', ob.Word, ob.Bit) == '0');
            Ok("ladder shows Forced Off (online)", ForceStateOf(ote) == '0');
            await ForceFromLadder(oAddr, '.');
            await WaitRead();
            Ok("online Remove Force reached the emulator (read back no force)", PlcForceTable?.Cell('O', ob.Word, ob.Bit) == '.' && ForceStateOf(ote) is null);

            // I:0/3 through the same path the Force Table uses, then Remove All.
            Ok("Force Table entry I:0/3 = 1 sent", await _writes.ForceOnline(this, _monitor, 'I', 0, 0, 3, "1"));
            await ForceFromLadder(oAddr, '1');
            await WaitRead();
            Ok("I:0/3 and the O bit both read back forced", PlcForceTable?.Cell('I', 0, 3) == '1' && PlcForceTable?.Cell('O', ob.Word, ob.Bit) == '1');
            fw.Refresh(); await Task.Delay(100);
            answer = "Yes";
            Ok("Remove All Forces sent", await _writes.RemoveAllForcesOnline(this, _monitor));
            answer = "OK";
            await WaitRead();
            Ok("after Remove All nothing reads back forced", PlcForceTable is { Any: false });
            for (int i = 0; i < 30 && _monitor.Live.ForcesInstalled != false; i++) await Task.Delay(100);
            ApplyLive(); UpdateChrome(); fw.Refresh(); await Task.Delay(100);
            Ok("online bar back to No Forces", _chrome.ForcesReadout.StartsWith("No Forces", StringComparison.Ordinal), _chrome.ForcesReadout);
            Ok("online Force Table status back to No Forces", fw.StatusText.EndsWith("No Forces", StringComparison.Ordinal), fw.StatusText);
            fw.Close();

            before = seen.Count;
            var drop = _chrome.ForcesDropForCheck().OfType<MenuItem>().ToList();
            Ok("Enable Forces and Disable Forces are greyed, with the RSLogix-family tooltip",
                drop.Count == 3 && !drop[0].IsEnabled && !drop[1].IsEnabled
                && drop[0].Header?.ToString() == "Enable Forces" && drop[1].Header?.ToString() == "Disable Forces"
                && ToolTip.GetTip(drop[0]) as string == ForceTable.EnableDisableUnavailable
                && ToolTip.GetTip(drop[1]) as string == ForceTable.EnableDisableUnavailable,
                string.Join(",", drop.Select(m => m.Header + "=" + m.IsEnabled + " tip=" + ToolTip.GetTip(m))));
            answer = "OK";
            bool disabled = await _writes.DisableForcesOnline(this, _monitor);
            var said = seen.Skip(before).ToList();
            Ok("Disable Forces is not sent and says it is not available on 1100/1400",
                disabled == false && said.Any(d => d.Text == PlcForces.EnableDisableUnavailable)
                && said.All(d => !d.Text.Contains("Disable forces in the processor?", StringComparison.Ordinal)),
                (disabled ? "SENT" : "not sent") + " | " + string.Join(" | ", said.Select(d => d.Text)));
            Ok("every force message is plain (no frame notes, no em dash)", seen.All(d => Clean(d.Text)), string.Join(" | ", seen.Where(d => !Clean(d.Text)).Select(d => d.Text)));
            GoOffline();
            await Task.Delay(200);
        }
        catch (Exception ex) { Ok("no exception", false, ex.ToString()); }
        finally { Ui.DialogOpened -= OnDialog; }
        Console.WriteLine(fails.Count == 0 ? "RESULT: PASS" : "RESULT: FAIL (" + fails.Count + ")");
        desktop.Shutdown(fails.Count == 0 ? 0 : 1);
    }

    static List<string> AllText(Window w) => Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(w).OfType<TextBlock>().Select(t => t.Text ?? "").Where(t => t.Length > 0)
        .Concat(Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(w).OfType<Control>().Select(c => ToolTip.GetTip(c) as string ?? "").Where(t => t.Length > 0)).ToList();
}
