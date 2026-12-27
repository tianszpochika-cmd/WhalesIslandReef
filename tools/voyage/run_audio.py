"""A06-06。只在独立 Windows Mono Player 内测量游戏音轨，不读取或设置系统音量。"""
import argparse
import json
import os
from pathlib import Path
import re
import sqlite3
import hashlib
from contextlib import closing
import subprocess
import sys
import tempfile

sys.dont_write_bytecode = True
from run_player import GAME, prepare

HERE = Path(__file__).resolve().parent


def once(path, old, new):
    text = path.read_text(encoding="utf-8-sig")
    if text.count(old) != 1:
        raise ValueError("Check isolated probe binding in " + path.name)
    path.write_text(text.replace(old, new), encoding="utf-8")


def guard(root):
    root = root.resolve()
    if (root.is_relative_to(GAME.parent) or root.is_relative_to(Path.home() / "AppData/LocalLow")
            or not (root / ".voyage-lab").is_file()):
        raise ValueError("Expected isolated test build outside project and save directories")


def build(root):
    guard(root)
    project = root / "game"
    assets = project / "Assets"
    probe = (HERE / "AudioProbe.cs").read_text(encoding="utf-8-sig")
    (assets / "VoyageProbe.cs").write_text(probe.replace("AudioProbe", "VoyageProbe"), encoding="utf-8")
    save = assets / "Scripts/Systems/Save/SaveSystem.cs"
    if save.read_text(encoding="utf-8-sig").count('Path.Combine(Application.dataPath, "..", "lab",') != 2:
        raise RuntimeError("Missing both test path overrides")
    once(save, "internal static string ResolveDbPath()", """public static string AudioLabPath => ResolveDbPath();
        public static string AudioLegacyPath => LegacyDbPath;
        internal static string ResolveDbPath()""")
    # 仅在雨航建档进程更换初始种子。正式工程和已经落库的种子都不重写。
    once(assets / "Scripts/Gameplay/HarborVoyage.cs", "new WeatherClock(snapshot?.Seed ?? seed,",
         'new WeatherClock(snapshot?.Seed ?? (System.Environment.GetEnvironmentVariable("WIR_AUDIO_STAGE") '
         '== "rain-setup" ? 1 : seed),')
    # 只在临时工程给实际 PlayOneShot 调用附加观察日志，不改输入、音量、播放和混音逻辑。
    once(assets / "Scripts/Gameplay/HarborAudio.cs", "source.PlayOneShot(cue, gain);",
         '{ source.PlayOneShot(cue, gain); Debug.Log("[Audio] CUE " + source.name + " " + cue.name); }')
    once(assets / "Editor/VoyageBuild.cs", "PlayerSettings.SetScriptingBackend(",
         'PlayerSettings.companyName = "Whalebone Studio Audio Tests";\n        PlayerSettings.SetScriptingBackend(')
    version = (project / "ProjectSettings/ProjectVersion.txt").read_text().splitlines()[0].split()[-1]
    editor = Path(os.environ["ProgramFiles"]) / f"Unity {version}/Editor/Unity.exe"
    subprocess.run([editor, "-batchmode", "-force-d3d11", "-quit", "-projectPath", project,
                    "-executeMethod", "VoyageBuild.Run", "-logFile", root / "build.log"],
                   env=dict(os.environ, WIR_PREVIEW="0", WIR_BACKEND="mono"), cwd=root, check=True,
                   timeout=1800, creationflags=subprocess.CREATE_NO_WINDOW)
    lab = root / "TestPlayer/lab"
    lab.mkdir()
    (lab / "test.marker").touch(exist_ok=False)


def check_audio(text, stage):
    """同时核对实际音源采样、总输出、调用时序与静音阈值。避免只有 isPlaying 或音量属性通过。"""
    windows = {}
    for line in re.findall(r"^\[Audio\] WINDOW (.+)$", text, re.MULTILINE):
        key, *items = line.strip().split()
        if key in windows:
            raise RuntimeError(f"Duplicate audio window {key}")
        row = {}
        for item in items:
            name, value = item.split("=")
            row[name] = tuple(float(x.replace(",", ".")) for x in value.split("/"))
        windows[key] = row
    active = {"menu": ("Music", "Sea")}
    if stage == "dry":
        active.update({
            "settings_click": ("Interface",), "effects_only": ("Sea",), "music_only": ("Music",),
            "master_zero": (), "restored": ("Music", "Sea"), "harbor_clear": ("Harbor", "Wind", "Sea"),
            "paused": ("Sea",), "resumed": ("Sea",), "boards": ("Footsteps",),
            "set_sail": ("Vessel",), "reef": ("Vessel",), "weigh": ("Vessel",), "drop": ("Vessel",),
            "menu_again": ("Music", "Sea"),
        })
    elif stage == "dry-reopen":
        active.update(dry_cold=("Wind", "Sea"))
    elif stage == "rain-setup":
        active.update(boards=("Footsteps",))
    else:
        active.update(rain_cold=("Rain", "Wind", "Sea"), thunder=("Thunder", "Vessel"))
    if set(windows) != set(active):
        raise RuntimeError("Audio window set changed, review coverage")
    for label, names in active.items():
        row = windows[label]
        if row["blocks"][0] <= 0:
            raise RuntimeError(f"Listener DSP callback unavailable at {label}")
        if label != "master_zero" and not (row["mixPeak"][0] > .00001 and row["listenerRms"][0] > .000001):
            raise RuntimeError(f"Unexpected silent listener at {label}")
        for name in names:
            gain, peak, playing = row[name]
            if not (gain > 0 and peak > .00001 and playing == 1):
                raise RuntimeError(f"Silent source {name} at {label}")
    if stage == "dry":
        zero = windows["master_zero"]
        if (zero["mixPeak"][0] != 0 or zero["listenerRms"][0] != 0
                or windows["effects_only"]["Music"][1] > .0002 or windows["music_only"]["Sea"][1] > .0002):
            raise RuntimeError("Muted audio is leaking")
        if windows["harbor_clear"]["Rain"][1] > .0002 or windows["menu_again"]["Harbor"][1] > .0002:
            raise RuntimeError("Unexpected environment leakage")
    clips = set(re.findall(r"\[Audio\] LOOP \w+ (\w+) channels=2 state=Loaded", text))
    expected = {"music_harbor_wake", "sea_wash_loop", "wind_rigging_loop", "rain_deck_loop", "harbor_loop"}
    if clips != expected:
        raise RuntimeError("Invalid loop bindings")
    return windows


