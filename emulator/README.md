# Studio 500 Emulator (v1)

Soft stand-in for the owner's bench MicroLogix 1100 (1763-L16BWA, FRN 9.0). It is a PLC-side service, not an OPC UA server. Clients still talk to Studio500 on port 4840.

**This process is not a real PLC.** The window and process title names the Studio 500 Emulator (loopback, not a real PLC).

Scope follows the internal emulator plan (not included in this repository).

## Safety

- Binds **127.0.0.1 only**. Never 0.0.0.0, unless the owner says so.
- No traffic to any real PLC unless the owner says go for a comparison run, with the owner present.
- Customer files stay on the local drive, never OneDrive.
- Download and online-edit PCCC (0x80, 0x88, online-edit 0xA9 to type 0x65, 0x11, 0x12, 0x52, 0x8F) stay refused unless `--allow-download` is set with an upload folder. PCCC 0xA9 data-table writes (two address fields) are supported without `--allow-download` and are refused while a download is open. After a successful 0x52 commit, S2:0 flags (byte 0) and the S2:4 free-running clock (bytes 8, 9) are zeroed, as on the bench (captures/bench-download-pre-20261123.md). Ladder files may grow or shrink. 0x52 also checks the program checksum and the LAD / 0x24 tails (`CheckProgramIntegrity`). A bad program checksum or a bad LAD tail is refused with STS 0xF0 EXT 0x0E and major fault 0x0012 (S2:1 0x2021, S2:6 0x0012), as on the bench at 11:53 AM ET and 12:06 PM ET (download-spec.md section 16). A bad 0x24 tail or layout error is still refused with STS 0x10 (not observed on the PLC). `--recover-fault` can clear 0x0012 and `--end-in-run`. A consistent rung-change image was accepted on the bench at 9:29 AM ET (captures/bench-rung-20261123.md). Adding a ladder file (LAD 4) or a data file in an empty slot (N9) was accepted at 10:34-10:36 AM ET (captures/bench-layout-20261123.md). Growing a B/N/F data file (N7 2 to 10 B, 0xA94B) was accepted at 10:58 AM ET, and adding a new data slot at the end (N13, 0x38D2) was accepted at 11:02 AM ET (captures/bench-resize-20261123.md).

## Parity rule

Standing rule (23 Nov 2026):

**Every GUI or app feature added for the real PLC must also be added to the emulator and verified against the bench PLC before it counts as done.**

"Verified against the bench" means the same program and inputs on the bench PLC and on this emulator, with a recorded compare (see below). A unit test on loopback is not a substitute. Any bench session or write still needs the owner's go, with the owner present.

Keep the coverage table in this file current when a feature is added or when a bench compare is run.

## How to run

## Status window

The Avalonia faceplate (`Studio500Emulator.Ui`) is the usual way to run the emulator. It uses the same theme as the editor. Launch with no terminal:

```
run/run-emulator.sh
```

On a typical install that is `~/Bartlow/Tools/Studio500Emulator/run/run-emulator.sh` (or `C:\Bartlow\Tools\Studio500Emulator\run\run-emulator.sh`). The `.desktop` file in `run/` has `Terminal=false`. Default bind is `127.0.0.1:44818` (admin `17631`). View > Log opens the activity log. The mode selector writes emulated S:1 (and S:6 for Fault). Online/Offline stops or resumes the ENIP port, as if the cable were pulled. No new PCCC features.

The console host is still available for scripts:


On a machine that already has the .NET 10 SDK. From this folder:

```
dotnet build
dotnet run --project src/Studio500Emulator/Studio500Emulator.csproj
```

Options:

```
--slc PATH          default: data/BENCH_R0_ML1100.SLC
--bind 127.0.0.1    loopback only
--port 44818        EtherNet/IP / PCCC
--admin-port 17631  input-force HTTP API
--scan-ms 2         scan period (2 ms default, no busy-spin). TON accrues from elapsed TimeProvider time; XIO-own-DN reset-scan time is parked so wrap rate does not depend on the period.
--io-config IO.json catalog plus expansion modules (Machine Sim). Without it, an .SLC's own SLOT lines are used.
--catalog CAT       controller catalog, default 1763-L16BWA. A 1766-L32 catalog (BWA, AWA, BXB, BWAA, AWAA, BXBA) selects
                    the MicroLogix 1400 model, UNVERIFIED (no 1400 on the bench). A Bul.1766 .SLC needs it; the suffix is never guessed.
--model ml1100|ml1400  family check on --catalog
```

