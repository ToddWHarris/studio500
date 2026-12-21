#!/usr/bin/env bash
# Studio 500 setup for Linux. Same steps as setup.ps1:
#   1. checks for the .NET 10 SDK and, with your yes (or --yes), installs it for this user with Microsoft's
#      dotnet-install.sh into ~/.dotnet
#   2. creates the per-user folders (config ~/.config/studio500, data ~/.local/share/studio500, ~/Bartlow/Projects)
#   3. writes a default studio500-paths.json if there is none (never writes plc-access.json: PLC writes stay off);
#      hmiExecutable defaults to the View build in this clone (an existing non-empty value is kept)
#   4. dotnet restore and dotnet build -c Release for the suite, the emulator and View (view/)
#   5. validates and prints PASS or FAIL
# Usage: dev/setup.sh [--yes] [--skip-build] [--validate-only]
set -u
YES=0; SKIP_BUILD=0; VALIDATE_ONLY=0
for a in "$@"; do
  case "$a" in
    --yes|-y) YES=1 ;;
    --skip-build) SKIP_BUILD=1 ;;
    --validate-only) VALIDATE_ONLY=1 ;;
    -h|--help) sed -n 2,10p "$0"; exit 0 ;;
    *) echo "unknown option: $a"; exit 2 ;;
  esac
done
ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
FAILS=0
pass() { echo "  PASS  $*"; }
fail() { echo "  FAIL  $*"; FAILS=$((FAILS+1)); }
step() { echo; echo "== $*"; }

CONFIG_DIR="${XDG_CONFIG_HOME:-$HOME/.config}/studio500"
DATA_DIR="${STUDIO500_DATA:-${XDG_DATA_HOME:-$HOME/.local/share}/studio500}"
PROJECTS_DIR="${STUDIO500_PROJECTS_DIR:-$HOME/Bartlow/Projects}"
PATHS_FILE="${STUDIO500_PATHS:-$CONFIG_DIR/studio500-paths.json}"

[ -f "$ROOT/src/Studio500.sln" ] || { echo "src/Studio500.sln not found; run dev/setup.sh from the studio-500 clone"; exit 1; }

find_dotnet() {
  if command -v dotnet >/dev/null 2>&1; then command -v dotnet; return; fi
  for c in "${DOTNET_ROOT:-}/dotnet" "$HOME/.dotnet/dotnet" /usr/share/dotnet/dotnet /usr/lib/dotnet/dotnet; do
    [ -x "$c" ] && { echo "$c"; return; }
  done
}
sdk10() { [ -n "$1" ] && "$1" --list-sdks 2>/dev/null | awk '/^10\./{v=$1} END{print v}'; }

step ".NET 10 SDK"
DOTNET="$(find_dotnet)"; SDK="$(sdk10 "$DOTNET")"
if [ -z "$SDK" ] && [ $VALIDATE_ONLY -eq 0 ]; then
  ans=n
  if [ $YES -eq 1 ]; then ans=y; else read -r -p "The .NET 10 SDK is not installed. Install it for this user into ~/.dotnet now? [y/N] " ans; fi
  if [[ "$ans" =~ ^([yY]|[yY][eE][sS])$ ]]; then
    tmp="$(mktemp)"; curl -fsSL https://dot.net/v1/dotnet-install.sh -o "$tmp" && bash "$tmp" --channel 10.0 --install-dir "$HOME/.dotnet"
    rm -f "$tmp"
    export DOTNET_ROOT="$HOME/.dotnet"; export PATH="$HOME/.dotnet:$PATH"
    echo "  Add to your shell profile: export DOTNET_ROOT=\$HOME/.dotnet; export PATH=\$HOME/.dotnet:\$PATH"
    DOTNET="$(find_dotnet)"; SDK="$(sdk10 "$DOTNET")"
  else
    echo "  Skipped. Install the .NET 10 SDK (https://dotnet.microsoft.com/download/dotnet/10.0), then run setup.sh again."
  fi
fi
[ -n "$SDK" ] && pass ".NET SDK $SDK ($DOTNET)" || fail ".NET 10 SDK not found"

