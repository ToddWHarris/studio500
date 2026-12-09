# Studio 500 release notes

This file lists shipped component revisions.
It does not invent features. Dates are America/New_York.

## Machine Sim release (5 December 2026), shipped in Logic 1.21.0 and Verify 1.4.4 (release candidate, not deployed) (with the Setup consolidation, the Logic editor groundwork 1.14.0, read-only .RSS opening, Trends, Find/Replace and data monitor, and online edit guard rails)

Demo build. Tested headless (Verify, Xvfb window drivers against the loopback emulator). Never clicked by a person: see the list at the end.

- Machine Sim: **Add input behavior...** wizard. A person picks an input from the project's real I/O (embedded and expansion slots) and chooses what drives it: a switch flipped by hand, a follower of a PLC output or bit with on and off delays, a timer blink, a single pulse after a trigger, or on while a step number is reached. A plain sentence shows what the sim will do. The wizard writes ordinary devices and rules and keeps a Behaviors list for Change and Remove. How-to: docs/machine-sim-howto-build-a-sim-20261205.md.
- Machine Sim: plain-language Checks panel (each problem names the row and says what to fix); **Save, load and run** (check, save, load into the emulator on 127.0.0.1, run); the Operator Station picker follows the saved file; the master FAULT ENABLE switch is no longer counted as an active fault ("1 FAULT ACTIVE" on a clean sim).
- Machine Sim and Operator Station: **I/O modules** view. One card per slot from the project I/O config, one lamp per point. Lamps are live from the emulator's GET /io (Emulator 1.4.0, inputs and outputs), with the older /sim/outputs and sim switch states as fallback.
- <station>-presence-atlaspulse.sim.json: D02 fix (Atlas OK now also pulses O:0/10 on a rule of its own, so part JOB-C passes its self-test).
- Verify 1.3.0: new sections for the behavior wizard, the I/O module view and GET /io parsing.
- Release integration (5 Dec 2026): this build merges the 1400 write-switch codec work (Core and Ladder 1400 codec the Emulator 1.4.0 builds against), a set of open-issue fixes (version text message, case de-dupe; the Setup config path helper is dropped because Setup is retired), the Studio 500 Setup work (Launcher 1.3.0, Server 1.2.0: Admin Settings, Topics, PLC List), the ladder editor groundwork and read-only opening of an RSLogix .RSS (File > Open). Verify 1.4.0 adds sections 21y (logic editor), 23 (.RSS reader), and the sim, I/O view and behavior checks.
- Logic 1.15.1: the controller sidecar (NAME.controller.json) keeps an optional `serial` field when Logic saves, so the serial Emulator 1.4.1 uses for that program is not wiped (from the Emulator 1.4.1 patch).
- Logic 1.16.0: Tools > Trends (Trend window with up to 8 pens, Histogram window, CSV export, definitions saved in the project) Read only: PCCC reads, no writes. Verify section 21z. Not yet checked against the bench 1400 (the build machine cannot reach it; run Studio500.Trend.Check --bench from a laptop on the bench network).
- Logic 1.17.0, integration round 2 (5 Dec 2026):
  - Search > Find, Find Next, Replace (addresses only, checked first, one undo step), Cross Reference of the selection; data file Columns and Usage; View > Forces (Force List with Remove All). Verify section 25 (it was 24 on that branch).
  - Online edits: target policy. The loopback emulator is allowed (EMU1 or an Emulator 1.4.1 generated EM serial). A real PLC is refused as "not yet bench verified" unless its catalog and serial are on the allow list, and the allow list ships EMPTY (no online-edit-allow.txt is installed). Guard rails on mode, fault and revision, upload compare after Assemble and Cancel, and studio500-online-edit.log. Verify section 24. Accept, Test and Assemble frames for a real 1400 are not proven.
  - Verify 1.4.1: Verify --sim works on a flat install (versions from the assemblies, station samples beside Verify). Studio500.Trend.Check is in the solution.
- Logic 1.18.0, integration round 3 (5 Dec 2026): Tools > Compare (two .s5l, a project against a read-only .RSS or an upload folder; writes nothing), Search > Goto (Ctrl+G: file:rung, address, data table element, symbol), and .s5l auto-backup with crash recovery (prompt on next open: Recover, Open last saved, Discard). Verify section 26 (--compare-goto). Verify 1.4.2.
- Logic 1.19.0, round 4 (5 Dec 2026): File > Print / Reports (PDF by our own writer), CSV / .EAS / .ERP export, import with a preview diff as one undo step. Verify --reports and section 21za.
- Logic 1.20.0, integration round 5 (5 Dec 2026): RSLinx Classic (OPC DA) comms path as a selectable alternative to our own stack (Windows), monitor-only refusal of online edit, forces, downloads, upload, channel config and Trend on an RSLinx topic. Verify 1.4.3, section 21aa. The station A fixture for --dtm-online and 1.6.4 is --slc / --stationA, STUDIO500_STATION_SLC, or a bundled sample (samples/<station>/ or data/), never a machine-only path.
- Logic 1.21.0, integration round 6 (5 Dec 2026, release candidate, not deployed): File > Print / Reports ladder scale 100, 75, 60 and 50 percent, default 60; Tools > Compare data values, I/O and processor, force tables, side-by-side rung view and a read-only Compare view window for a project that is not open, plus I/O and force data read from a read-only .RSS and an upload folder; ML1400 upload folders open in Logic and Compare, with unproven instructions kept as read-only placeholders that refuse edits, Save As and download. Verify 1.4.4.
- Logic 1.22.0, integration 7 Dec 2026 (built on the 1.21.0 release candidate): .RSS complete read (processor, I/O configuration, data table values, forces, function files, .SLC and .EAS text) and lossless Save As .s5l; File > Save As a NEW .RSS from a project read in full, writing rung titles and comments, symbols, address descriptions and output text only, never the source .RSS or an original; eleven instructions AND, OR, XOR, NOT, NEG, ABS, SQR, TOD, FRD, SCP and CPT, ST and M0/M1 operands, one-operand SLC 500 OSR. Verify 1.4.5 (section 23 write checks, section 24 instruction checks). Not proven by an RSLogix export: the ST and M .SLC forms, the IC500DMO opcodes (those 5 rungs stay unloaded), CPT with more than one operation, carry on NEG, SCP and CPT, palette slots of ABS, CPT, TOD and FRD. An .RSS written by Studio 500 has not been opened in RSLogix 500 yet.
- Headless demo self-test in tools/demo-selftest/ (per-part drivers, wizard driver, step-through driver).

## Logic 1.12.2, Verify 1.2.14 (1 December 2026)

Tested headless only (Verify). Not deployed in this package. Live right-click and chrome on a laptop and the bench PLC are scheduled separately.

- Right-click on a bit instruction operand (for example OTE O:0/4 or XIC I:0/0) now shows Force On, Force Off and Remove Force in the operand context menu, online on a real PLC and on the loopback emulator. Those items use the same guarded path as the Force Table: Engineer login, per-action confirm and the RSLogix caution, Cancel sends nothing, write log. The 1.12.1 bench miss was a hit-region bug: the word address and bit number under a contact or coil were marked as description, so the click opened the rung menu (Cross Reference) and never added the force items. Those bands are now operand hits. A leftover description-classified I/O bit still opens the operand menu.
- Offline project: the three items stay visible, as they already did. The action that would be a no-op is greyed (the current force state). They are not hidden.
- Chrome: "Forces Disabled" is not shown when no forces are installed, including a FRN 9 processor where S2:1 is 0x26 (bit 6 clear, bit 5 set). Enabled/Disabled text is shown only when forces are installed (S2:1 bit 6). The Enabled/Disabled wording then comes from bit 5. Captured values: 0x26 none installed; 0x66 installed and enabled. The bar then shows "Forces Installed / Forces Enabled", both green, as in the RSLogix capture notes. The Force Table status line uses the same rule ("Online. No Forces" at 0x26; "Online. Forces Installed / Forces Enabled" at 0x66).
- Verify 1.2.14: section 21v checks the layout hits, the operand-menu routing, ChromeTexts / StatusLine for 0x26 and 0x66, and that the live bar uses ForcesInstalled and ForcesEnabled (not EnabledReadout of Installed).

