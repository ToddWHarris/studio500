// Copyright (c) Bartlow Enterprises. All rights reserved.
// .RSS to the RSLogix 500 .SLC / .EAS export text (the owner's step 1, 2026: open an .RSS, Save As .s5l, lose nothing).
// The program is then built by the same .SLC parser as an import (SlcFormat.Parse, DocsLoader.LoadText), so an .RSS
// opens as the project its own RSLogix export would import as. Every layout and text format below was matched byte for
// byte against RSLogix's own exports of the same projects (Verify section 23, rss-full-read-20261207/slcgen.py):
// the 8 station programs, the Dec 5 bench capture UNTITLED_r1, UNTITLED (1121) and the MODBUS demo. Anything not
// in a proven form is listed in NotVerified and no text is produced: nothing is guessed, no module, catalog number,
// address or tag name is invented.
//
// Layouts (all u16 little endian unless said):
// - PROCESSOR: CProc, u16 processor code, u16 second code, CString comms path, 6 bytes, CString project name.
// - IO CONFIGURATION: CIOInfo, u16 processor code, u16 slot count. Slot 0: 30 bytes (SCAN_IN at +8, SCAN_OUT at +14,
//   2 * slots + 2 at +26), u16 G file length at +28, G file words. Slots 1..n: 17 words (1, 0, ?, 0, slot, 0, input
//   words, input offset, 0, output words, output offset, 1, 7, module code, 0, 0, 0).
// - DATA FILES: CDataHolder, then groups (u16 count, records): data files, function files, M files. Record: class tag,
//   u16 type, 6 zero bytes, u16 elements, u16 words per element, u16 0, u16 0xFFFF, words; O and I then hold an
//   (ON, OFF) force word pair per word; then u16 file number, u8 0, CString file name, u32 0.
using System.Globalization;
using System.Text;

namespace Studio500.Ladder.Rss;

/// <summary>One CDataFile / CSlcMDataFile record. Group 0 data files, 1 function files, 2 M files.</summary>
public sealed record RssDataRecord(int Group, string Class, int Type, int FileNumber, int Count, int WordsPerElement, int[] Words, int[]? Forces, string Name);

/// <summary>One I/O slot. Slot 0 is the controller (G file words); others have a module code.</summary>
public sealed record RssSlot(int Slot, int InWords, int OutWords, int[] GFile, int ModuleCode);

public sealed class RssSlcResult
{
    /// <summary>The whole .SLC text, as RSLogix 500 exports it. Null when anything is not verified.</summary>
    public string? SlcText { get; set; }
    /// <summary>The .EAS text (symbols, address descriptions, data file names, program file descriptions).</summary>
    public string? EasText { get; set; }
    /// <summary>Everything that kept the text from being produced, in plain words. Empty when SlcText is set.</summary>
    public List<string> NotVerified { get; } = new();
    public int ProcessorCode { get; set; } = -1;
    /// <summary>"Bul.1766     MicroLogix 1400 Series A" when the code is proven; null otherwise.</summary>
    public string? ProcessorText { get; set; }
    public string? ProjectName { get; set; }
    public List<RssSlot> Slots { get; } = new();
    public List<RssDataRecord> Data { get; } = new();
    public bool Complete => SlcText is not null && EasText is not null && NotVerified.Count == 0;
}

public static class RssSlc
{
    public static readonly string[] SectionNames = { "DATA FILES", "IO CONFIGURATION", "PROCESSOR" };

