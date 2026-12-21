namespace Studio500Emulator.MachineSim;

/// <summary>
/// Field wiring image plus per-word I/O forces. Owned by EmulatorHost and shared with every
/// ScanEngine it creates, so it survives download (ReplaceProgram), online edits, mode changes
/// and /reset like real field wiring (spec section 2). Only /sim/reset and /sim/unload clear the field.
/// All members are called under EmulatorHost.Gate.
/// </summary>
public sealed class IoImage
{
    public IoLayout Layout { get; private set; }

    private ushort[] _field;
    private ushort[] _inForceMask;
    private ushort[] _inForceValue;
    private ushort[] _outForceMask;
    private ushort[] _outForceValue;
    private bool _i0ValueSet;

    // PCCC force tables from bench/captures/20261124-1630-force.pcapng
    // (decode docs/bench-capture-decode-20261124-force-clearmem.md, Force frame semantics).
    // Output = file 0 type 0xA1, 16 bytes = 4 word pairs (frames 1295/1296).
    // Input  = file 1 type 0xA2, 24 bytes = 6 word pairs (frames 316/317).
    // Each pair is A, B (little-endian words). Unforced = A 0x0000, B 0xFFFF.
    // Emulator 1.4.0: the pair counts follow the embedded word counts of the layout (1763-L16: 4 and 6 as captured;
    // 1766-L32BWA: 6 O pairs = tA1 24 bytes and 8 I pairs = tA2 32 bytes, bench 1400 upload 4 Dec 2026 9:28 AM ET).
    public const int OutputForceFile = 0, OutputForceType = 0xA1, OutputForcePairs = 4;
    public const int InputForceFile = 1, InputForceType = 0xA2, InputForcePairs = 6;
    private ushort[] _outForceA = new ushort[OutputForcePairs];
    private ushort[] _outForceB = null!;
    private ushort[] _inForceA = new ushort[InputForcePairs];
    private ushort[] _inForceB = null!;

    /// <summary>
    /// True while a sim is loaded. Then the input scan writes I[w] = (field &amp; ~mask) | (force &amp; mask).
    /// False (no sim): legacy behaviour, forces are merged over the current I: data, so
    /// existing tools and tests that write I: directly behave exactly as before.
    /// </summary>
    public bool FieldActive { get; set; }

    /// <summary>Sim writes that hit a Reserved word, a missing word, or a bit outside PointMask. Ignored, counted.</summary>
    public long RejectedWrites { get; private set; }

    public FieldInputs Field { get; }

    public IoImage(IoLayout? layout = null)
    {
        Layout = layout ?? IoLayout.Default1100;
        _field = new ushort[Layout.InputWordCount];
        _inForceMask = new ushort[Layout.InputWordCount];
        _inForceValue = new ushort[Layout.InputWordCount];
        _outForceMask = new ushort[Layout.OutputWordCount];
        _outForceValue = new ushort[Layout.OutputWordCount];
        ResizeForceTables();
        Field = new FieldInputs(this);
    }

    /// <summary>Force tables hold one A/B pair per embedded word of the layout (never fewer than the 1763 defaults for a 1763 layout).</summary>
    void ResizeForceTables()
    {
        int o = Layout.EmbeddedOutputWords > 0 ? Layout.EmbeddedOutputWords : OutputForcePairs;
        int i = Layout.EmbeddedInputWords > 0 ? Layout.EmbeddedInputWords : InputForcePairs;
        if (_outForceA.Length != o || _outForceB is null) { _outForceA = new ushort[o]; _outForceB = UnforcedB(o); }
        if (_inForceA.Length != i || _inForceB is null) { _inForceA = new ushort[i]; _inForceB = UnforcedB(i); }
    }

    static ushort[] UnforcedB(int n)
    {
        var b = new ushort[n];
        Array.Fill(b, (ushort)0xFFFF);
        return b;
    }

