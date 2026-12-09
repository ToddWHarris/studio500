// Copyright (c) Bartlow Enterprises. All rights reserved.
// Write a NEW RSLogix 500 .RSS from an .RSS Logic read in full plus the edits made in Logic (
// ET, step 2). The source .RSS is the template: every section Logic did not change is copied as it is (same bytes),
// and only the changed sections are written again, so a file with no edits is the source byte for byte.
//
// What can be written (each one proven on the box, see Verify RssWriteChecks):
// - rung titles and rung descriptions (change, clear, or add one to a rung that has none),
// - the text of a description attached to an output (change only),
// - address symbols and the five description lines (change, clear, or add for an address form proven against an
//   RSLogix .EAS export).
// They live in MEM DATABASE (MemDatabase, decoded in full) and, for a new rung description, in the rung's trailer in
// PROGRAM FILES (the record id). Changed sections are packed with ZlibDeflate, which gives the same bytes as the zlib
// RSLogix uses, and put back with CompoundFileEditor.
// Anything else that differs from the source (ladder logic, rungs added, removed or moved, data values, forces, I/O
// configuration, processor, program file names or descriptions, data file names) is refused with a plain list, so
// nothing is dropped without the person knowing; Save As .s5l keeps all of it.
// Before returning, the new bytes are read again with RssReader / RssImport and must give the edited project exactly;
// otherwise nothing is returned.
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Studio500.Ladder.Rss;

/// <summary>Writing the .RSS was refused; the message says why in plain words. Nothing was written.</summary>
public sealed class RssWriteRefused(string message) : InvalidOperationException(message);

public static class RssWriter
{
    public sealed record Output(byte[] Bytes, IReadOnlyList<string> Changes, IReadOnlyList<string> SectionsWritten);

    const string NL = "\r\n";
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    /// <summary>Plain list of what Logic cannot write to an .RSS yet; empty when Write will succeed (apart from the
    /// read-back check).</summary>
    public static List<string> Unsupported(byte[] template, string templatePath, LadderProgram edited)
    {
        try { Plan(template, templatePath, edited, out _); return new List<string>(); }
        catch (RssWriteRefused ex) { return ex.Message.Split('\n').Where(l => l.StartsWith("- ", StringComparison.Ordinal)).Select(l => l[2..]).DefaultIfEmpty(ex.Message).ToList(); }
    }

    public static Output Write(byte[] template, string templatePath, LadderProgram edited)
    {
        var plan = Plan(template, templatePath, edited, out var changes);
        var bytes = plan.Bytes;
        // Read back: the new file must give the edited project, and still be read in full.
        RssImport.Result back;
        try { back = RssImport.Build(RssReader.Read(bytes, templatePath)); }
        catch (RssFormatException ex) { throw new RssWriteRefused("Internal check failed: the new .RSS could not be read back (" + ex.Message + "). Nothing was written."); }
        if (!back.Complete) throw new RssWriteRefused("Internal check failed: the new .RSS reads back incomplete (" + back.Missing[0] + "). Nothing was written.");
        var a = Canon(edited); var b = Canon(back.Program);
        if (a != b) throw new RssWriteRefused("Internal check failed: the new .RSS does not read back as the edited project (" + FirstDiff(a, b) + "). Nothing was written.");
        return new Output(bytes, changes, plan.SectionsWritten);
    }

    /// <summary>Every section unpacked and packed again, MEM DATABASE decoded and encoded again, and the compound file
    /// written back from its tables, with no edit. For the proof that each writer gives the source bytes.</summary>
    public static byte[] Rebuild(byte[] template)
    {
        var cf = new CompoundFile(template);
        var ed = new CompoundFileEditor(template);
        foreach (var (name, raw) in cf.Streams)
        {
            if (!name.EndsWith("/ObjectData", StringComparison.Ordinal)) continue;
            var sec = name[..^"/ObjectData".Length];
            var plain = RssReader.Unpack(raw, sec);
            if (sec == "MEM DATABASE") plain = MemDatabase.Parse(plain).Serialize();
            ed.Replace(name, Pack(raw, plain), keepSlack: true);
        }
        return ed.ToBytes();
    }

