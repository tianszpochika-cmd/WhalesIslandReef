"""A07-14.4. Return the captured rum to town, settle wages, resupply and verify two cold saves."""
import argparse
from contextlib import closing
import json
import math
from pathlib import Path
import sqlite3

from delivery_results import run
from pennant_results import check_ledger, closed, digest, exclusive_copy, read_db, require
from run_skiff import guarded


PHASES = ("pennant-home", "pennant-next")
PORT = "santa_margarita"
SUGAR = {"sugar": 10}
TAKE = {"sugar": 10, "rum": 3}
SOURCES = ("trade-v1", "trade-weather-v1", "payroll-v1", "sea-v1")


def origin(fixture):
    path = Path(fixture).resolve(strict=True)
    root = guarded(path.parents[2] if path.name == "pennant-prize.db" else path)
    lab = root / "TestPlayer/lab"
    source = lab / "pennant-prize.db"
    require(path in (root, source) and lab.resolve(strict=True) == lab and
            (root / "game/Assets/PennantProbe.cs").is_file(), "Supply a marked prize test checkpoint")
    identity, funds, hp, guns, cargo, role, records, town, journal, state, stamp = read_db(source)
    _, _, hand, _, _, _, _, passage = identity
    tick = state["voyage"]["tick"]
    sea = state["redPennantV1"]
    hits = check_ledger(town, journal, identity, hp, tick, sea["start"], sea["end"], "pennant-prize")
    marks = state["passages"]["marks"]
    require((funds, hp, guns, cargo, role, hits) == (1966, 114, 2, TAKE, "gunner", (0, 3)) and
            state["voyage"]["boat"]["cargo"] == 252 and state["weather_model"] == 1 and
            len(marks) == 2 and marks[1]["crew"] == [hand] and "return" not in marks[1] and
            marks[1]["pose"]["tick"] <= sea["start"] < sea["end"] <= tick < 40000 and
            sea["key"] == passage + "_sea" and sea["result"] == sea["prize"] == 3 and
            sea["given"] == 0 and sea["battle"] is None and len(records) == 1 and "_pennant1" in stamp and
            (town["cash"], town["tax"], town["stock"]["rum"], town["stock"]["sugar"]) == (6132, 7, 38, 32),
            "Expected a closed first-passage victory with three broadside hits and three captured rum")
    with closing(connect(source)) as db:
        ((village,),) = db.execute("SELECT village_json FROM market_state")
    print("prize", tick, "wallet", funds, "hp", hp, "cargo", cargo, "source", digest(source), flush=True)
    return source, (identity, town, journal, state, records, json.loads(village), stamp)


def connect(path):
    closed(path)
    return sqlite3.connect(path.as_uri() + "?mode=ro&immutable=1", uri=True)


def day(tick):
    return (tick + 20000) // 60000


def weather(tick):
    """Independent Coastal v1 calculation for this fixed seed. Never infer the band from the sale."""
    def target(i):
        n = 68 ^ (i * 2654435769 & 0xffffffff) ^ (i >> 32)
        for shift, factor in ((16, 2246822519), (13, 3266489917), (16, 1)):
            n = (n ^ (n >> shift)) * factor & 0xffffffff
        if n % 3:
            return (8, 1800, 1) if n % 3 == 1 else (14, 4200, .25)
        subtype = n // 3 % 8 if i else 0
        return 4, (135 if subtype == 6 else 7300 if subtype in (2, 3, 7) else 12000), 0

    index, r = divmod(tick, 3000)
    t = max(0, r - 2100) / 900
    w = t * t * (3 - 2 * t)
    a, b = target(index), target(index + 1)
    wind, visibility, rain = (x + w * (y - x) for x, y in zip(a, b))
    if 135 in (a[1], b[1]) and w:
        visibility = math.exp(math.log(a[1]) + w * (math.log(b[1]) - math.log(a[1])))
    band = 3 if wind >= 12 else 2 if visibility <= 500 else 1 if rain >= .65 else 0
    return band, 10000 + band * 400


def order(row, post, ship, terms, start):
    player, seq, _, key, tick = post
    issued = row[-2]
    require(start <= issued <= tick < issued + 750 and day(issued) == day(tick) and
            row == (player, key, seq + day(tick), PORT, ship, *terms, issued, tick),
            f"Stale, unlinked or mispriced receipt {key} at {tick}: expected {terms}, got {row[5:11]}")


