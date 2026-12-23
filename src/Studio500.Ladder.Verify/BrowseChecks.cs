// Copyright (c) Bartlow Enterprises. All rights reserved.
// Device Browser browse drivers (EtherNet/IP Driver auto browse + Ethernet devices host list): pure checks, no network
// except one excluded-host probe that must return without any contact. No broadcast is ever sent here.
using System.Net;
using System.Text;
using Studio500.Core.Plc;
using Studio500.Core.Config;

namespace Studio500.Ladder.Verify;

public static class BrowseChecks
{
    public static void Run(Action<string, bool, string> check, Action<string> info, string? outDir)
    {
        void C(string l, bool c, string d = "") => check(l, c, d);
        string fx = FindFixtures();
        byte[] Hex(string n) => Convert.FromHexString(File.ReadAllText(Path.Combine(fx, n)).Trim());
        var prevAccess = PlcAccessSettings.PathOverride;
        var tmpAccess = Path.Combine(Path.GetTempPath(), "s5-verify-browse-block-" + Environment.ProcessId + ".json");
        File.WriteAllText(tmpAccess, """{"blockIps":["192.0.2.70","192.0.2.71"]}""");
        PlcAccessSettings.PathOverride = tmpAccess;
        try {

        // ---- driver types and names ----
        C("browse: two driver types, EtherNet/IP Driver and Ethernet devices", PlcDriver.Types.SequenceEqual(new[] { "EtherNet/IP Driver", "Ethernet devices" }));
        var f0 = PlcConnectionStore.Seed();
        C("browse: next default names AB_ETHIP-2 (AB_ETHIP-1 exists) and AB_ETH-1",
            NetworkBrowse.NextDriverName(f0, PlcDriver.EtherNetIp) == "AB_ETHIP-2" && NetworkBrowse.NextDriverName(f0, PlcDriver.EthernetDevices) == "AB_ETH-1");
        C("browse: driver name limit is 15 characters (LINX-GR002B-EN-P App. D)", PlcConnectionStore.ValidateDriverName("AB_ETHIP-123456") is null && PlcConnectionStore.ValidateDriverName("AB_ETHIP-1234567") is not null);

        // ---- exclude list ----
        C("browse: seed ships Exclude List 192.0.2.70, 192.0.2.71", f0.BrowseExclude!.SequenceEqual(new[] { "192.0.2.70", "192.0.2.71" }));
        string dir = Path.Combine(outDir ?? Path.GetTempPath(), "browse-checks");
        Directory.CreateDirectory(dir);
        string oldPath = Path.Combine(dir, "old-plc-connections.json");
        File.WriteAllText(oldPath, "{ \"version\": 1, \"selectedId\": \"x\", \"drivers\": [ { \"id\": \"d\", \"name\": \"AB_ETHIP-1\", \"type\": \"EtherNet/IP Driver\", \"stations\": [ { \"id\": \"x\", \"name\": \"x\", \"ip\": \"127.0.0.1\", \"port\": 44818 } ] } ] }");
        var old = PlcConnectionStore.LoadOrSeed(oldPath);
        C("browse: an older file without browseExclude loads with the shipped default", old.BrowseExclude!.SequenceEqual(NetworkBrowse.ShippedExclude));
        C("browse: an older EtherNet/IP Driver has no browse settings (browse off, no default interface)", old.Drivers[0].Browse is null);
        string edPath = Path.Combine(dir, "edited-plc-connections.json");
        old.BrowseExclude = new() { "10.9.8.7" };
        old.Drivers[0].Browse = new BrowseSettings { InterfaceAddress = "192.0.2.142", PrefixLength = 24, Port = 44818 };
        old.Drivers.Add(new PlcDriver { Id = "e", Name = "AB_ETH-1", Type = PlcDriver.EthernetDevices, Stations = [new PlcStation { Id = "h", Name = "Bench 1400", Ip = "192.0.2.251", Port = 44818, ProcessorType = "ML1400" }] });
        PlcConnectionStore.Save(old, edPath);
        var ed = PlcConnectionStore.LoadOrSeed(edPath);
        C("browse: an edited Exclude List is kept as edited (2:53 PM: editable)", ed.BrowseExclude!.SequenceEqual(new[] { "10.9.8.7" }));
        C("browse: browse settings and the Ethernet devices host list round-trip through plc-connections.json",
            ed.Drivers[0].Browse is { InterfaceAddress: "192.0.2.142", PrefixLength: 24, Port: 44818, LoopbackTest: false }
            && ed.Drivers[1] is { Type: "Ethernet devices", Name: "AB_ETH-1" } && ed.Drivers[1].Stations[0].Ip == "192.0.2.251");
        NetworkBrowse.RestoreShippedExclude(ed);
        C("browse: Restore Defaults puts .70 and .71 back and keeps the user's entry", ed.BrowseExclude!.SequenceEqual(new[] { "10.9.8.7", "192.0.2.70", "192.0.2.71" }));
        var exf = NetworkBrowse.ExcludeFilter(NetworkBrowse.ShippedExclude);
        C("browse: exclude match by address (192.0.2.70, .71 yes; .250, .251 no)", exf(IPAddress.Parse("192.0.2.70")) && exf(IPAddress.Parse("192.0.2.71")) && !exf(IPAddress.Parse("192.0.2.250")) && !exf(IPAddress.Parse("192.0.2.251")));
        C("browse: IPv4-mapped ::ffff:192.0.2.70 is also excluded", exf(IPAddress.Parse("::ffff:192.0.2.70").MapToIPv4()) && NetworkBrowse.IsExcluded(f0, "::ffff:192.0.2.70"));
        C("browse: a zero-padded 192.0.2.070 is read as decimal .70 (excluded, never octal)", NetworkBrowse.IsExcluded(f0, "192.0.2.070"));
        C("browse: exclude entry validation (IPv4 only, not 0.0.0.0)", NetworkBrowse.ValidateExcludeEntry("192.0.2.9") is null && NetworkBrowse.ValidateExcludeEntry("0.0.0.0") is not null && NetworkBrowse.ValidateExcludeEntry("plc7") is not null);

        // ---- auto browse plan (safety gate) ----
        var ifs = new List<LocalInterface> { new("lo", "127.0.0.1", 8, true), new("eth0", "192.0.2.142", 24, false), new("wide", "10.1.2.3", 8, false), new("p2p", "10.9.9.9", 31, false) };
        PlcDriver D(string? a, int? p = null, bool loop = false, int port = 44818) => new() { Name = "AB_ETHIP-1", Type = PlcDriver.EtherNetIp, Browse = a is null ? null : new BrowseSettings { InterfaceAddress = a, PrefixLength = p, LoopbackTest = loop, Port = port } };
        C("browse safety: no interface chosen means browse is off (no default to all interfaces)",
            NetworkBrowse.PlanAutoBrowse(D(null), ifs, out var w0) is null && w0 == NetworkBrowse.BrowseOffText
            && NetworkBrowse.PlanAutoBrowse(D(""), ifs, out _) is null);
        var p1 = NetworkBrowse.PlanAutoBrowse(D("192.0.2.142", 24), ifs, out var w1);
        C("browse safety: eth0 192.0.2.142/24 binds 192.0.2.142 and sends only to 192.0.2.255:44818",
            p1 is { Broadcast: true, LoopbackTest: false } && p1.BindAddress.ToString() == "192.0.2.142" && p1.Destination.ToString() == "192.0.2.255:44818" && p1.Subnet == "192.0.2.0/24", w1 ?? p1?.Destination.ToString() ?? "");
        C("browse safety: refuses 0.0.0.0 as the interface", NetworkBrowse.PlanAutoBrowse(D("0.0.0.0", 0), ifs, out _) is null);
        C("browse safety: refuses 255.255.255.255 as the interface", NetworkBrowse.PlanAutoBrowse(D("255.255.255.255", 32), ifs, out _) is null);
        C("browse safety: refuses an interface that is not on this computer", NetworkBrowse.PlanAutoBrowse(D("198.51.100.7", 24), ifs, out _) is null);
        C("browse safety: refuses a saved subnet that differs from the interface", NetworkBrowse.PlanAutoBrowse(D("192.0.2.142", 16), ifs, out _) is null);
        C("browse safety: refuses /8 (too wide) and /31 (no broadcast)", NetworkBrowse.PlanAutoBrowse(D("10.1.2.3", 8), ifs, out _) is null && NetworkBrowse.PlanAutoBrowse(D("10.9.9.9", 31), ifs, out _) is null);
        C("browse safety: the loopback interface without Loopback test mode is refused", NetworkBrowse.PlanAutoBrowse(D("127.0.0.1", 8), ifs, out _) is null);
        C("browse safety: Loopback test mode on a network interface is refused", NetworkBrowse.PlanAutoBrowse(D("192.0.2.142", 24, loop: true), ifs, out _) is null);
        var p2 = NetworkBrowse.PlanAutoBrowse(D("127.0.0.1", 8, loop: true, port: 44871), ifs, out _);
        C("browse safety: Loopback test mode is unicast 127.0.0.1:port with no broadcast", p2 is { Broadcast: false, LoopbackTest: true } && p2.Destination.ToString() == "127.0.0.1:44871");
        C("browse safety: an Ethernet devices driver never plans a broadcast", NetworkBrowse.PlanAutoBrowse(new PlcDriver { Type = PlcDriver.EthernetDevices, Browse = new BrowseSettings { InterfaceAddress = "192.0.2.142", PrefixLength = 24 } }, ifs, out _) is null);
        bool never255 = true;
        for (int pre = 16; pre <= 30; pre++) never255 &= !NetworkBrowse.DirectedBroadcast(IPAddress.Parse("192.0.2.142"), pre).Equals(IPAddress.Broadcast);
        C("browse safety: directed broadcast for /16 to /30 is never 255.255.255.255", never255);
        C("browse safety: code never binds IPAddress.Any for browse (source scan)", SourceOf("Studio500.Core/Plc/NetworkBrowse.cs") is var nb && nb.Contains("udp.Bind(new IPEndPoint(plan.BindAddress, 0))") && !nb.Contains("Bind(new IPEndPoint(IPAddress.Any"));

        // ---- List Identity bytes: real bench capture ----
        var req = Hex("listidentity-request.hex");
        C("browse: our List Identity request equals the RSLinx request bytes in capture 20261122-b2 (24 bytes, context 0)", req.SequenceEqual(NetworkBrowse.ListIdentityRequest(0)));
        C("browse: parse the bench ML1100 reply from the capture", NetworkBrowse.TryParseListIdentity(Hex("listidentity-192.0.2.250.hex"), out var b250, out var e250)
            && b250 is { Vendor: 1, DeviceType: 0x0C, ProductCode: 185, RevMajor: 2, RevMinor: 9, Status: 0x0004, Serial: 0x73029096, ProductName: "1763-L16BWA B/9.00", SocketPort: 44818, State: 0 } && b250.SocketAddress.EndsWith(".250", StringComparison.Ordinal), e250 ?? "");
        C("browse: parse the PC-3 reply from the capture (vendor 77, product 115, no catalog record, raw code shown)", NetworkBrowse.TryParseListIdentity(Hex("listidentity-192.0.2.64.hex"), out var b64, out _)
            && b64 is { Vendor: 77, ProductCode: 115 } && !string.IsNullOrWhiteSpace(b64.ProductName) && NetworkBrowse.ProductCodeText(77, 0x0C, 115) == "115");
        C("browse: product code 185 shows 1763-L16BWA (our bench record), anything else raw", NetworkBrowse.ProductCodeText(1, 0x0C, 185) == "185 (1763-L16BWA)" && NetworkBrowse.CatalogFor(1, 0x0E, 185) is null && NetworkBrowse.CatalogRecords.Count == 1);
        var bad = Hex("listidentity-192.0.2.250.hex"); bad[8] = 1;
        C("browse: a non-zero ENIP status is not a device", !NetworkBrowse.TryParseListIdentity(bad, out _, out _));
        C("browse: a truncated reply is refused", !NetworkBrowse.TryParseListIdentity(Hex("listidentity-192.0.2.250.hex").AsSpan(0, 50), out _, out _));
        C("browse: our own request (no items) is not a device", !NetworkBrowse.TryParseListIdentity(req, out _, out _));

        // ---- reply filter ----
        var r250 = Hex("listidentity-192.0.2.250.hex");
        var row = NetworkBrowse.AcceptReply("AB_ETHIP-1", new IPEndPoint(IPAddress.Parse("192.0.2.250"), 44818), r250, exf, out bool d1);
        C("browse: a reply from 192.0.2.250 becomes a row (Responding, status 0x0004)", row is { State: BrowseState.Responding, Address: "192.0.2.250" } && !d1 && row.StatusText == "0x0004");
        NetworkBrowse.AcceptReply("AB_ETHIP-1", new IPEndPoint(IPAddress.Parse("192.0.2.70"), 44818), r250, exf, out bool d2);
        var r71 = (byte[])r250.Clone(); IPAddress.Parse("192.0.2.71").GetAddressBytes().CopyTo(r71, 36);
        var row71 = NetworkBrowse.AcceptReply("AB_ETHIP-1", new IPEndPoint(IPAddress.Parse("192.0.2.99"), 44818), r71, exf, out bool d3);
        C("browse: replies from .70 (source) and naming .71 (identity item) are dropped, no row", d2 && d3 && row71 is null);

        // ---- manual probe of an excluded host returns at once (no contact) ----
        var t0 = DateTime.UtcNow;
        var rx = NetworkBrowse.ProbeHostAsync("AB_ETH-1", "192.0.2.70", 44818, exf, 5000).GetAwaiter().GetResult();
        C("browse: an excluded host is Excluded (not contacted) with no network wait", rx.State == BrowseState.Excluded && (DateTime.UtcNow - t0).TotalMilliseconds < 200 && rx.StatusText == "Excluded (not contacted)");
        C("browse: a host name (not an IP) is refused, not resolved", NetworkBrowse.ProbeHostAsync("AB_ETH-1", "plc7", 44818, exf, 200).GetAwaiter().GetResult() is { State: BrowseState.NotResponding, Detail: { } dd } && dd.Contains("host names are not resolved"));

        // ---- red X merge ----
        var seen = new BrowseRow("AB_ETH-1", "192.0.2.251", 44818, BrowseState.Responding, NetworkBrowse.SourceTcp, "1766-L32BXBA", 1, 0x0E, 99, "1.1", 0x0030, 1);
        var neverSeen = new BrowseRow("AB_ETH-1", "192.0.2.9", 44818, BrowseState.NotResponding, "", null, null, null, null, null, null, null);
        var m1 = NetworkBrowse.MergeCycle(new[] { seen, neverSeen }, new[] { neverSeen });
        C("browse: red X for a device seen before and missing now (kept, identity kept)", m1.Single(r => r.Address == "192.0.2.251") is { RedX: true, ProductName: "1766-L32BXBA" } x && x.StatusText == "Not responding (X)");
        C("browse: no red X for a host never recognized", !m1.Single(r => r.Address == "192.0.2.9").RedX);
        var m2 = NetworkBrowse.MergeCycle(m1, new[] { seen, neverSeen });
        C("browse: the red X clears when the device answers again", !m2.Single(r => r.Address == "192.0.2.251").RedX);

        // ---- UI wording in the code (Logic / Setup share these windows) ----
        string cdw = SourceOf("Studio500.Desktop/ConfigureDriversWindow.cs"), rsw = SourceOf("Studio500.Desktop/DeviceBrowserWindow.cs"), exw = SourceOf("Studio500.Desktop/ExcludeListWindow.cs");
        foreach (var label in new[] { "\"Configure Drivers\"", "\"Available Driver Types:\"", "\"Add New\"", "\"Configured Drivers:\"", "\"Configure...\"", "\"Delete\"", "\"Add New RSLinx Classic Driver\"", "Enter a name for the selected driver (15 characters at maximum).", "\"Exclude List...\"", "\"Station mapping (Host Name):\"", "\"Host Name\"", "\"Loopback test mode (emulator)\"", "\"Interface\"", "(none selected: browse is off)" })
            C("browse UI: Configure Drivers has " + label, cdw.Contains(label));
        foreach (var label in new[] { "\"Device Browser\"", "\"Autobrowse\"", "\"Refresh\"", "\"Remove\"", "\"Use as target\"", "\"Test Connection\"", "\"Configure Drivers...\"" })
            C("browse UI: Device Browser has " + label, rsw.Contains(label));
        C("browse UI: Autobrowse is off by default here", rsw.Contains("Content = \"Autobrowse\", IsChecked = false"));
        C("browse UI: Exclude List has Add, Remove, Restore Defaults", exw.Contains("\"Add\"") && exw.Contains("\"Remove\"") && exw.Contains("\"Restore Defaults\""));
        var dash = new[] { "Studio500.Core/Plc/NetworkBrowse.cs", "Studio500.Desktop/DeviceBrowserWindow.cs", "Studio500.Desktop/ConfigureDriversWindow.cs", "Studio500.Desktop/ExcludeListWindow.cs" }.Where(f => SourceOf(f).Contains('\u2014') || SourceOf(f).Contains('\u2013')).ToList();
        C("browse: no em or en dashes in the browse sources", dash.Count == 0, string.Join(", ", dash));
        string gdir = Path.Combine(outDir ?? Path.GetTempPath(), "guard-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(gdir);
        RunContactGuard(check, gdir);
        info("  Browse fixtures: " + fx);
        }
        finally { PlcAccessSettings.PathOverride = prevAccess; try { File.Delete(tmpAccess); } catch { } }
    }

    /// <summary>Exclude List before any contact with a saved station: Test Connection, Go Online reads, identity probe,
    /// Download / command sessions (EnipPcccClient), PLC probe, OPC writes, Use as target. No socket is opened.</summary>
    static void RunContactGuard(Action<string, bool, string> check, string dir)
    {
        void C(string l, bool c, string d = "") => check(l, c, d);
        var saved = PlcContactGuard.Override;
        try
        {
            PlcContactGuard.Override = NetworkBrowse.ShippedExclude;
            var sw = System.Diagnostics.Stopwatch.StartNew();
            Exception? e1 = null, e2 = null;
            try { EnipPcccClient.Connect("192.0.2.70", 44818).Dispose(); } catch (Exception ex) { e1 = ex; }
            try { EnipPcccClient.ListIdentity("192.0.2.71", 44818); } catch (Exception ex) { e2 = ex; }
            C("guard: EnipPcccClient.Connect (Download, mode, clear, forces, backup sessions) refuses 192.0.2.70 by name", e1 is ExcludedAddressException { Address: "192.0.2.70" } && e1.Message.StartsWith("192.0.2.70 is on the Exclude List", StringComparison.Ordinal), e1?.Message ?? "no exception");
            C("guard: EnipPcccClient.ListIdentity (Download identity check) refuses 192.0.2.71 by name", e2 is ExcludedAddressException { Address: "192.0.2.71" }, e2?.Message ?? "no exception");
            var tc = PlcConnectionStore.TestConnection(new PlcStation { Id = "x", Name = "Sample .70", Ip = "192.0.2.70", Port = 44818 });
            C("guard: Test Connection refuses an excluded station with the Exclude List message", !tc.Ok && tc.Text == PlcContactGuard.RefusalText("192.0.2.70"), tc.Text);
            var id = PlcIdentityProbe.ProbeAsync("192.0.2.71", 44818).GetAwaiter().GetResult();
            C("guard: identity probe (Go Online, Download prompts) is not attempted for 192.0.2.71", id.Kind == PlcTargetKind.Unknown && id.Source == "Exclude List (not contacted)" && id.Error == PlcContactGuard.RefusalText("192.0.2.71"));
            using (var rd = new MicroLogixReader("192.0.2.70", 44818, null, 2000))
            {
                var rr = rd.ReadAsync(new TagConfig { BrowseName = "n", Address = "N7:0", DataType = TagDataType.INT16 }, CancellationToken.None).GetAwaiter().GetResult();
                var rw = rd.ReadWordsAsync("N7:0", 1, CancellationToken.None).GetAwaiter().GetResult();
                var rc = rd.ReadRecordWordsAsync("T4:0", 3, CancellationToken.None).GetAwaiter().GetResult();
                C("guard: Go Online / OPC server reads (MicroLogixReader) refuse an excluded host before libplctag opens a tag",
                    !rr.Ok && rr.Status.StartsWith("Excluded: 192.0.2.70 is on the Exclude List", StringComparison.Ordinal) && !rw.Ok && rw.Status.StartsWith("Excluded:", StringComparison.Ordinal) && !rc.Ok && rc.Status.StartsWith("Excluded:", StringComparison.Ordinal), rr.Status);
            }
            using (var rd2 = new MicroLogixReader("192.0.2.71", 2222, null, 2000))
                C("guard: reader gateway with a port (192.0.2.71:2222) is still matched by host", rd2.Refused is not null);
            Exception? e3 = null;
            try { MicroLogixWriter.WriteInt16Async(new MachineConfig { Name = "m", PlcIp = "192.0.2.70" }, new TagConfig { BrowseName = "w", Address = "T4:0.PRE", DataType = TagDataType.INT16, Writable = true }, 1, CancellationToken.None).GetAwaiter().GetResult(); }
            catch (Exception ex) { e3 = ex; }
            C("guard: OPC write (MicroLogixWriter) to an excluded host is refused before a tag is created", e3 is ExcludedAddressException, e3?.GetType().Name + ": " + e3?.Message);
            var lines = new List<string>();
            bool pok = PlcProbe.RunAsync(new ProbeOptions { PlcIp = "192.0.2.70", Port = 44818 }, lines.Add, CancellationToken.None).GetAwaiter().GetResult();
            C("guard: PLC probe (Setup Test PLC) stops at [excluded] with no ping or TCP step", !pok && lines.Any(l => l.StartsWith("[excluded] 192.0.2.70 is on the Exclude List", StringComparison.Ordinal)) && !lines.Any(l => l.StartsWith("[ping]") || l.StartsWith("[tcp")));
            C("guard: all refusals above returned with no network wait", sw.ElapsedMilliseconds < 1500, sw.ElapsedMilliseconds + " ms");
            C("guard: a host that is not excluded is not refused (192.0.2.250, .251, 127.0.0.1)", PlcContactGuard.Refusal("192.0.2.250") is null && PlcContactGuard.Refusal("192.0.2.251") is null && PlcContactGuard.Refusal("127.0.0.1") is null);

            var f = PlcConnectionStore.Seed();
            var prevSel = f.SelectedId;
            f.Drivers[0].Stations.Add(new PlcStation { Id = "sample70", Name = "Sample .70", Ip = "192.0.2.70", Port = 44818 });
            Exception? e4 = null;
            try { PlcConnectionStore.Select(f, "sample70"); } catch (Exception ex) { e4 = ex; }
            C("guard: Use as target (PlcConnectionStore.Select) refuses an excluded station and keeps the old target", e4 is ExcludedAddressException { Address: "192.0.2.70" } && f.SelectedId == prevSel, e4?.Message ?? "");
            PlcConnectionStore.Select(f, PlcConnectionStore.SeedEmulatorId);
            C("guard: Use as target still works for a station not on the list", f.SelectedId == PlcConnectionStore.SeedEmulatorId);

            // The list comes from plc-connections.json (read only), and an edited list is honored.
            PlcContactGuard.Override = null;
            string p = Path.Combine(dir, "guard-plc-connections.json");
            var g = PlcConnectionStore.Seed(); g.BrowseExclude = new() { "10.20.30.40" };
            PlcConnectionStore.Save(g, p);
            PlcContactGuard.ConnectionsPath = p;
            C("guard: reads the Exclude List from the connections file (edited list: 10.20.30.40 refused, .70 allowed)", PlcContactGuard.IsExcluded("10.20.30.40") && !PlcContactGuard.IsExcluded("192.0.2.70"));
            string missing = Path.Combine(dir, "no-such-dir", "plc-connections.json");
            PlcContactGuard.ConnectionsPath = missing;
            C("guard: with no connections file the shipped default applies, and the file is not created", PlcContactGuard.IsExcluded("192.0.2.70") && PlcContactGuard.IsExcluded("192.0.2.71") && !File.Exists(missing));
        }
        finally { PlcContactGuard.Override = saved; PlcContactGuard.ConnectionsPath = null; }

        string ow = SourceOf("Studio500.Desktop/OnlineMonitor.cs"), cd = SourceOf("Studio500.Desktop/ConfigureDriversWindow.cs"), rw2 = SourceOf("Studio500.Desktop/DeviceBrowserWindow.cs"), sv = SourceOf("Studio500.Server/Program.cs"), ds = SourceOf("Studio500.Core/Plc/PlcDownloadSession.cs");
        C("guard: Go Online (OnlineMonitor.StartAsync) refuses before Stop or any read", ow.Contains("if (PlcContactGuard.Refusal(ip) is string refused) return \"Go Online refused: \" + refused;"));
        C("guard: Configure Drivers Test Connection and Use as target check the Exclude List", cd.Contains("\"Test Connection\", s.Name + \"\\n\\n\" + PlcContactGuard.RefusalText") && cd.Contains("\"Use as target\", s.Name + \"\\n\\n\" + PlcContactGuard.RefusalText"));
        C("guard: Device Browser Test Connection and Use as target check the Exclude List", rw2.Contains("PlcContactGuard.RefusalText(s.Ip.Trim())") && rw2.Contains("PlcContactGuard.RefusalText(r.Address)"));
        C("guard: server --target refuses an excluded station", sv.Contains("Refusing --target \" + station.Name"));
        C("guard: Download session contacts only through EnipPcccClient (guarded)", ds.Contains("EnipPcccClient.ListIdentity(_host, _port)") && ds.Contains("EnipPcccClient.Connect(_host, _port)") && !ds.Contains("new TcpClient"));
    }

    static string? _root;
    static string Root()
    {
        if (_root is not null) return _root;
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        for (int i = 0; i < 12 && d is not null; i++, d = d.Parent)
            if (File.Exists(Path.Combine(d.FullName, "Studio500.Desktop", "DeviceBrowserWindow.cs"))) return _root = d.FullName;
            else if (File.Exists(Path.Combine(d.FullName, "src", "Studio500.Desktop", "DeviceBrowserWindow.cs"))) return _root = Path.Combine(d.FullName, "src");
        return _root = VerifyPaths.Dev + "/src";
    }
    static string SourceOf(string rel) { var p = Path.Combine(Root(), rel); return File.Exists(p) ? File.ReadAllText(p, Encoding.UTF8) : ""; }
    static string FindFixtures()
    {
        var a = Path.Combine(AppContext.BaseDirectory, "fixtures", "browse");
        return Directory.Exists(a) ? a : Path.Combine(Root(), "Studio500.Ladder.Verify", "fixtures", "browse");
    }
}
