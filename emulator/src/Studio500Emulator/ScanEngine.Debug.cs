using Studio500.Ladder;

namespace Studio500Emulator;

public sealed partial class ScanEngine
{
    /// <summary>Studio 500 step-through, pause, and breakpoints. Not used unless a debug command or breakpoint is active, so the ordinary scan path is unchanged.</summary>
    public ScanDebug Debug { get; } = new();

    bool _instrumented;
    List<LadderElement>? _currentElements;

    void InstrumentedScanOnce()
    {
        Debug.Halted = false;
        if (!Debug.MidScan)
        {
            if (!RunEnabled && !Debug.AllowOneScan)
                return;
            if (!BeginScan(out double dt, out bool first))
                return;
            Debug.ScanDt = dt;
            Debug.ScanFirst = first;
            Debug.MidScan = true;
            Debug.Stack.Clear();
            var main = Program.FindFile(2) ?? Program.Files[0];
            Debug.Stack.Add((main.Number, 0, 0));
            Debug.SnapshotWatches(ReadDebugAddress);
        }

        _instrumented = true;
        try
        {
            if (Debug.UnfinishedRemaining is { Count: > 0 } && Debug.UnfinishedFile is int uf)
            {
                ContinueUnfinished();
                if (Debug.Halted) return;
            }
            ContinueFrames();
            if (Debug.Halted) return;
            EndScan(Debug.ScanFirst);
            Debug.AtScanBoundary();
        }
        finally
        {
            _instrumented = false;
        }
    }

    void ContinueFrames()
    {
        while (Debug.Stack.Count > 0 && !Debug.Halted)
        {
            var (fileNo, startRung, depth) = Debug.Stack[^1];
            var file = Program.FindFile(fileNo);
            if (file is null)
            {
                Debug.Stack.RemoveAt(Debug.Stack.Count - 1);
                continue;
            }
            RunFileFrom(file, Debug.ScanDt, depth, startRung);
            if (Debug.Halted) return;
            Debug.Stack.RemoveAt(Debug.Stack.Count - 1);
            if (Debug.UnfinishedRemaining is { Count: > 0 })
            {
                ContinueUnfinished();
                if (Debug.Halted) return;
            }
        }
    }

    void ContinueUnfinished()
    {
        if (Debug.UnfinishedRemaining is null) return;
        var leftover = Debug.UnfinishedRemaining;
        bool incoming = Debug.UnfinishedIncoming;
        int file = Debug.UnfinishedFile ?? 0;
        int rung = Debug.UnfinishedRung ?? 0;
        int depth = Debug.UnfinishedDepth;
        Debug.ClearUnfinished();
        Debug.Recording ??= new List<InstructionEval>();
        _currentElements = leftover;
        bool cont = RunElements(leftover, incoming, Debug.ScanDt, depth, out _);
        _currentElements = null;
        if (Debug.Halted)
        {
            // A nested JSR paused again; leftover after that JSR is already stored.
            return;
        }
        if (Debug.Recording is { } ev)
            Debug.CommitLastRung(file, rung, ev);
        Debug.Recording = null;
        AfterRung(file, rung, lastInFile: false, cont);
    }

    void RunFileFrom(ProgramFile file, double dt, int jsrDepth, int startRung)
    {
        if (jsrDepth > 8) return;
        // This file's own frame. A JSR inside a rung pushes the subroutine frame above it, so Stack[^1] is not this file's frame
        // once the subroutine has paused (it was overwritten before, and the step restarted the subroutine from rung 0 forever).
        int frame = Debug.Stack.Count - 1;
        for (int ri = startRung; ri < file.Rungs.Count && !Debug.Halted; ri++)
        {
            Debug.Stack[frame] = (file.Number, ri, jsrDepth);
            if (Debug.ShouldStopBefore(file.Number, ri))
            {
                Debug.StopBefore(file.Number, ri, "breakpoint " + file.Number + ":" + ri);
                // Leave this frame's rung index at ri so resume executes it.
                return;
            }
            Debug.Position = new DebugPosition { File = file.Number, Rung = ri, Phase = "before" };
            var ev = new List<InstructionEval>();
            Debug.Recording = ev;
            var rung = file.Rungs[ri];
            _currentElements = rung.Elements;
            bool cont = RunElements(rung.Elements, incoming: true, dt, jsrDepth, out _);
            _currentElements = null;
            if (Debug.Halted)
            {
                // Paused inside a JSR. This frame stays on rung ri as unfinished.
                Debug.UnfinishedFile = file.Number;
                Debug.UnfinishedRung = ri;
                Debug.UnfinishedDepth = jsrDepth;
                // The subroutine frame stays on top and finishes first. Elements after the JSR on this rung are in
                // UnfinishedRemaining, so this frame resumes at the next rung, not at this one.
                Debug.Stack[frame] = (file.Number, ri + 1, jsrDepth);
                return;
            }
            Debug.CommitLastRung(file.Number, ri, ev);
            Debug.Recording = null;
            Debug.Stack[frame] = (file.Number, ri + 1, jsrDepth);
            AfterRung(file.Number, ri, lastInFile: ri == file.Rungs.Count - 1, cont);
            if (!cont) return;
        }
    }

