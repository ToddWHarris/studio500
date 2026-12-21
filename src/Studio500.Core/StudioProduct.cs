// Copyright (c) Bartlow Enterprises Ltd. All rights reserved.
// Central product identity for About and Help (editor, setup, emulator, server, launcher).
using System.Globalization;
using System.Reflection;

namespace Studio500.Core;

/// <summary>
/// Shared product name, version, company and third-party credits.
/// Working family name is "Studio 500" (temporary, it may change).
/// Do not rename Studio500 namespaces, folders, or projects until the owner says so.
/// </summary>
public static class StudioProduct
{
    /// <summary>Working product family name. the owner set this as temporary; it may change.</summary>
    public const string Name = "Studio 500";
    public const string Company = "Bartlow Enterprises Ltd.";
    public const string SupportedProcessors = "Allen-Bradley MicroLogix 1100 and MicroLogix 1400";

    public const string AppLogic = "Logic";
    /// <summary>Retired Dec 2026. Kept only so the old WinForms Studio500.Config project still builds. Use <see cref="AppAdmin"/>.</summary>
    public const string AppSetup = "Setup";
    /// <summary>Admin Settings (Dec 2026): server settings, users and Topics, opened from the Launcher. Replaces Setup.</summary>
    public const string AppAdmin = "Admin Settings";
    public const string AppEmulator = "Emulator";
    public const string AppServer = "Server";
    public const string AppVerify = "Verify";
    public const string AppLauncher = "Launcher";
    public const string AppHmi = "HMI";

    /// <summary>Window / shortcut title, e.g. "Studio 500 Logic".</summary>
    public static string Title(string application) => Name + " " + application;

    public static string ReadBuildDate(System.Reflection.Assembly assembly)
    {
        return assembly.GetCustomAttributes<System.Reflection.AssemblyMetadataAttribute>()
            .FirstOrDefault(a => a.Key == "BuildDate")?.Value
            ?? "unknown";
    }

    /// <summary>Component About/Contents header: name, that component's version and build date, and the suite name.</summary>
    public static string ComponentHeader(string component, string version, string buildDate) =>
        Title(component) + "\n" +
        "Version " + version + "    Built " + buildDate + "\n" +
        "Suite: " + Name + "\n";

    public static string Version
    {
        get
        {
            var asm = typeof(StudioProduct).Assembly;
            var info = asm.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
            if (!string.IsNullOrWhiteSpace(info))
            {
                int plus = info.IndexOf('+');
                return plus >= 0 ? info[..plus] : info;
            }
            return asm.GetName().Version?.ToString(3) ?? "0.1.0";
        }
    }

    /// <summary>Local compile date (box/laptop local calendar date) stamped at build.</summary>
    public static string BuildDate =>
        typeof(StudioProduct).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .FirstOrDefault(a => a.Key == "BuildDate")?.Value
        ?? "unknown";

    public static string AboutText(string component, string version, string buildDate)
    {
        return
            ComponentHeader(component, version, buildDate) +
            Company + "\n\n" +
            "Supported processors: " + SupportedProcessors + ".\n\n" +
            ApplicationBlurb(component) + "\n\n" +
            "Open-source licenses and credits\n" +
            "Taken from the NuGet license metadata of the packages this tree actually references.\n\n" +
            Credits;
    }

    public static string Credits =>
        """
        Avalonia 12.1.6, Avalonia.Desktop 12.1.6, Avalonia.Themes.Fluent 12.1.6, Avalonia.Fonts.Inter 12.1.6
          License: MIT (NuGet license expression). Copyright 2013-2026 The AvaloniaUI Project. https://avaloniaui.net/

        OPC Foundation UA-.NETStandard (OPCFoundation.NetStandard.Opc.Ua.Core / Client / Server / Configuration 2.0.2)
          License: MIT (LICENSE.txt in the package: OPC Foundation MIT License 1.00). Copyright 2004-2025 OPC Foundation, Inc. https://github.com/OPCFoundation/UA-.NETStandard

        libplctag 1.5.2 and libplctag.NativeImport 1.1.0 (libplctag.NET)
          License: MPL-2.0 (NuGet license expression). https://github.com/libplctag/libplctag.NET

        Microsoft.Extensions.Logging.Abstractions 10.0.13, Microsoft.Extensions.Hosting 10.0.13,
        Microsoft.Extensions.Hosting.WindowsServices 10.0.13, Microsoft.Extensions.Hosting.Systemd 10.0.13
          License: MIT (NuGet license expression). © Microsoft Corporation.

        .NET 10 is the runtime these programs are built for.
        """;

