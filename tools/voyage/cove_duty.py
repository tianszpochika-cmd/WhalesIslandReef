"""Audit the cove flag rotation and seizure on a copy of the marked island route."""
import argparse
from contextlib import closing
from copy import deepcopy
import json
from pathlib import Path
import sqlite3
from types import SimpleNamespace

from delivery_results import completed_trace, run
from pennant_results import closed, digest, exclusive_copy, require
from pennant_return import day, weather
from run_islands import GAME, WEATHER, read_profile
from run_skiff import guarded


DUTY, SEIZE, RELOAD = STAGES = ("cove-duty", "cove-inspect", "cove-reload")
COVE = "cove_village"
GOODS = {"silk": (80, 5), "dye": (28, 12), "herbs": (18, 6)}
PLAN = (("dye", 0, 2, "trade-weather-v1"), ("silk", 0, 2, "trade-weather-v1"),
        ("silk", 1, 2, "trade-warrant-v1"), ("dye", 1, 1, "trade-covert-v1"))


def source(fixture):
    # Older --islands builds do not necessarily include the later tender driver.
    path = Path(fixture).resolve(strict=True)
    root = path.parents[2] if path.name == "island-cove.db" else path
    lab = root / "TestPlayer/lab"
    src = lab / "island-cove.db"
    require(path in (root, src) and not root.is_relative_to(GAME.parent) and
            not root.is_relative_to(Path.home() / "AppData/LocalLow") and lab.resolve(strict=True) == lab and
            (root / ".voyage-lab").is_file() and (lab / "test.marker").is_file() and
            (root / "game/Assets/IslandProbe.cs").is_file(), "Supply a marked island route or its island-cove.db")
    closed(src)
    return src


