// Copyright (c) Bartlow Enterprises Ltd. All rights reserved.
// --capture-splash DIR: renders the Logic splash (static, progress at 38 percent as in the mockup) to DIR. No PLC contact.
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Media.Imaging;
using Avalonia.Threading;

namespace Studio500.Desktop;

static class SplashCapture
{
    public static void Start(IClassicDesktopStyleApplicationLifetime desktop, string dest)
    {
        Directory.CreateDirectory(dest);
        var w = new SplashWindow(animate: false);
        desktop.MainWindow = w;
        w.Opened += async (_, _) =>
        {
            try
            {
                await Task.Delay(600);
                Dispatcher.UIThread.RunJobs();
                w.UpdateLayout();
                foreach (var scale in new[] { 1.0, 2.0 })
                {
                    var bmp = new RenderTargetBitmap(new PixelSize((int)(SplashWindow.SplashWidth * scale), (int)(SplashWindow.SplashHeight * scale)), new Vector(96 * scale, 96 * scale));
                    bmp.Render(w);
                    var path = Path.Combine(dest, scale == 1 ? "logic-splash-166.png" : "logic-splash-166@2x.png");
                    bmp.Save(path);
                    Console.WriteLine("wrote " + path);
                }
                desktop.Shutdown(0);
            }
            catch (Exception ex) { Console.Error.WriteLine(ex); desktop.Shutdown(1); }
        };
    }
}
