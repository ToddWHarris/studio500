# Studio 500 automation ports: how to

Use these ports to drive the real Studio 500 windows from a script, for example to record a demo. They are local only and off by default.

## One app

Start the app with `--automation-port N`, or set `STUDIO500_AUTOMATION_PORT=N`.

- The port listens on 127.0.0.1 only.
- `GET http://127.0.0.1:N/help` lists the commands.
- Every app has these commands: windows, window/press, window/type, window/check, menu and screenshot.
- Message boxes are never answered for you.

## The whole suite from the Launcher (Launcher 1.2.2)

Start the Launcher with a port:

    dotnet Studio500.Launcher.dll --automation-port 18750

Each app started from a Launcher tile or row gets its own port:

| App | Port | Example |
| --- | --- | --- |
| Launcher | N | 18750 |
| Logic | N+1 | 18751 |
| Emulator | N+2 | 18752 |
| Server status window | N+3 | 18753 |
| Machine Sim | N+4 | 18754 |
| View (Designer or HMI runtime, 0.4.5 or later) | N+5 | 18755 |
| Setup | N+6 | 18756 |

The headless Server has no automation port.

Example:

    curl -s -X POST http://127.0.0.1:18750/window/press -d '{"button":"Logic"}'
    curl -s http://127.0.0.1:18751/help
    curl -s http://127.0.0.1:18750/children

`/children` shows each app's port, pid, whether it still runs, and whether its port listens. When an app could not get its port, `/children` also says why.

## When a port is already in use

The app still starts, but without a port. `/children` and the Launcher's stderr say which port is in use and who holds it: the earlier copy of that app, or another program. Nothing is stopped. Close the program that holds the port, then press the tile again.

## Local check

`tools/check-launcher-child-ports.sh` runs these steps:

1. Starts the Launcher on its own virtual display with port 18750.
2. Presses Logic, Emulator and Server through the Launcher port.
3. Checks that 18751, 18752 and 18753 answer.
4. Presses Logic again.
5. Holds 18756 with another program and presses Setup.
6. Closes everything it started and checks that nothing is left.
