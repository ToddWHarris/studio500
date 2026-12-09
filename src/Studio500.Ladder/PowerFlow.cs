// Copyright (c) Bartlow Enterprises. All rights reserved.
// Rung power-flow and instruction truth for read-only online highlighting.
// No network code. Same result on Linux and Windows.
namespace Studio500.Ladder;

public static class PowerFlow
{
    /// <summary>Instructions that have power-in and evaluate true (energized), like RSLogix green highlight.</summary>
    public static HashSet<LadderElement> Energized(List<LadderElement> elements, LiveTable live)
    {
        var hot = new HashSet<LadderElement>();
        Walk(elements, powerIn: true, live, hot);
        return hot;
    }

    static bool Walk(List<LadderElement> els, bool powerIn, LiveTable live, HashSet<LadderElement> hot)
    {
        bool p = powerIn;
        foreach (var e in els)
        {
            if (e is Instruction ins)
            {
                bool conducts = p && Truth(ins, live) == true;
                if (conducts) hot.Add(ins);
                p = conducts;
            }
            else if (e is Branch br)
            {
                bool any = false;
                foreach (var leg in br.Legs)
                    any |= Walk(leg, p, live, hot);
                p = p && any;
            }
        }
        return p;
    }

    /// <summary>True if the instruction itself is logically true. Null if a needed value has not been read yet.</summary>
    public static bool? Truth(Instruction ins, LiveTable live)
    {
        string m = ins.Mnemonic;
        var ops = ins.Operands;
        return m switch
        {
            "XIC" or "ONS" or "OSR" or "OSF" => FirstBit(ops, live),
            "XIO" => FirstBit(ops, live) is bool b ? !b : null,
            "OTE" or "OTL" or "OTU" => true, // coil follows power-in (run mode bit matches)
            "TON" or "TOF" or "RTO" or "CTU" or "CTD" or "RES" or "HSC" or "RHC" or "RTA" => true,
            "MOV" or "MVM" or "COP" or "FLL" or "CLR" or "NEG" or "AND" or "OR" or "XOR" or "NOT"
                or "ADD" or "SUB" or "MUL" or "DIV" or "SQR" or "SCL" or "SCP"
                or "IIM" or "IOM" or "REF"
                or "JMP" or "LBL" or "JSR" or "SBR" or "RET" or "MCR" or "TND" or "SUS" => true,
            "EQU" => Cmp(ops, live, (a, b) => a == b),
            "NEQ" => Cmp(ops, live, (a, b) => a != b),
            "LES" => Cmp(ops, live, (a, b) => a < b),
            "LEQ" => Cmp(ops, live, (a, b) => a <= b),
            "GRT" => Cmp(ops, live, (a, b) => a > b),
            "GEQ" => Cmp(ops, live, (a, b) => a >= b),
            "LIM" => Lim(ops, live),
            "MEQ" => Meq(ops, live),
            _ => true,
        };
    }

    static bool? FirstBit(List<Operand> ops, LiveTable live)
    {
        var a = ops.FirstOrDefault(o => o.IsAddress);
        return a is null ? null : live.Bit(a);
    }

    static int? Num(Operand o, LiveTable live)
    {
        if (o.Kind == OperandKind.Immediate)
        {
            if (int.TryParse(o.Value, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var n))
                return n;
            return null;
        }
        if (!o.IsAddress) return null;
        if (o.IsBit) return live.Bit(o) is bool b ? (b ? 1 : 0) : null;
        return live.Signed(o);
    }

    static bool? Cmp(List<Operand> ops, LiveTable live, Func<int, int, bool> f)
    {
        if (ops.Count < 2) return null;
        var a = Num(ops[0], live); var b = Num(ops[1], live);
        if (a is null || b is null) return null;
        return f(a.Value, b.Value);
    }

    // LIM Low Test High: true when Low <= Test <= High (1763-RM001D).
    static bool? Lim(List<Operand> ops, LiveTable live)
    {
        if (ops.Count < 3) return null;
        var lo = Num(ops[0], live); var t = Num(ops[1], live); var hi = Num(ops[2], live);
        if (lo is null || t is null || hi is null) return null;
        return lo.Value <= t.Value && t.Value <= hi.Value;
    }

    // MEQ Source Mask Compare: (Source & Mask) == (Compare & Mask).
    static bool? Meq(List<Operand> ops, LiveTable live)
    {
        if (ops.Count < 3) return null;
        var s = Num(ops[0], live); var m = Num(ops[1], live); var c = Num(ops[2], live);
        if (s is null || m is null || c is null) return null;
        return (s.Value & m.Value) == (c.Value & m.Value);
    }
}
