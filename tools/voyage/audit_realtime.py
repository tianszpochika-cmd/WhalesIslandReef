"""Validate the raw evidence from run_realtime.py without starting Unity."""
import argparse
from collections import Counter
import csv
from datetime import datetime
import json
from math import hypot, isfinite
from pathlib import Path
from statistics import median
import sqlite3

from book_results import snapshot, validate
from run_realtime import STAGES
from run_islands import LEGACY, WEATHER, read_profile, route_profile

PORTS = ("reef_islet", "cove_village", "santa_margarita", "santa_margarita", None)
# Fixed expectations independent of the balance and of today's default price rules.
CASH = {LEGACY.source: (361, 440, 553, 540, 540), WEATHER.source: (361, 453, 569, 553, 553)}
ORDER_COUNT = (1, 3, 4, 4, 4)
STOCK = ((26, 22, 3, 0, 1), (24, 22, 1, 0, 7), (20, 21, 0, 0, 7))
KEYS = ("water", "food", "fruit", "fish", "wood")


def check(test, detail):
    if not test:
        raise ValueError(detail)


def data(path):
    with path.open(encoding="utf-8-sig", newline="") as f:
        yield from csv.DictReader(f)


def moments(rows, key):
    values = [float(row[key]) for row in rows]
    check(values and all(isfinite(x) for x in values), "Missing or nonfinite sample")
    check(all(b >= a for a, b in zip(values, values[1:])), "Nonmonotone timestamps")
    return values


def memory(rows, field, times):
    # Compare two equal observation windows during normal steady-state play, not startup.
    check(len(rows) == len(times) and times[-1] > 150, "Insufficient time for memory windows")
    values = [int(row[field]) for row in rows]
    def window(a, b):
        part = [n for t, n in zip(times, values) if a <= t < b]
        check(len(part) >= 25, "Sparse memory window")
        return median(part)
    opening = window(30, 90)
    closing = window(times[-1] - 70, times[-1] - 10)
    return {k: round(n / 1048576, 3) for k, n in {
        "earlyMiB": opening, "lateMiB": closing, "deltaMiB": closing - opening,
        "peakMiB": max(values)}.items()}


def state_at(file, index, terms, ocean=False):
    db = sqlite3.connect(file.resolve(strict=True).as_uri() + "?mode=ro&immutable=1", uri=True)
    try:
        check(db.execute("PRAGMA integrity_check").fetchall() == [("ok",)] and
              not db.execute("PRAGMA foreign_key_check").fetchall(), "Invalid SQLite snapshot")
        ((money, location),) = db.execute("SELECT money,location_json FROM players")
        ((serialized, supply, cargo),) = db.execute("SELECT state_json,supplies_json,cargo_json FROM ships")
        ((role, stats, memories),) = db.execute("SELECT role,stats_json,memory_json FROM crew_agents")
        state = json.loads(serialized)
        trip = state["voyage"]
        tick = trip["tick"]
        check(tick == trip["boat"]["lastTick"] == state["watch"]["tick"] == state["survival"]["tick"]
              and state["weather_model"] == 1 and state["survival"]["seed"] == 68, "Inconsistent clocks or seed")
        expect = max(index - int(ocean), 0)
        rates = read_profile(db, orders=ORDER_COUNT[expect], required=terms)
        check(money == CASH[terms][expect], "Unexpected balance")
        if ocean or index == 4:
            check(trip["mode"] == "helm" and not trip["boat"]["anchored"] and
                  json.loads(location)["type"] == "open_sea", "Missing underway save")
        else:
            check(trip["mode"] == "shore" and trip["boat"]["anchored"] and
                  json.loads(location)["portId"] == PORTS[index], "Unexpected destination")
        orders = db.execute("SELECT port_id,item_id,units,tax,delta FROM trade_receipts ORDER BY revision").fetchall()
        planned = [(r[0], r[2], r[3], r[5], r[6]) for r in rates.trades()[:ORDER_COUNT[expect]]]
        check(orders == planned, "Changed order history")
        check(db.execute("SELECT count(*) FROM asset_postings").fetchone()[0] ==
              len(orders) + int(index >= 3), "Incorrect journal count")
        goods = [{"sugar": 10}, {"herbs": 6}, {}, {}, {}][expect]
        check(json.loads(cargo) == goods, "Changed manifest")
        stores = json.loads(supply)
        if not ocean and index < 3:
            check(stores == dict(zip(KEYS, STOCK[index])), "Supply history mismatch")
        payroll = [e for e in json.loads(memories)["events"] if e["kind"].startswith("payroll:")]
        check(len(payroll) == int(index >= 3), "Unexpected payroll history")
        if not ocean and index == 4:
            marks = state["passages"]["marks"]
            check(len(marks) == 4 and marks[-1]["through"] == 4 and "payment" not in marks[-1]
                  and marks[2]["payment"]["tick"] < marks[3]["pose"]["tick"] <= tick, "Missing fresh voyage")
        person = json.loads(stats)
        return dict(tick=tick, money=money, cargo=goods, supplies=stores, orders=len(orders),
                    role=role, morale=person["morale"], loyalty=person["loyalty"], payroll=len(payroll),
                    incidents=len(state["events"]["log"]), bytes=file.stat().st_size)
    finally:
        db.close()


