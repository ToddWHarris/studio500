// Copyright (c) Bartlow Enterprises. All rights reserved.
// Machine-readable 1762 expansion I/O catalog. Loaded from the team's cited files
// docs/expansion-module-catalog.json and docs/expansion-module-catalog.md.
// Nothing here is guessed: null / missing values stay missing.
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Studio500.Expansion;

/// <summary>One Bulletin 1762 module from the cited catalog.</summary>
public sealed class ExpansionModule
{
    public required string Catalog { get; init; }
    public required string Description { get; init; }
    public required string Type { get; init; }
    public int InWords { get; init; }
    public int OutWords { get; init; }
    /// <summary>Null when the catalog leaves configWords UNVERIFIED or unset (most discrete modules).</summary>
    public int? ConfigWords { get; init; }
    public string? ConfigWordsNote { get; init; }
    public string? Layout { get; init; }
    public IReadOnlyList<string> SupportedOn { get; init; } = Array.Empty<string>();
    public int? PointsIn { get; init; }
    public int? PointsOut { get; init; }
    public int? Channels { get; init; }
    public int? AnalogInputs { get; init; }
    public int? AnalogOutputs { get; init; }
    public IReadOnlyList<string> Sources { get; init; } = Array.Empty<string>();
    /// <summary>5V DC bus current in mA from the controller user-manual worksheets, if listed.</summary>
    public int? Current5V_mA { get; init; }
    /// <summary>24V DC bus current in mA from the controller user-manual worksheets, if listed.
    /// For 1762-IF4 this is the UM figure (50 mA). See <see cref="Current24VConflict_mA"/>.</summary>
    public int? Current24V_mA { get; init; }
    /// <summary>Conflicting 24V figure from a module install instruction, if the catalog flags one.</summary>
    public int? Current24VConflict_mA { get; init; }
    public string? CurrentConflictNote { get; init; }
}

/// <summary>Controller family limits from the cited catalog (1763 or 1766).</summary>
public sealed class ExpansionController
{
    public required string Bulletin { get; init; }
    public required string Name { get; init; }
    public int MaxModules { get; init; }
    public int SlotMin { get; init; }
    public int SlotMax { get; init; }
    public int? MaxCurrent5V_mA { get; init; }
    public int? MaxCurrent24V_mA { get; init; }
    public IReadOnlyDictionary<string, double> MaxSystemLoading_W { get; init; } = new Dictionary<string, double>();
    public IReadOnlyDictionary<string, int> SensorSupply_mA { get; init; } = new Dictionary<string, int>();
    public string? MaxCurrentNote { get; init; }
    public string CombinationRule { get; init; } = "";
    public IReadOnlyList<string> Sources { get; init; } = Array.Empty<string>();
    public IReadOnlyList<string> NamedCurrentCatalogs { get; init; } = Array.Empty<string>();
}

/// <summary>the team's cited 1762 expansion catalog. Read fresh from the JSON and markdown; never invented.</summary>
public sealed class ExpansionCatalog
{
    public IReadOnlyList<ExpansionModule> Modules { get; }
    public IReadOnlyDictionary<string, ExpansionController> Controllers { get; }
    public string? OtherOptionName { get; }
    public string? OtherOptionNote { get; }
    public string? PlacementSlotRestrictions { get; }
    public string? PowerBudgetCitation { get; }
    public string LoadedFrom { get; }

    ExpansionCatalog(
        IReadOnlyList<ExpansionModule> modules,
        IReadOnlyDictionary<string, ExpansionController> controllers,
        string? otherName,
        string? otherNote,
        string? placement,
        string? powerCite,
        string loadedFrom)
    {
        Modules = modules;
        Controllers = controllers;
        OtherOptionName = otherName;
        OtherOptionNote = otherNote;
        PlacementSlotRestrictions = placement;
        PowerBudgetCitation = powerCite;
        LoadedFrom = loadedFrom;
    }

    public static bool TryLoad(out ExpansionCatalog catalog, out string? error)
        => TryLoad(null, out catalog, out error);

