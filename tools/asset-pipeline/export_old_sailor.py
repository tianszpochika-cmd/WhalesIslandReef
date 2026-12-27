"""A04-06.1 原创老水手网格。只读项目现有骨架和动画用于兼容性检验。Blender 4.5 后台运行。"""
import argparse
import json
from math import sin, cos, pi, tau, sqrt, copysign
from pathlib import Path

import re
import sys

import bmesh
import bpy
from mathutils import Vector as V
import numpy as np


MODEL = "crew_old_sailor_v1"
ATLAS = MODEL + "_albedo.png"
SIZE = 2048
# 尺度来自初始港口；绑定姿势比待机更高，建模单位单独标定。
AUTHOR, GAME = .316, .3327396
X, Y, Z = (V(p) for p in ((1,0,0),(0,1,0),(0,0,1)))
LARGE = {"linen":"D8C8A4","skin":"B87350","pant":"3E5159","hide":"6C3822",
         "wrap":"1B5961","hair":"A4A396","felt":"702F24","face":"C78057"}
SMALL = {"collar":"E4D8B5","seam":"917952","shade":"733A2B","warm":"BA6744",
         "lip":"8E4335","detail":"512D27","eye":"E3CCAA","iris":"3A6763",
         "black":"221A17","glint":"FFF8DB","steel":"535451","gold":"C79146",
         "boot":"55301D","sole":"30231C","welt":"956338","pouch":"874B28",
         "beard":"626764","ice":"B4B39F","brow":"514F46","charcoal":"333D40",
         "wine":"8E3B29","ochre":"DEA854","scar":"D59872","nail":"CC916E",
         "hem":"445E66","mend":"607078","turban":"1D555B","sun":"EFCD80",
         "shadow":"9E563C","rosy":"C37A58","canvas":"B9A177","strand":"83867D"}
