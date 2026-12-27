"""A04-04 / Q01 材质对照。只用程序化几何和着色，避免引入外部资产与图像依赖。"""

import argparse
import json
import random
import sys
import time
from math import cos, pi, sin, tau
from pathlib import Path

import bpy
from mathutils import Vector as V


def color(rgb):
    return tuple((x / 255) ** 2.2 for x in bytes.fromhex(rgb)) + (1.,)


def material(name, rgb, rough=.66, metal=0., grain=None, relief=.002):
    """两套材质共享底色家族。各向异性纹理的坐标按各构件木纹或织纹方向定向。"""
    m = bpy.data.materials.new(name)
    m.use_nodes = True
    graph = m.node_tree
    shader = graph.nodes.get("Principled BSDF")
    rgb = color(rgb)
    shader.inputs["Base Color"].default_value = rgb
    shader.inputs["Roughness"].default_value = rough
    shader.inputs["Metallic"].default_value = metal
    if not grain:
        return m
    xyz = graph.nodes.new("ShaderNodeTexCoord")
    stretch = graph.nodes.new("ShaderNodeVectorMath")
    stretch.operation = 'MULTIPLY'
    stretch.inputs[1].default_value = grain
    graph.links.new(xyz.outputs['Object'], stretch.inputs[0])
    noise = graph.nodes.new("ShaderNodeTexNoise")
    noise.inputs["Scale"].default_value = 1.
    noise.inputs["Detail"].default_value = 6.
    noise.inputs["Roughness"].default_value = .63
    noise.inputs["Distortion"].default_value = 1.05
    graph.links.new(stretch.outputs[0], noise.inputs["Vector"])
    ramp = graph.nodes.new("ShaderNodeValToRGB")
    for j, (pos, multiplier) in enumerate([(.3, .16), (.657, 1.56)]):
        stop = ramp.color_ramp.elements[j]
        stop.position = pos
        stop.color = [min(c*multiplier, 1.) for c in rgb[:3]] + [1.]
    graph.links.new(noise.outputs["Fac"], ramp.inputs[0])
    bump = graph.nodes.new("ShaderNodeBump")
    bump.inputs["Distance"].default_value = relief
    bump.inputs["Strength"].default_value = .55
    graph.links.new(noise.outputs["Fac"], bump.inputs["Height"])
    if name == "Canvas":
        # 实际纱线比木纹细得多，以两组交叉纹给高光添加低幅起伏。
        ramp.color_ramp.elements[0].color = color("bfa475")
        ramp.color_ramp.elements[1].color = color("faefcf")
        bump.inputs["Strength"].default_value = .25
    if name == "Green":
        ramp.color_ramp.elements[0].color = color("725136")
        ramp.color_ramp.elements[0].position = .339
        ramp.color_ramp.elements.new(.374).color = color("133f46")
    DETAILS.append((graph, ramp.outputs[0], shader.inputs["Base Color"]))
    DETAILS.append((graph, bump.outputs[0], shader.inputs["Normal"]))
    return m


def geometry(name, vertices, faces, mat, bevel=0., smooth=False):
    mesh = bpy.data.meshes.new(name)
    mesh.from_pydata(vertices, [], faces)
    mesh.update()
    obj = bpy.data.objects.new(name, mesh)
    SCENE.collection.objects.link(obj)
    mesh.materials.append(mat)
    if smooth:
        mesh.polygons.foreach_set('use_smooth', [True] * len(mesh.polygons))
    if bevel:
        mod = obj.modifiers.new("Soft edges", 'BEVEL')
        mod.width = bevel
        mod.segments = 2
        mod.harden_normals = True
    return obj


def surface(name, rows, mat, bevel=0., smooth=False, closed=False):
    """行间缝合。封闭截面用于船板、肋骨、缆索与木桩，开放截面用于帆、海面和山形。"""
    size = len(rows[0])
    faces = []
    for i in range(len(rows)-1):
        for j in range(size if closed else size-1):
            a = i * size + j
            b = i * size + (j + 1) % size
            faces.append((a, b, b+size, a+size))
    if closed:
        faces.extend([tuple(reversed(range(size))), tuple(range((len(rows)-1)*size, len(rows)*size))])
    return geometry(name, [v for row in rows for v in row], faces, mat, bevel, smooth)


def plank(center, size, mat, angle=0., bevel=.007, name="Board"):
    dx, dy, dz = [v/2 for v in size]
    c, s = cos(angle), sin(angle)
    return surface(name, [[V(center) + V((x*c-y*s, x*s+y*c, z))
                           for x, y in [(-dx, -dy), (dx, -dy), (dx, dy), (-dx, dy)]]
                          for z in (-dz, dz)], mat, bevel=bevel, closed=True)


