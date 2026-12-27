"""A04/A07-13.2. 米制单桅纵帆船试样。仅在 Blender 后台生成游戏外观、几何审查件与布置资料。"""
from pathlib import Path
from math import sin, cos, pi, tau, sqrt, atan2
import csv
import json
import sys

import bpy
import bmesh
import numpy as np
from mathutils import Vector as V

NAME = 'ship_sloop_v1'
# 代码用 (艏向, 左舷, 高度)，存入 Blender 前绕上轴 180°，Unity 导入后为 (+X, +Z, +Y)。
XS = [-6.92,-6.46,-5.22,-4.20,-2.60,-1,.50,2,3.40,4.70,5.80,6.45,6.82,6.90]
WL = [.65,1.05,1.48,1.73,1.87,1.93,1.94,1.90,1.67,1.27,.82,.43,.10,.014]
WL = [.937*b for b in WL]
DECK = [1.39,1.53,1.77,1.91,2.01,2.04,2.04,2.00,1.82,1.46,1.02,.57,.197,.07]
GUNS = [-4.44,-2.91,.19,3.18]
GATE = -1.15
PIVOTS = {'Hull':(0,0,0),'Deck':(0,0,1.2),'Fittings':(0,0,1.2),'Mast':(1.65,0,1.2),
          'Rig':(1.65,0,1.2),'Main':(1.65,0,3.55),'Jib':(1.65,0,3.45),
          'Rudder':(-6.84,0,0),'Tiller':(-6.64,0,1.82)}
TAR,TEAL,OAK,GOLD,DECKWOOD,NUT,BRASS,RED,CLOTH,SHADE,IRON,ROPE,BRONZE,PITCH,INK,STITCH=range(16)
COLOURS=['342925','176168','a1623c','c09155','b88958','75442f','d9a44f','af412c',
         'f2e4c3','e7d5aa','333339','ad895b','ad7643','50352a','103b44','a17d51']
parts={k:[] for k in PIVOTS}
anchors=[]
boxes=[]


def xyz(p):
    return (-p[0],-p[1],p[2])


def at(x, values=DECK):
    for i,hi in enumerate(XS[1:]):
        if x<=hi:
            return values[i]+(values[i+1]-values[i])*max(0,(x-XS[i])/(hi-XS[i]))
    return values[-1]


def pigment(root):
    """从零生成 16 个材质区。木材顺长轴，帆布由交替经纬、稀疏污迹和细磨损构成。"""
    rng=np.random.default_rng(1675)
    n=512
    y,x=np.mgrid[:n,:n]/n
    def noise(nx,ny):
        field=rng.normal(size=(ny+1,nx+1))
        i=(x*nx).astype(int)
        j=(y*ny).astype(int)
        u=x*nx-i
        v=y*ny-j
        u=u*u*(3-2*u)
        v=v*v*(3-2*v)
        return ((1-u)*field[j,i]+u*field[j,i+1])*(1-v)+((1-u)*field[j+1,i]+u*field[j+1,i+1])*v
    rgb=np.ones((n*4,n*4,4),dtype=np.float32)
    normals=rgb.copy()
    for index,code in enumerate(COLOURS):
        base=np.array(tuple(bytes.fromhex(code)),dtype=float)/255.
        cloud=noise(6,7)
        fine=noise(90,140)
        fiber=noise(27,212)
        warp=noise(4,8)*.85+np.sin(tau*x*1.63)*.75
        if index in (CLOTH,SHADE,RED):
            thread=np.sin(x*tau*96)*np.cos(y*tau*94)
            height=.18*thread+.18*noise(14,126)+.25*noise(128,11)+.24*fine
            albedo=base[None,None,:]*(1+.023*cloud+.012*thread+.018*fine)[:,:,None]
            spots=np.clip(-cloud-1.3,0,1)*(.32+np.abs(fine)*.18)
            albedo-=spots[:,:,None]*np.array([.082,.113,.137])
        elif index==ROPE:
            twist=np.sin(tau*(5*y+47*x))+.45*np.cos(tau*(7*y-46*x))
            height=.85*twist+.20*noise(128,64)
            albedo=base[None,None,:]*(1+.18*twist+.06*fine+.05*cloud)[:,:,None]
        elif index in (BRONZE,BRASS,IRON,STITCH):
            height=.15*cloud+.42*fine
            albedo=base[None,None,:]*(1+.08*cloud+.04*fine)[:,:,None]
        else:
            knots=0
            for _ in range(3):
                a,b=rng.random(2)
                dist=np.sqrt(((x-a)*10)**2+((y-b)*18)**2)
                knots+=np.exp(-dist*dist)*np.cos(18*dist)
            grain=np.sin(tau*(42*y+warp*.29+knots*.38))
            streak=noise(7,73)
            height=.24*grain+.25*streak+.29*fiber-.29*knots+.08*fine
            albedo=base[None,None,:]*(1+.06*grain+.12*streak+.07*fiber-.11*knots+.045*cloud)[:,:,None]
            if index in (TEAL,RED,INK):
                worn=np.clip((-noise(12,46)+.64*noise(5,5)+.34*fiber-1.55)*1.45,0,1)[:,:,None]
                albedo=albedo*(1-worn)+np.array([.52,.34,.21])*worn
        row,col=divmod(index,4)
        section=np.s_[row*n:(row+1)*n,col*n:(col+1)*n,:3]
        # 颜色图按 sRGB 存储，法线图按 Non-Color 处理。
        rgb[section]=np.clip(albedo,0,1)
        dy,dx=np.gradient(height)
        gradient=np.stack([-dx*.46,-dy*.46,np.ones_like(dx)],axis=2)
        normals[section]=gradient/np.linalg.norm(gradient,axis=2)[:,:,None]*.5+.5
    result=[]
    for data,suffix in ((rgb,'albedo'),(normals,'normal')):
        im=bpy.data.images.new(NAME+'_'+suffix,width=2048,height=2048,alpha=False)
        im.colorspace_settings.name='Non-Color' if suffix=='normal' else 'sRGB'
        im.pixels.foreach_set(data.ravel())
        im.filepath_raw=str(root/(NAME+'_'+suffix+'.png'))
        im.file_format='PNG'
        im.save()
        im.pack()
        result.append(im)
    mat=bpy.data.materials.new(NAME)
    mat.use_nodes=True
    nodes=mat.node_tree.nodes
    shader=nodes.get('Principled BSDF')
    shader.inputs['Roughness'].default_value=.72
    for i,im in enumerate(result):
        tex=nodes.new('ShaderNodeTexImage')
        tex.image=im
        tex.location=(-640,240-360*i)
        target=shader.inputs['Base Color']
        if i:
            nm=nodes.new('ShaderNodeNormalMap')
            nm.location=(-330,-120)
            nm.inputs['Strength'].default_value=.44
            mat.node_tree.links.new(nm.outputs[0],shader.inputs['Normal'])
            target=nm.inputs['Color']
        mat.node_tree.links.new(tex.outputs[0],target)
    return mat


