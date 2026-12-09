// Copyright (c) Bartlow Enterprises. All rights reserved.
// Editing session over a LadderProgram: rung and instruction edits, undo and redo, Save / Save As .SLC
// (first overwrite of a source file writes a timestamped .bak), binary rung export for review.
// OFFLINE ONLY: nothing here talks to a PLC.
using System.Globalization;
using System.Text;

namespace Studio500.Ladder;

public sealed partial class LadderDocument
{
    readonly Stack<(LadderProgram P, string Label)> _undo = new(), _redo = new();
    public LadderProgram Program { get; private set; }
    /// <summary>Optional SYS 0 pointer map used to check and export binary rung bytes.</summary>
    public AddressMap? BinaryMap { get; set; }
    public string? BinaryMapSource { get; set; }
    public bool Dirty { get; private set; }
    /// <summary>All files this session read from; Save As never writes over any of them.</summary>
    public HashSet<string> ProtectedPaths { get; } = new(StringComparer.OrdinalIgnoreCase);
    public event Action? Changed;

    readonly HashSet<string> _savedByUs = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Path File &gt; Save writes to, or null when the program came from an upload folder or has not been saved as a .SLC yet.</summary>
    public string? CurrentPath { get; private set; }

    public LadderDocument(LadderProgram p)
    {
        Program = p;
        if (p.SourceKind == ProgramSourceKind.BinaryUpload) { BinaryMap = p.AddressMap; BinaryMapSource = p.Source; }
        if (!string.IsNullOrEmpty(p.Source))
        {
            var src = Path.GetFullPath(p.Source);
            ProtectedPaths.Add(src);
            if (p.SourceKind == ProgramSourceKind.Slc && File.Exists(src))
                CurrentPath = src;
        }
    }

    public bool CanUndo => _undo.Count > 0;
    public bool CanRedo => _redo.Count > 0;
    public string? UndoLabel => _undo.Count > 0 ? _undo.Peek().Label : null;
    public string? RedoLabel => _redo.Count > 0 ? _redo.Peek().Label : null;

    /// <summary>Run an edit. The program is snapshotted first; on an exception the program is restored.</summary>
    public void Edit(string label, Action<LadderProgram> change)
    {
        if (ReadOnlyReason is { } ro) throw new InvalidOperationException(ro);
        var snap = Program.Clone();
        try { change(Program); }
        catch { Program = snap; Changed?.Invoke(); throw; }
        _undo.Push((snap, label)); _redo.Clear(); Dirty = true;
        Changed?.Invoke();
    }

    public void Undo()
    {
        if (_undo.Count == 0) return;
        var (p, l) = _undo.Pop(); _redo.Push((Program, l)); Program = p; Dirty = true; Changed?.Invoke();
    }

    public void Redo()
    {
        if (_redo.Count == 0) return;
        var (p, l) = _redo.Pop(); _undo.Push((Program, l)); Program = p; Dirty = true; Changed?.Invoke();
    }

    // ---------------- edit operations (call inside Edit) ----------------

    public static void SyncComments(LadderProgram p, ProgramFile f)
    {
        f.Renumber();
        foreach (var k in p.Docs.RungComments.Keys.Where(k => k.File == f.Number).ToList()) p.Docs.RungComments.Remove(k);
        foreach (var k in p.RungTitles.Keys.Where(k => k.File == f.Number).ToList()) p.RungTitles.Remove(k);
        foreach (var r in f.Rungs) if (!string.IsNullOrWhiteSpace(r.Comment)) p.Docs.RungComments[(f.Number, r.Number)] = r.Comment!;
        // Titles follow the rung object (F2): rebuild the number-keyed map from it.
        foreach (var r in f.Rungs) if (!string.IsNullOrWhiteSpace(r.Title)) p.RungTitles[(f.Number, r.Number)] = r.Title!;
    }

    /// <summary>Move a rung (the object, with its comment block) from one index to another in the same file.</summary>
    public static void MoveRung(LadderProgram p, int file, int from, int to)
    {
        var f = p.File(file);
        var r = f.Rungs[from];
        f.Rungs.RemoveAt(from);
        f.Rungs.Insert(Math.Clamp(to, 0, f.Rungs.Count), r);
        SyncComments(p, f);
    }

