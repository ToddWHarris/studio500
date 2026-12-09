// Copyright (c) Bartlow Enterprises. All rights reserved.
// Read-only Microsoft Compound File (MS-CFB, versions 3 and 4) reader for RSLogix 500 .RSS projects (
// 8:54 PM ET: "Yes, build read-only .RSS opening in Logic"). Our own small reader: no OpenMcdf or other package.
// Layout from [MS-CFB] (Microsoft Open Specifications): 512-byte header, FAT / mini FAT sector chains, 128-byte
// directory entries in a red-black tree. Every offset, chain and length read from the file is checked before use, and a
// chain that loops or leaves the file is a plain RssFormatException, never a crash or an endless loop.
// This class only reads bytes it was given; it never opens a file for writing.
using System.Text;

namespace Studio500.Ladder.Rss;

/// <summary>A damaged or unsupported .RSS (or compound file). The message is plain text for the user.</summary>
public sealed class RssFormatException(string message) : Exception(message);

public sealed class CompoundFile
{
    const uint MaxRegSect = 0xFFFFFFFA, EndOfChain = 0xFFFFFFFE, FreeSect = 0xFFFFFFFF;
    const uint NoStream = 0xFFFFFFFF;
    static readonly byte[] Signature = { 0xD0, 0xCF, 0x11, 0xE0, 0xA1, 0xB1, 0x1A, 0xE1 };
    /// <summary>Largest file accepted (RSLogix 500 projects on hand are 20 KB to 1 MB).</summary>
    public const int MaxFileBytes = 64 * 1024 * 1024;

    readonly byte[] _d;
    readonly int _sectorSize, _miniSectorSize;
    readonly uint _miniCutoff;
    readonly uint[] _fat, _miniFat;
    readonly byte[] _miniStream;
    readonly List<Entry> _entries = new();

    sealed record Entry(int Id, string Name, int Type, uint Left, uint Right, uint Child, uint Start, ulong Size);

    /// <summary>Stream paths ("PROGRAM FILES/ObjectData") to their bytes, in directory order.</summary>
    public IReadOnlyDictionary<string, byte[]> Streams { get; }

    public CompoundFile(byte[] data)
    {
        _d = data ?? throw new ArgumentNullException(nameof(data));
        if (_d.Length < 512) throw new RssFormatException("The file is too short to be an RSLogix 500 project (" + _d.Length + " bytes).");
        if (_d.Length > MaxFileBytes) throw new RssFormatException("The file is larger than " + (MaxFileBytes >> 20) + " MB; RSLogix 500 projects are much smaller.");
        if (!_d.AsSpan(0, 8).SequenceEqual(Signature)) throw new RssFormatException("This is not an RSLogix 500 .RSS project (no compound file signature).");
        ushort major = U16(0x1A), byteOrder = U16(0x1C), sectorShift = U16(0x1E), miniShift = U16(0x20);
        if (byteOrder != 0xFFFE) throw new RssFormatException("The project header is damaged (byte order mark).");
        if (!((major == 3 && sectorShift == 9) || (major == 4 && sectorShift == 12)))
            throw new RssFormatException($"The project header is damaged or of an unknown version (version {major}, sector shift {sectorShift}).");
        if (miniShift != 6) throw new RssFormatException("The project header is damaged (mini sector shift " + miniShift + ").");
        _sectorSize = 1 << sectorShift; _miniSectorSize = 1 << miniShift;
        uint numFat = U32(0x2C), firstDir = U32(0x30); _miniCutoff = U32(0x38);
        uint firstMiniFat = U32(0x3C), numMiniFat = U32(0x40), firstDifat = U32(0x44), numDifat = U32(0x48);
        if (_miniCutoff != 4096) throw new RssFormatException("The project header is damaged (mini stream cutoff " + _miniCutoff + ").");
        long sectorCount = (_d.Length - _sectorSize + _sectorSize - 1) / _sectorSize;
        if (numFat > sectorCount || numMiniFat > sectorCount || numDifat > sectorCount)
            throw new RssFormatException("The project header is damaged (sector counts larger than the file).");

        // FAT sector list: 109 entries in the header, then the DIFAT chain.
        var fatSectors = new List<uint>();
        for (int i = 0; i < 109 && fatSectors.Count < numFat; i++)
        {
            uint s = U32(0x4C + 4 * i);
            if (s <= MaxRegSect) fatSectors.Add(s);
        }
        uint dif = firstDifat; var seenDifat = new HashSet<uint>();
        int perDifat = _sectorSize / 4 - 1;
        while (fatSectors.Count < numFat && dif <= MaxRegSect)
        {
            if (!seenDifat.Add(dif) || seenDifat.Count > numDifat + 1) throw new RssFormatException("The project's sector table loops (DIFAT).");
            int off = SectorOffset(dif);
            for (int i = 0; i < perDifat && fatSectors.Count < numFat; i++)
            {
                uint s = BitConverter.ToUInt32(_d, off + 4 * i);
                if (s <= MaxRegSect) fatSectors.Add(s);
            }
            dif = BitConverter.ToUInt32(_d, off + 4 * perDifat);
        }
        if (fatSectors.Count != numFat) throw new RssFormatException($"The project's sector table is incomplete ({fatSectors.Count} of {numFat} FAT sectors).");
        _fat = new uint[fatSectors.Count * (_sectorSize / 4)];
        for (int k = 0; k < fatSectors.Count; k++)
        {
            int off = SectorOffset(fatSectors[k]);
            for (int i = 0; i < _sectorSize / 4; i++) _fat[k * (_sectorSize / 4) + i] = BitConverter.ToUInt32(_d, off + 4 * i);
        }

        // Directory.
        var dir = ReadChain(firstDir, null, "directory");
        for (int i = 0; i + 128 <= dir.Length; i += 128)
        {
            int nameLen = BitConverter.ToUInt16(dir, i + 0x40);
            int type = dir[i + 0x42];
            string name = nameLen >= 2 && nameLen <= 64 ? Encoding.Unicode.GetString(dir, i, nameLen - 2) : "";
            ulong size = major == 3 ? BitConverter.ToUInt32(dir, i + 0x78) : BitConverter.ToUInt64(dir, i + 0x78);
            _entries.Add(new Entry(i / 128, name, type, BitConverter.ToUInt32(dir, i + 0x44), BitConverter.ToUInt32(dir, i + 0x48),
                BitConverter.ToUInt32(dir, i + 0x4C), BitConverter.ToUInt32(dir, i + 0x74), size));
        }
        if (_entries.Count == 0 || _entries[0].Type != 5) throw new RssFormatException("The project's directory is damaged (no root entry).");
        var root = _entries[0];

        // Mini FAT and mini stream.
        if (numMiniFat > 0 && firstMiniFat <= MaxRegSect)
        {
            var mf = ReadChain(firstMiniFat, null, "mini sector table");
            _miniFat = new uint[mf.Length / 4];
            for (int i = 0; i < _miniFat.Length; i++) _miniFat[i] = BitConverter.ToUInt32(mf, 4 * i);
        }
        else _miniFat = Array.Empty<uint>();
        _miniStream = root.Size > 0 && root.Start <= MaxRegSect ? ReadChain(root.Start, root.Size, "mini stream") : Array.Empty<byte>();

        // Walk the tree from the root's child into paths.
        var streams = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        var visited = new HashSet<uint>();
        void Walk(uint id, string prefix, int depth)
        {
            if (id == NoStream) return;
            if (id >= _entries.Count) throw new RssFormatException("The project's directory is damaged (entry " + id + " out of range).");
            if (!visited.Add(id) || depth > 256) throw new RssFormatException("The project's directory loops.");
            var e = _entries[(int)id];
            Walk(e.Left, prefix, depth + 1);
            var path = prefix.Length == 0 ? e.Name : prefix + "/" + e.Name;
            if (e.Type == 2) streams[path] = ReadStream(e);
            else if (e.Type == 1) Walk(e.Child, path, depth + 1);
            else if (e.Type != 0) throw new RssFormatException("The project's directory is damaged (entry type " + e.Type + ").");
            Walk(e.Right, prefix, depth + 1);
        }
        Walk(root.Child, "", 0);
        Streams = streams;
    }

