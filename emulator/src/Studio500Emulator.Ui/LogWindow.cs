// Copyright (c) Bartlow Enterprises. All rights reserved.
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Studio500.Core;

namespace Studio500Emulator.Ui;

sealed class LogWindow : Window
{
    readonly TextBox _box = new()
    {
        IsReadOnly = true,
        AcceptsReturn = true,
        FontFamily = new FontFamily("Inter, DejaVu Sans Mono, monospace"),
        FontSize = 12,
        TextWrapping = TextWrapping.NoWrap,
        BorderThickness = new Avalonia.Thickness(0),
    };

    public LogWindow()
    {
        Title = Studio500.Core.StudioProduct.Title(Studio500.Core.StudioProduct.AppEmulator) + " - Log";
        Width = 640;
        Height = 420;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Content = new DockPanel
        {
            Children =
            {
                new TextBlock
                {
                    Text = "Activity log (terminal is hidden by default). Newest at the bottom.",
                    Margin = new Avalonia.Thickness(12, 10, 12, 6),
                    Opacity = 0.8
                }.Also(t => DockPanel.SetDock(t, Dock.Top)),
                new Border { Child = _box, Padding = new Avalonia.Thickness(8), Margin = new Avalonia.Thickness(8) }
            }
        };
        _box.Text = string.Join('\n', EmulatorLog.Snapshot());
        EmulatorLog.Changed += OnLog;
        Closed += (_, _) => EmulatorLog.Changed -= OnLog;
        Dispatcher.UIThread.Post(ScrollEnd);
    }

    void OnLog() => Dispatcher.UIThread.Post(() =>
    {
        _box.Text = string.Join('\n', EmulatorLog.Snapshot());
        ScrollEnd();
    });

    void ScrollEnd()
    {
        _box.CaretIndex = _box.Text?.Length ?? 0;
    }
}

static class UiExt
{
    public static T Also<T>(this T value, Action<T> act) { act(value); return value; }
}
