"""A02-01 只读检查。将标准输出重定向到工程外，再比较两次结果。"""
import argparse
import json
from pathlib import Path
import re
import subprocess
import sys

def git(root, *args):
    return subprocess.check_output(
        ["git", "--no-optional-locks", "-c", "core.quotepath=false", *args], cwd=root
    ).decode("utf-8").splitlines()

def check(root):
    errors = []
    game = root / "game"
    config = game / "ProjectSettings"
    version = (config / "ProjectVersion.txt").read_text().splitlines()[0].split()[-1]
    settings = (config / "EditorBuildSettings.asset").read_text(encoding="utf-8")
    scenes = []
    for enabled, name, guid in re.findall(
        r"- enabled: (\d)\s+path: (.+?)\s+guid: (\w+)", settings
    ):
        file = game / name
        meta = Path(str(file) + ".meta")
        if (not file.is_file() or not meta.is_file() or not re.fullmatch(r"[0-9a-f]{32}", guid)
                or f"guid: {guid}" not in meta.read_text(encoding="utf-8-sig").splitlines()):
            errors.append(f"Invalid scene or GUID: {name}")
        scenes.append(dict(enabled=int(enabled), path=name, guid=guid))
    if [s["path"] for s in scenes if s["enabled"]][:3] != [
        f"Assets/Scenes/{name}.unity" for name in ("MainMenu", "Bootstrap", "InitialHarbor")
    ]:
        errors.append("Unexpected startup scenes")
    source = game / "AgentCore"
    target = game / "Assets/Scripts/Agent/AgentCore"
    names = sorted({p.name for d in [source, target] for p in d.glob("*.cs")})
    pairs = {}
    if not names:
        errors.append("AgentCore missing")
    for name in names:
        a, b = source / name, target / name
        if not (a.is_file() and b.is_file() and a.read_bytes() == b.read_bytes()):
            errors.append(f"AgentCore mismatch: {name}")
            pairs[name] = "different/missing"
        else:
            pairs[name] = "linked" if a.samefile(b) else "copy"

    font = "game/Assets/Resources/Fonts/ph_font_noto_sans_cjk_sc.otf"
    oid = git(root, "hash-object", "--no-filters", font)[0]
    raw_match = oid == git(root, "rev-parse", "HEAD:"+font)[0]
    status = git(root, "status", "--short", "--branch", "-uall")
    other = set(git(root, "diff", "HEAD", "--ignore-cr-at-eol", "--name-only"))
    # --name-only 不比较行内容。用 numstat 确认去掉 CR 后仍有差异的文件。
    stat = git(root, "diff", "HEAD", "--ignore-cr-at-eol", "--numstat", "--no-renames")
    changed = {line.split("\t", 2)[-1] for line in stat}
    eol = {l.split("\t", 1)[1]: l.split("\t", 1)[0].strip()
           for l in git(root, "ls-files", "--eol") if "\t" in l}
    saves = {}
    for product in ["Whalebone", "WhalesIslandReef"]:
        path = Path("AppData/LocalLow/Whalebone Studio") / product / "save.db"
        # 不用 SQLite 打开真档，避免建立日志、锁、迁移文件。
        saves[str(path)] = (Path.home()/path).is_file()
    return dict(head=git(root, "rev-parse", "HEAD")[0], project="game", unity=version,
                scenes=scenes, agentCore=pairs, saveCandidates=saves, status=status,
                crOnly={name: eol.get(name) for name in sorted(other-changed)},
                changesIgnoringCR=stat, lfs=git(root, "lfs", "ls-files"),
                fontRawMatchesHead=raw_match, errors=errors)

if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--root", type=Path, default=Path(__file__).resolve().parents[1])
    args = parser.parse_args()
    report = check(args.root.resolve())
    print(json.dumps(report, indent=2))
    sys.exit(1 if report["errors"] else 0)
