// Copyright (c) Bartlow Enterprises Ltd. All rights reserved.
// Studio 500 project folder: a blank Logic program plus Setup/server config.
// The manifest is versioned so later families (SLC 5/05, DF1, ControlLogix,
// CompactLogix) can be added without renaming existing files.
using System.Text.Json;
using System.Text.Json.Serialization;
using Studio500.Core.Config;
using Studio500.Core.Plc;

namespace Studio500.Core.Studio;

public sealed class StudioProjectManifest
{
    public const string FormatName = "studio500-project";
    public const int CurrentFormatVersion = 1;
    public const string FileExtension = ".s5proj.json";

    public string Format { get; set; } = FormatName;
    public int FormatVersion { get; set; } = CurrentFormatVersion;
    public string Name { get; set; } = "";
    public ProcessorRef Processor { get; set; } = new();
    public string LogicFile { get; set; } = "";
    public string SetupFile { get; set; } = "setup.json";
    public string ConnectionsFile { get; set; } = PlcConnectionStore.FileName;
}

public sealed class ProcessorRef
{
    public string Id { get; set; } = "";
    public string Family { get; set; } = "";
    public string DisplayName { get; set; } = "";
    public string? Bulletin { get; set; }
    public string? Series { get; set; }
    public string? Communications { get; set; }
}

public sealed class StudioProjectPaths
{
    public required string Folder { get; init; }
    public required string ManifestPath { get; init; }
    public required string LogicPath { get; init; }
    public required string SetupPath { get; init; }
    public required string ConnectionsPath { get; init; }
    public required StudioProjectManifest Manifest { get; init; }
}

public static class StudioProject
{
    public static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        PropertyNameCaseInsensitive = true,
    };

    public static bool IsManifestPath(string path) =>
        path.EndsWith(StudioProjectManifest.FileExtension, StringComparison.OrdinalIgnoreCase);

    public static string DefaultParentFolder() => ProjectsFolder.Current();

    /// <summary>Default parent for an uploaded project: ~/Bartlow/Projects .</summary>
    public static string DefaultUploadParentFolder()
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (string.IsNullOrWhiteSpace(home))
            home = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        return Path.Combine(home, "Bartlow", "Projects");
    }

    public static StudioProjectManifest LoadManifest(string path)
    {
        var json = File.ReadAllText(path);
        var m = JsonSerializer.Deserialize<StudioProjectManifest>(json, JsonOptions)
            ?? throw new InvalidDataException("Project file is empty: " + path);
        if (!string.Equals(m.Format, StudioProjectManifest.FormatName, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Not a Studio 500 project file: " + path);
        return m;
    }

    public static StudioProjectPaths Resolve(string manifestPath)
    {
        var full = Path.GetFullPath(manifestPath);
        var folder = Path.GetDirectoryName(full) ?? ".";
        var m = LoadManifest(full);
        return new StudioProjectPaths
        {
            Folder = folder,
            ManifestPath = full,
            LogicPath = Path.GetFullPath(Path.Combine(folder, m.LogicFile)),
            SetupPath = Path.GetFullPath(Path.Combine(folder, m.SetupFile)),
            ConnectionsPath = Path.GetFullPath(Path.Combine(folder, m.ConnectionsFile)),
            Manifest = m
        };
    }

    /// <summary>
    /// Writes the manifest, setup config, and connections file for a new project
    /// folder. The caller writes the blank .SLC to <see cref="StudioProjectPaths.LogicPath"/>.
    /// Server listen address is loopback. The connections list seeds the emulator
    /// as the selected target; it does not select the bench PLC.
    /// </summary>
    public static StudioProjectPaths CreateFolder(string parent, string name, ProcessorKind processor)
    {
        if (!ConfigStore.IsSafeName(name))
            throw new ArgumentException("Project name may use letters, digits, '_', '-' and '.', up to 64 characters.");
        if (!processor.OfferedInNewProject)
            throw new ArgumentException("That processor is not offered in New Project yet.");

        var folder = Path.GetFullPath(Path.Combine(parent, name));
        if (Directory.Exists(folder) && Directory.EnumerateFileSystemEntries(folder).Any())
            throw new InvalidOperationException("The folder already exists and is not empty: " + folder);
        Directory.CreateDirectory(folder);

        var manifest = new StudioProjectManifest
        {
            Name = name,
            Processor = new ProcessorRef
            {
                Id = processor.Id,
                Family = processor.Family,
                DisplayName = processor.DisplayName,
                Bulletin = processor.Bulletin,
                Series = processor.Series,
                Communications = processor.Communications
            },
            LogicFile = name + ".SLC",
            SetupFile = "setup.json",
            ConnectionsFile = PlcConnectionStore.FileName
        };

        var setup = new ProjectConfig
        {
            ProjectName = name,
            Notes = "Created by the Studio 500 launcher for " + processor.DisplayName +
                    ". Server listen address is 127.0.0.1. Set the machine IP in Logic under Comms > PLC List when you are ready. Writes stay off.",
            Server = new ServerSettings
            {
                EndpointUrl = "opc.tcp://127.0.0.1:4840/Studio500",
                ListenAddress = "127.0.0.1",
                WritesEnabled = false,
                UsersFile = "users.json",
                AuditLogDirectory = "logs",
                PkiRoot = "pki",
                LogDirectory = "logs"
            },
            Machines = []
        };

        var connections = PlcConnectionStore.Seed();
        connections.SelectedId = PlcConnectionStore.SeedEmulatorId;
        // Per-project tag maps are not copied from the bench. Leave map names empty
        // so the server is configured from this folder's setup.json when the user is ready.
        foreach (var st in PlcConnectionStore.AllStations(connections))
            st.TagMapFile = null;

        var paths = new StudioProjectPaths
        {
            Folder = folder,
            ManifestPath = Path.Combine(folder, name + StudioProjectManifest.FileExtension),
            LogicPath = Path.Combine(folder, manifest.LogicFile),
            SetupPath = Path.Combine(folder, manifest.SetupFile),
            ConnectionsPath = Path.Combine(folder, manifest.ConnectionsFile),
            Manifest = manifest
        };
        File.WriteAllText(paths.ManifestPath, JsonSerializer.Serialize(manifest, JsonOptions));
        ConfigStore.Save(setup, paths.SetupPath);
        PlcConnectionStore.Save(connections, paths.ConnectionsPath);
        Directory.CreateDirectory(Path.Combine(folder, "logs"));
        return paths;
    }
}
