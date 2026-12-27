"""A07-09.1 Windows 市集交互。只作用于含专用标记的独立测试构建和本轮创建的合成世界。"""
import argparse
from contextlib import closing
import hashlib
import json
import os
from pathlib import Path
import shutil
import sqlite3
import subprocess
import tempfile
import time
import uuid

from play_with_crew import child_environment
from run_player import GAME, HERE, prepare


def instrument(project):
    probe = project / "Assets/VoyageProbe.cs"
    source = probe.read_text(encoding="utf-8-sig")
    marker = 'if (mode.StartsWith("crew-", StringComparison.Ordinal))'
    start = "IEnumerator Start()\n    {"
    state = project / "Assets/Scripts/Systems/Save/GameState.cs"
    detail = state.read_text(encoding="utf-8-sig")
    revision = "internal static string Revision { get; set; }"
    save = (state.parent / "SaveSystem.cs").read_text(encoding="utf-8-sig")
    if (source.count(marker) != 1 or source.count("sealed class VoyageProbe") != 1 or source.count(start) != 1
            or detail.count(revision) != 1 or project.resolve().is_relative_to(GAME.parent)
            or project.resolve().is_relative_to(Path.home() / "AppData/LocalLow")
            or not all(save.count(f'Path.Combine(Application.dataPath, "..", "lab", "{leaf}")') == 1
                       for leaf in ("save.db", "legacy.db"))):
        raise ValueError("Review isolated market test bindings before injecting")
    # 只在测试副本公开内存修订的读取入口。B 直接经 SaveSystem 提交，不渲染、不操作菜单。
    state.write_text(detail.replace(revision, revision + "\n        public static string MarketProbeRevision => Revision;"),
                     encoding="utf-8")
    probe.write_text(source.replace("sealed class VoyageProbe", "sealed partial class VoyageProbe")
                     .replace(start, start + '\n        if (mode == "market-stale-writer") '
                              '{ SaveInSecondProcess(); yield break; }')
                     .replace(marker, 'if (mode.StartsWith("market-", StringComparison.Ordinal)) '
                              'yield return MarketStage(); else ' + marker), encoding="utf-8")
    shutil.copyfile(HERE / "MarketProbe.cs", project / "Assets/MarketProbe.cs")


def inspect(db, sale):
    con = sqlite3.connect(db.as_uri() + "?mode=ro", uri=True)
    try:
        if con.execute("PRAGMA user_version").fetchone() != (3,) or con.execute("PRAGMA foreign_key_check").fetchall():
            raise ValueError("Schema or reference mismatch")
        if con.execute("PRAGMA integrity_check").fetchall() != [("ok",)]:
            raise ValueError("Broken test world")
        wallet, = con.execute("SELECT money FROM players").fetchall()
        cargo, state = con.execute("SELECT cargo_json,state_json FROM ships").fetchone()
        market, = con.execute("SELECT town_json FROM market_state").fetchone()
        town = json.loads(market)
        voyage = json.loads(state)["voyage"]
        if wallet[0] + town["cash"] + town["tax"] != 6500:
            raise ValueError("Captain + merchant + tax do not balance")
        if voyage["mode"] != "shore" or not voyage["boat"]["anchored"] or voyage["boat"]["cargo"] != (0 if sale else 180):
            raise ValueError("Boat inconsistent with dock and cargo")
        if json.loads(cargo) != ({} if sale else {"sugar": 10}) or town["stock"]["sugar"] != (42 if sale else 32):
            raise ValueError("Cargo or inventory not conserved")
        receipts = con.execute("SELECT side,item_id,units,gross,tax,delta FROM trade_receipts ORDER BY revision").fetchall()
        if (receipts[0] != (0, "sugar", 10, 132, 7, -139) or len(receipts) != (2 if sale else 1)
                or con.execute("SELECT count(*) FROM asset_postings").fetchone()[0] != len(receipts)
                or sum(r[5] for r in receipts) + 500 != wallet[0]
                or sum(r[4] for r in receipts) != town["tax"]):
            raise ValueError("Receipt list or amounts wrong")
        if sale and (receipts[-1][:3] != (1, "sugar", 10) or not 361 < wallet[0] < 500):
            raise ValueError("Unexpected resale")
        return dict(purse=wallet[0], merchant=town["cash"], duty=town["tax"], kg=voyage["boat"]["cargo"],
                    stock=town["stock"]["sugar"], orders=len(receipts))
    finally:
        con.close()


def stamp(db):
    """只读对照。合法空保存须更换修订，不能改变账本、玩家、船只、库存或角色记忆。"""
    with closing(sqlite3.connect(db.as_uri() + "?mode=ro", uri=True)) as con:
        con.execute("BEGIN")
        (owner, revision), = con.execute("SELECT player_id,revision FROM save_revision").fetchall()
        rows = [line for line in con.iterdump() if not line.startswith('INSERT INTO "save_revision"')]
        return owner, revision, hashlib.sha256("\n".join(rows).encode()).digest()


