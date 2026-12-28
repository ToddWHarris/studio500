using System.Text;
using Studio500.Ladder;
using Studio500Emulator.MachineSim;

namespace Studio500Emulator;

/// <summary>
/// Opt-in (--allow-download, needs an upload folder as --slc) program download for the emulator, matching the
/// capture-i RSLogix sequence that PcccDownload sends (see ../../../download-spec.md):
///   0x80 01 -> 0x88 [AA type 0x63, FNC 0x56] -> 0x11 -> 0xAA writes (SYS 0 first, then every directory file)
///   -> 0x52 -> reads of 0x47/0x49/0x48 -> 0xAA rewrite of 0x47/0x49 -> 0x8F 00 00 00 -> 0x12 -> 0x80 06.
/// Also serves 0xA2 reads of the non-data-table files (SYS 0, 0x24, LAD, 0x47 ...) so a full upload works,
/// leaves force-table A2/AB and 0F 63 0F to PcccHandler (IoImage), answers diagnostic status in the bench
/// reply layout, and answers ENIP List Identity on TCP.
/// Emulator rules where the real PLC is unknown (documented in the spec): download needs Remote Program; Run is
/// refused while the edit resource is held or a download is open or failed; 0x52 refuses an incomplete image,
/// a SYS 0 / directory mismatch, a data-table file that shrinks, a program checksum / LAD tail / 0x24 tail that does
/// not match (CheckProgramIntegrity; ladder files may grow or shrink), or a program LadderApi.Verify rejects; CTL bits 8/9 are re-derived
/// from the TON opcode when the new program loads (ScanEngine), as the bench does for comms writes.
/// After 0x52 commit, S2:0 flags (byte 0) and S2:4 (bytes 8, 9) are zeroed (bench-download-pre-20261123.md).
/// File set (download-spec.md sections 12-13): the processor rebuilds its files from the downloaded SYS 0. A download
/// may add or remove directory entries (RSLogix captures 20261123-rslogix-download-lad4*.pcapng: LAD 4 added, N9 into
/// an empty slot, both removed again by the R4 restores; no file-create/delete command). When the file set changes,
/// 0x52 also requires the SYS 0 / 0x24 layout rules (Studio500.Ladder Sys0Layout.CheckBase) that RSLogix's images obey.
/// On commit, non-data files and data tables that the new SYS 0 no longer lists are dropped. A data table that is
/// in both directories may change size only for B/N/F tables (captures 20261123-rslogix-download-n7grow*).
/// Loopback only, like the rest of the emulator. Nothing here contacts a real PLC.
/// </summary>
public sealed class DownloadController : IPcccController
{
    public const ushort RunLow = 0x06, ProgramLow = 0x01;
    public static readonly uint EmulatorSerial = 0x31554D45; // "EMU1": never the bench serial 73029096

    readonly EmulatorHost _host;
    readonly Dictionary<(int File, int Type), byte[]> _image = new();   // non-data-table files
    Dictionary<(int File, int Type), byte[]>? _staging;
    Dictionary<(int File, int Type), bool[]>? _covered;
    byte[]? _type63;
    int? _sys0LenWritten;
    public bool Enabled { get; }
    /// <summary>Host I/O image (PCCC force tables live here). Used by PcccHandler when Download is present.</summary>
    public IoImage Io => _host.Io;
    public bool EditResourceHeld { get; private set; }
    public bool DownloadOpen => _staging != null;
    public bool Failed { get; private set; }
    public int Downloads { get; private set; }
    public List<string> Log { get; } = new();
    public OnlineEditController Online { get; private set; } = null!;

    public DownloadController(EmulatorHost host, string uploadFolder, bool enabled)
    {
        _host = host;
        Enabled = enabled;
        foreach (var path in Directory.GetFiles(uploadFolder, "file*_type*.bin"))
        {
            var n = Path.GetFileName(path);
            int file = int.Parse(n.Substring(4, 2));
            int type = Convert.ToInt32(n.Substring(11, 2), 16);
            if (IsDataType(type)) continue;
            _image[(file, type)] = File.ReadAllBytes(path);
        }
        if (!_image.ContainsKey((0, 0x02))) throw new InvalidOperationException("upload folder has no SYS 0; download emulation needs an upload image");
        // Seed O, I, S from the image too (ProgramLoader.ImportData skips them), then the emulator's own S2:1.
        foreach (var (file, type, name) in new[] { (0, 0x82, "O"), (1, 0x83, "I"), (2, 0x84, "S") })
        {
            var p = Directory.GetFiles(uploadFolder, $"file{file:00}_type{type:X2}_*.bin").FirstOrDefault();
            if (p is null) continue;
            var b = File.ReadAllBytes(p);
            host.Data.EnsureSize(file, type, b.Length);
            host.Data.TryWrite(file, type, 0, 0, b);
        }
        SetModeLow(RunLow);
        Online = new OnlineEditController(_host, this);
    }