def add(group,vs,fs,band,tag=''):
    parts[group].append(([V(v) for v in vs],fs,band,tag or group))


def sections(group,rings,band,tag=''):
    n=len(rings[0])
    assert all(len(row)==n for row in rings)
    faces=[]
    for i in range(len(rings)-1):
        for j in range(n):
            a=i*n+j
            b=i*n+(j+1)%n
            faces.append((a,b,b+n,a+n))
    faces += [list(reversed(range(n))), list(range((len(rings)-1)*n,len(rings)*n))]
    add(group,[p for row in rings for p in row],faces,band,tag)


def box(g,c,size,band,tag='',yaw=0):
    center=V(c)
    a=V((cos(yaw),sin(yaw),0))*size[0]*.5
    b=V((-sin(yaw),cos(yaw),0))*size[1]*.5
    h=V((0,0,size[2]*.5))
    sections(g,[[center+q+z for q in (-a-b,a-b,a+b,-a+b)] for z in (-h,h)],band,tag)


def rod(g,a,b,r,band,tag='',n=8,r2=None):
    a,b=V(a),V(b)
    axis=(b-a).normalized()
    assert (b-a).length>.0001
    right=axis.orthogonal().normalized()
    up=axis.cross(right)
    sections(g,[[center+radius*(right*cos(tau*i/n)+up*sin(tau*i/n)) for i in range(n)]
                for center,radius in ((a,r),(b,r if r2 is None else r2))],band,tag)


def cord(g,path,r,band=ROPE,tag='Line',n=5):
    path=[V(p) for p in path]
    rings=[]
    x=None
    for i,p in enumerate(path):
        tangent=(path[min(len(path)-1,i+1)]-path[max(0,i-1)]).normalized()
        x=tangent.orthogonal().normalized() if x is None else (x-tangent*tangent.dot(x)).normalized()
        y=tangent.cross(x)
        rings.append([p+r*(x*cos(tau*j/n)+y*sin(tau*j/n)) for j in range(n)])
    sections(g,rings,band,tag)


def stay(a,b,r=.018,sag=.05,band=ROPE,g='Rig',tag='Stay'):
    cord(g,[V(a).lerp(V(b),i/8)-V((0,0,sag*sin(pi*i/8))) for i in range(9)],r,band,tag)


def wrap(g,x,b,z,r,band=ROPE,tag='Lashing',turns=3,wire=.013):
    cord(g,[(x+r*cos(tau*i/18),b+r*sin(tau*i/18),z+i/18*wire*1.95) for i in range(18*turns+1)],
         wire,band,tag)


def spot(name,x,b,h,yaw=0):
    anchors.append([name,x,h,b,yaw])


def proxy(name,x,b,h,dx,db,dh,kind='solid'):
    boxes.append([name,kind,x,h,b,dx,dh,db])


