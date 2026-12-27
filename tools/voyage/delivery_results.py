"""A07-13.4. Independent cold starts. The only funded save is built from a fresh, marked test fixture."""
import json
from pathlib import Path
from hashlib import sha256
import shutil
import sqlite3
import subprocess
from contextlib import closing

from play_with_crew import child_environment
from run_skiff import guarded


def completed_trace(text, mode):
    """The process may throw while the scene is dismantled after the success marker."""
    done = "[Voyage] DONE " + mode
    return (sum(line.strip() == done for line in text.splitlines()) == 1 and
            not any(error in text for error in ("[Voyage] FAIL", "Exception:", "Crash!!!", "\0")))


def run(root, mode, width=1280):
    root = guarded(root)
    folder = root / "TestPlayer"
    log = root / (mode + ".log")
    if not (root / "game/Assets/DeliveryProbe.cs").is_file() or log.exists():
        raise ValueError("Use a fresh instrumented player")
    job = subprocess.run([folder / "WhalesIslandReef.exe", "-batchmode", "-force-d3d11", "-screen-fullscreen", "0",
                          "-screen-width", str(width), "-screen-height", str(width * 9 // 16), "-logFile", log],
                         cwd=folder, env=dict(child_environment(), WIR_STAGE=mode), timeout=440,
                         creationflags=subprocess.CREATE_NO_WINDOW)
    text = log.read_text(encoding="utf8", errors="replace")
    if job.returncode or not completed_trace(text, mode):
        raise RuntimeError(f"Failed {mode}, see {log}")
    print(mode, text.count("[Voyage] PASS"), "checks", flush=True)


def inspect(file, before=None, location="helm"):
    with closing(sqlite3.connect(file.as_uri() + "?mode=ro", uri=True)) as db:
        ((owner, name, wallet),) = db.execute("SELECT id,name,money FROM players")
        ((ship, hull, hp, crew, cargo, state),) = db.execute(
            "SELECT id,ship_type_id,hull,crew_json,cargo_json,state_json FROM ships")
        postings = db.execute("SELECT kind FROM asset_postings ORDER BY sequence").fetchall()
        receipts = db.execute("SELECT ship_id,item_id,units FROM trade_receipts").fetchall()
        if (db.execute("PRAGMA integrity_check").fetchall() != [("ok",)] or
                db.execute("PRAGMA foreign_key_check").fetchall() or name != "蓝湾"):
            raise ValueError("Unexpected or invalid test save")
        if before is None:
            if (wallet != 500 or hull != "small_fishing" or postings or receipts or json.loads(cargo)
                    or db.execute("PRAGMA user_version").fetchone()[0] != 3):
                raise ValueError("Expected a new fishing boat")
            return owner, ship, crew
        ((market,),) = db.execute("SELECT town_json FROM market_state")
        if (before != (owner, ship, crew) or wallet != 2086 or hull != "sloop" or hp != 150
                or json.loads(cargo) != {"sugar": 10} or not json.loads(market).get("shipyardV1")
                or postings != [("trade-weather-v1",), ("shipyard-v1",)] or receipts != [(ship, "sugar", 10)]):
            raise ValueError("Incorrect transfer, cargo or posting")
        pose = json.loads(state)["voyage"]
        boat = pose["boat"]
        if boat["shipTypeId"] != "sloop" or boat["cargo"] != 180 or pose["mode"] != location:
            raise ValueError("Invalid helm snapshot")
        return pose


def replay(root):
    root = guarded(root)
    lab = root / "TestPlayer/lab"
    db = lab / "save.db"
    if lab.resolve() != lab or any(x.name != "test.marker" for x in lab.iterdir()):
        raise ValueError("Empty marked lab required")
    run(root, "delivery-starter")
    inspect(db)
    db.rename(lab / "delivery-starter.db")
    if (lab / "Backups").exists():
        (lab / "Backups").rename(lab / "starter-copies")
    run(root, "delivery-seed")
    seed = inspect(db)
    # Downgrade only a brand-new fixture copy. Never open an existing save for writing.
    db.rename(lab / "delivery-seed.db")
    shutil.copyfile(lab / "delivery-seed.db", db)
    with closing(sqlite3.connect(db)) as con:
        con.executescript("BEGIN; DROP TABLE asset_postings; DROP TABLE trade_receipts; DROP TABLE market_state;"
                          "PRAGMA user_version=2; UPDATE players SET money=5000; COMMIT;")
    shutil.copyfile(db, lab / "funded-v2.db")
    tick = -1
    for stage in ["delivery-pay", "delivery-launch", "delivery-sea"]:
        run(root, stage, 1920 if stage == "delivery-sea" else 1280)
        pose = inspect(db, seed)
        if (pose["tick"] <= tick or pose["boat"]["anchored"] != (stage == "delivery-pay")
                or (stage != "delivery-pay" and pose["boat"]["x"] < 32)):
            raise ValueError("Incorrect sailing or cold start")
        tick = pose["tick"]
        shutil.copyfile(db, lab / (stage + ".db"))
        print(stage, "tick", tick, "balance 2086, cargo 180 kg, one yard posting", flush=True)
    for file in (lab / "Backups").glob("*.db"):
        with closing(sqlite3.connect(file.as_uri() + "?mode=ro", uri=True)) as con:
            if (con.execute("SELECT money FROM players").fetchall() == [(4861,)] and
                    con.execute("SELECT ship_type_id FROM ships").fetchall() == [("small_fishing",)] and
                    con.execute("PRAGMA integrity_check").fetchall() == [("ok",)]):
                print("Verified pre-delivery backup", flush=True)
                return
    raise ValueError("Missing pre-delivery recovery copy")



def voyage(root):
    root = guarded(root)
    lab = root / "TestPlayer/lab"
    db = lab / "save.db"
    seed = inspect(lab / "delivery-seed.db")
    if (db.read_bytes() != (lab / "delivery-sea.db").read_bytes()
            or (lab / "closed-sea.db").exists() or (lab / "ocean-copies").exists()):
        raise ValueError("Only branch the completed delivery test once")
    # Fork the departure at the helm. Preserve the completed sea branch and its recovery files.
    db.rename(lab / "closed-sea.db")
    (lab / "Backups").rename(lab / "ocean-copies")
    shutil.copyfile(lab / "delivery-pay.db", db)
    tick = inspect(db, seed)["tick"]
    for stage, island in (("delivery-reef", "reef_islet"), ("delivery-village", "cove_village"),
                          ("delivery-home", "santa_margarita")):
        run(root, stage)
        pose = inspect(db, seed, "shore")
        if (pose["tick"] <= tick or not pose["boat"]["anchored"] or
                pose.get("shoreId", "santa_margarita") != island or pose.get("berthId", "santa_margarita") != island):
            raise ValueError("Invalid landing or manifest at " + island)
        tick = pose["tick"]
        shutil.copyfile(db, lab / (stage + ".db"))
        print(stage, island, "tick", tick, "balance 2086, cargo 180 kg, ashore", flush=True)
    run(root, "delivery-turn")
    turn = inspect(db, seed)
    if turn["tick"]<=tick or turn["boat"]["anchored"] or turn["boat"]["x"]<32:
        raise ValueError("Expected an unanchored turn off the pier")
    shutil.copyfile(db, lab / "delivery-turn.db")



def earned(root, source):
    """Replay the approved ten-voyage and historical eleven-voyage exchanges on copies only."""
    root = guarded(root)
    source = source.resolve(strict=True)
    lab = root / "TestPlayer/lab"
    target = lab / "save.db"
    if (source.is_relative_to(Path.home()/"AppData/LocalLow") or source.name != "before.db"
            or not (source.parent/"checks.json").is_file() or source.is_relative_to(root)
            or any(Path(str(source)+s).exists() for s in ("-wal","-journal","-shm"))):
        raise ValueError("Expected a closed earned trading fixture")
    digest = sha256(source.read_bytes()).hexdigest()
    signed = json.loads((source.parent/"checks.json").read_text(encoding="utf-8-sig"))["before.db"]
    if digest != signed["sha256"]:
        raise ValueError("Saved purchase checkpoint does not match checks.json")
    profiles = {
        1243860: ("delivery-warrant", 2795, 17, 188, 198, 10, 16, 105, 67),
        1367652: ("delivery-earned", 2862, 84, 208, 219, 11, 18, 190, 0),
    }
    with closing(sqlite3.connect(source.as_uri()+"?mode=ro", uri=True)) as con:
        ((owner, captain, silver),) = con.execute("SELECT id,name,money FROM players")
        ((registry, crew),) = con.execute("SELECT id,crew_json FROM ships WHERE ship_type_id='small_fishing' AND hull=60")
        opening = json.loads(con.execute("SELECT opening_json FROM market_state").fetchone()[0])
        orders = con.execute("SELECT * FROM trade_receipts ORDER BY revision").fetchall()
        earlier = con.execute("SELECT * FROM asset_postings ORDER BY sequence").fetchall()
        state = json.loads(con.execute("SELECT state_json FROM ships").fetchone()[0])
        tick = state["voyage"]["tick"]
        if tick not in profiles:
            raise ValueError("Unexpected route time")
        label, prior, balance, receipts, postings, paid, supplies, weather, policy = profiles[tick]
        if (captain!="试航" or silver!=prior or opening["money"]!=500 or len(orders)!=receipts or len(earlier)!=postings
                or len(state["passages"]["marks"])!=2*paid+1
                or sum(row[2]=="payroll-v1" for row in earlier)!=paid
                or sum(row[2]=="provision-v1" for row in earlier)!=supplies
                or sum(row[2]=="trade-weather-v1" for row in earlier)!=weather
                or sum(row[2]=="trade-warrant-v1" for row in earlier)!=policy):
            raise ValueError("Unexpected earned fixture")
    if target.exists():
        if not (lab / "delivery-turn.db").is_file() or target.read_bytes() != (lab / "delivery-turn.db").read_bytes():
            raise ValueError("Only fork a completed, isolated replay")
        target.rename(lab / "closed-return.db")
        # A return with no new schema or asset transaction may create no further backups.
        if (lab / "Backups").exists():
            (lab / "Backups").rename(lab / "return-copies")
    if target.exists() or target.resolve().parent != lab or target.is_symlink():
        raise ValueError("A fresh lab is required")
    shutil.copyfile(source, target)
    for phase in (label, label + "-reload"):
        run(root, phase, 1920 if phase == label else 1280)
        with closing(sqlite3.connect(target.as_uri()+"?mode=ro", uri=True)) as con:
            all_entries = con.execute("SELECT * FROM asset_postings ORDER BY sequence").fetchall()
            if (con.execute("PRAGMA integrity_check").fetchall()!=[("ok",)] or
                    con.execute("PRAGMA foreign_key_check").fetchall() or
                    con.execute("SELECT id,money FROM players").fetchall()!=[(owner,balance)] or
                    con.execute("SELECT id,crew_json,ship_type_id,hull FROM ships").fetchall()!=[(registry,crew,"sloop",150)] or
                    con.execute("SELECT * FROM trade_receipts ORDER BY revision").fetchall()!=orders or
                    all_entries[:-1]!=earlier or all_entries[-1][2]!="shipyard-v1"):
                raise ValueError("Unexpected earned exchange or rewritten history")
        shutil.copyfile(target, lab / (phase + ".db"))
        if sha256(source.read_bytes()).hexdigest() != digest:
            raise RuntimeError("Source ledger modified")
        print(phase, f"{paid} payrolls, {weather+policy} trades retained, {prior} - 2778 = {balance}", flush=True)


if __name__ == "__main__":
    import sys
    replay(Path(sys.argv[1]))
    voyage(Path(sys.argv[1]))
    if len(sys.argv)>2:
        earned(Path(sys.argv[1]), Path(sys.argv[2]))
