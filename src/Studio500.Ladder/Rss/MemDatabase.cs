// Copyright (c) Bartlow Enterprises. All rights reserved.
// The MEM DATABASE section of an .RSS (MFC class DBXMemMap), decoded in full for writing (7 Dec 2026). Layout, found
// on the .RSS files on the box and checked by parsing and writing back every one byte for byte (Verify):
//   DBXMemMap class tag, u32 1, u32 20, u32 5, u32 20, u32 0, u32 5, CString ("Valid Database Entry!" or empty), u32 40,
//   u32 last address record id, u32 0, u32 last rung documentation id, u32 0,
//   u16 n, n address records: u32 id, u32 0, u32 0, CString stored address (B0003:000/03), CString symbol,
//       5 CString description lines, u32 0, u32 id (again), u32 0,
//   u32 0, u16 m, m rung documentation records: u32 id, CString description, CString title, CString key
//       (RUNGffffff-rrrrrr = attached to that rung, or a stored address = attached to that output),
//   then u16 0.
// A rung points at its documentation record by id (CRung trailer bytes 8..11 in PROGRAM FILES). Ids are not byte
// offsets, so a record can change length without moving anything else. New records take the next id after the header's
// last id. The record order is a hash-map order RSLogix rebuilds on load; new records are added at the end.
using System.Text;

namespace Studio500.Ladder.Rss;

public sealed class MemDatabase
{
    public sealed class AddressRecord
    {
        public uint Id, Z1, Z2, Z3, Id2, Z4;
        public string Address = "", Symbol = "";
        public string[] Lines = new string[5];
    }

    public sealed class RungDocRecord
    {
        public uint Id;
        public string Description = "", Title = "", Key = "";
    }

    public byte[] Head = Array.Empty<byte>();
    public uint LastAddressId, H1, LastRungDocId, H2, Separator;
    public List<AddressRecord> Addresses { get; } = new();
    public List<RungDocRecord> RungDocs { get; } = new();
    public byte[] Tail = Array.Empty<byte>();

    public static MemDatabase Parse(byte[] m)
    {
        var r = new CArchive(m, "MEM DATABASE");
        if (r.Tag() != "DBXMemMap") throw new RssFormatException("MEM DATABASE does not start with DBXMemMap.");
        for (int i = 0; i < 6; i++) r.U32();
        r.CString();
        if (r.U32() != 40) throw new RssFormatException("MEM DATABASE header has an unknown size field.");
        var db = new MemDatabase { Head = m[..r.Pos] };
        db.LastAddressId = r.U32(); db.H1 = r.U32(); db.LastRungDocId = r.U32(); db.H2 = r.U32();
        int n = r.U16();
        for (int i = 0; i < n; i++)
        {
            var a = new AddressRecord { Id = r.U32(), Z1 = r.U32(), Z2 = r.U32(), Address = r.CString(), Symbol = r.CString() };
            for (int k = 0; k < 5; k++) a.Lines[k] = r.CString();
            a.Z3 = r.U32(); a.Id2 = r.U32(); a.Z4 = r.U32();
            db.Addresses.Add(a);
        }
        db.Separator = r.U32();
        int c = r.U16();
        for (int i = 0; i < c; i++)
            db.RungDocs.Add(new RungDocRecord { Id = r.U32(), Description = r.CString(), Title = r.CString(), Key = r.CString() });
        db.Tail = m[r.Pos..];
        return db;
    }

    /// <summary>Fields seen with one value only on every .RSS on the box; a file with another value is not written.</summary>
    public string? Unusual()
    {
        if (H1 != 0 || H2 != 0 || Separator != 0) return "MEM DATABASE header fields not seen before";
        if (Tail.Length != 2 || Tail[0] != 0 || Tail[1] != 0) return "MEM DATABASE ends with " + Tail.Length + " byte(s) not seen before";
        if (Addresses.Any(a => a.Z1 != 0 || a.Z2 != 0 || a.Z3 != 0 || a.Z4 != 0 || a.Id2 != a.Id)) return "MEM DATABASE address records with fields not seen before";
        if (Addresses.Count > 0 && Addresses.Max(a => a.Id) > LastAddressId) return "MEM DATABASE address ids above the header's last id";
        if (RungDocs.Count > 0 && RungDocs.Max(a => a.Id) > LastRungDocId) return "MEM DATABASE rung documentation ids above the header's last id";
        return null;
    }

    public byte[] Serialize()
    {
        if (Addresses.Count > 0xFFFF || RungDocs.Count > 0xFFFF) throw new RssFormatException("MEM DATABASE would hold more than 65535 records.");
        var o = new MemoryStream();
        var w = new BinaryWriter(o);
        w.Write(Head);
        w.Write(LastAddressId); w.Write(H1); w.Write(LastRungDocId); w.Write(H2);
        w.Write((ushort)Addresses.Count);
        foreach (var a in Addresses)
        {
            w.Write(a.Id); w.Write(a.Z1); w.Write(a.Z2);
            CString(w, a.Address); CString(w, a.Symbol);
            foreach (var l in a.Lines) CString(w, l);
            w.Write(a.Z3); w.Write(a.Id2); w.Write(a.Z4);
        }
        w.Write(Separator);
        w.Write((ushort)RungDocs.Count);
        foreach (var d in RungDocs) { w.Write(d.Id); CString(w, d.Description); CString(w, d.Title); CString(w, d.Key); }
        w.Write(Tail);
        w.Flush();
        return o.ToArray();
    }

    /// <summary>MFC CArchive CString length prefix: u8 below 255, 0xFF + u16 below 0xFFFE, else 0xFF 0xFFFF + u32;
    /// then the Latin-1 (ANSI) bytes.</summary>
    public static void CString(BinaryWriter w, string s)
    {
        if (s.Any(c => c > '\u00FF')) throw new RssFormatException("Text \"" + s + "\" has characters RSLogix 500 cannot store (it stores 8-bit ANSI text).");
        var b = Encoding.Latin1.GetBytes(s);
        if (b.Length < 255) w.Write((byte)b.Length);
        else if (b.Length < 0xFFFE) { w.Write((byte)0xFF); w.Write((ushort)b.Length); }
        else { w.Write((byte)0xFF); w.Write((ushort)0xFFFF); w.Write((uint)b.Length); }
        w.Write(b);
    }
}
