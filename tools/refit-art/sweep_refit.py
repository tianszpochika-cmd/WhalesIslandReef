"""Offline millimetre sweep. Python 3.10+, numpy, shapely. Read frozen local hull geometry only."""
from hashlib import sha256
from shapely.geometry import MultiPoint, box
from shapely.affinity import rotate
from pathlib import Path
import math,struct,zlib
import numpy as np

def tiller_vertices(file):
    data = file.read_bytes()
    assert data[:18] == b'Kaydara FBX Binary'
    version, = struct.unpack_from('<I',data,23)
    assert version == 7400
    idx = data.index(b'Tiller\0\x01Geometry')
    where = data.index(b'Vertices',idx) + 8
    typ,n,mode,size = struct.unpack_from('<cIII',data,where)
    assert typ == b'd' and 100 < n < 5000
    buf = data[where+13:where+13+size]
    arr = np.frombuffer(zlib.decompress(buf) if mode else buf, dtype='<f8').reshape((-1,3))
    return arr * [-1,1,1]


def require(value, reason):
    if not value:
        raise ValueError(reason)


def digest(path):
    return sha256(path.read_bytes()).hexdigest().upper()


def sweep_sloop(hull, pump_z, check):
    # FBX mesh is in metres, relative to TillerPivot. Segments follow export_sloop.py::stern.
    require(hull.shape == (88,3), "tiller mesh")
    tx, ty = -6.64, 1.82
    shaft, timber, grip = hull[:16], hull[16:36], hull[36:]
    require(timber[:,1].min()+ty > 1.56, 'handle lower bound')
    stem = MultiPoint(shaft[:,[0,2]]).convex_hull
    beam = MultiPoint(timber[:,[0,2]]).convex_hull
    rings = MultiPoint(grip[:,[0,2]]).convex_hull
    fixed = {}
    # Bounds of pump solids by height. Lower plate and braces sit below the wooden steering arm.
    x0 = -6.463 - tx
    def envelope(name, x1, x2, z1, z2, low_only=False):
        fixed[name] = (box(x0+x1, pump_z+z1, x0+x2, pump_z+z2), low_only)
    envelope('foot&fork braces', -.1865, .1865, -.216, .216, True)
    envelope('barrel', -.163, .163, -.163, .163)
    envelope('outlet', -.850, .04, -.075, .075)
    for sign in (-1,1):
        envelope('fork' + str(sign), sign*.055-.0155, sign*.055+.0155, .177-.0295, .177+.0295)
    require(1.204 + 1.253 - .161/2 > ty+hull[:,1].max(), 'upper fork overlaps tiller')
    at, least = None, math.inf
    sample_degrees = .1
    interference = []
    for step in range(-170,171):
        angle = step*sample_degrees
        # Unity positive world Y rotation points +X towards -Z.
        shapes = [rotate(s, -angle, origin=(0,0)) for s in [stem,beam,rings]]
        for name, (shape, low_only) in fixed.items():
            for material, part in enumerate(shapes[:1] if low_only else shapes):
                gap = shape.distance(part)
                if gap < least:
                    least = gap
                    at = (round(angle,1),name,('stem','tiller','grip')[material])
                if gap < 1e-8:
                    overlap = part.intersection(shape)
                    interference.append((round(angle,1),name,
                        round((overlap.bounds[3]-overlap.bounds[1])*1000,3)))
    travel = np.linalg.norm(hull[:,[0,2]],axis=1).max()*math.radians(sample_degrees/2)
    print(f'sloop pump z={pump_z:.3f} sweep 341 positions, closest {at}, min projection gap {1000*least:.3f} mm')
    if interference:
        print('projection overlaps (degrees, part, Z span in mm)', interference)
    if not check:
        return
    # Nearest measured angle differs from a continuous yaw by at most 0.05 degrees.
    require(least-travel > .025, 'tiller sweep too close')
    print(f'continuous projection lower bound {1000*(least-travel):.3f} mm (subtract arc travel {1000*travel:.3f} mm)')
    lever_low = 1.204+1.292-.701*math.sin(math.radians(21))-.046
    spindle_low = 1.204+1.292-.177*math.sin(math.radians(21))-.291
    steering_high = ty+hull[:,1].max()
    lamp = 1.132-.158+pump_z+.177-math.hypot(.701,.046)
    # At and across the aft rail the tube is over 2.2 m. Lower outlet clears rail end.
    rail = 1.204+1.075-.069-(2.028+.095/2)
    lower_end = (-6.84-.071)-(-6.463-.781+.081+.068)
    checks={'lever vs tiller': lever_low-steering_high, 'piston vs tiller': spindle_low-steering_high,
            'lever vs lamp': lamp, 'outlet vs aft rail top': rail, 'elbow vs rail back': lower_end}
    for name, gap in checks.items():
        print(f'{name} >= {gap*1000:.2f} mm')
        require(gap > .025, name)


def sweep_fishing(scene):
    text = scene.read_text(encoding='utf-8-sig')
    require('m_LocalPosition: {x: -2.14, y: 0.85999995, z: 0}' in text and
            'm_LocalScale: {x: 0.86, y: 0.065, z: 0.06}' in text, 'fishing tiller snapshot')
    # Handle is a box spanning +/-30 mm across its axis. Rotate the complete steering bar at +/-35 deg.
    lower_x = -2.018-.216*.625
    upper_x = -2.018+.216*.625
    nearest_z = .510-.1865*.625
    near_side = box(lower_x+2.14, nearest_z, upper_x+2.14, 1.24)
    handle = box(-.04,-.03,.82,.03)
    gap = min(near_side.distance(rotate(handle,step/10,origin=(0,0))) for step in range(-350,351))
    lever = .512+.625*(1.292-.701*math.sin(math.radians(21))-.046)
    bound = gap-math.hypot(.82,.03)*math.radians(.05)
    print(f'fishing pump vs steering handle, 701 positions, continuous projection >= {1000*bound:.2f} mm')
    print(f'fishing lever above handle >= {1000*(lever-.86-.065/2):.2f} mm')
    require(bound>.08 and lever > 1, 'fishing clearance')


if __name__=='__main__':
    root = Path(__file__).resolve().parents[2]
    assets = root/'game/Assets'
    hull = assets/'Art/Models/Ships/ship_sloop_v1.fbx'
    code = root/'game/Assets/Scripts/Gameplay/HarborRefit.cs'
    require(digest(hull)=='0FC9102C17FF40AC03B68954EC01F768C5D7C84EAEE958C7D17681A9622B6BB0','unexpected hull')
    require(digest(code)=='286713697F2AF9A2A1D89177ACC6D9358EEFD22DF2D49A377AD8A79FCDE1AC24','unexpected refit')
    mesh=tiller_vertices(hull)
    sweep_sloop(mesh,-.370,False)
    sweep_sloop(mesh,-.400,True)
    sweep_fishing(assets/'Scenes/InitialHarbor.unity')
    print('PASS')
