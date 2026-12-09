// Copyright (c) Bartlow Enterprises Ltd. All rights reserved.
// Machine Sim has its own icon, used for the Launcher tile, the Inno Setup shortcut and the .deb desktop entry. Source and file checks only.
using Studio500.Core.Studio;

namespace Studio500.Ladder.Verify;

public static class MachineSimIconChecks
{
    public static void Run(Action<string, bool, string> check, Action<string> info, string? repoRoot)
    {
        void C(string l, bool c, string d = "") => check(l, c, d);
        if (repoRoot is null) { info("- SKIP: Machine Sim icon checks need the repository root. Not passed."); return; }
        string P(params string[] p) => Path.Combine([repoRoot, .. p]);
        string ico = P("dev", "installer", "icons", "studio500-machine-sim.ico");
        C("Machine Sim icon: studio500-machine-sim.ico exists", File.Exists(ico) && new FileInfo(ico).Length > 1000);
        if (File.Exists(ico))
        {
            var b = File.ReadAllBytes(ico);
            int n = b[4] | (b[5] << 8);
            var sizes = Enumerable.Range(0, n).Select(i => b[6 + i * 16] == 0 ? 256 : b[6 + i * 16]).ToHashSet();
            C("Machine Sim icon: the .ico holds 16, 32, 48 and 256 px frames", sizes.IsSupersetOf([16, 32, 48, 256]), string.Join(",", sizes.OrderBy(x => x)));
            C("Machine Sim icon: it is not the Logic icon (different bytes)",
                !File.ReadAllBytes(P("src", "Studio500.Desktop", "Assets", "studio500.ico")).AsSpan().SequenceEqual(b));
        }
        string tile = P("src", "Studio500.Launcher", "Assets", "studio500-sim-32.png");
        string logicTile = P("src", "Studio500.Launcher", "Assets", "studio500-logic-32.png");
        C("Machine Sim icon: the Launcher tile image (studio500-sim-32.png, key \"sim\") exists, is a PNG and differs from the Logic tile",
            File.Exists(tile) && File.ReadAllBytes(tile).Take(4).SequenceEqual(new byte[] { 0x89, 0x50, 0x4E, 0x47 }) && !File.ReadAllBytes(tile).AsSpan().SequenceEqual(File.ReadAllBytes(logicTile)));
        string iss = File.ReadAllText(P("dev", "installer", "windows", "studio500.iss"));
        C("Machine Sim icon: the Inno script installs the icon and the Machine Sim shortcut uses it",
            iss.Contains("studio500-machine-sim.ico\"; DestDir: \"{app}\\icons\"", StringComparison.Ordinal)
            && iss.Split('\n').Any(l => l.Contains("Studio 500 Machine Sim", StringComparison.Ordinal) && l.Contains("IconFilename: \"{app}\\icons\\studio500-machine-sim.ico\"", StringComparison.Ordinal)));
        string deb = File.ReadAllText(P("dev", "installer", "linux", "deb", "build-deb.sh"));
        C("Machine Sim icon: the .deb builds its hicolor icons for machine-sim from the Machine Sim .ico, not the Logic one",
            deb.Contains("'machine-sim': 'dev/installer/icons/studio500-machine-sim.ico'", StringComparison.Ordinal));
        string desk = File.ReadAllText(P("dev", "installer", "linux", "deb", "desktop", "studio500-machine-sim.desktop"));
        C("Machine Sim icon: the .deb desktop entry names Icon=studio500-machine-sim", desk.Contains("Icon=studio500-machine-sim", StringComparison.Ordinal));
        string csproj = File.ReadAllText(P("src", "Studio500.Launcher", "Studio500.Launcher.csproj"));
        C("Machine Sim icon: the Launcher tile image is an Avalonia resource", csproj.Contains("Assets\\studio500-sim-32.png", StringComparison.Ordinal));
    }
}
