"""A04-10。合并同一 Unity 副本中的场景依赖与本次构建清单，不访问发布服务。"""
import argparse
import csv
import hashlib
from pathlib import Path
import re


ITEM = re.compile(r"^\s*([\d.]+ [kmg]?b)\s+[\d.]+%\s+(Assets/.+)$", re.I)


def provenance(path):
    if path.endswith(".cs"):
        return "项目脚本"
    if path.startswith("Assets/Audio/Music/"):
        return "本机原创 Sound 样本，发行权待核"
    if path.startswith("Assets/Audio/SFX/"):
        return "项目合成，见 tools/audio"
    if (path.startswith(("Assets/Art/Models/Crew/", "Assets/Art/Textures/Crew/", "Assets/Art/Materials/Harbor/"))
            and Path(path).name.startswith(("crew_old_sailor_v1", "crew_captain_v1", "crew_trader_v1", "crew_tavern_keeper_v1"))):
        return "项目制作，见 tools/asset-pipeline，沿用骨架的来源另核"
    if path.startswith(("Assets/Art/Models/Animals/", "Assets/Art/Textures/Animals/",
                        "Assets/Art/Materials/Animals/", "Assets/Prefabs/Animals/")):
        return "项目制作，见 assets/source/animals 与 tools/asset-pipeline"
    if path.endswith("ph_crew_male.fbx"):
        return "既有角色，核对 Quaternius CC0 对应关系"
    if path.endswith(".otf"):
        return "既有字体，缺配套授权文本"
    if path.startswith(("Assets/Art/Models/Ships/", "Assets/Art/Models/Island/",
                        "Assets/Art/Textures/Ships/", "Assets/Art/Textures/Island/",
                        "Assets/Art/Textures/Harbor/")):
        return "项目制作，见 tools/asset-pipeline"
    if path.startswith("Assets/Plugins/"):
        return "本机原生依赖，发行来源待核"
    if "/Placeholder/" in path or Path(path).name.startswith("ph_"):
        return "占位目录/名称，逐项复核替换或保留"
    return "工程内引用，版本与发行来源待核"


def main(root, log, output):
    if not (root / ".voyage-lab").is_file():
        raise ValueError("Use an isolated build root")
    text = log.read_text(encoding="utf-8", errors="replace")
    marker = "Used Assets and files from the Resources folder, sorted by uncompressed size:"
    if text.count(marker) != 1 or "[VoyageBuild] Succeeded error=0" not in text:
        raise ValueError("Need one successful Windows build report")
    report, entries = text.split(marker)
    packed = {}
    for line in entries.splitlines():
        match = ITEM.match(line)
        if match:
            size, name = match.groups()
            packed.setdefault(name.rstrip(), []).append(size)
    if not packed:
        raise ValueError("Missing project assets in build log")
    with (root / "references.csv").open(encoding="utf-8-sig") as stream:
        assets = {item["asset"]: item for item in csv.DictReader(stream)}
    with (root / "missing.csv").open(encoding="utf-8-sig") as stream:
        problems = list(csv.DictReader(stream))
    if not assets or not any(a["scene_roots"] for a in assets.values()):
        raise ValueError("No active scene references")
    plugins = {(p.relative_to(root / "game")).as_posix() for p in (root / "game/Assets/Plugins").rglob("*.dll")}
    rows = []
    for path in sorted(assets.keys() | packed.keys() | plugins):
        ref = assets.get(path, {})
        source = (root / "game" / path).resolve()
        if (path in {"Assets/Resources/PerformanceTestRunInfo.json", "Assets/Resources/PerformanceTestRunSettings.json"}
                and not source.exists() and not ref and path in packed):
            # Unity 性能包的临时文本在构建后消失，仅接受同次日志有创建记录的两种文件。
            generated = re.search(r"\[TestRunBuilder\] Creating new file '" + re.escape(path)
                                  + r"' \((\d+) bytes\)", report)
            if not generated:
                raise ValueError("Missing build-time source " + path)
            imported = re.search("Start importing " + re.escape(path) + r" using Guid\(([a-f0-9]{32})\)", report)
            rows.append([path, imported.group(1) if imported else "", "", 1, "+".join(packed[path]),
                         int(generated.group(1)), "", 0, 0, "Unity 性能包临时生成，构建后无源件"])
            continue
        if not source.is_relative_to((root / "game/Assets").resolve()) or not source.is_file():
            raise ValueError("Missing local asset " + path)
        sha = hashlib.sha256(source.read_bytes()).hexdigest()
        if ref and ref["sha256"] != sha:
            raise ValueError("Changed source " + path)
        guid = re.search(r"^guid: (\w+)", Path(str(source)+".meta").read_text(encoding="utf-8-sig"), re.M)
        if guid is None or (ref and guid.group(1) != ref["guid"]):
            raise ValueError("Metadata mismatch " + path)
        roots = ref.get("scene_roots", "")
        ph = Path(path).name.startswith("ph_") or "/Placeholder/" in path
        unused = not roots and not ref.get("resources") == "1" and path not in packed and path.endswith(".mat")
        rows.append([path, guid.group(1), roots, ref.get("resources", ""), "+".join(packed.get(path, [])),
                     source.stat().st_size, sha, int(ph), int(unused), provenance(path)])
    output.mkdir(parents=True)
    with (output / "assets.csv").open("w", encoding="utf-8", newline="") as f:
        writer = csv.writer(f, lineterminator="\n")
        writer.writerow(["asset", "guid", "scene_roots", "resources", "uncompressed_build_size",
                         "source_bytes", "sha256", "placeholder_path", "unreferenced_material", "source_review"])
        writer.writerows(rows)
    (output / "missing.csv").write_bytes((root / "missing.csv").read_bytes())
    summary = [report.rsplit("Build Report", 1)[-1].strip(), "",
               f"project_build_entries={len(packed)} inventory={len(rows)} unresolved_yaml_guid={len(problems)}",
               f"placeholder_paths={sum(r[7] for r in rows)} material_review={sum(r[8] for r in rows)}"]
    (output / "summary.txt").write_text("\n".join(s.rstrip() for s in "\n".join(summary).splitlines())+"\n",
                                       encoding="utf-8")
    print(*summary[-2:], sep="\n")
    if problems:
        raise ValueError("Inspect unresolved references in missing.csv")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("root", type=Path)
    parser.add_argument("log", type=Path)
    parser.add_argument("output", type=Path)
    args = parser.parse_args()
    main(args.root, args.log, args.output)
