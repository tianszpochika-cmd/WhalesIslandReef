"""A07-13.5: launch real gale collision and two independent continuations on an external test player."""
import argparse
from contextlib import closing
from pathlib import Path
import json
import shutil
import sqlite3

from delivery_results import run
from run_skiff import guarded


def verify(file, phase):
    with closing(sqlite3.connect(file.as_uri()+"?mode=ro", uri=True)) as db:
        if db.execute("PRAGMA integrity_check").fetchall()!=[("ok",)] or db.execute("PRAGMA foreign_key_check").fetchall():
            raise ValueError("Damaged SQLite checkpoint")
        ((owner,name,cash),)=db.execute("SELECT id,name,money FROM players")
        ((ship,hull,items,crew,raw),)=db.execute("SELECT id,hull,cargo_json,crew_json,state_json FROM ships")
        entries=[entry for entry, in db.execute("SELECT kind FROM asset_postings ORDER BY sequence")]
        ((source,units,delta),)=db.execute("SELECT item_id,units,delta FROM trade_receipts")
        state=json.loads(raw)
        voyage=state["voyage"]
        damage=state.get("hullConditionV1")
        tick=voyage["tick"]
        goods=json.loads(items)
        if (cash!=361 or name!="舱底" or len(json.loads(crew))!=1 or (source,units,delta)!=("sugar",10,-139)
                or not entries or entries[0]!="trade-weather-v1" or any(k!="hull-v1" for k in entries[1:])
                or state["survival"]["tick"]!=tick or state["watch"]["tick"]!=tick or
                voyage["boat"]["lastTick"]!=tick or voyage["mode"]!="helm"):
            raise ValueError("Unexpected trades, roster, helm or clock")
        empty=phase in ("damage-sink","damage-tow")
        if goods!=({} if empty else {"sugar":10}) or voyage["boat"]["cargo"]!=(0 if empty else 180):
            raise ValueError("Missing or duplicate goods")
        if phase=="damage-seed":
            if damage is not None or hull!=60 or len(entries)!=1:
                raise ValueError("Damage without impact")
        elif (not damage or damage["tick"]!=tick or damage["count"]!=len(entries)-1 or hull!=0
              or damage["speed"]<3500 or damage["sunk"]!=(phase=="damage-sink")
              or damage["patched"]!=(phase not in ("damage-sink","damage-patch"))
              or damage["water"]!=state["flooding"] or (damage["water"]>0)!=(phase in ("damage-patch","damage-sink"))
              or (damage["job"]!=0)!=(phase=="damage-patch") or bool(damage["lots"])!=empty):
            raise ValueError("Invalid damage or cargo recovery snapshot")
        print(phase,tick,"hp",hull,"water",state["flooding"],"goods",goods,"hull entries",len(entries)-1,flush=True)
        return owner,ship,crew


def replay(root):
    root=guarded(root)
    lab=root/"TestPlayer/lab"
    db=lab/"save.db"
    if (lab.resolve()!=lab or not (root/"game/Assets/HullProbe.cs").is_file() or
            any(p.name!="test.marker" for p in lab.iterdir())):
        raise ValueError("Need an empty, marked hull test lab")
    origin=None
    for name in ("seed","patch","seal","sink","tow","salvage","finish"):
        if name=="sink":
            if db.read_bytes()!=(lab/"damage-seal.db").read_bytes():
                raise ValueError("Changed branch")
            db.rename(lab/"closed-seal.db")
            if (lab/"Backups").exists():
                (lab/"Backups").rename(lab/"sealed-copies")
            shutil.copyfile(lab/"damage-seed.db",db)
        phase="damage-"+name
        run(root,phase,1920 if name in ("seal","tow") else 1280)
        identity=verify(db,phase)
        if origin is not None and identity!=origin:
            raise ValueError("Ship, owner or crew changed")
        origin=identity
        shutil.copyfile(db,lab/(phase+".db"))
    if (lab/"damage-finish.db").read_bytes()!=(lab/"damage-salvage.db").read_bytes():
        raise ValueError("Recovery repeated on cold start")
    if not any((lab/"Backups").glob("*.db")) or not any((lab/"sealed-copies").glob("*.db")):
        raise ValueError("Missing recovery copies")



def large(root, fixture):
    """Resume a verified synthetic sloop at the pier. Never open a player save as a test fixture."""
    from run_islands import GAME
    root=guarded(root)
    fixture=fixture.resolve(strict=True)
    if (fixture.is_relative_to(GAME.parent) or fixture.is_relative_to(Path.home()/"AppData/LocalLow") or
            not (fixture/".voyage-lab").is_file() or not (fixture/"TestPlayer/lab/test.marker").is_file()):
        raise ValueError("Expected a marked delivery replay")
    origin=fixture/"TestPlayer/lab/delivery-pay.db"
    if origin.resolve(strict=True).parent!=fixture/"TestPlayer/lab" or any(
            Path(str(origin)+ext).exists() for ext in ("-wal","-shm","-journal")):
        raise ValueError("Expected a closed helm snapshot")
    def check(path, damaged):
        with closing(sqlite3.connect(path.as_uri()+"?mode=ro",uri=True)) as db:
            ((who,name,money),)=db.execute("SELECT id,name,money FROM players")
            ((ship,hull,cargo,crew,raw),)=db.execute("SELECT id,hull,cargo_json,crew_json,state_json FROM ships WHERE ship_type_id='sloop'")
            state=json.loads(raw)
            voyage=state["voyage"]
            journal=db.execute("SELECT kind FROM asset_postings ORDER BY sequence").fetchall()
            expected=[("trade-weather-v1",),("shipyard-v1",)]+([("hull-v1",)] if damaged else [])
            if (name!="蓝湾" or money!=2086 or json.loads(cargo)!={"sugar":10} or journal!=expected
                    or voyage["mode"]!="helm" or voyage["seed"]!=68 or voyage["boat"]["cargo"]!=180
                    or not (0<hull<150 if damaged else hull==150 and voyage["tick"]<32700)
                    or ("hullConditionV1" in state)!=damaged or db.execute("PRAGMA foreign_key_check").fetchall()
                    or db.execute("PRAGMA integrity_check").fetchall()!=[("ok",)]):
                raise ValueError("Wrong large hull, account, orders or location")
            return who,ship,crew
    original=origin.read_bytes()
    identity=check(origin,False)
    lab=root/"TestPlayer/lab"
    target=lab/"save.db"
    if lab.resolve()!=lab or target.resolve().parent!=lab or target.is_symlink():
        raise ValueError("External test folder only")
    if target.exists():
        if target.read_bytes()!=(lab/"damage-finish.db").read_bytes():
            raise ValueError("A completed fishing run or empty player is required")
        target.rename(lab/"closed-recovery.db")
        if (lab/"Backups").exists():
            (lab/"Backups").rename(lab/"recovered-copies")
    shutil.copyfile(origin,target)
    for phase in ("damage-large","damage-large-reload"):
        run(root,phase,1920 if phase.endswith("reload") else 1280)
        if identity!=check(target,True) or origin.read_bytes()!=original:
            raise ValueError("Roster, registration or source changed")
        shutil.copyfile(target,lab/(phase+".db"))
    print("Sloop weather impact verified across reload",flush=True)

if __name__=="__main__":
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument("root",type=Path)
    parser.add_argument("--large-only",type=Path,help="Completed --delivery build to load without modifying the source")
    args=parser.parse_args()
    if args.large_only:
        large(args.root,args.large_only)
    else:
        replay(args.root)
