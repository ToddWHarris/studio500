namespace Studio500Emulator;

/// <summary>In-memory data tables for the BENCH_R0 file set. All access is by byte offset.</summary>
public sealed class DataTableImage
{
    private readonly Dictionary<(int File, int Type), byte[]> _files = new();
    /// <summary>TON opcode time-base flags (CTL bits 8/9) for timers used in the program. Null/missing means keep existing 8/9 (ignore comms writes).</summary>
    private readonly Dictionary<(int File, int Element), ushort> _timerOpcodeCtl = new();

    /// <summary>
    /// Expansion I/O slot data (slots 1..4). the owner's RSLogix export of a 1763 with four 1762 modules
    /// (captures/expansion-slots-20261124/SLOTS.SLC lines 5-11 and the DATA I:n / O:n sections) shows each
    /// slot as its own data area, I:slot.word and O:slot.word, and a slot with no words in a direction has
    /// none there. Ladder operands and PCCC both reach a slot as element = slot, sub = word (SlcFormat:
    /// "I:1/3" parses to file 1, element 1, word 0). Active only when expansion is configured, so with no
    /// expansion every address resolves exactly as before.
    /// UNVERIFIED on hardware: no bench capture of a PCCC read of an expansion slot exists yet.
    /// </summary>
    private readonly Dictionary<(int Type, int Slot), byte[]> _ioSlots = new();
    private bool _ioSlotsActive;

    // B11:0/1 SIM_PERMIT emulator default removed (the owner, Machine Sim design Rev 1 decision 4,
    // 11/24/2026). The emulator no longer sets it at start, on /reset, or after the first scan.


    public DataTableImage()
    {
        void Add(int file, int type, int size) => _files[(file, type)] = new byte[size];
        Add(0, BenchFiles.TypeO, BenchFiles.O0Bytes);
        Add(1, BenchFiles.TypeI, BenchFiles.I1Bytes);
        Add(2, BenchFiles.TypeS, BenchFiles.S2Bytes);
        Add(3, BenchFiles.TypeB, BenchFiles.B3Bytes);
        Add(4, BenchFiles.TypeT, BenchFiles.T4Bytes);
        Add(5, BenchFiles.TypeC, BenchFiles.C5Bytes);
        Add(6, BenchFiles.TypeR, BenchFiles.R6Bytes);
        Add(7, BenchFiles.TypeN, BenchFiles.N7Bytes);
        Add(8, BenchFiles.TypeF, BenchFiles.F8Bytes);
        Add(10, BenchFiles.TypeB, BenchFiles.B10Bytes);
        Add(11, BenchFiles.TypeB, BenchFiles.B11Bytes);
        Add(12, BenchFiles.TypeB, BenchFiles.B12Bytes);

        // S2:1 = Remote Run (observed). S:1/15 is applied by the engine on first scan.
        SetWord(2, BenchFiles.TypeS, 1, 0, BenchFiles.RemoteRunS21);
    }

    /// <summary>Apply BENCH_R0 data-table presets from the .SLC (T4, C5, N7, B files start at 0).</summary>
    public void ApplyBenchR0Presets()
    {
        SetTimer(4, 0, ctl: 0, pre: 100, acc: 0);
        SetTimer(4, 1, ctl: 0, pre: 400, acc: 0);
        SetCounter(5, 0, ctl: 0, pre: 10, acc: 0);
        SetWord(7, BenchFiles.TypeN, 0, 0, 0);
        SetWord(3, BenchFiles.TypeB, 0, 0, 0);
        SetWord(3, BenchFiles.TypeB, 1, 0, 0);
        SetWord(10, BenchFiles.TypeB, 0, 0, 0);
        SetWord(11, BenchFiles.TypeB, 0, 0, 0);
        SetWord(12, BenchFiles.TypeB, 0, 0, 0);
    }

