"""Build a disposable, package-free test module using the local SQLite native library."""
from pathlib import Path
import os,sys,subprocess,shutil,json,hashlib
import argparse
cli=argparse.ArgumentParser()
cli.add_argument("--repo",type=Path,default=Path(__file__).resolve().parents[2])
cli.add_argument("--out",type=Path,required=True,help="New external directory for synthetic databases")
args=cli.parse_args()
repo=args.repo.resolve(strict=True)
out=args.out.resolve()
if out.is_relative_to(repo) or out.is_relative_to(Path.home()/"AppData/LocalLow"):raise ValueError("Use a new external test directory")
project=out/"project"
out.mkdir(parents=True,exist_ok=False)
(out/".hull-lab").touch(exist_ok=False)
project.mkdir()
env=dict(os.environ,TEMP=str(out),TMP=str(out),TMPDIR=str(out),DOTNET_CLI_HOME=str(out),
         DOTNET_CLI_TELEMETRY_OPTOUT="1",DOTNET_GENERATE_ASPNET_CERTIFICATE="0",
         DOTNET_SKIP_FIRST_TIME_EXPERIENCE="1",DOTNET_NOLOGO="1",NUGET_PACKAGES=str(out/"packages"))
assets=repo/"game/Assets"
(project/"Probe.csproj").write_text("""<Project Sdk="Microsoft.NET.Sdk">
<PropertyGroup>
  <OutputType>Exe</OutputType><TargetFramework>net9.0</TargetFramework>
  <LangVersion>9.0</LangVersion><NuGetAudit>false</NuGetAudit><UseSharedCompilation>false</UseSharedCompilation>
</PropertyGroup>
<ItemGroup><None Update="sqlite3.dll" CopyToOutputDirectory="PreserveNewest" /></ItemGroup>
</Project>""",encoding="utf-8")
(project/"NuGet.Config").write_text("<configuration><packageSources><clear/></packageSources></configuration>")
def copy(source,relative):
    target=project/relative
    target.parent.mkdir(exist_ok=True,parents=True)
    shutil.copyfile(source,target)
copy(Path(__file__).with_name("HullLedgerChecks.cs"),"HullLedgerChecks.cs")
copy(repo/"tools/tale-check/Shim.cs","Shim.cs")
copy(assets/"Plugins/x86_64/sqlite3.dll","sqlite3.dll")
for folder in ("Systems","Agent/AgentCore"):
    for f in (assets/"Scripts"/folder).rglob("*.cs"):
        if f.name not in ("AgentCoreTests.cs","Bootstrap.cs"):
            copy(f,f.relative_to(assets))
manifest={f.relative_to(project).as_posix():hashlib.sha256(f.read_bytes()).hexdigest()
          for f in project.rglob("*.cs")}
(out/"manifest.json").write_text(json.dumps(manifest,sort_keys=True,indent=2))
def run(cmd,name,wd):
    proc=subprocess.run(cmd,cwd=wd,env=env,stdout=subprocess.PIPE,stderr=subprocess.STDOUT,
                        creationflags=getattr(subprocess,"CREATE_NO_WINDOW",0),timeout=120)
    (out/name).write_bytes(proc.stdout)
    if proc.returncode:
        print(proc.stdout.decode("utf-8",errors="replace")[-1400:])
        raise SystemExit(1)
    print(proc.stdout.decode("utf-8",errors="replace").strip().splitlines()[-1])
run(["dotnet","build","--disable-build-servers","-c","Release"],"build.log",project)
run(["dotnet",str(project/"bin/Release/net9.0/Probe.dll")],"checks.log",out)

