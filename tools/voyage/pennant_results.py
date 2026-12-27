"""A07-14.3. Replay one isolated encounter from an existing synthetic delivery checkpoint."""
import argparse
from contextlib import closing
from hashlib import sha256
import json
from pathlib import Path
import shutil
import sqlite3

from delivery_results import run
from run_islands import GAME
from run_skiff import guarded


PHASES = ("pennant-ready", "pennant-prize", "pennant-give")
# Stable values of the v1 local ledgers. Reported stocks include all reserved rounds.
OUTFIT, FIRE, GIVE, PRIZE = 0, 2, 3, 4
SURRENDERED, WON = 1, 3
GOODS = {"sugar": 10}
STOCK = (4, 2, 2)


def require(value, message):
    if not value:
        raise ValueError(message)


def closed(path):
    require(path.is_file() and not path.is_symlink() and path.resolve().parent == path.parent and
            not any(Path(str(path) + ext).exists() for ext in ("-wal", "-shm", "-journal")),
            "Use a closed, regular test checkpoint")


def digest(path):
    closed(path)
    return sha256(path.read_bytes()).hexdigest()


def exclusive_copy(source, target):
    closed(source)
    require(not target.is_symlink() and target.resolve().parent == target.parent,
            "Unexpected checkpoint destination")
    with source.open("rb") as src, target.open("xb") as dst:
        shutil.copyfileobj(src, dst)
    require(digest(source) == digest(target), "Checkpoint changed during copy")


def source_file(fixture):
    fixture = Path(fixture).resolve(strict=True)
    if fixture.name == "delivery-pay.db":
        fixture = fixture.parents[2]
    lab = fixture / "TestPlayer/lab"
    require(not fixture.is_relative_to(GAME.parent) and
            not fixture.is_relative_to(Path.home() / "AppData/LocalLow") and
            lab.resolve(strict=True) == lab and (fixture / ".voyage-lab").is_file() and
            (lab / "test.marker").is_file(), "Supply a closed, marked --delivery lab")
    path = lab / "delivery-pay.db"
    closed(path)
    return path


def read_db(path):
    closed(path)
    with closing(sqlite3.connect(path.as_uri() + "?mode=ro&immutable=1", uri=True)) as db:
        require(db.execute("PRAGMA integrity_check").fetchall() == [("ok",)] and
                not db.execute("PRAGMA foreign_key_check").fetchall() and
                db.execute("PRAGMA user_version").fetchone() == (3,), "Unexpected SQLite structure")
        ((player, name, money, registry),) = db.execute("SELECT id,name,money,ship_id FROM players")
        ((ship, kind, hull, guns, loaded, goods, crew, upgrades, raw),) = db.execute(
            "SELECT id,ship_type_id,hull,cannons,loaded_count,cargo_json,crew_json,upgrades_json,state_json FROM ships")
        ((hand, role, memory),) = db.execute("SELECT id,role,memory_json FROM crew_agents")
        ((owner, day, revision, receipts, market, opening),) = db.execute(
            "SELECT player_id,market_day,revision,receipt_count,town_json,opening_json FROM market_state")
        ((stamp,),) = db.execute("SELECT revision FROM save_revision")
        transactions = db.execute("SELECT * FROM trade_receipts ORDER BY revision").fetchall()
        journal = db.execute("SELECT player_id,sequence,kind,source_id,tick FROM asset_postings ORDER BY sequence").fetchall()
        require(db.execute("SELECT ship_id,side,item_id,units,delta FROM trade_receipts").fetchall() ==
                [(ship, 0, "sugar", 10, -139)], "Changed purchase terms")
    require(name == "蓝湾" and kind == "sloop" and registry == ship and owner == player and
            json.loads(crew) == [hand] and not any(json.loads(upgrades).values()) and loaded == 0,
            "Unexpected captain, ship, crew, refit or fully loaded gun count")
    require(receipts == 1 and revision == 1 + day + len(journal) and
            [row[2] for row in journal[:2]] == ["trade-weather-v1", "shipyard-v1"],
            "Unexpected market or shipyard history")
    state = json.loads(raw)
    voyage = state["voyage"]
    boat = voyage["boat"]
    tick = voyage["tick"]
    require(voyage["seed"] == 68 and voyage["mode"] == "helm" and boat["shipTypeId"] == kind and
            tick == boat["lastTick"] == state["watch"]["tick"] == state["survival"]["tick"] and
            state["passages"]["owner"] == player and state["passages"]["ship"] == ship,
            "Different voyage, ship, duties or supplies clock")
    previous = -1
    for index, (account, order, _, _, at) in enumerate(journal, 1):
        require(owner == account and order == index and previous <= at <= tick,
                "Posting clock or ordinal mismatch")
        previous = at
    town = json.loads(market)
    passage = state["passages"]["series"] + "_1"
    yard = town["shipyardV1"]
    require(yard["id"] == journal[1][3] and yard["tick"] == journal[1][4] and yard["ship"] == ship and
            yard["passage"] == passage and yard["due"] == 2775 and yard["after"] == 2086 and
            json.loads(opening)["money"] == 5000, "Wrong original exchange")
    records = [event for event in json.loads(memory)["events"] if event["kind"] == "sea_encounter"]
    immutable = (player, ship, hand, opening, transactions, journal[:2], yard, passage)
    return (immutable, money, hull, guns, json.loads(goods), role, records, town, journal, state, stamp)


