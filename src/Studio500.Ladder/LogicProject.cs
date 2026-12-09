// Copyright (c) Bartlow Enterprises. All rights reserved.
// Studio 500 Logic native project (.s5l),. Design: docs/native-logic-project-design-20261125.md.
// The program stays in RSLogix 500 .SLC text inside the project, written by the proven section-preserving writer
// (SlcFormat.Write / SlcSections.Merge), so an imported .SLC exports byte-identical when nothing was edited.
// Companion text files (.EAS, _RUNGS.txt, .controller.json, .fileprops.json) follow the same idea: at load the
// writer's own output is remembered; on save or export, a companion whose writer output has not changed is written
// with its stored bytes verbatim, and a changed one is written by the writer. Never .RSS.
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Studio500.Core.Studio;

namespace Studio500.Ladder;

public sealed record ExportedFile(string Path, string Sha256, string? SourceSha256);

public sealed class LogicProject
{
    public const string ProgramKey = "program";

    /// <summary>Companion files beside NAME.SLC, in export order.</summary>
    internal enum Companion { Eas, Eic, Erp, Esg, Nam, Rungs, Controller, FileProps }
    static readonly Companion[] AllCompanions = [Companion.Eas, Companion.Eic, Companion.Erp, Companion.Esg, Companion.Nam, Companion.Rungs, Companion.Controller, Companion.FileProps];

    static DocDbKind? DbKind(Companion c) => c switch
    {
        Companion.Eic => DocDbKind.Eic,
        Companion.Erp => DocDbKind.Erp,
        Companion.Esg => DocDbKind.Esg,
        Companion.Nam => DocDbKind.Nam,
        _ => null,
    };

    static string Suffix(Companion c) => c switch
    {
        Companion.Eas => ".EAS",
        Companion.Eic => ".EIC",
        Companion.Erp => ".ERP",
        Companion.Esg => ".ESG",
        Companion.Nam => ".NAM",
        Companion.Rungs => "_RUNGS.txt",
        Companion.Controller => ".controller.json",
        _ => ".fileprops.json",
    };

    static string ManifestKey(Companion c) => c switch
    {
        Companion.Eas => "eas",
        Companion.Eic => "eic",
        Companion.Erp => "erp",
        Companion.Esg => "esg",
        Companion.Nam => "nam",
        Companion.Rungs => "rungs",
        Companion.Controller => "controller",
        _ => "fileprops",
    };

    static Encoding Enc(Companion c) => c is Companion.Controller or Companion.FileProps ? new UTF8Encoding(false) : Encoding.Latin1;

    /// <summary>project.json; unknown members are kept on save.</summary>
    public JsonObject Manifest { get; }
    /// <summary>Base name of the program files (NAME of NAME.SLC).</summary>
    public string BaseName { get; private set; }
    /// <summary>True when the file was written by a newer format version: it opens, but Save is refused.</summary>
    public bool ReadOnlyNewerFormat { get; private set; }
    /// <summary>Opened from a Logic 1.7.x zip .s5l (spec 7.3): the next Save writes S5BIN v1 after a backup of the zip.</summary>
    public bool OpenedLegacyZip { get; private set; }
    /// <summary>Verbatim imported files (entry name under source/, bytes).</summary>
    public List<(string Name, byte[] Bytes)> Sources { get; } = new();

    readonly Dictionary<Companion, byte[]> _stored = new();
    readonly Dictionary<Companion, string?> _loadGen = new();
    string? _rungsTitle;
    // An .ERP or .NAM that is not in the form learned from the real exports is kept byte for byte and exported only
    // while the program still has the rung layout and rung documentation (.ERP) or program file names (.NAM) it had at
    // import: a stale file would put old text on the wrong rungs when RSLogix 500 imports it with "Overwrite existing
    // records" (help 209988). A parsed .ERP / .NAM is rewritten from the program instead (DocDatabase).
    string? _erpLayout, _namLayout;
    readonly List<string> _exportNotes = new();
    /// <summary>Notes from the last ExportFiles / Export (for example a sidecar left out because it no longer matches).</summary>
    public IReadOnlyList<string> LastExportNotes => _exportNotes;

