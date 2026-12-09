// Copyright (c) Bartlow Enterprises Ltd. All rights reserved.
// S5BIN v1, shared by Studio 500 Logic and View.
// Spec: studio500-container-and-layout-spec.md (sections 3, 4, 5, 8, 9, 10, 11).
// Constants, header offsets, the AAD rule and the S5PAY layout are the compatibility contract and follow the spec's
// section 11 reference implementation exactly. Additions here (extension/kind check, size cap, Sniff, refused
// folders, in-memory Encode/Decode) do not change the bytes on disk.
using System.Buffers.Binary;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;

namespace Studio500.IO;

public enum S5Kind : ushort { Logic = 1, Sim = 2, View = 3, Runtime = 4 }

public sealed record S5Payload(S5Kind Kind, DateTimeOffset CreatedUtc, DateTimeOffset ModifiedUtc,
    IReadOnlyList<(string Name, byte[] Content)> Files)
{
    /// <summary>Content of one entry, or null when absent.</summary>
    public byte[]? Get(string name) => Files.FirstOrDefault(f => string.Equals(f.Name, name, StringComparison.Ordinal)).Content;
}

/// <summary>Spec section 8.</summary>
public enum S5Sniff
{
    S5BinV1,          // magic S500BIN\0, then read header.kind
    LegacyZipS5l,     // magic PK\x03\x04, extension .s5l (Logic 1.7.x zip)
    LegacyJson,       // starts with UTF-8 BOM or '{' (.sim.json, plaintext .s5s, .hmi.json, .s5proj.json)
    RsLogixSlc,       // .SLC
    RsLogixSidecar,   // .EAS .EIC .ERP .ESG .NAM (and our _RUNGS.txt)
    Csv,              // .CSV
    RefusedRss,       // .RSS, never imported or exported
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
    /// <summary>Practical caps (spec section 3): 256 MiB for .s5l / .s5s / .s5v, 512 MiB for .s5r.</summary>
    public const long MaxPayloadBytes = 256L * 1024 * 1024, MaxRuntimePayloadBytes = 512L * 1024 * 1024;
    public const string DamagedMessage = "This Studio 500 file is damaged or is not a valid S5BIN v1 file.";

    public static string ExtensionOf(S5Kind kind) => kind switch
    {
        S5Kind.Logic => ".s5l", S5Kind.Sim => ".s5s", S5Kind.View => ".s5v", S5Kind.Runtime => ".s5r",
        _ => throw new ArgumentOutOfRangeException(nameof(kind)),
    };

    /// <summary>Kind for a native extension (any case), or null for any other file name.</summary>
    public static S5Kind? KindForPath(string? path)
    {
        if (string.IsNullOrEmpty(path)) return null;
        var ext = Path.GetExtension(path).ToLowerInvariant();
        return ext switch { ".s5l" => S5Kind.Logic, ".s5s" => S5Kind.Sim, ".s5v" => S5Kind.View, ".s5r" => S5Kind.Runtime, _ => null };
    }

    public static string KindName(S5Kind kind) => kind switch
    {
        S5Kind.Logic => "Studio 500 Logic project (.s5l)",
        S5Kind.Sim => "Studio 500 Machine Sim (.s5s)",
        S5Kind.View => "Studio 500 View project (.s5v)",
        S5Kind.Runtime => "Studio 500 View runtime (.s5r)",
        _ => "unknown",
    };

    /// <summary>Spec rule 7: extensions are written lowercase.</summary>
    public static string LowercaseExtension(string path)
    {
        if (KindForPath(path) is null) return path;
        var ext = Path.GetExtension(path);
        return path[..^ext.Length] + ext.ToLowerInvariant();
    }

