"""A07-16. 按模型米制全长绘制三种原创水生动物，每个 FBX 带十二个相位形态键。"""
from pathlib import Path
from math import pi,tau,sin,cos,sqrt
import csv
import json
import sys

import bpy
import bmesh
import numpy as np
from mathutils import Vector as V

IDS=('Bottlenose','ReefShark','Humpback')
FILES=('animal_bottlenose_v1','animal_reef_shark_v1','animal_humpback_v1')
SIZES=(2.5,2.4,11.)
SURFACE='animal_pelagic_v1'
PHASES=12
# 归一纵站、半宽、中心线相对高度、背部半高、腹部半高。
PROFILES=(
[(0,.004,-.013,.004,.004),(.007,.014,-.013,.009,.009),(.03,.021,-.013,.012,.012),
 (.066,.026,-.012,.013,.017),(.076,.031,-.010,.014,.021),(.085,.038,-.009,.031,.025),
 (.101,.046,-.007,.048,.029),(.124,.056,-.005,.058,.034),(.16,.066,-.002,.064,.047),
 (.21,.073,.001,.068,.061),(.276,.077,.001,.073,.075),(.356,.078,.001,.078,.079),
 (.435,.074,.004,.078,.081),(.526,.064,.003,.073,.072),(.617,.051,.001,.065,.054),
 (.70,.036,.001,.049,.039),(.776,.025,.001,.038,.030),(.83,.016,0,.026,.022),
 (.87,.014,0,.017,.013),(.917,.018,-.004,.009,.009),(.954,.004,-.006,.003,.003)],
[(0,.006,-.014,.004,.004),(.01,.029,-.013,.011,.012),(.038,.049,-.010,.028,.024),
 (.079,.061,-.008,.045,.038),(.131,.071,-.005,.062,.049),(.192,.078,0,.074,.065),
 (.252,.078,.001,.082,.074),(.316,.074,.001,.085,.081),(.39,.065,.004,.080,.074),
 (.466,.054,.005,.066,.062),(.534,.043,.007,.051,.046),(.607,.032,.008,.04,.035),
 (.669,.024,.009,.030,.027),(.704,.019,.009,.025,.021),(.74,.017,.009,.021,.018),
 (.77,.017,.014,.020,.020),(.82,.009,.047,.014,.017),(.857,.004,.074,.006,.009)],
[(0,.011,-.001,.005,.009),(.009,.038,-.001,.012,.016),(.03,.065,0,.02,.031),
 (.062,.081,.001,.03,.046),(.10,.091,.003,.042,.063),(.151,.098,.005,.068,.086),
 (.20,.108,.008,.087,.100),(.26,.113,.011,.093,.115),(.335,.108,.012,.096,.119),
 (.407,.098,.012,.097,.11),(.486,.083,.015,.089,.093),(.562,.066,.019,.077,.076),
 (.615,.057,.019,.066,.066),(.66,.048,.014,.054,.053),(.713,.039,.004,.042,.041),
 (.78,.028,-.008,.034,.034),(.838,.021,-.013,.029,.026),(.88,.017,-.013,.022,.019),
 (.919,.023,-.011,.011,.010),(.951,.006,-.011,.004,.004)])
DARK,BLACK,EYE,SPARK,BELLY,GRAY,SLATE,FIN,BACK,PALE,SCAR,INK,SHADE,DEEP,IRIS,TIP=range(16)
PALETTE=['334451','14222c','131b21','e2f2eb','d8dbd1','708b96','526a7c','405966',
         '2a3c49','e4ebe3','9baba8','273744','a8b7b8','1e2b36','8c724f','3b484e']


