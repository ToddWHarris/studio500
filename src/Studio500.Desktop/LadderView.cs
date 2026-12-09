// Copyright (c) Bartlow Enterprises. All rights reserved.
// Avalonia canvas for Studio500.Ladder layout primitives (same rules as the WinForms LadderCanvas).
// Offline display and edit hits, plus read-only live highlighting when a LiveTable is set.
// Zoom is 50-300%, around the cursor or pinch center. Hit-testing divides by the same zoom.
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Threading;
using Avalonia.Media;
using Avalonia.Interactivity;
using Studio500.Ladder;

namespace Studio500.Desktop;

public sealed partial class LadderView : Control
{
    public sealed record RungBlock(int Index, double Top, double CommentHeight, RungDrawing Drawing, bool IsEnd);

    LadderProgram? _program;
    int _file;
    double _zoom = 1;
    readonly List<RungBlock> _blocks = new();
    double _totalHeight, _totalWidth = LadderLayout.W;
    const double CommentLine = 15, Gap = 6;

    public int SelectedRung { get; private set; } = -1;
    public LadderElement? SelectedElement { get; private set; }
    public int? SelectedLeg { get; private set; }
    /// <summary>Address under the last pointer hit (instruction address or description area).</summary>
    public string? SelectedAddress { get; private set; }
    /// <summary>True when the last pointer hit was a description, symbol or address label.</summary>
    public bool SelectedDescription { get; private set; }
    public bool ShowComments { get; set; } = true;
    public int? EditRung { get; set; }
    public Dictionary<int, char>? RungMarkers { get; set; }
    public IReadOnlyDictionary<int, List<string>> Unhealthy { get; set; } = new Dictionary<int, List<string>>();
    public LiveTable? Live { get; set; }
    /// <summary>Instructions Verify flagged (item 11 o1): drawn with a black outline box, as RSLogix does.</summary>
    public HashSet<LadderElement> ErrorElements { get; set; } = new(ReferenceEqualityComparer.Instance);
    /// <summary>Rungs with a Verify error: 'e' markers down the rails beside the rung number (RSLogix capture o1).</summary>
    public HashSet<int> ErrorRungs { get; set; } = new();
    /// <summary>Tools > Compare (compare-gaps-20261205): instructions that differ from the other project, drawn with a red-orange outline. Our design, unverified against RSLogix.</summary>
    public HashSet<LadderElement> DiffElements { get; set; } = new(ReferenceEqualityComparer.Instance);
    public static readonly IBrush DiffBrush = new SolidColorBrush(Color.FromRgb(220, 60, 20));
    /// <summary>False in the Compare side-by-side rung view: a single rung is drawn without the END rung under it.</summary>
    public bool ShowEndRung { get; set; } = true;
    public HashSet<LadderElement> Energized { get; set; } = new();
    /// <summary>Logic 1.9.0: '1' forced on, '0' forced off, null not forced (help 199549: "The logic instruction
    /// displays the force state in the logic program"). The exact RSLogix look was not captured: Logic draws an amber box
    /// and the words Forced On / Forced Off above the instruction.</summary>
    public Func<Instruction, char?>? ForceState { get; set; }
    public static readonly IBrush ForceBrush = new SolidColorBrush(Color.FromRgb(230, 150, 0));
    public bool WrapRungs { get; set; } = true;
    public event Action? SelectionChanged;
    public event Action<int, LadderElement?>? ElementDoubleClicked;
    public event Action<int>? RungNumberDoubleClicked;
    /// <summary>Right-click on a rung number or body (including the END rung).</summary>
    public event Action<int, bool, Point>? RungContextRequested;
    /// <summary>Left-click in the breakpoint gutter (left of the rung number). Always raised; the host greys the action when not on the emulator.</summary>
    public event Action<int>? GutterClicked;
    /// <summary>Rung numbers in this file with a rung breakpoint. Drawn in the gutter; greyed when BreakpointsEnabled is false.</summary>
    public HashSet<int> RungBreakpoints { get; set; } = new();
    public bool BreakpointsEnabled { get; set; }
    /// <summary>Rung index of the current step (this file), highlighted during step-through.</summary>
    public int? CurrentStepRung { get; set; }
    /// <summary>Right-click on an instruction operand address (RSLogix capture 2026-11-24).</summary>
    public event Action<int, Instruction, string, Point>? OperandContextRequested;
    public event Action? ViewportSizeNeeded;
    /// <summary>Palette mnemonic dropped on a gap (rung, gap index, mnemonic).</summary>
    public event Action<int, int, string>? PaletteDropped;
    /// <summary>Address dropped on an instruction (rung, instruction, address text).</summary>
    public event Action<int, Instruction, string>? AddressDropped;
    public event Action? PaletteDropMissed;
    /// <summary>Instruction dragged to a gap: source rung, instruction, dest rung, gap index, copy (Ctrl+drag).</summary>
    public event Action<int, Instruction, int, int, bool>? InstructionMoved;

    public IReadOnlyList<RungBlock> Blocks => _blocks;
    public LadderProgram? Program => _program;
    public int FileNumber => _file;

    /// <summary>Raised after Zoom changes (new zoom, origin in view coordinates used for scroll, previous zoom).</summary>
    public event Action<double, Point?, double>? Zoomed;
    /// <summary>Set when a pinch or touch-pad magnify event is delivered, for the X11 report.</summary>
    public int PinchEvents { get; private set; }
    public int MagnifyEvents { get; private set; }

    readonly Popup _hover = new()
    {
        Placement = PlacementMode.Pointer,
        HorizontalOffset = 16,
        VerticalOffset = -20,
        IsLightDismissEnabled = false,
        IsHitTestVisible = false
    };
    readonly DispatcherTimer _hoverTimer = new() { Interval = TimeSpan.FromMilliseconds(350) };
    Instruction? _hoverIns;

    public LadderView()
    {
        ClipToBounds = true;
        // anchor at the left of the editor (a narrower view used to sit centered with grey either side).
        HorizontalAlignment = HorizontalAlignment.Left;
        Focusable = true;
        GestureRecognizers.Add(new PinchGestureRecognizer());
        Pinch += OnPinch;
        PinchEnded += OnPinchEnded;
        PointerTouchPadGestureMagnify += OnMagnify;
        _hover.Child = HoverCardHost();
        _hoverTimer.Tick += (_, _) => { _hoverTimer.Stop(); OpenHover(); };
        StudioUi.Changed += () => { PaintHoverChrome(); InvalidateVisual(); };
        PointerExited += (_, _) => HideHover();
    }

    public double Zoom
    {
        get => _zoom;
        set => SetZoom(value, origin: null);
    }

