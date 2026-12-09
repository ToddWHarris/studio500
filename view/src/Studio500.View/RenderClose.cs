using System.Security.Cryptography;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Studio500.View.Comms;
using Studio500.View.Editor;

namespace Studio500.View;

/// <summary>--render-test-close DIR (0.3.12.3, the owner's standing rule): Save / Don't Save / Cancel before a Designer with
/// edits closes (window X, File > Exit) or switches project (MaybeSave), and the * / unsaved markers on every edit page.
/// The real Designer window on a temp .s5v; dialog buttons are clicked like a user would. PNGs and render-close.log.</summary>
static class RenderClose
{
    public static async Task Run(string projectFolder, string dir, IClassicDesktopStyleApplicationLifetime life)
    {
        int fails = 0;
        var log = new List<string>();
        void Check(bool ok, string what) { var l = (ok ? "PASS " : "FAIL ") + what; log.Add(l); Console.WriteLine(l); if (!ok) fails++; }
        async Task Settle(int ms = 200) { await Task.Delay(ms); Dispatcher.UIThread.RunJobs(); }
        static string Sha(string f) => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(f)));
        Directory.CreateDirectory(dir);
        life.ShutdownMode = ShutdownMode.OnExplicitShutdown;
        var root = Path.Combine(Path.GetTempPath(), "studio500-view-render-close-" + Guid.NewGuid().ToString("N")[..8]);
        var oldCache = Environment.GetEnvironmentVariable("XDG_CACHE_HOME");
        Environment.SetEnvironmentVariable("XDG_CACHE_HOME", Path.Combine(root, "cache"));
        var legacy = Path.GetFullPath(Path.Combine(projectFolder, "..", Program.SampleName + ".hmi.json"));
        var s5v = Path.Combine(root, "proj", "CloseTest.s5v");
        var other = Path.Combine(root, "proj", "Other.s5v");
        async Task<bool> Click(string name)
        {
            for (int i = 0; i < 30 && DesignerUi.OpenSaveChanges is null; i++) await Settle(50);
            var w = DesignerUi.OpenSaveChanges;
            if (w is null) return false;
            var b = w.GetLogicalDescendants().OfType<Button>().FirstOrDefault(x => x.Name == name);
            if (b is null) return false;
            b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await Settle(300);
            return true;
        }
        (DesignerWindow W, Func<bool> Closed) Open(string path)
        {
            var w = new DesignerWindow(path);
            bool closed = false;
            w.Closed += (_, _) => closed = true;
            life.MainWindow = w;
            w.Show();
            return (w, () => closed);
        }
        bool Starred(DesignerWindow w) => (w.Title ?? "").EndsWith(" *");
        // 0.3.12.3: File > Recent uses a temp file here (never ~/.local/state).
        var recentFile = Path.Combine(root, "state", "view-recent.json");
        DesignerWindow.Recent = new RecentProjects(recentFile);
        async Task<bool> ClickConfirm(string name)
        {
            for (int i = 0; i < 30 && DesignerUi.OpenConfirm is null; i++) await Settle(50);
            var w = DesignerUi.OpenConfirm;
            var b = w?.GetLogicalDescendants().OfType<Button>().FirstOrDefault(x => x.Name == name);
            if (b is null) return false;
            b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await Settle(300);
            return true;
        }
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(s5v)!);
            ViewFile.Migrate(legacy, s5v);
            ViewFile.Migrate(legacy, other);

            var w0 = new DesignerWindow(null); w0.Show(); await Settle(300);
            Check(!w0.HasProject && w0.CloseProjectItem is { IsEnabled: false } && !w0.PillVisible, "start page with no project: File > Close Project disabled, no pill");
            w0.Close(); await Settle();
            // 1. clean: closes at once, no prompt
            var (w1, c1) = Open(s5v);
            await Settle(600);
            Check(w1.HasProject && !w1.Project!.Dirty && !Starred(w1), "opened clean (no * in the title)");
            w1.Close();
            await Settle();
            Check(c1() && DesignerUi.OpenSaveChanges is null, "clean: window X closes at once, no prompt");

            // 2. dirty: Cancel keeps it open, the prompt does not stack, Escape = Cancel
            var sha0 = Sha(s5v);
            var (w2, c2) = Open(s5v);
            await Settle(600);
            w2.Project!.Station.Title = "EDITED BY CLOSE TEST";
            w2.MarkDirty();
            Check(Starred(w2), "edit: title shows *");
            w2.Close();
            await Settle(400);
            var dlg = DesignerUi.OpenSaveChanges;
            Check(!c2() && dlg is not null && w2.ClosingPromptOpen, "dirty: window X is held and the Save / Don't Save / Cancel prompt opens");
            var texts = dlg?.GetLogicalDescendants().OfType<TextBlock>().Select(t => t.Text).ToList() ?? [];
            Check(texts.Contains("Save changes to CloseTest before closing?"), "prompt names the project: " + string.Join(" | ", texts));
            var btns = dlg?.GetLogicalDescendants().OfType<Button>().Select(b => (string?)b.Content).ToList() ?? [];
            Check(btns.SequenceEqual(["Save", "Don't Save", "Cancel"]) && dlg!.GetLogicalDescendants().OfType<Button>().First().IsDefault, "three buttons Save (default), Don't Save, Cancel");
            if (dlg is not null)
            {
                var bmp = new RenderTargetBitmap(new PixelSize(Math.Max(1, (int)dlg.Bounds.Width), Math.Max(1, (int)dlg.Bounds.Height)), new Vector(96, 96));
                bmp.Render(dlg); bmp.Save(Path.Combine(dir, "01-save-changes.png"));
            }
            w2.Close(); w2.Close();
            await Settle(300);
            Check(DesignerUi.OpenSaveChanges == dlg && w2.OwnedWindows.Count(x => x.Title == "Unsaved changes") == 1, "repeated X clicks do not stack prompts");
            Check(await Click("Cancel") && !c2() && w2.Project.Dirty && Sha(s5v) == sha0, "Cancel: stays open, still unsaved, nothing written");
            w2.Close();
            await Settle(300);
            DesignerUi.OpenSaveChanges?.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Escape });
            await Settle(300);
            Check(DesignerUi.OpenSaveChanges is null && !c2() && w2.Project.Dirty, "Escape on the prompt = Cancel");

            // 3. Don't Save closes without saving (File > Exit)
            w2.ExitItem!.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            await Settle(300);
            Check(DesignerUi.OpenSaveChanges is not null, "File > Exit with edits: the prompt opens");
            Check(await Click("DontSave") && c2() && Sha(s5v) == sha0, "Don't Save: closes, the .s5v is unchanged");

            // 4. Save saves and closes
            var (w3, c3) = Open(s5v);
            await Settle(600);
            w3.Project!.Station.Title = "SAVED BY CLOSE TEST";
            w3.MarkDirty();
            w3.Close();
            await Settle(300);
            Check(await Click("Save") && c3() && Sha(s5v) != sha0 && EditableProject.Load(s5v).Station.Title == "SAVED BY CLOSE TEST", "Save: saves, then closes");

            // 5. Save with a validation error keeps the window open
            var sha1 = Sha(s5v);
            var (w4, c4) = Open(s5v);
            await Settle(600);
            var obj = w4.Project!.Screens.First(x => !x.IsPopup && x.Def.Objects.Count > 0).Def.Objects[0];
            obj["tag"] = "B3:31/15";
            w4.MarkDirty();
            w4.Close();
            await Settle(300);
            Check(await Click("Save") && !c4() && w4.Project.Dirty && Sha(s5v) == sha1 && w4.Pill.Kind == PillKind.Errors && w4.ErrorsOpen, "Save with a validation error: stays open, nothing written, red pill and Errors shown");

            // 6. project switch (MaybeSave): Cancel aborts, Don't Save switches, Save saves then switches
            var t = w4.MaybeSave();
            Check(await Click("Cancel") && !await t && w4.Project.Dirty, "switch + Cancel: MaybeSave false, stays on the project with its edits");
            t = w4.MaybeSave();
            Check(await Click("DontSave") && await t && Sha(s5v) == sha1, "switch + Don't Save: MaybeSave true, nothing written");
            obj.Remove("tag");
            w4.Project.Station.Title = "SAVED ON SWITCH";
            w4.MarkDirty();
            t = w4.MaybeSave();
            Check(await Click("Save") && await t && !w4.Project.Dirty && EditableProject.Load(s5v).Station.Title == "SAVED ON SWITCH", "switch + Save: saved, MaybeSave true");
            w4.OpenPath(other);
            await Settle(400);
            Check(Path.GetFileName(w4.Project!.S5vPath) == "Other.s5v" && !w4.Project.Dirty && !Starred(w4), "then the switch opens the other project, clean");
            var mc = w4.MaybeSave();
            Check(mc.IsCompleted && mc.Result && DesignerUi.OpenSaveChanges is null, "clean project: MaybeSave asks nothing");

            // 7. dirty tracking on every edit page (each step starts clean)
            async Task Clean() { if (w4.Project!.Dirty) { await w4.Save(false); await Settle(); } }
            async Task Track(string what, Func<Task> edit)
            {
                await Clean();
                bool was = w4.Project!.Dirty;
                await edit();
                await Settle(150);
                Check(!was && w4.Project.Dirty && Starred(w4) && w4.StatusText.Contains("unsaved"), $"dirty tracking: {what} sets * and unsaved ({w4.Title} | {w4.StatusText})");
            }
            bool PressButton(string label)
            {
                var b = w4.CenterContent?.GetLogicalDescendants().OfType<Button>().FirstOrDefault(x => (string?)x.Content == label);
                b?.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                return b is not null;
            }
            var scr = w4.Project.Screens.First(x => !x.IsPopup && x.Def.Objects.Count > 0);
            await Track("screen object (canvas property edit)", async () => { w4.JumpTo("ERROR  screen " + scr.Def.Id + " object " + (string?)scr.Def.Objects[0]["id"] + ": x"); w4.Canvas.Selected!["text"] = "edited"; w4.Canvas.NotifyPropertyEdit(); await Task.CompletedTask; });
            await Track("Tags (Add tag)", async () => { w4.ShowPageForTest("tags"); await Settle(); PressButton("Add tag"); });
            await Track("Tag Database (New HMI tag)", async () => { w4.ShowTagDatabase(); await Settle(); w4.TagDbPage!.NewHmiTag("CLOSE_TEST_TAG"); });
            await Track("Alarms (Add alarm)", async () => { w4.ShowPageForTest("alarms"); await Settle(); PressButton("Add alarm"); });
            await Track("Project Events (New event)", async () => { w4.ShowProjectEvents(); await Settle(); w4.EventsPage!.NewEvent("CloseTestEvent"); });
            w4.EventsPage!.DeleteSelected();   // a new event has no Execute when yet (an error), so remove it again
            await Settle();
            await Track("Station settings (Apply)", async () => { w4.ShowPageForTest("station"); await Settle(); PressButton("Apply"); });
            await Track("Users (Add user)", async () => { w4.ShowPageForTest("users"); await Settle(); PressButton("Add user"); });
            await Track("Help (Apply)", async () =>
            {
                w4.ShowPageForTest("help"); await Settle();
                var lb = w4.CenterContent!.GetLogicalDescendants().OfType<ListBox>().First();
                lb.SelectedIndex = 0; await Settle();
                PressButton("Apply");
            });
            await Track("Write whitelist (Apply writable files)", async () => { w4.ShowPageForTest("whitelist"); await Settle(); PressButton("Apply writable files"); });
            await Track("a change that only sets Project.Dirty (PLC link, re-sync)", async () => { w4.Project!.Dirty = true; await Task.CompletedTask; });
            await Clean();
            Check(!Starred(w4), "Save clears the *");

            // 8. File > Recent: list, Save / Don't Save / Cancel gating, missing file, Clear Recent.
            var file = w4.RecentMenu.Parent as MenuItem;
            var fileItems = file?.Items.ToList() ?? new List<object?>();
            int iOpen = fileItems.FindIndex(x => x is MenuItem m && (m.Header as string) == "Open Project...");
            Check(iOpen >= 0 && ReferenceEquals(fileItems.ElementAtOrDefault(iOpen + 1), w4.RecentMenu) && (string?)w4.RecentMenu.Header == "Recent", "File > Recent sits right below Open Project...");
            MenuItem[] Entries() => w4.RecentMenu.Items.OfType<MenuItem>().Where(m => m.Tag is string t && t != "clear").ToArray();
            MenuItem? Entry(string path) => Entries().FirstOrDefault(m => (string?)m.Tag == Path.GetFullPath(path));
            var ents = Entries();
            Check(ents.Length == 2 && (string?)ents[0].Tag == Path.GetFullPath(other) && (string?)ents[1].Tag == Path.GetFullPath(s5v), "Recent lists the opened projects, newest first (Other, CloseTest)");
            Check((ents[0].Header as TextBlock)?.Text == RecentProjects.Label(other) && (ToolTip.GetTip(ents[0]) as string) == Path.GetFullPath(other), "entry label " + (ents[0].Header as TextBlock)?.Text + ", full path in the tooltip");
            Check(w4.RecentMenu.Items.OfType<Separator>().Count() == 1 && w4.RecentMenu.Items.OfType<MenuItem>().Last().Header as string == "Clear Recent", "separator, then Clear Recent");
            Check(new RecentProjects(recentFile).Items.Count == 2, "Recent persisted to the (temp) recent file");
            var shaOther = Sha(other);
            w4.Project!.Station.Title = "RECENT EDIT";
            w4.MarkDirty();
            Entry(s5v)!.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            await Settle(300);
            Check(DesignerUi.OpenSaveChanges is not null && await Click("Cancel"), "Recent with edits: Save / Don't Save / Cancel prompt; Cancel");
            await w4.LastRecentTask!;
            Check(Path.GetFileName(w4.Project!.S5vPath) == "Other.s5v" && w4.Project.Dirty, "Recent + Cancel: stays on Other with its edits");
            Entry(s5v)!.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            await Settle(300);
            Check(await Click("DontSave"), "Recent + Don't Save clicked");
            await w4.LastRecentTask!; await Settle(300);
            Check(Path.GetFileName(w4.Project!.S5vPath) == "CloseTest.s5v" && !w4.Project.Dirty && Sha(other) == shaOther, "Recent + Don't Save: CloseTest opened, Other not written");
            Check((string?)Entries()[0].Tag == Path.GetFullPath(s5v), "opened project moves to the top of Recent");
            w4.Project!.Station.Title = "SAVED VIA RECENT";
            w4.MarkDirty();
            Entry(other)!.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            await Settle(300);
            Check(await Click("Save"), "Recent + Save clicked");
            await w4.LastRecentTask!; await Settle(300);
            Check(Path.GetFileName(w4.Project!.S5vPath) == "Other.s5v" && EditableProject.Load(s5v).Station.Title == "SAVED VIA RECENT", "Recent + Save: CloseTest saved, then Other opened");
            var missing = Path.Combine(root, "proj", "Gone.s5v");
            DesignerWindow.Recent.Add(missing);
            await Settle(200);
            Check(Entry(missing) is not null, "a missing project in the list");
            Entry(missing)!.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            await Settle(300);
            Check(DesignerUi.OpenSaveChanges is null && await ClickConfirm("Cancel"), "missing file: \"Project not found\" alert (no save prompt); Cancel");
            await w4.LastRecentTask!; await Settle(200);
            Check(Entry(missing) is not null && Path.GetFileName(w4.Project!.S5vPath) == "Other.s5v", "Cancel keeps the entry; project unchanged");
            Entry(missing)!.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            await Settle(300);
            Check(await ClickConfirm("Ok"), "missing file: Remove clicked");
            await w4.LastRecentTask!; await Settle(200);
            Check(Entry(missing) is null && !new RecentProjects(recentFile).Items.Contains(Path.GetFullPath(missing)), "Remove drops the stale entry (persisted)");
            w4.RecentMenu.Items.OfType<MenuItem>().Last().RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            await Settle(300);
            var only = w4.RecentMenu.Items.OfType<MenuItem>().ToArray();
            Check(only.Length == 1 && (string?)only[0].Header == "(No recent projects)" && !only[0].IsEnabled && new RecentProjects(recentFile).Items.Count == 0, "Clear Recent: one disabled \"(No recent projects)\" item, file emptied");
            await w4.Save(false); await Settle(200);
            Check((string?)Entries().FirstOrDefault()?.Tag == Path.GetFullPath(other), "Save records the project in Recent");

            // 9. File > Close Project: back to the start page, the Designer stays open.
            var cp = w4.CloseProjectItem!;
            var fileList = (w4.RecentMenu.Parent as MenuItem)!.Items.ToList();
            Check(fileList.IndexOf(cp) == fileList.IndexOf(w4.RecentMenu) + 1 && (string?)cp.Header == "Close Project" && cp.IsEnabled, "File > Close Project right below Recent, enabled with a project open");
            async Task ClickClose() { cp.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent)); await Settle(300); }
            await ClickClose();
            Check(!w4.HasProject && !c4() && DesignerUi.OpenSaveChanges is null, "clean: Close Project closes it at once, no prompt, Designer still open");
            Check(w4.Title == "Studio 500 HMI Designer - HMI Designer" && w4.StatusText == "No project open." && !w4.PillVisible && !w4.ErrorsOpen && !cp.IsEnabled, "start page: title, status and pill reset, Close Project disabled (" + w4.Title + " | " + w4.StatusText + ")");
            w4.OpenPath(s5v); await Settle(400);
            Check(w4.HasProject && cp.IsEnabled && w4.PillVisible, "reopened: Close Project enabled again");
            var shaC = Sha(s5v);
            w4.Project!.Station.Title = "CLOSE PROJECT EDIT"; w4.MarkDirty();
            await ClickClose();
            Check(DesignerUi.OpenSaveChanges is not null && await Click("Cancel") && w4.HasProject && w4.Project!.Dirty, "dirty + Close Project + Cancel: stays on the project with its edits");
            await ClickClose();
            Check(await Click("DontSave") && !w4.HasProject && Sha(s5v) == shaC && !c4(), "dirty + Close Project + Don't Save: closed to the start page, nothing written");
            w4.OpenPath(s5v); await Settle(400);
            var scrC = w4.Project!.Screens.First(x => !x.IsPopup && x.Def.Objects.Count > 0);
            scrC.Def.Objects[0]["tag"] = "B3:31/15"; w4.MarkDirty();
            await ClickClose();
            Check(await Click("Save") && w4.HasProject && w4.Project!.Dirty && Sha(s5v) == shaC, "dirty + Close Project + Save with a validation error: save refused, stays open");
            scrC.Def.Objects[0].Remove("tag");
            w4.Project!.Station.Title = "SAVED ON CLOSE PROJECT"; w4.MarkDirty();
            await ClickClose();
            Check(await Click("Save") && !w4.HasProject && EditableProject.Load(s5v).Station.Title == "SAVED ON CLOSE PROJECT" && !c4(), "dirty + Close Project + Save: saved, then closed to the start page");
            w4.Close();
            await Settle(300);
            Check(c4() && DesignerUi.OpenSaveChanges is null, "clean again: closes with no prompt");
        }
        catch (Exception e) { Check(false, "render-test-close threw: " + e); }
        finally
        {
            Environment.SetEnvironmentVariable("XDG_CACHE_HOME", oldCache);
            try { Directory.Delete(root, true); } catch { }
            log.Add(fails == 0 ? "RESULT: PASS" : $"RESULT: FAIL ({fails})");
            Console.WriteLine(log[^1]);
            File.WriteAllLines(Path.Combine(dir, "render-close.log"), log);
            Environment.ExitCode = fails == 0 ? 0 : 1;
            life.Shutdown(fails == 0 ? 0 : 1);
        }
    }
}