def snapshot(path, original=False):
    closed(path)
    with closing(sqlite3.connect(path.as_uri()+"?mode=ro&immutable=1", uri=True)) as db:
        require(db.execute("PRAGMA integrity_check").fetchall() == [("ok",)] and
                not db.execute("PRAGMA foreign_key_check").fetchall() and
                db.execute("PRAGMA user_version").fetchone() == (3,), "Invalid cove save")
        if original:
            read_profile(db, 3, required=WEATHER.source)
        ((owner, name, wallet, scores, registry, position),) = db.execute(
            "SELECT id,name,money,reputation_json,ship_id,location_json FROM players")
        ((ship, kind, hp, crew, cargo, stores, raw),) = db.execute(
            "SELECT id,ship_type_id,hull,crew_json,cargo_json,supplies_json,state_json FROM ships")
        ((hand, role, notes),) = db.execute("SELECT id,role,memory_json FROM crew_agents")
        ((account, rev, cursor, count, town, village, rules, opening),) = db.execute(
            "SELECT player_id,revision,market_day,receipt_count,town_json,village_json,rules_version,opening_json FROM market_state")
        ((stamp,),) = db.execute("SELECT revision FROM save_revision")
        orders = db.execute("SELECT * FROM trade_receipts ORDER BY revision").fetchall()
        journal = db.execute("SELECT player_id,sequence,kind,source_id,tick FROM asset_postings ORDER BY sequence").fetchall()
    state, first, location = json.loads(raw), json.loads(opening), json.loads(position)
    pose, shift, supply, log = state["voyage"], state["watch"], state["survival"], state["passages"]
    marks, tick, boat = log["marks"], pose["tick"], pose["boat"]
    require(owner == account == first["owner"] == log["owner"] and name == "群岛" and
            ship == registry == log["ship"] == first["ship"] == supply["ship"] == shift["ship"] and
            kind == first["type"] == "small_fishing" and first["money"] == 500 and first["cargo"] == {} and
            hp == 60 and role == "deckhand" and json.loads(crew) == [hand] == [r[0] for r in shift["members"]] and
            rules == 1 and count == len(orders) == len(journal) and rev == count+cursor+1,
            "Unexpected player, vessel, account or roster")
    require(len(marks) == 2 and marks[0]["through"] == 0 and marks[1]["through"] == 1 and
            marks[1]["crew"] == [hand] and marks[0]["pose"]["tick"] < marks[1]["pose"]["tick"] < tick and
            not any("payment" in m or "return" in m for m in marks) and
            not any(e["kind"].startswith("payroll:") for e in json.loads(notes)["events"]),
            "First voyage must remain unpaid and away from home")
    require(pose["seed"] == 68 and state["weather_model"] == 1 and pose["mode"] == "shore" and
            pose["berthId"] == pose["shoreId"] == location["portId"] == COVE and location["type"] == "port" and
            tick == boat["lastTick"] == supply["tick"] == shift["tick"] and not shift["captain"] and
            boat["anchored"] and not boat["grounded"] and boat["helm"] == 0 and
            (boat["x"]-650)**2 + (boat["z"]-340)**2 < .65**2 and abs(boat["heading"]-90) < 12,
            "Cove berth or simulation clocks changed unexpectedly")
    require(supply["history"] == [] and supply["origin"] == 0 and supply["people"] == 2 and
            supply["water"] == supply["food"] == 20 and json.loads(stores) ==
            dict(water=20-2*(tick//30000), food=20-2*(tick//60000), fish=0, fruit=0, wood=0),
            "Irregular ration deduction or provisioning")
    fixed = (owner, ship, hand, log, opening, boat["x"], boat["z"], boat["heading"])
    return SimpleNamespace(fixed=fixed, tick=tick, stamp=stamp, wallet=wallet, cargo=json.loads(cargo),
                           kg=boat["cargo"], scores=json.loads(scores), cursor=cursor, town=json.loads(town),
                           village=json.loads(village), orders=orders, journal=journal, stores=json.loads(stores))


def initial(path):
    s = snapshot(path, True)
    require(72000 <= s.tick < 78000 and s.cursor == 1 and s.wallet == 453 and s.cargo == {"herbs": 6} and
            s.kg == 36 and not s.scores and "_warrant1" not in s.stamp and
            (s.town["stock"]["sugar"], s.town["cash"], s.town["tax"]) == (34, 6132, 7) and
            (s.village["cash"], s.village["tax"]) == (1700, 8) and
            [s.village["stock"][k] for k in ("sugar","herbs","dye","silk")] == [20,37,31,5],
            "Expected the weather-priced herb checkpoint before rotation")
    for seq, (row, post) in enumerate(zip(s.orders, s.journal), 1):
        require(post == (s.fixed[0], seq, "trade-weather-v1", row[1], row[-1]) and row[4] == s.fixed[1] and
                row[2] == seq+day(row[-1]) and row[-1] <= s.tick, "Unlinked initial island receipt")
    return s


def check_market(s, base, seized):
    town, village = deepcopy(base.town), deepcopy(base.village)
    stock, wallet, hold = village["stock"], base.wallet, base.cargo.copy()
    require(len(s.orders) == (7 if seized else 6) and s.orders[:3] == base.orders and
            s.journal[:3] == base.journal and len({r[1] for r in s.orders}) == len(s.orders) and
            s.cursor == 2 and "_warrant1" in s.stamp, "Missing, duplicated or unrelated business")
    previous = base.tick
    for i, (row, post) in enumerate(zip(s.orders[3:], s.journal[3:])):
        item, sell, units, source_kind = PLAN[i]
        issued, paid = row[-2:]
        wartime = i >= 2
        caught = i == 3
        lo, hi = (130000,135000) if wartime else (base.tick,100000)
        require(max(previous,lo) <= issued <= paid <= s.tick and paid < min(issued+750,hi),
                f"Wrong inspection period, expired or reordered receipt at {paid}")
        band, bps = weather(issued)
        require((band,bps) == weather(paid), "Weather shifted before confirmation")
        if i == 2:
            # Day 1 -> 2. Both shops restore two units per out-of-balance commodity at midnight.
            town["stock"]["sugar"] += 2
            stock.update(sugar=stock["sugar"]-2, herbs=stock["herbs"]+2, silk=stock["silk"]+2, dye=stock["dye"]+2)
        seq = i+4
        observed = [seq+day(paid), issued, paid, 68, 1, band, bps]
        if wartime:
            # Star vs Sun. Before a seizure the shop still knows the silk contribution and its rebate.
            observed += [4, 3, True, True, False, 4 if caught else 0, caught, caught, caught, 100 if caught else 0, 0, 0]
        village["weatherV1"].append(observed)
        gross = 0
        rate = bps*(13000 if caught else 11000 if wartime else 10000)//10000
        for _ in range(units):
            level = stock[item] + sell
            demand = max(6500, min(15500, 10000 + (24-level)*180))
            value = GOODS[item][0]*demand*rate*(9500 if sell else 10500)
            gross += value//10**12 if sell else (value+10**12-1)//10**12
            stock[item] += 1 if sell else -1
            hold[item] = hold.get(item,0) + (-1 if sell else 1)
        if not hold[item]:
            del hold[item]
        if caught:
            gross, tax = 0, 6
        else:
            tax = (gross*250+9999)//10000
        net = (gross if sell else -gross)-tax
        require(row == (s.fixed[0], row[1], observed[0], COVE, s.fixed[1], sell, item, units,
                        gross, tax, net, issued, paid) and
                post == (s.fixed[0], seq, source_kind, row[1], paid), f"Incorrect receipt {seq} for {item}")
        village["cash"] += -gross if sell else gross
        village["tax"] += tax
        wallet += net
        previous = paid
    expected = {"ensign_v1_1": 0, "ensign_v1_2": 0, "ensign_v1_3": -1, "ensign_v1_4": -2 if seized else 4}
    require(s.scores == expected and s.town == town and s.village == village and
            s.wallet == wallet and s.cargo == hold and s.kg == sum(GOODS[k][1]*n for k,n in hold.items()) and
            wallet + town["cash"] + town["tax"] + village["cash"] + village["tax"] == 8300,
            "Standing, policy, stock, cargo mass, purse or tax mismatch")


def inspect(stage, s, base, prior, log):
    labels = {DUTY: ("local gull", "remote anchor", "flags rotated", "embargo", "silk credited"),
              SEIZE: ("cancelled", "detained"),
              RELOAD: ("restored detained", "released still wanted", "watch expired")}
    expected = ["[Voyage] PASS cove " + label for label in labels[stage]]
    expected += ["[Voyage] PASS " + stage + " complete", "[Voyage] DONE " + stage]
    require(completed_trace(log, stage) and
            [line.strip() for line in log.splitlines() if line.strip() in expected] == expected,
            "Missing, duplicated or out-of-order live cove checks")
    require(s.fixed == base.fixed and s.tick > prior.tick and s.stamp != prior.stamp and
            s.orders[:len(prior.orders)] == prior.orders and s.journal[:len(prior.journal)] == prior.journal,
            "Wrong world, earlier receipts changed or save failed to advance")
    check_market(s, base, stage != DUTY)
    at = s.orders[-1][-1]
    if stage == DUTY:
        require(s.tick < 135000, "Missed the high-inspection branch")
    elif stage == SEIZE:
        require(s.orders[-1][-2] >= prior.tick and at <= s.tick < at+1500, "Not saved under detention")
    else:
        require(prior.tick < at+1500 and at+18000 <= s.tick < 160000 and
                s.village == prior.village and s.town == prior.town and s.scores == prior.scores and
                s.wallet == prior.wallet and s.cargo == prior.cargo, "Reload repeated a decision or ended too early")
        print("Seized at", at, "released at", at+1500, "heightened inspection ends", at+18000, flush=True)
    print(stage, "tick", s.tick, "wallet", s.wallet, "orders", len(s.orders), "mass", s.kg,
          "cargo", s.cargo, "standing", s.scores, "water", s.stores["water"], "food", s.stores["food"], flush=True)


def replay(root, fixture, check_only=False):
    root = guarded(root)
    lab = root / "TestPlayer/lab"
    src = source(fixture)
    require(lab.resolve(strict=True) == lab and not src.is_relative_to(root) and not root.is_relative_to(src.parents[2])
            and (root / "game/Assets/CoveDutyProbe.cs").is_file() and (root / "game/Assets/DeliveryProbe.cs").is_file(),
            "Use separate marked island and cove builds")
    db = lab / "save.db"
    frozen = digest(src)
    base = previous = initial(src)
    if not check_only:
        require(all(f.name == "test.marker" for f in lab.iterdir()) and
                all(not (root/(p+".log")).exists() for p in STAGES) and
                (root / "TestPlayer/WhalesIslandReef.exe").is_file(), "Fresh cove player required")
        exclusive_copy(src, db)
    saved = {}
    for stage in STAGES:
        checkpoint = lab / (stage+".db")
        if not check_only:
            run(root, stage, 1920 if stage == SEIZE else 1280)
            exclusive_copy(db, checkpoint)
        log = (root/(stage+".log")).read_text(encoding="utf-8", errors="replace")
        current = snapshot(checkpoint)
        inspect(stage, current, base, previous, log)
        previous = current
        saved[checkpoint] = digest(checkpoint)
        require(digest(src) == frozen and all(digest(p) == value for p,value in saved.items()),
                "Source or rollback checkpoint changed")
    require(digest(db) == saved[checkpoint], "Final database differs from reload snapshot")
    print("Original and three checkpoints preserved", frozen, flush=True)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("root", type=Path)
    parser.add_argument("--fixtures", required=True, type=Path, help="Marked --islands output or its island-cove.db")
    parser.add_argument("--check-only", action="store_true", help="Only inspect the saved branches without launching")
    args = parser.parse_args()
    replay(args.root, args.fixtures, args.check_only)
