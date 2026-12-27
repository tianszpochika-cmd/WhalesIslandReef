"""Exercise current and prior-world supply purchases using only marked, external game copies."""
import argparse
import json
from pathlib import Path
import shutil
import sqlite3
import subprocess

from run_islands import GAME, WEATHER, child_environment, read_profile, route_profile
from run_skiff import guarded


def verify(lab, stage, required=None):
    con=sqlite3.connect((lab/"save.db").as_uri()+"?mode=ro",uri=True)
    try:
        if con.execute("PRAGMA integrity_check").fetchall()!=[("ok",)] or con.execute("PRAGMA foreign_key_check").fetchall():
            raise ValueError("Damaged purchase")
        ((wallet,),)=con.execute("SELECT money FROM players")
        ((stores,serialized,cargo),)=con.execute("SELECT supplies_json,state_json,cargo_json FROM ships")
        state=json.loads(serialized)
        inventory=json.loads(stores)
        food=state["survival"]
        ((a,b),)=con.execute("SELECT town_json,village_json FROM market_state")
        bank=sum(h["cash"]+h["tax"] for h in map(json.loads,(a,b)))
        orders=con.execute("SELECT item_id,units,gross,tax,delta,order_id FROM trade_receipts WHERE side=3 ORDER BY revision").fetchall()
        posting=con.execute("SELECT source_id FROM asset_postings WHERE kind='provision-v1' ORDER BY sequence").fetchall()
        delivered=[entry for entry in food["history"] if entry[2] in (101,102)]
        if (food["version"]!=2 or food["tick"]!=state["voyage"]["tick"]
                or [x[5] for x in orders]!=[x[0] for x in posting] or [x[5] for x in orders]!=[x[1] for x in delivered]
                or [(101 if x[0]=="ship_water" else 102,x[1]) for x in orders]!=[(x[2],x[3]) for x in delivered]):
            raise ValueError("Supply posting, order or delivery mismatch")
        expected=[("ship_water",10,10,1,-11)]
        salary=0
        if stage in ("counter-buy","counter-reload"):
            if con.execute("SELECT count(*) FROM trade_receipts WHERE side!=3").fetchone()[0]:
                raise ValueError("Unexpected freight in a fresh supply test")
            expected.append(("ship_food",6,18,1,-19))
            target=(470,30,26,{})
        elif stage=="counter-village":
            expected=[("ship_water",5,10,1,-11)]
            rates=read_profile(con,3,required=required)
            target=(rates.cash(3)-11,29,22,{"herbs":6})
        elif stage in ("counter-pay","counter-paid"):
            rates=read_profile(con,4,required=required)
            before=rates.cash()-11
            bonus=(rates.profit-11-3)//5
            target=(before-3-bonus,30,21,{})
            paid=state["passages"]["marks"][2]["payment"]
            salary=paid["paid"]+paid["bonus"]
            if ((paid["paid"],paid["bonus"],paid["before"],paid["after"])!=(3,bonus,before,target[0])
                    or paid["profit"]!=rates.profit-11 or paid["choice"]!=1 or paid["through"]!=5):
                raise ValueError("Incorrect dividend after expenses")
        else:
            raise ValueError("Unknown supply test stage")
        if (target!=(wallet,inventory["water"],inventory["food"],json.loads(cargo)) or
                [x[:5] for x in orders]!=expected or bank+wallet+salary!=8300):
            raise ValueError((wallet,inventory,cargo,orders,bank,expected))
        return dict(silver=wallet,water=inventory["water"],food=inventory["food"],orders=len(orders),
                    paid=salary,total=bank+wallet+salary)
    finally:
        con.close()