    /// <summary>Processor codes proven against an RSLogix START line of the same project: (catalog, description,
    /// header style). 0x3E UNTITLED_r1 and the 8 stations; 0x3F rss-research/samples/UNTITLED.RSS (1121); 0x3D the bench
    /// ML1100 (R4 family RSS, SLOTS.SLC: same ladder, same slot 0 bytes); 0x37 the MODBUS demo. Logic edits ML1100 and
    /// ML1400 only; 0x37 text is proven but the program is not opened for Save As (see RssImport).</summary>
    static readonly Dictionary<int, (string Cat, string Desc)> Processors = new()
    {
        [0x3E] = ("Bul.1766", "Bul.1766     MicroLogix 1400 Series A"),
        [0x3F] = ("Bul.1766", "Bul.1766     MicroLogix 1400 Series B"),
        [0x3D] = ("Bul.1763", "Bul.1763     MicroLogix 1100 Series B"),
        [0x37] = ("Bul.1764", "Bul.1764     Micrologix 1500 LRP Series C "),
    };
    /// <summary>Processors whose SLOT 0 line carries the IOCARD list (1100, 1400 exports); 1500 has none.</summary>
    static readonly HashSet<int> IoCardProcessors = new() { 0x3D, 0x3E, 0x3F };

    /// <summary>Expansion module codes proven by the station exports (SLOT n lines): catalog and description.</summary>
    static readonly Dictionary<int, (string Cat, string Desc)> Modules = new()
    {
        [0x61] = ("1762-IQ16", "16-Input 10/30 VDC"),
        [0x79] = ("1762-OW16", "16-Output (RLY) 240 VAC"),
        [0x67] = ("1762-OB16", "16-Output (TRANS-SRC) 10/50 VDC"),
    };

    /// <summary>Data file type codes proven against DATA sections (A only on the SLC 5/0x demos, so not used here).</summary>
    static readonly Dictionary<int, char> DataTypes = new()
    {
        [0] = 'O', [1] = 'I', [2] = 'S', [3] = 'B', [4] = 'T', [5] = 'C', [6] = 'R', [7] = 'N', [8] = 'F',
    };
    const int UnusedType = 10;

    /// <summary>Function file type codes and their per-element line layout (d 16-bit signed, h hex word, L 32-bit, a
    /// trailing _ means the line ends with a space), learned from every function section of the paired exports
    /// (learnff.py: 0 mismatches). Blank: a blank line after each element.</summary>
    static readonly Dictionary<int, string> FunctionNames = new()
    {
        [17] = "HSC", [45] = "PTOX", [20] = "STI", [21] = "EII", [23] = "RTC", [24] = "BHI", [25] = "MMI", [28] = "CS",
        [29] = "IOS", [46] = "PWMX", [38] = "LCD", [39] = "ES", [31] = "DLS", [18] = "PTO", [30] = "PWM", [27] = "TPI", [26] = "DAT",
    };
    static readonly Dictionary<string, (string[] Lines, bool Blank)> Templates = new()
    {
        ["HSC"] = (new[] { "ddhhd", "LLLLL", "ddd" }, true),
        ["PTOX"] = (new[] { "dhdLLL", "LLL" }, true),
        ["STI"] = (new[] { "ddhd" }, true),
        ["EII"] = (new[] { "ddhd" }, true),
        ["RTC"] = (new[] { "dddddddh_" }, false),
        ["BHI"] = (new[] { "ddddddd" }, true),
        ["MMI"] = (new[] { "dddddddh_" }, false),
        ["PWMX"] = (new[] { "dhdLLddd" }, true),
        ["LCD"] = (new[] { "hhdddddd_", "dddddddd_" }, false),
        ["PTO"] = (new[] { "dhdddd", "LLL" }, true),
        ["PWM"] = (new[] { "dhdddddd" }, true),
        ["TPI"] = (new[] { "ddd" }, true),
        ["DAT"] = (new[] { "hdddddddddd" }, true),
    };
    static readonly HashSet<string> GridFunctions = new() { "CS", "IOS", "ES" };

