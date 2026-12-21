# Studio 500

Studio 500 is a suite of desktop and command line apps for Allen-Bradley MicroLogix 1100 and 1400 controllers:
a ladder editor, an HMI designer and runtime (View), an OPC UA server, a launcher, a loopback-only soft emulator and
an offline check tool.
Owner: Bartlow Enterprises Ltd.

This repository holds application source only. It ships no PLC programs, HMI projects, emulator or sim project
files, captures or customer data. You supply your own PLC and HMI project files. `.gitignore` blocks `*.RSS`,
`*.SLC`, `*.EAS`, `*.emtp`, `*.ecc` and packet captures.

Snapshot: Logic 1.22.0, Verify 1.4.5, Emulator 1.4.3, Server 1.2.0, Launcher 1.3.0 (7 Dec 2026), View 0.4.17 (8 Dec 2026).

See [License](#license): no license file is included yet, and Studio 500 needs no license key to run.

## Download, unzip, run the Launcher

1. Download the release archive for your computer: `Studio500-<version>-win-x64.zip` (Windows 10 or 11, 64-bit) or
   `Studio500-<version>-linux-x64.tar.gz` (Linux x64 with a desktop session, X11 or Wayland with XWayland).
2. Unzip it anywhere you can write, for example `C:\Studio500` or `~/Studio500`
   (Linux: `tar -xzf Studio500-<version>-linux-x64.tar.gz`).
3. Run the Launcher: `Studio500.Launcher.exe` on Windows, `./Studio500.Launcher` on Linux.

Nothing else is installed: every app is published self-contained, so no .NET runtime is needed. The archive holds the
Launcher at the top and one folder per app beside it:

```
Studio500.Launcher(.exe)    Start window; opens the apps below
Logic/                      Studio500.Desktop: Logic (ladder editor), Machine Sim and Setup (Admin Settings)
Emulator/                   Studio500Emulator.Ui: loopback-only MicroLogix 1100/1400 soft emulator (127.0.0.1)
Server/                     Studio500.Server (OPC UA server) and Studio500.Server.Tray (status window)
View/                       Studio500.View: operator screens (HMI), when the archive includes it
README.md, THIRD-PARTY-NOTICES.md, studio500-release-notes.md
```

Keep the folders together: the Launcher finds each app in its folder, and the apps find each other through the
Launcher's folder. Studio 500 keeps settings and data in these per-user folders (nothing in Documents or OneDrive):

| Folder (Windows) | Folder (Linux) | What is in it |
| --- | --- | --- |
| `%APPDATA%\Studio500` | `~/.config/studio500` (or `$XDG_CONFIG_HOME/studio500`) | Config: `settings.json`, `plc-access.json` (only if you create it), `studio500-paths.json` |
| `%LOCALAPPDATA%\Studio500` | `~/.local/share/studio500` (or `$XDG_DATA_HOME/studio500`) | Data: `References`, `Samples`, `Emulator` |
| `%USERPROFILE%\Bartlow\Projects` | `~/Bartlow/Projects` | Default Projects folder (change it in the apps or with `STUDIO500_PROJECTS_DIR`) |

## Build from source

Needs the .NET 10 SDK (this snapshot was built with SDK 10.0.403). From the repository root:

```bash
dotnet build src/Studio500.sln -c Release
dotnet build emulator/Studio500Emulator.slnx -c Release
dotnet src/Studio500.Launcher/bin/Release/net10.0/Studio500.Launcher.dll
```

The `dev/` folder has helper scripts for source builds: `dev/setup.ps1` / `dev/setup.cmd` / `dev/setup.sh` (check or
install the SDK, create the per-user folders, build and check), `dev/Start-Studio500.ps1` / `dev/Start-Studio500.cmd`
/ `dev/start-studio500.sh` (start the Launcher or one app from the build output), `dev/package-release.sh` (the
release archives) and `dev/scrub-guard.sh` (the scrub guard on its own, see Tests).

### Installers

- **Release archives and the Linux .deb**: `dev/package-release.sh --keep-stage` (on Linux with the .NET 10 SDK)
  writes `Studio500-<version>-win-x64.zip`, `Studio500-<version>-linux-x64.tar.gz`,
  `studio500_<version>_amd64.deb` and `studio500-version.iss` into `release-staging/` (or `--out DIR`). The shared
  version is `yyyy.M.d+g<commit>` unless you pass `--version`.
- **Linux .deb on its own**: `dev/installer/linux/deb/build-deb.sh --stage <linux-x64 stage folder> --version <v>`.
  It installs to `/opt/studio500`, adds `studio500`, `studio500-logic`, `studio500-machine-sim`,
  `studio500-emulator` and `studio500-server` in `/usr/bin`, menu entries and hicolor icons. Needs `dpkg-deb` and
  Python Pillow. Why each dependency is listed: `dev/installer/linux/deb/DEPENDS.md`. Removing the package never
  touches `~/.config/studio500`, `~/.local/share/studio500` or `~/Bartlow/Projects`.
- **Windows installer (Inno Setup 6)**: on Windows, copy the `win-x64` stage folder and `studio500-version.iss`
  from `release-staging/` (run `dev/package-release.sh --keep-stage`), then from `dev/installer/windows`:
  `ISCC.exe /DStageDir=C:\path\to\Studio500-<version>-win-x64 studio500.iss` (with `studio500-version.iss` beside
  the script, or add `/DAppVersion=<version>`). Per-user install by default, all-users on request; uninstall
  keeps settings and data. The setup and the apps are unsigned, so SmartScreen warns; the script notes where
  signing goes.

## Apps

| App | Project | What it does |
| --- | --- | --- |
| Launcher | `src/Studio500.Launcher` | Start window that opens the other Studio 500 apps. |
| Logic | `src/Studio500.Desktop` | Ladder editor: open, edit, import and export MicroLogix programs, go online, monitor. |
| Server | `src/Studio500.Server` | OPC UA server that polls a PLC over EtherNet/IP and publishes its tags. |
| Server Tray | `src/Studio500.Server.Tray` | Tray icon that starts, stops and shows the Server. |
| Client | `src/Studio500.Client` | Command line OPC UA test client for the Server. |
| Config | `src/Studio500.Config` | Windows only (WinForms) configuration and I/O sim tool. |
| Emulator | `emulator/src/Studio500Emulator`, `emulator/src/Studio500Emulator.Ui` | Loopback-only MicroLogix soft emulator (127.0.0.1), console host and Avalonia status window. Not a real PLC. |
| Verify | `src/Studio500.Ladder.Verify` | Offline check tool for the ladder engine, file formats and sim. |
| View (HMI) | `view/src/Studio500.View` (solution `view/src/Studio500.View.slnx`) | Operator screen designer and runtime (`Studio500.View`, `Studio500.View.Comms`). The release archive carries it in `View/`. See `view/README.md`. |

The Launcher looks for View in `STUDIO500_HMI`, then `hmiExecutable` in `studio500-paths.json`, then the `View`
folder beside the Launcher, then the legacy View install folder. In a source clone, `dev/setup.sh` and `dev/setup.ps1`
build View and set `hmiExecutable` to this clone's View build (a value you already set is kept; `STUDIO500_HMI` still
wins). If none is found, its Launcher button says it is not installed and the other apps work as usual. View ships a
generic example project, `view/projects/Sample-Station`, that runs against the emulator on 127.0.0.1.

