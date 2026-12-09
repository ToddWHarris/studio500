// Copyright (c) Bartlow Enterprises Ltd. All rights reserved.
// Shared size and position for the Studio 500 splash and the launch view, so the
// 4 s handoff does not jump or flicker. Remembers the last launch-view placement.
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;

namespace Studio500.Launcher;

public static class LauncherBounds
{
    public const double DefaultWidth = 860;
    public const double DefaultHeight = 580;
    public const double MinWidth = 760;
    public const double MinHeight = 500;

    public static string FilePath =>
        Studio500.Core.SuiteDataFolder.PathFor("launcher-window.json");

    public sealed class Saved
    {
        public int X { get; set; }
        public int Y { get; set; }
        public int Width { get; set; }
        public int Height { get; set; }
    }

    public static Saved FromWindow(Window w) =>
        new()
        {
            X = w.Position.X,
            Y = w.Position.Y,
            Width = Math.Max((int)Math.Round(w.Width), (int)MinWidth),
            Height = Math.Max((int)Math.Round(w.Height), (int)MinHeight)
        };

    public static Saved? Load()
    {
        try
        {
            if (!File.Exists(FilePath)) return null;
            var s = JsonSerializer.Deserialize<Saved>(File.ReadAllText(FilePath));
            if (s is null) return null;
            if (s.Width < (int)MinWidth || s.Height < (int)MinHeight) return null;
            return s;
        }
        catch { return null; }
    }

    /// <summary>Launcher 1.1.14: the saved size, but always centered on the screen at startup.</summary>
    public static Saved ForStartup() { var b = LoadOrDefault(); b.X = int.MinValue; b.Y = int.MinValue; return b; }

    public static Saved LoadOrDefault() => Load() ?? new Saved { Width = (int)DefaultWidth, Height = (int)DefaultHeight, X = int.MinValue, Y = int.MinValue };

    public static void Save(Window w)
    {
        try
        {
            var dir = Path.GetDirectoryName(FilePath);
            if (!string.IsNullOrWhiteSpace(dir)) Directory.CreateDirectory(dir);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(FromWindow(w), new JsonSerializerOptions { WriteIndented = true }));
        }
        catch { /* a bounds save must never stop the launcher */ }
    }

    /// <summary>
    /// Apply saved or default size. If X/Y were saved, use Manual placement so the
    /// splash and the launch view land on the same pixels. Otherwise CenterScreen,
    /// still with the launch-view width and height.
    /// </summary>
    public static void Apply(Window w, Saved b)
    {
        w.MinWidth = MinWidth;
        w.MinHeight = MinHeight;
        w.Width = b.Width;
        w.Height = b.Height;
        if (b.X != int.MinValue && b.Y != int.MinValue)
        {
            w.WindowStartupLocation = WindowStartupLocation.Manual;
            w.Position = new PixelPoint(b.X, b.Y);
        }
        else
        {
            w.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        }
    }
}