    public static bool IsDataType(int type) => type is >= 0x82 and <= 0x8A;

    ushort S21 => _host.Data.GetWord(2, BenchFiles.TypeS, 1, 0);
    bool InProgram => (S21 & 0x1F) == ProgramLow;
    void SetModeLow(ushort low)
    {
        ushort cur = S21;
        ushort hi = (ushort)(cur & ~0x1F);
        if (hi == 0) hi = 0x20; // bench S2:1 reads 0x0026 / 0x0021
        _host.Data.SetWord(2, BenchFiles.TypeS, 1, 0, (ushort)(hi | low));
        // Mode 7 scans continuously; mode 8 is Test Single Scan and does not free-run
        // (1763-RM001D / 1766-RM001J S:1; RSLogix help 215781 Go Single Scan).
        _host.Engine.RunEnabled = ProcessorModes.ContinuousScan(low);
        _host.Engine.Debug.OnProcessorModeChanged();
    }

    public void NoteExternal(string s) => Note(s);

    /// <summary>
    /// Build the cleared upload image (SYS 0, type 0x24, LAD 2 END only) from the current PCCC image without changing
    /// anything. Throws InvalidDataException when the current image does not fit. See ClearedProcessorMemory.BuildUploadImage.
    /// </summary>
    public ClearedProcessorMemory.ClearedImage PrepareClearedImage(byte[] lad2End)
        => ClearedProcessorMemory.BuildUploadImage(_image, lad2End);

    /// <summary>
    /// After a host-API clear: SYS 0, type 0x24 and LAD 2 become the cleared image so an RSLogix-style upload (SYS 0
    /// size probe, SYS 0, then every directory file at its listed size) reads the cleared layout with STS 0. Non-data
    /// files the new SYS 0 no longer lists (LAD 3 and up, 0x61, 0x6C) are dropped, so a 0xA2 of them fails.
    /// </summary>
    public void ApplyClearedImage(ClearedProcessorMemory.ClearedImage img)
    {
        foreach (var k in img.Dropped) _image.Remove(k);
        foreach (var k in _image.Keys.Where(k => k.Type == 0x22 && k.File != 2).ToList()) _image.Remove(k);
        _image[(0, 0x02)] = (byte[])img.Sys0.Clone();
        _image[(0, 0x24)] = (byte[])img.T24.Clone();
        _image[(2, 0x22)] = (byte[])img.Lad2.Clone();
        ClearedProcessorMemory.PatchKeptFiles(_image);
        _staging = null; _covered = null; Failed = false;
        Note($"cleared image: SYS 0 {img.Sys0.Length} B (ML1100.RSS / bench-cleared directory), program checksum 0x{img.Checksum:X4}, LAD 2 END only; dropped [{Keys(img.Dropped)}]");
    }

    /// <summary>Older entry point: same as PrepareClearedImage then ApplyClearedImage.</summary>
    public void ApplyClearedLadder(byte[] lad2End) => ApplyClearedImage(PrepareClearedImage(lad2End));

    /// <summary>True when the PCCC image has this non-data file (for tests and layout checks).</summary>
    public bool HasImageFile(int file, int type) => _image.ContainsKey((file, type));

    /// <summary>Copy of a non-data PCCC file, or null if it is not in the image.</summary>
    public byte[]? TryCopyImageFile(int file, int type)
        => _image.TryGetValue((file, type), out var b) ? (byte[])b.Clone() : null;
    void Note(string s) { lock (Log) { Log.Add($"{DateTime.Now:HH:mm:ss.fff} {s}"); if (Log.Count > 500) Log.RemoveAt(0); } EmulatorLog.Write(s); }

