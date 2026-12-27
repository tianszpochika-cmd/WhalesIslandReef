"""复核独立样船的通行、连续持舵、形态、保存读回和素材引用。"""
from pathlib import Path
from hashlib import sha256
import csv
import json
import re
from collections import Counter

root=Path.cwd()
if not (root/'.sloop-game').is_file():raise RuntimeError("Only run on an isolated copy")
out=root/'report/lead'
def rows(name):
    with (out/name).open(encoding='utf8',newline='') as f:return list(csv.DictReader(f))
def sha(path):return sha256(path.read_bytes()).hexdigest()

walk=rows('walk.csv')
cases=Counter(p['crew'] for p in walk)
assert set(cases)=={'0','1','4','12','-12'} and all(n==936 for n in cases.values())
assert all(p['supported']=='True' for p in walk)
for c in cases:
    for path in ['helm-1','helm1','back-1']:
        end=[p for p in walk if p['crew']==c and p['course']==path][-1]
        assert end['at_helm']=='True' if path.startswith('helm') else end['mode']=='shore'
sweep=rows('sweep.csv')
assert len(sweep)==25 and all(int(p['body_contacts'])==int(p['clearance_contacts'])==0 for p in sweep)
tilt=rows('tilt.csv')
assert len(tilt)==101 and all(abs(float(p['target_error']))<.005 and abs(float(p['root_error']))<.001 for p in tilt)
geometry=rows('geometry.csv')
assert len(geometry)==105 and all(int(p[k])==0 for p in geometry for k in ('main_thin','jib_thin','rig_thin'))
save=rows('sloop-snapshots.csv')
assert len(save)==3 and all(int(p['shore'])+int(p['deck'])==4680 for p in save)
assert all(int(p['rejected_invalid'])==2 for p in save)
summary=(out/'audit.txt').read_text(encoding='utf-8')
assert 'SLOOP RIG PASS' in summary and 'original fishing helm pass' in summary
model=root/'game/Assets/Art/Models/Ships/ship_sloop_v1.fbx'
prefab=root/'game/Assets/Prefabs/Ships/ship_sloop_v1.prefab'
material=root/'game/Assets/Art/Materials/Harbor/ship_fishing_v1.mat'
rig_material=root/'game/Assets/Art/Materials/Harbor/ship_sloop_v1.mat'
text=prefab.read_text(encoding='utf8')
def guid(path):return re.search(r'guid: ([0-9a-f]{32})',Path(str(path)+'.meta').read_text()).group(1)
assert guid(model)=='6407c63a14493eb4f9655b71c10085e5' and guid(prefab)=='122794edf2febfa43889b50dac23d878'
assert text.count(guid(rig_material))==9
assert text.count('BoxCollider:')==26
info={
    'walk':dict(cases),'negative_12_means':'12 hired crew, no veteran','walk_blocked':0,
    'finger_to_target_max_m':max(float(x['target_error']) for x in tilt),
    'actor_root_displacement_max_m':max(float(x['root_error']) for x in tilt),
    'min_torch_separation_m':min(float(x['torch_distance']) for x in tilt),
    'max_shoe_plane_offset_m':max(float(x) for x in re.findall(r'maxSoleError=(\d+\.\d+)',summary)),
    'rig_sweep_points':sum(int(p['points']) for p in sweep),
    'clearance_conflicts':0,'minimum_main_clearance_m':min(float(p['main_bottom']) for p in sweep),
    'geometry_samples':len(geometry),'collapsed_faces':0,
    'max_gaff_length_error_m':max(float(p['gaff_distance_error_m']) for p in geometry),
    'fixed_end_shift_m':max(float(p['fixed_line_shift_m']) for p in geometry),
    'clew_nearest_mesh_max_m':max(float(p['jib_endpoint_error_m']) for p in geometry),
    'json_reads':sum(sum(int(p[k]) for k in ('shore','deck','helm','fore_aft_extent')) for p in save),
    'invalid_rejected':sum(int(p['rejected_invalid']) for p in save),
    'fbx_guid':guid(model),'prefab_guid':guid(prefab)}
(out/'summary.json').write_text(json.dumps(info,indent=2)+'\n',encoding='utf8')
items=[model,prefab]
for name in ('SloopRig.cs','SloopRig.cs.meta','SloopTillerGrip.cs','SloopTillerGrip.cs.meta','HarborWalker.cs'):
    items.append(root/'game/Assets/Scripts/Gameplay'/name)
items+=sorted((root/'tools/asset-pipeline').glob('*.*'))
items+=[root/'HarborWalker.patch',root/'crew-layout.patch',root/'report/old-ids.csv',root/'report/rig-ids.csv',root/'report/rig-model.json']
items+=sorted(p for p in out.iterdir() if p.suffix in ('.png','.csv','.json','.txt'))
with (out/'SHA256SUMS').open('w',encoding='utf8') as f:
    for p in items:f.write(sha(p)+'  '+p.relative_to(root).as_posix()+'\n')
print(json.dumps(info,indent=2))
print(len(items),'items verified')
