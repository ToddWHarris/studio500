// Copyright (c) Bartlow Enterprises. All rights reserved.
// Studio 500 Logic trend chart: the definition (what is trended, how fast, how it is scaled), the address / symbol
// check for one pen, and the JSON form saved in the project (project.json member "trends").
//
// Where this follows Rockwell (all public):
//  * RSLogix 500 Getting Results Guide, LG500-GR002J-EN-E, chapter 7 "Monitor Data": a trend logs the data for more
//    than one address over a period of time; a histogram logs one address; you create a trend from the project tree
//    (Trends folder, New); trends are saved with the project; logged data is not retained; you can configure a trend
//    offline or online but must be online to trend data.
//  * Chart Properties with Pens, X Axis and Y Axis tabs, a Y axis of Automatic / Preset (min and max per pen) / Custom,
//    and a Run button: Rockwell Studio 5000 Logix Designer online help "Edit trend chart properties" and the
//    RSTrendX-based trend described in the same help. RSLogix 500 uses the same RSTrendX viewer (GR002J).
// Not verified against RSLogix 500 itself (no copy was opened): the exact pen limit (8 here, taken from the Logix5000
// trend, third-party tutorial solisplc.com), the fastest sample rate, the default time span and sample rate, and whether
// Pause in RSLogix keeps collecting. Those choices are ours and are listed in docs/trend-histogram-20261205.md.
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Studio500.Ladder;

public enum TrendYMode { Preset, Auto }

/// <summary>One pen: a single direct address (bit or word).</summary>
public sealed class TrendPen
{
    public string Address { get; set; } = "";
    /// <summary>Label shown in the legend and the CSV header. Normally the symbol, else the address.</summary>
    public string Label { get; set; } = "";
    /// <summary>#RRGGBB.</summary>
    public string Color { get; set; } = "#1F77B4";
    public double Min { get; set; }
    public double Max { get; set; } = 1;
    public double Width { get; set; } = 1.5;
    public bool Visible { get; set; } = true;

    public TrendPen Clone() => (TrendPen)MemberwiseClone();
}

public sealed class TrendDefinition
{
    public const int MaxPens = 8;
    /// <summary>Fastest sample period Studio 500 accepts. A MicroLogix 1400 shares 16 EtherNet/IP connections and one
    /// 0xA2 read per distinct element is sent every tick, so 100 ms is a conservative floor (our choice, not Rockwell's).</summary>
    public const int MinSampleMs = 100, MaxSampleMs = 3_600_000, DefaultSampleMs = 500;
    public const int MinSpanSeconds = 1, MaxSpanSeconds = 86_400, DefaultSpanSeconds = 60;
    public const int MaxNameLength = 40;

    public string Name { get; set; } = "Trend";
    public int SampleMs { get; set; } = DefaultSampleMs;
    public int SpanSeconds { get; set; } = DefaultSpanSeconds;
    public TrendYMode YMode { get; set; } = TrendYMode.Preset;
    public List<TrendPen> Pens { get; set; } = new();

    public TrendDefinition Clone()
    {
        var d = (TrendDefinition)MemberwiseClone();
        d.Pens = Pens.Select(p => p.Clone()).ToList();
        return d;
    }

    /// <summary>Problems that stop a trend from running (empty when it can run).</summary>
    public List<string> Problems(LadderProgram? program = null)
    {
        var o = new List<string>();
        if (string.IsNullOrWhiteSpace(Name)) o.Add("The trend needs a name.");
        else if (Name.Length > MaxNameLength) o.Add("The trend name is longer than " + MaxNameLength + " characters.");
        if (SampleMs < MinSampleMs || SampleMs > MaxSampleMs) o.Add("Sample rate must be " + MinSampleMs + " ms to " + MaxSampleMs / 1000 + " s.");
        if (SpanSeconds < MinSpanSeconds || SpanSeconds > MaxSpanSeconds) o.Add("Time span must be " + MinSpanSeconds + " s to " + MaxSpanSeconds / 3600 + " h.");
        if (Pens.Count == 0) o.Add("Add at least one pen.");
        if (Pens.Count > MaxPens) o.Add("A trend has at most " + MaxPens + " pens.");
        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 0; i < Pens.Count; i++)
        {
            var p = Pens[i];
            var r = TrendAddress.Resolve(p.Address, program);
            if (r.Error is string e) o.Add("Pen " + (i + 1) + ": " + e);
            else if (!seen.Add(r.Address)) o.Add("Pen " + (i + 1) + ": " + r.Address + " is already a pen.");
            if (!(p.Max > p.Min) || double.IsNaN(p.Min) || double.IsNaN(p.Max) || double.IsInfinity(p.Min) || double.IsInfinity(p.Max))
                o.Add("Pen " + (i + 1) + ": Max must be greater than Min.");
            if (!TrendPalette.IsHex(p.Color)) o.Add("Pen " + (i + 1) + ": color must be #RRGGBB.");
        }
        return o;
    }
}