    /// <summary>Hash of each program file's rung count and every rung's title and description by position.</summary>
    internal static string RungLayout(LadderProgram p)
    {
        static string N(string? s) => string.Join(" ", (s ?? "").Split((char[])['\r', '\n', ' ', '\t'], StringSplitOptions.RemoveEmptyEntries));
        var sb = new StringBuilder();
        foreach (var f in p.Files.OrderBy(f => f.Number))
        {
            sb.Append('F').Append(f.Number).Append(':').Append(f.Rungs.Count).Append('\n');
            for (int i = 0; i < f.Rungs.Count; i++)
            {
                var r = f.Rungs[i];
                if (string.IsNullOrWhiteSpace(r.Title) && string.IsNullOrWhiteSpace(r.Comment)) continue;
                sb.Append(i).Append('|').Append(N(r.Title)).Append('|').Append(N(r.Comment)).Append('\n');
            }
        }
        return LogicProjectArchive.Sha256(Encoding.UTF8.GetBytes(sb.ToString()));
    }

    /// <summary>Hash of the program file numbers and names.</summary>
    internal static string FileNameLayout(LadderProgram p) =>
        LogicProjectArchive.Sha256(Encoding.UTF8.GetBytes(string.Join("\n", p.Files.OrderBy(f => f.Number).Select(f => f.Number + "=" + f.Name))));

    static bool IsParsed(Companion c, LadderProgram p) =>
        DbKind(c) is { } k && p.Docs.Database.TryGetValue(k, out var f) && f.Parsed;

    /// <summary>Parse the stored documentation database sidecars into the program's documentation.</summary>
    void LoadDatabase(LadderProgram program)
    {
        foreach (var c in AllCompanions)
        {
            if (DbKind(c) is not { } k || !_stored.TryGetValue(c, out var b)) continue;
            var f = DocDatabase.Parse(k, Encoding.Latin1.GetString(b));
            program.Docs.Database[k] = f;
            foreach (var i in f.Issues) program.Notes.Add($"{BaseName}{Suffix(c)}: {i}");
        }
        DocDatabase.AttachErp(program);
        if (program.Docs.Database.TryGetValue(DocDbKind.Erp, out var erp) && erp.Parsed)
        {
            var diff = DocDatabase.ErpVersusSlc(program);
            if (diff.Count > 0) program.Notes.Add($"{BaseName}.ERP: {diff.Count} rung record(s) differ from the .SLC's embedded rung comments ({string.Join(", ", diff.Take(5))}). The rung's comment is what Logic shows and edits; unchanged records are written back as imported.");
            if (erp.ErpOrphans.Count > 0) program.Notes.Add($"{BaseName}.ERP: {erp.ErpOrphans.Count} rung record(s) name a rung that does not exist; kept as imported.");
        }
        foreach (var n in DocFieldLimits.ImportNotes(program)) program.Notes.Add(n);
    }

    LogicProject(JsonObject manifest, string baseName) { Manifest = manifest; BaseName = baseName; }

    static string DefaultRungsTitle(LadderProgram p) =>
        $"{p.Name} rung list written by the Studio 500 Logic editor (offline). Type each line after \"Type:\" into an empty rung.";

    string? Generate(Companion c, LadderProgram p) => c switch
    {
        Companion.Eic => DocDatabase.Generate(p, DocDbKind.Eic),
        Companion.Esg => DocDatabase.Generate(p, DocDbKind.Esg),
        Companion.Erp => DocDatabase.Generate(p, DocDbKind.Erp),
        Companion.Nam => DocDatabase.Generate(p, DocDbKind.Nam),
        Companion.Eas => p.Docs.Symbols.Count > 0 || p.Docs.Descriptions.Count > 0 || p.Docs.DataFileComments.Count > 0 ? DocsLoader.WriteEas(p) : null,
        Companion.Rungs => DocsLoader.WriteRungsTxt(p, _rungsTitle ?? DefaultRungsTitle(p)),
        Companion.Controller => p.ControllerCatalog is { } cat ? ControllerSidecar.Text(cat) : null,
        _ => p.DataFileAttributes.Count > 0 || p.ProgramFileAttributes.Count > 0 || p.RevisionNote is not null || p.RevisionVersion is not null ? DataFileSidecar.Text(p) : null,
    };

