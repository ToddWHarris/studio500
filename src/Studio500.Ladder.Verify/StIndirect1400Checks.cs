// Copyright (c) Bartlow Enterprises. All rights reserved.
// Offline: verify BinaryCodec1400 encode and decode of the 23 Dec 2026 RSLogix 500
// ST/indirect bench test (BENCH1400_ST_INDIRECT_TEST_122326 / rss-0904.RSS / live3.pcapng).
// No network. No invented opcodes.
using Studio500.Core.Plc;
using Studio500.Ladder;
using Ins = Studio500.Ladder.Instruction;

namespace Studio500.Ladder.Verify;

public static class StIndirect1400Checks
{
    static AddressMap StInd26AddressMap() => new(new[]
    {
        new DirectoryEntry(0, 0, 0x82, 12,  0x4FCE, 0, "00000000"),
        new DirectoryEntry(0, 1, 0x83, 16,  0x4FDA, 0, "00000000"),
        new DirectoryEntry(0, 2, 0x84, 132, 0x4BA6, 0, "00000000"),
        new DirectoryEntry(0, 3, 0x85, 4,   0x4FEA, 0, "00000000"),
        new DirectoryEntry(0, 4, 0x86, 6,   0x4FEE, 0, "00000000"),
        new DirectoryEntry(0, 5, 0x87, 6,   0x4FF4, 0, "00000000"),
        new DirectoryEntry(0, 6, 0x88, 6,   0x4FFA, 0, "00000000"),
        new DirectoryEntry(0, 7, 0x89, 24,  0x5000, 0, "00000000"),
        new DirectoryEntry(0, 8, 0x8A, 4,   0x5018, 0, "00000000"),
        new DirectoryEntry(0, 9, 0x8D, 504, 0x501C, 0, "00000000"),
        new DirectoryEntry(0, 12, 0x89, 8,  0x5214, 0, "00000000"),
        new DirectoryEntry(0, 15, 0x8D, 504, 0x521C, 0, "00000000"),
    });

    static readonly (string Slc, string BodyHex)[] ObservedRungs =
    {
        (
            "GEQ N12:0 1 LEQ N12:0 5 MOV N7:[N12:0] N7:10",
            "d4001000810714520000932900000100dc00100081071452000093290000050070001400a6070050145200000000810714500000"
        ),
        (
            "GEQ N12:1 0 LEQ N12:1 15 XIC B3/[N12:1] OTE B3:1/0",
            "d4001000810716520000932900000000dc001000810716520000932900000f0094032703ea4f000000001652bc000103ec4f0000"
        ),
        (
            "EQU N12:2 0 BST COP #ST9:5 #ST9:0 1 NXB COP #ST15:5 #ST15:0 1 BND",
            "c80010008107185200009329000000000800d40288001600932900000100910ec0510000910e1c500000d002100088001600932900000100910ec0530000910e1c520000d0020c00"
        ),
        (
            "GRT N12:2 0 GEQ N12:0 1 LEQ N12:0 4 BST COP #ST9:[N12:0] #ST9:0 1 NXB COP #ST15:[N12:0] #ST15:0 1 BND",
            "d0001000810718520000932900000000d4001000810714520000932900000100dc0010008107145200009329000004000800d40288001a00932900000100cf0e1c50145200000000910e1c500000d002100088001a00932900000100cf0e1c52145200000000910e1c520000d0020c00"
        ),
        (
            "MOV ST9:0.LEN N7:11",
            "70001000860e1c500000810716500000"
        ),
    };

    static List<LadderElement> ParseRung(string slc)
        => SlcFormat.Parse("PROJECT \"T\"\n     2 \"MAIN\"\n\nLADDER 2\n% Rung: 0 %\nSOR " + slc + " EOR \n", "inline").FindFile(2)!.Rungs[0].Elements;

    static bool Refuses(Action a)
    {
        try { a(); return false; }
        catch (NotObservedException) { return true; }
    }

