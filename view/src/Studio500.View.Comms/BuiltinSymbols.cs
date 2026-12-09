using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Studio500.View.Comms;

/// <summary>
/// First-cut built-in symbol set, drawn in code (our own art). PNG files live under library/images/
/// and appear in the Designer catalog as builtin/Category/name.png. When placed or saved they are
/// copied into the project as images/Builtin/Category/name.png. See docs/symbol-library-spec.md.
/// </summary>
public static class BuiltinSymbols
{
    public const int Size = 128;
    public const uint Stroke = 0xFF2B2B2B;
    public const uint Body = 0xFFC8C8C8;
    public const uint Off = 0xFF8A8A8A;
    public const uint On = 0xFFE6B800;
    public const uint Clear = 0x00000000;

    public sealed record Symbol(string Id, string Name, string Category, string File, string[] States, string License, string Author, string Source, string Version);

    public static readonly Symbol[] FirstCut =
    [
        new("lamp_off", "Lamp off", "ButtonsAndSwitches", "ButtonsAndSwitches/lamp_off.png", ["off"], "own-art", "Studio 500 View", "drawn in BuiltinSymbols.cs", "1"),
        new("lamp_on", "Lamp on", "ButtonsAndSwitches", "ButtonsAndSwitches/lamp_on.png", ["on"], "own-art", "Studio 500 View", "drawn in BuiltinSymbols.cs", "1"),
        new("pushbutton", "Pushbutton", "ButtonsAndSwitches", "ButtonsAndSwitches/pushbutton.png", ["idle"], "own-art", "Studio 500 View", "drawn in BuiltinSymbols.cs", "1"),
        new("motor", "Motor", "Miscellaneous", "Miscellaneous/motor.png", ["idle"], "own-art", "Studio 500 View", "drawn in BuiltinSymbols.cs", "1"),
        new("cylinder", "Cylinder", "Miscellaneous", "Miscellaneous/cylinder.png", ["idle"], "own-art", "Studio 500 View", "drawn in BuiltinSymbols.cs", "1"),
        new("valve", "Valve", "ISASymbols", "ISASymbols/valve.png", ["idle"], "own-art", "Studio 500 View", "drawn in BuiltinSymbols.cs", "1"),
        new("arrow_right", "Arrow right", "SignsAndSymbols", "SignsAndSymbols/arrow_right.png", ["idle"], "own-art", "Studio 500 View", "drawn in BuiltinSymbols.cs", "1"),
    ];

    public static string ImageName(Symbol s) => "builtin/" + s.File.Replace('\\', '/');
    public static string ProjectImageName(Symbol s) => "images/Builtin/" + s.File.Replace('\\', '/');
    public static string? RootOverride { get; set; }
    public static void UseRootForTests(string? path) => RootOverride = path;

    public static Symbol? Find(string imageName)
    {
        var n = imageName.Replace('\\', '/');
        const string cat = "builtin/";
        const string proj = "images/Builtin/";
        if (n.StartsWith(cat, StringComparison.OrdinalIgnoreCase)) n = n[cat.Length..];
        else if (n.StartsWith(proj, StringComparison.OrdinalIgnoreCase)) n = n[proj.Length..];
        return FirstCut.FirstOrDefault(s => s.File.Equals(n, StringComparison.OrdinalIgnoreCase)
            || s.Id.Equals(Path.GetFileNameWithoutExtension(n), StringComparison.OrdinalIgnoreCase));
    }

    // ------------------------------------------------------------------ catalog (manifest.json loader, 0.3.8)

