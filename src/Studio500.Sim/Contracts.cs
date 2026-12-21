// Copyright (c) Bartlow Enterprises. All rights reserved.
// Machine Sim host contract as seen by Studio500.Sim (spec sections 1-3, 7.2).
// These mirror the team's Studio500Emulator.MachineSim types member for member, so the host adapter is a
// thin pass-through (see docs/machine-sim-host-adapter.md). Studio500.Sim cannot reference the emulator
// (the emulator will reference Studio500.Sim), so the shapes are restated here.
namespace Studio500.Sim.Contracts;

/// <summary>Processor mode as the hook sees it (spec section 1). Same order as Studio500Emulator.MachineSim.ProcessorMode.</summary>
public enum SimProcessorMode { Run, Program, Test, Fault }

/// <summary>Read-only data table view. Same members as Studio500Emulator.MachineSim.IDataTableView. No allocation.</summary>
public interface ISimTable
{
    bool TryGetWord(int file, int type, int element, int sub, out ushort value);
    bool TryGetBit(int file, int type, int element, int sub, int bit, out bool value);
    int ElementCount(int file, int type);
}

/// <summary>The only writable surface (spec section 2). Flat I: word index (embedded words, then slot 1, 2, ...).</summary>
public interface ISimFieldInputs
{
    int WordCount { get; }
    ushort Get(int word);
    void SetBit(int word, int bit, bool on);
    void SetWord(int word, ushort value, ushort mask);
}

/// <summary>What the output terminals drive (spec sections 3, 7.1): O: in Run, all 0 in Program and Fault.</summary>
public interface ISimPhysicalOutputs
{
    int WordCount { get; }
    ushort Get(int word);
    bool GetBit(int word, int bit);
}

/// <summary>Event kinds. Byte values equal Studio500Emulator.MachineSim.SimEventKind.</summary>
public enum SimEventKind : byte { RuleFired = 1, DeviceState = 2, FaultOn = 3, FaultOff = 4, Info = 5 }

/// <summary>One event. Source = device, rule or fault index; Code and Value are model-defined. Describe() turns it into text outside Gate.</summary>
public readonly record struct SimEventRecord(SimEventKind Kind, long ScanCount, TimeSpan Now, int Source, int Code, int Value);

/// <summary>Preallocated ring the model writes into during Tick (spec 7.2). Must not allocate. False when full (event dropped).</summary>
public interface ISimEventSink
{
    bool TryWrite(in SimEventRecord e);
}

/// <summary>Per-tick context, same fields as Studio500Emulator.MachineSim.ScanHookContext.</summary>
public readonly record struct SimTickContext(
    long ScanCount,
    TimeSpan Now,
    TimeSpan Delta,
    SimProcessorMode Mode,
    ISimTable Table,
    ISimPhysicalOutputs Outputs,
    ISimFieldInputs Field);

/// <summary>PCCC file type bytes (same values as Studio500Emulator.BenchFiles.TypeO etc.).</summary>
public static class SimFileTypes
{
    public const int O = 0x82, I = 0x83, S = 0x84, B = 0x85, T = 0x86, C = 0x87, R = 0x88, N = 0x89, F = 0x8A;

    public static int OfLetter(char c) => c switch
    {
        'O' => O, 'I' => I, 'S' => S, 'B' => B, 'T' => T, 'C' => C, 'R' => R, 'N' => N, 'F' => F, _ => 0,
    };
}

/// <summary>A simple preallocated ring for tests, Verify and the editor preview. Single producer, single consumer.</summary>
public sealed class SimEventBuffer : ISimEventSink
{
    private readonly SimEventRecord[] _buf;
    private long _head, _tail;
    public long Dropped { get; private set; }
    public SimEventBuffer(int capacity = 1024) => _buf = new SimEventRecord[Math.Max(2, capacity)];
    public int Count => (int)(_head - _tail);
    public bool TryWrite(in SimEventRecord e)
    {
        if (_head - _tail >= _buf.Length) { Dropped++; return false; }
        _buf[_head % _buf.Length] = e; _head++;
        return true;
    }
    public bool TryRead(out SimEventRecord e)
    {
        if (_tail >= _head) { e = default; return false; }
        e = _buf[_tail % _buf.Length]; _tail++;
        return true;
    }
    public void Clear() { _tail = _head; Dropped = 0; }
}