    /// <summary>
    /// The bench zeroes S2:0 flags (byte 0) and the S2:4 free-running clock
    /// (bytes 8 and 9) right after a download. Byte 1 of S2:0 is left alone.
    /// See captures/bench-download-pre-20261123.md. Called from the
    /// --allow-download 0x52 commit path.
    /// </summary>
    public void ZeroS2RuntimeAfterDownload()
    {
        EnsureSize(2, BenchFiles.TypeS, Math.Max(10, FileLength(2, BenchFiles.TypeS)));
        ushort s20 = GetWord(2, BenchFiles.TypeS, 0, 0);
        SetWord(2, BenchFiles.TypeS, 0, 0, (ushort)(s20 & 0xFF00));
        SetWord(2, BenchFiles.TypeS, 4, 0, 0);
    }

    public bool TryGetFile(int file, int type, out byte[] data)
        => _files.TryGetValue((file, type), out data!);

    /// <summary>Grow (or create) a data file so it is at least sizeBytes long. Existing words are kept.</summary>
    public void EnsureSize(int file, int type, int sizeBytes)
    {
        if (sizeBytes < 0) throw new ArgumentOutOfRangeException(nameof(sizeBytes));
        if (!_files.TryGetValue((file, type), out var data))
        {
            _files[(file, type)] = new byte[sizeBytes];
            return;
        }
        if (data.Length >= sizeBytes) return;
        var grown = new byte[sizeBytes];
        Buffer.BlockCopy(data, 0, grown, 0, data.Length);
        _files[(file, type)] = grown;
    }

    /// <summary>Set a data file to exactly sizeBytes (grow with zeros or truncate); download commit after a captured resize.</summary>
    public void SetSize(int file, int type, int sizeBytes)
    {
        if (sizeBytes < 0) throw new ArgumentOutOfRangeException(nameof(sizeBytes));
        if (!_files.TryGetValue((file, type), out var data)) { _files[(file, type)] = new byte[sizeBytes]; return; }
        if (data.Length == sizeBytes) return;
        var b = new byte[sizeBytes];
        Buffer.BlockCopy(data, 0, b, 0, Math.Min(data.Length, sizeBytes));
        _files[(file, type)] = b;
    }

    /// <summary>Remove a data file (download whose SYS 0 no longer lists it; captures 20261123-rslogix-download-lad4-n9-restore-r4).</summary>
    public bool RemoveFile(int file, int type)
    {
        bool removed = _files.Remove((file, type));
        if (removed && type == BenchFiles.TypeT)
            foreach (var k in _timerOpcodeCtl.Keys.Where(k => k.File == file).ToList()) _timerOpcodeCtl.Remove(k);
        return removed;
    }

    public int FileLength(int file, int type)
        => _files.TryGetValue((file, type), out var data) ? data.Length : 0;

    public int ElementCount(int file, int type)
    {
        int eb = BenchFiles.ElementBytes(type);
        return eb <= 0 ? 0 : FileLength(file, type) / eb;
    }

    public IReadOnlyList<(int File, int Type, int Length)> FileSizes()
        => _files.Select(kv => (kv.Key.Item1, kv.Key.Item2, kv.Value.Length)).ToArray();

    /// <summary>
    /// Record the CTL bits 8/9 that must follow a TON opcode time base
    /// (0.001 s = bit 8, 1.0 s = bit 9, 0.01 s = neither). PCCC writes that
    /// touch those bits are accepted (STS 0) but ignored; the bits are
    /// re-asserted to this value. Bench: captures/bench-timebase-ctl-test-20261123.md.
    /// </summary>
    public void SetTimerOpcodeCtl(int file, int element, ushort bits89)
    {
        _timerOpcodeCtl[(file, element)] = (ushort)(bits89 & StatusBits.TimerCtlInternalMask);
        if (FileLength(file, BenchFiles.TypeT) >= (element + 1) * 6)
            ReassertTimerCtl(file, element, savedInternal: null);
    }

    public void CopyTimerOpcodeCtlFrom(DataTableImage src)
    {
        _timerOpcodeCtl.Clear();
        foreach (var kv in src._timerOpcodeCtl)
            _timerOpcodeCtl[kv.Key] = kv.Value;
    }

