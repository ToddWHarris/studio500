using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using System.Text.Json.Nodes;
using Studio500.View.Comms;

/// <summary>v0415: View 0.4.15 punch list to (approved to start ET).
/// no built-in blocked addresses (Sample-Station keeps B3:0/5, /11, /12, /15 in their own never-write list);
/// F (Float) selectable as writable, float value rule and the PCCC float write frame (a loopback fake PLC this test
/// starts itself on 127.0.0.1 in the fixed range 47911-47989, never the suite's emulator); the three-level tag tree and the Min role
/// choices; / the ENTER PIN and CONFIRM popup objects. No real PLC, no PLC logic.
/// Usage: Studio500.View.Tests v0415 [projectsFolder]   |   Studio500.View.Tests v0415-write-popups projectFolder (writes pin.json / confirm.json)</summary>
static class V0415Tests
{
    static string CopyTree(string src, string root)
    {
        var dst = Path.Combine(root, Path.GetFileName(src.TrimEnd('/')));
        foreach (var f in Directory.GetFiles(src, "*", SearchOption.AllDirectories))
        {
            var d = Path.Combine(dst, Path.GetRelativePath(src, f));
            Directory.CreateDirectory(Path.GetDirectoryName(d)!);
            File.Copy(f, d);
        }
        return dst;
    }

    /// <summary>Writes the standard objects into an empty popups/pin.json and popups/confirm.json (the shipped projects).</summary>
    public static void WritePopups(string folder)
    {
        foreach (var (id, objs) in new[] { (SecurityPopups.PinId, SecurityPopups.PinObjects()), (SecurityPopups.ConfirmId, SecurityPopups.ConfirmObjects()) })
        {
            var path = Path.Combine(folder, "popups", id + ".json");
            var node = JsonNode.Parse(File.ReadAllText(path))!.AsObject();
            if (node["objects"] is JsonArray a && a.Count > 0) { Console.WriteLine($"{path}: already has objects, left alone"); continue; }
            node["objects"] = objs;
            File.WriteAllText(path, node.ToJsonString(new JsonSerializerOptions { WriteIndented = true }) + "\n");
            Console.WriteLine("wrote " + path);
        }
    }

