// Copyright (c) Bartlow Enterprises Ltd. All rights reserved.
// "Add Reference Manual" (Dec 2026): a person attaches their own PDF to the help. This store remembers the PATH and a title
// only. It never copies, uploads, moves, edits or deletes the PDF, and nothing here bundles a manual. Remove forgets the
// entry; the file stays where it is. The list lives in the user's config folder (~/.config/studio500/manuals.json on Linux,
// %APPDATA%\Studio500\manuals.json on Windows) and is shared by the Launcher and Logic.
using System.Diagnostics;
using System.Text.Json;

namespace Studio500.Core.Studio;

public sealed class UserManual
{
    public string Title { get; set; } = "";
    public string Path { get; set; } = "";
    public DateTimeOffset AddedUtc { get; set; }
}

public sealed class UserManualFile
{
    public int Version { get; set; } = 1;
    public List<UserManual> Manuals { get; set; } = [];
}

public static class UserManuals
{
    /// <summary>Override for tests and screenshots.</summary>
    public static string? PathOverride { get; set; }

    public static string FilePath =>
        PathOverride
        ?? Environment.GetEnvironmentVariable("STUDIO500_MANUALS_FILE")
        ?? System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData, Environment.SpecialFolderOption.DoNotVerify), OperatingSystem.IsWindows() ? "Studio500" : "studio500", "manuals.json");

    static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    public static IReadOnlyList<UserManual> Load()
    {
        try
        {
            if (!File.Exists(FilePath)) return [];
            var f = JsonSerializer.Deserialize<UserManualFile>(File.ReadAllText(FilePath));
            return f?.Manuals.Where(m => !string.IsNullOrWhiteSpace(m.Path)).ToList() ?? [];
        }
        catch { return []; }
    }

    static void Save(IEnumerable<UserManual> items)
    {
        var file = FilePath;
        var dir = System.IO.Path.GetDirectoryName(file);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        var tmp = file + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(new UserManualFile { Manuals = items.ToList() }, Json));
        File.Move(tmp, file, true);
    }

    /// <summary>A readable title from a file name: "1766-um001_-en-p.pdf" becomes "1766-um001 -en-p".</summary>
    public static string TitleFromFile(string path)
    {
        var n = System.IO.Path.GetFileNameWithoutExtension(path).Replace('_', ' ').Trim();
        return n.Length == 0 ? System.IO.Path.GetFileName(path) : n;
    }

    /// <summary>True when the file starts with the PDF signature. Reads 5 bytes only.</summary>
    public static bool LooksLikePdf(string path)
    {
        try
        {
            using var fs = File.OpenRead(path);
            var b = new byte[5];
            return fs.Read(b, 0, 5) == 5 && b[0] == (byte)'%' && b[1] == (byte)'P' && b[2] == (byte)'D' && b[3] == (byte)'F' && b[4] == (byte)'-';
        }
        catch { return false; }
    }

    /// <summary>Add one PDF by path. Returns null on success, else a plain-language reason. A repeat of the same file is
    /// not an error (it is already there).</summary>
    public static string? Add(string path, string? title = null)
    {
        if (string.IsNullOrWhiteSpace(path)) return "Choose a PDF file.";
        string full;
        try { full = System.IO.Path.GetFullPath(path); } catch { return "That is not a valid file path."; }
        if (!File.Exists(full)) return "That file was not found.";
        if (!full.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase) || !LooksLikePdf(full))
            return "That does not look like a PDF. Choose a manual saved as a .pdf file.";
        var items = Load().ToList();
        var cmp = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        if (items.Any(m => string.Equals(m.Path, full, cmp))) return null;
        items.Add(new UserManual { Path = full, Title = string.IsNullOrWhiteSpace(title) ? TitleFromFile(full) : title.Trim(), AddedUtc = DateTimeOffset.UtcNow });
        try { Save(items); }
        catch (Exception ex) { return "Could not save the manual list: " + ex.Message; }
        return null;
    }

    /// <summary>Forget one manual. The PDF itself is never touched.</summary>
    public static bool Remove(string path)
    {
        var items = Load().ToList();
        var cmp = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        int n = items.RemoveAll(m => string.Equals(m.Path, path, cmp));
        if (n == 0) return false;
        try { Save(items); } catch { return false; }
        return true;
    }

    /// <summary>Open a PDF in the computer's own viewer. Returns null on success, else a plain-language reason.</summary>
    public static string? Open(string path)
    {
        try
        {
            if (!File.Exists(path)) return "That file is no longer there. Remove it from the list, or put it back where it was.";
            if (OperatingSystem.IsWindows())
            {
                Process.Start(new ProcessStartInfo { FileName = path, UseShellExecute = true });
                return null;
            }
            string? opener = null;
            foreach (var name in new[] { "xdg-open", "gio" })
            {
                foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(System.IO.Path.PathSeparator))
                {
                    if (string.IsNullOrWhiteSpace(dir)) continue;
                    var p = System.IO.Path.Combine(dir, name);
                    if (File.Exists(p)) { opener = p; break; }
                }
                if (opener is not null) break;
            }
            if (opener is null) return "No PDF viewer command (xdg-open) was found. The file is: " + path;
            var psi = new ProcessStartInfo { FileName = opener, UseShellExecute = false };
            if (System.IO.Path.GetFileName(opener) == "gio") psi.ArgumentList.Add("open");
            psi.ArgumentList.Add(path);
            Process.Start(psi);
            return null;
        }
        catch (Exception ex) { return ex.Message; }
    }
}
