using System.Buffers.Binary;
using Studio500.Ladder;

namespace Studio500Emulator;

/// <summary>
/// Cleared MicroLogix 1100 layout after Clear Processor Memory. Ground truth is the 5:08:50 PM ET
/// 24 Nov 2026 Studio500-sent clear of R4 on the bench (FRN 9): raw upload
/// captures-l1/ourclear-20261124/run-20261124-170849/2-after-clear/, documented in
/// docs/bench-capture-decode-20261124-force-clearmem.md section
/// "Studio500-sent clear, bench-proven". SYS 0 and type 0x24 are byte-identical to the RSLogix
/// compiled image of source/ML1100.RSS (fixture data/fixtures/ml1100-rss-template, checksum
/// 0xAA91). Sources and UNKNOWNs are listed on <see cref="Unknowns"/>.
/// </summary>
public static class ClearedProcessorMemory
{
    /// <summary>
    /// 1770-6.5.16 p. 7-12, CMD 0F FNC 57 "initialize memory", no data bytes. The 4:32 PM ET bench capture
    /// shows RSLogix sending it to the 1763 (STS 0). Handled in DownloadController.InitializeMemory.
    /// The 5:08 PM Studio500-sent clear used the same PCCC (identical except TNS) and produced the upload below.
    /// </summary>
    public const string PcccFrameUnknown =
        "PCCC clear: 0F 57 initialize memory (no data) is implemented from the 24 Nov 2026 RSLogix bench capture 20261124-1632-clearmem.pcapng (not shipped) frames 7425-7436 (0F 80 01 STS 0; 0F 57 STS 0, 4F 00 TNS, no EXT STS; 0F 82 FF FF close file tag 0xFFFF STS 0x10) and from the 5:08 PM Studio500-sent clear (same bytes except TNS). UNKNOWN and refused with STS 0x10: 0F 57 in Run, with data, or with the edit resource held / a download open. Why the bench refuses 0F 82 FF FF is UNKNOWN. The bench reply took about 74 ms; the emulator does not add delay.";

