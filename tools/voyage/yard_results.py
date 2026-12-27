"""Isolated shipyard UI and comparison tests using an external, marked voyage player."""
from pathlib import Path
import json
import sqlite3
import subprocess
from play_with_crew import child_environment
from run_skiff import guarded


def replay(root):
    root=guarded(root)
    folder=root/"TestPlayer"
    db=folder/"lab/save.db"
    if db.exists() or not (root/"game/Assets/YardProbe.cs").is_file():
        raise ValueError("Use an empty yard test player")
    prior=None
    for mode in ("yard-first","yard-reload"):
        width=1280 if prior is None else 1920
        log=root/(mode+".log")
        job=subprocess.run([folder/"WhalesIslandReef.exe","-batchmode","-force-d3d11","-screen-fullscreen","0",
                            "-screen-width",str(width),"-screen-height",str(width*9//16),"-logFile",log],
                           cwd=folder,env=dict(child_environment(),WIR_STAGE=mode),timeout=150,
                           creationflags=subprocess.CREATE_NO_WINDOW)
        text=log.read_text(encoding="utf8",errors="replace")
        if job.returncode or "[Voyage] DONE "+mode not in text or "[Voyage] FAIL" in text or "\0" in text:
            raise RuntimeError(f"Failed {mode}, see {log}")
        con=sqlite3.connect(db.as_uri()+"?mode=ro",uri=True)
        try:
            ((wallet,),)=con.execute("SELECT money FROM players")
            ((cargo,),)=con.execute("SELECT cargo_json FROM ships")
            if (wallet!=361 or json.loads(cargo)!={"sugar":10} or
                    con.execute("SELECT kind FROM asset_postings").fetchall()!=[("trade-weather-v1",)] or
                    con.execute("PRAGMA integrity_check").fetchall()!=[("ok",)] or
                    con.execute("PRAGMA foreign_key_check").fetchall()):
                raise ValueError("Money, inventory or ledger changed")
        finally:
            con.close()
        if prior is not None and prior!=db.read_bytes():
            raise ValueError("Read-only comparison wrote to the database")
        prior=db.read_bytes()
        print(mode,text.count("[Voyage] PASS"),"checks, one sugar order, 361 silver",flush=True)


if __name__=="__main__":
    import sys
    replay(Path(sys.argv[1]))
