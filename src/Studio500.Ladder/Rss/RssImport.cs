// Copyright (c) Bartlow Enterprises. All rights reserved.
// Turn a read-only RssProject into Logic's program model (ET; complete read).
// Complete path: RssSlc writes the project as RSLogix 500's own .SLC and .EAS export text (byte for byte the same as
// RSLogix's exports of the 8 stations), and the program is built from that text by the .SLC import parser
// (SlcFormat.Parse, DocsLoader.LoadText). So ladder, rung comments, symbols, descriptions, data values, forces,
// function files, I/O configuration and processor type are all there, and Save As .s5l stores the same .SLC text an
// import of RSLogix's export would.
// Partial path (anything not proven, listed in Result.Missing): ladder and documentation only, as before. Each rung
// goes through the .SLC rung parser (SlcFormat.ParseRungText); a rung with any part not verified is shown with its
// reason; a rung whose instructions are not all known is shown as stored text only, so nothing is guessed.
using System.Text;

namespace Studio500.Ladder.Rss;

public static class RssImport
{
    public const string ReadOnlyBanner =
        "READ-ONLY: opened from an RSLogix 500 .RSS. The .RSS is never written. File > Save As writes a Studio 500 project (.s5l).";

    /// <summary>What was read, for the banner: everything, or the first thing that was not.</summary>
    public static string Coverage(Result r) => r.Complete
        ? "Everything was read (ladder, rung comments, symbols, descriptions, data values, forces, function files, I/O configuration, processor "
          + (r.Program.Processor ?? "") + "); Save As keeps all of it."
        : "Not read: " + r.Missing[0] + (r.Missing.Count > 1 ? " (and " + (r.Missing.Count - 1) + " more; see Notes)" : "")
          + ". Save As can keep the ladder and documentation only.";

    public static bool IsRssPath(string? path) => path is not null && path.EndsWith(".rss", StringComparison.OrdinalIgnoreCase) && !Directory.Exists(path);

    /// <summary>Missing: every reason the project is not complete (empty when Complete). Slc: the export text and
    /// what RssSlc read.</summary>
    public sealed record Result(LadderProgram Program, RssProject Project, int NotVerifiedRungs, int UnprovenAddresses, RssSlcResult Slc, IReadOnlyList<string> Missing)
    {
        public bool Complete => Missing.Count == 0;
    }

    public static Result Load(string path)
    {
        var proj = RssReader.Read(path);
        return Build(proj);
    }

    public static Result Build(RssProject proj)
    {
        var slc = RssSlc.Build(proj);
        var missing = slc.NotVerified.ToList();
        if (slc.Complete)
        {
            LadderProgram? p = null;
            try
            {
                p = SlcFormat.Parse(slc.SlcText!, proj.Path, DocsLoader.LoadText(slc.EasText, null));
                StatusFile.EnsureOfflineDefaults(p);
            }
            catch (Exception ex) when (ex is FormatException or KeyError or ArgumentException or InvalidOperationException or KeyNotFoundException)
            {
                missing.Add("the program is read and matches RSLogix's export, but Logic's ladder model cannot hold it (" + ex.Message + ")");
            }
            if (p is not null && InstructionSets.ProcessorOf(p) is not ("ML1100" or "ML1400"))
                missing.Add("the processor is " + (p.Processor ?? "not known") + "; Logic edits MicroLogix 1100 and 1400 projects only");
            if (p is not null && missing.Count == 0)
            {
                p.Source = proj.Path; p.SourceKind = ProgramSourceKind.Rss; p.Facts = proj.Facts;   // Compare (RssFacts), as on a partial read
                p.Notes.Insert(0, "Opened from " + Path.GetFileName(proj.Path) + " (RSLogix " + (proj.Version ?? "version not read") + ", sha256 " + proj.Sha256[..16]
                    + "...). Read in full: the .SLC and .EAS text Logic built from it is the form RSLogix 500 exports (checked byte for byte on the 8 station exports). The .RSS itself is never written; Save As writes a NEW .RSS or a .s5l.");
                foreach (var f in proj.Files) foreach (var rg in f.Rungs.Where(r => r.InsertedStart))
                    p.Notes.Add($"LAD {f.Number} rung {rg.Index} starts with byte 0x5A (an online-inserted rung); RSLogix exports it as a plain SOR, and so does Logic.");
                p.Notes.AddRange(proj.Notes);
                return new Result(p, proj, 0, 0, slc, missing);
            }
        }
        return Partial(proj, slc, missing);
    }