    public ushort TimerInternalCtl(int file, int element, ushort current)
        => _timerOpcodeCtl.TryGetValue((file, element), out var bits)
            ? bits
            : (ushort)(current & StatusBits.TimerCtlInternalMask);

    public ushort ApplyTimerInternalCtl(int file, int element, ushort ctl)
        => (ushort)((ctl & ~StatusBits.TimerCtlInternalMask) | TimerInternalCtl(file, element, ctl));

    void ReassertTimerCtl(int file, int element, ushort? savedInternal)
    {
        if (!TryGetFile(file, BenchFiles.TypeT, out var data)) return;
        if (!TryOffset(BenchFiles.TypeT, element, 0, data.Length, 2, out int off)) return;
        ushort ctl = (ushort)(data[off] | (data[off + 1] << 8));
        ushort bits = savedInternal.HasValue && !_timerOpcodeCtl.ContainsKey((file, element))
            ? (ushort)(savedInternal.Value & StatusBits.TimerCtlInternalMask)
            : TimerInternalCtl(file, element, ctl);
        ctl = (ushort)((ctl & ~StatusBits.TimerCtlInternalMask) | bits);
        data[off] = (byte)(ctl & 0xFF);
        data[off + 1] = (byte)(ctl >> 8);
    }

    ushort? GetTouchedCtl(int file, int element, int sub, int byteSize)
    {
        int start = element * 6 + sub * 2;
        int ctlElem = start / 6;
        if (TryOffset(BenchFiles.TypeT, ctlElem, 0, FileLength(file, BenchFiles.TypeT), 2, out _))
            return GetWord(file, BenchFiles.TypeT, ctlElem, 0);
        return null;
    }

    void ReassertTouchedTimerCtl(int file, int type, int element, int sub, int byteSize, ushort? savedInternal)
    {
        if (type != BenchFiles.TypeT) return;
        int start = element * 6 + sub * 2;
        int end = start + byteSize;
        int first = start / 6;
        int last = (end - 1) / 6;
        for (int e = first; e <= last; e++)
        {
            int ctlOff = e * 6;
            if (ctlOff >= start && ctlOff + 2 <= end || (start < ctlOff + 2 && end > ctlOff))
                ReassertTimerCtl(file, e, savedInternal);
        }
    }


    /// <summary>
    /// Byte offset for a 3-field logical address. Word files use 2-byte elements;
    /// T/C/R use 6-byte elements; F uses 4-byte elements. Sub-element is a word index
    /// added at 2 bytes (matches the suite's I:0.4 -&gt; sub 4 measurement).
    /// </summary>
    public static bool TryOffset(int type, int element, int sub, int fileLen, int byteSize, out int offset)
    {
        offset = 0;
        int elemBytes = BenchFiles.ElementBytes(type);
        if (element < 0 || sub < 0 || byteSize < 0) return false;
        long off = (long)element * elemBytes + (long)sub * 2;
        if (off < 0 || off + byteSize > fileLen) return false;
        offset = (int)off;
        return true;
    }

    /// <summary>Configure expansion slot storage: (slot, input words, output words). Empty list = no expansion (legacy addressing).</summary>
    public void ConfigureIoSlots(IEnumerable<(int Slot, int InputWords, int OutputWords)> slots)
    {
        _ioSlots.Clear();
        foreach (var (slot, inW, outW) in slots)
        {
            if (slot < 1) continue;
            if (inW > 0) _ioSlots[(BenchFiles.TypeI, slot)] = new byte[inW * 2];
            if (outW > 0) _ioSlots[(BenchFiles.TypeO, slot)] = new byte[outW * 2];
        }
        _ioSlotsActive = _ioSlots.Count > 0;
    }