def hull():
    # 水下主壳的最宽截面在静水线。龙骨另设封闭构件，不挪动水面基准。
    layers=[(-1.435,.067,.74),(-1.29,.29,.84),(-1.05,.54,.90),(-.74,.77,.94),
            (-.44,.907,.967),(-.22,.969,.988),(0,1,1)]
    rings=[]
    for x,w in zip(XS,WL):
        section=[(x*f,w*ratio,z) for z,ratio,f in reversed(layers)]
        rings.append(section+[(a,-b,z) for a,b,z in reversed(section)])
    sections('Hull',rings,TAR,'Immersed')
    # 投影在水线上无跳变。上壳左右逐道拼板，窄缝内为深色嵌缝。
    sections('Hull',[[ (x,-w,0),(x,w,0),(x,d,1.18),(x,-d,1.18)]
                     for x,w,d in zip(XS,WL,DECK)],PITCH,'Topsides')
    def rail(x,z):
        return at(x,WL)+(at(x)-at(x,WL))*min(1,max(0,z/1.18))
    for side in (-1,1):
        for k,(lo,hi,band) in enumerate(((.004,.109,RED),(.121,.283,NUT),(.295,.465,OAK),(.477,.648,NUT),
                                         (.660,.844,OAK),(.856,1.052,TEAL),(1.064,1.19,INK))):
            for i in (0,3,6,9,11):
                end=min(13,i+3) if i!=9 else 11
                rows=[]
                for x in XS[i:end+1]:
                    rows.append([(x,side*(rail(x,z)+d),z)
                                 for z,d in ((lo,-.009),(lo,.023),(hi,.023),(hi,-.009))])
                sections('Hull',rows,band,'Strake')
        for z,s,b in ((.32,.048,PITCH),(.77,.067,INK),(.824,.018,BRASS),(1.125,.027,BRASS)):
            sections('Hull',[[(x,side*(rail(x,h)+d),h) for h,d in
                              ((z,.005),(z,.053),(z+s,.053),(z+s,.005))] for x in XS],b,'Wales')
        for x in np.arange(-6.28,6.51,.86):
            for z in (.239,.535,.945):
                y=side*(rail(x,z)+.019)
                rod('Hull',(x,y,z),(x,y+side*.013,z),.017,BRONZE,'Treenailed',6)
    # 船体木龙骨、前后柱与艉舵侧铜箍。
    box('Hull',(0,0,-1.515),(10.2,.196,.17),PITCH,'Keel')
    rod('Hull',(5.03,0,-1.50),(6.89,0,.12),.103,PITCH,'Stem')
    rod('Hull',(-5.02,0,-1.50),(-6.83,0,.28),.101,PITCH,'Stem')
    rod('Hull',(6.89,0,.04),(6.89,0,2.16),.11,GOLD,'Prow',10)
    # 艉板分层，浅色带与舷线连贯。
    for i in range(9):
        z=.10+i*.175
        b=.65+min(1,z/1.18)*.75
        box('Hull',(-6.947,0,z),(.078,b*2,.168),NUT if i%2 else OAK,'Transom')
    for z,b in ((.38,.86),(.825,1.18),(1.313,1.45)):
        box('Hull',(-6.986,0,z),(.028,b*2,.056),BRASS,'Transom')
    # 甲板通高 1.20 m，按船宽裁板，外侧缝隙由护舷压边。
    for i in range(-11,11):
        y0=i*.184+.004
        y1=(i+1)*.184-.004
        width=max(abs(y0),abs(y1))+.012
        def cut(reverse):
            pairs=list(zip(XS,DECK))[::-1] if reverse else list(zip(XS,DECK))
            if pairs[0][1]>=width:return pairs[0][0]
            for (a,u),(b,v) in zip(pairs,pairs[1:]):
                if u<width<=v:return a+(width-u)*(b-a)/(v-u)
            raise ValueError(width)
        lo=cut(False)
        hi=cut(True)
        seams=sorted([lo]+[x for x in np.arange(-6.59+((i+11)*.91%2.85),6.8,2.85) if lo+.17<x<hi-.17]+[hi])
        for a,b in zip(seams,seams[1:]):
            box('Deck',((a+b)/2,(y0+y1)/2,1.157),(b-a-.009,y1-y0,.086),DECKWOOD if i%4 else GOLD,'Planks')
            if b-a>.31:
                for x in (a+.077,b-.077):
                    rod('Deck',(x,(y0+y1)/2,1.197),(x,(y0+y1)/2,1.202),.012,IRON,'Fasteners',6)
    # 沥青缝与窄板末端，下层平面不充当物理甲板。
    sections('Deck',[[(x,-b,1.165),(x,b,1.165),(x,b,1.193),(x,-b,1.193)] for x,b in zip(XS,DECK)],PITCH,'Caulking')

