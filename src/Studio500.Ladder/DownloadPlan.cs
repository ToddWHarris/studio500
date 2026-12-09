// Copyright (c) Bartlow Enterprises. All rights reserved.
// The capture-i download sequence (20261122-i-rslogix-download-bench-r0.pcapng, frames 23-199),
// rebuilt from a file image. Each rule is what RSLogix 500 did in that capture. The self-test
// rebuilds that capture's requests, TNS-zeroed, byte for byte.
// Channel config files 0x47 and 0x49 are rewritten from the image after 0x52, unchanged
// unless a later capture proves a changed-channel download. Never change the bench Channel 1 IP.
using System.Security.Cryptography;
using Studio500.Core.Plc;

namespace Studio500.Ladder;

public static partial class DownloadPlan
{
    public const int Chunk = 0x50;

    public static List<DownloadStep> Build(DownloadImage image)
        => Build(image.Files.Select(f => (f.File, f.Type, f.Name, f.Bytes)).ToList());

    public static List<DownloadStep> Build(IReadOnlyList<(int File, int Type, string Name, byte[] Bytes)> files)
    {
        var sys0 = Find(files, 0, 0x02) ?? throw new InvalidDataException("image has no SYS 0 (file 0 type 0x02)");
        var t24 = Find(files, 0, 0x24) ?? throw new InvalidDataException("image has no type 0x24 file");
        var t47 = Find(files, 0, 0x47) ?? throw new InvalidDataException("image has no type 0x47 (channel 0 config)");
        var t49 = Find(files, 1, 0x49) ?? throw new InvalidDataException("image has no type 0x49 (channel 1 config)");
        if (!ReferenceEquals(files[0].Bytes, sys0.Bytes) && (files[0].File != 0 || files[0].Type != 0x02))
            throw new InvalidDataException("SYS 0 must be the first file of the image");
        if (sys0.Bytes.Length < 0x44 + 2) throw new InvalidDataException("SYS 0 too short");
        if (t24.Bytes.Length < 8) throw new InvalidDataException("type 0x24 too short");

        var s = new List<DownloadStep>();
        void Add(DownloadStepKind k, string label, byte[] req, byte[]? expect = null)
            => s.Add(new DownloadStep(s.Count, k, label, req, expect));

        Add(DownloadStepKind.ModeProgram, "0x80 01 change mode: Remote Program",
            PcccCommands.ModeChange(0, PcccCommands.OperandProgram));
        Add(DownloadStepKind.ExecList, "0x88 execute command list (AA type 0x63 + FNC 0x56)",
            PcccCommands.ExecList(0, t24.Bytes.AsSpan(2, 6)));
        Add(DownloadStepKind.GetEdit, "0x11 get edit resource", PcccCommands.GetEdit(0));
        int len = sys0.Bytes.Length;
        Add(DownloadStepKind.Write, "SYS0 elem 0x23 <- SYS0 length",
            PcccCommands.TypedWrite(0, 0, 0x02, 0x23, 0, new byte[] { (byte)(len & 0xFF), (byte)(len >> 8) }));
        Add(DownloadStepKind.Write, "SYS0 bytes 0x00-0x43",
            PcccCommands.TypedWrite(0, 0, 0x02, 0, 0, sys0.Bytes.AsSpan(0, 0x44)));
        for (int off = 0x44; off < len; off += Chunk)
        {
            int n = Math.Min(Chunk, len - off);
            Add(DownloadStepKind.Write, $"SYS0 bytes 0x{off:X2}-0x{off + n - 1:X2}",
                PcccCommands.TypedWrite(0, 0, 0x02, 0x22, (off - 0x44) / 2, sys0.Bytes.AsSpan(off, n)));
        }
        foreach (var f in files.Skip(1))
        {
            if (f.Type is 0x48 or 0x4A) continue;
            AddFileWrites(s, f, f.Bytes.Length, "");
        }
        Add(DownloadStepKind.DownloadDone, "0x52 download completed", PcccCommands.DownloadDone(0));
        AddReads(s, t47, t47.Bytes.Length - 2);
        AddReads(s, t49, t49.Bytes.Length - 2);
        Add(DownloadStepKind.ReadInfo, "read type 0x48 elem 4 (2 B)",
            PcccCommands.TypedRead(0, 2, 0, 0x48, 4, 0));
        AddFileWrites(s, t47, t47.Bytes.Length - 2, " (2nd write)");
        AddFileWrites(s, t49, t49.Bytes.Length, " (2nd write)");
        Add(DownloadStepKind.ApplyPort, "0x8F apply port configuration (00 00 00)", PcccCommands.ApplyPort(0));
        Add(DownloadStepKind.ReturnEdit, "0x12 return edit resource", PcccCommands.ReturnEdit(0));
        Add(DownloadStepKind.ModeRun, "0x80 06 change mode: Remote Run",
            PcccCommands.ModeChange(0, PcccCommands.OperandRun));
        return s;
    }

