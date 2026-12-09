// Copyright (c) Bartlow Enterprises. All rights reserved.
// Starting the Machine Sim editor, and its offline screenshots (dark and light). No PLC or emulator contact.
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Media.Imaging;
using Avalonia.Styling;
using Avalonia.Threading;
using Studio500.Core.Studio;
using Studio500.Ladder;
using Studio500.Sim;

namespace Studio500.Desktop;

static class MachineSimLaunch
{
    /// <summary>--machine-sim [file.s5s or file.sim.json] [--catalog 1763-L16BWA] [--io-config IO.json] [--ladder project.SLC]</summary>
    public static Window Create(string? simPath, string? catalog, string? ioConfig, string? slc)
    {
        SimIoLayout layout;
        if (ioConfig is not null)
        {
            // An ioConfig that cannot be read or names an unknown module is refused, never replaced by a guess.
            if (!File.Exists(ioConfig)) throw new FileNotFoundException("ioConfig not found", ioConfig);
            if (!SimIoLayout.TryFromJson(File.ReadAllText(ioConfig), out var lj, out var le)) throw new InvalidDataException(ioConfig + ": " + le);
            layout = lj!;
        }
        else
        {
            // No --catalog: use the project's NAME.controller.json (Controller Properties) when the .SLC has one.
            catalog ??= slc is not null && File.Exists(slc)
                ? (Studio500.Core.Studio.LogicProjectArchive.IsProjectPath(slc) ? TryProjectCatalog(slc) : ControllerSidecar.TryRead(slc))
                : null;
            // Bul.1763 projects: the fixed 1100 layout (ControllerIdentityCheck.SimCatalog). No --ladder: the bench default.
            layout = SimIoLayout.Create(catalog ?? "1763-L16BWA");
        }
        return Create(simPath, layout, slc);
    }

    static string? TryProjectCatalog(string s5l)
    {
        try { return LadderApi.Load(s5l).ControllerCatalog; } catch { return null; }
    }

    public static Window Create(string? simPath, SimIoLayout layout, string? slc)
    {
        LadderProgram? prog = null;
        // The .EAS and _RUNGS.txt sidecars next to the .SLC give the symbols and descriptions (DocsLoader.FindSidecars,
        // the same rule the ladder editor uses). LoadSlc alone does not look for them.
        if (slc is not null && File.Exists(slc))
        {
            // A native project (.s5l) carries its own .EAS and RUNGS.txt (LadderApi.Load opens it).
            try
            {
                if (Studio500.Core.Studio.LogicProjectArchive.IsProjectPath(slc)) prog = LadderApi.Load(slc);
                else { var (eas, rungs) = DocsLoader.FindSidecars(slc); prog = LadderApi.LoadSlc(slc, eas, rungs); }
            }
            catch { prog = null; }
            // Auto-open <station>.s5s (or the older <station>.sim.json) beside the program when the caller did not name a sim file.
            simPath ??= SimStationFiles.ExistingDefaultSim(slc);
        }
        return new MachineSimWindow(simPath, layout, prog is null ? null : new LadderSimTable(prog), prog?.Docs, slc is null ? null : Path.GetFileName(slc), slc);
    }

    /// <summary>Example document for screenshots. Addresses show the shape only; they are not customer I/O.</summary>
    /// <summary>the owner's SLOTS.SLC shape (captures/expansion-slots-20261124 lines 5-12): IQ16, OB16, IT4, OF4 in slots 1-4.</summary>
    public static SimIoLayout SlotsLayout() => SimIoLayout.Create("1763-L16BWA", new[]
    {
        new SimExpansionModule(1, "1762-IQ16"), new SimExpansionModule(2, "1762-OB16"),
        new SimExpansionModule(3, "1762-IT4"), new SimExpansionModule(4, "1762-OF4"),
    });