def rod(a, b, r, mat, n=10, r2=None, name="Spar", bevel=0.):
    a, b = V(a), V(b)
    x = (b-a).orthogonal().normalized()
    y = (b-a).normalized().cross(x)
    return surface(name, [[p + radius * (x*cos(tau*i/n) + y*sin(tau*i/n)) for i in range(n)]
                          for p, radius in ((a, r), (b, r if r2 is None else r2))], mat,
                   closed=True, bevel=bevel)


def cord(points, radius, mat, name="Hemp"):
    curve = bpy.data.curves.new(name, type='CURVE')
    curve.dimensions = '3D'
    curve.bevel_depth = radius
    curve.bevel_resolution = 1
    curve.use_fill_caps = True
    path = curve.splines.new('POLY')
    path.points.add(len(points)-1)
    path.points.foreach_set("co", [v for p in points for v in (*p, 1.)])
    obj = bpy.data.objects.new(name, curve)
    SCENE.collection.objects.link(obj)
    curve.materials.append(mat)


def line(a, b, radius=.009, sag=.035, mat=None):
    cord([V(a).lerp(V(b), i/20) - V((0, 0, sag*sin(pi*i/20))) for i in range(21)],
         radius, mat or HEMP)


def winding(x, y, z, r, mat, turns, gauge=.012, spiral=False):
    pts = []
    for i in range(turns*32 + 1):
        t, h = tau*i/32, gauge*1.95*i/32
        size = (r + h if spiral else r) + .001*cos(3*t)
        pts.append((x+size*cos(t), y+size*sin(t), z + (.002*cos(t) if spiral else h)))
    cord(pts, gauge, mat, "Lashing")


def skin(u, t, bulge=0.):
    """半宽随纵向站位和肋位变化。u 由船尾到船首，t 由龙骨到舷缘。"""
    sheer = .58 + .14*(2*u-1)**2 + .14*u**5
    half = (1.022 - .43*(1-u)**3) * (1 - u**3.05)
    x = (4.24*u-2.125) + (.19*u-.12*(1-u)) * t
    z = -.32 + .17*(2*u-1)**4 + (sheer+.32-.17*(2*u-1)**4) * t**1.58
    w = (.048 + .952*sin(t*1.39)**.76) * half + bulge
    return V((x, w, z))


def hull(trim_only=False, profile=skin):
    skin = profile
    # 每一道板独立收边，便于侧光显出接缝。拍样的船艏朝 Blender +X。
    for side in (-1, 1):
        for j in range(12):
            lo, hi = j/12, (j+1)/12
            mat = (PITCH if j < 5 else (PAINT if j in (7, 8, 9) else WOOD[j % len(WOOD)]))
            rows = []
            for i in range(33):
                u = i/32
                ring = [skin(u, t, w) for t, w in
                        ((lo, -.032), (lo, .010), (hi, .001), (hi, -.032))]
                for p in ring:
                    p.y *= side
                rows.append(ring if side == 1 else ring[::-1])
            surface("Strake", rows, mat, bevel=.0025, closed=True)
        for t, r, w, mat in [(1., .039, -.014, CAP), (.846, .016, .013, HONEY),
                             (.81, .009, .009, IVORY), (.583, .019, .014, HONEY)]:
            pts = [skin(i/48, t, w) for i in range(49)]
            cord([(p.x, side*p.y, p.z) for p in pts], r, mat, "Rubbing strake")
        for i in range(1, 20):
            u = i/20
            pts = [skin(u, j/20, -.055) for j in range(6, 21)]
            cord([(p.x, p.y*side, p.z) for p in pts], .032, CAP, "Frame")
            for j in (6, 7, 8, 10, 11):
                p = skin(u, (j+.48)/12, .008)
                p.y *= side
                rod(p, p+V((0, side*.004, 0)), .0075, IRON, n=7, name="Fastener")
    # 立艉板和艏材，舵与舵柄
    rows = []
    for j in range(1, 13):
        x, y, z = skin(0, j/12)
        rows.append([(x-.01, -y, z), (x+.035, -y, z), (x+.035, y, z), (x-.01, y, z)])
    surface("Transom", rows, CAP, closed=True)
    rod((2.11, 0, -.16), (2.34, 0, 1.), .063, CAP, r2=.053)
    if not trim_only:
        plank((-2.34, 0, .23), (.17, .06, 1.16), CAP)
        rod((-2.37, 0, .78), (-1.30, .24, .91), .046, HONEY, r2=.027)
        # 底板与横凳保留独立的板缝
        for j in range(-6, 7):
            y = .112*j
            valid = [skin(i/80, .78) for i in range(1, 80) if skin(i/80, .78).y > abs(y)+.067]
            a, b = valid[0].x, valid[-1].x
            plank(((a+b)/2, y, .29), (b-a, .11, .046), random.choice(WOOD))
        for u in (.13, .32, .67, .86):
            x, y, _ = skin(u, .935)
            for j in (-1, 1):
                width = min(skin(u+.018*j+s*.017, .92).y for s in (-1, 1))
                plank((x+j*.069, 0, .535), (.134, 2*width-.064, .048), CROSS)
            for side in (-1, 1):
                plank((x, side*(y-.14), .40), (.1, .07, .22), CAP)
    # 两条短系缆围住填絮麻绳护舷，水线处留少量活动余量。
    for u in (.225, .702):
        p = skin(u, 1.)
        x, y, z = p.x, -p.y-.054, p.z
        cord([(x, y+.16, z-.051), (x, y+.095, z+.041), (x, y-.032, z-.009),
              (x, y-.061, z-.089)], .016, HEMP)
        rope = []
        for j in range(385):
            v = j/384
            t = v*12*tau
            r = .031+.054*sin(pi*v)**.54
            rope.append((x+r*cos(t), y-.061+r*sin(t), z-.36+.274*v))
        cord(rope, .013, HEMP)
        rod((x, y-.061, z-.36), (x, y-.061, z-.083), .034, HEMP)
        for j in range(2):
            for sign in (-1, 1):
                plait = []
                for i in range(49):
                    v = i/48
                    t = .76*j + .33 + sign*v*tau*.83
                    r = .046+.055*sin(pi*v)**.54
                    plait.append((x+r*cos(t), y-.061+r*sin(t), z-.36+.274*v))
                cord(plait, .006, CAP)
        for sign in (-1, 1):
            cord([(x+sign*.083*sin(pi*i/12)**.51, y-.093, z-.356+.024*i) for i in range(13)],
                 .008, CAP)
    if trim_only:
        return
    winding(-.43, -.42, .329, .06, HEMP, 6, spiral=True)
    for side in (-1, 1):
        rod((-1.54, side*.55, .607), (.62, side*.54, .595), .027, HONEY, r2=.023)
        plank((-1.54, side*.55, .617), (.66, .118, .036), CAP, bevel=.016, name="Oar")
    for x in (-1.84, 1.73):
        w = -.39 if x < 0 else -.22
        rod((x, w, .52), (x, w, .85), .038, CAP)
        rod((x-.12, w, .813), (x+.12, w, .813), .023, CAP)
        winding(x, w, .75, .047, HEMP, 2)


