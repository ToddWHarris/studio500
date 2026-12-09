using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using System.Text.Json.Nodes;
using Studio500.View.Comms;

namespace Studio500.View.Editor;

/// <summary>Phase 1 binding UI pieces: the PLC / TAG / SYS / fx / PROP chip, the Binding dialog, Select tag, Convert to tag
/// and Use direct address. Designer only; nothing here talks to a PLC.</summary>
static class BindingUi
{
    public static IBrush ChipBrush(BindingKind k) => k switch
    {
        BindingKind.Plc => Brush("#C86400"),
        BindingKind.Tag => Hc.Live,
        BindingKind.Sys => Hc.Manual,
        BindingKind.Expression => DesignerUi.Muted,
        BindingKind.Prop => Hc.Shelved,
        BindingKind.Invalid => DesignerUi.Danger,
        _ => DesignerUi.Outline,
    };

    static IBrush Brush(string hex) => new SolidColorBrush(Color.Parse(hex));
    public static readonly IBrush DirectOutline = Brush("#C86400");
    static readonly IBrush ChipLight = Brush("#FFFFFF"), ChipDark = Brush("#202020");

    public static string ChipText(BindingKind k) => k == BindingKind.Invalid ? "ERR" : k == BindingKind.None ? "" : Binding.Chip(k);

    /// <summary>Text color on ChipBrush(k) that meets WCAG AA 4.5:1. White on the teal, purple, muted, danger and
    /// direct-PLC orange chips was 1.8:1 to 4.0:1 (chip type is 11 pt, so large-text 3:1 does not apply).</summary>
    public static IBrush ChipTextBrush(BindingKind k)
    {
        // Designer chrome: own brushes, not the HMI palette (the 0.3.12.8 / 0.4.0 chrome audits forbid Hc.* here).
        var bg = ChipBrush(k);
        if (Contrast(ChipLight, bg) >= 4.5) return ChipLight;
        if (Contrast(ChipDark, bg) >= 4.5) return ChipDark;
        return new SolidColorBrush(Colors.Black);
    }

    public static void ApplyChip(Border chip, BindingKind k)
    {
        chip.Background = ChipBrush(k);
        chip.IsVisible = k != BindingKind.None;
        if (chip.Child is TextBlock t)
        {
            t.Text = ChipText(k);
            t.Foreground = ChipTextBrush(k);
        }
    }

    public static Border Chip(BindingKind k, double width = 38)
    {
        var chip = new Border
        {
            Background = ChipBrush(k), CornerRadius = new CornerRadius(3), Width = width, Height = 22, Margin = new Thickness(0, 0, 4, 0),
            IsVisible = k != BindingKind.None,
            Child = new TextBlock { Text = ChipText(k), Foreground = ChipTextBrush(k), FontSize = 11, FontWeight = FontWeight.Bold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
        };
        return chip;
    }

    static Color Of(IBrush? b) => b is ISolidColorBrush s ? s.Color : Colors.Transparent;
    static double Contrast(IBrush? a, IBrush? b)
    {
        double L(Color c)
        {
            double f(double v) { v /= 255.0; return v <= 0.04045 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4); }
            return 0.2126 * f(c.R) + 0.7152 * f(c.G) + 0.0722 * f(c.B);
        }
        var l1 = L(Of(a)); var l2 = L(Of(b));
        var hi = Math.Max(l1, l2); var lo = Math.Min(l1, l2);
        return (hi + 0.05) / (lo + 0.05);
    }

    public static string PlcRef(EditableProject p) => string.IsNullOrWhiteSpace(p.Station.PlcReferenceName) ? Binding.DefaultPlcRef : p.Station.PlcReferenceName!;

