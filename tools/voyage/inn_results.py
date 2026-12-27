"""Check a real public service point in an isolated Windows player. No save or clock edits."""
import json
from pathlib import Path
import shutil
import sqlite3
import subprocess

from run_skiff import guarded
from play_with_crew import child_environment


def replay(root):
    root=guarded(root)
    folder=root/"TestPlayer"
    db=folder/"lab/save.db"
    if db.exists() or not (root/"game/Assets/InnProbe.cs").is_file():
        raise ValueError("Use an empty tavern test build")
    identity=None
    for stage in ("inn-enter","inn-return"):
        log=root/(stage+".log")
        width=1920 if identity else 1280
        job=subprocess.run([folder/"WhalesIslandReef.exe","-batchmode","-force-d3d11","-screen-fullscreen","0",
                           "-screen-width",str(width),"-screen-height",str(width*9//16),"-logFile",log],
                           env=dict(child_environment(),WIR_STAGE=stage),cwd=folder,timeout=150,
                           creationflags=subprocess.CREATE_NO_WINDOW)
        text=log.read_text(encoding="utf8",errors="replace")
        if job.returncode or "[Voyage] DONE "+stage not in text or "[Voyage] FAIL" in text:
            raise RuntimeError(f"{stage} exited {job.returncode}. Inspect {log}")
        con=sqlite3.connect(db.as_uri()+"?mode=ro",uri=True)
        try:
            if con.execute("PRAGMA integrity_check").fetchall()!=[("ok",)] or con.execute("PRAGMA foreign_key_check").fetchall():
                raise ValueError("Invalid state")
            ((captain,money),)=con.execute("SELECT id,money FROM players")
            ((boat,crew,pose,stocks),)=con.execute("SELECT id,crew_json,state_json,supplies_json FROM ships")
            roster=con.execute("SELECT id,name FROM crew_agents ORDER BY id").fetchall()
            state=json.loads(pose)
            tick=state["voyage"]["tick"]
            if (len(roster)!=2 or [c[1] for c in roster].count("Mateo")!=1 or
                    sorted(json.loads(crew))!=[c[0] for c in roster] or money!=500 or
                    state["watch"]["tick"]!=tick or state["survival"]["tick"]!=tick or
                    state["voyage"]["mode"]!="shore" or con.execute("SELECT count(*) FROM asset_postings").fetchone()[0]):
                raise ValueError("Roster, watch, purse or clock changed unexpectedly")
            actor=(captain,boat,roster)
            if identity and (actor!=identity or json.loads(stocks)["water"]!=17):
                raise ValueError("Crew identity or drink consumption mismatch")
            identity=actor
            print(stage,text.count("[Voyage] PASS"),dict(roster=2,tick=tick,money=money,water=json.loads(stocks)["water"]),flush=True)
        finally:
            con.close()
        shutil.copyfile(db,db.parent/(stage+".db"))


if __name__=="__main__":
    import sys
    replay(Path(sys.argv[1]))
