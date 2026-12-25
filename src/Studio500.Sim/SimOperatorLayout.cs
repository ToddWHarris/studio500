// Copyright (c) Bartlow Enterprises. All rights reserved.
// Operator Console freeform layout (25 Dec 2026): operatorStation.layout lets a person drag each top-level item
// (an ungrouped control card, a group box, the HMI simulation cards, the I/O modules panel) to any (x, y) spot on the
// console, like an HMI screen editor. Optional: a station without layout stays in the automatic layout exactly as before.
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Studio500.IO;

namespace Studio500.Sim;

/// <summary>Optional freeform layout of the Operator Console. Mode "auto" (default) is the automatic layout; "freeform"
/// places each item at its saved (x, y). GridSize is the snap grid in pixels (default 12). Items maps a stable item key
/// ("ctrl:&lt;device or item&gt;", "group:&lt;group name&gt;", "hmi:...") to its top-left position.</summary>
public sealed class SimOperatorLayout
{
    public string? Mode { get; set; }
    public int? GridSize { get; set; }
    public Dictionary<string, SimLayoutPoint>? Items { get; set; }
}

/// <summary>Top-left position of one freeform item, in pixels from the top-left of the console panel.</summary>
public sealed class SimLayoutPoint
{
    public double X { get; set; }
    public double Y { get; set; }
}

/// <summary>Pure helpers for the freeform layout: snap to grid, normalize, stable item keys, missing-item placement,
/// and saving only the layout into a sim file on disk (every other JSON field kept as written).</summary>
public static class SimFreeform
{
    public const string Auto = "auto", Freeform = "freeform";
    public const int DefaultGridSize = 12;
    public const string CtrlPrefix = "ctrl:", GroupPrefix = "group:", HmiPrefix = "hmi:";
    public const string IoPanelKey = "panel:io-modules";

    /// <summary>Snap a coordinate to the nearest grid line, never below 0. A grid size below 1 means no snapping (still clamped).</summary>
    public static double SnapToGrid(double value, int gridSize)
    {
        if (double.IsNaN(value) || value < 0) return 0;
        if (double.IsPositiveInfinity(value)) return 0;
        if (gridSize <= 1) return Math.Round(value);
        return Math.Max(0, Math.Round(value / gridSize, MidpointRounding.AwayFromZero) * gridSize);
    }

    /// <summary>Grid size in use: the saved value when 1..200, else the default 12.</summary>
    public static int GridSize(SimOperatorLayout? layout) => layout?.GridSize is { } g && g is >= 1 and <= 200 ? g : DefaultGridSize;

    /// <summary>True when the saved layout asks for freeform placement.</summary>
    public static bool IsFreeform(SimOperatorLayout? layout) =>
        layout is not null && string.Equals(layout.Mode?.Trim(), Freeform, StringComparison.OrdinalIgnoreCase);

    /// <summary>Normalize a layout in place: mode "freeform" or "auto", grid size valid, every position snapped and >= 0.
    /// Null stays null (automatic layout).</summary>
    public static SimOperatorLayout? Normalize(SimOperatorLayout? layout)
    {
        if (layout is null) return null;
        bool free = IsFreeform(layout);
        int g = GridSize(layout);
        layout.Mode = free ? Freeform : Auto;
        layout.GridSize = g;
        if (layout.Items is not null)
        {
            foreach (var p in layout.Items.Values)
            {
                if (p is null) continue;
                p.X = SnapToGrid(p.X, g);
                p.Y = SnapToGrid(p.Y, g);
            }
        }
        return layout;
    }

    /// <summary>Reset to the automatic layout: mode "auto", no saved positions. Returns the layout to store.</summary>
    public static SimOperatorLayout ResetToAuto(SimOperatorLayout? layout) =>
        new() { Mode = Auto, GridSize = GridSize(layout), Items = null };

    static string Slug(string s)
    {
        var sb = new StringBuilder();
        foreach (char c in s.Trim()) sb.Append(char.IsLetterOrDigit(c) || c is ':' or '.' or '/' or '-' or '_' ? c : '_');
        return sb.ToString();
    }

