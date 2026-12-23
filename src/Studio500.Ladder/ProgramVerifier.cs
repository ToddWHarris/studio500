// Copyright (c) Bartlow Enterprises. All rights reserved.
// Offline Verify: addresses exist, operand types match the instruction, every rung serializes.
// Rules cite 1763-RM001D-EN-P (September 2011) printed pages. This is not RSLogix's verifier;
// it checks what this port models and says so when it cannot check something.
using System.Globalization;

namespace Studio500.Ladder;

public enum Severity { Error, Warning, Info }
public sealed record VerifyIssue(Severity Severity, int? File, int? Rung, string Message, int? Ins = null)
{
    /// <summary>Verify Results tree leaf in RSLogix form, e.g. "Rung 4 Ins 2: ERROR: Invalid Output instruction position!"
    /// (RSLogix capture o1, 2026-11-24). Ins is the 0-based instruction index across the rung.</summary>
    public string TreeText =>
        (Rung is null ? "" : "Rung " + Rung + (Ins is null ? "" : " Ins " + Ins) + ": ") + Severity.ToString().ToUpperInvariant() + ": " + Message;
    public override string ToString() =>
        $"{Severity.ToString().ToUpperInvariant()}: " + (File is null ? "" : $"LAD {File}" + (Rung is null ? "" : $" rung {Rung}") + ": ") + Message;
}

public static class ProgramVerifier
{
    /// <summary>OPC never-write list from the brief. The editor only warns: ladder logic may legitimately write O.</summary>
    public static readonly string[] NeverWriteFiles = { "S2", "I1" };

    /// <summary>The box references do not say what RSLogix 500 Verify does with an empty rung, so this is a warning, not an error.</summary>
    public const string EmptyRungWarning = "empty rung, RSLogix may not accept it (add instructions or delete the rung)";
    public const string EmptyLegWarning = "branch with an empty leg, RSLogix may not accept it (add an instruction or delete the leg)";

    public static List<VerifyIssue> Verify(LadderProgram p, AddressMap? binaryMap = null)
    {
        var o = new List<VerifyIssue>();
        bool slcNoIo = p.SourceKind == ProgramSourceKind.Slc;
        var outBits = new Dictionary<string, (int F, int R)>();
        foreach (var f in p.Files)
        {
            foreach (var r in f.Rungs)
            {
                void Add(Severity s, string m) => o.Add(new VerifyIssue(s, f.Number, r.Number, m));
                if (r.NotVerified is not null) Add(Severity.Warning, (r.RawBody is not null ? "undecoded upload rung: " : "not verified (.RSS): ") + r.NotVerified);
                if (r.Elements.Count == 0) { if (r.NotVerified is null) Add(Severity.Warning, EmptyRungWarning); }
                else if (RungRules.CheckOutputs(r.Elements) is { Ok: false } orr)
                {
                    if (orr.Problem == OutputRuleProblem.NoOutput) Add(Severity.Warning, orr.Message);
                    // item 11: always an Error (no switch), RSLogix text and Ins index (RSLogix capture o1)
                    else o.Add(new VerifyIssue(Severity.Error, f.Number, r.Number, RungRules.InvalidOutputPosition, orr.InsIndex >= 0 ? orr.InsIndex : null));
                }
                foreach (var (ins, _) in Walk(r.Elements))
                {
                    foreach (var m in CheckInstruction(p, f.Number, ins, slcNoIo)) Add(m.Severity, m.Message);
                    if (ins.Mnemonic == "OTE" && ins.Operands.Count == 1 && ins.Operands[0].IsAddress)
                    {
                        var key = ins.Operands[0].Text();
                        if (outBits.TryGetValue(key, out var prev))
                            Add(Severity.Warning, $"OTE {key} also used in LAD {prev.F} rung {prev.R} (duplicate output)");
                        else outBits[key] = (f.Number, r.Number);
                    }
                }
                foreach (var b in Branches(r.Elements))
                {
                    if (b.Legs.Count < 2) Add(Severity.Error, "branch with fewer than 2 legs");
                    if (b.Legs.Any(l => l.Count == 0)) Add(Severity.Warning, EmptyLegWarning);
                }
                // SLC serialization round trip
                try
                {
                    var tokens = Canon.Tokens(r.Elements, p, "0.01");
                    var back = SlcFormat.ParseRungText(string.Join(" ", tokens));
                    if (string.Join(",", back.Select(Canon.Element)) != string.Join(",", r.Elements.Select(Canon.Element)))
                        Add(Severity.Error, "rung does not survive SLC text round trip");
                }
                catch (Exception ex) when (ex is FormatException or KeyError or InvalidOperationException)
                { Add(Severity.Error, "SLC serialization failed: " + ex.Message); }
                // binary serialization (only the 12 observed opcodes)
                if (binaryMap is not null)
                {
                    try { BinaryCodec.EncodeRung(r.Elements, binaryMap); }
                    catch (Exception ex) when (ex is NotObservedException or KeyError)
                    { Add(Severity.Info, "not encodable as processor rung bytes: " + ex.Message); }
                }
            }
        }
        if (p.SourceKind == ProgramSourceKind.Rss) o.Add(new VerifyIssue(Severity.Info, null, null,
            "addresses are not range-checked: data tables are not available from .RSS yet"));
        if (slcNoIo) o.Add(new VerifyIssue(Severity.Info, null, null,
            "O, I and S addresses are not range-checked: the .SLC export has no DATA section for them"));
        if (binaryMap is null) o.Add(new VerifyIssue(Severity.Info, null, null,
            "binary encoding not checked: no upload folder loaded (open one, or use Tools > Reference upload folder)"));
        return o;
    }

