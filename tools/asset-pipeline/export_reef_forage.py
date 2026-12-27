"""A07-05 礁心岛天然补给点。读取已有海岸顶点贴地，不写地形或场景。仅 Blender 4.5 后台。"""
import argparse
import json
from math import cos, sin, tau, pi
from pathlib import Path
import random
import re
import struct
import sys

import bmesh
import bpy
from mathutils import Vector as V
import numpy as np


MODEL = "island_reef_forage_v1"
ATLAS = MODEL + "_albedo.png"
RES = 1024
X, Y, UP = (V(v) for v in ((1,0,0), (0,1,0), (0,0,1)))
COLORS = {"rock":"827361", "slate":"5D6261", "moss":"587039", "warm":"A78F6B",
          "pool":"208D90", "flow":"56BDD1", "foam":"B3EBDA", "bark":"71412B",
          "twig":"916143", "split":"D1995C", "ash":"453A32", "grass":"8BA442",
          "leaf":"357031", "fern":"69973A", "ripe":"F48A13", "green":"9DAB2F"}
SLOT = {key:i for i,key in enumerate(COLORS)}
# 建模平面 x、y 对应 Unity 局部 X、Z；z 为相对原锚点的高差。
CENTERS = {"SpringRocks":(1.40,-1.16), "SpringWater":(1.40,-1.16),
           "FruitTree":(-1.32,-.93), "RipeFruit":(-1.32,-.93),
           "DryBranches":(1.12,.53), "Firepit":(-1.66,.88)}


def color(s):
    return np.array(list(bytes.fromhex(s)),dtype=np.float32)


def palette(path):
    """石面风化、沿叶脉变色和水底折光全由固定种子生成。水纹为静态底色。"""
    rng = np.random.default_rng(1675)
    sheet = np.ones((RES,RES,4),dtype=np.float32)
    py, px = np.indices((240,240),dtype=np.float32)
    u, v = (px+.5)/240, (py+.5)/240
    def field(nx,ny):
        a = rng.standard_normal((ny+1,nx+1),dtype=np.float32)
        i, j = (u*nx).astype(int), (v*ny).astype(int)
        t, s = .5-.5*np.cos(pi*(u*nx-i)), .5-.5*np.cos(pi*(v*ny-j))
        return (1-s)*((1-t)*a[j,i]+t*a[j,i+1])+s*((1-t)*a[j+1,i]+t*a[j+1,i+1])

    for idx,(name,code) in enumerate(COLORS.items()):
        c = color(code)
        grain = rng.standard_normal(u.shape,dtype=np.float32)
        broad = field(6,6)
        fine = field(34,29)
        shade = 4.8*grain+5.5*broad+4.8*fine
        if name in ("rock","slate","warm","moss"):
            band = np.sin(tau*(6*v+.9*u+broad*.27+.046*fine))
            shade += 9*field(9,21)+7*field(18,10)-22*(band>.925)
            shade += 8*grain - 33*(1-v)**3
            mask = np.clip(2.5*(broad+.72*fine+.42*grain-1.42),0,1)
            if name=="moss":
                shade += 15*field(56,40)
                c = c+mask[:,:,None]*color("39400D")
            else:
                c = c+mask[:,:,None]*(color("92954E")-c)
        elif name in ("twig","bark","split"):
            grainline = 19*v+.36*broad+.09*fine
            shade += 7*field(14,95)+7*field(4,37)-17*np.maximum(0,np.cos(tau*grainline))**6
            if name=="split":
                d = np.hypot(u-.5,v-.5)
                shade -= 26*np.maximum(0,np.sin(73*d+.37*fine))**5
                shade -= 24*(d>.35)
        elif name in ("leaf","fern","grass"):
            vein = abs(v-.5)
            shade += 18*u-17*(1-u)**3-22*vein
            shade += 27*np.exp(-vein*68)-13*(vein>.458)
            shade += 8*np.sin(tau*(8*u-3*vein))
        elif name=="pool":
            # 涨落水印、边缘浅滩和多层错相的细亮纹。
            d = np.hypot(u-.5,v-.5)*2
            light = np.clip(d**2,0,1)[:,:,None]
            c = color("155966")+light*(color("48BEAF")-color("155966"))
            wave = np.sin(tau*(6*u+.39*broad))+np.cos(tau*(8*v+.33*field(8,8)))
            shade += 22*np.exp(-21*wave**2)+11*np.cos(38*d+.7*broad)-23*(d>.9)
        elif name=="flow":
            shade += 26*np.cos(39*v+.47*broad)+18*field(6,71)
        elif name in ("ripe","green"):
            shade += 8*grain+14*v-29*(1-v)**5
        elif name=="ash":
            shade += 13*field(39,49)+11*grain
        rgb = np.clip((c+shade[:,:,None])/255,0,1)
        linear = np.where(rgb<=.04045,rgb/12.92,((rgb+.055)/1.055)**2.4)
        x0,y0 = idx%4*256,idx//4*256
        sheet[y0:y0+256,x0:x0+256,:3] = np.pad(linear,((8,8),(8,8),(0,0)),mode="edge")
    image = bpy.data.images.new(MODEL,width=RES,height=RES,alpha=False,float_buffer=True)
    image.pixels.foreach_set(sheet.ravel())
    scene = bpy.context.scene
    scene.view_settings.view_transform = 'Standard'
    scene.render.image_settings.file_format = 'PNG'
    scene.render.image_settings.color_mode = 'RGB'
    scene.render.image_settings.color_depth = '8'
    scene.render.dither_intensity = 0
    image.save_render(str(path),scene=scene)


