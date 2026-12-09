// Copyright (c) Bartlow Enterprises. All rights reserved.
// Logic 1.16 work ("Get it done!"): Search menu (Find Ctrl+F, Replace Ctrl+H, Find Next F3)
// and View > Force Files > Force List. Engine: Studio500.Ladder/FindReplace.cs and DataMonitor.cs (ForceList).
// Replace is offline only and is one Undo step through LadderDocument.Edit; it never writes a file.
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Studio500.Ladder;

namespace Studio500.Desktop;

public sealed partial class MainWindow
{
    internal FindReplaceWindow? FindWindow => _children.OfType<FindReplaceWindow>().FirstOrDefault(w => w.IsVisible);

    MenuItem BuildSearchMenu()
    {
        var search = new MenuItem { Header = "_Search" };
        search.Items.Add(Item("_Find...", () => ShowFindReplace(false), Key.F, KeyModifiers.Control));
        search.Items.Add(Item("Find _Next", () => FindNextFromMenu(), Key.F3, KeyModifiers.None));
        search.Items.Add(Item("_Replace...", () => ShowFindReplace(true), Key.H, KeyModifiers.Control));
        search.Items.Add(new Separator());
        search.Items.Add(GotoMenuItem());   // Search > Goto (Ctrl+G), MainWindow.Goto.cs (compare-goto-20261205)
        search.Items.Add(Item("_Cross Reference (selected address)", () =>
        {
            var a = _view.SelectedAddress;
            if (!string.IsNullOrWhiteSpace(a)) ShowCrossReference(a!);
            else _status.Text = "Select an address in the ladder first.";
        }));
        return search;
    }

    internal FindReplaceWindow ShowFindReplace(bool replace)
    {
        var w = FindWindow;
        if (w is null)
        {
            w = new FindReplaceWindow(() => _doc is null ? null : VisibleProgram, () => _file, CaretForFind,
                h => JumpToRung(h.File, h.Rung, Math.Max(0, h.Instruction), string.IsNullOrEmpty(h.Address) ? null : h.Address.Split(' ')[0],
                    string.IsNullOrEmpty(h.Mnemonic) ? null : h.Mnemonic),
                ApplyReplaceAsync, replace);
            ShowChild(w);
        }
        w.Title = replace ? "Replace" : "Find";
        if (!string.IsNullOrWhiteSpace(_view.SelectedAddress) && string.IsNullOrWhiteSpace(w.FindBox.Text)) w.FindBox.Text = _view.SelectedAddress;
        w.Activate();
        if (replace) w.ReplaceBox.Focus(); else w.FindBox.Focus();
        return w;
    }

    void FindNextFromMenu()
    {
        var w = FindWindow;
        if (w is null || string.IsNullOrWhiteSpace(w.FindBox.Text)) { ShowFindReplace(false); return; }
        w.FindNext();
    }

    (int, int, int) CaretForFind()
    {
        int ins = -1;
        var f = _doc is null ? null : VisibleProgram.FindFile(_file);
        if (f is not null && _view.SelectedRung >= 0 && _view.SelectedRung < f.Rungs.Count && _view.SelectedElement is Instruction si)
            ins = RungRules.InsIndex(f.Rungs[_view.SelectedRung].Elements, si);
        return (_file, _view.SelectedRung, ins);
    }

    /// <summary>Apply a checked Replace plan. Null when applied, else why not (nothing changed).</summary>
    internal async Task<string?> ApplyReplaceAsync(ReplacePlan plan)
    {
        if (_doc is null) return "Open a project first.";
        if (_monitor.IsOnline) return "Replace works offline only. Go offline, replace, then download (online replace is not built).";
        if (FindReplace.IsRss(_doc.Program)) return FindReplace.RssRefusal;
        if (!await FinishEdit("Replace changes rungs.")) return "Replace cancelled: a rung edit is still open.";
        try
        {
            int n = FindReplace.Apply(_doc, plan);
            RefreshCanvas(true);
            _status.Text = $"Replaced {n} operand(s): {plan.From} with {plan.To}. Undo reverts it in one step.";
            return null;
        }
        catch (InvalidOperationException ex) { return ex.Message; }
    }

    // ---------------- Force List (all installed forces, one table) ----------------

    internal MenuItem ForceListMenuItem() => Item("Force _List...", () => { if (_doc is not null) ShowChild(new ForceListWindow(this)); });

