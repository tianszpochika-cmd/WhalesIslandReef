"""A04-05. 在 Q01 原渔船主帆上制作可收折、可换舷的形态键。仅允许 Blender 后台运行。"""
import json
import math
import sys
from pathlib import Path

import bpy
from mathutils import Vector

sys.dont_write_bytecode = True
sys.path.insert(0, str(Path(__file__).resolve().parent))
import export_fishing_boat as boat
from export_fishing_boat import study


def build():
    bpy.ops.wm.read_factory_settings(use_empty=True)
    study.SCENE = bpy.context.scene
    study.DETAILS = []
    study.palette()
    shared = study.material(boat.SURFACE, "ffffff")
    materials = []
    # 按原导出器顺序分配 16 条色带。船壳和桅杆只用于恢复图集顺序。
    for model, builder in ((boat.MODEL, boat.shell), (boat.MAST, boat.mast), (boat.SAIL, boat.sail)):
        start = len(study.SCENE.objects)
        builder()
        sources = list(study.SCENE.objects)[start:]
        obj = boat.combine(model, sources, materials, shared)
    graph = bpy.context.evaluated_depsgraph_get()
    parts = []
    points = []
    for source in sources:
        evaluated = source.evaluated_get(graph)
        data = evaluated.to_mesh()
        first = len(points)
        points.extend(evaluated.matrix_world @ v.co for v in data.vertices)
        parts.append((source.name, range(first, len(points))))
        evaluated.to_mesh_clear()
    low = min(p.z for p in points)
    scale = 3.11 / (max(p.z for p in points) - low)
    assert len(points) == len(obj.data.vertices)
    for v, p in zip(obj.data.vertices, points):
        if (v.co - Vector((.72-p.x, -p.y, (p.z-low)*scale))).length > 1e-5:
            raise ValueError(f"Source topology mismatch {v.index}")
    print(low,scale, len(points), [m.name for m in materials])
    print([(name,len(indices)) for name,indices in parts[-16:]])
    return obj, parts, points, scale, low



def coordinates(p):
    """反解 harbor_study.canvas，保证帆布两面、补丁和包边共用褶线。"""
    u, v = .5, .5
    for _ in range(7):
        u = (.65 - p.x - .013*v)/(2.29+.67*v)
        v = (p.z - 1.03 - .26*u + .12*math.sin(math.pi*u))/(2.48-.79*u)
    return max(0., min(1., u)), max(0., min(1., v))


