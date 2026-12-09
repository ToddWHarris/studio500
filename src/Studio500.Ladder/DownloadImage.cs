// Copyright (c) Bartlow Enterprises. All rights reserved.
// Downloadable PLC file image, built offline from an in-memory LadderProgram plus a base upload folder.
// OFFLINE ONLY: nothing here opens a socket, changes a mode, or sends PCCC. the team's download tool owns the
// session, mode change (0x80) and the write sequence; this only produces the typed file bytes it writes.
//
// Evidence (no guessing):
// - Capture i (RSLogix download of BENCH_R0, 22 Nov 2026): 49 typed writes (0x0F 0xAA) to 30 (file, type)
//   targets. Reassembled, they equal the read-only upload taken after it (PcccUpload 20261122-230839)
//   byte for byte for SYS 0, type 0x24, LAD 2, LAD 3, 0x47, 0x49, 0x60, 0x69, 0x61, 0x6C, I1, C5, R6, N7,
//   F8, B10-B12, A1, A2, E1, E9. The others differ only in run-time values. Types 0x48 and 0x4A were not
//   written.
// - SYS 0 and type 0x24 are identical between uploads whose data words differ (d2 vs 230839), and the data
//   entries in the SYS 0 directory have zero tails, so data word values do not enter the directory.
// - SYS 0 / type 0x24 change when the ladder or the data layout changes (r3 vs R4 uploads). By default SYS 0 is
//   reused, never rebuilt: any ladder byte or data-layout difference from the base image is refused.
// - 2026-11-23 9:30 AM ET: the LAD tails, 0x24 end words and the program checksum were decoded offline (Sys0Image.cs).
//   With allowRungChanges, changed ladder files are accepted and SYS 0 / 0x24 are rebuilt. Data-layout changes are
//   still refused.
using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;

namespace Studio500.Ladder;

/// <summary>Where one file of a download image came from.</summary>
public enum DownloadFileSource
{
    /// <summary>Type 0x22 ladder file encoded from the program (proven byte-identical to the base image's file).</summary>
    EncodedLadder,
    /// <summary>Standard data table file (O, I, S, B, T, C, R, N, F) written from the program's data words.</summary>
    DataTable,
    /// <summary>Copied byte for byte from the base upload (SYS 0, 0x24, 0x47, 0x49, 0x60, 0x69, 0x61, 0x6C, A1, A2, E*, or a
    /// data file the program does not have when useBaseForMissingDataFiles is true).</summary>
    BaseCopy,
    /// <summary>SYS 0 or type 0x24 rebuilt by Sys0Image for changed ladder files (allowRungChanges only).</summary>
    Rebuilt,
}

/// <summary>One typed file of a download image. Name follows the PcccUpload layout (fileNN_typeXX_*.bin).</summary>
public sealed record DownloadImageFile(int File, int Type, string Name, byte[] Bytes, DownloadFileSource Source, string Note)
{
    public string Sha256 => Convert.ToHexString(SHA256.HashData(Bytes)).ToLowerInvariant();
}

/// <summary>Thrown when a complete download image cannot be built. Nothing partial is returned.</summary>
public sealed class DownloadImageException(IReadOnlyList<string> reasons)
    : Exception("download image refused:\n" + string.Join("\n", reasons))
{
    public IReadOnlyList<string> Reasons { get; } = reasons;
}

/// <summary>
/// A complete downloadable file image: every (file, type) RSLogix wrote in capture i, in the order it wrote them
/// (the repeat of 0xx49 and every command around the writes are the team's sequence, not part of the image).
/// Only returned by LadderApi.BuildDownloadImage when complete. Built offline; never sent by this library.
/// </summary>
public sealed class DownloadImage
{
    public string BaseFolder { get; }
    public string ProgramSource { get; }
    /// <summary>Files in capture i write order.</summary>
    public IReadOnlyList<DownloadImageFile> Files { get; }
    /// <summary>Program checksum word at SYS 0 0x2A (from the base SYS 0, reused unchanged).</summary>
    public int ProgramChecksum { get; }
    /// <summary>Data words that differ from the base upload, e.g. "T4:1 word 2: 0x0000 -> 0x00DF".</summary>
    public IReadOnlyList<string> DataDifferences { get; }
    /// <summary>Base upload files deliberately left out (not written in capture i), and other remarks.</summary>
    public IReadOnlyList<string> Notes { get; }

