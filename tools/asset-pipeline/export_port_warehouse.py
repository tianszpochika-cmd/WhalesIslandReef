"""A04-07 港口仓屋。Blender 4.5 后台生成并回读，所有产物只写到 --directory 指定的空目录。"""
import argparse
import json
from math import cos, sin, tau
from pathlib import Path
import random
import sys

import bmesh
import bpy
from mathutils import Vector as V
from mathutils.bvhtree import BVHTree
import numpy as np


MODEL = "house_port_warehouse_v1"
TEXTURE = MODEL + "_albedo.png"
RES = 2048
X, Y, Z = (V(v) for v in ((1, 0, 0), (0, 1, 0), (0, 0, 1)))
O = V((0, 0, 0))
TIMBER = {"post": "724128", "rafter": "9F6038", "oak": "B7804B", "board": "935A39",
          "verde": "23716D", "marine": "15575A", "honey": "DB9749", "deep": "4C3226"}
SHINGLE = ["934D30", "99593D", "A36440", "B06B43", "924E35", "975531", "AB5D39", "A96243"]
OTHER = {"strap": "3C3631", "brass": "D29A49", "twist": "BA8E51", "amber": "F1B45C"}
AREA = {name: (i % 2 * 1024, i // 2 * 128, 1024, 128) for i, name in enumerate(TIMBER)}
AREA.update({str(i): (i * 256, 512, 256, 512) for i in range(8)})
AREA.update({"lime": (0, 1024, 768, 768), "chalk": (768, 1024, 768, 768),
             "ochre": (1536, 1024, 512, 768), "stone": (0, 1792, 1024, 256)})
AREA.update({name: (1024 + i * 256, 1792, 256, 256) for i, name in enumerate(OTHER)})


def pigment(code):
    return np.array(list(bytes.fromhex(code)), dtype=np.float32)


def make_texture(file):
    """分配同一图集给独立门窗和主体。瓦片按顺水方向铺纹，灰浆颜色由石灰层和裸露石块混合。"""
    rng = np.random.default_rng(1675)
    sheet = np.ones((RES, RES, 4), dtype=np.float32)
    for key, (x0, y0, w, h) in AREA.items():
        margin = 8
        y, x = np.indices((h - 2*margin, w - 2*margin), dtype=np.float32)
        u, v = (x + .5) / (w - 2*margin), (y + .5) / (h - 2*margin)

        def noise(fx, fy):
            # 多频余弦插值。图集每块独立取样，避免同相位斑点。
            a = rng.standard_normal((fy+1, fx+1), dtype=np.float32)
            ix, iy = (u * fx).astype(int), (v * fy).astype(int)
            t = .5 - .5 * np.cos((u * fx - ix) * np.pi)
            s = .5 - .5 * np.cos((v * fy - iy) * np.pi)
            return (1-s) * ((1-t)*a[iy, ix] + t*a[iy, ix+1]) + s * ((1-t)*a[iy+1, ix] + t*a[iy+1, ix+1])

        fine = rng.standard_normal(u.shape, dtype=np.float32)
        bloom, speck = noise(9, 8), noise(w//6, h//6)
        value = 3.2 * fine + 3.7 * speck + 5.6 * bloom
        edge = np.minimum(np.minimum(u, 1-u), np.minimum(v, 1-v))
        if key in TIMBER:
            c = pigment(TIMBER[key])
            f = 16 * v + .28 * noise(9, 4) + .16 * noise(21, 10)
            for center in rng.random((4, 2)):
                d = np.hypot((u - center[0]) * 19, (v - center[1]) * 4)
                f += np.exp(-2*d*d) * (v - center[1]) * 14
                value -= np.exp(-d*d) * (18 + 21 * np.sin(d * 21))
            value += 6 * noise(10, 55) + 4.2 * noise(30, 107)
            value -= np.maximum(0, np.cos(tau*f)) ** 6 * 16
            value -= 26 * np.exp(-20 * np.minimum(u, 1-u))
            value += 10 * (abs(v-.974) < .018) - 15 * (v < .025)
            if key in ("verde", "marine", "honey"):
                chips = np.clip(2 * (.71*bloom + speck + .5*fine + 1.41*np.exp(-25*edge) - 2.12), 0, 1)
                c = c + chips[:, :, None] * (pigment("BB8E5E") - c)
        elif key.isdigit():
            c = pigment(SHINGLE[int(key)])
            fibre = 25 * u + .14 * noise(6, 6) + .05 * speck
            value += 7*noise(137, 11) + 4*noise(69, 7) - 10 * np.maximum(0, np.sin(tau*fibre)) ** 4
            value -= 41 * np.exp(-42*np.minimum(u, 1-u)) + 51 * v**3
            value += 11 * np.exp(-14*v)
            for pos, size in rng.random((3, 2)):
                value -= 41 * ((abs(u - pos + noise(3, 7)*.004) < .004) & (v < .18 + size*.27))
        elif key in ("lime", "chalk", "ochre", "stone"):
            # 风化凹坑下是错缝石块：中部残留石灰，上沿积灰，近地表有水渍。
            base = pigment({"lime":"E7CA98", "chalk":"EBD2A2", "ochre":"C88747", "stone":"907562"}[key])
            v0 = (v + .005 * bloom + .003 * speck) * (4 if key == "stone" else 13)
            u0 = (u + .004 * bloom + .003 * speck) * (8 if key == "stone" else 6) + .48*(np.floor(v0) % 2)
            grout = np.minimum(2*np.minimum(u0 % 1, 1-u0 % 1), np.minimum(v0 % 1, 1-v0 % 1))
            stone = rng.standard_normal((17, 12))[np.floor(v0).astype(int), np.floor(u0).astype(int)]
            exposed = pigment("A68765") + (12*stone - 33*(grout < .078) + 11*(grout < .12))[:, :, None]
            flake = 1.05*bloom + .54*speck + .36*fine + 1.45*np.exp(-14*edge)
            amount = np.clip((flake - 2.67)*3.7, 0, 1) if key != "stone" else np.ones_like(v)
            c = base + amount[:, :, None] * (exposed - base)
            value += 5.5*noise(58, 23) + 3*fine + 3.5*noise(65, 5)*v**4
            value -= 24 * np.exp(-24*edge) + 18*v**7 + 24*(1-v)**6
        else:
            c = pigment(OTHER[key])
            if key == "twist":
                value += 19*np.sin(tau*(8*u + 2*v))
            elif key == "amber":
                value += 37*np.sin(v*np.pi)
            else:
                value += 16 * (v > .91) - 12 * (v < .16)
        rgb = np.clip((c + value[:, :, None]) / 255, 0, 1)
        linear = np.where(rgb < .04045, rgb / 12.92, ((rgb + .055)/1.055)**2.4)
        sheet[y0:y0+h, x0:x0+w, :3] = np.pad(linear, ((margin, margin), (margin, margin), (0, 0)), mode="edge")
    image = bpy.data.images.new(MODEL, width=RES, height=RES, alpha=False, float_buffer=True)
    image.pixels.foreach_set(sheet.ravel())
    scene = bpy.context.scene
    scene.view_settings.view_transform = 'Standard'
    settings = scene.render.image_settings
    settings.file_format = 'PNG'
    settings.color_mode = 'RGB'
    settings.color_depth = '8'
    scene.render.dither_intensity = 0
    image.save_render(str(file), scene=scene)



class Part:
    def __init__(self, name, pivot=O):
        self.name, self.pivot = name, pivot
        self.vertices, self.faces, self.uv = [], [], []
        self.random = random.Random("1675-" + name)

    def polygon(self, tile, indices, uv):
        tx, ty, w, h = AREA[tile]
        self.faces.append(indices)
        self.uv.extend([((tx+8+u*(w-16))/RES, (ty+8+v*(h-16))/RES) for u, v in uv])

    def prism(self, a, b, tile, uv=None, rim=None, along=False):
        """两端共用截面拓扑，边墙、木条和瓦片均为闭合实体。"""
        count = len(a)
        start = len(self.vertices)
        self.vertices.extend(a)
        self.vertices.extend(b)
        first, last = (list(range(k, k+count)) for k in (start, start+count))
        if uv is None:
            uv = [(.5+.46*cos(i*tau/count), .5+.46*sin(i*tau/count)) for i in range(count)]
        self.polygon(tile, first, uv)
        self.polygon(tile, last[::-1], uv[::-1])
        for i in range(count):
            j = (i+1) % count
            ids = [first[i], last[i], last[j], first[j]] if along else [first[j], first[i], last[i], last[j]]
            k = self.random.uniform(0, .23)
            self.polygon(rim or tile, ids, [(k, 0), (.76+k, 0), (.76+k, 1), (k, 1)])

    def faceboard(self, p, axis, outline, depth, key, rim=None, uv=None):
        a = [p + axis*x + Z*z for x, z in outline]
        if uv is None:
            x0, z0 = map(min, zip(*outline))
            x1, z1 = map(max, zip(*outline))
            uv = [((x-x0)/(x1-x0), (z-z0)/(z1-z0)) for x,z in outline]
        self.prism(a, [v+depth for v in a], key, uv, rim)

    def wall(self, p, axis, left, right, low, high, key, depth=.17, uv=None):
        self.faceboard(p, axis, [(left, low), (right, low), (right, high), (left, high)],
                       Z.cross(axis)*depth, key, uv=uv)

    def bar(self, a, b, width, height, key, up=Z, bevel=0, sides=0):
        a, b = V(a), V(b)
        d = (b - a).normalized()
        if abs(d.dot(up)) > .99:
            up = Y
        r = up.cross(d).normalized()
        s = d.cross(r)
        w, h = width/2, height/2
        if sides:
            profile = [(cos(tau*i/sides)*w, sin(tau*i/sides)*h) for i in range(sides)]
        elif bevel:
            k = min(w*.49, h*.49, bevel)
            profile = [(w-k, -h), (w, -h+k), (w, h-k), (w-k, h),
                       (-w+k, h), (-w, h-k), (-w, -h+k), (-w+k, -h)]
        else:
            profile = [(w, -h), (w, h), (-w, h), (-w, -h)]
        offset = [r*x + s*y for x, y in profile]
        self.prism([a+v for v in offset], [b+v for v in offset], key, along=True)

    def rod(self, a, b, diameter, key, n=8):
        self.bar(a, b, diameter, diameter, key, sides=n)

    def bake(self, material):
        mesh = bpy.data.meshes.new(self.name)
        # 顾客视图正向为建模空间 -Y。导出前转半圈，包含每个门轴和窗轴的位置。
        vertices = [(-q.x, -q.y, q.z) for q in (v - self.pivot for v in self.vertices)]
        mesh.from_pydata(vertices, [], self.faces)
        mesh.update()
        if mesh.validate() or len(mesh.loops) != len(self.uv):
            raise ValueError("网格拓扑异常 " + self.name)
        layer = mesh.uv_layers.new(name="UVMap")
        layer.data.foreach_set("uv", np.array(self.uv, dtype=np.float32).ravel())
        bm = bmesh.new()
        bm.from_mesh(mesh)
        bmesh.ops.triangulate(bm, faces=list(bm.faces))
        bmesh.ops.recalc_face_normals(bm, faces=list(bm.faces))
        bm.to_mesh(mesh)
        bm.free()
        mesh.materials.append(material)
        obj = bpy.data.objects.new(self.name, mesh)
        obj.location = (-self.pivot.x, -self.pivot.y, self.pivot.z)
        bpy.context.collection.objects.link(obj)
        obj.select_set(True)
        return obj


class Warehouse:
    def __init__(self):
        self.body = Part(MODEL)
        self.parts = [self.body]
        self.rng = random.Random(1675)
        self.glazing = []

    def base(self):
        b = self.body
        b.wall(V((0, -.89, 0)), X, -2.68, 2.68, -.8, .35, "stone", 3.074)
        for i in range(12):
            b.bar((-2.61, -.735+i*.245, .35), (2.61, -.735+i*.245, .35), .243, .02, "board")
        # 台阶从沙面起步，沿下坡侧足够埋深。廊下留空，近地面木桩保留潮线。
        for i in range(2):
            b.wall(V((0, -2.48 + .25*i, 0)), X, -1.03, 1.03, -.8, .086+.12*i, "stone", .252)
            b.bar((-1.066, -2.353+.25*i, .101+.12*i), (1.066, -2.353+.25*i, .101+.12*i),
                  .27, .038, "oak", bevel=.006)
        for i in range(6):
            b.bar((-2.686, -1.897+.186*i, .328), (2.686, -1.897+.186*i, .328),
                  .183, .064, ("board", "oak", "rafter")[i % 3], bevel=.005)
        for y in (-1.868, -1.089):
            b.bar((-2.68, y, .226), (2.68, y, .226), .142, .149, "post", bevel=.01)
            for x in (-2.48, -1.12, 0, 1.12, 2.48):
                b.bar((x, y, -.8), (x, y, .19), .216, .216, "deep", bevel=.018)
        for x in (-2.48, -1.12, 1.12, 2.48):
            b.bar((x, -1.89, .36), (x, -1.89, 2.705), .139, .142, "post", bevel=.012)
            for z, size, height, key in ((.405,.19,.106,"marine"), (.495,.167,.058,"honey"),
                                         (2.531,.169,.058,"honey"), (2.593,.188,.07,"marine")):
                b.bar((x, -1.89, z-height/2), (x, -1.89, z+height/2), size, size, key, bevel=.008)
            direction = (-1 if abs(x) > 2 else 1) * (1 if x > 0 else -1)
            b.bar((x, -1.89, 2.13), (x + .47*direction, -1.89, 2.66), .104, .091, "rafter", bevel=.008)
            b.bar((x, -1.89, 2.146), (x, -1.385, 2.993), .087, .092, "post", bevel=.007)
        b.bar((-2.792, -1.888, 2.692), (2.792, -1.888, 2.692), .131, .153, "rafter", bevel=.012)
        for side in (-1, 1):
            for z in (.586, 1.197):
                b.bar((2.49*side, -1.94, z), (2.49*side, -.835, z), .079, .087, "marine")
            for i in range(6):
                b.bar((2.49*side, -1.746+.137*i, .627), (2.49*side, -1.746+.137*i, 1.164), .039, .052, "post")

    def doorway(self):
        b = self.body
        for side, name in [(-1, "west"), (1, "east")]:
            x = .929*side
            b.bar((x, -.914, .357), (x, -.914, 2.715), .126, .184, "marine", bevel=.009)
            b.bar((x+.063*side, -1.002, .359), (x+.063*side, -1.002, 2.71), .047, .045, "honey")
            pivot = V((.866*side, -.918, .363))
            leaf = Part("door_" + name, pivot)
            self.parts.append(leaf)
            for i in range(6):
                p = V(((.079+.14*i)*side, -.824, .365))
                leaf.bar(p, p+2.241*Z, .138, .074, ("board", "rafter", "oak", "rafter")[i % 4],
                         bevel=.003)
            for z in (.506, 1.526, 2.47):
                leaf.bar((.019*side, -.88, z), (.848*side, -.88, z), .058, .101, "post", bevel=.006)
                leaf.bar((.493*side, -.918, z), (.886*side, -.918, z), .021, .059, "strap")
                leaf.rod((.866*side, -.918, z-.074), (.866*side, -.918, z+.074), .044, "strap")
                for a in (.537, .721):
                    leaf.rod((a*side, -.924, z), (a*side, -.94, z), .027, "brass")
            leaf.bar((.782*side, -.876, .546), (.081*side, -.876, 1.481), .049, .082, "post")
            leaf.bar((.782*side, -.876, 1.561), (.081*side, -.876, 2.438), .049, .082, "post")
            leaf.bar((side*.105, -.878, 1.225), (side*.105, -.878, 1.438), .111, .046, "strap")
            leaf.rod((side*.105, -.884, 1.39), (side*.105, -.945, 1.39), .042, "brass")
            for i in range(10):
                pts = [V((side*.105+.055*cos(j*tau/10), -.943, 1.339+.055*sin(j*tau/10))) for j in (i,i+1)]
                leaf.rod(*pts, .014, "brass", 5)
        b.bar((-1.072, -.906, 2.697), (1.072, -.906, 2.697), .219, .151, "marine", bevel=.012)
        b.bar((-1.117, -.932, 2.79), (1.117, -.932, 2.79), .245, .047, "honey", bevel=.008)
        b.bar((-.895, -.858, .346), (.895, -.858, .346), .225, .031, "oak")

    def window(self, p, axis, name, angles):
        normal = axis.cross(Z)
        b = self.body
        self.glazing.append((p, normal))
        for side, value in zip((-1, 1), angles):
            edge = p+axis*(.499*side)+normal*.022
            b.bar(edge+Z*1.23, edge+Z*2.55, .094, .149, "post",
                  up=normal, bevel=.006)
            pivot = p+axis*(.446*side)+normal*.107+Z*1.349
            shutter = Part("shutter_" + name + ("_left" if side < 0 else "_right"), pivot)
            self.parts.append(shutter)
            # 转轴位于窗框外缘，左、右扇可分别替换，初始开角烘到局部顶点。
            a = value*tau/360
            across = -axis*(side*cos(a)) + normal*sin(a)
            face = normal*cos(a) + axis*(side*sin(a))
            for x in (.029, .407):
                q = pivot + across*x
                shutter.bar(q, q+Z*1.082, .054, .067, "marine", up=face, bevel=.004)
            for z in (.042, .515, 1.04):
                q = pivot+Z*z
                shutter.bar(q, q+across*.437, .066, .078, "verde", bevel=.004)
            for row in range(10):
                z = .119 + row*.086 + (.055 if row > 4 else 0)
                q = pivot+Z*z
                shutter.bar(q+across*.048, q+across*.389, .029, .086, "verde" if row % 3 else "marine",
                            up=(Z-face*.59).normalized())
            for z in (.114, .975):
                q = pivot+Z*z
                shutter.rod(q-.056*Z, q+.056*Z, .031, "strap")
                # 固定叶片落进窗框，转轴外移为百叶留出开启余量。
                b.bar(q+axis*(side*.01), q+axis*(side*.082)-normal*.023, .028, .04, "strap")
        for z, width, deep, h, material in [(1.282, 1.202, .288, .105, "rafter"), (1.198, 1.042, .186, .06, "honey"),
                                             (2.493, 1.184, .192, .11, "rafter"), (2.578, 1.212, .221, .057, "honey")]:
            q = p+Z*z+normal*.017
            b.bar(q-axis*(width*.5), q+axis*(width*.5), deep, h, material, bevel=.008)



    def walls(self):
        b = self.body
        for face, p, d, half, holes in [
                ("front", V((0, -.86, 0)), X, 2.65, [(-1.762, (32, 22)), (0, None), (1.762, (0, 0))]),
                ("rear", V((0, 2.15, 0)), -X, 2.65, [(0, (0, 0))]),
                ("east", V((2.65, .645, 0)), Y, 1.335, [(0, (13, 31))]),
                ("west", V((-2.65, .645, 0)), -Y, 1.335, [(0, (7, 0))])]:
            # 以开间生成墙片，窗下和过梁单独封口，保留完整 17 cm 侧壁。
            normal = d.cross(Z)
            last = -half
            for i, (x, angles) in enumerate(holes):
                w = .454 if angles is not None else .871
                key = "chalk" if i % 2 else "lime"
                b.wall(p, d, last, x-w, .348, 3.41, key)
                if angles is not None:
                    b.wall(p, d, x-w, x+w, .348, 1.339, "chalk")
                    b.wall(p, d, x-w, x+w, 2.439, 3.41, "lime")
                    self.window(p+d*x, d, face+str(i), angles)
                else:
                    b.wall(p, d, x-w, x+w, 2.62, 3.41, "chalk")
                    self.doorway()
                last = x+w
            b.wall(p, d, last, half, .348, 3.41, "chalk")
            for s, e in ([(-half, -.87), (.87, half)] if face == "front" else [(-half, half)]):
                b.wall(p+.012*normal, d, s, e, .352, .766, "ochre", .03)
                b.bar(p+s*d+.754*Z+.032*normal, p+e*d+.754*Z+.032*normal, .072, .057, "honey")
            b.bar(p-half*d+3.341*Z, p+half*d+3.341*Z, .169, .157, "post", bevel=.007)
            if face in ("front", "rear"):
                self.gable(p, d, face)
            else:
                for s in (-1, 1):
                    a = p + d * (s*1.249) + normal*.019
                    b.bar(a+Z*.805, a-d*(s*.611)+Z*1.977, .075, .095, "rafter", bevel=.007)
        for x in (-2.608, 2.608):
            for y in (-.821, 2.111):
                b.bar((x,y,.264), (x,y,3.415), .182,.182, "post", bevel=.013)
                b.bar((x,y,.276), (x,y,.727), .207,.204, "marine", bevel=.013)
        for x in (-1.196, 1.196):
            b.bar((x,-.896,.341), (x,-.896,3.388), .106,.109, "post", bevel=.008)
            b.bar((x,2.182,.339), (x,2.182,3.41), .125,.136, "post", bevel=.008)
            side = 1 if x > 0 else -1
            b.bar((x,2.184,.795), (side*2.569,2.184,3.316), .11, .11, "rafter", bevel=.007)

    def gable(self, p, d, name):
        """山墙中部掏出八角形阁楼通风口，木框压住洞口的石灰收边。"""
        n = d.cross(Z)
        b = self.body
        c, r, k = 4.013, .349, .145
        for s in (-1, 1):
            b.faceboard(p, d, [(r*s, 3.41), (2.65*s, 3.41), (2.65*s, 3.431), (r*s, 4.915-r*.56)],
                        -n*.17, "chalk")
            b.bar(p+d*(s*2.66)+Z*3.404+n*.054, p+Z*4.89+n*.054, .112, .126, "post", bevel=.008)
            b.bar(p+d*(s*1.338)+Z*3.383+n*.036, p+d*(s*1.338)+Z*4.106+n*.036, .086, .087, "rafter")
            b.bar(p+d*(s*1.322)+Z*3.399+n*.047, p+d*(s*.634)+Z*4.416+n*.047, .087, .097, "post")
            for t in (-1, 1):
                b.faceboard(p, d, [(r*s, c+r*t), (k*s, c+r*t), (r*s, c+k*t)], -n*.17, "lime")
        b.wall(p, d, -r, r, 3.41, c-r, "lime")
        b.faceboard(p, d, [(-r, c+r), (r, c+r), (r, 4.915-r*.56), (0, 4.915), (-r, 4.915-r*.56)],
                    -n*.17, "chalk")
        b.bar(p-2.691*d+Z*3.43+n*.084, p+2.691*d+Z*3.43+n*.084, .126, .129, "marine", bevel=.007)
        b.bar(p-2.691*d+Z*3.518+n*.073, p+2.691*d+Z*3.518+n*.073, .157, .044, "honey")
        mid = p+Z*c
        for i in range(8):
            angles = [(i+j+.5)*tau/8 for j in (0,1)]
            for rad, outset, mat, size in ((.413,.038,"marine",.082), (.472,.042,"honey",.034)):
                a, end = [mid+rad*(d*cos(t)+Z*sin(t))+n*outset for t in angles]
                delta = (end-a).normalized() * .015
                b.bar(a-delta, end+delta, size, .113 if mat=="marine" else .087, mat, up=n)
            mark = mid+.407*(d*cos(angles[0])+Z*sin(angles[0]))
            b.rod(mark+n*.089,mark+n*.113,.039,"brass",6)
        vent = Part("vent_" + name, mid)
        self.parts.append(vent)
        for i in range(-4,5):
            z = i*.076
            w = min(r+.011, .509-abs(z))
            vent.bar(mid-d*w+Z*z, mid+d*w+Z*z, .036,.078, "verde", up=(Z-.65*n).normalized())

    def shingles(self, p, across, slope, width, length, columns, rows):
        """分排错开端缝，下缘逐片加厚挑出，坡底另设遮缝木板。"""
        b = self.body
        base = [p, p+slope*length, p+slope*length+across*width, p+across*width]
        uv = [(0,1), (0,0), (1,0), (1,1)]
        b.prism(base, [v-Z*.075 for v in base], "deep", uv)
        for j in range(rows):
            shift = .5*(j % 2)
            for i in range(columns + j % 2):
                l = max(0, i-shift)*width/columns + .002
                r = min(columns, i+1-shift)*width/columns - .002
                near = p + slope*(j*length/rows)
                far = near + slope*(length/rows + self.rng.uniform(.014,.037))
                high = [near+across*l+Z*.026, far+across*l+Z*.063, far+across*r+Z*.063, near+across*r+Z*.026]
                low = [near+across*l, far+across*l-.012*Z, far+across*r-.012*Z, near+across*r]
                b.prism(high, low, str(self.rng.randrange(8)), uv, "post")

    def roof(self):
        b = self.body
        for side in (-1, 1):
            self.shingles(V((0, -1.199, 4.99)), Y, X*side-Z*.56, 3.643, 2.98, 16, 13)
            for y in (-1.189, 2.442):
                b.bar((0, y, 4.913), (side*2.996, y, 3.235), .087, .174, "rafter", bevel=.01)
                b.bar((0, y + (.055 if y>0 else -.055), 4.908),
                      (side*3.011, y + (.055 if y>0 else -.055), 3.219), .039, .063, "honey", bevel=.006)
            b.bar((side*2.946, -1.21, 3.197), (side*2.946, 2.462, 3.197), .112, .168, "marine", bevel=.008)
            for i in range(9):
                y = -.994+.402*i
                b.bar((side*2.519, y, 3.43), (side*2.928, y, 3.186), .082,.105,"post", bevel=.006)
        b.bar((0,-1.286,5.038), (0,2.493,5.038), .246,.151,"post", bevel=.023)
        b.bar((0,-1.284,4.838), (0,2.46,4.838), .184,.214,"marine", bevel=.014)
        self.shingles(V((-2.758,-.854,3.30)), X, -Y-Z*.398, 5.516, 1.397, 25, 6)
        b.bar((-2.795,-2.218,2.669), (2.795,-2.218,2.669), .122,.146, "marine", bevel=.008)
        b.bar((-2.8,-2.281,2.682), (2.8,-2.281,2.682), .028,.052,"honey",bevel=.005)
        for i in range(11):
            x = -2.69 + .538*i
            b.bar((x,-.847,3.184), (x,-2.24,2.63), .093,.104,"post", bevel=.006)



    def cargo(self):
        # 靠墙小件限定在两根边柱间，中部 2 m 全宽留给装卸。
        b = self.body
        for j, size in enumerate((.709, .467)):
            center = V((-1.862+.08*j,-1.492,.36+.709*j))
            a = size/2
            b.wall(center-Y*(a-.031), X, -a+.02, a-.02, .017, size-.017, "board", size-.062)
            for s in (-1, 1):
                p = center + Y*s*(a-.03)
                for z in (.032, size-.032):
                    b.bar(p-a*X+z*Z, p+a*X+z*Z, .06,.064,"oak")
                    q = center+X*s*(a-.032)+Z*z
                    b.bar(q-Y*(a-.061), q+Y*(a-.061), .064, .063,"rafter")
                for x in (a-.036, -a+.036):
                    b.bar(p+x*X+.06*Z, p+x*X+Z*(size-.06), .062, .062,"oak")
                b.bar(p-X*(a-.063)+Z*.063, p+X*(a-.063)+Z*(size-.063), .056, .066, "rafter")
        p = V((1.788,-1.452,.36))
        # 木桶由独立弧段拼出鼓腹，收口有三道锻铁箍。
        def ring(h, r):
            return [p+V((r*cos(i*tau/14), r*sin(i*tau/14), h)) for i in range(14)]
        levels = [(0,.273),(.169,.302),(.407,.324),(.642,.308),(.825,.268)]
        for (h,r),(z,q) in zip(levels, levels[1:]):
            b.prism(ring(h,r), ring(z,q), "board", along=True)
        for h,r in ((.071,.304),(.425,.338),(.73,.306)):
            b.rod(p+Z*(h-.023),p+Z*(h+.023),2*r,"strap",14)
        b.rod(p+Z*.817,p+Z*.849,.559,"oak",14)
        # 海侧墙的系缆钉和备用缆绳。绕线保留真实厚度，避免从廊侧看成平片。
        cleat = V((2.647,-.373,1.995))
        b.rod(cleat,cleat+.257*X,.077,"post")
        b.rod(cleat+.222*X,cleat+.25*X,.127,"strap")
        for row in range(4):
            center = cleat+X*(.102+row*.033)-Z*.212
            path = [center + Y*(.148+.005*row)*cos(j*tau/16) + Z*(.273+.003*row)*sin(j*tau/16)
                    for j in range(16)]
            for a, end in zip(path, path[1:]+path[:1]):
                ext = (end-a).normalized()*.004
                b.rod(a-ext, end+ext, .036, "twist", 5)
        path = [cleat+V(delta) for delta in ((.205,0,.054),(.221,-.117,-.047),(.226,-.132,-.328),
                                               (.187,-.021,-.477),(.154,.006,-.64),(.183,-.073,-.754))]
        for a,end in zip(path,path[1:]):
            ext = (end-a).normalized()*.006
            b.rod(a-ext, end+ext, .036, "twist",5)
        # 预览使用同一不发光材质，灯具的真实光源由场景另配。
        p = V((1.127,-2.202,2.011))
        b.rod(p+Z*.419,p+Z*.609,.024,"strap")
        b.rod(p+Z*.017,p+Z*.041,.233,"strap")
        b.rod(p+Z*.041,p+Z*.323,.177,"amber",6)
        b.rod(p+Z*.322,p+Z*.353,.232,"strap")
        b.rod(p+Z*.346,p+Z*.401,.168,"brass")
        b.rod(p+Z*.392,p+Z*.442,.082,"strap")
        for i in range(6):
            v = p + V((cos(i*tau/6)*.089,sin(i*tau/6)*.089,0))
            b.rod(v+Z*.027,v+Z*.34,.015,"strap",5)

    def build(self):
        self.base()
        self.walls()
        self.roof()
        self.cargo()
        mat = bpy.data.materials.new(MODEL)
        objects = [part.bake(mat) for part in self.parts]
        bpy.context.view_layer.objects.active = objects[0]
        bpy.context.view_layer.update()
        return objects


def coords(o):
    return np.array([o.matrix_world @ v.co for v in o.data.vertices])


def validate(path, sources, openings):
    """FBX 清场回读，核对所有局部支点、拓扑、轴向及门廊和墙洞的实际净空。"""
    bpy.ops.wm.read_factory_settings(use_empty=True)
    bpy.ops.import_scene.fbx(filepath=str(path / (MODEL + ".fbx")), use_image_search=False, use_anim=False)
    objects = dict(bpy.context.scene.objects.items())
    if objects.keys() != sources.keys():
        raise ValueError(f"分件丢失或改名 {objects.keys()}")
    data = {"model": MODEL, "blender": bpy.app.version_string, "parts": {}, "triangles": 0,
            "material": MODEL, "texture": TEXTURE, "size": [RES, RES], "UV": "UVMap"}
    all_points, moving = [], {}
    for name, obj in objects.items():
        before, origin, count = sources[name]
        world = coords(obj)
        mesh = obj.data
        error = np.max(np.linalg.norm(world-before, axis=1))
        pivot = obj.matrix_world.translation
        if error > .0001 or (pivot-origin).length > .0001 or len(mesh.loop_triangles) != count:
            raise ValueError(f"FBX 往返尺寸/位置/数量漂移 {name} {error:.8f}")
        if list(mesh.uv_layers.keys()) != ["UVMap"] or list(mesh.materials.keys()) != [MODEL]:
            raise ValueError("贴图槽或 UV 丢失 " + name)
        uv = mesh.uv_layers.active.data
        if not all(0 < v < 1 for co in uv for v in co.uv):
            raise ValueError("UV 越界 " + name)
        for poly in mesh.polygons:
            a, b, c = [uv[i].uv for i in poly.loop_indices]
            if poly.area <= 1e-10 or abs((a-b).cross(c-b)) < 1e-12:
                raise ValueError(f"退化面 {name} {poly.index}")
        if any(n.vector.length < .999 for n in mesh.corner_normals):
            raise ValueError(f"法线异常 {name}")
        bm = bmesh.new()
        bm.from_mesh(mesh)
        if any(not e.is_manifold or not e.is_contiguous for e in bm.edges):
            raise ValueError(f"开放边界或相邻面朝向异常 {name}")
        bm.transform(obj.matrix_world)
        if name == MODEL:
            shell = BVHTree.FromBMesh(bm)
        else:
            moving[name] = BVHTree.FromBMesh(bm)
        bm.free()
        data["parts"][name] = {"expected_unity_pivot_m": [-pivot.x,pivot.z,-pivot.y],
                               "vertices":len(world), "triangles":count, "max_vertex_delta_m":float(error)}
        all_points.append(world)
        data["triangles"] += count
    tested = 0
    for a, first in moving.items():
        for b, second in moving.items():
            if a < b:
                if first.overlap(second):
                    raise ValueError(f"不同门窗分件互相穿插 {a} {b}")
                tested += 1
    data["separated_leaf_pairs"] = tested
    all_points = np.vstack(all_points)
    low, high = all_points.min(axis=0), all_points.max(axis=0)
    data.update({"min_blender_m":low.tolist(), "max_blender_m":high.tolist(),
                 "expected_unity_min_m":[-high[0],low[2],-high[1]], "expected_unity_max_m":[-low[0],high[2],-low[1]]})
    if not (np.allclose(low, [-3.01,-2.495,-.80], atol=.04) and np.allclose(high,[3.01,2.49,5.11],atol=.04)):
        raise ValueError(f"包围盒不符 {low} {high}")

    def shoot(p, d, distance):
        return shell.ray_cast(V((-p.x,-p.y,p.z)), V((-d.x,-d.y,d.z)), distance)[0]

    def clear(p, d, distance):
        hit = shoot(p, d, distance)
        if hit is not None:
            raise ValueError(f"应当留空 {p} {hit}")

    # 只对主体打射线，确认拆掉门窗分件后开口真实存在，周边试点也应命中灰墙。
    for i in range(9):
        for j in range(8):
            clear(V((-.788+.197*i,-2.515,.422+.3*j)), Y, 2.32)
    for p, n in openings:
        for i in range(5):
            for j in range(5):
                clear(p+n*.23+n.cross(Z)*(.188*(i-2))+Z*(1.419+.232*j), -n, .5)
        if shoot(p+n*.15+Z*1.051,-n,.43) is None:
            raise ValueError("窗下墙缺失")
    for y, d in ((-.86,Y), (2.15,-Y)):
        for i in (-1,0,1):
            for j in (-1,0,1):
                clear(V((i*.193,y,4.013+j*.193))-d*.26, d, .52)
    for y,z in ((-2.35,.12),(-2.11,.24),(-1.495,.36)):
        for x in (-.88,0,.88):
            hit = shoot(V((x,y,1.93)), -Z, 2)
            if hit is None or abs(hit.z-z) > .002:
                raise ValueError(f"台阶或廊板异常 {x} {y} {hit}")
    data["shell_tests"] = {"door_clear_rays":72, "window_clear_rays":25*len(openings),
                           "wall_hits":len(openings), "vent_clear_rays":18, "floor_hits":9}
    image = bpy.data.images.load(str(path / TEXTURE))
    if tuple(image.size) != (RES,RES) or image.colorspace_settings.name != "sRGB":
        raise ValueError("需要 2048² sRGB 图集")
    (path / "warehouse.json").write_text(json.dumps(data, indent=2)+"\n", encoding="utf-8")
    print("WAREHOUSE",len(objects),data["triangles"], low, high)
    return objects[MODEL].data.materials[0], image


def preview(path, material, image):
    """渲染已回导的实际网格，翻出的窗扇和挑檐需能从顾客侧辨认。"""
    scene = bpy.context.scene
    material.use_nodes = True
    graph = material.node_tree
    tex = graph.nodes.new('ShaderNodeTexImage')
    tex.image = image
    shader = graph.nodes["Principled BSDF"]
    graph.links.new(tex.outputs[0], shader.inputs["Base Color"])
    shader.inputs["Roughness"].default_value = .76
    bpy.ops.mesh.primitive_plane_add(size=550)
    ground = bpy.data.materials.new("PreviewSand")
    ground.diffuse_color = (.49,.358,.23,1)
    bpy.context.object.data.materials.append(ground)
    scene.world = bpy.data.worlds.new("PreviewSky")
    scene.world.color = (.44,.653,.886)
    bpy.ops.object.light_add(type='SUN',location=(3,6,9))
    sun = bpy.context.object
    sun.data.energy, sun.data.angle = 5, .079
    sun.rotation_euler = V((.52,-.92,-1.04)).to_track_quat('-Z','Y').to_euler()
    scene.render.engine = 'CYCLES'
    scene.cycles.samples = 16
    scene.cycles.use_denoising = True
    scene.render.resolution_x, scene.render.resolution_y = 1440,1080
    scene.render.resolution_percentage = 100
    scene.view_settings.look = 'AgX - Medium High Contrast'
    bpy.ops.object.camera_add(location=(-7.57,12.91,6.548))
    scene.camera = bpy.context.object
    scene.camera.rotation_euler = (V((0,0,2.13))-scene.camera.location).to_track_quat('-Z','Y').to_euler()
    scene.camera.data.lens = 53
    scene.render.filepath = str(path / "warehouse-angle.png")
    bpy.ops.render.render(write_still=True)


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--directory", type=Path, required=True)
    parser.add_argument("--preview", action="store_true")
    args = parser.parse_args(sys.argv[sys.argv.index("--")+1:])
    if not bpy.app.background:
        raise RuntimeError("仅供 Blender 后台运行")
    out = args.directory.resolve()
    out.mkdir(parents=True, exist_ok=True)
    if any(out.iterdir()):
        raise FileExistsError("请使用空目录")
    bpy.ops.wm.read_factory_settings(use_empty=True)
    house = Warehouse()
    objects = house.build()
    source = {o.name: (coords(o), o.matrix_world.translation.copy(),len(o.data.loop_triangles)) for o in objects}
    bpy.ops.export_scene.fbx(filepath=str(out / (MODEL+".fbx")), use_selection=True,
                             object_types={'MESH'}, apply_unit_scale=True, apply_scale_options='FBX_SCALE_UNITS',
                             bake_space_transform=True, axis_forward='-Z', axis_up='Y', bake_anim=False)
    make_texture(out / TEXTURE)
    material, image = validate(out, source, house.glazing)
    if args.preview:
        preview(out, material, image)


if __name__ == "__main__":
    main()
