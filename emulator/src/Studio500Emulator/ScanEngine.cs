using Studio500.Ladder;

namespace Studio500Emulator;

/// <summary>
/// Scan cycle: input scan, program scan, output scan, housekeeping
/// (1763-RM001D glossary "scan" p. 602). Timer/counter behavior from
/// 1763-RM001D TON/TOF/RTO/CTU/CTD sections (p. 167-176).
/// The program model is Studio500.Ladder (LadderApi). TON time base comes from
/// LadderApi.TimeBaseSeconds / Instruction.TimeBaseSeconds
/// (opcode 0x0F = 0.01 s, 0xA7 = 0.001 s, 0x56 = 1.0 s, or .SLC Params["time_base"]).
/// TOF and RTO are refused: those opcodes are not decoded. CTL bits 8 and 9 are
/// preserved as loaded and are never treated as status (EN/TT/DN are 15/14/13).
/// </summary>
public sealed partial class ScanEngine
{
    public DataTableImage Data { get; }
    public LadderProgram Program { get; internal set; }
    public TimeProvider Clock { get; }

    public long ScanCount { get; private set; }
    public bool FirstScanPending { get; private set; } = true;
    public bool RunEnabled { get; set; } = true;

    /// <summary>
    /// Field image and per-word forces (Machine Sim spec section 2). EmulatorHost shares one IoImage
    /// with every engine it creates so field wiring and forces survive download and online edit.
    /// </summary>
    public MachineSim.IoImage Io { get; set; } = new();

    /// <summary>Legacy word-0 force (kept for /force/input and tests). Bits set in the mask are forced from ForcedI0 at the start of input scan.</summary>
    public ushort? ForcedI0 { get => Io.LegacyForcedI0; set => Io.LegacyForcedI0 = value; }
    public ushort ForcedIMask { get => Io.LegacyForcedIMask; set => Io.LegacyForcedIMask = value; }

    /// <summary>Mnemonics seen at runtime that this engine does not execute. Empty for BENCH_R0.</summary>
    public List<string> MappingGaps { get; } = new();

    private readonly Dictionary<(int File, int Element, string Kind), double> _frac = new();
    private readonly Dictionary<(int File, int Element, string Kind), bool> _prevRung = new();
    private long _lastScanTs;
    private bool _haveLast;

    public ScanEngine(DataTableImage data, LadderProgram program, TimeProvider? clock = null)
    {
        Data = data;
        Program = program;
        Clock = clock ?? TimeProvider.System;
        ProgramLoader.ApplyTimerOpcodeCtl(program, data);
    }

    public void ResetRuntime()
    {
        FirstScanPending = true;
        ScanCount = 0;
        _frac.Clear();
        _prevRung.Clear();
        _haveLast = false;
        Debug.ResetExecution("reset");
        // TON resets on mode change (RM). Keep CTL bits 8/9 (internal time-base flags).
        for (int e = 0; e < Data.ElementCount(4, BenchFiles.TypeT); e++)
        {
            var t = Data.GetTimer(4, e);
            Data.SetTimer(4, e, Data.ApplyTimerInternalCtl(4, e, 0), t.Pre, 0);
        }
    }

    public void ScanOnce()
    {
        if (Debug.IsPausedIdle) return;
        if (Debug.UseInstrumentedScan)
        {
            InstrumentedScanOnce();
            return;
        }

        if (!RunEnabled || Program.Files.Count == 0) return;
        if (!BeginScan(out double dt, out bool first)) return;
        var main = Program.FindFile(2) ?? Program.Files[0];
        RunFile(main, dt, jsrDepth: 0);
        EndScan(first);
    }

    bool BeginScan(out double dt, out bool first)
    {
        long nowTs = Clock.GetTimestamp();
        dt = 0;
        if (_haveLast)
        {
            dt = Clock.GetElapsedTime(_lastScanTs, nowTs).TotalSeconds;
            if (dt < 0) dt = 0;
            // Cap a pause so a stalled process does not jump timers by seconds.
            if (dt > 0.25) dt = 0.25;
        }
        if (Debug.ConsumeFrozenDt())
            dt = 0;
        _lastScanTs = nowTs;
        _haveLast = true;

        InputScan();
        RefreshRtcStatusWords();

        first = FirstScanPending;
        SetS1FirstScan(first);
        return true;
    }