    /// <summary>One catalog symbol from library/images/manifest.json. A stateless or single-file symbol has one
    /// StateFile; a multi-state symbol (the built-in set) has one per state, in the manifest's state order (value 0, 1, 2...).</summary>
    /// <summary>File2x (v2 art, 0.3.9): the 256 px drawing used when the picture is drawn larger than 128 px.</summary>
    public sealed record StateFile(string State, string File, string? Svg, string? Sha256, string? File2x = null, string? Sha256x2 = null, string? SvgSha256 = null);
    /// <summary>Legacy: v1 single files the symbol had before its states (still found by FindInCatalog so projects that placed
    /// them validate; never offered for new placements). Note: the per-symbol note.</summary>
    public sealed record CatalogSymbol(string Id, string Name, string Category, string? CategoryPath, IReadOnlyList<StateFile> Files,
        string License, string Author, string Source, string Version, bool Placeholder, IReadOnlyList<StateFile>? Legacy = null, string? Note = null,
        IReadOnlyList<string>? FrameCycle = null, bool Interim = false, string? ReplacedBy = null)
    {
        /// <summary>v3 frames.cycle: the states that make the running animation, in order (for example on, run2, run3).
        /// 0.3.9 only carries it; 0.3.12's State Table can step through it from a Blink tag or a counter.</summary>
        public IReadOnlyList<string> Frames => FrameCycle ?? [];
        /// <summary>"Category / Name" plus "[interim]" (v3 stepped bar sets kept until the Bar graph element) or "[placeholder]".</summary>
        public string Marker => Placeholder ? "  [placeholder]" : Interim ? "  [interim" + (string.IsNullOrWhiteSpace(ReplacedBy) ? "]" : ", see " + ReplacedBy + "]") : "";
        public IReadOnlyList<StateFile> LegacyFiles => Legacy ?? [];
        public bool IsMultiState => Files.Count > 1;
        public IEnumerable<string> States => Files.Select(f => f.State);
        public string CatalogName(StateFile f) => "builtin/" + f.File;
    }

    static (string Root, DateTime Stamp, List<CatalogSymbol> List)? _catalog;

    /// <summary>Every symbol in the catalog manifest (placeholders included). Falls back to the code-drawn set when the
    /// manifest is missing or unreadable.</summary>
    public static IReadOnlyList<CatalogSymbol> Catalog()
    {
        var root = Root;
        var man = Path.Combine(root, "manifest.json");
        var stamp = File.Exists(man) ? File.GetLastWriteTimeUtc(man) : DateTime.MinValue;
        if (_catalog is { } c && c.Root == root && c.Stamp == stamp) return c.List;
        var list = LoadManifest(man) ?? FirstCut.Select(FromFirstCut).ToList();
        _catalog = (root, stamp, list);
        return list;
    }

    static CatalogSymbol FromFirstCut(Symbol s) =>
        new(s.Id, s.Name, s.Category, null, [new StateFile(s.States.FirstOrDefault() ?? "", s.File, null, null)], s.License, s.Author, s.Source, s.Version, true);

