// Copyright (c) Bartlow Enterprises Ltd. All rights reserved.
// New Project: name, folder, and controller catalog (the 10 cited ML1100 / ML1400 catalogs).
// Launcher 1.1.1: the catalog dropdown writes NAME.controller.json next to the .SLC (BlankProgram.WriteFile with a catalog).
// Launcher 1.1.9 (spec studio500-container-and-layout-spec.md section 6): the project is created in
// the machine layout <Projects>/<Customer>/<Machine>/Logic/<Name>.s5l as an S5BIN v1 file (kind 1), with the skeleton
// original/, Logic/, Sim/, View/, Runtime/, Exports/. No .s5proj.json or loose .SLC is written any more.
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Studio500.Core.Config;
using Studio500.Core.Studio;
using Studio500.Desktop;
using Studio500.Ladder;

namespace Studio500.Launcher;

sealed class NewProjectDialog : Window
{
    readonly TextBox _name = new() { PlaceholderText = "Project name", FontFamily = StudioUi.Sans };
    readonly TextBox _location = new() { FontFamily = StudioUi.Sans };
    readonly TextBox _customer = new() { PlaceholderText = "Customer (for example Example Co)", FontFamily = StudioUi.Sans, Text = ProjectLayout.DefaultCustomer };
    readonly TextBox _machine = new() { PlaceholderText = "Machine (defaults to the project name)", FontFamily = StudioUi.Sans };
    readonly TextBlock _where = new() { FontSize = 11, TextWrapping = TextWrapping.Wrap, Foreground = StudioUi.MutedBrush };
    readonly ComboBox _catalog = new() { MinWidth = 360 };
    // Series for Bul.1763 (decision 2026-11-24 3:59 PM): A or B, default B (the existing template).
    readonly ComboBox _series = new() { MinWidth = 80, ItemsSource = ControllerCatalog.Series1763, SelectedItem = ControllerCatalog.DefaultSeries1763 };
    readonly StackPanel _seriesRow = new() { Orientation = Avalonia.Layout.Orientation.Horizontal, Spacing = 8 };
    readonly TextBlock _catalogNote = new() { FontSize = 11, TextWrapping = TextWrapping.Wrap, Foreground = StudioUi.MutedBrush };
    readonly TextBlock _error = new() { TextWrapping = TextWrapping.Wrap, Foreground = StudioUi.DangerBrush, FontSize = 12 };

    /// <summary>The new .s5l (Logic/&lt;Name&gt;.s5l) after Create, else null.</summary>
    public string? Result { get; private set; }

    public NewProjectDialog()
    {
        Title = "New Logic Project";
        Width = 560;
        SizeToContent = SizeToContent.Height;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        FontFamily = StudioUi.Sans;
        Background = StudioUi.RegionBrush;
        Foreground = StudioUi.TextBrush;
        _location.Text = ProjectsFolder.Current();
        _location.IsReadOnly = true;
        _name.TextChanged += (_, _) => ShowWhere();
        _customer.TextChanged += (_, _) => ShowWhere();
        _machine.TextChanged += (_, _) => ShowWhere();
        foreach (var c in ControllerCatalog.All)
        {
            var proc = ProcessorCatalog.Find(c.Family);
            if (proc is null || !proc.OfferedInNewProject) continue;
            _catalog.Items.Add(new ComboBoxItem { Content = ControllerCatalog.PickerText(c), Tag = c });
        }
        _catalog.SelectionChanged += (_, _) => ShowCatalogNote();
        _seriesRow.Children.Add(new TextBlock { Text = "Series:", VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center, Foreground = StudioUi.TextBrush });
        _seriesRow.Children.Add(_series);
        for (int i = 0; i < _catalog.Items.Count; i++)
            if (_catalog.Items[i] is ComboBoxItem { Tag: ControllerCatalogEntry ce } && ce.Catalog == ControllerCatalog.NewProjectDefault) _catalog.SelectedIndex = i;
        if (_catalog.SelectedIndex < 0 && _catalog.Items.Count > 0) _catalog.SelectedIndex = 0;
        ShowCatalogNote();

        var browse = new Button { Content = "Browse...", MinWidth = 90 };
        browse.Click += async (_, _) =>
        {
            var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
            {
                Title = "Projects folder",
                AllowMultiple = false
            });
            if (folders.Count > 0) { _location.Text = folders[0].Path.LocalPath; ShowWhere(); }
        };

        var locRow = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
        DockPanel.SetDock(browse, Dock.Right);
        locRow.Children.Add(browse);
        locRow.Children.Add(_location);