def run(root, stage):
    guard(root)
    folder = root / "TestPlayer"
    lab = folder / "lab"
    db = lab / "save.db"
    if (stage not in ("dry", "dry-reopen", "rain-setup", "rain") or not (lab / "test.marker").is_file()
            or (lab / "legacy.db").exists() or db.exists() != (stage in ("dry-reopen", "rain"))
            or db.resolve() != db or any(lab.glob("save.db-*"))):
        raise ValueError("Unexpected lab contents")
    log = root / (stage + ".log")
    if log.exists():
        raise FileExistsError(log)
    env = {k: v for k, v in os.environ.items() if k not in ("WIR_GATEWAY_URL", "WIR_SESSION_JWT")}
    env["WIR_AUDIO_STAGE"] = stage
    result = subprocess.run([folder / "WhalesIslandReef.exe", "-batchmode", "-force-d3d11", "-screen-fullscreen", "0",
                             "-screen-width", "1280", "-screen-height", "720", "-logFile", log], cwd=folder,
                            env=env, timeout=135, creationflags=subprocess.CREATE_NO_WINDOW)
    text = log.read_text(encoding="utf8", errors="replace")
    if result.returncode or "[Audio] DONE " + stage not in text or "[Audio] FAIL" in text:
        raise RuntimeError(f"{stage} exited {result.returncode}. Inspect {log}")
    check_audio(text, stage)
    cues = re.findall(r"\[Audio\] CUE \w+ (\w+)", text)
    expected = {
        "dry": {"ui_click", "sail_snap", "rope_pull", "anchor_weigh", "anchor_drop",
                "step_plank_01", "step_plank_02", "step_plank_03"},
        "dry-reopen": set(),
        "rain-setup": {"sail_snap", "anchor_weigh"},
        "rain": {"thunder", "hull_creak"},
    }[stage]
    if not expected.issubset(cues):
        raise RuntimeError(f"Missing playback events {expected.difference(cues)}")
    if stage in ("dry-reopen", "rain") and any(
            n in cues for n in ("anchor_weigh", "anchor_drop", "sail_snap", "rope_pull")):
        raise RuntimeError("Cold load repeated ship actions")
    print(stage, "OK", "cues", cues, flush=True)


def inspect_voyage(root, seed):
    guard(root)
    lab = root / "TestPlayer/lab"
    src = lab / "save.db"
    if (not (lab / "test.marker").is_file() or not src.is_file() or src.resolve() != src
            or any(lab.glob("save.db-*"))):
        raise ValueError("Missing isolated underway save or pending journal")
    with closing(sqlite3.connect(src.as_uri() + "?mode=ro", uri=True)) as db:
        if db.execute("PRAGMA integrity_check").fetchall() != [("ok",)] or db.execute("PRAGMA foreign_key_check").fetchall():
            raise ValueError("Invalid audio save")
        ship, raw = db.execute("SELECT id,state_json FROM ships").fetchone()
        state = json.loads(raw)
        voyage, survival = state["voyage"], state["survival"]
        if (state.get("weather_model") != 1 or voyage["seed"] != seed or survival["seed"] != seed
                or survival["ship"] != ship or survival["tick"] != voyage["tick"] or not survival["check"]
                or voyage["mode"] != "helm" or voyage["boat"]["anchored"] or not 0 < voyage["boat"]["sail"] < 1):
            raise ValueError("Missing underway save, wrong model or inconsistent weather and supply records")
    return ship, hashlib.sha256(src.read_bytes()).digest()


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--output", type=Path, help="新的独立短路径，默认在系统临时目录中创建")
    args = parser.parse_args()
    root = args.output.resolve() if args.output else Path(tempfile.mkdtemp(prefix="wir-audio-")).resolve()
    if root.is_relative_to(GAME.parent) or root.is_relative_to(Path.home() / "AppData/LocalLow"):
        raise ValueError("Test path must be outside project and player data")
    if args.output:
        root.mkdir(parents=True)
    print(root, flush=True)
    prepare(root / "game", False)
    (root / ".voyage-lab").touch(exist_ok=False)
    build(root)
    run(root, "dry")
    dry = inspect_voyage(root, 68)
    run(root, "dry-reopen")
    if inspect_voyage(root, 68) != dry:
        raise ValueError("Reopening changed the fair-weather save")
    # 封存本次新建的独立晴航夹具，另一份雨航从新建、上船、操帆、起锚、F5 取得。
    src = root / "TestPlayer/lab/save.db"
    archive = src.with_name("dry.db")
    if archive.exists():
        raise FileExistsError(archive)
    src.rename(archive)
    run(root, "rain-setup")
    rainy = inspect_voyage(root, 1)
    if rainy[0] == dry[0]:
        raise ValueError("Rain needs a separate world")
    run(root, "rain")
    if inspect_voyage(root, 1) != rainy or hashlib.sha256(archive.read_bytes()).digest() != dry[1]:
        raise ValueError("Cold audio playback modified the saved worlds")


if __name__ == "__main__":
    main()
