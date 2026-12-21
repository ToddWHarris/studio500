namespace Studio500Emulator;

/// <summary>
/// Data-file sizes and PCCC type bytes taken from the BENCH_R0 d2 / 230839 upload
/// (captures/pccc-decode.md, "Data-table files in the upload"). B10, B11 and B12
/// are part of that image and are required to run BENCH_R0 (SIM_SHIM), so they are
/// included even though the v1 task list named O through F8.
/// </summary>
public static class BenchFiles
{
    // Official PCCC type bytes observed in the upload (pccc-decode.md).
    public const int TypeO = 0x82;
    public const int TypeI = 0x83;
    public const int TypeS = 0x84;
    public const int TypeB = 0x85;
    public const int TypeT = 0x86;
    public const int TypeC = 0x87;
    public const int TypeR = 0x88;
    public const int TypeN = 0x89;
    public const int TypeF = 0x8A;
    /// <summary>String file ST, 42 words per element (1766-RM001J p. 241). Added 19 Dec 2026 for alarm display strings.</summary>
    public const int TypeST = 0x8D;

    // Sizes in bytes from the upload table.
    public const int O0Bytes = 8;
    public const int I1Bytes = 12;
    public const int S2Bytes = 132;
    public const int B3Bytes = 4;
    public const int T4Bytes = 12;
    public const int C5Bytes = 6;
    public const int R6Bytes = 6;
    public const int N7Bytes = 2;
    public const int F8Bytes = 4;
    public const int B10Bytes = 2;
    public const int B11Bytes = 2;
    public const int B12Bytes = 2;

    // ---- Cleared processor (capture: after Clear Processor Memory,
    // then going back online). Program files SYS0, SYS1, LAD 2 with only END; data files O0 I1 S2
    // B3 T4 C5 R6 N7; no F8, B10, B11, B12. Element counts not visible in the screenshot.
    // O0 / I1: 4 and 6 words, the 1763-L16 embedded image (BENCH_R0 upload, IoLayout; analog
    // inputs at I:0.4 and I:0.5, 1763-RM001D lines 1309-1313). Same catalog, hardware-sized.
    // S2: 66 words (132 bytes), as in every 1100 upload and in source/ML1100.RSS. S2 sits below
    //     SYS 0 at a fixed address (0x4CC0), so the cleared SYS 0 lists it at 132 B. 1763-RM001D
    //     p. 466 lists S:0 through S:64 (65 words); the 66th word is UNKNOWN. (Was 130 at 4:24 PM.)
    // B3, T4, C5, R6, N7: no default element count in 1763-RM001D or the capture (UNKNOWN).
    //     Minimum is 1 element (B/N = 2 bytes, T/C/R = 6 bytes).
    public const int ClearedS2Bytes = 132;
    public const int ClearedB3Bytes = 2;
    public const int ClearedT4Bytes = 6;
    public const int ClearedC5Bytes = 6;
    public const int ClearedR6Bytes = 6;
    public const int ClearedN7Bytes = 2;

    /// <summary>Observed Remote Run value of S2:1 in the 22 Nov captures (0x0026).</summary>
    public const ushort RemoteRunS21 = 0x0026;

    /// <summary>
    /// TODO: processor time-base encoding is unknown (open question;
    /// 1763-RM001D p. 168 does not say where the time base is stored). v1 uses 0.01 s
    /// for TON/TOF/RTO, which is the time base of both BENCH_R0 timers.
    /// </summary>
    public const double TimeBaseSeconds = 0.01;

    /// <summary>TODO: algorithm that produces program checksum 0x0CD8 (SYS 0 offset 0x2A) is unknown.</summary>
    public const ushort ProgramChecksumTodo = 0x0CD8;

    public static int ElementBytes(int pcccType) => pcccType switch
    {
        TypeO or TypeI or TypeS or TypeB or TypeN => 2,
        TypeT or TypeC or TypeR => 6,
        TypeF => 4,
        TypeST => 84,
        _ => 2,
    };

    public static bool TryGetFile(int file, int type, out int sizeBytes)
    {
        sizeBytes = (file, type) switch
        {
            (0, TypeO) => O0Bytes,
            (1, TypeI) => I1Bytes,
            (2, TypeS) => S2Bytes,
            (3, TypeB) => B3Bytes,
            (4, TypeT) => T4Bytes,
            (5, TypeC) => C5Bytes,
            (6, TypeR) => R6Bytes,
            (7, TypeN) => N7Bytes,
            (8, TypeF) => F8Bytes,
            (10, TypeB) => B10Bytes,
            (11, TypeB) => B11Bytes,
            (12, TypeB) => B12Bytes,
            _ => -1,
        };
        return sizeBytes >= 0;
    }
}