    /// <summary>Insert a rung at index with the given elements (may be empty while editing; Verify warns on an empty rung).</summary>
    public static Rung InsertRung(LadderProgram p, int file, int index, IEnumerable<LadderElement> elements, string? comment = null)
    {
        var f = p.File(file);
        var r = new Rung(index, elements, comment);
        f.Rungs.Insert(Math.Clamp(index, 0, f.Rungs.Count), r);
        SyncComments(p, f);
        return r;
    }

    /// <summary>Where Insert rung above/below puts the new rung: around the selected rung, or at the end
    /// (just above END) when nothing or the END rung is selected.</summary>
    public static int InsertIndex(int rungCount, int selectedRung, bool below) =>
        selectedRung < 0 || selectedRung >= rungCount ? rungCount : selectedRung + (below ? 1 : 0);

    /// <summary>Empty rungs and empty branch legs, as "LAD f rung n: ..." lines (Save As warns on them).</summary>
    public static List<string> EmptyPlaces(LadderProgram p)
    {
        var o = new List<string>();
        foreach (var f in p.Files)
            foreach (var r in f.Rungs)
            {
                if (r.Elements.Count == 0) o.Add($"LAD {f.Number} rung {r.Number:0000}: empty rung");
                if (HasEmptyLeg(r.Elements)) o.Add($"LAD {f.Number} rung {r.Number:0000}: branch with an empty leg");
            }
        return o;
    }

    static bool HasEmptyLeg(List<LadderElement> els) =>
        els.OfType<Branch>().Any(b => b.Legs.Any(l => l.Count == 0 || HasEmptyLeg(l)));

    /// <summary>Set or clear the symbol and description of one address (documentation only, like the .EAS).
    /// Symbols are stored in capitals (RSLogix 500 shows them in capitals).</summary>
    public static void SetAddressDoc(LadderProgram p, string addr, string? symbol, IReadOnlyList<string>? description)
    {
        var s = (symbol ?? "").Trim().ToUpperInvariant();
        var d = (description ?? Array.Empty<string>()).Select(x => x.TrimEnd()).ToList();
        while (d.Count > 0 && d[^1].Length == 0) d.RemoveAt(d.Count - 1);
        var errs = AddressAssist.ValidateSymbol(p, addr, s).Concat(AddressAssist.ValidateDescription(d))
            .Where(x => x.Severity == Severity.Error).Select(x => x.Message).ToList();
        if (errs.Count > 0) throw new InvalidOperationException(string.Join(" ", errs));
        if (s.Length == 0) p.Docs.Symbols.Remove(addr); else p.Docs.Symbols[addr] = s;
        if (d.Count == 0) p.Docs.Descriptions.Remove(addr); else p.Docs.Descriptions[addr] = d;
    }

    public static void DeleteRung(LadderProgram p, int file, int index)
    {
        var f = p.File(file);
        f.Rungs.RemoveAt(index);
        SyncComments(p, f);
    }

    public static void SetComment(LadderProgram p, int file, int index, string? text)
    {
        var f = p.File(file);
        var t = string.IsNullOrWhiteSpace(text) ? null : text.Trim();
        if (t is not null && t.Length > DocFieldLimits.RungCommentMaxChars)
            throw new InvalidOperationException($"Rung comment is {t.Length} characters; RSLogix 500 allows up to 64K (help 208599, 209167). The edit cap is DocFieldLimits.RungCommentMaxChars.");
        f.Rungs[index].Comment = t;
        SyncComments(p, f);
    }

    /// <summary>Set or clear the page title of one rung (help 199387, 208599, 209167: up to 80 ASCII characters).</summary>
    public static void SetPageTitle(LadderProgram p, int file, int index, string? text)
    {
        var f = p.File(file);
        var t = string.IsNullOrWhiteSpace(text) ? null : text.Trim();
        if (t is not null && t.Length > DocFieldLimits.PageTitleMax)
            throw new InvalidOperationException($"Page title is {t.Length} characters; RSLogix 500 allows {DocFieldLimits.PageTitleMax} (help 199387, 208599, 209167).");
        f.Rungs[index].Title = t;
        SyncComments(p, f);
    }

