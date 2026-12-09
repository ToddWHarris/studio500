// Copyright (c) Bartlow Enterprises. All rights reserved.
// RSLinx Classic (OPC DA) comms path. Offline: a fake OPC DA connector and session stand in for
// RSLinx; no COM, no registry, no PLC, no network. What the fake cannot show (a live RSLinx answering, real item syntax
// acceptance, real data) is NOT claimed here; see docs/rslinx-comms-20261205.md.
using System.Text.Json;
using Studio500.Core.Config;
using Studio500.Core.Plc;
using Studio500.Core.Plc.OpcDa;
using Studio500.Desktop;

namespace Studio500.Ladder.Verify;

static class RsLinxChecks
{
    sealed class FakeSession : IOpcDaSession
    {
        public string ProgId => "fake";
        public Dictionary<string, object?> Values = new(StringComparer.Ordinal);
        public Dictionary<string, short> Quality = new(StringComparer.Ordinal);
        public List<IReadOnlyList<string>> Reads = new();
        public List<(string Id, object Value)> Writes = new();
        public bool Disposed;
        public bool FailNext;
        public OpcDaServerStatus GetStatus() => new(1, "RUNNING", "Fake OPC", 1, 2, 3, 0);
        public IReadOnlyList<string> BrowseBranches(IReadOnlyList<string> path) => ["BranchA"];
        public IReadOnlyList<string> BrowseLeaves(IReadOnlyList<string> path, int max = 500) => [];
        public IReadOnlyList<OpcDaItemValue> Read(IReadOnlyList<string> ids, OpcDaSource source)
        {
            if (FailNext) { FailNext = false; throw new InvalidOperationException("RPC server unavailable"); }
            Reads.Add(ids.ToList());
            return ids.Select(i => Values.TryGetValue(i, out var v)
                ? new OpcDaItemValue(i, true, v, Quality.TryGetValue(i, out var q) ? q : (short)0xC0, DateTime.UtcNow, 0, "OK")
                : new OpcDaItemValue(i, false, null, 0, DateTime.UtcNow, unchecked((int)0xC0040007), "unknown item ID")).ToList();
        }
        public IReadOnlyList<int> Write(IReadOnlyList<string> ids, IReadOnlyList<object> values)
        {
            for (int i = 0; i < ids.Count; i++) Writes.Add((ids[i], values[i]));
            return ids.Select(_ => 0).ToList();
        }
        public void Dispose() => Disposed = true;
    }

    sealed class FakeConnector : IOpcDaConnector
    {
        public string? Platform;
        public bool Registered = true;
        public Func<IOpcDaSession>? Make;
        public int Connects;
        public string? PlatformRefusal => Platform;
        public bool IsRegistered(string progId) => Registered;
        public IOpcDaSession Connect(string progId) { Connects++; return Make is null ? throw new OpcDaUnavailableException("no server") : Make(); }
    }

    static RsLinxConfig Cfg(params RsLinxTopic[] topics) => new() { InstalledVersion = "4.50.00 CPR 9 SR 15", InstallationVersionText = "Fake", Topics = topics };

