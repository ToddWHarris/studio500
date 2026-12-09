# Studio 500 View

Studio 500 View is the HMI module of the Bartlow Enterprises Studio 500 suite: a screen designer (`--design`) and a panel
runtime for MicroLogix 1100 / 1400 class PLCs. Start it from the Launcher (View tile) or on its own.

## Build and run
From this folder (`view/` in the studio-500 repo), with the .NET 10 SDK:

    dotnet build src/Studio500.View.slnx -c Release
    dotnet src/Studio500.View/bin/Release/net10.0/Studio500.View.dll --design
    dotnet src/Studio500.View/bin/Release/net10.0/Studio500.View.dll --project projects/Sample-Station.hmi.json

The suite setup scripts (`dev/setup.ps1`, `dev/setup.sh`) build View with the rest of the suite. In the repo layout the build
also links the suite automation port from `../src` (Studio500.Core / Studio500.Desktop); without it View builds without the
automation port. Pass `-p:SuiteSrcDir=<suite>/src` when the suite src folder is somewhere else.

Self-contained publish (the target needs no .NET): `tools/publish.sh win-x64` or `tools/publish.sh linux-x64`.
The output folder is `publish/<rid>/View`, the `View/` folder that sits beside the Launcher in a suite release.

## Projects
- New: Designer, File, New Project. A new project starts with no users (or a default admin), an empty never-write
  list, a loopback emulator endpoint (127.0.0.1:44838) and a blocked real-PLC endpoint for each address in
  plc-access.json `hmiBlockedRealPlcHosts`.
- Import: open a folder project (`NAME.hmi.json` + `NAME/`) or an `.s5v`. `--migrate DIR --out FILE.s5v` converts a
  folder project to an `.s5v`; `--compile FILE.s5v` builds the panel runtime file `.s5r`.
- `projects/Sample-Station` is a generic, made-up example cell (60 tags, 9 screens, PIN and CONFIRM popups), written by
  `tools/make_sample_station.py`. It runs against the Studio 500 emulator on 127.0.0.1.

## PLC safety
- Loopback (127.0.0.1) is always allowed. Any other PLC address is read only unless the suite's `plc-access.json`
  lists it in `allowedWriteIps` (and not in `blockIps` or `hmiBlockedRealPlcHosts`). Default: no writes.
  Location: `STUDIO500_PLC_ACCESS`, else `%APPDATA%\Studio500\plc-access.json` (Windows) or
  `~/.config/studio500/plc-access.json` (Linux).
- View never writes I, O or S files, and refuses every address in the project's own never-write list.
- Example addresses in this repo use 192.0.2.x (RFC 5737 documentation range).

## Data folders
User data (retentive HMI tags, clock offset, recent files): `%LOCALAPPDATA%\Studio500\View` (Windows) or
`~/.local/share/studio500/view` (Linux). An older View data folder is still read when only it exists. Environment
overrides use the `STUDIO500_VIEW_` prefix; an older prefix is read as a fallback (names in `src/Studio500.View.Comms/LegacyNames.cs`).

## Tests
`tests/run-offline.sh` (Linux, after a Release build; the GUI checks need `xvfb-run`). No PLC and no network: every
check runs on temp copies of the sample. Checks that need a PLC project file (.s5l) skip unless
`STUDIO500_VIEW_TEST_S5L` points at one.

## File formats
The project format ids `jachmi-project/1` and `/2` and `jachmi-symbol-manifest/1` stay as they are so existing
projects keep opening. The scrub guard allows exactly these ids wherever they appear.