    /// <summary>Set zoom (clamped 50-300%) and keep the given view-coordinate point under the same viewport pixel when origin is set.</summary>
    public void SetZoom(double zoom, Point? origin)
    {
        double old = _zoom;
        double next = LadderZoom.Clamp(zoom);
        if (Math.Abs(next - old) < 1e-6) return;
        _zoom = next;
        Relayout();
        Zoomed?.Invoke(next, origin, old);
    }

    public void ZoomIn(Point? origin = null) => SetZoom(_zoom + LadderZoom.Step, origin);
    public void ZoomOut(Point? origin = null) => SetZoom(_zoom - LadderZoom.Step, origin);
    public void ZoomReset(Point? origin = null) => SetZoom(1, origin);

    bool _pinching;
    double _pinchZoom0 = 1;

    void OnPinch(object? sender, PinchEventArgs e)
    {
        if (!_pinching) { _pinching = true; _pinchZoom0 = _zoom; }
        PinchEvents++;
        SetZoom(_pinchZoom0 * e.Scale, e.ScaleOrigin);
        e.Handled = true;
        TryLogGesture("pinch", e.Scale, e.ScaleOrigin);
    }

    void OnPinchEnded(object? sender, PinchEndedEventArgs e)
    {
        _pinching = false;
        e.Handled = true;
    }

    void OnMagnify(object? sender, PointerDeltaEventArgs e)
    {
        MagnifyEvents++;
        var pt = e.GetPosition(this);
        SetZoom(_zoom * Math.Max(0.1, 1 + e.Delta.Y), pt);
        e.Handled = true;
        TryLogGesture("magnify", e.Delta.Y, pt);
    }

    static void TryLogGesture(string kind, double value, Point origin)
    {
        try
        {
            var line = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff") + " " + kind + " value=" + value.ToString(System.Globalization.CultureInfo.InvariantCulture) + " origin=" + origin + Environment.NewLine;
            System.IO.File.AppendAllText("/tmp/studio500-zoom-gestures.log", line);
        }
        catch { /* diagnostics only */ }
    }

    double _wrapWidth;
    public double ViewportWidth { get; set; }

    (int Rung, int Gap)? _dropGap;
    (int Rung, Instruction Ins)? _dropIns;
    enum DragKind { None, Palette, Move, Address, BranchEnd, BranchLeg }
    List<int>? _selPath;
    DragKind _drag;
    Point _downAt;
    LadderElement? _downEl;
    int _downRung = -1;
    bool _armed;
    string? _paletteMnemonic;
    string? _addressText;
    Instruction? _moveIns;
    bool _copyDrag;

    double WrapWidth => WrapRungs && ViewportWidth > 80 ? Math.Max(520, (ViewportWidth - 24) / _zoom) : 0;
    /// <summary>(Logic 1.8.2): layout width that fills the editor, so the right rail sits at the far right edge.</summary>
    double FitWidth => ViewportWidth > 80 ? Math.Max(LadderLayout.W, (ViewportWidth - 4) / _zoom) : 0;
    /// <summary>Checks: x of the right power rail (view coordinates, zoom applied) for each rung block, END included.</summary>
    public IEnumerable<double> RightRailXs() => _blocks.Select(b => (b.Drawing.Width - (LadderLayout.W - LadderLayout.RR)) * _zoom);

    public void SetProgram(LadderProgram? p, int file, bool keepSelection = false)
    {
        // remember where a selected branch (or instruction) sits, so it is found again in a program copy.
        _selPath = null;
        if (keepSelection && SelectedElement is not null && _program?.FindFile(_file) is { } of && SelectedRung >= 0 && SelectedRung < of.Rungs.Count)
            _selPath = LadderDocument.PathOf(of.Rungs[SelectedRung].Elements, SelectedElement);
        _program = p; _file = file;
        if (!keepSelection) { SelectedRung = -1; SelectedElement = null; SelectedLeg = null; SelectedAddress = null; SelectedDescription = false; }
        Relayout();
    }

    public void Relayout()
    {
        _wrapWidth = WrapWidth;
        double fit = FitWidth;
        var f = _program?.FindFile(_file);
        LayoutBlocks(f, fit);
        // a rung that cannot wrap narrower than the window widens the whole ladder, so every rung keeps one
        // shared right rail (as in RSLogix 500) instead of one rung sticking out.
        if (fit > 0 && _totalWidth > fit + 0.5) LayoutBlocks(f, _totalWidth);
        if (SelectedRung >= (f?.Rungs.Count ?? 0)) { SelectedRung = -1; SelectedElement = null; SelectedLeg = null; SelectedAddress = null; SelectedDescription = false; }
        // never narrower than the editor, so no grey margin shows beside the ladder.
        Width = Math.Max(Math.Max(1, ViewportWidth), _totalWidth * _zoom + 4);
        Height = Math.Max(1, _totalHeight * _zoom + 4);
        RebindSelection();
        InvalidateVisual();
        ViewportSizeNeeded?.Invoke();
    }

    void LayoutBlocks(ProgramFile? f, double fit)
    {
        _blocks.Clear(); _totalHeight = 8; _totalWidth = LadderLayout.W;
        if (_program is not null && f is not null)
        {
            var lay = new LadderLayout(LadderLayout.ModelLookup(_program, Live?.Online == true ? Live : null)) { Live = Live?.Online == true ? Live : null };
            for (int i = 0; i < f.Rungs.Count; i++)
            {
                var r = f.Rungs[i];
                var d = lay.Rung(r.Number, r.Elements, _program, _wrapWidth, fit);
                double ch = ShowComments && !string.IsNullOrWhiteSpace(r.Comment) ? CommentLine * WrapComment(r.Comment!).Count + 4 : 0;
                if (r.NotVerified is not null) ch += CommentLine * WrapComment(NotVerifiedText(r)).Count + 4;   // .RSS: shown even with comments hidden
                _blocks.Add(new RungBlock(i, _totalHeight, ch, d, false));
                _totalHeight += ch + d.Height + Gap;
                _totalWidth = Math.Max(_totalWidth, d.Width);
            }
            if (ShowEndRung)
            {
                var e = lay.EndRung(f.Rungs.Count, fit);
                _blocks.Add(new RungBlock(f.Rungs.Count, _totalHeight, 0, e, true));
                _totalHeight += e.Height + Gap;
            }
        }
    }

