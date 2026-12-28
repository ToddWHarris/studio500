using System.Text;
using Studio500.Ladder;
using Studio500Emulator.MachineSim;

namespace Studio500Emulator;

/// <summary>
/// PCCC behavior of the MicroLogix 1400 model (Emulator 1.4.0). Two modes:
///   Identity only (an .SLC export is loaded): answers the 06 03 diagnostic status in the captured 1766 layout. Everything
///     else is left to PcccHandler, which refuses download, mode and online edit as before.
///   Image mode (a 1766 upload folder is loaded, --slc FOLDER --catalog 1766-L32BWA): serves the files of that image over
///     0xA2 (SYS 0 is file 0 type 0x03; a read of type 0x02 fails with STS 0x10, as on the bench), accepts mode changes
///     0x80 01 / 0x80 06, and accepts the 62 step download that DownloadPlan.Build1766 sends (0x88, 0x11, 0xAA writes,
///     0x52, read-check, 0x12), which the bench accepted on 2 Dec and 4 Dec 2026 with STS 0 on every step.
/// Never contacts a network. Behavior the bench has not shown is marked UNVERIFIED below and in /health.
/// UNVERIFIED here: refusals (a download with a wrong checksum is accepted, the bench was never given one), mode 07/08,
/// diag byte 1 and the owner byte when the edit resource is held (1100 rules reused), the S2 bytes the bench rewrites on a
/// download (only S2:1 stays Program and S2:6 is cleared, as run-8 and a3 showed), type 0x63 and 0x00 reads.
/// </summary>
public sealed class Controller1400 : IPcccController
{
    public const ushort RunLow = 0x06, ProgramLow = 0x01;
    readonly EmulatorHost _host;
    readonly Dictionary<(int File, int Type), byte[]> _image = new();   // non-data files
    Dictionary<(int File, int Type), byte[]>? _staging;
    Dictionary<(int File, int Type), bool[]>? _covered;
    byte[]? _type63;
    int? _sys0LenWritten;
    public bool ImageMode { get; }
    public bool EditResourceHeld { get; private set; }
    public bool DownloadOpen => _staging != null;
    public bool Failed { get; private set; }
    public int Downloads { get; private set; }
    public string? DecodeProblem { get; private set; }
    public bool LadderRuns { get; private set; }
    public List<string> Log { get; } = new();
    public IoImage Io => _host.Io;

    /// <summary>Identity-only controller (no image): just the 06 03 reply.</summary>
    public Controller1400(EmulatorHost host) { _host = host; ImageMode = false; }

    public Controller1400(EmulatorHost host, Image1400 image)
    {
        _host = host; ImageMode = true;
        // The default data table holds the BENCH_R0 files (B10 to B12, N7 ...). A real 1400 holds only what its image lists.
        var keep = image.Files.Keys.Where(k => IsDataType(k.Type)).ToHashSet();
        foreach (var f in host.Data.FileSizes().Where(f => IsDataType(f.Type) && !keep.Contains((f.File, f.Type))).ToList())
            host.Data.RemoveFile(f.File, f.Type);
        foreach (var kv in image.Files)
        {
            if (IsDataType(kv.Key.Type)) { Seed(kv.Key, kv.Value); continue; }
            if (IoImage.IsForceFile(kv.Key.File, kv.Key.Type)) continue; // force tables live in IoImage
            _image[kv.Key] = (byte[])kv.Value.Clone();
        }
        // Remote Program is how the bench was found and left (S2:1 = 0x0021) in every capture.
        SetModeLow(ProgramLow);
    }

    void Seed((int File, int Type) k, byte[] b)
    {
        _host.Data.EnsureSize(k.File, k.Type, b.Length);
        _host.Data.SetSize(k.File, k.Type, b.Length);
        _host.Data.TryWrite(k.File, k.Type, 0, 0, b);
    }

    public static bool IsDataType(int type) => type is >= 0x82 and <= 0x8A;
    ushort S21 => _host.Data.GetWord(2, BenchFiles.TypeS, 1, 0);
    bool InProgram => (S21 & 0x1F) == ProgramLow;

    void SetModeLow(ushort low)
    {
        ushort hi = (ushort)(S21 & ~0x1F);
        if (hi == 0) hi = 0x20; // bench S2:1 reads 0x0021 / 0x0026
        _host.Data.SetWord(2, BenchFiles.TypeS, 1, 0, (ushort)(hi | low));
        _host.Engine.RunEnabled = ProcessorModes.ContinuousScan(low);
        _host.Engine.Debug.OnProcessorModeChanged();
    }

