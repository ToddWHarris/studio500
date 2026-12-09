using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Layout;
using Studio500.View.Comms;
using Avalonia.Platform.Storage;
using Avalonia.Media.Imaging;
using System.Text.Json.Nodes;

namespace Studio500.View.Editor;

static class ListEditors
{
    /// <summary>Tags page (tags.json rows). 0.4.15 a three-level browser (Level 1 data files with word counts,
    /// Level 2 words, Level 3 bits and sub-elements, all sorted by number) above the Address / Name / Description / Type /
    /// Writable / Min role editor. Never-write addresses (project list, Write whitelist page) are flagged in red and their
    /// Writable box is off and locked. Min role is a role-name dropdown.</summary>
    public static Control Tags(Window owner, EditableProject p, Action dirty)
    {
        var files = new ListBox { MinWidth = 230, Width = 250 };
        files.Name = "tagFiles";
        var tree = new TreeView { HorizontalAlignment = HorizontalAlignment.Stretch };
        tree.Name = "tagTree";
        var addr = new TextBox(); var name = new TextBox(); var desc = new TextBox();
        addr.Name = "tagAddress"; name.Name = "tagName"; desc.Name = "tagDescription";
        var type = new ComboBox { ItemsSource = new[] { "BOOL", "INT16", "FLOAT32" }, SelectedIndex = 0 };
        type.Name = "tagType";
        var writable = new CheckBox { Content = "Writable" };
        writable.Name = "tagWritable";
        var role = DesignerUi.RoleCombo(p.Station.Roles, WidgetSecurity.NewItemMinRole);
        role.Name = "tagMinRole";
        var source = new TextBox();
        source.Name = "tagSource";
        var locked = new TextBlock { Foreground = DesignerUi.Danger, TextWrapping = TextWrapping.Wrap };
        var level2Head = DesignerUi.Hint("");
        TagDef? current = null;
        string? openFile = null;
        IBrush Red = new SolidColorBrush(Color.Parse("#ff6b6b"));

        static TextBlock Cell(string text, double w, IBrush? fg = null, FontWeight weight = FontWeight.Normal)
        {
            var t = new TextBlock { Text = text, Width = w, TextTrimming = TextTrimming.CharacterEllipsis, FontWeight = weight, VerticalAlignment = VerticalAlignment.Center };
            if (fg is not null) t.Foreground = fg;
            return t;
        }
        string Access(TagTree.Node n) => n.NeverWrite ? "NEVER-WRITE (project list)" : n.Tag is null ? "" : n.Tag.Writable ? "writable, " + RoleLabel(n.Tag.MinRole) : "read only";
        string RoleLabel(int level) => WidgetSecurity.MinRoleChoices(p.Station.Roles, level).First(c => c.Level == level).Label;
        Control RowFor(TagTree.Node n, bool word)
        {
            var fg = n.NeverWrite ? Red : null;
            var sp = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            sp.Children.Add(Cell(word ? n.Key : n.Key, 130, fg, word ? FontWeight.SemiBold : FontWeight.Normal));
            var d = n.Tag is null ? (n.Children.Count > 0 ? $"{n.Children.Count} {(n.Children.Any(c => c.Label.StartsWith('.')) ? "items" : "bits")} used" : "") : (n.Tag.Description ?? n.Tag.Name ?? "");
            if (word && n.Tag is not null && n.Children.Count > 0) d += $"   ({n.Children.Count} used)";
            sp.Children.Add(Cell(d, 380, fg ?? (n.Tag is null ? DesignerUi.Muted : null)));
            sp.Children.Add(Cell(Access(n), 220, fg, n.NeverWrite ? FontWeight.Bold : FontWeight.Normal));
            return sp;
        }
        List<TagTree.FileNode> model = [];
        void FillFiles()
        {
            model = TagTree.Build(p.Tags, p.Station);
            files.Items.Clear();
            foreach (var f in model)
            {
                var sp = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
                sp.Children.Add(Cell(f.File, 60, null, FontWeight.SemiBold));
                sp.Children.Add(Cell($"{f.WordCount} {(f.WordCount == 1 ? "word" : "words")}", 80));
                sp.Children.Add(Cell($"{f.TagCount} tags", 70, DesignerUi.Muted));
                files.Items.Add(new ListBoxItem { Content = sp, Tag = f.File });
            }
        }
        void FillWords(string? file, TagDef? select = null)
        {
            openFile = file;
            tree.Items.Clear();
            var f = model.FirstOrDefault(x => x.File == file);
            level2Head.Text = f is null ? "Pick a data file on the left." : $"Level 2: words in {f.File} ({f.Title}, {f.WordCount} words). Click a word to show its bits.";
            if (f is null) return;
            TreeViewItem? toSelect = null;
            foreach (var w in f.Words)
            {
                var wi = new TreeViewItem { Header = RowFor(w, true), Tag = w };
                foreach (var c in w.Children)
                {
                    var ci = new TreeViewItem { Header = RowFor(c, false), Tag = c };
                    wi.Items.Add(ci);
                    if (select is not null && c.Tag == select) { toSelect = ci; wi.IsExpanded = true; }
                }
                if (select is not null && w.Tag == select) toSelect = wi;
                tree.Items.Add(wi);
            }
            if (toSelect is not null) tree.SelectedItem = toSelect;
        }
        void SelectFile(string? file)
        {
            foreach (var it in files.Items.OfType<ListBoxItem>())
                if (it.Tag as string == file) { files.SelectedItem = it; return; }
        }
        void Load(TagDef? t)
        {
            current = t;
            bool on = t is not null;
            foreach (var c in new Control[] { addr, name, desc, type, writable, role, source }) c.IsEnabled = on;
            if (t is null) { addr.Text = name.Text = desc.Text = source.Text = ""; writable.IsChecked = false; locked.Text = "Pick a word or a bit to edit it."; return; }
            addr.Text = t.Address; name.Text = t.Name; desc.Text = t.Description ?? "";
            type.SelectedItem = t.Type; if (type.SelectedItem is null) type.SelectedIndex = -1;
            writable.IsChecked = t.Writable; DesignerUi.SetRole(role, t.MinRole); source.Text = t.Source;
            bool nw = HardWriteGuard.IsNeverWrite(p.Station, t.Address);
            writable.IsEnabled = !nw;
            locked.Text = nw ? $"{t.Address} is on this project's never-write list (Write whitelist page), so it stays read only. Remove it there to make it writable." : "";
        }
        void Save()
        {
            if (current is not TagDef t) return;
            bool wasWritable = t.Writable;
            t.Address = (addr.Text ?? t.Address).Trim();
            t.Name = name.Text ?? t.Name;
            t.Description = string.IsNullOrWhiteSpace(desc.Text) ? null : desc.Text;
            t.Type = type.SelectedItem as string ?? t.Type;
            t.Writable = writable.IsChecked == true;
            t.MinRole = DesignerUi.SelectedLevel(role) ?? t.MinRole;
            t.Source = string.IsNullOrWhiteSpace(source.Text) ? "HMI Designer" : source.Text;
            if (t.Writable && HardWriteGuard.IsNeverWrite(p.Station, t.Address)) t.Writable = false;
            var note = HardWriteGuard.NormalizeWritable(t, wasWritable);
            if (note is null && t.Writable)
            {
                try
                {
                    var sa = SlcAddress.Parse(t.Address);
                    if (!p.Station.WritableFiles.Contains(sa.Letter.ToString()) && !PlcLinkOptions.IsPresetWriteException(sa, p.Station))
                        note = $"{t.Address} is marked Writable, but file type {sa.Letter} is not checked under Allowed writable file types (Write whitelist page), so writes are still refused.";
                }
                catch { }
            }
            dirty(); Refresh(t);
            Load(t);
            if (note is not null) locked.Text = note;
        }
        void Refresh(TagDef? select)
        {
            FillFiles();
            string? file = openFile;
            if (select is not null) { try { file = TagTree.FileKey(SlcAddress.Parse(select.Address)); } catch { } }
            if (file is null || model.All(f => f.File != file)) file = model.FirstOrDefault()?.File;
            SelectFile(file);
            FillWords(file, select);
        }
        files.SelectionChanged += (_, _) =>
        {
            if (files.SelectedItem is ListBoxItem { Tag: string f } && f != openFile) { FillWords(f); Load(null); }
        };
        tree.SelectionChanged += (_, _) =>
        {
            if (tree.SelectedItem is not TreeViewItem { Tag: TagTree.Node n } ti) return;
            if (n.Children.Count > 0) ti.IsExpanded = true;   // Level 3 opens under the word
            Load(n.Tag);
            if (n.Tag is null) locked.Text = $"{n.Key} has no tags.json row of its own; pick one of its bits.";
        };
        Refresh(null);
        Load(null);
        var add = DesignerUi.Btn("Add tag", (_, _) =>
        {
            // the first N7 word no row uses yet (two rows on one address would break Validate)
            var used = p.Tags.Select(x => x.Address.Trim().ToUpperInvariant()).ToHashSet();
            int w = 0; while (used.Contains($"N7:{w}")) w++;
            var t = new TagDef { Address = $"N7:{w}", Name = "NEW", Type = "INT16", Source = "HMI Designer", MinRole = WidgetSecurity.NewItemMinRole };
            p.Tags.Add(t); dirty(); Refresh(t); Load(t);
        });
        var del = DesignerUi.Btn("Delete", (_, _) =>
        {
            if (current is not TagDef t) return;
            p.Tags.Remove(t); dirty(); Refresh(null); Load(null);
        });
        var apply = DesignerUi.Btn("Apply", (_, _) => Save());
        var head = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(250 + 8, 0, 0, 2) };
        head.Children.Add(Cell("Address", 130 + 22, DesignerUi.Muted)); head.Children.Add(Cell("Description", 380, DesignerUi.Muted)); head.Children.Add(Cell("Access", 220, DesignerUi.Muted));
        var browser = new Grid { ColumnDefinitions = new ColumnDefinitions("250,8,*"), RowDefinitions = new RowDefinitions("Auto,Auto,*") };
        var l1 = DesignerUi.Hint("Level 1: data files (words, tags)");
        Grid.SetRow(l1, 0); browser.Children.Add(l1);
        Grid.SetRow(level2Head, 0); Grid.SetColumn(level2Head, 2); browser.Children.Add(level2Head);
        Grid.SetRow(head, 1); Grid.SetColumnSpan(head, 3); browser.Children.Add(head);
        Grid.SetRow(files, 2); browser.Children.Add(files);
        var treeHost = new Border { BorderBrush = DesignerUi.Outline, BorderThickness = new Thickness(1), Child = tree };
        Grid.SetRow(treeHost, 2); Grid.SetColumn(treeHost, 2); browser.Children.Add(treeHost);
        return Form("Tags", browser, GridFields(
            ("Address", addr), ("Name", name), ("Description", desc), ("Type", type),
            ("Writable", writable), ("Min role", role), ("Source", source)), locked, add, del, apply);
    }

    static Grid AlarmHeader()
    {
        var g = new Grid { ColumnDefinitions = new ColumnDefinitions("160,90,70,*,140"), Margin = new Thickness(4, 0, 16, 0) };
        void H(int col, string text)
        {
            var t = new TextBlock { Text = text, FontWeight = FontWeight.SemiBold, FontSize = 12 };
            Grid.SetColumn(t, col);
            g.Children.Add(t);
        }
        H(0, "Trigger"); H(1, "Condition"); H(2, "Priority"); H(3, "Message"); H(4, "Id / Source");
        return g;
    }

    static Control AlarmRow(AlarmDef a)
    {
        var g = new Grid { ColumnDefinitions = new ColumnDefinitions("160,90,70,*,140") };
        void C(int col, string text)
        {
            var t = new TextBlock { Text = text, TextTrimming = Avalonia.Media.TextTrimming.CharacterEllipsis, FontSize = 12 };
            Grid.SetColumn(t, col);
            g.Children.Add(t);
        }
        C(0, a.Trigger); C(1, a.Condition); C(2, a.Priority.ToString()); C(3, a.Message); C(4, a.Id + "  " + a.Source);
        return g;
    }

    public static Control Alarms(Window owner, EditableProject p, Action dirty)
    {
        var list = new ListBox { MinHeight = 220 };
        var id = new TextBox(); var trigger = new TextBox();
        var cond = new ComboBox { ItemsSource = new[] { "nonzero", "true", "false" }, SelectedIndex = 0 };
        var pri = new NumericUpDown { Minimum = 1, Maximum = 4, Value = 2, Increment = 1, FormatString = "0", Width = 80 };
        var msg = new TextBox { AcceptsReturn = true, Height = 64, TextWrapping = Avalonia.Media.TextWrapping.Wrap };
        var source = new TextBox();
        void Fill()
        {
            var sel = list.SelectedItem is ListBoxItem { Tag: AlarmDef cur } ? cur : null;
            list.Items.Clear();
            foreach (var a in p.Alarms)
                list.Items.Add(new ListBoxItem { Content = AlarmRow(a), Tag = a });
            if (sel is not null)
                foreach (var it in list.Items.OfType<ListBoxItem>()) if (it.Tag == sel) list.SelectedItem = it;
        }
        void Load()
        {
            if (list.SelectedItem is not ListBoxItem { Tag: AlarmDef a }) return;
            id.Text = a.Id; trigger.Text = a.Trigger; cond.SelectedItem = a.Condition; pri.Value = a.Priority; msg.Text = a.Message; source.Text = a.Source;
        }
        void Save()
        {
            if (list.SelectedItem is not ListBoxItem { Tag: AlarmDef a }) return;
            a.Id = (id.Text ?? a.Id).Trim();
            var tt = (trigger.Text ?? a.Trigger).Trim();
            var bk = Binding.Analyze(tt, BindingUi.PlcRef(p));
            if (bk.Kind == BindingKind.Invalid) { _ = DesignerUi.Alert(owner, "Alarm trigger", bk.Error ?? "invalid"); return; }
            a.Trigger = bk.Kind == BindingKind.Plc && bk.Single is { Extended: null } br && br.RefName.Equals(BindingUi.PlcRef(p), StringComparison.OrdinalIgnoreCase) ? br.Path : tt;
            a.Condition = cond.SelectedItem as string ?? a.Condition;
            a.Priority = (int)(pri.Value ?? 2);
            a.Message = msg.Text ?? "";
            a.Source = string.IsNullOrWhiteSpace(source.Text) ? "HMI Designer" : source.Text;
            dirty(); Fill();
            foreach (var it in list.Items.OfType<ListBoxItem>()) if (it.Tag == a) list.SelectedItem = it;
        }
        var pick = DesignerUi.Btn("Binding...", async (_, _) =>
        {
            var a = await BindingUi.Edit(owner, p, null, null, "Alarm trigger", PropType.Bool, trigger.Text ?? "");
            if (a is not null && a.Length > 0) { trigger.Text = a; Save(); }
        }, 100);
        var trigRow = new DockPanel(); DockPanel.SetDock(pick, Dock.Right); trigRow.Children.Add(pick); trigRow.Children.Add(trigger);
        list.SelectionChanged += (_, _) => Load();
        Fill();
        if (list.Items.Count > 0) list.SelectedIndex = 0;
        var add = DesignerUi.Btn("Add alarm", (_, _) => { var a = new AlarmDef { Id = "NEW", Trigger = p.Tags.FirstOrDefault(t => t.Type == "INT16")?.Address ?? p.Tags.FirstOrDefault()?.Address ?? "N7:0", Condition = "nonzero", Priority = 2, Message = "", Source = "HMI Designer" }; p.Alarms.Add(a); dirty(); Fill(); foreach (var it in list.Items.OfType<ListBoxItem>()) if (it.Tag == a) list.SelectedItem = it; });
        var del = DesignerUi.Btn("Delete", (_, _) => { if (list.SelectedItem is ListBoxItem { Tag: AlarmDef a }) { p.Alarms.Remove(a); dirty(); Fill(); } });
        var apply = DesignerUi.Btn("Apply", (_, _) => Save());
        var table = new DockPanel();
        var hdr = AlarmHeader();
        DockPanel.SetDock(hdr, Dock.Top);
        table.Children.Add(hdr);
        table.Children.Add(list);
        return Form("Alarms", table, GridFields(("Id", id), ("Trigger", trigRow), ("Condition", cond), ("Priority", pri), ("Message", msg), ("Source", source)), DesignerUi.Hint("Click a row to edit it below."), add, del, apply);
    }

    public static Control States(EditableProject p, Action dirty)
    {
        var hint = DesignerUi.Hint("State text tables are keyed by a word address (for example N7:11). Values are the texts shown for each code.");
        var editor = new TextBox { AcceptsReturn = true, TextWrapping = Avalonia.Media.TextWrapping.Wrap, FontFamily = "monospace", Height = 480 };
        try { editor.Text = p.States is null ? "{}" : p.States.ToJsonString(new System.Text.Json.JsonSerializerOptions { WriteIndented = true }); }
        catch { editor.Text = "{}"; }
        var apply = DesignerUi.Btn("Apply JSON", (_, _) =>
        {
            try { p.States = string.IsNullOrWhiteSpace(editor.Text) ? new JsonObject() : JsonNode.Parse(editor.Text); dirty(); }
            catch (Exception ex) { editor.Text = (editor.Text ?? "") + "\n\n// error: " + ex.Message; }
        });
        return new ScrollViewer
        {
            Content = new StackPanel { Margin = new Thickness(12), Spacing = 8, Children = { DesignerUi.Label("State text"), hint, editor, apply } }
        };
    }

    public static Control Users(Window owner, EditableProject p, Action dirty)
    {
        var list = new ListBox { MinHeight = 200 };
        var name = new TextBox();
        var level = new NumericUpDown { Minimum = 0, Maximum = 3, Value = 1, Increment = 1, FormatString = "0", Width = 80 };
        var pin = new TextBox { PasswordChar = '•', PlaceholderText = "Set a new PIN (leave blank to keep)" };
        var example = new CheckBox { Content = "Example user" };
        void Fill()
        {
            list.Items.Clear();
            foreach (var u in p.Users)
                list.Items.Add(new ListBoxItem { Content = u.Name + "  (level " + u.Level + (u.Example ? ", example" : "") + ")", Tag = u });
        }
        void Load()
        {
            if (list.SelectedItem is not ListBoxItem { Tag: UserDef u }) return;
            name.Text = u.Name; level.Value = u.Level; pin.Text = ""; example.IsChecked = u.Example;
        }
        void Save()
        {
            if (list.SelectedItem is not ListBoxItem { Tag: UserDef u }) return;
            u.Name = (name.Text ?? u.Name).Trim();
            u.Level = (int)(level.Value ?? 1);
            u.Example = example.IsChecked == true;
            if (!string.IsNullOrWhiteSpace(pin.Text))
                u.PinSha256 = SlcTagImport.HashPin(pin.Text);
            pin.Text = "";
            dirty(); Fill();
            foreach (var it in list.Items.OfType<ListBoxItem>()) if (it.Tag == u) list.SelectedItem = it;
        }
        list.SelectionChanged += (_, _) => Load();
        Fill();
        var add = DesignerUi.Btn("Add user", (_, _) => { p.Users.Add(new UserDef { Name = "user", Level = 1, PinSha256 = SlcTagImport.HashPin("0000") }); dirty(); Fill(); });
        var del = DesignerUi.Btn("Delete", (_, _) => { if (list.SelectedItem is ListBoxItem { Tag: UserDef u }) { p.Users.Remove(u); dirty(); Fill(); } });
        var apply = DesignerUi.Btn("Apply", (_, _) => Save());
        var note = DesignerUi.Hint("The PIN is stored as SHA-256. The editor never shows the current PIN. Leave the PIN box blank to keep the existing hash.");
        return Form("Users", list, GridFields(("Name", name), ("Level", level), ("New PIN", pin), ("Example", example)), note, add, del, apply);
    }

    public static Control HelpEditor(EditableProject p, Action dirty)
    {
        var list = new ListBox { MinHeight = 180 };
        var body = new TextBox { AcceptsReturn = true, TextWrapping = Avalonia.Media.TextWrapping.Wrap, Height = 320 };
        void Fill()
        {
            list.Items.Clear();
            var ids = p.Screens.Select(s => s.Def.Id).Where(s => !string.IsNullOrWhiteSpace(s)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            foreach (var k in p.Help.Keys.Concat(ids).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(x => x))
                list.Items.Add(new ListBoxItem { Content = k, Tag = k });
        }
        void Load()
        {
            if (list.SelectedItem is not ListBoxItem { Tag: string id }) return;
            body.Text = p.Help.TryGetValue(id, out var lines) ? string.Join("\n", lines) : "";
        }
        void Save()
        {
            if (list.SelectedItem is not ListBoxItem { Tag: string id }) return;
            p.Help[id] = (body.Text ?? "").Replace("\r\n", "\n").Split('\n').ToList();
            dirty();
        }
        list.SelectionChanged += (_, _) => Load();
        Fill();
        var apply = DesignerUi.Btn("Apply", (_, _) => Save());
        return new ScrollViewer
        {
            Content = new StackPanel { Margin = new Thickness(12), Spacing = 8, Children = { DesignerUi.Label("Help text (one paragraph per line)"), list, body, apply } }
        };
    }

    /// <summary>Write whitelist page. 0.4.15 no "Always-locked safety blocks" section; every read-only address is in the
    /// project's own never-write list, which the user edits here (a new project starts with an empty list).
    /// 0.4.15 F (Float) can be checked like B and N (default off).</summary>
    public static Control Whitelist(Window owner, EditableProject p, Action dirty)
    {
        var never = new ListBox { MinHeight = 140 };
        never.Name = "neverWriteList";
        string Describe(string a)
        {
            var row = p.Tags.FirstOrDefault(t => { try { return SlcAddress.Parse(t.Address).Canonical == a; } catch { return false; } });
            var d = row?.Description ?? row?.Name;
            return string.IsNullOrWhiteSpace(d) ? a : $"{a}    {d}";
        }
        void FillNever()
        {
            p.Station.NeverWrite = HardWriteGuard.NormalizeNeverWrite(p.Station.NeverWrite);
            never.Items.Clear();
            foreach (var a in p.Station.NeverWrite)
                never.Items.Add(new ListBoxItem { Content = Describe(a), Tag = a });
        }
        FillNever();
        var extra = new TextBox { PlaceholderText = "Add a project never-write address (for example N7:99)" };
        extra.Name = "neverWriteAdd";
        var add = DesignerUi.Btn("Add", (_, _) =>
        {
            try
            {
                var a = SlcAddress.Parse((extra.Text ?? "").Trim()).Canonical;
                p.Station.NeverWrite = HardWriteGuard.NormalizeNeverWrite(p.Station.NeverWrite.Append(a));
                // a never-write address cannot stay marked writable in tags.json
                foreach (var t in p.Tags.Where(t => t.Writable && HardWriteGuard.IsNeverWrite(p.Station, t.Address))) t.Writable = false;
                dirty(); FillNever(); extra.Text = "";
            }
            catch (Exception ex) { _ = DesignerUi.Alert(owner, "Address", ex.Message); }
        });
        var del = DesignerUi.Btn("Remove", async (_, _) =>
        {
            if (never.SelectedItem is not ListBoxItem { Tag: string a }) return;
            if (!await ConfirmRemoveNeverWrite(owner, a)) return;
            p.Station.NeverWrite = HardWriteGuard.NormalizeNeverWrite(p.Station.NeverWrite.Where(x => !x.Equals(a, StringComparison.OrdinalIgnoreCase)));
            dirty(); FillNever();
        });

        var allowed = new HashSet<string>(p.Station.WritableFiles ?? [], StringComparer.OrdinalIgnoreCase);
        var fileRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12 };
        void FileBox(string letter, string label)
        {
            var box = new CheckBox { Content = letter + "  " + label, IsChecked = allowed.Contains(letter) };
            box.Name = "writable" + letter;
            box.IsCheckedChanged += (_, _) =>
            {
                if (box.IsChecked == true) allowed.Add(letter); else allowed.Remove(letter);
                p.Station.WritableFiles = HardWriteGuard.AllowedWritableFiles(allowed);
                dirty();
            };
            fileRow.Children.Add(box);
        }
        FileBox("B", "Binary");
        FileBox("N", "Integer");
        FileBox("F", "Float");
        var presets = new HashSet<string>(PlcLinkOptions.EnabledPresetFiles(p.Station), StringComparer.OrdinalIgnoreCase);
        void PresetBox(string letter, string label)
        {
            var box = new CheckBox { Content = letter + " (" + label + ")", IsChecked = presets.Contains(letter) };
            box.IsCheckedChanged += (_, _) =>
            {
                if (box.IsChecked == true) presets.Add(letter); else presets.Remove(letter);
                p.Station.WritablePresets = PlcLinkOptions.NormalizeWritablePresets(presets, defaultIfNull: false);
                dirty();
            };
            fileRow.Children.Add(box);
        }
        PresetBox("T", "Timer .PRE only");
        PresetBox("C", "Counter .PRE only");

        var note = DesignerUi.Hint(WhitelistHeader);
        return new ScrollViewer
        {
            Content = new StackPanel
            {
                Margin = new Thickness(12), Spacing = 8,
                Children =
                {
                    DesignerUi.Label("Write whitelist"), note,
                    DesignerUi.Label("Project never-write list (read only addresses)"),
                    DesignerUi.Hint("Addresses listed here are never written by this project, whatever the tag settings say. The list belongs to this project; add or remove addresses as the machine needs."),
                    never,
                    extra, new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { add, del } },
                    DesignerUi.Label("Allowed writable file types"), fileRow,
                    DesignerUi.Hint("F (Float, for example F8:0) is off by default. Checked, an F tag that is Writable on the Tags page, with its Min role, can be written as a 32-bit float (MicroLogix 1100 / 1400 F file)."),
                    DesignerUi.Btn("Apply writable files", (_, _) => { p.Station.WritableFiles = HardWriteGuard.AllowedWritableFiles(allowed); dirty(); }, 180),
                    DesignerUi.Hint("Writable tags themselves are edited on the Tags page (Writable and Min role).")
                }
            }
        };
    }

    /// <summary>0.4.15 the Write whitelist page header (no built-in locked addresses any more).</summary>
    public const string WhitelistHeader = "The addresses this project must never write are in its own never-write list below, and you can edit it; the app locks in no addresses of its own. B, N and F (Float) file types can be checked as writable (F is off by default). T (Timer .PRE only) and C (Counter .PRE only) are checked by default so T4:3.PRE and C5:3.PRE may be written; uncheck one to refuse that file's presets. .ACC, every T/C status bit, and the I, O and S files are never written. Real PLC writes also need the address in allowedWriteIps in plc-access.json (none by default).";

    /// <summary>Test seam: answers the Remove confirmation without a window.</summary>
    public static Func<string, bool>? ConfirmRemoveOverride;

    static async Task<bool> ConfirmRemoveNeverWrite(Window owner, string a)
    {
        if (ConfirmRemoveOverride is { } o) return o(a);
        return await DesignerUi.Confirm(owner, "Remove from never-write list",
            $"Remove {a} from this project's never-write list? It stays read only until its tag is also marked Writable on the Tags page (and its file type is allowed).", "Remove");
    }

    public static Control Station(Window owner, EditableProject p, Action dirty)
    {
        var title = new TextBox { Text = p.Station.Title };
        var home = new TextBox { Text = p.Station.HomeScreen };
        var nav = new TextBox { Text = string.Join(", ", p.Station.NavBar) };
        var poll = new NumericUpDown { Minimum = 50, Maximum = 5000, Value = p.Station.PollMs, Increment = 50, FormatString = "0" };
        var ep = new TextBox { Text = p.Station.ActiveEndpoint };
        var endpoints = new StackPanel { Spacing = 8 };
        var deviceErr = new TextBlock { Foreground = DesignerUi.Danger, TextWrapping = TextWrapping.Wrap };
        void FillEndpoints()
        {
            endpoints.Children.Clear();
            EndpointFloor.Apply(p);
            foreach (var key in p.Station.Endpoints.Keys.OrderBy(k => k, StringComparer.OrdinalIgnoreCase).ToList())
            {
                var k = key;
                var e = p.Station.Endpoints[k];
                bool floored = p.ReadOnlyFloor.GetValueOrDefault(k) || EndpointFloor.IsProtectedHost(e.Host);
                bool plcLocked = k.Equals("plc", StringComparison.OrdinalIgnoreCase) || EndpointFloor.IsProtectedHost(e.Host);
                bool realPlc = e.AllowRealPlc && !EndpointFloor.IsLoopbackHost(e.Host) && !plcLocked;
                var hostBox = new TextBox { Text = e.Host, IsEnabled = !plcLocked };
                var portBox = new NumericUpDown { Minimum = 1, Maximum = 65535, Value = e.Port, Increment = 1, FormatString = "0", Width = 180, MinWidth = 180, IsEnabled = !plcLocked };
                var allow = new TextBlock
                {
                    Text = e.AllowRealPlc
                        ? "AllowRealPlc: on (Real PLC confirmed). Writes also need the address in allowedWriteIps in plc-access.json. Blocked addresses there stay refused."
                        : "AllowRealPlc: off. A non-loopback address requires an explicit Real PLC confirmation.",
                    Foreground = DesignerUi.Muted, FontSize = 12, TextWrapping = TextWrapping.Wrap
                };
                var ro = new CheckBox
                {
                    Content = floored || e.ReadOnly ? "readOnly (locked on, unless you opt in to allow writes)" : "readOnly (may be turned on, not off)",
                    IsChecked = e.ReadOnly || floored,
                    IsEnabled = !(floored || e.ReadOnly)
                };
                ro.IsCheckedChanged += (_, _) =>
                {
                    if (ro.IsChecked != true) { ro.IsChecked = true; return; }
                    var cur = p.Station.Endpoints[k];
                    p.Station.Endpoints[k] = EndpointFloor.Lock(k, cur with { ReadOnly = true }, p.ReadOnlyFloor);
                    dirty();
                    FillEndpoints();
                };
                var applyDev = DesignerUi.Btn("Apply device", async (_, _) =>
                {
                    deviceErr.Text = "";
                    var host = (hostBox.Text ?? "").Trim();
                    int port = (int)(portBox.Value ?? e.Port);
                    if (DeviceEndpoints.ValidateHostPort(host, port) is string why)
                    {
                        deviceErr.Text = why;
                        return;
                    }
                    bool confirm = false;
                    if (!EndpointFloor.IsLoopbackHost(host))
                    {
                        confirm = await DesignerUi.Confirm(owner, "Real PLC", DeviceEndpoints.RealPlcConfirmText, "Confirm Real PLC");
                        if (!confirm) return;
                    }
                    if (DeviceEndpoints.TrySetHostPort(p.Station, k, host, port, confirm, p.ReadOnlyFloor) is string err)
                    {
                        deviceErr.Text = err;
                        return;
                    }
                    EndpointFloor.Apply(p);
                    dirty();
                    FillEndpoints();
                }, 140);
                if (plcLocked) applyDev.IsEnabled = false;
                var allowWrites = DesignerUi.Btn("Allow writes to this real PLC...", async (_, _) =>
                {
                    deviceErr.Text = "";
                    if (!await DesignerUi.Confirm(owner, "Allow writes", DeviceEndpoints.AllowWritesConfirmText, "Allow writes"))
                        return;
                    if (DeviceEndpoints.TryAllowWrites(p.Station, k, confirmed: true, p.ReadOnlyFloor) is string err)
                    {
                        deviceErr.Text = err;
                        return;
                    }
                    dirty();
                    FillEndpoints();
                }, 260);
                allowWrites.IsEnabled = realPlc && e.ReadOnly;
                var hint = plcLocked
                    ? "Blocked placeholder (hmiBlockedRealPlcHosts in plc-access.json). It is never contacted. To talk to a real PLC, edit the emulator device to the PLC's address and port 44818."
                    : realPlc && e.ReadOnly
                        ? "WARNING: this is a real PLC link and it is ReadOnly. The HMI will not write until you opt in to allow writes. WritePolicy and the hard write guard still apply after that. This editor does not connect when you Apply."
                        : realPlc
                            ? "WARNING: this is a real PLC link and writes are enabled. Writes still go through WritePolicy and the hard write guard."
                            : "For the Studio 500 station emulator use 127.0.0.1 and port 44838. For a real PLC, change this device to its address and port 44818, then Apply device and confirm Real PLC.";
                var children = new List<Control>
                {
                    new TextBlock { Text = k + "  -  " + e.Name, FontWeight = FontWeight.SemiBold },
                    DesignerUi.Label("Host"), hostBox,
                    DesignerUi.Label("Port"), portBox,
                    allow, ro,
                    DesignerUi.Hint(hint),
                    applyDev
                };
                if (allowWrites.IsEnabled) children.Add(allowWrites);
                endpoints.Children.Add(new Border
                {
                    BorderBrush = DesignerUi.Outline, BorderThickness = new Thickness(1), Padding = new Thickness(8),
                    Child = new StackPanel { Spacing = 2, Children = { } }
                });
                var panel = (StackPanel)((Border)endpoints.Children[^1]).Child!;
                foreach (var c in children) panel.Children.Add(c);
            }
        }
        FillEndpoints();
        var apply = DesignerUi.Btn("Apply", (_, _) =>
        {
            deviceErr.Text = "";
            p.Station.Title = title.Text ?? p.Station.Title;
            p.Manifest.Title = p.Station.Title;
            p.Station.HomeScreen = home.Text ?? p.Station.HomeScreen;
            p.Station.NavBar = (nav.Text ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();
            p.Station.PollMs = (int)(poll.Value ?? 250);
            var key = (ep.Text ?? p.Station.ActiveEndpoint).Trim();
            if (!p.Station.Endpoints.ContainsKey(key))
            {
                deviceErr.Text = "Unknown device key '" + key + "'. Use emulator, sim, or a key listed below.";
                return;
            }
            p.Station.ActiveEndpoint = key;
            EndpointFloor.Apply(p);
            dirty();
            FillEndpoints();
        });
        return new ScrollViewer
        {
            Content = new StackPanel
            {
                Margin = new Thickness(12), Spacing = 6,
                Children =
                {
                    DesignerUi.Label("Station"),
                    DesignerUi.Hint("Nav bar is an 8-slot list of screen ids, matching the locked chrome. 8 buttons fit at any screen size."),
                    PlcLinkEditor.Section(owner, p, dirty),
                    ScreenSizeEditor.Section(owner, p, dirty),
                    DesignerUi.Label("Title"), title,
                    DesignerUi.Label("Home screen"), home,
                    DesignerUi.Label("Nav bar (comma-separated screen ids)"), nav,
                    DesignerUi.Label("Poll (ms)"), poll,
                    DesignerUi.Label("System Parameter Settings > Device"),
                    DesignerUi.Hint("EBPro: Home > System Parameters > Device. Edit the comm link here after the project is created. Shipped projects stay on 127.0.0.1:44838. To switch to a real PLC, change Host and Port to its address (for example 192.0.2.10) and 44818, click Apply device, and confirm Real PLC. The link defaults to ReadOnly. A separate opt-in allows writes, still under WritePolicy and the hard write guard, and only for addresses in allowedWriteIps in plc-access.json (none by default). Addresses blocked there are always refused."),
                    DesignerUi.Label("Active endpoint key"), ep,
                    endpoints,
                    deviceErr,
                    apply
                }
            }
        };
    }


    public static Control Images(Window owner, EditableProject p, Action dirty, Action rebuildTree, string? openFolder = null)
    {
        var view0 = ImageLibrary.AssetsList(p.SourceFolder, openFolder);
        var builtin = view0.Builtin;
        var folderFilter = builtin || ImageLibrary.IsProjectImagesRoot(openFolder) ? null
            : openFolder is not null && openFolder.StartsWith(ImageLibrary.ProjectPrefix, StringComparison.OrdinalIgnoreCase)
                ? openFolder[ImageLibrary.ProjectPrefix.Length..]
                : openFolder;
        var list = new ListBox { MinHeight = 240 };
        var note = DesignerUi.Hint(builtin
            ? "Built-in symbols ship with the View module. They are read-only. Use Import Image to copy a file into this project's images folder (not Built-in)."
            : "Import PNG, JPG, WebP or BMP into this project (6 megapixel limit, not into Built-in). Custom folders are a Studio 500 View extension. Delete is allowed only when a folder is empty.");
        var empty = new TextBlock
        {
            Text = ImageLibrary.EmptyProjectImagesMessage,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 8, 0, 8),
            IsVisible = false
        };
        void Fill()
        {
            var view = ImageLibrary.AssetsList(p.SourceFolder, openFolder);
            list.Items.Clear();
            if (view.Builtin)
            {
                foreach (var (cat, name, path) in BuiltinSymbols.List())
                    list.Items.Add(new ListBoxItem { Content = "Built-in / " + cat + " / " + Path.GetFileName(name), Tag = name });
            }
            else
            {
                foreach (var n in view.Items)
                    list.Items.Add(new ListBoxItem { Content = n, Tag = n });
            }
            empty.IsVisible = view.ShowEmptyMessage;
        }
        Fill();

        void Rewrite(string from, string to)
        {
            ImageLibrary.RewriteNames(p.Screens.SelectMany(s => s.Def.Objects), p.Sequences, from, to);
            dirty();
        }

        var import = DesignerUi.Btn("Import Image...", async (_, _) =>
        {
            if (builtin)
            {
                await DesignerUi.Alert(owner, "Built-in", "You cannot import into the built-in library. Create a custom folder first.");
                return;
            }
            var files = await owner.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "Import Image",
                AllowMultiple = true,
                FileTypeFilter = [new FilePickerFileType("Images") { Patterns = ["*.png", "*.jpg", "*.jpeg", "*.webp", "*.bmp"] }]
            });
            foreach (var f in files)
            {
                try
                {
                    var path = f.Path.LocalPath;
                    ImageLibrary.Import(p.SourceFolder, folderFilter, path);
                }
                catch (Exception ex) { await DesignerUi.Alert(owner, "Import Image", ex.Message); }
            }
            dirty();
            Fill();
        }, 140);
        var newFolder = DesignerUi.Btn("New Folder", async (_, _) =>
        {
            if (builtin)
            {
                await DesignerUi.Alert(owner, "Built-in", "You cannot add folders under Built-in.");
                return;
            }
            var name = await DesignerUi.Prompt(owner, "New Folder", "Folder name (leave blank for Folder_001):", "");
            if (name is null) return;
            try
            {
                ImageLibrary.NewFolder(p.SourceFolder, string.IsNullOrWhiteSpace(name) ? null : name);
                dirty();
                rebuildTree();
                Fill();
            }
            catch (Exception ex) { await DesignerUi.Alert(owner, "New Folder", ex.Message); }
        }, 120);
        var rename = DesignerUi.Btn("Rename", async (_, _) =>
        {
            if (list.SelectedItem is ListBoxItem { Tag: string img } && ImageLibrary.IsProjectImage(img))
            {
                var next = await DesignerUi.Prompt(owner, "Rename", "New file name:", Path.GetFileName(img));
                if (string.IsNullOrWhiteSpace(next)) return;
                try
                {
                    ImageLibrary.RenameImage(p.SourceFolder, img, next, p.Screens.SelectMany(s => s.Def.Objects), p.Sequences);
                    dirty();
                    Fill();
                }
                catch (Exception ex) { await DesignerUi.Alert(owner, "Rename", ex.Message); }
                return;
            }
            if (builtin)
            {
                await DesignerUi.Alert(owner, "Built-in", "The Designer catalog cannot be renamed.");
                return;
            }
            if (string.IsNullOrWhiteSpace(folderFilter))
            {
                await DesignerUi.Alert(owner, "Rename", "Select a project image, or a custom folder in Project Explorer.");
                return;
            }
            var name = await DesignerUi.Prompt(owner, "Rename", "New folder name:", folderFilter);
            if (string.IsNullOrWhiteSpace(name)) return;
            try
            {
                ImageLibrary.RenameFolder(p.SourceFolder, folderFilter, name, Rewrite);
                dirty();
                rebuildTree();
                Fill();
            }
            catch (Exception ex) { await DesignerUi.Alert(owner, "Rename", ex.Message); }
        }, 100);
        var del = DesignerUi.Btn("Delete", async (_, _) =>
        {
            if (list.SelectedItem is ListBoxItem { Tag: string img } && ImageLibrary.IsProjectImage(img))
            {
                var uses = ImageLibrary.UsesOf(img, p.ImageRefs());
                if (uses.Count > 0)
                {
                    await DesignerUi.Alert(owner, "Delete", ImageLibrary.DeleteInUseMessage(img, uses));
                    return;
                }
                if (!await DesignerUi.Confirm(owner, "Delete", "Delete " + img + " from the project library?", "Delete")) return;
                try
                {
                    ImageLibrary.DeleteImage(p.SourceFolder, img, p.ImageRefs());
                    dirty();
                    Fill();
                }
                catch (Exception ex) { await DesignerUi.Alert(owner, "Delete", ex.Message); }
                return;
            }
            if (builtin)
            {
                await DesignerUi.Alert(owner, "Built-in", "The Designer catalog cannot be deleted.");
                return;
            }
            if (string.IsNullOrWhiteSpace(folderFilter))
            {
                await DesignerUi.Alert(owner, "Delete", "Select a project image, or an empty custom folder in Project Explorer.");
                return;
            }
            if (!await DesignerUi.Confirm(owner, "Delete", "Delete the empty folder " + folderFilter + "?", "Delete")) return;
            try
            {
                ImageLibrary.DeleteEmptyFolder(p.SourceFolder, folderFilter);
                dirty();
                rebuildTree();
            }
            catch (Exception ex) { await DesignerUi.Alert(owner, "Delete", ex.Message); }
        }, 100);
        var move = DesignerUi.Btn("Move", async (_, _) =>
        {
            if (list.SelectedItem is not ListBoxItem { Tag: string name } || !ImageLibrary.IsProjectImage(name))
            {
                await DesignerUi.Alert(owner, "Move", "Select a project image (not a built-in symbol).");
                return;
            }
            var dest = await DesignerUi.Prompt(owner, "Move", "Destination folder (blank for the Images root):", folderFilter ?? "");
            if (dest is null) return;
            try
            {
                ImageLibrary.Move(p.SourceFolder, name, string.IsNullOrWhiteSpace(dest) ? null : dest, Rewrite);
                dirty();
                rebuildTree();
                Fill();
            }
            catch (Exception ex) { await DesignerUi.Alert(owner, "Move", ex.Message); }
        }, 90);

        import.IsEnabled = newFolder.IsEnabled = rename.IsEnabled = del.IsEnabled = move.IsEnabled = !builtin;
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { import, newFolder, rename, del, move } };
        var heading = DesignerUi.Label(view0.Heading);
        var panel = new DockPanel { Margin = new Thickness(12), LastChildFill = true };
        var bottom = new StackPanel { Spacing = 8, Margin = new Thickness(0, 8, 0, 0), Children = { empty, note, buttons } };
        DockPanel.SetDock(heading, Dock.Top);
        DockPanel.SetDock(bottom, Dock.Bottom);
        panel.Children.Add(heading);
        panel.Children.Add(bottom);
        panel.Children.Add(list);
        return panel;
    }

    static Control Form(string title, Control list, Control fields, Control note, Button add, Button del, Button apply)
    {
        // Fields and buttons stay visible at the bottom of the center pane. The list
        // fills the remaining height and scrolls, so the Errors pane below is never covered.
        list.MinHeight = 0;
        list.HorizontalAlignment = HorizontalAlignment.Stretch;
        list.VerticalAlignment = VerticalAlignment.Stretch;
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { add, del, apply } };
        var bottom = new StackPanel { Spacing = 8, Margin = new Thickness(0, 8, 0, 0), Children = { note, fields, buttons } };
        var panel = new DockPanel { Margin = new Thickness(12), LastChildFill = true };
        var heading = DesignerUi.Label(title);
        DockPanel.SetDock(heading, Dock.Top);
        DockPanel.SetDock(bottom, Dock.Bottom);
        panel.Children.Add(heading);
        panel.Children.Add(bottom);
        panel.Children.Add(list);
        return panel;
    }

    static Control GridFields(params (string Label, Control C)[] rows)
    {
        var g = new Grid { ColumnDefinitions = new ColumnDefinitions("180,*") };
        for (int i = 0; i < rows.Length; i++) g.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
        for (int i = 0; i < rows.Length; i++)
        {
            var lab = new TextBlock { Text = rows[i].Label, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 4, 8, 4) };
            Grid.SetRow(lab, i); Grid.SetRow(rows[i].C, i); Grid.SetColumn(rows[i].C, 1);
            rows[i].C.Margin = new Thickness(0, 4);
            g.Children.Add(lab); g.Children.Add(rows[i].C);
        }
        return g;
    }
}
