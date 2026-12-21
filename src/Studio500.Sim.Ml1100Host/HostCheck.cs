// Copyright (c) Bartlow Enterprises. All rights reserved.
// Studio500.Sim in the team's real EmulatorHost: load through ISimModelLoader, tick through the real SimRuntime,
// physical outputs and field image. Deterministic clock, no sockets, no bench, no files outside a temp folder.
using Studio500.Sim.Ml1100Host;
using Studio500Emulator;
using Studio500Emulator.MachineSim;

int pass = 0, fail = 0;
void C(string label, bool ok, string detail = "")
{
    if (ok) pass++; else fail++;
    Console.WriteLine($"- {(ok ? "PASS" : "FAIL")}: {label}{(detail.Length > 0 ? " " + detail : "")}");
}

string slc = Path.Combine(AppContext.BaseDirectory, "data", "BENCH_R0_ML1100.SLC");
if (!File.Exists(slc))
{
    Console.WriteLine("- SKIP: Machine Sim host checks (fixture not present: data/BENCH_R0_ML1100.SLC)");
    Console.WriteLine("HostCheck: 0 PASS, 0 FAIL, skipped");
    return 0;
}
string root = Path.Combine(Path.GetTempPath(), "studio500-sim-hostcheck-" + Environment.ProcessId);
Directory.CreateDirectory(root);
try
{
    var clock = new ManualClock();
    var host = EmulatorHost.FromSlc(slc, clock);
    host.Sim.PathPolicy = new SimPathPolicy(root, null);
    host.Sim.Loader = new StudioSimModelLoader();
    ushort I(int w) => host.Data.GetWord(1, BenchFiles.TypeI, 0, w);
    void Scan(int n = 1)
    {
        for (int i = 0; i < n; i++)
        {
            clock.Advance(TimeSpan.FromMilliseconds(2));
            lock (host.Gate) { host.Engine.ScanOnce(); host.Sim.AfterScanUnderGate(); }
        }
        host.Sim.Drain();
    }
    void Mode(ushort s21) { lock (host.Gate) host.Data.SetWord(2, BenchFiles.TypeS, 1, 0, s21); }

    File.WriteAllText(Path.Combine(root, "bad1400.sim.json"), "{\"schema\":\"studio500.sim\",\"version\":1,\"processor\":\"1766-L32BXBA\"}");
    host.Sim.Load("bad1400.sim.json");
    C("Host: a 1766 sim file is refused through the real loader by the identity guard (emulator reports 1100 identity)",
        host.Sim.State == SimState.Unloaded && host.Sim.Errors.Any(e => e.Contains("MicroLogix 1100 identity") && e.Contains("1766 (MicroLogix 1400) emulator model")), string.Join(" | ", host.Sim.Errors));
    // ML1400 job: the identity the emulator reports on ENIP List Identity (the team's DownloadController.ListIdentityReply,
    // read only). Mocked header; nothing is sent anywhere.
    {
        var reply = DownloadController.ListIdentityReply(new byte[24], 44818);
        string ascii = System.Text.Encoding.ASCII.GetString(reply);
        int at = ascii.IndexOf("1763-", StringComparison.Ordinal);
        string product = at < 0 ? "" : ascii.Substring(at, reply[at - 1]);
        C("Host identity: the emulator's ENIP product name is an 1100 (1763-L16BWA B/9.00), and the guard refuses a 1766 sim against it",
            product == "1763-L16BWA B/9.00" && Studio500.Sim.SimHostIdentity.Check("1766-L32BWAA", product) is not null, product);
        C("Host identity: /sim/status reports catalog 1763-L16BWA for the guard (Operator Station path)",
            host.Sim.StatusJson().Contains("\"catalog\":\"1763-L16BWA\"") && Studio500.Sim.SimOperator.ParseStatus(host.Sim.StatusJson()) is { Catalog: "1763-L16BWA" });
        Studio500.Sim.SimCapabilities.IdentityGuard = false;
        host.Sim.Load("bad1400.sim.json");
        Studio500.Sim.SimCapabilities.IdentityGuard = true;
        C("Host identity: with the capability flag off, the 1766 sim is still refused (layout and validator: project controller is 1763-L16BWA)",
            host.Sim.State == SimState.Unloaded && host.Sim.Errors.Any(e => e.Contains("project controller") || e.Contains("1763-L16BWA")), string.Join(" | ", host.Sim.Errors));
    }

    File.WriteAllText(Path.Combine(root, "reserved.sim.json"), """
    {"schema":"studio500.sim","version":1,"processor":"1763-L16BWA",
     "devices":[{"type":"motor","id":"m1","name":"M","runOutput":"O:0/1","auxInput":"I:0.2/0"}]}
    """);
    host.Sim.Load("reserved.sim.json");
    C("Host: a reserved word (I:0.2) is refused at /sim/load", host.Sim.State == SimState.Unloaded && host.Sim.Errors.Any(e => e.Contains("I:0.2")), string.Join(" | ", host.Sim.Errors));

    File.WriteAllText(Path.Combine(root, "good.sim.json"), """
    {"schema":"studio500.sim","version":1,"processor":"1763-L16BWA",
     "devices":[
       {"type":"cylinder","id":"cyl1","name":"Clamp","solenoid":"single","extendOutput":"O:0/2",
        "extendedSensor":"I:0/5","retractedSensor":"I:0/4","extendMs":400,"retractMs":350,"initial":"retracted"},
       {"type":"analog","id":"ai1","name":"Level","input":"I:0.4","mode":"constant","value":512}],
     "faults":[{"id":"f1","name":"Clamp extended stuck off","enabled":false,"mode":"stuckOff","target":"I:0/5"}]}
    """);
    string res = host.Sim.Load("good.sim.json");
    C("Host: a valid 1100 sim loads with StudioSimModelLoader", host.Sim.State == SimState.Loaded, res + " " + string.Join(" | ", host.Sim.Errors));
    C("Host: Reset wrote the initial state into the field image (I:0/4 on, I:0.4 = 512)", (host.Io.Field.Get(0) & 0x10) != 0 && host.Io.Field.Get(4) == 512);
    host.Sim.Run();
    Mode(BenchFiles.RemoteRunS21);
    lock (host.Gate) host.Io.SetOutputForce(0, 0x0004, 0x0004); // O:0/2 terminal on in Run (force hits terminals, not O:)
    Scan(1);
    C("Host: I: data table follows the field image after the input scan (I:0/4 on, I:0.4 = 512)", (I(0) & 0x10) != 0 && I(4) == 512, $"(I:0.0 0x{I(0):X4}, I:0.4 {I(4)})");
    C("Host: the first tick after /sim/run has Delta 0 (sim Now still 0)", host.Sim.Now == TimeSpan.Zero, $"({host.Sim.Now.TotalMilliseconds} ms)");
    while (host.Sim.Now.TotalMilliseconds < 1000 && (host.Io.Field.Get(0) & 0x20) == 0) Scan();
    C("Host: forced O:0/2 terminal in Run extends the cylinder; I:0/5 on at 400 ms of sim time", host.Sim.Now.TotalMilliseconds == 400, $"({host.Sim.Now.TotalMilliseconds} ms)");
    Scan();
    C("Host: the ladder sees I:0/5 in the I: file", (I(0) & 0x20) != 0);
    Mode(0x0021); // Remote Program: terminals dead (1763-UM001G line 9395)
    int t = 0; while (t < 1000 && (host.Io.Field.Get(0) & 0x10) == 0) { Scan(); t += 2; }
    C("Host: Program mode kills the terminals; the single-solenoid cylinder springs back in 350 ms", t == 350, $"({t} ms)");
    ushort before = host.Io.Field.Get(0);
    host.Reset();
    C("Host: emulator /reset keeps the sim's field image", host.Io.Field.Get(0) == before && host.Sim.State == SimState.Running);
    string st = host.Sim.StatusJson();
    C("Host: /sim/status lists the Studio500.Sim devices and faults", st.Contains("\"cyl1\"") && st.Contains("Retracted") && st.Contains("\"f1\""), st.Length > 300 ? st[..300] : st);
    C("Host: device-state events are described by name", st.Contains("Clamp", StringComparison.Ordinal) && st.Contains("Extending", StringComparison.Ordinal));
    var hook = (StudioSimHook)host.Sim.Model!;
    lock (host.Gate) hook.Model.SetFaultEnabled("f1", true);
    Mode(BenchFiles.RemoteRunS21);
    lock (host.Gate) host.Io.SetOutputForce(0, 0x0004, 0x0004); // emulator /reset clears forces (notes section 3)
    Scan(300);
    C("Host: stuckOff fault holds I:0/5 off although the cylinder is extended", (I(0) & 0x20) == 0 && hook.Model.DeviceStateName(0) == "Extended", $"(I:0.0 0x{I(0):X4}, field 0x{host.Io.Field.Get(0):X4}, {hook.Model.DeviceStateName(0)}, force mask 0x{host.Io.OutputForceMask(0):X4}, term 0x{host.Sim.Outputs.Get(0):X4})");
    C("Host: no sim write was rejected by the field image", host.Io.RejectedWrites == 0, $"({host.Io.RejectedWrites})");
    for (int i = 0; i < 100; i++) { clock.Advance(TimeSpan.FromMilliseconds(2)); lock (host.Gate) host.Sim.AfterScanUnderGate(); while (host.Sim.Events.TryRead(out _)) { } }
    long b0 = GC.GetAllocatedBytesForCurrentThread();
    for (int i = 0; i < 2000; i++)
    {
        clock.Advance(TimeSpan.FromMilliseconds(2));
        if (i % 200 == 0) lock (host.Gate) host.Io.SetOutputForce(0, (ushort)(i % 400 == 0 ? 0 : 4), 0x0004);
        lock (host.Gate) host.Sim.AfterScanUnderGate();
        while (host.Sim.Events.TryRead(out _)) { }
    }
    long bytes = GC.GetAllocatedBytesForCurrentThread() - b0;
    C("Host: 2000 real host ticks through the adapter allocate 0 bytes", bytes == 0, $"({bytes} bytes)");
    host.Sim.Unload();
    C("Host: unload returns to the legacy input path", host.Sim.State == SimState.Unloaded && !host.Io.FieldActive);
    C("Host: unload clears the faulted field image and /sim/status lists no active fault",
        host.Io.Field.Get(0) == 0 && !host.Sim.StatusJson().Contains("\"f1\""), host.Sim.StatusJson() is var sj && sj.Length > 200 ? sj[..200] : sj);
    C("Host: the host's unload already called StudioSimHook.Dispose (the team's SimRuntime, notes section 9)", hook.IsDisposed);
    string? twice = null;
    try { hook.Dispose(); hook.Dispose(); } catch (Exception ex) { twice = ex.Message; }
    C("Host: StudioSimHook.Dispose is idempotent (called again twice after the host's own Dispose: no throw)", twice is null && hook.IsDisposed, twice ?? "");
    C("Host: StudioSimHook.Dispose (unload) clears every fault; toggles are refused afterwards",
        hook.Model.ActiveFaultCount == 0 && !hook.Model.SetFaultEnabled("f1", true));
    host.Sim.Load("good.sim.json");
    var hook2 = (StudioSimHook)host.Sim.Model!;
    C("Host: a reload starts from the file (f1 off as saved), not from the fault toggled before unload", !hook2.Model.FaultEnabled("f1"));
    host.Sim.Load("good.sim.json");
    var hook3 = host.Sim.Model as StudioSimHook;
    C("Host: a /sim/load over a loaded sim disposes the old hook once and the new one is live",
        hook2.IsDisposed && hook3 is not null && !ReferenceEquals(hook2, hook3) && !hook3.IsDisposed, $"({host.Sim.State})");
    host.Sim.Unload();
    C("Host: unload after load-over-load disposes the current hook", hook3 is not null && hook3.IsDisposed);

    // ---- expansion slots, SLOTS.SLC shape (the owner's RSLogix 500 test project, lines 5-12) ----
    // Catalog only: the emulator fills each module's words from its KnownModules (IoLayout.cs 09:37).
    const string slotsJson = """
    {"catalog":"1763-L16BWA","modules":[{"slot":1,"catalog":"1762-IQ16"},{"slot":2,"catalog":"1762-OB16"},{"slot":3,"catalog":"1762-IT4"},{"slot":4,"catalog":"1762-OF4"}]}
    """;
    var hl = IoLayout.FromJson(slotsJson);
    var sl = StudioSimModelLoader.ToSimLayout(hl, out var slErr);
    C("Host: the SLOTS layout maps through the loader (I 6+1+0+6+2 = 15, O 4+0+1+0+4 = 9 words, all indexes agree)",
        sl is not null && sl.Inputs.Length == 15 && sl.Outputs.Length == 9, slErr ?? "");
    C("Host: I:1/15 and O:2/15 land on the emulator's own InputIndex(1,0) / OutputIndex(2,0)",
        sl is not null && Studio500.Sim.SimAddress.TryResolve("I:1/15", sl, null, out var a1, out _) && a1.FlatWord == hl.InputIndex(1, 0)
        && Studio500.Sim.SimAddress.TryResolve("O:2/15", sl, null, out var a2, out _) && a2.FlatWord == hl.OutputIndex(2, 0));
    C("Host: OF4 input words I:4.0 and I:4.1 exist on both sides; I:2.0 (OB16) exists on neither",
        hl.InputIndex(4, 1) >= 0 && hl.InputIndex(4, 2) < 0 && hl.InputIndex(2, 0) < 0 && sl is not null && sl.InputIndex(4, 1) == hl.InputIndex(4, 1) && sl.InputIndex(2, 0) < 0);
    string? wrongErr = null; IoLayout? hlWrong = null;
    try { hlWrong = IoLayout.FromJson("""{"catalog":"1763-L16BWA","modules":[{"slot":1,"catalog":"1762-IQ16","inputs":[{"kind":"discrete"},{"kind":"discrete"}],"outputs":[]}]}"""); }
    catch (Exception ex) { wrongErr = "emulator: " + ex.Message; }
    if (hlWrong is not null) StudioSimModelLoader.ToSimLayout(hlWrong, out wrongErr);
    C("Host: a module with the wrong word count (IQ16 with 2 input words) is refused, never re-guessed",
        wrongErr is not null && (hlWrong is null || wrongErr.Contains("SCAN_IN 1")), wrongErr ?? "(accepted)");
    var hlUnk = IoLayout.FromJson("""{"catalog":"1763-L16BWA","modules":[{"slot":1,"catalog":"1762-XX99","inputs":[{"kind":"discrete","mask":255}],"outputs":[]}]}""");
    C("Host: an unknown module catalog (1762-XX99) is refused by Studio500.Sim with a clear message, even when the emulator accepts its words",
        StudioSimModelLoader.ToSimLayout(hlUnk, out var unkErr) is null && unkErr!.Contains("not in the Sim module catalog") && unkErr.Contains("1762-XX99"), unkErr ?? "");
    C("Host: emulator KnownModules IT4 I:3.0 to I:3.3 are AnalogUnknownRange (RangeKnown false); I:3.4/3.5 reserved",
        Enumerable.Range(0, 4).All(w => hl.Expansion.Single(m => m.Slot == 3).Inputs[w] is { Kind: IoWordKind.Analog, RangeKnown: false })
        && hl.Expansion.Single(m => m.Slot == 3).Inputs.Skip(4).All(w => w.Kind == IoWordKind.Reserved));
    C("Host: the loader keeps the IT4 channels range unknown on the Studio500.Sim side (RangeKnown false)",
        sl is not null && Enumerable.Range(0, 4).All(w => !sl.Inputs[sl.InputIndex(3, w)].RangeKnown) && sl.Inputs[sl.InputIndex(0, 4)].RangeKnown);
    var it4Pick = sl is null ? null : Studio500.Sim.SimPicker.Options(sl, Studio500.Sim.SimPickKind.InputWord, Studio500.Sim.SimPickList.Inputs,
        new Studio500.Sim.SimPickContext("device a9", true), null, null, null).FirstOrDefault(o => o.Address == "I:3.0");
    C("Host: the dropdown lists I:3.0 as 'range unknown' and a writer cannot pick it",
        it4Pick is not null && it4Pick.Note == Studio500.Sim.SimPickOption.RangeUnknown && !it4Pick.Selectable);
    host.ConfigureIo(hl);
    File.WriteAllText(Path.Combine(root, "it4.sim.json"), """
    {"schema":"studio500.sim","version":1,"processor":"1763-L16BWA",
     "devices":[{"type":"analog","id":"t1","name":"Oven temp","input":"I:3.0","mode":"constant","value":100}]}
    """);
    host.Sim.Load("it4.sim.json");
    C("Host: a sim that drives IT4 I:3.0 is refused at /sim/load with 'range unknown' (nothing driven on a guess)",
        host.Sim.State == SimState.Unloaded && host.Sim.Errors.Any(e => e.Contains("range unknown")), string.Join(" | ", host.Sim.Errors));
    File.WriteAllText(Path.Combine(root, "slots.sim.json"), """
    {"schema":"studio500.sim","version":1,"processor":"1763-L16BWA",
     "devices":[{"type":"motor","id":"m1","name":"Expansion motor","runOutput":"O:2/5","auxInput":"I:1/3","startMs":10,"stopMs":10}]}
    """);
    host.Sim.Load("slots.sim.json");
    host.Sim.Run();
    Mode(BenchFiles.RemoteRunS21);
    int o2 = hl.OutputIndex(2, 0), i1 = hl.InputIndex(1, 0);
    lock (host.Gate) host.Io.SetOutputForce(o2, 0x0020, 0x0020);
    Scan(20);
    C("Host: on the SLOTS layout a motor on O:2/5 drives its aux contact I:1/3 in the field image",
        host.Sim.State == SimState.Running && (host.Io.Field.Get(i1) & 0x0008) != 0,
        $"({host.Sim.State} {string.Join(" | ", host.Sim.Errors)} field I:1.0 0x{host.Io.Field.Get(i1):X4})");
    C("Host: the ladder sees I:1/3 at data file I1 element 1 (slot), sub 0 (word), per SLOTS.SLC DATA I:1",
        host.Data.TryGetWord(1, BenchFiles.TypeI, 1, 0, out var i10) && (i10 & 0x0008) != 0, $"(0x{i10:X4})");
    host.Sim.Unload();

    // Operator Station (11/24): the panel's request bodies through the real /sim/device parser (SimRuntime.DeviceControl).
    string? sample = null;
    for (var d = new DirectoryInfo(AppContext.BaseDirectory); d is not null && sample is null; d = d.Parent)
        if (File.Exists(Path.Combine(d.FullName, "sim-samples", "sample-operator-station.sim.json"))) sample = Path.Combine(d.FullName, "sim-samples", "sample-operator-station.sim.json");
    if (sample is null) Console.WriteLine("- SKIP: Host Operator Station sample checks (fixture not present: sim-samples/sample-operator-station.sim.json)");
    else C("Host: sim-samples/sample-operator-station.sim.json found", true, sample);
    if (sample is not null)
    {
        File.Copy(sample, Path.Combine(root, "operator.sim.json"), true);
        host.Sim.Load("operator.sim.json");
        C("Host: the Operator Station sample loads on the SLOTS layout (the station is storage only)", host.Sim.State == SimState.Loaded, string.Join(" | ", host.Sim.Errors));
        host.Sim.Run();
        Mode(BenchFiles.RemoteRunS21);
        lock (host.Gate) host.Io.ClearOutputForces();
        Scan(2);
        bool Bit(int w, int b) => (host.Io.Field.Get(w) & (1 << b)) != 0;
        int sl1 = hl.InputIndex(1, 0);
        C("Host: E-stop es1 released = 1 on I:0/8 (NC) after load", Bit(0, 8));
        string r1 = host.Sim.DeviceControl("es1", Studio500.Sim.SimOperator.Body("estop", "push")); Scan(2);
        bool esIn = !Bit(0, 8);
        host.Sim.DeviceControl("es1", Studio500.Sim.SimOperator.Body("estop", "pull")); Scan(2);
        C("Host: E-stop push writes I:0/8 = 0, pull out writes 1 (through /sim/device {\"pressed\":bool})", esIn && Bit(0, 8), r1);
        host.Sim.DeviceControl("pb1", Studio500.Sim.SimOperator.Body("momentary", "down"));
        for (int i = 0; i < 4; i++) { Scan(125); host.Sim.DeviceControl("pb1", Studio500.Sim.SimOperator.Body("momentary", "down")); } // renew every 250 ms (G1)
        Scan(125);
        bool pbHeld = Bit(0, 0);
        bool pilotState = Studio500.Sim.SimAddress.TryResolve("O:0/4", sl!, null, out var o04) && Studio500.Sim.SimOperator.PilotFromState(host.StateJson(), o04) == true;
        var heldOutputs = Studio500.Sim.SimOperator.ParseOutputs(host.Sim.OutputsJson());
        bool pilotOut = Studio500.Sim.SimOperator.PilotValue(o04, heldOutputs, null) == true;
        host.Sim.DeviceControl("pb1", Studio500.Sim.SimOperator.Body("momentary", "up")); Scan(2);
        C("Host: momentary pb1 held 1.2 s with a 500 ms lease renewed every 250 ms stays on (I:0/0 = 1) and goes off on release", pbHeld && !Bit(0, 0));
        C("Host: the O:0/4 pilot light reads on from /sim/outputs while pb1 is held (BENCH ladder rung 15: O:0/4 = effective input 0)",
            pilotOut, host.Sim.OutputsJson());
        C("Host: the same O:0/4 pilot still reads on from /state (older-emulator fallback) while held", pilotState, host.StateJson());
        host.Sim.DeviceControl("sel2", Studio500.Sim.SimOperator.Body("selector3", "select", "Hand")); Scan(1);
        bool hand = Bit(sl1, 0) && !Bit(sl1, 1);
        host.Sim.DeviceControl("sel2", Studio500.Sim.SimOperator.Body("selector3", "select", "Auto")); Scan(1);
        bool auto = !Bit(sl1, 0) && Bit(sl1, 1);
        C("Host: 3-position sel2 Hand then Auto: one select sets both I:1/0 and I:1/1 in the same scan", hand && auto, $"(I:1.0 0x{host.Io.Field.Get(sl1):X4})");
        Scan(1); // the input scan copies the field image at the start of the next scan (I: one tick behind)
        C("Host: on the next scan the ladder sees both 3-position bits together at I1 element 1 (slot 1)", host.Data.TryGetWord(1, BenchFiles.TypeI, 1, 0, out var i1w) && (i1w & 0x0003) == 0x0002, $"(0x{i1w:X4})");
        bool refused = false;
        try { host.Sim.DeviceControl("sel2", Studio500.Sim.SimOperator.Body("selector3", "select", "Manual")); } catch (InvalidDataException) { refused = true; }
        C("Host: an unknown selector position is refused (400), the bits stay", refused && !Bit(sl1, 0) && Bit(sl1, 1));
        var hst = Studio500.Sim.SimOperator.ParseStatus(host.Sim.StatusJson());
        C("Host: /sim/status parses for the panel (running, device states es1 Released, sel2 Auto)", hst is { State: "running" } && hst.Devices["es1"] == "Released" && hst.Devices["sel2"] == "Auto");

        // G1: hold lease. The panel sends {"pressed":true,"holdMs":500} every 250 ms.
        string holdBody = Studio500.Sim.SimOperator.Body("momentary", "down");
        C("Host: the panel hold body is {\"pressed\":true,\"holdMs\":500}", holdBody == "{\"pressed\":true,\"holdMs\":500}");
        string holdReply = host.Sim.DeviceControl("pb1", holdBody);
        C("Host: a hold lease reply carries holdMs 500 and is not clamped", holdReply.Contains("\"holdMs\":500") && holdReply.Contains("\"clamped\":false") && holdReply.Contains("pressed=true"), holdReply);
        var stHold = host.Sim.StatusJson();
        C("Host: /sim/status lists the pb1 lease while it is held", stHold.Contains("\"id\":\"pb1\"") && stHold.Contains("leases"), stHold.Contains("leases") ? "leases present" : stHold);
        Scan(200); // 400 ms, still inside 500 ms
        C("Host: the hold is still on after 400 ms without a renew (lease 500 ms)", Bit(0, 0));
        Scan(100); // +200 ms = 600 ms total, lease should have expired and AfterScan released it
        C("Host: the hold expires and releases the button when the lease is not renewed (600 ms > 500 ms)", !Bit(0, 0));
        host.Sim.DeviceControl("pb1", holdBody);
        Scan(100); // 200 ms
        host.Sim.DeviceControl("pb1", holdBody); // renew, same as the panel's 250 ms tick
        Scan(200); // another 400 ms; without the renew the 500 ms lease would have ended
        bool renewed = Bit(0, 0);
        host.Sim.DeviceControl("pb1", Studio500.Sim.SimOperator.Body("momentary", "up")); Scan(2);
        C("Host: renewing {\"pressed\":true,\"holdMs\":500} at 200 ms keeps the button held past the first deadline, and release still goes off",
            renewed && !Bit(0, 0));

        // G2: GET /sim/outputs (and the same slots array on /sim/status).
        string outJson = host.Sim.OutputsJson();
        var outs = Studio500.Sim.SimOperator.ParseOutputs(outJson);
        bool o04ok = Studio500.Sim.SimAddress.TryResolve("O:0/4", sl!, null, out var o04b)
            && Studio500.Sim.SimOperator.PilotFromOutputs(outs!, o04b) is bool;
        bool o25ok = Studio500.Sim.SimAddress.TryResolve("O:2/5", sl!, null, out var o25b)
            && outs is not null && Studio500.Sim.SimOperator.PilotFromOutputs(outs, o25b) is not null;
        C("Host: GET /sim/outputs parses and covers slot 0 and expansion slot 2 (O:2/5)",
            outs is not null && outs.Slots.Any(s => s.Slot == 0) && outs.Slots.Any(s => s.Slot == 2 && s.Catalog == "1762-OB16") && o04ok && o25ok, outJson);
        var fromStatus = Studio500.Sim.SimOperator.ParseOutputs(host.Sim.StatusJson());
        C("Host: /sim/status carries the same outputs array the panel can parse",
            fromStatus is not null && fromStatus.Slots.Count == outs!.Slots.Count);
        C("Host: when /sim/outputs exists, PilotValue does not fall back to /state",
            Studio500.Sim.SimOperator.PilotValue(o25b, outs, host.StateJson()) is not null);
        host.Sim.Unload();
    }
}
catch (Exception ex) { fail++; Console.WriteLine("- FAIL: exception " + ex); }
finally { try { Directory.Delete(root, true); } catch { } }
Console.WriteLine($"HostCheck: {pass} PASS, {fail} FAIL");
return fail == 0 ? 0 : 1;

sealed class ManualClock : TimeProvider
{
    private long _ts;
    private DateTimeOffset _now = new(2026, 11, 24, 14, 0, 0, TimeSpan.Zero);
    public override DateTimeOffset GetUtcNow() => _now;
    public override long TimestampFrequency => TimeSpan.TicksPerSecond;
    public override long GetTimestamp() => _ts;
    public void Advance(TimeSpan t) { _now += t; _ts += t.Ticks; }
}
