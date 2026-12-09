using System.Text.Json.Nodes;
using Studio500.View.Comms;

/// <summary>screenops: 0.3.12.4 numbered screens, New / Rename / Renumber / Duplicate / Delete, generic New Project
/// without Red Rabbit, and D2 (retentive data never packed into a .s5r). Usage: Studio500.View.Tests screenops [projectFolder]</summary>
static class ScreenOpsTests
{
    public static void Run(Action<bool, string> Check, string projectFolder)
    {
        var root = Path.Combine(Path.GetTempPath(), "studio500-view-screenops-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(root);
        try
        {
            // ---- generic File > New Project: no RED RABBIT / rr / customer screens
            var np = NewProject.Create(new NewProjectOptions { Name = "GenericView", Location = root, Title = "GENERIC", EndpointHost = "127.0.0.1", EndpointPort = 44878 });
            var ids = np.Screens.Select(s => s.Def.Id).ToList();
            var titles = np.Screens.Select(s => s.Def.Title).ToList();
            Check(!ids.Contains("rr", StringComparer.OrdinalIgnoreCase) && !titles.Any(t => t.Contains("RED RABBIT", StringComparison.OrdinalIgnoreCase)),
                "generic New Project has no rr / RED RABBIT screen (" + string.Join(", ", ids) + ")");
            Check(!ids.Contains("jobs", StringComparer.OrdinalIgnoreCase), "generic New Project has no customer JOB SELECT screen");
            Check(ids.SequenceEqual(NewProject.StarterScreenIds) && ids.SequenceEqual(["main"]),
                "starter is one Main screen and no popups");
            Check(np.Station.NavBar.SequenceEqual(NewProject.StarterScreenIds) && !np.Station.NavBar.Contains("rr", StringComparer.OrdinalIgnoreCase),
                "generic nav bar has no Red Rabbit button: " + string.Join(",", np.Station.NavBar));
            Check(!np.Tags.Any(t => (t.Name ?? "").Contains("RED RABBIT", StringComparison.OrdinalIgnoreCase) || (t.Description ?? "").Contains("RED RABBIT", StringComparison.OrdinalIgnoreCase) || t.Address.StartsWith("T4:38", StringComparison.OrdinalIgnoreCase)),
                "generic New Project has no Red Rabbit tag boilerplate");
            Check(!np.Alarms.Any(a => (a.Id ?? "").Contains("rr", StringComparison.OrdinalIgnoreCase) || (a.Message ?? "").Contains("RED RABBIT", StringComparison.OrdinalIgnoreCase) || (a.Source ?? "").Contains("RED RABBIT", StringComparison.OrdinalIgnoreCase)),
                "generic New Project has no Red Rabbit alarm");
            Check(np.Screens.Count(s => !s.IsPopup) == 1 && np.Screens[0].Def.Number == 1 && np.Screens[0].Def.MinRole == 0,
                "generic starter is one screen numbered 1 with MinRole 0");
            Check(!np.Screens.Any(s => s.IsPopup), "generic New Project has no popups");
            Check(ScreenNumbering.Label(np.Screens.First(s => s.Def.Id == "main").Def) == "1 - Main", "Project Explorer label is '1 - Main'");

            // ---- New / Rename / Renumber / Duplicate / Delete + undo
            var next = ScreenNumbering.NextFree(np.Screens.Select(s => s.Def), np.Station.PlcScreenSelect);
            Check(next == 2, "next free screen number after Main (1) is 2");
            var created = ScreenOps.NewScreen(np, next, "JOB SELECT");
            Check(created.Def.Id == "job-select" && created.Def.Number == 2 && created.Def.Title == "JOB SELECT" && np.Dirty,
                "New Screen creates job-select as 2 - JOB SELECT and marks dirty");
            var taken = ScreenNumbering.Check(np.Screens.Select(s => s.Def), np.Station.PlcScreenSelect, 2);
            Check(taken is not null && taken.Contains("JOB SELECT"), "number 2 is now unique-refused: " + taken);
            ScreenOps.RenameRenumber(np, created.Def.Id, "JOB SELECT", 20);
            Check(created.Def.Number == 20 && created.Def.Id == "job-select", "Renumber to 20 keeps the id (nav / HomeScreen / buttons stay pointed at it)");
            var copy = ScreenOps.Duplicate(np, "main", "Main copy", 21);
            Check(copy.Def.Id != "main" && copy.Def.Number == 21 && copy.Def.Objects.Count == np.Screens.First(s => s.Def.Id == "main").Def.Objects.Count,
                "Duplicate copies Main under a new id and number 21");
            var beforeDel = new ScreenSetSnapshot(np);
            var delRefs = ScreenOps.Delete(np, copy.Def.Id);
            Check(!np.Screens.Any(s => s.Def.Id == copy.Def.Id), "Delete removes the duplicate screen");
            beforeDel.Restore();
            Check(np.Screens.Any(s => s.Def.Id == copy.Def.Id && s.Def.Number == 21), "Undo of Delete restores the screen (ScreenSetSnapshot)");
            var last = np.Screens.Where(s => !s.IsPopup).ToList();
            Exception? lastEx = null;
            try
            {
                var keep = last[0];
                foreach (var s in last.Skip(1).ToList()) ScreenOps.Delete(np, s.Def.Id);
                ScreenOps.Delete(np, keep.Def.Id);
            }
            catch (Exception ex) { lastEx = ex; }
            Check(lastEx is InvalidOperationException && lastEx.Message.Contains("at least one screen") && np.Screens.Count(s => !s.IsPopup) == 1,
                "the last base screen cannot be deleted: " + lastEx?.Message);

            // ---- Sample-Station: numbers from the N7:10 table stay lossless; rr is kept only there
            var src = Path.GetFullPath(projectFolder);
            var dest = Path.Combine(root, "Sample-Station");
            foreach (var f in Directory.GetFiles(src, "*", SearchOption.AllDirectories))
            {
                var to = Path.Combine(dest, Path.GetRelativePath(src, f));
                Directory.CreateDirectory(Path.GetDirectoryName(to)!);
                File.Copy(f, to);
            }
            if (File.Exists(src + ".hmi.json")) File.Copy(src + ".hmi.json", dest + ".hmi.json");
            var ep = EditableProject.Load(File.Exists(dest + ".hmi.json") ? dest + ".hmi.json" : dest);
            Check(ep.Screens.Any(s => s.Def.Id == "rr" && s.Def.Title.Contains("RED RABBIT", StringComparison.OrdinalIgnoreCase) && s.Def.Number == 16),
                "Sample-Station keeps its rr / RED RABBIT screen as number 16 (untouched)");
            var auto = ep.Screens.Where(s => !s.IsPopup).ToDictionary(s => s.Def.Id, s => s.Def.Number);
            Check(auto["overview"] == 1 && auto["production"] == 10 && auto["io"] == 11 && auto["jobs"] == 15 && auto["rr"] == 16,
                "load numbers Sample-Station from the N7:10 table or the next free integer");
            Check(ep.Station.PlcScreenSelect!.Map.All(kv => SystemTagCatalog.ScreenForNumber(ep.Screens.Select(s => s.Def), ep.Station.PlcScreenSelect, int.Parse(kv.Key)) == kv.Value),
                "every N7:10 row still selects its screen (lossless)");
            ScreenOps.RenameRenumber(ep, "rr", "RED RABBIT", 30);
            Check(ep.Screens.First(s => s.Def.Id == "rr").Def.Number == 30, "renumber rr 16 -> 30");
            // 30 is already an N7:10 row for rr (VERIFY 2 in the sample), so that row stays and 16 stays too (lossless).
            Check(ep.Station.PlcScreenSelect.Map["30"] == "rr" && ep.Station.PlcScreenSelect.Map["16"] == "rr",
                "when 30 already maps to rr, both PLC screen select rows stay");
            ScreenOps.RenameRenumber(ep, "rr", "RED RABBIT", 40);
            Check(ep.Screens.First(s => s.Def.Id == "rr").Def.Number == 40 && ep.Station.PlcScreenSelect.Map["40"] == "rr" && !ep.Station.PlcScreenSelect.Map.ContainsKey("30") && ep.Station.PlcScreenSelect.Map["16"] == "rr",
                "renumber 30 -> 40 (free) moves the 30 row to 40 and keeps the other rr rows");
            Check(SystemTagCatalog.ScreenForNumber(ep.Screens.Select(s => s.Def), ep.Station.PlcScreenSelect, 40) == "rr",
                "ScreenForNumber 40 is rr (own Number, then the map)");

            // ---- D2: Compile Runtime of a project with a retentive HMI tag never packs retentive runtime data
            var d2 = NewProject.Create(new NewProjectOptions { Name = "RetHold", Location = Path.Combine(root, "d2"), Title = "RETHOLD", EndpointHost = "127.0.0.1", EndpointPort = 44878 });
            d2.TagDb ??= new TagDatabase();
            d2.TagDb.Tags.Add(new TagDbTag { Name = "HoldCount", DataType = "DINT", Access = "ReadWrite", Retentive = true, InitialValue = JsonValue.Create(42) });
            var d2dir = Path.Combine(root, "d2", "View");
            Directory.CreateDirectory(d2dir);
            var s5v = Path.Combine(d2dir, "RetHold.s5v");
            ViewFile.SaveS5v(d2, s5v);
            // plant a retentive.json next to the project and a runtime-looking snapshot, to prove Compile does not pick them up
            File.WriteAllText(Path.Combine(Path.GetDirectoryName(s5v)!, "retentive.json"), "{\"values\":{\"HoldCount\":99}}");
            File.WriteAllText(Path.Combine(Path.GetDirectoryName(s5v)!, "retentive-RETHOLD.json"), "{\"values\":{\"HoldCount\":99}}");
            var s5r = Path.Combine(d2dir, "Runtime", "RetHold.s5r");
            var cr = ViewFile.Compile(s5v, s5r, "0.3.12.4+test");
            var pay = S5Bin.Read(cr.Path);
            var names = pay.Files.Select(f => f.Name).ToList();
            Check(!names.Any(n => n.Contains("retentive", StringComparison.OrdinalIgnoreCase)),
                "D2: the .s5r entries do not include a retentive data file (" + string.Join(", ", names) + ")");
            var beside = Directory.GetFileSystemEntries(Path.GetDirectoryName(cr.Path)!);
            Check(!beside.Any(n => Path.GetFileName(n).Contains("retentive", StringComparison.OrdinalIgnoreCase)),
                "D2: Compile does not write a retentive file beside the .s5r");
            Check(names.Contains(ViewFile.RuntimeEntry) && !names.Any(n => n.Contains("values", StringComparison.OrdinalIgnoreCase) && n != ViewFile.RuntimeEntry),
                "D2: only runtime.json is added; no runtime value snapshot is packed");
            // the planted files next to the .s5v are still only there, not inside the container
            var packed = names.Select(n => n.Replace('\\', '/')).ToHashSet(StringComparer.OrdinalIgnoreCase);
            Check(!packed.Contains("retentive.json") && !packed.Contains("retentive-RETHOLD.json"), "D2: planted retentive.json beside the .s5v was not packed");
        }
        finally
        {
            try { Directory.Delete(root, true); } catch { }
        }
    }
}
