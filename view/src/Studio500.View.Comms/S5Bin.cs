// Copyright (c) Bartlow Enterprises Ltd. All rights reserved.
// S5BIN v1, shared by Studio 500 Logic and View.
// Spec: the Studio 500 container and layout spec (sections 3, 4, 5, 8, 9, 11).
// The constants, header offsets, AAD rule, Brotli-then-AES-GCM order and S5PAY layout are the spec's reference
// implementation (section 11) verbatim. View additions, all on the outside of that contract: Write lowercases the
// extension and refuses original/ and OneDrive (section 9), Read checks the header kind against the extension (3.1)
// and a practical size cap (section 3), Sniff (section 8), and ReadBytes for callers that already hold the bytes.
using System.Buffers.Binary;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;

namespace Studio500.View.Comms;

public enum S5Kind : ushort { Logic = 1, Sim = 2, View = 3, Runtime = 4 }

public sealed record S5Payload(S5Kind Kind, DateTimeOffset CreatedUtc, DateTimeOffset ModifiedUtc,
    IReadOnlyList<(string Name, byte[] Content)> Files)
{
    public byte[]? Get(string name) => Files.FirstOrDefault(f => f.Name == name).Content;
}

public enum S5Sniff
{
    S5BinV1,          // magic S500BIN\0, then read header.kind
    LegacyZipS5l,     // magic PK\x03\x04, extension .s5l (the suite's 1.7.x zip)
    LegacyJson,       // starts with UTF-8 BOM or '{'  (.sim.json, plaintext .s5s, .hmi.json, .s5proj.json)
    RsLogixSlc,       // .SLC
    RsLogixSidecar,   // .EAS .EIC .ERP .ESG .NAM  (and our _RUNGS.txt)
    Csv,              // .CSV
    RefusedRss,       // .RSS: never import or export
    Unknown
}

public static class S5Bin
{
    public static ReadOnlySpan<byte> Magic => "S500BIN\0"u8;
    public static ReadOnlySpan<byte> PayMagic => "S500PAY\0"u8;
    public const ushort FormatVersion = 1;
    public const int HeaderSize = 64, NonceSize = 12, TagSize = 16;
    public const uint FlagBrotli = 1, FlagAesGcm = 2, FlagsV1 = FlagBrotli | FlagAesGcm;
    public const string V1KeyMaterial = "Studio500.S5BIN.v1.BartlowEnterprisesLtd.2026";
    public static readonly byte[] V1Key = SHA256.HashData(Encoding.UTF8.GetBytes(V1KeyMaterial));
    public const string DamagedMessage = "This Studio 500 file is damaged or is not a valid S5BIN v1 file.";

    /// <summary>Practical caps (spec section 3): 256 MiB for .s5l/.s5s/.s5v, 512 MiB for .s5r.</summary>
    public const long MaxFileBytes = 256L << 20, MaxRuntimeBytes = 512L << 20;

    public static string ExtensionFor(S5Kind kind) => kind switch
    {
        S5Kind.Logic => ".s5l", S5Kind.Sim => ".s5s", S5Kind.View => ".s5v", S5Kind.Runtime => ".s5r",
        _ => throw new ArgumentOutOfRangeException(nameof(kind))
    };

    /// <summary>The kind an extension names (any case), or null for any other extension.</summary>
    public static S5Kind? KindForExtension(string path) => Path.GetExtension(path).ToLowerInvariant() switch
    {
        ".s5l" => S5Kind.Logic, ".s5s" => S5Kind.Sim, ".s5v" => S5Kind.View, ".s5r" => S5Kind.Runtime, _ => null
    };

    public static string KindName(S5Kind k) => k switch
    {
        S5Kind.Logic => "Studio 500 Logic project (.s5l)", S5Kind.Sim => "Machine Sim (.s5s)",
        S5Kind.View => "View project (.s5v)", S5Kind.Runtime => "View compiled runtime (.s5r)", _ => "kind " + (ushort)k
    };

