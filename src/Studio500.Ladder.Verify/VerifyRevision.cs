// Copyright (c) Bartlow Enterprises Ltd. All rights reserved.
// Independent Verify revision (an internal development tool, not a Studio 500 product). Does not follow the suite Version or other components.

using Studio500.Core;

namespace Studio500.Ladder.Verify;

/// <summary>
/// Version and build date for Verify only. Verify is an internal development tool, so it carries no Studio 500 branding (Dec 2026).
/// Verify is a command-line tool with no window. Bump <see cref="Version"/> here when Verify changes.
/// See src/docs/version-bump.md and src/docs/studio-500-verify.md.
/// </summary>
public static class VerifyRevision
{
    public const string Version = "1.4.5";

    public static string BuildDate =>
        StudioProduct.ReadBuildDate(typeof(VerifyRevision).Assembly);

    public static string VersionText() =>
        "Verify (internal development tool)\n" +
        "Version " + Version + "    Built " + BuildDate + "\n" +
        StudioProduct.Company;

    public static string HelpText() =>
        VersionText() + "\n\n" +
        "Verify is an internal development tool and a command-line program with no window. It reads program files only and writes a report into --out. No network and no PLC contact (except --emu-writes, which is loopback 127.0.0.1 only and never 192.0.2.250).\n\n" +
        "Usage:\n" +
        "  Studio500.Ladder.Verify --version\n" +
        "  Studio500.Ladder.Verify --help\n" +
        "  Studio500.Ladder.Verify --rev0 <dir with BENCH_R0*.SLC/.EAS/_RUNGS.txt> --image <upload dir> [--image <dir>]\n" +
        "      [--pv <PV_ML1200dh.SLC>] [--r2-compiler <COMPILER_ObjectData.bin>] [--r2-rss <BENCH_R0_ONLINETEST_r2.RSS>]\n" +
        "      [--dl-base <upload dir>]... [--capture-i <reassembled capture i dir> --capture-i-base <upload dir>] [--out <report dir>]\n" +
        "      [--rung-image <upload-style dir>]...\n" +
        "      [--layout-image <rss-r4-lad4 / rss-r4-n9>]...\n" +
        "  Studio500.Ladder.Verify --emu-writes [--out <report dir>]\n" +
        "  Studio500.Ladder.Verify --bench-1400 [--out <report dir>]\n\n" +
        "Exit code 0 when every check passes. The usual launcher is run/run-verify.sh.\n" +
        "This text is also in src/docs/studio-500-verify.md.\n" +
        "To check a project before a download, use Edit > Verify Project in Logic. This tool is for the people who build the software.\n";
}