    /// <summary>Resize for a new catalog / ioConfig. Keeps forces and field values of words that still exist at the same index.</summary>
    public void Reconfigure(IoLayout layout)
    {
        Layout = layout;
        ResizeForceTables();
        Array.Resize(ref _field, layout.InputWordCount);
        Array.Resize(ref _inForceMask, layout.InputWordCount);
        Array.Resize(ref _inForceValue, layout.InputWordCount);
        Array.Resize(ref _outForceMask, layout.OutputWordCount);
        Array.Resize(ref _outForceValue, layout.OutputWordCount);
        for (int w = 0; w < layout.InputWordCount; w++)
            if (layout.Inputs[w].Kind != IoWordKind.Discrete) { _inForceMask[w] = 0; _inForceValue[w] = 0; }
        for (int w = 0; w < layout.OutputWordCount; w++)
            if (layout.Outputs[w].Kind != IoWordKind.Discrete) { _outForceMask[w] = 0; _outForceValue[w] = 0; }
    }

    public void ClearField() => Array.Clear(_field);
    public ushort GetField(int word) => (uint)word < (uint)_field.Length ? _field[word] : (ushort)0;

    // ---- input forces ----

    public ushort InputForceMask(int word) => (uint)word < (uint)_inForceMask.Length ? _inForceMask[word] : (ushort)0;
    public ushort InputForceValue(int word) => (uint)word < (uint)_inForceValue.Length ? _inForceValue[word] : (ushort)0;
    public bool AnyInputForce { get { foreach (var m in _inForceMask) if (m != 0) return true; return false; } }

    /// <summary>Set the force mask and value of one input word. Discrete words only (1763-RM001D lines 1233-1236).</summary>
    public void SetInputForce(int word, ushort value, ushort mask)
    {
        RequireForceable(Layout.Inputs, word, "I");
        _inForceMask[word] = mask;
        _inForceValue[word] = value;
        if (word == 0) _i0ValueSet = true;
    }

    /// <summary>Clear the force bits in mask on one input word (per-word /force/input/clear).</summary>
    public void ClearInputForce(int word, ushort mask = 0xFFFF)
    {
        if ((uint)word >= (uint)_inForceMask.Length) throw new InvalidDataException($"I: word {word} does not exist ({_inForceMask.Length} words).");
        _inForceMask[word] &= (ushort)~mask;
        _inForceValue[word] &= (ushort)~mask;
        if (word == 0 && _inForceMask[0] == 0) _i0ValueSet = false;
    }

    public void ClearInputForces()
    {
        Array.Clear(_inForceMask);
        Array.Clear(_inForceValue);
        _i0ValueSet = false;
    }

    /// <summary>Legacy ScanEngine.ForcedI0: null until a word-0 force value has been set.</summary>
    public ushort? LegacyForcedI0
    {
        get => _i0ValueSet ? InputForceValue(0) : null;
        set
        {
            if (_inForceValue.Length == 0) return;
            _inForceValue[0] = value ?? 0;
            _i0ValueSet = value is not null;
        }
    }

    public ushort LegacyForcedIMask
    {
        get => InputForceMask(0);
        set { if (_inForceMask.Length > 0) _inForceMask[0] = value; }
    }

    // ---- output forces (apply to the terminals, not to O:) 1763-RM001D lines 1247-1253 ----

    public ushort OutputForceMask(int word) => (uint)word < (uint)_outForceMask.Length ? _outForceMask[word] : (ushort)0;
    public ushort OutputForceValue(int word) => (uint)word < (uint)_outForceValue.Length ? _outForceValue[word] : (ushort)0;
    public bool AnyOutputForce { get { foreach (var m in _outForceMask) if (m != 0) return true; return false; } }

    public void SetOutputForce(int word, ushort value, ushort mask)
    {
        RequireForceable(Layout.Outputs, word, "O");
        _outForceMask[word] = mask;
        _outForceValue[word] = value;
    }

    public void ClearOutputForce(int word, ushort mask = 0xFFFF)
    {
        if ((uint)word >= (uint)_outForceMask.Length) throw new InvalidDataException($"O: word {word} does not exist ({_outForceMask.Length} words).");
        _outForceMask[word] &= (ushort)~mask;
        _outForceValue[word] &= (ushort)~mask;
    }

    public void ClearOutputForces()
    {
        Array.Clear(_outForceMask);
        Array.Clear(_outForceValue);
    }

    // ---- PCCC force tables (0F A2 / 0F AB / 0F 63 0F), capture 20261124-1630-force ----

    public static bool IsForceFile(int file, int type)
        => (file == InputForceFile && type == InputForceType)
        || (file == OutputForceFile && type == OutputForceType);

