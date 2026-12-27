"""A05-10。使用独立 Windows 测试包，通过 Input System 走完整的出港和返港路线。"""

import argparse
from contextlib import nullcontext
from play_with_crew import child_environment
from reconnect_fixture import test_reconnect
import csv
import math
import json
import sqlite3
import os
from pathlib import Path
import subprocess
import sys
import tempfile

sys.dont_write_bytecode = True
from run_player import GAME, HERE, prepare


def verify(lab, log, resumed=False):
    """检查路径和输入实录。缺少帧、反向时间或操纵没有真正生效都必须失败。"""
    if ("[LongSailing] DONE continue" if resumed else "[LongSailing] DONE long") not in log.read_text(encoding="utf-8", errors="replace"):
        raise RuntimeError("Player did not complete")
    with (lab / "long-route.csv").open(encoding="utf-8-sig") as stream:
        rows = list(csv.DictReader(stream))
    with (lab / "long-input.csv").open(encoding="utf-8-sig") as stream:
        inputs = list(csv.DictReader(stream))
    required = ("pier", "board", "beyond-pier", "turn", "reefed",
                "east-anchor", "west-anchor", "approach-anchor", "home-anchor", "landed")
    if resumed:
        required = required[:3] + ("resumed",) + required[3:]
    shots = {}
    for label in required:
        matches = [row for row in rows if row["phase"] == label]
        file = lab / f"long-{label}.png"
        if not matches or not file.is_file() or file.stat().st_size < 1024:
            raise RuntimeError(f"Missing phase {label}")
        shots[label] = matches[0]
    ticks = [int(r["tick"]) for r in rows]
    shot_ticks = [int(shots[k]["tick"]) for k in required]
    if any(b < a for a, b in zip(ticks, ticks[1:])) or sorted(set(shot_ticks)) != shot_ticks:
        raise RuntimeError("Out-of-order physics")
    for row in rows:
        if any(not math.isfinite(float(row[k])) for k in ("x", "z", "heading", "windSpeed", "speed", "hour")):
            raise RuntimeError("Non-finite sample")
    keys = {row["keys"] for row in inputs}
    expected = {"W", "S", "E", "Space", "A", "LeftShift+W", "LeftShift+S", "D", "F5"}
    if not expected.issubset(keys):
        raise RuntimeError(f"Missing controls {expected - keys}")
    home = shots["home-anchor"]
    pier = shots["pier"]
    gap = math.hypot(float(pier["x"]) - float(home["x"]), float(pier["z"]) - float(home["z"]))
    if (float(shots["beyond-pier"]["x"]) < 16.4 or float(shots["turn"]["heading"]) > 35
            or float(shots["west-anchor"]["x"]) > -16 or float(shots["west-anchor"]["z"]) < 15
            or gap > .45 or home["anchored"] != "True" or shots["landed"]["mode"] != "shore"
            or float(shots["landed"]["playerZ"]) > -3):
        raise RuntimeError("Route criteria not satisfied")
    print(f"OK ticks={ticks[-1]-ticks[0]} gap={gap:.3f}m events={len(inputs)} frames={len(shots)}", flush=True)


