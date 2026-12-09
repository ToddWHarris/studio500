using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Media.Imaging;
using Avalonia.Threading;

namespace Studio500.View;

/// <summary>--capture DIR: render each nav screen and the popups to 1280x800 PNGs from live emulator data, then exit.
/// The capture session logs in as a capture-only Engineer so locked screens render; that login is not a user in users.json.</summary>
static class Capture
{
    public static async Task Run(MainWindow w, Runtime rt, string dir, IClassicDesktopStyleApplicationLifetime life)
    {
        Directory.CreateDirectory(dir);
        await Task.Delay(1500);
        int n = 1;
        async Task Shot(string name)
        {
            await Task.Delay(900);
            Dispatcher.UIThread.RunJobs();
            w.UpdateLayout();
            var bmp = new RenderTargetBitmap(new PixelSize(MainWindow.W, MainWindow.H), new Vector(96, 96));
            bmp.Render(w);
            var path = Path.Combine(dir, $"{n++:00}-{name}.png");
            bmp.Save(path);
            Console.WriteLine("wrote " + path);
        }
        var only = Studio500.View.Comms.ViewEnv.Get("CAPTURE_ONLY");
        foreach (var id in rt.Project.Station.NavBar)
        {
            if (only is not null && !only.Split(',').Contains(id)) continue;
            w.Navigate(id);
            await Shot(id);
        }
        if (only is null || only.Contains("extra"))
        {
            w.Navigate("maint"); await Shot("maint-locked");
            rt.LoginAs("capture-engineer", 3); w.Navigate("maint"); await Shot("maint"); rt.Logout();
            w.Navigate("rr"); Popups.Help(rt, w, "rr"); await Shot("popup-help-rr"); w.ClosePopup();
            w.Navigate("rr"); Popups.WaitingOn(rt, w, auto: false); await Shot("popup-waiting-on"); w.ClosePopup();
            w.Navigate("io"); Popups.Point(rt, w, "I:0.0/5"); await Shot("popup-faceplate"); w.ClosePopup();
        }
        if (only is null)
        {
            w.Navigate("overview"); Popups.Pin(rt, w, null); await Shot("popup-login"); w.ClosePopup();
            rt.LoginAs("capture-engineer", 3); w.Navigate("production");
            Popups.Confirm(rt, w, "Reset the cycle count C5:3?", null); await Shot("popup-confirm"); w.ClosePopup();
            rt.Logout();
        }
        life.Shutdown();
    }
}
