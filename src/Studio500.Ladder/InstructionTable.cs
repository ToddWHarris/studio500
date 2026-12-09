// Copyright (c) Bartlow Enterprises. All rights reserved.
// Instruction table. Layouts (box title, field labels and order, status stubs) as printed in
// Rockwell 1763-RM001D-EN-P, MicroLogix 1100 Instruction Set Reference Manual (September 2011);
// RmPage is the printed page. Port of the INSTRUCTIONS table in ladder-viewer/ladder_render.py.
// Binary opcodes are only those observed in the BENCH_R0 uploads (ladder-viewer/bin_codec.py).
namespace Studio500.Ladder;

public enum DrawKind { Contact, Coil, Ons, Box }
public enum InstructionSide { Input, Output }
public enum LayoutStatus { Verified, Partial }
/// <summary>Box field value line: none, the address value ("0&lt;" line), "lt" (value drawn as "x&lt;" in place), or hex mask.</summary>
public enum ValueLine { None, Value, InPlace, Hex }

/// <summary>Operand role, used for address validation. Rules are from the RM001D text cited per role.</summary>
public enum OperandRole
{
    /// <summary>Bit address (XIC/XIO p.159, OTE p.161, OTL/OTU p.162, ONS p.163).</summary>
    Bit,
    /// <summary>Word address or constant -32768..32767 (MOV p.217 "Source can be a constant or an address").</summary>
    Source,
    /// <summary>Word address only (destination).</summary>
    Dest,
    /// <summary>Timer element T (p.167 to 172).</summary>
    Timer,
    /// <summary>Counter element C (p.175 to 176).</summary>
    Counter,
    /// <summary>T, C or R element (RES p.177).</summary>
    ResetTarget,
    /// <summary>Program file number constant (JSR p.250).</summary>
    ProgramFile,
}

// 7 Dec 2026: AND, OR, XOR, NOT, NEG, ABS, SQR, TOD, FRD, SCP, CPT.
// Box titles, field labels and the hex "0000h<" value lines are as drawn in 1763-RM001D (AND p.213, OR p.214, XOR p.215,
// NOT p.216, NEG p.194, ABS p.195, SCP p.197, SQR p.199, FRD p.204, TOD p.208) and 1766-RM001J (CPT p.156, not in the
// MicroLogix 1100 manual). Operand counts and the .SLC text forms are RSLogix 500's own export of the Dec 5 capture
// project (weekend-20261205/capture-20261205/UNTITLED_R1.SLC rungs 24-26 and 33-41), matched against the same rungs in
// UNTITLED_r1.RSS: "AND N7:0 N7:1 N7:2", "NOT N7:0 N7:1", "SCP N7:0 0 100 0 600 N7:1", "CPT N7:2  N7:0 + N7:1  ".
// CPT keeps its Expression as written (with the spaces RSLogix stores around it) in Params["expression"]; its only
// operand is Dest.

public sealed record BoxField(string Label, int Index, ValueLine Value);

public sealed record InstructionSpec(
    string Mnemonic, DrawKind Kind, InstructionSide Side, int RmPage, LayoutStatus Layout,
    OperandRole[] Roles, int SlcArgs, string Title = "", BoxField[]? Fields = null, string[]? Stubs = null,
    bool Slash = false, string CoilText = "", string? Fmt0 = null, byte? Opcode = null, string Help = "", string Manual = "1763-RM001D")
{
    /// <summary>CPT: the Expression is text, not an operand (Params["expression"]).</summary>
    public bool HasExpression => Mnemonic == "CPT";
    public BoxField[] BoxFields => Fields ?? Array.Empty<BoxField>();
    public string[] StatusStubs => Stubs ?? Array.Empty<string>();
    public bool IsTimer => Mnemonic is "TON" or "TOF" or "RTO";
    public bool IsCounter => Mnemonic is "CTU" or "CTD";
    /// <summary>Editable in the offline editor: verified layout and operand syntax this port models.</summary>
    public bool InPalette => Layout == LayoutStatus.Verified && Mnemonic is not ("COP" or "FLL");
    public bool HasBinaryEncoding => Opcode.HasValue;
}

