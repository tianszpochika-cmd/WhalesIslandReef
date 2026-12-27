"""汇总已有 Blender、生态采样和微型 Unity 工程的证据；不修改游戏与场景。"""
import csv
import json
import re
from pathlib import Path
from hashlib import sha256
from collections import Counter

root=Path.cwd()
if not (root/'.littoral-lab').exists():raise RuntimeError('isolated fixture required')
report=root/'report'
def read_csv(name):
    with Path(name).open(encoding='utf-8-sig',newline='') as f:
        return list(csv.DictReader(f))
def digest(path):
    return sha256(path.read_bytes()).hexdigest()

poses=read_csv(report/'poses.csv')
by_kind=Counter(p['species'] for p in poses)
by_action=Counter(p['species']+'.'+p['medium']+'.'+p['action'] for p in poses)
models=json.loads((report/'models.json').read_text())
geometry=json.loads((report/'geometry.json').read_text())
physics={(p['species'],p['track'],p['tick'],p['action']):p for p in poses}
photos=sorted(report.glob('*.png'))
for png in photos:
    assert png.stat().st_size>10000
    meta=json.loads(png.with_suffix('.json').read_text())
    key=meta['species'],meta['track'],meta['tick'],meta['action']
    assert meta['image']==png.name and all(meta[n]==v for n,v in physics[key].items())
assert len(photos)==11
for row in geometry:
    model=models[row['species']]
    assert row['triangles']==model['triangles'] and row['shape_keys']==model['keys']
    assert row['nonmanifold']==row['uv_degenerate']==0 and row['roundtrip_delta_m']<.00001
    assert abs(row['length_m']-model['length_m'])<.0001
source_files=sorted(p for p in (root/'game/Assets').rglob('*') if p.is_file())
assert len(source_files)==10 and not any(p.name=='Animals.meta' for p in source_files)
for f in source_files:
    copy=root/'temp/probe'/f.relative_to(root/'game')
    assert digest(f)==digest(copy),f.name
assert digest(root/'tools/asset-pipeline/ImportLittoral.cs')==digest(root/'temp/probe/Assets/Editor/ImportLittoral.cs')
fixture=(root/'temp/mini2.log').read_text(encoding='utf-8',errors='ignore')
assert '[Probe] PASS' in fixture and 'Application will terminate with return code 0' in fixture
matches=re.findall(r'\[Probe\] (\w+) samples=(\d+) groundChecks=(\d+)',fixture)
assert len(matches)==5 and all(by_kind[n]==int(c) for n,c,g in matches)
with (root/'temp/mesh-verify.csv').open(encoding='utf-8-sig',newline='') as f:
    checks=list(csv.reader(f))
with (report/'unity-fixture.csv').open('w',encoding='utf-8',newline='') as f:
    w=csv.writer(f)
    w.writerow(['species','triangles','length_m','keys','max_delta_m','max_ground_gap_m','replay_m','bakes','observations','missing_ground_rejections'])
    for row,(name,count,miss) in zip(checks,matches):
        assert row[0]==name and int(row[2])==models[name]['triangles']
        assert int(row[4])==len(models[name]['keys']) and float(row[6])<.006 and float(row[7])==0
        w.writerow([row[0],*row[2:],count,miss])
summary={'samples':len(poses),'observational_actions':dict(by_action),
    'capture_count':len(photos),'max_fbx_vertex_delta_m':max(item['roundtrip_delta_m'] for item in geometry),
    'triangles':sum(row['triangles'] for row in geometry),'shape_keys':sum(len(row['shape_keys']) for row in geometry),
    'isolated_unity':{'pose_assignments':sum(int(t[1]) for t in matches),'missing_ground_rejections':sum(int(t[2]) for t in matches),
        'grounded_perch':by_action['Macaw.Air.Perch'],'baked_samples':sum(int(row[8]) for row in checks),
        'max_ground_error_m':max(float(row[6]) for row in checks),'max_replay_m':max(float(row[7]) for row in checks)},
    'perch':next(r['perching'] for r in geometry if r['species']=='Macaw'),
    'observations_assembly':digest(root/'temp/Fauna.dll'),'unity_systems_assembly':digest(root/'temp/probe/Assets/Plugins/Whalebone.Systems.dll')}
(report/'audit.json').write_text(json.dumps(summary,indent=2)+'\n',encoding='utf8')
paths=source_files+[root/'work/littoral_animals_v1.blend']
paths+=sorted(p for p in (root/'tools/asset-pipeline').iterdir() if p.suffix in ('.py','.cs'))
paths+=sorted(p for p in report.iterdir() if p.suffix in ('.csv','.json','.png'))
with (report/'SHA256SUMS').open('w',encoding='utf8') as f:
    for p in paths:f.write(digest(p)+'  '+p.relative_to(root).as_posix()+'\n')
print(json.dumps(summary,indent=2))
print('verified',len(paths),'files')
