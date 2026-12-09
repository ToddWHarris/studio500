// Copyright (c) Bartlow Enterprises. All rights reserved.
// Stable entry points for other .NET 10 projects that reference Studio500.Ladder,
// first of all the team's ML1100 emulator (plan 2026-11-23, the owner's yes).
// One program model for the editor and the emulator: do not fork it. See
// docs/ladder-share.md. No network code and no package references here.
namespace Studio500.Ladder;

public static class LadderApi
{
    /// <summary>Bumped when anything listed in docs/ladder-share.md as stable changes shape.</summary>
    public const int Version = 1;

    /// <summary>Loads an RSLogix 500 .SLC export. EAS and RUNGS.txt are optional documentation sidecars.</summary>
    public static LadderProgram LoadSlc(string slcPath, string? easPath = null, string? rungsTxtPath = null)
    {
        var p = SlcFormat.Load(slcPath, easPath, rungsTxtPath);
        StatusFile.EnsureOfflineDefaults(p);
        // NAME.controller.json (ControllerSidecar): the catalog number the .SLC header cannot carry. Ignored when it does not fit.
        if (ControllerSidecar.TryRead(slcPath) is { } cat && ControllerCatalog.CheckFits(p, cat) is null) p.ControllerCatalog = cat;
        DataFileSidecar.Load(p, slcPath);   // NAME.fileprops.json: Data/Program File Properties (items 10, 13)
        return p;
    }

    /// <summary>Loads a PcccUpload output folder (file00_type02_sys.bin, fileNN_type22_*.bin, data file blobs).</summary>
    public static LadderProgram LoadUpload(string folder, Documentation? docs = null)
        => BinaryCodec.LoadImage(folder, docs);

    /// <summary>A folder loads as an upload image, a file as .SLC, with .EAS and _RUNGS.txt next to it
    /// when present (same-name or a prefix of the .SLC base name; see DocsLoader.FindSidecars).</summary>
    public static LadderProgram Load(string path)
    {
        if (Directory.Exists(path))
        {
            if (!IsUploadFolder(path) && !IsMl1400UploadFolder(path))
                throw new FileNotFoundException(NotUploadFolderMessage(path));
            return LoadUpload(path);
        }
        if (Studio500.Core.Studio.LogicProjectArchive.IsProjectPath(path))
            return LogicProject.Open(path).Program;   // native project (.s5l)
        var (eas, rungs) = DocsLoader.FindSidecars(path);
        return LoadSlc(path, eas, rungs);
    }