    static void AddFileWrites(List<DownloadStep> s, (int File, int Type, string Name, byte[] Bytes) f, int count, string suffix)
    {
        for (int off = 0; off < count; off += Chunk)
        {
            int n = Math.Min(Chunk, count - off);
            s.Add(new DownloadStep(s.Count, DownloadStepKind.Write,
                $"{f.Name} file {f.File} type 0x{f.Type:X2} bytes {off}-{off + n - 1}{suffix}",
                PcccCommands.TypedWrite(0, f.File, f.Type, 0, off / 2, f.Bytes.AsSpan(off, n))));
        }
    }

    static void AddReads(List<DownloadStep> s, (int File, int Type, string Name, byte[] Bytes) f, int count)
    {
        for (int off = 0; off < count; off += Chunk)
        {
            int n = Math.Min(Chunk, count - off);
            s.Add(new DownloadStep(s.Count, DownloadStepKind.ReadCheck,
                $"read back {f.Name} bytes {off}-{off + n - 1}",
                PcccCommands.TypedRead(0, (byte)n, f.File, f.Type, 0, off / 2),
                f.Bytes.AsSpan(off, n).ToArray()));
        }
    }

    public static (int File, int Type, string Name, byte[] Bytes)? Find(
        IReadOnlyList<(int File, int Type, string Name, byte[] Bytes)> files, int file, int type)
    {
        foreach (var f in files)
            if (f.File == file && f.Type == type) return f;
        return null;
    }

    /// <summary>Confirm token: first 12 hex of SHA-256 over every planned request (TNS zeroed), lowercase.</summary>
    public static string Token(IEnumerable<DownloadStep> steps)
    {
        using var sha = SHA256.Create();
        foreach (var st in steps)
        {
            var k = System.Text.Encoding.ASCII.GetBytes(RequestKey(st.Request) + "\n");
            sha.TransformBlock(k, 0, k.Length, null, 0);
        }
        sha.TransformFinalBlock(Array.Empty<byte>(), 0, 0);
        return Convert.ToHexString(sha.Hash!)[..12].ToLowerInvariant();
    }

    public static string RequestKey(byte[] req)
    {
        var c = (byte[])req.Clone();
        if (c.Length >= 4) { c[2] = 0; c[3] = 0; }
        return Convert.ToHexString(c).ToLowerInvariant();
    }

    /// <summary>Load an upload-format folder as an image, SYS 0 first, then directory order. Empty entries and types 0x48/0x4A are left out (capture i).</summary>
    public static List<(int File, int Type, string Name, byte[] Bytes)> LoadFolderInDirectoryOrder(string dir)
    {
        var names = Directory.GetFiles(dir).Select(Path.GetFileName).Cast<string>().ToList();
        string Name(int file, int type) => names.FirstOrDefault(n =>
                n.StartsWith($"file{file:00}_type{type:X2}", StringComparison.OrdinalIgnoreCase)
                || n.StartsWith($"file{file:00}_type{type:x2}", StringComparison.OrdinalIgnoreCase))
            ?? throw new FileNotFoundException($"file{file:00}_type{type:X2}_*.bin not in {dir}");
        var sysName = Name(0, 0x02);
        var sys0 = File.ReadAllBytes(Path.Combine(dir, sysName));
        var list = new List<(int, int, string, byte[])> { (0, 0x02, sysName, sys0) };
        foreach (var e in BinaryCodec.ParseDirectory(sys0))
        {
            if (e.Size <= 0 || e.File < 0 || e.Type == 0x02) continue;
            if (e.Type is 0x48 or 0x4A) continue;
            var n = Name(e.File, e.Type);
            var b = File.ReadAllBytes(Path.Combine(dir, n));
            if (b.Length != e.Size) throw new InvalidDataException($"{n} is {b.Length} B but SYS 0 lists {e.Size} B");
            list.Add((e.File, e.Type, n, b));
        }
        return list;
    }

    /// <summary>True when type 0x49 contains the word-swapped IPv4 address (capture-i / download-spec: bench is 00 c0 fa 02 = the bench PLC).</summary>
    public static bool Channel1ContainsIp(ReadOnlySpan<byte> t49, byte a, byte b, byte c, byte d)
    {
        // Word-swapped network order, as documented for the bench image.
        byte[] pat = [b, a, d, c];
        for (int i = 0; i + 4 <= t49.Length; i++)
            if (t49.Slice(i, 4).SequenceEqual(pat)) return true;
        return false;
    }
}
