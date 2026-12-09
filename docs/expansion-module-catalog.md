# 1762 Expansion I/O Catalog for the Studio 500 Logic App

For the Logic app I/O Configuration list (the RSLogix 500 "Current Cards Available" list) on MicroLogix 1100 (Bulletin 1763) and MicroLogix 1400 (Bulletin 1766).

Generated 2026-11-24, morning, America/New_York.

**Rule:** every fact below is cited to a file and line in the Studio 500 reference library, or to an RSLogix ASCII export. Nothing is guessed. Items the manuals do not state are marked UNVERIFIED.

## Sources used

| Short name | Library file |
| --- | --- |
| 1763-UM001G | `<referencesDir>/micrologix-1100/txt/1763-UM001G-EN-P_MicroLogix_1100_User_Manual_May2024.txt` |
| 1763-RM001D | `<referencesDir>/micrologix-1100/txt/1763-RM001D-EN-P_MicroLogix_1100_Instruction_Set_Reference_Manual_September2011.txt` |
| 1766-UM001P | `<referencesDir>/micrologix-1400/txt/1766-UM001P-EN-P_MicroLogix_1400_User_Manual_March2024.txt` |
| 1766-RM001J | `<referencesDir>/micrologix-1400/txt/1766-RM001J-EN-P_MicroLogix_1400_Instruction_Set_Reference_Manual_June2023.txt` |
| 1761-SG001I | `<referencesDir>/micrologix-1400/txt/1761-SG001I-EN-P_MicroLogix_Programmable_Controllers_Selection_Guide_February2024.txt` |
| 1762-PC010C | `<referencesDir>/micrologix-1400/txt/1762-PC010C-EN-P_MicroLogix_Expansion_IO_Modules_Product_Information_December2023.txt` |
| SLOTS.SLC | `captures/expansion-slots-20261124/SLOTS.SLC` (an 1100 export, 2026-11-24) |
| 1762-UM002A | `<referencesDir>/micrologix-expansion-1762/txt/1762-UM002A-EN-P_MicroLogix_1200_Thermocouple_mV_Input_Module_User_Manual_July2002.txt` |
| 1762-UM003A | `<referencesDir>/micrologix-expansion-1762/txt/1762-UM003A-EN-P_MicroLogix_1200_RTD_Resistance_Input_Module_User_Manual_February2003.txt` |
| 1762-IN005C | `<referencesDir>/micrologix-expansion-1762/txt/1762-IN005C-EN-P_MicroLogix_1762-IF2OF2_Analog_Input_Output_Module_Installation_Instructions_July2013.txt` |
| 1762-IN010D | `<referencesDir>/micrologix-expansion-1762/txt/1762-IN010D-EN-P_MicroLogix_1200_16-point_DC_Input_Module_Installation_Instructions_October2024.txt` |
| 1762-IN012D | `<referencesDir>/micrologix-expansion-1762/txt/1762-IN012D-EN-P_MicroLogix_1200_4-channel_Voltage_Current_Analog_Input_Module_Installation_Instructions_October2024.txt` |
| 1762-IN014C | `<referencesDir>/micrologix-expansion-1762/txt/1762-IN014C-EN-P_MicroLogix_1200_RTD_Resistance_Input_Module_Installation_Instructions_December2023.txt` |
| 1762-IN016D | `<referencesDir>/micrologix-expansion-1762/txt/1762-IN016D-EN-P_1762-OF4_Analog_Output_Module_Installation_Instructions_June2013.txt` |

Word counts and I:/O: layouts were first taken from the controller instruction set manuals (1763-RM001D and 1766-RM001J). The module manuals added on 2026-11-24 are now the primary source for configuration-file word counts and for confirming the IT4, IR4, IF4, OF4, IF2OF2, and IQ16 image tables. The manuals do not use the RSLogix `SCAN_IN` / `SCAN_OUT` / `G_FILE` names. Those names appear in SLOTS.SLC and are used here only for the cross-check.

There is no 1762-UM004. OF4 and IF2OF2 maps come from 1762-IN016D and 1762-IN005C. 1762-IN011 (OB16 install) and the other discrete install instructions are still not in the library. 1762-IN016D's title page catalog number is 1762-OF4.

## 1. Maximum expansion modules and placement rules

