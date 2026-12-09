# MicroLogix 1400 model: Studio 500 side

11/24/2026, America/New_York. A 1400 emulator model was added as its own project after Machine Sim v1 (spec 9a). Proposed split (not yet confirmed): the emulator owner keeps the emulator source and builds the 1766 processor model; this document is everything on the Studio 500 side. The emulator source was not edited.

Manuals read (References library, read only): 1766-UM001P-EN-P (March 2024) and 1766-RM001J-EN-P (June 2023), with 1763-RM001D and 1763-UM001G for the 1100 comparison. Line numbers are lines in the text extracts under <referencesDir>/micrologix-1400/txt and micrologix-1100/txt.

## 1. Embedded I/O, from the manuals only

| Catalog | DI | DO | AI | AO | Source |
|---|---|---|---|---|---|
| 1766-L32BWA, AWA, BXB | 20 | 12 | 0 | 0 | 1766-UM001P lines 512-514, 560-580; 1766-RM001J lines 846-873 |
| 1766-L32BWAA, AWAA, BXBA | 20 | 12 | 4 (0 to 10V DC) | 2 (0 to 10V DC) | same lines |

Addresses:

| Address | Meaning | Source |
|---|---|---|
| I:0/0 to I:0/15 | inputs I/0 to I/15, input word 0 | 1766-RM001J lines 1362 (bit 0 to 15), 1373-1374 (I:0/15 = slot 0 word 0 bit 15); terminals 1766-UM001P lines 1792-1900, 2241-2246 |
| I:0.1/0 to I:0.1/3 | inputs I/16 to I/19, input word 1 (from RSLogix exports, not real-PLC verified) | derived: 1766-RM001J lines 1358-1359 say the word delimiter is required "if the discrete bit number is above 15". Not printed as a table; from RSLogix exports, not real-PLC verified (open item C1) |
| O:0/0 to O:0/11 | outputs O/0 to O/11, output word 0 | 1766-UM001P lines 560-580, 1792-1900, 2278 |
| I:0.4 to I:0.7 | analog inputs channels 0 to 3 | 1766-RM001J lines 1450-1451: "Input words 4...7 contain the value of analog inputs (Word 4: analog input channel 0 ... Word 7: analog input channel 3)" |
| O:0.4, O:0.5 | analog outputs channels 0 and 1 | 1766-RM001J lines 1518-1520: "Output words 4 and 5 contain the value of analog outputs (Word 4: analog output channel 0, Word 5: analog output channel 1)" |
| raw 0 to 4095 | 12-bit unsigned, inputs and outputs | 1766-UM001P lines 6568-6570 and 6592-6596; 1766-RM001J lines 1492-1506, 1526-1527 |

The embedded analog word addresses are cited, so they are enabled on the A catalogs. On 1766-L32BWA, AWA and BXB, I:0.4 to I:0.7 and O:0.4 to O:0.5 are refused with "this catalog has no embedded analog inputs/outputs". Input words 2 and 3 and output words 1 to 3 are not described in our manuals, so they stay Reserved and the sim never writes them.

Embedded file sizes: I:0 8 words, O:0 6 words, from RSLogix exports, not real-PLC verified. The emulator model's ml1400-model-sources.md (sections 1.3 and 10, item 6) lists the I:0 / O:0 word counts and the reserved words as UNKNOWN until a real 1400 is on the bench, so Logic and Machine Sim show this label next to them. No 1400 fact in Studio 500 has been checked on a real PLC. Source: SLOT 0 "SCAN_IN 8 SCAN_OUT 6" in both RSLogix 500 MicroLogix 1400 Series B exports we hold (bench rev0/BENCH_R0.SLC line 5 and source/1121/backup_1400/UNTITLED.SLC line 5; DATA O:0 6 words and I:0 8 words, UNTITLED.SLC lines 16-21). Neither export names the catalog, so the sizes are not confirmed per catalog (open item C2).

Expansion: up to 7 modules (1766-UM001P line 616; 1766-RM001J lines 894-895), slots 1 to 7 (1766-RM001J lines 900, 1357).

