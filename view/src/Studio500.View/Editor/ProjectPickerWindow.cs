// Copyright (c) Bartlow Enterprises Ltd. All rights reserved.
// Studio 500 Project Picker window. Layout, keys and menu match the suite's
// ProjectPickerWindow in the Studio 500 suite so Logic, Machine Sim, the Launcher and View look the same.
// Rules (listing, names, Copy / Rename / Delete) live in Studio500.View.Comms.ProjectPicker and go through
// ProjectManager (shipped projects, legacy pairs, Logic/, Sim/ stay refused). Recent follows File > Recent.
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Studio500.View.Comms;

namespace Studio500.View.Editor;

/// <summary>The Studio 500 Project Picker window. <see cref="Pick"/> returns the chosen file, or null.</summary>
public sealed class ProjectPickerWindow : Window
{
    readonly ProjectPickerOptions _opt;
    readonly string _root;
    string _folder;
    readonly TextBox _filter = new() { Watermark = ProjectPicker.FilterWatermark, Width = 210, VerticalAlignment = VerticalAlignment.Center };
    readonly StackPanel _crumbs = new() { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
    readonly ListBox _list = new() { SelectionMode = SelectionMode.Single };
    readonly Button _up = new() { Content = "Up" };
    readonly Button _projects = new() { Content = "Projects" };
    readonly Button _open = new() { Content = "Open", MinWidth = 90, IsDefault = false, IsEnabled = false };
    readonly Button _cancel = new() { Content = "Cancel", MinWidth = 90, IsCancel = true };
    readonly Button _browse = new() { Content = "Browse system..." };
    readonly TextBlock _status = new() { VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(12, 0) };

    /// <summary>The picked project file (null = cancelled).</summary>
    public string? ResultPath { get; private set; }
    public string CurrentFolder => _folder;
    public string RootFolder => _root;
    public IReadOnlyList<PickerEntry> Entries { get; private set; } = Array.Empty<PickerEntry>();
    public PickerEntry? Selected => (_list.SelectedItem as ListBoxItem)?.Tag as PickerEntry;
    public string StatusText => _status.Text ?? "";

    // Checks (box GUI check) and View mirroring: the controls and the prompt that is open now.
    internal TextBox FilterBox => _filter;
    internal ListBox ListBox => _list;
    internal Button OpenButton => _open;
    internal Button CancelButton => _cancel;
    internal Button BrowseButton => _browse;
    internal Button UpButton => _up;
    internal Button ProjectsButton => _projects;
    internal IReadOnlyList<Button> CrumbButtons => _crumbs.Children.OfType<Button>().ToList();
    internal Window? Prompt { get; private set; }
    internal TextBox? PromptBox { get; private set; }
    internal Button? PromptOk { get; private set; }
    internal Button? PromptCancel { get; private set; }
    internal ContextMenu? LastMenu { get; private set; }
    /// <summary>Show in Folder runner (default: start the process). Checks replace it.</summary>
    public static Action<string, string> ShowInFolderRunner { get; set; } = (f, a) => ProjectPicker.ShowInFolderRunner(f, a);
    /// <summary>Browse system... override (checks); default the native OS picker.</summary>
    public static Func<ProjectPickerWindow, Task<string?>>? BrowseOverride { get; set; }

    public ProjectPickerWindow(ProjectPickerOptions opt)
    {
        DesignerUi.StyleWindow(this);
        _opt = opt;
        _root = Path.GetFullPath(string.IsNullOrWhiteSpace(opt.Root) ? ProjectPicker.DefaultRoot() : opt.Root);
        _folder = opt.StartFolder is { } s && Directory.Exists(s) ? Path.GetFullPath(s) : _root;
        Title = opt.Title;
        Width = 760; Height = 500; MinWidth = 520; MinHeight = 320; CanResize = true;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Icon = AppIcon.Icon;
        Background = DesignerUi.Surface; Foreground = DesignerUi.Text;

        // top bar
        var top = new DockPanel { Margin = new Thickness(10, 10, 10, 6), LastChildFill = true };
        var left = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        left.Children.Add(_up); left.Children.Add(_projects);
        ToolTip.SetTip(_up, "Up one folder (Backspace)");
        ToolTip.SetTip(_projects, "Back to the Projects folder (" + ProjectPicker.Tilde(_root) + ")");
        DockPanel.SetDock(left, Dock.Left);
        DockPanel.SetDock(_filter, Dock.Right);
        top.Children.Add(left); top.Children.Add(_filter);
        top.Children.Add(new ScrollViewer { Content = _crumbs, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled, Margin = new Thickness(10, 0) });

        // header + list
        var header = Row("Name", "Type", "Size", "Modified", header: true);
        var listArea = new DockPanel { Margin = new Thickness(10, 0, 10, 0) };
        var headerBorder = new Border { Child = header, BorderBrush = DesignerUi.Outline, BorderThickness = new Thickness(0, 0, 0, 1), Padding = new Thickness(8, 4) };
        DockPanel.SetDock(headerBorder, Dock.Top);
        listArea.Children.Add(headerBorder);
        _list.Background = DesignerUi.Card;
        listArea.Children.Add(_list);

        // bottom bar
        var bottom = new DockPanel { Margin = new Thickness(10, 8, 10, 10) };
        DockPanel.SetDock(_browse, Dock.Left);
        ToolTip.SetTip(_browse, "Use the system file picker instead");
        var right = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        right.Children.Add(_open); right.Children.Add(_cancel);
        DockPanel.SetDock(right, Dock.Right);
        _open.Classes.Add("accent");
        bottom.Children.Add(_browse); bottom.Children.Add(right); bottom.Children.Add(_status);

        var root = new DockPanel();
        DockPanel.SetDock(top, Dock.Top); DockPanel.SetDock(bottom, Dock.Bottom);
        root.Children.Add(top); root.Children.Add(bottom); root.Children.Add(listArea);
        Content = root;

        _up.Click += (_, _) => GoUp();
        _projects.Click += (_, _) => Navigate(_root);
        _filter.TextChanged += (_, _) => Refresh();
        _list.SelectionChanged += (_, _) => UpdateButtons();
        _list.DoubleTapped += (_, _) => Activate(Selected);
        _open.Click += (_, _) => { if (Selected is { IsFolder: false } e) Finish(e.Path); };
        _cancel.Click += (_, _) => { ResultPath = null; Close(); };
        _browse.Click += async (_, _) => await BrowseSystem();
        AddHandler(KeyDownEvent, OnKey, RoutingStrategies.Tunnel);
        _list.ContextRequested += OnContext;
        Opened += (_, _) => _list.Focus();
        Refresh();
    }

    /// <summary>Show the picker over <paramref name="owner"/>; the chosen project file or null.</summary>
    public static async Task<string?> Pick(Window owner, ProjectPickerOptions opt)
    {
        var w = new ProjectPickerWindow(opt);
        await w.ShowDialog(owner);
        return w.ResultPath;
    }

    Grid Row(string a, string b, string c, string d, bool header = false, Control? nameCell = null)
    {
        var g = new Grid { ColumnDefinitions = new ColumnDefinitions("*,100,90,140") };
        Control Cell(string t, int col, bool right = false)
        {
            var tb = new TextBlock { Text = t, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis,
                HorizontalAlignment = right ? HorizontalAlignment.Right : HorizontalAlignment.Left, Margin = new Thickness(right ? 0 : 0, 0, right ? 12 : 0, 0) };
            if (header) { tb.FontWeight = FontWeight.SemiBold; tb.Foreground = DesignerUi.Muted; }
            Grid.SetColumn(tb, col);
            return tb;
        }
        Control first = nameCell ?? Cell(a, 0);
        Grid.SetColumn(first, 0);
        g.Children.Add(first); g.Children.Add(Cell(b, 1)); g.Children.Add(Cell(c, 2, right: true)); g.Children.Add(Cell(d, 3));
        return g;
    }

    Control NameCell(PickerEntry e)
    {
        var badgeText = e.IsFolder ? "DIR" : e.Type.TrimStart('.').ToUpperInvariant();
        if (badgeText.Length > 4) badgeText = badgeText[..4];
        var badge = new Border
        {
            Width = 38, Height = 18, CornerRadius = new CornerRadius(3), Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center,
            Background = e.IsFolder ? Dc.Banner : Dc.Steel,
            Child = new TextBlock { Text = badgeText, FontSize = 10, FontWeight = FontWeight.Bold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                Foreground = e.IsFolder ? Dc.BannerText : Dc.Text },
        };
        var sp = new StackPanel { Orientation = Orientation.Horizontal };
        sp.Children.Add(badge);
        sp.Children.Add(new TextBlock { Text = e.Name, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, FontWeight = e.IsFolder ? FontWeight.SemiBold : FontWeight.Normal });
        return sp;
    }

    /// <summary>Re-read the folder with the filter; keeps the selection when it is still there.</summary>
    public void Refresh(string? select = null)
    {
        var keep = select ?? Selected?.Path;
        Entries = ProjectPicker.List(_folder, _opt.Extensions, _filter.Text);
        var items = new List<ListBoxItem>();
        foreach (var e in Entries)
            items.Add(new ListBoxItem
            {
                Tag = e, Padding = new Thickness(8, 3),
                Content = Row(e.Name, e.Type, ProjectPicker.FormatSize(e.Size), e.Modified == default ? "" : ProjectPicker.FormatModified(e.Modified), nameCell: NameCell(e)),
            });
        _list.ItemsSource = items;
        if (keep is not null) _list.SelectedItem = items.FirstOrDefault(i => (i.Tag as PickerEntry)?.Path == keep);
        FillCrumbs();
        _up.IsEnabled = Directory.GetParent(_folder) is not null;
        UpdateButtons();
    }

    void FillCrumbs()
    {
        _crumbs.Children.Clear();
        var crumbs = ProjectPicker.Crumbs(_root, _folder);
        for (int i = 0; i < crumbs.Count; i++)
        {
            if (i > 0) _crumbs.Children.Add(new TextBlock { Text = ">", Foreground = DesignerUi.Muted, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0) });
            var (label, path) = crumbs[i];
            var b = new Button { Content = label, Padding = new Thickness(6, 2), Background = Brushes.Transparent, BorderThickness = new Thickness(0), Tag = path,
                FontWeight = i == crumbs.Count - 1 ? FontWeight.SemiBold : FontWeight.Normal };
            ToolTip.SetTip(b, path);
            b.Click += (_, _) => Navigate(path);
            _crumbs.Children.Add(b);
        }
    }

