using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Layout;
using Avalonia.Platform.Storage;
using Studio500.View.Comms;

namespace Studio500.View.Editor;

sealed class NewProjectWizard : Window
{
    readonly TextBox _name = new() { PlaceholderText = "Project name" };
    readonly TextBox _location = new();
    readonly TextBox _station = new() { PlaceholderText = "Station id (optional, defaults to the name)" };
    readonly TextBox _title = new() { PlaceholderText = "Title shown on the HMI" };
    readonly TextBox _desc = new() { PlaceholderText = "Optional description", AcceptsReturn = true, Height = 48 };
    readonly TextBox _host = new() { Text = "127.0.0.1" };
    readonly NumericUpDown _port = new() { Minimum = 1, Maximum = 65535, Value = 44838, Increment = 1, FormatString = "0", Width = 180, MinWidth = 180 };
    readonly TextBox _slc = new() { PlaceholderText = "Optional .SLC path" };
    readonly ComboBox _users = new()
    {
        ItemsSource = new[]
        {
            "No users",
            "Add default admin"
        },
        SelectedIndex = 0
    };
    readonly TextBlock _err = new() { Foreground = DesignerUi.Danger, TextWrapping = TextWrapping.Wrap };
    public EditableProject? Result { get; private set; }
    public string? ResultFolder { get; private set; }

    public NewProjectWizard()
    {
        DesignerUi.StyleWindow(this);
        Title = "New HMI Project";
        Width = 580; SizeToContent = SizeToContent.Height;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = DesignerUi.Surface;
        _location.Text = ProjectWriter.BrowseRoot();

        var browse = DesignerUi.Btn("Browse...", async (_, _) =>
        {
            var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = "Project location", AllowMultiple = false,
                SuggestedStartLocation = await DesignerUi.StartFolder(this, Directory.Exists(_location.Text) ? _location.Text! : ProjectWriter.BrowseRoot()) });
            if (folders.Count > 0) _location.Text = folders[0].Path.LocalPath;
        });
        var slcBrowse = DesignerUi.Btn("Browse...", async (_, _) =>
        {
            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "Import tags from .SLC",
                AllowMultiple = false,
                FileTypeFilter = [new FilePickerFileType("Logic program") { Patterns = ["*.SLC", "*.slc"] }]
            });
            if (files.Count > 0) _slc.Text = files[0].Path.LocalPath;
        });

        var locRow = new DockPanel();
        DockPanel.SetDock(browse, Dock.Right);
        locRow.Children.Add(browse); locRow.Children.Add(_location);
        var slcRow = new DockPanel();
        DockPanel.SetDock(slcBrowse, Dock.Right);
        slcRow.Children.Add(slcBrowse); slcRow.Children.Add(_slc);

        var epRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        _host.Width = 200; epRow.Children.Add(_host); epRow.Children.Add(_port);

        var create = DesignerUi.Btn("Create", (_, _) => Create());
        var cancel = DesignerUi.Btn("Cancel", (_, _) => Close());

        Content = new StackPanel
        {
            Margin = new Thickness(20), Spacing = 2,
            Children =
            {
                DesignerUi.Label("Name"), _name,
                DesignerUi.Hint("Letters, digits, underscore, hyphen, and dot. This becomes the project folder name."),
                DesignerUi.Label("Location"), locRow,
                DesignerUi.Hint("Default is ~/Bartlow/Projects. OneDrive is refused."),
                DesignerUi.Label("Station id"), _station,
                DesignerUi.Label("Title"), _title,
                DesignerUi.Label("Description"), _desc,
                DesignerUi.Label("Emulator endpoint (loopback)"), epRow,
                DesignerUi.Hint("Only 127.0.0.1 here. The default is 127.0.0.1:44838 (the Studio 500 station emulator port, MicroLogix 1400 model); 127.0.0.1:44818 is the 1100 bench emulator."),
                DesignerUi.Label("Import tags from .SLC (optional)"), slcRow,
                DesignerUi.Label("Users for Test Run"), _users,
                DesignerUi.Hint("Default is no users. Required security is None, so Test Run does not need a login. Add default admin creates one Engineer named admin with PIN 0000 (an example PIN: change it before real use)."),
                _err,
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0), Children = { cancel, create } }
            }
        };
    }

    void Create()
    {
        _err.Text = "";
        try
        {
            var opt = new NewProjectOptions
            {
                Name = (_name.Text ?? "").Trim(),
                Location = (_location.Text ?? "").Trim(),
                StationId = string.IsNullOrWhiteSpace(_station.Text) ? null : _station.Text!.Trim(),
                Title = string.IsNullOrWhiteSpace(_title.Text) ? null : _title.Text!.Trim(),
                Description = string.IsNullOrWhiteSpace(_desc.Text) ? null : _desc.Text!.Trim(),
                EndpointHost = (_host.Text ?? "127.0.0.1").Trim(),
                EndpointPort = (int)(_port.Value ?? 44838),
                SlcPath = string.IsNullOrWhiteSpace(_slc.Text) ? null : _slc.Text!.Trim(),
                UserSeed = _users.SelectedIndex switch
                {
                    1 => NewProjectUserSeed.DefaultAdmin,
                    _ => NewProjectUserSeed.None
                }
            };
            // 0.3.12: a new View project is one .s5v (spec 5.3, 6): LOCATION/View/NAME.s5v for a machine folder.
            var dest = ViewFile.NewProjectPath(opt.Location, opt.Name);
            if (ViewFile.RefuseAppTree(dest) is string whyApp) throw new InvalidOperationException(whyApp);
            var project = NewProject.Create(opt);
            ViewFile.SaveS5v(project, dest);
            Result = project;
            ResultFolder = System.IO.Path.GetDirectoryName(dest);
            Close();
        }
        catch (Exception ex) { _err.Text = ex.Message; }
    }
}
