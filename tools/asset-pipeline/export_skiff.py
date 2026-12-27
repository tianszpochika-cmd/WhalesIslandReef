"""A04-05 / A07-04，单人划艇和独立双桨。局部原点为海面中点；仅向独立空目录输出。"""
import argparse
import json
from pathlib import Path
from math import sin, cos, tau, pi, radians
import random
import sys

import bpy
import bmesh
from mathutils import Vector as V
from mathutils.bvhtree import BVHTree
import numpy as np


MODEL = "ship_skiff_v1"
OARS = {-1:"ship_skiff_port_v1",1:"ship_skiff_starboard_v1"}
ATLAS = MODEL+"_albedo.png"
X,Y,UP=(V(v) for v in ((1,0,0),(0,1,0),(0,0,1)))
KEYS = {"heart":"723E25","oak":"9B5631","cedar":"AA6237","pine":"CE874A",
        "blue":"1B6467","old":"225251","edge":"D79B55","tar":"352820",
        "rope":"BC8950","brass":"BE8342","iron":"433F36","wet":"553B2F",
        "teak":"884429","oar":"C78443","wrap":"6F3C25","bone":"E9CE9C"}
# 造型平面为（横向、艏向、高度），写 FBX 前反转平面两轴。
PIVOT = {s:V((s*.47,-.06,.33)) for s in OARS}
SECTIONS = [j/15 for j in range(-15,16)]
DRAFT = .16


def texture(file):
    """连续长纹带，按构件长度取不同相位。铜钉、沥青、潮痕、磨损露底与绳股共用同一张图。"""
    size=2048
    sheet=np.ones((size,size,4),dtype=np.float32)
    rand=np.random.default_rng(167517)
    y,x=np.indices((112,2032),dtype=np.float32)
    u,v=(x+.5)/2032,(y+.5)/112
    def noise(nx,ny):
        z=rand.standard_normal((ny+1,nx+1),dtype=np.float32)
        i,j=(u*nx).astype(int),(v*ny).astype(int)
        a,b=.5-.5*np.cos(pi*(u*nx-i)),.5-.5*np.cos(pi*(v*ny-j))
        return ((1-b)*((1-a)*z[j,i]+a*z[j,i+1])+b*((1-a)*z[j+1,i]+a*z[j+1,i+1]))
    for i,(key,rgb) in enumerate(KEYS.items()):
        pigment=np.array(list(bytes.fromhex(rgb)),dtype=np.float32)
        n,m=noise(19,5),noise(119,17)
        grit=rand.standard_normal(u.shape,dtype=np.float32)
        edge=np.minimum(v,1-v)
        value=4.5*n+3.2*m+3.5*grit
        if key=="rope":
            value+=16*np.sin(tau*(66*u+2*v)) + 11*np.sin(tau*(132*u+4*v))+5*noise(81,36)
        elif key in ("iron","brass"):
            value+=19*np.sin(v*pi)+31*(v>.91)+4*noise(89,41)
        else:
            grain=12*v+.31*n+.107*m
            for a,b in rand.uniform(.045,.944,(6,2)):
                d=np.hypot((u-a)*36,(v-b)*3)
                grain+=5*(v-b)*np.exp(-2*d*d)
                value+=np.exp(-1.3*d*d)*(12*np.cos(29*d)-19)
                value-=26*np.exp(-12*d*d)
            value+=6*noise(15,68)+5*noise(27,88)-12*np.maximum(0,np.sin(grain*tau))**5
            value+=13*np.exp(-28*abs(edge-.07))-25*np.exp(-24*edge)
            value-=21*np.exp(-22*np.minimum(u,1-u))
            if key in ("blue","old","bone"):
                mask=np.clip(2*(.65*n+m+.47*grit+1.7*np.exp(-16*edge)-1.76),0,1)
                pigment=pigment+mask[:,:,None]*(np.array([185,125,69])-pigment)
            if key=="wet":
                value-=16*(1-v)**2 + 8*noise(54,11)
            if key=="wrap":
                value-=19*(np.sin(33*tau*u)>.82)
        c=np.clip((pigment+value[:,:,None])/255,0,1)
        linear=np.where(c<=.04045,c/12.92,((c+.055)/1.055)**2.4)
        sheet[i*128:i*128+128,:,:3]=np.pad(linear,((8,8),(8,8),(0,0)),mode="edge")
    pic=bpy.data.images.new(MODEL+"_albedo",width=size,height=size,alpha=False,float_buffer=True)
    pic.pixels.foreach_set(sheet.ravel())
    scene=bpy.context.scene
    scene.view_settings.view_transform="Standard"
    scene.render.image_settings.file_format="PNG"
    scene.render.image_settings.color_mode="RGB"
    scene.render.image_settings.color_depth="8"
    scene.render.dither_intensity=0
    pic.save_render(str(file),scene=scene)