    public static void Run(Action<bool, string> Check, string projects)
    {
        var root = Path.Combine(Path.GetTempPath(), "studio500-view-v0415-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(root);
        try
        {
            Pl20(Check, projects, root);
            Pl21(Check, projects, root);
            Pl22(Check, projects);
            Pl2324(Check, projects, root);
        }
        finally { try { Directory.Delete(root, true); } catch { } }
    }

    // ------------------------------------------------------------------

    static WritePolicy pol0(StationProject sp) => new(sp);

    static void Pl20(Action<bool, string> Check, string projects, string root)
    {
        Check(HardWriteGuard.Check("B3:0/2") is null && HardWriteGuard.Check("N7:20") is null, "the app itself blocks no B or N address (no built-in list)");
        Check(HardWriteGuard.Check("I:0.0/1") is not null && HardWriteGuard.Check("O:0.0/0") is not null && HardWriteGuard.Check("S:1") is not null, "I, O and S files are still never written");
        var sp = StationProject.Open(Path.Combine(projects, "Sample-Station"));
        Check(sp.Station.NeverWrite.SequenceEqual(["B3:0/5", "B3:0/11", "B3:0/12", "B3:0/15"]), "Sample-Station: the project's own never-write list holds its four PLC-set status bits: " + string.Join(", ", sp.Station.NeverWrite));
        foreach (var a in sp.Station.NeverWrite) Check(pol0(sp).Check(a, 3) is string w0 && w0.Contains("never-write"), $"Sample-Station: {a} refused for an Engineer");
        var pol = new WritePolicy(sp);
        Check(pol.Check("B3:0/2", 3) is null, "Sample-Station: a writable B3 row may be written by an Engineer while the list is empty");

        // The user adds two addresses to the project's list and saves: both are refused, even when their rows are writable.
        var copy = CopyTree(Path.Combine(projects, "Sample-Station"), Path.Combine(root, "nw"));
        var stPath = Path.Combine(copy, "station.json");
        var ep = EditableProject.Load(copy);
        ep.Station.NeverWrite = HardWriteGuard.NormalizeNeverWrite(["B3:0/2", "N7:20"]);   // replaces the sample list
        ProjectWriter.Save(ep, copy, backupPrev: false);
        var saved = JsonNode.Parse(File.ReadAllText(stPath))!.AsObject();
        Check(saved["neverWrite"]!.AsArray().Select(x => (string?)x).SequenceEqual(["B3:0/2", "N7:20"]), "Save writes the project's list: " + saved["neverWrite"]!.ToJsonString());
        Check(!saved.ContainsKey("neverWriteMoved"), "no one-time move flag is written");
        var sp2 = StationProject.Open(copy);
        Check(sp2.LoadNotes.All(n => !n.Contains("never-write")), "opening adds nothing to the list (no load note about never-write)");
        var pol2 = new WritePolicy(sp2);
        foreach (var a in new[] { "B3:0/2", "N7:20" }) Check(pol2.Check(a, 3) is string w && w.Contains("never-write"), $"{a} refused for an Engineer: {pol2.Check(a, 3)}");
        var epV = EditableProject.Load(copy);
        Check(epV.Validate().Errors.All(e => !e.Contains("never-write")), "Validate has no never-write errors");

        // The user removes B3:0/2 and saves: it stays removed, and the row's Writable decides again.
        var ep3 = EditableProject.Load(copy);
        ep3.Station.NeverWrite = HardWriteGuard.NormalizeNeverWrite(ep3.Station.NeverWrite.Where(x => x != "B3:0/2"));
        ProjectWriter.Save(ep3, copy, backupPrev: false);
        var sp4 = StationProject.Open(copy);
        Check(!HardWriteGuard.IsNeverWrite(sp4.Station, "B3:0/2") && HardWriteGuard.IsNeverWrite(sp4.Station, "N7:20"), "reopened, B3:0/2 is not added back; N7:20 stays");
        Check(new WritePolicy(sp4).Check("B3:0/2", 3) is string nr && nr.Contains("not writable"), "off the list, B3:0/2 is still refused while its row is not Writable (Save turned it off): " + new WritePolicy(sp4).Check("B3:0/2", 3));
        sp4.Tags["B3:0/2"].Writable = true;
        Check(new WritePolicy(sp4).Check("B3:0/2", 3) is null, "once removed from the list AND marked Writable, B3:0/2 may be written (nothing permanent)");

        var other = StationDefaults.For("DEMO", "DEMO");
        Check(other.NeverWrite.Count == 0, "a new project starts with an empty list");
        Check(HardWriteGuard.NormalizeNeverWrite(["b3:0/5", "B3:0/5", "junk", "N7:1"]).SequenceEqual(["B3:0/5", "N7:1"]), "the list is cleaned (canonical, no duplicates, bad entries dropped)");

        // Saving a never-write address marked writable turns Writable off (the list wins).
        var ep5 = EditableProject.Load(copy);
        ep5.Tags.First(t => t.Address == "N7:20").Writable = true;
        ProjectWriter.Save(ep5, copy, backupPrev: false);
        var tagsJson = JsonNode.Parse(File.ReadAllText(Path.Combine(copy, "tags.json")))!.AsArray();
        Check(tagsJson.OfType<JsonObject>().First(t => (string?)t["address"] == "N7:20")["writable"]!.GetValue<bool>() == false, "Save keeps a never-write address read only in tags.json");
    }

    // ------------------------------------------------------------------

    static void Pl21(Action<bool, string> Check, string projects, string root)
    {
        Check(HardWriteGuard.AllowedWritableFiles(["B", "N", "F"]).SequenceEqual(["B", "N", "F"]), "F can be stored as a writable file type");
        Check(HardWriteGuard.AllowedWritableFiles(["B", "N", "I", "O", "S"]).SequenceEqual(["B", "N"]), "I, O and S are still dropped from the writable files list");
        Check(StationDefaults.For("X", "X").WritableFiles.SequenceEqual(["B", "N"]), "F is off by default (new project B, N)");
        foreach (var name in new[] { "Sample-Station" })
            Check(StationProject.Open(Path.Combine(projects, name)).Station.WritableFiles.SequenceEqual(["B", "N"]), $"{name}: writable files unchanged (B, N; F not checked)");

        var copy = CopyTree(Path.Combine(projects, "Sample-Station"), Path.Combine(root, "f8"));
        var tags = JsonNode.Parse(File.ReadAllText(Path.Combine(copy, "tags.json")))!.AsArray();
        tags.Add(new JsonObject { ["address"] = "F8:3", ["name"] = "SPEED_SP", ["type"] = "FLOAT32", ["writable"] = true, ["minRole"] = 2, ["source"] = "v0415 test" });
        tags.Add(new JsonObject { ["address"] = "F8:4", ["name"] = "RO_FLOAT", ["type"] = "FLOAT32", ["writable"] = false, ["minRole"] = 0, ["source"] = "v0415 test" });
        File.WriteAllText(Path.Combine(copy, "tags.json"), tags.ToJsonString());
        var sp = StationProject.Open(copy);
        Check(new WritePolicy(sp).Check("F8:3", 3) is string off && off.Contains("file type F"), "F unchecked: F8:3 refused (" + new WritePolicy(sp).Check("F8:3", 3) + ")");
        sp.Station.WritableFiles = HardWriteGuard.AllowedWritableFiles(["B", "N", "F"]);
        var pol = new WritePolicy(sp);
        Check(pol.Check("F8:3", 2) is null, "F checked, F8:3 Writable Min role 2: Maintenance may write");
        Check(pol.Check("F8:3", 1) is string r1 && r1.Contains("role 2"), "Operator (1) refused by the Min role: " + pol.Check("F8:3", 1));
        Check(pol.Check("F8:4", 3) is string ro && ro.Contains("not writable"), "F8:4 not Writable stays refused: " + pol.Check("F8:4", 3));
        Check(pol.Check("F8:9", 3) is string nt && nt.Contains("tags.json"), "an F address not in tags.json is refused");
        Check(pol.Check("I:0.0/1", 3) is not null && pol.Check("S:1", 3) is not null, "I and S still refused with F checked");

        Check(HardWriteGuard.CheckValue("F8:3", 12.5) is null && HardWriteGuard.CheckValue("F8:3", -0.25) is null && HardWriteGuard.CheckValue("F8:3", 3.4e38) is null && HardWriteGuard.CheckValue("F8:3", 7) is null,
            "finite floats inside +/-3.4028E+38 pass the value rule");
        Check(HardWriteGuard.CheckValue("F8:3", double.NaN) is string nan && nan.Contains("NaN"), "NaN refused (1766-RM001J p.136 exception value)");
        Check(HardWriteGuard.CheckValue("F8:3", double.PositiveInfinity) is not null && HardWriteGuard.CheckValue("F8:3", 1e39) is string big && big.Contains("range"), "infinity and 1E+39 refused");
        Check(HardWriteGuard.CheckValue("F8:3", "abc") is not null && HardWriteGuard.CheckValue("F8:3", null) is not null && HardWriteGuard.CheckValue("F8:3", "1.75") is null, "text refused, a typed number accepted");

        // Wire level: PCCC typed write 0xAA of one F element (file 8, type 0x8A, 4 bytes IEEE-754 little-endian) to a fake
        // loopback PLC this test owns. Read back 0xA2.
        using var fake = new FakePlc();
        Check(fake.Port is not (17631 or 44819 or 17632 or 44818 or 44838), $"fake PLC on 127.0.0.1:{fake.Port} (fixed test range 47911-47989, not a reserved port)");
        using (var c = new PcccClient(new PlcEndpoint("fake", "127.0.0.1", fake.Port, 1500)))
        {
            c.Write(SlcAddress.Parse("F8:3"), 12.5f);
            var w = fake.LastWrite;
            Check(w is not null && w.Value.Fnc == 0xAA && w.Value.File == 8 && w.Value.Type == 0x8A && w.Value.Elem == 3 && w.Value.Sub == 0 && w.Value.Size == 4,
                $"F8:3 write frame FNC 0xAA file 8 type 0x8A element 3 sub 0 size 4 ({w?.Fnc:X2} {w?.File} {w?.Type:X2} {w?.Elem} {w?.Sub} {w?.Size})");
            Check(w is not null && Convert.ToHexString(w.Value.Data) == "00004841", "12.5 sent as IEEE-754 single little-endian 00 00 48 41 (got " + (w is null ? "-" : Convert.ToHexString(w.Value.Data)) + ")");
            Check(c.Read(SlcAddress.Parse("F8:3")) is float f && f == 12.5f, "read back F8:3 = 12.5 (0xA2)");
            c.Write(SlcAddress.Parse("F8:3"), -1.0e-3);
            Check(c.Read(SlcAddress.Parse("F8:3")) is float g && Math.Abs(g - -0.001f) < 1e-9, "a double -0.001 is written as a 32-bit float");
        }
    }

    /// <summary>Minimal EtherNet/IP + PCCC responder for 0xA2 / 0xAA on 127.0.0.1 (47911-47989). Test only.</summary>
    sealed class FakePlc : IDisposable
    {
        readonly TcpListener _l;
        /// <summary>Fixed test range on 127.0.0.1 (never an OS-picked port: those can land on 44819, which is reserved).</summary>
        static readonly int[] Reserved = [17631, 17632, 44818, 44819, 44838];
        readonly Dictionary<(int, int, int), byte> _mem = [];
        public (byte Fnc, int File, byte Type, int Elem, int Sub, int Size, byte[] Data)? LastWrite;
        public int Port { get; }
        readonly CancellationTokenSource _cts = new();
        public FakePlc()
        {
            TcpListener? l = null;
            for (int p = 47911; p < 47990 && l is null; p++)
            {
                if (Reserved.Contains(p)) continue;
                try { var t = new TcpListener(IPAddress.Loopback, p); t.Start(); l = t; } catch (SocketException) { }
            }
            _l = l ?? throw new InvalidOperationException("no free test port in 127.0.0.1:47911-47989");
            Port = ((IPEndPoint)_l.LocalEndpoint).Port;
            _ = Task.Run(Loop);
        }
        async Task Loop()
        {
            try
            {
                while (!_cts.IsCancellationRequested)
                {
                    using var cl = await _l.AcceptTcpClientAsync(_cts.Token);
                    var s = cl.GetStream();
                    while (true)
                    {
                        var h = new byte[24];
                        if (!ReadAll(s, h)) break;
                        ushort cmd = BinaryPrimitives.ReadUInt16LittleEndian(h);
                        ushort len = BinaryPrimitives.ReadUInt16LittleEndian(h.AsSpan(2));
                        var body = new byte[len];
                        if (len > 0 && !ReadAll(s, body)) break;
                        if (cmd == 0x66) break;
                        byte[] reply;
                        if (cmd == 0x65) { reply = Hdr(0x65, 1, body); }
                        else
                        {
                            var cip = body.AsSpan(16).ToArray();
                            var req = cip.AsSpan(6, cip[6]).ToArray();
                            int p = 6 + cip[6];
                            ushort tns = BinaryPrimitives.ReadUInt16LittleEndian(cip.AsSpan(p + 2));
                            byte fnc = cip[p + 4];
                            int q = p + 5;
                            int size = cip[q++]; int file = cip[q++]; byte type = cip[q++]; int elem = cip[q++]; int sub = cip[q++];
                            var data = new List<byte>();
                            if (fnc == 0xAA)
                            {
                                var d = cip.AsSpan(q, size).ToArray();
                                LastWrite = (fnc, file, type, elem, sub, size, d);
                                for (int i = 0; i < size; i++) _mem[(file, elem, i)] = d[i];
                            }
                            else for (int i = 0; i < size; i++) data.Add(_mem.GetValueOrDefault((file, elem, i)));
                            var rc = new List<byte> { 0xCB, 0, 0, 0 };
                            rc.AddRange(req);
                            rc.AddRange([0x4F, 0, (byte)tns, (byte)(tns >> 8)]);
                            rc.AddRange(data);
                            var cpf = new List<byte> { 0, 0, 0, 0, 0, 0, 2, 0, 0, 0, 0, 0, 0xB2, 0, (byte)rc.Count, (byte)(rc.Count >> 8) };
                            cpf.AddRange(rc);
                            reply = Hdr(0x6F, 1, cpf.ToArray());
                        }
                        s.Write(reply);
                    }
                }
            }
            catch { }
        }
        static byte[] Hdr(ushort cmd, uint ses, byte[] body)
        {
            var b = new byte[24 + body.Length];
            BinaryPrimitives.WriteUInt16LittleEndian(b, cmd);
            BinaryPrimitives.WriteUInt16LittleEndian(b.AsSpan(2), (ushort)body.Length);
            BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(4), ses);
            body.CopyTo(b, 24);
            return b;
        }
        static bool ReadAll(NetworkStream s, byte[] b)
        {
            int got = 0;
            while (got < b.Length) { int r = s.Read(b, got, b.Length - got); if (r == 0) return false; got += r; }
            return true;
        }
        public void Dispose() { _cts.Cancel(); _l.Stop(); }
    }

