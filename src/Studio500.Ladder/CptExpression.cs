// Copyright (c) Bartlow Enterprises. All rights reserved.
// CPT Expression text (1766-RM001J-EN-P, June 2023, pp. 156-158). Logic keeps the Expression exactly as RSLogix stores
// and exports it (UNTITLED_R1.SLC rung 41: "CPT N7:2  N7:0 + N7:1  "). This file only checks that every word of it is
// one of the sub instructions of Table 99 (p. 157), a parenthesis, an address or a number. Operator precedence and the
// precision of intermediate results are not stated in the manual, so nothing here evaluates an expression; the
// emulator runs only the single-operation forms whose result the manual fixes (see Studio500Emulator ScanEngine.Logic.cs).
namespace Studio500.Ladder;

public static class CptExpression
{
    /// <summary>Table 99 sub instructions written as words (p. 157). "-" is SUB or NEG, "**" is XPY.</summary>
    public static readonly string[] Words = { "SQR", "NOT", "XOR", "OR", "AND", "TOD", "FRD", "LN", "LOG", "TAN", "SIN", "COS", "ATN", "ASN", "ACS", "ABS", "DEG", "RAD" };
    /// <summary>Table 99 symbols (p. 157).</summary>
    public static readonly string[] Symbols = { "+", "-", "*", "/", "**" };

    public enum Kind { Operand, Word, Symbol, Open, Close }
    public sealed record Token(Kind Kind, string Text, Operand? Operand = null);

    /// <summary>Split the Expression into Table 99 words and symbols, parentheses and operands. Throws FormatException
    /// for anything else.</summary>
    public static List<Token> Lex(string expr)
    {
        var o = new List<Token>();
        int i = 0;
        while (i < expr.Length)
        {
            char c = expr[i];
            if (char.IsWhiteSpace(c)) { i++; continue; }
            if (c == '(') { o.Add(new(Kind.Open, "(")); i++; continue; }
            if (c == ')') { o.Add(new(Kind.Close, ")")); i++; continue; }
            if (c == '*' && i + 1 < expr.Length && expr[i + 1] == '*') { o.Add(new(Kind.Symbol, "**")); i += 2; continue; }
            if (c is '+' or '*' or '/') { o.Add(new(Kind.Symbol, c.ToString())); i++; continue; }
            if (c == '-')
            {
                // A minus directly before a digit after an operator or at the start is a negative constant.
                bool unaryPos = o.Count == 0 || o[^1].Kind is Kind.Symbol or Kind.Open or Kind.Word;
                if (!(unaryPos && i + 1 < expr.Length && char.IsDigit(expr[i + 1]))) { o.Add(new(Kind.Symbol, "-")); i++; continue; }
            }
            int j = i + (c == '-' ? 1 : 0), depth = 0;
            while (j < expr.Length)
            {
                char d = expr[j];
                if (d == '[') depth++;
                else if (d == ']') depth--;
                else if (depth == 0 && (char.IsWhiteSpace(d) || d is '(' or ')' or '+' or '*' or '-' && !(j > i && expr[j - 1] is 'E' or 'e'))) break;
                j++;
            }
            if (j == i) throw new FormatException($"CPT Expression: unexpected '{c}' in \"{expr.Trim()}\"");
            var w = expr[i..j];
            var up = w.ToUpperInvariant();
            if (Words.Contains(up)) o.Add(new(Kind.Word, up));
            else
            {
                Operand op;
                try { op = SlcFormat.ParseOperand(w); }
                catch (FormatException ex) { throw new FormatException($"CPT Expression: {w} is not an address, a number or a Table 99 sub instruction (1766-RM001J p.157): {ex.Message}"); }
                o.Add(new(Kind.Operand, w, op));
            }
            i = j;
        }
        return o;
    }

    /// <summary>Throws FormatException when the Expression has a word Logic cannot name (see Lex) or unbalanced
    /// parentheses. An empty Expression is refused: the manual allows "zero or more lines" (p. 157) but no export
    /// on hand shows how RSLogix writes one.</summary>
    public static void Check(string expr)
    {
        var t = Lex(expr);
        if (t.Count == 0) throw new FormatException("CPT Expression is empty (no RSLogix export on hand shows that form)");
        int depth = 0;
        foreach (var x in t)
        {
            if (x.Kind == Kind.Open) depth++;
            else if (x.Kind == Kind.Close && --depth < 0) throw new FormatException("CPT Expression: ')' without '('");
        }
        if (depth != 0) throw new FormatException("CPT Expression: '(' without ')'");
        if (expr.Length > 255) throw new FormatException("CPT Expression is longer than 255 characters (1766-RM001J p.157)");
    }

    /// <summary>The stored form: one space before and after, as in RSLogix's export ("CPT N7:2  N7:0 + N7:1  ").</summary>
    /// Runs of white space inside are written as one space so the .SLC rung text can be split again (the parser keys on the
    /// two spaces around the Expression).
    public static string Stored(string typed) => " " + System.Text.RegularExpressions.Regex.Replace(typed.Trim(), @"\s+", " ") + " ";

    /// <summary>Operands named in the Expression (cross reference, address checks).</summary>
    public static IEnumerable<Operand> Operands(string expr) => Lex(expr).Where(t => t.Operand is not null).Select(t => t.Operand!);
}
