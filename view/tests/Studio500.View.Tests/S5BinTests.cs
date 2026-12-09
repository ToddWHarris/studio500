using System.Security.Cryptography;
using System.Text;
using Studio500.View.Comms;

/// <summary>s5bin: 0.3.12 S5BIN v1 container (spec the Studio 500 container and layout spec).
/// The section 10 golden vector (152 bytes, sha256 850c3e02...50a257) is the the suite/View compatibility gate.
/// Temp files only. Usage: Studio500.View.Tests s5bin</summary>
static class S5BinTests
{
    public const string GoldenHex =
        "5335303042494e000100020003000000a073086b00000000a073086b00000000" +
        "0102030405060708090a0b0c566e7c871abb27ebd7ba85c64e70099c58000000" +
        "604015e6d973ed99ce3c67d6fe982490a3fc481b7f358a12d2bd807520b8bb11" +
        "b8c7ac588a655e6ccbf5d91bbd54c32ee5b61b0b604ce9afa4d4a701c7f91481" +
        "d15cc7ab32e872faa4d4fe4bac58cd1b99355d15abeba52b";
    public const string GoldenSha = "850c3e02342b670d2738ad2680fbe2da3967acac3ab198a5275152015650a257";
    const string PayHex =
        "5335303050415900010001000000080073696d2e6a736f6e450000007b22666f" +
        "726d6174223a2273747564696f3530302e73696d222c22666f726d6174566572" +
        "73696f6e223a312c226e616d65223a22733562696e2d766563746f722d31227d0a";
    const string PaySha = "077f5542a5bf8f87f7c4fd1af8dfe4ebeb52e6d141084e1fd4d7ddfe067b3e64";
    const string SimJson = "{\"format\":\"studio500.sim\",\"formatVersion\":1,\"name\":\"s5bin-vector-1\"}\n";

    static string Hex(byte[] b) => Convert.ToHexString(b).ToLowerInvariant();
    static Exception? Try(Action a) { try { a(); return null; } catch (Exception e) { return e; } }

