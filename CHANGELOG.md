# Changelog

Dates are 2026. The suite snapshot is Logic 1.22.0, Verify 1.4.6, Emulator 1.4.3, Server 1.2.0, Launcher 1.3.0 and
View 0.4.17. Release packages are named by build date and commit (for example `2026.12.8+g<commit>`).

## Unreleased (28 Dec 2026): emulator two-address-field data-table writes

- View tests: the visibility render test waits for hit testing to become ready before checking the buttons.
- Emulator: PCCC 0xA9 typed writes with two address fields now write to data-table files. They are refused while a download is open. Online-edit 0xA9 requests (type 0x65) keep their previous handling.

## Unreleased (25 Dec 2026): Machine Sim indicators and Operator Console layout

- Machine Sim: read-only pilot lights on B: bits and numeric readouts on N: words, read live through the emulator.
- Operator Console: a named group can be drawn as a full-width row below the station columns, with compact read-only pilot and readout cards.
- Operator Console: Edit Layout lets you drag each control card, group box and panel to any spot on a snap-to-grid canvas. Save Layout writes the positions into the sim file, and Reset Layout returns to the automatic layout. Controls do not write to the PLC while layout editing is on.

## Unreleased (23 Dec 2026): ladder, emulator and Operator Console updates

- Logic: Toggle Bit on the ladder right-click menu, offline and online (online on the loopback emulator only).
- Emulator: PCCC reads and writes of expansion I/O by flat word number (the addressing the HMI driver uses).
- MicroLogix 1400: ST string file, indirect addressing and branch encoding fixes for downloads and uploads.
- Operator Console: mouse wheel and keyboard (Up, Down, Page Up, Page Down, Home, End) scrolling, independent minimize, masonry layout.
- Verify 1.4.6.

## Unreleased (8 Dec 2026): first public-clean source

## Unreleased (21 Dec 2026): emulator renamed

- The emulator projects, assemblies, namespaces, solution, scripts and docs named `Ml1100Emulator` are now `Studio500Emulator`, because the emulator runs both MicroLogix 1100 and MicroLogix 1400 controllers. MicroLogix 1100 support is unchanged.
- The Launcher, station start and running-status indicator look for `Studio500Emulator.Ui` first and still find an install that uses the old `Ml1100Emulator` names as a fallback. The old names can be dropped once every install is redeployed.

- Operator Station (17 Dec 2026): station boxes and cards wrap onto the next row instead of running off the right edge. A momentary control can use the OptoTouch START pad style (press and hold with the mouse or [Space]). New cosmetic panel items are drawn only and have no PLC I/O. The E-stop is restyled as a red mushroom head on a yellow EMERGENCY STOP plate, with the same latching behavior. No version number change.

<!-- legacy-names:begin -->
### Renamed (compatibility renames, see "Upgrading from an earlier build" in the README)

- Product and code: the former product name is now **Studio 500** and the View (HMI) app is now **Studio 500 View**. Projects, assemblies,
  executables, namespaces, solutions, config files and scripts use the `Studio500` names.
- The OPC UA namespace of the former product is now `urn:bartlow-enterprises:studio500`. The server application
  name is now `Studio500.Server`, and its product URI is `urn:bartlow-enterprises:studio500:server`.
- The Windows service of the former product is now `Studio500Server`.
- The emulator debug JSON field that carried the former product name is now `studioAddition`.
- The sample emulator station id is now `emulator-station-a`.
- Environment variables with the former product prefix are now `STUDIO500_*` (View: the former HMI prefix is now `STUDIO500_VIEW_*`). The old names are
  still read as a fallback.
- The per-user folders named after the former product and HMI are now `studio500` and `studio500/view`. An existing old folder is still
  used when no new one exists.

<!-- legacy-names:end -->

### Added

- Studio 500 View 0.4.17 is part of the source tree (`view/`), the release layout (`View/`), the setup and start
  scripts, the Windows installer script and the Linux `.deb`.
- Launcher: the Machine Sim tile passes the running emulator's real admin port, or says why it cannot.
- Machine Sim has its own icon (Launcher tile, Windows shortcut, `.deb` menu entry).
- Release packaging: `dev/package-release.sh` builds the win-x64 zip, the linux-x64 tarball and the `.deb`.
  `dev/installer/windows/studio500.iss` is the Inno Setup script. Packages are unsigned.
- Scrub guard (`eng/ScrubGuard.targets`) fails the build on customer names, private-network addresses and station or part
  names, in `src/`, `emulator/`, `view/`, `dev/` and `docs/`.

### Changed

- `plc-connections.json` now lives in the per-user config folder (`%APPDATA%\Studio500` on Windows,
  `~/.config/studio500` on Linux). A copy found at an old location is copied there once. The old file is left in place.
- The ML1400 (1766) download write lock no longer has a built-in address. The allowed Channel 1 address is the
  `ml1400Channel1Ip` key in `plc-access.json`. Unset means the 1766 download is blocked with a message that names the key.
- Example PLC and station addresses are RFC 5737 documentation addresses (`192.0.2.x`). Set your own.
- Names of people and ticket ids were removed from code comments, user-visible text and check labels.

### Removed

- Customer station tests, fixtures and project files (none are shipped).
- Verify checks that stated facts about one real station (slot cards, force sections, I/O text, counts). Checks that
  load, round-trip or compare generic fixtures stay and skip when the fixture is not on the machine.