Libraries: Core, Ladder, Ua, Sim, Expansion, Format. Check tools: Emulator.Check, Trend.Check,
Sim.Ml1100Host (HostCheck), tools/e2e-upload-download, emulator/tools/StudioProgramCheck.

## Layout

```
src/        Studio 500 solution (src/Studio500.sln)
dev/        Source-build helper scripts and the release packaging script
eng/        Build support: the scrub guard (eng/ScrubGuard.targets)
emulator/   Emulator solution (emulator/Studio500Emulator.slnx); finds the Studio 500 source in ../src
view/       View solution (view/src/Studio500.View.slnx); links the automation port from ../src
docs/       Product docs. studio500-release-notes.md and expansion-module-catalog.* are embedded by the build
```

## Prerequisites

- .NET 10 SDK. This snapshot was built with SDK 10.0.403 on Linux x64.
- Target framework `net10.0` for every app except Config, which is `net10.0-windows`.
- NuGet packages restore from nuget.org (`src/nuget.config`). An internet connection is needed for the first restore.

## Build (Linux or Windows)

```bash
dotnet build src/Studio500.sln -c Release
dotnet build emulator/Studio500Emulator.slnx -c Release
dotnet build view/src/Studio500.View.slnx -c Release
```

## Publish

`dev/package-release.sh` publishes every app self-contained for win-x64 and linux-x64 into the layout above and
writes the `.zip` (Windows) and `.tar.gz` (Linux) archives. Run `dev/package-release.sh --help` for its options.

