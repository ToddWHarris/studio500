// Copyright (c) Bartlow Enterprises. All rights reserved.
// Studio500.Sim plug-in for the team's ML1100 emulator host (docs/machine-sim-host-api-notes.md section 1).
// Compiled INTO the emulator: the team's Studio500Emulator.csproj sets Studio500SrcDir (box ../../../../src, four levels
// up from emulator/src/Studio500Emulator; laptop ../../../../../Studio500/src), references Studio500.Sim and <Compile Include>s this file;
// EmulatorHost then sets Sim.Loader = new Studio500.Sim.Ml1100Host.StudioSimModelLoader(). It also compiles into Studio500.Sim.HostCheck
// for the suite's integration checks against the real EmulatorHost. Pass-through only; Tick allocates nothing.
using Studio500.Sim;
using Studio500.Sim.Contracts;
using Studio500Emulator.MachineSim;

namespace Studio500.Sim.Ml1100Host;

public sealed class StudioSimModelLoader : ISimModelLoader
{
    public SimLoadResult Load(SimLoadContext ctx)
    {
        var doc = SimJson.Load(ctx.Path, out var errs);
        if (doc is null) return new SimLoadResult(null, errs);
        // Identity guard (SimCapabilities.IdentityGuard): the emulator reports its controller through its I/O layout
        // catalog (also /sim/status "catalog"). A 1766 sim is refused on this 1100 emulator before anything is mapped.
        var idErr = SimHostIdentity.Check(doc.Processor, ctx.Layout.Catalog);
        if (idErr is not null) return SimLoadResult.Fail(idErr);
        var layout = ToSimLayout(ctx.Layout, out var lerr);
        if (layout is null) return SimLoadResult.Fail(lerr!);
        var table = new TableAdapter { Inner = ctx.Table };
        var events = new RingAdapter(ctx.Events);
        var model = SimModel.Create(doc, layout, table, events, out var issues);
        if (model is null)
            return new SimLoadResult(null, issues.Where(i => i.Severity == SimSeverity.Error).Select(i => i.ToString()).ToArray());
        return SimLoadResult.Ok(new StudioSimHook(model, table));
    }

    // ======================= I/O LAYOUT MAPPING (the only place that knows the team's IoLayout) =======================
    // Addressing per the owner's SLOTS.SLC (captures/expansion-slots-20261124): each slot is its own I:slot / O:slot
    // file (DATA I:0, I:1, I:3, I:4 and O:0, O:2, O:4, lines 71-91); a slot with 0 words in a direction has no
    // file there (no I:2 for the 1762-OB16, no O:1 / O:3). Studio500.Sim works in (slot, word) and the field image
    // index the team hands us. Today (the team's IoLayout.cs, 09:08) that index is the flat order "slot 0 words,
    // then slot 1, ..." and IoLayout.InputIndex(slot, word) / OutputIndex(slot, word) return it (-1 = none).
    // the team is moving IoLayout to I:slot.word / O:slot.word itself. When that lands, only this block changes:
    // MapIndex below is the single point where (slot, word) becomes the index passed to IFieldInputs /
    // IPhysicalOutputs. Load refuses if the team's layout and Studio500.Sim's disagree on any point.

    /// <summary>the team's (slot, word) to field-image index. Single mapping point.</summary>
    internal static int MapIndex(IoLayout l, bool input, int slot, int word) => input ? l.InputIndex(slot, word) : l.OutputIndex(slot, word);

    /// <summary>the team's IoLayout to the Studio500.Sim layout. Module word counts must match the Sim module catalog.</summary>
    public static Studio500.Sim.SimIoLayout? ToSimLayout(IoLayout l, out string? error)
    {
        static SimIoWord W(IoWord w) => w.Kind switch
        {
            IoWordKind.Discrete => SimIoWord.Discrete(w.PointMask, w.Label),
            // the team's IoWord.RangeKnown (11/24 9:48): an IT4 channel is AnalogUnknownRange; keep it unknown on our side.
            IoWordKind.Analog => w.RangeKnown ? SimIoWord.Analog(w.RawMin, w.RawMax, w.Label) : SimIoWord.AnalogUnknownRange(w.Label),
            _ => SimIoWord.Reserved(w.Label),
        };
        var mods = l.Expansion.Select(m => new SimExpansionModule(m.Slot, m.Catalog, m.Inputs.Select(W).ToArray(), m.Outputs.Select(W).ToArray())).ToArray();
        if (!Studio500.Sim.SimIoLayout.TryCreate(l.Catalog, mods, out var sl, out error))
        {
            error = "emulator I/O config: " + error;
            return null;
        }
        foreach (var (input, map) in new[] { (true, sl!.InputMap), (false, sl.OutputMap) })
            for (int i = 0; i < map.Length; i++)
            {
                int host = MapIndex(l, input, map[i].Slot, map[i].Word);
                if (host != i)
                {
                    error = $"{(input ? 'I' : 'O')}:{map[i].Slot}.{map[i].Word}: the emulator maps it to field word {host}, Studio500.Sim to {i}; refusing to load until the two layouts agree";
                    return null;
                }
            }
        int hostIn = l.InputWordCount, hostOut = l.OutputWordCount;
        if (hostIn != sl.Inputs.Length || hostOut != sl.Outputs.Length)
        {
            error = $"emulator I/O config has {hostIn} input / {hostOut} output words, Studio500.Sim {sl.Inputs.Length} / {sl.Outputs.Length}; refusing to load";
            return null;
        }
        return sl;
    }
    // ===================================== end of I/O layout mapping =====================================

