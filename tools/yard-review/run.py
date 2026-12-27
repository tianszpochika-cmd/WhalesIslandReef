"""Isolated seed-68 economy run from 500 silver to a paid sloop. No Unity, models or account access."""
from pathlib import Path
import argparse
import hashlib
import json
import os
import shutil
import sqlite3
import subprocess

HERE=Path(__file__).resolve().parent

def sha(file):
    return hashlib.sha256(file.read_bytes()).hexdigest()

def stage(repo,project):
    project.mkdir()
    (project/"Review.csproj").write_text("""<Project Sdk="Microsoft.NET.Sdk">
<PropertyGroup>
  <OutputType>Exe</OutputType><TargetFramework>net9.0</TargetFramework>
  <LangVersion>9.0</LangVersion><UseSharedCompilation>false</UseSharedCompilation><NuGetAudit>false</NuGetAudit>
</PropertyGroup>
<ItemGroup><None Update="sqlite3.dll" CopyToOutputDirectory="PreserveNewest" /></ItemGroup>
</Project>""",encoding="utf-8")
    (project/"NuGet.Config").write_text("<configuration><packageSources><clear/></packageSources></configuration>")
    for name in ("Earn.cs","Boundaries.cs","Review.cs"):
        shutil.copyfile(HERE/name,project/name)
    for path in ("game/Assets/Plugins/x86_64/sqlite3.dll","tools/tale-check/Shim.cs","tools/voyage/IslandPilot.cs"):
        shutil.copyfile(repo/path,project/Path(path).name)
    for folder in ("Systems","Agent/AgentCore"):
        source=repo/"game/Assets/Scripts"/folder
        for f in source.rglob("*.cs"):
            if f.name in ("AgentCoreTests.cs","Bootstrap.cs"):continue
            dest=project/f.relative_to(source.parent)
            dest.parent.mkdir(parents=True,exist_ok=True)
            shutil.copyfile(f,dest)
    manifest={f.relative_to(project).as_posix():sha(f) for f in sorted(project.rglob("*")) if f.is_file()}
    (project.parent/"sources.json").write_text(json.dumps(manifest,indent=2)+"\n")

def identity(path):
    if not path.is_file() or path.is_symlink() or any(
            Path(str(path)+suffix).exists() for suffix in ("-shm","-wal","-journal")):
        raise ValueError("Use only a closed synthetic database")
    db=sqlite3.connect(path.resolve().as_uri()+"?mode=ro&immutable=1",uri=True)
    try:
        if db.execute("PRAGMA integrity_check").fetchall()!=[("ok",)] or db.execute("PRAGMA foreign_key_check").fetchall():
            raise ValueError("Invalid SQLite snapshot")
        ((money,owner,registry),)=db.execute("SELECT money,id,ship_id FROM players")
        ((ship,hull,serialized,actual),)=db.execute("SELECT ship_type_id,hull,state_json,id FROM ships")
        ((opening,town,rev),)=db.execute("SELECT opening_json,town_json,revision FROM market_state")
        opening=json.loads(opening)
        if owner!=opening["owner"] or registry!=actual or registry!=opening["ship"] or opening["money"]!=500:
            raise ValueError("Unexpected opening or identity")
        state=json.loads(serialized)
        postings=db.execute("SELECT sequence,kind,source_id,tick FROM asset_postings ORDER BY sequence").fetchall()
        entries=dict(db.execute("SELECT order_id,delta FROM trade_receipts"))
        marks=state.get("passages",{}).get("marks",[])
        for mark in marks:
            if "payment" in mark:
                p=mark["payment"]
                entries[p["id"]]=p["after"]-p["before"]
        yard=json.loads(town).get("shipyardV1")
        if yard:
            entries[yard["id"]]=-yard["due"]
        if len(entries)!=len(postings) or 500+sum(entries[r[2]] for r in postings)!=money:
            raise ValueError("Posting reconciliation failed")
        return dict(money=money,ship=ship,hull=hull,step=state.get("voyage",{}).get("tick"),
                    orders=len(postings),marks=len(marks),revision=rev,sha256=sha(path)), (owner,registry,opening,postings)
    finally:
        db.close()

def fixtures(run,out):
    result,final=identity(run/"ordinary.db")
    if result["money"]!=17 or result["ship"]!="sloop" or result["hull"]!=150 or (
            result["step"]!=1243860 or result["orders"]!=199 or result["marks"]!=21 or result["revision"]!=221):
        raise ValueError("Expected the paid day-21 warrant route")
    distribution={kind: sum(row[1]==kind for row in final[3]) for kind in
                  ["payroll-v1","provision-v1","trade-weather-v1","trade-warrant-v1","shipyard-v1"]}
    if tuple(distribution.values())!=(10,16,105,67,1):
        raise ValueError("Incorrect source distribution")
    candidates=[]
    for file in (run/"Backups").glob("*.db"):
        check,prior=identity(file)
        if check["money"]==2795 and check["ship"]=="small_fishing" and check["hull"]==60 and (
                check["step"]==result["step"] and check["revision"]+1==result["revision"] and
                prior[:3]==final[:3] and prior[3]==final[3][:-1]):
            candidates.append((file,check))
    if len(candidates)!=1:raise ValueError("Need the exact automatic backup before delivery")
    source,before=candidates[0]
    out.mkdir()
    shutil.copyfile(source,out/"before.db")
    shutil.copyfile(run/"ordinary.db",out/"after.db")
    checks={"before.db":before,"after.db":result}
    (out/"checks.json").write_text(json.dumps(checks,indent=2)+"\n")
    return checks

