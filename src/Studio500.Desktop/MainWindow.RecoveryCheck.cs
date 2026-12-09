// Copyright (c) Bartlow Enterprises. All rights reserved.
// Real-window check (Xvfb) for .s5l auto-backup and crash recovery, 5 Dec 2026:
//   --check-recovery write|recover|keep|discard|stale --project <COPY of a .s5l> [--shots dir]
// Run by tools/compare-goto-check.sh with XDG_DATA_HOME and STUDIO500_AUTOSAVE_SECONDS=1 set, so the recovery folder is a temp folder.
//   write:   open, make an edit, wait for the auto-save, then KILL the process (a crash: no Closed handlers, no prompt, no save).
//   recover: start Logic on the project; the recovery prompt must appear on open; choose Recover autosaved edits.
//   keep:    prompt; choose Open last saved (the autosave file must stay).
//   discard: prompt; choose Discard autosave (the autosave file must go).
//   stale:   the project file changed after the crash; no prompt, the project opens as saved.
// Only the COPY and the temp recovery folder are written.
using System.Diagnostics;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Studio500.Ladder;

namespace Studio500.Desktop;

public sealed partial class MainWindow
{
    public const string RecoveryEditText = "CRASH RECOVERY EDIT";

    public async Task RunRecoveryCheckAsync(IClassicDesktopStyleApplicationLifetime desktop, string phase, string path, string? shots)
    {
        var fails = new List<string>();
        void Ok(string name, bool pass, string? detail = null)
        {
            Console.WriteLine((pass ? "PASS: " : "FAIL: ") + "[" + phase + "] " + name + (string.IsNullOrWhiteSpace(detail) ? "" : "  (" + detail + ")"));
            if (!pass) fails.Add(name);
        }
        async Task Settle(int ms = 300) { await Task.Delay(ms); Dispatcher.UIThread.RunJobs(); }
        async Task<bool> Until(Func<bool> c, int ms = 8000) { for (int t = 0; t < ms; t += 100) { Dispatcher.UIThread.RunJobs(); if (c()) return true; await Task.Delay(100); } return c(); }
        string full = Path.GetFullPath(path);
        string sha0 = ShaOf(full);
        bool HasEdit() => _doc?.Program.Files.Any(f => f.Rungs.Count > 1 && f.Rungs[1].Comment == RecoveryEditText) == true;
        try
        {
            if (phase == "write")
            {
                await Settle(800);
                Ok("project opened with no prompt (no recovery file yet)", _doc is not null && RecoveryPromptWindow.Current is null && !HasEdit(), _status.Text);
                var f = _doc!.Program.Files.First(x => x.Rungs.Count > 2);
                _doc.Edit("recovery check edit", p => LadderDocument.SetComment(p, f.Number, 1, RecoveryEditText));
                await Settle(300);
                Ok("the edit makes the title show unsaved (*)", (Title ?? "").Contains("*") && _doc.Dirty, Title);
                var (on, sec) = AutoRecovery.Settings();
                Ok("auto-save timer is running at the test interval", on && sec == 1, on + " " + sec + "s");
                Ok("the timer writes the recovery file by itself", await Until(() => AutoRecoveryWrites > 0, 10000), AutoRecoveryNote);
                var slot = AutoRecovery.SlotDir(full);
                Ok("recovery.s5l and recovery.json are in the local recovery folder", File.Exists(Path.Combine(slot, AutoRecovery.SidecarName)) && File.Exists(Path.Combine(slot, AutoRecovery.MetaName)), slot);
                Ok("the project file is unchanged by the auto-save (sha256 equal)", ShaOf(full) == sha0);
                Ok("the status bar says the auto-save is local and not the project file", (_status.Text ?? "").Contains("not the project file") || AutoRecoveryNote.Contains("saved"), _status.Text);
                if (shots is not null) { Directory.CreateDirectory(shots); await ShotSelf(Path.Combine(shots, "recovery-1-autosaved.png")); }
                Console.WriteLine(fails.Count == 0 ? "recovery-check[write]: PASS (now killing the process, a simulated crash)" : "recovery-check[write]: " + fails.Count + " FAIL");
                Console.Out.Flush();
                Process.GetCurrentProcess().Kill();   // a crash: nothing below runs, no Closed handler, no Save
                return;
            }

            // prompt phases: the prompt must come from the normal startup open
            bool expectPrompt = phase != "stale";
            bool prompted = await Until(() => RecoveryPromptWindow.Current is not null, expectPrompt ? 10000 : 2500);
            if (!expectPrompt)
            {
                Ok("no recovery prompt (the project file changed after the auto-save, so the recovery file is stale)", !prompted);
                await Settle(500);
                Ok("the project opened as last saved, without the autosaved edit", _doc is not null && !HasEdit() && !_doc.Dirty, _status.Text);
                Ok("the stale recovery file was not offered and Find says why", AutoRecovery.Find(full, out var why) is null && why is not null, why);
                Finish(); return;
            }
            Ok("the recovery prompt appears when the project is opened after the crash", prompted);
            var pw = RecoveryPromptWindow.Current;
            if (pw is null) { Finish(); return; }
            Ok("the prompt names the project and the three choices", pw.Message.Contains(Path.GetFileName(full)) && pw.RecoverButton.Content!.ToString()!.Contains("Recover") && pw.SavedButton.Content!.ToString()!.Contains("last saved") && pw.DiscardButton.Content!.ToString()!.Contains("Discard"));
            Ok("nothing is open behind the prompt yet", _doc is null || !HasEdit());
            if (shots is not null) { Directory.CreateDirectory(shots); await Shot(pw, Path.Combine(shots, "recovery-2-prompt.png")); }
            Ok("opening the prompt did not change the project file", ShaOf(full) == sha0);
            var slot2 = AutoRecovery.SlotDir(full);
            switch (phase)
            {
                case "recover":
                    pw.RecoverButton.RaiseEvent(new RoutedEventArgs(Avalonia.Controls.Button.ClickEvent));
                    Ok("the document opens with the autosaved edit", await Until(() => HasEdit()), _status.Text);
                    await Settle(400);
                    Ok("it is marked unsaved (*) and the status says RECOVERED", _doc!.Dirty && (Title ?? "").Contains("*") && (_status.Text ?? "").Contains("RECOVERED"), Title + " | " + _status.Text);
                    Ok("it is the original project path, so Save writes the project", _doc.CurrentPath is not null && Path.GetFullPath(_doc.CurrentPath) == full);
                    Ok("recovering wrote nothing: project sha256 unchanged, recovery file still there", ShaOf(full) == sha0 && File.Exists(Path.Combine(slot2, AutoRecovery.SidecarName)));
                    if (shots is not null) await ShotSelf(Path.Combine(shots, "recovery-3-recovered.png"));
                    Ok("Save (the real Save path) writes the project", await SaveNow() && ShaOf(full) != sha0);
                    var bdir = Path.Combine(Path.GetDirectoryName(full)!, "backups");
                    Ok("Save kept a backup of the pre-save file", Directory.Exists(bdir) && Directory.GetFiles(bdir).Any(b => ShaOf(b) == sha0), bdir);
                    Ok("Save ended the recovery file", !Directory.Exists(slot2) && AutoRecovery.Find(full, out _) is null);
                    OpenPath(full); await Settle(800);
                    Ok("opening the saved project again shows no prompt and has the edit", RecoveryPromptWindow.Current is null && HasEdit() && !_doc!.Dirty);
                    break;
                case "keep":
                    pw.SavedButton.RaiseEvent(new RoutedEventArgs(Avalonia.Controls.Button.ClickEvent));
                    await Until(() => _doc is not null, 5000); await Settle(500);
                    Ok("Open last saved opens the project as saved: no edit, not dirty", _doc is not null && !HasEdit() && !_doc.Dirty, _status.Text);
                    Ok("the autosave file is kept for next time", File.Exists(Path.Combine(slot2, AutoRecovery.SidecarName)) && AutoRecovery.Find(full, out _) is not null);
                    Ok("the project file is unchanged (sha256 equal)", ShaOf(full) == sha0);
                    break;
                case "discard":
                    pw.DiscardButton.RaiseEvent(new RoutedEventArgs(Avalonia.Controls.Button.ClickEvent));
                    await Until(() => _doc is not null, 5000); await Settle(500);
                    Ok("Discard autosave opens the project as saved: no edit, not dirty", _doc is not null && !HasEdit() && !_doc.Dirty, _status.Text);
                    Ok("the autosave folder is gone", !Directory.Exists(slot2));
                    Ok("the project file is unchanged (sha256 equal)", ShaOf(full) == sha0);
                    break;
            }
        }
        catch (Exception ex) { Console.WriteLine("FAIL: check threw  (" + ex + ")"); fails.Add(ex.Message); }
        Finish();

        void Finish()
        {
            Console.WriteLine(fails.Count == 0 ? $"recovery-check[{phase}]: PASS" : $"recovery-check[{phase}]: {fails.Count} FAIL");
            desktop.Shutdown(fails.Count == 0 ? 0 : 1);
        }
    }
}
