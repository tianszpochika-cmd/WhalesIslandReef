"""A04-07 / A07-09.1 圣玛格丽特港果摊。Blender 4.5 后台生成，--directory 指向新目录。"""
import argparse
import json
from math import cos, sin, pi, tau
from pathlib import Path
import random
import sys

import bmesh
import bpy
from mathutils import Vector as V
from mathutils.bvhtree import BVHTree
import numpy as np


MODEL = "prop_market_stall_v1"
ATLAS = MODEL + "_albedo.png"
SIZE = 2048
Z = V((0, 0, 1))
X = V((1, 0, 0))
Y = V((0, 1, 0))
WOOD = {"oak": "975933", "teak": "7E4429", "pine": "BB7945", "bark": "66402C",
        "paint": "20626A", "trim": "D28B3F", "board": "986442", "shade": "472F25"}
SWATCH = {"cord": "B68951", "iron": "413B35", "gold": "E1AC50", "dark_gold": "A06A2B",
          "clay": "BE5830", "glaze": "367780", "ivory": "E7CFA1", "pitch": "382725",
          "orange": "F48418", "yellow": "FEAC23", "lime": "A7B62D", "leaf": "4C7C38",
          "lapis": "33576A", "russet": "982F21", "hemp": "CFA874", "grain": "DDB461"}
