// Copyright (c) Bartlow Enterprises. All rights reserved.
// Complete 1766 / MicroLogix 1400 download image built offline from a LadderProgram plus a base 1766 image
// (either an .RSS COMPILER stream or a 1400 upload folder). Feeds directly into DownloadPlan.Build1766.
// OFFLINE ONLY: nothing here opens a socket, changes a mode, or sends PCCC.
using System.Buffers.Binary;
using Studio500.Core.Plc;
using Studio500.Ladder.Rss;

namespace Studio500.Ladder;

/// <summary>A complete 1766 downloadable file image in SYS 0 directory order (SYS 0 type 0x03 first).</summary>
public sealed class DownloadImage1766
{
    public string BaseSource { get; }
    public string ProgramSource { get; }
    /// <summary>Files in SYS 0 directory order, SYS 0 type 0x03 first.</summary>
    public IReadOnlyList<DownloadImageFile> Files { get; }
    /// <summary>Program checksum word at SYS 0 +0x34.</summary>
    public int ProgramChecksum { get; }
    /// <summary>CRC-16/ARC word-swapped seed derived from the base SYS 0 (origin from scratch is unsolved).</summary>
    public int Seed { get; }
    /// <summary>Data words or ST elements that differ from the base image.</summary>
    public IReadOnlyList<string> DataDifferences { get; }
    /// <summary>Remarks about how the image was built.</summary>
    public IReadOnlyList<string> Notes { get; }

    internal DownloadImage1766(
        string baseSource,
        string programSource,
        List<DownloadImageFile> files,
        int checksum,
        int seed,
        List<string> diffs,
        List<string> notes)
    {
        BaseSource = baseSource;
        ProgramSource = programSource;
        Files = files;
        ProgramChecksum = checksum;
        Seed = seed;
        DataDifferences = diffs;
        Notes = notes;
    }

    public DownloadImageFile? Find(int file, int type) => Files.FirstOrDefault(f => f.File == file && f.Type == type);

    /// <summary>Convert to the tuple list expected by <see cref="DownloadPlan.Build1766"/>.</summary>
    public List<(int File, int Type, string Name, byte[] Bytes)> ToPlanFiles()
        => Files.Select(f => (f.File, f.Type, f.Name, f.Bytes)).ToList();

    /// <summary>Build the 1766 PCCC download plan from this image (offline; nothing is sent).</summary>
    public List<DownloadStep> BuildDownloadPlan(
        Download1766Mode mode = Download1766Mode.ProgramAndRun,
        string? allowedChannel1Ip = null)
        => DownloadPlan.Build1766(ToPlanFiles(), mode, allowedChannel1Ip);
}

public static class DownloadImage1766Builder
{
    /// <summary>Conservative ladder growth limit for allowRungChanges (matches DownloadImageBuilder.MaxLadderGrowth).</summary>
    public const int MaxLadderGrowth = 1024;

    /// <summary>Extract the decompressed COMPILER stream from an .RSS compound file (read-only).</summary>
    public static byte[] ExtractCompilerFromRss(string rssPath)
    {
        var bytes = File.ReadAllBytes(rssPath);
        var cf = new CompoundFile(bytes);
        if (!cf.Streams.TryGetValue("COMPILER/ObjectData", out var raw))
            throw new InvalidDataException($"no COMPILER/ObjectData stream in {rssPath}");
        return RssReader.Unpack(raw, "COMPILER");
    }

    /// <summary>Load all downloadable 1766 files from an .RSS COMPILER stream in SYS 0 directory order (SYS 0 first).</summary>
    public static List<(int File, int Type, string Name, byte[] Bytes)> LoadBaseFromRss(string rssPath)
        => LoadBaseFromCompiler(ExtractCompilerFromRss(rssPath));

