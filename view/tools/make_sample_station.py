#!/usr/bin/env python3
"""Write the generic Studio 500 View sample project projects/Sample-Station (and its .hmi.json manifest).

The never-write list holds four PLC-set status bits as an example (a new project starts with an empty list).
Everything here is made up for the sample: a one-station pick-and-place cell on a MicroLogix 1400, run against the
Studio 500 emulator on 127.0.0.1:44838. No customer program, panel or address is used. Run from the View folder:
    python3 tools/make_sample_station.py
"""
import hashlib, json, os, shutil, sys

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
NAME = "Sample-Station"
OUT = os.path.join(ROOT, "projects", NAME)

def w(rel, obj):
    p = os.path.join(OUT, rel)
    os.makedirs(os.path.dirname(p), exist_ok=True)
    with open(p, "w", newline="\n") as f:
        json.dump(obj, f, indent=1)
        f.write("\n")

def tag(addr, name, typ="BOOL", writable=False, min_role=0, rungs=None, desc=None):
    return {"address": addr, "name": name, "symbol": None, "description": desc or name, "type": typ,
            "writable": writable, "minRole": min_role, "rungs": rungs or [], "unused": False,
            "source": "Sample-Station example tag (made up for the sample)"}

TAGS = [
    tag("I:0.0/0", "E-STOP OK", rungs=["2:0"]),
    tag("I:0.0/1", "START", rungs=["2:1"]),
    tag("I:0.0/2", "PART PRESENT", rungs=["2:2", "2:5"]),
    tag("I:0.0/3", "CLAMP CLOSED", rungs=["2:3"]),
    tag("I:0.0/4", "CLAMP OPEN", rungs=["2:3"]),
    tag("I:0.0/5", "LIGHT CURTAIN CLEAR", rungs=["2:4"]),
    tag("I:0.0/6", "PICK UP", rungs=["2:6"]),
    tag("I:0.0/7", "PICK DOWN", rungs=["2:6"]),
    tag("I:0.1/0", "PART AT UNLOAD", rungs=["2:9"]),
    tag("I:0.1/1", "KEY RESET", rungs=["2:4"]),
    tag("I:3.0/0", "GUARD DOOR CLOSED", rungs=["2:0"]),
    tag("I:3.0/1", "AIR PRESSURE OK", rungs=["2:0"]),
    tag("O:0.0/0", "CLAMP", rungs=["2:3"]),
    tag("O:0.0/1", "CONVEYOR RUN", rungs=["2:7"]),
    tag("O:0.0/2", "PICK DOWN SOLENOID", rungs=["2:6"]),
    tag("O:0.0/3", "GRIPPER", rungs=["2:6"]),
    tag("O:0.0/4", "STACK LIGHT GREEN", rungs=["2:8"]),
    tag("O:0.0/5", "STACK LIGHT RED", rungs=["2:8"]),
    tag("O:2.0/0", "BUZZER", rungs=["2:8"]),
    tag("B3:0/0", "CYCLE RUNNING", rungs=["2:1"]),
    tag("B3:0/1", "CYCLE COMPLETE", rungs=["2:9"]),
    tag("B3:0/2", "RUN VERIFICATION", writable=True, min_role=1, rungs=["2:5", "4:1"]),
    tag("B3:0/7", "HMI START", writable=True, min_role=1, rungs=["2:1"]),
    tag("B3:0/3", "HMI RESET", writable=True, min_role=1, rungs=["2:10"]),
    tag("B3:0/4", "HMI CONVEYOR JOG", writable=True, min_role=2, rungs=["2:7"]),
    tag("B3:0/5", "VERIFICATION COMPLETE", rungs=["2:11"], desc="VERIFICATION COMPLETE (set by the PLC)"),
    tag("B3:0/6", "HMI SPARE BIT", writable=True, min_role=1),
    tag("B3:0/10", "VERIFY IN PROGRESS", rungs=["4:1"]),
    tag("B3:0/11", "VERIFY PASSED", rungs=["4:4"]),
    tag("B3:0/12", "VERIFY FAILED", rungs=["4:6"]),
    tag("B3:0/15", "JOB SELECT WINDOW OPEN", rungs=["2:4"]),
    tag("B3:69/0", "JOB A SELECTED", rungs=["2:2", "2:5"]),
    tag("B3:69/1", "JOB B SELECTED", rungs=["2:3", "2:5"]),
    tag("B3:70/0", "HMI SELECT JOB A", writable=True, min_role=1, rungs=["2:2"]),
    tag("B3:70/1", "HMI SELECT JOB B", writable=True, min_role=1, rungs=["2:3"]),
    tag("B3:18/0", "VERIFY PROMPT 1: LOAD A GOOD PART", rungs=["4:2", "4:3"]),
    tag("B3:18/1", "VERIFY PROMPT 2: PRESS START", rungs=["4:3", "4:4"]),
    tag("B3:18/2", "VERIFY PROMPT 3: REMOVE THE PART", rungs=["4:4", "4:5"]),
    tag("B3:20/0", "VERIFY FAIL: PART NOT SEEN", rungs=["4:6"]),
    tag("B3:3/0", "CLAMP FAULT", rungs=["2:3"]),
    tag("B3:3/1", "PICK FAULT", rungs=["2:6"]),
    tag("N7:0", "GOOD PARTS", "INT16", rungs=["2:9"]),
    tag("N7:1", "ALARM CODE", "INT16", rungs=["2:3", "2:6"]),
    tag("N7:2", "CYCLE TIME (0.1 s)", "INT16", rungs=["2:9"]),
    tag("N7:10", "SCREEN SELECT", "INT16", rungs=["2:13"]),
    tag("N7:11", "CYCLE STEP", "INT16", rungs=["2:1", "2:3", "2:6", "2:9"]),
    tag("N7:20", "PARTS TARGET", "INT16", writable=True, min_role=2, rungs=["2:9"]),
    tag("N7:21", "HMI SPARE WORD", "INT16", writable=True, min_role=1),
    tag("T4:1.PRE", "CLAMP TIMEOUT PRESET", "INT16", rungs=["2:3"]),
    tag("T4:1.ACC", "CLAMP TIMEOUT ACC", "INT16", rungs=["2:3"]),
    tag("T4:1/DN", "CLAMP TIMEOUT DONE", rungs=["2:3"]),
    tag("T4:3.PRE", "JOB WINDOW PRESET", "INT16", rungs=["2:4"]),
    tag("T4:3.ACC", "JOB WINDOW TIME", "INT16", rungs=["2:4"]),
    tag("C5:3.PRE", "CYCLE COUNT PRESET", "INT16", rungs=["2:9"]),
    tag("C5:3.ACC", "CYCLE COUNT", "INT16", rungs=["2:9"]),
    tag("C5:0.PRE", "BATCH SIZE", "INT16", rungs=["2:9"]),
    tag("C5:0.ACC", "BATCH COUNT", "INT16", rungs=["2:9"]),
    tag("C5:0/DN", "BATCH DONE", rungs=["2:9"]),
    tag("F8:0", "CLAMP PRESSURE (bar)", "FLOAT32", rungs=["2:3"]),
    tag("S:1/5", "FORCES INSTALLED"),
]