    void UpdateButtons() => _open.IsEnabled = Selected is { IsFolder: false } e && ProjectPicker.Matches(e.Path, _opt.Extensions);

    void SetStatus(string? text, bool error = false)
    {
        _status.Text = text ?? "";
        _status.Foreground = error ? DesignerUi.Danger : DesignerUi.Muted;
    }

    /// <summary>Show a folder (clears the filter and the message).</summary>
    public void Navigate(string folder)
    {
        if (!Directory.Exists(folder)) { SetStatus(folder + " is not there.", true); return; }
        _folder = Path.GetFullPath(folder);
        _filter.Text = "";
        SetStatus(null);
        Refresh();
    }

    public void GoUp()
    {
        var parent = Directory.GetParent(_folder);
        if (parent is null) return;
        var from = _folder;
        Navigate(parent.FullName);
        _list.SelectedItem = _list.Items.OfType<ListBoxItem>().FirstOrDefault(i => (i.Tag as PickerEntry)?.Path == from);
    }

    /// <summary>Select the row for <paramref name="path"/> (checks and keyboard).</summary>
    public bool Select(string path)
    {
        var it = _list.Items.OfType<ListBoxItem>().FirstOrDefault(i => string.Equals((i.Tag as PickerEntry)?.Path, path, StringComparison.Ordinal));
        _list.SelectedItem = it;
        return it is not null;
    }