    void Note(string s) { lock (Log) { Log.Add($"{DateTime.Now:HH:mm:ss.fff} {s}"); if (Log.Count > 500) Log.RemoveAt(0); } EmulatorLog.Write(s); }
    byte[] Ok(ushort tns, ReadOnlySpan<byte> data = default) => PcccHandler.Reply(PcccHandler.CmdTypedReply, tns, data);
    byte[] Err(ushort tns, string why) { Note("refused: " + why); return PcccHandler.Error(tns, PcccHandler.CmdTyped, 0x10); }

    /// <summary>Loads the ladder of the image into the scan engine when it decodes; otherwise the bytes are served and not run.</summary>
    public void LoadLadder(Image1400 image)
    {
        var d = image.Decode();
        if (d.Program is null) { DecodeProblem = d.Problem; LadderRuns = false; Note("ladder not run: " + d.Problem); return; }
        var errors = LadderApi.Verify(d.Program).Where(i => i.Severity == Severity.Error).ToList();
        if (errors.Count > 0) { DecodeProblem = "LadderApi.Verify: " + string.Join("; ", errors.Take(3)); LadderRuns = false; Note("ladder not run: " + DecodeProblem); return; }
        _host.ReplaceProgram(d.Program);
        _host.Engine.FeedRtcStatusWords = false;
        ProgramLoader.ImportData(d.Program, _host.Data);
        // ImportData rewrites timer CTL bits from the opcodes; the image data tables stay the source of truth for everything else.
        DecodeProblem = null; LadderRuns = true;
        SetModeLow((ushort)(S21 & 0x1F));
        Note($"ladder decoded: {d.Rungs} rungs in {d.Files} files");
    }

    public byte[]? TryHandle(ReadOnlySpan<byte> req, ushort tns)
    {
        byte cmd = req[0];
        byte? fnc = req.Length >= 5 ? req[4] : null;
        if (cmd == PcccHandler.CmdDiag && fnc == PcccHandler.FncDiagStatus) return Diag(tns);
        if (!ImageMode) return null;
        if (cmd != PcccHandler.CmdTyped || fnc is null) return null;
        switch (fnc.Value)
        {
            case PcccHandler.FncA2: return ReadNonData(req, tns);
            case PcccHandler.FncAA:
                if (DownloadOpen) return StageWrite(req, tns);
                if (EditResourceHeld) return PostDownloadWrite(req, tns);
                return null;
            case PcccHandler.FncA9: return DownloadOpen ? Err(tns, "0xA9 during a download") : null;
            case PcccHandler.FncAB: return DownloadOpen ? Err(tns, "0xAB during a download") : null;
            case 0x80: return Mode(req, tns);
            case 0x88: return ExecList(req, tns);
            case 0x11: return GetEdit(tns);
            case 0x12: return ReturnEdit(tns);
            case 0x52: return DownloadDone(tns);
        }
        return null;
    }

    public ushort DiagS21
    {
        get
        {
            bool forced = _host.Io.AnyInputForce || _host.Io.AnyOutputForce;
            return (ushort)((S21 & ~0x0040) | (forced ? 0x0040 : 0));
        }
    }

    byte[] Diag(ushort tns)
    {
        ushort s26 = _host.Data.GetWord(2, BenchFiles.TypeS, 6, 0);
        ushort pid = ImageMode && _image.TryGetValue((0, 0x03), out var sys0) ? Image1400.ProgramIdWord(sys0) : (ushort)0;
        byte owner = EditResourceHeld ? (byte)0xF8 : Ml1400Bench.DiagOwnerNone;
        return PcccHandler.Reply(PcccHandler.CmdDiagReply, tns, Ml1400Bench.DiagData(0x00, s26, DiagS21, pid, owner));
    }

    byte[]? ReadNonData(ReadOnlySpan<byte> req, ushort tns)
    {
        if (!PcccHandler.TryParseAddress(req, out byte size, out int file, out int type, out int elem, out int sub, out _)) return null;
        if (IsDataType(type) || IoImage.IsForceFile(file, type)) return null;
        if (type == 0x48 && file == 0 && elem == 4 && sub == 0 && size == 2) return Ok(tns, Ml1400Bench.Type48Elem4);
        var src = _image.GetValueOrDefault((file, type));
        if (src is null) return Err(tns, $"read of missing file {file} type 0x{type:X2}");
        int off = elem * 2 + sub * 2;
        if (off + size > src.Length) return Err(tns, $"read past end of file {file} type 0x{type:X2}");
        return Ok(tns, src.AsSpan(off, size));
    }