public static class TrendPalette
{
    /// <summary>Eight distinguishable pen colors (ours; RSLogix 500's defaults are not documented).</summary>
    public static readonly string[] Colors = { "#1F77B4", "#D62728", "#2CA02C", "#FF7F0E", "#9467BD", "#8C564B", "#E377C2", "#17BECF" };
    public static string Next(IEnumerable<TrendPen> used)
    {
        var u = used.Select(p => p.Color.ToUpperInvariant()).ToHashSet();
        return Colors.FirstOrDefault(c => !u.Contains(c.ToUpperInvariant())) ?? Colors[used.Count() % Colors.Length];
    }
    public static bool IsHex(string? s) => s is { Length: 7 } && s[0] == '#' && s.Skip(1).All(Uri.IsHexDigit);
}

/// <summary>How a pen's value is read from the PLC and turned into a number.</summary>
public enum TrendKind { Bit, Word, Float, Long }

public sealed record TrendAddressInfo(string Address, string? Symbol, TrendKind Kind, string LibName, int Words, bool Record,
                                      int WordIndex, int? Bit, string? Error)
{
    public bool Ok => Error is null;
    /// <summary>Key shared by pens that come from the same PLC read (a timer element is read once for ACC, PRE and DN).</summary>
    public string ReadKey => LibName + "#" + Words + (Record ? "r" : "w");
}

public static class TrendAddress
{
    /// <summary>Check one pen address or symbol. Direct addresses only: no indirect, #, function file, string or ASCII
    /// files (a trend plots a number). A symbol name is looked up in the program's documentation, case-insensitive.
    /// Never contacts a PLC.</summary>
    public static TrendAddressInfo Resolve(string? text, LadderProgram? program)
    {
        string t = (text ?? "").Trim();
        if (t.Length == 0) return Fail("", "enter an address or a symbol.");
        string? sym = null;
        if (program is not null && AddressAssist.ResolveSymbol(program, t) is string viaSym) { sym = t; t = viaSym; }
        Operand op;
        try { op = SlcFormat.ParseOperand(t); }
        catch (FormatException ex) { return Fail(t, ex.Message); }
        if (op.Kind != OperandKind.Address) return Fail(t, t + " is not a data table address (function file addresses are not trended yet).");
        if (op.IsIndirect || op.HashPrefix || op.BitOnly) return Fail(t, "indirect, # and bit-only addresses cannot be trended; use a direct address.");
        char ft = op.FileType;
        if (ft is 'A') return Fail(t, "ASCII files (A) are not trended.");
        if (ft is 'S' && op.Element is < 0 or > 65) return Fail(t, "S file element is out of range.");
        string address = op.Text();
        if (sym is null && program is not null && program.Docs.Symbols.TryGetValue(address, out var s) && !string.IsNullOrEmpty(s)) sym = s;
        int per = FileTypes.WordsPerElement[ft];
        if (ft is 'I' or 'O') { if (op.Word > 31 || op.Element > 16) return Fail(address, "slot or word is out of range."); }
        else if (op.Word >= per) return Fail(address, "word " + op.Word + " is outside the " + ft + " element.");
        if (op.Bit is int b && (b < 0 || b > 15)) return Fail(address, "bit must be 0 to 15 (higher bits of I/O words are not trended).");
        // Same read forms as OnlinePollPlan (the proven ones): I/O word, S2 word, T/C/R and F/L as one element, others as a word.
        string lib; int words; bool record; int idx;
        switch (ft)
        {
            case 'I' or 'O': lib = $"{ft}:{op.Element}.{op.Word}"; words = 1; record = false; idx = 0; break;
            case 'S': lib = $"S2:{op.Element}"; words = 1; record = false; idx = 0; break;
            case 'T' or 'C' or 'R': lib = $"{ft}{op.FileNumber}:{op.Element}"; words = 3; record = true; idx = op.Word; break;
            case 'F' or 'L': lib = $"{ft}{op.FileNumber}:{op.Element}"; words = 2; record = true; idx = 0; break;
            default: lib = $"{ft}{op.FileNumber}:{op.Element}"; words = 1; record = false; idx = 0; break;
        }
        if (ft is 'F' && op.IsBit) return Fail(address, "a float has no bit address.");
        if (ft is 'L' && op.IsBit && op.Bit > 15) return Fail(address, "bit must be 0 to 15.");
        TrendKind kind = op.IsBit ? TrendKind.Bit : ft == 'F' ? TrendKind.Float : ft == 'L' ? TrendKind.Long : TrendKind.Word;
        return new TrendAddressInfo(address, sym, kind, lib, words, record, idx, op.Bit, null);

        static TrendAddressInfo Fail(string a, string why) => new(a, null, TrendKind.Word, "", 0, false, 0, null, why);
    }

