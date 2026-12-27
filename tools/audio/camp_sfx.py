"""A06-05 / A07-08。用既有的 48 kHz 生成器合成火塘与装水声，不用第三方录音。"""
import argparse
from pathlib import Path

import numpy as np
from harbor_sfx import RATE, TAU, count, timebase, drift, noise, grain, stamp, finish, write


def fire():
    rng = np.random.default_rng(167501)
    length = 9
    body = noise(rng, length, 72, 415, .25)
    ember = noise(rng, length, 510, 3460, .35)
    warmth = np.tanh(drift(rng, length, range(2,15)))
    base = (.34*body + .10*ember) * (1 + .39*warmth)
    crackle = np.stack([base, base], axis=-1)
    for _ in range(78):
        at = rng.uniform(0,length)
        count_ = int(rng.integers(2,6))
        for j in range(count_):
            grain_ = grain(rng, .135, rng.uniform(340,1300), rng.uniform(2500,6530),
                           .00012, rng.uniform(.002,.012))
            grain_[-count(.016):] *= np.linspace(1,0,count(.016))
            stamp(crackle,(at+j*rng.uniform(.012,.052))%length,grain_,
                  rng.uniform(.29,2.5) * (.6**j), rng.uniform(-.55,.55))
    # 单声道从营火世界位置发声。首尾是同一离散周期，不加不必要的静音段。
    mono = np.mean(crackle, axis=1, keepdims=True)
    return finish(mono, -8, -26).reshape(-1)


def fill():
    rng = np.random.default_rng(167502)
    track = np.zeros(count(1.38))
    t = timebase(1.38)
    splash = noise(rng,1.38,240,3020,.32)
    track += splash * (1 - np.exp(-t*27)) * np.clip((1.18-t)*6,0,1) * (.29+.11*drift(rng,1.38,range(5,20)))
    n = timebase(.092)
    for _ in range(99):
        at = rng.uniform(.02,1.19)
        speed = rng.uniform(350,1350) * (.82 + .44*at)
        bubble = np.sin(TAU * speed*n*(1+1.36*n)) * np.exp(-n*rng.uniform(58,173))
        stamp(track,at,bubble,rng.uniform(.21,.74))
    stamp(track,0,grain(rng,.21,74,580,.001,.039),.72)
    return finish(track,-9,-24)


def render(output):
    output.mkdir(parents=True, exist_ok=False)
    for name, samples in [("campfire_loop", fire()), ("fill_canteen",fill())]:
        a=samples.astype(float)/32768
        assert np.all(np.isfinite(a)) and np.max(np.abs(a)) <= .5 and .004 < np.std(a) < .13
        assert abs(np.mean(a)) < .0001
        if name.endswith("loop"):
            assert abs(a[0]-a[-1]) < np.quantile(np.abs(np.diff(a)),.999)
        write(output/(name+".wav"),samples)
        print(name, "seconds", len(samples)/RATE, "peak",round(max(abs(a)),5),
              "rms",round(np.std(a),6),"wrap",round(abs(a[-1]-a[0]),6))


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--output", type=Path, required=True)
    render(parser.parse_args().output)