    /// <summary>Find the list that holds an element and its index, searching branches.</summary>
    public static (List<LadderElement> Owner, int Index)? Locate(List<LadderElement> els, LadderElement target)
    {
        for (int i = 0; i < els.Count; i++)
        {
            if (ReferenceEquals(els[i], target)) return (els, i);
            if (els[i] is Branch b) foreach (var leg in b.Legs) { var r = Locate(leg, target); if (r is not null) return r; }
        }
        return null;
    }

    /// <summary>Path of indexes (into the rung, then leg/index pairs) so a selection survives a snapshot clone.</summary>
    public static List<int>? PathOf(List<LadderElement> els, LadderElement target)
    {
        for (int i = 0; i < els.Count; i++)
        {
            if (ReferenceEquals(els[i], target)) return new List<int> { i };
            if (els[i] is Branch b)
                for (int l = 0; l < b.Legs.Count; l++)
                {
                    var sub = PathOf(b.Legs[l], target);
                    if (sub is not null) { sub.InsertRange(0, new[] { i, l }); return sub; }
                }
        }
        return null;
    }

    public static LadderElement? AtPath(List<LadderElement> els, IReadOnlyList<int> path)
    {
        var cur = els;
        for (int k = 0; k < path.Count; k++)
        {
            if (path[k] < 0 || path[k] >= cur.Count) return null;
            if (k == path.Count - 1) return cur[path[k]];
            if (cur[path[k]] is not Branch b || k + 1 >= path.Count || path[k + 1] >= b.Legs.Count) return null;
            cur = b.Legs[path[k + 1]]; k++;
        }
        return null;
    }

    /// <summary>Insert an instruction next to an anchor (after it), or in a rung with no anchor:
    /// inputs go before the first output, outputs at the end.</summary>
    public static void InsertInstruction(Rung rung, LadderElement? anchor, Instruction ins)
    {
        if (anchor is not null)
        {
            var loc = Locate(rung.Elements, anchor) ?? throw new InvalidOperationException("selected instruction is not in the rung");
            loc.Owner.Insert(loc.Index + 1, ins); return;
        }
        var spec = InstructionTable.Get(ins.Mnemonic);
        if (spec.Side == InstructionSide.Output) { rung.Elements.Add(ins); return; }
        int k = 0;
        while (k < rung.Elements.Count && !(rung.Elements[k] is Instruction i && InstructionTable.For(i).Side == InstructionSide.Output)
               && rung.Elements[k] is not Branch) k++;
        rung.Elements.Insert(k, ins);
    }

    /// <summary>Delete an instruction (or a whole branch). If that empties the leg it was on, the leg goes too,
    /// and a branch left with one leg is flattened into its owner. Other empty legs the user made are kept.</summary>
    public static void DeleteElement(Rung rung, LadderElement target)
    {
        var loc = Locate(rung.Elements, target) ?? throw new InvalidOperationException("selected instruction is not in the rung");
        var encl = EnclosingBranch(rung.Elements, target);
        loc.Owner.RemoveAt(loc.Index);
        if (encl is { } e && loc.Owner.Count == 0) DeleteBranchLeg(rung, e.Branch, e.Leg);
    }

    /// <summary>Palette placement. A selected empty (or any) branch leg gets the instruction appended to that leg;
    /// otherwise this is InsertInstruction (after the selection, or by side on a rung with nothing selected).</summary>
    public static void PlaceInstruction(Rung rung, LadderElement? anchor, int? leg, Instruction ins)
    {
        if (anchor is Branch b && leg is int k)
        {
            if (Locate(rung.Elements, b) is null) throw new InvalidOperationException("selected branch is not in the rung");
            if (k < 0 || k >= b.Legs.Count) throw new InvalidOperationException("selected branch leg no longer exists");
            b.Legs[k].Add(ins);
        }
        else InsertInstruction(rung, anchor, ins);
        // output rule (RungRules, item 11): refuse anything to the right of an output, and leave the rung as it was
        if (RungRules.PlacementProblem(rung.Elements) is { } why)
        {
            var loc = Locate(rung.Elements, ins)!.Value; loc.Owner.RemoveAt(loc.Index);
            throw new InvalidOperationException($"{ins.Mnemonic} not added: {why}." + (RungRules.IsOutput(ins)
                ? " To add another output, branch around the existing output and place it on the new leg."
                : " Select an instruction before the output (or the rung, to add inputs before the output)."));
        }
    }

