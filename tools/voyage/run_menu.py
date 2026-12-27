"""A02-08/09。隔离 Windows Player 的真实输入模块与异常路径，绝不启动正式产品。"""
import argparse
import hashlib
import json
from contextlib import closing
import os
from pathlib import Path
import shutil
import sqlite3
import subprocess
import sys
import tempfile

sys.dont_write_bytecode = True
from run_player import GAME, prepare

HERE = Path(__file__).resolve().parent
LEGACY = {"v1_cancel": 1, "v2_cancel": 2, "unknown_v1": 1, "unknown_v2": 2,
          "v1_stale": 1, "backup_fault": 2, "migration": 1,
          "v1_upgrade": 1, "v2_upgrade": 2, "v2_replace": 2}
UPGRADES = ("v1_upgrade", "v2_upgrade")
STAGES = ("seed", "focus", "stale", *LEGACY, "corrupt", "future", "changed", "missing", "throw",
          "null", "return_fault", "replace")



def guard(root):
    folder = root.resolve()
    if (not (folder / ".voyage-lab").is_file() or folder.is_relative_to(GAME.parent)
            or folder.is_relative_to(Path.home() / "AppData/LocalLow")):
        raise ValueError("Missing isolated lab marker or invalid root")


def replace_once(path, old, new):
    text = path.read_text(encoding="utf-8-sig")
    if text.count(old) != 1:
        raise RuntimeError(f"Probe requires review: {path.name} {old}")
    path.write_text(text.replace(old, new), encoding="utf-8")


def instrument(project):
    """仅在 prepare 返回的隔离工程安装写入计数、命名路径和切场景故障。"""
    guard(project.resolve().parent)
    assets = project / "Assets"
    probe = (HERE / "MenuProbe.cs").read_text(encoding="utf-8-sig")
    (assets / "VoyageProbe.cs").write_text(probe.replace("MenuProbe", "VoyageProbe"), encoding="utf-8")
    save = assets / "Scripts/Systems/Save/SaveSystem.cs"
    if save.read_text(encoding="utf-8-sig").count('Path.Combine(Application.dataPath, "..", "lab",') != 2:
        raise RuntimeError("Missing test path overrides")
    entry = "public static void NewGame(NewGameParams p)\n        {"
    replace_once(save, entry, """public static string MenuDatabase => ResolveDbPath();
        public static string MenuLegacy => LegacyDbPath;
        public static int MenuWrites { get; private set; }
        """ + entry + "\n            MenuWrites++;")
    manager = assets / "Scripts/Core/GameManager.cs"
    replace_once(manager, '"Assets/Scenes/" + name + ".unity"', "VoyageProbe.ScenePath(name)")
    replace_once(manager, "SceneManager.LoadSceneAsync(name, LoadSceneMode.Single)", "VoyageProbe.Load(name)")
    builder = assets / "Editor/VoyageBuild.cs"
    replace_once(builder, "PlayerSettings.SetScriptingBackend(",
                 'PlayerSettings.companyName = "Whalebone Studio Menu Tests";\n        PlayerSettings.SetScriptingBackend(')


def build(root, backend):
    guard(root)
    project = root / "game"
    version = (project / "ProjectSettings/ProjectVersion.txt").read_text().splitlines()[0].split()[-1]
    editor = Path(os.environ["ProgramFiles"]) / f"Unity {version}/Editor/Unity.exe"
    env = dict(os.environ, WIR_PREVIEW="0", WIR_BACKEND=backend)
    subprocess.run([editor, "-batchmode", "-force-d3d11", "-quit", "-projectPath", project,
                    "-executeMethod", "VoyageBuild.Run", "-logFile", root / "build.log"],
                   env=env, cwd=root, check=True, timeout=1800, creationflags=subprocess.CREATE_NO_WINDOW)
    lab = root / "TestPlayer/lab"
    lab.mkdir()
    (lab / "test.marker").touch(exist_ok=False)


def digest(path):
    return hashlib.sha256(path.read_bytes()).hexdigest()


