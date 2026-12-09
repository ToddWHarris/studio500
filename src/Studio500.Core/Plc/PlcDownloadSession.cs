// Copyright (c) Bartlow Enterprises. All rights reserved.
// Sends the capture-i download sequence (20261122-i-rslogix-download-bench-r0.pcapng,
// frames 23-199). Layouts are from that capture and 1770-6.5.16. This type does
// not invent commands. The caller must already have passed CanSend, a confirm
// dialog, Verify, a backup, and DownloadPlan.Build.
using System.Net;

namespace Studio500.Core.Plc;

public enum DownloadStepKind
{
    ModeProgram, ExecList, GetEdit, Write, DownloadDone, ReadCheck, ReadInfo, ApplyPort, ReturnEdit, ModeRun
}

/// <summary>RSLogix 500 12.00 progress-popup strings, verbatim from the RSLGX500.dll string table (lang 0x0409; box copy
/// rslogix-strings/RSLGX500.dll, SHA256 BE01A25A...F213; docs/rslogix-download-phase-strings.md, the team 4:49-4:51 PM).
/// Only "Writing Data Tables" (ID 10187) and the title "Downloading Processor Image" (10173) are screen-captured
/// (bench/captures/screens/20261124-1635-download-progress.png); "Writing Channel Configuration" was also seen
/// on the bench as a progress box (bench/download-spec.md, 11/23 resize runs). RSLogix's runtime order is
/// UNKNOWN: the string-ID order is not a trace. Logic picks the string that names what each of its own steps writes or
/// reads, by SYS 0 directory section (download-spec.md: sec 0 SYS 0, sec 1 program files 0x24/0x22, sec 2 channel
/// config 0x47/0x49, sec 3 0x60/0x69/0x61/0x6C, sec 4 data 0x82-0x91, sec 5 force 0xA1/0xA2, sec 7 function 0xE0-0xEC).</summary>
public static class RsLogixProgressText
{
    public const string DownloadTitle = "Downloading Processor Image";            // 10173, captured
    public const string UploadTitle = "Uploading Processor Image";                // 10172
    public const string SettingProgram = "Setting Operating Mode to Program";     // 10176
    public const string SoleAccess = "Getting Sole Access with Processor";        // 10177
    public const string EditResource = "Getting Edit Resource From Processor";    // 10178
    public const string ReadDirectory = "Reading in Directory Image";             // 10179
    public const string ReadExecutable = "Reading in Executable Files";           // 10180
    public const string ReadChannel = "Reading in Channel Configuration";         // 10181
    public const string ReadIo = "Reading in I/O Information";                    // 10182
    public const string ReadData = "Reading in Data Tables";                      // 10183
    public const string ReadInternal = "Reading in Internal Files";               // 10184
    public const string WriteDirectory = "Writing Directory Image";               // 10185
    public const string WriteExecutable = "Writing Executable Files";             // 10186
    public const string WriteData = "Writing Data Tables";                        // 10187, captured
    public const string WriteChannel = "Writing Channel Configuration";           // 10188, seen on the bench 11/23
    public const string WriteIo = "Writing I/O Information";                      // 10189
    public const string WriteInternal = "Writing Internal Files";                 // 10190
    public const string Completed = "Operation Completed !";                      // 10191
    public const string WriteFunction = "Writing Function Files";                 // 10555, block 660 (UNCONFIRMED on ML1100)
    public const string ReadFunction = "Reading in Function Files";               // 10553, block 660 (UNCONFIRMED on ML1100)
    public static readonly string[] Captured = { DownloadTitle, WriteData, WriteChannel };

    public enum Section { Directory, Executable, Channel, Io, Data, Internal, Function }

    /// <summary>SYS 0 directory section of a file type (download-spec.md "sec" table).</summary>
    public static Section SectionOf(int type) => type switch
    {
        0x02 => Section.Directory,
        0x24 or 0x22 => Section.Executable,
        0x47 or 0x48 or 0x49 or 0x4A => Section.Channel,
        0x60 or 0x61 or 0x69 or 0x6C => Section.Io,
        >= 0x82 and <= 0x91 => Section.Data,
        >= 0xE0 and <= 0xEF => Section.Function,
        _ => Section.Internal,   // force files 0xA1/0xA2 and anything else: mapping UNCONFIRMED
    };

    public static string Write(Section s) => s switch
    {
        Section.Directory => WriteDirectory, Section.Executable => WriteExecutable, Section.Channel => WriteChannel,
        Section.Io => WriteIo, Section.Data => WriteData, Section.Function => WriteFunction, _ => WriteInternal,
    };

