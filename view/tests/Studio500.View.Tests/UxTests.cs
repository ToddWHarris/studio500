using System.Security.Cryptography;
using Studio500.View.Comms;

/// <summary>ux: 0.3.12.2 Designer UX streamlining, display-free parts. One-click Compile (default &lt;Machine&gt;/Runtime/NAME.s5r,
/// folder created, save step for dirty / unsaved projects), auto-link of &lt;Machine&gt;/Logic/*.s5l (one file linked as
/// ../Logic/NAME.s5l, several = banner, .RSS never picked, the .s5l byte-identical), the "0 errors" pill, diagnostic
/// click-to-jump targets, and the Test Run local endpoint choice (127.0.0.1 only, never 44819 / 17632, never
/// 192.0.2.20 / .21) with a fake probe: no socket is opened. Temp folders only.
/// Usage: Studio500.View.Tests ux [projectFolder] [path.s5l]</summary>
static class UxTests
{
    static string Sha(string f) => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(f)));

    public static void Run(Action<bool, string> Check, string projectFolder, string s5l1a)
    {
        var root = Path.Combine(Path.GetTempPath(), "studio500-view-ux-" + Guid.NewGuid().ToString("N")[..8]);
        var oldCache = Environment.GetEnvironmentVariable("XDG_CACHE_HOME");
        Environment.SetEnvironmentVariable("XDG_CACHE_HOME", Path.Combine(root, "cache"));
        var legacyMan = Path.GetFullPath(Path.Combine(projectFolder, "..", "Sample-Station.hmi.json"));
        try
        {
            // ---------------------------------------------------------------- 2. auto-link
            var machine = Path.Combine(root, "Projects", "Plant", "MACHINE 1");
            var view = Path.Combine(machine, "View");
            var logic = Path.Combine(machine, "Logic");
            Directory.CreateDirectory(view); Directory.CreateDirectory(logic);
            var s5v = Path.Combine(view, "Sample-Station.s5v");
            ViewFile.Migrate(legacyMan, s5v);
            var s5l = Path.Combine(logic, "MACHINE-1_261110.s5l");
            File.Copy(s5l1a, s5l);
            File.WriteAllText(Path.Combine(logic, "Sample-Station.RSS"), "not read");
            var s5lSha = Sha(s5l);
            EditableProject Fresh(string? link)
            {
                var p = EditableProject.Load(s5v);
                p.Station.PlcProjectFile = link;
                p.Dirty = false;
                return p;
            }
            var p1 = Fresh(null);
            Check(PlcAutoLink.NeedsLink(p1) && PlcAutoLink.LogicFolder(p1) == logic, "no link: needs one, Logic/ found beside View/");
            Check(PlcAutoLink.Candidates(logic).Count == 1, ".RSS is never a candidate (1 .s5l of 2 files)");
            var r1 = PlcAutoLink.Apply(p1);
            Check(r1.Kind == AutoLinkKind.Linked && r1.Relative == "../Logic/MACHINE-1_261110.s5l" && p1.Station.PlcProjectFile == r1.Relative, "one .s5l: linked as " + r1.Relative);
            Check(r1.Note == "Auto-linked PLC project: ../Logic/MACHINE-1_261110.s5l", "quiet note: " + r1.Note);
            Check(p1.Dirty && PlcLink.ResolvePath(p1) == Path.GetFullPath(s5l) && PlcLink.TryLoad(p1, out _) is not null, "the relative link resolves from View/ and loads; project marked unsaved");
            Check(PlcAutoLink.Apply(p1).Kind == AutoLinkKind.AlreadyLinked, "second open: already linked, nothing changed");
            var p2 = Fresh("../Logic/gone.s5l");
            Check(PlcAutoLink.NeedsLink(p2) && PlcAutoLink.Apply(p2).Kind == AutoLinkKind.Linked && p2.Station.PlcProjectFile == r1.Relative, "a link to a missing .s5l is replaced by the one in Logic/");
            var p3 = Fresh(Path.GetFullPath(s5l1a));
            Check(PlcAutoLink.Apply(p3).Kind == AutoLinkKind.AlreadyLinked && p3.Station.PlcProjectFile == Path.GetFullPath(s5l1a), "an existing, present link is kept");
            ViewFile.SaveS5v(p1, s5v);
            var re = EditableProject.Load(s5v);
            Check(re.Station.PlcProjectFile == r1.Relative && !PlcAutoLink.NeedsLink(re), "Save keeps the relative link");
            var s5l2 = Path.Combine(logic, "MACHINE 1_261126.s5l");
            File.Copy(s5l1a, s5l2);
            var p4 = Fresh(null);
            var r4 = PlcAutoLink.Apply(p4);
            Check(r4.Kind == AutoLinkKind.Multiple && r4.Files.Count == 2 && p4.Station.PlcProjectFile is null && !p4.Dirty, "two .s5l: not linked, Multiple for the banner");
            Check(r4.Note == "Found 2 PLC projects in Logic/", "banner note: " + r4.Note);
            File.Delete(s5l2);
            File.Move(s5l, s5l + ".hold");
            var p5 = Fresh(null);
            Check(PlcAutoLink.Apply(p5).Kind == AutoLinkKind.NoLogicFiles && p5.Station.PlcProjectFile is null, "no .s5l in Logic/: nothing linked");
            File.Move(s5l + ".hold", s5l);
            var loose = Path.Combine(root, "loose", "X.s5v");
            Directory.CreateDirectory(Path.GetDirectoryName(loose)!);
            ViewFile.Migrate(legacyMan, loose);
            var p6 = EditableProject.Load(loose); p6.Station.PlcProjectFile = null;
            Check(PlcAutoLink.Apply(p6).Kind == AutoLinkKind.NotApplicable, "a .s5v outside a machine folder: not applicable");
            Check(Sha(s5l) == s5lSha, ".s5l byte-identical after every auto-link (read only)");

            // ---------------------------------------------------------------- 1. one-click Compile
            Check(OneClickCompile.Destination(s5v) == Path.Combine(machine, "Runtime", "Sample-Station.s5r"), "toolbar Compile goes to <Machine>/Runtime/Sample-Station.s5r");
            Check(OneClickCompile.SaveStep(true, s5v) == "save" && OneClickCompile.SaveStep(false, s5v) == "none" && OneClickCompile.SaveStep(false, null) == "saveas" && OneClickCompile.SaveStep(true, null) == "saveas", "save step: dirty = Save, no .s5v = Save As, clean = none");
            Check(!Directory.Exists(Path.Combine(machine, "Runtime")), "Runtime/ does not exist yet");
            var cr = ViewFile.Compile(s5v, null, "0.3.12.2+test");
            Check(cr.Path == OneClickCompile.Destination(s5v) && File.Exists(cr.Path), "Compile creates Runtime/ and writes the .s5r");
            Check(OneClickCompile.Banner(cr).StartsWith("Compiled " + cr.Path), "quiet banner: " + OneClickCompile.Banner(cr));

            // ---------------------------------------------------------------- 3. pill and click-to-jump
            var g = ValidationPill.From(0, 3, false);
            Check(g.Kind == PillKind.Clean && g.Text == "0 errors" && g.Color.Hex == "#1F8A4C" && !g.OpensErrors, "clean (warnings not shown): green 0 errors, Errors not opened");
            var a = ValidationPill.From(0, 2, true);
            Check(a.Kind == PillKind.Warnings && a.Text == "0 errors, 2 warnings" && a.OpensErrors, "explicit Validate with warnings: amber, opens Errors");
            var e2 = ValidationPill.From(2, 0, false);
            Check(e2.Kind == PillKind.Errors && e2.Text == "2 errors" && e2.Color.Hex == "#C62828" && e2.OpensErrors, "2 errors: red, opens Errors");
            Check(ValidationPill.From(1, 0, false).Text == "1 error", "1 error (singular)");
            // 0.3.12.3: explicit Validate / Compile OK popup text (no em dashes).
            Check(ExplicitFeedback.Validate(0, 0, 164, 11, 25) == "Validation passed: 164 tags, 11 screens, 25 alarms, 0 errors, 0 warnings.", "Validate clean: " + ExplicitFeedback.Validate(0, 0, 164, 11, 25));
            Check(ExplicitFeedback.Validate(0, 3, 164, 11, 25) == "Validation passed: 164 tags, 11 screens, 25 alarms, 0 errors, 3 warnings. See the Errors list below for the warnings.", "Validate warnings only: " + ExplicitFeedback.Validate(0, 3, 164, 11, 25));
            Check(ExplicitFeedback.Validate(3, 1, 164, 11, 25) == "Validation found 3 error(s) (and 1 warning(s)). 164 tags, 11 screens, 25 alarms, 3 errors, 1 warning. See the Errors list below to jump to each issue.", "Validate errors: " + ExplicitFeedback.Validate(3, 1, 164, 11, 25));
            Check(ExplicitFeedback.Validate(1, 0, 164, 11, 25) == "Validation found 1 error(s). 164 tags, 11 screens, 25 alarms, 1 error, 0 warnings. See the Errors list below to jump to each issue.", "Validate errors, no warnings: " + ExplicitFeedback.Validate(1, 0, 164, 11, 25));
            var s5rP = Path.Combine(machine, "Runtime", "Sample-Station.s5r");
            Check(ExplicitFeedback.Compiled(s5rP, s5v, 0) == "Compiled Runtime/Sample-Station.s5r (0 errors).\n\nFull path: " + s5rP, "Compile success: " + ExplicitFeedback.Compiled(s5rP, s5v, 0).Split('\n')[0]);
            Check(ExplicitFeedback.Compiled(s5rP, s5v, 2).StartsWith("Compiled Runtime/Sample-Station.s5r (0 errors, 2 warnings)."), "Compile success with warnings");
            Check(ExplicitFeedback.ShortRuntimePath("/elsewhere/x.s5r", s5v) == "/elsewhere/x.s5r", "Compile As outside the machine folder: full path");
            Check(ExplicitFeedback.CompileBlocked(2, 0) == "Compile stopped: validation found 2 error(s). Nothing was written. See the Errors list below to jump to each issue.", "Compile blocked: " + ExplicitFeedback.CompileBlocked(2, 0));
            Check(new[] { ExplicitFeedback.Validate(0, 0, 164, 11, 25), ExplicitFeedback.Validate(2, 2, 164, 11, 25), ExplicitFeedback.Compiled(s5rP, s5v, 1), ExplicitFeedback.CompileBlocked(1, 1) }.All(x => !x.Contains('\u2014') && !x.Contains('\u2013')), "no em or en dashes in the popups");
            var ids = new[] { "overview", "io", "rr" };
            void J(string row, string? page, string? scr = null, string? obj = null)
            {
                var t = DiagnosticTarget.Parse(row, ids);
                Check(t.Page == page && t.Screen == scr && t.Object == obj, $"jump '{row}' -> {t.Page} {t.Screen} {t.Object}");
            }
            J("ERROR  screen io object btn7: tag B3:9/1 not in tags.json", "screen", "io", "btn7");
            J("ERROR  screen io object btn7 visibility: ::PLC.X bad", "screen", "io", "btn7");
            J("ERROR  screen overview: object img3: a State Table is only supported on an Image element", "screen", "overview", "img3");
            J("ERROR  screen overview object img1: ImageName is empty. Every placed image must be a file in the project's images/ library.", "screen", "overview", "img1");
            J("ERROR  screen RR: screen number 0 must be 1 to 32767", "screen", "rr");
            J("WARNING  screen io: no help text", "screen", "io");
            J("ERROR  screen number 5 is used by io and rr", "screenselect");
            J("ERROR  tag B3:0/5: the hard write-guard forbids marking this address writable", "tags");
            J("WARNING  Tag Database PUMP: N7:99 is not in tags.json", "tagdb");
            J("ERROR  alarm A12: trigger B3:9/9 not in tags.json", "alarms");
            J("WARNING  one or more alarms still use example text", "alarms");
            J("ERROR  project event RemoteRR command 1 (Write): write B3:0/5 refused: never write", "events");
            J("ERROR  station clockSource x: must be hmi or plc", "station");
            J("NOTE  station.json was not found in /x: using default station settings", "station");
            J("WARNING  example users are still in the project", "users");
            J("ERROR  screen nosuch object b: x", null);
            J("No errors or warnings.", null);
            // every real diagnostic of a broken copy has a target
            var bad = EditableProject.Load(s5v);
            var scr = bad.Screens.First(x => !x.IsPopup && x.Def.Objects.Count > 0);
            var obj = scr.Def.Objects[0];
            obj["tag"] = "B3:31/15";
            var rep = bad.Validate();
            var row = rep.Errors.FirstOrDefault(x => x.Contains("B3:31/15"));
            var tg = row is null ? null : DiagnosticTarget.Parse("ERROR  " + row, bad.Screens.Select(x => x.Def.Id));
            Check(tg is { Page: "screen" } && tg.Screen == scr.Def.Id && tg.Object == (string?)obj["id"], $"real error '{row}' jumps to {tg?.Screen} {tg?.Object}");

            // ---------------------------------------------------------------- 4. Test Run endpoint (fake probe, no socket)
            var st = EditableProject.Load(s5v).Station;
            var probed = new List<int>();
            Func<int, Task<bool>> Probe(params int[] up) => p => { lock (probed) probed.Add(p); return Task.FromResult(up.Contains(p)); };
            var cand = LocalEndpointProbe.Candidates(st);
            Check(cand[0] == 44838 && cand.SequenceEqual(cand.Distinct()) && !cand.Contains(44819) && !cand.Contains(17632) && !cand.Contains(44818 + 1), "candidates: project port 44838 first, no 44819 / 17632: " + string.Join(",", cand));
            var c1 = LocalEndpointProbe.Choose(st, null, Probe(44838)).Result;
            Check(c1.Endpoint == "emulator" && c1.Reason.Contains("127.0.0.1:44838"), "emulator listening on its port: Test Run uses the emulator key (" + c1.Reason + ")");
            probed.Clear();
            var c2 = LocalEndpointProbe.Choose(st, null, Probe(44878)).Result;
            Check(c2.Endpoint == "127.0.0.1:44878", "only 44878 listening: Test Run uses 127.0.0.1:44878 (" + c2.Reason + ")");
            Check(probed.Count > 0 && !probed.Contains(44819) && !probed.Contains(17632), "probed ports never include 44819 or 17632: " + string.Join(",", probed.OrderBy(x => x)));
            probed.Clear();
            var c3 = LocalEndpointProbe.Choose(st, null, Probe()).Result;
            Check(c3.Endpoint == "emulator" && c3.Reason.StartsWith("no local emulator"), "nothing listening: the active endpoint as before");
            probed.Clear();
            var c4 = LocalEndpointProbe.Choose(st, "127.0.0.1:44999", Probe(44838)).Result;
            Check(c4.Endpoint == "127.0.0.1:44999" && probed.Count == 0, "explicit --endpoint override wins, nothing probed");
            st.Endpoints["emulator"] = st.Endpoints["emulator"] with { Port = 44819 };
            st.Endpoints["sim"] = st.Endpoints["sim"] with { Port = 17632 };
            probed.Clear();
            var cand2 = LocalEndpointProbe.Candidates(st);
            var c5 = LocalEndpointProbe.Choose(st, null, Probe(44819, 17632, 44858)).Result;
            Check(!cand2.Contains(44819) && !cand2.Contains(17632) && !probed.Contains(44819) && !probed.Contains(17632) && c5.Endpoint == "127.0.0.1:44858", "a project set to 44819 / 17632 never probes or uses them (" + c5.Endpoint + ")");
            st = EditableProject.Load(s5v).Station;
            st.ActiveEndpoint = "plc";
            probed.Clear();
            var c6 = LocalEndpointProbe.Choose(st, null, Probe(44838)).Result;
            Check(c6.Endpoint == "emulator" && probed.Count > 0, "active device is the blocked 192.0.2.20: the probe picks the local emulator instead (" + c6.Endpoint + ")");
            var c7 = LocalEndpointProbe.Choose(st, null, Probe()).Result;
            Check(c7.Endpoint == "emulator" && !c7.Endpoint.Contains("192.0.2.7"), "blocked device and nothing listening: still loopback (" + c7.Endpoint + ")");
            st.Endpoints["emulator"] = st.Endpoints["emulator"] with { Host = "192.0.2.21" };
            st.Endpoints["sim"] = st.Endpoints["sim"] with { Host = "192.0.2.21" };
            var c8 = LocalEndpointProbe.Choose(st, null, Probe()).Result;
            Check(c8.Endpoint == "127.0.0.1:44838" && !LocalEndpointProbe.Candidates(st).Any(p => p is 44819 or 17632), "no loopback device at all: the default 127.0.0.1:44838, never .20 / .21");
            st = EditableProject.Load(s5v).Station;
            st.Endpoints["emulator"] = st.Endpoints["emulator"] with { Host = "192.0.2.30", Port = 44818, AllowRealPlc = true, ReadOnly = true };
            probed.Clear();
            var c9 = LocalEndpointProbe.Choose(st, null, Probe(44838)).Result;
            Check(c9.Endpoint == "emulator" && probed.Count == 0, "a confirmed bench device set on the Station page is kept, nothing probed");
            var refused = false;
            try { LocalEndpointProbe.Listening(44819).Wait(); } catch (AggregateException ex) when (ex.InnerException is InvalidOperationException) { refused = true; }
            catch (InvalidOperationException) { refused = true; }
            Check(refused, "the real probe refuses 44819 before any connect");
            refused = false;
            try { LocalEndpointProbe.Listening(17632).Wait(); } catch (AggregateException ex) when (ex.InnerException is InvalidOperationException) { refused = true; }
            catch (InvalidOperationException) { refused = true; }
            Check(refused, "the real probe refuses 17632 before any connect");
            var src = File.ReadAllText(FindSource("Studio500.View.Comms/DesignerUx.cs"));
            Check(src.Contains("ConnectAsync(IPAddress.Loopback, port") && !System.Text.RegularExpressions.Regex.IsMatch(src, @"ConnectAsync\((?!IPAddress\.Loopback)"), "the probe connects only to IPAddress.Loopback (127.0.0.1)");
            Check(!src.Contains("B3:0/5"), "the probe never writes (no B3:0/5, nothing is sent)");
        }
        catch (Exception ex) { Check(false, "ux threw: " + ex); }
        finally
        {
            Environment.SetEnvironmentVariable("XDG_CACHE_HOME", oldCache);
            try { Directory.Delete(root, true); } catch { }
        }
    }

    static string FindSource(string rel)
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d is not null; d = d.Parent)
            if (File.Exists(Path.Combine(d.FullName, "src", rel))) return Path.Combine(d.FullName, "src", rel);
        return Path.Combine("src", rel);
    }
}