    /// <summary>All instructions in an element (itself, or every leg of a branch, depth first).</summary>
    public static IEnumerable<Instruction> Instructions(LadderElement e) => e switch
    {
        Instruction i => new[] { i },
        Branch b => b.Legs.SelectMany(l => l.SelectMany(Instructions)),
        _ => Array.Empty<Instruction>(),
    };

    /// <summary>Drop at an insert point (a gap between instructions, or an empty leg), with the output rule.</summary>
    public static void PlaceAt(Rung rung, List<LadderElement> owner, int index, Instruction ins)
    {
        if (!ReferenceEquals(owner, rung.Elements) && !OwnerInRung(rung.Elements, owner)) throw new InvalidOperationException("the drop point is not on this rung");
        owner.Insert(Math.Clamp(index, 0, owner.Count), ins);
        if (RungRules.PlacementProblem(rung.Elements) is { } why)
        {
            owner.Remove(ins);
            throw new InvalidOperationException($"{ins.Mnemonic} not added here: {why}.");
        }
    }

    /// <summary>Move or copy an instruction to a gap (same rung, a branch leg, or another rung).
    /// A move dropped on either side of itself is a no-op. The output rule is checked after;
    /// RungEditSession.Change rolls the program copy back if this throws. Accept still enforces
    /// the one-output rule and Verify.</summary>
    public static Instruction MoveOrCopy(Rung from, Instruction ins, Rung to, List<LadderElement> owner, int index, bool copy)
    {
        if (copy)
        {
            var clone = (Instruction)ins.Clone();
            PlaceAt(to, owner, index, clone);
            return clone;
        }
        var loc = Locate(from.Elements, ins) ?? throw new InvalidOperationException("that instruction is not on the source rung");
        if (!ReferenceEquals(owner, to.Elements) && !OwnerInRung(to.Elements, owner))
            throw new InvalidOperationException("the drop point is not on the destination rung");
        if (ReferenceEquals(loc.Owner, owner))
        {
            if (index == loc.Index || index == loc.Index + 1) return ins;
            loc.Owner.RemoveAt(loc.Index);
            int dest = index > loc.Index ? index - 1 : index;
            owner.Insert(Math.Clamp(dest, 0, owner.Count), ins);
        }
        else
        {
            loc.Owner.RemoveAt(loc.Index);
            owner.Insert(Math.Clamp(index, 0, owner.Count), ins);
        }
        string? why = RungRules.PlacementProblem(to.Elements);
        if (why is null && !ReferenceEquals(from, to)) why = RungRules.PlacementProblem(from.Elements);
        if (why is not null)
            throw new InvalidOperationException($"{ins.Mnemonic} not moved here: {why}.");
        return ins;
    }

    static bool OwnerInRung(List<LadderElement> els, List<LadderElement> owner) =>
        els.OfType<Branch>().Any(b => b.Legs.Any(l => ReferenceEquals(l, owner) || OwnerInRung(l, owner)));

    /// <summary>Move a branch end: right takes the next element after the branch into every leg's... no: into the
    /// LAST position of leg 1 is not RSLogix; here "right" moves the element after the branch into the first leg
    /// (the branch closes after it), "left" moves the first leg's last element out after the branch.</summary>
    public static void MoveBranchEnd(Rung rung, Branch b, bool right)
    {
        var loc = Locate(rung.Elements, b) ?? throw new InvalidOperationException("selected branch is not in the rung");
        if (right)
        {
            if (loc.Index + 1 >= loc.Owner.Count) throw new InvalidOperationException("nothing after the branch to take in");
            var next = loc.Owner[loc.Index + 1];
            loc.Owner.RemoveAt(loc.Index + 1); b.Legs[0].Add(next);
        }
        else
        {
            if (b.Legs[0].Count == 0) throw new InvalidOperationException("the first leg is empty");
            if (b.Legs[0].Count == 1) throw new InvalidOperationException("the first leg would be left empty; use Delete branch leg instead");
            var last = b.Legs[0][^1]; b.Legs[0].RemoveAt(b.Legs[0].Count - 1);
            loc.Owner.Insert(loc.Index + 1, last);
        }
        if (RungRules.PlacementProblem(rung.Elements) is { } why)
        {
            // undo the move
            if (right) { var x = b.Legs[0][^1]; b.Legs[0].RemoveAt(b.Legs[0].Count - 1); loc.Owner.Insert(loc.Index + 1, x); }
            else { var x = loc.Owner[loc.Index + 1]; loc.Owner.RemoveAt(loc.Index + 1); b.Legs[0].Add(x); }
            throw new InvalidOperationException($"branch end not moved: {why}.");
        }
    }