MicroLogix 1400 model (24 Nov 2026 first cut, Emulator 1.4.0 on 5 Dec 2026): presents as a 1766-L32BWA series A, FRN 2.00, with the List Identity, the 06 03 diagnostic reply, SYS 0 (file 0 type 0x03), the 66 word S2, the force tables (tA2 32 bytes, tA1 24 bytes) and the 0x80 01 / 06 mode frames taken from the captures of that unit (2 and 4 Dec 2026, fixtures in `data/fixtures/bench1400-*`). Each instance has its own CIP serial (serials are PLC specific). It comes from `--serial HEX`, or the optional `serial` field in the existing NAME.controller.json sidecar (the same file Studio 500 already uses for the catalog), or, only when a bench 1400 image is loaded (`data/fixtures/bench1400-*`, or a folder whose SOURCE.txt names 404F03C6), the captured bench serial 404F03C6. Otherwise the emulator generates a value whose first two bytes are ASCII EM (displayed as 454Dxxxx; the same convention as the 1100 identity "EMU1"), keeps it in the Studio 500 state directory (`~/.local/state/studio500/emulator-serials` or `%LOCALAPPDATA%\studio500\emulator-serials`) so it is stable across restarts, and refuses to start a second live instance with a serial already in use. The serial is shown in the window (editable) and in `/health` (`model.identity.serial` and `source`), and can be changed with `POST /serial`. Two ways to load it: an `.SLC` export (`--slc FILE.SLC --catalog 1766-L32BWA`, the suffix is never guessed) or an upload folder of the real unit (`--slc FOLDER --catalog 1766-L32BWA`, "image mode": every file is served byte for byte over 0xA2, the 62 step `DownloadPlan.Build1766` download is accepted and replaces the image, and the ladder is decoded and scanned when every opcode is one proven by the bench captures). I:0 8 / O:0 6 words, up to 7 expansion slots. Expansion cards are shown exactly as the program's I/O configuration lists them (the station A program: slot 1 1762-IQ16, slot 2 1762-OW16, slot 3 1762-IQ16) in the I/O modules panel of the window and in `GET /io`; click an input point (or `POST /io/input`) to drive it. PCCC online edit and Clear Processor Memory are still refused on the 1766 model (never captured); the admin API online edits of 1.3.0 work. Label in `/health`: PARTLY VERIFIED, with the unknown list in `Ml1400Model.Unknowns`. Admin API changes: `API-NOTES.md`.

If port 44818 is already in use (RSLinx, another emulator), use `--port 44819` and set that port in the Studio500 machine entry.

Stop with Ctrl+C. Do not leave the emulator running when you are done.

Tests (no extra NuGet packages; exit 0 is pass):

```
dotnet run --project tests/Studio500Emulator.Tests/Studio500Emulator.Tests.csproj
```

If a libplctag native library is on the machine, the test runner will also exercise libplctag against loopback. Override the path with `LIBPLCTAG_SO`. The test does not contact any real PLC.

## How Studio500 connects

The emulator is a PLC stand-in. Studio500 remains the OPC UA server on port 4840.

Add a machine entry in the existing Studio500 config (do not reuse `--offline`):

- `plcIp`: `127.0.0.1`
- `port`: `44818` (or the `--port` you passed)
- Same tag map as the bench machine
- `gateway` may be `127.0.0.1` or `127.0.0.1:44818` (Studio500 already accepts `ip:port`)

Leave `path` empty, `plc=micrologix`, protocol `ab_eip`, as on the real PLC.

Official operator I/O simulation stays on OPC UA through SIM_SHIM: write `B10:0` (sim input word) and `B11:0/0` (`SIM_MODE`). The I/O sim panel must not write the S file, `B11:0/1` (`SIM_PERMIT`), or anything outside that whitelist. The panel goes through OPC UA only.

**B11:0/1 default removed (11/24/2026):** per the Machine Sim design (Rev 1, decision 4), the emulator no longer sets `B11:0/1` (`SIM_PERMIT`) at start, on `POST /reset`, or after the BENCH_R0 first-scan OTU. The program owns it, as on the real PLC, so after the first scan it is 0. Effect: SIM_SHIM (`B10:0` to `B12:0`) stays inactive on the emulator unless the program or the owner sets the permissive, and `Studio500.Emulator.Check --write-test` skips. The old SIM_SHIM panel is to be retired; inputs now come from the Machine Sim field image (below).