def canvas(u, v):
    # 让帆面鼓起，并在接缝和帆脚形成细微张力皱褶
    x = .65 - u * (2.29 + .67*v) - .013*v
    y = -.07 + .24*sin(u*pi)*sin(v*pi) + .054*u
    y += .011*sin(tau*(u*8 + .08*cos(v*pi)))*sin(v*pi)
    y += .012*sin((u+v*.14)*87)*(1-v)**4
    z = 1.03 + .26*u + v*(2.48-.79*u) - .12*sin(pi*u)
    return V((x, y, z))


def sail():
    rod((.72, 0, .30), (.72, 0, 3.98), .073, SPAR, n=16, r2=.043)
    # 斜撑支撑帆角，撑杆在帆的背面
    rod((.78, .24, .80), (-2.44, .30, 3.09), .037, SPAR, n=12, r2=.028)
    sail_panel()
    line(canvas(0, 1), (.72, 0, 3.79))
    line(canvas(1, 1), (-2.39, .30, 3.052))
    line(canvas(1, 0), (-1.84, -.39, .808), .012, .06)
    for side in (1, -1):
        line((.72, 0, 3.64), (.16, side*.907, .68), .010)
        line((.72, 0, 3.54), (.112, side*.93, .68), .006)
        rod((.16, side*.90, .43), (.16, side*.90, .752), .044, CAP)
        winding(.16, side*.90, .654, .049, HEMP, 3)
    line((.72, 0, 3.79), (2.31, 0, .94), .013)
    winding(.72, 0, 3.58, .056, HEMP, 9, .011)
    winding(.72, 0, .93, .081, HEMP, 6, .014)
    # 将斜撑下端挂到桅杆，缆绳前支和尾纤都有实物受力点。
    for j in range(3):
        cord([(.655, -.066, .943+j*.027), (.709, .217, .80+j*.018),
              (.791, .253, .784+j*.018), (.834, .231, .82+j*.018),
              (.793, .035, .93+j*.023)], .011, HEMP)
    winding(.721, 0, 3.773, .052, HEMP, 2, .011)
    winding(2.312, 0, .845, .068, HEMP, 4)
    sail_patches()
    pennant()