    public static bool TryLoad(string? jsonPath, out ExpansionCatalog catalog, out string? error)
    {
        catalog = null!;
        error = null;
        try
        {
            var json = ReadText("expansion-module-catalog.json", jsonPath, "docs/expansion-module-catalog.json", out var jsonFrom);
            if (json is null) { error = "expansion-module-catalog.json was not found (embedded resource or docs/)"; return false; }
            var mdPath = jsonPath is null ? null : Path.ChangeExtension(jsonPath, ".md");
            var md = ReadText("expansion-module-catalog.md", mdPath, "docs/expansion-module-catalog.md", out _);
            catalog = Parse(json, md, jsonFrom);
            return true;
        }
        catch (Exception ex) when (ex is JsonException or InvalidDataException or IOException)
        {
            error = "expansion catalog: " + ex.Message;
            return false;
        }
    }

    public static ExpansionCatalog Load(string? jsonPath = null)
        => TryLoad(jsonPath, out var c, out var e) ? c : throw new InvalidDataException(e);

    public ExpansionController? Controller(string bulletin)
        => Controllers.TryGetValue(NormalizeBulletin(bulletin), out var c) ? c : null;

    public ExpansionModule? Module(string catalog)
        => Modules.FirstOrDefault(m => string.Equals(m.Catalog, catalog, StringComparison.OrdinalIgnoreCase));

    /// <summary>The 18 named catalogs for this controller. Never includes "Other - Requires I/O Card Type ID".</summary>
    public IReadOnlyList<ExpansionModule> CardsAvailable(string bulletin)
    {
        string b = NormalizeBulletin(bulletin);
        return Modules.Where(m => m.SupportedOn.Count == 0 || m.SupportedOn.Any(s => s == b)).ToList();
    }

    public static string NormalizeBulletin(string? processor)
    {
        var t = (processor ?? "").Trim();
        if (t.Contains("1766", StringComparison.OrdinalIgnoreCase) || t.Contains("1400", StringComparison.OrdinalIgnoreCase))
            return "1766";
        return "1763";
    }

    public static bool IsOtherOption(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return false;
        var n = name.Trim();
        return n.Contains("Other", StringComparison.OrdinalIgnoreCase)
            && n.Contains("I/O Card Type ID", StringComparison.OrdinalIgnoreCase);
    }

    static ExpansionCatalog Parse(string json, string? md, string loadedFrom)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        var currents = ParseCurrentTable(md);
        var modules = new List<ExpansionModule>();
        if (!root.TryGetProperty("modules", out var arr) || arr.ValueKind != JsonValueKind.Array)
            throw new InvalidDataException("catalog JSON has no modules array");
        foreach (var m in arr.EnumerateArray())
        {
            string cat = ReqStr(m, "catalog");
            if (IsOtherOption(cat)) continue;
            bool hasCurrent = currents.TryGetValue(cat, out var cur);
            int? conflict24 = null;
            string? conflictNote = null;
            if (m.TryGetProperty("busCurrentConflict_mA", out var conf) && conf.ValueKind == JsonValueKind.Object)
            {
                if (conf.TryGetProperty("24VDC_IN012D", out var c24) && c24.ValueKind == JsonValueKind.Number)
                    conflict24 = c24.GetInt32();
                if (conf.TryGetProperty("note", out var n) && n.ValueKind == JsonValueKind.String)
                    conflictNote = n.GetString();
            }
            int? pointsIn = null, pointsOut = null, channels = null, ai = null, ao = null;
            if (m.TryGetProperty("points", out var pts) && pts.ValueKind == JsonValueKind.Object)
            {
                pointsIn = OptInt(pts, "inputs");
                pointsOut = OptInt(pts, "outputs");
                channels = OptInt(pts, "channels");
                ai = OptInt(pts, "analogInputs");
                ao = OptInt(pts, "analogOutputs");
            }
            var supported = new List<string>();
            if (m.TryGetProperty("supportedOn", out var so) && so.ValueKind == JsonValueKind.Array)
                foreach (var s in so.EnumerateArray())
                    if (s.ValueKind == JsonValueKind.String && s.GetString() is { } v) supported.Add(v);
            var sources = new List<string>();
            if (m.TryGetProperty("sources", out var src) && src.ValueKind == JsonValueKind.Array)
                foreach (var s in src.EnumerateArray())
                    if (s.ValueKind == JsonValueKind.String && s.GetString() is { } v) sources.Add(v);
            modules.Add(new ExpansionModule
            {
                Catalog = cat,
                Description = OptStr(m, "description") ?? cat,
                Type = OptStr(m, "type") ?? "",
                InWords = ReqInt(m, "inWords"),
                OutWords = ReqInt(m, "outWords"),
                ConfigWords = OptInt(m, "configWords"),
                ConfigWordsNote = OptStr(m, "configWordsNote"),
                Layout = OptStr(m, "layout"),
                SupportedOn = supported,
                PointsIn = pointsIn,
                PointsOut = pointsOut,
                Channels = channels,
                AnalogInputs = ai,
                AnalogOutputs = ao,
                Sources = sources,
                Current5V_mA = hasCurrent ? cur.v5 : null,
                Current24V_mA = hasCurrent ? cur.v24 : null,
                Current24VConflict_mA = conflict24,
                CurrentConflictNote = conflictNote,
            });
        }
        if (modules.Count == 0) throw new InvalidDataException("catalog JSON lists no modules");