    // ------------------------------------------------------------------

    static void Pl22(Action<bool, string> Check, string projects)
    {
        var sp = StationProject.Open(Path.Combine(projects, "Sample-Station"));
        var tree = TagTree.Build(sp.Tags.Values, sp.Station);
        var order = string.Join(" ", tree.Select(f => f.File));
        Check(order.StartsWith("O I S B3"), "Level 1 files in data-file order: " + order);
        Check(tree.Sum(f => f.TagCount) == sp.Tags.Count, $"every tags.json row is in the tree once ({tree.Sum(f => f.TagCount)} of {sp.Tags.Count})");
        var b3 = tree.First(f => f.File == "B3");
        var words = b3.Words.Select(w => w.Key).ToList();
        Check(words.SequenceEqual(words.OrderBy(w => int.Parse(w.Split(':')[1]))), "B3 words sorted by number: " + string.Join(" ", words.Take(8)));
        var w0 = b3.Words.First(w => w.Key == "B3:0");
        var bits = w0.Children.Select(c => c.Label).ToList();
        Check(bits.SequenceEqual(bits.OrderBy(b => int.Parse(b.TrimStart('/')))) && bits.IndexOf("/2") < bits.IndexOf("/10"), "B3:0 bits sorted by number (/2 before /10): " + string.Join(" ", bits));
        Check(w0.Children.Where(c => c.NeverWrite).Select(c => c.Key).OrderBy(x => x).SequenceEqual(["B3:0/11", "B3:0/12", "B3:0/15", "B3:0/5"]), "never-write flagged on B3:0/5, /11, /12, /15 only in B3:0");
        Check(tree.SelectMany(f => f.Words).SelectMany(w => w.Children.Append(w)).Count(n => n.NeverWrite) == 4, "exactly four never-write rows in Sample-Station");
        var t4 = tree.FirstOrDefault(f => f.File == "T4");
        Check(t4 is not null && t4.Words.All(w => w.Key.StartsWith("T4:")) && t4.Words.SelectMany(w => w.Children).All(c => c.Label.StartsWith('.') || c.Label.StartsWith('/')), "T4 words hold .PRE / .ACC / status bits as Level 3");
        var io = tree.First(f => f.File == "I");
        Check(io.Words.All(w => System.Text.RegularExpressions.Regex.IsMatch(w.Key, @"^I:\d+\.\d+$")), "inputs grouped by slot.word (I:0.0, I:0.1, ...)");
        Console.WriteLine(TagTree.Dump(tree, withBits: false).TrimEnd());

        var labels = WidgetSecurity.MinRoleChoices(sp.Station.Roles).Select(c => c.Label).ToList();
        Check(labels.SequenceEqual(["None / View (0)", "Operator (1)", "Maintenance (2)", "Engineer (3)"]), "Min role choices are role names: " + string.Join(", ", labels));
        Check(sp.Tags.Values.Select(t => t.MinRole).Distinct().All(m => WidgetSecurity.MinRoleChoices(sp.Station.Roles, m).Any(c => c.Level == m)), "every stored minRole in tags.json has a dropdown item (round trip)");
        Check(WidgetSecurity.MinRoleChoices(sp.Station.Roles, 7).Last() == (7, "Role 7 (7)"), "an out-of-range stored value (7) is kept as its own item");
        var counts = sp.Tags.Values.GroupBy(t => t.MinRole).OrderBy(g => g.Key).Select(g => $"{g.Key}:{g.Count()}");
        Console.WriteLine("Sample-Station tags.json minRole counts " + string.Join(" ", counts));
    }