    /// <summary>After a relayout, keep the selected instruction if the program objects were replaced (ReferenceEquals would miss).</summary>
    void RebindSelection()
    {
        if (SelectedElement is null || _program is null) return;
        var f = _program.FindFile(_file);
        if (f is null || SelectedRung < 0 || SelectedRung >= f.Rungs.Count) return;
        if (_blocks.Any(b => b.Index == SelectedRung && b.Drawing.Hits.Any(h => ReferenceEquals(h.Element, SelectedElement))))
            return;
        if (_selPath is { } sp && LadderDocument.AtPath(f.Rungs[SelectedRung].Elements, sp) is { } byPath
            && byPath.GetType() == SelectedElement.GetType())
        {
            SelectedElement = byPath;
            if (byPath is Branch bp && SelectedLeg is int sl && sl >= bp.Legs.Count) SelectedLeg = null;
            return;
        }
        var mnemonic = SelectedElement is Instruction ins ? ins.Mnemonic : null;
        int at = CrossReference.JumpIndex(f.Rungs[SelectedRung], 0, mnemonic, SelectedAddress);
        var el = at < 0 ? null : ProgramVerifier.Walk(f.Rungs[SelectedRung].Elements).Select(x => (LadderElement)x.Ins).ElementAtOrDefault(at);
        if (el is not null) SelectedElement = el;
    }

    /// <summary>True when the selected instruction has a body hit, so OnRender draws the selection border (checks).</summary>
    public bool InstructionSelectionBorderVisible
    {
        get
        {
            if (SelectedRung < 0 || SelectedElement is not Instruction) return false;
            return _blocks.Any(b => b.Index == SelectedRung && !b.IsEnd
                && b.Drawing.Hits.Any(h => ReferenceEquals(h.Element, SelectedElement) && !h.IsDescription));
        }
    }

    /// <summary>.RSS rung that could not be fully verified: the reason, never a guess.</summary>
    public static string NotVerifiedText(Rung r) => (r.RawBody is not null ? "UNDECODED, READ-ONLY PLACEHOLDER: " : "NOT VERIFIED (.RSS): ") + r.NotVerified;

    static List<string> WrapComment(string c)
    {
        var o = new List<string>();
        foreach (var para in c.Replace("\r\n", "\n").Split('\n'))
        {
            var words = para.Split(' '); var line = "";
            foreach (var w in words)
            {
                if (line.Length + w.Length + 1 > 120 && line.Length > 0) { o.Add(line); line = w; }
                else line = line.Length == 0 ? w : line + " " + w;
            }
            o.Add(line);
        }
        return o;
    }

    public void Select(int rung, LadderElement? el, int? leg = null)
    {
        SelectedRung = rung; SelectedElement = el; SelectedLeg = el is Branch ? leg : null;
        InvalidateVisual();
        SelectionChanged?.Invoke();
    }

    /// <summary>Logic 1.7.6 Cross Reference: select the instruction and highlight the operand address on it.</summary>
    public void SelectOperand(int rung, LadderElement? el, string? address)
    {
        SelectedAddress = address;
        SelectedDescription = false;
        Select(rung, el);
    }


    void UpdateHoverTip(Point pt)
    {
        var (r, el, _, _, _) = HitTest(pt);
        if (el is not Instruction ins || _program is null)
        {
            HideHover();
            return;
        }
        if (!ReferenceEquals(_hoverIns, ins))
        {
            _hoverIns = ins;
            _hover.IsOpen = false;
        }
        _hoverTimer.Stop();
        _hoverTimer.Start();
    }

    void HideHover()
    {
        _hoverTimer.Stop();
        _hoverIns = null;
        _hover.IsOpen = false;
    }

    void OpenHover()
    {
        if (_hoverIns is null || _program is null) return;
        FillHover(_hoverIns);
        _hover.PlacementTarget = this;
        _hover.IsOpen = true;
    }

