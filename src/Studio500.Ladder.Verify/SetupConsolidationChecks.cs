// Copyright (c) Bartlow Enterprises Ltd. All rights reserved.
// Setup consolidation: Topics, the PLC List in Logic, Admin Settings from the Launcher, the I/O sim panel under
// the Emulator, Setup retired, Verify Project in Logic's Edit menu, Add Reference Manual, Verify without Studio 500 branding.
// No network, no PLC. Logic checks run on real objects; source checks read the repo.
using Studio500.Core;
using Studio500.Core.Config;
using Studio500.Core.Plc;
using Studio500.Core.Studio;
using Studio500.Launcher;

namespace Studio500.Ladder.Verify;

static class SetupConsolidationChecks
{
    public static void Run(Action<string, bool, string?> C3, Action<string> Info, string? repoRoot)
    {
        void C(string l, bool c, string? d = "") => C3(l, c, d ?? "");
        var root = repoRoot ?? "";
        string Src(string rel) { var p = Path.Combine(root, "src", rel); return File.Exists(p) ? File.ReadAllText(p) : ""; }
        bool Has(string text, params string[] parts) => parts.All(p => text.Contains(p, StringComparison.Ordinal));

        Info("Topics: what outside clients see, read-only by default, a grant per address");
        ProjectConfig Cfg()
        {
            var cfg = new ProjectConfig();
            cfg.Machines.Add(new MachineConfig { Name = "M1", PlcIp = "127.0.0.1", Tags = [new TagConfig { BrowseName = "Legacy", Address = "N7:5", DataType = TagDataType.INT16 }] });
            cfg.Machines.Add(new MachineConfig { Name = "M2", PlcIp = "127.0.0.1", Tags = [new TagConfig { BrowseName = "Old2", Address = "N7:9", DataType = TagDataType.INT16 }] });
            return cfg;
        }
        ServerConfigDoc Doc() { var d = ServerConfigDoc.New("T"); var c = Cfg(); d.Config.Machines.Clear(); d.Config.Machines.AddRange(c.Machines); d.MarkClean(); return d; }
        var c0 = Cfg();
        C("no Topic: the machine publishes its tag list exactly as before", TopicPolicy.Published(c0, c0.Machines[0]).Select(p => p.Tag.BrowseName).SequenceEqual(new[] { "Legacy" }) && TopicPolicy.Published(c0, c0.Machines[0])[0].Topic is null);
        var doc = Doc();
        var t = doc.AddTopic("M1", "Line");
        C("AddItem accepts an RSLinx address", doc.AddItem(t, "N7:0", "Speed") is null && doc.AddItem(t, "B3:0/1") is null && doc.AddItem(t, "F8:0") is null);
        C("AddItem refuses a bad address and a repeat name, adds nothing", doc.AddItem(t, "Q9:0") is not null && doc.AddItem(t, "N7:0", "Speed") is not null && t.Items.Count == 3);
        var pub = TopicPolicy.Publish(doc.Config);
        var m1 = pub.Machines.First(m => m.Name == "M1"); var m2 = pub.Machines.First(m => m.Name == "M2");
        C("a machine with a Topic publishes ONLY its Topic items (the saved tag list is hidden)", m1.Tags.Count == 3 && m1.Tags.All(x => x.Topic == "Line") && m1.Tags.All(x => x.BrowseName != "Legacy"), string.Join(",", m1.Tags.Select(x => x.NodeKey)));
        C("a machine without a Topic is unchanged next to one that has Topics", m2.Tags.Count == 1 && m2.Tags[0].BrowseName == "Old2" && m2.Tags[0].Topic is null);
        C("Topic items are read-only unless granted", m1.Tags.All(x => !x.Writable) && !TopicPolicy.IsWriteGranted(doc.Config, "M1", "N7:0"));
        C("IsVisible: a Topic address is visible, an address outside every Topic is not", TopicPolicy.IsVisible(doc.Config, "M1", "N7:0") && !TopicPolicy.IsVisible(doc.Config, "M1", "N7:1") && !TopicPolicy.IsVisible(doc.Config, "M1", "N7:5"));
        C("type is inferred from the address (N INT16, B bit BOOL, F float)", TopicPolicy.InferType("N7:0") == TagDataType.INT16 && TopicPolicy.InferType("B3:0/1") == TagDataType.BOOL && TopicPolicy.InferType("F8:0") == TagDataType.FLOAT32);
        var wn = doc.SetWrite(t, t.Items[0], true);
        C("a write grant is stored on N7:0 and is only a request", wn is null && TopicPolicy.IsWriteGranted(doc.Config, "M1", "N7:0") && !TopicPolicy.IsWriteGranted(doc.Config, "M1", "B3:0/1"));
        C("a write grant on a float is refused (Server writes INT16 and bits only)", doc.SetWrite(t, t.Items[2], true) is not null && !t.Items[2].Write);
        C("WriteNote tells the person the Server still decides (whitelist empty = refused)", TopicPolicy.WriteNote("N7:0") is string n && n.Length > 10);
        C("Publish does not change the original config", doc.Config.Machines.First(m => m.Name == "M1").Tags.Count == 1);
        C("RemoveMachine also removes its Topics", doc.RemoveMachine("M1") == 1 && doc.Config.Topics.Count == 0);

        var dir = Path.Combine(Path.GetTempPath(), "s500-topics-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var d2 = Doc();
            var tt = d2.AddTopic("M1", "Line"); d2.AddItem(tt, "N7:0", "Speed"); d2.SetWrite(tt, tt.Items[0], true);
            var path = Path.Combine(dir, "setup.json");
            C("Save writes the config and clears dirty", d2.Save(out var errs, path) && errs.Count == 0 && !d2.IsDirty && File.Exists(path), string.Join("; ", errs));
            var back = ServerConfigDoc.Load(path);
            C("Topics round-trip through the file (name, machine, item, grant)", back.Config.Topics.Count == 1 && back.Config.Topics[0].Items[0].Write && back.Config.Topics[0].Machine == "M1");
            File.WriteAllText(Path.Combine(dir, "bad.json"), File.ReadAllText(path).Replace("\"machine\": \"M1\"", "\"machine\": \"Nope\""));
            C("a Topic on an unknown PLC is a validation error", ConfigStore.Validate(ConfigStore.Load(Path.Combine(dir, "bad.json"))).Any(e => e.Contains("Nope", StringComparison.Ordinal)));
            d2.AddMachine("M3"); C("editing the PLC list marks the document dirty", d2.IsDirty);
        }
        finally { try { Directory.Delete(dir, true); } catch { } }

        Info("Address catalog: every address of the data files, RSLinx style, never invented");
        var files = new[] { new DataFileSpec("N", 7, 4), new DataFileSpec("B", 3, 2), new DataFileSpec("F", 8, 2) };
        var all = PlcAddressCatalog.Search(files, null, 500).Select(a => a.Address).ToList();
        C("N7 with 4 elements lists N7:0 to N7:3 and nothing past it", all.Contains("N7:0") && all.Contains("N7:3") && !all.Contains("N7:4"));
        C("a typed filter finds matches in the right file only", PlcAddressCatalog.Search(files, "F8", 50).All(a => a.Address.StartsWith("F8:", StringComparison.Ordinal)) && PlcAddressCatalog.Search(files, "F8", 50).Count == 2);
        C("InFiles: inside the file yes, outside no, unsupported type no", PlcAddressCatalog.InFiles(files, "N7:2") && !PlcAddressCatalog.InFiles(files, "N7:9") && !PlcAddressCatalog.InFiles(files, "N9:0"));

        Info("User manuals: Add Reference Manual stores a path only");
        var mdir = Path.Combine(Path.GetTempPath(), "s500-man-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(mdir);
        var saved = UserManuals.PathOverride;
        try
        {
            UserManuals.PathOverride = Path.Combine(mdir, "manuals.json");
            var pdf = Path.Combine(mdir, "my_manual.pdf"); File.WriteAllBytes(pdf, System.Text.Encoding.ASCII.GetBytes("%PDF-1.4\n%test\n"));
            var txt = Path.Combine(mdir, "notes.pdf"); File.WriteAllText(txt, "not a pdf");
            long len = new FileInfo(pdf).Length; var stamp = File.GetLastWriteTimeUtc(pdf);
            C("starts empty", UserManuals.Load().Count == 0);
            C("a real PDF is added with a readable title", UserManuals.Add(pdf) is null && UserManuals.Load().Count == 1 && UserManuals.Load()[0].Title == "my manual");
            C("the same file twice is one entry", UserManuals.Add(pdf) is null && UserManuals.Load().Count == 1);
            C("a file that is not a PDF is refused with a reason", UserManuals.Add(txt) is string r1 && r1.Contains("PDF", StringComparison.Ordinal) && UserManuals.Load().Count == 1);
            C("a missing file is refused", UserManuals.Add(Path.Combine(mdir, "gone.pdf")) is not null);
            C("Open on a missing file says so instead of failing silently", UserManuals.Open(Path.Combine(mdir, "gone.pdf")) is string r2 && r2.Contains("no longer", StringComparison.Ordinal));
            C("Remove forgets the entry and leaves the PDF untouched", UserManuals.Remove(pdf) && UserManuals.Load().Count == 0 && File.Exists(pdf) && new FileInfo(pdf).Length == len && File.GetLastWriteTimeUtc(pdf) == stamp);
        }
        finally { UserManuals.PathOverride = saved; try { Directory.Delete(mdir, true); } catch { } }
        var ui = Src("Studio500.Desktop/UserManualsUi.cs");
        C("UI: Add Reference Manual button, Your manuals list, Remove only forgets, no file copy or delete", Has(ui, "Add Reference Manual...", "YOUR MANUALS", "The PDF file stays where it is") && !ui.Contains("File.Copy", StringComparison.Ordinal) && !ui.Contains("File.Delete", StringComparison.Ordinal) && !Src("Studio500.Core/Studio/UserManuals.cs").Contains("File.Delete", StringComparison.Ordinal) && !Src("Studio500.Core/Studio/UserManuals.cs").Contains("File.Copy", StringComparison.Ordinal));
        C("Logic's Reference manuals window and the Launcher both offer it", Src("Studio500.Desktop/ReferencesWindow.cs").Contains("new UserManualsPanel(this)", StringComparison.Ordinal) && Src("Studio500.Launcher/LauncherWindow.cs").Contains("Add Reference Manual", StringComparison.Ordinal) && Src("Studio500.Launcher/Studio500.Launcher.csproj").Contains("UserManualsUi.cs", StringComparison.Ordinal));
        C("no Rockwell PDF is bundled by this change (no .pdf in the Desktop or Launcher projects)", !Directory.EnumerateFiles(Path.Combine(root, "src", "Studio500.Desktop"), "*.pdf", SearchOption.AllDirectories).Any(f => !f.Contains("/bin/", StringComparison.Ordinal) && !f.Contains("/obj/", StringComparison.Ordinal)) && !Directory.EnumerateFiles(Path.Combine(root, "src", "Studio500.Launcher"), "*.pdf", SearchOption.AllDirectories).Any(f => !f.Contains("/bin/", StringComparison.Ordinal) && !f.Contains("/obj/", StringComparison.Ordinal)));

        Info("Setup retired; PLC List in Logic Comms; Verify Project in Logic Edit; Admin Settings and I/O Sim Panel from the Launcher");
        C("Setup window and its revision file are gone", !File.Exists(Path.Combine(root, "src", "Studio500.Desktop", "SetupWindow.cs")) && !File.Exists(Path.Combine(root, "src", "Studio500.Desktop", "SetupRevision.cs")));
        var app = Src("Studio500.Desktop/App.cs");
        C("--admin and the old --setup both open Admin Settings; --io-sim opens the I/O sim panel", Has(app, "args.Contains(\"--admin\") || args.Contains(\"--setup\")", "new AdminSettingsWindow(doc)", "args.Contains(\"--io-sim\")", "new IoSimWindow(") && !app.Contains("new SetupWindow", StringComparison.Ordinal));
        var lw = Src("Studio500.Launcher/LauncherWindow.cs");
        C("Launcher: no Setup tile; Admin Settings button in the header; I/O Sim Panel link under the Emulator tile", !lw.Contains("AppSetup", StringComparison.Ordinal) && Has(lw, "AdminChip()", "SuiteLaunch.StartAdmin()", "EmulatorTile()", "SuiteLaunch.StartIoSim()", "I/O Sim Panel"));
        C("Launcher: a tile starts only on a left click (right-click opens the Emulator menu instead of starting it)", Has(lw, "IsLeftButtonPressed", "tile.ContextMenu = menu"));
        var sl = Src("Studio500.Launcher/SuiteLaunch.cs");
        C("SuiteLaunch: StartAdmin / StartIoSim exist, StartSetup is gone, Logic is never mistaken for Admin or the I/O panel", Has(sl, "StartAdmin(", "StartIoSim(", "\"--admin\", \"--setup\", \"--io-sim\"") && !sl.Contains("StartSetup", StringComparison.Ordinal));
        C("SuiteModules.HasFlag: --admin is not found inside Machine Sim's --admin-port", SuiteModules.HasFlag("x --admin", "--admin") && !SuiteModules.HasFlag("x --machine-sim --admin-port 17651", "--admin") && SuiteModules.Classify("dotnet Studio500.Desktop.dll --io-sim") == SuiteModule.None && SuiteModules.Classify("dotnet Studio500.Desktop.dll --machine-sim --admin-port 1") == SuiteModule.MachineSim);
        var mw = Src("Studio500.Desktop/MainWindow.cs");
        var menus = Src("Studio500.Ladder/RsLogixMenus.cs");
        C("Logic: Comms menu has PLC List...", Has(menus, "\"PLC List...\"") && mw.Contains("\"PLC List...\"", StringComparison.Ordinal) && Src("Studio500.Desktop/MainWindow.Shell.cs").Contains("new PlcListWindow()", StringComparison.Ordinal));
        C("Logic: Edit menu has Verify File (F7) and Verify Project (Shift+F7); Tools no longer has them or Setup", Has(mw, "VerifyFileMenuText", "VerifyProjectMenuText", "Shift+F7") && !mw.Contains("Studio 500 Setup...", StringComparison.Ordinal));
        C("Logic: Verify Project reports whether the project is clear to download", Has(mw, "void VerifyProject()", "ProgramVerifier.Verify", "clear to download"));
        var aw = Src("Studio500.Desktop/AdminSettingsWindow.cs");
        C("Admin Settings: Server, Users and Topics tabs; users via Manage users; Topics with address picker and per-address write", Has(aw, "TabServer = \"Server\"", "TabUsers = \"Users\"", "TabTopics = \"Topics\"", "Manage users...", "PlcAddressCatalog", "Read only", "Read and write"));
        var pw = Src("Studio500.Desktop/PlcListWindow.cs");
        C("PLC List: loopback-only Test connection, Add, Remove, Save, unsaved-changes guard", Has(pw, "IsLoopback", "AddButtonText", "RemoveButtonText", "TestButtonText", "SaveButtonText", "UnsavedGuard"));
        var io = Src("Studio500.Desktop/IoSimWindow.cs");
        C("I/O sim panel is titled under the Emulator", io.Contains("AppEmulator", StringComparison.Ordinal) && io.Contains("I/O Sim Panel", StringComparison.Ordinal));
        var jp = Src("Studio500.Core/StudioProduct.cs");
        C("StudioProduct: Admin Settings app name and help text; contents no longer send people to Setup", Has(jp, "AppAdmin = \"Admin Settings\"", "Topics: Studio 500 can read every address") && !jp.Contains("Studio 500 Setup", StringComparison.Ordinal));
        var ver = Src("Studio500.Ladder.Verify/VerifyRevision.cs");
        C("Verify is an internal dev tool: no \"Studio 500\" in its version or help text", !ver.Replace("Independent Verify revision (an internal development tool, not a Studio 500 product).", "").Replace("it carries no Studio 500 branding", "").Contains("Studio 500 Verify", StringComparison.Ordinal) && VerifyRevision.VersionText().StartsWith("Verify (internal development tool)", StringComparison.Ordinal) && !VerifyRevision.HelpText().Contains("Studio 500", StringComparison.Ordinal) && PunchListChecks.VersionAtLeast(ver, "1.3.0"));
        C("ChildPorts: Admin Settings N+6, I/O Sim Panel N+7, no Setup slot", ChildPorts.Find("admin")?.Offset == 6 && ChildPorts.Find("iosim")?.Offset == 7 && ChildPorts.Find("setup") is null);
        var rn = Src("docs/studio500-release-notes.md");
        C("revisions bumped (Logic 1.13.0, Launcher 1.3.0, Server 1.2.0) and the release notes say what changed and what is not built",
            PunchListChecks.VersionAtLeast(Src("Studio500.Desktop/LogicRevision.cs"), "1.13.0") && PunchListChecks.VersionAtLeast(Src("Studio500.Launcher/LauncherRevision.cs"), "1.3.0") && PunchListChecks.VersionAtLeast(Src("Studio500.Server/ServerRevision.cs"), "1.2.0")
            && Has(rn, "## Logic 1.13.0, Launcher 1.3.0, Server 1.2.0, Verify 1.3.0", "Admin Settings replaces Setup", "Not built: a Server service that reads any PLC address"));
        var jn = Src("Studio500.Server/StudioNodeManager.cs");
        C("Server: address space is built from TopicPolicy.Publish; Topic nodes are Project/Machine/Topic/Item", Has(jn, "TopicPolicy.Publish(config)", "NodeKey"));
    }
}