    /// <summary>Remember the writer's output for every companion (call right after load and after each save).</summary>
    void Baseline(LadderProgram p)
    {
        foreach (var c in AllCompanions) _loadGen[c] = Generate(c, p);
    }

    /// <summary>Bytes to write for a companion now, or null when it is not written.</summary>
    byte[]? CompanionBytes(Companion c, LadderProgram p)
    {
        _stored.TryGetValue(c, out var stored);
        if (c is Companion.Erp or Companion.Nam && !IsParsed(c, p))
        {
            if (stored is null) return null;
            var (now2, at2, what) = c == Companion.Erp ? (RungLayout(p), _erpLayout, "rungs were inserted, deleted or moved, or a rung title or description changed")
                                                      : (FileNameLayout(p), _namLayout, "a program file name or number changed");
            if (at2 is null || now2 == at2) return stored;
            _exportNotes.Add($"{BaseName}{Suffix(c)} left out: {what} since it was imported, and its layout is not documented well enough for Logic to rewrite it. The .SLC carries the current rung comments.");
            return null;
        }
        var now = Generate(c, p);
        _loadGen.TryGetValue(c, out var at);
        if (stored is not null && now == at) return stored;            // unchanged since load: verbatim
        if (now is null) return stored is not null && c == Companion.Eas ? Enc(c).GetBytes(DocsLoader.WriteEas(p)) : null;
        if (stored is null && c == Companion.Rungs && now == at) return null;   // no RUNGS.txt came in and nothing changed
        return Enc(c).GetBytes(now);
    }

    // ---------------- import ----------------

