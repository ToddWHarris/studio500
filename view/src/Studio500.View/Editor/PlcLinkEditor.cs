using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Studio500.View.Comms;

namespace Studio500.View.Editor;

/// <summary>Station page section: the View project's PLC project file (.s5l), changeable, with Re-sync. Only a .s5l is accepted.</summary>
static class PlcLinkEditor
{
    public static Control Section(Window owner, EditableProject p, Action dirty)
    {
        var path = new TextBox { Text = p.Station.PlcProjectFile ?? "", IsReadOnly = true, PlaceholderText = "No PLC project file selected" };
        var status = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 12 };
        var err = new TextBlock { Foreground = DesignerUi.Danger, TextWrapping = TextWrapping.Wrap };
        void Status()
        {
            err.Text = "";
            path.Text = p.Station.PlcProjectFile ?? "";
            if (string.IsNullOrWhiteSpace(p.Station.PlcProjectFile)) { status.Text = "The Tag Browser lists tags.json only until a PLC project file is selected."; status.Foreground = DesignerUi.Muted; return; }
            var db = PlcLink.TryLoad(p, out var e);
            if (db is null) { status.Text = e ?? ""; status.Foreground = DesignerUi.Danger; return; }
            int flagged = p.Tags.Count(t => t.PlcSync is not null);
            bool changed = PlcLink.ChangedSinceSync(p, db);
            status.Text = $"{db.ProjectName}: {db.Files.Count} data files, {db.AllNodes.Count()} addresses, {db.AllNodes.Count(n => n.Documented)} documented. sha256 {db.Sha256[..12]}. " +
                (string.IsNullOrEmpty(p.Station.PlcProjectSynced) ? "Not re-synced yet." : "Last re-sync " + p.Station.PlcProjectSynced + ".") +
                (changed ? " The PLC project changed since the last re-sync." : "") +
                (flagged > 0 ? $" {flagged} tags.json rows are flagged (missing in the PLC project)." : "");
            status.Foreground = changed || flagged > 0 ? DesignerUi.Danger : DesignerUi.Text;
        }
        var browse = DesignerUi.Btn("Browse...", async (_, _) =>
        {
            var files = await owner.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "Select the PLC project file (Studio 500 Logic .s5l)",
                AllowMultiple = false,
                // 0.3.12: start in the sibling <Machine>/Logic/ (spec section 6) when it exists, else the machine work/ folder.
                SuggestedStartLocation = await DesignerUi.StartFolder(owner, ViewFile.LogicBrowseFolder(p) ?? ProjectWriter.BrowseRoot()),
                FileTypeFilter = [new FilePickerFileType("Studio 500 Logic project") { Patterns = ["*.s5l", "*.S5L"] }]
            });
            if (files.Count == 0) return;
            if (PlcLink.SetPlcProjectFile(p, files[0].Path.LocalPath) is string why) { err.Text = why; return; }
            dirty();
            Status();
            if (await DesignerUi.Confirm(owner, "PLC project file", "Re-sync tags.json symbols and descriptions with this PLC project now? Nothing is deleted; missing addresses are flagged.", "Re-sync"))
            {
                await ResyncDialog.Run(owner, p);
                dirty();
                Status();
            }
        }, 110);
        var resync = DesignerUi.Btn("PLC project Re-sync", async (_, _) =>
        {
            if (await ResyncDialog.Run(owner, p) is not null) dirty();
            Status();
        }, 170);
        Status();
        var row = new DockPanel { LastChildFill = true };
        var btns = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Margin = new Thickness(6, 0, 0, 0), Children = { browse, resync } };
        DockPanel.SetDock(btns, Dock.Right);
        row.Children.Add(btns); row.Children.Add(path);
        return new StackPanel
        {
            Spacing = 2,
            Children =
            {
                DesignerUi.Label("PLC project file (.s5l)"),
                DesignerUi.Hint("The project's controller link. Browse... picks the Studio 500 Logic .s5l (never a .RSS). PLC project Re-sync updates tags.json symbols and descriptions from that file: nothing is deleted; missing addresses are flagged. The file is read, never written."),
                row, status, err
            }
        };
    }
}
