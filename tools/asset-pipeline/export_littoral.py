"""A07-16. 绿海龟、蝠鲼、金刚鹦鹉、绿鬣蜥和寄居蟹的米制样件。仅依赖 Blender 与随附 NumPy。"""
from pathlib import Path
from math import pi,tau,sin,cos,sqrt
import sys
import json

import numpy as np
import bpy
import bmesh
from mathutils import Vector as V

NAMES=('GreenTurtle','Manta','Macaw','Iguana','HermitCrab')
FILES=('animal_green_turtle_v1','animal_manta_v1','animal_macaw_v1','animal_iguana_v1','animal_hermit_crab_v1')
LENGTH=(1.,2.8,.73,1.1,.09)
SURFACE='animal_littoral_v1'
PHASES=12
# 纵向从吻到尾，b 为横向，h 为高度。变换到 Blender 后，Unity 导入以 +Z 为头向。
SWATCHES=[
'101b24','263c45','9db3af','ecebdb','cae5da','45545c','292726','f7f3e5',
'57432a','88623a','cc9960','deb872','fff0bc','775124','443019','bd8956',
'52693b','859844','9aae61','b4b068','d7c695','33573d','396646','759948',
'd43224','b9201b','f66c2a','f3bf22','176bb1','203b85','248fc3','431f2a',
'b7442b','ec7144','eb9950','9f352d','713758','984067','ca5b69','4b283b',
'51342a','81634b','967051','c9a579','e0d1aa','ebbd87','cb9167','e9b84b',
'769968','6a784a','263f3f','aebf73','efb63e','967429','9eb6b7','41515f',
'121923','242e3a','396174','416372','7ab7b1','b9d9cf','6a8891','c3b5a0']
SHELL=-1
RAY=-2
SCALES=-3


def rgb(hexcode):
    return np.array(list(bytes.fromhex(hexcode)),dtype=float)/255


def atlas(path):
    """切分四区。背甲按五片中盾、两侧各四片肋盾、边缘小盾绘制。"""
    size=512
    rng=np.random.default_rng(9754)
    y,x=np.mgrid[0:size,0:size]/size
    def sound(nx,ny):
        f=rng.normal(0,1,(ny+1,nx+1))
        i=(x*nx).astype(int)
        j=(y*ny).astype(int)
        u=x*nx-i
        v=y*ny-j
        return ((1-u)*f[j,i]+u*f[j,i+1])*(1-v)+((1-u)*f[j+1,i]+u*f[j+1,i+1])*v
    def over(a,b,t):
        t=np.clip(t,0,1)[:,:,None]
        return (1-t)*a+t*b
    grain=sound(160,160)
    marks=sound(33,27)
    wide=sound(9,15)
    pixels=np.ones((size*2,size*2,4),dtype=np.float32)
    # 甲片边界沿背甲椭圆周向分布，中央龟甲的放射状条纹不重复贴片。
    sx,sy=(x-.5)*2,(y-.5)*2
    sx=sx+.006*marks
    sy=sy+.005*marks
    points=[(-.72,0),(-.36,0),(0,0),(.36,0),(.72,0)]
    points+=[(u,s*(.546-.281*u*u)) for s in (-1,1) for u in (-.554,-.188,.188,.554)]
    points+=[(.961*cos(i*tau/26),.956*sin(i*tau/26)) for i in range(26)]
    m1=np.full_like(x,9.)
    m2=np.full_like(x,9.)
    tx=np.zeros_like(x)
    ty=np.zeros_like(x)
    var=np.zeros_like(x)
    for k,(a,b) in enumerate(points):
        d=np.hypot(1.18*(sx-a),sy-b)
        ok=d<m1
        m2=np.where(ok,m1,np.minimum(d,m2))
        m1=np.minimum(d,m1)
        tx=np.where(ok,sx-a,tx)
        ty=np.where(ok,sy-b,ty)
        var=np.where(ok,.5+.5*sin(k*2.17),var)
    ridge=m2-m1
    rays=np.sin(np.arctan2(tx,ty)*18+wide*1.5)
    colour=over(rgb('63512f'),rgb('c78a41'),.51+.21*marks+.17*wide+.11*rays+.16*grain)
    colour=over(colour,rgb('475436'),.38*var+.17*marks)
    colour=over(colour,rgb('e0b761'),(.058-ridge)*17)
    colour=over(colour,rgb('392e1c'),(.022-ridge)*78)
    pixels[:size,:size,:3]=np.clip(colour,0,1)
    # 蝠鲼背部白色肩斑、碎斑和中缝。
    u=x*.686
    b=np.abs((y-.5)*1.6)
    edge=.151+.35*b+.018*wide
    saddle=(np.minimum(.29-b,b-.074)-.018*marks)*38
    stripe=np.clip(1-np.abs((u-edge)/(.034+.108*b)),0,1)*np.clip(saddle,0,1)
    manta=over(rgb('142c3d'),rgb('34576b'),.38+.25*wide+.19*marks+.11*grain)
    manta=over(manta,rgb('cfdfd6'),stripe*1.5)
    manta=over(manta,rgb('9baeb2'),(marks+.7*grain-2.37)*.55*(u>.34))
    pixels[:size,size:,:3]=np.clip(manta,0,1)
    # 细鳞与环带。
    scales=np.cos((28*y+np.sin(x*tau*21)*.24)*tau)*np.sin(x*42*pi)
    bands=np.clip(np.sin(13*x*tau+wide*.37)+.23,0,1)
    green=over(rgb('698648'),rgb('bbca6b'),.44+.18*wide+.17*marks+.19*scales)
    green=over(green,rgb('274f40'),bands*.68)
    pixels[size:,:size,:3]=green
    for i,code in enumerate(SWATCHES):
        row,col=divmod(i,8)
        patch=sound(55,40)[0:64,0:64]
        pixels[512+64*row:576+64*row,512+64*col:576+64*col,:3]=np.clip(rgb(code)*(1+.054*patch[:,:,None]),0,1)
    image=bpy.data.images.new(SURFACE+'_albedo',width=1024,height=1024,alpha=False)
    image.pixels.foreach_set(pixels.ravel())
    image.file_format='PNG'
    image.filepath_raw=str(path/(SURFACE+'_albedo.png'))
    image.save()
    image.pack()
    material=bpy.data.materials.new(SURFACE)
    material.use_nodes=True
    shader=material.node_tree.nodes.get('Principled BSDF')
    shader.inputs['Roughness'].default_value=.45
    shader.inputs['Coat Weight'].default_value=.13
    shader.inputs['Coat Roughness'].default_value=.31
    tex=material.node_tree.nodes.new('ShaderNodeTexImage')
    tex.image=image
    tex.location=(-540,0)
    material.node_tree.links.new(tex.outputs[0],shader.inputs['Base Color'])
    return material


