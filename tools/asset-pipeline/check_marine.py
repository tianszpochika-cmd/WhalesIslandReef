"""导出后独立回读 FBX，沿 Unity 相位插值约定复核轴向、剔除余量和摆尾周期。"""
from pathlib import Path
import sys
import csv
import json
import numpy as np
import bpy
import bmesh

sys.dont_write_bytecode=True
sys.path.insert(0,str(Path(__file__).resolve().parent))
from export_marine import IDS,SIZES,FILES,PROFILES,PHASES


def inspect(root,index,rows):
    kind=IDS[index]
    length=SIZES[index]
    bpy.ops.wm.read_factory_settings(use_empty=True)
    bpy.ops.import_scene.fbx(filepath=str(root/'game/Assets/Art/Models/Animals'/(FILES[index]+'.fbx')),
                            use_image_search=False,use_anim=False)
    obj,=list(bpy.context.scene.objects)
    mesh=obj.data
    layers=mesh.shape_keys.key_blocks
    assert len(layers)==PHASES+1 and [k.name for k in list(layers)[1:]]==[f'Stroke{i:02d}' for i in range(PHASES)]
    assert len(mesh.materials)==1 and len(mesh.uv_layers)==1
    b=bmesh.new()
    b.from_mesh(mesh)
    nonmanifold=sum(not edge.is_manifold for edge in b.edges)
    b.free()
    uv=mesh.uv_layers.active.data
    bad=0
    for face in mesh.loop_triangles:
        a,b,c=[uv[j].uv for j in face.loops]
        if abs((b-a).cross(c-a))<1e-12:bad+=1
        assert all(0<=value<=1 for point in (a,b,c) for value in point)
    def points(layer):
        buf=np.zeros((len(mesh.vertices),3),dtype=np.float32)
        layer.data.foreach_get('co',buf.ravel())
        matrix=np.array(obj.matrix_world)
        return buf@matrix[:3,:3].T+matrix[:3,3]
    packed=np.stack([points(layer) for layer in layers])
    basis=packed[0]
    delta=np.max(np.abs(np.load(root/'temp'/(kind+'.npz'))['poses']-packed))
    size=np.ptp(basis,axis=0)
    assert delta<.00001 and abs(size[1]-length)<.00001
    tip=np.argmax(basis[:,1])
    front=np.argmin(basis[:,1])
    tris=np.array([tuple(f.vertices) for f in mesh.loop_triangles])
    axis=0 if index==1 else 2
    orthogonal=2 if axis==0 else 0
    n=24 if index==2 else 20
    stations=len(PROFILES[index])
    def centers(v):
        core=v[:n*stations].reshape(stations,n,3)
        return core.mean(axis=1)
    def arclength(v):
        return np.linalg.norm(np.diff(centers(v),axis=0),axis=1).sum()
    rest=arclength(basis)
    base_lo=basis.min(axis=0)-length*np.array([.065,.0125,.11])
    base_hi=basis.max(axis=0)+length*np.array([.065,.0125,.11])
    extremes=[]
    bending=[]
    drift=[]
    low_area=1e6
    for tick in range(49):
        phase=tick%48/48
        r=phase*12
        a=int(r)
        blend=r-a
        shape=packed[a+1]*(1-blend)+packed[(a+1)%12+1]*blend
        if not tick:first=shape.copy()
        assert np.all(shape>base_lo) and np.all(shape<base_hi) and np.isfinite(shape).all()
        x,y,z=shape[tris[:,0]],shape[tris[:,1]],shape[tris[:,2]]
        area=np.linalg.norm(np.cross(y-x,z-x),axis=1)*.5
        low_area=min(low_area,float(area.min()))
        current=shape[tip]-basis[tip]
        extremes.append(current[axis])
        bending.append(current[orthogonal])
        drift.append(abs(arclength(shape)/rest-1))
        rows.append([kind,tick,phase,*current,arclength(shape),float(area.min())])
    replay=np.max(np.abs(shape-first))
    span=max(extremes)-min(extremes)
    off=max(map(abs,bending))
    report={'id':kind,'mesh':FILES[index]+'.fbx','triangles':len(tris),'vertices':len(basis),
            'fbx_max_error_m':float(delta),'body_length_m':float(size[1]),'full_width_m':float(size[0]),
            'min_triangle_area_m2':low_area,'nonmanifold_edges':nonmanifold,'degenerate_uv':bad,
            'shape_keys':len(layers)-1,'primary_axis':'local X' if index==1 else 'local Y',
            'tail_travel_m':float(span),'secondary_excursion_m':float(off),'replay_error_m':float(replay),
            'max_spine_length_change_pct':max(drift)*100,'neutral_body_axis_length_m':rest,
            'nose_unity_z':float(-basis[front,1]),'tail_unity_z':float(-basis[tip,1])}
    print(json.dumps(report))
    assert nonmanifold==bad==0 and low_area>1e-12
    assert off<.001 and span>.045*length and replay<.000001 and max(drift)<.02
    return report


if __name__=='__main__':
    if not bpy.app.background:raise RuntimeError('Blender --background only')
    root=Path(sys.argv[sys.argv.index('--')+1]).resolve()
    rows=[['species','sample','phase','tip_blender_x','tip_blender_y','tip_blender_z','centerline_m','min_area_m2']]
    result=[inspect(root,i,rows) for i in range(3)]
    (root/'report'/'geometry.json').write_text(json.dumps(result,indent=2)+'\n',encoding='utf-8')
    with (root/'report'/'strokes.csv').open('w',encoding='utf-8',newline='') as f:
        csv.writer(f).writerows(rows)
    print('MARINE SHAPES PASS')
