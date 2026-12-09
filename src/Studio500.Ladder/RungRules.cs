// Copyright (c) Bartlow Enterprises. All rights reserved.
// Output rule for RSLogix 500 rungs (item 11, final). the owner, 11/24/2026: "output instructions can
// never be in series, ever, and no instructions can ever be to the right of an output instruction."
// Outputs on separate parallel branch legs are allowed, as in RSLogix 500 Micro help topic 201309:
//   SOR XIO I:000/00 BST OTE O:000/00 NXB OTE O:000/01 BND EOR
// Rule: on every rung and every branch leg, once an output instruction appears (directly, or inside any leg of a
// branch), nothing may follow it in that sequence. Violations are a Verify Error, the editor refuses the placement,
// and Download / Accept Rung Edit are blocked. There is no severity switch.
// OSR, OSF and ONS are not outputs for this rule (they are in-line one-shots that pass power to the right).
// Verify wording CONFIRMED (RSLogix capture o1, 2026-11-24, rung XIC B12:0 OTE B3:0 OTE B3:0):
// "Rung 4 Ins 2: ERROR: Invalid Output instruction position!", Ins = 0-based instruction index across the rung,
// pointing at the instruction that is out of position. The editor's refusal text below is Logic's own (longer).
// The old 'one output per rung' rule and its 'parallel legs' Info note are removed.
namespace Studio500.Ladder;

public enum OutputRuleProblem { None, NoOutput, RightOfOutput }

public sealed record OutputRuleResult(OutputRuleProblem Problem, string Message, Instruction? Offending = null, int InsIndex = -1)
{
    public bool Ok => Problem == OutputRuleProblem.None;
}

public static class RungRules
{
    /// <summary>In-line one-shots: listed as Output side in InstructionTable (OSR, OSF) or Input (ONS), never outputs for this rule.</summary>
    public static readonly IReadOnlySet<string> NotOutputs = new HashSet<string>(StringComparer.Ordinal) { "OSR", "OSF", "ONS" };

    public static bool IsOutput(Instruction i) =>
        !NotOutputs.Contains(i.Mnemonic) && InstructionTable.All.TryGetValue(i.Mnemonic, out var s) && s.Side == InstructionSide.Output;

    /// <summary>RSLogix 500 Verify text (RSLogix capture o1, 2026-11-24).</summary>
    public const string InvalidOutputPosition = "Invalid Output instruction position!";

    /// <summary>"Rung 4 Ins 2: ERROR: Invalid Output instruction position!"</summary>
    public static string VerifyText(int rung, int ins) => $"Rung {rung} Ins {ins}: ERROR: {InvalidOutputPosition}";

    /// <summary>0-based index of ins among the rung's instructions in left-to-right text order (branch markers not
    /// counted; whether RSLogix counts BST/NXB/BND in Ins is UNCONFIRMED, the capture had no branch).</summary>
    public static int InsIndex(List<LadderElement> rung, Instruction ins)
    {
        int i = 0;
        foreach (var x in All(rung)) { if (ReferenceEquals(x, ins)) return i; i++; }
        return -1;
    }

    /// <summary>Logic's editor refusal text (longer than RSLogix's Verify text, kept as an improvement).</summary>
    public static string RightOfOutputMessage(Instruction output, LadderElement next)
        => $"{Describe(next)} is to the right of output {output}: no instruction can be to the right of an output instruction, and outputs are never in series (put parallel outputs on separate branch legs)";

    static string Describe(LadderElement e) => e is Instruction i ? i.ToString() : "a branch";

    static IEnumerable<Instruction> All(List<LadderElement> els) => ProgramVerifier.Walk(els).Select(x => x.Ins);

    /// <summary>Check a rung. An empty rung or a rung with no output returns NoOutput (a Warning in Verify; Accept needs an output).</summary>
    public static OutputRuleResult CheckOutputs(List<LadderElement> els)
    {
        var bad = FirstRightOfOutput(els, out _, out var badEl);
        if (bad is not null)
        {
            var ins = badEl as Instruction ?? (badEl is Branch br ? All(new List<LadderElement> { br }).FirstOrDefault() : null);
            return new(OutputRuleProblem.RightOfOutput, bad, ins, ins is null ? -1 : InsIndex(els, ins));
        }
        if (!All(els).Any(IsOutput))
            return new(OutputRuleProblem.NoOutput, "rung has no output instruction");
        return new(OutputRuleProblem.None, "");
    }

    /// <summary>First violation in a sequence (rung or leg), or null. lastOutput: an output in this sequence (or in a branch in it).</summary>
    static string? FirstRightOfOutput(List<LadderElement> seq, out Instruction? lastOutput, out LadderElement? offending)
    {
        lastOutput = null; offending = null;
        foreach (var e in seq)
        {
            if (lastOutput is not null) { offending = e; return RightOfOutputMessage(lastOutput, e); }
            if (e is Instruction i) { if (IsOutput(i)) lastOutput = i; continue; }
            if (e is Branch b)
                foreach (var leg in b.Legs)
                {
                    var r = FirstRightOfOutput(leg, out var lo, out var off);
                    if (r is not null) { offending = off; return r; }
                    lastOutput ??= lo;
                }
        }
        return null;
    }

    /// <summary>For a palette click or drop while building a rung: refuse anything to the right of an output. A rung
    /// with no output yet is fine.</summary>
    public static string? PlacementProblem(List<LadderElement> after)
    {
        var r = CheckOutputs(after);
        return r.Problem is OutputRuleProblem.None or OutputRuleProblem.NoOutput ? null : r.Message;
    }
}

/// <summary>Rung health for the canvas (2026-11-23, output rule updated): a rung is healthy when
/// it has at least one output, nothing to the right of an output, and no rung-level Verify error; with a binary map loaded, a rung that
/// cannot be encoded as processor bytes is unhealthy too. A new empty rung is unhealthy until an output is added.</summary>
public static class RungHealth
{
    public static Dictionary<int, List<string>> Problems(LadderProgram p, int file, AddressMap? binaryMap = null)
    {
        var o = new Dictionary<int, List<string>>();
        var f = p.FindFile(file);
        if (f is null) return o;
        var issues = ProgramVerifier.Verify(p, binaryMap);
        for (int i = 0; i < f.Rungs.Count; i++)
        {
            var r = f.Rungs[i]; var l = new List<string>();
            if (r.NotVerified is not null) { l.Add("not verified: " + r.NotVerified); if (r.Elements.Count == 0) { o[i] = l; continue; } }
            var c = RungRules.CheckOutputs(r.Elements);
            if (c.Problem == OutputRuleProblem.NoOutput) l.Add(r.Elements.Count == 0 ? "empty rung: add an output instruction" : "no output instruction");
            else if (!c.Ok) l.Add(c.Message);
            foreach (var v in issues.Where(v => v.File == file && v.Rung == r.Number))
                if (v.Severity == Severity.Error || (binaryMap is not null && v.Message.StartsWith("not encodable", StringComparison.Ordinal)))
                    if (!l.Contains(v.Message)) l.Add(v.Message);
            if (l.Count > 0) o[i] = l;
        }
        return o;
    }
}
