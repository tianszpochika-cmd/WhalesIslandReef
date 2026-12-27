"""Replay complete, immutable Unity lab checkpoints with .NET. Never open live saves."""
from pathlib import Path
import argparse
import csv
import hashlib
import json
import os
import re
import shutil
import sqlite3
import subprocess
import tempfile

HERE = Path(__file__).resolve().parent
ROOT = HERE.parents[1]
PLAYER = (Path.home()/"AppData/LocalLow").resolve()


def checkpoint(path):
    path = path.resolve(strict=True)
    if (path.is_relative_to(PLAYER) or path.is_relative_to(ROOT) or path.parent.name != "lab"
            or path.suffix != ".db" or path.name in {"save.db","legacy.db"}
            or not (path.parent/"test.marker").is_file()
            or not (path.parents[2]/".voyage-lab").is_file()
            or any(Path(str(path)+suffix).exists() for suffix in ("-wal","-shm","-journal"))):
        raise ValueError("Provide a closed snapshot from a marked voyage test player")
    return path


def stage(work):
    # No Unity runtime, test credentials, network adapter or additional NuGet dependencies.
    (work/"Probe.csproj").write_text("""<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>Exe</OutputType><TargetFramework>net9.0</TargetFramework>
    <LangVersion>9.0</LangVersion><NuGetAudit>false</NuGetAudit>
  </PropertyGroup>
  <ItemGroup>
    <None Update="sqlite3.dll" CopyToOutputDirectory="PreserveNewest" />
  </ItemGroup>
</Project>
""", encoding="utf8")
    shutil.copyfile(HERE/"PassageProbe.cs",work/"PassageProbe.cs")
    shutil.copyfile(ROOT/"tools/tale-check/Shim.cs",work/"Shim.cs")
    assets = ROOT/"game/Assets"
    shutil.copyfile(assets/"Plugins/x86_64/sqlite3.dll",work/"sqlite3.dll")
    for folder in ("Systems","Agent/AgentCore"):
        for f in (assets/"Scripts"/folder).rglob("*.cs"):
            if f.name in ("AgentCoreTests.cs", "Bootstrap.cs"):
                continue
            destination = work/f.relative_to(assets)
            destination.parent.mkdir(exist_ok=True,parents=True)
            shutil.copyfile(f,destination)


def check(file, scratch, executable, env):
    original = file.read_bytes()
    sample = scratch/"checked.db"
    sample.write_bytes(original)
    broken = scratch/"negative.db"
    broken.write_bytes(original)
    db = sqlite3.connect(broken)
    try:
        ((text,),) = db.execute("SELECT state_json FROM ships")
        ((cash,),) = db.execute("SELECT money FROM players")
        data = json.loads(text)
        tick = data["voyage"]["tick"]
        stamp = data["passages"]["check"]
        if len(stamp) != 44 or text.count(stamp) != 1:
            raise ValueError("Expected one passage receipt")
        invalid = ("A" if stamp[0] != "A" else "B") + stamp[1:]
        db.execute("UPDATE ships SET state_json=?",(text.replace(stamp,invalid),))
        db.commit()
        if db.execute("PRAGMA integrity_check").fetchall() != [("ok",)]:
            raise ValueError("Negative control must stay valid SQLite")
    finally:
        db.close()
    negative = broken.read_bytes()
    run = subprocess.run(["dotnet",executable],cwd=scratch,env=env,timeout=60,
                         capture_output=True,text=True,encoding="utf8",check=True,
                         creationflags=getattr(subprocess,"CREATE_NO_WINDOW",0))
    if original != file.read_bytes() or original != sample.read_bytes() or broken.read_bytes() != negative:
        raise RuntimeError("Unexpected write")
    values = run.stdout.strip().splitlines()[-1].split(",")
    if (len(values)!=4 or not re.fullmatch("[A-Za-z]+",values[0]) or
            not re.fullmatch("[A-Za-z]+",values[1])):
        raise ValueError("Missing report")
    ok = values == ["Ready","Corrupt",str(tick),str(cash)]
    return (file.stem,hashlib.sha256(original).hexdigest(),*values,ok)


def main():
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument("checkpoints",nargs="+",type=Path)
    parser.add_argument("--output",required=True,type=Path)
    args=parser.parse_args()
    files=[checkpoint(f) for f in args.checkpoints]
    out=args.output.resolve()
    if out.is_relative_to(ROOT) or out.is_relative_to(PLAYER) or len(set(files)) != len(files):
        raise ValueError("Fresh external output and unique lab snapshots required")
    out.mkdir(parents=True,exist_ok=False)
    env=dict(os.environ,TEMP=str(out),TMP=str(out),TMPDIR=str(out),DOTNET_CLI_TELEMETRY_OPTOUT="1")
    results=[]
    with tempfile.TemporaryDirectory(dir=out) as directory:
        work=Path(directory)
        stage(work)
        with (out/"build.log").open("wb") as log:
            subprocess.run(["dotnet","build","Probe.csproj","-c","Release","--nologo","--source",str(work)],
                           cwd=work,env=env,check=True,timeout=240,stdout=log,stderr=subprocess.STDOUT,
                           creationflags=getattr(subprocess,"CREATE_NO_WINDOW",0))
        for file in files:
            with tempfile.TemporaryDirectory(dir=out) as scratch:
                results.append(check(file,Path(scratch),work/"bin/Release/net9.0/Probe.dll",env))
    with (out/"checks.csv").open("x",encoding="utf8",newline="") as handle:
        writer=csv.writer(handle,lineterminator="\n")
        writer.writerow(("sample","source_sha256","original","bad_check","tick","silver","passed"))
        writer.writerows(results)
    print(sum(row[-1] for row in results),"/",len(results),"read + negative control")
    if not all(row[-1] for row in results):
        raise SystemExit(1)


if __name__ == "__main__":
    main()
