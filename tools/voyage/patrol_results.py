"""Five isolated Windows runs: hail, two settlement choices, release and flight from the same anchorage."""
import argparse
from base64 import b64encode
from contextlib import closing
from hashlib import sha256
import json
import math
from pathlib import Path
import sqlite3
from struct import pack, unpack
from types import SimpleNamespace

from customs_results import DUTY, TOWN, inspect as customs
from delivery_results import completed_trace, run
from pennant_results import closed, digest, exclusive_copy, require
from pennant_return import weather
from run_skiff import guarded


HAIL, PAY, HOLD, FREE, FLEE = STAGES = ("patrol-hail", "patrol-pay", "patrol-hold", "patrol-free", "patrol-flee")
MARKERS = {HAIL: ("ready",), PAY: ("settled and free",), HOLD: ("helm locked",),
           FREE: ("still held", "released"), FLEE: ("no transfer",)}
HAILED, PAID, HELD, SERVED, PASSED, RECALLED = 1, 3, 4, 5, 6, 7
BERTH = (0, 3.45)


def source(fixture):
    path = Path(fixture).resolve(strict=True)
    root = guarded(path.parents[2] if path.name == "customs-duty.db" else path)
    lab = root / "TestPlayer/lab"
    src = lab / "customs-duty.db"
    require(path in (root, src) and lab.resolve(strict=True) == lab and
            (root / "game/Assets/CustomsProbe.cs").is_file(), "Expected a marked customs player")
    closed(src)
    return src


def read(path):
    closed(path)
    with closing(sqlite3.connect(path.as_uri()+"?mode=ro&immutable=1", uri=True)) as db:
        require(db.execute("PRAGMA integrity_check").fetchall() == [("ok",)] and
                not db.execute("PRAGMA foreign_key_check").fetchall() and
                db.execute("PRAGMA user_version").fetchone() == (3,), "Unexpected patrol save format")
        ((owner, name, wallet, scores, registry),) = db.execute("SELECT id,name,money,reputation_json,ship_id FROM players")
        ((ship, kind, hp, crew, goods, raw),) = db.execute(
            "SELECT id,ship_type_id,hull,crew_json,cargo_json,state_json FROM ships")
        ((hand,role),) = db.execute("SELECT id,role FROM crew_agents")
        ((account, revision, cursor, count, town, village, rules, opening),) = db.execute(
            "SELECT player_id,revision,market_day,receipt_count,town_json,village_json,rules_version,opening_json FROM market_state")
        ((stamp,),) = db.execute("SELECT revision FROM save_revision")
        orders = db.execute("SELECT * FROM trade_receipts ORDER BY revision").fetchall()
        journal = db.execute("SELECT player_id,sequence,kind,source_id,tick FROM asset_postings ORDER BY sequence").fetchall()
    state = json.loads(raw)
    pose, trail = state["voyage"], state["passages"]
    boat, tick = pose["boat"], pose["tick"]
    require(name == "信旗" and owner == account == trail["owner"] and ship == registry == trail["ship"] and
            kind == "small_fishing" and hp == 60 and json.loads(crew) == [hand] and "_warrant1" in stamp and
            rules == 1 and cursor == 0 and count == len(journal) == len(orders) == revision-1 and
            len({r[1] for r in orders}) == count, "Different crew, hull, market or account")
    require(pose["seed"] == 68 and state["weather_model"] == 1 and "skiff" not in pose and
            tick == boat["lastTick"] == state["survival"]["tick"] == state["watch"]["tick"] and
            not boat["grounded"] and "redPennantV1" not in state, "Unrelated battle, tender or stale ship clock")
    return SimpleNamespace(identity=(owner, ship, hand, opening, village, trail["series"]), tick=tick, stamp=stamp,
                           boat=boat, point=(boat["x"],boat["z"]), mode=pose["mode"], marks=trail["marks"],
                           patrol=state.get("patrolV1"), watch=state["watch"], role=role, cash=wallet, scores=json.loads(scores),
                           goods=json.loads(goods), town=json.loads(town), orders=orders, journal=journal)


def number(bits):
    require(type(bits) is int and -(1 << 63) <= bits < (1 << 63), "Invalid vessel coordinate")
    x, = unpack("<d", pack("<q", bits))
    require(math.isfinite(x) and abs(x) < 1_000_000, "Non-finite vessel coordinate")
    return x


def separate(a, b, own_angle, other_angle):
    """Project the two rotated waterline rectangles onto each of their forward and lateral axes."""
    def axes(degrees):
        angle = math.radians(degrees)
        return ((math.sin(angle), math.cos(angle)), (math.cos(angle), -math.sin(angle)))

    def dot(x, y):
        return x[0]*y[0] + x[1]*y[1]

    own, other = axes(own_angle), axes(other_angle)
    delta = (b[0] - .25*other[0][0] - a[0], b[1] - .25*other[0][1] - a[1])
    for axis in own + other:
        former = 2.34*abs(dot(axis, own[0])) + 1.13*abs(dot(axis, own[1]))
        latter = 7.30*abs(dot(axis, other[0])) + 2.15*abs(dot(axis, other[1]))
        if abs(dot(delta, axis)) > former + latter + .07:
            return True
    return False


