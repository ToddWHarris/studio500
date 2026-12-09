// Copyright (c) Bartlow Enterprises Ltd. All rights reserved.
// View (HMI) project chooser. Open an existing .hmi.json or create a new one,
// then the launcher starts View's HMI with --project. Cancel starts nothing.
// This dialog does not edit files under the legacy View install folder except when the user
// chooses to save a new project there.
// Launcher 1.1.7 (unified project folder layout, 26 Nov 2026): View projects live beside the .s5l and .s5s in
// the machine work/ folder (work/<station>.hmi.json + work/<station>/). The list first shows View projects
// beside the open or most recent Logic program; Open... starts in that folder, else ~/Bartlow/Projects.
// the legacy View projects folder is still read (recent list, fallback), never written.
// Launcher 1.1.9 (spec studio500-container-and-layout-spec.md 6): View projects are
// <Projects>/<Customer>/<Machine>/View/<Name>.s5v (S5BIN v1 kind 3). The list shows every View/*.s5v, then legacy
// .hmi.json projects (opened by View as an import). Create New... writes the .s5v.
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Studio500.Core.Studio;
using Studio500.Desktop;

namespace Studio500.Launcher;

sealed class ViewProjectDialog : Window
{
    readonly ListBox _recent = new() { MinHeight = 160, MaxHeight = 240 };
    readonly TextBlock _error = new() { TextWrapping = TextWrapping.Wrap, Foreground = StudioUi.DangerBrush, FontSize = 12 };

    public string? ResultPath { get; private set; }

