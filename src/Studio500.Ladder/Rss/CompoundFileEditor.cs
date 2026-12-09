// Copyright (c) Bartlow Enterprises. All rights reserved.
// Compound file (MS-CFB version 3, 512-byte sectors) editor for writing a NEW .RSS from an existing one (
// 2026 2:36 PM ET: "Studio 500 writes .RSS"). It keeps every sector, directory entry, timestamp and CLSID of the
// source and changes only the streams it is given: a changed stream reuses its own sectors in order, takes free
// sectors (lowest first) or new sectors at the end when it grows, and frees (marks FREESECT and zeroes) the sectors it
// no longer needs. The FAT, mini FAT and directory are then written back from the tables, so with no change the output
// is the source byte for byte (Verify checks that on every .RSS on the box). Layout from [MS-CFB] (Microsoft Open
// Specifications): header 512 bytes, FAT / mini FAT chains, 128-byte directory entries, mini stream cutoff 4096.
// This class works on bytes only; it never opens a file.
using System.Text;

namespace Studio500.Ladder.Rss;

public sealed class CompoundFileEditor
{
    const int Sector = 512, MiniSector = 64, Cutoff = 4096, PerSector = Sector / 4;
    const uint EndOfChain = 0xFFFFFFFE, FreeSect = 0xFFFFFFFF, FatSect = 0xFFFFFFFD, MaxRegSect = 0xFFFFFFFA, NoStream = 0xFFFFFFFF;

    byte[] _d;
    int _sectors;                       // regular sectors in the file (file length = (n + 1) * 512)
    uint[] _fat;
    readonly List<uint> _fatSectors = new();
    uint[] _miniFat;
    readonly List<uint> _miniFatChain;
    readonly List<uint> _dirChain;
    readonly List<byte[]> _dir = new();
    readonly List<uint> _rootChain;
    readonly Dictionary<string, int> _paths = new(StringComparer.Ordinal);

    /// <summary>Stream paths changed so far ("MEM DATABASE/ObjectData").</summary>
    public List<string> Changed { get; } = new();

    public CompoundFileEditor(byte[] source)
    {
        // The reader checks every chain, loop and bound first; anything it refuses is refused here too.
        _ = new CompoundFile(source);
        _d = (byte[])source.Clone();
        if (U16(0x1A) != 3 || U16(0x1E) != 9) throw new RssFormatException("Writing .RSS supports compound file version 3 (512-byte sectors) only; this file is version " + U16(0x1A) + ".");
        if (U32(0x48) != 0 || U32(0x44) != EndOfChain && U32(0x44) != FreeSect) throw new RssFormatException("Writing .RSS does not support files with more than 109 FAT sectors (DIFAT).");
        if (_d.Length % Sector != 0) throw new RssFormatException("The .RSS length (" + _d.Length + ") is not a whole number of sectors; writing is refused.");
        _sectors = _d.Length / Sector - 1;
        uint numFat = U32(0x2C);
        for (int i = 0; i < numFat; i++) _fatSectors.Add(U32(0x4C + 4 * i));
        for (int i = (int)numFat; i < 109; i++)
            if (U32(0x4C + 4 * i) != FreeSect) throw new RssFormatException("The .RSS header lists FAT sectors past its FAT count; writing is refused.");
        _fat = new uint[_fatSectors.Count * PerSector];
        for (int k = 0; k < _fatSectors.Count; k++)
            for (int i = 0; i < PerSector; i++) _fat[k * PerSector + i] = BitConverter.ToUInt32(_d, Off(_fatSectors[k]) + 4 * i);
        _dirChain = Chain(U32(0x30));
        foreach (var s in _dirChain)
            for (int i = 0; i < Sector; i += 128) _dir.Add(_d.AsSpan(Off(s) + i, 128).ToArray());
        _miniFatChain = U32(0x40) == 0 ? new List<uint>() : Chain(U32(0x3C));
        if (_miniFatChain.Count != U32(0x40)) throw new RssFormatException("The .RSS mini FAT length disagrees with its header; writing is refused.");
        _miniFat = new uint[_miniFatChain.Count * PerSector];
        for (int k = 0; k < _miniFatChain.Count; k++)
            for (int i = 0; i < PerSector; i++) _miniFat[k * PerSector + i] = BitConverter.ToUInt32(_d, Off(_miniFatChain[k]) + 4 * i);
        _rootChain = EntrySize(0) == 0 ? new List<uint>() : Chain(EntryStart(0));
        Walk(EntryChild(0), "", 0);
    }

