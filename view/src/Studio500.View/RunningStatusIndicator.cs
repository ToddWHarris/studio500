using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;
using Studio500.View.Comms;

namespace Studio500.View;

/// <summary>0.3.12.1: Studio 500 Logic's 2x2 green running-status indicator, identical look and timing
/// (RunIndicatorModel holds the colors, opacity, geometry and steps). 28x28 default, 20x20 compact. The 250 ms timer
/// runs only in Running and stops when detached, so it costs nothing when idle.</summary>
public sealed class RunningStatusIndicator : Grid
{
    readonly Border[] _cells = new Border[RunIndicatorModel.Cells];
    DispatcherTimer? _timer;
    bool _attached;
    public RunIndicatorState State { get; private set; } = RunIndicatorState.Stopped;
    public int ActiveIndex { get; private set; }
    public bool Compact { get; }
    /// <summary>True while the step timer runs (tests).</summary>
    public bool Animating => _timer is { IsEnabled: true };

    public RunningStatusIndicator(bool compact = false)
    {
        Compact = compact;
        var g = RunIndicatorModel.Geometry(compact);
        Width = g.Size; Height = g.Size;
        RowDefinitions = new RowDefinitions("*,*");
        ColumnDefinitions = new ColumnDefinitions("*,*");
        for (int i = 0; i < _cells.Length; i++)
        {
            var (r, c) = RunIndicatorModel.Cell(i);
            var b = new Border { Margin = new Thickness(g.CellMargin), CornerRadius = new CornerRadius(g.CornerRadius) };
            SetRow(b, r); SetColumn(b, c);
            _cells[i] = b;
            Children.Add(b);
        }
        Apply();
        AttachedToVisualTree += (_, _) => { _attached = true; UpdateTimer(); };
        DetachedFromVisualTree += (_, _) => { _attached = false; UpdateTimer(); };
    }

    public void SetState(RunIndicatorState s, string? tip = null)
    {
        if (tip is not null) ToolTip.SetTip(this, tip);
        if (s == State) return;
        State = s;
        if (s == RunIndicatorState.Running) ActiveIndex = 0;
        Apply();
        UpdateTimer();
    }

    void UpdateTimer()
    {
        bool want = _attached && State == RunIndicatorState.Running;
        if (want && _timer is null)
        {
            _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(RunIndicatorModel.StepMs) };
            _timer.Tick += (_, _) => Step();
            _timer.Start();
        }
        else if (!want && _timer is not null)
        {
            _timer.Stop();
            _timer = null;
        }
    }

    /// <summary>One 250 ms step (the timer calls it; tests may too).</summary>
    public void Step()
    {
        if (State != RunIndicatorState.Running) return;
        ActiveIndex = RunIndicatorModel.Next(ActiveIndex);
        Apply();
    }

    void Apply()
    {
        var op = RunIndicatorModel.Opacity(State);
        for (int i = 0; i < _cells.Length; i++)
        {
            var c = RunIndicatorModel.CellColor(State, i, ActiveIndex);
            _cells[i].Background = new SolidColorBrush(Color.FromArgb(c.A, c.R, c.G, c.B));
            _cells[i].Opacity = op;
        }
    }

    /// <summary>The current color of cell i (tests).</summary>
    public Color CellColor(int i) => ((SolidColorBrush)_cells[i].Background!).Color;
    public double CellOpacity(int i) => _cells[i].Opacity;
}
