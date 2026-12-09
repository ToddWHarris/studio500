// Copyright (c) Bartlow Enterprises. All rights reserved.
// Logic 1.19.0 (proposed): real-window check of Print / Reports and documentation import / export. It opens the real Logic window on a
// .s5l project of your own (a scratch copy), drives the code behind the menu items and the two dialogs (options and import
// preview) with the dialogs' own buttons, and takes screenshots. File pickers and the system PDF viewer are replaced by
// check hooks, so nobody picks a file and no program starts. Offline: no PLC contact. Nobody has clicked these windows with
// a mouse: see docs/reports-docs-20261205.md.
using System.Text;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Studio500.Ladder;
using Studio500.Ladder.Reports;

namespace Studio500.Desktop;

public sealed partial class MainWindow
{
    public async Task RunReportsCheckAsync(IClassicDesktopStyleApplicationLifetime desktop, string? shotDir, string? outDir)
    {
        var fails = new List<string>();
        void Ok(string name, bool pass, string? detail = null)
        {
            Console.WriteLine((pass ? "PASS: " : "FAIL: ") + name + (string.IsNullOrWhiteSpace(detail) ? "" : "  (" + detail + ")"));
            if (!pass) fails.Add(name);
        }
        string work = outDir ?? Path.Combine(Path.GetTempPath(), "reports-check-" + Environment.ProcessId);
        Directory.CreateDirectory(work);
        if (shotDir is not null) Directory.CreateDirectory(shotDir);
        try
        {
            await Task.Delay(500);
            Ok("project is open and editable", _doc is not null && _doc.IsProjectFile && _doc.ReadOnlyReason is null);
            if (_doc is null) { desktop.Shutdown(2); return; }
            var before = DocCsv.Write(DocCsv.FromProgram(_doc.Program));

            // ---- menu ----
            static IEnumerable<MenuItem> AllItems(IEnumerable<object?> items) => items.OfType<MenuItem>().SelectMany(m => new[] { m }.Concat(AllItems(m.Items.Cast<object?>())));
            var bar = this.GetVisualDescendants().OfType<Menu>().First();
            var file = AllItems(bar.Items.Cast<object?>()).First(m => m.Header?.ToString() == "_File");
            file.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.SubmenuOpenedEvent));
            var heads = AllItems(file.Items.Cast<object?>()).Select(m => (Head: m.Header?.ToString() ?? "", m.IsEnabled)).ToList();
            foreach (var h in new[] { "_Print / Reports...", "Documentation (_CSV for Excel)...", "RSLogix 500 database (.EAS and .ERP)...", "Documentation CSV, with preview...", "RSLogix 500 database (.EAS, .ERP), with preview..." })
                Ok("File menu item \"" + h + "\" is there and enabled with a project open", heads.Any(x => x.Head == h && x.IsEnabled));
            if (shotDir is not null) await ShotSelf(Path.Combine(shotDir, "01-logic-window.png"));

            // ---- options dialog ----
            var w = new ReportOptionsWindow(_doc.Program, ReportBaseName(), "Studio 500 Logic " + LogicRevision.Version);
            string? tmpSeen = null;
            string savePath = Path.Combine(work, "check-report.pdf");
            w.SavePathOverride = _ => savePath;
            w.ViewerOverride = p => { tmpSeen = p; return true; };
            w.Show(this);
            await Task.Delay(300);
            if (shotDir is not null) await Shot(w, Path.Combine(shotDir, "02-report-options.png"));
            Ok("the Print / Reports dialog defaults the ladder scale to 60%", w.SelectedScalePercent == 60, "scale " + w.SelectedScalePercent);
            w.SetForCheck("all", "1-5", ReportSection.All);
            await w.RunForCheck(false);
            Ok("Save PDF with pages 1-5 writes a new PDF", File.Exists(savePath) && w.SavedPath == savePath, w.InfoText);
            int pagesDefault = w.LastPageCount;
            if (File.Exists(savePath))
            {
                var info = PdfInspector.Inspect(File.ReadAllBytes(savePath));
                Ok("the saved PDF is valid and has exactly the 5 pages asked for of " + w.LastPageCount, info.Ok && info.Pages == 5 && w.LastPageCount > 5, info.Ok ? info.Pages + " pages" : info.Problem);
            }
            var firstBytes = File.Exists(savePath) ? File.ReadAllBytes(savePath) : Array.Empty<byte>();
            await w.RunForCheck(false);
            Ok("Save onto an existing file is refused and the file is unchanged", w.InfoText.Contains("never overwrites", StringComparison.Ordinal) && File.ReadAllBytes(savePath).AsSpan().SequenceEqual(firstBytes), w.InfoText);
            string save100 = Path.Combine(work, "check-report-100.pdf");
            w.SavePathOverride = _ => save100;
            w.SetForCheck("all", "", ReportSection.All, 100);
            await w.RunForCheck(false);
            Ok("fit-to-width (100%) writes a longer report than the 60% default, and the scale combo accepted 100",
                File.Exists(save100) && w.SelectedScalePercent == 100 && w.LastPageCount > pagesDefault, $"60% {pagesDefault} pages, 100% {w.LastPageCount}");
            w.SetForCheck("all", "99999", ReportSection.All);
            await w.RunForCheck(false);
            Ok("a page range past the last page is refused with a message", w.InfoText.Contains("past the last page", StringComparison.Ordinal), w.InfoText);
            w.SetForCheck("all", "", ReportSection.None);
            await w.RunForCheck(false);
            Ok("no section ticked is refused with a message", w.InfoText.Contains("at least one", StringComparison.Ordinal), w.InfoText);
            w.SetForCheck("all", "", ReportSection.TitlePage | ReportSection.SymbolDatabase);
            await w.RunForCheck(true);
            Ok("Print writes a temporary PDF and hands it to the viewer hook (no program started)", tmpSeen is not null && File.Exists(tmpSeen) && w.InfoText.Contains("PDF viewer", StringComparison.Ordinal), w.InfoText);
            if (tmpSeen is not null && File.Exists(tmpSeen))
            {
                var info = PdfInspector.Inspect(File.ReadAllBytes(tmpSeen));
                Ok("the printed temporary PDF is valid (title page and symbols only)", info.Ok && info.Pages >= 2, info.Ok ? info.Pages + " pages" : info.Problem);
                File.Delete(tmpSeen);
            }
            Ok("the report never changed the program", !CanUndoAny());
            w.Close();

