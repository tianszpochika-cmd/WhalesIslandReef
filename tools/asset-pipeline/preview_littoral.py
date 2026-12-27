"""从导出的 FBX 读取姿态，用浅水与岸上生态观测行渲染独立检查镜头。"""
from pathlib import Path
import csv
import json
from math import pi,tau,sin,cos,radians
import random
import sys

import bpy
from mathutils import Vector as V

sys.dont_write_bytecode=True
sys.path.insert(0,str(Path(__file__).resolve().parent))
from export_littoral import NAMES,LENGTH,FILES,SURFACE,PHASES

def solid(name,color,gloss=.56):
    m=bpy.data.materials.new(name)
    m.use_nodes=True
    sh=m.node_tree.nodes.get('Principled BSDF')
    sh.inputs['Base Color'].default_value=(*color,1)
    sh.inputs['Roughness'].default_value=gloss
    return m


def mesh(name,verts,faces,material):
    data=bpy.data.meshes.new(name)
    data.from_pydata(verts,[],faces)
    data.update()
    obj=bpy.data.objects.new(name,data)
    obj.data.materials.append(material)
    bpy.context.scene.collection.objects.link(obj)
    return obj


def place(name,data,p):
    obj=bpy.data.objects.new(name,data)
    bpy.context.scene.collection.objects.link(obj)
    obj.location=p
    return obj


def look(obj,target):
    obj.rotation_euler=(V(target)-obj.location).to_track_quat('-Z','Y').to_euler()


def light(name,v,scale,size,power,tint):
    obj=place(name,bpy.data.lights.new(name,'AREA'),V(v)*scale)
    obj.data.size=size*scale
    obj.data.energy=power*scale**2
    obj.data.color=tint
    look(obj,(0,0,0))
    return obj


def mood(sc,cam,L,surface):
    world=bpy.data.worlds.new('Caribbean sky')
    world.use_nodes=True
    sc.world=world
    shader=world.node_tree.nodes['Background']
    shader.inputs[0].default_value=(.43,.62,.87,1) if surface else (.085,.235,.365,1)
    shader.inputs[1].default_value=.64
    # 水下色温及远景雾化只在本地审图中使用。
    if not surface:
        m=solid('Field light',(.03,.15,.2))
        nodes=m.node_tree.nodes
        links=m.node_tree.links
        gradient=nodes.new('ShaderNodeValToRGB')
        gradient.color_ramp.elements[0].position=.280
        gradient.color_ramp.elements[0].color=(.004,.034,.071,1)
        gradient.color_ramp.elements[1].position=.731
        gradient.color_ramp.elements[1].color=(.085,.56,.60,1)
        v=nodes.new("ShaderNodeTexCoord")
        sep=nodes.new("ShaderNodeSeparateXYZ")
        links.new(v.outputs["Generated"],sep.inputs[0])
        links.new(sep.outputs['Y'],gradient.inputs['Fac'])
        em=nodes.new('ShaderNodeEmission')
        links.new(gradient.outputs[0],em.inputs['Color'])
        links.new(em.outputs[0],nodes['Material Output'].inputs['Surface'])
        panel=mesh('Water column',[(-2,-1,0),(2,-1,0),(2,1,0),(-2,1,0)],[(0,1,2,3)],m)
        panel.parent=cam
        panel.location=(0,0,-3.0*L)
        panel.scale=(L,L,L)
        panel.visible_shadow=False
        panel.visible_diffuse=False
        panel.visible_glossy=False
        rnd=random.Random(1989)
        foam=solid('Suspension',(.29,.53,.53),.35)
        drops=[]
        for _ in range(55):
            point=(rnd.uniform(.14,.76),rnd.uniform(-.9,.9),rnd.uniform(-.52,.52))
            drops.append((V(point)*L,L*rnd.uniform(.00041,.00126)))
        bubbles('Suspension',drops,foam)
    light('Sun through surface',(-.18,-.45,1.04),L,.52,28,(1.,.946,.81) if surface else (.78,.953,1))
    light('Foam bounce',(-.53,-.48,-.10),L,.62,4.,(.39,.68,1.))
    rim=light('Sky rim',(.51,.31,.58),L,.27,19,(.37,.9,1.))
    if surface:rim.data.energy*=.37
    rim.data.shape='RECTANGLE'
    rim.data.size_y=L*1.05


def bubbles(name,drops,mat):
    vs=[];fs=[]
    for p,r in drops:
        s=len(vs)
        for z,t in ((-.8,.56),(0,1),(.8,.56)):
            for j in range(5):
                vs.append(p+V((cos(j*tau/5)*t,sin(j*tau/5)*t,z))*r)
        for i in (s,s+5):
            for j in range(5):
                a,b=i+j,i+(j+1)%5
                fs.append([a,b,b+5,a+5])
        fs.extend([list(reversed(range(s,s+5))),list(range(s+10,s+15))])
    mesh(name,vs,fs,mat)