    public static IEnumerable<(Instruction Ins, List<LadderElement> Owner)> Walk(List<LadderElement> els)
    {
        foreach (var e in els)
        {
            if (e is Branch b) { foreach (var leg in b.Legs) foreach (var x in Walk(leg)) yield return x; }
            else yield return ((Instruction)e, els);
        }
    }

    static IEnumerable<Branch> Branches(List<LadderElement> els)
    {
        foreach (var e in els)
            if (e is Branch b) { yield return b; foreach (var leg in b.Legs) foreach (var x in Branches(leg)) yield return x; }
    }

    public static List<(Severity Severity, string Message)> CheckInstruction(LadderProgram p, int fileNumber, Instruction ins, bool slcNoIo)
    {
        var o = new List<(Severity, string)>();
        if (!InstructionTable.TryFor(ins, out var spec)) { o.Add((Severity.Error, $"unknown instruction {ins.Mnemonic}")); return o; }
        if (spec == InstructionTable.OsrSlc500)
            o.Add((InstructionSets.ProcessorOf(p) is "ML1100" or "ML1400" ? Severity.Error : Severity.Info,
                "OSR with one operand is the SLC 500 / MicroLogix 1000 form (1747-RM001G p.2-5); MicroLogix 1100 and 1400 OSR has Storage Bit and Output Bit (1763-RM001D p.164)"));
        if (spec.HasExpression)
        {
            // CPT (1766-RM001J pp.156-158): the Expression words must be Table 99 sub instructions, parentheses, addresses or numbers.
            try
            {
                CptExpression.Check(ins.Expression ?? "");
                foreach (var eo in CptExpression.Operands(ins.Expression!))
                    if (eo.Kind is OperandKind.Address or OperandKind.NamedFile or OperandKind.FunctionFile)
                        foreach (var (sev, msg) in CheckOperand(p, fileNumber, spec, OperandRole.Source, eo, slcNoIo))
                            o.Add((sev, $"CPT Expression {eo.Text()}: {msg}"));
            }
            catch (FormatException ex) { o.Add((Severity.Error, ex.Message)); }
        }
        if (ins.Operands.Count != spec.Roles.Length)
        {
            o.Add((Severity.Error, $"{ins.Mnemonic} needs {spec.Roles.Length} operand(s), has {ins.Operands.Count}")); return o;
        }
        for (int k = 0; k < spec.Roles.Length; k++)
        {
            var label = spec.BoxFields.FirstOrDefault(f => f.Index == k)?.Label ?? "operand";
            foreach (var (sev, msg) in CheckOperand(p, fileNumber, spec, spec.Roles[k], ins.Operands[k], slcNoIo))
                o.Add((sev, $"{ins.Mnemonic} {label} {ins.Operands[k].Text()}: {msg}"));
        }
        // RM p.180: compare instructions, both sources cannot be immediate values.
        if (ins.Mnemonic is "EQU" or "NEQ" or "LES" or "GRT" or "LEQ" or "GEQ" && ins.Operands.All(x => x.Kind == OperandKind.Immediate))
            o.Add((Severity.Error, $"{ins.Mnemonic}: both sources cannot be immediate values (1763-RM001D p.180)"));
        // 1763-RM001D p.212 (1766-RM001J p.171): AND, OR, XOR Source A and Source B cannot both be constants.
        if (ins.Mnemonic is "AND" or "OR" or "XOR" && ins.Operands.Count == 3 && ins.Operands.Take(2).All(x => x.Kind == OperandKind.Immediate))
            o.Add((Severity.Error, $"{ins.Mnemonic}: Source A and Source B cannot both be constants (1763-RM001D p.212)"));
        // RM p.184: LIM combinations.
        if (ins.Mnemonic == "LIM")
        {
            bool lo = ins.Operands[0].Kind == OperandKind.Immediate, t = ins.Operands[1].Kind == OperandKind.Immediate, hi = ins.Operands[2].Kind == OperandKind.Immediate;
            if (t && (lo || hi)) o.Add((Severity.Error, "LIM: with a constant Test, Low Lim and High Lim must be addresses (p.184)"));
            if (!t && lo && hi) o.Add((Severity.Error, "LIM: Low Lim and High Lim cannot both be constants (p.184)"));
        }
        if (spec.IsTimer)
        {
            var tb = ins.TimeBase; var who = $"{ins.Mnemonic} {ins.Operands[0].Text()}";
            if (tb is null) o.Add((Severity.Warning, $"{who}: time base unknown; set it before Save As .SLC"));
            else if (!InstructionTable.TimeBases.Contains(tb)) o.Add((Severity.Error, $"{ins.Mnemonic}: time base {tb} is not 0.001, 0.01 or 1.0 (p.168)"));
            else if (ins.TimeBaseSource == TimeBaseSource.Opcode && ins.Opcode is byte opc)
                o.Add((Severity.Info, $"{who}: time base {tb} s (from opcode 0x{opc:X2})"));
            if (ins.Mnemonic is "TOF" or "RTO")
                o.Add((Severity.Info, $"{who}: {BinaryCodec.TofRtoUnsupported}"));
            var w = TcWords(p, ins.Operands[0]);
            if (w is not null)
            {
                int pre = FileTypes.S16(w[1]), acc = FileTypes.S16(w[2]);
                if (pre < 0) o.Add((Severity.Error, $"{ins.Mnemonic} preset {pre}: range is 0 to 32767 (p.167)"));
                if (acc < 0) o.Add((Severity.Error, $"{ins.Mnemonic} accum {acc}: range is 0 to 32767 (p.167)"));
                // Secondary cross-check only: CTL bits 8/9 are RSLogix time-base flags, never status (RM p.167-168).
                var ctlTb = FileTypes.TimeBaseFromTimerCtl(w[0]);
                if (tb is not null && InstructionTable.TimeBases.Contains(tb) && ctlTb != tb
                    && FileTypes.TimeBaseSeconds(ctlTb) != FileTypes.TimeBaseSeconds(tb))
                    o.Add((Severity.Warning, $"{who}: CTL word 0x{w[0]:X4} bits 8/9 imply time base {ctlTb ?? "(both set)"} but the instruction says {tb}" +
                        (ins.TimeBaseSource == TimeBaseSource.Opcode ? " (opcode)" : "") + "; the instruction is used. Bits 8/9 are not status bits"));
            }
        }
        if (spec.Side == InstructionSide.Output)
        {
            var dst = spec.Roles.Select((r, i) => (r, i)).Where(x => x.r is OperandRole.Bit or OperandRole.Dest).Select(x => ins.Operands[x.i]);
            if (spec.Mnemonic is "OSR" or "OSF") dst = ins.Operands;
            foreach (var d in dst.Where(d => d.IsAddress))
                if (NeverWriteFiles.Contains(d.DataKey))
                    o.Add((Severity.Warning, $"{ins.Mnemonic} writes {d.Text()} ({(d.FileType == 'S' ? "status" : "input image")} file)"));
        }
        return o;
    }