    /// <summary>Import an RSLogix 500 .SLC and the text files Logic reads beside it (.EAS, _RUNGS.txt by
    /// DocsLoader.FindSidecars; NAME.controller.json; NAME.fileprops.json). The source files are only read.</summary>
    public static (LogicProject Project, LadderProgram Program) Import(string slcPath, string appVersion, DateTime? now = null)
    {
        var full = Path.GetFullPath(slcPath);
        if (full.EndsWith(".rss", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException(".RSS is not imported (binary RSLogix project). Import the .SLC export instead.");
        if (!full.EndsWith(".slc", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Import takes an RSLogix 500 .SLC file.");
        var (eas, rungs) = DocsLoader.FindSidecars(full);
        var program = LadderApi.LoadSlc(full, eas, rungs);
        var baseName = Path.GetFileNameWithoutExtension(full);
        var when = now ?? DateTime.Now;
        var manifest = new JsonObject
        {
            ["format"] = LogicProjectArchive.FormatName,
            ["formatVersion"] = LogicProjectArchive.CurrentFormatVersion,
            ["name"] = baseName,
        };
        var lp = new LogicProject(manifest, baseName);
        var sources = new JsonArray();
        void AddSource(string? path, Companion? c)
        {
            if (path is null || !File.Exists(path)) return;
            var b = File.ReadAllBytes(path);
            var name = Path.GetFileName(path);
            if (lp.Sources.Any(s => s.Name.Equals(name, StringComparison.OrdinalIgnoreCase))) return;
            lp.Sources.Add((name, b));
            sources.Add(new JsonObject { ["entry"] = LogicProjectArchive.SourceFolder + name, ["path"] = path, ["sha256"] = LogicProjectArchive.Sha256(b) });
            if (c is { } cc) lp._stored[cc] = b;
        }
        AddSource(full, null);
        AddSource(eas, Companion.Eas);
        var db = DocsLoader.FindDatabaseFiles(full);
        foreach (var c in AllCompanions)
            if (DbKind(c) is { } k && db.TryGetValue(k, out var dbPath)) AddSource(dbPath, c);
        lp.LoadDatabase(program);
        lp._erpLayout = RungLayout(program);
        lp._namLayout = FileNameLayout(program);
        AddSource(rungs, Companion.Rungs);
        AddSource(ControllerSidecar.PathFor(full), program.ControllerCatalog is null ? null : Companion.Controller);
        AddSource(DataFileSidecar.PathFor(full), Companion.FileProps);
        if (lp._stored.TryGetValue(Companion.Rungs, out var rb))
            lp._rungsTitle = Encoding.Latin1.GetString(rb).Split('\n')[0].TrimEnd('\r');
        manifest["provenance"] = new JsonObject
        {
            ["importedFrom"] = full,
            ["importedLocal"] = when.ToString("yyyy-MM-ddTHH:mm:sszzz"),
            ["importApp"] = appVersion,
            ["sources"] = sources,
        };
        manifest["history"] = new JsonArray();
        lp.AddHistory(when, "import", full, LogicProjectArchive.Sha256(File.ReadAllBytes(full)));
        lp.Baseline(program);
        return (lp, program);
    }

    /// <summary>Wrap a program that did not come from an .SLC import (blank program, or an already open .SLC
    /// on the legacy path) so it can be saved as a project.</summary>
    public static LogicProject FromProgram(LadderProgram program, string baseName, DateTime? now = null)
    {
        var manifest = new JsonObject
        {
            ["format"] = LogicProjectArchive.FormatName,
            ["formatVersion"] = LogicProjectArchive.CurrentFormatVersion,
            ["name"] = baseName,
            ["history"] = new JsonArray(),
        };
        var lp = new LogicProject(manifest, baseName);
        lp.Baseline(program);
        lp.AddHistory(now ?? DateTime.Now, "new", program.Source, null);
        return lp;
    }

    /// <summary>Launcher New Project, Logic (Launcher 1.1.9, spec 6): create the machine skeleton under
    /// &lt;machineDir&gt; when missing and write a blank program as &lt;machineDir&gt;/Logic/&lt;name&gt;.s5l (S5BIN v1 kind 1).
    /// Refuses an existing file (never overwrites). Returns the .s5l path.</summary>
    public static string CreateInMachine(string machineDir, string name, string processorId, string? catalog, string? series1763, string appVersion, DateTime? now = null)
    {
        var dest = Path.Combine(Path.GetFullPath(machineDir), ProjectLayout.Logic, name + LogicProjectArchive.Extension);
        if (File.Exists(dest)) throw new InvalidOperationException("A Logic project already exists at " + dest);
        var program = BlankProgram.Create(processorId, name, catalog);
        if (series1763 is not null && series1763 != ControllerCatalog.DefaultSeries1763) BlankProgram.SetSeries1763(program, series1763);
        program.Source = dest;
        ProjectLayout.EnsureSkeleton(Path.GetFullPath(machineDir));
        var lp = FromProgram(program, name, now);
        lp.Save(program, dest, appVersion, now);
        return LogicProjectArchive.LowercaseExtension(dest);
    }

    // ---------------- open ----------------

    public static (LogicProject Project, LadderProgram Program) Open(string s5lPath)
    {
        var full = Path.GetFullPath(s5lPath);
        // S5BIN v1 (kind 1) or, for import, a Logic 1.7.x zip; the next Save writes S5BIN v1 either way.
        var entries = LogicProjectArchive.ReadEntries(full);
        var manifest = LogicProjectArchive.ManifestOf(entries, full);
        int ver = (int?)manifest["formatVersion"] ?? 0;
        var slcEntry = LogicProjectArchive.WorkingSlcEntry(manifest);
        var baseName = Path.GetFileNameWithoutExtension(slcEntry);
        var lp = new LogicProject(manifest, baseName)
        {
            ReadOnlyNewerFormat = ver > LogicProjectArchive.CurrentFormatVersion,
            OpenedLegacyZip = LogicProjectArchive.IsLegacyZip(full),
        };
        byte[]? Read(string? name) => name is not null && entries.TryGetValue(name, out var b) ? b : null;
        var slc = Read(slcEntry) ?? throw new InvalidDataException("missing " + slcEntry + " in " + full);
        var progNode = manifest[ProgramKey] as JsonObject;
        foreach (var c in AllCompanions)
            if (Read((string?)progNode?[ManifestKey(c)]) is { } cb) lp._stored[c] = cb;
        foreach (var kv in entries.Where(kv => kv.Key.StartsWith(LogicProjectArchive.SourceFolder, StringComparison.Ordinal) && kv.Key.Length > LogicProjectArchive.SourceFolder.Length)
                     .OrderBy(kv => kv.Key, StringComparer.Ordinal))
            lp.Sources.Add((Path.GetFileName(kv.Key), kv.Value));
        string? T(Companion c) => lp._stored.TryGetValue(c, out var b) ? Enc(c).GetString(b) : null;
        if (T(Companion.Rungs) is { } rt) lp._rungsTitle = rt.Split('\n')[0].TrimEnd('\r');
        var docs = DocsLoader.LoadText(T(Companion.Eas), T(Companion.Rungs));
        var program = SlcFormat.Parse(Encoding.Latin1.GetString(slc), full, docs);
        lp.LoadDatabase(program);
        lp._erpLayout = (string?)(manifest[ProgramKey] as JsonObject)?["erpRungLayout"];
        lp._namLayout = (string?)(manifest[ProgramKey] as JsonObject)?["namFileLayout"];
        StatusFile.EnsureOfflineDefaults(program);
        if (T(Companion.Controller) is { } ct && ControllerSidecar.TryParseText(ct) is { } cat && ControllerCatalog.CheckFits(program, cat) is null)
            program.ControllerCatalog = cat;
        if (T(Companion.FileProps) is { } fp) DataFileSidecar.LoadText(program, fp);
        if (manifest["channelConfig"] is JsonObject cc)
        {
            try { program.ChannelConfig = cc.Deserialize<ChannelConfig>(JsonOpts); }
            catch (JsonException) { program.Notes.Add("project.json channelConfig could not be read; Channel Configuration uses its defaults"); }
        }
        lp.Baseline(program);
        return (lp, program);
    }

    static readonly JsonSerializerOptions JsonOpts = new() { WriteIndented = true };

    // ---------------- save ----------------

    void AddHistory(DateTime when, string action, string? detail, string? sha)
    {
        if (Manifest["history"] is not JsonArray h) Manifest["history"] = h = new JsonArray();
        var e = new JsonObject { ["local"] = when.ToString("yyyy-MM-ddTHH:mm:sszzz"), ["action"] = action };
        if (detail is not null) e["detail"] = detail;
        if (sha is not null) e["sha256"] = sha;
        h.Add(e);
        while (h.Count > 500) h.RemoveAt(0);
    }

    /// <summary>Record a download, upload or other event in project.json (written on the next save).</summary>
    public void Record(string action, string detail, string? sha256 = null, DateTime? now = null) => AddHistory(now ?? DateTime.Now, action, detail, sha256);

    /// <summary>Backup path for an existing project file: &lt;dir&gt;/backups/NAME.s5l.yyyyMMdd-HHmmss.bak.</summary>
    public static string BackupPathFor(string s5lPath, DateTime now)
    {
        var full = Path.GetFullPath(s5lPath);
        var dir = Path.Combine(Path.GetDirectoryName(full)!, LogicProjectArchive.BackupFolderName);
        var b = Path.Combine(dir, Path.GetFileName(full) + "." + now.ToString("yyyyMMdd-HHmmss") + ".bak");
        for (int i = 2; File.Exists(b); i++) b = Path.Combine(dir, Path.GetFileName(full) + "." + now.ToString("yyyyMMdd-HHmmss") + "-" + i + ".bak");
        return b;
    }

    /// <summary>Write the project to s5lPath. An existing file is first copied to backups/ beside it. The new file is
    /// written to NAME.s5l.tmp and then renamed over the old one. Returns the backup path, or null when there was no file.</summary>
    public string? Save(LadderProgram program, string s5lPath, string appVersion, DateTime? now = null)
    {
        if (ReadOnlyNewerFormat) throw new InvalidOperationException("This project was written by a newer Studio 500 Logic (formatVersion " + Manifest["formatVersion"] + "). It is open read-only; Save is refused.");
        var full = Path.GetFullPath(s5lPath);
        if (!LogicProjectArchive.IsProjectPath(full)) throw new InvalidOperationException("Save writes a Studio 500 Logic project (.s5l) only");
        if (WorkCopy.Refuse(full) is string wc) throw new InvalidOperationException(wc);
        var when = now ?? DateTime.Now;
        var slcText = SlcFormat.Write(program);
        var slcBytes = Encoding.Latin1.GetBytes(slcText);
        // The project keeps .ERP and .NAM as imported (raw store) even when Export would leave them out.
        var comp = AllCompanions.Select(c => (c, b: c is Companion.Erp or Companion.Nam && !IsParsed(c, program) ? _stored.GetValueOrDefault(c) : CompanionBytes(c, program)))
            .Where(x => x.b is not null).ToList();

        Manifest["formatVersion"] = LogicProjectArchive.CurrentFormatVersion;
        Manifest["name"] = (string?)Manifest["name"] ?? BaseName;
        Manifest["app"] = new JsonObject { ["name"] = "Studio 500 Logic", ["version"] = appVersion, ["savedLocal"] = when.ToString("yyyy-MM-ddTHH:mm:sszzz") };
        var prog = new JsonObject
        {
            ["slc"] = LogicProjectArchive.ProgramFolder + BaseName + ".SLC",
            ["sha256"] = LogicProjectArchive.Sha256(slcBytes),
            ["processor"] = program.Processor,
        };
        foreach (var (c, _) in comp) prog[ManifestKey(c)] = LogicProjectArchive.ProgramFolder + BaseName + Suffix(c);
        if (_stored.ContainsKey(Companion.Erp) && _erpLayout is not null) prog["erpRungLayout"] = _erpLayout;
        if (_stored.ContainsKey(Companion.Nam) && _namLayout is not null) prog["namFileLayout"] = _namLayout;
        Manifest[ProgramKey] = prog;
        if (program.ControllerCatalog is { } cat) Manifest["controller"] = new JsonObject { ["catalog"] = cat }; else Manifest.Remove("controller");
        if (program.ChannelConfig is { } ch) Manifest["channelConfig"] = JsonSerializer.SerializeToNode(ch, JsonOpts); else Manifest.Remove("channelConfig");
        AddHistory(when, "save", full, LogicProjectArchive.Sha256(slcBytes));

        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        string? bak = null;
        if (File.Exists(full))
        {
            bak = BackupPathFor(full, when);
            Directory.CreateDirectory(Path.GetDirectoryName(bak)!);
            File.Copy(full, bak);
        }
        // S5BIN v1 kind 1 (spec section 3 to 5): NAME.s5l.tmp, fsync, rename. Never a zip any more.
        var entries = new List<(string Name, byte[] Content)>
        {
            (LogicProjectArchive.ManifestEntry, Encoding.UTF8.GetBytes(Manifest.ToJsonString(JsonOpts) + "\n")),
            ((string)prog["slc"]!, slcBytes),
        };
        foreach (var (c, b) in comp) entries.Add((LogicProjectArchive.ProgramFolder + BaseName + Suffix(c), b!));
        foreach (var (n, b) in Sources)
            if (!entries.Any(e => e.Name == LogicProjectArchive.SourceFolder + n)) entries.Add((LogicProjectArchive.SourceFolder + n, b));
        full = LogicProjectArchive.WriteS5Bin(full, entries);
        OpenedLegacyZip = false;
        // The saved companions are the new baseline (verbatim on the next save if unchanged).
        _stored.Clear();
        foreach (var (c, b) in comp) _stored[c] = b!;
        Baseline(program);
        return bak;
    }

    // ---------------- export ----------------

    /// <summary>Files Export would write (file name, bytes), without writing anything.</summary>
    public List<(string Name, byte[] Bytes)> ExportFiles(LadderProgram program)
    {
        _exportNotes.Clear();
        var list = new List<(string, byte[])> { (BaseName + ".SLC", Encoding.Latin1.GetBytes(SlcFormat.Write(program))) };
        foreach (var c in AllCompanions)
            if (CompanionBytes(c, program) is { } b) list.Add((BaseName + Suffix(c), b));
        foreach (var n in DocFieldLimits.ExportNotes(program)) _exportNotes.Add(n);
        return list;
    }

    /// <summary>File &gt; Export &gt; RSLogix 500 (.SLC): writes NAME.SLC and its text files into folder. Never
    /// overwrites (refuses when any target exists) and never writes into an original/ folder.</summary>
    public List<ExportedFile> Export(LadderProgram program, string folder, DateTime? now = null)
    {
        var dir = Path.GetFullPath(folder);
        if (WorkCopy.Refuse(Path.Combine(dir, BaseName + ".SLC")) is string wc) throw new InvalidOperationException(wc);
        var files = ExportFiles(program);
        foreach (var (n, _) in files)
            if (File.Exists(Path.Combine(dir, n))) throw new InvalidOperationException(Path.Combine(dir, n) + " already exists; choose another folder (Export never overwrites)");
        Directory.CreateDirectory(dir);
        var res = new List<ExportedFile>();
        foreach (var (n, b) in files)
        {
            var p = Path.Combine(dir, n);
            using (var fs = new FileStream(p, FileMode.CreateNew, FileAccess.Write)) fs.Write(b);
            var src = Sources.FirstOrDefault(s => s.Name.Equals(n, StringComparison.OrdinalIgnoreCase)
                || (n.EndsWith("_RUNGS.txt", StringComparison.OrdinalIgnoreCase) && s.Name.EndsWith("_RUNGS.txt", StringComparison.OrdinalIgnoreCase))
                || (!n.EndsWith(".SLC", StringComparison.OrdinalIgnoreCase) && !n.EndsWith(".json", StringComparison.OrdinalIgnoreCase)
                    && !n.EndsWith(".txt", StringComparison.OrdinalIgnoreCase)
                    && Path.GetExtension(n).Equals(Path.GetExtension(s.Name), StringComparison.OrdinalIgnoreCase)));
            res.Add(new ExportedFile(p, LogicProjectArchive.Sha256(b), src.Bytes is null ? null : LogicProjectArchive.Sha256(src.Bytes)));
        }
        AddHistory(now ?? DateTime.Now, "export", dir, res[0].Sha256);
        return res;
    }

    /// <summary>Default export folder (spec 6): &lt;Machine&gt;/Exports/yyyyMMdd-HHmmss when the project is in a machine
    /// folder (Logic/), else &lt;project folder&gt;/export/yyyyMMdd-HHmmss. Never inside original/.</summary>
    public static string DefaultExportFolder(string s5lPath, DateTime now)
    {
        var full = Path.GetFullPath(s5lPath);
        var stamp = now.ToString("yyyyMMdd-HHmmss");
        if (ProjectLayout.MachineDirOf(full) is { } machine) return Path.Combine(machine, ProjectLayout.Exports, stamp);
        return Path.Combine(Path.GetDirectoryName(full)!, LogicProjectArchive.ExportFolderName, stamp);
    }

    /// <summary>Default Save As path for a new project (spec 6): &lt;Projects&gt;/&lt;Customer&gt;/&lt;Machine&gt;/Logic/&lt;NAME&gt;.s5l.
    /// A program opened from a machine folder (original/, the retired work/, or Logic/) saves into that machine's Logic/;
    /// anything else goes to &lt;Projects&gt;/Testing/&lt;NAME&gt;/Logic/&lt;NAME&gt;.s5l.</summary>
    public static string DefaultProjectPath(string projectsFolder, string baseName, string? sourcePath = null)
    {
        var machine = ProjectLayout.MachineDirForSource(sourcePath, projectsFolder);
        machine ??= ProjectLayout.MachineDir(projectsFolder, ProjectLayout.DefaultCustomer, baseName);
        return Path.Combine(machine, ProjectLayout.Logic, baseName + LogicProjectArchive.Extension);
    }
}