def half(s):
    return .442*(1-.205*s*s-.193*min(s,0)**4-.775*max(s,0)**4)


def top(s):
    return .25+.04*min(s,0)**2+.103*max(s,0)**3


def bottom(s):
    return -.139+.026*s*s+.052*max(s,0)**5


def point(s,t,side):
    """圆舭线型。艏收尖、艉收宽，平底至舷缘连续，尺寸在拼板之前确定。"""
    k=.37+.63*(1-(1-t)**3.6)**.67
    x=half(s)*k
    y=1.031*s-.011+.044*(1-t)*max(0,-s)**5
    z=bottom(s)+(top(s)-.031-bottom(s))*t
    return V((side*x,y,z))


class Timber:
    def __init__(self,name):
        self.name=name
        self.verts,self.faces,self.uv=[],[],[]
        self.rng=random.Random(1675)

    def add_face(self,indices,key,uv):
        self.faces.append(indices)
        band=list(KEYS).index(key)
        self.uv.extend([((8+2032*u)/2048,(band*128+8+112*v)/2048) for u,v in uv])

    def plank(self,rings,wood,end=None):
        """每块实木保存独立的闭合边界，长边连续取样。局部横截面允许多材质。"""
        n=len(rings[0])
        start=len(self.verts)
        self.verts.extend(p for ring in rings for p in ring)
        keys=[wood]*n if isinstance(wood,str) else wood
        uv=[(.5+.48*cos(i*tau/n),.5+.48*sin(i*tau/n)) for i in range(n)]
        index=start+(len(rings)-1)*n
        self.add_face(list(range(start,start+n))[::-1],end or keys[0],uv[::-1])
        self.add_face(list(range(index,index+n)),end or keys[0],uv)
        offset=self.rng.uniform(.012,.29)
        length=.98-offset
        for j in range(len(rings)-1):
            a=start+j*n
            u0=offset+length*j/(len(rings)-1)
            u1=offset+length*(j+1)/(len(rings)-1)
            for i in range(n):
                b,c=a+i,a+(i+1)%n
                self.add_face([b,c,c+n,b+n],keys[i],[(u0,0),(u0,1),(u1,1),(u1,0)])

    def beam(self,a,b,w,h,key,normal=UP):
        a,b=V(a),V(b)
        v=(b-a).normalized()
        if abs(v.dot(normal))>.98: normal=X
        side=normal.cross(v).normalized()
        up=v.cross(side)
        w,h=w/2,h/2
        r=min(.004,w*.29,h*.29)
        profile=[(w-r,-h),(w,-h+r),(w,h-r),(w-r,h),(-w+r,h),(-w,h-r),(-w,-h+r),(-w+r,-h)]
        self.plank([[p+side*i+up*j for i,j in profile] for p in (a,b)],key)

    def pipe(self,points,r,key,n=7,end=None):
        path=list(map(V,points))
        rings=[]
        a=X
        for i,p in enumerate(path):
            t=(path[min(i+1,len(path)-1)]-path[max(0,i-1)]).normalized()
            if abs(t.dot(a))>.98:a=Y if abs(t.y)<.93 else UP
            b=t.cross(a).normalized()
            a=b.cross(t)
            radius=r[i] if isinstance(r,list) else r
            rings.append([p+radius*(a*cos(j*tau/n)+b*sin(j*tau/n)) for j in range(n)])
        self.plank(rings,key,end)

    def mesh(self):
        mesh=bpy.data.meshes.new(self.name)
        mesh.from_pydata([(-x,-y,z) for x,y,z in self.verts],[],self.faces)
        mesh.update()
        if mesh.validate() or len(mesh.loops)!=len(self.uv):
            raise ValueError("网格拓扑错误 "+self.name)
        uv=mesh.uv_layers.new(name="UVMap")
        uv.data.foreach_set("uv",np.array(self.uv,dtype=np.float32).ravel())
        bm=bmesh.new()
        bm.from_mesh(mesh)
        bmesh.ops.triangulate(bm,faces=list(bm.faces))
        bmesh.ops.recalc_face_normals(bm,faces=list(bm.faces))
        bm.to_mesh(mesh)
        bm.free()
        mesh.materials.append(bpy.data.materials[MODEL])
        obj=bpy.data.objects.new(self.name,mesh)
        bpy.context.collection.objects.link(obj)
        return obj


