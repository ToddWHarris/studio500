// Copyright (c) Bartlow Enterprises. All rights reserved.
// The pen picker list: every symbol and every direct address the program uses, as pickable pens. Timers and counters are
// offered as .ACC, .PRE and /DN (the values a trend is usually wanted for). Reads the program only.
namespace Studio500.Ladder;

public sealed record TrendChoice(string Address, string Symbol, string Display);

public static class TrendPick
{
    public static List<TrendChoice> Choices(LadderProgram program, int max = 4000)
    {
        var o = new List<TrendChoice>(); var seen = new HashSet<string>();
        void Add(string addr)
        {
            if (o.Count >= max) return;
            var r = TrendAddress.Resolve(addr, null);
            if (!r.Ok || !seen.Add(r.Address)) return;
            program.Docs.Symbols.TryGetValue(r.Address, out var sym);
            o.Add(new TrendChoice(r.Address, sym ?? "", string.IsNullOrEmpty(sym) ? r.Address : r.Address + "  " + sym));
        }
        foreach (var kv in program.Docs.Symbols.OrderBy(k => k.Value, StringComparer.Ordinal)) Add(kv.Key);
        foreach (var f in program.Files)
            foreach (var rung in f.Rungs)
                foreach (var (ins, _) in ProgramVerifier.Walk(rung.Elements))
                    foreach (var op in ins.Operands)
                    {
                        if (op.Kind != OperandKind.Address || op.IsIndirect || op.HashPrefix || op.BitOnly) continue;
                        if (op.FileType is 'T' or 'C')
                        {
                            string el = op.ElementKey();
                            Add(el + ".ACC"); Add(el + ".PRE"); Add(el + "/DN");
                        }
                        else if (op.FileType is 'R') { string el = op.ElementKey(); Add(el + ".POS"); Add(el + ".LEN"); }
                        else Add(op.Text());
                    }
        return o;
    }
}
