# Emulator API notes (for the Sim UI worker and other tools)

Emulator 1.4.1, 4 Dec 2026. Loopback only (127.0.0.1) for EtherNet/IP and the admin API, unchanged. Nothing existing was
removed or renamed; every route, field and PCCC frame that 1.3.0 had behaves as before. The ML1100 path is untouched
(the 1100 test cases all still pass). The only behavior change a client can see is on the 1766 model, listed under "Changed".

## New admin routes (loopback)

| Route | Body | Reply |
| --- | --- | --- |
| `GET /io` | none | `{ok, catalog, layoutSource, simLoaded, slots:[{Slot, Catalog, Embedded, Inputs:[Word], Outputs:[Word]}]}` |
| `POST /io/input` | `{"slot":n,"word":n,"bit":n,"value":true}` for a discrete input, `{"slot":n,"word":n,"raw":n}` for an analog input. `slot` defaults to 0. | `{ok, address, value, simLoaded}`; HTTP 400 with `{ok:false,error}` when the point is not in the configuration, the word is reserved, the bit is not a terminal, or raw is out of range |

`Word` = `{Dir:"I"|"O", Address:"I:1.0", Slot, WordInSlot, FlatWord, Kind:"Discrete"|"Analog"|"Reserved", PointMask, Value, ForceMask, ForceValue, RawMin, RawMax, Label}`.

* Slots and catalogs come from the loaded program's own I/O configuration (the `.SLC` SLOT lines, an `--io-config` JSON, or the
  image). Slot 0 is the controller's embedded I/O. Nothing is added; a program with no SLOT lines lists only slot 0.
* `Value` is the I: or O: data table word. `ForceMask`/`ForceValue` overlay the per-word force (discrete words only).
* `POST /io/input` with a Machine Sim loaded writes the field image (`IoImage.Field`, the sim's own surface), so the sim and the
  panel see the same value. With no sim it writes the I: table directly; the input scan keeps it and forces still win.
  This is not a force: `/force/input` (unchanged) is still the force.
* Reserved words (meaning not documented) are listed with `Kind:"Reserved"` and are never written.
* For analog words whose raw range is not known `RawMin == RawMax`; the route then accepts any 16 bit value.

## Changed (1766 model only)

* `GET /health`: `model.verified` is now `PARTLY VERIFIED (1766-L32BWA A/2.00 ...)` for a 1766-L32BWA (was `UNVERIFIED`); the other five
  catalogs keep the `UNVERIFIED` label. `model.identity` carries the captured identity (serial as 8 hex digits). New object `model.image1400`
  (1766 only, `null` on the 1763): `{loaded, ladderRuns, ladderNotRunBecause, downloads}`. `model.unknowns` lists what is not verified.
  The 1763 body is otherwise unchanged.
* List Identity of the 1766 model is the captured one: `1766-L32BWA A/2.00`, product code 0x005A, vendor 0x0001, type 0x000E, revision 1.02.
  The serial is this instance's, not the bench unit's, unless a bench 1400 image is loaded or `--serial 404F03C6` is given. See "Serial" below.
  The old placeholder name `<catalog> EMU UNVERIFIED` remains only for the other five catalogs.
* PCCC 06 03 on the 1766 returns the captured 29 byte layout (program ID = SYS 0 word at +0x34) instead of the stub.
* New startup form: `--slc FOLDER --catalog 1766-L32BWA` where FOLDER is a `PcccUpload` folder of a real 1766 (contains
  `file00_type03_sys.bin`). Every file is served over 0xA2 byte for byte, SYS 0 is type 0x03 (a type 0x02 read gives STS 0x10 as on the
  bench), `0x80 01/06` change mode, and the 62 step `DownloadPlan.Build1766` download is accepted and replaces the image.
  `--allow-download` is implied for a folder, as for the 1100.
* Forces over PCCC on the 1766: input table tA2 32 bytes (8 pairs), output table tA1 24 bytes (6 pairs); S2:1 reads 0x0061 while a
  force is installed and 0x0021 / 0x0026 otherwise (bench captures of 4 Dec 2026).
* The scan engine no longer throws when a program has no ladder file (an image whose ladder is not decodable stays served, not scanned).

## Internal (C#) API, for in-process users

* `IPcccController` (new): `PcccHandler.Handle(request, data, controller = null, io = null)` takes an optional `IPcccController` (the 1100 `DownloadController` and
  the new `Controller1400` both implement it). Existing calls with the old arguments compile unchanged.
* `EmulatorHost.IoSlots()`, `IoJson()`, `SetSimInput(slot, word, bit, on, raw)`, `SetSimInputJson(body)`, `LayoutSource` (new, in `EmulatorHost.IoView.cs`).
* `ModelLoader.Load(path, catalog, ioConfigJson, clock, allowDownload, serial)`: new optional `serial` (uint). A folder with
  `file00_type03_sys.bin` loads as an image.
* `IoImage` force tables now size to the layout (1763: 4 O / 6 I pairs as before, 1766: 6 / 8).

## Not changed

Port numbers, `/state`, `/force/*`, `/sim/*`, `/online-edit*`, `/program/*`, `/power-cycle`, `/memory/clear`, `/scan`, `/run`, `/reset`, the
EtherNet/IP framing and the PCCC frames of the 1763 model. The Sim UI worker's `Studio500/Sim` and the program editor were not touched.

## Evidence discipline

Verified = byte equal to a capture of the bench 1766-L32BWA (tests `Ml1400BenchTests.cs`). Docs = Rockwell manuals named in
`Ml1400Model.cs`. Unverified items are listed in `Ml1400Model.Unknowns` and shown in `/health`.

## Serial (Emulator 1.4.1)

Each MicroLogix 1400 emulator instance has its own CIP serial (a design decision of 4 Dec 2026). It is never the bench serial 404F03C6 by default.

| Source (first match wins) | When |
| --- | --- |
| `--serial HEX` | Command line. `/health` source `set (--serial)`. |
| `serial` in NAME.controller.json | The existing Studio 500 per-PLC sidecar (same file as the catalog). Source `set (controller.json)`. |
| Bench image | `--slc` is a bench 1400 upload (`bench1400-*` or SOURCE.txt names 404F03C6). Serial 404F03C6, source `bench image`. |
| Generated | Otherwise. Value is 454Dxxxx (bytes `EM` plus a unique 16-bit id; same convention as the 1100 "EMU1" identity). Kept across restarts in the Studio 500 state directory. Source `generated`. |

`GET /health` `model.identity` now includes `serial`, `source`, `generated`, `set`, and `editable`. `POST /serial` (also `POST /identity/serial`) with `{"serial":"HEX"}` changes it (HTTP 400 when the value is already used by another instance). The window shows the serial and a Set field.

Generated serials: eight hex digits starting with 454D. The bench serial 404F03C6 and the 1100 placeholder 31554D45 ("EMU1") are never generated. Two instance keys never share one stored serial.