def hull():
    b=Timber(MODEL)
    # 交叠拼板。每列的暗接缝和亮倒角在 UV 上分配不同纹带。
    edges=[0,.083,.204,.357,.516,.678,.837,1]
    courses=["wet","wet","heart","oak","cedar","old","blue"]
    for side in (-1,1):
        right=X*side
        for j,key in enumerate(courses):
            rings=[]
            for s in SECTIONS:
                a=point(s,edges[j],side)
                c=point(s,edges[j+1],side)
                v=(c-a).normalized()

                # 截面外法线需朝舷外且向下。
                n=V((side*v.z,0,-abs(v.x))).normalized()
                t=min(.021,half(s)*.34)
                rings.append([a+n*.004-v*.001,a+n*.006+v*.003,c+n*.002-v*.002,c-v*.0005,
                              c-n*t+v*.002,a-n*t-v*.002])
            b.plank(rings,["tar",key,key,"tar","oak" if j%2 else "cedar","tar"],"heart")
        # 舷缘顶面中部高 25 cm，外沿宽度上限精确到 48 cm。
        rail=[]
        for s in SECTIONS:
            p=V((side*half(s),s*1.031-.011,top(s)))
            rail.append([p+right*x+UP*z for x,z in [(-.03,-.04),(.027,-.04),(.038,-.03),
                         (.038,-.008),(.032,0),(-.027,0),(-.036,-.008),(-.036,-.033)]])
        b.plank(rail,["heart","teak","blue","edge","pine","edge","teak","heart"])
        for k in (-12,-9,-5,-1,3,7,10,13):
            s=k/15
            rings=[]
            for t in edges:
                a=point(s,t,side)
                a-=right*(.018+.009*t)
                rings.append([a+Y*j-right*x for x,j in [(-.008,-.015),(-.008,.015),(.018,.015),(.018,-.015)]])
            b.plank(rings,"teak")
            for t in (.27,.595,.904):
                center=point(s,t,side)
                b.pipe([center-right*.012,center+right*.009],.006,"iron",6)
        trim=[]
        for s in SECTIONS:
            p=point(s,.678,side)+right*.011
            trim.append([p+right*x+UP*z for x,z in [(-.011,-.011),(.006,-.011),(.006,.008),(-.011,.008)]])
        b.plank(trim,"bone")
    # 底板和中龙骨。两端完全收在实心艏艉材内。
    bottom_rings=[]
    keel=[]
    for s in SECTIONS:
        l=point(s,0,-1)
        r=point(s,0,1)
        bottom_rings.append([l,r,r+UP*.022,l+UP*.022])
        center=(l+r)/2+UP*(.139-DRAFT)
        keel.append([center+X*x+UP*z for x,z in [(-.019,0),(.019,0),(.023,.028),(-.023,.028)]])
    b.plank(bottom_rings,"wet")
    b.plank(keel,"tar")
    # 艉封板按船尾截面排缝，在木肋和内缘处压接。
    for i in range(5):
        rings=[]
        for t in (i/5,(i+1)/5):
            l,r=point(-1,t,-1),point(-1,t,1)
            l-=Y*.034
            r-=Y*.034
            rings.append([l,r,r+Y*.056,l+Y*.056])
        b.plank(rings,["old" if i>2 else "oak","teak","oak","teak"])
    b.beam((-.274,-1.053,.266),(.274,-1.053,.266),.054,.046,"teak")
    b.beam((0,-1.039,-.113),(0,-1.039,.275),.048,.042,"teak")
    b.plank([[V((x,y,z)) for x,y in [(-w,.982),(w,.982),(w,1.055),(0,1.08),(-w,1.055)]]
             for z,w in ((-.066,.027),(.206,.041),(.362,.043))],"teak")
    b.beam((0,1.062,-.043),(0,1.062,.329),.022,.024,"iron")
    # 抬高脚板，让静水面不会穿透舱底。中段足位外不另设障碍。
    lining=[]
    for s in SECTIONS:
        t=(.017-bottom(s))/(top(s)-.031-bottom(s))
        width=max(.005,point(s,t,1).x-.008)
        y=point(s,t,1).y
        lining.append([V((x,y,z)) for x,z in [(-width,-.005),(width,-.005),(width,.017),(-width,.017)]])
    b.plank(lining,"heart")
    for i in range(7):
        x=(i-3)*.077
        b.beam((x,-.868+.029*abs(i),.013),(x,.732-.037*abs(i),.013),.074,.024,
               ("oak","cedar","teak","oak","cedar","oak","teak")[i])
    b.beam((-.296,-.709,.054),(.296,-.709,.054),.043,.06,"teak")
    # 两片座板中央缝避开髋部中心。前后端小平台承放系缆绳。
    for z0,z1,top_y in ((.15,.4,.205),(-.986,-.767,.196),(.702,.942,.267)):
        n=2 if z0<.7 else 3
        for j in range(n):
            a=z0+(z1-z0)*j/n+.001
            c=z0+(z1-z0)*(j+1)/n-.001
            w=min(half((a+.011)/1.031),half((c+.011)/1.031))-.024
            b.beam((-w,(a+c)*.5,top_y-.018),(w,(a+c)*.5,top_y-.018),c-a,.036,"pine" if j%2==0 else "oak")
            for side in (-1,1):
                q=V((side*(w-.031),(a+c)*.5,top_y))
                b.pipe([q-UP*.006,q+UP*.0014],.008,"brass",7)
    for s in (-1,1):
        b.beam((s*.347,.161,.1455),(s*.347,.384,.1455),.071,.047,"heart")
        b.beam((s*.296,.22,.021),(s*.343,.22,.144),.048,.053,"teak")
        b.beam((s*.171,.717,.23),(s*.063,.94,.229),.037,.05,"heart")
        b.beam((s*.272,-.777,.151),(s*.224,-.969,.154),.064,.065,"teak")
        b.beam((s*.307,-.827,.244),(s*.307,-.78,.244),.066,.096,"teak")
        b.beam((s*.307,.307,.247),(s*.307,.367,.247),.068,.084,"teak")
        # 双木桩桨叉，铰点与桨分件原点对齐。靠桩时抽出整支桨平放在舷内。
        b.beam((s*.449,-.143,.263),(s*.449,.023,.263),.061,.03,"teak")
        for sign in (-1,1):
            q=V((s*.464,-.06+.062*sign,.249))
            b.pipe([q,q+UP*.124],[.014,.011],"iron",8,"brass")
            b.pipe([q+UP*.025,q+UP*.045],.016,"brass",9)
        b.pipe([V((s*.467,-.119,.28)),V((s*.467,-.001,.28))],.013,"wrap",8)
    for p in ((0,.82,.266),(0,-.91,.196)):
        q=V(p)
        for s in (-1,1):
            b.pipe([q+s*.034*X,q+s*.034*X+UP*.047],.015,"teak")
        b.beam(q-X*.092+UP*.046,q+X*.092+UP*.046,.031,.021,"edge")
    # 松放的艉缆有逐圈增大的半径和越过边缘的松弛绳尾。
    coil=[]
    for j in range(81):
        a=j*tau/18
        r=.036+.00081*j
        coil.append(V((.081+r*cos(a),-.838+.677*r*sin(a),.205+.003*sin(a*.55))))
    b.pipe(coil,.0062,"rope",6)
    b.pipe([coil[-1],V((-.084,-.846,.212)),V((-.091,-.892,.219)),V((-.063,-.917,.224)),
            V((-.006,-.934,.231)),V((.054,-.912,.227)),V((.046,-.876,.222))],.0062,"rope",6)
    return b.mesh()


