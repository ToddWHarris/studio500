// Copyright (c) Bartlow Enterprises. All rights reserved.
// Command line test hooks (no clicking needed):
//   Studio500.Config.exe --ladder <file.SLC | upload folder>           open the editor window
//   Studio500.Config.exe --ladder-snapshot <source> <out.png> [--file N] [--zoom Z] [--form] [--select rung[:element]]
// The snapshot renders the ladder canvas to a PNG; with --form it also captures the whole window
// (out_form.png) using DrawToBitmap. Offline: reads files, writes only the PNGs.
using System.Drawing.Imaging;
using System.Globalization;

namespace Studio500.Config.Ladder;

internal static class LadderSnapshot
{
    public static int Run(string[] args)
    {
        string src = args[1], outPng = Path.GetFullPath(args[2]);
        int file = 2; float zoom = 1f; bool form = false; int selRung = -1, selEl = -1;
        for (int i = 3; i < args.Length; i++)
        {
            if (args[i] == "--file") file = int.Parse(args[++i], CultureInfo.InvariantCulture);
            else if (args[i] == "--zoom") zoom = float.Parse(args[++i], CultureInfo.InvariantCulture);
            else if (args[i] == "--form") form = true;
            else if (args[i] == "--select")
            {
                var s = args[++i].Split(':');
                selRung = int.Parse(s[0], CultureInfo.InvariantCulture); if (s.Length > 1) selEl = int.Parse(s[1], CultureInfo.InvariantCulture);
            }
        }
        if (File.Exists(outPng)) { Console.Error.WriteLine($"{outPng} exists; not overwriting"); return 2; }
        using var f = new LadderForm(src) { StartPosition = FormStartPosition.Manual, Location = new Point(0, 0), ShowInTaskbar = false };
        if (f.Document is null) { Console.Error.WriteLine("could not open " + src); return 1; }
        f.SelectForSnapshot(file, selRung, selEl);
        using (var bmp = f.SnapshotCanvas()) bmp.Save(outPng, ImageFormat.Png);
        Console.WriteLine($"wrote {outPng}");
        if (form)
        {
            f.Opacity = 0; f.Show(); Application.DoEvents();
            f.SelectForSnapshot(file, selRung, selEl); Application.DoEvents();
            using var wb = new Bitmap(f.Width, f.Height);
            f.DrawToBitmap(wb, new Rectangle(0, 0, f.Width, f.Height));
            var fp = Path.Combine(Path.GetDirectoryName(outPng)!, Path.GetFileNameWithoutExtension(outPng) + "_form.png");
            if (!File.Exists(fp)) { wb.Save(fp, ImageFormat.Png); Console.WriteLine($"wrote {fp}"); }
            f.Hide();
        }
        return 0;
    }
}
