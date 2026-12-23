// Copyright (c) Bartlow Enterprises Ltd. All rights reserved.
// Punch list to (started ET). One section per item, added as each lands.
using System.Linq;
using System.Text.RegularExpressions;
using Studio500.Core.Plc;
using Studio500.Ladder;

namespace Studio500.Ladder.Verify;

static class PunchListChecks
{
    /// <summary>True when the file has `Version = "x.y.z"` at or above min (later builds keep earlier needles valid).</summary>
    public static bool VersionAtLeast(string src, string min)
    {
        var m = Regex.Match(src, "Version = \"([0-9.]+)\"");
        return m.Success && VersionNumberAtLeast(m.Groups[1].Value, min);
    }

    /// <summary>True when a dotted version string (from source or a loaded assembly) is at or above min.</summary>
    public static bool VersionNumberAtLeast(string? version, string min)
        => !string.IsNullOrWhiteSpace(version)
           && Version.TryParse(version, out var v)
           && Version.TryParse(min, out var w)
           && v >= w;

    public static void Run(Action<string, bool, string?> C3, Action<string> Info, string? repoRoot)
    {
        void C(string l, bool c, string? d = "") => C3(l, c, d);
        var root = repoRoot ?? "";
        string Src(string rel)
        {
            var p = Path.Combine(root, "src", rel);
            return File.Exists(p) ? File.ReadAllText(p) : "";
        }

        Info("Logic right-click crash ('Requested value 'Del' was not found')");
        C("Logic version is 1.8.1 or later", VersionAtLeast(Src("Studio500.Desktop/LogicRevision.cs"), "1.8.1"));
        C("RSLogix label text stays Del / Ins in the operand menu capture list",
            RsLogixMenus.OperandMenu("N7:0").Any(i => i.Name == "Delete" && i.Shortcut == "Del")
            && RsLogixMenus.OperandMenu("N7:0").Any(i => i.Name == "Insert" && i.Shortcut == "Ins"));
        C("GestureKeyText Del -> Delete", RsLogixMenus.GestureKeyText("Del") == "Delete");
        C("GestureKeyText Ins -> Insert", RsLogixMenus.GestureKeyText("Ins") == "Insert");
        C("GestureKeyText Ctrl+Del -> Ctrl+Delete", RsLogixMenus.GestureKeyText("Ctrl+Del") == "Ctrl+Delete");
        C("GestureKeyText leaves Ctrl+X alone", RsLogixMenus.GestureKeyText("Ctrl+X") == "Ctrl+X");
        C("every operand-menu shortcut maps to a known key name",
            RsLogixMenus.OperandMenu("B3:0/0").Where(i => i.Shortcut is not null)
                .All(i => RsLogixMenus.GestureKeyText(i.Shortcut!).Split('+').Last() is var k && (k.Length == 1 || k is "Delete" or "Insert")));
        var menu = Src("Studio500.Desktop/MainWindow.RungMenu.cs");
        C("no raw KeyGesture.Parse(sc) left in the operand menu", !menu.Contains("KeyGesture.Parse(sc)", StringComparison.Ordinal)
            && menu.Contains("InputGesture = SafeGesture(it.Shortcut)", StringComparison.Ordinal));
        C("a failed instruction menu falls back to the rung menu (never no menu)",
            menu.Contains("ShowOperandMenuCore(ins, addr, pt)", StringComparison.Ordinal) && menu.Contains("ShowRungMenu(false, pt)", StringComparison.Ordinal));
        C("Logic has the --check-rung-menu window check", Src("Studio500.Desktop/App.cs").Contains("--check-rung-menu", StringComparison.Ordinal));

        Info("Logic full-width ladder editor ");
        C("Logic version is 1.8.2 or later", VersionAtLeast(Src("Studio500.Desktop/LogicRevision.cs"), "1.8.2"));
        var slc = ResolveBenchRev0Slc();
        if (slc is not null)
        {
            var prog = SlcFormat.Load(slc);
            var lay = new LadderLayout(LadderLayout.ModelLookup(prog));
            var file = prog.Files.First(f => f.Rungs.Count > 0);
            double RailOf(RungDrawing d) => d.Width - (LadderLayout.W - LadderLayout.RR);
            bool std = file.Rungs.All(r => lay.Rung(r.Number, r.Elements, prog).Width == LadderLayout.W || lay.Rung(r.Number, r.Elements, prog).Width > LadderLayout.W);
            C("default layout is unchanged (standard 980 rung for print/export/WinForms)", std && lay.EndRung(file.Rungs.Count).Width == LadderLayout.W);
            const double Fit = 1600;
            var fitted = file.Rungs.Select(r => lay.Rung(r.Number, r.Elements, prog, Fit, Fit)).ToList();
            C("at a 1600 wide editor every rung's right rail is at 1580", fitted.All(d => Math.Abs(RailOf(d) - LadderLayout.FitRail(Fit)) < 0.01),
                string.Join(",", fitted.Select(d => RailOf(d).ToString("0"))));
            C("END rung stretches to the same rail", Math.Abs(RailOf(lay.EndRung(file.Rungs.Count, Fit)) - 1580) < 0.01);
            C("left rail stays at x 60 (rung numbers left of it, as RSLogix)", fitted.All(d => d.Prims.Count > 0) && LadderLayout.LR == 60);
            // Outputs right-justified against the stretched rail: the right-most hit box ends within 14 + 40 px of the rail.
            var withOut = fitted.Where(d => d.Hits.Any(h => !h.IsDescription && h.Element is Instruction)).ToList();
            C("outputs stay right-justified against the stretched right rail",
                withOut.Count > 0 && withOut.All(d => RailOf(d) - d.Hits.Where(h => !h.IsDescription).Max(h => h.X + h.W) < 60),
                withOut.Count + " rungs");
            C("a narrow editor never squeezes a rung below the standard 980", lay.Rung(file.Rungs[0].Number, file.Rungs[0].Elements, prog, 0, 600).Width >= LadderLayout.W);
        }
        else if (OperatingSystem.IsWindows()) Info("- SKIP: BENCH_R0_ML1100.SLC fixture not on this machine (looked for " + string.Join(" or ", BenchRev0Candidates()) + ")");
        else C("BENCH_R0_ML1100.SLC fixture found", false, string.Join(" or ", BenchRev0Candidates()));
        var lv = Src("Studio500.Desktop/LadderView.cs");
        C("ladder view anchors left and is never narrower than the editor",
            lv.Contains("HorizontalAlignment = HorizontalAlignment.Left;", StringComparison.Ordinal)
            && lv.Contains("Width = Math.Max(Math.Max(1, ViewportWidth), _totalWidth * _zoom + 4);", StringComparison.Ordinal));
        C("a rung too wide to wrap widens the whole ladder (one shared right rail)", lv.Contains("LayoutBlocks(f, _totalWidth)", StringComparison.Ordinal));
        C("editor background behind the ladder is the ladder canvas", Src("Studio500.Desktop/MainWindow.cs").Contains("_scroll.Background = StudioUi.CanvasBrush;", StringComparison.Ordinal));
        C("Logic has the --check-full-width window check", Src("Studio500.Desktop/App.cs").Contains("--check-full-width", StringComparison.Ordinal));

        Info("Logic forces online and Force Table cleanup ");
        C("Logic version is 1.9.0 or later", VersionAtLeast(Src("Studio500.Desktop/LogicRevision.cs"), "1.9.0"));
        static string Hx(byte[] b) => Convert.ToHexString(b);
        C("Force ON frame is still the captured layout (frame 813)", Hx(PlcForces.ForceFrame(0xB55B, 'I', 0, 0, '1')) == "0F005BB5AB0401A20000010001000100");
        C("Force OFF frame: mask bit, A 0, B 0 (captured 1 Dec 2026, frames.md frame 13299 / 28280)", Hx(PlcForces.ForceFrame(0x0004, 'I', 0, 1, '0')) == "0F000400AB0401A20000020000000000");
        C("Remove Force frame: mask bit, A 0, B bit (captured 1 Dec 2026, frames.md frame 14276)", Hx(PlcForces.ForceFrame(0x0007, 'I', 0, 1, '.')) == "0F000700AB0401A20000020000000200");
        var tbl = PlcForces.ParseTable(Convert.FromHexString("0100FDFF" + "0000FFFF"));
        C("force file read: A = ON bits, B 0 = OFF bits, 0xFFFF = none", tbl.On[0] == 1 && tbl.Off[0] == 2 && tbl.On[1] == 0 && tbl.Off[1] == 0);
        var snap = new ForceSnapshot(); snap.Set('O', tbl.On, tbl.Off);
        C("PLC force snapshot cells 1 / 0 /.", snap.Cell('O', 0, 0) == '1' && snap.Cell('O', 0, 1) == '0' && snap.Cell('O', 0, 2) == '.' && snap.Any && snap.Words('O') == 2);
        C("right-click force items only on direct I/O bits", ForceTable.IoBit(SlcFormat.ParseOperand("O:0/0")) is { Io: 'O', Slot: 0, Word: 0, Bit: 0 }
            && ForceTable.IoBit(SlcFormat.ParseOperand("I:0/18")) is { Word: 1, Bit: 2 } && ForceTable.IoBit(SlcFormat.ParseOperand("B3:0/1")) is null && ForceTable.IoBit(SlcFormat.ParseOperand("I:0.0")) is null);
        C("menu words match help 199549 / 204756", ForceTable.MenuForceOn == "Force On" && ForceTable.MenuForceOff == "Force Off" && ForceTable.MenuRemoveForce == "Remove Force");
        C("Force Table status line is short (Installed first; Enabled/Disabled only when installed)", ForceTable.StatusLine(true, true, true) == "Online. Forces Installed / Forces Enabled" && ForceTable.StatusLine(false, false, false) == "Offline. No Forces");
        C("RSLogix caution quoted exactly (help 215220)", ForceTable.HelpWarning == "All force functions can result in sudden machine movement, possibly injuring personnel or equipment. Use extreme caution when using forces.");
        var dw = Src("Studio500.Desktop/DataWindows.cs");
        int fs = dw.IndexOf("sealed class ForceFileWindow", StringComparison.Ordinal), fe = fs < 0 ? -1 : dw.IndexOf("static class XrefMenu", fs, StringComparison.Ordinal);
        var ffw = fs >= 0 && fe > fs ? dw[fs..fe] : "";
        var userStrings = Regex.Matches(ffw, @"""([^""\\]|\\.)*""").Select(m => m.Value).Where(v => v.Contains(' ')).ToList();
        C("Force Table has no capture, frame or PCCC text in what it shows", ffw.Length > 0 && userStrings.All(v => !v.Contains("capture 2026") && !v.Contains("frame") && !v.Contains("0F ") && !v.Contains("PCCC") && !v.Contains("OkBrush")),
            string.Join(" | ", userStrings.Where(v => v.Contains("capture 2026") || v.Contains("frame") || v.Contains("0F ") || v.Contains("PCCC"))));
        C("Force Table status is not the green developer note", ffw.Contains("_note.Foreground = StudioUi.MutedBrush;", StringComparison.Ordinal) && !ffw.Contains("_note.Foreground = StudioUi.OkBrush", StringComparison.Ordinal));
        C("Enable Forces says forces are always enabled (1763-RM001D p.469)", PlcForces.AlwaysEnabled.StartsWith("Forces are always enabled on the MicroLogix 1100", StringComparison.Ordinal));
        C("/ 1.11.1 real PLC: Force On, Force Off and Remove Force allowed by the transport ", !new PcccForceCaptured(false).Emulator && new PcccForceCaptured(true).Emulator
            && PlcForceService.CanForceOffOrRemove(null));
        C("1.12.1 DisableForcesFrame still encodes 0F 00 TNS 41 (DF1 manual only; not sent on 1100/1400)", Hx(PlcForces.DisableForcesFrame(0x0102)) == "0F00020141" && !PlcForceService.EnableDisableAvailable(null), Hx(PlcForces.DisableForcesFrame(0x0102)));
        C("forces to the loopback emulator pass the write switch (Engineer)", PlcWriteSwitch.CanSend("127.0.0.1", PlcWriteKind.Forces, new[] { "Engineer" }, null, out var r1), r1);
        C("1.11.1 forces to the bench PLC pass the write switch for an Engineer ",
            PlcWriteSwitch.CanSend("127.0.0.1", PlcWriteKind.Forces, new[] { "Engineer" }, null, out var r2), r2);
        C("1.11.1 forces still need an Engineer login on the bench", !PlcWriteSwitch.CanSend("127.0.0.1", PlcWriteKind.Forces, new[] { "Operator" }, null, out _));
        C("1.11.1 forces still refused to any other host", !PlcWriteSwitch.CanSend("192.0.2.77", PlcWriteKind.Forces, new[] { "Engineer" }, null, out _));
        C("1.11.1 the rest of the 11/25 writable set is unchanged (only T/C .PRE data writes, Clear Fault closed)",
            PlcWriteSwitch.WritableSetRefusal("T4:0.PRE") is null && PlcWriteSwitch.WritableSetRefusal("N7:0") is not null
            && !PlcWriteSwitch.CanSend("127.0.0.1", PlcWriteKind.ClearFault, new[] { "Engineer" }, null, out _)
            && PlcWriteSwitch.CanSend("127.0.0.1", PlcWriteKind.Download, new[] { "Engineer" }, null, out _));
        C("1.12.1 Force On/Off/Remove prompts keep the RSLogix caution", Src("Studio500.Desktop/EditorWrites.cs").Contains("q + \"\\n\\nImportant: \" + ForceTable.HelpWarning"));
        var mf = Src("Studio500.Desktop/MainWindow.Forces.cs");
        C("the PLC force table is read online (0F A2) and drives the Force Table and ladder", mf.Contains("PlcForceService.Read(", StringComparison.Ordinal) && mf.Contains("ForceTable.Cell(_doc.Program, PlcForceTable", StringComparison.Ordinal));
        C("ladder shows the force state (help 199549)", lv.Contains("DrawForces(ctx, b, fs)", StringComparison.Ordinal) && lv.Contains("\"Forced On\"", StringComparison.Ordinal));
        C("Logic has the --check-forces window check", Src("Studio500.Desktop/App.cs").Contains("--check-forces", StringComparison.Ordinal));

        // local automation port, 127.0.0.1 only, off by default.
        Info("local automation port ");
        C("Logic version is 1.10.0 or later", VersionAtLeast(Src("Studio500.Desktop/LogicRevision.cs"), "1.10.0"));
        bool envSet = Environment.GetEnvironmentVariable(Studio500.Core.Automation.AutomationServer.EnvVar) is { Length: > 0 };
        C("port is off by default (no flag, no env)", envSet || Studio500.Core.Automation.AutomationServer.RequestedPort(Array.Empty<string>()) is null);
        C("--automation-port N turns it on; ports 1024 and below refused",
            Studio500.Core.Automation.AutomationServer.RequestedPort(new[] { "--automation-port", "17790" }) == 17790
            && Studio500.Core.Automation.AutomationServer.RequestedPort(new[] { "--automation-port", "80" }) is null || envSet);
        try
        {
            using var srv = new Studio500.Core.Automation.AutomationServer("Verify", 17791, f => f());
            srv.Add("ping", "test", _ => Task.FromResult(Studio500.Core.Automation.AutomationServer.Ok(new System.Text.Json.Nodes.JsonObject { ["pong"] = 1 })));
            srv.Start();
            C("listens on 127.0.0.1 only", srv.Url == "http://127.0.0.1:17791/");
            using var http = new System.Net.Http.HttpClient { Timeout = TimeSpan.FromSeconds(5) };
            string ping = http.GetStringAsync(srv.Url + "ping").GetAwaiter().GetResult();
            string help = http.GetStringAsync(srv.Url + "help").GetAwaiter().GetResult();
            using var badReply = http.GetAsync(srv.Url + "nope").GetAwaiter().GetResult();
            string bad = badReply.Content.ReadAsStringAsync().GetAwaiter().GetResult();
            C("a command answers JSON", ping.Contains("\"pong\": 1") && ping.Contains("\"ok\": true"), ping);
            C("help lists the commands", help.Contains("ping") && help.Contains("help"));
            C("an unknown command is refused, not crashed", bad.Contains("\"ok\": false"), bad);
        }
        catch (Exception ex) { C("automation server starts on 127.0.0.1:17791", false, ex.Message); }
        var app = Src("Studio500.Desktop/App.cs");
        C("Logic, Machine Sim and Setup start the port only when asked", app.Contains("AutomationServer.RequestedPort(", StringComparison.Ordinal) && app.Contains("AutomationUi.Start(", StringComparison.Ordinal));
        var auto = Src("Studio500.Desktop/MainWindow.Automation.cs");
        foreach (var cmd in new[] { "\"open\"", "\"place\"", "\"verify\"", "\"save\"", "\"online\"", "\"download\"", "\"mode\"", "\"read\"", "\"state\"", "\"force\"" })
            C("Logic command " + cmd, auto.Contains("s.Add(" + cmd, StringComparison.Ordinal));
        C("writes to a PLC are loopback only", auto.Contains("NeedLoopback", StringComparison.Ordinal) && auto.Contains("AutomationReadOnly", StringComparison.Ordinal));
        C("prompts are never auto-answered (dialog/press)", Src("Studio500.Desktop/AutomationDialogs.cs").Contains("\"dialog/press\"", StringComparison.Ordinal));
        C("Launcher and Server start the port only when asked",
            Src("Studio500.Launcher/App.cs").Contains("AutomationUi.Start(", StringComparison.Ordinal) && Src("Studio500.Server.Tray/App.cs").Contains("AutomationUi.Start(", StringComparison.Ordinal));
        C("Launcher tiles and rows can be pressed", Src("Studio500.Launcher/LauncherWindow.cs").Contains("AutomationUi.Clickable(box, shortName, click)", StringComparison.Ordinal));
        // the Launcher passes each app it starts its own automation port.
        ChildPortChecks.Run((l, c, d) => C(l, c, d), Info, Src);

        // ("Duplicating it's functions will be good"): branches as in RSLogix 500.
        Info("Logic branches as in RSLogix 500 (help 199367, 199352, 199640, 199349, 199875)");
        C("Logic version is 1.11.0 or later", VersionAtLeast(Src("Studio500.Desktop/LogicRevision.cs"), "1.11.0"));
        Rung T(string mn) => new Rung(0, SlcFormat.ParseRungText(mn), null, null);
        string K(Rung r) => string.Join(",", r.Elements.Select(Canon.Element));
        var t1 = T("SOR XIC B3:0/0 XIC B3:0/1 OTE B3:0/2 EOR");
        BranchEdit.AddNewBranch(t1, t1.Elements[0], append: true);
        C("Append New Branch: empty branch to the right of the instruction (help 199367)", K(t1) == "XIC[B3:0/0],BR(|),XIC[B3:0/1],OTE[B3:0/2]", K(t1));
        var t2 = T("SOR XIC B3:0/0 OTE B3:0/2 EOR");
        BranchEdit.AddNewBranch(t2, t2.Elements[0], append: false);
        C("Insert New Branch: empty branch to the left", K(t2) == "BR(|),XIC[B3:0/0],OTE[B3:0/2]", K(t2));
        var b1 = (Branch)t1.Elements[1];
        var eps = BranchEdit.EndPoints(t1, b1);
        C("Move Branch End Point letters A, B, C left to right (help 199640)", string.Join(",", eps.Select(e => e.Letter)) == "A,B,C" && eps[0].Current, string.Join(",", eps.Select(e => e.Letter)));
        BranchEdit.MoveEnd(t1, b1, eps[1]);
        C("moving the right leg encloses the next instruction", K(t1) == "XIC[B3:0/0],BR(XIC[B3:0/1]|),OTE[B3:0/2]", K(t1));
        BranchEdit.MoveEnd(t1, b1, BranchEdit.EndPoints(t1, b1)[0]);
        C("moving it back left gives the instruction back", K(t1) == "XIC[B3:0/0],BR(|),XIC[B3:0/1],OTE[B3:0/2]", K(t1));
        BranchEdit.MoveEnd(t1, b1, BranchEdit.EndPoints(t1, b1)[1]);
        int nl = BranchEdit.ExtendLeg(t1, b1, 1, up: false);
        C("Extend Branch Leg Down adds a leg below", nl == 2 && b1.Legs.Count == 3);
        C("Extend Branch Leg Up on the top leg is refused (the top leg is the rung)", Throws(() => BranchEdit.ExtendLeg(t1, b1, 0, up: true)) == BranchEdit.TopLegIsRung);
        C("Extend Branch Leg Up on a lower leg adds a leg above it", BranchEdit.ExtendLeg(t1, b1, 2, up: true) == 2 && b1.Legs.Count == 4);
        while (b1.Legs.Count < BranchEdit.MaxParallel) BranchEdit.ExtendLeg(t1, b1, 1, up: false);
        C("parallel branches limited to 75 (help 199352)", Throws(() => BranchEdit.ExtendLeg(t1, b1, 1, up: false)) == BranchEdit.ParallelLimit && b1.Legs.Count == 75);
        var t3 = T("SOR XIC B3:0/0 OTE B3:0/2 EOR");
        var n0 = BranchEdit.AddNewBranch(t3, t3.Elements[0], append: true);
        var cur = n0; for (int i = 0; i < 3; i++) cur = BranchEdit.AppendNestedBranch(t3, cur, 1);
        C("nested branches limited to four (help 199352)", BranchEdit.Height(n0) == 4 && Throws(() => BranchEdit.AppendNestedBranch(t3, cur, 1)) == BranchEdit.NestedLimit);
        BranchEdit.DeleteStructure(t3, n0);
        C("Delete on the right leg removes the whole structure, nested ones too", K(t3) == "XIC[B3:0/0],OTE[B3:0/2]", K(t3));
        var t4 = T("SOR XIC B3:0/0 BST XIC B3:0/1 NXB XIC B3:0/3 NXB XIC B3:0/4 BND OTE B3:0/2 EOR");
        var b4 = (Branch)t4.Elements[1];
        BranchEdit.MoveLeg(t4, b4, 2, 1);
        C("Move branch leg up among the parallel legs", K(t4) == "XIC[B3:0/0],BR(XIC[B3:0/1]|XIC[B3:0/4]|XIC[B3:0/3]),OTE[B3:0/2]", K(t4));
        BranchEdit.MoveLegToSeries(t4, b4, 2, t4.Elements, 0);
        C("Move branch leg into series at an insert point", K(t4) == "XIC[B3:0/3],XIC[B3:0/0],BR(XIC[B3:0/1]|XIC[B3:0/4]),OTE[B3:0/2]", K(t4));
        BranchEdit.DeleteLeg(t4, (Branch)t4.Elements[2], 1);
        C("Delete a leg removes it and its instructions; a one-leg branch goes back in line", K(t4) == "XIC[B3:0/3],XIC[B3:0/0],XIC[B3:0/1],OTE[B3:0/2]", K(t4));
        var t5 = T("SOR XIC B3:0/0 BST XIC B3:0/1 NXB XIC B3:0/3 BND OTE B3:0/2 EOR");
        var clip = BranchEdit.CopyStructure((Branch)t5.Elements[1]);
        BranchEdit.Paste(t5, clip, t5.Elements[0], null);
        C("Copy and Paste a branch structure in front of the selected instruction", K(t5) == "BR(XIC[B3:0/1]|XIC[B3:0/3]),XIC[B3:0/0],BR(XIC[B3:0/1]|XIC[B3:0/3]),OTE[B3:0/2]", K(t5));
        C("menu words match help 199349 / 199352", BranchEdit.InsertNewBranch == "Insert New Branch" && BranchEdit.AppendNewBranch == "Append New Branch"
            && BranchEdit.ExtendUp == "Extend Branch Leg Up" && BranchEdit.ExtendDown == "Extend Branch Leg Down" && BranchEdit.MoveEndPoint == "Move Branch End Point");
        C("the old 'not built yet' branch items are gone", !Src("Studio500.Desktop/MainWindow.RungMenu.cs").Contains("Branch around selection", StringComparison.Ordinal));
        C("Logic has the --check-branches window check", Src("Studio500.Desktop/App.cs").Contains("--check-branches", StringComparison.Ordinal));
    }


    /// <summary>BENCH_R0_ML1100.SLC on the box path, or on Mint at ~/Bartlow/bench/rev0/, whichever exists.</summary>
    public static string? ResolveBenchRev0Slc()
    {
        foreach (var p in BenchRev0Candidates())
        {
            if (File.Exists(p)) return p;
        }
        return null;
    }

    public static IReadOnlyList<string> BenchRev0Candidates()
    {
        var list = new List<string> { Path.Combine(VerifyPaths.Bench + "/rev0", "BENCH_R0_ML1100.SLC") };
        var repo = VerifyPaths.FindRepoRoot();
        if (!string.IsNullOrEmpty(repo))
            list.Add(Path.Combine(repo, "samples", "BENCH_R0", "BENCH_R0_ML1100.SLC"));
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (!string.IsNullOrEmpty(home))
            list.Add(Path.Combine(home, "Bartlow", "bench", "rev0", "BENCH_R0_ML1100.SLC"));
        return list;
    }

    static string? Throws(Action a)
    {
        try { a(); return null; } catch (Exception ex) { return ex.Message; }
    }
}
