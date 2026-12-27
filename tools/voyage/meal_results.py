"""Three-process meal-summary player check. Only test-generated data, never live player paths."""
from pathlib import Path
import json
import shutil
import sqlite3
import subprocess
from play_with_crew import child_environment
from run_skiff import guarded
from run_player import GAME


def replay(root, fixtures):
    root=guarded(root)
    folder=root/"TestPlayer"
    lab=folder/"lab"
    db=lab/"save.db"
    source=Path(fixtures).resolve(strict=True)
    if (source.is_relative_to(GAME.parent) or source.is_relative_to(Path.home()/"AppData/LocalLow") or
            not (source/".voyage-lab").is_file() or not (source/"TestPlayer/lab/test.marker").is_file() or
            db.exists() or not (root/"game/Assets/MealProbe.cs").exists()):
        raise ValueError("Independent stores build and isolated island sample required")
    other=source/"TestPlayer/lab/island-return.db"
    if other.resolve(strict=True).parent!=source/"TestPlayer/lab":
        raise ValueError("Unexpected archive")
    for name,width in (("meals-first",1280),("meals-start",1280),("meals-reload",1920)):
        if name=="meals-start":
            db.rename(lab/"meals-first.db")
            shutil.copyfile(other,db)
        log=root/(name+".log")
        result=subprocess.run([folder/"WhalesIslandReef.exe","-batchmode","-force-d3d11","-screen-fullscreen","0",
            "-screen-width",str(width),"-screen-height",str(width*9//16),"-logFile",log],
            cwd=folder,env=dict(child_environment(),WIR_STAGE=name),timeout=180,creationflags=subprocess.CREATE_NO_WINDOW)
        text=log.read_text(encoding="utf-8",errors="replace")
        if result.returncode or "[Voyage] DONE "+name not in text or "[Voyage] FAIL" in text or "\0" in text:
            raise RuntimeError("Failed "+str(log))
        con=sqlite3.connect(db.as_uri()+"?mode=ro",uri=True)
        try:
            ((money,),)=con.execute("SELECT money FROM players")
            ((pose,supplies),)=con.execute("SELECT state_json,supplies_json FROM ships")
            saved=json.loads(pose)
            stock=json.loads(supplies)
            tick=saved["voyage"]["tick"]
            expected={"meals-first":(500,60000,16,18),"meals-start":(569,180000,16,19),"meals-reload":(569,240000,12,17)}
            if ((money,tick,stock["water"],stock["food"])!=expected[name] or saved["survival"]["tick"]!=tick or
                    con.execute("PRAGMA integrity_check").fetchall()!=[("ok",)] or con.execute("PRAGMA foreign_key_check").fetchall()):
                raise ValueError((money,tick,stock))
        finally:
            con.close()
        if name!="meals-first":
            shutil.copyfile(db,lab/(name+".db"))
        print(name,text.count("[Voyage] PASS"),money,tick,stock,flush=True)


if __name__=="__main__":
    import sys
    replay(Path(sys.argv[1]),Path(sys.argv[2]))
