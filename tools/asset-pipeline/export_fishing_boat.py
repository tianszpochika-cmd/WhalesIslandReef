"""A04-05.1。将 Q01 船体、桅杆和帆转为独立的米制 FBX，共用单张颜色图集。"""

import argparse
import json
import math
import sys
from pathlib import Path

import bmesh
import bpy
from mathutils import Vector

sys.dont_write_bytecode = True
sys.path.insert(0, str(Path(__file__).resolve().parent))
import harbor_study as study

MODEL = "ship_fishing_hull_v1"
MAST = "ship_fishing_mast_v1"
SAIL = "ship_fishing_sail_v1"
SURFACE = "ship_fishing_v1"
ATLAS = SURFACE + "_albedo.png"


def profile(u, t, bulge=0.):
    """保持样板拼板结构，拓宽艏侧以避开已有行走甲板。"""
    x = study.skin(u, t).x
    sheer = .475 + .085 * (2*u-1)**2 + .085*u**5
    half = (.995 - .21*(1-u)**4) * (1-u**8)
    y = half * (.048 + .952*math.sin(t*1.39)**.76) + bulge
    keel = -.265 + .13*(2*u-1)**4
    return Vector((x, y, keel+(sheer-keel)*t**1.58))


def shell():
    study.hull(trim_only=True, profile=profile)
    rows = []
    for j in range(33):
        x, _, z = profile(j/32, 0)
        rows.append([(x, -.066, z), (x, .066, z), (x, .066, z+.04), (x, -.066, z+.04)])
    study.surface("Keel", rows, study.PITCH, closed=True)


def mast():
    """桅座位于船根 (0.75, 0.51, -0.05)。上部前支索与顶旗不随主帆收起。"""
    study.rod((0, 0, 0), (0, 0, 5.61), .077, study.SPAR, n=16, r2=.041)
    study.rod((0, 0, .005), (0, 0, .143), .113, study.CAP, n=16, r2=.097)
    study.rod((0, 0, .084), (0, 0, .117), .111, study.IRON, n=16)
    study.winding(0, 0, .17, .084, study.HEMP, 5, .012)
    study.winding(0, 0, 5.22, .055, study.HEMP, 7, .010)
    study.line((0, 0, 5.28), (1.48, .05, .19), .012, .053)
    study.line((0, 0, 5.225), (1.435, .05, .15), .006, .071)
    study.winding(1.48, .05, .15, .047, study.HEMP, 3, .011)
    study.rod((.012, 0, .76), (.166, 0, .76), .022, study.CAP)
    study.rod((.146, 0, .667), (.166, 0, .849), .017, study.IRON)
    study.winding(.112, 0, .714, .043, study.HEMP, 4, .009)
    study.line((.036, 0, 5.241), (.12, 0, .75), .007, .013)
    study.pennant()


def sail():
    """独立帆的底部位于甲板上方 2.11 m，旋转和收缩共用同一轴心。"""
    study.sail_panel()
    study.sail_patches()
    study.rod((.72, .212, 1.04), (-2.44, .30, 3.09), .037, study.SPAR, n=12, r2=.028)
    study.line(study.canvas(1, 1), (-2.39, .30, 3.052))
    study.line(study.canvas(0, 1), (.72, 0, 3.57))
    study.rod((.714, .034, 1.041), (-1.73, .082, 1.29), .029, study.SPAR, n=12, r2=.024)
    study.line(study.canvas(1, 0), (-1.69, .081, 1.287), .011, 0)
    for j in range(3):
        study.cord([(.649, -.038, 1.16+j*.018), (.66, .207, 1.06+j*.012),
                    (.74, .254, 1.021+j*.014), (.763, .193, 1.083+j*.018),
                    (.78, .034, 1.173+j*.022)], .011, study.HEMP)