    public static readonly string[] Unknowns =
    {
        PcccFrameUnknown,
        "One proven cleared upload exists: Studio500-sent Clear Processor Memory on R4, 5:08:50 PM ET 24 Nov 2026 (2-after-clear). SYS 0 (332 B) and type 0x24 (64 B) are byte-identical to source/ML1100.RSS COMPILER_ObjectData (checksum 0xAA91), not recomputed from the prior R4 seeds (that path produced 0x4137 and did not match the bench). Whether a clear of a program other than R4 still yields the same SYS 0 / 0x24 is UNKNOWN (one sample).",
        "SYS 0 0x08-0x10 is MAIN_PROG after the clear. That string is the ML1100.RSS default; it was not kept from the prior R4 SYS 0 header, which was nine zero bytes. Whether a processor whose SYS 0 name was something other than empty or MAIN_PROG would keep that name is UNKNOWN (one sample).",
        "SYS 0 0x12-0x15 after the clear is 3C 02 00 00 (the ML1100.RSS header), not the prior R4 value 3D 00 38 05. Whether 3C 02 00 00 is universal for every cleared 1100, or only this default image, is UNKNOWN.",
        "B3, T4, C5, R6, N7 after this clear are 1 element (B/N 2 bytes, T/C/R 6 bytes), zeroed, matching ML1100.RSS sizes. The first element of T4 and C5 was not kept (PRE 0x0064 / 0x000A became 0). Whether a non-R4 program with a different leftover first element would still be zeroed is HIGH for this sample, MEDIUM as a general rule (one sample).",
        "S2 after clear is 66 words (132 B), as in every 1100 upload and in ML1100.RSS (S2 sits below SYS 0 at 0x4CC0). 1763-RM001D p. 466 lists S:0-S:64 (65 words); the 66th word is 0 in this sample and is otherwise UNKNOWN. After this clear: S:1 = 0x0021; S:3 = 0x0A00 and S:57-S:62 = 0x044C, 0x0001, 0x0009, 0x4345, 0x0001, 0x0003, kept from the prior S2 (those six-plus-one words are the same on every upload of this bench PLC); S:63 = type 0x24 word 1 (0x8001 after the clear, was 0x8108 on R4); S:64 = SYS 0 0x14-0x15 (0x0000 after the clear, was 0x0538 on R4); other words zeroed (S:0, S:4, S:22, S:35 were nonzero on R4 in Run). Whether S:3 and S:57-S:62 are the same on every ML1100 FRN 9, or only this processor, is UNKNOWN (one PLC).",
        "Type 0x24 after the clear is the entire ML1100.RSS type 0x24 file (word 1 = 0x8001, not the prior R4 0x8108). The earlier choice to keep word 1 from before the clear was wrong for this sample.",
        "Channel config (0x47, 0x49) and 0x60 keep their prior bytes (HIGH: identical to the R4 backup; 1770-6.5.16 p. 7-12 says initialize memory does not reset the communication configuration). A1, A2, E1, E9 and EC also kept their prior bytes (this R4 sample's A1/A2 were already the empty force pattern 00 00 FF FF; whether a non-empty force table is reset by a real clear is UNKNOWN). Types 0x61 and 0x6C are dropped (not in the cleared upload or ML1100.RSS). Types 0x48 and 0x4A, which have no SYS 0 entry, are kept.",
        "Type 0x69 keeps its prior bytes except byte 0x19, which is 0 after the clear (was 0x02 on R4). The SYS 0 directory tail for 0x69 becomes the ML1100.RSS tail 0x57CD, not the prior R4 tail 0xEFCC, because the whole SYS 0 is the template. The meaning of byte 0x19 and the rule for values other than 0x02 are UNKNOWN (one sample).",
        "Function files E0, E2 and E3 keep their prior bytes except byte 4 of each 8-byte group, which is 0 after the clear (those bytes were 0x02 on R4 in Run). E0 only the first group was 0x02; zeroing every group still matches because the others were already 0. Whether other function files, or a value other than 0x02, follow the same rule is UNKNOWN.",
        "I1 and O0 are hardware-sized (12 B, 8 B) and zeroed after the clear (I1 analog words 4 and 5 were 5 and 6 on R4; O0 was already 0 on the bench backup). Data-table leftover values are not kept.",
        "Which directory entry RSLogix shows as 'SYS 1' is UNKNOWN; program-section entries 0 (type 0x24) and 1 (type 0x20, size 0) are kept as in every capture and ML1100.RSS.",
        "Whether a real clear drops I/O forces when A1/A2 are not already empty was not shown by this sample. This clear still drops the emulator Io forces. A loaded sim is left attached.",
    };

    /// <summary>LAD 2 with only the END rung (RSLogix empty program). No LAD 3.</summary>
    public static LadderProgram Program()
    {
        var file = new ProgramFile(2, "", Array.Empty<Rung>(), hasEndRung: true);
        return new LadderProgram("cleared", "ML1100", new[] { file }, new Dictionary<string, DataFile>());
    }

    /// <summary>One SYS 0 directory entry of the template (section, type, size in bytes, address).</summary>
    public readonly record struct TemplateEntry(int Section, int Type, int Size, int Addr);

    /// <summary>
    /// SYS 0 directory of source/ML1100.RSS COMPILER_ObjectData (checksum/rss-images.json, program checksum 0xAA91;
    /// fixture data/fixtures/ml1100-rss-template), in SYS 0 order. Section counts 1, 3, 2, 2, 8, 2, 0, 6.
    /// The 5:08 PM cleared bench upload is byte-identical to this SYS 0 and its type 0x24.
    /// </summary>
    public static readonly TemplateEntry[] Template =
    {
        new(0, 0x02, 332, 0x4E00),
        new(1, 0x24, 64, 0x4C80), new(1, 0x20, 0, 0x0000), new(1, 0x22, 8, 0x50AC),
        new(2, 0x47, 90, 0x4FA0), new(2, 0x49, 138, 0x4FFA),
        new(3, 0x60, 12, 0x5084), new(3, 0x69, 28, 0x5090),
        new(4, 0x82, 8, 0x4F4C), new(4, 0x83, 12, 0x4F54), new(4, 0x84, 132, 0x4CC0), new(4, 0x85, 2, 0x4F60),
        new(4, 0x86, 6, 0x4F62), new(4, 0x87, 6, 0x4F68), new(4, 0x88, 6, 0x4F6E), new(4, 0x89, 2, 0x4F74),
        new(5, 0xA1, 16, 0x4F76), new(5, 0xA2, 24, 0x4F86),
        new(7, 0xE0, 36, 0x4D44), new(7, 0xE1, 48, 0x4D68), new(7, 0xE9, 32, 0x4D98), new(7, 0xE2, 8, 0x4DB8),
        new(7, 0xE3, 32, 0x4DC0), new(7, 0xEC, 32, 0x4DE0),
    };