    /// <summary>Load all downloadable 1766 files from a decompressed COMPILER buffer in SYS 0 directory order (SYS 0 first).</summary>
    public static List<(int File, int Type, string Name, byte[] Bytes)> LoadBaseFromCompiler(byte[] compiler)
    {
        int off = -1;
        for (int o = 0; o < Math.Min(0x1000, compiler.Length - 0x66 - 12); o++)
        {
            int e = o + Sys0Directory.EntryStart1400;
            int sz = BinaryPrimitives.ReadUInt16LittleEndian(compiler.AsSpan(e + 2));
            int addr = BinaryPrimitives.ReadUInt16LittleEndian(compiler.AsSpan(e + 4));
            if (compiler[e] == 0
                && compiler[e + 1] == Sys0Directory.Type1400
                && sz is >= 0x100 and <= 0x4000
                && addr >= 0x4000
                && compiler[e + 11] == 0x24)
            {
                off = o;
                break;
            }
        }
        if (off < 0) throw new InvalidDataException("no ML1400 SYS 0 (type 0x03) found in COMPILER stream");

        int sysSize = BinaryPrimitives.ReadUInt16LittleEndian(compiler.AsSpan(off + Sys0Directory.EntryStart1400 + 2));
        int sysAddr = BinaryPrimitives.ReadUInt16LittleEndian(compiler.AsSpan(off + Sys0Directory.EntryStart1400 + 4));
        if (off + sysSize > compiler.Length)
            throw new InvalidDataException("SYS 0 extends past end of COMPILER stream");

        var sys0 = compiler.AsSpan(off, sysSize).ToArray();
        var list = new List<(int File, int Type, string Name, byte[] Bytes)>
        {
            (0, Sys0Directory.Type1400, "file00_type03_sys.bin", sys0)
        };

        foreach (var e in Sys0Directory.Parse1400(sys0))
        {
            if (e.Size <= 0 || e.File < 0 || e.Type == Sys0Directory.Type1400) continue;
            if (e.Type is 0x48 or 0x4A) continue;
            int at = off + (e.Addr - sysAddr);
            if (at < 0 || at + e.Size > compiler.Length)
                throw new InvalidDataException($"directory entry file {e.File} type 0x{e.Type:X2} (addr 0x{e.Addr:X4}, {e.Size} B) is outside COMPILER stream");
            string name = $"file{e.File:00}_type{e.Type:x2}_{e.Name}.bin";
            list.Add((e.File, e.Type, name, compiler.AsSpan(at, e.Size).ToArray()));
        }
        return list;
    }

    /// <summary>Build a complete 1766 download image using an .RSS file's COMPILER stream as the base image.</summary>
    public static DownloadImage1766 BuildFromRss(
        LadderProgram program,
        string baseRssPath,
        bool allowRungChanges = false,
        bool useBaseForMissingDataFiles = true,
        int? seedOverride = null)
        => Build(program, LoadBaseFromRss(baseRssPath), Path.GetFullPath(baseRssPath), allowRungChanges, useBaseForMissingDataFiles, seedOverride);

