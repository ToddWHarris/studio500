// Copyright (c) Bartlow Enterprises Ltd. All rights reserved.
// Logic 1.7.9 (standing rule): File > Recent Files on every Studio 500 module that opens files (Logic .s5l,
// Machine Sim .s5s, Setup config). Up to 5 entries from the shared, persisted recent list (RecentStore), newest first,
// then "Clear Recent". Empty: a disabled "(No recent files)". A click goes through the module's unsaved-changes prompt
// (Save / Don't Save / Cancel) before it opens the file.
using Avalonia.Controls;
using Studio500.Core.Studio;

namespace Studio500.Desktop;

public static class RecentMenu
{
    /// <summary>Fill a Recent Files submenu (or flyout) for <paramref name="module"/> (RecentKind.Logic / Sim / Setup).
    /// <paramref name="open"/> runs on a click and must do its own unsaved-changes check.</summary>
    public static void Fill(ItemCollection list, string module, Func<string, Task> open, Action? cleared = null)
    {
        list.Clear();
        var items = RecentStore.ModuleRecent(module);
        if (items.Count == 0)
        {
            list.Add(new MenuItem { Header = RecentStore.NoRecentText, IsEnabled = false });
            return;
        }
        int n = 0;
        foreach (var it in items)
        {
            n++;
            var path = it.Path;
            bool exists = File.Exists(path);
            var mi = new MenuItem { Header = $"_{n} {Path.GetFileName(path)}" + (exists ? "" : " (not found)"), IsEnabled = exists, Tag = path };
            ToolTip.SetTip(mi, path);
            mi.Click += (_, _) => _ = open(path);
            list.Add(mi);
        }
        list.Add(new Separator());
        var clear = new MenuItem { Header = RecentStore.ClearRecentText };
        ToolTip.SetTip(clear, "Remove this module's files from the recent list (pinned Launcher entries stay).");
        clear.Click += (_, _) => { RecentStore.ClearModule(module); Fill(list, module, open, cleared); cleared?.Invoke(); };
        list.Add(clear);
    }
}
