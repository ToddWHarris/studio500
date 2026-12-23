// Copyright (c) Bartlow Enterprises. All rights reserved.
// 1766 / MicroLogix 1400 data-file binary encoder/decoder, including ST (type 0x8D) string files.
//
// ST layout (1766-RM001J-EN-P p. 241 Tables 141-142, verified against rss-0904.RSS compiler.bin and live3.pcapng):
// - 42 words = 84 bytes per element.
// - Word 0 (bytes 0..1): .LEN as 16-bit little-endian (0..82).
// - Words 1..41 (bytes 2..83): 82 character bytes, char 2k in upper byte (byte[2+2k+1]) and char 2k+1 in lower byte
//   (byte[2+2k]). Studio500.Ladder's in-memory DataFile (DataTableEdit.SetString/GetString) packs char 2k in the low
//   byte and char 2k+1 in the high byte, so character words are byte-swapped between DataFile.Words and PLC bytes.
using System.Buffers.Binary;

namespace Studio500.Ladder;

public static class DataFile1766
{
    public const int StType = 0x8D;
    public const int StWordsPerElement = 42;
    public const int StBytesPerElement = 84;
    public const int StMaxChars = 82;

    public static bool TryPcccType(string typeName, out int pcccType)
    {
        pcccType = typeName switch
        {
            "O" => 0x82,
            "I" => 0x83,
            "S" => 0x84,
            "B" => 0x85,
            "T" => 0x86,
            "C" => 0x87,
            "R" => 0x88,
            "N" => 0x89,
            "F" => 0x8A,
            "ST" => StType,
            _ => -1,
        };
        return pcccType >= 0;
    }

    public static bool TryTypeName(int pcccType, out string typeName)
    {
        typeName = pcccType switch
        {
            0x82 => "O",
            0x83 => "I",
            0x84 => "S",
            0x85 => "B",
            0x86 => "T",
            0x87 => "C",
            0x88 => "R",
            0x89 => "N",
            0x8A => "F",
            StType => "ST",
            _ => "",
        };
        return typeName.Length > 0;
    }

    /// <summary>Encode an in-memory ST DataFile into PLC/COMPILER type 0x8D bytes (84 B per element).</summary>
    public static byte[] EncodeSt(DataFile df)
    {
        if (df.TypeName != "ST")
            throw new ArgumentException($"expected ST DataFile, got {df.TypeName}{df.FileNumber}");
        if (df.Words.Count == 0 || df.Words.Count % StWordsPerElement != 0)
            throw new FormatException($"ST{df.FileNumber} word count {df.Words.Count} is not a positive multiple of {StWordsPerElement}");

        int elements = df.Words.Count / StWordsPerElement;
        var bytes = new byte[elements * StBytesPerElement];
        for (int e = 0; e < elements; e++)
        {
            int w0 = e * StWordsPerElement;
            int b0 = e * StBytesPerElement;
            int len = df.Words[w0];
            if (len is < 0 or > StMaxChars)
                throw new FormatException($"ST{df.FileNumber}:{e}.LEN={len} is outside 0..{StMaxChars}");
            BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(b0), (ushort)len);
            for (int w = 1; w < StWordsPerElement; w++)
            {
                int val = df.Words[w0 + w];
                if (val is < 0 or > 0xFFFF)
                    throw new FormatException($"ST{df.FileNumber}:{e} word {w} (0x{val:X}) is not 16-bit");
                // DataTableEdit stores char 2k in low byte and char 2k+1 in high byte;
                // PLC/PCCC Table 141 stores char 2k in upper byte (second wire byte) and char 2k+1 in lower byte (first wire byte).
                bytes[b0 + 2 * w] = (byte)((val >> 8) & 0xFF);
                bytes[b0 + 2 * w + 1] = (byte)(val & 0xFF);
            }
        }
        return bytes;
    }

    /// <summary>Decode PLC/COMPILER type 0x8D bytes into an in-memory ST DataFile (DataTableEdit convention).</summary>
    public static DataFile DecodeSt(ReadOnlySpan<byte> bytes, int fileNumber)
    {
        if (bytes.Length == 0 || bytes.Length % StBytesPerElement != 0)
            throw new FormatException($"ST{fileNumber} byte length {bytes.Length} is not a positive multiple of {StBytesPerElement}");

        int elements = bytes.Length / StBytesPerElement;
        var words = new int[elements * StWordsPerElement];
        for (int e = 0; e < elements; e++)
        {
            int w0 = e * StWordsPerElement;
            int b0 = e * StBytesPerElement;
            int len = BinaryPrimitives.ReadUInt16LittleEndian(bytes.Slice(b0, 2));
            if (len > StMaxChars)
                throw new FormatException($"ST{fileNumber}:{e}.LEN={len} exceeds {StMaxChars}");
            words[w0] = len;
            for (int w = 1; w < StWordsPerElement; w++)
            {
                byte wireLo = bytes[b0 + 2 * w];       // char 2k+1
                byte wireHi = bytes[b0 + 2 * w + 1];   // char 2k
                words[w0 + w] = wireHi | (wireLo << 8);
            }
        }
        return new DataFile("ST", fileNumber, words);
    }

    /// <summary>Encode any supported 1766 data file (O, I, S, B, T, C, R, N, F, ST) to PLC/COMPILER bytes.</summary>
    public static byte[] EncodeDataFile(DataFile df)
    {
        if (!TryPcccType(df.TypeName, out _))
            throw new NotSupportedException($"data file type {df.TypeName} is not supported for 1766 download images");
        if (df.TypeName == "ST") return EncodeSt(df);
        if (df.Words.Count == 0)
            throw new FormatException($"data file {df.Key} has no words");
        var bytes = new byte[df.Words.Count * 2];
        for (int w = 0; w < df.Words.Count; w++)
        {
            int val = df.Words[w];
            if (val is < 0 or > 0xFFFF)
                throw new FormatException($"data file {df.Key} word {w} is not 16-bit");
            BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(2 * w), (ushort)val);
        }
        return bytes;
    }
}
