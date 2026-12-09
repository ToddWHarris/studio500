// Copyright (c) Bartlow Enterprises. All rights reserved.
// Tree, issues panel, data / S2 / Force windows, and Setup launch for the Avalonia editor.
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Controls.Templates;
using Avalonia.Media;
using Avalonia.LogicalTree;
using Avalonia.VisualTree;
using Avalonia.Threading;
using Avalonia.Styling;
using Studio500.Ladder;
using Studio500.Core.Plc;

namespace Studio500.Desktop;

public sealed partial class MainWindow
{
    readonly TreeView _tree = new() { Width = 260 };
    readonly ListBox _issues = new() { FontFamily = Ui.Mono, FontSize = 12, MinHeight = 80 };
    readonly Grid _issuesHost = new();
    readonly List<Window> _children = new();
    bool _suppressTree;
    bool _demoWindows;
    bool _demoDataEdit;
    RowDefinition? _issuesRow;
    NodeItem? _pendingTreeSelect;
    DispatcherTimer? _treeReadyTimer;
    int _treeReadyTries;

    sealed class NodeItem
    {
        public string Header { get; set; } = "";
        public string Kind { get; set; } = "";
        public string? Key { get; set; }
        public int Number { get; set; }
        public bool Enabled { get; set; } = true;
        public IBrush? Color { get; set; }
        public string? Tip { get; set; }
        public List<NodeItem> Children { get; } = new();
    }

    /// <summary>Verify Results tree node: Errors &gt; Program Files &gt; File n &gt; "Rung 4 Ins 2: ERROR: ..." (RSLogix capture o1).</summary>
    sealed class VerifyNode
    {
        public required string Header { get; init; }
        public List<VerifyNode> Children { get; } = new();
        public VerifyIssue? Issue { get; init; }
        public override string ToString() => Header;
    }

    readonly TreeView _verifyTree = new() { FontSize = 12 };

    sealed class IssueRow
    {
        public VerifyIssue? Issue { get; init; }
        public required string Text { get; init; }
        public IBrush? Color { get; init; }
        public string SeverityLabel { get; init; } = "Info";
        public string FileText { get; init; } = "";
        public string RungText { get; init; } = "";
        public string Message { get; init; } = "";
        public override string ToString() => Text;
    }