    void AfterRung(int file, int rung, bool lastInFile, bool fileContinues)
    {
        var dataHit = Debug.DataHit(ReadDebugAddress);
        if (dataHit is not null)
        {
            Debug.StopAfter(file, rung, "data breakpoint " + dataHit.Id + " " + dataHit.Address, fileContinues && !lastInFile);
            return;
        }
        bool budgetDone = Debug.ConsumeRungBudget();
        if (budgetDone)
        {
            Debug.StopAfter(file, rung, "step-rung", fileContinues && !lastInFile);
            return;
        }
        if (Debug.ShouldStopAfterFile(file, rung, lastInFile))
        {
            Debug.StopAfter(file, rung, "run-to-end-of-file", false);
        }
    }

    void RecordInstruction(Instruction ins, bool incoming, bool outgoing, string? path)
    {
        if (Debug.Recording is null) return;
        Debug.Recording.Add(new InstructionEval
        {
            Index = Debug.Recording.Count,
            Mnemonic = ins.Mnemonic,
            Operands = ins.Operands.Select(o => o.Text()).ToArray(),
            Path = path,
            Incoming = incoming,
            Outgoing = outgoing,
        });
    }

    /// <summary>
    /// Instrumented JSR: run the subroutine now. If the sub pauses, save any elements after the JSR
    /// on this list so they can run when the sub returns. JSRs inside a branch leave later legs of
    /// that branch un-run after a mid-sub pause (UNKNOWN vs a real PLC; flagged in the API notes).
    /// </summary>
    bool TryInstrumentedJsr(Instruction inst, bool cond, double dt, int jsrDepth, out bool outgoing)
    {
        outgoing = cond;
        if (!_instrumented || inst.Mnemonic != "JSR" || !cond) return false;
        int n = ProgramLoader.ReadImmediate(inst.Operands[0]);
        var sub = Program.FindFile(n) ?? throw new InvalidOperationException("JSR to missing file " + n);
        RecordInstruction(inst, cond, cond, null);
        // Remaining elements on this series list, after the JSR.
        if (_currentElements is not null)
        {
            int idx = _currentElements.IndexOf(inst);
            if (idx >= 0 && idx + 1 < _currentElements.Count)
            {
                Debug.UnfinishedRemaining = _currentElements.GetRange(idx + 1, _currentElements.Count - idx - 1);
                Debug.UnfinishedIncoming = cond;
            }
        }
        Debug.Stack.Add((sub.Number, 0, jsrDepth + 1));
        RunFileFrom(sub, dt, jsrDepth + 1, 0);
        if (!Debug.Halted)
        {
            if (Debug.Stack.Count > 0 && Debug.Stack[^1].File == sub.Number)
                Debug.Stack.RemoveAt(Debug.Stack.Count - 1);
            // leftover after JSR is handled by the caller when the sub finishes without a halt;
            // if leftover was set, the current RunElements would also walk those elements, so clear
            // and let RunElements continue normally.
            Debug.UnfinishedRemaining = null;
        }
        return true;
    }

    internal int ReadDebugAddress(string address)
    {
        var a = SlcFormat.ParseOperand(address);
        if (a.Kind == OperandKind.Immediate || a.Kind == OperandKind.Constant)
            return ProgramLoader.ReadImmediate(a);
        if (a.Kind == OperandKind.FunctionFile)
            throw new InvalidOperationException("function-file data breakpoints are not emulated: " + address);
        if (!a.IsAddress)
            throw new InvalidOperationException("not an address: " + address);
        int type = ProgramLoader.PcccType(a.FileType);
        if (a.IsBit && a.Bit is int bit)
        {
            ushort w = Data.GetWord(a.FileNumber, type, a.Element, a.Word);
            return (w & (1 << bit)) != 0 ? 1 : 0;
        }
        return Data.GetInt(a.FileNumber, type, a.Element, a.Word);
    }
}