    const string NL = "\r\n";
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public static RssSlcResult Build(RssProject proj)
    {
        var res = new RssSlcResult();
        var nv = res.NotVerified;
        byte[]? Sec(string n)
        {
            if (proj.Sections.TryGetValue(n, out var b)) return b;
            nv.Add("the project has no " + n + " section");
            return null;
        }
        var procB = Sec("PROCESSOR"); var ioB = Sec("IO CONFIGURATION"); var dataB = Sec("DATA FILES");
        try { if (procB is not null) ReadProcessor(procB, res); }
        catch (RssFormatException ex) { nv.Add("PROCESSOR: " + ex.Message); }
        try { if (ioB is not null) ReadIo(ioB, res); }
        catch (RssFormatException ex) { nv.Add("I/O configuration: " + ex.Message); }
        try { if (dataB is not null) ReadData(dataB, res); }
        catch (RssFormatException ex) { nv.Add("DATA FILES: " + ex.Message); }
        if (res.ProcessorCode >= 0)
        {
            if (Processors.TryGetValue(res.ProcessorCode, out var pr)) res.ProcessorText = pr.Desc.TrimEnd();
            else nv.Add($"processor code 0x{res.ProcessorCode:X2} is not proven against an RSLogix export, so the processor type is not shown");
        }
        string? header = nv.Count == 0 ? Header(res, nv) : null;
        string? ladder = Ladder(proj, res, nv);
        string? data = nv.Count == 0 ? DataText(res, nv) : null;
        string? eas = Eas(proj, res, nv);
        if (nv.Count == 0 && header is not null && ladder is not null && data is not null && eas is not null)
        {
            res.SlcText = header + ladder + data;
            res.EasText = eas;
        }
        return res;
    }

    // ---------------- sections ----------------

    static void ReadProcessor(byte[] d, RssSlcResult res)
    {
        var r = new CArchive(d, "PROCESSOR");
        if (r.Tag() != "CProc") throw new RssFormatException("it does not start with a processor record");
        res.ProcessorCode = r.U16();
        r.U16(); r.CString(); r.Bytes(6);
        res.ProjectName = r.CString();
    }

    static int U16(byte[] b, int i) => i + 2 <= b.Length ? BitConverter.ToUInt16(b, i) : throw new RssFormatException("the section ends early");

    // Slot 0 bytes 0..27 seen in every 1100/1400/1500 project, with the variable bytes (8, 14, 26) zeroed.
    static readonly byte[] Slot0Pattern = Convert.FromHexString("00000010000000000000000000000000000000020000000000000000");

    static void ReadIo(byte[] d, RssSlcResult res)
    {
        var r = new CArchive(d, "IO CONFIGURATION");
        if (r.Tag() != "CIOInfo") throw new RssFormatException("it does not start with an I/O record");
        int i = r.Pos;
        int code = U16(d, i), n = U16(d, i + 2);
        if (res.ProcessorCode >= 0 && code != res.ProcessorCode) throw new RssFormatException($"its processor code 0x{code:X2} differs from the PROCESSOR section (0x{res.ProcessorCode:X2})");
        if (n is < 1 or > 31) throw new RssFormatException($"it lists {n} slots");
        i += 4;
        if (i + 30 > d.Length) throw new RssFormatException("slot 0 ends early");
        var s0 = d.AsSpan(i, 28).ToArray();
        int sin = s0[8], sout = s0[14], cnt = s0[26];
        var chk = (byte[])s0.Clone(); chk[8] = 0; chk[14] = 0; chk[26] = 0;
        if (!chk.AsSpan().SequenceEqual(Slot0Pattern)) throw new RssFormatException("slot 0 is not in the proven layout (" + Convert.ToHexString(s0) + ")");
        if (cnt != 2 * n + 2) throw new RssFormatException($"slot 0 byte 26 is {cnt}, not {2 * n + 2} (2 x slots + 2) as in every proven project");
        int g = U16(d, i + 28);
        if (i + 30 + 2 * g > d.Length) throw new RssFormatException("slot 0 G file ends early");
        var gw = Enumerable.Range(0, g).Select(k => U16(d, i + 30 + 2 * k)).ToArray();
        res.Slots.Add(new RssSlot(0, sin, sout, gw, -1));
        i += 30 + 2 * g;
        for (int k = 1; k < n; k++)
        {
            if (i + 34 > d.Length) throw new RssFormatException($"slot {k} ends early");
            var f = Enumerable.Range(0, 17).Select(j => U16(d, i + 2 * j)).ToArray();
            if (f[0] != 1 || f[1] != 0 || f[3] != 0 || f[4] != k || f[5] != 0 || f[8] != 0 || f[11] != 1 || f[12] != 7 || f[14] != 0 || f[15] != 0 || f[16] != 0)
                throw new RssFormatException($"slot {k} is not in the proven layout ({Convert.ToHexString(d, i, 34)})");
            if (!Modules.ContainsKey(f[13])) throw new RssFormatException($"slot {k} module code 0x{f[13]:X2} is not proven against an RSLogix export, so its catalog number is not shown");
            res.Slots.Add(new RssSlot(k, f[6], f[9], Array.Empty<int>(), f[13]));
            i += 34;
        }
        if (i != d.Length) throw new RssFormatException($"{d.Length - i} byte(s) after the last slot were not read");
    }