    /// <summary>Spec rule 6 and section 9: never write under original/ (or originals/) or OneDrive. Null when allowed.</summary>
    public static string? RefuseWrite(string path)
    {
        var full = Path.GetFullPath(path);
        var parts = full.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        foreach (var p in parts[..^1])
        {
            if (p.Equals("original", StringComparison.OrdinalIgnoreCase) || p.Equals("originals", StringComparison.OrdinalIgnoreCase))
                return full + " is in an original/ folder. Customer source files there are read-only; Studio 500 never writes there.";
            if (p.StartsWith("OneDrive", StringComparison.OrdinalIgnoreCase))
                return full + " is in OneDrive. Studio 500 project files are not written to OneDrive.";
        }
        return null;
    }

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
        if (count < 0) throw new InvalidDataException("Bad S5PAY entry count.");
        int i = 14;
        var list = new List<(string, byte[])>(Math.Min(count, 4096));
        string? prev = null;
        for (int n = 0; n < count; n++)
        {
            if (i + 2 > pay.Length) throw new InvalidDataException("Truncated S5PAY name length.");
            int nl = BinaryPrimitives.ReadUInt16LittleEndian(pay[i..]); i += 2;
            if (nl < 1 || nl > 4096 || i + nl + 4 > pay.Length) throw new InvalidDataException("Truncated S5PAY name.");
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

    /// <summary>The complete file bytes (header || ciphertext). The optional nonce exists only so the golden vector
    /// (spec section 10) can be reproduced in tests; production callers must omit it.</summary>
    public static byte[] Encode(S5Kind kind, IEnumerable<(string Name, byte[] Content)> files,
        DateTimeOffset createdUtc, DateTimeOffset modifiedUtc, byte[]? nonce = null)
    {
        if (kind is not (S5Kind.Logic or S5Kind.Sim or S5Kind.View or S5Kind.Runtime))
            throw new ArgumentOutOfRangeException(nameof(kind));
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
        var file = new byte[HeaderSize + compressed.Length];
        var header = file.AsSpan(0, HeaderSize);
        Magic.CopyTo(header);
        BinaryPrimitives.WriteUInt16LittleEndian(header[8..], FormatVersion);
        BinaryPrimitives.WriteUInt16LittleEndian(header[10..], (ushort)kind);
        BinaryPrimitives.WriteUInt32LittleEndian(header[12..], FlagsV1);
        BinaryPrimitives.WriteInt64LittleEndian(header[16..], createdUtc.ToUnixTimeSeconds());
        BinaryPrimitives.WriteInt64LittleEndian(header[24..], modifiedUtc.ToUnixTimeSeconds());
        nce.CopyTo(header[32..]);
        BinaryPrimitives.WriteUInt32LittleEndian(header[60..], (uint)compressed.Length);
        var aad = header.ToArray(); // tag region (44..59) is still zeros
        var tag = new byte[TagSize];
        using (var aes = new AesGcm(V1Key, TagSize))
            aes.Encrypt(nce, compressed, file.AsSpan(HeaderSize), tag, aad);
        tag.CopyTo(file.AsSpan(44));
        return file;
    }

    /// <summary>Write a native file atomically (NAME.ext.tmp, fsync, rename). The extension is lowercased and must match
    /// the kind. Refuses original/ and OneDrive. Preserves CreatedUtc from an authentic S5BIN v1 file of the same kind.
    /// Returns the path written.</summary>
    public static string Write(string path, S5Kind kind, IEnumerable<(string Name, byte[] Content)> files,
        DateTimeOffset? createdUtc = null, DateTimeOffset? modifiedUtc = null, byte[]? nonce = null)
    {
        var full = LowercaseExtension(Path.GetFullPath(path));
        if (KindForPath(full) is { } pk && pk != kind)
            throw new InvalidOperationException($"{Path.GetFileName(full)}: a {KindName(kind)} must use the {ExtensionOf(kind)} extension.");
        if (KindForPath(full) is null)
            throw new InvalidOperationException($"{Path.GetFileName(full)}: a {KindName(kind)} file name ends in {ExtensionOf(kind)}.");
        if (RefuseWrite(full) is string why) throw new InvalidOperationException(why);
        var now = DateTimeOffset.UtcNow;
        var created = createdUtc ?? now;
        var modified = modifiedUtc ?? now;
        if (File.Exists(full) && createdUtc is null)
        {
            try
            {
                var prev = Read(full);
                if (prev.Kind == kind) created = prev.CreatedUtc;
            }
            catch (InvalidDataException) { /* replacing a non-S5BIN or damaged file: new created time */ }
        }
        var bytes = Encode(kind, files, created, modified, nonce);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        var tmp = full + ".tmp";
        using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            fs.Write(bytes);
            fs.Flush(flushToDisk: true);
        }
        File.Move(tmp, full, overwrite: true);
        return full;
    }

