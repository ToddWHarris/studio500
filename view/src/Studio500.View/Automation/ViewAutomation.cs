// Studio 500 View / HMI runtime automation commands. Bartlow Enterprises, all rights reserved.
// 0.4.5 the same local automation port as Logic, Launcher,
// Machine Sim and the Emulator window. Off unless --automation-port N or STUDIO500_AUTOMATION_PORT=N; 127.0.0.1 only.
// Generic commands (windows, window/press, window/type, window/check, menu, screenshot) come from the shared AutomationUi.
// Commands here drive the real Designer and runtime code paths. Prompts are never answered by the port: a command that
// opens a message (compile, toolbar validate) returns at once and the caller reads it with "windows" and answers it with
// window/press, as a person would. Writes from the runtime go through the same WritePolicy as a touch.
#if STUDIO500_AUTOMATION
using System.Text.Json.Nodes;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.VisualTree;
using Studio500.View.Comms;
using Studio500.Core.Automation;
using Studio500.Desktop;
using static Studio500.Core.Automation.AutomationServer;
using Studio500.View.Editor;

namespace Studio500.View;

static class ViewAutomation
{
    public const string DesignerApp = "Studio 500 View";
    public const string RuntimeApp = "Studio 500 HMI runtime";

    public static void StartDesigner(IClassicDesktopStyleApplicationLifetime desktop, DesignerWindow dw, int port)
        => AutomationUi.Start(desktop, DesignerApp, port, s => AddDesigner(s, dw));

    public static void StartRuntime(IClassicDesktopStyleApplicationLifetime desktop, MainWindow w, Runtime rt, int port)
        => AutomationUi.Start(desktop, RuntimeApp, port, s => AddRuntime(s, w, rt));

    static JsonArray Arr(IEnumerable<string> xs) { var a = new JsonArray(); foreach (var x in xs) a.Add(x); return a; }

    static JsonObject DesignerState(DesignerWindow dw)
    {
        var p = dw.Project;
        var o = new JsonObject
        {
            ["app"] = DesignerApp,
            ["version"] = Program.Version,
            ["project"] = p?.S5vPath ?? p?.SourceFolder,
            ["station"] = p?.Station.Station,
            ["dirty"] = p?.Dirty == true,
            ["page"] = dw.Page,
            ["screen"] = dw.Canvas.Screen?.Id,
            ["placing"] = dw.PlaceType,
            ["testRun"] = TestRunHost.IsRunning,
            ["status"] = dw.StatusText,
        };
        if (p is not null)
            o["screens"] = Arr(p.Screens.Select(s => s.Def.Id + " (" + s.Def.Kind + ")"));
        if (dw.Canvas.Screen is { } sc)
            o["objects"] = Arr(sc.Objects.Select(x => (string?)x["id"] + " (" + (string?)x["type"] + ")"));
        if (dw.Canvas.Selected is { } sel) o["selected"] = sel.DeepClone();
        o["toolbox"] = Arr(dw.ToolboxTypes.Select(t => t.Type + " = " + t.Label));
        return o;
    }

