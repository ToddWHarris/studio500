using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Studio500.View.Comms;

/// <summary>tagdb: Phase 2 Tag Database (create from tags.json, rename with references, address change, delete, find
/// references, CSV import and export, retentive HMI tag store). No PLC. Usage: Studio500.View.Tests tagdb [projectFolder]</summary>
static class TagDbTests
{
    static string CopySample(string projectFolder)
    {
        var root = Path.Combine(Path.GetTempPath(), "studio500-view-tagdb-" + Guid.NewGuid().ToString("N")[..8]);
        var src = Path.GetFullPath(projectFolder);
        void CopyDir(string from, string to)
        {
            Directory.CreateDirectory(to);
            foreach (var f in Directory.GetFiles(from)) File.Copy(f, Path.Combine(to, Path.GetFileName(f)));
            foreach (var d in Directory.GetDirectories(from)) CopyDir(d, Path.Combine(to, Path.GetFileName(d)));
        }
        CopyDir(src, Path.Combine(root, Path.GetFileName(src)));
        if (File.Exists(src + ".hmi.json")) File.Copy(src + ".hmi.json", Path.Combine(root, Path.GetFileName(src) + ".hmi.json"));
        return Path.Combine(root, Path.GetFileName(src));
    }

    static string Hash(string dir) => Convert.ToHexString(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(string.Join("|",
        Directory.GetFiles(dir).OrderBy(f => f, StringComparer.Ordinal).Select(f => Path.GetFileName(f) + ":" + Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(f)))))))) ;

    public static void Run(Action<bool, string> Check, string projectFolder)
    {
        var folder = CopySample(projectFolder);
        try
        {
            var ep = EditableProject.Load(folder);
            ProjectWriter.Save(ep, folder, backupPrev: false);
            var screensBefore = Hash(Path.Combine(folder, "screens"));
            var popupsBefore = Hash(Path.Combine(folder, "popups"));
            ep = EditableProject.Load(folder);
            var distinct = ep.Tags.Select(t => SlcAddress.Parse(t.Address).Canonical).Distinct().Count();

            // ---- create from tags.json ----
            var (added, skipped) = TagDbOps.CreateFromTagsJson(ep);
            Check(added == distinct && skipped == ep.Tags.Count - distinct, $"Create from tags.json: {added} tags for {distinct} distinct addresses ({skipped} skipped)");
            var db = ep.TagDb!;
            Check(db.Tags.All(t => db.CheckName(t.Name, t) is null), "every created name is valid and unique");
            Check(db.Tags.Select(t => t.Name.ToUpperInvariant()).Distinct().Count() == db.Tags.Count, "names unique ignoring case");
            bool accessOk = true, roleOk = true;
            foreach (var t in db.Tags)
            {
                var row = ep.Tags.First(r => SlcAddress.Parse(r.Address).Canonical == t.PlcAddress);
                var plcAddr = SlcAddress.Parse(t.PlcAddress!);
                bool rw = !HardWriteGuard.IsNeverWrite(ep.Station, t.PlcAddress!) && (row.Writable || PlcLinkOptions.DefaultTagWritable(plcAddr));
                if (t.IsReadWrite != rw) { accessOk = false; Console.WriteLine($"  access {t.Name} {t.PlcAddress} {t.Access} row.Writable={row.Writable}"); }
                if (t.MinRole != WidgetSecurity.NewItemMinRole) roleOk = false;
            }
            Check(accessOk, "Access is Read/Write where tags.json is writable or the address is a T/C .PRE, and the address is not on the hard guard");
            Check(roleOk, "Create from tags.json defaults new Tag Database tags to MinRole 0 (None)");
            foreach (var g in new[] { "B3:0/5", "B3:0/11", "B3:0/12" })
                Check(db.ForAddress(g).All(t => !t.IsReadWrite), $"tags on {g} (if any) are Read only");
            Check(db.Tags.Where(t => t.PlcAddress!.StartsWith("I:")).All(t => t.Folder == "Inputs") && db.Tags.Where(t => t.PlcAddress!.StartsWith("B3:")).All(t => t.Folder == "B3"), "folders by data file (Inputs, B3, ...)");
            var again = TagDbOps.CreateFromTagsJson(ep);
            Check(again.Added == 0, "running it again adds nothing");
            var v1 = ep.Validate();
            foreach (var e in v1.Errors) Console.WriteLine("  err: " + e);
            Check(!v1.HasErrors, "project with the created Tag Database validates");
            ProjectWriter.Save(ep, folder, backupPrev: false);
            Check(Hash(Path.Combine(folder, "screens")) == screensBefore && Hash(Path.Combine(folder, "popups")) == popupsBefore, "screens and popups are not rewritten (default 1: keep the sample screens direct)");
            Check(File.Exists(Path.Combine(folder, "tags.json")), "tags.json is kept (write policy)");
            Check((string?)JsonNode.Parse(File.ReadAllText(folder + ".hmi.json"))!["format"] == "jachmi-project/2", "format 2 with a Tag Database");
            var reopened = EditableProject.Load(folder);
            Check(reopened.TagDb?.Tags.Count == added, "tagdb.json reloads with every tag");

            // ---- rename ----
            ep = reopened; db = ep.TagDb!;
            var scr = ep.Screens.First(s => !s.IsPopup && s.Def.Objects.Any(o => o["tag"] is JsonValue));
            var obj = scr.Def.Objects.First(o => o["tag"] is JsonValue);
            var addr = SlcAddress.Parse((string)obj["tag"]!).Canonical;
            var tag = db.ForAddress(addr).First();
            TagRefactor.ConvertToTag(ep, addr, tag.Name, new ScopeTarget(RefScope.Project));
            var expr = new JsonObject { ["id"] = "rn1", ["type"] = "text", ["x"] = 0, ["y"] = 0, ["w"] = 10, ["h"] = 10, ["bindings"] = new JsonObject { ["Text"] = $"\"::Tags.{tag.Name}\" + ::Tags.{tag.Name}.@Description + iif(::Tags.{tag.Name}, \"1\", \"0\")" } };
            scr.Def.Objects.Add(expr);
            var alarm = new AlarmDef { Id = "RNTEST", Trigger = $"::Tags.{tag.Name} && 1", Condition = "true", Priority = 3, Message = "rename test", Source = "test" };
            ep.Alarms.Add(alarm);
            var refsBefore = TagDbOps.FindReferences(ep, tag.Name);
            Check(refsBefore.Any(r => r.StartsWith("alarm RNTEST")) && refsBefore.Any(r => r.Contains("/ rn1 ")), $"Find references lists screens and alarms ({refsBefore.Count})");
            int uses = TagRefactor.CountTagUses(ep, tag.Name);
            var oldName = tag.Name;
            var snap = new ProjectSnapshot(ep);
            int n = TagDbOps.Rename(ep, oldName, "RENAMED_TAG");
            Check(n == uses, $"Rename changed {n} references (= {uses} uses)");
            Check(TagRefactor.CountTagUses(ep, oldName) == 0 && TagRefactor.CountTagUses(ep, "RENAMED_TAG") == uses, "no references to the old name remain");
            Check((string)expr["bindings"]!["Text"]! == $"\"::Tags.{oldName}\" + ::Tags.RENAMED_TAG.@Description + iif(::Tags.RENAMED_TAG, \"1\", \"0\")", "Rename keeps string literals and .@ properties");
            Check(alarm.Trigger == "::Tags.RENAMED_TAG && 1", "Rename updates alarm triggers");
            Check((string?)obj["tag"] == "::Tags.RENAMED_TAG", "Rename updates the 0.3.x tag key");
            snap.Restore();
            Check(ep.TagDb!.Find(oldName) is not null && (string?)obj["tag"] == "::Tags." + oldName && alarm.Trigger.Contains(oldName), "Undo (snapshot) restores the name and every reference");
            db = ep.TagDb!; tag = db.Find(oldName)!;
            foreach (var bad in new[] { "", "1X", "has space", "Tags", "PLC", "LocalThing", new string('A', 41) })
            {
                try { TagDbOps.Rename(ep, oldName, bad); Check(false, $"rename to \"{bad}\" should be refused"); }
                catch (InvalidOperationException e) { Check(true, $"rename to \"{bad}\" refused: {e.Message}"); }
            }
            var other = db.Tags.First(t => t != tag);
            try { TagDbOps.Rename(ep, oldName, other.Name.ToLowerInvariant()); Check(false, "rename onto another tag's name (any case) should be refused"); }
            catch (InvalidOperationException e) { Check(true, "rename onto an existing name refused: " + e.Message); }
            Check(TagDbOps.Rename(ep, oldName, oldName.ToLowerInvariant()) == uses && db.Find(oldName.ToLowerInvariant())!.Name == oldName.ToLowerInvariant(), "a case-only rename is allowed");
            TagDbOps.Rename(ep, oldName.ToLowerInvariant(), oldName);

            // ---- address change reaches every screen ----
            var newAddr = ep.Tags.Select(r => SlcAddress.Parse(r.Address).Canonical).First(a => a != addr && TagDatabase.TypeForAddress(a) == tag.DataType && !HardWriteGuard.IsNeverWrite(ep.Station, a));
            var notes = TagDbOps.SetAddress(ep, tag, newAddr);
            var ctx = new BindingContext(ep.ToStationProject());
            Check(ctx.SingleAddress((string)obj["tag"]!) == newAddr, $"after the address change, the screen object reads {newAddr} (no screen edit)");
            Check(ctx.PlcAddresses((string)expr["bindings"]!["Text"]!).Contains(newAddr), "expressions follow the new address too (poll list)");
            Check(notes.Any(x => x.Contains("now read")), "SetAddress reports the references that follow: " + string.Join(" ", notes));
            tag.Access = "ReadWrite";
            notes = TagDbOps.SetAddress(ep, tag, "B3:0/5");
            Check(!tag.IsReadWrite && notes.Any(x => x.Contains("never-write list")), "moving a Read/Write tag onto B3:0/5 makes it Read only");
            var hmi = new TagDbTag { Name = "HMI_RET", DataType = "INT", Access = "ReadWrite", Retentive = true, InitialValue = JsonValue.Create(4) };
            db.Tags.Add(hmi);
            notes = TagDbOps.SetAddress(ep, hmi, "N7:0");
            Check(hmi.IsPlc && !hmi.Retentive && hmi.InitialValue is null && hmi.DataType == "INT", "an HMI tag given an address stops being retentive and drops its initial value");
            TagDbOps.SetAddress(ep, hmi, null);
            Check(!hmi.IsPlc, "clearing the address makes an HMI tag");
            TagDbOps.SetAddress(ep, tag, addr);

            // ---- delete ----
            Check(TagDbOps.Delete(ep, tag.Name) is string inUse && inUse.Contains("used in"), "delete refused while referenced");
            ep.Alarms.Remove(alarm); scr.Def.Objects.Remove(expr);
            TagRefactor.UseDirectAddress(ep, tag.Name, new ScopeTarget(RefScope.Project));
            Check(TagDbOps.Delete(ep, tag.Name) is null && db.Find(tag.Name) is null, "delete allowed once nothing uses it");
            Check(TagDbOps.Delete(ep, "NO_SUCH_TAG") is not null, "deleting an unknown tag reports it");

            // ---- CSV ----
            db.Tags.Add(new TagDbTag { Name = "CSV_HMI", Folder = "HMI", DataType = "REAL", Access = "ReadWrite", InitialValue = JsonValue.Create(1.5), Retentive = true, Description = "has, comma and \"quotes\"\nand a newline", Units = "mm", Min = 0, Max = 10, Note = "'quoted' note", State0 = "-OFF-", State1 = "+5" });
            db.Tags.Add(new TagDbTag { Name = "CSV_FORMULA", DataType = "STRING", Access = "ReadOnly", Description = "=SUM(A1:A2)", InitialValue = JsonValue.Create("-x") });
            var csv = TagDbOps.ExportCsv(db);
            Check(csv.Split('\n')[0].TrimEnd('\r') == string.Join(",", TagDbOps.CsvColumns), "CSV header");
            Check(csv.Contains("'=SUM(A1:A2)") && csv.Contains("'-x"), "cells starting with = or - are prefixed with ' so a spreadsheet does not run them");
            Check(csv.Contains("''quoted' note") && csv.Contains("'-OFF-") && csv.Contains(",+5,"), "a cell that starts with ' gets one more; a plain number such as +5 is left alone");
            var fresh = EditableProject.Load(folder);
            fresh.TagDb = null;
            var prev = TagDbOps.PreviewCsv(fresh, csv);
            Check(prev.All(r => r.Action == "Add"), $"import into an empty Tag Database: every row Add ({prev.Count(r => r.Action == "Add")})");
            TagDbOps.ApplyCsv(fresh, prev);
            string J(TagDatabase d) => System.Text.Json.JsonSerializer.Serialize(d.Tags.OrderBy(t => t.Name, StringComparer.Ordinal), StationProject.Json);
            Check(J(fresh.TagDb!) == J(db), "CSV export then import gives the identical tags (quotes, commas, newlines, formulas, numbers)");
            var prev2 = TagDbOps.PreviewCsv(fresh, csv);
            Check(prev2.All(r => r.Action == "Unchanged"), "re-importing the same file: every row Unchanged");
            var badCsv = "Name,PlcAddress,Access,DataType,MinRole,InitialValue,Min,Max,Colour\n" +
                "1BAD,,,,,,,,\n" +
                "DUP,,,,,,,,\n" +
                "DUP,,,,,,,,\n" +
                "BADADDR,Z9:0,,,,,,,\n" +
                "GUARD5,B3:0/5,ReadWrite,,,,,,\n" +
                "TYPEMIS,N7:0,,BOOL,,,,,\n" +
                "ROLE9,,,,9,,,,\n" +
                "INITBAD,,,INT,,abc,,,\n" +
                "MINMAX,,,INT,,,5,1,\n" +
                "GOOD_NEW,,ReadWrite,INT,1,7,0,10,\n" +
                $"{db.Tags.First(t => t.IsPlc).Name},,,,,,,,\n";
            var p3 = TagDbOps.PreviewCsv(fresh, badCsv);
            string A(string name) => p3.Where(r => r.Name == name).Select(r => r.Action).LastOrDefault() ?? "";
            foreach (var nm in new[] { "1BAD", "BADADDR", "GUARD5", "TYPEMIS", "ROLE9", "INITBAD", "MINMAX" })
                Check(A(nm) == "Error", $"CSV {nm}: Error ({p3.FirstOrDefault(r => r.Name == nm)?.Message})");
            Check(p3.Count(r => r.Name == "DUP" && r.Action == "Error") == 1, "CSV duplicate name in the file: second one is an Error");
            Check(A("GOOD_NEW") == "Add", "CSV good new HMI row: Add");
            Check(p3.Any(r => r.Action == "Warning" && r.Message!.Contains("Colour")), "CSV unknown column: warning");
            var plcName = db.Tags.First(t => t.IsPlc).Name;
            Check(A(plcName) == "Update", "CSV row naming an existing tag with blank PlcAddress: Update (turns it into an HMI tag)");
            var before = fresh.TagDb!.Tags.Count;
            var (ca, cu) = TagDbOps.ApplyCsv(fresh, p3);
            Check(ca == 2 && fresh.TagDb.Tags.Count == before + 2 && fresh.TagDb.Find("GOOD_NEW")?.InitialValue?.GetValue<double>() == 7, $"apply imports only the valid rows ({ca} new, {cu} changed)");
            Check(fresh.TagDb.Find("GUARD5") is null, "the guarded Read/Write row was not imported");
            Check(TagDbOps.PreviewCsv(fresh, "").Single().Action == "Error" && TagDbOps.PreviewCsv(fresh, "Address\nN7:0\n").Single().Action == "Error", "empty file and missing Name column are errors");
        }
        finally { try { Directory.Delete(Path.GetDirectoryName(folder)!, true); } catch { } }

        Retentive(Check);
    }

    static void Retentive(Action<bool, string> Check)
    {
        var dir = Path.Combine(Path.GetTempPath(), "studio500-view-ret-" + Guid.NewGuid().ToString("N")[..8]);
        try
        {
            var db = new TagDatabase
            {
                Tags =
                [
                    new() { Name = "SP", DataType = "INT", Access = "ReadWrite", Retentive = true, InitialValue = JsonValue.Create(5), Min = 0, Max = 100 },
                    new() { Name = "FLAG", DataType = "BOOL", Access = "ReadWrite", InitialValue = JsonValue.Create(false) },
                    new() { Name = "NAME", DataType = "STRING", Access = "ReadWrite", Retentive = true, InitialValue = JsonValue.Create("A") },
                    new() { Name = "PLC", PlcAddress = "N7:0", DataType = "INT", Retentive = true },
                ],
            };
            var path = RetentiveHmiTagStore.PathFor("Sample-Station", dir);
            Check(path == Path.Combine(dir, "retentive-Sample-Station.json"), "retentive file per station: " + path);
            Check(RetentiveHmiTagStore.PathFor("a/../b c", dir).EndsWith("retentive-a____b_c.json"), "station id is made safe for a file name");
            Check(!RetentiveHmiTagStore.DefaultDir().Contains("/projects/"), "default folder is outside the project: " + RetentiveHmiTagStore.DefaultDir());
            var s = new RetentiveHmiTagStore(db, path);
            Check(!File.Exists(path), "no file until a retentive value changes");
            Check(s.Set("FLAG", true) is null && !File.Exists(path), "a non-retentive HMI tag does not write the file");
            Check(s.Set("SP", 7) is null && File.Exists(path) && s.Writes == 1, "first retentive change writes at once");
            s.Set("SP", 8); s.Set("SP", 9); s.Set("NAME", "hello");
            Check(s.Writes == 1, "more changes within a second wait (at most one write a second)");
            Thread.Sleep(1400);
            Check(s.Writes == 2, "the pending changes are written once after the second");
            var j = JsonNode.Parse(File.ReadAllText(path))!;
            Check((double)j["values"]!["SP"]! == 9 && (string)j["values"]!["NAME"]! == "hello" && j["values"]!["FLAG"] is null && j["values"]!["PLC"] is null, "file holds the retentive HMI tags only (SP 9, NAME hello)");
            Check(!File.Exists(path + ".tmp"), "no temp file left (written to .tmp, then renamed)");
            Check(s.Set("SP", 500) is not null, "out-of-range value refused (not saved)");
            s.Dispose();
            var s2 = new RetentiveHmiTagStore(db, path);
            Check(s2.TryGet("SP", out var sp) && sp is short x && x == 9, "a restart loads SP = 9");
            Check(s2.TryGet("NAME", out var nm) && nm as string == "hello", "a restart loads NAME = hello");
            Check(s2.TryGet("FLAG", out var fl) && fl is false, "a non-retentive tag starts from its initial value");
            s2.Dispose();
            db.Find("SP")!.Max = 5;
            var s3 = new RetentiveHmiTagStore(db, path);
            Check(s3.TryGet("SP", out var sp3) && sp3 is short y && y == 5 && s3.LoadNotes.Any(n => n.Contains("outside Min/Max")), "a saved value outside the new Min/Max is ignored (initial value used)");
            s3.Dispose();
            db.Find("SP")!.Max = 100;
            db.Find("SP")!.DataType = "BOOL";
            File.WriteAllText(path, "{\"values\":{\"SP\":\"not a bool\",\"GONE\":3,\"NAME\":\"kept\"}}");
            var s4 = new RetentiveHmiTagStore(db, path);
            Check(s4.TryGet("SP", out var sp4) && sp4 is bool && s4.LoadNotes.Any(n => n.Contains("does not fit")), "a saved value that no longer fits the type is ignored");
            Check(s4.LoadNotes.Any(n => n.StartsWith("GONE")), "a saved value for a tag that is gone is ignored");
            Check(s4.TryGet("NAME", out var nm4) && nm4 as string == "kept", "other saved values still load");
            s4.ResetValues();
            Check(!File.Exists(path) && s4.TryGet("NAME", out var nm5) && nm5 as string == "A", "Reset retentive values deletes the file and goes back to the initial values");
            File.WriteAllText(path, "{ not json");
            var s5 = new RetentiveHmiTagStore(db, path);
            Check(s5.LoadNotes.Any(n => n.Contains("unreadable")) && s5.TryGet("NAME", out var nm6) && nm6 as string == "A", "an unreadable file falls back to the initial values");
            s5.Dispose();
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }
}