    static int[]? TcWords(LadderProgram p, Operand op) =>
        op.IsAddress && p.Data.TryGetValue(op.DataKey, out var df) && op.Element < df.ElementCount ? df.ElementWords(op.Element) : null;

    /// <summary>Validate one operand against its role. Empty result = OK.</summary>
    public static List<(Severity, string)> CheckOperand(LadderProgram p, int fileNumber, InstructionSpec spec, OperandRole role, Operand op, bool slcNoIo)
    {
        var o = new List<(Severity, string)>();
        void E(string m) => o.Add((Severity.Error, m));
        switch (role)
        {
            case OperandRole.ProgramFile:
                if (op.Kind != OperandKind.Immediate || !int.TryParse(op.Value, NumberStyles.None, CultureInfo.InvariantCulture, out var n))
                { E("must be a program file number"); break; }
                if (p.FindFile(n) is null) E($"program file {n} does not exist");
                else if (n == fileNumber) o.Add((Severity.Warning, "subroutine calls its own file"));
                if (n < 3) E("subroutine file numbers start at 3 (file 2 is the main program)");
                return o;
            case OperandRole.Source:
                if (op.Kind == OperandKind.Immediate)
                {
                    if (!int.TryParse(op.Value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var v) || v < -32768 || v > 32767)
                        E("constant must be -32768 to 32767 (word)");
                    return o;
                }
                break;
        }
        if (op.Kind == OperandKind.FunctionFile) { o.AddRange(CheckFunctionFile(p, role, op)); return o; }
        if (op.Kind == OperandKind.NamedFile) { o.AddRange(CheckNamedFile(p, role, op)); return o; }
        if (op.Kind != OperandKind.Address) { E((role == OperandRole.Dest ? "destination must be an address" : "must be an address") + $", for example {SlcFormat.ExampleFor(role)}"); return o; }
        if (op.IsIndirect || op.HashPrefix)
        {
            o.AddRange(CheckIndirect(p, role, op));
            return o;
        }
        char t = op.FileType;
        switch (role)
        {
            case OperandRole.Bit:
                if (!op.IsBit) E("bit address expected, for example B3:0/0 (word 0, bit 0)");
                if (t is 'F' or 'R') E($"{t} file bits are not supported by this editor");
                break;
            case OperandRole.Source:
            case OperandRole.Dest:
                if (op.IsBit) E("word address expected, not a bit, for example N7:0");
                if (t == 'F') E("floating point (F) operands are not supported by this editor");
                if (t is 'T' or 'C' && op.Word == 0) E($"use .PRE or .ACC of a {(t == 'T' ? "timer" : "counter")} element");
                break;
            case OperandRole.Timer:
                if (t != 'T' || op.IsBit || op.Word != 0) E("timer element expected (for example T4:0)");
                break;
            case OperandRole.Counter:
                if (t != 'C' || op.IsBit || op.Word != 0) E("counter element expected (for example C5:0)");
                break;
            case OperandRole.ResetTarget:
                if (t is not ('T' or 'C' or 'R') || op.IsBit || op.Word != 0) E("timer, counter or control element expected (p.177)");
                break;
        }
        if (op.IsBit && (op.Bit < 0 || op.Bit > 15)) E("bit number must be 0 to 15");
        // existence and range
        if (!p.Data.TryGetValue(op.DataKey, out var df))
        {
            if (p.SourceKind == ProgramSourceKind.Rss) return o;   // data tables are not read from .RSS yet: no range check
            if (t is 'O' or 'I' or 'S' && slcNoIo)
            {
                if (t is 'O' or 'I' && op.Element != 0 && SlotWords(p, t, op.Element) is not int) E($"slot {op.Element} is not in this program's I/O configuration");
            }
            else E($"data file {(t is 'O' or 'I' or 'S' ? t.ToString() : op.DataKey)} does not exist in this program");
            return o;
        }
        if (t is 'O' or 'I')
        {
            if (op.Element != 0)
            {
                // Expansion slots: the SLOT lines of the .SLC header (I/O Configuration), SCAN_IN / SCAN_OUT words per slot.
                if (SlotWords(p, t, op.Element) is not int sw) E($"slot {op.Element} is not in this program's I/O configuration");
                else if (op.Word >= sw) E($"word {op.Word} beyond slot {op.Element} {(t == 'I' ? "SCAN_IN" : "SCAN_OUT")} {sw} words");
            }
            else if (op.Word >= df.Words.Count) E($"word {op.Word} beyond {t} file size ({df.Words.Count} words)");
        }
        else if (op.Element >= df.ElementCount)
            E($"element {op.Element} beyond {op.DataKey} size ({df.ElementCount} elements)");
        return o;
    }