| Controller | Max expansion modules | Slot addresses | Citations |
| --- | --- | --- | --- |
| MicroLogix 1100 (1763) | 4, in any combination | Embedded I/O is slot 0. Expansion is slots 1 through 4, counted left to right. | 1763-UM001G lines 500-501 and 9009-9014; 1763-RM001D lines 643-656 and 1191-1192 |
| MicroLogix 1400 (1766) | 7, in any combination | Embedded I/O is slot 0. Expansion is slots 1 through 7, counted left to right. | 1766-UM001P lines 616-618 and 14197-14201; 1766-RM001J lines 893-901; 1761-SG001I lines 72 and 93 |

The 1762 bus is a rackless ribbon-cable chain, not a modular chassis with banks. A search of 1763-UM001G, 1763-RM001D, 1766-UM001P, and 1766-RM001J found no bank rules and no rule that forbids any of the listed 1762 catalogs from any expansion slot. The only combination limits stated are the maximum module count and the system loading (current and heat) checks below.

Physical rules that are stated:

- Expansion modules attach to the controller or to the next module by a flat ribbon cable (1766-UM001P line 1482 area, "Connect Expansion I/O Modules"; 1763-UM001G has the same topic).
- 1762 expansion I/O must be mounted horizontally (1763-UM001G line 1287; 1766-UM001P line 1450).
- Allow 50 mm (2 in.) of space on all sides of the controller system for ventilation (1763-UM001G line 1094; 1766-UM001P line 1254).
- In Class I Division 2 applications, all modules must be mounted in direct contact (1766-UM001P line 1514).
- Modules are Bulletin 1762 only for these controllers (1763-RM001D lines 643-644; 1766-RM001J lines 893-894). No other I/O family is listed as legal expansion on 1100 or 1400.

### Power / current-budget limits

Load is drawn from the controller power supply. Calculated 5V DC and 24V DC current, and system loading in watts, must be less than the maximum allowable values (1763-UM001G lines 9016-9023 and 9064-9067; 1766-UM001P lines 14202-14208 and 14248-14251). Both user manuals also say to see the module Installation Instructions for current requirements not listed in the table (1763-UM001G line 9052; 1766-UM001P line 14236). Those INs are not in the library.

Maximum allowable accessory/expansion current and system loading, as named in the validation tables:

| Controller catalogs named in the table | Max current | Max system loading | Sensor supply (if listed) | Citation |
| --- | --- | --- | --- | --- |
| 1763-L16AWA, 1763-L16BBB, or 1763-L16DWD | 800 mA at 5V DC, 700 mA at 24V DC | 20.8 W | (not in Table 52) | 1763-UM001G lines 9068-9076 |
| 1763-L16BWA | 800 mA at 5V DC, 700 mA at 24V DC | 16.4 W | 200 mA at 24V DC | 1763-UM001G lines 9078-9088 |
| 1766-L32AWA or 1766-L32BXB | 1225 mA at 5V DC, 1155 mA at 24V DC | 33.845 W | (not in Table 59) | 1766-UM001P lines 14252-14260 and 14315-14323 |
| 1766-L32BWA | 1225 mA at 5V DC, 1155 mA at 24V DC | 39.845 W | 250 mA at 24V DC | 1766-UM001P lines 14262-14273 and 14325-14335 |

UNVERIFIED: 1766-L32AWAA, 1766-L32BWAA, and 1766-L32BXBA are not named in Tables 59, 60, 62, or 63, so their maximum allowable current and loading are not stated there.

Device current used in the worksheets (same figures in both user manuals):