`src/config/sample-server.sample.json` is a sample Server project. Its PLC address (192.0.2.10) and tags are
placeholders: set them to your own PLC and program before use. PLC writes are off by default.

## File locations (studio500-paths.json)

Optional files the apps read (reference manuals, sample programs for the capture tools, the emulator's
clear-memory template, the View app) are set in one per-user file. Setup writes it with these defaults; you only
edit it to point at your own files. Nothing in it is required to start the apps: a feature whose file is missing
shows "not found" or "not configured" with the key to set, and the rest keeps working.

| System | Path |
|---|---|
| Windows | `%APPDATA%\Studio500\studio500-paths.json` |
| Linux | `$XDG_CONFIG_HOME/studio500/studio500-paths.json` or `~/.config/studio500/studio500-paths.json` |

`STUDIO500_PATHS` points to a file at another path. Relative values are relative to the data folder
(`dataDir`, default `%LOCALAPPDATA%\Studio500` or `~/.local/share/studio500`, or `STUDIO500_DATA`). Values may use
`~` and environment variables. Each key also has its own environment variable, which wins over the file.

| Key | Environment variable | Default | Used for |
| --- | --- | --- | --- |
| `dataDir` | `STUDIO500_DATA` | (see above) | Base folder for the relative values below |
| `referencesDir` | `STUDIO500_REFERENCES` | `References` | Your own MicroLogix and RSLogix manuals for Help, References (not shipped) |
| `docsDir` | `STUDIO500_DOCS` | (empty: the repo `docs` folder) | Expansion module catalog files |
| `sampleSlcFile` | `STUDIO500_SAMPLE_SLC` | `Samples/sample.SLC` | Sample program for the screenshot and Machine Sim capture tools |
| `slotsSlcFile` | `STUDIO500_SLOTS_SLC` | `Samples/SLOTS.SLC` | Program export with expansion slots for the I/O Configuration capture tool |
| `uploadImageDir` | `STUDIO500_UPLOAD_IMAGE_DIR` | `Samples/upload-image` | Uploaded processor image for the Channel Configuration capture tool |
| `emulatorTemplateDir` | `STUDIO500_EMULATOR_TEMPLATE` | `Emulator/ml1100-rss-template` | ML1100 cleared-memory template for the emulator's Clear Processor Memory (not shipped) |
| `hmiExecutable` | `STUDIO500_HMI` | this clone's View build (set by setup) | Full path to the View (HMI) executable |

```json
{
  "dataDir": "",
  "referencesDir": "References",
  "docsDir": "",
  "sampleSlcFile": "Samples/sample.SLC",
  "slotsSlcFile": "Samples/SLOTS.SLC",
  "uploadImageDir": "Samples/upload-image",
  "emulatorTemplateDir": "Emulator/ml1100-rss-template",
  "hmiExecutable": ""
}
```