    /// <summary>Words of an expansion slot (SCAN_IN for I, SCAN_OUT for O) from the .SLC SLOT lines; null when the slot is not configured.</summary>
    static int? SlotWords(LadderProgram p, char t, int slot)
    {
        try
        {
            var s = IoConfiguration.FromProgram(p).Slots.FirstOrDefault(x => x.Number == slot);
            if (s is null) return null;
            int w = t == 'I' ? s.InWords : s.OutWords;
            return w > 0 ? w : null;
        }
        catch (InvalidDataException) { return null; }
    }

    /// <summary>Function file operands (FunctionFiles): the file must exist on the project's processor, bits for bit roles,
    /// words for word roles. Timer/counter/reset/program-file roles never take a function file.</summary>
    static List<(Severity, string)> CheckFunctionFile(LadderProgram p, OperandRole role, Operand op)
    {
        var o = new List<(Severity, string)>();
        void E(string m) => o.Add((Severity.Error, m));
        var fam = InstructionSets.ProcessorOf(p);
        if (!FunctionFiles.Exists(op.Function ?? "", fam))
            E($"{op.Function} is not a function file on {(fam ?? "this processor")} (1763-RM001D User Memory table; 1766-RM001J Table 10)");
        bool isBit = op.Bit.HasValue || (op.Member?.StartsWith('/') ?? false);
        switch (role)
        {
            case OperandRole.Bit: if (!isBit) E("bit address expected, for example RTC:0/BL"); break;
            case OperandRole.Source:
            case OperandRole.Dest: if (isBit) E("word address expected, not a bit, for example RTC:0.HR"); break;
            default: E("a function file address cannot be used here"); break;
        }
        if (role == OperandRole.Dest && op.Function == "RTC" && op.Member == "DOW")
            E("RTC:0.DOW is read-only (1766-RM001J Table 12)");
        return o;
    }

