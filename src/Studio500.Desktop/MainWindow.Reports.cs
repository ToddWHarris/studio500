// Copyright (c) Bartlow Enterprises. All rights reserved.
// Logic 1.19.0 (proposed): File > Print / Reports..., and documentation export / import (CSV for Excel, RSLogix 500 .EAS and .ERP)
// with a preview diff. Export never overwrites a file. Import is one undo step, only runs on an editable project (never an
// .RSS opened read-only), and never writes the file it reads. All of it is offline; there is no PLC contact.
using System.Text;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Platform.Storage;
using Studio500.Ladder;
using Studio500.Ladder.Reports;

namespace Studio500.Desktop;

public sealed partial class MainWindow
{
    readonly List<MenuItem> _reportItems = new();

    void AddReportMenus(MenuItem file, MenuItem import, MenuItem export)
    {
        MenuItem Track(MenuItem m) { _reportItems.Add(m); return m; }
        export.Items.Add(new Separator());
        export.Items.Add(Track(Item("Documentation (_CSV for Excel)...", async () => await ExportDocCsvDialog())));
        export.Items.Add(Track(Item("RSLogix 500 database (.EAS and .ERP)...", async () => await ExportDocDatabaseDialog())));
        import.Items.Add(new Separator());
        import.Items.Add(Track(Item("Documentation CSV, with preview...", async () => await ImportDocDialog(false))));
        import.Items.Add(Track(Item("RSLogix 500 database (.EAS, .ERP), with preview...", async () => await ImportDocDialog(true))));
        file.Items.Add(Track(Item("_Print / Reports...", async () => await ReportsDialog(), Key.P, KeyModifiers.Control)));
        file.SubmenuOpened += (_, _) => { foreach (var m in _reportItems) m.IsEnabled = _doc is not null; };
    }

    string ReportBaseName()
    {
        var b = _doc?.Project?.BaseName;
        if (!string.IsNullOrWhiteSpace(b)) return b!;
        var s = _doc?.Program.Source;
        return string.IsNullOrWhiteSpace(s) ? (_doc?.Program.Name ?? "program") : Path.GetFileNameWithoutExtension(s.TrimEnd('/', '\\'));
    }

    async Task ReportsDialog()
    {
        if (_doc is null) { await MessageBox("Print / Reports", "Open a program first."); return; }
        var w = new ReportOptionsWindow(_doc.Program, ReportBaseName(), "Studio 500 Logic " + LogicRevision.Version);
        await w.ShowDialog(this);
    }

