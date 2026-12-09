// Copyright (c) Bartlow Enterprises. All rights reserved.
// Logic 1.14.0 (weekend 5 Dec 2026): Cut, Copy and Paste of whole rungs and of single instructions in the offline
// editor (the rung menu items that said "not built yet"). RSLogix 500 Edit menu: Cut Ctrl+X, Copy Ctrl+C,
// Paste Ctrl+V (capture t155ua1). What exactly RSLogix pastes where (above or below the selected rung) is
// UNCONFIRMED against a running RSLogix 500; Logic pastes rungs ABOVE the selected rung, or at the end (just above
// END) when nothing or END is selected, and says so in the status line.
// A clip keeps the rung logic, its rung comment and page title. It does not carry address symbols or descriptions
// (those belong to the address in the project) and not the "ATTACHED TO:OUTPUT" text blocks (also address-owned).
// The clip also has a plain text form (one "SOR ... EOR" line per rung) for the system clipboard, so a rung can be
// pasted into a note or an .SLC, or pasted back into Logic from text through RungText (checked first).
// Each Cut, Paste or Delete is ONE undo step. Nothing here talks to a PLC.
namespace Studio500.Ladder;

public sealed record RungClipItem(List<LadderElement> Elements, string? Comment, string? Title);

public sealed class RungClip
{
    public List<RungClipItem> Rungs { get; } = new();
    public string? SourceProcessor { get; init; }
    /// <summary>Plain text form: one "SOR ... EOR" line per rung (comments are not in the text form).</summary>
    public string Text { get; init; } = "";
    public string What => Rungs.Count == 1 ? "1 rung" : Rungs.Count + " rungs";
}

public static class RungClipboard
{
    /// <summary>Copy rungs (indexes in this file; END is never included). Order follows the file.</summary>
    public static RungClip Copy(LadderProgram p, int file, IEnumerable<int> indexes)
    {
        var f = p.File(file);
        var idx = indexes.Distinct().Where(i => i >= 0 && i < f.Rungs.Count).OrderBy(i => i).ToList();
        if (idx.Count == 0) throw new InvalidOperationException("Select a rung first (the END rung cannot be copied).");
        var clip = new RungClip
        {
            SourceProcessor = InstructionSets.ProcessorOf(p),
            Text = string.Join("\r\n", idx.Select(i => Canon.RungMnemonic(f.Rungs[i], p))),
        };
        foreach (var i in idx)
            clip.Rungs.Add(new RungClipItem(f.Rungs[i].Elements.Select(e => e.Clone()).ToList(), f.Rungs[i].Comment, f.Rungs[i].Title));
        return clip;
    }

    /// <summary>Cut = Copy, then delete those rungs as ONE undo step.</summary>
    public static RungClip Cut(LadderDocument doc, int file, IEnumerable<int> indexes)
    {
        var list = indexes.ToList();
        var clip = Copy(doc.Program, file, list);
        var del = list.Distinct().Where(i => i >= 0 && i < doc.Program.File(file).Rungs.Count).OrderByDescending(i => i).ToList();
        doc.Edit(del.Count == 1 ? $"Cut rung {del[0]:0000}" : $"Cut {del.Count} rungs", p =>
        {
            foreach (var i in del) LadderDocument.DeleteRung(p, file, i);
        });
        return clip;
    }

    /// <summary>Where Paste puts rungs: above the selected rung, or at the end (just above END).</summary>
    public static int PasteIndex(int rungCount, int selectedRung) => LadderDocument.InsertIndex(rungCount, selectedRung, below: false);

    /// <summary>Problems that stop a paste into this program (an instruction the processor does not have).
    /// Address checks run as normal Verify after the paste; Logic never rewrites a pasted address.</summary>
    public static List<string> PasteProblems(LadderProgram p, RungClip clip)
    {
        var o = new List<string>();
        foreach (var item in clip.Rungs)
            foreach (var (ins, _) in ProgramVerifier.Walk(item.Elements))
                if (!InstructionSets.Supports(p, ins.Mnemonic, out var why) && !o.Contains(why)) o.Add(why);
        return o;
    }

    /// <summary>Paste the clip at <paramref name="index"/> as ONE undo step. Returns the first pasted rung index.</summary>
    public static int Paste(LadderDocument doc, int file, int index, RungClip clip)
    {
        if (clip.Rungs.Count == 0) throw new InvalidOperationException("Nothing to paste: Copy or Cut a rung first.");
        var probs = PasteProblems(doc.Program, clip);
        if (probs.Count > 0) throw new InvalidOperationException("Not pasted:\n- " + string.Join("\n- ", probs));
        int at = Math.Clamp(index, 0, doc.Program.File(file).Rungs.Count);
        doc.Edit(clip.Rungs.Count == 1 ? $"Paste rung {at:0000}" : $"Paste {clip.Rungs.Count} rungs at {at:0000}", p =>
        {
            for (int k = 0; k < clip.Rungs.Count; k++)
            {
                var item = clip.Rungs[k];
                var r = LadderDocument.InsertRung(p, file, at + k, item.Elements.Select(e => e.Clone()), item.Comment);
                r.Title = item.Title;
            }
            LadderDocument.SyncComments(p, p.File(file));
        });
        return at;
    }

    /// <summary>Build a clip from system clipboard text: one rung per non-empty line (SOR/EOR optional), each checked
    /// with RungText against this program before anything is pasted. Lines starting with % (SLC comments) are skipped.</summary>
    public static (RungClip? Clip, List<string> Problems) FromText(LadderProgram p, int file, string text)
    {
        var lines = (text ?? "").Replace("\r\n", "\n").Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0 && !l.StartsWith('%')).ToList();
        var probs = new List<string>();
        if (lines.Count == 0) return (null, new List<string> { "The clipboard has no rung text." });
        var clip = new RungClip { SourceProcessor = InstructionSets.ProcessorOf(p), Text = string.Join("\r\n", lines) };
        int at = p.File(file).Rungs.Count;
        for (int i = 0; i < lines.Count; i++)
        {
            var r = RungText.Check(p, file, at, lines[i], insert: true);
            if (!r.Ok) probs.Add($"line {i + 1}: " + string.Join("; ", r.Errors));
            else clip.Rungs.Add(new RungClipItem(r.Elements, null, null));
        }
        return (probs.Count == 0 ? clip : null, probs);
    }

    // ---------------- single instruction ----------------

    /// <summary>Copy of one instruction (operands and time base; preset/accum stay in the data table).</summary>
    public static Instruction CopyInstruction(Instruction ins) => (Instruction)ins.Clone();

    /// <summary>Paste an instruction in front of <paramref name="anchor"/> (or at the end of the rung when null).
    /// Call inside an edit (RungEditSession.Change or LadderDocument.Edit).</summary>
    public static void PasteInstruction(LadderProgram p, Rung rung, LadderElement? anchor, Instruction clip)
    {
        if (!InstructionSets.Supports(p, clip.Mnemonic, out var why)) throw new InvalidOperationException(why);
        var copy = (Instruction)clip.Clone();
        if (anchor is null) { rung.Elements.Add(copy); return; }
        var loc = LadderDocument.Locate(rung.Elements, anchor) ?? throw new InvalidOperationException("the selected instruction is not on this rung");
        loc.Owner.Insert(loc.Index, copy);
    }
}