    internal sealed class TableAdapter : ISimTable
    {
        public IDataTableView? Inner;
        public bool TryGetWord(int file, int type, int element, int sub, out ushort value) { value = 0; return Inner is not null && Inner.TryGetWord(file, type, element, sub, out value); }
        public bool TryGetBit(int file, int type, int element, int sub, int bit, out bool value) { value = false; return Inner is not null && Inner.TryGetBit(file, type, element, sub, bit, out value); }
        public int ElementCount(int file, int type) => Inner?.ElementCount(file, type) ?? 0;
    }

    internal sealed class RingAdapter : ISimEventSink
    {
        private readonly SimEventRing _ring;
        public RingAdapter(SimEventRing ring) => _ring = ring;
        public bool TryWrite(in SimEventRecord e) => _ring.TryWrite(new SimEvent((Studio500Emulator.MachineSim.SimEventKind)(byte)e.Kind, e.ScanCount, e.Now, e.Source, e.Code, e.Value));
    }
}

/// <summary>ISimModel over Studio500.Sim.SimModel. Wrappers are allocated once; each tick only swaps references.</summary>
public sealed class StudioSimHook : ISimModel, IDisposable
{
    /// <summary>Unload: clears every fault and stops writing (fault enables survive Reset, not unload). Idempotent:
    /// the team's SimRuntime calls it under Gate on /sim/unload and when a /sim/load replaces a loaded sim (notes section 9),
    /// so a second call (or a call after the model already unloaded) does nothing and never throws.</summary>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        _model.Unload();
    }
    private int _disposed;
    public bool IsDisposed => Volatile.Read(ref _disposed) != 0;

    private readonly SimModel _model;
    private readonly StudioSimModelLoader.TableAdapter _table;
    private readonly FieldAdapter _field = new();
    private readonly OutputsAdapter _outputs = new();

    internal StudioSimHook(SimModel model, StudioSimModelLoader.TableAdapter table) { _model = model; _table = table; }

    public SimModel Model => _model;

    public void AfterScan(in ScanHookContext ctx)
    {
        _table.Inner = ctx.Table;
        _field.Inner = ctx.Field;
        _outputs.Inner = ctx.Outputs;
        var mode = ctx.Mode switch
        {
            ProcessorMode.Run => SimProcessorMode.Run,
            ProcessorMode.Test => SimProcessorMode.Test,
            ProcessorMode.Fault => SimProcessorMode.Fault,
            _ => SimProcessorMode.Program,
        };
        _model.Tick(new SimTickContext(ctx.ScanCount, ctx.Now, ctx.Delta, mode, _table, _outputs, _field));
    }

    public void Reset(IFieldInputs field)
    {
        _field.Inner = field;
        _model.Reset(_field);
    }

    public SimModelStatus GetStatus() => new(
        _model.DeviceStates().Select(d => new SimDeviceState(d.Id, d.Name, d.State)).ToArray(),
        _model.FaultStates().Select(f => new SimFaultState(f.Id, f.Name, f.Active)).ToArray());

    public string Describe(in SimEvent e)
        => _model.Describe(new SimEventRecord((Studio500.Sim.Contracts.SimEventKind)(byte)e.Kind, e.ScanCount, e.Now, e.Source, e.Code, e.Value));

    private sealed class FieldAdapter : ISimFieldInputs
    {
        public IFieldInputs? Inner;
        public int WordCount => Inner?.WordCount ?? 0;
        public ushort Get(int word) => Inner?.Get(word) ?? 0;
        public void SetBit(int word, int bit, bool on) => Inner?.SetBit(word, bit, on);
        public void SetWord(int word, ushort value, ushort mask) => Inner?.SetWord(word, value, mask);
    }

    private sealed class OutputsAdapter : ISimPhysicalOutputs
    {
        public IPhysicalOutputs? Inner;
        public int WordCount => Inner?.WordCount ?? 0;
        public ushort Get(int word) => Inner?.Get(word) ?? 0;
        public bool GetBit(int word, int bit) => Inner?.GetBit(word, bit) ?? false;
    }
}