public static class InstructionTable
{
    static BoxField F(string l, int i, ValueLine v) => new(l, i, v);
    static readonly OperandRole B = OperandRole.Bit, S = OperandRole.Source, D = OperandRole.Dest;
    static readonly string[] TimerStubs = { "EN", "DN" };
    static BoxField[] TimerFields => new[] { F("Timer", 0, ValueLine.None), F("Time Base", 1, ValueLine.None), F("Preset", 2, ValueLine.InPlace), F("Accum", 3, ValueLine.InPlace) };
    static BoxField[] CounterFields => new[] { F("Counter", 0, ValueLine.None), F("Preset", 1, ValueLine.InPlace), F("Accum", 2, ValueLine.InPlace) };
    static BoxField[] Ab3 => new[] { F("Source A", 0, ValueLine.Value), F("Source B", 1, ValueLine.Value), F("Dest", 2, ValueLine.Value) };
    static BoxField[] Ab2 => new[] { F("Source A", 0, ValueLine.Value), F("Source B", 1, ValueLine.Value) };
    static BoxField[] AbHex3 => new[] { F("Source A", 0, ValueLine.Hex), F("Source B", 1, ValueLine.Hex), F("Dest", 2, ValueLine.Hex) };
    static BoxField[] SrcDest(ValueLine s, ValueLine d) => new[] { F("Source", 0, s), F("Dest", 1, d) };

