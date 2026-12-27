"""Use exactly the same return save for each pay decision, then cold-load and sail again."""
import json
from pathlib import Path
import shutil
import sqlite3
import subprocess

from play_with_crew import child_environment
from run_player import GAME
from run_islands import read_profile, route_profile


def snapshot(path):
    con = sqlite3.connect(path.resolve(strict=True).as_uri()+"?mode=ro", uri=True)
    try:
        if (con.execute("PRAGMA integrity_check").fetchall() != [("ok",)]
                or con.execute("PRAGMA foreign_key_check").fetchall()):
            raise ValueError("Damaged ledger")
        ((money,),) = con.execute("SELECT money FROM players")
        ((serialized, manifest),) = con.execute("SELECT state_json,crew_json FROM ships")
        state = json.loads(serialized)
        crew = {cid: (role, json.loads(stats), json.loads(memory)["events"]) for cid, role, stats, memory in
                con.execute("SELECT id,role,stats_json,memory_json FROM crew_agents")}
        postings = con.execute("SELECT kind,source_id,tick FROM asset_postings ORDER BY sequence").fetchall()
        rates = read_profile(con)
        orders = con.execute("SELECT count(*) FROM trade_receipts").fetchone()[0]
        ((a,b),) = con.execute("SELECT town_json,village_json FROM market_state")
        bank = sum(x["cash"] + x["tax"] for x in (json.loads(a),json.loads(b)))
        watch = state["watch"]
        if (sorted(json.loads(manifest)) != sorted(crew) or watch["tick"] != state["voyage"]["tick"]
                or watch["tick"] != state["survival"]["tick"] or sorted(x[0] for x in watch["members"]) != sorted(crew)
                or orders != 4 or bank + rates.cash() != 8300):
            raise ValueError("Mixed clocks, orders or roster")
        return money, state, postings, crew, bank
    finally:
        con.close()