    public static string Read(Section s) => s switch
    {
        Section.Directory => ReadDirectory, Section.Executable => ReadExecutable, Section.Channel => ReadChannel,
        Section.Io => ReadIo, Section.Data => ReadData, Section.Function => ReadFunction, _ => ReadInternal,
    };

    /// <summary>File type of a typed PCCC request (0F AA write / 0F A2 read: size, file, type; 0xFF escapes a 2-byte
    /// field). Null when the request is not a typed read or write.</summary>
    public static int? TypeOf(byte[] req)
    {
        if (req.Length < 8 || req[0] != 0x0F || req[4] is not (0xAA or 0xA2 or 0xAB)) return null;
        int i = 5;
        i += req[i] == 0xFF ? 3 : 1;       // size
        if (i >= req.Length) return null;
        i += req[i] == 0xFF ? 3 : 1;       // file
        return i < req.Length ? req[i] : null;
    }
}

/// <summary>Status line of the download popup per Logic step (RsLogixProgressText; order is Logic's, RSLogix's UNKNOWN).</summary>
public static class DownloadPhases
{
    public const string WritingDataTables = RsLogixProgressText.WriteData;   // captured
    public static readonly string[] Captured = { WritingDataTables };

    public static string For(DownloadStep st)
    {
        switch (st.Kind)
        {
            case DownloadStepKind.ModeProgram: return RsLogixProgressText.SettingProgram;
            case DownloadStepKind.ExecList: return RsLogixProgressText.SoleAccess;            // 0x88 list: mapping UNCONFIRMED
            case DownloadStepKind.GetEdit: return RsLogixProgressText.EditResource;           // 0x11
            case DownloadStepKind.DownloadDone:                                               // 0x52, then the channel check
            case DownloadStepKind.ReadCheck: case DownloadStepKind.ReadInfo:
            case DownloadStepKind.ApplyPort: return RsLogixProgressText.WriteChannel;         // 0x47/0x49 read-check, rewrite, 0x8F
            case DownloadStepKind.ReturnEdit: case DownloadStepKind.ModeRun: return RsLogixProgressText.Completed;
        }
        return RsLogixProgressText.TypeOf(st.Request) is int t ? RsLogixProgressText.Write(RsLogixProgressText.SectionOf(t)) : RsLogixProgressText.WriteInternal;
    }
}

public sealed record DownloadStep(int Index, DownloadStepKind Kind, string Label, byte[] Request, byte[]? Expect = null);

public sealed record DownloadCompareResult(bool Ok, int ExactFiles, int LiveDiffFiles, List<string> Lines);

public class DownloadAbortException : InvalidOperationException
{
    public DownloadAbortException(string message) : base(message) { }
}

public sealed class PlcDownloadSession
{
    public const uint BenchSerial = 0x73029096;
    public static readonly int[] StaticTypes = { 0x02, 0x24, 0x22, 0x47, 0x49, 0x60, 0x61, 0x69, 0x6C };
    public static readonly byte[] ExecListOk = { 0x02, 0x01, 0x00, 0x01, 0x00 };

    readonly string _host;
    readonly int _port;
    readonly IEnumerable<string>? _roles;
    EnipPcccClient? _c;
    bool _editHeld;
    int _preMode = -1;
    readonly List<string> _log = new();

    public IReadOnlyList<string> Log => _log;

    /// <summary>Real download progress: request bytes acknowledged so far and the total for the Execute part of the plan
    /// (every step before the final 0x80 06). Called after each acknowledged step, so it is monotonic and ends at total.</summary>
    public Action<long, long>? Progress { get; set; }

    /// <summary>Phase text for the progress popup (DownloadPhases.For), raised when it changes.</summary>
    public Action<string>? Phase { get; set; }

    /// <summary>Clear Fault mode: accept a PLC holding major fault 0x0012 (S:1/13 set, Remote Program) and refuse a healthy one.</summary>
    public bool RecoverFault { get; set; }

    /// <summary>Total request bytes Execute sends (steps before the first ModeRun step).</summary>
    public static long ExecuteBytes(IReadOnlyList<DownloadStep> plan)
        => plan.TakeWhile(st => st.Kind != DownloadStepKind.ModeRun).Sum(st => (long)st.Request.Length);
    public int PreMode => _preMode;

    public PlcDownloadSession(string host, int port, IEnumerable<string>? roles)
    {
        _host = host;
        _port = port;
        _roles = roles;
    }

