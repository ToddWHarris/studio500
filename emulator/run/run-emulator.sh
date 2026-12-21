#!/usr/bin/env bash
# Launch the Studio 500 Emulator status window with no terminal.
# Loopback only (127.0.0.1:44818). Not a real PLC.
set -euo pipefail
ROOT="$(cd "$(dirname "$0")/.." && pwd)"
export DOTNET_ROOT="${DOTNET_ROOT:-$HOME/.dotnet}"
export PATH="${DOTNET_ROOT}:${PATH}"
PUBLISH="$ROOT/publish-linux/Studio500Emulator.Ui.dll"
DLL="$ROOT/src/Studio500Emulator.Ui/bin/Release/net10.0/Studio500Emulator.Ui.dll"
if [[ -f "$PUBLISH" ]]; then
  DLL="$PUBLISH"
elif [[ ! -f "$DLL" ]]; then
  echo "Building Studio 500 Emulator panel…" >&2
  "$DOTNET_ROOT/dotnet" build -c Release "$ROOT/src/Studio500Emulator.Ui/Studio500Emulator.Ui.csproj" >/tmp/studio500-ml1100-emulator-build.log
fi
LOG="${STUDIO500_EMU_LOG:-/tmp/studio500-ml1100-emulator.log}"
# If we were started from a terminal, detach so closing that terminal does not kill the panel.
if [[ -t 0 || -t 1 ]]; then
  nohup "$DOTNET_ROOT/dotnet" "$DLL" "$@" </dev/null >"$LOG" 2>&1 &
  disown || true
  exit 0
fi
exec "$DOTNET_ROOT/dotnet" "$DLL" "$@"