def patrol(s, through=3):
    record = s.patrol
    require(record and "_patrol1" in s.stamp and record["version"] == 1 and
            (record["owner"],record["ship"]) == s.identity[:2] and record["seed"] == 68 and
            record["tick"] == s.tick, "Missing or unrelated patrol")
    body = {k:v for k,v in record.items() if k != "check"}
    encoded = json.dumps(body, ensure_ascii=False, separators=(",", ":")).encode()
    require(record["check"] == b64encode(sha256(encoded).digest()).decode(), "Patrol snapshot checksum mismatch")
    case, = record["cases"]
    require(len(case) == 17 and case[:4] == [1, TOWN, 1, "small_fishing"] and
            len(s.marks) == 2 and s.marks[1]["through"] == through and s.marks[1]["crew"] == [s.identity[2]] and
            s.marks[1]["pose"]["tick"] <= case[4] <= s.tick and 20000 <= case[4] < 25000 and
            40 <= math.dist(BERTH, tuple(map(number, case[11:13]))) <= 84,
            "Unregistered leg, wrong authority, patrol window or hail position")
    return case


def cutter(s):
    other = s.patrol["vessel"]
    require(other and other["shipTypeId"] == "sloop" and other["lastTick"] == s.tick and
            number(other["cargo"]) == 72 and other["helm"] == s.boat["helm"] == 1 and
            s.mode == "helm" and s.boat["anchored"] and other["anchored"] and not other["grounded"],
            "Both ships must be stopped, with the player at the helm")
    pos = (number(other["x"]),number(other["z"]))
    require(math.dist(s.point, BERTH) <= 97 and math.dist(s.point, pos) <= 19 and
            separate(s.point,pos,s.boat["heading"],number(other["heading"])),
            "Ships intersect or are not within boarding range")
    return pos


def settlement(stage, s, base, hail, prior, row):
    paid = stage == PAY
    decision, ended, result, order, units, fine = row[5:11]
    require(hail.tick < decision <= s.tick and decision < 25000 and order and
            units == 2 and fine == (12 if paid else 0) and result == {PAY: PAID, HOLD: HELD, FREE: SERVED}[stage],
            "Wrong patrol outcome, elapsed window, fine or amount confiscated")
    own, other = tuple(map(number,row[13:15])), tuple(map(number,row[15:17]))
    distance = math.dist(own, other)
    require(math.dist(own,hail.point) < .001 and math.dist(other,cutter(hail)) < .001 and
            distance <= 19 and math.dist(own, BERTH) <= 97, "Decision did not use the stopped pair")
    if stage == HOLD:
        require(ended == 0 and s.tick < decision+1500 and math.dist(s.point,own) < .001 and
                math.dist(other,cutter(s)) < .001, "Not held in place under a live patrol")
    else:
        require(s.patrol["vessel"] is None, "Cutter remained active after settlement")
        if paid:
            require(ended == decision and math.dist(s.point,own) < .001 and s.boat["anchored"],
                    "Paid order was not immediately final")
        else:
            held = prior.patrol["cases"][0]
            require(held[7] == HELD and prior.tick < ended == decision+1500 <= s.tick and
                    row[:6] == held[:6] and row[8:] == held[8:] and s.journal == prior.journal and
                    s.orders == prior.orders, "Custody did not expire once at the original deadline")
    owner, ship = s.identity[:2]
    source_kind = "trade-patrol-v1" if paid else "trade-custody-v1"
    expected = (owner, order, 4, TOWN, ship, 1, "tobacco", 2, 0, fine, -fine, decision, decision)
    require(s.orders == base.orders+[expected] and s.journal == base.journal+[(owner,4,source_kind,order,decision)],
            "Wrong source, cargo quantity, revision or extra debit")
    # A search keeps the confiscated goods away from shop stock. Only a paid penalty enters the treasury.
    observation = [4,decision,decision,68,1,*weather(decision),1,2,True,True,False,4,True,True,True,100,0,0,
                   1 if paid else 2]
    expected_town = dict(base.town, tax=10+fine, weatherV1=base.town["weatherV1"]+[observation])
    require(s.town == expected_town and s.cash == 415-fine and s.scores == dict(base.scores, ensign_v1_1=-2)
            and not s.goods and s.boat["cargo"] == 0, "Confiscation, shop inventory, standing or treasury mismatch")
    print("Decision", decision, "distance m", round(distance,3), "units", units, "fine", fine,
          "release", decision if paid else decision+1500, "wanted until", decision+18000, flush=True)