def leg(base, name, index, previous, saved, terms):
    route = list(data(base/(name+"-route.csv")))
    times, first, end = [], None, None
    count = Counter()
    for command in data(base/(name+"-inputs.csv")):
        tick = int(command["tick"])
        if first is None:
            first = tick
        else:
            check(tick == end+1, "Input skipped a physics step")
        end = tick
        t = float(command["wallSeconds"])
        check(not times or t >= times[-1], "Input time moved backwards")
        times.append(t)
        check(0 <= float(command["sail"]) <= 1 and all(abs(float(command[k])) <= 1
              for k in ("rudder", "drive", "turn")), "Out-of-range sailing command")
        for key in ("weigh", "drop", "row"):
            check(command[key] in ("True", "False"), "Invalid boolean command")
            count[key] += int(command[key] == "True")
        count["sail"] += int(float(command["sail"]) > 0)
    check(count["weigh"] == count["drop"] == 7 and count["row"] > 0 and
          int(route[0]["tick"]) == first and int(route[-1]["tick"]) == end+1 and
          int(route[-1]["waypoint"]) == 7, "Missing waypoint or anchor event")
    check(previous <= first and end <= saved, "Input falls outside recorded voyage")
    duration = times[-1] - times[0]
    check(abs(duration - (end-first)/50) <= max(2.0, duration*.05) and
          (end-first)/50 <= duration + .5, "Input clock did not run in real time")
    distance = 0
    for start, finish in zip(route, route[1:]):
        dt = int(finish["tick"]) - int(start["tick"])
        d = hypot(*(float(finish[k]) - float(start[k]) for k in ("x", "z")))
        check(0 < dt <= 50 and d <= dt/50*12 + .001, "Discontinuous movement")
        distance += d
    middle = state_at(base/(name+"-ocean.db"), index, terms, True)
    check(first < middle["tick"] < end, "Mid-leg save at wrong time")
    return dict(metres=round(distance, 3), first=first, last=end, seconds=round(duration, 3),
                controls=len(times), counts=dict(count), weather=dict(Counter(r["weather"] for r in route)),
                ocean=middle)


