using System.Text;

namespace Studio500Emulator.MachineSim;

/// <summary>
/// What the real bench MicroLogix 1400 (1766-L32BWA) told us, byte for byte. Emulator 1.4.0.
/// Source of every value: read only captures of that unit, 2 Dec 2026 (run-1, run-2, run-8) and 4 Dec 2026 (a1 to a7),
/// in lab/bench-1400-20261202 and bench-1400-20261204. The raw replies are kept in
/// data/fixtures/bench1400-captures. Nothing here comes from a manual or is guessed.
///
/// Verified by those captures:
///   List Identity (EtherNet/IP 0x63): vendor 0x0001, device type 0x000E, product code 0x005A, revision bytes 01 02,
///     status 0x0004, serial 0x404F03C6, product name "1766-L32BWA A/2.00" (18 chars). Reply 82 bytes. Repeated 2 Dec 11:42,
///     11:53, 12:31 PM and 4 Dec 9:22 AM, always the same.
///   PCCC diagnostic status (06 03), 25 data bytes, seven replies (as-found, CAP1, CAP2 images; Remote Program, no forces,
///     no fault): byte 1 = 0x00, bytes 2-5 = EE 4A 9F 01, bytes 6-16 = "1766-LEC   ", bytes 17-18 = S2:6, bytes 19-20 = S2:1,
///     bytes 21-22 = SYS 0 word at +0x34 (0x7091 as-found, 0xC910 CAP1, 0x8595 CAP2), byte 23 = 0x9E, byte 24 = 0xFC, byte 25 = 0x01.
///   S2 is 66 words (132 bytes), S2:1 = 0x0021 Remote Program / 0x0026 Remote Run (0x80 01 / 0x80 06, reply STS 0).
///   Force tables: file 0 type 0xA1 is 24 bytes (6 pairs), file 1 type 0xA2 is 32 bytes (8 pairs). Forcing I:0/0 with the 1100
///     frames (0F AB, mask, A, B) works, S2:1 becomes 0x0061 while a force is installed, 0F 63 0F removes all.
///   SYS 0 is file 0 type 0x03; a read of type 0x02 returns STS 0x10. Type 0x48 elem 4 reads 08 00.
///   Download: the 62 step plan (DownloadPlan.Build1766) completes with STS 0 on every step and reads back identical.
/// NOT verified (see Ml1400Model.Unknowns): output forces, the clock, a bad-checksum download, Clear Processor Memory,
///   the diag bytes in Run mode or with forces installed, other 1766 catalogs.
/// </summary>
public static class Ml1400Bench
{
    public const string Catalog = "1766-L32BWA";
    public const ushort Vendor = 0x0001, DeviceType = 0x000E, ProductCode = 0x005A, Status = 0x0004;
    public const byte RevMajor = 0x01, RevMinor = 0x02;
    /// <summary>Serial of the real bench unit (little-endian bytes C6 03 4F 40). Default for the bench catalog; --serial overrides it.</summary>
    public const uint BenchSerial = 0x404F03C6;
    public const string ProductName = "1766-L32BWA A/2.00";

    public static readonly byte[] DiagIdBytes = { 0xEE, 0x4A, 0x9F, 0x01 };
    public const string DiagName = "1766-LEC   ";
    public const byte DiagRam = 0x9E, DiagOwnerNone = 0xFC, DiagTail = 0x01;

    public const int S2Words = 66, S2Bytes = 132;
    public const int OutputForcePairs = 6, InputForcePairs = 8;

    /// <summary>Type 0x48 element 4 as read after a download (cap1 and run-7, run-8, a3).</summary>
    public static readonly byte[] Type48Elem4 = { 0x08, 0x00 };

    public static bool IsBenchCatalog(string? catalog) => string.Equals(catalog?.Trim(), Catalog, StringComparison.OrdinalIgnoreCase);

