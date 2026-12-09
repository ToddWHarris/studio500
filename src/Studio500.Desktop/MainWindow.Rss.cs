// Copyright (c) Bartlow Enterprises. All rights reserved.
// Logic: open an RSLogix 500 .RSS (ET; writing .RSS ET). File > Open lists
// .RSS beside .s5l. Read in full: the project can be edited, and File > Save / Save As writes a NEW .RSS or a .s5l (a
// banner says the original is never written). Not read in full: read-only banner, every edit refused, Save As writes
// a .s5l after listing what is not carried and asking the processor. Go Online and Download stay refused until the
// project is saved as a .s5l. The source .RSS itself is never written, renamed, moved or deleted.
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Studio500.Core.Studio;
using Studio500.Ladder;
using Studio500.Ladder.Rss;

namespace Studio500.Desktop;

public sealed partial class MainWindow
{
    readonly TextBlock _readOnlyText = new() { TextWrapping = TextWrapping.Wrap, FontWeight = FontWeight.SemiBold, Foreground = Brushes.Black };
    Border? _readOnlyBanner;

    Border ReadOnlyBanner() => _readOnlyBanner ??= new Border
    {
        Background = new SolidColorBrush(Color.FromRgb(255, 224, 130)),
        BorderBrush = new SolidColorBrush(Color.FromRgb(200, 140, 0)),
        BorderThickness = new Thickness(0, 1, 0, 1),
        Padding = new Thickness(10, 5),
        Child = _readOnlyText,
        IsVisible = false,
    };

    /// <summary>Show or hide the read-only banner (or, for an .RSS read in full, the "original never written" notice).</summary>
    void RefreshReadOnlyBanner()
    {
        var b = ReadOnlyBanner();
        var why = _doc?.ReadOnlyReason ?? (_doc?.IsRssDocument == true ? LadderDocument.RssEditableNotice : null);
        b.IsVisible = why is not null;
        if (why is not null)
        {
            var nv = _doc!.RssSource?.NotVerifiedRungs ?? 0;
            int raw = _doc.Program.Files.Sum(f => f.Rungs.Count(r => r.RawBody is not null));
            _readOnlyText.Text = why + (_doc.RssSource is { } rs ? "  " + RssImport.Coverage(rs) : "")
                + (nv > 0 ? "  " + nv + " rung(s) are marked NOT VERIFIED (shown in red with the reason)." : "")
                + (raw > 0 ? "  Placeholders are shown in red with the reason and their raw bytes." : "");
        }
    }

    /// <summary>True (and a message) when the open document is read-only.</summary>
    bool RefuseReadOnly(string what)
    {
        if (_doc?.ReadOnlyReason is not { } why) return false;
        _ = MessageBox(what, why);
        return true;
    }

    internal bool IsReadOnlyDocForCheck => _doc?.ReadOnlyReason is not null;

    /// <summary>True (and a message) when the open document came from an .RSS and is not yet a .s5l project.</summary>
    bool RefuseRssDocument(string what)
    {
        if (_doc?.IsRssDocument != true) return false;
        _ = MessageBox(what, "This project was opened from an RSLogix 500 .RSS. " + what + " needs a Studio 500 project: use File > Save As and choose Studio 500 project (.s5l) first.");
        return true;
    }

    /// <summary>Write a NEW .RSS; refusals are shown as plain text and nothing is written.</summary>
    async Task<bool> WriteNewRss(string path)
    {
        try
        {
            var o = _doc!.SaveRssAs(path);
            RefreshReadOnlyBanner(); UpdateChrome(); UpdateTitle();
            _status.Text = "Wrote new .RSS " + path + " (" + string.Join("; ", o.Changes.Take(3)) + (o.Changes.Count > 3 ? "; and " + (o.Changes.Count - 3) + " more" : "") + "). The original .RSS was not changed.";
            return true;
        }
        catch (Exception ex) when (ex is InvalidOperationException or RssFormatException)
        {
            await MessageBox("Save As .RSS", ex.Message);
            return false;
        }
    }