### Compare log

When Studio500 compares two machine entries (bench vs emulator), the log is CSV with this header:

```
timestamp_et,tag,address,left_machine,left_value,right_machine,right_value,match
```

`timestamp_et` is America/New_York. Writes during a comparison stay bench-only, with the owner present.

## Program model (Studio500.Ladder)

One program model for the offline editor and this emulator (`src/docs/ladder-share.md`). The engine calls:

- `LadderApi.Load` / `LoadSlc` to open `data/BENCH_R0_ML1100.SLC`
- `LadderApi.Verify` (any `Severity.Error` refuses to run the program)
- `LadderApi.Walk` to inventory instructions
- `LadderApi.Instructions` for side (input vs output) and operand roles

`LadderModel.cs` and `SlcParser.cs` were retired. The scan engine walks `Rung.Elements` (`Instruction` and `Branch`) in place. Data-table words are imported from `LadderProgram.Data`; the emulator keeps its own I, O, and S images (the .SLC has no I/O DATA section; S2 Remote Run and S:1/15 stay with the engine).

Known mapping notes (not forked, just how the engine uses the model):

- BENCH_R0 instructions in the supported set: XIC, XIO, ONS, LES, OTE, OTU, OTL, MOV, ADD, JSR, RES, TON, CTU, CTD. No mapping gap on BENCH_R0. TOF and RTO are refused (opcodes not decoded).
- TON time base comes from `LadderApi.TimeBaseSeconds(ins)` / `Instruction.TimeBaseSeconds` . Opcodes: 0x0F = 0.01 s, 0xA7 = 0.001 s, 0x56 = 1.0 s. The same value is in `Params["time_base"]` for both .SLC loads and binary uploads. If it is missing, the engine raises a clear error rather than guessing. CTL bits 8 and 9 are RSLogix time-base flags that always mirror the TON opcode (0.001 s = bit 8, 1.0 s = bit 9, 0.01 s = neither). They are never treated as status (EN/TT/DN stay 15/14/13). PCCC word and masked writes to those bits return success but are ignored; the bits are re-asserted from the instruction time base for timers used in the program (bench-timebase-ctl-test-20261123.md).
- ST and L file types are still not in the emulator image (PCCC type bytes not observed). Import skips unknown file types.

The `.csproj` picks the project path that exists: `../../../../src/Studio500.Ladder` in this repository, or `../../../../../Studio500/src/Studio500.Ladder` on an installed laptop (`C:\Bartlow\Studio500`). That is one `..` more than the 4-level path in `ladder-share.md`, because this tree lives under `C:\Bartlow\<customer>\Tools` rather than directly under `C:\Bartlow`.

## Input-force API (for the Machine Sim stub)

Listen address: **http://127.0.0.1:17631/** (loopback only; change with `--admin-port`). Never 0.0.0.0. No authentication. JSON, UTF-8, `Content-Type: application/json`.

This API forces the I image (the real-input side of SIM_SHIM). It is for tests and for tools that need to drive `I:0` without going through B10. The operator I/O panel uses OPC UA to B10/B11, not this API.