Forcing: discrete only (1766-RM001J lines 1388-1403, spec 9a), unchanged.

## 2. What is done (this build)

Machine Sim (Studio500.Sim):
- SimIoLayout accepts the six 1766-L32 catalogs with the layout above, 7 expansion slots, and refuses modules the expansion catalog does not list for bulletin 1766. Unknown 1766 catalogs are refused with the known list.
- Address checks use the controller's slot range (1 to 4 on the 1100, 1 to 7 on the 1400) with the matching citation.
- The address dropdown offers exactly the points of the selected catalog: 20 DI, 12 DO, and on the A catalogs 4 AI words and 2 AO words. Slot heading "Slot 0 embedded (1766-L32BWAA)".
- Analog devices work on I:0.4 to I:0.7 (constant, ramp, sensor, follow), clamped to 0 to 4095. A follow device can read the embedded analog outputs O:0.4 and O:0.5 (Program and Fault give 0 on the outputs as before).
- Templates: the analog constant and follow templates now describe the 1400 channels; templates still fill no address.
- Identity guard behind the capability flag SimCapabilities.IdentityGuard (default on): SimHostIdentity.Check refuses a 1766 sim against an emulator that reports 1100 identity (ENIP product name "1763-L16BWA B/9.00", /sim/status "catalog", or the I/O layout catalog), and the other way round. Used in the emulator plug-in (Ml1100SimLoader.Load, before any mapping) and in the Operator Station "Load this sim" button. With the flag off the layout and validator still refuse the mismatch.
- Machine Sim command line: without --catalog it now takes the catalog from the .SLC's NAME.controller.json.

Logic (Studio500.Ladder, Studio500.Desktop, Logic 1.5.0):
- ControllerCatalog: the 4 MicroLogix 1100 and 6 MicroLogix 1400 catalog numbers with DI, DO, AI, AO, analog raw range, embedded I:0 and O:0 sizes, max expansion, the .SLC processor type and citations. Verify checks that the Sim agrees on every count.
- The .SLC processor type is the same for every 1400 catalog ("Bul.1766 MicroLogix 1400 Series B", SLOT 0 SCAN_IN 8 SCAN_OUT 6 G_FILE 17, unchanged from BlankProgram), so the catalog number lives in NAME.controller.json next to the .SLC ({"schema":"studio500.controller","version":1,"catalog":"1766-L32BWAA"}). Load reads it (ignored if it names the other family), Save As writes it, Save rewrites it with the usual backup of the old one. RSLogix 500 never sees it.
- Controller Properties (Controller > Controller Properties) is now a window: processor type from the .SLC, the catalog dropdown for the program's family, the program's own SLOT 0 sizes, the catalog's embedded I/O, addresses and citations, and the 1100 to 1400 file differences below.
- New Project API: BlankProgram.Create / WriteFile take an optional catalog and write the sidecar. The Launcher's New Project dialog is not changed (Launcher 1.1.0 is frozen), so a new 1400 project from the Launcher picks the catalog afterwards in Controller Properties.
- I/O Configuration already offered 7 slots on the 1400 (build 1105); a 7-card 1400 project exports a sim ioConfig the Sim now accepts.

Verify and HostCheck: section 20b in Verify (1400 layout, addresses, dropdown, analog follow, identity guard with mocked identities, Logic catalog and sidecar, citation lines, no dashes). HostCheck: the real loader refuses a 1766 sim by the identity guard, the emulator's real ENIP product name is parsed and refused, /sim/status catalog parses, and with the flag off the 1766 sim is still refused.

## 3. 1100 to 1400 data and function file differences (listed, not implemented)

| Difference | Citation |
|---|---|
| Function files PTO and PWM (1100) are PTOX and PWMX (1400) | 1763-RM001D lines 1682-1683, 2209-2211; 1766-RM001J lines 1705-1706, 2315-2317 |
| Communications status: CS (1100), CS0 and CS2 (1400) | 1763-RM001D line 1695; 1766-RM001J lines 1716-1721, 2330-2331 |
| Ethernet status: ES (1100), ES1 for Channel 1 (1400) | 1763-RM001D line 1699; 1766-RM001J lines 1730, 2334 |
| Data file type (A) ASCII listed for files 9 to 255 on the 1400 only | 1766-RM001J line 1723; 1763-RM001D lines 1693-1718 |
| RIX: both list it; the 1100 notes OS Series B FRN 4 or later | 1763-RM001D lines 1716-1718; 1766-RM001J lines 1731-1732 |
| S2: Logic already uses the 1766-RM001J Table 209 offline defaults for both families | StatusFile.cs; no change |

