// Copyright (c) Bartlow Enterprises Ltd. All rights reserved.
// Suggested start folder for Open / Save As dialogs: the suite Projects folder.
using Avalonia.Platform.Storage;
using Studio500.Core.Studio;

namespace Studio500.Desktop;

public static class ProjectsFolderUi
{
    public static async Task<IStorageFolder?> Start(IStorageProvider storage)
    {
        try
        {
            var path = ProjectsFolder.Current();
            if (string.IsNullOrWhiteSpace(path) || !Directory.Exists(path)) return null;
            return await storage.TryGetFolderFromPathAsync(path);
        }
        catch { return null; }
    }
}