    /// <summary>One line describing what a binding resolves to, for the Bindings list and the Binding dialog.</summary>
    public static string Describe(BindingContext ctx, string text, bool write)
    {
        var b = ctx.Analyze(text);
        switch (b.Kind)
        {
            case BindingKind.None: return "";
            case BindingKind.Invalid: return "Syntax: " + b.Error;
        }
        var parts = new List<string>();
        foreach (var r in b.Refs)
        {
            var res = ctx.Resolve(r);
            if (!res.Ok) { parts.Add(r.Text + ": " + res.Error); continue; }
            if (r.Kind == RefKind.Tag && res.Tag is { } t)
                parts.Add(r.Text + (t.IsPlc ? " = " + res.PlcAddress : " = HMI tag (" + t.DataType + ")") + (t.IsReadWrite ? ", Read/Write" : ", Read only"));
            else if (r.Kind == RefKind.Plc)
            {
                var row = ctx.Project.Tags.GetValueOrDefault(res.PlcAddress!);
                parts.Add(res.PlcAddress + (row is null ? " (not in tags.json)" : "  " + (string.IsNullOrWhiteSpace(row.Description) ? row.Name : row.Description)) + " (direct)");
            }
            else if (r.Kind == RefKind.Sys && SystemTagCatalog.Find(r.Path) is { } sd)
                parts.Add(r.Text + " = " + sd.Description + (SystemTagCatalog.IsWritable(sd.Name, ctx.Project.Station) ? " (R/W)" : " (R)"));
            else if (r.Kind == RefKind.Sys) parts.Add(r.Text + ": not a system tag on this HMI");
            else parts.Add(r.Text);
        }
        if (write)
        {
            var why = ctx.CheckWrite(ctx.ResolveWrite(text), 3, new WritePolicy(ctx.Project));
            parts.Add(why is null ? "write allowed (Engineer; role and endpoint checked at run time)" : "write refused: " + why);
        }
        return string.Join("; ", parts.Distinct());
    }

    // ---------------------------------------------------------------- Binding dialog

    /// <summary>Edit a binding: type or build an expression, live syntax check (red outline), Select tag, element property,
    /// function list. Returns the new text ("" = remove), or null for Cancel.</summary>
    /// <summary>Test seam: when set, Edit returns this instead of opening the Binding dialog.</summary>
    public static Func<Window, EditableProject, ScreenDef?, JsonObject?, string, PropType, string, bool, Task<string?>>? EditOverride;