    void EndScan(bool first)
    {
        if (first)
        {
            FirstScanPending = false;
            SetS1FirstScan(false);
            // B11:0/1 SIM_PERMIT is no longer written back after the first-scan OTU
            // (Machine Sim design Rev 4). The program owns it, as on the real PLC.
        }

        OutputScan();
        ScanCount++;
    }

    /// <summary>
    /// Every I: word: I[w] = (field[w] &amp; ~forceMask[w]) | (forceValue[w] &amp; forceMask[w]) while a sim is
    /// loaded; with no sim, forces merge over the current I: data exactly as before. See IoImage.ApplyInputScan.
    /// </summary>
    private void InputScan() => Io.ApplyInputScan(Data);

    private static void OutputScan()
    {
        // O image is written by OTE/OTU during the program scan (image-table model).
    }

    private void SetS1FirstScan(bool on)
    {
        ushort s1 = Data.GetWord(2, BenchFiles.TypeS, 1, 0);
        if (on) s1 = (ushort)(s1 | (1 << StatusBits.FirstScan));
        else s1 = (ushort)(s1 & ~(1 << StatusBits.FirstScan));
        Data.SetWord(2, BenchFiles.TypeS, 1, 0, s1);
    }

    private void RunFile(ProgramFile file, double dt, int jsrDepth)
    {
        if (jsrDepth > 8) return; // RM fault 0030 nesting; refuse silently rather than invent a fault file
        foreach (var rung in file.Rungs)
        {
            if (!RunElements(rung.Elements, incoming: true, dt, jsrDepth, out _))
                return;
        }
    }

    /// <summary>
    /// Walk a list of Studio500.Ladder elements (instructions and Branch nodes).
    /// Returns false if END stops the file. Uses the model as-is; no second representation.
    /// </summary>
    private bool RunElements(List<LadderElement> elements, bool incoming, double dt, int jsrDepth, out bool cond)
    {
        cond = incoming;
        foreach (var el in elements)
        {
            if (Debug.Halted)
                return true;
            if (el is Branch branch)
            {
                cond = RunBranch(branch, cond, dt, jsrDepth);
                continue;
            }
            var ins = (Instruction)el;
            if (ins.Mnemonic == "END")
            {
                RecordInstruction(ins, cond, cond, null);
                return false;
            }
            if (TryInstrumentedJsr(ins, cond, dt, jsrDepth, out bool jsrOut))
            {
                cond = jsrOut;
                continue;
            }
            bool inn = cond;
            cond = ApplyInstruction(ins, cond, dt, jsrDepth);
            RecordInstruction(ins, inn, cond, null);
        }
        return true;
    }

    private bool RunBranch(Branch branch, bool incoming, double dt, int jsrDepth)
    {
        bool any = false;
        int legNo = 0;
        foreach (var leg in branch.Legs)
        {
            if (Debug.Halted)
                return any;
            int start = Debug.Recording?.Count ?? 0;
            RunElements(leg, incoming, dt, jsrDepth, out bool c);
            if (Debug.Recording is { } rec)
            {
                for (int i = start; i < rec.Count; i++)
                    rec[i] = new InstructionEval
                    {
                        Index = rec[i].Index,
                        Mnemonic = rec[i].Mnemonic,
                        Operands = rec[i].Operands,
                        Path = "leg" + legNo,
                        Incoming = rec[i].Incoming,
                        Outgoing = rec[i].Outgoing,
                    };
            }
            if (c) any = true;
            legNo++;
        }
        return any;
    }