    // ------------------------------------------------------------------ /

    static void Pl2324(Action<bool, string> Check, string projects, string root)
    {
        var pin = SecurityPopups.PinObjects().OfType<JsonObject>().ToList();
        Check(pin.Count == 15, "ENTER PIN has 15 objects (PIN field, prompt, 12 keys, CANCEL): " + pin.Count);
        Check(pin.All(o => VdObjects.Of(o) is not null && o["minRole"]?.GetValue<int>() == 0), "every object is a View Designer CommonControls element with Min role 0 (usable before log on)");
        var keyDigits = pin.SelectMany(o => VdObjects.ReadEvents(o).SelectMany(e => e.Commands)).Where(c => (string?)c["action"] == SecurityPopups.PinKeyAction).Select(c => (string?)c["key"]).OrderBy(x => x).ToList();
        Check(keyDigits.SequenceEqual(["0", "1", "2", "3", "4", "5", "6", "7", "8", "9"]), "ten PIN Key buttons 0 to 9");
        string Act(string id) => string.Join(",", VdObjects.ReadEvents(pin.First(o => (string?)o["id"] == id)).SelectMany(e => e.Commands).Select(c => (string?)c["action"]));
        Check(Act("PinOk") == SecurityPopups.PinEnterAction && Act("PinClear") == SecurityPopups.PinClearAction && Act("PinCancel") == "closePopup", "OK = PIN Enter (log on), CLR = PIN Clear, CANCEL = Popup Close");
        Check(pin.All(o => o["x"]!.GetValue<int>() >= 0 && o["x"]!.GetValue<int>() + o["w"]!.GetValue<int>() <= SecurityPopups.PinW && o["y"]!.GetValue<int>() + o["h"]!.GetValue<int>() <= SecurityPopups.PinH - 40),
            "every object fits 560 x 520 below the 40 px title bar");
        Check(pin.Where(o => (string?)o["type"] == "text").Select(o => (string?)o["text"]).SequenceEqual(["{PinMask}", "{PinMessage}"]), "the texts show {PinMask} (one * per digit) and {PinMessage}; no property shows the digits");
        Check(SecurityPopups.Mask("1234") == "****" && SecurityPopups.Fill("[{PinMask}] {Nope}", new Dictionary<string, string> { ["PinMask"] = "**" }) == "[**] {Nope}", "mask and fill (unknown names stay)");

        var conf = SecurityPopups.ConfirmObjects().OfType<JsonObject>().ToList();
        Check(conf.Count == 3 && (string?)conf[0]["text"] == "{Message}", "CONFIRM has the message ({Message} = caller's confirmText) and two buttons");
        Check(string.Join(",", conf.Skip(1).Select(o => (string?)o["text"] + "=" + string.Join("", VdObjects.ReadEvents(o).SelectMany(e => e.Commands).Select(c => (string?)c["action"])))) == "CANCEL=closePopup,YES=confirmYes",
            "CANCEL closes, YES runs Confirm Yes");
        Check(conf.All(o => o["y"]!.GetValue<int>() + o["h"]!.GetValue<int>() <= SecurityPopups.ConfirmH - 40), "fits 560 x 320 below the title bar");

        foreach (var name in new[] { "Sample-Station" })
        {
            var sp = StationProject.Open(Path.Combine(projects, name));
            var p = sp.Screens[SecurityPopups.PinId]; var c = sp.Screens[SecurityPopups.ConfirmId];
            Check(p.BackgroundColor == SecurityPopups.PanelColor && c.BackgroundColor == SecurityPopups.PanelColor, $"/24 {name}: both popups use the dark LOG ON panel colour {SecurityPopups.PanelColor}");
            Check(p.Width == 560 && p.Height == 520 && JsonNode.DeepEquals(new JsonArray(p.Objects.Select(o => o.DeepClone()).ToArray()), SecurityPopups.PinObjects()),
                $"{name}: popups/pin.json (560 x 520) holds the standard ENTER PIN objects");
            Check(c.Width == 560 && c.Height == 320 && JsonNode.DeepEquals(new JsonArray(c.Objects.Select(o => o.DeepClone()).ToArray()), SecurityPopups.ConfirmObjects()),
                $"{name}: popups/confirm.json (560 x 320) holds the standard CONFIRM objects");
            var errs = sp.Validate(out _);
            Check(!errs.Any(e => e.Contains("pin") || e.Contains("confirm")), $"/24 {name}: Validate has no popup errors ({errs.Count} errors total)");
            Check(!sp.Screens.Values.SelectMany(s => s.Objects).SelectMany(ScreenTags.WriteTargets).Any(t => t.Contains("B3:0/15") || t.Contains("B3:0/5")), $"/24 {name}: no object writes B3:0/15 or B3:0/5");
        }

        // Validate catches a broken popup.
        var bad = new ScreenDef { Id = "pin", Kind = "popup", Objects = [(JsonObject)SecurityPopups.PinObjects()[0]!.DeepClone()] };
        Check(SecurityPopups.Problems(bad).Any(e => e.Contains("PIN Enter")), "Validate flags a pin popup with no PIN Enter button");
        var stray = new ScreenDef { Id = "main", Objects = [(JsonObject)SecurityPopups.ConfirmObjects()[2]!.DeepClone()] };
        Check(SecurityPopups.Problems(stray).Any(e => e.Contains("Confirm Yes works only")), "Validate flags Confirm Yes outside the confirm popup");
        var badKey = (JsonObject)SecurityPopups.PinObjects()[2]!.DeepClone();
        VdObjects.WriteEvents(badKey, [new VdObjects.VdEvent("Touch Release", null, [new JsonObject { ["action"] = "pinKey", ["key"] = "x" }])]);
        Check(SecurityPopups.Problems(new ScreenDef { Id = "pin", Objects = [badKey] }).Any(e => e.Contains("digit")), "Validate flags a PIN Key with no digit");

        // An older project with empty popups: the runtime keeps the code-built popups; the Designer fills them on open.
        var copy = CopyTree(Path.Combine(projects, "Sample-Station"), Path.Combine(root, "pop"));
        foreach (var id in new[] { "pin", "confirm" })
        {
            var f = Path.Combine(copy, "popups", id + ".json");
            var n = JsonNode.Parse(File.ReadAllText(f))!.AsObject(); n["objects"] = new JsonArray(); File.WriteAllText(f, n.ToJsonString());
        }
        var rtProj = StationProject.Open(copy);
        Check(!SecurityPopups.HasObjects(rtProj.Screens["pin"]) && !SecurityPopups.HasObjects(rtProj.Screens["confirm"]), "/24: an empty pin.json / confirm.json stays empty at run time (code-built fallback)");
        var ep = EditableProject.Load(copy);
        var epPin = ep.Screens.First(s => s.Def.Id == "pin").Def;
        Check(epPin.Objects.Count == 15 && ep.Screens.First(s => s.Def.Id == "confirm").Def.Objects.Count == 3 && epPin.BackgroundColor == SecurityPopups.PanelColor && ep.Dirty && ep.LoadNotes.Count(n => n.Contains("had no objects")) == 2,
            "/24: the Designer fills empty pin / confirm popups with the standard objects, marks the project changed and says so");
        ProjectWriter.Save(ep, copy, backupPrev: false);
        Check(StationProject.Open(copy).Screens["pin"].Objects.Count == 15, "after Save the runtime draws pin.json from its objects");
    }
}