| Method | Path | Body | Result |
| --- | --- | --- | --- |
| GET | `/health` | (none) | `{ "ok": true, "name": "...", "enip": "127.0.0.1:44818", "admin": "127.0.0.1:17631", "scans": n, "run": true, "scanPeriodMs": 10, "timeBaseSeconds": 0.01, "timeBaseNote": "TODO: ..." }` |
| GET | `/state` | (none) | Snapshot of I, O, S2:1, B3, B10, B11, B12, N7, T4:0, T4:1, C5:0, and the current force mask. Same `ok` envelope. |
| POST | `/force/input` | See payloads below | `{ "ok": true, "i0": n, "mask": n }` |
| POST | `/force/input/clear` | `{}` or empty (all), or `{ "word": n }`, `{ "word": n, "mask": m }`, `{ "word": n, "bit": b }` | `{ "ok": true, "cleared": true }` for all; per word adds `word` and `mask`. A word that does not exist is 400. |
| POST | `/run` | `{ "enabled": true }` or `{ "enabled": false }` | `{ "ok": true, "run": true }` |
| POST | `/reset` | `{}` or empty | Reloads BENCH_R0 presets, clears forces, resets first-scan. `{ "ok": true, "reset": true }` |
| POST | `/scan` | `{}` or empty | Runs one scan immediately, then the Machine Sim hook once if the sim is running. `{ "ok": true, "scans": n }` |
| POST | `/force/output` | `{ "word": n, "bit": b, "value": true }` or `{ "word": n, "value": v, "mask": m }` | Forces the output terminals (physical outputs), not the O: file (1763-RM001D lines 1247-1253). Discrete words only. |
| POST | `/force/output/clear` | `{}` (all) or the same per-word forms as `/force/input/clear` | Clears output forces. |
| GET | `/sim/status` | (none) | Machine Sim state, file, errors, devices, lastRule, faults, timing and overrun counters. |
| POST | `/sim/load` | `{ "path": "..." }` | Loads a `.sim.json` from the project folder (the `--slc` folder) or an absolute path under the user home. Anything else is refused. |
| POST | `/sim/run`, `/sim/pause` | `{}` | Run or pause the sim. The PLC keeps scanning either way. |
| POST | `/sim/step` | `{ "scans": n }` (1..10000, default 1) | While paused: n times ScanOnce plus the hook, each one scan period of emulator time. |
| POST | `/sim/reset` | `{}` | Clears the field image, devices back to their initial state, sim time 0. |
| POST | `/sim/unload` | `{}` | Removes the sim; inputs return to the legacy (no field image) behaviour. |
| POST | `/sim/device/{id}` | Hold lease: `{ "pressed": true, "holdMs": 500 }` (clamped 100..10000) auto-releases unless renewed by the same request; wall-clock, counts in pause, Gate stalls not counted. Or one of `{ "press": true }`, `{ "pressed": true\|false }`, `{ "select": "Auto" }`, `{ "part": "place"\|"remove" }`, `{ "analog": 512 }` | Runtime control passed to the Studio500.Sim model under Gate. 400 with no sim loaded, an unknown id, or an action the device does not take. Analog: raw value in constant mode, engineering value in sensor mode. |
| GET | `/sim/outputs` | (none) | Physical output terminals per slot (O:0 and every expansion slot, with catalog): what the sim's O: conditions read. All 0 in Program, Fault and Suspend; output forces applied. Works with no sim loaded. Also in `/sim/status` as `outputs`. |
| POST | `/sim/fault/{id}` | `{ "enabled": true\|false }` or `{ "toggle": true }` | Enable or disable a sim fault. Same refusals. |
| GET | `/clock` or `/clock/status` | (none) | Free-running RTC offset status. Default `{ "ok": true, "enabled": false, "start": null, "now": "<Clock.GetLocalNow()>", "elapsedSeconds": 0 }`. When enabled, `now` is `start` plus Stopwatch elapsed and `start` is the value posted to `/clock/set`. |
| POST | `/clock/set` | `{ "start": "2026-03-08T01:59:50" }` or `{ "year": 2026, "month": 3, "day": 8, "hour": 1, "minute": 59, "second": 50 }` (time parts optional, default 0) | Sets the RTC start date/time and ticks from a monotonic clock. Not pinned. A second set replaces the start. `{ "ok": true, "enabled": true, "start": "...", "now": "...", "elapsedSeconds": n }`. Digits are RTC wall-clock components; a trailing Z or offset is not converted. |
| POST | `/clock/clear` | `{}` or empty | Turns the offset off. RTC reads go back to `Clock.GetLocalNow()`, same as the default. |

The RTC clock offset is off until `/clock/set`. Existing `/health` and `/state` shapes are unchanged, and `/reset` does not clear the offset. `POST /clock/clear` does. This is an emulator admin hook; a real 1400 keeps its own battery-backed RTC.

`/force/input` also takes `{ "word": n, "value": v, "mask": m }` for any discrete I: word (per-word forces). Analog words (I:0.4, I:0.5) and reserved words are refused: the manual describes forcing for discrete I/O only (1763-RM001D lines 1233-1236).

The default sim loader is `Studio500.Sim.Ml1100Host.StudioSimModelLoader` (compiled in from `src`, ProjectReference to Studio500.Sim, which has no UI references).

