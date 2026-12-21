using Studio500.Core.Studio;
using Studio500.IO;

namespace Studio500Emulator.MachineSim;

/// <summary>
/// Emulator 1.1.4 (spec studio500-container-and-layout-spec.md 5.2 and rule 9): /sim/load of a
/// Studio 500 Machine Sim file (.s5s, S5BIN v1 kind 2). The file is authenticated (AES-256-GCM) by the shared S5Bin
/// reader in Studio500; its sim.json entry is written to the run cache ($XDG_CACHE_HOME or ~/.cache/studio500/run/emu-s5s,
/// Windows %LOCALAPPDATA%\Studio500\run\emu-s5s) as STEM.sim.json. Plaintext never lands in the Projects folder.
/// </summary>
public static class S5sRunCache
{
    public static string Extract(string s5sPath, string? cacheRoot = null)
    {
        var full = Path.GetFullPath(s5sPath);
        var pay = S5Bin.Read(full, S5Kind.Sim);
        var json = pay.Get("sim.json") ?? throw new InvalidDataException("the Machine Sim file has no sim.json entry");
        var key = LogicProjectArchive.Sha256(System.Text.Encoding.UTF8.GetBytes(full))[..10];
        var dir = Path.Combine(cacheRoot ?? LogicProjectArchive.RunCacheRoot(), "emu-s5s", key);
        Directory.CreateDirectory(dir);
        var name = Path.GetFileName(full);
        var stem = name[..^SimPathPolicy.NativeExtension.Length];
        var dest = Path.Combine(dir, stem + SimPathPolicy.Extension);
        var tmp = dest + ".tmp";
        File.WriteAllBytes(tmp, json);
        File.Move(tmp, dest, overwrite: true);
        return dest;
    }
}