    /// <summary>Returns a reply, or null to let PcccHandler handle the request as before.</summary>
    public byte[]? TryHandle(ReadOnlySpan<byte> req, ushort tns)
    {
        byte cmd = req[0];
        byte? fnc = req.Length >= 5 ? req[4] : null;
        if (cmd == PcccHandler.CmdDiag && fnc == PcccHandler.FncDiagStatus) return Diag(tns);
        if (cmd != PcccHandler.CmdTyped || fnc is null) return null;
        switch (fnc.Value)
        {
            case PcccHandler.FncA2: return ReadNonData(req, tns);
            case PcccHandler.FncAA:
                if (DownloadOpen) return StageWrite(req, tns);
                if (EditResourceHeld) return PostDownloadWrite(req, tns);
                return null;
            case PcccHandler.FncA9:
                if (PcccHandler.TryParseAddress2(req, out _, out _, out int a9Type, out _, out _)
                    && a9Type == OnlineEditController.OnlineEditFileType)
                    return Enabled ? Online.Handle(req, tns) : null;
                return DownloadOpen ? Err(tns, "0xA9 during a download") : null;
            case PcccHandler.FncAB:
                return DownloadOpen ? Err(tns, "0xAB during a download") : null;
        }
        if (fnc.Value == FncCloseFile) return CloseFile(req, tns);
        if (!Enabled) return null; // PcccHandler refuses download functions as before
        return fnc.Value switch
        {
            0x80 => Mode(req, tns),
            0x88 => ExecList(req, tns),
            0x11 => GetEdit(tns),
            0x12 => ReturnEdit(tns),
            0x52 => DownloadDone(tns),
            0x8F => ApplyPort(req, tns),
            FncInitializeMemory => InitializeMemory(req, tns),
            _ => null,
        };
    }

    public const byte FncInitializeMemory = 0x57, FncCloseFile = 0x82;

    /// <summary>
    /// 0F 57 initialize memory (1770-6.5.16 p. 7-12: no data bytes; "Resets the processor's memory to the default
    /// directory ... does not reset the communication configuration"). Bench capture
    /// bench/captures/20261124-1632-clearmem.pcapng frames 7425-7436 (RSLogix Clear Processor Memory on the
    /// 1763-L16BWA FRN 9): 0F 00 14 DC 80 01 -> 4F 00 14 DC; diag polls show S2:1 0x0021; 0F 00 17 DC 57 ->
    /// 4F 00 17 DC (STS 0, no EXT STS, no data, about 74 ms on the bench); 0F 00 18 DC 82 FF FF -> 4F 10 18 DC.
    /// In Remote Program this runs the same clear as POST /memory/clear (EmulatorHost.ClearProcessorMemory) and
    /// replies STS 0. Opt-in like the other download functions (--allow-download). Emulator rules, UNKNOWN on the
    /// bench and refused with the existing STS 0x10: 0F 57 in Run (RSLogix switches to Program first, so no capture),
    /// with a data byte, with the edit resource held or a download open.
    /// </summary>
    byte[] InitializeMemory(ReadOnlySpan<byte> req, ushort tns)
    {
        if (req.Length != 5) return Err(tns, "0F 57 with data bytes (the bench frame has none)");
        if (!InProgram) return Err(tns, "0F 57 initialize memory outside Program mode: UNKNOWN on the bench (RSLogix sends 0x80 01 first); refused with the existing STS 0x10");
        if (EditResourceHeld || DownloadOpen) return Err(tns, "0F 57 with the edit resource held or a download open: UNKNOWN on the bench; refused");
        var json = _host.ClearProcessorMemory();
        using var doc = System.Text.Json.JsonDocument.Parse(json);
        if (!doc.RootElement.GetProperty("ok").GetBoolean())
            return Err(tns, "0F 57 initialize memory: clear refused: " + (doc.RootElement.TryGetProperty("error", out var e) ? e.GetString() : json));
        Note("0F 57 initialize memory: processor memory cleared (same image as POST /memory/clear); STS 0 as on the bench");
        return Ok(tns);
    }

    /// <summary>
    /// 0F 82 close file (1770-6.5.16 p. 7-5: CMD 0F FNC 82, 2-byte Tag from open file 0F 81). RSLogix sends 0F 82 FF FF
    /// right after 0F 57 and the bench answers STS 0x10 (frame 7436: 4F 10 18 DC, no EXT STS). The emulator answers
    /// every close file the same way and changes nothing. Why the bench refuses Tag 0xFFFF is UNKNOWN (no 0F 81 was sent).
    /// </summary>
    byte[] CloseFile(ReadOnlySpan<byte> req, ushort tns)
    {
        string tag = req.Length >= 7 ? $"0x{req[5] | (req[6] << 8):X4}" : "(none)";
        Note($"0F 82 close file tag {tag}: STS 0x10 as on the bench (meaning UNKNOWN), no state change");
        return PcccHandler.Error(tns, PcccHandler.CmdTyped, 0x10);
    }