Expansion I/O (`--io-config` with `modules`): each slot is its own data area, I:slot.word and O:slot.word, and a slot with no words in a direction has none there (an RSLogix export `captures/expansion-slots-20261124/SLOTS.SLC`, SLOT lines 5-11 and the DATA I:n / O:n sections). Ladder operands, PCCC reads and writes, and the sim field image all address a slot as element = slot, sub = word. A module may omit `inputs` / `outputs` when its catalog is 1762-IQ16, 1762-OB16, 1762-IT4 or 1762-OF4; the word counts then come from SLOTS.SLC (SCAN_IN / SCAN_OUT). With no modules configured, addressing is exactly as before (element = word offset in I1 / O0). Not yet verified against a real 1763 with a module fitted.

Single instance per port: the emulator (and the UI build) takes `studio500-ml1100-emulator-<port>.lock` for `--port` and `--admin-port` in `$XDG_RUNTIME_DIR` (or the temp folder, /tmp) and probes the ports before loading or binding anything. A second instance prints `Emulator already running on port N (pid P, ports ...)` and exits 3. Listeners no longer set ReuseAddress (on Linux that also set SO_REUSEPORT, so a second emulator shared the port silently).

Optional `--io-config IO.json` sets the catalog and expansion modules (default 1763-L16BWA, no expansion).

`POST /force/input` payloads (one form per request):

Force a single I:0 bit (bit 0..15):

```
{ "bit": 2, "value": true }
```

`value` may be `true`/`false`, `1`/`0`, or `"true"`. The bit is merged into the forced I:0 word; other forced bits are kept.

Force I:0.0 as a 16-bit word (`mask` defaults to 65535):

```
{ "word": 0, "value": 5, "mask": 65535 }
```

`word` must be 0 in v1 (I:0.0 only). Bits set in `mask` are taken from `value`; bits clear in `mask` stay under the previous force (or the data table if never forced).

Forced values are applied at the start of each input scan. They stay in effect until `/force/input/clear` or `/reset`.

Example:

```
curl -s http://127.0.0.1:17631/health
curl -s -X POST http://127.0.0.1:17631/force/input -H "Content-Type: application/json" -d "{\"bit\":0,\"value\":true}"
curl -s http://127.0.0.1:17631/state
curl -s -X POST http://127.0.0.1:17631/force/input/clear
```

## Coverage (emulator vs real-PLC-verified)

"On emulator" means implemented and covered by a loopback test in this tree. "On real PLC" means we already observed or exercised it on the bench ML1100 in earlier authorized work (captures, BENCH_R0, Studio500). "Emulator vs bench" means a recorded compare after the owner's go. Until that column is yes, the feature is not done under the parity rule.

### Instructions

| Item | On emulator | On real PLC (prior) | Emulator vs bench |
| --- | --- | --- | --- |
| XIC, XIO, OTE, OTU | yes (BENCH_R0) | yes (BENCH_R0 live) | pending |
| ONS, LES, ADD, MOV, JSR, RES | yes (BENCH_R0) | yes (BENCH_R0 live) | pending |
| TON at 0.01 s (opcode 0x0F) | yes (scan-time tests; r4 T4:3) | yes (T4:0, T4:1; r3/r4 T4:3) | yes (8:40 AM ET parity, T4:3 100.02 vs 99.89 /s; Emulator.Check --live --expect-r4 36/36, T4:3 100.2/s, OPC UA Good) |
| TON at 0.001 s (opcode 0xA7) | yes (scan-time tests; r4 T4:4; wrap-rate test at 2 ms and 10 ms) | yes (r3/r4 uploads, T4:4) | yes (9:06 AM ET, PID 16552, no-spin 2 ms: 999.354 bench vs 999.947 emu /s, within 0.1%. Earlier: 996.31 /s at 10 ms without wrap carry; 998.977 /s at 1 ms with a full-core spin.) |
| TON at 1.0 s (opcode 0x56) | yes (scan-time tests; r4 T4:5) | yes (r3/r4 uploads, T4:5) | yes (8:40 AM ET parity, T4:5 wrap-corrected 0.99 vs 0.99 /s, CTL 0xC200; about 1/s, 3 counts in 3.0 s, OPC UA Good) |
| TON PRE 0 (DN on first true scan) | yes | r3 T4:5 PRE 0 in the RSS image | pending |
| XIO-own-DN free-running TON | yes (engine test; r4 T4:3/4/5; wrap-rate test) | yes (r4, XIO T4:x/DN) | yes (8:40 AM ET parity wraps on T4:1/3/4; ACC wraps at PRE, 36/36, table in emulator-opc-input.md) |
| CTL bits 8 and 9 follow the TON opcode (not status; PCCC 0xAA/0xAB writes accepted but ignored) | yes (engine + PCCC tests) | yes (bench write test 23 Nov 2026, 8:32 AM ET: STS 0, read-back unchanged) | yes (23 Nov 2026, 8:40 AM ET read-only compare: bits stable and matched opcode on bench and r4 emulator; wrap-corrected ACC rates also matched) |
| BST / NXB / BND (one two-leg output branch) | yes (LAD 3 first-scan) | yes | pending |
| CTU, CTD | yes (engine tests; CTU also in BENCH_R0) | CTU yes; CTD not in BENCH_R0 | pending |
| TOF, RTO | refused (opcodes not decoded) | not in current bench programs | n/a |
| Other opcodes (EQU, etc.) | no | not in BENCH_R0 | n/a |

