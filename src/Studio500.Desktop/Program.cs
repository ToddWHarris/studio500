// Copyright (c) Bartlow Enterprises. All rights reserved.
// Cross-platform Studio 500 ladder editor and setup (Avalonia). Offline editor: no PLC contact, no Comms.
// Setup / I/O panel connect only to a loopback OPC UA endpoint.
using Avalonia;
using System;

namespace Studio500.Desktop;

internal static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        if (args.Length > 0 && (args[0] is "--help" or "-h"))
        {
            Console.WriteLine("Studio500.Desktop");
            Console.WriteLine("Usage: Studio500.Desktop [--ladder] <file.SLC|upload-folder>");
            Console.WriteLine("       Studio500.Desktop --setup [project.json]");
            Console.WriteLine("Offline ladder editor (default): opens a .SLC or an upload folder.");
            Console.WriteLine("  .EAS and _RUNGS.txt next to an .SLC are loaded automatically.");
            Console.WriteLine("--setup opens the Studio 500 Setup config and I/O panel.");
            Console.WriteLine("  Connect and Test PLC are allowed only on loopback (127.0.0.1 / ::1 / localhost).");
            Console.WriteLine("--show-rung-menu opens the rung right-click menu after loading (for a screenshot).");
            Console.WriteLine("--demo-drag starts a rung edit, moves an instruction, and shows the green insert marker.");
            Console.WriteLine("--demo-data-edit opens T4 and N7 after an offline data-table edit (for a screenshot).");
            Console.WriteLine("--go-online starts a read-only 0xA2 monitor of the selected driver after the program loads.");
            Console.WriteLine("--upload runs a read-only 0xA2 upload from the selected driver into a new project and prompts Save As.");
            Console.WriteLine("--zoom <50-300> starts the ladder at that percent (100 is 100%).");
            Console.WriteLine("--capture-dark <dir> writes dark-theme screenshots of each window into that folder and exits.");
            Console.WriteLine("--capture-io-config <dir> [--ladder SLOTS.SLC] writes dark and light I/O Configuration screenshots and exits.");
            Console.WriteLine("--machine-sim [file.s5s or file.sim.json] [--catalog 1763-L16BWA or 1766-L32BWAA etc.] [--io-config IO.json] [--ladder project.SLC]  (no --catalog: the .SLC's NAME.controller.json, else 1763-L16BWA)");
            Console.WriteLine("  opens the Machine Sim editor (devices, rules, faults). Edits the sim file (.s5s; an older .sim.json is saved as .s5s) only; no PLC contact.");
            Console.WriteLine("  --operator-station also opens the runtime Operator Station panel; --admin-port N (default 17631) is the emulator admin port on 127.0.0.1.");
            Console.WriteLine("--capture-operator-station <dir> --sim FILE --io-config IO.json --admin-port N [--ladder SLC] writes Operator Station screenshots against a running emulator and exits.");
            Console.WriteLine("--capture-machine-sim <dir> writes Machine Sim editor screenshots (dark and light) and exits.");
            Console.WriteLine("--check-machine-sim-dirty <file.sim.json> [--io-config IO.json] opens the editor, shows every item, and exits 1 if it reports unsaved changes with no edits.");
            Console.WriteLine("--check-full-width <file.s5l> opens the project at several window sizes and zooms and exits 0 only when the ladder fills the editor and every right rail sits at the far right.");
            Console.WriteLine("--automation-port N (or STUDIO500_AUTOMATION_PORT=N) turns on the local automation port at http://127.0.0.1:N/ (off by default; GET /help lists the commands).");
            Console.WriteLine("--check-branches <file.s5l> [--shots dir] [--save-as new.s5l] builds a test rung and checks Insert / Append New Branch, the Branch icon, Move Branch End Point (drag and Target Letter), Extend Branch Leg Up / Down, nested and parallel limits, Move branch leg, Copy / Paste and Delete, then Accept Rung and Save As.");
            Console.WriteLine("--check-forces <file.s5l> --plc 127.0.0.1:44818 [--shots dir] checks the Force Table, ladder Force On / Force Off / Remove Force and Enable / Disable Forces offline and against a running emulator.");
            Console.WriteLine("--check-rung-menu <file.s5l> opens the project, right-clicks every rung number, instruction, address, description, branch leg and END rung in every program file, and exits 0 only when every click opened a menu.");
            Console.WriteLine("--check-ml1400-upload <COPY of an ML1400 upload folder> [--bench <COPY of a decoded one>] [--shots dir] opens a MicroLogix 1400 upload folder and exits 0 only when undecoded rungs show as read-only placeholders with their raw bytes, a rung edit and Save As are refused, the bench upload opens fully decoded, and both folders are unchanged.");
            Console.WriteLine("--check-rss-open <file.RSS> [--shots dir] opens an RSLogix 500 .RSS read-only and exits 0 only when the read-only banner shows, a rung edit is refused, the Project Picker refuses Rename and Delete on it, not-verified rungs show their reason, and the .RSS is unchanged.");
            Console.WriteLine("--check-dtm <project> [--shots dir] checks Search Find / Find Next / Replace / Undo, data file Columns and Usage, and the Force List offline; never saves.");
            Console.WriteLine("--check-xref-jump <file.s5l> opens the project, jumps from Cross Reference (Go to Rung) and exits 0 only when the exact instruction is selected with a visible border.");
            Console.WriteLine("--check-compare-goto <COPY of a .s5l> --variant <other.s5l> [--variant2 <gaps variant.s5l>] [--rss f.RSS] [--rss1a station.RSS] [--upload dir] [--shots dir] [--work dir] drives Tools > Compare and Search > Goto (Ctrl+G) in the real window and exits 0 only when every check passes. Read-only: the variant, .RSS and upload folder must be unchanged.");
            Console.WriteLine("--check-recovery write|recover|keep|discard|stale --project <COPY of a .s5l> [--shots dir] checks .s5l auto-recovery: write makes an edit, waits for the auto-save and then kills the process (a crash); the other phases start Logic on the project and answer the recovery prompt (see tools/compare-goto-check.sh).");
            Console.WriteLine("--check-reports <file.s5l> [--shots dir] [--out dir] opens the project, drives File > Print / Reports, the documentation export and the import preview with its buttons (no file picker, no viewer), and exits 0 only when every check passes. Offline.");
            Console.WriteLine("--check-trend <file.s5l> --plc 127.0.0.1:PORT --admin PORT [--shots dir] [--out dir] drives the Trends menu, Chart Properties, a read-only trend and a histogram against an emulator, then saves and reopens the project.");
            return;
        }
        CrashLog.Install();
        var builder = BuildAvaloniaApp();
        // Screenshot mode only: popups (the address dropdown) render inside the window so they are captured.
        if (args.Contains("--capture-machine-sim") || args.Contains("--capture-operator-station")) builder = builder.With(new X11PlatformOptions { OverlayPopups = true });
        // the owner end the process once the lifetime returns (no thread can keep it alive).
        AppExit.Run(() => builder.StartWithClassicDesktopLifetime(args));
    }

    public static AppBuilder BuildAvaloniaApp()
        => AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .WithInterFont()
            .LogToTrace();
}
