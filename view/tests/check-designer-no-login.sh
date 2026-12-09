#!/usr/bin/env bash
# 0.3.12.2: View Designer never asks for a login (like EBPro). User-level login is only on the
# Runtime panel. Code search of every Designer path (src/Studio500.View/Editor/ and the Comms open / save / validate /
# compile / restore / manage code). The Users page (names, levels, PIN hashes) is project data and is allowed.
# Capture*.cs are test harnesses that log on inside the Test Run window (the Runtime), so they are skipped.
set -uo pipefail
cd "$(dirname "$0")/.."
fail=0
ok() { echo "PASS $1"; }
no() { echo "FAIL $1"; fail=1; }
ED=$(ls src/Studio500.View/Editor/*.cs | grep -v '/Capture')
COMMS="src/Studio500.View.Comms/ProjectIO.cs src/Studio500.View.Comms/ViewFile.cs src/Studio500.View.Comms/ProjectManage.cs src/Studio500.View.Comms/S5Bin.cs src/Studio500.View.Comms/PlcProject.cs src/Studio500.View.Comms/PlcLink.cs src/Studio500.View.Comms/DesignerUx.cs src/Studio500.View/RenderUx.cs"
hits=$(grep -nE '\bPopups\.|ClockKeypad|LoginAs|\.Logout|Runtime\.Role|RoleName|UserName|"LOG ON|Log on|Login required|RequireRole|RequireLogin' $ED $COMMS)
[ -z "$hits" ] && ok "no login prompt or user-level gate in Designer or its open/save/validate/compile/restore/manage code" || no "login reference in Designer code: $hits"
pins=$(grep -lE 'PasswordChar' $ED)
[ "$pins" = "src/Studio500.View/Editor/ListEditors.cs" ] && ok "the only password box in Designer is the Users page New PIN (project configuration)" || no "password boxes in: $pins"
grep -q "public void LoginAs" src/Studio500.View/Runtime.cs && ok "user-level login stays in the Runtime" || no "Runtime login missing"
[ $fail = 0 ] && echo "RESULT: PASS" || echo "RESULT: FAIL"
exit $fail