def sail_panel():
    for a, b in ((0, .056), (.056, .92), (.92, .945), (.945, 1)):
        mat = OCHRE if a in (0, .92) else CLOTH
        seg = max(2, round((b-a)*36))
        surface("Canvas", [[canvas(i/128, a+(b-a)*j/seg) for i in range(129)]
                            for j in range(seg+1)], mat, smooth=True)
    for i in range(9):
        cord([canvas(i/8, j/40)-V((0, .006, 0)) for j in range(41)],
             .009 if i in (0, 8) else .004, HEM, "Stitched seam")
    for v in (0., .2, .375, 1.):
        cord([canvas(i/128, v)-V((0, .006, 0)) for i in range(129)],
             .005 if 0 < v < 1 else .013, HEM, "Reef band")
        if v in (0., 1.):
            continue
        for i in range(10):
            u = (i+.5)/10
            start = canvas(u, v)
            cord([start-V((.018*sin(i+t), .017, .105*t)) for t in (0., .5, 1.)], .005, HEMP)
    for i in range(11):
        p = canvas(0., i/10)
        winding(.72, 0, p.z, .096, HEMP, 1, .007)
        line(p, (.72, -.093, p.z), radius=.006, sag=0.)


def sail_patches():
    # 补帆和沿边针脚仅代表手工修补方式。
    for u, v, du, dv in ((.73,.31,.091,.10), (.156,.67,.063,.085)):
        def patch(i, j):
            return canvas(u+i*du, v+j*dv)-V((0, .004, 0))
        surface("Sail repair", [[patch(i/20, j/10) for i in range(21)] for j in range(11)],
                HEM, smooth=True)
        for i in range(8):
            for a, b in ((0., 1.), (1., 0.)):
                for side in (.03, .97):
                    cord([patch(a*t+b*side, b*t+a*side)-V((0, .006, 0))
                          for t in (i/8, (i+.45)/8)], .0026, CLOTH)


def pennant():
    # 无国家图样，避免锁定尚未定案的阵营
    surface("Pennant", [[(.72-i*.040, -.053+.08*sin(i*.37), 3.94-.24*v*(1-i/26)-.004*i+.032*sin(i*.25))
                          for i in range(26)] for v in (0, 1)], OCHRE, smooth=True)


def barrel(x, y, bottom, size):
    def ring(a, z, inset=0.):
        r = size*(.264+.050*sin(pi*z)) + inset
        return (x+r*cos(a), y+r*sin(a), bottom+size*.86*z)

    for i in range(16):
        a, b = tau*(i+.013)/16, tau*(i+.987)/16
        rows = [[ring(a, z), ring(b, z), ring(b, z, -.025), ring(a, z, -.025)]
                for z in [j/8 for j in range(9)]]
        surface("Stave", rows, random.choice(STAVES), closed=True, bevel=.003)
    for z in (.072, .27, .73, .928):
        surface("Hoop", [[ring(tau*i/32, h, .009) for i in range(33)]
                         for h in (z-.024, z+.024)], IRON)
    rod((x, y, bottom+.01), (x, y, bottom+.833*size), .249*size, WOOD[0], n=24)


def basket(x, y, z, size):
    for i in range(20):
        a = tau*i/20
        rod((x+size*.74*cos(a), y+size*.74*sin(a), z),
            (x+size*cos(a), y+size*sin(a), z+size*.9), .009, HONEY)
    for j in range(13):
        points = []
        for i in range(81):
            a = tau*i/80
            r = size*(.745+.25*j/12) + .009*cos(10*a+j*pi)
            points.append((x+r*cos(a), y+r*sin(a), z+size*(.04+.066*j)))
        cord(points, .008, HEMP, "Wicker")
    winding(x, y, z+size*.90, size, HEMP, 1, .014)


def piling(x, y, top):
    rod((x, y, -.86), (x, y, top), .157, POST, n=14, r2=.13, bevel=.009, name="Pile")
    rod((x, y, top-.009), (x, y, top+.001), .122, WOOD[2], n=14)
    rod((x, y, -.49), (x, y, .118), .162, PITCH, n=14, r2=.148, name="Tide mark")
    winding(x, y, top-.217, .153, HEMP, 5, .015)
    for j in range(13):
        a = random.uniform(0, tau)
        end = (x+.152*cos(a), y+.152*sin(a), random.uniform(0., .088))
        rod((x, y, end[2]), end, random.uniform(.009, .022), HEM, n=6, r2=.006, name="Barnacle")


def dock():
    for i in range(53):
        x = 1.62-.229*i
        plank((x, 2.62+random.uniform(-.05, .05), .56+random.uniform(-.005, .005)),
              (.224, 2.38, .094), random.choice(BOARDS))
        for y in (1.66, 3.61):
            rod((x, y, .588), (x, y, .612), .013, IRON, n=8)
    for y in (1.68, 3.60):
        plank((-4.28, y, .404), (12.18, .16, .22), CAP)
        for i in range(7):
            x = 1.50 - 1.76*i
            piling(x, y-.112 if y < 2 else y+.12, random.uniform(.93, 1.206))
            rod((x, y, -.22), (x-.87, y, .503), .078, POST)
    for x, y, s in [(-3.45, 1.97, 1.22), (-4.10, 2.46, 1.09), (-2.94, 2.67, 1.30),
                    (.76, 3.08, .98), (-2.27, 1.94, .82)]:
        barrel(x, y, .605, s)
    basket(-1.62, 1.93, .607, .30)
    basket(-1.75, .07, .32, .205)
    winding(.78, 1.97, .63, .105, HEMP, 6, .017, True)
    fish_net(-5.41, 1.364, .857, 1.58, .702, HEM)
    line((-2.04, 1.56, .865), (-2.20, .40, .68), .017, .117)
    line((1.49, 1.56, .81), (2.26, .043, .86), .017, .105)
    piling(3.43, -.25, 1.03)
    line((3.43, -.25, .91), (2.28, -.06, .91), .022, .145)