    void Say(string s) => _log.Add(s);

    public void CheckTargetAndIdentity()
    {
        if (!PlcWriteSwitch.CanSend(_host, PlcWriteKind.Download, _roles, null, out var reason))
            throw new DownloadAbortException(reason);
        if (!IPAddress.TryParse(_host, out _))
            throw new DownloadAbortException("host must be an IP address");
        var id = EnipPcccClient.ListIdentity(_host, _port);
        Say($"List Identity: {id.ProductName} vendor {id.Vendor} type 0x{id.DeviceType:X2} product {id.ProductCode} rev {id.RevMajor}.{id.RevMinor} serial {id.Serial:X8}");
        // 1.6.7: the 1400 emulator model is refused cleanly (no 1763 type 0x02 traffic). ParseProductName does not
        // parse "1766-L32BWA EMU UNVERIFIED", so this check uses the product name / serial, not the parsed catalog alone.
        if (ProofLabels.RefuseUnverified1400(id.ProductName, id.Serial) is string no1400)
            throw new DownloadAbortException(no1400);
        // 1.6.6 (decision 2026-11-24 5:19 PM): any ML1100/ML1400 catalog and FRN, and any serial at the bench IP. The
        // sequence is captured on the 1763-L16BWA FRN 9 only; others carry ProofLabels.NotProven in the confirm.
        if (!ProofLabels.IsMicroLogix(ProofLabels.Catalog(id.ProductName)) && !ProofLabels.LooksLike1400(id.ProductName))
            throw new DownloadAbortException($"processor {id.ProductName} refused. " + ProofLabels.NotMicroLogix);
        if (!ProofLabels.IsBenchProcessor(id.ProductName) || id.Serial != BenchSerial)
            Say("NOT BENCH-PROVEN target: " + id.ProductName + $" serial {id.Serial:X8}. " + ProofLabels.NotProven);
        if (PlcWriteSwitch.IsLoopback(_host) && id.Serial == BenchSerial)
            throw new DownloadAbortException("loopback identity used the bench serial; refused");
    }

    public void ConnectAndReadMode()
    {
        _c = EnipPcccClient.Connect(_host, _port);
        var (s21, s26) = ReadMode();
        Say($"Before: S2:1 = 0x{s21:X4}, S2:6 = 0x{s26:X4}");
        if (s26 != 0)
        {
            // Clear Fault (Logic 1.6.3) = the team's bench-proven --recover-fault (download-spec.md section 16.1, 11/23 12:06 ET):
            // only S2:6 = 0x0012 with S:1/13 set in Remote Program; the normal plan with 0x80 01 skipped.
            if (!RecoverFault)
                throw new DownloadAbortException("S2:6 major fault code is not 0; clear the fault first (Comms > Clear Fault)");
            if (PlcFault.CheckRecoverable(s21, s26) is string why) throw new DownloadAbortException(why);
            Say($"RECOVER FAULT: S2:6 = 0x{s26:X4} ({PlcFault.Describe(s26)}); downloading the known-good image, 0x80 01 skipped");
        }
        else if (RecoverFault) throw new DownloadAbortException("Clear Fault: the processor has no major fault (S2:6 = 0); nothing was written");
        _preMode = s21 & 0x1F;
        if (_preMode is not (0x06 or 0x01))
            throw new DownloadAbortException($"processor mode 0x{_preMode:X2} is neither Remote Run (06) nor Remote Program (01)");
    }

    public (int S21, int S26) ReadMode()
    {
        if (_c is null) throw new InvalidOperationException("not connected");
        var w1 = _c.ReadA2(2, 0x84, 1, 0, 2);
        var w6 = _c.ReadA2(2, 0x84, 6, 0, 2);
        int s21 = w1.Length >= 2 ? w1[0] | (w1[1] << 8) : 0;
        int s26 = w6.Length >= 2 ? w6[0] | (w6[1] << 8) : 0;
        return (s21, s26);
    }