    /// <summary>True when the folder has the PcccUpload SYS 0 blob (file00_type02_*.bin).</summary>
    public static bool IsUploadFolder(string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || !Directory.Exists(path)) return false;
        return Directory.EnumerateFiles(path)
            .Select(Path.GetFileName)
            .Any(n => n is not null && n.StartsWith("file00_type02", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>True when the folder has an ML1400 upload's SYS 0 blob (file00_type03_*.bin). Kept apart from IsUploadFolder, which the
    /// ML1100 download paths use, so a 1400 folder is opened and compared but never used as an 1100 download base.</summary>
    public static bool IsMl1400UploadFolder(string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || !Directory.Exists(path)) return false;
        return Directory.EnumerateFiles(path).Select(Path.GetFileName)
            .Any(n => n is not null && n.StartsWith("file00_type03", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Why a program loaded from an upload must stay read-only: it has rungs Logic could not decode (kept as placeholders).
    /// Null when every rung was decoded.</summary>
    public static string? UploadReadOnlyReason(LadderProgram p)
    {
        int n = p.Files.Sum(f => f.Rungs.Count(r => r.RawBody is not null));
        return n == 0 ? null
            : $"READ-ONLY: this ML1400 upload has {n} rung(s) Logic could not decode from the proven encodings. They are shown as placeholders with their raw bytes, "
              + "so editing, Save As and download are refused (a saved copy would lose those rungs). The upload files are not changed.";
    }

    public static string NotUploadFolderMessage(string path) =>
        path + " is not an upload set. A PcccUpload folder contains file00_type02_sys.bin (ML1100) or file00_type03_sys.bin (ML1400) and the other fileNN_typeXX_*.bin blobs from a processor upload. " +
        "Comms > Upload reads that set from the selected driver and node (read-only 0xA2). " +
        "File > Open upload folder is only for a folder that already has those files.";

    /// <summary>Letters, digits, '_', '-' and '.' only, up to 64 characters. Fallback "Upload".</summary>
    public static string SafeProjectName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return "Upload";
        var chars = new System.Text.StringBuilder();
        foreach (var c in name.Trim())
        {
            if (char.IsAsciiLetterOrDigit(c) || c is '_' or '-' or '.') chars.Append(c);
            else if (c is ' ') chars.Append('_');
        }
        var s = chars.ToString().Trim('.', '_', '-');
        if (s.Length == 0) return "Upload";
        if (s.Length > 64) s = s[..64];
        return s;
    }

    /// <summary>
    /// After a binary upload, attach a real ML1100 or ML1400 START/SLOT header (from BlankProgram,
    /// taken from RSLogix exports) and a DATA section order so Save As .SLC can run. Does not invent
    /// a processor: uses InstructionSets.ProcessorOf, then an optional hint such as the connection type.
    /// </summary>
    public static void PrepareUploadedProgramForSave(LadderProgram program, string? processorHint = null)
    {
        var proc = InstructionSets.ProcessorOf(program);
        if (proc is null && !string.IsNullOrWhiteSpace(processorHint))
        {
            var t = processorHint;
            if (t.Contains("1763", StringComparison.OrdinalIgnoreCase) || t.Contains("1100", StringComparison.OrdinalIgnoreCase)) proc = "ML1100";
            else if (t.Contains("1766", StringComparison.OrdinalIgnoreCase) || t.Contains("1400", StringComparison.OrdinalIgnoreCase)) proc = "ML1400";
        }
        if (proc is "ML1100" or "ML1400")
        {
            var tmpl = BlankProgram.Create(proc, SafeProjectName(program.Name) is { Length: > 0 } n ? n : proc);
            if (string.IsNullOrWhiteSpace(program.SlcHeaderText))
                SlcFormat.AdoptHeader(program, tmpl);
            program.ProcessorOverride ??= proc;
        }
        if (program.DataOrder.Count == 0)
        {
            foreach (var df in program.Data.Values.OrderBy(d => d.FileNumber))
            {
                string name = df.FileType is 'O' or 'I' or 'S'
                    ? $"{df.FileType}:0"
                    : $"{df.FileType}{df.FileNumber}:0";
                program.DataOrder.Add(name);
            }
        }
        else
        {
            foreach (var df in program.Data.Values.OrderBy(d => d.FileNumber))
            {
                string name = df.FileType is 'O' or 'I' or 'S'
                    ? $"{df.FileType}:0"
                    : $"{df.FileType}{df.FileNumber}:0";
                if (!program.DataOrder.Contains(name)) program.DataOrder.Add(name);
            }
        }
    }

    /// <summary>Instruction layouts and operand roles (1763-RM001D), keyed by mnemonic.</summary>
    public static IReadOnlyDictionary<string, InstructionSpec> Instructions => InstructionTable.All;

    /// <summary>The editor's Verify (F7) checks. Errors mean the program should not be run or saved.</summary>
    public static List<VerifyIssue> Verify(LadderProgram program) => ProgramVerifier.Verify(program, program.AddressMap);

    /// <summary>Every instruction in a rung list, in scan order, with the element list that owns it (branches included).</summary>
    public static IEnumerable<(Instruction Ins, List<LadderElement> Owner)> Walk(List<LadderElement> elements) => ProgramVerifier.Walk(elements);

    // ---- Download file image (v1 addition, 2026-11-23 8:30 AM ET; additive) ----

    /// <summary>
    /// Build the complete downloadable file image (every typed file RSLogix wrote in capture i, in that order) from
    /// <paramref name="program"/> and the upload folder it must match (<paramref name="baseUploadFolder"/>, a PcccUpload
    /// output). Ladder files are encoded from the program, standard data files come from its data words, and SYS 0, 0x24,
    /// 0x47, 0x49, 0x60, 0x69, 0x61, 0x6C, A1, A2 and E* are reused from the base unchanged. Fails closed with
    /// <see cref="DownloadImageException"/> (all reasons listed, nothing partial) when the program does not pass Verify,
    /// uses an unobserved encoding (TOF, RTO, other opcodes), has a ladder file that is not byte-identical to the base
    /// (the LAD directory tails and the program checksum cannot be rebuilt), or changes the file set, a data file size or
    /// the program name. Data word values may differ from the base and are listed in DataDifferences.
    /// OFFLINE: builds bytes only; nothing is sent. With useBaseForMissingDataFiles, data files the program lacks
    /// (for example O0, I1, S2 from an .SLC) are copied from the base and marked BaseCopy.
    /// </summary>
    public static DownloadImage BuildDownloadImage(LadderProgram program, string baseUploadFolder, bool useBaseForMissingDataFiles = false)
        => DownloadImageBuilder.Build(program, baseUploadFolder, useBaseForMissingDataFiles);

    /// <summary>
    /// As above, plus <paramref name="allowRungChanges"/>: ladder files may differ from the base (same program files, any
    /// sizes within DownloadImageBuilder.MaxLadderGrowth). SYS 0 (LAD sizes, addresses, tails, program checksum 0x2A) and
    /// type 0x24 (end-of-image words, tail) are then rebuilt by <see cref="Sys0Image"/> and marked Rebuilt. The base must
    /// first pass Sys0Image.CheckConsistent (BENCH_R0 checksum seed, tails, 0x24 words, ladder files last in memory), or
    /// the build is refused. Added 2026-11-23, additive. OFFLINE; proven only by rebuilding r2/r3/r4 from each other,
    /// never downloaded.
    /// </summary>
    public static DownloadImage BuildDownloadImage(LadderProgram program, string baseUploadFolder, bool useBaseForMissingDataFiles, bool allowRungChanges)
        => DownloadImageBuilder.Build(program, baseUploadFolder, useBaseForMissingDataFiles, allowRungChanges);

    /// <summary>
    /// As above, plus <paramref name="allowLayoutChanges"/> (implies rung changes): add a program file (next number only),
    /// add a data file into an empty directory slot, or grow/shrink a data table above SYS 0. SYS 0, type 0x24 and every
    /// ladder file (they hold absolute data addresses) are rebuilt by <see cref="Sys0Layout"/>. Ground truth: RSLogix
    /// saves R4_LAD4 and R4_N9 (checksum/seedtest), rebuilt byte-identical. Added 2026-11-23, additive. OFFLINE.
    /// </summary>
    public static DownloadImage BuildDownloadImage(LadderProgram program, string baseUploadFolder, bool useBaseForMissingDataFiles, bool allowRungChanges, bool allowLayoutChanges)
        => DownloadImageBuilder.Build(program, baseUploadFolder, useBaseForMissingDataFiles, allowRungChanges, allowLayoutChanges);

    // ---- Timer time base (v1 additions, 2026-11-23; additive, nothing above changed shape) ----

    /// <summary>TON opcode to time base text: 0x0F = "0.01", 0xA7 = "0.001", 0x56 = "1.0". TOF/RTO opcodes are unknown.</summary>
    public static IReadOnlyDictionary<byte, string> TonTimeBaseOpcodes => BinaryCodec.TonTimeBaseByOpcode;

    /// <summary>Time base of a timer instruction in seconds (0.01, 0.001, 1.0), or null when not a timer or unknown.
    /// Same value as double.Parse(ins.Params["time_base"], InvariantCulture).</summary>
    public static double? TimeBaseSeconds(Instruction ins) => ins.TimeBaseSeconds;

    /// <summary>Time base implied by timer CTL bits 8/9 (secondary; never status bits). "0.01" when neither is set.</summary>
    public static string? TimerCtlTimeBase(int ctl) => FileTypes.TimeBaseFromTimerCtl(ctl);

    /// <summary>Every timer instruction in the program, with its time base and where it came from.</summary>
    public static List<TimerInfo> Timers(LadderProgram program)
    {
        var o = new List<TimerInfo>();
        foreach (var f in program.Files)
            foreach (var r in f.Rungs)
                foreach (var (ins, _) in Walk(r.Elements))
                {
                    if (!InstructionTable.All.TryGetValue(ins.Mnemonic, out var spec) || !spec.IsTimer || ins.Operands.Count == 0) continue;
                    var op = ins.Operands[0];
                    int? ctl = null;
                    if (op.IsAddress && program.Data.TryGetValue(op.DataKey, out var df) && op.Element < df.ElementCount) ctl = df.ElementWords(op.Element)[0];
                    o.Add(new TimerInfo(f.Number, r.Number, ins.Mnemonic, op.Text(), ins.TimeBase, ins.TimeBaseSeconds, ins.TimeBaseSource,
                        ins.Opcode, ctl, ctl is int c ? FileTypes.TimeBaseFromTimerCtl(c) : null));
                }
        return o;
    }
}

/// <summary>One timer instruction. TimeBase/Seconds are null when unknown. CtlTimeBase is the CTL bits 8/9 reading (secondary).</summary>
public sealed record TimerInfo(int File, int Rung, string Mnemonic, string Address, string? TimeBase, double? Seconds,
    TimeBaseSource Source, byte? Opcode, int? Ctl, string? CtlTimeBase);
