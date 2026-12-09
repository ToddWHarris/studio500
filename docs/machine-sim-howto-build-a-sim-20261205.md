# Build and edit a machine sim without touching JSON (Machine Sim, Logic 1.13.0)

For a person at the bench. You never open the .sim.json or .s5s file in a text editor. Everything below is in the Machine Sim window.
The screenshots were taken from the real windows (headless, Xvfb) on 4 Dec 2026 with the station A project I/O: a 1766-L32BWA plus slot 1 (1762-IQ16), slot 2 (1762-OW16) and slot 3 (1762-IQ16).

## What a sim is, in one minute

A sim pretends to be the machine around the PLC. It writes the PLC inputs (a switch you flip, a cylinder sensor, a pulsing counter) and reads the PLC outputs (a solenoid, a lamp). It never changes the PLC program. Each input can have only one driver. The sim only ever talks to the emulator on this computer (127.0.0.1), never to a real PLC.

## 1. Add an input behavior

1. Open Machine Sim (Launcher, or Logic Tools). Open an existing sim with Open... or start with New.
2. Click **Add input behavior...** in the toolbar.
3. Step 1, pick the input. The list holds the real inputs of the project, the embedded ones and every expansion slot, for example `I:1/3 Slot 1 1762-IQ16`. Type in Find to narrow it (for example `1/3`). An input that already has a driver is greyed out. Name (optional) is the label people will see.
4. Step 2, say what drives it:
   * **A switch I flip by hand.** The input stays on or off until you click it. Tick "A pushbutton: on only while I hold it" for a momentary button, "Normally closed contact" for a contact that reads 1 until opened, and "Also show it on the Operator Station" to get a button there.
   * **Follows a PLC output or bit.** Pick the PLC output or bit and the delays: on after N ms, off after N ms. Use it for a cylinder sensor or a clamp switch.
   * **Blinks on a timer.** On time and off time in ms, optionally only while a PLC bit is on.
   * **One pulse after a trigger.** When a PLC bit turns on, wait the delay, then turn the input on for the pulse time. Once per trigger.
   * **On while the PLC is on a step.** The input is on while a step number (for example N7:10) equals the number you choose, after an optional delay.
5. Step 3 shows the details and times. The sentence at the bottom says in plain words what the sim will do, for example: "I:3/2 (slot 3 1762-IQ16) turns on after 300 ms when I:1/3 (slot 1 1762-IQ16) is on, and turns off after 100 ms when that stops."
6. Click **Add to sim**. Nothing is written until you do.

![Manual switch](machine-sim-howto-20261205/wizard-manual.png)

![Follow an output with delays](machine-sim-howto-20261205/wizard-follow.png)

If something is wrong the button stays grey and the form says why in red, for example that the input already has a driver, that a time is not a whole number, or that an address is not on the controller. Nothing needs guessing.

![A plain-language problem](machine-sim-howto-20261205/wizard-problem.png)

## 2. See and edit what you built

The left list now has an **INPUT BEHAVIORS** section above DEVICES and RULES. Click one to see its sentence. **Change...** reopens the same form with your values. **Remove behavior** deletes the behavior and everything it made. The wizard makes ordinary devices and rules (they are listed under DEVICES and RULES), so the older editors still work on them. The **Checks** panel at the bottom lists problems in plain words and with the row they belong to.

![Machine Sim with three behaviors](machine-sim-howto-20261205/machinesim-behaviors.png)

## 3. Save, load, validate and run

* **Save** writes the sim next to the program (a .sim.json opened from before is saved as a .s5s beside it, and the old file is backed up).
* **Save, load and run** does the whole bench step in one click: it checks the sim (and refuses with the Checks list when there are errors), saves it, loads the saved file into the emulator on 127.0.0.1 and runs it. The Operator Station opens and shows the result.
* **Operator Station...** opens the panel with the switches and lamps. **Load this sim** there loads whichever saved file the picker shows.

![Operator Station with the new switch](machine-sim-howto-20261205/operator-station-behaviors.png)

## 4. See the I/O modules

**I/O modules...** (Machine Sim toolbar) and the I/O MODULES panel at the bottom of the Operator Station show the embedded I/O and each expansion slot from the project I/O config. Output lamps are live. Input lamps are live too when the emulator is 1.4.0 or newer (it publishes the input image at GET /io); with an older emulator only switches in the sim are live. An amber outline marks a forced point. Hover a lamp for the address and what drives it.

![I/O modules, live](machine-sim-howto-20261205/io-modules-live.png)

## 5. Test the demo flow without a person

`tools/demo-selftest/` has local-only scripts (127.0.0.1, no PLC): `run-all-parts.sh` runs each station A part on a fresh emulator plus Machine Sim, `check-behavior-wizard.py` drives the wizard windows and checks the result on the emulator, and `check-stepthrough.py` checks single scan, test continuous, rung step and breakpoints. They say what was tested by a script, not by a person.
