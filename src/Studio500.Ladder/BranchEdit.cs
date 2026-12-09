// Copyright (c) Bartlow Enterprises. All rights reserved.
// (Logic 1.11.0, and "Duplicating it's functions will be good"): branch editing as in
// RSLogix 500. Words and rules from help 199367 (Enter a branch), 199352 (Branch structures), 199640 (Target Letter,
// branch extending), 199349 (right-click menus) and 199875 (shortcuts). No extras.
//   Insert New Branch / Append New Branch: an empty branch to the left / right of the selected instruction.
//   Append New Branch on a branch leg: a nested branch inside that leg (nested branches: maximum four).
//   Extend Branch Leg Up / Extend Branch Leg Down: a parallel leg above / below (parallel branches: maximum 75).
//   Delete on a leg: the leg and all instructions on it. Delete on the right leg: the whole structure.
//   Move Branch End Point: letters A, B, C... mark where the right leg can go; the left leg cannot move.
//   Move branch leg: up or down among the parallel legs, or out into series at an insert point.
//   Copy a leg or the whole structure; Paste in front of the selected instruction.
// UNCONFIRMED against a running RSLogix 500 (no capture): the menu order, the Target Letter dialog layout, what Paste
// of a single leg does, and whether Extend Branch Leg Up is offered on the top leg (Logic refuses it: the top leg is
// the rung itself).
namespace Studio500.Ladder;

public static class BranchEdit
{
    public const string InsertNewBranch = "Insert New Branch";
    public const string AppendNewBranch = "Append New Branch";
    public const string ExtendUp = "Extend Branch Leg Up";
    public const string ExtendDown = "Extend Branch Leg Down";
    public const string MoveEndPoint = "Move Branch End Point";
    public const string AppendInstruction = "Append Instruction";
    public const string TargetLetterTitle = "Target Letter";
    public const string BranchIcon = "Branch";
    /// <summary>Help 199352: "Nested branches are limited to a maximum of four."</summary>
    public const int MaxNested = 4;
    /// <summary>Help 199352: "Parallel Branches are limited to a maximum of 75."</summary>
    public const int MaxParallel = 75;
    public const string NestedLimit = "Nested branches are limited to a maximum of four.";
    public const string ParallelLimit = "Parallel Branches are limited to a maximum of 75.";
    public const string TopLegIsRung = "The top leg of a branch is the rung itself; use Extend Branch Leg Down on it, or Extend Branch Leg Up on a lower leg.";
    public const string LeftLegFixed = "You cannot move the left branch leg.";

    /// <summary>A new branch as RSLogix places it: two empty legs, closed right after its left leg.</summary>
    public static Branch NewBranch() => new(new[] { new List<LadderElement>(), new List<LadderElement>() });

    /// <summary>Nesting level of a list in the rung: 0 for the rung itself, 1 inside a top-level branch, and so on.</summary>
    public static int DepthOf(List<LadderElement> rung, List<LadderElement> owner)
    {
        if (ReferenceEquals(rung, owner)) return 0;
        foreach (var b in rung.OfType<Branch>())
            foreach (var leg in b.Legs)
            {
                int d = DepthOf(leg, owner);
                if (d >= 0) return d + 1;
            }
        return -1;
    }

    /// <summary>Deepest branch nesting inside an element (1 for a branch with no branch inside it).</summary>
    public static int Height(LadderElement e) => e is Branch b ? 1 + b.Legs.SelectMany(l => l).Select(Height).DefaultIfEmpty(0).Max() : 0;

    static void CheckNest(Rung rung, List<LadderElement> owner, LadderElement adding)
    {
        int d = DepthOf(rung.Elements, owner);
        if (d < 0) throw new InvalidOperationException("the insert point is not on this rung");
        if (d + Height(adding) > MaxNested) throw new InvalidOperationException(NestedLimit);
    }

    /// <summary>Insert New Branch (append = false) puts an empty branch to the left of the selected instruction;
    /// Append New Branch (append = true) to its right (help 199367). With a branch selected it goes before / after that
    /// whole structure. With only the rung selected the branch goes at the start of the rung.</summary>
    public static Branch AddNewBranch(Rung rung, LadderElement? anchor, bool append)
    {
        var b = NewBranch();
        if (anchor is null) { rung.Elements.Insert(0, b); return b; }
        var loc = LadderDocument.Locate(rung.Elements, anchor) ?? throw new InvalidOperationException("the selected instruction is not in the rung");
        CheckNest(rung, loc.Owner, b);
        loc.Owner.Insert(append ? loc.Index + 1 : loc.Index, b);
        return b;
    }

    /// <summary>Append New Branch on a branch leg (help 199352 Nested Branch): a new branch structure at the start of
    /// that leg, inside the original branch.</summary>
    public static Branch AppendNestedBranch(Rung rung, Branch outer, int leg)
    {
        CheckLeg(rung, outer, leg);
        var b = NewBranch();
        CheckNest(rung, outer.Legs[leg], b);
        outer.Legs[leg].Insert(0, b);
        return b;
    }

