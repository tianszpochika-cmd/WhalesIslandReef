"""A06-05 · Wooden oarlocks, blade entry, turbulent wash and water droplets. Mono 48 kHz PCM."""
import argparse
import csv
from pathlib import Path
import numpy as np
from harbor_sfx import TAU, timebase, noise, grain, stamp, finish, write
from check_harbor_sfx import inspect, LENGTHS


def stroke(seed):
    rng = np.random.default_rng(seed)
    t = timebase(1.04)
    # 短促的桨架触碰、桨面入水、桨下涡流和细小滴水，按每支桨各自的位置混音。
    y = noise(rng, 1.04, 104, 570, .32) * np.sqrt(t) * np.exp(-4.6*t)
    for when, band, level in ((.002,520,.093),(.037,1600,.03)):
        stamp(y,when,grain(rng,.17,140,band,.0013,.021), level)
    stamp(y,.043,grain(rng,.33,520,4600,.017,.085),.103)
    stamp(y,.07,grain(rng,.61,96,830,.025,.158),.232)
    stamp(y,.206,grain(rng,.64,225,2400,.062,.188),.144)
    stamp(y,.38,grain(rng,.5,1040,5240,.016,.096),.049)
    for n in range(68):
        when = rng.uniform(.045,.81)
        burst = timebase(.081)
        air = rng.uniform(395,1800)
        bubble = np.sin(TAU * air * burst * (1 + rng.uniform(1.2,4.5)*burst))
        damp = np.exp(-burst*rng.uniform(68,158))
        stamp(y,when,bubble*damp,rng.uniform(.008,.096)*np.exp(-when*1.38))
    return finish(y,-9,-23)


def render(folder):
    folder.mkdir(parents=True,exist_ok=False)
    rows=[]
    for n in (1,2):
        path=folder/f"oar_splash_{n:02d}.wav"
        write(path,stroke(167549+n))
        LENGTHS[path.stem]=1.04
        row,_=inspect(path)
        rows.append(row)
    if rows[0]["sha256"] == rows[1]["sha256"]:
        raise ValueError("Identical oar sounds")
    with (folder/"strokes.csv").open("w",encoding="utf-8",newline="") as target:
        report=csv.DictWriter(target,fieldnames=rows[0])
        report.writeheader()
        report.writerows(rows)


if __name__=="__main__":
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--output",type=Path,required=True)
    render(parser.parse_args().output)