### PCCC / EtherNet/IP

| Item | On emulator | On real PLC (prior) | Emulator vs bench |
| --- | --- | --- | --- |
| Register Session, Forward Open 0x54, SendUnitData | yes | yes (captures c, d2) | pending |
| Forward Open Ex 0x5B | returns unsupported (libplctag fallback) | not required | pending |
| 0x0F/0xA2 typed read, 3 fields (incl. whole T/C element, I:0 / I:0.4 / O:0 words) | yes | yes (d2, Studio500) | pending |
| 0x0F/0xA9 data-table write, 2 address fields (sub-element 0) | yes; refused while a download is open | not recorded | emulator tests only; not compared with a real PLC |
| 0x0F/0xAA data-table word write | yes (B/N and other data files) | yes (download used 0xAA; Studio500 word writes) | pending |
| 0x0F/0xAB masked bit write | yes (libplctag 2.7.2 layout) | yes (Studio500 22 Nov, B11:0/0 left B11:0/1 intact) | pending |
| 1766 (MicroLogix 1400) List Identity, 06 03 diag, SYS 0 type 0x03, S2, force tables, 0x80 01 / 06, 62 step download (Emulator 1.4.0) | yes, byte equal to the captures in the tests (identity: all but the socket address; diag: byte for byte, three captured program IDs; upload: the 29 files of the 4 Dec upload byte for byte; the four I:0/0 force frames; the download of the live image) | yes (bench 1766-L32BWA A/2.00, 2 and 4 Dec 2026, `lab/bench-1400-*`) | tested against captures, not against the live bench from this box |
| 1766 modes 0x80 07 / 08, download refusals, Clear Processor Memory, PCCC online edit, output and expansion forces | refused or not modelled | never sent to the bench | UNVERIFIED |
| 0x06/0x03 diagnostic status | stub (STS 0, empty body) | yes (full body in captures) | pending |
| 0xA3 live monitor | no | yes (capture e) | n/a (not v1) |
| List Identity UDP | no | yes (RSWho) | n/a (not v1) |
| Download / online-edit (0x80, 0x88, online-edit 0xA9 to type 0x65, 0x11, 0x12, 0x52, 0x8F) | refused unless `--allow-download` | yes (captures g, g2, h, i; bench-download-pre-20261123.md; bench-rung-20261123.md) | pending a live emu-vs-bench download compare. The running emulator is started with `--allow-download`. |
| Online edits through the loopback admin API (Emulator 1.3.0): GET /online-edit, POST /online-edit/accept, test, untest, assemble, cancel, GET /program/slc, POST /power-cycle | yes, 1763 and 1766 models (I/R/D edit zones per RSLogix 500 help 199373 / 199378 / 199381 and 1766-UM001P ch. 7) | no PCCC frames involved; the PCCC 0xA9 path is unchanged | Logic 1.12.0 uses it for the loopback emulator only. Not real-PLC verified. Real 1400 online-edit PCCC frames were never captured. |
| Rung-change download (ladder file may grow or shrink; SYS 0 and 0x24 rebuilt) | yes (grow-then-shrink test, checksum 0xBAD3 restored) | yes (9:29 AM ET, captures/bench-rung-20261123.md: LAD 2 486 to 508 B, checksum 0x0C89, then restore to 0xBAD3, both STS 0) | pending a live round trip against this deployed process |
| Add a ladder file in an empty slot (rebuild SYS 0 / 0x24) | yes (RSLogix LAD 4 capture image commits 0x44E6, file set rebuilt; R4 restore removes LAD 4, 0xBAD3) | yes (10:34-10:35 AM ET, captures/bench-layout-20261123.md: LAD 4 execute PASS 0x44E6, restore PASS 0xBAD3, Run, S2:6 0) | pending a live round trip against this deployed process |
| Add a data file in an empty slot (N9; rebuild SYS 0 / 0x24) | yes (RSLogix N9 capture image commits 0xBE8D, N9 readable; R4 restore removes N9, 0xBAD3) | yes (10:35-10:36 AM ET, captures/bench-layout-20261123.md: N9 execute PASS 0xBE8D, restore PASS 0xBAD3, Run, S2:6 0) | pending a live round trip against this deployed process |
| Resize a B/N/F data file (grow; restore may shrink) | yes (RSLogix N7GROW capture image commits 0xA94B, N7 10 B; R4 restore shrinks N7 to 2 B, 0xBAD3) | yes (10:58 AM ET, captures/bench-resize-20261123.md: N7 2 to 10 B execute PASS 0xA94B, restore PASS 0xBAD3, Run, S2:6 0) | pending a live round trip against this deployed process |
| Add a new data slot at the end (N13 past the old 13 slots) | yes (RSLogix NEWSLOT capture image commits 0x38D2, N13 in slot 13; R4 restore removes it, 0xBAD3) | yes (11:02 AM ET, captures/bench-resize-20261123.md: ADD slot 13 execute PASS 0x38D2, restore PASS 0xBAD3, Run, S2:6 0) | pending a live round trip against this deployed process |
| Bad program checksum or bad LAD tail at 0x52 | yes (STS 0xF0 EXT 0x0E; S2:1 0x2021, S2:6 0x0012; a later good download clears it). Other refusals (bad 0x24 / layout) still use STS 0x10. | yes (11:53 AM ET checksum, 12:06 PM ET LAD tail; download-spec.md section 16) | pending a live round trip against this deployed process |
| `--recover-fault` recovery of major fault 0x0012 (optional `--end-in-run`) | yes (loopback with this build) | yes (11:53 AM ET checksum fault recovered via RSLogix then our R4 `--end-in-run`; 12:06 PM ET LAD tail recovered by `--recover-fault --end-in-run` to 0xBAD3, Remote Run, S2:6 0). See download-spec.md section 16. | pending against this deployed process |
| After download, S2:0 flags (byte 0) and S2:4 clock (bytes 8, 9) read 0 | yes (`ZeroS2RuntimeAfterDownload` at 0x52 commit) | yes (bench-download-pre-20261123.md, both PRE 3001 and restore) | pending live emu compare |

