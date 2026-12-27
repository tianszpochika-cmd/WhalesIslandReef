"""独立读取最终 FBX，校验九个网格、水线与附属索具间距。"""
import sys
import json
from hashlib import sha256
from pathlib import Path
import bpy
import bmesh
from mathutils import Vector
from mathutils.bvhtree import BVHTree

if not bpy.app.background:
    raise RuntimeError('Blender --background only')
root=Path(sys.argv[sys.argv.index('--')+1]).resolve()
name='ship_sloop_v1'
current=(root/'.sloop-game').is_file()
model=(root/'game/Assets/Art/Models/Ships' if current else root/'work')/(name+'.fbx')
report_dir=root/'report'/'current-sloop' if current else root/'report'
report_dir.mkdir(parents=True,exist_ok=True)
bpy.ops.wm.read_factory_settings(use_empty=True)
bpy.ops.import_scene.fbx(filepath=str(model),use_anim=False,use_image_search=False)
report={}
points=[]
geometry={}
for ob in bpy.context.scene.objects:
    if ob.type!='MESH':continue
    data=ob.data
    bm=bmesh.new()
    bm.from_mesh(data)
    bm.transform(ob.matrix_world)
    bm.normal_update()
    verts=[v.co.copy() for v in bm.verts]
    points.extend(verts)
    lo=[min(v[i] for v in verts) for i in range(3)]
    hi=[max(v[i] for v in verts) for i in range(3)]
    bad=sum(face.calc_area()<1e-12 for face in bm.faces)
    boundary=sum(not e.is_manifold for e in bm.edges)
    uvs=data.uv_layers.active.data
    uvbad=0
    for f in data.loop_triangles:
        a,b,c=[uvs[i].uv for i in f.loops]
        uvbad+=abs((b-a).cross(c-a))<1e-11
    geometry[ob.name]=(verts,[tuple(v.index for v in f.verts) for f in bm.faces])
    entry=report[ob.name]={'min':lo,'max':hi,'pivot':list(ob.matrix_world.translation),
        'triangles':len(bm.faces),'degenerate':bad,'boundary':boundary,'bad_uv':uvbad,
        'materials':[m.name for m in data.materials],'scale':list(ob.scale)}
    if current:
        entry['shapes']=list(data.shape_keys.key_blocks.keys())[1:] if data.shape_keys else []
    print(ob.name,entry)
    if ob.name=='Hull':
        groups=[]
        unseen=set(bm.verts)
        while unseen:
            stack=[unseen.pop()]
            comp=set()
            while stack:
                v=stack.pop()
                comp.add(v)
                for edge in v.link_edges:
                    w=edge.other_vert(v)
                    if w in unseen:
                        unseen.remove(w)
                        stack.append(w)
            if min(v.co.z for v in comp)<-1 and abs(max(v.co.z for v in comp))<.0001:groups.append(comp)
        shell,=groups
        faces=[f for f in bm.faces if f.verts[0] in shell]
        volume=sum(f.verts[0].co.dot(f.verts[1].co.cross(f.verts[2].co)) for f in faces)/6
        waterplane=sum(f.calc_area() for f in faces if min(v.co.z for v in f.verts)>-.0001)
        entry.update(immersed_vertices=len(shell),immersed_faces=len(faces),m3=volume,m2=waterplane)
        print('Hydro',volume,waterplane)
        assert abs(volume-38.19159)<.0002 and abs(waterplane-40.042807)<.0002
    bm.free()
lo=[min(p[i] for p in points) for i in range(3)]
hi=[max(p[i] for p in points) for i in range(3)]
print('bounds',lo,hi)
# 帆腹中央两侧穿入的索具，仅检查距帆边、吊索连接点足够远的范围。
rig=BVHTree.FromPolygons(*geometry['Rig'],all_triangles=True)
main=BVHTree.FromPolygons(*geometry['Main'],all_triangles=True)
intersections=rig.overlap(main)
hits=[]
for r,m in intersections:
    center=sum((geometry['Main'][0][i] for i in geometry['Main'][1][m]),Vector())/3
    if 5.1<center.z<9.95 and .4<center.x<4.8:
        hits.append((r,m,list(center)))
print('central rig contacts',len(hits),hits[:2])
out={'parts':report,'min':lo,'max':hi,'central_rig_intersections':len(hits),'triangles':sum(item['triangles'] for item in report.values())}
if current:
    assert {k:len(v['shapes']) for k,v in report.items() if v['shapes']}=={'Main':2,'Jib':2,'Rig':10}
    out['input_sha256']=sha256(model.read_bytes()).hexdigest()
(report_dir/'roundtrip.json').write_text(json.dumps(out,indent=2)+'\n',encoding='utf-8')
assert len(report)==9 and not hits
assert all(not item['bad_uv'] and not item['boundary'] and not item['degenerate'] for item in report.values())
assert all(abs(x-y)<.0015 for x,y in zip(lo+hi,[-10.5,-2.1,-1.6,7.5,2.1,14.28]))
print('SLOOP ROUNDTRIP PASS')