    ushort U16(int o) => BitConverter.ToUInt16(_d, o);
    uint U32(int o) => BitConverter.ToUInt32(_d, o);

    int SectorOffset(uint s)
    {
        long off = (long)(s + 1) * _sectorSize;
        if (s > MaxRegSect || off + _sectorSize > _d.Length)
            throw new RssFormatException("The project is damaged or cut short (sector " + s + " is past the end of the file).");
        return (int)off;
    }

    byte[] ReadStream(Entry e)
    {
        if (e.Size == 0) return Array.Empty<byte>();
        if (e.Size > (ulong)MaxFileBytes) throw new RssFormatException("The project's stream \"" + e.Name + "\" claims a size larger than the file.");
        return e.Size < _miniCutoff ? ReadMini(e.Start, e.Size, e.Name) : ReadChain(e.Start, e.Size, "stream \"" + e.Name + "\"");
    }

    byte[] ReadChain(uint start, ulong? size, string what)
    {
        var o = new MemoryStream();
        uint s = start; long guard = 0;
        while (s != EndOfChain)
        {
            if (s > MaxRegSect || s >= _fat.Length)
                throw new RssFormatException("The project's " + what + " is damaged (sector " + s + " is outside the sector table).");
            if (++guard > _fat.Length) throw new RssFormatException("The project's " + what + " loops.");
            int off = SectorOffset(s);
            o.Write(_d, off, _sectorSize);
            if (size is { } want && (ulong)o.Length >= want) break;
            s = _fat[s];
        }
        var b = o.ToArray();
        if (size is { } n)
        {
            if ((ulong)b.Length < n) throw new RssFormatException($"The project's {what} is cut short ({b.Length} of {n} bytes).");
            Array.Resize(ref b, (int)n);
        }
        return b;
    }

    byte[] ReadMini(uint start, ulong size, string name)
    {
        var o = new byte[size];
        uint s = start; long pos = 0, guard = 0;
        while (pos < (long)size)
        {
            if (s >= _miniFat.Length) throw new RssFormatException("The project's stream \"" + name + "\" is damaged (mini sector " + s + ").");
            if (++guard > _miniFat.Length) throw new RssFormatException("The project's stream \"" + name + "\" loops.");
            long off = (long)s * _miniSectorSize;
            if (off + _miniSectorSize > _miniStream.Length) throw new RssFormatException("The project's stream \"" + name + "\" is cut short.");
            int n = (int)Math.Min(_miniSectorSize, (long)size - pos);
            Array.Copy(_miniStream, off, o, pos, n);
            pos += n;
            s = _miniFat[s];
        }
        return o;
    }
}