    /// <summary>Double-click / Enter: a folder is entered, a project file is opened.</summary>
    public void Activate(PickerEntry? e)
    {
        if (e is null) return;
        if (e.IsFolder) Navigate(e.Path);
        else if (ProjectPicker.Matches(e.Path, _opt.Extensions)) Finish(e.Path);
    }

    void Finish(string path) { ResultPath = path; Close(); }

    void OnKey(object? sender, KeyEventArgs e)
    {
        if (Prompt is not null) return;
        bool inFilter = _filter.IsFocused;
        switch (e.Key)
        {
            case Key.Enter:
                if (Selected is { } s) { Activate(s); e.Handled = true; }
                break;
            case Key.Escape:
                ResultPath = null; Close(); e.Handled = true;
                break;
            case Key.Back when !inFilter:
                GoUp(); e.Handled = true;
                break;
            case Key.Delete when !inFilter:
                if (Selected is { IsFolder: false } f) { _ = DeleteAsync(f.Path); e.Handled = true; }
                break;
        }
    }

    void OnContext(object? sender, ContextRequestedEventArgs e)
    {
        // the row under the pointer is selected first, so the menu is always for the file that was right-clicked
        if (e.Source is Control c && c.FindAncestorOfType<ListBoxItem>(includeSelf: true) is { } row) _list.SelectedItem = row;
        if (Selected is not { IsFolder: false } f) return;
        var menu = BuildFileMenu(f);
        menu.Open(_list);
        e.Handled = true;
    }

