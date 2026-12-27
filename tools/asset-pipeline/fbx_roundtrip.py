"""A04-02。通过 Blender 4.5 后台执行，在临时目录验证绑定姿势下的 FBX 往返。"""

import argparse
import copy
import json
import math
import sys
from pathlib import Path
from tempfile import TemporaryDirectory

import bpy

MODELS = Path("game/Assets/Art/Placeholder/Models")
SAMPLES = ("Ships/ph_ship_fishing.fbx", "Crew/ph_crew_male.fbx")
TOLERANCE = 0.0001


def pack(vector):
    return [round(v, 6) for v in vector]


def snapshot(path):
    """每次从空白场景导入，不将前一份材质或骨架混进结果。"""
    bpy.ops.wm.read_factory_settings(use_empty=True)
    scene = bpy.context.scene
    scene.unit_settings.system = 'METRIC'
    scene.unit_settings.scale_length = 1.
    bpy.ops.import_scene.fbx(filepath=str(path), use_anim=False, use_image_search=False)
    rows, points, warnings = {}, {}, []
    for obj in sorted(scene.objects, key=lambda o: o.name):
        m = obj.matrix_world
        row = rows[obj.name] = {
            "type": obj.type,
            "parent": obj.parent.name if obj.parent else None,
            "matrix": [pack(r) for r in m],
        }
        if min(obj.scale) <= 0 or abs(m.determinant()) < 1e-8:
            warnings.append(f"{obj.name}: reflected or singular transform")
        if max(abs(v - 1) for v in obj.scale) > TOLERANCE:
            warnings.append(f"{obj.name}: unapplied scale {pack(obj.scale)}")
        if obj.type == 'ARMATURE':
            row["bones"] = {b.name: b.parent.name if b.parent else None for b in obj.data.bones}
            points[obj.name] = [m @ b.head_local for b in sorted(obj.data.bones, key=lambda b: b.name)]
        if obj.type != 'MESH':
            continue
        mesh = obj.data
        world = points[obj.name] = [m @ v.co for v in mesh.vertices]
        if not world or not all(math.isfinite(x) for v in world for x in v):
            raise ValueError(f"{obj.name}: empty mesh or non-finite vertex")
        row["min_m"] = pack(map(min, zip(*world)))
        row["max_m"] = pack(map(max, zip(*world)))
        row["vertices"] = len(world)
        row["triangles"] = len(mesh.loop_triangles)
        row["bad_normals"] = sum(not (0.999 <= n.vector.length <= 1.001) for n in mesh.corner_normals)
        row["uv"] = list(mesh.uv_layers.keys())
        row["materials"] = [slot.name for slot in obj.material_slots]
        row["textures"] = [
            [slot.name, node.image.name, bool(node.image.packed_file or node.image.has_data)]
            for slot in obj.material_slots if slot.material and slot.material.use_nodes
            for node in slot.material.node_tree.nodes if node.type == 'TEX_IMAGE' and node.image
        ]
        row["collision_proxy"] = obj.name.lower().startswith(("ucx_", "ubx_", "usp_", "ucp_", "col_"))
        if row["bad_normals"]:
            warnings.append(f"{obj.name}: invalid normals")
        for key in ("uv", "materials", "textures"):
            if not row[key]:
                warnings.append(f"{obj.name}: no {key}")
        if any(not ok for _, _, ok in row["textures"]):
            warnings.append(f"{obj.name}: unresolved texture")
    if not any(row.get("collision_proxy") for row in rows.values()):
        warnings.append(f"{path.name}: no named collision proxy")
    if not any(r["type"] == 'MESH' for r in rows.values()):
        raise ValueError(f"{path.name}: no mesh")
    return rows, points, warnings


def compare(before, after):
    """使用带序号的世界坐标检查方向与尺寸，坐标轴互换或重排都需要人工复核。"""
    errors, deltas = [], {}
    for name in sorted(before[0].keys() | after[0].keys()):
        left, right = before[0].get(name), after[0].get(name)
        if not left or not right:
            errors.append(f"{name}: missing object")
            continue
        for key in sorted(left.keys() | right.keys()):
            if key not in ("matrix", "min_m", "max_m") and left.get(key) != right.get(key):
                errors.append(f"{name}: changed {key}")
        if name in before[1] and name in after[1]:
            delta = max(((a - b).length for a, b in zip(before[1][name], after[1][name])), default=0.)
            deltas[name] = round(delta, 8)
            if delta > TOLERANCE:
                errors.append(f"{name}: world space drift {delta:.6f} m")
    return errors, deltas


def check_negative_cases(snapshot_data):
    """只扰动内存副本。材质变化、骨骼重挂和毫米级位移都应报错。"""
    changed = copy.deepcopy(snapshot_data)
    mesh = next(name for name, r in changed[0].items() if r["type"] == "MESH")
    changed[1][mesh][0].y += .004
    changed[0][mesh]["materials"].append("Unexpected")
    expected = [f"{mesh}: changed materials", f"{mesh}: world space drift"]
    for name, row in changed[0].items():
        if row.get("bones"):
            child = next((b for b, parent in row["bones"].items() if parent), None)
            if child:
                row["bones"][child] = None
                expected.append(f"{name}: changed bones")
    found, _ = compare(snapshot_data, changed)
    if not all(any(err.startswith(key) for err in found) for key in expected):
        raise AssertionError(f"Expected {expected}, got {found}")
    return found


def audit(source, destination):
    before = snapshot(source)
    bpy.ops.export_scene.fbx(filepath=str(destination), axis_forward='-Z', axis_up='Y',
                             add_leaf_bones=False, bake_anim=False, use_mesh_modifiers=False)
    after = snapshot(destination)
    errors, deltas = compare(before, after)
    return {"objects": before[0], "after": after[0], "max_delta_m": deltas,
            "warnings": before[2], "errors": errors, "negative_checks": check_negative_cases(before)}


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--report", type=Path, required=True)
    parser.add_argument("--root", type=Path, default=Path.cwd())
    parser.add_argument("--strict", action="store_true", help="制作验收时连原资产缺陷一起拒绝")
    args = parser.parse_args(sys.argv[sys.argv.index("--") + 1:])
    if not bpy.app.background:
        raise RuntimeError("Only run with --background, the scene is reset for each import")
    if args.report.suffix != ".json" or args.report.resolve().is_relative_to((args.root / "game").resolve()):
        raise ValueError("Specify a JSON report outside game/")
    results = {}
    with TemporaryDirectory(prefix="WIR-A04-02-") as folder:
        for name in SAMPLES:
            source = (args.root / MODELS / name).resolve(strict=True)
            results[name] = audit(source, Path(folder) / source.name)
    report = {"blender": bpy.app.version_string, "axis": "-Z forward / Y up", "meters": 1,
              "tolerance_m": TOLERANCE, "animation": False, "assets": results}
    args.report.parent.mkdir(exist_ok=True, parents=True)
    args.report.write_text(json.dumps(report, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
    problems = [f"{name}: {msg}" for name, row in results.items()
                for msg in row["errors"] + (row["warnings"] if args.strict else [])]
    if problems:
        raise RuntimeError("\n".join(problems))
    print("A04-02 roundtrip OK")


if __name__ == "__main__":
    main()
