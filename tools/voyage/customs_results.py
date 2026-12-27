"""Audit a wartime timber sale and two tobacco decisions from the very same marked lab."""
import argparse
from contextlib import closing
import json
from pathlib import Path
import sqlite3

from delivery_results import run
from pennant_results import closed, digest, exclusive_copy, require
from pennant_return import weather
from run_skiff import guarded


DUTY, CAUGHT, PASSED = PHASES = ("customs-duty", "customs-caught", "customs-pass")
TOWN = "santa_margarita"
PLAN = (
    ("trade-weather-v1", 0, "tobacco", 2, 0, 10000),
    ("trade-weather-v1", 0, "timber", 2, 0, 10000),
    ("trade-warrant-v1", 1, "timber", 2, 10000, 15000),
    ("trade-covert-v1", 1, "tobacco", 1, 10000, 15000),
)
STOCK = dict(sugar=42, rum=38, tobacco=30, timber=12, dye=18, cocoa=10, hides=13, herbs=10, spice=33, silk=28)


def amounts(item, stock, units, sell, bps, covert, seized):
    # Apply the observed band and policy first, round each piece, then round the tax once.
    price = 38 if item == "tobacco" else 20
    factor = 13000 if covert else 11000 if sell else 10000
    rate = bps * factor // 10000
    gross = 0
    for piece in range(units):
        level = stock + piece + 1 if sell else stock - piece
        demand = max(6500, min(15500, 10000 + (24 - level)*180))
        value = price * demand * rate * (9500 if sell else 10500)
        gross += (value if sell else value + 10**12 - 1) // 10**12
    if seized:
        return 0, 6, -6
    tax = 0 if covert else (gross*500 + 9999) // 10000
    return gross, tax, (gross-tax if sell else -(gross+tax))


def market(phase, owner, ship, tick, orders, journal, port, scores, wallet):
    n = 3 if phase == DUTY else 4
    require(len(orders) == len(journal) == n and len({row[1] for row in orders}) == n,
            "Duplicate, omitted or unexpected transaction")
    stock, observations = STOCK.copy(), []
    purse, bank, treasury, previous = 500, 6000, 0, 0
    for idx, (row, post) in enumerate(zip(orders, journal), 1):
        kind, side, item, quantity, start, stop = PLAN[idx-1]
        covert = idx == 4
        if covert and phase == PASSED:
            start, stop = 15000, 20000
        issued, paid = row[-2:]
        require(max(previous, start) <= issued <= paid <= tick and paid < min(stop, issued+750),
                f"Order {idx} crosses a policy window, is expired or out of sequence")
        band, bps = weather(issued)
        require((band, bps) == weather(paid), "Weather changed before settlement")
        observed = [idx, issued, paid, 68, 1, band, bps]
        seized = covert and paid < 15000
        if idx >= 3:
            # Pre-transaction authority, opponent, war, inspection, wanted, reputation,
            # prior recognition, covert, seizure, rebate, previous release and clearance.
            observed += [1, 2, True, paid < 15000, False, 4 if covert else 0, covert, covert,
                         seized, 100 if covert else 0, 0, 0]
        observations.append(observed)
        gross, tax, delta = amounts(item, stock[item], quantity, side, bps, covert, seized)
        expected = (owner, row[1], idx, TOWN, ship, side, item, quantity, gross, tax, delta, issued, paid)
        require(row == expected and post == (owner, idx, kind, row[1], paid),
                f"Receipt or posting {idx}: expected {expected[5:11]}, got {row[5:11]} ({post[2]})")
        stock[item] += quantity if side else -quantity
        purse += delta
        bank += -gross if side else gross
        treasury += tax
        previous = paid
    expected_scores = [4 if phase == DUTY else -2 if phase == CAUGHT else 2, -1, 0, 0]
    require(scores == {f"ensign_v1_{i}": score for i, score in enumerate(expected_scores, 1)},
            "Wrong local, opponent or neutral standing")
    require(wallet == purse and bank + treasury + purse == 6500 and
            port == dict(stock=stock, cash=bank, tax=treasury, tariffBps=500, eventBps=10000, weatherV1=observations),
            "Port stock, treasury, purse, policy or observation mismatch")
    if phase == DUTY:
        require(tick < 15000, "Duty checkpoint too late to test both inspections")
    if phase == CAUGHT:
        require(previous + 1500 <= tick < previous + 18000, "Must be released while still wanted")
    print(phase, "save", tick, "trade", previous, "net", [r[10] for r in orders],
          "purse", purse, "bank", bank, "treasury", treasury, "standing", expected_scores,
          "tobacco in shop", stock["tobacco"], flush=True)
    if phase == CAUGHT:
        print("Detained until", previous+1500, "wanted until", previous+18000, flush=True)


