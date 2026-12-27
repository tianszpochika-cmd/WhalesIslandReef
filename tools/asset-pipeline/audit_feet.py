"""在独立 feet-lab 下记录几何、动作、镜头与影片校验结果，不修改游戏资源。"""
import csv
from pathlib import Path
import math
import json
from hashlib import sha256
import cv2

base=Path.cwd()
assert (base/'.feet-lab').exists()
out=base/'report'
def read(case, source='samples.csv'):
    with (out/case/source).open(encoding='utf-8',newline='') as f:
        return list(csv.DictReader(f))

def minimum(row):
    hits=[float(row[n]) for n in ('groundLeft','groundRight') if float(row[n])<900]
    assert hits
    return min(hits)

def eye_rows(case):
    rows=[r for r in read(case,'sight.csv') if r['offset']=='0']
    assert len(rows)==60
    return {key:sum(r[key]=='True' for r in rows) for key in ('blockedL','blockedR','mouth','chin')}

def extents(rows):
    gap=[minimum(r) for r in rows]
    return dict(samples=len(gap),low_mm=round(min(gap)*1000,2),high_mm=round(max(gap)*1000,2),
                below_minus_20mm=sum(g<-.02 for g in gap),above_20mm=sum(g>.02 for g in gap))

def detail(rows):
    def ends(name):
        nums=[float(r[name]) for r in rows if abs(float(r[name]))<900]
        return [min(nums),max(nums)]
    return dict(**extents(rows),no_surface_left=sum(float(r['groundLeft'])==999 for r in rows),
                no_surface_right=sum(float(r['groundRight'])==999 for r in rows),
                **{n:ends(n) for n in ('groundLeft','groundRight','footYawL','footYawR','kneeL','kneeR','elbowL','elbowR','torsoYaw')})

original=read('original')
test=read('trial4')
movie=read('motion')
summary={}
for label,rows in [('original',original),('trial4',test)]:
    groups={s+'-'+c:detail([x for x in rows if x['surface']==s and x['clip']==c])
            for s,c in sorted({(r['surface'],r['clip']) for r in rows if r['surface'] in ('bar','deck','up','down')})}
    center=[r for r in rows if r['surface'] in ('up','down')]
    idle=[r for r in rows if r['surface']=='bar' and r['clip']=='Idle']
    ankle=[float(r['ankleL_z'])-float(r['ankleR_z']) for r in idle]
    summary[label]=dict(groups=groups,center=extents(center),sight=eye_rows(label),ankle_stagger=[min(ankle),max(ankle)])
    assert len(center)==230
    assert max(abs(float(r[name])) for name in ('groundLeft','groundRight') for r in idle)<.005

for ref,trial in zip(original,test):
    assert all(ref[n]==trial[n] for n in ('surface','clip','frame','x','y','z'))
summary['same_root_samples']=len(original)
summary['arm_max_delta_deg']=max(abs(float(a[k])-float(b[k])) for a,b in zip(original,test) for k in ('elbowL','elbowR'))
stairs=[r for r in test if r['surface'] not in ('bar','deck')]
summary['stairs']=extents(stairs)
summary['mid_stop']=extents([r for r in test if r['surface']=='stopping'])
summary['landed']=extents([r for r in test if r['surface']=='stairs-idle'])
summary['movie_support']=extents(movie)
assert len(stairs)==1666 and all(abs(minimum(r))<.02 for r in stairs)
assert all(v==0 for v in summary['trial4']['sight'].values())
capture=cv2.VideoCapture(str(out/'motion/stair-pass.mp4'))
assert capture.isOpened()
w,h,fps,frames=(round(capture.get(i)) for i in (3,4,5,7))
actual=0
while capture.read()[0]:
    actual+=1
capture.release()
assert (w,h,fps,frames,actual)==(1280,720,30,180,180)
summary['video']={'width':w,'height':h,'fps':fps,'decoded':actual}
(out/'metrics.json').write_text(json.dumps(summary,indent=2)+'\n',encoding='utf-8')
for k,v in summary.items():
    print(k, {n:m for n,m in v.items() if n!='groups'} if type(v)==dict else v)
paths=['game/Assets/Scripts/Gameplay/CaptainFooting.cs','game/Assets/Scripts/Gameplay/CaptainFooting.cs.meta',
       'game/Assets/Scripts/Gameplay/HarborWalker.cs','game/Assets/Prefabs/Island/house_port_tavern_v1.prefab',
       'game/Assets/Scenes/InitialHarbor.unity','tools/asset-pipeline/ImportTavern.cs','footing.patch',
       'tools/FeetAudit.cs','tools/audit_feet.py','report/metrics.json']
for case in ('original','trial4','motion'):
    paths+=sorted(p.relative_to(base).as_posix() for p in (out/case).iterdir())
with (out/'SHA256SUMS').open('w',encoding='utf-8') as f:
    for name in paths:
        f.write(sha256((base/name).read_bytes()).hexdigest()+'  '+name+'\n')