if [ $VALIDATE_ONLY -eq 0 ]; then
  step "Folders"
  for d in "$CONFIG_DIR" "$DATA_DIR" "$DATA_DIR/References" "$DATA_DIR/Samples" "$DATA_DIR/Emulator" "$PROJECTS_DIR"; do
    if [ -d "$d" ]; then echo "  exists   $d"; else mkdir -p "$d" && echo "  created  $d"; fi
  done
  step "Config"
  if [ -f "$PATHS_FILE" ]; then echo "  kept existing $PATHS_FILE"; else
    mkdir -p "$(dirname "$PATHS_FILE")"
    cat > "$PATHS_FILE" <<'JSON'
{
  "dataDir": "",
  "referencesDir": "References",
  "docsDir": "",
  "sampleSlcFile": "Samples/sample.SLC",
  "slotsSlcFile": "Samples/SLOTS.SLC",
  "uploadImageDir": "Samples/upload-image",
  "emulatorTemplateDir": "Emulator/ml1100-rss-template",
  "hmiExecutable": ""
}
JSON
    echo "  wrote $PATHS_FILE"
  fi
  # View: hmiExecutable defaults to this clone's View build. A value you set is kept; STUDIO500_HMI still wins.
  VIEW_EXE="$ROOT/view/src/Studio500.View/bin/Release/net10.0/Studio500.View"
  if command -v python3 >/dev/null 2>&1; then
    python3 - "$PATHS_FILE" "$VIEW_EXE" <<'PY'
import json, sys
p, exe = sys.argv[1], sys.argv[2]
try:
    d = json.load(open(p))
except Exception:
    print("  studio500-paths.json is not valid JSON; hmiExecutable not set"); sys.exit(0)
if str(d.get("hmiExecutable") or "").strip():
    print("  hmiExecutable kept: " + d["hmiExecutable"])
else:
    d["hmiExecutable"] = exe
    open(p, "w").write(json.dumps(d, indent=2) + "\n")
    print("  hmiExecutable set to this clone's View build: " + exe)
PY
  else
    echo "  python3 not found: hmiExecutable not set (the Launcher still finds view/ in this clone)"
  fi
  [ -f "$CONFIG_DIR/plc-access.json" ] && echo "  plc-access.json present (not changed)" \
    || echo "  No plc-access.json: PLC writes are off (the safe default). See docs/plc-access.md."
fi

if [ $VALIDATE_ONLY -eq 0 ] && [ $SKIP_BUILD -eq 0 ]; then
  step "Restore and build (Release)"
  if [ -z "$SDK" ]; then fail "build skipped: no .NET 10 SDK"; else
    for sln in src/Studio500.sln emulator/Studio500Emulator.slnx view/src/Studio500.View.slnx; do
      if "$DOTNET" restore "$ROOT/$sln" && "$DOTNET" build "$ROOT/$sln" -c Release --no-restore -nologo -v minimal; then
        pass "built $sln"; else fail "build $sln (check the internet connection for the first restore)"; fi
    done
  fi
fi

step "Validate"
for o in src/Studio500.Launcher/bin/Release/net10.0/Studio500.Launcher.dll src/Studio500.Desktop/bin/Release/net10.0/Studio500.Desktop.dll \
         src/Studio500.Server/bin/Release/net10.0/Studio500.Server.dll src/Studio500.Ladder.Verify/bin/Release/net10.0/Studio500.Ladder.Verify.dll \
         emulator/src/Studio500Emulator.Ui/bin/Release/net10.0/Studio500Emulator.Ui.dll \
         view/src/Studio500.View/bin/Release/net10.0/Studio500.View.dll; do
  [ -f "$ROOT/$o" ] && pass "build output $o" || fail "missing build output $o"
done
if [ -f "$PATHS_FILE" ]; then
  if python3 -c 'import json,sys; json.load(open(sys.argv[1]))' "$PATHS_FILE" 2>/dev/null || ! command -v python3 >/dev/null; then
    pass "config readable: $PATHS_FILE"; else fail "config is not valid JSON: $PATHS_FILE"; fi
else fail "config missing: $PATHS_FILE"; fi
[ -d "$PROJECTS_DIR" ] && pass "Projects folder $PROJECTS_DIR" || fail "Projects folder missing: $PROJECTS_DIR"

echo
if [ $FAILS -eq 0 ]; then echo "Setup PASSED. Start Studio 500 with dev/start-studio500.sh"; exit 0
else echo "Setup FAILED: $FAILS check(s) failed. See README.md, Troubleshooting."; exit 1; fi