    /// <summary>Example document for screenshots. Addresses show the shape only; they are not customer I/O.</summary>
    public static SimDocument Example()
    {
        var d = new SimDocument { Processor = "1763-L16BWA" };
        d.Devices.Add(new CylinderDevice { Id = "cyl1", Name = "Clamp cylinder", Solenoid = "double", ExtendOutput = "O:2/0", RetractOutput = "O:2/1", ExtendedSensor = "I:1/0", RetractedSensor = "I:1/1", ExtendMs = 400, RetractMs = 350 });
        d.Devices.Add(new MotorDevice { Id = "m1", Name = "Conveyor motor", RunOutput = "O:0/1", AuxInput = "I:0/6", StartMs = 100, StopMs = 100 });
        d.Devices.Add(new GenericDevice
        {
            Id = "gen1", Name = "Guard door", InitialState = "Closed",
            States = { new GenericState { Name = "Closed", Set = { new GenericSet { Address = "I:0/8", Value = 1 } } }, new GenericState { Name = "Open", Set = { new GenericSet { Address = "I:0/8", Value = 0 } } } },
            Transitions =
            {
                new GenericTransition { From = "Closed", To = "Open", When = new SimCondition { Address = "O:0/4", Cond = "rising" }, DelayMs = 500 },
                new GenericTransition { From = "Open", To = "Closed", When = new SimCondition { Address = "O:0/4", Cond = "off", ForMs = 200 } },
            },
        });
        d.Devices.Add(new AnalogDevice { Id = "ai1", Name = "Tank level", Input = "I:0.4", Mode = "sensor", EuMin = 0, EuMax = 100, Eu = 42, Units = "%" });
        d.Devices.Add(new AnalogDevice { Id = "ai2", Name = "Valve feedback", Input = "I:0.5", Mode = "follow", Source = "O:4.0", Scale = 1023.0 / 32760.0, Offset = 0, LagMs = 300 });
        d.Rules.Add(new SimRule { Id = "r1", Name = "Part ejected sensor", When = { new SimCondition { Address = "O:2/5", Is = "on", ForMs = 300 }, new SimCondition { Address = "I:0.4", Is = "above", Value = 300, Deadband = 10 } }, Then = { new SimAction { Address = "I:1/7", Action = "follow" } } });
        d.Faults.Add(new SimFault { Id = "f1", Name = "Clamp extended sensor stuck off", Mode = "stuckOff", Target = "I:1/0", Enabled = true });
        d.Faults.Add(new SimFault { Id = "f2", Name = "Level transmitter frozen", Mode = "stuckAt", Target = "I:0.4", Value = 512, Enabled = false });
        return d;
    }

    public static void Capture(IClassicDesktopStyleApplicationLifetime desktop, string dest)
    {
        var host = new Window { Width = 8, Height = 8, ShowInTaskbar = false, Opacity = 0, Position = new PixelPoint(40, 40) };
        desktop.MainWindow = host;
        host.Opened += async (_, _) =>
        {
            try
            {
                Directory.CreateDirectory(dest);
                string tmp = Path.Combine(Path.GetTempPath(), "studio500-sim-capture-" + Environment.ProcessId);
                Directory.CreateDirectory(tmp);
                string file = Path.Combine(tmp, "example.sim.json");
                SimJson.Save(Example(), file);
                string slc = Studio500.Settings.StudioPaths.Get(Studio500.Settings.StudioPaths.SampleSlcFile) ?? "";
                if (!File.Exists(slc)) Console.WriteLine("Machine Sim capture: no sample program, using an empty one. " + Studio500.Settings.StudioPaths.NotFoundMessage(Studio500.Settings.StudioPaths.SampleSlcFile));
                foreach (var (variant, tag) in new[] { (ThemeVariant.Dark, "dark"), (ThemeVariant.Light, "light") })
                {
                    if (Application.Current is { } app) app.RequestedThemeVariant = variant;
                    await Task.Delay(150);
                    var shots = tag == "dark"
                        ? new[] { ("cyl1", "device", -1, ""), ("cyl1", "dropdown", 2, ""), ("cyl1", "dropdown-slot1", 2, "IQ16"), ("r1", "dropdown-when", 0, ""), ("r1", "rule", -1, ""), ("gen1", "generic", -1, ""), ("ai2", "analog", -1, ""), ("ai1", "dropdown-analog", 0, ""), ("f1", "fault", -1, "") }
                        : new[] { ("cyl1", "device", -1, ""), ("cyl1", "dropdown", 2, ""), ("r1", "rule", -1, "") };
                    foreach (var (id, what, picker, filter) in shots)
                    {
                        var w = (MachineSimWindow)Create(file, SlotsLayout(), File.Exists(slc) ? slc : null);
                        object? sel = w.Document.Devices.FirstOrDefault(x => x.Id == id) as object ?? w.Document.Rules.FirstOrDefault(x => x.Id == id) as object ?? w.Document.Faults.FirstOrDefault(x => x.Id == id);
                        if (sel is not null) w.SelectForCapture(sel);
                        await Shot(w, Path.Combine(dest, $"studio500-machine-sim-{what}-{tag}-20261124.png"), picker, filter);
                    }
                }
                try { Directory.Delete(tmp, true); } catch { }
                desktop.Shutdown(0);
            }
            catch (Exception ex) { Console.Error.WriteLine(ex); desktop.Shutdown(1); }
        };
    }

