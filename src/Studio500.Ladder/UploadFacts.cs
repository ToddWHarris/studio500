// Copyright (c) Bartlow Enterprises. All rights reserved.
// Processor name and force table read from a PcccUpload folder (the format Logic's own upload tool writes), for Tools > Compare
// (compare-gaps-20261205, second round). Nothing here writes a file.
//
// What an upload folder holds, as far as the samples prove:
// - Processor name: SYS 0 bytes 0..0x11 (a null-padded string). It is "ML1100" on the bench uploads and the .SLC PROJECT line of the
//   same project says "ML1100" (BENCH_R0_ML1100.SLC); the .RSS PROCESSOR section of the same family says "ML1100" too.
// - Force table: the files fileNN_typeA1 (output force file) and typeA2 (input force file), read back from the processor with the
//   same 0xA2 read that fills every other file. The bytes are pairs of u16 (ON, OFF), 0000/FFFF when nothing is forced, the form
//   PlcForces.ParseTable reads and an .SLC FORCE section prints (24 and 1 Dec 2026 captures, 4 Dec 2026 bench read-back on the 1400).
//   ML1100 uploads have 4 pairs (O) and 6 pairs (I) and the ML1400 uploads 6 and 8, which are the slot 0 word counts (PlcForces.Slot0Words).
//   Words past slot 0 would belong to expansion slots, whose position in the force file was never captured, so they are not read.
//   Every upload on the box is unforced (0000/FFFF), so a forced upload was never seen; the decoding of a forced word is the one the
//   online force table already uses.
// - I/O configuration: none of the upload samples has an expansion card (ML1100 O 8 bytes, I 12 bytes; ML1400 O 12, I 16), so no
//   field of the image can be tied to a slot, a card or a scan size. It is not read.
using System.Buffers.Binary;
using Studio500.Core.Plc;

namespace Studio500.Ladder;

public static class UploadFacts
{
    public const string IoNotRead =
        "Logic's upload reader does not bring in an I/O configuration: none of the upload samples has an expansion card (the ML1100 uploads have an 8 byte O file and a 12 byte I file, "
        + "the ML1400 uploads 12 and 16), so no field of the upload image can be tied to a slot, a card or a scan size.";

    public static SourceFacts Read(string dir, IReadOnlyList<DirectoryEntry> entries, byte[] sys0, string? name)
    {
        var f = new SourceFacts { ProcessorName = string.IsNullOrWhiteSpace(name) ? null : name, IoNote = IoNotRead };
        bool ml1400 = Sys0Directory.Is1400(sys0);
        byte[]? Force(int type)
        {
            var e = entries.FirstOrDefault(x => x.Type == type && x.Size > 0 && x.File >= 0);
            if (e is null) return null;
            var fn = Directory.GetFiles(dir).Select(Path.GetFileName).FirstOrDefault(n => n is not null && n.StartsWith($"file{e.File:00}_type{e.Type:x2}", StringComparison.OrdinalIgnoreCase));
            return fn is null ? null : File.ReadAllBytes(Path.Combine(dir, fn));
        }
        var a1 = Force(0xA1); var a2 = Force(0xA2);
        if (a1 is null || a2 is null) { f.ForcesNote = "This upload has no output force file (0xA1) or no input force file (0xA2), so its force table was not read."; return f; }
        var sections = new List<SlcForceSection>(); string? extra = null;
        foreach (var (io, b) in new[] { ('O', a1), ('I', a2) })
        {
            int need = PlcForces.Slot0Words(io, ml1400), have = b.Length / 4;
            if (b.Length % 4 != 0 || have < need)
            { f.ForcesNote = $"The {io} force file is {b.Length} bytes; slot 0 alone needs {need} pairs ({need * 4} bytes), so the force table was not read."; return f; }
            if (have > need) extra = $"The {io} force file has {have - need} word(s) past slot 0 (expansion slots); their position in the file was never captured, so only slot 0 is read.";
            sections.Add(new SlcForceSection(io + ":00", io, 0, Enumerable.Range(0, need)
                .Select(w => (w, (int)BinaryPrimitives.ReadUInt16LittleEndian(b.AsSpan(4 * w)), (int)BinaryPrimitives.ReadUInt16LittleEndian(b.AsSpan(4 * w + 2)))).ToList()));
        }
        f.Forces = sections; f.ForcesCovered = new HashSet<(char, int)> { ('O', 0), ('I', 0) };
        f.ForcesNote = "Slot 0 only: an upload's force files are read back from the processor, and the words past slot 0 (expansion slots) were never mapped." + (extra is null ? "" : " " + extra);
        return f;
    }
}