| Catalog | 5V DC (mA) | 24V DC (mA) | Citations |
| --- | --- | --- | --- |
| 1762-IA8 | 50 | 0 | 1763-UM001G lines 9032, 9100; 1766-UM001P lines 14217, 14285 |
| 1762-IF4 | 40 | 50 | 1763-UM001G 9033, 9101; 1766-UM001P 14218, 14286 |
| 1762-IF2OF2 | 40 | 105 | 1763-UM001G 9034, 9102; 1766-UM001P 14219, 14287 |
| 1762-IQ8 | 50 | 0 | 1763-UM001G 9035, 9103; 1766-UM001P 14220, 14288 |
| 1762-IQ16 | 70 | 0 | 1763-UM001G 9036 and footnote (2) at 9053 (Series B and C only); 1766-UM001P 14221, 14237 |
| 1762-IQ32T | 170 | 0 | 1763-UM001G 9037; 1766-UM001P 14222 |
| 1762-IR4 | 40 | 50 | 1763-UM001G 9038; 1766-UM001P 14223 |
| 1762-IT4 | 40 | 50 | 1763-UM001G 9039; 1766-UM001P 14224 |
| 1762-OA8 | 115 | 0 | 1763-UM001G 9040; 1766-UM001P 14225 |
| 1762-OB8 | 115 | 0 | 1763-UM001G 9041; 1766-UM001P 14226 |
| 1762-OB16 | 175 | 0 | 1763-UM001G 9042; 1766-UM001P 14227 |
| 1762-OB32T | 175 | 0 | 1763-UM001G 9043; 1766-UM001P 14228 |
| 1762-OF4 | 40 | 165 | 1763-UM001G 9044; 1766-UM001P 14229 |
| 1762-OV32T | 175 | 0 | 1763-UM001G 9045; 1766-UM001P 14230 |
| 1762-OW8 | 80 | 90 | 1763-UM001G 9046; 1766-UM001P 14231, 14299 |
| 1762-OW16 | 140 | 180 | 1763-UM001G 9047-9048 and footnote (2); 1766-UM001P 14232, 14300, 14312 |
| 1762-OX6I | 110 | 110 | 1763-UM001G 9049; 1766-UM001P 14233, 14308 |
| 1762-IQ8OW6 | 110 | 80 | 1763-UM001G 9050; 1766-UM001P 14234, 14309 |

## 2. Modules supported by each controller

Both user manuals list the same 18 Bulletin 1762 catalogs, grouped as Digital, Analog, and Temperature. Product information 1762-PC010C line 4 lists the same 18 catalog numbers. The 1100 list is 1763-UM001G lines 514-535. The 1400 list is 1766-UM001P lines 625-647. 1763-RM001D lines 643-645 and 1766-RM001J lines 893-895 say Bulletin 1762 modules provide discrete and analog I/O and specialty modules, up to the controller maximum, in any combination.

Module count per controller: **18 modules on the 1100, 18 on the 1400, the same set.**

| Catalog | Description (from the user manuals) | Type | Points / channels | 1100 | 1400 |
| --- | --- | --- | --- | --- | --- |
| 1762-IA8 | 8-point 120V AC input module | DI | 8 inputs | yes | yes |
| 1762-IQ8 | 8-point sinking/sourcing (1400: sink/source) 24V DC input module | DI | 8 inputs | yes | yes |
| 1762-IQ16 | 16-point sinking/sourcing 24V DC input module | DI | 16 inputs | yes | yes |
| 1762-IQ32T | 32-point sinking/sourcing 24V DC input module | DI | 32 inputs | yes | yes |
| 1762-OA8 | 8-point 120/240V AC Triac output module | DO | 8 outputs | yes | yes |
| 1762-OB8 | 8-point sourcing 24V DC output module | DO | 8 outputs | yes | yes |
| 1762-OB16 | 16-point sourcing 24V DC output module | DO | 16 outputs | yes | yes |
| 1762-OB32T | 32-point sourcing 24V DC output module | DO | 32 outputs | yes | yes |
| 1762-OV32T | 32-point sinking 24V DC output module | DO | 32 outputs | yes | yes |
| 1762-OW8 | 8-point AC/DC relay output module | DO | 8 outputs | yes | yes |
| 1762-OW16 | 16-point AC/DC relay output module | DO | 16 outputs | yes | yes |
| 1762-OX6I | 6-point isolated AC/DC relay output module | DO | 6 outputs | yes | yes |
| 1762-IQ8OW6 | 8-point sinking/sourcing 24V DC input and 6-point AC/DC relay output module | combo (DI+DO) | 8 inputs, 6 outputs | yes | yes |
| 1762-IF4 | 4-channel voltage/current analog input module | AI | 4 channels | yes | yes |
| 1762-OF4 | 4-channel voltage/current analog output module | AO | 4 channels | yes | yes |
| 1762-IF2OF2 | Combination 2-channel input 2-channel output voltage/current analog module | combo (AI+AO) | 2 AI, 2 AO | yes | yes |
| 1762-IR4 | 4-channel RTD/resistance input module | RTD | 4 channels | yes | yes |
| 1762-IT4 | 4-channel thermocouple/mV input module | thermocouple | 4 channels plus a CJC sensor in the status bits | yes | yes |

