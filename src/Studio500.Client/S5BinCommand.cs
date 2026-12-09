// Copyright (c) Bartlow Enterprises Ltd. All rights reserved.
// `Studio500.Client s5bin ...`: S5BIN v1 converter and checker for the coordinated migration pass (spec
// studio500-container-and-layout-spec.md 7.3, 12). Offline file tool; no network.
using Studio500.Core.Studio;

static class S5BinCommand
{
    public const string Usage =
@"usage:
  Studio500.Client s5bin convert <legacy.s5l | NAME.sim.json | plaintext.s5s> [--out <file.s5l|file.s5s>] [--in-place] [--io-config <file>]
      Legacy zip .s5l -> S5BIN v1 .s5l (kind 1, same entries byte for byte).
      .sim.json or plaintext .s5s -> S5BIN v1 .s5s (kind 2, sim.json = source bytes; --io-config adds io-config.json).
      Default output for NAME.sim.json is NAME.s5s beside it. Never overwrites; --in-place first copies the source to
      backups/NAME.ext.YYYYMMDD-HHMMSS.bak. Refuses original/ and OneDrive. Never .RSS. Verifies by reading back.
  Studio500.Client s5bin info <file.s5l|.s5s|.s5v|.s5r>     kind, timestamps, entries (sha256, size, name)
  Studio500.Client s5bin verify <file>                       authenticate only; exit 0 when valid, 3 when refused
  Studio500.Client s5bin extract <file> <entry> <out>        write one entry (e.g. sim.json) to <out>; never overwrites
  Studio500.Client s5bin check-machine <Machine folder>      read-only check against the section 6 layout and S5BIN v1;
      exit 0 when it conforms, 2 when there are notes only, 3 when there are problems. Changes nothing.";

    public static int Run(string[] args)
    {
        if (args.Length < 2) { Console.Error.WriteLine(Usage); return 1; }
        try
        {
            switch (args[0])
            {
                case "convert":
                {
                    string input = args[1]; string? output = null, io = null; bool inPlace = false;
                    for (int i = 2; i < args.Length; i++)
                    {
                        if (args[i] == "--out" && i + 1 < args.Length) output = args[++i];
                        else if (args[i] == "--io-config" && i + 1 < args.Length) io = args[++i];
                        else if (args[i] == "--in-place") inPlace = true;
                        else { Console.Error.WriteLine("unknown option " + args[i]); Console.Error.WriteLine(Usage); return 1; }
                    }
                    var r = S5Convert.Convert(input, output, inPlace, io);
                    Console.WriteLine("converted: " + r.Input);
                    Console.WriteLine("output: " + r.Output + " (S5BIN v1, kind " + (ushort)r.Kind + ")");
                    if (r.Backup is not null) Console.WriteLine("backup: " + r.Backup);
                    Console.WriteLine("verified: " + r.Entries.Count + " entries read back byte for byte; " + r.KeyEntry + " sha256 " + r.KeySha256);
                    return 0;
                }
                case "info":
                    Console.Write(S5Convert.Info(args[1]));
                    return 0;
                case "extract":
                {
                    // Logic 1.7.11: read one entry (for a reviewed edit, then convert back with --io-config).
                    if (args.Length < 4) { Console.Error.WriteLine(Usage); return 1; }
                    if (File.Exists(args[3])) { Console.Error.WriteLine("exists, not overwritten: " + args[3]); return 1; }
                    var p = Studio500.IO.S5Bin.Read(args[1]);
                    var bytes = p.Get(args[2]);
                    if (bytes is null) { Console.Error.WriteLine("no entry " + args[2]); return 1; }
                    File.WriteAllBytes(args[3], bytes);
                    Console.WriteLine("extracted " + args[2] + " (" + bytes.Length + " bytes) to " + args[3]);
                    return 0;
                }
                case "check-machine":
                {
                    var rep = MachineFolderAudit.Check(args[1]);
                    Console.Write(rep.ToText());
                    return rep.Problems > 0 ? 3 : rep.Notes > 0 ? 2 : 0;
                }
                case "verify":
                {
                    var p = Studio500.IO.S5Bin.Read(args[1]);
                    Console.WriteLine("OK: " + Path.GetFullPath(args[1]) + " is an authentic S5BIN v1 file, kind " + (ushort)p.Kind + " (" + Studio500.IO.S5Bin.KindName(p.Kind) + "), " + p.Files.Count + " entries");
                    return 0;
                }
                default:
                    Console.Error.WriteLine(Usage);
                    return 1;
            }
        }
        catch (Exception ex) when (ex is InvalidDataException or InvalidOperationException or IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            Console.Error.WriteLine("REFUSED: " + ex.Message);
            return 3;
        }
    }
}