    byte[] Ok(ushort tns, ReadOnlySpan<byte> data = default) => PcccHandler.Reply(PcccHandler.CmdTypedReply, tns, data);
    byte[] Err(ushort tns, string why) { Note("refused: " + why); return PcccHandler.Error(tns, PcccHandler.CmdTyped, 0x10); }

    /// <summary>
    /// Diagnostic status (06 03) reply,. Layout per 1770-6.5.16 ch. 10 (SLC 5/03 p. 10-4/10-5,
    /// MicroLogix 1000 p. 10-6), values per every diag reply in the bench captures
    /// (captures/diag-survey/survey.txt). 1-based bytes:
    ///  1     mode/status: bit 7 edits in processor, bit 6 testing edits (SLC 5/03 table); bit 4 seen
    ///        only between an Accept/Assemble record and its 0x12 close (g/g2), meaning UNKNOWN.
    ///  2-16  EE 4A 9C 23 "1763-LEC   " (constant in every capture)
    ///  17-18 major error word = S2:6 (bench recover capture f17: 12 00 with S2:6 0x0012)
    ///  19-20 processor mode status/control word = S2:1, bit 6 = forces installed (1763-RM001D p. 469
    ///        S:1/6; force capture 0x0026 -> 0x0066 while a force was installed)
    ///  21-22 program ID = SYS 0 0x2A (all captures; faulted-state 0xAA91 is UNKNOWN, see notes)
    ///  23    0x30 RAM size (constant)
    ///  24    owner: bits 2-7 node 0x3E (F8) while the edit resource is held (download 0x11..0x12,
    ///        online-edit burst 0x11..0x12), 0x3F (FC) = no owner otherwise (manual + captures i, g, g2, recover)
    ///  25    0x01, not in any manual table (constant, meaning UNKNOWN)
    /// </summary>
    byte[] Diag(ushort tns)
    {
        var b = new List<byte> { Online.DiagModeByte, 0xEE, 0x4A, 0x9C, 0x23 };
        b.AddRange(Encoding.ASCII.GetBytes("1763-LEC   "));
        ushort s26 = _host.Data.GetWord(2, BenchFiles.TypeS, 6, 0);
        b.Add((byte)s26); b.Add((byte)(s26 >> 8));
        ushort s21 = DiagS21;
        b.Add((byte)s21); b.Add((byte)(s21 >> 8));
        var sys0 = _image[(0, 0x02)]; b.Add(sys0[0x2A]); b.Add(sys0[0x2B]);
        b.Add(0x30); b.Add(EditResourceHeld || Online.BurstOpen ? (byte)0xF8 : (byte)0xFC); b.Add(0x01);
        return PcccHandler.Reply(PcccHandler.CmdDiagReply, tns, b.ToArray());
    }

    /// <summary>S2:1 as reported in the diag reply: S:1/6 forces installed follows the I/O force tables
    /// (1763-RM001D p. 469; bench force capture 20261124-1630 0x0026 -> 0x0066 -> 0x0026).</summary>
    public ushort DiagS21
    {
        get
        {
            bool forced = _host.Io.AnyInputForce || _host.Io.AnyOutputForce;
            return (ushort)((S21 & ~0x0040) | (forced ? 0x0040 : 0));
        }
    }

    byte[]? ReadNonData(ReadOnlySpan<byte> req, ushort tns)
    {
        if (!PcccHandler.TryParseAddress(req, out byte size, out int file, out int type, out int elem, out int sub, out _)) return null;
        if (IsDataType(type)) return null;
        // Force tables (0xA1/0xA2) are not program files; PcccHandler serves them from IoImage.
        if (IoImage.IsForceFile(file, type)) return null;
        byte[]? src = type == 0x63 && file == 0 ? _type63 : _image.GetValueOrDefault((file, type));
        if (src is null) return Err(tns, $"read of missing file {file} type 0x{type:X2}");
        int off = elem * 2 + sub * 2;
        if (off + size > src.Length) return Err(tns, $"read past end of file {file} type 0x{type:X2}");
        return Ok(tns, src.AsSpan(off, size));
    }