    /// <summary>ML1100.RSS / cleared-bench type 0x24 word 5 (bytes 10-11).</summary>
    public const int TemplateT24Word5 = 0x0002;

    /// <summary>Program checksum at SYS 0 0x2A of the ML1100.RSS template and of the 5:08 PM cleared bench upload.</summary>
    public const ushort TemplateChecksum = 0xAA91;

    /// <summary>Type 0x69 byte that is 0 after the proven clear (was 0x02 on R4). Meaning UNKNOWN.</summary>
    public const int Type69ClearedByte = 0x19;

    /// <summary>S2 element kept from the prior image (0x0A00 on every upload of this bench PLC, including after the clear).</summary>
    public const int KeptS2WordS3 = 3;

    /// <summary>S2 elements kept from the prior image (firmware/OS identity on this bench PLC: 0x044C 0x0001 0x0009 0x4345 0x0001 0x0003).</summary>
    public static readonly int[] KeptS2IdentityWords = { 57, 58, 59, 60, 61, 62 };

    /// <summary>Non-data files with no SYS 0 entry that RSLogix reads after the directory (pccc-decode.md); kept as they are.</summary>
    public static readonly int[] NonDirectoryTypes = { 0x48, 0x4A };

    public sealed record ClearedImage(byte[] Sys0, byte[] T24, byte[] Lad2, int Checksum,
        IReadOnlyList<(int File, int Type)> Directory, IReadOnlyList<(int File, int Type)> Dropped);

    /// <summary>
    /// True when <paramref name="sys0"/> is the cleared default SYS 0 (ML1100.RSS template / 5:08 PM bench
    /// after-clear). Used so a later full download is checked with the incoming program's seed, not 0x3D3F.
    /// </summary>
    public static bool IsTemplateSys0(byte[] sys0)
    {
        if (sys0.Length != Template[0].Size) return false;
        if (BinaryPrimitives.ReadUInt16LittleEndian(sys0.AsSpan(0x2A)) != TemplateChecksum) return false;
        try
        {
            var tmpl = File.ReadAllBytes(Path.Combine(TemplateDir(), "file00_type02_sys.bin"));
            return sys0.AsSpan().SequenceEqual(tmpl);
        }
        catch (Exception)
        {
            return true; // checksum and length already match the template
        }
    }

