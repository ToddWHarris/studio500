// Copyright (c) Bartlow Enterprises Ltd.
// Names used by View builds before its rename to Studio 500 View (8 Dec 2026). They are read only as fallbacks, so an
// existing install keeps its saved values and its projects keep opening. New files and folders always use the
// Studio 500 names. This is the one View source file the scrub guard (eng/ScrubGuard.targets) allows to hold these old
// names, apart from the project and symbol-manifest format ids, which are allowed wherever they appear because they are
// written into project files. Delete an entry here once no install needs it.
namespace Studio500.View.Comms;

public static class ViewLegacyNames
{
    /// <summary>Old environment variable prefix. STUDIO500_VIEW_X falls back to this prefix plus X.</summary>
    public const string EnvPrefix = "JACHMI_";

    /// <summary>Old per-user data folder name (%LOCALAPPDATA% on Windows, ~/.local/share on Linux).</summary>
    public const string DataFolder = "jachmi";

    /// <summary>Old install folder under ~/Bartlow. View never saves a project into it.</summary>
    public const string InstallFolder = "JacHmi";

    /// <summary>Old name of the temporary folder for built-in images.</summary>
    public const string TempImagesFolder = "jachmi-builtin-images";
}
