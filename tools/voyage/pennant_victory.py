"""A07-14.5. Settle the second voyage, sign a deckhand, board on the third, then reload."""
import argparse
from contextlib import closing
from hashlib import sha256
import json
from pathlib import Path
import sqlite3
from types import SimpleNamespace

from delivery_results import run
from pennant_results import closed, digest, exclusive_copy, require
from pennant_return import at_home, day
from run_skiff import guarded


PHASES = ("victory-sign", "victory-board", "victory-read")
SUGAR = {"sugar": 10}
PRIZE = {"sugar": 10, "rum": 3}
MEMORY = "接受红旗船投降，收下 3 件货物。"


def source(fixture):
    path = Path(fixture).resolve(strict=True)
    root = guarded(path.parents[2] if path.name == "pennant-next.db" else path)
    lab = root / "TestPlayer/lab"
    checkpoint = lab / "pennant-next.db"
    require(path in (root, checkpoint) and lab.resolve(strict=True) == lab and
            (root / "game/Assets/PennantAfterProbe.cs").is_file(), "Use a marked post-battle lab")
    closed(checkpoint)
    return checkpoint


def read(db):
    require(db.execute("PRAGMA integrity_check").fetchall() == [("ok",)] and
            not db.execute("PRAGMA foreign_key_check").fetchall() and
            db.execute("PRAGMA user_version").fetchone() == (3,), "Invalid save database")
    ((player, name, wallet, registry),) = db.execute("SELECT id,name,money,ship_id FROM players")
    ((ship, kind, hp, guns, loaded, crew, cargo, stores, refit, raw),) = db.execute(
        "SELECT id,ship_type_id,hull,cannons,loaded_count,crew_json,cargo_json,supplies_json,upgrades_json,state_json FROM ships")
    ((owner, revision, cursor, count, town, village, version, opening),) = db.execute(
        "SELECT player_id,revision,market_day,receipt_count,town_json,village_json,rules_version,opening_json FROM market_state")
    ((stamp,),) = db.execute("SELECT revision FROM save_revision")
    trades = db.execute("SELECT * FROM trade_receipts ORDER BY revision").fetchall()
    journal = db.execute("SELECT player_id,sequence,kind,source_id,tick FROM asset_postings ORDER BY sequence").fetchall()
    roster, events = {}, {}
    for key, who, duty, culture, traits, stats, memory in db.execute(
            "SELECT id,name,role,culture,traits_json,stats_json,memory_json FROM crew_agents"):
        skills, notes = json.loads(stats), json.loads(memory)
        require(skills["health"] == 100 and notes["crew_id"] == key, "Unexpected wound or crew memory owner")
        roster[key] = (who, duty, culture, skills["skills"]["Sailing"], traits)
        events[key] = [e for e in notes["events"] if e["kind"] == "sea_encounter" or e["kind"].startswith("payroll:")]
    state = json.loads(raw)
    pose, trail, sea = state["voyage"], state["passages"], state["redPennantV1"]
    tick, boat = pose["tick"], pose["boat"]
    hull, watch, supply = state["hullConditionV1"], state["watch"], state["survival"]
    require(player == owner == trail["owner"] == sea["world"] and name == "蓝湾" and
            ship == registry == trail["ship"] == sea["ship"] == watch["ship"] == supply["ship"] and
            (kind, guns, loaded) == ("sloop", 2, 0) and not any(json.loads(refit).values()) and
            sorted(json.loads(crew)) == sorted(roster) == sorted(row[0] for row in watch["members"]),
            "Captain, ship, roster, watch or gun configuration mismatch")
    require(tick == boat["lastTick"] == sea["tick"] == watch["tick"] == supply["tick"] == hull["tick"] and
            pose["seed"] == 68 and state["weather_model"] == 1 and pose["mode"] == "helm" and
            boat["shipTypeId"] == kind and boat["cargo"] == hull["cargo"] and hp == hull["hull"] and
            not boat["grounded"], "Missing helm, stale damage or supply clock")
    require(sea["result"] == 3 and sea["prize"] == 3 and sea["given"] == sea["ready"] == 0 and
            sea["other"] is None and sea["battle"] is None and sea["start"] < sea["end"] <= tick and
            "_pennant1" in stamp and version == 1 and count == len(trades) == 3 and
            revision == 1 + cursor + len(journal) and 0 <= cursor <= day(tick) and
            len(set(row[3] for row in journal)) == len(journal), "Unsettled fight or duplicated ledger entry")
    previous = 0
    for n, row in enumerate(journal, 1):
        require(row[:2] == (player, n) and previous <= row[4] <= tick, "Posting identity or time mismatch")
        previous = row[4]
    return SimpleNamespace(player=player, ship=ship, series=trail["series"], fixed=(opening, village, trades, refit),
                           roster=roster, events=events, supply=supply, stores=json.loads(stores), cargo=json.loads(cargo),
                           pose=pose, tick=tick, stamp=stamp, hp=hp, wallet=wallet, marks=trail["marks"], sea=sea,
                           journal=journal, town=json.loads(town), cursor=cursor, watch=watch)


