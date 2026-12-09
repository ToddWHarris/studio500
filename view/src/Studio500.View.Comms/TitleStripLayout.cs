namespace Studio500.View.Comms;

/// <summary>
/// Positions for the title strip (machine name stacked above the screen title, optional Test Run
/// controls, WHY NOT RUNNING?, Help, compact Back/Forward arrows, comms pill, date) at 1280 or 1024. Used by MainWindow so the
/// comms pill (EMULATOR / NO COMMS / PLC READ ONLY / PLC) never covers the Help button.
/// the 0.3.0 canvas placed the pill at x=813, width 168, over the Help button at x=762, width 64.
/// </summary>
public static class TitleStripLayout
{
    public const int Width = 1280;
    public const int WidthNarrow = 1024;
    public const int Height = 64;
    public const int Margin = 10;
    public const int Gap = 6;
    /// <summary>Legacy single-line name column (0.3.12.6 stacks name above title, so Name and Title share the left width).</summary>
    public const int NameW = 200;
    public const int WhyW = 132;
    public const int HelpW = 52;
    public const int BackW = 34;
    public const int ForwardW = 34;
    public const int StopW = 52;
    public const int BadgeW = 84;
    /// <summary>Wide enough for the longest pill label, "PLC READ ONLY", at 15 px bold with compact padding.</summary>
    public const int PillW = 168;
    /// <summary>0.4.2: wide enough for "2026-11-27 22:11:19" at 14 px bold (it was clipped at 168).</summary>
    public const int DateW = 176;
    /// <summary>0.3.12.1: the 2x2 running-status indicator (28x28) between Help and the comms pill.</summary>
    public const int RunW = 28;
    public const int RunTop = 18;
    public const int TitleMinW = 96;
    public const int BtnH = 48;
    public const int PillH = 32;
    public const int NameH = 20;
    public const int TitleH = 32;
    public const int DateH = 40;
    public const int BtnTop = 8;
    public const int PillTop = 16;
    public const int TitleTop = 26;
    public const int NameTop = 4;
    public const int DateTop = 12;
    public const double NameFont = 13;
    public const double TitleFont = 22;

    public static readonly string[] PillLabels = ["NO COMMS", "EMULATOR", "PLC READ ONLY", "PLC"];

    public readonly record struct Slot(string Id, double X, double Y, double W, double H)
    {
        public double Right => X + W;
        public double Bottom => Y + H;
        public bool Intersects(Slot o) =>
            X < o.Right - 0.5 && Right > o.X + 0.5 && Y < o.Bottom - 0.5 && Bottom > o.Y + 0.5;
    }

    public sealed class Layout
    {
        public int StripWidth { get; init; } = Width;
        public required Slot Name { get; init; }
        public required Slot Title { get; init; }
        public Slot? Badge { get; init; }
        public Slot? Stop { get; init; }
        public required Slot Why { get; init; }
        public required Slot Back { get; init; }
        public required Slot Forward { get; init; }
        public required Slot Help { get; init; }
        public required Slot Pill { get; init; }
        public required Slot Run { get; init; }
        public required Slot Date { get; init; }

        public IEnumerable<Slot> All
        {
            get
            {
                yield return Name;
                yield return Title;
                if (Badge is { } b) yield return b;
                if (Stop is { } s) yield return s;
                yield return Why;
                yield return Back;
                yield return Forward;
                yield return Help;
                yield return Pill;
                yield return Run;
                yield return Date;
            }
        }
    }

    public static Layout Compute(bool testRun) => Compute(testRun, Width);

    public static Layout Compute(bool testRun, int width)
    {
        if (width < 1) width = Width;
        double right = width - Margin;
        var date = new Slot("date", right - DateW, DateTop, DateW, DateH);
        right = date.X - Gap;
        var pill = new Slot("pill", right - PillW, PillTop, PillW, PillH);
        right = pill.X - Gap;
        var run = new Slot("run", right - RunW, RunTop, RunW, RunW);
        right = run.X - Gap;
        var help = new Slot("help", right - HelpW, BtnTop, HelpW, BtnH);
        right = help.X - Gap;
        var forward = new Slot("forward", right - ForwardW, BtnTop, ForwardW, BtnH);
        right = forward.X - Gap;
        var back = new Slot("back", right - BackW, BtnTop, BackW, BtnH);
        right = back.X - Gap;
        var why = new Slot("why", right - WhyW, BtnTop, WhyW, BtnH);
        right = why.X - Gap;
        Slot? stop = null, badge = null;
        if (testRun)
        {
            stop = new Slot("stop", right - StopW, BtnTop, StopW, BtnH);
            right = stop.Value.X - Gap;
            badge = new Slot("testrun", right - BadgeW, PillTop, BadgeW, PillH);
            right = badge.Value.X - Gap;
        }
        // 0.3.12.6: station name on a compact top line, bold screen title underneath, sharing the leftover left width
        // so "LINE 1 STATION 10 LEFT" and "OVERVIEW" are not truncated at 1024 or 1280.
        double titleW = right - Margin;
        if (titleW < TitleMinW)
            throw new InvalidOperationException("Title strip has no room for the screen title (testRun=" + testRun + ", width=" + width + ").");
        var name = new Slot("name", Margin, NameTop, titleW, NameH);
        var title = new Slot("title", Margin, TitleTop, titleW, TitleH);
        return new Layout
        {
            StripWidth = width,
            Name = name, Title = title, Badge = badge, Stop = stop,
            Why = why, Back = back, Forward = forward, Help = help, Pill = pill, Run = run, Date = date
        };
    }

    /// <summary>Null if every slot is inside the strip and no two overlap (name and title stack, so they share X but not Y).</summary>
    public static string? Overlap(Layout layout)
    {
        int width = layout.StripWidth > 0 ? layout.StripWidth : Width;
        var a = layout.All.ToArray();
        for (int i = 0; i < a.Length; i++)
            for (int j = i + 1; j < a.Length; j++)
                if (a[i].Intersects(a[j]))
                    return a[i].Id + " overlaps " + a[j].Id +
                           $" ({a[i].X},{a[i].Y} {a[i].W}x{a[i].H} vs {a[j].X},{a[j].Y} {a[j].W}x{a[j].H})";
        foreach (var s in a)
        {
            if (s.X < 0 || s.Right > width || s.Y < 0 || s.Bottom > Height)
                return s.Id + " is outside the " + width + "x" + Height + " title strip";
        }
        return null;
    }

    /// <summary>Conservative pixel estimate for whether a label fits a slot (bold sans at the given size).</summary>
    public static int EstimateTextWidth(string text, double fontSize, bool bold = true) =>
        (int)Math.Ceiling((text ?? "").Length * fontSize * (bold ? 0.64 : 0.55) + 2);

    public static bool TitleFits(Layout layout, string station, string screen) =>
        EstimateTextWidth(station, NameFont, true) <= layout.Name.W
        && EstimateTextWidth(screen, TitleFont, true) <= layout.Title.W;
}