def check_market(town, old, cursor, trades, posts, ship, returned):
    repair, sale = trades
    order(repair, posts[0], ship, (2, "hull", 36, 108, 6, -114), returned)
    issued, tick = sale[-2:]
    band, bps = weather(issued)
    gross = sum(32 * (10000 + (24 - stock) * 180) * bps * 9500 // 10**12 for stock in (39, 40, 41))
    tax = (gross * 500 + 9999) // 10000
    order(sale, posts[1], ship, (1, "rum", 3, gross, tax, gross - tax), repair[-1])
    require(weather(tick) == (band, bps) and
            town["weatherV1"] == old["weatherV1"] + [[sale[2], issued, tick, 68, 1, band, bps]],
            "Weather changed before confirmation or was not recorded")
    # Each new market day restores up to two units of a depleted or overstocked item.
    stock = dict(old["stock"], sugar=min(42, 32 + 2 * cursor), rum=max(38, 41 - 2 * (cursor - day(tick))))
    require(town["stock"] == stock and (town["cash"], town["tax"]) == (6132 + 108 - gross, 7 + 6 + tax) and
            (town["tariffBps"], town["eventBps"]) == (500, 10000), "Port inventory, cash or treasury mismatch")
    return 1966 - 114 + gross - tax, bps


def at_home(pose, kg):
    boat = pose["boat"]
    return (pose["seed"] == 68 and pose["tick"] == boat["lastTick"] and boat["shipTypeId"] == "sloop" and
            boat["anchored"] and not boat["grounded"] and boat["cargo"] == kg and
            math.hypot(boat["x"] - .29, boat["z"] - 5.52) < .65 - 1e-9 and abs(boat["heading"] - 90) < 12)


def wages(mark, post, hand, passage, start, end, cash, events):
    pay = mark["payment"]
    days = (end - start + 59999) // 60000
    expected = {"version": 1, "id": post[3], "passage": passage, "through": 3, "tick": post[4], "choice": 0,
                "from": start, "to": end, "days": days, "due": days, "paid": days, "bonus": 0,
                "before": cash, "after": cash - days, "profit": None}
    member, = pay["members"]
    require(mark["id"] == post[3] == pay["id"] and mark["pose"]["tick"] == post[4] and
            mark["pose"]["mode"] == "shore" and at_home(mark["pose"], 180) and
            pay == dict(expected, members=[member]), "First voyage must settle wages with prize cost unknown")
    require((member["id"], member["due"], member["paid"], member["bonus"]) == (hand, days, days, 0) and
            member["event"] and [(e["kind"], e["text"]) for e in events if e["kind"].startswith("payroll:")]
            == [("payroll:" + post[3], member["event"])], "Missing, duplicate or mismatched crew payment")
    return cash - days


def restock(order, post, ship, passage, cash):
    player, seq, _, key, tick = post
    require(order == dict(id=key, kind=1, owner=player, ship=ship, type="sloop", battle=None,
                          passage=passage, number=2, sequence=seq, through=3, tick=tick, revision=seq + day(tick),
                          before=cash, after=cash - 8, fee=8, installed=2, spentSolid=0, spentChain=0, spentGrape=0,
                          solid=4, chain=2, grape=2, cargoBefore=SUGAR, cargoAfter=SUGAR, seal=order["seal"])
            and order["seal"], "Expected one four-round restock for passage two")
    return cash - 8


def audit(db, base, phase, previous=None):
    identity, old, journal, state0, records, village, stamp0 = base
    player, ship, hand, opening, trades, _, _, passage = identity
    require(db.execute("PRAGMA integrity_check").fetchall() == [("ok",)] and
            not db.execute("PRAGMA foreign_key_check").fetchall() and
            db.execute("PRAGMA user_version").fetchone() == (3,), "Invalid save structure")
    ((wallet, account, name, current),) = db.execute("SELECT money,id,name,ship_id FROM players")
    ((key, kind, hp, guns, loaded, cargo, crew, fittings, raw),) = db.execute(
        "SELECT id,ship_type_id,hull,cannons,loaded_count,cargo_json,crew_json,upgrades_json,state_json FROM ships")
    ((who, role, memory),) = db.execute("SELECT id,role,memory_json FROM crew_agents")
    ((owner, rev, cursor, count, market, other, rules, seed),) = db.execute(
        "SELECT player_id,revision,market_day,receipt_count,town_json,village_json,rules_version,opening_json FROM market_state")
    ((stamp,),) = db.execute("SELECT revision FROM save_revision")
    orders = db.execute("SELECT * FROM trade_receipts ORDER BY revision").fetchall()
    ledger = db.execute("SELECT player_id,sequence,kind,source_id,tick FROM asset_postings ORDER BY sequence").fetchall()
    state, town, events = json.loads(raw), json.loads(market), json.loads(memory)["events"]
    pose, encounter, hull = state["voyage"], state["redPennantV1"], state["hullConditionV1"]
    boat, tick = pose["boat"], pose["tick"]
    require(account == owner == player and key == current == ship and name == "蓝湾" and
            (who, role, json.loads(crew)) == (hand, "gunner", [hand]) and seed == opening and
            (kind, hp, guns, loaded, json.loads(cargo)) == ("sloop", 150, 2, 0, SUGAR) and
            not any(json.loads(fittings).values()), "Unexpected captain, hull, roster, load or cargo")
    require(pose["seed"] == 68 and pose["mode"] == "helm" and state["weather_model"] == 1 and
            boat["shipTypeId"] == kind and boat["x"] > 34 and not boat["anchored"] and not boat["grounded"] and
            boat["cargo"] == hull["cargo"] == 180 and hull["hull"] == hp and not hull["sunk"] and
            tick == boat["lastTick"] == state["watch"]["tick"] == state["survival"]["tick"] ==
            encounter["tick"] == hull["tick"] and "_pennant1" in stamp and stamp != stamp0,
            "Unchanged save, mismatched clocks, invalid helm position or stale cargo mass")
    require(encounter == dict(state0["redPennantV1"], tick=tick, check=encounter["check"]) and
            [e for e in events if e["kind"] == "sea_encounter"] == records and
            town["hullV1"] == old["hullV1"] and town["shipyardV1"] == old["shipyardV1"] and
            town["seaV1"][:-1] == old["seaV1"], "Original fight, crew account, exchange or battle orders changed")
    require(rules == 1 and count == len(orders) == 3 and orders[:1] == trades and
            rev == len(ledger) + 1 + cursor and day(ledger[-1][4]) <= cursor <= day(tick) and
            json.loads(other) == village and ledger[:-4] == journal, "Wrong opening or market revision")
    posts = ledger[-4:]
    last = state0["voyage"]["tick"]
    require(len({row[3] for row in ledger}) == len(ledger), "Reused posting ID")
    for i, (who, seq, source, _, at) in enumerate(posts):
        require((who, source, seq) == (player, SOURCES[i], len(journal) + i + 1)
                and last <= at <= tick, "Incorrect posting order, account or timestamp")
        last = at
    trail, prior = state["passages"], state0["passages"]
    birth, first, paid, second = trail["marks"]
    arrived, sailed = first["return"], second["pose"]
    require(trail["series"] == prior["series"] and trail["owner"] == player and trail["ship"] == ship and
            birth == prior["marks"][0] and first == (prior["marks"][1] | {"return": arrived}) and
            paid["crew"] == second["crew"] == [hand] and paid["through"] == second["through"] == 3 and
            "payment" not in second and "return" not in second and second["id"] == "" and at_home(arrived, 252)
            and state0["voyage"]["tick"] < arrived["tick"] <= posts[0][4] and
            posts[-1][4] < sailed["tick"] <= tick and sailed["mode"] == "helm" and
            not sailed["boat"]["anchored"] and sailed["boat"]["x"] > 22 and sailed["boat"]["cargo"] == 180,
            "Invalid town arrival, settlement, frozen roster or second departure")
    cash, bps = check_market(town, old, cursor, orders[1:], posts, ship, arrived["tick"])
    paid_cash = wages(paid, posts[2], hand, passage, first["pose"]["tick"], arrived["tick"], cash, events)
    require(wallet == restock(town["seaV1"][-1], posts[-1], ship, trail["series"] + "_2", paid_cash),
            "Wallet does not reconcile")
    fixed = (ledger, orders, trail, town["seaV1"], wallet)
    if previous:
        require(previous[0] < tick and stamp != previous[1] and previous[2] == fixed,
                "Cold save failed to advance time or changed a prior transaction")
    print(phase, "tick", tick, "return", arrived["tick"], "next", sailed["tick"], "x", round(boat["x"], 3),
          "repair -114, sale", orders[-1][8:11], "bps", bps, "wages", paid_cash - cash, "restock -8, wallet", wallet,
          "hp", hp, "kg", boat["cargo"], "ammo 4/2/2", flush=True)
    return tick, stamp, fixed


def replay(root, fixture, check_only=False):
    root = guarded(root)
    lab = root / "TestPlayer/lab"
    source, base = origin(fixture)
    original = digest(source)
    require(not source.is_relative_to(root) and lab.resolve(strict=True) == lab and
            all((root / "game/Assets" / name).is_file() for name in
                ("PennantProbe.cs", "PennantAfterProbe.cs", "DeliveryProbe.cs")), "Use a separate post-battle lab")
    db = lab / "save.db"
    if not check_only:
        require((root / "TestPlayer/WhalesIslandReef.exe").is_file() and
                all(f.name == "test.marker" for f in lab.iterdir()) and
                all(not (root / (s + ".log")).exists() for s in PHASES), "Use a fresh marked player")
        exclusive_copy(source, db)
    previous = None
    for phase, width in zip(PHASES, (1280, 1920)):
        checkpoint = lab / (phase + ".db")
        if not check_only:
            run(root, phase, width)
            exclusive_copy(db, checkpoint)
        with closing(connect(checkpoint)) as con:
            previous = audit(con, base, phase, previous)
        require(digest(source) == original, "Prize source changed")
    require(digest(checkpoint) == digest(db), "Live save differs from last checkpoint")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("root", type=Path)
    parser.add_argument("--fixtures", type=Path, required=True, help="Marked prize lab root or its pennant-prize.db")
    parser.add_argument("--check-only", action="store_true", help="Read already completed checkpoints without launching")
    args = parser.parse_args()
    replay(args.root, args.fixtures, args.check_only)
