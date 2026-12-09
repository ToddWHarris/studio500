#!/usr/bin/env bash
# 0.4.6 live check of the View Designer style objects in the Designer, through the automation port on a scratch copy
# of Sample-Station: the CommonControls Toolbox places each of the seven, with View Designer names and defaults; the pane tabs;
# a property edit is one Undo step; save keeps the objects. Screenshots of each Properties pane go to $OUT (default /tmp).
# Run from the View folder after a Release build. Needs Xvfb (xvfb-run).
set -uo pipefail
export PATH=$HOME/.dotnet:$PATH
APP=src/Studio500.View/bin/Release/net10.0/Studio500.View.dll
T=$(mktemp -d /tmp/view-vd-XXXXXX); PORT=${PORT:-17796}; OUT=${OUT:-$T}
fail=0; ok() { if [ "$1" = 0 ]; then echo "PASS $2"; else echo "FAIL $2${3:+ ($3)}"; fail=1; fi; }
# Scratch source: Sample-Station plus two HMI tags (a STRING for Text Input, an INT for the inputs).
cp -r projects/Sample-Station $T/src
printf '{"version":1,"folders":[],"tags":[{"name":"OPER_NAME","dataType":"STRING","access":"ReadWrite","minRole":0,"initialValue":""},{"name":"SPEED","dataType":"INT","access":"ReadWrite","minRole":0,"initialValue":0}]}\n' > $T/src/tagdb.json
dotnet $APP --migrate $T/src --out $T/vd.s5v >/dev/null 2>&1; ok $? "scratch .s5v made"
H=$T/home; mkdir -p $H
( HOME=$H XDG_CONFIG_HOME=$H/.config timeout 180 xvfb-run -a -s "-screen 0 1600x1000x24" dotnet $APP --design --project $T/vd.s5v --automation-port $PORT > $T/designer.log 2>&1 ) &
for i in $(seq 1 60); do curl -s -m 2 http://127.0.0.1:$PORT/help >/dev/null 2>&1 && break; sleep 0.5; done
P=http://127.0.0.1:$PORT
J() { curl -s -m 20 -X POST $P/$1 -d "$2"; }
Q() { python3 -c "import json,sys;d=json.load(sys.stdin);print(eval(sys.argv[1]))" "$1"; }
J screen '{"id":"login"}' >/dev/null
TB=$(J state '{}' | Q '",".join(t.split(" = ")[0] for t in d["toolbox"] if t.startswith("vd:"))')
[ "$TB" = "vd:Button,vd:NumericDisplay,vd:NumericInput,vd:SliderHorizontal,vd:SliderVertical,vd:TextDisplay,vd:TextInput" ]; ok $? "Toolbox CommonControls has the seven View Designer objects" "$TB"
y=40
for t in Button:100x30 NumericDisplay:58x29 NumericInput:58x29 SliderHorizontal:192x29 SliderVertical:29x192 TextDisplay:121x29 TextInput:98x29; do
  n=${t%%:*}; sz=${t#*:}
  R=$(J place "{\"type\":\"vd:$n\",\"x\":40,\"y\":$y}" | Q 'd["selected"]["id"]+" "+d["selected"]["vd"]+" "+str(d["selected"]["w"])+"x"+str(d["selected"]["h"])')
  [ "$R" = "${n}_001 $n $sz" ]; ok $? "place $n: ${n}_001, $sz" "$R"
  J screenshot "{\"path\":\"$OUT/pane-$n.png\"}" >/dev/null
  y=$((y+20))
done
J select '{"id":"NumericInput_001"}' >/dev/null
[ "$(J state '{}' | Q 'd["selected"]["fillColor"]+d["selected"]["fontColor"]+str(d["selected"]["max"])')" = "#1e2e3e#ffffff10000" ]; ok $? "Numeric Input defaults: fill #1e2e3e, font #ffffff, KeypadMaxValue 10000"
[ "$(J set '{"key":"fontSize","value":20}' | Q 'd["selected"]["fontSize"]')" = 20 ]; ok $? "set FontSize 20"
[ "$(J undo '{}' | Q 'd["selected"]["fontSize"]' 2>/dev/null || J state '{}' | Q 'd["selected"]["fontSize"]')" = 15 ]; ok $? "undo: FontSize back to 15"
[ "$(J window/press '{"button":"Animations"}' | Q 'd["ok"]')" = True ]; ok $? "Animations tab"
J screenshot "{\"path\":\"$OUT/pane-animations.png\"}" >/dev/null
[ "$(J window/press '{"button":"Events"}' | Q 'd["ok"]')" = False ]; ok $? "Numeric Input has no Events tab"
J select '{"id":"Button_001"}' >/dev/null
[ "$(J window/press '{"button":"Events"}' | Q 'd["ok"]')" = True ]; ok $? "Button has an Events tab"
J screenshot "{\"path\":\"$OUT/pane-events.png\"}" >/dev/null
J window/press '{"button":"Properties"}' >/dev/null
J select '{"id":"NumericDisplay_001"}' >/dev/null
[ "$(J bind '{"property":"Value","binding":"N7:11"}' | Q 'd["selected"].get("tag")')" = "N7:11" ]; ok $? "Numeric Display Value bound to N7:11 (Enter binding)"
for id in NumericInput_001:::Tags.SPEED SliderHorizontal_001:::Tags.SPEED SliderVertical_001:::Tags.SPEED; do J select "{\"id\":\"${id%%:*}\"}" >/dev/null; J bind "{\"property\":\"Value\",\"binding\":\"${id#*:}\"}" >/dev/null; done
J select '{"id":"TextInput_001"}' >/dev/null; [ "$(J bind '{"property":"Text","binding":"::Tags.OPER_NAME"}' | Q 'd["selected"].get("tag")')" = "::Tags.OPER_NAME" ]; ok $? "Text Input Text bound to the STRING tag ::Tags.OPER_NAME"
VE=$(J validate '{}'); [ "$(echo "$VE" | Q 'len(d["errors"])')" = 0 ]; ok $? "validate: no errors once the inputs have a tag" "$VE"
SV=$(J save '{}'); [ "$(echo "$SV" | Q 'str(d["ok"])+str(d.get("dirty"))')" = TrueFalse ]; ok $? "save" "$SV"
pkill -f "automation-port $PORT"; sleep 1
dotnet $APP --validate --project $T/vd.s5v > $T/validate.log 2>&1
dotnet $APP --compile $T/vd.s5v --out $T/vd.s5r > $T/compile.log 2>&1; ok $? "the project with the seven objects compiles" "$(tail -2 $T/compile.log | tr '\n' ' ')"
wait
[ $fail = 0 ] && echo "RESULT: PASS" || echo "RESULT: FAIL"
exit $fail