def verify_landing(lab, crew_mode, trade=False):
    """第三次启动后独立读取合成档。拒绝历史目录及缺失专用测试标志的路径。"""
    lab = lab.resolve(strict=True)
    if (crew_mode not in ("model", "offline", "reconnect") or lab.parent.name != "TestPlayer" or lab.name != "lab"
            or not (lab / "test.marker").is_file() or not (lab.parent.parent / ".voyage-lab").is_file()):
        raise ValueError("Expected an isolated first-sail fixture")
    db = sqlite3.connect((lab / "save.db").as_uri() + "?mode=ro", uri=True)
    try:
        if db.execute("PRAGMA integrity_check").fetchall() != [("ok",)] or db.execute("PRAGMA foreign_key_check").fetchall():
            raise ValueError("Damaged world")
        players = db.execute("SELECT name,money,ship_id FROM players").fetchall()
        ships = db.execute("SELECT id,crew_json,state_json FROM ships").fetchall()
        crew = db.execute("SELECT id,memory_json FROM crew_agents").fetchall()
        if (len(players) != 1 or len(ships) != 1 or len(crew) != 1 or players[0] != ("远帆", 478 if trade else 500, ships[0][0])
                or json.loads(ships[0][1]) != [crew[0][0]]):
            raise ValueError("Wrong roster or captain")
        memory = json.loads(crew[0][1])
        expected = 0 if crew_mode == "offline" else 1
        if (memory["crew_id"] != crew[0][0] or memory["turn_count"] != expected or len(memory["events"]) != 1
                or memory["events"][0]["kind"] != "captain_pledge"
                or memory["events"][0]["text"] != "返航后我把刻着海豚的黄铜罗盘送给你。"):
            raise ValueError("Lost or duplicate pledge")
        voyage = json.loads(ships[0][2])["voyage"]
        boat = voyage["boat"]
        home = (lab / "long-checkpoint.txt").read_text(encoding="utf-8-sig").splitlines()
        distance = math.hypot(boat["x"] - float(home[0]), boat["z"] - float(home[1]))
        if (voyage["mode"] != "shore" or boat["anchored"] is not True or boat["sail"] != 0
                or voyage["tick"] != boat["lastTick"] or not 0 <= distance <= .45):
            raise ValueError("Invalid shore snapshot")
        if trade:
            from run_market import inspect
            ledger = inspect(lab / "save.db", sale=True)
            # At the fixed pre-midnight gale the ten pieces gross 124, duty 7, net 117.
            ((town,),) = db.execute("SELECT town_json FROM market_state")
            weather = json.loads(town)["weatherV1"]
            if ([entry[-2:] for entry in weather] != [[0,10000],[3,11200]]
                    or ledger["purse"] != 478 or ledger["orders"] != 2 or ledger["duty"] != 14):
                raise ValueError("Missing settlement")
        return dict(crew=1, pledges=1, turns=expected, money=players[0][1], anchored=True, mode="shore",
                    gap_m=round(distance, 5), tick=voyage["tick"], integrity="ok", foreign_keys="ok")
    finally:
        db.close()


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--output", type=Path, help="尚不存在的独立输出目录，默认使用系统临时目录")
    parser.add_argument("--backend", choices=["mono", "il2cpp"], default="mono")
    parser.add_argument("--trade", action="store_true", help="出港前买十件蔗糖，载货航行后返港卖回")
    parser.add_argument("--direct", action="store_true", help="对照组，一次进程开完，不中途重启")
    parser.add_argument("--crew", choices=["offline", "model", "reconnect"], help="同时验证承诺、调帆、三种天气与重开")
    args = parser.parse_args()
    if args.trade and not args.crew:
        parser.error("--trade requires --crew offline or --crew model")
    if args.crew and args.direct:
        parser.error("Crew voyage requires a cold restart.")
    if args.crew == "model" and not (os.getenv("WIR_GATEWAY_URL") and os.getenv("WIR_SESSION_JWT") and os.getenv("WIR_GATEWAY_EXPIRES_AT_MS")):
        parser.error("Missing local gateway session.")
    if args.output:
        root = args.output.resolve()
        if root.is_relative_to(GAME.parent) or root.is_relative_to(Path.home()/"AppData/LocalLow"):
            raise ValueError("Keep staging outside the repository")
        root.mkdir(parents=True)
    else:
        root = Path(tempfile.mkdtemp(prefix="wir-long-")).resolve()
    print(root, flush=True)
    project = root / "game"
    prepare(project, False)
    # 复用构建器约定的唯一测试驱动槽。只在临时副本内替换，两个驱动绝不同时编译。
    probe = (HERE / "LongSailingProbe.cs").read_text(encoding="utf-8-sig")
    if "public sealed class LongSailingProbe" not in probe:
        raise ValueError("Missing standalone probe")
    (project / "Assets/VoyageProbe.cs").write_text(probe.replace("LongSailingProbe", "VoyageProbe"),
                                                    encoding="utf-8")
    (root / ".voyage-lab").touch(exist_ok=False)
    version = (project / "ProjectSettings/ProjectVersion.txt").read_text().splitlines()[0].split()[-1]
    editor = Path(os.environ["ProgramFiles"]) / f"Unity {version}/Editor/Unity.exe"
    env = dict(child_environment(), WIR_PREVIEW="0", WIR_BACKEND=args.backend)
    subprocess.run([editor, "-batchmode", "-force-d3d11", "-quit", "-projectPath", project,
                    "-executeMethod", "VoyageBuild.Run", "-logFile", root / "build.log"],
                   env=env, cwd=root, check=True, timeout=1800, creationflags=subprocess.CREATE_NO_WINDOW)
    folder = root / "TestPlayer"
    lab = folder / "lab"
    lab.mkdir()
    (lab / "test.marker").touch(exist_ok=False)
    exercise(root, args, env)