def check_db(con, version):
    schema = {"players", "ships", "crew_agents", "trait_defs", "ship_type_defs"}
    if version >= 2:
        schema.add("save_revision")
    if version >= 3:
        schema.update(("asset_postings", "trade_receipts", "market_state"))
    tables = con.execute("SELECT name FROM sqlite_schema WHERE type IN ('table','view') AND name NOT GLOB 'sqlite_*'")
    if ({name for name, in tables} != schema or con.execute("PRAGMA user_version").fetchone() != (version,)
            or con.execute("PRAGMA integrity_check").fetchall() != [("ok",)]
            or con.execute("PRAGMA foreign_key_check").fetchall()):
        raise RuntimeError(f"Unexpected v{version} test database")
    if version < 3:
        row = con.execute("SELECT state_json,supplies_json FROM ships").fetchone()
        if ({"weather_model", "survival"} & json.loads(row[0]).keys()
                or set(json.loads(row[1])) != {"water", "food"}
                or version == 2 and con.execute("SELECT revision FROM save_revision").fetchone()[0].startswith("supply1_")):
            raise RuntimeError("Legacy fixture still contains modern climate or supply fields")


def legacy_fixture(db, stage):
    """只改回放副本。v1 使用旧空记忆，v2 带可复核的单轮对话，两者都保留非默认资产。"""
    version = LEGACY[stage]
    with closing(sqlite3.connect(db.as_uri() + "?mode=rw", uri=True)) as con:
        check_db(con, 3)
        con.execute("BEGIN")
        # 用新建世界的一次性副本合成旧档。旧版只保存食水，不包含气象模型与补给流水。
        raw, stores = con.execute("SELECT state_json,supplies_json FROM ships").fetchone()
        state, supplies = json.loads(raw), json.loads(stores)
        if state.pop("weather_model", None) != 1 or "voyage" in state:
            raise RuntimeError("Expected a fresh Coastal seed without a voyage")
        if "survival" in state or set(supplies) != {"water", "food"}:
            raise RuntimeError("Do not downgrade a world with supply history")
        con.execute("UPDATE ships SET state_json=?", (json.dumps(state),))
        for table in ("asset_postings", "trade_receipts", "market_state"):
            con.execute("DROP TABLE " + table)
        if version == 1:
            con.execute("DROP TABLE save_revision")
            memory = {"summary": "", "events": []}
        else:
            memory = json.loads(con.execute("SELECT memory_json FROM crew_agents").fetchone()[0])
            turn = ["船长：靠港前检查桅杆。\n船员：明白。"]
            memory.update(turn_count=1, recent=turn, pending=turn)
        con.execute("UPDATE crew_agents SET memory_json=?", (json.dumps(memory, ensure_ascii=False),))
        con.execute("UPDATE players SET money=777")
        cargo = {"salt" if stage.startswith("unknown_") else "sugar": 15}
        con.execute("UPDATE ships SET hull=42, cargo_json=?", (json.dumps(cargo),))
        con.execute(f"PRAGMA user_version={version}")
        if stage == "migration":
            con.execute("""CREATE TRIGGER menu_fail BEFORE INSERT ON players
                           BEGIN SELECT RAISE(ABORT, 'test only'); END""")
        check_db(con, version)
        con.commit()
        return tuple(con.iterdump())


