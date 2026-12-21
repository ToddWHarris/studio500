// Copyright (c) Bartlow Enterprises Ltd. All rights reserved.
// Logic 1.8.0 / Launcher 1.2.0 / Emulator 1.2.0 / Server 1.1.0: Siemens TIA Portal V15.1 palette.
using System.Linq;

namespace Studio500.Ladder.Verify;

static class TiaThemeChecks
{
    public static void Run(Action<string, bool, string?> C3, Action<string> Info, string? repoRoot)
    {
        void C(string l, bool c, string? d = "") => C3(l, c, d);
        var root = repoRoot ?? "";
        string Src(string rel)
        {
            var p = Path.Combine(root, "src", rel);
            return File.Exists(p) ? File.ReadAllText(p) : "";
        }

        Info("Logic 1.8.0 / Launcher 1.2.0 / Emulator 1.2.0 / Server 1.1.0: Siemens TIA Portal V15.1 dark palette");

        C("LogicRevision.Version is 1.8.0 or later", PunchListChecks.VersionAtLeast(Src("Studio500.Desktop/LogicRevision.cs"), "1.8.0"));
        C("LauncherRevision.Version is 1.2.0 or later", PunchListChecks.VersionAtLeast(Src("Studio500.Launcher/LauncherRevision.cs"), "1.2.0"));
        C("ServerRevision.Version is 1.1.0 or later", PunchListChecks.VersionAtLeast(Src("Studio500.Server/ServerRevision.cs"), "1.1.0"));

        var ui = Src("Studio500.Desktop/StudioUi.cs");
        string[] tokens =
        {
            "#1B2030", "#282F47", "#3C4561", "#FF8000", "#325996", "#F0F2F7", "#B8C2D8", "#4A5578"
        };
        C("Desktop StudioUi defines all eight TIA Portal V15.1 palette tokens",
            tokens.All(h => ui.Contains("Color.Parse(\"" + h + "\")", StringComparison.Ordinal)),
            string.Join(" ", tokens.Where(h => !ui.Contains("Color.Parse(\"" + h + "\")", StringComparison.Ordinal))));
        C("Dark chrome uses TiaNavy / TiaNavyMid / TiaSlate (no bright #0D326A on dark surfaces)",
            ui.Contains("public static Color Region => IsDark ? TiaNavy", StringComparison.Ordinal)
            && ui.Contains("public static Color StatusBg => IsDark ? TiaNavyMid", StringComparison.Ordinal)
            && ui.Contains("public static Color Card => IsDark ? TiaSlate", StringComparison.Ordinal)
            && ui.Contains("public static Color TitleBar => IsDark ? TiaNavy", StringComparison.Ordinal)
            && ui.Contains("Accent = TiaOrange", StringComparison.Ordinal)
            && ui.Contains("RegionColor = TiaNavy", StringComparison.Ordinal));
        C("Dark text, muted text, and borders use TiaText / TiaMuted / TiaLine",
            ui.Contains("public static Color Text => IsDark ? TiaText", StringComparison.Ordinal)
            && ui.Contains("public static Color Muted => IsDark ? TiaMuted", StringComparison.Ordinal)
            && ui.Contains("public static Color Line => IsDark ? TiaLine", StringComparison.Ordinal));
        C("Ladder canvas is TiaCanvas (darker than chrome, not pure black) and rails use TiaText in dark",
            ui.Contains("TiaCanvas = Color.Parse(\"#161A26\")", StringComparison.Ordinal)
            && ui.Contains("public static Color Canvas => IsDark ? TiaCanvas", StringComparison.Ordinal)
            && ui.Contains("public static Color Rail => IsDark ? TiaText", StringComparison.Ordinal));
        C("Selected tree/list rows use TreeSel (TiaSlate) and a TIA orange indicator bar, not Accent fill",
            ui.Contains("SharedSelBg.Color = TreeSel", StringComparison.Ordinal)
            && ui.Contains("SharedAccent.Color = Accent", StringComparison.Ordinal)
            && ui.Contains("new Thickness(3, 0, 0, 0)", StringComparison.Ordinal));
        C("Ladder selection outline is TIA orange in dark and black in light (high contrast)",
            Src("Studio500.Desktop/LadderView.cs").Contains("StudioUi.IsDark ? StudioUi.AccentBrush : Brushes.Black", StringComparison.Ordinal));
        C("Splash windows use TiaNavy, not the old bright #0A274F chrome",
            Src("Studio500.Desktop/SplashWindow.cs").Contains("StudioUi.TiaNavy", StringComparison.Ordinal)
            && Src("Studio500.Launcher/SplashWindow.cs").Contains("StudioUi.TiaNavy", StringComparison.Ordinal)
            && !Src("Studio500.Desktop/SplashWindow.cs").Contains("#0A274F", StringComparison.Ordinal)
            && !Src("Studio500.Launcher/SplashWindow.cs").Contains("#0A274F", StringComparison.Ordinal));
        C("StartHeadlessServer starts a fresh session log so the status window does not tail a leftover bench log",
            Src("Studio500.Core/Studio/ServerTraySupport.cs").Contains("File.WriteAllText(log, \"\")", StringComparison.Ordinal)
            && Src("Studio500.Core/Studio/ServerTraySupport.cs").Contains("var log = RedirectLogPath();", StringComparison.Ordinal));

        // Emulator tokens. Next to the repo: bench/emulator. Installed: ~/Bartlow/Tools/Studio500Emulator
        // (source tree, or the live publish-linux binaries when the source tree is absent).
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var emuRoots = new List<string>
        {
            Path.Combine(root, "..", "bench", "emulator"),
            Path.Combine(root, "..", "..", "bench", "emulator"),
            VerifyPaths.Bench + "/emulator",
            Path.Combine(root, "..", "Tools", "Studio500Emulator"),
        };
        if (!string.IsNullOrEmpty(home)) emuRoots.Add(Path.Combine(home, "Bartlow", "Tools", "Studio500Emulator"));
        string? emuUi = null, emuUiPath = null, emuRev = null;
        foreach (var r in emuRoots)
        {
            var p = Path.GetFullPath(Path.Combine(r, "src", "Studio500Emulator.Ui", "StudioUi.cs"));
            if (!File.Exists(p)) continue;
            emuUi = File.ReadAllText(p); emuUiPath = p;
            var rp = Path.GetFullPath(Path.Combine(r, "src", "Studio500Emulator", "EmulatorRevision.cs"));
            if (File.Exists(rp)) emuRev = File.ReadAllText(rp);
            break;
        }
        if (emuUi is not null)
        {
            Info("- Emulator source: " + emuUiPath);
            C("Emulator 1.2.0 StudioUi defines the same TIA Portal V15.1 palette tokens",
                tokens.All(h => emuUi.Contains("Color.Parse(\"" + h + "\")", StringComparison.Ordinal))
                && emuUi.Contains("Accent = TiaOrange", StringComparison.Ordinal)
                && emuUi.Contains("RegionColor = TiaNavy", StringComparison.Ordinal));
            C("EmulatorRevision.Version is 1.2.0",
                emuRev is not null && PunchListChecks.VersionAtLeast(emuRev, "1.2.0"),
                emuRev is null ? "emulator revision file not found" : "");
        }
        else
        {
            // No source tree: check the published Studio500Emulator.Ui.dll (string literals are UTF-16 in the #US heap).
            string? dll = emuRoots.Select(r => Path.GetFullPath(Path.Combine(r, "publish-linux", "Studio500Emulator.Ui.dll")))
                .FirstOrDefault(File.Exists);
            if (dll is null)
                Info("- SKIP: Emulator StudioUi TIA tokens: emulator tree not found (looked in bench/emulator and Bartlow/Tools/Studio500Emulator)");
            else
            {
                Info("- Emulator binary: " + dll);
                var bytes = File.ReadAllBytes(dll);
                bool Has(string h)
                {
                    var u = System.Text.Encoding.Unicode.GetBytes(h);
                    return bytes.AsSpan().IndexOf(u) >= 0 || bytes.AsSpan().IndexOf(System.Text.Encoding.ASCII.GetBytes(h)) >= 0;
                }
                C("Emulator publish-linux Studio500Emulator.Ui.dll contains all eight TIA Portal V15.1 palette tokens",
                    tokens.All(Has), string.Join(" ", tokens.Where(h => !Has(h))));
            }
        }
    }
}