Wording differs slightly ("sinking/sourcing" in 1763-UM001G vs "sink/source" in 1766-UM001P). The catalogs and point counts are the same.

## 3. Per-module input and output word counts and layouts

Address format is `X:s.w/b` (or `X:s/b` for word 0). Embedded I/O is slot 0. Expansion begins at slot 1 (1763-RM001D lines 1163-1194; 1766-RM001J lines 1330-1347). Each expansion slot has its own I:s and/or O:s file. A module with no inputs has no input image; a module with no outputs has no output image. That matches SLOTS.SLC, which has I:1 and not O:1 for the IQ16, O:2 and not I:2 for the OB16, I:3 for the IT4, and both I:4 and O:4 for the OF4.

`inWords` / `outWords` / `configWords` below are the number of words shown in the image and configuration tables (word numbers are 0-based, so words 0 through n means n+1 words).

The 1400 maps are the same word counts and the same bit layouts as the 1100 maps. 1100 citations are given first; 1400 equivalents follow.

### Discrete

| Catalog | inWords | outWords | Layout | 1100 citation | 1400 citation |
| --- | --- | --- | --- | --- | --- |
| 1762-IA8, 1762-IQ8, 1762-IQ8OW6 (input side) | 1 | (see output row for IQ8OW6; 0 for IA8 and IQ8) | Word 0, bits 0-7 = terminals 0-7. Bits 8-15 unused (always 0). | 1763-RM001D 679-699 | 1766-RM001J 919-922 |
| 1762-IQ16 | 1 | 0 | Word 0, bits 0-15 = terminals 0-15. Confirmed in 1762-IN010D lines 547-554; that IN has no configuration data file, and it says the word number is always zero for this module (line 569). | 1763-RM001D 702-717; 1762-IN010D 547-569 | 1766-RM001J 935 |
| 1762-IQ32T | 2 | 0 | Word 0 bits 0-15 = terminals 0-15; word 1 bits 0-15 = terminals 16-31. | 1763-RM001D 721-737 | 1766-RM001J 956-959 |
| 1762-OX6I, 1762-IQ8OW6 (output side) | (0 for OX6I; 1 in on IQ8OW6) | 1 | Word 0, bits 0-5 = terminals 0-5. Bits 6-15 always 0. | 1763-RM001D 740-755 | 1766-RM001J 973 |
| 1762-OA8, 1762-OB8, 1762-OW8 | 0 | 1 | Word 0, bits 0-7 = terminals 0-7. Bits 8-15 always 0. | 1763-RM001D 766-778 | 1766-RM001J 987 |
| 1762-OB16, 1762-OW16 | 0 | 1 | Word 0, bits 0-15 = terminals 0-15. | 1763-RM001D 781-796 | 1766-RM001J 1003 |
| 1762-OV32T, 1762-OB32T | 0 | 2 | Word 0 bits 0-15 = terminals 0-15; word 1 bits 0-15 = terminals 16-31. | 1763-RM001D 800-816 | 1766-RM001J 1019-1022 |

### Analog and temperature

| Catalog | inWords | outWords | Layout | 1100 citation | 1400 citation |
| --- | --- | --- | --- | --- | --- |
| 1762-IF2OF2 | 6 | 2 | Input words 0-1 = channel 0-1 data (raw/proportional or scaled-for-PID). Words 2-3 reserved. Word 4 general status (IN005C names SI and SO bits for input and output). Word 5 under/over flags. Output words 0-1 = channel 0-1 data. | 1763-RM001D 841-921; 1762-IN005C 787-873 | 1766-RM001J 1056-1130 |
| 1762-IF4 | 7 | 0 | Words 0-3 = channel 0-3 data with sign bit. Word 4 reserved plus S3-S0. Word 5 under/over flags. Word 6 reserved. No output data file is shown. The 7-word table, including reserved word 6, is confirmed in 1762-IN012D lines 622-634. | 1763-RM001D 923-973; 1762-IN012D 622-634 | 1766-RM001J 1131-1150 |
| 1762-OF4 | 2 | 4 | Input (status) word 0 = SO3-SO0 general status. Word 1 = UO/OO under/over flags for outputs 0-3. Output words 0-3 = channel 0-3 data. Confirmed in 1762-IN016D lines 678-752. Title page catalog number is 1762-OF4. | 1763-RM001D 975-1056; 1762-IN016D 678-752 | 1766-RM001J 1164-1228 |
| 1762-IR4 | 6 | 0 | Words 0-3 = channel 0-3 data. Word 4 = OC3-OC0 and S3-S0. Word 5 = under/over flags. Confirmed in 1762-UM003A lines 1607-1688 and 1762-IN014C lines 613-632. | 1763-RM001D 1069-1104; 1762-UM003A 1607-1688; 1762-IN014C 613-632 | 1766-RM001J 1235-1266 |
| 1762-IT4 | 6 | 0 | Words 0-3 = channel 0-3 data. Word 4 = OC4-OC0 (OC4 is the CJC sensor) and S4-S0. Word 5 = under/over flags including the CJC (U4, O4). Confirmed in 1762-UM002A lines 1457-1502. | 1763-RM001D 1115-1152; 1762-UM002A 1457-1502 | 1766-RM001J 1276-1315 |

