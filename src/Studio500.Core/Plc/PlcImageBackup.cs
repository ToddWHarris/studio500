// Copyright (c) Bartlow Enterprises. All rights reserved.
// Read-only 0xA2 upload of SYS 0 and every directory file, saved under a
// timestamped folder. Required before the first Download or online edit in a
// session. Reads are not written to the write log.
// SYS 0 type is probed: type 0x03 (MicroLogix 1400, live capture 2 Dec 2026 at
// the bench PLC) first, then type 0x02 (MicroLogix 1100). Directory parse and
// file numbers come from Sys0Directory. Types without a proven file number are
// logged and not read (no invented file numbers).
using System.Linq;
using System.Text;

namespace Studio500.Core.Plc;

public sealed record PlcBackupResult(string Directory, int Files, int Reads, string Note);

public static class PlcImageBackup
{
    const int Sys0Type1100 = Sys0Directory.Type1100;
    const int Sys0Type1400 = Sys0Directory.Type1400;
    const int Sys0SizeWord = 0x2F;
    const int Chunk = 0x50;

    public static string DefaultRoot()
    {
        var env = Studio500.Core.LegacyNames.GetEnv("STUDIO500_BACKUP_DIR");
        if (!string.IsNullOrWhiteSpace(env)) return env;
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (!string.IsNullOrWhiteSpace(home))
        {
            var bartlow = Path.Combine(home, "Bartlow", "studio500-backups");
            // Backups are kept forever: an install made before the rename keeps using its existing backup folder.
            var legacy = Path.Combine(home, "Bartlow", Studio500.Core.LegacyNames.BackupsFolder);
            if (!Directory.Exists(bartlow) && Directory.Exists(legacy)) return legacy;
            if (Directory.Exists(Path.Combine(home, "Bartlow")) || Directory.Exists(bartlow))
                return bartlow;
        }
        return Path.Combine(Path.GetTempPath(), "studio500-backups");
    }