def combine(model, sources, families, material):
    """烘焙每个部件的实际几何，导出单网格和共享材质槽。"""
    for ob in sources:
        if ob.name.startswith(("Sail repair", "Canvas", "Pennant")):
            # URP 默认背面剔除，给帆布和旗标很薄的真实厚度。
            mod = ob.modifiers.new("Cloth", 'SOLIDIFY')
            mod.thickness = .0015
            mod.offset = 0.
    bpy.context.view_layer.update()
    graph = bpy.context.evaluated_depsgraph_get()
    vertices, faces, uv = [], [], []
    fender = False
    for original in sources:
        if model == MODEL and original.name == "Hemp":
            fender = True
        if original.name == "Keel":
            fender = False
        evaluated = original.evaluated_get(graph)
        mesh = evaluated.to_mesh()
        mat = original.data.materials[0]
        if mat not in families:
            families.append(mat)
        band = families.index(mat)
        offset = len(vertices)
        points = [evaluated.matrix_world @ v.co for v in mesh.vertices]
        # 艉护舷改挂外侧，避免挡住靠岸一侧的跳板。
        if fender and points[0].x < 0:
            for p in points:
                p.y *= -1
        for p in points:
            if model == MODEL and original.name == "Spar":
                p.z = .78*p.z - .032
            # 护舷也计入靠泊宽度。临近外缘时仅压缩横向，避免超出碰撞边界。
            if model == MODEL and abs(p.y) > .82:
                p.y = math.copysign(.82 + .65*(abs(p.y)-.82), p.y)
            if original.name.startswith("Pennant"):
                p.x -= .72
                p.z += 1.62
        vertices.extend(points)
        bottom, top = min(v.z for v in points), max(v.z for v in points)
        for poly in mesh.polygons:
            # 依主要法线分区投影，水平面与端面分别避开退化 UV。
            normal = poly.normal
            axis = max(range(3), key=lambda i: abs(normal[i]))
            faces.append(tuple(offset+i for i in poly.vertices))
            for i in poly.vertices:
                p = points[i]
                s = (p.y if axis == 0 else p.x) / 5.1 + .5
                v = p.y/2.8 + .5 if axis == 2 else (p.z-bottom) / max(.21, top-bottom)
                if model == SAIL and original.name.startswith("Canvas"):
                    v = (p.z-.90)/2.7
                uv.append((s, (band+.12+.76*v)/16))
        evaluated.to_mesh_clear()
    if len(families) > 16:
        raise RuntimeError("Missing atlas space")
    x0, x1 = min(p.x for p in vertices), max(p.x for p in vertices)
    port = -min(p.y for p in vertices)
    starboard = max(p.y for p in vertices)
    z0, z1 = min(p.z for p in vertices), max(p.z for p in vertices)
    # Blender 的 −X 经 FBX/Unity 转换后成为 Unity +X。双轴换向保留三角形绕序。
    for p in vertices:
        if model == MODEL:
            p.x = 2.3 - 4.6*(p.x-x0)/(x1-x0)
            p.y *= -1.07 / (port if p.y < 0 else starboard)
        elif model == SAIL:
            p.x = .72 - p.x
            p.y *= -1
            p.z = (p.z-z0) * 3.11/(z1-z0)
        else:
            p.x *= -1
            p.y *= -1
    result = study.geometry(model, vertices, faces, material)
    layer = result.data.uv_layers.new(name="UVMap")
    layer.data.foreach_set("uv", [c for pair in uv for c in pair])
    bm = bmesh.new()
    bm.from_mesh(result.data)
    bmesh.ops.recalc_face_normals(bm, faces=list(bm.faces))
    bmesh.ops.triangulate(bm, faces=list(bm.faces))
    bm.to_mesh(result.data)
    bm.free()
    result.data.update()
    return result


