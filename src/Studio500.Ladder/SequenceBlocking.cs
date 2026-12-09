// Copyright (c) Bartlow Enterprises. All rights reserved.
// Active sequence step and the first false instruction on the rung that would advance it.
// Uses PowerFlow.Truth and a live data table (or a recorded snapshot). No network.

namespace Studio500.Ladder;

public sealed record BlockingCondition(
    int File,
    int Rung,
    string Mnemonic,
    string? Address,
    string? Description,
    bool ValueKnown,
    string? Flag,
    string Text);

public sealed record SequenceStepState(
    SequenceEntry Sequence,
    SequenceStep Step,
    bool? Active,
    bool? Done,
    BlockingCondition? Blocking);

public sealed record SequenceSnapshot(
    SequenceDefinition Definition,
    IReadOnlyList<SequenceStepState> Steps,
    SequenceStepState? Primary,
    string? LiveNote);

public static class SequenceBlocking
{
    /// <summary>Evaluate every step. Primary is the last active, not-done step, preferring a sub or red-rabbit sequence over main when both are active.</summary>
    public static SequenceSnapshot Evaluate(
        SequenceDefinition def,
        LadderProgram? program,
        LiveTable? live,
        Func<string, string?>? describe = null)
    {
        var list = new List<SequenceStepState>();
        string? note = live is null ? "No live data table." : null;
        foreach (var seq in def.Sequences)
        {
            foreach (var step in seq.Steps)
            {
                bool? active = Bits(step.ActiveWhen, live, All(step.ActiveWhenMode));
                bool? done = step.DoneWhen.Count == 0 ? false : Bits(step.DoneWhen, live, all: true);
                BlockingCondition? block = null;
                if (active == true && done != true)
                    block = ForStep(step, program, live, describe);
                list.Add(new SequenceStepState(seq, step, active, done, block));
            }
        }
        SequenceStepState? primary = PickPrimary(list);
        return new SequenceSnapshot(def, list, primary, note);
    }

    public static BlockingCondition? ForStep(
        SequenceStep step,
        LadderProgram? program,
        LiveTable? live,
        Func<string, string?>? describe = null)
    {
        if (step.AdvanceFile is not int file || step.AdvanceRung is not int rung)
        {
            if (step.HasFlag || step.AdvanceFile is null || step.AdvanceRung is null)
            {
                return new BlockingCondition(step.AdvanceFile ?? 0, step.AdvanceRung ?? -1, "", null, null, false, step.Flag,
                    step.AdvanceFile is null || step.AdvanceRung is null
                        ? ("Advance rung is " + (step.Flag ?? "UNKNOWN") + ".")
                        : (step.Flag ?? ""));
            }
            return null;
        }
        if (program is null || live is null)
        {
            return new BlockingCondition(file, rung, "", null, null, false, step.Flag,
                live is null ? "No live data table." : "No program loaded.");
        }
        var pf = program.FindFile(file);
        if (pf is null || rung < 0 || rung >= pf.Rungs.Count)
            return new BlockingCondition(file, rung, "", null, null, false, step.Flag, "Advance rung " + file + ":" + rung + " is not in the program.");
        return FirstBlocking(file, rung, pf.Rungs[rung].Elements, live, describe, step.Flag);
    }

    /// <summary>First instruction on the rung that has power in and is not true. Output/action instructions (Truth always true) are not reported as blocking.</summary>
    public static BlockingCondition? FirstBlocking(
        int file,
        int rung,
        List<LadderElement> elements,
        LiveTable live,
        Func<string, string?>? describe = null,
        string? flag = null)
    {
        var hit = Walk(elements, powerIn: true, live);
        if (hit is null) return null;
        var (ins, known) = hit.Value;
        string? addr = ins.Operands.FirstOrDefault(o => o.IsAddress)?.Text();
        string? desc = addr is null || describe is null ? null : describe(addr);
        string text = ins.Mnemonic
            + (addr is null ? "" : " " + addr)
            + (string.IsNullOrWhiteSpace(desc) ? "" : " (" + desc + ")")
            + (known ? " is false" : " is not yet read")
            + ".";
        if (!string.IsNullOrWhiteSpace(flag)) text = flag + ": " + text;
        return new BlockingCondition(file, rung, ins.Mnemonic, addr, desc, known, flag, text);
    }

    static (Instruction Ins, bool Known)? Walk(List<LadderElement> els, bool powerIn, LiveTable live)
    {
        bool p = powerIn;
        foreach (var e in els)
        {
            if (e is Instruction ins)
            {
                var t = PowerFlow.Truth(ins, live);
                if (p && t != true) return (ins, t is not null);
                p = p && t == true;
            }
            else if (e is Branch br)
            {
                if (!p) continue;
                (Instruction Ins, bool Known)? firstBlock = null;
                bool any = false;
                foreach (var leg in br.Legs)
                {
                    var b = Walk(leg, true, live);
                    if (b is null) any = true;
                    else firstBlock ??= b;
                }
                if (any) p = true;
                else return firstBlock;
            }
        }
        return null;
    }

    static SequenceStepState? PickPrimary(List<SequenceStepState> list)
    {
        static int Rank(string role) => role.ToLowerInvariant() switch
        {
            "red-rabbit" or "redrabbit" => 3,
            "sub" => 2,
            "main" => 1,
            _ => 0,
        };
        SequenceStepState? best = null;
        int bestRank = -1;
        foreach (var s in list)
        {
            if (s.Active != true || s.Done == true) continue;
            int r = Rank(s.Sequence.Role);
            if (best is null || r >= bestRank) { best = s; bestRank = r; }
        }
        return best;
    }

    static bool All(string? mode) => !string.Equals(mode, "any", StringComparison.OrdinalIgnoreCase);

    static bool? Bits(List<string> addrs, LiveTable? live, bool all)
    {
        if (addrs is null || addrs.Count == 0) return null;
        if (live is null) return null;
        bool anyTrue = false, anyFalse = false, anyUnknown = false;
        foreach (var a in addrs)
        {
            Operand op;
            try { op = SlcFormat.ParseOperand(a); }
            catch (Exception) { anyUnknown = true; continue; }
            var b = live.Bit(op);
            if (b is null) anyUnknown = true;
            else if (b.Value) anyTrue = true;
            else anyFalse = true;
        }
        if (all)
        {
            if (anyFalse) return false;
            if (anyUnknown) return null;
            return anyTrue;
        }
        if (anyTrue) return true;
        if (anyUnknown) return null;
        return false;
    }
}
