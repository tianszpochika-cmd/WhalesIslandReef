"""Offline proof checks for CheckHarborRefit. Python 3.10+, no Unity or PIL needed."""
import argparse
import csv
import hashlib
import math
from pathlib import Path
import re
import struct


def require(cond, label):
    if not cond:
        raise RuntimeError(label)


def sha(path):
    return hashlib.sha256(path.read_bytes()).hexdigest().upper()


def audit(where, run):
    where = Path(where)
    evidence = where / 'report' / run
    log = (evidence / 'check.txt').read_text(encoding='utf-8-sig')
    require('REFIT PASS' in log, 'Unity did not finish all checks')
    require('shader ' not in log.lower(), 'Inspect shader warnings in Unity proof first')
    rows = list(csv.DictReader((evidence / 'physical.csv').open(encoding='utf-8-sig')))
    require(len(rows) == 103, 'Missing frame(s)')
    for row in rows:
        require(row['hits'] == row['slide_overlap'] == '0', 'deck clearance')
        require(int(row['probes']) >= (127 if row['ship'] == 'fishing' else 458), 'routing points')
    for hull, scale in [('fishing', .625), ('sloop', 1.)]:
        series = [r for r in rows if r['ship'] == hull and r['refit'] == 'BilgePump']
        require([int(r['frame']) for r in series] == list(range(51)), 'flood tick coverage')
        rods, arms = [], []
        for r in series:
            deg = math.remainder(float(r['lever']), 360.)
            height = float(r['rod_y'])
            sign = -1. if hull == 'sloop' else 1.
            expected = 1.292 + sign * .177 * math.sin(math.radians(deg))
            require(abs(height - expected) < .000012, 'spindle linkage')
            require((float(r['water_dx']) > 0) == (int(r['frame']) > 0), 'water gate')
            arms.append(deg)
            rods.append(height)
        require(min(arms) < -20.8 and max(arms) > 20.8, 'short lever travel')
        require(max(rods) - min(rods) > .125, 'short piston travel')
        print(f'{hull} 51 ticks, route probes {series[0]["probes"]}, piston travel '
              f'{(max(rods)-min(rods))*scale*1000:.1f} mm')
    require(len([r for r in rows if r['refit'] == 'CargoRacks']) == 1, 'rack sample')
    for sail in ['Main', 'Jib']:
        require(re.search(sail+r' materials=.+,RefitCanvas submeshes=1', log), 'cloth slot')
    pixels = int(re.search(r'cloth changed pixels (\d+)', log)[1])
    residual = int(re.search(r'cloth restore residual pixels (\d+)', log)[1])
    require(pixels > 1000 and residual < 100, 'cloth restore')
    print(f'canvas pixels changed={pixels}, residual={residual}')
    files = sorted(evidence.glob('*.png'))
    require(len(files) >= 12, 'capture count')
    for pic in files:
        raw = pic.read_bytes()
        require(raw[:8] == b'\x89PNG\r\n\x1a\n' and struct.unpack('>II', raw[16:24]) == (1280,720), 'image')
        require(len(raw) > 50_000, 'empty capture?')
    require(len({sha(p) for p in files}) >= len(files)-1, 'duplicate condition')
    require(sha(evidence / 'cloth-before.png') == sha(evidence / 'cloth-restored.png'), 'image mismatch after uninstall')
    baseline = where/'expected' if (where/'expected').exists() else where/'revB'
    parts = sorted(f for f in baseline.rglob('*') if f.is_file())
    require(len(parts) == 4, 'only two new files and their GUIDs expected')
    for part in parts:
        require(sha(part) == sha(where / part.relative_to(baseline)), 'candidate drift')
        print(f'{sha(part)} {part.name}')
    for asset, digest in {
            'temp/path.csv': 'F3BECCBB437E95E2AAA20FAE0920DFD8E539AB678C5054376CA16B88D8976F94',
            'game/Assets/Art/Models/Ships/ship_sloop_v1.fbx': '0FC9102C17FF40AC03B68954EC01F768C5D7C84EAEE958C7D17681A9622B6BB0',
            'game/Assets/Prefabs/Ships/ship_sloop_v1.prefab': '487446E68B3FA6221BA1E4731FA2077A9EF3B7C3B1839A09D8F2FC83504FF478',
            'game/Assets/Resources/Effects/FlotsamSurface.shader': 'F175C94E82B8B11EEE097154CB2D5830EB986308F6C14FF9BF2B077CB013FB80'}.items():
        require(sha(where / asset) == digest, 'baseline drift ' + asset)
    print(f'PASS {len(files)} Unity frames, {len(rows)} clearance rows, fixed source hashes')


if __name__ == '__main__':
    parser = argparse.ArgumentParser()
    parser.add_argument('run')
    parser.add_argument('--root', type=Path, default=Path(__file__).resolve().parents[1])
    args = parser.parse_args()
    audit(args.root, args.run)
