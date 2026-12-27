"""A07-09 酒馆。沿用港屋木工图元和同一图集，独立米制外壳、门洞、桌椅、灯具及吧台。
只读仓库提供的仓屋图集和现有摊主着色器生成脚本；输出须为空目录。
"""
import argparse
import json
from math import sin,cos,tau,pi
from pathlib import Path
import random
import sys

import bpy
import bmesh
from mathutils import Vector as V
from mathutils.bvhtree import BVHTree
import numpy as np

sys.dont_write_bytecode=True
sys.path.insert(0,str(Path(__file__).resolve().parent))
from export_port_warehouse import Part, X, Y, Z, O


MODEL="house_port_tavern_v1"
SOURCE="house_port_warehouse_v1"
SITE=(6,3.41,-18.2)
LAMPS=[(-1.28,-3.396,2.376),(.86,1.197,2.343),(-1.679,-.47,2.187)]


class Tavern(Part):
    def __init__(self):
        super().__init__(MODEL)
        self.random=random.Random(167509)

    def turn(self,p,levels,wood,n=10,cap=None):
        """桶身等小器物按实际截面构建。各层共享环边，与同一图集的粗糙木纹对应。"""
        p=V(p)
        base=len(self.vertices)
        for h,r in levels:
            self.vertices.extend([p+V((r*cos(i*tau/n),r*sin(i*tau/n),h)) for i in range(n)])
        uv=[(.5+.45*cos(i*tau/n),.5+.45*sin(i*tau/n)) for i in range(n)]
        last=base+n*(len(levels)-1)
        self.polygon(cap or wood,list(range(base,base+n))[::-1],uv[::-1])
        self.polygon(cap or wood,list(range(last,last+n)),uv)
        for j in range(len(levels)-1):
            for i in range(n):
                a=base+j*n+i
                b=base+j*n+(i+1)%n
                u,v=j/(len(levels)-1),(j+1)/(len(levels)-1)
                self.polygon(wood,[a,b,b+n,a+n],[(u,0),(u,1),(v,1),(v,0)])

    def base(self):
        # 入口朝局部 −Z。平台抬起避开坡面，入口正中不设门槛。
        self.wall(V((0,-3.028,0)),X,-3.435,3.435,-1.364,-.09,"stone",6.039)
        for i in range(28):
            y=-3.15+(i+.5)*.22
            self.bar((-3.49,y,-.044),(3.49,y,-.044),.218,.088,("rafter","board","oak","board")[i%4],bevel=.006)
        for y in (-3.045,-1.884):
            for x in (-3.32,-1.406,0,1.406,3.32):
                self.bar((x,y,-1.364),(x,y,-.093),.198,.2,"post",bevel=.014)
            self.bar((-3.47,y,-.165),(3.47,y,-.165),.143,.17,"post",bevel=.012)
        for j in range(4):
            y=-4.27+j*.32
            z=-.68+j*.17
            self.wall(V((0,y-.146,0)),X,-1.187,1.187,-1.26,z-.042,"stone",.313)
            self.bar((-1.221,y,z-.026),(1.221,y,z-.026),.324,.052,"oak",bevel=.008)
            self.bar((-1.22,y-.112,z-.102),(1.22,y-.112,z-.102),.063,.097,"post")
        for side in (-1,1):
            for x in (1.395,3.36):
                x*=side
                self.bar((x,-3.027,0),(x,-3.027,2.911),.157,.155,"post",bevel=.011)
                for h,w,d,key in [(.147,.207,.295,"marine"),(.318,.22,.063,"honey"),(2.62,.185,.052,"honey"),
                                   (2.69,.211,.085,"marine")]:
                    self.bar((x,-3.027,h-d/2),(x,-3.027,h+d/2),w,w,key,bevel=.008)
                sign=side if abs(x)<2 else -side
                self.bar((x,-3.025,2.127),(x+.58*sign,-3.025,2.791),.093,.109,"rafter",bevel=.009)
                self.bar((x,-3.023,2.207),(x,-2.474,2.957),.094,.092,"post",bevel=.009)
            for z in (.224,.936):
                self.bar((side*3.36,-3.068,z),(side*3.36,-1.742,z),.112,.103,"marine",bevel=.009)
            for j in range(7):
                self.bar((side*3.36,-2.884+.161*j,.267),(side*3.36,-2.884+.161*j,.9),.053,.065,"rafter")
            for z in (.238,.992):
                self.bar((side*1.45,-3.024,z),(side*3.37,-3.024,z),.1,.114,"rafter",bevel=.009)
            for j in range(10):
                x=side*(1.58+.18*j)
                self.bar((x,-3.024,.288),(x,-3.024,.943),.052,.053,"verde")

    def frame(self):
        # 双侧长窗和门洞均分块砌墙。开口下沿保留人行阻挡，摄影可从窗侧向内。
        for side in (-1,1):
            self.window_wall(V((side*2.342,-1.76,0)),X,1.137,.749)
            self.window_wall(V((side*3.48,.63,0)),Y*side,2.23,1.403)
            x=1.222*side
            self.bar((x,-1.771,0),(x,-1.771,2.927),.148,.218,"post",bevel=.009)
            self.bar((x+.08*side,-1.885,.055),(x+.08*side,-1.885,2.804),.049,.068,"honey")
            # 两扇门完全收在内墙旁，预留进出和角色镜头空间。
            for i in range(7):
                q=x+side*(.163+i*.154)
                self.bar((q,-1.535,.081),(q,-1.535,2.654),.152,.079,"verde",bevel=.005)
            for h in (.258,1.346,2.493):
                self.bar((x+side*.095,-1.483,h),(x+side*1.159,-1.483,h),.059,.122,"marine")
                self.bar((x,-1.452,h),(x+side*.49,-1.452,h),.021,.069,"strap")
            self.bar((x+side*.136,-1.482,.314),(x+side*1.12,-1.482,1.286),.054,.103,"rafter")
            self.rod((x+side*.99,-1.482,1.196),(x+side*.99,-1.388,1.196),.078,"brass",10)
            for y in (-1.675,2.927):
                x=side*3.394
                self.bar((x,y,-.121),(x,y,3.151),.204,.211,"post",bevel=.013)
                self.bar((x,y,-.138),(x,y,.697),.238,.24,"marine",bevel=.011)
            self.bar((side*3.417,-1.836,3.048),(side*3.417,3.077,3.048),.23,.181,"post",bevel=.013)
        self.wall(V((0,-1.76,0)),X,-1.23,1.23,2.772,3.097,"lime")
        self.bar((-1.398,-1.756,2.82),(1.398,-1.756,2.82),.278,.165,"marine",bevel=.008)
        self.bar((-1.436,-1.833,2.928),(1.436,-1.833,2.928),.19,.062,"honey")
        self.wall(V((0,3.009,0)),-X,-3.466,3.466,0,3.119,"chalk")
        for x in (-2.39,2.392):
            self.bar((x,2.839,.04),(x,2.839,3.052),.167,.124,"post",bevel=.007)
        for y in (-1.68,2.92):
            self.bar((-3.556,y,3.057),(3.556,y,3.057),.186,.186,"post",bevel=.01)
        for z in (.19,.407,.624,.841):
            self.bar((-3.38,2.806,z),(3.38,2.806,z),.052,.213,"rafter" if z<.5 else "board",bevel=.006)

    def window_wall(self,p,d,half,clear):
        n=d.cross(Z)
        self.wall(p,d,-half,half,0,.951,"ochre")
        self.wall(p,d,-half,half,2.403,3.076,"lime")
        for s in (-1,1):
            l,r=sorted((s*half,s*clear))
            self.wall(p,d,l,r,.951,2.403,"chalk")
            q=p+d*(s*clear)+n*.013
            self.bar(q+.883*Z,q+2.468*Z,.104,.234,"post",up=n,bevel=.009)
            # 边缘略向外翻开的窄百叶，与中央空窗形成明暗。
            for j in range(12):
                start=q+n*.046+Z*(1.05+.109*j)
                self.bar(start,start-s*d*.309+n*.186,.039,.108,"verde",up=(Z-n*.52).normalized())
            self.bar(q-s*d*.308+n*.226+Z*.971,q-s*d*.308+n*.226+Z*2.384,.062,.084,"marine",up=n)
        for z,w,h,k in ((.13,.22,.164,"post"),(.928,.328,.128,"rafter"),(2.406,.243,.132,"marine"),
                        (2.513,.297,.067,"honey")):
            self.bar(p-d*half+Z*z-n*.053,p+d*half+Z*z-n*.053,w,h,k,bevel=.007)
        for j in range(2):
            q=p-n*.184+Z*(.223+j*.271)
            self.bar(q-d*half,q+d*half,.048,.243,"board" if j else "rafter",bevel=.005)
        if clear>1:
            self.bar(p+.941*Z,p+2.421*Z,.106,.197,"post",up=n)
            self.bar(p-d*clear+1.274*Z,p+d*clear+1.274*Z,.065,.063,"marine")

    def roof(self):
        # 四面木瓦坡屋顶。逐排错开瓦缝，檐下留出通风的木桁架。
        for x in (-3.423,-2.43,-1.407,0,1.407,2.43,3.423):
            self.bar((x,-1.707,3.126),(x,-3.436,2.804),.101,.112,"post",bevel=.006)
        self.bar((-3.63,-3.025,2.828),(3.63,-3.025,2.828),.147,.177,"post",bevel=.01)
        for s in (-1,1):
            self.bar((3.394*s,-1.789,3.112),(3.394*s,3.013,3.112),.147,.19,"marine")
            def planar(u,t,end=False):
                if end:
                    return V((s*(1.946+1.914*t),.624+2.786*t*u,4.877-1.692*t))
                return V(((1.946+1.914*t)*u,.624+2.786*t*s,4.877-1.692*t))
            for end in (False,True):
                corners=[planar(a,b,end) for a,b in [(-1,.002),(1,.002),(1,1),(-1,1)]]
                self.prism(corners,[q-Z*.081 for q in corners],"deep",[(0,0),(1,0),(1,1),(0,1)])
                for i in range(10):
                    t=i*.1
                    count=round((2.786*2*(t+.1) if end else 3.892+3.828*t)/.326)
                    count=max(count,2)
                    for j in range(count):
                        l,r=-1+2*j/count+.0006,-1+2*(j+1)/count-.0006
                        a,b=t+.001,t+.111
                        top=[planar(l,a,end)+Z*.023,planar(r,a,end)+Z*.023,
                             planar(r,b,end)+Z*.068,planar(l,b,end)+Z*.068]
                        self.prism(top,[q-Z*.062 for q in top],str(self.random.randrange(8)),
                                   [(0,1),(1,1),(1,0),(0,0)],"post")
            for side in (-1,1):
                self.bar((s*1.933,.624,4.937),(s*3.89,.624+side*2.821,3.227),.158,.133,"post",bevel=.016)
            self.bar((-3.878,.624+2.74*s,3.123),(3.878,.624+2.74*s,3.123),.126,.146,"marine",bevel=.006)
            for x in (-1.96,-.92,0,.92,1.96):
                self.bar((x,.624,4.814),(x,.624+s*2.816,3.058),.109,.127,"rafter")
        self.bar((-2.11,.624,4.927),(2.11,.624,4.927),.233,.165,"marine",bevel=.022)
        for x in (-2.96,-1.478,1.478,2.96):
            self.bar((x,-1.78,2.988),(x,2.981,2.988),.142,.171,"rafter",bevel=.011)
        for i in range(7):
            self.bar((-3.589,-1.782-i*.254,3.163-i*.046),(3.589,-1.782-i*.254,3.163-i*.046),
                     .262,.06,"board" if i%2 else "rafter",up=V((0,-.18,1)))
        self.bar((-3.647,-3.446,2.793),(3.647,-3.446,2.793),.127,.17,"marine",bevel=.013)
        self.bar((-3.677,-3.517,2.813),(3.677,-3.517,2.813),.036,.047,"honey")


    def bottle(self,p,h,key):
        outline=[(0,.127),(.045,.157),(.566,.146),(.674,.105),(.692,.057),(.899,.05),(.929,.07),(.975,.067)]
        self.turn(p,[(a*h,r*h) for a,r in outline],key,8)
        self.turn(p,[(.967*h,.047*h),(1.042*h,.05*h)],"oak",7)

    def tankard(self,p,filled=False):
        p=V(p)
        self.turn(p,[(0,.069),(.022,.076),(.162,.064),(.171,.068),(.179,.065)],"oak",10,"deep")
        for h,r in ((.014,.078),(.133,.07),(.17,.071)):
            self.turn(p,[(h-.007,r),(h+.007,r)],"strap",10)
        for a,b in [((.058,0,.134),(.115,0,.134)),((.113,0,.134),(.122,0,.051)),((.122,0,.051),(.059,0,.042))]:
            self.rod(p+V(a),p+V(b),.018,"brass",6)
        if filled:
            self.rod(p+Z*.173,p+Z*.184,.121,"chalk",11)

    def cask(self,p,r,h):
        p=V(p)
        profile=[(0,.823),(.176,.913),(.485,1),(.786,.943),(1,.818)]
        self.turn(p,[(a*h,b*r) for a,b in profile],"board",14,"oak")
        for k in range(14):
            d=V((cos(tau*k/14),sin(tau*k/14),0))
            q=[p+d*(r*b)+Z*(h*a) for a,b in profile]
            for a,b in zip(q,q[1:]):
                self.rod(a,b,.009,"deep",4)
        for k,size in ((.074,.884),(.277,.983),(.746,.988),(.921,.889)):
            self.turn(p,[(k*h-.021,r*size),(k*h+.021,r*size)],"strap",14)
        self.rod(p+V((.09,.014,h-.003)),p+V((.09,.014,h+.011)),.074,"post",8)

    def chair(self,x,y,s):
        self.bar((x-.24,y,.426),(x+.24,y,.426),.442,.068,"oak",bevel=.012)
        for a in (-1,1):
            for b in (-1,1):
                u,v=x+.177*a,y+.166*b
                h=.937 if b==-s else .395
                self.bar((u,v,.001),(u,v,h),.053,.051,"post",bevel=.005)
            u=x+.177*a
            self.bar((u,y-.157,.218),(u,y+.157,.218),.032,.037,"rafter")
        for z in (.647,.81):
            self.bar((x-.211,y-s*.166,z),(x+.211,y-s*.166,z),.051,.108,"verde",bevel=.009)

    def stool(self,x,y):
        self.turn((x,y,0),[(.389,.213),(.463,.211)],"rafter",12,"oak")
        for i in range(3):
            a=tau*i/3
            d=V((cos(a),sin(a),0))
            self.rod(V((x,y,0))+d*.163,V((x,y,.413))+d*.113,.061,"post",7)

    def room(self):
        # 前侧和后侧各留一把有靠背的椅子，中央通道宽 3.12 m。
        for side,y in ((-1,-.18),(1,-.352)):
            x=2.174*side
            self.turn((x,y,0),[(.72,.564),(.796,.564)],"post",18,"board")
            self.turn((x,y,0),[(.074,.163),(.124,.194),(.213,.112),(.647,.111),(.704,.199),(.733,.203)],
                      "rafter",10)
            for i in range(4):
                d=V((cos(i*pi/2),sin(i*pi/2),0))
                self.bar(V((x,y,.072))+d*.041,V((x,y,.072))+d*.426,.097,.135,"post",bevel=.016)
            self.chair(x,y+side*.832,-side)
            self.stool(x+.852*side,y)
            self.tankard((x-.19,y+.019,.796),True)
            self.tankard((x+.162,y-.228,.796))
            self.bottle((x+.061,y+.17,.796),.343,"verde" if side==1 else "marine")
            for j in range(5):
                a=self.random.uniform(-.15,.11)
                z=self.random.uniform(-.225,-.125)
                self.rod((x+a,y+z,.797),(x+a,y+z,.804),.032,"brass")
        self.cask((-2.933,2.302,0),.357,.963)
        self.cask((-2.252,2.461,0),.31,.791)
        self.cask((2.858,2.343,0),.385,.985)
        self.cask((2.826,1.544,0),.316,.831)
        self.tankard((-2.927,2.252,.964))
        self.cask((2.786,-2.407,0),.348,.881)
        self.cask((-2.839,-2.406,0),.329,.826)
        self.tankard((-2.839,-2.441,.827))
        self.bottle((2.786,-2.395,.881),.31,"marine")

    def barroom(self):
        # 成排瓶具和桶架退到店主身后。客位到店主面部保持通视，右端留出点单空间。
        self.wall(V((0,.97,0)),X,-1.206,1.887,0,.971,"post",.431)
        for i in range(18):
            x=-1.108+.17*i
            self.bar((x,.956,.041),(x,.956,.96),.163,.058,"verde" if i%2 else "marine",bevel=.006)
        for x in (-1.17,-.378,.404,1.184,1.852):
            self.bar((x,.925,.04),(x,.925,.979),.097,.079,"post",bevel=.008)
        for z in (.103,.875):
            self.bar((-1.243,.915,z),(1.915,.915,z),.097,.119,"rafter",bevel=.009)
            self.bar((-1.243,.86,z),(1.915,.86,z),.014,.026,"honey")
        for i in range(3):
            self.bar((-1.26,1.0+.18*i,1.003),(1.96,1.0+.18*i,1.003),.178,.074,"oak",bevel=.007)
        self.rod((-1.17,.736,.211),(1.843,.736,.211),.045,"brass",9)
        for x in (-1.139,.279,1.781):
            self.bar((x,.957,.211),(x,.731,.211),.046,.055,"post")
        for i in range(3):
            self.tankard((-.883+.262*i,1.061+.093*(i%2),1.041),i!=0)
        for j in range(3):
            self.bottle((1.268+.169*j,1.207+.059*(j%2),1.041),(.312,.391,.302)[j],("marine","amber","verde")[j])
        # 纸账簿、横放的笔杆和分币盘。
        self.bar((.326,1.132,1.056),(.79,1.132,1.056),.296,.029,"post")
        self.bar((.334,1.132,1.079),(.781,1.132,1.079),.285,.017,"chalk")
        self.bar((.562,.984,1.088),(.562,1.274,1.088),.009,.003,"board")
        self.rod((.601,1.029,1.095),(.755,1.181,1.095),.009,"strap",5)
        self.turn((-.056,1.112,1.04),[(0,.119),(.026,.143)],"brass",14)
        for j in range(8):
            x=-.106+.073*(j%3)
            y=1.051+.055*(j//3)
            self.rod((x,y,1.065),(x,y,1.077),.039,"honey",8)
        for x in (-1.69,-.458,.833,2.09):
            self.bar((x,2.706,0),(x,2.706,2.611),.118,.133,"post",bevel=.008)
        for shelf,h in enumerate((.81,1.364,1.925,2.529)):
            self.bar((-1.776,2.669,h-.03),(2.161,2.669,h-.03),.342,.06,"rafter",bevel=.008)
            self.bar((-1.776,2.501,h-.044),(2.161,2.501,h-.044),.043,.048,"marine")
            if shelf==3:
                continue
            for j in range(15):
                if j in (4,9,14): continue
                x=-1.489+j*.259
                if (j+2*shelf)%5==2:
                    self.tankard((x,2.641,h))
                else:
                    self.bottle((x,2.626,h),self.random.uniform(.235,.399),("amber","verde","marine","post")[(j+2*shelf)%4])

    def lanterns(self):
        for x,y,z in LAMPS:
            p=V((x,y,z))
            self.rod(p-Z*.126,p+Z*.123,.171,"amber",6)
            self.turn(p,[(-.156,.106),(-.124,.108)],"strap",6)
            self.turn(p,[(.123,.131),(.155,.131),(.214,.061),(.233,.064)],"strap",6)
            for i in range(6):
                q=p+.094*V((cos(i*tau/6),sin(i*tau/6),0))
                self.rod(q-Z*.136,q+Z*.136,.013,"brass",5)
            top=2.808 if y<-2 else 2.987
            self.rod(p+Z*.22,(x,y,top),.016,"strap",6)
            if y>-2:
                self.bar((-3.402,y,top),(3.402,y,top),.089,.112,"post")

    def sign(self):
        # 正面深青木牌。木啤酒杯和泡沫是浮雕，近景不受字体、语言或贴花资源限制。
        p=V((1.991,-3.593,2.146))
        outline=[(-.514,-.262),(-.397,-.38),(.397,-.38),(.514,-.262),
                 (.514,.262),(.397,.38),(-.397,.38),(-.514,.262)]
        self.faceboard(p,X,outline,Y*.077,"post")
        for i,key in enumerate(("honey","marine")):
            f=.958-.069*i
            self.faceboard(p-Y*(.013+.011*i),X,[(u*f,v*f) for u,v in outline],Y*.021,key)
        for side in (-1,1):
            x=p.x+.322*side
            self.rod((x,-3.532,2.45),(x,-3.532,2.826),.026,"strap")
            self.rod((x,-3.366,2.826),(x,-3.581,2.826),.054,"post")
            self.rod((x,-3.632,2.382),(x,-3.58,2.382),.04,"brass")
            self.rod((x,-3.639,2.054),(x,-3.603,2.054),.064,"brass")
        p-=.035*Y
        self.faceboard(p,X,[(-.174,-.216),(.128,-.216),(.109,.137),(-.153,.137)],Y*.04,"oak")
        for x in (-.123,-.055,.018,.076):
            self.bar(p+V((x,-.012,-.214)),p+V((x,-.012,.125)),.012,.019,"post")
        for z in (-.187,.06):
            self.bar(p+V((-.181,-.028,z)),p+V((.139,-.028,z)),.037,.04,"honey")
        for a,b in [((.124,.087),(.222,.087)),((.222,.087),(.252,.063)),
                  ((.252,.063),(.232,-.081)),((.232,-.081),(.129,-.121))]:
            self.rod(p+V((a[0],-.018,a[1])),p+V((b[0],-.018,b[1])),.044,"brass",8)
        for x,z,r in [(-.134,.137,.09),(-.084,.154,.124),(-.021,.159,.149),(.047,.134,.091),(.105,.14,.096)]:
            self.rod(p+V((x,-.049,z)),p+V((x,.012,z)),r,"chalk",11)

    def construct(self):
        self.base()
        self.frame()
        self.roof()
        self.room()
        self.barroom()
        self.lanterns()
        self.sign()
        return self.bake(bpy.data.materials.new(SOURCE))



def validate(obj):
    mesh=obj.data
    bm=bmesh.new()
    bm.from_mesh(mesh)
    bm.transform(obj.matrix_world)
    tree=BVHTree.FromBMesh(bm)
    points=np.asarray([tuple(v.co) for v in bm.verts])[:,[0,2,1]]*np.array([-1,1,-1])
    uv=np.asarray([tuple(q.uv) for q in mesh.uv_layers.active.data])
    du,dv=np.diff(uv.reshape((-1,3,2)),axis=1).transpose((1,0,2))
    bad=int((np.abs(du[:,0]*dv[:,1]-du[:,1]*dv[:,0])<1e-12).sum())
    if bad or uv.min()<0 or uv.max()>1 or not np.isfinite(uv).all():
        raise ValueError("UV mismatch "+str(bad))
    def check(condition,title):
        if not condition: raise ValueError(title)
    check(all(edge.is_manifold for edge in bm.edges),"non manifold")
    check(all(f.calc_area()>1e-9 for f in bm.faces),"zero area")
    # 回读后的实际网格。门洞由身高、宽度方向的穿透射线核实。
    rays=0
    for x in np.arange(-1.131,1.133,.023):
        for h in np.arange(.053,2.71,.037):
            hit=tree.ray_cast(V((-x,1.99,h)),-Y,.664)[0]
            check(hit is None,"Door frame "+str(hit))
            rays+=1
    heights={}
    for label,x,z,y in [("porch",0,-2.35,0),("floor",0,.121,0),("bar",.23,.999,1.04),
            ("seatLeft",-2.174,-1.012,.46),("seatRight",2.174,.48,.46),
            *[("step"+str(i+1),0,-4.27+i*.32,-.68+i*.17) for i in range(4)]]:
        h=tree.ray_cast(V((-x,-z,y+.29)),-Z,.38)[0]
        check(h and abs(h.z-y)<.001,"unexpected height "+label+" "+str(h))
        heights[label]=round(h.z,5)
    report=dict(triangles=len(bm.faces),vertices=len(bm.verts),minXYZ=points.min(axis=0).tolist(),
                maxXYZ=points.max(axis=0).tolist(),uv=[uv.min(),uv.max()],degenerateUv=bad,
                clearDoorRays=rays,heights=heights,site=SITE)
    bm.free()
    return report


def run():
    cmd=argparse.ArgumentParser()
    cmd.add_argument("--directory",type=Path,required=True)
    out=cmd.parse_args(sys.argv[sys.argv.index("--")+1:]).directory.resolve()
    if out.exists() and any(out.iterdir()): raise ValueError("请指定空输出目录")
    out.mkdir(parents=True,exist_ok=True)
    bpy.ops.wm.read_factory_settings(use_empty=True)
    obj=Tavern().construct()
    bpy.context.view_layer.update()
    before=validate(obj)
    path=str(out/(MODEL+".fbx"))
    bpy.ops.export_scene.fbx(filepath=path,use_selection=True,object_types={"MESH"},
        apply_unit_scale=True,apply_scale_options="FBX_SCALE_UNITS",bake_space_transform=True,
        axis_forward="-Z",axis_up="Y",bake_anim=False, use_custom_props=False)
    bpy.ops.wm.read_factory_settings(use_empty=True)
    bpy.ops.import_scene.fbx(filepath=path, use_anim=False)
    bpy.context.view_layer.update()
    obj,=[o for o in bpy.context.scene.objects if o.type=="MESH"]
    data=validate(obj)
    if before["triangles"]!=data["triangles"]: raise ValueError("FBX triangle loss")
    (out/"roundtrip.json").write_text(json.dumps(data,indent=2),encoding="utf-8")
    # 既有摊主骨架和 UV，另制布料色。围裙仍由运行时单独染色。
    import export_trader as merchant
    merchant.MAIN.update(headwrap="692249",skirt="75293C",linen="F8D88E")
    merchant.ACCENT.update(band="893C6A",fold="4D1631",ivory="DCA761",jade="D9831A",
                           lining="A94E38",bead="347D89",dark="38182B")
    merchant.palette(out/"crew_tavern_keeper_v1_albedo.png",dyed=False)
    print("Tavern OK",data)


if __name__=="__main__":
    run()