    public static byte[] BuildPay(IEnumerable<(string Name, byte[] Content)> files)
    {
        var list = files.Select(f => (Name: NormalizeName(f.Name), f.Content))
            .OrderBy(f => f.Name, StringComparer.Ordinal).ToList();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        using var ms = new MemoryStream();
        ms.Write(PayMagic);
        Span<byte> u16 = stackalloc byte[2], u32 = stackalloc byte[4];
        BinaryPrimitives.WriteUInt16LittleEndian(u16, 1); ms.Write(u16);
        BinaryPrimitives.WriteUInt32LittleEndian(u32, (uint)list.Count); ms.Write(u32);
        foreach (var (name, content) in list)
        {
            if (!seen.Add(name)) throw new InvalidDataException("Duplicate S5PAY entry: " + name);
            var nb = Encoding.UTF8.GetBytes(name);
            if (nb.Length == 0 || nb.Length > 4096) throw new InvalidDataException("Bad S5PAY name: " + name);
            BinaryPrimitives.WriteUInt16LittleEndian(u16, (ushort)nb.Length); ms.Write(u16);
            ms.Write(nb);
            BinaryPrimitives.WriteUInt32LittleEndian(u32, (uint)content.Length); ms.Write(u32);
            ms.Write(content);
        }
        return ms.ToArray();
    }

    public static List<(string Name, byte[] Content)> ParsePay(ReadOnlySpan<byte> pay)
    {
        if (pay.Length < 14 || !pay[..8].SequenceEqual(PayMagic))
            throw new InvalidDataException("Not an S5PAY payload.");
        if (BinaryPrimitives.ReadUInt16LittleEndian(pay[8..]) != 1)
            throw new InvalidDataException("Unsupported S5PAY version.");
        int count = (int)BinaryPrimitives.ReadUInt32LittleEndian(pay[10..]);
        int i = 14;
        var list = new List<(string, byte[])>(Math.Max(0, Math.Min(count, 65536)));
        string? prev = null;
        for (int n = 0; n < count; n++)
        {
            if (i + 2 > pay.Length) throw new InvalidDataException("Truncated S5PAY name length.");
            int nl = BinaryPrimitives.ReadUInt16LittleEndian(pay[i..]); i += 2;
            if (nl < 1 || i + nl + 4 > pay.Length) throw new InvalidDataException("Truncated S5PAY name.");
            var name = Encoding.UTF8.GetString(pay.Slice(i, nl)); i += nl;
            NormalizeName(name);
            if (prev is not null && StringComparer.Ordinal.Compare(prev, name) >= 0)
                throw new InvalidDataException("S5PAY entries are not unique and ordinal-sorted.");
            prev = name;
            int cl = (int)BinaryPrimitives.ReadUInt32LittleEndian(pay[i..]); i += 4;
            if (cl < 0 || i + cl > pay.Length) throw new InvalidDataException("Truncated S5PAY content: " + name);
            var content = pay.Slice(i, cl).ToArray(); i += cl;
            list.Add((name, content));
        }
        if (i != pay.Length) throw new InvalidDataException("Trailing bytes in S5PAY.");
        return list;
    }

