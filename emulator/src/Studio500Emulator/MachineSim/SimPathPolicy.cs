namespace Studio500Emulator.MachineSim;

/// <summary>
/// /sim/load path rule (spec section 7.6): the file must be in the project folder, or be an absolute
/// path under the user home ending in .sim.json. Anything else is refused.
/// Emulator 1.1.4: a Studio 500 Machine Sim file (.s5s, S5BIN v1 kind 2) is accepted under the same folder rules;
/// SimRuntime authenticates it and loads its sim.json from a run cache outside the Projects folder.
/// Host reading: .sim.json is required in both cases (file schema name, spec section 6), the path is
/// normalized, and symlinks are resolved so a link cannot point outside the allowed roots.
/// </summary>
public sealed class SimPathPolicy
{
    public const string Extension = ".sim.json";
    public const string NativeExtension = ".s5s";

    public static bool IsNative(string path) => path.EndsWith(NativeExtension, StringComparison.OrdinalIgnoreCase);
    static bool Accepted(string path) => path.EndsWith(Extension, StringComparison.OrdinalIgnoreCase) || IsNative(path);
    public const long MaxBytes = 4 * 1024 * 1024;

    public string? ProjectFolder { get; }
    public string? HomeFolder { get; }

    public SimPathPolicy(string? projectFolder, string? homeFolder)
    {
        ProjectFolder = Norm(projectFolder);
        HomeFolder = Norm(homeFolder);
    }

    public static SimPathPolicy ForCurrentUser(string? projectFolder)
        => new(projectFolder, Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));

    /// <summary>Returns the resolved full path, or throws InvalidDataException with the reason.</summary>
    public string Check(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) throw new InvalidDataException("path is required");
        if (path.IndexOf('\0') >= 0) throw new InvalidDataException("path refused: contains NUL");
        string full;
        bool relative = !Path.IsPathRooted(path);
        if (relative)
        {
            if (ProjectFolder is null) throw new InvalidDataException("path refused: relative path and no project folder");
            full = Path.GetFullPath(Path.Combine(ProjectFolder, path));
        }
        else full = Path.GetFullPath(path);

        if (!Accepted(full))
            throw new InvalidDataException("path refused: must end in " + Extension + " or " + NativeExtension);
        if (!Allowed(full, relative))
            throw new InvalidDataException("path refused: must be in the project folder" + (ProjectFolder is null ? "" : " (" + ProjectFolder + ")") + " or under the user home" + (HomeFolder is null ? "" : " (" + HomeFolder + ")"));
        var fi = new FileInfo(full);
        if (!fi.Exists) throw new InvalidDataException("file not found: " + full);
        string real = full;
        if (fi.LinkTarget is not null)
        {
            var target = fi.ResolveLinkTarget(returnFinalTarget: true) ?? throw new InvalidDataException("path refused: broken link");
            real = Path.GetFullPath(target.FullName);
            if (!Allowed(real, relative) || !Accepted(real))
                throw new InvalidDataException("path refused: link target is outside the allowed folders");
            fi = new FileInfo(real);
        }
        // A parent folder that is a link could still escape; compare the real directory too.
        string? realDir = RealDirectory(Path.GetDirectoryName(real));
        if (realDir is not null && !Allowed(Path.Combine(realDir, Path.GetFileName(real)), relative))
            throw new InvalidDataException("path refused: folder link points outside the allowed folders");
        if (fi.Length > MaxBytes) throw new InvalidDataException($"file too large ({fi.Length} bytes, limit {MaxBytes})");
        return real;
    }

    private bool Allowed(string full, bool relativeRequest)
    {
        if (ProjectFolder is not null && Under(full, ProjectFolder)) return true;
        if (!relativeRequest && HomeFolder is not null && Under(full, HomeFolder)) return true;
        return false;
    }

    private static string? RealDirectory(string? dir)
    {
        if (dir is null) return null;
        try
        {
            var parts = new Stack<string>();
            var d = new DirectoryInfo(dir);
            // Resolve the deepest existing link in the chain by walking up.
            while (d is not null)
            {
                if (d.LinkTarget is not null)
                {
                    var t = d.ResolveLinkTarget(true);
                    if (t is null) return null;
                    string rebuilt = t.FullName;
                    foreach (var p in parts) rebuilt = Path.Combine(rebuilt, p);
                    return RealDirectory(rebuilt) ?? rebuilt;
                }
                parts.Push(d.Name);
                d = d.Parent;
            }
            return dir;
        }
        catch (IOException) { return null; }
    }

    private static bool Under(string full, string root)
    {
        var cmp = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        string r = root.EndsWith(Path.DirectorySeparatorChar) ? root : root + Path.DirectorySeparatorChar;
        return full.StartsWith(r, cmp);
    }

    private static string? Norm(string? folder)
    {
        if (string.IsNullOrWhiteSpace(folder)) return null;
        string f = Path.GetFullPath(folder);
        if (Directory.Exists(f))
        {
            var di = new DirectoryInfo(f);
            if (di.LinkTarget is not null && di.ResolveLinkTarget(true) is { } t) f = t.FullName;
        }
        return f.TrimEnd(Path.DirectorySeparatorChar);
    }
}