def bulwark():
    def top(x):
        return 1.86+.17*max(0,(-x-3.5)/3.5)**2+.29*max(0,(x-3)/4)**2
    for side in (-1,1):
        edge=[GATE-.65,GATE+.65]
        cuts=sorted(set(XS+edge+[x+d for x in GUNS for d in (-.375,.375)]))
        for a,b in zip(cuts,cuts[1:]):
            mid=(a+b)/2
            gate=abs(mid-GATE)<.644
            gun=any(abs(mid-x)<.374 for x in GUNS)
            def strip(z0,z1,d0,d1,material,tag):
                sections('Fittings',[[(x,side*(at(x)+d), z+top(x) if z<0 else z)
                    for z,d in ((z0,d0),(z0,d1),(z1,d1),(z1,d0))] for x in (a,b)],material,tag)
            if gate:
                strip(1.175,1.204,-.227,.026,GOLD,'Threshold')
                continue
            strip(1.195,1.318,-.115,.016,INK,'Gunwale')
            if not gun:
                strip(1.318,1.527,-.11,.012,TEAL,'Bulwark')
                strip(1.534,-.116,-.11,.012,TEAL,'Bulwark')
                strip(1.49,1.518,.012,.029,BRASS,'Pinstripe')
            strip(-.112,-.067,-.126,.016,RED,'CapStrip')
            strip(-.067,-.001,-.158,.060,GOLD,'CapRail')
        posts=edge+[x+d for x in GUNS for d in (-.406,.406)]+[-6.7,-5.55,1.19,1.96,4.37,5.25,6.13,6.66]
        for x in posts:
            h=top(x)-.024
            b=side*max(.05,at(x)-.122)
            box('Fittings',(x,b,(h+1.2)*.5),(.111,.132,h-1.2),NUT,'Frames')
            rod('Fittings',(x,b,h-.027),(x,b,h+.035),.021,BRONZE,'Nail',6)
        for i,x in enumerate(GUNS):
            b=at(x)
            inner=b-.373
            # 陈列用炮管与炮车。火炮操作和战斗不在样件内。
            box('Fittings',(x,side*inner,1.31),(.52,.682,.105),RED,'Carriage')
            for d in (-.20,.20):
                box('Fittings',(x+d,side*inner,1.423),(.064,.61,.14),NUT,'Carriage')
                for u in (-.214,.214):
                    rod('Fittings',(x+d-.04,side*(inner+u),1.275),(x+d+.04,side*(inner+u),1.275),.077,PITCH,'Truck',8)
            rod('Fittings',(x,side*(b-.754),1.501),(x,side*(b+.017),1.561),.128,IRON,'Gun',12,.09)
            for dy,r in ((-.709,.143),(-.6,.126),(-.249,.111),(-.007,.109)):
                z=1.56+dy*.06
                rod('Fittings',(x,side*(b+dy-.03),z),(x,side*(b+dy+.03),z),r,BRONZE,'GunRim',12)
            rod('Fittings',(x,side*(b+.022),1.56),(x,side*(b+.034),1.56),.072,INK,'Bore',10)
            label=('Port' if side>0 else 'Starboard')+str(i+1)
            spot('Gun'+label,x,side*(b-.45),1.52,0 if side>0 else 180)
            proxy('Gun'+label,x,side*(b-.376),1.447,.57,.782,.494)
        for x in (-5.83,-2.03,1.01,4.46):
            b=side*(at(x)-.195)
            rod('Fittings',(x,b,1.2),(x,b,1.97),.060,OAK,'Bitts')
            rod('Fittings',(x-.155,b,1.886),(x+.155,b,1.886),.041,IRON,'Bitts')
            wrap('Fittings',x,b,1.723,.075)
    # 艉栏及中央铜饰。
    for b in (-1.288,-.83,-.37,.37,.83,1.288):
        rod('Fittings',(-6.84,b,1.199),(-6.84,b,2.026),.071,NUT,'SternRail')
    for z in (1.439,1.637,1.835,2.028):
        box('Fittings',(-6.84,0,z),(.14,2.79,.174 if z<1.91 else .095),TEAL if z<1.91 else GOLD,'SternRail')
    for b in (-1.1,1.1):
        for z in (1.565,1.817):
            box('Fittings',(-6.92,b,z),(.075,.237,.086),BRASS,'Inlay')
    for angle in np.arange(0,tau,.25*pi):
        b,h=.24*cos(angle),.24*sin(angle)
        rod('Fittings',(-6.937,0,1.718),(-6.936,b,1.718+h),.036,BRASS,'Compass',5,.007)
    # 舵叶和舵柄围绕各自垂直轴，扶舵站位保留约 40 cm 前后余量。
    width=[(-1.24,-7.43),(-1.1,-7.5),(-.57,-7.5),(.29,-7.36),(.80,-7.14)]
    sections('Rudder',[[(x,s,z) for x,s in ((-6.85,-.063),(u,-.063),(u,.063),(-6.85,.063))] for z,u in width],NUT,'Blade')
    rod('Rudder',(-6.858,0,-1.24),(-6.858,0,1.13),.071,OAK,'Stock')
    for z in (-.86,-.29,.28,.72):
        x=-7.36 if z<.4 else -7.11
        box('Rudder',((-6.74+x)/2,0,z),(-6.74-x,.157,.082),IRON,'Pintle')
    rod('Tiller',(-6.643,0,1.2),(-6.643,0,1.944),.123,NUT,'Tiller')
    rod('Tiller',(-6.685,0,1.875),(-5.245,0,2.049),.097,OAK,'Handle',10,.046)
    rod('Tiller',(-5.609,0,2.009),(-5.234,0,2.05),.056,PITCH,'Grip',10,.052)
    for x in (-5.579,-5.304):
        z=2.05+.11*(x+5.234)
        rod('Tiller',(x,0,z),(x+.031,0,z+.003),.059,BRASS,'Grip',8)


def fittings():
    for x,h,name in ((-2.99,1.36,'AftHatch'),(3,1.33,'CargoHatch')):
        width=.907 if x<0 else .726
        length=1.18 if x<0 else .98
        box('Fittings',(x,0,(h+1.2)/2),(length,width,h-1.2),PITCH,name)
        for s in (-1,1):
            box('Fittings',(x+s*(length/2-.044),0,h),(.093,width,.086),OAK,name)
            box('Fittings',(x,s*(width/2-.044),h),(length-.14,.093,.094),GOLD,name)
        for u in np.arange(-length/2+.117,length/2-.088,.111):
            box('Fittings',(x+u,0,h-.01),(.038,width-.163,.038),GOLD,name)
        for v in np.arange(-width/2+.121,width/2-.086,.12):
            box('Fittings',(x,v,h-.017),(length-.136,.042,.051),OAK,name)
        for s in (-1,1):
            box('Fittings',(x+s*.3,width/2-.035,h+.05),(.152,.128,.018),BRONZE,name)
        spot(name,x,0,h+.05)
        proxy(name,x,0,1.31,length,width,.22)
    # 前绞盘、锚架与双爪锚，甲板中线由左或右绕行。
    for i,z in enumerate((1.25,1.346,1.623,1.85,1.931)):
        rod('Fittings',(4.58,0,z-.03),(4.58,0,z+.048),(.28,.23,.175,.24,.252)[i],IRON if i%2 else OAK,'Capstan',12)
    rod('Fittings',(4.58,0,1.21),(4.58,0,1.964),.183,NUT,'Capstan',12)
    wrap('Fittings',4.58,0,1.407,.204,tag='Hawser',turns=5,wire=.022)
    rod('Fittings',(4.58,-.63,1.83),(4.58,.63,1.83),.038,GOLD,'Handspike')
    proxy('Capstan',4.58,0,1.58,.58,1.27,.76)
    spot('Capstan',4.58,0,1.99)
    for s in (-1,1):
        a=(4.90,s*1.60,.58)
        b=(4.90,s*1.60,1.97)
        rod('Fittings',a,b,.040,IRON,'Anchor',7)
        rod('Fittings',(4.493,s*1.60,1.727),(5.307,s*1.60,1.727),.056,NUT,'Stock')
        for t in (-1,1):
            path=[a,(4.90+.19*t,s*1.6,.616),(4.9+.33*t,s*1.6,.754),(4.9+.404*t,s*1.6,.92)]
            cord('Fittings',path,.045,IRON,'Fluke',6)
            rod('Fittings',path[-1],(4.9+.416*t,s*1.60,1.049),.106,IRON,'Fluke',4,.012)
        rod('Fittings',(4.90,.76*s,1.919),(4.90,1.697*s,1.99),.089,OAK,'Cathead',7)
        stay((4.58,s*.16,1.55),b,.025,.055,ROPE,'Fittings','Hawser')
        spot('Anchor'+('Port' if s>0 else 'Starboard'),*b)
    # 艉部黄铜风灯与舵手身侧罗经箱。
    for s in (-1,1):
        x,b=-6.45,1.132*s
        rod('Fittings',(x,b,1.22),(x,b,2.26),.047,IRON,'CabinLamp')
        for z in (2.192,2.552):
            rod('Fittings',(x,b,z),(x,b,z+.058),.148,BRONZE,'CabinLamp',6)
        rod('Fittings',(x,b,2.227),(x,b,2.568),.112,BRASS,'CabinLamp',6)
        rod('Fittings',(x,b,2.60),(x,b,2.736),.158,INK,'CabinLamp',6,.021)
        for angle in np.arange(0,6)*tau/6:
            a=x+.122*cos(angle)
            v=b+.122*sin(angle)
            rod('Fittings',(a,v,2.217),(a,v,2.562),.014,IRON,'CabinLamp',4)
    box('Fittings',(-5.38,.779,1.574),(.38,.38,.748),NUT,'Binnacle')
    box('Fittings',(-5.38,.779,1.967),(.466,.466,.079),OAK,'Binnacle')
    rod('Fittings',(-5.38,.779,1.996),(-5.38,.779,2.036),.170,BRASS,'Binnacle',12)
    rod('Fittings',(-5.38,.779,2.028),(-5.38,.779,2.039),.144,CLOTH,'Binnacle',12)
    box('Fittings',(-5.38,.779,2.043),(.249,.031,.007),RED,'Needle',yaw=.32)
    proxy('Binnacle',-5.38,.779,1.61,.458,.458,.822)
    proxy('Tiller',-5.994,0,1.67,1.43,.28,.94)
    spot('Compass',-5.38,.779,2.07)

