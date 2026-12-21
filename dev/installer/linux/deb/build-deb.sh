#!/usr/bin/env bash
# Build studio500_<version>_amd64.deb from a linux-x64 release stage folder (dev/package-release.sh --keep-stage).
# Installs to /opt/studio500 with /usr/bin wrappers, menu entries and hicolor PNG icons (16 to 256) made from the
# repository's .ico files with Python Pillow. Needs dpkg-deb (no fakeroot: --root-owner-group).
#
# Usage: dev/installer/linux/deb/build-deb.sh --stage DIR --version VERSION [--out DIR] [--maintainer "Name <email>"]
#   --maintainer  default: Bartlow Enterprises Ltd. <todd.harris@bartlowenterprises.com>
set -euo pipefail
HERE="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"; ROOT="$(cd "$HERE/../../../.." && pwd)"
STAGE=""; VERSION=""; OUT="$PWD"; MAINT=""
while [ $# -gt 0 ]; do
  case "$1" in
    --stage) STAGE="$2"; shift 2;; --version) VERSION="$2"; shift 2;;
    --out) OUT="$2"; shift 2;; --maintainer) MAINT="$2"; shift 2;;
    -h|--help) sed -n '2,8p' "$0"; exit 0;; *) echo "unknown option $1"; exit 2;;
  esac
done
[ -x "$STAGE/Studio500.Launcher" ] || { echo "--stage must be a linux-x64 release folder with Studio500.Launcher"; exit 2; }
[ -n "$VERSION" ] || { echo "--version is required"; exit 2; }
[ -n "$MAINT" ] || MAINT="Bartlow Enterprises Ltd. <todd.harris@bartlowenterprises.com>"
command -v dpkg-deb >/dev/null || { echo "dpkg-deb not found"; exit 1; }

WORK="$(mktemp -d)"; trap 'rm -rf "$WORK"' EXIT
PKG="$WORK/studio500"
mkdir -p "$PKG/DEBIAN" "$PKG/opt/studio500" "$PKG/usr/bin" "$PKG/usr/share/applications" "$PKG/usr/share/doc/studio500"
cp -a "$STAGE/." "$PKG/opt/studio500/"

# /usr/bin wrappers (the apps find their files from their own folder under /opt/studio500)
wrap() { printf '#!/bin/sh\nexec %s "$@"\n' "$2" > "$PKG/usr/bin/$1"; chmod 755 "$PKG/usr/bin/$1"; }
wrap studio500 /opt/studio500/Studio500.Launcher
wrap studio500-logic /opt/studio500/Logic/Studio500.Desktop
wrap studio500-machine-sim "/opt/studio500/Logic/Studio500.Desktop --machine-sim"
wrap studio500-emulator /opt/studio500/Emulator/Studio500Emulator.Ui
wrap studio500-server /opt/studio500/Server/Studio500.Server.Tray
APPS="launcher logic machine-sim emulator server"
if [ -x "$STAGE/View/Studio500.View" ]; then wrap studio500-view /opt/studio500/View/Studio500.View; APPS="$APPS view"; fi
for a in $APPS; do install -m 644 "$HERE/desktop/studio500-$a.desktop" "$PKG/usr/share/applications/"; done

# Icons: hicolor 16 32 48 64 128 256 from the .ico files (largest frame, resized when a size is missing)
python3 - "$ROOT" "$PKG/usr/share/icons/hicolor" "$APPS" <<'PY'
import sys, os
from PIL import Image
root, out, apps = sys.argv[1], sys.argv[2], sys.argv[3].split()
src = {
 'launcher': 'src/Studio500.Launcher/Assets/studio500-launcher.ico',
 'logic': 'src/Studio500.Desktop/Assets/studio500.ico',
 'machine-sim': 'dev/installer/icons/studio500-machine-sim.ico',   # its own icon (made by dev/installer/icons/make-machine-sim-icon.py)
 'emulator': 'emulator/src/Studio500Emulator.Ui/Assets/studio500-emulator.ico',
 'server': 'src/Studio500.Server.Tray/Assets/studio500-server.ico',
 'view': 'dev/installer/icons/studio500-view.ico',
}
for a in apps:
    ico = Image.open(os.path.join(root, src[a])); have = sorted(ico.info.get('sizes', []))
    for n in (16, 32, 48, 64, 128, 256):
        pick = (n, n) if (n, n) in have else max(have)
        ico.size = pick; ico.load()
        im = ico.convert('RGBA')
        if im.size != (n, n): im = im.resize((n, n), Image.LANCZOS)
        d = os.path.join(out, f'{n}x{n}', 'apps'); os.makedirs(d, exist_ok=True)
        im.save(os.path.join(d, f'studio500-{a}.png'))
PY

{ echo "Studio 500"; echo "Copyright (c) Bartlow Enterprises Ltd."; echo
  echo "No license file is included yet; all rights reserved by Bartlow Enterprises Ltd."
  echo "Third-party notices: /opt/studio500/THIRD-PARTY-NOTICES.md"; } > "$PKG/usr/share/doc/studio500/copyright"

SIZE="$(du -sk --exclude=DEBIAN "$PKG" | cut -f1)"
sed -e "s|@VERSION@|$VERSION|" -e "s|@INSTALLED_SIZE@|$SIZE|" -e "s|@MAINTAINER@|$MAINT|" "$HERE/control.in" > "$PKG/DEBIAN/control"
install -m 755 "$HERE/postinst" "$HERE/prerm" "$PKG/DEBIAN/"
find "$PKG" -type d -exec chmod 755 {} +
mkdir -p "$OUT"
DEB="$OUT/studio500_${VERSION}_amd64.deb"
dpkg-deb --root-owner-group -Zxz --build "$PKG" "$DEB"
echo "wrote $DEB"
