// Copyright (c) Bartlow Enterprises. All rights reserved.
// Operator Console freeform layout (25 Dec 2026): Edit Layout lets a person drag each top-level item (an ungrouped
// control card, a group box, the HMI simulation cards, the I/O modules panel) to any spot on the console, snapped to a
// grid, like an HMI screen editor. Save Layout writes operatorStation.layout into the sim file; Reset Layout returns to
// the automatic layout. While Edit Layout is on, pointer and key input to the controls is swallowed, so dragging never
// writes to the PLC.
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.VisualTree;
using Studio500.Core.Studio;
using Studio500.Sim;

namespace Studio500.Desktop;

public sealed partial class OperatorStationWindow
{
    readonly Panel _host = new() { Background = Brushes.Transparent };
    StackPanel _auto = null!;
    readonly FreeformCanvas _canvas = new() { IsVisible = false, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Background = Brushes.Transparent };
    readonly ToggleButton _editBtn = new() { Content = "Edit Layout", Margin = new Thickness(2), Padding = new Thickness(10, 4) };
    readonly Button _saveLayoutBtn = new() { Content = "Save Layout", Margin = new Thickness(2), Padding = new Thickness(10, 4), IsVisible = false };
    readonly Button _resetLayoutBtn = new() { Content = "Reset Layout", Margin = new Thickness(2), Padding = new Thickness(10, 4), IsVisible = false };
    readonly TextBlock _layoutStatus = new() { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0), FontSize = 12, Foreground = StudioUi.MutedBrush };
    /// <summary>Top-level draggable items in panel order, with their stable layout keys. Rebuilt by BuildCards.</summary>
    readonly List<(string Key, Control Item)> _layoutItems = new();
    /// <summary>Where each item lived in the automatic layout, so Reset can put it back.</summary>
    readonly Dictionary<Control, (Panel Parent, int Index, Thickness Margin, HorizontalAlignment H, VerticalAlignment V, double Width, double Height)> _autoHome = new();
    readonly Dictionary<Control, (IBrush? Border, Thickness Thickness)> _editLook = new();
    bool _editing, _onCanvas;
    int _topZ;
    Control? _dragItem;
    IPointer? _dragPointer;
    Point _dragStart, _dragOrigin;

    /// <summary>Freeform canvas. While Edit Layout is on, a subtle dot grid (one dot per grid step) is its background.</summary>
    sealed class FreeformCanvas : Canvas
    {
        public int GridSize { get; set; } = SimFreeform.DefaultGridSize;
        public void ShowGrid(bool on)
        {
            if (!on) { Background = Brushes.Transparent; return; }
            int g = Math.Max(4, GridSize);
            var dot = new Avalonia.Controls.Shapes.Ellipse { Width = 2, Height = 2, Fill = new SolidColorBrush(Color.Parse(StudioUi.IsDark ? "#5A6788" : "#9AA6B8")) };
            Background = new DrawingBrush
            {
                TileMode = TileMode.Tile,
                Stretch = Stretch.None,
                DestinationRect = new RelativeRect(0, 0, g, g, RelativeUnit.Absolute),
                Drawing = new GeometryDrawing { Brush = dot.Fill, Geometry = new EllipseGeometry(new Rect(0, 0, 2, 2)) },
            };
        }
    }

    int GridStep => SimFreeform.GridSize(_doc.OperatorStation?.Layout);
    bool FreeformSaved => SimFreeform.IsFreeform(_doc.OperatorStation?.Layout);

    /// <summary>Called from the constructor: puts the automatic body and the freeform canvas in one host, adds the layout
    /// buttons to the toolbar, and hooks the tunnel handlers that make editing safe.</summary>
    void InitLayout(StackPanel auto, WrapPanel bar)
    {
        _auto = auto;
        _host.Children.Add(_auto);
        _host.Children.Add(_canvas);
        ToolTip.SetTip(_editBtn, "Edit Layout: drag any card or group box to any spot on the console (snapped to the grid). While it is on, clicks on controls do not reach the PLC.");
        ToolTip.SetTip(_saveLayoutBtn, "Save Layout: write the current arrangement into this sim file (.s5s and its companion .sim.json), so it comes back when the sim is reopened.");
        ToolTip.SetTip(_resetLayoutBtn, "Reset Layout: return to the automatic layout and save that, so reopening shows the automatic layout.");
        _editBtn.IsCheckedChanged += (_, _) => SetEditing(_editBtn.IsChecked == true);
        _saveLayoutBtn.Click += (_, _) => SaveLayout();
        _resetLayoutBtn.Click += (_, _) => ResetLayout();
        bar.Children.Add(_editBtn);
        bar.Children.Add(_saveLayoutBtn);
        bar.Children.Add(_resetLayoutBtn);
        bar.Children.Add(_layoutStatus);

        AddHandler(PointerPressedEvent, OnLayoutPointerPressed, RoutingStrategies.Tunnel);
        AddHandler(PointerMovedEvent, OnLayoutPointerMoved, RoutingStrategies.Tunnel);
        AddHandler(PointerReleasedEvent, OnLayoutPointerReleased, RoutingStrategies.Tunnel);
        AddHandler(PointerCaptureLostEvent, OnLayoutCaptureLost, RoutingStrategies.Bubble);
        // Keys that could operate a focused control (Space, Enter) are swallowed while editing; scroll keys still scroll.
        AddHandler(KeyDownEvent, OnLayoutKey, RoutingStrategies.Tunnel);
        AddHandler(KeyUpEvent, OnLayoutKey, RoutingStrategies.Tunnel);
        Opened += (_, _) => Avalonia.Threading.Dispatcher.UIThread.Post(ApplySavedLayout, Avalonia.Threading.DispatcherPriority.Loaded);
        // The saved freeform layout is placed from the automatic layout's rendered sizes. If the console is resized later
        // (or was not laid out yet), measure again at the new size so group boxes keep their automatic width.
        _scroll.SizeChanged += (_, _) =>
        {
            if (!_onCanvas || _editing || HasUnsavedFreeform || !FreeformSaved) return;
            Avalonia.Threading.Dispatcher.UIThread.Post(() =>
            {
                if (!_onCanvas || _editing || HasUnsavedFreeform || !FreeformSaved) return;
                LeaveCanvas();
                Avalonia.Threading.Dispatcher.UIThread.Post(() => { if (!_onCanvas && !_editing && FreeformSaved) { EnterCanvas(captureFromAuto: false); UpdateLayoutButtons(); } }, Avalonia.Threading.DispatcherPriority.Loaded);
            }, Avalonia.Threading.DispatcherPriority.Loaded);
        };
    }

    void OnLayoutKey(object? sender, KeyEventArgs e)
    {
        if (!_editing) return;
        if (e.Key is Key.Up or Key.Down or Key.PageUp or Key.PageDown or Key.Home or Key.End) return;
        if (e.Source is Visual v && v.GetSelfAndVisualAncestors().Any(a => a is TextBox or NumericUpDown or ComboBox or ComboBoxItem)) return;
        if (e.Source is Visual b && b.GetSelfAndVisualAncestors().Any(a => ReferenceEquals(a, _editBtn) || ReferenceEquals(a, _saveLayoutBtn) || ReferenceEquals(a, _resetLayoutBtn))) return;
        e.Handled = true;
    }

    /// <summary>Record the top-level items and their keys after BuildCards filled the automatic panels.</summary>
    void CollectLayoutItems()
    {
        _layoutItems.Clear();
        var cards = SimOperator.Cards(_doc, _layout, _table, _docOf);
        var keys = SimFreeform.CardKeys(cards);
        var keyOf = new Dictionary<SimOperatorCard, string>();
        for (int i = 0; i < cards.Count; i++) keyOf[cards[i]] = keys[i];
        var ungrouped = new Queue<string>();
        var groups = new List<string>();
        foreach (var (group, list) in SimOperator.GroupCards(cards))
        {
            if (group.Length == 0) { foreach (var c in list) ungrouped.Enqueue(keyOf[c]); }
            else groups.Add(SimFreeform.GroupKey(group));
        }
        int hmi = 0;
        bool hasHmi = (_doc.HmiButtons?.Count ?? 0) > 0;
        foreach (var child in _cards.Children)
        {
            if (child is TextBlock) continue;   // "No operator controls yet" note
            if (ungrouped.Count > 0) _layoutItems.Add((ungrouped.Dequeue(), child));
            else if (hasHmi) _layoutItems.Add((hmi++ == 0 ? SimFreeform.HmiPrefix + "header" : SimFreeform.HmiPrefix + "button" + (hmi - 1), child));
        }
        int gi = 0;
        var columnGroups = groups.Where(g => !SimOperator.IsRowGroup(_doc, g[SimFreeform.GroupPrefix.Length..])).ToList();
        var rowGroups = groups.Where(g => SimOperator.IsRowGroup(_doc, g[SimFreeform.GroupPrefix.Length..])).ToList();
        foreach (var child in _groups.Children) { _layoutItems.Add((gi < columnGroups.Count ? columnGroups[gi] : "group:#" + gi, child)); gi++; }
        gi = 0;
        foreach (var child in _rows.Children) { _layoutItems.Add((gi < rowGroups.Count ? rowGroups[gi] : "group:row#" + gi, child)); gi++; }
        if (_io.IsVisible) _layoutItems.Add((SimFreeform.IoPanelKey, _io));
    }

    /// <summary>After a rebuild (or on open): show the saved freeform layout, or stay automatic.</summary>
    void ApplySavedLayout()
    {
        if (_editing) return;
        if (FreeformSaved) EnterCanvas(captureFromAuto: false);
        else if (_onCanvas) LeaveCanvas();
        UpdateLayoutButtons();
    }

    void UpdateLayoutButtons()
    {
        bool custom = _onCanvas;
        _saveLayoutBtn.IsVisible = _editing || custom || FreeformSaved;
        _resetLayoutBtn.IsVisible = _editing || custom || FreeformSaved;
        _editBtn.Background = _editing ? new SolidColorBrush(Color.Parse(StudioUi.IsDark ? "#3B4A78" : "#CFE0FF")) : null;
    }

    /// <summary>Move every top-level item onto the freeform canvas. When captureFromAuto, positions are the items' current
    /// rendered positions in the automatic layout (snapped), so nothing jumps; otherwise the saved positions are used.</summary>
    void EnterCanvas(bool captureFromAuto)
    {
        var origin = _host;
        var captured = new Dictionary<Control, Point>();
        if (!_onCanvas)
        {
            foreach (var (_, item) in _layoutItems)
            {
                var p = item.TranslatePoint(new Point(0, 0), origin);
                captured[item] = p ?? new Point(0, 0);
            }
            // Record every home slot BEFORE removing anything, so the indices are the automatic-layout order.
            foreach (var (_, item) in _layoutItems)
                if (item.Parent is Panel hp && !_autoHome.ContainsKey(item))
                    _autoHome[item] = (hp, hp.Children.IndexOf(item), item.Margin, item.HorizontalAlignment, item.VerticalAlignment, item.Width, item.Height);
            foreach (var (_, item) in _layoutItems)
            {
                if (item.Parent is not Panel parent) continue;
                if (!_autoHome.ContainsKey(item)) _autoHome[item] = (parent, parent.Children.IndexOf(item), item.Margin, item.HorizontalAlignment, item.VerticalAlignment, item.Width, item.Height);
                double w = item.Bounds.Width, h = item.Bounds.Height;
                parent.Children.Remove(item);
                item.Margin = new Thickness(0);
                item.HorizontalAlignment = HorizontalAlignment.Left;
                item.VerticalAlignment = VerticalAlignment.Top;
                if (w > 0) item.Width = w;
                if (h > 0) item.Height = h;
                _canvas.Children.Add(item);
            }
            _auto.IsVisible = false;
            _canvas.IsVisible = true;
            _onCanvas = true;
            _scroll.HorizontalScrollBarVisibility = ScrollBarVisibility.Auto;
        }
        int g = GridStep;
        var saved = _doc.OperatorStation?.Layout?.Items;
        var placed = new List<(double X, double Y, double W, double H)>();
        var missing = new List<Control>();
        foreach (var (key, item) in _layoutItems)
        {
            if (!_canvas.Children.Contains(item)) continue;
            if (!captureFromAuto && saved is not null && saved.TryGetValue(key, out var pt) && pt is not null)
            {
                double x = SimFreeform.SnapToGrid(pt.X, g), y = SimFreeform.SnapToGrid(pt.Y, g);
                Canvas.SetLeft(item, x); Canvas.SetTop(item, y);
                placed.Add((x, y, item.Width > 0 ? item.Width : item.Bounds.Width, item.Height > 0 ? item.Height : item.Bounds.Height));
            }
            else if (captureFromAuto)
            {
                var p = captured.TryGetValue(item, out var c) ? c : new Point(0, 0);
                double x = SimFreeform.SnapToGrid(p.X, g), y = SimFreeform.SnapToGrid(p.Y, g);
                Canvas.SetLeft(item, x); Canvas.SetTop(item, y);
                placed.Add((x, y, item.Width, item.Height));
            }
            else missing.Add(item);
        }
        foreach (var item in missing)
        {
            var (x, y) = SimFreeform.PlaceMissing(placed, 12, 12, g);
            Canvas.SetLeft(item, x); Canvas.SetTop(item, y);
            placed.Add((x, y, item.Width, item.Height));
        }
        UpdateCanvasSize();
    }

    /// <summary>Put every item back where it lived in the automatic layout.</summary>
    void LeaveCanvas()
    {
        if (!_onCanvas) return;
        EndDrag();
        foreach (var (_, item) in _layoutItems.OrderBy(t => _autoHome.TryGetValue(t.Item, out var h0) ? h0.Index : int.MaxValue))
        {
            if (!_autoHome.TryGetValue(item, out var home)) continue;
            _canvas.Children.Remove(item);
            item.Margin = home.Margin; item.HorizontalAlignment = home.H; item.VerticalAlignment = home.V;
            item.Width = home.Width; item.Height = home.Height;
            item.ClearValue(Canvas.LeftProperty); item.ClearValue(Canvas.TopProperty);
            int idx = Math.Min(home.Index, home.Parent.Children.Count);
            home.Parent.Children.Insert(idx, item);
        }
        _autoHome.Clear();
        _canvas.IsVisible = false;
        _auto.IsVisible = true;
        _onCanvas = false;
        _scroll.HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
    }

    void UpdateCanvasSize()
    {
        double w = 0, h = 0;
        foreach (var (_, item) in _layoutItems)
        {
            if (!_canvas.Children.Contains(item)) continue;
            double iw = item.Width > 0 ? item.Width : item.Bounds.Width, ih = item.Height > 0 ? item.Height : item.Bounds.Height;
            w = Math.Max(w, Canvas.GetLeft(item) + iw);
            h = Math.Max(h, Canvas.GetTop(item) + ih);
        }
        _canvas.Width = w + 24;
        _canvas.Height = h + 24;
    }

    void SetEditing(bool on)
    {
        if (on == _editing) return;
        if (on)
        {
            ReleaseHeld("layout editing started");
            _editing = true;
            if (!_onCanvas) EnterCanvas(captureFromAuto: true);
            _canvas.GridSize = GridStep; _canvas.ShowGrid(true);
            foreach (var (_, item) in _layoutItems) MarkEditable(item, true);
            _layoutStatus.Text = "Edit Layout is on: drag cards and group boxes. Controls do not write to the PLC while editing.";
        }
        else
        {
            EndDrag();
            _editing = false;
            foreach (var (_, item) in _layoutItems) MarkEditable(item, false);
            _canvas.ShowGrid(false);
            if (!FreeformSaved && _onCanvas && !HasUnsavedFreeform) LeaveCanvas();
            _layoutStatus.Text = _onCanvas ? "Freeform layout (click Save Layout to keep it)" : "Automatic layout";
        }
        UpdateLayoutButtons();
    }

    /// <summary>True after drags or a switch to freeform that Save Layout has not written yet.</summary>
    bool HasUnsavedFreeform { get; set; }

    void MarkEditable(Control item, bool on)
    {
        item.Cursor = on ? new Cursor(StandardCursorType.SizeAll) : Cursor.Default;
        ShowDashAdorner(item, on);
        if (item is Border b)
        {
            if (on)
            {
                if (!_editLook.ContainsKey(b)) _editLook[b] = (b.BorderBrush, b.BorderThickness);
                b.BorderBrush = new SolidColorBrush(Color.Parse(StudioUi.IsDark ? "#7FA8FF" : "#2F6FE0"));
                b.BorderThickness = new Thickness(2);
            }
            else if (_editLook.TryGetValue(b, out var look))
            {
                b.BorderBrush = look.Border; b.BorderThickness = look.Thickness;
                _editLook.Remove(b);
            }
        }
    }

    readonly Dictionary<Control, Avalonia.Controls.Shapes.Rectangle> _dash = new();

    /// <summary>Dashed accent outline drawn in the adorner layer over an item while Edit Layout is on (not hit-testable).</summary>
    void ShowDashAdorner(Control item, bool on)
    {
        try
        {
            if (on)
            {
                if (_dash.ContainsKey(item)) return;
                var r = new Avalonia.Controls.Shapes.Rectangle
                {
                    Stroke = new SolidColorBrush(Color.Parse(StudioUi.IsDark ? "#9DBCFF" : "#1F55C0")), StrokeThickness = 1.5,
                    StrokeDashArray = new Avalonia.Collections.AvaloniaList<double> { 4, 3 }, IsHitTestVisible = false,
                    [AdornerLayer.AdornedElementProperty] = item,
                };
                _dash[item] = r;
                AdornerLayer.SetAdorner(item, r);
            }
            else if (_dash.Remove(item))
            {
                AdornerLayer.SetAdorner(item, null);
            }
        }
        catch (Exception) { /* no adorner layer: the accent border and SizeAll cursor still show edit mode */ }
    }

    Control? ItemOf(object? source)
    {
        if (source is not Visual v) return null;
        foreach (var a in v.GetSelfAndVisualAncestors())
            foreach (var (_, item) in _layoutItems)
                if (ReferenceEquals(a, item)) return item;
        return null;
    }

    void OnLayoutPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!_editing) return;
        var item = ItemOf(e.Source);
        if (item is null) return;
        e.Handled = true;   // never let the control under the pointer act
        if (!e.GetCurrentPoint(item).Properties.IsLeftButtonPressed) return;
        _dragItem = item;
        _dragPointer = e.Pointer;
        _dragStart = e.GetPosition(_canvas);
        _dragOrigin = new Point(Canvas.GetLeft(item), Canvas.GetTop(item));
        item.ZIndex = ++_topZ;
        e.Pointer.Capture(this);
    }

    void OnLayoutPointerMoved(object? sender, PointerEventArgs e)
    {
        if (!_editing) return;
        if (_dragItem is not { } item || _dragPointer != e.Pointer) { if (ItemOf(e.Source) is not null) e.Handled = true; return; }
        e.Handled = true;
        var p = e.GetPosition(_canvas);
        int g = GridStep;
        Canvas.SetLeft(item, SimFreeform.SnapToGrid(_dragOrigin.X + p.X - _dragStart.X, g));
        Canvas.SetTop(item, SimFreeform.SnapToGrid(_dragOrigin.Y + p.Y - _dragStart.Y, g));
        UpdateCanvasSize();
    }

    void OnLayoutPointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (!_editing) return;
        if (ItemOf(e.Source) is not null || _dragItem is not null) e.Handled = true;
        if (_dragItem is not null && (_dragPointer is null || _dragPointer == e.Pointer))
        {
            EndDrag();
            HasUnsavedFreeform = true;
            _layoutStatus.Text = "Layout changed (click Save Layout to keep it)";
        }
    }

    void OnLayoutCaptureLost(object? sender, PointerCaptureLostEventArgs e)
    {
        if (_dragItem is not null) EndDrag();
    }

    void EndDrag()
    {
        var ptr = _dragPointer;
        _dragItem = null; _dragPointer = null;
        if (ptr?.Captured is { } c && ReferenceEquals(c, this)) ptr.Capture(null);
    }

    /// <summary>Current canvas positions of every item, snapped, keyed by stable key.</summary>
    Dictionary<string, SimLayoutPoint> CurrentPositions()
    {
        var map = new Dictionary<string, SimLayoutPoint>(StringComparer.Ordinal);
        int g = GridStep;
        foreach (var (key, item) in _layoutItems)
        {
            if (!_canvas.Children.Contains(item)) continue;
            map[key] = new SimLayoutPoint { X = SimFreeform.SnapToGrid(Canvas.GetLeft(item), g), Y = SimFreeform.SnapToGrid(Canvas.GetTop(item), g) };
        }
        return map;
    }

    /// <summary>The sim file the layout is saved to: the file this window was opened with.</summary>
    string? LayoutFile => _simPath;

    string? WriteLayout(SimOperatorLayout? layout)
    {
        if (LayoutFile is not { } path || !File.Exists(path)) return "no saved sim file to write (save the sim in Machine Sim first)";
        var written = new List<string>();
        try
        {
            SimFreeform.SaveLayoutToFile(path, layout);
            written.Add(Path.GetFileName(path));
            if (SimFreeform.Companion(path) is { } comp)
            {
                try { SimFreeform.SaveLayoutToFile(comp, layout); written.Add(Path.GetFileName(comp)); }
                catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException or UnauthorizedAccessException) { return "wrote " + written[0] + " but not " + Path.GetFileName(comp) + ": " + ex.Message; }
            }
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            return "not saved: " + ex.Message;
        }
        return null;
    }

    void SaveLayout()
    {
        var st = _doc.OperatorStation ??= new SimOperatorStation();
        if (_onCanvas)
        {
            st.Layout = new SimOperatorLayout { Mode = SimFreeform.Freeform, GridSize = GridStep, Items = CurrentPositions() };
        }
        else st.Layout = SimFreeform.ResetToAuto(st.Layout);
        string? err = WriteLayout(st.Layout);
        HasUnsavedFreeform = false;
        _layoutStatus.Text = err ?? ("Layout saved (" + (SimFreeform.IsFreeform(st.Layout) ? "freeform" : "auto") + ")");
        if (err is not null) _layoutStatus.Text = "Layout " + err;
        UpdateLayoutButtons();
    }

    void ResetLayout()
    {
        EndDrag();
        var st = _doc.OperatorStation ??= new SimOperatorStation();
        st.Layout = SimFreeform.ResetToAuto(st.Layout);
        if (_onCanvas) LeaveCanvas();
        HasUnsavedFreeform = false;
        if (_editing)
        {
            // stay in edit mode on the automatic layout: re-enter freeform from the automatic positions
            _editing = false;
            SetEditing(true);
        }
        string? err = WriteLayout(st.Layout);
        _layoutStatus.Text = err is null ? "Layout reset to auto (saved)" : "Layout reset to auto, " + err;
        if (_editing) _layoutStatus.Text += ". Edit Layout is still on.";
        UpdateLayoutButtons();
    }

    /// <summary>Called at the end of BuildCards: items were rebuilt in the automatic panels, so re-apply the layout.</summary>
    void AfterBuildCards()
    {
        bool wasEditing = _editing;
        if (_onCanvas)
        {
            // old items are gone; forget canvas state without restoring
            _canvas.Children.Clear();
            _autoHome.Clear();
            _onCanvas = false;
            _auto.IsVisible = true;
            _canvas.IsVisible = false;
        }
        _editLook.Clear();
        CollectLayoutItems();
        if (wasEditing)
        {
            _editing = false;
            SetEditing(true);
        }
        else if (IsLoaded) ApplySavedLayout();
    }
}
