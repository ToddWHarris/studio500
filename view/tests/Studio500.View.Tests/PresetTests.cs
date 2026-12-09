using System.Text.Json.Nodes;
using Studio500.View.Comms;

/// <summary>presets: 0.3.9 (#7 / #18) T and C .PRE writes and the Numeric Input, plus #14 the screen-number report setting.
/// Guard matrix, value rule, write policy with a test row, Normalize on the Tags page, Numeric Input validation, the report
/// setting (Enable, target, 0.3.7 key still loads) and the sample checks (no preset writable, report off). No PLC.
/// Usage: Studio500.View.Tests presets [projectFolder]</summary>
static class PresetTests
{
    static string CopyProject(string projectFolder, string root)
    {
        var src = Path.GetFullPath(projectFolder);
        foreach (var f in Directory.GetFiles(src, "*", SearchOption.AllDirectories))
        {
            var dest = Path.Combine(root, Path.GetFileName(src), Path.GetRelativePath(src, f));
            Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
            File.Copy(f, dest);
        }
        return Path.Combine(root, Path.GetFileName(src));
    }

    public static void Run(Action<bool, string> Check, string projectFolder)
    {
        var root = Path.Combine(Path.GetTempPath(), "studio500-view-presets-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(root);
        try
        {
            Guard(Check);
            Values(Check);
            Policy(Check, projectFolder, root);
            Numeric(Check, projectFolder, root);
            Report(Check, projectFolder, root);
            OneA(Check, projectFolder);
        }
        finally { try { Directory.Delete(root, true); } catch { } }
    }

    // ------------------------------------------------------------------ hard guard matrix
    static void Guard(Action<bool, string> Check)
    {
        Check(PlcLinkOptions.PresetWritable, "default (a) is on in 0.3.9: a T/C .PRE word may be written");
        foreach (var a in new[] { "T4:0.PRE", "T4:38.PRE", "C5:3.PRE", "C5:0.PRE" })
            Check(HardWriteGuard.Check(a) is null, $"{a}: the hard guard lets a preset through (row and role still decide)");
        var refused = new (string Addr, string Why)[]
        {
            ("T4:0.ACC", ".ACC"), ("C5:3.ACC", ".ACC"),
            ("T4:0/DN", "status bit"), ("T4:0/TT", "status bit"), ("T4:0/EN", "status bit"),
            ("C5:3/DN", "status bit"), ("C5:3/CU", "status bit"), ("C5:3/CD", "status bit"), ("C5:3/OV", "status bit"), ("C5:3/UN", "status bit"),
            ("T4:0.PRE/3", "status bit"), ("T4:0", "only the .PRE"), ("C5:3", "only the .PRE"),
            ("I:1.0", "not HMI-writable"), ("I:1/0", "not HMI-writable"), ("O:2.0", "not HMI-writable"), ("O:2/3", "not HMI-writable"),
            ("S:1", "not HMI-writable"), ("S:2/1", "not HMI-writable"),
        };
        // 0.4.15 / F (Writable files checkbox) and B3:0/5, /11, /12 (the project never-write list) are decided
        // per project now, not by the file-type guard (see v0415).
        Check(HardWriteGuard.Check("F8:0") is null && HardWriteGuard.Check("B3:0/5") is null && HardWriteGuard.Check("B3:0/11") is null && HardWriteGuard.Check("B3:0/12") is null,
            "F8:0 and B3:0/5, /11, /12 are not refused by the file-type guard (project settings decide)");
        foreach (var (a, why) in refused)
        {
            string? r;
            try { r = HardWriteGuard.Check(a); } catch (Exception e) { r = "parse: " + e.Message; }
            Check(r is not null && (why == "" || r.Contains(why)), $"{a} refused ({r})");
        }
        Check(HardWriteGuard.Check("N7:10") is null && HardWriteGuard.Check("B3:0/2") is null, "N and ordinary B words are not hard-refused");
        Check(PlcLinkOptions.IsPreset(SlcAddress.Parse("T4:1.PRE")) && !PlcLinkOptions.IsPreset(SlcAddress.Parse("T4:1.ACC")) && !PlcLinkOptions.IsPreset(SlcAddress.Parse("N7:1")), "IsPreset");
    }

    // ------------------------------------------------------------------ value rule
    static void Values(Action<bool, string> Check)
    {
        Check(HardWriteGuard.CheckValue("T4:3.PRE", 0) is null && HardWriteGuard.CheckValue("T4:3.PRE", 32767) is null && HardWriteGuard.CheckValue("C5:3.PRE", 150) is null, "a preset takes 0, 150 and 32767");
        Check(HardWriteGuard.CheckValue("T4:3.PRE", -1) is string n && n.Contains("0 to 32767"), "a preset refuses -1");
        Check(HardWriteGuard.CheckValue("T4:3.PRE", 32768) is string b && b.Contains("0 to 32767"), "a preset refuses 32768");
        Check(HardWriteGuard.CheckValue("C5:3.PRE", 1.5) is string f && f.Contains("whole"), "a preset refuses 1.5");
        Check(HardWriteGuard.CheckValue("C5:3.PRE", "12") is null && HardWriteGuard.CheckValue("C5:3.PRE", "abc") is not null, "a typed string is parsed; text is refused");
        Check(HardWriteGuard.CheckValue("C5:3.PRE", null) is not null, "no value is refused");
        Check(HardWriteGuard.CheckValue("N7:5", -5) is null, "an N word has no preset value rule");
    }

    // ------------------------------------------------------------------ write policy with a test row
    static void Policy(Action<bool, string> Check, string projectFolder, string root)
    {
        var folder = CopyProject(projectFolder, Path.Combine(root, "pol"));
        var ep = EditableProject.Load(folder);
        var pol = new WritePolicy(ep.ToStationProject());
        Check(pol.Check("T4:3.PRE", 3) is null, "T4:3.PRE: allowed while its sample row is not writable because the T .PRE whitelist is on by default (" + (pol.Check("T4:3.PRE", 3) ?? "ok") + ")");
        var savedOff = ep.Station.WritablePresets;
        ep.Station.WritablePresets = new List<string>();
        var polOff = new WritePolicy(ep.ToStationProject());
        Check(polOff.Check("T4:3.PRE", 3) is string off && off.Contains("write whitelist") && off.Contains("Timer"), "T4:3.PRE refused when T .PRE is unchecked: " + polOff.Check("T4:3.PRE", 3));
        ep.Station.WritablePresets = savedOff;
        var row = ep.Tags.First(t => t.Address == "T4:3.PRE");
        Check(HardWriteGuard.NormalizeWritable(row, false) is null && !row.Writable, "Normalize leaves a read-only row alone");
        row.Writable = true; row.MinRole = 1;
        var note = HardWriteGuard.NormalizeWritable(row, wasWritable: false);
        Check(row.Writable && row.MinRole == 2 && note?.Contains("Maintenance") == true, "making a preset writable on the Tags page gives Min role 2 (Maintenance) by default: " + note);
        row.MinRole = 1;
        Check(HardWriteGuard.NormalizeWritable(row, wasWritable: true) is null && row.MinRole == 1, "an already-writable row keeps the Min role the user chose");
        row.MinRole = 2;
        pol = new WritePolicy(ep.ToStationProject());
        Check(pol.Check("T4:3.PRE", 2) is null, "test row writable, Min role 2: Maintenance may write T4:3.PRE");
        Check(pol.Check("T4:3.PRE", 1) is string lo && lo.Contains("role 2"), "Operator (1) is refused: " + pol.Check("T4:3.PRE", 1));
        Check(pol.Check("T4:3.ACC", 3) is string acc && acc.Contains(".ACC"), "T4:3.ACC refused even for Engineer");
        Check(pol.Check("T4:3/DN", 3) is not null, "T4:3/DN refused even for Engineer");
        var acc2 = new TagDef { Address = "T4:3.ACC", Name = "ACC", Writable = true, MinRole = 0, Type = "INT16", Source = "test" };
        var an = HardWriteGuard.NormalizeWritable(acc2, false);
        Check(an is not null && !acc2.Writable && an.Contains("read-only"), "Normalize turns writable off for .ACC: " + an);
        var i = new TagDef { Address = "I:1/0", Name = "IN", Writable = true, MinRole = 0, Type = "BOOL", Source = "test" };
        Check(HardWriteGuard.NormalizeWritable(i, false) is not null && !i.Writable, "Normalize turns writable off for an input");
        Check(!ep.Validate().HasErrors, "the copy with a writable T4:3.PRE test row validates");
    }

    // ------------------------------------------------------------------ Numeric Input
    static void Numeric(Action<bool, string> Check, string projectFolder, string root)
    {
        var folder = CopyProject(projectFolder, Path.Combine(root, "num"));
        var ep = EditableProject.Load(folder);
        var scr = ep.Screens.First(s => !s.IsPopup).Def;
        var o = new JsonObject { ["id"] = "niPre", ["type"] = "numericInput", ["x"] = 10, ["y"] = 10, ["w"] = 300, ["h"] = 56, ["tag"] = "::PLC.T4:3.PRE" };
        Check(NumericInputs.Is(o) && NumericInputs.Min(o) == 0 && NumericInputs.Max(o) == 32767 && NumericInputs.Confirm(o) && NumericInputs.MinRole(o) == 2,
            "Numeric Input defaults: Min 0, Max 32767, Confirm on, Min role 2 (Maintenance)");
        Check(NumericInputs.CheckRange(o, 0) is null && NumericInputs.CheckRange(o, 32767) is null && NumericInputs.CheckRange(o, 32768) is string oor && oor.Contains("0 to 32767") && NumericInputs.CheckRange(o, -1) is not null,
            "range: 0 and 32767 in, -1 and 32768 out");
        scr.Objects.Add(o);
        var v = ep.Validate();
        Check(!v.Errors.Any(e => e.Contains("niPre")), "a Numeric Input on T4:3.PRE validates with 0 errors while the T .PRE whitelist is on, even if the sample row is read-only (" + (v.Errors.FirstOrDefault(e => e.Contains("niPre")) ?? "ok") + ")");
        var savedPre = ep.Station.WritablePresets;
        ep.Station.WritablePresets = new List<string>();
        var vOff = ep.Validate();
        Check(vOff.Errors.Any(e => e.Contains("niPre") && (e.Contains("write whitelist") || e.Contains("not writable") || e.Contains("unchecked"))), "a Numeric Input on T4:3.PRE is refused when T .PRE is unchecked (" + vOff.Errors.FirstOrDefault(e => e.Contains("niPre")) + ")");
        ep.Station.WritablePresets = new List<string> { "C" };
        var oC = new JsonObject { ["id"] = "niCpre", ["type"] = "numericInput", ["x"] = 10, ["y"] = 80, ["w"] = 300, ["h"] = 56, ["tag"] = "::PLC.C5:3.PRE" };
        scr.Objects.Add(oC);
        // C is on, T is off: C5:3.PRE should be clean (aside from maybe missing writable), T still refused
        var vC = ep.Validate();
        Check(!vC.Errors.Any(e => e.Contains("niCpre")), "a Numeric Input on C5:3.PRE validates when C .PRE is checked (" + (vC.Errors.FirstOrDefault(e => e.Contains("niCpre")) ?? "ok") + ")");
        scr.Objects.Remove(oC);
        ep.Station.WritablePresets = savedPre;
        var row = ep.Tags.First(t => t.Address == "T4:3.PRE");
        row.Writable = true; row.MinRole = 2;
        v = ep.Validate();
        Check(!v.Errors.Any(e => e.Contains("niPre")), "with a writable test row it validates: " + string.Join(" | ", v.Errors.Where(e => e.Contains("niPre"))));
        o["max"] = 40000;
        Check(ep.Validate().Errors.Any(e => e.Contains("niPre") && e.Contains("0 to 32767")), "Max 40000 on a preset: error");
        o["max"] = 10; o["min"] = 20;
        Check(ep.Validate().Errors.Any(e => e.Contains("niPre") && e.Contains("above Max")), "Min above Max: error");
        o["min"] = 0; o["max"] = 32767;
        o["minRole"] = 1;
        Check(ep.Validate().Warnings.Any(w => w.Contains("niPre") && w.Contains("Min role")), "object Min role below the row's: warning");
        o["minRole"] = 2;
        o["tag"] = "::PLC.T4:3.ACC";
        Check(ep.Validate().Errors.Any(e => e.Contains("niPre") && e.Contains(".ACC")), "a Numeric Input on .ACC: error");
        o["tag"] = "::PLC.B3:0/5";
        Check(ep.Validate().Errors.Any(e => e.Contains("niPre")), "a Numeric Input on B3:0/5: error");
        o["tag"] = "::PLC.I:1.0";
        Check(ep.Validate().Errors.Any(e => e.Contains("niPre")), "a Numeric Input on an input word: error");
        o["tag"] = "";
        Check(ep.Validate().Errors.Any(e => e.Contains("niPre") && e.Contains("no Value tag")), "no tag: error");
        o["tag"] = "::PLC.T4:3.PRE";
        Check(ScreenTags.WriteTargets(o).Contains("::PLC.T4:3.PRE"), "the Numeric Input tag is a write target (find references, tag rename, use counts)");
        Check(ObjectBindings.Slots(o).Any(sl => sl.Where == "tag" && sl.Write), "the tag slot is a write slot");
        var saved = ProjectWriter.Save(ep, Path.Combine(root, "num-saved", "Sample-Station"), backupPrev: false);
        var re = EditableProject.Load(saved.Folder);
        var ro = re.Screens.First(s => s.Def.Id == scr.Id).Def.Objects.First(x => (string?)x["id"] == "niPre");
        Check(NumericInputs.Is(ro) && (string?)ro["tag"] == "::PLC.T4:3.PRE" && File.ReadAllText(Path.Combine(saved.Folder, "station.json")).Length > 0, "Save and reload keeps the Numeric Input");
        Check(ProjectFormat.UsesV2(re), "a project with a Numeric Input saves as jachmi-project/2");
    }

    // ------------------------------------------------------------------ #14 screen number report
    static void Report(Action<bool, string> Check, string projectFolder, string root)
    {
        var folder = CopyProject(projectFolder, Path.Combine(root, "rep"));
        var ep = EditableProject.Load(folder);
        Check(ep.Station.ReportScreen() == (false, ""), "default: report off, no target");
        ep.Station.SetReportScreen(true, "");
        Check(ep.Validate().Errors.Any(e => e.Contains("Enable is on") && e.Contains("no target")), "Enable on, no target: error");
        ep.Station.SetReportScreen(false, "N7:99");
        Check(ep.Validate().Errors.Any(e => e.Contains("report screen number to N7:99") && e.Contains("(Enable is off)")), "a bad target is still flagged while off");
        var row = new TagDef { Address = "N7:99", Name = "SCREEN_NO", Writable = true, MinRole = 0, Source = "test", Type = "INT16" };
        ep.Tags.Add(row);
        Check(!ep.Validate().Errors.Any(e => e.Contains("report screen number")), "off with a writable test N word: no error");
        ep.Station.SetReportScreen(true, "::PLC.N7:99");
        Check(!ep.Validate().Errors.Any(e => e.Contains("report screen number")) && ep.Station.ReportScreen() == (true, "::PLC.N7:99"), "on, bound to ::PLC.N7:99: no error");
        foreach (var t in new[] { "::PLC.B3:0/5", "::PLC.T4:3.PRE", "::PLC.I:1.0", "::PLC.N7:10" })
        {
            ep.Station.SetReportScreen(true, t);
            Check(ep.Validate().Errors.Any(e => e.Contains("report screen number to " + t)), $"report to {t}: error ({ep.Validate().Errors.FirstOrDefault(e => e.Contains("report screen number"))})");
        }
        var snap = new ProjectSnapshot(ep);
        ep.Station.SetReportScreen(true, "::PLC.N7:99");
        snap.Restore();
        Check(ep.Station.ReportScreen().Target == "::PLC.N7:10", "Undo restores the report setting");

        // save form
        ep.Station.SetReportScreen(true, "::PLC.N7:99");
        ProjectWriter.Save(ep, folder, backupPrev: false);
        var st = JsonNode.Parse(File.ReadAllText(Path.Combine(folder, "station.json")))!;
        Check(st["reportScreenNumber"]?["enabled"]?.GetValue<bool>() == true && (string?)st["reportScreenNumber"]?["target"] == "::PLC.N7:99" && st["reportScreenNumberTo"] is null,
            "saved as reportScreenNumber { enabled, target }, no 0.3.7 key");
        Check(EditableProject.Load(folder).Station.ReportScreen() == (true, "::PLC.N7:99"), "reload keeps it");

        // 0.3.7 file still loads
        st.AsObject().Remove("reportScreenNumber");
        st["reportScreenNumberTo"] = "N7:99";
        File.WriteAllText(Path.Combine(folder, "station.json"), st.ToJsonString(new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
        var old = EditableProject.Load(folder);
        Check(old.Station.ReportScreen() == (true, "N7:99"), "a 0.3.7 station.json with reportScreenNumberTo loads as enabled with that target");
        Check(!old.Validate().Errors.Any(e => e.Contains("report screen number")), "and still validates");
        ProjectWriter.Save(old, folder, backupPrev: false);
        Check(JsonNode.Parse(File.ReadAllText(Path.Combine(folder, "station.json")))!["reportScreenNumberTo"]?.GetValue<string>() == "N7:99", "saving without changing the setting keeps the 0.3.7 key as it was");
        old.Station.SetReportScreen(false, "N7:99");
        Check(old.Station.ReportScreenNumberTo is null && old.Station.ReportScreen() == (false, "N7:99"), "changing it writes the new form (off, target kept) and drops the old key");
        old.Station.SetReportScreen(false, "");
        Check(old.Station.ReportScreenNumber is null && old.Station.ReportScreenNumberTo is null, "off with no target removes both keys");

        // tag rename follows a ::Tags target
        var tdb = new TagDatabase { Tags = [] };
        Check(SystemTagCatalog.CheckReportTarget(old.ToStationProject(), new WritePolicy(old.ToStationProject()), "N7:99", out var canon, out _) is null && canon == "N7:99", "CheckReportTarget gives the canonical word");
        _ = tdb;
    }

    // ------------------------------------------------------------------ sample: nothing writable, report off
    static void OneA(Action<bool, string> Check, string projectFolder)
    {
        var p = StationProject.Open(projectFolder);
        var pre = p.Tags.Values.Where(t => PlcLinkOptions.IsPreset(SlcAddress.Parse(t.Address))).ToList();
        Check(pre.Count == 4 && pre.All(t => !t.Writable), $"no sample T/C preset row is writable in tags.json ({pre.Count} preset rows: {string.Join(", ", pre.Select(t => t.Address))})");
        Check(p.Station.ReportScreen() == (false, ""), "sample: screen number report is off, no word picked");
        Check(!p.Screens.Values.SelectMany(s => s.Objects).Any(NumericInputs.Is), "the sample has no Numeric Input");
        var pol = new WritePolicy(p);
        Check(pre.All(t => pol.Check(t.Address, 3) is null), "Engineer can write a sample preset while the T/C .PRE whitelist is on (tags.json rows stay read-only)");
        var saved = p.Station.WritablePresets;
        p.Station.WritablePresets = new List<string>();
        var polOff = new WritePolicy(p);
        Check(pre.All(t => polOff.Check(t.Address, 3) is string w && w.Contains("write whitelist")), "unchecking T and C refuses every sample preset");
        p.Station.WritablePresets = saved;
    }
}