    /// <summary>Stable keys for the station's cards, in card order (SimOperator.Cards order). A card with a device is
    /// "ctrl:&lt;device id&gt;"; a pilot or readout without a device is "ctrl:&lt;kind&gt;:&lt;address&gt;"; any other card is
    /// "ctrl:&lt;kind&gt;:&lt;label&gt;". A repeated key gets "#2", "#3" and so on, so every card has its own key.</summary>
    public static List<string> CardKeys(IReadOnlyList<SimOperatorCard> cards)
    {
        var keys = new List<string>();
        var seen = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var c in cards)
        {
            string basis;
            if (!string.IsNullOrWhiteSpace(c.DeviceId)) basis = CtrlPrefix + Slug(c.DeviceId!);
            else if (SimOperator.IsReadOnlyIndicator(c.Kind) && c.Addresses.Count > 0 && c.Addresses[0].Length > 0) basis = CtrlPrefix + c.Kind + ":" + Slug(c.Addresses[0]);
            else if (!string.IsNullOrWhiteSpace(c.Caption)) basis = CtrlPrefix + c.Kind + ":" + Slug(c.Caption);
            else basis = CtrlPrefix + c.Kind + ":" + c.Index;
            string key = basis;
            if (seen.TryGetValue(basis, out int n)) { n++; seen[basis] = n; key = basis + "#" + n; }
            else seen[basis] = 1;
            keys.Add(key);
        }
        return keys;
    }

    public static string GroupKey(string group) => GroupPrefix + group.Trim();

    /// <summary>Position for an item that has no saved position yet (added after the layout was saved): below every placed
    /// item, at the left margin, so it never lands on top of another item at (0, 0).</summary>
    public static (double X, double Y) PlaceMissing(IEnumerable<(double X, double Y, double W, double H)> placed, double left, double gap, int gridSize)
    {
        double bottom = double.NaN;
        foreach (var p in placed) bottom = double.IsNaN(bottom) ? p.Y + p.H : Math.Max(bottom, p.Y + p.H);
        if (double.IsNaN(bottom)) return (SnapToGrid(left, gridSize), SnapToGrid(left, gridSize));
        return (SnapToGrid(left, gridSize), SnapToGrid(bottom + gap, gridSize));
    }

    /// <summary>Write only operatorStation.layout into the sim JSON text, keeping every other field and its order.
    /// A null layout removes the key. Returns indented JSON.</summary>
    public static string PatchLayoutJson(string json, SimOperatorLayout? layout)
    {
        var root = JsonNode.Parse(json, documentOptions: new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true }) as JsonObject
            ?? throw new InvalidDataException("the sim JSON is not an object");
        if (root["operatorStation"] is not JsonObject st)
        {
            st = new JsonObject { ["title"] = "Operator Station", ["items"] = new JsonArray() };
            root["operatorStation"] = st;
        }
        if (layout is null) st.Remove("layout");
        else st["layout"] = JsonSerializer.SerializeToNode(layout, SimJson.Options);
        return root.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
    }

    /// <summary>Save the layout into a sim file on disk: the sim.json entry of an S5BIN .s5s (all other entries kept),
    /// or a .sim.json / legacy plaintext .s5s. Atomic write. Only the layout changes.</summary>
    public static void SaveLayoutToFile(string path, SimOperatorLayout? layout)
    {
        if (!SimJson.IsSimName(path)) throw new ArgumentException("a sim file name ends in .s5s or .sim.json", nameof(path));
        if (S5Bin.RefuseWrite(path) is string refused) throw new InvalidOperationException(refused);
        if (path.EndsWith(".s5s", StringComparison.OrdinalIgnoreCase) && S5Bin.HasMagic(path))
        {
            var p = S5Bin.Read(path, S5Kind.Sim);
            var entries = new List<(string, byte[])>();
            bool found = false;
            foreach (var f in p.Files)
            {
                if (string.Equals(f.Name, SimJson.S5SimEntry, StringComparison.Ordinal))
                {
                    found = true;
                    string text = Encoding.UTF8.GetString(f.Content);
                    if (text.Length > 0 && text[0] == '\uFEFF') text = text[1..];
                    entries.Add((f.Name, Encoding.UTF8.GetBytes(PatchLayoutJson(text, layout) + "\n")));
                }
                else entries.Add((f.Name, f.Content));
            }
            if (!found) throw new InvalidDataException(Path.GetFileName(path) + ": the Machine Sim file has no sim.json entry.");
            S5Bin.Write(path, S5Kind.Sim, entries);
            return;
        }
        string cur = Encoding.UTF8.GetString(File.ReadAllBytes(path));
        if (cur.Length > 0 && cur[0] == '\uFEFF') cur = cur[1..];
        var bytes = Encoding.UTF8.GetBytes(PatchLayoutJson(cur, layout) + "\n");
        string tmp = path + ".tmp";
        using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            fs.Write(bytes);
            fs.Flush(flushToDisk: true);
        }
        File.Move(tmp, path, overwrite: true);
    }

    /// <summary>The companion file beside a sim file: NAME.sim.json beside NAME.s5s, or NAME.s5s beside NAME.sim.json. Null when none.</summary>
    public static string? Companion(string path)
    {
        string dir = Path.GetDirectoryName(Path.GetFullPath(path)) ?? ".";
        string name = Path.GetFileName(path);
        string? other = name.EndsWith(".sim.json", StringComparison.OrdinalIgnoreCase) ? name[..^9] + ".s5s"
            : name.EndsWith(".s5s", StringComparison.OrdinalIgnoreCase) ? name[..^4] + ".sim.json" : null;
        if (other is null) return null;
        string full = Path.Combine(dir, other);
        if (File.Exists(full)) return full;
        // case-insensitive match
        try { return Directory.EnumerateFiles(dir).FirstOrDefault(f => string.Equals(Path.GetFileName(f), other, StringComparison.OrdinalIgnoreCase)); }
        catch (IOException) { return null; }
    }
}
