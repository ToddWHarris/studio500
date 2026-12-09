// Copyright (c) Bartlow Enterprises Ltd. All rights reserved.
// Independent Studio 500 Server revision. Does not follow the suite Version or other components.

using Studio500.Core;

namespace Studio500.Server;

/// <summary>
/// Version and build date for Studio 500 Server only.
/// Bump <see cref="Version"/> here when Server changes. See src/docs/version-bump.md.
/// Exposed by Studio500.Server --version and by the OPC UA ServerStatus BuildInfo fields.
/// </summary>
public static class ServerRevision
{
    public const string Version = "1.2.0";

    public static string BuildDate =>
        StudioProduct.ReadBuildDate(typeof(ServerRevision).Assembly);

    public static string VersionText() =>
        StudioProduct.ComponentHeader(StudioProduct.AppServer, Version, BuildDate) +
        StudioProduct.Company;

    public static string HelpText() =>
        VersionText() + "\n\n" +
        "Usage:\n" +
        "  Studio500.Server --version\n" +
        "  Studio500.Server --config <project.json> [--validate] [--offline]\n" +
        "  Studio500.Server --target bench|emulator|<station-id> [--connections <plc-connections.json>]\n" +
        "  Studio500.Server --self-test-listen\n" +
        "  Studio500.Server --list-users [--users-file <path>]\n" +
        "  Studio500.Server --set-user <name> [--role Engineer|Operator|Observer] [--password-env <VAR>] [--users-file <path>]\n" +
        "  Studio500.Server --remove-user <name> [--users-file <path>]\n" +
        "  Studio500.Server --reset-password <name> [--password-env <VAR>] [--users-file <path>]\n" +
        "  Studio500.Server --config <project.json> --regenerate-cert [--backup-dir <folder>]\n\n" +
        "Ports and listen address\n" +
        "The OPC UA endpoint and listen address come from the project file (server.endpointUrl / server.listenAddress).\n" +
        "For the emulator, use a loopback listen address (127.0.0.1). --self-test-listen confirms the process is bound only to 127.0.0.1, then stops.\n" +
        "--offline starts without contacting a PLC. The config file is watched; a valid edit restarts the address space, an invalid edit is logged and ignored.\n\n" +
        "Connection manager\n" +
        "--target picks a station from the local connection list (plc-connections.json; Communications > Configure Drivers / Device Browser in Logic or Setup). Default is the last selected station. Seeded entries are \"Example PLC 192.0.2.10\" and \"Emulator 127.0.0.1\" (127.0.0.1:44818). --connections names a different list file. If --config is omitted, the tag map for the selected station is used. When that station has no tag map file, the server resolves setup.json beside the connections list, a project JSON next to the active station .s5l, or the shipped emulator-test.json / bench-mint.json (real tags only; none are invented) and applies the station IP and port. --plc-ip and --plc-port overlay the machine endpoint the same way (Start Station uses 127.0.0.1:44838).\n" +
        "Do not point the server at a real PLC address when you mean the emulator.\n\n" +
        "Write guards\n" +
        "Writes are off unless server.writesEnabled is true. Anonymous sessions are read-only. UserName sessions are checked against the shared users file (~/.config/studio500/users.json on Linux, %APPDATA%\\Studio500\\users.json on Windows; salted PBKDF2-SHA256; no default password). Override with --users-file or STUDIO500_USERS_FILE. The file is never created under bin.\n" +
        "Only the Operator role may write, and only tags on the write whitelist, after the PLC permissive check, with an append-only audit log.\n" +
        "--set-user and --reset-password ask for the password twice (not echoed) unless --password-env names an environment variable that holds it. They print a one-time recovery code. --reset-password is the local CLI reset and needs shell access on this machine.\n" +
        "--regenerate-cert backs up the pki folder, then makes a new RSA 2048 SHA256 server certificate. Clients must re-trust it.\n\n" +
        "The Launcher Server tile opens the Studio 500 Server status window (RSLinx style): Running or Stopped, the 2x2 running-status indicator, endpoint, port, PID, the real connected-client count (OPC UA sessions when the server publishes them, otherwise established TCP connections on the listen port; 0 when none), a live tail of the Server log, and Start / Stop / Restart. Opening the window does not start the Server and does not start a second Server if one is already running. Closing the status window hides it to the tray icon while the Server is running. Closing it while the Server is stopped ends the status process. --no-tray is accepted when the status window starts the headless Server (tests and scripts stay headless). A Server started from the suite is given --suite-parent and stops when the Studio 500 Launcher exits, so port 4841 is not left bound. When that happens, the status window and tray icon exit too, including when the Launcher is stopped with SIGTERM (not only a normal window close). The Launcher also stops the Server and the status window on a normal exit.\n" +
        "This text is also in src/docs/studio-500-server.md.\n" +
        "Instruction Help lives in Studio 500 Logic only.\n";
}