class Ground:
    """地形的两三角形分割和 .5 m 格点与 InstallCoasts.Beach 一致。只在坐标范围内采样。"""
    def __init__(self,path):
        text = path.read_text(encoding="utf-8")
        if "m_Name: shore_reef_islet" not in text:
            raise ValueError("需使用礁心岛地形")
        raw = bytes.fromhex(re.search(r"_typelessdata: (.*)",text)[1])
        if len(raw) != 73*53*48:
            raise ValueError("地形顶点布局变化，需重新测量")
        self.heights = []
        for i in range(73*53):
            x,z,y = struct.unpack_from("<fff",raw,48*i)
            if abs(x-(i%73-36)*.5)>.0001 or abs(y+31.45-(i//73)*.5)>.0001:
                raise ValueError("地形坐标变化")
            self.heights.append(z)
        self.origin = self.height(0,0)
        if abs(self.origin-.628132)>.001:
            raise ValueError("原采集锚点高度变化")

    def height(self,x,y):
        u, v = 2*(x+.9+18), 2*(y-13.6+31.45)
        i,j = int(u),int(v)
        if not (0<=i<72 and 0<=j<52):
            raise ValueError("地形取样越界")
        a,b = u-i,v-j
        k = j*73+i
        h = self.heights
        return h[k]*(1-max(a,b))+h[k+74]*min(a,b)+h[k+1]*max(0,a-b)+h[k+73]*max(0,b-a)

    def at(self,x,y,dz=0):
        return V((x,y,self.height(x,y)-self.origin+dz))


def radial(a):
    return X*cos(a)+Y*sin(a)


class Piece:
    def __init__(self,name,ground):
        self.name = name
        self.pivot = ground.at(*CENTERS[name])
        self.vertices, self.faces, self.uv = [],[],[]
        self.rng = random.Random("1675-"+name)

    def face(self,key,indices,coords):
        self.faces.append(indices)
        offset = SLOT[key]
        self.uv.extend([((offset%4*256+8+u*240)/RES,(offset//4*256+8+v*240)/RES) for u,v in coords])

    def shell(self,rings,key,top=None,base=None,grain=False):
        """封住截面，以环带展 UV。木纹跟随枝条走向，树叶表面另按弧长展开。"""
        n = len(rings[0])
        h = len(rings)-1
        k = len(self.vertices)
        self.vertices.extend(q for ring in rings for q in ring)
        uv = [(.5+.495*cos(i*tau/n),.5+.495*sin(i*tau/n)) for i in range(n)]
        self.face(base or key,list(range(k,k+n))[::-1],uv[::-1])
        self.face(top or key,list(range(k+h*n,k+h*n+n)),uv)
        for j in range(h):
            for i in range(n):
                a,b = k+j*n+i,k+j*n+(i+1)%n
                coords = [(i/n,j/h),((i+1)/n,j/h),((i+1)/n,(j+1)/h),(i/n,(j+1)/h)]
                self.face(key,[a,b,b+n,a+n],[(v,u) for u,v in coords] if grain else coords)

    def branch(self,points,sizes,key="bark",n=6,ends=None):
        rings = []
        left = X
        for j,p in enumerate(points):
            d = (points[min(len(points)-1,j+1)]-points[max(0,j-1)]).normalized()
            if abs(d.dot(left))>.98:
                left = Y if abs(d.y)<.92 else UP
            right = d.cross(left).normalized()
            left = right.cross(d)
            rings.append([p+sizes[j]*(left*cos(i*tau/n)+right*sin(i*tau/n)) for i in range(n)])
        self.shell(rings,key,ends,ends,True)

    def leaf(self,a,b,width,key,arch=.021,twist=0):
        """有脊有厚度的叶片，不要求材质双面或透明裁切。"""
        axis = b-a
        lateral = UP.cross(axis).normalized()
        if lateral.length<.1:
            lateral = X
        lateral = (lateral+UP*twist).normalized()
        normal = axis.cross(lateral).normalized()
        rows = []
        for t,w in ((0,.095),(.37,1),(.75,.686),(1,.06)):
            mid = a+axis*t+UP*(arch*sin(pi*t))
            span = lateral*w*width
            ridge = normal*(.18*w*width)
            rows.extend([mid-span,mid+ridge,mid+span])
        indices = []
        for offset in (0,-.0013):
            start = len(self.vertices)
            self.vertices.extend(p+normal*offset for p in rows)
            indices.append(start)
            for j in range(3):
                for i in (0,1):
                    ids = [j*3+i,j*3+i+3,j*3+i+4,j*3+i+1]
                    if offset: ids.reverse()
                    self.face(key,[start+k for k in ids],[(k//3/3,k%3/2) for k in ids])
        s,t = indices
        border = [0,3,6,9,10,11,8,5,2,1]
        for i,k in enumerate(border):
            j = border[i-1]
            self.face(key,[s+k,s+j,t+j,t+k],[(0,0),(1,0),(1,1),(0,1)])

    def stone(self,p,rx,ry,h,key="rock",moss=False,n=8):
        rng = self.rng
        angles = [i*tau/n+rng.uniform(-.11,.11) for i in range(n)]
        scales = [rng.uniform(.81,1.13) for _ in range(n)]
        rings = []
        for j, (z,sz) in enumerate([(-.52,.74),(.11,1),(.76,.825),(1,.494)]):
            ring = []
            for i,a in enumerate(angles):
                q = (rx*cos(a)*X+ry*sin(a)*Y)*scales[i]*sz
                ring.append(p+q+UP*h*(z+(rng.uniform(-.108,.103) if j in (1,2) else 0)))
            rings.append(ring)
        self.shell(rings,key,"moss" if moss else key)
        if moss:
            for i in range(0,n,3):
                a = rings[2][i].lerp(rings[3][i],.48)
                self.branch([a-UP*.017,a+UP*.024],[.083*rx+.017,.095*rx+.018],"moss",5)

    def bake(self,material):
        mesh = bpy.data.meshes.new(self.name)
        mesh.from_pydata([(-p.x,-p.y,p.z) for p in (v-self.pivot for v in self.vertices)],[],self.faces)
        mesh.update()
        if mesh.validate() or len(mesh.loops)!=len(self.uv):
            raise ValueError("拓扑异常 "+self.name)
        uv = mesh.uv_layers.new(name="UVMap")
        uv.data.foreach_set("uv",np.array(self.uv,dtype=np.float32).ravel())
        bm = bmesh.new()
        bm.from_mesh(mesh)
        bmesh.ops.triangulate(bm,faces=list(bm.faces))
        bmesh.ops.recalc_face_normals(bm,faces=list(bm.faces))
        bm.to_mesh(mesh)
        bm.free()
        obj = bpy.data.objects.new(self.name,mesh)
        obj.location = (-self.pivot.x,-self.pivot.y,self.pivot.z)
        bpy.context.collection.objects.link(obj)
        mesh.materials.append(material)
        obj.select_set(True)
        return obj



def fern(body,p,size):
    for j in range(4):
        d = radial(j*2.39+p.x)
        end = p+size*(.38*d+UP*(.18+.072*j))
        mid = p.lerp(end,.46)+UP*size*.109
        body.branch([p,mid,end],[.008,.006,.002],"fern",4)
        for i in range(1,5):
            t = i/5
            q = p.lerp(mid,t*2) if t<.5 else mid.lerp(end,2*t-1)
            for side in (-1,1):
                tip = q+size*(UP.cross(d)*(.108*side*(1-.52*t))+d*.075+UP*(.046-.079*t))
                body.leaf(q,tip,.022*size,"fern" if i<4 else "grass",.018*t,side*.24)


def spring(bank,water,terrain):
    p = bank.pivot
    surface = p+UP*.159
    def basin(level,rx,ry):
        return [p+V((rx*cos(i*tau/28),ry*sin(i*tau/28),level)) for i in range(28)]

    bank.shell([basin(-.122,.564,.421),basin(.129,.605,.462)],"slate","rock")
    water.shell([basin(.124,.563,.429),basin(.159,.569,.438)],"pool")
    for i in range(16):
        a = i*tau/16
        q = p+V((.584*cos(a)+.021*sin(5*a),.443*sin(a)+.029*cos(2*a),.042))
        bank.stone(q,.177+.043*sin(3*a),.166+.039*cos(5*a),.113+.093*abs(sin(4*a+.22)),("warm","slate","rock","slate","rock")[i%5],i%3==1,7)
    for x,y,rx,ry,h,shade in [(-.33,-.47,.34,.29,.484,"rock"), (.283,-.434,.379,.328,.59,"slate"),
                               (-.103,-.596,.325,.304,.683,"slate"),(.416,-.284,.243,.249,.357,"rock"),
                               (-.049,-.306,.192,.169,.315,"warm")]:
        bank.stone(p+V((x,y,.087)),rx,ry,h,shade,True)
    # 靠裂隙的一段细涌流落在小潭上，独立隐藏水面后露出暗色基岩。
    stream = [p+V(q) for q in [(-.068,-.421,.566),(-.073,-.278,.539),(-.052,-.219,.403),
                                 (-.04,-.163,.39),(-.02,-.094,.322),(-.019,-.072,.159)]]
    # 不同流宽的薄水帘越过石唇，近水面散开。
    sections = []
    for q,(width,depth) in zip(stream,[(.11,.025),(.097,.024),(.068,.023),(.089,.031),(.074,.023),(.055,.022)]):
        sections.append([q+V((width*cos(j*tau/8),depth*sin(j*tau/8),0)) for j in range(8)])
    water.shell(sections,"flow",grain=True)
    bank.stone(p+V((-.18,-.331,.404)),.1,.108,.145,"rock",True)
    bank.stone(p+V((.052,-.352,.371)),.092,.097,.187,"slate",True)
    for side in (-1,1):
        water.branch([q+V((.026*side,.019,.005)) for q in stream],[.008]*6,"foam",4)
    for j in range(8):
        q = surface+radial(j*tau/8)*.065+V((-.02,-.06,.003))
        water.stone(q,.017,.017,.017+.018*(j%2),"foam",False,5)
    for j in range(3):
        r = .109+.102*j
        for a,b in ((.21+j*.57,2.61+j*.29),(3.08+.28*j,5.89+.08*j)):
            chain = [surface+V((r*cos(t)-.02,r*.69*sin(t)-.06,.003)) for t in np.linspace(a,b,11)]
            water.branch(chain,[.001]+[.007-.001*j]*9+[.001],"foam",4)
    for i in range(12):
        r = bank.rng.uniform(.035,.084)
        d = radial(i*tau/12)
        q = terrain.at(p.x+d.x*.797,p.y+d.y*.673)
        bank.stone(q,r,r*.8,r*.91,"warm",False,6)
        if i in (1,5,8,10):
            for j in range(7):
                a = radial(j*2.4)
                bank.leaf(q-UP*.025,q+.133*a+UP*(.16+.13*cos(j*.68)),.026,"grass",.056)
    for x,y,size in ((.612,-.31,.93),(-.593,-.392,1.23),(.035,-.681,1.86),(.638,.15,.71)):
        fern(bank,terrain.at(p.x+x,p.y+y,-.039),size)


def citrus(tree,fruit,terrain):
    p = tree.pivot
    rng = tree.rng
    trunk = [p+V(q) for q in [(0,0,-.139),(.054,.02,.261),(-.066,.016,.604),(-.012,-.07,.94),(-.115,-.11,1.22)]]
    tree.branch(trunk,[.135,.096,.075,.052,.027],n=8)
    for i in range(6):
        d = radial(i*tau/6)
        root = p+.35*d
        tree.branch([trunk[1],p+.16*d+UP*.078,terrain.at(root.x,root.y,-.024)],[.052,.049,.021])
    # 开叉老枝托住一簇簇新梢。成熟果与叶丛分件，采尽后仍保留青果。
    for i in range(11):
        d = radial(i*2.4+.35)
        side = UP.cross(d)
        start = trunk[1+i//4]
        h = .81+i*.092+rng.uniform(-.062,.058)
        width = .532 if i<=7 else .326
        elbow = start + width*d*.54 + UP*((h-start.z+p.z)*.362)
        end = p + width*d + UP*h
        tree.branch([start,elbow,end],[.049,.034,.016])
        for k in range(3):
            s = d*.105+side*(k-1)*.236
            tip = end+s+UP*(.226-.081*abs(k-1))
            tree.branch([elbow.lerp(end,.746),end+s*.73,tip],[.016,.011,.004],n=5)
            for j in range(5):
                a = i*1.8+j*2.42+k*1.76
                q = (end+s*.73).lerp(tip,.12+.211*j)
                length = rng.uniform(.164,.298)
                tree.leaf(q,q+length*radial(a)+UP*rng.uniform(-.107,.089),length*.274,
                          "leaf" if (i+j+k)%4 else "fern",.062,rng.uniform(-.92,.92))
            if k==1 and i%3:
                continue
            body = tree if k==1 else fruit
            f = end+s*.73
            center = f+radial(i+k)*.019-UP*.125
            r = rng.uniform(.064,.083)
            rings = [[center + r*(radial(t*tau/8)*w + UP*z) for t in range(8)]
                     for z,w in [(-.94,.249),(-.6,.794),(0,1),(.658,.744),(.936,.236)]]
            body.shell(rings,"green" if k==1 else "ripe","leaf")
            body.branch([f,center+UP*.055],[.009,.006],"twig",4)
            body.leaf(center+UP*r,center+UP*(r+.044)+d*.115,.032,"leaf",.018)
    for i in range(19):
        q = p+radial(i*2.39)*rng.uniform(.15,.5)
        start = terrain.at(q.x,q.y,-.043)
        tree.leaf(start,start+UP*rng.uniform(.112,.224)+.135*radial(i*2.11),.039,"grass",.048)


def supplies(sticks,pit,terrain):
    p = sticks.pivot
    for i in range(7):
        d = radial(.423+.172*i if i<5 else -.58+.246*i)
        center = p+UP.cross(d)*(.053*(i-2) if i<5 else .05)
        length = sticks.rng.uniform(.292,.428)
        pts = []
        for j in (-1,0,1):
            q = center+j*d*length+UP.cross(d)*sin(i+3*j)*.038
            pts.append(terrain.at(q.x,q.y,.024+i*.009+.028*(1-abs(j))))
        sticks.branch(pts,[.031,.025,.019],"twig" if i%2 else "bark",6,"split")
        end = pts[1]+radial(i*2.4)*.206+UP*.057
        sticks.branch([pts[1],end],[.017,.009],"twig",5,"split")
    p = pit.pivot
    def floor_disc(r,h):
        return [terrain.at(p.x+r*cos(i*tau/18),p.y+r*sin(i*tau/18),h) for i in range(18)]
    pit.shell([floor_disc(.418,-.049),floor_disc(.421,.018)],"ash")
    for i in range(11):
        q = p+.413*radial(i*tau/11)
        pit.stone(terrain.at(q.x,q.y),.129,.126,.145+.022*sin(i),("rock","slate","warm")[i%3],False,7)
    for i in range(5):
        d = radial(.35 if i<3 else 1.93)
        q = p+UP.cross(d)*(.098*((i-1) if i<3 else (i-3.5)))
        ends = [q+d*t*.235 for t in (-1,1)]
        pit.branch([terrain.at(v.x,v.y,.066 if i<3 else .143) for v in ends],
                   [.047,.042],"bark" if i%2 else "twig",7,"split")


def build(terrain):
    parts = {name:Piece(name,terrain) for name in CENTERS}
    spring(parts["SpringRocks"],parts["SpringWater"],terrain)
    citrus(parts["FruitTree"],parts["RipeFruit"],terrain)
    supplies(parts["DryBranches"],parts["Firepit"],terrain)
    material = bpy.data.materials.new(MODEL)
    objects = [part.bake(material) for part in parts.values()]
    bpy.context.view_layer.objects.active = objects[0]
    bpy.context.view_layer.update()
    return objects


def world(obj):
    return np.array([obj.matrix_world @ v.co for v in obj.data.vertices])


def review(folder,objects):
    source = {obj.name:world(obj) for obj in objects}
    bpy.ops.wm.read_factory_settings(use_empty=True)
    bpy.ops.import_scene.fbx(filepath=str(folder/(MODEL+".fbx")),use_anim=False,use_image_search=False)
    scene = bpy.context.scene
    if set(scene.objects.keys())!=set(CENTERS):
        raise ValueError("分件丢失")
    report = {"blender":bpy.app.version_string,"model":MODEL,"triangles":0,"parts":{}}
    for o in scene.objects:
        mesh = o.data
        pos = o.matrix_world.translation
        points = world(o)
        error = float(np.max(np.linalg.norm(points-source[o.name],axis=1)))
        if error>.0001 or mesh.materials.keys()!=[MODEL] or mesh.uv_layers.keys()!=["UVMap"]:
            raise ValueError("回导失败 "+o.name)
        layer = mesh.uv_layers.active.data
        if not all(0<x<1 for q in layer for x in q.uv):
            raise ValueError("UV 越界")
        for face in mesh.polygons:
            a,b,c = [layer[k].uv for k in face.loop_indices]
            if face.area<1e-12 or abs((a-b).cross(c-b))<1e-12:
                raise ValueError(f"退化面 {o.name} {face.index}")
        bm = bmesh.new()
        bm.from_mesh(mesh)
        if any(not e.is_manifold or not e.is_contiguous for e in bm.edges):
            raise ValueError("不连续边 "+o.name)
        bm.free()
        unity = np.stack((-points[:,0],points[:,2],-points[:,1]),axis=1)
        report["parts"][o.name] = {"pivot":[-pos.x,pos.z,-pos.y],"min":unity.min(axis=0).tolist(),
            "max":unity.max(axis=0).tolist(),"triangles":len(mesh.loop_triangles),"error_m":error}
        report["triangles"] += len(mesh.loop_triangles)
    (folder/"forage.json").write_text(json.dumps(report,indent=2)+"\n",encoding="utf-8")
    print("FORAGE",report["triangles"])
    return scene


def preview(folder,scene,ground):
    mat = scene.objects["FruitTree"].data.materials[0]
    mat.use_nodes = True
    graph = mat.node_tree
    tex = graph.nodes.new("ShaderNodeTexImage")
    tex.image = bpy.data.images.load(str(folder/ATLAS))
    graph.links.new(tex.outputs[0],graph.nodes["Principled BSDF"].inputs["Base Color"])
    vertices = []
    faces = []
    for j in range(29):
        for i in range(21):
            p = ground.at((i-10)*.5,(j-18)*.5)
            vertices.append((-p.x,-p.y,p.z))
            if i<20 and j<28:
                k = j*21+i
                faces.append((k,k+1,k+22,k+21))
    mesh = bpy.data.meshes.new("CheckSlope")
    mesh.from_pydata(vertices,[],faces)
    floor = bpy.data.objects.new("LocalGrade",mesh)
    bpy.context.collection.objects.link(floor)
    sand = bpy.data.materials.new("Sand")
    sand.diffuse_color = (.523,.341,.16,1)
    mesh.materials.append(sand)
    scene.world = bpy.data.worlds.new("Sky")
    scene.world.color = (.53,.765,1)
    bpy.ops.object.light_add(type="SUN")
    sun = bpy.context.object
    sun.rotation_euler = V((.49,.611,-1)).to_track_quat("-Z","Y").to_euler()
    sun.data.energy = 4.4
    sun.data.angle = .12
    bpy.ops.object.camera_add(location=(.428,-6.21,4.058))
    scene.camera = bpy.context.object
    scene.camera.rotation_euler = (V((0,.363,.635))-scene.camera.location).to_track_quat("-Z","Y").to_euler()
    scene.camera.data.lens = 41
    scene.render.engine = "CYCLES"
    scene.cycles.samples = 7
    scene.cycles.use_denoising = True
    scene.render.resolution_x,scene.render.resolution_y = 1440,900
    scene.render.resolution_percentage = 100
    scene.view_settings.look = 'AgX - Medium High Contrast'
    scene.render.filepath = str(folder/"forage-angle.png")
    bpy.ops.render.render(write_still=True)


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--directory",type=Path,required=True)
    parser.add_argument("--terrain",type=Path,required=True)
    parser.add_argument("--preview",action="store_true")
    args = parser.parse_args(sys.argv[sys.argv.index("--")+1:])
    out = args.directory.resolve()
    out.mkdir(parents=True,exist_ok=True)
    if not bpy.app.background or any(out.iterdir()):
        raise RuntimeError("只在 Blender 后台向空目录生成资产")
    ground = Ground(args.terrain)
    bpy.ops.wm.read_factory_settings(use_empty=True)
    objects = build(ground)
    bpy.ops.export_scene.fbx(filepath=str(out/(MODEL+".fbx")),use_selection=True,object_types={'MESH'},
        apply_unit_scale=True,apply_scale_options='FBX_SCALE_UNITS',bake_space_transform=True,
        axis_forward='-Z',axis_up='Y',bake_anim=False)
    palette(out/ATLAS)
    scene = review(out,objects)
    if args.preview:
        preview(out,scene,ground)


if __name__=="__main__":
    main()
