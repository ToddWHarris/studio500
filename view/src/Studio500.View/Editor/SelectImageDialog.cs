using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Media.Imaging;
using Studio500.View.Comms;

namespace Studio500.View.Editor;

/// <summary>Select Image dialog (View Designer wording). Lists built-in symbols and project Images, including custom folders.</summary>
static class SelectImageDialog
{
    /// <summary>The last dialog opened (headless captures read and close it).</summary>
    internal static Window? LastDialog;
    /// <summary>0.3.12.4 test seam: when set, Pick returns this result and shows no window.</summary>
    public static Func<Window, EditableProject, string?, Task<string?>>? PickOverride { get; set; }

    public static async Task<string?> Pick(Window owner, EditableProject project, string? current)
    {
        if (PickOverride is { } o) return await o(owner, project, current);
        ScreenCanvas.BeginModal();
        try
        {
            var filter = new TextBox { PlaceholderText = "Filter..." };
            var group = new ComboBox { MinWidth = 180 };
            var cats = BuiltinSymbols.List().Select(x => x.Category).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(c => c, StringComparer.OrdinalIgnoreCase).ToList();
            group.Items.Add("All");
            foreach (var c in cats) group.Items.Add(c);
            group.Items.Add("Project Images");
            group.SelectedIndex = 0;
            var list = new ListBox { MinHeight = 360, MinWidth = 420 };
            void Fill()
            {
                list.Items.Clear();
                var q = (filter.Text ?? "").Trim();
                bool Match(string label) => q.Length == 0 || label.Contains(q, StringComparison.OrdinalIgnoreCase);
                var sel = group.SelectedItem as string ?? "All";
                bool all = sel == "All";
                bool projOnly = sel == "Project Images";
                if (!projOnly)
                {
                    IEnumerable<(string Category, string ImageName, string Path)> built = BuiltinSymbols.List();
                    if (!all) built = built.Where(x => x.Category.Equals(sel, StringComparison.OrdinalIgnoreCase));
                    var grouped = built.GroupBy(x => x.Category, StringComparer.OrdinalIgnoreCase).OrderBy(g => g.Key, StringComparer.OrdinalIgnoreCase);
                    foreach (var g in grouped)
                    {
                        var rows = g.Select(x => (x, CatalogLabel(x.Category, x.ImageName))).Where(x => Match(x.Item2)).ToList();
                        if (rows.Count == 0) continue;
                        list.Items.Add(new ListBoxItem { Content = "▸ " + g.Key, IsEnabled = false, FontWeight = FontWeight.SemiBold });
                        foreach (var (x, label) in rows)
                            list.Items.Add(Row(x.ImageName, label, x.Path, x.ImageName == current));
                    }
                }
                if (all || projOnly)
                {
                    var imgs = ImageLibrary.ProjectImages(project.SourceFolder)
                        .Where(n => !n.Replace('\\', '/').Contains("/" + ImageLibrary.BuiltinProjectDir + "/", StringComparison.OrdinalIgnoreCase)
                                    && !n.Replace('\\', '/').StartsWith("images/" + ImageLibrary.BuiltinProjectDir + "/", StringComparison.OrdinalIgnoreCase))
                        .ToList();
                    var shown = imgs.Where(n => Match(n)).ToList();
                    if (shown.Count > 0 || projOnly)
                    {
                        list.Items.Add(new ListBoxItem { Content = "▸ Project Images", IsEnabled = false, FontWeight = FontWeight.SemiBold });
                        foreach (var n in shown)
                            list.Items.Add(Row(n, n, ImageLibrary.Resolve(project.SourceFolder, n), n == current));
                    }
                }
            }
            filter.TextChanged += (_, _) => Fill();
            group.SelectionChanged += (_, _) => Fill();
            Fill();

            var w = new Window
            {
                Title = "Select Image",
                Width = 640,
                Height = 600,
                CanResize = true,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Background = DesignerUi.Surface
            };
            DesignerUi.StyleWindow(w);
            LastDialog = w;
            string? result = null;
            var ok = DesignerUi.Btn("OK", (_, _) =>
            {
                if (list.SelectedItem is ListBoxItem { Tag: string n } && !string.IsNullOrWhiteSpace(n))
                {
                    try
                    {
                        result = ImageLibrary.IsBuiltin(n) ? ImageLibrary.Adopt(project.SourceFolder ?? "", n) : n;
                        w.Close();
                    }
                    catch (Exception ex)
                    {
                        _ = DesignerUi.Alert(w, "Select Image", ex.Message);
                    }
                }
            }, 90);
            var cancel = DesignerUi.Btn("Cancel", (_, _) => w.Close());
            var import = DesignerUi.Btn("Import Image...", async (_, _) =>
            {
                var picked = await ImportExternal(w, project);
                if (picked is null) return;
                result = picked;
                current = picked;
                group.SelectedItem = "Project Images";
                Fill();
                foreach (var it in list.Items.OfType<ListBoxItem>())
                    if (it.Tag is string n && n.Equals(picked, StringComparison.OrdinalIgnoreCase)) { list.SelectedItem = it; break; }
            }, 140);
            var hint = DesignerUi.Hint("Built-in symbols are read-only. Import Image copies a file into this project's images folder (not Built-in).");
            var top = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
            DockPanel.SetDock(group, Dock.Right);
            top.Children.Add(group);
            top.Children.Add(filter);
            var buttons = new DockPanel();
            var rightBtns = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Children = { cancel, ok } };
            DockPanel.SetDock(import, Dock.Left);
            DockPanel.SetDock(rightBtns, Dock.Right);
            buttons.Children.Add(import);
            buttons.Children.Add(rightBtns);
            var body = new DockPanel { Margin = new Thickness(16) };
            DockPanel.SetDock(hint, Dock.Top);
            DockPanel.SetDock(buttons, Dock.Bottom);
            DockPanel.SetDock(top, Dock.Top);
            body.Children.Add(hint);
            body.Children.Add(buttons);
            body.Children.Add(top);
            body.Children.Add(list);
            w.Content = body;
            if (owner.IsVisible) await w.ShowDialog(owner);
            else
            {
                var tcs = new TaskCompletionSource();
                w.Closed += (_, _) => tcs.TrySetResult();
                w.Show();
                await tcs.Task;
            }
            return result;
        }
        finally { ScreenCanvas.EndModal(); }
    }

    /// <summary>Copy an external image into the project's images folder (never into Built-in) and return the ImageName.</summary>
    public static async Task<string?> ImportExternal(Window owner, EditableProject project)
    {
        var files = await owner.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Import Image",
            AllowMultiple = false,
            FileTypeFilter = [new FilePickerFileType("Images") { Patterns = ["*.png", "*.jpg", "*.jpeg", "*.webp", "*.bmp"] }]
        });
        if (files.Count == 0) return null;
        try
        {
            var name = ImageLibrary.Import(project.SourceFolder ?? "", null, files[0].Path.LocalPath);
            project.Dirty = true;
            return name;
        }
        catch (Exception ex)
        {
            await DesignerUi.Alert(owner, "Import Image", ex.Message);
            return null;
        }
    }

    /// <summary>"Category / Name (state)" for a catalog file; placeholders are marked.</summary>
    /// <summary>"Category / Name (state)" for a catalog file; placeholders are marked.</summary>
    static string CatalogLabel(string cat, string name)
    {
        if (BuiltinSymbols.FindInCatalog(name) is not { } hit) return cat + " / " + Path.GetFileName(name);
        var s = hit.Symbol;
        var label = cat + " / " + (string.IsNullOrWhiteSpace(s.Name) ? s.Id : s.Name);
        if (s.IsMultiState) label += "  (" + hit.File.State + ")";
        label += s.Marker;
        return label;
    }

    /// <summary>"From symbol..." picker: built-in symbols with more than one state, each shown with its state strip.</summary>
    public static async Task<BuiltinSymbols.CatalogSymbol?> PickSymbol(Window owner)
    {
        var list = new ListBox { MinHeight = 360, MinWidth = 480 };
        var root = BuiltinSymbols.Root;
        foreach (var s in BuiltinSymbols.Catalog().Where(s => s.IsMultiState).OrderBy(s => s.Category, StringComparer.Ordinal).ThenBy(s => s.Id, StringComparer.Ordinal))
        {
            var strip = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
            foreach (var f in s.Files)
            {
                var path = Path.Combine(root, f.File.Replace('/', Path.DirectorySeparatorChar));
                Control thumb;
                try { thumb = File.Exists(path) ? Hc.Smooth(new Image { Source = new Bitmap(path), Width = 32, Height = 32, Stretch = Stretch.Uniform }) : new Border { Width = 32, Height = 32, Background = Dc.Panel }; }
                catch { thumb = new Border { Width = 32, Height = 32, Background = Dc.Panel }; }
                ToolTip.SetTip(thumb, f.State);
                strip.Children.Add(thumb);
            }
            var text = new TextBlock { Foreground = DesignerUi.Text, Text = $"{s.Category} / {s.Name}{s.Marker}  ({string.Join(", ", s.States.Select((st, i) => $"{i} {st}"))})"
                + (s.Frames.Count > 0 ? $"  frames: {string.Join(" > ", s.Frames)}" : ""), VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap, MaxWidth = 520 };
            list.Items.Add(new ListBoxItem { Content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, Children = { strip, text } }, Tag = s });
        }
        var w = new Window { Title = "From symbol", Width = 980, Height = 560, CanResize = true, WindowStartupLocation = WindowStartupLocation.CenterOwner };
        DesignerUi.StyleWindow(w);
        LastDialog = w;
        BuiltinSymbols.CatalogSymbol? result = null;
        var ok = DesignerUi.Btn("OK", (_, _) => { if (list.SelectedItem is ListBoxItem { Tag: BuiltinSymbols.CatalogSymbol s }) { result = s; w.Close(); } }, 90);
        var cancel = DesignerUi.Btn("Cancel", (_, _) => w.Close());
        var hint = DesignerUi.Hint("Every state picture is copied into the project's images/Builtin/ folder. Row values follow the state order (0, 1, 2...).");
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Children = { cancel, ok } };
        var body = new DockPanel { Margin = new Thickness(16) };
        DockPanel.SetDock(hint, Dock.Top); DockPanel.SetDock(buttons, Dock.Bottom);
        body.Children.Add(hint); body.Children.Add(buttons); body.Children.Add(list);
        w.Content = body;
        if (owner.IsVisible) await w.ShowDialog(owner); else w.Show();
        return result;
    }

    static ListBoxItem Row(string imageName, string label, string? path, bool selected)
    {
        Control thumb;
        try
        {
            if (path is not null && File.Exists(path))
                thumb = Hc.Smooth(new Image { Source = new Bitmap(path), Width = 32, Height = 32, Stretch = Stretch.Uniform });
            else
                thumb = new Border { Width = 32, Height = 32, Background = Dc.Panel };
        }
        catch
        {
            thumb = new Border { Width = 32, Height = 32, Background = Dc.Panel };
        }
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { thumb, new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center } } };
        return new ListBoxItem { Content = row, Tag = imageName, IsSelected = selected };
    }
}