def texture(path):
    """三条体色渐变和细节色块。原创皮肤纹理，经纬变化在轮廓内，平滑度由共享材质统一控制。"""
    n=1024
    atlas=np.ones((n,n,4),dtype=np.float32)
    rng=np.random.default_rng(1675)
    def rgb(code):
        return np.array(list(bytes.fromhex(code)),float)/255
    for j,code in enumerate(PALETTE):
        i,k=divmod(j,8)
        atlas[(6+i)*128:(7+i)*128,k*128:(k+1)*128,:3]=rgb(code)
    v,u=np.mgrid[:256,:1024]/256
    u=u/4
    def blend(a,b,t):
        t=np.clip(t,0,1)
        t=(t*t*(3-2*t))[:,:,None]
        return (1-t)*a+t*b
    def field(width,height):
        data=rng.normal(size=(height+1,width+1))
        x=u*width
        y=v*height
        i=x.astype(int)
        j=y.astype(int)
        a=x-i
        b=y-j
        return ((1-a)*data[j,i]+a*data[j,i+1])*(1-b)+((1-a)*data[j+1,i]+a*data[j+1,i+1])*b
    for kind in range(3):
        scatter=field(18,9)
        specks=field(175,71)
        mottled=field(44,24)
        if kind==0:
            shade=blend(rgb('e3e1d4'),rgb('91acb6'),(v-.173-.033*np.cos(8*u)+scatter*.014)/.29)
            shade=blend(shade,rgb('3c566c'),(v-.397+.062*np.sin(16*u)+mottled*.009)/.50)
            # 侧腹弧纹与眼后浅色带。
            value=.51+.105*np.sin((u-.13)*9)
            shade*=1-.13*np.exp(-((v-value)/.033)**2)[:,:,None]*np.clip((u-.12)*5,0,1)[:,:,None]
        elif kind==1:
            edge=.328+.041*np.sin(12*u)+.009*mottled
            shade=blend(rgb('d8d8cb'),rgb('7d989f'),(v-edge)/.13)
            shade=blend(shade,rgb('4c646b'),(v-.52)/.44)
        else:
            edge=.134+.055*np.sin(13*u)+.025*scatter+.022*mottled+.021*specks
            shade=blend(rgb('d1d7ce'),rgb('52636b'),(v-edge)/.10)
            shade=blend(shade,rgb('263443'),(v-.215)/.32)
            shade=blend(shade,rgb('6d8183'),np.clip((specks+.37*mottled-1.89)*.59,0,.56))
            for x,y,k in [(.34,.61,.038),(.375,.55,.019),(.732,.743,.034),(.648,.631,.027)]:
                for d in range(3):
                    mask=np.exp(-((v-y-d*.018+(u-x)*2.25)/.003)**2-((u-x)/k)**4)
                    shade=blend(shade,rgb('abbbb8'),.5*mask)
        shade*=1+(.022*scatter+.021*mottled+.013*specks)[:,:,None]
        atlas[kind*256:(kind+1)*256,:,:3]=np.clip(shade,0,1)
    image=bpy.data.images.new(SURFACE+'_albedo',width=n,height=n,alpha=False)
    image.filepath_raw=str(path/(SURFACE+'_albedo.png'))
    image.file_format='PNG'
    image.pixels.foreach_set(atlas.ravel())
    image.save()
    image.pack()
    mat=bpy.data.materials.new(SURFACE)
    mat.use_nodes=True
    shader=mat.node_tree.nodes.get('Principled BSDF')
    shader.inputs['Roughness'].default_value=.285
    shader.inputs['Coat Weight'].default_value=.45
    shader.inputs['Coat Roughness'].default_value=.152
    tex=mat.node_tree.nodes.new('ShaderNodeTexImage')
    tex.image=image
    tex.location=(-520,0)
    mat.node_tree.links.new(tex.outputs[0],shader.inputs['Base Color'])
    return mat


def spine(kind,p):
    """沿尾部传播的切线角。对单位切线积分，避免直接推拉尾尖造成尾柄伸缩。"""
    x=np.arange(257,dtype=float)/256
    gain=(.64,.74,.48)[kind]
    start=(.28,.18,.27)[kind]
    reach=(.898,.78,.89)[kind]
    t=np.clip((x-start)/(reach-start),0,1)
    wave=gain*t**1.72*np.sin(tau*(p-.76*t+.16))
    wave+=.017*np.sin(tau*(p+.14*x))*(1-t)
    wave+=np.clip((x-reach)/.073,0,1)*(.37,.18,.29)[kind]*np.sin(tau*(p-.91))
    def integrate(y):
        c=np.r_[0,np.cumsum((y[1:]+y[:-1])/512)]
        return c-c[128]+y[128]*0
    return .5+integrate(np.cos(wave)),integrate(np.sin(wave)),wave


