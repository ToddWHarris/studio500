using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Studio500.View.Comms;

/// <summary>Kinds of reference inside a binding (docs/view-designer-parity.md 3.2).</summary>
public enum RefKind { Plc, Tag, Sys, Prop }

/// <summary>One reference: ::PLC.B3:0/2, ::Tags.NAME, ::Local:HMIDevice.Display.CurrentScreenName, or Element.Property.
/// Extended is the .@Field suffix (Description, Symbol, Name, Units, Min, Max, State0, State1).</summary>
public sealed record RefToken(RefKind Kind, string Text, string RefName, string Path, string? Extended)
{
    /// <summary>For Prop: the element id (Path is "Element.Property").</summary>
    public string Element => Kind == RefKind.Prop ? Path[..Path.IndexOf('.')] : "";
    public string Property => Kind == RefKind.Prop ? Path[(Path.IndexOf('.') + 1)..] : "";
}

public sealed class ExprSyntaxException(string message, int position) : Exception(message)
{
    public int Position { get; } = position;
}

/// <summary>Raised during evaluation when a value is missing (no data, bad quality, divide by zero, domain error).</summary>
public sealed class ExprNoDataException(string why) : Exception(why);

public abstract record ExprNode;
public sealed record NumNode(double Value) : ExprNode;
public sealed record StrNode(string Value) : ExprNode;
public sealed record RefNode(RefToken Ref) : ExprNode;
public sealed record UnaryNode(string Op, ExprNode A) : ExprNode;
public sealed record BinaryNode(string Op, ExprNode A, ExprNode B) : ExprNode;
public sealed record CondNode(ExprNode Cond, ExprNode A, ExprNode B) : ExprNode;
public sealed record CallNode(string Name, IReadOnlyList<ExprNode> Args) : ExprNode;

/// <summary>Supplies reference values to the evaluator. Return false when there is no data.</summary>
public interface IRefSource
{
    bool TryGet(RefToken r, out object? value);
}

/// <summary>
/// View Designer style expressions (VDH 11.01 "Expression examples"): numeric and string literals, :: tag references,
/// Element.Property, + - * / % and unary minus, == != &lt; &gt; &lt;= &gt;=, &amp;&amp; || !, bitwise &amp; | ^ &lt;&lt; &gt;&gt; ~,
/// IIF(c, a, b) and c ? a : b, and the VD functions ABS, ACOS/ARCCOS, ASIN/ARCSIN, ATAN/ARCTAN, COS, LOG, LOG10, SIN, SQRT,
/// TAN, TRUNC, POW, TOLOWER, TOUPPER, in the spellings VD lists. A pure evaluator: no reflection, no scripting engine.
/// A PLC address keeps its slash, so division needs a space before it: "::PLC.N7:11 / 2" divides, "::PLC.N7:11/2" is bit 2.
/// </summary>
public static class Expr
{
    public const string TagsRef = "Tags";
    public const string SysRef = "Local:HMIDevice";
    public static readonly string[] ExtendedFields = ["Description", "Symbol", "Name", "Units", "Min", "Max", "State0", "State1"];

    // name (as typed) -> canonical function name and arity. Spellings are exactly the ones VD Help lists.
    static readonly Dictionary<string, (string Fn, int Arity)> Functions = BuildFunctions();
    static Dictionary<string, (string, int)> BuildFunctions()
    {
        var d = new Dictionary<string, (string, int)>(StringComparer.Ordinal);
        void Add(string fn, int arity, params string[] names) { foreach (var n in names) d[n] = (fn, arity); }
        Add("IIF", 3, "IIF", "Iif", "iif");
        Add("ABS", 1, "ABS", "Abs", "abs");
        Add("ACOS", 1, "ARCCOS", "arccos", "ACOS", "acos");
        Add("ASIN", 1, "ARCSIN", "arcsin", "ASIN", "asin");
        Add("ATAN", 1, "ARCTAN", "arctan", "ATAN", "atan");
        Add("COS", 1, "COS", "Cos", "cos");
        Add("LOG", 1, "LOG", "Log", "log");
        Add("LOG10", 1, "LOG10", "Log10", "log10");
        Add("SIN", 1, "SIN", "Sin", "sin");
        Add("SQRT", 1, "SQRT", "Sqrt", "sqrt");
        Add("TAN", 1, "TAN", "Tan", "tan");
        Add("TRUNC", 1, "TRUNC", "Trunc", "trunc");
        Add("POW", 2, "POW", "pow");
        Add("TOLOWER", 1, "TOLOWER", "ToLower", "tolower");
        Add("TOUPPER", 1, "TOUPPER", "ToUpper", "toupper");
        return d;
    }