def oar(side):
    b=Timber(OARS[side])
    # 内端距铰点 414 mm。握柄圆角过渡到包皮转动区，桨叶作微凹的叶脊剖面。
    line=[(-.414,.012),(-.409,.0175),(-.391,.018),(-.281,.016),(-.257,.019),
          (-.228,.021),(-.103,.022),(.14,.022),(.391,.02),(.667,.0175),(.726,.015)]
    b.pipe([X*(side*u) for u,r in line],[r for u,r in line],"oar",10,"heart")
    for a,c,r,key in [(-.264,-.243,.0225,"blue"),(-.112,.127,.025,"wrap"),(-.123,-.105,.028,"brass"),
                      (.129,.142,.027,"brass"),(.616,.636,.019,"bone"),(.638,.687,.02,"blue")]:
        b.pipe([X*side*a,X*side*c],r,key,10)
    for i in range(6):
        a=.644+i*.007
        b.pipe([X*side*a,X*side*(a+.006)],.0212,"rope",9)
    layers=[(.69,.013,.012),(.729,.026,.015),(.827,.057,.015),
            (.98,.072,.013),(1.062,.072,.01),(1.098,.063,.008),(1.108,.051,.006)]
    for j,(a,c) in enumerate(zip(layers,layers[1:])):
        rings=[]
        for u,w,d in (a,c):
            rings.append([V((side*u,d*y,w*z)) for y,z in [(0,1),(.62,.96),(1,0),(.62,-.96),
                         (0,-1),(-.56,-.96),(-.83,0),(-.56,.96)]])
        key="blue" if j==3 else ("bone" if j==4 else ("heart" if j==5 else "pine"))
        b.plank(rings,[key]*8,key)
    return b.mesh()