    /// <summary>Parse a jachmi-symbol-manifest/1 file. "file", "svg" and "sha256" may each be one string or a state map.</summary>
    public static List<CatalogSymbol>? LoadManifest(string path)
    {
        if (!File.Exists(path)) return null;
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(path));
            if (!doc.RootElement.TryGetProperty("symbols", out var arr) || arr.ValueKind != JsonValueKind.Array) return null;
            var res = new List<CatalogSymbol>();
            foreach (var e in arr.EnumerateArray())
            {
                string Str(string k) => e.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
                var states = e.TryGetProperty("states", out var st) && st.ValueKind == JsonValueKind.Array
                    ? st.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.String).Select(x => x.GetString()!).ToList() : [];
                string? MapGet(string key, string state, bool single)
                {
                    if (!e.TryGetProperty(key, out var v)) return null;
                    if (v.ValueKind == JsonValueKind.String) return single ? v.GetString() : null;
                    if (v.ValueKind == JsonValueKind.Object && v.TryGetProperty(state, out var x) && x.ValueKind == JsonValueKind.String) return x.GetString();
                    return null;
                }
                var files = new List<StateFile>();
                bool fileIsMap = e.TryGetProperty("file", out var fv) && fv.ValueKind == JsonValueKind.Object;
                if (fileIsMap)
                {
                    var order = states.Count > 0 ? states : fv.EnumerateObject().Select(p => p.Name).ToList();
                    foreach (var s in order)
                        if (MapGet("file", s, false) is string f) files.Add(new StateFile(s, f.Replace('\\', '/'), MapGet("svg", s, false), MapGet("sha256", s, false),
                            MapGet("file2x", s, false)?.Replace('\\', '/'), MapGet("sha256_2x", s, false), MapGet("sha256_svg", s, false)));
                }
                else if (Str("file") is { Length: > 0 } one)
                    files.Add(new StateFile(states.Count == 1 ? states[0] : "", one.Replace('\\', '/'), MapGet("svg", "", true), MapGet("sha256", "", true),
                        MapGet("file2x", "", true)?.Replace('\\', '/'), MapGet("sha256_2x", "", true), MapGet("sha256_svg", "", true)));
                if (files.Count == 0 || Str("id").Length == 0) continue;
                bool placeholder = e.TryGetProperty("placeholder", out var ph) && ph.ValueKind == JsonValueKind.True;
                var legacy = new List<StateFile>();
                if (e.TryGetProperty("legacy", out var lg) && lg.ValueKind == JsonValueKind.Array)
                    foreach (var l in lg.EnumerateArray())
                    {
                        string LS(string k) => l.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
                        if (LS("file").Length > 0) legacy.Add(new StateFile(LS("aliasOf"), LS("file").Replace('\\', '/'), LS("svg") is { Length: > 0 } sv ? sv : null, LS("sha256") is { Length: > 0 } sh ? sh : null));
                    }
                List<string>? cycle = null;
                if (e.TryGetProperty("frames", out var fr) && fr.ValueKind == JsonValueKind.Object && fr.TryGetProperty("cycle", out var cy) && cy.ValueKind == JsonValueKind.Array)
                    cycle = cy.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.String).Select(x => x.GetString()!).Where(x => files.Any(f => f.State == x)).ToList();
                bool interim = e.TryGetProperty("interim", out var im) && im.ValueKind == JsonValueKind.True;
                res.Add(new CatalogSymbol(Str("id"), Str("name"), Str("category"), Str("categoryPath") is { Length: > 0 } cp ? cp : null, files,
                    Str("license"), Str("author"), Str("source"), Str("version"), placeholder, legacy, Str("note") is { Length: > 0 } nt ? nt : null,
                    cycle, interim, Str("replacedBy") is { Length: > 0 } rb ? rb : null));
            }
            return res;
        }
        catch (Exception) { return null; }
    }

    /// <summary>The catalog symbol and state file behind a builtin/ or images/Builtin/ name, if any.</summary>
    public static (CatalogSymbol Symbol, StateFile File)? FindInCatalog(string imageName)
    {
        var n = imageName.Replace('\\', '/');
        const string cat = "builtin/";
        const string proj = "images/Builtin/";
        if (n.StartsWith(cat, StringComparison.OrdinalIgnoreCase)) n = n[cat.Length..];
        else if (n.StartsWith(proj, StringComparison.OrdinalIgnoreCase)) n = n[proj.Length..];
        foreach (var s in Catalog())
            foreach (var f in s.Files)
                if (f.File.Equals(n, StringComparison.OrdinalIgnoreCase) || (f.File2x?.Equals(n, StringComparison.OrdinalIgnoreCase) ?? false)) return (s, f);
        // v1 single files kept as aliases (0.3.9): a project that placed one still resolves and validates
        foreach (var s in Catalog())
            foreach (var f in s.LegacyFiles)
                if (f.File.Equals(n, StringComparison.OrdinalIgnoreCase)) return (s, f);
        return null;
    }

    /// <summary>True when the name is a v1 single file kept only as an alias (not offered for new placements).</summary>
    public static bool IsLegacyAlias(string imageName) =>
        FindInCatalog(imageName) is { } hit && hit.Symbol.LegacyFiles.Contains(hit.File);

    public static CatalogSymbol? FindSymbol(string id) =>
        Catalog().FirstOrDefault(s => s.Id.Equals(id, StringComparison.OrdinalIgnoreCase));

    public static string Root
    {
        get
        {
            foreach (var c in Candidates())
                if (HasFirstCut(c)) return c;
            if (RootOverride is not null) return RootOverride;
            var dest = WritableRoot();
            WriteAll(dest);
            return dest;
        }
    }

    public static string? Resolve(string imageName)
    {
        var n = imageName.Replace('\\', '/');
        const string prefix = "builtin/";
        if (!n.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return null;
        var rel = n[prefix.Length..];
        var path = Path.Combine(Root, rel.Replace('/', Path.DirectorySeparatorChar));
        return File.Exists(path) ? path : null;
    }

    /// <summary>Every catalog file (each state of a multi-state symbol is its own row), placeholders last in their category.</summary>
    public static IEnumerable<(string Category, string ImageName, string Path)> List()
    {
        var root = Root;
        foreach (var s in Catalog().OrderBy(s => s.Category, StringComparer.Ordinal).ThenBy(s => s.Placeholder).ThenBy(s => s.Id, StringComparer.Ordinal))
            foreach (var f in s.Files)
            {
                var path = Path.Combine(root, f.File.Replace('/', Path.DirectorySeparatorChar));
                if (File.Exists(path)) yield return (s.Category, "builtin/" + f.File, path);
            }
    }

    public static void WriteAll(string destRoot)
    {
        Directory.CreateDirectory(destRoot);
        var entries = new List<object>();
        foreach (var s in FirstCut)
        {
            var pixels = Draw(s.Id);
            var path = Path.Combine(destRoot, s.File.Replace('/', Path.DirectorySeparatorChar));
            ImageCodec.WritePngFile(path, Size, Size, pixels);
            var sha = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))).ToLowerInvariant();
            entries.Add(new
            {
                id = s.Id,
                name = s.Name,
                category = s.Category,
                file = s.File.Replace('\\', '/'),
                states = s.States,
                license = s.License,
                author = s.Author,
                source = s.Source,
                sha256 = sha,
                version = s.Version,
                placeholder = true
            });
        }
        var json = JsonSerializer.Serialize(new { format = "jachmi-symbol-manifest/1", symbols = entries },
            new JsonSerializerOptions { WriteIndented = true });
        File.WriteAllText(Path.Combine(destRoot, "manifest.json"), json + "\n");
        var licDir = Path.Combine(destRoot, "licenses");
        Directory.CreateDirectory(licDir);
        File.WriteAllText(Path.Combine(licDir, "OWN.txt"),
            "Studio 500 View built-in first-cut symbols. Original art drawn in code (BuiltinSymbols.cs).\n" +
            "Bartlow Enterprises Ltd., all rights reserved. Not copied from any vendor or customer artwork.\n");
    }

    public static uint[] Draw(string id)
    {
        var c = new SymbolCanvas(Size, Size);
        switch (id)
        {
            case "lamp_off": DrawLamp(c, on: false); break;
            case "lamp_on": DrawLamp(c, on: true); break;
            case "pushbutton": DrawPushbutton(c); break;
            case "motor": DrawMotor(c); break;
            case "cylinder": DrawCylinder(c); break;
            case "valve": DrawValve(c); break;
            case "arrow_right": DrawArrow(c); break;
            default: throw new ArgumentException("unknown symbol " + id);
        }
        return c.Pixels;
    }

    static void DrawLamp(SymbolCanvas c, bool on)
    {
        uint fill = on ? On : Off;
        if (on)
        {
            for (int i = 0; i < 8; i++)
            {
                double a = i * Math.PI / 4;
                c.Line(64 + Math.Cos(a) * 42, 64 + Math.Sin(a) * 42, 64 + Math.Cos(a) * 56, 64 + Math.Sin(a) * 56, 5, Stroke);
            }
        }
        c.FillCircle(64, 64, 28, fill);
        c.StrokeCircle(64, 64, 28, 5, Stroke);
        c.FillRect(56, 92, 16, 10, Body);
        c.FillRect(50, 100, 28, 10, Stroke);
    }

    static void DrawPushbutton(SymbolCanvas c)
    {
        c.FillCircle(64, 68, 36, Stroke);
        c.FillCircle(64, 68, 30, Body);
        c.FillCircle(64, 62, 24, On);
        c.StrokeCircle(64, 62, 24, 4, Stroke);
        c.FillRect(28, 100, 72, 10, Stroke);
    }

    static void DrawMotor(SymbolCanvas c)
    {
        c.FillRect(28, 36, 56, 56, Body);
        c.FillRect(26, 34, 60, 8, Stroke);
        c.FillRect(26, 86, 60, 8, Stroke);
        c.FillRect(26, 34, 6, 60, Stroke);
        c.FillRect(80, 34, 6, 60, Stroke);
        c.FillCircle(92, 64, 16, Body);
        c.StrokeCircle(92, 64, 16, 4, Stroke);
        c.FillRect(106, 58, 16, 12, Stroke);
        c.FillCircle(56, 64, 8, Stroke);
    }

    static void DrawCylinder(SymbolCanvas c)
    {
        c.FillRect(16, 44, 64, 40, Body);
        c.FillRect(16, 44, 64, 6, Stroke);
        c.FillRect(16, 78, 64, 6, Stroke);
        c.FillRect(16, 44, 6, 40, Stroke);
        c.FillRect(74, 44, 6, 40, Stroke);
        c.FillRect(80, 58, 36, 12, Body);
        c.FillRect(80, 56, 36, 4, Stroke);
        c.FillRect(80, 68, 36, 4, Stroke);
        c.FillRect(112, 50, 8, 28, Stroke);
    }

    static void DrawValve(SymbolCanvas c)
    {
        c.Line(8, 64, 120, 64, 8, Stroke);
        c.FillPolygon(Body, (24, 64), (64, 28), (64, 100));
        c.FillPolygon(Body, (104, 64), (64, 28), (64, 100));
        c.Line(24, 64, 64, 28, 5, Stroke);
        c.Line(64, 28, 104, 64, 5, Stroke);
        c.Line(104, 64, 64, 100, 5, Stroke);
        c.Line(64, 100, 24, 64, 5, Stroke);
        c.FillRect(58, 16, 12, 16, Stroke);
        c.FillRect(52, 10, 24, 10, Body);
        c.FillRect(52, 10, 24, 10, Stroke);
        c.FillRect(54, 12, 20, 6, Body);
    }

    static void DrawArrow(SymbolCanvas c)
    {
        c.FillRect(16, 54, 56, 20, Body);
        c.FillRect(16, 54, 56, 4, Stroke);
        c.FillRect(16, 70, 56, 4, Stroke);
        c.FillRect(16, 54, 4, 20, Stroke);
        c.FillPolygon(On, (72, 28), (116, 64), (72, 100));
        c.Line(72, 28, 116, 64, 5, Stroke);
        c.Line(116, 64, 72, 100, 5, Stroke);
        c.Line(72, 100, 72, 28, 5, Stroke);
    }

    static IEnumerable<string> Candidates()
    {
        if (RootOverride is not null)
        {
            yield return RootOverride;
            yield break;
        }
        yield return Path.Combine(AppContext.BaseDirectory, "library", "images");
        var dir = AppContext.BaseDirectory;
        for (int i = 0; i < 8 && !string.IsNullOrEmpty(dir); i++)
        {
            yield return Path.Combine(dir, "library", "images");
            dir = Path.GetDirectoryName(dir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)) ?? "";
        }
    }

    static bool HasFirstCut(string root) =>
        FirstCut.All(s => File.Exists(Path.Combine(root, s.File.Replace('/', Path.DirectorySeparatorChar))));

    static string WritableRoot()
    {
        var app = Path.Combine(AppContext.BaseDirectory, "library", "images");
        try
        {
            Directory.CreateDirectory(app);
            var probe = Path.Combine(app, ".write-test");
            File.WriteAllText(probe, "ok");
            File.Delete(probe);
            return app;
        }
        catch { /* fall through */ }
        var tmp = Path.Combine(Path.GetTempPath(), ViewLegacyNames.TempImagesFolder);
        Directory.CreateDirectory(tmp);
        return tmp;
    }
}