    /// <summary>
    /// Replace the data tables with the cleared 1763-L16 layout (capture):
    /// O0 I1 S2 B3 T4 C5 R6 N7 only, sizes in <see cref="BenchFiles"/> (Cleared* and O0/I1).
    /// S2:1 is set to Remote Program 0x0021 (1763-RM001D p. 468 mode 1 plus the always-set
    /// Forces Enabled bit S:1/5, same high bits as the bench 0x0021 / 0x0026 reads). Other S2
    /// words are left 0 here; EmulatorHost.ClearProcessorMemory then restores S:3 and S:57-S:62
    /// from the prior S2 and sets S:63 / S:64 from the cleared 0x24 word 1 and SYS 0 0x14-0x15
    /// (5:08 PM ET 24 Nov 2026 cleared-R4 upload).
    /// Expansion slot storage is dropped (empty ConfigureIoSlots).
    /// </summary>
    public void ApplyCleared1100()
    {
        foreach (var (file, type, _) in FileSizes().ToArray())
            RemoveFile(file, type);
        void Add(int file, int type, int size) => _files[(file, type)] = new byte[size];
        Add(0, BenchFiles.TypeO, BenchFiles.O0Bytes);
        Add(1, BenchFiles.TypeI, BenchFiles.I1Bytes);
        Add(2, BenchFiles.TypeS, BenchFiles.ClearedS2Bytes);
        Add(3, BenchFiles.TypeB, BenchFiles.ClearedB3Bytes);
        Add(4, BenchFiles.TypeT, BenchFiles.ClearedT4Bytes);
        Add(5, BenchFiles.TypeC, BenchFiles.ClearedC5Bytes);
        Add(6, BenchFiles.TypeR, BenchFiles.ClearedR6Bytes);
        Add(7, BenchFiles.TypeN, BenchFiles.ClearedN7Bytes);
        SetWord(2, BenchFiles.TypeS, 1, 0, 0x0021);
        ConfigureIoSlots(Array.Empty<(int, int, int)>());
    }

    /// <summary>Replace every data file, timer opcode map, and expansion slot image with a copy of another table.
    /// Used when a new program is loaded through the loopback admin API (not the 1763 PCCC download path).</summary>
    public void ReplaceAllFrom(DataTableImage other)
    {
        ArgumentNullException.ThrowIfNull(other);
        _files.Clear();
        foreach (var kv in other._files)
            _files[kv.Key] = (byte[])kv.Value.Clone();
        _timerOpcodeCtl.Clear();
        foreach (var kv in other._timerOpcodeCtl)
            _timerOpcodeCtl[kv.Key] = kv.Value;
        _ioSlots.Clear();
        foreach (var kv in other._ioSlots)
            _ioSlots[kv.Key] = (byte[])kv.Value.Clone();
        _ioSlotsActive = other._ioSlotsActive;
    }

    /// <summary>Zero the expansion slot words (emulator /reset, like the I1/O0 files).</summary>
    public void ClearIoSlots()
    {
        foreach (var b in _ioSlots.Values) Array.Clear(b);
    }

    /// <summary>Words in one expansion slot's I or O data, 0 when the slot has none in that direction.</summary>
    public int IoSlotWords(int type, int slot) => _ioSlots.TryGetValue((type, slot), out var b) ? b.Length / 2 : 0;

    private static bool IsIoFile(int file, int type) => (type == BenchFiles.TypeI && file == 1) || (type == BenchFiles.TypeO && file == 0);

    /// <summary>Resolve an address to a backing array and byte offset. Expansion slots first (when configured), then the data files.</summary>
    private bool Locate(int file, int type, int element, int sub, int byteSize, out byte[] data, out int off)
    {
        off = 0;
        if (_ioSlotsActive && element >= 1 && IsIoFile(file, type))
        {
            if (!_ioSlots.TryGetValue((type, element), out data!)) return false;
            if (sub < 0 || byteSize < 0) return false;
            long o = (long)sub * 2;
            if (o + byteSize > data.Length) return false;
            off = (int)o;
            return true;
        }
        if (!_files.TryGetValue((file, type), out data!)) return false;
        return TryOffset(type, element, sub, data.Length, byteSize, out off);
    }