    /// <summary>
    /// --check-machine-sim-dirty: open the file the way --machine-sim does, show the window, open every device, rule
    /// and fault editor, and report whether the editor thinks there are unsaved changes (the owner no * without an
    /// edit). Prints the first line that differs from the file as loaded. Exit 0 = clean, 1 = dirty, 2 = error.
    /// </summary>
    public static void DirtyCheck(IClassicDesktopStyleApplicationLifetime desktop, string? simPath, string? catalog, string? ioConfig, string? slc)
    {
        var host = new Window { Width = 8, Height = 8, ShowInTaskbar = false, Opacity = 0, Position = new PixelPoint(40, 40) };
        desktop.MainWindow = host;
        host.Opened += async (_, _) =>
        {
            int code = 2;
            try
            {
                if (simPath is null || !File.Exists(simPath)) throw new FileNotFoundException("sim file not found", simPath);
                var w = (MachineSimWindow)Create(simPath, catalog, ioConfig, slc);
                string before = SimJson.Serialize(w.Document);
                w.Show();
                await Task.Delay(700);
                Dispatcher.UIThread.RunJobs();
                var items = w.Document.Devices.Cast<object>().Concat(w.Document.Rules).Concat(w.Document.Faults)
                    .Concat(w.Document.OperatorStation?.Items ?? new()).ToList();
                foreach (var o in items) { w.SelectForCapture(o); await Task.Delay(150); Dispatcher.UIThread.RunJobs(); }
                string after = SimJson.Serialize(w.Document);
                bool dirty = w.IsDirty;
                Console.WriteLine($"dirty-check {Path.GetFileName(simPath)}: {items.Count} item(s) shown, IsDirty {dirty}, title \"{w.Title}\"");
                if (before != after)
                {
                    var a = before.Split('\n'); var b = after.Split('\n');
                    int i = 0; while (i < a.Length && i < b.Length && a[i] == b[i]) i++;
                    Console.WriteLine($"  first difference at line {i + 1}: was {(i < a.Length ? a[i].Trim() : "(end)")} now {(i < b.Length ? b[i].Trim() : "(end)")}");
                }
                code = dirty || w.Title.Contains(" *", StringComparison.Ordinal) ? 1 : 0;
                w.Close();
            }
            catch (Exception ex) { Console.Error.WriteLine(ex.Message); }
            desktop.Shutdown(code);
        };
    }

