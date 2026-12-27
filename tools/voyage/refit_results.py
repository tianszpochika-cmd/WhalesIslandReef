"""Shipwright. Real counter input, fresh process per checkpoint and an optional independent sloop branch."""
import argparse
from contextlib import closing
import json
from pathlib import Path
import shutil
import sqlite3

from delivery_results import run
from run_islands import GAME
from run_skiff import guarded


def inspect(path,phase):
    fishing=phase in ("refit-pump","refit-breach","refit-dry")
    with closing(sqlite3.connect(path.as_uri()+"?mode=ro",uri=True)) as db:
        if db.execute("PRAGMA integrity_check").fetchall()!=[("ok",)] or db.execute("PRAGMA foreign_key_check").fetchall():
            raise ValueError("Damaged shipwright test database")
        ((player,name,silver),)=db.execute("SELECT id,name,money FROM players")
        ((ship,kind,hp,goods,hands,installed,text),)=db.execute(
            "SELECT id,ship_type_id,hull,cargo_json,crew_json,upgrades_json,state_json FROM ships")
        ((town,),)=db.execute("SELECT town_json FROM market_state")
        entries=[r[0] for r in db.execute("SELECT kind FROM asset_postings ORDER BY sequence")]
        if db.execute("SELECT ship_id,item_id,units,delta FROM trade_receipts").fetchall()!=[(ship,"sugar",10,-139)]:
            raise ValueError("Unexpected purchase")
    active={k:v for k,v in json.loads(installed).items() if v}
    data=json.loads(text)
    pose=data["voyage"]
    orders=json.loads(town).get("refitV1",[])
    if (len(json.loads(hands))!=1 or json.loads(goods)!={"sugar":10} or pose["boat"]["cargo"]!=180
            or pose["tick"]!=pose["boat"]["lastTick"] or pose["tick"]!=data["watch"]["tick"]
            or pose["tick"]!=data["survival"]["tick"] or pose["seed"]!=68):
        raise ValueError("Unexpected cargo, roster or clock")
    if fishing:
        hurt=phase!="refit-pump"
        expected=["refit-v1","trade-weather-v1"]+(["hull-v1"] if hurt else [])
        specs=[(0,1,36,500,464)]
        if (kind!="small_fishing" or name!="船匠" or hp!=(0 if hurt else 60) or silver!=325
                or active!={"hull":1} or pose["mode"]!="helm"):
            raise ValueError("Fishing account changed")
        if hurt:
            leak=data["hullConditionV1"]
            if (not leak["patched"] or leak["sunk"] or leak["job"]!=0 or
                    (leak["water"]>0)!=(phase=="refit-breach") or leak["water"]!=data["flooding"]):
                raise ValueError("Wrong bilge result")
    else:
        initial=phase=="origin"
        racks=phase=="refit-racks"
        specs=[] if initial else [(0,3,360,2086,1726)]
        if not (initial or racks):
            specs.extend([(3,0,0,1726,1726),(0,2,360,1726,1366)])
        expected=["trade-weather-v1","shipyard-v1"]+["refit-v1"]*len(specs)
        if (name!="蓝湾" or kind!="sloop" or hp!=150 or silver!=(2086 if initial else 1726 if racks else 1366)
                or active!=({} if initial else {"cargoRacks":1} if racks else {"sail":1})
                or pose["mode"]!=("shore" if racks else "helm") or pose["boat"]["shipTypeId"]!="sloop"
                or pose["boat"]["anchored"]!=(phase!="refit-launch")):
            raise ValueError("Unexpected sloop fixture or refit")
    actual=[(o["before"],o["after"],o["charge"],o["funds"],o["balance"]) for o in orders]
    if actual!=specs or entries!=expected or any(o["ship"]!=ship or o["owner"]!=player for o in orders):
        raise ValueError("Refit history mismatch")
    print(phase,"tick",pose["tick"],"hull",hp,"money",silver,"active",active,"orders",actual,flush=True)
    return player,ship,hands


def group(root,names,identity=None):
    lab=root/"TestPlayer/lab"
    for name in names:
        phase="refit-"+name
        run(root,phase,1920 if name in ("breach","racks") else 1280)
        actual=inspect(lab/"save.db",phase)
        if identity is not None and actual!=identity:
            raise ValueError("Identity changed after refit")
        identity=actual
        shutil.copyfile(lab/"save.db",lab/(phase+".db"))
    if not any((lab/"Backups").glob("*.db")):
        raise ValueError("Missing recovery copy")


def replay(root,fixture=None):
    root=guarded(root)
    lab=root/"TestPlayer/lab"
    if (lab.resolve()!=lab or not (root/"game/Assets/WorkshopProbe.cs").is_file() or
            any(p.name!="test.marker" for p in lab.iterdir())):
        raise ValueError("Use an empty, isolated workshop player")
    group(root,("pump","breach","dry"))
    if fixture:
        large(root,fixture)


def large(root,source):
    root=guarded(root)
    src=source.resolve(strict=True)
    origin=src/"TestPlayer/lab/delivery-pay.db"
    if (src.is_relative_to(GAME.parent) or src.is_relative_to(Path.home()/"AppData/LocalLow")
            or not (src/".voyage-lab").is_file() or not (origin.parent/"test.marker").is_file()
            or origin.resolve(strict=True).parent!=origin.parent or any(
                Path(str(origin)+s).exists() for s in ("-shm","-journal","-wal"))):
        raise ValueError("Use only a closed --delivery test output")
    start=origin.read_bytes()
    key=inspect(origin,"origin")
    lab=root/"TestPlayer/lab"
    target=lab/"save.db"
    if lab.resolve()!=lab or target.is_symlink() or not (root/"game/Assets/WorkshopProbe.cs").is_file():
        raise ValueError("Unexpected working folder")
    if target.exists():
        if target.read_bytes()!=(lab/"refit-dry.db").read_bytes():
            raise ValueError("Only fork the pump checkpoint")
        target.rename(lab/"completed-pump.db")
        (lab/"Backups").rename(lab/"pump-copies")
    shutil.copyfile(origin,target)
    group(root,("racks","sail","launch"),key)
    if origin.read_bytes()!=start:
        raise ValueError("Original fixture changed")


if __name__=="__main__":
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument("root",type=Path)
    parser.add_argument("--fixtures",type=Path)
    parser.add_argument("--large-only",type=Path)
    args=parser.parse_args()
    if args.large_only:
        large(args.root,args.large_only)
    else:
        replay(args.root,args.fixtures)
