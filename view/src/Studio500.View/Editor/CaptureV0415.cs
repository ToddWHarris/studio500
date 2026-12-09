using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Controls.Primitives;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Studio500.View.Comms;

namespace Studio500.View.Editor;

/// <summary>--design --capture-v0415 DIR (View 0.4.15 .. in the Designer): the Write whitelist page (project
/// never-write list with Add / Remove and its confirmation, F Float checkbox), the PLC addresses (tags.json) browser at
/// Level 1 / 2 / 3 with the fields filled from the selected row, the Min role dropdown (role names), the Tag Database Min role
/// dropdown, and the ENTER PIN / CONFIRM popups open in the canvas. Temp copy of Sample-Station; PNGs and v0415-ui.log; no PLC.</summary>
static class CaptureV0415
{
    public static async Task Run(DesignerWindow w, string dir, IClassicDesktopStyleApplicationLifetime life)
    {
        Directory.CreateDirectory(dir);
        var log = new StringBuilder();
        int fails = 0, n = 1;
        void L(string s) { log.AppendLine(s); Console.WriteLine(s); }
        void Check(bool ok, string what) { L((ok ? "PASS " : "FAIL ") + what); if (!ok) fails++; }
        async Task Settle(int ms = 300) { await Task.Delay(ms); Dispatcher.UIThread.RunJobs(); }
        async Task Shot(Visual c, string name)
        {
            await Settle(400);
            if (c is Control cc) cc.UpdateLayout();
            int bw = Math.Max(16, (int)Math.Ceiling(c.Bounds.Width)), bh = Math.Max(16, (int)Math.Ceiling(c.Bounds.Height));
            var bmp = new RenderTargetBitmap(new PixelSize(bw, bh), new Vector(96, 96));
            bmp.Render(c);
            var path = System.IO.Path.Combine(dir, $"{n++:00}-{name}.png");
            using (var fs = File.Create(path)) bmp.Save(fs);
            L("wrote " + path);
        }
        static IEnumerable<T> All<T>(Control root) => new[] { root }.Concat(root.GetLogicalDescendants().OfType<Control>()).OfType<T>();
        T Named<T>(string name) where T : Control => All<T>(w).First(c => c.Name == name);
        static void Click(Button b) => b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Button Btn(Control root, string text) => All<Button>(root).First(b => b.Content as string == text);

        var tmp = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "studio500-view-v0415-ui-" + Guid.NewGuid().ToString("N")[..8]);
        try
        {
            w.Width = 1440; w.Height = 900;
            await Settle(1200);
            var sample = Program.FindSample();
            if (sample is null) { Check(false, "Sample-Station sample found"); return; }
            var saved = ProjectWriter.Save(EditableProject.Load(sample), System.IO.Path.Combine(tmp, Program.SampleName), backupPrev: false);
            new TagDatabase { Tags = [new() { Name = "SP", DataType = "INT", Access = "ReadWrite", MinRole = 2, InitialValue = System.Text.Json.Nodes.JsonValue.Create(3) }] }.Save(saved.Folder);
            w.OpenPath(saved.ManifestPath);
            w.Width = 1440; w.Height = 900;
            await Settle(600);
            var p = w.Project!;

            // ---- / Write whitelist
            w.ShowPageForTest("whitelist");
            await Settle(500);
            var never = Named<ListBox>("neverWriteList");
            var items = never.Items.OfType<ListBoxItem>().Select(i => i.Tag as string).ToList();
            Check(items.SequenceEqual(["B3:0/5", "B3:0/11", "B3:0/12", "B3:0/15"]), "the project never-write list shows B3:0/5, B3:0/11, B3:0/12, B3:0/15: " + string.Join(", ", items));
            var pageRoot = never.GetLogicalAncestors().OfType<ScrollViewer>().First();
            var texts = All<TextBlock>(pageRoot).Select(t => t.Text ?? "").ToList();
            Check(!texts.Any(t => t.Contains("Locked", StringComparison.OrdinalIgnoreCase) || t.Contains("built-in", StringComparison.OrdinalIgnoreCase) || t.Contains('\u2014')),
                "no Locked / built-in section and no em dash on the page: " + string.Join(" | ", texts.Where(t => t.Contains("Locked", StringComparison.OrdinalIgnoreCase) || t.Contains("built-in", StringComparison.OrdinalIgnoreCase) || t.Contains('\u2014')).Select(t => t.Length > 90 ? t[..90] : t)));
            var f = Named<CheckBox>("writableF");
            Check(f.IsChecked == false && Named<CheckBox>("writableB").IsChecked == true && Named<CheckBox>("writableN").IsChecked == true, "F (Float) is a normal checkbox, off; B and N on");
            await Shot(w, "whitelist-page");
            f.IsChecked = true; await Settle();
            Check(p.Station.WritableFiles.Contains("F") && p.Dirty, "checking F stores it in writableFiles (project changed)");
            f.IsChecked = false; await Settle();
            Check(!p.Station.WritableFiles.Contains("F"), "unchecking F removes it");
            var add = Named<TextBox>("neverWriteAdd");
            add.Text = "n7:99";
            Click(Btn(w, "Add")); await Settle();
            Check(p.Station.NeverWrite.Contains("N7:99") && Named<ListBox>("neverWriteList").Items.Count == 5, "Add puts N7:99 on the list (written canonical)");
            string? asked = null;
            ListEditors.ConfirmRemoveOverride = a => { asked = a; return false; };
            never = Named<ListBox>("neverWriteList");
            never.SelectedItem = never.Items.OfType<ListBoxItem>().First(i => i.Tag as string == "B3:0/11");
            Click(Btn(w, "Remove")); await Settle();
            Check(asked == "B3:0/11" && p.Station.NeverWrite.Contains("B3:0/11"), "Remove asks first; No keeps B3:0/11");
            ListEditors.ConfirmRemoveOverride = a => { asked = a; return true; };
            never.SelectedItem = never.Items.OfType<ListBoxItem>().First(i => i.Tag as string == "N7:99");
            Click(Btn(w, "Remove")); await Settle();
            Check(!p.Station.NeverWrite.Contains("N7:99") && p.Station.NeverWrite.Count == 4, "Yes removes N7:99");
            ListEditors.ConfirmRemoveOverride = null;
            await Shot(w, "whitelist-page-after-edits");

            // ---- tag browser
            w.ShowPageForTest("tags");
            await Settle(600);
            var files = Named<ListBox>("tagFiles");
            var fileKeys = files.Items.OfType<ListBoxItem>().Select(i => i.Tag as string).ToList();
            Check(fileKeys.SequenceEqual(["O", "I", "S", "B3", "T4", "C5", "N7", "F8"]), "Level 1: data files O I S B3 T4 C5 N7 F8: " + string.Join(" ", fileKeys));
            Check(!Named<TextBox>("tagAddress").IsEnabled, "the editor fields are off until a row is picked (no blank editable fields)");
            await Shot(w, "tags-level1");
            files.SelectedItem = files.Items.OfType<ListBoxItem>().First(i => i.Tag as string == "B3");
            await Settle(500);
            var tree = Named<TreeView>("tagTree");
            var words = tree.Items.OfType<TreeViewItem>().ToList();
            Check(words.Count == 6 && words.All(x => !x.IsExpanded), "Level 2: B3 shows the sample's 6 words, collapsed: " + words.Count);
            await Shot(w, "tags-level2-b3-words");
            var b30 = words.First(x => x.Tag is TagTree.Node { Key: "B3:0" });
            tree.SelectedItem = b30; await Settle(500);
            Check(b30.IsExpanded && b30.Items.Count == 12, "Level 3: picking B3:0 opens its 12 used bits: " + b30.Items.Count);
            var bit5 = b30.Items.OfType<TreeViewItem>().First(x => x.Tag is TagTree.Node { Key: "B3:0/5" });
            tree.SelectedItem = bit5; await Settle(400);
            Check(Named<TextBox>("tagAddress").Text == "B3:0/5" && !Named<CheckBox>("tagWritable").IsEnabled && All<TextBlock>(w).Any(t => (t.Text ?? "").Contains("never-write list")),
                "B3:0/5 fills the fields; Writable is off because it is on the project never-write list");
            await Shot(w, "tags-level3-b3-0-bits");
            var bit1 = b30.Items.OfType<TreeViewItem>().First(x => x.Tag is TagTree.Node { Key: "B3:0/1" });
            tree.SelectedItem = bit1; await Settle(400);
            var t1 = p.Tags.First(t => t.Address == "B3:0/1");
            var role = Named<ComboBox>("tagMinRole");
            Check(Named<TextBox>("tagAddress").Text == "B3:0/1" && Named<TextBox>("tagName").Text == t1.Name && Named<TextBox>("tagAddress").IsEnabled && DesignerUi.SelectedLevel(role) == t1.MinRole,
                $"B3:0/1 fills Address, Name ({t1.Name}) and Min role ({t1.MinRole}) and the fields are editable");
            var roleLabels = role.Items.Select(i => (i as ComboBoxItem)?.Content as string ?? i?.ToString() ?? "").ToList();
            Check(roleLabels.SequenceEqual(["None / View (0)", "Operator (1)", "Maintenance (2)", "Engineer (3)"]), "Min role is a dropdown of role names: " + string.Join(", ", roleLabels));
            role.IsDropDownOpen = true; await Settle(600);
            await Shot(w, "tags-min-role-dropdown-window");
            var popup = role.GetVisualDescendants().OfType<Popup>().FirstOrDefault() ?? role.GetLogicalDescendants().OfType<Popup>().FirstOrDefault();
            if (popup?.Child is Control pc && pc.Bounds.Width > 0) await Shot(pc, "tags-min-role-dropdown-list");
            else L("NOTE the dropdown list is drawn in its own popup window; its picture is not captured (the closed combo and its items are checked above)");
            role.IsDropDownOpen = false; await Settle();
            DesignerUi.SetRole(role, 3);
            Click(Btn(w, "Apply")); await Settle(400);
            Check(t1.MinRole == 3 && p.Dirty, "picking Engineer (3) and Apply stores minRole 3 (was " + 2 + ")");
            var bitNames = b30.Items.OfType<TreeViewItem>().Select(x => ((TagTree.Node)x.Tag!).Key).ToList();
            bitNames = Named<TreeView>("tagTree").Items.OfType<TreeViewItem>().First(x => x.Tag is TagTree.Node { Key: "B3:0" }).Items.OfType<TreeViewItem>().Select(x => ((TagTree.Node)x.Tag!).Key).ToList();
            Check(bitNames.IndexOf("B3:0/2") < bitNames.IndexOf("B3:0/10"), "bits in number order (B3:0/2 before B3:0/10)");
            files.SelectedItem = files.Items.OfType<ListBoxItem>().First(i => i.Tag as string == "T4");
            await Settle(400);
            var t4 = Named<TreeView>("tagTree").Items.OfType<TreeViewItem>().First();
            Named<TreeView>("tagTree").SelectedItem = t4; await Settle(400);
            await Shot(w, "tags-level3-t4-elements");

            w.ShowTagDatabase(); await Settle(600);
            w.TagDbPage!.Select("SP"); await Settle(500);
            var dbRole = All<ComboBox>(w).FirstOrDefault(c => c.Name == "tagDbMinRole");
            var dbLabels = dbRole?.Items.Select(i => (i as ComboBoxItem)?.Content as string ?? i?.ToString() ?? "").ToList() ?? [];
            Check(dbRole is not null && DesignerUi.SelectedLevel(dbRole) == 2 && dbLabels.Take(4).SequenceEqual(["None / View (0)", "Operator (1)", "Maintenance (2)", "Engineer (3)"]), "the Tag Database Min role is the same role dropdown: " + (dbRole is null ? "not found: " + string.Join(",", All<ComboBox>(w).Select(c => c.Name)) : string.Join(", ", dbLabels)));
            await Shot(w, "tagdb-min-role");

            // ---- / popups in the canvas
            w.ShowPageForTest(("popup", "pin")); await Settle(800);
            Check(w.Canvas.Screen?.Id == "pin" && w.Canvas.Screen.Objects.Count == 15, "popups/pin opens in the canvas with its 15 objects (editable like any popup)");
            await Shot(w, "designer-pin-popup");
            w.Canvas.Select("PinKey_5"); await Settle(500);
            var digit = All<ComboBox>(w).FirstOrDefault(c => c.PlaceholderText == "Digit");
            L(digit is null ? "NOTE the Digit field is inside the Events editor; not opened in this capture" : "Digit field shows " + digit.SelectedItem);
            await Shot(w, "designer-pin-key-selected");
            w.ShowPageForTest(("popup", "confirm")); await Settle(800);
            Check(w.Canvas.Screen?.Id == "confirm" && w.Canvas.Screen.Objects.Count == 3, "popups/confirm opens in the canvas with its message and two buttons");
            await Shot(w, "designer-confirm-popup");
            Check(!p.Validate().Errors.Any(), "Validate: no errors on the edited copy (" + string.Join("; ", p.Validate().Errors.Take(3)) + ")");
        }
        catch (Exception e) { Check(false, "capture-v0415 threw: " + e); }
        finally
        {
            ListEditors.ConfirmRemoveOverride = null;
            try { Directory.Delete(tmp, true); } catch { }
            L(fails == 0 ? "RESULT: PASS" : $"RESULT: FAIL ({fails})");
            File.WriteAllText(System.IO.Path.Combine(dir, "v0415-ui.log"), log.ToString());
            Environment.ExitCode = fails == 0 ? 0 : 1;
            life.Shutdown(fails == 0 ? 0 : 1);
        }
    }
}