    byte[] Mode(ReadOnlySpan<byte> req, ushort tns)
    {
        if (req.Length != 6) return Err(tns, "0x80 length");
        byte op = req[5];
        if (op == ProgramLow) { SetModeLow(ProgramLow); Note("mode -> Remote Program"); return Ok(tns); }
        if (op == RunLow)
        {
            if (EditResourceHeld || DownloadOpen || Failed) return Err(tns, "Run refused: edit resource held, download open, or last download failed");
            SetModeLow(RunLow); Note("mode -> Remote Run"); return Ok(tns);
        }
        return Err(tns, $"0x80 operand 0x{op:X2}: only 01 (Program) and 06 (Run) were sent to the bench 1400; other modes are UNVERIFIED and refused");
    }

    byte[] ExecList(ReadOnlySpan<byte> req, ushort tns)
    {
        var p = req[5..];
        if (p.Length < 1) return Err(tns, "0x88 empty");
        int count = p[0], off = 1;
        var rep = new List<byte> { (byte)count };
        bool open = false;
        for (int i = 0; i < count; i++)
        {
            if (off >= p.Length) return Err(tns, "0x88 truncated");
            int len = p[off];
            if (off + 1 + len > p.Length || len < 1) return Err(tns, "0x88 sub length");
            var sub = p.Slice(off + 1, len);
            byte sts = 0x10;
            if (sub[0] == 0xAA && len == 12 && sub[1] == 6 && sub[2] == 0 && sub[3] == 0x63 && sub[4] == 0 && sub[5] == 0)
            { _type63 = sub.Slice(6, 6).ToArray(); sts = 0; }
            else if (sub[0] == 0x56 && len == 1)
            {
                if (InProgram && !EditResourceHeld) { open = true; sts = 0; }
                else Note("0x56 refused: not in Remote Program or edit resource already held");
            }
            rep.Add(1); rep.Add(sts);
            off += 1 + len;
        }
        if (open) { _staging = new(); _covered = new(); _sys0LenWritten = null; Failed = false; Note("download opened (0x88 / 0x56)"); }
        return Ok(tns, rep.ToArray());
    }

    byte[] GetEdit(ushort tns)
    {
        if (EditResourceHeld) return Err(tns, "edit resource already held");
        EditResourceHeld = true; Note("edit resource taken"); return Ok(tns);
    }

    byte[] ReturnEdit(ushort tns)
    {
        if (!EditResourceHeld) return Err(tns, "edit resource not held");
        EditResourceHeld = false;
        if (DownloadOpen) { Failed = true; _staging = null; _covered = null; Note("edit resource returned with the download still open: marked failed"); }
        else Note("edit resource returned");
        return Ok(tns);
    }

    byte[] StageWrite(ReadOnlySpan<byte> req, ushort tns)
    {
        if (!EditResourceHeld || !InProgram) return Err(tns, "download write without edit resource / Program mode");
        if (!PcccHandler.TryParseAddress(req, out byte size, out int file, out int type, out int elem, out int sub, out int dataOff)) return Err(tns, "0xAA address");
        if (dataOff + size != req.Length) return Err(tns, "0xAA length");
        var data = req.Slice(dataOff, size);
        // DownloadPlan.Build1766: SYS 0 length word at type 0x03 elem 0x28, then the body at elem 0 (0x4E bytes) and elem 0x27.
        if (file == 0 && type == 0x03 && elem == 0x28 && sub == 0 && size == 2) { _sys0LenWritten = data[0] | (data[1] << 8); return Ok(tns); }
        int off = elem * 2 + sub * 2;
        var key = (file, type);
        byte[] buf = _staging!.GetValueOrDefault(key) ?? Array.Empty<byte>();
        bool[] cov = _covered!.GetValueOrDefault(key) ?? Array.Empty<bool>();
        if (buf.Length < off + size) { Array.Resize(ref buf, off + size); Array.Resize(ref cov, off + size); }
        data.CopyTo(buf.AsSpan(off));
        for (int i = 0; i < size; i++) cov[off + i] = true;
        _staging![key] = buf; _covered![key] = cov;
        return Ok(tns);
    }

    byte[]? PostDownloadWrite(ReadOnlySpan<byte> req, ushort tns)
    {
        if (!PcccHandler.TryParseAddress(req, out byte size, out int file, out int type, out int elem, out int sub, out int dataOff)) return Err(tns, "0xAA address");
        if (IsDataType(type)) return null;
        if (!InProgram) return Err(tns, "config write outside Program mode");
        if (!_image.TryGetValue((file, type), out var buf)) return Err(tns, $"write to missing file {file} type 0x{type:X2}");
        int off = elem * 2 + sub * 2;
        if (dataOff + size != req.Length || off + size > buf.Length) return Err(tns, "0xAA past end of file (no resize after 0x52)");
        req.Slice(dataOff, size).CopyTo(buf.AsSpan(off));
        return Ok(tns);
    }