    internal DownloadImage(string baseFolder, string programSource, List<DownloadImageFile> files, int csum, List<string> diffs, List<string> notes)
    { BaseFolder = baseFolder; ProgramSource = programSource; Files = files; ProgramChecksum = csum; DataDifferences = diffs; Notes = notes; }

    public DownloadImageFile? Find(int file, int type) => Files.FirstOrDefault(f => f.File == file && f.Type == type);

    /// <summary>Write the files plus download-image.txt into a NEW folder (refuses an existing path). Returns the full path.</summary>
    public string WriteFolder(string folder)
    {
        var full = Path.GetFullPath(folder);
        if (Directory.Exists(full) || File.Exists(full)) throw new InvalidOperationException($"{full} already exists; WriteFolder writes a new folder only");
        Directory.CreateDirectory(full);
        var rep = new StringBuilder();
        rep.AppendLine("ML1100 download file image built OFFLINE by Studio500.Ladder (LadderApi.BuildDownloadImage).");
        rep.AppendLine("Nothing was sent anywhere. The PCCC session, mode change and write sequence belong to the download tool.");
        rep.AppendLine($"Base upload: {BaseFolder}");
        rep.AppendLine($"Program source: {ProgramSource}");
        rep.AppendLine($"Program checksum (SYS 0 0x2A{(Files.Any(f => f.Source == DownloadFileSource.Rebuilt) ? ", rebuilt" : ", reused from the base")}): 0x{ProgramChecksum:X4}");
        rep.AppendLine();
        int i = 0;
        foreach (var f in Files)
        {
            File.WriteAllBytes(Path.Combine(full, f.Name), f.Bytes);
            rep.AppendLine($"{++i,2}. {f.Name}: {f.Bytes.Length} B, {f.Source}, SHA256 {f.Sha256}{(f.Note.Length > 0 ? "  (" + f.Note + ")" : "")}");
        }
        rep.AppendLine();
        rep.AppendLine("Data words that differ from the base upload:");
        foreach (var d in DataDifferences.DefaultIfEmpty("(none)")) rep.AppendLine("  " + d);
        rep.AppendLine("Notes:");
        foreach (var n in Notes) rep.AppendLine("  " + n);
        File.WriteAllText(Path.Combine(full, "download-image.txt"), rep.ToString());
        return full;
    }
}

internal static class DownloadImageBuilder
{
    /// <summary>File types RSLogix wrote in capture i, with their write-order group. Anything else is refused.</summary>
    static readonly IReadOnlyDictionary<int, int> WriteGroup = new Dictionary<int, int>
    {
        [0x02] = 0, [0x24] = 1, [0x22] = 2, [0x47] = 3, [0x49] = 4, [0x60] = 5, [0x69] = 5, [0x61] = 5, [0x6C] = 5,
        [0x82] = 6, [0x83] = 6, [0x84] = 6, [0x85] = 6, [0x86] = 6, [0x87] = 6, [0x88] = 6, [0x89] = 6, [0x8A] = 6,
        [0xA1] = 7, [0xA2] = 7, [0xE0] = 8, [0xE1] = 8, [0xE9] = 8, [0xE2] = 8, [0xE3] = 8, [0xEC] = 8,
    };
    /// <summary>Upload files with no SYS 0 directory entry that capture i did not write.</summary>
    static readonly int[] NotWritten = { 0x48, 0x4A };

    /// <summary>Ladder growth allowed with allowRungChanges, in bytes over the base image. Our own conservative limit until a
    /// capture or manual gives the processor's real program-memory end; not a PLC fact.</summary>
    public const int MaxLadderGrowth = 1024;

    public static DownloadImage Build(LadderProgram program, string baseFolder, bool useBaseForMissingDataFiles)
        => Build(program, baseFolder, useBaseForMissingDataFiles, allowRungChanges: false);

    public static DownloadImage Build(LadderProgram program, string baseFolder, bool useBaseForMissingDataFiles, bool allowRungChanges, bool allowLayoutChanges)
        => allowLayoutChanges ? BuildLayout(program, baseFolder, useBaseForMissingDataFiles)
                              : Build(program, baseFolder, useBaseForMissingDataFiles, allowRungChanges);

    /// <summary>Ladder growth plus data growth allowed with allowLayoutChanges (our own limit, not a PLC fact).</summary>
    public const int MaxImageGrowth = 1024;