    readonly TextBlock _hoverUsed = new() { FontSize = 12, TextWrapping = TextWrapping.Wrap };
    readonly TextBlock _hoverAddr = new() { FontSize = 13, FontWeight = FontWeight.Bold, FontFamily = StudioUi.Mono };
    readonly StackPanel _hoverFacts = new() { Spacing = 2 };
    readonly Border _hoverLive = new() { CornerRadius = new CornerRadius(6), Padding = new Thickness(8, 3), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 7, 0, 0) };
    readonly TextBlock _hoverLiveText = new() { FontSize = 12, FontWeight = FontWeight.SemiBold };
    Border? _hoverFrame;

    Control HoverCardHost()
    {
        _hoverLive.Child = _hoverLiveText;
        var col = new StackPanel { Spacing = 2 };
        col.Children.Add(_hoverUsed);
        col.Children.Add(_hoverAddr);
        col.Children.Add(_hoverFacts);
        col.Children.Add(_hoverLive);
        _hoverFrame = new Border
        {
            Width = 292,
            Padding = new Thickness(12, 10, 12, 11),
            CornerRadius = new CornerRadius(10),
            BoxShadow = new BoxShadows(new BoxShadow
            {
                Blur = 28, OffsetY = 10, Color = Color.FromArgb(36, 13, 50, 106)
            }),
            Child = col,
            IsHitTestVisible = false
        };
        PaintHoverChrome();
        return _hoverFrame;
    }

    void PaintHoverChrome()
    {
        if (_hoverFrame is null) return;
        _hoverFrame.Background = StudioUi.CardBrush;
        _hoverFrame.BorderBrush = StudioUi.LineBrush;
        _hoverFrame.BorderThickness = new Thickness(1);
        _hoverUsed.Foreground = StudioUi.TextBrush;
        _hoverAddr.Foreground = StudioUi.AddrBrush;
        _hoverLive.Background = StudioUi.OkBgBrush;
        _hoverLiveText.Foreground = StudioUi.OkBrush;
    }

    void FillHover(Instruction ins)
    {
        PaintHoverChrome();
        _hoverUsed.Text = InstructionTips.For(ins.Mnemonic) ?? "";
        _hoverUsed.IsVisible = _hoverUsed.Text.Length > 0;
        string? addr = ins.Operands.FirstOrDefault(o => o.IsAddress)?.Text();
        _hoverAddr.Text = addr ?? "";
        _hoverAddr.IsVisible = !string.IsNullOrWhiteSpace(addr);
        _hoverFacts.Children.Clear();
        string? live = null;
        foreach (var op in ins.Operands.Where(o => o.IsAddress))
        {
            var tip = AddressDisplay.Tip(op, _program, Live) ?? "";
            foreach (var line in tip.Split('\n'))
            {
                var s = line.Trim();
                if (s.Length == 0) continue;
                if (s == op.Text()) continue;
                if (s.StartsWith("Live: ", StringComparison.Ordinal) || s.StartsWith("Value: ", StringComparison.Ordinal))
                {
                    live = s;
                    continue;
                }
                int colon = s.IndexOf(':');
                string label = colon > 0 ? s[..colon] : "";
                string val = colon > 0 ? s[(colon + 1)..].Trim() : s;
                var row = new TextBlock { FontSize = 12, TextWrapping = TextWrapping.Wrap };
                if (label.Length > 0)
                {
                    row.Inlines.Add(new Avalonia.Controls.Documents.Run { Text = label + ": ", FontWeight = FontWeight.SemiBold, Foreground = StudioUi.MutedBrush });
                    row.Inlines.Add(new Avalonia.Controls.Documents.Run { Text = val, Foreground = StudioUi.TextBrush });
                }
                else
                {
                    row.Text = s;
                    row.Foreground = StudioUi.TextBrush;
                }
                _hoverFacts.Children.Add(row);
            }
        }
        _hoverLive.IsVisible = !string.IsNullOrWhiteSpace(live);
        _hoverLiveText.Text = live ?? "";
    }

    (int Rung, LadderElement? El, int? Leg, string? Addr, bool IsDoc) HitTest(Point pt)
    {
        double x = pt.X / _zoom, y = pt.Y / _zoom;
        foreach (var b in _blocks)
        {
            double top = b.Top, bottom = b.Top + b.CommentHeight + b.Drawing.Height;
            if (y < top || y > bottom) continue;
            if (b.IsEnd) return (b.Index, null, null, null, false);
            double dy = y - (b.Top + b.CommentHeight);
            // Comment area above the drawing: no instruction hit.
            if (dy < 0) return (b.Index, null, null, null, false);
            foreach (var h in b.Drawing.Hits)
                if (x >= h.X && x <= h.X + h.W && dy >= h.Y && dy <= h.Y + h.H)
                    return (b.Index, h.Element, h.Leg, h.Address, h.IsDescription);
            return (b.Index, null, null, null, false);
        }
        return (-1, null, null, null, false);
    }

    /// <summary>Right-click dispatch shared by the mouse and the check: operand menu on an instruction address,
    /// otherwise the rung menu (rung number, body, branch, description, END rung).</summary>
    static bool IsDirectIoBit(string? addr)
    {
        if (string.IsNullOrEmpty(addr)) return false;
        try { return ForceTable.IoBit(SlcFormat.ParseOperand(addr)) is not null; }
        catch (FormatException) { return false; }
    }

    void RaiseContext(int r, LadderElement? el, string? addr, bool isDoc, Point pt)
    {
        // a right-click on a direct I/O bit (the bit number under a coil or contact)
        // must open the operand menu, which holds Force On / Force Off / Remove Force. A
        // description-classified hit used to take the rung menu and omit those items.
        if (el is Instruction oi && !string.IsNullOrEmpty(addr) && (!isDoc || IsDirectIoBit(addr)) && OperandContextRequested is not null)
        {
            OperandContextRequested.Invoke(r, oi, addr, pt);
            return;
        }
        bool end = _blocks.Any(b => b.Index == r && b.IsEnd);
        RungContextRequested?.Invoke(r, end, pt);
    }

    /// <summary>Logic 1.8.1 and the automation port: a right-click at a view point, exactly as the mouse does it.
    /// Returns false when the point is not on a rung.</summary>
    public bool RightClickAt(Point pt)
    {
        var (r, el, leg, addr, isDoc) = HitTest(pt);
        SelectedAddress = addr;
        SelectedDescription = isDoc;
        Select(r, el, leg);
        if (r < 0) return false;
        RaiseContext(r, el, addr, isDoc, pt);
        return true;
    }

    /// <summary>Center of every hit box in view coordinates (zoom applied): rung number area, every instruction body,
    /// address and description label, branch legs, and the END rung. Used by checks and the automation port.</summary>
    public IEnumerable<(int Rung, LadderElement? Element, string? Address, bool IsDescription, bool IsEnd, Point At)> HitPoints()
    {
        foreach (var b in _blocks)
        {
            double y0 = b.Top + b.CommentHeight;
            yield return (b.Index, null, null, false, b.IsEnd, new Point((LadderLayout.LR / 2) * _zoom, (y0 + Math.Min(10, b.Drawing.Height / 2)) * _zoom));
            if (b.IsEnd) continue;
            foreach (var h in b.Drawing.Hits)
                yield return (b.Index, h.Element, h.Address, h.IsDescription, false, new Point((h.X + h.W / 2) * _zoom, (y0 + h.Y + h.H / 2) * _zoom));
        }
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        if (e.KeyModifiers.HasFlag(KeyModifiers.Control))
        {
            SetZoom(_zoom * Math.Pow(1.1, e.Delta.Y), e.GetPosition(this));
            e.Handled = true;
            return;
        }
        base.OnPointerWheelChanged(e);
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        Focus();
        var pt = e.GetPosition(this);
        var (r, el, leg, addr, isDoc) = HitTest(pt);
        SelectedAddress = addr;
        SelectedDescription = isDoc;
        Select(r, el, leg);
        var kind = e.GetCurrentPoint(this).Properties.PointerUpdateKind;
        if (kind == PointerUpdateKind.RightButtonPressed && r >= 0)
        {
            RaiseContext(r, el, addr, isDoc, pt);
            e.Handled = true;
            return;
        }
        if (e.ClickCount >= 2 && r >= 0)
        {
            if (pt.X / _zoom < LadderLayout.LR && el is null && _blocks.Any(b => b.Index == r && !b.IsEnd))
                RungNumberDoubleClicked?.Invoke(r);
            else
                ElementDoubleClicked?.Invoke(r, el);
            _armed = false;
            return;
        }
        if (kind == PointerUpdateKind.LeftButtonPressed && r >= 0
            && _blocks.Any(b => b.Index == r && !b.IsEnd)
            && pt.X / _zoom <= GutterX + GutterR + 4)
        {
            GutterClicked?.Invoke(r);
            e.Handled = true;
            return;
        }
        if (kind == PointerUpdateKind.LeftButtonPressed && el is Instruction && r >= 0 && EditRung == r)
        {
            _armed = true; _downAt = pt; _downEl = el; _downRung = r; _downLeg = null;
        }
        // (help 199352): drag the right leg to move the branch end, or a lower leg's left corner to move the leg.
        else if (kind == PointerUpdateKind.LeftButtonPressed && el is Branch && r >= 0 && EditRung == r && HitAt(pt) is { } bh
                 && (bh.RightRail || bh.Leg is > 0))
        {
            _armed = true; _downAt = pt; _downEl = el; _downRung = r; _downLeg = bh.RightRail ? null : bh.Leg;
        }
        else _armed = false;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (_drag != DragKind.None)
        {
            UpdateDrag(e.GetPosition(this), e.KeyModifiers);
            return;
        }
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            UpdateHoverTip(e.GetPosition(this));
        if (!_armed || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        var pt = e.GetPosition(this);
        if (Math.Abs(pt.X - _downAt.X) < 4 && Math.Abs(pt.Y - _downAt.Y) < 4) return;
        if (_downEl is Branch db)
        {
            _armed = false;
            e.Pointer.Capture(this);
            StartBranchDrag(db, _downRung, _downLeg);
            UpdateDrag(pt, e.KeyModifiers);
            return;
        }
        if (_downEl is not Instruction ins) { _armed = false; return; }
        _armed = false;
        e.Pointer.Capture(this);
        if (e.KeyModifiers.HasFlag(KeyModifiers.Shift))
        {
            var a = ins.Operands.FirstOrDefault(o => o.IsAddress);
            if (a is null) return;
            _drag = DragKind.Address;
            _addressText = a.Text();
        }
        else
        {
            _drag = DragKind.Move;
            _moveIns = ins;
        }
        UpdateDrag(pt, e.KeyModifiers);
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        _armed = false;
        if (_drag == DragKind.None) return;
        e.Pointer.Capture(null);
        FinishDrag(e.GetPosition(this), e.KeyModifiers);
        e.Handled = true;
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        if (_drag != DragKind.None) CancelDrag();
        _armed = false;
    }

    /// <summary>Start a palette (or tab-bar button) drag; the host tracks the pointer and calls UpdateDrag / FinishDrag.</summary>
    public void StartPaletteDrag(string mnemonic)
    {
        CancelDrag();
        _drag = DragKind.Palette;
        _paletteMnemonic = mnemonic;
    }

    public void UpdateDrag(Point pt, KeyModifiers mods)
    {
        if (_drag == DragKind.None) return;
        _copyDrag = mods.HasFlag(KeyModifiers.Control);
        _dropGap = null; _dropIns = null;
        if (_drag is DragKind.Palette or DragKind.Move)
        {
            // Palette inserts, like moves, only onto the rung that is in Edit mode.
            bool editOnly = true;
            _dropGap = NearestGap(pt, editOnly, _drag == DragKind.Move ? _moveIns : null, _copyDrag);
        }
        else if (_drag is DragKind.BranchEnd or DragKind.BranchLeg)
        {
            _branchHot = NearestBranchTarget(pt);
            Cursor = new Cursor(_branchHot is not null ? StandardCursorType.DragMove : StandardCursorType.No);
            InvalidateVisual();
            return;
        }
        else if (_drag == DragKind.Address)
        {
            var (r, el, _, _, _) = HitTest(pt);
            if (r >= 0 && EditRung == r && el is Instruction ins && ins.Operands.Count > 0 && !ReferenceEquals(ins, _downEl))
                _dropIns = (r, ins);
        }
        Cursor = _dropGap is not null || _dropIns is not null
            ? new Cursor(_copyDrag && _drag == DragKind.Move ? StandardCursorType.DragCopy : StandardCursorType.DragMove)
            : new Cursor(StandardCursorType.No);
        InvalidateVisual();
    }

    public void FinishDrag(Point pt, KeyModifiers mods)
    {
        UpdateDrag(pt, mods);
        var kind = _drag; var gap = _dropGap; var destIns = _dropIns;
        var mnemonic = _paletteMnemonic; var addr = _addressText; var move = _moveIns; var from = _downRung; var copy = _copyDrag;
        var bd = _branchDrag; var hot = _branchHot is int hi && bd is not null && hi < _branchTargets.Count ? _branchTargets[hi] : null;
        CancelDrag();
        if (kind is DragKind.BranchEnd or DragKind.BranchLeg)
        {
            if (bd is not null && hot is not null) BranchDropped?.Invoke(bd.Value.Rung, bd.Value.Branch, bd.Value.Leg, hot);
            return;
        }
        if (kind == DragKind.Palette && mnemonic is not null)
        {
            if (gap is { } g) PaletteDropped?.Invoke(g.Rung, g.Gap, mnemonic);
            else PaletteDropMissed?.Invoke();
        }
        else if (kind == DragKind.Move && gap is { } mg && move is not null)
            InstructionMoved?.Invoke(from, move, mg.Rung, mg.Gap, copy);
        else if (kind == DragKind.Address && destIns is { } di && addr is not null)
            AddressDropped?.Invoke(di.Rung, di.Ins, addr);
    }

    public void CancelDrag()
    {
        _drag = DragKind.None; _paletteMnemonic = null; _addressText = null; _moveIns = null;
        _dropGap = null; _dropIns = null; _copyDrag = false;
        _branchDrag = null; _branchTargets.Clear(); _branchHot = null;
        Cursor = Cursor.Default;
        InvalidateVisual();
    }

    /// <summary>Show a green insert marker (for a screenshot or a host-driven preview).</summary>
    public void PreviewGap(int rung, int gap)
    {
        _dropGap = (rung, gap); _dropIns = null;
        InvalidateVisual();
    }

    public Point RungMenuPoint(int index)
    {
        var b = _blocks.FirstOrDefault(x => x.Index == index);
        if (b is null) return new Point(8, 8);
        return new Point((LadderLayout.LR + 10) * _zoom, (b.Top + b.CommentHeight + b.Drawing.WireY) * _zoom);
    }

    (int Rung, int Gap)? NearestGap(Point pt, bool editOnly, Instruction? moving, bool copy)
    {
        double x = pt.X / _zoom, y = pt.Y / _zoom;
        (int, int)? best = null; double bd = 28;
        foreach (var b in _blocks.Where(b => !b.IsEnd))
        {
            if (editOnly && EditRung != b.Index) continue;
            double top = b.Top + b.CommentHeight;
            if (y < b.Top - 10 || y > top + b.Drawing.Height + 10) continue;
            for (int i = 0; i < b.Drawing.Gaps.Count; i++)
            {
                if (moving is not null && !copy && IsNoOpGap(b, i, moving)) continue;
                var g = b.Drawing.Gaps[i];
                double d = Math.Abs(g.X - x) + Math.Abs(top + g.Y - y) * 1.5;
                if (d < bd) { bd = d; best = (b.Index, i); }
            }
        }
        return best;
    }

    bool IsNoOpGap(RungBlock b, int gap, Instruction moving)
    {
        var f = _program?.FindFile(_file);
        if (f is null || b.Index < 0 || b.Index >= f.Rungs.Count || gap >= b.Drawing.Gaps.Count) return false;
        var loc = LadderDocument.Locate(f.Rungs[b.Index].Elements, moving);
        if (loc is null) return false;
        var g = b.Drawing.Gaps[gap];
        return ReferenceEquals(loc.Value.Owner, g.Owner) && (g.Index == loc.Value.Index || g.Index == loc.Value.Index + 1);
    }

    /// <summary>Logic 1.7.11: the element's box in view coordinates (zoom applied), or null when it is not drawn.</summary>
    public Rect? ElementBounds(int rung, LadderElement el)
    {
        var b = _blocks.FirstOrDefault(x => x.Index == rung);
        if (b is null || b.IsEnd) return null;
        var h = b.Drawing.Hits.FirstOrDefault(x => ReferenceEquals(x.Element, el));
        if (h is null) return null;
        return new Rect(h.X * _zoom, (b.Top + b.CommentHeight + h.Y) * _zoom, h.W * _zoom, h.H * _zoom);
    }

    /// <summary>Number of rungs drawn (END rung included) and the END rung index, for arrow-key stepping.</summary>
    public int RungCount => _blocks.Count(x => !x.IsEnd);

    public double RungTop(int index)
    {
        var b = _blocks.FirstOrDefault(x => x.Index == index);
        return b is null ? 0 : b.Top * _zoom;
    }

    public bool IsEndRung(int index) => _blocks.Any(b => b.Index == index && b.IsEnd);

    public override void Render(DrawingContext ctx)
    {
        var bounds = new Rect(0, 0, Bounds.Width, Bounds.Height);
        ctx.FillRectangle(StudioUi.CanvasBrush, bounds);
        if (_program is null)
        {
            var txt = new FormattedText("No program open. File > Open .SLC or Open upload folder.",
                System.Globalization.CultureInfo.CurrentCulture, FlowDirection.LeftToRight, new Typeface(StudioUi.Sans), 14, StudioUi.MutedBrush);
            ctx.DrawText(txt, new Point(12, 12));
            return;
        }
        using var zoom = ctx.PushTransform(Matrix.CreateScale(_zoom, _zoom));
        var f = _program.FindFile(_file);
        foreach (var b in _blocks)
        {
            bool sel = b.Index == SelectedRung && !b.IsEnd;
            bool bad = !b.IsEnd && Unhealthy.ContainsKey(b.Index);
            var w = Math.Max(_totalWidth, b.Drawing.Width);
            var boxH = b.CommentHeight + b.Drawing.Height;
            bool current = !b.IsEnd && CurrentStepRung == b.Index;
            if (current)
                ctx.FillRectangle(new SolidColorBrush(StudioUi.IsDark ? Color.FromRgb(70, 54, 20) : Color.FromRgb(255, 236, 179)), new Rect(0, b.Top, w, boxH));
            if (bad)
                ctx.FillRectangle(new SolidColorBrush(sel ? Color.FromRgb(246, 214, 232) : (StudioUi.IsDark ? Color.FromRgb(58, 30, 32) : Color.FromRgb(255, 232, 232))), new Rect(0, b.Top, w, boxH));
            else if (sel && !current)
                ctx.FillRectangle(new SolidColorBrush(StudioUi.IsDark ? Color.FromRgb(30, 42, 58) : Color.FromRgb(232, 240, 248)), new Rect(0, b.Top, w, boxH));
            if (b.CommentHeight > 0 && f is not null)
            {
                double ty = b.Top + 2;
                if (f.Rungs[b.Index].NotVerified is not null)
                {
                    foreach (var line in WrapComment(NotVerifiedText(f.Rungs[b.Index])))
                    {
                        ctx.DrawText(Fmt(line, 11, new SolidColorBrush(Color.FromRgb(200, 30, 30)), bold: true), new Point(LadderLayout.LR + 4, ty));
                        ty += CommentLine;
                    }
                    ty += 4;
                }
                if (ShowComments && !string.IsNullOrWhiteSpace(f.Rungs[b.Index].Comment))
                foreach (var line in WrapComment(f.Rungs[b.Index].Comment!))
                {
                    var ft = Fmt(line, 11, StudioUi.CommentBrush, italic: true);
                    ctx.DrawText(ft, new Point(LadderLayout.LR + 4, ty));
                    ty += CommentLine;
                }
            }
            using var shift = ctx.PushTransform(Matrix.CreateTranslation(0, b.Top + b.CommentHeight));
            DrawPrims(ctx, b.Drawing, Live?.Online == true ? b.Drawing.Hits : null, Live?.Online == true ? Energized : null);
            if (ForceState is { } fs && !b.IsEnd) DrawForces(ctx, b, fs);
            if (bad)
            {
                var pen = new Pen(new SolidColorBrush(Color.FromRgb(200, 30, 30)), 2.5);
                if (b.Drawing.Lines.Count == 0)
                    ctx.DrawLine(pen, new Point(LadderLayout.LR, b.Drawing.WireY), new Point(b.Drawing.Width - (LadderLayout.W - LadderLayout.RR), b.Drawing.WireY));
                else foreach (var (ly, x1, x2) in b.Drawing.Lines)
                    ctx.DrawLine(pen, new Point(x1, ly), new Point(x2, ly));
            }
            char? mark = RungMarkers is { } mk && mk.TryGetValue(b.Index, out var ch) ? ch
                : (EditRung == b.Index || ErrorRungs.Contains(b.Index) ? 'e' : (char?)null);
            if (!b.IsEnd && mark is char marker)
            {
                var brush = char.IsUpper(marker)
                    ? StudioUi.InfoBrush
                    : StudioUi.OkBrush;
                float ey = (float)b.Drawing.WireY - 20;
                for (double y = ey; y < b.Drawing.Height - 10; y += 22)
                {
                    var e = Fmt(marker.ToString(), 12, brush, bold: true);
                    ctx.DrawText(e, new Point(LadderLayout.LR - 11, y));
                    ctx.DrawText(e, new Point(b.Drawing.Width - (LadderLayout.W - LadderLayout.RR) + 3, y));
                }
            }
            if (!b.IsEnd && f is not null && b.Index < f.Rungs.Count && f.Rungs[b.Index].Elements.Count == 0)
            {
                var emp = Fmt(f.Rungs[b.Index].RawBody is not null ? "(undecoded rung: kept as read, raw bytes above; not editable)" : "(empty rung: select it, then click an instruction in the bar)", 11, StudioUi.MutedBrush, italic: true);
                ctx.DrawText(emp, new Point(LadderLayout.LR + 30, b.Drawing.WireY - 17));
            }
            if (_dropGap is { } dg && dg.Rung == b.Index && dg.Gap < b.Drawing.Gaps.Count)
            {
                var gp = b.Drawing.Gaps[dg.Gap];
                var dropMark = StudioUi.OkBrush;
                ctx.FillRectangle(dropMark, new Rect(gp.X - 2.5, gp.Y - 16, 5, 32));
                ctx.DrawLine(new Pen(dropMark, 3.5), new Point(gp.X, gp.Y - 16), new Point(gp.X, gp.Y + 16));
            }
            DrawBranchTargets(ctx, b);
            if (_dropIns is { } di && di.Rung == b.Index)
            {
                var ap = new Pen(new SolidColorBrush(Color.FromRgb(0, 150, 0)), 2.5);
                foreach (var h in b.Drawing.Hits.Where(x => ReferenceEquals(x.Element, di.Ins)))
                    ctx.DrawRectangle(null, ap, new Rect(h.X + 1, h.Y, Math.Max(1, h.W - 2), h.H));
            }
            DrawRailsAndNumber(ctx, b, sel, f);
            DrawBreakpointGutter(ctx, b);
            foreach (var h in b.Drawing.Hits.Where(x => x.Element is Instruction && ErrorElements.Contains(x.Element)))
                ctx.DrawRectangle(null, new Pen(StudioUi.IsDark ? StudioUi.DangerBrush : Brushes.Black, 1.5), new Rect(h.X - 1, h.Y - 2, h.W + 2, h.H + 4));
            if (DiffElements.Count > 0)
                foreach (var de in DiffElements)
                    if (b.Drawing.Hits.Where(x => ReferenceEquals(x.Element, de) && !x.IsDescription).OrderByDescending(x => x.W * x.H).FirstOrDefault() is { } dh)
                        ctx.DrawRectangle(null, new Pen(DiffBrush, 2.5), new Rect(dh.X - 2, dh.Y - 3, dh.W + 4, dh.H + 6));
            // Selected instruction: always a visible outline on the body hit (Logic 1.7.12, TIA accent in dark).
            // Body hits carry Address = firstAddr, so the 1.7.11 path (outline only when Address is null) never
            // drew a border after a Cross Reference jump, which always sets SelectedAddress. Address text is also
            // highlighted when it matches.
            var selOutline = new Pen(StudioUi.IsDark ? StudioUi.AccentBrush : Brushes.Black, 2);
            if (sel && SelectedElement is Instruction)
            {
                // Outline only the body hit (largest). Word and bit bands are also operand hits
                // and must not each get their own selection box.
                var body = b.Drawing.Hits.Where(x => ReferenceEquals(x.Element, SelectedElement) && !x.IsDescription)
                    .OrderByDescending(x => x.W * x.H).FirstOrDefault();
                if (body is not null)
                    ctx.DrawRectangle(null, selOutline, new Rect(body.X - 1, body.Y - 2, body.W + 2, body.H + 4));
                if (!string.IsNullOrEmpty(SelectedAddress) && !SelectedDescription)
                {
                    foreach (var h in b.Drawing.Hits.Where(x => ReferenceEquals(x.Element, SelectedElement)))
                    {
                        foreach (var t in b.Drawing.Prims.OfType<TextPrim>().Where(t =>
                                     CrossReference.DisplayAddressMatches(t.Text, SelectedAddress)
                                     && t.X >= h.X - 4 && t.X <= h.X + h.W + 4 && t.Y >= h.Y - 2 && t.Y <= h.Y + h.H + 6))
                        {
                            IBrush addrFg = StudioUi.IsDark ? new SolidColorBrush(StudioUi.TiaNavy) : Brushes.White;
                            IBrush addrBg = StudioUi.IsDark ? StudioUi.AccentBrush : Brushes.Black;
                            var ft = Fmt(t.Text, t.Size, addrFg, t.Bold, t.Italic);
                            double x = t.Anchor == TextAnchor.Middle ? t.X - ft.Width / 2 : t.Anchor == TextAnchor.End ? t.X - ft.Width : t.X;
                            double y = t.Y - ft.Baseline;
                            ctx.FillRectangle(addrBg, new Rect(x - 2, y - 1, ft.Width + 4, ft.Height + 2));
                            ctx.DrawText(ft, new Point(x, y));
                        }
                    }
                }
            }
            else if (sel && SelectedElement is not null)
            {
                var leg = SelectedElement is Branch ? SelectedLeg : null;
                var pen = new Pen(StudioUi.IsDark ? StudioUi.AccentBrush : Brushes.Black, 2) { DashStyle = DashStyle.Dash };
                foreach (var h in b.Drawing.Hits.Where(x => ReferenceEquals(x.Element, SelectedElement) && x.Leg == leg))
                    ctx.DrawRectangle(null, pen, new Rect(h.X + 1, h.Y, Math.Max(1, h.W - 2), h.H));
            }
        }
    }

    void DrawForces(DrawingContext ctx, RungBlock b, Func<Instruction, char?> fs)
    {
        var pen = new Pen(ForceBrush, 2);
        foreach (var g in b.Drawing.Hits.Where(h => h.Element is Instruction && !h.IsDescription).GroupBy(h => h.Element))
        {
            if (fs((Instruction)g.Key) is not char c) continue;
            var h = g.OrderByDescending(x => x.W * x.H).First();
            ctx.DrawRectangle(null, pen, new Rect(h.X - 3, h.Y - 4, h.W + 6, h.H + 8));
            var t = Fmt(c == '1' ? "Forced On" : "Forced Off", 10, ForceBrush, bold: true);
            ctx.DrawText(t, new Point(h.X + (h.W - t.Width) / 2, h.Y - 4 - t.Height));
        }
    }

    /// <summary>Run-mode power rails: solid green, thick, in Remote Run / Run only (RSLogix capture 2026-11-24);
    /// not green in REMOTE PROG. Rung numbers are green text in Run (CONFIRMED, 3:46 PM Download shot). Selected rung
    /// number: black outline box online (3:43 PM), solid red fill offline (3:47 PM; white text on the red is Logic's choice).</summary>
    const double GutterX = 10, GutterR = 5;

    void DrawBreakpointGutter(DrawingContext ctx, RungBlock b)
    {
        if (b.IsEnd) return;
        double cy = b.Drawing.WireY;
        var center = new Point(GutterX, cy);
        bool set = RungBreakpoints.Contains(b.Index);
        var color = !BreakpointsEnabled
            ? (set ? Color.FromRgb(150, 130, 130) : Color.FromRgb(170, 170, 170))
            : (set ? Color.FromRgb(196, 40, 40) : Color.FromRgb(120, 120, 120));
        var brush = new SolidColorBrush(color);
        var pen = new Pen(brush, 1.2);
        // Diamond in the gutter; filled when a breakpoint is set. Greyed when extras are disabled, never hidden.
        var geo = new StreamGeometry();
        using (var g = geo.Open())
        {
            g.BeginFigure(new Point(center.X, center.Y - GutterR), set);
            g.LineTo(new Point(center.X + GutterR, center.Y));
            g.LineTo(new Point(center.X, center.Y + GutterR));
            g.LineTo(new Point(center.X - GutterR, center.Y));
            g.EndFigure(true);
        }
        ctx.DrawGeometry(set ? brush : null, pen, geo);
    }

    void DrawRailsAndNumber(DrawingContext ctx, RungBlock b, bool sel, ProgramFile? f)
    {
        bool online = Live?.Online == true;
        bool run = online && OnlineBar.IsRun(Live?.ModeCode);
        double rr = b.Drawing.Width - (LadderLayout.W - LadderLayout.RR);
        if (run)
        {
            var rail = new Pen(PowerGreen, 5);
            ctx.DrawLine(rail, new Point(LadderLayout.LR, 0), new Point(LadderLayout.LR, b.Drawing.Height));
            ctx.DrawLine(rail, new Point(rr, 0), new Point(rr, b.Drawing.Height));
        }
        if (!run && !sel) return;
        var num = Fmt(b.Index.ToString("0000", System.Globalization.CultureInfo.InvariantCulture), 12, Brushes.Black, bold: true);
        double right = LadderLayout.LR - 8, top = b.Drawing.WireY + 4 - num.Baseline;
        var box = new Rect(right - num.Width - 3, top - 1, num.Width + 6, num.Height + 2);
        if (sel && !online)
        {
            ctx.FillRectangle(new SolidColorBrush(Color.FromRgb(220, 0, 0)), box);
            ctx.DrawText(Fmt(b.Index.ToString("0000", System.Globalization.CultureInfo.InvariantCulture), 12, Brushes.White, bold: true), new Point(right - num.Width, top));
            return;
        }
        if (run)
        {
            ctx.FillRectangle(StudioUi.CanvasBrush, box);
            ctx.DrawText(Fmt(b.Index.ToString("0000", System.Globalization.CultureInfo.InvariantCulture), 12, PowerGreen, bold: true), new Point(right - num.Width, top));
        }
        if (sel && online) ctx.DrawRectangle(null, new Pen(StudioUi.IsDark ? StudioUi.AccentBrush : Brushes.Black, 1.2), box);
    }

    static FormattedText Fmt(string text, double size, IBrush brush, bool bold = false, bool italic = false)
    {
        var weight = bold ? FontWeight.Bold : FontWeight.Normal;
        var slant = italic ? FontStyle.Italic : FontStyle.Normal;
        return new FormattedText(text, System.Globalization.CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
            new Typeface(StudioUi.Sans, slant, weight), size, brush);
    }

    static Color Hex(string c)
    {
        var s = c.TrimStart('#');
        if (s.Length == 3) s = string.Concat(s.Select(ch => $"{ch}{ch}"));
        return Color.FromRgb(Convert.ToByte(s[..2], 16), Convert.ToByte(s[2..4], 16), Convert.ToByte(s[4..6], 16));
    }

    static IBrush PowerGreen => StudioUi.WireOnBrush;

    public static void DrawPrims(DrawingContext ctx, RungDrawing d, IReadOnlyList<HitRegion>? hits = null, HashSet<LadderElement>? hot = null)
    {
        bool On(double x1, double y1, double x2, double y2)
        {
            if (hits is null) return false;
            double l = Math.Min(x1, x2), t = Math.Min(y1, y2), r = Math.Max(x1, x2), b = Math.Max(y1, y2);
            // EN/DN stubs follow their live control word bit, not rung power (RSLogix 500 behavior).
            foreach (var s in d.Status)
            {
                if (l >= s.X && r <= s.X + s.W && t >= s.Y && b <= s.Y + s.H) return s.On == true;
            }
            if (hot is null || hot.Count == 0) return false;
            foreach (var h in hits)
            {
                if (!hot.Contains(h.Element)) continue;
                if (r >= h.X && l <= h.X + h.W && b >= h.Y && t <= h.Y + h.H) return true;
            }
            return false;
        }
        foreach (var p in d.Prims)
        {
            switch (p)
            {
                case LinePrim l:
                    {
                        bool on = On(l.X1, l.Y1, l.X2, l.Y2);
                        if (on)
                            ctx.DrawLine(new Pen(StudioUi.WireOnGlowBrush, l.Width + 4) { LineCap = PenLineCap.Round }, new Point(l.X1, l.Y1), new Point(l.X2, l.Y2));
                        ctx.DrawLine(new Pen(on ? PowerGreen : StudioUi.WireBrush, l.Width) { LineCap = PenLineCap.Round }, new Point(l.X1, l.Y1), new Point(l.X2, l.Y2));
                        break;
                    }
                case RectPrim r:
                    {
                        bool on = On(r.X, r.Y, r.X + r.W, r.Y + r.H);
                        var fill = StudioUi.PrimFill(r.Fill);
                        var pen = new Pen(on ? PowerGreen : StudioUi.BoxBorderBrush, r.StrokeWidth);
                        var rect = new Rect(r.X, r.Y, r.W, r.H);
                        if (r.W >= 12 && r.H >= 10)
                            ctx.DrawRectangle(fill, pen, new RoundedRect(rect, 3));
                        else
                            ctx.DrawRectangle(fill, pen, rect);
                        break;
                    }
                case QuadPrim q:
                    {
                        var geo = new StreamGeometry();
                        using (var gc = geo.Open())
                        {
                            gc.BeginFigure(new Point(q.X0, q.Y0), false);
                            // quadratic as cubic
                            var c1 = new Point(q.X0 + 2.0 / 3 * (q.Cx - q.X0), q.Y0 + 2.0 / 3 * (q.Cy - q.Y0));
                            var c2 = new Point(q.X1 + 2.0 / 3 * (q.Cx - q.X1), q.Y1 + 2.0 / 3 * (q.Cy - q.Y1));
                            gc.CubicBezierTo(c1, c2, new Point(q.X1, q.Y1));
                            gc.EndFigure(false);
                        }
                        ctx.DrawGeometry(null, new Pen(On(q.X0, q.Y0, q.X1, q.Y1) ? PowerGreen : StudioUi.WireBrush, q.Width), geo);
                        break;
                    }
                case TextPrim t:
                    {
                        bool live = !t.Italic && On(t.X - 2, t.Y - t.Size, t.X + 2, t.Y);
                        var brush = live ? PowerGreen : StudioUi.PrimText(t.Fill);
                        var ft = Fmt(t.Text, t.Size, brush, t.Bold, t.Italic);
                        double x = t.X;
                        if (t.Anchor == TextAnchor.Middle) x -= ft.Width / 2;
                        else if (t.Anchor == TextAnchor.End) x -= ft.Width;
                        // TextPrim.Y is the baseline (WinForms used cell ascent). FormattedText draws from top.
                        double y = t.Y - ft.Baseline;
                        ctx.DrawText(ft, new Point(x, y));
                        break;
                    }
            }
        }
    }
}