    byte[] DownloadDone(ushort tns)
    {
        if (!DownloadOpen || !EditResourceHeld) return Err(tns, "0x52 without an open download");
        var problems = new List<string>();
        var st = _staging!;
        if (!st.TryGetValue((0, 0x03), out var sys0)) problems.Add("no SYS 0 (file 0 type 0x03) written");
        else
        {
            if (!Studio500.Core.Plc.Sys0Directory.Is1400(sys0)) problems.Add("SYS 0 is not a 1400 SYS 0");
            else
            {
                if (_sys0LenWritten != sys0.Length) problems.Add($"SYS 0 length word = {_sys0LenWritten?.ToString() ?? "unset"} but SYS 0 is {sys0.Length} B");
                var dir = BinaryCodec.ParseDirectory(sys0).Where(e => e.Size > 0 && e.File >= 0 && e.Type != 0x03 && e.Type is not (0x48 or 0x4A)).ToList();
                foreach (var e in dir)
                {
                    if (!st.TryGetValue((e.File, e.Type), out var b)) { problems.Add($"file {e.File} type 0x{e.Type:X2} in SYS 0 but not written"); continue; }
                    if (b.Length != e.Size) problems.Add($"file {e.File} type 0x{e.Type:X2}: {b.Length} B written, SYS 0 says {e.Size}");
                    if (_covered!.TryGetValue((e.File, e.Type), out var cv) && cv.Any(c => !c)) problems.Add($"file {e.File} type 0x{e.Type:X2} not fully written");
                }
                foreach (var k in st.Keys.Where(k => k != (0, 0x03) && !dir.Any(e => e.File == k.File && e.Type == k.Type)))
                    problems.Add($"file {k.File} type 0x{k.Type:X2} written but not in SYS 0");
                if (st.TryGetValue((0, 0x24), out var t24) && (_type63 is null || !t24.AsSpan(2, 6).SequenceEqual(_type63)))
                    problems.Add("0x88 type 0x63 data does not equal type 0x24 bytes 2..8");
            }
        }
        if (problems.Count > 0)
        {
            Failed = true; _staging = null; _covered = null;
            foreach (var p in problems) Note("0x52 refused: " + p);
            // Refusal STS and fault code on a real 1400 are UNKNOWN (never tried on the bench): STS 0x10, no fault.
            return PcccHandler.Error(tns, PcccHandler.CmdTyped, 0x10);
        }
        // Commit: non-data files replace the image, data files go to the live tables, the force tables stay, a new scan engine.
        foreach (var k in _image.Keys.ToList()) if (k != (0, 0x03)) _image.Remove(k);
        foreach (var (k, b) in st)
        {
            if (IsDataType(k.Type)) { _host.Data.EnsureSize(k.File, k.Type, b.Length); _host.Data.SetSize(k.File, k.Type, b.Length); _host.Data.TryWrite(k.File, k.Type, 0, 0, b); }
            else if (IoImage.IsForceFile(k.File, k.Type)) { }
            else _image[k] = b;
        }
        var newImg = new Image1400 { Source = "download" };
        foreach (var kv in _image) newImg.Files[kv.Key] = kv.Value;
        foreach (var (k, b) in st.Where(kv => IsDataType(kv.Key.Type))) newImg.Files[k] = b;
        foreach (var f in _host.Data.FileSizes().Where(f => IsDataType(f.Type) && !st.ContainsKey((f.File, f.Type))).ToList())
            _host.Data.RemoveFile(f.File, f.Type);
        _host.Data.SetWord(2, BenchFiles.TypeS, 6, 0, 0);
        SetModeLow(ProgramLow); // run-8 and a3: the unit stays in Remote Program after the download
        LoadLadder(newImg);
        _staging = null; _covered = null; Failed = false; Downloads++;
        Note($"download committed ({st.Count} files); Remote Program until 0x80 06" + (LadderRuns ? "" : "; ladder not run: " + DecodeProblem));
        return Ok(tns);
    }

    /// <summary>Copy of a non-data PCCC file (tests, /health).</summary>
    public byte[]? TryCopyImageFile(int file, int type) => _image.TryGetValue((file, type), out var b) ? (byte[])b.Clone() : null;
    public IReadOnlyCollection<(int File, int Type)> ImageKeys => _image.Keys;
}