    public static void Run(Action<bool, string> Check)
    {
        var dir = Path.Combine(Path.GetTempPath(), "studio500-view-s5bin-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(dir);
        try
        {
            Check(Hex(S5Bin.V1Key) == "1411f579b47be606e4136db5b1e0b6835a84a19a160ddd3589fa7afa644e4b0a", "V1 key = SHA256(UTF8(key material)) = 1411f579...4e4b0a");
            Check(S5Bin.Magic.SequenceEqual(new byte[] { 0x53, 0x35, 0x30, 0x30, 0x42, 0x49, 0x4E, 0x00 }) && S5Bin.HeaderSize == 64, "magic S500BIN\\0, header 64 bytes");

            // ---- Golden vector (section 10)
            var golden = Convert.FromHexString(GoldenHex);
            Check(golden.Length == 152 && Hex(SHA256.HashData(golden)) == GoldenSha, $"golden vector is 152 bytes, sha256 {GoldenSha}");
            var gpath = Path.Combine(dir, "vector.s5s");
            File.WriteAllBytes(gpath, golden);
            var g = S5Bin.Read(gpath);
            Check(g.Kind == S5Kind.Sim && g.CreatedUtc.ToUnixTimeSeconds() == 1795716000 && g.ModifiedUtc.ToUnixTimeSeconds() == 1795716000, "golden: kind 2 (Sim), Created = Modified = 1795716000 (2026-11-26T18:00:00Z)");
            Check(g.Files.Count == 1 && g.Files[0].Name == "sim.json" && Encoding.UTF8.GetString(g.Files[0].Content) == SimJson && g.Files[0].Content.Length == 69, "golden: one entry sim.json, 69 bytes, exact JSON + newline");
            var pay = S5Bin.PayBytes(g);
            Check(Hex(pay) == PayHex && pay.Length == 97 && Hex(SHA256.HashData(pay)) == PaySha, "golden: S5PAY plaintext 97 bytes, sha256 077f5542...7b3e64");
            Check(Hex(golden.AsSpan(44, 16).ToArray()) == "566e7c871abb27ebd7ba85c64e70099c" && BitConverter.ToUInt32(golden, 60) == 88, "golden: auth tag 566e7c87...70099c, PayloadLength 88");
            // reproduce the vector byte for byte with the fixed nonce and timestamps
            var rpath = Path.Combine(dir, "repro.s5s");
            var t = DateTimeOffset.FromUnixTimeSeconds(1795716000);
            S5Bin.Write(rpath, S5Kind.Sim, [("sim.json", Encoding.UTF8.GetBytes(SimJson))], t, t, Convert.FromHexString("0102030405060708090a0b0c"));
            var repro = File.ReadAllBytes(rpath);
            Check(repro.SequenceEqual(golden), "Write with the vector nonce and times reproduces the 152-byte golden file exactly (sha " + Hex(SHA256.HashData(repro))[..16] + ")");
            Check(!File.Exists(rpath + ".tmp"), "atomic write leaves no .tmp");
            // flip every byte, one at a time: Read must refuse each
            int refused = 0;
            for (int i = 0; i < golden.Length; i++)
            {
                var bad = (byte[])golden.Clone(); bad[i] ^= 0x01;
                var bp = Path.Combine(dir, "flip.s5s"); File.WriteAllBytes(bp, bad);
                var ex = Try(() => S5Bin.Read(bp));
                if (ex is InvalidDataException) refused++;
                else Console.WriteLine($"  offset {i}: {(ex is null ? "accepted" : ex.GetType().Name + ": " + ex.Message)}");
            }
            Check(refused == golden.Length, $"flip-one-bit at each of the 152 offsets: {refused}/152 refused (InvalidDataException)");
            var trunc = Path.Combine(dir, "trunc.s5s"); File.WriteAllBytes(trunc, golden[..151]);
            Check(Try(() => S5Bin.Read(trunc)) is InvalidDataException e1 && e1.Message == S5Bin.DamagedMessage, "truncated file refused with the damaged message");
            var app = Path.Combine(dir, "append.s5s"); File.WriteAllBytes(app, [.. golden, 0]);
            Check(Try(() => S5Bin.Read(app)) is InvalidDataException, "one appended byte refused (PayloadLength check)");
            var v2 = (byte[])golden.Clone(); v2[8] = 2; var v2p = Path.Combine(dir, "v2.s5s"); File.WriteAllBytes(v2p, v2);
            Check(Try(() => S5Bin.Read(v2p)) is InvalidDataException e2 && e2.Message.Contains("version 2, made by a newer Studio 500"), "FormatVersion 2 refused with the newer-version message");
            var wrongExt = Path.Combine(dir, "vector.s5v"); File.WriteAllBytes(wrongExt, golden);
            Check(Try(() => S5Bin.Read(wrongExt)) is InvalidDataException e3 && e3.Message.Contains("Machine Sim"), "a kind-2 file named .s5v is refused (kind must match the extension)");
            Check(S5Bin.Sniff(gpath) == S5Sniff.S5BinV1, "Sniff: S5BinV1");

            // ---- Round trip, all four kinds
            foreach (var kind in new[] { S5Kind.Logic, S5Kind.Sim, S5Kind.View, S5Kind.Runtime })
            {
                var files = new List<(string, byte[])> { ("z/last.bin", RandomNumberGenerator.GetBytes(3000)), ("a.json", "{\"x\":1}"u8.ToArray()), ("screens/10-overview.json", Encoding.UTF8.GetBytes("{\"id\":\"overview\"}")), ("empty.txt", []) };
                var p = Path.Combine(dir, "rt" + S5Bin.ExtensionFor(kind));
                S5Bin.Write(p, kind, files);
                var r = S5Bin.Read(p);
                var want = files.OrderBy(f => f.Item1, StringComparer.Ordinal).ToList();
                Check(r.Kind == kind && r.Files.Count == 4 && r.Files.Zip(want).All(z => z.First.Name == z.Second.Item1 && z.First.Content.SequenceEqual(z.Second.Item2)), $"round trip {S5Bin.KindName(kind)}: 4 entries back, sorted, byte-identical");
                var raw = File.ReadAllBytes(p);
                Check(!Encoding.Latin1.GetString(raw).Contains("overview") && !Encoding.Latin1.GetString(raw).Contains("screens/"), $"{S5Bin.ExtensionFor(kind)} on disk shows no entry names or JSON");
            }
            var a = Path.Combine(dir, "nonce.s5v");
            S5Bin.Write(a, S5Kind.View, [("m.json", "{}"u8.ToArray())]); var n1 = File.ReadAllBytes(a)[32..44];
            var c1 = S5Bin.Read(a).CreatedUtc;
            Thread.Sleep(1100);
            S5Bin.Write(a, S5Kind.View, [("m.json", "{}"u8.ToArray())]); var n2 = File.ReadAllBytes(a)[32..44];
            var r2 = S5Bin.Read(a);
            Check(!n1.SequenceEqual(n2), "a new random nonce on every write (same payload)");
            Check(r2.CreatedUtc == c1 && r2.ModifiedUtc > c1, "overwrite keeps CreatedUtc and updates ModifiedUtc");
            var upper = Path.Combine(dir, "UPPER.S5V");
            S5Bin.Write(upper, S5Kind.View, [("m.json", "{}"u8.ToArray())]);
            Check(File.Exists(Path.Combine(dir, "UPPER.s5v")) && !File.Exists(upper), "Write lowercases the extension (UPPER.S5V -> UPPER.s5v)");
            Check(Try(() => S5Bin.Write(Path.Combine(dir, "x.s5l"), S5Kind.View, [("m.json", "{}"u8.ToArray())])) is ArgumentException, "Write refuses a kind that does not match the extension");
            Check(Try(() => S5Bin.Write(Path.Combine(dir, "original", "x.s5v"), S5Kind.View, [("m.json", "{}"u8.ToArray())])) is InvalidOperationException, "Write refuses original/");
            Check(Try(() => S5Bin.Write(Path.Combine(dir, "OneDrive", "x.s5v"), S5Kind.View, [("m.json", "{}"u8.ToArray())])) is InvalidOperationException, "Write refuses OneDrive");
            foreach (var bad in new[] { "/abs", "a//b", "a/../b", "./a", "a\\b", "c:x", "a/", "" })
                Check(Try(() => S5Bin.BuildPay([(bad, [])])) is InvalidDataException, $"S5PAY name refused: \"{bad}\"");
            Check(Try(() => S5Bin.BuildPay([("a", []), ("a", [])])) is InvalidDataException, "S5PAY duplicate name refused");
            var unsorted = S5Bin.BuildPay([("b", [1]), ("a", [2])]);
            Check(S5Bin.ParsePay(unsorted)[0].Name == "a", "BuildPay sorts ordinal");
            // hand-build an out-of-order payload
            var oo = new List<byte>(); oo.AddRange("S500PAY\0"u8.ToArray()); oo.AddRange(BitConverter.GetBytes((ushort)1)); oo.AddRange(BitConverter.GetBytes(2u));
            foreach (var nm in new[] { "b", "a" }) { oo.AddRange(BitConverter.GetBytes((ushort)1)); oo.Add((byte)nm[0]); oo.AddRange(BitConverter.GetBytes(0u)); }
            Check(Try(() => S5Bin.ParsePay(oo.ToArray())) is InvalidDataException, "S5PAY reader refuses out-of-order entries");
            File.WriteAllBytes(Path.Combine(dir, "z.s5l"), [0x50, 0x4B, 3, 4, 0, 0, 0, 0]);
            File.WriteAllText(Path.Combine(dir, "a.hmi.json"), "{ }"); File.WriteAllText(Path.Combine(dir, "a.RSS"), "x"); File.WriteAllText(Path.Combine(dir, "a.SLC"), "x");
            Check(S5Bin.Sniff(Path.Combine(dir, "z.s5l")) == S5Sniff.LegacyZipS5l && S5Bin.Sniff(Path.Combine(dir, "a.hmi.json")) == S5Sniff.LegacyJson && S5Bin.Sniff(Path.Combine(dir, "a.RSS")) == S5Sniff.RefusedRss && S5Bin.Sniff(Path.Combine(dir, "a.SLC")) == S5Sniff.RsLogixSlc, "Sniff: legacy zip .s5l, legacy JSON, .RSS refused, .SLC");
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }
}
