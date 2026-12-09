using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using System.Globalization;
using System.Text.Json.Nodes;
using Studio500.View.Comms;
using AvDock = Avalonia.Controls.Dock;

namespace Studio500.View.Editor;

/// <summary>Phase 2: the Tag Database editor page (parity doc 4.4). Folders, a tag grid, and a form. PLC tags take their address
/// from the Address Browser; HMI tags have an initial value and an optional Retentive flag. Rename updates every reference;
/// an address change reaches every screen at once (bindings hold the name). Every change is one Undo step.</summary>
sealed class TagDatabasePage : DockPanel
{
    readonly Window _owner;
    readonly EditableProject _p;
    readonly UndoStack _undo;
    readonly Action _dirty;
    readonly ListBox _folders = new() { Width = 160 };
    readonly ListBox _list = new();
    readonly TextBox _filter = new() { PlaceholderText = "Filter by name, address or description" };
    readonly StackPanel _form = new() { Spacing = 2, Margin = new Thickness(8) };
    readonly TextBlock _status = new() { TextWrapping = TextWrapping.Wrap, Foreground = DesignerUi.Muted, FontSize = 12, Margin = new Thickness(0, 4) };
    string? _folder;   // null = all, "" = no folder
    public TagDbTag? Selected { get; private set; }
    public string LastMessage => _status.Text ?? "";

    static readonly string NoFolder = "(no folder)";

    public TagDatabasePage(Window owner, EditableProject p, UndoStack undo, Action dirty)
    {
        _owner = owner; _p = p; _undo = undo; _dirty = dirty;
        Margin = new Thickness(8);
        var bar = new WrapPanel { Margin = new Thickness(0, 0, 0, 6) };
        void B(string t, Func<Task> a, string tip) { var b = DesignerUi.Btn(t, async (_, _) => await a(), 60); b.Margin = new Thickness(0, 0, 6, 4); ToolTip.SetTip(b, tip); bar.Children.Add(b); }
        B("New PLC tag...", NewPlcTag, "Pick a PLC address in the Address Browser, then name the tag");
        B("New HMI tag", () => { NewHmiTag(); return Task.CompletedTask; }, "A tag held by the HMI only (no PLC address). It never writes the PLC");
        B("Duplicate", () => { DuplicateSelected(); return Task.CompletedTask; }, "Copy the selected tag under a new name (no references move)");
        B("Delete", Delete, "Delete the selected tag. A PLC tag still in use can hand its references back to the direct address first");
        B("Find references", FindRefs, "List every binding that uses the selected tag");
        B("Import CSV...", ImportCsv, "Add or update tags from a CSV file (preview first)");
        B("Export CSV...", ExportCsv, "Write the Tag Database to a CSV file");
        B("Create from tags.json...", CreateFromTagsJson, "Create a tag for every PLC address in tags.json. Screens are not changed");
        B("Reset retentive values...", ResetRetentive, "Delete this PC's saved retentive HMI tag values for this station");
        SetDock(bar, AvDock.Top); Children.Add(bar);
        SetDock(_status, AvDock.Bottom); Children.Add(_status);

        var left = new DockPanel { Margin = new Thickness(0, 0, 8, 0) };
        var fbar = new WrapPanel();
        void FB(string t, Func<Task> a) { var b = DesignerUi.Btn(t, async (_, _) => await a(), 56); b.Margin = new Thickness(0, 4, 4, 0); b.FontSize = 11; fbar.Children.Add(b); }
        FB("New", NewFolder); FB("Rename", RenameFolder); FB("Delete", DeleteFolder);
        var ft = DesignerUi.Label("Folders"); SetDock(ft, AvDock.Top); left.Children.Add(ft);
        SetDock(fbar, AvDock.Bottom); left.Children.Add(fbar);
        left.Children.Add(_folders);
        SetDock(left, AvDock.Left); Children.Add(left);

        var right = new ScrollViewer { Width = 320, Content = _form, Background = DesignerUi.Panel };
        SetDock(right, AvDock.Right); Children.Add(right);

        // Grid: fixed columns plus Description; scrolls sideways when the page is narrow (header and rows together).
        var mid = new DockPanel { ClipToBounds = true };
        SetDock(_filter, AvDock.Top); mid.Children.Add(_filter);
        var gridPanel = new DockPanel { MinWidth = 760 };
        var head = Row("Name", "PLC address", "Type", "Access", "Role", "Initial", "Uses", "Description", true);
        SetDock(head, AvDock.Top); gridPanel.Children.Add(head);
        gridPanel.Children.Add(_list);
        mid.Children.Add(new ScrollViewer { Content = gridPanel, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto, VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled });
        Children.Add(mid);

        _folders.SelectionChanged += (_, _) => { _folder = (_folders.SelectedItem as ListBoxItem)?.Tag as string; FillList(); };
        _list.SelectionChanged += (_, _) => { Selected = (_list.SelectedItem as ListBoxItem)?.Tag as TagDbTag; ShowForm(); };
        _filter.TextChanged += (_, _) => FillList();
        Refresh();
    }