    public static string Contents(string application, string version, string buildDate)
    {
        string head = ComponentHeader(application, version, buildDate) + "\n";
        if (application == AppLogic)
            return head +
                "Help menu:\n" +
                "  Contents: this page.\n" +
                "  Reference manuals: manuals from the library INDEX that exist on disk, ordered for the processor of the open project (family first, then shared MicroLogix 1100 and 1400, then general; other families below and greyed). The library folder is read-only.\n" +
                "  Instruction Help: the selected instruction (or pick one), using the 1763-RM001D-EN-P \"Used To\" text. Descriptions are not invented.\n" +
                "  Keyboard Shortcuts: the keys this application actually binds.\n" +
                "  About: component name, component version, build date, and the Studio 500 suite name.\n\n" +
                "Logic\n" +
                "The layout follows RSLogix 500: menu, toolbar, status box, glyph bar, project tree, ladder, and results.\n\n" +
                "Controller > I/O Configuration shows the slot table for the selected controller and Current Cards Available (the 18 Bulletin 1762 modules that fit MicroLogix 1100 and MicroLogix 1400). You can add, remove, or replace a card. Expansion slots stay contiguous. Saving updates the SLOT header and the I:/O: file sizes per slot. The 1762-IT4 configuration-file size in an imported project is kept even when it differs from the module manual (G_FILE 8 versus 5). Other - Requires I/O Card Type ID is not offered. Power budget and heat limits are shown from the cited manuals; missing currents are not invented.\n\n" +
                "File: open a .SLC or an upload folder, load documentation (.EAS, RUNGS.txt), Save (Ctrl+S) and Save As. The first save of an original source writes a timestamped .bak beside it.\n\n" +
                "Communications: Configure Drivers and Who Active pick the communications target. Go Online monitors with PCCC 0xA2. Writes to a PLC on the PLC write allowlist need an Operator (data) or Engineer (edits, download, mode) login, a confirm dialog, and a write-only log. Other IPs stay protected. Download currently makes a backup only and does not auto-send a program image. Forces and Clear Fault stay unavailable until a captured PCCC frame exists.\n\n" +
                "View: Light / Dark / System theme, Address Display Options (indirect addresses as written, resolved address, or resolved value), data file windows, and S2 STATUS.\n\n" +
                "Edit > Verify File (F7) and Verify Project (Shift+F7) check the program before a download. Tools: PLC write log and Machine Sim. Comms > PLC List edits the PLCs the Server reads.\n\n" +
                "The navy title bar shows the open file and an Online/Offline pill. Ctrl+K (or the Jump field in the title bar) opens a command palette to jump to an address or run a command.\n\n" +
                "Online edits (Start / Accept / Test / Assemble) follow captured 0xA9 bursts. Start and Cancel before Accept are computer-only. Untest and Cancel after Accept have no captured frame and send nothing.\n";

        if (application == AppAdmin)
            return head +
                "Help menu:\n" +
                "  Contents: this page.\n\n" +
                "Admin Settings\n" +
                "Opened from the Launcher (the Admin Settings button). One window with three tabs: Server, Users and Topics. Save writes the Server project config file. A running Server picks the change up by itself.\n\n" +
                "Server: project name, endpoint, listen address and the master write switch (off by default).\n\n" +
                "Users: the shop-floor accounts (Operator, Engineer, Observer). Manage users adds, removes and changes users. Passwords are never shown. Logic, Admin Settings and Server share one users file: ~/.config/studio500/users.json on Linux, or %APPDATA%\\Studio500\\users.json on Windows. Override with STUDIO500_USERS_FILE or Studio500.Server --users-file.\n\n" +
                "Topics: Studio 500 can read every address of a PLC (RSLinx style, N7:0). A Topic is a named list of addresses that outside OPC UA clients can see. Outside clients are read-only; tick Write on one address to let them change that value. The Server still refuses a write unless its write policy allows that address, the master switch is on and the user is an Operator. A PLC with no Topic shows its saved tag list to outside clients, as before.\n\n" +
                "The PLC list is in Logic: Comms > PLC List. The communications list (Configure Drivers, Who Active) is in Logic too.\n";

        if (application == AppLauncher)
            return head +
                "Explore:\n" +
                "  Help (this page) and Keyboard Shortcuts (F1 opens Help).\n" +
                "  Release Notes: shipped component revisions from the project brief, with no invented features.\n" +
                "  About: component name, component version, build date, company, processors, and licenses.\n\n" +
                "Launcher\n" +
                "This window starts the Studio 500 applications, creates a new project, and opens existing or recent work. Closing the launcher does not close apps already started from it.\n\n" +
                "Applications: Logic, Server, Emulator, Machine Sim and View start the real programs. Right-click the Emulator tile for the I/O Sim Panel. The Admin Settings button (top right) opens users, Topics and server settings. Setup is retired.\n\n" +
                "Create: New Project asks for a Logic project or a View project (Launcher 1.1.9). A Logic project (MicroLogix 1100 or MicroLogix 1400) builds a project folder with a blank Logic program and a server config; a View project opens the New View Project dialog (the View tile's Create New... too). From Import opens a .SLC library export; native .RSS import is Coming. From Sample Project copies the bundled BENCH_R0 sample into a folder you choose.\n\n" +
                "Open: Existing Project opens a Studio 500 project file (.s5l, .s5s, .s5v) or a server config (.json, opened in Admin Settings). Sample Project opens a working copy of BENCH_R0. From Upload starts Studio 500 Logic with --upload and reads the selected driver and node into a new project, then prompts Save As.\n\n" +
                "Recent Projects lists name, path, last opened, and kind, with a pin to keep an entry. The list is shared with Logic and Machine Sim.\n\n" +
                "Instruction Help and the instruction set live in Studio 500 Logic only.\n";

        // Full emulator Contents (with emulator revision) live in Studio500Emulator.EmulatorRevision.
        if (application == AppEmulator)
            return Title(AppEmulator) + "\n\nSee the emulator panel Help > Contents for the emulator revision and usage.\n";

        return Title(application) + "\n\nNo contents are listed for this application.\n";
    }

