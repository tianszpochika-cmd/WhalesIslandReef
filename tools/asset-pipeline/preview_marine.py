"""从导出的 FBX 读取姿态，用生态模块观测行渲染独立检查镜头。"""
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
from export_marine import IDS,SIZES,FILES,SURFACE,PHASES


def pose(obj,p):
    w=float(p['stroke_phase'])*PHASES
    a=int(w)
    for i in range(PHASES):
        obj.data.shape_keys.key_blocks[f'Stroke{i:02d}'].value=(1-(w-a) if i==a else (w-a if i==(a+1)%PHASES else 0))
    bpy.context.view_layer.update()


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
        m=solid('Water column',(.03,.15,.2))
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
        for _ in range(110):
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
    n=91
    for j in range(n):
        for i in range(n):
            x=(i/(n-1)-.5)*4.8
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
    for i in range(360 if kind==1 else 730):
        t=rng.random()*tau
        scale=rng.uniform(.88,1.16) if i%4 else rng.uniform(.77,1.38)
        if stage=='apex':
            x=.13*cos(t)*scale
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


def render(root,kind,stage,data):
    bpy.ops.wm.read_factory_settings(use_empty=True)
    sc=bpy.context.scene
    sc.render.engine='CYCLES'
    sc.render.threads_mode='FIXED'
    sc.render.threads=2
    sc.cycles.device='CPU'
    sc.cycles.samples=5
    sc.cycles.use_denoising=True
    sc.cycles.max_bounces=2
    sc.render.resolution_x=1080
    sc.render.resolution_y=630
    sc.render.resolution_percentage=100
    sc.render.image_settings.file_format='PNG'
    sc.view_settings.view_transform='AgX'
    sc.view_settings.look='AgX - Medium High Contrast'
    bpy.ops.import_scene.fbx(filepath=str(root/'game/Assets/Art/Models/Animals'/(FILES[kind]+'.fbx')),
                            use_anim=False,use_image_search=False)
    obj,=list(sc.objects)
    material=solid('Wet skin',(.2,.25,.3),.285)
    shader=material.node_tree.nodes.get('Principled BSDF')
    shader.inputs['Coat Weight'].default_value=.42
    shader.inputs['Coat Roughness'].default_value=.16
    tex=material.node_tree.nodes.new("ShaderNodeTexImage")
    tex.image=bpy.data.images.load(str(root/'game/Assets/Art/Textures/Animals'/(SURFACE+'_albedo.png')))
    material.node_tree.links.new(tex.outputs[0],shader.inputs['Base Color'])
    obj.data.materials[0]=material
    p=data
    L=float(p['length'])
    pose(obj,p)
    parent=place('Sampled root',None,(0,0,0))
    obj.parent=parent
    scale=L/SIZES[kind]
    parent.scale=(scale,)*3
    # 围绕本次观测点重定镜头。保留实际纵倾，航向和高度仍记录在参数文件。
    parent.rotation_euler.x=-radians(float(p['pitch']))
    h=float(p['surface_offset'])
    surface=stage in ('ascent','apex','entry','surfacing','patrol')
    parent.location.z=h if surface else 0
    cam=place('Review',bpy.data.cameras.new('Review'),(0,0,0))
    sc.camera=cam
    cam.data.type='ORTHO'
    if surface:
        cam.location=V((-1.48,-.77,.49 if kind!=2 else .80))*L
        cam.data.ortho_scale=1.175*L
        look(cam,(0,0,max(0,h*.50)))
    elif stage=='top':
        cam.location=V((.0,.0,1.75))*L
        cam.data.ortho_scale=1.16*L
        look(cam,(0,0,0))
        cam.rotation_euler.z=pi/2
    else:
        cam.location=V((-1.49,-.65,(.22,.32,-.22)[kind]))*L
        cam.data.ortho_scale=L*1.117
        look(cam,(0,-L*.011,.013*L))
    mood(sc,cam,L,surface)
    if surface:sea(L,h,kind,stage)
    label=IDS[kind].lower()+'-'+stage
    sc.render.filepath=str(root/'report'/(label+'.png'))
    bpy.ops.render.render(write_still=True)
    meta=dict(p)
    meta.update(stage=stage,water=surface,image=label+'.png')
    (root/'report'/(label+'.json')).write_text(json.dumps(meta,indent=2)+'\n',encoding='utf-8')


def go(root,mode):
    rows=list(csv.DictReader((root/'report/poses.csv').open()))
    samples={'profiles':[(0,'swim',-.71,.12),(1,'swim',-.24,.33),(2,'swim',-2.24,.06)],
             'surface':[(0,'ascent',.035,.43),(0,'apex',.409,.72),(0,'entry',.026,.18),
                        (1,'patrol',-.203,.67),(2,'surfacing',.064,.08)],
             'plan':[(i,'top',-.20,.45) for i in range(3)]}
    for kind,stage,h,p in samples[mode]:
        candidates=[x for x in rows if x['kind']==IDS[kind] and float(x['length'])==SIZES[kind]]
        if stage=='ascent':candidates=[r for r in candidates if float(r['pitch'])>0]
        if stage=='entry':candidates=[r for r in candidates if float(r['pitch'])<0]
        sample=min(candidates,key=lambda r:abs(float(r['surface_offset'])-h)+.092*abs(float(r['stroke_phase'])-p))
        render(root,kind,stage,sample)


if __name__=='__main__':
    if not bpy.app.background:raise RuntimeError('Blender --background only')
    args=sys.argv[sys.argv.index('--')+1:]
    go(Path(args[0]).resolve(),args[1])