### Known gaps (do not guess)

- TON time base in the processor image is the opcode (0x0F = 0.01 s, 0xA7 = 0.001 s, 0x56 = 1.0 s), as decoded by Studio500.Ladder. TOF and RTO opcodes are still unknown; the emulator refuses those instructions.
- Program checksum (SYS 0 word 0x2A) and LAD / 0x24 tails are validated at 0x52 by `CheckProgramIntegrity` / `Studio500.Ladder.Sys0Image` (seed 0x04EC for BENCH_R0 / r4, checksum 0xBAD3 on r4). A bad program checksum or bad LAD tail is refused with STS 0xF0 EXT 0x0E and fault 0x0012, as observed on the bench (download-spec.md section 16). A bad 0x24 tail remains an emulator-only STS 0x10 rule. The bench accepted a consistent rung-change image at 9:29 AM ET (captures/bench-rung-20261123.md).
- SYS 0 directory parser start 0x5C vs 0x5D is still pending in `PcccUpload/DirectoryParser.cs` and `export_blobs.py` (not this service).
- 0xAB packet layout is not in 1770-6.5.16 or 1756-PM020J. Official name is "Protected Typed Logical Write with Mask" (1747-RM001G App. H). The byte layout is taken from libplctag 2.7.2 `slc_tag_write_bit_start`, which Studio500 uses.
- Scan time and S2 clock words will not match the real PLC exactly. Compare those with a documented tolerance, or skip them. TON accrues from elapsed TimeProvider time, and an XIO-own-DN reset scan parks its dt for the next true scan (bench T4:4 stays within about 0.1% of 1000/s across wraps). Default scan period is 2 ms with a remainder `Task.Delay` and no busy-spin. The 9:06 AM ET deploy (PID 16552) measured T4:4 at 999.947 /s vs bench 999.354 /s and about 0.91% of one core (captures/emulator-parity-t4-20261123c.md).
- B10, B11 and B12 are included because BENCH_R0 needs them (SIM_SHIM), in addition to O0, I1, S2, B3, T4, C5, R6, N7, F8.
- ST and L file types are not implemented (PCCC type bytes not observed).