def sail(g,u,v):
    if g=='Main':
        x=1.391-.33*v-u*(7.77-1.89*v)
        h=3.709+.46*u+v*(6.65+2.31*u)-.148*sin(pi*u)
        b=.042+.086*u+.39*sin(u*pi)*sin(v*pi)
        b+=.021*sin(20*pi*u+.33*sin(v*4))*(.22+.78*sin(v*pi))
    else:
        x=(9.84-6.793*u)*(1-v)+v*(1.58-.078*u)
        h=(2.956+2.094*u)*(1-v)+v*(12.16-.069*u)-.135*sin(u*pi)*(1-v)
        b=-.04+.438*sin(u*pi)*sin(v*pi)*(1-v*.46)
        b+=.017*sin(16*pi*u+v)*sin(pi*v)
    return V((x,b,h))


def fabric(g,x0,x1,y0,y1,material,tag,offset=0,n=16,m=6):
    def point(i,j):
        return sail(g,x0+(x1-x0)*i/n,y0+(y1-y0)*j/m)+V((0,offset,0))
    vs=[point(i,j)+V((0,depth,0)) for depth in (-.004,.004) for j in range(m+1) for i in range(n+1)]
    face=[]
    count=(n+1)*(m+1)
    for side in range(2):
        for j in range(m):
            for i in range(n):
                a=side*count+i+j*(n+1)
                face.append([a,a+1,a+n+2,a+n+1])
    outline=list(range(n))+[n+j*(n+1) for j in range(m)]+list(range(count-1,count-n-1,-1))+[j*(n+1) for j in range(m,0,-1)]
    for k,a in enumerate(outline):
        b=outline[(k+1)%len(outline)]
        face.append([a,b,b+count,a+count])
    add(g,vs,face,material,tag)


def canvas(g):
    for a,b,band in ((0,.035,RED),(.035,.071,SHADE),(.071,.913,CLOTH),(.913,.931,RED),(.931,1,SHADE)):
        fabric(g,0,1,a,b,band,'Canvas',n=40,m=max(2,round(24*(b-a))))
    for i in range(11):
        u=i/10
        path=[sail(g,u,j/20)+V((0,-.004,0)) for j in range(21)]
        cord(g,path,.016 if i in (0,10) else .006,ROPE if i in (0,10) else STITCH,'BoltRope',4)
    for v in (0,.192,.323,1):
        if g=='Jib' and v not in (0,1):continue
        path=[sail(g,i/40,v)+V((0,-.007,0)) for i in range(41)]
        cord(g,path,.019 if v in (0,1) else .011,ROPE,'Reef',5)
        if v in (0,1):continue
        for i in range(9):
            p=sail(g,(i+.5)/9,v)
            for s in (-1,1):
                cord(g,[p,p+V((.018,s*.024,-.094)),p+V((.102*sin(i),s*.077,-.24))],.011,ROPE,'ReefLash',4)
    locations=[(.17,.5,.106,.075),(.718,.152,.12,.125),(.536,.693,.07,.11)] if g=='Main' else [(.63,.24,.128,.101)]
    for u,v,w,h in locations:
        fabric(g,u,u+w,v,v+h,SHADE,'Patch',-.014,6,5)
        for i in range(6):
            for a,b in ((0,1),(1,0)):
                for j in (.012,.988):
                    path=[sail(g,u+w*(t*a+j*b),v+h*(t*b+j*a))+V((0,-.023,0))
                          for t in (i/6,(i+.55)/6)]
                    rod(g,path[0],path[1],.005,STITCH,'Repair',4)