    bool TryGetForceTable(int file, int type, out ushort[] a, out ushort[] b)
    {
        if (file == InputForceFile && type == InputForceType) { a = _inForceA; b = _inForceB; return true; }
        if (file == OutputForceFile && type == OutputForceType) { a = _outForceA; b = _outForceB; return true; }
        a = b = null!;
        return false;
    }

    /// <summary>
    /// Read the force table as RSLogix did (frames 316/317 and 1295/1296).
    /// Element is the pair index (MEDIUM: only element 0 was written in the capture);
    /// sub is the word within the pair (0 = A, 1 = B). Offset = element*4 + sub*2.
    /// </summary>
    public bool TryReadForceTable(int file, int type, int element, int sub, Span<byte> dest)
    {
        if (!TryGetForceTable(file, type, out var a, out var b)) return false;
        PullForcePairsFromScan(file, type);
        int off = element * 4 + sub * 2;
        int len = a.Length * 4;
        if (off < 0 || dest.Length < 0 || off + dest.Length > len) return false;
        for (int i = 0; i < dest.Length; i++)
        {
            int pos = off + i;
            int pair = pos / 4;
            int within = pos % 4;
            ushort w = within < 2 ? a[pair] : b[pair];
            dest[i] = (byte)((w >> (8 * (within & 1))) & 0xFF);
        }
        return true;
    }

    /// <summary>
    /// Masked write of one pair (frames 813, 1502): new = (old &amp; ~mask) | (data &amp; mask)
    /// on A and on B (decode). Then the pair is synced to the IoImage force mask/value
    /// used in the scan, for discrete slot-0 words only.
    /// </summary>
    public bool TryMaskedWriteForcePair(int file, int type, int element, int sub, ushort mask, ushort dataA, ushort dataB)
    {
        if (sub != 0) return false;
        if (!TryGetForceTable(file, type, out var a, out var b)) return false;
        if ((uint)element >= (uint)a.Length) return false;
        PullForcePairsFromScan(file, type);
        a[element] = (ushort)((a[element] & ~mask) | (dataA & mask));
        b[element] = (ushort)((b[element] & ~mask) | (dataB & mask));
        SyncForcePairToScan(file, type, element);
        return true;
    }

    /// <summary>
    /// 0F 63 0F Remove All Forces (frame 9172). Resets every pair to A 0x0000, B 0xFFFF
    /// (MEDIUM: no force-table read follows in the capture) and clears the IoImage scan forces
    /// so S:1/6 in the diag reply goes back to 0 (frame 9181, 1763-RM001D p. 469).
    /// </summary>
    public void RemoveAllForces()
    {
        Array.Clear(_inForceA);
        Array.Fill(_inForceB, (ushort)0xFFFF);
        Array.Clear(_outForceA);
        Array.Fill(_outForceB, (ushort)0xFFFF);
        ClearInputForces();
        ClearOutputForces();
    }

    /// <summary>
    /// Emulator 1.2.1: the PCCC force table is a view of the scan forces for discrete slot-0 words,
    /// so a force set through the admin API, Machine Sim or the Operator Station reads back over 0F A2 the same as one
    /// set over 0F AB. Pair = A (force-ON bits) = value &amp; mask, B = 0 where a bit is forced OFF (the suite decode; the
    /// OFF half is UNCONFIRMED, never captured). Other pairs keep the stored table bytes.
    /// </summary>
    void PullForcePairsFromScan(int file, int type)
    {
        if (!TryGetForceTable(file, type, out var a, out var b)) return;
        bool input = type == InputForceType;
        var words = input ? Layout.Inputs : Layout.Outputs;
        var map = input ? Layout.InputMap : Layout.OutputMap;
        for (int e = 0; e < a.Length; e++)
        {
            if ((uint)e >= (uint)words.Length || words[e].Kind != IoWordKind.Discrete || map[e].Slot != 0) continue;
            ushort m = input ? InputForceMask(e) : OutputForceMask(e);
            ushort v = input ? InputForceValue(e) : OutputForceValue(e);
            a[e] = (ushort)(v & m);
            b[e] = (ushort)~(m & ~v);
        }
    }

