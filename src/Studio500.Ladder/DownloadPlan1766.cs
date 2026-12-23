// Copyright (c) Bartlow Enterprises. All rights reserved.
// 1766 / MicroLogix 1400 download sequence from the owner's 2 Dec 2026 RSLogix 500
// capture (cap1/decode.md). This is not the 1100 DownloadPlan: SYS 0 is type 0x03,
// the length word is at elem 0x28, the first body write is 0x4E bytes at elem 0
// and the rest at elem 0x27, there is no 0x8F and no rewrite of 0x47/0x49.
using Studio500.Core.Plc;

namespace Studio500.Ladder;

public enum Download1766Mode
{
    /// <summary>Match the cap1 pcap: no opening 0x80 01 (PLC was already in Program), end with 0x80 06 Remote Run.</summary>
    Cap1Replay,
    /// <summary>Live bench leave-state: open with 0x80 01 Remote Program, do not send 0x80 06.</summary>
    LeaveProgram,
    /// <summary>Match RSLogix 500 run-to-run download (live3.pcapng): open with 0x80 01 Remote Program, end with 0x80 06 Remote Run.</summary>
    ProgramAndRun,
}

public static partial class DownloadPlan
{
    /// <summary>Shown when no ML1400 Channel 1 address is set. Nothing is sent.</summary>
    public static string NoChannel1AddressMessage =>
        "ML1400 download blocked: no allowed Channel 1 address is set. Add \"ml1400Channel1Ip\": \"<your PLC's own Channel 1 address>\" to "
        + PlcAccessSettings.ResolvePath() + " (the per-user config folder). Nothing was sent.";

    public const int Sys0First1400 = 0x4E;
    public const int Sys0RestElem1400 = 0x27;
    public const int Sys0LengthElem1400 = 0x28;

    /// <summary>Build the 1766 download steps from an image whose SYS 0 is type 0x03.</summary>
    public static List<DownloadStep> Build1766(
        IReadOnlyList<(int File, int Type, string Name, byte[] Bytes)> files,
        Download1766Mode mode = Download1766Mode.Cap1Replay,
        string? allowedChannel1Ip = null)
    {
        // The write lock: the image must keep Channel 1 at the one address set for this user. There is no built-in
        // address. Unset (the shipped default) means blocked.
        var allowed = allowedChannel1Ip ?? PlcAccessSettings.Ml1400Channel1Ip;
        if (allowed is null || !PlcAccessSettings.TryParseIpv4(allowed, out var ao))
            throw new InvalidDataException(NoChannel1AddressMessage);
        var sys0 = Find(files, 0, 0x03) ?? throw new InvalidDataException("image has no SYS 0 (file 0 type 0x03)");
        var t24 = Find(files, 0, 0x24) ?? throw new InvalidDataException("image has no type 0x24 file");
        var t47 = Find(files, 0, 0x47) ?? throw new InvalidDataException("image has no type 0x47 file 0");
        var t49 = Find(files, 1, 0x49) ?? throw new InvalidDataException("image has no type 0x49 file 1");
        var t47b = Find(files, 2, 0x47) ?? throw new InvalidDataException("image has no type 0x47 file 2 (cap1)");
        if (files[0].File != 0 || files[0].Type != 0x03)
            throw new InvalidDataException("SYS 0 type 0x03 must be the first file of the 1766 image");
        if (sys0.Bytes.Length < Sys0First1400) throw new InvalidDataException("1400 SYS 0 shorter than the first 0x4E-byte write");
        if (t24.Bytes.Length < 8) throw new InvalidDataException("type 0x24 too short for typ63 data");
        if (!Channel1ContainsIp(t49.Bytes, ao[0], ao[1], ao[2], ao[3]))
            throw new InvalidDataException($"type 0x49 does not contain the allowed Channel 1 address {allowed} (word-swapped)");
        if (Channel1ContainsIp(t49.Bytes, 192, 0, 2, 250)
            || Channel1ContainsIp(t49.Bytes, 192, 0, 2, 70)
            || Channel1ContainsIp(t49.Bytes, 192, 0, 2, 71))
            throw new InvalidDataException("type 0x49 contains a forbidden Channel 1 IP");

        var s = new List<DownloadStep>();
        void Add(DownloadStepKind k, string label, byte[] req, byte[]? expect = null)
            => s.Add(new DownloadStep(s.Count, k, label, req, expect));

        if (mode is Download1766Mode.LeaveProgram or Download1766Mode.ProgramAndRun)
            Add(DownloadStepKind.ModeProgram, "0x80 01 change mode: Remote Program",
                PcccCommands.ModeChange(0, PcccCommands.OperandProgram));
        Add(DownloadStepKind.ExecList, "0x88 execute command list (AA type 0x63 + FNC 0x56)",
            PcccCommands.ExecList(0, t24.Bytes.AsSpan(2, 6)));
        Add(DownloadStepKind.GetEdit, "0x11 get edit resource", PcccCommands.GetEdit(0));
        int len = sys0.Bytes.Length;
        Add(DownloadStepKind.Write, "SYS0 type 0x03 elem 0x28 <- SYS0 length",
            PcccCommands.TypedWrite(0, 0, 0x03, Sys0LengthElem1400, 0,
                new byte[] { (byte)(len & 0xFF), (byte)(len >> 8) }));
        Add(DownloadStepKind.Write, "SYS0 bytes 0x00-0x4D",
            PcccCommands.TypedWrite(0, 0, 0x03, 0, 0, sys0.Bytes.AsSpan(0, Sys0First1400)));
        for (int off = Sys0First1400; off < len; off += Chunk)
        {
            int n = Math.Min(Chunk, len - off);
            Add(DownloadStepKind.Write, $"SYS0 bytes 0x{off:X2}-0x{off + n - 1:X2}",
                PcccCommands.TypedWrite(0, 0, 0x03, Sys0RestElem1400, (off - Sys0First1400) / 2, sys0.Bytes.AsSpan(off, n)));
        }
        foreach (var f in files.Skip(1))
        {
            if (f.Type is 0x48 or 0x4A || f.Bytes.Length == 0) continue;
            AddFileWrites(s, f, f.Bytes.Length, "");
        }
        Add(DownloadStepKind.DownloadDone, "0x52 download completed", PcccCommands.DownloadDone(0));
        // cap1: each channel file is read back 2 bytes short, then type 0x48 elem 4. No rewrite, no 0x8F.
        // Expect is left null: the cap1 post-0x52 reads already differed from the just-written T47/T49
        // in live/status bytes (T47[28], T49[127]); Channel 1 IP is checked after the plan, not here.
        AddReadsNoExpect(s, t47, t47.Bytes.Length - 2);
        AddReadsNoExpect(s, t49, t49.Bytes.Length - 2);
        AddReadsNoExpect(s, t47b, t47b.Bytes.Length - 2);
        Add(DownloadStepKind.ReadInfo, "read type 0x48 elem 4 (2 B)",
            PcccCommands.TypedRead(0, 2, 0, 0x48, 4, 0));
        Add(DownloadStepKind.ReturnEdit, "0x12 return edit resource", PcccCommands.ReturnEdit(0));
        if (mode is Download1766Mode.Cap1Replay or Download1766Mode.ProgramAndRun)
            Add(DownloadStepKind.ModeRun, "0x80 06 change mode: Remote Run",
                PcccCommands.ModeChange(0, PcccCommands.OperandRun));
        return s;
    }

