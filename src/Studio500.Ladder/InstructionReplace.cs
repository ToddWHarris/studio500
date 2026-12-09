// Copyright (c) Bartlow Enterprises. All rights reserved.
// Logic 1.14.0 (weekend 5 Dec 2026): "Replace instruction..." on the rung menu. A person changes XIC to XIO, OTE to
// OTL, TON to RTO, EQU to NEQ and so on without retyping the addresses. Only instructions whose operand roles are
// the same, in the same order, on the same side of the rung (input or output) and drawn the same way (InstructionTable roles, cited per instruction from 1763-RM001D / 1766-RM001J), and
// that this program's processor has, are offered. Timer time base is kept across TON/TOF/RTO.
// This is Logic's own convenience; whether RSLogix 500 has the same command is not verified.
namespace Studio500.Ladder;

public static class InstructionReplace
{
    /// <summary>Mnemonics that can replace <paramref name="mnemonic"/> keeping every operand (same roles, same order).</summary>
    public static List<string> Candidates(LadderProgram p, string mnemonic)
    {
        if (!InstructionTable.All.TryGetValue(mnemonic, out var from)) return new();
        return InstructionTable.All.Values
            .Where(s => s.Mnemonic != mnemonic && s.Side == from.Side && s.Kind == from.Kind && s.Roles.SequenceEqual(from.Roles) && s.SlcArgs == from.SlcArgs
                        && s.IsTimer == from.IsTimer && s.IsCounter == from.IsCounter && s.InPalette
                        && InstructionSets.Supports(p, s.Mnemonic, out _))
            .Select(s => s.Mnemonic).OrderBy(m => m, StringComparer.Ordinal).ToList();
    }

    /// <summary>Replace one instruction in a rung (call inside an edit). Returns the new instruction.</summary>
    public static Instruction Replace(LadderProgram p, Rung rung, Instruction target, string mnemonic)
    {
        if (!Candidates(p, target.Mnemonic).Contains(mnemonic))
            throw new InvalidOperationException($"{target.Mnemonic} cannot be replaced by {mnemonic} here (different operands, or not in this processor's instruction list).");
        var with = new Instruction(mnemonic, target.Operands, new Dictionary<string, string?>(target.Params)) { TimeBaseSource = target.TimeBaseSource };
        LadderDocument.ReplaceElement(rung, target, with);
        return with;
    }
}