def palm(x, y, z, h, lean):
    trunk = [V((x+lean*t**2, y+.07*h*t, z+h*t)) for t in [i/19 for i in range(20)]]
    for i, (a, b) in enumerate(zip(trunk, trunk[1:])):
        rod(a, b, .029*h-i*h*.0007, BARK, r2=.026*h-i*h*.00065, n=8, name="Palm")
    for i in range(15):
        a = (i+random.uniform(-.21, .21))*2.40
        out = V((cos(a), sin(a), 0))
        axis = V((-sin(a), cos(a), 0))
        lift = .48 - .038*i
        def point(t):
            return trunk[-1] + h*(t*(.39+.006*i)*out + V((0, 0, lift*t-.31*t*t)))
        cord([point(t/12) for t in range(13)], .0024*h, BARK)
        shade = random.choice(FOLIAGE)
        vertices = []
        for j in range(13):
            t = j/14
            spread = .079*h*(.26+.74*sin(pi*t))
            for sign in (-1, 1):
                tip = point(t+.16) + spread*(axis*sign-V((0, 0, random.uniform(.45, 1.))))
                vertices.extend([point(t), point(t+.075), tip, tip-out*h*.021])
        geometry("Frond", vertices, [(n, n+1, n+2, n+3) for n in range(0, len(vertices), 4)], shade)



def thicket(x, y, z, height, mat):
    """近岸地被与树冠由错层叶簇组成，保留局部透光。"""
    pts, tris = [], []
    for i in range(13):
        az = tau*i/13
        r = random.uniform(.5, 1.1)*height
        p = V((x, y, z))
        d = V((cos(az), sin(az), random.uniform(.72, 1.5))) * r
        perp = V((-sin(az), cos(az), 0)) * (.31*height)
        mid = p+.54*d+V((0, 0, .28*height))
        f = len(pts)
        pts.extend([p, mid-perp, p+d, mid+perp, mid+V((0, 0, .14*height))])
        tris.extend([(f, f+1, f+4), (f+4, f+1, f+2), (f+2, f+3, f+4), (f+4, f+3, f)])
    geometry("Thicket", pts, tris, mat)



def fish_net(x, y, z, width, depth, mat):
    """网线逐行错位，模拟挂起的菱形网。"""
    def knot(u, v):
        return (x+u*width+.026*sin(17*v), y-.08*sin(u*21)*v,
                z-v*depth-.16*sin(u*pi)+.043*v*cos(14*u))
    columns = 28
    rows = 24
    cord([knot(i/columns, 0.) for i in range(columns+1)], .015, HEMP)
    for i in range(0, columns+1, 4):
        p = V(knot(i/columns, .0))
        rod(p-V((.029, 0, 0)), p+V((.029, 0, 0)), .032, HONEY, n=9)
    for j in range(rows):
        cord([knot(i/columns, (j+i%2)/rows) for i in range(columns+1)], .0032, mat)


def lantern(x, y, top):
    rod((x, y, top), (x, y, top-.205), .008, IRON)
    rod((x, y, top-.24), (x, y, top-.17), .12, IRON, r2=.035)
    rod((x, y, top-.46), (x, y, top-.245), .094, HONEY, n=8)
    rod((x, y, top-.493), (x, y, top-.445), .108, IRON)
    for i in range(8):
        dx, dy = .097*cos(tau*i/8), .097*sin(tau*i/8)
        rod((x+dx, y+dy, top-.46), (x+dx, y+dy, top-.235), .008, IRON)


