"""A07-12 / A09-06. Real elapsed, five clean player launches, one synthetic save."""
import argparse
from datetime import datetime, timezone
import json
import os
from pathlib import Path
import shutil
import subprocess
import time

from book_results import snapshot, validate
from play_with_crew import child_environment
from run_islands import instrument, inspect, inspect_supplies, route_profile, WEATHER
from run_player import prepare, GAME, HERE

STAGES = ("island-out", "island-cove", "island-return", "book-share", "book-sail")


def edit(path, changes):
    text = path.read_text(encoding="utf-8-sig")
    for old, new, count in changes:
        if text.count(old) != count:
            raise ValueError(f"Review {path.name} before injecting {old}")
        text = text.replace(old, new)
    path.write_text(text, encoding="utf-8")


def probes(project):
    assets = project/"Assets"
    shutil.copyfile(HERE/"RealtimeProbe.cs", assets/"RealtimeProbe.cs")
    edit(assets/"VoyageProbe.cs", [
        ('var go = new GameObject("Probe")', 'BeginTrace(); var go = new GameObject("Probe")', 1),
        ("if (!done && Time.realtimeSinceStartup > 400)", "RecordFrame(); if (!done && Time.realtimeSinceStartup > 2200)", 1),
        ('Debug.Log("[Voyage] click ', 'TraceKey("click", name, pos.x, pos.y); Debug.Log("[Voyage] click ', 1),
        ("new KeyboardState(Key.Escape)); yield return Wait(2);",
         'new KeyboardState(Key.Escape)); TraceKey("press","Escape"); yield return Wait(2);', 1),
        ("new KeyboardState(k));", 'new KeyboardState(k)); TraceKey("press",k.ToString(),seconds);', 1),
    ])
    edit(assets/"IslandProbe.cs", [
        ("Time.timeScale = 35;", "", 2), ("Time.timeScale = 1;", "", 2),
        ("Time.maximumDeltaTime = .8f;", "", 1),
        ("pilot = new IslandPilot(from, to);", "route.AutoFlush = true; pilot = new IslandPilot(from, to);", 1),
        ("if (request.Weigh) Command", "TraceHelm(frame.Tick, request); if (request.Weigh) Command", 1),
        ("held = key;", 'if (held != key) TraceKey("move",key.ToString(),x,z); held = key;', 1),
        ("InputSystem.QueueStateEvent(keys, new KeyboardState());",
         'InputSystem.QueueStateEvent(keys, new KeyboardState()); TraceKey("stop","None");', 1),
        ('yield return Shot("ocean");', 'File.Copy(Path.Combine(root,"save.db"), Path.Combine(root,mode+"-ocean.db")); yield return Shot("ocean");', 1),
    ])
    edit(assets/"StoresProbe.cs", [
        ("Time.maximumDeltaTime = 2f;", "", 1), ("Time.timeScale = 100;", "", 1),
        ("Time.timeScale = 1;", "", 1),
    ])
    # The native paid-voyage branch must validate both ledger families without injection.
    book = (assets/"BookProbe.cs").read_text(encoding="utf-8-sig")
    if book.count('mode == "book-sail"') != 1 or "IslandTerms.AfterPay(1)" not in book:
        raise ValueError("Expected the native book-sail probe")


def isolated(path):
    return not (path.is_relative_to(GAME.parent) or path.is_relative_to(Path.home()/"AppData/LocalLow"))


def build(root):
    if not isolated(root):
        raise ValueError("Use a new independent test directory outside source and real saves")
    root.mkdir(parents=True)
    project = root/"game"
    prepare(project, False)
    instrument(project)
    probes(project)
    (root/".voyage-lab").touch(exist_ok=False)
    version = (project/"ProjectSettings/ProjectVersion.txt").read_text().splitlines()[0].split()[-1]
    editor = Path(os.environ["ProgramFiles"])/f"Unity {version}/Editor/Unity.exe"
    subprocess.run([editor, "-batchmode", "-quit", "-force-d3d11", "-projectPath", project,
                    "-executeMethod", "VoyageBuild.Run", "-logFile", root/"build.log"], cwd=root,
                   env=dict(child_environment(), WIR_BACKEND="mono", WIR_PREVIEW="0"),
                   timeout=1800, check=True, creationflags=subprocess.CREATE_NO_WINDOW)
    lab = root/"TestPlayer/lab"
    lab.mkdir()
    (lab/"test.marker").touch(exist_ok=False)