    /// <summary>
    /// PCCC-only view of Input file 1 (0x83) and Output file 0 (0x82) as one flat word list in slot order:
    /// Slot 0 (the I1 / O0 file, SCAN_IN / SCAN_OUT words), then each expansion slot's words for that direction.
    /// Example (1766-L32BWA, Slot 1 1762-IQ16, Slot 2 1762-OW16, Slot 3 1762-IQ16): inputs flat 0..7 = I:0.0..I:0.7,
    /// flat 8 = I:1.0, flat 9 = I:3.0; outputs flat 0..5 = O:0.0..O:0.5, flat 6 = O:2.0.
    /// EBPro's Allen-Bradley SLC and Micro driver addresses I1 / O0 by this flat word (I1-800 = elem 8, sub 0).
    /// Studio 500 Logic and libplctag use element = slot, sub = word, and the ladder / admin / sim code reaches
    /// slots through Locate, so those paths are unchanged. In the PCCC path a non-zero element that names a
    /// configured expansion slot in that direction keeps the slot meaning; any other non-zero element is read as
    /// a flat word, and only when that flat word lies in an expansion slot, so a Slot 0 word is never reached
    /// through a non-zero element. Element 0 keeps its meaning; a read or write that starts in Slot 0 and runs
    /// past the end of Slot 0 continues into the expansion slots. With no expansion configured nothing changes.
    /// </summary>
    private List<(byte[] Data, int Off)>? FlatIoWords(int type)
    {
        int file = type == BenchFiles.TypeI ? 1 : 0;
        if (!_files.TryGetValue((file, type), out var emb)) return null;
        var list = new List<(byte[], int)>();
        for (int w = 0; w * 2 + 1 < emb.Length; w++) list.Add((emb, w * 2));
        foreach (var kv in _ioSlots.Where(k => k.Key.Type == type).OrderBy(k => k.Key.Slot))
            for (int w = 0; w * 2 + 1 < kv.Value.Length; w++) list.Add((kv.Value, w * 2));
        return list;
    }

    /// <summary>True when the PCCC address must use the flat I/O word list instead of Locate. Sets the flat start word.</summary>
    private bool UseFlatIo(int file, int type, int element, int sub, int byteSize, out int startWord)
    {
        startWord = 0;
        if (!_ioSlotsActive || !IsIoFile(file, type) || element < 0 || sub < 0 || byteSize <= 0) return false;
        long start = (long)element + sub;
        if (start > int.MaxValue) return false;
        startWord = (int)start;
        if (!_files.TryGetValue((file, type), out var emb)) return false;
        int embWords = emb.Length / 2;
        if (element == 0)
            return (long)sub * 2 + byteSize > emb.Length; // spans past Slot 0
        if (_ioSlots.ContainsKey((type, element))) return false; // element = slot (Studio 500 form)
        return startWord >= embWords; // flat word in an expansion slot
    }

    private bool TryFlatIoSpan(int file, int type, int element, int sub, int byteSize, out List<(byte[] Data, int Off)> words, out int startWord)
    {
        words = new();
        if (!UseFlatIo(file, type, element, sub, byteSize, out startWord)) return false;
        if ((byteSize & 1) != 0) return false;
        var all = FlatIoWords(type);
        if (all is null) return false;
        int n = byteSize / 2;
        if (startWord + n > all.Count) return false;
        words = all.GetRange(startWord, n);
        return true;
    }

    /// <summary>PCCC typed read (0F A2): Locate first, then the flat I/O word list.</summary>
    public bool TryReadPccc(int file, int type, int element, int sub, int byteSize, Span<byte> dest)
    {
        if (TryRead(file, type, element, sub, byteSize, dest)) return true;
        if (dest.Length < byteSize || !TryFlatIoSpan(file, type, element, sub, byteSize, out var words, out _)) return false;
        for (int i = 0; i < words.Count; i++)
        {
            dest[i * 2] = words[i].Data[words[i].Off];
            dest[i * 2 + 1] = words[i].Data[words[i].Off + 1];
        }
        return true;
    }

    /// <summary>PCCC typed write (0F AA): Locate first, then the flat I/O word list.</summary>
    public bool TryWritePccc(int file, int type, int element, int sub, ReadOnlySpan<byte> src)
    {
        if (TryWrite(file, type, element, sub, src)) return true;
        if (!TryFlatIoSpan(file, type, element, sub, src.Length, out var words, out _)) return false;
        for (int i = 0; i < words.Count; i++)
        {
            words[i].Data[words[i].Off] = src[i * 2];
            words[i].Data[words[i].Off + 1] = src[i * 2 + 1];
        }
        return true;
    }