    /// <summary>Convert the words of one read to the pen value. Null when the reply is too short.</summary>
    public static double? Value(TrendAddressInfo info, short[] words)
    {
        if (!info.Ok || words.Length < info.Words) return null;
        switch (info.Kind)
        {
            case TrendKind.Bit: return ((words[info.WordIndex] >> info.Bit!.Value) & 1) == 1 ? 1 : 0;
            case TrendKind.Float: return BitConverter.Int32BitsToSingle((ushort)words[0] | ((ushort)words[1] << 16));
            case TrendKind.Long: return (int)((ushort)words[0] | ((uint)(ushort)words[1] << 16));
            default: return words[info.WordIndex];
        }
    }

    /// <summary>Starting Min and Max for a new pen (ours; the user normally sets them).</summary>
    public static (double Min, double Max) DefaultRange(TrendAddressInfo i) => i.Kind switch
    {
        TrendKind.Bit => (0, 1),
        TrendKind.Float => (-100, 100),
        TrendKind.Long => (-1000, 1000),
        _ => (-32768, 32767),
    };

    /// <summary>A new pen for a typed address or symbol, with its default range, the next free color and the symbol as label.</summary>
    public static TrendPen NewPen(string text, LadderProgram? program, IEnumerable<TrendPen> existing, out string? error)
    {
        var r = Resolve(text, program);
        error = r.Error;
        var (mn, mx) = r.Ok ? DefaultRange(r) : (0, 1);
        return new TrendPen { Address = r.Ok ? r.Address : text.Trim(), Label = r.Symbol ?? r.Address, Color = TrendPalette.Next(existing), Min = mn, Max = mx };
    }
}

/// <summary>The trends saved in a project: project.json member "trends" (an array; unknown members are kept).</summary>
public static class TrendStore
{
    public const string Key = "trends";
    public const int FormatVersion = 1;

    public static List<TrendDefinition> Load(JsonObject manifest)
    {
        var list = new List<TrendDefinition>();
        if (manifest[Key] is not JsonObject root || root["items"] is not JsonArray items) return list;
        foreach (var n in items)
        {
            if (n is not JsonObject o) continue;
            var d = new TrendDefinition
            {
                Name = Str(o, "name") ?? "Trend",
                SampleMs = Int(o, "sampleMs") ?? TrendDefinition.DefaultSampleMs,
                SpanSeconds = Int(o, "spanSeconds") ?? TrendDefinition.DefaultSpanSeconds,
                YMode = string.Equals(Str(o, "yMode"), "auto", StringComparison.OrdinalIgnoreCase) ? TrendYMode.Auto : TrendYMode.Preset,
            };
            if (o["pens"] is JsonArray pens)
                foreach (var pn in pens.OfType<JsonObject>())
                    d.Pens.Add(new TrendPen
                    {
                        Address = Str(pn, "address") ?? "",
                        Label = Str(pn, "label") ?? "",
                        Color = Str(pn, "color") is { } c && TrendPalette.IsHex(c) ? c : TrendPalette.Colors[d.Pens.Count % 8],
                        Min = Dbl(pn, "min") ?? 0,
                        Max = Dbl(pn, "max") ?? 1,
                        Width = Dbl(pn, "width") ?? 1.5,
                        Visible = pn["visible"] is JsonValue v && v.TryGetValue<bool>(out var bv) ? bv : true,
                    });
            list.Add(d);
        }
        return list;
    }

    public static void Save(JsonObject manifest, IReadOnlyList<TrendDefinition> trends)
    {
        if (trends.Count == 0) { manifest.Remove(Key); return; }
        var items = new JsonArray();
        foreach (var d in trends)
        {
            var pens = new JsonArray();
            foreach (var p in d.Pens)
                pens.Add(new JsonObject
                {
                    ["address"] = p.Address, ["label"] = p.Label, ["color"] = p.Color,
                    ["min"] = p.Min, ["max"] = p.Max, ["width"] = p.Width, ["visible"] = p.Visible,
                });
            items.Add(new JsonObject
            {
                ["name"] = d.Name, ["sampleMs"] = d.SampleMs, ["spanSeconds"] = d.SpanSeconds,
                ["yMode"] = d.YMode == TrendYMode.Auto ? "auto" : "preset", ["pens"] = pens,
            });
        }
        manifest[Key] = new JsonObject { ["version"] = FormatVersion, ["items"] = items };
    }

    static string? Str(JsonObject o, string k) => o[k] is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;
    static int? Int(JsonObject o, string k) => o[k] is JsonValue v && v.TryGetValue<int>(out var i) ? i : null;
    static double? Dbl(JsonObject o, string k) => o[k] is JsonValue v && v.TryGetValue<double>(out var d) ? d : null;
}
