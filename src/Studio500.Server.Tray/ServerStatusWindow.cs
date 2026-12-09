// Copyright (c) Bartlow Enterprises Ltd. All rights reserved.
// Studio 500 Server status window (Launcher 1.1.16 / Server 1.0.7): RSLinx-style live status.
// Opening this window does not start the Server. Closing it while the Server is running hides the window to the tray. Closing it while the Server is stopped ends the status process.
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Studio500.Core.Studio;
using Studio500.Desktop;

namespace Studio500.Server.Tray;

public sealed class ServerStatusWindow : Window
{
    readonly RunningStatusBadge _badge;
    readonly TextBlock _stateText;
    readonly TextBlock _endpointText;
    readonly TextBlock _portText;
    readonly TextBlock _pidText;
    readonly TextBlock _clientsText;
    readonly TextBox _log;
    readonly ScrollViewer _logScroll;
    readonly Button _start;
    readonly Button _stop;
    readonly Button _restart;
    readonly DispatcherTimer _timer;
    int? _pid;
    bool _busy;
    bool _logStick = true;
    string _lastLog = "\0";

    public ServerStatusWindow()
    {
        Title = "Studio 500 Server";
        Width = 640;
        Height = 440;
        MinWidth = 520;
        MinHeight = 360;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        CanResize = true;
        _badge = new RunningStatusBadge(RunningStatusIndicator.Default)
        {
            What = "Studio 500 Server",
            VerticalAlignment = VerticalAlignment.Center
        };
        _stateText = new TextBlock
        {
            FontSize = 16,
            FontWeight = FontWeight.SemiBold,
            VerticalAlignment = VerticalAlignment.Center,
            TextWrapping = TextWrapping.Wrap
        };
        _endpointText = FieldValue();
        _portText = FieldValue();
        _pidText = FieldValue();
        _clientsText = FieldValue();
        _clientsText.TextWrapping = TextWrapping.Wrap;
        _log = new TextBox
        {
            IsReadOnly = true,
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap,
            FontFamily = StudioUi.Mono,
            FontSize = 11,
            BorderThickness = new Thickness(0),
            Background = Brushes.Transparent
        };
        ScrollViewer.SetHorizontalScrollBarVisibility(_log, ScrollBarVisibility.Auto);
        ScrollViewer.SetVerticalScrollBarVisibility(_log, ScrollBarVisibility.Disabled);
        _logScroll = new ScrollViewer
        {
            Content = _log,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto
        };
        _logScroll.PropertyChanged += (_, e) =>
        {
            if (e.Property == ScrollViewer.OffsetProperty && _logScroll.Extent.Height > 0)
            {
                double view = _logScroll.Viewport.Height;
                double max = Math.Max(0, _logScroll.Extent.Height - view);
                _logStick = _logScroll.Offset.Y >= max - 8;
            }
        };
        _start = ActionButton("Start");
        _stop = ActionButton("Stop");
        _restart = ActionButton("Restart");
        _start.Click += (_, _) => _ = StartAsync();
        _stop.Click += (_, _) => _ = StopAsync(confirm: true);
        _restart.Click += (_, _) => _ = RestartAsync();

        Paint();
        StudioUi.Changed += Paint;
        Closed += (_, _) => StudioUi.Changed -= Paint;

        Content = BuildBody();
        Paint();
        _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(750) };
        _timer.Tick += (_, _) => Tick();
        Opened += (_, _) =>
        {
            WindowCentering.Center(this);
            Tick();
            _timer.Start();
        };
        Closed += (_, _) => _timer.Stop();
    }

    Control BuildBody()
    {
        var header = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 12,
            Children = { _badge, _stateText }
        };
        var grid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,*"),
            RowDefinitions = new RowDefinitions("Auto,Auto,Auto,Auto"),
            RowSpacing = 6,
            ColumnSpacing = 12
        };
        void Row(int r, string label, TextBlock value)
        {
            var l = new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Top };
            Tool.applyMuted(l);
            Grid.SetRow(l, r); Grid.SetColumn(l, 0);
            Grid.SetRow(value, r); Grid.SetColumn(value, 1);
            grid.Children.Add(l);
            grid.Children.Add(value);
        }
        Row(0, "Endpoint", _endpointText);
        Row(1, "Port", _portText);
        Row(2, "PID", _pidText);
        Row(3, "Clients", _clientsText);

        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Spacing = 8,
            Children = { _start, _stop, _restart }
        };

        var logFrame = new Border
        {
            Child = _logScroll,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(4),
            Padding = new Thickness(6),
            MinHeight = 180
        };
        _logFrame = logFrame;

        var logLabel = new TextBlock { Text = "Log", Margin = new Thickness(0, 8, 0, 4) };
        Tool.applyMuted(logLabel);
        _logLabel = logLabel;

        return new DockPanel
        {
            Margin = new Thickness(16),
            LastChildFill = true,
            Children =
            {
                Place(header, Avalonia.Controls.Dock.Top),
                Place(new Border { Height = 12 }, Avalonia.Controls.Dock.Top),
                Place(grid, Avalonia.Controls.Dock.Top),
                Place(new Border { Height = 12 }, Avalonia.Controls.Dock.Top),
                Place(buttons, Avalonia.Controls.Dock.Bottom),
                Place(logLabel, Avalonia.Controls.Dock.Top),
                Place(logFrame, Avalonia.Controls.Dock.Top)
            }
        };
    }

    Border _logFrame = null!;
    TextBlock _logLabel = null!;

    static Control Place(Control c, Avalonia.Controls.Dock d) { DockPanel.SetDock(c, d); return c; }

    static TextBlock FieldValue() => new()
    {
        VerticalAlignment = VerticalAlignment.Top,
        TextWrapping = TextWrapping.Wrap,
        FontFamily = StudioUi.Mono
    };

    static Button ActionButton(string label) => new()
    {
        Content = label,
        MinWidth = 96,
        Padding = new Thickness(12, 6)
    };

    void Paint()
    {
        Background = StudioUi.RegionBrush;
        _stateText.Foreground = StudioUi.TextBrush;
        _endpointText.Foreground = StudioUi.TextBrush;
        _portText.Foreground = StudioUi.TextBrush;
        _pidText.Foreground = StudioUi.TextBrush;
        _clientsText.Foreground = StudioUi.TextBrush;
        _log.Foreground = StudioUi.TextBrush;
        _log.CaretBrush = StudioUi.TextBrush;
        if (_logFrame is not null)
        {
            _logFrame.Background = StudioUi.CanvasBrush;
            _logFrame.BorderBrush = StudioUi.LineBrush;
        }
        if (_logLabel is not null) _logLabel.Foreground = StudioUi.MutedBrush;
    }

    public Snapshot Last { get; private set; }

    public void Tick()
    {
        if (ServerTraySupport.ConsumeUiExit())
        {
            if (Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime life)
                life.Shutdown(0);
            return;
        }
        if (ServerTraySupport.ConsumeRaise())
        {
            Show();
            WindowState = WindowState.Normal;
            Activate();
            WindowCentering.Center(this);
        }
        var live = ServerTraySupport.FindRunning();
        int? livePid = live?.Pid;
        string? liveListen = live?.Listen;
        string? liveEndpoint = live?.Endpoint;
        int liveSessions = live?.Sessions ?? 0;
        var liveNames = live?.SessionNames;
        string? liveStatus = live?.Status;
        bool running = live is { ListenerUp: true };
        _pid = livePid;
        var status = liveStatus ?? (live is null ? "Stopped" : "Starting");
        var state = RunningStatusIndicator.ForService(running, status);
        _badge.SetState(state);
        _stateText.Text = "Studio 500 Server  " + RunningStatusIndicator.Word(state);
        _endpointText.Text = running && !string.IsNullOrWhiteSpace(liveEndpoint) ? liveEndpoint
            : running && !string.IsNullOrWhiteSpace(liveListen) ? liveListen
            : "Not running";
        var port = ServerTraySupport.PortOf(liveListen) ?? ServerTraySupport.PortOf(liveEndpoint);
        _portText.Text = running && port is int p ? p.ToString() : "-";
        _pidText.Text = running && livePid is > 0 ? livePid.Value.ToString() : "-";
        int sessions = running ? Math.Max(0, liveSessions) : 0;
        var names = running ? liveNames : null;
        if (!running) _clientsText.Text = "0";
        else if (names is { Length: > 0 })
            _clientsText.Text = sessions + (sessions == 1 ? " session" : " sessions") + "\n" + string.Join("\n", names);
        else
            _clientsText.Text = sessions.ToString();

        var st = ServerTraySupport.ReadStatus();
        var logPath = ServerTraySupport.ResolveLogPath(st);
        var logText = ServerTraySupport.TailLog(logPath);
        if (logText != _lastLog)
        {
            _lastLog = logText;
            _log.Text = string.IsNullOrEmpty(logText) ? (running ? "(waiting for log lines)" : "") : logText;
            if (_logStick)
                Dispatcher.UIThread.Post(() => _logScroll.ScrollToEnd(), DispatcherPriority.Background);
        }

        bool canStart = !_busy && !running;
        bool canStop = !_busy && live is not null;
        _start.IsEnabled = canStart;
        _stop.IsEnabled = canStop;
        _restart.IsEnabled = canStop;
        Last = new Snapshot(running, live?.Pid, _endpointText.Text, _pidText.Text, sessions, state, _log.Text ?? "", IsVisible, Position, Bounds.Size);
    }

    public async Task StartAsync()
    {
        if (_busy) return;
        _busy = true;
        _start.IsEnabled = false;
        try
        {
            var already = ServerTraySupport.FindRunning();
            if (already is { Pid: > 0 }) { Tick(); return; }
            ServerTraySupport.StartHeadlessServer();
            var until = DateTime.UtcNow.AddSeconds(20);
            while (DateTime.UtcNow < until)
            {
                Tick();
                if (Last.Running && Last.Pid is > 0) break;
                await Task.Delay(250);
            }
        }
        catch (Exception ex)
        {
            _stateText.Text = "Studio 500 Server  could not start";
            _clientsText.Text = ex.Message;
        }
        finally { _busy = false; Tick(); }
    }

    public async Task StopAsync(bool confirm)
    {
        if (_busy) return;
        if (ServerTraySupport.FindRunning() is not { } live) { Tick(); return; }
        if (confirm && live.Sessions > 0)
        {
            var ok = await Confirm("Stop Studio 500 Server?\n" + live.Sessions + (live.Sessions == 1 ? " client is" : " clients are") + " connected.");
            if (!ok) return;
        }
        _busy = true;
        try
        {
            await ServerTraySupport.StopHeadlessServer(live.Pid);
        }
        finally { _busy = false; Tick(); }
    }

    public async Task RestartAsync()
    {
        if (_busy) return;
        if (ServerTraySupport.FindRunning() is { } live)
        {
            if (live.Sessions > 0)
            {
                var ok = await Confirm("Restart Studio 500 Server?\n" + live.Sessions + (live.Sessions == 1 ? " client is" : " clients are") + " connected.");
                if (!ok) return;
            }
            _busy = true;
            try { await ServerTraySupport.StopHeadlessServer(live.Pid); }
            finally { _busy = false; }
        }
        await StartAsync();
    }

    async Task<bool> Confirm(string message)
    {
        var tcs = new TaskCompletionSource<bool>();
        var w = new Window
        {
            Title = "Studio 500 Server",
            Width = 420,
            SizeToContent = SizeToContent.Height,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            CanResize = false
        };
        var yes = new Button { Content = "Stop", MinWidth = 90 };
        var no = new Button { Content = "Cancel", MinWidth = 90 };
        yes.Click += (_, _) => { tcs.TrySetResult(true); w.Close(); };
        no.Click += (_, _) => { tcs.TrySetResult(false); w.Close(); };
        w.Closed += (_, _) => tcs.TrySetResult(false);
        w.Content = new StackPanel
        {
            Margin = new Thickness(16),
            Spacing = 12,
            Children =
            {
                new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap },
                new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    Spacing = 8,
                    HorizontalAlignment = HorizontalAlignment.Right,
                    Children = { no, yes }
                }
            }
        };
        w.Opened += (_, _) => no.Focus();
        await w.ShowDialog(this);
        return await tcs.Task;
    }

    public readonly record struct Snapshot(
        bool Running,
        int? Pid,
        string Endpoint,
        string PidText,
        int Sessions,
        RunState Indicator,
        string Log,
        bool Visible,
        PixelPoint Position,
        Size Bounds);
}

file static class Tool
{
    public static void applyMuted(TextBlock t) => t.Foreground = StudioUi.MutedBrush;
}