## What Studio 500 needs

- Connect Studio500 with a second machine entry at 127.0.0.1:44818. Do not use `--offline`.
- The engine loads programs through `Studio500.Ladder` (`LadderApi.Load` / `LoadSlc`, `Verify`, `Walk`, `Instructions`). There is no second ladder model or `.SLC` parser in this tree. `Studio500.Ladder` is a ProjectReference only; this tree does not edit it. Path in this repository: `src/Studio500.Ladder`. Laptop path: `C:\Bartlow\Studio500\src\Studio500.Ladder` (see `src/docs/ladder-share.md`).
- I/O sim panel: OPC UA only, writes `B10:0` and `B11:0/0`, whitelist only. Do not write `B11:0/1`. The emulator no longer defaults that bit to 1 (11/24/2026), so SIM_SHIM is inactive on the emulator; the Machine Sim replaces it.
- Compare two machine entries; log CSV as above.
- Input-force API shape is in the section above (`127.0.0.1:17631`, methods and payloads) if you want the stub to drive I:0 directly.
- Placeholder still open: mismatch-log file path and whether any other admin methods are needed.

## Layout

```
emulator/
  README.md
  data/BENCH_R0_ML1100.SLC
  data/BENCH_R0.SLC
  src/Studio500Emulator/     source (no extra NuGet packages)
  tests/Studio500Emulator.Tests/
```

Do not copy `bin/` or `obj/` when syncing to the laptops. Destination: `C:\Bartlow\<customer>\Tools\Studio500Emulator` on each laptop. Log the copy in `C:\Bartlow\<customer>\SYNC-NOTES.md`.

## Clock words (Emulator 1.1.2, EMULATOR-ONLY)

- RTC:0.YR, MON, DAY, HR, MIN, SEC, DOW come from `ScanEngine.RtcNow` (admin `/clock/set`, default: host local time). Ladder reads only.
- On the 1766 (MicroLogix 1400, UNVERIFIED) model, S:37 YR, S:38 MON, S:39 DAY, S:40 HR, S:41 MIN, S:42 SEC and S:53 DOW are fed from the same clock at the start of every scan and before every PCCC request, so they read the same over PCCC (file 2, type 0x84) even in Program mode.
- Ranges: 1998-2097, 1-12, 1-31, 0-23, 0-59, 0-59, 0-6 (Sunday = 0). Source: 1766-RM001J Appendix B pp. 397-399 and 1763-RM001D pp. 485-487.
- Those manuals say these S words "can only be accessed via ladder logic" and "cannot be accessed via communications". Answering them over PCCC is an emulator choice for development only. A real 1400 may refuse or return other values. Not real-1400 verified.
- The 1100 model does not feed them: the real 1100 bench after-clear S file read back over PCCC has them at 0.
- RTC:0 over PCCC is not emulated: no documented PCCC file type for the RTC file was found in the references (1770-6.5.16, 1766-RM001J, 1763-RM001D, 1747-RM001G, 1756-PM020J) and there is no capture. 1766-RM001J also lists RTC as not valid for read messages. Do not add one until it is captured on a real 1400.

## Emulator revision

Studio 500 Emulator has its own revision, independent of the Studio 500 suite version and of Logic, Setup, Server, and Verify. The constant is `EmulatorRevision.Version` in `src/Studio500Emulator/EmulatorRevision.cs` (starts at 1.0.0). The build date is stamped at compile time as assembly metadata `BuildDate`.

It is shown in Help > About, the Help > Contents header, the faceplate, the log / process title, and `--version`. The suite name still comes from `StudioProduct.Name`.

To bump the emulator only: change `EmulatorRevision.Version`, set the same number in `<Version>` in `src/Studio500Emulator.Ui/Studio500Emulator.Ui.csproj` (and the host csproj if it has a Version), and rebuild. Do not change Studio500 `Directory.Build.props` unless you mean to bump the shared Studio500 assembly version. Full rules: Studio500 `src/docs/version-bump.md`.
