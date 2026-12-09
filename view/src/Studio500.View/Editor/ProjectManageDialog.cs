using Avalonia.LogicalTree;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Studio500.View.Comms;

namespace Studio500.View.Editor;

/// <summary>0.3.11.3: File > Copy Project..., Rename Project..., Delete Project... (also on the Start page). The work is
/// done by Studio500.View.Comms.ProjectManager; this window only collects the paths and names and shows refusals.</summary>
sealed class ProjectManageDialog : Window
{
    public enum Mode { Copy, Rename, Delete }

    readonly Mode _mode;
    readonly TextBox _source = new() { PlaceholderText = "NAME.s5v (Copy also reads a legacy NAME.hmi.json)" };
    readonly TextBox _dest = new();
    readonly TextBox _name = new() { PlaceholderText = "New project name" };
    readonly TextBox _station = new() { PlaceholderText = "Station id (optional, defaults to the new name)" };
    readonly TextBox _title = new() { PlaceholderText = "Title (optional, defaults to the new name)" };
    readonly CheckBox _alsoStation = new() { Content = "Also change the station id and title when they equal the old name", IsChecked = true };
    readonly TextBlock _list = new() { TextWrapping = TextWrapping.Wrap, FontFamily = new FontFamily("DejaVu Sans Mono, Consolas, monospace"), FontSize = 12 };
    readonly TextBlock _err = new() { Foreground = DesignerUi.Danger, TextWrapping = TextWrapping.Wrap };
    readonly Button _ok;
    DeletePlan? _plan;

    /// <summary>Set when the operation ran: the new manifest (Copy, Rename) or the deleted project's folder (Delete).</summary>
    public string? ResultPath { get; private set; }
    public ProjectLocation? Before { get; private set; }

