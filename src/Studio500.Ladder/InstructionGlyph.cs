// Copyright (c) Bartlow Enterprises. All rights reserved.
// Own drawings of the compact instruction-toolbar glyphs (contacts, coils, box instructions).
// These are not Rockwell bitmaps. Shared so the Avalonia editor draws the same marks on Linux and Windows.
namespace Studio500.Ladder;

public static class InstructionGlyph
{
    public const int Height = 24;

    public static int WidthFor(string mnemonic)
    {
        if (!InstructionTable.All.TryGetValue(mnemonic, out var s)) return 28;
        if (s.Kind == DrawKind.Box) return Math.Max(32, 8 + mnemonic.Length * 6);
        if (s.Kind == DrawKind.Coil && s.CoilText.Length > 1) return 36;
        return 28;
    }

    public readonly record struct Line(double X1, double Y1, double X2, double Y2, double W = 1.25);
    public readonly record struct Arc(double Cx, double Cy, double R, double W = 1.25);
    public readonly record struct Rect(double X, double Y, double W, double H, double Stroke = 1.2);
    public readonly record struct Text(double X, double Y, double Size, string Value, bool Bold = true);

    public readonly record struct Drawing(
        IReadOnlyList<Line> Lines,
        IReadOnlyList<Arc> Arcs,
        IReadOnlyList<Rect> Rects,
        IReadOnlyList<Text> Texts);

    public static Drawing For(string mnemonic, double width, double height)
    {
        var lines = new List<Line>();
        var arcs = new List<Arc>();
        var rects = new List<Rect>();
        var texts = new List<Text>();
        double mid = height / 2, pad = 2, right = width - pad;
        if (mnemonic == BranchEdit.BranchIcon)
        {
            // the Branch icon (help 199367 "Click the Branch icon"): the rung wire with a parallel leg below it.
            double top = mid - 5, low = mid + 6;
            lines.Add(new(pad, top, right, top));
            lines.Add(new(pad + 5, top, pad + 5, low));
            lines.Add(new(right - 5, top, right - 5, low));
            lines.Add(new(pad + 5, low, right - 5, low));
            return new(lines, arcs, rects, texts);
        }
        if (!InstructionTable.All.TryGetValue(mnemonic, out var spec))
        {
            BoxAt(mnemonic, width, height, lines, rects, texts);
            return new(lines, arcs, rects, texts);
        }
        switch (spec.Kind)
        {
            case DrawKind.Contact:
                Contact(width, mid, pad, right, spec.Slash, lines);
                break;
            case DrawKind.Ons:
                Contact(width, mid, pad, right, slash: false, lines);
                // one-shot mark: a small pulse above the contact
                lines.Add(new(width / 2 - 3, mid - 8, width / 2, mid - 4, 1.1));
                lines.Add(new(width / 2, mid - 4, width / 2 + 3, mid - 8, 1.1));
                break;
            case DrawKind.Coil:
                Coil(width, mid, pad, right, spec.CoilText, lines, arcs, texts);
                break;
            default:
                BoxAt(mnemonic, width, height, lines, rects, texts);
                break;
        }
        return new(lines, arcs, rects, texts);
    }

    static void Contact(double width, double mid, double pad, double right, bool slash, List<Line> lines)
    {
        double x1 = pad + 4, x2 = right - 4;
        lines.Add(new(pad, mid, x1, mid));
        lines.Add(new(x1, mid - 7, x1, mid + 7));
        lines.Add(new(x2, mid - 7, x2, mid + 7));
        lines.Add(new(x2, mid, right, mid));
        if (slash) lines.Add(new(x1 + 1, mid + 7, x2 - 1, mid - 7, 1.35));
    }

    static void Coil(double width, double mid, double pad, double right, string label, List<Line> lines, List<Arc> arcs, List<Text> texts)
    {
        double r = label.Length > 1 ? 8 : 6.5;
        double cx = width / 2;
        lines.Add(new(pad, mid, cx - r, mid));
        lines.Add(new(cx + r, mid, right, mid));
        arcs.Add(new(cx, mid, r));
        if (!string.IsNullOrEmpty(label))
        {
            double size = label.Length > 1 ? 6.5 : 8;
            texts.Add(new(cx, mid, size, label, true));
        }
    }

    static void BoxAt(string mnemonic, double width, double height, List<Line> lines, List<Rect> rects, List<Text> texts)
    {
        double x = 2, y = 3, w = width - 4, h = height - 6;
        rects.Add(new(x, y, w, h, 1.15));
        lines.Add(new(0, height / 2, x, height / 2, 1.0));
        lines.Add(new(x + w, height / 2, width, height / 2, 1.0));
        texts.Add(new(width / 2, height / 2, mnemonic.Length > 3 ? 7 : 8, mnemonic, true));
    }
}
