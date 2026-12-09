// Copyright (c) Bartlow Enterprises. All rights reserved.
// Studio 500 Logic reports: what to print (sections, ladder files, page range). The report set follows the
// RSLogix 500 print set named in the 5 Dec 2026 brief (ladder listing, cross reference, data table, address/symbol
// database, I/O configuration, processor information, memory usage, program title page). RSLogix 500's own print
// dialog was NOT compared side by side; the section list is the brief's, the layout is ours.
using System.Globalization;

namespace Studio500.Ladder.Reports;

[Flags]
public enum ReportSection
{
    None = 0,
    TitlePage = 1,
    LadderListing = 2,
    CrossReference = 4,
    DataTable = 8,
    SymbolDatabase = 16,
    IoConfiguration = 32,
    ProcessorInfo = 64,
    MemoryUsage = 128,
    All = 255,
}

public static class ReportSections
{
    public static readonly (ReportSection Section, string Name)[] Names =
    {
        (ReportSection.TitlePage, "Program title page"),
        (ReportSection.LadderListing, "Ladder listing (with rung comments, symbols and descriptions)"),
        (ReportSection.CrossReference, "Cross reference"),
        (ReportSection.DataTable, "Data table contents"),
        (ReportSection.SymbolDatabase, "Address / symbol database"),
        (ReportSection.IoConfiguration, "I/O configuration"),
        (ReportSection.ProcessorInfo, "Processor information"),
        (ReportSection.MemoryUsage, "Memory usage"),
    };

    public static string NameOf(ReportSection s) => Names.First(n => n.Section == s).Name;
}

public sealed class ReportOptions
{
    public ReportSection Sections { get; set; } = ReportSection.All;
    /// <summary>Pages to write, as typed: "" or "all", or e.g. "1-3,5,8-". Page numbers count the title page as page 1.</summary>
    public string PageRange { get; set; } = "";
    /// <summary>Ladder listing: program file numbers to print; null prints every program file.</summary>
    public List<int>? LadderFiles { get; set; }
    public bool ShowRungComments { get; set; } = true;
    public bool ShowSymbols { get; set; } = true;
    public bool ShowDescriptions { get; set; } = true;
    public string Title { get; set; } = "";
    public string PreparedBy { get; set; } = "";
    /// <summary>Time printed on the report. Set by the caller so tests are repeatable.</summary>
    public DateTime Printed { get; set; } = DateTime.Now;
    /// <summary>Shown in the page footer, e.g. "Studio 500 Logic 1.16.0".</summary>
    public string Producer { get; set; } = "Studio 500 Logic";
    /// <summary>Ladder listing scale as a percent of "fit to page width". 100 is the previous behavior (each rung is
    /// scaled to the page width). 75, 60 and 50 print smaller rungs so more of them fit on a page. Values outside
    /// 25-100 are clamped by <see cref="ClampLadderScale"/>. The default (60) was chosen so a typical contact label
    /// stays around 5 pt on a letter landscape page, which is still readable, and so the station A program prints in far
    /// fewer pages than the old fit-to-width default.</summary>
    public int LadderScalePercent { get; set; } = LadderScales.DefaultPercent;
}

/// <summary>Allowed ladder scales in the Print / Reports dialog, and the clamp used by the report builder.</summary>
public static class LadderScales
{
    public const int DefaultPercent = 60;
    public const int FitToWidthPercent = 100;
    public const int MinPercent = 25;
    public const int MaxPercent = 100;
    /// <summary>The four choices shown in the dialog: 100% (fit to page width), 75%, 60%, 50%.</summary>
    public static readonly int[] Choices = { 100, 75, 60, 50 };
    public static int Clamp(int percent) => Math.Clamp(percent, MinPercent, MaxPercent);
    public static string Label(int percent) => percent == FitToWidthPercent ? "100% (fit to page width)" : percent + "%";
}

public static class PageRanges
{
    /// <summary>Parse "1-3,5,8-" against <paramref name="total"/> pages. Blank or "all" is every page. A bad entry gives an error and no pages.</summary>
    public static bool TryParse(string? text, int total, out List<int> pages, out string? error)
    {
        pages = new(); error = null;
        var t = (text ?? "").Trim();
        if (t.Length == 0 || t.Equals("all", StringComparison.OrdinalIgnoreCase)) { pages = Enumerable.Range(1, total).ToList(); return true; }
        var set = new SortedSet<int>();
        foreach (var raw in t.Split(',', StringSplitOptions.TrimEntries))
        {
            if (raw.Length == 0) { error = "Empty entry in the page range."; return false; }
            int a, b;
            var dash = raw.IndexOf('-');
            if (dash < 0)
            {
                if (!int.TryParse(raw, NumberStyles.None, CultureInfo.InvariantCulture, out a)) { error = $"\"{raw}\" is not a page number."; return false; }
                b = a;
            }
            else
            {
                var l = raw[..dash].Trim(); var r = raw[(dash + 1)..].Trim();
                a = 1; b = total;
                if (l.Length > 0 && !int.TryParse(l, NumberStyles.None, CultureInfo.InvariantCulture, out a)) { error = $"\"{raw}\" is not a page range."; return false; }
                if (r.Length > 0 && !int.TryParse(r, NumberStyles.None, CultureInfo.InvariantCulture, out b)) { error = $"\"{raw}\" is not a page range."; return false; }
            }
            if (a < 1 || b < a) { error = $"\"{raw}\" is not a valid page range."; return false; }
            if (a > total) { error = $"Page {a} is past the last page ({total})."; return false; }
            for (int p = a; p <= Math.Min(b, total); p++) set.Add(p);
        }
        pages = set.ToList();
        return pages.Count > 0;
    }
}

/// <summary>Address ordering shared by the reports and the CSV: RSLogix file-type order, then file, element, word, bit.</summary>
public static class AddressOrder
{
    const string TypeRank = "OISBTCRNFLA";

    public static (int Rank, int File, int Elem, int Word, int Bit, string Text) Key(string addr)
    {
        try
        {
            if (CrossReference.TryKey(addr, out var k, out _))
                return (Math.Max(0, TypeRank.IndexOf(k.Type)), k.FileNumber, k.Element, k.Word, k.Bit ?? -1, addr);
        }
        catch (Exception) { /* falls through to text order */ }
        return (99, 0, 0, 0, -1, addr);
    }

    public static readonly IComparer<string> Comparer = Comparer<string>.Create((a, b) =>
    {
        var x = Key(a); var y = Key(b);
        int c = x.Rank.CompareTo(y.Rank); if (c != 0) return c;
        c = x.File.CompareTo(y.File); if (c != 0) return c;
        c = x.Elem.CompareTo(y.Elem); if (c != 0) return c;
        c = x.Word.CompareTo(y.Word); if (c != 0) return c;
        c = x.Bit.CompareTo(y.Bit); if (c != 0) return c;
        return string.CompareOrdinal(x.Text, y.Text);
    });
}