## Logic 1.12.1, Verify 1.2.13 (1 December 2026)

RSLogix 500 force frames from the owner's 1 Dec 2026 capture on the bench MicroLogix 1100, decoded from the capture. Tested headless only (Verify). Not deployed in this package.

- Force On, Force Off, single Remove Force and Remove All keep the same PCCC bytes Logic already sent. Force Off (A 0, B 0) and single Remove Force (A 0, B = mask) were inferred in 1.11.1 and are now confirmed on the wire (frames 13299, 14276, 28280 and the Force On / Remove All frames listed in that report).
- The "inferred" and "not real-PLC verified" wording is gone from those commands. Stale comments that said Force Off and Remove Force go to the emulator only are corrected.
- Remove All asks, with Yes and No: "Are you sure you want to remove all FORCES in the processor?" Yes sends 0F 63 0F. No sends nothing.
- Enable Forces and Disable Forces are greyed on the MicroLogix 1100 and 1400 in every context Logic supports: offline project editing, the loopback emulator, and a real PLC. The tooltip and status note is "Not available on MicroLogix 1100/1400, as in RSLogix". 0F 41 is never sent. This matches the owner (those commands are not an option on the 1100 or the 1400) and RSLogix. The earlier click-to-explain dialogs are replaced by the greyed control and that tooltip.
- Verify 1.2.13: section 21u checks the eight captured request frames (same TNS as on the wire) and that Disable/Enable never send.
- Engineer login, the write log, and the writable set for other commands are unchanged. Force On / Off / Remove still show the RSLogix caution before they are sent.

## Launcher 1.2.2, Verify 1.2.10 (30 November 2026)

Tested headless.

- When the Launcher itself runs with --automation-port N (or STUDIO500_AUTOMATION_PORT=N), each app it starts from a tile or row gets its own automation port:

  | App | Port |
  | --- | --- |
  | Launcher | N |
  | Logic | N+1 |
  | Emulator | N+2 |
  | Server status window | N+3 |
  | Machine Sim | N+4 |
  | View (Designer or HMI runtime) | N+5 |
  | Setup | N+6 |

  The headless Server has no automation port and gets none. View gets its port only when it is 0.4.5 or later.
- Without the Launcher port nothing changes: no flag is passed and the apps start as before. A child never inherits the Launcher's own STUDIO500_AUTOMATION_PORT.
- Same rules as the automation port above. Every child port listens on 127.0.0.1 only, and prompts are never answered for you.
- GET http://127.0.0.1:N/children lists each app, its port, its pid, whether it still runs, and whether the port listens. GET /help lists children.
- Port already in use:
  - The app starts without a port.
  - /children says which port and why (the earlier copy of that app still holds it, or another program does).
  - The message goes to the Launcher's stderr.
  - Nothing is stopped.
- Pressing a tile again while that app runs starts nothing new, and the app keeps its port. After the app closes, its port is free and the next press gets the same number again.
- Verify 1.2.10: checks in section 21s (ChildPorts unit checks and source checks). End to end on a local display: tools/check-launcher-child-ports.sh.

## Logic 1.12.0, Emulator 1.3.0, Verify 1.2.9 (30 November 2026)

Tested headless on the loopback emulator only; not real-PLC verified.

- Online edits work against the Studio 500 Emulator for both the MicroLogix 1400 (1766) and MicroLogix 1100 (1763) models: Start Rung Edits, Insert Rung, Delete Rung, Accept Rung, Test Edits, Untest Edits, Assemble Edits, Cancel Edits and Cancel Rung Edits, from the Edit menu and the rung right-click menu.
- Behavior and words come from RSLogix 500 help 199373, 199375, 199378, 199379 and 199381 and 1766-UM001P ch. 7:
  - Lowercase e, r, i and d markers show while a rung edit is only in Logic. Upper case I, R and D show once the processor has the edit.
  - Before Test Edits, R and D rungs still run and I rungs do not. During testing the I rungs run and the R and D rungs are ignored.
  - Untest Edits goes back to the state before testing.
  - Assemble Edits keeps the I rungs and removes the R and D rungs. It cannot be undone.
  - Cancel Edits removes the I rungs and keeps the R and D rungs.
  - The status box shows Edits Present or No Edits.
- In Program mode an online edit takes effect as soon as it is accepted, with no markers. Several pending edits across several LAD files are allowed.
- Online edits keep the 1766-UM001P ch. 7 limits:
  - Data tables cannot change size or be created, so Extend the data file is refused during an online edit.
  - No program file can be created.
  - The ML1400 refuses MSG, PTO and PWM rungs in RUN.
  - The RUN key switch refuses online edits.
  - A download is required first.
  - One programming device at a time.
- Each command that sends to the processor asks Send / Cancel first and needs an Engineer login. Allow Online Edits cleared in Program File Properties refuses online edits to that file (help 208629).
- After Assemble or Cancel, the open project takes the processor's ladder and is marked changed. A power cycle or a reconnect reads the processor's pending edits back.
- Emulator 1.3.0: the processor keeps the edit zones (shared model Studio500.Ladder/OnlineEditZones.cs). New loopback admin routes:
  - GET /online-edit
  - POST /online-edit/accept, test, untest, assemble and cancel
  - GET /program/slc (upload as .SLC text plus zones)
  - POST /power-cycle
- Automation port: online-edit/state, start, delete, accept, test, untest, assemble, cancel and cancel-rung. place works online inside an online rung edit.
- The real bench MicroLogix 1100 keeps the previous PCCC 0xA9 online edit session unchanged. Untest and Cancel are still not captured from RSLogix. No online edit PCCC frame is sent to any 1400.
- Tests:
  - Verify 1.2.9 1866/0, with 46 new online-edit checks in section 21f2.
  - Emulator tests 162/0, with 10 new.
  - End to end through the automation port on the 1400 demo copy: 32/0.
  - The 1100 regression: 13/0.
  - Scripts are in docs/pl17-online-edit-e2e/.

## Logic 1.11.1, Verify 1.2.8 (30 November 2026)

- Forces are open to a PLC on the PLC write allowlist, by decision of 30 Nov 2026: Force On, Force Off, Remove Force, Remove All Forces and Disable Forces. They still need an Engineer login, and every one still shows the RSLogix caution ("All force functions can result in sudden machine movement...") with OK and Cancel.
- The rest of the 11/25 writable set is unchanged. Downloads, mode changes and Clear Fault rules are unchanged.
- Force Off and Remove Force use a layout worked out from the captured Force On; the prompt says so until the bench test proves it.
- Disable Forces online sends the DF1 manual's disable forces command (1770-6.5.16 p.7-6). It was not captured from RSLogix. The MicroLogix 1100 keeps forces always enabled (S:1/5), so the processor may refuse it; Logic shows the processor's answer.
- Enable Forces still only explains that forces are always enabled on the MicroLogix 1100.

## Logic 1.11.0, Verify 1.2.7 (30 November 2026)

Tested headless only. Linux was not touched. Words from RSLogix help 199367, 199352, 199640, 199349 and 199875.

- Right-click an instruction: Insert New Branch (an empty branch to its left) and Append New Branch (to its right).
- Branch icon at the front of the User tab: an empty branch to the right of the highlighted instruction; on a branch leg, a nested branch.
- Right-click a branch leg's left corner: Cut, Copy, Paste, Delete, Append Instruction, Append New Branch (a nested branch inside the leg), Extend Branch Leg Up, Extend Branch Leg Down. Delete removes the leg and all instructions on it.
- Right-click the right leg: Cut, Copy, Paste, Delete (the entire structure, nested and parallel branches included), Move Branch End Point. Move Branch End Point shows letters A, B, C on the rung and a Target Letter dialog asks which one.
- Drag the right leg: red boxes show where the branch end can go, the one under the pointer turns green. The left leg does not move.
- Drag a lower leg's left corner: small boxes move it up or down among the parallel legs, big boxes put it in series at that point.
- Limits from help 199352: nested branches up to four, parallel branches up to 75.
- Not confirmed against a running RSLogix 500 (no capture): the order of the branch menus, the Target Letter dialog layout, where the Branch icon sits on the toolbar, what Paste of a single leg does, and whether Extend Branch Leg Up is offered on the top leg (Logic greys it: the top leg is the rung). Logic has no Instruction Selection dialog, so Append Instruction points to the instruction bar.
- Verify 1.2.7: checks in section 21s. Logic window check: --check-branches.

