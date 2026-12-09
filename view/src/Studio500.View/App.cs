using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;
using Studio500.View.Comms;
using Studio500.View.Editor;

namespace Studio500.View;

public sealed class App : Application
{
    public override void Initialize()
    {
        Styles.Add(new FluentTheme());
        Styles.Add(AppIcon.WindowStyle());   // 0.3.11.2: taskbar / alt-tab icon on every window
        Dc.Install(this);
        // Runtime / Test Run stay Light (HMI canvas uses Hc and must stay WYSIWYG). Designer windows request Dark themselves.
        RequestedThemeVariant = ThemeVariant.Light;
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            if (Program.RenderTestCloseDir is not null)
                _ = RenderClose.Run(Program.ProjectFolder, Program.RenderTestCloseDir, desktop);
            else if (Program.RenderTestV03126Dir is not null)
                _ = RenderV03126.Run(Program.ProjectFolder, Program.RenderTestV03126Dir, desktop);
            else if (Program.RenderTestV03128Dir is not null)
                _ = RenderV03128.Run(Program.ProjectFolder, Program.RenderTestV03128Dir, desktop);
            else if (Program.RenderTestContrastDir is not null)
                _ = RenderContrast.Run(Program.ProjectFolder, Program.RenderTestContrastDir, desktop);
            else if (Program.RenderTestV0415Dir is not null)
                _ = RenderV0415.Run(Program.ProjectFolder, Program.RenderTestV0415Dir, desktop);
            else if (Program.RenderTestAnimPicsDir is not null)
                _ = RenderAnimPics.Run(Program.ProjectFolder, Program.RenderTestAnimPicsDir, desktop);
            else if (Program.RenderTestAnimDir is not null)
                _ = RenderAnim.Run(Program.ProjectFolder, Program.RenderTestAnimDir, desktop);
            else if (Program.RenderTestImgScaleDir is not null)
                _ = RenderImgScale.Run(Program.ProjectFolder, Program.RenderTestImgScaleDir, desktop);
            else if (Program.RenderTestJh21Dir is not null)
                _ = RenderJh21.Run(Program.ProjectFolder, Program.RenderTestJh21Dir, desktop);
            else if (Program.RenderTestV050Dir is not null)
                _ = RenderV050.Run(Program.ProjectFolder, Program.RenderTestV050Dir, desktop);
            else if (Program.RenderTestV040Dir is not null)
                _ = RenderV040.Run(Program.ProjectFolder, Program.RenderTestV040Dir, desktop);
            else if (Program.RenderTestWysiwygDir is not null)
                _ = RenderWysiwyg.Run(Program.ProjectFolder, Program.RenderTestWysiwygDir, desktop);
            else if (Program.RenderTestIndicatorDir is not null)
                _ = RenderIndicator.Run(Program.ProjectFolder, Program.RenderTestIndicatorDir, desktop);
            else if (Program.RenderTestClockDir is not null)
                _ = RenderClock.Run(Program.ProjectFolder, Program.RenderTestClockDir, desktop);
            else if (Program.RenderTestMissingDir is not null)
                _ = RenderMissing.Run(Program.ProjectFolder, Program.RenderTestMissingDir, desktop);
            else if (Program.RenderTestPresetsDir is not null)
                _ = RenderPresets.Run(Program.ProjectFolder, Program.RenderTestPresetsDir, desktop);
            else if (Program.RenderTestStatePicsDir is not null)
                _ = RenderStatePics.Run(Program.ProjectFolder, Program.RenderTestStatePicsDir, desktop);
            else if (Program.RenderTestSysTagsDir is not null)
                _ = RenderSysTags.Run(Program.ProjectFolder, Program.RenderTestSysTagsDir, desktop);
            else if (Program.RenderTestBindingsDir is not null)
                _ = RenderBindings.Run(Program.ProjectFolder, Program.RenderTestBindingsDir, desktop);
            else if (Program.RenderTestVisibilityDir is not null)
                _ = RenderTest.Run(Program.ProjectFolder, Program.RenderTestVisibilityDir, desktop);
            else if (Program.RenderTestScreensDir is not null)
                _ = RenderScreens.Run(Program.ProjectFolder, Program.RenderTestScreensDir, desktop);
            else if (Program.DesignMode)
            {
                var path = string.IsNullOrWhiteSpace(Program.ProjectFolder) ? null : Program.ProjectFolder;
                var dw = new Editor.DesignerWindow(path);
                desktop.MainWindow = dw;
                // 0.3.12.3: run-state file view-<pid>.json, mode edit (test_run while a Test Run runs); harness modes skip it.
                RunStateHost.Start(RunStateModes.ForDesigner(false));
                dw.Closed += (_, _) => RunStateHost.Stop();
                desktop.Exit += (_, _) => RunStateHost.Stop();
                if (Program.CaptureBindingsDir is not null) _ = Editor.CaptureBindings.Run(dw, Program.CaptureBindingsDir, desktop);
                else if (Program.CaptureTagDbDir is not null) _ = Editor.CaptureTagDb.Run(dw, Program.CaptureTagDbDir, desktop);
                else if (Program.CaptureStatePicsDir is not null) _ = Editor.CaptureStatePics.Run(dw, Program.CaptureStatePicsDir, desktop);
                else if (Program.CaptureAnimPicsDir is not null) _ = Editor.CaptureAnimPics.Run(dw, Program.CaptureAnimPicsDir, desktop);
                else if (Program.CaptureV0415Dir is not null) _ = Editor.CaptureV0415.Run(dw, Program.CaptureV0415Dir, desktop);
                else if (Program.CaptureV0416Dir is not null) _ = Editor.CaptureV0416.Run(dw, Program.CaptureV0416Dir, desktop);
                else if (Program.CaptureAnimDir is not null) _ = Editor.CaptureAnim.Run(dw, Program.CaptureAnimDir, desktop);
                else if (Program.CaptureSysTagsDir is not null) _ = Editor.CaptureSysTags.Run(dw, Program.CaptureSysTagsDir, desktop);
                else if (Program.CaptureV13Dir is not null) _ = Editor.CaptureV13.Run(dw, Program.CaptureV13Dir, desktop);
                else if (Program.CaptureProjectDir is not null) _ = Editor.CaptureProject.Run(dw, Program.CaptureProjectDir, desktop);
                else if (Program.CaptureEditorLiveDir is not null) _ = Editor.CaptureEditor.RunLive(dw, Program.CaptureEditorLiveDir, desktop);
                else if (Program.CaptureManageDir is not null) _ = Editor.CaptureManage.Run(dw, Program.CaptureManageDir, desktop);
                else if (Program.CaptureEditorDir is not null) _ = Editor.CaptureEditor.Run(dw, Program.CaptureEditorDir, desktop);
                else if (Program.AutomationPort is int ap) StartAutomation(() =>
                {
#if STUDIO500_AUTOMATION
                    ViewAutomation.StartDesigner(desktop, dw, ap);
#endif
                });
            }
            else
            {
                var project = StationProject.Open(Program.ProjectFolder);
                foreach (var n in project.LoadNotes) Console.Error.WriteLine("Studio500.View: note: " + n);
                // Phase 2: retentive HMI tags are kept per station outside the project (Test Run and self tests stay in memory).
                Runtime.HmiStoreFactory = p => new RetentiveHmiTagStore(p.TagDb, RetentiveHmiTagStore.PathFor(p.Station.Station));
                var rt = new Runtime(project, Program.EndpointKey);
                var w = new MainWindow(rt);
                desktop.MainWindow = w;
                desktop.ShutdownRequested += (_, _) => rt.Dispose();
                // 0.3.12.3: run-state file view-<pid>.json, mode stopped / runtime / fault from the poller.
                RunStateHost.Start(RunStateModes.ForRuntime(RunIndicatorState.Stopped));
                w.Closed += (_, _) => RunStateHost.Stop();
                desktop.Exit += (_, _) => RunStateHost.Stop();
                if (Program.CaptureDir is not null) _ = Capture.Run(w, rt, Program.CaptureDir, desktop);
                else if (Program.AutomationPort is int ap) StartAutomation(() =>
                {
#if STUDIO500_AUTOMATION
                    ViewAutomation.StartRuntime(desktop, w, rt, ap);
#endif
                });
            }
        }
        base.OnFrameworkInitializationCompleted();
    }

    /// <summary>0.4.5 start the automation port when asked (--automation-port N). Off by default.</summary>
    static void StartAutomation(Action start)
    {
#if STUDIO500_AUTOMATION
        start();
#else
        Console.Error.WriteLine("Studio500.View: this build has no automation port (built without the Studio 500 suite src folder).");
#endif
    }
}