    /// <summary>Load a 1400 upload-format folder, SYS 0 type 0x03 first, then directory order. Size-0 and File=-1 entries and types 0x48/0x4A are left out.</summary>

    static void AddReadsNoExpect(List<DownloadStep> s, (int File, int Type, string Name, byte[] Bytes) f, int count)
    {
        for (int off = 0; off < count; off += Chunk)
        {
            int n = Math.Min(Chunk, count - off);
            s.Add(new DownloadStep(s.Count, DownloadStepKind.ReadCheck,
                $"read back {f.Name} bytes {off}-{off + n - 1}",
                PcccCommands.TypedRead(0, (byte)n, f.File, f.Type, 0, off / 2)));
        }
    }

    public static List<(int File, int Type, string Name, byte[] Bytes)> LoadFolderInDirectoryOrder1400(string dir)
    {
        var names = Directory.GetFiles(dir).Select(Path.GetFileName).Cast<string>().ToList();
        string Name(int file, int type) => names.FirstOrDefault(n =>
                n.StartsWith($"file{file:00}_type{type:X2}", StringComparison.OrdinalIgnoreCase)
                || n.StartsWith($"file{file:00}_type{type:x2}", StringComparison.OrdinalIgnoreCase))
            ?? throw new FileNotFoundException($"file{file:00}_type{type:X2}_*.bin not in {dir}");
        var sysName = Name(0, 0x03);
        var sys0 = File.ReadAllBytes(Path.Combine(dir, sysName));
        if (!Sys0Directory.Is1400(sys0)) throw new InvalidDataException($"{sysName} is not a 1400 SYS 0");
        var list = new List<(int, int, string, byte[])> { (0, 0x03, sysName, sys0) };
        foreach (var e in Sys0Directory.Parse1400(sys0))
        {
            if (e.Size <= 0 || e.File < 0 || e.Type == Sys0Directory.Type1400) continue;
            if (e.Type is 0x48 or 0x4A) continue;
            var n = Name(e.File, e.Type);
            var b = File.ReadAllBytes(Path.Combine(dir, n));
            if (b.Length != e.Size) throw new InvalidDataException($"{n} is {b.Length} B but SYS 0 lists {e.Size} B");
            list.Add((e.File, e.Type, n, b));
        }
        return list;
    }
}