    public ViewProjectDialog()
    {
        Title = "View Project";
        Width = 560;
        SizeToContent = SizeToContent.Height;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        FontFamily = StudioUi.Sans;
        Background = StudioUi.RegionBrush;
        Foreground = StudioUi.TextBrush;

        var open = new Button { Content = "Open...", MinWidth = 110 };
        var create = new Button { Content = "Create New...", MinWidth = 110 };
        var cancel = new Button { Content = "Cancel", MinWidth = 90 };
        var choose = new Button { Content = "Open Selected", MinWidth = 110 };
        open.Click += async (_, _) => await BrowseOpen();
        create.Click += async (_, _) => await CreateNew();
        cancel.Click += (_, _) => Close();
        choose.Click += (_, _) => AcceptSelected();
        _recent.DoubleTapped += (_, _) => AcceptSelected();

        FillRecent();

        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 12, 0, 0),
            Children = { cancel, open, create, choose }
        };

        Content = new StackPanel
        {
            Margin = new Thickness(16),
            Spacing = 8,
            Children =
            {
                new TextBlock
                {
                    Text = "Select a View project to open, or create a new one. Studio 500 View starts View's HMI with that project. Cancel starts nothing.",
                    TextWrapping = TextWrapping.Wrap,
                    FontSize = 13
                },
                new TextBlock { Text = "Recent View projects", FontWeight = FontWeight.SemiBold, FontSize = 13, Margin = new Thickness(0, 8, 0, 0) },
                _recent,
                _error,
                buttons
            }
        };
    }

    void FillRecent()
    {
        _recent.Items.Clear();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        // View projects beside the open or most recent Logic program (read-only directory listing).
        try
        {
            var logic = HmiLaunch.CurrentLogicProgram();
            var first = HmiLaunch.BesideProgramHmiProject(logic);
            if (first is not null && Path.GetDirectoryName(first) is { } dir)
            {
                foreach (var f in new[] { first }.Concat(Directory.EnumerateFiles(dir, "*.hmi.json").OrderBy(x => Path.GetFileName(x), StringComparer.Ordinal)))
                {
                    var full = Path.GetFullPath(f);
                    if (!seen.Add(full)) continue;
                    _recent.Items.Add(new ListBoxItem { Content = full + "   (beside the Logic project)", Tag = full });
                }
            }
        }
        catch { /* listing is best effort */ }
        // Launcher 1.1.9 (spec 6): .s5v in the View/ folder of the open Logic project's machine, then every machine.
        try
        {
            var logic = HmiLaunch.CurrentLogicProgram();
            var mine = ProjectLayout.MachineDirForSource(logic) is { } md ? Path.Combine(md, ProjectLayout.View) : null;
            var all = ProjectLayout.Discover(ProjectsFolder.Current(), Studio500.IO.S5Kind.View);
            foreach (var f in all.OrderBy(f => mine is not null && f.StartsWith(mine + Path.DirectorySeparatorChar, StringComparison.Ordinal) ? 0 : 1))
                if (seen.Add(Path.GetFullPath(f)))
                    _recent.Items.Add(new ListBoxItem { Content = f + "   (View/ .s5v)", Tag = Path.GetFullPath(f) });
        }
        catch { /* listing is best effort */ }
        foreach (var item in RecentStore.Load().OrderByDescending(i => i.Pinned).ThenByDescending(i => i.OpenedUtc))
        {
            if (!string.Equals(item.Kind, RecentKind.View, StringComparison.OrdinalIgnoreCase)
                && !item.Path.EndsWith(".hmi.json", StringComparison.OrdinalIgnoreCase)
                && !item.Path.EndsWith(".s5v", StringComparison.OrdinalIgnoreCase))
                continue;
            if (string.IsNullOrWhiteSpace(item.Path) || !File.Exists(item.Path)) continue;
            if (!seen.Add(Path.GetFullPath(item.Path))) continue;
            _recent.Items.Add(new ListBoxItem { Content = item.Path, Tag = Path.GetFullPath(item.Path) });
        }
        if (_recent.Items.Count > 0) _recent.SelectedIndex = 0;
    }

    void AcceptSelected()
    {
        if (_recent.SelectedItem is ListBoxItem { Tag: string path } && File.Exists(path))
        {
            ResultPath = path;
            Close();
            return;
        }
        _error.Text = "Select a project in the list, or use Open... / Create New...";
    }

    async Task BrowseOpen()
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Open View project",
            AllowMultiple = false,
            SuggestedStartLocation = await StartFolder(),
            FileTypeFilter =
            [
                new FilePickerFileType("View project (.s5v, or legacy .hmi.json)") { Patterns = ["*.s5v", "*.S5V", "*.hmi.json"] },
                new FilePickerFileType("JSON") { Patterns = ["*.json"] }
            ]
        });
        if (files.Count == 0) return;
        var path = files[0].Path.LocalPath;
        if (!File.Exists(path))
        {
            _error.Text = "That file was not found.";
            return;
        }
        ResultPath = path;
        Close();
    }

    /// <summary>Open... starts in the Logic project folder, else ~/Bartlow/Projects, else the legacy View projects folder, else the Projects folder setting.</summary>
    async Task<IStorageFolder?> StartFolder()
    {
        try
        {
            if (HmiLaunch.ViewPickerStartFolder(HmiLaunch.CurrentLogicProgram()) is { } dir
                && await StorageProvider.TryGetFolderFromPathAsync(dir) is { } folder)
                return folder;
        }
        catch { }
        return await ProjectsFolderUi.Start(StorageProvider);
    }

    async Task CreateNew()
    {
        var d = new NewViewProjectDialog();
        await d.ShowDialog(this);
        if (string.IsNullOrWhiteSpace(d.ResultPath)) return;
        ResultPath = d.ResultPath;
        Close();
    }
}

sealed class NewViewProjectDialog : Window
{
    readonly TextBox _name = new() { PlaceholderText = "Project name", FontFamily = StudioUi.Sans };
    readonly TextBox _location = new() { FontFamily = StudioUi.Sans };
    readonly TextBox _station = new() { PlaceholderText = "Optional station id (for example STATION-01)", FontFamily = StudioUi.Sans };
    readonly TextBox _customer = new() { PlaceholderText = "Customer (for example Example Co)", FontFamily = StudioUi.Sans, Text = ProjectLayout.DefaultCustomer };
    readonly TextBox _machine = new() { PlaceholderText = "Machine (defaults to the project name)", FontFamily = StudioUi.Sans };
    readonly TextBox _endpoint = new() { Text = HmiLaunch.NewViewDefaultEndpoint, FontFamily = StudioUi.Sans };
    readonly TextBlock _error = new() { TextWrapping = TextWrapping.Wrap, Foreground = StudioUi.DangerBrush, FontSize = 12 };

    public string? ResultPath { get; private set; }

