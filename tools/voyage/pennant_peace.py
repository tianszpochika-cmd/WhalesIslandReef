"""A07-14.5. Branch one half-loaded synthetic battle into pursuit and both ways to grant passage."""
import argparse
from pathlib import Path

from delivery_results import run
from pennant_results import check_ledger, closed, digest, exclusive_copy, read_db, require
from run_skiff import guarded


PHASES = ("peace-escape", "peace-release", "peace-wait")
FIRE, RELEASE, ESCAPE = 2, 5, 6  # SeaTrade receipt codes, distinct from BattleOutcome.
CARGO = {"sugar": 10}


def ready(fixture):
    lab = guarded(fixture) / "TestPlayer/lab"
    require(lab.resolve(strict=True) == lab, "Unexpected source lab")
    path = lab / "pennant-ready.db"
    initial = read_db(path)
    identity, money, hp, guns, cargo, role, records, town, journal, state, stamp = initial
    sea = state["redPennantV1"]
    battle = sea["battle"]
    tick = state["voyage"]["tick"]
    boat = state["voyage"]["boat"]
    require((money, hp, guns, cargo, role) == (1966, 150, 2, CARGO, "gunner") and
            not records and len(journal) == 3 and state["weather_model"] == 1 and "_pennant1" in stamp and
            boat["anchored"] and boat["cargo"] == 180 and len(state["passages"]["marks"]) == 2 and
            sea["key"] == identity[-1] + "_sea" == battle["id"] and sea["tick"] == battle["tick"] == tick and
            sea["start"] == battle["start"] < tick and sea["end"] == sea["result"] == battle["outcome"] == 0 and
            not battle["retreat"] and battle["offered"] == 0 and battle["enemy"]["hull"] == 85,
            "Use the original live encounter before any damage or decision")
    left, right = battle["player"]["slots"]
    require(left[0] == 1 and 60 <= left[1] < left[2] and right == [0, 0, 0] and sea["ready"] == 0 and
            check_ledger(town, journal, identity, hp, tick, sea["start"], 0, "pennant-ready") == (4, 0),
            "Expected one partially loaded solid round on the port side")
    return path, initial