    public static IEnumerable<string> FunctionNames => Functions.Keys.Where(k => k.All(c => !char.IsLower(c)));

    // ---------------- lexer ----------------
    enum T { Num, Str, Ref, Ident, Op, LParen, RParen, Comma, Question, Colon, End }
    readonly record struct Tok(T Kind, string Text, int Pos, double Num = 0, RefToken? Ref = null);

    static readonly Regex RxTagName = new(@"\G[A-Za-z_][A-Za-z0-9_]*", RegexOptions.Compiled);
    static readonly Regex RxSysPath = new(@"\G[A-Za-z][A-Za-z0-9_]*(\[\d+\])?(\.[A-Za-z][A-Za-z0-9_]*(\[\d+\])?)*", RegexOptions.Compiled);
    static readonly Regex RxAddr = new(@"\G[A-Za-z]{1,2}\d*:\d+(\.\d+)?(\.(PRE|ACC|LEN|POS|pre|acc|len|pos))?(/\w+)?", RegexOptions.Compiled);
    static readonly Regex RxRefName = new(@"\G[A-Za-z_][A-Za-z0-9_]*(:[A-Za-z_][A-Za-z0-9_]*)?", RegexOptions.Compiled);
    static readonly Regex RxNum = new(@"\G(\d+\.?\d*|\.\d+)([eE]-?\d+)?", RegexOptions.Compiled);
    static readonly Regex RxExt = new(@"\G\.@([A-Za-z0-9]+)", RegexOptions.Compiled);

    /// <summary>Parse one reference starting at "::" (s[i] == ':' and s[i+1] == ':'). Returns the token and the end index.</summary>
    public static (RefToken Ref, int End) ReadRef(string s, int i)
    {
        int start = i;
        i += 2;
        var mn = RxRefName.Match(s, i);
        if (!mn.Success) throw new ExprSyntaxException("a reference needs a name after ::", i);
        var name = mn.Value;
        i += mn.Length;
        if (i >= s.Length || s[i] != '.') throw new ExprSyntaxException($"expected '.' after ::{name}", i);
        i++;
        RefKind kind; string path;
        if (name.Equals(TagsRef, StringComparison.OrdinalIgnoreCase))
        {
            var m = RxTagName.Match(s, i);
            if (!m.Success) throw new ExprSyntaxException("a Tag Database name starts with a letter", i);
            kind = RefKind.Tag; path = m.Value; i += m.Length; name = TagsRef;
        }
        else if (name.Equals(SysRef, StringComparison.OrdinalIgnoreCase))
        {
            var m = RxSysPath.Match(s, i);
            if (!m.Success) throw new ExprSyntaxException("expected a system tag name after ::Local:HMIDevice.", i);
            kind = RefKind.Sys; path = m.Value; i += m.Length; name = SysRef;
        }
        else
        {
            var m = RxAddr.Match(s, i);
            if (!m.Success) throw new ExprSyntaxException($"expected a PLC address after ::{name}. (for example ::{name}.B3:0/2)", i);
            string canon;
            try { canon = SlcAddress.Parse(m.Value).Canonical; }
            catch (Exception e) { throw new ExprSyntaxException($"bad PLC address {m.Value}: {e.Message}", i); }
            kind = RefKind.Plc; path = canon; i += m.Length;
        }
        string? ext = null;
        var me = RxExt.Match(s, i);
        if (me.Success)
        {
            ext = ExtendedFields.FirstOrDefault(f => f.Equals(me.Groups[1].Value, StringComparison.OrdinalIgnoreCase))
                  ?? throw new ExprSyntaxException($"unknown extended property .@{me.Groups[1].Value} (use {string.Join(", ", ExtendedFields)})", i);
            i += me.Length;
        }
        return (new RefToken(kind, s[start..i], name, path, ext), i);
    }