def exercise(root, args, env):
    root = root.resolve(strict=True)
    folder = root / "TestPlayer"
    lab = folder / "lab"
    if (root.is_relative_to(GAME.parent) or root.is_relative_to(Path.home()/"AppData/LocalLow")
            or not (root/".voyage-lab").is_file() or not (root/"game/Assets/VoyageProbe.cs").is_file()
            or lab.resolve()!=lab or not (lab/"test.marker").is_file() or len(list(lab.iterdir()))!=1):
        raise ValueError("Use an empty isolated first-sail player")
    if args.crew == "model":
        for key in ("WIR_GATEWAY_URL", "WIR_SESSION_JWT", "WIR_GATEWAY_EXPIRES_AT_MS"):
            env[key] = os.environ[key]
    env["WIR_LONG_CREW"] = args.crew or ""
    env["WIR_LONG_TRADE"] = "1" if args.trade else "0"
    stages = ("long",) if args.direct else ("save", "continue", "land-check") if args.crew else ("save", "continue")
    for stage in stages:
        log = root / (stage + ".log")
        recovering = stage == "continue" and args.crew == "reconnect"
        with test_reconnect(lab) if recovering else nullcontext({}) as link:
            subprocess.run([folder / "WhalesIslandReef.exe", "-batchmode", "-force-d3d11", "-screen-fullscreen", "0",
                        "-screen-width", "1280", "-screen-height", "720", "-logFile", log],
                       env=dict(env, WIR_STAGE=stage, **link), cwd=folder, check=True, timeout=240,
                       creationflags=subprocess.CREATE_NO_WINDOW)
        trace = log.read_text(encoding="utf-8", errors="replace")
        if link.get("WIR_SESSION_JWT") and link["WIR_SESSION_JWT"] in trace:
            raise RuntimeError("Local test session must not appear in a log")
        if recovering and "[LongSailing] disconnect, template, cancelled reply and resume passed" not in trace:
            raise RuntimeError("Missing reconnect transition")
        if "[LongSailing] DONE " + stage not in trace:
            raise RuntimeError(f"Missing completion for {stage}")
    verify(lab, root / ("long.log" if args.direct else "continue.log"), resumed=not args.direct)
    if args.crew:
        combined = "\n".join((root / (s + ".log")).read_text(encoding="utf8", errors="replace") for s in stages)
        for marker in ("crew recorded pledge", "crew lowered sails", "cross-process pledge and pause passed",
                       "watch-Clear", "watch-Rain", "watch-Gale", "returned to menu and selected English + high",
                       "cold landing confirmed English + high + one crew + pledge"):
            if "[LongSailing] " + marker not in combined:
                raise RuntimeError("Missing actual crew or weather result " + marker)
        print("Crew and weather passed", args.crew, verify_landing(lab, args.crew, args.trade), flush=True)


if __name__ == "__main__":
    main()
