#!/usr/bin/env bash
# Run the Studio 500 scrub guard on its own (it also runs in every build). Exit code 0 = clean.
# It fails on a former customer name, a 192.168.1.x plant address, or a customer station or part name.
# Rules and the allowed-file list: eng/ScrubGuard.targets.
set -euo pipefail
ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
DOTNET="$(command -v dotnet || true)"
[ -z "$DOTNET" ] && [ -x "$HOME/.dotnet/dotnet" ] && DOTNET="$HOME/.dotnet/dotnet" && export DOTNET_ROOT="${DOTNET_ROOT:-$HOME/.dotnet}"
[ -z "$DOTNET" ] && { echo ".NET 10 SDK not found. Run dev/setup.sh first."; exit 1; }
"$DOTNET" msbuild "$ROOT/src/Studio500.Core/Studio500.Core.csproj" -t:Studio500ScrubGuard -nologo -v:minimal