### Configuration data files (G_FILE)

| Catalog | configWords | Layout | Citation | vs SLOTS.SLC |
| --- | --- | --- | --- | --- |
| 1762-IF2OF2 | 8 | Words 0-1 = input channel 0-1 format and type/range. Words 2-3 reserved. Words 4-5 = output channel 0-1 format and type/range. Words 6-7 reserved. Applied at going to run (GTR). | 1762-IN005C lines 881-914 | Not in this capture. |
| 1762-IF4 | 8 | Words 0-3 = per-channel data format, type/range, and filter select. Words 4-7 reserved. Applied at GTR. | 1762-IN012D lines 651-666 | Not in this capture. |
| 1762-OF4 | 8 | Words 0-3 = per-channel data format and type/range. Words 4-7 reserved. Applied at GTR. | 1762-IN016D lines 762-792 | Matches G_FILE 8 in SLOTS.SLC line 11. |
| 1762-IR4 | 5 | Words 0-3 = per-channel configuration. Word 4 = enable/disable cyclic calibration. The memory map states "five configuration words." | 1762-UM003A lines 1607-1623 and Table 3.3 at 1861-1888 | Not in this capture. |
| 1762-IT4 | 5 | Words 0-3 = per-channel enable, data format, input type, units, open-circuit, and filter. Word 4 = enable/disable cyclic calibration. The memory map states "five configuration words." | 1762-UM002A lines 1457-1458 and 1616-1647 | Conflict: SLOTS.SLC line 9 shows G_FILE 8. The manual table has words 0-4 only. The reason for the extra three words in the export is UNVERIFIED. |
| 1762-IQ16 | 0 | 1762-IN010D has an input data file only. No configuration data file is described. | 1762-IN010D lines 546-569 | Matches (no G_FILE in SLOTS.SLC line 7). |
| Other discrete modules in this capture (1762-OB16) | UNVERIFIED | 1762-IN011 was not available. SLOTS.SLC has no G_FILE for slot 2. |  | Capture has no G_FILE; not confirmed by a module manual. |
| Base 1763 slot 0 | UNVERIFIED | SLOTS.SLC shows G_FILE 9. No module or controller manual in this set states a slot 0 configuration word count. | SLOTS.SLC line 5 | Capture-only. |

### SLOTS.SLC cross-check (1100 project with four expansion modules)

From SLOTS.SLC lines 5-11 and the DATA I:/O: blocks:

| Slot | Catalog | SLC SCAN_IN / SCAN_OUT / G_FILE | Manual inWords / outWords / configWords | Result |
| --- | --- | --- | --- | --- |
| 0 | Bul.1763 MicroLogix 1100 Series B | 6 / 4 / G_FILE 9 | Analog values are in input words 4 and 5 (1763-RM001D 1309-1313), so the input file is at least 6 words. Total I:0 / O:0 length and G_FILE 9 are not stated in the manuals. | No conflict with the stated analog locations. Totals and G_FILE 9 remain UNVERIFIED as manual figures. |
| 1 | 1762-IQ16 | 1 / 0, no G_FILE | 1 / 0 / 0 (1762-IN010D 547-569) | Matches, including the absence of a configuration file. |
| 2 | 1762-OB16 | 0 / 1, no G_FILE | 0 / 1; config UNVERIFIED (1762-IN011 not in the library) | SCAN_IN/SCAN_OUT match. |
| 3 | 1762-IT4 | 6 / 0 / G_FILE 8 | 6 / 0 / 5 (1762-UM002A 1457-1458, 1496-1502, 1616-1647) | SCAN_IN/SCAN_OUT match. G_FILE 8 does not match the manual's 5 configuration words. |
| 4 | 1762-OF4 | 2 / 4 / G_FILE 8 | 2 / 4 / 8 (1762-IN016D 678-792) | Matches, including G_FILE 8. |

