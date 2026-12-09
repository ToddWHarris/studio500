// Copyright (c) Bartlow Enterprises Ltd. All rights reserved.
// The shared 2x2 running-status indicator control. Exact copy of the Logic editor glyph
// (EditorChrome OfflineBadge / SetComms): a 2x2 Grid, equal star rows and columns, each square a Border.
// Colors, opacity, geometry and timing come from Studio500.Core.Studio.RunningStatusIndicator (tested by Verify).
// Linked into Studio500.Launcher, Studio500.Server.Tray and the Emulator UI so every module uses the same widget.
// Two drive modes: Self-timed (SetState; a 250 ms DispatcherTimer steps 0 -> 1 -> 2 -> 3 -> 0 while Running and the control
// is in a visible window, and stops when it leaves the visual tree, so a closed window leaves no timer) or poll-driven
// (Show(state, step), used by the Logic editor where each good poll steps the lit square).
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;
using Studio500.Core.Studio;

namespace Studio500.Desktop;

public sealed class RunningStatusBadge : Grid
{
    readonly Border[] _cells = new Border[RunningStatusIndicator.Cells];
    DispatcherTimer? _timer;
    bool _attached;
    bool _selfTimed;

    public RunState State { get; private set; } = RunState.Stopped;
    public long Step { get; private set; }
    public RunGeometry Geometry { get; }
    /// <summary>True while the 250 ms timer exists and runs (checks: no leaked timers after a window closes).</summary>
    public bool TimerRunning => _timer?.IsEnabled == true;
    /// <summary>Optional label for the tooltip, for example "Studio 500 Server".</summary>
    public string? What { get; set; }

    public RunningStatusBadge() : this(RunningStatusIndicator.Default) { }

    public RunningStatusBadge(RunGeometry geometry)
    {
        Geometry = geometry;
        Width = geometry.Size;
        Height = geometry.Size;
        ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
        ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
        RowDefinitions.Add(new RowDefinition(GridLength.Star));
        RowDefinitions.Add(new RowDefinition(GridLength.Star));
        int i = 0;
        for (int r = 0; r < 2; r++)
        for (int c = 0; c < 2; c++, i++)
        {
            var cell = new Border { CornerRadius = new CornerRadius(geometry.CornerRadius), Margin = new Thickness(geometry.Margin) };
            SetRow(cell, r);
            SetColumn(cell, c);
            Children.Add(cell);
            _cells[i] = cell;
        }
        Paint();
    }

    /// <summary>The four squares (0 top-left, 1 top-right, 2 bottom-left, 3 bottom-right), for checks.</summary>
    public IReadOnlyList<Border> CellBorders => _cells;

    /// <summary>Self-timed mode: Running animates on its own 250 ms timer; Stopped and Fault are static.</summary>
    public void SetState(RunState state)
    {
        _selfTimed = true;
        if (state == State && (state != RunState.Running || TimerRunning || !_attached)) return;
        State = state;
        if (state != RunState.Running) Step = 0;
        Paint();
        UpdateTimer();
    }

    /// <summary>Poll-driven mode (Logic): show one frame; the caller supplies the step (for example the poll count).</summary>
    public void Show(RunState state, long step)
    {
        _selfTimed = false;
        StopTimer();
        State = state;
        Step = step;
        Paint();
    }

    /// <summary>Advance one step (the timer tick; also used by checks).</summary>
    public void Tick()
    {
        if (State != RunState.Running) return;
        Step = RunningStatusIndicator.Next((int)(Step % RunningStatusIndicator.Cells));
        Paint();
    }

    void Paint()
    {
        for (int i = 0; i < _cells.Length; i++)
        {
            var look = RunningStatusIndicator.Cell(State, Step, i);
            _cells[i].Background = new SolidColorBrush(Color.FromArgb(look.A, look.R, look.G, look.B));
            _cells[i].Opacity = look.Opacity;
        }
        if (What is not null) ToolTip.SetTip(this, What + ": " + RunningStatusIndicator.Word(State));
    }

    void UpdateTimer()
    {
        if (_selfTimed && _attached && State == RunState.Running)
        {
            if (_timer is null)
            {
                _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(RunningStatusIndicator.StepMs) };
                _timer.Tick += OnTick;
            }
            if (!_timer.IsEnabled) _timer.Start();
        }
        else StopTimer();
    }

    void OnTick(object? sender, EventArgs e) => Tick();

    void StopTimer()
    {
        if (_timer is null) return;
        _timer.Stop();
        _timer.Tick -= OnTick;
        _timer = null;
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _attached = true;
        UpdateTimer();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        _attached = false;
        StopTimer();
        base.OnDetachedFromVisualTree(e);
    }
}
