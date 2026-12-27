"""A07-13.4。在 A07-13.2 静态样船的原曲面上添加帆、桁杆和走索的形态基。"""
import math
import json
from pathlib import Path
import sys
import bpy
from mathutils import Vector as V

sys.dont_write_bytecode=True
if not bpy.app.background:
    raise RuntimeError('Blender --background only')
args=sys.argv[sys.argv.index('--')+1:]
root=Path(args[0]).resolve()
if not (root/'.sloop-game').is_file():raise RuntimeError('Isolated rig project required')
sys.path.insert(0,str(Path(args[1]).resolve()))
import export_sloop as ship

ORIGIN=V((1.65-.47*(3.55-1.20)/13.02,0,3.55))
AXIS=V((-.47,0,13.02)).normalized()
START=V((1.132,.13,10.46))
STOP=V((1.413,.155,4.069))
SWEEP=.375
ZERO=V((0,0,0))


def clamp(n):
    return min(1.,max(0.,n))


def gaff(p,t):
    v=p-START
    s=math.sin(SWEEP*t)
    c=math.cos(SWEEP*t)
    return START.lerp(STOP,t)+V((v.x*c-v.z*s,v.y,v.z*c+v.x*s))


def brace(p):
    end=gaff(p,1)
    return end-p,gaff(p,.5)-(p+end)*.5


def main(p):
    u=v=.5
    for _ in range(7):
        u=clamp((1.391-.33*v-p.x)/(7.77-1.89*v))
        v=clamp((p.z-3.709-.46*u+.148*math.sin(math.pi*u))/(6.65+2.31*u))
    # 厚度、手缝补片、针脚和帆脚保持在同一曲面。
    x=p.x+.222*v-.926*u*v
    base=3.563+.05715*(1.518-x)
    h=base+.117+.351*v-.053*math.sin(math.pi*u)
    b=p.y-.39*math.sin(math.pi*u)*math.sin(math.pi*v)
    b+=.146*math.sin(4*math.tau*v)*min(1,5*u)
    return V((x,b,h))-p


def jib(p):
    u=v=.5
    for _ in range(7):
        u=clamp((9.84*(1-v)+1.58*v-p.x)/(6.793*(1-v)+.078*v))
        base=2.956+2.094*u-.135*math.sin(math.pi*u)
        v=clamp((p.z-base)/(12.16-.069*u-base))
    # 前支索处固定，后角沿斜向卷入。保留外端拉索在前甲板上方的净空。
    t=v+.49*u*(1-v)
    x=9.84-8.26*t-.133*u*(1-v)
    h=2.956+9.204*t+.028*u*(1-v)
    b=-.04+.10*math.sin(math.tau*4*u)*(1.-.85*v)
    return V((x,b,h))-p,V((.155*u*(1-v),.102*u*(1-v)+.61*math.sin(math.pi*u)*math.sin(math.pi*v),.082*u*(1-v)))