    internal sealed class ForceListWindow : Window
    {
        readonly MainWindow _m;
        readonly TextBlock _status = new() { Margin = new Thickness(10, 8), TextWrapping = TextWrapping.Wrap };
        readonly StackPanel _rows = new();
        internal List<ForceListEntry> Shown { get; private set; } = new();

        public ForceListWindow(MainWindow m)
        {
            _m = m;
            Title = "Force List";
            Width = 640; Height = 420; MinWidth = 480; MinHeight = 240;
            FontFamily = StudioUi.Sans; Background = StudioUi.RegionBrush; Foreground = StudioUi.TextBrush; ShowInTaskbar = false;
            var refresh = new Button { Content = "Refresh", MinWidth = 90 };
            refresh.Click += (_, _) => Fill();
            var removeAll = new Button { Content = "Remove All...", MinWidth = 110 };
            removeAll.Click += async (_, _) => await RemoveAllAsync();
            var close = new Button { Content = "Close", MinWidth = 80 };
            close.Click += (_, _) => Close();
            var note = new TextBlock
            {
                Text = "Offline: the project's force table. Online: the processor's slot 0 force table as read over 0F A2. "
                    + "Enable/Disable Forces are greyed on the MicroLogix 1100/1400. Slot 0 I and O forces were bench verified on the MicroLogix 1400 (.251, 4 Dec 2026; force table and S2 only, no output wired). "
                    + "Expansion-slot forces are refused online and labelled \"" + ForceList.EmulatorOnly + "\". Important: " + ForceTable.HelpWarning,
                FontSize = 11, Foreground = StudioUi.MutedBrush, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(10, 0, 10, 6),
            };
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(10, 6), Children = { refresh, removeAll, close } };
            var root = new DockPanel();
            DockPanel.SetDock(_status, Dock.Top); DockPanel.SetDock(note, Dock.Top); DockPanel.SetDock(buttons, Dock.Bottom);
            root.Children.Add(_status); root.Children.Add(note); root.Children.Add(buttons);
            root.Children.Add(new Border { BorderBrush = StudioUi.LineBrush, BorderThickness = new Thickness(1), Margin = new Thickness(10, 0, 10, 6), Background = StudioUi.CardBrush, Child = new ScrollViewer { Content = _rows } });
            Content = root;
            Opened += (_, _) => Fill();
        }

        internal void Fill()
        {
            if (_m._doc is null) return;
            bool online = _m._monitor.IsOnline;
            Shown = online ? ForceList.Processor(_m.PlcForceTable) : ForceList.Project(_m._doc.Program);
            bool installed = online ? (_m._monitor.Live?.ForcesInstalled ?? Shown.Count > 0) : Shown.Count > 0;
            bool enabled = online && _m._monitor.Live is { } l ? (l.ForcesEnabled ?? installed) : installed;
            _status.Text = ForceTable.StatusLine(enabled, installed, online)
                + (online && _m.PlcForceTable is null ? " (processor force table not read yet" + (_m.PlcForcesError is { } e ? ": " + e : "") + ")" : "")
                + ". " + Shown.Count + " forced bit(s).";
            _rows.Children.Clear();
            foreach (var r in Shown)
            {
                var t = new TextBlock { Text = $"{r.Address,-14} {ForceList.StateText(r.State),-11} {r.Source,-10} {r.Verification}", FontFamily = StudioUi.Mono, Margin = new Thickness(6, 2) };
                var hit = r;
                t.PointerPressed += (_, _) => _m.ShowCrossReference(hit.Address);
                ToolTip.SetTip(t, "Click for Cross Reference of " + r.Address);
                _rows.Children.Add(t);
            }
            if (Shown.Count == 0) _rows.Children.Add(new TextBlock { Text = "No Forces", Margin = new Thickness(6, 4) });
        }

        async Task RemoveAllAsync()
        {
            if (_m._doc is null) return;
            if (_m._monitor.IsOnline) { await _m._writes.RemoveAllForcesOnline(this, _m._monitor); Fill(); return; }
            if (!ForceTable.AnyInstalled(_m._doc.Program)) { Fill(); return; }
            if (await Ui.Ask(this, "Remove All", "Remove every force from the project's force table? (Undo restores them.)", "Remove All", "Cancel") != "Remove All") return;
            _m._doc.Edit("Remove All Forces", ForceTable.RemoveAll);
            Fill();
        }
    }
}
