using System.Text;

namespace Studio500Emulator.MachineSim;

/// <summary>
/// MicroLogix 1400 (Bulletin 1766) processor model. the owner approved 24 Nov 2026, 6:17 PM ET (America/New_York):
/// build it from the manuals and his files, every 1400-specific behavior labelled UNVERIFIED. There is no 1400 on
/// the bench, so nothing here is real-PLC verified. Selected only with --catalog 1766-L32xxx (or an ioConfig that
/// names a 1766 catalog) and an explicit allowUnverified1400; the default stays 1763-L16BWA.
///
/// Sources (line numbers are lines in references/micrologix-1400/txt extracts):
///   UM = 1766-UM001P-EN-P (March 2024), RM = 1766-RM001J-EN-P (June 2023).
///   Six catalogs: RM Table 1 lines 847-874 (p. 19); UM lines 557-585 (p. 13-14).
///   20 DI / 12 DO, 4 AI / 2 AO on BWAA, AWAA, BXBA only: UM lines 512-515 (p. 13).
///   Analog inputs are input words 4-7, analog outputs output words 4-5: RM lines 1449-1451, 1517-1520 (p. 28-29).
///   Analog raw 0-4095: RM lines 1492-1506; UM lines 6568-6570, 6596.
///   Up to seven 1762 modules: UM lines 616-618 (p. 15); RM lines 893-895. Slots 1-7, slot 0 embedded: RM lines 900-901.
///   Word number 0-255, bit 0-15, word delimiter needed above bit 15: RM Table 8 lines 1349-1362 (p. 26).
///   Function files HSC, PTOX, PWMX, STI, EII, RTC, MMI, BHI, CS0, CS2, IOS, DLS, LCD, ES1: RM Table 10 lines 1700-1732 (p. 33).
/// I:0 8 words / O:0 6 words: RSLogix exports, not a manual table. the owner's station A SLC
///     (a station .SLC export, slc-20261124) line 5 "SCAN_IN 8 SCAN_OUT 6" and DATA I:0 (8 words, line 1114),
/// DATA O:0 (6 words, line 1107); also source/1121/backup_1400/UNTITLED.SLC line 5. Matches the suite's SimIoLayout.L32.
///   S2 66 words: station A SLC DATA S:0, lines 1123-1130 (S:0 through S:65).
/// </summary>
public static class Ml1400Model
{
    public const string Family = "1766";
    public const string LabelBench = "PARTLY VERIFIED (1766-L32BWA A/2.00: identity, diag reply, S2, force table sizes, mode, upload and download are from captures of the bench unit; everything else in Unknowns is from manuals and RSLogix exports)";
    public const string Label = "UNVERIFIED (MicroLogix 1400 model from manuals and the owner's RSLogix exports; no 1400 on the bench, not real-PLC verified)";

    /// <summary>RM Table 1 lines 847-874; UM lines 557-585. Historical 1766-L32BBB (UM Table 1 lines 683-692) is not accepted: UNKNOWN.</summary>
    public static readonly string[] Catalogs = { "1766-L32BWA", "1766-L32AWA", "1766-L32BXB", "1766-L32BWAA", "1766-L32AWAA", "1766-L32BXBA" };
    /// <summary>UM lines 512-515: embedded analog on these three only. (UM Appendix A "/A" heading conflict: sources doc UNKNOWN item 8.)</summary>
    public static readonly string[] AnalogCatalogs = { "1766-L32BWAA", "1766-L32AWAA", "1766-L32BXBA" };

    /// <summary>UM lines 616-618; RM lines 893-895, 900-901.</summary>
    public const int MaxExpansion = 7;
    /// <summary>RSLogix exports (see class comment). UNVERIFIED.</summary>
    public const int EmbeddedInputWords = 8, EmbeddedOutputWords = 6;
    /// <summary>12-bit, RM lines 1492-1506; UM 6568-6570, 6596.</summary>
    public const int AnalogRawMin = 0, AnalogRawMax = 4095;
    /// <summary>66 words in the station A SLC DATA S:0 (lines 1123-1130). Real 1400 S2 length is UNKNOWN (sources doc section 4).</summary>
    public const int S2Bytes = 132;

    /// <summary>RM Table 10 lines 1700-1732 (p. 33). Same 14 appear as DATA sections in the station A SLC (lines 1287-1436).
    /// Only RTC:0 word reads are emulated (ScanEngine.StudioInstructions); the rest are listed, not modelled.</summary>
    public static readonly string[] FunctionFiles = { "HSC", "PTOX", "PWMX", "STI", "EII", "RTC", "MMI", "BHI", "CS0", "CS2", "IOS", "DLS", "LCD", "ES1" };

