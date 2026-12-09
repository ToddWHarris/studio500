#!/usr/bin/env bash
# 0.4.5 live check of the View automation port. Designer with --automation-port on a scratch copy of Sample-Station:
# help, state, screen, place, bind, validate, undo, save, an unanswered prompt stays open until window/press, 127.0.0.1
# only, testrun returns at once, testrun/stop, and no listener without the flag. Run from the View folder after a Release build. Needs Xvfb (xvfb-run).
set -uo pipefail
export PATH=$HOME/.dotnet:$PATH
APP=src/Studio500.View/bin/Release/net10.0/Studio500.View.dll
T=$(mktemp -d /tmp/view-auto-XXXXXX); PORT=${PORT:-17795}
fail=0; ok() { if [ "$1" = 0 ]; then echo "PASS $2"; else echo "FAIL $2${3:+ ($3)}"; fail=1; fi; }
dotnet $APP --migrate projects/Sample-Station --out $T/auto.s5v >/dev/null 2>&1; ok $? "scratch .s5v made"
H=$T/home; mkdir -p $H
( HOME=$H XDG_CONFIG_HOME=$H/.config timeout 120 xvfb-run -a -s "-screen 0 1600x1000x24" dotnet $APP --design --project $T/auto.s5v --automation-port $PORT > $T/designer.log 2>&1 ) &
for i in $(seq 1 40); do curl -s -m 2 http://127.0.0.1:$PORT/help >/dev/null 2>&1 && break; sleep 0.5; done
P=http://127.0.0.1:$PORT
J() { curl -s -m 20 -X POST $P/$1 -d "$2"; }
Q() { python3 -c "import json,sys;d=json.load(sys.stdin);print(eval(sys.argv[1]))" "$1"; }
[ "$(curl -s $P/help | Q 'd["app"]')" = "Studio 500 View" ]; ok $? "help answers as Studio 500 View"
[ "$(J state '{}' | Q 'd["screen"]')" != "" ]; ok $? "state shows the open screen"
[ "$(J screen '{"id":"overview"}' | Q 'd["ok"]')" = True ]; ok $? "screen overview"
[ "$(J place '{"type":"numeric","x":40,"y":40}' | Q 'd["selected"]["type"]+str(d["dirty"])')" = "numericTrue" ]; ok $? "place a Numeric (real Toolbox path, project dirty)"
[ "$(J bind '{"property":"Value","binding":"N7:99"}' | Q 'd["selected"].get("tag")')" = "N7:99" ]; ok $? "bind Value to N7:99"
[ "$(J validate '{}' | Q 'len(d["errors"])>0')" = True ]; ok $? "validate reports the unlisted tag as an error"
[ "$(J open "{\"path\":\"$T/auto.s5v\"}" | Q 'd["ok"]')" = False ]; ok $? "open is refused with unsaved edits"
J compile '{}' >/dev/null; sleep 1
[ "$(curl -s $P/windows | Q '"Compile stopped" in [w["title"] for w in d["windows"]]')" = True ]; ok $? "compile prompt stays open (the port does not answer it)"
[ "$(J window/press '{"window":"Compile stopped","button":"OK"}' | Q 'd["ok"]')" = True ]; ok $? "window/press OK answers it"
J undo '{}' >/dev/null; J undo '{}' >/dev/null
[ "$(J save '{}' | Q 'str(d["ok"])+str(d["dirty"])')" = TrueFalse ]; ok $? "undo, then save to the .s5v"
TR=$(J testrun '{}')
echo "$TR" | Q 'd.get("ok") and d.get("started")' | grep -q True; ok $? "testrun returns at once (does not wait on a prompt)"
if echo "$TR" | Q 'len(d.get("prompts") or [])>0' | grep -q True; then
  [ "$(J window/press '{"window":"Test Run","button":"OK"}' | Q 'd["ok"]')" = True ]; ok $? "testrun prompt stays open until window/press OK"
  sleep 1
fi
[ "$(J 'testrun/stop' '{}' | Q 'd.get("testRun")==False')" = True ]; ok $? "testrun/stop closes Test Run"
[ "$(curl -s -o /dev/null -w '%{http_code}' $P/nosuch)" = 400 ]; ok $? "unknown command is refused"
ss -ltn | grep -q "127.0.0.1:$PORT " && ! ss -ltn | grep -q "0.0.0.0:$PORT \|\*:$PORT "; ok $? "listens on 127.0.0.1 only"
pkill -f "automation-port $PORT" ; sleep 1
( HOME=$H XDG_CONFIG_HOME=$H/.config timeout 12 xvfb-run -a -s "-screen 0 1600x1000x24" dotnet $APP --design --project $T/auto.s5v > $T/nopport.log 2>&1 ) &
sleep 9; ! ss -ltn | grep -q ":$PORT "; ok $? "no listener without --automation-port"
wait
[ $fail = 0 ] && echo "RESULT: PASS" || echo "RESULT: FAIL"
exit $fail
