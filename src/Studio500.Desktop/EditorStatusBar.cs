// Copyright (c) Bartlow Enterprises Ltd. All rights reserved.
// Bottom status bar: mode, online, IP:port, node, fault S:6, poll rate, write state, message.
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Media;
using Studio500.Ladder;

namespace Studio500.Desktop;

/// <summary>Logic 1.7.9 docked Cross Reference pill constants .</summary>
public static class DockPill
{
    public const string ClassName = "xref-dock-pill";
    public const string RestoreText = "\u25B2 Restore";
    public const double BorderPx = 1.5;
}

sealed class EditorStatusBar : Border
{
    readonly Ellipse _dot = new() { Width = 7, Height = 7 };
    readonly TextBlock _mode = SegText(bold: true);
    readonly TextBlock _online = SegText();
    readonly TextBlock _endpoint = SegText(mono: true);
    readonly TextBlock _node = SegText(muted: true);
    readonly TextBlock _fault = SegText(muted: true);
    readonly TextBlock _poll = SegText(muted: true);
    readonly TextBlock _write = SegText(muted: true);
    readonly TextBlock _right;
    readonly List<Border> _dividers = new();
    // Logic 1.7.7: docked tabs, one per folded Cross Reference window ("Cross Reference: B3:0/15 (4)").
    readonly StackPanel _tabs = new() { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) };

    /// <summary>The docked tabs now shown (checks).</summary>
    public IReadOnlyList<Control> DockTabs => _tabs.Children.ToList();

    /// <summary>Add a docked tab to the status bar; clicking it runs <paramref name="click"/>. Logic 1.7.9: the
    /// Cross Reference tab is a high-contrast pill (emerald tint, 1.5 px emerald border, bold text, up-arrow "Restore") so it
    /// cannot blend into the status bar. The first TextBlock in the pill is always <paramref name="text"/>.</summary>
    public Border AddDockTab(string text, string tip, Action click)
    {
        var label = new TextBlock { Text = text, FontSize = 12.5, FontWeight = FontWeight.Bold, Foreground = PillText, VerticalAlignment = VerticalAlignment.Center };
        var restore = new TextBlock { Text = DockPill.RestoreText, FontSize = 12, FontWeight = FontWeight.Bold, Foreground = PillText, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0) };
        var tab = new Border
        {
            Child = new StackPanel { Orientation = Orientation.Horizontal, Children = { label, restore } },
            Padding = new Thickness(12, 1, 12, 1),
            Height = 26,
            CornerRadius = new CornerRadius(13),
            BorderThickness = new Thickness(DockPill.BorderPx),
            BorderBrush = new SolidColorBrush(StudioUi.EmeraldBright),
            Background = PillBg,
            VerticalAlignment = VerticalAlignment.Center,
            Cursor = new Avalonia.Input.Cursor(Avalonia.Input.StandardCursorType.Hand),
            Tag = click,
            Classes = { DockPill.ClassName },
        };
        ToolTip.SetTip(tab, tip);
        tab.PointerEntered += (_, _) => tab.Background = PillHover;
        tab.PointerExited += (_, _) => tab.Background = PillBg;
        tab.PointerPressed += (_, e) => { click(); e.Handled = true; };
        _tabs.Children.Add(tab);
        return tab;
    }

    static IBrush PillBg => new SolidColorBrush(Color.FromArgb(StudioUi.IsDark ? (byte)110 : (byte)60, 46, 204, 113));
    static IBrush PillHover => new SolidColorBrush(Color.FromArgb(StudioUi.IsDark ? (byte)160 : (byte)100, 46, 204, 113));
    static IBrush PillText => StudioUi.IsDark ? Brushes.White : new SolidColorBrush(Color.Parse("#0B3D20"));

    /// <summary>The docked tab's main label (the Cross Reference text), for checks.</summary>
    public static string? DockTabText(Control tab) => (tab as Border)?.Child is StackPanel sp && sp.Children.FirstOrDefault() is TextBlock t ? t.Text : ((tab as Border)?.Child as TextBlock)?.Text;

    public static void ClickDockTab(Control tab) { if (tab.Tag is Action a) a(); }

    public void RemoveDockTab(Control? tab) { if (tab is not null) _tabs.Children.Remove(tab); }

    public EditorStatusBar(TextBlock message)
    {
        _right = message;
        _right.FontFamily = StudioUi.Sans;
        _right.FontSize = 12;
        _right.Foreground = StudioUi.MutedBrush;
        _right.TextTrimming = TextTrimming.CharacterEllipsis;
        _right.VerticalAlignment = VerticalAlignment.Center;
        _right.TextWrapping = TextWrapping.NoWrap;
        Height = 32;
        MinHeight = 32;
        BorderThickness = new Thickness(0, 1, 0, 0);
        ApplyChrome();

        var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        row.Children.Add(Pack(new Control[] { _dot, _mode }, first: true));
        row.Children.Add(Div());
        row.Children.Add(Pack(_online));
        row.Children.Add(Div());
        row.Children.Add(Pack(_endpoint));
        row.Children.Add(Div());
        row.Children.Add(Pack(_node));
        row.Children.Add(Div());
        row.Children.Add(Pack(_fault));
        row.Children.Add(Div());
        row.Children.Add(Pack(_poll));
        row.Children.Add(Div());
        row.Children.Add(Pack(_write));

        var dock = new DockPanel { Margin = new Thickness(4, 0, 12, 0) };
        DockPanel.SetDock(row, Dock.Left);
        dock.Children.Add(row);
        DockPanel.SetDock(_tabs, Dock.Left);
        dock.Children.Add(_tabs);
        _right.Margin = new Thickness(16, 0, 0, 0);
        dock.Children.Add(_right);
        Child = dock;
        StudioUi.Changed += ApplyChrome;
        Set(null, false, message: _right.Text);
    }

    void ApplyChrome()
    {
        Background = StudioUi.StatusBgBrush;
        BorderBrush = StudioUi.LineBrush;
        _mode.Foreground = StudioUi.TextBrush;
        _online.Foreground = StudioUi.TextBrush;
        _endpoint.Foreground = StudioUi.TextBrush;
        _node.Foreground = StudioUi.MutedBrush;
        _fault.Foreground = StudioUi.MutedBrush;
        _poll.Foreground = StudioUi.MutedBrush;
        _write.Foreground = StudioUi.MutedBrush;
        _right.Foreground = StudioUi.MutedBrush;
        foreach (var d in _dividers) d.Background = StudioUi.LineBrush;
    }

    static TextBlock SegText(bool bold = false, bool mono = false, bool muted = false) => new()
    {
        FontSize = 12,
        FontWeight = bold ? FontWeight.SemiBold : FontWeight.Normal,
        FontFamily = mono ? StudioUi.Mono : StudioUi.Sans,
        Foreground = muted ? StudioUi.MutedBrush : StudioUi.TextBrush,
        VerticalAlignment = VerticalAlignment.Center
    };

    Border Div()
    {
        var b = new Border { Width = 1, Height = 16, Background = StudioUi.LineBrush, Margin = new Thickness(0, 2) };
        _dividers.Add(b);
        return b;
    }

    static Control Pack(TextBlock t) => new Border
    {
        Padding = new Thickness(12, 0),
        Height = 20,
        VerticalAlignment = VerticalAlignment.Center,
        Child = t
    };

    static Control Pack(IEnumerable<Control> parts, bool first = false)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center };
        foreach (var p in parts) row.Children.Add(p);
        return new Border
        {
            Padding = new Thickness(first ? 8 : 12, 0, 12, 0),
            Height = 20,
            VerticalAlignment = VerticalAlignment.Center,
            Child = row
        };
    }

    public void Set(LiveTable? live, bool online, string? writeState = null, int? pollMs = null, string? message = null, string? fileRange = null, bool? emulator = null)
    {
        string mode = online
            ? (string.IsNullOrWhiteSpace(live?.ModeText) ? "ONLINE" : live!.ModeText)
            : "OFFLINE";
        // ModeText can include a trailing code like "Remote Run (G)"; keep it short on the bar.
        _mode.Text = TruncMode(mode);
        _online.Text = online ? (emulator == true ? "Online: EMULATOR" : emulator == false ? "Online: PLC" : "Online") : "Offline";
        _online.Foreground = online && emulator == true ? new SolidColorBrush(Color.Parse("#7C3AED")) : StudioUi.TextBrush;
        _online.FontWeight = online && emulator == true ? FontWeight.Bold : FontWeight.Normal;
        string ip = !string.IsNullOrWhiteSpace(live?.PlcIp)
            ? live!.PlcIp + (live.Port > 0 ? ":" + live.Port : "")
            : (CommsTargets.Ip + ":" + CommsTargets.Port);
        _endpoint.Text = ip;
        _node.Text = "Node " + (string.IsNullOrWhiteSpace(live?.NodeText) || live!.NodeText == "-" ? "0" : live.NodeText.Replace("Node:", "", StringComparison.OrdinalIgnoreCase).Trim());
        _fault.Text = string.IsNullOrWhiteSpace(live?.FaultText)
            ? (online ? "No fault (S:6 = 0000h)" : "S:6")
            : live!.FaultText;
        _fault.Foreground = (live?.FaultText is string ft && ft.StartsWith("Major", StringComparison.Ordinal))
            ? StudioUi.DangerBrush
            : StudioUi.MutedBrush;
        _poll.Text = online ? ("Poll " + (pollMs ?? OnlineMonitor.DefaultPollMs) + " ms") : "Poll -";
        _write.Text = string.IsNullOrWhiteSpace(writeState) ? (online ? "Read-only" : "Offline") : writeState;
        if (!string.IsNullOrWhiteSpace(fileRange))
            _right.Text = fileRange + (string.IsNullOrWhiteSpace(message) ? "" : "    " + message);
        else if (message is not null)
            _right.Text = message;

        bool run = online && _mode.Text.Contains("Run", StringComparison.OrdinalIgnoreCase);
        _dot.Fill = new SolidColorBrush(run || online ? StudioUi.EmeraldBright : Color.Parse("#8A94A1"));
    }

    static string TruncMode(string mode)
    {
        int paren = mode.IndexOf(" (");
        return paren > 0 ? mode[..paren] : mode;
    }
}
