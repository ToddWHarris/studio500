// Copyright (c) Bartlow Enterprises Ltd. All rights reserved.
// One-time conversion of legacy native files to S5BIN v1 (spec studio500-container-and-layout-spec.md
// sections 7.3 and 12): a Logic 1.7.x zip .s5l becomes an S5BIN .s5l (kind 1, the same entries byte for byte); a
// .sim.json or a plaintext .s5s becomes an S5BIN .s5s (kind 2, sim.json = the source bytes, optional io-config.json).
// Used by `Studio500.Client s5bin convert` for the coordinated migration pass and by Verify. Never writes into original/,
// never overwrites an existing output unless in place (then the source is first copied to backups/), never deletes.
// Never reads or writes .RSS.
using System.Text;
using System.Text.Json;
using Studio500.IO;

namespace Studio500.Core.Studio;

public sealed record S5ConvertResult(string Input, string Output, S5Kind Kind, string? Backup,
    IReadOnlyList<(string Name, int Bytes, string Sha256)> Entries, string KeySha256, string KeyEntry);

public static class S5Convert
{
    /// <summary>Default output: STEM.s5s beside a .sim.json; a .s5l or .s5s needs an explicit output or in place.</summary>
    public static string? DefaultOutput(string input)
    {
        var full = Path.GetFullPath(input);
        if (full.EndsWith(SimStationFiles.Extension, StringComparison.OrdinalIgnoreCase))
            return Path.Combine(Path.GetDirectoryName(full)!, SimStationFiles.Stem(full) + SimStationFiles.NativeExtension);
        return null;
    }

    public static S5ConvertResult Convert(string input, string? output, bool inPlace = false, string? ioConfig = null, DateTime? now = null)
    {
        var src = Path.GetFullPath(input);
        if (!File.Exists(src)) throw new FileNotFoundException("Input not found: " + src, src);
        var sniff = S5Bin.Sniff(src);
        if (sniff == S5Sniff.RefusedRss) throw new InvalidOperationException(".RSS is never imported or converted.");
        if (sniff == S5Sniff.S5BinV1) throw new InvalidOperationException(src + " is already S5BIN v1; nothing to convert.");
        S5Kind kind;
        List<(string Name, byte[] Content)> entries;
        string keyEntry;
        if (sniff == S5Sniff.LegacyZipS5l)
        {
            kind = S5Kind.Logic;
            var d = LogicProjectArchive.ReadLegacyZip(src);
            var m = LogicProjectArchive.ManifestOf(d, src);
            keyEntry = LogicProjectArchive.WorkingSlcEntry(m);
            entries = d.Select(kv => (kv.Key, kv.Value)).ToList();
        }
        else if (SimStationFiles.IsSimPath(src) && sniff == S5Sniff.LegacyJson)
        {
            kind = S5Kind.Sim;
            var bytes = File.ReadAllBytes(src);
            CheckSimJson(bytes, src);
            keyEntry = "sim.json";
            entries = new() { ("sim.json", bytes) };
            if (ioConfig is not null)
            {
                var io = File.ReadAllBytes(Path.GetFullPath(ioConfig));
                using (JsonDocument.Parse(io)) { }
                entries.Add(("io-config.json", io));
            }
        }
        else throw new InvalidOperationException(src + ": not a legacy Logic zip .s5l, .sim.json or plaintext .s5s (" + sniff + ").");

        string dest;
        if (inPlace)
        {
            if (kind == S5Kind.Sim && !SimStationFiles.IsNativeSim(src)) throw new InvalidOperationException("In place applies to a .s5l or a plaintext .s5s; give --out for a .sim.json.");
            dest = src;
        }
        else dest = output ?? DefaultOutput(src) ?? throw new InvalidOperationException("Give --out <file" + S5Bin.ExtensionOf(kind) + "> (or --in-place) for " + Path.GetFileName(src) + ".");
        dest = S5Bin.LowercaseExtension(Path.GetFullPath(dest));
        if (S5Bin.KindForPath(dest) != kind) throw new InvalidOperationException("The output must end in " + S5Bin.ExtensionOf(kind) + ".");
        if (S5Bin.RefuseWrite(dest) is string why) throw new InvalidOperationException(why);
        if (!inPlace && File.Exists(dest)) throw new InvalidOperationException(dest + " already exists; the converter never overwrites (pick another --out).");
        string? backup = inPlace ? ProjectLayout.BackupBeforeOverwrite(src, now) : null;

        S5Bin.Write(dest, kind, entries);
        // Verify: authenticate the new file and compare every entry byte for byte with the source.
        var back = S5Bin.Read(dest, kind);
        var want = entries.OrderBy(e => e.Name, StringComparer.Ordinal).ToList();
        if (back.Files.Count != want.Count || back.Files.Zip(want).Any(p => p.First.Name != p.Second.Name || !p.First.Content.AsSpan().SequenceEqual(p.Second.Content)))
            throw new InvalidDataException("Verification failed: " + dest + " does not read back the same entries.");
        var list = back.Files.Select(f => (f.Name, f.Content.Length, LogicProjectArchive.Sha256(f.Content))).ToList();
        var key = back.Get(keyEntry)!;
        return new S5ConvertResult(src, dest, kind, backup, list, LogicProjectArchive.Sha256(key), keyEntry);
    }

    static void CheckSimJson(byte[] bytes, string what)
    {
        var text = Encoding.UTF8.GetString(bytes);
        if (text.Length > 0 && text[0] == '\uFEFF') text = text[1..];
        using var doc = JsonDocument.Parse(text, new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
        var r = doc.RootElement;
        bool ok = r.ValueKind == JsonValueKind.Object
            && ((r.TryGetProperty("schema", out var s) && s.ValueKind == JsonValueKind.String && s.GetString() == "studio500.sim")
                || (r.TryGetProperty("format", out var f) && f.ValueKind == JsonValueKind.String && f.GetString() == "studio500.sim"));
        if (!ok) throw new InvalidDataException(what + " is not a studio500.sim document.");
    }

    /// <summary>Text for `s5bin info`.</summary>
    public static string Info(string path)
    {
        var p = S5Bin.Read(path);
        var sb = new StringBuilder();
        sb.AppendLine("file: " + Path.GetFullPath(path));
        sb.AppendLine("format: S5BIN v1 (Brotli + AES-256-GCM, authenticated)");
        sb.AppendLine("kind: " + (ushort)p.Kind + " " + S5Bin.KindName(p.Kind));
        sb.AppendLine("created (UTC): " + p.CreatedUtc.ToString("yyyy-MM-ddTHH:mm:ssZ"));
        sb.AppendLine("modified (UTC): " + p.ModifiedUtc.ToString("yyyy-MM-ddTHH:mm:ssZ"));
        sb.AppendLine("entries: " + p.Files.Count);
        foreach (var (n, c) in p.Files) sb.AppendLine("  " + LogicProjectArchive.Sha256(c) + "  " + c.Length.ToString().PadLeft(9) + "  " + n);
        return sb.ToString();
    }
}
