// Copyright (c) Bartlow Enterprises Ltd. All rights reserved.
// Offline dark and light screenshots of the launcher. No PLC contact.
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Media.Imaging;
using Avalonia.Styling;
using Avalonia.Threading;
using Studio500.Core.Studio;
using Studio500.Desktop;

namespace Studio500.Launcher;

static class LauncherCapture
{
    public static void Start(IClassicDesktopStyleApplicationLifetime desktop, string dest)
    {
        var host = new Window
        {
            Title = "Studio 500 capture host",
            Width = 8,
            Height = 8,
            ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.Manual,
            Position = new PixelPoint(40, 40),
            Opacity = 0,
        };
        desktop.MainWindow = host;
        host.Opened += async (_, _) =>
        {
            try
            {
                await Run(dest);
                desktop.Shutdown(0);
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine(ex);
                try { Directory.CreateDirectory(dest); File.WriteAllText(Path.Combine(dest, "capture-error.txt"), ex.ToString()); } catch { }
                desktop.Shutdown(1);
            }
        };
    }

    static async Task Run(string dest)
    {
        Directory.CreateDirectory(dest);
        var savedOverride = RecentStore.PathOverride;
        var tempRecent = Path.Combine(Path.GetTempPath(), "studio500-launcher-capture-recent.json");
        var themePath = Studio500.Core.SuiteDataFolder.PathFor("ui-theme.txt");
        string? savedTheme = null;
        try { if (File.Exists(themePath)) savedTheme = File.ReadAllText(themePath); } catch { }
        try
        {
            if (File.Exists(tempRecent)) File.Delete(tempRecent);
            RecentStore.PathOverride = tempRecent;
            // / the list shows native projects only. The .SLC and setup entries below must not appear.
            var sample = SuiteLaunch.FindSampleSlc();
            if (sample is not null) RecentStore.Record(sample, RecentKind.Logic);
            RecentStore.Record(Path.Combine(StudioProject.DefaultParentFolder(), "example-setup.json"), RecentKind.Setup);
            var demo = Path.Combine(Path.GetTempPath(), "studio500-launcher-capture-projects");
            foreach (var (name, kind, make) in new[]
            {
                ("EXAMPLE-A/EXAMPLE-A.s5l", RecentKind.Logic, true),
                ("EXAMPLE-B/EXAMPLE-B.s5s", RecentKind.Sim, true),
                ("OLD STATION/OLD STATION.s5l", RecentKind.Logic, false),
                ("EXAMPLE-B/EXAMPLE-B_261110.s5l", RecentKind.Logic, true),
            })
            {
                var f = Path.Combine(demo, name);
                if (make) { Directory.CreateDirectory(Path.GetDirectoryName(f)!); File.WriteAllText(f, ""); }
                RecentStore.Record(f, kind);
                Thread.Sleep(5);
            }

            if (Application.Current is { } app)
                app.RequestedThemeVariant = ThemeVariant.Dark;
            StudioUi.Set(ThemeVariant.Dark);
            var dark = new LauncherWindow();
            await Shot(dark, Path.Combine(dest, "studio500-launcher-dark-20261124.png"));

            if (Application.Current is { } app2)
                app2.RequestedThemeVariant = ThemeVariant.Light;
            StudioUi.Set(ThemeVariant.Light);
            var light = new LauncherWindow();
            await Shot(light, Path.Combine(dest, "studio500-launcher-light-20261124.png"));
        }
        finally
        {
            RecentStore.PathOverride = savedOverride;
            try { if (File.Exists(tempRecent)) File.Delete(tempRecent); } catch { }
            try { var demo = Path.Combine(Path.GetTempPath(), "studio500-launcher-capture-projects"); if (Directory.Exists(demo)) Directory.Delete(demo, true); } catch { }
            try
            {
                if (savedTheme is null)
                {
                    if (File.Exists(themePath)) File.Delete(themePath);
                }
                else File.WriteAllText(themePath, savedTheme);
            }
            catch { /* restore best-effort */ }
        }
    }

    static async Task Shot(Window w, string path)
    {
        w.WindowStartupLocation = WindowStartupLocation.Manual;
        w.Position = new PixelPoint(80, 40);
        w.Show();
        await Task.Delay(500);
        Dispatcher.UIThread.RunJobs();
        w.UpdateLayout();
        var scale = Math.Max(1.0, w.RenderScaling);
        var bw = w.Bounds.Width > 1 ? w.Bounds.Width : w.Width;
        var bh = w.Bounds.Height > 1 ? w.Bounds.Height : w.Height;
        int px = Math.Max(1, (int)Math.Ceiling(bw * scale));
        int py = Math.Max(1, (int)Math.Ceiling(bh * scale));
        var bmp = new RenderTargetBitmap(new PixelSize(px, py), new Vector(96 * scale, 96 * scale));
        bmp.Render(w);
        bmp.Save(path);
        Console.WriteLine("wrote " + path + " " + px + "x" + py);
        w.Close();
        await Task.Delay(80);
    }
}
