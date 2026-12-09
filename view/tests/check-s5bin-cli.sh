#!/usr/bin/env bash
# 0.3.12 S5BIN CLI checks: --migrate, --compile, run/validate/resolve a .s5r, refusals. Temp folders only; the repo
# projects/Sample-Station is only read. Usage: tests/check-s5bin-cli.sh   (from the View folder, after a Release build)
set -uo pipefail
export PATH=$HOME/.dotnet:$PATH
APP=src/Studio500.View/bin/Release/net10.0/Studio500.View.dll
T=$(mktemp -d /tmp/studio500-view-s5cli-XXXXXX)
export XDG_CACHE_HOME=$T/cache
M="$T/Projects/Plant/MACHINE 1"
mkdir -p "$M/View" "$M/Logic" "$M/Sim" "$M/original"
fail=0
ok() { echo "PASS $1"; }
no() { echo "FAIL $1"; fail=1; }
before=$(cd projects && find Sample-Station Sample-Station.hmi.json -type f -print0 | sort -z | xargs -0 sha256sum | sha256sum)

out=$(dotnet $APP --migrate projects/Sample-Station.hmi.json --out "$M/View/Sample-Station.s5v" 2>&1); rc=$?
[ $rc = 0 ] && [ -f "$M/View/Sample-Station.s5v" ] && ok "--migrate projects/Sample-Station.hmi.json --out View/Sample-Station.s5v: $out" || no "--migrate rc $rc: $out"
head -c 8 "$M/View/Sample-Station.s5v" | grep -q "S500BIN" && ok "the .s5v starts with S500BIN magic" || no "magic"
out=$(dotnet $APP --migrate projects/Sample-Station.hmi.json --out "$M/View/Sample-Station.s5v" 2>&1); rc=$?
[ $rc != 0 ] && echo "$out" | grep -q "never overwrites" && ok "--migrate refuses an existing --out (rc $rc)" || no "--migrate overwrite rc $rc: $out"
out=$(dotnet $APP --migrate projects/Sample-Station.hmi.json 2>&1); rc=$?
[ $rc = 2 ] && ok "--migrate without --out is a usage error" || no "--migrate no --out rc $rc"

out=$(dotnet $APP --validate --project "$M/View/Sample-Station.s5v" 2>&1); rc=$?
echo "$out" | tail -1 | grep -q "Sample-Station: 60 tags, 11 screens/popups, 5 alarm defs, 0 errors" && [ $rc = 0 ] && ok "--validate the .s5v: $(echo "$out" | tail -1)" || no "--validate .s5v rc $rc: $out"

out=$(dotnet $APP --compile "$M/View/Sample-Station.s5v" 2>&1); rc=$?
[ $rc = 0 ] && [ -f "$M/Runtime/Sample-Station.s5r" ] && ok "--compile View/Sample-Station.s5v -> Runtime/Sample-Station.s5r: $(echo "$out" | tr '\n' ' ')" || no "--compile rc $rc: $out"
srcsha=$(sha256sum "$M/View/Sample-Station.s5v" | cut -d' ' -f1)
echo "$out" | grep -q "sourceSha256=$srcsha" && ok "compile reports sourceSha256 = sha256 of the .s5v ($srcsha)" || no "sourceSha256"
out=$(dotnet $APP --compile "$M/View/Sample-Station.s5v" --out "$T/elsewhere/panel.s5r" 2>&1); rc=$?
[ $rc = 0 ] && [ -f "$T/elsewhere/panel.s5r" ] && ok "--compile --out DEST.s5r" || no "--compile --out rc $rc: $out"
out=$(dotnet $APP --compile "$M/View/Sample-Station.s5v" 2>&1); rc=$?
ls "$M/Runtime/backups/"Sample-Station.s5r.*.bak >/dev/null 2>&1 && ok "re-compile backs up the old .s5r: $(ls "$M/Runtime/backups/")" || no "runtime backup"
out=$(dotnet $APP --compile projects/Sample-Station.hmi.json 2>&1); rc=$?
[ $rc != 0 ] && echo "$out" | grep -q -- "--migrate" && ok "--compile refuses a legacy .hmi.json" || no "--compile legacy rc $rc: $out"