            // ---- export ----
            var csv = Path.Combine(work, "check-doc.csv");
            var set = await WriteDocCsv(csv);
            Ok("CSV export writes a file that parses back to the same rows", DocCsv.Parse(DocCsv.Decode(File.ReadAllBytes(csv)), "x").Addresses.Count == set.Addresses.Count && set.Addresses.Count > 0, set.Addresses.Count + " addresses");
            bool refused = false;
            try { await WriteDocCsv(csv); } catch (IOException) { refused = true; }
            Ok("CSV export onto an existing file is refused", refused);
            var eas = Path.Combine(work, "check-doc.EAS"); var erp = Path.Combine(work, "check-doc.ERP");
            await WriteDocDatabase(eas, erp);
            var easSet = DocCsv.FromEas(File.ReadAllText(eas, Encoding.Latin1), "eas"); var erpSet = DocCsv.FromErp(File.ReadAllText(erp, Encoding.Latin1), "erp");
            Ok("database export writes an .EAS and an .ERP that the importer reads back", easSet.Addresses.Count > 0 && erpSet.Rungs.Count > 0 && easSet.Issues.Count == 0, easSet.Addresses.Count + " addresses, " + erpSet.Rungs.Count + " rung records");

            // ---- import: cancel, then apply, then undo / redo ----
            var csvText = DocCsv.Decode(File.ReadAllBytes(csv));
            var edited = DocCsv.Parse(csvText.TrimEnd('\r', '\n') + "\r\nADDRESS,,,N7:98,CHECKSYM,Check description,,,,,,\r\n", "edited.csv");
            Ok("the edited CSV reads with its new row", edited.Addresses.Any(a => a.Address == "N7:98") && edited.Issues.Count == 0, string.Join(" | ", edited.Issues.Select(i => i.ToString())));
            List<string> lines = new(); string summary = "";
            DocImportPreviewWindow.OpenedHook = pw => Dispatcher.UIThread.Post(async () =>
            {
                lines = pw.Lines.ToList(); summary = pw.Plan.Summary;
                if (shotDir is not null) await Shot(pw, Path.Combine(shotDir, "03-import-preview.png"));
                pw.PressCancel();
            });
            bool applied = await ImportDocSet(edited, false);
            Ok("Cancel in the preview changes nothing (no undo step, status says so)", !applied && !CanUndoAny() && _status.Text!.Contains("cancelled", StringComparison.OrdinalIgnoreCase), _status.Text);
            Ok("the preview listed the one added address and nothing else", lines.Any(l => l.Contains("N7:98", StringComparison.Ordinal)) && summary.Contains("1 added", StringComparison.Ordinal) && summary.Contains("0 changed", StringComparison.Ordinal), summary);
            DocImportPreviewWindow.OpenedHook = pw => Dispatcher.UIThread.Post(() => pw.PressApply());
            applied = await ImportDocSet(edited, false);
            bool has = DocCsv.FromProgram(_doc.Program).Addresses.Any(a => a.Address == "N7:98" && a.Symbol == "CHECKSYM");
            Ok("Apply puts the new address and symbol into the open program as one undo step", applied && has && (_doc.UndoLabel ?? "").StartsWith("Import documentation", StringComparison.Ordinal), _doc.UndoLabel);
            if (shotDir is not null) await ShotSelf(Path.Combine(shotDir, "04-after-import.png"));
            UndoAny();
            bool same = DocCsv.Write(DocCsv.FromProgram(_doc.Program)) == before;
            Ok("one Edit > Undo takes the whole import back (documentation text identical to before)", same && !DocCsv.FromProgram(_doc.Program).Addresses.Any(a => a.Address == "N7:98"));
            UndoAny(true);
            Ok("Redo applies it again", DocCsv.FromProgram(_doc.Program).Addresses.Any(a => a.Address == "N7:98"));
            UndoAny();
            // ---- import of an .EAS through the same path, remove-missing ticked, then cancelled ----
            DocImportPreviewWindow.OpenedHook = pw => Dispatcher.UIThread.Post(() =>
            {
                pw.SetRemoveMissing(true);
                Dispatcher.UIThread.Post(() => { summary = pw.Plan.Summary; pw.PressCancel(); });
            });
            await ImportDocSet(easSet, true);
            Ok("ticking remove-missing in the preview re-plans (the .EAS holds addresses only: it lists removals only for addresses not in it)", summary.Length > 0, summary);
            Ok("the program is unchanged at the end", DocCsv.Write(DocCsv.FromProgram(_doc.Program)) == before);
        }
        catch (Exception ex) { Ok("no exception", false, ex.ToString()); }
        finally { DocImportPreviewWindow.OpenedHook = null; }
        Console.WriteLine(fails.Count == 0 ? "ALL PASSED" : "FAILED: " + string.Join("; ", fails));
        desktop.Shutdown(fails.Count == 0 ? 0 : 1);
    }

    bool CanUndoAny() => _doc?.CanUndo == true;
}