    /// <summary>
    /// Status words copied from a 1766 .SLC DATA S:0 when the 1766 model loads it: S:57 OS catalog, S:58 OS series,
    /// S:59 OS FRN, S:60 processor catalog, S:61 processor series, S:62 processor revision, S:63 user program type,
    /// S:64 compiler revision (names: RM Table 196 lines 25666-25719, 26579-26638). The encoding of each word for a
    /// 1766 is UNKNOWN; the values are what RSLogix saved in the owner's export, not power-up values read from a 1400.
    /// S:1 is also copied (the station A export saves 38 = 0x0026, the same Remote Run value as the 1100 bench).
    /// </summary>
    public static readonly int[] SeededStatusWords = { 1, 57, 58, 59, 60, 61, 62, 63, 64 };

    public static bool IsFamily(string? catalogOrProcessor)
    {
        if (string.IsNullOrWhiteSpace(catalogOrProcessor)) return false;
        string t = catalogOrProcessor.Trim().ToUpperInvariant();
        return t.StartsWith("1766", StringComparison.Ordinal) || t.StartsWith("BUL.1766", StringComparison.Ordinal) || t.Contains("MICROLOGIX 1400", StringComparison.Ordinal);
    }

    public static bool IsKnownCatalog(string catalog) => Catalogs.Contains(catalog.Trim().ToUpperInvariant(), StringComparer.Ordinal);
    public static bool HasAnalog(string catalog) => AnalogCatalogs.Contains(catalog.Trim().ToUpperInvariant(), StringComparer.Ordinal);

    /// <summary>
    /// Embedded slot 0 words. Masks and kinds match the suite's Studio500.Sim SimIoLayout.L32 (Ml1100SimLoader refuses any disagreement).
    /// I:0.0 DI 0-15 and I:0.1/0-3 DI 16-19 (derived from RM 1358-1362; UNVERIFIED). O:0.0 DO 0-11 (UM 512-515).
    /// I:0.2-0.3 and O:0.1-0.3 are not described in the manuals: Reserved. Analog words only on the A catalogs.
    /// </summary>
    public static (IoWord[] In, IoWord[] Out) Embedded(string catalog)
    {
        bool analog = HasAnalog(catalog);
        IoWord Ai(int ch) => analog
            ? IoWord.Analog(AnalogRawMin, AnalogRawMax, $"I:0.{4 + ch} embedded AI channel {ch} (1766-RM001J lines 1449-1451; UNVERIFIED)")
            : IoWord.Reserved($"I:0.{4 + ch} (this catalog has no embedded analog inputs)");
        IoWord Ao(int ch) => analog
            ? IoWord.Analog(AnalogRawMin, AnalogRawMax, $"O:0.{4 + ch} embedded AO channel {ch} (1766-RM001J lines 1517-1520; UNVERIFIED)")
            : IoWord.Reserved($"O:0.{4 + ch} (this catalog has no embedded analog outputs)");
        return (
            new[]
            {
                IoWord.Discrete(0xFFFF, "I:0.0 embedded DI 0-15 (1766)"),
                IoWord.Discrete(0x000F, "I:0.1 embedded DI 16-19 (terminals I/16-I/19; UNVERIFIED placement)"),
                IoWord.Reserved("I:0.2 (not in 1766 manuals; UNKNOWN)"),
                IoWord.Reserved("I:0.3 (not in 1766 manuals; UNKNOWN)"),
                Ai(0), Ai(1), Ai(2), Ai(3),
            },
            new[]
            {
                IoWord.Discrete(0x0FFF, "O:0.0 embedded DO 0-11 (1766)"),
                IoWord.Reserved("O:0.1 (not in 1766 manuals; UNKNOWN)"),
                IoWord.Reserved("O:0.2 (not in 1766 manuals; UNKNOWN)"),
                IoWord.Reserved("O:0.3 (not in 1766 manuals; UNKNOWN)"),
                Ao(0), Ao(1),
            });
    }

    // ---- Identity: nothing below is sourced for a 1766. Placeholders, clearly labelled. ----
    // Library search (ml1400-model-sources.md section 6.2): no CIP product code, device type, revision, status or
    // product-name format for any 1766 controller. 1766-UM001P line 716 only says a List Identity anomaly was fixed.
    // The 1100 values (vendor 1, device type 0x0C, product 185, rev 2.9, status 04 00, "1763-L16BWA B/9.00") are
    // bench captures of a 1763 and are NOT reused as if they were 1400 facts.
    public const ushort IdentityVendorPlaceholder = 0x0001;      // UNKNOWN for 1766; 1 is the 1100 bench value, placeholder
    public const ushort IdentityDeviceTypePlaceholder = 0x000C;  // UNKNOWN for 1766; 0x0C is the 1100 bench value, placeholder
    public const ushort IdentityProductCodePlaceholder = 0x0000; // UNKNOWN for 1766; 0 = placeholder, not a real product code
    public const byte IdentityRevMajorPlaceholder = 0, IdentityRevMinorPlaceholder = 0; // UNKNOWN (FRN of station A UNKNOWN)
    public const ushort IdentityStatusPlaceholder = 0x0000;      // UNKNOWN
    /// <summary>Emulator policy, not a PLC fact (same as DownloadController.EmulatorSerial "EMU1").</summary>
    public const uint IdentitySerialPlaceholder = 0x31554D45;
    /// <summary>Starts with the catalog so the suite's SimHostIdentity family check ("1766-") works. Real 1400 name format UNKNOWN.</summary>
    public static string ProductNamePlaceholder(string catalog) => catalog.Trim().ToUpperInvariant() + " EMU UNVERIFIED";