def rig(obj, parts, points, scale, low):
    obj.shape_key_add(name='Basis')
    reef, arc, reverse, wake, wave = [
        obj.shape_key_add(name=name, from_mix=False)
        for name in ('Reef', 'SpritArc', 'Backwind', 'LuffSin', 'LuffCos')]
    origin = Vector((0., 0., (1.04-low)*scale))
    angle = .545

    def rotated(p, a):
        q = p - origin
        return origin + Vector((q.x*math.cos(a)+q.z*math.sin(a), q.y, q.z*math.cos(a)-q.x*math.sin(a)))

    def folded(p):
        u, v = coordinates(p)
        # 低位帆脚贴下桁。收拢时保留四个横向布褶，缩短上缘投影，避免穿过斜撑。
        ridge = 4*math.tau*v + .63*math.sin(u*5.7)*math.sin(math.pi*v)
        x = (.72-p.x)-.55*u*v
        z = (1.04 + .249*x/2.444-low)*scale + .044 + (.194+.150*(1-u))*v
        z += .014*math.sin(math.pi*u)*math.cos(ridge)
        side = p.y - .24*math.sin(math.pi*u)*math.sin(math.pi*v)
        side += (.081+.025*u)*math.sin(ridge)*min(1., u*6.)
        return Vector((x, -side, z))

    def offset(original, target):
        return Vector((.72-original.x, -original.y, (original.z-low)*scale)) - target

    def sprit(index, q, weight):
        end = rotated(q, angle)
        reef.data[index].co += (end-q)*weight
        # 两个基向量精确重建圆弧，避免线性插值下撑杆缩短。
        arc.data[index].co += (rotated(q, angle*.5)-(q+end)*.5)*weight

    def tie(p, a, b):
        return max(0., min(1., (p-a).dot(b-a)/(b-a).length_squared))

    first_lash = next(n for n, (name, _) in enumerate(parts) if name.startswith('Lashing'))
    last_lash = max(n for n, (name, _) in enumerate(parts) if name.startswith('Lashing'))
    assert last_lash-first_lash == 20
    assert parts[-8][0].startswith('Spar') and parts[-5][0].startswith('Spar')
    checks = {}
    for n, (name, ids) in enumerate(parts):
        for i in ids:
            p = points[i]
            q = obj.data.vertices[i].co.copy()
            if n == len(parts)-8:
                sprit(i, q, 1.)
                checks['sprit'] = [ids.start, ids.stop]
            elif n == len(parts)-7:
                # 帆角与斜撑端的活索一端随帆、一端随杆。
                a = study.canvas(1, 1)
                t = tie(p, a, Vector((-2.39, .30, 3.052)))
                sprit(i, q, t)
                reef.data[i].co -= (1.-t)*offset(a, folded(a))
            elif n == len(parts)-6:
                # 升帆索上端绕桅顶不动，下端跟随最高帆圈。
                a = study.canvas(0, 1)
                t = tie(p, a, Vector((.72, 0., 3.57)))
                reef.data[i].co -= (1.-t)*offset(a, folded(a))
                reef.data[i].co += Vector((.038*t, .068*t, 0.))
            elif n == len(parts)-4:
                a = study.canvas(1, 0)
                t = tie(p, a, Vector((-1.69, .081, 1.287)))
                reef.data[i].co -= (1.-t)*offset(a, folded(a))
            elif n >= len(parts)-5:
                checks['boom'] = [parts[-5][1].start, parts[-5][1].stop]
            elif first_lash <= n <= last_lash+1:
                # 帆圈的半径、绳径不变，逐个沿桅杆下滑。
                v = ((n-first_lash)//2)/10.
                a = study.canvas(0., v)
                reef.data[i].co.z -= offset(a, folded(a)).z
            else:
                u, v = coordinates(p)
                reef.data[i].co = folded(p)
                crown = math.sin(u*math.pi)*math.sin(v*math.pi)
                reverse.data[i].co.y += .48*crown
                # 后缘产生相位差，帆脚和帆头固定。相邻的补丁、缩帆带与布面同相。
                amplitude = .035*u*u*math.sin(v*math.pi)
                phase = 10.*v + 5.*u
                wake.data[i].co.y += amplitude*math.sin(phase)
                wave.data[i].co.y += amplitude*math.cos(phase)
    return checks


def export(out):
    out.mkdir(exist_ok=True, parents=True)
    obj, parts, points, scale, low = build()
    checks = rig(obj, parts, points, scale, low)
    bpy.ops.object.select_all(action='DESELECT')
    obj.select_set(True)
    bpy.context.view_layer.objects.active = obj
    dst = out/(boat.SAIL+'.fbx')
    bpy.ops.export_scene.fbx(filepath=str(dst), use_selection=True, use_mesh_modifiers=False,
                             object_types={'MESH'}, apply_unit_scale=True, apply_scale_options='FBX_SCALE_UNITS',
                             bake_space_transform=True, axis_forward='-Z', axis_up='Y', bake_anim=False)
    bpy.ops.wm.read_factory_settings(use_empty=True)
    bpy.ops.import_scene.fbx(filepath=str(dst), use_image_search=False, use_anim=False)
    mesh, = list(bpy.context.scene.objects)
    keys = mesh.data.shape_keys.key_blocks
    assert len(keys) == 6 and len(mesh.data.loop_triangles) == 43508
    report = {'blender': bpy.app.version_string, 'shapes': list(keys.keys()),
              'triangles': len(mesh.data.loop_triangles), 'vertices': len(mesh.data.vertices), 'tests': checks}
    (out/'reef-geometry.json').write_text(json.dumps(report, indent=2), encoding='utf-8')
    print(report)


if __name__ == '__main__':
    if not bpy.app.background:
        raise RuntimeError('Blender --background required')
    export(Path(sys.argv[sys.argv.index('--')+1]).resolve())