    /// <summary>PCCC masked write (0F AB): Locate first, then the flat I/O word list.</summary>
    public bool TryMaskedWritePccc(int file, int type, int element, int sub, ReadOnlySpan<byte> mask, ReadOnlySpan<byte> value)
    {
        if (TryMaskedWrite(file, type, element, sub, mask, value)) return true;
        if (mask.Length != value.Length || !TryFlatIoSpan(file, type, element, sub, mask.Length, out var words, out _)) return false;
        for (int i = 0; i < words.Count; i++)
            for (int b = 0; b < 2; b++)
            {
                int k = i * 2 + b;
                ref byte d = ref words[i].Data[words[i].Off + b];
                d = (byte)((d & (byte)~mask[k]) | (value[k] & mask[k]));
            }
        return true;
    }

    public bool TryGetWord(int file, int type, int element, int sub, out ushort value)
    {
        value = 0;
        if (!Locate(file, type, element, sub, 2, out var data, out int off)) return false;
        value = (ushort)(data[off] | (data[off + 1] << 8));
        return true;
    }

    /// <summary>Non-throwing word write for I/O words (no timer CTL handling; use SetWord for T files).</summary>
    public bool TrySetIoWord(int file, int type, int element, int sub, ushort value)
    {
        if (!IsIoFile(file, type) || !Locate(file, type, element, sub, 2, out var data, out int off)) return false;
        data[off] = (byte)(value & 0xFF);
        data[off + 1] = (byte)(value >> 8);
        return true;
    }

    public ushort GetWord(int file, int type, int element, int sub = 0)
    {
        if (!_files.ContainsKey((file, type)) && !(_ioSlotsActive && element >= 1 && IsIoFile(file, type))) throw new InvalidOperationException($"no file {file} type 0x{type:X2}");
        if (!Locate(file, type, element, sub, 2, out var data, out int off))
            throw new InvalidOperationException($"address out of range file={file} elem={element} sub={sub}");
        return (ushort)(data[off] | (data[off + 1] << 8));
    }

    public short GetInt(int file, int type, int element, int sub = 0)
        => unchecked((short)GetWord(file, type, element, sub));

    public void SetWord(int file, int type, int element, int sub, ushort value)
    {
        if (!_files.ContainsKey((file, type)) && !(_ioSlotsActive && element >= 1 && IsIoFile(file, type))) throw new InvalidOperationException($"no file {file} type 0x{type:X2}");
        if (!Locate(file, type, element, sub, 2, out var data, out int off))
            throw new InvalidOperationException($"address out of range file={file} elem={element} sub={sub}");
        ushort? saved = null;
        if (type == BenchFiles.TypeT && sub == 0)
            saved = (ushort)(data[off] | (data[off + 1] << 8));
        data[off] = (byte)(value & 0xFF);
        data[off + 1] = (byte)(value >> 8);
        ReassertTouchedTimerCtl(file, type, element, sub, 2, saved);
    }

    public bool GetBit(int file, int type, int element, int bit)
    {
        int wordElem = element;
        int sub = 0;
        // B3:0/15 is bit 15 of element 0; B3:1/0 is bit 0 of element 1 (word 1).
        ushort w = GetWord(file, type, wordElem, sub);
        return (w & (1 << bit)) != 0;
    }

    public void SetBit(int file, int type, int element, int bit, bool value)
    {
        ushort w = GetWord(file, type, element, 0);
        if (value) w = (ushort)(w | (1 << bit));
        else w = (ushort)(w & ~(1 << bit));
        SetWord(file, type, element, 0, w);
    }

    public void SetTimer(int file, int element, ushort ctl, short pre, short acc)
    {
        SetWord(file, BenchFiles.TypeT, element, 0, ctl);
        SetWord(file, BenchFiles.TypeT, element, 1, unchecked((ushort)pre));
        SetWord(file, BenchFiles.TypeT, element, 2, unchecked((ushort)acc));
    }