    public static async Task<string?> Edit(Window owner, EditableProject project, ScreenDef? screen, JsonObject? self, string propName, PropType type, string current, bool write = false)
    {
        if (EditOverride is { } ovr) return await ovr(owner, project, screen, self, propName, type, current, write);
        var sp = project.ToStationProject();
        var ctx = new BindingContext(sp) { Sys = new CatalogSystemTags(sp.Station) };
        var w = new Window
        {
            Title = "Binding: " + propName, Width = 680, Height = 520, WindowStartupLocation = WindowStartupLocation.CenterOwner, Background = DesignerUi.Surface,
        };
        DesignerUi.StyleWindow(w);
        var box = new TextBox { Text = Binding.Normalize(current, ctx.PlcRef), AcceptsReturn = false, TextWrapping = TextWrapping.Wrap, MinHeight = 60, FontFamily = new FontFamily("DejaVu Sans Mono, Consolas, monospace"), BorderThickness = new Thickness(2) };
        var chip = Chip(BindingKind.None, 44);
        var status = new TextBlock { TextWrapping = TextWrapping.Wrap, Foreground = DesignerUi.Text, FontSize = 12 };
        string? result = null;
        var ok = DesignerUi.Btn("OK", (_, _) => { result = (box.Text ?? "").Trim(); w.Close(); });
        void Check()
        {
            var t = (box.Text ?? "").Trim();
            var b = ctx.Analyze(t);
            ApplyChip(chip, b.Kind);
            bool bad = b.Kind == BindingKind.Invalid || (write && b.Kind == BindingKind.Expression);
            box.BorderBrush = bad ? DesignerUi.Danger : DesignerUi.Outline;
            status.Foreground = bad ? DesignerUi.Danger : DesignerUi.Text;
            status.Text = t.Length == 0 ? "No binding. " + (type == PropType.Bool ? "The property uses its default." : "The property uses its static value.")
                : write && b.Kind == BindingKind.Expression ? "A write target must be one tag, address or system tag, not an expression."
                : Describe(ctx, t, write);
            ok.IsEnabled = !bad;
        }
        box.TextChanged += (_, _) => Check();
        void Insert(string s)
        {
            var t = box.Text ?? "";
            int at = Math.Clamp(box.CaretIndex, 0, t.Length);
            if (box.SelectionEnd != box.SelectionStart) { int a = Math.Min(box.SelectionStart, box.SelectionEnd), e = Math.Max(box.SelectionStart, box.SelectionEnd); t = t.Remove(a, e - a); at = a; }
            box.Text = t.Insert(at, s);
            box.CaretIndex = at + s.Length;
            box.Focus();
        }
        var selTag = DesignerUi.Btn("Select tag...", async (_, _) =>
        {
            var r = await SelectRef(w, project, write);
            if (r is not null) { if (write) box.Text = r; else Insert(r); }
        }, 110);
        var funcs = new ComboBox { PlaceholderText = "Insert function", Width = 150, IsVisible = !write };
        foreach (var f in Expr.FunctionNames.OrderBy(x => x)) funcs.Items.Add(f);
        funcs.SelectionChanged += (_, _) =>
        {
            if (funcs.SelectedItem is string f) { Insert(f + (f is "IIF" ? "(cond, a, b)" : f is "POW" ? "(x, y)" : "(x)")); funcs.SelectedItem = null; }
        };
        var props = new ComboBox { PlaceholderText = "Element property", Width = 170, IsVisible = !write && screen is not null };
        if (screen is not null)
            foreach (var o in screen.Objects)
            {
                var id = (string?)o["id"];
                if (string.IsNullOrWhiteSpace(id) || ReferenceEquals(o, self)) continue;
                foreach (var p in BindableProperties.For((string?)o["type"])) props.Items.Add(id + "." + p.Name);
            }
        props.SelectionChanged += (_, _) => { if (props.SelectedItem is string s) { Insert(s); props.SelectedItem = null; } };
        var remove = DesignerUi.Btn("Remove binding", (_, _) => { result = ""; w.Close(); }, 130);
        var cancel = DesignerUi.Btn("Cancel", (_, _) => w.Close());
        var help = DesignerUi.Hint(write
            ? "Write to: ::PLC.B3:70/0 (direct), ::Tags.NAME (Tag Database), or ::Local:HMIDevice.NAME (a writable system tag). Every PLC write still goes through the write check."
            : "Examples: ::PLC.B3:0/2   ::Tags.PART_COUNT * 2   iif(::Tags.RUN, \"RUN\", \"STOP\")   ::Local:HMIDevice.Display.CurrentScreenName   Lamp1.Visible   ::Tags.SPEED.@Units\n"
              + "Operators + - * / % == != < > <= >= && || ! & | ^ << >> ~ and cond ? a : b. Strings in double quotes. Put a space before / after a PLC bit address (::PLC.N7:0 / 2).");
        w.Content = new DockPanel
        {
            Margin = new Thickness(12),
            Children =
            {
                Top(DesignerUi.Label(propName + " (" + type + ")")),
                Top(new DockPanel { Children = { Left(chip), box } }),
                Top(new WrapPanel { Margin = new Thickness(0, 6, 0, 0), Children = { selTag, new Border { Width = 6 }, funcs, new Border { Width = 6 }, props } }),
                Top(new Border { Margin = new Thickness(0, 8, 0, 0), Padding = new Thickness(8), Background = Dc.Panel, Child = status }),
                Bottom(new DockPanel { Margin = new Thickness(0, 8, 0, 0), Children = { Left(remove), new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Children = { cancel, ok } } } }),
                help,
            }
        };
        w.KeyDown += (_, e) => { if (e.Key == Key.Escape) { w.Close(); e.Handled = true; } };
        Check();
        LastDialog = w;
        if (owner.IsVisible) await w.ShowDialog(owner); else { w.Show(); await Task.Delay(1); }
        return result;
    }

    /// <summary>The last dialog opened (UI captures).</summary>
    public static Window? LastDialog;

    static Control Top(Control c) { DockPanel.SetDock(c, Dock.Top); return c; }
    static Control Bottom(Control c) { DockPanel.SetDock(c, Dock.Bottom); return c; }
    static Control Left(Control c) { DockPanel.SetDock(c, Dock.Left); return c; }

    // ---------------------------------------------------------------- Select tag

    /// <summary>Select tag: roots Tags (Tag Database), PLC (direct address, tags.json / .s5l Address Browser), HMI Device (system
    /// tags). Returns the reference text (::Tags.NAME, ::PLC.ADDR, ::Local:HMIDevice.NAME) or null.</summary>
    public static async Task<string?> SelectRef(Window owner, EditableProject project, bool write)
    {
        var plcRef = PlcRef(project);
        var w = new Window { Title = "Select tag", Width = 640, Height = 520, WindowStartupLocation = WindowStartupLocation.CenterOwner, Background = DesignerUi.Surface };
        DesignerUi.StyleWindow(w);
        var filter = new TextBox { PlaceholderText = "Filter" };
        var tree = new TreeView();
        string? result = null;
        var tagsRoot = new TreeViewItem { Header = "Tags (Tag Database)", IsExpanded = true };
        var plcRoot = new TreeViewItem { Header = "::" + plcRef + " (direct PLC address)", IsExpanded = false };
        var sysRoot = new TreeViewItem { Header = "HMI Device (system tags)", IsExpanded = false };
        void Fill()
        {
            var q = (filter.Text ?? "").Trim();
            bool M(string s) => q.Length == 0 || s.Contains(q, StringComparison.OrdinalIgnoreCase);
            tagsRoot.Items.Clear(); plcRoot.Items.Clear(); sysRoot.Items.Clear();
            var db = project.TagDb;
            if (db is null || db.Tags.Count == 0) tagsRoot.Items.Add(new TreeViewItem { Header = "(no Tag Database yet: use Convert to tag, or Tools > Tag Database)" });
            else
                foreach (var g in db.Tags.Where(t => !write || t.IsReadWrite).GroupBy(t => t.Folder ?? "").OrderBy(g => g.Key))
                {
                    var parent = g.Key.Length == 0 ? tagsRoot : new TreeViewItem { Header = g.Key, IsExpanded = true };
                    foreach (var t in g.OrderBy(t => t.Name))
                    {
                        var line = t.Name + "   " + (t.IsPlc ? t.PlcAddress : "HMI " + t.DataType) + "   " + (t.IsReadWrite ? "R/W" : "R") + (string.IsNullOrWhiteSpace(t.Description) ? "" : "   " + t.Description);
                        if (M(line)) parent.Items.Add(new TreeViewItem { Header = line, Tag = "::" + Expr.TagsRef + "." + t.Name });
                    }
                    if (!ReferenceEquals(parent, tagsRoot) && parent.Items.Count > 0) tagsRoot.Items.Add(parent);
                }
            foreach (var t in project.Tags.Where(t => !write || t.Writable))
            {
                var line = t.Address + (string.IsNullOrWhiteSpace(t.Symbol) ? "" : "   " + t.Symbol) + (string.IsNullOrWhiteSpace(t.Description) ? "   " + t.Name : "   " + t.Description);
                if (M(line)) plcRoot.Items.Add(new TreeViewItem { Header = line, Tag = "::" + plcRef + "." + SafeCanon(t.Address) });
            }
            // HMI Device: every View Designer name, in VD order. Names this HMI does not provide are listed greyed (not
            // pickable) so the set matches VD. R/W follows the station setting for the screen tags.
            foreach (var d in SystemTagCatalog.All)
            {
                bool rw = SystemTagCatalog.IsWritable(d.Name, project.Station);
                if (write && !rw) continue;
                var line = d.Name + "   " + d.Type + "   " + (rw ? "R/W" : "R") + (d.Extension ? "   (Studio 500 View extension)" : "") + "   " + d.Description;
                if (!M(line)) continue;
                if (d.Provided) sysRoot.Items.Add(new TreeViewItem { Header = line, Tag = "::" + Expr.SysRef + "." + d.Name });
                else sysRoot.Items.Add(new TreeViewItem { Header = line, Foreground = DesignerUi.Muted, IsEnabled = false });
            }
            if (sysRoot.Items.Count == 0) sysRoot.Items.Add(new TreeViewItem { Header = "(no system tags match)" });
            if (q.Length > 0) { plcRoot.IsExpanded = true; sysRoot.IsExpanded = true; }
        }
        tree.Items.Add(tagsRoot); tree.Items.Add(plcRoot); tree.Items.Add(sysRoot);
        filter.TextChanged += (_, _) => Fill();
        void Accept() { if ((tree.SelectedItem as TreeViewItem)?.Tag is string r) { result = r; w.Close(); } }
        tree.DoubleTapped += (_, _) => Accept();
        var browse = DesignerUi.Btn("Address Browser...", async (_, _) =>
        {
            var a = await TagBrowser.Pick(w, project, null, write);
            if (a is not null) { result = "::" + plcRef + "." + a; w.Close(); }
        }, 150);
        var ok = DesignerUi.Btn("OK", (_, _) => Accept());
        var cancel = DesignerUi.Btn("Cancel", (_, _) => w.Close());
        w.Content = new DockPanel
        {
            Margin = new Thickness(12),
            Children =
            {
                Top(filter),
                Top(DesignerUi.Hint(write ? "Only writable entries are listed. The write check still runs on every write." : "Tags are preferred; a direct address shows as PLC with a dashed outline on the canvas.")),
                Bottom(new DockPanel { Margin = new Thickness(0, 8, 0, 0), Children = { Left(browse), new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Children = { cancel, ok } } } }),
                tree,
            }
        };
        Fill();
        LastDialog = w;
        if (owner.IsVisible) await w.ShowDialog(owner); else { w.Show(); await Task.Delay(1); }
        return result;
    }

    /// <summary>System tag R/W with the station defaults (CurrentScreenId and CurrentScreenNumber on).</summary>
    public static Func<string, bool> SystemTagWritable = n => SystemTagCatalog.IsWritable(n, new StationFile());

    static string SafeCanon(string a) { try { return SlcAddress.Parse(a).Canonical; } catch { return a; } }

    // ---------------------------------------------------------------- Convert to tag / Use direct address

    /// <summary>Convert to tag: name (suggested from the .s5l symbol), scope with counts, one Undo step. Returns the report.</summary>
    public static async Task<RefactorReport?> ConvertToTag(Window owner, EditableProject project, UndoStack undo, string address, string screenId, string objectId, string slot)
    {
        var canon = SafeCanon(address);
        var existing = project.TagDb?.ForAddress(canon).FirstOrDefault();
        var w = new Window { Title = "Convert to tag", Width = 560, SizeToContent = SizeToContent.Height, CanResize = false, WindowStartupLocation = WindowStartupLocation.CenterOwner, Background = DesignerUi.Surface };
        DesignerUi.StyleWindow(w);
        var name = new TextBox { Text = existing?.Name ?? TagRefactor.SuggestName(project, canon) };
        var nameErr = new TextBlock { Foreground = DesignerUi.Danger, TextWrapping = TextWrapping.Wrap, FontSize = 12 };
        var scopes = new (RefScope S, string Label)[] { (RefScope.Property, "This property"), (RefScope.Object, "This object"), (RefScope.Screen, "This screen"), (RefScope.Project, "Whole project") };
        var radios = new List<RadioButton>();
        foreach (var (s, label) in scopes)
        {
            var n = TagRefactor.CountAddressUses(project, canon, new ScopeTarget(s, screenId, objectId, slot));
            radios.Add(new RadioButton { GroupName = "scope", Content = $"{label}  ({n} use{(n == 1 ? "" : "s")})", IsChecked = s == RefScope.Project, Tag = s });
        }
        RefactorReport? rep = null;
        var ok = DesignerUi.Btn("Convert", (_, _) =>
        {
            var n = (name.Text ?? "").Trim();
            var scope = (RefScope)radios.First(r => r.IsChecked == true).Tag!;
            var before = new ProjectSnapshot(project);
            try { rep = TagRefactor.ConvertToTag(project, canon, n, new ScopeTarget(scope, screenId, objectId, slot)); }
            catch (Exception ex) { nameErr.Text = ex.Message; return; }
            var after = new ProjectSnapshot(project);
            undo.RecordAlreadyApplied($"Convert {canon} to ::Tags.{n}", after.Restore, before.Restore);
            w.Close();
        });
        void CheckName()
        {
            var n = (name.Text ?? "").Trim();
            var t = project.TagDb?.Find(n);
            if (t is not null)
                nameErr.Text = t.IsPlc && SafeCanon(t.PlcAddress!) == canon ? $"Uses the existing tag {t.Name} ({t.Access})." : $"{t.Name} already exists on {(t.IsPlc ? t.PlcAddress : "no address (HMI tag)")}.";
            else nameErr.Text = (project.TagDb ?? new TagDatabase()).CheckName(n, null, PlcRef(project)) ?? "";
            nameErr.Foreground = t is not null && t.IsPlc && SafeCanon(t.PlcAddress!) == canon ? DesignerUi.Text : DesignerUi.Danger;
            ok.IsEnabled = nameErr.Foreground == DesignerUi.Text || nameErr.Text.Length == 0;
        }
        name.TextChanged += (_, _) => CheckName();
        var row = project.Tags.FirstOrDefault(t => SafeCanon(t.Address) == canon);
        bool rw = row is { Writable: true } && !HardWriteGuard.IsNeverWrite(project.Station, canon);
        var panel = new StackPanel { Margin = new Thickness(16), Spacing = 6 };
        panel.Children.Add(new TextBlock { Text = $"Replace direct uses of {canon} with ::Tags.NAME.", Foreground = DesignerUi.Text, TextWrapping = TextWrapping.Wrap });
        panel.Children.Add(DesignerUi.Label("Tag name"));
        panel.Children.Add(name);
        panel.Children.Add(nameErr);
        panel.Children.Add(DesignerUi.Hint(existing is null
            ? $"A new PLC tag: address {canon}, {(rw ? "Read/Write" : "Read only")} (from tags.json{(HardWriteGuard.IsNeverWrite(project.Station, canon) ? ", project never-write list" : "")}), Min role {row?.MinRole ?? 1}. The write check is unchanged."
            : $"The Tag Database already has {existing.Name} on {canon}."));
        panel.Children.Add(DesignerUi.Label("Replace"));
        foreach (var r in radios) panel.Children.Add(r);
        panel.Children.Add(DesignerUi.Hint("One Undo step. Use direct address puts the address back. Alarm triggers are not changed."));
        panel.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Children = { DesignerUi.Btn("Cancel", (_, _) => w.Close()), ok } });
        w.Content = panel;
        CheckName();
        LastDialog = w;
        if (owner.IsVisible) await w.ShowDialog(owner); else { w.Show(); await Task.Delay(1); }
        return rep;
    }

    public static async Task<RefactorReport?> UseDirectAddress(Window owner, EditableProject project, UndoStack undo, string tagName, string screenId, string objectId, string slot)
    {
        var tag = project.TagDb?.Find(tagName);
        if (tag is null || !tag.IsPlc) { await DesignerUi.Alert(owner, "Use direct address", $"{tagName} is {(tag is null ? "not in the Tag Database" : "an HMI tag with no PLC address")}."); return null; }
        var w = new Window { Title = "Use direct address", Width = 560, SizeToContent = SizeToContent.Height, CanResize = false, WindowStartupLocation = WindowStartupLocation.CenterOwner, Background = DesignerUi.Surface };
        DesignerUi.StyleWindow(w);
        var scopes = new (RefScope S, string Label)[] { (RefScope.Property, "This property"), (RefScope.Object, "This object"), (RefScope.Screen, "This screen"), (RefScope.Project, "Whole project") };
        var radios = scopes.Select(s => new RadioButton { GroupName = "scope", Content = s.Label, IsChecked = s.S == RefScope.Property, Tag = s.S }).ToList();
        var remove = new CheckBox { Content = $"Remove {tag.Name} from the Tag Database when nothing uses it", IsChecked = true };
        var err = new TextBlock { Foreground = DesignerUi.Danger, TextWrapping = TextWrapping.Wrap };
        RefactorReport? rep = null;
        var ok = DesignerUi.Btn("Replace", (_, _) =>
        {
            var scope = (RefScope)radios.First(r => r.IsChecked == true).Tag!;
            var before = new ProjectSnapshot(project);
            try { rep = TagRefactor.UseDirectAddress(project, tag.Name, new ScopeTarget(scope, screenId, objectId, slot), remove.IsChecked == true); }
            catch (Exception ex) { err.Text = ex.Message; return; }
            var after = new ProjectSnapshot(project);
            undo.RecordAlreadyApplied($"Use direct address {tag.PlcAddress} for ::Tags.{tag.Name}", after.Restore, before.Restore);
            w.Close();
        });
        var panel = new StackPanel { Margin = new Thickness(16), Spacing = 6 };
        panel.Children.Add(new TextBlock { Text = $"Replace ::Tags.{tag.Name} with its address {tag.PlcAddress}.", Foreground = DesignerUi.Text, TextWrapping = TextWrapping.Wrap });
        foreach (var r in radios) panel.Children.Add(r);
        panel.Children.Add(remove);
        panel.Children.Add(DesignerUi.Hint($"{TagRefactor.CountTagUses(project, tag.Name)} use(s) in the project now. One Undo step."));
        panel.Children.Add(err);
        panel.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Children = { DesignerUi.Btn("Cancel", (_, _) => w.Close()), ok } });
        w.Content = panel;
        LastDialog = w;
        if (owner.IsVisible) await w.ShowDialog(owner); else { w.Show(); await Task.Delay(1); }
        return rep;
    }

    /// <summary>Does the object read any PLC address directly (bare or ::PLC.)? Used for the dashed outline.</summary>
    public static bool HasDirect(JsonObject o, string plcRef)
    {
        foreach (var s in ObjectBindings.Slots(o))
        {
            if (s.Where is "stateTag") continue;
            var t = s.Read();
            if (t is null) continue;
            if (Binding.LooksLikeAddress(t)) return true;
            if (Binding.FindRefs(t).Any(r => r.Ref.Kind == RefKind.Plc)) return true;
        }
        return false;
    }

    /// <summary>Distinct binding kinds on an object, for the canvas badge.</summary>
    public static IEnumerable<BindingKind> Kinds(JsonObject o, string plcRef)
    {
        var set = new SortedSet<BindingKind>();
        foreach (var s in ObjectBindings.Slots(o))
        {
            if (s.Where is "stateTag") continue;
            var t = s.Read();
            if (t is null) continue;
            set.Add(Binding.Analyze(t, plcRef).Kind);
        }
        set.Remove(BindingKind.None);
        return set;
    }
}