def check_mesh(obj):
    mesh=obj.data
    if list(mesh.materials.keys())!=[MODEL] or list(mesh.uv_layers.keys())!=["UVMap"]:
        raise ValueError("需保留单槽和 UV")
    uv=mesh.uv_layers.active.data
    if not all(0<c<1 for pt in uv for c in pt.uv):
        raise ValueError("UV 越界")
    for face in mesh.polygons:
        a,b,c=[uv[i].uv for i in face.loop_indices]
        if face.area<1e-11 or abs((b-a).cross(c-a))<1e-12:
            raise ValueError(f"退化面或 UV {obj.name} {face.index}")
    if any(q.vector.length<.999 for q in mesh.corner_normals):
        raise ValueError("法线异常")
    bm=bmesh.new()
    bm.from_mesh(mesh)
    if any(not e.is_manifold or not e.is_contiguous for e in bm.edges):
        raise ValueError("构件存在开放边或法线不连续")
    bm.free()


def vertices(obj):
    return np.array([obj.matrix_world@v.co for v in obj.data.vertices])*[-1,-1,1]


def pose(side,sweep,drop,folded=False):
    from mathutils import Matrix
    # Blender 建模平面的 +Y 在 Unity 中是 +Z，注意旋转手性反转。
    if folded:
        return V((.307*side,-.396,.31)),Matrix.Rotation(side*pi/2,3,'Z')@Matrix.Rotation(pi/2,3,'X')
    return PIVOT[side],Matrix.Rotation(side*radians(sweep),3,'Z')@Matrix.Rotation(side*radians(drop),3,'Y')