def sea(L,offset,kind,stage):
    def wave(x,y):
        return L*(.0033*sin(18*x+13*y)+.0021*sin(11*x+44*y)+.0016*cos(44*x-19*y))
    verts=[];faces=[]
    n=55
    for j in range(n):
        for i in range(n):
            x=(i/(n-1)-.5)*5.5
            y=(j/(n-1)-.5)*4.8
            verts.append((x*L,y*L,wave(x,y)))
            if i and j:
                k=j*n+i
                faces.append((k-n-1,k-n,k,k-1))
    water=solid('Sunlit water',(.007,.114,.153),.295)
    mat=water.node_tree
    bump=mat.nodes.new('ShaderNodeBump')
    noise=mat.nodes.new('ShaderNodeTexNoise')
    noise.inputs['Scale'].default_value=144
    bump.inputs['Strength'].default_value=.23
    bump.inputs['Distance'].default_value=L*.003
    mat.links.new(noise.outputs[0],bump.inputs['Height'])
    mat.links.new(bump.outputs[0],mat.nodes['Principled BSDF'].inputs['Normal'])
    wave_object=mesh('Wave',verts,faces,water)
    wave_object.data.polygons.foreach_set('use_smooth',[True]*len(faces))
    # 喷溅是清楚区分出水位置的审图辅助物。位置以物种和姿态为参考，不随 FBX 导出。
    rng=random.Random(1675)
    foam=solid('Seafoam',(.68,.84,.83),.19)
    drops=[]
    for i in range(264):
        t=rng.random()*tau
        scale=rng.uniform(.88,1.16) if i%4 else rng.uniform(.77,1.38)
        if stage=='apex':
            x=.45*cos(t)*scale
            y=.193+.31*sin(t)*scale
        elif kind==2:
            x=.113*cos(t)*scale
            y=-.073+.459*sin(t)*scale
        else:
            x=.083*cos(t)*scale
            y=.06+.17*sin(t)*scale
        z=wave(x,y)+L*(rng.random()**4)*(.017 if kind==2 else .033)
        drops.append((V((x*L,y*L,z)),L*rng.uniform(.00075,.0029)))
    for _ in range(77):
        x=rng.gauss(0,.052)
        y=rng.uniform(.056,.37)
        z=L*(rng.random()**1.7)*(.042 if kind==2 else .105)
        drops.append((V((x*L,y*L,z)),L*rng.uniform(.00063,.0024)))
    bubbles('Splash study',drops,foam)


def display(row):
    k=NAMES.index(row['species'])
    action=row['action']
    tick=int(row['tick'])+int(row['track'])*7
    phase=float(row['phase'])
    if k==0 and row['medium']=='Ground':
        if action=='Shelter':return 'Rest',0,1
        return 'Crawl',tick%(43 if action=='Flee' else 159)/(43 if action=='Flee' else 159),1
    if k==1 and action=='Leap':return 'Stroke',phase,.35
    if k==2 and action=='Perch':return ('FoldedGround' if row.get('on_land') else 'Rest'),0,1
    if k==3 and action=='Alert':return 'Alert',0,1
    if k>1 and action in ('Bask','Shelter'):return 'Rest',0,1
    if k>1:
        period=(0,0,17,46,31)[k] if action!='Flee' else (0,0,14,20,20)[k]
        phase=tick%period/period
    return 'Stroke',phase,1


def pose(obj,row):
    name,phase,strength=display(row)
    c=obj.data.shape_keys.key_blocks
    if name in ('Rest','Alert','FoldedGround'):
        c[name].value=1.
    else:
        n=6 if name=='Crawl' else 12
        i=int(n*phase)
        fraction=n*phase-i
        c[name+'%02d'%i].value=strength*(1-fraction)
        c[name+'%02d'%((i+1)%n)].value=strength*fraction
        c['Rest'].value=1-strength
    bpy.context.view_layer.update()


def environment(tag,cam,scale):
    if tag in ('Nest','Bask','Shelter','Forage'):
        sand=solid('Warm shore',(.44,.30,.154))
        graph=sand.node_tree
        noise=graph.nodes.new('ShaderNodeTexNoise')
        noise.inputs['Scale'].default_value=390
        bump=graph.nodes.new('ShaderNodeBump')
        bump.inputs['Strength'].default_value=.27
        bump.inputs['Distance'].default_value=.002*scale
        graph.links.new(noise.outputs[0],bump.inputs['Height'])
        graph.links.new(bump.outputs[0],graph.nodes['Principled BSDF'].inputs['Normal'])
        r=scale*8
        mesh('Visual ground proxy',[(-r,-r,0),(r,-r,0),(r,r,0),(-r,r,0)],[(0,1,2,3)],sand)
    if tag=='Perch':
        # 脚趾中心下方设置虚拟树枝，只用作视觉参照。
        bark=solid('Branch',(.12,.063,.035))
        bpy.ops.mesh.primitive_cylinder_add(vertices=12,radius=.027*scale,depth=1.8*scale,
            location=(0,-.02*scale,-.027*scale),rotation=(0,pi/2,0))
        bpy.context.object.data.materials.append(bark)