def snapshot(path):
    closed(path)
    with closing(sqlite3.connect(path.as_uri() + "?mode=ro&immutable=1", uri=True)) as db:
        return read(db)


def initial(s):
    veteran, = s.roster
    pay = s.marks[2]["payment"]
    orders = s.town["seaV1"]
    require(s.roster[veteran][:3] == ("老水手", "gunner", "eng") and s.wallet == 1910 and s.hp == 150 and
            s.cargo == SUGAR and s.pose["boat"]["cargo"] == 180 and s.pose["boat"]["x"] > 34 and
            not s.pose["boat"]["anchored"] and len(s.marks) == 4 and "return" not in s.marks[3] and
            s.marks[3]["crew"] == [veteran] and s.sea["key"] == s.series + "_1_sea" and
            len(s.journal) == 15 and [o["kind"] for o in orders] == [0, 2, 2, 2, 2, 4, 1] and
            (orders[-1]["solid"], orders[-1]["chain"], orders[-1]["grape"], orders[-1]["after"]) == (4, 2, 2, 1910)
            and orders[-1]["passage"] == s.series + "_2" and orders[-1]["fee"] == 8 and
            [(e["kind"], e["text"]) for e in s.events[veteran]] ==
            [("sea_encounter", MEMORY), ("payroll:" + pay["id"], pay["members"][0]["event"])],
            "Expected second voyage after one victory, one payday and one restock")
    return veteran


