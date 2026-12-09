// Copyright (c) Bartlow Enterprises Ltd. All rights reserved.
// Logic reference-manual list. Read-only view of the library (INDEX.md and
// files that exist). Order follows the processor of the open project.
using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Studio500.Core.Studio;
using Studio500.Ladder;

namespace Studio500.Desktop;

sealed class ReferencesWindow : Window
{
    public ReferencesWindow(LadderProgram? program)
    {
        Title = "Reference manuals";
        Width = 780;
        Height = 640;
        MinWidth = 560;
        MinHeight = 400;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        FontFamily = StudioUi.Sans;
        Background = StudioUi.RegionBrush;
        Foreground = StudioUi.TextBrush;

        var proc = program is null ? null : InstructionSets.ProcessorOf(program);
        var root = ReferenceLibrary.FindRoot();
        var sections = ReferenceLibrary.ForProcessor(proc);
        var count = sections.Sum(s => s.Items.Count);

        var intro = new TextBlock
        {
            TextWrapping = TextWrapping.Wrap,
            FontSize = 12,
            Foreground = StudioUi.TextBrush,
            Margin = new Thickness(0, 0, 0, 10)
        };
        if (root is null)
        {
            intro.Text = "The reference library was not found. On this computer it is usually references or <customer>/References. This window never writes to that folder.";
        }
        else if (proc is "ML1100" or "ML1400")
        {
            intro.Text = "Processor of the open project: " + (proc == "ML1100" ? "MicroLogix 1100" : "MicroLogix 1400")
                + ". Manuals for this processor are listed first, then shared MicroLogix 1100 and 1400 documents, then general documents. Other families are grouped below and shown greyed. "
                + "Only entries from the library INDEX that exist on disk are listed. Library: " + root + " (read-only).";
        }
        else
        {
            intro.Text = "The processor of the open project is not known, so manuals are grouped by family without a priority. Open a program or choose ML1100 or ML1400 in Controller Properties to put that family's manuals first. Library: " + root + " (read-only).";
        }

        var list = new StackPanel { Spacing = 8 };
        if (count == 0 && root is not null)
        {
            list.Children.Add(new TextBlock
            {
                Text = "No manuals from the index were found in this library folder.",
                Foreground = StudioUi.MutedBrush,
                TextWrapping = TextWrapping.Wrap
            });
        }
        foreach (var sec in sections)
            list.Children.Add(BuildSection(sec));

        var mine = new UserManualsPanel(this);
        list.Children.Add(mine);

        var close = new Button { Content = "Close", MinWidth = 80, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 10, 0, 0) };
        close.Click += (_, _) => Close();
        var body = new StackPanel { Margin = new Thickness(16), Children = { intro, new ScrollViewer { Content = list, Height = 500 }, close } };
        Content = body;
        StudioUi.Changed += () => { Background = StudioUi.RegionBrush; Foreground = StudioUi.TextBrush; intro.Foreground = StudioUi.TextBrush; };
    }

    Control BuildSection(ManualSection sec)
    {
        var col = new StackPanel { Spacing = 4, Opacity = sec.Dimmed ? 0.55 : 1 };
        col.Children.Add(new TextBlock
        {
            Text = sec.Heading.ToUpperInvariant(),
            FontSize = 11,
            FontWeight = FontWeight.Bold,
            Foreground = StudioUi.MutedBrush,
            Margin = new Thickness(0, 8, 0, 2)
        });
        foreach (var item in sec.Items)
            col.Children.Add(BuildRow(item, sec.Dimmed));
        return col;
    }

    Control BuildRow(ManualEntry item, bool dimmed)
    {
        var title = new TextBlock
        {
            Text = item.Title,
            FontWeight = FontWeight.SemiBold,
            FontSize = 13,
            Foreground = dimmed ? StudioUi.MutedBrush : StudioUi.TextBrush,
            TextWrapping = TextWrapping.Wrap
        };
        var pub = new TextBlock
        {
            Text = item.Publication,
            FontSize = 11,
            Foreground = StudioUi.MutedBrush,
            TextWrapping = TextWrapping.Wrap
        };
        var texts = new StackPanel { Children = { title, pub } };
        var open = new Button { Content = "Open", MinWidth = 64, VerticalAlignment = VerticalAlignment.Center };
        open.Click += (_, _) => OpenManual(item.Path);
        var row = new DockPanel { Margin = new Thickness(0, 2, 0, 2), Cursor = new Cursor(StandardCursorType.Hand) };
        DockPanel.SetDock(open, Dock.Right);
        row.Children.Add(open);
        row.Children.Add(texts);
        row.PointerPressed += (_, e) =>
        {
            if (e.ClickCount >= 2) { OpenManual(item.Path); e.Handled = true; }
        };
        return row;
    }

    void OpenManual(string path)
    {
        try
        {
            if (!File.Exists(path))
            {
                _ = Message(this, "Reference manuals", "That file is no longer in the library.");
                return;
            }
            if (OperatingSystem.IsWindows())
            {
                Process.Start(new ProcessStartInfo { FileName = path, UseShellExecute = true });
                return;
            }
            var open = FirstOnPath("xdg-open", "gio");
            if (open is null)
            {
                _ = Message(this, "Reference manuals", "No viewer command (xdg-open) was found. The file is: " + path);
                return;
            }
            var psi = new ProcessStartInfo { FileName = open, UseShellExecute = false };
            if (System.IO.Path.GetFileName(open) == "gio") psi.ArgumentList.Add("open");
            psi.ArgumentList.Add(path);
            Process.Start(psi);
        }
        catch (Exception ex)
        {
            _ = Message(this, "Reference manuals", ex.Message);
        }
    }

    static string? FirstOnPath(params string[] names)
    {
        var path = Environment.GetEnvironmentVariable("PATH") ?? "";
        foreach (var name in names)
        {
            foreach (var dir in path.Split(System.IO.Path.PathSeparator))
            {
                if (string.IsNullOrWhiteSpace(dir)) continue;
                var p = System.IO.Path.Combine(dir, name);
                if (File.Exists(p)) return p;
            }
        }
        return null;
    }

    static Task Message(Window owner, string title, string text)
    {
        var w = new Window
        {
            Title = title, Width = 480, SizeToContent = SizeToContent.Height,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            FontFamily = StudioUi.Sans, Background = StudioUi.RegionBrush, Foreground = StudioUi.TextBrush
        };
        var ok = new Button { Content = "OK", MinWidth = 80, HorizontalAlignment = HorizontalAlignment.Right };
        ok.Click += (_, _) => w.Close();
        w.Content = new StackPanel
        {
            Margin = new Thickness(16), Spacing = 12,
            Children = { new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, Foreground = StudioUi.TextBrush }, ok }
        };
        return w.ShowDialog(owner);
    }
}