def check_ledger(town, journal, identity, live_hp, tick, started, end, phase):
    owner, ship, _, _, _, _, _, passage = identity
    book = town.get("seaV1", [])
    damage = town.get("hullV1", [])
    require(isinstance(book, list) and isinstance(damage, list) and len(book) + len(damage) == len(journal) - 2,
            "Missing or extra shipboard receipts")
    won = phase == "pennant-prize"
    kinds = [OUTFIT] + ([FIRE] * 4 + [PRIZE] if won else [GIVE] if phase == "pennant-give" else [])
    require([row["kind"] for row in book] == kinds, "Duplicate or missing order, shot or settlement")
    balance, hp, remaining = 2086, 150, 4
    sea_index = damage_index = 0
    seen = set()
    last_shot = -1
    current = GOODS
    for _, sequence, source, order_id, at in journal[2:]:
        require(source in ("sea-v1", "hull-v1") and order_id not in seen, "Unexpected posting source or duplicate")
        seen.add(order_id)
        if source == "sea-v1":
            entry = book[sea_index]
            sea_index += 1
        else:
            entry = damage[damage_index]
            damage_index += 1
        require((entry["id"], entry["owner"], entry["ship"], entry["type"], entry["tick"], entry["sequence"],
                 entry["number"], entry["passage"], entry["through"]) ==
                (order_id, owner, ship, "sloop", at, sequence, 1, passage, 1), "Receipt identity mismatch")
        require(entry["cargoBefore"] == current, "Cargo changed outside a verified action")
        if source == "hull-v1":
            require(entry["kind"] == "broadside" and entry["hullBefore"] == hp and
                    started <= at <= (end or tick), "Unexpected damage source")
            hp = max(0, hp - 12)
            require(entry["hullAfter"] == hp, "Unexpected combat damage")
        else:
            action = entry["kind"]
            charge = 120 if action == OUTFIT else 0
            require(entry["fee"] == charge and entry["before"] == balance and entry["installed"] == 2,
                    "Equipment debit or gun count mismatch")
            balance -= charge
            require(entry["after"] == balance, "Inconsistent closing balance")
            if action == OUTFIT:
                require(sequence == 3 and entry["battle"] is None and at < started, "Equipment purchased after contact")
            else:
                require(entry["battle"] == passage + "_sea" and started <= at <= end,
                        "Action belongs to a different encounter")
            if action == FIRE:
                require(at > last_shot, "A second shot in one tick")
                remaining -= 1
                last_shot = at
            elif action in (GIVE, PRIZE):
                require(at == end and sequence == len(journal), "Terminal order not last or timestamp mismatch")
                current = {"sugar": 10, "rum": 3} if action == PRIZE else {"sugar": 7}
            require((entry["spentSolid"], entry["spentChain"], entry["spentGrape"]) ==
                    (int(action == FIRE), 0, 0) and
                    (entry["solid"], entry["chain"], entry["grape"]) == (remaining, 2, 2),
                    "Incorrect reserve, extra consumption or implicit refund")
        require(entry["cargoAfter"] == current, "Unexpected merchant cargo after posting")
    require(hp == live_hp and balance == 1966, "Hull or wallet not reconciled")
    return remaining, len(damage)