    /// <param name="phase">Upload popup status line (RsLogixProgressText "Reading in ..." per SYS 0 section).</param>
    /// <param name="progress">Bytes read so far / total bytes in the directory.</param>
    /// <param name="ct">Cancel between reads. Upload is read-only (0xA2 only), so stopping leaves the PLC unchanged; the
    /// partial backup folder is deleted.</param>
    public static PlcBackupResult Run(string host, int port = EnipPcccClient.DefaultPort, string? root = null,
        Action<string>? phase = null, Action<long, long>? progress = null, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(host) || host is "0.0.0.0" or "::" or "[::]")
            throw new InvalidOperationException("PLC address must be a specific host, not 0.0.0.0.");
        var stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss");
        var dir = Path.Combine(root ?? DefaultRoot(), stamp + "-" + host.Replace(':', '-'));
        Directory.CreateDirectory(dir);
        try { return RunInto(dir, host, port, phase, progress, ct); }
        catch (OperationCanceledException) { try { Directory.Delete(dir, true); } catch { } throw; }
    }

    static PlcBackupResult RunInto(string dir, string host, int port, Action<string>? phase, Action<long, long>? progress, CancellationToken ct)
    {
        using var c = EnipPcccClient.Connect(host, port);
        phase?.Invoke(RsLogixProgressText.ReadDirectory);
        var (sysType, sys0, probeReads) = ReadSys0(c);
        ct.ThrowIfCancellationRequested();
        File.WriteAllBytes(Path.Combine(dir, $"file00_type{sysType:x2}_sys.bin"), sys0);
        var entries = sysType == Sys0Type1400 ? Sys0Directory.Parse1400(sys0) : Sys0Directory.Parse1100BackupStyle(sys0);
        int reads = probeReads;
        int files = 1;
        var log = new StringBuilder();
        log.AppendLine("host=" + host + " port=" + port);
        log.AppendLine("SYS0 type=0x" + sysType.ToString("X2") + " size=" + sys0.Length);
        log.AppendLine("directory entries=" + entries.Count);
        var readable = entries.Where(e => e.Size > 0 && e.File >= 0 && !(e.Type == sysType && e.File == 0) && e.SkipReason is null).ToList();
        long total = sys0.Length + readable.Sum(e => (long)e.Size), done = sys0.Length;
        progress?.Invoke(done, total);
        string? last = RsLogixProgressText.ReadDirectory;
        foreach (var e in entries)
        {
            if (e.Type == sysType && e.File == 0)
            {
                log.AppendLine($"file00_type{sysType:x2}_sys.bin {sys0.Length} bytes");
                continue;
            }
            if (e.Size <= 0) { log.AppendLine($"skip type=0x{e.Type:X2} size=0"); continue; }
            if (e.SkipReason is string why)
            {
                log.AppendLine($"skip type=0x{e.Type:X2} size={e.Size}: {why}");
                continue;
            }
            ct.ThrowIfCancellationRequested();
            var ph = RsLogixProgressText.Read(RsLogixProgressText.SectionOf(e.Type));
            if (ph != last) { last = ph; phase?.Invoke(ph); }
            var data = ReadFile(c, e.File, e.Type, e.Size, elementIsWordOffset: false /* 1400 cap1 upload: elem 0, sub = word offset; 1100 same */);
            done += e.Size; progress?.Invoke(done, total);
            var name = $"file{e.File:00}_type{e.Type:x2}_{e.Name}.bin";
            File.WriteAllBytes(Path.Combine(dir, name), data);
            reads += Chunks(e.Size);
            files++;
            log.AppendLine(name + " " + data.Length + " bytes" + (data.Length == e.Size ? "" : " (requested " + e.Size + ")"));
        }
        File.WriteAllText(Path.Combine(dir, "BACKUP.md"),
            "# Read-only upload backup\n\n" + log + "\nReads are PCCC 0xA2 only. No writes were sent.\n");
        return new PlcBackupResult(dir, files, reads, "Saved " + files + " files from " + host + " to " + dir);
    }

    /// <summary>Read-only 0xA2 of type 0x47 and 0x49 (and SYS 0 for sizes). No writes. Logs the access.</summary>
    public static (byte[] T47, byte[] T49, string LogLine) ReadChannelFiles(string host, int port = EnipPcccClient.DefaultPort, string? logPath = null)
    {
        if (string.IsNullOrWhiteSpace(host) || host is "0.0.0.0" or "::" or "[::]")
            throw new InvalidOperationException("PLC address must be a specific host, not 0.0.0.0.");
        using var c = EnipPcccClient.Connect(host, port);
        var (sysType, sys0, _) = ReadSys0(c);
        var entries = sysType == Sys0Type1400 ? Sys0Directory.Parse1400(sys0) : Sys0Directory.Parse1100BackupStyle(sys0);
        var e47 = entries.FirstOrDefault(e => e.Type == 0x47 && e.Size > 0 && e.File >= 0 && e.SkipReason is null)
            ?? throw new InvalidDataException("SYS 0 has no type 0x47 (channel 0 config) with a proven file number");
        var e49 = entries.FirstOrDefault(e => e.Type == 0x49 && e.Size > 0 && e.File >= 0 && e.SkipReason is null)
            ?? throw new InvalidDataException("SYS 0 has no type 0x49 (channel 1 config) with a proven file number");
        var t47 = ReadFile(c, e47.File, e47.Type, e47.Size, elementIsWordOffset: false /* 1400 cap1 upload: elem 0, sub = word offset; 1100 same */);
        var t49 = ReadFile(c, e49.File, e49.Type, e49.Size, elementIsWordOffset: false /* 1400 cap1 upload: elem 0, sub = word offset; 1100 same */);
        var line = DateTime.Now.ToString("yyyy-MM-dd h:mm:ss tt") + " ET READ host=" + host + ":" + port
            + " PCCC 0xA2 channel files 0x47 " + t47.Length + " B and 0x49 " + t49.Length + " B. No writes were sent.";
        var path = logPath ?? Path.Combine(DefaultRoot(), FileNameIfAny());
        try
        {
            var dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrWhiteSpace(dir)) Directory.CreateDirectory(dir);
            File.AppendAllText(path, line + Environment.NewLine);
        }
        catch { /* log is best-effort */ }
        return (t47, t49, line);
    }

    /// <summary>Probe SYS 0 type (0x03 then 0x02) and read the whole file. Used by tests with a captured SYS 0 only through Sys0Directory.</summary>
    static (int Type, byte[] Data, int Reads) ReadSys0(EnipPcccClient c)
    {
        var first03 = TryA2(c, 0, Sys0Type1400, 0, 0, Chunk);
        if (first03 is { Length: > 0 })
        {
            // Cap1 upload (decode.md, frames 6701-6711): 2-byte size at elem 52 sub 0
            // (directory self-size at +0x68), then the whole file at elem 0, sub = word offset,
            // last chunk exact. Run-1 elem=word-offset addressing returns STS 0x10 at offset 320
            // of the 392-byte cap1 SYS 0, so do not use that style for the remainder.
            int want = 0;
            var sizew = TryA2(c, 0, Sys0Type1400, 52, 0, 2);
            if (sizew is { Length: >= 2 })
                want = sizew[0] | (sizew[1] << 8);
            if (want is < 0x70 or > 0x2000)
            {
                var grown = Grow1400Sys0(c, first03);
                want = Sys0Directory.Is1400(grown)
                    ? grown[Sys0Directory.EntryStart1400 + 2] | (grown[Sys0Directory.EntryStart1400 + 3] << 8)
                    : grown.Length;
                if (want is >= 0x70 and <= 0x2000 && grown.Length >= want)
                    return (Sys0Type1400, grown.AsSpan(0, want).ToArray(), 1 + Chunks(Math.Max(0, want - first03.Length)));
            }
            if (want is < 0x70 or > 0x2000)
                throw new InvalidDataException("1400 SYS 0 size word is implausible: " + want);
            var sys0 = ReadFile(c, 0, Sys0Type1400, want, elementIsWordOffset: false);
            return (Sys0Type1400, sys0, 1 + 1 + Chunks(want));
        }
        var probe = c.ReadA2(0, Sys0Type1100, Sys0SizeWord, 0, 2);
        int sys0Size = probe.Length >= 2 ? probe[0] | (probe[1] << 8) : 0;
        if (sys0Size is <= 0 or > 0x2000)
            throw new InvalidDataException("implausible SYS0 size " + sys0Size);
        var data = ReadFile(c, 0, Sys0Type1100, sys0Size, elementIsWordOffset: false);
        return (Sys0Type1100, data, 1 + Chunks(sys0Size));
    }

    /// <summary>1400 SYS 0 has no proven size word at element 0x2F (that word was 0 on the 2 Dec 2026 unit). Read chunks until the directory self-size at +0x68 is reached, or STS 0x10.</summary>
    static byte[] Grow1400Sys0(EnipPcccClient c, byte[] already)
    {
        var buf = already.ToList();
        while (buf.Count < 0x2000)
        {
            int? want = null;
            if (Sys0Directory.Is1400(buf.ToArray()))
            {
                // Directory self-size at +0x68 (entry 0 size). Cap1 SYS 0 is 392; run-1 as-found was 562.
                want = buf[Sys0Directory.EntryStart1400 + 2] | (buf[Sys0Directory.EntryStart1400 + 3] << 8);
                if (want is > 0 and <= 0x2000 && buf.Count >= want) return buf.Take(want.Value).ToArray();
            }
            int offset = buf.Count;
            // Do not request 80 bytes past the end: on this 1400 that returns STS 0x10 (cap1 392-byte
            // SYS 0 stopped at 320 with an 80-byte request; run-1 then finished 562 as a short remainder).
            int n = Math.Min(Chunk, 0x2000 - offset);
            if (want is > 0 and <= 0x2000) n = Math.Min(n, want.Value - offset);
            if (n <= 0) break;
            // Run-1 used elem = word offset, sub 0 (worked on the 562-byte as-found SYS 0).
            // Cap1 upload used elem 0, sub = word offset, and that is what read the 392-byte
            // post-download SYS 0. On this unit the run-1 style now returns STS 0x10 at offset 320
            // of the 392-byte file; fall back to the cap1 style for the remainder.
            var chunk = TryA2(c, 0, Sys0Type1400, offset / 2, 0, (byte)n);
            if (chunk is null || chunk.Length == 0)
                chunk = TryA2(c, 0, Sys0Type1400, 0, offset / 2, (byte)n);
            if (chunk is null || chunk.Length == 0)
            {
                if (want is int w && w <= buf.Count) return buf.Take(w).ToArray();
                throw new InvalidDataException("1400 SYS 0 read stopped at " + buf.Count + " bytes before a directory self-size was reached (tried elem=word-offset and elem-0/sub=word-offset)");
            }
            buf.AddRange(chunk);
        }
        throw new InvalidDataException("1400 SYS 0 exceeded 0x2000 bytes");
    }

    static byte[]? TryA2(EnipPcccClient c, int file, int type, int elem, int sub, byte size)
    {
        try { return c.ReadA2(file, type, elem, sub, size); }
        catch (InvalidDataException ex) when (ex.Message.Contains("STS 0x10", StringComparison.Ordinal))
        {
            return null;
        }
    }

    static string FileNameIfAny() => "studio500-plc-writes.log";

    static int Chunks(int size) => (size + Chunk - 1) / Chunk;

    // 1100 capture-i and 1400 cap1 upload (2 Dec 2026): element 0, sub = word offset.
    // Run-1 also used element = word offset, sub 0 on the as-found 1400 image, but that style
    // returns STS 0x10 at offset 320 of the 392-byte cap1 SYS 0. Use the cap1 upload style.
    static byte[] ReadFile(EnipPcccClient c, int file, int type, int size, bool elementIsWordOffset)
    {
        var buf = new byte[size];
        int offset = 0;
        while (offset < size)
        {
            int n = Math.Min(Chunk, size - offset);
            int elem = elementIsWordOffset ? offset / 2 : 0;
            int sub = elementIsWordOffset ? 0 : offset / 2;
            var chunk = c.ReadA2(file, type, elem, sub, (byte)n);
            if (chunk.Length < n) Array.Resize(ref buf, offset + chunk.Length);
            Buffer.BlockCopy(chunk, 0, buf, offset, Math.Min(chunk.Length, buf.Length - offset));
            offset += n;
        }
        return buf;
    }
}
