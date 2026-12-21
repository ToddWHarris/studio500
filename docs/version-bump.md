# Studio 500 component version bump

Each Studio 500 component has its own revision constant and its own build date. They do not have to move together. The suite name comes from `StudioProduct.Name` ("Studio 500"). The suite `Version` in `src/Directory.Build.props` (and `StudioProduct.Version`) is the shared assembly version for Studio500 projects; it is not what About, Help Contents, `--version`, or OPC UA BuildInfo show as the component revision.

## Starting revisions

Independent component revisions start at 1.0.0 (including the emulator, which was already assembling as 1.0.0).

| Component | Constant | File | How it is shown |
| --- | --- | --- | --- |
| Logic | `LogicRevision.Version` | `src/Studio500.Desktop/LogicRevision.cs` | Help > About, Help > Contents header |
| Admin Settings | no separate revision (shares Logic's, same assembly) | `src/Studio500.Desktop/LogicRevision.cs` | Launcher Admin Settings button. Setup and its revision were retired in Dec 2026 |
| Server | `ServerRevision.Version` | `src/Studio500.Server/ServerRevision.cs` | `Studio500.Server --version`, OPC UA BuildInfo (`SoftwareVersion`, `BuildNumber`, `BuildDate`) |
| Verify | `VerifyRevision.Version` | `src/Studio500.Ladder.Verify/VerifyRevision.cs` | `Studio500.Ladder.Verify --version` (CLI only; no window) |
| Emulator | `EmulatorRevision.Version` | `Tools/Studio500Emulator/src/Studio500Emulator/EmulatorRevision.cs` (in a bench checkout: `bench/emulator/...`) | Help > About, Help > Contents header, faceplate, log / process title, `--version` |
| Launcher | `LauncherRevision.Version` | `src/Studio500.Launcher/LauncherRevision.cs` | Help > About, Help > Contents header |

Build date is the local calendar date stamped at compile time as assembly metadata `BuildDate` (`yyyy-MM-dd`). Logic and Admin Settings share the `Studio500.Desktop` assembly, so they share a build date, but their version constants stay independent.

## How to bump a component

1. Change only that component's `Version` constant (for example `1.0.0` to `1.0.1` or `1.1.0`).
2. For the emulator, also set `<Version>` in `Studio500Emulator.Ui.csproj` (and the host csproj, if it has one) to the same number, so the assembly informational version stays in step. Do not change `src/Directory.Build.props` `<Version>` unless you mean to bump the shared Studio500 assembly version.
3. Rebuild that component. The build date updates automatically.
4. You do not have to bump Logic, Server, Verify, Launcher, or the suite when only the emulator changes, and the other way around.

Instruction Help stays in Studio 500 Logic only.