    /// <summary>Build a complete 1766 download image from an in-memory LadderProgram and a base 1766 file list.</summary>
    public static DownloadImage1766 Build(
        LadderProgram program,
        IReadOnlyList<(int File, int Type, string Name, byte[] Bytes)> baseFiles,
        string baseSource,
        bool allowRungChanges = false,
        bool useBaseForMissingDataFiles = true,
        int? seedOverride = null)
    {
        var reasons = new List<string>();
        if (baseFiles.Count == 0 || baseFiles[0].File != 0 || baseFiles[0].Type != Sys0Directory.Type1400)
            throw new DownloadImageException(new[] { "base image must start with SYS 0 (file 0, type 0x03)" });

        var baseSys0 = baseFiles[0].Bytes;
        if (!Sys0Directory.Is1400(baseSys0))
            throw new DownloadImageException(new[] { "base SYS 0 is not a 1400 type 0x03 directory" });

        var baseT24Entry = baseFiles.FirstOrDefault(f => f.File == 0 && f.Type == 0x24);
        if (baseT24Entry.Bytes is null || baseT24Entry.Bytes.Length != 64)
            throw new DownloadImageException(new[] { "base image has no 64-byte type 0x24 file" });
        var baseT24 = baseT24Entry.Bytes;

        var baseMap = baseFiles.ToDictionary(f => (f.File, f.Type), f => f);
        var dirEntries = Sys0Directory.Parse1400(baseSys0);
        var baseLads = new Dictionary<int, byte[]>();
        foreach (var e in dirEntries.Where(x => x.Type == 0x22 && x.Size > 0))
        {
            if (baseMap.TryGetValue((e.File, 0x22), out var bf)) baseLads[e.File] = bf.Bytes;
        }
        foreach (var issue in Sys0Image1766.CheckConsistent(baseSys0, baseT24, baseLads))
            reasons.Add("base image failed 1766 SYS 0 consistency check: " + issue);

        // Compare program name when both are present.
        int nameEnd = Array.IndexOf(baseSys0, (byte)0, 0, Math.Min(16, baseSys0.Length));
        string baseName = System.Text.Encoding.ASCII.GetString(baseSys0, 0, nameEnd >= 0 ? nameEnd : Math.Min(16, baseSys0.Length)).Trim();
        if (!string.IsNullOrEmpty(program.Name) && !string.IsNullOrEmpty(baseName)
            && !string.Equals(program.Name, baseName, StringComparison.OrdinalIgnoreCase))
        {
            reasons.Add($"program name {program.Name} differs from base SYS 0 name {baseName}");
        }

        // Encode every active ladder file via BinaryCodec1400.
        var amap = new AddressMap(BinaryCodec.ParseDirectory(baseSys0));
        var encodedLads = new Dictionary<int, byte[]>();
        bool ladderChanged = false;
        int ladderGrowth = 0;
        foreach (var e in dirEntries.Where(x => x.Type == 0x22 && x.Size > 0))
        {
            var pf = program.FindFile(e.File);
            if (pf is null)
            {
                reasons.Add($"program is missing ladder file LAD {e.File} present in base SYS 0");
                continue;
            }
            byte[] enc;
            try { enc = BinaryCodec1400.EncodeLadderFile(pf, amap); }
            catch (Exception ex) { reasons.Add($"LAD {e.File} failed 1400 encode: {ex.Message}"); continue; }

            encodedLads[e.File] = enc;
            var baseBytes = baseLads[e.File];
            if (!enc.AsSpan().SequenceEqual(baseBytes))
            {
                ladderChanged = true;
                ladderGrowth += enc.Length - baseBytes.Length;
                if (!allowRungChanges)
                    reasons.Add($"LAD {e.File} differs from base ({enc.Length} B vs {baseBytes.Length} B); pass allowRungChanges: true to rebuild SYS 0 and type 0x24");
            }
        }
        foreach (var pf in program.Files)
        {
            if (!encodedLads.ContainsKey(pf.Number))
                reasons.Add($"program has extra ladder file LAD {pf.Number} not in base SYS 0 (adding ladder files is not supported yet)");
        }
        if (ladderChanged && ladderGrowth > MaxLadderGrowth)
            reasons.Add($"ladder growth +{ladderGrowth} B exceeds conservative limit {MaxLadderGrowth} B");

        // Encode data files (standard word files + ST type 0x8D).
        var dataBytes = new Dictionary<(int File, int Type), (byte[] Bytes, bool FromBase)>();
        var diffs = new List<string>();
        foreach (var e in dirEntries.Where(x => x.Size > 0 && x.File >= 0 && DataFile1766.TryTypeName(x.Type, out _)))
        {
            DataFile1766.TryTypeName(e.Type, out var typeName);
            string key = typeName + e.File;
            if (!baseMap.TryGetValue((e.File, e.Type), out var baseFile))
            {
                reasons.Add($"base image is missing data file {key} (file {e.File} type 0x{e.Type:X2})");
                continue;
            }
            if (!program.Data.TryGetValue(key, out var df))
            {
                if (useBaseForMissingDataFiles)
                    dataBytes[(e.File, e.Type)] = (baseFile.Bytes, true);
                else
                    reasons.Add($"program has no data file {key} (and useBaseForMissingDataFiles is false)");
                continue;
            }
            byte[] enc;
            try { enc = DataFile1766.EncodeDataFile(df); }
            catch (Exception ex) { reasons.Add($"data file {key} failed encode: {ex.Message}"); continue; }

            if (enc.Length != e.Size)
            {
                reasons.Add($"data file {key} is {enc.Length} B but base SYS 0 allocates {e.Size} B (1400 data-file resize is not supported yet)");
                continue;
            }
            RecordDataDiffs(key, e.Type, baseFile.Bytes, enc, diffs);
            dataBytes[(e.File, e.Type)] = (enc, false);
        }

        // Refuse extra program data files not present in base SYS 0.
        foreach (var df in program.Data.Values)
        {
            if (!DataFile1766.TryPcccType(df.TypeName, out int pt))
            {
                reasons.Add($"data file {df.Key} has unsupported type {df.TypeName}");
                continue;
            }
            if (!dataBytes.ContainsKey((df.FileNumber, pt)))
                reasons.Add($"program has data file {df.Key} not present in base SYS 0 (adding data files is not supported yet)");
        }

        if (reasons.Count > 0) throw new DownloadImageException(reasons);

        // Rebuild SYS 0 and type 0x24 when ladders changed (or explicit seed override); otherwise verify and reuse.
        var (rebuiltSys0, rebuiltT24, checksum, seed) = Sys0Image1766.Rebuild(baseSys0, baseT24, encodedLads, seedOverride);
        bool sysRebuilt = ladderChanged || seedOverride.HasValue;
        if (!sysRebuilt && (!rebuiltSys0.AsSpan().SequenceEqual(baseSys0) || !rebuiltT24.AsSpan().SequenceEqual(baseT24)))
            throw new DownloadImageException(new[] { "internal check failed: unchanged ladders did not rebuild byte-identical SYS 0 and type 0x24" });

        var files = new List<DownloadImageFile>(baseFiles.Count);
        foreach (var bf in baseFiles)
        {
            if (bf.File == 0 && bf.Type == Sys0Directory.Type1400)
            {
                files.Add(new DownloadImageFile(bf.File, bf.Type, bf.Name, rebuiltSys0,
                    sysRebuilt ? DownloadFileSource.Rebuilt : DownloadFileSource.BaseCopy,
                    sysRebuilt ? $"rebuilt SYS 0 (checksum 0x{checksum:X4}, seed 0x{seed:X4})" : $"verified byte-identical to base (checksum 0x{checksum:X4}, seed 0x{seed:X4})"));
            }
            else if (bf.File == 0 && bf.Type == 0x24)
            {
                files.Add(new DownloadImageFile(bf.File, bf.Type, bf.Name, rebuiltT24,
                    sysRebuilt ? DownloadFileSource.Rebuilt : DownloadFileSource.BaseCopy,
                    sysRebuilt ? "rebuilt type 0x24 end-of-image words" : "verified byte-identical to base"));
            }
            else if (bf.Type == 0x22 && encodedLads.TryGetValue(bf.File, out var ladBytes))
            {
                files.Add(new DownloadImageFile(bf.File, bf.Type, bf.Name, ladBytes, DownloadFileSource.EncodedLadder,
                    ladBytes.AsSpan().SequenceEqual(bf.Bytes) ? "encoded byte-identical to base" : $"encoded ({ladBytes.Length} B, base {bf.Bytes.Length} B)"));
            }
            else if (dataBytes.TryGetValue((bf.File, bf.Type), out var db))
            {
                files.Add(new DownloadImageFile(bf.File, bf.Type, bf.Name, db.Bytes,
                    db.FromBase ? DownloadFileSource.BaseCopy : DownloadFileSource.DataTable,
                    db.FromBase ? "not in program; copied from base" : (db.Bytes.AsSpan().SequenceEqual(bf.Bytes) ? "encoded byte-identical to base" : "encoded from program data")));
            }
            else
            {
                files.Add(new DownloadImageFile(bf.File, bf.Type, bf.Name, bf.Bytes, DownloadFileSource.BaseCopy, "copied from base image"));
            }
        }

        var notes = new List<string>
        {
            $"1766 SYS 0 checksum +0x34 = 0x{checksum:X4} using seed 0x{seed:X4} derived from base (seed origin from scratch is unsolved)."
        };
        if (ladderChanged)
            notes.Add($"allowRungChanges: rebuilt SYS 0 and type 0x24 (ladder growth {ladderGrowth:+#;-#;0} B).");
        return new DownloadImage1766(baseSource, program.Source, files, checksum, seed, diffs, notes);
    }

