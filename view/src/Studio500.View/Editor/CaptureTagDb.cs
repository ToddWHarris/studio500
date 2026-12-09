using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Studio500.View.Comms;
using System.Text;
using System.Text.Json.Nodes;

namespace Studio500.View.Editor;

/// <summary>--design --capture-tagdb DIR (Phase 2): drive the Tag Database page on a temp copy of Sample-Station. Empty page,
/// Create from tags.json, the form for a PLC tag and an HMI tag, rename with references and Undo, an address change, delete
/// refused while used, Find references, CSV export and the import preview, folders, Save and reload. PNGs and tagdb-ui.log;
/// no PLC connection, no Test Run. The retentive file goes to a temp folder (STUDIO500_VIEW_RETENTIVE_DIR).</summary>
static class CaptureTagDb
{
    public static async Task Run(DesignerWindow w, string dir, IClassicDesktopStyleApplicationLifetime life)
    {
        Directory.CreateDirectory(dir);
        var log = new StringBuilder();
        int fails = 0, n = 1;
        void L(string s) { log.AppendLine(s); Console.WriteLine(s); }
        void Check(bool ok, string what) { L((ok ? "PASS " : "FAIL ") + what); if (!ok) fails++; }
        async Task Settle(int ms = 300) { await Task.Delay(ms); Dispatcher.UIThread.RunJobs(); }
        async Task Shot(Control c, string name)
        {
            await Settle(400);
            c.UpdateLayout();
            int bw = Math.Max(16, (int)Math.Ceiling(c.Bounds.Width)), bh = Math.Max(16, (int)Math.Ceiling(c.Bounds.Height));
            var bmp = new RenderTargetBitmap(new PixelSize(bw, bh), new Vector(96, 96));
            bmp.Render(c);
            var path = System.IO.Path.Combine(dir, $"{n++:00}-{name}.png");
            using (var fs = File.Create(path)) bmp.Save(fs);
            L("wrote " + path);
        }
        static IEnumerable<T> All<T>(Control root) => new[] { root }.Concat(root.GetLogicalDescendants().OfType<Control>()).OfType<T>();
        static Button? Btn(Control root, string content) => All<Button>(root).FirstOrDefault(b => b.Content as string == content);
        static void Click(Button? b) => b?.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

        var tmp = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "studio500-view-tagdb-ui-" + Guid.NewGuid().ToString("N")[..8]);
        try
        {
            await Settle(1200);
            var sample = Program.FindSample();
            if (sample is null) { Check(false, "Sample-Station sample found"); return; }
            var loaded = EditableProject.Load(sample);
            var saved = ProjectWriter.Save(loaded, System.IO.Path.Combine(tmp, Program.SampleName), backupPrev: false);
            w.OpenPath(saved.ManifestPath);
            await Settle(600);
            var p = w.Project!;
            Check(All<TreeViewItem>(w).Any(t => t.Header as string == "Tag Database"), "project tree has Tag Database");
            Check(All<TreeViewItem>(w).Any(t => (t.Header as string)?.StartsWith("PLC addresses (tags.json)") == true), "project tree keeps PLC addresses (tags.json)");
            w.ShowTagDatabase();
            await Settle(500);
            var page = w.TagDbPage!;
            Check(page.LastMessage.Contains("No Tag Database yet") && page.LastMessage.Contains("tags.json stays"), "empty page explains how to start");
            await Shot(w, "tagdb-empty");

            // Create from tags.json
            var screensBefore = string.Join("|", p.Screens.Select(s => string.Concat(s.Def.Objects.Select(o => o.ToJsonString()))));
            var (added, _) = page.CreateFromTagsJsonNow();
            await Settle();
            Check(added == 60 && p.TagDb!.Tags.Count == 60, $"Create from tags.json: {added} tags");
            Check(string.Join("|", p.Screens.Select(s => string.Concat(s.Def.Objects.Select(o => o.ToJsonString())))) == screensBefore, "screens unchanged (they keep their direct addresses)");
            Check(w.Undo.UndoName == "Create tags from tags.json", "one Undo step: " + w.Undo.UndoName);
            Check(All<ListBox>(page).Any(l => l.Items.Count == 60), "grid lists the sample's 60 tags");
            await Shot(w, "tagdb-created");

            // Select a PLC tag that a screen uses: convert one address so the tag has uses.
            var scr = p.Screens.First(s => !s.IsPopup && s.Def.Objects.Any(o => o["tag"] is JsonValue));
            var obj = scr.Def.Objects.First(o => o["tag"] is JsonValue);
            var addr = SlcAddress.Parse((string)obj["tag"]!).Canonical;
            var tag = p.TagDb.ForAddress(addr).First();
            TagRefactor.ConvertToTag(p, addr, tag.Name, new ScopeTarget(RefScope.Project));
            int uses = TagRefactor.CountTagUses(p, tag.Name);
            page.Refresh(); page.Select(tag.Name);
            await Settle();
            Check(page.Selected == tag, "select " + tag.Name);
            Check(All<TextBlock>(page).Any(t => t.Text == "PLC tag") && All<TextBlock>(page).Any(t => t.Text == "Reference: ::Tags." + tag.Name), "form shows PLC tag and its reference");
            Check(All<TextBlock>(page).Any(t => t.Text?.StartsWith("tags.json: ") == true), "form shows the tags.json write policy row");
            Check(Btn(page, "Assign...") is not null && Btn(page, "Rename") is not null, "form has Rename and Assign...");
            await Shot(w, "tagdb-plc-tag");

            // Rename and Undo
            var old = tag.Name;
            Check(page.Rename(tag, "CAPTURE_RENAMED"), "rename to CAPTURE_RENAMED");
            await Settle();
            Check((string?)obj["tag"] == "::Tags.CAPTURE_RENAMED" && TagRefactor.CountTagUses(p, "CAPTURE_RENAMED") == uses, $"screen reference renamed ({uses} use(s)); {page.LastMessage}");
            await Shot(w, "tagdb-renamed");
            w.UndoForTest();
            await Settle();
            Check(p.TagDb!.Find(old) is not null && (string?)obj["tag"] == "::Tags." + old, "Undo restores the old name and the screen reference");
            tag = p.TagDb.Find(old)!;
            page.Select(old);
            Check(!page.Rename(tag, "has space") && page.LastMessage.Contains("letters"), "an invalid name is refused: " + page.LastMessage);
            Check(page.Selected is { } fresh && fresh.Name == old && ReferenceEquals(fresh, p.TagDb!.Find(old)), "after a refused change the form shows the project's own tag object");
            tag = page.Selected!;

            // Address change reaches the screen
            var newAddr = p.Tags.Select(r => SlcAddress.Parse(r.Address).Canonical).First(a => a != addr && TagDatabase.TypeForAddress(a) == tag.DataType && !HardWriteGuard.IsNeverWrite(p.Station, a));
            Check(page.SetAddressNow(tag, newAddr), $"Assign {newAddr}: {page.LastMessage}");
            Check(new BindingContext(p.ToStationProject()).SingleAddress((string)obj["tag"]!) == newAddr, "the screen object now reads " + newAddr + " with no screen edit");
            w.UndoForTest(); await Settle();
            tag = p.TagDb!.Find(old)!;
            Check(tag.PlcAddress == addr, "Undo puts the address back");

            // Delete refused, Find references
            page.Select(old); await Settle();
            Check(page.DeleteSelectedNoConfirm() is string why && why.Contains("used in"), "delete refused while used");
            Click(Btn(page, "Find references"));
            await Settle(500);
            var refs = BindingUi.LastDialog!;
            Check(All<ListBox>(refs).Any(l => l.Items.Count == uses), $"Find references lists {uses} place(s)");
            await Shot(refs, "find-references");
            refs.Close(); await Settle();

            // Duplicate, then delete a PLC tag that is in use by handing its references back to the address
            var dup = page.DuplicateSelected();
            Check(dup is not null && dup.Name != old && dup.PlcAddress == addr && TagRefactor.CountTagUses(p, dup.Name) == 0 && TagRefactor.CountTagUses(p, old) == uses, "Duplicate: " + page.LastMessage);
            Check(page.DeleteSelectedNoConfirm() is null && p.TagDb!.Find(dup!.Name) is null, "the unused duplicate deletes");
            page.Select(old); await Settle();
            var objBefore = (string?)obj["tag"];
            Check(page.DeleteReplacingWithAddress(page.Selected!), "delete " + old + " replacing references: " + page.LastMessage);
            Check(p.TagDb!.Find(old) is null && SlcAddress.Parse((string)obj["tag"]!).Canonical == addr, "the screen object reads " + addr + " directly again");
            w.UndoForTest(); await Settle();
            Check(p.TagDb!.Find(old) is not null && (string?)obj["tag"] == objBefore, "Undo brings the tag and the reference back");

            // HMI tag
            page.NewHmiTag("CAPTURE_HMI");
            await Settle();
            Check(page.Selected?.Name == "CAPTURE_HMI" && page.Selected.PlcAddress is null && page.Selected.Folder == "HMI", "new HMI tag in folder HMI");
            Check(All<CheckBox>(page).Any(c => (c.Content as string)?.StartsWith("Retentive") == true), "HMI tag form has Retentive");
            Check(All<TextBlock>(page).Any(t => t.Text == "Initial value"), "HMI tag form has Initial value");
            var ret = All<CheckBox>(page).First(c => (c.Content as string)?.StartsWith("Retentive") == true);
            ret.IsChecked = true;
            var form = All<StackPanel>(page).First(s => s.Children.OfType<TextBlock>().Any(t => t.Text == "Initial value"));
            var ii = form.Children.IndexOf(form.Children.OfType<TextBlock>().First(t => t.Text == "Initial value"));
            ((TextBox)form.Children[ii + 1]).Text = "12";
            Click(Btn(page, "Apply"));
            await Settle();
            var h = p.TagDb!.Find("CAPTURE_HMI")!;
            Check(h.Retentive && h.InitialValue?.GetValue<double>() == 12, "Apply saves Retentive and initial value 12: " + page.LastMessage);
            await Shot(w, "tagdb-hmi-tag");
            ((TextBox)All<StackPanel>(page).First(s => s.Children.OfType<TextBlock>().Any(t => t.Text == "Initial value")).Children[ii + 1]).Text = "abc";
            Click(Btn(page, "Apply"));
            await Settle();
            Check(page.LastMessage.Contains("does not fit") && p.TagDb.Find("CAPTURE_HMI")!.InitialValue?.GetValue<double>() == 12, "a bad initial value is refused and nothing changes: " + page.LastMessage);

            // CSV export, import preview
            var csvPath = System.IO.Path.Combine(tmp, "tags.csv");
            page.ExportCsvTo(csvPath);
            Check(File.Exists(csvPath) && File.ReadAllLines(csvPath).Length >= 62, "Export CSV: " + page.LastMessage);
            var lines = File.ReadAllLines(csvPath).ToList();
            lines.Add(""); lines.Add("");
            var head = lines[0].Split(',');
            string Row(Dictionary<string, string> v) => string.Join(",", head.Select(c => v.TryGetValue(c, out var x) ? x : ""));
            lines[^2] = Row(new() { ["Name"] = "CAPTURE_CSV_NEW", ["Folder"] = "HMI", ["Access"] = "ReadWrite", ["DataType"] = "INT", ["MinRole"] = "1", ["InitialValue"] = "5" });
            lines[^1] = Row(new() { ["Name"] = "BAD NAME" });
            File.WriteAllLines(csvPath, lines);
            _ = page.ImportCsvFrom(csvPath, null);
            await Settle(600);
            var pv = BindingUi.LastDialog!;
            Check(All<TextBlock>(pv).Any(t => t.Text?.StartsWith("1 new, 0 changed") == true && t.Text.Contains("1 with errors")), "import preview: 1 new, 0 changed, 1 with errors");
            await Shot(pv, "csv-import-preview");
            Click(Btn(pv, "Cancel")); await Settle();
            Check(p.TagDb.Find("CAPTURE_CSV_NEW") is null, "Cancel imports nothing");
            var (ca, cu) = await page.ImportCsvFrom(csvPath, true);
            Check(ca == 1 && cu == 0 && p.TagDb.Find("CAPTURE_CSV_NEW") is not null, "Import: " + page.LastMessage);
            Check(w.Undo.UndoName == "Import tags (CSV)", "import is one Undo step");

            // Folder filter
            var folders = All<ListBox>(page).First(l => l.Items.OfType<ListBoxItem>().Any(i => (i.Content as string)?.StartsWith("All tags") == true));
            folders.SelectedItem = folders.Items.OfType<ListBoxItem>().First(i => i.Tag as string == "HMI");
            await Settle();
            var grid = All<ListBox>(page).First(l => l != folders);
            Check(grid.Items.Count == 2, $"folder HMI shows its {grid.Items.Count} tags");
            await Shot(w, "tagdb-folder-hmi");

            // Save and reload
            var v = p.Validate();
            Check(!v.HasErrors, "project validates: " + string.Join("; ", v.Errors));
            var folderPath = System.IO.Path.Combine(tmp, Program.SampleName);
            ProjectWriter.Save(p, folderPath, backupPrev: false);
            var re = EditableProject.Load(folderPath);
            Check(re.TagDb?.Tags.Count == 62 && re.TagDb.Find("CAPTURE_HMI")?.Retentive == true, "Save and reload keeps 62 tags and the Retentive flag");
        }
        catch (Exception e) { Check(false, "capture-tagdb threw: " + e); }
        finally
        {
            try { Directory.Delete(tmp, true); } catch { }
            L(fails == 0 ? "RESULT: PASS" : $"RESULT: FAIL ({fails})");
            File.WriteAllText(System.IO.Path.Combine(dir, "tagdb-ui.log"), log.ToString());
            Environment.ExitCode = fails == 0 ? 0 : 1;
            life.Shutdown(fails == 0 ? 0 : 1);
        }
    }
}
