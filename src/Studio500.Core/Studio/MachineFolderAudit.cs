// Copyright (c) Bartlow Enterprises Ltd. All rights reserved.
// Read-only check of one machine folder against the unified layout (spec
// studio500-container-and-layout-spec.md section 6) and the S5BIN v1 files in it (section 3/4).
// `Studio500.Client s5bin check-machine <Machine folder>` prints this. It never writes, moves, renames or deletes
// anything: it is the "look before you migrate" step that spec 7.3 asks for, so a person can see what a migration
// would have to do (and that original/ is unchanged) before anything is touched. Added Logic 1.14.0 (5 Dec 2026).
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using Studio500.IO;

namespace Studio500.Core.Studio;

public enum AuditLevel { Ok, Note, Problem }

public sealed record AuditFinding(AuditLevel Level, string Path, string Message);

public sealed class MachineFolderReport
{
    public string MachineDir { get; init; } = "";
    public List<AuditFinding> Findings { get; } = new();
    public int Problems => Findings.Count(f => f.Level == AuditLevel.Problem);
    public int Notes => Findings.Count(f => f.Level == AuditLevel.Note);
    public bool Conforms => Problems == 0 && Notes == 0;

    public string ToText()
    {
        var sb = new System.Text.StringBuilder();
        sb.AppendLine("Machine folder: " + MachineDir);
        foreach (var f in Findings)
            sb.AppendLine((f.Level switch { AuditLevel.Ok => "OK      ", AuditLevel.Note => "NOTE    ", _ => "PROBLEM " }) + (f.Path.Length > 0 ? f.Path + ": " : "") + f.Message);
        sb.AppendLine($"Summary: {Problems} problem(s), {Notes} note(s). " + (Conforms ? "The folder matches the section 6 layout." : "Nothing was changed (read-only check)."));
        return sb.ToString();
    }
}

public static class MachineFolderAudit
{
    static readonly Regex SumLine = new(@"^([0-9a-fA-F]{64})\s+\*?(.+?)\s*$", RegexOptions.Compiled);

    public static MachineFolderReport Check(string machineDir)
    {
        var full = System.IO.Path.GetFullPath(machineDir);
        var rep = new MachineFolderReport { MachineDir = full };
        if (!Directory.Exists(full)) { rep.Findings.Add(new(AuditLevel.Problem, "", "folder does not exist")); return rep; }
        string Rel(string p) => System.IO.Path.GetRelativePath(full, p).Replace('\\', '/');

        foreach (var s in ProjectLayout.Subfolders)
            if (!Directory.Exists(System.IO.Path.Combine(full, s)))
                rep.Findings.Add(new(AuditLevel.Note, s + "/", "missing (Launcher New Project or a migration creates the empty skeleton)"));

        foreach (var d in Directory.GetDirectories(full).OrderBy(x => x, StringComparer.Ordinal))
        {
            var n = System.IO.Path.GetFileName(d);
            if (ProjectLayout.Subfolders.Any(s => s.Equals(n, StringComparison.Ordinal))) continue;
            if (n.Equals(ProjectLayout.LegacyWork, StringComparison.OrdinalIgnoreCase))
                rep.Findings.Add(new(AuditLevel.Note, n + "/", $"retired work/ folder still present ({Directory.GetFiles(d, "*", SearchOption.AllDirectories).Length} file(s)); spec 7: back up, migrate, then remove"));
            else if (ProjectLayout.Subfolders.Any(s => s.Equals(n, StringComparison.OrdinalIgnoreCase)))
                rep.Findings.Add(new(AuditLevel.Note, n + "/", "folder name case differs from the layout (" + ProjectLayout.Subfolders.First(s => s.Equals(n, StringComparison.OrdinalIgnoreCase)) + ")"));
            else
                rep.Findings.Add(new(AuditLevel.Note, n + "/", "folder not in the section 6 layout"));
        }
        foreach (var f in Directory.GetFiles(full).OrderBy(x => x, StringComparer.Ordinal))
            rep.Findings.Add(new(AuditLevel.Note, Rel(f), "loose file at the machine root (spec 6/7.1 says where each kind belongs)"));

        CheckOriginal(full, rep, Rel);
        CheckNative(full, ProjectLayout.Logic, S5Kind.Logic, rep, Rel, allowed: n => n.EndsWith(".seq.json", StringComparison.OrdinalIgnoreCase));
        CheckNative(full, ProjectLayout.Sim, S5Kind.Sim, rep, Rel, allowed: n => n.EndsWith("-io-config.json", StringComparison.OrdinalIgnoreCase));
        CheckNative(full, ProjectLayout.View, S5Kind.View, rep, Rel, allowed: _ => false);
        CheckNative(full, ProjectLayout.Runtime, S5Kind.Runtime, rep, Rel, allowed: _ => false);
        return rep;
    }

