"""A07-14.3. Use the local game code as read-only compiler input; all writes stay in a new external folder."""
import argparse
from pathlib import Path
import os
import subprocess
from xml.sax.saxutils import quoteattr


def test():
    parser = argparse.ArgumentParser(description=__doc__)
    here = Path(__file__).resolve().parent
    parser.add_argument("--repo", type=Path, default=here.parents[1])
    parser.add_argument("--out", type=Path, required=True)
    parser.add_argument("--host",action="store_true",help="Exercise the live save services with an isolated starting balance")
    args = parser.parse_args()
    repo = args.repo.resolve(strict=True)
    out = args.out.resolve()
    if out.is_relative_to(repo) or out.is_relative_to(Path.home() / "AppData/LocalLow"):
        raise ValueError("A fresh external test directory is required")
    out.mkdir(parents=True, exist_ok=False)
    (out / ".prize-book").touch(exist_ok=False)
    project = out / "project"
    project.mkdir()
    checks = "OutfitHostChecks.cs" if args.host else "PrizeBookChecks.cs"
    sources = [here / checks, repo / "tools/tale-check/Shim.cs"]
    for sub in ("Systems", "Agent/AgentCore"):
        directory = repo / "game/Assets/Scripts" / sub
        sources.extend(p for p in sorted(directory.rglob("*.cs")) if p.name not in {"Bootstrap.cs", "AgentCoreTests.cs"})
    compile_items = "\n".join("<Compile Include=" + quoteattr(str(p)) + " />" for p in sources)
    dll = quoteattr(str(repo / "game/Assets/Plugins/x86_64/sqlite3.dll"))
    (project / "Checks.csproj").write_text(f"""<Project Sdk="Microsoft.NET.Sdk">
<PropertyGroup><OutputType>Exe</OutputType><TargetFramework>net9.0</TargetFramework>
<LangVersion>9</LangVersion><NuGetAudit>false</NuGetAudit><UseSharedCompilation>false</UseSharedCompilation>
<EnableDefaultCompileItems>false</EnableDefaultCompileItems><TreatWarningsAsErrors>true</TreatWarningsAsErrors>
</PropertyGroup>
<ItemGroup>{compile_items}
<None Include={dll} Link="sqlite3.dll" CopyToOutputDirectory="PreserveNewest" /></ItemGroup>
</Project>""", encoding="utf-8")
    (project / "NuGet.Config").write_text(
        "<configuration><packageSources><clear/></packageSources></configuration>", encoding="utf-8")
    env = dict(os.environ, TEMP=str(out), TMP=str(out), TMPDIR=str(out), DOTNET_CLI_HOME=str(out),
               NUGET_PACKAGES=str(out / "packages"), DOTNET_GENERATE_ASPNET_CERTIFICATE="0", DOTNET_NOLOGO="1",
               DOTNET_CLI_TELEMETRY_OPTOUT="1")
    for name, cwd, argv in (("build", project, ["build", "-c", "Release", "--disable-build-servers"]),
                            ("run", out, [project / "bin/Release/net9.0/Checks.dll"])):
        with (out / (name + ".log")).open("xb") as log:
            job = subprocess.run(["dotnet", *argv], cwd=cwd, env=env, check=False, timeout=180,
                                 stdout=log, stderr=subprocess.STDOUT, creationflags=getattr(subprocess, "CREATE_NO_WINDOW", 0))
        message = (out / (name + ".log")).read_text(encoding="utf-8",errors="replace").strip()
        if job.returncode:
            raise RuntimeError(message[-1200:])
        print(name, message.splitlines()[-1], flush=True)


if __name__ == "__main__":
    test()