def validate(before, path, branch):
    money, state, journal, crew, bank = snapshot(path)
    marks = state["passages"]["marks"]
    if len(marks) != 3 or len(journal) != 5 or journal[:4] != before[2]:
        raise ValueError("Missing or duplicate payroll")
    pay = marks[-1]["payment"]
    member, = pay["members"]
    key = member["id"]
    _, stats, events = crew[key]
    previous = before[3][key][1]
    entries = [e for e in events if e["kind"].startswith("payroll:")]
    # Reconcile the immediate payment independently from any later dockside disputes.
    prior_log = before[1].get("events",{}).get("log",[])
    log = state.get("events",{}).get("log",[])
    if log[:len(prior_log)]!=prior_log:
        raise ValueError("Previous incidents changed")
    later=log[len(prior_log):]
    for kind,tick,modifier,roll,person,site,amount in later:
        hour = ((tick+20000)%60000)/2500
        if (branch!="book-watch" or kind!=6 or tick<=pay["tick"] or tick>state["watch"]["tick"]
                or 5<=hour<18 or person not in crew or site!="santa_margarita" or amount!=0 or roll>=1200+modifier):
            raise ValueError("Unexpected incident during the dock watch")
    disputes = sum(row[4]==key for row in later)
    if branch in ("book-watch","book-resume"):
        settled = snapshot(path.parent/"book-share.db")
        if (settled[1]["passages"]["marks"][2]["payment"] != pay or settled[2]!=journal
                or abs(settled[3][key][1]["morale"]-previous["morale"]-member["morale"])>.001
                or abs(settled[3][key][1]["loyalty"]-previous["loyalty"]-member["loyalty"])>.001):
            raise ValueError("Payroll changed during the watch")
        for cid,(_,current,_) in crew.items():
            if cid!=key:
                other=sum(row[4]==cid for row in later)
                if current["morale"]!=60-other*3 or current["loyalty"]!=60-other:
                    raise ValueError("Incorrect recruit reaction")
    days = (marks[1]["return"]["tick"] - marks[1]["pose"]["tick"] + 59999) // 60000
    rates = route_profile(path)
    # 奖金池在整笔利润扣工资后按 20% 或 40% 向下取整。
    base = rates.profit - 3
    expected = {"book-wages":(0,3,0,1), "book-share":(1,3,base//5,3),
                "book-reward":(2,3,base*2//5,5), "book-refuse":(3,0,0,-10)}
    option, wages, bonus, loyalty = expected["book-share" if branch in ("book-watch","book-resume") else branch]
    cash = rates.cash() - wages - bonus
    if (days != 3 or pay["choice"] != option or pay["days"] != days or pay["due"] != days
            or pay["paid"] != wages or pay["bonus"] != bonus or pay["profit"] != rates.profit or pay["before"] != rates.cash()
            or pay["after"] != cash or money != cash or bank+money+wages+bonus != 8300
            or pay["through"] != 4 or journal[-1] != ("payroll-v1",pay["id"],pay["tick"])
            or pay["to"] != marks[1]["return"]["tick"] or pay["from"] != marks[1]["pose"]["tick"]
            or len(entries) != 1 or entries[0]["kind"] != "payroll:"+pay["id"] or entries[0]["text"] != member["event"]
            or member["loyalty"] != loyalty or (member["morale"] < 0) != (option==3)
            or abs(stats["morale"] - previous["morale"] - member["morale"] + 3*disputes) > .001
            or abs(stats["loyalty"] - previous["loyalty"] - member["loyalty"] + disputes) > .001):
        raise ValueError("Payroll, trade or reaction mismatch")
    watch = state["watch"]
    if branch == "book-resume" and (len(crew) != 2 or watch["lookout"] != key or
            crew[watch["helm"]][0] != "helmsman" or crew[key][0] != "lookout"):
        raise ValueError("Watch assignment mismatch")
    if branch == "book-watch" and (len(crew) != 2 or not watch["captain"] or watch["lookout"] or watch["helm"]):
        raise ValueError("Failed to stand down")
    return dict(days=days, wages=wages, bonus=bonus, silver=cash, morale=member["morale"], loyalty=loyalty,
                crew=len(crew), tick=watch["tick"], payroll=len(entries), later_incidents=len(later), total=money+bank+wages+bonus)


def exercise(root, source=None, branches=None):
    root = root.resolve(strict=True)
    home = root/"TestPlayer"
    lab = home/"lab"
    if (root.is_relative_to(GAME.parent) or root.is_relative_to(Path.home()/"AppData/LocalLow")
            or not (root/".voyage-lab").is_file() or not (lab/"test.marker").is_file()
            or not (root/"game/Assets/BookProbe.cs").is_file() or (lab/"legacy.db").exists()):
        raise ValueError("Isolated logbook build required")
    source = (source or lab/"island-return.db").resolve(strict=True)
    if source.name != "island-return.db" or not (source.parent/"test.marker").is_file():
        raise ValueError("Expected a laboratory return fixture")
    baseline = snapshot(source)
    rates = route_profile(source)
    if baseline[0] != rates.cash() or len(baseline[2]) != 4 or len(baseline[3]) != 1:
        raise ValueError("Expected one unpaid return")
    results = {}
    for choice in branches or ("share","wages","refuse","reward"):
        if choice not in ("share","wages","refuse","reward"):
            raise ValueError(choice)
        # Each copy has an independent DB and restores, even if an assertion fails midway.
        folder = root/("Payroll-"+choice)
        shutil.copytree(home,folder,ignore=shutil.ignore_patterns("lab","*_DoNotShip"))
        case = folder/"lab"
        case.mkdir()
        (case/"test.marker").touch(exist_ok=False)
        shutil.copyfile(source,case/"save.db")
        for stage in (("book-share","book-resume","book-watch") if choice=="share" else ("book-"+choice,)):
            log = root/(stage+".log")
            width = 1280 if stage in ("book-share","book-reward","book-watch") else 1920
            proc = subprocess.run([folder/"WhalesIslandReef.exe","-batchmode","-force-d3d11",
                                   "-screen-fullscreen","0","-screen-width",str(width),
                                   "-screen-height",str(width*9//16),"-logFile",log],
                                  cwd=folder,env=dict(child_environment(),WIR_STAGE=stage,WIR_ISLAND_TERMS=rates.source),
                                  timeout=160,creationflags=subprocess.CREATE_NO_WINDOW)
            trace = log.read_text(encoding="utf-8", errors="replace")
            if proc.returncode or "[Voyage] DONE "+stage not in trace or "[Voyage] FAIL" in trace:
                raise RuntimeError(f"{stage} returned {proc.returncode}. Inspect {log}")
            verified = validate(baseline,case/"save.db",stage)
            verified["checks"] = trace.count("[Voyage] PASS")
            results[stage] = verified
            shutil.copyfile(case/"save.db",case/(stage+".db"))
            print(stage,verified,flush=True)
    (root/"book-results.json").write_text(json.dumps(results,indent=2)+"\n",encoding="utf-8")


def camp(root, source=None):
    """Run a separately copied reef stop, with a real fire interruption before a full rest."""
    root=root.resolve(strict=True)
    origin=root/"TestPlayer"
    source=(source or origin/"lab/island-out.db").resolve(strict=True)
    if (root.is_relative_to(GAME.parent) or root.is_relative_to(Path.home()/"AppData/LocalLow")
            or not (root/".voyage-lab").is_file() or not (origin/"lab/test.marker").is_file()
            or not (root/"game/Assets/StoresProbe.cs").is_file() or source.name not in ("island-out.db","torch-save.db")
            or not (source.parent/"test.marker").is_file()):
        raise ValueError("Only an isolated reef save can be replayed")
    player=root/"FireWatch"
    shutil.copytree(origin,player,ignore=shutil.ignore_patterns("lab","*_DoNotShip"))
    case=player/"lab"
    case.mkdir()
    (case/"test.marker").touch(exist_ok=False)
    shutil.copyfile(source,case/"save.db")
    receipts=[]
    for stage in ("camp-start","camp-resume","camp-check"):
        log=root/(stage+".log")
        run=subprocess.run([player/"WhalesIslandReef.exe","-batchmode","-force-d3d11",
                            "-screen-fullscreen","0","-screen-width","1280","-screen-height","720","-logFile",log],
                           cwd=player,env=dict(child_environment(),WIR_STAGE=stage),
                           timeout=120,creationflags=subprocess.CREATE_NO_WINDOW)
        trace=log.read_text(encoding="utf-8",errors="replace")
        if run.returncode or "[Voyage] DONE "+stage not in trace or "[Voyage] FAIL" in trace:
            raise RuntimeError(f"Interrupted at {stage}. Inspect {log}")
        con=sqlite3.connect((case/"save.db").as_uri()+"?mode=ro",uri=True)
        try:
            if con.execute("PRAGMA integrity_check").fetchall()!=[("ok",)] or con.execute("PRAGMA foreign_key_check").fetchall():
                raise ValueError("Rest save is inconsistent")
            ((data,),)=con.execute("SELECT state_json FROM ships")
            ((member,),)=con.execute("SELECT stats_json FROM crew_agents")
            ((cash,),)=con.execute("SELECT money FROM players")
            state=json.loads(data)
            rest=state["watch"]["camp"]
            incidents=state["events"]["log"]
            if (len(set(rest["history"]))!=2 or len(rest["history"])!=2 or cash!=361
                    or len([x for x in incidents if x[0]==3 and x[1]==43750])!=1 or rest["start"]<=43750):
                raise ValueError("Expected interrupted first rest and new fire")
            if stage=="camp-start":
                if rest["stop"]!=0 or rest["recovered"]!=0:
                    raise ValueError("Premature rest reward")
            elif rest["stop"]-rest["start"]!=1250 or rest["recovered"]!=2:
                raise ValueError("Expected one complete rest")
            summary=dict(stage=stage, started=rest["start"], stopped=rest["stop"], recovered=rest["recovered"],
                         fatigue=json.loads(member)["fatigue"], events=len(incidents), checks=trace.count("[Voyage] PASS"))
        finally:
            con.close()
        receipts.append(summary)
        print(summary,flush=True)
        shutil.copyfile(case/"save.db",case/(stage+".db"))
    if ((case/"camp-resume.db").read_bytes()!=(case/"camp-check.db").read_bytes()
            or receipts[-1]["fatigue"]!=receipts[-2]["fatigue"]):
        raise ValueError("Reload changed camp results")
    (root/"camp-results.json").write_text(json.dumps(receipts,indent=2)+"\n",encoding="utf-8")