    static void AddDesigner(AutomationServer s, DesignerWindow dw)
    {
        s.Add("state", "Designer state: project, dirty, page, screen, objects, the selected object (all its properties), Toolbox types.",
            _ => Task.FromResult(Ok(DesignerState(dw))));
        s.Add("open", "Open a View project (.s5v). {\"path\":\"/home/user/.../NAME.s5v\"} Refused while there are unsaved edits (the port never answers Save Changes).", a =>
        {
            var path = Str(a, "path");
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path) && !Directory.Exists(path)) return Task.FromResult(Fail("give \"path\" of an existing .s5v"));
            if (dw.Project?.Dirty == true) return Task.FromResult(Fail("unsaved edits: save or discard them first (the port does not answer the Save Changes prompt)"));
            dw.OpenPath(path);
            return Task.FromResult(dw.HasProject ? Ok(DesignerState(dw)) : Fail("project did not open; see \"windows\" for the message"));
        });
        s.Add("screen", "Show a screen or popup on the canvas. {\"id\":\"overview\"}", a =>
        {
            var id = Str(a, "id") ?? "";
            return Task.FromResult(dw.ShowScreenById(id) ? Ok(DesignerState(dw)) : Fail("no screen or popup '" + id + "'"));
        });
        s.Add("select", "Select an object on the canvas by id (empty = select nothing). {\"id\":\"btn1\"}", a =>
        {
            var id = Str(a, "id");
            if (dw.Page != "canvas") return Task.FromResult(Fail("show a screen first (screen)"));
            if (!string.IsNullOrEmpty(id) && dw.Canvas.Screen?.Objects.Any(o => (string?)o["id"] == id) != true) return Task.FromResult(Fail("no object '" + id + "' on " + dw.Canvas.Screen?.Id));
            dw.Canvas.Select(string.IsNullOrEmpty(id) ? null : id);
            return Task.FromResult(Ok(DesignerState(dw)));
        });
        s.Add("place", "Place a Toolbox object, as clicking its Toolbox button and then the canvas. {\"type\":\"numericDisplay\" (see state.toolbox), \"x\":100, \"y\":120} (no x/y = centre)", a =>
        {
            var type = Str(a, "type") ?? "";
            var t = dw.ToolboxTypes.FirstOrDefault(x => x.Type.Equals(type, StringComparison.OrdinalIgnoreCase) || x.Label.Equals(type, StringComparison.OrdinalIgnoreCase));
            if (t.Type is null) return Task.FromResult(Fail("no Toolbox type '" + type + "'; types: " + string.Join(", ", dw.ToolboxTypes.Select(x => x.Type))));
            if (!dw.HasProject) return Task.FromResult(Fail("open a project first"));
            dw.StartPlace(t.Type, t.Label);
            if (Int(a, "x") is int x && Int(a, "y") is int y) dw.PlaceOnCanvas(x, y); else dw.PlaceAtCenter();
            return Task.FromResult(Ok(DesignerState(dw)));
        });
        s.Add("bind", "Bind a property of the selected object, as typing in its binding box. {\"property\":\"Value\", \"binding\":\"N7:0\"}", a =>
        {
            var err = dw.Properties.AutomationBind(Str(a, "property") ?? "", Str(a, "binding") ?? "");
            return Task.FromResult(err is null ? Ok(DesignerState(dw)) : Fail(err));
        });
        s.Add("set", "Set a property value on the selected object (one Undo step). {\"key\":\"fontSize\", \"value\":20}", a =>
        {
            var key = Str(a, "key");
            if (string.IsNullOrWhiteSpace(key)) return Task.FromResult(Fail("give \"key\""));
            var err = dw.Properties.AutomationSet(key, a["value"]);
            if (err is null) dw.Canvas.Redraw();
            return Task.FromResult(err is null ? Ok(DesignerState(dw)) : Fail(err));
        });
        s.Add("undo", "Edit > Undo.", _ => { dw.UndoForTest(); return Task.FromResult(Ok(DesignerState(dw))); });
        s.Add("validate", "Validate the project (pill and Errors list, no popup). Returns the errors and warnings.", _ =>
        {
            var r = dw.ValidateQuiet();
            if (r is null) return Task.FromResult(Fail("open a project first"));
            return Task.FromResult(Ok(new JsonObject { ["errors"] = Arr(r.Errors), ["warnings"] = Arr(r.Warnings) }));
        });
        s.Add("save", "File > Save to the project's .s5v. Refused when the project has no .s5v yet (Save As needs the file picker).", async _ =>
        {
            if (dw.Project is null) return Fail("open a project first");
            if (string.IsNullOrWhiteSpace(dw.Project.S5vPath)) return Fail("this project has no .s5v yet: use File > Save As... in the window");
            bool ok = await dw.Save(false);
            return ok ? Ok(DesignerState(dw)) : Fail("not saved: " + dw.StatusText);
        });
        s.Add("compile", "File > Compile Runtime (saves first). Returns at once; its result message stays open: read it with \"windows\" and press OK with window/press.", async a =>
        {
            if (dw.Project is null) return Fail("open a project first");
            if (string.IsNullOrWhiteSpace(dw.Project.S5vPath)) return Fail("this project has no .s5v yet: use File > Save As... in the window");
            _ = dw.Compile();
            await Task.Delay(400);
            return Ok(new JsonObject { ["started"] = true, ["status"] = dw.StatusText, ["prompts"] = PromptWindows() });
        });
        s.Add("testrun", "Test Run (F5) against the local emulator, as the toolbar button. Returns at once; a warning or error message stays open (answer with window/press). {\"stop\":true} or testrun/stop closes it.", async a =>
        {
            if (Bool(a, "stop", false)) { TestRunHost.Stop(); return Ok(new JsonObject { ["testRun"] = TestRunHost.IsRunning }); }
            if (dw.Project is null) return Fail("open a project first");
            _ = dw.TestRun();
            await Task.Delay(400);
            return Ok(new JsonObject { ["started"] = true, ["testRun"] = TestRunHost.IsRunning, ["status"] = dw.StatusText, ["prompts"] = PromptWindows() });
        });
        s.Add("testrun/stop", "Stop Test Run, as Test > Stop Test Run.", _ =>
        {
            TestRunHost.Stop();
            return Task.FromResult(Ok(new JsonObject { ["testRun"] = TestRunHost.IsRunning }));
        });
    }

    static IClassicDesktopStyleApplicationLifetime? Desk
        => Avalonia.Application.Current?.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime;

    /// <summary>Open message windows (Alert, Confirm, Binding) that a script should answer. The Designer and a Test Run /
    /// runtime window are left out so a running Test Run is not mistaken for a prompt.</summary>
    static JsonArray PromptWindows()
    {
        var a = new JsonArray();
        if (Desk is not { } d) return a;
        foreach (var w in d.Windows.Where(w => w.IsVisible && w is not DesignerWindow && w is not MainWindow))
        {
            var text = w.GetVisualDescendants().OfType<Avalonia.Controls.TextBlock>().Select(t => t.Text).FirstOrDefault(s => !string.IsNullOrWhiteSpace(s)) ?? "";
            a.Add(new JsonObject { ["title"] = w.Title ?? "", ["text"] = text });
        }
        return a;
    }

    static JsonObject RuntimeState(MainWindow w, Runtime rt) => new()
    {
        ["app"] = RuntimeApp,
        ["version"] = Program.Version,
        ["station"] = rt.Project.Station.Station,
        ["endpoint"] = rt.EndpointKey,
        ["comms"] = rt.Poller.Quality.ToString(),
        ["screen"] = w.CurrentScreen,
        ["user"] = rt.UserName,
        ["role"] = rt.RoleName,
        ["screens"] = Arr(rt.Project.Screens.Values.Where(s => s.Kind == "screen").Select(s => s.Id)),
        ["objects"] = Arr(w.Renderer?.TapActions.Keys ?? Enumerable.Empty<string>()),
        ["lastWriteError"] = rt.LastWriteError,
    };

    static void AddRuntime(AutomationServer s, MainWindow w, Runtime rt)
    {
        s.Add("state", "Runtime state: station, endpoint, comms, screen, user, screens and the touchable objects on this screen.",
            _ => Task.FromResult(Ok(RuntimeState(w, rt))));
        s.Add("navigate", "Go to a screen, as its nav button. {\"screen\":\"overview\"}", a =>
        {
            var id = Str(a, "screen") ?? "";
            w.Navigate(id);
            return Task.FromResult(string.Equals(w.CurrentScreen, id, StringComparison.OrdinalIgnoreCase) ? Ok(RuntimeState(w, rt)) : Fail("no screen '" + id + "'"));
        });
        s.Add("read", "Read polled values. {\"address\":\"N7:0\"} or {\"address\":\"B3:0/1,N7:0\"}", a =>
        {
            var o = new JsonObject();
            foreach (var x in (Str(a, "address") ?? "").Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
                o[x] = rt.Value(x)?.ToString();
            return Task.FromResult(Ok(new JsonObject { ["values"] = o, ["comms"] = rt.Poller.Quality.ToString() }));
        });
        s.Add("tap", "Tap an object on the current screen by id (the same action as a touch; writes pass the write policy and roles). {\"object\":\"btn1\"}", a =>
        {
            var id = Str(a, "object") ?? "";
            if (w.Renderer?.TapActions.TryGetValue(id, out var act) != true) return Task.FromResult(Fail("no touchable object '" + id + "' on " + w.CurrentScreen));
            act!();
            return Task.FromResult(Ok(RuntimeState(w, rt)));
        });
    }
}
#endif