out=$(dotnet $APP --validate "$M/Runtime/Sample-Station.s5r" 2>&1); rc=$?
echo "$out" | tail -1 | grep -q "Sample-Station: 60 tags, 11 screens/popups, 5 alarm defs, 0 errors" && [ $rc = 0 ] && ok "--validate FILE.s5r (positional): $(echo "$out" | tail -1)" || no "--validate .s5r rc $rc: $out"
out=$(dotnet $APP --resolve --project "$M/Runtime/Sample-Station.s5r" 2>&1); rc=$?
echo "$out" | grep -q "^station=Sample-Station$" && echo "$out" | grep -q "^endpoint=127.0.0.1:44838$" && echo "$out" | grep -qF "version=$(sed -n "s|.*<Version>\(.*\)</Version>.*|\1|p" src/Directory.Build.props)+" && ok "--resolve the .s5r: $(echo "$out" | grep -E '^(version|station|endpoint)=' | tr '\n' ' ')" || no "--resolve .s5r: $out"
out=$(timeout 60 dotnet $APP --window "$M/View/Sample-Station.s5v" 2>&1); rc=$?
[ $rc = 1 ] && echo "$out" | grep -q "compile it with --compile" && ok "the panel refuses a .s5v (run the compiled .s5r)" || no "run .s5v rc $rc: $out"
out=$(timeout 60 dotnet $APP --design --project "$M/Runtime/Sample-Station.s5r" 2>&1); rc=$?
[ $rc = 1 ] && echo "$out" | grep -q "compiled runtime" && echo "$out" | grep -q "open the .s5v source" && ok "--design refuses a .s5r: $out" || no "design .s5r rc $rc: $out"
cp "$M/Runtime/Sample-Station.s5r" "$T/bad.s5r"; printf '\x00' | dd of="$T/bad.s5r" bs=1 seek=120 conv=notrunc 2>/dev/null
out=$(dotnet $APP --validate --project "$T/bad.s5r" 2>&1); rc=$?
[ $rc != 0 ] && echo "$out" | grep -q "damaged or is not a valid S5BIN v1 file" && ok "a damaged .s5r is refused: $out" || no "damaged .s5r rc $rc: $out"
# Runtime Restore: .s5r -> editable .s5v, lossless
out=$(dotnet $APP --restore "$M/Runtime/Sample-Station.s5r" --out "$T/Projects/restored/Sample-Station.s5v" 2>&1); rc=$?
[ $rc = 0 ] && echo "$out" | grep -q "^lossless:" && ok "--restore Runtime/Sample-Station.s5r --out restored/Sample-Station.s5v: $(echo "$out" | tr '\n' ' ')" || no "--restore rc $rc: $out"
out=$(dotnet $APP --validate --project "$T/Projects/restored/Sample-Station.s5v" 2>&1); rc=$?
echo "$out" | tail -1 | grep -q "Sample-Station: 60 tags, 11 screens/popups, 5 alarm defs, 0 errors" && ok "the restored .s5v validates: $(echo "$out" | tail -1)" || no "--validate restored rc $rc: $out"
out=$(dotnet $APP --restore "$M/Runtime/Sample-Station.s5r" --out "$T/Projects/restored/Sample-Station.s5v" 2>&1); rc=$?
[ $rc != 0 ] && echo "$out" | grep -q "never overwrites" && ok "--restore refuses an existing --out" || no "--restore overwrite rc $rc: $out"
out=$(dotnet $APP --restore "$M/Runtime/Sample-Station.s5r" 2>&1); rc=$?
[ $rc = 2 ] && ok "--restore without --out is a usage error" || no "--restore no --out rc $rc"
# run the .s5r in the GUI runtime: every screen renders (no PLC)
out=$(xvfb-run -a -s "-screen 0 1280x800x24" timeout 170 dotnet $APP --render-test-screens "$T/render" --project "$M/Runtime/Sample-Station.s5r" 2>&1); rc=$?
n=$(ls "$T/render"/*.png 2>/dev/null | wc -l)
[ $rc = 0 ] && [ "$n" -ge 9 ] && ok "the panel runtime renders the .s5r: $n screen PNGs" || no "render .s5r rc $rc, $n PNGs: $(echo "$out" | tail -3)"

after=$(cd projects && find Sample-Station Sample-Station.hmi.json -type f -print0 | sort -z | xargs -0 sha256sum | sha256sum)
[ "$before" = "$after" ] && ok "repo projects/Sample-Station byte-identical" || no "repo Sample-Station changed"
rm -rf "$T"
[ $fail = 0 ] && echo "RESULT: PASS" || echo "RESULT: FAIL"
exit $fail
