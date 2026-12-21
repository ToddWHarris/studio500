#!/usr/bin/env bash
# Start Studio 500 from this clone on Linux: the Launcher by default (falls back to Logic).
# Usage: dev/start-studio500.sh [launcher|logic|emulator|server|view] [--no-build] [--foreground]
set -u
ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
APP=launcher; NOBUILD=0; FG=0
for a in "$@"; do
  case "$a" in
    launcher|logic|emulator|server) APP="$a" ;;
    --no-build) NOBUILD=1 ;;
    --foreground) FG=1 ;;
    *) echo "unknown option: $a"; exit 2 ;;
  esac
done
DOTNET="$(command -v dotnet || true)"
[ -z "$DOTNET" ] && [ -x "$HOME/.dotnet/dotnet" ] && DOTNET="$HOME/.dotnet/dotnet" && export DOTNET_ROOT="${DOTNET_ROOT:-$HOME/.dotnet}"
[ -z "$DOTNET" ] && { echo ".NET 10 was not found. Run dev/setup.sh first."; exit 1; }

info() { # name -> "project|outdir|assembly"
  case "$1" in
    launcher) echo "src/Studio500.Launcher/Studio500.Launcher.csproj|src/Studio500.Launcher/bin/Release/net10.0|Studio500.Launcher" ;;
    logic)    echo "src/Studio500.Desktop/Studio500.Desktop.csproj|src/Studio500.Desktop/bin/Release/net10.0|Studio500.Desktop" ;;
    emulator) echo "emulator/src/Studio500Emulator.Ui/Studio500Emulator.Ui.csproj|emulator/src/Studio500Emulator.Ui/bin/Release/net10.0|Studio500Emulator.Ui" ;;
    server)   echo "src/Studio500.Server.Tray/Studio500.Server.Tray.csproj|src/Studio500.Server.Tray/bin/Release/net10.0|Studio500.Server.Tray" ;;
    view)     echo "view/src/Studio500.View/Studio500.View.csproj|view/src/Studio500.View/bin/Release/net10.0|Studio500.View" ;;
  esac
}
ORDER="$APP"; [ "$APP" = launcher ] && ORDER="launcher logic"
for name in $ORDER; do
  IFS='|' read -r proj out asm <<< "$(info "$name")"
  dll="$ROOT/$out/$asm.dll"
  if [ ! -f "$dll" ]; then
    [ $NOBUILD -eq 1 ] && { echo "$name is not built: $dll"; continue; }
    echo "$name is not built yet. Building it (Release)..."
    "$DOTNET" build "$ROOT/$proj" -c Release -nologo -v minimal || { echo "Build failed. Run dev/setup.sh first."; exit 1; }
  fi
  [ -f "$dll" ] || continue
  cd "$ROOT/$out"
  if [ $FG -eq 1 ]; then exec "$DOTNET" "$dll"; fi
  nohup "$DOTNET" "$dll" >/dev/null 2>&1 &
  echo "Started Studio 500 $name (pid $!)."
  exit 0
done
echo "Could not find or build Studio 500 $APP. Run dev/setup.sh first."; exit 1