    static void RecordDataDiffs(string key, int pcccType, byte[] baseBytes, byte[] newBytes, List<string> diffs)
    {
        if (baseBytes.AsSpan().SequenceEqual(newBytes)) return;
        if (pcccType == DataFile1766.StType)
        {
            var oldDf = DataFile1766.DecodeSt(baseBytes, 0);
            var newDf = DataFile1766.DecodeSt(newBytes, 0);
            int elems = newBytes.Length / DataFile1766.StBytesPerElement;
            for (int e = 0; e < elems; e++)
            {
                if (!baseBytes.AsSpan(e * DataFile1766.StBytesPerElement, DataFile1766.StBytesPerElement)
                    .SequenceEqual(newBytes.AsSpan(e * DataFile1766.StBytesPerElement, DataFile1766.StBytesPerElement)))
                {
                    string os = DataTableEdit.GetString(oldDf.ElementWords(e));
                    string ns = DataTableEdit.GetString(newDf.ElementWords(e));
                    diffs.Add($"{key}:{e}: '{os}' (len {oldDf.Words[e * 42]}) -> '{ns}' (len {newDf.Words[e * 42]})");
                }
            }
            return;
        }
        for (int w = 0; w < newBytes.Length / 2; w++)
        {
            ushort ow = BinaryPrimitives.ReadUInt16LittleEndian(baseBytes.AsSpan(2 * w));
            ushort nw = BinaryPrimitives.ReadUInt16LittleEndian(newBytes.AsSpan(2 * w));
            if (ow != nw) diffs.Add($"{key} word {w}: 0x{ow:X4} -> 0x{nw:X4}");
        }
    }
}
