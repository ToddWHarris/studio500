// Copyright (c) Bartlow Enterprises. All rights reserved.
namespace Studio500.Config;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        ApplicationConfiguration.Initialize();
        // Offline ladder editor hooks (no PLC contact): --ladder <file|folder>, --ladder-snapshot <src> <out.png> ...
        if (args.Length >= 3 && args[0] == "--ladder-snapshot") { Environment.ExitCode = Ladder.LadderSnapshot.Run(args); return; }
        if (args.Length >= 1 && args[0] == "--ladder") { Application.Run(new Ladder.LadderForm(args.Length > 1 ? args[1] : null)); return; }
        Application.Run(new MainForm(args.FirstOrDefault()));
    }
}