    static Grid Row(string a, string b, string c, string d, string e, string f, string g, string h, bool header = false)
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("170,90,52,58,36,64,40,*") };
        string[] v = [a, b, c, d, e, f, g, h];
        for (int i = 0; i < v.Length; i++)
        {
            var t = new TextBlock { Text = v[i], FontSize = 12, FontWeight = header ? FontWeight.SemiBold : FontWeight.Normal, Foreground = DesignerUi.Text, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(2, 1) };
            Grid.SetColumn(t, i); grid.Children.Add(t);
        }
        if (header) grid.Margin = new Thickness(4, 6, 4, 2);
        return grid;
    }

    TagDatabase Db => _p.TagDb ?? new TagDatabase();

    public void Refresh()
    {
        var keep = _folder;
        _folders.Items.Clear();
        _folders.Items.Add(new ListBoxItem { Content = $"All tags ({Db.Tags.Count})", Tag = null });
        foreach (var f in Db.Folders.Concat(Db.Tags.Select(t => t.Folder).OfType<string>()).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(x => x, StringComparer.OrdinalIgnoreCase))
            _folders.Items.Add(new ListBoxItem { Content = $"{f} ({Db.Tags.Count(t => string.Equals(t.Folder, f, StringComparison.OrdinalIgnoreCase))})", Tag = f });
        if (Db.Tags.Any(t => string.IsNullOrEmpty(t.Folder))) _folders.Items.Add(new ListBoxItem { Content = $"{NoFolder} ({Db.Tags.Count(t => string.IsNullOrEmpty(t.Folder))})", Tag = "" });
        _folders.SelectedItem = _folders.Items.OfType<ListBoxItem>().FirstOrDefault(i => Equals(i.Tag, keep)) ?? _folders.Items[0];
        FillList();
    }

    void FillList()
    {
        var sel = Selected;
        _list.Items.Clear();
        var q = (_filter.Text ?? "").Trim();
        foreach (var t in Db.Tags.OrderBy(t => t.Folder ?? "", StringComparer.OrdinalIgnoreCase).ThenBy(t => t.Name, StringComparer.OrdinalIgnoreCase))
        {
            if (_folder is not null && !string.Equals(t.Folder ?? "", _folder, StringComparison.OrdinalIgnoreCase)) continue;
            var line = t.Name + " " + t.PlcAddress + " " + t.Description;
            if (q.Length > 0 && !line.Contains(q, StringComparison.OrdinalIgnoreCase)) continue;
            var init = t.IsPlc ? "" : Expr.Text(TagDatabase.InitialOf(t)) + (t.Retentive ? " (R)" : "");
            var row = Row(t.Name, t.IsPlc ? t.PlcAddress! : "HMI", t.DataType, t.IsReadWrite ? "R/W" : "Read", t.MinRole.ToString(), init,
                TagRefactor.CountTagUses(_p, t.Name).ToString(), t.Description ?? "");
            _list.Items.Add(new ListBoxItem { Content = row, Tag = t, Padding = new Thickness(2) });
        }
        if (_p.TagDb is null || _p.TagDb.Tags.Count == 0)
            _status.Text = $"No Tag Database yet. Create one from the {_p.Tags.Count} PLC addresses in tags.json, add tags one by one, or use Convert to tag on a screen. tags.json stays and still decides what may be written.";
        _list.SelectedItem = _list.Items.OfType<ListBoxItem>().FirstOrDefault(i => ReferenceEquals(i.Tag, sel) || (i.Tag is TagDbTag x && sel is not null && x.Name == sel.Name));
        if (_list.SelectedItem is null) { Selected = null; ShowForm(); }
    }

    public void Select(string name)
    {
        _folders.SelectedIndex = 0;
        _filter.Text = "";
        FillList();
        _list.SelectedItem = _list.Items.OfType<ListBoxItem>().FirstOrDefault(i => i.Tag is TagDbTag t && t.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Run a change as one Undo step (snapshot before and after).</summary>
    bool Step(string name, Func<string?> change)
    {
        var before = new ProjectSnapshot(_p);
        string? err;
        try { err = change(); }
        catch (Exception e) when (e is InvalidOperationException or FormatException or ArgumentException) { err = e.Message; }
        if (err is not null)
        {
            // Restore puts back cloned tags, so rebuild the grid and the form on the restored objects (a form left on the
            // old objects would edit tags that are no longer in the project).
            var sel = Selected?.Name;
            before.Restore();
            Refresh();
            if (sel is not null) Select(sel);
            _status.Text = err; _status.Foreground = DesignerUi.Danger;
            return false;
        }
        var after = new ProjectSnapshot(_p);
        _undo.RecordAlreadyApplied(name, after.Restore, before.Restore);
        _dirty();
        _status.Foreground = DesignerUi.Muted;
        return true;
    }

    // ---------------------------------------------------------------- form

    void ShowForm()
    {
        _form.Children.Clear();
        var t = Selected;
        if (t is null) { _form.Children.Add(DesignerUi.Hint("Select a tag, or create one.")); return; }
        var plcRef = BindingUi.PlcRef(_p);
        _form.Children.Add(DesignerUi.Label(t.IsPlc ? "PLC tag" : "HMI tag (no PLC address)"));
        _form.Children.Add(DesignerUi.Hint("Reference: ::" + Expr.TagsRef + "." + t.Name));
        var name = new TextBox { Text = t.Name };
        var rename = DesignerUi.Btn("Rename", (_, _) => Rename(t, (name.Text ?? "").Trim()), 80);
        _form.Children.Add(DesignerUi.Label("Name"));
        _form.Children.Add(RightOf(rename, name));
        _form.Children.Add(DesignerUi.Hint("Rename updates every ::Tags reference (screens, popups, alarms, project events) in one Undo step."));

        var folder = new ComboBox { IsEditable = true, ItemsSource = Db.Folders.ToList(), Text = t.Folder ?? "", HorizontalAlignment = HorizontalAlignment.Stretch };
        var desc = new TextBox { Text = t.Description ?? "" };
        var addr = new TextBox { Text = t.PlcAddress ?? "", IsReadOnly = true, PlaceholderText = "HMI tag (no address)" };
        var assign = DesignerUi.Btn("Assign...", async (_, _) =>
        {
            var a = await TagBrowser.Pick(_owner, _p, t.PlcAddress);
            if (a is null) return;
            if (!t.IsPlc && !await DesignerUi.Confirm(_owner, "Give an HMI tag a PLC address", $"{t.Name} becomes a PLC tag on {a}: it reads the PLC, its initial value and Retentive are cleared, and writes go through the write check (tags.json).", "Assign address")) return;
            SetAddressNow(t, a);
        }, 80);
        var type = new ComboBox { ItemsSource = TagDatabase.DataTypes, SelectedItem = t.DataType.ToUpperInvariant(), IsEnabled = !t.IsPlc, HorizontalAlignment = HorizontalAlignment.Stretch };
        var access = new ComboBox { ItemsSource = new[] { "ReadWrite", "ReadOnly" }, SelectedItem = t.IsReadWrite ? "ReadWrite" : "ReadOnly", HorizontalAlignment = HorizontalAlignment.Stretch };
        var role = DesignerUi.RoleCombo(_p.Station.Roles, t.MinRole);   // 0.4.15 role names, not a 0..3 spinner
        role.Name = "tagDbMinRole";
        var init = new TextBox { Text = t.IsPlc ? "" : Expr.Text(TagDatabase.InitialOf(t)), IsEnabled = !t.IsPlc };
        var ret = new CheckBox { Content = "Retentive (keep the value through a restart, on this PC)", IsChecked = t.Retentive, IsEnabled = !t.IsPlc };
        var units = new TextBox { Text = t.Units ?? "" };
        var min = new TextBox { Text = t.Min?.ToString(CultureInfo.InvariantCulture) ?? "" };
        var max = new TextBox { Text = t.Max?.ToString(CultureInfo.InvariantCulture) ?? "" };
        var s0 = new TextBox { Text = t.State0 ?? "" };
        var s1 = new TextBox { Text = t.State1 ?? "" };
        var note = new TextBox { Text = t.Note ?? "", AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MinHeight = 44 };
        void F(string label, Control c) { _form.Children.Add(DesignerUi.Label(label)); _form.Children.Add(c); }
        F("Folder", folder);
        F("Description", desc);
        var clear = DesignerUi.Btn("Clear", async (_, _) =>
        {
            if (!t.IsPlc) return;
            if (!await DesignerUi.Confirm(_owner, "Make HMI tag", $"Clear the PLC address of {t.Name}? It becomes an HMI tag held in memory, and its {TagRefactor.CountTagUses(_p, t.Name)} reference(s) stop reading the PLC.", "Clear address")) return;
            if (Step($"{t.Name}: clear address", () => { TagDbOps.SetAddress(_p, t, null); return null; })) { Refresh(); Select(t.Name); }
        }, 60);
        var addrRow = new DockPanel();
        SetDock(clear, AvDock.Right); SetDock(assign, AvDock.Right);
        addrRow.Children.Add(clear); addrRow.Children.Add(assign); addrRow.Children.Add(addr);
        F("PLC address", addrRow);
        if (t.IsPlc)
        {
            var row = _p.Tags.FirstOrDefault(r => { try { return SlcAddress.Parse(r.Address).Canonical == t.PlcAddress; } catch { return false; } });
            _form.Children.Add(DesignerUi.Hint(row is null ? "Not in tags.json: reads work; writes are refused until the address is a writable row."
                : $"tags.json: {(row.Writable ? "writable" : "not writable")}, Min role {row.MinRole}{(HardWriteGuard.IsNeverWrite(_p.Station, t.PlcAddress!) ? ", on the project never-write list (never written)" : "")}. The tag can only tighten this."));
        }
        F("Data type", type);
        F("Access", access);
        F("Min role", role);
        if (!t.IsPlc) { F("Initial value", init); _form.Children.Add(ret); }
        F("Units", units); F("Min", min); F("Max", max); F("State 0 text", s0); F("State 1 text", s1); F("Note", note);
        var apply = DesignerUi.Btn("Apply", (_, _) =>
        {
            if (Step("Edit tag " + t.Name, () =>
            {
                double? Num(TextBox b, string what) => string.IsNullOrWhiteSpace(b.Text) ? null
                    : double.TryParse(b.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : throw new FormatException($"{what} must be a number");
                var mn = Num(min, "Min"); var mx = Num(max, "Max");
                if (mn is double a && mx is double b && a > b) return "Min is above Max";
                var acc = access.SelectedItem as string ?? "ReadOnly";
                if (t.IsPlc && acc == "ReadWrite" && HardWriteGuard.IsNeverWrite(_p.Station, t.PlcAddress!)) return $"{t.PlcAddress} is on the project never-write list; the tag must stay Read only";
                var dt = t.IsPlc ? t.DataType : type.SelectedItem as string ?? t.DataType;
                object? iv = null;
                if (!t.IsPlc && !string.IsNullOrWhiteSpace(init.Text))
                {
                    iv = TagDatabase.Coerce(dt, init.Text.Trim()) ?? throw new FormatException($"initial value {init.Text} does not fit {dt}");
                    if (iv is not bool && iv is not string && ((mn is double lo && Expr.Num(iv) < lo) || (mx is double hi && Expr.Num(iv) > hi))) return "the initial value is outside Min/Max";
                }
                var f = (folder.Text ?? "").Trim();
                t.Folder = f.Length == 0 ? null : f;
                if (t.Folder is not null && !_p.TagDb!.Folders.Contains(t.Folder, StringComparer.OrdinalIgnoreCase)) _p.TagDb.Folders.Add(t.Folder);
                t.Description = Opt(desc.Text); t.DataType = dt; t.Access = acc; t.MinRole = DesignerUi.SelectedLevel(role) ?? t.MinRole;
                t.InitialValue = iv switch { null => null, bool bb => JsonValue.Create(bb), string ss => JsonValue.Create(ss), _ => JsonValue.Create(Expr.Num(iv)) };
                t.Retentive = !t.IsPlc && ret.IsChecked == true;
                t.Units = Opt(units.Text); t.Min = mn; t.Max = mx; t.State0 = Opt(s0.Text); t.State1 = Opt(s1.Text); t.Note = Opt(note.Text);
                _p.Dirty = true;
                return null;
            }))
            { Refresh(); Select(t.Name); _status.Text = "Saved " + t.Name + "."; }
        }, 90);
        _form.Children.Add(new Border { Height = 8 });
        _form.Children.Add(apply);
    }

    static string? Opt(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
    static DockPanel RightOf(Control right, Control fill) { var d = new DockPanel(); SetDock(right, AvDock.Right); d.Children.Add(right); d.Children.Add(fill); return d; }

    // ---------------------------------------------------------------- actions (public for the headless capture)

    /// <summary>Point a tag at another PLC address: every binding that names the tag follows at once.</summary>
    public bool SetAddressNow(TagDbTag t, string address)
    {
        List<string> notes = [];
        if (!Step($"Address of {t.Name} -> {address}", () => { notes = TagDbOps.SetAddress(_p, t, address); return null; })) return false;
        Refresh(); Select(t.Name);
        _status.Text = string.Join(" ", notes.DefaultIfEmpty($"{t.Name} now reads {t.PlcAddress}."));
        return true;
    }

    public bool Rename(TagDbTag t, string newName)
    {
        int n = 0;
        var old = t.Name;
        if (!Step($"Rename {old} -> {newName}", () => { n = TagDbOps.Rename(_p, old, newName); return null; })) return false;
        Refresh(); Select(newName);
        _status.Text = $"Renamed {old} to {newName}; {n} reference(s) updated.";
        return true;
    }

    async Task NewPlcTag()
    {
        var a = await TagBrowser.Pick(_owner, _p, null);
        if (a is null) return;
        await CreatePlcTag(a, null);
    }

    public async Task<bool> CreatePlcTag(string address, string? nameOrNull)
    {
        var canon = SlcAddress.Parse(address).Canonical;
        if (_p.TagDb?.ForAddress(canon).FirstOrDefault() is { } ex && nameOrNull is null
            && !await DesignerUi.Confirm(_owner, "New PLC tag", $"{ex.Name} already points at {canon}. Make another tag on the same address?", "Make another")) return false;
        var name = nameOrNull ?? await DesignerUi.Prompt(_owner, "New PLC tag", $"Name for the tag on {canon}:", TagRefactor.SuggestName(_p, canon));
        if (string.IsNullOrWhiteSpace(name)) return false;
        name = name.Trim();
        if (!Step($"New PLC tag {name}", () =>
        {
            _p.TagDb ??= new TagDatabase();
            if (_p.TagDb.CheckName(name, null, BindingUi.PlcRef(_p)) is string bad) return bad;
            var t = TagRefactor.NewPlcTag(_p, canon, name);
            if (_folder is { Length: > 0 }) t.Folder = _folder;
            if (t.Folder is not null && !_p.TagDb.Folders.Contains(t.Folder, StringComparer.OrdinalIgnoreCase)) _p.TagDb.Folders.Add(t.Folder);
            _p.TagDb.Tags.Add(t);
            _p.Dirty = true;
            return null;
        })) return false;
        Refresh(); Select(name);
        _status.Text = $"New PLC tag {name} on {canon}.";
        return true;
    }

    public void NewHmiTag(string? name = null)
    {
        string n = "";
        if (!Step("New HMI tag", () =>
        {
            _p.TagDb ??= new TagDatabase();
            n = name ?? _p.TagDb.SuggestName("HMI_TAG", "HMI_TAG", BindingUi.PlcRef(_p));
            if (_p.TagDb.CheckName(n, null, BindingUi.PlcRef(_p)) is string bad) return bad;
            var f = _folder is { Length: > 0 } ? _folder : "HMI";
            if (!_p.TagDb.Folders.Contains(f, StringComparer.OrdinalIgnoreCase)) _p.TagDb.Folders.Add(f);
            _p.TagDb.Tags.Add(new TagDbTag { Name = n, Folder = f, DataType = "INT", Access = "ReadWrite", MinRole = WidgetSecurity.NewItemMinRole, InitialValue = JsonValue.Create(0) });
            _p.Dirty = true;
            return null;
        })) return;
        Refresh(); Select(n);
        _status.Text = $"New HMI tag {n}. It is held by the HMI and never writes the PLC.";
    }

    async Task Delete()
    {
        if (Selected is not { } t) return;
        var refs = TagDbOps.FindReferences(_p, t.Name);
        if (refs.Count > 0)
        {
            if (!t.IsPlc) { await ShowList("Delete " + t.Name, $"{t.Name} is used in {refs.Count} place(s), so it cannot be deleted. Change these bindings first:", refs); return; }
            if (!await DesignerUi.Confirm(_owner, "Delete " + t.Name, $"{t.Name} is used in {refs.Count} place(s). Replace them with the direct address ::PLC.{t.PlcAddress} and delete the tag? One Undo step.", "Replace and delete")) return;
            DeleteReplacingWithAddress(t);
            return;
        }
        if (!await DesignerUi.Confirm(_owner, "Delete tag", $"Delete {t.Name}?", "Delete")) return;
        if (Step("Delete " + t.Name, () => TagDbOps.Delete(_p, t.Name))) { Selected = null; Refresh(); _status.Text = $"Deleted {t.Name}."; }
    }

    /// <summary>PLC tag still in use: every reference goes back to ::PLC.address (or the bare 0.3.x form), then the tag is deleted.
    /// Expressions keep working because ::PLC.X reads the same value as the tag did.</summary>
    public bool DeleteReplacingWithAddress(TagDbTag t)
    {
        if (!t.IsPlc) return false;
        var name = t.Name;
        if (!Step("Delete " + name + " (use direct address)", () =>
        {
            TagRefactor.UseDirectAddress(_p, name, new ScopeTarget(RefScope.Project), removeTagIfUnused: true);
            if (_p.TagDb?.Find(name) is not null) return TagDbOps.Delete(_p, name);
            return null;
        })) return false;
        Selected = null; Refresh();
        _status.Text = $"Deleted {name}; its references now use the direct address.";
        return true;
    }

    public TagDbTag? DuplicateSelected()
    {
        if (Selected is not { } src) { _status.Text = "Select a tag first."; return null; }
        TagDbTag? copy = null;
        if (!Step("Duplicate " + src.Name, () =>
        {
            copy = src.Clone();
            copy.Name = _p.TagDb!.SuggestName(src.Name, src.Name, BindingUi.PlcRef(_p));
            _p.TagDb.Tags.Add(copy);
            _p.Dirty = true;
            return null;
        })) return null;
        Refresh(); Select(copy!.Name);
        _status.Text = $"Duplicated {src.Name} as {copy.Name}. Rename it, then bind it where you need it.";
        return copy;
    }

    public string? DeleteSelectedNoConfirm() => Selected is { } t ? (Step("Delete " + t.Name, () => TagDbOps.Delete(_p, t.Name)) ? null : _status.Text) : "nothing selected";

    async Task FindRefs()
    {
        if (Selected is not { } t) return;
        var refs = TagDbOps.FindReferences(_p, t.Name);
        await ShowList("References to " + t.Name, refs.Count == 0 ? $"Nothing uses {t.Name}." : $"{refs.Count} place(s) use ::Tags.{t.Name}:", refs);
    }

    async Task ShowList(string title, string message, IEnumerable<string> lines)
    {
        var w = new Window { Title = title, Width = 720, Height = 420, WindowStartupLocation = WindowStartupLocation.CenterOwner, Background = DesignerUi.Surface };
        DesignerUi.StyleWindow(w);
        var lb = new ListBox(); foreach (var l in lines) lb.Items.Add(l);
        var close = DesignerUi.Btn("Close", (_, _) => w.Close());
        var d = new DockPanel { Margin = new Thickness(12) };
        var m = new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap, Foreground = DesignerUi.Text, Margin = new Thickness(0, 0, 0, 8) };
        SetDock(m, AvDock.Top); SetDock(close, AvDock.Bottom); close.HorizontalAlignment = HorizontalAlignment.Right;
        d.Children.Add(m); d.Children.Add(close); d.Children.Add(lb);
        w.Content = d;
        BindingUi.LastDialog = w;
        if (_owner.IsVisible) await w.ShowDialog(_owner); else w.Show();
    }

    async Task CreateFromTagsJson()
    {
        var missing = _p.Tags.Count(r => { try { return !(_p.TagDb?.ForAddress(r.Address).Any() ?? false); } catch { return false; } });
        if (missing == 0) { _status.Text = "Every tags.json address already has a tag."; return; }
        if (!await DesignerUi.Confirm(_owner, "Create Tag Database from PLC addresses",
                $"Create {missing} PLC tag(s), one for each tags.json address without a tag? Names come from the .s5l symbol, then the description. Screens keep their direct addresses (use Convert to tag later). tags.json stays and still decides what may be written.",
                "Create tags")) return;
        CreateFromTagsJsonNow();
    }

    public (int Added, int Skipped) CreateFromTagsJsonNow()
    {
        (int, int) r = (0, 0);
        if (Step("Create tags from tags.json", () => { r = TagDbOps.CreateFromTagsJson(_p); return null; }))
        { Refresh(); _status.Text = $"Created {r.Item1} tag(s); {r.Item2} address(es) already had one. Screens were not changed."; }
        return r;
    }

    async Task ExportCsv()
    {
        var f = await _owner.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions { Title = "Export Tag Database", SuggestedFileName = _p.Manifest.Station + "-tags.csv", DefaultExtension = "csv" });
        if (f is null) return;
        ExportCsvTo(f.Path.LocalPath);
    }

    public void ExportCsvTo(string path)
    {
        File.WriteAllText(path, TagDbOps.ExportCsv(Db));
        _status.Text = $"Exported {Db.Tags.Count} tag(s) to {path}.";
    }

    async Task ImportCsv()
    {
        var files = await _owner.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { Title = "Import tags (CSV)", AllowMultiple = false, FileTypeFilter = [new FilePickerFileType("CSV") { Patterns = ["*.csv"] }] });
        if (files.Count == 0) return;
        await ImportCsvFrom(files[0].Path.LocalPath, apply: null);
    }

    /// <summary>Preview, then apply on OK. apply = true/false skips the question (headless capture).</summary>
    public async Task<(int Added, int Updated)> ImportCsvFrom(string path, bool? apply)
    {
        var preview = TagDbOps.PreviewCsv(_p, File.ReadAllText(path));
        int adds = preview.Count(r => r.Action == "Add"), ups = preview.Count(r => r.Action == "Update"), errs = preview.Count(r => r.Action == "Error");
        bool go = apply ?? false;
        if (apply is null)
        {
            var w = new Window { Title = "Import tags: preview", Width = 820, Height = 480, WindowStartupLocation = WindowStartupLocation.CenterOwner, Background = DesignerUi.Surface };
            DesignerUi.StyleWindow(w);
            var lb = new ListBox();
            // Errors and warnings first, then the rows that change something, then the unchanged ones.
            static int Rank(string a) => a switch { "Error" => 0, "Warning" => 1, "Add" => 2, "Update" => 3, _ => 4 };
            foreach (var r in preview.OrderBy(r => Rank(r.Action)).ThenBy(r => r.Line))
                lb.Items.Add(new TextBlock { Text = $"line {r.Line}  {r.Action,-9}  {r.Name}  {r.Message}", Foreground = r.Action == "Error" ? DesignerUi.Danger : DesignerUi.Text, FontFamily = new FontFamily("DejaVu Sans Mono, Consolas, monospace"), FontSize = 12 });
            var okb = DesignerUi.Btn($"Import {adds + ups} row(s)", (_, _) => { go = true; w.Close(); }, 140);
            okb.IsEnabled = adds + ups > 0;
            var cancel = DesignerUi.Btn("Cancel", (_, _) => w.Close());
            var d = new DockPanel { Margin = new Thickness(12) };
            var m = new TextBlock { Text = $"{adds} new, {ups} changed, {preview.Count(r => r.Action == "Unchanged")} unchanged, {errs} with errors (skipped). One Undo step.", Foreground = DesignerUi.Text, Margin = new Thickness(0, 0, 0, 8) };
            var bb = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 8, 0, 0), Children = { cancel, okb } };
            SetDock(m, AvDock.Top); SetDock(bb, AvDock.Bottom);
            d.Children.Add(m); d.Children.Add(bb); d.Children.Add(lb);
            w.Content = d;
            BindingUi.LastDialog = w;
            if (_owner.IsVisible) await w.ShowDialog(_owner); else { w.Show(); return (0, 0); }
        }
        if (!go) return (0, 0);
        (int, int) res = (0, 0);
        if (Step("Import tags (CSV)", () => { res = TagDbOps.ApplyCsv(_p, preview); return null; }))
        { Refresh(); _status.Text = $"Imported: {res.Item1} new, {res.Item2} changed, {errs} row(s) with errors skipped."; }
        return res;
    }

    async Task ResetRetentive()
    {
        var path = RetentiveHmiTagStore.PathFor(_p.Station.Station);
        if (!File.Exists(path)) { _status.Text = $"No retentive values are saved on this PC for {_p.Station.Station}."; return; }
        if (!await DesignerUi.Confirm(_owner, "Reset retentive values", $"Delete {path}? The next start of {_p.Station.Station} on this PC uses the initial values. Do this with the station stopped.", "Delete")) return;
        File.Delete(path);
        _status.Text = $"Deleted {path}.";
    }

    async Task NewFolder()
    {
        var n = await DesignerUi.Prompt(_owner, "New folder", "Folder name:", "");
        if (string.IsNullOrWhiteSpace(n)) return;
        n = n.Trim();
        if (Step("New folder " + n, () =>
        {
            _p.TagDb ??= new TagDatabase();
            if (_p.TagDb.Folders.Contains(n, StringComparer.OrdinalIgnoreCase)) return $"folder {n} exists";
            _p.TagDb.Folders.Add(n); _p.Dirty = true; return null;
        })) { _folder = n; Refresh(); }
    }

    async Task RenameFolder()
    {
        if (_folder is not { Length: > 0 } old) { _status.Text = "Select a folder first."; return; }
        var n = await DesignerUi.Prompt(_owner, "Rename folder", $"New name for {old}:", old);
        if (string.IsNullOrWhiteSpace(n) || n.Trim() == old) return;
        n = n.Trim();
        if (Step($"Rename folder {old} -> {n}", () =>
        {
            var db = _p.TagDb!;
            if (db.Folders.Contains(n, StringComparer.OrdinalIgnoreCase) && !n.Equals(old, StringComparison.OrdinalIgnoreCase)) return $"folder {n} exists";
            var i = db.Folders.FindIndex(f => f.Equals(old, StringComparison.OrdinalIgnoreCase));
            if (i >= 0) db.Folders[i] = n; else db.Folders.Add(n);
            foreach (var t in db.Tags.Where(t => string.Equals(t.Folder, old, StringComparison.OrdinalIgnoreCase))) t.Folder = n;
            _p.Dirty = true; return null;
        })) { _folder = n; Refresh(); }
    }

    async Task DeleteFolder()
    {
        if (_folder is not { Length: > 0 } f) { _status.Text = "Select a folder first."; return; }
        if (Db.Tags.Any(t => string.Equals(t.Folder, f, StringComparison.OrdinalIgnoreCase))) { _status.Text = $"Folder {f} is not empty. Move or delete its tags first."; _status.Foreground = DesignerUi.Danger; return; }
        if (!await DesignerUi.Confirm(_owner, "Delete folder", $"Delete the empty folder {f}?", "Delete")) return;
        if (Step("Delete folder " + f, () => { _p.TagDb!.Folders.RemoveAll(x => x.Equals(f, StringComparison.OrdinalIgnoreCase)); _p.Dirty = true; return null; })) { _folder = null; Refresh(); }
    }
}