    /// <summary>Why an address cannot go into an operand (type check), or null when it fits.</summary>
    public static string? CheckOperandDrop(LadderProgram p, int file, Instruction target, int operand, string address)
    {
        var spec = InstructionTable.Get(target.Mnemonic);
        if (operand < 0 || operand >= spec.Roles.Length) return $"{target.Mnemonic} has no operand {operand + 1}";
        Operand op;
        try { op = SlcFormat.ParseOperand(address); }
        catch (FormatException ex) { return ex.Message; }
        if (!op.IsAddress) return $"{address} is not an address";
        var role = spec.Roles[operand];
        var err = ProgramVerifier.CheckOperand(p, file, spec, role, op, p.SourceKind == ProgramSourceKind.Slc).FirstOrDefault(x => x.Item1 == Severity.Error);
        if (err.Item2 is not null)
            return $"{address} does not fit {target.Mnemonic} operand {operand + 1} ({role}): {err.Item2}";
        return null;
    }

    /// <summary>Replace one operand (returns the new instruction, which takes the old one's place).</summary>
    public static Instruction SetOperand(Rung rung, Instruction target, int operand, string address)
    {
        var ops = target.Operands.ToList();
        if (operand < 0 || operand >= ops.Count) throw new InvalidOperationException($"{target.Mnemonic} has no operand {operand + 1}");
        ops[operand] = SlcFormat.ParseOperand(address);
        var n = new Instruction(target.Mnemonic, ops, new Dictionary<string, string?>(target.Params)) { Opcode = target.Opcode, TimeBaseSource = target.TimeBaseSource };
        ReplaceElement(rung, target, n);
        return n;
    }

    /// <summary>The innermost branch whose leg holds target directly, and that leg's index.</summary>
    public static (Branch Branch, int Leg)? EnclosingBranch(List<LadderElement> els, LadderElement target)
    {
        foreach (var e in els)
        {
            if (e is not Branch b) continue;
            for (int l = 0; l < b.Legs.Count; l++)
            {
                if (b.Legs[l].Any(x => ReferenceEquals(x, target))) return (b, l);
                var inner = EnclosingBranch(b.Legs[l], target);
                if (inner is not null) return inner;
            }
        }
        return null;
    }

    /// <summary>Branch around selection: replace target with a 2-leg branch, target on leg 0 and an empty leg 1.</summary>
    public static Branch WrapInBranch(Rung rung, LadderElement target)
    {
        var loc = Locate(rung.Elements, target) ?? throw new InvalidOperationException("selected instruction is not in the rung");
        // Item 11: branching around an output is allowed (parallel outputs on separate legs, help 201309).
        var b = new Branch(new[] { new List<LadderElement> { target }, new List<LadderElement>() });
        loc.Owner[loc.Index] = b;
        return b;
    }

    /// <summary>Append an empty leg to a branch; returns its index.</summary>
    public static int AddBranchLeg(Rung rung, Branch b)
    {
        if (Locate(rung.Elements, b) is null) throw new InvalidOperationException("selected branch is not in the rung");
        b.Legs.Add(new List<LadderElement>());
        return b.Legs.Count - 1;
    }

    /// <summary>Remove one leg (and its instructions). A branch left with one leg is flattened into its owner;
    /// one left with no legs is removed.</summary>
    public static void DeleteBranchLeg(Rung rung, Branch b, int leg)
    {
        var loc = Locate(rung.Elements, b) ?? throw new InvalidOperationException("selected branch is not in the rung");
        if (leg < 0 || leg >= b.Legs.Count) throw new InvalidOperationException("branch leg does not exist");
        b.Legs.RemoveAt(leg);
        if (b.Legs.Count == 0) loc.Owner.RemoveAt(loc.Index);
        else if (b.Legs.Count == 1) { var keep = b.Legs[0]; loc.Owner.RemoveAt(loc.Index); loc.Owner.InsertRange(loc.Index, keep); }
    }