def inspect(path, phase, before=None):
    identity, money, hp, guns, goods, role, records, town, journal, state, stamp = read_db(path)
    player, ship, hand, _, _, _, _, passage = identity
    voyage = state["voyage"]
    boat = voyage["boat"]
    tick = voyage["tick"]
    marks = state["passages"]["marks"]
    if phase == "origin":
        require((money, hp, guns, goods, role, boat["cargo"], boat["anchored"]) ==
                (2086, 150, 0, GOODS, "deckhand", 180, True) and
                abs(boat["x"] - .29) < .001 and abs(boat["z"] - 5.52) < .001 and
                len(journal) == 2 and len(marks) == 1 and not records and "seaV1" not in town and
                "redPennantV1" not in state and "_pennant1" not in stamp,
                "Expected the untouched delivery-pay checkpoint at the town pier")
        print("origin tick", tick, "funds", money, "cargo", goods, flush=True)
        return identity, tick, 0, journal
    require(phase in PHASES and before and identity == before[0] and tick > before[1] and
            journal[:len(before[3])] == before[3] and
            role == "gunner" and guns == 2 and money == 1966 and "_pennant1" in stamp and
            len(marks) == 2,
            "Different source or unregistered encounter")
    encounter = state["redPennantV1"]
    start, end = encounter["start"], encounter["end"]
    require(encounter["version"] == 1 and encounter["world"] == player and
            encounter["ship"] == ship and encounter["seed"] == 68 and encounter["tick"] == tick and
            encounter["key"] == passage + "_sea" and marks[1]["pose"]["tick"] <= start < tick and
            marks[1].get("return") is None, "Encounter clock, key or passage changed")
    solids, impacts = check_ledger(town, journal, identity, hp, tick, start, end, phase)
    if phase == "pennant-ready":
        battle, other = encounter["battle"], encounter["other"]
        line = battle["player"]
        slots = line["slots"]
        require(encounter["result"] == 0 and end == 0 and encounter["prize"] == encounter["given"] == 0 and
                not records and goods == GOODS and boat["cargo"] == 180 and solids == 4 and
                battle["id"] == encounter["key"] and battle["tick"] == tick and
                battle["start"] == start and battle["outcome"] == 0 and
                other["pose"]["lastTick"] == tick and line["ship"] == ship and line["hull"] == hp and
                line["roster"][0][0] == hand and
                (line["solid"], line["chain"], line["grape"]) == STOCK,
                "Missing live encounter or prematurely consumed ammunition")
        require(len(slots) == 2 and slots[1] == [0, 0, 0] and len(slots[0]) == 3 and
                slots[0][0] == 1 and slots[0][2] in (300, 400) and 60 <= slots[0][1] < slots[0][2],
                "The port position must be mid-load with a solid round")
        print("reserved", slots[0], "stock includes the reserved unit", flush=True)
    else:
        won = phase == "pennant-prize"
        require(start == before[2] and before[1] < end <= tick and
                encounter["result"] == (WON if won else SURRENDERED) and
                encounter["prize"] == (3 if won else 0) and encounter["given"] == (0 if won else 3) and
                encounter["battle"] is None and encounter["other"] is None and encounter["ready"] == 0 and
                len(records) == 1 and goods == ({"sugar": 10, "rum": 3} if won else {"sugar": 7}) and
                boat["cargo"] == (252 if won else 126) and solids == (0 if won else 4),
                "Incorrect terminal result, remaining ammunition or prize cargo")
    print(phase, "tick", tick, "hp", hp, "hits taken", impacts, "funds", money,
          "stock", (solids, 2, 2), "cargo", goods, "kg", boat["cargo"], flush=True)
    return identity, tick, start, journal


def replay(root, fixture):
    root = guarded(root)
    lab = root / "TestPlayer/lab"
    require(lab.resolve(strict=True) == lab and (root / "game/Assets/PennantProbe.cs").is_file() and
            (root / "game/Assets/DeliveryProbe.cs").is_file() and
            (root / "TestPlayer/WhalesIslandReef.exe").is_file() and
            all(f.name == "test.marker" for f in lab.iterdir()) and
            all(not (root / (p + ".log")).exists() for p in PHASES),
            "Use a fresh marked player build with both PennantProbe and DeliveryProbe")
    source = source_file(fixture)
    require(not source.is_relative_to(root), "Source must be a separate delivery replay")
    original = digest(source)
    initial = inspect(source, "origin")
    db = lab / "save.db"
    exclusive_copy(source, db)
    run(root, PHASES[0])
    ready = inspect(db, PHASES[0], initial)
    fork = lab / "pennant-ready.db"
    exclusive_copy(db, fork)
    frozen = digest(fork)
    run(root, PHASES[1], 1920)
    inspect(db, PHASES[1], ready)
    require(digest(fork) == frozen and digest(source) == original, "Changed half-load checkpoint")
    saved = lab / "pennant-prize.db"
    require(not saved.exists() and not saved.is_symlink(), "Prize snapshot already exists")
    closed(db)
    db.rename(saved)
    backups = lab / "Backups"
    require(backups.resolve() == backups and backups.is_dir() and any(backups.glob("*.db")),
            "Missing pre-combat recovery backups")
    backups.rename(lab / "prize-copies")
    exclusive_copy(fork, db)
    run(root, PHASES[2])
    inspect(db, PHASES[2], ready)
    exclusive_copy(db, lab / "pennant-give.db")
    require(digest(fork) == frozen and digest(source) == original, "Source or branch was modified")
    print("Original and half-load checkpoint unchanged", original, frozen, flush=True)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("root", type=Path)
    parser.add_argument("--fixtures", type=Path, required=True, help="Marked --delivery output or its delivery-pay.db")
    args = parser.parse_args()
    replay(args.root, args.fixtures)
