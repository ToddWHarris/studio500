// Copyright (c) Bartlow Enterprises Ltd. All rights reserved.
// Logic 1.8.1: real-window check that right-click opens a menu on every element type
// (rung number, every instruction body, every address label, description labels, branch legs, END rung) in every
// program file, offline and in a rung edit, and that Delete / Insert carry their key gestures.
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Input;
using Avalonia.Threading;
using Studio500.Ladder;

namespace Studio500.Desktop;

public sealed partial class MainWindow
{
    public async Task RunRungMenuCheckAsync(IClassicDesktopStyleApplicationLifetime desktop)
    {
        var fails = new List<string>();
        void Ok(string name, bool pass, string? detail = null)
        {
            Console.WriteLine((pass ? "PASS: " : "FAIL: ") + name + (string.IsNullOrWhiteSpace(detail) ? "" : "  (" + detail + ")"));
            if (!pass) fails.Add(name);
        }
        try
        {
            await Settle(400);
            Ok("project is open", _doc is not null);
            if (_doc is null) { desktop.Shutdown(2); return; }

            foreach (var (sc, want) in new[] { ("Del", Key.Delete), ("Ins", Key.Insert), ("Ctrl+Del", Key.Delete), ("Ctrl+X", Key.X), ("Ctrl+C", Key.C), ("Ctrl+V", Key.V) })
            {
                var g = SafeGesture(sc);
                Ok("shortcut '" + sc + "' parses to " + want, g is not null && g.Key == want, g?.ToString() ?? "null");
            }
            Ok("an unknown shortcut is dropped, not thrown", SafeGesture("Bogus+Key+Zz") is null);

            var kinds = new Dictionary<string, int>();
            int clicks = 0, opened = 0;
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var files = VisibleProgram.Files.Select(f => f.Number).ToList();
            foreach (var fn in files)
            {
                if (fn != _file) { _file = fn; BuildTree(); RefreshCanvas(false); }
                await Settle(60);
                foreach (var hp in _view.HitPoints().ToList())
                {
                    _openRungMenu?.Close();
                    _openRungMenu = null;
                    clicks++;
                    if (clicks % 50 == 0) Console.WriteLine("INFO: " + clicks + " clicks, " + sw.ElapsedMilliseconds + " ms");
                    string kind = "?";
                    try
                    {
                        _view.RightClickAt(hp.At);
                        // Classify by what the click really hit (overlapping hit boxes resolve like the mouse does).
                        var el = _view.SelectedElement;
                        bool isEnd = _view.Blocks.Any(b => b.Index == _view.SelectedRung && b.IsEnd);
                        bool operand = el is Instruction && !string.IsNullOrEmpty(_view.SelectedAddress) && !_view.SelectedDescription;
                        kind = isEnd ? "END rung" : el is null ? "rung number/body" : el is Branch ? "branch leg"
                            : _view.SelectedDescription ? "description" : operand ? "address " + ((Instruction)el).Mnemonic
                            : "body " + (el as Instruction)?.Mnemonic;
                        bool ok = _openRungMenu is not null && _openRungMenu.Items.Count > 0;
                        if (ok) { opened++; kinds[kind] = kinds.GetValueOrDefault(kind) + 1; }
                        else Ok("file " + fn + " rung " + hp.Rung + " " + kind + ": a menu opened", false);
                        if (ok && operand)
                        {
                            var del = _openRungMenu!.Items.OfType<MenuItem>().FirstOrDefault(m => (m.Header as string) == "Delete");
                            var ins = _openRungMenu!.Items.OfType<MenuItem>().FirstOrDefault(m => (m.Header as string) == "Insert");
                            if (del?.InputGesture?.Key != Key.Delete || ins?.InputGesture?.Key != Key.Insert)
                                Ok("file " + fn + " rung " + hp.Rung + " " + kind + ": Delete/Insert show Del/Ins", false);
                        }
                    }
                    catch (Exception ex) { Ok("file " + fn + " rung " + hp.Rung + " " + kind + ": no exception", false, ex.GetType().Name + ": " + ex.Message); }
                }
                await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
                Console.WriteLine("INFO: file " + fn + " done, " + clicks + " clicks so far, " + sw.ElapsedMilliseconds + " ms");
            }
            _openRungMenu?.Close();
            Ok("every right-click opened a menu", clicks > 0 && opened == clicks, opened + " of " + clicks);
            foreach (var k in kinds.OrderBy(k => k.Key)) Console.WriteLine("INFO: " + k.Key + " x" + k.Value);
            Ok("rung number, END rung and instruction body/address were all exercised",
                kinds.ContainsKey("rung number/body") && kinds.ContainsKey("END rung") && kinds.Keys.Any(k => k.StartsWith("address ")) && kinds.Keys.Any(k => k.StartsWith("body ")));
            if (!kinds.ContainsKey("branch leg")) Console.WriteLine("INFO: no branch leg hit boxes in this project");

            // In a rung edit too (Delete enabled), on the first rung with an addressed instruction.
            var target = _view.HitPoints().FirstOrDefault(h => h.Element is Instruction && h.Address is not null && !h.IsDescription);
            if (target.Element is not null)
            {
                _view.Select(target.Rung, target.Element);
                StartRungEdit();
                await Settle(150);
                var t2 = _view.HitPoints().FirstOrDefault(h => h.Rung == target.Rung && h.Element is Instruction && h.Address is not null && !h.IsDescription);
                _openRungMenu = null;
                _view.RightClickAt(t2.At);
                await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
                var del = _openRungMenu?.Items.OfType<MenuItem>().FirstOrDefault(m => (m.Header as string) == "Delete");
                Ok("in a rung edit, the instruction menu opens and Delete is enabled", del is not null && del.IsEnabled);
                _openRungMenu?.Close();
                CancelEdit();
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine("FAIL: check threw  (" + ex + ")");
            fails.Add(ex.Message);
        }
        Console.WriteLine(fails.Count == 0 ? "rung-menu-check: PASS" : "rung-menu-check: " + fails.Count + " FAIL");
        desktop.Shutdown(fails.Count == 0 ? 0 : 1);
    }
}