    /// <summary>allowLayoutChanges: add ladder files, add data files into empty slots, resize data tables (Sys0Layout).</summary>
    static DownloadImage BuildLayout(LadderProgram program, string baseFolder, bool useBaseForMissingDataFiles)
    {
        var reasons = new List<string>();
        var full = Path.GetFullPath(baseFolder);
        if (!Directory.Exists(full)) throw new DownloadImageException(new[] { $"base upload folder {full} does not exist" });
        LadderProgram bp;
        try { bp = BinaryCodec.LoadImage(full); }
        catch (Exception ex) { throw new DownloadImageException(new[] { $"base upload folder {full} does not load: {ex.Message}" }); }
        var names = Directory.GetFiles(full).Select(Path.GetFileName).Cast<string>().ToList();
        string? FileName(int file, int type) => names.FirstOrDefault(n => n.StartsWith($"file{file:00}_type{type:x2}", StringComparison.OrdinalIgnoreCase));
        byte[] Rd(string n) => File.ReadAllBytes(Path.Combine(full, n));
        var sys0 = Rd(FileName(0, 0x02)!);
        var t24n = FileName(0, 0x24);
        if (t24n is null) throw new DownloadImageException(new[] { "base has no type 0x24 file" });
        var t24 = Rd(t24n);
        if (program.Name is not null && bp.Name is not null && program.Name != bp.Name)
            reasons.Add($"program name {program.Name} differs from the base SYS 0 name {bp.Name}");

        // Base must obey the proven rules.
        var baseLads = bp.Directory!.Where(e => e.Type == 0x22 && e.Size > 0).ToDictionary(e => e.File, e => Rd(FileName(e.File, 0x22)!));
        foreach (var b in Sys0Image.CheckConsistent(sys0, t24, baseLads)) reasons.Add("allowLayoutChanges: base does not fit the SYS 0 rules: " + b);
        foreach (var b in Sys0Layout.CheckBase(sys0, t24)) reasons.Add("allowLayoutChanges: base does not fit the layout rules: " + b);
        var baseEntries = Sys0Layout.Parse(sys0);
        foreach (var e in baseEntries.Where(e => e.Size > 0 && !WriteGroup.ContainsKey(e.Type)))
            reasons.Add($"SYS 0 lists {e}, a type not written in any observed download");
        if (reasons.Count > 0) throw new DownloadImageException(reasons);

        var entries = baseEntries.Select(e => e.Clone()).ToList();
        var notes = new List<string>();
        // Program files (section 1: index = file number).
        var sec1 = entries.Where(e => e.Section == 1).ToList();
        var ladE = sec1.Where(e => e.Type == 0x22 && e.Size > 0).Select(e => e.Index).ToHashSet();
        foreach (var n in ladE.Where(n => program.FindFile(n) is null)) reasons.Add($"program file {n} is in the base but not the program; removing a program file has no RSLogix ground truth");
        int next = sec1.Count;
        foreach (var f in program.Files.Where(f => !ladE.Contains(f.Number)).OrderBy(f => f.Number))
        {
            if (f.Number != next) { reasons.Add($"new program file {f.Number}: only appending the next file number ({next}) is proven (R4_LAD4); empty program slots are not"); continue; }
            entries.Add(new Sys0Layout.Entry { Section = 1, Index = next, Type = 0x22, Size = 0, IsNew = true });
            notes.Add($"allowLayoutChanges: program file {next} ADDED (new SYS 0 section 1 entry; SYS 0 grows 10 B)");
            next++;
        }
        // Data files (section 4: index = file number).
        var letterType = BinaryCodec.TypeLetter.ToDictionary(kv => kv.Value, kv => kv.Key);
        var sec4 = entries.Where(e => e.Section == 4).ToList();
        // Appending the next section-4 slot (R4_NEWSLOT: N13 after the 13 slots 0-12; section 4 count 13 -> 14, SYS 0 grows 10 B).
        // Only the next number, one at a time; skipping numbers would need empty 0x81 slots, which no save has shown.
        for (int nextSlot = sec4.Count; program.Data.Values.Any(d => d.FileNumber == nextSlot); nextSlot++)
        {
            var ne = new Sys0Layout.Entry { Section = 4, Index = nextSlot, Lead = sec4.Count > 0 ? sec4[^1].Lead : 0, Type = 0x81, Size = 0, IsNew = true };
            entries.Add(ne); sec4.Add(ne);
            notes.Add($"allowLayoutChanges: data slot {nextSlot} APPENDED (new SYS 0 section 4 entry; SYS 0 grows 10 B)");
        }
        int dataStart0 = BinaryCodec.Sys0Base + sys0.Length;
        var dataBytes = new Dictionary<int, byte[]>();
        var diffs = new List<string>();
        var dataSource = new Dictionary<int, bool>();
        var consumed = new HashSet<string>();
        foreach (var e in sec4)
        {
            bool baseHas = e.Size > 0 && BinaryCodec.TypeLetter.ContainsKey(e.Type);
            var key = baseHas ? $"{BinaryCodec.TypeLetter[e.Type]}{e.Index}" : null;
            var df = key is not null ? program.Data.GetValueOrDefault(key) : program.Data.Values.FirstOrDefault(d => d.FileNumber == e.Index);
            if (df is null)
            {
                if (!baseHas) continue;
                var n = FileName(e.Index, e.Type);
                if (useBaseForMissingDataFiles && n is not null) { dataBytes[e.Index] = Rd(n); dataSource[e.Index] = true; continue; }
                reasons.Add($"program has no data for {key}; removing a data file has no RSLogix ground truth"); continue;
            }
            consumed.Add($"{df.FileType}{df.FileNumber}");
            if (!letterType.TryGetValue(df.FileType, out var type)) { reasons.Add($"data file {df.FileType}{df.FileNumber}: type not supported"); continue; }
            var b = new byte[df.Words.Count * 2];
            for (int w = 0; w < df.Words.Count; w++)
            {
                if (df.Words[w] is < 0 or > 0xFFFF) { reasons.Add($"{df.FileType}{df.FileNumber} word {w} is not 16-bit"); break; }
                BinaryPrimitives.WriteUInt16LittleEndian(b.AsSpan(2 * w), (ushort)df.Words[w]);
            }
            if (b.Length == 0) { reasons.Add($"data file {df.FileType}{df.FileNumber} has no words"); continue; }
            if (!baseHas)
            {
                if (e.Size != 0 || e.Type != 0x81) { reasons.Add($"data file {df.FileType}{df.FileNumber}: slot {e.Index} is type 0x{e.Type:X2} size {e.Size}, not the empty 0x81 slot RSLogix filled (R4_N9)"); continue; }
                e.Type = type; e.Size = b.Length; e.IsNew = true; e.Tail = new byte[4];
                notes.Add($"allowLayoutChanges: data file {df.FileType}{df.FileNumber} ADDED into empty slot {e.Index} ({b.Length} B)");
            }
            else
            {
                if (type != e.Type) { reasons.Add($"data file {df.FileType}{df.FileNumber}: slot {e.Index} holds type 0x{e.Type:X2}; changing a file's type is not supported"); continue; }
                if (b.Length != e.Size)
                {
                    if (e.Addr < dataStart0) { reasons.Add($"data file {key} sits below SYS 0 (0x{e.Addr:X4}); resizing it has no ground truth"); continue; }
                    notes.Add($"allowLayoutChanges: data file {key} RESIZED {e.Size} -> {b.Length} B");
                    e.Size = b.Length;
                }
                else
                {
                    var orig = FileName(e.Index, e.Type) is string on ? Rd(on) : null;
                    if (orig is not null)
                        for (int w = 0; w < b.Length / 2; w++)
                        {
                            int ow = BinaryPrimitives.ReadUInt16LittleEndian(orig.AsSpan(2 * w)), nw = BinaryPrimitives.ReadUInt16LittleEndian(b.AsSpan(2 * w));
                            if (ow != nw) diffs.Add($"{key} word {w}: 0x{ow:X4} -> 0x{nw:X4}");
                        }
                }
            }
            dataBytes[e.Index] = b; dataSource[e.Index] = false;
        }
        foreach (var k in program.Data.Values.Where(d => d.FileNumber >= sec4.Count))
            reasons.Add($"data file {k.FileType}{k.FileNumber}: past the {sec4.Count} section-4 slots; appending a data slot has no RSLogix ground truth");
        foreach (var k in program.Data.Values.Where(d => d.FileNumber < sec4.Count && !consumed.Contains($"{d.FileType}{d.FileNumber}")))
            reasons.Add($"data file {k.FileType}{k.FileNumber}: slot {k.FileNumber} already holds another file");
        if (reasons.Count > 0) throw new DownloadImageException(reasons);

        // Pass 1: data layout with base/zero ladder sizes, then encode ladders with the new address map, then pass 2.
        byte[] s1;
        Dictionary<int, byte[]> encoded = new();
        try
        {
            foreach (var e in entries.Where(e => e.Section == 1 && e.Type == 0x22)) e.Size = Math.Max(e.Size, 8);
            s1 = Sys0Layout.Layout(sys0, baseEntries, entries);
            var amap = new AddressMap(BinaryCodec.ParseDirectory(s1));
            foreach (var i in ProgramVerifier.Verify(program, amap).Where(i => i.Severity == Severity.Error)) reasons.Add("Verify error: " + i);
            foreach (var f in program.Files)
            {
                try { encoded[f.Number] = BinaryCodec.EncodeLadderFile(f, amap); }
                catch (Exception ex) when (ex is NotObservedException or KeyError) { reasons.Add($"LAD {f.Number}: {ex.Message}"); }
            }
            if (reasons.Count > 0) throw new DownloadImageException(reasons);
            var dataAddr = entries.Where(e => e.Section == 4).ToDictionary(e => e.Index, e => e.Addr);
            foreach (var e in entries.Where(e => e.Section == 1 && e.Type == 0x22)) e.Size = encoded[e.Index].Length;
            s1 = Sys0Layout.Layout(sys0, baseEntries, entries);
            if (entries.Where(e => e.Section == 4).Any(e => dataAddr[e.Index] != e.Addr)) throw new NotObservedException("data addresses moved when ladder sizes changed (ladder files are not last)");
        }
        catch (NotObservedException ex) { throw new DownloadImageException(new[] { "allowLayoutChanges: " + ex.Message }); }
        var (newSys0, newT24, csum) = Sys0Layout.Finish(sys0, t24, s1, encoded);
        int growth = newT24[16] + (newT24[17] << 8) - (t24[16] + (t24[17] << 8));
        if (growth > MaxImageGrowth) reasons.Add($"allowLayoutChanges: image grows by {growth} B, over this tool's {MaxImageGrowth} B limit (processor memory end not known)");
        foreach (var b in Sys0Image.CheckConsistent(newSys0, newT24, encoded)) reasons.Add("allowLayoutChanges: rebuilt SYS 0 fails its own check: " + b);
        foreach (var b in Sys0Layout.CheckBase(newSys0, newT24)) reasons.Add("allowLayoutChanges: rebuilt image fails the layout rules: " + b);
        if (reasons.Count > 0) throw new DownloadImageException(reasons);

        string Suffix(int file, int type) => type == 0x22 ? $"lad{file}" : BinaryCodec.TypeLetter.TryGetValue(type, out var l) ? l.ToString() : $"t{type:X2}";
        var files = new List<DownloadImageFile>();
        var dir = BinaryCodec.ParseDirectory(newSys0).Where(e => e.Size > 0).ToList();
        foreach (var e in dir.OrderBy(e => WriteGroup[e.Type]).ThenBy(e => e.File).ThenBy(e => e.Type))
        {
            var bn = FileName(e.File, e.Type);
            var n = bn ?? $"file{e.File:00}_type{e.Type:X2}_{Suffix(e.File, e.Type)}.bin";
            if (e.Type == 0x02) files.Add(new(e.File, e.Type, n, newSys0, DownloadFileSource.Rebuilt, $"REBUILT for a layout change: {newSys0.Length} B, program checksum 0x{csum:X4}"));
            else if (e.Type == 0x24) files.Add(new(e.File, e.Type, n, newT24, DownloadFileSource.Rebuilt, "REBUILT: words 3, 4, 6, 7, 8, 10, 12, 13"));
            else if (e.Type == 0x22)
            {
                bool same = bn is not null && Rd(bn).AsSpan().SequenceEqual(encoded[e.File]);
                files.Add(new(e.File, e.Type, n, encoded[e.File], DownloadFileSource.EncodedLadder, bn is null ? "NEW program file" : same ? "byte-identical to the base" : "re-encoded (rungs or data addresses changed)"));
            }
            else if (e.Section == 4 && dataBytes.TryGetValue(e.File, out var db))
                files.Add(new(e.File, e.Type, n, db, dataSource[e.File] ? DownloadFileSource.BaseCopy : DownloadFileSource.DataTable, bn is null ? "NEW data file" : dataSource[e.File] ? "not in the program; copied from the base upload" : ""));
            else if (bn is not null) files.Add(new(e.File, e.Type, n, Rd(bn), DownloadFileSource.BaseCopy, "not modeled; reused unchanged"));
            else reasons.Add($"no bytes for file {e.File} type 0x{e.Type:X2}");
        }
        if (reasons.Count > 0) throw new DownloadImageException(reasons);
        foreach (var t in NotWritten)
            foreach (var n in names.Where(n => n.Contains($"_type{t:x2}", StringComparison.OrdinalIgnoreCase)))
                notes.Add($"{n} left out: type 0x{t:X2} has no SYS 0 entry and was not written in capture i");
        notes.Add($"allowLayoutChanges: SYS 0 {sys0.Length} -> {newSys0.Length} B, checksum 0x{BinaryPrimitives.ReadUInt16LittleEndian(sys0.AsSpan(0x2A)):X4} -> 0x{csum:X4} " +
                  $"(seed 0x{Sys0Image.DeriveSeed(sys0):X4} and 0x24 counts seed 0x{Sys0Layout.CountsSeed(sys0, t24):X4}, both from the base). " +
                  "Offline: byte-identical to RSLogix for R4_LAD4 and R4_N9. The PCCC sequence for a changed file count is the same-layout sequence (RSLogix captures 20261123-rslogix-download-lad4*, download-spec.md section 13).");
        return new DownloadImage(full, program.Source, files, csum, diffs, notes);
    }