    public static void ReplaceElement(Rung rung, LadderElement target, LadderElement with)
    {
        var loc = Locate(rung.Elements, target) ?? throw new InvalidOperationException("selected instruction is not in the rung");
        loc.Owner[loc.Index] = with;
    }

    /// <summary>Extend an existing B, N, T, C or R data file with zero words so the element exists.
    /// Never creates a file and never extends O, I, S or F.</summary>
    public static bool EnsureElement(LadderProgram p, Operand op)
    {
        if (!op.IsAddress || op.FileType is not ('B' or 'N' or 'T' or 'C' or 'R')) return false;
        if (!p.Data.TryGetValue(op.DataKey, out var df)) return false;
        int need = (op.Element + 1) * df.WordsPerElement;
        if (df.Words.Count >= need) return false;
        while (df.Words.Count < need) df.Words.Add(0);
        p.Notes.Add($"{op.DataKey} extended to {df.ElementCount} elements for {op.Text()}");
        return true;
    }

    /// <summary>Set timer or counter preset and accum in the data table (where the processor keeps them).</summary>
    public static void SetPresetAccum(LadderProgram p, Operand element, int pre, int acc)
    {
        var df = p.Data[element.DataKey];
        int b = element.Element * df.WordsPerElement;
        df.Words[b + 1] = pre & 0xFFFF; df.Words[b + 2] = acc & 0xFFFF;
    }

    /// <summary>Set timer CTL bits 8/9 to match a time base, as RSLogix does in project data
    /// (bit 8 = 0.001 s, bit 9 = 1.0 s, neither = 0.01 s; RM001D p.167-168 "internal use"). Status bits 15/14/13 are kept.</summary>
    public static void SetTimerCtlTimeBase(LadderProgram p, Operand element, string? timeBase)
    {
        if (timeBase is null || !p.Data.TryGetValue(element.DataKey, out var df) || element.FileType != 'T') return;
        int b = element.Element * df.WordsPerElement;
        df.Words[b] = FileTypes.WithTimerCtlTimeBase(df.Words[b], timeBase) & 0xFFFF;
    }

    // ---------------- save and export ----------------

    public static string DefaultSaveName(string sourcePath, DateTime now)
    {
        var dir = File.Exists(sourcePath) ? Path.GetDirectoryName(Path.GetFullPath(sourcePath))! : Path.GetFullPath(sourcePath);
        var baseName = File.Exists(sourcePath) ? Path.GetFileNameWithoutExtension(sourcePath) : Path.GetFileName(Path.TrimEndingDirectorySeparator(sourcePath));
        return Path.Combine(dir, $"{baseName}_edit_{now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture)}.SLC");
    }

    public static string SidecarPath(string slcPath) =>
        Path.Combine(Path.GetDirectoryName(slcPath) ?? "", Path.GetFileNameWithoutExtension(slcPath) + "_RUNGS.txt");

    /// <summary>The .EAS sidecar written by the last SaveAsSlc (symbols and descriptions), or null when none.</summary>
    public string? LastEasPath { get; private set; }