def verify(lab, stage):
    db = lab/"save.db"
    if stage.startswith("island-"):
        return {**inspect(lab, stage, required=WEATHER.source), **inspect_supplies(lab, stage)}
    if route_profile(db) != WEATHER or route_profile(lab/"island-return.db") != WEATHER:
        raise ValueError("Fresh runs require weather-based prices throughout")
    if stage == "book-share":
        return validate(snapshot(lab/"island-return.db"), db, stage)
    paid = snapshot(lab/"book-share.db")
    money, state, postings, crew, bank = snapshot(db)
    marks = state["passages"]["marks"]
    previous = paid[1]["passages"]["marks"]
    voyage = state["voyage"]
    rates = route_profile(lab/"book-share.db")
    if (rates != WEATHER or money != rates.share_after or len(marks) != 4 or marks[2]["payment"] != previous[2]["payment"]
            or postings != paid[2] or bank != paid[4] or len(crew) != 1 or not state["watch"]["captain"]
            or voyage["tick"] <= paid[1]["voyage"]["tick"] or voyage["mode"] != "helm" or voyage["boat"]["anchored"]):
        raise ValueError("Second departure or payroll mismatch")
    return dict(tick=voyage["tick"], silver=money, marks=len(marks), postings=len(postings))


def utc():
    return datetime.now(timezone.utc).isoformat()


def play(root, stage, report):
    folder = root/"TestPlayer"
    lab = folder/"lab"
    db = lab/"save.db"
    if (not isolated(root) or not (root/".voyage-lab").is_file() or not (lab/"test.marker").is_file()
            or not (root/"game/Assets/RealtimeProbe.cs").is_file() or (lab/"legacy.db").exists()
            or lab.resolve() != lab or db.resolve().parent != lab or stage not in STAGES
            or db.exists() == (stage == STAGES[0]) or (lab/(stage+".db")).exists()):
        raise ValueError("Unexpected player or save")
    log = root/(stage+".log")
    width = 1920 if stage == "island-cove" else 1280
    start = time.monotonic()
    record = dict(stage=stage, start=utc(), width=width, terms=WEATHER.source)
    print(stage, record["start"], "running", flush=True)
    report.append(record)
    try:
        result = subprocess.run([folder/"WhalesIslandReef.exe", "-batchmode", "-force-d3d11",
                                 "-screen-fullscreen", "0", "-screen-width", str(width),
                                 "-screen-height", str(width*9//16), "-logFile", log],
                                env=dict(child_environment(), WIR_STAGE=stage, WIR_STORES="1", WIR_LOSS="0",
                                         WIR_ISLAND_TERMS=WEATHER.source),
                                cwd=folder, timeout=2250, creationflags=subprocess.CREATE_NO_WINDOW)
        record.update(end=utc(), seconds=time.monotonic()-start, exit=result.returncode)
        trace = log.read_text(encoding="utf-8", errors="replace")
        if result.returncode or "[Voyage] DONE "+stage not in trace or "[Voyage] FAIL" in trace:
            raise RuntimeError(f"Inspect {log}")
        shutil.copyfile(db, lab/(stage+".db"))
        record.update(checks=trace.count("[Voyage] PASS"), size=db.stat().st_size, stats=verify(lab, stage))
        print(record, flush=True)
    finally:
        (root/"runtime.json").write_text(json.dumps(report, indent=2), encoding="utf-8")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--output", type=Path, required=True)
    root = parser.parse_args().output.resolve()
    print(utc(), "building", flush=True)
    build(root)
    records = []
    for stage in STAGES:
        play(root, stage, records)
    seconds = sum(stage["seconds"] for stage in records)
    print("Wall seconds:", round(seconds, 3), flush=True)
    if not 1800 <= seconds <= 3600:
        raise ValueError("Outside the 30-60 minute observation interval")


if __name__ == "__main__":
    main()