def obj(**k): return k

SCREENS = {
    "10-overview.json": {"id": "overview", "title": "OVERVIEW", "minRole": 0, "objects": [
        obj(id="pnlCell", type="panel", x=24, y=16, w=600, h=268, title="CELL"),
        obj(id="jobState", type="multiState", x=40, y=60, w=568, h=72, size="large",
            states=[{"tag": "B3:69/0"}, {"tag": "B3:69/1"}], noneText="NO JOB SELECTED"),
        obj(id="indRunning", type="indicator", x=40, y=148, w=276, h=56, tag="B3:0/0"),
        obj(id="indComplete", type="indicator", x=332, y=148, w=276, h=56, tag="B3:0/1"),
        obj(id="indEstop", type="indicator", x=40, y=212, w=276, h=56, tag="I:0.0/0", abnormal=False, abnormalColor="#c62828"),
        obj(id="indCurtain", type="indicator", x=332, y=212, w=276, h=56, tag="I:0.0/5"),
        obj(id="pnlStep", type="panel", x=640, y=16, w=616, h=268, title="CYCLE"),
        obj(id="stStep", type="state", x=656, y=60, w=584, h=56, tag="N7:11", table="N7:11"),
        obj(id="numGood", type="numeric", x=656, y=132, w=280, h=96, tag="N7:0", size="large"),
        obj(id="numCycle", type="numeric", x=952, y=132, w=288, h=96, tag="N7:2", units="x0.1 s"),
        obj(id="pnlIo", type="panel", x=24, y=300, w=1232, h=200, title="INPUTS"),
        obj(id="indPart", type="indicator", x=40, y=344, w=276, h=56, tag="I:0.0/2"),
        obj(id="indClampC", type="indicator", x=332, y=344, w=276, h=56, tag="I:0.0/3"),
        obj(id="indClampO", type="indicator", x=624, y=344, w=276, h=56, tag="I:0.0/4"),
        obj(id="indPickUp", type="indicator", x=916, y=344, w=276, h=56, tag="I:0.0/6"),
    ]},
    "20-production.json": {"id": "production", "title": "PRODUCTION", "minRole": 0, "objects": [
        obj(id="pnlCounts", type="panel", x=24, y=16, w=600, h=300, title="COUNTS"),
        obj(id="numGood", type="numeric", x=40, y=60, w=276, h=96, tag="N7:0", size="large"),
        obj(id="numTarget", type="numeric", x=332, y=60, w=276, h=96, tag="N7:20"),
        obj(id="numBatch", type="numeric", x=40, y=172, w=276, h=96, tag="C5:0.ACC"),
        obj(id="numPressure", type="numeric", x=332, y=172, w=276, h=96, tag="F8:0", units="bar"),
        obj(id="pnlCmd", type="panel", x=640, y=16, w=616, h=300, title="COMMANDS"),
        obj(id="btnJobA", type="button", x=656, y=60, w=280, h=96, style="command", text="JOB A", indicatorTag="B3:69/0", minRole=1,
            events={"press": [{"action": "set", "tag": "B3:70/0", "value": 1}], "release": [{"action": "set", "tag": "B3:70/0", "value": 0}]}),
        obj(id="btnJobB", type="button", x=952, y=60, w=280, h=96, style="command", text="JOB B", indicatorTag="B3:69/1", minRole=1,
            events={"press": [{"action": "set", "tag": "B3:70/1", "value": 1}], "release": [{"action": "set", "tag": "B3:70/1", "value": 0}]}),
        obj(id="btnStart", type="button", x=656, y=172, w=280, h=96, style="command", text="START", minRole=1,
            events={"press": [{"action": "set", "tag": "B3:0/7", "value": 1}], "release": [{"action": "set", "tag": "B3:0/7", "value": 0}]}),
        obj(id="btnReset", type="button", x=952, y=172, w=280, h=96, style="command", text="RESET COUNT", minRole=1,
            events={"press": [{"action": "openPopup", "popup": "confirm", "confirmText": "Reset the good parts count (B3:0/3)?",
                               "then": [{"action": "pulse", "tag": "B3:0/3", "ms": 500}]}]}),
        obj(id="txtNote", type="text", x=24, y=340, w=1232, h=64, style="note",
            text="Sample-Station is a made-up example cell. Run it against the Studio 500 emulator on 127.0.0.1."),
    ]},
    "15-jobs.json": {"id": "jobs", "title": "JOB SELECT", "minRole": 0, "objects": [
        obj(id="pnlJobs", type="panel", x=24, y=16, w=848, h=584, title="JOB SELECT"),
        obj(id="btnJob0", type="button", x=40, y=64, w=260, h=124, style="command", text="JOB A", subText="B3:70/0", indicatorTag="B3:69/0", enableTag="B3:0/15", minRole=1,
            events={"press": [{"action": "set", "tag": "B3:70/0", "value": 1}], "release": [{"action": "set", "tag": "B3:70/0", "value": 0}]}),
        obj(id="btnJob1", type="button", x=316, y=64, w=260, h=124, style="command", text="JOB B", subText="B3:70/1", indicatorTag="B3:69/1", enableTag="B3:0/15", minRole=1,
            events={"press": [{"action": "set", "tag": "B3:70/1", "value": 1}], "release": [{"action": "set", "tag": "B3:70/1", "value": 0}]}),
        obj(id="pnlWin", type="panel", x=888, y=16, w=368, h=584, title="SELECTION WINDOW"),
        obj(id="indJobWin", type="indicator", x=904, y=64, w=336, h=56, tag="B3:0/15"),
        obj(id="numJobWin", type="numeric", x=904, y=128, w=336, h=64, tag="T4:3.ACC", units="s"),
        obj(id="txtJobHint", type="text", x=904, y=200, w=336, h=64, style="note", text="The window opens on KEY RESET I:0.1/1."),
    ]},
    "35-rr.json": {"id": "rr", "title": "VERIFY (RED RABBIT)", "minRole": 0, "note": "Sample verification sequence: sequences.json redRabbit.", "objects": [
        obj(id="rrPrompt", type="rrPrompt", x=24, y=16, w=820, h=420),
        obj(id="rrSteps", type="rrSteps", x=860, y=16, w=396, h=584),
        obj(id="indRun", type="indicator", x=24, y=448, w=404, h=64, tag="B3:0/2"),
        obj(id="indDone", type="indicator", x=440, y=448, w=404, h=64, tag="B3:0/5"),
        obj(id="btnRun", type="button", x=24, y=524, w=404, h=80, text="RUN VERIFICATION", subText="B3:0/2 toggle", indicatorTag="B3:0/2", minRole=1,
            events={"press": [{"action": "openPopup", "popup": "confirm", "confirmText": "Toggle RUN VERIFICATION (B3:0/2)?", "then": [{"action": "toggle", "tag": "B3:0/2"}]}]}),
        obj(id="btnWhy", type="button", x=440, y=524, w=404, h=80, text="WHY NOT RUNNING?", subText="live from the rungs", minRole=0, events={"press": [{"action": "waitingOn"}]}),
    ]},
    "40-io.json": {"id": "io", "title": "I/O MONITOR", "minRole": 0, "objects": [
        obj(id="io1", type="ioMonitor", x=24, y=16, w=1232, h=584, modules=[
            {"name": "Slot 0 embedded inputs I:0.0", "catalog": "1766 embedded", "word": "I:0.0", "points": 8},
            {"name": "Slot 0 embedded inputs I:0.1", "catalog": "1766 embedded", "word": "I:0.1", "points": 4},
            {"name": "Slot 0 embedded outputs O:0.0", "catalog": "1766 embedded", "word": "O:0.0", "points": 6},
            {"name": "Slot 2 outputs O:2.0", "catalog": "1762-OB8", "word": "O:2.0", "points": 8},
            {"name": "Slot 3 inputs I:3.0", "catalog": "1762-IQ8", "word": "I:3.0", "points": 8}],
            note="Sample I/O, embedded points only."),
    ]},
    "50-alarms.json": {"id": "alarms", "title": "ALARMS", "minRole": 0, "objects": [
        obj(id="sum", type="alarmSummary", x=24, y=16, w=1232, h=504),
    ]},
    "60-diag.json": {"id": "diag", "title": "DIAGNOSTICS", "minRole": 0, "objects": [
        obj(id="comms", type="commsStatus", x=24, y=16, w=600, h=200),
        obj(id="pnlTimers", type="panel", x=640, y=16, w=616, h=200, title="TIMERS"),
        obj(id="numClampPre", type="numeric", x=656, y=60, w=280, h=96, tag="T4:1.PRE"),
        obj(id="numClampAcc", type="numeric", x=952, y=60, w=280, h=96, tag="T4:1.ACC"),
        obj(id="flags", type="issueList", x=24, y=312, w=1232, h=288),
    ]},
    "70-maint.json": {"id": "maint", "title": "MAINTENANCE", "minRole": 2, "objects": [
        obj(id="pnlMaint", type="panel", x=24, y=16, w=1232, h=300, title="MAINTENANCE"),
        obj(id="btnJog", type="button", x=40, y=60, w=280, h=96, style="command", text="JOG CONVEYOR", minRole=2,
            events={"press": [{"action": "set", "tag": "B3:0/4", "value": 1}], "release": [{"action": "set", "tag": "B3:0/4", "value": 0}]}),
        obj(id="indConv", type="indicator", x=336, y=60, w=276, h=56, tag="O:0.0/1"),
        obj(id="indClampF", type="indicator", x=40, y=172, w=276, h=56, tag="B3:3/0", abnormal=True, abnormalColor="#c62828"),
        obj(id="indPickF", type="indicator", x=336, y=172, w=276, h=56, tag="B3:3/1", abnormal=True, abnormalColor="#c62828"),
    ]},
    "80-login.json": {"id": "login", "title": "LOGIN", "minRole": 0, "objects": [
        obj(id="userPanel", type="userPanel", x=24, y=16, w=1232, h=584),
    ]},
}