    public void SetCounter(int file, int element, ushort ctl, short pre, short acc)
    {
        SetWord(file, BenchFiles.TypeC, element, 0, ctl);
        SetWord(file, BenchFiles.TypeC, element, 1, unchecked((ushort)pre));
        SetWord(file, BenchFiles.TypeC, element, 2, unchecked((ushort)acc));
    }

    public (ushort Ctl, short Pre, short Acc) GetTimer(int file, int element)
        => (GetWord(file, BenchFiles.TypeT, element, 0),
            GetInt(file, BenchFiles.TypeT, element, 1),
            GetInt(file, BenchFiles.TypeT, element, 2));

    public (ushort Ctl, short Pre, short Acc) GetCounter(int file, int element)
        => (GetWord(file, BenchFiles.TypeC, element, 0),
            GetInt(file, BenchFiles.TypeC, element, 1),
            GetInt(file, BenchFiles.TypeC, element, 2));

    public bool TryRead(int file, int type, int element, int sub, int byteSize, Span<byte> dest)
    {
        if (!Locate(file, type, element, sub, byteSize, out var data, out int off)) return false;
        if (dest.Length < byteSize) return false;
        data.AsSpan(off, byteSize).CopyTo(dest);
        return true;
    }

    public bool TryWrite(int file, int type, int element, int sub, ReadOnlySpan<byte> src)
    {
        if (!Locate(file, type, element, sub, src.Length, out var data, out int off)) return false;
        ushort? saved = type == BenchFiles.TypeT ? GetTouchedCtl(file, element, sub, src.Length) : null;
        src.CopyTo(data.AsSpan(off, src.Length));
        ReassertTouchedTimerCtl(file, type, element, sub, src.Length, saved);
        return true;
    }

    /// <summary>
    /// Masked write as sent by libplctag 2.7.2 slc_tag_write_bit_start (pccc.c):
    /// new = (old AND NOT mask) OR (value AND mask). Official name is
    /// "Protected Typed Logical Write with Mask" (1747-RM001G App. H, 0F/AB).
    /// Packet layout is not in 1770-6.5.16 or 1756-PM020J; this is the libplctag
    /// 2.7.2 layout Studio500 uses. Mask and value are each byteSize bytes.
    /// </summary>
    public bool TryMaskedWrite(int file, int type, int element, int sub, ReadOnlySpan<byte> mask, ReadOnlySpan<byte> value)
    {
        if (mask.Length != value.Length) return false;
        if (!Locate(file, type, element, sub, mask.Length, out var data, out int off)) return false;
        ushort? saved = type == BenchFiles.TypeT ? GetTouchedCtl(file, element, sub, mask.Length) : null;
        for (int i = 0; i < mask.Length; i++)
            data[off + i] = (byte)((data[off + i] & (byte)~mask[i]) | (value[i] & mask[i]));
        ReassertTouchedTimerCtl(file, type, element, sub, mask.Length, saved);
        return true;
    }
}

/// <summary>Timer / counter word-0 bits from 1763-RM001D (TON p. 168-170 area, CTU/CTD p. 174-176).</summary>
public static class StatusBits
{
    public const int TimerEn = 15;
    public const int TimerTt = 14;
    public const int TimerDn = 13;
    /// <summary>RSLogix time-base flags in CTL (bit 8 = 0.001 s, bit 9 = 1.0 s). Not status bits. Preserve as loaded.</summary>
    public const int TimerCtlBit001 = 8;
    public const int TimerCtlBit1s = 9;
    public const ushort TimerCtlInternalMask = (1 << TimerCtlBit001) | (1 << TimerCtlBit1s);
    public const int CounterCu = 15;
    public const int CounterCd = 14;
    public const int CounterDn = 13;
    public const int CounterOv = 12;
    public const int CounterUn = 11;
    public const int FirstScan = 15; // S:1/15, 1763-RM001D status file "First Scan Bit"
}
