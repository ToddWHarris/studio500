namespace Studio500.View.Comms;

/// <summary>
/// Minimal RSLogix 500 rung model for read-only "why is it waiting" checks. Parses rung text exactly as in the SLC
/// export (SOR ... EOR) and evaluates power flow on live bit values. Supports XIC/XIO conditions and passes power
/// through output instructions. Comparisons (EQU, GRT, ...) are not evaluated: a rung with one in its condition
/// part is reported as unsupported, never guessed.
/// </summary>
public sealed class Rung
{
    public abstract record Node;
    public sealed record Instr(string Op, string[] Args) : Node;
    public sealed record Branch(List<List<Node>> Alts) : Node;

    static readonly Dictionary<string, int> Ops = new()
    {
        ["XIC"] = 1, ["XIO"] = 1, ["OTE"] = 1, ["OTL"] = 1, ["OTU"] = 1, ["JSR"] = 1, ["MOV"] = 2, ["TON"] = 4, ["TOF"] = 4, ["RTO"] = 4,
        ["CLR"] = 1, ["RES"] = 1, ["CTU"] = 3, ["CTD"] = 3, ["EQU"] = 2, ["NEQ"] = 2, ["GRT"] = 2, ["LES"] = 2, ["GEQ"] = 2, ["LEQ"] = 2,
    };

    public string Ref { get; }
    public string Text { get; }
    public List<Node> Nodes { get; }
    public string? Output { get; }

    public Rung(string reference, string text)
    {
        Ref = reference; Text = text;
        var t = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (t.Length < 2 || t[0] != "SOR" || t[^1] != "EOR") throw new FormatException($"rung {reference}: not SOR ... EOR");
        int i = 1;
        Nodes = Seq(t, ref i, t.Length - 1, false);
        Output = Walk(Nodes).FirstOrDefault(n => n.Op is "OTE" or "OTL")?.Args[0];
    }

    static List<Node> Seq(string[] t, ref int i, int end, bool inBranch)
    {
        var o = new List<Node>();
        while (i < end)
        {
            var k = t[i];
            if (inBranch && (k == "NXB" || k == "BND")) break;
            if (k == "BST")
            {
                i++;
                var alts = new List<List<Node>> { Seq(t, ref i, end, true) };
                while (t[i] == "NXB") { i++; alts.Add(Seq(t, ref i, end, true)); }
                i++; // BND
                o.Add(new Branch(alts));
                continue;
            }
            if (!Ops.TryGetValue(k, out var n)) throw new FormatException($"unknown instruction {k}");
            o.Add(new Instr(k, t[(i + 1)..(i + 1 + n)]));
            i += 1 + n;
        }
        return o;
    }

    public static IEnumerable<Instr> Walk(IEnumerable<Node> nodes)
    {
        foreach (var n in nodes)
            if (n is Instr x) yield return x;
            else foreach (var a in ((Branch)n).Alts) foreach (var y in Walk(a)) yield return y;
    }

    static bool IsCond(string op) => op is "XIC" or "XIO";
    static bool IsCmp(string op) => op is "EQU" or "NEQ" or "GRT" or "LES" or "GEQ" or "LEQ";
    static bool HasOut(Node n) => Walk([n]).Any(x => !IsCond(x.Op) && !IsCmp(x.Op));

    /// <summary>The condition part: nodes before the first node that holds an output.</summary>
    public List<Node> Prefix => Nodes.TakeWhile(n => !HasOut(n)).ToList();
    public bool Supported => !Walk(Prefix).Any(x => IsCmp(x.Op));
    public IEnumerable<string> Addresses => Walk(Nodes).Where(x => IsCond(x.Op)).Select(x => x.Args[0]);

    /// <summary>Power flow through the whole rung; records which JSR targets are energized.</summary>
    public bool Eval(Func<string, bool?> bit, List<int>? jsrOn = null) => Eval(Nodes, true, bit, jsrOn);

    static bool Eval(List<Node> seq, bool power, Func<string, bool?> bit, List<int>? jsr)
    {
        foreach (var n in seq)
        {
            if (n is Branch b) { bool any = false; foreach (var a in b.Alts) any |= Eval(a, power, bit, jsr); power = any; }
            else if (n is Instr x)
            {
                if (x.Op == "XIC") power &= bit(x.Args[0]) == true;
                else if (x.Op == "XIO") power &= bit(x.Args[0]) == false;
                else if (IsCmp(x.Op)) power = false;
                else if (x.Op == "JSR" && power && jsr is not null && int.TryParse(x.Args[0], out var f)) jsr.Add(f);
            }
        }
        return power;
    }

    public sealed record Need(string Address, bool WantOn, bool? Now);

    /// <summary>
    /// Unmet conditions on the easiest path through the condition part. Branch alternatives that hold the rung's own
    /// output (seal-in) are skipped. 'skip' addresses (the START input) are left out of the list.
    /// </summary>
    public List<Need> Unmet(Func<string, bool?> bit, ISet<string>? skip = null) => Unmet(Prefix, bit, skip ?? new HashSet<string>()) ?? [];

    List<Need>? Unmet(List<Node> seq, Func<string, bool?> bit, ISet<string> skip)
    {
        var o = new List<Need>();
        foreach (var n in seq)
        {
            if (n is Instr x && IsCond(x.Op))
            {
                if (skip.Contains(x.Args[0])) continue;
                var v = bit(x.Args[0]); bool want = x.Op == "XIC";
                if (v != want) o.Add(new Need(x.Args[0], want, v));
            }
            else if (n is Branch b)
            {
                List<Need>? best = null;
                foreach (var a in b.Alts)
                {
                    if (Output is not null && Walk(a).Any(y => y.Args.Length > 0 && y.Args[0] == Output)) continue;
                    var u = Unmet(a, bit, skip);
                    if (u is not null && (best is null || u.Count < best.Count)) best = u;
                }
                if (best is null) return null;
                o.AddRange(best);
            }
        }
        return o;
    }

    /// <summary>True when the path needs the given address ON (for example the START input).</summary>
    public bool Needs(string address) => Walk(Prefix).Any(x => x.Op == "XIC" && x.Args[0] == address);
}