    /// <summary>ST and M0/M1 operands (OperandKind.NamedFile). ST: word addresses only (1766-RM001J Table 142 has no bit
    /// form); the data file and element must exist. M0/M1 are SLC 500 specialty module files (1747-RM001G p.E-19); MicroLogix
    /// 1100 and 1400 have no M files (not in 1763-RM001D or 1766-RM001J data file lists).</summary>
    static List<(Severity, string)> CheckNamedFile(LadderProgram p, OperandRole role, Operand op)
    {
        var o = new List<(Severity, string)>();
        void E(string m) => o.Add((Severity.Error, m));
        if (role is not (OperandRole.Source or OperandRole.Dest or OperandRole.Bit)) { E("a string or module file address cannot be used here"); return o; }
        if (op.Function == "M")
        {
            if (InstructionSets.ProcessorOf(p) is "ML1100" or "ML1400") E("M0/M1 files exist only on SLC 500 specialty I/O modules (1747-RM001G p.E-19)");
            if (role == OperandRole.Bit && op.Bit is null) E("bit address expected, for example M1:1.0/0");
            if (role is OperandRole.Source or OperandRole.Dest && op.Bit is not null) E("word address expected, not a bit");
            return o;
        }
        if (role == OperandRole.Bit) { E("string file addresses are word addresses (1766-RM001J Table 142)"); return o; }
        if (p.SourceKind == ProgramSourceKind.Rss && p.Data.Count == 0) return o;
        if (op.FilePtr is null)
        {
            if (!p.Data.TryGetValue("ST" + op.FileNumber, out var df)) E($"data file ST{op.FileNumber} does not exist in this program");
            else if (op.ElementPtr is null && op.Element >= df.ElementCount) E($"element {op.Element} beyond ST{op.FileNumber} size ({df.ElementCount} elements)");
        }
        if (op.IsIndirect)
        {
            foreach (var ptr in new[] { op.FilePtr, op.ElementPtr })
            {
                if (ptr is null) continue;
                if (ptr.IsBit) E($"pointer {ptr.Text()} must be a word address, not a bit");
                if (!p.Data.TryGetValue(ptr.DataKey, out var pdf))
                {
                    if (ptr.FileType is not ('S' or 'I' or 'O')) E($"pointer data file {ptr.DataKey} does not exist in this program");
                }
                else if (ptr.Element >= pdf.ElementCount)
                    E($"pointer {ptr.Text()} is beyond {ptr.DataKey} size ({pdf.ElementCount} elements)");
            }
            o.Add((Severity.Info, "indirect/indexed: the resolved address is checked online against the data file size"));
        }
        return o;
    }