    public ProjectManageDialog(Mode mode, string? initialPath)
    {
        DesignerUi.StyleWindow(this);
        _mode = mode;
        Title = mode switch { Mode.Copy => "Copy View Project", Mode.Rename => "Rename View Project", _ => "Delete View Project" };
        Width = 640; SizeToContent = SizeToContent.Height; CanResize = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = DesignerUi.Surface;
        _source.Text = initialPath ?? "";
        _dest.Text = ProjectWriter.BrowseRoot();
        if (Directory.Exists(ProjectWriter.DefaultRoot())) _dest.Text = ProjectWriter.DefaultRoot();
        _ok = DesignerUi.Btn(mode switch { Mode.Copy => "Copy", Mode.Rename => "Rename", _ => "Delete" }, (_, _) => _ = RunAsync());
        if (mode == Mode.Delete) { _ok.Foreground = Brushes.White; _ok.Background = DesignerUi.Danger; }
        var cancel = DesignerUi.Btn("Cancel", (_, _) => Close());
        cancel.Name = "Cancel"; _ok.Name = "Ok";
        cancel.IsCancel = true;   // Escape = Cancel
        if (mode == Mode.Delete)
        {
            // 0.3.12.3: no typed name; Cancel is the default (Enter) and has the focus, Delete is a deliberate click.
            cancel.IsDefault = true;
            Opened += (_, _) => cancel.Focus();
        }
        CancelButton = cancel;

        var srcBrowse = DesignerUi.Btn("Browse...", async (_, _) =>
        {
            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "Choose a View project", AllowMultiple = false,
                SuggestedStartLocation = await DesignerUi.StartFolder(this, StartFor(_source.Text)),
                FileTypeFilter = [new FilePickerFileType("Studio 500 View project (.s5v)") { Patterns = ["*.s5v", "*.S5V"] }, new FilePickerFileType("Legacy HMI project (.hmi.json)") { Patterns = ["*.hmi.json"] }]
            });
            if (files.Count > 0) { _source.Text = files[0].Path.LocalPath; Refresh(); }
        });
        var destBrowse = DesignerUi.Btn("Browse...", async (_, _) =>
        {
            var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
            {
                Title = "Copy into folder", AllowMultiple = false,
                SuggestedStartLocation = await DesignerUi.StartFolder(this, Directory.Exists(_dest.Text) ? _dest.Text : ProjectWriter.BrowseRoot())
            });
            if (folders.Count > 0) { _dest.Text = folders[0].Path.LocalPath; Refresh(); }
        });
        Control Row(TextBox box, Button b) { var r = new DockPanel(); DockPanel.SetDock(b, Dock.Right); b.Margin = new Thickness(6, 0, 0, 0); r.Children.Add(b); r.Children.Add(box); return r; }

        var body = new StackPanel { Margin = new Thickness(20), Spacing = 2 };
        body.Children.Add(DesignerUi.Label(mode == Mode.Copy ? "Copy from" : "Project"));
        body.Children.Add(Row(_source, srcBrowse));
        body.Children.Add(DesignerUi.Hint("A View project is one NAME.s5v file (in <Machine>/View/). Logic/, Sim/ and machine files (.s5l, .s5s, .RSS, .SLC ...) are never copied, moved or deleted."));
        if (mode == Mode.Copy)
        {
            body.Children.Add(DesignerUi.Label("Copy into folder")); body.Children.Add(Row(_dest, destBrowse));
            body.Children.Add(DesignerUi.Hint("Usually the target machine's View/ folder. OneDrive, original/ and the shipped projects/ folder are refused."));
            body.Children.Add(DesignerUi.Label("New name")); body.Children.Add(_name);
            body.Children.Add(DesignerUi.Hint("Letters, digits, underscore, hyphen and dot. The copy is NAME.s5v (a legacy source is converted; it is not changed)."));
            body.Children.Add(DesignerUi.Label("Station id")); body.Children.Add(_station);
            body.Children.Add(DesignerUi.Label("Title")); body.Children.Add(_title);
            body.Children.Add(DesignerUi.Hint("The copy is not linked to any .s5l: link the new machine's PLC project on its Station page."));
        }
        else if (mode == Mode.Rename)
        {
            body.Children.Add(DesignerUi.Label("New name")); body.Children.Add(_name);
            body.Children.Add(_alsoStation);
            body.Children.Add(DesignerUi.Hint("Renames NAME.s5v (and its backups/). Shipped projects cannot be renamed. A legacy .hmi.json is Copied (or Saved As) to a .s5v first."));
        }
        body.Children.Add(DesignerUi.Label(mode == Mode.Delete ? "These will be deleted" : "Files"));
        body.Children.Add(new Border { Background = DesignerUi.Panel, Padding = new Thickness(8), Child = _list });
        body.Children.Add(_err);
        body.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0), Children = { cancel, _ok } });
        Content = body;

        _source.TextChanged += (_, _) => Refresh();
        _name.TextChanged += (_, _) => Refresh();
        _dest.TextChanged += (_, _) => Refresh();
        Refresh();
    }

    static string StartFor(string? path)
    {
        try
        {
            if (!string.IsNullOrWhiteSpace(path))
            {
                var d = File.Exists(path) ? Path.GetDirectoryName(Path.GetFullPath(path)) : Directory.Exists(path) ? Path.GetDirectoryName(Path.GetFullPath(path).TrimEnd('/')) : null;
                if (d is not null && Directory.Exists(d)) return d;
            }
        }
        catch { }
        return ProjectWriter.BrowseRoot();
    }

    void Refresh()
    {
        _err.Text = ""; _plan = null; Before = null;
        var src = (_source.Text ?? "").Trim();
        if (src.Length == 0) { _list.Text = "Choose a project (Browse...)."; UpdateOk(); return; }
        try
        {
            var p = ProjectManager.Locate(src);
            Before = p;
            var lines = new List<string>();
            switch (_mode)
            {
                case Mode.Copy:
                {
                    var n = (_name.Text ?? "").Trim();
                    var parent = (_dest.Text ?? "").Trim();
                    lines.Add("from " + (p.ManifestPath ?? p.Folder + "/"));
                    if (!p.IsS5v) lines.Add("     " + p.Folder + "/   (legacy: read only, converted)");
                    if (n.Length > 0 && parent.Length > 0)
                        lines.Add("to   " + Path.Combine(parent, n + ".s5v"));
                    if (ProjectManager.IsShipped(p.Folder)) lines.Add("(shipped project: copied, never changed)");
                    break;
                }
                case Mode.Rename:
                {
                    var n = (_name.Text ?? "").Trim();
                    lines.Add((p.ManifestPath ?? p.Folder) + (n.Length > 0 && p.IsS5v ? "  ->  " + Path.Combine(p.Parent, n + ".s5v") : ""));
                    if (!p.IsS5v) _err.Text = "A legacy View project (.hmi.json) cannot be renamed. Copy it (writes NAME.s5v) or open it and Save As .s5v.";
                    if (ProjectManager.IsShipped(p.Folder)) _err.Text = "Shipped projects cannot be renamed. Copy it to ~/Bartlow/Projects first.";
                    break;
                }
                default:
                {
                    _plan = ProjectManager.PlanDelete(src);
                    lines.AddRange(_plan.Paths);
                    if (_plan.Refusal is not null) _err.Text = _plan.Refusal;
                    break;
                }
            }
            _list.Text = string.Join("\n", lines);
        }
        catch (Exception ex) { _list.Text = ""; _err.Text = ex.Message; }
        UpdateOk();
    }

    void UpdateOk()
    {
        _ok.IsEnabled = _mode switch
        {
            Mode.Delete => ProjectManager.CanDelete(_plan),
            Mode.Rename => Before is not null && Before.IsS5v && !ProjectManager.IsShipped(Before.ManifestPath!) && ProjectWriter.IsSafeName((_name.Text ?? "").Trim()),
            _ => Before is not null && ProjectWriter.IsSafeName((_name.Text ?? "").Trim())
        };
    }

    /// <summary>Called by the Designer before Rename/Delete runs (save or close the open project). False cancels.</summary>
    public Func<ProjectLocation, Task<bool>>? BeforeChange { get; set; }

    // --capture-manage hooks
    internal void Fill(string? source = null, string? dest = null, string? name = null)
    {
        if (source is not null) _source.Text = source;
        if (dest is not null) _dest.Text = dest;
        if (name is not null) _name.Text = name;
        Refresh();
    }
    internal bool OkEnabled => _ok.IsEnabled;
    /// <summary>0.3.12.3: the Cancel button (default and focused in Delete mode).</summary>
    internal Button CancelButton { get; private set; } = null!;
    internal bool HasTypedNameBox => this.GetLogicalDescendants().OfType<TextBox>().Any(t => (t.PlaceholderText ?? "").Contains("project name"));
    internal string ErrorText => _err.Text ?? "";
    internal string ListText => _list.Text ?? "";

    internal async Task RunAsync()
    {
        _err.Text = "";
        try
        {
            var src = (_source.Text ?? "").Trim();
            var loc = ProjectManager.Locate(src);
            if (_mode != Mode.Copy && BeforeChange is not null && !await BeforeChange(loc)) return;
            switch (_mode)
            {
                case Mode.Copy:
                    ResultPath = ProjectManager.Copy(src, (_dest.Text ?? "").Trim(), (_name.Text ?? "").Trim(),
                        string.IsNullOrWhiteSpace(_station.Text) ? null : _station.Text, string.IsNullOrWhiteSpace(_title.Text) ? null : _title.Text);
                    break;
                case Mode.Rename:
                    ResultPath = ProjectManager.Rename(src, (_name.Text ?? "").Trim(), _alsoStation.IsChecked == true);
                    break;
                default:
                    if (_plan is null) return;
                    ProjectManager.Delete(_plan);
                    ResultPath = _plan.Project.IsS5v ? _plan.Project.ManifestPath : _plan.Project.Folder;
                    break;
            }
            Before = loc;
            Close();
        }
        catch (Exception ex) { _err.Text = ex.Message; Refresh(); _err.Text = ex.Message; }
    }
}
