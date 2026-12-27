"""在独立视觉检验工程的父目录运行，核对逐步结果、有效影片和来源。"""
from pathlib import Path
from collections import Counter
import csv
from hashlib import sha256
import json
import cv2

root = Path.cwd()
assert (root/'.sail-lab').is_file()
report = root/'report'
def sha(path):
    return sha256(path.read_bytes()).hexdigest()

def records(name):
    with (report/name).open(encoding='utf-8', newline='') as f:
        return list(csv.DictReader(f))

movie = cv2.VideoCapture(str(report/'sail-motion.mp4'))
assert movie.isOpened()
width, height, rate, count = [int(movie.get(k)) for k in (3,4,5,7)]
assert (width,height,rate,count)==(1280,720,25,150)
decoded = 0
while movie.read()[0]:
    decoded += 1
movie.release()
assert decoded==count
dynamic, underway, walk = [records(n+'.csv') for n in ('dynamic','underway','walk')]
assert (len(dynamic), len(underway)) == (300,900)
assert all(x['differing_fields']=='0' for x in dynamic+underway)
assert [int(x['tick']) for x in dynamic+underway] == list(range(11251,12451))
assert all(x['step']=='Advanced' for x in underway)
walks = {}
for tick in sorted({x['tick'] for x in walk}):
    path = [x for x in walk if x['tick']==tick]
    assert path[0]['mode']==path[-1]['mode']=='shore' and any(x['at_helm']=='True' for x in path)
    walks[tick]={'sail':float(path[0]['sail']), 'trim':float(path[0]['trim']), 'samples':len(path)}
assert len(walks)==3
poses=records('sweep.csv')
assert len(poses)==51 and min(float(x['deck_gap_m']) for x in poses)>2.1
assert (report/'check.txt').read_text(encoding='utf-8-sig').strip().endswith('PASS')
pictures=list(report.glob('hoist-*.png'))+list(report.glob('wind-*.png'))+[report/'flutter.png']
assert len(pictures)==9 and len({sha(p) for p in pictures})==9
result = {'decoded':decoded,'duration':decoded/rate,'width':width,'height':height,'fps':rate,
          'steps':len(dynamic+underway),'fields':len(dynamic+underway)*21,'divergences':0,
          'underway':dict(Counter(x['step'] for x in underway)),'peak_speed':max(float(x['speed']) for x in underway),
          'start':underway[0],'finish':underway[-1], 'gangplank':walks,
          'min_deck_gap':min(float(x['deck_gap_m']) for x in poses)}
print(result)
(report/'verify.json').write_text(json.dumps(result,indent=2)+'\n',encoding='utf-8')
paths = [
    'game/Assets/Editor/SailOriginal.fbx',
    'game/Assets/Art/Models/Ships/ship_fishing_sail_v1.fbx',
    'game/Assets/Art/Models/Ships/ship_fishing_sail_v1.fbx.meta',
    'game/Assets/Art/Materials/Harbor/ship_fishing_v1.mat',
    'game/Assets/Art/Textures/Ships/ship_fishing_v1_albedo.png',
    'game/Assets/Prefabs/Ships/ship_fishing_v1.prefab',
    'game/Assets/Scenes/InitialHarbor.unity',
    'game/Assets/Scripts/Gameplay/FishingSail.cs',
    'game/Assets/Scripts/Gameplay/FishingSail.cs.meta',
    'game/Assets/Scripts/Gameplay/HarborVoyage.cs',
    'tools/asset-pipeline/harbor_study.py','tools/asset-pipeline/export_fishing_boat.py',
    'tools/asset-pipeline/export_reef_sail.py','tools/asset-pipeline/check_reef_sail.py',
    'tools/asset-pipeline/ReefPreview.cs','tools/asset-pipeline/ReefMotion.cs',
    'tools/asset-pipeline/audit_reef_sail.py',
    'HarborVoyage.patch','ship_fishing_v1.patch']
paths += sorted('report/'+f.name for f in report.iterdir() if f.suffix in ('.png','.mp4','.csv','.json') or f.name=='check.txt')
with (report/'SHA256SUMS').open('w',encoding='utf-8') as f:
    for name in paths:
        f.write(sha(root/name)+'  '+name+'\n')