def main():
    if os.path.isdir(OUT): shutil.rmtree(OUT)
    os.makedirs(OUT)
    manifest = {"format": "jachmi-project/1", "station": NAME, "title": "SAMPLE STATION", "folder": NAME,
                "defaultEndpoint": "127.0.0.1:44838",
                "note": "Generic Studio 500 View sample (made-up pick-and-place cell). Generated by tools/make_sample_station.py."}
    with open(os.path.join(ROOT, "projects", NAME + ".hmi.json"), "w", newline="\n") as f:
        json.dump(manifest, f, indent=1); f.write("\n")
    w("station.json", {
        "station": NAME, "title": "SAMPLE STATION", "programFile": "", "programSha256": "",
        "processorType": "Bul.1766 MicroLogix 1400", "inputWords": [8, 1, 0, 1], "outputWords": [6, 0, 1, 0],
        "endpoints": {
            "emulator": {"name": "Studio 500 emulator (loopback)", "host": "127.0.0.1", "port": 44838, "timeoutMs": 1500, "allowRealPlc": False},
            "sim": {"name": "Studio 500 emulator with Machine Sim loaded (loopback)", "host": "127.0.0.1", "port": 44838, "timeoutMs": 1500, "allowRealPlc": False},
            "plc": {"name": "Real MicroLogix 1400 (example address 192.0.2.10, read only; writes need plc-access.json allowedWriteIps)", "host": "192.0.2.10", "port": 44818, "timeoutMs": 1500, "allowRealPlc": False, "readOnly": True}},
        "activeEndpoint": "emulator", "pollMs": 250, "autoLogoutMinutes": 10, "homeScreen": "overview",
        "plcScreenSelect": {"word": "N7:10", "follow": True,
            "map": {"10": "production", "11": "io", "15": "jobs", "16": "rr", "17": "rr", "30": "rr"},
            "names": {"10": "PRODUCTION", "11": "SENSORS", "15": "JOB SELECT", "16": "JOB A VERIFY", "17": "JOB B VERIFY", "30": "VERIFY 2"},
            "source": "Sample: the PLC moves a screen number into N7:10."},
        "navBar": ["overview", "jobs", "production", "rr", "io", "alarms", "diag", "login"],
        "roles": [{"level": 0, "name": "View"}, {"level": 1, "name": "Operator"}, {"level": 2, "name": "Maintenance"}, {"level": 3, "name": "Engineer"}],
        "neverWrite": ["B3:0/5", "B3:0/11", "B3:0/12", "B3:0/15"], "writableFiles": ["B", "N"],
        "display": {"preset": "10.1-1280x800", "width": 1280, "height": 800, "diagonalIn": 10.1, "navTouch": True}})
    w("tags.json", TAGS)
    w("alarms.json", [
        {"id": "ESTOP", "trigger": "I:0.0/0", "condition": "false", "priority": 1, "message": "E-STOP: emergency stop circuit open (I:0.0/0 OFF)", "exampleText": False, "source": "Sample alarm"},
        {"id": "ALARM_CODE", "trigger": "N7:1", "condition": "nonzero", "priority": 2, "message": "Fault {value}: {text}", "exampleText": True, "source": "Sample alarm code word",
         "valueText": {"1": [{"ladder": 2, "ladderName": "MAIN", "rung": "2:3", "bit": "B3:3/0", "text": "CLAMP DID NOT CLOSE"}],
                       "2": [{"ladder": 2, "ladderName": "MAIN", "rung": "2:6", "bit": "B3:3/1", "text": "PICK DID NOT REACH DOWN"}]}},
        {"id": "CLAMP_FAULT", "trigger": "B3:3/0", "condition": "true", "priority": 2, "message": "Clamp fault", "exampleText": False, "source": "Sample alarm"},
        {"id": "PICK_FAULT", "trigger": "B3:3/1", "condition": "true", "priority": 3, "message": "Pick fault", "exampleText": False, "source": "Sample alarm"},
        {"id": "CURTAIN", "trigger": "I:0.0/5", "condition": "false", "priority": 3, "message": "Light curtain broken", "exampleText": False, "source": "Sample alarm"}])
    w("users.json", [{"name": "admin", "level": 3, "pinSha256": hashlib.sha256(b"0000").hexdigest(), "example": True}])
    w("states.json", {
        "N7:11": {"title": "Cycle step", "source": "Sample", "values": {"0": ["IDLE"], "1": ["WAIT FOR PART"], "2": ["CLAMP"], "3": ["PICK"], "4": ["PLACE"], "5": ["UNCLAMP"], "9": ["CYCLE COMPLETE"]}},
        "N7:1": {"title": "Alarm code", "source": "Sample", "values": {"0": ["NO FAULT"], "1": ["CLAMP DID NOT CLOSE"], "2": ["PICK DID NOT REACH DOWN"]}}})
    w("sequences.json", {
        "about": "Sample sequence data for the WAITING ON and verification help. Rungs are a made-up example program.",
        "program": "", "programSha256": "", "startInput": "I:0.0/1", "estopInput": "I:0.0/0",
        "ladders": {"2": "MAIN", "3": "JOB A", "4": "JOB A VERIFY"},
        "main": ["2:1", "2:5"], "estopRungs": ["3:0"], "stepRungs": ["3:1", "3:2"], "outputRungs": ["3:3"],
        "rungs": {
            "2:1": "SOR XIC I:0.0/0 XIC I:3.0/0 BST XIC B3:0/7 NXB XIC I:0.0/1 BND OTE B3:0/0 EOR",
            "2:2": "SOR XIC B3:0/15 XIC B3:70/0 OTL B3:69/0 OTU B3:69/1 EOR",
            "2:3": "SOR XIC B3:0/15 XIC B3:70/1 OTL B3:69/1 OTU B3:69/0 EOR",
            "2:4": "SOR XIC I:0.1/1 TON T4:3 1.0 30 0 XIO T4:3/DN OTE B3:0/15 EOR",
            "2:5": "SOR XIC B3:69/0 BST XIO B3:0/2 JSR 3 NXB XIC B3:0/2 JSR 4 MOV 16 N7:10 BND EOR",
            "3:0": "SOR XIO I:0.0/0 OTU B3:0/0 EOR",
            "3:1": "SOR XIC B3:0/0 XIC I:0.0/2 MOV 2 N7:11 EOR",
            "3:2": "SOR XIC I:0.0/3 MOV 3 N7:11 EOR",
            "3:3": "SOR EQU N7:11 2 OTE O:0.0/0 EOR",
            "4:1": "SOR XIC B3:0/2 OTL B3:18/0 EOR",
            "4:2": "SOR XIC B3:18/0 XIC I:0.0/2 OTU B3:18/0 OTL B3:18/1 EOR",
            "4:3": "SOR XIC B3:18/1 XIC I:0.0/1 OTU B3:18/1 OTL B3:18/2 EOR",
            "4:4": "SOR XIC B3:18/2 XIO I:0.0/2 OTU B3:18/2 OTL B3:0/5 EOR",
            "4:6": "SOR XIC B3:18/1 XIO I:0.0/2 OTL B3:20/0 EOR"},
        "points": {a: {"desc": n, "symbol": None, "byJob": None, "unclear": None, "image": None, "markerX": None, "markerY": None}
                   for a, n in [("I:0.0/0", "E-STOP OK"), ("I:0.0/1", "START"), ("I:0.0/2", "PART PRESENT"), ("I:0.0/3", "CLAMP CLOSED"),
                                ("I:3.0/0", "GUARD DOOR CLOSED"), ("I:0.1/1", "KEY RESET"), ("B3:0/0", "CYCLE RUNNING"), ("B3:0/2", "RUN VERIFICATION"),
                                ("B3:0/5", "VERIFICATION COMPLETE"), ("B3:0/15", "JOB SELECT WINDOW OPEN"), ("B3:69/0", "JOB A SELECTED"), ("B3:69/1", "JOB B SELECTED")]},
        "faultWord": "N7:1",
        "jobCodes": ["JOB A", "JOB B"], "jobLatches": ["B3:69/0", "B3:69/1"], "jobSelectRungs": "MAIN 2:5",
        "redRabbit": {"ladder": 4, "name": "JOB A VERIFY", "enter": "B3:0/2", "job": "B3:69/0", "complete": "B3:0/5", "promptWord": "N7:11", "dispatch": "2:5",
                      "completeHint": "Run the verification first",
                      "clearSensorFault": {"bit": "B3:20/0", "rung": "4:6", "text": "The part sensor is ON before the verification started. Remove the part.", "plate": "1"},
                      "prompts": [
                          {"bit": "B3:18/0", "n": 1, "rung": "4:1", "advance": ["4:2"], "plate": "1", "text": "Load a known good part.", "rss": "LOAD A GOOD PART"},
                          {"bit": "B3:18/1", "n": 2, "rung": "4:2", "advance": ["4:3"], "plate": "1", "text": "Press START.", "rss": "PRESS START"},
                          {"bit": "B3:18/2", "n": 3, "rung": "4:3", "advance": ["4:4"], "plate": "1", "text": "Remove the part.", "rss": "REMOVE THE PART"}],
                      "failBits": [{"bit": "B3:20/0", "desc": "PART NOT SEEN"}]}})
    w("help.json", {s["id"]: [f"{s['title']} screen of the Sample-Station example."] for s in SCREENS.values()})
    w("flags.json", [{"id": "F1", "title": "Sample project", "text": "This is a made-up example project. Replace the tags with your own PLC program's addresses.", "source": "tools/make_sample_station.py"}])
    for fn, s in SCREENS.items(): w(os.path.join("screens", fn), s)
    # The ENTER PIN and CONFIRM popups: the View standard objects (the same ones the Designer adds to an empty popup).
    pop = os.path.join(ROOT, "tools", "sample-popups")
    os.makedirs(os.path.join(OUT, "popups"), exist_ok=True)
    for fn in ("pin.json", "confirm.json"):
        shutil.copyfile(os.path.join(pop, fn), os.path.join(OUT, "popups", fn))
    print("wrote", OUT)

if __name__ == "__main__":
    main()