    Control BuildShell(Control canvas)
    {
        _tree.ItemTemplate = new FuncTreeDataTemplate<NodeItem>(
            (n, _) =>
            {
                if (n.Kind is "folder")
                {
                    var ft = new TextBlock
                    {
                        Text = n.Header.ToUpperInvariant(),
                        FontSize = 10.5,
                        FontWeight = FontWeight.Bold,
                        Foreground = StudioUi.MutedBrush,
                        Margin = new Thickness(0, 8, 0, 2)
                    };
                    if (n.Header == "Program Files")
                    {
                        var nw = new MenuItem { Header = "New..." };   // help 209022 Create Program File
                        nw.Click += async (_, _) =>
                        {
                            if (_doc is null) return;
                            if (_monitor.IsOnline) { await MessageBox("Create Program File", "Create Program File is offline only in Logic."); return; }
                            await new CreateProgramFileWindow(_doc).ShowDialog(this);
                            BuildTree();
                        };
                        ft.ContextMenu = new ContextMenu { ItemsSource = new[] { nw } };
                    }
                    return ft;
                }
                if (n.Kind is "root")
                {
                    var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
                    var name = n.Header;
                    var bits = name.Split(new[] { "  " }, 2, StringSplitOptions.None);
                    row.Children.Add(new TextBlock { Text = bits[0], FontWeight = FontWeight.SemiBold, FontSize = 13, Foreground = StudioUi.TextBrush });
                    if (bits.Length > 1)
                        row.Children.Add(new TextBlock { Text = bits[1], FontSize = 11, Foreground = StudioUi.MutedBrush, VerticalAlignment = VerticalAlignment.Center });
                    return row;
                }
                var tb = new TextBlock
                {
                    Text = n.Header,
                    FontSize = 12.5,
                    Foreground = n.Color ?? StudioUi.TextBrush,
                    Opacity = n.Enabled ? 1 : 0.7,
                    FontStyle = n.Kind == "note" || n.Kind == "deferred" ? FontStyle.Italic : FontStyle.Normal
                };
                if (!string.IsNullOrWhiteSpace(n.Tip)) ToolTip.SetTip(tb, n.Tip);
                if (n.Kind == "lad")
                {
                    // RSLogix help 215096 (right-click > Rename) and 208629 (Properties). Offline only.
                    var rn = new MenuItem { Header = "Rename" };
                    rn.Click += (_, _) => ShowProgramFileProps(n.Number, renameOnly: true);
                    var pr = new MenuItem { Header = "Properties" };
                    pr.Click += (_, _) => ShowProgramFileProps(n.Number, renameOnly: false);
                    tb.ContextMenu = new ContextMenu { ItemsSource = new[] { rn, pr } };
                }
                else if (n.Kind == "data" && n.Key is { } dk)
                {
                    var pr = new MenuItem { Header = "Properties" };   // help 199345: right-click the data file, Properties
                    pr.Click += (_, _) => ShowDataProperties(dk);
                    tb.ContextMenu = new ContextMenu { ItemsSource = new[] { pr } };
                }
                return tb;
            },
            n => n.Children);
        _tree.SelectionChanged += OnTreeSelection;
        _tree.DoubleTapped += (_, _) => OpenSelectedNode();
        _tree.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter) { OpenSelectedNode(); e.Handled = true; }
        };

        _issues.DoubleTapped += (_, _) => JumpToIssue();
        _issues.Background = Brushes.Transparent;
        _issues.ItemTemplate = new FuncDataTemplate<IssueRow>((row, _) =>
        {
            if (row is null) return new TextBlock();
            var badge = new Border
            {
                Height = 18,
                MinWidth = 52,
                CornerRadius = new CornerRadius(999),
                Padding = new Thickness(7, 0),
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Top,
                Child = new TextBlock
                {
                    Text = row.SeverityLabel,
                    FontSize = 10.5,
                    FontWeight = FontWeight.Bold,
                    VerticalAlignment = VerticalAlignment.Center,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    Foreground = row.SeverityLabel is "OK" or "Warning" or "Error"
                        ? (row.SeverityLabel == "OK" ? StudioUi.OkBrush : row.SeverityLabel == "Error" ? StudioUi.DangerBrush : StudioUi.AmberTextBrush)
                        : StudioUi.InfoBrush
                },
                Background = row.SeverityLabel == "OK" ? StudioUi.OkBgBrush
                    : row.SeverityLabel == "Error" ? StudioUi.DangerBgBrush
                    : row.SeverityLabel == "Warning" ? StudioUi.AmberBgBrush
                    : StudioUi.InfoBgBrush
            };
            var grid = new Grid
            {
                ColumnDefinitions = ColumnDefinitions.Parse("72,48,56,*"),
                Margin = new Thickness(4, 2)
            };
            grid.Children.Add(badge);
            var f = new TextBlock { Text = row.FileText, FontFamily = StudioUi.Mono, FontSize = 12, Foreground = StudioUi.TextBrush, VerticalAlignment = VerticalAlignment.Center };
            var rno = new TextBlock { Text = row.RungText, FontFamily = StudioUi.Mono, FontSize = 12, Foreground = StudioUi.TextBrush, VerticalAlignment = VerticalAlignment.Center };
            var msg = new TextBlock { Text = row.Message, FontSize = 12, Foreground = StudioUi.TextBrush, TextWrapping = TextWrapping.Wrap };
            Grid.SetColumn(f, 1); grid.Children.Add(f);
            Grid.SetColumn(rno, 2); grid.Children.Add(rno);
            Grid.SetColumn(msg, 3); grid.Children.Add(msg);
            return grid;
        }, true);

        var issueHead = StudioUi.SectionLabel("Results");
        issueHead.Margin = new Thickness(12, 6, 12, 0);
        var issueCols = new Grid
        {
            ColumnDefinitions = ColumnDefinitions.Parse("72,48,56,*"),
            Margin = new Thickness(16, 0, 12, 2)
        };
        void Col(int i, string h)
        {
            var tb = new TextBlock { Text = h.ToUpperInvariant(), FontSize = 10.5, FontWeight = FontWeight.SemiBold, Foreground = StudioUi.MutedBrush };
            Grid.SetColumn(tb, i);
            issueCols.Children.Add(tb);
        }
        Col(0, "Severity"); Col(1, "File"); Col(2, "Rung"); Col(3, "Message");
        var issuePanelInner = new DockPanel();
        DockPanel.SetDock(issueHead, Dock.Top);
        DockPanel.SetDock(issueCols, Dock.Top);
        issuePanelInner.Children.Add(issueHead);
        issuePanelInner.Children.Add(issueCols);
        issuePanelInner.Children.Add(_issues);
        // Docked results pane with RSLogix's two tabs (RSLogix capture o1). Verify Results: the RSLogix
        // error tree, then Logic's own list (warnings, notes) below it. Search Results: Logic has no search list yet.
        _verifyTree.ItemTemplate = new FuncTreeDataTemplate<VerifyNode>((n, _) => new TextBlock
        {
            Text = n.Header, FontSize = 12,
            Foreground = n.Issue is not null ? StudioUi.DangerBrush : StudioUi.TextBrush
        }, n => n.Children);
        _verifyTree.DoubleTapped += (_, _) => { if (_verifyTree.SelectedItem is VerifyNode { Issue: { } vi }) JumpTo(vi); };
        var verifyDock = new DockPanel();
        DockPanel.SetDock(_verifyTree, Dock.Top);
        verifyDock.Children.Add(_verifyTree);
        verifyDock.Children.Add(issuePanelInner);
        var tabs = new TabControl
        {
            TabStripPlacement = Dock.Bottom,
            ItemsSource = new[]
            {
                new TabItem { Header = "Verify Results", FontSize = 12, Content = new ScrollViewer { Content = verifyDock } },
                new TabItem { Header = "Search Results", FontSize = 12, Content = new TextBlock { Text = "No search results. (Logic has no Search Results list yet.)", Margin = new Thickness(12), Foreground = StudioUi.MutedBrush } }
            }
        };
        var issuePanel = StudioUi.CardPanel(tabs);

        var mid = new Grid();
        mid.RowDefinitions.Add(new RowDefinition(1, GridUnitType.Star));
        mid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
        _issuesRow = new RowDefinition(140, GridUnitType.Pixel);
        mid.RowDefinitions.Add(_issuesRow);
        var canvasCard = StudioUi.CardPanel(canvas);
        Grid.SetRow(canvasCard, 0);
        mid.Children.Add(canvasCard);
        var splitH = new GridSplitter
        {
            Height = 8,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Center,
            Background = Brushes.Transparent
        };
        Grid.SetRow(splitH, 1);
        mid.Children.Add(splitH);
        Grid.SetRow(issuePanel, 2);
        mid.Children.Add(issuePanel);

        var split = new Grid { Margin = new Thickness(8, 8, 8, 8) };
        split.ColumnDefinitions.Add(new ColumnDefinition(248, GridUnitType.Pixel));
        split.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Auto));
        split.ColumnDefinitions.Add(new ColumnDefinition(1, GridUnitType.Star));
        var left = new DockPanel();
        var leftHead = StudioUi.SectionLabel("Project");
        leftHead.Margin = new Thickness(12, 8, 12, 4);
        DockPanel.SetDock(leftHead, Dock.Top);
        _tree.Background = Brushes.Transparent;
        left.Children.Add(leftHead);
        left.Children.Add(_tree);
        var leftCard = StudioUi.CardPanel(left);
        split.Children.Add(leftCard);
        var splitV = new GridSplitter
        {
            Width = 8,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Stretch,
            Background = Brushes.Transparent
        };
        Grid.SetColumn(splitV, 1);
        split.Children.Add(splitV);
        Grid.SetColumn(mid, 2);
        split.Children.Add(mid);
        return split;
    }

    void SetResultsVisible(bool on)
    {
        if (_issuesRow is null) return;
        _issuesRow.Height = on ? new GridLength(140) : new GridLength(0);
        _issuesRow.MinHeight = on ? 60 : 0;
    }

    void BuildTree()
    {
        _suppressTree = true;
        if (_doc is null) { _tree.ItemsSource = null; _suppressTree = false; return; }
        var p = _doc.Program;
        var procText = p.Processor ?? (InstructionSets.ProcessorOf(p) is { } pr ? $"{pr} ({InstructionSets.ProcessorSource(p)})" : "processor unknown");
        var root = new NodeItem { Header = $"{p.Name ?? "(no name)"}  {procText}", Kind = "root" };

        // Logic 1.6.3: node order and labels from ProjectTreeLayout (RSLogix capture 4:08 PM, cleared-PLC upload).
        NodeItem? sel = null;
        NodeItem Map(TreeSpec t)
        {
            var n = new NodeItem { Header = t.Header, Kind = t.Display ? "deferred" : t.Kind, Number = t.Number ?? 0, Key = t.Key };
            if (t.Display) { n.Enabled = false; n.Color = StudioUi.MutedBrush; n.Tip = "Not yet supported"; }
            switch (t.Kind)
            {
                case "status": n.Tip = "S2 STATUS file."; break;
                case "funcFiles": n.Kind = "deferred"; n.Enabled = false; n.Color = StudioUi.MutedBrush; n.Tip = "Function Files are not in this editor yet."; break;
                case "chanCfg": n.Tip = "Channel 1 Ethernet and Channel 0 serial (documented fields only)."; break;
                case "ioCfg": n.Tip = "Expansion modules and Current Cards Available (cited 1762 catalog)."; break;
                case "lad":
                    var nm = ProgramFileProperties.Name(p, t.Number!.Value);
                    var lf = p.FindFile(t.Number.Value);
                    n.Tip = $"Program file {t.Number}" + (string.IsNullOrWhiteSpace(nm) ? "" : "  " + nm) + $", {lf?.Rungs.Count ?? 0} rungs. Right-click for Rename or Properties (offline).";
                    if (t.Number == _file) sel = n;
                    break;
                case "data":
                    var df = p.Data[t.Key!];
                    n.Tip = $"Data file {df.Key}, {df.ElementCount} element(s).";
                    break;
                case "forceO": n.Tip = "Output force file (view only). Applying a force is not built yet."; break;
                case "forceI": n.Tip = "Input force file (view only). Applying a force is not built yet."; break;
            }
            foreach (var c in t.Children) n.Children.Add(Map(c));
            return n;
        }
        var spec = ProjectTreeLayout.Build(p);
        foreach (var c in spec.Children) root.Children.Add(Map(c));
        if (p.SourceKind == ProgramSourceKind.Slc && root.Children.FirstOrDefault(x => x.Header == "Data Files") is { } dataNode)
            dataNode.Children.Add(new NodeItem { Header = "O, I, S: not in the .SLC DATA sections", Kind = "note", Enabled = false, Color = StudioUi.MutedBrush, Tip = "O, I, and S are not in this .SLC DATA section; they appear when an upload image is open." });

        _tree.ItemsSource = new[] { root };
        _pendingTreeSelect = sel;
        // Do not rely on SelectedItem before the folder containers exist. First launch
        // (especially light) often builds the tree during Opened, before layout has
        // realized Controller / Program files / Data files / Force Files.
        _tree.SelectedItem = null;
        _suppressTree = false;
        ScheduleTreeReady();
    }

    void ScheduleTreeReady()
    {
        _treeReadyTries = 0;
        _treeReadyTimer?.Stop();
        _treeReadyTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(16) };
        _treeReadyTimer.Tick += (_, _) =>
        {
            _treeReadyTries++;
            if (ApplyTreeExpandAndSelect() || _treeReadyTries >= 40)
                _treeReadyTimer.Stop();
        };
        _treeReadyTimer.Start();
        Dispatcher.UIThread.Post(() => ApplyTreeExpandAndSelect(), DispatcherPriority.Loaded);
        Dispatcher.UIThread.Post(() => ApplyTreeExpandAndSelect(), DispatcherPriority.Render);
        Dispatcher.UIThread.Post(() => ApplyTreeExpandAndSelect(), DispatcherPriority.Background);
    }

    bool ApplyTreeExpandAndSelect()
    {
        if (_tree.ItemsSource is null) return false;
        var items = TreeItems();
        if (items.Count == 0) return false;

        foreach (var tvi in items)
        {
            if (tvi.DataContext is NodeItem { Kind: "root" or "folder" })
                tvi.IsExpanded = true;
            else if (tvi.ItemCount > 0)
                tvi.IsExpanded = true;
        }

        // Expanding creates child containers on the next pass; look again.
        items = TreeItems();
        int foldersOpen = items.Count(t => t.IsExpanded && t.DataContext is NodeItem { Kind: "folder" });
        TreeViewItem? lad = items.FirstOrDefault(t =>
            t.DataContext is NodeItem n && n.Kind == "lad" && n.Number == _file);
        if (lad is null && _pendingTreeSelect is not null)
        {
            lad = FindContainer(_tree, _pendingTreeSelect);
            if (lad is null)
            {
                _suppressTree = true;
                _tree.SelectedItem = _pendingTreeSelect;
                _suppressTree = false;
                items = TreeItems();
                lad = items.FirstOrDefault(t =>
                    t.DataContext is NodeItem n && n.Kind == "lad" && n.Number == _file)
                    ?? FindContainer(_tree, _pendingTreeSelect);
            }
        }

        if (lad is not null)
        {
            _suppressTree = true;
            foreach (var tvi in TreeItems())
                if (!ReferenceEquals(tvi, lad)) tvi.IsSelected = false;
            lad.IsSelected = true;
            _tree.SelectedItem = lad.DataContext;
            lad.BringIntoView();
            _suppressTree = false;
        }

        bool foldersReady = foldersOpen >= 4;
        bool ladReady = _tree.SelectedItem is NodeItem { Kind: "lad", Number: var n } && n == _file;
        return foldersReady && ladReady;
    }

    List<TreeViewItem> TreeItems()
    {
        var fromLogical = _tree.GetLogicalDescendants().OfType<TreeViewItem>();
        var fromVisual = _tree.GetVisualDescendants().OfType<TreeViewItem>();
        return fromLogical.Concat(fromVisual).Distinct().ToList();
    }

    static TreeViewItem? FindContainer(ItemsControl parent, object item)
    {
        if (parent.ContainerFromItem(item) is TreeViewItem direct)
            return direct;
        foreach (var child in parent.GetLogicalChildren().OfType<TreeViewItem>())
        {
            var found = FindContainer(child, item);
            if (found is not null) return found;
        }
        // Also walk realized item containers when GetLogicalChildren is empty.
        if (parent.Items is not null)
        {
            foreach (var childItem in parent.Items)
            {
                if (childItem is null || ReferenceEquals(childItem, item))
                    continue;
                if (parent.ContainerFromItem(childItem) is TreeViewItem tvi)
                {
                    var found = FindContainer(tvi, item);
                    if (found is not null) return found;
                }
            }
        }
        return null;
    }

    void OnTreeSelection(object? sender, SelectionChangedEventArgs e)
    {
        if (_suppressTree) return;
        if (_tree.SelectedItem is NodeItem { Kind: "lad", Number: var n } && n != _file)
        {
            _file = n;
            RefreshCanvas(true);
            FillIssues(false);
        }
    }

    void OpenSelectedNode()
    {
        if (_doc is null || _tree.SelectedItem is not NodeItem n) return;
        switch (n.Kind)
        {
            case "lad":
                if (n.Number != _file) { _file = n.Number; RefreshCanvas(true); FillIssues(false); }
                break;
            case "data" when n.Key is { } key:
                OpenDataWindow(key, false);
                break;
            case "status":
                OpenDataWindow("S2", false);
                break;
            case "forceO":
                ShowChild(NewForceWindow('O'));
                break;
            case "forceI":
                ShowChild(NewForceWindow('I'));
                break;
            case "ctrlProps":
                ShowControllerProperties();
                break;
            case "chanCfg":
                ShowProcessorChannelConfig();
                break;
            case "ioCfg":
                ShowIoConfiguration();
                break;
        }
    }

    /// <summary>Force table window (item 9): offline entry edits the project; online Force ON and Remove All use the captured frames (1.6.4).</summary>
    ForceFileWindow NewForceWindow(char io) => new(_doc!, io, LiveOrNull)
    {
        CanEngineer = () => true,   // Logic 1.7.8: no editor login; the write switch still applies
        OnlineForceAction = name => _writes.ForcesUnavailable(this, name),
        OnlineDisable = () => _writes.DisableForcesOnline(this, _monitor),
        OnlineForce = (io, slot, word, bit, typed) => _writes.ForceOnline(this, _monitor, io, slot, word, bit, typed),
        OnlineRemoveAll = () => _writes.RemoveAllForcesOnline(this, _monitor),
        PlcForceTable = PlcForceTable,
        PlcForcesError = PlcForcesError,
    };

    void OpenDataWindow(string key, bool newWindow)
    {
        if (_doc is null) return;
        if (!newWindow)
        {
            var open = _children.FirstOrDefault(c => c.IsVisible && ((c is DataFileWindow d && d.Key == key) || (c is StatusFileWindow && key == "S2")));
            if (open is not null) { open.Show(); open.Activate(); return; }
        }
        if (key == "S2") ShowChild(new StatusFileWindow(_doc, LiveOrNull) { CrossReferenceRequested = a => ShowCrossReference(a) });
        else
        {
            var dw = new DataFileWindow(_doc, key) { Online = LiveOrNull is not null, Live = LiveOrNull, CrossReferenceRequested = a => ShowCrossReference(a),
                LocalEmulator = () => Studio500.Core.Plc.ConfirmPolicy.IsLocalEmulator(_writes.TargetIp(_monitor), _writes.TargetPort(_monitor), _monitor.Identity) };
            dw.Refresh();
            // Item 14: online cell edits and Toggle Bit use the existing 0xAB/0xAA path, no login (Logic 1.7.8), the write switch checks here
            // (the core write switch also needs a login, a whitelist off the bench, and a confirm).
            dw.PlcWriteAsync = async (addr, val) =>
            {
                await _writes.WriteData(dw, _monitor, addr, val, _doc?.Program, _monitor.Live);
            };
            ShowChild(dw);
        }
    }

    void ShowChild(Window w)
    {
        // A Cross Reference window folded into its status bar tab is hidden, not closed: keep it so it can come back and so
        // CloseChildWindows still closes it when Logic closes (no hidden windows left behind).
        _children.RemoveAll(c => !c.IsVisible && c != w && c is not CrossReferenceWindow { IsCollapsed: true });
        int k = _children.Count;
        w.WindowStartupLocation = WindowStartupLocation.Manual;
        w.Position = new PixelPoint(Position.X + 240 + 28 * k, Position.Y + 90 + 28 * k);
        w.Closed += (_, _) => _children.Remove(w);
        _children.Add(w);
        w.Show(this);
    }

    void CloseChildWindows()
    {
        foreach (var c in _children.ToList()) c.Close();
        _children.Clear();
    }

    async void ShowProgramFileProps(int file, bool renameOnly)
    {
        if (_doc is null) return;
        var d = new ProgramFilePropertiesWindow(_doc, file, _monitor.IsOnline, renameOnly);
        await d.ShowDialog(this);
        BuildTree();
    }

    async void ShowDataProperties(string? key = null)
    {
        if (_doc is null) return;
        key ??= (_tree.SelectedItem as NodeItem)?.Kind == "data" ? (string?)((NodeItem)_tree.SelectedItem!).Key : null;
        if (key is null)
        {
            await MessageBox("Data File Properties", "Select a data file in the tree first.");
            return;
        }
        if (!_doc.Program.Data.ContainsKey(key))
        {
            await MessageBox("Data File Properties", key + " is not in this program.");
            return;
        }
        var d = new DataFilePropertiesWindow(_doc, key, _monitor.IsOnline);
        await d.ShowDialog(this);
        BuildTree();
    }

    async void ShowProcessorChannelConfig()
    {
        if (_doc is null) return;
        var family = InstructionSets.ProcessorOf(_doc.Program) ?? _doc.Program.ChannelConfig?.Family ?? "ML1100";
        ChannelConfig? display = null;
        string? err = null;
        if (_monitor.IsOnline && _monitor.ViaRsLinx)
            err = "Channel config is not read on the RSLinx Classic path (Studio 500 does not contact the PLC itself).";
        else if (_monitor.IsOnline)
        {
            var host = _writes.TargetIp(_monitor);
            var port = _writes.TargetPort(_monitor);
            try
            {
                var read = await System.Threading.Tasks.Task.Run(() => PlcImageBackup.ReadChannelFiles(host, port));
                display = ChannelConfigImage.FromImage(read.T47, read.T49, family, ChannelConfigSource.Processor, host + ":" + port, DateTime.Now);
            }
            catch (Exception ex)
            {
                err = "Could not read channel config from the processor: " + ex.Message + ".";
            }
        }
        if (display is null)
        {
            var folder = _doc.Program.UploadSourceFolder
                ?? (_doc.Program.SourceKind == ProgramSourceKind.BinaryUpload ? _doc.Program.Source : null);
            display = ChannelConfigImage.TryFromUploadFolder(folder, family)
                ?? (_doc.Program.ChannelConfig is { ImageIpv4Decoded: true } existing ? existing : null)
                ?? ChannelConfig.OfflineDefaults(family.Contains("1400", StringComparison.OrdinalIgnoreCase) ? "ML1400" : "ML1100");
            if (!string.IsNullOrWhiteSpace(err))
            {
                display = display.Clone();
                display.SourceHeader = err + " " + (string.IsNullOrWhiteSpace(display.SourceHeader) ? ChannelConfigImage.Header(display.Source, "", display.SourceTime, display) : display.SourceHeader);
            }
        }
        var w = new ChannelConfigurationWindow(_doc, display);
        if (IsVisible) await w.ShowDialog(this); else w.Show();
    }

    async void ShowIoConfiguration()
    {
        if (_doc is null) return;
        try
        {
            var w = new IoConfigurationWindow(_doc);
            if (IsVisible) await w.ShowDialog(this); else w.Show();
            BuildTree();
        }
        catch (Exception ex)
        {
            await MessageBox("I/O Configuration", "Could not open I/O Configuration: " + ex.Message + ".");
        }
    }

    async void ShowControllerProperties()
    {
        if (_doc is null) return;
        try
        {
            var w = new ControllerPropertiesWindow(_doc, _monitor.IsOnline ? _monitor.Identity : _monitor.LastIdentity, _monitor.IsOnline);
            if (IsVisible) await w.ShowDialog(this); else w.Show();
            BuildTree();
        }
        catch (Exception ex)
        {
            await MessageBox("Controller Properties", "Could not open Controller Properties: " + ex.Message + ".");
        }
    }

    void FillIssues(bool showStatus)
    {
        _issues.Items.Clear();
        if (_doc is null) return;
        var list = ProgramVerifier.Verify(VisibleProgram, _doc.BinaryMap);
        void Add(string sev, string file, string rung, string message, IBrush color, VerifyIssue? issue)
        {
            var row = new IssueRow
            {
                Text = sev + "  " + file + "  " + rung + "  " + message,
                Color = color,
                Issue = issue,
                SeverityLabel = sev,
                FileText = file,
                RungText = rung,
                Message = message
            };
            _issues.Items.Add(row);
        }
        if (list.All(i => i.Severity != Severity.Error))
        {
            var ok = "Verify: 0 errors, " + list.Count(i => i.Severity == Severity.Warning) + " warning(s). Every rung serializes to SLC text." +
                     (_doc.BinaryMap is null ? "" : " Binary check uses " + _doc.BinaryMapSource);
            Add("OK", "", "", ok, StudioUi.OkBrush, null);
        }
        foreach (var i in list)
        {
            var sev = i.Severity switch { Severity.Error => "Error", Severity.Warning => "Warning", _ => "Info" };
            var color = i.Severity switch { Severity.Error => StudioUi.DangerBrush, Severity.Warning => StudioUi.AmberTextBrush, _ => StudioUi.InfoBrush };
            Add(sev, i.File?.ToString() ?? "", i.Rung?.ToString("0000") ?? "", i.Message, color, i);
        }
        FillVerifyTree(list);
        if (showStatus)
            _status.Text = list.Any(i => i.Severity == Severity.Error)
                ? $"Verify: {list.Count(i => i.Severity == Severity.Error)} error(s), {list.Count(i => i.Severity == Severity.Warning)} warning(s)"
                : DownloadPrompts.VerifyNoErrors;
    }

    void FillVerifyTree(List<VerifyIssue> list)
    {
        var errs = list.Where(i => i.Severity == Severity.Error).ToList();
        var roots = new List<VerifyNode>();
        if (errs.Count > 0)
        {
            var root = new VerifyNode { Header = "Errors" };
            var pf = new VerifyNode { Header = "Program Files" };
            foreach (var g in errs.Where(i => i.File is not null).GroupBy(i => i.File!.Value).OrderBy(g => g.Key))
            {
                var fn = new VerifyNode { Header = "File " + g.Key };
                foreach (var i in g.OrderBy(i => i.Rung ?? -1)) fn.Children.Add(new VerifyNode { Header = i.TreeText, Issue = i });
                pf.Children.Add(fn);
            }
            if (pf.Children.Count > 0) root.Children.Add(pf);
            foreach (var i in errs.Where(i => i.File is null)) root.Children.Add(new VerifyNode { Header = i.TreeText, Issue = i });
            roots.Add(root);
        }
        _verifyTree.ItemsSource = roots;
        foreach (var c in _verifyTree.GetLogicalDescendants().OfType<TreeViewItem>()) c.IsExpanded = true;
        Dispatcher.UIThread.Post(() => { foreach (var c in _verifyTree.GetLogicalDescendants().OfType<TreeViewItem>()) c.IsExpanded = true; });
        // 'e' markers and the black outline on the out-of-position instruction (item 11 o1) for the open file.
        var errEls = new HashSet<LadderElement>(ReferenceEqualityComparer.Instance);
        var errRungs = new HashSet<int>();
        var vf = _doc is null ? null : VisibleProgram.FindFile(_file);
        foreach (var i in errs.Where(i => i.File == _file && i.Rung is int))
        {
            errRungs.Add(i.Rung!.Value);
            if (i.Message == RungRules.InvalidOutputPosition && vf is not null && i.Rung < vf.Rungs.Count
                && RungRules.CheckOutputs(vf.Rungs[i.Rung!.Value].Elements).Offending is { } off) errEls.Add(off);
        }
        _view.ErrorRungs = errRungs;
        _view.ErrorElements = errEls;
        _view.InvalidateVisual();
    }

    void JumpTo(VerifyIssue vi)
    {
        if (vi.File is int f && f != _file)
        {
            _file = f;
            BuildTree();
            RefreshCanvas(true);
        }
        if (vi.Rung is not int r) return;
        LadderElement? el = null;
        var pf = VisibleProgram.FindFile(_file);
        if (vi.Ins is int ins && pf is not null && r < pf.Rungs.Count)
            el = ProgramVerifier.Walk(pf.Rungs[r].Elements).Select(x => x.Ins).ElementAtOrDefault(ins);
        _view.Select(r, el);
    }

    void JumpToIssue()
    {
        if (_issues.SelectedItem is not IssueRow { Issue: { File: not null } vi }) return;
        JumpTo(vi);
    }

    /// <summary>Logic 1.7.3: Tools > Machine Sim... (the owner's retest step 47: no direct way to open Machine Sim).</summary>
    internal const string MachineSimMenuHeader = "Machine _Sim...";

    /// <summary>
    /// Open Machine Sim in this Logic process for the open program as saved on disk: the station's .s5s beside it
    /// (else a new sim), its -io-config.json when present, and catalog 1766-L32BWA for a 1766 program. With no program
    /// open, or an unsaved one, Machine Sim opens with no ladder. Unsaved rung edits are not seen until saved.
    /// </summary>
    async Task OpenMachineSim()
    {
        try
        {
            var path = _doc?.CurrentPath;
            if (path is not null && !File.Exists(path)) path = null;
            string? io = path is null ? null : Studio500.Core.Studio.SimStationFiles.IoConfigPath(path);
            string? cat = path is not null && Studio500.Core.Studio.HmiLaunch.LooksLike1766(path) ? "1766-L32BWA" : null;
            var w = MachineSimLaunch.Create(null, cat, io, path);
            // Operator Station: 17651 for a 1766 program (the station emulator), else Machine Sim's default 17631.
            if (cat is not null && w is MachineSimWindow msw && Studio500.Core.Plc.EmulatorProgramLoad.AdminPortForEnip(Studio500.Core.Studio.HmiLaunch.Station1400EnipPort) is int ap)
                msw.StationAdminPort = ap;
            w.Show();
        }
        catch (Exception ex) { await MessageBox("Machine Sim", ex.Message); }
    }

    /// <summary>Comms > PLC List: the PLCs the Studio 500 Server reads (the Machines list that Setup used to hold).</summary>
    void ShowPlcList()
    {
        var w = new PlcListWindow();
        ShowChild(w);
    }

    void OpenDataEditShot()
    {
        if (_doc is null) return;
        _doc.Edit("T4:0 PRE ACC EN", p =>
        {
            string? e;
            e = DataTableEdit.TryApply(p, "T4", 0, "PRE", "150", DataRadix.Decimal); if (e is not null) throw new InvalidOperationException(e);
            e = DataTableEdit.TryApply(p, "T4", 0, "ACC", "3", DataRadix.Decimal); if (e is not null) throw new InvalidOperationException(e);
            e = DataTableEdit.TryApply(p, "T4", 0, "EN", "1", DataRadix.Decimal); if (e is not null) throw new InvalidOperationException(e);
        });
        _doc.Edit("N7:0", p =>
        {
            var e = DataTableEdit.TryApply(p, "N7", 0, "Value", "42", DataRadix.Decimal);
            if (e is not null) throw new InvalidOperationException(e);
        });
        OpenDataWindow("T4", false);
        OpenDataWindow("N7", false);
        var t4 = _children.OfType<DataFileWindow>().FirstOrDefault(w => w.Key == "T4");
        var n7 = _children.OfType<DataFileWindow>().FirstOrDefault(w => w.Key == "N7");
        if (t4 is not null) { t4.Width = 720; t4.Height = 360; t4.Position = new PixelPoint(Position.X + 40, Position.Y + 80); }
        if (n7 is not null) { n7.Width = 520; n7.Height = 280; n7.Position = new PixelPoint(Position.X + 780, Position.Y + 80); }
    }

    void DemoOpenWindows()
    {
        if (_doc is null) return;
        string key = _doc.Program.Data.ContainsKey("B3") ? "B3"
            : _doc.Program.Data.ContainsKey("B12") ? "B12"
            : _doc.Program.Data.Keys.FirstOrDefault() ?? "S2";
        OpenDataWindow(key, false);
        if (_doc.Program.Data.ContainsKey(key))
        {
            var props = new DataFilePropertiesWindow(_doc, key, _monitor.IsOnline);
            props.WindowStartupLocation = WindowStartupLocation.Manual;
            props.Position = new PixelPoint(Position.X + 40, Position.Y + 40);
            props.Show(this);
            _children.Add(props);
        }
        OpenDataWindow("S2", false);
        ShowChild(NewForceWindow('O'));
        ShowChild(NewForceWindow('I'));
    }
}
