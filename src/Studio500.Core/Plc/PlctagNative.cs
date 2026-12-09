// Copyright (c) Bartlow Enterprises. All rights reserved.
// Native libplctag library handling (Mint crash 11/24 9:53 AM and 11/23 10:06 PM).
//
// Root cause: libplctag.NativeImport 1.1.0 defaults plctag.ForceExtractLibrary to true, so every process that makes
// its first libplctag call (Studio500.Server logs "libplctag native core" at startup) rewrites libplctag.so in its own
// bin folder. The rewrite is in place (same inode, checked on the box 11/24 10:08), so a second Studio500.Server started
// from the same folder overwrote the pages of the .so that the first, running server had mapped, and the first one
// died with SIGSEGV in a .NET TP Worker thread (journalctl: pid 79940 at 09:53:41, then 80417 and 80391).
//
// Fix: never let libplctag rewrite the file. A module initializer turns ForceExtractLibrary off as soon as
// Studio500.Core loads. Prepare() then puts the embedded library in place only when it is missing or different, by
// writing a temp file and renaming it over the old one: a rename gives a new inode, so a running process keeps the
// old mapping untouched.
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Studio500.Core.Plc;

public static class PlctagNative
{
    [ModuleInitializer]
    internal static void TurnOffForcedExtract()
    {
        // No file I/O here: only stop libplctag.NativeImport from rewriting the library in place.
        try { libplctag.NativeImport.plctag.ForceExtractLibrary = false; } catch { }
    }

    static readonly object Gate = new();
    static string? _status;

    /// <summary>Embedded resource and file name for this OS and CPU, or null when libplctag.NativeImport has none.</summary>
    public static (string Resource, string FileName)? LibraryFor(OSPlatform? os = null, Architecture? arch = null)
    {
        var a = arch ?? RuntimeInformation.ProcessArchitecture;
        string? cpu = a switch { Architecture.X64 => "x64", Architecture.X86 => "x86", Architecture.Arm64 => "ARM64", Architecture.Arm => "ARM", _ => null };
        if (cpu is null) return null;
        bool Is(OSPlatform p) => os is { } o ? o == p : RuntimeInformation.IsOSPlatform(p);
        if (Is(OSPlatform.Linux)) return ($"libplctag.NativeImport.runtime.linux_{cpu}.libplctag.so", "libplctag.so");
        if (Is(OSPlatform.Windows)) return ($"libplctag.NativeImport.runtime.win_{cpu}.plctag.dll", "plctag.dll");
        if (Is(OSPlatform.OSX)) return ($"libplctag.NativeImport.runtime.osx_{cpu}.libplctag.dylib", "libplctag.dylib");
        return null;
    }

    /// <summary>Once per process: make sure the native library in the app folder matches the embedded one, without
    /// ever writing over a file another process may have mapped. Returns what it did (for the startup log).</summary>
    public static string Prepare()
    {
        lock (Gate) return _status ??= Prepare(AppContext.BaseDirectory);
    }

    /// <summary>Testable core of Prepare: "present", "installed" or "replaced (rename)", or a reason it did nothing.</summary>
    public static string Prepare(string directory, (string Resource, string FileName)? lib = null)
    {
        TurnOffForcedExtract();
        var l = lib ?? LibraryFor();
        if (l is null) return "no embedded libplctag for this platform; using whatever the loader finds";
        var asm = typeof(libplctag.NativeImport.plctag).Assembly;
        using var res = asm.GetManifestResourceStream(l.Value.Resource);
        if (res is null) return $"embedded resource {l.Value.Resource} not found";
        byte[] want = new byte[res.Length];
        res.ReadExactly(want);
        string target = Path.Combine(directory, l.Value.FileName);
        bool exists = File.Exists(target);
        if (exists)
        {
            try { if (File.ReadAllBytes(target).AsSpan().SequenceEqual(want)) return "present"; }
            catch (IOException) { return "present (in use, not read)"; }
        }
        string tmp = target + "." + Environment.ProcessId + ".tmp";
        try
        {
            File.WriteAllBytes(tmp, want);
            File.Move(tmp, target, overwrite: true); // rename(2): new inode, running mappings keep the old one
            return exists ? "replaced (rename)" : "installed";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            try { File.Delete(tmp); } catch { }
            return "left as is (" + ex.Message + ")";
        }
    }
}
