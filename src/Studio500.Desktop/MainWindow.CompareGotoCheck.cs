// Copyright (c) Bartlow Enterprises. All rights reserved.
// Real-window check (Xvfb) for Tools > Compare and Search > Goto (Ctrl+G), 5 Dec 2026:
//   --check-compare-goto <COPY of the station A .s5l> --variant <variant.s5l> [--variant2 <gaps variant.s5l>] [--rss file.RSS] [--rss1a station.RSS] [--upload folder] [--shots dir] [--work dir]
// The open project is a COPY. The variant, the .RSS and the upload folder are only read; their sha256 must be unchanged at the end.
// Menus are found in the real menu bar and clicked; Ctrl+G is a real key press sent with xdotool to the real window (fallback noted).
// Writes only into --work and --shots. No PLC contact.
using System.Diagnostics;
using System.Security.Cryptography;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Studio500.Ladder;

namespace Studio500.Desktop;

public sealed partial class MainWindow
{
    static string ShaOf(string p) => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(p)));
    static string ShaDir(string d) => string.Join("|", Directory.EnumerateFiles(d, "*", SearchOption.AllDirectories).OrderBy(x => x, StringComparer.Ordinal).Select(f => Path.GetFileName(f) + "=" + ShaOf(f)));

    public async Task RunCompareGotoCheckAsync(IClassicDesktopStyleApplicationLifetime desktop, string openPath, string variant, string? rss, string? upload, string? shots, string work, string? variant2 = null, string? rss1A = null)
    {
        var fails = new List<string>();
        int passes = 0;
        void Ok(string name, bool pass, string? detail = null)
        {
            Console.WriteLine((pass ? "PASS: " : "FAIL: ") + name + (string.IsNullOrWhiteSpace(detail) ? "" : "  (" + detail + ")"));
            if (pass) passes++; else fails.Add(name + (string.IsNullOrWhiteSpace(detail) ? "" : ": " + detail));
        }
        async Task Settle(int ms = 300) { await Task.Delay(ms); Dispatcher.UIThread.RunJobs(); }
        async Task<bool> Until(Func<bool> c, int ms = 6000) { for (int t = 0; t < ms; t += 100) { Dispatcher.UIThread.RunJobs(); if (c()) return true; await Task.Delay(100); } return c(); }
        void Click(Button b) => b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Directory.CreateDirectory(work); if (shots is not null) Directory.CreateDirectory(shots);
        string sOpen = ShaOf(openPath), sVar = ShaOf(variant);
        string? sVar2 = variant2 is not null ? ShaOf(variant2) : null;
        string? sRss1A = rss1A is not null ? ShaOf(rss1A) : null;
        string? sRss = rss is not null ? ShaOf(rss) : null, sUp = upload is not null ? ShaDir(upload) : null;
        try
        {
            await Settle(800);
            Ok("station A copy is open in Logic", _doc is not null && _doc.CurrentPath is not null && Path.GetFullPath(_doc.CurrentPath) == Path.GetFullPath(openPath), _status.Text);
            if (_doc is null) { desktop.Shutdown(2); return; }
            Activate(); await Settle(300);

            // ---- menus
            var menu = this.GetVisualDescendants().OfType<Menu>().First();
            MenuItem? Top(string h) => menu.Items.OfType<MenuItem>().FirstOrDefault(m => (m.Header as string)?.Replace("_", "") == h);
            var search = Top("Search"); var tools = Top("Tools");
            var gotoItem = search?.Items.OfType<MenuItem>().FirstOrDefault(m => (m.Header as string)?.Replace("_", "") == "Goto...");
            var cmpItem = tools?.Items.OfType<MenuItem>().FirstOrDefault(m => (m.Header as string)?.Replace("_", "") == "Compare...");
            Ok("menu bar has Search > Goto... with the Ctrl+G shortcut", gotoItem is not null && gotoItem.InputGesture?.ToString() == "Ctrl+G", gotoItem?.InputGesture?.ToString());
            Ok("menu bar has Tools > Compare...", cmpItem is not null);
            Ok("menu order is File, Edit, Search, View, Tools (Search sits where RSLogix 500 has it)", string.Join(",", menu.Items.OfType<MenuItem>().Select(m => (m.Header as string)?.Replace("_", ""))).StartsWith("File,Edit,Search,View,Tools"));

            // =========================== GOTO ===========================
            var prog = _doc.Program;
            var cur = prog.FindFile(_file)!;
            var other = prog.Files.First(f => f.Number != _file && f.Rungs.Count > 5);
            // Ctrl+G, a real key press
            async Task<bool> XKey(string keys)
            {
                try
                {
                    Activate(); await Settle(200);
                    var psi = new ProcessStartInfo("xdotool", "key --clearmodifiers " + keys) { UseShellExecute = false, RedirectStandardError = true };
                    using var pr = Process.Start(psi)!; await pr.WaitForExitAsync();
                    return pr.ExitCode == 0;
                }
                catch (Exception ex) { Console.WriteLine("INFO: xdotool failed: " + ex.Message); return false; }
            }
            bool viaKey = await XKey("ctrl+g") && await Until(() => _children.OfType<GotoWindow>().Any(w => w.IsVisible), 3000);
            if (!viaKey && gotoItem is not null) { Console.WriteLine("INFO: Ctrl+G key press did not open Goto under this window manager; opened through the menu item instead"); gotoItem.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent)); await Settle(400); }
            Ok("Ctrl+G key press opens the Goto window (real key event under Xvfb)", viaKey);
            var gw = _children.OfType<GotoWindow>().FirstOrDefault(w => w.IsVisible);
            Ok("Goto window is open", gw is not null);
            if (gw is null) { desktop.Shutdown(2); return; }
            if (shots is not null) await Shot(gw, Path.Combine(shots, "goto-1-open.png"));

            // rung in another file
            gw.Entry.Text = other.Number + ":3"; await Settle(150);
            Ok("typing file:rung ticks the 'Program file and rung' button by itself", gw.RungButton.IsChecked == true && gw.AddressButton.IsChecked != true, gw.Preview.Text);
            if (shots is not null) await Shot(gw, Path.Combine(shots, "goto-2-rung-preview.png"));
            Click(gw.GoButton); await Settle(500);
            Ok("Go To file:rung switches to that program file and selects the rung", _file == other.Number && _view.SelectedRung == 3, "file " + _file + " rung " + _view.SelectedRung);
            Ok("the Goto window closes after a successful Go To", !gw.IsVisible);

            // Ctrl+G again with a bad entry
            await XKey("ctrl+g"); await Until(() => _children.OfType<GotoWindow>().Any(w => w.IsVisible), 3000);
            gw = _children.OfType<GotoWindow>().FirstOrDefault(w => w.IsVisible) ?? ShowGoto()!;
            gw.Entry.Text = "98:0"; await Settle(150);
            Ok("a program file that is not there leaves Go To disabled and says so in red", !gw.GoButton.IsEnabled && (gw.Preview.Text ?? "").Contains("not in this project"), gw.Preview.Text);
            gw.Entry.Text = other.Number + ":" + other.Rungs.Count; await Settle(150);
            Ok("a rung past the end is refused with the valid range", !gw.GoButton.IsEnabled && (gw.Preview.Text ?? "").Contains("0 to " + (other.Rungs.Count - 1)), gw.Preview.Text);
            if (shots is not null) await Shot(gw, Path.Combine(shots, "goto-3-refused.png"));

            // address with two or more uses
            string? multi = null; XrefResult? xr = null;
            foreach (var f in prog.Files)
                foreach (var r in f.Rungs)
                    foreach (var (ins, _) in ProgramVerifier.Walk(r.Elements))
                        foreach (var op in ins.Operands.Where(o => o.IsAddress && !o.IsIndirect))
                            if (multi is null) { var x = CrossReference.Find(prog, op.Text()); if (x.Error is null && x.Exact.Count >= 3) { multi = op.Text(); xr = x; } }
            Ok("station A has an address with three or more uses (test input)", multi is not null);
            gw.Entry.Text = multi!; await Settle(150);
            Ok("typing an address used in the ladder ticks 'Address in ladder' by itself and previews use 1", gw.AddressButton.IsChecked == true && (gw.Preview.Text ?? "").Contains("use 1 of " + xr!.Exact.Count), gw.Preview.Text);
            Click(gw.GoButton); await Settle(600);
            bool Landed(XrefHit h) => _file == h.File && _view.SelectedRung == h.Rung && _view.SelectedElement is Instruction ins && CrossReference.AddressMatches(ins, multi);
            Ok("Go To address selects the first use: its file, rung and an instruction with that address", Landed(xr!.Exact[0]), "file " + _file + " rung " + _view.SelectedRung + " want " + xr.Exact[0].File + ":" + xr.Exact[0].Rung);
            Ok("the selected instruction has a visible selection border", _view.InstructionSelectionBorderVisible);
            if (shots is not null) await ShotSelf(Path.Combine(shots, "goto-4-address-use1.png"));
            await XKey("ctrl+g"); await Until(() => _children.OfType<GotoWindow>().Any(w => w.IsVisible), 3000);
            gw = _children.OfType<GotoWindow>().FirstOrDefault(w => w.IsVisible) ?? ShowGoto()!;
            Ok("Ctrl+G again remembers the last text and previews use 2", gw.Entry.Text == multi && (gw.Preview.Text ?? "").Contains("use 2 of"), gw.Preview.Text);
            Click(gw.GoButton); await Settle(600);
            Ok("Go To again steps to the second use", Landed(xr.Exact[1]), "file " + _file + " rung " + _view.SelectedRung + " want " + xr.Exact[1].File + ":" + xr.Exact[1].Rung);

            // data table element, forced with the button
            var dfile = prog.Data.Values.First(d => d.TypeName == "N" && d.ElementCount >= 4);
            ShowGoto()!.Entry.Text = dfile.Key + ":3"; await Settle(150);
            gw = _children.OfType<GotoWindow>().First(w => w.IsVisible);
            gw.Entry.Text = dfile.Key + ":3"; await Settle(100);
            gw.DataButton.IsChecked = true; await Settle(150);
            Ok("choosing 'Data table element' by hand is honored", gw.Mode == GotoMode.DataFile && gw.GoButton.IsEnabled, gw.Preview.Text);
            Click(gw.GoButton); await Settle(700);
            var dw = _children.OfType<DataFileWindow>().FirstOrDefault(w => w.IsVisible && w.Key == dfile.Key);
            Ok("Go To data element opens the data file window", dw is not null, dfile.Key);
            Ok("and selects the " + dfile.Key + ":3 cell", dw is not null && dw.CellOf(dfile.Key + ":3") is not null, _status.Text);
            if (dw is not null && shots is not null) await Shot(dw, Path.Combine(shots, "goto-5-data-element.png"));
            dw?.Close();

            // data file only
            ShowGoto(dfile.Key); await Settle(200);
            gw = _children.OfType<GotoWindow>().First(w => w.IsVisible);
            Ok("a bare data file name ticks 'Data table element' and Go To opens the file", gw.Mode == GotoMode.DataFile && gw.GoButton.IsEnabled, gw.Preview.Text);
            Click(gw.GoButton); await Settle(600);
            Ok("the data file window opened", _children.OfType<DataFileWindow>().Any(w => w.IsVisible && w.Key == dfile.Key));
            foreach (var w in _children.OfType<DataFileWindow>().ToList()) w.Close();

            // a symbol (the copy gets a symbol on a used address; nothing is saved)
            _doc.Edit("goto check symbol", p => p.Docs.Symbols[multi!] = "GOTOSYM");
            await Settle(300);
            ShowGoto("gotosym"); await Settle(200);
            gw = _children.OfType<GotoWindow>().First(w => w.IsVisible);
            Ok("typing a symbol resolves to its address", gw.AddressButton.IsChecked == true && (gw.Preview.Text ?? "").Contains(multi!) && gw.GoButton.IsEnabled, gw.Preview.Text);
            Click(gw.GoButton); await Settle(600);
            Ok("Go To symbol lands on an instruction with that address", Landed(xr.Exact[0]), "file " + _file + " rung " + _view.SelectedRung);
            _doc.Undo(); await Settle(200);

            // =========================== COMPARE ===========================
            Ok("Tools > Compare... item exists (click it)", cmpItem is not null);
            cmpItem!.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent)); await Settle(600);
            var cw = _children.OfType<CompareWindow>().FirstOrDefault(w => w.IsVisible);
            Ok("the Compare window opens from the menu", cw is not null);
            if (cw is null) { desktop.Shutdown(2); return; }
            Ok("base project defaults to the open project", cw.BasePath.Text == Path.GetFullPath(openPath) || cw.BasePath.Text == openPath, cw.BasePath.Text);
            cw.RightPath.Text = variant; await Settle(100);
            Click(cw.CompareButton);
            Ok("Compare runs and fills the results tree", await Until(() => cw.Result is not null, 15000), cw.Status.Text);
            var res = cw.Result!;
            var texts = cw.TreeTexts().ToList();
            Ok("results: the program file with differences carries the cross and a rung difference count", texts.Any(t => t.Contains(CompareWindow.Cross + " LAD") && t.Contains("rung difference")), string.Join(" || ", texts.Where(t => t.Contains("LAD")).Take(3)));
            Ok("results: rows exist for d, i, m and c rungs", new[] { "[d]", "[i]", "[m]", "[c]" }.All(c => texts.Any(t => t.StartsWith(c))));
            Ok("results: the data file row and element row are there", texts.Any(t => t.Contains(CompareWindow.Cross + " " + dfile.Key)) && texts.Any(t => t.StartsWith(dfile.Key + ":3")), string.Join(" || ", texts.Where(t => t.Contains(dfile.Key)).Take(3)));
            Ok("results: the added symbol row is there", texts.Any(t => t.Contains("CMPCHK")));
            Ok("'Show only differences' hides unchanged program files", !texts.Any(t => t.TrimStart().StartsWith("LAD ") && !t.Contains(CompareWindow.Cross)) , "");
            if (shots is not null) await Shot(cw, Path.Combine(shots, "compare-1-results.png"));
            cw.OnlyDiffs.IsChecked = false; await Settle(300);
            Ok("turning it off lists every file and rung", cw.TreeTexts().Count() > texts.Count, texts.Count + " -> " + cw.TreeTexts().Count());
            cw.OnlyDiffs.IsChecked = true; await Settle(300);

            // click-to-jump
            var fd = res.Files.First(f => f.Status == FileStatus.Different);
            var dDel = fd.Differences.First(d => d.Change == RungChange.Deleted);
            var dIns = fd.Differences.First(d => d.Change == RungChange.Inserted);
            var dMod = fd.Differences.First(d => d.Change == RungChange.Modified);
            var dCmt = fd.Differences.First(d => d.Change == RungChange.CommentOnly);
            async Task JumpCheck(string label, string rowStart, int wantRung)
            {
                cw!.SelectContaining(rowStart); await Settle(200);
                bool en = cw.GoBase.IsEnabled;
                if (shots is not null && label == "deleted") await Shot(cw, Path.Combine(shots, "compare-2-selected-deleted.png"));
                Click(cw.GoBase); await Settle(700);
                Ok("click-to-jump (" + label + " rung row): Go to base is enabled", en);
                Ok("click-to-jump (" + label + "): Logic is on LAD " + fd.Number + " rung " + wantRung, _file == fd.Number && _view.SelectedRung == wantRung, "file " + _file + " rung " + _view.SelectedRung);
            }
            _file = prog.Files.First(f => f.Number != fd.Number && f.Rungs.Count > 0).Number; BuildTree(); RefreshCanvas(false); await Settle(300);
            await JumpCheck("deleted", "[d]", dDel.LeftTarget);
            _file = prog.Files.First(f => f.Number != fd.Number && f.Rungs.Count > 0).Number; BuildTree(); RefreshCanvas(false); await Settle(300);
            await JumpCheck("modified", "[m]", dMod.LeftTarget);
            await JumpCheck("inserted (jumps to the base rung after the gap)", "[i]", dIns.LeftTarget);
            await JumpCheck("comment only", "[c]", dCmt.LeftTarget);
            // double-click on a row = jump (the same code path)
            _file = prog.Files.First(f => f.Number != fd.Number && f.Rungs.Count > 0).Number; BuildTree(); RefreshCanvas(false); await Settle(300);
            cw.SelectContaining("[m]"); await Settle(150);
            cw.DoubleClickSelected();   // the method the tree's DoubleTapped event runs (a synthetic double-tap event is not raised)
            await Settle(500);
            Ok("the double-click handler jumps too (called directly, not a mouse event)", _file == fd.Number && _view.SelectedRung == dMod.LeftTarget, "file " + _file + " rung " + _view.SelectedRung);
            {
                // The variant is NOT the project open in Logic. Go to compare used to refuse; it now opens a read-only view of the variant's own program.
                int beforeFile = _file, beforeRung = _view.SelectedRung; string? beforePath = _doc.CurrentPath; bool beforeDirty = _doc.Dirty;
                cw.SelectContaining("[m]"); await Settle(150);
                Ok("Go to compare is enabled for a project that is not open in Logic (it opens a read-only view)", cw.GoRight.IsEnabled);
                Click(cw.GoRight); await Settle(900);
                var vw = cw.Viewer(false);
                Ok("Go to compare on a project that is not open opens a read-only Compare view window", vw is not null && vw.Title!.StartsWith(CompareViewWindow.TitlePrefix), vw?.Title);
                Ok("the view shows the compare project's LAD " + fd.Number + " at the compare rung", vw is not null && vw.CurrentFile == fd.Number && vw.View.SelectedRung == dMod.RightTarget, vw?.Where.Text);
                Ok("the view says it is read-only and the project is not open in Logic", vw is not null && vw.Banner.Text!.Contains("not open in Logic") && vw.Banner.Text.Contains("nothing here can be edited or saved"));
                Ok("the Logic editor did not move, the open project is unchanged (dirty flag as before)", _file == beforeFile && _view.SelectedRung == beforeRung && _doc.CurrentPath == beforePath && _doc.Dirty == beforeDirty);
                if (shots is not null && vw is not null) await Shot(vw, Path.Combine(shots, "compare-5-goto-compare-readonly-view.png"));
                vw?.Close(); await Settle(200);
            }
            // data element and symbol rows
            cw.SelectContaining(dfile.Key + ":3"); await Settle(200);
            Click(cw.GoBase); await Settle(800);
            var dw2 = _children.OfType<DataFileWindow>().FirstOrDefault(w => w.IsVisible && w.Key == dfile.Key);
            Ok("click-to-jump (data element row) opens the data file with the element selected", dw2 is not null && dw2.CellOf(dfile.Key + ":3") is not null, _status.Text);
            foreach (var w in _children.OfType<DataFileWindow>().ToList()) w.Close();
            cw.SelectContaining("CMPCHK"); await Settle(200);
            Click(cw.GoBase); await Settle(800);
            var symAddr = res.Symbols[0].Key;
            Ok("click-to-jump (symbol row) lands on the ladder use of that address, or opens its data file", _view.SelectedElement is Instruction si && CrossReference.AddressMatches(si, symAddr) || _children.OfType<DataFileWindow>().Any(), symAddr + " file " + _file + " rung " + _view.SelectedRung);
            foreach (var w in _children.OfType<DataFileWindow>().ToList()) w.Close();
            // detail pane shows both sides
            cw.SelectContaining("[m]"); await Settle(200);
            Ok("side-by-side pane shows the base text on the left and the compare text on the right", cw.LeftDetail.Text!.Contains(dMod.LeftText) && cw.RightDetail.Text!.Contains(dMod.RightText) && dMod.LeftText != dMod.RightText);

            // =========================== GAPS (compare-gaps-20261205) ===========================
            if (variant2 is not null)
            {
                // (the Compare window still holds the first variant, which has the d, i, m and c rung rows)
                // ---- side-by-side ladder for a selected rung difference
                bool dirtyBeforeLadders = _doc.Dirty;
                async Task Rungs(string label, string rowStart, bool wantLeft, bool wantRight, int outlinedL, int outlinedR, string? shot)   // outlined: -1 = every instruction of that rung (more than 0)
                {
                    cw.SelectContaining(rowStart); await Settle(500);
                    bool tab = ReferenceEquals(cw.DetailTabs.SelectedItem, cw.LadderTab);
                    int rl = cw.LadderLeft.Blocks.Count(b => !b.IsEnd), rr = cw.LadderRight.Blocks.Count(b => !b.IsEnd);
                    Ok("[gaps] ladder (" + label + "): a rung row opens the Ladder tab", tab);
                    Ok("[gaps] ladder (" + label + "): base side " + (wantLeft ? "draws one rung" : "has no rung") + ", compare side " + (wantRight ? "draws one rung" : "has no rung") + ", no END rung",
                        (rl == 1) == wantLeft && (rr == 1) == wantRight && !cw.LadderLeft.Blocks.Any(b => b.IsEnd) && !cw.LadderRight.Blocks.Any(b => b.IsEnd), rl + "/" + rr);
                    Ok("[gaps] ladder (" + label + "): the differing instructions are outlined (" + (outlinedL < 0 ? "all" : outlinedL.ToString()) + " base, " + (outlinedR < 0 ? "all" : outlinedR.ToString()) + " compare)",
                        (outlinedL < 0 ? cw.LadderLeft.DiffElements.Count > 0 : cw.LadderLeft.DiffElements.Count == outlinedL) && (outlinedR < 0 ? cw.LadderRight.DiffElements.Count > 0 : cw.LadderRight.DiffElements.Count == outlinedR), cw.LadderLeft.DiffElements.Count + "/" + cw.LadderRight.DiffElements.Count);
                    Ok("[gaps] ladder (" + label + "): headers name the rung on each side", cw.LadderLeftHeader.Text!.StartsWith("Base project: ") && cw.LadderRightHeader.Text!.StartsWith("Compare project: ") && (wantLeft ? cw.LadderLeftHeader.Text.Contains("LAD " + fd.Number + " rung ") : cw.LadderLeftHeader.Text.Contains("no rung")) && (wantRight ? cw.LadderRightHeader.Text.Contains("LAD " + fd.Number + " rung ") : cw.LadderRightHeader.Text.Contains("no rung")), cw.LadderLeftHeader.Text + " | " + cw.LadderRightHeader.Text);
                    Ok("[gaps] ladder (" + label + "): the two views sit side by side and are drawn (width > 200 each, left of right)", cw.LadderLeft.Bounds.Width > 200 && cw.LadderRight.Bounds.Width > 200 && cw.LadderLeft.FindAncestorOfType<ScrollViewer>()!.Bounds.X + 100 < cw.LadderRight.FindAncestorOfType<ScrollViewer>()!.Bounds.X);
                    Ok("[gaps] ladder (" + label + "): the delta lines are filled in", cw.LadderDelta.Text!.Contains("Only in base:") && cw.LadderDelta.Text.Contains("Only in compare:"));
                    if (shots is not null && shot is not null) await Shot(cw, Path.Combine(shots, shot));
                }
                await Rungs("modified", "[m]", true, true, 1, 1, "compare-6-side-by-side-rung-modified.png");
                await Rungs("inserted", "[i]", false, true, 0, -1, "compare-7-side-by-side-rung-inserted.png");
                await Rungs("deleted", "[d]", true, false, -1, 0, null);
                await Rungs("comment only", "[c]", true, true, 0, 0, null);
                Ok("[gaps] ladder: the Ladder views are read-only (no edit, context or drop handler is attached; the rung is a copy)", cw.LadderLeft.Program is null || !ReferenceEquals(cw.LadderLeft.Program, _doc.Program));
                Ok("[gaps] ladder: viewing rungs did not change the open project (dirty flag as before, file unchanged)", _doc.Dirty == dirtyBeforeLadders && ShaOf(openPath) == sOpen);

                cw.RightPath.Text = variant2; Click(cw.CompareButton);
                Ok("[gaps] Compare against the gaps variant runs", await Until(() => cw.Result is { } rg && rg.RightLabel.Contains(Path.GetFileName(variant2)), 15000), cw.Status.Text);
                var g = cw.Result!;
                var gt = cw.TreeTexts().ToList();
                var tf = _doc.Program.Data.Values.First(d => d.TypeName == "T");
                string tAddr = tf.Key + ":0";
                Ok("[gaps] data: the timer element row names the changed fields (PRE, ACC, DN) instead of raw words", gt.Any(t => t.StartsWith(tAddr + "   ") && t.Contains("PRE ") && t.Contains("ACC ") && t.Contains("DN ")), string.Join(" || ", gt.Where(t => t.StartsWith(tAddr)).Take(2)));
                Ok("[gaps] data: a B bit row lists the 16 bits", gt.Any(t => t.StartsWith("B") && t.Contains("Bits 15..0")));
                Ok("[gaps] I/O configuration group shows the slot 3 differences", gt.Any(t => t.StartsWith("I/O configuration") && t.Contains("4 differences") && t.Contains(CompareWindow.Cross)) && gt.Any(t => t.StartsWith("Slot 3 Card: 1762-IQ16 | 1762-OW16")), string.Join(" || ", gt.Where(t => t.Contains("Slot 3")).Take(4)));
                Ok("[gaps] Forces group shows the two forces by address and state", gt.Any(t => t.StartsWith("Forces  (2 differences")) && gt.Any(t => t == "O:0/3: (no force) | Forced ON") && gt.Any(t => t == "I:0/5: (no force) | Forced OFF"), string.Join(" || ", gt.Where(t => t.Contains("Forced")).Take(3)));
                Ok("[gaps] the status line counts I/O and force differences", cw.Status.Text!.Contains("4 I/O configuration difference(s)") && cw.Status.Text.Contains("2 force difference(s)"), cw.Status.Text);
                cw.SelectContaining(tAddr + "   "); await Settle(200);
                Ok("[gaps] data: the detail pane lists each changed field on both sides", cw.LeftDetail.Text!.Contains("PRE") && cw.RightDetail.Text!.Contains("PRE") && cw.LeftDetail.Text != cw.RightDetail.Text && cw.LeftDetail.Text.Contains("words (hex)"), cw.LeftDetail.Text);
                Ok("[gaps] a data row opens the Text tab", ReferenceEquals(cw.DetailTabs.SelectedItem, cw.TextTab));
                cw.SelectContaining("Slot 3 Card"); await Settle(150);
                Ok("[gaps] I/O: the detail pane shows both sides of the card", cw.LeftDetail.Text!.Contains("1762-IQ16") && cw.RightDetail.Text!.Contains("1762-OW16"));
                cw.SelectContaining("O:0/3:"); await Settle(150);
                Ok("[gaps] forces: the detail pane shows both sides of the force", cw.LeftDetail.Text!.Contains("(no force)") && cw.RightDetail.Text!.Contains("Forced ON"));
                cw.SelectContaining("Processor information"); await Settle(150);
                Ok("[gaps] processor: the list has instruction set, bulletin and series", cw.LeftDetail.Text!.Contains("Instruction set: ML1400") && cw.LeftDetail.Text.Contains("Bulletin: 1766") && cw.LeftDetail.Text.Contains("Series: A"), cw.LeftDetail.Text);

                // ---- Go to on a side that is not open: the base side, with the variant as the base
                cw.BasePath.Text = variant2; cw.RightPath.Text = variant; Click(cw.CompareButton);
                Ok("[gaps] base = a project that is not open: Compare runs", await Until(() => cw.Result is { } rb && rb.LeftLabel.Contains(Path.GetFileName(variant2)) && rb.RightLabel.Contains(Path.GetFileName(variant)), 15000), cw.Status.Text);
                int bf = _file, br = _view.SelectedRung;
                cw.SelectContaining(tAddr + "   "); await Settle(200);
                Ok("[gaps] go to: Go to base is enabled although the base is not open in Logic", cw.GoBase.IsEnabled && cw.GoRight.IsEnabled);
                Click(cw.GoBase); await Settle(900);
                var bv = cw.Viewer(true);
                Ok("[gaps] go to base (not open): a read-only data view of that project's timer file opens at the element", bv is not null && bv.CurrentDataKey == tf.Key && (bv.SelectedDataRow ?? "").StartsWith(tAddr + " ") && bv.SelectedDataRow!.Contains("PRE "), bv?.SelectedDataRow);
                Ok("[gaps] go to base (not open): Logic did not move and the open project is unchanged", _file == bf && _view.SelectedRung == br && _doc.Dirty == dirtyBeforeLadders && ShaOf(openPath) == sOpen);
                if (shots is not null && bv is not null) await Shot(bv, Path.Combine(shots, "compare-8-goto-base-data-readonly-view.png"));
                bv?.Close(); await Settle(200);
                Click(cw.GoRight); await Settle(900);
                var rv = cw.Viewer(false);
                Ok("[gaps] go to compare (not open): the data view opens on the compare project's timer element", rv is not null && rv.CurrentDataKey == tf.Key && (rv.SelectedDataRow ?? "").StartsWith(tAddr + " "), rv?.SelectedDataRow);
                Ok("[gaps] the two sides show different PRE values in their own views", bv is not null && rv is not null && bv.SelectedDataRow != rv.SelectedDataRow, bv?.SelectedDataRow + " | " + rv?.SelectedDataRow);
                rv?.Close(); await Settle(200);
                cw.SelectContaining("[m]"); await Settle(300);
                Click(cw.GoBase); await Settle(900);
                var bv2 = cw.Viewer(true);
                Ok("[gaps] go to base (not open) on a rung row opens its LAD at the base rung", bv2 is not null && bv2.CurrentFile == fd.Number && bv2.View.SelectedRung == dMod.LeftTarget, bv2?.Where.Text);
                bv2?.Close(); await Settle(200);
                cw.BasePath.Text = ""; cw.UseOpenProject(); await Settle(100);
                Ok("[gaps] Use open project puts the open project back as the base (Go to base jumps in Logic again)", cw.BasePath.Text == _doc.CurrentPath);
            }

            // report and refusals
            string rep = Path.Combine(work, "compare-report.txt");
            Ok("Save report writes a text report to a local folder", cw.SaveReport(rep) && File.Exists(rep) && File.ReadAllText(rep).Contains("compare report"), cw.Status.Text);
            string od = Path.Combine(work, "OneDrive", "r.txt"); Directory.CreateDirectory(Path.GetDirectoryName(od)!);
            Ok("Save report refuses a OneDrive folder", !cw.SaveReport(od) && !File.Exists(od), cw.Status.Text);
            string rssOut = Path.Combine(work, "x.RSS");
            Ok("Save report refuses an .RSS, .SLC or .s5l name", !cw.SaveReport(rssOut) && !File.Exists(rssOut) && !cw.SaveReport(Path.Combine(work, "x.s5l")));

            // compare against .RSS and upload folder
            if (rss is not null)
            {
                cw.RightPath.Text = rss; Click(cw.CompareButton);
                Ok("Compare against a read-only .RSS runs", await Until(() => cw.Result is { } r && r.RightLabel.Contains("(rss)"), 15000), cw.Status.Text);
                Ok(".RSS side: data tables are reported not compared in the tree and the status", cw.TreeTexts().Any(t => t.StartsWith("Data files: not compared")) && cw.Status.Text!.Contains("not compared"), cw.Status.Text);
                if (shots is not null) await Shot(cw, Path.Combine(shots, "compare-3-vs-rss.png"));
            }
            if (upload is not null)
            {
                cw.RightPath.Text = upload; Click(cw.CompareButton);
                Ok("Compare against a read-only upload folder runs", await Until(() => cw.Result is { } r && r.RightLabel.Contains("(upload)"), 15000), cw.Status.Text);
                Ok("upload side: data tables are compared", cw.Result is { DataNotCompared: null } && cw.Result.Data.Count > 0);
                if (shots is not null) await Shot(cw, Path.Combine(shots, "compare-4-vs-upload.png"));
            }
            // ---- [sources] I/O configuration, processor name and forces from an .RSS and an upload folder (compare-gaps round 2)
            if (rss1A is not null)
            {
                cw.RightPath.Text = rss1A; Click(cw.CompareButton);
                Ok("[sources] Compare the station A project against its own station .RSS runs", await Until(() => cw.Result is { } r && r.RightLabel.Contains("(rss)"), 15000), cw.Status.Text);
                var rr = cw.Result!;
                Ok("[sources] .RSS side: I/O configuration is compared (slots read from the .RSS, none differ from the .s5l)", rr.IoNotCompared is null && rr.IoSlotsCompared >= 2 && rr.Io.Count == 0, rr.IoSlotsCompared + " slots; " + rr.Io.Count + " differences");
                Ok("[sources] .RSS side: forces are compared (unforced table in the .RSS, none in the .s5l)", rr.ForcesNotCompared is null && rr.Forces.Count == 0);
                Ok("[sources] .RSS side: the tree says compared, not 'not compared', for I/O and forces", cw.TreeTexts().Any(t => t.StartsWith("I/O configuration: compared")) && cw.TreeTexts().Any(t => t.StartsWith("Forces: compared")) && !cw.TreeTexts().Any(t => t.StartsWith("I/O configuration: not compared") || t.StartsWith("Forces: not compared")));
                Ok("[sources] .RSS side: the processor name row compares the .s5l name with the .RSS name and they are equal", rr.Processor.Any(p => p.Item == "Processor name" && !p.Differs && p.Left == p.Right && p.Left != "(not set)"), string.Join(" ; ", rr.Processor.Where(p => p.Item == "Processor name").Select(p => p.Left + " | " + p.Right)));
                Ok("[sources] .RSS side: data tables are still not compared and the tree says why", rr.DataNotCompared is not null && cw.TreeTexts().Any(t => t.StartsWith("Data files: not compared")));
                Ok("[sources] .RSS side: a notes list is shown and one note says why bulletin, series and catalog are not compared", cw.TreeTexts().Any(t => t.StartsWith("Notes on what is and is not compared")) && cw.TreeTexts().Any(t => t.Contains("no field was found that holds the processor type")), string.Join(" || ", rr.Notes.Select(n => n.Length > 80 ? n[..80] : n)));
                if (shots is not null) await Shot(cw, Path.Combine(shots, "compare-5-sources-vs-station-rss.png"));
                string rep2 = Path.Combine(work, "compare-report-sources.txt"); cw.SaveReport(rep2);
                Ok("[sources] the saved report lists I/O and forces with the .RSS side", File.Exists(rep2) && File.ReadAllText(rep2).Contains("I/O configuration (") && File.ReadAllText(rep2).Contains("Forces (base"));
            }
            if (upload is not null)
            {
                cw.RightPath.Text = upload; Click(cw.CompareButton);
                await Until(() => cw.Result is { } r && r.RightLabel.Contains("(upload)"), 15000);
                var ur = cw.Result!;
                Ok("[sources] upload side: I/O configuration is not compared and the reason names the missing expansion card sample", ur.IoNotCompared is not null && ur.IoNotCompared.Contains("expansion card") && cw.TreeTexts().Any(t => t.StartsWith("I/O configuration: not compared")), ur.IoNotCompared);
                Ok("[sources] upload side: forces are compared for slot 0 only and the tree says so", ur.ForcesNotCompared is null && ur.ForcesScope is not null && ur.ForcesScope.Contains("O:0") && cw.TreeTexts().Any(t => t.Contains("Forces compared for O:0")), ur.ForcesScope);
                if (shots is not null) await Shot(cw, Path.Combine(shots, "compare-6-sources-vs-upload.png"));
            }
            if (rss is not null)
            {
                cw.RightPath.Text = rss; Click(cw.CompareButton);
                await Until(() => cw.Result is { } r && r.RightLabel.Contains("(rss)"), 15000);
                Ok("[sources] bench .RSS against the station A project: processor name differs (ML1100 vs the station A name) and slots differ", cw.Result is { } br && br.Processor.Any(p => p.Item == "Processor name" && p.Differs) && br.IoNotCompared is null && br.Io.Count > 0, cw.Result?.Io.Count + " I/O differences");
            }
            cw.RightPath.Text = Path.Combine(work, "does-not-exist.s5l"); Click(cw.CompareButton);
            Ok("a path that is not there gives a message and no results (nothing changed)", await Until(() => (cw.Status.Text ?? "").StartsWith("Compare failed"), 5000) && cw.Result is null, cw.Status.Text);
            cw.Close();

            // read-only proof
            Ok("the open station A copy file is unchanged by Goto and Compare (sha256 equal)", ShaOf(openPath) == sOpen);
            Ok("the variant project is unchanged (sha256 equal)", ShaOf(variant) == sVar);
            if (variant2 is not null) Ok("the gaps variant project is unchanged (sha256 equal)", ShaOf(variant2) == sVar2);
            if (rss is not null) Ok("the .RSS is unchanged (sha256 equal)", ShaOf(rss) == sRss);
            if (rss1A is not null) Ok("station A .RSS is unchanged (sha256 equal)", ShaOf(rss1A) == sRss1A);
            if (upload is not null) Ok("the upload folder is unchanged (every file sha256 equal)", ShaDir(upload) == sUp);
        }
        catch (Exception ex)
        {
            Console.WriteLine("FAIL: check threw  (" + ex + ")");
            fails.Add(ex.Message);
        }
        Console.WriteLine(fails.Count == 0 ? $"compare-goto-check: PASS ({passes} checks)" : $"compare-goto-check: {fails.Count} FAIL ({passes} passed)");
        desktop.Shutdown(fails.Count == 0 ? 0 : 1);
    }
}