    /// <summary>ObjectData: u32 kind (0 raw, 2 zlib), u32 16, u32 stored length, u32 unpacked length, payload. The
    /// kind of the source section is kept.</summary>
    public static byte[] Pack(byte[] originalRaw, byte[] plain)
    {
        uint kind = BitConverter.ToUInt32(originalRaw, 0);
        var payload = kind == 2 ? ZlibDeflate.Compress(plain) : kind == 0 ? plain : throw new RssFormatException("Section packing kind " + kind + " is not known.");
        var o = new byte[16 + payload.Length];
        BitConverter.TryWriteBytes(o.AsSpan(0), kind);
        BitConverter.TryWriteBytes(o.AsSpan(4), 16u);
        BitConverter.TryWriteBytes(o.AsSpan(8), (uint)payload.Length);
        BitConverter.TryWriteBytes(o.AsSpan(12), (uint)plain.Length);
        payload.CopyTo(o, 16);
        return o;
    }

    sealed record PlanResult(byte[] Bytes, List<string> SectionsWritten);

    static string N(string? s) => string.Join("\n", (s ?? "").Replace("\r\n", "\n").Replace('\r', '\n').Trim().Split('\n').Select(l => l.TrimEnd()));

    static PlanResult Plan(byte[] template, string templatePath, LadderProgram edited, out List<string> changes)
    {
        changes = new List<string>();
        var proj = RssReader.Read(template, templatePath);
        var res = RssImport.Build(proj);
        if (!res.Complete)
            throw new RssWriteRefused("Studio 500 writes an .RSS only for a project it read in full. Not read in this one:\n"
                + string.Join("\n", res.Missing.Select(m => "- " + m)) + "\nUse File > Save As .s5l, which keeps the ladder and documentation.");
        var bas = res.Program;
        var refuse = new List<string>();

        // ---- everything except documentation must be exactly as read ----
        var s0 = SlcSections.Split(res.Slc.SlcText!).Where(s => !s.Key.StartsWith("LADDER ", StringComparison.Ordinal)).ToList();
        var s1 = SlcSections.Split(SlcFormat.Write(edited)).Where(s => !s.Key.StartsWith("LADDER ", StringComparison.Ordinal)).ToList();
        var d0 = s0.ToDictionary(s => s.Key, s => s.Text); var d1 = s1.ToDictionary(s => s.Key, s => s.Text);
        foreach (var k in d0.Keys.Union(d1.Keys))
        {
            if (d0.TryGetValue(k, out var t0) && d1.TryGetValue(k, out var t1) && t0 == t1) continue;
            refuse.Add(k == "HEAD" ? "the processor, I/O configuration, project name or program file names changed"
                : !d0.ContainsKey(k) ? k + " was added" : !d1.ContainsKey(k) ? k + " was removed" : k + " changed (" + (k.StartsWith("FORCE", StringComparison.Ordinal) ? "forces" : "data values") + ")");
        }
        var f0 = bas.Files.Select(f => f.Number).ToList(); var f1 = edited.Files.Select(f => f.Number).ToList();
        if (!f0.SequenceEqual(f1)) refuse.Add("program files were added or removed");
        foreach (var f in edited.Files)
        {
            var g = bas.FindFile(f.Number);
            if (g is null) continue;
            if ((f.Name ?? "") != (g.Name ?? "")) refuse.Add($"the name of program file {f.Number} changed");
            if (f.Rungs.Count != g.Rungs.Count) { refuse.Add($"LAD {f.Number}: rungs were added or removed ({g.Rungs.Count} to {f.Rungs.Count})"); continue; }
            for (int k = 0; k < f.Rungs.Count; k++)
                if (Studio500.Ladder.Canon.RungMnemonic(f.Rungs[k], edited) != Studio500.Ladder.Canon.RungMnemonic(g.Rungs[k], bas)) refuse.Add($"LAD {f.Number} rung {k}: the ladder logic changed");
        }
        static bool FileLevel(string k) => k.StartsWith("DFILE:", StringComparison.Ordinal) || k.StartsWith("PFILE:", StringComparison.Ordinal);
        foreach (var k in bas.Docs.Symbols.Keys.Concat(bas.Docs.Descriptions.Keys).Concat(edited.Docs.Symbols.Keys).Concat(edited.Docs.Descriptions.Keys).Where(FileLevel).Distinct())
            if (bas.Docs.Symbols.GetValueOrDefault(k) != edited.Docs.Symbols.GetValueOrDefault(k) || !Lines(bas, k).SequenceEqual(Lines(edited, k)))
                refuse.Add((k.StartsWith("DFILE", StringComparison.Ordinal) ? "the data file name " : "the program file description ") + k + " changed");
        if (!bas.Docs.DataFileComments.OrderBy(x => x.Key).SequenceEqual(edited.Docs.DataFileComments.OrderBy(x => x.Key))) refuse.Add("data file names changed");

        var mem = MemDatabase.Parse(proj.Sections.GetValueOrDefault("MEM DATABASE") ?? SectionOf(template, "MEM DATABASE"));
        if (mem.Unusual() is string odd) refuse.Add(odd + "; this .RSS is not written");
        var pf = SectionOf(template, "PROGRAM FILES");
        bool memChanged = false, pfChanged = false;
        var docById = mem.RungDocs.GroupBy(d => d.Id).ToDictionary(g => g.Key, g => g.ToList());

        // ---- rung documentation ----
        var outputEdits = new Dictionary<uint, List<(int F, int R, string T, string D)>>();
        foreach (var f in edited.Files)
        {
            var g = bas.FindFile(f.Number); var rf = proj.Files.FirstOrDefault(x => x.Number == f.Number);
            if (g is null || rf is null || f.Rungs.Count != g.Rungs.Count) continue;
            for (int k = 0; k < f.Rungs.Count; k++)
            {
                var r1 = f.Rungs[k]; var r0 = g.Rungs[k];
                var rr = rf.Rungs.FirstOrDefault(x => x.Index == k);
                bool rungDocChanged = N(r1.Title) != N(r0.Title) || N(r1.Comment) != N(r0.Comment);
                bool o0 = bas.OutputComments.TryGetValue((f.Number, k), out var oc0), o1 = edited.OutputComments.TryGetValue((f.Number, k), out var oc1);
                bool outChanged = o0 != o1 || (o0 && (N(oc0.Title) != N(oc1.Title) || N(oc0.Description) != N(oc1.Description)));
                if (!rungDocChanged && !outChanged) continue;
                if (rr is null || rr.TrailerOffset < 0) { refuse.Add($"LAD {f.Number} rung {k}: its place in PROGRAM FILES is not known"); continue; }
                uint id = rr.DocId;
                var rec = id != 0 && docById.TryGetValue(id, out var l) && l.Count == 1 ? l[0] : null;
                if (id != 0 && rec is null) { refuse.Add($"LAD {f.Number} rung {k}: its documentation record (id {id}) is missing or not unique"); continue; }
                bool recIsOutput = rec is not null && !rec.Key.StartsWith("RUNG", StringComparison.Ordinal);
                if (outChanged)
                {
                    if (!o0 || !o1 || !recIsOutput) { refuse.Add($"LAD {f.Number} rung {k}: adding or removing a description attached to an output is not written yet (changing its text is)"); continue; }
                    if (CheckText(oc1.Title, oc1.Description, $"LAD {f.Number} rung {k}") is string bad) { refuse.Add(bad); continue; }
                    if (!outputEdits.TryGetValue(id, out var lst)) outputEdits[id] = lst = new();
                    lst.Add((f.Number, k, N(oc1.Title), N(oc1.Description)));
                }
                if (rungDocChanged)
                {
                    if (recIsOutput) { refuse.Add($"LAD {f.Number} rung {k}: it has a description attached to an output, so a rung title or description cannot be added to it"); continue; }
                    if (CheckText(r1.Title, r1.Comment, $"LAD {f.Number} rung {k}") is string bad) { refuse.Add(bad); continue; }
                    string t = N(r1.Title), dsc = N(r1.Comment).Replace("\n", NL);
                    if (rec is not null)
                    {
                        rec.Title = t; rec.Description = dsc;
                        changes.Add($"LAD {f.Number} rung {k}: rung title/description changed (record {id})");
                    }
                    else
                    {
                        if (t.Length == 0 && dsc.Length == 0) continue;
                        uint nid = ++mem.LastRungDocId;
                        mem.RungDocs.Add(new MemDatabase.RungDocRecord { Id = nid, Title = t, Description = dsc, Key = $"RUNG{f.Number:000000}-{k:000000}" });
                        BitConverter.TryWriteBytes(pf.AsSpan(rr.TrailerOffset + 8), nid);
                        pfChanged = true;
                        changes.Add($"LAD {f.Number} rung {k}: rung title/description added (new record {nid})");
                    }
                    memChanged = true;
                }
            }
        }
        // An output description record is shared by every rung pointing at it; all of them must agree.
        foreach (var (id, edits) in outputEdits)
        {
            var users = proj.Files.SelectMany(f => f.Rungs.Where(r => r.DocId == id).Select(r => (f.Number, r.Index))).ToList();
            var vals = users.Select(u => edited.OutputComments.TryGetValue(u, out var v) ? (N(v.Title), N(v.Description)) : ("\0", "\0")).Distinct().ToList();
            if (vals.Count != 1) { refuse.Add($"the output description record {id} is shared by {string.Join(", ", users.Select(u => $"LAD {u.Item1} rung {u.Item2}"))}; change it the same way on all of them"); continue; }
            var rec = docById[id][0];
            rec.Title = vals[0].Item1; rec.Description = vals[0].Item2.Replace("\n", NL);
            memChanged = true;
            changes.Add($"output description record {id} ({rec.Key}) changed");
        }

        // ---- symbols and address descriptions ----
        var byKey = new Dictionary<string, List<MemDatabase.AddressRecord>>(StringComparer.Ordinal);
        foreach (var a in mem.Addresses)
            if (RssReader.EasAddress(a.Address) is string key && !FileLevel(a.Address)) (byKey.TryGetValue(key, out var l) ? l : byKey[key] = new()).Add(a);
        var keys = bas.Docs.Symbols.Keys.Concat(bas.Docs.Descriptions.Keys).Concat(edited.Docs.Symbols.Keys).Concat(edited.Docs.Descriptions.Keys).Where(k => !FileLevel(k)).Distinct().OrderBy(k => k, StringComparer.Ordinal);
        foreach (var k in keys)
        {
            var sym0 = bas.Docs.Symbols.GetValueOrDefault(k) ?? ""; var sym1 = edited.Docs.Symbols.GetValueOrDefault(k) ?? "";
            var l0 = Lines(bas, k); var l1 = Lines(edited, k);
            if (sym0 == sym1 && l0.SequenceEqual(l1)) continue;
            if (l1.Count > 5) { refuse.Add($"{k}: the description has {l1.Count} lines; RSLogix 500 keeps 5"); continue; }
            if (sym1.Any(c => c > '\u00FF') || l1.Any(x => x.Any(c => c > '\u00FF'))) { refuse.Add($"{k}: the symbol or description has characters RSLogix 500 cannot store"); continue; }
            var lines = l1.Concat(Enumerable.Repeat("", 5)).Take(5).ToArray();
            if (byKey.TryGetValue(k, out var recs))
            {
                if (recs.Count != 1) { refuse.Add($"{k}: {recs.Count} address records in the .RSS give this address"); continue; }
                recs[0].Symbol = sym1; recs[0].Lines = lines;
                changes.Add($"{k}: symbol/description changed (record {recs[0].Id})");
            }
            else
            {
                if (StoredFor(k) is not string stored) { refuse.Add($"{k}: a new symbol or description for this address form is not written yet (its stored form is not proven against an RSLogix .EAS)"); continue; }
                uint nid = ++mem.LastAddressId;
                mem.Addresses.Add(new MemDatabase.AddressRecord { Id = nid, Id2 = nid, Address = stored, Symbol = sym1, Lines = lines });
                changes.Add($"{k}: symbol/description added (new record {nid}, stored as {stored})");
            }
            memChanged = true;
        }

        if (refuse.Count > 0)
            throw new RssWriteRefused("Studio 500 cannot write these changes to an .RSS yet, so nothing was written:\n"
                + string.Join("\n", refuse.Distinct().Select(x => "- " + x)) + "\nUse File > Save As .s5l to keep them, or undo them and write the .RSS.");

        var ed = new CompoundFileEditor(template);
        var cf = new CompoundFile(template);
        var written = new List<string>();
        if (memChanged) { ed.Replace("MEM DATABASE/ObjectData", Pack(cf.Streams["MEM DATABASE/ObjectData"], mem.Serialize())); written.Add("MEM DATABASE"); }
        if (pfChanged) { ed.Replace("PROGRAM FILES/ObjectData", Pack(cf.Streams["PROGRAM FILES/ObjectData"], pf)); written.Add("PROGRAM FILES"); }
        if (changes.Count == 0) changes.Add("no changes: the new .RSS is the source .RSS byte for byte");
        return new PlanResult(ed.ToBytes(), written);
    }