PLC addresses never go in this file. PLC access stays in `plc-access.json` (next section).

## PLC access settings

Studio 500 never writes to a PLC unless you allow its address. The allow list and the block list live in one per-user
file, `plc-access.json`, that is not part of this repository:

| System | Path |
|---|---|
| Windows | `%APPDATA%\Studio500\plc-access.json` |
| Linux | `$XDG_CONFIG_HOME/studio500/plc-access.json` or `~/.config/studio500/plc-access.json` |

```json
{
  "allowedWriteIps": ["192.0.2.10"],
  "blockIps": [],
  "hmiBlockedRealPlcHosts": [],
  "stationIdPattern": ""
}
```

192.0.2.10 is a placeholder; put in your own PLC addresses. With no file (the default) PLC writes are refused and
no address is blocked. Loopback (the emulator) is always allowed. `STUDIO500_PLC_ACCESS` points to a file at another
path. All keys are described in `docs/plc-access.md`.

## Tests

```bash
dotnet emulator/tests/Studio500Emulator.Tests/bin/Release/net10.0/Studio500Emulator.Tests.dll
V=src/Studio500.Ladder.Verify/bin/Release/net10.0/Studio500.Ladder.Verify.dll
dotnet $V --sim --out /tmp/verify-sim
dotnet $V --rss --out /tmp/verify-rss
(cd view && tests/run-offline.sh)   # View, Linux; the GUI checks need xvfb-run
```

Many emulator tests and Verify sections need PLC program files that are not in this repository. Without them those
checks print SKIP or "(skipped: ... not present)" and do not count as failures or passes. To run them against your
own files, point these variables at your folders: `STUDIO500_BENCH_DIR` (bench programs, uploads and captures),
`STUDIO500_STATION_DIR` (station exports: `slc-*`, `source-*`, `eas-*` folders), `STUDIO500_STATION_A_PREFIX` (file
name start of the station used for single-station checks), `STUDIO500_STATION_SLC`, `STUDIO500_LAB_DIR`,
`STUDIO500_DEV_DIR`, `STUDIO500_REFERENCES_DIR`, `STUDIO500_CAPTURES_DIR` and `STUDIO500_RSLOGIX_STRINGS_DIR`.

The scrub guard runs in every build (once, in Studio500.Core, and in Studio500.View.Comms for a View-only build) and fails the build when the source names a former
customer, uses a 192.168.1.x plant address (use RFC 5737 192.0.2.x in examples) or names a customer station or
part. It scans the whole repository, `view/` included. The only old names it allows are in the two `LegacyNames.cs`
files (suite and View fallbacks for existing installs) and the View file format ids `jachmi-project/<n>` and
`jachmi-symbol-manifest/<n>`, which are written into project files, plus the migration notes in this file and `CHANGELOG.md` (only between their
`legacy-names:begin` and `legacy-names:end` comment markers). Run it alone with `dev/scrub-guard.sh`.

## Troubleshooting

- **"running scripts is disabled on this system"**: start setup with `dev\setup.cmd`, or with
  `powershell -NoProfile -ExecutionPolicy Bypass -File .\dev\setup.ps1`. That changes nothing permanently.
- **`dotnet` not found after setup installed it**: open a new PowerShell window (the PATH change applies to new
  windows), then run `dev\setup.ps1 -ValidateOnly`.
- **winget asks for admin rights or is missing**: say no and let setup use `dotnet-install.ps1` (per user, no admin),
  or install the SDK yourself from https://dotnet.microsoft.com/download/dotnet/10.0.
- **Restore fails**: the first restore needs internet access to nuget.org. Behind a proxy, set it up for `dotnet`
  first, then run setup again.