Input and output word counts match for every module in the capture. The IF4 7-word input table is confirmed by 1762-IN012D (words 0-6, word 6 reserved) but was not present in this capture.

1762-IN012D lines 780-781 list IF4 bus current as 40 mA at 5V DC and 80 mA at 24V DC. The 1100 and 1400 user-manual loading tables list 40 mA and 50 mA (1763-UM001G line 9033; 1766-UM001P line 14218). That 24V figure is a conflict between the October 2024 module IN and the controller UMs. It is left as a conflict, not resolved here.

## 4. 1766 embedded I/O by catalog

From 1766-UM001P "Controller Input and Output Description" lines 557-585, and 1766-RM001J Table 1 lines 847-880. The PDF-to-text tables wrap, so the grouping below follows the printed columns: analog "None" applies to L32BWA, L32AWA, and L32BXB; "4 voltage inputs, 2 voltage outputs" applies to L32BWAA, L32AWAA, and L32BXBA. Discrete point counts are consistent with 1761-SG001I lines 70-71 ("Each MicroLogix 1400 controller includes 20 digital inputs and 12 digital outputs. In addition, several models include 4 embedded analog inputs and 2 embedded analog outputs.").

| Catalog | Input power | User power | Discrete I/O | Embedded analog | Citations |
| --- | --- | --- | --- | --- | --- |
| 1766-L32BWA | 100/240V AC | 24V DC | 12 fast 24V DC inputs, 8 normal 24V DC inputs (20 DI), 12 relay outputs | None | 1766-UM001P 561-566; 1766-RM001J 851-856 |
| 1766-L32AWA | 100/240V AC (same power column as BWA in the table) | (no 24V user power listed) | 20 120V AC inputs, 12 relay outputs | None | 1766-UM001P 564-566 |
| 1766-L32BXB | 24V DC | None | 12 fast 24V DC inputs, 8 normal 24V DC inputs (20 DI), 6 relay outputs, 3 fast DC outputs, 3 normal DC outputs (12 DO) | None | 1766-UM001P 567-571 |
| 1766-L32BWAA | 100/240V AC | 24V DC | Same discrete as L32BWA (20 DI, 12 relay DO) | 4 voltage inputs, 2 voltage outputs | 1766-UM001P 573-578 |
| 1766-L32AWAA | (same AC power column) | (no 24V user power listed) | Same discrete as L32AWA (20 AC DI, 12 relay DO) | 4 voltage inputs, 2 voltage outputs | 1766-UM001P 576-578 |
| 1766-L32BXBA | 24V DC | None | Same discrete as L32BXB (20 DI, 12 DO including 3 fast DC) | 4 voltage inputs, 2 voltage outputs | 1766-UM001P 579-583; 1766-RM001J 868-880 |

Analog details, 1766-L32BWAA, 1766-L32AWAA, and 1766-L32BXBA only:

- Four 12-bit analog inputs, single-ended, 0 to 10V DC. Input words 4 through 7 hold channels 0 through 3. Raw range uses N = Vin x 4095/10, with 0V = 0, 5V = 2048, 10V = 4095. (1766-RM001J lines 1446-1515)
- Two 12-bit analog outputs, 0 to 10V DC. Output words 4 and 5 hold channels 0 and 1. Same 0 to 4095 scaling. (1766-RM001J lines 1517-1530; 1761-SG001I line 96)

UNVERIFIED: the manuals state where the embedded analog words sit, but they do not state the total I:0 or O:0 file length for any 1400 catalog. A 20-point discrete input image would need a bit above 15, so a second input word is implied by the addressing rule at 1766-RM001J lines 1346-1347 and the 1100 equivalent at 1763-RM001D lines 1193-1194, but a total word count is not written down.

1766-L32DWD appears in a firmware history table in 1766-UM001P (around line 721) but is not in the Controller Input and Output Description table. Its embedded I/O is UNVERIFIED here.

