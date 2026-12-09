// Copyright (c) Bartlow Enterprises. All rights reserved.
// Real-window check for ML1400 upload folders (ml1400-upload-20261205):
//   --check-ml1400-upload <COPY of an upload with undecoded rungs> --bench <COPY of a fully decoded upload> [--shots dir]
// The first folder must open read-only with its undecoded rungs drawn as placeholders (reason and raw bytes), refuse a rung edit
// and Save As; the second must open with every rung drawn. Both folders' files must be unchanged at the end. Nothing is saved.
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Studio500.Ladder;

namespace Studio500.Desktop;

public sealed partial class MainWindow
{
    public async Task RunMl1400UploadCheckAsync(IClassicDesktopStyleApplicationLifetime desktop, string asFound, string? bench, string? shots)
    {
        var fails = new List<string>(); int passes = 0;
        void Ok(string name, bool pass, string? detail = null)
        {
            Console.WriteLine((pass ? "PASS: " : "FAIL: ") + name + (string.IsNullOrWhiteSpace(detail) ? "" : "  (" + detail + ")"));
            if (pass) passes++; else fails.Add(name);
        }
        async Task Settle(int ms = 300) { await Task.Delay(ms); Dispatcher.UIThread.RunJobs(); }
        string sA = ShaDir(asFound), sB = bench is not null ? ShaDir(bench) : "";
        try
        {
            await Settle(800);
            Ok("ML1400 upload folder (as-found 2 Dec) opens in Logic", _doc is not null && _doc.Program.SourceKind == ProgramSourceKind.BinaryUpload, _status.Text);
            if (_doc is null) { desktop.Shutdown(2); return; }
            int ph = _doc.Program.Files.Sum(f => f.Rungs.Count(r => r.RawBody is not null));
            Ok("it has undecoded rungs kept as placeholders, and the document is read-only", ph > 0 && _doc.ReadOnlyReason is not null, ph + " placeholder(s)");
            Ok("read-only banner shows and mentions the placeholders; title says read-only", ReadOnlyBanner().IsVisible && (_readOnlyText.Text ?? "").Contains("Placeholders", StringComparison.Ordinal) && (Title ?? "").Contains("[read-only]"), _readOnlyText.Text);
            Ok("status line names the processor ML1400", (_status.Text ?? "").Contains("ML1400", StringComparison.Ordinal), _status.Text);
            var pf = _doc.Program.Files.First(f => f.Rungs.Any(r => r.RawBody is not null));
            int idx = pf.Rungs.FindIndex(r => r.RawBody is not null);
            _file = pf.Number; BuildTree(); RefreshCanvas(false);
            _view.Select(idx, null); ScrollToRung(idx); await Settle(400);
            var b = _view.Blocks.FirstOrDefault(x => x.Index == idx && !x.IsEnd);
            Ok($"LAD {pf.Number} rung {idx} is drawn as a placeholder with its reason and raw bytes above it",
                b is not null && b.CommentHeight > 0 && LadderView.NotVerifiedText(pf.Rungs[idx]).StartsWith("UNDECODED, READ-ONLY PLACEHOLDER", StringComparison.Ordinal)
                && LadderView.NotVerifiedText(pf.Rungs[idx]).Contains("Raw bytes: ", StringComparison.Ordinal), LadderView.NotVerifiedText(pf.Rungs[idx]).Length > 160 ? LadderView.NotVerifiedText(pf.Rungs[idx])[..160] : null);
            if (shots is not null) { Directory.CreateDirectory(shots); await ShotSelf(Path.Combine(shots, "ml1400-1-placeholder.png")); }
            var dec = _doc.Program.Files.SelectMany(f => f.Rungs.Select(r => (f, r))).FirstOrDefault(x => x.r.RawBody is null && x.r.Elements.Count > 0);
            if (dec.f is not null)
            {
                _file = dec.f.Number; BuildTree(); RefreshCanvas(false); int di = dec.f.Rungs.IndexOf(dec.r); _view.Select(di, null); ScrollToRung(di); await Settle(300);
                Ok($"a decoded rung in the same upload is drawn as ladder (LAD {dec.f.Number} rung {dec.r.Number}: {ProjectCompare.RungText(dec.r)})", _view.Blocks.Any(x => x.Index == di && !x.IsEnd));
                if (shots is not null) await ShotSelf(Path.Combine(shots, "ml1400-2-decoded-rung.png"));
            }
            // Round 2 (station .RSS/.SLC proof): branches, GEQ/LEQ/MUL/DIV and more word operands now decode; 75 placeholders remain.
            Ok("round 2: the 2 Dec as-found upload keeps exactly 75 undecoded rungs as placeholders (108 before the station proof)", ph == 75, ph.ToString());
            var br = _doc.Program.Files.SelectMany(f => f.Rungs.Select(r => (f, r))).FirstOrDefault(x => x.r.RawBody is null && x.r.Elements.Any(e => e is Branch));
            if (br.f is null) Ok("round 2: a decoded rung with a branch exists in the as-found upload", false);
            else
            {
                _file = br.f.Number; BuildTree(); RefreshCanvas(false); int bi = br.f.Rungs.IndexOf(br.r); _view.Select(bi, null); ScrollToRung(bi); await Settle(400);
                var bb = _view.Blocks.FirstOrDefault(x => x.Index == bi && !x.IsEnd);
                var plain = _view.Blocks.Where(x => !x.IsEnd && x.Index != bi && br.f.Rungs[x.Index].RawBody is null && !br.f.Rungs[x.Index].Elements.Any(e => e is Branch)).Select(x => x.Drawing.Height).DefaultIfEmpty(0).Min();
                Ok($"round 2: a branched as-found rung is drawn as ladder with its legs (LAD {br.f.Number} rung {br.r.Number}: {ProjectCompare.RungText(br.r)})",
                    bb is not null && bb.CommentHeight == 0 && (plain == 0 || bb.Drawing.Height > plain), bb is null ? "not drawn" : $"height {bb.Drawing.Height:0} vs plain rung {plain:0}");
                if (shots is not null) await ShotSelf(Path.Combine(shots, "ml1400-2b-branch-rung.png"));
            }
            _view.Select(idx, null); _file = pf.Number; RefreshCanvas(false); await Settle(200);
            bool began = BeginRungEdit(out _); await Settle(300);
            Ok("a rung edit is refused on the read-only upload", !began && _edit is null);
            foreach (var w in desktop.Windows.Where(w => w != this).ToList()) w.Close();
            await Settle(200);
            var save = SaveAsDialog();
            await Settle(600);
            var msg = desktop.Windows.FirstOrDefault(w => w != this && w.GetVisualDescendants().OfType<TextBlock>().Any(t => (t.Text ?? "").Contains("a saved copy would lose those rungs", StringComparison.Ordinal)));
            Ok("Save As is refused with the reason (a saved copy would lose the undecoded rungs)", msg is not null);
            if (shots is not null && msg is not null) await Shot(msg, Path.Combine(shots, "ml1400-3-save-as-refused.png"));
            msg?.Close(); await Settle(200);
            bool saved = await save;
            Ok("Save As returned without saving", !saved && _doc.CurrentPath is null);

            if (bench is not null)
            {
                OpenPath(bench); await Settle(600);
                var p = _doc!.Program;
                Ok("bench .251 upload (4 Dec) opens with every rung decoded and is not read-only", p.Files.All(f => f.Rungs.All(r => r.RawBody is null)) && _doc.ReadOnlyReason is null && !ReadOnlyBanner().IsVisible, _status.Text);
                Ok("bench .251 upload: LAD 2 has 12 rungs drawn (TON 1.0 and 0.001, LES, RES, JSR)", p.FindFile(2)?.Rungs.Count == 12);
                _file = 2; BuildTree(); RefreshCanvas(false); _view.Select(9, null); ScrollToRung(9); await Settle(400);
                Ok("bench .251 upload: rung 9 is drawn (XIC B3:0/15 TON T4:1 1.0)", _view.Blocks.Any(x => x.Index == 9 && !x.IsEnd) && ProjectCompare.RungText(p.FindFile(2)!.Rungs[9]) == "XIC B3:0/15 TON T4:1 1.0", ProjectCompare.RungText(p.FindFile(2)!.Rungs[9]));
                if (shots is not null) await ShotSelf(Path.Combine(shots, "ml1400-4-bench-upload.png"));
            }
        }
        catch (Exception ex) { Ok("check threw", false, ex.GetType().Name + ": " + ex.Message); }
        Ok("the as-found upload folder is unchanged (every file sha256)", ShaDir(asFound) == sA);
        if (bench is not null) Ok("the bench upload folder is unchanged (every file sha256)", ShaDir(bench) == sB);
        Console.WriteLine(fails.Count == 0 ? $"ml1400-upload-check: PASS ({passes} checks)" : $"ml1400-upload-check: {fails.Count} FAIL ({passes} passed)");
        desktop.Shutdown(fails.Count == 0 ? 0 : 1);
    }
}
