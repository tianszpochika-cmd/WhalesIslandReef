"""从独立副本打包。默认测试键鼠事件、跨进程续档、短程返港及双档冲突。"""
import argparse
import os
from pathlib import Path
import shutil
import subprocess
import tempfile
import uuid

HERE = Path(__file__).resolve().parent
GAME = HERE.parents[1] / "game"


def prepare(project, preview):
    for folder in ("Assets", "Packages", "ProjectSettings"):
        shutil.copytree(GAME / folder, project / folder)
    assets = project / "Assets"
    shutil.copyfile(HERE / "VoyageBuild.cs", assets / "Editor/VoyageBuild.cs")
    if preview:
        return
    shutil.copyfile(HERE / "VoyageProbe.cs", assets / "VoyageProbe.cs")
    # 回放不能使用系统默认目录。变量声明变化时强制停止，避免意外回退。
    source = assets / "Scripts/Systems/Save/SaveSystem.cs"
    text = source.read_text(encoding="utf-8-sig")
    for key, leaf in [("DbPath", "save.db"), ("LegacyDbPath", "legacy.db")]:
        prop = "internal static string " + key + " { get; set; }"
        if text.count(prop) != 1:
            raise ValueError("Check save binding before starting player")
        text = text.replace(prop, prop + ' = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "lab", "' + leaf + '"));')
    source.write_text(text, encoding="utf-8")
    # 只向独立回放包注入登记第二名合成船员的窄入口。通过正常 Save 结算定员与补给。
    state = assets / "Scripts/Systems/Save/GameState.cs"
    text = state.read_text(encoding="utf-8-sig")
    marker = "internal static void PublishCrew(IEnumerable<CrewMember> crew) => Members.AddRange(crew);"
    if text.count(marker) != 1:
        raise ValueError("Check isolated crew setup before starting player")
    state.write_text(text.replace(marker, marker + """
        public static void AddPairProbeMember(CrewMember actor)
        {
            if (Members.Count != 1 || CurrentShip.CrewIds.Count != 1 || CurrentShip.CrewCapacity < 2 ||
                CurrentShip.CrewIds[0] != Members[0].Id || CurrentShip.CrewIds.Contains(actor.Id))
                throw new System.InvalidOperationException("Unexpected synthetic crew");
            CurrentShip.CrewIds.Add(actor.Id);
            PublishCrew(new[] { actor });
        }"""), encoding="utf-8")
    test_prefix = '"wir_test_' + uuid.uuid4().hex + "_"
    for name in ["Localization", "SettingsStore"]:
        path = assets / "Scripts/Gameplay/UI" / (name + ".cs")
        text = path.read_text(encoding="utf-8-sig")
        if '"wb_' not in text:
            raise ValueError("Check PlayerPrefs keys before starting player")
        path.write_text(text.replace('"wb_', test_prefix), encoding="utf-8")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--backend", choices=["mono", "il2cpp"], default="mono")
    parser.add_argument("--build-only", action="store_true", help="只生成回放包，留给专项输入驱动")
    parser.add_argument("--profile", action="store_true", help="加入仅测试副本可用的甲板渲染采样入口")
    parser.add_argument("--preview", action="store_true", help="生成无测试驱动的独立体验包，不自动启动")
    parser.add_argument("--output", type=Path, help="尚不存在的独立输出目录")
    args = parser.parse_args()
    if args.profile and (args.preview or not args.build_only):
        parser.error("--profile requires --build-only without --preview")
    if args.output:
        root = args.output.resolve()
        if root.is_relative_to(GAME.parent):
            raise ValueError("Keep staging outside the repository")
        root.mkdir(parents=True)
    else:
        root = Path(tempfile.mkdtemp(prefix="wir-voyage-"))
    print(root, flush=True)
    project = root / "game"
    prepare(project, args.preview)
    if args.profile:
        settings = project / "ProjectSettings/ProjectSettings.asset"
        data = settings.read_text(encoding="utf-8-sig")
        if data.count("enableFrameTimingStats:") != 1:
            raise ValueError("Review frame timing setting before profiling")
        settings.write_text(data.replace("enableFrameTimingStats: 0", "enableFrameTimingStats: 1"), encoding="utf-8")
        probe = project / "Assets/VoyageProbe.cs"
        code = probe.read_text(encoding="utf-8-sig")
        hook = 'if (mode.StartsWith("crew-", StringComparison.Ordinal))'
        if code.count(hook) != 1 or code.count("sealed class VoyageProbe") != 1:
            raise ValueError("Unexpected probe, check profiling extension")
        probe.write_text(code.replace("sealed class VoyageProbe", "sealed partial class VoyageProbe")
                         .replace(hook, 'if (mode == "timing") yield return ProfileDeck(); else ' + hook),
                         encoding="utf-8")
        shutil.copyfile(HERE / "DeckProfile.cs", project / "Assets/DeckProfile.cs")
    (root / ".voyage-lab").touch(exist_ok=False)
    version = (project / "ProjectSettings/ProjectVersion.txt").read_text().splitlines()[0].split()[-1]
    editor = Path(os.environ["ProgramFiles"]) / f"Unity {version}/Editor/Unity.exe"
    env = dict(os.environ, WIR_PREVIEW="1" if args.preview else "0", WIR_BACKEND=args.backend)
    subprocess.run([editor, "-batchmode", "-force-d3d11", "-quit", "-projectPath", project,
                    "-executeMethod", "VoyageBuild.Run", "-logFile", root / "build.log"],
                   env=env, cwd=root, check=True, timeout=1800, creationflags=subprocess.CREATE_NO_WINDOW)
    folder = root / ("Preview" if args.preview else "TestPlayer")
    player = folder / "WhalesIslandReef.exe"
    if not player.is_file():
        raise RuntimeError("Missing player")
    print(player, flush=True)
    if args.preview:
        return
    lab = folder / "lab"
    lab.mkdir()
    (lab / "test.marker").touch(exist_ok=False)
    if args.build_only:
        return
    for stage in ["seed", "return", "cold", "conflict"]:
        if stage == "return":
            shutil.copyfile(lab / "save.db", lab / "underway.db")
        if stage == "cold":
            (lab / "save.db").rename(lab / "landed.db")
            shutil.copyfile(lab / "underway.db", lab / "save.db")
        if stage == "conflict":
            shutil.copyfile(lab / "save.db", lab / "legacy.db")
        log = root / (stage + ".log")
        width, height = ("1920", "1080") if stage == "cold" else ("1280", "720")
        subprocess.run([player, "-batchmode", "-force-d3d11", "-screen-fullscreen", "0",
                        "-screen-width", width, "-screen-height", height, "-logFile", log],
                       cwd=folder, env=dict(env, WIR_STAGE=stage), check=True, timeout=110,
                       creationflags=subprocess.CREATE_NO_WINDOW)
        if "[Voyage] DONE " + stage not in log.read_text(encoding="utf-8", errors="replace"):
            raise RuntimeError("Incomplete player run " + stage)
        print(stage, "OK", flush=True)


if __name__ == "__main__":
    main()