def motion(scene,report):
    boat=scene.objects[MODEL]
    def triangles(o):
        return [tuple(t.vertices) for t in o.data.loop_triangles]
    hull_bvh=BVHTree.FromPolygons(vertices(boat).tolist(),triangles(boat),all_triangles=True)
    blades={s:vertices(scene.objects[key]) for s,key in OARS.items()}
    topology={s:triangles(scene.objects[key]) for s,key in OARS.items()}
    tests=[]
    def cast(p,d):
        hit=hull_bvh.ray_cast(V(p),V(d),1.1)
        return hit[0]
    # 核实坐板与搁脚处一组实际落点。双脚与座板都不依靠甲板碰撞体。
    for x in (-.165,-.087,0,.087,.165):
        for y in (.178,.221,.299,.368):
            p=cast((x,y,.66),(0,0,-1))
            if p is None or abs(p.z-.205)>.001:
                raise ValueError(f"坐板高度错误 {x} {y} {p}")
            tests.append(tuple(p))
    for x in (-.161,-.126,-.083,.083,.126,.161):
        for y in (-.526,-.433,-.34,-.277):
            p=cast((x,y,.47),(0,0,-1))
            if p is None or abs(p.z-.025)>.001:
                raise ValueError(f"脚板高度错误 {x} {y} {p}")
            tests.append(tuple(p))
    report["foot_seat_rays"]=len(tests)
    dry=0
    for z in np.linspace(-.985,.933,71):
        u=(z+.011)/1.031
        frac=(.018-bottom(u))/(top(u)-.031-bottom(u))
        span=point(u,frac,1).x*.94
        for x in np.linspace(-span,span,31):
            p=cast((x,z,.48),(0,0,-1))
            if p is None or p.z<.001:
                raise ValueError(f"水面高于补板 {x} {z} {p}")
            dry+=1
    report["static_waterline_rays"]=dry
    rows=[]
    for sweep,drop in [(j,k) for j in range(-30,31,3) for k in (0,6,11,16,21,26,29)]+[(0,90)]:
        world={}
        contacts=0
        reach=[]
        for s in OARS:
            pos,rot=pose(s,sweep,drop,drop==90)
            v=blades[s]@np.array(rot).T+np.array(pos)
            tree=BVHTree.FromPolygons(v.tolist(),topology[s],all_triangles=True)
            contacts+=len(hull_bvh.overlap(tree))
            world[s]=(v,tree)
            reach.append(pos+rot@(X*(-s*.349)))
        pair=len(world[-1][1].overlap(world[1][1]))
        xyz=np.vstack([world[s][0] for s in OARS])
        rows.append({"sweep":sweep,"drop":drop,"stowed":drop==90,
            "hull_intersections":contacts,"oar_intersections":pair,
            "half_width":float(abs(xyz[:,0]).max()),"bottom":float(xyz[:,2].min()),
            "reach":max((reach[i]-V((s*.195,.261,.823))).length for i,s in enumerate(OARS)),
            "grip_spacing":(reach[0]-reach[1]).length})
    report["movement_samples"]=len(rows)
    report["fully_stowed"]=rows[-1]
    report["full_sweep_half_width"]=max(r["half_width"] for r in rows)
    report["hull_hits"]=sum(r["hull_intersections"] for r in rows)
    report["oar_hits"]=sum(r["oar_intersections"] for r in rows)
    report["min_grip_spacing"]=min(r["grip_spacing"] for r in rows)
    report["shoulder_to_grip_range"]=[min(r["reach"] for r in rows[:-1]),max(r["reach"] for r in rows[:-1])]
    report["blade_y_range"]=[min(r["bottom"] for r in rows[:-1]),max(r["bottom"] for r in rows[:-1])]
    return rows


def preview(scene,out):
    from mathutils import Matrix
    graph=scene.objects[MODEL].data.materials[0].node_tree
    tex=graph.nodes.new("ShaderNodeTexImage")
    tex.image=bpy.data.images.load(str(out/ATLAS))
    shader=graph.nodes["Principled BSDF"]
    graph.links.new(tex.outputs[0],shader.inputs["Base Color"])
    shader.inputs["Roughness"].default_value=.715
    scene.world=bpy.data.worlds.new("Sea sky")
    scene.world.color=(.494,.705,.91)
    bpy.ops.mesh.primitive_plane_add(size=320,location=(0,0,0))
    sea=bpy.context.object
    mat=bpy.data.materials.new("StillWater")
    mat.diffuse_color=(.032,.287,.29,1)
    mat.roughness=.33
    sea.data.materials.append(mat)
    bpy.ops.object.light_add(type="SUN")
    sun=bpy.context.object
    sun.data.energy=4.16
    sun.data.angle=.095
    sun.rotation_euler=V((-.44,.73,-1)).to_track_quat("-Z","Y").to_euler()
    bpy.ops.object.camera_add()
    scene.camera=bpy.context.object
    scene.render.engine="CYCLES"
    scene.cycles.samples=8
    scene.cycles.use_denoising=True
    scene.render.resolution_x,scene.render.resolution_y=1440,960
    scene.render.resolution_percentage=100
    scene.view_settings.view_transform="AgX"
    scene.view_settings.look="AgX - Medium High Contrast"
    for name,p,aim,lens,turn,drop in [
          ("row",(3.64,3.13,2.98),(0,0,.103),53,15,22),
          ("stowed",(2.43,-2.42,2.068),(0,0,.125),53,0,90),
          ("thwart",(1.263,.62,3.88),(0,.01,.093),45,0,0),
          ("dry",(3.34,1.44,.893),(0,0,.052),49,0,0)]:
        sea.location.z=-.165 if name=="dry" else 0
        if name=="dry":
            mat.diffuse_color=(.408,.328,.207,1)
        for s,key in OARS.items():
            obj=scene.objects[key]
            obj.hide_render=name=="dry"
            pos,rot=pose(s,turn,drop,drop==90)
            r=Matrix.Diagonal(V((-1,-1,1)))
            obj.matrix_world=Matrix.Translation(r@pos)@(r@rot@r).to_4x4()
        scene.camera.location=V(p)
        scene.camera.rotation_euler=(V(aim)-V(p)).to_track_quat("-Z","Y").to_euler()
        scene.camera.data.lens=lens
        scene.render.filepath=str(out/("skiff-"+name+".png"))
        bpy.ops.render.render(write_still=True)