    /// <summary>Read and authenticate a native file. The header kind must match a native extension. Throws
    /// InvalidDataException on any failure; a file that fails authentication is never opened.</summary>
    public static S5Payload Read(string path)
    {
        var fi = new FileInfo(path);
        if (!fi.Exists) throw new FileNotFoundException("File not found: " + path, path);
        var cap = KindForPath(path) == S5Kind.Runtime ? MaxRuntimePayloadBytes : MaxPayloadBytes;
        if (fi.Length - HeaderSize > cap)
            throw new InvalidDataException($"{Path.GetFileName(path)} is larger than the {cap / (1024 * 1024)} MiB limit for this kind of Studio 500 file.");
        var p = Decode(File.ReadAllBytes(path));
        if (KindForPath(path) is { } want && want != p.Kind)
            throw new InvalidDataException($"{Path.GetFileName(path)} holds a {KindName(p.Kind)}, not a {KindName(want)}. The file is the wrong kind or was renamed.");
        return p;
    }

    /// <summary>Read and require a kind (for example the emulator's /sim/load wants S5Kind.Sim).</summary>
    public static S5Payload Read(string path, S5Kind kind)
    {
        var p = Read(path);
        if (p.Kind != kind) throw new InvalidDataException($"{Path.GetFileName(path)} holds a {KindName(p.Kind)}, not a {KindName(kind)}.");
        return p;
    }

    static DateTimeOffset UnixTime(long seconds)
    {
        if (seconds < -62135596800L || seconds > 253402300799L) throw new InvalidDataException(DamagedMessage);
        return DateTimeOffset.FromUnixTimeSeconds(seconds);
    }

    public static S5Payload Decode(byte[] bytes)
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
        // Times outside the DateTimeOffset range mean a damaged header (any flipped byte must give InvalidDataException).
        var created = UnixTime(BinaryPrimitives.ReadInt64LittleEndian(bytes.AsSpan(16)));
        var modified = UnixTime(BinaryPrimitives.ReadInt64LittleEndian(bytes.AsSpan(24)));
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
        byte[] pay;
        try
        {
            using var inMs = new MemoryStream(compressed);
            using var brotli = new BrotliStream(inMs, CompressionMode.Decompress);
            using var payMs = new MemoryStream();
            brotli.CopyTo(payMs);
            pay = payMs.ToArray();
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException)
        {
            throw new InvalidDataException(DamagedMessage);
        }
        return new S5Payload(kind, created, modified, ParsePay(pay));
    }

    /// <summary>True when the file starts with the S5BIN magic (no decryption).</summary>
    public static bool HasMagic(string path)
    {
        try
        {
            using var fs = File.OpenRead(path);
            Span<byte> b = stackalloc byte[8];
            return fs.Read(b) == 8 && b.SequenceEqual(Magic);
        }
        catch (IOException) { return false; }
        catch (UnauthorizedAccessException) { return false; }
    }

    /// <summary>Spec section 8: classify by the first bytes, then by extension.</summary>
    public static S5Sniff Sniff(string path)
    {
        var ext = Path.GetExtension(path).ToLowerInvariant();
        if (ext == ".rss") return S5Sniff.RefusedRss;
        byte[] head = [];
        try
        {
            using var fs = File.OpenRead(path);
            var b = new byte[8];
            int n = fs.Read(b, 0, 8);
            head = b[..n];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        if (head.Length == 8 && head.AsSpan().SequenceEqual(Magic)) return S5Sniff.S5BinV1;
        if (head.Length >= 4 && head[0] == 0x50 && head[1] == 0x4B && head[2] == 3 && head[3] == 4 && ext == ".s5l") return S5Sniff.LegacyZipS5l;
        if (head.Length >= 3 && head[0] == 0xEF && head[1] == 0xBB && head[2] == 0xBF) return S5Sniff.LegacyJson;
        int i = 0;
        while (i < head.Length && head[i] is (byte)' ' or (byte)'\t' or (byte)'\r' or (byte)'\n') i++;
        if (i < head.Length && head[i] == (byte)'{') return S5Sniff.LegacyJson;
        if (ext == ".slc") return S5Sniff.RsLogixSlc;
        if (ext is ".eas" or ".eic" or ".erp" or ".esg" or ".nam" || path.EndsWith("_RUNGS.txt", StringComparison.OrdinalIgnoreCase)) return S5Sniff.RsLogixSidecar;
        if (ext == ".csv") return S5Sniff.Csv;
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