def account(s, old, veteran, mateo):
    require(s.fixed == old.fixed and s.player == old.player and s.ship == old.ship and s.series == old.series and
            s.wallet == 1909 and s.journal[:15] == old.journal and s.roster[veteran] == old.roster[veteran] and
            set(s.roster) == {veteran, mateo} and s.roster[mateo][:4] == ("Mateo", "deckhand", "spa", 2),
            "Wrong captain, recruit, trades, station or balance")
    arrival, signed = s.marks[3]["return"], s.marks[4]
    pay = signed["payment"]
    member, = pay["members"]
    require(s.marks[:3] == old.marks[:3] and s.marks[3] == old.marks[3] | {"return": arrival} and
            signed["crew"] == [veteran] and at_home(arrival, 180) and at_home(signed["pose"], 180) and
            signed["pose"]["mode"] == "shore" and old.tick < arrival["tick"] <= pay["tick"] == signed["pose"]["tick"] and
            s.journal[15] == (s.player, 16, "payroll-v1", signed["id"], pay["tick"]) and
            pay["id"] == signed["id"] and pay["passage"] == s.series + "_2" and
            pay["from"] == old.marks[3]["pose"]["tick"] and pay["to"] == arrival["tick"] and
            signed["through"] == pay["through"] == 3 and pay["days"] == pay["due"] == pay["paid"] == 1 and
            pay["choice"] == pay["bonus"] == pay["profit"] == 0 and (pay["before"], pay["after"]) == (1910, 1909)
            and (member["id"], member["due"], member["paid"], member["bonus"]) == (veteran, 1, 1, 0),
            "Second wages must settle the departed veteran alone")
    notes = s.events[veteran]
    require(notes[:2] == old.events[veteran] and notes[2]["kind"] == "payroll:" + pay["id"] and
            notes[2]["text"] == member["event"] and member["event"], "Lost or unlinked wage memory")
    history = s.supply["history"]
    joined = history[-1][0]
    require(history == old.supply["history"] + [[joined, "", 0, 3]] and pay["tick"] < joined <= s.tick and
            s.supply["people"] == 2, "Supply roster did not change once after payday")
    # Each interval before and including hire is charged to the original two people (including the captain).
    def stock(period):
        return 20 - 3 * (s.tick // period) + joined // period
    fish = int(s.tick < history[0][0] + 60000)
    require(s.stores == dict(water=stock(30000), food=stock(60000), fruit=0, fish=fish, wood=0),
            "Crew charged for the wrong water or meal intervals")


def battle(s, old):
    departed = s.marks[5]
    key = s.series + "_3"
    require(departed["crew"] == sorted(s.roster) and departed["through"] == 3 and
            "return" not in departed and "payment" not in departed and
            departed["pose"]["mode"] == "helm" and not departed["pose"]["boat"]["anchored"] and
            75000 <= departed["pose"]["tick"] <= s.sea["start"] and s.sea["key"] == key + "_sea" and
            s.sea["end"] - s.sea["start"] >= 300 and s.cursor >= day(s.sea["end"]) and
            s.hp == 102 and s.cargo == PRIZE and s.pose["boat"]["cargo"] == 252 and
            s.pose["boat"]["anchored"] and s.pose["boat"]["x"] > 80, "Wrong voyage, cargo, hull or berth")
    hits = s.town["hullV1"]
    orders = s.town["seaV1"]
    require(hits[:-4] == old.town["hullV1"] and orders[:-1] == old.town["seaV1"] and
            [row[2] for row in s.journal[16:]] == ["hull-v1"] * 4 + ["sea-v1"],
            "Expected four incoming hits, no outgoing fire and a single award")
    for i, item in enumerate(hits[-4:] + [orders[-1]]):
        player, seq, _, link, tick = s.journal[16+i]
        require(s.sea["start"] <= tick <= s.sea["end"] and item["cargoBefore"] == SUGAR and
                (item["id"], item["owner"], item["ship"], item["type"], item["number"], item["through"],
                 item["passage"], item["tick"], item["sequence"], item["revision"]) ==
                (link, player, s.ship, "sloop", 3, 3, key, tick, seq, seq + day(tick)), "Posting linkage mismatch")
        if i < 4:
            require(item["kind"] == "broadside" and item["cargoAfter"] == SUGAR and
                    (item["hullBefore"], item["hullAfter"]) == (150 - 12*i, 138 - 12*i), "Invalid incoming fire")
    prize = orders[-1]
    require(prize["kind"] == 4 and prize["battle"] == s.sea["key"] and prize["tick"] == s.sea["end"] and
            prize["cargoAfter"] == PRIZE and prize["before"] == prize["after"] == 1909 and
            prize["fee"] == prize["spentSolid"] == prize["spentChain"] == prize["spentGrape"] == 0 and
            (prize["installed"], prize["solid"], prize["chain"], prize["grape"]) == (2, 4, 2, 2),
            "Reward, purse or magazine mismatch")


def check_log(phase, log):
    require("[Voyage] DONE " + phase in log and "[Voyage] PASS " + phase + " complete" in log and
            "[Voyage] FAIL" not in log, "Probe incomplete")
    if phase == "victory-board":
        relevant = [line.split("[Voyage] ", 1)[1] for line in log.splitlines()
                    if "[Voyage] click Sea" in line or "[Voyage] PASS victory steady " in line]
        require([e.split()[1] if e.startswith("click ") else e.strip() for e in relevant] ==
                ["SeaSteady", "PASS victory steady 1", "SeaSteady", "PASS victory steady 2", "SeaTake"],
                "Boarding needs two confirmed rounds before accepting the prize")


def inspect(s, old, prior, phase):
    veteran = initial(old)
    mateo = "crew_" + sha256(("harbor-hire-v1/" + old.player + "/0").encode()).hexdigest()[:32]
    won = phase != "victory-sign"
    require(s.tick > prior.tick and s.stamp != prior.stamp and len(s.marks) == (6 if won else 5),
            "Stale checkpoint or unexpected voyage count")
    account(s, old, veteran, mateo)
    for key, offset in ((veteran, 3), (mateo, 0)):
        require([(e["kind"], e["text"]) for e in s.events[key][offset:]] ==
                ([("sea_encounter", MEMORY)] if won else []), "Duplicate victory, wage or retrospective credit")
    # Only market-day replenishment can change the town ledger outside the fleet orders.
    expected = dict(old.town["stock"], sugar=min(42, 32 + 2*s.cursor), rum=max(38, 41 - 2*s.cursor))
    require(s.town == dict(old.town, stock=expected, seaV1=s.town["seaV1"], hullV1=s.town["hullV1"]),
            "Unexpected shop transaction or stock")
    if not won:
        require(s.tick < 75000 and s.hp == 150 and s.cargo == SUGAR and at_home(s.pose, 180) and
                s.sea == dict(old.sea, tick=s.tick, check=s.sea["check"]) and len(s.journal) == 16 and
                s.town["hullV1"] == old.town["hullV1"] and s.town["seaV1"] == old.town["seaV1"],
                "Hiring changed a fight, cargo, armament or cash")
    else:
        battle(s, old)
        require(s.marks[:len(prior.marks)] == prior.marks and s.journal[:len(prior.journal)] == prior.journal and
                s.roster == prior.roster and s.supply["history"] == prior.supply["history"] and
                s.events[veteran][:3] == prior.events[veteran][:3], "Crew or payroll changed after departure")
        if phase == "victory-read":
            require(s.events == prior.events and s.town == prior.town and
                    s.sea == dict(prior.sea, tick=s.tick, check=s.sea["check"]), "Cold start repeated an award")
    print(phase, "tick", s.tick, "crew", len(s.roster), "wallet", s.wallet, "hp", s.hp,
          "cargo", s.cargo, "ammo 4/2/2", "water", s.stores["water"], "food", s.stores["food"],
          "postings", len(s.journal), "battle memories", (len(s.events[veteran])-2, len(s.events[mateo])), flush=True)


def replay(root, fixture, check_only=False):
    root = guarded(root)
    lab = root / "TestPlayer/lab"
    src = source(fixture)
    require(not src.is_relative_to(root) and not root.is_relative_to(src.parents[2]) and
            lab.resolve(strict=True) == lab and (root / "game/Assets/VictoryProbe.cs").is_file() and
            (root / "game/Assets/DeliveryProbe.cs").is_file(), "Use a separate marked victory lab")
    base, db = lab / "victory-source.db", lab / "save.db"
    frozen = digest(src)
    if not check_only:
        require((root / "TestPlayer/WhalesIslandReef.exe").is_file() and
                all(p.name == "test.marker" for p in lab.iterdir()) and
                all(not (root / (p + ".log")).exists() for p in PHASES), "Use a fresh victory test player")
        exclusive_copy(src, base)
    require(digest(base) == frozen, "Wrong victory checkpoint")
    old = previous = snapshot(base)
    initial(old)
    if not check_only:
        exclusive_copy(base, db)
    for phase in PHASES:
        checkpoint = lab / (phase + ".db")
        if not check_only:
            run(root, phase, 1920 if phase == "victory-board" else 1280)
            exclusive_copy(db, checkpoint)
        check_log(phase, (root / (phase + ".log")).read_text(encoding="utf-8", errors="replace"))
        current = snapshot(checkpoint)
        inspect(current, old, previous, phase)
        previous = current
        require(digest(base) == digest(src) == frozen, "Original or frozen checkpoint changed")
    require(digest(db) == digest(checkpoint), "Last checkpoint differs from save.db")
    print("Post-battle checkpoint unchanged", frozen, flush=True)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("root", type=Path)
    parser.add_argument("--fixtures", type=Path, required=True, help="Marked pennant-next.db or its lab root")
    parser.add_argument("--check-only", action="store_true", help="Only read the saved branches, no player launch")
    args = parser.parse_args()
    replay(args.root, args.fixtures, args.check_only)