TILES = {k: (i % 2 * 1024, i // 2 * 128, 1024, 128) for i, k in enumerate(WOOD)}
TILES.update({"sea": (0, 512, 1024, 256), "flax": (1024, 512, 1024, 256),
              "sea_hem": (0, 768, 512, 256), "flax_hem": (512, 768, 512, 256),
              "basket": (1024, 768, 1024, 256), "sign": (0, 1024, 512, 512),
              "mat": (512, 1024, 512, 512), "sack": (1024, 1024, 1024, 512)})
TILES.update({k: (i % 8 * 256, 1536 + i // 8 * 256, 256, 256) for i, k in enumerate(SWATCH)})


def rgb(code):
    return np.array(list(bytes.fromhex(code)), dtype=np.float32)


def atlas(path):
    """木板沿 U 轴排纹，帆布按布幅分经纬。每个区域外扩 8 像素，减轻缩小时的串色。"""
    rng = np.random.default_rng(1675)
    pixels = np.ones((SIZE, SIZE, 4), dtype=np.float32)
    for key, (left, bottom, w, h) in TILES.items():
        y, x = np.indices((h - 16, w - 16), dtype=np.float32)
        u, v = (x + .5) / (w - 16), (y + .5) / (h - 16)

        def field(nx, ny):
            a = rng.standard_normal((ny + 1, nx + 1), dtype=np.float32)
            i, j = (u * nx).astype(int), (v * ny).astype(int)
            tx, ty = u * nx - i, v * ny - j
            return ((a[j, i] * (1 - tx) + a[j, i + 1] * tx) * (1 - ty)
                    + (a[j + 1, i] * (1 - tx) + a[j + 1, i + 1] * tx) * ty)

        grain = rng.standard_normal(x.shape, dtype=np.float32)
        cloud = field(w // 40, h // 40)
        dye = field(w // 8, h // 8)
        weave = np.sin(x * 1.78) * np.cos(y * 1.78) * 10
        wear = 4 * grain + 4 * cloud + 3 * dye
        if key in WOOD:
            c = rgb(WOOD[key])
            edge = np.minimum(v, 1 - v)
            line = 16 * v + .28 * field(5, 4) + .11 * field(20, 12)
            fibre = 7 * field(18, 80) + 6 * field(6, 28)
            for cx, cy in rng.uniform(.1, .9, (3, 2)):
                d = np.hypot((u - cx) * 20, (v - cy) * 5)
                line += (v - cy) * 8 * np.exp(-d * d)
                fibre -= np.exp(-d * d * 5) * 48
                fibre += 12 * np.cos(32 * d) * np.exp(-d * d)
            wear += fibre - 12 * np.maximum(0, np.sin(line * tau)) ** 6
            wear += 17 * (edge < .025) - 18 * np.exp(-edge * 16)
            wear -= 17 * np.exp(-np.minimum(u, 1 - u) * 28)
            if key in ("paint", "trim"):
                flakes = np.clip((dye + .44 * grain + cloud * .7 - 1.95 + np.exp(-edge * 20) * 1.5) * 3, 0, 1)
                c = c + flakes[:, :, None] * (rgb("B67A49") - c)
        elif key == "sign":
            # 画在木牌上的柑橘切面与两片叶子，避免引入文字、字体和外部商标。
            c = np.broadcast_to(rgb("174B4F"), (*u.shape, 3)).copy()
            dx, dy = (u - .5) * 1.42, v - .44
            d = np.hypot(dx, dy)
            a = np.arctan2(dy, dx)
            c[d < .296] = rgb("F9BE40")
            c[d < .254] = rgb("FCE4A6")
            c[(d < .224) & (d > .041) & (abs(np.sin(4 * a + .45)) > .017 / (d + .005))] = rgb("F08321")
            for side in (-1, 1):
                lx, ly = dx * side - .106, dy - .353
                c[((lx + ly * .4) / .117) ** 2 + ((ly - lx * .4) / .046) ** 2 < 1] = rgb("A9BB59")
            c[((abs(dx) - .44) / .055) ** 2 + ((dy - .04) / .08) ** 2 < 1] = rgb("E2B961")
            border = np.maximum(np.maximum(abs(dx), abs(v - .5) * 1.42), (abs(dx) + abs(v - .5) * 1.42 + .15) / 2)
            c[abs(border - .622) < .012] = rgb("DEAC57")
            c[dye + grain * .44 > 2.1] = rgb("986444")
            wear += 7 * field(6, 76) - 28 * (abs(v - .5) < .006)
        elif key == "basket":
            # 纬条从相邻经条前后交错穿行，轮廓另用几何压边。
            c = rgb("B57F40")
            i, j = u * 36, v * 10
            z = np.cos((i + .5 + np.floor(j)) * pi)
            wear += 25 * z + 16 * np.sin(j % 1 * pi) - 53 * (j % 1 < .12)
            wear += 7 * field(10, 105) - 42 * (1 - v) ** 3 - 19 * (v > .961)
        elif key == "sack":
            c = rgb("C9A374")
            wear += weave + 3 * grain + 7 * field(47, 5) - 55 * (1 - v) ** 5
            wear -= 46 * ((abs(v - .28) < .022) | (abs(v - .34) < .009))
            wear -= 17 * (abs(u * 12 % 1 - .5) < .036)
        elif key in SWATCH:
            c = rgb(SWATCH[key])
            wear -= 39 * np.exp(-v * 6)
            if key in ("clay", "glaze", "ivory"):
                c = np.broadcast_to(c, (*u.shape, 3)).copy()
                c[(abs(v - .70) < .026) | (abs(v - .612) < .009)] = rgb("F4C880" if key != "ivory" else "3E6564")
                wear += 3 * field(3, 97)
            if key == "cord":
                wear += 19 * np.sin(tau * (12 * u + 3 * v)) + 6 * field(9, 83)
            if key in ("russet", "hemp", "lapis"):
                wear += weave
            if key in ("gold", "dark_gold"):
                wear += 18 * np.sin(v * pi) + 24 * (v > .88)
        else:
            cream = key.startswith("flax")
            base = "A14028" if key == "mat" else ("F4DCA6" if cream else "1C7278")
            c = np.broadcast_to(rgb(base), (*u.shape, 3)).copy()
            across = v if key in ("sea", "flax") else u
            seam = np.minimum(across, 1 - across)
            if key == "mat":
                loz = abs(u * 5 % 1 - .5) + abs(v * 8 % 1 - .5)
                c[(abs(loz - .33) < .043) | (loz < .093)] = rgb("EFB764")
                c[abs(v - .10) < .029] = rgb("E3AC52")
                c[abs(v - .155) < .012] = rgb("2E4E52")
            if key.endswith("_hem"):
                c[(abs(v - .142) < .026) | (abs(v - .07) < .012)] = rgb("D49439" if cream else "F6CF7F")
                if cream:
                    a, b = (u - .5) * 1.9, v - .53
                    c[(np.minimum(abs(a), abs(b)) * 2.6 + np.maximum(abs(a), abs(b))) < .22] = rgb("29656A")
                    c[np.hypot(a, b) < .052] = rgb("DE9230")
                wear -= 22 * v ** 5
            c[(abs(seam - .052) < .014) | (abs(seam - .094) < .005)] = rgb("DDA445" if cream else "EFD097")
            wear += weave + 4 * grain + 4 * field(27, 5)
            wear -= 23 * np.exp(-seam * 25) + 16 * ((seam < .024) & (x % 7 < 3))
        color = np.clip((c + wear[:, :, None]) / 255, 0, 1)
        linear = np.where(color <= .04045, color / 12.92, ((color + .055) / 1.055) ** 2.4)
        pixels[bottom:bottom+h, left:left+w, :3] = np.pad(linear, ((8, 8), (8, 8), (0, 0)), mode="edge")
    image = bpy.data.images.new(MODEL + "_albedo", width=SIZE, height=SIZE, alpha=False, float_buffer=True)
    image.pixels.foreach_set(pixels.ravel())
    # 与船体图集保持相同的 8 位 sRGB 输出，避免把预览用 AgX 烘进底色。
    scene = bpy.context.scene
    scene.view_settings.view_transform = 'Standard'
    scene.render.image_settings.file_format = 'PNG'
    scene.render.image_settings.color_mode = 'RGB'
    scene.render.image_settings.color_depth = '8'
    scene.render.dither_intensity = 0
    image.save_render(str(path), scene=scene)



class Stall:
    def __init__(self):
        self.verts, self.faces, self.tex = [], [], []
        self.rng = random.Random(1675)

    def ring(self, points):
        first = len(self.verts)
        self.verts.extend(points)
        return list(range(first, len(self.verts)))

    def face(self, key, ids, uv):
        x, y, w, h = TILES[key]
        self.faces.append(tuple(ids))
        self.tex.extend([((x + 8 + u * (w - 16)) / SIZE, (y + 8 + v * (h - 16)) / SIZE) for u, v in uv])

    def quad(self, key, ids, u=0, v=0, s=1, t=1):
        self.face(key, ids, [(u, v), (s, v), (s, t), (u, t)])

    def sweep(self, rings, key, caps=None, beams=False, loop=False):
        """各截面按轴向逆时针绕行。木材按长边铺纹，陶器与布袋按周长铺图。"""
        n = len(rings[0])
        indices = [self.ring(r) for r in rings]
        if loop:
            indices.append(indices[0])
        else:
            uv = [(.5 + .46 * cos(i * tau / n), .5 + .46 * sin(i * tau / n)) for i in range(n)]
            self.face(caps or key, indices[0][::-1], uv[::-1])
            self.face(caps or key, indices[-1], uv)
        for j, (a, b) in enumerate(zip(indices, indices[1:])):
            for i in range(n):
                k = (i + 1) % n
                if beams:
                    start = self.rng.uniform(0, .24)
                    self.quad(key, [a[k], b[k], b[i], a[i]], start, 0, start + .76, 1)
                else:
                    self.quad(key, [a[i], a[k], b[k], b[i]], i / n, j / (len(indices) - 1),
                              (i + 1) / n, (j + 1) / (len(indices) - 1))

    def beam(self, a, b, w, h, key="oak", axis=Y):
        a, b = V(a), V(b)
        d = (b - a).normalized()
        if abs(d.dot(axis)) > .99:
            axis = X
        v = d.cross(axis).normalized()
        u = v.cross(d)
        bevel = min(w, h, .071) * .095
        profile = []
        for i, j in ((1, -1), (1, 1), (-1, 1), (-1, -1)):
            pair = [u * i * (w / 2 - bevel) + v * j * h / 2, u * i * w / 2 + v * j * (h / 2 - bevel)]
            profile.extend(pair if i * j < 0 else pair[::-1])
        self.sweep([[p + off for off in profile] for p in (a, b)], key, beams=True)

    def tube(self, points, r, key="cord", n=5, loop=False):
        points = list(map(V, points))
        rings = []
        u = X
        for j, p in enumerate(points):
            before = points[j-1] if j or loop else p
            after = points[(j+1) % len(points)] if loop or j+1 < len(points) else p
            d = (after - before).normalized()
            if abs(u.dot(d)) > .99:
                u = Y if abs(d.y) < .9 else Z
            v = d.cross(u).normalized()
            u = v.cross(d)
            rings.append([p + r * (u * cos(k * tau / n) + v * sin(k * tau / n)) for k in range(n)])
        self.sweep(rings, key, loop=loop)

    def hoop(self, p, r, thickness, key="cord", n=12, axis=Y):
        self.tube([V(p) + r * (X * cos(i * tau / n) + axis * sin(i * tau / n)) for i in range(n)],
                  thickness, key, loop=True)

    def lathe(self, p, profile, key, n=10, caps=None, rough=0):
        rings = []
        for j, (z, r) in enumerate(profile):
            angles = [tau * i / n for i in range(n)]
            rings.append([V(p) + V((cos(a) * r, sin(a) * r, z))
                          + rough * r * V((sin(a * 4 + j * .32), cos(a * 3), sin(a * 4 + j) if j else 0))
                          for a in angles])
        self.sweep(rings, key, caps)

    def cloth(self, points, uv, offset, key, trim):
        """闭合布料边界，避免从棚下看穿布面或依赖双面材质。"""
        top = [self.ring(row) for row in points]
        low = [self.ring([V(p) + V(offset) for p in row]) for row in points]
        m, n = len(points) - 1, len(points[0]) - 1
        for j in range(m):
            for i in range(n):
                corners = [(j, i), (j, i + 1), (j + 1, i + 1), (j + 1, i)]
                for side in (top, low):
                    self.face(key, [side[y][x] for y, x in corners], [uv[y][x] for y, x in corners])
                    corners.reverse()
        edge = [(0, i) for i in range(n)] + [(j, n) for j in range(m)]
        edge += [(m, i) for i in range(n, 0, -1)] + [(j, 0) for j in range(m, 0, -1)]
        for (y, x), (k, l) in zip(edge, edge[1:] + edge[:1]):
            self.quad(trim, [top[k][l], top[y][x], low[y][x], low[k][l]])

    def frame(self):
        # 前后两排立柱夹住纵梁。后架中央让开视线，柜台与后架净距约 0.78 m。
        for s in (-1, 1):
            x = s * 1.39
            for y, h in [(-.705, 2.16), (.704, 2.41)]:
                self.beam((x, y, -.04), (x, y, h + .035), .105, .11, "oak")
                self.beam((x, y, -.04), (x, y, .19), .122, .124, "bark")
                self.beam((x, y, .145), (x, y, .18), .131, .134, "iron")
                self.beam((x, y, h - .43), (x - s * .4, y, h - .037), .07, .078, "teak")
                for i in range(4):
                    self.hoop((x, y, h - .131 + i * .019), .071, .012)
            self.beam((x, -.87, 2.151), (x, .898, 2.433), .085, .083, "bark")
            self.beam((x, .69, .24), (x, .69, 1.88), .117, .12, "teak")
            if s > 0:  # 另一侧留给摊主进出。
                self.beam((x, .704, 1.716), (x, -.705, .45), .067, .075, "board", axis=X)
                self.beam((x, -.65, .25), (x, .71, .25), .075, .099, "teak")
        for y, h in [(-.821, 2.141), (.889, 2.426)]:
            self.beam((-1.54, y, h), (1.54, y, h), .086, .074, "teak")
        for z in (.26, .785, 1.306):
            self.beam((-1.39, .692, z - .03), (1.39, .692, z - .03), .385, .06, "board")
            self.beam((-1.36, .863, z + .049), (1.36, .863, z + .049), .03, .108, "teak")
            self.beam((-1.36, .504, z - .073), (1.36, .504, z - .073), .043, .068, "teak")
        for i in (-1, 0, 1):
            self.beam((i * 1.16, .68, -.04), (i * 1.16, .68, 1.303), .083, .098, "bark")
        for i in range(3):
            self.beam((-1.304, -.757 + .188 * i, .857), (1.304, -.757 + .188 * i, .857),
                      .185, .076, ("pine", "board", "pine")[i])
        for i in range(5):
            key = self.rng.choice(("oak", "board", "teak"))
            self.beam((-1.355, -.744, .16 + .145 * i), (1.355, -.744, .16 + .145 * i), .064, .141, key)
        for z in (.131, .769):
            self.beam((-1.426, -.797, z), (1.426, -.797, z), .068, .107, "paint")
            for x in (-1.36, -.48, .46, 1.36):
                self.tube([(x, -.838, z), (x, -.826, z)], .019, "iron", 7)
        for x in (-1.288, -.49, .46, 1.288):
            self.beam((x, -.778, .049), (x, -.778, .81), .071, .081, "teak")
            self.beam((x, -.34, -.04), (x, -.34, .832), .071, .078, "teak")
        for x in (-1.28, 1.28):
            self.beam((x, -.749, .715), (x, -.305, .715), .061, .171, "board")
        self.beam((-.45, -.781, .19), (.423, -.781, .726), .053, .084, "pine")

    def canopy(self):
        # 每幅布独立包边。棚顶风皱与下摆共用同一条前缘。
        def point(s, t):
            x = 3.2 * (s - .5)
            sag = min(1, .09 + 10 * max(0, min(s, 1 - s) - .1))
            h = 2.276 + .296 * t - .126 * sag * sin(pi * t) - .026 * sin(pi * s)
            h += .022 * cos(tau * (9 * s + .14 * sin(t * pi))) + .011 * sin(tau * (3 * s + t))
            h += .032 * (s - .5) * (1 - t)
            return V((x, -.893 + 1.843 * t, h))

        for j in range(9):
            key = "sea" if j % 2 == 0 else "flax"
            us, vs = [i / 6 for i in range(7)], [i / 7 for i in range(8)]
            grid = [[point((j + u) / 9, t) for u in us] for t in vs]
            self.cloth(grid, [[(t, u) for u in us] for t in vs], (0, 0, -.006), key, "hemp")
            rows = [0, .45, 1]
            hem = [[point((j + u) / 9, 0) + V((.013 * sin(tau * j / 8) * (1 - v),
                    (-.029 + .022 * cos(3 * pi * u + j)) * (1 - v),
                    -(.122 + .07 * sin(pi * u) + .021 * sin(j * 1.41)) * (1 - v)))
                    for u in us] for v in rows]
            self.cloth(hem, [[(u, v) for u in us] for v in rows], (0, .006, 0), key + "_hem", "trim")
        for x in (-1.478, 1.478):
            self.tube([(x, -.811, 2.141), (x, -.854, 2.196), (x, -.898, 2.205)], .012)
            self.tube([(x, -.814, 2.153), (x, -.916, 2.179)], .024, "gold", 8)

        # 后沿系带穿过铜眼后绕住横梁。棚布受风弯曲，仍有实际固定点。
        for side in (-1, 1):
            x = side * 1.422
            eye = point(.5 + x / 3.2, .965)
            self.tube([eye - Z * .014, eye + Z * .012], .027, "gold", 8)
            self.tube([eye, eye + V((0, .019, .019)), (x, .947, eye.z - .009),
                       (x, .945, 2.409), (x, .907, 2.377), (x, .837, 2.389),
                       (x, .835, 2.464), eye], .009, "cord", 6)

    def sign(self):
        # 招牌切角单独展开，橙瓣图形只绘在顾客侧。
        cx, cz = -.956, 1.766
        shape = [(-.404, -.5), (.404, -.5), (.5, -.36), (.5, .36),
                 (.404, .5), (-.404, .5), (-.5, .36), (-.5, -.36)]
        sides = [self.ring([(cx + u * .582, y, cz + v * .41 + u * .037) for u, v in shape])
                 for y in (-.832, -.79)]
        uv = [(.5 + u, .5 + v) for u, v in shape]
        self.face("sign", sides[0], uv)
        self.face("teak", sides[1][::-1], uv[::-1])
        for i in range(8):
            self.quad("trim", [sides[0][i], sides[0][i-1], sides[1][i-1], sides[1][i]])
        for s in (-1, 1):
            x = cx + s * .193
            h = cz + .16 + s * .012
            self.tube([(x, -.844, h), (x, -.863, 2.165), (x, -.788, 2.168), (x, -.787, h)], .012)
            self.tube([(x, -.853, h), (x, -.824, h)], .018, "gold", 7)

    def runner(self):
        # 台前披布包过台面，流苏和边缘微错开。
        us = [i / 10 for i in range(11)]
        levels = [(-.886, .316, 0), (-.862, .57, .218), (-.869, .848, .448),
                  (-.85, .899, .501), (-.766, .9, .58), (-.31, .9, 1)]
        points = [[(-.883 + (u - .5) * .549 + .05 * v, y + (.014 * sin(17 * u) if v < .45 else 0),
                    z + (.015 * cos(11 * u) if not v else 0)) for u in us] for y, z, v in levels]
        self.cloth(points, [[(u, v) for u in us] for y, z, v in levels], (0, .003, -.003), "mat", "russet")
        for i in range(18):
            p = V((-.883 + (i / 17 - .5) * .536, -.886 + .014 * sin(i),
                   .324 + .014 * cos(11 * i / 17)))
            self.tube([p, p + V((.008 * sin(i), -.003, -.071 + .013 * sin(3 * i)))], .008, "hemp", 4)



    def pot(self, p, h, key, handles=True):
        p = V(p)
        profile = [(0, .202), (.072, .223), (.40, .324), (.62, .298), (.791, .135),
                   (.925, .116), (.938, .149), (1, .15), (1, .096), (.811, .096)]
        self.lathe(p, [(z * h, r * h) for z, r in profile], key, caps="pitch")
        if handles:
            for s in (-1, 1):
                self.tube([p + V((x * h * s, 0, z * h)) for x, z in
                           [(.11, .867), (.265, .896), (.354, .83), (.365, .709), (.271, .579)]],
                          .033 * h, key)

    def sack(self, p, h, tied=True):
        p = V(p)
        profile = [(0, .256), (.077, .335), (.46, .361), (.675, .317)]
        if tied:
            profile += [(.816, .109), (.906, .103), (1, .195), (.978, .079)]
        else:
            profile += [(.762, .293), (.821, .316), (.844, .301), (.824, .27), (.758, .255)]
        self.lathe(p, [(z * h, r * h) for z, r in profile], "sack", caps="hemp", rough=.066)
        if tied:
            self.lathe(p, [(.813*h, .133*h), (.892*h, .12*h)], "cord")
            self.tube([p + V((x*h, -.114*h, z*h)) for x, z in [(0, .86), (.09, .804), (.106, .72)]], h * .013)
        else:
            self.lathe(p, [(.766*h, .284*h), (.849*h, .202*h), (.899*h, .059*h)], "grain")
            self.tube([p + V((.055, 0, .84*h)), p + V((.128, .026, 1.15*h))], .015, "pine", 7)

    def basket(self, p, r, green=False):
        p = V(p)
        self.lathe(p, [(0, .68*r), (.12*r, .831*r), (.638*r, r), (.707*r, .934*r)],
                   "basket", 14, "shade")
        self.hoop(p + Z * (.682 * r), .974 * r, .055 * r, "hemp", 14)
        self.hoop(p + Z * (.101 * r), .823 * r, .041 * r, "cord", 14)
        for i in range(8):
            d = X * cos(i * tau / 8) + Y * sin(i * tau / 8)
            self.tube([p + d * (.834 * r) + Z * (.12 * r), p + d * (.986 * r) + Z * (.68 * r)],
                      .023 * r, "hemp", 4)
        for n, height, rad in ((10, .76, .729), (6, 1, .41), (1, 1.182, 0)):
            for i in range(n):
                a = i * tau / n + height * 2
                center = p + r * V((rad * cos(a), rad * sin(a), height + .048 * sin(i * 2)))
                f = r * self.rng.uniform(.207, .236)
                key = self.rng.choice(("lime", "lime", "lime", "yellow") if green else ("orange", "orange", "yellow"))
                profile = [(-.79, .59), (-.23, .96), (.36, .933), (.81, .57), (.922, .135)]
                self.lathe(center, [(z*f, w*f) for z, w in profile], key, 7, "leaf", .031)
                if n < 10 and i % 2 == 0:
                    a += .97
                    d = X * cos(a) + Y * sin(a)
                    start = center + Z * (.88 * f)
                    self.tube([start, start + d * (.521*f) + Z * (.622*f)], .003, "leaf", 4)
                    mid = start + f * (d * .667 + Z * .45)
                    self.sweep([[start + Z * (.023 * f * s), mid - d.cross(Z) * (.36 * f) + Z * (.023 * f * s),
                                 start + 1.7 * f * d + Z * (.61 * f + .023 * f * s),
                                 mid + d.cross(Z) * (.36 * f) + Z * (.023 * f * s)] for s in (-1, 1)], "leaf")

    def scale(self, p):
        # 空秤在柜台一侧，细杆穿过横梁中点，两只托盘均有三点吊索。
        p = V(p)
        self.lathe(p, [(0, .104), (.021, .107), (.035, .083), (.052, .048),
                       (.119, .028), (.141, .021), (.472, .016), (.5, .033),
                       (.552, .022), (.565, .008)], "dark_gold", 10)
        self.tube([p + V((-.215, 0, .49)), p + V((.215, 0, .519))], .014, "gold", 7)
        self.tube([p + V((0, -.028, .49)), p + V((0, -.045, .521))], .02, "gold", 8)
        for s in (-1, 1):
            base = p + V((s * .195, 0, .163 + s * .014))
            self.lathe(base, [(0, .057), (.033, .105), (.044, .106), (.04, .092), (.012, .054)],
                       "gold", 12)
            for i in range(3):
                a = tau * i / 3 - pi / 2
                self.tube([base + V((cos(a) * .099, sin(a) * .099, .039)), base + Z * .343], .0036, "iron", 4)
        for i, s in enumerate((.91, .69, .5)):
            self.lathe(p + V((.132 + i * .064, -.12, 0)),
                       [(0, .035*s), (.045*s, .027*s), (.054*s, .015*s), (.073*s, .017*s)], "dark_gold", 8)

    def ropes(self):
        for j in range(4):
            t = j * .012
            self.tube([(1.381 + (.081 + t) * sin(i * pi / 8), -.802 - t,
                        .984 + (.155 + t) * cos(i * pi / 8)) for i in range(16)], .01, loop=True)
        self.tube([(1.385, -.786, 1.18), (1.37, -.883, 1.124), (1.435, -.851, .971),
                   (1.463, -.857, .783), (1.404, -.861, .658)], .011)
        self.tube([(1.381, -.741, 1.159), (1.381, -.882, 1.159)], .018, "oak", 8)
        # 吊绳上穿晒干的红椒，方向不一，分出与招牌相反的次级轮廓。
        for j in range(2):
            p = V((.959 + j * .183, -.707, 2.148))
            self.tube([p + V((0, -.1, 0)), p, p - Z * (.523 + j * .093)], .007)
            for i in range(8 + 2 * j):
                a = i * 2.39 + j
                d = V((cos(a), sin(a), 0))
                start = p - Z * (.247 + i * .039)
                self.tube([start, start + d * .048 - Z * .031], .007, "leaf", 4)
                rings = []
                for dist, z, r in ((.039, .019, .009), (.067, .044, .026), (.089, .098, .022), (.076, .169, .004)):
                    c = start + d * dist - Z * z
                    rings.append([c + r * V((cos(k*tau/5), -sin(k*tau/5), 0)) for k in range(5)])
                self.sweep(rings, "russet")

    def wares(self):
        self.basket((-.858, -.569, .9), .254)
        self.basket((-.352, -.565, .895), .201, True)
        self.pot((-1.192, -.448, .895), .284, "glaze")
        self.scale((.284, -.586, .895))
        self.sack((.849, -.604, .895), .428, False)
        self.pot((1.133, -.486, .895), .372, "clay")
        self.pot((1.163, -.708, .895), .185, "glaze", False)
        self.pot((-.923, .686, 1.306), .413, "clay")
        self.pot((-.633, .682, 1.306), .298, "glaze")
        self.pot((.967, .692, 1.306), .396, "ivory")
        self.pot((.682, .672, 1.306), .298, "clay")
        for i, k in enumerate(("russet", "lapis", "hemp")):
            self.beam((.247 + .027*i, .68, 1.334 + .054*i), (.544, .68, 1.334 + .054*i),
                      .239, .055, k)
        for i, x in enumerate((-.93, -.59, -.284, .28, .57, .91)):
            self.sack((x, .681, .26), .41 + .039 * sin(2*i))
            self.pot((x, .68, .785), .344 + .042 * sin(3*i + 1), ("ivory", "clay", "glaze")[i % 3], i % 2)
        self.ropes()

    def build(self):
        self.frame()
        self.canopy()
        self.runner()
        self.sign()
        self.wares()
        # 先按 Blender -Y 顾客视角建模，绕 Z 转半圈写入顶点。FBX 前向 -Z，Unity 反射 X。
        mesh = bpy.data.meshes.new(MODEL)
        mesh.from_pydata([(-x, -y, z) for x, y, z in self.verts], [], self.faces)
        mesh.update()
        if mesh.validate() or len(mesh.loops) != len(self.tex):
            raise ValueError("网格拓扑或 UV 长度错误")
        uv = mesh.uv_layers.new(name="UVMap")
        for loop, coords in zip(mesh.loops, self.tex):
            uv.data[loop.index].uv = coords
        bm = bmesh.new()
        bm.from_mesh(mesh)
        bmesh.ops.triangulate(bm, faces=list(bm.faces))
        bmesh.ops.recalc_face_normals(bm, faces=list(bm.faces))
        bm.to_mesh(mesh)
        bm.free()
        mesh.materials.append(bpy.data.materials.new(MODEL))
        obj = bpy.data.objects.new(MODEL, mesh)
        bpy.context.collection.objects.link(obj)
        bpy.context.view_layer.objects.active = obj
        obj.select_set(True)
        return obj



def points(obj):
    return np.array([obj.matrix_world @ v.co for v in obj.data.vertices])


def check(directory, original, triangles):
    """清场后仅加载 FBX 与外置图集。逐顶点比较，核对几何、UV 与独立封闭构件。"""
    bpy.ops.wm.read_factory_settings(use_empty=True)
    bpy.ops.import_scene.fbx(filepath=str(directory / (MODEL + ".fbx")), use_anim=False, use_image_search=False)
    obj, = bpy.context.scene.objects
    mesh = obj.data
    vertices = points(obj)
    error = np.max(np.linalg.norm(vertices - original, axis=1))
    low, high = vertices.min(axis=0), vertices.max(axis=0)
    if error > .0001 or len(mesh.loop_triangles) != triangles:
        raise RuntimeError(f"FBX 往返漂移 {error:.6g} m")
    if not (np.allclose(low, [-1.60, -.95, -.04], atol=.03)
            and np.allclose(high, [1.60, .95, 2.6], atol=.03) and obj.location.length < 1e-5):
        raise RuntimeError(f"尺寸错误 {low} {high}")
    if list(mesh.materials.keys()) != [MODEL] or list(mesh.uv_layers.keys()) != ["UVMap"]:
        raise RuntimeError("材质或 UV 层丢失")
    uv = mesh.uv_layers.active.data
    if not all(0 < c < 1 for t in uv for c in t.uv):
        raise RuntimeError("图集采样越界")
    for poly in mesh.polygons:
        a, b, c = [uv[i].uv for i in poly.loop_indices]
        if poly.area <= 1e-10 or abs((a - b).cross(c - b)) <= 1e-12:
            raise RuntimeError(f"退化三角形或 UV {poly.index}")
    if any(n.vector.length < .999 for n in mesh.corner_normals):
        raise RuntimeError("非法法线")
    bm = bmesh.new()
    bm.from_mesh(mesh)
    invalid_edges = sum(not e.is_manifold or not e.is_contiguous for e in bm.edges)
    bm.transform(obj.matrix_world)
    bvh = BVHTree.FromBMesh(bm)
    # 从正面穿过预计店员头部区域，检查本模型是否挡脸，不替代游戏摄像机验收。
    for i in range(5):
        for j in range(5):
            start = V(((i - 2) * .094, 2, 1.51 + j * .075))
            if bvh.ray_cast(start, -Y, 2.28)[0] is not None:
                raise RuntimeError(f"店员头部正面被遮挡 {start}")
    top = bvh.ray_cast(V((.07, .796, 1.5)), -Z, 1)[0]
    if top is None or abs(top.z - .895) > .001:
        raise RuntimeError(f"顾客侧台面高度或方向错误 {top}")
    bm.free()
    if invalid_edges:
        raise RuntimeError(f"{invalid_edges} 条边未闭合或面朝向不一致")
    image = bpy.data.images.load(str(directory / ATLAS))
    if tuple(image.size) != (SIZE, SIZE) or image.colorspace_settings.name != "sRGB":
        raise RuntimeError("颜色图集尺寸或颜色空间错误")
    data = {"blender": bpy.app.version_string, "asset": MODEL, "vertices": len(vertices),
            "triangles": triangles, "min_blender_m": low.tolist(), "max_blender_m": high.tolist(),
            "expected_unity_min_m": [-high[0], low[2], -high[1]],
            "expected_unity_max_m": [-low[0], high[2], -low[1]],
            "max_vertex_delta_m": float(error), "invalid_edges": invalid_edges,
            "materials": list(mesh.materials.keys()), "uv": list(mesh.uv_layers.keys()),
            "degenerate_triangles": 0, "degenerate_uv": 0, "atlas": ATLAS, "size": list(image.size),
            "clear_face_rays": 25, "counter_top_m": top.z,
            "color_space": image.colorspace_settings.name}
    print("STALL", data)
    (directory / "stall.json").write_text(json.dumps(data, indent=2) + "\n", encoding="utf-8")
    return mesh.materials[0], image


def preview(directory, material, image):
    """相机与地面仅出现在回导检查图。图中画面右侧为预期 Unity 局部 +X。"""
    material.use_nodes = True
    graph = material.node_tree
    tex = graph.nodes.new('ShaderNodeTexImage')
    tex.image = image
    shader = graph.nodes["Principled BSDF"]
    graph.links.new(tex.outputs[0], shader.inputs["Base Color"])
    shader.inputs["Roughness"].default_value = .73
    scene = bpy.context.scene
    bpy.ops.mesh.primitive_plane_add(size=250)
    floor = bpy.context.object
    sand = bpy.data.materials.new("PreviewSand")
    sand.diffuse_color = (.53, .357, .188, 1)
    floor.data.materials.append(sand)
    bpy.ops.object.light_add(type='SUN', location=(3, 3, 8))
    sun = bpy.context.object
    sun.data.energy = 4.8
    sun.data.angle = .082
    sun.rotation_euler = V((-.58, -.84, -1)).to_track_quat('-Z', 'Y').to_euler()
    scene.world = bpy.data.worlds.new("PreviewSky")
    scene.world.color = (.52, .735, 1)
    bpy.ops.object.camera_add()
    scene.camera = bpy.context.object
    scene.render.engine = 'CYCLES'
    scene.cycles.samples = 16
    scene.cycles.use_denoising = True
    scene.render.resolution_x, scene.render.resolution_y = 1440, 1080
    scene.render.resolution_percentage = 100
    scene.view_settings.look = 'AgX - Medium High Contrast'
    for name, loc, target, lens in [
            ("front", (0, 6.5, 2.05), (0, 0, 1.25), 51),
            ("angle", (-3.59, 5.83, 3.63), (0, 0, 1.32), 48)]:
        scene.camera.location = loc
        scene.camera.rotation_euler = (V(target) - V(loc)).to_track_quat('-Z', 'Y').to_euler()
        scene.camera.data.lens = lens
        scene.render.filepath = str(directory / f"stall-{name}.png")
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
    obj = Stall().build()
    original, triangles = points(obj), len(obj.data.loop_triangles)
    bpy.ops.export_scene.fbx(filepath=str(directory / (MODEL + ".fbx")), use_selection=True,
                             object_types={'MESH'}, apply_unit_scale=True, apply_scale_options='FBX_SCALE_UNITS',
                             bake_space_transform=True, axis_forward='-Z', axis_up='Y', bake_anim=False)
    atlas(directory / ATLAS)
    material, image = check(directory, original, triangles)
    if args.preview:
        preview(directory, material, image)


if __name__ == "__main__":
    main()
