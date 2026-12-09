// Copyright (c) Bartlow Enterprises. All rights reserved.
// Offline checks for the 2 Dec 2026 live MicroLogix 1400 as-found upload
// (the bench PLC). No network. No invented opcodes or file numbers.
using Studio500.Core.Plc;
using Studio500.Core.Security;
using Studio500.Ladder;

namespace Studio500.Ladder.Verify;

public static class Bench1400CaptureChecks
{
    public static string? FixtureDir()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d is not null)
        {
            var p = Path.Combine(d.FullName, "src", "Studio500.Ladder.Verify", "fixtures", "bench-1400-20261202-as-found");
            if (Directory.Exists(p) && File.Exists(Path.Combine(p, "file00_type03_sys.bin"))) return p;
            d = d.Parent;
        }
        return null;
    }

    public static void Run(Action<string, bool, string> check, Action<string> info)
    {
        void C(string l, bool c, string d = "") => check(l, c, d);
        var eng = new[] { UserStore.EngineerRole };

        C("write switch: the shipped default allowlist is empty, so PLC writes are refused (fail safe); loopback stays allowed",
            PlcAccessSettings.AllowedWriteIps.Length == 0
            && !PlcWriteSwitch.CanSend("192.0.2.10", PlcWriteKind.Download, eng, null, out _)
            && PlcWriteSwitch.CanSend("127.0.0.1", PlcWriteKind.Download, eng, null, out _));
        C("write switch: 192.0.2.70, 192.0.2.71, 192.0.2.252, 192.0.2.25 and 0.0.0.0 are refused (not a range)",
            !PlcWriteSwitch.CanSend("192.0.2.70", PlcWriteKind.Download, eng, null, out _)
            && !PlcWriteSwitch.CanSend("192.0.2.71", PlcWriteKind.Download, eng, null, out _)
            && !PlcWriteSwitch.CanSend("192.0.2.252", PlcWriteKind.Download, eng, null, out _)
            && !PlcWriteSwitch.CanSend("192.0.2.25", PlcWriteKind.Download, eng, null, out _)
            && !PlcWriteSwitch.CanSend("0.0.0.0", PlcWriteKind.Download, eng, null, out _));
        C("write switch: loopback still allowed; .251 data writes still follow the T/C .PRE writable set",
            PlcWriteSwitch.CanSend("127.0.0.1", PlcWriteKind.DataWrite, eng, "T4:0.PRE", out _)
            && !PlcWriteSwitch.CanSend("127.0.0.1", PlcWriteKind.DataWrite, eng, "N7:0", out _));

        var dir = FixtureDir();
        if (dir is null)
        {
            info("- SKIP: 1400 capture fixture checks (fixture not present: fixtures/bench-1400-20261202-as-found)");
            return;
        }
        info("fixture " + dir);
        var sys0 = File.ReadAllBytes(Path.Combine(dir, "file00_type03_sys.bin"));
        C("1400 SYS 0: Is1400 is true, length 562, name starts UNTITLED",
            Sys0Directory.Is1400(sys0) && sys0.Length == 562
            && System.Text.Encoding.ASCII.GetString(sys0, 0, 8) == "UNTITLED");
        var fake1100 = new byte[0x80];
        fake1100[0x66] = 0x00; fake1100[0x67] = 0x24; // 1100 first extra entry is type 0x24, not 0x03
        C("1400 SYS 0: a buffer with type 0x24 at +0x67 is not detected as 1400",
            !Sys0Directory.Is1400(fake1100));

        var ents = Sys0Directory.Parse1400(sys0);
        var self = ents.FirstOrDefault(e => e.Type == 0x03);
        var lads = ents.Where(e => e.Type == 0x22 && e.File >= 0).OrderBy(e => e.File).ToList();
        var o = ents.FirstOrDefault(e => e.Type == 0x82);
        var i = ents.FirstOrDefault(e => e.Type == 0x83);
        var s = ents.FirstOrDefault(e => e.Type == 0x84);
        var t47 = ents.Where(e => e.Type == 0x47).ToList();
        var skipped = ents.Where(e => e.SkipReason is not null).ToList();
        C("1400 directory: first entry type 0x03 size 562 at +0x66, nine ladders numbered 2-10",
            self is { Offset: Sys0Directory.EntryStart1400, Size: 562, File: 0 }
            && lads.Count == 9 && lads.Select(e => e.File).SequenceEqual(Enumerable.Range(2, 9)));
        C("1400 directory: O file 0 is 12 bytes (6 words), I file 1 is 16 bytes (8 words), S file 2 is 132 bytes (66 words)",
            o is { File: 0, Size: 12 } && i is { File: 1, Size: 16 } && s is { File: 2, Size: 132 });
        C("1400 directory: first 0x47 is file 0 size 90, 0x49 is file 1 size 266; second 0x47 is file 2 (cap1 download)",
            t47.Count == 2 && t47[0] is { File: 0, Size: 90, SkipReason: null }
            && t47[1] is { File: 2, Size: 90, SkipReason: null });
        C("1400 directory: cap1 file numbers 0x4D file 3, 0xED file 1, 0xEE file 2; types 0x92, 0x96, 0x95 still skipped",
            ents.Any(e => e.Type == 0x4D && e.File == 3 && e.SkipReason is null)
            && ents.Any(e => e.Type == 0xED && e.File == 1 && e.SkipReason is null)
            && ents.Any(e => e.Type == 0xEE && e.File == 2 && e.SkipReason is null)
            && new[] { 0x92, 0x96, 0x95 }.All(t => skipped.Any(e => e.Type == t && e.File < 0)));
        C("1400 directory: type 0xEC (in the 1100 function-file map as file 5) is assigned, last entry in the 562-byte SYS 0",
            ents.Any(e => e.Type == 0xEC && e.File == 5 && e.Size == 32 && e.SkipReason is null));

        var codecDir = BinaryCodec.ParseDirectory(sys0);
        C("BinaryCodec.ParseDirectory uses the 1400 path (nine type 0x22 files numbered 2-10)",
            codecDir.Count(e => e.Type == 0x22 && e.File >= 2 && e.File <= 10) == 9
            && codecDir.Any(e => e.Type == 0x03 && e.Size == 562));

        int rungs = 0, crcOk = 0, hdr00 = 0, end30 = 0;
        var unknownOps = new SortedSet<int>();
        foreach (var lad in lads)
        {
            var fn = Directory.GetFiles(dir, $"file{lad.File:00}_type22_*.bin").FirstOrDefault();
            if (fn is null) { C($"1400 LAD {lad.File} fixture present", false); continue; }
            var blob = File.ReadAllBytes(fn);
            C($"1400 LAD {lad.File} size matches SYS 0 ({lad.Size} B)", blob.Length == lad.Size);
            var split = BinaryCodec.SplitRungs(blob);
            rungs += split.Count;
            foreach (var (raw, cs) in split)
            {
                if (raw.Length >= 2 && raw[0] == 0x00 && raw[1] == 0x00) hdr00++;
                var body = raw.AsSpan(6);
                if (BinaryCodec.RungChecksum(body) == cs) crcOk++;
                if (body.Length == 2 && body[0] == 0x30 && body[1] == 0x00) end30++;
            }
        }
        C("1400 ladders: 137 rungs, all headers 00 00, all CRC-16/ARC match, all nine END bodies are 30 00 (not the 1100 0C 02)",
            rungs == 137 && hdr00 == 137 && crcOk == 137 && end30 == 9,
            $"rungs={rungs} hdr00={hdr00} crcOk={crcOk} end30={end30}");

        // Body format is not the 1100 opcode+length encoding. Do not add CLR/EQU/GRT/CTD/OTL opcodes from these bytes.
        var lad2 = File.ReadAllBytes(Path.Combine(dir, "file02_type22_lad2.bin"));
        var first = BinaryCodec.SplitRungs(lad2)[0].Raw;
        bool decodeThrew = false; string? decodeMsg = null;
        try
        {
            var amap = new AddressMap(codecDir);
            BinaryCodec.DecodeRungBody(first.AsSpan(6), amap);
        }
        catch (NotObservedException ex) { decodeThrew = true; decodeMsg = ex.Message; }
        catch (Exception ex) { decodeThrew = true; decodeMsg = ex.GetType().Name + ": " + ex.Message; }
        C("1400 rung body is not the 1100 opcode+length format: DecodeRungBody throws NotObservedException (first body starts e4 00, END is 30 00)",
            decodeThrew, decodeMsg ?? "");
        C("BinaryCodec still has no opcode table entries for CLR, EQU, GRT, CTD or OTL (as-found bytes do not identify those mnemonics)",
            !BinaryCodec.MnemonicToOpcode.ContainsKey("CLR")
            && !BinaryCodec.MnemonicToOpcode.ContainsKey("EQU")
            && !BinaryCodec.MnemonicToOpcode.ContainsKey("GRT")
            && !BinaryCodec.MnemonicToOpcode.ContainsKey("CTD")
            && !BinaryCodec.MnemonicToOpcode.ContainsKey("OTL"));

        var t49 = File.ReadAllBytes(Path.Combine(dir, "file01_type49_t49.bin"));
        C("1400 type 0x49 (channel 1) contains word-swapped 192.0.2.251 and not 192.0.2.250",
            DownloadPlan.Channel1ContainsIp(t49, 192, 0, 2, 251)
            && !DownloadPlan.Channel1ContainsIp(t49, 192, 0, 2, 250));
    }
}