def main():
    p=argparse.ArgumentParser()
    p.add_argument("--directory",type=Path,required=True)
    p.add_argument("--preview",action="store_true")
    args=p.parse_args(sys.argv[sys.argv.index("--")+1:])
    out=args.directory.resolve()
    out.mkdir(parents=True,exist_ok=True)
    if not bpy.app.background or any(out.iterdir()):
        raise ValueError("仅可在 Blender 后台写空目录")
    bpy.ops.wm.read_factory_settings(use_empty=True)
    bpy.data.materials.new(MODEL)
    originals={}
    for obj in [hull(),oar(-1),oar(1)]:
        originals[obj.name]=vertices(obj)
        bpy.ops.object.select_all(action="DESELECT")
        obj.select_set(True)
        bpy.context.view_layer.objects.active=obj
        bpy.ops.export_scene.fbx(filepath=str(out/(obj.name+".fbx")),use_selection=True,object_types={"MESH"},
            apply_unit_scale=True,apply_scale_options="FBX_SCALE_UNITS",bake_space_transform=True,
            axis_forward="-Z",axis_up="Y",bake_anim=False)
    texture(out/ATLAS)
    bpy.ops.wm.read_factory_settings(use_empty=True)
    scene=bpy.context.scene
    report={"blender":bpy.app.version_string,"atlas":ATLAS,"parts":{}}
    for name,old in originals.items():
        bpy.ops.import_scene.fbx(filepath=str(out/(name+".fbx")),use_anim=False,use_image_search=False)
        ob=scene.objects[name]
        # 每个文件中的同名材质导入同一场景时会被 Blender 追加 .001。确认名称后复用公共材质。
        if ob.data.materials[0].name.split(".")[0]!=MODEL:
            raise ValueError("材质槽变化")
        ob.data.materials[0]=bpy.data.materials[MODEL]
        check_mesh(ob)
        v=vertices(ob)
        low,high=[q(v[:,[0,2,1]],axis=0) for q in (np.min,np.max)]
        error=float(np.max(np.linalg.norm(v-old,axis=1)))
        if error>.0001 or ob.location.length>.00001:
            raise ValueError("回导漂移 "+name)
        if name==MODEL and (not np.allclose(low,[-.48,-.16,-1.08],atol=.0001) or
                             not np.allclose(high,[.48,.373,1.08],atol=.0001)):
            raise ValueError(f"船体边界不符 {low} {high}")
        report["parts"][name]={"min_unity":low.tolist(),"max_unity":high.tolist(),"triangles":len(ob.data.loop_triangles),
                               "vertices":len(v),"error_m":error}
    rows=motion(scene,report)
    (out/"skiff.json").write_text(json.dumps(report,indent=2)+"\n",encoding="utf-8")
    (out/"sweep.json").write_text(json.dumps(rows,indent=2)+"\n",encoding="utf-8")
    print("SKIFF",report)
    if args.preview:preview(scene,out)
    if report["hull_hits"] or report["oar_hits"]:
        raise ValueError("划桨扫掠碰撞")


if __name__=="__main__":
    main()
