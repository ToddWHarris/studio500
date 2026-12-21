using System.Globalization;
using Studio500.Ladder;

namespace Studio500Emulator;

/// <summary>
/// Thin adapter around Studio500.Ladder (LadderApi). This project does not keep
/// its own program model or .SLC parser. See src/docs/ladder-share.md.
/// Studio500.Ladder is referenced only; it is not edited from this tree.
/// </summary>
public static class ProgramLoader
{
    public static readonly IReadOnlySet<string> SupportedMnemonics = new HashSet<string>(StringComparer.Ordinal)
    {
        "XIC", "XIO", "ONS", "LES",
        "OTE", "OTU", "OTL", "MOV", "ADD", "JSR", "RES",
        "TON", "CTU", "CTD", "END",
        // station programs (24 Nov 2026), 1766-RM001J ch. 9 and 10. See ScanEngine.StudioInstructions.cs.
        "EQU", "NEQ", "GRT", "GEQ", "LEQ", "CLR", "MUL", "DIV",
        // .RSS rung coverage (7 Dec 2026), 1766-RM001J ch. 10-12. See ScanEngine.Logic.cs (word operands only).
        "AND", "OR", "XOR", "NOT", "NEG", "ABS", "SQR", "SCP", "TOD", "FRD", "CPT",
        // ST file support (19 Dec 2026): COP for the alarm display string.
        "COP",
    };

    /// <summary>Present in the model, but the emulator refuses them (opcodes not decoded).</summary>
    public static readonly IReadOnlySet<string> UnsupportedTimerMnemonics = new HashSet<string>(StringComparer.Ordinal)
    {
        "TOF", "RTO",
    };

    /// <summary>Load an .SLC or an upload folder via LadderApi.Load. Errors from Verify refuse the program.</summary>
    public static LadderProgram Load(string path)
    {
        var program = LoadWithStOperands(path);
        var errors = LadderApi.Verify(program).Where(i => i.Severity == Severity.Error)
            // ST operands carry the StFiles.StChar marker, which the shared verifier cannot name: it reports
            // "data file <marker>9 does not exist" and "SLC serialization failed". Those ST-only messages are
            // not program errors. Ranges are checked by the scan engine when the address is resolved.
            .Where(i => !i.ToString()!.Contains(StFiles.StChar))
            .ToList();
        if (errors.Count > 0)
            throw new InvalidOperationException("LadderApi.Verify reported errors (program will not run):\n" + string.Join("\n", errors));
        return program;
    }

    /// <summary>
    /// LadderApi.Load, with ST (string) rung operands rewritten to placeholders first and restored after
    /// parsing (StFiles). Upload folders are loaded unchanged.
    /// </summary>
    public static LadderProgram LoadWithStOperands(string path)
    {
        if (Directory.Exists(path)) return LadderApi.Load(path);
        string raw = System.Text.Encoding.Latin1.GetString(File.ReadAllBytes(path));
        var (text, refs) = StFiles.RewriteSlcText(raw);
        if (refs.Count == 0) return LadderApi.Load(path);
        var program = SlcFormat.Parse(text, path);
        StFiles.RestoreOperands(program, refs);
        return program;
    }