## Logic 1.10.0, Launcher 1.2.1, Server 1.1.1, Emulator 1.2.2, Verify 1.2.6 (30 November 2026)

a local automation port so a script can drive Studio 500 the way a person does. Tested headless only. Linux was not touched.

- Off by default. Start an app with --automation-port N (or set STUDIO500_AUTOMATION_PORT=N) to turn it on. It listens on 127.0.0.1 only and answers JSON. GET http://127.0.0.1:N/help lists the commands.
- Every app (Logic, Machine Sim, Setup, Launcher, Server, Emulator window): windows, window/press (a real button, Launcher tile or row), window/type, window/check, menu (by its path, for example Comms > Go Offline), screenshot.
- Logic: state, open, select, rung/insert, place (an instruction and its address through the real palette and instruction dialog), rung/accept, rung/cancel, verify, save, online, offline, download, mode run / program, force, read. Message boxes are never answered for you: dialogs lists them and dialog/press answers them.
- Safety: download, mode change and force run only to a loopback (127.0.0.1) target. While Logic is online to a real PLC, the port is read-only. The writable set and roles still apply.
- Emulator window: state (the same as the admin API /health). The emulator's own admin API on 127.0.0.1 is unchanged.
- View is not included: View is a separate app with its own release notes.
- Verify 1.2.6: checks in section 21s.

## Logic 1.9.0, Emulator 1.2.1, Verify 1.2.5 (30 November 2026)

Tested headless on the loopback emulator only; not real-PLC verified. Linux was not touched.

- Logic 1.8.1: right-clicking an instruction no longer fails with "Requested value 'Del' was not found". The menu still shows the RSLogix shortcut text (Del, Ins); the key gesture uses the full key name. If a menu ever fails to build, the problem is logged and the rung menu opens instead.
- Logic 1.8.2: the ladder fills the editor width. Both rails stretch to the window edges at every zoom and window size, outputs stay right-justified against the right rail, and every rung shares one right rail. Print and export keep the standard rung width.
- Logic 1.9.0: forces online. Right-click an I/O bit in the ladder for Force On, Force Off and Remove Force (RSLogix help 199549, 204756). The ladder marks a forced instruction with an amber box and Forced On / Forced Off (the exact RSLogix look was not captured). Online, the Force Table and the ladder show the processor's force table, read the way RSLogix read it. The Force Table shows one short status line (Forces Enabled / Disabled, Forces Installed / No Forces) and the RSLogix caution, with no capture or frame notes. Enable Forces explains that forces are always enabled on the MicroLogix 1100 (1763-RM001D p.469); Disable Forces explains it waits for a bench capture. Nothing is sent for either.
- Forces limits: forces work on the loopback emulator. To the real bench PLC, forces stay closed by the writable set (decision of 25 Nov 2026) until the owner lifts it. Even then, only the captured Force On and Remove All Forces go to a real PLC; Force Off, Remove Force and Disable Forces need a bench capture first.
- Emulator 1.2.1: one force store (forces set through the admin API, Machine Sim or PCCC all read back the same), Force Off and remove-one force, and S:1/6 Forces Installed in the S2 data file follows the force tables.
- Verify 1.2.5: section 21s checks for the items above. Logic window checks: --check-rung-menu, --check-full-width, --check-forces.

## Logic 1.8.0, Launcher 1.2.0, Emulator 1.2.0, Server 1.1.0 (27 November 2026)

Siemens TIA Portal V15.1 dark palette across Studio 500 Launcher, Logic (including Machine Sim), Emulator, and Server, to match View 0.4.0.

Dark chrome uses deep navy #1B2030 (window background, menu, toolbar, left sidebar, top and side chrome), medium navy #282F47 (status bar, bottom bar, section headers, input and dropdown backgrounds, inactive tabs), and slate-blue #3C4561 (active tab, hovered and selected rows, elevated cards and tiles). The TIA accent orange #FF8000 is the focus ring, selection indicator bar, and ladder selection outline in dark mode. Steel-blue #325996 is the secondary highlight and strong border. Primary text is #F0F2F7, muted or hint text is #B8C2D8, and subtle borders are #4A5578. Dark surfaces do not use pure black or the old bright navy #0D326A / #0A274F.