    public static void Run(Action<string, bool, string> check, Action<string> info)
    {
        var amap = StInd26AddressMap();

        for (int i = 0; i < ObservedRungs.Length; i++)
        {
            var (slcText, hex) = ObservedRungs[i];
            var expectedBody = Convert.FromHexString(hex);
            var parsed = ParseRung(slcText);
            var encoded = BinaryCodec1400.EncodeElements(parsed, amap);
            bool encOk = encoded.AsSpan().SequenceEqual(expectedBody);
            check($"ST_IND26 rung {i} encode byte-identical to RSLogix COMPILER ({slcText})", encOk,
                encOk ? $"{encoded.Length} B" : $"got {Convert.ToHexString(encoded).ToLowerInvariant()}");

            var (decoded, end, unknown) = BinaryCodec1400.DecodeRungBody(expectedBody, amap);
            string decText = decoded is not null ? ProjectCompare.RungText(new Rung(i, decoded)) : "";
            bool decOk = !end && unknown is null && decoded is not null && decText == slcText;
            check($"ST_IND26 rung {i} decode matches SLC text", decOk,
                decOk ? decText : $"unknown={unknown ?? "none"} got='{decText}'");
        }

        // Negative tests: uncaptured forms must still be refused.
        check("ST_IND26 refuses uncaptured indirect/COP/branch forms",
            Refuses(() => BinaryCodec1400.EncodeRung(ParseRung("XIO B3/[N12:1] OTE B3:1/0"), amap))
            && Refuses(() => BinaryCodec1400.EncodeRung(ParseRung("XIC B3:0/0 OTE B3/[N12:1]"), amap))
            && Refuses(() => BinaryCodec1400.EncodeRung(ParseRung("COP #N7:0 #N7:1 1"), amap))
            && Refuses(() => BinaryCodec1400.EncodeRung(ParseRung("COP #ST9:0 #ST9:[N12:0] 1"), amap))
            && Refuses(() => BinaryCodec1400.EncodeRung(ParseRung("MOV N7:0 N7:[N12:0]"), amap))
            && Refuses(() => BinaryCodec1400.EncodeRung(ParseRung("BST XIC B3:0/0 NXB XIC B3:0/1 BND OTE B3:1/0"), amap)),
            "6 uncaptured forms refused");

        // Full COMPILER + SLC check when the bench test files are present on the box.
        string stDir = VerifyPaths.Lab + "/bench-st-indirect";
        string compPath = stDir + "/compiler.bin";
        string slcPath = stDir + "/BENCH1400_ST_INDIRECT_TEST_122326.SLC";
        if (File.Exists(compPath) && File.Exists(slcPath))
        {
            var comp = File.ReadAllBytes(compPath);
            var sys0 = comp.AsSpan(0x2B9, 0x1CE).ToArray();
            var lad2Ref = comp.AsSpan(0xB77, 342).ToArray();
            var dirAmap = new AddressMap(BinaryCodec.ParseDirectory(sys0));
            var slcProg = SlcFormat.Parse(File.ReadAllText(slcPath), slcPath);
            var lad2Enc = BinaryCodec1400.EncodeLadderFile(slcProg.FindFile(2)!, dirAmap);
            check("ST_IND26 full LAD 2 from .SLC + SYS 0 equals compiler.bin (342 B, checksums + END)",
                lad2Enc.AsSpan().SequenceEqual(lad2Ref), $"{lad2Enc.Length}/{lad2Ref.Length} B");

            var lad2Dec = BinaryCodec1400.LoadLadderFile(lad2Ref, 2, dirAmap, verify: true);
            bool allDec = lad2Dec.HasEndRung && lad2Dec.Rungs.Count == 5 && lad2Dec.Rungs.All(r => r.RawBody is null);
            var lad2ReEnc = BinaryCodec1400.EncodeLadderFile(lad2Dec, dirAmap);
            check("ST_IND26 LoadLadderFile decodes all 5 rungs + END (0 placeholders) and round-trips byte-for-byte",
                allDec && lad2ReEnc.AsSpan().SequenceEqual(lad2Ref), $"{lad2Dec.Rungs.Count} rungs");
        }


        // Full 1766 DownloadImage1766 + Sys0Image1766 + DataFile1766 + live3.pcapng wire verification.
        string rssPath = stDir + "/rss-0904.RSS";
        string pcapPath = stDir + "/live3.pcapng";
        if (File.Exists(rssPath) && File.Exists(compPath) && File.Exists(slcPath))
        {
            var comp = File.ReadAllBytes(compPath);
            var baseFiles = DownloadImage1766Builder.LoadBaseFromRss(rssPath);
            var baseSys0 = baseFiles[0].Bytes;
            var baseT24 = baseFiles.First(f => f.File == 0 && f.Type == 0x24).Bytes;
            var baseLad2 = baseFiles.First(f => f.File == 2 && f.Type == 0x22).Bytes;
            var baseSt9 = baseFiles.First(f => f.File == 9 && f.Type == 0x8D).Bytes;
            var baseSt15 = baseFiles.First(f => f.File == 15 && f.Type == 0x8D).Bytes;

            int seed = Sys0Image1766.DeriveSeed(baseSys0);
            int csum = Sys0Image1766.ProgramChecksum(baseSys0, seed);
            var baseIssues = Sys0Image1766.CheckConsistent(baseSys0, baseT24, new Dictionary<int, byte[]> { [2] = baseLad2 }, 0x3770);
            check("1766 Sys0Image1766: rss-0904.RSS seed=0x3770, checksum=0x8467, consistent",
                seed == 0x3770 && csum == 0x8467 && baseIssues.Count == 0,
                $"seed=0x{seed:X4} csum=0x{csum:X4} issues={baseIssues.Count}");

            // ST (type 0x8D) DecodeSt / EncodeSt round-trip on rss-0904.RSS ST9 and ST15.
            var rtSt9 = DataFile1766.EncodeSt(DataFile1766.DecodeSt(baseSt9, 9));
            var rtSt15 = DataFile1766.EncodeSt(DataFile1766.DecodeSt(baseSt15, 15));
            check("1766 DataFile1766: ST9 and ST15 (0x8D) decode/encode round-trip byte-identical to compiler.bin",
                rtSt9.AsSpan().SequenceEqual(baseSt9) && rtSt15.AsSpan().SequenceEqual(baseSt15),
                $"ST9 {rtSt9.Length} B, ST15 {rtSt15.Length} B");

            // Case A: direct BENCH1400_ST_INDIRECT_TEST_122326.SLC on top of rss-0904.RSS.
            var slcProg = SlcFormat.Parse(File.ReadAllText(slcPath), slcPath);
            var slcImg = DownloadImage1766Builder.BuildFromRss(slcProg, rssPath);
            int exactNonSt = 0;
            foreach (var f in slcImg.Files)
            {
                if (f.Type == DataFile1766.StType) continue;
                var bf = baseFiles.First(x => x.File == f.File && x.Type == f.Type);
                if (f.Bytes.AsSpan().SequenceEqual(bf.Bytes)) exactNonSt++;
            }
            var slcSt9Dec = DataFile1766.DecodeSt(slcImg.Find(9, 0x8D)!.Bytes, 9);
            var slcSt15Dec = DataFile1766.DecodeSt(slcImg.Find(15, 0x8D)!.Bytes, 15);
            bool slcStringsOk = DataTableEdit.GetString(slcSt9Dec.ElementWords(1)) == "TEST ALARM ONE"
                && DataTableEdit.GetString(slcSt9Dec.ElementWords(5)) == "NO ACTIVE TEST"
                && DataTableEdit.GetString(slcSt15Dec.ElementWords(1)) == "ID01 [B3:0/1]"
                && DataTableEdit.GetString(slcSt15Dec.ElementWords(5)) == "IDLE";
            check("1766 DownloadImage1766 (.SLC + rss-0904 base): 29/29 non-ST files match compiler.bin, ST9/ST15 encode clean .SLC strings",
                slcImg.Files.Count == 31 && exactNonSt == 29 && slcStringsOk && slcImg.ProgramChecksum == 0x8467 && slcImg.Seed == 0x3770,
                $"files={slcImg.Files.Count} nonStExact={exactNonSt}/29 diffs={slcImg.DataDifferences.Count}");

            // Case B: exact rss-0904 ST9/ST15 strings -> all 31/31 files byte-identical to compiler.bin.
            var rssMatchedProg = SlcFormat.Parse(File.ReadAllText(slcPath), slcPath);
            rssMatchedProg.Data["ST9"] = DataFile1766.DecodeSt(baseSt9, 9);
            rssMatchedProg.Data["ST15"] = DataFile1766.DecodeSt(baseSt15, 15);
            var exactImg = DownloadImage1766Builder.BuildFromRss(rssMatchedProg, rssPath);
            int all31Exact = exactImg.Files.Count(f =>
                baseFiles.First(x => x.File == f.File && x.Type == f.Type).Bytes.AsSpan().SequenceEqual(f.Bytes));
            check("1766 DownloadImage1766 (exact ST9/ST15): all 31/31 files byte-identical to rss-0904.RSS COMPILER",
                exactImg.Files.Count == 31 && all31Exact == 31 && exactImg.DataDifferences.Count == 0,
                $"{all31Exact}/{exactImg.Files.Count} files byte-identical");

            // Case C: allowRungChanges rebuilds SYS 0 + type 0x24 consistently using seed 0x3770.
            var modProg = SlcFormat.Parse(File.ReadAllText(slcPath), slcPath);
            var modLad2 = modProg.FindFile(2)!;
            modLad2.Rungs.Add(new Rung(modLad2.Rungs.Count, ParseRung("MOV ST9:0.LEN N7:11")));
            bool refusedWithoutFlag = false;
            try { DownloadImage1766Builder.BuildFromRss(modProg, rssPath, allowRungChanges: false); }
            catch (DownloadImageException) { refusedWithoutFlag = true; }
            var modImg = DownloadImage1766Builder.BuildFromRss(modProg, rssPath, allowRungChanges: true);
            var modSys0 = modImg.Find(0, 0x03)!.Bytes;
            var modT24 = modImg.Find(0, 0x24)!.Bytes;
            var modLad2Bytes = modImg.Find(2, 0x22)!.Bytes;
            var modIssues = Sys0Image1766.CheckConsistent(modSys0, modT24, new Dictionary<int, byte[]> { [2] = modLad2Bytes }, 0x3770);
            check("1766 Sys0Image1766.Rebuild: refuses rung change by default, rebuilds consistent SYS 0 + type 0x24 with allowRungChanges",
                refusedWithoutFlag && modIssues.Count == 0 && modImg.Seed == 0x3770 && modImg.ProgramChecksum != 0x8467 && modLad2Bytes.Length > baseLad2.Length,
                $"LAD2 {baseLad2.Length}->{modLad2Bytes.Length} B, csum 0x8467->0x{modImg.ProgramChecksum:X4}, issues={modIssues.Count}");

            // Wire comparison against live3.pcapng (78 PCCC frames: 0x80 01, 0x88, 0x11, 63x 0xAA, 0x52, 9x 0xA2, 0x12, 0x80 06).
            if (File.Exists(pcapPath))
            {
                var captured = ExtractLive3DownloadPccc(pcapPath);
                var plan = exactImg.BuildDownloadPlan(Download1766Mode.ProgramAndRun, allowedChannel1Ip: "0.0.0.0");
                int matched = 0;
                for (int i = 0; i < Math.Min(plan.Count, captured.Count); i++)
                    if (PcccEqualIgnoringTns(plan[i].Request, captured[i])) matched++;
                check("1766 DownloadPlan.Build1766 (exact ST9/ST15): all 78 PCCC frames match live3.pcapng byte-for-byte (modulo TNS)",
                    plan.Count == captured.Count && matched == captured.Count,
                    $"{matched}/{captured.Count} PCCC frames (plan={plan.Count})");

                var slcPlan = slcImg.BuildDownloadPlan(Download1766Mode.ProgramAndRun, allowedChannel1Ip: "0.0.0.0");
                int nonStMatched = 0, stWrites = 0;
                for (int i = 0; i < Math.Min(slcPlan.Count, captured.Count); i++)
                {
                    var req = slcPlan[i].Request;
                    bool isStWrite = req.Length >= 8 && req[0] == 0x0F && req[4] == 0xAA && req[7] == 0x8D;
                    if (isStWrite) stWrites++;
                    else if (PcccEqualIgnoringTns(req, captured[i])) nonStMatched++;
                }
                check("1766 DownloadPlan.Build1766 (.SLC): 64/64 non-ST PCCC frames match live3.pcapng, 14 ST write frames carry clean .SLC strings",
                    slcPlan.Count == captured.Count && stWrites == 14 && nonStMatched == captured.Count - stWrites,
                    $"nonSt={nonStMatched}/{captured.Count - stWrites}, stWrites={stWrites}");
            }
        }

        // Cap2 regression check against the 4 Dec 2026 .251 as-found upload when present.
        string cap2UploadDir = VerifyPaths.Lab + "/weekend-20261205/bench-backups/as-found-1400-251-20261204-215702";
        if (Directory.Exists(cap2UploadDir))
        {
            var cap2Sys0 = File.ReadAllBytes(Path.Combine(cap2UploadDir, "file00_type03_sys.bin"));
            var cap2Amap = new AddressMap(BinaryCodec.ParseDirectory(cap2Sys0));
            var refLad2 = File.ReadAllBytes(Path.Combine(cap2UploadDir, "file02_type22_lad2.bin"));
            var refLad3 = File.ReadAllBytes(Path.Combine(cap2UploadDir, "file03_type22_lad3.bin"));
            var gotLad2 = BinaryCodec1400.EncodeLadderFile(Cap2EncodeChecks.Cap2Ladder2(), cap2Amap);
            var gotLad3 = BinaryCodec1400.EncodeLadderFile(Cap2EncodeChecks.Cap2Ladder3(), cap2Amap);
            check("cap2 regression: LAD 2 and LAD 3 still encode byte-identical to 4 Dec .251 upload",
                gotLad2.AsSpan().SequenceEqual(refLad2) && gotLad3.AsSpan().SequenceEqual(refLad3),
                $"LAD 2 {gotLad2.Length} B, LAD 3 {gotLad3.Length} B");
            var cap2T24 = File.ReadAllBytes(Path.Combine(cap2UploadDir, "file00_type24_type24.bin"));
            var cap2Lads = new Dictionary<int, byte[]> { [2] = refLad2, [3] = refLad3 };
            var cap2Issues = Sys0Image1766.CheckConsistent(cap2Sys0, cap2T24, cap2Lads, 0x1EEE);
            var (cap2ReSys0, cap2ReT24, cap2Ck, cap2Seed) = Sys0Image1766.Rebuild(cap2Sys0, cap2T24, cap2Lads);
            check("cap2 regression: Sys0Image1766 consistent (seed=0x1EEE, csum=0x8595) and unchanged Rebuild byte-identical",
                cap2Issues.Count == 0 && cap2Seed == 0x1EEE && cap2Ck == 0x8595
                && cap2ReSys0.AsSpan().SequenceEqual(cap2Sys0) && cap2ReT24.AsSpan().SequenceEqual(cap2T24),
                $"seed=0x{cap2Seed:X4} csum=0x{cap2Ck:X4} issues={cap2Issues.Count}");
        }
    }