def check_legacy_result(db, stage, snapshot, backups):
    # SQLite 在线备份可能重写页头。对比整个逻辑库、schema 版本和完整性，不用字节相等代替备份核对。
    approved = stage in UPGRADES
    count = 1 if approved or stage in ("migration", "v2_replace") else 0
    if len(backups) != count:
        raise RuntimeError(f"Expected {count} new backups, got {len(backups)}")
    if not count:
        return
    with closing(sqlite3.connect(next(iter(backups)).as_uri() + "?mode=ro", uri=True)) as backup:
        check_db(backup, LEGACY[stage])
        if tuple(backup.iterdump()) != snapshot:
            raise RuntimeError("Backup differs from pre-approval save")
        if stage == "v2_replace":
            with closing(sqlite3.connect(db.as_uri() + "?mode=ro", uri=True)) as current:
                check_db(current, 3)
                old_ids = backup.execute("SELECT id, ship_id FROM players").fetchone()
                new_ids = current.execute("SELECT id, ship_id FROM players").fetchone()
                if old_ids[0] == new_ids[0] or old_ids[1] == new_ids[1]:
                    raise RuntimeError("Legacy world identity was reused")
        if not approved:
            return
        with closing(sqlite3.connect(db.as_uri() + "?mode=ro", uri=True)) as current:
            check_db(current, 3)
            state = json.loads(current.execute("SELECT state_json FROM ships").fetchone()[0])
            if "weather_model" in state or "survival" in state:
                raise RuntimeError("Upgrade silently rewrote the old climate or invented supply history")
            for query in ("SELECT id,name,money,ship_id FROM players",
                          "SELECT id,hull,crew_json FROM ships",
                          "SELECT id,name,role,culture,traits_json FROM crew_agents"):
                if current.execute(query).fetchall() != backup.execute(query).fetchall():
                    raise RuntimeError("Upgrade changed identity, assets or crew")
            opening, receipts = current.execute("SELECT opening_json,receipt_count FROM market_state").fetchone()
            money, hull, manifest = current.execute("SELECT money,hull,cargo_json FROM players,ships").fetchone()
            opening = json.loads(opening)
            if (money != 777 or hull != 42 or json.loads(manifest) != {"sugar": 15}
                    or (opening["money"], opening["hull"], opening["cargo"]) != (money, hull, json.loads(manifest))
                    or receipts != 0 or current.execute("SELECT 1 FROM trade_receipts").fetchone()
                    or current.execute("SELECT 1 FROM asset_postings").fetchone()):
                raise RuntimeError("Wrong opening assets or unexpected transaction")
            crew, raw = current.execute("SELECT id,memory_json FROM crew_agents").fetchone()
            memory = json.loads(raw)
            previous = json.loads(backup.execute("SELECT memory_json FROM crew_agents").fetchone()[0])
            if (memory["version"] != 1 or memory["crew_id"] != crew
                    or (LEGACY[stage] == 1 and (memory["turn_count"] or memory["summary"] or memory["events"]
                                                or memory["pending"] or memory["recent"]))
                    or (LEGACY[stage] == 2 and memory != previous)):
                raise RuntimeError("Upgrade did not preserve crew memory")


def check_first_supply_save(seed, db, created):
    """返主菜单前先正常保存。即使随后切场景失败，首次启用生存规则也应留下原 v3 起点。"""
    if len(created) != 1:
        raise RuntimeError("Expected one pre-supply backup")
    with closing(sqlite3.connect(seed.as_uri() + "?mode=ro", uri=True)) as original:
        check_db(original, 3)
        snapshot = tuple(original.iterdump())
    with closing(sqlite3.connect(next(iter(created)).as_uri() + "?mode=ro", uri=True)) as backup:
        check_db(backup, 3)
        if tuple(backup.iterdump()) != snapshot:
            raise RuntimeError("First-supply backup does not preserve the original v3 seed")
    with closing(sqlite3.connect(db.as_uri() + "?mode=ro", uri=True)) as current:
        check_db(current, 3)
        ship, raw = current.execute("SELECT id,state_json FROM ships").fetchone()
        state = json.loads(raw)
        world, supply = state["voyage"], state["survival"]
        if (state.get("weather_model") != 1 or supply["ship"] != ship or supply["people"] != 2
                or supply["tick"] != world["tick"] or supply["seed"] != world["seed"] or not supply["check"]):
            raise RuntimeError("First-supply commit has the wrong crew, climate or voyage")