    static void CheckLeg(Rung rung, Branch b, int leg)
    {
        if (LadderDocument.Locate(rung.Elements, b) is null) throw new InvalidOperationException("the selected branch is not in the rung");
        if (leg < 0 || leg >= b.Legs.Count) throw new InvalidOperationException("that branch leg no longer exists");
    }

    /// <summary>Extend Branch Leg Up / Down (help 199352 Parallel Branch): an empty parallel leg above or below the
    /// selected leg. Returns the new leg's index.</summary>
    public static int ExtendLeg(Rung rung, Branch b, int leg, bool up)
    {
        CheckLeg(rung, b, leg);
        if (up && leg == 0) throw new InvalidOperationException(TopLegIsRung);
        if (b.Legs.Count >= MaxParallel) throw new InvalidOperationException(ParallelLimit);
        int at = up ? leg : leg + 1;
        b.Legs.Insert(at, new List<LadderElement>());
        return at;
    }

    /// <summary>Delete on a leg's left corner: the leg and every instruction on it (help 199352 Left Leg (Delete)).
    /// The top leg is the rung: deleting it keeps the lower legs as the branch (the next leg moves up).</summary>
    public static void DeleteLeg(Rung rung, Branch b, int leg)
    {
        CheckLeg(rung, b, leg);
        LadderDocument.DeleteBranchLeg(rung, b, leg);
    }

    /// <summary>Delete on the right leg: the entire branch structure, including nested and parallel branches.</summary>
    public static void DeleteStructure(Rung rung, Branch b)
    {
        var loc = LadderDocument.Locate(rung.Elements, b) ?? throw new InvalidOperationException("the selected branch is not in the rung");
        loc.Owner.RemoveAt(loc.Index);
    }

    /// <summary>One place the right leg can move to. Keep = how many of the top leg's instructions stay inside;
    /// Take = how many instructions after the branch move inside. Exactly one of them changes.</summary>
    public sealed record EndPoint(string Letter, int Keep, int Take, List<LadderElement> GapOwner, int GapIndex, bool Current)
    {
        public string Describe(LadderProgram? p) => Current ? "where the branch ends now" : Take > 0
            ? "after " + Text(GapOwner[GapIndex - 1], p)
            : Keep == 0 ? "right after the left leg (nothing on the top leg)" : "after " + Text(GapOwner[GapIndex - 1], p);
        static string Text(LadderElement e, LadderProgram? p) => e is Instruction i ? i.Mnemonic + (i.Operands.Count > 0 ? " " + i.Operands[0].Text() : "") : "the branch";
    }

    /// <summary>Every place the right leg can go, left to right, lettered A, B, C ... (help 199640). The top leg can
    /// give up instructions (they move after the branch) or take in the instructions that follow the branch.</summary>
    public static List<EndPoint> EndPoints(Rung rung, Branch b)
    {
        var loc = LadderDocument.Locate(rung.Elements, b) ?? throw new InvalidOperationException("the selected branch is not in the rung");
        var o = new List<EndPoint>();
        var top = b.Legs[0];
        int n = 0;
        string L() { int k = n++; return k < 26 ? ((char)('A' + k)).ToString() : "A" + (char)('A' + k - 26); }
        for (int keep = 0; keep <= top.Count; keep++) o.Add(new EndPoint(L(), keep, 0, top, keep, keep == top.Count));
        for (int take = 1; loc.Index + take < loc.Owner.Count; take++) o.Add(new EndPoint(L(), top.Count, take, loc.Owner, loc.Index + 1 + take, false));
        return o;
    }

    /// <summary>Move Branch End Point to one of the lettered places. The output rule still applies (RungRules).</summary>
    public static void MoveEnd(Rung rung, Branch b, EndPoint to)
    {
        var loc = LadderDocument.Locate(rung.Elements, b) ?? throw new InvalidOperationException("the selected branch is not in the rung");
        var top = b.Legs[0];
        if (to.Current) return;
        if (to.Take > 0)
        {
            var moved = loc.Owner.GetRange(loc.Index + 1, to.Take);
            loc.Owner.RemoveRange(loc.Index + 1, to.Take);
            top.AddRange(moved);
        }
        else
        {
            var moved = top.GetRange(to.Keep, top.Count - to.Keep);
            top.RemoveRange(to.Keep, top.Count - to.Keep);
            loc.Owner.InsertRange(loc.Index + 1, moved);
        }
        if (RungRules.PlacementProblem(rung.Elements) is { } why)
            throw new InvalidOperationException("Branch end not moved: " + why + ".");
    }

