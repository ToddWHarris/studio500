// Copyright (c) Bartlow Enterprises Ltd. All rights reserved.
// Studio 500 Project Picker (Logic 1.7.10 / Launcher 1.1.13, the team spec agreed with View so Logic, Machine Sim,
// the Launcher and View look and behave the same). One standalone file: ProjectPicker (no UI: listing, filter, names,
// guards, Copy / Rename / Delete) and ProjectPickerWindow (Avalonia). Depends only on Avalonia, StudioUi (theme colors) and
// Studio500.Core.Studio (ProjectsFolder, RecentStore), so View can mirror it.
//
//   Window   ~760x500, resizable, "Open <Module> Project" ("Open Project" with no module), Studio 500 dark / light.
//   Top      Up, Projects (back to the Projects folder), clickable breadcrumb, Filter... (live, case-insensitive).
//   List     Name (badge + name), Type (Folder or extension), Size, Modified. Folders first, then the caller's project
//            files, each alphabetical. Double-click a folder enters it; double-click a file opens it.
//   Right-click a project file: Open, Copy..., Rename..., Delete..., separator, Show in Folder.
//            Copy / Rename ask for a new name in the same folder, keep the extension, never overwrite.
//            Delete lists the exact full path with Delete and Cancel (Cancel focused); no typing the project name.
//            Nothing in an original/ or References folder, under the legacy references folder or the legacy View install folder, or the file open now in the
//            module is copied into, renamed or deleted. Folders are never deleted.
//   Keys     Enter open, Delete delete (file), Backspace up (not while typing in Filter), Escape cancel.
//   Bottom   Browse system... (native picker) on the left; Open (only with a project file selected) and Cancel.
using System.Diagnostics;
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
using Studio500.Core.Studio;

namespace Studio500.Desktop;

/// <summary>What the caller wants: the module name for the title, the project extensions it opens, and optional extras.</summary>
public sealed class ProjectPickerOptions
{
    /// <summary>"Logic", "Machine Sim", "View" or null (title "Open Project").</summary>
    public string? Module { get; init; }
    /// <summary>Project file extensions listed and opened (".s5l", ".s5s", ".s5v", ".s5r", ".hmi.json", ...).</summary>
    public IReadOnlyList<string> Extensions { get; init; } = Array.Empty<string>();
    /// <summary>Top folder (Projects button, first breadcrumb). Default: the Projects folder, else $HOME.</summary>
    public string? Root { get; init; }
    /// <summary>Folder shown first (default the root).</summary>
    public string? StartFolder { get; init; }
    /// <summary>Files open in the calling module now: Rename and Delete refuse them.</summary>
    public IReadOnlyList<string> OpenFiles { get; init; } = Array.Empty<string>();
    /// <summary>Extra native picker patterns for Browse system... (for example "*.hmi.json"); the extensions are always in.</summary>
    public IReadOnlyList<string> BrowsePatterns { get; init; } = Array.Empty<string>();
    public string Title => string.IsNullOrWhiteSpace(Module) ? "Open Project" : "Open " + Module + " Project";
}

/// <summary>One row of the list.</summary>
public sealed record PickerEntry(string Path, string Name, bool IsFolder, string Type, long? Size, DateTime Modified);

/// <summary>The picker rules with no UI (Verify drives these directly).</summary>
public static class ProjectPicker
{
    public const string FolderType = "Folder";
    public const string FilterWatermark = "Filter...";

    static string Home => Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

    /// <summary>The Projects folder (~/Bartlow/Projects or the Launcher setting) when it exists, else $HOME.</summary>
    public static string DefaultRoot()
    {
        try { var p = ProjectsFolder.Current(); if (Directory.Exists(p)) return Path.GetFullPath(p); } catch { }
        return Home;
    }

