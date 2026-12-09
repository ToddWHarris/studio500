// Copyright (c) Bartlow Enterprises. All rights reserved.
// Per-processor instruction filter: the palette, completions and Verify use the
// instruction list of the selected processor, from that processor's reference manual (InstructionSetsData.cs).
// Only ML1100 (1763-RM001D) and ML1400 (1766-RM001J). An unknown processor supports nothing until chosen.
namespace Studio500.Ladder;

public sealed record PaletteTab(string Name, string[] Mnemonics);

public static partial class InstructionSets
{
    public static IReadOnlyCollection<string> Processors => Lists.Keys;

    /// <summary>ML1100, ML1400, or null when unknown. Order: the user's choice, the .SLC processor text,
    /// then S:57 OS Catalog Number from an uploaded S2 file (1763-RM001D p.488, 1766-RM001J p.399).</summary>
    public static string? ProcessorOf(LadderProgram p)
    {
        if (p.ProcessorOverride is { } o && Lists.ContainsKey(o)) return o;
        var t = p.Processor ?? "";
        if (t.Contains("1763", StringComparison.Ordinal) || t.Contains("1100", StringComparison.Ordinal)) return "ML1100";
        if (t.Contains("1766", StringComparison.Ordinal) || t.Contains("1400", StringComparison.Ordinal)) return "ML1400";
        if (p.Data.TryGetValue("S2", out var s2) && s2.Words.Count > 57)
            return s2.Words[57] switch { 1100 => "ML1100", 1400 => "ML1400", _ => null };
        return null;
    }

    /// <summary>Where the processor came from, for display.</summary>
    public static string ProcessorSource(LadderProgram p) =>
        p.ProcessorOverride is not null ? "chosen in Controller Properties"
        : (p.Processor ?? "").Length > 0 && ProcessorOf(p) is not null ? "from the .SLC processor line"
        : ProcessorOf(p) is not null ? "from S:57 (OS Catalog Number) in the uploaded S2 file" : "unknown";

    public static bool InList(string processor, string mnemonic) => Lists.TryGetValue(processor, out var l) && l.Toc.ContainsKey(mnemonic);

    public static string ManualOf(string processor) => Lists.TryGetValue(processor, out var l) ? l.Manual : "";

    /// <summary>Whether the editor offers this instruction for the program's processor, and why not.</summary>
    public static bool Supports(LadderProgram p, string mnemonic, out string why)
    {
        var proc = ProcessorOf(p);
        if (proc is null) { why = "The processor of this program is not known. Choose ML1100 or ML1400 in Edit > Controller Properties first (support is never assumed)."; return false; }
        if (!InstructionTable.All.ContainsKey(mnemonic)) { why = $"{mnemonic} is not in this editor's instruction table yet."; return false; }
        if (!InList(proc, mnemonic)) { why = $"{mnemonic} is not in the {proc} instruction list ({ManualOf(proc)})."; return false; }
        why = ""; return true;
    }

    /// <summary>Tabs of the tabbed instruction bar, grouped like RSLogix 500 (the owner's screenshot).
    /// Mnemonics not in this editor's table or not in the processor list are shown greyed.</summary>
    /// <summary>The User tab as shipped (Logic 1.12). A person can change it (UserTab); Reset goes back to this list.</summary>
    public static readonly string[] DefaultUser = { "XIC", "XIO", "OTE", "OTL", "OTU", "TON", "CTU", "MOV" };

    /// <summary>Tabs[0] is the User tab; UserTab.Apply replaces it with the person's own list.</summary>
    public static readonly PaletteTab[] Tabs =
    {
        new("User", (string[])DefaultUser.Clone()),
        new("Bit", new[] { "XIC", "XIO", "OTE", "OTL", "OTU", "OSR", "OSF", "ONS" }),
        new("Timer/Counter", new[] { "TON", "TOF", "RTO", "CTU", "CTD", "RES", "HSC", "RHC", "RTA" }),
        new("Input/Output", new[] { "IIM", "IOM", "REF" }),
        new("Compare", new[] { "LIM", "MEQ", "EQU", "NEQ", "LES", "GRT", "LEQ", "GEQ" }),
        // ABS, CPT, TOD, FRD added 7 Dec 2026 at the end of the tab: the screenshot did not show them, so their slot is a
        // guess (ABS and CPT are in the 1766-RM001J math chapter; TOD and FRD in its conversion chapter).
        new("Compute/Math", new[] { "ADD", "SUB", "MUL", "DIV", "NEG", "CLR", "SQR", "SCL", "SCP", "ABS", "CPT", "TOD", "FRD" }),
        new("Move/Logical", new[] { "MOV", "MVM", "AND", "OR", "XOR", "NOT" }),
        new("File/Misc", new[] { "COP", "FLL" }),
        new("Program Control", new[] { "JMP", "LBL", "JSR", "SBR", "RET", "MCR", "TND", "SUS" }),
    };
}
