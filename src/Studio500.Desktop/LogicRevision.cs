// Copyright (c) Bartlow Enterprises Ltd. All rights reserved.
// Independent Studio 500 Logic revision. Does not follow the suite Version or other components.

namespace Studio500.Desktop;

/// <summary>
/// Version and build date for Studio 500 Logic only.
/// Bump <see cref="Version"/> here when Logic changes. See src/docs/version-bump.md.
/// </summary>
public static class LogicRevision
{
    public const string Version = "1.22.0";

    public static string BuildDate =>
        Studio500.Core.StudioProduct.ReadBuildDate(typeof(LogicRevision).Assembly);

    public static string AboutText() =>
        Studio500.Core.StudioProduct.AboutText(Studio500.Core.StudioProduct.AppLogic, Version, BuildDate);

    public static string Contents() =>
        Studio500.Core.StudioProduct.Contents(Studio500.Core.StudioProduct.AppLogic, Version, BuildDate);
}