    static void ReadData(byte[] d, RssSlcResult res)
    {
        var r = new CArchive(d, "DATA FILES");
        if (r.Tag() != "CDataHolder") throw new RssFormatException("it does not start with a data file list");
        int group = 0;
        while (r.Pos < d.Length)
        {
            if (group > 2) throw new RssFormatException("it has more than three record groups");
            int n = r.U16();
            for (int k = 0; k < n; k++)
            {
                var cls = r.Tag();
                if (cls is not ("CDataFile" or "CSlcMDataFile")) throw new RssFormatException("record class " + cls + " is not known");
                int typ = r.U16();
                var six = r.Bytes(6);
                int cnt = r.U16(), wpe = r.U16(), c = r.U16(), dd = r.U16();
                if ((long)cnt * wpe > 65536) throw new RssFormatException($"a file claims {cnt} x {wpe} words");
                var words = new int[cnt * wpe];
                for (int w = 0; w < words.Length; w++) words[w] = r.U16();
                int[]? forces = null;
                if (group == 0 && typ is 0 or 1)
                {
                    forces = new int[2 * cnt];
                    for (int w = 0; w < forces.Length; w++) forces[w] = r.U16();
                }
                int fn = r.U16(); int x = r.U8(); string name = r.CString(); uint tail = r.U32();
                if (six.Any(b => b != 0) || c != 0 || dd != 0xFFFF || x != 0 || tail != 0)
                    throw new RssFormatException($"file {fn} (type {typ}) has header fields not seen in any proven project");
                res.Data.Add(new RssDataRecord(group, cls, typ, fn, cnt, wpe, words, forces, name));
            }
            group++;
        }
        if (group != 3) throw new RssFormatException($"it has {group} record groups where 3 are expected");
    }

    // ---------------- text ----------------

    static string Header(RssSlcResult res, List<string> nv)
    {
        if (res.Slots.Count == 0) { nv.Add("no I/O slots were read"); return ""; }
        var (cat, desc) = Processors[res.ProcessorCode];
        var sb = new StringBuilder();
        sb.Append("START ").Append(cat).Append("    % ").Append(desc).Append(" %").Append(NL).Append(NL)
          .Append("% PROCESSOR RACK CONFIGURATION INFORMATION %").Append(NL)
          .Append("% SLOT CONFIGURATION INFORMATION %").Append(NL);
        var s0 = res.Slots[0];
        string ioc = $"IOCARD 4096 0 {s0.InWords} 0 0 {s0.OutWords} 0 0 0 2 0 0";
        bool hasIoc = IoCardProcessors.Contains(res.ProcessorCode);
        sb.Append("SLOT 0 ").Append(cat.PadRight(12)).Append("% ").Append(desc).Append(" %  SCAN_IN ").Append(s0.InWords)
          .Append(" SCAN_OUT ").Append(s0.OutWords).Append("  G_FILE ").Append(s0.GFile.Length).Append(NL)
          .Append("     ").Append(string.Join(" ", s0.GFile)).Append(hasIoc ? " " + ioc : "").Append(NL);
        foreach (var s in res.Slots.Skip(1))
        {
            if (!hasIoc) { nv.Add("expansion slots on this processor are not proven"); return ""; }
            var (mc, md) = Modules[s.ModuleCode];
            sb.Append("SLOT ").Append(s.Slot).Append(' ').Append(mc.PadRight(12)).Append("% ").Append(md).Append(" %  SCAN_IN ")
              .Append(s.InWords).Append(" SCAN_OUT ").Append(s.OutWords).Append("  ").Append(ioc).Append(NL);
        }
        return sb.Append(NL).Append(NL).ToString();
    }

