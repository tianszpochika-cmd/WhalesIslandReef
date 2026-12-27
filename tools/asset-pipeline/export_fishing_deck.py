"""A04-05.2。对已导出的船壳横向剖切，生成独立的贴边木甲板。"""

import argparse
import json
import math
import sys
from pathlib import Path

import bpy
from mathutils.bvhtree import BVHTree

HULL = Path("game/Assets/Art/Models/Ships/ship_fishing_hull_v1.fbx")
NAME = "ship_fishing_deck_v1"
SURFACE = "dock_planks"


def wood_hull():
    """图集第 0 至 4 带为船板。忽略内肋、钉、护舷和外擦条，以免误判净宽。"""
    bpy.ops.import_scene.fbx(filepath=str(HULL.resolve(strict=True)), use_anim=False, use_image_search=False)
    (obj,) = list(bpy.context.scene.objects)
    mesh = obj.data
    vertices = [obj.matrix_world @ v.co for v in mesh.vertices]
    uv = mesh.uv_layers.active.data
    planks = [tuple(f.vertices) for f in mesh.polygons if uv[f.loop_start].uv.y * 16 < 5]
    return BVHTree.FromPolygons(vertices, planks, all_triangles=True)


def extent(hull, x, side):
    hit = hull.ray_cast((-x, 0, .465), (0, side, 0), 2)[0]
    if hit is None:
        raise ValueError(f"Missing section at {x} m on side {side}")
    return hit.y


def deck(hull):
    """使用约 25 mm 站距，板端深入舷板 14 mm。甲板均高，桅座落在板上，不另挖开口。"""
    vertices, faces = [], []
    stations = 180
    for i in range(stations+1):
        x = -2.27 + 4.42*i/stations
        lo = extent(hull, x, -1) - .014
        hi = extent(hull, x, 1) + .014
        # 沿原船的 Blender −X 船艏方向延伸，转入 Unity 为 +X。
        vertices.extend([(-x, lo, .509), (-x, hi, .509), (-x, hi, .452), (-x, lo, .452)])
        if i == 0:
            faces.append((3, 2, 1, 0))
            continue
        for j in range(4):
            a, b = (i-1)*4+j, (i-1)*4+(j+1)%4
            faces.append((a, b, b+4, a+4))
    faces.append(tuple(range(len(vertices)-4, len(vertices))))
    mesh = bpy.data.meshes.new(NAME)
    mesh.from_pydata(vertices, [], faces)
    mesh.materials.append(bpy.data.materials.new(SURFACE))
    mesh.update()
    uv = mesh.uv_layers.new(name="UVMap")
    # 平铺横拼板自带板缝和钉孔，不切穿表面。U 沿长轴，边面另取厚度坐标。
    for f in mesh.polygons:
        for idx in f.loop_indices:
            x, y, z = mesh.vertices[mesh.loops[idx].vertex_index].co
            u = y if abs(f.normal.x) > .99 and abs(f.normal.y) < .001 else -x
            v = y if abs(f.normal.z) > .99 else z
            uv.data[idx].uv = (u/2.4 + .5, v/2.4 + .5)
    obj = bpy.data.objects.new(NAME, mesh)
    bpy.context.scene.collection.objects.link(obj)
    return obj


def verify(hull, path):
    bpy.ops.wm.read_factory_settings(use_empty=True)
    bpy.ops.import_scene.fbx(filepath=str(path), use_anim=False, use_image_search=False)
    (obj,) = list(bpy.context.scene.objects)
    mesh = obj.data
    world = [obj.matrix_world @ v.co for v in mesh.vertices]
    surface = BVHTree.FromPolygons(world, [tuple(f.vertices) for f in mesh.polygons])
    samples, worst = 0, 0.

    def check(x, y):
        nonlocal samples, worst
        p, n, _, _ = surface.ray_cast((-x, y, 1.), (0, 0, -1), 1.2)
        if p is None or n.z < .999:
            raise ValueError(f"Deck opening or flipped face at {x}, {y}")
        samples += 1
        worst = max(worst, abs(p.z-.509))

    for i in range(441):
        x = -2.26 + .01*i
        lo, hi = extent(hull, x, -1), extent(hull, x, 1)
        for j in range(17):
            check(x, lo+(hi-lo)*j/16)
    for i in range(36):
        check(.75+.113*math.cos(i*math.tau/36), .05+.113*math.sin(i*math.tau/36))
    if worst > .0001 or not mesh.uv_layers:
        raise ValueError("Deck height or UV error")
    return {"name": NAME, "blender": bpy.app.version_string, "triangles": len(mesh.loop_triangles),
            "coverage_rays": samples, "max_error_m": worst, "uv_m": 2.4,
            "min": list(map(min, zip(*world))), "max": list(map(max, zip(*world)))}


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--directory", type=Path, required=True)
    args = parser.parse_args(sys.argv[sys.argv.index("--")+1:])
    if not bpy.app.background:
        raise RuntimeError("Run with --background")
    target = args.directory.resolve()
    target.mkdir(exist_ok=True, parents=True)
    path = target / (NAME+".fbx")
    bpy.ops.wm.read_factory_settings(use_empty=True)
    hull = wood_hull()
    obj = deck(hull)
    bpy.ops.object.select_all(action='DESELECT')
    obj.select_set(True)
    bpy.context.view_layer.objects.active = obj
    bpy.ops.export_scene.fbx(filepath=str(path), use_selection=True, object_types={'MESH'},
                             apply_unit_scale=True, apply_scale_options='FBX_SCALE_UNITS', use_triangles=True,
                             bake_space_transform=True, axis_forward='-Z', axis_up='Y', bake_anim=False)
    result = verify(hull, path)
    print(result)
    (target / "deck.json").write_text(json.dumps(result, indent=2) + "\n", encoding="utf-8")


if __name__ == "__main__":
    main()