    static List<Tok> Lex(string s)
    {
        var list = new List<Tok>();
        int i = 0;
        while (true)
        {
            while (i < s.Length && char.IsWhiteSpace(s[i])) i++;
            if (i >= s.Length) { list.Add(new Tok(T.End, "", i)); return list; }
            char c = s[i];
            if (c == ':' && i + 1 < s.Length && s[i + 1] == ':')
            {
                var (r, end) = ReadRef(s, i);
                list.Add(new Tok(T.Ref, s[i..end], i, Ref: r)); i = end; continue;
            }
            if (char.IsDigit(c) || (c == '.' && i + 1 < s.Length && char.IsDigit(s[i + 1])))
            {
                var m = RxNum.Match(s, i);
                if (m.Value.Length > 1 && m.Value[0] == '0' && char.IsDigit(m.Value[1]))
                    throw new ExprSyntaxException("leading zeros are not supported (" + m.Value + ")", i);
                if (!double.TryParse(m.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var d))
                    throw new ExprSyntaxException("bad number " + m.Value, i);
                list.Add(new Tok(T.Num, m.Value, i, d)); i += m.Length; continue;
            }
            if (c == '"')
            {
                int j = s.IndexOf('"', i + 1);
                if (j < 0) throw new ExprSyntaxException("a string needs a closing double quote", i);
                list.Add(new Tok(T.Str, s[(i + 1)..j], i)); i = j + 1; continue;
            }
            if (char.IsLetter(c) || c == '_')
            {
                int j = i;
                while (j < s.Length && (char.IsLetterOrDigit(s[j]) || s[j] == '_')) j++;
                // Element.Property
                if (j + 1 < s.Length && s[j] == '.' && (char.IsLetter(s[j + 1]) || s[j + 1] == '_'))
                {
                    int k = j + 1;
                    while (k < s.Length && (char.IsLetterOrDigit(s[k]) || s[k] == '_')) k++;
                    var path = s[i..k];
                    list.Add(new Tok(T.Ref, path, i, Ref: new RefToken(RefKind.Prop, path, "", path, null))); i = k; continue;
                }
                list.Add(new Tok(T.Ident, s[i..j], i)); i = j; continue;
            }
            string? op = null;
            foreach (var o in new[] { "&&", "||", "==", "!=", "<=", ">=", "<<", ">>", "+", "-", "*", "/", "%", "<", ">", "!", "~", "&", "|", "^" })
                if (string.CompareOrdinal(s, i, o, 0, o.Length) == 0) { op = o; break; }
            if (op is not null) { list.Add(new Tok(T.Op, op, i)); i += op.Length; continue; }
            switch (c)
            {
                case '(': list.Add(new Tok(T.LParen, "(", i)); i++; continue;
                case ')': list.Add(new Tok(T.RParen, ")", i)); i++; continue;
                case ',': list.Add(new Tok(T.Comma, ",", i)); i++; continue;
                case '?': list.Add(new Tok(T.Question, "?", i)); i++; continue;
                case ':': list.Add(new Tok(T.Colon, ":", i)); i++; continue;
            }
            throw new ExprSyntaxException($"unexpected character '{c}'", i);
        }
    }

    // ---------------- parser ----------------
    sealed class P(List<Tok> t)
    {
        int _i;
        Tok Peek => t[_i];
        Tok Next() => t[_i++];
        bool IsOp(params string[] ops) => Peek.Kind == T.Op && ops.Contains(Peek.Text);

        public ExprNode ParseAll()
        {
            if (Peek.Kind == T.End) throw new ExprSyntaxException("empty expression", 0);
            var n = Cond();
            if (Peek.Kind != T.End) throw new ExprSyntaxException($"unexpected '{Peek.Text}'", Peek.Pos);
            return n;
        }

        ExprNode Cond()
        {
            var c = Bin(0);
            if (Peek.Kind != T.Question) return c;
            Next();
            var a = Cond();
            if (Peek.Kind != T.Colon) throw new ExprSyntaxException("expected ':' in condition ? a : b", Peek.Pos);
            Next();
            var b = Cond();   // right associative
            return new CondNode(c, a, b);
        }

        static readonly string[][] Levels =
        [
            ["||"], ["&&"], ["|"], ["^"], ["&"], ["==", "!="], ["<", "<=", ">", ">="], ["<<", ">>"], ["+", "-"], ["*", "/", "%"],
        ];

        ExprNode Bin(int level)
        {
            if (level >= Levels.Length) return Unary();
            var left = Bin(level + 1);
            while (IsOp(Levels[level]))
            {
                var op = Next().Text;
                var right = Bin(level + 1);
                left = new BinaryNode(op, left, right);
            }
            return left;
        }

        ExprNode Unary()
        {
            if (IsOp("-", "!", "~")) { var op = Next().Text; return new UnaryNode(op, Unary()); }
            if (IsOp("+")) { Next(); return Unary(); }
            return Primary();
        }