    /// <summary>
    /// 0F 80 change mode (1770-6.5.16 October 1996 p. 7-5, SLC 500 packet: CMD 0F FNC 80, Mode byte).
    /// Documented codes: 01 PROGRAM (REM program), 06 RUN (REM Run), 07 TEST-Cont. Scan (REM Test),
    /// 08 TEST-Single Scan (REM Test), 09 TEST-Debug Single Step (REM Test). "SLC 500 and SLC 5/01
    /// processors do not support 09 mode." The 1996 manual predates the 1100 and 1400. The bench 1100
    /// uses 0x80 01 and 0x80 06. 1763-RM001D p. 469 and 1766-RM001J (txt line 25788) list modes 7 and 8
    /// for MicroLogix and do not list mode 9. 1766-UM001P Table 13 p. 93 and 1763-UM001G Table 21:
    /// test modes are possible only with the mode switch at REMOTE.
    /// </summary>
    byte[] Mode(ReadOnlySpan<byte> req, ushort tns)
    {
        if (req.Length != 6) return Err(tns, "0x80 length");
        byte op = req[5];
        int curLow = S21 & 0x1F;
        bool remote = ProcessorModes.IsRemote(curLow);
        if (op == ProcessorModes.DfiTestSingleStep)
        {
            // Refusal STS/EXT STS is UNKNOWN (1770-6.5.16 does not give the error code; no 1100/1400 capture).
            return Err(tns, "0x80 operand 0x09 TEST-Debug Single Step: not a MicroLogix mode (1763-RM001D / 1766-RM001J S:1 tables; 1770-6.5.16 lists 09 for SLC 5/02 and up). Refusal STS is UNKNOWN; refused with the existing STS 0x10");
        }
        if (op is ProcessorModes.DfiTestContinuous or ProcessorModes.DfiTestSingleScan)
        {
            if (!remote)
                return Err(tns, "0x80 07/08 Remote Test requires the mode switch at REMOTE (1766-UM001P Table 13 p.93, 1763-UM001G Table 21). Refusal STS when the switch is at PROGRAM or RUN is UNKNOWN; refused with the existing STS 0x10");
            if (EditResourceHeld || DownloadOpen || Failed)
                return Err(tns, "Test mode refused: edit resource held, download open, or last download failed");
            SetModeLow(op);
            Note(op == ProcessorModes.DfiTestContinuous ? "mode -> Remote Test Continuous" : "mode -> Remote Test Single Scan");
            return Ok(tns);
        }
        if (op == ProgramLow) { SetModeLow(ProgramLow); Note("mode -> Remote Program"); return Ok(tns); }
        if (op == RunLow)
        {
            if (EditResourceHeld || DownloadOpen || Failed) return Err(tns, "Run refused: edit resource held, download open, or last download failed");
            SetModeLow(RunLow); Note("mode -> Remote Run"); return Ok(tns);
        }
        return Err(tns, $"0x80 operand 0x{op:X2} not emulated");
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
        if (open)
        {
            _staging = new(); _covered = new(); _sys0LenWritten = null; Failed = false;
            Note("download opened (0x88 / 0x56)");
        }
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

    byte[] ApplyPort(ReadOnlySpan<byte> req, ushort tns)
    {
        if (!EditResourceHeld) return Err(tns, "0x8F needs the edit resource");
        if (req.Length != 8 || req[5] != 0 || req[6] != 0 || req[7] != 0) return Err(tns, "0x8F other than 00 00 00");
        Note("0x8F apply port configuration: loopback emulator, nothing reconfigured");
        return Ok(tns);
    }

    byte[] StageWrite(ReadOnlySpan<byte> req, ushort tns)
    {
        if (!EditResourceHeld || !InProgram) return Err(tns, "download write without edit resource / Program mode");
        if (!PcccHandler.TryParseAddress(req, out byte size, out int file, out int type, out int elem, out int sub, out int dataOff)) return Err(tns, "0xAA address");
        if (dataOff + size != req.Length) return Err(tns, "0xAA length");
        var data = req.Slice(dataOff, size);
        if (file == 0 && type == 0x02 && elem == 0x23 && sub == 0 && size == 2)
        {
            _sys0LenWritten = data[0] | (data[1] << 8);
            return Ok(tns);
        }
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

    /// <summary>
    /// Capture i frames 133-139: after 0x52 and while it still holds the edit resource, RSLogix rewrites 0x47 and 0x49.
    /// Emulator rule: with the edit resource held in Program mode, 0xAA to an existing non-data file is written in
    /// place (no resize). Data-table files fall through to the normal 0xAA handler.
    /// </summary>
    byte[]? PostDownloadWrite(ReadOnlySpan<byte> req, ushort tns)
    {
        if (!PcccHandler.TryParseAddress(req, out byte size, out int file, out int type, out int elem, out int sub, out int dataOff)) return Err(tns, "0xAA address");
        if (IsDataType(type)) return null;
        if (!InProgram) return Err(tns, "config write outside Program mode");
        if (!_image.TryGetValue((file, type), out var buf)) return Err(tns, $"write to missing file {file} type 0x{type:X2}");
        int off = elem * 2 + sub * 2;
        if (dataOff + size != req.Length || off + size > buf.Length) return Err(tns, "0xAA past end of file (no resize after 0x52)");
        req.Slice(dataOff, size).CopyTo(buf.AsSpan(off));
        Note($"post-download write file {file} type 0x{type:X2} bytes {off}-{off + size - 1}");
        return Ok(tns);
    }

    byte[] DownloadDone(ushort tns)
    {
        if (!DownloadOpen || !EditResourceHeld) return Err(tns, "0x52 without an open download");
        var problems = new List<string>();
        var st = _staging!;
        if (!st.TryGetValue((0, 0x02), out var sys0)) problems.Add("no SYS 0 written");
        else
        {
            if (_sys0LenWritten != sys0.Length) problems.Add($"SYS 0 element 0x23 = {_sys0LenWritten?.ToString() ?? "unset"} but SYS 0 is {sys0.Length} B");
            var dir = BinaryCodec.ParseDirectory(sys0).Where(e => e.Size > 0 && e.Type != 0x02).ToList();
            foreach (var e in dir)
            {
                if (!st.TryGetValue((e.File, e.Type), out var b)) { problems.Add($"file {e.File} type 0x{e.Type:X2} in SYS 0 but not written"); continue; }
                if (b.Length != e.Size) problems.Add($"file {e.File} type 0x{e.Type:X2}: {b.Length} B written, SYS 0 says {e.Size}");
                if (_covered!.TryGetValue((e.File, e.Type), out var cv) && cv.Any(c => !c)) problems.Add($"file {e.File} type 0x{e.Type:X2} not fully written");
            }
            foreach (var k in st.Keys.Where(k => k != (0, 0x02) && !dir.Any(e => e.File == k.File && e.Type == k.Type)))
                problems.Add($"file {k.File} type 0x{k.Type:X2} written but not in SYS 0");
            if (st.TryGetValue((0, 0x24), out var t24) && (_type63 is null || !t24.AsSpan(2, 6).SequenceEqual(_type63)))
                problems.Add("0x88 type 0x63 data does not equal type 0x24 bytes 2..8");
            // Data-table resize (captures 20261123-rslogix-download-n7grow*.pcapng: N7 2 -> 10 B and back). Captured for
            // B/N/F tables only; other data types still may not change size.
            var resized = new List<string>();
            foreach (var (k, b) in st.Where(kv => IsDataType(kv.Key.Type)))
            {
                int old = _host.Data.FileLength(k.File, k.Type);
                if (old == 0 || old == b.Length) continue;
                if (k.Type is 0x85 or 0x89 or 0x8A) resized.Add($"{k.File}/0x{k.Type:X2} {old}->{b.Length} B");
                else if (old > b.Length) problems.Add($"data file {k.File} type 0x{k.Type:X2} shrinks; only B/N/F resize is captured");
            }
            var (added, removed) = FileSetChange(_image[(0, 0x02)], sys0);
            if (problems.Count == 0) problems.AddRange(CheckProgramIntegrity(_image[(0, 0x02)], st));
            if (problems.Count == 0 && (added.Count > 0 || removed.Count > 0 || resized.Count > 0))
            {
                Note($"file set changes: +[{Keys(added)}] -[{Keys(removed)}] resized [{string.Join(", ", resized)}]");
                try { foreach (var q in Sys0Layout.CheckBase(sys0, st.GetValueOrDefault((0, 0x24)) ?? Array.Empty<byte>())) problems.Add("layout: " + q); }
                catch (Exception ex) { problems.Add("layout unreadable: " + ex.Message); }
            }
        }
        LadderProgram? program = null;
        string? tmp = null;
        if (problems.Count == 0)
        {
            tmp = Path.Combine(Path.GetTempPath(), "ml1100emu-download-" + Guid.NewGuid().ToString("N")[..8]);
            Directory.CreateDirectory(tmp);
            foreach (var (k, b) in st) File.WriteAllBytes(Path.Combine(tmp, $"file{k.File:00}_type{k.Type:X2}_dl.bin"), b);
            try { program = ProgramLoader.Load(tmp); }
            catch (Exception ex) { problems.Add("program refused: " + ex.Message.Replace('\n', ' ')); }
        }
        if (problems.Count > 0)
        {
            Failed = true; _staging = null; _covered = null;
            foreach (var p in problems) Note("0x52 refused: " + p);
            // Bench 2026-11-23 11:54 ET (download-spec.md section 16): a 1763-L16BWA FRN 9 given an image whose SYS 0
            // program checksum is wrong (bit 0 flipped) replies to 0x52 with STS 0xF0 EXT STS 0x0E and takes major fault
            // 0x0012 (LADDER PROGRAM ERROR, non-user): S2:1 = 0x2021 (Program + S:1/13), S2:6 = 0x0012. The same at
            // 12:06 ET for a wrong LAD 2 tail with the checksum recomputed. Other refusals (0x24 tail, layout) are not
            // observed and keep STS 0x10.
            if (problems.Any(p => p.Contains("program checksum") || (p.Contains("LAD") && p.Contains("tail"))))
            {
                _host.Data.SetWord(2, BenchFiles.TypeS, 1, 0, (ushort)(S21 | 0x2000));
                _host.Data.SetWord(2, BenchFiles.TypeS, 6, 0, 0x0012);
                Note("major fault 0x0012 (ladder program error) after the refused 0x52, as on the bench");
                return new byte[] { (byte)(PcccHandler.CmdTyped | 0x40), 0xF0, (byte)(tns & 0xFF), (byte)(tns >> 8), 0x0E };
            }
            return PcccHandler.Error(tns, PcccHandler.CmdTyped, 0x10);
        }
        // Commit: rebuild the file set from the new SYS 0, then non-data files to the processor image, data files into
        // the live tables, new scan engine.
        var (add2, rem2) = FileSetChange(_image[(0, 0x02)], st[(0, 0x02)]);
        foreach (var k in rem2)
        {
            if (IsDataType(k.Type)) _host.Data.RemoveFile(k.File, k.Type);
            else _image.Remove(k);
        }
        if (add2.Count > 0 || rem2.Count > 0) Note($"file set rebuilt from SYS 0: +[{Keys(add2)}] -[{Keys(rem2)}]");
        foreach (var (k, b) in st)
        {
            if (IsDataType(k.Type))
            {
                _host.Data.SetSize(k.File, k.Type, b.Length); // exact size from SYS 0 (resize captured for B/N/F)
                _host.Data.TryWrite(k.File, k.Type, 0, 0, b);
            }
            else _image[k] = b;
        }
        _host.ReplaceProgram(program!);
        // The staged S2 image carries snapshot run-time values. The bench
        // zeroes S2:0 flags and S2:4 (bytes 0, 8, 9) right after a download.
        _host.Data.ZeroS2RuntimeAfterDownload();
        SetModeLow(ProgramLow); // the S2 image written by the download holds Run; the processor stays in Program
        _staging = null; _covered = null; Failed = false; Downloads++;
        Note($"download committed ({st.Count} files, program from {tmp}); Remote Program until 0x80 06");
        return Ok(tns);
    }

    /// <summary>
    /// Program-integrity parity at 0x52 (download-spec.md section 10). Ladder files may grow or shrink, but the staged
    /// SYS 0 must be self-consistent the way RSLogix writes it (checksum/FINDINGS.md, Studio500.Ladder.Sys0Image):
    ///   - SYS 0 word 0x2A = CRC-16/ARC (word-swapped) over SYS 0 with 0x2A zeroed, from the seed of the program the
    ///     processor holds now (Sys0Image.DeriveSeed of the current SYS 0; 0x04EC for BENCH_R0), except after a
    ///     Clear Processor Memory: the cleared SYS 0 is the ML1100.RSS template (checksum 0xAA91, seed 0x3D3F),
    ///     and the 5:08 PM ET 24 Nov 2026 bench then accepted a full R4 download (checksum 0xBAD3, seed 0x04EC).
    ///     So when the current SYS 0 is that cleared template, the seed is taken from the incoming SYS 0.
    ///   - every LAD directory tail = CRC of that file's rung headers; the 0x24 tail = CRC of the 0x24 file;
    ///     0x24 words 8 and 10 = image end and 0x2E00 - end; the ladder files are last in memory, back to back.
    /// A bad checksum at 0x52, when the current program still supplies the seed, is refused (major fault 0x0012);
    /// that report shape is emulator-proven against a bench fault capture, not against a post-clear bad download
    /// (UNKNOWN). Static data files keep the no-shrink rule above.
    /// </summary>
    public static List<string> CheckProgramIntegrity(byte[] currentSys0, IReadOnlyDictionary<(int File, int Type), byte[]> staged)
    {
        var p = new List<string>();
        if (!staged.TryGetValue((0, 0x02), out var sys0)) { p.Add("no SYS 0 written"); return p; }
        if (sys0.Length < Sys0Image.ChecksumOffset + 2) { p.Add("SYS 0 too short for the program checksum"); return p; }
        // After a clear the processor holds the default image (seed 0x3D3F). A later full download of a
        // different program (R4 seed 0x04EC) was accepted on the bench, so the cleared seed is not sticky.
        int seed = ClearedProcessorMemory.IsTemplateSys0(currentSys0)
            ? Sys0Image.DeriveSeed(sys0)
            : Sys0Image.DeriveSeed(currentSys0);
        int stored = sys0[Sys0Image.ChecksumOffset] | (sys0[Sys0Image.ChecksumOffset + 1] << 8);
        int want = Sys0Image.ProgramChecksum(sys0, seed);
        if (stored != want) p.Add($"program checksum (SYS 0 word 0x2A) 0x{stored:X4} is wrong: CRC from seed 0x{seed:X4} gives 0x{want:X4}");
        var t24 = staged.GetValueOrDefault((0, 0x24)) ?? Array.Empty<byte>();
        var lads = staged.Where(kv => kv.Key.Type == 0x22).ToDictionary(kv => kv.Key.File, kv => kv.Value);
        try
        {
            foreach (var q in Sys0Image.CheckConsistent(sys0, t24, lads))
                if (!q.StartsWith("program checksum seed", StringComparison.Ordinal)) p.Add(q); // seed rule is the line above
        }
        catch (Exception ex) { p.Add("SYS 0 directory unreadable: " + ex.Message); }
        return p;
    }

    /// <summary>Directory entries (size &gt; 0, not SYS 0) added and removed between two SYS 0 images.</summary>
    public static (List<(int File, int Type)> Added, List<(int File, int Type)> Removed) FileSetChange(byte[] oldSys0, byte[] newSys0)
    {
        HashSet<(int, int)> Set(byte[] s) => BinaryCodec.ParseDirectory(s).Where(e => e.Size > 0 && e.Type != 0x02).Select(e => (e.File, e.Type)).ToHashSet();
        var a = Set(oldSys0); var b = Set(newSys0);
        return (b.Except(a).OrderBy(k => k).ToList(), a.Except(b).OrderBy(k => k).ToList());
    }

    static string Keys(IEnumerable<(int File, int Type)> ks) => string.Join(", ", ks.Select(k => $"file {k.File} type 0x{k.Type:X2}"));

    /// <summary>ENIP List Identity reply in the bench layout (capture b), serial EMU1, socket 127.0.0.1.</summary>
    public static byte[] ListIdentityReply(byte[] hdr, int port)
    {
        var d = new List<byte> { 0x01, 0x00, 0x00, 0x02, (byte)(port >> 8), (byte)port, 127, 0, 0, 1, 0, 0, 0, 0, 0, 0, 0, 0 };
        d.AddRange(new byte[] { 0x01, 0x00, 0x0C, 0x00, 0xB9, 0x00, 0x02, 0x09, 0x04, 0x00 });
        d.AddRange(BitConverter.GetBytes(EmulatorSerial));
        var name = Encoding.ASCII.GetBytes("1763-L16BWA B/9.00");
        d.Add((byte)name.Length); d.AddRange(name); d.Add(0x00);
        var body = new List<byte> { 0x01, 0x00, 0x0C, 0x00, (byte)d.Count, (byte)(d.Count >> 8) };
        body.AddRange(d);
        var pkt = new byte[24 + body.Count];
        pkt[0] = 0x63; pkt[2] = (byte)body.Count; pkt[3] = (byte)(body.Count >> 8);
        Buffer.BlockCopy(hdr, 12, pkt, 12, 8); // sender context
        body.CopyTo(pkt, 24);
        return pkt;
    }
}
