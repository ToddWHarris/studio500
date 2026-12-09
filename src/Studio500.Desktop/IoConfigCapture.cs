// Copyright (c) Bartlow Enterprises. All rights reserved.
// Offline dark and light captures of I/O Configuration. No PLC contact.
// Restores the saved UI theme when finished.
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Media.Imaging;
using Avalonia.Styling;
using Avalonia.Threading;
using Studio500.Ladder;

namespace Studio500.Desktop;

static class IoConfigCapture
{
    public static void Start(IClassicDesktopStyleApplicationLifetime desktop, string dest, string? slcPath)
    {
        var themePath = Studio500.Core.SuiteDataFolder.PathFor("ui-theme.txt");
        string? saved = File.Exists(themePath) ? File.ReadAllText(themePath) : null;
        var host = new Window
        {
            Title = "Studio 500 I/O Configuration capture host",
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
                await Run(dest, slcPath);
                desktop.Shutdown(0);
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine(ex);
                Directory.CreateDirectory(dest);
                File.WriteAllText(Path.Combine(dest, "capture-error.txt"), ex.ToString());
                desktop.Shutdown(1);
            }
            finally
            {
                try
                {
                    if (saved is null)
                    {
                        if (File.Exists(themePath)) File.Delete(themePath);
                    }
                    else File.WriteAllText(themePath, saved);
                }
                catch { /* restore is best-effort */ }
            }
        };
    }

    static async Task Run(string dest, string? slcPath)
    {
        Directory.CreateDirectory(dest);
        slcPath ??= FindSlotsSlc();
        var program = File.Exists(slcPath) ? LadderApi.LoadSlc(slcPath) : BlankProgram.Create("ML1100", "IoConfigShot");
        var doc = new LadderDocument(program.Clone());
        var cfg = IoConfiguration.FromProgram(doc.Program);

        StudioUi.Set(ThemeVariant.Dark);
        await Task.Delay(200);
        await Shot(new IoConfigurationWindow(doc, cfg), Path.Combine(dest, "studio500-io-configuration-dark-20261124.png"), 980, 780);

        doc = new LadderDocument(program.Clone());
        cfg = IoConfiguration.FromProgram(doc.Program);
        StudioUi.Set(ThemeVariant.Light);
        await Task.Delay(200);
        await Shot(new IoConfigurationWindow(doc, cfg), Path.Combine(dest, "studio500-io-configuration-light-20261124.png"), 980, 780);

        Console.WriteLine("I/O Configuration captures written to " + dest);
    }

    static string? FindSlotsSlc()
    {
        var configured = Studio500.Settings.StudioPaths.Existing(Studio500.Settings.StudioPaths.SlotsSlcFile);
        if (configured is not null) return configured;
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        for (int i = 0; i < 12 && dir is not null; i++, dir = dir.Parent)
        {
            var cand = Path.Combine(dir.FullName, "verify-extra", "SLOTS.SLC");
            if (File.Exists(cand)) return cand;
        }
        Console.WriteLine("I/O Configuration capture: " + Studio500.Settings.StudioPaths.NotFoundMessage(Studio500.Settings.StudioPaths.SlotsSlcFile));
        return null;
    }

    static async Task Shot(Window w, string path, int preferW, int preferH, int waitMs = 500)
    {
        if (w.SizeToContent == SizeToContent.Manual)
        {
            if (preferW > 0) w.Width = Math.Max(w.Width, preferW);
            if (preferH > 0) w.Height = Math.Max(w.Height, preferH);
        }
        w.Background ??= StudioUi.RegionBrush;
        w.Foreground ??= StudioUi.TextBrush;
        w.WindowStartupLocation = WindowStartupLocation.Manual;
        w.Position = new PixelPoint(80, 40);
        w.Show();
        await Task.Delay(Math.Max(200, waitMs));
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
