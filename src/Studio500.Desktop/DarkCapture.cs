// Copyright (c) Bartlow Enterprises. All rights reserved.
// Offline dark-theme window captures into docs/. No PLC contact.
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Media.Imaging;
using Avalonia.Styling;
using Avalonia.Threading;
using Studio500.Core.Security;
using Studio500.Ladder;

namespace Studio500.Desktop;

static class DarkCapture
{
    public static void Start(IClassicDesktopStyleApplicationLifetime desktop, string dest, string? slcPath)
    {
        if (Application.Current is { } app)
            app.RequestedThemeVariant = ThemeVariant.Dark;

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
            try { await Run(dest, slcPath, host); desktop.Shutdown(0); }
            catch (Exception ex)
            {
                Console.Error.WriteLine(ex);
                File.WriteAllText(Path.Combine(dest, "capture-error.txt"), ex.ToString());
                desktop.Shutdown(1);
            }
        };
    }

    static async Task Run(string dest, string? slcPath, Window host)
    {
        Directory.CreateDirectory(dest);
        slcPath ??= Studio500.Settings.StudioPaths.Get(Studio500.Settings.StudioPaths.SampleSlcFile) ?? "";
        if (!File.Exists(slcPath)) Console.WriteLine("Capture: no sample program, using a blank one. " + Studio500.Settings.StudioPaths.NotFoundMessage(Studio500.Settings.StudioPaths.SampleSlcFile));
        var program = File.Exists(slcPath) ? LadderApi.LoadSlc(slcPath) : BlankProgram.Create("ML1100", "Shot");
        var doc = new LadderDocument(program);
        var stamp = "20261123";
        string P(string name) => Path.Combine(dest, name.Contains(stamp) ? name : name.Replace(".png", $"-dark-{stamp}.png"));

        var main = new MainWindow(File.Exists(slcPath) ? slcPath : null);
        main.Width = 1280; main.Height = 800;
        await Shot(main, P("studio500-logic-editor-dark-20261123.png"), 1280, 800);

        var marker = new MainWindow(File.Exists(slcPath) ? slcPath : null, false, false, showDragDemo: true);
        marker.Width = 1280; marker.Height = 800;
        await Shot(marker, P("studio500-palette-drop-marker-dark-20261123.png"), 1280, 800, waitMs: 1200);

        var setup = new AdminSettingsWindow(Studio500.Core.Studio.ServerConfigDoc.New());
        setup.Width = 1280; setup.Height = 840;
        await Shot(setup, P("studio500-admin-settings-dark-20261205.png"), 1280, 840);
        var adoc = Studio500.Core.Studio.ServerConfigDoc.New("Example");
        adoc.AddMachine("Station1", "127.0.0.1");
        var atopic = adoc.AddTopic("Station1", "LineStatus");
        adoc.AddItem(atopic, "N7:0", "CycleCount"); adoc.AddItem(atopic, "B3:0/1", "RunLamp");
        var topicsWin = new AdminSettingsWindow(adoc);
        topicsWin.Tabs.SelectedIndex = 2;
        topicsWin.Width = 1280; topicsWin.Height = 840;
        await Shot(topicsWin, P("studio500-admin-topics-dark-20261205.png"), 1280, 840);

        await Shot(new ChannelConfigurationWindow(doc), P("studio500-channel-configuration-dark-20261123.png"), 780, 780);
        var uploadDir = Studio500.Settings.StudioPaths.Existing(Studio500.Settings.StudioPaths.UploadImageDir);
        if (uploadDir is null)
            Console.WriteLine("Capture: Channel Configuration from upload skipped. " + Studio500.Settings.StudioPaths.NotFoundMessage(Studio500.Settings.StudioPaths.UploadImageDir));
        if (uploadDir is not null && Directory.Exists(uploadDir))
        {
            var fromUpload = ChannelConfigImage.TryFromUploadFolder(uploadDir, "ML1100");
            if (fromUpload is not null)
                await Shot(new ChannelConfigurationWindow(doc, fromUpload), Path.Combine(dest, "studio500-channel-configuration-from-upload-dark-20261124.png"), 780, 780);
        }
        await Shot(new StatusFileWindow(doc), P("studio500-s2-status-dark-20261123.png"), 720, 560);

        foreach (var key in doc.Program.Data.Keys.OrderBy(k => k))
        {
            var w = new DataFileWindow(doc, key);
            await Shot(w, P($"studio500-data-{key.ToLowerInvariant()}-dark-20261123.png"), 860, 560);
        }
        var blank = new LadderDocument(BlankProgram.Create("ML1400", "Shot"));
        foreach (var key in new[] { "O0", "I1" })
        {
            if (doc.Program.Data.ContainsKey(key)) continue;
            if (!blank.Program.Data.ContainsKey(key)) continue;
            var w = new DataFileWindow(blank, key);
            await Shot(w, P($"studio500-data-{key.ToLowerInvariant()}-newproject-dark-20261123.png"), 860, 560);
        }
        await Shot(new ForceFileWindow(blank, 'O'), P("studio500-force-o-dark-20261123.png"), 740, 480);
        await Shot(new ForceFileWindow(blank, 'I'), P("studio500-force-i-dark-20261123.png"), 740, 480);

        if (doc.Program.Data.ContainsKey("B3"))
            await Shot(new DataFilePropertiesWindow(doc, "B3"), P("studio500-data-props-b3-dark-20261123.png"), 480, 360);


        var xic = InstructionTable.Get("XIC");
        var existing = new Instruction("XIC", new[] { SlcFormat.ParseOperand("B3:0/0") });
        await Shot(new InstructionEditWindow(doc.Program, xic, existing), P("studio500-instruction-edit-xic-dark-20261123.png"), 520, 420);

        var tmp = Path.Combine(Path.GetTempPath(), "studio500-dark-capture-" + DateTime.Now.ToString("HHmmss"));
        Directory.CreateDirectory(tmp);
        var emptyUsers = Path.Combine(tmp, "empty-users.json");
        var loginUsers = Path.Combine(tmp, "login-users.json");
        var sessEmpty = new LoginSession(emptyUsers);
        var sessLogin = new LoginSession(loginUsers);
        var pw = System.Text.Encoding.UTF8.GetBytes("ScreenshotPass1!");
        try { UserStore.CreateFirstUser(loginUsers, "demo", pw); }
        finally { Array.Clear(pw); }

        await Shot(UsersWindows.BuildCreateFirst(sessEmpty, host, out _), P("studio500-create-first-user-dark-20261123.png"), 440, 320);
        await Shot(UsersWindows.BuildLogin(sessEmpty, host), P("studio500-login-empty-dark-20261123.png"), 420, 300);
        await Shot(UsersWindows.BuildLogin(sessLogin, host), P("studio500-login-dark-20261123.png"), 420, 300);

        await Shot(new ConfigureDriversWindow(), P("studio500-configure-drivers-dark-20261123.png"), 720, 520);
        await Shot(new DeviceBrowserWindow(), P("studio500-device-browser-dark-20261123.png"), 960, 560);
        await Shot(new AddressDisplayWindow(), P("studio500-address-display-dark-20261123.png"), 640, 480);

        // Inherited-bit description dialog (dark theme). Uses a copy so the capture does not dirty the loaded program.
        var descShot = new LadderDocument(program.Clone());
        descShot.Edit("Shot", p => LadderDocument.SetAddressDoc(p, "B3:0", "WORD_SYM", new[] { "Word desc line 1" }));
        await Shot(new AddressDocWindow(descShot.Program, "B3:0/0"), Path.Combine(dest, "studio500-edit-description-dark-20261124.png"), 480, 520);
        await Shot(new RungCommentWindow(1, "Example rung comment"), Path.Combine(dest, "studio500-edit-rung-comment-dark-20261124.png"), 640, 280);

        var manifest = Directory.GetFiles(dest, "studio500-*-dark-*.png").OrderBy(x => x).Select(x => Path.GetFileName(x) + "  " + new FileInfo(x).Length + " bytes");
        File.WriteAllText(Path.Combine(dest, "studio500-dark-screenshots-20261123.txt"),
            "Dark captures " + DateTime.Now.ToString("yyyy-MM-dd h:mm:ss tt") + " ET\n" + string.Join("\n", manifest) + "\n");
        try { Directory.Delete(tmp, true); } catch { }
    }

    static async Task Shot(Window w, string path, int preferW, int preferH, int waitMs = 400)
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