    private bool ApplyInstruction(Instruction inst, bool cond, double dt, int jsrDepth)
    {
        switch (inst.Mnemonic)
        {
            case "XIC":
                return cond && ReadBit(inst.Operands[0]);
            case "XIO":
                return cond && !ReadBit(inst.Operands[0]);
            case "LES":
            case "EQU":
            case "NEQ":
            case "GRT":
            case "GEQ":
            case "LEQ":
                // Compare instructions: 1766-RM001J ch. 9 pp. 127-129 (see ScanEngine.StudioInstructions.cs).
                return cond && Compare(inst);
            case "CLR":
                if (cond) DoClr(inst);
                return cond;
            case "MUL":
                if (cond) DoMul(inst);
                return cond;
            case "DIV":
                if (cond) DoDiv(inst);
                return cond;
            case "ONS":
            {
                // Always evaluate: C# && would skip the storage update when cond is already false.
                bool fire = OneShot(inst.Operands[0], cond);
                return cond && fire;
            }
            case "OTE":
                WriteBit(inst.Operands[0], cond);
                return cond;
            case "OTU":
                if (cond) WriteBit(inst.Operands[0], false);
                return cond;
            case "OTL":
                if (cond) WriteBit(inst.Operands[0], true);
                return cond;
            case "MOV":
                if (cond) DoMov(inst);
                return cond;
            case "ADD":
                if (cond) DoAdd(inst);
                return cond;
            case "AND":
            case "OR":
            case "XOR":
            case "NOT":
                // Logical instructions: 1766-RM001J ch. 12 (see ScanEngine.Logic.cs).
                if (cond) DoLogical(inst);
                return cond;
            case "NEG":
                if (cond) DoNeg(inst);
                return cond;
            case "ABS":
                if (cond) DoAbs(inst);
                return cond;
            case "SQR":
                if (cond) DoSqr(inst);
                return cond;
            case "SCP":
                if (cond) DoScp(inst);
                return cond;
            case "TOD":
                if (cond) DoTod(inst);
                return cond;
            case "FRD":
                if (cond) DoFrd(inst);
                return cond;
            case "CPT":
                if (cond) DoCpt(inst);
                return cond;
            case "JSR":
                if (cond)
                {
                    int n = ProgramLoader.ReadImmediate(inst.Operands[0]);
                    var sub = Program.FindFile(n) ?? throw new InvalidOperationException($"JSR to missing file {n}");
                    RunFile(sub, dt, jsrDepth + 1);
                }
                return cond;
            case "RES":
                if (cond) DoRes(inst.Operands[0]);
                return cond;
            case "TON":
                DoTon(inst, cond, dt);
                return cond;
            case "TOF":
            case "RTO":
                throw new InvalidOperationException(
                    inst.Mnemonic + " is not supported: the processor opcode has not been decoded. "
                    + "LadderApi.TonTimeBaseOpcodes covers TON only (0x0F = 0.01 s, 0xA7 = 0.001 s, 0x56 = 1.0 s).");
            case "COP":
                if (cond) DoCop(inst);
                return cond;
            case "CTU":
                DoCtu(inst, cond);
                return cond;
            case "CTD":
                DoCtd(inst, cond);
                return cond;
            default:
                NoteGap(inst.Mnemonic);
                if (LadderApi.Instructions.TryGetValue(inst.Mnemonic, out var spec) && spec.Side == InstructionSide.Input)
                    return false;
                return cond;
        }
    }

    private void NoteGap(string mnemonic)
    {
        if (!MappingGaps.Contains(mnemonic, StringComparer.Ordinal))
            MappingGaps.Add(mnemonic);
    }

    private bool OneShot(Operand storage, bool incomingTrue)
    {
        // ONS: output is true for one scan on a false-to-true of the preceding condition (RM p. 163).
        bool prev = ReadBit(storage);
        bool fire = incomingTrue && !prev;
        WriteBit(storage, incomingTrue);
        return fire;
    }

    private void DoMov(Instruction inst)
    {
        int v = ReadInt(inst.Operands[0]);
        WriteInt(inst.Operands[1], v);
        // MOV updates math status S:0/0 to S:0/3 (RM p. 218). Exact carry/overflow rules
        // for MOV are not fully re-derived here; zero and sign are set from the destination.
        UpdateMathZs(v);
    }

    private void DoAdd(Instruction inst)
    {
        int a = ReadInt(inst.Operands[0]);
        int b = ReadInt(inst.Operands[1]);
        int sum = a + b;
        bool overflow = sum > short.MaxValue || sum < short.MinValue;
        short dest = unchecked((short)sum);
        WriteInt(inst.Operands[2], dest);
        UpdateMathZs(dest);
        // Overflow trap S:5/0 (bench-design.md citing RM p. 189, p. 477).
        if (overflow)
        {
            ushort s5 = Data.GetWord(2, BenchFiles.TypeS, 5, 0);
            Data.SetWord(2, BenchFiles.TypeS, 5, 0, (ushort)(s5 | 1));
        }
    }