    static byte[] SectionOf(byte[] template, string name)
    {
        var cf = new CompoundFile(template);
        return RssReader.Unpack(cf.Streams[name + "/ObjectData"], name);
    }

    static List<string> Lines(LadderProgram p, string k)
    {
        var d = (p.Docs.Descriptions.GetValueOrDefault(k) ?? new List<string>()).Select(x => x.TrimEnd()).ToList();
        while (d.Count > 0 && d[^1].Length == 0) d.RemoveAt(d.Count - 1);
        return d;
    }

    static string? CheckText(string? title, string? desc, string where)
    {
        if ((title ?? "").Contains('\n') || (title ?? "").Contains('\r')) return where + ": the title has a line break; RSLogix 500 titles are one line";
        if ((title ?? "").Contains('%') || (desc ?? "").Contains('%')) return where + ": the text has a % sign, which RSLogix 500 uses to end comment text in its export";
        if ((title ?? "").Any(c => c > '\u00FF') || (desc ?? "").Any(c => c > '\u00FF')) return where + ": the text has characters RSLogix 500 cannot store (8-bit ANSI only)";
        return null;
    }

    /// <summary>The stored (MEM DATABASE) form of an .EAS address, only when RssReader.EasAddress maps it back to
    /// exactly that address (the forward map is the one proven on the 8 station .EAS exports). Null otherwise.</summary>
    public static string? StoredFor(string key)
    {
        string? cand = null;
        var um = Regex.Match(key, @"^U:(\d{1,5})$", RegexOptions.CultureInvariant);
        if (um.Success) cand = "U:" + int.Parse(um.Groups[1].Value, Inv).ToString("00000", Inv);
        else if (key == "RTC:0.HR") cand = "RTC0000:000.003";
        else if (key == "RTC:0.MIN") cand = "RTC0000:000.004";
        else
        {
            var m = Regex.Match(key, @"^([OISBNTCRF])(\d*):(\d{1,3})(?:\.([A-Z]+))?(?:/([A-Z]+|\d{1,3}))?$", RegexOptions.CultureInvariant);
            if (!m.Success) return null;
            char c = m.Groups[1].Value[0];
            int f;
            if (c is 'O' or 'I' or 'S') { if (m.Groups[2].Value.Length > 0) return null; f = FileTypes.ImpliedFileNumber[c]; }
            else { if (m.Groups[2].Value.Length == 0) return null; f = int.Parse(m.Groups[2].Value, Inv); }
            if (f > 9999) return null;
            int e = int.Parse(m.Groups[3].Value, Inv);
            var sb = new StringBuilder().Append(c).Append(f.ToString("0000", Inv)).Append(':').Append(e.ToString("000", Inv));
            string sub = m.Groups[4].Value, bit = m.Groups[5].Value;
            if (c is 'T' or 'C' or 'R')
            {
                if (sub.Length > 0 && bit.Length > 0) return null;
                if (sub.Length > 0)
                {
                    if (!FileTypes.SubWord[c].TryGetValue(sub, out var w)) return null;
                    sb.Append('.').Append(w.ToString("000", Inv));
                }
                else if (bit.Length > 0)
                {
                    var bn = FileTypes.BitNames[c].FirstOrDefault(kv => kv.Value == bit);
                    if (bn.Value != bit) return null;
                    sb.Append('/').Append(bn.Key.ToString("00", Inv));
                }
            }
            else
            {
                if (sub.Length > 0) return null;
                if (bit.Length > 0)
                {
                    if (!int.TryParse(bit, NumberStyles.None, Inv, out var b)) return null;
                    if (c is 'O' or 'I') sb.Append('.').Append((b / 16).ToString("000", Inv)).Append('/').Append((b % 16).ToString("00", Inv));
                    else sb.Append('/').Append(b.ToString("00", Inv));
                }
            }
            cand = sb.ToString();
        }
        return cand is not null && RssReader.EasAddress(cand) == key ? cand : null;
    }