    public void Execute(IReadOnlyList<DownloadStep> plan, bool endInRun)
    {
        if (_c is null) throw new InvalidOperationException("not connected");
        if (!PlcWriteSwitch.CanSend(_host, PlcWriteKind.Download, _roles, null, out var reason))
            throw new DownloadAbortException(reason);
        bool refusedAt52 = false;
        long total = ExecuteBytes(plan), done = 0;
        Progress?.Invoke(0, total);
        try
        {
            string? lastPhase = null;
            foreach (var st in plan)
            {
                if (st.Kind == DownloadStepKind.ModeRun) break;
                var ph = DownloadPhases.For(st);
                if (ph != lastPhase) { lastPhase = ph; Phase?.Invoke(ph); }
                if (st.Kind == DownloadStepKind.ModeProgram)
                {
                    if (_preMode == 0x01) Say("Already in Remote Program; 0x80 01 skipped");
                    else { Send(st, "mode"); WaitMode(0x01, TimeSpan.FromSeconds(5)); }
                    done += st.Request.Length; Progress?.Invoke(done, total);
                    continue;
                }
                byte[] rep;
                try { rep = Send(st, KindName(st.Kind)); }
                catch (Exception) when (st.Kind == DownloadStepKind.DownloadDone) { refusedAt52 = true; throw; }
                if (st.Kind == DownloadStepKind.ExecList && !rep.AsSpan(4).SequenceEqual(ExecListOk))
                    throw new DownloadAbortException($"0x88 reply {Convert.ToHexString(rep)} is not the capture-i success (02 01 00 01 00)");
                if (st.Kind == DownloadStepKind.GetEdit) _editHeld = true;
                if (st.Kind == DownloadStepKind.ReturnEdit) _editHeld = false;
                if (st.Kind == DownloadStepKind.ReadCheck && st.Expect is not null && !rep.AsSpan(4).SequenceEqual(st.Expect))
                    throw new DownloadAbortException(st.Label + ": read-back differs from the image");
                if (st.Kind == DownloadStepKind.ReadInfo) Say("  " + st.Label + " = " + Convert.ToHexString(rep.AsSpan(4)));
                done += st.Request.Length; Progress?.Invoke(done, total);
            }
        }
        catch
        {
            SafeAbort(refusedAt52, plan);
            throw;
        }
    }

    public void FinishRun(IReadOnlyList<DownloadStep> plan, bool endInRun)
    {
        if (_c is null) return;
        if (_preMode == 0x06 || endInRun)
        {
            var run = plan.Last(s => s.Kind == DownloadStepKind.ModeRun);
            Send(run, "mode");
            WaitMode(0x06, TimeSpan.FromSeconds(10));
        }
        var (f1, f6) = ReadMode();
        string name = (f1 & 0x1F) == 0x06 ? "Remote Run" : (f1 & 0x1F) == 0x01 ? "Remote Program" : "other";
        Say($"Final: S2:1 = 0x{f1:X4}, S2:6 = 0x{f6:X4} ({name})");
        if (f6 != 0) throw new DownloadAbortException($"S2:6 = 0x{f6:X4} after returning to Run");
    }

    /// <summary>
    /// End of a Studio download, matching the RSLogix 500 prompt order (bench/captures/bench-lad4-20261123.md:30-35,
    /// download-spec.md:633): "Change Back to Run Mode?" is asked only when the download started in Run. returnToRun = Yes sends
    /// the captured 0x80 06; No leaves the processor in Remote Program. FinishRun is kept for the e2e tool (--end-in-run).
    /// </summary>
    public void FinishMode(IReadOnlyList<DownloadStep> plan, bool returnToRun)
    {
        if (_c is null) return;
        if (returnToRun)
        {
            var run = plan.Last(s => s.Kind == DownloadStepKind.ModeRun);
            Send(run, "mode");
            WaitMode(0x06, TimeSpan.FromSeconds(10));
        }
        var (f1, f6) = ReadMode();
        string name = (f1 & 0x1F) == 0x06 ? "Remote Run" : (f1 & 0x1F) == 0x01 ? "Remote Program" : "other";
        Say($"Final: S2:1 = 0x{f1:X4}, S2:6 = 0x{f6:X4} ({name})");
        if (f6 != 0) throw new DownloadAbortException($"S2:6 = 0x{f6:X4} after the download");
    }

    void SafeAbort(bool refusedAt52, IReadOnlyList<DownloadStep> plan)
    {
        try
        {
            if (_c is null) return;
            if (_editHeld)
            {
                try { Send(new DownloadStep(-1, DownloadStepKind.ReturnEdit, "0x12 return edit resource (abort)", PcccCommands.ReturnEdit(0)), "download"); }
                catch (Exception ex) { Say("  0x12 on abort failed: " + ex.Message); }
                _editHeld = false;
            }
            if (refusedAt52)
                Say("The processor refused the image at 0x52. It is left in Remote Program. Run is not attempted.");
        }
        catch (Exception ex) { Say("abort cleanup: " + ex.Message); }
    }

