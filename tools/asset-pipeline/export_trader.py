"""A04-06.3 岸上市集摊主。只读原骨架和片段，复用导出工具的截面、贴图空间和绑定检查。"""
import argparse
import json
from math import sin, cos, pi, tau, sqrt, tanh
from pathlib import Path
import sys

import bpy
from mathutils import Vector as V
import numpy as np

sys.dont_write_bytecode=True
sys.path.insert(0,str(Path(__file__).resolve().parent))
import export_old_sailor as core
from export_old_sailor import X, Y, Z, shape, lerp_weights, between, play, sample, GAME


MODEL="crew_trader_v1"
ATLAS=MODEL+"_albedo.png"
SIZE=2048
core.MODEL=MODEL
core.ATLAS=ATLAS
MAIN={"linen":"F5E5BE","skirt":"285C62","face":"91472A","skin":"914A2F",
      "apron":"E5DCCA","bib":"EFE7D4","headwrap":"D6851B","shoe":"61351F"}
ACCENT={"eyes":"E5D2B6","pupil":"201510","gleam":"FFFCE2","iris":"783C1D",
        "shadow":"5C281C","lash":"271717","lip":"93402F","mouth":"501B18",
        "rose":"A65031","ear":"7D3822","hair":"211614","curl":"33201D",
        "gold":"E3A851","copper":"B26739","coin":"E4BF66","jade":"2F8780",
        "ivory":"E3CA97","belt":"6C361E","purse":"914A27","hide":"A8683B",
        "tie":"D6CAB3","seam":"E9E3CC","stripe":"9F4431","sandal":"422B22",
        "fold":"B55D16","nail":"B76846","band":"E49E32","sock":"C3B697",
        "lining":"387777","bead":"BC502C","dark":"203D3B","edge":"B99C6E"}