        ExprNode Primary()
        {
            var tok = Next();
            switch (tok.Kind)
            {
                case T.Num: return new NumNode(tok.Num);
                case T.Str: return new StrNode(tok.Text);
                case T.Ref: return new RefNode(tok.Ref!);
                case T.LParen:
                {
                    var n = Cond();
                    if (Peek.Kind != T.RParen) throw new ExprSyntaxException("expected ')'", Peek.Pos);
                    Next();
                    return n;
                }
                case T.Ident:
                {
                    if (Peek.Kind != T.LParen)
                        throw new ExprSyntaxException($"unknown name '{tok.Text}' (tags start with ::, element properties are Element.Property)", tok.Pos);
                    if (!Functions.TryGetValue(tok.Text, out var fn))
                        throw new ExprSyntaxException($"unknown function '{tok.Text}' (function names are case-sensitive: {string.Join(", ", FunctionNames)})", tok.Pos);
                    Next();
                    var args = new List<ExprNode>();
                    if (Peek.Kind != T.RParen)
                    {
                        args.Add(Cond());
                        while (Peek.Kind == T.Comma) { Next(); args.Add(Cond()); }
                    }
                    if (Peek.Kind != T.RParen) throw new ExprSyntaxException("expected ')' after function arguments", Peek.Pos);
                    Next();
                    if (args.Count != fn.Arity) throw new ExprSyntaxException($"{tok.Text} takes {fn.Arity} argument(s), not {args.Count}", tok.Pos);
                    return new CallNode(fn.Fn, args);
                }
                case T.End: throw new ExprSyntaxException("the expression ends too early", tok.Pos);
                default: throw new ExprSyntaxException($"unexpected '{tok.Text}'", tok.Pos);
            }
        }
    }

    public static ExprNode Parse(string text) => new P(Lex(text ?? "")).ParseAll();

    public static bool TryParse(string text, out ExprNode? node, out string? error)
    {
        try { node = Parse(text); error = null; return true; }
        catch (ExprSyntaxException e) { node = null; error = $"{e.Message} (at {e.Position + 1})"; return false; }
    }

    public static IEnumerable<RefToken> Refs(ExprNode n)
    {
        switch (n)
        {
            case RefNode r: yield return r.Ref; break;
            case UnaryNode u: foreach (var x in Refs(u.A)) yield return x; break;
            case BinaryNode b: foreach (var x in Refs(b.A)) yield return x; foreach (var x in Refs(b.B)) yield return x; break;
            case CondNode c: foreach (var x in Refs(c.Cond)) yield return x; foreach (var x in Refs(c.A)) yield return x; foreach (var x in Refs(c.B)) yield return x; break;
            case CallNode f: foreach (var a in f.Args) foreach (var x in Refs(a)) yield return x; break;
        }
    }

    // ---------------- evaluator ----------------
    /// <summary>Evaluate. A lone reference returns the raw value (bool, short, float, string ...) so displays look exactly
    /// as with a direct address. Anything else returns a double or a string. Throws ExprNoDataException when a value is missing.</summary>
    public static object Evaluate(ExprNode n, IRefSource src)
    {
        if (n is RefNode r) return Get(r.Ref, src);
        return Eval(n, src);
    }

    /// <summary>Evaluate; null when there is no data or a runtime error.</summary>
    public static object? TryEvaluate(ExprNode n, IRefSource src)
    {
        try { return Evaluate(n, src); } catch (ExprNoDataException) { return null; }
    }

    static object Get(RefToken r, IRefSource src) =>
        src.TryGet(r, out var v) && v is not null ? v : throw new ExprNoDataException("no data for " + r.Text);

