"""Verify charge refusal, revised order, cold receipt and subsequent inquiries in two marked players."""
from pathlib import Path
import json
import sqlite3
import subprocess
from play_with_crew import child_environment
from run_skiff import guarded


def replay(root):
    root = guarded(root)
    folder = root/"TestPlayer"
    db = folder/"lab/save.db"
    if db.exists() or not (root/"game/Assets/WeatherMarketProbe.cs").is_file():
        raise ValueError("Expected new weather market test player")
    previous = None
    for mode in ("prices-change","prices-load"):
        log = root/(mode+".log")
        width = 1280 if previous is None else 1920
        result = subprocess.run([folder/"WhalesIslandReef.exe","-batchmode","-force-d3d11","-screen-fullscreen","0",
                                "-screen-width",str(width),"-screen-height",str(width*9//16),"-logFile",log],
                                cwd=folder,env=dict(child_environment(),WIR_STAGE=mode),timeout=180,
                                creationflags=subprocess.CREATE_NO_WINDOW)
        s = log.read_text(encoding="utf8",errors="replace")
        if result.returncode or "[Voyage] DONE "+mode not in s or "[Voyage] FAIL" in s or "\0" in s:
            raise RuntimeError(f"Failed {mode} in {log}")
        con = sqlite3.connect(db.as_uri()+"?mode=ro",uri=True)
        try:
            if con.execute("PRAGMA integrity_check").fetchall()!=[("ok",)] or con.execute("PRAGMA foreign_key_check").fetchall():
                raise ValueError("Damaged weather ledger")
            ((wallet,),)=con.execute("SELECT money FROM players")
            ((kind,),)=con.execute("SELECT kind FROM asset_postings")
            ((item, units, gross, tax, delta),)=con.execute("SELECT item_id,units,gross,tax,delta FROM trade_receipts")
            ((town,village),)=con.execute("SELECT town_json,village_json FROM market_state")
            ((cargo,),)=con.execute("SELECT cargo_json FROM ships")
            observation,=json.loads(town)["weatherV1"]
            bank=sum(p["cash"]+p["tax"] for p in map(json.loads,(town,village)))
            if (wallet!=487 or bank+wallet!=8300 or kind!="trade-weather-v1" or json.loads(cargo)!={"sugar":1}
                    or (item,units,gross,tax,delta)!=("sugar",1,12,1,-13) or observation[-2:]!=[1,10400]):
                raise ValueError("Unexpected weather purchase")
            ledger=tuple(con.execute("SELECT * FROM "+table).fetchall() for table in
                         ("asset_postings","trade_receipts","market_state","players"))
            ((stores, serialized),)=con.execute("SELECT supplies_json,state_json FROM ships")
            if previous is not None:
                # Between rain and high wind the crew's scheduled water ration commits at tick 30000.
                state=json.loads(serialized)
                if (previous!=ledger or state["voyage"]["tick"]!=30000 or state["survival"]["tick"]!=30000
                        or json.loads(stores)!={"water":18,"food":20,"fruit":0,"wood":0,"fish":0}):
                    raise ValueError("Ledger or scheduled ration changed unexpectedly")
        finally:
            con.close()
        previous=ledger
        (db.parent/(mode+".db")).write_bytes(db.read_bytes())
        print(mode,s.count("[Voyage] PASS"),"silver",wallet,"orders",1,"bps",observation[-1],flush=True)


if __name__=="__main__":
    import sys
    replay(Path(sys.argv[1]))