def stale_run(command, folder, db, log):
    """让 A 先进入报价界面，B 再执行一次游戏原生存档。B 退出且写入核验无误后 A 才能核单。"""
    token = uuid.uuid4().hex
    ready = db.with_name(f"market-stale-{token}.ready")
    saved = ready.with_suffix(".saved")
    env = dict(child_environment(), WIR_MARKET_SYNC=token)
    owner, previous, world = stamp(db)
    before = inspect(db, False)
    writer = log.with_name("market-stale-writer.log")
    with subprocess.Popen(command, env=dict(env, WIR_STAGE="market-stale"), cwd=folder,
                          creationflags=subprocess.CREATE_NO_WINDOW) as reader:
        try:
            deadline = time.monotonic() + 40
            while not ready.exists():
                if reader.poll() is not None or time.monotonic() >= deadline:
                    raise RuntimeError("Reader never reached market review")
                time.sleep(.08)
            if ready.read_text(encoding="utf-8-sig") != previous:
                raise RuntimeError("Reader did not start with the expected snapshot")
            other = subprocess.run([command[0], "-batchmode", "-nographics", "-logFile", writer],
                                   cwd=folder, env=dict(env, WIR_STAGE="market-stale-writer"),
                                   timeout=33, creationflags=subprocess.CREATE_NO_WINDOW)
            content = writer.read_text(encoding="utf-8", errors="replace")
            if other.returncode or "[Voyage] DONE market-stale-writer" not in content or "[Voyage] FAIL" in content:
                raise RuntimeError("Writer failed or did not save")
            new_owner, newest, after = stamp(db)
            if (not newest or newest == previous or new_owner != owner or after != world
                    or inspect(db, False) != before):
                raise RuntimeError("Expected one ordinary save, preserving world and ledger")
            committed = hashlib.sha256(db.read_bytes()).digest()
            saved.touch(exist_ok=False)
            reader.wait(timeout=65)
            if (hashlib.sha256(db.read_bytes()).digest() != committed or stamp(db) != (owner, newest, world)
                    or inspect(db, False) != before):
                raise RuntimeError("Returning to the menu or continuing changed the writer snapshot")
            return reader.returncode
        finally:
            if reader.poll() is None:
                reader.kill()
                reader.wait(timeout=10)
            ready.unlink(missing_ok=True)
            saved.unlink(missing_ok=True)


def run(root, stage, width):
    root = root.resolve(strict=True)
    folder = root / "TestPlayer"
    lab = folder / "lab"
    db = lab / "save.db"
    if (not (root / ".voyage-lab").is_file() or not (lab / "test.marker").is_file()
            or not (root / "game/Assets/MarketProbe.cs").is_file() or (lab / "legacy.db").exists()
            or root.is_relative_to(GAME.parent) or root.is_relative_to(Path.home() / "AppData/LocalLow")
            or db.resolve() != db or (folder / "WhalesIslandReef.exe").resolve().parent != folder):
        raise ValueError("Only isolated market builds")
    if stage not in STAGES or db.exists() == (stage == "market-buy"):
        raise ValueError("Wrong test stage or database state")
    if db.exists():
        inspect(db, False)
    if stage in ("market-fault", "market-nosave"):
        con = sqlite3.connect(db.as_uri() + "?mode=rw", uri=True)
        try:
            table = "players" if stage == "market-nosave" else "asset_postings"
            con.execute(f"CREATE TRIGGER no_post BEFORE INSERT ON {table} "
                        "BEGIN SELECT RAISE(ABORT,'test-only interrupted posting'); END")
            con.commit()
        finally:
            con.close()
    log = root / (stage + ".log")
    try:
        command = [folder / "WhalesIslandReef.exe", "-batchmode", "-force-d3d11", "-screen-fullscreen",
                   "0", "-screen-width", str(width), "-screen-height", str(width*9//16), "-logFile", log]
        if stage == "market-stale":
            result = stale_run(command, folder, db, log)
        else:
            result = subprocess.run(command, env=dict(child_environment(), WIR_STAGE=stage), cwd=folder,
                                    timeout=100, creationflags=subprocess.CREATE_NO_WINDOW).returncode
        content = log.read_text(encoding="utf-8", errors="replace")
        if result or "[Voyage] DONE " + stage + "\n" not in content or "[Voyage] FAIL" in content:
            raise RuntimeError(f"{stage} returned {result}. See {log}")
        print(stage, width, content.count("[Voyage] PASS"), inspect(db, stage == "market-sell"), flush=True)
    finally:
        if stage in ("market-fault", "market-nosave") and db.exists():
            con = sqlite3.connect(db.as_uri() + "?mode=rw", uri=True)
            try:
                con.execute("DROP TRIGGER IF EXISTS no_post")
                con.commit()
            finally:
                con.close()


STAGES = {"market-buy": 1280, "market-expired": 1920, "market-fault": 1280,
          "market-nosave": 1280, "market-stale": 1280, "market-sell": 1920}


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--output", type=Path)
    parser.add_argument("--backend", choices=("mono", "il2cpp"), default="mono")
    args = parser.parse_args()
    root = args.output.resolve() if args.output else Path(tempfile.mkdtemp(prefix="wir-port-")).resolve()
    if root.is_relative_to(GAME.parent) or root.is_relative_to(Path.home() / "AppData/LocalLow"):
        raise ValueError("Use a new build directory outside the game and saves")
    if args.output:
        root.mkdir(parents=True)
    print(root, flush=True)
    project = root / "game"
    prepare(project, False)
    instrument(project)
    (root / ".voyage-lab").touch(exist_ok=False)
    version = (project / "ProjectSettings/ProjectVersion.txt").read_text().splitlines()[0].split()[-1]
    editor = Path(os.environ["ProgramFiles"]) / f"Unity {version}/Editor/Unity.exe"
    env = dict(child_environment(), WIR_BACKEND=args.backend, WIR_PREVIEW="0")
    subprocess.run([editor, "-batchmode", "-quit", "-force-d3d11", "-projectPath", project,
                    "-executeMethod", "VoyageBuild.Run", "-logFile", root / "build.log"],
                   cwd=root, env=env, timeout=1800, check=True, creationflags=subprocess.CREATE_NO_WINDOW)
    lab = root / "TestPlayer/lab"
    lab.mkdir()
    (lab / "test.marker").touch(exist_ok=False)
    for stage, width in STAGES.items():
        run(root, stage, width)


if __name__ == "__main__":
    main()
