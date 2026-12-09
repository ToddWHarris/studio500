// Copyright (c) Bartlow Enterprises Ltd. All rights reserved.
// 0.3.12.3: File > Recent in the View Designer. Newest first, at most 10, one entry per full path (.s5v only).
// Stored as JSON in ~/.local/state/studio500/view-recent.json (STUDIO500_VIEW_RECENT overrides the file; a null
// path keeps the list in memory only, which the render tests and captures use). I/O errors are swallowed.
using System.Text;
using System.Text.Json;

namespace Studio500.View.Comms;

public sealed class RecentProjects
{
    public const int Max = 10;
    public const string PathEnv = "STUDIO500_VIEW_RECENT";

    readonly List<string> _items = new();
    public string? FilePath { get; }
    public IReadOnlyList<string> Items => _items;
    public event Action? Changed;

    public static string DefaultPath()
    {
        var o = Environment.GetEnvironmentVariable(PathEnv);
        if (!string.IsNullOrWhiteSpace(o)) return o;
        if (OperatingSystem.IsWindows())
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "studio500", "view-recent.json");
        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "state", "studio500", "view-recent.json");
    }

    public RecentProjects(string? filePath)
    {
        FilePath = filePath;
        Load();
    }

    static string Norm(string p) { try { return Path.GetFullPath(p); } catch { return p; } }
    static bool IsS5v(string p) => p.EndsWith(".s5v", StringComparison.OrdinalIgnoreCase);

    void Load()
    {
        _items.Clear();
        if (FilePath is null || !File.Exists(FilePath)) return;
        try
        {
            using var d = JsonDocument.Parse(File.ReadAllText(FilePath));
            if (d.RootElement.ValueKind == JsonValueKind.Object && d.RootElement.TryGetProperty("recent", out var arr) && arr.ValueKind == JsonValueKind.Array)
                foreach (var e in arr.EnumerateArray())
                    if (e.ValueKind == JsonValueKind.String && e.GetString() is { Length: > 0 } s && IsS5v(s))
                    {
                        var n = Norm(s);
                        if (!_items.Contains(n) && _items.Count < Max) _items.Add(n);
                    }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { _items.Clear(); }
    }

    void Persist()
    {
        Changed?.Invoke();
        if (FilePath is null) return;
        var tmp = FilePath + ".tmp";
        try
        {
            var dir = Path.GetDirectoryName(FilePath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            using (var ms = new MemoryStream())
            {
                using (var w = new Utf8JsonWriter(ms, new JsonWriterOptions { Indented = true }))
                {
                    w.WriteStartObject();
                    w.WriteNumber("version", 1);
                    w.WriteStartArray("recent");
                    foreach (var i in _items) w.WriteStringValue(i);
                    w.WriteEndArray();
                    w.WriteEndObject();
                }
                File.WriteAllBytes(tmp, ms.ToArray());
            }
            File.Move(tmp, FilePath, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
        {
            try { if (File.Exists(tmp)) File.Delete(tmp); } catch { /* ignore */ }
        }
    }

    /// <summary>Opened or saved: moves (or adds) the .s5v to the top. Other files are ignored.</summary>
    public void Add(string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || !IsS5v(path)) return;
        var n = Norm(path);
        if (_items.Count > 0 && _items[0] == n) return;
        _items.Remove(n);
        _items.Insert(0, n);
        if (_items.Count > Max) _items.RemoveRange(Max, _items.Count - Max);
        Persist();
    }

    public bool Remove(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return false;
        if (!_items.Remove(Norm(path))) return false;
        Persist();
        return true;
    }

    /// <summary>Manage Project > Rename: the entry keeps its place under the new path.</summary>
    public void Rename(string? oldPath, string? newPath)
    {
        if (string.IsNullOrWhiteSpace(oldPath) || string.IsNullOrWhiteSpace(newPath)) return;
        var o = Norm(oldPath); var n = Norm(newPath);
        var i = _items.IndexOf(o);
        if (i < 0) return;
        _items.Remove(n);
        i = _items.IndexOf(o);
        if (IsS5v(n)) _items[i] = n; else _items.RemoveAt(i);
        Persist();
    }

    public void Clear()
    {
        if (_items.Count == 0) return;
        _items.Clear();
        Persist();
    }

    /// <summary>Menu label: "Line1.s5v   (.../Line1 Station 10/View)"; the full path goes in the tooltip.</summary>
    public static string Label(string path)
    {
        var dir = Path.GetDirectoryName(path) ?? "";
        var parent = Path.GetFileName(Path.GetDirectoryName(dir) ?? "");
        var last = Path.GetFileName(dir);
        var shortDir = string.IsNullOrEmpty(parent) ? dir : ".../" + parent + "/" + last;
        return Path.GetFileName(path) + "   (" + shortDir + ")";
    }
}