    /// <summary>ENIP List Identity (0x63) reply with the placeholder identity above. Same CPF framing as the 1100 reply.</summary>
    public static byte[] ListIdentityReplyPlaceholder(byte[] hdr, int port, string catalog)
    {
        var d = new List<byte> { 0x01, 0x00, 0x00, 0x02, (byte)(port >> 8), (byte)port, 127, 0, 0, 1, 0, 0, 0, 0, 0, 0, 0, 0 };
        d.AddRange(BitConverter.GetBytes(IdentityVendorPlaceholder));
        d.AddRange(BitConverter.GetBytes(IdentityDeviceTypePlaceholder));
        d.AddRange(BitConverter.GetBytes(IdentityProductCodePlaceholder));
        d.Add(IdentityRevMajorPlaceholder); d.Add(IdentityRevMinorPlaceholder);
        d.AddRange(BitConverter.GetBytes(IdentityStatusPlaceholder));
        d.AddRange(BitConverter.GetBytes(IdentitySerialPlaceholder));
        var name = Encoding.ASCII.GetBytes(ProductNamePlaceholder(catalog));
        d.Add((byte)name.Length); d.AddRange(name); d.Add(0x00);
        var body = new List<byte> { 0x01, 0x00, 0x0C, 0x00, (byte)d.Count, (byte)(d.Count >> 8) };
        body.AddRange(d);
        var pkt = new byte[24 + body.Count];
        pkt[0] = 0x63; pkt[2] = (byte)body.Count; pkt[3] = (byte)(body.Count >> 8);
        Buffer.BlockCopy(hdr, 12, pkt, 12, 8);
        body.CopyTo(pkt, 24);
        return pkt;
    }

    /// <summary>Reported in /health "model" and in the notes. Each item needs a real 1400 (or a manual we do not have).</summary>
    public static readonly string[] Unknowns =
    {
        "CIP List Identity, 06 03 diag reply, SYS 0 / file layout, S2 (66 words), force table sizes (tA2 32 B, tA1 24 B), mode 0x80 01 / 06 and the 62 step download: VERIFIED against the bench 1766-L32BWA A/2.00 (captures 2 Dec and 4 Dec 2026). Not verified: any other 1766 catalog (identity product name and product code come from the 1766-L32BWA unit only)",
        "Serial number: each emulator instance has its own (from --serial, NAME.controller.json, or a generated 454Dxxxx value kept in the Studio 500 state directory). The bench serial 404F03C6 is used only when a bench 1400 image or profile is chosen, never as the default for a station program ",
        "Download refusals (wrong checksum, missing file, wrong order beyond the missing-file case) and mode 0x80 07 / 08: never sent to the bench; the emulator refuses mode 07 / 08 and a download that does not cover every file, behavior UNVERIFIED",
        "Clear Processor Memory and PCCC online edit (0xA9) on a 1400: never captured; refused on the 1766 model (the admin API online edit of 1.3.0 still works)",
        "I:0 8 / O:0 6 word counts match the bench tA2 / tA1 sizes; I:0.1/0-3 placement, I:0.2-0.3 and O:0.1-0.3 meaning: not in the manuals, shown as reserved",
        "Force OFF of an input and any force on an output or on an expansion slot over PCCC: the I:0/0 ON, OFF and remove frames are bench captured; outputs and expansion slots are not",
        "S:57-S:64 encoding for a 1766 and power-up values: the bench S2 bytes are served as captured in image mode; in .SLC mode the values saved in the RSLogix export are copied",
        "Catalog suffix and FRN of station A: not in the RSS or SLC. The bench unit is a 1766-L32BWA and the launcher passes --catalog 1766-L32BWA explicitly; the emulator does not guess it",
        "PCCC file type bytes for ST, A, L, MG, PD, PLS, RI, RIX and function files on a 1400: UNKNOWN",
        "Function files other than RTC:0 word reads (HSC, PTOX, PWMX, STI, EII, MMI, BHI, CS0, CS2, IOS, DLS, LCD, ES1): listed, not modelled",
        "Ladder from an uploaded image runs only when every opcode and operand is one proven by cap1 / cap2 (XIC, XIO, OTE, OTL, OTU, TON, CTU, RES, LES, JSR, END, ...); otherwise the image is served and downloads work but the ladder is not scanned and /health says why",
        "Expansion-slot PCCC addressing (element = slot): proven only by the 1100 SLOTS.SLC export and loopback tests, not on hardware; the station A program's three expansion cards are shown from the file, not read from a 1400",
    };

}