def rigging():
    # 单桅微倾艉，桅脚与索链外板互相独立。甲板净空在 Unity 中按原型身高另验。
    rod('Mast',(1.65,0,1.2),(1.18,0,14.22),.19,GOLD,'Mast',14,.074)
    rod('Mast',(1.65,0,1.205),(1.635,0,1.647),.292,NUT,'Step',12,.24)
    for z in (1.29,1.602,2.07,3.49,8.81,10.27,11.02,12.09,13.51):
        f=(z-1.2)/13.02
        x=1.65-.47*f
        r=(.3 if z<1.62 else .19-.116*f+.017)
        rod('Mast',(x,0,z-.049),(x,0,z+.049),r,IRON,'Band',12)
        if z>1.62:wrap('Mast',x,0,z+.059,r-.005,tag='Lashing',turns=3,wire=.015)
    proxy('Mast',1.65,0,2.385,.64,.64,2.37)
    # 艏斜桅、首支索和船艏安全索。
    rod('Mast',(5.41,0,1.426),(10.483,0,2.949),.137,GOLD,'Bowsprit',12,.058)
    rod('Mast',(6.45,0,1.19),(6.45,0,1.796),.152,NUT,'Knight',10)
    for u in (.09,.24,.28,.81,.88,.977):
        point=V((5.41,0,1.426)).lerp(V((10.483,0,2.949)),u)
        delta=V((.049,0,.01471))
        rod('Mast',point-delta,point+delta,.153-.074*u,IRON if u<.8 else ROPE,'Cap',10)
    proxy('Bowsprit',6.065,0,1.585,1.48,.32,.77)
    stay((6.923,0,.461),(10.25,0,2.873),.028,.075,ROPE,tag='Bobstay')
    stay((1.224,0,13.51),(10.36,0,2.945),.024,.039,ROPE,tag='Forestay')
    stay((1.252,0,12.31),(9.882,0,2.794),.031,.043,ROPE,tag='Forestay')
    for side in (-1,1):
        stay((5.333,side*1.081,1.86),(9.66,0,2.704),.018,.14,ROPE,tag='Whisker')
        stay((-6.59,side*1.356,1.93),(1.194,side*.079,13.56),.021,.18,ROPE,tag='Backstay')
        # 每侧四根支索、原色踏绳、黑色圆三眼板与收紧索。
        ends=[]
        for j in range(4):
            x=.819+j*.482
            lower=(x,side*(at(x)-.063),2.228)
            upper=(1.324+(j-1.5)*.062,side*.126,10.517)
            ends.append((V(lower),V(upper)))
            rod('Rig',(x,lower[1],1.847),(x,lower[1],2.202),.039,NUT,'Chainplate',6)
            for z in (1.945,2.215):
                rod('Rig',(x,lower[1]-.051,z),(x,lower[1]+.051,z),.115,PITCH,'Deadeye',10)
            for k in (-1,0,1):
                rod('Rig',(x+k*.062,lower[1],1.942),(x+k*.062,lower[1],2.22),.012,ROPE,'Lanyard',5)
            stay(lower,upper,.026,.0,PITCH,tag='Shroud')
        for i in range(20):
            j=(.265+i*.344)/8.289
            p,q=ends[0],ends[-1]
            a=p[0].lerp(p[1],j)
            b=q[0].lerp(q[1],j)
            cord('Rig',[a,(a+b)*.5-V((0,0,.027)),b],.0135,ROPE,'Ratline',5)
        stay((1.64,.18*side,1.82),(1.20,.094*side,13.42),.014,.014,ROPE,tag='Halyard')
        rod('Mast',(1.632,side*.144,1.863),(1.632,side*.383,1.863),.041,IRON,'Cleat')
        wrap('Fittings',1.425,1.48*side,1.226,.242,tag='Coil',turns=3,wire=.013)
    # 船尾主帆下桁、斜桁和后上角小滑车。
    rod('Main',(1.518,.15,3.563),(-6.655,.26,4.03),.086,GOLD,'Boom',12,.059)
    rod('Main',(1.132,.13,10.46),(-5.075,.233,13.331),.079,GOLD,'Gaff',12,.043)
    canvas('Main')
    canvas('Jib')
    for j in range(10):
        f=j/9
        pt=sail('Main',0,f)
        x=1.65-.47*(pt.z-1.2)/13.02
        wrap('Main',x,0,pt.z,.20-.045*f,tag='MastHoop',turns=1,wire=.013)
        rod('Main',pt,(x,.124,pt.z),.018,ROPE,'MastTie',5)
    for g,u,v,end in (('Main',1,0,(-6.474,.25,4.02)),('Main',1,1,(-5.04,.24,13.30)),
                      ('Jib',0,0,(9.858,0,2.755)),('Jib',0,1,(1.219,0,12.138))):
        stay(sail(g,u,v),end,.019,.011,ROPE,g,'Sheet')
    stay((-4.61,.23,13.195),(1.17,.06,13.776),.022,.16,ROPE,'Rig','Peak')
    for x in (-2.883,-1.613):
        h=10.46+2.871*(1.132-x)/6.207
        stay((x,.19,h),(1.17,.06,13.75),.013,.084,ROPE,'Rig','Peak')
    for s in (-1,1):
        stay(sail('Jib',1,0),(2.677,s*1.845,1.867),.019,.033,ROPE,'Rig','JibSheet')
        stay((-6.312,.222,4.01),(-6.428,s*1.015,1.994),.024,.102,ROPE,'Rig','MainSheet')
    # 飘带采用原创的红、金双色旗面，不指代实际阵营。
    for a,b,col in ((0,.126,BRASS),(.126,1,RED)):
        rings=[]
        for i in range(19):
            t=a+(b-a)*i/18
            h=14.104-.116*t+.092*sin(7*t)
            y=.16*sin(t*9)
            rings.append([(1.18-2.45*t,y+d,h+f*(.52-.21*t)) for d,f in ((-.01,0),(-.01,-1),(.01,-1),(.01,0))])
        sections('Mast',rings,col,'Pennant')
    rod('Mast',(1.18,0,14.165),(1.18,0,14.28),.092,BRASS,'Crown',10)