    /// <summary>Save As for an .RSS-opened project. Read in full: a NEW .RSS (RssWriter) or a .s5l. Otherwise: pick the
    /// processor, then the .s5l path. Never writes the source .RSS.</summary>
    async Task<bool> SaveRssAsDialog()
    {
        string? proc = null;
        var src = _doc!.RssSource!;
        if (!src.Complete)
        {
            var list = string.Join("\n", src.Missing.Take(6).Select(m => "- " + m)) + (src.Missing.Count > 6 ? "\n- and " + (src.Missing.Count - 6) + " more (see Notes)" : "");
            var ans = await Ui.Ask(this, "Save As (from .RSS)",
                "This .RSS was not read in full, so Save As cannot keep everything. Not read:\n" + list + "\n\n"
                + "Save As can write the ladder and documentation only: choose the processor and the project gets that processor's standard header, no I/O modules and no data values.\n"
                + "The .RSS is not changed.",
                "MicroLogix 1400", "MicroLogix 1100", "Cancel");
            proc = ans switch { "MicroLogix 1400" => "ML1400", "MicroLogix 1100" => "ML1100", _ => "" };
            if (proc.Length == 0) return false;
        }
        // Suggest the .RSS file's own name (the PROJECT name inside is often shared: all stations can share one name).
        var baseName = LadderApi.SafeProjectName(Path.GetFileNameWithoutExtension(src.Project.Path)) is { Length: > 0 } nm ? nm : "Program";
        string suggested = LogicProject.DefaultProjectPath(ProjectsFolder.Current(), baseName, null);
        Avalonia.Platform.Storage.IStorageFolder? start = null;
        try { Directory.CreateDirectory(Path.GetDirectoryName(suggested)!); start = await StorageProvider.TryGetFolderFromPathAsync(Path.GetDirectoryName(suggested)!); } catch { }
        start ??= await ProjectsFolderUi.Start(StorageProvider);
        var s5lType = new Avalonia.Platform.Storage.FilePickerFileType(Studio500.Core.Studio.LogicProjectArchive.FilterName) { Patterns = Studio500.Core.Studio.LogicProjectArchive.FilterPatterns };
        var rssType = new Avalonia.Platform.Storage.FilePickerFileType("RSLogix 500 project, new file (*.RSS)") { Patterns = new[] { "*.RSS", "*.rss" } };
        // Read in full: a NEW .RSS is offered first, with a new name (the original is never a target).
        var file = await StorageProvider.SaveFilePickerAsync(new Avalonia.Platform.Storage.FilePickerSaveOptions
        {
            Title = src.Complete ? "Save As (new .RSS or Studio 500 project)" : "Save As",
            SuggestedFileName = src.Complete ? baseName + "_S500.RSS" : Path.GetFileName(suggested),
            SuggestedStartLocation = start, DefaultExtension = src.Complete ? "RSS" : "s5l",
            FileTypeChoices = src.Complete ? new[] { rssType, s5lType } : new[] { s5lType },
            ShowOverwritePrompt = false,
        });
        if (file is null) return false;
        var path = file.Path.LocalPath;
        if (src.Complete && RssImport.IsRssPath(path)) return await WriteNewRss(path);
        if (!Studio500.Core.Studio.LogicProjectArchive.IsProjectPath(path)) path += Studio500.Core.Studio.LogicProjectArchive.Extension;
        try
        {
            var bak = _doc.SaveRssAsProject(path, proc, LogicRevision.Version);
            RefreshReadOnlyBanner();
            UpdateChrome();
            UpdateTitle();
            _status.Text = ProjectSaveStatus("Saved As", _doc.CurrentPath ?? path, bak) + " (from .RSS; the .RSS was not changed)";
            RecentStore.Record(_doc.CurrentPath ?? path, RecentKind.Logic);
            return true;
        }
        catch (Exception ex)
        {
            await MessageBox("Save As failed", ex.Message);
            return false;
        }
    }
}