For comparison, MicroLogix 1100 embedded I/O (not requested as a 1766 row, but needed for the slot 0 cross-check):

| Catalog | Digital inputs | Analog inputs | Digital outputs | Citation |
| --- | --- | --- | --- | --- |
| 1763-L16AWA | 10 120V AC | 2 voltage, 0 to 10V DC | 6 isolated relays | 1763-UM001G Table 1, lines 457-471 |
| 1763-L16BWA | 6 24V DC + 4 high-speed 24V DC (10 DI) | 2 voltage, 0 to 10V DC | 6 isolated relays | same |
| 1763-L16BBB | 6 24V DC + 4 high-speed 24V DC (10 DI) | 2 voltage, 0 to 10V DC | 2 isolated relays, 2 24V DC FET, 2 high-speed 24V DC FET | same |
| 1763-L16DWD | 6 12-24V DC + 4 high-speed 12/24V DC (10 DI) | 2 voltage, 0 to 10V DC | 6 isolated relays | same |

The two 1100 analog inputs are 10-bit, 0 to 10V DC, in I:0 words 4 and 5 (channel 0 and channel 1). 1763-RM001D lines 1309-1313. Total I:0 / O:0 lengths are UNVERIFIED in the manuals (SLOTS.SLC shows 6 / 4).

## 5. RSLogix "Current Cards Available" compared with the manuals

The screenshot list was: 1762-IA8, IF2OF2, IF4, IQ8, IQ8OW6, IQ16, IQ32T, OA8, OB8, OB16, OB32T, OV32T, OW8, OW16, IT4, IR4, OF4, OX6I, and "Other - Requires I/O Card Type ID".

Every named 1762 catalog in that list is in both user manuals (section 2). No manual-listed 1762 module is missing from that list.

"Other - Requires I/O Card Type ID" is not a nineteenth 1762 catalog. 1762-UM003A lines 4334-4340 describe it as the RSLogix 500 I/O Configuration choice used to add a 1762-IR4 when the software is version 5.2 or lower (the generic extra-data dialog). 1762-UM002A lines 6636-6657 describe the same pre-5.5 generic configuration path for the 1762-IT4, without using that exact list wording. The numeric Type ID itself is not printed in either manual (the UM003 text says "enter the I/O module information as shown" next to a screenshot). The Type ID value remains UNVERIFIED. The Logic app should not present this as a module catalog; it is a legacy software entry path.

## 6. UNVERIFIED gaps

1. Why SLOTS.SLC shows G_FILE 8 for the 1762-IT4 while 1762-UM002A states five configuration words (words 0-4).
2. Configuration-file word counts for discrete modules other than 1762-IQ16, including 1762-OB16 (1762-IN011 is not in the library).
3. Base 1763 slot 0 G_FILE 9 and the total embedded I:0 and O:0 word counts for 1763 and for each 1766 catalog. Analog word locations are known; file length is not stated.
4. Maximum allowable current and system loading for 1766-L32AWAA, 1766-L32BWAA, and 1766-L32BXBA (those catalogs are not named in the 1400 validation tables).
5. Embedded I/O for 1766-L32DWD, if that catalog is still current.
6. The numeric I/O Card Type ID used by the RSLogix "Other -- Requires I/O Card Type ID" path (described in 1762-UM003A, value not printed).
7. The 1762-IF4 24V DC bus current conflict: 80 mA in 1762-IN012D vs 50 mA in 1763-UM001G / 1766-UM001P.
8. Test-mode output behavior remains outside this catalog (already an open item elsewhere).

## 7. What the Logic app I/O Configuration should offer

Offer all 18 catalogs in section 2 on both the 1100 and the 1400. Limit the number of expansion slots to 4 on a 1763 project and 7 on a 1766 project. Address expansion as slots 1-N, with slot 0 reserved for embedded I/O. Size each slot's I: and O: files from the inWords/outWords table, and size the configuration file from the configWords table where a module manual gives it (5 for IT4 and IR4, 8 for IF4, OF4, and IF2OF2, none for IQ16). For the IT4, the module manual is 5 words; if an imported RSLogix project carries G_FILE 8, do not silently change it without noting the conflict. Do not present "Other - Requires I/O Card Type ID" as a module catalog; it is a legacy RSLogix entry path.