def render_atlas(materials, out):
    """沿长边保留木纹，16 条纹带各留 12% 间隙以缓解 Mipmap 串色。"""
    for ob in list(study.SCENE.objects):
        ob.hide_render = True
    for i, mat in enumerate(materials):
        graph = mat.node_tree
        if mat == study.CLOTH or mat == study.SPAR:
            # UV 图集将 3–6 米高的帆桅压进同一条带，补偿垂向纹理密度。
            scale = graph.nodes.get("Vector Math")
            scale.inputs[1].default_value[2] *= 10
        emissive = graph.nodes.new("ShaderNodeEmission")
        graph.links.new(emissive.outputs[0], graph.nodes["Material Output"].inputs["Surface"])
        for owner, source, destination in study.DETAILS:
            if owner == graph and destination.name == "Base Color":
                graph.links.new(source, emissive.inputs["Color"])
                break
        else:
            raise RuntimeError("Unbound pigment " + mat.name)
        a = -2.55 + 5.1*i/16
        b = a + 5.1/16
        study.geometry("Swatch", [(-2.55, 0, a), (2.55, 0, a), (2.55, 0, b), (-2.55, 0, b)],
                       [(0, 1, 2, 3)], mat)
    camera = bpy.data.cameras.new("Bake")
    camera.type = 'ORTHO'
    camera.ortho_scale = 5.1
    obj = bpy.data.objects.new("Bake", camera)
    scene = study.SCENE
    scene.collection.objects.link(obj)
    obj.location = (0, -6, 0)
    obj.rotation_euler = (math.pi/2, 0, 0)
    scene.camera = obj
    scene.render.engine = 'CYCLES'
    scene.cycles.samples = 1
    scene.cycles.use_denoising = False
    scene.cycles.max_bounces = 0
    scene.render.resolution_x = scene.render.resolution_y = 2048
    scene.render.resolution_percentage = 100
    scene.render.image_settings.file_format = 'PNG'
    scene.render.image_settings.color_mode = 'RGB'
    scene.render.dither_intensity = 0
    scene.view_settings.view_transform = 'Standard'
    scene.render.filepath = str(out / ATLAS)
    bpy.ops.render.render(write_still=True)


def inspect_mesh(mesh):
    """独立核实三角形和颜色 UV 非退化，另记录各零件接缝。"""
    uv = mesh.uv_layers.active.data
    for tri in mesh.polygons:
        a, b, c = [uv[i].uv for i in tri.loop_indices]
        if tri.area <= 0 or abs((c-a).cross(b-a)) < 1e-12:
            raise RuntimeError(f"Degenerate triangle or UV {mesh.name}[{tri.index}]")
    if any(n.vector.length < .999 for n in mesh.corner_normals):
        raise RuntimeError(f"Invalid normal {mesh.name}")
    bm = bmesh.new()
    bm.from_mesh(mesh)
    edges = sum(e.is_boundary for e in bm.edges)
    # 只在检查副本焊接。若跨构件焊接源模型，贴合的板缝可能变成多重边。
    bmesh.ops.remove_doubles(bm, verts=list(bm.verts), dist=1e-6)
    audit = {"boundary_edges": edges, "after_weld_1um": {
        "boundary_edges": sum(e.is_boundary for e in bm.edges),
        "multi_face_edges": sum(len(e.link_faces) > 2 for e in bm.edges)}}
    bm.free()
    return audit