    byte[] Send(DownloadStep st, string kind)
    {
        var req = PcccCommands.WithTns(st.Request, _c!.NextTns());
        bool log = st.Kind is not (DownloadStepKind.ReadCheck or DownloadStepKind.ReadInfo);
        var rep = _c.ExecutePccc(req, kind, st.Label, logWrites: log);
        if (rep.Length < 2 || rep[1] != 0)
            throw new DownloadAbortException(st.Label + " STS 0x" + (rep.Length > 1 ? rep[1].ToString("X2") : "??")
                + (rep.Length > 4 ? " EXT 0x" + Convert.ToHexString(rep.AsSpan(4)) : ""));
        Say("sent " + st.Label);
        return rep;
    }

    void WaitMode(int want, TimeSpan limit)
    {
        var until = DateTime.UtcNow + limit;
        while (DateTime.UtcNow < until)
        {
            var (s21, _) = ReadMode();
            if ((s21 & 0x1F) == want) return;
            Thread.Sleep(200);
        }
        throw new DownloadAbortException($"processor did not enter mode 0x{want:X2} within {limit.TotalSeconds:0} s");
    }

    static string KindName(DownloadStepKind k) => k switch
    {
        DownloadStepKind.ModeProgram or DownloadStepKind.ModeRun => "mode",
        DownloadStepKind.Write => "download-aa",
        _ => "download"
    };

    public void DisposeClient()
    {
        try { _c?.Dispose(); } catch { }
        _c = null;
    }

    /// <summary>Program and config files must match. Data-table and other files may differ in run-time bytes, except T/C PRE and TON CTL bits 8/9 (same rule as PcccDownload).</summary>
    public static DownloadCompareResult Compare(IReadOnlyList<(int File, int Type, string Name, byte[] Bytes)> image, Dictionary<(int File, int Type), byte[]> got)
    {
        var lines = new List<string>(); bool ok = true; int exact = 0, live = 0;
        foreach (var f in image)
        {
            if (!got.TryGetValue((f.File, f.Type), out var b)) { lines.Add("MISSING " + f.Name); ok = false; continue; }
            if (b.Length != f.Bytes.Length) { lines.Add($"SIZE {f.Name}: {b.Length} B vs image {f.Bytes.Length} B"); ok = false; continue; }
            var diffs = Enumerable.Range(0, b.Length).Where(i => b[i] != f.Bytes[i]).ToList();
            if (diffs.Count == 0) { exact++; continue; }
            bool strict = StaticTypes.Contains(f.Type);
            var bad = new List<string>();
            if (f.Type is 0x86 or 0x87)
                foreach (int i in diffs)
                {
                    int elem = i / 6, word = (i % 6) / 2;
                    if (word == 1) bad.Add($"elem {elem} PRE");
                    if (f.Type == 0x86 && word == 0 && i % 2 == 1 && ((b[i] ^ f.Bytes[i]) & 0x03) != 0) bad.Add($"elem {elem} CTL bits 8/9");
                }
            string where = string.Join(",", diffs.Take(12)) + (diffs.Count > 12 ? ",..." : "");
            if (strict || bad.Count > 0) { ok = false; lines.Add($"DIFF {f.Name}: {diffs.Count} B at [{where}] {string.Join("; ", bad.Distinct())}"); }
            else { live++; lines.Add($"live {f.Name}: {diffs.Count} run-time byte(s) at [{where}]"); }
        }
        lines.Insert(0, $"{exact}/{image.Count} files byte-identical; {live} with run-time differences only; {(ok ? "PASS" : "FAIL")}");
        return new DownloadCompareResult(ok, exact, live, lines);
    }

    public static Dictionary<(int File, int Type), byte[]> LoadFolder(string dir)
    {
        var d = new Dictionary<(int, int), byte[]>();
        foreach (var path in Directory.GetFiles(dir, "file*_type*.bin"))
        {
            var n = Path.GetFileName(path);
            // file00_type02_...
            if (n.Length < 14 || !n.StartsWith("file", StringComparison.OrdinalIgnoreCase)) continue;
            if (!int.TryParse(n.AsSpan(4, 2), out int file)) continue;
            int tpos = n.IndexOf("type", StringComparison.OrdinalIgnoreCase);
            if (tpos < 0 || tpos + 6 > n.Length) continue;
            if (!int.TryParse(n.AsSpan(tpos + 4, 2), System.Globalization.NumberStyles.HexNumber, null, out int typ)) continue;
            d[(file, typ)] = File.ReadAllBytes(path);
        }
        return d;
    }
}
