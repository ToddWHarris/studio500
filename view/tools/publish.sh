#!/bin/sh
# Publish Studio 500 View self-contained for one runtime (default win-x64; also linux-x64). Nothing is installed: the
# .NET runtime ships inside the output, so the target machine needs no .NET. Output: OUT (default ./publish/<rid>/View),
# the folder the suite release layout puts beside the Launcher, with projects/ (the generic Sample-Station) beside the exe.
# Usage: tools/publish.sh [win-x64|linux-x64] [OUT]
set -e
HERE=$(cd "$(dirname "$0")/.." && pwd)
RID=${1:-win-x64}
OUT=${2:-$HERE/publish/$RID/View}
rm -rf "$OUT" && mkdir -p "$OUT"
dotnet publish "$HERE/src/Studio500.View/Studio500.View.csproj" -c Release -r "$RID" --self-contained true -o "$OUT" \
  -p:DebugType=none -p:SatelliteResourceLanguages=en ${SUITE_SRC_DIR:+-p:SuiteSrcDir=$SUITE_SRC_DIR}
rm -f "$OUT"/*.pdb
mkdir -p "$OUT/projects"
cp -r "$HERE/projects/." "$OUT/projects/"
case "$RID" in win-*) for f in "$HERE"/tools/windows/*.cmd; do sed 's/$/\r/' "$f" > "$OUT/$(basename "$f")"; done; EXE=Studio500.View.exe ;; *) EXE=Studio500.View ;; esac
(cd "$OUT" && sha256sum "$EXE" Studio500.View.dll Studio500.View.Comms.dll > SHA256SUMS.txt)
echo "published $OUT"