TILE = {k:(i%4*512,i//4*512,512) for i,k in enumerate(LARGE)}
TILE.update({k:(i%8*256,1024+i//8*256,256) for i,k in enumerate(SMALL)})
SHIRT = {"linen","collar","seam","canvas"}



def atlas(path):
    """低频染色、盐蚀与摩擦区覆盖织纹，像素按 sRGB 底色计划，四周保留 8 px。"""
    r = np.random.default_rng(1675)
    pixels = np.ones((SIZE,SIZE,4), dtype=np.float32)
    for name,(x0,y0,w) in TILE.items():
        y,x = np.indices((w-16,w-16),dtype=np.float32)
        u,v = (x+.5)/(w-16),(y+.5)/(w-16)
        def field(nx,ny):
            values = r.standard_normal((ny+1,nx+1),dtype=np.float32)
            i,j = (u*nx).astype(int),(v*ny).astype(int)
            t,s = .5-.5*np.cos(pi*(u*nx-i)),.5-.5*np.cos(pi*(v*ny-j))
            return (1-s)*(values[j,i]*(1-t)+values[j,i+1]*t)+s*(values[j+1,i]*(1-t)+values[j+1,i+1]*t)
        a,b,c = field(9,8),field(32,31),r.standard_normal(x.shape,dtype=np.float32)
        edge = np.minimum(v,1-v)
        tone = np.array(list(bytes.fromhex((LARGE|SMALL)[name])),dtype=np.float32)
        value = 1.8*a+1.28*b+1.7*c
        if name in SHIRT|{"wrap","turban","felt","pant","mend","hem","wine"}:
            value += 7.5*np.cos(1.76*x)*np.cos(1.81*y)+3.3*c+3*a+4*field(61,8)
            value += 3*np.sin(.76*x)+3*np.sin(.703*y)
            value -= 24*np.exp(-16*edge)+13*(1-v)**4
            value += 9*np.clip(b+.63*c-1.6,0,1)
            if name=="wrap":
                value += 9*np.sin(27*v+.61*a)
                stripes = (abs(v-.148)<.019)|(abs(v-.204)<.008)|(abs(v-.872)<.014)
                tone = tone + stripes[:,:,None]*np.array([148,50,-21])
                value -= 19*((abs(v-.084)<.009)&(x%8<5))
            elif name=="turban":
                value += 6*np.sin(18*v+.75*a)
            elif name=="linen":
                value -= np.clip(.89*a+.7*b+.5*c-1.35,0,1)*(11+15*(1-v)**3)
                value += 5*np.cos(12*pi*u+.43*a)**3
            elif name=="felt":
                value += 13*np.sin(23*v+a)
                value += 58*(abs(v-.095)<.016)
        elif name in ("hide","pouch","boot","sole","welt","knot"):
            crease = np.sin(59*v+1.06*a+.33*b)
            value += 4.7*a+4*b+4.4*c + 4.6*field(86,72)
            value += 21*np.exp(-edge*28)-16*(crease>.936)
            value += 34*np.clip(b+.7*c+np.exp(-edge*28)-2.04,0,1)
            if name=="hide":
                value -= 31*((abs(edge-.092)<.014)&(x%13<9))
                value += 26*((abs(edge-.102)<.007)&(x%13<9))
        elif name in ("face","skin","rosy","warm"):
            value += 1.76*a+1.2*c-11*(1-v)**5
            value -= 13*(b+.44*c>2.21)
            if name=="face":
                value += 3.2*field(77,12)+3.3*field(43,7)
                value -= 9*np.exp(-((v-.46)/.036)**2)
        elif name in ("beard","hair","ice","brow","strand"):
            value += 11*field(141,8)+7*field(101,4)+3*c
            value += 7*np.sin(193*u+.85*a)+17*v-9
        elif name in ("gold","steel"):
            value += 15*np.sin(pi*v)+23*(v>.84)+3*c
        rgb = np.clip((tone+value[:,:,None])/255,0,1)
        lin = np.where(rgb<.04045,rgb/12.92,((rgb+.055)/1.055)**2.4)
        pixels[y0:y0+w,x0:x0+w,:3] = np.pad(lin,((8,8),(8,8),(0,0)),mode="edge")
    image = bpy.data.images.new(MODEL,width=SIZE,height=SIZE,alpha=False,float_buffer=True)
    image.pixels.foreach_set(pixels.ravel())
    scene = bpy.context.scene
    scene.view_settings.view_transform = 'Standard'
    scene.render.image_settings.file_format = 'PNG'
    scene.render.image_settings.color_mode = 'RGB'
    scene.render.image_settings.color_depth = '8'
    scene.render.dither_intensity = 0
    image.save_render(str(path),scene=scene)


def shape(x,power):
    return copysign(abs(x)**power,x)


def lerp_weights(t,anchors):
    for (a,start),(b,stop) in zip(anchors,anchors[1:]):
        if t<=b:
            k = min(1,max(0,(t-a)/(b-a)))
            k = k*k*(3-2*k)
            return {start:1} if start==stop else {start:1-k,stop:k}
    return {anchors[-1][1]:1}


def between(a,b,k):
    return {a:1-k,b:k}


class Tailor:
    def __init__(self):
        self.points,self.weights,self.faces,self.uv,self.meta = [],[],[],[],[]
        self.head = False

    def add(self,q,weight):
        if self.head:
            # 原始待机颈部略向前探。面部骨点不动，只调整头部建模时的视线。
            x,y,z = q
            q = V((x*cos(.128)-(z-1.545)*sin(.128),y,1.545+x*sin(.128)+(z-1.545)*cos(.128)))
        if isinstance(weight,str):
            weight = {weight:1}
        if callable(weight):
            weight = weight(q)
        self.points.append(q)
        self.weights.append({k:v for k,v in weight.items() if v>.00001})
        return len(self.points)-1

    def face(self,indices,key,uv,smooth):
        x,y,w = TILE[key]
        self.faces.append(indices)
        self.uv.extend([((x+8+(w-16)*u)/SIZE,(y+8+(w-16)*v)/SIZE) for u,v in uv])
        self.meta.append((0 if key in SHIRT else 1,smooth))

    def surface(self,rings,key,weight,smooth=True,cap=None,along=False):
        m,n = len(rings)-1,len(rings[0])
        ids = [[self.add(q,weight[j] if isinstance(weight,list) else weight) for q in ring]
               for j,ring in enumerate(rings)]
        uv = [(.5+.477*cos(i*tau/n),.5+.477*sin(i*tau/n)) for i in range(n)]
        self.face(ids[0][::-1],cap or key,uv[::-1],False)
        self.face(ids[-1],cap or key,uv,False)
        for j in range(m):
            for i in range(n):
                k = (i+1)%n
                coords = [(i/n,j/m),((i+1)/n,j/m),((i+1)/n,(j+1)/m),(i/n,(j+1)/m)]
                self.face([ids[j][i],ids[j][k],ids[j+1][k],ids[j+1][i]],key,
                          [(v,u) for u,v in coords] if along else coords,smooth)

    def loft(self,rows,key,weight,n=16,power=1,ruffle=0,smooth=True,warp=None):
        rings = []
        for j,(z,cx,cy,rx,ry) in enumerate(rows):
            ring = []
            for i in range(n):
                a = tau*i/n+pi
                f = 1+ruffle*(sin(7*a+j*.39)+.57*sin(11*a-j*.34))
                p = V((cx+rx*f*shape(cos(a),power),cy+ry*f*shape(sin(a),power),z))
                ring.append(warp(p,j,a) if warp else p)
            rings.append(ring)
        self.surface(rings,key,weight,smooth,cap="turban" if key=="wrap" else None)

    def tube(self,points,radii,key,weight,n=7,up=Z,smooth=True,along=False):
        pts = list(map(V,points))
        rings = []
        e = up
        for j,p in enumerate(pts):
            d = (pts[min(j+1,len(pts)-1)]-pts[max(j-1,0)]).normalized()
            if abs(e.dot(d))>.97:
                e = X if abs(d.x)<.95 else Y
            s = d.cross(e).normalized()
            e = s.cross(d)
            r = radii if isinstance(radii,(float,int)) else radii[j]
            a,b = r if isinstance(r,tuple) else (r,r)
            rings.append([p+e*(a*cos(tau*i/n))+s*(b*sin(tau*i/n)) for i in range(n)])
        self.surface(rings,key,weight,smooth,along=along)

    def oval(self,center,radii,key,weight,n=12,slices=7,tilt=0):
        p = V(center)
        rx,ry,rz = radii
        rings = []
        for j in range(slices):
            t = -.474*pi+j*.948*pi/(slices-1)
            ring = []
            for i in range(n):
                a = tau*i/n+pi
                x,y,z = rx*cos(t)*cos(a),ry*cos(t)*sin(a),rz*sin(t)
                ring.append(p+V((x,y*cos(tilt)-z*sin(tilt),y*sin(tilt)+z*cos(tilt))))
            rings.append(ring)
        self.surface(rings,key,weight)

    def panel(self,pts,depth,key,weight,smooth=False):
        points = list(map(V,pts))
        self.surface([points,[p+V(depth) for p in points]],key,weight,smooth)



    def features(self):
        self.head = True
        h = "Head"
        # 鼻梁、眼窝、颧弓、下颌为不同截面，面部小件按同一张曲面求表面位置。
        skull = [(1.449,.066,-.031,.046),(1.462,.088,-.051,.065),(1.482,.093,-.073,.079),
                 (1.513,.093,-.093,.089),(1.534,.091,-.104,.095),(1.549,.096,-.109,.101),
                 (1.56,.093,-.112,.101),(1.572,.085,-.115,.098),(1.583,.085,-.118,.096),
                 (1.594,.097,-.118,.099),(1.605,.096,-.117,.1),(1.622,.092,-.115,.101),
                 (1.643,.089,-.111,.101),(1.668,.082,-.108,.097),(1.697,.065,-.089,.081),
                 (1.716,.047,-.062,.058),(1.726,.018,-.037,.032)]
        rows = [(z,(f+b)/2,0,(f-b)/2,w) for z,f,b,w in skull]
        self.loft(rows,"face",h,36,.866)

        def skin(y,z,extra=0):
            k = max(0,min(len(skull)-2,sum(v[0]<z for v in skull)-1))
            a,b = skull[k],skull[k+1]
            t = max(0,min(1,(z-a[0])/(b[0]-a[0])))
            f,rear,w = [a[i]*(1-t)+b[i]*t for i in (1,2,3)]
            x = (f+rear)/2+(f-rear)/2*max(0,1-(abs(y)/w)**(2/.866))**(.866/2)
            return V((x+extra,y,z))

        for s in (-1,1):
            ear = V((-.008,s*.101,1.545))
            self.oval(ear,(.021,.017,.034),"warm",h,14,8,-s*.17)
            self.oval(ear+V((.009,.013*s,.001)),(.012,.006,.021),"shadow",h)
            self.tube([ear+V((.014,.014*s,-.006)),ear+V((.017,.012*s,.008)),
                       ear+V((.01,.012*s,.019)),ear+V((-.002,.016*s,.021))],.0044,"rosy",h)
            if s==1:
                self.tube([ear+V((.006,.009*s+.012*cos(i*tau/14),-.036+.016*sin(i*tau/14)))
                           for i in range(15)],.0022,"gold",h,6)
            center = .0375
            def eye(u,v,dz=0):
                y = s*(center+.0217*u)
                z = 1.5757+.00065*u+v*.0073
                return skin(y,z,.0011+.0034*(1-u*u)*(1-.37*v*v)+dz)
            def lens(rx,rz,ox,oz,depth,key):
                rings = []
                for r,z in ((.996,-.0007),(.996,depth),(.67,depth+.00026),(.27,depth+.00031)):
                    ring = []
                    for i in range(24):
                        a = i*tau/24
                        ring.append(eye(ox+rx*r*cos(a),oz+rz*r*sin(a),z))
                    rings.append(ring)
                self.surface(rings,key,h)
            # 眼球前片与眼睑共用抛物面。虹膜上下受眼睑遮挡，瞳孔同高向前。
            lens(1,1,0,0,0,"eye")
            lens(.321,.973,-.026,.029,.00049,"iris")
            lens(.182,.602,-.026,.036,.00102,"black")
            lens(.045,.148,-.028-s*.073,.25,.00162,"glint")
            for sign in (-1,1):
                line = [eye(i*.098,sign*sqrt(1-(i*.098)**2),.0008) for i in range(-10,11)]
                self.tube(line,[(.0021+.0014*sin(j*pi/20),.0022) for j in range(21)],
                          "rosy" if sign<0 else "shadow",h,7)
                if sign==1:
                    self.tube([q+X*.00216-Z*.00122 for q in line],.00102,"detail",h,5)
            brow = [skin(y*s,z+.001*s,.0028) for y,z in [(.011,1.591),(.023,1.595),(.04,1.598),
                    (.057,1.597),(.073,1.591)]]
            self.tube(brow,[(.004,.004),(.008,.006),(.0072,.005),(.006,.004),(.0013,.0025)],"brow",h,9)
            self.tube([v+V((.004,0,.003)) for v in brow],[.001,.0032,.0037,.0021,.0007],"strand",h,7)
            for i in range(2):
                self.tube([skin(s*y,z-.004*i,.00063) for y,z in [(.023,1.564),(.037,1.56),
                           (.053,1.56),(.065,1.566)]],[.00029,.00061,.00052,.0002],"shadow",h,5)
            for dz in (-.008,.003):
                self.tube([skin(s*y,1.573+t*dz,.00062) for y,t in [(.06,0),(.068,.4),(.078,1)]],
                          [.00068,.00078,.00027],"shadow",h,5)
            # 鼻翼及法令纹。
            self.oval((.104,.0147*s,1.536),(.015,.0127,.011),"warm",h,12,7)
            self.oval((.113,.0138*s,1.5304),(.0079,.0068,.0032),"detail",h,10,6)
            self.tube([skin(y*s,z,.00034) for y,z in [(.023,1.538),(.032,1.531),(.044,1.514),(.049,1.499)]],
                      [.00056,.00147,.00131,.00043],"shadow",h,6)
        self.loft([(1.528,.107,0,.011,.009),(1.535,.111,0,.021,.017),(1.543,.111,0,.022,.0177),
                   (1.553,.103,0,.02,.0145),(1.573,.091,0,.0166,.0116),(1.594,.087,0,.012,.015)],
                  "rosy",h,14,.82)
        self.oval((.115,0,1.542),(.0178,.0159,.01156),"rosy",h,14,7)
        for i in range(3):
            z = 1.611+i*.007
            self.tube([skin(y,z+.0023*cos(y*72+i*.24),.00037) for y in (-.051,-.034,-.016,0,.016,.032,.052)],
                      [.00018,.00061,.00075,.0008,.00062,.00051,.00021],"shadow",h,5)
        self.tube([skin(-y,z,.001) for y,z in [(.045,1.589),(.051,1.603),(.057,1.617)]],
                  [.001,.0018,.00048],"scar",h,6)
        # 胡须下缘由一片连续下颌和向下收的锁状须束组成。嘴角保留自然缝隙。
        self.loft([(1.417,.059,0,.023,.027),(1.424,.059,0,.034,.045),(1.447,.055,0,.051,.071),
                   (1.468,.042,0,.068,.087),(1.484,.034,0,.07,.091),(1.495,.038,0,.06,.079)],
                  "strand",h,26,.85,.015)
        for s in (-1,1):
            self.tube([(.004,s*.091,1.58),(.021,s*.092,1.541),(.036,s*.086,1.5),
                       (.052,s*.067,1.469),(.071,s*.031,1.449)],
                      [(.016,.011),(.022,.013),(.028,.016),(.034,.021),(.026,.02)],"beard",h,11,up=X)
            for j in range(6):
                t = j/5
                y = s*(.008+.076*t)
                x = .103-.041*t**2.45
                z = 1.487+.015*t**2
                shade = ("strand","hair","strand","hair","strand","beard")[j]
                self.tube([(x-.009,y,z),(x+.003,y,z-.018),(x,y*.902,z-.041),
                           (x-.01,y*.81,z-.064+.005*cos(9*t))],
                          [(.005,.01),(.009,.013),(.009,.012),(.003,.004)],shade,h,9,up=X)
        self.oval((.095,0,1.498),(.0094,.036,.0084),"lip",h,18,7)
        self.tube([(.093,-.039,1.501),(.103,-.021,1.503),(.105,0,1.500),
                   (.103,.021,1.503),(.093,.039,1.501)],[.001,.0018,.0016,.0018,.001],"detail",h,6)
        # 连续的唇髭体先覆盖人中，下颏细束从完整的底须中自然分出。
        self.tube([(.074,-.061,1.483),(.093,-.049,1.501),(.108,-.026,1.514),
                   (.106,0,1.516),(.108,.026,1.514),(.093,.049,1.501),(.074,.061,1.483)],
                  [.004,.012,.013,.011,.013,.012,.004],"strand",h,12)
        for s in (-1,1):
            for j in range(3):
                self.tube([(.11,s*.0003,1.52-j*.005),(.115,s*.018,1.522-j*.005),
                           (.112,s*.034,1.516-j*.006),(.099,s*.049,1.505-j*.007),
                           (.081,s*.062,1.482-j*.007)],
                          [.0048,.0064,.0062,.0058,.0015],("hair","ice","strand")[j],h,8)
        self.tube([(.101,0,1.491),(.111,0,1.478),(.111,0,1.447),(.102,0,1.43)],
                  [(.005,.014),(.007,.016),(.005,.011),(.001,.004)],"hair",h,9,up=X)
        # 头巾后低前高，露出灰鬓与耳廓。
        for i in range(17):
            a = 1.34+i*(tau-2.68)/16
            d = V((cos(a),sin(a),0))
            p = V((-.009,0,1.635))+d*.091
            self.tube([p,p+d*.009-Z*.055,p+d*.013-Z*.088,p+d*.01-Z*(.114+.013*cos(3*i))],
                      [.013,.021,.017,.005],"strand" if i%3 else "beard",h,8)
        def slant(p,j,a):
            return p+Z*(.015*cos(a)-.005*sin(a)+.0016*sin(4*a+j*.22))
        self.loft([(1.607,-.013,0,.111,.113),(1.617,-.012,0,.114,.114),
                   (1.633,-.014,0,.114,.112),(1.651,-.014,0,.117,.117),(1.667,-.016,0,.117,.117)],
                  "wrap",h,28,.97,.013,warp=slant)
        self.loft([(1.629,-.012,0,.098,.101),(1.667,-.019,0,.11,.105),(1.709,-.021,0,.103,.103),
                   (1.733,-.019,0,.071,.074),(1.743,-.018,0,.033,.029)],"turban",
                  h,24,.92,.015)
        self.oval((-.108,.073,1.609),(.039,.036,.035),"wrap",h)
        for k in (0,1):
            self.tube([(-.104,.08,1.61),(-.132,.087+.017*k,1.575),(-.141,.089+.034*k,1.531),
                       (-.154,.092+.054*k,1.48+.036*k)],[(.006,.014),(.008,.022),(.006,.02),(.003,.018)],
                      "wrap",h,8,up=X)
        self.head = False



    def clothing(self):
        def spine(q):
            return lerp_weights(q.z,[(.905,"Hips"),(1.059,"Spine"),(1.197,"Spine1"),(1.314,"Spine2")])
        self.loft([(.795,-.014,0,.118,.156),(.848,-.008,0,.136,.18),(.918,.002,0,.132,.182),
                   (.992,.005,0,.111,.152)],"pant","Hips",20,.82)
        # 衣摆扎在腰带下，肩部到上臂另有柔性过渡区。
        def blouse(q,j,a):
            delta = .009*(.6+.4*cos(2*a))*sin(3*a+2.01*j) if j<7 else 0
            return q + Z*delta
        self.loft([(.929,0,0,.114,.155),(.976,.003,0,.125,.166),(1.004,.007,0,.145,.19),
                   (1.036,.012,0,.147,.187),(1.067,.013,0,.141,.176),(1.107,.011,0,.142,.183),
                   (1.175,.001,0,.143,.187),(1.245,-.002,0,.144,.2),(1.306,-.009,0,.136,.21),
                   (1.348,-.016,0,.122,.207),(1.381,-.018,0,.102,.169),(1.41,-.016,0,.079,.097)],
                  "linen",spine,28,.847,.024,warp=blouse)
        self.loft([(1.366,-.014,0,.084,.08),(1.414,-.013,0,.073,.069),(1.469,-.012,0,.07,.073),
                   (1.512,-.009,0,.074,.073)],"skin",["Spine2",between("Spine2","Neck",.69),"Neck",between("Neck","Head",.81)])
        def neckline(p,j,a):
            return p-X*(.041*max(0,cos(a))**2)
        self.loft([(1.386,-.014,0,.092,.097),(1.403,-.017,0,.097,.104),(1.438,-.014,0,.082,.088)],
                  "collar",between("Spine2","Neck",.28),20,.91,.018,warp=neckline)
        self.panel([(.137,0,1.238),(.109,-.043,1.355),(.064,-.046,1.424),(.064,.046,1.424),
                    (.109,.043,1.355)],(-.021,0,0),"skin","Spine2")
        for s in (-1,1):
            self.panel([(.098,s*.036,1.403),(.066,s*.067,1.43),(.027,s*.126,1.381),
                        (.105,s*.113,1.294),(.124,s*.046,1.341)],(-.01,0,-.003),"collar","Spine2")
            self.tube([(.143,.005*s,1.233),(.135,.029*s,1.302),(.118,.054*s,1.355),
                       (.089,.046*s,1.406)],[.006,.008,.007,.008],"collar",spine)
            for j in range(3):
                self.tube([(.146-.004*j,-.019*s,1.276+.023*j),
                           (.139-.004*j,.019*s,1.262+.023*j)],.0021,"welt",spine,5)
            # 左右边缝和胸下的受力褶。
            self.tube([(.005,.183*s,1.039),(.001,.183*s,1.121),(-.011,.201*s,1.236),
                       (-.009,.212*s,1.307)],.0031,"seam",spine,5)
            for j in range(3):
                self.tube([(.132-.021*j,s*(.071+.028*j),1.011),(.132-.019*j,s*(.074+.029*j),1.065),
                           (.124-.02*j,s*(.079+.025*j),1.13+.017*j)],[.002,.006,.0014],"linen",spine,6)
        # 袖口和腰巾的材质分离，游戏中仅 0 号槽允许上衣染色。
        def fold(p,j,a):
            return p+Z*(.011*sin(a+.3)+.002*sin(3*a+j*.71))
        self.loft([(.903,0,0,.139,.182),(.907,.004,0,.146,.193),(.942,.005,0,.145,.189),
                   (.974,.008,0,.149,.193),(.989,.009,0,.146,.193)],"felt","Hips",28,.838,.014,warp=fold)
        def belt(p,j,a):
            return p+Z*(-.011*sin(a+.56))
        self.loft([(.887,.003,0,.147,.19),(.891,.005,0,.151,.195),(.947,.005,0,.151,.195),
                   (.953,.005,0,.148,.191)],"hide","Hips",28,.812,warp=belt)
        for z in (.881,.946):
            self.tube([(.163,-.052,z),(.164,.043,z)],.0068,"gold","Hips",7)
        for y in (-.052,.043):
            self.tube([(.164,y,.881),(.164,y,.947)],.0065,"gold","Hips")
        self.tube([(.171,.043,.912),(.171,-.016,.912)],.0047,"gold","Hips")
        for a in (-1.33,-.96,-.59,.625,1.31,2.41,-2.4):
            x = .004+.153*shape(cos(a),.812)
            y = .197*shape(sin(a),.812)
            self.oval((x,y,.92-.011*sin(a+.56)),(.006,.006,.006),"gold","Hips",8,5)
        # 随身小袋缝脚和扣舌。
        self.loft([(.791,.006,-.218,.053,.026),(.801,.008,-.219,.078,.039),
                   (.864,.009,-.217,.078,.045),(.912,.009,-.206,.068,.033)],
                  "pouch","Hips",14,.59)
        self.panel([(-.061,-.25,.89),(-.053,-.257,.864),(.006,-.268,.839),
                    (.08,-.255,.868),(.077,-.247,.913),(-.053,-.237,.913)],(0,.016,0),"hide","Hips")
        self.oval((.009,-.265,.856),(.01,.006,.01),"gold","Hips",8,5)
        self.tube([(.102,.136,.951),(.139,.143,.908),(.147,.163,.833),(.136,.19,.741)],
                  [(.014,.04),(.017,.041),(.009,.046),(.004,.038)],"felt","Hips",9,up=X)
        self.oval((.122,.143,.942),(.041,.036,.037),"wine","Hips")

    def legs(self,s,prefix):
        leg,calf,foot,toe = [prefix+k for k in ("UpLeg","Leg","Foot","ToeBase")]
        def flex(p):
            return lerp_weights(p.z,[(.343,calf),(.55,leg),(.781,leg),(.889,"Hips")])
        def wrinkle(p,j,a):
            return p+Z*(.011*sin(a+.861*j)+.005*sin(3*a+j*.73))
        self.loft([(z,x,s*y,r,w) for z,x,y,r,w in [
                   (.359,-.004,.103,.064,.06),(.397,.002,.103,.073,.066),(.413,.001,.104,.084,.074),
                   (.43,.005,.104,.074,.069),(.464,.011,.105,.089,.077),(.504,.004,.105,.093,.081),
                   (.528,.005,.1,.091,.085),(.567,.006,.099,.103,.085),(.642,-.002,.098,.105,.09),
                   (.73,-.006,.094,.119,.094),(.79,-.011,.089,.119,.094),(.853,-.01,.08,.118,.096),
                   (.886,-.01,.079,.117,.093)]],"pant",flex,18,.864,.028,warp=wrinkle)
        self.tube([(-.032,s*.187,.859),(-.028,s*.186,.749),(-.021,s*.19,.626),
                   (-.017,s*.183,.559),(-.012,s*.171,.433)],.0036,"hem",flex,5)
        if s==1:
            # 补丁服贴大腿外轮廓。
            self.panel([(.111,.071,.613),(.116,.109,.613),(.108,.141,.602),
                        (.101,.148,.544),(.113,.111,.53),(.11,.072,.535)],
                       (-.016,0,0),"mend",flex)
            for j in range(5):
                self.tube([(.117,.078+.013*j,.606),(.117,.08+.013*j,.615)],.0013,"canvas",flex,4)
        # 旧式高腰皮鞋。鞋底和鞋尖分给脚掌、趾骨，脚跟不跟随趾骨旋转。
        def ground(p):
            return lerp_weights(p.x,[(.071,foot),(.147,toe)])
        def shoe(p):
            if p.z>.085:
                return lerp_weights(p.z,[(.085,foot),(.166,calf)])
            return ground(p)
        def point(p,j,a):
            return p+Y*s*(-.07*(p.x+.026)+.008*cos(a))
        self.loft([(z,x,.11*s,r,w) for z,x,r,w in [
                   (-.00495,.05,.136,.057),(.004,.05,.14,.06),(.017,.05,.139,.061),
                   (.023,.05,.137,.058)]],"sole",ground,20,.657,warp=point)
        self.loft([(z,x,.11*s,r,w) for z,x,r,w in [
                   (.016,.05,.137,.058),(.028,.05,.138,.06),(.049,.045,.13,.058),
                   (.067,.011,.093,.056),(.101,-.011,.07,.054),(.119,-.02,.058,.053),
                   (.143,-.019,.065,.057),(.158,-.021,.059,.051),(.18,-.016,.067,.056),
                   (.218,-.015,.066,.061),(.266,-.013,.073,.061),(.289,-.012,.07,.063),
                   (.351,-.008,.075,.067),(.384,-.008,.076,.073)]],"boot",shoe,18,.766,warp=point)
        for z,rad,w in ((.167,.071,.064),(.305,.081,.071)):
            self.loft([(z-.016,-.015,s*.11,rad,w),(z+.011,-.015,s*.11,rad,w)],"hide",calf,16,.87)
            self.oval((.018,s*(.11+w),z),(.013,.004,.012),"gold",calf,8,5)
        self.loft([(.35,-.008,.11*s,.083,.076),(.376,-.008,.11*s,.086,.078),
                   (.394,-.008,.11*s,.084,.078)],"welt",calf,18,.84,.004)

    def arms(self,s,prefix):
        upper,lower,hand = [prefix+k for k in ("Arm","ForeArm","Hand")]
        def arm(p):
            return lerp_weights(abs(p.y),[(.13,"Spine2"),(.191,prefix+"Shoulder"),(.23,upper),
                (.414,upper),(.516,lower),(.705,lower),(.773,hand)])
        # 纵向截面匹配微屈的 T 姿肩、肘、腕。袖口以下保留皮肤和腕带。
        def center(y):
            return V((-.013-.028*min(1,max(0,(y-.13)/.34)),s*y,1.36-.146*(y-.13)))
        def limb(rows,key,n=16,wave=0):
            rings=[]
            for j,(y,w,h) in enumerate(rows):
                ring=[]
                for i in range(n):
                    a = tau*i/n
                    f = 1+wave*sin(5*a+j*.61)
                    ring.append(center(y)+X*(w*cos(a)*f)+Z*(h*sin(a)*f))
                rings.append(ring)
            self.surface(rings,key,arm)
        limb([(.126,.087,.065),(.171,.104,.081),(.213,.11,.096),(.249,.098,.101),(.289,.094,.091),
              (.353,.085,.089),(.408,.083,.081),(.432,.078,.071),(.452,.088,.082),(.473,.079,.069),
              (.495,.084,.074),(.521,.072,.068),(.55,.065,.062)],"linen",20,.059)
        limb([(.507,.082,.077),(.518,.088,.08),(.547,.082,.071),(.569,.076,.068)],"collar",18,.026)
        limb([(.516,.089,.081),(.525,.088,.082)],"seam",18,.022)
        limb([(.55,.061,.061),(.575,.062,.056),(.61,.055,.049),(.659,.044,.041),
              (.703,.038,.032),(.738,.035,.028),(.754,.033,.025),(.773,.029,.02)],"skin",16)
        self.oval((-.04,s*.75,1.263),(.036,.036,.028),"skin",arm,12,7)
        if s<0:
            limb([(.665,.046,.043),(.697,.044,.037)],"hide",14)
            limb([(.691,.046,.039),(.7,.045,.038)],"welt",14)
        self.oval((-.04,s*.784,1.258),(.044,.056,.026),"skin",hand,14,8)
        # 现有骨架只有一条四指链，四根手指各自成型，共用屈曲权重；拇指走独立链。
        for j in range(4):
            off = .029-.019*j
            factor = (.938,1,.937,.757)[j]
            q = V((-.05+off,s*.818,1.256))
            tips = [q+V((.003*off*20,s*dy*factor,dz*factor)) for dy,dz in
                    [(-.014,.002),(.009,0),(.038,-.009),(.069,-.022),(.084,-.031),(.094,-.039)]]
            i1,i2,i3 = [hand+"Index"+str(i) for i in (1,2,3)]
            self.tube(tips,[.011,.011,.0096,.0092,.0081,.0058],"skin",
                      [hand,between(hand,i1,.65),i1,i2,between(i2,i3,.69),i3],8)
            self.oval(tips[-2]+V((0,s*.004,.006)),(.0053,.0058,.0027),"nail",i3,7,5)
        thumb = [hand+"Thumb"+str(i) for i in (1,2,3)]
        self.tube([(x,y*s,z) for x,y,z in [(-.016,.771,1.264),(-.005,.791,1.258),(.014,.812,1.255),
                  (.024,.835,1.251),(.028,.854,1.245),(.027,.863,1.241)]],
                  [.021,.019,.016,.014,.011,.007],"skin",[hand,thumb[0],thumb[0],thumb[1],thumb[2],thumb[2]],9)



    def build(self,rig):
        self.clothing()
        for sign,bone in ((1,"Left"),(-1,"Right")):
            self.legs(sign,bone)
            self.arms(sign,bone)
        self.features()
        mesh = bpy.data.meshes.new(MODEL)
        inverse = rig.matrix_world.inverted()
        mesh.from_pydata([inverse@(p/AUTHOR) for p in self.points],[],self.faces)
        mesh.update()
        for tag in ("linen","detail"):
            mesh.materials.append(bpy.data.materials.new(MODEL+"_"+tag))
        if mesh.validate() or len(self.uv)!=len(mesh.loops):
            raise ValueError("拓扑或 UV 缺失")
        for face,(index,smooth) in zip(mesh.polygons,self.meta):
            face.material_index = index
            face.use_smooth = smooth
        uv = mesh.uv_layers.new(name="UVMap")
        uv.data.foreach_set("uv",np.array(self.uv,dtype=np.float32).ravel())
        bm = bmesh.new()
        bm.from_mesh(mesh)
        bmesh.ops.triangulate(bm,faces=list(bm.faces))
        bmesh.ops.recalc_face_normals(bm,faces=list(bm.faces))
        if any(not e.is_manifold or not e.is_contiguous for e in bm.edges):
            raise ValueError("面朝向或非封闭构件")
        bm.to_mesh(mesh)
        bm.free()
        obj = bpy.data.objects.new("Human_Mesh",mesh)
        bpy.context.collection.objects.link(obj)
        obj.parent = rig
        mod = obj.modifiers.new("Human Armature","ARMATURE")
        mod.object = rig
        for b in rig.data.bones:
            if not b.name.endswith("_end"):
                obj.vertex_groups.new(name=b.name)
        for i,bindings in enumerate(self.weights):
            total = sum(bindings.values())
            if not total or len(bindings)>4:
                raise ValueError(f"顶点权重异常 {i}")
            for name,w in bindings.items():
                obj.vertex_groups[name].add([i],w/total,"REPLACE")
        bpy.context.view_layer.update()
        return obj


def play(rig,actions,name,frame):
    rig.data.pose_position = 'POSE'
    state = rig.animation_data_create()
    action = actions[name]
    state.action = action
    state.action_slot = action.slots[0]
    bpy.context.scene.frame_set(frame)
    bpy.context.view_layer.update()


def sample(obj):
    m = obj.evaluated_get(bpy.context.evaluated_depsgraph_get())
    points = np.empty(len(m.data.vertices)*3,dtype=np.float32)
    m.data.vertices.foreach_get("co",points)
    mat = np.array(m.matrix_world)
    return (points.reshape(-1,3)@mat[:3,:3].T+mat[:3,3])*GAME


def binding(obj,source,out):
    """Unity 的原始网格空间很小。直接从 41 个绑定逆矩阵复验比例、左右和骨头顺序。"""
    path = source.with_name("ph_sailor_clothing.asset")
    text = path.read_text(encoding="utf-8").split("m_BindPose:")[1].split("m_BoneNameHashes:")[0]
    bind = np.array([float(k) for k in re.findall(r"e\d\d: ([^\n]+)",text)]).reshape(-1,4,4)
    names = list(obj.vertex_groups.keys())
    heads = np.array([obj.parent.data.bones[n].head_local for n in names])*[-.01,.01,.01]
    error = np.max(np.linalg.norm(heads-np.linalg.inv(bind)[:,:3,3],axis=1))
    if error>1e-6 or len(names)!=41:
        raise ValueError("旧角色的骨骼名称、顺序或坐标已变")
    mesh = obj.data
    data = {"boneNames":names,"vertices":[],"uv":[],"normals":[],"boneIndices":[],"weights":[],"shirt":[],"body":[]}
    layer = mesh.uv_layers.active.data
    index = {}
    for tri in mesh.polygons:
        keys = []
        u1,u2,u3 = [layer[i].uv for i in tri.loop_indices]
        if tri.area<=1e-12 or abs((u1-u2).cross(u3-u2))<1e-12:
            raise ValueError(f"退化几何或 UV {tri.index}")
        # 反射 X 后绕序反转；共享位置在硬边、UV 缝处拆分。
        for i in reversed(tri.loop_indices[:]):
            vertex = mesh.vertices[mesh.loops[i].vertex_index]
            uv = layer[i].uv
            n = mesh.corner_normals[i].vector
            key = (vertex.index,*tuple(uv),*tuple(n))
            if key not in index:
                index[key] = len(index)
                x,y,z = vertex.co
                data["vertices"].append(dict(x=-x*.01,y=y*.01,z=z*.01))
                data["normals"].append(dict(x=-n.x,y=n.y,z=n.z))
                data["uv"].append(dict(x=uv.x,y=uv.y))
                groups = sorted(vertex.groups,key=lambda g:-g.weight)
                data["boneIndices"].extend([g.group for g in groups]+[0]*(4-len(groups)))
                data["weights"].extend([g.weight for g in groups]+[0]*(4-len(groups)))
            keys.append(index[key])
        data["shirt" if tri.material_index==0 else "body"].extend(keys)
    (out/(MODEL+".mesh.json")).write_text(json.dumps(data,separators=(",",":")),encoding="utf-8")
    return {"unity_vertices":len(index),"triangles":len(mesh.polygons),"bind_head_error":float(error)}


def render(scene,obj,actions,folder):
    atlas_img = bpy.data.images.load(str(folder/ATLAS))
    for mat in obj.data.materials:
        mat.use_nodes = True
        graph = mat.node_tree
        tex = graph.nodes.new("ShaderNodeTexImage")
        tex.image = atlas_img
        shader = graph.nodes["Principled BSDF"]
        graph.links.new(tex.outputs[0],shader.inputs["Base Color"])
        shader.inputs["Roughness"].default_value = .71
    scene.world = bpy.data.worlds.new("Cloudy port")
    scene.world.color = (.269,.392,.496)
    bpy.ops.mesh.primitive_plane_add(size=5000)
    floor = bpy.context.object
    sand = bpy.data.materials.new("Ambient ground")
    sand.diffuse_color = (.169,.226,.234,1)
    floor.data.materials.append(sand)
    for p,energy,radius,c in [((-2.1,-3.1,3.6),1900,2.2,(1,.806,.638)),((1.35,1.72,3.09),2400,1.6,(.827,.961,1)),
                              ((2.08,-2,1.41),620,1.7,(.701,.812,1))]:
        bpy.ops.object.light_add(type="AREA",location=V(p)/GAME)
        lamp = bpy.context.object
        lamp.data.energy,lamp.data.size,lamp.data.color = energy,radius/GAME,c
        lamp.rotation_euler = (Z*1.26/GAME-lamp.location).to_track_quat("-Z","Y").to_euler()
    bpy.ops.object.camera_add()
    scene.camera = bpy.context.object
    scene.render.engine = "CYCLES"
    scene.cycles.samples = 6
    scene.cycles.use_denoising = True
    scene.render.resolution_percentage = 100
    scene.view_settings.view_transform = "AgX"
    scene.view_settings.look = "AgX - Medium High Contrast"
    # 格式与构图来自回导后的同一待机动作。迭代求解上半身在正交相机中的左右、头顶安全边距。
    play(obj.parent,actions,"Idle",97)
    camera = scene.camera
    camera.data.type = "ORTHO"
    direction = V((.213,.977,-.044)).normalized()
    rotation = direction.to_track_quat("-Z","Y")
    right,up = rotation@X,rotation@Y
    points = sample(obj)
    x,z = points@np.array(right),points@np.array(up)
    size = .697
    for _ in range(6):
        u = x[z>z.max()-.955*size]
        size = (u.max()-u.min())/.896
    target = right*float((u.max()+u.min())/2)+up*float(z.max()-.447*size)
    camera.location = (target-3*direction)/GAME
    camera.rotation_euler = rotation.to_euler()
    camera.data.ortho_scale = size/GAME
    scene.render.film_transparent = True
    scene.render.image_settings.color_mode = "RGBA"
    scene.render.resolution_x = scene.render.resolution_y = 512
    scene.render.filepath = str(folder/(MODEL+"_portrait.png"))
    scene.cycles.samples = 24
    floor.hide_render = True
    bpy.ops.render.render(write_still=True)
    scene.render.film_transparent = False
    scene.render.image_settings.color_mode = "RGB"
    floor.hide_render = False
    camera.data.type = "PERSP"
    scene.cycles.samples = 8
    for name,anim,f,pos,aim,lens,w,h in [
            ("portrait","Idle",97,(.312,-1.05,1.63),(-.033,-.14,1.573),76,920,920),
            ("front","Idle",97,(-.012,-4.17,1.193),(-.017,0,.88),72,770,1120),
            ("side","Idle",97,(4.17,.03,1.19),(0,0,.886),72,770,1120),
            ("back","Idle",97,(-.04,4.17,1.21),(0,0,.88),72,770,1120),
            ("walk","Walk",7,(3.83,-1.56,1.04),(0,0,.885),72,900,1120)]:
        play(obj.parent,actions,anim,f)
        camera = scene.camera
        camera.location = V(pos)/GAME
        camera.rotation_euler = (V(aim)-V(pos)).to_track_quat("-Z","Y").to_euler()
        camera.data.lens = lens
        scene.render.resolution_x,scene.render.resolution_y = w,h
        scene.render.filepath = str(folder/("sailor-"+name+".png"))
        bpy.ops.render.render(write_still=True)


def main():
    p = argparse.ArgumentParser()
    p.add_argument("--source",type=Path,required=True)
    p.add_argument("--directory",type=Path,required=True)
    p.add_argument("--preview",action="store_true")
    args = p.parse_args(sys.argv[sys.argv.index("--")+1:])
    out = args.directory.resolve()
    out.mkdir(parents=True,exist_ok=True)
    if not bpy.app.background or any(out.iterdir()):
        raise RuntimeError("仅允许 Blender 后台写入新目录")
    bpy.ops.wm.read_factory_settings(use_empty=True)
    bpy.ops.import_scene.fbx(filepath=str(args.source.resolve()),use_image_search=False,use_anim=True)
    scene = bpy.context.scene
    rig = next(o for o in scene.objects if o.type=="ARMATURE")
    old = next(o for o in scene.objects if o.type=="MESH")
    old.name = "SourceOnly"
    actions = {a.name.split("|")[-1]:a for a in bpy.data.actions}
    rig.data.pose_position = "REST"
    bpy.context.view_layer.update()
    obj = Tailor().build(rig)
    report = binding(obj,args.source,out)
    report["blender"] = bpy.app.version_string
    atlas(out/ATLAS)
    bpy.ops.object.select_all(action="DESELECT")
    obj.select_set(True)
    rig.select_set(True)
    bpy.context.view_layer.objects.active = rig
    bpy.ops.export_scene.fbx(filepath=str(out/(MODEL+".fbx")),use_selection=True,object_types={"ARMATURE","MESH"},
        apply_unit_scale=True,apply_scale_options="FBX_SCALE_UNITS",add_leaf_bones=False,
        axis_forward="-Z",axis_up="Y",bake_anim=False)
    # 保留原角色校验样本只供离线复验，所有预览都使用回导模型。
    rig.name = "SourceRig"
    obj.name = "BeforeFBX"
    for item in (rig,obj,old):
        item.hide_render = True
    bpy.ops.import_scene.fbx(filepath=str(out/(MODEL+".fbx")),use_anim=False,use_image_search=False)
    tested = next(o for o in scene.objects if o.type=="ARMATURE" and o!=rig)
    after = next(o for o in scene.objects if o.type=="MESH" and o not in (old,obj))
    if [(b.name,b.parent and b.parent.name) for b in rig.data.bones]!=[(b.name,b.parent and b.parent.name) for b in tested.data.bones]:
        raise ValueError("骨骼层级不一致")
    if len(after.data.materials)!=2 or len(after.data.loop_triangles)!=len(obj.data.polygons) or not after.data.uv_layers:
        raise ValueError("回导几何或材质缺失")
    report["pose_checks"] = []
    for clip,frames in [("Idle",[1,49,97,145,193,241]),("Walk",range(1,26)),("Run",range(1,17))]:
        for f in frames:
            play(rig,actions,clip,f)
            play(tested,actions,clip,f)
            before,reference,current = sample(obj),sample(old),sample(after)
            delta = np.max(np.linalg.norm(current-before,axis=1))
            report["pose_checks"].append({"clip":clip,"frame":f,"max_vertex_error_m":float(delta),
                "original_floor":float(reference[:,2].min()),"candidate_floor":float(current[:,2].min()),
                "original_top":float(reference[:,2].max()),"candidate_top":float(current[:,2].max())})
    worst = max(t["max_vertex_error_m"] for t in report["pose_checks"])
    (out/"sailor.json").write_text(json.dumps(report,indent=2)+"\n",encoding="utf-8")
    print("SAILOR",report["triangles"],report["unity_vertices"],"max delta",worst)
    if args.preview:
        render(scene,after,actions,out)
    if worst>.0001:
        raise ValueError("动画回导漂移 "+str(worst))


if __name__=="__main__":
    main()