def fish_shed(x, y, base):
    """木桩高脚小棚。手工覆板和棕榈叶屋顶用于验证港口天际线节奏。"""
    plank((x, y, base), (3.26, 2.29, .145), CAP)
    for dx in (-1.42, 1.42):
        for dy in (-.94, .94):
            rod((x+dx, y+dy, -.22), (x+dx, y+dy, base+1.81), .075, POST)
    for j in range(22):
        if j < 9 or j > 15:
            plank((x-1.307+j*.126, y-.889, base+.9), (.12, .047, 1.7), random.choice(STAVES))
    for j in range(9):
        plank((x, y+.91, base+.17+j*.18), (2.84, .045, .173), WOOD[2])
        plank((x+1.393, y, base+.17+j*.18), (.05, 1.88, .17), CAP)
    for side in (-1, 1):
        for j in range(32):
            dx = (j-15.5)*.115
            a = V((x+dx, y, base+2.41))
            b = V((x+dx, y+side*random.uniform(1.25, 1.40), base+random.uniform(1.53, 1.59)))
            d = V((.082, 0, 0))
            geometry("Thatch", [a-d, a+d, b+d, b-d], [(0, 1, 2, 3)], random.choice([HEMP, HEM, HONEY]))
        surface("Roof", [[(x+dx, y+side*i*1.25, base+2.39-.86*i) for dx in (-1.82, 1.82)]
                         for i in (0, 1)], CAP)
    for side in (-1, 1):
        geometry("Gable", [(x+1.391*side, y, base+2.37), (x+1.391*side, y-.948, base+1.67),
                           (x+1.391*side, y+.948, base+1.67)], [(0, 1, 2)], WOOD[0])
        rod((x+side*1.446, y-1., base+1.70), (x+side*1.446, y+.99, base+1.70), .066, CAP)
        rod((x+side*1.446, y-1., base+1.05), (x+side*1.446, y+.99, base+1.05), .044, CAP)
    fish_net(x-1.37, y-1.08, base+1.49, 1.04, 1.04, HEMP)
    lantern(x+.91, y-1.15, base+1.64)
    basket(x+.98, y-1.00, base+.081, .29)
    for j in range(3):
        plank((x+.11, y-1.22-.23*j, base-.08-.12*j), (1.31, .257, .127), CAP)
    rod((x-1.86, y, base+2.41), (x+1.86, y, base+2.41), .07, CAP)


def canopy(x, y, z, r, mat):
    rows = []
    for j in range(5):
        h = j/4
        radius = r*sin(pi*h)
        rows.append([(x+radius*cos(tau*i/12), y+radius*sin(tau*i/12),
                      z+(h-.36)*r*.97+r*.18*sin(i*pi/2+x*35+j*3)*sin(pi*h))
                     for i in range(13)])
    surface("Canopy", rows, mat, smooth=True)


def coast():
    # 几何山脊分层，以不同的空气透视颜色表现远近
    for k, (depth, height) in enumerate([(90., 8.), (58., 6.), (31., 3.52)]):
        rows = []
        for j in range(19):
            row = []
            for i in range(161):
                x = (i-80)*depth/42
                y = depth + (j-9)*depth/47
                z = (.84+.23*sin(x*.29+k)+.15*cos(.43*x+.47*k)+random.uniform(-.10,.10))
                z *= (.34 + .61*sin(x*.119+k*.5)) * sin(j*pi/18)
                row.append((x, y, height*z-.18))
            rows.append(row)
        surface("Ridge", rows, HILLS[k], smooth=True)
        if k == 2:
            for row in rows[1:11]:
                for p in row[::2]:
                    if p[2] > -.025:
                        for idx in range(5):
                            canopy(p[0]+random.uniform(-.76, .76), p[1]+random.uniform(-.45, .45),
                                   p[2]-.10, random.uniform(.43, 1.05), random.choice(HILLS[2:]))
    # 侧海滩
    surface("Cay", [[(-21+i*.46, 3+j*.79+sin(i*.27),
                      -.20+sin(j*.25)*1.36-.004*(i-18)**2) for i in range(36)]
                    for j in range(13)], SAND)
    for i in range(21):
        x = random.uniform(-17.7, -11.6)
        palm(x, random.uniform(8.4, 12.2), .05, random.uniform(2.4, 5.47), random.uniform(-1.,1.31))
    for i in range(63):
        x = random.uniform(-17., -7.)
        y = random.uniform(6.69, 8.9)
        thicket(x, y, .54, random.uniform(.43, 1.43), random.choice(FOLIAGE))
    fish_shed(-10.31, 4.58, 1.01)
    for i in range(5):
        x = -1.56+i*.93
        y = 8.9+.83*cos(i*1.6)
        z = 3.68+.52*sin(i*1.49)
        for sign in (-1, 1):
            pts = [(x, y, z), (x+sign*.14, y, z+.095), (x+sign*.27, y, z+.065),
                   (x+sign*.12, y+.021, z+.051)]
            geometry("Tern", pts, [(0, 1, 2, 3)], IRON)


