// Copyright (c) Bartlow Enterprises. All rights reserved.
// One-line instruction descriptions from 1763-RM001D-EN-P "Used To" chapter tables
// and the XIC/XIO lead-in on p.159. Full names come from InstructionTable (Help or Title).
namespace Studio500.Ladder;

public static class InstructionTips
{
    static readonly Dictionary<string, string> UsedTo = new(StringComparer.Ordinal)
    {
        ["XIC"] = "examine a bit for an ON condition",
        ["XIO"] = "examine a bit for an OFF condition",
        ["OTE"] = "turn ON or OFF a bit (non-retentive)",
        ["OTL"] = "latch a bit ON (retentive)",
        ["OTU"] = "unlatch a bit OFF (retentive)",
        ["ONS"] = "detect an OFF to ON transition",
        ["OSR"] = "detect an OFF to ON transition",
        ["OSF"] = "detect an ON to OFF transition",
        ["RES"] = "reset the RTO and counter ACC and status",
        ["TON"] = "delay turning on an output on a true rung",
        ["TOF"] = "delay turning off an output on a false rung",
        ["RTO"] = "delay turning on an output from a true rung",
        ["CTU"] = "count up",
        ["CTD"] = "count down",
        ["MOV"] = "move the source value to the destination",
        ["MVM"] = "move data from a source location to a selected destination through a mask",
        ["ADD"] = "add two values",
        ["SUB"] = "subtract two values",
        ["MUL"] = "multiply two values",
        ["DIV"] = "divide one value by another",
        ["EQU"] = "test whether two values are equal",
        ["NEQ"] = "test whether one value is not equal to a second value",
        ["LES"] = "test whether one value is less than a second value",
        ["GRT"] = "test whether one value is greater than a second value",
        ["LEQ"] = "test whether one value is less than or equal to a second value",
        ["GEQ"] = "test whether one value is greater than or equal to a second value",
        ["LIM"] = "test whether one value is within the range of two values",
        ["MEQ"] = "test portions of two values to see whether they are equal",
        ["COP"] = "copy a range of data from one file to another",
        ["FLL"] = "load a file with a program constant or a source value",
        ["JSR"] = "jump to a designated subroutine and return",
        // 7 Dec 2026: 1763-RM001D "Used To" tables (math, conversion and logical chapters); FRD/TOD rows read "Converts ..."; CPT from 1766-RM001J (MicroLogix 1400 instruction table).
        ["AND"] = "perform an AND operation",
        ["OR"] = "perform an inclusive OR operation",
        ["XOR"] = "perform an Exclusive Or operation",
        ["NOT"] = "perform a NOT operation",
        ["NEG"] = "change the sign of the source value and place it in the destination",
        ["ABS"] = "find the absolute value of the source value",
        ["SQR"] = "find the square root of a value",
        ["SCP"] = "scale a value to a range determined by creating a linear relationship",
        ["TOD"] = "convert the integer source value to BCD format and store it in the destination",
        ["FRD"] = "convert the BCD source value to an integer and store it in the destination",
        ["CPT"] = "evaluate an expression and store the result",
    };

    public static string FullName(InstructionSpec? spec)
    {
        if (spec is null) return "";
        if (!string.IsNullOrWhiteSpace(spec.Help)) return spec.Help;
        if (!string.IsNullOrWhiteSpace(spec.Title)) return spec.Title;
        return "";
    }

    /// <summary>Palette/hover text: "XIC, Examine if Closed: examine a bit for an ON condition."</summary>
    public static string For(string mnemonic)
    {
        InstructionTable.All.TryGetValue(mnemonic, out var spec);
        var name = FullName(spec);
        var head = string.IsNullOrEmpty(name) ? mnemonic : mnemonic + ", " + name;
        if (UsedTo.TryGetValue(mnemonic, out var used))
            return head + ": " + used + ".";
        if (spec is not null && spec.RmPage > 0)
            return head + " (" + spec.Manual + " p." + spec.RmPage + ").";
        return head;
    }

    public static string ForColumn(string header) => header switch
    {
        "PRE" => "PRE, Preset.",
        "ACC" => "ACC, Accumulator.",
        "EN" => "EN, Enable (status bit 15).",
        "TT" => "TT, Timer Timing (status bit 14).",
        "DN" => "DN, Done (status bit 13).",
        "CU" => "CU, Count Up (status bit 15).",
        "CD" => "CD, Count Down (status bit 14).",
        "OV" => "OV, Overflow (status bit 12).",
        "UN" => "UN, Underflow (status bit 11).",
        "LEN" => "LEN, Length.",
        "POS" => "POS, Position.",
        "Base" => "Time base (0.001, 0.01, or 1.0 s).",
        "Offset" => "Element address.",
        "Value" or "DATA" => "Stored value.",
        _ => header
    };

    /// <summary>Full Instruction Help page. Used To text from 1763-RM001D only; never invented.</summary>
    public static string HelpArticle(string? mnemonic)
    {
        if (string.IsNullOrWhiteSpace(mnemonic))
            return "Select an instruction on the ladder (or pick one below), then choose Help > Instruction Help.";
        var key = mnemonic.Trim().ToUpperInvariant();
        var tip = For(key);
        InstructionTable.All.TryGetValue(key, out var spec);
        var lines = new System.Text.StringBuilder();
        lines.AppendLine(tip);
        lines.AppendLine();
        if (spec is not null && spec.RmPage > 0)
            lines.AppendLine("Reference: 1763-RM001D-EN-P p." + spec.RmPage + ".");
        if (!UsedTo.ContainsKey(key) && (spec is null || spec.RmPage <= 0))
            lines.AppendLine("No Used To line is on file for this mnemonic, so none is shown.");
        else if (!UsedTo.ContainsKey(key))
            lines.AppendLine("No Used To line is on file for this mnemonic. Only the title and manual page are shown.");
        lines.AppendLine("The one-line description is the instruction's Used To text from 1763-RM001D-EN-P. It is not invented.");
        return lines.ToString().TrimEnd();
    }

    public static IReadOnlyList<string> KnownMnemonics()
    {
        var set = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var k in InstructionTable.All.Keys) set.Add(k);
        foreach (var k in UsedTo.Keys) set.Add(k);
        return set.ToList();
    }
}
