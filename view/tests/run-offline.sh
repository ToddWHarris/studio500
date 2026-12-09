#!/usr/bin/env bash
# Every offline check (no PLC, no emulator, no socket), logs in tests/. Run from linux-hmi-app/ after a Release build.
# Usage: tests/run-offline.sh   (from the View folder, after a Release build). Uses the generic projects/Sample-Station.
set -uo pipefail
export PATH=$HOME/.dotnet:$PATH
T=tests/Studio500.View.Tests/bin/Release/net10.0/Studio500.View.Tests.dll
APP=src/Studio500.View/bin/Release/net10.0/Studio500.View.dll
X() { xvfb-run -a -s "-screen 0 1280x800x24" "$@"; }
fail=0
r() { local name=$1; shift; "$@" > "tests/$name.log" 2>&1; local rc=$?; if grep -qE '^RESULT: FAIL|^FAIL ' "tests/$name.log" 2>/dev/null; then rc=1; fi; printf '%-22s %s\n' "$name" "$( [ $rc = 0 ] && echo PASS || echo "FAIL (rc $rc)")"; [ $rc = 0 ] || fail=1; }
for s in guard editor images bindings tagdb systags statepics presets missing clock layout manage s5bin s5v indicator ux dirty runstate recent screenops picker v03125 v03126 v03127 v03128 v040 v041 v042 v043 v044 v045 v050; do
  grep -q "case \"$s\"" tests/Studio500.View.Tests/Program.cs && r "$s" dotnet $T $s