    static string? Ladder(RssProject proj, RssSlcResult res, List<string> nv)
    {
        int before = nv.Count;
        var sb = new StringBuilder();
        var lad = proj.Files.Where(f => (f.Type & 0x7F) == 1).ToList();
        foreach (var f in proj.Files.Where(f => (f.Type & 0x7F) != 1 && f.Rungs.Count > 0))
            nv.Add($"program file {f.Number} has type {f.Type} and {f.Rungs.Count} rung(s); only ladder files (type 1) are proven");
        sb.Append("PROJECT \"").Append(res.ProjectName ?? "").Append('"').Append(NL);
        if (res.ProjectName is null) nv.Add("the project name was not read");
        foreach (var f in lad.Where(f => f.Name.Length > 0)) sb.Append("     ").Append(f.Number).Append(" \"").Append(f.Name).Append('"').Append(NL);
        sb.Append(NL);
        foreach (var f in lad)
        {
            if (!f.HasEndRung) nv.Add($"LAD {f.Number} does not end with the END rung");
            sb.Append("LADDER ").Append(f.Number).Append(NL);
            foreach (var rg in f.Rungs)
            {
                if (rg.NotVerified.Count > 0) nv.Add($"LAD {f.Number} rung {rg.Index}: {string.Join("; ", rg.NotVerified)}");
                sb.Append("% Rung: ").Append(rg.Index).Append(" %").Append(NL).Append(rg.Text).Append(' ').Append(NL);
                if (proj.RungDocs.TryGetValue((f.Number, rg.Index), out var doc))
                    sb.Append("% TITLE/RUNG DESCRIPTION  ATTACHED TO:").Append(doc.AttachedToOutput ? "OUTPUT" : "RUNG").Append(NL)
                      .Append("TITLE:").Append(doc.Title).Append(NL).Append("RUNG DESCRIPTION:").Append(NL).Append(doc.Description).Append('%').Append(NL).Append(NL);
            }
            sb.Append(NL);
        }
        sb.Append(NL);   // one more blank line after the last LADDER section
        return nv.Count == before ? sb.ToString() : null;
    }

    static short S16(int w) => unchecked((short)w);
    static int S32(int lo, int hi) => unchecked((int)((uint)lo | ((uint)hi << 16)));
    static string Label(string prefix, int e, bool pad = true) { var s = prefix + e.ToString(Inv); return pad ? s.PadRight(prefix.Length + 2) : s; }

    static string Grid(string prefix, int[] w, bool pad = true)
    {
        var sb = new StringBuilder();
        for (int k = 0; k < w.Length; k += 10)
        {
            sb.Append("% ").Append(Label(prefix, k, pad)).Append(" %");
            for (int j = k; j < Math.Min(k + 10, w.Length); j++) sb.Append(' ').Append(S16(w[j]).ToString(Inv).PadLeft(6));
            sb.Append(' ').Append(NL);
        }
        return sb.ToString();
    }