    /// <summary>Move a branch leg up or down among the parallel legs (help 199352 Move branch leg, small boxes).
    /// The top leg is the rung itself and stays where it is.</summary>
    public static void MoveLeg(Rung rung, Branch b, int leg, int toLeg)
    {
        CheckLeg(rung, b, leg);
        if (leg == 0 || toLeg == 0) throw new InvalidOperationException("The top leg is the rung itself; move a lower leg.");
        if (toLeg < 0 || toLeg >= b.Legs.Count) throw new InvalidOperationException("that branch leg does not exist");
        var l = b.Legs[leg]; b.Legs.RemoveAt(leg); b.Legs.Insert(toLeg, l);
    }

    /// <summary>Move a branch leg into series at an insert point (help 199352 Move branch leg, big boxes): its
    /// instructions leave the branch and go in line at that point.</summary>
    public static void MoveLegToSeries(Rung rung, Branch b, int leg, List<LadderElement> owner, int index)
    {
        CheckLeg(rung, b, leg);
        if (leg == 0) throw new InvalidOperationException("The top leg is the rung itself; move a lower leg.");
        var items = b.Legs[leg];
        if (b.Legs.Any(l => ReferenceEquals(l, owner)) && ReferenceEquals(b.Legs[leg], owner)) throw new InvalidOperationException("drop the leg somewhere else on the rung");
        if (items.SelectMany(e => e is Branch x ? new[] { x }.Concat(Inner(x)) : Array.Empty<Branch>()).Any(x => x.Legs.Any(l => ReferenceEquals(l, owner) || Contains(l, owner))))
            throw new InvalidOperationException("a leg cannot be moved into itself");
        var moved = items.ToList();
        // remember the insert point by neighbour, since removing the leg may flatten the branch into the owner
        LadderElement? before = index > 0 && index - 1 < owner.Count ? owner[index - 1] : null;
        LadderElement? after = index < owner.Count ? owner[index] : null;
        LadderDocument.DeleteBranchLeg(rung, b, leg);
        if (before is not null && LadderDocument.Locate(rung.Elements, before) is { } lb) lb.Owner.InsertRange(lb.Index + 1, moved);
        else if (after is not null && LadderDocument.Locate(rung.Elements, after) is { } la) la.Owner.InsertRange(la.Index, moved);
        else owner.InsertRange(0, moved);
        if (RungRules.PlacementProblem(rung.Elements) is { } why)
            throw new InvalidOperationException("Branch leg not moved: " + why + ".");
    }

    static IEnumerable<Branch> Inner(Branch b) => b.Legs.SelectMany(l => l.OfType<Branch>()).SelectMany(x => new[] { x }.Concat(Inner(x)));
    static bool Contains(List<LadderElement> l, List<LadderElement> owner) => l.OfType<Branch>().Any(x => x.Legs.Any(y => ReferenceEquals(y, owner) || Contains(y, owner)));

    /// <summary>What Copy puts on Logic's branch clipboard: a whole structure (right leg) or one leg (left corner).</summary>
    public sealed record Clip(Branch? Structure, List<LadderElement>? Leg)
    {
        public string What => Structure is not null ? "branch" : "branch leg";
    }

    public static Clip CopyStructure(Branch b) => new((Branch)b.Clone(), null);
    public static Clip CopyLeg(Branch b, int leg) => new(null, b.Legs[leg].Select(e => e.Clone()).ToList());

    /// <summary>Paste in front of the selected instruction (help 199349 Ctrl+V), or at the start of the rung when only
    /// the rung is selected. A whole structure pastes as a branch. A single leg pastes as a new parallel leg below the
    /// selected leg when a leg is selected, otherwise its instructions go in line (UNCONFIRMED: not captured).</summary>
    public static void Paste(Rung rung, Clip clip, LadderElement? anchor, int? leg)
    {
        if (clip.Leg is not null && anchor is Branch lb && leg is int k)
        {
            CheckLeg(rung, lb, k);
            if (lb.Legs.Count >= MaxParallel) throw new InvalidOperationException(ParallelLimit);
            var nl = clip.Leg.Select(e => e.Clone()).ToList();
            lb.Legs.Insert(k + 1, nl);
            foreach (var x in nl) CheckNestAt(rung, nl, x);
        }
        else
        {
            var items = clip.Structure is not null ? new List<LadderElement> { clip.Structure.Clone() } : clip.Leg!.Select(e => e.Clone()).ToList();
            List<LadderElement> owner; int at;
            if (anchor is null) { owner = rung.Elements; at = 0; }
            else
            {
                var loc = LadderDocument.Locate(rung.Elements, anchor) ?? throw new InvalidOperationException("the selected instruction is not in the rung");
                owner = loc.Owner; at = loc.Index;
            }
            foreach (var x in items) CheckNest(rung, owner, x);
            owner.InsertRange(at, items);
        }
        if (RungRules.PlacementProblem(rung.Elements) is { } why)
            throw new InvalidOperationException("Not pasted here: " + why + ".");
    }

    static void CheckNestAt(Rung rung, List<LadderElement> owner, LadderElement x)
    {
        int d = DepthOf(rung.Elements, owner);
        if (d + Height(x) > MaxNested) throw new InvalidOperationException(NestedLimit);
    }
}