def inspect(path, phase, original=None):
    closed(path)
    with closing(sqlite3.connect(path.as_uri() + "?mode=ro&immutable=1", uri=True)) as db:
        require(db.execute("PRAGMA integrity_check").fetchall() == [("ok",)] and
                not db.execute("PRAGMA foreign_key_check").fetchall() and
                db.execute("PRAGMA user_version").fetchone() == (3,), "Unexpected test save")
        ((owner, name, wallet, registry, raw),) = db.execute("SELECT id,name,money,ship_id,reputation_json FROM players")
        ((ship, kind, hp, goods, crew, state),) = db.execute(
            "SELECT id,ship_type_id,hull,cargo_json,crew_json,state_json FROM ships")
        ((hand,),) = db.execute("SELECT id FROM crew_agents")
        ((account, rev, cursor, count, town, village, rules, opening),) = db.execute(
            "SELECT player_id,revision,market_day,receipt_count,town_json,village_json,rules_version,opening_json FROM market_state")
        ((stamp,),) = db.execute("SELECT revision FROM save_revision")
        orders = db.execute("SELECT * FROM trade_receipts ORDER BY revision").fetchall()
        journal = db.execute("SELECT player_id,sequence,kind,source_id,tick FROM asset_postings ORDER BY sequence").fetchall()
    state, first = json.loads(state), json.loads(opening)
    pose = state["voyage"]
    boat, tick = pose["boat"], pose["tick"]
    tobacco = 2 if phase == DUTY else 1
    require(name == "信旗" and account == first["owner"] == owner and ship == first["ship"] == registry and
            kind == first["type"] == "small_fishing" and hp == 60 and json.loads(crew) == [hand] and
            first["money"] == 500 and first["cargo"] == {} and "_warrant1" in stamp and
            count == len(orders) == rev-1 and cursor == 0 and rules == 1, "Unexpected world or order count")
    require(pose["seed"] == 68 and state["weather_model"] == 1 and pose["mode"] == "shore" and
            tick == boat["lastTick"] == state["watch"]["tick"] == state["survival"]["tick"] and
            boat["anchored"] and not boat["grounded"] and boat["helm"] == 0 and
            abs(boat["x"]) < .001 and abs(boat["z"] - 3.45) < .001 and
            json.loads(goods) == {"tobacco": tobacco} and boat["cargo"] == 9*tobacco,
            "Unexpected berth, clock or tobacco cargo")
    identity = (owner, ship, hand, opening, village, orders[:3], journal[:3])
    if original:
        require(identity == original[0] and tick > original[1] and stamp != original[2] and
                orders[-1][-2] >= original[1], "Wrong branch origin or stale save")
    market(phase, owner, ship, tick, orders, journal, json.loads(town), json.loads(raw), wallet)
    return identity, tick, stamp


def check_log(log, phase):
    require("[Voyage] DONE " + phase in log and "[Voyage] FAIL" not in log and "\x00" not in log,
            "Missing or incomplete customs probe")
    if phase == CAUGHT:
        detain = "[Voyage] PASS customs-caught detained"
        release = "[Voyage] PASS customs-caught released"
        require(log.count(detain) == log.count(release) == 1 and log.find(detain) < log.find(release),
                "Need both live detention and subsequent release checks")


def replay(root, check_only=False):
    root = guarded(root)
    lab = root / "TestPlayer/lab"
    require(lab.resolve(strict=True) == lab and (root / "game/Assets/CustomsProbe.cs").is_file() and
            (root / "game/Assets/DeliveryProbe.cs").is_file(), "Use a marked customs test build")
    if not check_only:
        require((root / "TestPlayer/WhalesIslandReef.exe").is_file() and
                all(p.name == "test.marker" for p in lab.iterdir()) and
                all(not (root / (name + ".log")).exists() for name in PHASES), "Fresh player required")
    db, fork = lab / "save.db", lab / (DUTY + ".db")
    original = frozen = None
    for phase in PHASES:
        saved = lab / (phase + ".db")
        if not check_only:
            if phase != DUTY:
                require(digest(db) == frozen, "Decision did not start at the duty checkpoint")
            run(root, phase, 1920 if phase == PASSED else 1280)
            if phase == CAUGHT:
                closed(db)
                require(not saved.exists() and not saved.is_symlink(), "Existing seizure snapshot")
                db.rename(saved)
                backups = lab / "Backups"
                if backups.exists():
                    require(backups.resolve() == backups and backups.is_dir(), "Unexpected backup folder")
                    backups.rename(lab / "caught-copies")
                exclusive_copy(fork, db)
            else:
                exclusive_copy(db, saved)
        check_log((root / (phase + ".log")).read_text(encoding="utf-8", errors="replace"), phase)
        observed = inspect(saved, phase, original)
        if phase == DUTY:
            original, frozen = observed, digest(fork)
        require(digest(fork) == frozen, "Duty checkpoint changed")
    require(digest(db) == digest(saved), "Final checkpoint mismatch")
    print("Duty source unchanged", frozen, flush=True)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("root", type=Path)
    parser.add_argument("--check-only", action="store_true", help="Read completed branches without launching a player")
    args = parser.parse_args()
    replay(args.root, args.check_only)
