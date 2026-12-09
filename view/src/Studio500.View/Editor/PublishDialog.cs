using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Layout;
using Avalonia.Platform.Storage;
using Studio500.View.Comms;

namespace Studio500.View.Editor;

sealed class PublishDialog : Window
{
    readonly EditableProject _project;
    readonly TextBox _folder = new();
    readonly TextBox _note = new() { AcceptsReturn = true, Height = 70, TextWrapping = Avalonia.Media.TextWrapping.Wrap };
    readonly NumericUpDown _ver = new() { Minimum = 1, Maximum = 9999, Increment = 1, FormatString = "0", Width = 120 };
    readonly TextBlock _err = new() { Foreground = DesignerUi.Danger, TextWrapping = TextWrapping.Wrap };
    public ProjectWriter.SaveResult? Result { get; private set; }

    public PublishDialog(EditableProject project)
    {
        DesignerUi.StyleWindow(this);
        _project = project;
        Title = "Publish HMI Project";
        Width = 560; SizeToContent = SizeToContent.Height; CanResize = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = DesignerUi.Surface;
        _folder.Text = project.SourceFolder is string s
            ? Path.GetDirectoryName(s) ?? ProjectWriter.DefaultRoot()
            : ProjectWriter.DefaultRoot();
        if (!string.IsNullOrWhiteSpace(project.Manifest.Station))
            _folder.Text = Path.Combine(_folder.Text ?? ProjectWriter.DefaultRoot(), project.Manifest.Station);
        _note.Text = project.Manifest.RevisionNote ?? "";
        _ver.Value = project.Manifest.ProjectVersion is int v && v > 0 ? v + 1 : 1;

        var browse = DesignerUi.Btn("Browse...", async (_, _) =>
        {
            var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = "Publish to folder", AllowMultiple = false,
                SuggestedStartLocation = await DesignerUi.StartFolder(this, ProjectWriter.BrowseRoot()) });
            if (folders.Count > 0)
            {
                var loc = folders[0].Path.LocalPath;
                var name = string.IsNullOrWhiteSpace(_project.Manifest.Station) ? "project" : _project.Manifest.Station;
                _folder.Text = Path.Combine(loc, name);
            }
        });
        var locRow = new DockPanel();
        DockPanel.SetDock(browse, Dock.Right);
        locRow.Children.Add(browse); locRow.Children.Add(_folder);

        var pub = DesignerUi.Btn("Publish", (_, _) => Go());
        var cancel = DesignerUi.Btn("Cancel", (_, _) => Close());
        Content = new StackPanel
        {
            Margin = new Thickness(16), Spacing = 6,
            Children =
            {
                DesignerUi.Hint("Publish writes a deployable project folder (validated, versioned, with a .prev backup and a timestamped .bak). It does not install anything and does not download to the panel. Test Run (F5) is the way to try unsaved edits first."),
                DesignerUi.Label("Destination folder"), locRow,
                DesignerUi.Label("Version"), _ver,
                DesignerUi.Label("Revision note"), _note,
                _err,
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 8, 0, 0), Children = { cancel, pub } }
            }
        };
    }

    void Go()
    {
        _err.Text = "";
        var dest = (_folder.Text ?? "").Trim();
        if (dest.Length == 0) { _err.Text = "Choose a destination folder."; return; }
        if (ProjectWriter.Refuse(dest) is string why) { _err.Text = why; return; }
        var report = _project.Validate();
        if (report.HasErrors) { _err.Text = "Validate failed:\n" + string.Join("\n", report.Errors.Take(15)); return; }
        try
        {
            _project.Manifest.ProjectVersion = (int)(_ver.Value ?? 1);
            _project.Manifest.RevisionNote = string.IsNullOrWhiteSpace(_note.Text) ? null : _note.Text;
            Result = ProjectWriter.Save(_project, dest, backupPrev: true, publish: true);
            Close();
        }
        catch (Exception ex) { _err.Text = ex.Message; }
    }
}