    void SyncForcePairToScan(int file, int type, int element)
    {
        if (!TryGetForceTable(file, type, out var a, out var b)) return;
        // mask/value are equivalent to the suite's effective bit (real | A) & B when no bit has
        // A=1 and B=0. Force OFF (that case) was not captured, so it is UNCONFIRMED.
        ushort A = a[element], B = b[element];
        ushort mask = (ushort)(A | ~B);
        ushort value = A;
        if (type == InputForceType)
        {
            if ((uint)element < (uint)Layout.Inputs.Length
                && Layout.Inputs[element].Kind == IoWordKind.Discrete
                && Layout.InputMap[element].Slot == 0)
                SetInputForce(element, value, mask);
            return; // reserved/analog/other slot: table updated, scan application UNKNOWN
        }
        if ((uint)element < (uint)Layout.Outputs.Length
            && Layout.Outputs[element].Kind == IoWordKind.Discrete
            && Layout.OutputMap[element].Slot == 0)
            SetOutputForce(element, value, mask);
    }

    private static void RequireForceable(IoWord[] words, int word, string letter)
    {
        if ((uint)word >= (uint)words.Length)
            throw new InvalidDataException($"{letter}: word {word} does not exist on this controller and I/O config ({words.Length} words).");
        if (words[word].Kind != IoWordKind.Discrete)
            throw new InvalidDataException($"{words[word].Label} is {words[word].Kind.ToString().ToLowerInvariant()}; only discrete I/O can be forced (1763-RM001D lines 1233-1236, 1249-1251).");
    }

    // ---- input scan ----

    /// <summary>
    /// Input scan, every I: word that the layout knows and data file I1 holds:
    /// sim loaded: I[w] = (field[w] &amp; ~forceMask[w]) | (forceValue[w] &amp; forceMask[w]) (spec section 2);
    /// no sim: I[w] = (I[w] &amp; ~forceMask[w]) | (forceValue[w] &amp; forceMask[w]) (legacy, unchanged).
    /// Reserved words are left alone. A force mask on word 0 needs a force value (legacy ForcedI0 rule).
    /// No allocation.
    /// </summary>
    public void ApplyInputScan(DataTableImage data)
    {
        var layout = Layout.Inputs;
        var map = Layout.InputMap;
        int words = _field.Length;
        for (int w = 0; w < words; w++)
        {
            if (layout[w].Kind == IoWordKind.Reserved) continue;
            ushort mask = _inForceMask[w];
            if (w == 0 && !_i0ValueSet) mask = 0;
            if (!FieldActive && mask == 0) continue;
            // Slot 0 = I1 element 0 sub word; slot n = element n sub word (each slot its own data area, see IoLayout).
            var (slot, sw) = map[w];
            if (!data.TryGetWord(1, BenchFiles.TypeI, slot, sw, out ushort current)) continue; // word not in the data table
            ushort basis = FieldActive ? _field[w] : current;
            ushort merged = (ushort)((basis & ~mask) | (_inForceValue[w] & mask));
            data.TrySetIoWord(1, BenchFiles.TypeI, slot, sw, merged);
        }
    }

    /// <summary>The only writable surface for the sim. Writes outside the layout are ignored and counted (no throw, no allocation).</summary>
    public sealed class FieldInputs : IFieldInputs
    {
        private readonly IoImage _io;
        internal FieldInputs(IoImage io) => _io = io;

        public int WordCount => _io._field.Length;
        public ushort Get(int word) => _io.GetField(word);

        public void SetBit(int word, int bit, bool on)
        {
            if ((uint)word >= (uint)_io._field.Length || (uint)bit > 15) { _io.RejectedWrites++; return; }
            var info = _io.Layout.Inputs[word];
            ushort b = (ushort)(1 << bit);
            if (info.Kind != IoWordKind.Discrete || (info.PointMask & b) == 0) { _io.RejectedWrites++; return; }
            if (on) _io._field[word] |= b;
            else _io._field[word] &= (ushort)~b;
        }

        public void SetWord(int word, ushort value, ushort mask)
        {
            if ((uint)word >= (uint)_io._field.Length) { _io.RejectedWrites++; return; }
            var info = _io.Layout.Inputs[word];
            if (info.Kind == IoWordKind.Reserved) { _io.RejectedWrites++; return; }
            if (info.Kind == IoWordKind.Discrete && (mask & ~info.PointMask) != 0)
            {
                _io.RejectedWrites++;
                mask &= info.PointMask;
            }
            _io._field[word] = (ushort)((_io._field[word] & ~mask) | (value & mask));
        }
    }
}
