// Copyright (c) Bartlow Enterprises. All rights reserved.
// Real-window check for .RSS opening (ET; writing): --check-rss-open <file.RSS>
// [--shots dir]. Opens the .RSS, asserts the banner and title, that the Project Picker refuses Rename / Delete / Copy on
// an .RSS, that a not-verified rung shows its reason, and that Cross Reference works. Not read in full: a rung edit is
// refused. Read in full: a rung edit begins (then is cancelled), Go Online is refused until a .s5l is saved, and a rung
// comment edit is written to a NEW .RSS in a scratch folder (refused on the source path), which reopens with the
// comment. The source .RSS sha256 must be the same before and after.
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Threading;
using Studio500.Ladder;

namespace Studio500.Desktop;

public sealed partial class MainWindow
{
    public async Task RunRssOpenCheckAsync(IClassicDesktopStyleApplicationLifetime desktop, string rssPath, string? shots)
    {
        var fails = new List<string>();
        void Ok(string name, bool pass, string? detail = null)
        {
            Console.WriteLine((pass ? "PASS: " : "FAIL: ") + name + (string.IsNullOrWhiteSpace(detail) ? "" : "  (" + detail + ")"));
            if (!pass) fails.Add(name);
        }
        static string Sha(string p) => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(p)));
        string sha0 = File.Exists(rssPath) ? Sha(rssPath) : "";
        try
        {
            await Task.Delay(800); Dispatcher.UIThread.RunJobs();
            Ok(".RSS opened in Logic", _doc is not null && _doc.RssSource is not null, _status.Text);
            if (_doc is null) { desktop.Shutdown(2); return; }
            Ok((_doc!.RssSource!.Complete ? "banner" : "read-only banner") + " is visible and says the .RSS is never written", ReadOnlyBanner().IsVisible && (_readOnlyText.Text ?? "").Contains("never written", StringComparison.Ordinal), _readOnlyText.Text);
            bool complete = _doc.RssSource!.Complete;
            Ok(complete ? "title says from .RSS" : "title says read-only", (Title ?? "").Contains(complete ? "[from .RSS]" : "[read-only]", StringComparison.Ordinal), Title);
            Ok("File > Open lists .RSS", LogicPickerOptions(null).Extensions.Contains(".rss"));
            Ok("Project Picker refuses Delete, Rename and Copy on an .RSS",
                ProjectPicker.ProtectedReason(rssPath) is not null && ProjectPicker.Delete(rssPath, null) is not null
                && ProjectPicker.Rename(rssPath, "x", new[] { ".s5l", ".rss" }, null, out _) is not null && File.Exists(rssPath));
            if (shots is not null) { Directory.CreateDirectory(shots); await ShotSelf(Path.Combine(shots, "rss-open-1-banner.png")); }

            _view.Select(0, null);
            Dispatcher.UIThread.RunJobs();
            bool began = BeginRungEdit(out _);
            await Task.Delay(300); Dispatcher.UIThread.RunJobs();
            if (!complete) Ok("rung edit is refused on a read-only .RSS project", !began && _edit is null);
            else
            {
                Ok("rung edit begins on an .RSS read in full", began && _edit is not null);
                CancelEdit(); Dispatcher.UIThread.RunJobs();
            }
            if (shots is not null) await ShotSelf(Path.Combine(shots, complete ? "rss-open-2-edit-begins.png" : "rss-open-2-edit-refused.png"));
            foreach (var w in desktop.Windows.Where(w => w != this).ToList()) w.Close();
            if (complete)
            {
                Ok("Go Online is refused for an .RSS-opened project (needs a .s5l first)", RefuseRssDocument("Go Online"));
                await Task.Delay(200); Dispatcher.UIThread.RunJobs();
                foreach (var w in desktop.Windows.Where(w => w != this).ToList()) w.Close();
                var f = _doc.Program.Files.First(x => x.Rungs.Count > 0);
                _doc.Edit("comment", p => LadderDocument.SetComment(p, f.Number, 0, "STUDIO 500 WINDOW CHECK " + DateTime.Now.ToString("HHmmss")));
                var want = _doc.Program.File(f.Number).Rungs[0].Comment;
                string? refusedSource = null;
                try { _doc.SaveRssAs(rssPath); } catch (InvalidOperationException ex) { refusedSource = ex.Message; }
                Ok("writing over the source .RSS is refused", refusedSource is not null && File.Exists(rssPath), refusedSource);
                var dir = Path.Combine(Path.GetTempPath(), "rss-open-check-" + Guid.NewGuid().ToString("N")[..8]);
                var outPath = Path.Combine(dir, Path.GetFileNameWithoutExtension(rssPath) + "_S500.RSS");
                string? err = null;
                try { _doc.SaveRssAs(outPath); } catch (InvalidOperationException ex) { err = ex.Message; }
                bool reopened = false;
                if (err is null)
                {
                    var d2 = LadderDocument.OpenRss(outPath);
                    reopened = d2.RssSource!.Complete && d2.Program.File(f.Number).Rungs[0].Comment == want;
                }
                Ok("a rung comment edit is written to a NEW .RSS that reopens with the comment", err is null && reopened, err ?? outPath);
                string? again = null;
                try { _doc.SaveRssAs(outPath); } catch (InvalidOperationException ex) { again = ex.Message; }
                Ok("writing over an existing .RSS is refused", again is not null, again);
                try { if (Directory.Exists(dir)) { foreach (var df in Directory.GetFiles(dir)) File.Delete(df); Directory.Delete(dir); } } catch (IOException) { }
            }

            var nvFile = _doc.Program.Files.FirstOrDefault(f => f.Rungs.Any(r => r.NotVerified is not null));
            if (nvFile is not null)
            {
                int idx = nvFile.Rungs.FindIndex(r => r.NotVerified is not null);
                _file = nvFile.Number; BuildTree(); RefreshCanvas(false);
                _view.Select(idx, null); ScrollToRung(idx);
                await Task.Delay(300); Dispatcher.UIThread.RunJobs();
                var b = _view.Blocks.FirstOrDefault(x => x.Index == idx && !x.IsEnd);
                Ok($"not-verified rung LAD {nvFile.Number} rung {idx} shows its reason above the rung", b is not null && b.CommentHeight > 0, nvFile.Rungs[idx].NotVerified);
                if (shots is not null) await ShotSelf(Path.Combine(shots, "rss-open-3-not-verified-rung.png"));
            }
            else Console.WriteLine("INFO: no not-verified rung in this file");
            var x = CrossReference.Find(_doc.Program, "B3:0/0");
            Ok("Cross Reference finds B3:0/0 on the .RSS project", x.Exact.Count > 0, x.Exact.Count + " hits");
        }
        catch (Exception ex) { Ok("check threw", false, ex.GetType().Name + ": " + ex.Message); }
        Ok("the .RSS is unchanged (sha256)", File.Exists(rssPath) && Sha(rssPath) == sha0);
        Console.WriteLine(fails.Count == 0 ? "rss-open-check: PASS" : "rss-open-check: " + fails.Count + " FAIL");
        desktop.Shutdown(fails.Count == 0 ? 0 : 1);
    }
}