def plan(root):
    for name,x,b,h,yaw in [
        ('Helm',-4.8,0,1.2,90),('MastFoot',1.65,0,1.2,0),
        ('MainPivot',1.65,0,3.55,0),('JibPivot',1.65,0,3.45,0),
        ('RudderPivot',-6.84,0,0,0),('TillerPivot',-6.64,0,1.82,0),
        ('Bowsprit',10.48,0,2.948,0),('Pennant',1.18,0,14.22,0),
        ('CabinFloor',-2.99,0,-.73,90),('Waterline',0,0,0,0),
        ('BowWatch',3.961,0,1.2,90),('ChaseFocus',0,0,4.79,90)]:
        spot(name,x,b,h,yaw)
    for s in (-1,1):
        spot('Gate'+('Port' if s>0 else 'Starboard'),GATE,s*1.755,1.20,0 if s>0 else 180)
        for j,(x,b) in enumerate(((-5.92,.83),(-3.765,.86),(-2.043,1.23),(.918,1.203),(2.267,.965),(3.94,.85))):
            spot('Crew%02d'%(j+1+(6 if s>0 else 0)),x,s*b,1.20,0 if s<0 else 180)
    cuts=[-6.69,-5.12,-3.76,-2.06,-.34,1.15,2.77,3.87,4.71,5.48,6.14,6.42]
    for i,(a,b) in enumerate(zip(cuts,cuts[1:])):
        width=min(at(a),at(b))-.156
        proxy('Walk%02d'%i,(a+b)/2,0,1.141,b-a+.004,2*width,.118,'deck')
    for name,rows in (('anchors',[['name','x','y','z','yaw']]+anchors),
                      ('boxes',[['name','kind','x','y','z','dx','dy','dz']]+boxes)):
        with (root/(NAME+'_'+name+'.csv')).open('w',encoding='utf-8',newline='') as f:
            csv.writer(f).writerows(rows)