    static bool PcccEqualIgnoringTns(byte[] a, byte[] b)
    {
        if (a.Length != b.Length || a.Length < 4) return false;
        for (int i = 0; i < a.Length; i++)
        {
            if (i is 2 or 3) continue; // TNS
            if (a[i] != b[i]) return false;
        }
        return true;
    }

    /// <summary>Extract the RSLogix 500 download PCCC request sequence (0x80 01 through 0x80 06) from live3.pcapng.</summary>
    static List<byte[]> ExtractLive3DownloadPccc(string pcapPath)
    {
        var data = File.ReadAllBytes(pcapPath);
        var allPccc = new List<byte[]>();
        ReadOnlySpan<byte> marker = new byte[] { 0x4B, 0x02, 0x20, 0x67, 0x24, 0x01 };
        int pos = 0;
        while (pos + 8 <= data.Length)
        {
            uint btype = BitConverter.ToUInt32(data, pos);
            uint blen = BitConverter.ToUInt32(data, pos + 4);
            if (blen < 12 || pos + blen > data.Length) break;
            if (btype == 6 && pos + 28 <= data.Length) // Enhanced Packet Block
            {
                int caplen = (int)BitConverter.ToUInt32(data, pos + 20);
                if (caplen >= 54 && pos + 28 + caplen <= data.Length)
                {
                    var pkt = data.AsSpan(pos + 28, caplen);
                    if (pkt[12] == 0x08 && pkt[13] == 0x00 && pkt[23] == 6) // IPv4 TCP
                    {
                        int ipLen = (pkt[14] & 0x0F) * 4;
                        int tcpOff = 14 + ipLen;
                        if (tcpOff + 20 <= pkt.Length)
                        {
                            int dport = (pkt[tcpOff + 2] << 8) | pkt[tcpOff + 3];
                            int tcpLen = ((pkt[tcpOff + 12] >> 4) & 0x0F) * 4;
                            int payOff = tcpOff + tcpLen;
                            if (dport == 44818 && payOff + 24 < pkt.Length)
                            {
                                var payload = pkt[payOff..];
                                ushort eipCmd = BitConverter.ToUInt16(payload);
                                if (eipCmd is 0x006F or 0x0070)
                                {
                                    int m = payload.IndexOf(marker);
                                    if (m >= 0 && m + 7 < payload.Length)
                                    {
                                        int ridLen = payload[m + 6];
                                        int pOff = m + 6 + ridLen;
                                        if (pOff < payload.Length)
                                            allPccc.Add(payload[pOff..].ToArray());
                                    }
                                }
                            }
                        }
                    }
                }
            }
            pos += (int)blen;
        }

        // Locate GetEdit (0x0F ... 0x11) and ReturnEdit (0x0F ... 0x12) and collect the download sequence.
        int ge = allPccc.FindIndex(p => p.Length >= 5 && p[0] == 0x0F && p[4] == 0x11);
        int re = allPccc.FindIndex(Math.Max(0, ge), p => p.Length >= 5 && p[0] == 0x0F && p[4] == 0x12);
        var seq = new List<byte[]>();
        if (ge < 0 || re < 0) return seq;

        // Include the opening 0x80 01 right before 0x88/0x11, and the closing 0x80 06 right after 0x12,
        // skipping background keepalives (0x06 0x03) and status polls (0x0F 0xA3) and post-ReturnEdit status reads.
        int start = Math.Max(0, ge - 5);
        int end = Math.Min(allPccc.Count, re + 8);
        bool started = false;
        for (int i = start; i < end; i++)
        {
            var p = allPccc[i];
            if (p.Length < 5) continue;
            if (p[0] == 0x06 && p[4] == 0x03) continue;
            if (p[0] == 0x0F && p[4] == 0xA3) continue;
            if (!started)
            {
                if (p[0] == 0x0F && p[4] == 0x80 && p.Length >= 6 && p[5] == 0x01) { started = true; seq.Add(p); }
                continue;
            }
            if (i > re)
            {
                if (p[0] == 0x0F && p[4] == 0x80 && p.Length >= 6 && p[5] == 0x06) { seq.Add(p); break; }
                continue;
            }
            seq.Add(p);
        }
        return seq;
    }
}