class Animal:
    def __init__(self,kind):
        self.k=kind
        self.v=[]
        self.f=[]
        self.c=[]
        self.labels=[]
        self.tags={}

    def loft(self,tag,rings,paint):
        count=len(rings)
        n=len(rings[0])
        start=len(self.v)
        for ring in rings:
            assert len(ring)==n
            for p in ring:
                self.v.append(tuple(p))
                self.labels.append(tag)
        self.tags.setdefault(tag,[]).extend(range(start,len(self.v)))
        for i in range(count-1):
            for j in range(n):
                a=start+n*i+j
                b=start+n*i+(j+1)%n
                self.f.append((a,b,b+n,a+n))
                self.c.append(paint(i,j) if callable(paint) else paint)
        end=start+n*(count-1)
        for i,j in ((start,0),(end,count-2)):
            self.f.append(tuple(range(i,i+n)))
            self.c.append(paint(j,0) if callable(paint) else paint)

    def body(self,tag,stations,paint,n=14):
        self.loft(tag,[[(u,b*cos(tau*j/n),h+(d if j<=n//2 else a)*sin(tau*j/n))
                       for j in range(n)] for u,b,h,d,a in stations],paint)

    def cross(self,tag,stations,paint,n=12):
        # 横截面按前缘和后缘构造，中心随肩胛、肘和翼尖改变。
        self.loft(tag,[[((front+rear)*.5+(rear-front)*.5*cos(tau*i/n),b,h+thick*sin(tau*i/n))
                  for i in range(n)] for b,front,rear,h,thick in stations],paint)

    def oval(self,tag,c,r,paint,n=8):
        self.loft(tag,[[(c[0]+r[0]*cos(tau*i/n)*cos(phi),c[1]+r[1]*sin(tau*i/n)*cos(phi),
            c[2]+r[2]*sin(phi)) for i in range(n)] for phi in (-1.35,-.63,0,.63,1.35)],paint)

    def tube(self,tag,path,radii,paint,n=7,flat=1):
        rings=[]
        path=[V(p) for p in path]
        right=None
        for i,p in enumerate(path):
            tangent=(path[min(i+1,len(path)-1)]-path[max(i-1,0)]).normalized()
            if right is None:
                right=tangent.cross(V((0,0,1)))
                if right.length<.001:right=tangent.orthogonal()
                right.normalize()
            else:
                right=(right-tangent*right.dot(tangent)).normalized()
            up=right.cross(tangent)
            r=radii[i] if isinstance(radii,(list,tuple)) else radii
            rings.append([p+r*(cos(tau*j/n)*right+sin(tau*j/n)*up*flat) for j in range(n)])
        self.loft(tag,rings,paint)

    def eye(self,tag,c,r,side,iris=47):
        x,y,z=c
        self.oval(tag,c,(r*1.34,r*.51,r*1.19),1,10)
        self.oval(tag,(x,y+r*.36*side,z),(r,r*.50,r*.94),iris,10)
        self.oval(tag,(x-r*.17,y+r*.62*side,z),(.66*r,.32*r,.717*r),0,9)
        self.oval(tag,(x-r*.40,y+r*.91*side,z+r*.25),(.12*r,.067*r,.114*r),7,5)

    def turtle(self):
        # 圆滑背甲、薄腹甲、鳞纹头颈、前长后短两对鳍足。
        rings=[]
        for i in range(14):
            angle=-1.51+i*3.02/13
            r=cos(angle)
            ring=[]
            for j in range(40):
                a=tau*j/40
                u=.546+.424*r*cos(a)
                b=.31*r*sin(a)*(1-.146*cos(a))
                h=.187*sin(angle) if angle>=0 else .083*sin(angle)
                ring.append((u,b,h-.01*cos(a)*r))
            rings.append(ring)
        self.loft('Carapace',rings,lambda i,j:SHELL if i>=6 else (10 if i==5 else 20))
        self.tube('Rim',[(.546+.424*cos(a),.31*sin(a)*(1-.146*cos(a)),-.012*cos(a))
                  for a in np.linspace(0,tau-.012,61)],.0088,lambda i,j:11 if i%5 else 9,6)
        self.body('Head',[(0,.024,.014,.014,.022),(.017,.056,.018,.040,.037),
            (.047,.082,.019,.057,.052),(.083,.093,.016,.066,.067),(.124,.088,.010,.058,.068),
            (.162,.073,.0,.042,.055),(.235,.082,-.017,.038,.048)],lambda i,j:17 if j<8 else 20,16)
        self.body('Head',[(.002,.025,.004,.016,.012),(.022,.064,-.004,.023,.027),
            (.051,.074,-.017,.010,.031),(.067,.054,-.025,.008,.02)],lambda i,j:11 if j>7 else 20,14)
        self.tube('Tail',[(.843,0,-.035),(.966,0,-.04),(.999,0,-.033)],[.044,.018,.003],16,9,.82)
        for s in (-1,1):
            self.eye('Head',(.066,s*.084,.034),.0145,s,10)
            self.oval('Head',(.013,s*.028,.044),(.008,.005,.003),1,6)
            self.tube('Head',[(.009,s*.04,-.006),(.028,s*.062,-.008),(.062,s*.078,-.021),(.095,s*.083,-.016)],.002,8,5)
            self.oval('Head',(.068,s*.025,.073),(.035,.022,.004),16,7)
            for i in range(5):
                self.oval('Head',(.097+.011*i,s*(.088-.002*i),.011+.026*sin(i*2)),
                    (.009,.005,.009),16 if i%2 else 19,6)
            tag='Front'+str(s)
            self.cross(tag,[(s*b,a,c,h,r) for b,a,c,h,r in
                [(.126,.196,.38,-.022,.042),(.21,.188,.34,-.036,.036),(.269,.188,.343,-.045,.031),
                 (.342,.219,.379,-.063,.024),(.424,.28,.423,-.091,.018),(.493,.365,.457,-.115,.014),
                 (.538,.452,.484,-.133,.008),(.542,.478,.486,-.134,.003)]],
                lambda i,j:20 if j>=6 else (16 if j in (0,5) else 17))
            for i in range(8):
                t=i/8
                self.oval(tag,(.236+.187*t*t,s*(.225+.284*t),-.014-.104*t*t),
                        (.025-.011*t,.015,.004),16 if i%2 else 19,6)
            self.cross('Rear'+str(s),[(s*b,a,c,h,r) for b,a,c,h,r in
                [(.11,.67,.84,-.029,.04),(.196,.724,.907,-.042,.027),
                 (.243,.803,.933,-.061,.012),(.261,.863,.919,-.06,.006)]],
                lambda i,j:17 if j<6 else 20)

    def manta(self):
        sections=[(.0,.085,.612,.004,.083),(.058,.082,.594,.009,.081),
             (.104,.083,.532,.006,.061),(.152,.108,.48,.004,.045),(.238,.154,.429,.006,.032),
             (.324,.210,.407,.001,.024),(.448,.269,.419,-.008,.017),
             (.536,.325,.445,-.015,.014),(.635,.407,.483,-.005,.011),
             (.689,.461,.517,.007,.007),(.72,.515,.526,.018,.003)]
        strips=[(-b,a,c,h,r) for b,a,c,h,r in reversed(sections[1:])]+sections
        self.cross('Disc',strips,lambda i,j:RAY if j<12 else (2 if j in (12,23) else 4),24)
        self.tube('Tail',[(.516,0,0),(.64,0,.003),(.76,.014,.001),(.895,.008,-.013),(.999,0,-.012)],
                  [.024,.013,.008,.006,.002],56,7)
        self.body('Head',[(.071,.059,.01,.016,.024),(.097,.11,.008,.042,.05),
            (.145,.139,.004,.061,.056),(.208,.13,.002,.053,.047)],lambda i,j:57 if j<8 else 4,16)
        self.oval('Head',(.077,0,.004),(.017,.095,.019),0,14)
        self.tube('Head',[(.069+.017*(i/6)**2,i*.0147,.023-.016*(i/6)**2) for i in range(-6,7)],.004,2)
        for s in (-1,1):
            self.eye('Head',(.111,.132*s,.024),.010,s,60)
            self.tube('Horn',[(.141,s*.1,-.003),(.107,s*.124,-.026),(.063,s*.143,-.032),
                 (.023,s*.129,-.026),(.004,s*.099,-.015)],[.024,.027,.024,.015,.005],lambda i,j:58 if j<6 else 4,12,.60)
            for i in range(5):
                u=.167+.026*i
                self.tube('Gill',[(u-.006*sin(pi*j/4),s*(.034+.021*j),-.081+.024*j/4)
                    for j in range(5)],.003,57,5)
            for j in range(8):
                self.oval('Belly',(.333+.039*(j%3),s*(.064+.029*(j//3)),-.073+.008*(j%3)),(.008,.007,.002),57,6)
        self.tube('Keel',[(.49,0,.031),(.553,0,.076),(.585,0,.083)],[.036,.015,.002],57,8,.66)

    def macaw(self):
        # 绯红、暖黄与钴蓝三级覆羽。肩、腕与指状初级飞羽分别沿弧线收放。
        self.body('Body',[(.119,.027,.061,.037,.034),(.151,.056,.049,.049,.066),
            (.21,.081,.019,.069,.086),(.27,.087,.002,.078,.094),(.348,.077,-.012,.069,.075),
            (.427,.058,-.018,.048,.049),(.492,.042,-.024,.029,.03)],lambda i,j:24 if i<4 else 25,16)
        self.oval('Head',(.127,0,.074),(.082,.076,.078),24,14)
        self.body('Beak',[(.001,.004,.044,.009,.009),(.012,.021,.067,.019,.027),
            (.032,.038,.075,.032,.028),(.054,.045,.076,.035,.041),(.082,.047,.076,.031,.037)],
            lambda i,j:6 if i<1 or (i==1 and j>=6) else 12,12)
        self.oval('Beak',(.059,0,.041),(.04,.037,.021),0,10)
        for i in range(-3,4):
            b=i*.011
            extent=1.-abs(i)*.082
            self.tube('Tail',[(.415,b,-.021),(.557,b*1.52,-.039),(.71-abs(i)*.018,b*2.21,-.062),
                (extent,b*2.62,-.091+abs(i)*.005)], [.013,.017,.015,.0018],24 if abs(i)<2 else (28 if abs(i)==2 else 29),6,.33)
        for s in (-1,1):
            self.oval('Head',(.109,s*.064,.068),(.056,.015,.042),7,12)
            self.eye('Head',(.098,.078*s,.079),.0105,s,12)
            for j in range(3):
                self.tube('Head',[(.107+.012*t,s*(.078-.001*t),.066+.006*j-.001*t) for t in range(4)],
                          .001,25,5)
            self.oval('Beak',(.046,s*.032,.097),(.005,.004,.003),8,7)
            self.cross('Wing',[(s*b,a,c,z,r) for b,a,c,z,r in
                [(.052,.181,.415,.012,.047),(.098,.189,.431,.022,.05),(.163,.214,.441,.029,.041),
                 (.229,.205,.442,.029,.035),(.292,.174,.416,.024,.027),
                 (.351,.174,.336,.02,.019),(.395,.201,.309,.013,.012),
                 (.467,.242,.422,.006,.007)]],lambda i,j:24 if i<4 else (27 if i==4 else 28))
            for i in range(12):
                t=i/11
                w=.086+.288*t
                a=.234-.027*sin(pi*t)
                length=.255-.090*t
                for k,(col,depth,top) in enumerate(((29,1.01,.0),(28,.87,.01),(27,.68,.022),(24,.40,.041))):
                    radius=.018+.006*(1-t)
                    self.tube('Wing',[(a,w*s,.025+top),(a+depth*length*.60,s*(w+.018),.022+top),
                        (a+depth*length*.904,s*(w+.034),.013+top),(a+depth*length,s*(w+.04),.005+top)],
                        [radius,radius,radius*.71,.003],col,6,.32)
            for i in range(11):
                t=i/10
                a=.193+.121*t
                u=.321+.225*t
                span=.718-.209*t**1.65
                self.tube('Wing',[(a,.333*s,.017),(a+.033,s*.443,.021),
                    (u-.035,s*(span-.051),.019-.054*t),(u,s*span,.012-.061*t)],
                    [.025,.035,.024,.005],lambda k,j: 29 if k==2 else (30 if i<3 else 28),7,.32)
            self.tube('Talons',[(.328,s*.042,-.052),(.366,s*.036,-.092),(.4,s*.034,-.096)],
                      [.016,.010,.005],55,7)
            for j in (-1,0,1):
                self.tube('Talons',[(.379,s*.034,-.091),(.389+j*.029,s*(.037+.007*j),-.104),
                              (.405+j*.031,s*(.04+.01*j),-.093)],[.005,.004,.001],0,5)

    def iguana(self):
        self.body('Torso',[(.052,.022,.112,.018,.013),(.096,.042,.104,.028,.026),
            (.162,.047,.092,.032,.034),(.21,.055,.083,.043,.042),(.292,.064,.077,.044,.047),
            (.341,.054,.074,.04,.034),(.393,.043,.067,.034,.033),(.492,.034,.054,.027,.026),
            (.586,.023,.039,.020,.018),(.719,.014,.021,.011,.013),(.873,.008,.012,.008,.009),
            (1.,.002,.009,.002,.003)],lambda i,j:SCALES if j<8 or i>5 else 19,16)
        self.body('Head',[(0,.012,.109,.009,.009),(.012,.025,.115,.017,.022),
            (.04,.04,.127,.026,.034),(.081,.047,.127,.032,.043),
            (.124,.049,.11,.027,.031),(.148,.034,.103,.022,.026)],lambda i,j:17 if j<8 else 19,16)
        self.tube('Dewlap',[(.046,0,.101),(.07,0,.089),(.083,0,.059),(.098,0,.045),(.102,0,.038)],
                  [.011,.031,.025,.011,.002],lambda i,j:52 if i<2 else 26,8,.27)
        # 颈背棘列逐步变短。
        for i in range(29):
            t=i/28
            x=.099+.585*t
            z=np.interp(x,[.099,.135,.20,.28,.35,.40,.50,.59,.70],[.135,.121,.119,.116,.104,.093,.076,.054,.03])
            top=.052*(1-t)**1.32+.011
            self.tube('Spine',[(x,0,z-.009),(x+.005,0,z+.007),(x+.023,0,z+top)],
                [.012,.008,.0011],lambda k,j:16 if k==0 else 51,6,.59)
        for sign in (-1,1):
            self.eye('Head',(.049,.04*sign,.139),.0085,sign,52)
            self.oval('Head',(.094,.047*sign,.108),(.014,.006,.015),20,10)
            self.oval('Head',(.099,.05*sign,.131),(.008,.004,.008),21,8)
            self.oval('Head',(.014,.024*sign,.12),(.004,.002,.003),0,6)
            self.tube('Head',[(.004,.015*sign,.107),(.023,.035*sign,.107),(.059,.045*sign,.108),
                (.079,.047*sign,.109)],.0013,8,5)
            for j in range(5):
                self.oval('Head',(.058+j*.005,.046*sign,.122+sin(j)*.004),(.002,.002,.002),23,5)
            for front,x in ((True,.162),(False,.36)):
                tag=('Fore' if front else 'Hind')+str(sign)
                if front:
                    leg=[(x,.036,.089),(.19,.108,.067),(.129,.121,.025),(.122,.119,.012)]
                else:
                    leg=[(x,.032,.068),(.299,.111,.064),(.388,.116,.026),(.376,.129,.012)]
                leg=[(u,b*sign,z) for u,b,z in leg]
                self.tube(tag,leg,[.023,.018,.012,.008],22 if front else 16,8)
                self.oval(tag,leg[1],(.017,.019,.017),17,7)
                for i in range(5):
                    start=V(leg[-1])
                    angle=-.44+.39*i
                    tip=start+V((-(.047-.008*abs(i-2))*cos(angle),sign*.046*sin(angle),-.008))
                    self.tube(tag,[start,(start+tip)*.5,tip],[.0037,.003,.0012],18,5)
                    self.tube(tag,[tip,tip+V((-.005,0,-.003))],[.002,.0006],8,5)

    def crab(self):
        # 螺壳由自大至小的对数螺旋绕倾斜壳轴放样，左侧大螯收护壳口。
        rings=[]
        for i in range(82):
            t=i/81
            a=t*2.61*tau-1.2
            r=.31*(1-t)**1.37+.012
            radius=.163*(1-t)**1.22+.012
            center=V((.589+radius*sin(a),-.037+.358*t,.394+radius*cos(a)))
            tangent=V((sin(a),0,cos(a)))
            ring=[]
            for j in range(16):
                q=j*tau/16
                rib=1+.026*cos(7*q+2*a)
                ring.append(center+radius*.26*V((0,1,0))+r*rib*(cos(q)*tangent+sin(q)*V((0,1,0))))
            rings.append(ring)
        self.loft('Shell',rings,lambda i,j:(45 if i%6==0 else (40,42,43,41,45,43,41,43)[j%8]))
        self.oval('Shell',(.415,-.015,.235),(.144,.221,.139),40,12)
        self.oval('Face',(.275,-.017,.226),(.173,.183,.118),33,10)
        for s in (-1,1):
            self.tube('Face',[(.241,s*.071,.242),(.142,s*.085,.331),(.123,s*.104,.382)],
                    [.035,.023,.016],34,7)
            self.oval('Face',(.123,s*.104,.39),(.036,.031,.046),0,8)
            self.oval('Face',(.103,s*.091,.41),(.012,.012,.013),7,5)
            self.tube('Face',[(.202,s*.069,.212),(.112,s*.099,.29),(.026,s*.185,.36),(-.04,s*.26,.359)],
                      [.009,.007,.004,.002],46,5)
            for i in range(2):
                tag='Leg'+str(s)+'_'+str(i)
                x=.352+i*.156
                self.tube(tag,[(x,s*.085,.214),(x-.033,s*.269,.27),(x-.109+i*.136,s*.39,.296),
                              (x-.17+i*.21,s*.48,.164),(x-.188+i*.25,s*.497,.018)],
                          [.047,.049,.039,.031,.011],lambda k,j:33 if k<3 else 40,7)
                self.oval(tag,(x-.109+i*.136,s*.39,.296),(.041,.053,.049),34,7)
            tag='Claw'+str(s)
            large=s<0
            self.tube(tag,[(.302,s*.131,.218),(.262,s*.271,.186),(.142,s*.289,.167)],
                      [.062,.067,.048],32,8)
            r=.122 if large else .077
            self.oval(tag,(.106,s*.287,.161),(r*1.11,r*.80,r),37 if large else 33,10)
            for d in (-1,1):
                self.tube(tag,[(.077,s*.284,.16+d*r*.43),(.052-r*.69,s*.26,.16+d*r*.62),
                    (.034-r*1.11,s*.22,.17+d*r*.12)],[r*.54,r*.33,r*.09],
                    lambda k,j:38 if large and k==0 else (36 if large else 32),8)
            for j in range(5):
                self.oval(tag,(.112+.067*cos(j*1.22),s*(.284+r*.77),.174+.041*sin(j*1.22)),
                        (.011,.009,.012),38 if large else 45,5)

    def prepare(self):
        (self.turtle,self.manta,self.macaw,self.iguana,self.crab)[self.k]()
        self.raw=np.array(self.v)
        self.lo=self.raw[:,0].min()
        self.scale=LENGTH[self.k]/np.ptp(self.raw[:,0])
        self.parts={k:np.array(index) for k,index in self.tags.items()}

    def bend(self,coords,mask,phase,hinge,tip,strength,lag):
        # 对翼展方向的单位切向积分，保留展翼弧长，末端相位略晚于近端。
        rows=np.linspace(0,1,97)
        angle=strength*(.29+.71*rows**.62)*np.cos(phase-lag*rows)
        def integral(w):
            return np.r_[0,np.cumsum((w[1:]+w[:-1])*(tip-hinge)/192)]
        span=integral(np.cos(angle))
        elevation=integral(np.sin(angle))
        b=coords[:,1]
        u=np.clip((abs(b)-hinge)/(tip-hinge),0,1)
        shift=np.interp(u,rows,span)-(abs(b)-hinge)
        ok=mask&(abs(b)>hinge)
        coords[ok,1]+=np.sign(b[ok])*shift[ok]
        coords[ok,2]+=np.interp(u[ok],rows,elevation)

    def pose(self,mode,phase=0):
        c=self.raw.copy()
        u,b,h=self.raw.T
        a=tau*phase
        labels=np.array(self.labels)
        step=mode=='Stroke'
        rest=mode=='Rest'
        if self.k==0:
            for s in (-1,1):
                front=self.parts['Front'+str(s)]
                rear=self.parts['Rear'+str(s)]
                if step:
                    self.bend(c,labels=='Front'+str(s),a,.173,.546,.89,1.16)
                    c[front,0]+=.083*sin(a)*np.clip((abs(b[front])-.17)/.379,0,1)
                    c[rear,2]+=.021*sin(a+.51*s)
                elif mode in ('Crawl','Rest'):
                    stride=0. if rest else sin(a)*s
                    lift=0. if rest else cos(a)*s
                    c[front,2]=h[front]*.47-.017
                    c[front,2]+=.049*max(0,lift)*np.clip((abs(b[front])-.13)/.42,0,1)
                    c[front,0]+=(.07+.167*stride)*np.clip((abs(b[front])-.173)/.37,0,1)
                    c[rear,2]=h[rear]*.56-.041+.022*max(0,-lift)
                    c[rear,0]-=.033*stride
            if mode in ('Crawl','Rest'):
                c[:,2]-=c[:,2].min()
            elif step:
                c[self.parts['Head'],2]+=.005*sin(a)
        elif self.k==1 and step:
            self.bend(c,labels=='Disc',a,.135,.72,1.089,1.33)
            c[:,2]+=.021*np.sin(a-5*u)*np.clip((u-.3)/.32,0,1)
            c[:,1]+=.038*np.sin(a-u*5)*np.clip((u-.56)/.44,0,1)
        elif self.k==2:
            if step:
                self.bend(c,labels=='Wing',a,.084,.72,1.294,1.08)
                c[self.parts['Tail'],2]+=.025*np.cos(a)*np.clip((u[self.parts['Tail']]-.43)/.5,0,1)
            elif mode in ('Rest','FoldedGround'):
                w=self.parts['Wing']
                t=np.clip((np.abs(b[w])-.06)/.66,0,1)
                c[w,0]=.218+(u[w]-.226)*.63+.292*t
                c[w,1]=np.sign(b[w])*(.074+.014*sin(1)*np.sin(pi*t)-.044*t*t+h[w]*.28)
                c[w,2]=.052-(u[w]-.18)*.5-.039*t
                # 栖枝时长尾低于枝面。平地停栖时身体前倾，尾羽向后展开。
                angle=1.026 if rest else .456
                head=np.isin(labels,['Head','Beak'])
                neck=.066-angle
                dx=c[head,0]-.169
                dz=c[head,2]-.048
                c[head,0]=.169+dx*cos(neck)+dz*sin(neck)
                c[head,2]=.048-dx*sin(neck)+dz*cos(neck)
                dx=c[:,0]-.346
                dz=c[:,2]-.012
                c[:,0]=.50+dx*cos(angle)+dz*sin(angle)
                c[:,2]=-dx*sin(angle)+dz*cos(angle)
                c[:,2]-=c[self.parts['Talons'],2].min()
                if not rest:
                    # 脚趾之外的部件不接触地面，避免把原本下垂的尾羽插到沙里。
                    j=self.parts['Tail']
                    s=np.clip((u[j]-.415)/.585,0,1)
                    c[j,0]=.561+.588*s
                    c[j,2]=.019+.041*(1-s)**2+.015*s**3+(h[j]+.021+.07*s)*.45
                    c[w,0]=.50+(c[w,0]-.50)*.74
                    c[w,2]=.026+.5*(c[w,2]+np.sqrt(c[w,2]**2+.00048))
                    c[self.parts['Body'],2]=np.maximum(.013,c[self.parts['Body'],2])
                else:
                    c[w,2]=np.maximum(c[w,2],-.117+.008*(c[w,0]-.34))
        elif self.k==3:
            if step:
                c[:,1]+=.074*np.sin(a-u*6)*np.clip((u-.23)/.78,0,1)
                for s in (-1,1):
                    for leg in ('Fore','Hind'):
                        j=self.parts[leg+str(s)]
                        t=np.clip((.069-h[j])/.064,0,1)
                        side=s if leg=='Fore' else -s
                        c[j,0]+=.031*sin(a)*side*t
                        c[j,2]+=.016*max(0,cos(a)*side)*t
            elif mode=='Alert':
                c[:,2]+=.044*np.clip((.235-u)/.235,0,1)**1.26*(h>.032)
            elif rest:
                c[:,2]-=.022*np.clip((h-.023)/.069,0,1)
                c[:,1]+=.044*np.clip((u-.57)/.44,0,1)
            c[:,2]-=c[:,2].min()
        elif self.k==4:
            if step:
                for s in (-1,1):
                    for i in (0,1):
                        limb=self.parts['Leg'+str(s)+'_'+str(i)]
                        weight=np.clip((abs(b[limb])-.135)/.35,0,1)
                        sign=s*(i*2-1)
                        c[limb,0]+=.054*sin(a)*sign*weight
                        c[limb,2]+=.063*max(0,cos(a)*sign)*weight
                    claw=self.parts['Claw'+str(s)]
                    c[claw,2]+=.016*cos(a)*s
                    c[claw,0]+=.017*sin(a)*s
            if rest:
                shell=labels=='Shell'
                for j in np.where(~shell)[0]:
                    target=np.array((.463,0,.251))
                    c[j]=target+(c[j]-target)*(.43 if labels[j].startswith('Claw') else .26)
            c[:,2]-=c[:,2].min()
        return np.column_stack((-c[:,1],c[:,0]-self.lo-LENGTH[self.k]/self.scale*.5,c[:,2]))*self.scale

    def build(self,material):
        self.prepare()
        k=self.k
        points=self.pose('Basis')
        data=bpy.data.meshes.new(FILES[k])
        data.from_pydata(points.tolist(),[],self.f)
        data.update()
        layer=data.uv_layers.new(name='UVMap')
        for face,index in zip(data.polygons,self.c):
            n=len(face.vertices)
            vs=[self.v[i] for i in face.vertices]
            if index<0 and (n==4 or index==SHELL):
                mapped=[]
                for u,b,h in vs:
                    if index==SHELL:uv=(.25+(u-.546)*.562,.25+.749*b)
                    if index==RAY:uv=(.5+u*.729,.25+b*.3125)
                    if index==SCALES:uv=(.018+.466*u,.75+h*1.19)
                    mapped.append(uv)
                a,b,c,d=[V(p) for p in mapped[:4]]
                if min(abs((b-a).cross(c-a)),abs((b-c).cross(d-c)),abs((b-a).cross(d-a)),abs((a-d).cross(c-d)))<1e-10:
                    index=16 if index==SCALES else (8 if index==SHELL else 57)
            if index>=0 or (n!=4 and index!=SHELL):
                if index<0:index=21
                q,r=divmod(index,8)
                mapped=[(.5+(r+.50+.316*cos(tau*j/n))/16,.5+(q+.50+.316*sin(tau*j/n))/16) for j in range(n)]
            for i,uv in zip(face.loop_indices,mapped):layer.data[i].uv=uv
            face.use_smooth=self.labels[face.vertices[0]] not in ('Wing','Spine','Talons','Shell')
        bm=bmesh.new()
        bm.from_mesh(data)
        bmesh.ops.triangulate(bm,faces=list(bm.faces))
        bmesh.ops.recalc_face_normals(bm,faces=list(bm.faces))
        assert all(e.is_manifold for e in bm.edges)
        assert all(f.calc_area()>1e-14 for f in bm.faces)
        bm.to_mesh(data)
        bm.free()
        data.update()
        obj=bpy.data.objects.new(FILES[k],data)
        bpy.context.scene.collection.objects.link(obj)
        data.materials.append(material)
        for label,ids in self.tags.items():obj.vertex_groups.new(name=label).add(ids,1.,'REPLACE')
        obj.shape_key_add(name='Basis')
        self.keys=[('Stroke%02d'%i,self.pose('Stroke',i/PHASES)) for i in range(PHASES)]
        self.keys.append(('Rest',self.pose('Rest')))
        if k==0:
            self.keys.extend([('Crawl%02d'%i,self.pose('Crawl',i/6)) for i in range(6)])
        if k==2:self.keys.append(('FoldedGround',self.pose('FoldedGround')))
        if k==3:self.keys.append(('Alert',self.pose('Alert')))
        for name,target in self.keys:
            state=obj.shape_key_add(name=name,from_mix=False)
            state.data.foreach_set('co',target.astype(np.float32).ravel())
        self.posed=np.stack([points]+[pose for label,pose in self.keys])
        return obj


def generate(root):
    bpy.ops.wm.read_factory_settings(use_empty=True)
    sc=bpy.context.scene
    sc.render.threads_mode='FIXED'
    sc.render.threads=2
    sc.unit_settings.system='METRIC'
    material=atlas(root/'game/Assets/Art/Textures/Animals')
    reports={}
    for k,name in enumerate(NAMES):
        shape=Animal(k)
        obj=shape.build(material)
        bpy.ops.object.select_all(action='DESELECT')
        obj.select_set(True)
        bpy.context.view_layer.objects.active=obj
        bpy.context.view_layer.update()
        path=root/'game/Assets/Art/Models/Animals'/(FILES[k]+'.fbx')
        if '--macaw-only' not in sys.argv or k==2:
            bpy.ops.export_scene.fbx(filepath=str(path),use_selection=True,use_mesh_modifiers=False,
            object_types={'MESH'},apply_unit_scale=True,apply_scale_options='FBX_SCALE_UNITS',
            bake_space_transform=True,axis_forward='-Z',axis_up='Y',bake_anim=False,path_mode='STRIP')
        np.savez_compressed(root/'temp'/(name+'.npz'),vertices=shape.posed)
        extent=np.ptp(shape.posed[0],axis=0)
        report={'length_m':float(extent[1]),'width_m':float(extent[0]),'height_m':float(extent[2]),
                'vertices':len(shape.v),'triangles':len(obj.data.loop_triangles),'groups':list(shape.tags),
                'keys':[key for key,pose in shape.keys],'min':shape.posed.min(axis=(0,1)).tolist(),
                'max':shape.posed.max(axis=(0,1)).tolist()}
        if k==2:
            report['rest_floor']={key:{tag:float(verts[ids,2].min()) for tag,ids in shape.parts.items()} for key,verts in shape.keys if key in ('Rest','FoldedGround')}
        reports[name]=report
        print(name,report)
        period=(90,90,17,46,31)[k]
        for i in range(13):
            for j in range(PHASES):
                item=obj.data.shape_keys.key_blocks[j+1]
                item.value=1 if j==i%12 else 0
                item.keyframe_insert('value',frame=1+i*period/12.)
        for curve in obj.data.shape_keys.animation_data.action.fcurves:
            for point in curve.keyframe_points:point.interpolation='LINEAR'
            curve.modifiers.new('CYCLES')
        obj.location.x=(-1.09,2.10,-2.66,-3.67,-4.15)[k]
    sc.render.fps=50
    sc.frame_start=1
    sc.frame_end=181
    sc.frame_set(1)
    bpy.ops.wm.save_as_mainfile(filepath=str(root/'work'/'littoral_animals_v1.blend'),compress=True)
    (root/'report'/'models.json').write_text(json.dumps(reports,indent=2)+'\n',encoding='utf8')


if __name__=='__main__':
    if not bpy.app.background:raise RuntimeError('Use --background')
    generate(Path(sys.argv[sys.argv.index('--')+1]).resolve())