def deform(kind,normalized,phase,paddles):
    u,b,h=normalized.T.copy()
    if phase is not None:
        idx=np.clip(u*256,0,255.999999)
        i=idx.astype(np.int32)
        f=idx-i
        station,offset,angle=[a[i]*(1-f)+a[i+1]*f for a in spine(kind,phase)]
        co=np.cos(angle)
        si=np.sin(angle)
        if kind==1:
            u,b=station-b*si,offset+b*co
        else:
            u,h=station-h*si,offset+h*co
        # 胸鳍只在肩部之外小幅拍动，鲸的翼状长胸鳍保留近端铰点。
        swing=(.111,.039,.17)[kind]*sin(tau*(phase-.15))
        h+=np.maximum(0,abs(b)-(.066,.069,.093)[kind])*paddles*swing
    return np.column_stack((-b,u-.5,h))*SIZES[kind]


class Shape:
    def __init__(self,kind):
        self.kind=kind
        self.v=[]
        self.faces=[]
        self.colors=[]
        self.parts={}
        self.tex=[]
        self.paddle=[]

    def profile(self,u):
        stations=PROFILES[self.kind]
        for a,b in zip(stations,stations[1:]):
            if a[0]<=u<=b[0]:
                t=(u-a[0])/(b[0]-a[0])
                return [x+(y-x)*t for x,y in zip(a[1:],b[1:])]
        return stations[-1][1:]

    def skin(self,u,side,level,lift=.0005):
        w,c,d,v=self.profile(u)
        return V((u,side*(w*sqrt(max(0,1-level*level))+lift),c+(d if level>=0 else v)*level))

    def crown(self,u,across,lift=.0,under=False):
        w,c,d,v=self.profile(u)
        return V((u,w*across,c+(-v if under else d)*sqrt(max(0,1-across*across))+(-lift if under else lift)))

    def loft(self,rings,tag,paint,uv=None):
        n=len(rings[0])
        start=len(self.v)
        self.parts.setdefault(tag,[]).extend(range(start,start+n*len(rings)))
        for i,ring in enumerate(rings):
            assert n==len(ring)
            for j,xyz in enumerate(ring):
                self.v.append(tuple(xyz))
                self.paddle.append(1. if tag=='Pectoral' else 0.)
                self.tex.append(uv(i,j) if uv else None)
        for i in range(len(rings)-1):
            for j in range(n):
                a=start+n*i+j
                b=start+n*i+(j+1)%n
                self.faces.append([a,b,b+n,a+n])
                self.colors.append(paint(i,j) if callable(paint) else paint)
        end=start+n*(len(rings)-1)
        self.faces.extend([list(range(start,start+n)),list(range(end,end+n))])
        self.colors.extend([paint(i,0) if callable(paint) else paint for i in (0,len(rings)-2)])

    def core(self):
        stations=PROFILES[self.kind]
        n=(20,20,24)[self.kind]
        self.loft([[(u,w*cos(tau*j/n),c+(d if j<=n//2 else v)*sin(tau*j/n))
                    for j in range(n)] for u,w,c,d,v in stations],'Body',-1,
            lambda i,j:(.013+.971*stations[i][0],(self.kind+.50+.455*sin(tau*j/n))/4))

    def node(self,tag,center,size,paint,n=8):
        self.loft([[(center[0]+size[0]*cos(tau*j/n)*cos(a),center[1]+size[1]*sin(tau*j/n)*cos(a),
                     center[2]+size[2]*sin(a)) for j in range(n)] for a in (-1.38,-.67,0,.67,1.38)],tag,paint)

    def thread(self,tag,path,paint,r):
        path=[V(p) for p in path]
        rings=[]
        x=None
        for i,p in enumerate(path):
            tan=(path[min(i+1,len(path)-1)]-path[max(i-1,0)]).normalized()
            x=tan.orthogonal().normalized() if x is None else (x-tan*x.dot(tan)).normalized()
            y=tan.cross(x)
            radius=r*(.32 if i==0 or i==len(path)-1 else 1)
            rings.append([p+radius*(cos(j*tau/5)*x+sin(j*tau/5)*y) for j in range(5)])
        self.loft(rings,tag,paint)

    def upright(self,tag,profile,paint):
        rings=[]
        for z,front,rear,r in profile:
            rings.append([((front+rear)*.5+(rear-front)*.5*cos(j*tau/10),r*sin(j*tau/10),z) for j in range(10)])
        self.loft(rings,tag,paint)

    def wings(self,tag,profile,paint):
        for side in (-1,1):
            rings=[]
            for b,front,rear,z,r in profile:
                rings.append([((front+rear)*.5+(rear-front)*.5*cos(j*tau/12),side*b,z+r*sin(j*tau/12))
                              for j in range(12)])
            self.loft(rings,tag,paint)

    def eyes(self,u,level,r):
        for sign in (-1,1):
            p=self.skin(u,sign,level,.00035)
            self.node('Orbit',p,(r*1.57,r*.43,r*1.21),INK,10)
            self.node('Iris',p+V((-.08*r,sign*r*.32,0)),(r,r*.49,r*.91),IRIS,10)
            self.node('Pupil',p+V((-.12*r,sign*r*.59,.02*r)),(.76*r,r*.35,.81*r),EYE,10)
            self.node('Glint',p+V((-.36*r,sign*r*.94,.38*r)),(.17*r,.092*r,.17*r),SPARK,6)

    def dolphin(self):
        self.core()
        self.eyes(.151,-.083,.0070)
        for s in (-1,1):
            self.thread('Rictus',[self.skin(u,s,k,.001) for u,k in
                [(.0009,-.12),(.016,-.21),(.047,-.19),(.072,-.11),(.09,-.11),(.105,-.09),(.12,-.035),(.13,.045)]],BLACK,.00125)
            self.thread('Cheek',[self.skin(u,s,k,.0004) for u,k in
                [(.095,-.28),(.117,-.18),(.13,-.129),(.145,-.095)]],SLATE,.00135)
        self.thread('Blowhole',[self.crown(.174+.006*cos((j-5)*.32),.158*(j-5)/5,.00035) for j in range(11)],BLACK,.0025)
        self.upright('Dorsal',[(.067,.389,.574,.016),(.084,.407,.537,.013),(.112,.438,.519,.009),
            (.150,.481,.528,.005),(.177,.517,.547,.003),(.181,.542,.548,.001)],FIN)
        self.wings('Pectoral',[(.044,.219,.341,-.032,.013),(.073,.241,.332,-.041,.011),
            (.107,.274,.34,-.062,.008),(.133,.312,.361,-.086,.005),(.144,.347,.37,-.098,.002),
            (.145,.368,.372,-.1,.0008)],lambda i,j: FIN if j<6 else SLATE)
        self.wings('Flukes',[(.001,.868,.954,-.004,.011),(.023,.868,.97,-.003,.012),
            (.053,.884,.979,.001,.009),(.088,.919,.977,.008,.007),(.115,.96,.987,.011,.004),
            (.128,.992,1.,.01,.001)],lambda i,j:FIN if j<6 or i==4 else SHADE)

    def shark(self):
        self.core()
        self.eyes(.091,.14,.0073)
        for sign in (-1,1):
            for i in range(5):
                u=.155+.0133*i
                self.thread('Gill',[self.skin(u-.0054*sin(pi*j/6),sign,.32-.78*j/6+.014*i,.0004)
                    for j in range(7)],INK,.00198-.00012*i)
            self.thread('Jaw',[self.skin(u,sign,v,.00072) for u,v in
                [(.031,-.994),(.037,-.902),(.043,-.82),(.061,-.67),(.088,-.558),(.107,-.532)]],BLACK,.00145)
            self.node('Nostril',self.skin(.031,sign,-.51,.00077),(.005,.0013,.0027),INK)
        self.upright('Dorsal',[(.074,.294,.491,.016),(.089,.322,.443,.014),(.135,.356,.421,.009),
            (.178,.389,.417,.004),(.188,.40,.411,.0014)],lambda i,j:TIP if i==3 else FIN)
        self.thread('Ridge',[self.crown(.442+.019*j,0,.00035) for j in range(12)],SLATE,.0032)
        self.upright('SecondDorsal',[(.031,.632,.734,.008),(.048,.654,.701,.006),
            (.077,.689,.702,.002)],FIN)
        self.upright('Anal',[(-.012,.645,.725,.009),(-.03,.663,.7,.005),(-.054,.697,.702,.0016)],TIP)
        self.wings('Pectoral',[(.048,.20,.358,-.018,.014),(.094,.233,.333,-.029,.014),
            (.141,.265,.33,-.047,.011),(.184,.308,.35,-.059,.005),(.205,.34,.357,-.067,.0018)],
            lambda i,j:TIP if i==3 else (SLATE if j<6 else SHADE))
        self.wings('Pelvic',[(.013,.485,.591,-.039,.01),(.048,.526,.587,-.053,.008),
            (.067,.566,.591,-.061,.002)],TIP)
        # 异尾鳍，上叶向后延伸，端部留一道缺口。
        self.upright('CaudalTop',[(.003,.743,.861,.013),(.041,.779,.875,.014),
            (.081,.816,.907,.011),(.117,.864,.948,.009),(.133,.884,.932,.006),
            (.149,.908,.976,.008),(.177,.957,.99,.004),(.194,.992,1,.001)],lambda i,j:TIP if i>4 else FIN)
        self.upright('CaudalBase',[(.019,.735,.874,.014),(-.01,.753,.856,.013),(-.048,.785,.836,.009),
            (-.097,.823,.859,.005),(-.12,.851,.867,.001)],lambda i,j:TIP if i>1 else SLATE)

    def whale(self):
        self.core()
        self.eyes(.237,-.243,.0046)
        for sign in (-1,1):
            self.thread('Jaw',[self.skin(u,sign,t,.0008) for u,t in
                [(.0013,.02),(.009,.015),(.03,.0),(.062,-.021),(.1,-.055),(.151,-.111),(.20,-.19),(.226,-.235)]],BLACK,.0022)
            for i in range(8):
                u=.019+.022*i
                self.node('Tubercles',self.crown(u,sign*(.66+.047*sin(i)),.00012),
                    (.0064,.0058,.0052),FIN,6)
            for j in range(12):
                x=(j+.3)/13
                self.thread('Throat', [self.crown(.032+.017*i,sign*x*(.805+.115*sin(pi*i/26)),.0004,True)
                    for i in range(27)],GRAY if j<7 else FIN,.00084)
            self.thread('Blowhole',[self.crown(.184+.026*j/7,sign*(.057+.068*sin(pi*j/9)),.00092)
                for j in range(8)],BLACK,.0039)
        for i in range(7):
            self.node('Tubercles',self.crown(.024+.0215*i,.015*sin(3*i),.0004),(.006,.006,.0051),SLATE,6)
        self.upright('Dorsal',[(.055,.574,.697,.014),(.086,.585,.656,.013),(.105,.618,.65,.009),
            (.119,.645,.658,.003),(.124,.653,.66,.0018)],BACK)
        wing=[]
        for j in range(23):
            t=j/22
            bump=.0075*cos(20*pi*t)*(1-t**3)
            b=.078+.215*t
            front=.26+.217*t**1.46-bump
            rear=.405+.079*t+.016*sin(pi*t*2)+.003*sin(pi*t*13)
            h=-.043-.088*t-.021*sin(t*4)
            wing.append((b,front,rear,h,.018*(1-t)**.63+.0017))
        self.wings('Pectoral',wing,lambda i,j: (BACK if i<2 or (j in (0,1) and i<9) else
            (SHADE if (i+j)%13==2 or i==21 else PALE)))
        flukes=[]
        for i in range(25):
            t=i/24
            x=.001+.195*t
            front=.871+.12*t**1.57
            rear=.945+.055*t+.013*sin(1.95*pi*t)+.004*(i%2)*sin(t*pi)
            if i==24:rear=1.
            flukes.append((x,front,rear,-.011+.017*sin(pi*t*1.27),.001+.013*(1-t)))
        self.wings('Flukes',flukes,lambda i,j: BACK if j<6 or i in (0,22,23) or
            j in (6,11) or (i*13+j*17)%23<3 else (PALE if i%4 else SHADE))

    def mesh(self,material):
        kind=self.kind
        (self.dolphin,self.shark,self.whale)[kind]()
        raw=np.array(self.v)
        paddle=np.array(self.paddle)
        vertices=deform(kind,raw,None,paddle)
        data=bpy.data.meshes.new(FILES[kind])
        data.from_pydata(vertices.tolist(),[],self.faces)
        data.update()
        layer=data.uv_layers.new(name="UVMap")
        for polygon,index in zip(data.polygons,self.colors):
            ids=list(polygon.vertices)
            # 各部件的端盖使用色块，不把体侧的纵向映射投成一条线。
            if index<0 and len(ids)==4:
                coords=[self.tex[i] for i in ids]
            else:
                if index<0:index=(GRAY,SLATE,BACK)[kind]
                row,col=divmod(index,8)
                coords=[((col+.5+.23*cos(tau*j/len(ids)))/8,(row+6.5+.23*sin(tau*j/len(ids)))/8) for j in range(len(ids))]
            for i,uv in zip(polygon.loop_indices,coords):layer.data[i].uv=uv
            polygon.use_smooth=True
        bm=bmesh.new()
        bm.from_mesh(data)
        bmesh.ops.triangulate(bm,faces=list(bm.faces))
        bmesh.ops.recalc_face_normals(bm,faces=list(bm.faces))
        assert all(e.is_manifold for e in bm.edges)
        assert all(f.calc_area()>1e-12 for f in bm.faces)
        bm.to_mesh(data)
        bm.free()
        data.update()
        obj=bpy.data.objects.new(FILES[kind],data)
        bpy.context.scene.collection.objects.link(obj)
        data.materials.append(material)
        for tag,indices in self.parts.items():
            obj.vertex_groups.new(name=tag).add(indices,1.,'REPLACE')
        obj.shape_key_add(name='Basis')
        poses=[]
        for i in range(PHASES):
            target=deform(kind,raw,i/PHASES,paddle)
            key=obj.shape_key_add(name=f'Stroke{i:02d}',from_mix=False)
            key.data.foreach_set('co',target.astype(np.float32).ravel())
            poses.append(target)
        return obj,np.stack([vertices]+poses)


def make(root):
    bpy.ops.wm.read_factory_settings(use_empty=True)
    bpy.context.scene.unit_settings.system='METRIC'
    sc=bpy.context.scene
    sc.render.threads_mode='FIXED'
    sc.render.threads=2
    mat=texture(root/'game/Assets/Art/Textures/Animals')
    result={}
    for kind,key in enumerate(IDS):
        body=Shape(kind)
        obj,poses=body.mesh(mat)
        bpy.ops.object.select_all(action='DESELECT')
        obj.select_set(True)
        bpy.context.view_layer.objects.active=obj
        bpy.context.view_layer.update()
        path=root/'game/Assets/Art/Models/Animals'/(FILES[kind]+'.fbx')
        bpy.ops.export_scene.fbx(filepath=str(path),use_selection=True,use_mesh_modifiers=False,
            object_types={'MESH'},apply_unit_scale=True,apply_scale_options='FBX_SCALE_UNITS',
            bake_space_transform=True,axis_forward='-Z',axis_up='Y',bake_anim=False,path_mode='STRIP')
        result[key]={'file':path.name,'length':SIZES[kind],'vertices':len(obj.data.vertices),
                     'triangles':len(obj.data.loop_triangles),'groups':list(body.parts),
                     'basis_lengths':np.ptp(poses[0],axis=0).tolist(),'transient_low':poses.min(axis=(0,1)).tolist(),
                     'transient_high':poses.max(axis=(0,1)).tolist()}
        print(key,result[key])
        np.savez_compressed(root/'temp'/(key+'.npz'),poses=poses,raw=np.array(body.v),
            waves=np.array(body.paddle),tris=np.array([tuple(p.vertices) for p in obj.data.polygons]))
        # 工程内可拖动时间线。FBX 只含形态键，由游戏的 StrokePhase 寻址。
        period=(35,46,140)[kind]
        for step in range(PHASES+1):
            for i in range(PHASES):
                block=obj.data.shape_keys.key_blocks[i+1]
                block.value=1. if i==step%PHASES else 0.
                block.keyframe_insert(data_path='value',frame=1+step*period/PHASES)
        action = obj.data.shape_keys.animation_data.action
        for curve in action.fcurves:
            for point in curve.keyframe_points:point.interpolation='LINEAR'
        obj.location.x=(4.21,-4.21,0)[kind]
    sc.render.fps=50
    sc.frame_start=1
    sc.frame_end=141
    sc.frame_set(1)
    bpy.ops.wm.save_as_mainfile(filepath=str(root/'work'/'marine_animals_v1.blend'),compress=True)
    (root/'report'/'models.json').write_text(json.dumps(result,indent=2)+'\n',encoding='utf-8')


if __name__=='__main__':
    if not bpy.app.background:raise RuntimeError("Use --background")
    make(Path(sys.argv[sys.argv.index('--')+1]).resolve())