    static void CheckOriginal(string full, MachineFolderReport rep, Func<string, string> rel)
    {
        var dir = System.IO.Path.Combine(full, ProjectLayout.Original);
        if (!Directory.Exists(dir)) return;
        var files = Directory.GetFiles(dir, "*", SearchOption.AllDirectories).OrderBy(x => x, StringComparer.Ordinal).ToList();
        rep.Findings.Add(new(AuditLevel.Ok, "original/", files.Count + " customer file(s), read only (never written)"));
        // Optional checksum list at the customer folder (<customer>/ORIGINAL-SHA256SUMS.txt, spec 7.1) or the machine folder.
        var machine = System.IO.Path.GetFileName(full);
        var sums = new[] { System.IO.Path.Combine(full, "ORIGINAL-SHA256SUMS.txt"), System.IO.Path.Combine(System.IO.Path.GetDirectoryName(full) ?? full, "ORIGINAL-SHA256SUMS.txt") }
            .FirstOrDefault(File.Exists);
        if (sums is null) { rep.Findings.Add(new(AuditLevel.Note, "original/", "no ORIGINAL-SHA256SUMS.txt found beside the machine or customer folder; originals not checksum-checked")); return; }
        var want = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var line in File.ReadAllLines(sums))
        {
            var m = SumLine.Match(line);
            if (!m.Success) continue;
            var p = m.Groups[2].Value.Replace('\\', '/');
            if (p.StartsWith("./", StringComparison.Ordinal)) p = p[2..];
            int k = p.IndexOf(machine + "/" + ProjectLayout.Original + "/", StringComparison.Ordinal);
            if (k < 0) continue;
            want[p[(k + machine.Length + ProjectLayout.Original.Length + 2)..]] = m.Groups[1].Value.ToLowerInvariant();
        }
        if (want.Count == 0) { rep.Findings.Add(new(AuditLevel.Note, rel(sums), "lists no file of this machine's original/")); return; }
        int ok = 0;
        foreach (var f in files)
        {
            var r = System.IO.Path.GetRelativePath(dir, f).Replace('\\', '/');
            if (!want.TryGetValue(r, out var h)) { rep.Findings.Add(new(AuditLevel.Note, rel(f), "not in " + System.IO.Path.GetFileName(sums))); continue; }
            using var s = File.OpenRead(f);
            var got = Convert.ToHexString(SHA256.HashData(s)).ToLowerInvariant();
            if (got == h) ok++;
            else rep.Findings.Add(new(AuditLevel.Problem, rel(f), "sha256 differs from " + System.IO.Path.GetFileName(sums) + " (customer original changed?)"));
        }
        foreach (var missing in want.Keys.Where(k => !File.Exists(System.IO.Path.Combine(dir, k))))
            rep.Findings.Add(new(AuditLevel.Problem, "original/" + missing, "listed in " + System.IO.Path.GetFileName(sums) + " but missing"));
        rep.Findings.Add(new(AuditLevel.Ok, "original/", $"{ok} of {want.Count} listed file(s) match " + System.IO.Path.GetFileName(sums)));
    }

    static void CheckNative(string full, string sub, S5Kind kind, MachineFolderReport rep, Func<string, string> rel, Func<string, bool> allowed)
    {
        var dir = System.IO.Path.Combine(full, sub);
        if (!Directory.Exists(dir)) return;
        var ext = S5Bin.ExtensionOf(kind);
        int good = 0;
        foreach (var f in Directory.GetFiles(dir).OrderBy(x => x, StringComparer.Ordinal))
        {
            var n = System.IO.Path.GetFileName(f);
            var fk = S5Bin.KindForPath(f);
            if (fk == kind)
            {
                if (!ext.Equals(System.IO.Path.GetExtension(n), StringComparison.Ordinal))
                    rep.Findings.Add(new(AuditLevel.Note, rel(f), "extension is not lowercase " + ext));
                switch (S5Bin.Sniff(f))
                {
                    case S5Sniff.S5BinV1:
                        try
                        {
                            var p = S5Bin.Read(f, kind);
                            good++;
                            rep.Findings.Add(new(AuditLevel.Ok, rel(f), $"authentic S5BIN v1, {S5Bin.KindName(kind)}, {p.Files.Count} {(p.Files.Count == 1 ? "entry" : "entries")}"));
                        }
                        catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException or CryptographicException)
                        {
                            rep.Findings.Add(new(AuditLevel.Problem, rel(f), "refused: " + ex.Message));
                        }
                        break;
                    case S5Sniff.LegacyZipS5l:
                        rep.Findings.Add(new(AuditLevel.Note, rel(f), "legacy Logic 1.7.x zip .s5l; `s5bin convert --in-place` (backup first) or Save in Logic writes S5BIN v1"));
                        break;
                    case S5Sniff.LegacyJson:
                        rep.Findings.Add(new(AuditLevel.Note, rel(f), "plaintext JSON with a native extension; `s5bin convert` writes S5BIN v1"));
                        break;
                    default:
                        rep.Findings.Add(new(AuditLevel.Problem, rel(f), S5Bin.DamagedMessage));
                        break;
                }
            }
            else if (kind == S5Kind.Sim && n.EndsWith(".sim.json", StringComparison.OrdinalIgnoreCase))
                rep.Findings.Add(new(AuditLevel.Note, rel(f), "legacy .sim.json in Sim/; `s5bin convert` writes STEM.s5s beside it"));
            else if (allowed(n))
                rep.Findings.Add(new(AuditLevel.Ok, rel(f), "allowed here by spec 6"));
            else
                rep.Findings.Add(new(AuditLevel.Note, rel(f), $"not a {ext} file; spec 6 keeps only {ext} in {sub}/"));
        }
        var bdir = System.IO.Path.Combine(dir, ProjectLayout.Backups);
        if (Directory.Exists(bdir))
        {
            int nb = Directory.GetFiles(bdir).Length;
            rep.Findings.Add(new(AuditLevel.Ok, sub + "/" + ProjectLayout.Backups + "/", nb + " backup file(s) (kept until a limit is set)"));
        }
        foreach (var d in Directory.GetDirectories(dir).Where(d => !System.IO.Path.GetFileName(d).Equals(ProjectLayout.Backups, StringComparison.Ordinal)))
            rep.Findings.Add(new(AuditLevel.Note, rel(d) + "/", "sub-folder not in the section 6 layout"));
    }
}