done
r project dotnet $T project x projects/Sample-Station
r screensize dotnet $T screensize projects/Sample-Station
# 0.4.13 Animations: unit suite reads the shipped sample project to prove its render path is unchanged.
grep -q 'case "anim"' tests/Studio500.View.Tests/Program.cs && r anim dotnet $T anim x projects
# 0.4.14 picture per State Table row (Animations on an Image): unit suite on a temp copy of Sample-Station.
grep -q 'case "animpics"' tests/Studio500.View.Tests/Program.cs && r animpics dotnet $T animpics projects/Sample-Station
# 0.4.15 .. unit suite on the shipped sample project (never-write list, F writable and the float frame to a fake loopback PLC, tag tree, popups).
grep -q 'case "v0415"' tests/Studio500.View.Tests/Program.cs && r v0415 dotnet $T v0415 projects
# 0.4.16 the offline Help (library, per-element topics, contextual map, facts the text states checked against the code and the shipped sample project).
grep -q 'case "v0416"' tests/Studio500.View.Tests/Program.cs && r v0416 dotnet $T v0416 projects
dotnet $APP --validate --project projects/Sample-Station > tests/validate.log 2>&1; printf '%-22s %s\n' validate "$(tail -1 tests/validate.log)"
grep -q "Sample-Station: 60 tags, 11 screens/popups, 5 alarm defs, 0 errors" tests/validate.log || fail=1
[ -x tests/check-s5bin-cli.sh ] && r s5bin-cli tests/check-s5bin-cli.sh
[ -x tests/check-designer-no-login.sh ] && r designer-no-login tests/check-designer-no-login.sh
[ -x tests/check-automation.sh ] && r automation tests/check-automation.sh
[ -x tests/check-vd-designer.sh ] && r vd-designer tests/check-vd-designer.sh
r render-visibility X dotnet $APP --render-test-visibility tests/render-visibility --project projects/Sample-Station
r render-bindings X dotnet $APP --render-test-bindings tests/render-bindings --project projects/Sample-Station
grep -q -- "--render-test-systags" src/Studio500.View/Program.cs && r render-systags X dotnet $APP --render-test-systags tests/render-systags --project projects/Sample-Station
grep -q -- "--render-test-statepics" src/Studio500.View/Program.cs && r render-statepics X dotnet $APP --render-test-statepics tests/render-statepics --project projects/Sample-Station
grep -q -- "--render-test-presets" src/Studio500.View/Program.cs && r render-presets X dotnet $APP --render-test-presets tests/render-presets --project projects/Sample-Station
grep -q -- "--render-test-missing" src/Studio500.View/Program.cs && r render-missing X dotnet $APP --render-test-missing tests/render-missing --project projects/Sample-Station
grep -q -- "--render-test-clock" src/Studio500.View/Program.cs && r render-clock X dotnet $APP --render-test-clock tests/render-clock --project projects/Sample-Station
grep -q -- "--render-test-indicator" src/Studio500.View/Program.cs && r render-indicator X dotnet $APP --render-test-indicator tests/render-indicator --project projects/Sample-Station
grep -q -- "--render-test-ux" src/Studio500.View/Program.cs && r render-ux X dotnet $APP --render-test-ux tests/render-ux --project projects/Sample-Station
grep -q -- "--render-test-close" src/Studio500.View/Program.cs && r render-close X dotnet $APP --render-test-close tests/render-close --project projects/Sample-Station
grep -q -- "--render-test-v03126" src/Studio500.View/Program.cs && r render-v03126 X dotnet $APP --render-test-v03126 tests/render-v03126 --project projects/Sample-Station
grep -q -- "--render-test-wysiwyg" src/Studio500.View/Program.cs && r render-wysiwyg X dotnet $APP --render-test-wysiwyg tests/render-wysiwyg --project projects/Sample-Station
grep -q -- "--render-test-v03128" src/Studio500.View/Program.cs && r render-v03128 X dotnet $APP --render-test-v03128 tests/render-v03128 --project projects/Sample-Station
grep -q -- "--render-test-v040" src/Studio500.View/Program.cs && r render-v040 X dotnet $APP --render-test-v040 tests/render-v040 --project projects/Sample-Station
grep -q -- "--render-test-v050" src/Studio500.View/Program.cs && r render-v050 X dotnet $APP --render-test-v050 tests/render-v050 --project projects/Sample-Station
grep -q -- "--render-test-contrast" src/Studio500.View/Program.cs && r render-contrast X dotnet $APP --render-test-contrast tests/render-contrast --project projects/Sample-Station
grep -q -- "--render-test-jh21" src/Studio500.View/Program.cs && r render-jh21 X dotnet $APP --render-test-jh21 tests/render-jh21 --project projects/Sample-Station
grep -q -- "--render-test-imgscale" src/Studio500.View/Program.cs && r render-imgscale X dotnet $APP --render-test-imgscale tests/render-imgscale --project projects/Sample-Station
grep -q -- "--render-test-anim" src/Studio500.View/Program.cs && r render-anim X dotnet $APP --render-test-anim tests/render-anim --project projects/Sample-Station
grep -q -- "--render-test-animpics" src/Studio500.View/Program.cs && r render-animpics X dotnet $APP --render-test-animpics tests/render-animpics --project projects/Sample-Station
grep -q -- "--render-test-v0415" src/Studio500.View/Program.cs && r render-v0415 X dotnet $APP --render-test-v0415 tests/render-v0415 --project projects/Sample-Station
grep -q -- "--capture-v13" src/Studio500.View/Program.cs && r v13-ui X dotnet $APP --design --capture-v13 /tmp/studio500-view-v13ui
r bindings-ui X dotnet $APP --design --capture-bindings ${TMPDIR:-/tmp}/studio500-view-bindui
grep -q -- "--capture-tagdb" src/Studio500.View/Program.cs && r tagdb-ui X dotnet $APP --design --capture-tagdb ${TMPDIR:-/tmp}/studio500-view-tagdbui
grep -q -- "--capture-systags" src/Studio500.View/Program.cs && r systags-ui X dotnet $APP --design --capture-systags ${TMPDIR:-/tmp}/studio500-view-systagsui
grep -q -- "--capture-statepics" src/Studio500.View/Program.cs && r statepics-ui X dotnet $APP --design --capture-statepics ${TMPDIR:-/tmp}/studio500-view-statepicsui
grep -q -- "--capture-anim" src/Studio500.View/Program.cs && r anim-ui X dotnet $APP --design --capture-anim ${TMPDIR:-/tmp}/studio500-view-animui
grep -q -- "--capture-animpics" src/Studio500.View/Program.cs && r animpics-ui X dotnet $APP --design --capture-animpics ${TMPDIR:-/tmp}/studio500-view-animpicsui
grep -q -- "--capture-v0415" src/Studio500.View/Program.cs && r v0415-ui X dotnet $APP --design --capture-v0415 ${TMPDIR:-/tmp}/studio500-view-v0415ui
grep -q -- "--capture-v0416" src/Studio500.View/Program.cs && r v0416-ui X dotnet $APP --design --capture-v0416 ${TMPDIR:-/tmp}/studio500-view-v0416ui
grep -q -- "--capture-manage" src/Studio500.View/Program.cs && r manage-ui X dotnet $APP --design --capture-manage ${TMPDIR:-/tmp}/studio500-view-manageui
STUDIO500_VIEW_CAPTURE_NO_TESTRUN=1 r editor-ui X dotnet $APP --design --capture-editor ${TMPDIR:-/tmp}/studio500-view-edcap
[ $fail = 0 ] && echo "ALL OFFLINE CHECKS PASS" || echo "SOME CHECKS FAILED"
exit $fail