    static Result Partial(RssProject proj, RssSlcResult slc, List<string> missing)
    {
        var files = new List<ProgramFile>();
        int nv = 0;
        var names = new SortedDictionary<int, string>();
        foreach (var rf in proj.Files)
        {
            if (rf.Rungs.Count == 0 && rf.Type == 0) continue;   // files 0 and 1 (system, reserved): not in the .SLC either
            var rungs = new List<Rung>();
            foreach (var rg in rf.Rungs)
            {
                var reasons = rg.NotVerified.ToList();
                List<LadderElement> els = new();
                if (rg.BodyVerified)
                {
                    try { els = SlcFormat.ParseRungText(rg.Text); }
                    catch (Exception ex) when (ex is FormatException or KeyError or ArgumentException)
                    {
                        reasons.Add("an operand could not be read (" + ex.Message + ")");
                        els = new();
                    }
                }
                bool drawn = els.Count > 0 || rg.Text == "SOR EOR";
                if (!drawn) reasons.Add("rung as stored: " + rg.Text);
                var r = new Rung(rg.Index, els) { NotVerified = reasons.Count == 0 ? null : string.Join("; ", reasons) };
                if (r.NotVerified is not null) nv++;
                rungs.Add(r);
            }
            files.Add(new ProgramFile(rf.Number, rf.Name.Length > 0 ? rf.Name : null, rungs));
            if (rf.Name.Length > 0) names[rf.Number] = rf.Name;
        }
        var baseName = Path.GetFileNameWithoutExtension(proj.Path);
        var p = new LadderProgram(baseName, null, files, new Dictionary<string, DataFile>())
        {
            Source = proj.Path, SourceKind = ProgramSourceKind.Rss, Facts = proj.Facts,
        };
        foreach (var kv in names) { p.ProjectNames[kv.Key] = kv.Value; p.Docs.FileNames[kv.Key] = kv.Value; }

        // Rung titles and comments (MEM DATABASE), the same shape the .SLC parser gives.
        foreach (var ((f, rn), doc) in proj.RungDocs)
        {
            string title = doc.Title.Trim(), desc = doc.Description.Replace("\r\n", "\n").Trim();
            if (doc.AttachedToOutput) { p.OutputComments[(f, rn)] = (title, desc); continue; }
            if (desc.Length > 0) p.Docs.RungComments[(f, rn)] = desc;
            if (title.Length > 0) p.RungTitles[(f, rn)] = title;
        }
        p.ApplyDocs();
        foreach (var f in p.Files)
            foreach (var r in f.Rungs)
            {
                r.Title = p.RungTitles.TryGetValue((f.Number, r.Number), out var t) ? t : null;
                r.TitleAtLoad = r.Title; r.CommentAtLoad = r.Comment;
            }

        // Symbols and descriptions, as an .EAS import would give them.
        int unproven = 0;
        foreach (var a in proj.Addresses)
        {
            if (a.StoredAddress.StartsWith("DFILE:", StringComparison.Ordinal)) continue;   // data file descriptions: not in scope
            var key = RssReader.EasAddress(a.StoredAddress);
            if (key is null) { unproven++; continue; }
            if (!p.Docs.EasOrder.Contains(key)) p.Docs.EasOrder.Add(key);
            if (a.Symbol.Length > 0) p.Docs.Symbols[key] = a.Symbol;
            var d = a.Description.ToList();
            while (d.Count > 0 && d[^1].Length == 0) d.RemoveAt(d.Count - 1);
            if (d.Count > 0) p.Docs.Descriptions[key] = d;
        }
        p.Notes.Add("Opened read-only from " + Path.GetFileName(proj.Path) + " (RSLogix " + (proj.Version ?? "version not read") + ", sha256 " + proj.Sha256[..16] + "...).");
        p.Notes.Add("Not carried into Save As (data values, forces, function files, I/O configuration and processor type need every part below proven):");
        foreach (var m in missing) p.Notes.Add("- " + m);
        if (nv > 0) p.Notes.Add(nv + " rung(s) are marked NOT VERIFIED; the reason is shown on each rung.");
        if (unproven > 0) p.Notes.Add(unproven + " address record(s) use an address form not proven against an RSLogix export; they are not shown.");
        p.Notes.AddRange(proj.Notes);
        return new Result(p, proj, nv, unproven, slc, missing);
    }

    /// <summary>Plain-text summary for the status bar / message box.</summary>
    public static string Summary(Result r)
    {
        var sb = new StringBuilder();
        sb.Append(r.Program.Files.Count).Append(" program files, ").Append(r.Program.Files.Sum(f => f.Rungs.Count)).Append(" rungs, ")
          .Append(r.Program.Docs.Symbols.Count).Append(" symbols, ").Append(r.Program.Docs.Descriptions.Count).Append(" descriptions");
        if (r.NotVerifiedRungs > 0) sb.Append(", ").Append(r.NotVerifiedRungs).Append(" rung(s) NOT VERIFIED");
        sb.Append(r.Complete ? ", data values, I/O configuration and processor read" : ", ladder and documentation only (" + r.Missing.Count + " item(s) not read)");
        return sb.ToString();
    }
}