def run(root, stage, folder):
    root=guarded(root)
    lab=folder/"lab"
    if (not (lab/"test.marker").is_file() or not (root/"game/Assets/CounterProbe.cs").is_file()
            or not lab.resolve().is_relative_to(root) or (lab/"save.db").resolve().parent!=lab or
            (lab/"legacy.db").exists() or (lab/"save.db").exists()==(stage=="counter-buy")):
        raise ValueError("Expected an isolated counter")
    rates=(WEATHER if stage in ("counter-buy","counter-reload") else
           route_profile(lab/"save.db",3 if stage=="counter-village" else 4))
    log=root/(stage+".log")
    width=1920 if stage in ("counter-reload","counter-pay") else 1280
    run=subprocess.run([folder/"WhalesIslandReef.exe","-batchmode","-force-d3d11",
                        "-screen-fullscreen","0","-screen-width",str(width),"-screen-height",str(width*9//16),
                        "-logFile",log],env=dict(child_environment(),WIR_STAGE=stage,WIR_ISLAND_TERMS=rates.source),cwd=folder,
                       creationflags=subprocess.CREATE_NO_WINDOW,timeout=160)
    text=log.read_text(encoding="utf8",errors="replace")
    if run.returncode or "[Voyage] DONE "+stage not in text or "[Voyage] FAIL" in text:
        raise RuntimeError(f"{stage} exited {run.returncode}. Inspect {log}")
    info=verify(lab,stage,rates.source)
    shutil.copyfile(lab/"save.db",lab/(stage+".db"))
    print(stage,text.count("[Voyage] PASS"),info,flush=True)


def check_tale(player, config=None):
    player=player.resolve(strict=True)
    root=guarded(player.parent)
    if player!=root/"TestPlayer" or not (player/"lab/save.db").is_file():
        raise ValueError("Use only the isolated return fixture")
    mode="counter-story" if config else "counter-silent"
    env=dict(child_environment(),WIR_STAGE=mode,WIR_ISLAND_TERMS=route_profile(player/"lab/save.db").source)
    if config:
        env.update(WIR_SESSION_JWT=config["token"],WIR_GATEWAY_URL=config["url"],
                   WIR_GATEWAY_EXPIRES_AT_MS=str(config["expiresAt"]), WIR_ALLOW_LOCAL_TALES="1")
    log=root/(mode+".log")
    db=player/"lab/save.db"
    prior=db.read_bytes()
    run=subprocess.run([player/"WhalesIslandReef.exe","-batchmode","-force-d3d11","-screen-fullscreen","0",
                        "-screen-width","1280","-screen-height","720","-logFile",log],cwd=player,
                       creationflags=subprocess.CREATE_NO_WINDOW,env=env,timeout=110)
    text=log.read_text(encoding="utf8",errors="replace")
    if config and config["token"] in text:
        raise RuntimeError("Do not publish a log which contains session data")
    if run.returncode or "[Voyage] DONE "+mode not in text or "[Voyage] FAIL" in text or db.read_bytes()!=prior:
        raise RuntimeError(f"{mode} failed. Inspect {log}")
    print(mode,text.count("[Voyage] PASS"),"unaltered",flush=True)


def replay(root, fixtures=None):
    root=guarded(root)
    for stage in ("counter-buy","counter-reload"):
        run(root,stage,root/"TestPlayer")
    if fixtures is None:
        return
    fixtures=Path(fixtures).resolve(strict=True)
    if (fixtures.is_relative_to(GAME.parent) or fixtures.is_relative_to(Path.home()/"AppData/LocalLow")
            or not (fixtures/".voyage-lab").is_file() or not (fixtures/"TestPlayer/lab/test.marker").is_file()):
        raise ValueError("Need a separate isolated --logbook output")
    for folder,file,stages in (("Profit","island-return.db",("counter-pay","counter-paid")),
                               ("Water","island-cove.db",("counter-village",))):
        init=fixtures/"TestPlayer/lab"/file
        if init.resolve().parent!=fixtures/"TestPlayer/lab":
            raise ValueError("Invalid source")
        player=root/folder
        shutil.copytree(root/"TestPlayer",player,ignore=shutil.ignore_patterns("lab","*_DoNotShip"))
        lab=player/"lab"
        lab.mkdir()
        (lab/"test.marker").touch()
        shutil.copyfile(init,lab/"save.db")
        for stage in stages:
            run(root,stage,player)


if __name__=="__main__":
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument("root",type=Path)
    parser.add_argument("--fixtures",type=Path)
    opts=parser.parse_args()
    replay(opts.root,opts.fixtures)