    public static readonly IReadOnlyDictionary<string, InstructionSpec> All = new[]
    {
        new InstructionSpec("XIC", DrawKind.Contact, InstructionSide.Input, 159, LayoutStatus.Verified, new[]{B}, 1, Opcode: 0x39, Help: "Examine if Closed"),
        new InstructionSpec("XIO", DrawKind.Contact, InstructionSide.Input, 159, LayoutStatus.Verified, new[]{B}, 1, Slash: true, Opcode: 0x3A, Help: "Examine if Open"),
        new InstructionSpec("OTE", DrawKind.Coil, InstructionSide.Output, 161, LayoutStatus.Verified, new[]{B}, 1, Opcode: 0x2F, Help: "Output Energize"),
        new InstructionSpec("OTL", DrawKind.Coil, InstructionSide.Output, 162, LayoutStatus.Verified, new[]{B}, 1, CoilText: "L", Help: "Output Latch"),
        new InstructionSpec("OTU", DrawKind.Coil, InstructionSide.Output, 162, LayoutStatus.Verified, new[]{B}, 1, CoilText: "U", Opcode: 0x31, Help: "Output Unlatch"),
        new InstructionSpec("RES", DrawKind.Coil, InstructionSide.Output, 177, LayoutStatus.Verified, new[]{OperandRole.ResetTarget}, 1, CoilText: "RES", Opcode: 0x13, Help: "Reset"),
        new InstructionSpec("ONS", DrawKind.Ons, InstructionSide.Input, 163, LayoutStatus.Verified, new[]{B}, 1, Opcode: 0xAB, Help: "One Shot"),
        new InstructionSpec("OSR", DrawKind.Box, InstructionSide.Output, 164, LayoutStatus.Verified, new[]{B, B}, 2, "One Shot Rising", new[]{F("Storage Bit",0,ValueLine.None), F("Output Bit",1,ValueLine.None)}),
        new InstructionSpec("OSF", DrawKind.Box, InstructionSide.Output, 164, LayoutStatus.Verified, new[]{B, B}, 2, "One Shot Falling", new[]{F("Storage Bit",0,ValueLine.None), F("Output Bit",1,ValueLine.None)}),
        new InstructionSpec("TON", DrawKind.Box, InstructionSide.Output, 170, LayoutStatus.Verified, new[]{OperandRole.Timer}, 4, "Timer On Delay", TimerFields, TimerStubs, Opcode: 0x0F),
        new InstructionSpec("TOF", DrawKind.Box, InstructionSide.Output, 171, LayoutStatus.Verified, new[]{OperandRole.Timer}, 4, "Timer Off Delay", TimerFields, TimerStubs),
        new InstructionSpec("RTO", DrawKind.Box, InstructionSide.Output, 172, LayoutStatus.Verified, new[]{OperandRole.Timer}, 4, "Retentive Timer On", TimerFields, TimerStubs),
        new InstructionSpec("CTU", DrawKind.Box, InstructionSide.Output, 176, LayoutStatus.Verified, new[]{OperandRole.Counter}, 3, "Count Up", CounterFields, new[]{"CU","DN"}, Opcode: 0x11),
        // RM p.176 figure prints the CTD upper stub as "CU"; CD (word 0 bit 14, p.175) is drawn. Partial, so not in the palette.
        new InstructionSpec("CTD", DrawKind.Box, InstructionSide.Output, 176, LayoutStatus.Partial, new[]{OperandRole.Counter}, 3, "Count Down", CounterFields, new[]{"CD","DN"}),
        new InstructionSpec("MOV", DrawKind.Box, InstructionSide.Output, 217, LayoutStatus.Verified, new[]{S, D}, 2, "Move", new[]{F("Source",0,ValueLine.Value), F("Dest",1,ValueLine.Value)}, Opcode: 0x1C),
        new InstructionSpec("MVM", DrawKind.Box, InstructionSide.Output, 219, LayoutStatus.Verified, new[]{S, S, D}, 3, "Masked Move", new[]{F("Source",0,ValueLine.Value), F("Mask",1,ValueLine.Hex), F("Dest",2,ValueLine.Value)}),
        // CLR: 1763-RM001D p.194 ("CLR - Clear  Instruction Type: output", box "Clear", field "Dest"; RM text lines 9834-9845),
        // 1766-RM001J p.138 (TOC line 220, summary line 7957). No captured opcode, so no binary encoding.
        new InstructionSpec("CLR", DrawKind.Box, InstructionSide.Output, 194, LayoutStatus.Verified, new[]{D}, 1, "Clear", new[]{F("Dest",0,ValueLine.Value)}, Help: "Clear"),
        new InstructionSpec("ADD", DrawKind.Box, InstructionSide.Output, 193, LayoutStatus.Verified, new[]{S, S, D}, 3, "Add", Ab3, Opcode: 0x27),
        new InstructionSpec("SUB", DrawKind.Box, InstructionSide.Output, 193, LayoutStatus.Verified, new[]{S, S, D}, 3, "Subtract", Ab3),
        new InstructionSpec("MUL", DrawKind.Box, InstructionSide.Output, 194, LayoutStatus.Verified, new[]{S, S, D}, 3, "Multiply", Ab3),
        new InstructionSpec("DIV", DrawKind.Box, InstructionSide.Output, 194, LayoutStatus.Verified, new[]{S, S, D}, 3, "Divide", Ab3),
        new InstructionSpec("EQU", DrawKind.Box, InstructionSide.Input, 181, LayoutStatus.Verified, new[]{S, S}, 2, "Equal", Ab2),
        new InstructionSpec("NEQ", DrawKind.Box, InstructionSide.Input, 181, LayoutStatus.Verified, new[]{S, S}, 2, "Not Equal", Ab2),
        new InstructionSpec("LES", DrawKind.Box, InstructionSide.Input, 181, LayoutStatus.Verified, new[]{S, S}, 2, "Less Than (A<B)", Ab2, Opcode: 0x36),
        new InstructionSpec("GRT", DrawKind.Box, InstructionSide.Input, 181, LayoutStatus.Verified, new[]{S, S}, 2, "Greater Than (A>B)", Ab2),
        new InstructionSpec("LEQ", DrawKind.Box, InstructionSide.Input, 182, LayoutStatus.Verified, new[]{S, S}, 2, "Less Than or Eql (A<=B)", Ab2),
        new InstructionSpec("GEQ", DrawKind.Box, InstructionSide.Input, 182, LayoutStatus.Verified, new[]{S, S}, 2, "Grtr Than or Eql (A>=B)", Ab2),
        new InstructionSpec("LIM", DrawKind.Box, InstructionSide.Input, 184, LayoutStatus.Verified, new[]{S, S, S}, 3, "Limit Test", new[]{F("Low Lim",0,ValueLine.Value), F("Test",1,ValueLine.Value), F("High Lim",2,ValueLine.Value)}),
        new InstructionSpec("MEQ", DrawKind.Box, InstructionSide.Input, 182, LayoutStatus.Verified, new[]{S, S, S}, 3, "Masked Equal", new[]{F("Source",0,ValueLine.Value), F("Mask",1,ValueLine.Hex), F("Compare",2,ValueLine.Value)}),
        new InstructionSpec("COP", DrawKind.Box, InstructionSide.Output, 223, LayoutStatus.Verified, new[]{S, S, S}, 3, "Copy File", new[]{F("Source",0,ValueLine.None), F("Dest",1,ValueLine.None), F("Length",2,ValueLine.None)}),
        new InstructionSpec("FLL", DrawKind.Box, InstructionSide.Output, 225, LayoutStatus.Verified, new[]{S, S, S}, 3, "Fill File", new[]{F("Source",0,ValueLine.None), F("Dest",1,ValueLine.None), F("Length",2,ValueLine.None)}),
        new InstructionSpec("AND", DrawKind.Box, InstructionSide.Output, 213, LayoutStatus.Verified, new[]{S, S, D}, 3, "Bitwise AND", AbHex3, Help: "Bit-Wise AND"),
        new InstructionSpec("OR", DrawKind.Box, InstructionSide.Output, 214, LayoutStatus.Verified, new[]{S, S, D}, 3, "Bitwise Inclusive OR", AbHex3, Help: "Logical OR"),
        new InstructionSpec("XOR", DrawKind.Box, InstructionSide.Output, 215, LayoutStatus.Verified, new[]{S, S, D}, 3, "Bitwise Exclusive OR", AbHex3, Help: "Exclusive OR"),
        new InstructionSpec("NOT", DrawKind.Box, InstructionSide.Output, 216, LayoutStatus.Verified, new[]{S, D}, 2, "NOT", SrcDest(ValueLine.Value, ValueLine.Value), Help: "Logical NOT"),
        new InstructionSpec("NEG", DrawKind.Box, InstructionSide.Output, 194, LayoutStatus.Verified, new[]{S, D}, 2, "Negate", SrcDest(ValueLine.Value, ValueLine.Value), Help: "Negate"),
        new InstructionSpec("ABS", DrawKind.Box, InstructionSide.Output, 195, LayoutStatus.Verified, new[]{S, D}, 2, "Absolute Value", SrcDest(ValueLine.Value, ValueLine.Value), Help: "Absolute Value"),
        new InstructionSpec("SQR", DrawKind.Box, InstructionSide.Output, 199, LayoutStatus.Verified, new[]{S, D}, 2, "Square Root", SrcDest(ValueLine.Value, ValueLine.Value), Help: "Square Root"),
        new InstructionSpec("TOD", DrawKind.Box, InstructionSide.Output, 208, LayoutStatus.Verified, new[]{S, D}, 2, "To BCD", SrcDest(ValueLine.Value, ValueLine.Hex), Help: "Convert to Binary Coded Decimal (BCD)"),
        new InstructionSpec("FRD", DrawKind.Box, InstructionSide.Output, 204, LayoutStatus.Verified, new[]{S, D}, 2, "From BCD", SrcDest(ValueLine.Hex, ValueLine.Value), Help: "Convert from Binary Coded Decimal (BCD)"),
        new InstructionSpec("SCP", DrawKind.Box, InstructionSide.Output, 197, LayoutStatus.Verified, new[]{S, S, S, S, S, D}, 6, "Scale w/Parameters",
            new[]{F("Input",0,ValueLine.Value), F("Input Min.",1,ValueLine.Value), F("Input Max.",2,ValueLine.Value), F("Scaled Min.",3,ValueLine.Value), F("Scaled Max.",4,ValueLine.Value), F("Output",5,ValueLine.Value)},
            Help: "Scale with Parameters"),
        // CPT: SlcArgs 2 = Dest and the Expression text; Roles has Dest only (the Expression is not an address).
        new InstructionSpec("CPT", DrawKind.Box, InstructionSide.Output, 156, LayoutStatus.Verified, new[]{D}, 2, "Compute",
            new[]{F("Dest",0,ValueLine.Value), F("Expression",1,ValueLine.None)}, Help: "Compute", Manual: "1766-RM001J"),
        new InstructionSpec("JSR", DrawKind.Box, InstructionSide.Output, 250, LayoutStatus.Verified, new[]{OperandRole.ProgramFile}, 1, "Jump To Subroutine", new[]{F("SBR File Number",0,ValueLine.None)}, Fmt0: "U:{0}", Opcode: 0x15),
    }.ToDictionary(s => s.Mnemonic, StringComparer.Ordinal);

