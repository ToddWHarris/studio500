using Avalonia.Controls;
using Avalonia.Media;
using Studio500.View.Comms;

namespace Studio500.View.Editor;

/// <summary>
/// Test Run (F5): validate the in-memory project, write a temp copy, open Run with a TEST RUN banner.
/// Does not save, compile or publish the author's project. Stop returns to the editor with edits intact.
/// Modeled on View Designer Emulate Project (verify first, then a runtime window).
/// </summary>
static class TestRunHost
{
    static MainWindow? _open;
    static string? _tempRoot;

    public static bool IsRunning => _open is { IsVisible: true };
    /// <summary>0.3.12.1: raised on the UI thread when a Test Run window opens or closes (Stop, STOP button or window close).</summary>
    public static event Action? StateChanged;

    public static Task Start(Window owner, EditableProject project, string? endpoint) => Start(owner, project, endpoint, startPoller: true);

    /// <summary>startPoller false is the render-test hook (--render-test-indicator): the same window, Closed wiring and
    /// StateChanged, with a poller that never opens a socket.</summary>
    internal static async Task Start(Window owner, EditableProject project, string? endpoint, bool startPoller)
    {
        if (IsRunning)
        {
            _open?.Activate();
            return;
        }
        var report = project.Validate();
        if (report.HasErrors)
        {
            await DesignerUi.Alert(owner, "Test Run", "Validate found errors. Fix them before Test Run.\n\n" + string.Join("\n", report.Errors.Take(20)));
            return;
        }
        if (report.Warnings.Count > 0 && Program.CaptureEditorDir is null && Program.CaptureEditorLiveDir is null && Program.CaptureProjectDir is null && Program.RenderTestIndicatorDir is null && Program.RenderTestJh21Dir is null && Program.RenderTestContrastDir is null)
            await DesignerUi.Alert(owner, "Test Run", "Warnings (Test Run will continue):\n\n" + string.Join("\n", report.Warnings.Take(12)));

        var saved = ProjectWriter.WriteTestRunCopy(project);
        _tempRoot = Path.GetDirectoryName(saved.Folder);
        var rt = new Runtime(StationProject.Open(saved.ManifestPath), endpoint ?? project.Station.ActiveEndpoint);
        var w = new MainWindow(rt, testRun: true, startPoller: startPoller);
        _open = w;
        w.Closed += (_, _) =>
        {
            try { rt.Dispose(); } catch { /* ignore */ }
            Cleanup();
            _open = null;
            StateChanged?.Invoke();
        };
        w.Show(owner);
        StateChanged?.Invoke();
    }

    /// <summary>The open Test Run window, or null (tests).</summary>
    internal static MainWindow? Open => _open;

    public static void Stop()
    {
        if (_open is null) return;
        _open.Close();
    }

    static void Cleanup()
    {
        if (_tempRoot is null) return;
        try
        {
            if (Directory.Exists(_tempRoot) && Path.GetFileName(_tempRoot)!.StartsWith("studio500-view-testrun-", StringComparison.Ordinal))
                Directory.Delete(_tempRoot, recursive: true);
        }
        catch { /* temp cleanup is best-effort */ }
        _tempRoot = null;
    }
}
