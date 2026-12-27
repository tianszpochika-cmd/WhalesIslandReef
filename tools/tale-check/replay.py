"""Stage external fixture files, run the port tale checks, and verify every named result."""
import argparse
import csv
from pathlib import Path
import os
import shutil
import subprocess
import tempfile
import xml.etree.ElementTree as ET

HERE = Path(__file__).resolve().parent
ROOT = HERE.parents[1]
AGENT = Path("game/Assets/Scripts/Agent")
SYSTEMS = Path("game/Assets/Scripts/Systems")


def stage(root, work):
    shutil.copyfile(HERE / "Checks.csproj.in", work / "Checks.csproj")
    for name in ("Shim.cs", "TaleReplayTests.cs"):
        shutil.copyfile(HERE / name, work / name)
    shutil.copyfile(root / "tools/voyage/IslandPilot.cs", work / "IslandPilot.cs")
    for relative in [AGENT / "HarborGatewayClient.cs", AGENT / "PortTaleSession.cs",
                     AGENT / "PortTaleTopic.cs", Path("game/Assets/Plugins/x86_64/sqlite3.dll")]:
        (work / relative).parent.mkdir(parents=True, exist_ok=True)
        shutil.copyfile(root / relative, work / relative)
    for relative in [AGENT / "AgentCore", SYSTEMS]:
        for source in (root / relative).rglob("*.cs"):
            path = work / source.relative_to(root)
            path.parent.mkdir(parents=True, exist_ok=True)
            shutil.copyfile(source, path)


def verify(path, output):
    tree = ET.parse(path)
    ns = {"s": "http://microsoft.com/schemas/VisualStudio/TeamTest/2010"}
    counter = tree.find("s:ResultSummary/s:Counters", ns)
    results = tree.findall("s:Results/s:UnitTestResult", ns)
    names = [case.get("testName") for case in results]
    expected = (HERE / "required.txt").read_text(encoding="utf-8").splitlines()
    if (not expected or len(expected) != len(set(expected)) or sorted(names) != sorted(expected)
            or any(case.get("outcome") != "Passed" for case in results)
            or any(counter.get(key) != str(len(expected)) for key in ("total", "executed", "passed"))
            or any(counter.get(key) != "0" for key in ("failed", "timeout", "error", "notExecuted", "aborted"))):
        raise ValueError("A named port tale case is missing, skipped, duplicated, or failed")
    with output.open("w", encoding="utf-8-sig", newline="") as stream:
        rows = csv.writer(stream)
        rows.writerow(("case", "status", "duration"))
        for case in sorted(results, key=lambda c: c.get("testName")):
            rows.writerow((case.get("testName"), case.get("outcome"), case.get("duration")))
    return len(expected)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--output", type=Path, help="new external directory for test reports")
    args = parser.parse_args()
    output = args.output.resolve() if args.output else Path(tempfile.mkdtemp(prefix="wir-tales-")).resolve()
    if output.is_relative_to(ROOT) or output.is_relative_to(Path.home() / "AppData/LocalLow"):
        raise ValueError("Choose an external location away from player data")
    if args.output:
        output.mkdir(parents=True, exist_ok=False)
    print("Evidence", output, flush=True)
    env = {k: v for k, v in os.environ.items() if not k.upper().startswith("WIR_")}
    env.update(TMP=str(output), TEMP=str(output), TMPDIR=str(output), DOTNET_CLI_TELEMETRY_OPTOUT="1")
    with tempfile.TemporaryDirectory(dir=output) as scratch:
        works = Path(scratch)
        stage(ROOT, works)
        env.update(TMP=scratch, TEMP=scratch, TMPDIR=scratch)
        with (output / "test.log").open("w", encoding="utf-8") as log:
            def run(cmd):
                subprocess.run(cmd, cwd=works, env=env, check=True, timeout=300,
                               creationflags=getattr(subprocess, "CREATE_NO_WINDOW", 0),
                               stdout=log, stderr=subprocess.STDOUT)
            run(["dotnet", "build", "Checks.csproj", "-c", "Release", "--nologo",
                 "--source", str(Path.home() / ".nuget/packages")])
            run(["dotnet", "test", "Checks.csproj", "-c", "Release", "--no-build", "--nologo",
                 "--results-directory", str(output), "--logger", "trx;LogFileName=tales.trx"])
    count = verify(output / "tales.trx", output / "tales.csv")
    print(f"Passed {count}/{count} isolated tests")


if __name__ == "__main__":
    main()