    /// <summary>Save As .SLC plus a RUNGS.txt sidecar with the rung comments. Refuses to overwrite any existing file.</summary>
    public (string Slc, string Sidecar) SaveAsSlc(string path, SlcFormat.WriteOptions? opt = null)
    {
        var full = Path.GetFullPath(path);
        if (!full.EndsWith(".slc", StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException("Save As writes .SLC only");
        if (ProtectedPaths.Contains(full)) throw new InvalidOperationException("refusing to overwrite a source file");
        if (WorkCopy.Refuse(full) is string wc) throw new InvalidOperationException(wc);
        var side = SidecarPath(full);
        if (File.Exists(full)) throw new InvalidOperationException($"{full} already exists; choose a new name (this editor never overwrites)");
        if (File.Exists(side)) throw new InvalidOperationException($"{side} already exists; choose a new name");
        var eas = Path.ChangeExtension(full, ".EAS");
        bool writeEas = Program.Docs.Symbols.Count > 0 || Program.Docs.Descriptions.Count > 0 || Program.Docs.DataFileComments.Count > 0;
        if (writeEas && File.Exists(eas)) throw new InvalidOperationException($"{eas} already exists; choose a new name");
        var ctl = ControllerSidecar.PathFor(full);
        bool writeCtl = Program.ControllerCatalog is not null;
        if (writeCtl && File.Exists(ctl)) throw new InvalidOperationException($"{ctl} already exists; choose a new name");
        var text = SlcFormat.Write(Program, opt);
        var rungs = DocsLoader.WriteRungsTxt(Program, $"{Program.Name} rung list written by the Studio 500 Logic editor (offline). Type each line after \"Type:\" into an empty rung.");
        using (var fs = new FileStream(full, FileMode.CreateNew, FileAccess.Write)) { var b = Encoding.Latin1.GetBytes(text); fs.Write(b); }
        using (var fs = new FileStream(side, FileMode.CreateNew, FileAccess.Write)) { var b = Encoding.Latin1.GetBytes(rungs); fs.Write(b); }
        LastEasPath = null;
        if (writeEas)
        {
            using (var fs = new FileStream(eas, FileMode.CreateNew, FileAccess.Write)) { var b = Encoding.Latin1.GetBytes(DocsLoader.WriteEas(Program)); fs.Write(b); }
            LastEasPath = eas;
        }
        if (writeCtl) ControllerSidecar.Write(full, Program.ControllerCatalog!, createNew: true);
        if (Program.DataFileAttributes.Count > 0 || Program.ProgramFileAttributes.Count > 0 || Program.RevisionNote is not null || Program.RevisionVersion is not null) DataFileSidecar.Save(Program, full, createNew: true);
        _savedByUs.Add(full);
        CurrentPath = full;
        Dirty = false;
        return (full, side);
    }

    /// <summary>Timestamped backup next to path, e.g. NAME.SLC.20261123-194530.bak.</summary>
    public static string BackupPath(string path, DateTime now)
        => Path.GetFullPath(path) + "." + now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + ".bak";

    static string UniquePath(string wanted)
    {
        if (!File.Exists(wanted)) return wanted;
        for (int i = 2; i < 100; i++)
        {
            string alt = wanted + "-" + i.ToString(CultureInfo.InvariantCulture);
            if (!File.Exists(alt)) return alt;
        }
        throw new InvalidOperationException("too many backups already exist for " + wanted);
    }

    /// <summary>
    /// Save the program, including edited DATA values, to path (or CurrentPath). If that file
    /// already exists and this document has not yet saved to it, copy it to a timestamped .bak
    /// beside it first. Never overwrites an existing file without that backup. After a successful
    /// save, CurrentPath is path and Dirty is false.
    /// </summary>
    public (string Slc, string? Backup, string Sidecar) Save(string? path = null, DateTime? now = null, SlcFormat.WriteOptions? opt = null)
    {
        var dest = path ?? CurrentPath;
        if (string.IsNullOrWhiteSpace(dest))
            throw new InvalidOperationException("Save needs a path; use Save As to choose a file name.");
        var full = Path.GetFullPath(dest);
        if (!full.EndsWith(".slc", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Save writes .SLC only");
        if (WorkCopy.Refuse(full) is string wc) throw new InvalidOperationException(wc);
        var when = now ?? DateTime.Now;
        var side = SidecarPath(full);
        var eas = Path.ChangeExtension(full, ".EAS");
        bool hasDocs = Program.Docs.Symbols.Count > 0 || Program.Docs.Descriptions.Count > 0 || Program.Docs.DataFileComments.Count > 0;
        // Rewrite an existing .EAS even when every symbol was cleared, so Save does not leave a stale sidecar.
        bool writeEas = hasDocs || File.Exists(eas);
        string? bak = null;
        if (File.Exists(full) && !_savedByUs.Contains(full))
        {
            bak = UniquePath(BackupPath(full, when));
            File.Copy(full, bak);
            if (File.Exists(side)) File.Copy(side, UniquePath(BackupPath(side, when)));
            if (File.Exists(eas)) File.Copy(eas, UniquePath(BackupPath(eas, when)));
            var ctlOld = ControllerSidecar.PathFor(full);
            if (File.Exists(ctlOld)) File.Copy(ctlOld, UniquePath(BackupPath(ctlOld, when)));
            var dfOld = DataFileSidecar.PathFor(full);
            if (File.Exists(dfOld)) File.Copy(dfOld, UniquePath(BackupPath(dfOld, when)));
        }
        var text = SlcFormat.Write(Program, opt);
        var rungs = DocsLoader.WriteRungsTxt(Program, $"{Program.Name} rung list written by the Studio 500 Logic editor (offline). Type each line after \"Type:\" into an empty rung.");
        File.WriteAllBytes(full, Encoding.Latin1.GetBytes(text));
        File.WriteAllBytes(side, Encoding.Latin1.GetBytes(rungs));
        LastEasPath = null;
        if (writeEas)
        {
            File.WriteAllBytes(eas, Encoding.Latin1.GetBytes(DocsLoader.WriteEas(Program)));
            LastEasPath = eas;
        }
        // NAME.controller.json carries the catalog number; an existing one is rewritten (never deleted) when the catalog is cleared.
        if (Program.ControllerCatalog is { } cc) ControllerSidecar.Write(full, cc, createNew: false);
        DataFileSidecar.Save(Program, full, createNew: false);
        _savedByUs.Add(full);
        CurrentPath = full;
        Dirty = false;
        return (full, bak, side);
    }

    /// <summary>Write processor rung bytes for review (never sent anywhere). Refuses when any rung uses an
    /// instruction outside the 12 observed opcodes, a branch shape not observed, or an address the
    /// reference image does not have. Writes into a new folder only.</summary>
    public string ExportBinary(string folder)
    {
        if (BinaryMap is null) throw new InvalidOperationException("no reference upload folder: open one first (its SYS 0 directory gives the data pointers)");
        var full = Path.GetFullPath(folder);
        if (Directory.Exists(full) || File.Exists(full)) throw new InvalidOperationException($"{full} already exists; export writes a new folder only");
        var problems = new List<string>();
        var blobs = new List<(ProgramFile F, byte[] B)>();
        foreach (var f in Program.Files)
        {
            foreach (var r in f.Rungs)
            {
                try { BinaryCodec.EncodeRung(r.Elements, BinaryMap); }
                catch (Exception ex) when (ex is NotObservedException or KeyError) { problems.Add($"LAD {f.Number} rung {r.Number}: {ex.Message}"); }
            }
            if (problems.Count == 0) blobs.Add((f, BinaryCodec.EncodeLadderFile(f, BinaryMap)));
        }
        if (problems.Count > 0)
            throw new NotObservedException("binary output refused (only the 12 opcodes seen in the BENCH_R0 uploads are encoded: " +
                string.Join(", ", BinaryCodec.MnemonicToOpcode.Keys.Order()) + "):\n" + string.Join("\n", problems));
        Directory.CreateDirectory(full);
        var rep = new StringBuilder();
        rep.AppendLine("Ladder rung bytes exported by the Studio 500 Logic editor. OFFLINE REVIEW ONLY.");
        rep.AppendLine("These files were not sent anywhere. They are not a downloadable image: the SYS 0 directory,");
        rep.AppendLine("the LAD directory tail words and the program checksum (SYS 0 0x2A) are not regenerated.");
        rep.AppendLine($"Pointer map from: {BinaryMapSource}");
        rep.AppendLine($"Program source: {Program.Source}");
        rep.AppendLine();
        foreach (var (f, b) in blobs)
        {
            var name = $"file{f.Number:00}_type22_lad{f.Number}.bin";
            File.WriteAllBytes(Path.Combine(full, name), b);
            rep.AppendLine($"{name}: {b.Length} bytes, {f.Rungs.Count} rungs + END, SHA256 {Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(b)).ToLowerInvariant()}");
            int off = 0;
            foreach (var (raw, cs) in BinaryCodec.SplitRungs(b))
            {
                rep.AppendLine($"  @{off,4} len {raw.Length,3} csum 0x{cs:X4} {Convert.ToHexString(raw).ToLowerInvariant()}");
                off += raw.Length;
            }
        }
        File.WriteAllText(Path.Combine(full, "export-report.txt"), rep.ToString());
        return full;
    }
}
