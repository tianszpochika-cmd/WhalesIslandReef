"""Cross-check synthetic weather-only or wartime ledgers between .NET 9 and Unity's embedded Win64 Mono."""
import argparse
import base64
import hashlib
import json
import math
import os
from pathlib import Path
import re
import shutil
import sqlite3
import subprocess
import sys

from run import HERE, sha, stage


def mono_worker(lib,mode):
    # This worker is a separate process so the two managed runtimes never share a process.
    import ctypes as c
    cwd=Path.cwd()
    project=cwd.parent/"project"
    if not (cwd/".review").is_file() or not (project/"Interop.exe").is_file():
        raise RuntimeError("Marked replay directory required")
    os.environ["PATH"]=str(project)+";"+str(lib/"EmbedRuntime")+";"+os.environ["PATH"]
    with os.add_dll_directory(str(lib/"EmbedRuntime")),os.add_dll_directory(str(project)):
        runtime=c.CDLL(str(lib/"EmbedRuntime/mono-2.0-bdwgc.dll"))
        string,pointer=c.c_char_p,c.c_void_p
        def call(name,out,*params):
            f=getattr(runtime,name)
            f.restype=out
            f.argtypes=list(params)
            return f
        call("mono_set_dirs",None,string,string)(bytes(lib/"lib"),bytes(lib/"etc"))
        call("mono_config_parse",None,string)(None)
        domain=call("mono_jit_init_version",pointer,string,string)(b"Interop",b"v4.0.30319")
        if not domain:
            raise RuntimeError("Mono initialization failed")
        path=bytes(project/"Interop.exe")
        assembly=call("mono_domain_assembly_open",pointer,pointer,string)(domain,path)
        if not assembly:
            raise RuntimeError("Test worker not found")
        code=call("mono_jit_exec",c.c_int,pointer,pointer,c.c_int,c.POINTER(string))(
            domain,assembly,2,(string*2)(path,mode.encode()))
        call("mono_jit_cleanup",None,pointer)(domain)
        return code


def seal(body):
    return base64.b64encode(hashlib.sha256(body.encode("utf-8")).digest()).decode("ascii")


def body_text(path):
    handle=sqlite3.connect(path.resolve(strict=True).as_uri()+"?mode=ro&immutable=1",uri=True)
    try:
        state=handle.execute("SELECT state_json FROM ships").fetchone()[0]
        start=state.index('"passages":')+len('"passages":')
        fields,end=json.JSONDecoder().raw_decode(state,start)
        raw=state[start:end].rsplit(',"check":',1)[0]+"}"
        if seal(raw)!=fields["check"]:
            raise ValueError("The creator's exact passage hash must match")
        return state,start,end,raw,fields["check"]
    finally:
        handle.close()


def controls(folder):
    source=folder/"before.db"
    state,start,end,raw,stamp=body_text(source)

    def make(label,body,reseal=False,wrong=False):
        target=folder/("bad-"+label+".db")
        shutil.copyfile(source,target)
        check="A"*43+"=" if wrong else seal(body) if reseal else stamp
        section=body[:-1]+',"check":'+json.dumps(check)+"}"
        db=sqlite3.connect(target)
        try:
            db.execute("UPDATE ships SET state_json=?",(state[:start]+section+state[end:],))
            db.commit()
            if db.execute("PRAGMA integrity_check").fetchall()!=[("ok",)] or db.execute("PRAGMA foreign_key_check").fetchall():
                raise ValueError("Negative controls must remain valid SQLite")
        finally:
            db.close()

    token=re.search(r'-?\d+\.\d{15,}',raw).group()
    next_float=repr(math.nextafter(float(token),math.inf))
    first=re.match(r'^\{"version":\d+,',raw).group()
    owner=re.search(r'"owner":"[^"]+",',raw).group()
    if not raw.startswith(first+owner):
        raise ValueError("Unexpected field order in test fixture")
    moved="{"+owner+first[1:]+raw[len(first+owner):]
    make("one-ulp",raw.replace(token,next_float,1))
    make("changed",raw.replace(token,"0.0025",1))
    make("hash",raw,wrong=True)
    make("nonfinite",raw.replace(token,"1e1000",1),True)
    make("extra",raw[:-1]+',"extra":false}',True)
    make("duplicate-version",first+raw[1:],True)
    make("duplicate-marks",raw[:-1]+',"marks":[]}',True)
    make("order-new-hash",moved,True)
    yaw=re.search(r'"yaw":0[,}]',raw)
    if not yaw:
        raise ValueError("Need a zero heading in the original sample")
    make("normalized-heading",raw[:yaw.start()]+'"yaw":360'+raw[yaw.end()-1:],True)
    return sorted(f.stem for f in folder.glob("bad-*.db"))


def compare(source,destination):
    before,after=body_text(source)[3],body_text(destination)[3]
    pattern=r'"(?:\\.|[^"\\])*"|-?\d+(?:\.\d+)?(?:[eE][+-]?\d+)?|[\[\]{},:]|true|false|null'
    old,new=re.findall(pattern,before),re.findall(pattern,after)
    changed=[(a,b) for a,b in zip(old,new) if a!=b]
    if len(old)!=len(new) or not changed or any(float(a)!=float(b) for a,b in changed):
        raise ValueError("Expected only exact decimal representation differences")
    return dict(tokens=len(old),differentNumbers=len(changed),differentBinaryValues=0)


