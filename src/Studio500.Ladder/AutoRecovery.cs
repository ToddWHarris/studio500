// Copyright (c) Bartlow Enterprises. All rights reserved.
// .s5l auto-backup and crash recovery for Studio 500 Logic (5 Dec 2026).
//
// What RSLogix 500 does (cited): it "automatically creates file backups while you are working with a project and when you
// save the project. If there is a system crash or the power is interrupted, this auto-generated recovery file (internal
// RSS file) is available the next time you open a project" and offers to open either the auto-saved file (keeping the
// edits made before the interruption) or the last backup made by Save (help 199559; LG500-GR002J-EN-E p. 35 to 36).
// The save interval is set in Preferences (Tools > Options > System Preferences: Enable, Save Time Interval in minutes,
// 0 not valid; help 215081). The project must have been saved or closed once for auto-recovery to work (same pages).
// RSLogix also keeps numbered _BAK000.RSS backups on each Save (help 199642); Studio 500 already writes
// backups/NAME.s5l.yyyyMMdd-HHmmss.bak on Save (LogicProject.Save), and this class does not change that.
//
// Studio 500 choices that are NOT cited from RSLogix 500 (our design, unverified):
//   - The recovery file is a complete .s5l written beside nothing the person sees: <LocalApplicationData>/Studio500/recovery/
//     <slot>/recovery.s5l plus recovery.json, where <slot> is a hash of the project's full path. It is local only and never
//     a OneDrive path (the write is refused when the recovery folder or the project path has a OneDrive folder).
//   - Default interval 5 minutes, on by default; settings in <recovery root>/../autosave.json {"enabled":true,"minutes":5}.
//     Environment STUDIO500_AUTOSAVE_SECONDS overrides the interval (checks only).
//   - Only a project with a .s5l path (opened or saved once) is auto-saved. An imported .SLC not yet saved, an upload
//     folder, and a read-only .RSS get no recovery file: the .RSS is never written and has no edits; the others have no
//     project path yet (next step: key them by program name and offer recovery at startup).
//   - Nothing here writes an .RSS, an .SLC, the project file itself, or anything under an original/ folder.
//   - The recovery file is deleted after a successful Save or Save As, or when the person answers Don't Save, or picks
//     "Discard autosave". It is kept when the person chooses "Open last saved" in the recovery prompt.
//   - A recovery file is offered only when it is newer than the project file and the project file is the one it was made
//     from (same size and last write time as recorded). Otherwise it is stale and ignored (and reported by Find).
using System.Text.Json;
using System.Text.Json.Nodes;
using Studio500.Core.Studio;

namespace Studio500.Ladder;

public sealed record RecoveryOffer(string ProjectPath, string SidecarPath, string MetaPath, DateTime SavedLocal, string ProgramName, string? Note);

public static class AutoRecovery
{
    public const string Cite = "RSLogix 500 help 199559, 215081; LG500-GR002J-EN-E p. 35";
    public const int DefaultMinutes = 5;
    public const string SidecarName = "recovery.s5l";
    public const string MetaName = "recovery.json";

    /// <summary>Checks only: use another root (still local, still refused under OneDrive).</summary>
    public static string? RootOverride { get; set; }

