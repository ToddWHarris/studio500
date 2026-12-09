using System.Text.RegularExpressions;

/// <summary>v045: 0.4.5 automation port for View and the HMI runtime. Source checks;
/// tests/check-automation.sh drives the live port.</summary>
static class V045Tests
{
    public static void Run(Action<bool, string> Check)
    {
        var repo = FindRepoRoot();
        string Src(params string[] p) => File.ReadAllText(Path.Combine([repo, "src", "Studio500.View", .. p]));
        var prog = Src("Program.cs");
        var app = Src("App.cs");
        var proj = Src("Studio500.View.csproj");
        var va = Src("Automation", "ViewAutomation.cs");
        Check(prog.Contains("case \"--automation-port\"") && prog.Contains("STUDIO500_AUTOMATION_PORT"), "--automation-port N and STUDIO500_AUTOMATION_PORT=N turn the port on");
        Check(Regex.IsMatch(prog, @"ap is <= 1024 or >= 65536") && prog.Contains("envPort is > 1024 and < 65536"), "only ports 1025 to 65535 are accepted");
        Check(prog.Contains("public static int? AutomationPort;") && !Regex.IsMatch(prog, @"AutomationPort\s*=\s*\d"), "the port is off by default (no default number)");
        Check(app.Contains("Program.AutomationPort is int ap") && app.Contains("ViewAutomation.StartDesigner(desktop, dw, ap)") && app.Contains("ViewAutomation.StartRuntime(desktop, w, rt, ap)"),
            "Designer and HMI runtime start the port only when asked");
        Check(Regex.Matches(app, @"else if \(Program\.AutomationPort is int ap\)").Count == 2, "capture and render harness modes never start it");
        Check(proj.Contains("Studio500.Core/Automation/AutomationServer.cs") && proj.Contains("Studio500.Desktop/AutomationUi.cs"), "the port code is the shared Studio 500 one (127.0.0.1 only, loopback check per request)");
        Check(!va.Contains("SaveChangesChoice") && !Regex.IsMatch(va, @"DesignerUi\.(Alert|Confirm|SaveChanges)") && va.Contains("never answered"), "View commands never answer prompts");
        Check(va.Contains("\"open\"") && va.Contains("unsaved edits") && va.Contains("has no .s5v yet"), "open refuses with unsaved edits; save refuses when Save As would need the file picker");
        foreach (var c in new[] { "state", "open", "screen", "select", "place", "bind", "set", "undo", "validate", "save", "compile", "testrun", "testrun/stop", "navigate", "read", "tap" })
            Check(va.Contains("s.Add(\"" + c + "\""), "command " + c);
        Check(va.Contains("_ = dw.Compile()") && va.Contains("_ = dw.TestRun()") && !va.Contains("await dw.TestRun()"),
            "compile and Test Run return at once (prompts stay open for window/press)");
    }

    static string FindRepoRoot()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d is not null && !File.Exists(Path.Combine(d.FullName, "src", "Directory.Build.props"))) d = d.Parent;
        return d?.FullName ?? Directory.GetCurrentDirectory();
    }
}