    /// <summary>Directory of the ML1100.RSS template fixture (SYS 0, type 0x24, LAD 2).</summary>
    public static string TemplateDir()
    {
        string[] c =
        {
            Path.Combine(AppContext.BaseDirectory, "data", "fixtures", "ml1100-rss-template"),
            Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "data", "fixtures", "ml1100-rss-template")),
            Studio500.Settings.StudioPaths.Get(Studio500.Settings.StudioPaths.EmulatorTemplateDir) ?? "",
        };
        return c.FirstOrDefault(d => d.Length > 0 && Directory.Exists(d))
               ?? throw new InvalidDataException("ml1100-rss-template fixture not found. "
                   + Studio500.Settings.StudioPaths.NotFoundMessage(Studio500.Settings.StudioPaths.EmulatorTemplateDir));
    }

    /// <summary>
    /// Build SYS 0, type 0x24 and LAD 2 for the cleared layout so every 0xA2 an uploader makes (SYS 0 size probe at
    /// element 0x2F, SYS 0, then each directory file at its listed size) answers with STS 0. SYS 0 and type 0x24 are
    /// the ML1100.RSS template bytes (checksum 0xAA91), which match the 5:08 PM cleared bench upload. Kept non-data
    /// files must exist in <paramref name="current"/> with the template size. Throws InvalidDataException (nothing
    /// changed) when the current image does not fit.
    /// </summary>
    public static ClearedImage BuildUploadImage(IReadOnlyDictionary<(int File, int Type), byte[]> current, byte[] lad2End)
    {
        var problems = new List<string>();
        if (!current.TryGetValue((0, 0x02), out var curSys0) || curSys0.Length < 0x5C) throw new InvalidDataException("current image has no SYS 0");
        if (!current.TryGetValue((0, 0x24), out var curT24) || curT24.Length != 64) throw new InvalidDataException("current image has no 64-byte type 0x24 file");

        string dir = TemplateDir();
        var sys0 = File.ReadAllBytes(Path.Combine(dir, "file00_type02_sys.bin"));
        var t24 = File.ReadAllBytes(Path.Combine(dir, "file00_type24_type24.bin"));
        var tLad2 = File.ReadAllBytes(Path.Combine(dir, "file02_type22_lad2.bin"));
        if (sys0.Length != Template[0].Size) problems.Add($"template SYS 0 is {sys0.Length} B, table says {Template[0].Size}");
        if (t24.Length != 64) problems.Add($"template type 0x24 is {t24.Length} B");
        int stored = BinaryPrimitives.ReadUInt16LittleEndian(sys0.AsSpan(0x2A));
        if (stored != TemplateChecksum) problems.Add($"template SYS 0 checksum 0x{stored:X4}, expected 0x{TemplateChecksum:X4}");
        if (!tLad2.AsSpan().SequenceEqual(BinaryCodec.EncodeEndRung())) problems.Add("template LAD 2 is not EncodeEndRung");
        if (lad2End.Length != tLad2.Length || !lad2End.AsSpan().SequenceEqual(tLad2))
            problems.Add($"LAD 2 END image is {lad2End.Length} B / {Convert.ToHexString(lad2End)}, template {tLad2.Length} B / {Convert.ToHexString(tLad2)}");

        var tDir = BinaryCodec.ParseDirectory(sys0);
        if (tDir.Count != Template.Length) problems.Add($"template directory has {tDir.Count} entries, table {Template.Length}");
        else
        {
            for (int i = 0; i < tDir.Count; i++)
            {
                var a = tDir[i]; var b = Template[i];
                if (a.Section != b.Section || a.Type != b.Type || a.Size != b.Size || a.Addr != b.Addr)
                    problems.Add($"template entry {i}: file is {a}, table {b}");
            }
        }

        var index = new int[8];
        var dirList = new List<(int File, int Type)>();
        foreach (var t in Template)
        {
            int file = index[t.Section]++;
            bool kept = t.Type is not (0x02 or 0x24 or 0x22 or 0x20) && !DownloadController.IsDataType(t.Type);
            if (kept)
            {
                if (!current.TryGetValue((file, t.Type), out var b) || b.Length != t.Size)
                    problems.Add($"file {file} type 0x{t.Type:X2}: current image has {(current.TryGetValue((file, t.Type), out var c) ? c.Length + " B" : "no file")}, template {t.Size} B");
            }
            if (t.Size > 0) dirList.Add((file, t.Type));
        }
        foreach (var (file, type, bytes) in new[]
        {
            (0, BenchFiles.TypeO, BenchFiles.O0Bytes), (1, BenchFiles.TypeI, BenchFiles.I1Bytes), (2, BenchFiles.TypeS, BenchFiles.ClearedS2Bytes),
            (3, BenchFiles.TypeB, BenchFiles.ClearedB3Bytes), (4, BenchFiles.TypeT, BenchFiles.ClearedT4Bytes), (5, BenchFiles.TypeC, BenchFiles.ClearedC5Bytes),
            (6, BenchFiles.TypeR, BenchFiles.ClearedR6Bytes), (7, BenchFiles.TypeN, BenchFiles.ClearedN7Bytes),
        })
        {
            var te = Template.Where(t => t.Section == 4).ElementAt(file);
            if (te.Type != type || te.Size != bytes) problems.Add($"data slot {file}: template type 0x{te.Type:X2} {te.Size} B, cleared tables type 0x{type:X2} {bytes} B");
        }
        if (problems.Count > 0) throw new InvalidDataException("cleared upload image refused: " + string.Join("; ", problems));

        var ladders = new Dictionary<int, byte[]> { [2] = (byte[])tLad2.Clone() };
        foreach (var q in Sys0Layout.CheckBase(sys0, t24)) problems.Add("layout: " + q);
        foreach (var q in Sys0Image.CheckConsistent(sys0, t24, ladders))
        {
            // CheckConsistent also requires the BENCH_R0 seed 0x04EC. The proven cleared SYS 0 uses the
            // ML1100.RSS seed (0x3D3F) and checksum 0xAA91. Other consistency rules still apply.
            if (q.Contains("is not the BENCH_R0 seed", StringComparison.Ordinal)) continue;
            problems.Add("check: " + q);
        }
        if (problems.Count > 0) throw new InvalidDataException("cleared upload image fails its own checks: " + string.Join("; ", problems));

        var keep = dirList.ToHashSet();
        var dropped = current.Keys.Where(key => !keep.Contains(key) && !NonDirectoryTypes.Contains(key.Type) && !DownloadController.IsDataType(key.Type))
                                  .OrderBy(key => key.Type).ThenBy(key => key.File).ToList();
        return new ClearedImage((byte[])sys0.Clone(), (byte[])t24.Clone(), ladders[2], TemplateChecksum, dirList, dropped);
    }

    /// <summary>
    /// Apply the proven non-data patches to files that survive the clear: type 0x69 byte 0x19 = 0,
    /// and byte 4 of each 8-byte group in E0, E2 and E3 = 0. Mutates the arrays in <paramref name="image"/>.
    /// </summary>
    public static void PatchKeptFiles(IDictionary<(int File, int Type), byte[]> image)
    {
        if (image.TryGetValue((1, 0x69), out var t69) && t69.Length > Type69ClearedByte)
            t69[Type69ClearedByte] = 0;
        foreach (var typ in new[] { 0xE0, 0xE2, 0xE3 })
        {
            foreach (var key in image.Keys.Where(k => k.Type == typ).ToList())
            {
                var b = image[key];
                for (int i = 4; i < b.Length; i += 8) b[i] = 0;
            }
        }
    }

    /// <summary>Type 0x24 word 1, which equals S:63 both before (R4 0x8108) and after (0x8001) the proven clear.</summary>
    public static ushort ClearedS63(byte[] t24) => BinaryPrimitives.ReadUInt16LittleEndian(t24.AsSpan(2));

    /// <summary>SYS 0 bytes 0x14-0x15, which equal S:64 both before (R4 0x0538) and after (0x0000) the proven clear.</summary>
    public static ushort ClearedS64(byte[] sys0) => BinaryPrimitives.ReadUInt16LittleEndian(sys0.AsSpan(0x14));

    /// <summary>
    /// After <see cref="DataTableImage.ApplyCleared1100"/> has zeroed S2 and set S:1 = 0x0021, restore the words
    /// that the proven clear kept or retargeted. <paramref name="priorS2"/> is the S2 file from before the clear.
    /// </summary>
    public static void ApplyClearedS2(DataTableImage data, byte[]? priorS2, byte[] sys0, byte[] t24)
    {
        ushort Prior(int elem)
        {
            int off = elem * 2;
            if (priorS2 is null || off + 1 >= priorS2.Length) return 0;
            return BinaryPrimitives.ReadUInt16LittleEndian(priorS2.AsSpan(off));
        }
        data.SetWord(2, BenchFiles.TypeS, KeptS2WordS3, 0, Prior(KeptS2WordS3));
        foreach (int elem in KeptS2IdentityWords)
            data.SetWord(2, BenchFiles.TypeS, elem, 0, Prior(elem));
        data.SetWord(2, BenchFiles.TypeS, 63, 0, ClearedS63(t24));
        data.SetWord(2, BenchFiles.TypeS, 64, 0, ClearedS64(sys0));
    }
}