The ladder workspace stays a slightly darker navy (#161A26, not black) with light rails, addresses, and comments so rungs stay high contrast. Instruction selection is a TIA orange outline in dark mode and a black outline in light mode.

The Server status window starts a fresh session log when it launches the headless Server, so the log view tails the active run rather than a leftover bench log.

Verify 1.2.3 adds TiaThemeChecks (section 21r) for the palette tokens and version needles.

Not real-1400 verified.


## Launcher 1.1.16 / Server 1.0.7 (27 November 2026)

Logic stays 1.7.12 and Emulator stays 1.1.6 (no source change). N33 from the owner's v9 pass (27 November 2026).

Clicking Start in Studio 500 Server failed with "Station 'Emulator station A' has no tag map file", and Start Station left the Server stopped. If the selected station has no tag map file (or the named file is missing), the Server resolves a real existing project JSON: setup.json beside the connections list, a project JSON next to the active station .s5l / machine folder, or the shipped emulator-test.json / bench-mint.json. Tags are never invented. The station IP and port (or --plc-ip / --plc-port) are applied in memory so a fallback map polls the selected or started station. Start Station (Launcher and Logic) starts or attaches Studio500.Server after the emulator is in Remote Run, pointed at 127.0.0.1:44838. An already running Server is attached; a second Server is never started. The status window attaches to any running Studio500.Server. Log lines wrap (TextWrapping.Wrap) and can scroll horizontally. The default window size is 640x440 and stays resizable. Verify ServerStatusChecks needles match the current source (The headless Server no longer, liveSessions). Tested headless on loopback only; not real-PLC verified.

## Logic 1.7.12 (27 November 2026)

Launcher stays 1.1.15 and Server stays 1.0.6 (no source change in this pass). From the owner's v8 pass: L3a Cross Reference jump landed on the rung but did not show a selection on the specific instruction.

Root cause: after a Cross Reference jump, SelectOperand correctly selected the instruction and operand address, but the ladder paint path drew a black instruction outline only when a hit had Address == null. Instruction body hits always store the first operand in Address, so a jump (which always sets SelectedAddress) never drew a border. The only remaining visual was an address-text highlight, and that was skipped when the displayed address and the hit address differed (for example T4:3/DN on a TON T4:3). The rung number still highlighted, which is why the editor appeared to jump to the rung only.

Fix: the selected instruction always gets a black outline on its body hit (not description hits). Matching address text is still highlighted, including parent/child addresses. JumpIndex resolves T4:3/DN to the TON (or similar) on T4:3. The jump re-applies selection, scroll and ladder focus after layout and after the Cross Reference window folds (Activate had been able to take focus off the ladder). A relayout rebinds the selected element if program objects were replaced.

Local check: Studio500.Desktop --check-xref-jump <station.s5l> opens the real project, uses Go to Rung on a cross-routine occurrence (and a branch occurrence when present), and asserts the active file, selected rung, exact mnemonic plus address, a visible instruction selection border, and ladder focus. Not real-1400 verified.

## Launcher 1.1.15, Server 1.0.6 (27 November 2026)

Logic stays 1.7.11 and Emulator stays 1.1.6 (no source change). Owner request, morning of 27 November 2026. Tested headless only in this pass.

The Launcher Server tile opens a small RSLinx-style Server status window, centered on the screen (WindowStartupLocation.CenterScreen and WindowCentering on the working area). It follows the Studio 500 dark/light theme and shows:

- Running or Stopped, with the shared 2x2 green running-status indicator (animates only while the OPC UA listener is up; dim when stopped)
- Endpoint, port and PID from the live Server (status file, run-state/server-<pid>.json, or the running process). When the Server is stopped these show "-" or "Not running"
- Connected clients: the real OPC UA SessionManager count and names when the Server publishes them, otherwise the real number of established TCP connections on the listen port. 0 when none are connected. Counts are never invented.
- A monospaced live tail of the real Server log, auto-scrolled to the latest lines
- Start, Stop and Restart. Start is enabled when the Server is stopped. Stop and Restart are enabled when it is running. Stop asks the Server to exit cleanly (stop file) and removes its run-state file. Restart is a clean stop followed by a start.

Opening the status window does not start the Server, and it attaches to a Server that is already running without starting a second one. A second click on the Server tile raises the open status window. Closing the status window ends the status UI (AppExit, no orphaned UI process) and leaves a running headless Server going. The headless Server no longer auto-starts the status window, so Start Station and --start-server stay silent. --start-server still starts or reuses the headless Server (with --no-tray).

Local checks: Verify section 21q plus Studio500.Server.Tray --check-status (real window: centered, Start, Running + PID + endpoint + log lines + 2x2 running + real session count, Restart, Stop, clean UI exit in under 2 s). Not real-1400 verified.

## Logic 1.7.10, Launcher 1.1.13 (26 November 2026)

Server stays 1.0.5 and Emulator stays 1.1.5 (no source change). Owner request.

Project Picker (shared ProjectPickerWindow.cs): one Studio 500 open window replaces the system file dialog. It is about 760x500, resizable, follows the Studio 500 theme and is titled "Open <Module> Project". Top bar: Up, Projects (the Projects folder), a clickable breadcrumb and a Filter... box (case-insensitive). Columns Name, Type, Size, Modified; folders first, then files, each alphabetical; only the module's file types are listed. Right-click a file: Open, Copy..., Rename..., Delete..., then Show in Folder. Copy and Rename ask for the new name in the picker, keep the extension and never overwrite (a name that differs only in case is refused too); Rename moves the Recent Files entry with the file. Delete shows the exact path with Delete and Cancel, Cancel focused and default, no typing; it never deletes folders and refuses files under original/, References, ~/References, the legacy View install folder and the file that is open now. Keys: Enter opens (or enters a folder), Delete asks to delete the selected file, Backspace goes up (not while typing in Filter), Escape cancels. Bottom bar: Browse system... on the left (the old system dialog, for files outside the list), Open and Cancel on the right.

Where it is used: Logic File > Open, the toolbar Open and the startup open (the Save changes? prompt still comes after a file is picked, so Cancel in the picker changes nothing). Machine Sim File > Open and toolbar Open (.s5s only, per the native-only Open standard; the Save changes? prompt is kept and an opened sim stays stopped). Launcher Open > Existing Project (.s5l, .s5s, .s5v, .s5r) and Open > View Project (.s5v, .s5r).

Recent Files: the file is placed under the user config folder even when that folder does not exist yet (it was written beside the working folder before).

Clean process exit: a Studio 500 process now ends when its main window closes. Before, a Logic process could keep running with no window on screen (Linux pid 78974): Avalonia ended the app only when the LAST window closed, and a Cross Reference window collapsed to its status bar tab is hidden, still open and no longer closed with Logic. Logic, Machine Sim, Setup and the Launcher now end when the main window closes; Logic closes every child window (data files, collapsed Cross Reference) and Machine Sim closes Operator Station and Sequence View; a hidden window can no longer keep the process alive; the run-state file is removed. Unsaved edits in another open module window are still asked about first (Save, Don't Save, Cancel). A local test script closes the main window through the window manager and checks the process is gone within 3 seconds and its run-state file is removed (Logic with a data file and a collapsed Cross Reference, Machine Sim with Operator Station, Setup, Launcher).

Local checks: Verify section 21n (picker rules) plus a real-window picker check (navigation, filter, Copy, Rename, Delete dialog with Cancel focused, a real delete in a temp scratch folder, Browse system..., keys, the Logic and Machine Sim open flows, no dashes, scratch cleanup). Not real-1400 verified.

## Logic 1.7.9, Launcher 1.1.12, Server 1.0.5 (26 November 2026)

Emulator stays 1.1.5 (no source change). .

Save changes?: in every editable module, closing with unsaved edits (window X, File > Exit, File > Close) or switching project (New, Open, Recent Files, Import, Close Project) asks "Save changes to NAME before you ACTION?" with exactly three buttons: Save, Don't Save, Cancel. Save saves first and goes ahead only when the save worked (a cancelled Save As or a failed save keeps the window and the edits). Don't Save goes ahead. Cancel, or closing the prompt, changes nothing. Covered: Logic (project, plus any open child editor with unapplied edits: Channel Configuration, I/O Configuration, Controller Properties, Configure Drivers, program file and data file properties, address description, rung comment, instruction editor), Machine Sim, Setup, the station editor, the Setup users dialogs and the Launcher settings. A dialog's own Cancel or Close button stays an explicit discard with no prompt.

Cross Reference: the ladder instruction right-click menu has Cross Reference right after Edit Description, offline and online; one address shows "Cross Reference - ADDR", several (MOV, EQU, ...) show a submenu, the clicked operand first. A data file right-click always uses the clicked cell's own address. Logic keeps one Cross Reference window: a new request retargets it (title and tab text too), brings it back from its collapsed tab and raises it above data file windows. Go to Rung from Cross Reference closes the open data file, S2 and force windows so the ladder is in front. The collapsed tab is an emerald pill (1.5 px emerald border, bold text, Restore marker).

Running indicator: the 2x2 glyph animates only while the thing is actually RUNNING. Logic: online, good poll and the processor in RUN (Remote Run or Run); offline and PROG are dim. Machine Sim: while the emulator reports the sim loop running. Server: while the OPC UA listener is bound. Shared run-state files `~/.local/state/studio500/run-state/<module>-<pid>.json` ({module, pid, running, mode, updated_utc}, heartbeat every 2 s, deleted on close; dead pids and files older than 15 s are ignored and pruned). Launcher tiles read those files (Emulator: GET /health run = true on its admin port; an older Server with no file: a listening socket), never a bare process, never the Launcher's own pid. Setup is never "running". Machine Sim opening a .s5s stays stopped / ready; only Start Station or the Run button starts the sim.

File > Recent Files on Logic (.s5l), Machine Sim (.s5s) and Setup (configs): the 5 newest for that module from the shared recent list (persisted), then Clear Recent (drops that module's unpinned entries; Launcher pins stay). Empty: a disabled "(No recent files)". A click goes through the Save changes? prompt first.

File > Close Project in Logic and Machine Sim, disabled with no project open: asks Save changes? when dirty, then Logic goes offline, drops any rung edit, closes its child windows and clears to the empty workspace; Machine Sim pauses a running sim (POST /sim/pause on the loopback emulator), closes the Operator Station and sequence panels and clears to an untitled sim. The window stays open.

Delete Project: Logic, Machine Sim, the Launcher and Studio500.Client have no Delete Project and no typed-name confirmation anywhere (Verify checks the sources). The only Delete Project dialog is in View (View repo, File > Delete Project), which still asks to type the project name; it is not part of this release.

Emulator and headless results only, not real-1400 verified.

## Logic 1.7.8, Launcher 1.1.11 (26 November 2026)

Server stays 1.0.4 and Emulator stays 1.1.5 (no source change in either).

Start Station: one click starts a machine. From the Launcher STATIONS row, or in Logic from Comms > Start Station, Tools > Start Station or the command palette (for the open .s5l's machine folder). It finds Logic/*.s5l (required) and Sim/*.s5s (optional) in `<Customer>/<Machine>/`, starts the Studio 500 Emulator on 127.0.0.1:44838 (admin 17651) with that program, or reuses the emulator already there (same program, or loaded through /program/load; never a second process), loads the .s5s through POST /sim/load (a run cache copy under ~/.cache/studio500/run, never written into the Projects folder), starts it with POST /sim/run and puts the processor in Remote Run (POST /mode). The Launcher then opens Logic with `--ladder <file.s5l> --online 127.0.0.1:44838`, so Logic opens online with no Go Online form and the Launcher stays behind it. In Logic it goes online at once with status-bar feedback. `Studio500.Client station list | plan | start` runs the same backend without a window.

STATIONS list in the Launcher: each `<Customer>/<Machine>` folder in the Projects folder is one row ("Customer / Machine", no paths) with a Start Station button when there is a .s5l, and Logic, Sim, View and Runtime pills for the files that exist (tooltip: the file name). Pills use the existing launch rules (.s5v opens the View Designer with --design, .s5r opens the View runtime without --design, plus --endpoint when one emulator runs). Recent Projects and Open are unchanged. The scan only reads.

Fewer popups on the local emulator: on the loopback emulator (127.0.0.1, EMU1 identity) a mode change (RUN / PROG / REM, PCCC or emulator API) and a data write (still only T and C .PRE) no longer ask for confirmation or show a "Sent" box; the status bar says what happened. The Toggle Bit real-I/O warning is skipped on the emulator. Machine Sim and Operator Station had no confirmation popups. Kept: every real-PLC write, mode change, Download, Clear Fault and Clear Processor Memory confirm, online rung edit confirms, force confirms, and delete confirms (rung, driver, station, user).

No editor login: Logic, Launcher, Machine Sim, Emulator and Server open and work with no login, like RSLogix 500. Removed from Logic: Tools > Log in..., Tools > Log out, Tools > Manage users..., the command palette Log in and Manage users, the Engineer-login gates and prompts before Download, Clear Fault, Clear Processor Memory, forces, online rung edits, test modes and Go Single Scan, the data-file "requires Engineer login (Tools > Log in)" refusals, and the user / role text in the status bar (now Online or Offline). Logic runs as the OS user (Engineer and Operator roles, no prompt). Setup > Tools > Users (shop-floor accounts for the View runtime) opens with no sign-in. Kept: the writable set (T and C .PRE only; I, O, S and F never written), the bench-or-loopback write switch, the write log (each line now ends with user=<OS user>) and the real-PLC confirmations. Logins stay at the View runtime; the OPC UA server user check and the Setup I/O Sim "Log in as Operator" (an OPC UA client sign-in to the server) are unchanged.

Emulator and headless results only, not real-1400 verified.

## Logic 1.7.7, Launcher 1.1.10, Server 1.0.4, Emulator 1.1.5 (26 November 2026)

Running-status indicator: the 2x2 green glyph from the Logic editor band (28x28, four 11x11 squares, 3 px gap, corner radius 3; #2ECC71 and #1F8A4C) is now one shared control in every module. Running: the lit square steps 0, 1, 2, 3 every 250 ms (Logic steps it once per good poll). Stopped, paused, offline or PROG: the static dim checkerboard at 55 percent opacity. Fault or comms lost: all four squares #8A94A1. Where it shows: Logic (editor band, unchanged look), Machine Sim (header row, from GET /sim/status on 127.0.0.1 once a second) and its Operator Station (toolbar), the Emulator window (header; RUN, PROG, major fault), the Launcher (a 20x20 indicator on the Logic, Server, Setup, Emulator, Machine Sim and View tiles, from a process scan every 1.5 s) and the Server tray (new menu item Server status, a small window with the indicator, listen address and sessions). Timers stop when their window closes.

Launcher View launches: a .s5v (Recent Projects, Open > Existing Project, Open > View Project, New Project > View) always opens the View Designer with --design (plus --endpoint 127.0.0.1:port when one emulator is running). A .s5r opens the View runtime panel without --design, and is listed in Recent Projects. The View tile now opens the Designer start screen directly (--design --window, no project), like Logic without a file; the View project chooser moved to Open > View Project.

Cross Reference (the owner L3): a click selects a row; a double-click, Go to Rung (new button, or right-click) or Enter goes to the rung and folds the window into a "Cross Reference: ADDR (N)" tab in the Logic status bar. Clicking the tab brings the window back. Refresh and Close are unchanged; Close removes the window and its tab.

Machine Sim station A Operator Station (the owner L5): the Machine Sim .s5s reader keeps the 4 operator inputs (E-STOP I:0/0, START_SIGNAL I:0/1, FIXTURE SELECT 4-position on I:0/15 + I:0.1/0, KEY_RESET I:0.1/1). The all-inputs panel seen on Linux came from the file, not the reader: Linux's Sim/<station>.s5s was made by the migration from a <station>.sim.json older than Logic 1.7.4 (14 inputs).

No login or auth code was changed in this release. Emulator and headless results only, not real-1400 verified.

## Logic 1.7.1 (25 November 2026)

Comms > Download can load the open program into a Studio 500 Emulator that is already running on loopback (127.0.0.1 only). The load uses the emulator admin API (POST /program/load, GET /program), the same ModelLoader path as starting the emulator with --slc. It is not the 1763 type 0x02 PCCC download, and it is not sent to a real PLC. Real 1766 and 1763 targets keep the existing PCCC path and refusals. Mode changes for this path use the existing POST /mode API, not PCCC. The confirm, Run-to-Program, Change Back to Run, and Go Online prompts are the captured RSLogix wording already in DownloadPrompts. The progress phase "Loading the program into the emulator" is Logic wording; it is not in the RSLogix string library. Ports 44819 and 17632 are not used.

The emulator itself is 1.1.1 when this API is present.

## Launcher 1.1.5 (25 November 2026)

The Emulator tile prefers `~/Bartlow/Tools/Ml1100Emulator/publish-linux/Ml1100Emulator.Ui.dll` over a stale `src` tree copy of `Ml1100Emulator.Ui.dll`. `STUDIO500_EMULATOR` still overrides every search path. A copy beside the launcher is still tried first after the override. The src tree remains a fallback when publish-linux is not present.

The View tile and `StartHmi` take `--endpoint` from a Studio 500 Emulator that is already running on loopback (the one the Emulator tile started, when that process is still up; otherwise a live 44838 station emulator, then the default 44818, then a single other loopback port). They no longer infer the port from the Logic program that happens to be open, and they do not silently use 44818 when no emulator is running. If none is running, the tile says so and does not start the HMI. Host is still 127.0.0.1. Ports 44819 and 17632 are not used.

## Logic 1.7.0, documentation field limits (25 November 2026, same version; staged, not deployed)

Hard input limits on every editable documentation field, each cap from the RSLogix 500 help or the Getting Results Guide (LG500-GR002J pp. 47-48), kept per field type. Address descriptions are five lines of 20 characters (not a 20-character total); the owner's Overwrite import on a .RSS copy (25 November 2026) showed a 27-character B3:0/0 description cut to "LOGIC EXPORT TEST AD" (20 characters) and a 30-character rung comment imported in full. Rung comments use a different cap: up to 64K characters (help 208599, 209167); the exact integer of 64K is an open question and lives in one named constant. Page titles are 80 characters; symbols 20; instruction comments five lines of 20; symbol group name 20 and description 80; program file names 10 and descriptions 50. Import of over-limit text is flagged in the program notes and shown in the UI; the imported bytes are kept and never silently cut. Export warns if any over-limit text is still present. Edits cannot create over-limit text (typing or pasting is stopped at the cap). Design section 16 has the limits table and citations.

## Logic 1.7.0, documentation database files (25 November 2026, same version; staged, not deployed)

Import picks up the RSLogix 500 documentation database ASCII export files beside the `.SLC`: `.EAS` (address symbols and descriptions), `.EIC` (instruction comments), `.ERP` (page titles and rung descriptions), `.ESG` (symbol groups) and `.NAM` (program file names), by the same name or the station prefix, in either case. Each is kept in the `.s5l` and written back on Export beside `NAME.SLC`, byte for byte when unchanged. The `.ERP` follows the rungs: inserting, deleting or moving rungs renumbers its records, and a changed rung comment rewrites its record, so the `.ERP` and the comments embedded in the `.SLC` stay in step. An edited symbol changes only its own `.EAS` row; a renamed program file changes only its `.NAM` record. Empty `.EIC` and `.ESG` files are written back empty. A file Logic cannot read is kept as imported and flagged. Checked on the owner's real exports for all 8 station programs (byte-identical round trip, `.ERP` matches the `.SLC` rung comments on every rung). Formats and sources: design section 16.

## Logic 1.7.0, F2 fix (25 November 2026, same version)

Rung comments are kept on Export (finding F2 resolved). Each rung keeps its own embedded comment block (`% TITLE/RUNG DESCRIPTION  ATTACHED TO:RUNG ... %`) through Save and Export, also when its instructions are edited and when rungs are inserted, deleted or moved; comments are no longer matched by rung number. A comment changed in Logic is written as a new RUNG block in the same form. An unchanged rung keeps its original text, including its `SOR` line, after renumbering. A matching `.EAS` beside the `.SLC` is picked up at Import (and Import works without one); Export writes `NAME.EAS` beside `NAME.SLC` whenever the project has one. Checked on copies of all 8 station SLCs (28 to 47 rung comment blocks each, all kept on the right rung). Not yet tried with an `.EAS` exported by RSLogix 500.

## Logic 1.7.0 (25 November 2026)

Native Logic project file, `.s5l`. Written lowercase; Open and Recent accept `.S5L` too. A `.s5l` is one zip file holding `project.json` (format `studio500.logicproject`, formatVersion 1), the working program as RSLogix 500 `.SLC` text (`program/NAME.SLC`), its `.EAS`, `_RUNGS.txt`, `.controller.json` and `.fileprops.json` when present, and verbatim copies of the imported files under `source/` with their sha256 in `project.json`. Channel Configuration is now kept in the project (it was lost on close with a plain `.SLC`). The container stays provisional.

File menu (Studio 500 File menu standard): Open... (Ctrl+O) starts in the Projects folder from Settings and shows `.s5l` only. Recent Files lists the last 5 projects. Save and Save As write `.s5l`; Save copies the previous file to `backups/NAME.s5l.<date-time>.bak` first and writes through a temp file. Import > RSLogix 500 (.SLC) makes a new project and asks Save As into `<Projects>/<NAME>/<NAME>.s5l`; the `.SLC` is only read. Import also holds PLC upload folder and Documentation (.EAS, RUNGS.txt). Export > RSLogix 500 (.SLC) writes `NAME.SLC` plus its text files into `<project>/export/<date-time>/` (or a folder you pick) and never overwrites. An `.SLC` passed on the command line (Launcher tiles) is imported the same way. `.RSS` is never imported or exported.

Round trip (gate): import, save `.s5l`, reopen, export is byte-identical for all 8 MicroLogix 1400 station `.SLC` files and for BENCH_R0 (`.SLC`, `.EAS`, `_RUNGS.txt`), on copies only. Unchanged sections and text files are written verbatim; an edited section is written by the writer. Known limit at first release (finding F2): editing a rung that carries an embedded rung comment re-wrote that rung without its comment block. Fixed the same day, see "Logic 1.7.0, F2 fix" above.

The Download "Save Program As..." step saves the `.s5l` project. Download gates, prompts, login and the backup upload are unchanged. The emulator start from a `.s5l` writes the working `.SLC` to `~/.cache/studio500/run/` (outside the Projects folder) because the emulator takes `--slc`.

Machine Sim native file, `.s5s`: the same JSON as `.sim.json`. A File menu (New, Open... with `.s5s` only, Recent Files with the last 5 `.s5s`, Save, Save As, Import > Machine Sim JSON (.sim.json), Export > Emulator sim (.sim.json), Close); the toolbar buttons stay. A `.sim.json` still opens (Import, or beside a station program); Save writes `NAME.s5s` beside it and leaves the `.sim.json` alone. The station default is `STATION.s5s`, then `STATION.sim.json`. The emulator's `/sim/load` is unchanged: for a `.s5s`, the Launcher and the Operator Station post a byte-identical `.sim.json` copy written to `~/.cache/studio500/run/`. Machine Sim opened with a `.s5l` as `--ladder` reads the project's symbols and catalog. There is no emulator project file (`.s5e` not used).

## Launcher 1.1.4 (25 November 2026)

Existing Project opens native files only: `.s5l` (Logic), `.s5s` (Machine Sim), `.hmi.json` (View), `.s5proj.json`, or a Setup project. `.SLC` files and upload folders are no longer opened here (Logic File > Import). From Import takes `.SLC` only and starts Logic, which imports it and asks Save As; the `.RSS - Coming` entry is removed. Recent Projects shows native files only; older `.SLC` and `.sim.json` entries are hidden, not deleted. The Emulator tile loads `STATION.s5s` (as a run cache `.sim.json` copy) when present. New Project and the sample commands no longer record the `.SLC` in Recent Projects. The Emulator tile accepts a `.s5l` as the current Logic program.

Recent Projects is now a scrollable list like Studio 5000's: the last 20 Studio 500 native projects across apps (`.s5l`, `.s5s`, `.s5v` if adopted), newest first, with the app icon, file name, folder and last opened time. Double-click or Enter opens the file in the right app; right-click gives Open and Remove from list; a missing file is greyed with "(not found)". `.SLC`, `.sim.json`, `.hmi.json`, setup and other outside files never appear (they stay in the recent file, hidden). The pin star is gone from the launch view.

## Logic 1.6.10 (25 November 2026)

The navy-brand startup splash no longer appears when Logic is opened directly, or when Logic is started from a Studio 500 launcher tile. The splash belongs to the Studio 500 launcher (see Launcher 1.1.3). --no-splash remains accepted and has no effect. --capture-splash still writes the older Logic splash art for reference.

Open and Save As dialogs start in the suite Projects folder (default ~/Bartlow/Projects, editable in launch-view Settings). That path is read at each Open. Mid-subroutine pause behavior and the 1400 emulator model remain UNVERIFIED as in 1.6.9.

## Launcher 1.1.3 (25 November 2026)

The navy-brand splash shows only when the Studio 500 launcher starts, stays up for 4.0 seconds, and then the launch view becomes visible and focused at the same size and screen position (including a saved placement). The launch view is not shown behind the splash. A second launch of an already-running launcher brings that window forward and does not show the splash again. --no-splash and --capture skip the splash.

The Linux run script (run/run-launcher.sh) takes the single-instance flock with flock -n -o -E 7 and passes the dll path in S500_DLL, so child apps (Server, Logic, Emulator) do not inherit the lock, and so flock's command line does not look like a second launcher. Windows has no flock in run-launcher.cmd; single-instance stays in the launcher process check.

The View tile (the Studio 500 HMI) opens a project chooser first: Open existing, Create New, or Cancel. Cancel starts nothing. There is no auto-open of a default project. A chosen project is passed as --project. Create New writes a View project format 1 file and empty screens/ and popups/ folders; it does not edit the HMI code or files under the legacy View install folder unless the user picks that location.

A Settings entry on the launch view sets the Projects folder (Browse, Create folder if missing). The path is stored in the suite local config (~/.config/studio500/settings.json or %APPDATA%\Studio500\settings.json), not under OneDrive or Documents. Logic, Machine Sim, View, and the launcher read it at each Open.

## Server 1.0.3 (25 November 2026)

A tray companion (Studio500.Server.Tray) is started with the server, unless --no-tray is passed. It shows a tray icon with the tooltip Studio 500 Server, the listen address (127.0.0.1:4840 by default), and status. Right-click: Shut down server (confirms when clients are connected) and Open Studio 500. Closing the tray stops the server cleanly. The server does not auto-stop when other Studio 500 apps close. A server started without the companion (or with --no-tray) keeps running.

## Logic 1.6.9 (24 November 2026)

The Studio 500 Launcher HMI tile starts the Linux HMI (Studio500.Hmi.App) when it is installed. Search order: STUDIO500_HMI, then the legacy View install folder (the folder root first, then publish-linux/ and bin/), then beside the launcher, then repo output. The name list, primary first, is Studio500.Hmi.App, View, Studio500.Hmi, Studio500.Hmi; each name is tried as a native apphost or single-file, then .exe, then .dll (dotnet X.dll). If the HMI is not found, the tile is disabled and reads "Not installed", and the tooltip lists those locations and names. A found install may show the version from its own --resolve (version=) in the tooltip.

The launcher starts the HMI with `--endpoint 127.0.0.1:<port> --window`. The port follows the same rule as StartEmulatorForProgram: 44818 by default, 44838 when the current Logic program is a 1766 program. The host is always 127.0.0.1. Ports 44819 and 17632, and bind address 0.0.0.0, are not used. `--project the legacy View projects folder/<station>.hmi.json` is passed only when that file exists. The station id is mapped the same way as `<station>.sim.json` auto-load (SimStationFiles.StationId: STATION-01 for a STATION-01 program). For a program whose name starts with BENCH_R0, BENCH_R0.hmi.json is also tried (44818). If the file is missing, --project is omitted. If the HMI process exits nonzero within about 2.5 seconds, its stderr is shown in a message box. Exit 0 is a normal close.

`Studio500.Launcher --resolve` also prints `hmi=` (empty when the HMI is not installed). The exit code is still 0 only when desktop, server, and emulator resolve, so existing checks are unchanged.

The Launcher Emulator tile starts the 1766 station emulator (ports 44838 / 17651, then POST /sim/load of `<station>.sim.json`) when the most recently opened Logic program is a 1766 program; otherwise it starts the default 44818 / 17631 emulator, which stays BENCH_R0. Those two emulator instances can run at the same time. A station start is not attached to an emulator already bound on the same port pair.

Launcher revision 1.1.2. Station A set (DRAFT) ships in the suite stations folder when it is included in this deploy; it is not a Logic editor change.

UNKNOWN: the HMI's exact argument names may still change and the file name; the argument format lives in one place (HmiLaunch). Mid-subroutine pause behavior and the 1400 emulator model remain UNVERIFIED as in 1.6.8.

## Launcher 1.1.2 (24 November 2026)

HMI tile is a real start when Studio500.Hmi.App (or a fallback name) is found, or "Not installed" when it is not. FindHmi / StartHmi, STUDIO500_HMI, --resolve hmi=, and the endpoint / window / optional project arguments are as described under Logic 1.6.9. The Emulator tile uses StartEmulatorForCurrentProgram so a 1766 program comes up on 44838 / 17651 without changing the default 44818 BENCH_R0 emulator. New Project and single-instance behavior are unchanged from Launcher 1.1.1.

## Logic 1.6.8 (24 November 2026)

Step-through troubleshooting in Logic and Machine Sim, wired to the emulator's published test-mode admin API (machine-sim-host-api-notes.md section 14, 24 November 2026 7:20 PM ET). EmulatorTestModeAdapter.EndpointsPublished is true. Only the documented paths and bodies are used: POST /mode {mode|code}, POST /debug/go-single-scan (mode 8 only), POST /debug/step-rung, POST /debug/run-to-breakpoint (optional scans cap 10000; refused when there are no breakpoints), POST /debug/breakpoints (a breakpoints array replaces the list; {action:'clear'} clears it), GET /sim/status (currentFile, currentRung, breakpointHit, and testModeNote when mode=Test; mode does not split Continuous from Single Scan), and GET /debug/state (mode and s21) for that split. Logic's Run and Program menus send Remote Run and Remote Program so they stay on the Remote modes (S:1 6 and 1), not the local keyswitch modes 30 and 17. Go Single Scan is in the Mode menu; how RSLogix sends it over DF1 is UNKNOWN, so only the admin API is used. Admin HTTP is 127.0.0.1 only; ports 44819 and 17632 are never used.

RSLogix Test Continuous and Test Single Scan stay in the Mode menu and online toolbar with the captured RSLogix 500 text (the owner ML1100 capture 24 November 2026: "Test Continuous", "Test Single ...", and on the older drop list "Test Single Scan" / "Test Single..."). The repo's RSLGX500.dll string notes and rslogix-download-phase-strings.md do not contain "Test - Single Scan" or "Test - Continuous", so those dashed labels were not used. On a real PLC, and when offline, those two items stay disabled with the tooltip "No capture yet". There is no PCCC capture of a test-mode change, so Logic never sends 0x07 or 0x08. On the emulator they go through IEmulatorTestModeApi (admin HTTP on 127.0.0.1 only).

Studio 500 extras, labeled "Studio 500 extra (emulator only)", tooltip "Studio 500 extra: emulator only": Rung Step, Run to Breakpoint, rung breakpoints (gutter diamond, click to toggle), bit-change breakpoints (right-click an address: "Break when this bit changes"), a highlight on the current step rung, and sequence-view stepping. They stay visible but greyed whenever Logic or Machine Sim is not online to the emulator (the owner, 24 November 2026 7:00 PM). The emulator is detected by List Identity serial EMU1 or an EMU / EMU1 / EMULATOR token in the product name, not by IP. Offline, a real PLC, or loopback without that identity: greyed. The read-only Sequence view (active step and blocking condition) still follows live data from a real PLC; only its stepping controls stay greyed.

Machine Sim and View > Sequence open a JOB-A Sequence view driven by a generic *.seq.json (samples/<station>/<station>.seq.json, draft). The blocking condition is the first false instruction on the rung that would advance the step, with address and description. Steps marked INFERRED or UNKNOWN show that label. Sequence logic is still a draft until the list is checked.

The Operator Station has an "HMI simulation" group. Those buttons write only the sim-file hmiWhitelist through POST /hmi/write (Studio 500 addition, not PLC behavior). samples/<station>/*.sim.json whitelist B3:70/0-7 and B3:0/2, with buttons "Job Select JOB-A (B3:70/0, HMI INFERRED)" and "Red Rabbit Mode (B3:0/2, HMI INFERRED)". The JOB-A job-select bit is B3:70/0 as copied to B3:69/0 in the key window; the mapping is INFERRED. Those sample files stay repo-only.

UNKNOWN: exact PCCC for a MicroLogix test-mode change (DF1 0x80 07/08 exists in the manuals but was not captured, so Logic does not send it); how RSLogix sends Go Single Scan over DF1; mid-subroutine pause then resume of later branch legs of the caller rung after a mid-sub pause (station A LAD 2 rung 17, JSR 3 inside a nested branch) versus a real PLC; what "Test Single ..." opens in RSLogix on an ML1100 (captured label, mode unconfirmed); station A sequence list still draft; 1400 emulator model still UNVERIFIED; 1766 mode and instruction tables used by the emulator are UNVERIFIED against a real 1400.

## Logic 1.6.7 (24 November 2026)

Station A work. Offline and loopback-emulator only; not real-PLC verified. The 1400 emulator model is UNVERIFIED.

CLR, EQU, GRT, CTD, and OTL type 0x22 encodings were not found in any real PLC upload or capture, so they were not added to the encoder or decoder. The 0x03A2 backup token at LAD 2 rung 3 is 05 02 (a length-2 structural token), not one of those instructions.

`--slc` for a program with expansion slots and no `--io-config` is refused unless `--allow-unconfigured-expansion` is also passed. The message names the aliased files (for station A: I:1, I:3, O:2). This is Studio 500's preflight in Studio500.Ladder. the emulator's emulator was not edited. When his 1766 model is started with `--catalog`, it now builds I/O from the SLC SLOT lines; a Bul.1766 SLC without `--catalog` is refused on his side. Studio 500's guard is still slightly stricter.

DRAFT station A sequences (not reviewed yet; no Sim sequence logic yet). One main (LAD 2) plus three inferred JOB-A Station 1/2/3 subs, a Red Rabbit section (search hit counts included), and a "Does not fit" section for the other jobs and utilities. Processor treated as a generic 1766 Series A (suffix and FRN UNKNOWN).

DRAFT I/O-only Machine Sim files (48 used points from the I/O list; the list was not re-parsed) sit next to a work copy of the station A program at samples/<station>/: <station>.sim.json (normal running) and <station>-faults.sim.json (fault testing, I/O only for now). No sequence rules. Leftover I:2/x and O:1/x documentation records are ignored. Catalog 1766-L32BWA is a placeholder.

Machine Sim and the Launcher auto-open `<station>.sim.json` beside a station program, list the other `*.sim.json` files there, and keep RSLogix-style Open / Save / Save As / Recent for sim files, with a backup in sim-backups/ on save. Operator Station auto-loads the current file through the existing POST /sim/load after it connects. StartEmulatorForProgram starts a 1766 program on ports 44838 / 17651 (never 44819 / 17632) and will not attach to an already-running emulator.

Download, upload, online edit, and Clear Processor Memory are refused on the 1400 emulator model (EMU1 serial plus a 1766 product name or catalog) with a clean message; nothing is sent. A 1763 EMU1 is unchanged. ParseProductName does not parse "1766-L32BWA EMU UNVERIFIED", so the refusal uses the product name, the catalog field, and the EMU1 serial, not that parse alone.

## Logic 1.6.0 (24 November 2026)

Batch 2, offline and loopback-emulator work only; not real-PLC verified.
Go Online reads the target identity and marks the Studio 500 emulator as EMULATOR in the
badge, status bar and title; Controller Properties compares the project with the PLC
identity. Download asks to switch to Program and to return to Run only when the PLC was
in Run. The comms icon steps on each good poll and goes Offline after 10 s with no reply.
CLR and MicroLogix function file operands (RTC:0.HR, HSC:0/DN, CS0:0.4/0) load, verify and
save; the 8 MicroLogix 1400 station .SLC files load and save byte-identical. Force
tables: type 1, 0 or . per bit offline (saved in the .SLC FORCE sections); applying forces
to a PLC is not built (no captured frame). Data File Properties edits name, description,
elements, debug, scope and the protection options for the project's processor, offline
only. The Write data table dialog is gone: change values in the data file window (Tab,
Enter, Toggle Bit). Program files can be renamed, given properties and created, offline
only. Output rule: nothing to the right of an output; parallel outputs on separate
branch legs are allowed.

## Launcher 1.1.1 (24 November 2026)

New Project picks a controller catalog instead of a processor family. The dropdown
lists all 10 cited catalogs (1763-L16AWA, BWA, BBB, DWD and 1766-L32BWA, AWA, BXB,
BWAA, AWAA, BXBA) with their embedded I/O counts; 1763-L16BWA is preselected. Create
writes the RSLogix .SLC and NAME.controller.json next to it, so Logic and Machine Sim
open the project on the chosen catalog. On a 1400 catalog the dialog shows that the
I:0 8 / O:0 6 sizes are from RSLogix exports, not real-PLC verified, and the 1766-UM001P
Appendix A "1766-L32AWA/A" analog heading conflict. Single-instance and server reuse
are unchanged from Launcher 1.1.0.

## Logic 1.5.1 (24 November 2026)

Labels only. Controller Properties and the Machine Sim header show the MicroLogix 1400
slot 0 sizes (I:0 8, O:0 6 words) and inputs I/16 to I/19 at I:0.1/0 to I:0.1/3 as
from RSLogix exports, not real-PLC verified, and flag the 1766-UM001P Appendix A
"1766-L32AWA/A, 1766-L32BWA/A, 1766-L32BXB/A" analog heading against Chapter 1 and
1766-RM001J, which give embedded analog only to AWAA, BWAA and BXBA. No 1400 fact has been
checked on a real PLC. Reserved 1400 words read "unknown until a real 1400 is checked".

## Logic 1.5.0 (24 November 2026)

MicroLogix 1400 catalog numbers. Controller Properties picks one of the 10 cited
catalogs; the choice is saved in NAME.controller.json beside the .SLC. Machine Sim
uses that catalog when --catalog is not given.

## Logic 1.4.0 (24 November 2026)

Controller > I/O Configuration. A slot table for the selected controller and a
Current Cards Available list of the 18 Bulletin 1762 modules that fit MicroLogix
1100 (4 slots) and MicroLogix 1400 (7 slots). Add, remove, and replace a card.
Slots stay contiguous. Saving updates the SLOT header and I:/O: file sizes per
slot. Power budget and heat limits are shown from the cited manuals; missing
currents and per-module watts are not invented. The 1762-IT4 G_FILE in an
imported project (8 in SLOTS.SLC versus 5 in 1762-UM002A) is flagged and is not
silently overwritten. Other - Requires I/O Card Type ID is not offered. The
Machine Sim module catalog accepts every card this list can produce on an 1100
project. The 1400 slot count is ready; Sim v1 still runs 1100 projects only.

## Verify 1.2.0 (24 November 2026)

Adds section 22 for the Logic I/O Configuration catalog, slot limits, SLOTS.SLC
round-trip, and the exclusion of Other - Requires I/O Card Type ID.

## Launcher 1.1.0 (24 November 2026)

Compact Studio 500 launcher. Recent Projects is a grid (name, path, last opened, pin).
Create, Open, and Explore are one-line actions. Developer notes were removed from the
window. From Upload is enabled and starts Studio 500 Logic with --upload (the existing
upload path). Explore includes Help, Release Notes, and About. The application icon
row is smaller. Setup stays on the row until it retires. Optional BENCH_R0 sample
project (a copy of the existing bench program). Desktop shortcuts stay in place.
The I/O Sim Panel is not launched from here. The launcher stays open after it starts
an app. Dark is the default theme. MicroLogix 1100 is first in the processor picker.

Single-instance and server reuse from Launcher 1.0.2 are unchanged: a flock guard,
reuse of a running process (process check plus ports 4840 and 4841, never kill),
an "already running (pid, port)" alert, and --start-server.

## Server 1.0.2 (24 November 2026)

Was 1.0.1. Shipped in the polish build.

Core turns ForceExtractLibrary off at module load so a Server start does not rewrite
libplctag.so in place (that rewrite could crash another instance in the same folder).
PlctagNative.Prepare installs the library only when it is missing or different (temp
file plus rename). The Server takes a per-port lock and a bind probe before any shared
state, exits 4 with "already running (pid ...)", and saves the --target selection
after the lock. Listen address remains 127.0.0.1. It does not bind 0.0.0.0.

The same build also: compares Machine Sim documents so no-op control writes do not
mark the file dirty; Verify section 17 accepts --capture-i without a hard-coded
path as the only option; a redirected password prompt reads a line, and empty stdin
exits 2 with a clear message; StudioSimHook.Dispose is idempotent; RangeKnown is mapped
so analog mode and stuckAt are refused on a range-unknown word.

## Machine Sim v1 (24 November 2026)

1100 only. The 1400 emulator model is a later, separate project (the owner, 24 November 2026).

Studio 500 side, 9:30 AM: Studio500.Sim contracts, 1763-L16 I/O layout (I:0.1-0.3 / O:0.1-0.3
reserved and refused; I:0.4/0.5 analog 0..1023; 1766 refused), address parser, schema
and JSON load/save, validator, evaluator (devices, rules, faults, pause), 11 templates
with no addresses filled. Machine Sim editor window (Studio500.Desktop --machine-sim).
IoSimWindow is retired (banner and title "replaced by Machine Sim") and was not deleted.
Emulator.Check --write-test no longer needs SIM_SHIM.

9:46 AM: expansion addressing from the owner's SLOTS.SLC (I:slot.word / O:slot.word).
Module catalog IQ16, OB16, IT4, OF4 from 1763-RM001D. Unknown module catalogs are
refused; word counts are never guessed. Slots 0-4, words 0-255. Address picker is a
closed dropdown, grouped by slot, reserved words hidden, owned points
greyed. Unload clears faults. Faults header is red with a count.

Deployed to Linux, then a polish build.

## Emulator 1.1.0 (24 November 2026)

Banner on the Linux sim v1 deploy: "Studio 500 Emulator 1.1.0 (built 2026-11-24)".
The 1015 polish pass republished the emulator and did not change its source.

## Logic 1.3.0 (24 November 2026, about 9:03 AM)

Ladder description and rung comment editing. Right-click an instruction
address (or double-click the description, symbol, or address label) opens Edit
Description: address is read-only; Symbol; five 20-character description lines
(RSLogix help 199387/199698); Clear; and an inherited-from-word note with Copy from
parent for bit addresses. Right-click a rung (or Edit menu, or double-click the
comment area) opens Edit rung comment. Both are documentation only (no PLC contact),
undoable with Ctrl+Z, and mark the project dirty. File > Save (Ctrl+S) writes the
.EAS and _RUNGS.txt sidecars, with the existing timestamped .bak of the original
.SLC, .EAS, and _RUNGS.txt on first overwrite.

## Setup 1.0.0

Current Setup revision at the time these notes were written. See Help > About in
Studio 500 Setup for the build date of the binary you are running.

## Verify 1.1.0

Current Verify revision at the time these notes were written. Studio500.Ladder.Verify
is a command-line check suite (no window).