    public static List<string> UnmappedMnemonics(LadderProgram program)
    {
        var found = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var file in program.Files)
        {
            foreach (var rung in file.Rungs)
            {
                foreach (var (ins, _) in LadderApi.Walk(rung.Elements))
                {
                    if (!SupportedMnemonics.Contains(ins.Mnemonic))
                        found.Add(ins.Mnemonic);
                }
            }
        }
        return found.ToList();
    }

    /// <summary>
    /// Copy Studio500.Ladder data-table words into the emulator image, growing files as needed
    /// (r4 T4 is 10 elements / 60 bytes, larger than the BENCH_R0 12-byte file).
    /// O, I and S are skipped: the .SLC has no I/O DATA section (ladder-share.md),
    /// and the emulator owns S2 (Remote Run and first-scan bit). Timer elements
    /// referenced by the program are also reserved so a short T file cannot drop T4:3-5.
    /// </summary>
    public static void ImportData(LadderProgram program, DataTableImage data)
    {
        foreach (var df in program.Data.Values)
        {
            if (df.FileType is 'O' or 'I' or 'S') continue;
            bool isSt = df.TypeName == "ST";
            int type;
            if (isSt) type = BenchFiles.TypeST;
            else if (!TryPcccType(df.FileType, out type)) continue;
            data.EnsureSize(df.FileNumber, type, df.Words.Count * 2);
            int wpe = df.WordsPerElement;
            for (int i = 0; i < df.Words.Count; i++)
            {
                int elem = wpe == 0 ? i : i / wpe;
                int sub = wpe == 0 ? 0 : i % wpe;
                ushort w = (ushort)(df.Words[i] & 0xFFFF);
                // ST character words: Studio500.Ladder stores character 0 in the low byte; the ML1400 stores it in the
                // upper byte (1766-RM001J p. 241 Table 141). .LEN (sub 0) is not swapped.
                if (isSt && sub != 0) w = StFiles.SwapCharacterBytes(w);
                data.SetWord(df.FileNumber, type, elem, sub, w);
            }
        }
        EnsureTimerElements(program, data);
        ApplyTimerOpcodeCtl(program, data);
    }

    /// <summary>
    /// CTL bits 8/9 follow the TON opcode time base for timers used in the program
    /// (FileTypes.WithTimerCtlTimeBase). Call after load so comms writes are ignored
    /// and the bits stay mirrored to the instruction.
    /// </summary>
    public static void ApplyTimerOpcodeCtl(LadderProgram program, DataTableImage data)
    {
        foreach (var file in program.Files)
        {
            foreach (var rung in file.Rungs)
            {
                foreach (var (ins, _) in LadderApi.Walk(rung.Elements))
                {
                    if (ins.Mnemonic != "TON" || ins.Operands.Count == 0) continue;
                    var op = ins.Operands[0];
                    if (!op.IsAddress || op.FileType != 'T') continue;
                    ushort bits = (ushort)FileTypes.WithTimerCtlTimeBase(0, ins.TimeBase);
                    data.SetTimerOpcodeCtl(op.FileNumber, op.Element, bits);
                }
            }
        }
    }

    static void EnsureTimerElements(LadderProgram program, DataTableImage data)
    {
        foreach (var file in program.Files)
        {
            foreach (var rung in file.Rungs)
            {
                foreach (var (ins, _) in LadderApi.Walk(rung.Elements))
                {
                    foreach (var op in ins.Operands)
                    {
                        if (!op.IsAddress || op.FileType != 'T') continue;
                        data.EnsureSize(op.FileNumber, BenchFiles.TypeT, (op.Element + 1) * 6);
                    }
                }
            }
        }
    }

    public static bool TryPcccType(char fileType, out int type)
    {
        type = fileType switch
        {
            'O' => BenchFiles.TypeO,
            'I' => BenchFiles.TypeI,
            'S' => BenchFiles.TypeS,
            'B' => BenchFiles.TypeB,
            'T' => BenchFiles.TypeT,
            'C' => BenchFiles.TypeC,
            'R' => BenchFiles.TypeR,
            'N' => BenchFiles.TypeN,
            'F' => BenchFiles.TypeF,
            StFiles.StChar => BenchFiles.TypeST,
            _ => -1,
        };
        return type >= 0;
    }

    public static int PcccType(char fileType)
        => TryPcccType(fileType, out int t) ? t : throw new InvalidOperationException($"no PCCC type for file type {fileType}");

    public static int ReadImmediate(Operand op)
    {
        if (op.Kind is not (OperandKind.Immediate or OperandKind.Constant))
            throw new InvalidOperationException("immediate operand required");
        if (string.IsNullOrEmpty(op.Value) || !int.TryParse(op.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int n))
            throw new InvalidOperationException("cannot parse immediate '" + op.Value + "'");
        return n;
    }

    /// <summary>Build a one-rung test program in the Studio500.Ladder model.</summary>
    public static LadderProgram OneRung(params LadderElement[] elements)
    {
        var rung = new Rung(0, elements);
        var file = new ProgramFile(2, "TEST", new[] { rung });
        return new LadderProgram("test", "ML1100", new[] { file }, new Dictionary<string, DataFile>());
    }
}