    /// <summary>
    /// --capture-operator-station: editor shots of the Operator Station items (dark and light), then the runtime panel
    /// against a running emulator on 127.0.0.1:adminPort (a temp emulator the caller started, temp ports only). The
    /// caller has loaded and started the sim. This drives only the sample's own devices, and releases them at the end.
    /// </summary>
    public static void CaptureStation(IClassicDesktopStyleApplicationLifetime desktop, string dest, string? simPath, string? ioConfig, string? slc, int adminPort)
    {
        var host = new Window { Width = 8, Height = 8, ShowInTaskbar = false, Opacity = 0, Position = new PixelPoint(40, 40) };
        desktop.MainWindow = host;
        host.Opened += async (_, _) =>
        {
            int code = 1;
            using var client = adminPort > 0 ? new SimHostClient(adminPort) : null;
            try
            {
                if (simPath is null || !File.Exists(simPath)) throw new FileNotFoundException("sim file not found", simPath);
                Directory.CreateDirectory(dest);
                foreach (var (variant, tag) in new[] { (ThemeVariant.Dark, "dark"), (ThemeVariant.Light, "light") })
                {
                    if (Application.Current is { } app) app.RequestedThemeVariant = variant;
                    await Task.Delay(150);
                    var w = (MachineSimWindow)Create(simPath, null, ioConfig, slc);
                    var st = w.Document.OperatorStation;
                    var sel = st?.Items.FirstOrDefault(i => i.Kind == SimOperator.Selector3) ?? st?.Items.FirstOrDefault(i => i.Kind == SimOperator.SelectorN) ?? st?.Items.FirstOrDefault();
                    if (sel is not null) w.SelectForCapture(sel);
                    await Shot(w, Path.Combine(dest, $"studio500-operator-station-editor-{tag}-20261124.png"));
                }
                if (client is null) { Console.WriteLine("no --admin-port: runtime panel shots skipped"); code = 0; desktop.Shutdown(code); return; }
                var doc = SimJson.Load(simPath, out _)!;
                var ids = doc.OperatorStation?.Items.Where(i => i.Device is not null).ToDictionary(i => i.Device!, i => i.Kind) ?? new();
                async Task Dev(string id, string body) { if (ids.ContainsKey(id)) { var (c, b) = await client.Device(id, body); Console.WriteLine($"  /sim/device/{id} {body} -> {c} {b.Trim()}"); } }
                async Task Setup(bool estopIn)
                {
                    foreach (var (id, kind) in ids)
                        switch (kind)
                        {
                            case SimOperator.Momentary: await Dev(id, SimOperator.Body(kind, "down")); break;
                            case SimOperator.Maintained: await Dev(id, SimOperator.Body(kind, "on")); break;
                            case SimOperator.EStop: await Dev(id, SimOperator.Body(kind, estopIn ? "push" : "pull")); break;
                            case SimOperator.Selector2 or SimOperator.Selector3 or SimOperator.SelectorN:
                                var dv = doc.Devices.OfType<SelectorDevice>().First(d => d.Id == id);
                                await Dev(id, SimOperator.Body(kind, "select", dv.Positions[^1].Name)); break;
                        }
                }
                var shots = new[] { ("dark", ThemeVariant.Dark, false), ("estop-dark", ThemeVariant.Dark, true), ("light", ThemeVariant.Light, false) };
                foreach (var (tag, variant, estopIn) in shots)
                {
                    if (Application.Current is { } app) app.RequestedThemeVariant = variant;
                    await Task.Delay(150);
                    await Setup(estopIn);
                    var ed = (MachineSimWindow)Create(simPath, null, ioConfig, slc);
                    ed.StationAdminPort = adminPort;
                    var panel = ed.CreateStationForCapture(); // same documentation lookup (.EAS symbols) as the editor
                    panel.Width = 1060; panel.Height = 760;
                    panel.WindowStartupLocation = WindowStartupLocation.Manual;
                    panel.Position = new PixelPoint(60, 30);
                    panel.Show();
                    for (int i = 0; i < 20 && !(panel.Connected && panel.HostStatus is { State: "running" }); i++) { await Task.Delay(150); await panel.Poll(); }
                    await Task.Delay(900); await panel.Poll(); await Task.Delay(300);
                    Console.WriteLine($"panel {tag}: connected {panel.Connected}, sim {panel.HostStatus?.State}, {panel.CardCount} card updaters, devices {string.Join(" ", panel.HostStatus?.Devices.Select(kv => kv.Key + "=" + kv.Value) ?? Array.Empty<string>())}");
                    await Shot(panel, Path.Combine(dest, $"studio500-operator-station-runtime-{tag}-20261124.png"));
                }
                // Fault injection: the Fault injection window, with a few faults on, then with the master off. Faults go back to off after.
                if (doc.Faults.Any(f => f.Mode == "master"))
                {
                    if (Application.Current is { } app2) app2.RequestedThemeVariant = ThemeVariant.Dark;
                    var ed2 = (MachineSimWindow)Create(simPath, null, ioConfig, slc);
                    ed2.StationAdminPort = adminPort;
                    foreach (var (fid, fon) in new[] { ("on-i0-7", true), ("miss-i0-4", true), ("miss-i1-3", true), ("on-i1-10", true) }) await client.Fault(fid, fon);
                    foreach (var (tag, masterOff) in new[] { ("faults-on", false), ("master-off", true) })
                    {
                        if (masterOff) await client.Fault("fault-enable", false);
                        var fw = ed2.CreateFaultsForCapture();
                        fw.Width = 1060; fw.Height = 700;
                        fw.WindowStartupLocation = WindowStartupLocation.Manual;
                        fw.Position = new PixelPoint(60, 30);
                        fw.Show();
                        for (int i = 0; i < 10; i++) { await Task.Delay(150); await fw.Poll(); }
                        await Task.Delay(300);
                        Console.WriteLine($"fault window {tag}: rows {fw.RowCount}, master ticked {fw.MasterBox.IsChecked}, boxes ticked {string.Join(",", fw.Boxes.Where(b => b.Value.IsChecked == true).Select(b => b.Key))}");
                        await Shot(fw, Path.Combine(dest, $"studio500-fault-injection-{tag}-20261202.png"));
                    }
                    await client.Fault("fault-enable", true);
                    foreach (var fid in new[] { "on-i0-7", "miss-i0-4", "miss-i1-3", "on-i1-10" }) await client.Fault(fid, false);
                }
                // Leave the temp emulator the way the sim started: release everything.
                foreach (var (id, kind) in ids)
                    switch (kind)
                    {
                        case SimOperator.Momentary: await Dev(id, SimOperator.Body(kind, "up")); break;
                        case SimOperator.Maintained: await Dev(id, SimOperator.Body(kind, "off")); break;
                        case SimOperator.EStop: await Dev(id, SimOperator.Body(kind, "pull")); break;
                    }
                code = 0;
            }
            catch (Exception ex) { Console.Error.WriteLine(ex); }
            desktop.Shutdown(code);
        };
    }

    static async Task Shot(Window w, string path, int picker = -1, string filter = "")
    {
        w.WindowStartupLocation = WindowStartupLocation.Manual;
        w.Position = new PixelPoint(60, 30);
        w.Show();
        await Task.Delay(700);
        if (picker >= 0 && w is MachineSimWindow ms) { ms.OpenPickerForCapture(picker, filter); await Task.Delay(500); }
        Dispatcher.UIThread.RunJobs();
        w.UpdateLayout();
        var scale = Math.Max(1.0, w.RenderScaling);
        int px = (int)Math.Ceiling(w.Bounds.Width * scale), py = (int)Math.Ceiling(w.Bounds.Height * scale);
        var bmp = new RenderTargetBitmap(new PixelSize(px, py), new Vector(96 * scale, 96 * scale));
        bmp.Render(w);
        bmp.Save(path);
        Console.WriteLine("wrote " + path + " " + px + "x" + py);
        w.Close();
        await Task.Delay(80);
    }
}