    private void UpdateMathZs(int value)
    {
        ushort s0 = Data.GetWord(2, BenchFiles.TypeS, 0, 0);
        s0 = (ushort)(s0 & ~0x000C); // clear S:0/2 zero and S:0/3 sign; leave C/V (TODO full MOV/ADD flags)
        if (value == 0) s0 = (ushort)(s0 | 0x0004);
        if (value < 0) s0 = (ushort)(s0 | 0x0008);
        Data.SetWord(2, BenchFiles.TypeS, 0, 0, s0);
    }

    private void DoRes(Operand addr)
    {
        int type = ProgramLoader.PcccType(addr.FileType);
        if (type == BenchFiles.TypeT)
        {
            var t = Data.GetTimer(addr.FileNumber, addr.Element);
            Data.SetTimer(addr.FileNumber, addr.Element, Data.ApplyTimerInternalCtl(addr.FileNumber, addr.Element, 0), t.Pre, 0);
            _frac.Remove((addr.FileNumber, addr.Element, "TON"));
        }
        else if (type == BenchFiles.TypeC)
        {
            var c = Data.GetCounter(addr.FileNumber, addr.Element);
            Data.SetCounter(addr.FileNumber, addr.Element, 0, c.Pre, 0);
            _prevRung.Remove((addr.FileNumber, addr.Element, "CTU"));
            _prevRung.Remove((addr.FileNumber, addr.Element, "CTD"));
        }
    }

    private void DoTon(Instruction inst, bool cond, double dt)
    {
        var a = inst.Operands[0];
        var t = Data.GetTimer(a.FileNumber, a.Element);
        var key = (a.FileNumber, a.Element, "TON");
        // CTL bits 8/9 follow the TON opcode time base, not comms writes (bench 23 Nov).
        ushort ctl = (ushort)FileTypes.WithTimerCtlTimeBase(0, inst.TimeBase);
        short acc = t.Acc;
        if (cond)
        {
            ctl = (ushort)(ctl | (1 << StatusBits.TimerEn));
            Accrue(key, dt, TimeBaseOf(inst), ref acc, t.Pre);
            if (acc >= t.Pre)
            {
                acc = t.Pre;
                ctl = (ushort)(ctl | (1 << StatusBits.TimerDn));
            }
            else ctl = (ushort)(ctl | (1 << StatusBits.TimerTt));
        }
        else
        {
            // EN/TT/DN clear when the rung is false (RM TON table). Bits 8/9 stay.
            // On an XIO-own-DN wrap the reset scan would otherwise drop dt. The
            // bench T4:4 free-running 0.001 s TON stays within about 0.1% of
            // 1000/s across 4 s wraps (999.87/s at 8:40 AM ET, 999.438/s at
            // 9:01 AM ET in captures/emulator-parity-t4-20261123.md and
            // emulator-parity-t4-20261123b.md), so the PLC is timing between
            // scans. Park this scan's dt (and leftover frac) for the next true
            // scan. A rung that stays false then clears the park on the next
            // false scan (DN is already clear).
            bool wasDn = (t.Ctl & (1 << StatusBits.TimerDn)) != 0;
            acc = 0;
            if (wasDn)
            {
                _frac.TryGetValue(key, out double frac);
                _frac[key] = frac + dt;
            }
            else
                _frac[key] = 0;
        }
        Data.SetTimer(a.FileNumber, a.Element, ctl, t.Pre, acc);
    }

    private static double TimeBaseOf(Instruction inst)
    {
        double? s = LadderApi.TimeBaseSeconds(inst) ?? inst.TimeBaseSeconds;
        if (s is > 0) return s.Value;
        throw new InvalidOperationException(
            "TON time base is unknown for " + inst + ". Need LadderApi.TimeBaseSeconds / Instruction.TimeBaseSeconds "
            + "(opcode 0x0F = 0.01 s, 0xA7 = 0.001 s, 0x56 = 1.0 s, or .SLC Params[\"time_base\"]).");
    }