def main():
    cli=argparse.ArgumentParser(description=__doc__)
    cli.add_argument("--repo",type=Path,default=HERE.parents[1])
    cli.add_argument("--legacy-fixtures",type=Path,help="Also replay the original eleven-voyage backed-up exchange")
    cli.add_argument("--out",type=Path,required=True,help="New external directory")
    args=cli.parse_args()
    repo=args.repo.resolve(strict=True)
    out=args.out.resolve()
    if out.is_relative_to(repo) or out.is_relative_to(Path.home()/"AppData/LocalLow"):
        raise ValueError("Keep the review outside the project and player saves")
    out.mkdir(parents=True,exist_ok=False)
    project=out/"project"
    stage(repo,project)
    env=dict(os.environ,TEMP=str(out),TMP=str(out),TMPDIR=str(out),DOTNET_CLI_HOME=str(out),
             DOTNET_CLI_TELEMETRY_OPTOUT="1",DOTNET_GENERATE_ASPNET_CERTIFICATE="0",
             DOTNET_SKIP_FIRST_TIME_EXPERIENCE="1",DOTNET_NOLOGO="1",NUGET_PACKAGES=str(out/"packages"))
    def invoke(path,args):
        log=path/"result.log"
        with log.open("wb") as target:
            proc=subprocess.run(["dotnet",*args],cwd=path,env=env,stdout=target,stderr=subprocess.STDOUT,
                                creationflags=getattr(subprocess,"CREATE_NO_WINDOW",0),timeout=240)
        trace=log.read_text(encoding="utf-8-sig",errors="replace").strip()
        if proc.returncode:raise RuntimeError(trace[-1000:])
        print(trace.splitlines()[-1],flush=True)
    invoke(project,["build","--disable-build-servers","-c","Release"])
    executable=project/"bin/Release/net9.0/Review.dll"
    route=out/"route"
    route.mkdir()
    (route/".review").touch()
    invoke(route,[executable,"earn","14"])
    fixed=out/"fixtures"
    from audit_flags import audit
    independent=audit(route)
    if (independent["before"],independent["balance"],independent["warrants"])!=(2795,17,67):
        raise ValueError("Unexpected independently calculated supply and duty results")
    (out/"audit.json").write_text(json.dumps(independent,indent=2)+"\n",encoding="utf-8")
    expected=fixtures(route,fixed)
    checks=out/"boundaries"
    checks.mkdir()
    (checks/".review").touch()
    for name in expected:shutil.copyfile(fixed/name,checks/name)
    invoke(checks,[executable,"boundary"])
    for name,meta in expected.items():
        if sha(fixed/name)!=meta["sha256"] or sha(checks/name)!=meta["sha256"]:
            raise RuntimeError("Source evidence modified")
    print("Isolated before.db and after.db verified")
    if args.legacy_fixtures:
        root=args.legacy_fixtures.resolve(strict=True)
        if root.is_relative_to(repo) or root.is_relative_to(Path.home()/"AppData/LocalLow"):
            raise ValueError("Expected independent archived laboratory files")
        old=out/"legacy-boundaries"
        old.mkdir()
        (old/".review").touch()
        (old/".weather-only").touch()
        signed=json.loads((root/"checks.json").read_text(encoding="utf-8-sig"))
        previous=None
        for name,money,orders,rev in [("before.db",2862,219,243),("after.db",84,220,244)]:
            data,history=identity(root/name)
            if (data["money"],data["orders"],data["step"],data["marks"],data["revision"])!=(
                    money,orders,1367652,23,rev) or data["sha256"]!=signed[name]["sha256"]:
                raise ValueError("Invalid archived weather-only ledger")
            if previous is not None and (history[:3]!=previous[:3] or history[3][:-1]!=previous[3]
                    or history[3][-1][1]!="shipyard-v1"):
                raise ValueError("Archived delivery does not extend the same ledger")
            previous=history
            shutil.copyfile(root/name,old/name)
        invoke(old,[executable,"boundary"])
        for name in ("before.db","after.db"):
            if not sha(root/name)==sha(old/name)==signed[name]["sha256"]:
                raise RuntimeError("Archived evidence modified")
        print("Archived eleven-voyage boundary suite verified")

if __name__=="__main__":
    main()