    public NewViewProjectDialog()
    {
        Title = "New View Project";
        Width = 560;
        SizeToContent = SizeToContent.Height;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        FontFamily = StudioUi.Sans;
        Background = StudioUi.RegionBrush;
        Foreground = StudioUi.TextBrush;
        _location.Text = ProjectsFolder.Current();
        _location.IsReadOnly = true;
        // Launcher 1.1.9: prefill customer and machine from the open or most recent Logic project when it is in a machine folder.
        try
        {
            if (ProjectLayout.MachineDirForSource(HmiLaunch.CurrentLogicProgram()) is { } m && Path.GetDirectoryName(m) is { } c)
            {
                _machine.Text = Path.GetFileName(m);
                _customer.Text = Path.GetFileName(c);
                _location.Text = Path.GetDirectoryName(c);
            }
        }
        catch (Exception ex) when (ex is IOException or ArgumentException) { }

        var browse = new Button { Content = "Browse...", MinWidth = 90 };
        browse.Click += async (_, _) =>
        {
            var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
            {
                Title = "Projects folder",
                AllowMultiple = false
            });
            if (folders.Count > 0) _location.Text = folders[0].Path.LocalPath;
        };
        var locRow = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
        DockPanel.SetDock(browse, Dock.Right);
        locRow.Children.Add(browse);
        locRow.Children.Add(_location);

        var create = new Button { Content = "Create", MinWidth = 90, HorizontalAlignment = HorizontalAlignment.Right };
        var cancel = new Button { Content = "Cancel", MinWidth = 90 };
        cancel.Click += (_, _) => Close();
        create.Click += (_, _) => DoCreate();
        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            HorizontalAlignment = HorizontalAlignment.Right,
            Children = { cancel, create }
        };

        Content = new StackPanel
        {
            Margin = new Thickness(16),
            Spacing = 6,
            Children =
            {
                new TextBlock { Text = "Name", FontWeight = FontWeight.SemiBold },
                _name,
                new TextBlock { Text = "Customer", FontWeight = FontWeight.SemiBold, Margin = new Thickness(0, 8, 0, 0) },
                _customer,
                new TextBlock { Text = "Machine", FontWeight = FontWeight.SemiBold, Margin = new Thickness(0, 8, 0, 0) },
                _machine,
                new TextBlock { Text = "Projects folder", FontWeight = FontWeight.SemiBold, Margin = new Thickness(0, 8, 0, 0) },
                locRow,
                new TextBlock { Text = "Station id (optional)", FontWeight = FontWeight.SemiBold, Margin = new Thickness(0, 8, 0, 0) },
                _station,
                new TextBlock { Text = "Default endpoint (127.0.0.1 only)", FontWeight = FontWeight.SemiBold, Margin = new Thickness(0, 8, 0, 0) },
                _endpoint,
                new TextBlock
                {
                    Text = HmiLaunch.NewViewEndpointHelp,
                    TextWrapping = TextWrapping.Wrap, FontSize = 11, Foreground = StudioUi.MutedBrush, Margin = new Thickness(0, 4, 0, 0)
                },
                new TextBlock
                {
                    Text = "Creates <Projects>/<Customer>/<Machine>/View/<name>.s5v, one Studio 500 binary file (S5BIN v1) with View's skeleton inside: manifest.json (View project format 1), station.json, empty tags, alarms and users, and screens/10-overview.json. The machine folders original/, Logic/, Sim/, View/, Runtime/, Exports/ are created when missing; original/ stays read-only. Tags and alarms are left for View to add. The emulator host is always 127.0.0.1; a real PLC entry from hmiBlockedRealPlcHosts in plc-access.json, if any, is written blocked. Port 44819 is not used.",
                    TextWrapping = TextWrapping.Wrap, FontSize = 11, Foreground = StudioUi.MutedBrush, Margin = new Thickness(0, 8, 0, 0)
                },
                _error,
                buttons
            }
        };
    }

    void DoCreate()
    {
        try
        {
            var name = (_name.Text ?? "").Trim();
            var machineName = string.IsNullOrWhiteSpace(_machine.Text) ? name : _machine.Text.Trim();
            if (ProjectLayout.NameProblem(_customer.Text, "customer") is string cp) { _error.Text = cp; return; }
            if (ProjectLayout.NameProblem(machineName, "machine") is string mp) { _error.Text = mp; return; }
            var machine = ProjectLayout.MachineDir(_location.Text ?? "", _customer.Text!, machineName);
            ResultPath = HmiLaunch.CreateViewProject(name, machine, _station.Text, _endpoint.Text ?? "");
            Close();
        }
        catch (Exception ex)
        {
            _error.Text = ex.Message;
        }
    }
}
