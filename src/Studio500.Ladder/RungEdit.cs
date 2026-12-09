// Copyright (c) Bartlow Enterprises. All rights reserved.
// RSLogix-style rung edit mode, offline only: Start Rung Edit copies the program,
// edits go to the copy (with their own undo inside the edit), Accept Rung Edit checks the rung (output rule and
// rung-level Verify) and commits it to the document as ONE undo step; Cancel Rung Edit discards the copy.
// A new rung (Insert rung) exists only in the copy until Accept. Nothing here talks to a PLC.
namespace Studio500.Ladder;

public sealed class RungEditSession
{
    public LadderDocument Doc { get; }
    public int File { get; }
    public int Index { get; }
    public bool IsNew { get; }
    /// <summary>The program as it was when the edit started (for the 3-way merge at Accept).</summary>
    readonly LadderProgram _base;
    public LadderProgram Work { get; private set; }
    readonly Stack<(LadderProgram P, string Label)> _undo = new(), _redo = new();
    public bool Dirty => IsNew || _undo.Count > 0;
    public string? UndoLabel => _undo.Count > 0 ? _undo.Peek().Label : null;
    public string? RedoLabel => _redo.Count > 0 ? _redo.Peek().Label : null;
    public Rung Rung => Work.File(File).Rungs[Index];

    RungEditSession(LadderDocument doc, int file, int index, bool isNew)
    {
        Doc = doc; File = file; Index = index; IsNew = isNew;
        _base = doc.Program.Clone(); Work = doc.Program.Clone();
        if (isNew) LadderDocument.InsertRung(Work, file, index, Array.Empty<LadderElement>());
    }

    /// <summary>Start Rung Edit on an existing rung.</summary>
    public static RungEditSession Start(LadderDocument doc, int file, int index)
    {
        var f = doc.Program.File(file);
        if (index < 0 || index >= f.Rungs.Count) throw new InvalidOperationException("select a rung first (the END rung cannot be edited)");
        return new RungEditSession(doc, file, index, false);
    }

    /// <summary>Insert a new empty rung at index, in edit mode (it reaches the document only on Accept).</summary>
    public static RungEditSession StartNew(LadderDocument doc, int file, int index)
    {
        var f = doc.Program.File(file);
        return new RungEditSession(doc, file, Math.Clamp(index, 0, f.Rungs.Count), true);
    }

    /// <summary>One change inside the edit (undoable inside the edit). The program copy is restored on error.</summary>
    public void Change(string label, Action<LadderProgram, Rung> change)
    {
        var snap = Work.Clone();
        try { change(Work, Rung); }
        catch { Work = snap; throw; }
        _undo.Push((snap, label)); _redo.Clear();
    }

    public bool Undo() { if (_undo.Count == 0) return false; var (p, l) = _undo.Pop(); _redo.Push((Work, l)); Work = p; return true; }
    public bool Redo() { if (_redo.Count == 0) return false; var (p, l) = _redo.Pop(); _undo.Push((Work, l)); Work = p; return true; }

    /// <summary>What blocks Accept: no output, anything to the right of an output (item 11), and rung-level Verify errors.</summary>
    public List<string> Problems(AddressMap? binaryMap = null)
    {
        var o = new List<string>();
        var r = Rung;
        var rule = RungRules.CheckOutputs(r.Elements);
        if (!rule.Ok) o.Add(rule.Problem == OutputRuleProblem.NoOutput ? "the rung needs an output instruction" : rule.Message);
        foreach (var v in ProgramVerifier.Verify(Work, binaryMap).Where(v => v.File == File && v.Rung == r.Number && v.Severity == Severity.Error))
            if (!o.Contains(v.Message)) o.Add(v.Message);
        return o;
    }

    /// <summary>Accept Rung Edit: refuse (InvalidOperationException listing the problems) or commit as one undo step.
    /// Only this rung, the data words and the documentation it changed are merged into the current document.</summary>
    public void Accept(AddressMap? binaryMap = null)
    {
        var probs = Problems(binaryMap);
        if (probs.Count > 0) throw new InvalidOperationException($"Rung {Index:0000} not accepted:\n- " + string.Join("\n- ", probs));
        var work = Work; var bas = _base; int file = File, index = Index; bool isNew = IsNew;
        var rung = work.File(file).Rungs[index];
        Doc.Edit(isNew ? $"Insert rung {index:0000}" : $"Rung {index:0000} edit", p =>
        {
            if (isNew) LadderDocument.InsertRung(p, file, index, rung.Elements.Select(e => e.Clone()), rung.Comment);
            else
            {
                var target = p.File(file).Rungs[index];
                target.Elements.Clear(); target.Elements.AddRange(rung.Elements.Select(e => e.Clone()));
            }
            // data words changed in the edit (preset, accum, extended files, CTL time base bits)
            foreach (var (key, df) in work.Data)
                if (!bas.Data.TryGetValue(key, out var b0) || !b0.Words.SequenceEqual(df.Words))
                {
                    p.Data[key] = df.Clone();
                    if (!p.DataOrder.Contains(key) && work.DataOrder.Contains(key)) p.DataOrder.Add(key);
                }
            // documentation changed in the edit
            foreach (var k in work.Docs.Symbols.Keys.Union(bas.Docs.Symbols.Keys).ToList())
            {
                work.Docs.Symbols.TryGetValue(k, out var nw); bas.Docs.Symbols.TryGetValue(k, out var old);
                if (nw == old) continue;
                if (nw is null) p.Docs.Symbols.Remove(k); else p.Docs.Symbols[k] = nw;
            }
            foreach (var k in work.Docs.Descriptions.Keys.Union(bas.Docs.Descriptions.Keys).ToList())
            {
                work.Docs.Descriptions.TryGetValue(k, out var nw); bas.Docs.Descriptions.TryGetValue(k, out var old);
                if ((nw ?? new()).SequenceEqual(old ?? new())) continue;
                if (nw is null) p.Docs.Descriptions.Remove(k); else p.Docs.Descriptions[k] = nw.ToList();
            }
        });
    }
}
