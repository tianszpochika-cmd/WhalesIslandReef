"""Single-captain tender. Each transition uses the actual keyboard and an independent Windows process."""
import argparse
import json
from pathlib import Path
import shutil
import sqlite3
import subprocess
import time

from run_islands import GAME, WEATHER, child_environment, route_profile

STAGES = ("skiff-launch", "skiff-land", "skiff-home", "skiff-stowed")


def inspect(lab, stage, port=None, offshore=False):
    identity=None
    if port:
        with sqlite3.connect((lab/"origin.db").as_uri()+"?mode=ro",uri=True) as prior:
            ((original, manifest,inventory,contents),)=prior.execute("SELECT id,crew_json,cargo_json,state_json FROM ships")
            ((captain,amount),)=prior.execute("SELECT id,money FROM players")
            identity=json.loads(contents)
            first=identity["voyage"]["boat"]
            postings=prior.execute("SELECT * FROM asset_postings ORDER BY sequence").fetchall()
    con = sqlite3.connect((lab/"save.db").resolve(strict=True).as_uri()+"?mode=ro",uri=True)
    try:
        if con.execute("PRAGMA integrity_check").fetchall()!=[("ok",)] or con.execute("PRAGMA foreign_key_check").fetchall():
            raise ValueError("Skiff save damaged")
        ((owner,money,where),)=con.execute("SELECT id,money,location_json FROM players")
        ((ship_id,crew,data),)=con.execute("SELECT id,crew_json,state_json FROM ships")
        state=json.loads(data)
        person=json.loads(where)
        pose=state["voyage"]
        boat=pose["boat"]
        tick=pose["tick"]
        if (len(json.loads(crew))!=1 or not boat["anchored"] or boat["helm"]!=0 or boat["lastTick"]!=tick
                or state["watch"]["tick"]!=tick or state["survival"]["tick"]!=tick):
            raise ValueError("Mother changed or mismatched clock")
        if identity is None:
            if (money!=500 or con.execute("SELECT count(*) FROM asset_postings").fetchone()[0]
                    or len(state["passages"]["marks"])!=1):
                raise ValueError("Unexpected changes to the voyage account")
            if offshore:
                if abs(boat["x"])<.66 or pose.get("berthId") or abs(boat["x"])>=12:
                    raise ValueError("Expected an anchored vessel clear of the berth")
                if stage!="skiff-launch":
                    with sqlite3.connect((lab/"skiff-launch.db").as_uri()+"?mode=ro",uri=True) as old:
                        base=json.loads(old.execute("SELECT state_json FROM ships").fetchone()[0])["voyage"]["boat"]
                    if any(boat[k]!=base[k] for k in ("x","z","heading","cargo")):
                        raise ValueError("Offshore mother moved")
            elif abs(boat["x"])>.001 or abs(boat["z"]-3.45)>.001:
                raise ValueError("Unexpected town mother or account")
        elif (ship_id!=original or crew!=manifest or owner!=captain or money!=amount
              or any(boat[k]!=first[k] for k in ("x","z","heading","cargo"))
              or con.execute("SELECT cargo_json FROM ships").fetchone()[0]!=inventory
              or postings!=con.execute("SELECT * FROM asset_postings ORDER BY sequence").fetchall()
              or state["passages"]!=identity["passages"]):
            raise ValueError("Leaving the mother changed its inventory, position, account or payroll")
        expected={"skiff-launch":"skiff", "skiff-land":"shore"}.get(stage,"deck")
        if pose["mode"]!=expected:
            raise ValueError("Wrong captain mode")
        if expected=="deck":
            if ("skiff" in pose or "skiffCheck" in pose or abs(pose["x"])>.001 or
                    abs(pose["z"]-.6)>.001 or abs(pose["y"]-.51)>.001):
                raise ValueError("Missing stow proof")
        else:
            craft=pose["skiff"]
            if (pose["version"]!=3 or craft["captain"]!=owner or craft["ship"]!=ship_id or craft["tick"]!=tick
                    or craft["motherX"]!=boat["x"] or craft["motherZ"]!=boat["z"] or
                    craft["site"]!=(port or "santa_margarita") or craft["side"]!=1):
                raise ValueError("Tender identity or tick changed")
            if expected=="shore":
                if (person["portId"]!=craft["site"] or craft["footX"]!=pose["x"] or craft["footZ"]!=pose["z"]
                        or craft["vx"]!=0 or craft["vz"]!=0):
                    raise ValueError("Wrong shore foot or loose boat")
            elif (person["type"]!="open_sea" or abs(person["x"]-craft["x"])>.001 or
                  abs(person["y"]-craft["z"])>.001 or pose["x"]!=0 or pose["y"]!=0 or pose["z"]!=0):
                raise ValueError("Captain attached to wrong vessel")
        return dict(mode=expected,tick=tick,cash=money,port=person["portId"],crew=1,
                    x=pose.get("skiff",boat)["x"],z=pose.get("skiff",boat)["z"])
    finally:
        con.close()


