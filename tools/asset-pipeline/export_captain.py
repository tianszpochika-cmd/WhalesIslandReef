"""A04-06.2 玩家船长。复用 export_old_sailor 的曲面、动作和绑定校验，重建可见几何与服饰。"""
import argparse
import json
from pathlib import Path
from math import sin, cos, pi, tau, sqrt
import sys

import bpy
from mathutils import Vector as V
import numpy as np

sys.dont_write_bytecode = True
sys.path.insert(0,str(Path(__file__).resolve().parent))
import export_old_sailor as rig_tools
from export_old_sailor import X, Y, Z, GAME, shape, lerp_weights, between, sample, play


MODEL = "crew_captain_v1"
ATLAS = MODEL+"_albedo.png"
SIZE = 2048
# 沿用旧工具的蒙皮交换格式。导出进程内的名称单独指定，不修改老水手文件。
rig_tools.MODEL = MODEL
rig_tools.ATLAS = ATLAS
MAIN = {"coat":"135567","back":"18465B","face":"AD643F","breeches":"8D8870",
        "wax":"693A22","boot":"493029","sash":"B24324","hair":"2B201B"}
FINE = {"lining":"28697A","salt":"417888","linen":"ECD5A4","gold":"DA9349",
        "bronze":"AF6535","hide":"895130","welt":"995538","sole":"29201F",
        "skin":"AF6945","cheek":"A5573D","warm":"BE7954","tan":"915338",
        "chin":"70402D","scar":"BD7B53","mouth":"733626","lip":"994D39",
        "eye":"F0D7AC","ocean":"43624B","iris":"875328","pupil":"161917",
        "glint":"F7EDD3","curls":"36231B","lock":"493126","brown":"271B16",
        "cord":"B98651","edge":"DDA458","shadow":"143440","steel":"394646",
        "tie":"923224","stitch":"CCC0A1","wrap":"CDAE7C","nail":"C7906D"}