    static string? Float(int lo, int hi, int fn, int e, List<string> nv)
    {
        uint bits = (uint)lo | ((uint)hi << 16);
        float f = BitConverter.UInt32BitsToSingle(bits);
        if (float.IsNaN(f) || float.IsInfinity(f) || bits == 0x80000000u) { nv.Add($"F{fn}:{e} holds {(bits == 0x80000000u ? "-0" : f.ToString(Inv))}; how RSLogix writes that is not proven"); return null; }
        if (f != 0 && !(Math.Abs(f) >= 1e-4f && Math.Abs(f) < 1e7f)) { nv.Add($"F{fn}:{e} = {f.ToString("R", Inv)}: RSLogix's exponent form is not proven"); return null; }
        return f.ToString("G7", Inv);
    }

    static string? DataText(RssSlcResult res, List<string> nv)
    {
        int before = nv.Count;
        var outp = new List<string>();
        var reg = res.Data.Where(x => x.Group == 0).ToList();
        foreach (var x in reg)
        {
            if (x.Type == UnusedType) { if (x.Count != 0 || x.Name.Length != 0) nv.Add($"data file {x.FileNumber} has type code 10 with {x.Count} element(s); only empty type 10 (unused) is proven"); continue; }
            if (!DataTypes.ContainsKey(x.Type)) nv.Add($"data file {x.FileNumber} has type code {x.Type}, which no RSLogix export of these processors has proven (ST, L and A are not proven)");
            else if (x.WordsPerElement != FileTypes.WordsOf(DataTypes[x.Type].ToString())) nv.Add($"data file {x.FileNumber} has {x.WordsPerElement} words per element");
        }
        if (nv.Count > before) return null;
        reg = reg.Where(x => x.Type != UnusedType).ToList();
        foreach (int typ in new[] { 0, 1 })
        {
            var io = reg.Where(r => r.Type == typ).ToList();
            if (io.Count != 1) { nv.Add($"{(typ == 0 ? "O" : "I")} file count is {io.Count}"); return null; }
        }
        string[] ioName = { "O", "I" };
        foreach (int typ in new[] { 0, 1 })
        {
            var x = reg.First(r => r.Type == typ); int pos = 0; var secs = new List<string>();
            foreach (var s in res.Slots)
            {
                int n = typ == 0 ? s.OutWords : s.InWords;
                if (n == 0) continue;
                if (pos + n > x.Words.Length) { nv.Add($"the {ioName[typ]} file is shorter than the I/O configuration"); return null; }
                var sb = new StringBuilder();
                sb.Append("DATA ").Append(ioName[typ]).Append(':').Append(s.Slot).Append(NL).Append("% ").Append(ioName[typ]).Append(':').Append(s.Slot).Append(".0 % ");
                for (int j = 0; j < n; j++) sb.Append("0X").Append(x.Words[pos + j].ToString("X4", Inv)).Append(' ');
                secs.Add(sb.Append(NL).ToString());
                pos += n;
            }
            if (pos != x.Words.Length) { nv.Add($"the {ioName[typ]} file has {x.Words.Length} words but the I/O configuration accounts for {pos}"); return null; }
            if (secs.Count > 0) secs[^1] += NL;
            outp.AddRange(secs);
        }
        foreach (var x in reg.Where(r => r.Type > 1))
        {
            char L = DataTypes[x.Type];
            string p = L == 'S' ? "S:" : L + x.FileNumber.ToString(Inv) + ":";
            string hdr = "DATA " + p + "0" + (L == 'S' ? "" : " ") + NL;
            var w = x.Words;
            if (L is 'S' or 'B' or 'N') outp.Add(hdr + Grid(p, w, L != 'S'));
            else if (L is 'T' or 'C' or 'R')
            {
                var sb = new StringBuilder(hdr).Append(L == 'R' ? "% .CTL   .LEN   .POS    %" : "% .CTL   .PRE   .ACC    %").Append(NL);
                for (int e = 0; e < x.Count; e++)
                    sb.Append("0X").Append(w[3 * e].ToString("X4", Inv)).Append(' ').Append(S16(w[3 * e + 1]).ToString(Inv).PadLeft(6)).Append(' ')
                      .Append(S16(w[3 * e + 2]).ToString(Inv).PadLeft(6)).Append(" % ").Append(Label(p, e)).Append(" %").Append(NL);
                outp.Add(sb.ToString());
            }
            else
            {
                if (x.Count > 3) { nv.Add($"F{x.FileNumber} has {x.Count} elements; RSLogix's line wrap for more than 3 floats is not proven"); return null; }
                var sb = new StringBuilder(hdr).Append("% ").Append(Label(p, 0)).Append(" %");
                for (int e = 0; e < x.Count; e++)
                {
                    var v = Float(w[2 * e], w[2 * e + 1], x.FileNumber, e, nv);
                    if (v is null) return null;
                    sb.Append(' ').Append(v.PadLeft(13));
                }
                outp.Add(sb.Append(' ').Append(NL).ToString());
            }
        }
        for (int k = 0; k < outp.Count; k++) outp[k] += NL;
        foreach (var x in res.Data.Where(r => r.Group == 1))
        {
            if (!FunctionNames.TryGetValue(x.Type, out var nm)) { nv.Add($"function file type code {x.Type} (number {x.FileNumber}) is not proven"); return null; }
            string p = nm + x.FileNumber.ToString(Inv) + ":";
            if (nm == "DLS")
            {
                if (x.Count != 0) { nv.Add("the DLS function file holds data; its export form is not proven"); return null; }
                outp.Add("DATA DLS0:0\n\n");   // RSLogix writes this one with LF only
                continue;
            }
            string hdr = "DATA " + p + "0 " + NL;
            if (GridFunctions.Contains(nm)) { outp.Add(hdr + Grid(p, x.Words) + NL); continue; }
            var (lines, blank) = Templates[nm];
            int need = lines.Sum(l => l.TrimEnd('_').Sum(c => c == 'L' ? 2 : 1));
            if (need != x.WordsPerElement) { nv.Add($"{nm}{x.FileNumber} has {x.WordsPerElement} words per element; the proven layout has {need}"); return null; }
            var sb = new StringBuilder(hdr);
            for (int e = 0; e < x.Count; e++)
            {
                int wi = e * x.WordsPerElement;
                sb.Append("% ").Append(Label(p, e)).Append(" %").Append(NL);
                foreach (var ln in lines)
                {
                    var toks = new List<string>();
                    foreach (char k in ln.TrimEnd('_'))
                    {
                        if (k == 'h') toks.Add("0X" + x.Words[wi++].ToString("X4", Inv));
                        else if (k == 'd') toks.Add(S16(x.Words[wi++]).ToString(Inv).PadLeft(6));
                        else { toks.Add(S32(x.Words[wi], x.Words[wi + 1]).ToString(Inv).PadLeft(13)); wi += 2; }
                    }
                    sb.Append(string.Join(" ", toks)).Append(ln.EndsWith('_') ? " " : "").Append(NL);
                }
                if (blank) sb.Append(NL);
            }
            outp.Add(sb.Append(NL).ToString());
        }
        foreach (var x in res.Data.Where(r => r.Group == 2))
            if (x.Count != 0) { nv.Add($"M file {x.Name} holds data; its export form is not proven"); return null; }
        foreach (int typ in new[] { 0, 1 })
        {
            var x = reg.First(r => r.Type == typ); int pos = 0;
            foreach (var s in res.Slots)
            {
                int n = typ == 0 ? s.OutWords : s.InWords;
                if (n == 0) continue;
                var sb = new StringBuilder("FORCE ").Append(ioName[typ]).Append(':').Append(s.Slot.ToString("00", Inv)).Append(NL).Append("% ON     OFF  %").Append(NL);
                for (int j = 0; j < n; j++)
                    sb.Append("0X").Append(x.Forces![2 * (pos + j)].ToString("X4", Inv)).Append(" 0X").Append(x.Forces[2 * (pos + j) + 1].ToString("X4", Inv))
                      .Append(" % FORCE ").Append(ioName[typ]).Append(':').Append(s.Slot).Append('.').Append(j).Append(" %").Append(NL);
                pos += n;
                outp.Add(sb.Append(NL).Append(NL).ToString());
            }
        }
        return nv.Count == before ? string.Concat(outp) : null;
    }