    private void Accrue((int File, int Element, string Kind) key, double dt, double timeBase, ref short acc, short pre)
    {
        if (acc >= pre) return;
        if (timeBase <= 0) throw new InvalidOperationException("time base must be positive");
        _frac.TryGetValue(key, out double frac);
        frac += dt;
        int ticks = (int)(frac / timeBase);
        frac -= ticks * timeBase;
        // Do not drop leftover time when this scan hits PRE. Return unused ticks to frac.
        int room = pre > acc ? pre - acc : 0;
        if (ticks > room)
        {
            frac += (ticks - room) * timeBase;
            ticks = room;
        }
        _frac[key] = frac;
        int next = acc + ticks;
        if (next > short.MaxValue) next = short.MaxValue;
        acc = (short)next;
    }

    private void DoCtu(Instruction inst, bool cond)
    {
        var a = inst.Operands[0];
        var c = Data.GetCounter(a.FileNumber, a.Element);
        var key = (a.FileNumber, a.Element, "CTU");
        _prevRung.TryGetValue(key, out bool prev);
        // 1766-RM001J p. 124 Table 61/62: OV and UN stay set until RES; CD belongs to the CTD on the same
        // counter (station programs pair every CTD with a CTU on the same C5 element). Only CU and DN are CTU's.
        ushort ctl = (ushort)(c.Ctl & ((1 << StatusBits.CounterOv) | (1 << StatusBits.CounterUn) | (1 << StatusBits.CounterCd)));
        short acc = c.Acc;
        if (cond && !prev)
        {
            if (acc == short.MaxValue)
            {
                acc = short.MinValue;
                ctl = (ushort)(ctl | (1 << StatusBits.CounterOv));
            }
            else acc++;
        }
        if (cond) ctl = (ushort)(ctl | (1 << StatusBits.CounterCu));
        if (acc >= c.Pre) ctl = (ushort)(ctl | (1 << StatusBits.CounterDn));
        _prevRung[key] = cond;
        Data.SetCounter(a.FileNumber, a.Element, ctl, c.Pre, acc);
    }

    private void DoCtd(Instruction inst, bool cond)
    {
        var a = inst.Operands[0];
        var c = Data.GetCounter(a.FileNumber, a.Element);
        var key = (a.FileNumber, a.Element, "CTD");
        _prevRung.TryGetValue(key, out bool prev);
        // 1766-RM001J p. 124 Table 62: UN (and CTU's OV) stay set until RES; CU belongs to the CTU on the
        // same counter. Only CD and DN are CTD's. Before 24 Nov 2026 this cleared CU and OV every scan.
        ushort ctl = (ushort)(c.Ctl & ((1 << StatusBits.CounterUn) | (1 << StatusBits.CounterOv) | (1 << StatusBits.CounterCu)));
        short acc = c.Acc;
        if (cond && !prev)
        {
            if (acc == short.MinValue)
            {
                acc = short.MaxValue;
                ctl = (ushort)(ctl | (1 << StatusBits.CounterUn));
            }
            else acc--;
        }
        if (cond) ctl = (ushort)(ctl | (1 << StatusBits.CounterCd));
        if (acc >= c.Pre) ctl = (ushort)(ctl | (1 << StatusBits.CounterDn));
        _prevRung[key] = cond;
        Data.SetCounter(a.FileNumber, a.Element, ctl, c.Pre, acc);
    }

    private bool ReadBit(Operand a)
    {
        if (!a.IsAddress || !a.IsBit || (a.Bit is null && a.BitPtr is null))
            throw new InvalidOperationException("bit operand required: " + a.Text());
        if (a.IsIndirect)
        {
            var (rf, re, rb) = ResolveAddress(a);
            if (rb is null) throw new InvalidOperationException("bit operand required: " + a.Text());
            ushort rw = Data.GetWord(rf, ProgramLoader.PcccType(a.FileType), re, a.Word);
            return (rw & (1 << rb.Value)) != 0;
        }
        ushort w = Data.GetWord(a.FileNumber, ProgramLoader.PcccType(a.FileType), a.Element, a.Word);
        return (w & (1 << a.Bit.Value)) != 0;
    }