    public static string Shortcuts(string application)
    {
        if (application == AppLogic)
            return
                Title(AppLogic) + " - keyboard shortcuts\n\n" +
                "Ctrl+O            Open SLC\n" +
                "Ctrl+S            Save\n" +
                "Ctrl+Shift+S      Save As\n" +
                "Ctrl+Q            Exit\n" +
                "Ctrl+Z            Undo\n" +
                "Ctrl+Y            Redo\n" +
                "Ctrl+Plus         Zoom in\n" +
                "Ctrl+Minus        Zoom out\n" +
                "Ctrl+0            Zoom 100%\n" +
                "Insert            Insert rung below\n" +
                "Ctrl+Delete       Delete rung\n" +
                "Delete            Delete instruction\n" +
                "Ctrl+Shift+E      Start Rung Edits\n" +
                "Ctrl+Enter        Accept Rung\n" +
                "Ctrl+Shift+X      Cancel Rung Edit\n" +
                "F7                Verify file\n" +
                "Ctrl+K            Command palette (jump to address or command)\n" +
                "F1                Instruction Help (selected instruction)\n";

        if (application == AppAdmin)
            return
                Title(AppAdmin) + " - keyboard shortcuts\n\n" +
                "This window has no additional key bindings beyond the menus and standard text-field keys (Tab, Enter, Esc).\n" +
                "F1                Contents\n";

        if (application == AppEmulator)
            return
                Title(AppEmulator) + " - keyboard shortcuts\n\n" +
                "The panel is used mainly with the mouse (mode selector, Online/Offline, View > Log).\n" +
                "F1                Contents\n";

        if (application == AppLauncher)
            return
                Title(AppLauncher) + " - keyboard shortcuts\n\n" +
                "Ctrl+N            New Project\n" +
                "Ctrl+O            Open Existing\n" +
                "F1                Contents\n" +
                "Esc               Close\n";

        return Name + " - no shortcuts listed for this application.";
    }

    static string ApplicationBlurb(string application) => application switch
    {
        AppLogic => "Cross-platform ladder editor. Opens a .SLC or an upload folder and draws rungs with the shared Studio500.Ladder model.",
        AppAdmin => "Admin settings for the OPC UA server: server settings, users and Topics (what outside OPC clients can see).",
        AppEmulator => "Loopback MicroLogix 1100 emulator status panel. Not a real PLC. Never binds 0.0.0.0 and never contacts a real PLC.",
        AppServer => "OPC UA server that exposes the selected MicroLogix over a configured endpoint.",
        AppVerify => "Offline ladder verifier (internal development tool). Reads program files only and writes a report; no network and no PLC contact.",
        AppLauncher => "Suite startup window. Starts Logic, Server, Emulator, Machine Sim and View, opens Admin Settings, creates a project folder, and opens recent work.",
        AppHmi => "Human-machine interface. Starts Studio 500 View when it is installed under the legacy View install folder.",
        _ => ""
    };
}