MAP={key:(i%4*512,i//4*512,512) for i,key in enumerate(MAIN)}
MAP.update({key:(i%8*256,1024+i//8*256,256) for i,key in enumerate(ACCENT)})
DYEABLE={"apron","bib","tie","seam"}


def palette(path,dyed=False):
    r=np.random.default_rng(167509)
    pixels=np.ones((SIZE,SIZE,4),dtype=np.float32)
    for key,(x0,y0,size) in MAP.items():
        y,x=np.indices((size-16,size-16),dtype=np.float32)
        u,v=(x+.5)/(size-16),(y+.5)/(size-16)
        def field(n,m):
            f=r.standard_normal((m+1,n+1),dtype=np.float32)
            i,j=(u*n).astype(int),(v*m).astype(int)
            a,b=.5-.5*np.cos(pi*(u*n-i)),.5-.5*np.cos(pi*(v*m-j))
            return ((1-b)*((1-a)*f[j,i]+a*f[j,i+1])+b*((1-a)*f[j+1,i]+a*f[j+1,i+1]))
        big,fine,grain=field(7,8),field(37,41),r.standard_normal(u.shape,dtype=np.float32)
        c=np.array(list(bytes.fromhex((MAIN|ACCENT)[key])),dtype=np.float32)
        shade=2.3*big+1.7*fine+1.8*grain
        edge=np.minimum(v,1-v)
        if key in DYEABLE|{"headwrap","band","fold","linen","skirt","lining","ivory","sock"}:
            shade+=4.7*field(55,12)+3.4*grain+7*np.sin(2.07*x)*np.cos(2.07*y)
            shade-=20*np.exp(-edge*21)
            if key in {"headwrap","skirt"}:
                shade+=9*np.sin(23*v+big*.7)
                c=np.broadcast_to(c,(*x.shape,3)).copy()
                c[(abs(edge-.082)<.011)|(abs(edge-.127)<.006)]=[242,195,106]
                if key=="headwrap":
                    c[abs(v-.175)<.026]=[117,51,29]
                    symbol=abs((u*25)%1-.5)+abs((v-.245)*6.5)
                    c[abs(symbol-.251)<.047]=[246,202,113]
            if key=="band":
                wave=19*v+.94*np.sin(tau*u)+.128*big
                shade+=9*np.cos(wave)+8*np.sin(wave)-17*np.maximum(0,np.cos(wave+.6))**5
            if key in ("apron","bib"):
                shade+=13*np.sin(35*u+.54*big)
                shade-=32*(abs(edge-.054)<.015)+16*(abs(edge-.085)<.007)
                shade-=31*(abs(abs((u*13)%1-.5)+abs(v-.138)*7-.32)<.05)
                shade-=24*(((x%13)<8)&(abs(edge-.032)<.005))
                shade-=12*np.clip(big+grain*.42-1.28,0,1)
        if key in {"shoe","belt","purse","hide","sandal"}:
            shade+=7.4*field(33,18)+4.9*fine+5*grain+14*np.exp(-edge*20)
            shade+=18*(np.sin(tau*(6*v+.143*big))>.95)
            shade+=49*((abs(v-.834)<.018)&(x%13<7))
        if key in {"hair","curl"}:
            shade+=4.4*field(80,17)+2*grain
        if key in {"gold","coin","copper","jade"}:
            shade+=18*np.sin(v*pi)+29*(v>.86)
        if key in {"face","skin","rose"}:
            shade+=1.9*grain+1.5*fine-15*(1-v)**5
            shade-=10*(fine+grain*.31>2.04)
        rgb=np.clip((c+shade[:,:,None])/255,0,1)
        if dyed and key in DYEABLE:
            rgb=rgb*np.array([.79,.305,.175])
        linear=np.where(rgb<.04045,rgb/12.92,((rgb+.055)/1.055)**2.4)
        pixels[y0:y0+size,x0:x0+size,:3]=np.pad(linear,((8,8),(8,8),(0,0)),mode="edge")
    image=bpy.data.images.new(MODEL,width=SIZE,height=SIZE,alpha=False,float_buffer=True)
    image.pixels.foreach_set(pixels.ravel())
    scene=bpy.context.scene
    scene.view_settings.view_transform="Standard"
    scene.render.image_settings.file_format="PNG"
    scene.render.image_settings.color_mode="RGB"
    scene.render.image_settings.color_depth="8"
    scene.render.dither_intensity=0
    image.save_render(str(path),scene=scene)


class Trader(core.Tailor):
    def face(self,indices,key,uv,smooth):
        x,y,w=MAP[key]
        self.faces.append(indices)
        self.uv.extend([((x+8+(w-16)*u)/SIZE,(y+8+(w-16)*v)/SIZE) for u,v in uv])
        self.meta.append((0 if key in DYEABLE else 1,smooth))

    def features(self):
        self.head=True
        h="Head"
        # 圆颊、柔和下颌和抬起的嘴角。面片都按相同的眼眶曲面定位。
        profile=[(1.446,.059,-.019,.032),(1.455,.077,-.036,.053),(1.472,.087,-.058,.072),
                 (1.493,.094,-.084,.086),(1.514,.095,-.096,.095),(1.536,.094,-.107,.102),
                 (1.55,.096,-.112,.105),(1.565,.091,-.116,.101),(1.576,.086,-.116,.098),
                 (1.587,.09,-.114,.096),(1.599,.093,-.112,.097),(1.621,.089,-.112,.098),
                 (1.647,.083,-.105,.094),(1.678,.067,-.087,.079),(1.706,.031,-.056,.052)]
        self.loft([(z,(f+b)/2,0,(f-b)/2,w) for z,f,b,w in profile],"face",h,36,.927)
        def skin(y,z,dz=0):
            i=max(0,min(len(profile)-2,sum(q[0]<z for q in profile)-1))
            a,b=profile[i:i+2]
            t=min(1,max(0,(z-a[0])/(b[0]-a[0])))
            front,rear,w=[q*(1-t)+r*t for q,r in zip(a[1:],b[1:])]
            rx=(front-rear)/2
            return V((rear+rx+rx*max(0,1-(abs(y)/w)**(2/.927))**(.927/2)+dz,y,z))
        for s in (-1,1):
            ear=V((-.018,s*.098,1.54))
            self.oval(ear,(.018,.015,.027),"skin",h,13,8,-s*.16)
            self.oval(ear+Y*.013*s,(.012,.006,.017),"ear",h,11,6)
            self.oval(ear+V((.007,.01*s,-.018)),(.006,.006,.006),"gold",h,9,5)
            self.tube([ear+V((.005,(.011+.017*cos(i*tau/18))*s,-.038+.021*sin(i*tau/18))) for i in range(19)],.0026,"gold",h,7)
            self.oval(ear+V((.005,s*.011,-.058)),(.006,.007,.009),"jade",h,8,5)
            def eye(u,v,lift=0):
                return skin(s*(.0376+.022*u),1.574+.00195*u+v*.00793,.001+.0036*(1-u*u)*(1-.31*v*v)+lift)
            def lens(key,x,z,du,dv,d):
                rings=[]
                for t,delta in ((1,-.001),(1,d),(.59,d+.00021),(.25,d+.00023)):
                    rings.append([eye(du+t*x*cos(i*tau/20),dv+t*z*sin(i*tau/20),delta) for i in range(20)])
                self.surface(rings,key,h)
            lens("eyes",1,1,0,0,0)
            lens("lash",.359,.992,-.027,.032,.0006)
            lens("iris",.309,.897,-.027,.036,.00094)
            lens("pupil",.194,.607,-.027,.048,.00123)
            lens("gleam",.054,.158,-.026-s*.076,.263,.00165)
            for sign in (-1,1):
                line=[eye(j*.098,sign*sqrt(1-(j*.098)**2),.0008) for j in range(-10,11)]
                self.tube(line,[(.0021+.0012*sin(j*pi/20),.0026) for j in range(21)],"ear" if sign>0 else "skin",h)
                if sign==1:
                    self.tube([q+X*.0021-Z*.00079 for q in line],.00134,"lash",h,6)
            brow=[skin(y*s,z+.00086*s,.0021) for y,z in [(.012,1.596),(.026,1.6),(.042,1.601),(.058,1.597),(.072,1.591)]]
            self.tube(brow,[(.0022,.0023),(.0039,.0031),(.0035,.0029),(.0034,.0022),(.00074,.0011)],"lash",h,8)
            self.tube([skin(y*s,z,.00061) for y,z in [(.031,1.559),(.043,1.558),(.059,1.564)]],
                      [.00031,.00071,.00032],"ear",h,5)
            self.oval((.105,s*.016,1.535),(.0121,.0132,.009),"skin",h,11,7)
            self.oval((.111,s*.0133,1.53),(.006,.0061,.0029),"shadow",h,9,5)
            self.tube([skin(y*s,z,.00038) for y,z in [(.026,1.531),(.042,1.521),(.047,1.512)]],
                      [.00039,.00086,.00024],"ear",h,5)
        self.loft([(1.528,.105,0,.008,.011),(1.537,.108,0,.019,.018),(1.544,.108,0,.019,.015),
                   (1.553,.099,0,.016,.014),(1.574,.087,0,.013,.011),(1.589,.082,0,.011,.015)],
                  "skin",h,16,.897)
        self.oval((.113,0,1.539),(.0168,.0156,.0099),"rose",h,14,8)
        for key,offset,amount in [("lip",-.004,.0051),("lip",.004,.0047),("mouth",0,.0017)]:
            centers=[]
            widths=[]
            for j in range(-8,9):
                y=j*.00467
                f=1-(j/8)**2
                z=1.504+.008*(1-f)+offset*f
                if offset>0:z+=.0017*sin(j*.86)**2
                centers.append(skin(y,z,.001+(.0098 if not offset else .0067)*f))
                widths.append((.00051+amount*f,.00056+amount*f))
            self.tube(centers,widths,key,h,8)
        self.oval(skin(.047,1.521,.0017),(.0016,.0018,.0019),"shadow",h,7,5)
        # 发际细辫和低髻露在宽头巾外侧，柜台远景仍有完整剪影。
        self.loft([(1.523,-.069,0,.048,.076),(1.573,-.071,0,.065,.095),(1.606,-.048,0,.092,.108),
                   (1.64,-.027,0,.111,.111),(1.681,-.024,0,.089,.091)],"hair",h,24,.94,.011)
        for j in range(22):
            a=j*tau/22
            q=V((-.013+.102*cos(a),.1*sin(a),1.577+.05*cos(a)+.007*sin(2*a)))
            self.tube([q+Z*.002-X*.004,q+Z*.014+X*.003,q+Z*.036-X*.008+Y*.007,q+Z*.055-X*.012],[.005,.016,.016,.011],"curl" if j%3 else "hair",h,8)
        self.oval((-.139,.003,1.539),(.067,.08,.064),"hair",h,16,9)
        for j in range(11):
            a=j*tau/11
            self.oval((-.158,.059*cos(a),1.539+.042*sin(a)),(.045,.024,.025),"curl",h,9,6)
        def slant(q,j,a):
            return q+Z*(.022*cos(a)+.011*sin(a)+.003*sin(3*a+j*.64))
        self.loft([(1.602,-.018,0,.123,.121),(1.615,-.019,0,.129,.127),(1.635,-.016,0,.132,.13),
                   (1.653,-.021,0,.132,.127),(1.667,-.021,0,.129,.126)],"headwrap",h,32,.931,.014,warp=slant)
        self.loft([(1.628,-.024,0,.107,.114),(1.669,-.025,0,.122,.118),(1.699,-.028,0,.119,.116),
                   (1.724,-.039,0,.101,.099),(1.742,-.041,0,.059,.068),(1.747,-.042,0,.031,.039)],"band",h,26,.936,.024)
        knot=V((.036,-.106,1.669))
        self.oval(knot,(.038,.039,.036),"fold",h,15,8)
        for j in range(2):
            s=-1 if j else 1
            self.tube([knot,knot+V((s*.019,-.017,.021)),knot+V((s*.038,-.029,.039)),knot+V((s*.041,-.023,.052)),knot+V((s*.021,-.009,.041))],
                      [(.013,.009),(.024,.014),(.038,.013),(.026,.011),(.014,.014)],"headwrap",h,10,up=Y)
        self.oval(knot+V((.027,-.021,-.001)),(.011,.009,.011),"jade",h,9,5)
        self.head=False



    def clothing(self):
        def spine(q):
            return lerp_weights(q.z,[(.914,"Hips"),(1.051,"Spine"),(1.185,"Spine1"),(1.33,"Spine2")])
        self.loft([(1.351,-.019,0,.076,.075),(1.402,-.016,0,.068,.068),
                   (1.462,-.011,0,.064,.064),(1.502,-.006,0,.063,.06)],"skin",
                  ["Spine2",between("Spine2","Neck",.37),"Neck",between("Neck","Head",.81)])
        self.loft([(.914,0,0,.121,.153),(.971,.006,0,.126,.163),(1.012,.007,0,.134,.175),
                   (1.075,.011,0,.129,.164),(1.129,.013,0,.134,.164),(1.195,.016,0,.148,.177),
                   (1.247,.011,0,.146,.189),(1.303,-.002,0,.133,.193),(1.353,-.018,0,.109,.186),
                   (1.386,-.021,0,.081,.137),(1.405,-.021,0,.075,.082)],"linen",spine,28,.891,.019)
        # 亚麻圆领和沿锁骨布置的珠串。
        self.loft([(1.367,-.019,0,.1,.131),(1.382,-.018,0,.09,.118),
                   (1.4,-.017,0,.079,.087)],"ivory",spine,28,.92,.031,
                   warp=lambda q,j,a:q-Z*(.031*max(0,cos(a))))
        self.loft([(1.32,.084,0,.037,.033),(1.352,.079,0,.032,.067),
                   (1.387,.045,0,.034,.074),(1.411,.013,0,.038,.06)],"skin",spine,18,.9)
        necklace=[]
        for i in range(19):
            t=(i-9)/9
            z=1.342+.056*t*t
            p=V((.13-.095*t*t,.092*t,z))
            necklace.append(p)
            self.oval(p,(.007,.007,.007),"jade" if i%3 else "gold",spine,8,5)
        self.tube([necklace[0]-X*.027]+necklace+[necklace[-1]-X*.027],.0026,"belt",spine,5)
        self.oval((.136,0,1.331),(.008,.014,.014),"gold",spine,13,7)
        self.oval((.144,0,1.331),(.006,.01,.01),"jade",spine,10,6)
        # 半裙沿前后中缝混合双腿影响，屈膝区按高度向小腿平滑过渡，每点不超过四个权重。
        def cloth(q):
            mix=.5+.5*tanh(q.y*12)
            if q.z>.677:
                b=max(0,min(1,(q.z-.677)/.196))
                return {"Hips":b,"LeftUpLeg":mix*(1-b),"RightUpLeg":(1-mix)*(1-b)}
            k=max(0,min(1,(.563-q.z)/.246))
            return {"LeftUpLeg":mix*(1-k),"RightUpLeg":(1-mix)*(1-k),"LeftLeg":mix*k,"RightLeg":(1-mix)*k}
        skirt=[(.239,-.02,0,.23,.28),(.261,-.018,0,.237,.28),(.303,-.017,0,.232,.274),
               (.382,-.012,0,.222,.263),(.471,-.006,0,.208,.249),(.561,0,0,.198,.249),
               (.64,.001,0,.185,.228),(.719,-.002,0,.169,.219),(.79,-.003,0,.15,.198),
               (.851,-.008,0,.141,.193),(.927,.002,0,.132,.178),(.96,.004,0,.127,.165)]
        self.loft(skirt,"skirt",cloth,40,.903,.043,
                  warp=lambda p,j,a:p+Z*(.014*sin(3*a+.2*j)+.008*cos(7*a))*(1-j/12))
        # 单独建围裙前片，每道横截面沿本体外形弯曲，避免直板穿过腰腹。
        def fabric(levels,key,weight):
            rings=[]
            for j,(z,cx,rx,w,arc) in enumerate(levels):
                row=[]
                for i in range(19):
                    t=(i-9)/9
                    a=t*arc
                    x=cx+rx*cos(a)+(.006 if key=="apron" else .002)*sin(9*a+.38*j)
                    height=z+.006*sin(4*a+.52*j)
                    row.append(V((x,w*sin(a),height)))
                rings.append(row+[q-X*.009 for q in row[::-1]])
            self.surface(rings,key,weight)
        fabric([(z,cx,rx+.026,ry+.019,1.064) for z,cx,_,rx,ry in skirt if z>=.382],"apron",cloth)
        fabric([(.924,.003,.153,.192,.673),(.998,.009,.153,.189,.701),
                (1.069,.014,.145,.184,.734),(1.135,.016,.152,.183,.699),
                (1.195,.016,.167,.188,.673),(1.242,.013,.167,.203,.602),
                (1.291,.001,.154,.218,.571)],"bib",spine)
        for s in (-1,1):
            line=[(.132,s*.103,1.264),(.108,s*.114,1.322),(.067,s*.119,1.367),
                  (.009,s*.129,1.394),(-.036,s*.126,1.398),(-.107,s*.11,1.363),
                  (-.14,s*.082,1.303),(-.151,s*.053,1.239),(-.146,s*.007,1.167),
                  (-.137,-s*.039,1.099),(-.13,-s*.077,1.016),(-.117,-s*.109,.957)]
            self.tube(line,[(.007,.021)]*len(line),"tie",spine,10,up=X)
            self.oval((.149,s*.1,1.272),(.007,.011,.011),"copper",spine,11,6)
            self.oval((.155,s*.1,1.272),(.004,.006,.006),"gold",spine,9,5)
        self.loft([(.895,.005,0,.162,.2),(.904,.006,0,.164,.201),
                   (.953,.006,0,.16,.194),(.966,.008,0,.155,.191)],"belt","Hips",28,.847)
        for z in (.902,.955):
            self.tube([(.171,-.039,z),(.171,.039,z)],.0057,"copper","Hips")
        for y in (-.039,.039):
            self.tube([(.171,y,.902),(.171,y,.955)],.0055,"gold","Hips")
        self.tube([(.178,-.039,.929),(.178,.014,.929)],.004,"gold","Hips",6)
        # 抽绳找零袋和露边铜币。
        self.loft([(.74,.09,-.217,.036,.038),(.766,.092,-.219,.064,.07),
                   (.82,.091,-.222,.071,.072),(.866,.09,-.219,.048,.047),
                   (.882,.091,-.213,.039,.04),(.91,.09,-.212,.054,.051)],"purse","Hips",15,.93,.061)
        self.loft([(.868,.093,-.215,.047,.046),(.883,.093,-.215,.046,.045)],"edge","Hips",15)
        self.tube([(.123,-.217,.872),(.14,-.179,.907),(.111,-.155,.956),(.083,-.161,.931),
                   (.067,-.207,.882)],.008,"hide","Hips",6)
        for i in range(3):
            self.oval((.1+i*.014,-.229,.909+i*.007),(.005,.019,.018),"coin","Hips",11,7)
        self.oval((-.167,0,.932),(.028,.036,.03),"tie","Hips")
        for s in (-1,1):
            self.tube([(-.165,0,.932),(-.192,s*.05,.935),(-.179,s*.067,.902),(-.161,s*.01,.932)],
                      [(.012,.023)]*4,"tie","Hips",9,up=X)
            self.tube([(-.166,0,.934),(-.169,s*.038,.841),(-.191,s*.057,.74),(-.219,s*.074,.66+.04*s)],
                      [(.007,.022)]*4,"tie",cloth,8,up=X)

    def arms(self,s,prefix):
        upper,lower,hand=[prefix+k for k in ("Arm","ForeArm","Hand")]
        def weight(p):
            return lerp_weights(abs(p.y),[(.126,"Spine2"),(.181,prefix+"Shoulder"),(.234,upper),
                      (.414,upper),(.51,lower),(.708,lower),(.773,hand)])
        def tube(rows,key,fold=0):
            rings=[]
            for j,(y,w,h) in enumerate(rows):
                x=-.014-.028*min(1,max(0,(y-.13)/.35))-.104*max(0,y-.752)
                z=1.358-.149*(y-.13)
                ring=[]
                for i in range(18):
                    a=tau*i/18
                    r=1+fold*sin(6*a+.76*j)
                    ring.append(V((x+w*cos(a)*r,y*s,z+h*sin(a)*r)))
                rings.append(ring)
            self.surface(rings,key,weight)
        tube([(.123,.078,.057),(.16,.087,.069),(.201,.095,.084),(.236,.09,.083),
              (.303,.078,.072),(.351,.072,.067),(.384,.079,.066),(.417,.072,.063),
              (.43,.078,.069),(.456,.072,.063),(.49,.071,.062),(.515,.062,.061)],"linen",.055)
        tube([(.481,.081,.073),(.491,.078,.069),(.51,.074,.066),(.526,.077,.069),(.537,.074,.067)],"ivory",.021)
        tube([(.512,.077,.069),(.521,.078,.071)],"edge")
        tube([(.513,.064,.058),(.551,.059,.051),(.592,.055,.047),(.644,.047,.04),(.684,.039,.034),
              (.721,.033,.028),(.753,.031,.024),(.776,.035,.021),(.79,.04,.023),(.819,.039,.018),(.828,.035,.013)],"skin")
        if s>0:
            for i in range(3):
                y=.685+.014*i
                w=.044-.002*i
                tube([(y,w,w-.005),(y+.01,w,w-.005)],"jade" if i==1 else "gold")
        j1,j2,j3=[hand+"Index"+str(i) for i in (1,2,3)]
        for i,f in enumerate((.893,.96,.915,.767)):
            start=V((-.022-i*.0182,s*.813,1.256))
            pts=[start+V(((1.5-i)*t*.0028,s*t*.103*f,-.039*f*t**1.55)) for t in (0,.193,.414,.692,.915,1)]
            self.tube(pts,[.01,.0097,.0093,.0085,.0081,.0052],"skin",[hand,j1,j1,j2,j3,j3],8)
            self.oval(pts[-2]+V((0,s*.004,.005)),(.0049,.0056,.0024),"nail",j3,7,5)
        t1,t2,t3=[hand+"Thumb"+str(i) for i in (1,2,3)]
        self.tube([(x,s*y,z) for x,y,z in [(-.017,.773,1.265),(-.003,.786,1.259),
                   (.012,.81,1.258),(.022,.833,1.249),(.027,.853,1.246),(.027,.864,1.242)]],
                  [.0177,.0166,.0149,.012,.011,.007],"skin",[hand,t1,t1,t2,t3,t3],9)

    def legs(self,s,prefix):
        shin,foot,toe=[prefix+k for k in ("Leg","Foot","ToeBase")]
        def sole(p):
            return lerp_weights(p.x,[(.073,foot),(.142,toe)])
        def warp(p,j,a):
            return p+Y*s*(-.072*(p.x+.024)+.004*cos(a))
        def shoe(p):
            return sole(p) if p.z<.075 else lerp_weights(p.z,[(.075,foot),(.16,shin)])
        self.loft([(z,x,s*.109,r,w) for z,x,r,w in [(.073,-.019,.042,.047),(.118,-.019,.05,.044),
                   (.167,-.017,.052,.051),(.249,-.013,.06,.055),(.327,-.011,.063,.06),(.41,-.008,.057,.053)]],
                  "sock",shoe,14)
        self.loft([(-.0049,.049,s*.11,.135,.054),(.011,.049,s*.11,.138,.059),
                   (.018,.049,s*.11,.138,.06)],"sandal",sole,18,.69,warp=warp)
        self.loft([(.014,.048,s*.11,.137,.059),(.029,.046,s*.11,.133,.059),
                   (.046,.039,s*.11,.127,.057),(.071,.004,s*.11,.089,.055),
                   (.092,-.013,s*.11,.069,.053),(.107,-.013,s*.11,.061,.052)],"shoe",shoe,18,.77,warp=warp)
        self.loft([(.093,-.013,s*.11,.064,.056),(.113,-.013,s*.11,.061,.055)],"hide",shoe,16,.86)
        self.oval((.057,.11*s,.085),(.007,.014,.008),"copper",shoe,9,6)



def main():
    cli=argparse.ArgumentParser()
    cli.add_argument("--source",type=Path,required=True)
    cli.add_argument("--directory",type=Path,required=True)
    cli.add_argument("--preview",action="store_true")
    args=cli.parse_args(sys.argv[sys.argv.index("--")+1:])
    out=args.directory.resolve()
    out.mkdir(parents=True,exist_ok=True)
    if not bpy.app.background or any(out.iterdir()):
        raise ValueError("须在 Blender 后台使用独立空目录")
    bpy.ops.wm.read_factory_settings(use_empty=True)
    bpy.ops.import_scene.fbx(filepath=str(args.source.resolve()),use_image_search=False,use_anim=True)
    scene=bpy.context.scene
    rig=next(o for o in scene.objects if o.type=="ARMATURE")
    original=next(o for o in scene.objects if o.type=="MESH")
    original.name="Baseline"
    clips={a.name.split("|")[-1]:a for a in bpy.data.actions}
    rig.data.pose_position="REST"
    bpy.context.view_layer.update()
    obj=Trader().build(rig)
    obj.data.materials[0].name=MODEL+"_apron"
    report=core.binding(obj,args.source,out)
    report.update({"model":MODEL,"blender":bpy.app.version_string,"poses":{}})
    palette(out/ATLAS)
    bpy.ops.object.select_all(action="DESELECT")
    for actor in (rig,obj):
        actor.select_set(True)
    bpy.context.view_layer.objects.active=rig
    path=str(out/(MODEL+".fbx"))
    bpy.ops.export_scene.fbx(filepath=path,use_selection=True,object_types={"ARMATURE","MESH"},
        apply_unit_scale=True,apply_scale_options="FBX_SCALE_UNITS",add_leaf_bones=False,
        axis_forward="-Z",axis_up="Y",bake_anim=False)
    rig.name="BeforeRig"
    obj.name="BeforeBody"
    for item in (rig,original,obj):
        item.hide_render=True
    bpy.ops.import_scene.fbx(filepath=path,use_image_search=False,use_anim=False)
    test=next(o for o in scene.objects if o.type=="ARMATURE" and o!=rig)
    body=next(o for o in scene.objects if o.type=="MESH" and o not in (original,obj))
    def chain(actor):
        return [(b.name,b.parent and b.parent.name) for b in actor.data.bones]
    if chain(test)!=chain(rig) or len(test.data.bones)!=48 or len(body.data.materials)!=2:
        raise ValueError("回导骨架、材质不符")
    if len(body.data.loop_triangles)!=len(obj.data.polygons) or not body.data.uv_layers:
        raise ValueError("回导几何或 UV 缺失")
    for action,frames in [("Idle",[1,49,97,145,193,198,217,241]),("Walk",range(1,26)),("Run",range(1,17))]:
        errors=[]
        heights=[]
        for frame in frames:
            play(test,clips,action,frame)
            play(rig,clips,action,frame)
            points=sample(body)
            errors.append(float(np.max(np.linalg.norm(points-sample(obj),axis=1))))
            heights.append(float(points[:,2].max()))
        if max(errors)>.0001:
            raise ValueError(action+" 动作回导不符")
        report["poses"][action]={"frames":len(frames),"max_delta_m":max(errors),
                                  "head_min_m":min(heights),"head_max_m":max(heights)}
    (out/"trader.json").write_text(json.dumps(report,indent=2)+"\n",encoding="utf-8")
    print("TRADER",report)
    if args.preview:
        # 游戏中用材质属性块染色。仅为了同色 Blender 检查图和头像，额外生成镇用预览图集。
        core.ATLAS="town_preview_only.png"
        palette(out/core.ATLAS,dyed=True)
        core.render(scene,body,clips,out)
        for src in out.glob("sailor-*.png"):
            src.rename(out/src.name.replace("sailor-","trader-"))


if __name__=="__main__":
    main()