None of these are added to Logic in this build. The address display list (AddressDisplay.cs) still names PTO, PWM, CS and ES only.

## 4. What needs the emulator's 1766 model

- H1 PCCC and ENIP identity for the 1766 model (product name and processor type in Identify / List Identity). Our guard only needs the family prefix ("1766-" or "Bul.1766"); please report the catalog in /sim/status "catalog" as today.
- H2 IoLayout.ForCatalog for 1766-L32: I:0 8 and O:0 6 words with the word kinds in section 1 (DI 0xFFFF and 0x000F, DO 0x0FFF, AI words 4-7 and AO words 4-5 on the A catalogs, the rest Reserved), 7 expansion slots, and slot-for-slot agreement with Studio500.Sim (Ml1100SimLoader refuses any disagreement).
- H3 Data table defaults for a 1400 program: S2 66 words and the default I1 / O0 sizes from the 1766 exports; the 1400 function files (PTOX, PWMX, CS0, CS2, ES1) as the model needs them.
- H4 Embedded analog scan: field image words I:0.4 to I:0.7 copied into I1 each scan (one scan behind, like I:0.4/I:0.5 on the 1100), and O:0.4/O:0.5 on the physical outputs, 0 in Program, Fault and Run with Fault.
- H5 The emulator plug-in picks up the identity guard on its next build (Ml1100SimLoader.cs and the new SimHostIdentity.cs in Studio500.Sim). Nothing in the emulator tree was edited and the emulator was not rebuilt.

## 5. Open citations

- C1 Inputs I/16 to I/19 at I:0.1/0 to I:0.1/3: derived from 1766-RM001J lines 1358-1359, not printed as a table; from RSLogix exports, not real-PLC verified. Confirm on a real 1400 (upload or bench capture).
- C2 Embedded file sizes (I:0 8, O:0 6) per catalog: from RSLogix exports, not real-PLC verified. Both exports say Series B but not which catalog. Confirm with an export from a 1766-L32xxxA project and on a real 1400.
- C3 Analog over-range / under-range reporting on the embedded channels (spec 9: stuckAt only; open-wire and over-range faults stay refused).
- C4 Embedded analog input filter (10, 50, 60, 250 Hz, default 10 Hz, 1766-RM001J lines 1453-1469) and the input configuration in G_FILE: not modelled; the sim writes the raw word directly.
- C5 1100 embedded file size conflict (unchanged, for the record): SLOTS.SLC line 5 says SCAN_IN 6 SCAN_OUT 4, BENCH_R0_ML1100.SLC line 5 says SCAN_IN 8 SCAN_OUT 6. Logic always keeps the program's own SLOT 0 line.
- C6 Appendix A "1766-L32AWA/A" analog label conflict (flagged in The emulator model's ml1400-model-sources.md section 1 and UNKNOWN item 8): 1766-UM001P Appendix A heads the general specification "Number of I/O 24 inputs (20 digital and 4 analog) and 14 outputs (12 digital and 2 analog)" (lines 6521-6525) and the analog tables (lines 6567-6619) "1766-L32AWA/A, 1766-L32BWA/A, 1766-L32BXB/A". Chapter 1 (lines 512-514, 560-580) and 1766-RM001J (lines 846-873, 1446-1520) give embedded analog only to 1766-L32AWAA, BWAA and BXBA. The manuals do not explain the "/A" suffix. Studio 500 follows Chapter 1 and RM001J (no analog on L32AWA, BWA, BXB) and shows this conflict in Controller Properties, the Launcher New Project dialog and the Machine Sim header for every 1400 catalog. Unresolved until a real 1400 is checked.