    /// <summary>What must be the same after writing and reading back: every non-ladder .SLC section (header,
    /// processor, I/O, data, forces, function files), each program file and rung (logic), rung titles, rung
    /// descriptions, output descriptions, symbols, address descriptions and data file names.</summary>
    public static string Canon(LadderProgram p)
    {
        var sb = new StringBuilder();
        foreach (var (k, t) in SlcSections.Split(SlcFormat.Write(p)).Where(s => !s.Key.StartsWith("LADDER ", StringComparison.Ordinal)))
            sb.Append("== ").Append(k).Append('\n').Append(t);
        foreach (var f in p.Files)
        {
            sb.Append("LAD ").Append(f.Number).Append(' ').Append(f.Name).Append(' ').Append(f.Rungs.Count).Append('\n');
            for (int k = 0; k < f.Rungs.Count; k++)
            {
                var r = f.Rungs[k];
                sb.Append(" R").Append(k).Append(' ').Append(Studio500.Ladder.Canon.RungMnemonic(r, p)).Append('\n');
                if (N(r.Title).Length > 0) sb.Append("  T ").Append(N(r.Title)).Append('\n');
                if (N(r.Comment).Length > 0) sb.Append("  C ").Append(N(r.Comment).Replace("\n", "|")).Append('\n');
                if (p.OutputComments.TryGetValue((f.Number, k), out var oc)) sb.Append("  O ").Append(N(oc.Title)).Append(" / ").Append(N(oc.Description).Replace("\n", "|")).Append('\n');
            }
        }
        foreach (var kv in p.Docs.Symbols.Where(kv => kv.Value.Length > 0).OrderBy(k => k.Key, StringComparer.Ordinal)) sb.Append("SYM ").Append(kv.Key).Append(' ').Append(kv.Value).Append('\n');
        foreach (var k in p.Docs.Descriptions.Keys.OrderBy(k => k, StringComparer.Ordinal))
        {
            var l = Lines(p, k);
            if (l.Count > 0) sb.Append("DESC ").Append(k).Append(' ').Append(string.Join("|", l)).Append('\n');
        }
        foreach (var kv in p.Docs.DataFileComments.OrderBy(k => k.Key)) sb.Append("DFILE ").Append(kv.Key).Append(' ').Append(kv.Value).Append('\n');
        return sb.ToString();
    }

    static string FirstDiff(string a, string b)
    {
        var x = a.Split('\n'); var y = b.Split('\n');
        for (int i = 0; i < Math.Max(x.Length, y.Length); i++)
        {
            var l1 = i < x.Length ? x[i] : "(none)"; var l2 = i < y.Length ? y[i] : "(none)";
            if (l1 != l2) return $"'{(l1.Length > 100 ? l1[..100] : l1)}' became '{(l2.Length > 100 ? l2[..100] : l2)}'";
        }
        return "no line differs";
    }
}