    /// <summary>The project file right-click menu: Open, Copy..., Rename..., Delete..., separator, Show in Folder.</summary>
    internal ContextMenu BuildFileMenu(PickerEntry f)
    {
        MenuItem Mi(string h, Action a) { var m = new MenuItem { Header = h }; m.Click += (_, _) => a(); return m; }
        var menu = new ContextMenu
        {
            ItemsSource = new object[]
            {
                Mi("Open", () => Finish(f.Path)),
                Mi("Copy...", () => _ = CopyAsync(f.Path)),
                Mi("Rename...", () => _ = RenameAsync(f.Path)),
                Mi("Delete...", () => _ = DeleteAsync(f.Path)),
                new Separator(),
                Mi("Show in Folder", () => { var (file, args) = ProjectPicker.ShowInFolderCommand(f.Path); ShowInFolderRunner(file, args); }),
            }
        };
        LastMenu = menu;
        return menu;
    }

    async Task BrowseSystem()
    {
        string? path;
        if (BrowseOverride is { } o) path = await o(this);
        else
        {
            var pats = _opt.Extensions.SelectMany(x => new[] { "*" + x.ToLowerInvariant(), "*" + x.ToUpperInvariant() }).Concat(_opt.BrowsePatterns).Distinct().ToArray();
            var start = await StorageProvider.TryGetFolderFromPathAsync(_folder);
            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = Title, AllowMultiple = false, SuggestedStartLocation = start,
                FileTypeFilter = new[] { new FilePickerFileType("Studio 500 " + (_opt.Module ?? "project") + " files") { Patterns = pats } },
            });
            path = files.Count > 0 ? files[0].Path.LocalPath : null;
        }
        if (!string.IsNullOrWhiteSpace(path)) Finish(path);
    }

    // ---------------- Copy / Rename / Delete ----------------

    internal async Task<string?> CopyAsync(string path)
    {
        var name = await AskName("Copy Project", "Copy " + Path.GetFileName(path) + " to a new name in the same folder:", path, ProjectPicker.SuggestCopyName(path, _opt.Extensions));
        if (name is null) return null;
        var err = ProjectPicker.Copy(path, name, _opt.Extensions, out var target);
        if (err is not null) { SetStatus(err, true); return null; }
        Refresh(target);
        SetStatus("Copied to " + Path.GetFileName(target));
        return target;
    }

    internal async Task<string?> RenameAsync(string path)
    {
        if (ProjectPicker.ProtectedReason(path, _opt.OpenFiles) is { } why) { SetStatus(why, true); return null; }
        var name = await AskName("Rename Project", "Rename " + Path.GetFileName(path) + " in the same folder:", path, ProjectPicker.BaseName(path, _opt.Extensions));
        if (name is null) return null;
        var err = ProjectPicker.Rename(path, name, _opt.Extensions, _opt.OpenFiles, out var target, _opt.Recent);
        if (err is not null) { SetStatus(err, true); return null; }
        Refresh(target);
        SetStatus("Renamed to " + Path.GetFileName(target));
        return target;
    }

    /// <summary>Delete...: refuses guarded files at once; otherwise the confirmation lists the full path with Delete and
    /// Cancel (Cancel focused, Enter = Cancel). True when the file was deleted.</summary>
    internal async Task<bool> DeleteAsync(string path)
    {
        var (paths, refusal) = ProjectPicker.DeletePlan(path, _opt.OpenFiles);
        if (refusal is not null) { SetStatus("Not deleted. " + refusal, true); return false; }
        if (!await ConfirmDelete(paths.Count > 0 ? paths : new[] { Path.GetFullPath(path) })) { SetStatus("Delete cancelled. Nothing was deleted."); return false; }
        var err = ProjectPicker.Delete(path, _opt.OpenFiles, _opt.Recent);
        if (err is not null) { SetStatus(err, true); return false; }
        Refresh();
        SetStatus("Deleted " + Path.GetFullPath(path));
        return true;
    }

    Window PromptWindow(string title, Control body, Button ok, Button cancel)
    {
        var bar = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 14, 0, 0) };
        bar.Children.Add(ok); bar.Children.Add(cancel);
        var panel = new DockPanel { Margin = new Thickness(16) };
        DockPanel.SetDock(bar, Dock.Bottom);
        panel.Children.Add(bar); panel.Children.Add(body);
        var w = new Window
        {
            Title = title, Width = 520, SizeToContent = SizeToContent.Height, CanResize = false, ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Background = DesignerUi.Surface, Foreground = DesignerUi.Text, Content = panel, Icon = AppIcon.Icon,
        };
        DesignerUi.StyleWindow(w);
        return w;
    }

    async Task<string?> AskName(string title, string question, string source, string suggestion)
    {
        string? result = null;
        var ext = ProjectPicker.TypeOf(source, false, _opt.Extensions);
        var box = new TextBox { Text = suggestion, MinWidth = 300 };
        var body = new StackPanel { Spacing = 8 };
        body.Children.Add(new TextBlock { Text = question, TextWrapping = TextWrapping.Wrap });
        var line = new DockPanel();
        var extText = new TextBlock { Text = ext, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 0, 0), Foreground = DesignerUi.Muted };
        DockPanel.SetDock(extText, Dock.Right);
        line.Children.Add(extText); line.Children.Add(box);
        body.Children.Add(line);
        body.Children.Add(new TextBlock { Text = "Folder: " + Path.GetDirectoryName(source), Foreground = DesignerUi.Muted, TextWrapping = TextWrapping.Wrap, FontSize = 12 });
        var ok = new Button { Content = title.StartsWith("Copy", StringComparison.Ordinal) ? "Copy" : "Rename", MinWidth = 90, IsDefault = true };
        var cancel = new Button { Content = "Cancel", MinWidth = 90, IsCancel = true };
        var w = PromptWindow(title, body, ok, cancel);
        ok.Click += (_, _) => { result = box.Text; w.Close(); };
        cancel.Click += (_, _) => w.Close();
        w.Opened += (_, _) => { box.Focus(); box.SelectAll(); };
        Prompt = w; PromptBox = box; PromptOk = ok; PromptCancel = cancel;
        try { await w.ShowDialog(this); }
        finally { Prompt = null; PromptBox = null; PromptOk = null; PromptCancel = null; }
        return result;
    }

    /// <summary>The delete confirmation: title "Delete Project", the exact full path(s), Delete and Cancel, Cancel focused.</summary>
    async Task<bool> ConfirmDelete(IReadOnlyList<string> paths)
    {
        bool yes = false;
        var body = new StackPanel { Spacing = 8 };
        body.Children.Add(new TextBlock { Text = ProjectPicker.DeleteQuestion, TextWrapping = TextWrapping.Wrap, FontWeight = FontWeight.SemiBold });
        foreach (var p in paths)
            body.Children.Add(new SelectableTextBlock { Text = p, FontFamily = new FontFamily("DejaVu Sans Mono, Consolas, monospace"), TextWrapping = TextWrapping.Wrap, Foreground = DesignerUi.Danger });
        var del = new Button { Content = "Delete", MinWidth = 90 };
        var cancel = new Button { Content = "Cancel", MinWidth = 90, IsCancel = true, IsDefault = true };
        var w = PromptWindow(ProjectPicker.DeleteTitle, body, del, cancel);
        del.Click += (_, _) => { yes = true; w.Close(); };
        cancel.Click += (_, _) => w.Close();
        w.Opened += (_, _) => Dispatcher.UIThread.Post(() => cancel.Focus(), DispatcherPriority.Input);
        Prompt = w; PromptOk = del; PromptCancel = cancel;
        try { await w.ShowDialog(this); }
        finally { Prompt = null; PromptOk = null; PromptCancel = null; }
        return yes;
    }
}
