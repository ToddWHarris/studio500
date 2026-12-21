namespace Studio500Emulator.MachineSim;

// Machine Sim host contract. Source of truth:
// docs/machine-sim-interface-v2-agreed.md sections 1-4, 7, 9, 9a.
// The model, validator and evaluator (Studio500.Sim, SimModel.Tick) are the suite's; this file is the host side.

/// <summary>Processor mode as the hook sees it, derived from S2:1 and S2:6 (spec section 1).</summary>
public enum ProcessorMode
{
    Run,
    Program,
    Test,
    Fault,
}

/// <summary>Spec section 1. Called by EmulatorHost under Gate once per loop iteration. Must not allocate, log, or do I/O.</summary>
public interface IScanHook
{
    void AfterScan(in ScanHookContext ctx);
}

/// <summary>Spec section 1, verbatim field list.</summary>
public readonly record struct ScanHookContext(
    long ScanCount,
    TimeSpan Now,
    TimeSpan Delta,
    ProcessorMode Mode,
    IDataTableView Table,
    IPhysicalOutputs Outputs,
    IFieldInputs Field);

/// <summary>Read-only view of the live data table (any file, element, word, bit). No allocation.</summary>
public interface IDataTableView
{
    /// <summary>False when the file or word does not exist. Type is the PCCC type byte (BenchFiles.TypeO etc.).</summary>
    bool TryGetWord(int file, int type, int element, int sub, out ushort value);
    bool TryGetBit(int file, int type, int element, int sub, int bit, out bool value);
    /// <summary>Elements in a file (word files: words; T/C/R: 3-word elements), 0 if absent.</summary>
    int ElementCount(int file, int type);
}

/// <summary>Spec section 2, verbatim. Word index is the flat I: word index (see IoLayout).</summary>
public interface IFieldInputs
{
    int WordCount { get; }
    ushort Get(int word);
    void SetBit(int word, int bit, bool on);
    void SetWord(int word, ushort value, ushort mask);
}

/// <summary>
/// Spec section 3 and 7.1: what the output terminals drive. Get(word) is the spec member;
/// WordCount and GetBit are host additions for convenience.
/// </summary>
public interface IPhysicalOutputs
{
    int WordCount { get; }
    ushort Get(int word);
    bool GetBit(int word, int bit);
}

/// <summary>Host-side event kinds. Codes and values are model-defined integers so Tick never allocates.</summary>
public enum SimEventKind : byte
{
    RuleFired = 1,
    DeviceState = 2,
    FaultOn = 3,
    FaultOff = 4,
    Info = 5,
}

/// <summary>One event, written by the model during Tick into the preallocated SimEventRing.</summary>
public readonly record struct SimEvent(SimEventKind Kind, long ScanCount, TimeSpan Now, int Source, int Code, int Value);

/// <summary>A loaded sim. The host calls AfterScan under Gate. Everything else is called under Gate too, except Describe.</summary>
public interface ISimModel : IScanHook
{
    /// <summary>/sim/reset and load: devices to their initial state. Field image is already cleared to 0. Under Gate.</summary>
    void Reset(IFieldInputs field);
    /// <summary>For /sim/status. Under Gate, may allocate.</summary>
    SimModelStatus GetStatus();
    /// <summary>Text for one drained event. Called OUTSIDE Gate, so use only immutable data (names fixed at load).</summary>
    string Describe(in SimEvent e);
}

public sealed record SimDeviceState(string Id, string Name, string State);
public sealed record SimFaultState(string Id, string Name, bool Active);
public sealed record SimModelStatus(IReadOnlyList<SimDeviceState> Devices, IReadOnlyList<SimFaultState> Faults);

/// <summary>What the host gives a loader. Layout is the emulator's real I/O (catalog plus configured expansion).</summary>
public sealed record SimLoadContext(string Path, IoLayout Layout, IDataTableView Table, SimEventRing Events, string? ProjectFolder);

/// <summary>Model is null when Errors is non-empty; the sim refuses to start on any error (spec section 6 Rules).</summary>
public sealed record SimLoadResult(ISimModel? Model, IReadOnlyList<string> Errors)
{
    public static SimLoadResult Fail(params string[] errors) => new(null, errors);
    public static SimLoadResult Ok(ISimModel model) => new(model, Array.Empty<string>());
}

/// <summary>the suite's Studio500.Sim plugs in here (SimModel load + validate). Until then the host uses StubSimModelLoader.</summary>
public interface ISimModelLoader
{
    SimLoadResult Load(SimLoadContext ctx);
}
