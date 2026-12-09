// Copyright (c) Bartlow Enterprises. All rights reserved.
// Real-window box check for the 5 Dec 2026 work (--check-dtm <project> [--shots DIR]): Search Find All and Find Next jump,
// Replace (check, apply, one Undo), data file Columns and Usage with an offline cell edit (then Undo), and the Force List.
// Offline only. Nothing is saved; the project file is never written. Addresses come from the opened program.
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Threading;
using Studio500.Ladder;

namespace Studio500.Desktop;

public sealed partial class MainWindow
{
    public async Task RunDtmCheckAsync(IClassicDesktopStyleApplicationLifetime desktop, string? shots)
    {
        int fails = 0;
        void Ok(string name, bool pass, string? detail = null)
        {
            Console.WriteLine((pass ? "PASS: " : "FAIL: ") + name + (string.IsNullOrWhiteSpace(detail) ? "" : "  (" + detail + ")"));
            if (!pass) fails++;
        }
        async Task Settle(int ms = 300) { await Task.Delay(ms); Dispatcher.UIThread.RunJobs(); }
        async Task Snap(Avalonia.Controls.Window w, string name) { if (shots is null) return; Directory.CreateDirectory(shots); await Shot(w, Path.Combine(shots, name)); }
        try
        {
            await Settle(500);
            if (_doc is null) { Ok("project is open", false); desktop.Shutdown(2); return; }
            var src = _doc.Program.Source;
            string? sha0 = File.Exists(src) ? Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(src))) : null;
            var p = VisibleProgram;
            var pick = p.Files.SelectMany(f => f.Rungs.SelectMany(r => ProgramVerifier.Walk(r.Elements).Select(x => x.Ins)))
                .Where(i => i.Mnemonic == "XIC" && i.Operands.Count == 1 && i.Operands[0] is { IsAddress: true, IsIndirect: false, FileType: 'B', Bit: not null })
                .Select(i => i.Operands[0].Text()).FirstOrDefault();
            Ok("program has an XIC on a B bit to search for", pick is not null, pick);
            if (pick is null) { desktop.Shutdown(1); return; }

            // Find
            var fw = ShowFindReplace(false);
            await Settle();
            fw.FindBox.Text = pick;
            var r = fw.FindAll();
            await Settle();
            int want = FindReplace.Find(p, pick, FindScope.All).Hits.Count;
            Ok($"Find window: Find All {pick} lists {want} rows", r is { Ok: true } && r.Hits.Count == want && want > 0, fw.LastMessage);
            await Snap(fw, "dtm-1-find-all.png");
            _view.Select(-1, null);
            var h = fw.FindNext();
            await Settle(500);
            Ok("Find Next jumps to the first hit (file and rung selected)", h is not null && _file == h.File && _view.SelectedRung == h.Rung, h is null ? "no hit" : $"want {h.File}:{h.Rung}, at {_file}:{_view.SelectedRung}");
            await ShotSelfIf(shots, "dtm-2-jumped.png");

            // Replace (check, apply, undo)
            var key = SlcFormat.ParseOperand(pick).DataKey;
            var u = DataUsage.Build(p);
            string? target = null;
            for (int w = p.Data[key].Words.Count - 1; w >= 0 && target is null; w--) if (u.WordCount(key, w) == 0) target = $"{key}:{w}/0";
            Ok("an unused word exists in " + key + " to replace into", target is not null, target);
            if (target is not null)
            {
                fw.ReplaceBox.Text = target;
                var plan = fw.CheckReplace();
                Ok($"Check Replace {pick} -> {target}: OK, nothing changed yet", plan is { CanApply: true } && FindReplace.Find(VisibleProgram, pick, FindScope.All).Hits.Count == want, fw.LastMessage);
                var before = string.Join("\n", VisibleProgram.Files.SelectMany(f => f.Rungs.Select(x => string.Join(" ", ProgramVerifier.Walk(x.Elements).Select(y => y.Ins.ToString())))));
                var err = plan is null ? "no plan" : await ApplyReplaceAsync(plan);
                await Settle();
                Ok("Replace applied through the window path (one Undo step)", err is null && FindReplace.Find(VisibleProgram, pick, FindScope.All).Hits.Count == 0 && _doc.UndoLabel == plan!.Label, err);
                await ShotSelfIf(shots, "dtm-3-replaced.png");
                UndoAny();
                await Settle();
                var after = string.Join("\n", VisibleProgram.Files.SelectMany(f => f.Rungs.Select(x => string.Join(" ", ProgramVerifier.Walk(x.Elements).Select(y => y.Ins.ToString())))));
                Ok("Edit > Undo restores every rung", after == before);
            }
            fw.Close();

            // Data file Columns / Usage / offline edit
            var nKey = p.Data.Keys.FirstOrDefault(k => p.Data[k].TypeName == "N" && p.Data[k].Words.Count > 10);
            if (nKey is not null)
            {
                OpenDataWindow(nKey, true);
                await Settle();
                var dw = _children.OfType<DataFileWindow>().LastOrDefault(d => d.Key == nKey);
                Ok($"data file {nKey} window opens", dw is not null);
                if (dw is not null)
                {
                    dw.SetColumnsForCheck(10);
                    await Settle();
                    int words = p.Data[nKey].Words.Count;
                    Ok($"Columns 10: {nKey} shows {(words + 9) / 10} rows", dw.PerRow == 10 && dw.RowsForCheck.Count == (words + 9) / 10, dw.RowsForCheck.Count + " rows");
                    dw.SetUsageForCheck(true);
                    await Settle();
                    Ok("Usage on: a Used column is added", dw.UsageShown && dw.RowsForCheck.Count > 0 && dw.RowsForCheck[0].Length == 12);
                    dw.EnterCellForCheck(0, 1);
                    Ok("selected cell shows its usage line", dw.UsageLine.StartsWith("Usage:", StringComparison.Ordinal), dw.UsageLine);
                    int old = _doc.Program.Data[nKey].Words[1];
                    string nv = old == 1 ? "2" : "1";
                    dw.CommitCellForCheck(0, 2, nv);
                    await Settle();
                    Ok($"offline edit in row 0, column 1 sets {nKey}:1 = {nv} in the project", _doc.Program.Data[nKey].Words[1] == int.Parse(nv) && _doc.UndoLabel?.StartsWith(nKey, StringComparison.Ordinal) == true, _doc.UndoLabel);
                    await Snap(dw, "dtm-4-data-columns-usage.png");
                    UndoAny();
                    await Settle();
                    Ok($"Undo restores {nKey}:1", _doc.Program.Data[nKey].Words[1] == old);
                    dw.Close();
                }
            }

            // Force List
            var fl = new ForceListWindow(this);
            ShowChild(fl);
            await Settle(400);
            Ok("Force List opens and matches the project's force table", fl.Shown.Count == ForceList.Project(_doc.Program).Count, fl.Shown.Count + " forced bits");
            await Snap(fl, "dtm-5-force-list.png");
            fl.Close();

            string? sha1 = File.Exists(src) ? Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(src))) : null;
            Ok("project file on disk unchanged", sha0 == sha1, sha0 is null ? "no source file" : sha0[..12]);
        }
        catch (Exception ex) { Ok("check ran without an exception", false, ex.ToString()); }
        Console.WriteLine(fails == 0 ? "ALL PASS" : fails + " FAIL");
        CloseChildWindows();
        desktop.Shutdown(fails == 0 ? 0 : 1);
    }

    async Task ShotSelfIf(string? shots, string name) { if (shots is null) return; Directory.CreateDirectory(shots); await ShotSelf(Path.Combine(shots, name)); }
}
