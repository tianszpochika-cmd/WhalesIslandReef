"""在独立工程中回读活动帆的 FBX，核验静止尺寸、圆弧、索端和折叠边界。"""
from pathlib import Path
from math import cos,sin,pi
import csv
import sys
import json
import bpy
import numpy as np

sys.dont_write_bytecode=True
if not bpy.app.background:raise RuntimeError("Blender --background only")
args=sys.argv[sys.argv.index('--')+1:]
root=Path(args[0]).resolve()
sys.path.insert(0,str(Path(args[1]).resolve()))
import export_sloop as source

if not (root/'.sloop-game').is_file():raise RuntimeError('Disposable rig lab required')
source.hull()
source.bulwark()
source.fittings()
source.rigging()
bpy.ops.wm.read_factory_settings(use_empty=True)
bpy.ops.import_scene.fbx(filepath=str(root/'game/Assets/Art/Models/Ships/ship_sloop_v1.fbx'),use_anim=False,use_image_search=False)
objects={obj.name:obj for obj in bpy.context.scene.objects}
assert len(objects)==9 and sum(len(obj.data.loop_triangles) for obj in objects.values())==57768
raw={}
triangles={}
parts={}
for name,obj in objects.items():
    if name not in ('Main','Jib','Rig'):continue
    mesh=obj.data
    tri=np.array([tuple(p.vertices) for p in mesh.loop_triangles])
    values={}
    for channel in mesh.shape_keys.key_blocks:
        values[channel.name]=np.array([obj.matrix_world@point.co for point in channel.data])*[-1,-1,1]
    raw[name]=values
    triangles[name]=tri
    start=0
    parts[name]={}
    for vertices,faces,colour,tag in source.parts[name]:
        parts[name].setdefault(tag,[]).append(np.arange(start,start+len(vertices)))
        start+=len(vertices)
    assert start==len(mesh.vertices)
    print(name,values.keys(),start)

axis=np.array([-.47,0,13.02])
axis=axis/np.linalg.norm(axis)
pivot=np.array([1.65-.47*2.35/13.02,0,3.55])
def pose(key,keys):
    base=raw[key]['Basis']
    coords=base.copy()
    for name,w in keys.items():
        coords+=(raw[key][name]-base)*w
    return coords

def dists(array):
    return np.linalg.norm(array[None,:,:]-array[:,None,:],axis=-1)

def tiny(name,coords):
    face=triangles[name]
    edges=coords[face[:,1]]-coords[face[:,0]]
    cross=np.cross(edges,coords[face[:,2]]-coords[face[:,0]])
    return np.count_nonzero(np.linalg.norm(cross,axis=1)<1e-10)

gaff=parts['Main']['Gaff'][0]
boom=parts['Main']['Boom'][0]
rows=[['sail','trim_command','visual_yaw','gaff_distance_error_m','boom_distance_error_m','fixed_line_shift_m','jib_endpoint_error_m','main_thin','jib_thin','rig_thin']]
for a in range(21):
    area=a/20
    pitch=(1-2*area)*.1875
    reef=.5*(1+sin(pitch)/sin(.1875))
    arc=(cos(pitch)-cos(.1875))/(1-cos(.1875))
    furl=min(.985,reef)
    for trim in (0,18,36,54,90):
        angle=min(trim,54)*area
        s=sin(angle*pi/180)
        v=1-cos(angle*pi/180)
        body=pose('Main',{'Reef':reef,'Arc':arc})
        d=body-pivot
        body+=s*np.cross(d,axis)+v*((d@axis)[:,None]*axis-d)
        jib=pose('Jib',{'Furl':furl,'Trim':s*area})
        rig=pose('Rig',{'Reef':reef,'Arc':arc,'Sin':s,'Versine':v,
            'ReefSin':reef*s,'ReefVersine':reef*v,'ArcSin':arc*s,'ArcVersine':arc*v,
            'Furl':furl,'Trim':s*area})
        initial=raw['Main']['Basis']
        e1=np.max(abs(dists(body[gaff])-dists(initial[gaff])))
        e2=np.max(abs(dists(body[boom])-dists(initial[boom])))
        fixed=0.
        delta=0.
        for tag in ('MainSheet','Peak','JibSheet'):
            for indices in parts['Rig'][tag]:
                q=np.mean(rig[indices[-5:]],axis=0)
                rest=np.mean(raw['Rig']['Basis'][indices[-5:]],axis=0)
                fixed=max(fixed,np.linalg.norm(q-rest))
                if tag=='JibSheet':
                    active=np.mean(rig[indices[:5]],axis=0)
                    delta=max(delta,float(np.min(np.linalg.norm(jib-active,axis=1))))
        rows.append([area,trim,angle,e1,e2,fixed,delta,tiny('Main',body),tiny('Jib',jib),tiny('Rig',rig)])
with (root/'report/lead/geometry.csv').open('w',encoding='utf8',newline='') as f:
    csv.writer(f).writerows(rows)
largest=np.max(np.array(rows[1:]),axis=0)
print('maximum',largest)
assert max(largest[3:6])<.0001 and largest[6]<.03 and max(largest[7:])==0
print('SLOOP MOTION CHECKED')
