"""A07-16. 从 FBX 独立回读形态键、大小、各肢体最低点与三角面。"""
from pathlib import Path
import sys
import csv
import json

import bpy
import bmesh
import numpy as np

sys.dont_write_bytecode=True
sys.path.insert(0,str(Path(__file__).resolve().parent))
from export_littoral import NAMES,LENGTH,FILES,Animal


def inspect(root,k):
    bpy.ops.wm.read_factory_settings(use_empty=True)
    path=root/'game/Assets/Art/Models/Animals'/(FILES[k]+'.fbx')
    bpy.ops.import_scene.fbx(filepath=str(path),use_anim=False,use_image_search=False)
    obj,=list(bpy.context.scene.objects)
    mesh=obj.data
    bm=bmesh.new()
    bm.from_mesh(mesh)
    nonmanifold=sum(not e.is_manifold for e in bm.edges)
    bm.free()
    uv=mesh.uv_layers.active.data
    uvbad=0
    for face in mesh.loop_triangles:
        a,b,c=[uv[i].uv for i in face.loops]
        uvbad+=abs((b-a).cross(c-a))<1e-13
        assert all(0<=v<=1 for p in (a,b,c) for v in p)
    def vertices(layer):
        data=np.zeros((len(mesh.vertices),3),dtype=np.float32)
        layer.data.foreach_get('co',data.ravel())
        transform=np.array(obj.matrix_world)
        return data@transform[:3,:3].T+transform[:3,3]
    keys=mesh.shape_keys.key_blocks
    poses=np.stack([vertices(layer) for layer in keys])
    original=np.load(root/'temp'/(NAMES[k]+'.npz'))['vertices']
    error=np.max(np.abs(poses-original))
    assert np.isfinite(poses).all() and error<.00001
    ikeys=list(keys.keys())
    assert ikeys[1:13]==['Stroke%02d'%n for n in range(12)]
    assert len(mesh.materials)==1
    length=np.ptp(poses[0],axis=0)[1]
    assert abs(length-LENGTH[k])<.000002
    tris=np.array([tuple(f.vertices) for f in mesh.loop_triangles])
    little=1.
    for pose in poses:
        a,b,c=[pose[tris[:,j]] for j in (0,1,2)]
        area=np.linalg.norm(np.cross(b-a,c-a),axis=1)*.5
        little=min(little,float(area.min()))
    span=np.linalg.norm(poses[7]-poses[1],axis=1)
    result={'species':NAMES[k],'fbx':path.name,'length_m':length,'triangles':len(tris),
        'vertices':len(mesh.vertices),'material_slots':len(mesh.materials),
        'shape_keys':ikeys[1:],'nonmanifold':nonmanifold,'uv_degenerate':uvbad,
        'min_area_m2':little,'roundtrip_delta_m':float(error),
        'stroke_halfcycle_delta_m':float(span.max())}
    if k==2:
        animal=Animal(k)
        animal.prepare()
        surfaces={}
        for mode in ('Rest','FoldedGround'):
            state=poses[ikeys.index(mode)]
            surfaces[mode]={tag:float(state[indices,2].min()) for tag,indices in animal.parts.items()}
            soles=state[animal.parts['Talons']]
            sides=[soles[soles[:,0]*s>0] for s in (-1,1)]
            surfaces[mode]['claw_minima_m']=[float(a[:,2].min()) for a in sides]
        floor=surfaces['FoldedGround']
        feet=floor['claw_minima_m']
        # 地面停栖的最低点必须贴地，另记录左右爪底实际差值。冻结样件两侧约差 0.216 mm。
        floor['bilateral_gap_m']=abs(feet[0]-feet[1])
        floor['both_within_10um']=all(abs(v)<.00001 for v in feet)
        assert abs(min(feet))<.00001 and all(v>=-.00001 for v in feet)
        assert min(floor[tag] for tag in ('Body','Head','Beak','Wing','Tail'))>.009
        result['perching']=surfaces
    print(result)
    assert nonmanifold==0 and uvbad==0 and little>1e-16
    return result


if __name__=='__main__':
    if not bpy.app.background:raise RuntimeError('Use --background')
    root=Path(sys.argv[sys.argv.index('--')+1]).resolve()
    out=[inspect(root,k) for k in range(5)]
    (root/'report/geometry.json').write_text(json.dumps(out,indent=2)+'\n',encoding='utf8')
    print('LITTORAL GEOMETRY PASS')