    ushort U16(int o) => BitConverter.ToUInt16(_d, o);
    uint U32(int o) => BitConverter.ToUInt32(_d, o);
    static int Off(uint s) => (int)((s + 1) * Sector);
    uint EntryStart(int id) => BitConverter.ToUInt32(_dir[id], 0x74);
    uint EntrySize(int id) => BitConverter.ToUInt32(_dir[id], 0x78);
    uint EntryChild(int id) => BitConverter.ToUInt32(_dir[id], 0x4C);

    List<uint> Chain(uint start)
    {
        var o = new List<uint>();
        for (uint s = start; s != EndOfChain; s = _fat[s])
        {
            if (s > MaxRegSect || s >= _fat.Length || o.Count > _fat.Length) throw new RssFormatException("A sector chain in the .RSS is damaged; writing is refused.");
            o.Add(s);
        }
        return o;
    }

    List<uint> MiniChain(uint start, uint size)
    {
        var o = new List<uint>();
        if (size == 0) return o;
        for (uint s = start; s != EndOfChain; s = _miniFat[s])
        {
            if (s >= _miniFat.Length || o.Count > _miniFat.Length) throw new RssFormatException("A mini sector chain in the .RSS is damaged; writing is refused.");
            o.Add(s);
        }
        return o;
    }

    void Walk(uint id, string prefix, int depth)
    {
        if (id == NoStream) return;
        if (id >= _dir.Count || depth > 256) throw new RssFormatException("The .RSS directory is damaged; writing is refused.");
        var e = _dir[(int)id];
        Walk(BitConverter.ToUInt32(e, 0x44), prefix, depth + 1);
        int nl = BitConverter.ToUInt16(e, 0x40);
        var name = nl >= 2 ? Encoding.Unicode.GetString(e, 0, nl - 2) : "";
        var path = prefix.Length == 0 ? name : prefix + "/" + name;
        if (e[0x42] == 2) _paths[path] = (int)id;
        else if (e[0x42] == 1) Walk(BitConverter.ToUInt32(e, 0x4C), path, depth + 1);
        Walk(BitConverter.ToUInt32(e, 0x48), prefix, depth + 1);
    }

    public bool HasStream(string path) => _paths.ContainsKey(path);

    // ---------------- allocation ----------------

    uint NewSectorAtEnd()
    {
        uint s = (uint)_sectors;
        while (s >= _fat.Length)
        {
            // grow the FAT by one sector, placed at the end of the file
            if (_fatSectors.Count >= 109) throw new RssFormatException("The written .RSS would need more than 109 FAT sectors; writing is refused.");
            uint fs = (uint)_sectors;
            Array.Resize(ref _fat, _fat.Length + PerSector);
            for (int i = _fat.Length - PerSector; i < _fat.Length; i++) _fat[i] = FreeSect;
            _fatSectors.Add(fs);
            GrowFile(); _fat[fs] = FatSect;
            s = (uint)_sectors;
        }
        GrowFile();
        return s;
    }

    void GrowFile()
    {
        _sectors++;
        if (_d.Length < (_sectors + 1) * Sector) Array.Resize(ref _d, (_sectors + 1) * Sector);
    }

    uint AllocSector()
    {
        for (uint i = 0; i < _sectors && i < _fat.Length; i++)
            if (_fat[i] == FreeSect) { _fat[i] = EndOfChain; return i; }
        uint s = NewSectorAtEnd();
        _fat[s] = EndOfChain;
        return s;
    }

    void FreeSector(uint s) { _fat[s] = FreeSect; Array.Clear(_d, Off(s), Sector); }

    int MiniSectorsInStream => (int)(EntrySize(0) / MiniSector);

    uint AllocMini()
    {
        for (uint i = 0; i < MiniSectorsInStream && i < _miniFat.Length; i++)
            if (_miniFat[i] == FreeSect) { _miniFat[i] = EndOfChain; return i; }
        uint m = (uint)MiniSectorsInStream;
        if (m >= _miniFat.Length)
        {
            uint ns = AllocSector();
            if (_miniFatChain.Count > 0) _fat[_miniFatChain[^1]] = ns;
            _miniFatChain.Add(ns);
            Array.Resize(ref _miniFat, _miniFat.Length + PerSector);
            for (int i = _miniFat.Length - PerSector; i < _miniFat.Length; i++) _miniFat[i] = FreeSect;
        }
        uint newSize = (m + 1) * MiniSector;
        while (_rootChain.Count * Sector < newSize)
        {
            uint ns = AllocSector();
            Array.Clear(_d, Off(ns), Sector);
            if (_rootChain.Count > 0) _fat[_rootChain[^1]] = ns;
            _rootChain.Add(ns);
        }
        SetEntry(0, _rootChain.Count > 0 ? _rootChain[0] : EndOfChain, newSize);
        _miniFat[m] = EndOfChain;
        return m;
    }

