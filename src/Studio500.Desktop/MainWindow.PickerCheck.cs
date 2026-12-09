// Copyright (c) Bartlow Enterprises Ltd. All rights reserved.
// Logic 1.7.10 box GUI check for the Studio 500 Project Picker: STUDIO500_PICKER_CHECK=OUTDIR drives real
// ProjectPickerWindow windows over a scratch folder in /tmp (made here, removed at the end) and writes
// OUTDIR/picker-check.txt (PASS / FAIL lines) and OUTDIR/picker-*.png, then exits. Optional STUDIO500_PICKER_CHECK_SIM:
// a .s5s for the Machine Sim File > Open path. Never touches the Projects folder.
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Studio500.Core.Studio;

namespace Studio500.Desktop;

public sealed partial class MainWindow
{
    internal const string PickerCheckEnv = "STUDIO500_PICKER_CHECK";

    async void RunPickerCheck(string dir)
    {
        var log = new System.Text.StringBuilder();
        int pass = 0, fail = 0;
        void C(string label, bool ok, string? detail = null)
        {
            if (ok) pass++; else fail++;
            log.Append(ok ? "PASS " : "FAIL ").Append(label).Append(detail is { Length: > 0 } ? "  [" + detail + "]" : "").Append('\n');
            try { File.WriteAllText(Path.Combine(dir, "picker-check.txt"), log.ToString() + "(running)\n"); } catch { }
        }
        async Task Settle(int ms = 250) { await Task.Delay(ms); Dispatcher.UIThread.RunJobs(); }
        async Task<bool> WaitFor(Func<bool> cond, int ms = 3000) { for (int t = 0; t < ms / 50; t++) { if (cond()) return true; await Task.Delay(50); } return cond(); }
        var scratch = Path.Combine(Path.GetTempPath(), "s5-picker-check-" + Environment.ProcessId);
        var savedRecent = RecentStore.PathOverride;
        var savedRunner = ProjectPickerWindow.ShowInFolderRunner;
        var opened = new List<Window>();
        try
        {
            Directory.CreateDirectory(dir);
            if (Directory.Exists(scratch)) Directory.Delete(scratch, true);
            var src = _doc?.CurrentPath;
            C("setup: a Logic project is open (copied into the scratch folder)", src is not null && File.Exists(src), src);
            byte[] bytes = src is null ? new byte[] { 1, 2, 3 } : File.ReadAllBytes(src);
            string Put(string rel, byte[]? b = null) { var p = Path.Combine(scratch, rel); Directory.CreateDirectory(Path.GetDirectoryName(p)!); File.WriteAllBytes(p, b ?? bytes); return p; }
            var one = Put("Alpha/one.s5l"); var two = Put("Alpha/two.s5l"); Put("Alpha/notes.txt", new byte[] { 1 });
            Put("Beta/sub/deep.s5l"); var keep = Put("original/keep.s5l"); var top = Put("top.s5l"); Put(".hidden/h.s5l");
            RecentStore.PathOverride = Path.Combine(scratch, ".recent", "recent-projects.json");
            RecentStore.Record(one, RecentKind.Logic);

            // ---------------- window, columns, sorting ----------------
            var p = new ProjectPickerWindow(new ProjectPickerOptions { Module = "Logic", Extensions = new[] { ".s5l" }, Root = scratch });
            opened.Add(p);
            p.Show(this); await Settle(600);
            C("window: title \"Open Logic Project\", 760x500, resizable", p.Title == "Open Logic Project" && p.Width == 760 && p.Height == 500 && p.CanResize, p.Title + " " + p.Width + "x" + p.Height);
            C("window: \"Open Project\" with no module, \"Open Machine Sim Project\"", new ProjectPickerOptions().Title == "Open Project"
                && MachineSimWindow.SimPickerOptions(null).Title == "Open Machine Sim Project" && LogicPickerOptions(null).Title == "Open Logic Project");
            C("window: follows the Studio 500 theme", p.RequestedThemeVariant == StudioUi.CurrentVariant);
            var names = p.Entries.Select(e => e.Name).ToList();
            C("list: folders first (alphabetical), then .s5l files; hidden folders and other files left out",
                names.SequenceEqual(new[] { "Alpha", "Beta", "original", "top.s5l" }), string.Join(",", names));
            var heads = p.GetLogicalDescendants().OfType<TextBlock>().Select(t => t.Text).ToList();
            C("list: columns Name, Type, Size, Modified", new[] { "Name", "Type", "Size", "Modified" }.All(heads.Contains));
            var tl = p.Entries.First(e => e.Name == "top.s5l");
            C("list: file row Type .s5l, Size and Modified filled; folder Type Folder",
                tl.Type == ".s5l" && tl.Size == bytes.Length && ProjectPicker.FormatSize(tl.Size).Length > 0 && tl.Modified != default
                && p.Entries.First().Type == ProjectPicker.FolderType, ProjectPicker.FormatSize(tl.Size) + " " + ProjectPicker.FormatModified(tl.Modified));
            C("top bar: Up, Projects, breadcrumb at the root, Filter... box",
                (p.UpButton.Content as string) == "Up" && (p.ProjectsButton.Content as string) == "Projects" && p.CrumbButtons.Count == 1
                && (p.CrumbButtons[0].Content as string) == ProjectPicker.Tilde(scratch) && p.FilterBox.Watermark == "Filter...");
            C("bottom bar: Browse system..., Open (disabled with nothing selected), Cancel",
                (p.BrowseButton.Content as string) == "Browse system..." && (p.OpenButton.Content as string) == "Open" && !p.OpenButton.IsEnabled && (p.CancelButton.Content as string) == "Cancel");
            await Shot(p, Path.Combine(dir, "picker-root.png"));

            // ---------------- navigation ----------------
            p.Select(Path.Combine(scratch, "Alpha"));
            C("open button: disabled with a folder selected", !p.OpenButton.IsEnabled);
            p.Activate(p.Selected);
            await Settle();
            C("double-click / Enter on a folder enters it; breadcrumb grows", p.CurrentFolder == Path.Combine(scratch, "Alpha") && p.CrumbButtons.Count == 2
                && (p.CrumbButtons[1].Content as string) == "Alpha", string.Join(" > ", p.CrumbButtons.Select(b => b.Content)));
            C("list in Alpha: one.s5l, two.s5l (notes.txt hidden)", p.Entries.Select(e => e.Name).SequenceEqual(new[] { "one.s5l", "two.s5l" }));
            p.Select(two);
            C("open button: enabled with a project file selected", p.OpenButton.IsEnabled);
            p.FilterBox.Text = "TWO"; await Settle();
            C("filter: live, case-insensitive (TWO -> two.s5l)", p.Entries.Select(e => e.Name).SequenceEqual(new[] { "two.s5l" }));
            p.FilterBox.Focus(); await Settle(100);
            p.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Back });
            await Settle();
            C("Backspace while typing in Filter does not go up", p.CurrentFolder == Path.Combine(scratch, "Alpha"));
            p.FilterBox.Text = ""; await Settle();
            p.Select(two);
            p.FocusManager?.Focus(null);
            p.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Back });
            await Settle();
            C("Backspace (not in Filter) goes up one folder and selects the folder it came from",
                p.CurrentFolder == scratch && p.Selected?.Name == "Alpha", p.CurrentFolder);
            p.Navigate(Path.Combine(scratch, "Beta", "sub"));
            p.CrumbButtons[1].RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); await Settle();
            C("breadcrumb click jumps to that folder", p.CurrentFolder == Path.Combine(scratch, "Beta"));
            p.UpButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); await Settle();
            C("Up button goes to the parent", p.CurrentFolder == scratch);
            p.Navigate(Path.Combine(scratch, "Beta", "sub"));
            p.ProjectsButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); await Settle();
            C("Projects button jumps back to the root", p.CurrentFolder == scratch);

            // ---------------- right-click menu ----------------
            p.Navigate(Path.Combine(scratch, "Alpha"));
            p.Select(one);
            var menu = p.BuildFileMenu(p.Selected!);
            var items = menu.Items.Select(i => i is Separator ? "-" : ((MenuItem)i!).Header as string).ToList();
            C("file right-click menu: Open, Copy..., Rename..., Delete..., separator, Show in Folder",
                items.SequenceEqual(new[] { "Open", "Copy...", "Rename...", "Delete...", "-", "Show in Folder" }), string.Join(" | ", items));
            string? ranFile = null, ranArgs = null;
            ProjectPickerWindow.ShowInFolderRunner = (f, a) => { ranFile = f; ranArgs = a; };
            ((MenuItem)menu.Items[5]!).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            C("Show in Folder runs xdg-open on the parent folder (Linux)", ranFile == "xdg-open" && ranArgs == "\"" + Path.Combine(scratch, "Alpha") + "\"", ranFile + " " + ranArgs);

            // ---------------- Copy ----------------
            var copyTask = p.CopyAsync(one);
            await WaitFor(() => p.Prompt is not null);
            C("Copy...: name prompt in the same folder, suggests \"one - Copy\"", p.Prompt?.Title == "Copy Project" && p.PromptBox?.Text == "one - Copy", p.PromptBox?.Text);
            await Shot(p.Prompt!, Path.Combine(dir, "picker-copy-prompt.png"));
            p.PromptBox!.Text = "three";
            p.PromptOk!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var copied = await copyTask;
            var three = Path.Combine(scratch, "Alpha", "three.s5l");
            C("Copy: writes three.s5l beside it (extension kept), source kept, same bytes, new file selected",
                copied == three && File.Exists(three) && File.Exists(one) && File.ReadAllBytes(three).SequenceEqual(bytes) && p.Selected?.Path == three, copied);
            var twoBytes = File.ReadAllBytes(two);
            copyTask = p.CopyAsync(one);
            await WaitFor(() => p.Prompt is not null);
            p.PromptBox!.Text = "two.s5l";
            p.PromptOk!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            C("Copy onto an existing name is refused (nothing overwritten)", await copyTask is null && p.StatusText.Contains("already exists", StringComparison.Ordinal)
                && File.ReadAllBytes(two).SequenceEqual(twoBytes), p.StatusText);
            copyTask = p.CopyAsync(one);
            await WaitFor(() => p.Prompt is not null);
            p.PromptCancel!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            C("Copy prompt Cancel copies nothing", await copyTask is null && Directory.GetFiles(Path.Combine(scratch, "Alpha"), "*.s5l").Length == 3);

            // ---------------- Rename ----------------
            var renTask = p.RenameAsync(one);
            await WaitFor(() => p.Prompt is not null);
            C("Rename...: prompt shows the name without extension", p.Prompt?.Title == "Rename Project" && p.PromptBox?.Text == "one", p.PromptBox?.Text);
            p.PromptBox!.Text = "uno";
            p.PromptOk!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var uno = Path.Combine(scratch, "Alpha", "uno.s5l");
            var renamed = await renTask;
            var mru = RecentStore.Load().Select(i => i.Path).ToList();
            C("Rename: one.s5l -> uno.s5l (extension kept); the recent list follows", renamed == uno && File.Exists(uno) && !File.Exists(one)
                && mru.Contains(uno) && !mru.Contains(one), string.Join(",", mru.Select(Path.GetFileName)));
            renTask = p.RenameAsync(uno);
            await WaitFor(() => p.Prompt is not null);
            p.PromptBox!.Text = "three";
            p.PromptOk!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            C("Rename onto an existing name is refused", await renTask is null && File.Exists(uno) && p.StatusText.Contains("already exists", StringComparison.Ordinal), p.StatusText);

            // ---------------- Delete ----------------
            var delTask = p.DeleteAsync(two);
            await WaitFor(() => p.Prompt is not null);
            await Settle(300);
            var texts = p.Prompt!.GetLogicalDescendants().OfType<TextBlock>().Select(t => t.Text ?? "").ToList();
            var btns = p.Prompt.GetLogicalDescendants().OfType<Button>().Select(b => b.Content as string).ToList();
            C("Delete...: confirmation \"Delete Project\" lists the exact full path, buttons Delete and Cancel, no name to type",
                p.Prompt.Title == "Delete Project" && texts.Contains(Path.GetFullPath(two)) && btns.SequenceEqual(new[] { "Delete", "Cancel" })
                && !p.Prompt.GetLogicalDescendants().OfType<TextBox>().Any(), string.Join(" | ", texts));
            var focused = p.Prompt.FocusManager?.GetFocusedElement();
            C("Delete...: Cancel is focused (and the default button)", ReferenceEquals(focused, p.PromptCancel) && p.PromptCancel!.IsDefault && !p.PromptOk!.IsDefault,
                focused?.GetType().Name + " " + (focused as Button)?.Content);
            await Shot(p.Prompt, Path.Combine(dir, "picker-delete-confirm.png"));
            p.PromptCancel!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            C("Delete Cancel: nothing deleted", !await delTask && File.Exists(two));
            delTask = p.DeleteAsync(two);
            await WaitFor(() => p.Prompt is not null);
            p.PromptOk!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            C("Delete confirmed: the file is gone, the list updated", await delTask && !File.Exists(two) && p.Entries.All(e => e.Path != two), p.StatusText);
            p.Select(three);
            (p.ListBox.ContainerFromIndex(p.ListBox.SelectedIndex) as Control ?? p.ListBox).Focus(); await Settle(100);
            if (p.FilterBox.IsFocused) p.FocusManager?.Focus(null);
            var filterFocused = p.FilterBox.IsFocused;
            p.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Delete });
            C("Delete key on a selected file opens the same confirmation", await WaitFor(() => p.Prompt?.Title == "Delete Project"), "selected " + p.Selected?.Name + ", filter focused " + filterFocused + ", status " + p.StatusText);
            p.PromptCancel?.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await Settle();
            C("...and Cancel keeps it", File.Exists(three));

            // ---------------- guards ----------------
            p.Navigate(Path.Combine(scratch, "original"));
            p.Select(keep);
            bool delOrig = await p.DeleteAsync(keep);
            C("original/: Delete refused at once (no confirmation), file kept", !delOrig && File.Exists(keep) && p.Prompt is null && p.StatusText.Contains("original/", StringComparison.Ordinal), p.StatusText);
            C("original/: Rename and Copy refused", await p.RenameAsync(keep) is null && p.Prompt is null && ProjectPicker.Copy(keep, "x", new[] { ".s5l" }, out _) is not null
                && !File.Exists(Path.Combine(scratch, "original", "x.s5l")));
            C("folders are never deleted from the picker", ProjectPicker.Delete(Path.Combine(scratch, "Beta"), null) is not null && Directory.Exists(Path.Combine(scratch, "Beta")));
            var p2 = new ProjectPickerWindow(new ProjectPickerOptions { Module = "Logic", Extensions = new[] { ".s5l" }, Root = scratch, OpenFiles = new[] { top } });
            opened.Add(p2);
            p2.Show(this); await Settle(300);
            C("the file open in the module: Delete and Rename refused", !await p2.DeleteAsync(top) && await p2.RenameAsync(top) is null && File.Exists(top) && p2.Prompt is null, p2.StatusText);

            // ---------------- open / cancel / browse ----------------
            p2.Select(top);
            p2.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Enter });
            await Settle();
            C("Enter on a file opens it (window closes with the path)", p2.ResultPath == top && !p2.IsVisible);
            var p3 = new ProjectPickerWindow(new ProjectPickerOptions { Module = "Logic", Extensions = new[] { ".s5l" }, Root = scratch });
            opened.Add(p3); p3.Show(this); await Settle(300);
            p3.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Escape });
            await Settle();
            C("Escape cancels (no path)", p3.ResultPath is null && !p3.IsVisible);
            var p4 = new ProjectPickerWindow(new ProjectPickerOptions { Module = "Logic", Extensions = new[] { ".s5l" }, Root = scratch });
            opened.Add(p4); p4.Show(this); await Settle(300);
            ProjectPickerWindow.BrowseOverride = _ => Task.FromResult<string?>(Path.Combine(scratch, "Beta", "sub", "deep.s5l"));
            p4.BrowseButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await WaitFor(() => !p4.IsVisible);
            C("Browse system... returns the path the system picker chose", p4.ResultPath == Path.Combine(scratch, "Beta", "sub", "deep.s5l"));
            ProjectPickerWindow.BrowseOverride = null;
            var p5 = new ProjectPickerWindow(new ProjectPickerOptions { Module = "Logic", Extensions = new[] { ".s5l" }, Root = scratch });
            opened.Add(p5); p5.Show(this); await Settle(300);
            p5.Select(top); p5.OpenButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); await Settle();
            C("Open button returns the selected file", p5.ResultPath == top && !p5.IsVisible);
            var dash = new List<string>();
            foreach (var w in new Window[] { p })
                foreach (var t in w.GetLogicalDescendants().OfType<TextBlock>().Select(t => t.Text).Concat(w.GetLogicalDescendants().OfType<Button>().Select(b => b.Content as string)).Append(w.Title))
                    if (t is not null && (t.Contains('\u2014') || t.Contains('\u2013'))) dash.Add(t);
            C("no em or en dashes in the picker text", dash.Count == 0 && !items.Any(i => i!.Contains('\u2014')), string.Join(" | ", dash));
            p.Close();

            // ---------------- Logic File > Open through the picker ----------------
            if (_doc is not null)
            {
                var before = _doc.CurrentPath;
                _ = Dispatcher.UIThread.InvokeAsync(async () =>
                {
                    var w = await WaitWindow<ProjectPickerWindow>();
                    if (w is null) return;
                    w.Navigate(Path.Combine(scratch, "Alpha")); w.Select(uno);
                    w.OpenButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                });
                await OpenProjectDialog(); await Settle(600);
                C("Logic File > Open: the picker titled \"Open Logic Project\" opens the picked .s5l", _doc?.CurrentPath == uno, _doc?.CurrentPath);
                _doc!.Edit("picker check", _ => { });
                UnsavedGuard.AskOverride = (_, _) => Task.FromResult<string?>(UnsavedChanges.Cancel);
                _ = Dispatcher.UIThread.InvokeAsync(async () =>
                {
                    var w = await WaitWindow<ProjectPickerWindow>();
                    if (w is null) return;
                    C("Logic picker starts in the open project's folder and protects the open file", w.CurrentFolder == Path.Combine(scratch, "Alpha")
                        && ProjectPicker.ProtectedReason(uno, LogicPickerOptions(uno).OpenFiles) is not null);
                    w.Select(three); w.OpenButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                });
                await OpenProjectDialog(); await Settle(400);
                C("Logic File > Open with unsaved edits: Save / Don't Save / Cancel asked; Cancel keeps the open project", _doc?.CurrentPath == uno && HasUnsaved);
                UnsavedGuard.AskOverride = (_, _) => Task.FromResult<string?>(UnsavedChanges.DontSave);
                _ = Dispatcher.UIThread.InvokeAsync(async () =>
                {
                    var w = await WaitWindow<ProjectPickerWindow>();
                    if (w is null) return; w.Select(three); w.OpenButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                });
                await OpenProjectDialog(); await Settle(600);
                C("...Don't Save opens the picked project", _doc?.CurrentPath == three);
                UnsavedGuard.AskOverride = null;
                if (before is not null) OpenPath(before);
            }

            // ---------------- Machine Sim File > Open through the picker ----------------
            var simSrc = Environment.GetEnvironmentVariable("STUDIO500_PICKER_CHECK_SIM");
            if (simSrc is { Length: > 0 } && File.Exists(simSrc))
            {
                var s1 = Put("SimA/first.s5s", File.ReadAllBytes(simSrc)); var s2 = Put("SimA/second.s5s", File.ReadAllBytes(simSrc));
                var sim = (MachineSimWindow)MachineSimLaunch.Create(s1, null, null, null);
                opened.Add(sim);
                sim.Show(); await Settle(600);
                _ = Dispatcher.UIThread.InvokeAsync(async () =>
                {
                    var w = await WaitWindow<ProjectPickerWindow>();
                    if (w is null) return;
                    C("Machine Sim picker: \"Open Machine Sim Project\", .s5s only, starts in the open sim's folder",
                        w.Title == "Open Machine Sim Project" && w.CurrentFolder == Path.Combine(scratch, "SimA") && w.Entries.All(e => e.IsFolder || e.Type == ".s5s"));
                    w.Select(s2); w.OpenButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                });
                // OpenPath may tell about disabled I/O rows (a modal message): note it and close it.
                string? simMsg = null;
                var watch = true;
                _ = Dispatcher.UIThread.InvokeAsync(async () =>
                {
                    while (watch)
                    {
                        if (Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime l2)
                            foreach (var mw2 in l2.Windows.Where(x => x.IsVisible && x is not ProjectPickerWindow && x is not MachineSimWindow && x is not MainWindow).ToList())
                            { simMsg = mw2.Title; mw2.Close(); }
                        await Task.Delay(150);
                    }
                });
                await sim.OpenDialogForCheck(); await Settle(600);
                watch = false;
                if (simMsg is not null) C("Machine Sim open message shown and closed (info)", true, simMsg);
                C("Machine Sim File > Open: opens the picked .s5s and the sim stays stopped", sim.PathForCheck == s2 && !sim.SimRunningForCheck, sim.PathForCheck);
                sim.Close();
            }
            else C("Machine Sim: STUDIO500_PICKER_CHECK_SIM points at a .s5s", false, simSrc);
        }
        catch (Exception ex) { C("exception", false, ex.ToString()); }
        finally
        {
            ProjectPickerWindow.ShowInFolderRunner = savedRunner;
            ProjectPickerWindow.BrowseOverride = null;
            UnsavedGuard.AskOverride = null;
            RecentStore.PathOverride = savedRecent;
            foreach (var w in opened) try { if (w.IsVisible) w.Close(); } catch { }
            try { if (Directory.Exists(scratch)) Directory.Delete(scratch, true); } catch { }
        }
        C("cleanup: the scratch folder is removed", !Directory.Exists(scratch), scratch);
        log.Append($"picker check: {pass} PASS, {fail} FAIL\n");
        try { File.WriteAllText(Path.Combine(dir, "picker-check.txt"), log.ToString()); } catch { }
        UnsavedGuard.AskOverride = (_, _) => Task.FromResult<string?>(UnsavedChanges.DontSave);
        CloseChildWindows();
        if (Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime lt) lt.Shutdown(fail == 0 ? 0 : 1);
    }

    static async Task<T?> WaitWindow<T>(int ms = 4000) where T : Window
    {
        for (int t = 0; t < ms / 50; t++)
        {
            if (Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime lt && lt.Windows.OfType<T>().FirstOrDefault(w => w.IsVisible) is { } w)
            { await Task.Delay(200); return w; }
            await Task.Delay(50);
        }
        return null;
    }
}