    public static string Root() => RootOverride ?? Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.DoNotVerify), "Studio500", "recovery");

    public static string SettingsPath() => Path.Combine(Path.GetDirectoryName(Root().TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar))!, "autosave.json");

    public static bool IsOneDrive(string path) =>
        Path.GetFullPath(path).Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar).Any(s => s.Contains("OneDrive", StringComparison.OrdinalIgnoreCase));

    /// <summary>Interval in seconds (and whether on). Settings file, else 5 minutes. STUDIO500_AUTOSAVE_SECONDS wins.</summary>
    public static (bool Enabled, int Seconds) Settings()
    {
        bool on = true; int sec = DefaultMinutes * 60;
        try
        {
            if (File.Exists(SettingsPath()) && JsonNode.Parse(File.ReadAllText(SettingsPath())) is JsonObject o)
            {
                if (o["enabled"] is JsonValue ev && ev.TryGetValue<bool>(out var b)) on = b;
                if (o["minutes"] is JsonValue mv && mv.TryGetValue<int>(out var m) && m > 0) sec = m * 60;   // 0 is not valid, like RSLogix (help 215081)
            }
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException) { }
        if (int.TryParse(Environment.GetEnvironmentVariable("STUDIO500_AUTOSAVE_SECONDS"), out var s) && s > 0) sec = s;
        return (on, sec);
    }

    public static string SlotFor(string projectPath) =>
        LogicProjectArchive.Sha256(System.Text.Encoding.UTF8.GetBytes(Path.GetFullPath(projectPath).ToLowerInvariant()))[..16];

    public static string SlotDir(string projectPath) => Path.Combine(Root(), SlotFor(projectPath));

    /// <summary>Null when this document can be auto-saved, else why not (shown in the status bar by the window).</summary>
    public static string? Refuse(LadderDocument doc)
    {
        if (doc.ReadOnlyReason is not null) return "read-only document (an .RSS is never written)";
        if (doc.CurrentPath is not { Length: > 0 } cp || !LogicProjectArchive.IsProjectPath(cp)) return "no .s5l project path yet (use Save As first)";
        if (doc.Project is { ReadOnlyNewerFormat: true }) return "project is read-only (newer format)";
        return RefuseTarget(cp);
    }

    /// <summary>Refusal for a project path and the recovery folder: OneDrive anywhere, or an original/ folder, or a non-.s5l path.</summary>
    public static string? RefuseTarget(string projectPath)
    {
        var full = Path.GetFullPath(projectPath);
        if (!LogicProjectArchive.IsProjectPath(full)) return "only a .s5l project is auto-saved; never an .RSS or .SLC";
        if (IsOneDrive(full)) return "the project is in OneDrive; recovery files are local only";
        if (IsOneDrive(Root())) return "the recovery folder is in OneDrive; recovery files are local only";
        if (WorkCopy.IsOriginalFolder(full)) return "the project is in an original/ folder";
        return null;
    }

    /// <summary>Write the recovery file for a document. Returns the sidecar path, or null with <paramref name="refused"/> set.
    /// The live document is not changed (the program is cloned first). Never writes anything but the two recovery files.</summary>
    public static string? Write(LadderDocument doc, string appVersion, out string? refused, DateTime? now = null)
    {
        refused = Refuse(doc);
        if (refused is not null) return null;
        var proj = Path.GetFullPath(doc.CurrentPath!);
        var dir = SlotDir(proj);
        var side = Path.Combine(dir, SidecarName);
        var meta = Path.Combine(dir, MetaName);
        // Hard guards, independent of the checks above: the target is always inside the recovery root, always .s5l,
        // and never the project file or any file this session read from.
        var rootFull = Path.GetFullPath(Root()) + Path.DirectorySeparatorChar;
        if (!Path.GetFullPath(side).StartsWith(rootFull, StringComparison.Ordinal) || !LogicProjectArchive.IsProjectPath(side)
            || string.Equals(Path.GetFullPath(side), proj, StringComparison.OrdinalIgnoreCase) || doc.ProtectedPaths.Contains(Path.GetFullPath(side)))
        { refused = "recovery target " + side + " is not allowed"; return null; }
        var when = now ?? DateTime.Now;
        Directory.CreateDirectory(dir);
        var tmpDir = Path.Combine(dir, "writing");
        if (Directory.Exists(tmpDir)) Directory.Delete(tmpDir, true);
        Directory.CreateDirectory(tmpDir);
        try
        {
            var clone = doc.Program.Clone();
            var name = Path.GetFileNameWithoutExtension(proj);
            var lp = LogicProject.FromProgram(clone, name, when);
            if (doc.Project is { } live)
                foreach (var kv in live.Manifest)
                    if (kv.Key is not ("history" or "program" or "app" or "format" or "formatVersion")) lp.Manifest[kv.Key] = kv.Value?.DeepClone();
            var tmpS5l = Path.Combine(tmpDir, SidecarName);
            lp.Save(clone, tmpS5l, appVersion, when);   // no earlier file in tmpDir, so no backups/ folder is made
            File.Move(tmpS5l, side, overwrite: true);
            var fi = new FileInfo(proj);
            var m = new JsonObject
            {
                ["projectPath"] = proj,
                ["projectLength"] = fi.Exists ? fi.Length : -1,
                ["projectLastWriteUtcTicks"] = fi.Exists ? fi.LastWriteTimeUtc.Ticks : -1,
                ["savedLocal"] = when.ToString("yyyy-MM-ddTHH:mm:ss"),
                ["appVersion"] = appVersion,
                ["programName"] = name,
            };
            var metaTmp = meta + ".tmp";
            File.WriteAllText(metaTmp, m.ToJsonString(new JsonSerializerOptions { WriteIndented = true }) + "\n");
            File.Move(metaTmp, meta, overwrite: true);
            return side;
        }
        finally { try { Directory.Delete(tmpDir, true); } catch (IOException) { } }
    }

    /// <summary>The recovery offer for a project about to be opened, or null (none, stale, or unreadable).</summary>
    public static RecoveryOffer? Find(string projectPath, out string? staleReason)
    {
        staleReason = null;
        try
        {
            var proj = Path.GetFullPath(projectPath);
            var dir = SlotDir(proj);
            var side = Path.Combine(dir, SidecarName); var meta = Path.Combine(dir, MetaName);
            if (!File.Exists(side) || !File.Exists(meta)) return null;
            var o = JsonNode.Parse(File.ReadAllText(meta)) as JsonObject;
            if (o is null || !string.Equals((string?)o["projectPath"], proj, StringComparison.Ordinal)) { staleReason = "recovery record is for another path"; return null; }
            var fi = new FileInfo(proj);
            if (!fi.Exists) { staleReason = "project file is gone"; return null; }
            long len = (long?)o["projectLength"] ?? -1, ticks = (long?)o["projectLastWriteUtcTicks"] ?? -1;
            if (len != fi.Length || ticks != fi.LastWriteTimeUtc.Ticks)
            { staleReason = "the project file changed after the recovery file was made (saved or replaced since)"; return null; }
            var saved = DateTime.Parse((string?)o["savedLocal"] ?? "", System.Globalization.CultureInfo.InvariantCulture);
            if (File.GetLastWriteTime(side) < fi.LastWriteTime.AddSeconds(-2)) { staleReason = "the recovery file is older than the project file"; return null; }
            return new RecoveryOffer(proj, side, meta, saved, (string?)o["programName"] ?? Path.GetFileNameWithoutExtension(proj), null);
        }
        catch (Exception ex) when (ex is IOException or JsonException or FormatException or UnauthorizedAccessException or InvalidCastException)
        {
            staleReason = "recovery record unreadable: " + ex.Message; return null;
        }
    }

    /// <summary>Delete the recovery files of a project (after a Save, Don't Save, or Discard). Only ever deletes inside the recovery root.</summary>
    public static bool Discard(string projectPath)
    {
        try
        {
            var dir = SlotDir(projectPath);
            var rootFull = Path.GetFullPath(Root()) + Path.DirectorySeparatorChar;
            if (!Path.GetFullPath(dir).StartsWith(rootFull, StringComparison.Ordinal) || !Directory.Exists(dir)) return false;
            Directory.Delete(dir, true);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }
}