    // ---------------- .EAS ----------------

    static string Q(string s) => "\"" + s.Replace("\"", "\"\"") + "\"";

    static string? Eas(RssProject proj, RssSlcResult res, List<string> nv)
    {
        int before = nv.Count;
        var rows = new List<string>();
        void Row(string key, string sym, IReadOnlyList<string> desc)
        {
            var d = desc.Take(5).ToList(); while (d.Count < 5) d.Add("");
            rows.Add(string.Join(",", new[] { key, "0", sym }.Concat(d).Concat(new[] { "0", "", "", "0", "" }).Select(Q)) + NL);
        }
        var pfile = new List<RssAddressRecord>();
        // RSLogix writes address rows in the order of the stored address text (B0003:000/00, C0005:..., I0001:...,
        // RTC0000:..., S0002:..., U:00004 ...; 8 station .EAS files), then DFILE rows, then PFILE rows.
        foreach (var a in proj.Addresses.OrderBy(a => a.StoredAddress, StringComparer.Ordinal))
        {
            if (a.StoredAddress.StartsWith("PFILE:", StringComparison.Ordinal)) { pfile.Add(a); continue; }
            if (a.StoredAddress.StartsWith("DFILE:", StringComparison.Ordinal))
            {
                // MEM DATABASE may also hold the data file name (a station, UNTITLED_r1); it must agree with DATA FILES.
                int dn = int.Parse(a.StoredAddress[6..], Inv);
                var df = res.Data.FirstOrDefault(r => r.Group == 0 && r.FileNumber == dn);
                if (a.Symbol.Length > 0 || a.Description.Skip(1).Any(x => x.Length > 0) || df is null || df.Name != (a.Description.Count > 0 ? a.Description[0] : ""))
                    nv.Add($"the data file {dn} name record in MEM DATABASE does not match DATA FILES");
                continue;
            }
            var key = RssReader.EasAddress(a.StoredAddress);
            if (key is null) { nv.Add("address record " + a.StoredAddress + " is in a form not proven against an RSLogix .EAS"); continue; }
            Row(key, a.Symbol, a.Description);
        }
        foreach (var x in res.Data.Where(r => r.Group == 0 && r.Name.Length > 0))
            Row("DFILE:" + x.FileNumber.ToString("00000", Inv), "", new[] { x.Name });
        // PFILE rows: the program file description (CLadFile), cut into 20-character lines as RSLogix exports it
        // ("JOB-F FIXTURE VERIFIC", "ATION"). MEM DATABASE holds a copy for some files only (a station file 5 has none);
        // a copy that disagrees is reported.
        static List<string> Chunks(string d) { var o = new List<string>(); for (int i = 0; i < d.Length; i += 20) o.Add(d.Substring(i, Math.Min(20, d.Length - i))); return o; }
        foreach (var a in pfile)
        {
            int pn = int.Parse(a.StoredAddress[6..], Inv);
            var f = proj.Files.FirstOrDefault(x => x.Number == pn);
            var want = f is null ? new List<string>() : Chunks(f.Description);
            var got = a.Description.ToList(); while (got.Count > 0 && got[^1].Length == 0) got.RemoveAt(got.Count - 1);
            if (a.Symbol.Length > 0 || !want.SequenceEqual(got)) nv.Add($"the program file {pn} description record in MEM DATABASE does not match the program file");
        }
        foreach (var f in proj.Files.Where(f => f.Description.Length > 0).OrderBy(f => f.Number))
        {
            if (f.Description.Length > 100) { nv.Add($"program file {f.Number} description is longer than 100 characters"); continue; }
            Row("PFILE:" + f.Number.ToString("00000", Inv), "", Chunks(f.Description));
        }
        return nv.Count == before ? string.Concat(rows) : null;
    }
}