def main():
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--repo",type=Path,default=HERE.parents[1])
    parser.add_argument("--fixtures",type=Path,required=True,help="Synthetic before.db and after.db from run.py")
    parser.add_argument("--weather-only",action="store_true",help="Use the archived eleven-voyage profile for both inputs")
    parser.add_argument("--mono-fixtures",type=Path,help="Independent Mono samples, otherwise use verified Mono resaves")
    parser.add_argument("--out",type=Path,required=True)
    args=parser.parse_args()
    repo=args.repo.resolve(strict=True)
    out=args.out.resolve()
    real=Path.home()/"AppData/LocalLow"
    if out.is_relative_to(repo) or out.is_relative_to(real):
        raise ValueError("New external output directory required")
    out.mkdir(parents=True,exist_ok=False)
    project=out/"project"
    stage(repo,project)
    shutil.copyfile(HERE/"Interop.cs",project/"Interop.cs")
    version=(repo/"game/ProjectSettings/ProjectVersion.txt").read_text().splitlines()[0].split()[-1]
    editor=Path(os.environ["ProgramFiles"])/f"Unity {version}/Editor/Data"
    lib=editor/"MonoBleedingEdge"
    env=dict(os.environ,TEMP=str(out),TMP=str(out),TMPDIR=str(out),DOTNET_CLI_HOME=str(out),
             DOTNET_CLI_TELEMETRY_OPTOUT="1",DOTNET_GENERATE_ASPNET_CERTIFICATE="0",DOTNET_NOLOGO="1",
             DOTNET_ROLL_FORWARD="Major",NUGET_PACKAGES=str(out/"packages"),PYTHONDONTWRITEBYTECODE="1")
    def run(cwd,cmd,label):
        result=subprocess.run(cmd,cwd=cwd,env=env,stdout=subprocess.PIPE,stderr=subprocess.STDOUT,timeout=150,
                              creationflags=getattr(subprocess,"CREATE_NO_WINDOW",0))
        (cwd/(label+".log")).write_bytes(result.stdout)
        text=result.stdout.decode("utf-8-sig",errors="replace").strip()
        if result.returncode:
            raise RuntimeError(label+" "+text[-700:])
        print(label,text.splitlines()[-1] if text else "OK",flush=True)
    refs=["mscorlib","System","System.Core","System.Xml","System.Security","System.Numerics",
          "System.Net.Http","System.Runtime.Serialization","Facades/netstandard"]
    run(project,["dotnet",editor/"DotNetSdkRoslyn/csc.dll","-noconfig","-nostdlib+","-nologo","-langversion:9",
                 "-target:exe","-unsafe","-optimize+","-main:Interop","-out:Interop.exe",
                 "-define:UNITY_STANDALONE_WIN,UNITY_5_3_OR_NEWER,UNITY_6000_0_OR_NEWER",
                 *["-r:"+str(lib/"lib/mono/4.5"/(name+".dll")) for name in refs],
                 *[p.relative_to(project) for p in project.rglob("*.cs")]],"build-mono")
    run(project,["dotnet","build","--disable-build-servers","-c","Release","-p:StartupObject=Interop"],"build-dotnet")
    net=["dotnet",project/"bin/Release/net9.0/Review.dll"]
    mono=[sys.executable,"-B",Path(__file__).resolve(),"--embedded",lib]
    stats={"unity":version,"interopSource":sha(project/"Interop.cs"),
           "route":"weather-only" if args.weather_only else "warrant"}
    for key,root,writer,reader in (("net-to-mono",args.fixtures,mono,net),
                                   ("mono-to-net",args.mono_fixtures,net,mono)):
        folder=out/key
        folder.mkdir()
        (folder/".review").touch()
        if args.weather_only:
            (folder/".weather-only").touch()
        if root:
            src=root.resolve(strict=True)
            if src.is_relative_to(real) or src.is_relative_to(repo):
                raise ValueError("Use only independent earned fixtures")
            signed=json.loads((src/"checks.json").read_text(encoding="utf-8-sig"))
        else:
            src=out/"net-to-mono"
            signed={name:dict(sha256=sha(src/name)) for name in ("before.db","after.db")}
        for name in ("before.db","after.db"):
            f=src/name
            if f.resolve().parent!=src or sha(f)!=signed[name]["sha256"] or any(
                    Path(str(f)+s).exists() for s in ("-wal","-shm","-journal")):
                raise ValueError("Expected a frozen synthetic snapshot")
            shutil.copyfile(f,folder/name)
        shutil.copyfile(folder/"before.db",folder/"purchase.db")
        if key=="net-to-mono":
            stats["controls"]=controls(folder)
            run(folder,mono+["reject"],"mono-reject")
            run(folder,net+["reject"],"net-reject")
        run(folder,writer+["write"],"write")
        run(folder,reader+["read"],"read")
        stats[key]={}
        for name in ("before.db","after.db"):
            if sha(src/name)!=signed[name]["sha256"]:
                raise RuntimeError("A source file changed")
            stats[key][name]=compare(src/name,folder/name)
    (out/"summary.json").write_text(json.dumps(stats,indent=2)+"\n")
    print("Both directions passed, originals preserved")


if __name__=="__main__":
    if len(sys.argv)==4 and sys.argv[1]=="--embedded":
        raise SystemExit(mono_worker(Path(sys.argv[2]),sys.argv[3]))
    main()
