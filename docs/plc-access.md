# PLC access settings (plc-access.json)

Studio 500 reads its local PLC access lists from one per-user config file, `plc-access.json`. The file is not part of
the repository and is not installed by the build. When the file is missing or cannot be read, the shipped defaults
apply: no PLC address may be written to and no address is on the block list (fail safe).

## Location

| System | Default path |
|---|---|
| Windows | `%APPDATA%\Studio500\plc-access.json` |
| Linux | `$XDG_CONFIG_HOME/studio500/plc-access.json`, or `~/.config/studio500/plc-access.json` |

Set the environment variable `STUDIO500_PLC_ACCESS` to read a file from another path.

## Keys

| Key | Meaning | Shipped default |
|---|---|---|
| `allowedWriteIps` | PLC addresses Studio 500 may write to (downloads, data writes, forces, channel changes, clear memory). Exact IP match. | empty: no PLC writes |
| `blockIps` | Addresses that Device Browser and every other PLC contact never use (the default Exclude List). | empty |
| `hmiBlockedRealPlcHosts` | Real-PLC placeholder endpoints written, marked blocked and read-only, into a new View project's `station.json`. | empty: no placeholder |
| `stationIdPattern` | Optional regex; group 1 is the station id taken from a program or sim file name. | none: the part before the first space or underscore |
| `ml1400Channel1Ip` | The one Channel 1 address a MicroLogix 1400 (1766) download image must keep (the download write lock). Set it to your own PLC's address. | unset: the 1766 download plan is blocked with a message that names this key and the file |
| `toolsRoot` | Optional folder that holds the emulator install (`Studio500Emulator/...`). | `<user profile>/Bartlow/Tools`, or `STUDIO500_TOOLS` |

Loopback (127.0.0.1, the emulator and Machine Sim) is always allowed, even with an empty `allowedWriteIps`.

The communications list (`plc-connections.json`) lives in the same per-user config folder. If an older copy exists in a
`config` folder next to the working directory or the program (or in the folder of `STUDIO500_CONFIG`) and the per-user file does
not exist yet, Studio 500 copies it into the per-user folder once, leaves the old file where it is, and reads only the new
one from then on. `STUDIO500_CONNECTIONS_FILE` still overrides the location.

If the communications list (`plc-connections.json`) has its own `browseExclude` entry, that list is used as the
Exclude List. If it has no `browseExclude` entry, `blockIps` from `plc-access.json` is used.

## Example

```json
{
  "allowedWriteIps": ["192.0.2.10"],
  "blockIps": [],
  "hmiBlockedRealPlcHosts": [],
  "ml1400Channel1Ip": "",
  "stationIdPattern": ""
}
```

192.0.2.10 is a placeholder. Put in the addresses of your own PLCs. An empty or invalid `ml1400Channel1Ip` counts as unset. Restart Studio 500 after editing the file.