        var create = new Button { Content = "Create", MinWidth = 90, HorizontalAlignment = HorizontalAlignment.Right };
        var cancel = new Button { Content = "Cancel", MinWidth = 90 };
        cancel.Click += (_, _) => Close();
        create.Click += (_, _) => Create();

        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            HorizontalAlignment = HorizontalAlignment.Right,
            Children = { cancel, create }
        };

        Content = new StackPanel
        {
            Margin = new Thickness(20),
            Spacing = 6,
            Children =
            {
                Label("Name"),
                _name,
                Hint("Letters, digits, underscore, hyphen, and dot. This becomes the file name <Name>.s5l."),
                Label("Customer"),
                _customer,
                Label("Machine"),
                _machine,
                Label("Projects folder"),
                locRow,
                _where,
                Label("Controller"),
                _catalog,
                _seriesRow,
                _catalogNote,
                Hint("The catalog is saved inside the project (program/NAME.controller.json); Logic and Machine Sim read it. MicroLogix 1100 and MicroLogix 1400 are offered now. Ethernet families (SLC 5/05) come next, then DF1 serial, and ControlLogix / CompactLogix someday."),
                _error,
                buttons
            }
        };
    }

    static TextBlock Label(string text) => new()
    {
        Text = text,
        FontWeight = FontWeight.SemiBold,
        Foreground = StudioUi.TextBrush,
        Margin = new Thickness(0, 8, 0, 2)
    };

    static TextBlock Hint(string text) => new()
    {
        Text = text,
        FontSize = 11,
        TextWrapping = TextWrapping.Wrap,
        Foreground = StudioUi.MutedBrush,
        Margin = new Thickness(0, 0, 0, 4)
    };

    void ShowCatalogNote()
    {
        if (_catalog.SelectedItem is not ComboBoxItem { Tag: ControllerCatalogEntry e }) { _catalogNote.Text = ""; _seriesRow.IsVisible = false; return; }
        _seriesRow.IsVisible = e.Bulletin == "1763";
        var t = $"{e.DiscreteIo}. {e.Power}. Embedded I:0 {e.EmbeddedInWords} words, O:0 {e.EmbeddedOutWords} words ({e.SizesProvenance}). Up to {e.MaxExpansion} expansion modules.";
        if (e.AnalogConflictNote is { } an) t += " " + an;
        _catalogNote.Text = t;
    }

    string MachineName() => string.IsNullOrWhiteSpace(_machine.Text) ? (_name.Text ?? "").Trim() : _machine.Text.Trim();

    void ShowWhere()
    {
        try
        {
            var m = ProjectLayout.MachineDir(_location.Text ?? "", _customer.Text ?? "", MachineName());
            _where.Text = "Creates " + Path.Combine(m, ProjectLayout.Logic, (_name.Text ?? "").Trim() + LogicProjectArchive.Extension)
                + " (Studio 500 binary, S5BIN v1) and the machine folders original/, Logic/, Sim/, View/, Runtime/, Exports/ when missing. original/ stays read-only.";
        }
        catch (ArgumentException) { _where.Text = "Enter a name, customer and machine."; }
    }

    void Create()
    {
        _error.Text = "";
        var name = (_name.Text ?? "").Trim();
        var loc = (_location.Text ?? "").Trim();
        if (!ConfigStore.IsSafeName(name))
        {
            _error.Text = "Enter a project name using letters, digits, '_', '-' and '.', up to 64 characters.";
            return;
        }
        if (string.IsNullOrWhiteSpace(loc))
        {
            _error.Text = "Choose the Projects folder.";
            return;
        }
        if (ProjectLayout.NameProblem(_customer.Text, "customer") is string cp) { _error.Text = cp; return; }
        if (ProjectLayout.NameProblem(MachineName(), "machine") is string mp) { _error.Text = mp; return; }
        if (_catalog.SelectedItem is not ComboBoxItem { Tag: ControllerCatalogEntry entry }
            || ProcessorCatalog.Find(entry.Family) is not { } proc)
        {
            _error.Text = "Choose a controller catalog.";
            return;
        }
        try
        {
            var machine = ProjectLayout.MachineDir(loc, _customer.Text!, MachineName());
            Result = LogicProject.CreateInMachine(machine, name, proc.Id, entry.Catalog,
                entry.Bulletin == "1763" ? (_series.SelectedItem as string ?? ControllerCatalog.DefaultSeries1763) : null, "Launcher " + LauncherRevision.Version + " New Project");
            Close();
        }
        catch (Exception ex)
        {
            _error.Text = ex.Message;
        }
    }
}