- **Build output missing**: run `dev\setup.ps1` again without `-SkipBuild`, or `dotnet build src\Studio500.sln -c Release`.
- **The Launcher's View button says not installed**: in a source clone run setup again (it builds `view/`), or put
  View in the `View` folder beside the Launcher, or set `hmiExecutable` (or `STUDIO500_HMI`) to its executable.
- **Linux: "Permission denied" starting an app**: unpack the `.tar.gz` with `tar` (it keeps the executable bits);
  some archive tools drop them.
- **A capture tool, References or Clear Processor Memory says "not found"**: put the file at the path in the message,
  or set the key it names in `studio500-paths.json`.
- **A PLC write is refused**: that is the default. Add your own PLC address to `plc-access.json`
  (`docs/plc-access.md`).

## Upgrading from an earlier build

<!-- legacy-names:begin -->
Builds made before 8 Dec 2026 used the former product name (and a former name for the HMI). Studio 500 keeps reading the old names
where it can, so an existing install keeps working. New files are always written under the new names. What changes:

| Was | Is now | What happens to an old install |
|---|---|---|
| Environment variables with the former product prefix (View: the former HMI prefix) | `STUDIO500_*` (View: `STUDIO500_VIEW_*`) | The old name is still read when the new one is not set. |
| Per-user folders named after the former product and the former HMI | `studio500`, and View's own data folder `studio500/view` (Windows `%LOCALAPPDATA%\Studio500\View`) | An old folder is used when no new one exists. Nothing is moved or deleted. |
| `plc-connections.json` in a `config` folder next to the program or working directory | the same file name in the per-user config folder (`%APPDATA%\Studio500`, or `~/.config/studio500`) | Copied once on first use. The old file stays where it is and is no longer read. Delete or keep it. |
| OPC UA namespace of the former product | `urn:bartlow-enterprises:studio500` | **Action needed.** OPC UA clients and node ids that name the old namespace URI must use the new one. The exact old value is in `src/Studio500.Core/LegacyNames.cs`. |
| OPC UA application name of the former product | `Studio500.Server` | **Action needed.** The server makes a new self-signed certificate on first start. Clients that trusted the old certificate must trust the new one. |
| Windows service of the former product | `Studio500Server` | **Action needed.** Remove the old service and install the new one. |
| Emulator debug JSON field that carried the former product name | `studioAddition` | Scripts that read the field must use the new name. |
| Sample emulator station id (former id) | `emulator-station-a` | Saved communications lists keep their own ids. Only the shipped sample changed. |
| HMI file formats `jachmi-project/<n>` and `jachmi-symbol-manifest/<n>` | unchanged | Kept on purpose: existing View project files keep opening, and new ones use the same format ids. |
| ML1400 download write lock (fixed address in the code) | `ml1400Channel1Ip` in `plc-access.json` | **Action needed for 1766 downloads.** Add your PLC's own Channel 1 address (`docs/plc-access.md`). Until then the download is blocked with a message. |

The old names live in two source files only, `src/Studio500.Core/LegacyNames.cs` and
`view/src/Studio500.View.Comms/LegacyNames.cs`. See `CHANGELOG.md` for the full list of changes.
<!-- legacy-names:end -->

## License

No license file is included in this repository yet. Until the owner adds one, all rights are reserved by
Bartlow Enterprises Ltd.: you may not copy, share or reuse this code without the owner's permission. When a license
is chosen it will be a `LICENSE` file at the root of the repository, and this section will say so.

Studio 500 itself needs no license key, activation or license file to build or run. Nothing has to be obtained or
placed for it.

Third-party items are licensed separately by their own vendors and are not included here. This includes the NuGet
packages listed in `src/THIRD-PARTY-NOTICES.md` (restored from nuget.org at build time) and, only if you choose the
optional RSLinx communications path, Rockwell Automation software such as RSLogix 500 and RSLinx, which you must
license and install from Rockwell yourself. Studio 500 does not need Rockwell software for its own EtherNet/IP path
or the emulator.
