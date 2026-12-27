"""完整核对导出物、挂点、Unity 依赖及 60 厘米甲板通路。只在独立样本目录运行。"""
from pathlib import Path
from hashlib import sha256
from itertools import combinations
from collections import Counter
import csv
import math
import json
import re

root=Path.cwd()
current=(root/'.sloop-game').is_file()
if not current and not (root/'.sloop-lab').is_file():
    raise RuntimeError('Missing independent fixture')
report=root/'report'/'current-sloop' if current else root/'report'
unity=(report/'unity.txt').read_text(encoding='utf-8')
prefix='ship_sloop_v1'
def digest(path):
    return sha256(path.read_bytes()).hexdigest()
def rows(path):
    with path.open(encoding='utf-8-sig', newline='') as f:
        return list(csv.DictReader(f))
def guid(path):
    return re.search(r'(?m)^guid: ([a-f0-9]{32})', Path(str(path)+'.meta').read_text(encoding='utf-8')).group(1)

files=sorted(p for p in (root/'game/Assets').rglob(prefix+'*') if p.is_file())
assert len(files)==10
assets=[f for f in files if f.suffix!='.meta']
assert len(assets)==5 and len({guid(f) for f in assets})==5
prefab=next(p for p in assets if p.suffix=='.prefab')
mat=next(p for p in assets if p.suffix=='.mat')
visual=prefab.read_text(encoding='utf-8')
assert 'MeshCollider:' not in visual and 'MonoBehaviour:' not in visual
assert visual.count('BoxCollider:')==26
assert visual.count(guid(mat))==9
for asset in assets:
    if asset.suffix=='.fbx':
        assert guid(asset) in visual
    if asset.suffix=='.png':
        assert guid(asset) in mat.read_text(encoding='utf-8')
    if current:
        relative=asset.relative_to(root/'game').as_posix()
        assert 'sha256 '+relative+' '+digest(asset) in unity.splitlines(),relative
    elif asset.suffix in ('.png','.fbx'):
        assert digest(asset)==digest(root/'work'/asset.name)
scene=root/'game/Assets/Scenes/InitialHarbor.unity'
scene_text=scene.read_text(encoding='utf-8')
if current:
    assert re.search(r'(?m)^  shipyardSloop: \{fileID: -?[1-9]\d*, guid: '+guid(prefab)+r', type: 3\}$',scene_text)
    assert not re.search(r'm_SourcePrefab: .*guid: '+guid(prefab),scene_text)
    anchors=rows(report/'anchors.csv')
    boxes=rows(report/'boxes.csv')
else:
    assert guid(prefab) not in scene_text
    anchors=rows(root/'work'/(prefix+'_anchors.csv'))
    boxes=rows(root/'work'/(prefix+'_boxes.csv'))
assert len(anchors)==len({a['name'] for a in anchors})==40
for item in anchors+boxes:
    assert 'm_Name: '+item['name'] in visual
at={p['name']:tuple(float(p[k]) for k in ('x','y','z')) for p in anchors}
assert at['Helm']==(-4.8,1.2,0) and at['Waterline']==(0,0,0)
assert at['GatePort']==(-1.15,1.20,1.755) and at['GateStarboard']==(-1.15,1.20,-1.755)
crew=[at[n] for n in at if n.startswith('Crew') or n=='Helm']
assert len(crew)==13
minimum=min(math.dist(a,b) for a,b in combinations(crew,2))
assert minimum>.6
assert len([k for k in at if k.startswith('Gun')])==8
readback=json.loads((report/'roundtrip.json').read_text())
assert len(readback['parts'])==9 and readback['triangles']==57768
hydro=readback['parts']['Hull']
if current:
    assert readback['input_sha256']==digest(next(p for p in assets if p.suffix=='.fbx'))
    assert abs(38.19159-hydro['m3'])<.0002 and abs(40.042807-hydro['m2'])<.0002
    assert {k:len(v['shapes']) for k,v in readback['parts'].items() if v['shapes']}=={'Main':2,'Jib':2,'Rig':10}
else:
    raw=json.loads((report/'model.json').read_text())
    assert raw['triangles']==57768
    assert abs(raw['parts']['Hull']['submerged_core_m3']-hydro['m3'])<.0001
    assert abs(raw['reference_waterplane_m2']-hydro['m2'])<.0001
assert readback['central_rig_intersections']==0
assert all(not any(v[k] for k in ('degenerate','boundary','bad_uv')) for v in readback['parts'].values())
assert 'SLOOP PASS' in unity and unity.count('atHelm=True')==2
probes=rows(report/'routes.csv')
prior=[] if current else rows(report/'routes-before.csv')
def blocked(r):
    return bool(r['walk']!='True' or r['solid'] or r['visual'] or float(r['gap'])>.003)
assert not any(blocked(r) for r in probes)
assert len(probes)==545 and (current or len(prior)==544)
def locations(probes):
    return {(p['path'],p['index']):(p['x'],p['y'],p['z']) for p in probes}
new=locations(probes)
if current:
    assert len(new)==545
    assert Counter(p['path'] for p in probes)=={'crew':12,'lookout':1,'PortFore':144,'PortAft':122,'StarboardFore':144,'StarboardAft':122}
    for i in range(1,13):
        assert math.dist(at[f'Crew{i:02d}'],tuple(map(float,new['crew',str(i)])))<.0001
else:
    assert all(new[k]==v for k,v in locations(prior).items())
data={'assets':{f.relative_to(root).as_posix():{'guid':guid(f),'bytes':f.stat().st_size} for f in assets},
      'scene_sha256':digest(scene),'parts':len(readback['parts']),'triangles':readback['triangles'],
      'static_waterplane_m2':hydro['m2'],'submerged_core_m3':hydro['m3'],
      'main_lowest_m_above_deck':readback['parts']['Main']['min'][2]-1.2,
      'hull_length_m':hydro['max'][0]-hydro['min'][0],
      'overall_length_m':readback['max'][0]-readback['min'][0],
      'beam_m':readback['max'][1]-readback['min'][1],'draft_m':-readback['min'][2],
      'anchor_count':len(anchors),'deck_proxies':sum(p['kind']=='deck' for p in boxes),
      'solid_proxies':sum(p['kind']=='solid' for p in boxes),'crew_and_helm_min_spacing_m':minimum,
      'initial_conflicts':dict(Counter(r['visual'] for r in prior if blocked(r))),
      'probes':dict(Counter(v['path'] for v in probes)),'total':len(probes),
      'final_conflicts':sum(blocked(r) for r in probes),'max_floor_gap_m':max(float(r['gap']) for r in probes)}
if current: data.pop('initial_conflicts')
(report/'audit.json').write_text(json.dumps(data,indent=2)+'\n',encoding='utf-8')
files+=sorted((root/'tools/asset-pipeline').glob('*sloop*.py'))+[root/'tools/asset-pipeline/CheckSloop.cs']
if not current: files+=sorted((root/'work').glob('*.csv'))+[root/'work'/(prefix+'.blend')]
files+=sorted(p for p in report.iterdir() if p.suffix in ('.json','.csv','.png') or p.name=='unity.txt')
with (report/'SHA256SUMS').open('w',encoding='utf-8') as f:
    for item in files:
        f.write(digest(item)+'  '+item.relative_to(root).as_posix()+'\n')
print(json.dumps(data,indent=2))
print('verified',len(files),'files')