MAP = {name:(i%4*512,i//4*512,512) for i,name in enumerate(MAIN)}
MAP.update({name:(i%8*256,1024+i//8*256,256) for i,name in enumerate(FINE)})
COAT_KEYS = {"coat","back","lining","salt","shadow"}


def atlas(file):
    """织物是盐渍蓝染粗布。皮带保留接缝、磨亮边线和不等距的小裂痕。"""
    rng = np.random.default_rng(167504)
    pixels = np.ones((SIZE,SIZE,4),dtype=np.float32)
    for key,(l,b,w) in MAP.items():
        y,x = np.indices((w-16,w-16),dtype=np.float32)
        u,v = (x+.5)/(w-16),(y+.5)/(w-16)
        def noise(nx,ny):
            f = rng.standard_normal((ny+1,nx+1),dtype=np.float32)
            i,j = (u*nx).astype(int),(v*ny).astype(int)
            a,h = .5-.5*np.cos(pi*(u*nx-i)),.5-.5*np.cos(pi*(v*ny-j))
            return ((1-h)*((1-a)*f[j,i]+a*f[j,i+1])+h*((1-a)*f[j+1,i]+a*f[j+1,i+1]))
        n,m = noise(8,8),noise(37,34)
        grit = rng.standard_normal(u.shape,dtype=np.float32)
        edge = np.minimum(v,1-v)
        color = np.array(list(bytes.fromhex((MAIN|FINE)[key])),dtype=np.float32)
        shade = 1.6*n+1.3*m+1.7*grit
        if key in COAT_KEYS|{"breeches","sash","linen","tie","wrap"}:
            shade += 7*np.sin(2.14*x)*np.cos(1.96*y)+3*n+2.8*m+3*grit+3*noise(58,11)
            shade += 4*np.sin(86*u+2*n)-17*np.exp(-edge*18)
            shade += 12*np.maximum(m*.3+.32*grit,0)*np.exp(-edge*8)
            if key in COAT_KEYS:
                shade += 7*np.exp(-v*5)+16*np.clip(n+.61*grit-1.42,0,1)
            if key=="sash":
                shade += 13*np.cos(27*v+1.5*n)
                shade += 58*((abs(edge-.086)<.017)|(abs(edge-.132)<.007))
        elif key in ("hair","curls","lock"):
            shade += 4*m+3*n+5*noise(70,13)+6*np.cos(tau*(31*u+.19*m))
        elif key in ("wax","hide","boot","welt","sole"):
            shade += 4.2*grit+5.2*n+4.9*m+6*noise(51,26)
            shade -= 22*(np.sin(52*v+1.74*n+.43*m)>.965)
            shade += 18*np.exp(-21*edge)+32*np.clip(.74*m+.65*grit-1.9,0,1)
            if key=="wax":
                shade += (abs(edge-.082)<.009)*((x%14)<9)*45
                shade -= (abs(edge-.105)<.013)*((x%14)<10)*28
        elif key in ("face","skin","warm","cheek","chin"):
            shade += 1.6*n+1.6*grit-9*(1-v)**3
            shade -= 9*(m+.36*grit>2.15)
            if key=="chin":
                shade += 5*grit+3*noise(73,29)
        elif key in ("bronze","steel","gold"):
            shade += 24*np.sin(v*pi)+28*(v>.89)+6*grit
        else:
            shade += 3*n
        rgb = np.clip((color+shade[:,:,None])/255,0,1)
        linear = np.where(rgb<.04045,rgb/12.92,((rgb+.055)/1.055)**2.4)
        pixels[b:b+w,l:l+w,:3] = np.pad(linear,((8,8),(8,8),(0,0)),mode="edge")
    image = bpy.data.images.new(MODEL,width=SIZE,height=SIZE,alpha=False,float_buffer=True)
    image.pixels.foreach_set(pixels.ravel())
    scene = bpy.context.scene
    scene.view_settings.view_transform = "Standard"
    scene.render.image_settings.file_format = "PNG"
    scene.render.image_settings.color_mode = "RGB"
    scene.render.image_settings.color_depth = "8"
    scene.render.dither_intensity = 0
    image.save_render(str(file),scene=scene)


class Captain(rig_tools.Tailor):
    def face(self,indices,key,uv,smooth):
        x,y,w = MAP[key]
        self.faces.append(indices)
        self.uv.extend([((x+8+(w-16)*u)/SIZE,(y+8+(w-16)*v)/SIZE) for u,v in uv])
        self.meta.append((0 if key in COAT_KEYS else 1,smooth))

    def features(self):
        self.head = True
        h="Head"
        # 较窄的下颌、高颧骨和更开阔的额头。前平面沿眼窝退让，嘴角与眼睑共用同一轮廓。
        profile = [(1.448,.056,-.017,.035),(1.453,.075,-.028,.048),(1.469,.09,-.045,.058),
                   (1.485,.092,-.071,.072),(1.501,.092,-.085,.081),(1.518,.093,-.097,.086),
                   (1.541,.091,-.104,.092),(1.555,.096,-.111,.096),(1.568,.09,-.114,.093),
                   (1.578,.085,-.114,.092),(1.591,.092,-.116,.094),(1.602,.095,-.114,.096),
                   (1.619,.091,-.109,.096),(1.645,.085,-.105,.095),(1.676,.067,-.087,.081),
                   (1.702,.043,-.066,.054),(1.719,.018,-.046,.03)]
        rows=[(z,(front+rear)/2,0,(front-rear)/2,width) for z,front,rear,width in profile]
        self.loft(rows,"face",h,36,.873)
        def skin(y,z,lift=0):
            j=max(0,min(len(profile)-2,sum(k[0]<z for k in profile)-1))
            a,b=profile[j:j+2]
            t=min(1,max(0,(z-a[0])/(b[0]-a[0])))
            front,rear,w=[u*(1-t)+v*t for u,v in zip(a[1:],b[1:])]
            rx=(front-rear)/2
            return V((rear+rx+rx*(max(0,1-(abs(y)/w)**(2/.873)))**(.873/2)+lift,y,z))
        for s in (-1,1):
            ear=V((-.012,s*.095,1.544))
            self.oval(ear,(.021,.017,.031),"cheek",h,14,8,-s*.14)
            self.oval(ear+V((.007,.013*s,.002)),(.011,.006,.02),"mouth",h,12,6)
            self.tube([ear+V((.011,.013*s,-.004)),ear+V((.015,.01*s,.009)),
                    ear+V((.01,.012*s,.018)),ear+V((-.001,.014*s,.018))],.0037,"warm",h)
            if s<0:
                self.oval(ear+V((.008,-.014,-.019)),(.006,.004,.006),"gold",h,9,5)

            def eye(u,v,extra=0):
                y=s*(.037+.0221*u)
                return skin(y,1.5754+.00122*u+v*.0071,.001+.0032*(1-u*u)*(1-.46*v*v)+extra)
            def lens(rx,rz,ox,oz,extra,key):
                layers=[]
                for scale,offset in ((1,-.00068),(1,extra),(.72,extra+.00021),(.34,extra+.00028)):
                    layers.append([eye(ox+rx*scale*cos(i*tau/20),oz+rz*scale*sin(i*tau/20),offset) for i in range(20)])
                self.surface(layers,key,h)
            lens(1,1,0,0,0,"eye")
            lens(.335,.99,-.026,.048,.00042,"ocean")
            lens(.281,.85,-.029,.04,.00078,"iris")
            lens(.19,.63,-.029,.032,.00111,"pupil")
            lens(.047,.148,-.028-.076*s,.25,.00163,"glint")
            for side in (-1,1):
                lid=[eye(i*.098,side*sqrt(1-(i*.098)**2),.0007) for i in range(-10,11)]
                self.tube(lid,[(.002+.0011*sin(j*pi/20),.0024) for j in range(21)],"tan" if side>0 else "warm",h,7)
                if side>0:
                    self.tube([q+X*.0022-Z*.00102 for q in lid],.00104,"brown",h,5)
            self.tube([skin(s*y,z,.00041) for y,z in [(.023,1.564),(.034,1.56),(.05,1.562),(.063,1.569)]],
                      [.00026,.00073,.00069,.00022],"tan",h,5)
            arch=[skin(s*y,z+.0011*s,.002) for y,z in [(.013,1.593),(.026,1.597),(.043,1.6),(.057,1.599),(.072,1.593)]]
            self.tube(arch,[(.0025,.0026),(.0054,.0037),(.0054,.0037),(.0042,.003),(.0009,.001)],"brown",h,9)
            self.oval((.105,s*.014,1.536),(.013,.012,.009),"cheek",h,13,7)
            self.oval((.113,s*.012,1.532),(.0051,.0064,.0022),"mouth",h,9,5)
            self.tube([skin(s*y,z,.0005) for y,z in [(.024,1.538),(.032,1.53),(.041,1.514)]],
                      [.00048,.00071,.00019],"tan",h,5)
        self.loft([(1.529,.104,0,.009,.009),(1.536,.109,0,.017,.016),(1.544,.11,0,.017,.0157),
                   (1.557,.101,0,.016,.0124),(1.575,.089,0,.0135,.011),(1.593,.085,0,.0118,.014)],
                  "skin",h,16,.88)
        self.oval((.1142,0,1.541),(.0158,.0156,.0098),"warm",h,15,8)
        self.oval((.094,0,1.4987),(.0082,.031,.0072),"lip",h,16,8)
        self.tube([skin(y,z,extra) for y,z,extra in [(-.034,1.504,.0016),(-.023,1.503,.0088),
                   (0,1.503,.011),(.02,1.503,.0088),(.034,1.506,.0016)]],
                  [.0011,.0021,.0016,.0018,.00078],"mouth",h,7)
        # 短髭与收窄的下巴留青，避免在游戏视距变成白胡须轮廓。
        self.tube([skin(y,z,offset) for y,z,offset in [(-.036,1.505,.002),(-.025,1.513,.005),
                   (-.009,1.517,.006),(0,1.515,.0048),(.009,1.517,.006),(.025,1.514,.004),(.036,1.508,.002)]],
                  [.0008,.0032,.0043,.003,.0042,.0032,.0007],"curls",h,8)
        self.loft([(1.438,.058,0,.019,.019),(1.449,.057,0,.032,.029),
                   (1.469,.078,0,.017,.029),(1.481,.084,0,.012,.022),(1.485,.089,0,.009,.012)],
                   "curls",h,14,.81)
        for i in range(-3,4):
            y=i*.007
            self.tube([(.093-.0013*abs(i),y,1.476),(.094-.002*abs(i),y,1.463),
                       (.085-.002*abs(i),y*.77,1.45),(.079,y*.59,1.439+.003*abs(i))],
                      [.003,.0055,.0049,.00086],"brown" if i%2==0 else "curls",h,6)
        for s in (-1,1):
            self.tube([(.003,.091*s,1.598),(.014,.088*s,1.563),(.016,.083*s,1.539)],
                      [(.017,.013),(.014,.009),(.006,.004)],"hair",h,8,up=X)
        # 深色卷发向后束成一小段发尾。发束高低错开，后脑能在跟随镜头下辨认。
        self.loft([(1.556,-.072,0,.059,.085),(1.591,-.056,0,.083,.101),
                   (1.627,-.032,0,.108,.109),(1.67,-.016,0,.11,.109),
                   (1.704,-.017,0,.095,.094),(1.729,-.027,0,.068,.067),(1.74,-.028,0,.027,.026)],
                   "hair",h,26,.95,.014)
        # 额发从一侧斜向后梳，沿后脑自然收尖。分散小卷打破对称的帽形外缘。
        self.loft([(1.622,-.021,0,.105,.103),(1.652,-.019,0,.114,.11),
                   (1.68,-.024,0,.113,.103),(1.711,-.023,0,.086,.091),(1.729,-.034,0,.051,.054)],
                   "hair",h,24,.88,.012,warp=lambda p,j,a:p+Z*(.013*sin(a)-.01*cos(a)))
        for i in range(21):
            a=(i+.07*sin(3*i))*tau/21
            d=X*cos(a)+Y*sin(a)
            left=Z.cross(d)
            z=1.61+.041*cos(a)+.019*sin(2*a)+.003*sin(5*a)
            r=.093+.004*cos(4*a)
            p=V((-.011,0,z))+d*r
            self.tube([p-Z*.018-X*.008,p+.006*d+Z*.008,
                       p+.008*d+Z*.036-left*.015,p+Z*.056-left*.028-d*.011,
                       p+Z*.071-left*.034-d*.038],
                      [.008,.021,.026,.025,.009],("hair","curls","lock","curls","hair")[i%5],h,9)
        for i in range(11):
            t=i/10
            side=(t-.5)*.153
            z=1.634+.031*t-.011*sin(pi*t)
            r=.015+.008*sin(pi*t)
            self.tube([(.06-.008*sin(i),side-.005,z+.009),(.082,side,1.66+.013*t),
                       (.062,side+.027,1.696+.018*sin(pi*t)),(.015,side+.025,1.714+.016*sin(pi*t)),
                       (-.049,side+.013,1.695+.012*sin(pi*t)),(-.108,side*.74,1.652),(-.128,side*.38,1.582)],
                      [.006,r,r+.003,r,r+.001,r*.72,.007],("hair","curls","hair","lock")[i%4],h,10)
        for i in range(7):
            y=.021*(i-3)
            self.tube([(-.052,y,1.68),(-.096,y,1.655+.01*sin(i)),(-.129,.8*y,1.62),
                       (-.143,.51*y,1.573),(-.154,.3*y,1.552)],
                      [.01,.019,.022,.017,.008],"curls" if i%2 else "hair",h,9)
        self.oval((-.133,0,1.568),(.043,.052,.054),"hair",h,16,9)
        for i in range(8):
            a=tau*i/8
            y=.026*sin(a)
            self.tube([(-.139,.63*y,1.569),(-.162,y,1.534),(-.18+.021*cos(a),y*1.25,1.509),
                       (-.184+.021*cos(a),y*1.11,1.476+.013*sin(3*a)),
                       (-.189+.019*cos(a),.83*y,1.449+.017*sin(3*a))],
                      [.012,.012,.021,.017,.004],"curls" if i%3 else "lock",h,8)
        self.oval((-.162,0,1.536),(.034,.042,.041),"hair",h)
        self.tube([(-.149,0,1.558),(-.161,0,1.54)],.043,"tie",h,14)
        self.tube([(-.154,0,1.551),(-.158,0,1.545)],.045,"cord",h,14)
        self.head=False



    def clothing(self):
        def spine(q):
            return lerp_weights(q.z,[(.916,"Hips"),(1.064,"Spine"),(1.182,"Spine1"),(1.324,"Spine2")])
        self.loft([(.801,-.009,0,.1,.159),(.847,-.011,0,.124,.173),(.905,.003,0,.118,.167),
                   (.969,.007,0,.109,.157)],"breeches","Hips",22,.86)
        self.loft([(1.341,-.022,0,.08,.078),(1.413,-.019,0,.066,.058),(1.455,-.014,0,.06,.057),
                  (1.498,-.008,0,.065,.065)],"skin",["Spine2",between("Spine2","Neck",.63),"Neck",between("Neck","Head",.83)])
        # 船用短外套在腰部收束，后肩覆有防磨肩布。背带和开襟沿同一曲面定位，避免硬片悬浮。
        levels=[(.808,-.008,.145,.199),(.819,-.007,.144,.198),(.864,-.002,.135,.183),
                (.921,.003,.119,.169),(.97,.004,.117,.157),(1.004,.005,.121,.16),
                (1.081,.006,.126,.165),(1.154,.003,.139,.183),(1.223,-.004,.144,.202),
                (1.289,-.013,.136,.213),(1.337,-.019,.119,.213),(1.372,-.022,.101,.194),
                (1.4,-.019,.077,.116)]
        def point(y,z,side,lift=0):
            j=max(0,min(len(levels)-2,sum(k[0]<z for k in levels)-1))
            a,b=levels[j],levels[j+1]
            t=max(0,min(1,(z-a[0])/(b[0]-a[0])))
            x,r,w=[v*(1-t)+q*t for v,q in zip(a[1:],b[1:])]
            xx=x+side*(r*max(0,1-(abs(y)/w)**(2/.843))**(.843/2)+lift)
            return V((xx,y,z))

        def hem(p,j,a):
            if j<3:
                z=(1-j*.5)*(.035*max(0,cos(a))**6+.027*max(0,-cos(a))**28+.009*sin(2*a))
                p+=Z*z
            return p
        self.loft([(z,x,0,r,w) for z,x,r,w in levels],"coat",spine,36,.843,warp=hem)
        def patch(coords,side,lift,key,depth=.011):
            self.panel([point(y,z,side,lift) for y,z in coords],(-side*depth,0,0),key,spine)
        def track(coords,side,lift,key,r):
            self.tube([point(y,z,side,lift) for y,z in coords],r,key,spine,6)
        # 整片轻弯的麻衬里，覆盖原有外套中央，领边止于肩带内侧。
        self.loft([(1.155,.129,0,.014,.012),(1.196,.131,0,.014,.029),(1.235,.128,0,.018,.036),
                   (1.285,.112,0,.027,.044),(1.34,.093,0,.026,.054),(1.38,.067,0,.024,.052),(1.404,.049,0,.024,.049)],"linen",spine,18,.621)
        for s in (-1,1):
            route=[(.147,s*.007,1.159),(.146,s*.034,1.216),(.141,s*.043,1.252),
                   (.127,s*.054,1.293),(.112,s*.062,1.34),(.083,s*.064,1.382)]
            self.tube(route,[.007,.011,.011,.011,.012,.01],"back",spine,9)
            self.tube([(x+.008,y+.003*s,z) for x,y,z in route],.0032,"salt",spine,6)
            self.tube([(.084,s*.052,1.374),(.031,s*.078,1.411),(-.038,s*.089,1.411),
                       (-.076,s*.052,1.401),(-.082,0,1.395)],[.013,.019,.015,.015,.011],"linen",spine,8)
            self.tube([(.147,s*.023,1.274),(.151,-s*.02,1.252)],.0024,"cord",spine,5)
            self.tube([(.15,s*.021,1.247),(.153,-s*.016,1.231)],.0022,"cord",spine,5)
            for j in range(4):
                q=point(s*(.074+.009*j),1.057+.061*j,1,.0076)
                self.oval(q,(.0067,.0124,.0124),"bronze",spine,10,6)
                self.oval(q+X*.005,(.0048,.0085,.0085),"gold",spine,9,5)
            # 后背自肩角向内收的错缝肩布和压线。
            for j in range(5):
                t=j/5; t2=(j+1)/5
                y1=s*t*.164; y2=s*t2*.164
                for a,b in ((0,.38),(.38,.69),(.69,1)):
                    def yoke(y,k):
                        low=1.239+.046*(abs(y)/.164)**1.6
                        return (y,low+(1.37-low)*k)
                    patch([yoke(y1,a),yoke(y2,a),yoke(y2,b),yoke(y1,b)],-1,.012,"back",.019)
            seam=[(s*t*.166,1.244+.046*t**1.6) for t in (0,.167,.333,.5,.667,.833,1)]
            track(seam if s<0 else seam[3:],-1,.016,"lining",.0047)
            track([(y,z-.008) for y,z in seam],-1,.006,"shadow",.0024)
            track([(s*.119,1.264),(s*.107,1.171),(s*.096,1.067),(s*.094,.983)],-1,.006,"lining",.003)
            # 低位船衣开衩由扣袢与耐磨贴边收束。
            for side in (-1,1):
                track([(s*.027,.873),(s*.066,.849),(s*.124,.844),(s*.164,.847)],side,.004,"lining",.0028)
        for s in (-1,1):
            self.tube([(-.119,0,1.416),(-.105,s*.068,1.409),(-.055,s*.1,1.395),
                       (.015,s*.113,1.379),(.058,s*.113,1.348)],
                      [(.02,.019),(.027,.021),(.027,.022),(.023,.017),(.011,.011)],
                      "back",spine,10)
        self.tube([point(0,z,-1,.005) for z in (.818,.844,.922,1.063,1.155,1.24)],.0034,"shadow",spine)
        # 挎带跨过左肩，前后都有磨边。按高度切片铺皮，背面在跟随视角仍能读到缝线。
        for face in (-1,1):
            def strip(t,offset=0):
                z=.895+.493*t
                y=-.135+.255*t
                h=.012+.013*max(0,1-abs(t-.75)*6)
                if face<0:
                    h=.009+.017*min(1,max(0,(t-.592)*10))
                elif t>.89:
                    h+=.025*min(1,(t-.89)*14)
                if t<.115: h-=.014*(1-t/.115)
                return point(y+offset,z-.51*offset,face,h)
            coords=[i/24 for i in range(25)]
            rings=[]
            for t in coords:
                a,b=strip(t,-.026),strip(t,.026)
                rings.append([a-X*.005*face,a+X*.005*face,b+X*.005*face,b-X*.005*face])
            self.surface(rings,"hide",spine,False)
            for k in (-1,1):
                path=[strip(t,k*.02)+X*face*.005 for t in coords]
                self.tube(path,.0017,"wax",spine,5)
            a0=strip(.614,-.034)+X*face*.01
            b0=strip(.614,.034)+X*face*.01
            a1=strip(.692,-.034)+X*face*.01
            b1=strip(.692,.034)+X*face*.01
            if face>0:
                for u,v in ((a0,b0),(b0,b1),(a1,b1),(a1,a0)):
                    self.tube([u,v],.0051,"gold",spine,7)
                self.tube([a0.lerp(b0,.5),a1.lerp(b1,.5)],.0032,"bronze",spine)
            else:
                self.panel([a0,b0,b1,a1],(.018,0,0),"wax",spine)
                for t in (.26,.74):
                    self.oval(a0.lerp(a1,.5).lerp(b0.lerp(b1,.5),t),(.005,.005,.005),"bronze",spine,7,5)
        self.tube([(.079,.112,1.366),(.066,.119,1.391),(.029,.12,1.405),(-.037,.126,1.41),
                   (-.087,.117,1.398),(-.128,.111,1.36)],[(.011,.033)]*6,"hide","Spine2",10)
        self.tube([(.093,.071,1.364),(.096,.098,1.353),(.085,.139,1.342)],.009,"wax","Spine2")
        self.oval((.103,.114,1.353),(.007,.008,.008),"gold","Spine2",9,6)
        # 斜缠腰巾、腰带、后腰小袋，收起易在腿部动作中切入的长衣尾。
        self.loft([(.898,.003,0,.14,.19),(.922,.005,0,.144,.194),(.971,.005,0,.14,.183),
                   (1.012,.005,0,.139,.175)],"sash","Hips",28,.827,.007,
                  warp=lambda p,j,a:p+Z*(.012*sin(a+.15)+.004*sin(3*a+.62*j)))
        self.loft([(.871,.002,0,.142,.191),(.88,.002,0,.147,.198),(.921,.002,0,.149,.198),
                   (.932,.002,0,.145,.196)],"wax","Hips",30,.803)
        for y in (-.042,.042):
            self.tube([(.158,y,.875),(.158,y,.927)],.006,"bronze","Hips")
        for z in (.875,.927):
            self.tube([(.158,-.042,z),(.158,.042,z)],.0063,"gold","Hips")
        self.tube([(.166,.04,.9),(.166,-.022,.9)],.0041,"gold","Hips")
        for a in (.51,.89,1.26,1.81,2.4,2.91,-.53,-.82,-1.1,-2.04):
            self.oval((.003+.149*shape(cos(a),.803),.199*shape(sin(a),.803),.9),
                      (.0057,.0057,.0057),"bronze","Hips",8,5)
        self.loft([(.762,-.108,0,.032,.056),(.778,-.118,0,.039,.081),
                   (.852,-.118,0,.048,.083),(.898,-.112,0,.048,.083)],"hide","Hips",14,.65)
        self.panel([(-.168,.074,.884),(-.17,.051,.832),(-.177,0,.815),(-.171,-.059,.832),
                    (-.166,-.077,.882)],(.032,0,.012),"wax","Hips")
        for side in (-1,1):
            self.tube([(-.134,side*.051,.938),(-.151,side*.051,.92),(-.16,side*.051,.888)],
                      [(.009,.014)]*3,"wax","Hips",8,up=X)
        self.oval((-.179,0,.841),(.006,.011,.011),"gold","Hips",9,6)
        self.oval((-.059,.179,.939),(.045,.038,.039),"sash","Hips")
        for j in range(2):
            self.tube([(-.045,.173,.952),(-.075,.211,.916),(-.077-.037*j,.214,.841),
                       (-.064-.079*j,.205,.732+.053*j)],[(.013,.03),(.011,.039),(.009,.034),(.006,.032)],
                      "sash" if not j else "tie","Hips",10,up=Y)



    def arms(self,s,prefix):
        upper,lower,hand=[prefix+n for n in ("Arm","ForeArm","Hand")]
        def weight(q):
            return lerp_weights(abs(q.y),[(.118,"Spine2"),(.18,prefix+"Shoulder"),(.221,upper),
                                (.418,upper),(.511,lower),(.712,lower),(.774,hand)])
        def section(y):
            x=-.015-.024*min(1,max(0,(y-.17)/.3))
            return V((x,y*s,1.359-.148*(y-.13)))
        def sleeve(rows,key,wave=.019,n=18):
            rings=[]
            for j,(y,rx,rz) in enumerate(rows):
                points=[]
                for i in range(n):
                    a=tau*i/n
                    k=1+wave*sin(5*a+.73*j)
                    points.append(section(y)+X*(k*rx*cos(a))+Z*(k*rz*sin(a)))
                rings.append(points)
            self.surface(rings,key,weight)
        sleeve([(.13,.083,.06),(.171,.098,.081),(.205,.105,.088),(.245,.099,.09),(.283,.085,.082),
                (.349,.081,.077),(.388,.083,.071),(.413,.076,.069),(.438,.087,.074),(.462,.076,.069),
                (.486,.069,.069),(.538,.066,.065),(.59,.06,.059),(.65,.054,.051)],"coat",.036,22)
        sleeve([(.541,.076,.072),(.566,.078,.072),(.608,.068,.065),(.635,.066,.062)],"lining")
        sleeve([(.548,.078,.074),(.562,.08,.074)],"salt")
        sleeve([(.599,.071,.069),(.622,.07,.066)],"hide")
        sleeve([(.63,.061,.057),(.653,.059,.053),(.666,.054,.05)],"linen")
        for x in (-1,1):
            self.oval(section(.61)+X*x*.068,(.005,.007,.007),"gold",weight,8,5)
        # 从袖下至腕掌连续过渡。拇指单独绑定，四指各自成型，共享既有动作的 Index 链。
        rows=[(.645,.049,.043),(.682,.041,.038),(.712,.035,.032),(.741,.032,.026),
              (.764,.035,.024),(.79,.042,.025),(.813,.042,.021),(.826,.039,.016)]
        rings=[]
        for y,rx,rz in rows:
            center=section(y)-X*max(0,y-.75)*.177
            rings.append([center+V((rx*cos(i*tau/16),0,rz*sin(i*tau/16))) for i in range(16)])
        self.surface(rings,"skin",weight)
        if s==1:
            sleeve([(.671,.048,.045),(.706,.041,.037)],"wax",.007)
            sleeve([(.689,.047,.041),(.698,.045,.041)],"cord",.009)
        finger=[hand+"Index"+str(i) for i in (1,2,3)]
        for j in range(4):
            start=V((-.021-j*.019,s*.815,1.256))
            f=(.964,1,.93,.79)[j]
            pts=[start+V(((1.5-j)*.0024*t,s*.101*f*t,-.037*f*t**1.56))
                 for t in (0,.164,.398,.676,.906,1)]
            self.tube(pts,[.0105,.0107,.0097,.0094,.0083,.0064],"skin",
                     [hand,between(hand,finger[0],.83),finger[0],finger[1],between(finger[1],finger[2],.8),finger[2]],8)
            self.oval(pts[-2]+V((0,s*.003,.0068)),(.0054,.006,.0022),"nail",finger[2],7,5)
        thumb=[hand+"Thumb"+str(i) for i in (1,2,3)]
        self.tube([(x,s*y,z) for x,y,z in [(-.02,.768,1.262),(-.004,.788,1.26),(.013,.807,1.256),
                   (.023,.836,1.25),(.029,.852,1.247),(.027,.866,1.243)]],
                  [.018,.017,.0147,.0128,.011,.0071],"skin",[hand,thumb[0],thumb[0],thumb[1],thumb[2],thumb[2]],9)

    def legs(self,s,prefix):
        thigh,shin,foot,toe=[prefix+k for k in ("UpLeg","Leg","Foot","ToeBase")]
        def flex(q):
            return lerp_weights(q.z,[(.354,shin),(.552,thigh),(.758,thigh),(.901,"Hips")])
        def sole(q):
            return lerp_weights(q.x,[(.076,foot),(.145,toe)])
        def shoe(q):
            return sole(q) if q.z<.086 else lerp_weights(q.z,[(.086,foot),(.154,shin)])
        def cut(q,j,a):
            return q+Z*(.008*sin(a+.75*j)+.004*cos(3*a-.56*j))
        self.loft([(z,x,y*s,rx,ry) for z,x,y,rx,ry in [
            (.342,-.006,.104,.056,.055),(.395,-.003,.104,.064,.059),(.419,.001,.103,.079,.072),
            (.443,.002,.103,.071,.069),(.464,.006,.101,.08,.071),(.49,.007,.101,.078,.068),
            (.527,.003,.102,.091,.078),(.576,.001,.101,.097,.081),(.669,-.003,.096,.107,.085),
            (.754,-.01,.091,.11,.087),(.819,-.013,.085,.108,.091),(.881,-.01,.082,.109,.085)]],
            "breeches",flex,18,.88,.021,warp=cut)
        # 皮靴沿旧动作的足纵弓铺设，鞋底可随脚趾关节离地。
        def fore(q,j,a):
            return q+Y*s*(-.071*(q.x+.026)+.006*cos(a))
        self.loft([(z,x,.11*s,r,w) for z,x,r,w in [
            (-.00486,.05,.135,.057),(.004,.05,.138,.059),(.02,.05,.139,.06),(.025,.05,.136,.06)]],
            "sole",sole,20,.68,warp=fore)
        self.loft([(z,x,.11*s,r,w) for z,x,r,w in [
            (.016,.05,.137,.059),(.025,.05,.139,.061),(.045,.045,.131,.06),(.061,.022,.109,.056),
            (.088,-.005,.077,.054),(.108,-.014,.068,.053),(.132,-.018,.064,.057),
            (.155,-.019,.059,.053),(.178,-.017,.063,.056),(.21,-.015,.061,.059),
            (.274,-.012,.072,.063),(.343,-.007,.076,.067),(.398,-.006,.076,.065)]],
            "boot",shoe,18,.78,warp=fore)
        self.loft([(.021,.05,.11*s,.14,.061),(.027,.05,.11*s,.14,.061)],
                  "welt",sole,20,.68,warp=fore)
        self.loft([(.337,-.006,.11*s,.079,.073),(.354,-.006,.11*s,.082,.074),
                   (.408,-.006,.11*s,.084,.076)],"wax",shin,18,.83,.007)
        self.loft([(.397,-.006,.11*s,.085,.078),(.409,-.006,.11*s,.085,.078)],
                  "hide",shin,18,.84)
        self.loft([(.14,-.019,.11*s,.07,.063),(.175,-.017,.11*s,.071,.065)],"hide",shoe,18,.84)
        self.oval((.002,.174*s,.16),(.016,.005,.012),"bronze",shin,8,6)
        for j in range(3):
            q=V((.05-.005*j,.11*s,.11+.018*j))
            self.tube([q+V((-.006,-.022,0)),q+V((.005,0,.005)),q+V((-.006,.022,.01))],
                      .0024,"cord",shoe,5)



def main():
    parser=argparse.ArgumentParser()
    parser.add_argument("--source",type=Path,required=True)
    parser.add_argument("--directory",type=Path,required=True)
    parser.add_argument("--preview",action="store_true")
    args=parser.parse_args(sys.argv[sys.argv.index("--")+1:])
    out=args.directory.resolve()
    out.mkdir(parents=True,exist_ok=True)
    if not bpy.app.background or any(out.iterdir()):
        raise ValueError("仅允许后台写入独立空目录")
    bpy.ops.wm.read_factory_settings(use_empty=True)
    bpy.ops.import_scene.fbx(filepath=str(args.source.resolve()),use_image_search=False,use_anim=True)
    scene=bpy.context.scene
    rig=next(o for o in scene.objects if o.type=="ARMATURE")
    original=next(o for o in scene.objects if o.type=="MESH")
    original.name="CompareOnly"
    actions={a.name.split("|")[-1]:a for a in bpy.data.actions}
    rig.data.pose_position="REST"
    bpy.context.view_layer.update()
    obj=Captain().build(rig)
    obj.data.materials[0].name=MODEL+"_coat"
    report=rig_tools.binding(obj,args.source,out)
    report.update({"model":MODEL,"blender":bpy.app.version_string,"poses":{}})
    atlas(out/ATLAS)
    bpy.ops.object.select_all(action="DESELECT")
    rig.select_set(True)
    obj.select_set(True)
    bpy.context.view_layer.objects.active=rig
    fbx=str(out/(MODEL+".fbx"))
    bpy.ops.export_scene.fbx(filepath=fbx,use_selection=True,object_types={"ARMATURE","MESH"},
        apply_unit_scale=True,apply_scale_options="FBX_SCALE_UNITS",add_leaf_bones=False,
        axis_forward="-Z",axis_up="Y",bake_anim=False)
    rig.name="BeforeRig"
    obj.name="BeforeBody"
    for ob in (rig,original,obj):
        ob.hide_render=True
    bpy.ops.import_scene.fbx(filepath=fbx,use_image_search=False,use_anim=False)
    measured=next(o for o in scene.objects if o.type=="ARMATURE" and o!=rig)
    candidate=next(o for o in scene.objects if o.type=="MESH" and o not in (original,obj))
    def hierarchy(o):
        return [(b.name,b.parent and b.parent.name) for b in o.data.bones]
    if hierarchy(measured)!=hierarchy(rig) or len(measured.data.bones)!=48 or len(candidate.data.materials)!=2:
        raise ValueError("回导后骨架或材质漂移")
    if len(candidate.data.loop_triangles)!=len(obj.data.polygons) or not candidate.data.uv_layers:
        raise ValueError("回导面数变化或 UV 丢失")
    for name,frames in [("Idle",[1,49,97,145,193,241]),("Walk",range(1,26)),("Run",range(1,17))]:
        errors=[]
        heights=[]
        for frame in frames:
            play(rig,actions,name,frame)
            play(measured,actions,name,frame)
            after=sample(candidate)
            errors.append(float(np.max(np.linalg.norm(after-sample(obj),axis=1))))
            heights.append(float(after[:,2].max()))
        if max(errors)>.0001:
            raise ValueError(name+" 回导动画误差过大")
        report["poses"][name]={"frames":len(frames),"max_delta_m":max(errors),"head_min_m":min(heights),"head_max_m":max(heights)}
    (out/"captain.json").write_text(json.dumps(report,indent=2)+"\n",encoding="utf-8")
    print("CAPTAIN",report)
    if args.preview:
        # 完全相同的焦距和照明便于比较两个职业的肩宽、侧脸和移动剪影。
        rig_tools.render(scene,candidate,actions,out)
        for source in out.glob("sailor-*.png"):
            source.rename(out/source.name.replace("sailor-","captain-"))


if __name__=="__main__":
    main()