def inspect(stage, s, base, hail, prior, log):
    checks = [f"[Voyage] PASS {stage} {event}" for event in MARKERS[stage]] + ["[Voyage] DONE " + stage]
    require(completed_trace(log, stage) and
            [line.strip() for line in log.splitlines() if line.strip() in checks] == checks,
            f"Missing or out-of-order live {stage} checks")
    require(s.identity == base.identity and s.tick > prior.tick and s.stamp != prior.stamp and
            s.marks[:1] == base.marks and "payment" not in s.marks[1], "Wrong branch origin or clock")
    row = patrol(s)
    if hail:
        opening = hail.patrol["cases"][0]
        require(row[:5] == opening[:5] and row[11:13] == opening[11:13] and
                {k:v for k,v in s.marks[1].items() if k != "return"} == hail.marks[1],
                "Patrol, launch coordinates or departure changed")
    if stage in (HAIL,FLEE):
        require(s.orders == base.orders and s.journal == base.journal and s.town == base.town and
                s.cash == base.cash and s.scores == base.scores and s.goods == base.goods and
                s.boat["cargo"] == 18 and row[5] == 0 and row[8:11] == ["",0,0] and row[13:] == [0]*4,
                "Unanswered patrol must not transfer goods, money or standing")
        if stage == HAIL:
            other = cutter(s)
            require(row[6:8] == [0,HAILED] and s.tick < 25000 and "return" not in s.marks[1],
                    "Not an active hail before answering")
            print("Hailed at", row[4], "both anchored", "distance m", round(math.dist(other,s.point),3), flush=True)
        else:
            require(row[7] in (PASSED,RECALLED) and hail.tick < row[6] <= min(25000,s.tick) and
                    s.patrol["vessel"] is None, "Patrol not over or unexpected settlement")
            reason = "passed" if row[7] == PASSED else "shift ended" if row[6] == 25000 else "recalled"
            print(reason, "end", row[6], "moved m", round(math.dist(hail.point,s.point),3), flush=True)
    else:
        settlement(stage,s,base,hail,prior,row)
    print(stage, "tick", s.tick, "wallet", s.cash, "kg", s.boat["cargo"], "treasury", s.town["tax"],
          "anchor standing", s.scores["ensign_v1_1"], "receipts", len(s.orders), flush=True)


def replay(root, fixture, check_only=False):
    root = guarded(root)
    lab = root / "TestPlayer/lab"
    src = source(fixture)
    require(lab.resolve(strict=True) == lab and not src.is_relative_to(root) and not root.is_relative_to(src.parents[2])
            and (root / "game/Assets/PatrolProbe.cs").is_file() and (root / "game/Assets/DeliveryProbe.cs").is_file(),
            "Use separate marked customs and patrol builds")
    if not check_only:
        require((root / "TestPlayer/WhalesIslandReef.exe").is_file() and
                all(f.name == "test.marker" for f in lab.iterdir()) and
                all(not (root/(stage+".log")).exists() for stage in STAGES), "Use an empty patrol player")
    frozen = digest(src)
    customs(src, DUTY)
    base = read(src)
    require(not base.patrol and "_patrol1" not in base.stamp and len(base.marks) == 1 and
            base.cash == 415 and base.goods == {"tobacco": 2} and base.tick < 15000,
            "Expected the original pre-patrol duty checkpoint")
    db = lab / "save.db"
    records, saved = {}, {}
    for stage in STAGES:
        target = lab / (stage+".db")
        previous = base if stage == HAIL else records[HOLD if stage == FREE else HAIL]
        if not check_only:
            if stage == HAIL:
                exclusive_copy(src, db)
            elif stage == FREE:
                require(digest(db) == saved[HOLD], "Release must start at the held checkpoint")
            else:
                exclusive_copy(lab/(HAIL+".db"), db)
            run(root, stage, 1920 if stage in (PAY,FREE) else 1280)
            if stage in (HOLD,FLEE):
                exclusive_copy(db, target)
            else:
                closed(db)
                require(not target.exists() and not target.is_symlink(), "Existing patrol branch")
                db.rename(target)
                backups = lab / "Backups"
                if backups.exists():
                    require(backups.resolve() == backups and backups.is_dir(), "Unexpected backup directory")
                    backups.rename(lab/(stage+"-copies"))
        records[stage] = read(target)
        inspect(stage, records[stage], base, records.get(HAIL) if stage != HAIL else None, previous,
                (root/(stage+".log")).read_text(encoding="utf-8", errors="replace"))
        saved[stage] = digest(target)
        require(digest(src) == frozen and all(digest(lab/(key+".db")) == value for key,value in saved.items()),
                "Source or completed branch changed")
    require(digest(db) == saved[FLEE], "Final flight checkpoint mismatch")
    print("Original duty source unchanged", frozen, flush=True)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("root", type=Path)
    parser.add_argument("--fixtures", type=Path, required=True, help="Marked customs player root or its customs-duty.db")
    parser.add_argument("--check-only", action="store_true", help="Read the five snapshots without launching")
    args = parser.parse_args()
    replay(args.root, args.fixtures, args.check_only)