def guarded(root):
    root=Path(root).resolve(strict=True)
    folder=root/"TestPlayer"
    lab=folder/"lab"
    if (root.is_relative_to(GAME.parent) or root.is_relative_to(Path.home()/"AppData/LocalLow")
            or not (root/".voyage-lab").is_file() or not (lab/"test.marker").is_file()
            or not (root/"game/Assets/TenderProbe.cs").is_file() or (lab/"legacy.db").exists()
            or (lab/"save.db").resolve().parent!=lab.resolve() or not lab.resolve().is_relative_to(root)):
        raise ValueError("Isolated skiff replay required")
    return root


def run(root, stage, port=None, folder=None, offshore=False):
    root=guarded(root)
    folder=folder or root/"TestPlayer"
    lab=folder/"lab"
    file=lab/"save.db"
    if (stage not in (*STAGES,"skiff-retry") or not (lab/"test.marker").is_file()
            or file.resolve().parent!=lab or not lab.resolve().is_relative_to(root)
            or (lab/"legacy.db").exists() or file.exists()==(stage=="skiff-launch" and not port)):
        raise ValueError("Unexpected lab, stage or initial state")
    prefix="fault-" if folder.name=="StowFailure" and stage!="skiff-retry" else port+"-" if port else ""
    log=root/(("offshore-" if offshore else prefix)+stage+".log")
    width=1280 if stage in ("skiff-launch","skiff-home") else 1920
    command=[folder/"WhalesIslandReef.exe","-batchmode","-force-d3d11","-screen-fullscreen","0",
             "-screen-width",str(width),"-screen-height",str(width*9//16),"-logFile",log]
    profile = WEATHER
    if port:
        origin = lab / "origin.db"
        if origin.resolve(strict=True).parent != lab or port not in ("reef_islet", "cove_village"):
            raise ValueError("Invalid island tender origin")
        # Derive the rules from independently checked trade receipts, never from the wallet.
        profile = route_profile(origin, orders=1 if port == "reef_islet" else 3)
    env=dict(child_environment(),WIR_STAGE=stage,WIR_STORES="0",WIR_TENDER_PORT=port or "",
             WIR_ISLAND_TERMS=profile.source,WIR_OFFSHORE="1" if offshore else "0")
    with subprocess.Popen(command,cwd=folder,creationflags=subprocess.CREATE_NO_WINDOW,env=env) as job:
        try:
            if stage=="skiff-retry":
                until=time.monotonic()+125
                while (not (lab/"retry-ready").exists() and job.poll() is None and time.monotonic()<until):
                    time.sleep(.1)
                if (lab/"retry-ready").exists():
                    con=sqlite3.connect(file)
                    try:
                        prior=json.loads(con.execute("SELECT state_json FROM ships").fetchone()[0])
                        if prior["voyage"]["mode"]!="skiff" or not prior["voyage"]["skiff"]:
                            raise ValueError("Fault changed the rollback target")
                        con.execute("DROP TRIGGER deny_tender_stow")
                        con.commit()
                    finally:
                        con.close()
                    (lab/"retry-permitted").touch(exist_ok=False)
            code=job.wait(timeout=170)
        except BaseException:
            if job.poll() is None:
                job.kill()
                job.wait()
            raise
    trace=log.read_text(encoding="utf8",errors="replace")
    if code or "[Voyage] DONE "+stage not in trace or "[Voyage] FAIL" in trace:
        raise RuntimeError(f"{stage} exited {code}. Inspect {log}")
    info=inspect(lab,stage,port,offshore)
    if stage=="skiff-retry" and info["tick"]!=int((lab/"retry-ready").read_text()):
        raise ValueError("Retried at a different tick")
    shutil.copyfile(file,lab/(stage+".db"))
    print(log.stem,trace.count("[Voyage] PASS"),info,flush=True)


def replay(root, fixtures=None):
    root=guarded(root)
    lab=root/"TestPlayer/lab"
    for stage in STAGES:
        run(root,stage)
    if (lab/"skiff-home.db").read_bytes()!=(lab/"skiff-stowed.db").read_bytes():
        raise ValueError("Cold deck touched the stowed record")
    fault=root/"StowFailure"
    shutil.copytree(root/"TestPlayer",fault,ignore=shutil.ignore_patterns("lab","*_DoNotShip"))
    (fault/"lab").mkdir()
    (fault/"lab/test.marker").touch()
    shutil.copyfile(lab/"skiff-land.db",fault/"lab/save.db")
    con=sqlite3.connect(fault/"lab/save.db")
    try:
        con.execute("""CREATE TRIGGER deny_tender_stow BEFORE INSERT ON ships
                       WHEN instr(NEW.state_json,'"mode":"deck"')>0
                       BEGIN SELECT RAISE(ABORT,'stow write refused'); END""")
        con.commit()
    finally:
        con.close()
    run(root,"skiff-retry",folder=fault)
    run(root,"skiff-stowed",folder=fault)
    if (fault/"lab/skiff-retry.db").read_bytes()!=(fault/"lab/skiff-stowed.db").read_bytes():
        raise ValueError("Recovered record changed after relaunch")
    ocean=root/"Offshore"
    shutil.copytree(root/"TestPlayer",ocean,ignore=shutil.ignore_patterns("lab","*_DoNotShip"))
    (ocean/"lab").mkdir()
    (ocean/"lab/test.marker").touch()
    for stage in STAGES:
        run(root,stage,folder=ocean,offshore=True)
    if fixtures is None:
        return
    fixtures=Path(fixtures).resolve(strict=True)
    if (fixtures.is_relative_to(GAME.parent) or fixtures.is_relative_to(Path.home()/"AppData/LocalLow")
            or not (fixtures/".voyage-lab").is_file() or not (fixtures/"TestPlayer/lab/test.marker").is_file()):
        raise ValueError("Only run_islands fixtures")
    for port,source in (("reef_islet","island-out.db"),("cove_village","island-cove.db")):
        origin=fixtures/"TestPlayer/lab"/source
        if origin.resolve().parent!=fixtures/"TestPlayer/lab":
            raise ValueError("Unexpected origin")
        player=root/port
        shutil.copytree(root/"TestPlayer",player,ignore=shutil.ignore_patterns("lab","*_DoNotShip"))
        branch=player/"lab"
        branch.mkdir()
        (branch/"test.marker").touch()
        shutil.copyfile(origin,branch/"origin.db")
        shutil.copyfile(origin,branch/"save.db")
        for stage in STAGES:
            run(root,stage,port,player)


if __name__=="__main__":
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument("root",type=Path)
    parser.add_argument("--stage",choices=STAGES)
    parser.add_argument("--fixtures",type=Path)
    options=parser.parse_args()
    if options.stage:
        run(options.root,options.stage)
    else:
        replay(options.root,options.fixtures)