    private void WriteBit(Operand a, bool value)
    {
        if (!a.IsAddress || !a.IsBit || (a.Bit is null && a.BitPtr is null))
            throw new InvalidOperationException("bit operand required: " + a.Text());
        int type = ProgramLoader.PcccType(a.FileType);
        if (a.IsIndirect)
        {
            var (rf, re, rb) = ResolveAddress(a);
            if (rb is null) throw new InvalidOperationException("bit operand required: " + a.Text());
            ushort iw = Data.GetWord(rf, type, re, a.Word);
            if (value) iw = (ushort)(iw | (1 << rb.Value));
            else iw = (ushort)(iw & ~(1 << rb.Value));
            Data.SetWord(rf, type, re, a.Word, iw);
            return;
        }
        ushort w = Data.GetWord(a.FileNumber, type, a.Element, a.Word);
        if (value) w = (ushort)(w | (1 << a.Bit.Value));
        else w = (ushort)(w & ~(1 << a.Bit.Value));
        Data.SetWord(a.FileNumber, type, a.Element, a.Word, w);
    }

    private int ReadInt(Operand a)
    {
        // Function-file operands (Logic 1.6.2 OperandKind.FunctionFile). RTC:0.YR/MON/DAY/HR/MIN/SEC/DOW
        // words are read from RtcNow; other function files and RTC bits are refused (see TryReadRtc).
        if (a.Kind == OperandKind.FunctionFile)
        {
            if (TryReadRtc(a, out int rtc)) return rtc;
            // TryReadRtc throws for documented-but-unemulated RTC forms (bits, RTC:n).
            // A non-RTC function file has no emulator field mapping: UNKNOWN, never a silent 0.
            NoteUnknown("ReadInt " + a.Text() + ": no sourced model for function file " + (a.Function ?? "?") + " (1763-RM001D p. 36 function files; only RTC:0 words are emulated)");
            throw new InvalidOperationException("function file operand not emulated: " + a.Text());
        }
        if (a.Kind is OperandKind.Immediate or OperandKind.Constant)
            return ProgramLoader.ReadImmediate(a);
        if (a.Kind == OperandKind.NamedFile)
            throw new InvalidOperationException("ST and M file operands are not emulated: " + a.Text());
        if (a.IsIndirect)
        {
            var (rf, re, _) = ResolveAddress(a);
            return Data.GetInt(rf, ProgramLoader.PcccType(a.FileType), re, a.Word);
        }
        return Data.GetInt(a.FileNumber, ProgramLoader.PcccType(a.FileType), a.Element, a.Word);
    }

    private void WriteInt(Operand a, int value)
    {
        // 1766-RM001J Table 12 p. 46: YR/MON/DAY/HR/MIN/SEC are Read/write, DOW/DS/BL Read-only.
        // User-program writes are documented as CPW, MSG, or the programming software (p. 46), not
        // MOV/CLR/ADD/MUL/DIV Dest. 1763-RM001D p. 51 lists every RTC word as read-only in the
        // user program. Function-file Dest is therefore refused, not emulated.
        if (a.Kind == OperandKind.FunctionFile)
        {
            if (!string.Equals(a.Function, "RTC", StringComparison.Ordinal))
                NoteUnknown("WriteInt " + a.Text() + ": no sourced model for writing function file " + (a.Function ?? "?"));
            throw new InvalidOperationException(
                "cannot write " + a.Text() + ": function-file destinations are not emulated "
                + "(1766-RM001J Table 12 / p. 46: RTC writes use CPW, MSG, or programming software; "
                + "1763-RM001D p. 51: RTC words are read-only in the user program)");
        }
        if (a.Kind == OperandKind.NamedFile)
            throw new InvalidOperationException("ST and M file operands are not emulated: " + a.Text());
        if (!a.IsAddress) throw new InvalidOperationException("cannot write an immediate");
        if (a.IsIndirect)
        {
            var (rf, re, _) = ResolveAddress(a);
            Data.SetWord(rf, ProgramLoader.PcccType(a.FileType), re, a.Word, unchecked((ushort)(short)value));
            return;
        }
        Data.SetWord(a.FileNumber, ProgramLoader.PcccType(a.FileType), a.Element, a.Word, unchecked((ushort)(short)value));
    }
}
