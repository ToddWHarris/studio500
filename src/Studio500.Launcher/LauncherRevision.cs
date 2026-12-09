// Copyright (c) Bartlow Enterprises Ltd. All rights reserved.
// Independent Studio 500 Launcher revision. Does not follow the suite Version or other components.

namespace Studio500.Launcher;

/// <summary>
/// Version and build date for the Studio 500 launcher only.
/// Bump <see cref="Version"/> here when the launcher changes. See src/docs/version-bump.md.
/// </summary>
public static class LauncherRevision
{
    public const string Version = "1.3.0";

    public static string BuildDate =>
        Studio500.Core.StudioProduct.ReadBuildDate(typeof(LauncherRevision).Assembly);

    public static string AboutText() =>
        Studio500.Core.StudioProduct.AboutText(Studio500.Core.StudioProduct.AppLauncher, Version, BuildDate);

    public static string Contents() =>
        Studio500.Core.StudioProduct.Contents(Studio500.Core.StudioProduct.AppLauncher, Version, BuildDate);

    public static string Shortcuts() =>
        Studio500.Core.StudioProduct.Shortcuts(Studio500.Core.StudioProduct.AppLauncher);
}