def mesh_part(scene,key,material):
    pivot=V(PIVOTS[key])
    vertices,faces=[],[]
    uvinfo=[]
    panels={}
    tags={}
    closed=None
    for verts,fs,index,tag in parts[key]:
        offset=len(vertices)
        ext=[(min(v[i] for v in verts),max(v[i] for v in verts)) for i in range(3)]
        vertices.extend([xyz(v-pivot) for v in verts])
        info=(ext,index)
        uvinfo.extend([info for _ in verts])
        if tag=='Canvas' and index==CLOTH:
            # 大帆布按裁片重复铺放经纬纹，避免把单块织纹拉到整面帆宽。
            assert len(verts)==2*41*21
            for vi in range(len(verts)):
                panels[vi+offset]=(vi%41,(vi//41)%21)
        tags.setdefault(tag,[]).extend(range(offset,len(vertices)))
        faces.extend([tuple(offset+i for i in f) for f in fs])
    mesh=bpy.data.meshes.new(key)
    mesh.from_pydata(vertices,[],faces)
    mesh.update()
    bm=bmesh.new()
    bm.from_mesh(mesh)
    bmesh.ops.triangulate(bm,faces=list(bm.faces))
    bmesh.ops.recalc_face_normals(bm,faces=list(bm.faces))
    if key=='Hull':
        selected=set(tags['Immersed'])
        closed=sum(f.verts[0].co.dot(f.verts[1].co.cross(f.verts[2].co)) for f in bm.faces if f.verts[0].index in selected)/6
        assert closed>10
    boundary=sum(e.is_boundary for e in bm.edges)
    assert not boundary,(key,boundary)
    bm.to_mesh(mesh)
    bm.free()
    mesh.update()
    layer=mesh.uv_layers.new(name='UVMap')
    coords=[]
    minarea=1
    for face in mesh.polygons:
        verts=[V(xyz(mesh.vertices[i].co))+pivot for i in face.vertices]
        ext,index=uvinfo[face.vertices[0]]
        axis=max(range(3),key=lambda i:abs(face.normal[i]))
        i,j=sorted([i for i in range(3) if i!=axis],key=lambda i:ext[i][0]-ext[i][1])
        values=[]
        for v in verts:
            u=(v[i]-ext[i][0])/max(.001,ext[i][1]-ext[i][0])
            t=(v[j]-ext[j][0])/max(.001,ext[j][1]-ext[j][0])
            values.append(((index%4+.035+.93*u)*.25,(index//4+.035+.93*t)*.25))
        if face.vertices[0] in panels:
            grid=[panels[i] for i in face.vertices]
            if len(set(grid))==3:
                a0,b0=min(u for u,v in grid)//4,min(v for u,v in grid)//5
                bias=.03*((a0*13+b0*7)%5)
                values=[((index%4+.04+bias+.79*(u/4-a0))*.25,
                         (index//4+.04+.88*(v/5-b0))*.25) for u,v in grid]
        (a,b),(c,d),(e,f)=values
        minarea=min(minarea,abs((c-a)*(f-b)-(d-b)*(e-a)))
        coords.extend(q for p in values for q in p)
    assert min(coords)>=0 and max(coords)<=1
    layer.data.foreach_set('uv',coords)
    obj=bpy.data.objects.new(key,mesh)
    scene.collection.objects.link(obj)
    obj.location=xyz(pivot)
    mesh.materials.append(material)
    for tag,indices in tags.items():
        obj.vertex_groups.new(name=tag).add(indices,1.,'REPLACE')
    report={'vertices':len(vertices),'triangles':len(mesh.polygons),'parts':len(parts[key]),
            'boundary':boundary, 'min_uv_twice_area':minarea,'groups':list(tags)}
    if key=='Hull':report['submerged_core_m3']=closed
    return obj,report


def preview(root,scene,objects):
    bpy.ops.object.select_all(action='DESELECT')
    scene.render.engine='CYCLES'
    scene.cycles.samples=10
    scene.cycles.use_denoising=True
    scene.cycles.max_bounces=4
    scene.render.resolution_x=1440
    scene.render.resolution_y=960
    scene.render.resolution_percentage=100
    scene.render.image_settings.file_format='PNG'
    scene.view_settings.view_transform='AgX'
    scene.view_settings.look='AgX - Medium High Contrast'
    scene.world=bpy.data.worlds.new('Salt air')
    scene.world.use_nodes=True
    background=scene.world.node_tree.nodes['Background']
    background.inputs[0].default_value=(.43,.63,.87,1)
    background.inputs[1].default_value=.70
    proof=bpy.data.collections.new('Study only')
    scene.collection.children.link(proof)
    def place(name,data,v):
        o=bpy.data.objects.new(name,data)
        proof.objects.link(o)
        o.location=xyz(v)
        return o
    def look(obj,to):
        obj.rotation_euler=(V(xyz(to))-obj.location).to_track_quat('-Z','Y').to_euler()
    sun=place('Trade wind sun',bpy.data.lights.new('Sun','SUN'),(-12,-17,21))
    sun.data.color=(1.,.865,.726)
    sun.data.energy=3.75
    sun.data.angle=.083
    look(sun,(0,0,1))
    fill=place('Bounce',bpy.data.lights.new('Fill','AREA'),(7,6,13))
    fill.data.energy=890
    fill.data.shape='DISK'
    fill.data.size=7
    look(fill,(0,0,2))
    camera=place('Review',bpy.data.cameras.new('Review'),(17,-33,14))
    camera.data.type='ORTHO'
    camera.data.ortho_scale=26.2
    scene.camera=camera
    look(camera,(.66,0,6.44))
    mesh=bpy.data.meshes.new('Flat datum')
    mesh.from_pydata([(-110,-110,0),(110,-110,0),(110,110,0),(-110,110,0)],[],[(0,1,2,3)])
    water=place('Water plane',mesh,(0,0,0))
    mat=bpy.data.materials.new('Datum, not exported')
    mat.use_nodes=True
    shader=mat.node_tree.nodes.get('Principled BSDF')
    shader.inputs['Base Color'].default_value=(.027,.225,.248,1)
    shader.inputs['Roughness'].default_value=.286
    noise=mat.node_tree.nodes.new('ShaderNodeTexNoise')
    noise.inputs['Scale'].default_value=335
    bump=mat.node_tree.nodes.new('ShaderNodeBump')
    bump.inputs['Strength'].default_value=.29
    bump.inputs['Distance'].default_value=.028
    mat.node_tree.links.new(noise.outputs['Fac'],bump.inputs['Height'])
    mat.node_tree.links.new(bump.outputs['Normal'],shader.inputs['Normal'])
    mesh.materials.append(mat)
    for name,x,h,b,yaw in anchors:
        a=place(name,None,(x,b,h))
        a.empty_display_type='ARROWS'
        a.empty_display_size=.21
    bpy.ops.wm.save_as_mainfile(filepath=str(root/'work'/(NAME+'.blend')),compress=True)
    def shot(name):
        scene.render.filepath=str(root/'report'/(name+'.png'))
        bpy.ops.render.render(write_still=True)
    shot('quarter')
    camera.location=xyz((-16,-24,13))
    look(camera,(-.17,0,3.1))
    camera.data.ortho_scale=19
    shot('stern')
    water.hide_render=True
    camera.location=xyz((0,-30,6))
    look(camera,(1.5,0,6))
    camera.data.ortho_scale=26.7
    shot('profile')
    camera.location=xyz((.07,-2.8,28))
    look(camera,(0,0,1.3))
    camera.data.ortho_scale=16.2
    for k in ('Jib','Main','Mast','Rig'):objects[k].hide_render=True
    shot('layout')


def build(root):
    work=root/'work'
    bpy.ops.wm.read_factory_settings(use_empty=True)
    scene=bpy.context.scene
    scene.unit_settings.system='METRIC'
    scene.unit_settings.scale_length=1
    material=pigment(work)
    hull()
    bulwark()
    fittings()
    rigging()
    plan(work)
    objects={}
    stats={}
    for key in parts:
        objects[key],stats[key]=mesh_part(scene,key,material)
        print(key,stats[key])
        objects[key].select_set(True)
    bpy.context.view_layer.objects.active=objects['Hull']
    bpy.context.view_layer.update()
    bpy.ops.export_scene.fbx(filepath=str(work/(NAME+'.fbx')),use_selection=True,
        object_types={'MESH'},apply_unit_scale=True,apply_scale_options='FBX_SCALE_UNITS',
        bake_space_transform=True,axis_forward='-Z',axis_up='Y',bake_anim=False,path_mode='STRIP')
    area=sum((x1-x0)*(w1+w0) for x0,x1,w0,w1 in zip(XS,XS[1:],WL,WL[1:]))
    all_points=[v for value in parts.values() for verts,fs,idx,tag in value for v in verts]
    low=[min(v[i] for v in all_points) for i in range(3)]
    high=[max(v[i] for v in all_points) for i in range(3)]
    data={'blender':bpy.app.version_string,'axes':'bow,port,up','min':low,'max':high,
          'reference_waterplane_m2':area,'triangles':sum(v['triangles'] for v in stats.values()),
          'parts':stats,'anchors':len(anchors),'proxies':len(boxes)}
    (root/'report'/'model.json').write_text(json.dumps(data,indent=2),encoding='utf-8')
    print('bounds',low,high,'waterplane',area,'triangles',data['triangles'])
    if '--no-render' not in sys.argv:preview(root,scene,objects)


if __name__=='__main__':
    if not bpy.app.background:raise RuntimeError('Blender --background only')
    build(Path(sys.argv[sys.argv.index('--')+1]).resolve())