    int MiniOff(uint m) => Off(_rootChain[(int)(m * MiniSector / Sector)]) + (int)(m * MiniSector % Sector);
    void FreeMini(uint m) { _miniFat[m] = FreeSect; Array.Clear(_d, MiniOff(m), MiniSector); }

    void SetEntry(int id, uint start, uint size)
    {
        BitConverter.TryWriteBytes(_dir[id].AsSpan(0x74), start);
        BitConverter.TryWriteBytes(_dir[id].AsSpan(0x78), size);
        BitConverter.TryWriteBytes(_dir[id].AsSpan(0x7C), 0u);
    }

    /// <summary>Replace the bytes of one existing stream. Streams are never added, removed or renamed. The unused
    /// bytes after the end of the stream in its last sector (slack; RSLogix leaves old bytes there) are zeroed, unless
    /// keepSlack (used by the no-edit rebuild proof) keeps what the source had there.</summary>
    public void Replace(string path, byte[] data, bool keepSlack = false)
    {
        if (!_paths.TryGetValue(path, out var id)) throw new RssFormatException("The .RSS has no stream " + path + "; writing is refused.");
        if (data.Length == 0) throw new RssFormatException("Writing an empty stream (" + path + ") is not supported.");
        uint oldStart = EntryStart(id), oldSize = EntrySize(id);
        bool wasMini = oldSize < Cutoff, isMini = data.Length < Cutoff;
        var oldReg = !wasMini ? Chain(oldStart) : new List<uint>();
        var oldMini = wasMini ? MiniChain(oldStart, oldSize) : new List<uint>();
        uint start;
        if (!isMini)
        {
            foreach (var m in oldMini) FreeMini(m);
            int need = (data.Length + Sector - 1) / Sector;
            var chain = oldReg.Take(need).ToList();
            foreach (var s in oldReg.Skip(need)) FreeSector(s);
            while (chain.Count < need) chain.Add(AllocSector());
            for (int i = 0; i < chain.Count; i++)
            {
                _fat[chain[i]] = i + 1 < chain.Count ? chain[i + 1] : EndOfChain;
                int off = Off(chain[i]), n = Math.Min(Sector, data.Length - i * Sector);
                if (!keepSlack || i >= oldReg.Count) Array.Clear(_d, off, Sector);
                Array.Copy(data, i * Sector, _d, off, n);
            }
            start = chain[0];
        }
        else
        {
            foreach (var s in oldReg) FreeSector(s);
            int need = (data.Length + MiniSector - 1) / MiniSector;
            var chain = oldMini.Take(need).ToList();
            foreach (var m in oldMini.Skip(need)) FreeMini(m);
            while (chain.Count < need) chain.Add(AllocMini());
            for (int i = 0; i < chain.Count; i++)
            {
                _miniFat[chain[i]] = i + 1 < chain.Count ? chain[i + 1] : EndOfChain;
                int off = MiniOff(chain[i]), n = Math.Min(MiniSector, data.Length - i * MiniSector);
                if (!keepSlack || i >= oldMini.Count) Array.Clear(_d, off, MiniSector);
                Array.Copy(data, i * MiniSector, _d, off, n);
            }
            start = chain[0];
        }
        SetEntry(id, start, (uint)data.Length);
        if (!Changed.Contains(path)) Changed.Add(path);
    }

    /// <summary>The whole file: header, FAT, mini FAT and directory written back from the tables.</summary>
    public byte[] ToBytes()
    {
        var o = _d.AsSpan(0, (_sectors + 1) * Sector).ToArray();
        void Put(int off, uint v) => BitConverter.TryWriteBytes(o.AsSpan(off), v);
        Put(0x2C, (uint)_fatSectors.Count);
        for (int i = 0; i < 109; i++) Put(0x4C + 4 * i, i < _fatSectors.Count ? _fatSectors[i] : FreeSect);
        Put(0x3C, _miniFatChain.Count > 0 ? _miniFatChain[0] : EndOfChain);
        Put(0x40, (uint)_miniFatChain.Count);
        for (int k = 0; k < _fatSectors.Count; k++)
            for (int i = 0; i < PerSector; i++) Put(Off(_fatSectors[k]) + 4 * i, _fat[k * PerSector + i]);
        for (int k = 0; k < _miniFatChain.Count; k++)
            for (int i = 0; i < PerSector; i++) Put(Off(_miniFatChain[k]) + 4 * i, _miniFat[k * PerSector + i]);
        for (int k = 0; k < _dirChain.Count; k++)
            for (int i = 0; i < 4; i++) _dir[k * 4 + i].CopyTo(o, Off(_dirChain[k]) + 128 * i);
        return o;
    }
}