    /// <summary>The identity the emulator presents. Verified is true only for the bench catalog.</summary>
    public sealed record Identity(ushort VendorId, ushort DeviceTypeId, ushort ProductCodeId, byte RevMaj, byte RevMin, ushort StatusWord, uint SerialNumber, string Name, bool Verified, string Note);

    /// <summary>1766-L32BWA: the captured identity with the given serial (never defaulted here). Any other 1766 catalog: the old placeholder name, still with the instance serial.</summary>
    public static Identity IdentityFor(string catalog, uint serial)
    {
        string note = serial == BenchSerial
            ? "captured from the bench 1400, including its serial 404F03C6 (the emulator is still not that unit; it listens on 127.0.0.1 only)"
            : "captured identity of the bench 1400; serial is this emulator instance's, not the bench unit's";
        if (IsBenchCatalog(catalog))
            return new Identity(Vendor, DeviceType, ProductCode, RevMajor, RevMinor, Status, serial, ProductName, true, note);
        return new Identity(Ml1400Model.IdentityVendorPlaceholder, Ml1400Model.IdentityDeviceTypePlaceholder, Ml1400Model.IdentityProductCodePlaceholder,
            Ml1400Model.IdentityRevMajorPlaceholder, Ml1400Model.IdentityRevMinorPlaceholder, Ml1400Model.IdentityStatusPlaceholder,
            serial, Ml1400Model.ProductNamePlaceholder(catalog), false,
            "placeholder: only 1766-L32BWA A/2.00 was captured; this catalog's identity is not verified");
    }

    /// <summary>List Identity reply: same framing as the captured 82 byte reply; the socket address is the emulator's own (127.0.0.1:port).</summary>
    public static byte[] ListIdentityReply(byte[] hdr, int port, Identity id)
    {
        var d = new List<byte> { 0x01, 0x00, 0x00, 0x02, (byte)(port >> 8), (byte)port, 127, 0, 0, 1, 0, 0, 0, 0, 0, 0, 0, 0 };
        d.AddRange(BitConverter.GetBytes(id.VendorId));
        d.AddRange(BitConverter.GetBytes(id.DeviceTypeId));
        d.AddRange(BitConverter.GetBytes(id.ProductCodeId));
        d.Add(id.RevMaj); d.Add(id.RevMin);
        d.AddRange(BitConverter.GetBytes(id.StatusWord));
        d.AddRange(BitConverter.GetBytes(id.SerialNumber));
        var name = Encoding.ASCII.GetBytes(id.Name);
        d.Add((byte)name.Length); d.AddRange(name); d.Add(0x00);
        var body = new List<byte> { 0x01, 0x00, 0x0C, 0x00, (byte)d.Count, (byte)(d.Count >> 8) };
        body.AddRange(d);
        var pkt = new byte[24 + body.Count];
        pkt[0] = 0x63; pkt[2] = (byte)body.Count; pkt[3] = (byte)(body.Count >> 8);
        Buffer.BlockCopy(hdr, 12, pkt, 12, 8);
        body.CopyTo(pkt, 24);
        return pkt;
    }

    /// <summary>
    /// 06 03 reply in the captured layout. Fields the captures show varying: S2:6, S2:1 and the SYS 0 word at +0x34 (programId).
    /// modeByte and ownerByte are 0x00 and 0xFC in every capture; other values are the 1100 rules and are NOT verified on a 1400.
    /// </summary>
    public static byte[] DiagData(byte modeByte, ushort s26, ushort s21, ushort programId, byte ownerByte)
    {
        var b = new List<byte> { modeByte };
        b.AddRange(DiagIdBytes);
        b.AddRange(Encoding.ASCII.GetBytes(DiagName));
        b.Add((byte)s26); b.Add((byte)(s26 >> 8));
        b.Add((byte)s21); b.Add((byte)(s21 >> 8));
        b.Add((byte)programId); b.Add((byte)(programId >> 8));
        b.Add(DiagRam); b.Add(ownerByte); b.Add(DiagTail);
        return b.ToArray();
    }
}