    static object Eval(ExprNode n, IRefSource src)
    {
        switch (n)
        {
            case NumNode x: return x.Value;
            case StrNode x: return x.Value;
            case RefNode x: return Norm(Get(x.Ref, src));
            case UnaryNode u:
            {
                var a = Eval(u.A, src);
                return u.Op switch
                {
                    "-" => -Num(a),
                    "!" => Truth(a) ? 0.0 : 1.0,
                    "~" => (double)~Int(a),
                    _ => throw new ExprNoDataException("op " + u.Op),
                };
            }
            case CondNode c:
                return Truth(Eval(c.Cond, src)) ? Eval(c.A, src) : Eval(c.B, src);
            case BinaryNode b:
            {
                if (b.Op == "&&") return Truth(Eval(b.A, src)) && Truth(Eval(b.B, src)) ? 1.0 : 0.0;
                if (b.Op == "||") return Truth(Eval(b.A, src)) || Truth(Eval(b.B, src)) ? 1.0 : 0.0;
                var a = Eval(b.A, src); var d = Eval(b.B, src);
                switch (b.Op)
                {
                    case "+":
                        if (a is string || d is string) return Text(a) + Text(d);
                        return Num(a) + Num(d);
                    case "-": return Num(a) - Num(d);
                    case "*": return Num(a) * Num(d);
                    case "/": { var q = Num(d); if (q == 0) throw new ExprNoDataException("divide by zero"); return Num(a) / q; }
                    case "%": { var q = Num(d); if (q == 0) throw new ExprNoDataException("divide by zero"); return Num(a) % q; }
                    case "==": return Compare(a, d) == 0 ? 1.0 : 0.0;
                    case "!=": return Compare(a, d) != 0 ? 1.0 : 0.0;
                    case "<": return Compare(a, d) < 0 ? 1.0 : 0.0;
                    case "<=": return Compare(a, d) <= 0 ? 1.0 : 0.0;
                    case ">": return Compare(a, d) > 0 ? 1.0 : 0.0;
                    case ">=": return Compare(a, d) >= 0 ? 1.0 : 0.0;
                    case "&": return (double)(Int(a) & Int(d));
                    case "|": return (double)(Int(a) | Int(d));
                    case "^": return (double)(Int(a) ^ Int(d));
                    case "<<": return (double)(Int(a) << (int)Int(d));
                    case ">>": return (double)(Int(a) >> (int)Int(d));
                }
                throw new ExprNoDataException("op " + b.Op);
            }
            case CallNode f:
            {
                if (f.Name == "IIF") return Truth(Eval(f.Args[0], src)) ? Eval(f.Args[1], src) : Eval(f.Args[2], src);
                var a = Eval(f.Args[0], src);
                double r = f.Name switch
                {
                    "ABS" => Math.Abs(Num(a)),
                    "ACOS" => Math.Acos(Num(a)),
                    "ASIN" => Math.Asin(Num(a)),
                    "ATAN" => Math.Atan(Num(a)),
                    "COS" => Math.Cos(Num(a)),
                    "LOG" => Math.Log(Num(a)),
                    "LOG10" => Math.Log10(Num(a)),
                    "SIN" => Math.Sin(Num(a)),
                    "SQRT" => Math.Sqrt(Num(a)),
                    "TAN" => Math.Tan(Num(a)),
                    "TRUNC" => Math.Truncate(Num(a)),
                    "POW" => Math.Pow(Num(a), Num(Eval(f.Args[1], src))),
                    "TOLOWER" => double.NaN,
                    "TOUPPER" => double.NaN,
                    _ => throw new ExprNoDataException("function " + f.Name),
                };
                if (f.Name == "TOLOWER") return Text(a).ToLowerInvariant();
                if (f.Name == "TOUPPER") return Text(a).ToUpperInvariant();
                if (double.IsNaN(r) || double.IsInfinity(r)) throw new ExprNoDataException(f.Name + " out of range");
                return r;
            }
        }
        throw new ExprNoDataException("unknown node");
    }

    /// <summary>Raw PLC / tag values to double or string (bool 1/0).</summary>
    public static object Norm(object v) => v switch
    {
        string s => s,
        bool b => b ? 1.0 : 0.0,
        short s => (double)s,
        int i => (double)i,
        long l => (double)l,
        float f => (double)f,
        double d => d,
        ushort u => (double)u,
        byte by => (double)by,
        _ => Convert.ToString(v, CultureInfo.InvariantCulture) ?? "",
    };

    public static double Num(object v)
    {
        v = Norm(v);
        if (v is double d) return d;
        if (double.TryParse((string)v, NumberStyles.Float, CultureInfo.InvariantCulture, out var x)) return x;
        throw new ExprNoDataException("a string is not a number here");
    }

    static long Int(object v) => (long)Math.Truncate(Num(v));

    /// <summary>VD rule: a condition is numeric or Boolean, 0 is false and nonzero is true. A string condition is not supported.</summary>
    public static bool Truth(object v)
    {
        v = Norm(v);
        if (v is string) throw new ExprNoDataException("a string cannot be a condition");
        return (double)v != 0;
    }

    static int Compare(object a, object b)
    {
        a = Norm(a); b = Norm(b);
        if (a is string sa && b is string sb) return string.CompareOrdinal(sa, sb);
        return Num(a).CompareTo(Num(b));
    }

    /// <summary>Display text for a value: integral doubles without decimals, others up to 3 decimals, invariant culture.</summary>
    public static string Text(object v)
    {
        v = Norm(v);
        if (v is string s) return s;
        var d = (double)v;
        if (Math.Abs(d - Math.Round(d)) < 1e-9 && Math.Abs(d) < 1e15) return ((long)Math.Round(d)).ToString(CultureInfo.InvariantCulture);
        return d.ToString("0.###", CultureInfo.InvariantCulture);
    }
}
