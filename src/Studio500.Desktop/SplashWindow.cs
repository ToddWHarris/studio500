// Copyright (c) Bartlow Enterprises Ltd. All rights reserved.
// Studio 500 Logic startup splash (Logic 1.6.6, mockup A "navy brand", mockups/splash-20261124/logic-splash-a.png).
// Logic only, not the other suite apps. Shown once per Logic startup for 3.5 s (the 3 to 4 s rule); a click or a key
// dismisses it early. It is a non-modal topmost window shown beside the main window, so it never blocks loading.
// The art (Assets/logic-splash-a-bg@2x.png, rendered by mockups/splash-20261124/render_logic_splash_asset.py) has no
// version text: the version line is drawn here from LogicRevision.Version so it always matches the build.
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;

namespace Studio500.Desktop;

public sealed class SplashWindow : Window
{
    public const double ShowSeconds = 3.5;
    public const int SplashWidth = 640, SplashHeight = 400;
    public const string AssetUri = "avares://Studio500.Desktop/Assets/logic-splash-a-bg@2x.png";
    public const string ClickHint = "Click to dismiss";   // drawn in the art, bottom right, faint

    public static string VersionText => "Version " + LogicRevision.Version;

    readonly Rectangle _fill;
    readonly DispatcherTimer _timer;
    readonly DateTime _start = DateTime.UtcNow;
    bool _closing;

    public SplashWindow(bool animate = true)
    {
        Title = "Studio 500 Logic";
        Width = SplashWidth; Height = SplashHeight;
        CanResize = false;
        ShowInTaskbar = false;
        Topmost = true;
        WindowDecorations = Avalonia.Controls.WindowDecorations.None;
        TransparencyLevelHint = new[] { WindowTransparencyLevel.Transparent };
        Background = Brushes.Transparent;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;

        var root = new Canvas { Width = SplashWidth, Height = SplashHeight, Background = Brushes.Transparent, Cursor = new Cursor(StandardCursorType.Hand) };
        try
        {
            using var s = AssetLoader.Open(new Uri(AssetUri));
            root.Children.Add(new Image { Source = new Bitmap(s), Width = SplashWidth, Height = SplashHeight, Stretch = Stretch.Fill });
        }
        catch (Exception)
        {
            root.Children.Add(new Border { Width = SplashWidth, Height = SplashHeight, CornerRadius = new CornerRadius(16), Background = new SolidColorBrush(StudioUi.TiaNavy) });
        }
        var ver = new TextBlock
        {
            Text = VersionText,
            FontFamily = StudioUi.Sans,
            FontSize = 16,
            FontWeight = FontWeight.SemiBold,
            Foreground = new SolidColorBrush(Color.Parse("#2ECC71")),
        };
        Canvas.SetLeft(ver, 192); Canvas.SetTop(ver, 197);
        root.Children.Add(ver);
        var track = new Rectangle { Width = 544, Height = 4, RadiusX = 2, RadiusY = 2, Fill = new SolidColorBrush(Color.FromArgb(38, 255, 255, 255)) };
        Canvas.SetLeft(track, 48); Canvas.SetTop(track, 376);
        root.Children.Add(track);
        _fill = new Rectangle { Width = animate ? 4 : 544 * 0.38, Height = 4, RadiusX = 2, RadiusY = 2, Fill = new SolidColorBrush(Color.Parse("#2ECC71")) };
        Canvas.SetLeft(_fill, 48); Canvas.SetTop(_fill, 376);
        root.Children.Add(_fill);
        Content = root;

        PointerPressed += (_, _) => Dismiss();
        KeyDown += (_, _) => Dismiss();
        _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(40) };
        _timer.Tick += (_, _) =>
        {
            double t = (DateTime.UtcNow - _start).TotalSeconds / ShowSeconds;
            _fill.Width = Math.Max(4, 544 * Math.Min(1, t));
            if (t >= 1) Dismiss();
        };
        if (animate) Opened += (_, _) => _timer.Start();
    }

    public void Dismiss()
    {
        if (_closing) return;
        _closing = true;
        _timer.Stop();
        Close();
    }

    /// <summary>Show the splash beside an already-created main window. Non-modal, so the main window keeps loading.</summary>
    public static SplashWindow? ShowAtStartup(string[] args)
    {
        if (args.Contains("--no-splash")) return null;
        try { var s = new SplashWindow(); s.Show(); return s; }
        catch (Exception) { return null; }   // a splash must never stop Logic from starting
    }
}