    /// <summary>Indirect and indexed operands (1763-RM001D pp. 84-87; RSLogix help 199356). Offline, the pointer value is
    /// unknown at run time, so only the form, the pointer addresses, and the forbidden target files are checked here.</summary>
    static List<(Severity, string)> CheckIndirect(LadderProgram p, OperandRole role, Operand op)
    {
        var o = new List<(Severity, string)>();
        void E(string m) => o.Add((Severity.Error, m));
        void W(string m) => o.Add((Severity.Warning, m));
        var t = op.FileType;
        if (op.IsIndirect && AddressDisplay.IndirectForbiddenTargets.Contains(t.ToString(), StringComparer.OrdinalIgnoreCase))
            E($"indirect addressing cannot be used with {t} files (1763-RM001D p.84)");
        if (op.HashPrefix && t is 'T' or 'C' or 'R')
            E("indexed (#) addressing does not work in timer, counter, or control files (RSLogix help: Indexed addressing)");
        if (role == OperandRole.Bit && !op.IsBit) E("bit address expected, for example B3/[N10:2] or B3:0/[N10:2]");
        if (role is OperandRole.Source or OperandRole.Dest && op.IsBit) E("word address expected, not a bit");
        if (role is OperandRole.Timer or OperandRole.Counter or OperandRole.ResetTarget or OperandRole.ProgramFile)
            E("indirect or indexed addresses are not modeled for this operand");
        foreach (var ptr in new[] { op.FilePtr, op.ElementPtr, op.BitPtr })
        {
            if (ptr is null) continue;
            if (ptr.IsBit) E($"pointer {ptr.Text()} must be a word address, not a bit");
            if (!p.Data.TryGetValue(ptr.DataKey, out var pdf))
            {
                if (ptr.FileType is not ('S' or 'I' or 'O')) E($"pointer data file {ptr.DataKey} does not exist in this program");
            }
            else if (ptr.Element >= pdf.ElementCount)
                E($"pointer {ptr.Text()} is beyond {ptr.DataKey} size ({pdf.ElementCount} elements)");
        }
        if (op.FilePtr is null && !p.Data.ContainsKey(op.DataKey) && t is not ('S' or 'I' or 'O'))
            W($"data file {op.DataKey} is not in this program; the indirect target cannot be range-checked offline");
        o.Add((Severity.Info, "indirect/indexed: the resolved address is checked online against the data file size"));
        return o;
    }
}
