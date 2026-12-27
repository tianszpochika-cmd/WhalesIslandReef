"""Recalculate a recorded route with the original C# boat, sea and weather in an external folder."""
import argparse
import json
import os
from pathlib import Path
import shutil
import sqlite3
import subprocess
from run_player import GAME, HERE
from run_islands import read_profile

NAV = ("WeatherFrame", "WeatherClock", "CoastalWater", "SeaSample", "SeaSampler", "VesselCommand",
       "VesselSnapshot", "FishingBoat", "HullDesign", "HullSurvey", "IslandChart", "PortAccess")
ECONOMY = ("Goods", "MarketWeather", "MarketRulesV1", "TradeContext", "TradeHold", "TradePort", "TradeQuote",
           "TradeReceipt", "TradeResult", "TradePost")
NAMES = ("island-out", "island-cove", "island-return")


def extract(db, orders, required):
    source = sqlite3.connect(db.resolve(strict=True).as_uri()+"?mode=ro&immutable=1", uri=True)
    try:
        ((text,),) = source.execute("SELECT state_json FROM ships")
        state = json.loads(text)
        if state["weather_model"] != 1 or state["survival"]["seed"] != 68:
            raise ValueError("Expected the seed-68 coastal fixture")
        rates = read_profile(source, orders=orders, required=required)
        rows = source.execute("SELECT issued,tick FROM trade_receipts ORDER BY revision").fetchall()
        if len(rows) != orders:
            raise ValueError("Unexpected extra trades")
        return state["voyage"]["boat"], rates.source, rows
    finally:
        source.close()


def compile_check(work):
    if work.is_relative_to(GAME.parent) or work.is_relative_to(Path.home()/"AppData/LocalLow"):
        raise ValueError("Use an independent clean working directory")
    project = work/"project"
    work.mkdir(parents=True)
    project.mkdir()
    shutil.copyfile(HERE/"HelmReplay.csproj.in", project/"HelmReplay.csproj")
    shutil.copyfile(HERE/"HelmReplay.cs", project/"HelmReplay.cs")
    for folder, names in (("Navigation", NAV), ("Economy", ECONOMY)):
        for name in names:
            file = name+".cs"
            shutil.copyfile(GAME/"Assets/Scripts/Systems"/folder/file, project/file)
    (project/"NuGet.Config").write_text("<configuration><packageSources><clear/></packageSources></configuration>")
    env = dict(os.environ, DOTNET_CLI_HOME=str(work), DOTNET_CLI_TELEMETRY_OPTOUT="1",
               DOTNET_GENERATE_ASPNET_CERTIFICATE="0", NUGET_PACKAGES=str(work/"packages"),
               DOTNET_SKIP_FIRST_TIME_EXPERIENCE="1", DOTNET_NOLOGO="1", TEMP=str(work), TMP=str(work))
    with (work/"build.txt").open("w", encoding="utf-8") as log:
        subprocess.run(["dotnet", "build", "--disable-build-servers", "-c", "Release"], cwd=project,
                       stdout=log, stderr=subprocess.STDOUT, env=env, timeout=180, check=True)
    return project/"bin/Release/net9.0/HelmReplay.dll", env


def recalculate(root, work, count=3):
    lab = root/"TestPlayer/lab"
    if (not (root/".voyage-lab").is_file() or not (lab/"test.marker").is_file()
            or root.is_relative_to(GAME.parent) or root.is_relative_to(Path.home()/"AppData/LocalLow") or not (
            root/"game/Assets/RealtimeProbe.cs").is_file() or lab.resolve() != lab):
        raise ValueError("Use a marked, isolated long voyage")
    if work.is_relative_to(root):
        raise ValueError("Keep recalculation outside recorded evidence")
    binary, env = compile_check(work)
    results = []
    previous = None
    terms = None
    for i, name in enumerate(NAMES[:count]):
        final, terms, prices = extract(lab/(name+".db"), (1, 3, 4)[i], terms)
        ocean, _, _ = extract(lab/(name+"-ocean.db"), (1, 1, 3)[i], terms)
        source = dict(prior=previous, ocean=ocean, final=final, terms=terms, prices=prices)
        path = work/(name+".json")
        path.write_text(json.dumps(source, allow_nan=False), encoding="utf-8")
        process = subprocess.run(["dotnet", binary, path, lab/(name+"-inputs.csv"), lab/(name+"-route.csv")],
                                 cwd=work, stdout=subprocess.PIPE, env=env, timeout=180, check=True)
        results.append(dict(stage=name, **json.loads(process.stdout)))
        previous = final
    return results


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--output", type=Path, required=True, help="Existing run")
    parser.add_argument("--work", type=Path, required=True, help="Nonexistent scratch folder")
    parser.add_argument("--legs", type=int, default=3, choices=[1, 2, 3])
    args = parser.parse_args()
    print(json.dumps(recalculate(args.output.resolve(strict=True), args.work.resolve(), args.legs), indent=2))