    public static DownloadImage Build(LadderProgram program, string baseFolder, bool useBaseForMissingDataFiles, bool allowRungChanges)
    {
        var reasons = new List<string>();
        var full = Path.GetFullPath(baseFolder);
        if (!Directory.Exists(full)) throw new DownloadImageException(new[] { $"base upload folder {full} does not exist" });
        LadderProgram bp;
        try { bp = BinaryCodec.LoadImage(full); }
        catch (Exception ex) { throw new DownloadImageException(new[] { $"base upload folder {full} does not load: {ex.Message}" }); }
        var names = Directory.GetFiles(full).Select(Path.GetFileName).Cast<string>().ToList();
        string? FileName(int file, int type) => names.FirstOrDefault(n => n.StartsWith($"file{file:00}_type{type:x2}", StringComparison.OrdinalIgnoreCase));
        var sys0 = File.ReadAllBytes(Path.Combine(full, FileName(0, 0x02)!));
        var amap = bp.AddressMap!;
        var entries = bp.Directory!.Where(e => e.Size > 0).ToList();

        // 1. The program must pass Verify against the base image's pointer map.
        foreach (var i in ProgramVerifier.Verify(program, amap).Where(i => i.Severity == Severity.Error)) reasons.Add("Verify error: " + i);

        // 2. Name: SYS 0 bytes 0..17 hold the program name and are reused, so a different name cannot be written.
        if (program.Name is not null && bp.Name is not null && program.Name != bp.Name)
            reasons.Add($"program name {program.Name} differs from the base SYS 0 name {bp.Name}; SYS 0 is reused, not rebuilt");

        // 3. Every directory entry must be a type observed in a download, with its file present at the listed size.
        foreach (var e in entries)
        {
            if (!WriteGroup.ContainsKey(e.Type)) { reasons.Add($"SYS 0 lists file {e.File} type 0x{e.Type:X2} ({e.Size} B), a type not written in any observed download"); continue; }
            var n = FileName(e.File, e.Type);
            if (n is null) reasons.Add($"base folder has no file for file {e.File} type 0x{e.Type:X2} listed in SYS 0");
            else if (new FileInfo(Path.Combine(full, n)).Length != e.Size) reasons.Add($"{n} is {new FileInfo(Path.Combine(full, n)).Length} B but SYS 0 lists {e.Size} B");
        }

        // 4. Ladder files: same set, encoded bytes identical to the base (SYS 0 LAD tails and 0x2A cannot be recomputed).
        var ladE = entries.Where(e => e.Type == 0x22).Select(e => e.File).ToHashSet();
        var progF = program.Files.Select(f => f.Number).ToHashSet();
        if (!ladE.SetEquals(progF))
            reasons.Add($"program files {{{string.Join(",", progF.Order())}}} differ from the base ladder files {{{string.Join(",", ladE.Order())}}}; adding or removing a program file needs a new SYS 0");
        var encoded = new Dictionary<int, byte[]>();
        foreach (var f in program.Files.Where(f => ladE.Contains(f.Number)))
        {
            var bad = new List<string>();
            foreach (var r in f.Rungs)
            {
                try { BinaryCodec.EncodeRung(r.Elements, amap); }
                catch (Exception ex) when (ex is NotObservedException or KeyError) { bad.Add($"LAD {f.Number} rung {r.Number}: {ex.Message}"); }
            }
            if (bad.Count > 0) { reasons.AddRange(bad); continue; }
            var b = BinaryCodec.EncodeLadderFile(f, amap);
            var n = FileName(f.Number, 0x22);
            var orig = n is null ? null : File.ReadAllBytes(Path.Combine(full, n));
            if (orig is not null && !b.AsSpan().SequenceEqual(orig) && !allowRungChanges)
            {
                int k = 0; while (k < Math.Min(b.Length, orig.Length) && b[k] == orig[k]) k++;
                reasons.Add($"LAD {f.Number} encodes to {b.Length} B that differ from the base image's {orig.Length} B (first difference at byte {k}). " +
                            "A changed ladder file needs a new SYS 0 directory tail and program checksum (SYS 0 0x2A); those are rebuilt only with " +
                            "allowRungChanges (offline-proven on r2/r3/r4, never downloaded). Otherwise use Save As .SLC and RSLogix for logic changes");
            }
            encoded[f.Number] = b;
        }

        // 5. Data files: same set and size as the base (the SYS 0 directory and every pointer depend on the layout).
        var dataE = entries.Where(e => BinaryCodec.TypeLetter.ContainsKey(e.Type)).ToList();
        var baseKeys = dataE.Select(e => $"{BinaryCodec.TypeLetter[e.Type]}{e.File}").ToHashSet();
        foreach (var k in program.Data.Keys.Where(k => !baseKeys.Contains(k)))
            reasons.Add($"data file {k} is not in the base image; adding a data file needs a new SYS 0");
        var dataBytes = new Dictionary<string, (byte[] B, bool FromBase)>();
        var diffs = new List<string>();
        foreach (var e in dataE)
        {
            char t = BinaryCodec.TypeLetter[e.Type]; var key = $"{t}{e.File}";
            var n = FileName(e.File, e.Type);
            var orig = n is null ? null : File.ReadAllBytes(Path.Combine(full, n));
            if (!program.Data.TryGetValue(key, out var df))
            {
                if (useBaseForMissingDataFiles && orig is not null) dataBytes[key] = (orig, true);
                else reasons.Add($"program has no data for {key} ({e.Size} B in the base image)" +
                                 (useBaseForMissingDataFiles ? "" : "; pass useBaseForMissingDataFiles: true to copy it from the base upload"));
                continue;
            }
            if (df.Words.Count * 2 != e.Size) { reasons.Add($"data file {key} is {df.Words.Count * 2} B but the base image has {e.Size} B; resizing changes SYS 0 and the pointers"); continue; }
            var b = new byte[e.Size];
            for (int w = 0; w < df.Words.Count; w++)
            {
                if (df.Words[w] is < 0 or > 0xFFFF) { reasons.Add($"{key} word {w} = {df.Words[w]} is not a 16-bit value"); break; }
                BinaryPrimitives.WriteUInt16LittleEndian(b.AsSpan(2 * w), (ushort)df.Words[w]);
            }
            if (orig is not null)
                for (int w = 0; w < df.Words.Count; w++)
                {
                    int ow = BinaryPrimitives.ReadUInt16LittleEndian(orig.AsSpan(2 * w));
                    if (ow != df.Words[w])
                    {
                        string where = t is 'O' or 'I' or 'S' or 'B' or 'N' ? $"{key} word {w}" : $"{key}:{w / df.WordsPerElement} word {w % df.WordsPerElement}";
                        diffs.Add($"{where}: 0x{ow:X4} -> 0x{df.Words[w]:X4}");
                    }
                }
            dataBytes[key] = (b, false);
        }

        // 4b. Rung changes (opt-in): SYS 0 LAD entries, 0x24 end words, tails and 0x2A are rebuilt (Sys0Image). The base must
        // obey every rule first (seed = BENCH_R0 seed, tails, 0x24 words, ladder files last in memory), else refuse.
        var t24Name = FileName(0, 0x24);
        byte[]? newSys0 = null, newT24 = null; int newCsum = 0, seed = 0;
        bool ladderChanged = false;
        if (allowRungChanges && reasons.Count == 0)
        {
            var baseLads = new Dictionary<int, byte[]>();
            foreach (var f in ladE) { var n = FileName(f, 0x22); if (n is not null) baseLads[f] = File.ReadAllBytes(Path.Combine(full, n)); }
            var t24b = t24Name is null ? Array.Empty<byte>() : File.ReadAllBytes(Path.Combine(full, t24Name));
            var bad = Sys0Image.CheckConsistent(sys0, t24b, baseLads);
            foreach (var b in bad) reasons.Add("allowRungChanges: base image does not fit the proven SYS 0 rules: " + b);
            ladderChanged = encoded.Any(kv => !baseLads.TryGetValue(kv.Key, out var o) || !o.AsSpan().SequenceEqual(kv.Value));
            int growth = encoded.Values.Sum(b => b.Length) - baseLads.Values.Sum(b => b.Length);
            if (growth > MaxLadderGrowth) reasons.Add($"allowRungChanges: ladder grows by {growth} B, over this tool's {MaxLadderGrowth} B limit (processor memory end not known)");
            if (bad.Count == 0 && reasons.Count == 0)
            {
                (newSys0, newT24, newCsum, seed) = Sys0Image.Rebuild(sys0, t24b, encoded);
                var check = Sys0Image.CheckConsistent(newSys0, newT24, encoded);
                foreach (var b in check) reasons.Add("allowRungChanges: rebuilt SYS 0 fails its own check: " + b);
            }
        }

        if (reasons.Count > 0) throw new DownloadImageException(reasons);

        // 6. Assemble in capture i write order.
        var files = new List<DownloadImageFile>();
        foreach (var e in entries.OrderBy(e => WriteGroup[e.Type]).ThenBy(e => e.File).ThenBy(e => e.Type))
        {
            var n = FileName(e.File, e.Type)!;
            if (e.Type == 0x22)
            {
                var same = File.ReadAllBytes(Path.Combine(full, n)).AsSpan().SequenceEqual(encoded[e.File]);
                files.Add(new(e.File, e.Type, n, encoded[e.File], DownloadFileSource.EncodedLadder, same ? "byte-identical to the base" : "CHANGED from the base (allowRungChanges)"));
            }
            else if (newSys0 is not null && e.Type == 0x02)
                files.Add(new(e.File, e.Type, n, newSys0, DownloadFileSource.Rebuilt, ladderChanged
                    ? $"REBUILT: LAD sizes/addresses/tails and program checksum 0x{newCsum:X4} (seed 0x{seed:X4})" : $"rebuilt; equals the base (checksum 0x{newCsum:X4})"));
            else if (newT24 is not null && e.Type == 0x24)
                files.Add(new(e.File, e.Type, n, newT24, DownloadFileSource.Rebuilt, ladderChanged ? "REBUILT: end-of-image words 8 and 10" : "rebuilt; equals the base"));
            else if (BinaryCodec.TypeLetter.TryGetValue(e.Type, out var t))
            {
                var (b, fromBase) = dataBytes[$"{t}{e.File}"];
                files.Add(new(e.File, e.Type, n, b, fromBase ? DownloadFileSource.BaseCopy : DownloadFileSource.DataTable,
                    fromBase ? "not in the program; copied from the base upload" : ""));
            }
            else files.Add(new(e.File, e.Type, n, File.ReadAllBytes(Path.Combine(full, n)), DownloadFileSource.BaseCopy,
                e.Type == 0x02 ? "reused unchanged: directory tails and program checksum are not rebuilt" : "not modeled; reused unchanged"));
        }
        var notes = new List<string>();
        foreach (var t in NotWritten)
            foreach (var n in names.Where(n => n.Contains($"_type{t:x2}", StringComparison.OrdinalIgnoreCase)))
                notes.Add($"{n} left out: type 0x{t:X2} has no SYS 0 entry and was not written in capture i");
        notes.Add("Capture i also wrote 0x47 and 0x49 a second time near the end; that repeat is part of the download sequence, not the image.");
        if (program.Name is null || bp.Name is null) notes.Add($"program name not compared (program {program.Name ?? "unknown"}, base {bp.Name ?? "unknown"})");
        int csum = BinaryPrimitives.ReadUInt16LittleEndian((newSys0 ?? sys0).AsSpan(0x2A));
        if (ladderChanged) notes.Add($"allowRungChanges: ladder changed; SYS 0 and type 0x24 rebuilt (program checksum 0x{csum:X4}, base 0x{BinaryPrimitives.ReadUInt16LittleEndian(sys0.AsSpan(0x2A)):X4}). " +
            "The checksum seed is derived from the base; its origin is not known. Not yet downloaded to any processor.");
        return new DownloadImage(full, program.Source, files, csum, diffs, notes);
    }
}