def render(root,k,action,src,variant=''):
    bpy.ops.wm.read_factory_settings(use_empty=True)
    sc=bpy.context.scene
    sc.render.engine='CYCLES'
    sc.render.threads_mode='FIXED'
    sc.render.threads=2
    sc.cycles.device='CPU'
    sc.cycles.samples=2
    sc.cycles.use_denoising=True
    sc.cycles.max_bounces=2
    sc.render.resolution_x=840
    sc.render.resolution_y=560
    sc.render.resolution_percentage=100
    sc.render.image_settings.file_format='PNG'
    sc.view_settings.view_transform='AgX'
    sc.view_settings.look='AgX - Medium High Contrast'
    bpy.ops.import_scene.fbx(filepath=str(root/'game/Assets/Art/Models/Animals'/(FILES[k]+'.fbx')),
                            use_anim=False,use_image_search=False)
    obj,=list(sc.objects)
    material=solid('Skin',(.2,.25,.3),.325 if k<2 else .53)
    graph=material.node_tree
    tex=graph.nodes.new("ShaderNodeTexImage")
    tex.image=bpy.data.images.load(str(root/'game/Assets/Art/Textures/Animals'/(SURFACE+'_albedo.png')))
    graph.links.new(tex.outputs[0],graph.nodes['Principled BSDF'].inputs['Base Color'])
    obj.data.materials[0]=material
    if variant=='-ground':src=dict(src,on_land=True)
    pose(obj,src)
    L=float(src['length'])
    parent=place('Observed root',None,(0,0,0))
    obj.parent=parent
    parent.rotation_euler.x=-radians(float(src['pitch']))
    if action=='Leap':parent.location.z=float(src['surface'])
    cam=place('Review',bpy.data.cameras.new('Review'),(0,0,0))
    sc.camera=cam
    cam.data.type='ORTHO'
    ground=src['medium']=='Ground' or variant=='-ground'
    if variant=='top':
        vec=(.0,-.001,2.1)
    elif action=='Perch':
        vec=(-1.66,-1.08,.412)
    else:
        vec=((-1.12,-1.41,1.03),(-1.35,-1.58,1.147),(-1.64,-.59,1.02),(-1.76,-.94,.68),(-1.38,-1.25,.87))[k]
    cam.location=V(vec)*L
    look(cam,(0,0,0))
    bpy.context.view_layer.update()
    dg=bpy.context.evaluated_depsgraph_get()
    eval_obj=obj.evaluated_get(dg)
    pts=[cam.rotation_euler.to_matrix().transposed()@(obj.matrix_world@v.co) for v in eval_obj.data.vertices]
    margins=[(min(p[i] for p in pts),max(p[i] for p in pts)) for i in (0,1)]
    cam.data.ortho_scale=1.21*max((hi-lo)*m for m,(lo,hi) in zip((1.,1.5),margins))
    cam.location+=cam.rotation_euler.to_matrix()@V((*[(a+b)/2 for a,b in margins],0.))
    mood(sc,cam,L,ground or action=='Leap')
    if ground:environment('Bask',cam,L)
    elif action=='Perch':environment(action,cam,L)
    elif action=='Leap':sea(L,float(src['surface']),1,'apex')
    label=NAMES[k].lower()+'-'+action.lower()+variant
    sc.render.filepath=str(root/'report'/(label+'.png'))
    bpy.ops.render.render(write_still=True)
    meta=dict(src)
    meta.update(weights=display(src),image=label+'.png')
    (root/'report'/(label+'.json')).write_text(json.dumps(meta,indent=2)+'\n',encoding='utf-8')


def go(root,mode):
    rows=list(csv.DictReader((root/'report/poses.csv').open()))
    groups={'hero':[(0,'Forage',.19),(1,'Forage',.33),(2,'Landward',.21),(3,'Bask',0),(4,'Forage',.22)],
            'rest':[(2,'Perch',0),(4,'Shelter',0),(0,'Nest',.48),(1,'Leap',.02),(3,'Alert',0)],
            'branch':[(2,'Perch',0)],
            'recheck':[(2,'Perch',0),(2,'Landward',.21),(0,'Forage',.19),(1,'Forage',.33),(1,'Leap',.21),(3,'Alert',0)]}
    for k,action,phase in groups[mode]:
        candidates=[r for r in rows if r['species']==NAMES[k] and r['action']==action]
        score=lambda r:abs(display(r)[1]-phase) if action!='Leap' else -float(r['surface'])
        sample=min(candidates,key=score)
        render(root,k,action,sample,'-ground' if mode=='recheck' and action=='Perch' else '')


if __name__=='__main__':
    if not bpy.app.background:raise RuntimeError('Use --background')
    args=sys.argv[sys.argv.index('--')+1:]
    go(Path(args[0]).resolve(),args[1])
