// Copyright (c) Bartlow Enterprises. All rights reserved.
// Live data-table overlay for the editor monitor. Words come from PCCC 0xA2 reads only.
// This type never writes a PLC. Used by both the Avalonia Linux and Windows builds.
namespace Studio500.Ladder;

public sealed class LiveTable
{
    readonly Dictionary<string, int[]> _files = new(StringComparer.Ordinal);
    // Which words actually came back from a PLC read. A word that was never read is not live,
    // so GetWord returns null for it instead of a padding zero.
    readonly Dictionary<string, bool[]> _read = new(StringComparer.Ordinal);
    /// <summary>UTC time of the last poll in which at least one read succeeded.</summary>
    public DateTime Utc { get; set; }
    /// <summary>Monitor poll period, for the "live from the PLC" banners.</summary>
    public int PollMs { get; set; }
    /// <summary>Incremented once per completed poll, so views can tell a new poll from a repaint.</summary>
    public long Polls { get; set; }
    public string? Error { get; set; }
    public bool Online { get; set; }
    public string PlcIp { get; set; } = "";
    /// <summary>Driver text that replaces the EtherNet/IP line (for example the RSLinx Classic path). Null = the default line.</summary>
    public string? DriverLabel { get; set; }
    public int Port { get; set; }
    public string ModeText { get; set; } = "";
    /// <summary>S:1/0-4 mode code from the last poll; null until S:1 is read.</summary>
    public int? ModeCode { get; set; }
    /// <summary>S:15 low byte (node address) from the last poll; null until read.</summary>
    public int? Node { get; set; }
    public string FaultText { get; set; } = "";
    /// <summary>S:1/5 Forces Enabled (1 Dec 2026: S2:1 0x26 and 0x66 both have this bit set; always 1 on FRN 9,
    /// 1763-RM001D p.469). Chrome shows Enabled/Disabled only when ForcesInstalled is set .</summary>
    public bool? ForcesEnabled { get; set; }
    public bool? ForcesInstalled { get; set; }
    public string DriverText { get; set; } = "";
    public string NodeText { get; set; } = "";

    public void ClearFiles() { _files.Clear(); _read.Clear(); }

    public void SetFile(string key, int[] words)
    {
        _files[key] = words;
        var r = new bool[words.Length];
        Array.Fill(r, true);
        _read[key] = r;
    }

    public void SetWords(string key, int dest, short[] words)
    {
        for (int i = 0; i < words.Length; i++)
            SetWord(key, dest + i, words[i] & 0xFFFF);
    }

    public void SetWord(string key, int index, int value)
    {
        if (!_files.TryGetValue(key, out var w) || index >= w.Length)
        {
            int n = Math.Max(index + 1, w?.Length ?? 0);
            var nwords = new int[n];
            if (w is not null) Array.Copy(w, nwords, w.Length);
            w = nwords;
            _files[key] = w;
        }
        w[index] = value;
        if (!_read.TryGetValue(key, out var r) || index >= r.Length)
        {
            var nr = new bool[w.Length];
            if (r is not null) Array.Copy(r, nr, r.Length);
            r = nr;
            _read[key] = r;
        }
        r[index] = true;
    }

    public bool TryGetFile(string key, out int[] words) => _files.TryGetValue(key, out words!);

    /// <summary>True when this word came back from a PLC read (not padding).</summary>
    public bool IsRead(string key, int index)
        => _read.TryGetValue(key, out var r) && index >= 0 && index < r.Length && r[index];

    /// <summary>Number of words of a file that came back from a PLC read.</summary>
    public int ReadCount(string key) => _read.TryGetValue(key, out var r) ? r.Count(x => x) : 0;

    /// <summary>Live word, or null when it was never read (a padding zero is never reported as live).</summary>
    public int? GetWord(string key, int index)
        => _files.TryGetValue(key, out var w) && index >= 0 && index < w.Length && IsRead(key, index) ? w[index] : null;

    public int? Value(Operand op)
    {
        if (!op.IsAddress || op.IsIndirect || op.HashPrefix || op.BitOnly) return null;
        int idx = op.Element * FileTypes.WordsPerElement[op.FileType] + op.Word;
        return GetWord(op.DataKey, idx);
    }

    public int? Signed(Operand op)
    {
        var v = Value(op);
        return v is int w ? FileTypes.S16(w) : null;
    }

    public bool? Bit(Operand op)
    {
        var v = Value(op);
        if (v is null || !op.IsBit) return null;
        return ((v.Value >> op.Bit!.Value) & 1) == 1;
    }

    /// <summary>S2 words as a DataFile for StatusFile.Decode, or null if S2 has not been read yet.</summary>
    public DataFile? S2File()
        => _files.TryGetValue("S2", out var w) ? new DataFile('S', 2, w) : null;

    public void RefreshStatusFields()
    {
        int? s1 = GetWord("S2", 1);
        int? s6 = GetWord("S2", 6);
        int? s15 = GetWord("S2", 15);
        if (s1 is int v)
        {
            int mode = v & 0x1F;
            ModeCode = mode;
            ModeText = StatusFile.Modes.TryGetValue(mode, out var m) ? $"{m} ({mode})" : $"{mode} (not a listed mode)";
            ForcesEnabled = ((v >> 5) & 1) == 1;
            ForcesInstalled = ((v >> 6) & 1) == 1;
        }
        else { ModeText = "online (S:1 not read yet)"; ModeCode = null; }
        FaultText = s6 is int f ? (f == 0 ? "No fault (S:6 = 0000h)" : $"Major Error S:6 = {f:X4}h") : "";
        NodeText = s15 is int n ? (n & 0xFF).ToString() : "-";
        Node = s15 is int n2 ? n2 & 0xFF : null;
        string drv = DriverLabel ?? (string.IsNullOrEmpty(PlcIp) ? "EtherNet/IP" : $"EtherNet/IP {PlcIp}:{Port}");
        DriverText = Online ? drv + " (read-only)" : drv;
    }
}