    public static void Write(string path, S5Kind kind, IEnumerable<(string Name, byte[] Content)> files,
        DateTimeOffset? createdUtc = null, DateTimeOffset? modifiedUtc = null, byte[]? nonce = null)
    {
        // View (section 9): lowercase extension, the extension must name this kind, refuse original/ and OneDrive.
        var ext = Path.GetExtension(path);
        if (KindForExtension(path) is S5Kind ek && ek != kind)
            throw new ArgumentException($"{Path.GetFileName(path)}: a {KindName(kind)} must use {ExtensionFor(kind)}.");
        if (ext != ext.ToLowerInvariant()) path = path[..^ext.Length] + ext.ToLowerInvariant();
        if (ProjectWriter.Refuse(path) is string why) throw new InvalidOperationException(why);

        var now = DateTimeOffset.UtcNow;
        var created = createdUtc ?? now;
        var modified = modifiedUtc ?? now;
        if (File.Exists(path) && createdUtc is null)
        {
            try
            {
                var prev = Read(path);
                if (prev.Kind == kind) created = prev.CreatedUtc;
            }
            catch (InvalidDataException) { /* replacing a non-S5BIN or damaged file: new created time */ }
        }
        var pay = BuildPay(files);
        byte[] compressed;
        using (var outMs = new MemoryStream())
        {
            using (var b = new BrotliStream(outMs, CompressionLevel.Optimal, leaveOpen: true))
                b.Write(pay);
            compressed = outMs.ToArray();
        }
        var nce = new byte[NonceSize];
        if (nonce is null) RandomNumberGenerator.Fill(nce);
        else
        {
            if (nonce.Length != NonceSize) throw new ArgumentException("Nonce must be 12 bytes.", nameof(nonce));
            nce = (byte[])nonce.Clone();
        }
        var header = new byte[HeaderSize];
        Magic.CopyTo(header);
        BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(8), FormatVersion);
        BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(10), (ushort)kind);
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(12), FlagsV1);
        BinaryPrimitives.WriteInt64LittleEndian(header.AsSpan(16), created.ToUnixTimeSeconds());
        BinaryPrimitives.WriteInt64LittleEndian(header.AsSpan(24), modified.ToUnixTimeSeconds());
        nce.CopyTo(header.AsSpan(32));
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(60), (uint)compressed.Length);
        var ciphertext = new byte[compressed.Length];
        var tag = new byte[TagSize];
        using (var aes = new AesGcm(V1Key, TagSize))
            aes.Encrypt(nce, compressed, ciphertext, tag, header); // tag region already zeros
        tag.CopyTo(header.AsSpan(44));
        var tmp = path + ".tmp";
        using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            fs.Write(header);
            fs.Write(ciphertext);
            fs.Flush(flushToDisk: true);
        }
        File.Move(tmp, path, overwrite: true);
    }

    /// <summary>Read and authenticate. A .s5l/.s5s/.s5v/.s5r path must hold that kind (section 3.1).</summary>
    public static S5Payload Read(string path)
    {
        var fi = new FileInfo(path);
        if (!fi.Exists) throw new FileNotFoundException("File not found: " + path, path);
        var cap = KindForExtension(path) == S5Kind.Runtime ? MaxRuntimeBytes : MaxFileBytes;
        if (fi.Length > cap) throw new InvalidDataException($"{fi.Name} is larger than {cap >> 20} MiB; refused.");
        byte[] bytes;
        using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read)) { bytes = new byte[fs.Length]; fs.ReadExactly(bytes); }
        var p = ReadBytes(bytes);
        if (KindForExtension(path) is S5Kind ek && ek != p.Kind)
            throw new InvalidDataException($"{fi.Name} holds a {KindName(p.Kind)}, not a {KindName(ek)}. Wrong or corrupt file; refused.");
        return p;
    }

    /// <summary>Section 11 Read, from bytes already in memory.</summary>
    public static S5Payload ReadBytes(byte[] bytes)
    {
        if (bytes.Length < HeaderSize || !bytes.AsSpan(0, 8).SequenceEqual(Magic))
            throw new InvalidDataException(DamagedMessage);
        var ver = BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(8));
        if (ver != FormatVersion)
            throw new InvalidDataException($"This file is S5BIN version {ver}, made by a newer Studio 500. This build reads version 1.");
        var kind = (S5Kind)BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(10));
        if (kind is not (S5Kind.Logic or S5Kind.Sim or S5Kind.View or S5Kind.Runtime))
            throw new InvalidDataException("Unknown S5BIN file kind: " + (ushort)kind);
        var flags = BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(12));
        if (flags != FlagsV1)
            throw new InvalidDataException(DamagedMessage);
        // View fix to the section 11 sketch: convert the times only after the tag is verified. The sketch calls
        // FromUnixTimeSeconds first, so a flipped high byte at 21-23 / 29-31 threw ArgumentOutOfRangeException
        // instead of the InvalidDataException the spec requires for any damaged file.
        var createdRaw = BinaryPrimitives.ReadInt64LittleEndian(bytes.AsSpan(16));
        var modifiedRaw = BinaryPrimitives.ReadInt64LittleEndian(bytes.AsSpan(24));
        var nonce = bytes.AsSpan(32, NonceSize).ToArray();
        var tag = bytes.AsSpan(44, TagSize).ToArray();
        var payloadLen = BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(60));
        if (payloadLen != (uint)(bytes.Length - HeaderSize))
            throw new InvalidDataException(DamagedMessage);
        var aad = new byte[HeaderSize];
        bytes.AsSpan(0, HeaderSize).CopyTo(aad);
        Array.Clear(aad, 44, TagSize);
        var compressed = new byte[payloadLen];
        try
        {
            using var aes = new AesGcm(V1Key, TagSize);
            aes.Decrypt(nonce, bytes.AsSpan(HeaderSize, (int)payloadLen), tag, compressed, aad);
        }
        catch (CryptographicException)
        {
            throw new InvalidDataException(DamagedMessage);
        }
        DateTimeOffset created, modified;
        try
        {
            created = DateTimeOffset.FromUnixTimeSeconds(createdRaw);
            modified = DateTimeOffset.FromUnixTimeSeconds(modifiedRaw);
        }
        catch (ArgumentOutOfRangeException) { throw new InvalidDataException(DamagedMessage); }
        try
        {
            using var inMs = new MemoryStream(compressed);
            using var brotli = new BrotliStream(inMs, CompressionMode.Decompress);
            using var payMs = new MemoryStream();
            brotli.CopyTo(payMs);
            return new S5Payload(kind, created, modified, ParsePay(payMs.ToArray()));
        }
        catch (InvalidOperationException) { throw new InvalidDataException(DamagedMessage); }   // Brotli failure (4.3 step 4)
    }

    /// <summary>The S5PAY plaintext of an authentic file (for sourcePaySha256): BuildPay of its sorted entries is the
    /// exact plaintext, because a v1 writer must write entries already sorted and a reader refuses any other order.</summary>
    public static byte[] PayBytes(S5Payload p) => BuildPay(p.Files);

    /// <summary>Section 8: what a file is, from its first bytes and extension. Never decrypts.</summary>
    public static S5Sniff Sniff(string path)
    {
        var ext = Path.GetExtension(path).ToLowerInvariant();
        if (ext == ".rss") return S5Sniff.RefusedRss;
        Span<byte> head = stackalloc byte[8];
        int n = 0;
        try { using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read); n = fs.ReadAtLeast(head, 8, throwOnEndOfStream: false); }
        catch (IOException) { return S5Sniff.Unknown; }
        catch (UnauthorizedAccessException) { return S5Sniff.Unknown; }
        var h = head[..n];
        if (n == 8 && h.SequenceEqual(Magic)) return S5Sniff.S5BinV1;
        if (n >= 4 && h[0] == 0x50 && h[1] == 0x4B && h[2] == 0x03 && h[3] == 0x04 && ext == ".s5l") return S5Sniff.LegacyZipS5l;
        if (ext == ".slc") return S5Sniff.RsLogixSlc;
        if (ext is ".eas" or ".eic" or ".erp" or ".esg" or ".nam" || path.EndsWith("_RUNGS.txt", StringComparison.OrdinalIgnoreCase)) return S5Sniff.RsLogixSidecar;
        if (ext == ".csv") return S5Sniff.Csv;
        int k = 0;
        if (n >= 3 && h[0] == 0xEF && h[1] == 0xBB && h[2] == 0xBF) return S5Sniff.LegacyJson;
        while (k < n && h[k] is (byte)' ' or (byte)'\t' or (byte)'\r' or (byte)'\n') k++;
        if (k < n && h[k] == (byte)'{') return S5Sniff.LegacyJson;
        return S5Sniff.Unknown;
    }

    static string NormalizeName(string name)
    {
        if (string.IsNullOrEmpty(name) || name.Contains('\\') || name.Contains('\0')
            || name.StartsWith('/') || name.EndsWith('/') || name.Contains("//")
            || name.Split('/').Any(s => s.Length == 0 || s == "." || s == "..")
            || name.Contains(':'))
            throw new InvalidDataException("Illegal S5PAY entry name: " + name);
        return name;
    }
}
