"""Compile only the local game rules and run one disposable shipyard ledger suite outside the project."""
import argparse
import hashlib
import json
import os
from pathlib import Path
import shutil
import subprocess


def run():
    parser = argparse.ArgumentParser(description=__doc__)
    here = Path(__file__).resolve().parent
    parser.add_argument("--repo", type=Path, default=here.parents[1])
    parser.add_argument("--out", type=Path, required=True)
    args = parser.parse_args()
    repo, out = args.repo.resolve(strict=True), args.out.resolve()
    if out.is_relative_to(repo) or out.is_relative_to(Path.home() / "AppData/LocalLow"):
        raise ValueError("New external directory required")
    out.mkdir(parents=True, exist_ok=False)
    (out / ".refit-book").touch(exist_ok=False)
    project = out / "project"
    project.mkdir()
    (project / "Checks.csproj").write_text("""<Project Sdk="Microsoft.NET.Sdk">
<PropertyGroup><OutputType>Exe</OutputType><TargetFramework>net9.0</TargetFramework>
<LangVersion>9</LangVersion><NuGetAudit>false</NuGetAudit><UseSharedCompilation>false</UseSharedCompilation>
<TreatWarningsAsErrors>true</TreatWarningsAsErrors></PropertyGroup>
<ItemGroup><None Update="sqlite3.dll" CopyToOutputDirectory="PreserveNewest" /></ItemGroup>
</Project>""", encoding="utf-8")
    (project / "NuGet.Config").write_text(
        "<configuration><packageSources><clear/></packageSources></configuration>", encoding="utf-8")
    assets = repo / "game/Assets"
    for src in (here / "RefitBookChecks.cs", here / "RefitReviewChecks.cs", repo / "tools/tale-check/Shim.cs", assets / "Plugins/x86_64/sqlite3.dll"):
        shutil.copyfile(src, project / src.name)
    for name in ("Systems", "Agent/AgentCore"):
        for f in (assets / "Scripts" / name).rglob("*.cs"):
            if f.name in ("AgentCoreTests.cs", "Bootstrap.cs"):
                continue
            target = project / f.relative_to(assets)
            target.parent.mkdir(parents=True, exist_ok=True)
            shutil.copyfile(f, target)
    manifest = {p.relative_to(project).as_posix(): hashlib.sha256(p.read_bytes()).hexdigest()
                for p in sorted(project.rglob("*.cs"))}
    (out / "sources.json").write_text(json.dumps(manifest, indent=2), encoding="utf-8")
    env = dict(os.environ, TEMP=str(out), TMP=str(out), TMPDIR=str(out), DOTNET_CLI_HOME=str(out),
               DOTNET_GENERATE_ASPNET_CERTIFICATE="0", DOTNET_NOLOGO="1", NUGET_PACKAGES=str(out / "packages"),
               DOTNET_CLI_TELEMETRY_OPTOUT="1")
    for name, cwd, argv in (("build", project, ["build", "-c", "Release", "--disable-build-servers"]),
                            ("run", out, [project / "bin/Release/net9.0/Checks.dll"])):
        with (out / (name + ".log")).open("xb") as stream:
            job = subprocess.run(["dotnet", *argv], cwd=cwd, env=env, check=False, timeout=240,
                                 stdout=stream, stderr=subprocess.STDOUT,
                                 creationflags=getattr(subprocess, "CREATE_NO_WINDOW", 0))
        text = (out / (name + ".log")).read_text(encoding="utf-8", errors="replace").strip()
        if job.returncode:
            raise RuntimeError(text[-1300:])
        print(text.splitlines()[-1], flush=True)


if __name__ == "__main__":
    run()