def saltwater():
    water = material("Lagoon", "269d99", .055)
    graph = water.node_tree
    shader = graph.nodes.get("Principled BSDF")
    shader.inputs["Transmission Weight"].default_value = .56
    shader.inputs["IOR"].default_value = 1.333
    noise = graph.nodes.new("ShaderNodeTexNoise")
    noise.inputs["Scale"].default_value = 39.
    noise.inputs["Detail"].default_value = 3.8
    noise.inputs["Roughness"].default_value = .58
    noise.inputs["Distortion"].default_value = .22
    bump = graph.nodes.new("ShaderNodeBump")
    bump.inputs["Distance"].default_value = .092
    bump.inputs["Strength"].default_value = .63
    graph.links.new(noise.outputs["Fac"], bump.inputs["Height"])
    graph.links.new(bump.outputs[0], shader.inputs["Normal"])
    def wave(i, j):
        # 密集曲面留在镜头周围，远处逐渐放大网格
        x = (i-135)*.052 + .000000004*(i-135)**5
        y = (j-88)*.049 + .000000004*(j-88)**5
        z = .03*sin(x*3.66+y*6.38) + .026*sin(y*11.77-2.73*x) + .014*sin(11.*x+14.*y)
        z += .0034*cos(23.7*y-12.8*x)
        return x, y, z
    surface("Water", [[wave(i, j) for i in range(271)] for j in range(224)], water, smooth=True)
    plank((0, 0, -1.35), (50., 50., .1), BOTTOM, bevel=0.)


def light_and_camera():
    world = SCENE.world = bpy.data.worlds.new("Trade wind sky")
    world.use_nodes = True
    graph = world.node_tree
    bg = graph.nodes["Background"]
    bg.inputs["Strength"].default_value = 1.48
    xyz = graph.nodes.new("ShaderNodeTexCoord")
    sep = graph.nodes.new("ShaderNodeSeparateXYZ")
    graph.links.new(xyz.outputs["Normal"], sep.inputs[0])
    altitude = graph.nodes.new("ShaderNodeMath")
    altitude.operation = "MULTIPLY"
    altitude.inputs[1].default_value = -3.92
    graph.links.new(sep.outputs["Z"], altitude.inputs[0])
    ramp = graph.nodes.new("ShaderNodeValToRGB")
    ramp.color_ramp.elements[0].color = color("ffeabf")
    ramp.color_ramp.elements[1].color = color("347ac4")
    ramp.color_ramp.elements.new(.37).color = color("70b7de")
    graph.links.new(altitude.outputs[0], ramp.inputs[0])

    # 在世界方向上压缩云带，不读入额外 HDRI。
    scale = graph.nodes.new("ShaderNodeVectorMath")
    scale.operation = 'MULTIPLY'
    scale.inputs[1].default_value = (3.6, 5., 18.)
    graph.links.new(xyz.outputs["Normal"], scale.inputs[0])
    cloud = graph.nodes.new("ShaderNodeTexNoise")
    cloud.inputs["Scale"].default_value = 1.83
    cloud.inputs["Detail"].default_value = 4.
    cloud.inputs["Roughness"].default_value = .58
    graph.links.new(scale.outputs[0], cloud.inputs["Vector"])
    cover = graph.nodes.new("ShaderNodeValToRGB")
    cover.color_ramp.elements[0].position = .50
    cover.color_ramp.elements[1].position = .672
    graph.links.new(cloud.outputs["Fac"], cover.inputs[0])
    sky = graph.nodes.new("ShaderNodeMixRGB")
    sky.inputs[2].default_value = (1.54, 1.41, 1.29, 1.)
    graph.links.new(cover.outputs[0], sky.inputs[0])
    graph.links.new(ramp.outputs[0], sky.inputs[1])
    graph.links.new(sky.outputs[0], bg.inputs["Color"])
    sun = bpy.data.lights.new("Sun", 'SUN')
    sun.energy = 5.6
    sun.angle = .038
    sun.color = (1., .82, .59)
    lamp = bpy.data.objects.new("Sun", sun)
    SCENE.collection.objects.link(lamp)
    lamp.rotation_euler = V((-6., 3.12, -4.)).to_track_quat('-Z', 'Y').to_euler()
    camera = bpy.data.cameras.new("Pier")
    obj = bpy.data.objects.new("Pier", camera)
    SCENE.collection.objects.link(obj)
    obj.location = (4.2, -7.2, 2.24)
    camera.lens = 33.
    obj.rotation_euler = (V((.15, .1, 1.758))-obj.location).to_track_quat('-Z', 'Y').to_euler()
    camera.dof.use_dof = True
    camera.dof.focus_distance = 8.0
    camera.dof.aperture_fstop = 1.25
    SCENE.camera = obj


