"""A04-07.2 原创椰树。Blender 4.5 后台运行，--directory 指向全新输出目录。"""
import argparse
from math import cos, pi, sin, tau
from pathlib import Path
import random
import sys

import bpy
from mathutils import Vector as V
import numpy as np


MODEL = "palm_coconut_v1"
UP = V((0, 0, 1))


def atlas(path):
    """底部六格为环痕树皮，其余十格为不同叶龄、中脉与果皮。全图共用一个材质。"""
    size = 1024
    rng = np.random.default_rng(1675)
    row, col = np.indices((size, size), dtype=np.float32)
    u = col / size
    band = (row // 64).astype(int)
    t = (row % 64) / 64
    palette = np.array([[38, 79, 47], [54, 103, 48], [68, 118, 46], [94, 132, 47],
                        [120, 145, 55], [140, 152, 64], [149, 104, 49], [128, 128, 54],
                        [117, 146, 48], [179, 141, 57]], dtype=np.float32)

    def field(nx, ny):
        a = rng.standard_normal((ny, nx), dtype=np.float32)
        fx, fy = u * nx, row * (ny / size)
        x, y = fx.astype(int), fy.astype(int)
        dx, dy = fx - x, fy - y
        x1, y1 = (x + 1) % nx, (y + 1) % ny
        return ((a[y, x] * (1 - dx) + a[y, x1] * dx) * (1 - dy)
                + (a[y1, x] * (1 - dx) + a[y1, x1] * dx) * dy)

    fleck = rng.standard_normal(u.shape)
    shade = 4 * field(12, 70) + 4.7 * field(24, 436) + 2.5 * fleck
    shade += 12 * np.sin(u * pi) - 15 * (u ** 5) + 22 * np.exp(-((t - .5) / .045) ** 2)
    shade += 5 * np.sin(100 * t + 2 * np.sin(12 * u))
    rgb = palette[np.clip(band - 6, 0, 9)] + shade[:, :, None]
    sun = field(9, 43)
    bark = 10 * sun + 11 * field(108, 22) + 5 * fleck + 6 * field(25, 131)
    f = (row + .65 * field(9, 46) + .45 * field(37, 138)) / 13
    bark -= 35 * np.maximum(np.cos(f * tau), 0) ** 4
    bark += 14 * np.maximum(np.cos((f + .18) * tau), 0) ** 4
    rgb[:384] = (np.array([118, 87, 63]) + bark[:, :, None]
                 + np.clip(.8 * sun - 1, 0, 1)[:, :, None] * [8, 18, 12])[:384]
    # Blender 像素接口按线性光输入，写盘时再转换为 sRGB。
    c = np.clip(rgb / 255, 0, 1)
    pixels = np.ones((size, size, 4), dtype=np.float32)
    pixels[:, :, :3] = np.where(c <= .04045, c / 12.92, ((c + .055) / 1.055) ** 2.4)
    image = bpy.data.images.new(MODEL + "_albedo", width=size, height=size, alpha=False, float_buffer=True)
    image.pixels.foreach_set(pixels.ravel())
    image.filepath_raw = str(path)
    image.file_format = 'PNG'
    image.save()


class Palm:
    def __init__(self):
        self.rng = random.Random(1675)
        self.vertices, self.faces, self.uv = [], [], []

    def add(self, point, uv):
        self.vertices.append(tuple(point))
        self.uv.append(uv)
        return len(self.vertices) - 1

    @staticmethod
    def strip(slot, u, v):
        return (.012 + .976 * u, (slot + .12 + .76 * v) / 16)

    def tube(self, centers, radii, slot, sides, ridges=0):
        """沿曲线平移截面，避免扭结。树皮按真实高度映射，叶柄按自身长度映射。"""
        previous = []
        x = V((1, 0, 0))
        for j, (point, radius) in enumerate(zip(centers, radii)):
            tangent = (centers[min(j + 1, len(centers) - 1)] - centers[max(j - 1, 0)]).normalized()
            if abs(tangent.dot(x)) > .995:
                x = V((0, 1, 0))
            x = (x - tangent * x.dot(tangent)).normalized()
            if slot == 0 and j == 0:
                tangent, x = UP, V((1, 0, 0))
            y = tangent.cross(x)
            ring = []
            t = j / (len(centers) - 1)
            for i in range(sides + 1):
                p = i / sides
                a = tau * p
                r = radius * (1 + ridges * (sin(3 * a + .45) + .5 * sin(5 * a + 2 * t)))
                uv = (.008 + .984 * p, .005 + .363 * t) if slot == 0 else self.strip(slot, t, p)
                ring.append(self.add(point + r * (cos(a) * x + sin(a) * y), uv))
                if previous and i:
                    self.faces.append((previous[i-1], previous[i], ring[i], ring[i-1]))
            previous = ring

    @staticmethod
    def center(t):
        # 主干中段向海侧倾斜，接近树冠时再趋近竖直。
        return V((.82 * t + .18 * sin(1.4 * pi * t) - .125 * sin(tau * t),
                  .32 * t * t + .09 * sin(1.5 * pi * t), 5.04 * t))

    def trunk(self):
        levels = [(-.019, .347)]
        # 叶柄脱落后的隆起和收缩共享相邻环，保留完整侧面轮廓。
        for j in range(30):
            t = (j + self.rng.uniform(-.09, .09)) / 30
            r = .116 + .062 * (1 - t) + .14 * max(0, 1 - t * 7) ** 3
            r += .045 * max(0, (t - .89) * 9)
            levels.extend(((t, r + .011), (t + .007, r - .002), (t + .029, r)))
        levels.append((1.028, .086))
        self.tube([self.center(t) for t, _ in levels], [r for _, r in levels], 0, 14, .045)

    def blade(self, root, tangent, across, normal, side, length, width, slot, tip):
        """羽片独立折脊并沿外缘下垂，两面均有外向三角形，不依赖透明裁切或双面着色器。"""
        rng = self.rng
        bend = rng.uniform(.18, .32)
        sag = rng.uniform(.38, .76)
        sweep = rng.uniform(.33, .61) + tip * .21
        twist = rng.uniform(-.51, .51)
        positions = []
        uv = []
        for s, w in [(0, .52), (.42, 1), (.79, .67)]:
            pos = root + length * (across * (side * s * (.98 - .22 * tip))
                  + tangent * (sweep * s) + normal * (bend * sin(s * pi)) - UP * (sag * s * s))
            for k in [-1, 0, 1]:
                p = pos + tangent * (k * w * width)
                p += normal * ((.16 - .18 * abs(k) + twist * k * s) * width)
                positions.append(p)
                uv.append(self.strip(slot, s, (k + 1) / 2))
        positions.append(root + length * (across * (side * (.98 - .22 * tip)) + tangent * sweep - UP * sag))
        uv.append(self.strip(slot, 1, .5))
        faces = [(i, i+1, i+4, i+3) for i in (0, 1, 3, 4)] + [(6, 7, 9), (7, 8, 9)]
        for sign in (1, -1):
            base = len(self.vertices)
            for p, coords in zip(positions, uv):
                self.add(p + normal * (.00045 * sign), coords)
            for face in faces:
                order = face if side * sign > 0 else reversed(face)
                self.faces.append(tuple(base + i for i in order))

    def crown(self):
        rng = self.rng
        for i in range(19):
            q = i / 18
            a = i * 2.4 + rng.uniform(-.17, .17)
            out = V((cos(a), sin(a), 0))
            across = UP.cross(out)
            origin = self.center(1.025 - q * .06) + out * (.032 + .075 * q)
            elevation = 1.45 - 1.65 * q + rng.uniform(-.085, .085)
            curve = .97 + .58 * sin(pi * q) + rng.uniform(-.09, .12)
            length = 2.47 + .91 * sin(pi * q) + rng.uniform(-.22, .17)
            drift = rng.uniform(-.34, .34)

            def point(t):
                angle = elevation - curve * t
                return (origin + length / curve * (out * (sin(elevation) - sin(angle))
                        + UP * (cos(angle) - cos(elevation))) + across * (drift * t * t))

            steps = [j / 14 for j in range(15)]
            self.tube([point(t) for t in steps], [.005 + .049 * (1 - t) ** 1.55 for t in steps],
                      12 if i >= 17 else 13, 5)
            hue = rng.choice([8, 9, 10, 11] if q < .3 else [6, 7, 8, 9])
            if i == 18:
                hue = 12
            count = rng.randint(20, 25)
            for j in range(count):
                for side in (-1, 1):
                    # 风折缺口，在老叶中更常见。
                    if rng.random() < .015 + .038 * q:
                        continue
                    t = .125 + .84 * (j + rng.uniform(.1, .83)) / count
                    tangent = (point(t + .002) - point(t - .002)).normalized()
                    n = tangent.cross(across).normalized()
                    spread = (.14 + .43 * sin(pi * t) ** .76) * rng.uniform(.86, 1.13)
                    width = rng.uniform(.042, .062) * (1 - .46 * t ** 3)
                    slot = min(12, max(6, hue + rng.choice([0, 0, 0, 0, 1, -1])))
                    self.blade(point(t), tangent, across, n, side, spread, width, slot, t)

    def fruits(self):
        rng = self.rng
        for cluster in range(3):
            a = cluster * 2.11 + .25
            d = V((cos(a), sin(a), 0))
            s = UP.cross(d)
            stalk = self.center(.992)
            hub = stalk + d * .25 - UP * .16
            self.tube([stalk, stalk + d * .18, hub], [.04, .03, .026], 13, 6)
            for j in range(3):
                offset = s * ((j - 1) * .174) + d * (.147 if j == 1 else -.028)
                start = hub + offset * .75 - UP * rng.uniform(.04, .115)
                self.tube([hub, start], [.022, .013], 13, 5)
                axis = (offset * 1.85 - UP).normalized()
                factor = rng.uniform(.91, 1.1)
                self.tube([start + axis * (t * .272 * factor) for t in (0, .18, .44, .77, .94, 1)],
                          [factor * r for r in (.012, .077, .104, .084, .048, .004)],
                          rng.choice([14, 15]), 8, .084)

    def build(self):
        self.trunk()
        self.crown()
        self.fruits()
        mesh = bpy.data.meshes.new(MODEL)
        mesh.from_pydata(self.vertices, [], self.faces)
        mesh.update()
        if mesh.validate():
            raise ValueError("生成的网格有无效拓扑")
        uv = mesh.uv_layers.new(name="UVMap")
        for loop in mesh.loops:
            uv.data[loop.index].uv = self.uv[loop.vertex_index]
        obj = bpy.data.objects.new(MODEL, mesh)
        bpy.context.collection.objects.link(obj)
        obj.data.materials.append(bpy.data.materials.new(MODEL))
        bpy.context.view_layer.objects.active = obj
        obj.select_set(True)
        return obj


def inspect(directory, preview):
    bpy.ops.wm.read_factory_settings(use_empty=True)
    bpy.ops.import_scene.fbx(filepath=str(directory / (MODEL + ".fbx")), use_image_search=False, use_anim=False)
    scene = bpy.context.scene
    obj, = scene.objects
    mesh = obj.data
    world = [obj.matrix_world @ v.co for v in mesh.vertices]
    low, high = [list(map(fn, zip(*world))) for fn in (min, max)]
    print("PALM", len(mesh.loop_triangles), "triangles", low, high, mesh.uv_layers.keys(), mesh.materials.keys())
    if not (6.6 < high[2] < 7.65 and -.13 < low[2] < 0 and list(mesh.materials.keys()) == [MODEL]):
        raise ValueError("尺寸或材质槽异常")
    if not mesh.uv_layers or not all(0 < c < 1 for loop in mesh.uv_layers.active.data for c in loop.uv):
        raise ValueError("UV 缺失或越界")
    if not preview:
        return
    material = mesh.materials[0]
    material.use_nodes = True
    graph = material.node_tree
    tex = graph.nodes.new('ShaderNodeTexImage')
    tex.image = bpy.data.images.load(str(directory / (MODEL + "_albedo.png")))
    shader = graph.nodes["Principled BSDF"]
    graph.links.new(tex.outputs[0], shader.inputs["Base Color"])
    shader.inputs["Roughness"].default_value = .73
    bpy.ops.mesh.primitive_plane_add(size=200)
    floor = bpy.context.object
    sand = bpy.data.materials.new("PreviewSand")
    sand.diffuse_color = (.67, .445, .224, 1)
    floor.data.materials.append(sand)
    bpy.ops.object.light_add(type='SUN', location=(3, -3, 8))
    sun = bpy.context.object
    sun.data.energy = 5.0
    sun.data.angle = .064
    sun.rotation_euler = V((-.65, .35, -1)).to_track_quat('-Z', 'Y').to_euler()
    world = scene.world = bpy.data.worlds.new("PreviewSky")
    world.color = (.49, .73, .95)
    bpy.ops.object.camera_add(location=(4.8, -11, 2.7))
    scene.camera = bpy.context.object
    scene.camera.data.lens = 46
    scene.camera.rotation_euler = (V((.45, 0, 3.54)) - scene.camera.location).to_track_quat('-Z', 'Y').to_euler()
    scene.render.engine = 'CYCLES'
    scene.cycles.samples = 4
    scene.cycles.use_denoising = True
    scene.render.resolution_x = scene.render.resolution_y = 820
    scene.render.resolution_percentage = 100
    scene.view_settings.look = 'AgX - Medium High Contrast'
    scene.render.filepath = str(directory / "palm-preview.png")
    bpy.ops.render.render(write_still=True)


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--directory", type=Path, required=True)
    parser.add_argument("--preview", action="store_true")
    args = parser.parse_args(sys.argv[sys.argv.index("--") + 1:])
    if not bpy.app.background:
        raise RuntimeError("仅供 Blender 后台运行")
    directory = args.directory.resolve()
    directory.mkdir(parents=True, exist_ok=True)
    if any(directory.iterdir()):
        raise FileExistsError("请输出到空目录")
    bpy.ops.wm.read_factory_settings(use_empty=True)
    Palm().build()
    atlas(directory / (MODEL + "_albedo.png"))
    bpy.ops.export_scene.fbx(filepath=str(directory / (MODEL + ".fbx")), use_selection=True,
                             object_types={'MESH'}, apply_unit_scale=True, apply_scale_options='FBX_SCALE_UNITS',
                             bake_space_transform=True, axis_forward='-Z', axis_up='Y', bake_anim=False)
    inspect(directory, args.preview)


if __name__ == "__main__":
    main()
