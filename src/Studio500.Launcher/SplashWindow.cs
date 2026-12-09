// Copyright (c) Bartlow Enterprises Ltd. All rights reserved.
// Studio 500 launcher splash (navy brand). Shown only when the Studio 500 launcher
// starts, for 4.0 seconds, at the same size and screen position as the launch view.
// Opening Logic directly, or Logic started from a tile, does not show this splash.
// A second launch of an already-running launcher raises that window and skips the splash.
// The art (Assets/studio500-splash-a-bg@2x.png) has no version text: the version line
// is drawn here from LauncherRevision.Version so it always matches the build.
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using Studio500.Core;
using Studio500.Desktop;

namespace Studio500.Launcher;

public sealed class SplashWindow : Window
{
    public const double ShowSeconds = 4.0;
    public const int ArtWidth = 640, ArtHeight = 400;
    public const string AssetUri = "avares://Studio500.Launcher/Assets/studio500-splash-a-bg@2x.png";

    public static string VersionText => "Version " + LauncherRevision.Version;

    public event EventHandler? Finished;

    readonly Rectangle _fill;
    readonly DispatcherTimer _timer;
    readonly DateTime _start = DateTime.UtcNow;
    bool _expired;
    bool _closing;

    public SplashWindow()
    {
        Title = StudioProduct.Name;
        Width = LauncherBounds.DefaultWidth;
        Height = LauncherBounds.DefaultHeight;
        MinWidth = LauncherBounds.MinWidth;
        MinHeight = LauncherBounds.MinHeight;
        CanResize = true;
        ShowInTaskbar = true;
        Topmost = false;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        FontFamily = StudioUi.Sans;
        Background = StudioUi.RegionBrush;
        try
        {
            Icon = new WindowIcon(AssetLoader.Open(new Uri("avares://Studio500.Launcher/Assets/studio500-launcher.ico")));
        }
        catch { /* icon optional */ }

        var root = new DockPanel { Background = StudioUi.RegionBrush };
        var trackHost = new Canvas { Height = 16, Margin = new Thickness(24, 0, 24, 16) };
        DockPanel.SetDock(trackHost, Dock.Bottom);
        var track = new Rectangle { Width = 1, Height = 4, RadiusX = 2, RadiusY = 2, Fill = new SolidColorBrush(Color.FromArgb(38, 255, 255, 255)) };
        _fill = new Rectangle { Width = 4, Height = 4, RadiusX = 2, RadiusY = 2, Fill = new SolidColorBrush(Color.Parse("#2ECC71")) };
        trackHost.Children.Add(track);
        trackHost.Children.Add(_fill);
        trackHost.SizeChanged += (_, e) =>
        {
            track.Width = Math.Max(4, e.NewSize.Width);
            Canvas.SetTop(track, 6); Canvas.SetLeft(track, 0);
            Canvas.SetTop(_fill, 6); Canvas.SetLeft(_fill, 0);
        };
        root.Children.Add(trackHost);

        var artHost = new Panel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        var canvas = new Canvas { Width = ArtWidth, Height = ArtHeight };
        try
        {
            using var s = AssetLoader.Open(new Uri(AssetUri));
            canvas.Children.Add(new Image { Source = new Bitmap(s), Width = ArtWidth, Height = ArtHeight, Stretch = Stretch.Fill });
        }
        catch (Exception)
        {
            canvas.Children.Add(new Border { Width = ArtWidth, Height = ArtHeight, CornerRadius = new CornerRadius(16), Background = new SolidColorBrush(StudioUi.TiaNavy) });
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
        canvas.Children.Add(ver);
        artHost.Children.Add(canvas);
        root.Children.Add(artHost);
        Content = root;

        Closing += (_, e) => { if (!_expired) e.Cancel = true; };
        _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(40) };
        _timer.Tick += (_, _) =>
        {
            double t = (DateTime.UtcNow - _start).TotalSeconds / ShowSeconds;
            double max = track.Width > 1 ? track.Width : 544;
            _fill.Width = Math.Max(4, max * Math.Min(1, t));
            if (t >= 1) Complete();
        };
        Opened += (_, _) => _timer.Start();
    }

    void Complete()
    {
        if (_expired) return;
        _expired = true;
        _timer.Stop();
        Finished?.Invoke(this, EventArgs.Empty);
    }

    public void AllowClose()
    {
        _expired = true;
        _timer.Stop();
        if (_closing) return;
        _closing = true;
        Close();
    }
}