def run_stage(root, stage):
    guard(root)
    folder = root / "TestPlayer"
    lab = folder / "lab"
    db, seed = lab / "save.db", lab / "seed.db"
    backups = lab / "Backups"
    if (lab.resolve() != root.resolve() / "TestPlayer/lab" or backups.resolve() != lab.resolve() / "Backups"
            or any(path.resolve() != lab.resolve() / path.name for path in (seed, db))):
        raise RuntimeError("Invalid menu test output binding")
    existing = set(backups.glob("*.db"))
    if (stage not in STAGES or not (root / ".voyage-lab").is_file()
            or not (lab / "test.marker").is_file() or db.exists() or (lab / (stage + ".db")).exists()
            or any(lab.glob("save.db-*")) or (lab / "legacy.db").exists()):
        raise RuntimeError("Expected fresh isolated menu lab")
    if stage not in ("seed", "missing"):
        shutil.copyfile(seed, db)
    if stage in LEGACY:
        snapshot = legacy_fixture(db, stage)
        if stage == "v1_stale":
            # v1 的修订号是玩家 ID。改变余额且不换 ID，确认逻辑必须察觉。
            different = lab / "outside-v1.db"
            shutil.copyfile(db, different)
            with closing(sqlite3.connect(different)) as con:
                con.execute("UPDATE players SET money=778")
                con.commit()
        if stage == "backup_fault":
            # 在任何一次正向升级之前，用不可作为目录的普通文件模拟备份目标故障。
            with backups.open("xb") as blocked:
                blocked.write(b"blocked")
    elif stage == "corrupt":
        db.write_bytes(b"synthetic damage")
    elif stage in ("future", "stale"):
        target = db
        if stage == "stale":
            target = lab / "outside.db"
            shutil.copyfile(seed, target)
        con = sqlite3.connect(target)
        try:
            if stage == "future":
                con.execute("PRAGMA user_version=999")
            else:
                con.execute("UPDATE save_revision SET revision='outside-change'")
            con.commit()
        finally:
            con.close()
    before = digest(db) if db.exists() else None
    log = root / (stage + ".log")
    env = {key: val for key, val in os.environ.items() if key not in ("WIR_GATEWAY_URL", "WIR_SESSION_JWT")}
    env["WIR_MENU_STAGE"] = stage
    result = subprocess.run([folder / "WhalesIslandReef.exe", "-batchmode", "-force-d3d11",
                             "-screen-fullscreen", "0", "-screen-width", "1280", "-screen-height", "720",
                             "-logFile", log], cwd=folder, env=env, timeout=90, creationflags=subprocess.CREATE_NO_WINDOW)
    text = log.read_text(encoding="utf-8", errors="replace")
    if result.returncode or f"[Menu] DONE {stage}" not in text or "[Menu] FAIL" in text:
        raise RuntimeError(f"Menu stage {stage} exited {result.returncode}, inspect {log}")
    if stage in LEGACY:
        if stage == "backup_fault":
            if backups.read_bytes() != b"blocked":
                raise RuntimeError("Backup failure damaged the blocking file")
            backups.rename(lab / "backup_fault.marker")
        check_legacy_result(db, stage, snapshot, set(backups.glob("*.db")) - existing)
    elif stage == "return_fault":
        check_first_supply_save(seed, db, set(backups.glob("*.db")) - existing)
    if stage == "missing":
        if db.exists():
            raise RuntimeError("Missing scene created a save")
    else:
        if stage == "stale":
            before = digest(lab / "outside.db")
        if stage == "v1_stale":
            before = digest(lab / "outside-v1.db")
        if stage == "changed":
            before = hashlib.sha256(b"synthetic damage").hexdigest()
        if stage in ("seed", "replace", "v2_replace", "return_fault"):
            con = sqlite3.connect(db.as_uri() + "?mode=ro", uri=True)
            try:
                check_db(con, 3)
                state = json.loads(con.execute("SELECT state_json FROM ships").fetchone()[0])
                if state.get("weather_model") != 1:
                    raise RuntimeError("A new game must retain Coastal weather")
                records = con.execute("SELECT name,money FROM players").fetchall()
                expected = "新船长" if stage in ("replace", "v2_replace") else "归帆"
                if records != [(expected, 500)]:
                    raise RuntimeError("Unexpected new snapshot")
            finally:
                con.close()
        elif stage not in UPGRADES and digest(db) != before:
            raise RuntimeError("Failure or cancel modified previous snapshot")
        db.rename(lab / (stage + ".db"))
    print(stage, "OK", flush=True)


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--backend", choices=("mono", "il2cpp"), default="mono")
    parser.add_argument("--output", type=Path, help="仓库外尚不存在的独立输出目录")
    args = parser.parse_args()
    root = args.output.resolve() if args.output else Path(tempfile.mkdtemp(prefix="wir-menu-")).resolve()
    if root.is_relative_to(GAME.parent) or root.is_relative_to(Path.home() / "AppData/LocalLow"):
        raise ValueError("Keep staging outside the repository and player data")
    if args.output:
        root.mkdir(parents=True)
    print(root, flush=True)
    project = root / "game"
    prepare(project, False)
    (root / ".voyage-lab").touch(exist_ok=False)
    instrument(project)
    build(root, args.backend)
    for stage in STAGES:
        run_stage(root, stage)


if __name__ == "__main__":
    main()