def preview(directory):
    """重新导入 FBX 和图集，按游戏中相同支点生成静态检查图。"""
    bpy.ops.wm.read_factory_settings(use_empty=True)
    scene = study.SCENE = bpy.context.scene
    image = bpy.data.images.load(str(directory / ATLAS))
    for model, offset in ((MODEL, (0, 0, 0)), (MAST, (-.75, .05, .51)), (SAIL, (-.75, .05, 2.62))):
        bpy.ops.import_scene.fbx(filepath=str(directory / (model + ".fbx")), use_anim=False)
        obj = bpy.context.selected_objects[0]
        obj.location = offset
        graph = obj.data.materials[0].node_tree
        tex = graph.nodes.new('ShaderNodeTexImage')
        tex.image = image
        shader = graph.nodes["Principled BSDF"]
        graph.links.new(tex.outputs[0], shader.inputs["Base Color"])
        shader.inputs["Roughness"].default_value = .72
    study.light_and_camera()
    scene.render.engine = 'CYCLES'
    scene.cycles.samples = 6
    scene.cycles.use_denoising = True
    scene.render.resolution_x = 1280
    scene.render.resolution_y = 720
    scene.render.resolution_percentage = 100
    scene.camera.location = (-3., 9.24, 3.5)
    scene.camera.data.lens = 27.
    scene.camera.data.dof.use_dof = False
    scene.camera.rotation_euler = (Vector((0, 0, 2.89))-scene.camera.location).to_track_quat('-Z', 'Y').to_euler()
    scene.view_settings.view_transform = "AgX"
    scene.view_settings.look = 'AgX - Medium High Contrast'
    scene.view_settings.exposure = -.2
    scene.render.filepath = str(directory / "boat-preview.png")
    bpy.ops.render.render(write_still=True)


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--directory", required=True, type=Path)
    parser.add_argument("--preview", action="store_true")
    args = parser.parse_args(sys.argv[sys.argv.index("--")+1:])
    if not bpy.app.background:
        raise RuntimeError("Use Blender --background")
    directory = args.directory.resolve()
    directory.mkdir(parents=True, exist_ok=True)
    bpy.ops.wm.read_factory_settings(use_empty=True)
    study.SCENE = bpy.context.scene
    study.DETAILS = []
    study.palette()
    materials = []
    shared = study.material(SURFACE, "ffffff")
    models = {MODEL: shell, MAST: mast, SAIL: sail}
    for model, builder in models.items():
        start = len(study.SCENE.objects)
        builder()
        obj = combine(model, list(study.SCENE.objects)[start:], materials, shared)
        bpy.ops.object.select_all(action='DESELECT')
        obj.select_set(True)
        bpy.context.view_layer.objects.active = obj
        bpy.ops.export_scene.fbx(filepath=str(directory / (model + ".fbx")), use_selection=True,
                                 object_types={'MESH'}, apply_unit_scale=True, apply_scale_options='FBX_SCALE_UNITS',
                                 bake_space_transform=True, axis_forward='-Z', axis_up='Y', bake_anim=False)
    report = {"blender": bpy.app.version_string, "bands": [m.name for m in materials]}
    render_atlas(materials, directory)
    for model in models:
        bpy.ops.wm.read_factory_settings(use_empty=True)
        bpy.ops.import_scene.fbx(filepath=str(directory / (model + ".fbx")), use_image_search=False, use_anim=False)
        (obj,) = list(bpy.context.scene.objects)
        world = [obj.matrix_world @ v.co for v in obj.data.vertices]
        low, high = [list(map(fn, zip(*world))) for fn in (min, max)]
        report[model] = {"min": low, "max": high, "triangles": len(obj.data.loop_triangles),
                         "uv": list(obj.data.uv_layers.keys()), "materials": list(obj.data.materials.keys())}
        print(model, report[model])
        if model == MODEL and any(abs(hi-lo-ref) > .001 for hi, lo, ref in zip(high, low, (4.6, 2.14))):
            raise RuntimeError("Scale drift")
        if not obj.data.uv_layers or list(obj.data.materials.keys()) != [SURFACE]:
            raise RuntimeError("Missing UV or slot")
        report[model]["mesh"] = inspect_mesh(obj.data)
        for loop in obj.data.uv_layers.active.data:
            if not (0 < loop.uv.x < 1 and 0 < loop.uv.y < 1):
                raise RuntimeError(f"Invalid UV {model}: {loop.uv}")
        if model == MODEL and abs(low[2]+.265) > .001:
            raise RuntimeError("Keel displacement")
        if model != MODEL and (abs(low[2]) > .001 or abs(high[2] - (5.61 if model == MAST else 3.11)) > .001):
            raise RuntimeError(f"Pivot displacement: {model}")
    (directory / "boat.json").write_text(json.dumps(report, indent=2) + "\n", encoding="utf-8")
    if args.preview:
        preview(directory)


if __name__ == "__main__":
    main()
