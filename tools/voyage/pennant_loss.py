"""A07-14.4. Start from a marked pennant-ready checkpoint and check boarding and its cold recovery."""
import argparse
from contextlib import closing
import json
from pathlib import Path
import sqlite3

from delivery_results import run
from pennant_results import closed, digest, exclusive_copy, read_db, require
from run_skiff import guarded


def health(path):
    with closing(sqlite3.connect(path.as_uri()+"?mode=ro&immutable=1", uri=True)) as db:
        ((stats,),) = db.execute("SELECT stats_json FROM crew_agents")
    return json.loads(stats)["health"]


def inspect(path, phase, origin, prior=None):
    identity, money, hull, guns, goods, post, memories, town, journal, state, _ = read_db(path)
    scene = state["redPennantV1"]
    source = origin[9]["redPennantV1"]
    boat = state["voyage"]["boat"]
    tick = scene["tick"]
    end = scene["end"]
    require(identity == origin[0] and journal[:len(origin[8])] == origin[8] and
            scene["key"] == source["key"] and scene["start"] == source["start"] and
            source["tick"] < end <= tick == boat["lastTick"] and boat["anchored"] and
            scene["result"] == 2 and scene["ready"] == scene["prize"] == 0 and
            scene["given"] == 3 and scene["battle"] is None and scene["other"] is None,
            "Unexpected battle, settlement or ship state")
    require(post == "gunner" and guns == 2 and hull == 102 and health(path) == 94 and
            len(memories) == 1 and money == 1966 and goods == {"sugar": 7} and boat["cargo"] == 126,
            "Unexpected wound, purse, cargo or memory count")
    damage = town["hullV1"]
    orders = town["seaV1"]
    require(len(damage) == 4 and len(orders) == 2 and orders[:1] == origin[7]["seaV1"] and
            len(journal) == 8 and [entry[2] for entry in journal[3:]] == ["hull-v1"]*4+["sea-v1"],
            "Expected just four impacts and one loss after the original outfit")
    order = orders[-1]
    require(order["kind"] == 7 and order["battle"] == scene["key"] and
            (order["id"], order["tick"]) == journal[-1][3:] and order["tick"] == end and
            order["cargoAfter"] == goods and order["cargoBefore"] == origin[4] and
            (order["solid"], order["chain"], order["grape"]) == (4, 2, 2) and
            order["spentSolid"] == order["spentChain"] == order["spentGrape"] == 0,
            "Shot, additional penalty, refund or duplicate loss")
    fixed = (memories, journal, orders, damage, end)
    if prior:
        require(fixed == prior[0] and tick > prior[1], "Loading changed the completed encounter")
    print(phase, "tick", tick, "settled", end, "HP", hull, "health", 94, "sugar", 7,
          "silver", money, "stock", (4, 2, 2), "memories", len(memories), flush=True)
    return fixed, tick


def replay(root, fixture):
    from run_islands import GAME
    root = guarded(root)
    fixture = Path(fixture).resolve(strict=True)
    source_lab = fixture/"TestPlayer/lab"
    require(not fixture.is_relative_to(GAME.parent) and not fixture.is_relative_to(Path.home()/"AppData/LocalLow")
            and source_lab.resolve(strict=True) == source_lab and (fixture/".voyage-lab").is_file()
            and (source_lab/"test.marker").is_file(), "Use the original marked encounter lab")
    lab = root/"TestPlayer/lab"
    phases = ("pennant-board", "pennant-loss")
    require(not root.is_relative_to(fixture) and not fixture.is_relative_to(root) and
            (root/"game/Assets/PennantAfterProbe.cs").is_file() and
            all(p.name == "test.marker" for p in lab.iterdir()) and
            all(not (root/(p+".log")).exists() for p in phases), "Use two distinct marked players")
    src = fixture/"TestPlayer/lab/pennant-ready.db"
    closed(src)
    before = digest(src)
    initial = read_db(src)
    scene = initial[9]["redPennantV1"]
    require(initial[1:6] == (1966, 150, 2, {"sugar": 10}, "gunner") and not initial[6] and
            scene["result"] == 0 and scene["battle"] is not None and health(src) == 100,
            "Expected an unhurt gunner with a reserved round")
    db = lab/"save.db"
    exclusive_copy(src, db)
    prior = None
    for phase in phases:
        run(root, phase)
        prior = inspect(db, phase, initial, prior)
        exclusive_copy(db, lab/(phase+".db"))
    require(digest(src) == before, "The original checkpoint changed")
    print("Half-load checkpoint unchanged", before)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("root", type=Path)
    parser.add_argument("--fixtures", required=True, type=Path, help="Marked --encounter output")
    args = parser.parse_args()
    replay(args.root, args.fixtures)