def palette():
    global WOOD, POST, HONEY, IRON, CAP, PAINT, PITCH, IVORY, CROSS, SPAR, BOARDS, STAVES
    global HEMP, HEM, OCHRE, CLOTH, HILLS, SAND, FOLIAGE, BARK, BOTTOM
    grain = (3.6, 39, 86)
    upright = (64, 67, 3.5)
    cross = (47, 2.4, 64)
    WOOD = [material("Oak", rgb, grain=grain) for rgb in ("9f5830", "b46a37", "814726", "9c5d35")]
    CAP = material("Varnish", "703c23", .39, grain=grain)
    CROSS = material("Seat", "a67048", grain=cross)
    HONEY = material("Ochre", "e8a754", grain=grain)
    POST = material("Post", "785141", grain=upright, relief=.008)
    SPAR = material("Mast", "a46034", .53, grain=upright)
    IRON = material("Iron", "373331", .41, .64, (38, 38, 38))
    PAINT = material("Green", "15636c", .51, grain=grain, relief=.0035)
    PITCH = material("Tar", "2a2926", .32, grain=grain)
    IVORY = material("Lime", "f7dda6", grain=grain)
    BOARDS = [material("Dock", rgb, grain=cross, relief=.004) for rgb in ("79503d", "946347", "936447")]
    STAVES = [material("Staves", rgb, grain=upright) for rgb in ("995f32", "925731", "774023")]
    HEMP = material("Hemp", "ba905a", grain=(80, 80, 80))
    HEM = material("Seams", "af9263", grain=(89, 89, 89))
    OCHRE = material("Red ochre", "b34023", grain=(34, 34, 111), relief=.00035)
    CLOTH = material("Canvas", "f6e1b7", .85, grain=(4., 12., 18.), relief=.00036)
    HILLS = [material("Mist", rgb) for rgb in ("a2bac3", "799799", "567f72", "708e72", "5e8578", "708971")]
    for m in HILLS:
        shader = m.node_tree.nodes.get("Principled BSDF")
        shader.inputs["Emission Color"].default_value = color("7d9fba")
        shader.inputs["Emission Strength"].default_value = .35
    FOLIAGE = [material("Leaf", rgb) for rgb in ("305e35", "67842d", "9eac3a", "366644")]
    BARK = material("Palm", "664534")
    SAND = material("Sand", "ebc48a")
    BOTTOM = material("Seabed", "6ac9b7", grain=(.36, .57, 2.), relief=.001)


def build():
    palette()
    hull()
    sail()
    dock()
    coast()
    saltwater()
    light_and_camera()


def render(args):
    SCENE.render.engine = 'CYCLES'
    prefs = bpy.context.preferences.addons["cycles"].preferences
    if not args.cpu:
        prefs.compute_device_type = 'OPTIX'
        prefs.refresh_devices()
        for d in prefs.devices:
            d.use = d.type == 'OPTIX'
        if not any(d.use for d in prefs.devices):
            raise RuntimeError("No OptiX GPU found; pass --cpu")
        SCENE.cycles.device = 'GPU'
    SCENE.cycles.samples = args.samples
    SCENE.cycles.max_bounces = 6
    SCENE.cycles.use_denoising = True
    SCENE.render.resolution_x = args.width
    SCENE.render.resolution_y = args.width*9//16
    SCENE.render.resolution_percentage = 100
    SCENE.render.image_settings.file_format = 'PNG'
    SCENE.render.image_settings.color_mode = 'RGB'
    SCENE.view_settings.view_transform = "AgX"
    SCENE.view_settings.look = 'AgX - Medium High Contrast'
    SCENE.view_settings.exposure = -.2
    if args.detail:
        camera = SCENE.camera
        camera.location = (2.49, -3.43, 1.22)
        target = V((.61, -.70, .632))
        camera.data.lens = 54.
        camera.data.dof.focus_distance = (camera.location-target).length
        camera.data.dof.aperture_fstop = 3.4
        camera.rotation_euler = (target-camera.location).to_track_quat('-Z', 'Y').to_euler()
    for style in ('flat', 'grain'):
        if args.style != 'both' and args.style != style:
            continue
        if style == 'grain':
            for graph, src, dst in DETAILS:
                graph.links.new(src, dst)
        style = ("detail-" if args.detail else "") + style
        if args.save:
            bpy.ops.wm.save_as_mainfile(filepath=str(args.directory / f"{style}.blend"))
        SCENE.render.filepath = str(args.directory / f"{style}.png")
        t = time.perf_counter()
        bpy.ops.render.render(write_still=True)
        print("STUDY", json.dumps({"style": style, "time": round(time.perf_counter()-t, 3),
              "samples": args.samples, "width": args.width, "device": SCENE.cycles.device,
              "objects": len(SCENE.objects), "version": bpy.app.version_string}), flush=True)


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("--directory", type=Path, required=True)
    parser.add_argument("--width", type=int, default=1600)
    parser.add_argument("--samples", type=int, default=48)
    parser.add_argument("--style", choices=["both", "flat", "grain"], default="both")
    parser.add_argument("--detail", action="store_true")
    parser.add_argument("--cpu", action="store_true")
    parser.add_argument("--save", action="store_true")
    opts = parser.parse_args(sys.argv[sys.argv.index("--")+1:])
    if not bpy.app.background:
        raise RuntimeError("Only run with --background, the scene is reset")
    opts.directory = opts.directory.resolve()
    opts.directory.mkdir(parents=True, exist_ok=True)
    bpy.ops.wm.read_factory_settings(use_empty=True)
    SCENE = bpy.context.scene
    DETAILS = []
    random.seed(1675)
    build()
    render(opts)

