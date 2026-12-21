// Copyright (c) Bartlow Enterprises Ltd. All rights reserved.
// Independent Studio 500 Emulator revision. Does not follow the suite Version or other components.

using Studio500.Core;

namespace Studio500Emulator;

/// <summary>
/// Version and build date for Studio 500 Emulator only.
/// Bump <see cref="Version"/> here when the emulator changes. Keep the Version property in the
/// emulator .csproj files in step if you also stamp the assembly. See docs in the Studio500 tree
/// (src/docs/version-bump.md) and the note in this tree's README.md.
/// </summary>
public static class EmulatorRevision
{
    public const string Version = "1.4.3";

    /// <summary>Text when Clear Processor Memory left no user program.</summary>
    public const string NoProgramText = "(no program loaded)";

    /// <summary>Emulator 1.1.6: which program is loaded, for the header, title bar and /health.
    /// Program name, then the loaded file name (when different), then the catalog; NoProgramText after a clear.</summary>
    public static string LoadedProgramText(bool cleared, string? name, string? path, string? catalog)
    {
        if (cleared) return NoProgramText;
        var parts = new List<string>();
        var file = string.IsNullOrWhiteSpace(path) ? null : System.IO.Path.GetFileName(path.TrimEnd('/', '\\'));
        if (!string.IsNullOrWhiteSpace(name)) parts.Add(name.Trim());
        if (file is not null && !string.Equals(System.IO.Path.GetFileNameWithoutExtension(file), name?.Trim(), StringComparison.OrdinalIgnoreCase)) parts.Add(file);
        else if (file is not null && parts.Count == 0) parts.Add(file);
        if (parts.Count == 0) parts.Add("(unnamed program)");
        if (!string.IsNullOrWhiteSpace(catalog)) parts.Add(catalog.Trim());
        return string.Join("  \u00b7  ", parts);
    }

    /// <summary>Title bar: "Studio 500 Emulator - PROGRAM - MODE".</summary>
    public static string WindowTitle(string app, string loaded, string mode, bool online)
        => app + " - " + loaded + " - " + mode + (online ? "" : " (offline)");

    /// <summary>Faceplate and Contents name for the loaded processor model.</summary>
    public static string ModelNameFor(bool is1400) => is1400 ? "MicroLogix 1400" : "MicroLogix 1100";

    /// <summary>Faceplate heading, for example "MicroLogix 1400  ·  faceplate".</summary>
    public static string FaceplateLabel(string modelName) => modelName + "  ·  faceplate";

    public static string BuildDate
    {
        get
        {
            var entry = System.Reflection.Assembly.GetEntryAssembly();
            if (entry is not null)
            {
                var d = StudioProduct.ReadBuildDate(entry);
                if (d != "unknown") return d;
            }
            return StudioProduct.ReadBuildDate(typeof(EmulatorRevision).Assembly);
        }
    }

    public static string VersionLine() =>
        "Version " + Version + "    Built " + BuildDate;

    public static string AboutText() =>
        StudioProduct.AboutText(StudioProduct.AppEmulator, Version, BuildDate);

    public static string VersionText() =>
        StudioProduct.ComponentHeader(StudioProduct.AppEmulator, Version, BuildDate) +
        StudioProduct.Company;

    public static string Shortcuts() =>
        StudioProduct.Title(StudioProduct.AppEmulator) + "\n" +
        VersionLine() + "\n" +
        "Suite: " + StudioProduct.Name + "\n\n" +
        "F1          Contents\n" +
        "Alt+F, C    Copy status\n" +
        "Alt+F, Q    Quit\n" +
        "Alt+V, L    View Log\n" +
        "Alt+H, C    Contents\n" +
        "Alt+H, K    Keyboard Shortcuts\n" +
        "Alt+H, A    About\n";

    public static string Contents() => Contents(null);

    /// <summary>Help > Contents for the loaded model (null: both families named).</summary>
    public static string Contents(string? modelName) =>
        StudioProduct.ComponentHeader(StudioProduct.AppEmulator, Version, BuildDate) + "\n" +
        "Help menu:\n" +
        "  Contents: this page.\n" +
        "  Keyboard Shortcuts: the keys this window actually binds.\n" +
        "  About: component name, component version, build date, and the Studio 500 suite name.\n\n" +
        "What this is\n" +
        "Studio 500 Emulator is a soft " + (modelName ?? "MicroLogix 1100 or MicroLogix 1400") + (modelName == "MicroLogix 1400" ? " (UNVERIFIED model, not real-1400 verified)" : "") + " for development. It is not a real PLC. It listens on loopback only (127.0.0.1). It never binds 0.0.0.0 and never sends traffic to a real PLC. It does not add PCCC or EtherNet/IP features beyond the captured bench behavior.\n\n" +
        "Faceplate\n" +
        "The navy panel is the faceplate. Its heading names the loaded processor (" + (modelName ?? "MicroLogix 1100 or MicroLogix 1400") + "). RUN, FAULT, FORCE, and COMM LEDs show processor mode, major fault, forces present, and whether a client is currently talking on EtherNet/IP. The I/O LED bars show I:0 and O:0 bit states. Last write shows the most recent PCCC write the emulator accepted (address and value), or \"none yet\".\n\n" +
        "Status fields\n" +
        "Mode, Program, Processor, IP:port, Scan, Fault, Forces, Comms (Online / Offline, packet and client counts), and Uptime (since this process started).\n\n" +
        "Mode selector\n" +
        "Program, Remote Program, Remote Run, Run, Test, and Fault write the emulated status file only. They are not a new PCCC command.\n" +
        "  Program          S:1 low bits 0x11\n" +
        "  Remote Program   S:1 low bits 0x21\n" +
        "  Run              S:1 low bits 0x1E\n" +
        "  Remote Run       S:1 low bits 0x26\n" +
        "  Test             S:1 low bits 0x27 (Remote Test Continuous)\n" +
        "  Fault            sets major-fault bit S:1/13 (0x2000) and S:6 = 0x0012\n\n" +
        "Online / Offline\n" +
        "Comms Online means the emulator is listening on 127.0.0.1:44818 (or the --port you passed). Offline stops the EtherNet/IP listener (a pulled-cable stand-in) without stopping the scan. Going Online starts the listener again.\n\n" +
        "View and File\n" +
        "View > Log opens the activity log for this session. View > Always on top keeps the panel above other windows. View > Theme is Light, Dark, or System (same StudioUi theme as Logic and Setup). File > Copy status copies the current fields. File > Quit stops the process and releases the ports.\n\n" +
        "Ports\n" +
        "EtherNet/IP / PCCC: 127.0.0.1:44818 (loopback only).\n" +
        "Admin HTTP: http://127.0.0.1:17631/ (loopback only).\n" +
        "Both ports can be changed on the command line (--port, --admin-port). Launch with run/run-emulator.sh so no terminal stays open.\n\n" +
        "How to point Logic, Setup, or Server at this emulator\n" +
        "In Studio 500 Logic or Studio 500 Setup, open Communications > Configure Drivers (or Who Active / RSWho) and select the station named \"Emulator 127.0.0.1\". That entry is 127.0.0.1:44818. Do not pick a real PLC station when you mean the emulator.\n" +
        "Studio 500 Server: start with --target emulator, or a config whose PLC address is 127.0.0.1:44818. The emulator-test config is the loopback one. Never use a real PLC address for an emulator session.\n\n" +
        "Instruction Help and the instruction set live in Studio 500 Logic only, not in this window.\n";
}