        var controllers = new Dictionary<string, ExpansionController>(StringComparer.OrdinalIgnoreCase);
        if (root.TryGetProperty("controllers", out var ctrls) && ctrls.ValueKind == JsonValueKind.Object)
        {
            foreach (var prop in ctrls.EnumerateObject())
            {
                var c = prop.Value;
                int slotMin = 1, slotMax = 4;
                if (c.TryGetProperty("slotRange", out var sr) && sr.ValueKind == JsonValueKind.Array)
                {
                    var nums = sr.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.Number).Select(x => x.GetInt32()).ToList();
                    if (nums.Count >= 2) { slotMin = nums[0]; slotMax = nums[1]; }
                }
                int? max5 = null, max24 = null;
                var named = new List<string>();
                if (c.TryGetProperty("maxCurrent_mA", out var mc) && mc.ValueKind == JsonValueKind.Object)
                {
                    max5 = OptInt(mc, "5VDC");
                    max24 = OptInt(mc, "24VDC");
                    if (mc.TryGetProperty("namedCatalogs", out var nc) && nc.ValueKind == JsonValueKind.Array)
                        foreach (var n in nc.EnumerateArray())
                            if (n.ValueKind == JsonValueKind.String && n.GetString() is { } v) named.Add(v);
                }
                var watts = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
                if (c.TryGetProperty("maxSystemLoading_W", out var mw) && mw.ValueKind == JsonValueKind.Object)
                    foreach (var w in mw.EnumerateObject())
                        if (w.Value.ValueKind == JsonValueKind.Number) watts[w.Name] = w.Value.GetDouble();
                var sensor = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                if (c.TryGetProperty("sensorSupply_mA", out var ss) && ss.ValueKind == JsonValueKind.Object)
                    foreach (var s in ss.EnumerateObject())
                        if (s.Value.ValueKind == JsonValueKind.Number) sensor[s.Name] = s.Value.GetInt32();
                var sources = new List<string>();
                if (c.TryGetProperty("sources", out var csrc) && csrc.ValueKind == JsonValueKind.Array)
                    foreach (var s in csrc.EnumerateArray())
                        if (s.ValueKind == JsonValueKind.String && s.GetString() is { } v) sources.Add(v);
                controllers[prop.Name] = new ExpansionController
                {
                    Bulletin = prop.Name,
                    Name = OptStr(c, "name") ?? prop.Name,
                    MaxModules = ReqInt(c, "maxModules"),
                    SlotMin = slotMin,
                    SlotMax = slotMax,
                    MaxCurrent5V_mA = max5,
                    MaxCurrent24V_mA = max24,
                    MaxSystemLoading_W = watts,
                    SensorSupply_mA = sensor,
                    MaxCurrentNote = OptStr(c, "maxCurrentNote"),
                    CombinationRule = OptStr(c, "combinationRule") ?? "",
                    Sources = sources,
                    NamedCurrentCatalogs = named,
                };
            }
        }
        if (!controllers.ContainsKey("1763") || !controllers.ContainsKey("1766"))
            throw new InvalidDataException("catalog JSON must define controllers 1763 and 1766");

        string? otherName = null, otherNote = null;
        if (root.TryGetProperty("rslogixCurrentCardsAvailable", out var rslogix) && rslogix.ValueKind == JsonValueKind.Object)
        {
            otherName = OptStr(rslogix, "otherOption");
            otherNote = OptStr(rslogix, "otherOptionNote");
        }
        string? placement = null;
        if (root.TryGetProperty("placementRules", out var pr) && pr.ValueKind == JsonValueKind.Object)
            placement = OptStr(pr, "slotRestrictions");

        return new ExpansionCatalog(modules, controllers, otherName, otherNote, placement,
            "1763-UM001G lines 9016-9023 and 9064-9067; 1766-UM001P lines 14202-14208 and 14248-14251",
            loadedFrom);
    }

    static Dictionary<string, (int v5, int v24)> ParseCurrentTable(string? md)
    {
        var d = new Dictionary<string, (int, int)>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrEmpty(md)) return d;
        bool inTable = false;
        foreach (var raw in md.Split('\n'))
        {
            var line = raw.TrimEnd('\r');
            if (line.Contains("Device current used in the worksheets", StringComparison.Ordinal))
            {
                inTable = true;
                continue;
            }
            if (inTable && line.StartsWith("## ", StringComparison.Ordinal)) break;
            if (!inTable) continue;
            var m = Regex.Match(line, @"^\|\s*(1762-[A-Z0-9]+)\s*\|\s*(\d+)\s*\|\s*(\d+)\s*\|");
            if (m.Success)
                d[m.Groups[1].Value] = (int.Parse(m.Groups[2].Value), int.Parse(m.Groups[3].Value));
        }
        return d;
    }

    static string? ReadText(string logicalName, string? explicitPath, string relativeDocs, out string from)
    {
        from = "";
        if (!string.IsNullOrWhiteSpace(explicitPath) && File.Exists(explicitPath))
        { from = Path.GetFullPath(explicitPath); return File.ReadAllText(explicitPath); }

        var asm = typeof(ExpansionCatalog).Assembly;
        using (var s = asm.GetManifestResourceStream(logicalName))
        {
            if (s is not null)
            {
                from = "embedded:" + logicalName;
                using var r = new StreamReader(s, Encoding.UTF8, true);
                return r.ReadToEnd();
            }
        }

        foreach (var cand in SearchPaths(relativeDocs))
        {
            if (File.Exists(cand))
            { from = Path.GetFullPath(cand); return File.ReadAllText(cand); }
        }
        from = "";
        return null;
    }

    static IEnumerable<string> SearchPaths(string relativeDocs)
    {
        // studio500-paths.json "docsDir" (or STUDIO500_DOCS) first, when set.
        var docsDir = Studio500.Settings.StudioPaths.Get(Studio500.Settings.StudioPaths.DocsDir);
        if (!string.IsNullOrWhiteSpace(docsDir))
            yield return Path.Combine(docsDir, Path.GetFileName(relativeDocs));
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        for (int i = 0; i < 14 && dir is not null; i++, dir = dir.Parent)
        {
            yield return Path.Combine(dir.FullName, relativeDocs);
            if (string.Equals(dir.Name, "src", StringComparison.OrdinalIgnoreCase) && dir.Parent is not null)
                yield return Path.Combine(dir.Parent.FullName, relativeDocs);
        }
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (!string.IsNullOrEmpty(home))
        {
            yield return Path.Combine(home, "Bartlow", "Studio500", relativeDocs);
            yield return Path.Combine(home, "Bartlow", "Studio500", "docs", Path.GetFileName(relativeDocs));
        }
    }

    static string ReqStr(JsonElement e, string name)
        => OptStr(e, name) ?? throw new InvalidDataException("catalog JSON module missing " + name);

    static string? OptStr(JsonElement e, string name)
        => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    static int ReqInt(JsonElement e, string name)
        => OptInt(e, name) ?? throw new InvalidDataException("catalog JSON missing integer " + name);

    static int? OptInt(JsonElement e, string name)
    {
        if (!e.TryGetProperty(name, out var v) || v.ValueKind == JsonValueKind.Null || v.ValueKind == JsonValueKind.Undefined)
            return null;
        if (v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var n)) return n;
        return null;
    }
}