def build_shape(obj,key):
    names={'Main':['Reef','Arc'],'Jib':['Furl','Trim'],
           'Rig':['Reef','Arc','Sin','Versine','ReefSin','ReefVersine','ArcSin','ArcVersine','Furl','Trim']}[key]
    obj.shape_key_add(name='Basis')
    channels={n:obj.shape_key_add(name=n,from_mix=False) for n in names}
    rest=obj.data.vertices
    def write(i,channel,delta):
        channels[channel].data[i].co=rest[i].co+V(ship.xyz(delta))
    i=0
    hoop=-1
    for points,faces,material,tag in ship.parts[key]:
        if tag=='MastHoop':hoop+=1
        for j,p in enumerate(points):
            if (V(ship.xyz(rest[i].co))+V(ship.PIVOTS[key])-p).length>.00002:
                raise ValueError('Vertex order changed')
            if key=='Main':
                delta=ZERO
                arc=ZERO
                if tag=='Gaff':
                    delta,arc=brace(p)
                elif tag in ('MastHoop','MastTie'):
                    src=ship.sail('Main',0,hoop/9)
                    dz=main(src).z
                    delta=V((-.47*dz/13.02,0,dz))
                elif tag=='Sheet':
                    upper=p.z>8
                    src=ship.sail('Main',1,1 if upper else 0)
                    dst=V((-5.04,.24,13.30) if upper else (-6.474,.25,4.02))
                    # 该段绳由九圈五边形组成。
                    t=(j//5)/8
                    dd,da=brace(dst) if upper else (ZERO,ZERO)
                    delta=main(src).lerp(dd,t)
                    arc=da*t
                elif tag!='Boom':
                    delta=main(p)
                write(i,'Reef',delta)
                write(i,'Arc',arc)
            elif key=='Jib':
                if tag!='Sheet':
                    fold,trim=jib(p)
                    write(i,'Furl',fold)
                    write(i,'Trim',trim)
            elif tag in ('Peak','MainSheet','JibSheet'):
                # 从移动端到固定端衰减。每个截面共用同一增量，保留绳径。
                end=sum(points[:5],ZERO)/5
                alpha=1-(j//5)/8
                if tag=='JibSheet':
                    f,t=jib(end)
                    write(i,'Furl',f*alpha)
                    write(i,'Trim',t*alpha)
                else:
                    fold,arc=brace(end) if tag=='Peak' else (ZERO,ZERO)
                    write(i,'Reef',fold*alpha)
                    write(i,'Arc',arc*alpha)
                    for prefix,d in (('',end-ORIGIN),('Reef',fold),('Arc',arc)):
                        write(i,prefix+'Sin',d.cross(AXIS)*alpha)
                        write(i,prefix+'Versine',(AXIS*d.dot(AXIS)-d)*alpha)
            i+=1
    assert i==len(rest)
    return names


def build():
    bpy.ops.wm.read_factory_settings(use_empty=True)
    scene=bpy.context.scene
    scene.unit_settings.system='METRIC'
    scene.render.threads=2
    material=bpy.data.materials.new(ship.NAME)
    ship.hull()
    ship.bulwark()
    ship.fittings()
    ship.rigging()
    # 将两根主帆下索改系在船艉横栏的双系点，避开满舵时的舵手与后方船员。
    for points,_,_,tag in ship.parts['Rig']:
        if tag=='MainSheet':
            origin=sum(points[-5:],ZERO)/5
            delta=V((-6.84,.202 if origin.y<0 else .337,2.034))-origin
            for j,p in enumerate(points):
                points[j]=p+delta*((j//5)/8)
    result={}
    for key in ship.parts:
        obj,stats=ship.mesh_part(scene,key,material)
        if key in ('Main','Jib','Rig'):
            stats['keys']=build_shape(obj,key)
        result[key]=stats
        obj.select_set(True)
        bpy.context.view_layer.objects.active=obj
    bpy.context.view_layer.update()
    dst=root/'temp'/(ship.NAME+'.fbx')
    bpy.ops.export_scene.fbx(filepath=str(dst),use_selection=True,object_types={'MESH'},
         use_mesh_modifiers=False,apply_unit_scale=True,apply_scale_options='FBX_SCALE_UNITS',
         bake_space_transform=True,axis_forward='-Z',axis_up='Y',bake_anim=False,path_mode='STRIP')
    bpy.ops.wm.read_factory_settings(use_empty=True)
    bpy.ops.import_scene.fbx(filepath=str(dst),use_image_search=False,use_anim=False)
    meshes={ob.name:ob for ob in bpy.context.scene.objects}
    assert len(meshes)==9
    for name,item in result.items():
        obj=meshes[name]
        assert len(obj.data.loop_triangles)==item['triangles']
        if 'keys' in item:assert list(obj.data.shape_keys.key_blocks.keys())[1:]==item['keys']
    (root/'report/rig-model.json').write_text(json.dumps(result,indent=2)+'\n',encoding='utf8')
    print('SLOOP RIG FBX PASS',dst.stat().st_size)


build()