    /// <summary>True when the file name ends with one of the extensions (case-insensitive; ".hmi.json" style allowed).</summary>
    public static bool Matches(string path, IReadOnlyList<string> exts) =>
        exts.Any(e => path.EndsWith(e, StringComparison.OrdinalIgnoreCase) && Path.GetFileName(path).Length > e.Length);

    /// <summary>Type column: "Folder", the longest matching caller extension (lower case), else the file extension.</summary>
    public static string TypeOf(string path, bool isFolder, IReadOnlyList<string> exts)
    {
        if (isFolder) return FolderType;
        var e = exts.Where(x => path.EndsWith(x, StringComparison.OrdinalIgnoreCase)).OrderByDescending(x => x.Length).FirstOrDefault();
        return (e ?? Path.GetExtension(path)).ToLowerInvariant();
    }

    public static string FormatSize(long? bytes) => bytes switch
    {
        null => "",
        < 1024 => bytes + " B",
        < 1024 * 1024 => (bytes.Value / 1024.0).ToString("0.#", CultureInfo.InvariantCulture) + " KB",
        _ => (bytes.Value / (1024.0 * 1024)).ToString("0.#", CultureInfo.InvariantCulture) + " MB",
    };

    public static string FormatModified(DateTime local) => local.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);

    /// <summary>Folders (not hidden) first, then the project files, each by name (case-insensitive); filter = name contains.</summary>
    public static List<PickerEntry> List(string folder, IReadOnlyList<string> exts, string? filter = null)
    {
        var list = new List<PickerEntry>();
        bool Keep(string name) => !name.StartsWith('.') && (string.IsNullOrWhiteSpace(filter) || name.Contains(filter.Trim(), StringComparison.OrdinalIgnoreCase));
        try
        {
            foreach (var d in Directory.EnumerateDirectories(folder).OrderBy(Path.GetFileName, StringComparer.OrdinalIgnoreCase))
            {
                var n = Path.GetFileName(d);
                if (!Keep(n)) continue;
                DateTime m; try { m = Directory.GetLastWriteTime(d); } catch { m = default; }
                list.Add(new PickerEntry(d, n, true, FolderType, null, m));
            }
            foreach (var f in Directory.EnumerateFiles(folder).Where(f => Matches(f, exts)).OrderBy(Path.GetFileName, StringComparer.OrdinalIgnoreCase))
            {
                var n = Path.GetFileName(f);
                if (!Keep(n)) continue;
                long? size = null; DateTime m = default;
                try { var fi = new FileInfo(f); size = fi.Length; m = fi.LastWriteTime; } catch { }
                list.Add(new PickerEntry(f, n, false, TypeOf(f, false, exts), size, m));
            }
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException) { }
        return list;
    }

    /// <summary>Breadcrumb (label, folder): the root (as ~/...) and each folder below it; outside the root, from "/".</summary>
    public static List<(string Label, string Path)> Crumbs(string root, string current)
    {
        var crumbs = new List<(string, string)>();
        root = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar);
        current = Path.GetFullPath(current).TrimEnd(Path.DirectorySeparatorChar);
        if (current.Length == 0) current = Path.DirectorySeparatorChar.ToString();
        string start; string at;
        if (string.Equals(current, root, StringComparison.Ordinal) || current.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.Ordinal))
        {
            start = root; crumbs.Add((Tilde(root), root)); at = root;
        }
        else
        {
            start = Path.GetPathRoot(current) ?? "/"; crumbs.Add((start, start)); at = start;
        }
        var rest = current.Length > start.Length ? current[start.Length..].Trim(Path.DirectorySeparatorChar) : "";
        foreach (var seg in rest.Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries))
        {
            at = Path.Combine(at, seg);
            crumbs.Add((seg, at));
        }
        return crumbs;
    }

    /// <summary>"~/Bartlow/Projects" for a path under $HOME.</summary>
    public static string Tilde(string path)
    {
        var h = Home.TrimEnd(Path.DirectorySeparatorChar);
        if (h.Length > 0 && (path == h || path.StartsWith(h + Path.DirectorySeparatorChar, StringComparison.Ordinal))) return "~" + path[h.Length..];
        return path;
    }

    /// <summary>The file name the new name becomes: same folder, the source extension kept ("B" or "B.s5l" -> "B.s5l").</summary>
    public static string TargetName(string source, string newName, IReadOnlyList<string> exts)
    {
        var ext = TypeOf(source, false, exts);
        var n = newName.Trim();
        if (n.EndsWith(ext, StringComparison.OrdinalIgnoreCase)) n = n[..^ext.Length];
        // keep the extension's real case from the source file
        var srcExt = Path.GetFileName(source)[^ext.Length..];
        return n + srcExt;
    }

    /// <summary>Base name shown in the Copy / Rename box (no extension).</summary>
    public static string BaseName(string source, IReadOnlyList<string> exts)
    {
        var name = Path.GetFileName(source);
        var ext = TypeOf(source, false, exts);
        return name.Length > ext.Length ? name[..^ext.Length] : name;
    }

    /// <summary>Copy name suggestion: "NAME - Copy", "NAME - Copy 2", ... (first one that does not exist).</summary>
    public static string SuggestCopyName(string source, IReadOnlyList<string> exts)
    {
        var b = BaseName(source, exts);
        var dir = Path.GetDirectoryName(source)!;
        for (int i = 1; ; i++)
        {
            var n = b + " - Copy" + (i == 1 ? "" : " " + i);
            if (!File.Exists(Path.Combine(dir, TargetName(source, n, exts)))) return n;
        }
    }

    /// <summary>Why Copy, Rename or Delete must not touch this path (null = allowed): original/ and References folders,
    /// the protected folders below, a folder, or a file open in the module now.</summary>
    public static string? ProtectedReason(string path, IReadOnlyList<string>? openFiles = null)
    {
        string full;
        try { full = Path.GetFullPath(path); } catch { return "Not a valid path."; }
        if (Directory.Exists(full)) return "Folders are not changed from the Project Picker.";
        if (full.EndsWith(".rss", StringComparison.OrdinalIgnoreCase))
            return "RSLogix 500 .RSS projects are never changed from Studio 500. Open it (read-only) and use File > Save As for a Studio 500 copy.";
        var segs = full.Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries);
        if (segs.Any(s => string.Equals(s, "original", StringComparison.OrdinalIgnoreCase)))
            return "This file is in an original/ folder. Original files are kept as they are: copy it somewhere else by hand if you need a working copy.";
        if (segs.Any(s => string.Equals(s, "References", StringComparison.OrdinalIgnoreCase)))
            return "This file is in a References folder, which is never changed.";
        var h = Home.TrimEnd(Path.DirectorySeparatorChar);
        // Folders from installs made before the rename (a references folder and the old View install folder).
        foreach (var keep in new[] { Path.Combine(h, Studio500.Core.LegacyNames.ReferencesFolder), Path.Combine(h, "Bartlow", Studio500.Core.LegacyNames.ViewInstallFolder) })
            if (full.StartsWith(keep + Path.DirectorySeparatorChar, StringComparison.Ordinal))
                return Tilde(keep) + " is never changed from Studio 500.";
        if (openFiles is not null && openFiles.Any(o => !string.IsNullOrWhiteSpace(o) && string.Equals(Path.GetFullPath(o), full, StringComparison.Ordinal)))
            return Path.GetFileName(full) + " is open now. Close it first.";
        return null;
    }

    /// <summary>Check a new name: not empty, no folder parts or bad characters, target must not exist. Returns the
    /// error, or null with <paramref name="target"/> set.</summary>
    public static string? CheckNewName(string source, string newName, IReadOnlyList<string> exts, out string target)
    {
        target = "";
        var n = (newName ?? "").Trim();
        if (n.Length == 0) return "Type a name.";
        if (n.IndexOfAny(new[] { '/', '\\' }) >= 0 || n.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || n is "." or "..")
            return "The name cannot contain / or \\ or other characters a file name cannot have.";
        var file = TargetName(source, n, exts);
        if (file.Length <= TypeOf(source, false, exts).Length) return "Type a name.";
        target = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(source))!, file);
        // case-insensitive, so c.s5l is refused next to C.S5L (Linux would allow both and confuse Open)
        var dir = Path.GetDirectoryName(target)!;
        var clash = Directory.EnumerateFileSystemEntries(dir).Select(Path.GetFileName)
            .FirstOrDefault(n => string.Equals(n, file, StringComparison.OrdinalIgnoreCase));
        if (clash is not null) return clash + " already exists in this folder. Nothing was overwritten.";
        return null;
    }

    /// <summary>Copy to a new name in the same folder (never overwrites). Error text, or null when copied.</summary>
    public static string? Copy(string source, string newName, IReadOnlyList<string> exts, out string target)
    {
        target = "";
        // the copy is written beside the source, so the same folder guards apply (an open file may be copied)
        if (ProtectedReason(source) is { } why) return why;
        var err = CheckNewName(source, newName, exts, out target);
        if (err is not null) return err;
        try { File.Copy(source, target, overwrite: false); return null; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return "Copy failed: " + ex.Message; }
    }

    /// <summary>Rename in the same folder (never overwrites); the recent list follows. Error text, or null.</summary>
    public static string? Rename(string source, string newName, IReadOnlyList<string> exts, IReadOnlyList<string>? openFiles, out string target)
    {
        target = "";
        if (ProtectedReason(source, openFiles) is { } why) return why;
        var err = CheckNewName(source, newName, exts, out target);
        if (err is not null) return err;
        try { File.Move(source, target, overwrite: false); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return "Rename failed: " + ex.Message; }
        RecentStore.Rename(source, target);
        return null;
    }

    /// <summary>Delete one file (after the confirmation). Error text, or null when deleted; the recent entry goes too.</summary>
    public static string? Delete(string path, IReadOnlyList<string>? openFiles)
    {
        if (ProtectedReason(path, openFiles) is { } why) return why;
        if (!File.Exists(path)) return path + " is not there any more.";
        try { File.Delete(path); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return "Delete failed: " + ex.Message; }
        try { RecentStore.Remove(Path.GetFullPath(path)); } catch { }
        return null;
    }

    /// <summary>Show in Folder: xdg-open on the parent folder (Linux), explorer.exe /select (Windows), open -R (macOS).</summary>
    public static (string File, string Args) ShowInFolderCommand(string path)
    {
        var full = Path.GetFullPath(path);
        if (OperatingSystem.IsWindows()) return ("explorer.exe", "/select,\"" + full + "\"");
        if (OperatingSystem.IsMacOS()) return ("open", "-R \"" + full + "\"");
        return ("xdg-open", "\"" + (Path.GetDirectoryName(full) ?? full) + "\"");
    }

    public const string DeleteTitle = "Delete Project";
    public const string DeleteQuestion = "Delete this file? It is removed from the disk and cannot be undone.";
}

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
    public static Action<string, string> ShowInFolderRunner { get; set; } = (f, a) =>
    {
        try { Process.Start(new ProcessStartInfo(f, a) { UseShellExecute = false })?.Dispose(); } catch { }
    };
    /// <summary>Browse system... override (checks); default the native OS picker.</summary>
    public static Func<ProjectPickerWindow, Task<string?>>? BrowseOverride { get; set; }

    public ProjectPickerWindow(ProjectPickerOptions opt)
    {
        _opt = opt;
        _root = Path.GetFullPath(string.IsNullOrWhiteSpace(opt.Root) ? ProjectPicker.DefaultRoot() : opt.Root);
        _folder = opt.StartFolder is { } s && Directory.Exists(s) ? Path.GetFullPath(s) : _root;
        Title = opt.Title;
        Width = 760; Height = 500; MinWidth = 520; MinHeight = 320; CanResize = true;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        RequestedThemeVariant = StudioUi.CurrentVariant;
        Background = StudioUi.RegionBrush; Foreground = StudioUi.TextBrush; FontFamily = StudioUi.Sans;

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
        var headerBorder = new Border { Child = header, BorderBrush = StudioUi.LineBrush, BorderThickness = new Thickness(0, 0, 0, 1), Padding = new Thickness(8, 4) };
        DockPanel.SetDock(headerBorder, Dock.Top);
        listArea.Children.Add(headerBorder);
        _list.Background = StudioUi.CardBrush;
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
            if (header) { tb.FontWeight = FontWeight.SemiBold; tb.Foreground = StudioUi.MutedBrush; }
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
            Background = e.IsFolder ? StudioUi.AmberBgBrush : new SolidColorBrush(StudioUi.OkBg),
            Child = new TextBlock { Text = badgeText, FontSize = 10, FontWeight = FontWeight.Bold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                Foreground = e.IsFolder ? StudioUi.AmberTextBrush : new SolidColorBrush(StudioUi.Ok) },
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
            if (i > 0) _crumbs.Children.Add(new TextBlock { Text = ">", Foreground = StudioUi.MutedBrush, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0) });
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
        _status.Foreground = error ? new SolidColorBrush(StudioUi.Danger) : StudioUi.MutedBrush;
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
        var err = ProjectPicker.Rename(path, name, _opt.Extensions, _opt.OpenFiles, out var target);
        if (err is not null) { SetStatus(err, true); return null; }
        Refresh(target);
        SetStatus("Renamed to " + Path.GetFileName(target));
        return target;
    }

    /// <summary>Delete...: refuses guarded files at once; otherwise the confirmation lists the full path with Delete and
    /// Cancel (Cancel focused, Enter = Cancel). True when the file was deleted.</summary>
    internal async Task<bool> DeleteAsync(string path)
    {
        if (ProjectPicker.ProtectedReason(path, _opt.OpenFiles) is { } why) { SetStatus("Not deleted. " + why, true); return false; }
        if (!await ConfirmDelete(new[] { Path.GetFullPath(path) })) { SetStatus("Delete cancelled. Nothing was deleted."); return false; }
        var err = ProjectPicker.Delete(path, _opt.OpenFiles);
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
        return new Window
        {
            Title = title, Width = 520, SizeToContent = SizeToContent.Height, CanResize = false, ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, RequestedThemeVariant = StudioUi.CurrentVariant,
            Background = StudioUi.RegionBrush, Foreground = StudioUi.TextBrush, FontFamily = StudioUi.Sans, Content = panel,
        };
    }

    async Task<string?> AskName(string title, string question, string source, string suggestion)
    {
        string? result = null;
        var ext = ProjectPicker.TypeOf(source, false, _opt.Extensions);
        var box = new TextBox { Text = suggestion, MinWidth = 300 };
        var body = new StackPanel { Spacing = 8 };
        body.Children.Add(new TextBlock { Text = question, TextWrapping = TextWrapping.Wrap });
        var line = new DockPanel();
        var extText = new TextBlock { Text = ext, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 0, 0), Foreground = StudioUi.MutedBrush };
        DockPanel.SetDock(extText, Dock.Right);
        line.Children.Add(extText); line.Children.Add(box);
        body.Children.Add(line);
        body.Children.Add(new TextBlock { Text = "Folder: " + Path.GetDirectoryName(source), Foreground = StudioUi.MutedBrush, TextWrapping = TextWrapping.Wrap, FontSize = 12 });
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
            body.Children.Add(new SelectableTextBlock { Text = p, FontFamily = StudioUi.Mono, TextWrapping = TextWrapping.Wrap, Foreground = new SolidColorBrush(StudioUi.Danger) });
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