def analyze(root, expected=None):
    base = root/"TestPlayer/lab"
    check((base/"test.marker").is_file() and (root/".voyage-lab").is_file(), "Missing isolation marker")
    records = json.loads((root/"runtime.json").read_text(encoding="utf-8"))
    check([r["stage"] for r in records] == list(STAGES), "Incomplete real-time run")
    # Legacy runtime.json predates the terms field. Bind the full run to the first actual ledger.
    terms = route_profile(base/"island-out.db", orders=1).source
    check(expected is None or expected == terms, "Wrong requested price rules")
    check(all(r.get("terms", LEGACY.source) == terms for r in records), "Mixed run metadata")
    sampled = []
    if (root/"working-set.csv").is_file():
        sampled = list(data(root/"working-set.csv"))
    stages, previous, end = [], 0, None
    for i, record in enumerate(records):
        name = record["stage"]
        start = datetime.fromisoformat(record["start"])
        check(end is None or end <= start, "Overlapping processes")
        end = datetime.fromisoformat(record["end"])
        seconds = float(record["seconds"])
        check(record["exit"] == 0 and abs((end-start).total_seconds()-seconds) < 1, "Wall clock drift or failed player")
        log = (root/(name+".log")).read_text(encoding="utf-8", errors="replace")
        check("[Voyage] DONE "+name in log and "[Voyage] FAIL" not in log and
              log.count("[Voyage] PASS") == record["checks"], "Unsuccessful scenario")
        sample = list(data(base/(name+"-samples.csv")))
        actual = moments(sample, "wallSeconds")
        check(0 <= actual[0] < 3 and seconds - 15 < actual[-1] <= seconds + .1, "Missing player samples")
        check(all(float(row["scale"]) in (0, 1) and float(row["peakScale"]) <= 1 and
                  abs(float(row["dt"]) - .02) < .000001 for row in sample), "Unexpected time scale")
        check(all(0 <= b-a <= 3 for a, b in zip(actual, actual[1:])), "Sampling gap")
        checkpoint = state_at(base/(name+".db"), i, terms)
        check(checkpoint["tick"] >= previous and (checkpoint["tick"]-previous)/50 <= seconds+1,
              "Simulation ahead of wall clock")
        ui = list(data(base/(name+"-ui.csv")))
        check(moments(ui, "wallSeconds")[-1] <= seconds and
              any(u["button"] == ("BtnNewGame" if i == 0 else "BtnContinue") for u in ui), "Missing UI")
        stage = dict(stage=name, seconds=round(seconds, 3), checks=record["checks"], checkpoint=checkpoint,
                     ui=len(ui), samples=len(sample), maxScale=max(float(x["peakScale"]) for x in sample),
                     maxGap=round(max(b-a for a, b in zip(actual, actual[1:])), 4))
        if i < 3:
            stage["leg"] = leg(base, name, i, previous, checkpoint["tick"], terms)
            check(sum(u["button"] == "F5" for u in ui) >= 2 and
                  any(u["button"] == "M" for u in ui), "Missing map or saves")
            stage["memory"] = {k: memory(sample, k, actual) for k in ("allocated", "reserved", "managed")}
            if sampled:
                proc = [s for s in sampled if start <= datetime.fromisoformat(s["timestamp"][:26]+"+00:00") <= end]
                check(len(set(row["processId"] for row in proc)) == 1, "Missing player memory samples")
                elapsed = [t/1000 for t in moments(proc, "elapsedMs")]
                check(elapsed[0] < 10 and elapsed[-1] > seconds - 10, "Partial working-set capture")
                stage["memory"].update({k: memory(proc, k, elapsed) for k in ("private", "resident")})
        stages.append(stage)
        previous = checkpoint["tick"]
    payment = validate(snapshot(base/"island-return.db"), base/"book-share.db", "book-share")
    paid, sailed = (snapshot(base/(name+".db")) for name in ("book-share", "book-sail"))
    check(paid[2] == sailed[2] and paid[1]["passages"]["marks"][2]["payment"] ==
          sailed[1]["passages"]["marks"][2]["payment"], "Settlement changed after restart")
    duration = sum(s["seconds"] for s in stages)
    helm = sum(s["leg"]["seconds"] for s in stages[:3])
    check(1800 <= helm <= duration <= 3600, "Outside expected 30-60 minute interval")
    weather = sorted({k for s in stages[:3] for k in s["leg"]["weather"]})
    check(len(weather) >= 2, "Weather did not vary")
    return dict(seconds=round(duration, 3), sailingSeconds=round(helm, 3), weather=weather,
                checks=sum(x["checks"] for x in stages), metres=round(sum(s["leg"]["metres"] for s in stages[:3]), 3),
                seed=68, terms=terms, payment=payment, stages=stages)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--output", type=Path, required=True, help="Existing run directory")
    parser.add_argument("--expect", choices=tuple(CASH), help="Require a particular price rule in every checkpoint")
    args = parser.parse_args()
    result = analyze(args.output.resolve(strict=True), args.expect)
    print(json.dumps(result, indent=2, ensure_ascii=False))


if __name__ == "__main__":
    main()