def receipt_check(old, current, escape):
    identity, _, hp, _, _, _, _, town, journal, state, _ = current
    owner, ship, *_, passage = identity
    sea = state["redPennantV1"]
    orders = town["seaV1"]
    damage = town.get("hullV1", [])
    expected = [0, ESCAPE] if escape else [0, FIRE, FIRE, FIRE, FIRE, RELEASE]
    require([item["kind"] for item in orders] == expected and orders[:1] == old[7]["seaV1"] and
            journal[:3] == old[8] and len(journal) == 2 + len(orders) + len(damage) and
            journal[-1][2:] == ("sea-v1", orders[-1]["id"], sea["end"]) and
            len({row[3] for row in journal}) == len(journal), "Repeated or missing sea transaction")
    require({k: v for k, v in town.items() if k not in ("seaV1", "hullV1")} ==
            {k: v for k, v in old[7].items() if k != "seaV1"}, "Port, yard or original price history changed")
    hits = shots = 0
    remaining = 4
    last = old[9]["voyage"]["tick"]
    for player, seq, kind, key, at in journal[3:]:
        require(kind in ("sea-v1", "hull-v1") and player == owner and last <= at <= sea["end"],
                "Unrelated posting or incorrect order time")
        if kind == "hull-v1":
            entry = damage[hits]
            require(entry["kind"] == "broadside" and entry["hullBefore"] == 150 - hits * 12 and
                    entry["hullAfter"] == 138 - hits * 12 and entry["recoveredFrom"] is None,
                    "Unexpected loss or repair instead of gun damage")
            hits += 1
        else:
            entry = orders[shots + 1]
            spent = int(entry["kind"] == FIRE)
            if spent:
                require(at > last, "Repeated or pre-checkpoint shot")
                last = at
            shots += spent
            remaining -= spent
            require(entry["battle"] == sea["key"] and entry["before"] == entry["after"] == 1966 and
                    entry["fee"] == 0 and entry["installed"] == 2 and
                    (entry["spentSolid"], entry["spentChain"], entry["spentGrape"]) == (spent, 0, 0) and
                    (entry["solid"], entry["chain"], entry["grape"]) == (remaining, 2, 2),
                    "Shot, payment, reserved round or refund mismatch")
        require((entry["owner"], entry["ship"], entry["type"], entry["passage"], entry["number"],
                 entry["through"], entry["sequence"], entry["revision"], entry["id"], entry["tick"]) ==
                (owner, ship, "sloop", passage, 1, 1, seq, seq + (at + 20000) // 60000, key, at) and
                entry["cargoBefore"] == entry["cargoAfter"] == CARGO, "Wrong receipt link or cargo transfer")
    require(hits <= 4 and hp == 150 - hits * 12 and shots == (0 if escape else 4), "Hull or volley mismatch")
    return last, hits, remaining


def timing(phase, log, source, sea, last):
    lines = [line.split("[Peace] ", 1)[1].split() for line in log.splitlines() if "[Peace] " in line]
    require(len(lines) == 1 and "[Voyage] DONE " + phase in log and "[Voyage] FAIL" not in log,
            "Missing unique probe evidence")
    click = [line.split("[Voyage] click ", 1)[1].split()[0] for line in log.splitlines()
             if "[Voyage] click Sea" in line]
    message, *values = lines[0]
    end = sea["end"]
    if phase == "peace-escape":
        start, accepted, sample, clear, mm, sight, visible, observed = map(int, values)
        require(message == "run" and click == ["SeaRetreat"] and start == source["start"] and
                source["tick"] <= accepted <= sample < end <= observed <= sea["tick"] and
                0 < end - start <= 6000 and 0 <= clear < 250 and visible in (0, 1) and mm > 0 and sight > 0,
                "No confirmed retreat or conflicting pursuit clocks")
        # The render loop can skip physics ticks. The last sample and the SQL result bracket the end.
        lost = clear > 0 and clear + end - sample == 250 and (not visible or mm >= 300000)
        require(lost or end - start == 6000, "Early escape without five uninterrupted seconds clear")
        reason = "range" if visible else "lost sight"
        if end - start == 6000:
            reason = "6000-tick limit" + (" coincident with " + reason if lost else "")
        print("Pursuit", reason, "elapsed", end-start, "last active tick", sample, "clear ticks", clear,
              "distance m", mm/1000, "visibility m", sight/1000, flush=True)
    else:
        struck, sample, left, commands, observed = map(int, values)
        manual = phase == "peace-release"
        require(message == "terms" and click == ["SeaFire", "SeaSolid"] * 3 + ["SeaFire"] +
                (["SeaRelease"] if manual else []) and commands == int(manual) and
                last == struck <= sample < end <= observed <= sea["tick"] and
                sample + left == struck + 250 and (end < struck + 250 if manual else end == struck + 250),
                "Wrong release input, deadline or volley")
        print("Passage", "button" if manual else "no answer", "elapsed since colours struck", end-struck, flush=True)


def inspect(path, phase, initial, log):
    current = read_db(path)
    identity, wallet, hp, guns, cargo, role, notes, _, _, state, stamp = current
    source = initial[9]["redPennantV1"]
    sea = state["redPennantV1"]
    boat = state["voyage"]["boat"]
    escape = phase == "peace-escape"
    require(identity == initial[0] and (wallet, guns, cargo, role) == (1966, 2, CARGO, "gunner") and
            stamp != initial[10] and "_pennant1" in stamp and state["passages"] == initial[9]["passages"] and
            sea["start"] == source["start"] and sea["key"] == source["key"] and
            source["tick"] < sea["end"] <= sea["tick"] == state["voyage"]["tick"] and
            sea["result"] == (5 if escape else 4) and sea["prize"] == sea["given"] == sea["ready"] == 0 and
            sea["battle"] is None and sea["other"] is None and len(notes) == 1 and
            notes[0]["text"] == ("摆脱红旗船的追逐。" if escape else "放过了红旗船。"),
            "Unexpected owner, encounter, award, payment or crew history")
    prior = initial[9]["voyage"]["boat"]
    require(boat["cargo"] == 180 and not boat["grounded"] and boat["anchored"] != escape and
            (boat["x"] > prior["x"] + 30 and boat["sail"] > .98 if escape else
             (boat["x"], boat["z"]) == (prior["x"], prior["z"])), "Unexpected movement or changed cargo mass")
    last, hits, remaining = receipt_check(initial, current, escape)
    timing(phase, log, source, sea, last)
    print(phase, "end", sea["end"], "saved", sea["tick"], "hull", hp, "hits", hits, "ammo", (remaining, 2, 2),
          "wallet", wallet, "cargo", cargo, flush=True)


def replay(root, fixture, check_only=False):
    root = guarded(root)
    fixture = guarded(fixture)
    lab = root / "TestPlayer/lab"
    require(not root.is_relative_to(fixture) and not fixture.is_relative_to(root) and
            lab.resolve(strict=True) == lab and all((root / "game/Assets" / probe).is_file()
            for probe in ("PeaceProbe.cs", "PennantProbe.cs", "PennantAfterProbe.cs", "DeliveryProbe.cs")),
            "Use two separate marked encounter builds")
    if not check_only:
        require((root / "TestPlayer/WhalesIslandReef.exe").is_file() and
                all(p.name == "test.marker" for p in lab.iterdir()) and
                all(not (root / (p + ".log")).exists() for p in PHASES), "Use a fresh test player")
    src, initial = ready(fixture)
    original = digest(src)
    db = lab / "save.db"
    for phase in PHASES:
        checkpoint = lab / (phase + ".db")
        if not check_only:
            exclusive_copy(src, db)
            run(root, phase, 1920 if phase == "peace-release" else 1280)
            closed(db)
            if phase == PHASES[-1]:
                exclusive_copy(db, checkpoint)
            else:
                require(not checkpoint.exists() and not checkpoint.is_symlink(), "Existing branch")
                db.rename(checkpoint)
                backups = lab / "Backups"
                if backups.exists():
                    require(backups.resolve() == backups and backups.is_dir(), "Unexpected backup folder")
                    backups.rename(lab / (phase + "-copies"))
        log = root / (phase + ".log")
        inspect(checkpoint, phase, initial, log.read_text(encoding="utf-8", errors="replace"))
        require(digest(src) == original, "Original encounter checkpoint changed")
    require(digest(db) == digest(checkpoint), "Final save does not match its branch")
    print("Original half-load unchanged", original, flush=True)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("root", type=Path)
    parser.add_argument("--fixtures", type=Path, required=True, help="Marked --encounter root")
    parser.add_argument("--check-only", action="store_true", help="Audit saved branches without starting a player")
    args = parser.parse_args()
    replay(args.root, args.fixtures, args.check_only)