    /// <summary>Ask for a path that does not exist yet. Studio 500 never overwrites a file.</summary>
    async Task<string?> PickNewFile(string title, string suggested, string ext, string typeName)
    {
        while (true)
        {
            var f = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = title, SuggestedFileName = suggested, DefaultExtension = ext.TrimStart('.'),
                FileTypeChoices = new[] { new FilePickerFileType(typeName) { Patterns = new[] { "*" + ext } } },
            });
            if (f is null) return null;
            var path = f.Path.LocalPath;
            if (!File.Exists(path)) return path;
            await MessageBox(title, path + " already exists. Studio 500 never overwrites a file: choose a new name.");
        }
    }

    async Task ExportDocCsvDialog()
    {
        if (_doc is null) { await MessageBox("Export documentation", "Open a program first."); return; }
        var path = await PickNewFile("Export documentation (CSV for Excel)", ReportBaseName() + " documentation.csv", ".csv", "CSV");
        if (path is null) return;
        var set = await WriteDocCsv(path);
        _status.Text = $"Exported {set.Addresses.Count} addresses, {set.Rungs.Count} rung comments or titles and {set.DataFiles.Count} data file names to {path}";
        await MessageBox("Export documentation", $"Wrote {path}\n\n{set.Addresses.Count} address rows, {set.Rungs.Count} rung rows, {set.DataFiles.Count} data file rows.\n\n"
            + "Open it in Excel, edit the Symbol, Description and Rung Comment cells, save as CSV, then use File > Import > Documentation CSV, with preview. "
            + "Keep the header row and the Type column. Excel may reinterpret cells such as 1/2 as dates: format the columns as Text before saving (not verified in Excel here).");
    }

    /// <summary>Write the documentation CSV to a new file (never overwrites; CreateNew throws when it exists).</summary>
    internal async Task<DocSet> WriteDocCsv(string path)
    {
        var set = DocCsv.FromProgram(_doc!.Program);
        await using (var fs = new FileStream(path, FileMode.CreateNew, FileAccess.Write)) await fs.WriteAsync(DocCsv.Encode(DocCsv.Write(set)));
        return set;
    }

    /// <summary>Write the .EAS and .ERP to new files (never overwrites).</summary>
    internal async Task WriteDocDatabase(string eas, string erp)
    {
        var p = _doc!.Program;
        await using (var fs = new FileStream(eas, FileMode.CreateNew, FileAccess.Write)) await fs.WriteAsync(Encoding.Latin1.GetBytes(DocsLoader.WriteEas(p)));
        var erpText = DocDatabase.Generate(p, DocDbKind.Erp) ?? DocExport.WriteErpFromRungs(p);
        await using (var fs = new FileStream(erp, FileMode.CreateNew, FileAccess.Write)) await fs.WriteAsync(Encoding.Latin1.GetBytes(erpText));
    }

    async Task ExportDocDatabaseDialog()
    {
        if (_doc is null) { await MessageBox("Export database", "Open a program first."); return; }
        var eas = await PickNewFile("Export RSLogix 500 database (.EAS, and .ERP beside it)", ReportBaseName() + ".EAS", ".EAS", "RSLogix 500 .EAS");
        if (eas is null) return;
        var erp = Path.ChangeExtension(eas, ".ERP");
        if (File.Exists(erp)) { await MessageBox("Export database", erp + " already exists. Nothing was written; choose another name."); return; }
        await WriteDocDatabase(eas, erp);
        _status.Text = "Exported " + Path.GetFileName(eas) + " and " + Path.GetFileName(erp);
        await MessageBox("Export database", $"Wrote {eas} and {erp}.\n\nThe formats are the ones Studio 500 already reads from RSLogix 500 exports (GR002J pp. 47-48). "
            + "That RSLogix 500 itself accepts these files has not been tested.");
    }

    async Task ImportDocDialog(bool database)
    {
        if (_doc is null) { await MessageBox("Import documentation", "Open or create a project first."); return; }
        if (_doc.ReadOnlyReason is { } ro) { await MessageBox("Import documentation", ro + "\n\nUse File > Save As first (it writes a project of your own); an import never changes an .RSS."); return; }
        if (_edit is not null) { await MessageBox("Import documentation", "Accept or cancel the rung edit first (Ctrl+Enter to accept, Ctrl+Shift+X to cancel)."); return; }
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = database ? "Pick the .EAS and/or .ERP (read only)" : "Pick the documentation CSV (read only)", AllowMultiple = database,
            FileTypeFilter = database
                ? new[] { new FilePickerFileType("RSLogix 500 database") { Patterns = new[] { "*.EAS", "*.eas", "*.ERP", "*.erp" } }, new FilePickerFileType("All files") { Patterns = new[] { "*" } } }
                : new[] { new FilePickerFileType("CSV") { Patterns = new[] { "*.csv", "*.CSV" } }, new FilePickerFileType("All files") { Patterns = new[] { "*" } } },
        });
        if (files.Count == 0) return;
        var set = new DocSet();
        var sources = new List<string>();
        try
        {
            if (!database)
            {
                var path = files[0].Path.LocalPath; sources.Add(path);
                set = DocCsv.Parse(DocCsv.Decode(await File.ReadAllBytesAsync(path)), Path.GetFileName(path));
            }
            else
            {
                foreach (var f in files)
                {
                    var path = f.Path.LocalPath; sources.Add(path);
                    var text = await File.ReadAllTextAsync(path, Encoding.Latin1);
                    DocSet part;
                    if (path.EndsWith(".erp", StringComparison.OrdinalIgnoreCase)) part = DocCsv.FromErp(text, Path.GetFileName(path));
                    else if (path.EndsWith(".eas", StringComparison.OrdinalIgnoreCase)) part = DocCsv.FromEas(text, Path.GetFileName(path));
                    else { await MessageBox("Import documentation", Path.GetFileName(path) + " is not an .EAS or .ERP file."); return; }
                    set.Source += (set.Source.Length > 0 ? ", " : "") + part.Source;
                    set.Addresses.AddRange(part.Addresses); set.Rungs.AddRange(part.Rungs); set.DataFiles.AddRange(part.DataFiles); set.Issues.AddRange(part.Issues);
                    set.HasAddresses |= part.HasAddresses; set.HasRungs |= part.HasRungs; set.HasDataFiles |= part.HasDataFiles;
                }
            }
        }
        catch (Exception ex) { await MessageBox("Import documentation", "Could not read the file: " + ex.Message); return; }
        if (set.Issues.Any(i => i.Severity == Severity.Error && i.Row <= 1) && set.Addresses.Count + set.Rungs.Count + set.DataFiles.Count == 0)
        { await MessageBox("Import documentation", string.Join("\n", set.Issues.Select(i => i.ToString()))); return; }
        await ImportDocSet(set, database);
    }

    /// <summary>Preview the set against the open program and, when the user applies, import it as one undo step. Returns whether it was applied.</summary>
    internal async Task<bool> ImportDocSet(DocSet set, bool database)
    {
        if (_doc is null || _doc.ReadOnlyReason is not null || _edit is not null) return false;
        var live = _doc.Program;
        var w = new DocImportPreviewWindow(database ? "Import RSLogix 500 database: preview" : "Import documentation CSV: preview", set.Source, rm => DocImport.Plan(live, set, rm));
        await w.ShowDialog(this);
        if (!w.Applied) { _status.Text = "Import cancelled; nothing changed."; return false; }
        var plan = w.Plan;
        try { _doc.Edit("Import documentation (" + set.Source + ")", p => DocImport.Apply(p, plan)); }
        catch (Exception ex) { await MessageBox("Import documentation", "The import failed and was undone: " + ex.Message); return false; }
        _status.Text = $"Imported documentation from {set.Source}: {plan.Summary}. Edit > Undo takes it back in one step.";
        RefreshCanvas(true);
        return true;
    }
}