    public static InstructionSpec Get(string mnemonic) =>
        All.TryGetValue(mnemonic, out var s) ? s : throw new KeyError($"unknown instruction {mnemonic}");

    /// <summary>SLC 500 form of OSR: one bit operand, an input instruction drawn [OSR] like a contact (1747-RM001G
    /// pp. 2-5 to 2-6: "retentive input instruction", one bit address that remembers the previous rung state). The .SLC
    /// text "OSR B3:0/3" is RSLogix 500's own export of the Rockwell PanelBuilder demos PV_DH, PV_Enet, PV_DNet (SLC 5/0x)
    /// and PV_ML1000dh (MicroLogix 1000). The MicroLogix 1100/1400 OSR has two operands (Storage Bit, Output Bit;
    /// 1763-RM001D p.164) and stays as All["OSR"]. Not offered in the palette (Logic edits MicroLogix 1100/1400 only).</summary>
    public static readonly InstructionSpec OsrSlc500 = new("OSR", DrawKind.Ons, InstructionSide.Input, 0, LayoutStatus.Partial,
        new[] { OperandRole.Bit }, 1, Help: "One-shot Rising (SLC 500 form, one operand)", Manual: "1747-RM001G");

    /// <summary>The layout for an instruction as it is in the program: OSR with one operand is the SLC 500 form.</summary>
    public static InstructionSpec For(string mnemonic, int operandCount) =>
        mnemonic == "OSR" && operandCount == 1 ? OsrSlc500 : Get(mnemonic);
    public static InstructionSpec For(Instruction ins) => For(ins.Mnemonic, ins.Operands.Count);
    public static bool TryFor(Instruction ins, out InstructionSpec spec)
    {
        if (ins.Mnemonic == "OSR" && ins.Operands.Count == 1) { spec = OsrSlc500; return true; }
        return All.TryGetValue(ins.Mnemonic, out spec!);
    }

    /// <summary>Instructions offered in the editor palette, in palette order.</summary>
    public static IEnumerable<InstructionSpec> Palette => All.Values.Where(s => s.InPalette);

    /// <summary>Time bases from 1763-RM001D p.168.</summary>
    public static readonly string[] TimeBases = { "0.001", "0.01", "1.0" };
}

public sealed class KeyError(string message) : Exception(message);