    public static void Run(Action<string, bool, string?> C3, Action<string> Info, string? root)
    {
        void C(string l, bool c, string? d = "") => C3(l, c, d);
        var oldOverride = PlcContactGuard.Override;
        try
        {
            PlcContactGuard.Override = ["192.0.2.70", "192.0.2.71"];
            var cfg = Cfg(
                new RsLinxTopic("T_BENCH", "HOST!AB_ETHIP-2\\192.0.2.251", "AB_ETHIP-2", "192.0.2.251", "6"),
                new RsLinxTopic("T_OFFLINE", "HOST!", "", null, "8"),
                new RsLinxTopic("T_BLOCKED", "HOST!AB_ETHIP-2\\192.0.2.70", "AB_ETHIP-2", "192.0.2.70", "6"),
                // T_OTHER: fake topic on a TEST-NET-1 documentation address (RFC 5737), only to prove a non-allowlisted PLC is refused. Nothing connects.
                new RsLinxTopic("T_OTHER", "HOST!AB_ETHIP-3\\192.0.2.10", "AB_ETHIP-3", "192.0.2.10", "6"),
                new RsLinxTopic("T_LOOP", "HOST!AB_ETHIP-9\\127.0.0.1", "AB_ETHIP-9", "127.0.0.1", "6"));
            var win = new FakeConnector();

            // ---- path choice ----
            C("RSLinx: an unset, blank or unknown comms value means our own path (old files keep working)",
                CommsPath.Normalize(null) == CommsPath.Native && CommsPath.Normalize("") == CommsPath.Native && CommsPath.Normalize("x") == CommsPath.Native && !CommsPath.IsRsLinx(null));
            C("RSLinx: the two labels are \"Studio 500 OPC Server (ours)\" and \"RSLinx Classic (OPC DA)\" and map back to the stored value",
                CommsPath.StudioLabel == "Studio 500 OPC Server (ours)" && CommsPath.RsLinxLabel == "RSLinx Classic (OPC DA)"
                && CommsPath.FromLabel(CommsPath.RsLinxLabel) == CommsPath.RsLinxOpcDa && CommsPath.FromLabel(CommsPath.StudioLabel) == CommsPath.Native);
            var oldFile = JsonSerializer.Deserialize<PlcConnectionFile>("{\"version\":1,\"drivers\":[{\"id\":\"d\",\"name\":\"AB_ETHIP-1\",\"stations\":[{\"id\":\"s\",\"name\":\"n\",\"ip\":\"127.0.0.1\",\"port\":44838}]}]}", ConfigStore.JsonOptions);
            var oldSt = oldFile!.Drivers[0].Stations[0];
            C("RSLinx: a station from an older plc-connections.json (no comms fields) is on our own path", !oldSt.IsRsLinx && CommsRoute.Of(oldSt) == CommsRoute.Native);
            var rs = new PlcStation { Id = "x", Name = "bench via RSLinx", Ip = "192.0.2.251", Comms = CommsPath.RsLinxOpcDa, RsLinxTopic = "T_BENCH" };
            var rt = JsonSerializer.Deserialize<PlcStation>(JsonSerializer.Serialize(rs, ConfigStore.JsonOptions), ConfigStore.JsonOptions)!;
            C("RSLinx: comms path and topic survive a save and load, and Duplicate keeps them", rt.IsRsLinx && rt.RsLinxTopic == "T_BENCH" && PlcConnectionStore.Duplicate(rs) is { IsRsLinx: true, RsLinxTopic: "T_BENCH" });
            C("RSLinx: the station list text says read-only for an RSLinx station", PlcConnectionStore.WritePolicyText(rs).Contains("Read-only in this build"), PlcConnectionStore.WritePolicyText(rs));

            // ---- server machine config ----
            var good = new MachineConfig { Name = "M1", Comms = "rslinx-opcda", RsLinxTopic = "T_BENCH" };
            var noTopic = new MachineConfig { Name = "M2", Comms = "rslinx-opcda" };
            var badComms = new MachineConfig { Name = "M3", PlcIp = "127.0.0.1", Comms = "dde" };
            var nativeNoIp = new MachineConfig { Name = "M4" };
            ProjectConfig Mk(params MachineConfig[] ms) => new() { ProjectName = "P", Machines = ms.ToList() };
            C("RSLinx: server config accepts an RSLinx machine with a topic and no plcIp",
                !ConfigStore.Validate(Mk(good)).Any(e => e.Contains("M1", StringComparison.Ordinal)), string.Join(" | ", ConfigStore.Validate(Mk(good))));
            C("RSLinx: server config refuses an RSLinx machine with no topic, an unknown comms value, and a native-comms machine with no plcIp",
                ConfigStore.Validate(Mk(noTopic)).Any(e => e.Contains("rsLinxTopic")) && ConfigStore.Validate(Mk(badComms)).Any(e => e.Contains("comms 'dde'"))
                && ConfigStore.Validate(Mk(nativeNoIp)).Any(e => e.Contains("plcIp is required")));

            // ---- topic parsing (strings are the real RSLinx HarmonyPath forms read from an RSLinx install) ----
            C("RSLinx: topic IP comes from the HarmonyPath tail (PC-2!AB_ETHIP-2\\192.0.2.251) and is null for a path with no device",
                RsLinxConfig.IpOfHarmonyPath("PC-2!AB_ETHIP-2\\192.0.2.251") == "192.0.2.251" && RsLinxConfig.IpOfHarmonyPath("DESKTOP-EXAMPLE!") is null
                && RsLinxConfig.IpOfHarmonyPath("") is null && RsLinxConfig.IpOfHarmonyPath("H!AB_ETH-1\\10.1.100.128") == "10.1.100.128" && RsLinxConfig.IpOfHarmonyPath("H!AB_ETH-1\\notip") is null);
            C("RSLinx: topic driver comes from the HarmonyPath (AB_ETHIP-2) and is null with no device",
                RsLinxConfig.DriverOfHarmonyPath("PC-2!AB_ETHIP-2\\192.0.2.251") == "AB_ETHIP-2" && RsLinxConfig.DriverOfHarmonyPath("DESKTOP-EXAMPLE!") is null);

            // ---- availability and preflight: plain reasons, no throw ----
            var linux = new FakeConnector { Platform = "OPC DA needs Windows (COM). This computer is not Windows." };
            C("RSLinx: not Windows gives a plain reason and no server is touched", RsLinxOpcReader.PreflightRefusal(linux, cfg, "T_BENCH") is string p1 && p1.Contains("needs Windows") && linux.Connects == 0);
            C("RSLinx: no topic set, unknown topic, and a topic with no Ethernet IP are each refused with a plain reason",
                RsLinxOpcReader.PreflightRefusal(win, cfg, "") is string a && a.Contains("No RSLinx topic")
                && RsLinxOpcReader.PreflightRefusal(win, cfg, "NOPE") is string b && b.Contains("no topic named 'NOPE'") && b.Contains("never") == false
                && RsLinxOpcReader.PreflightRefusal(win, cfg, "T_OFFLINE") is string c && c.Contains("Exclude List cannot be checked"));
            C("RSLinx: a topic whose PLC IP is on the Exclude List (.70 here) is refused and the server is not contacted",
                RsLinxOpcReader.PreflightRefusal(win, cfg, "T_BLOCKED") is string d && d.Contains("Exclude List") && win.Connects == 0);
            C("RSLinx: a good topic passes preflight (name match ignores case)", RsLinxOpcReader.PreflightRefusal(win, cfg, "t_bench") is null);
            var notReg = new FakeConnector { Registered = false };
            var s1 = RsLinxAvailability.CheckStatic(notReg, cfg);
            C("RSLinx: server ProgID not registered gives a plain reason that names Lite", !s1.Ok && s1.Text.Contains("not registered") && s1.Text.Contains("Lite"), s1.Text);
            var lite = new FakeConnector { Make = () => throw new OpcDaUnavailableException("Could not start OPC server 'RSLinx OPC Server': server refused to start: not licensed (CLASS_E_NOTLICENSED)") };
            var s2 = RsLinxAvailability.CheckLive(lite, cfg);
            C("RSLinx: a server that refuses to start (not licensed, as on a Lite install) gives a plain reason, not an exception", !s2.Ok && s2.Text.Contains("not licensed") && s2.Text.Contains("Lite"), s2.Text);
            var ok1 = RsLinxAvailability.CheckLive(new FakeConnector { Make = () => new FakeSession() }, cfg);
            C("RSLinx: a running server reports Ok with its status text", ok1.Ok && ok1.Text.Contains("RUNNING"), ok1.Text);
            var s3 = RsLinxAvailability.CheckStatic(win, new RsLinxConfig { Unavailable = "RSLinx Classic is not installed on this computer (no RSLinx key in the registry)." });
            C("RSLinx: RSLinx not installed gives a plain reason", !s3.Ok && s3.Text.Contains("not installed"));

            // ---- item syntax and word mapping ----
            var fs = new FakeSession();
            fs.Values["[T_BENCH]N7:0,L3"] = new short[] { 1, -2, 3 };
            fs.Values["[T_BENCH]B3:0"] = (short)0x00F0;
            fs.Values["[T_BENCH]I:0.1"] = (short)5;
            fs.Values["[T_BENCH]T4:0.EN"] = true; fs.Values["[T_BENCH]T4:0.TT"] = false; fs.Values["[T_BENCH]T4:0.DN"] = true;
            fs.Values["[T_BENCH]T4:0.PRE"] = (short)100; fs.Values["[T_BENCH]T4:0.ACC"] = (short)42;
            fs.Values["[T_BENCH]C5:1.CU"] = false; fs.Values["[T_BENCH]C5:1.CD"] = false; fs.Values["[T_BENCH]C5:1.DN"] = true; fs.Values["[T_BENCH]C5:1.OV"] = false; fs.Values["[T_BENCH]C5:1.UN"] = true;
            fs.Values["[T_BENCH]C5:1.PRE"] = (short)7; fs.Values["[T_BENCH]C5:1.ACC"] = (short)9;
            fs.Values["[T_BENCH]F8:0"] = 1.5f;
            fs.Values["[T_BENCH]L9:0"] = 0x00020001;
            var conn = new FakeConnector { Make = () => fs };
            using var rd = new RsLinxOpcReader("T_BENCH", conn, cfg);
            var res = rd.ReadBatchAsync([new("N7:0", 3, false), new("B3:0", 1, false), new("I:0.1", 1, false), new("T4:0", 3, true), new("C5:1", 3, true), new("F8:0", 2, true), new("L9:0", 2, true), new("ST9:0", 42, true)], CancellationToken.None).GetAwaiter().GetResult();
            C("RSLinx: word reads use RSLinx topic syntax [Topic]N7:0,L3 (array length), [Topic]B3:0 and [Topic]I:0.1, in one OPC Read",
                fs.Reads.Count == 1 && fs.Reads[0].Contains("[T_BENCH]N7:0,L3") && fs.Reads[0].Contains("[T_BENCH]B3:0") && fs.Reads[0].Contains("[T_BENCH]I:0.1"), string.Join(",", fs.Reads.FirstOrDefault() ?? []));
            C("RSLinx: N7:0 x3 gives the three words, B3:0 gives the word, I:0.1 gives the word",
                res[0].Ok && res[0].Words!.SequenceEqual(new short[] { 1, -2, 3 }) && res[1].Words![0] == 0x00F0 && res[2].Words![0] == 5);
            C("RSLinx: a timer record is read as [Topic]T4:0.EN/.TT/.DN/.PRE/.ACC and the control word is rebuilt (EN bit 15, DN bit 13)",
                res[3].Ok && res[3].Words!.SequenceEqual(new short[] { unchecked((short)0xA000), 100, 42 }) && fs.Reads[0].Contains("[T_BENCH]T4:0.PRE"), res[3].Status + " " + string.Join(",", res[3].Words ?? []));
            C("RSLinx: a counter record is rebuilt the same way (DN bit 13, UN bit 11)", res[4].Ok && res[4].Words!.SequenceEqual(new short[] { 0x2800, 7, 9 }), string.Join(",", res[4].Words ?? []));
            C("RSLinx: a float record gives the two IEEE words (1.5 = 0x3FC00000) and a long gives low then high word",
                res[5].Ok && res[5].Words!.SequenceEqual(new short[] { 0, 0x3FC0 }) && res[6].Ok && res[6].Words!.SequenceEqual(new short[] { 1, 2 }));
            C("RSLinx: an ST (string) record is refused with \"not verified\" and no item is sent for it", !res[7].Ok && res[7].Status.Contains("not verified") && !fs.Reads[0].Any(i => i.Contains("ST9")));
            fs.Quality["[T_BENCH]B3:0"] = 0x00; fs.Values["[T_BENCH]N7:0,L3"] = new short[] { 1, 2 };
            var res2 = rd.ReadBatchAsync([new("B3:0", 1, false), new("N7:0", 3, false), new("N99:0", 1, false)], CancellationToken.None).GetAwaiter().GetResult();
            C("RSLinx: bad OPC quality is a failure, a wrong word count is a failure, and an item the server does not know reports its HRESULT text",
                !res2[0].Ok && res2[0].Status.Contains("quality") && !res2[1].Ok && res2[1].Status.Contains("got 2") && !res2[2].Ok && res2[2].Status.Contains("unknown item ID"), res2[0].Status + " | " + res2[1].Status + " | " + res2[2].Status);

            // ---- tag reads (server tag map and compare) ----
            fs.Values["[T_BENCH]B3:0/1"] = true; fs.Values["[T_BENCH]N7:5"] = (short)-9; fs.Values["[T_BENCH]F8:3"] = 2.5f; fs.Values["[T_BENCH]N7:0,L2"] = new short[] { 4, 5 };
            TagReadResult R(string addr, TagDataType t, int count = 1) => rd.ReadAsync(new TagConfig { BrowseName = "x", Address = addr, DataType = t, Count = count }, CancellationToken.None).GetAwaiter().GetResult();
            C("RSLinx: ReadAsync returns bool, int16, float and int16[] values for the server's tag types",
                R("B3:0/1", TagDataType.BOOL).Value is true && R("N7:5", TagDataType.INT16).Value is short m9 && m9 == -9 && R("F8:3", TagDataType.FLOAT32).Value is float f25 && f25 == 2.5f
                && R("N7:0", TagDataType.INT16_ARRAY, 2).Value is short[] arr && arr.SequenceEqual(new short[] { 4, 5 }));
            var bad = R("N7:77", TagDataType.INT16);
            C("RSLinx: ReadAsync of an unknown item is Ok=false with a status, and a bad address is BadAddress", !bad.Ok && bad.Status.Contains("unknown item") && R("ZZ:", TagDataType.INT16).Status.StartsWith("BadAddress"));

            // ---- session failure and reconnect ----
            int connects0 = conn.Connects;
            fs.FailNext = true;
            var fail = rd.ReadBatchAsync([new("B3:0", 1, false)], CancellationToken.None).GetAwaiter().GetResult();
            fs.Quality["[T_BENCH]B3:0"] = 0xC0;
            var again = rd.ReadBatchAsync([new("B3:0", 1, false)], CancellationToken.None).GetAwaiter().GetResult();
            C("RSLinx: a session failure is reported as text (no throw), the session is dropped and the next read reconnects", !fail[0].Ok && fail[0].Status.Contains("RPC server unavailable") && again[0].Ok && conn.Connects == connects0 + 1 && fs.Disposed,
                fail[0].Status + " connects " + connects0 + "->" + conn.Connects);

            // ---- reads never touch a refused topic ----
            var fsBlocked = new FakeSession(); var connBlocked = new FakeConnector { Make = () => fsBlocked };
            using (var rb = new RsLinxOpcReader("T_BLOCKED", connBlocked, cfg))
            {
                var rr = rb.ReadBatchAsync([new("N7:0", 1, false)], CancellationToken.None).GetAwaiter().GetResult();
                var tr = rb.ReadAsync(new TagConfig { Address = "N7:0", DataType = TagDataType.INT16 }, CancellationToken.None).GetAwaiter().GetResult();
                C("RSLinx: reads on an Exclude List topic fail with \"Excluded\" and the OPC server is never connected", !rr[0].Ok && rr[0].Status.StartsWith("Excluded") && !tr.Ok && tr.Status.StartsWith("Excluded") && connBlocked.Connects == 0);
            }

            // ---- writes: policy first, nothing sent when refused ----
            var tagPre = new TagConfig { BrowseName = "pre", Address = "T4:0.PRE", DataType = TagDataType.INT16, Writable = true };
            var tagN = new TagConfig { BrowseName = "n", Address = "N7:0", DataType = TagDataType.INT16 };
            var tagO = new TagConfig { BrowseName = "o", Address = "O:0/0", DataType = TagDataType.BOOL };
            var fsw = new FakeSession(); var cw = new FakeConnector { Make = () => fsw };
            using var wr = new RsLinxOpcReader("T_OTHER", cw, cfg);
            var w1 = wr.WriteAsync(tagPre, (short)5, ["Engineer"], CancellationToken.None).GetAwaiter().GetResult();
            C("RSLinx: a write to a topic whose PLC is not an approved write target (a documentation address here) is refused by PlcWriteSwitch and sends nothing", !w1.Ok && w1.Status.Contains("Write refused") && fsw.Writes.Count == 0 && cw.Connects == 0, w1.Status);
            using var wl = new RsLinxOpcReader("T_LOOP", cw, cfg);
            var w2 = wl.WriteAsync(tagPre, (short)5, null, CancellationToken.None).GetAwaiter().GetResult();
            var w3 = wl.WriteAsync(tagN, (short)5, ["Engineer"], CancellationToken.None).GetAwaiter().GetResult();
            var w4 = wl.WriteAsync(tagO, true, ["Engineer"], CancellationToken.None).GetAwaiter().GetResult();
            C("RSLinx: on loopback a write is still refused with no login, for a file outside the writable set (N7) and for an output (O); nothing is sent",
                !w2.Ok && !w3.Ok && !w4.Ok && fsw.Writes.Count == 0, w2.Status + " | " + w3.Status + " | " + w4.Status);
            var w5 = wl.WriteAsync(tagPre, (short)5, ["Operator"], CancellationToken.None).GetAwaiter().GetResult();
            C("RSLinx: on loopback with an Operator login, T4:0.PRE (the writable set) goes out as item [T_LOOP]T4:0.PRE", w5.Ok && fsw.Writes.Count == 1 && fsw.Writes[0].Id == "[T_LOOP]T4:0.PRE" && fsw.Writes[0].Value is short sv && sv == 5, w5.Status);

            // ---- reader selection ----
            PlcReaders.ConnectorOverride = new FakeConnector { Make = () => new FakeSession() };
            RsLinxConfig.SetLoaderForTest(() => cfg);
            using (var r1 = PlcReaders.For(new MachineConfig { Name = "A", Comms = "rslinx-opcda", RsLinxTopic = "T_BENCH" }))
            using (var r2 = PlcReaders.For(new MachineConfig { Name = "B", PlcIp = "127.0.0.1" }))
                C("RSLinx: the server and compare pick RsLinxOpcReader for an RSLinx machine and MicroLogixReader otherwise", r1 is RsLinxOpcReader && r2 is MicroLogixReader);

            // ---- Go Online through the monitor ----
            var empty = new LadderProgram("empty", null, Array.Empty<ProgramFile>(), new Dictionary<string, DataFile>());
            var fsm = new FakeSession();
            fsm.Values["[T_BENCH]S2:0,L" + StatusFile.WordCount] = Enumerable.Range(0, StatusFile.WordCount).Select(i => (short)i).ToArray();
            PlcReaders.ConnectorOverride = new FakeConnector { Make = () => fsm };
            var mon = new OnlineMonitor();
            string? err = mon.StartAsync("", 0, empty, 250, 2000, CommsRoute.RsLinx("T_BENCH")).GetAwaiter().GetResult();
            C("RSLinx: Go Online through RSLinx (fake server) is online, says RSLinx in the driver line, uses the topic's PLC IP, and reads no PLC identity itself",
                err is null && mon.IsOnline && mon.ViaRsLinx && mon.Live.PlcIp == "192.0.2.251" && mon.Live.DriverText.Contains("RSLinx Classic OPC DA [T_BENCH]") && mon.Identity?.IsEmulator == false, err ?? mon.Live.DriverText);
            mon.Stop();
            string? e2 = mon.StartAsync("", 0, empty, 250, 2000, CommsRoute.RsLinx("T_BLOCKED")).GetAwaiter().GetResult();
            string? e3 = mon.StartAsync("", 0, empty, 250, 2000, CommsRoute.RsLinx("NOPE")).GetAwaiter().GetResult();
            PlcReaders.ConnectorOverride = new FakeConnector { Make = () => throw new OpcDaUnavailableException("Could not start OPC server 'RSLinx OPC Server': server refused to start: not licensed (CLASS_E_NOTLICENSED)") };
            var mon2 = new OnlineMonitor();
            string? e4 = mon2.StartAsync("", 0, empty, 250, 2000, CommsRoute.RsLinx("T_BENCH")).GetAwaiter().GetResult();
            C("RSLinx: Go Online refuses an Exclude List topic, an unknown topic, and a server that is not licensed, each with a plain message, no exception, and stays offline",
                e2 is string x2 && x2.Contains("Exclude List") && e3 is string x3 && x3.Contains("no topic named") && e4 is string x4 && x4.Contains("not available") && x4.Contains("not licensed") && !mon.IsOnline && !mon2.IsOnline, e2 + " | " + e3 + " | " + e4);
            PlcReaders.ConnectorOverride = new FakeConnector { Platform = "OPC DA needs Windows (COM). This computer is not Windows." };
            string? e5 = new OnlineMonitor().StartAsync("", 0, empty, 250, 2000, CommsRoute.RsLinx("T_BENCH")).GetAwaiter().GetResult();
            C("RSLinx: Go Online through RSLinx on a non-Windows computer says why", e5 is string x5 && x5.Contains("needs Windows"), e5);

            // ---- Station Test Connection never contacts the PLC directly on this path ----
            PlcReaders.ConnectorOverride = new FakeConnector { Make = () => throw new OpcDaUnavailableException("Could not start OPC server: not licensed") };
            var st = PlcConnectionStore.TestConnection(rs);
            C("RSLinx: Test Connection of an RSLinx station asks RSLinx and returns a plain failure (no PCCC to the PLC)", !st.Ok && st.Text.Contains("not licensed"), st.Text);

            // ---- source checks on what the Desktop does with the path ----
            if (root is not null)
            {
                string D(string f) => File.ReadAllText(Path.Combine(root, "src", "Studio500.Desktop", f));
                C("RSLinx: every write refusal in EditorWrites, the rung-edit gate and the force read are closed while online through RSLinx",
                    D("EditorWrites.cs").Contains("RsLinxActive?.Invoke() == true") && D("MainWindow.OnlineEdits.cs").Contains("_monitor.ViaRsLinx ? OnlineMonitor.RsLinxWriteRefusal")
                    && D("MainWindow.Forces.cs").Contains("if (_monitor.ViaRsLinx)") && D("MainWindow.Trend.cs").Contains("!_monitor.ViaRsLinx"));
                C("RSLinx (Logic 1.19.0 base): online edit (Insert, Delete, Accept, Test, Assemble, Start Rung Edits), forces, downloads, upload, channel config read and Trend are all closed on the RSLinx path, with the selected RSLinx station counted when offline",
                    D("MainWindow.OnlineEdits.cs").Contains("if (_monitor.ViaRsLinx || CommsTargets.Route.IsRsLinx)") && D("MainWindow.OnlineEdits.cs").Contains("return OnlineMonitor.RsLinxWriteRefusal;")
                    && D("MainWindow.OnlineEdits.cs").Contains("bool EmulatorEdits => _monitor.IsOnline && !_monitor.ViaRsLinx")
                    && D("MainWindow.cs").Contains("_writes.RsLinxActive = () => RsLinxOnline || (!_monitor.IsOnline && CommsTargets.Route.IsRsLinx);")
                    && D("MainWindow.cs").Contains("if (RsLinxOnline || CommsTargets.Route.IsRsLinx) { await MessageBox(\"Upload\"")
                    && D("MainWindow.Shell.cs").Contains("if (_monitor.IsOnline && _monitor.ViaRsLinx)")
                    && D("MainWindow.Trend.cs").Contains("_monitor.IsOnline && !_monitor.ViaRsLinx")
                    && new[] { "Online edits", "writes", "forces", "mode changes", "downloads", "upload", "Trend" }.All(w => OnlineMonitor.RsLinxWriteRefusal.Contains(w)));
                C("RSLinx: the Go Online form and the station editor both offer the Comms path and the RSLinx topic, and the Server refuses writes for an RSLinx machine",
                    D("MainWindow.cs").Contains("new CommsPathPicker(") && D("StationEditDialog.cs").Contains("new CommsPathPicker(")
                    && File.ReadAllText(Path.Combine(root, "src", "Studio500.Server", "StudioNodeManager.cs")).Contains("does not write through RSLinx"));
                C("RSLinx: no new package was added for this path", !File.ReadAllText(Path.Combine(root, "src", "Studio500.Core", "Studio500.Core.csproj")).Contains("OpcNetApi", StringComparison.OrdinalIgnoreCase)
                    && !File.ReadAllText(Path.Combine(root, "src", "Studio500.Core", "Studio500.Core.csproj")).Contains("OpcDa", StringComparison.OrdinalIgnoreCase));
            }
            C("RSLinx: common OPC HRESULTs read in plain words (unknown item, not licensed, RPC unavailable)",
                OpcDaText.HResult(unchecked((int)0xC0040007)).Contains("unknown item") && OpcDaText.HResult(unchecked((int)0x80040112)).Contains("not licensed") && OpcDaText.HResult(unchecked((int)0x800706BA)).Contains("not running"));
        }
        finally
        {
            PlcContactGuard.Override = oldOverride;
            PlcReaders.ConnectorOverride = null;
            RsLinxConfig.SetLoaderForTest(null);
        }
    }
}
