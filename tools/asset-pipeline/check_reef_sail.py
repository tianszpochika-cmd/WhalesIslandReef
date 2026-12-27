"""核对已导出 FBX 的主帆褶线、刚性杆长度和正反面响应。"""
import json
import sys
import math
import csv
from pathlib import Path

import bpy
import numpy as np

root = Path(sys.argv[sys.argv.index('--')+1]).resolve()
bpy.ops.wm.read_factory_settings(use_empty=True)
bpy.ops.import_scene.fbx(filepath=str(root/'ship_fishing_sail_v1.fbx'), use_image_search=False, use_anim=False)
obj, = list(bpy.context.scene.objects)
keys = obj.data.shape_keys.key_blocks
verts = len(obj.data.vertices)
def data(name):
    v = np.empty((verts, 3), np.float32)
    keys[name].data.foreach_get('co',v.ravel())
    return v

basis=data("Basis")
print('bounds', basis.min(axis=0), basis.max(axis=0), 'orientation',obj.matrix_world)
shapes = {name:data(name)-basis for name in keys.keys() if name!="Basis"}
for name,array in shapes.items():
    print(name, array.min(axis=0),array.max(axis=0))
tests=json.loads((root/'reef-geometry.json').read_text())['tests']
sprit=slice(*tests['sprit'])
boom=slice(*tests['boom'])
def rigid(points):
    return np.linalg.norm(points[None,:,:] - points[:,None,:],axis=2)
ds=rigid(basis[sprit])
db=rigid(basis[boom])
print('sprit',ds.max(),'boom',db.max())
rows=[]
delta=.545/2.
for frame in range(51):
    amount=frame/50
    a = (1-2*amount)*delta
    fold=.5*(1+math.sin(a)/math.sin(delta))
    arc=(math.cos(a)-math.cos(delta))/(1-math.cos(delta))
    p=basis+fold*shapes["Reef"]+arc*shapes["SpritArc"]
    e1=abs(rigid(p[sprit])-ds).max()
    e2=abs(rigid(p[boom])-db).max()
    diff=np.max(np.linalg.norm(shapes["Backwind"]*(1-fold),axis=1))
    edge=np.max(np.linalg.norm(shapes["LuffSin"]*(1-fold),axis=1))
    rows.append((frame,amount,fold,e1,e2,diff,edge,p[:,1].min()+2.62-.489,p[sprit,1].max()))
with (root/'geometry.csv').open('w',encoding='utf-8',newline='') as f:
    w=csv.writer(f)
    w.writerow(('step','sail','reef','sprit_error_m','boom_error_m','wind_delta_m','flutter_m','deck_gap_m','sprit_y_m'))
    w.writerows(rows)
print('first',rows[0],'last',rows[-1])
print('peak errors',max(r[3] for r in rows), max(r[4] for r in rows), min(r[7] for r in rows))
assert max(r[3] for r in rows)<.0001 and max(r[4] for r in rows)<.0001
assert min(r[7] for r in rows)>2.1
assert rows[-1][5] > .47 and rows[-1][6] > .03
assert all(rows[i][8]<rows[i+1][8] for i in range(50))
