"""A06-05 原创环境和动作音效。所有波形从确定性噪声、冲击、摩擦与阻尼模型算出。

仅依赖 Python 3.10+ 和 NumPy。无外部音源、采样包、音乐或联网请求。
python tools/audio/harbor_sfx.py --output <新目录>
"""
import argparse
from pathlib import Path
import wave

import numpy as np


RATE = 48000
TAU = 2 * np.pi


def count(seconds):
    return int(round(seconds * RATE))


def timebase(seconds):
    return np.arange(count(seconds)) / RATE


def rms(x):
    return np.sqrt(np.mean(x * x))


def unit(x):
    return x / max(1e-12, rms(x))


def noise(rng, seconds, low, high, slope=.0):
    """频域滤出一种声源的通带，首尾共用同一个离散周期。"""
    n = count(seconds)
    freq = np.fft.rfftfreq(n, 1 / RATE)
    freq[0] = 1
    weight = (freq / 1000) ** (-slope)
    weight /= np.sqrt((1 + (low / freq) ** 6) * (1 + (freq / high) ** 8))
    weight[0] = 0
    z = rng.standard_normal(len(freq)) + 1j * rng.standard_normal(len(freq))
    return unit(np.fft.irfft(weight * z, n=n))


def drift(rng, seconds, cycles):
    """只取周期的整数倍，避免包络在环回时跳变。"""
    phase = timebase(seconds) * TAU / seconds
    return unit(sum(rng.uniform(.4, 1) * np.sin(n * phase + rng.uniform(0, TAU)) for n in cycles))


def transient(t, attack, decay):
    return (1 - np.exp(-t / attack)) * np.exp(-t / decay)


def grain(rng, seconds, low, high, attack, decay):
    return noise(rng, seconds, low, high) * transient(timebase(seconds), attack, decay)


def stamp(track, at, src, level=1, pan=0):
    """向立体声声场放置颗粒。跨周期的衰减段接续到开头。单声道动作超长处裁切。"""
    i = count(at)
    if track.ndim == 1:
        n = min(len(src), len(track) - i)
        if n > 0:
            track[i:i+n] += src[:n] * level
        return
    i %= len(track)
    amp = level * np.sqrt([1 - pan, 1 + pan])
    n = min(len(src), len(track) - i)
    track[i:i+n] += src[:n, None] * amp
    if n < len(src):
        track[:len(src)-n] += src[n:, None] * amp


def wood(rng, strength=1, weight=1):
    """木板受力时的接触冲击和数个非谐振动模态。质量改变接触时长与余振。"""
    t = timebase(.41)
    y = grain(rng, .41, 180, 2900 / weight, .00074, .009 * weight)
    y += .83 * grain(rng, .41, 75, 430, .0012, .024 * weight)
    for hz, decay, amp in ((99, .061, 1.1), (176, .039, .71), (331, .03, .43), (584, .018, .35)):
        f = hz * rng.uniform(.89, 1.19) / weight
        y += amp * np.sin(TAU * f * t) * transient(t, .00042, decay * rng.uniform(.78, 1.16))
    return strength * y


def step(rng, index):
    y = np.zeros(count(.50))
    weight = [1.09, .93, 1.0][index]
    # 脚跟、脚掌、皮底擦过木纹，落点与间隔均不相同。
    stamp(y, .008, wood(rng, .61, weight))
    stamp(y, .012, grain(rng, .19, 520, 5700, .0015, .029), .29)
    settle = rng.uniform(.062, .108)
    stamp(y, settle, wood(rng, .31, .85 * weight))
    stamp(y, settle + .018, grain(rng, .22, 600, 3900, .009, .038), .23)
    stamp(y, settle + .035, grain(rng, .29, 65, 215, .009, .051), .19)
    stamp(y, .031, friction(rng, .25, 48 + index * 12, 238), .069)
    return y


def sail(rng):
    y = np.zeros(count(1.38))
    t = timebase(1.38)
    # 兜风到张紧时出现短促的压力波，随后几处帆缘以不同速度拍打。
    y += .38 * noise(rng, 1.38, 105, 1240, .45) * np.exp(-((t - .34) / .23) ** 2)
    for i, at in enumerate((.063, .135, .242, .32, .368, .585, .693, .83, .914, 1.08)):
        amp = [.24, .31, .5, 1, .54, .48, .32, .22, .18, .13][i]
        duration = rng.uniform(.019, .055)
        stamp(y, at, grain(rng, .27, 80, rng.uniform(280, 510), .003, duration), 1.3 * amp)
        stamp(y, at + .004, grain(rng, .23, 400, rng.uniform(1400, 4100), .001, duration * .70), .62 * amp)
        for _ in range(10):
            stamp(y, at + rng.uniform(.003, .085), grain(rng, .035, 1100, 8700, .0003, .005), .16 * amp)
    stamp(y, .51, hemp(rng, .86), .086)
    return y


def bubble(rng, frequency):
    """水泡体积快速变化引起的短促上扫及衰减。"""
    t = timebase(.054)
    tau = np.clip(13 / frequency, .0018, .010)
    phase = TAU * frequency * t * (1 + rng.uniform(.04, .12) * (1 - np.exp(-220 * t)))
    return np.sin(phase) * transient(t, .00022, tau)


def sea(rng):
    secs = 20
    t = timebase(secs)
    roll = noise(rng, secs, 44, 240, .44)
    surge = .52 + .25 * np.tanh(drift(rng, secs, [3, 4, 6, 8]))
    surface = np.zeros((len(t), 2))
    for side in range(2):
        surface[:, side] = roll * surge * .65
        surface[:, side] += noise(rng, secs, 125, 1170, .43) * (.33 + .39 * surge)
        surface[:, side] += noise(rng, secs, 650, 5800, .6) * (.12 + .22 * surge)

    for i in range(6):
        crest = i * secs / 6 + rng.uniform(-1.1, .95)
        pan = rng.uniform(-.53, .53)
        amp = rng.uniform(.67, 1.14)
        for side in range(2):
            x = timebase(5)
            rise = .7 + rng.uniform(-.13, .15)
            env = np.exp(-((x - rise) / np.where(x < rise, .32, 1.13)) ** 2)
            curl = noise(rng, 5, 70, 780, .64) * env
            curl += .83 * noise(rng, 5, 270, 4300, .55) * np.roll(env, count(.13))
            foam = np.exp(-((x - 1.52) / .87) ** 2) * noise(rng, 5, 780, 8200, .7)
            mixture = (curl + foam * .51) * (1 - np.exp(-7 * x))
            stamp(surface, crest + side * .08, mixture, amp * np.sqrt(1 + (-1 if side == 0 else 1) * pan)
                  / np.sqrt(2), -1 if side == 0 else 1)
        for _ in range(140):
            at = crest + rng.uniform(.39, 2.5)
            stamp(surface, at, bubble(rng, rng.uniform(285, 2500)), rng.uniform(.13, .62), rng.uniform(-.92, .92))
    # 近舷的几阵小水花，远比整条浪峰短。
    for _ in range(28):
        at = rng.uniform(0, secs)
        pan = rng.uniform(-.9, .9)
        stamp(surface, at, grain(rng, .56, 150, 1780, .024, .082), .68, pan)
        stamp(surface, at + .03, grain(rng, .69, 780, 5100, .01, .136), .39, pan)
        for _ in range(13):
            stamp(surface, at + rng.uniform(.01, .3), bubble(rng, rng.uniform(310, 1420)), .74, pan)
    return surface


def wind(rng):
    secs = 18
    t = timebase(secs)
    gust = .67 + .29 * np.tanh(.72 * drift(rng, secs, [1, 2, 4, 7, 11]))
    common = noise(rng, secs, 48, 236, .7)
    whiff = .41 * np.tanh(drift(rng, secs, [3, 5, 8, 17, 19]))
    surface = np.zeros((len(t), 2))
    for ear in range(2):
        eddy = .12 * np.tanh(drift(rng, secs, [4, 6, 11, 17, 24]))
        env = np.roll(gust, count(.16 * ear))
        y = .38 * common + .75 * noise(rng, secs, 140, 805, .54)
        y += .5 * noise(rng, secs, 550, 3320, .84) * (1 + whiff)
        # 桅杆与索具周围的涡流呈宽峰分布，不使用周期振荡器模拟风。
        y += .44 * noise(rng, secs, 365, 398, .26) * (.36 + eddy + env)
        y += .21 * noise(rng, secs, 1740, 6740, .46) * (1 + eddy)
        # 缆索背风侧形成连续的窄带风啸，阵风改变中心频率，避免稳定的单音。
        carrier = np.cumsum(510 + 216 * env + 90 * whiff + 32 * eddy) * TAU / RATE
        carrier -= np.linspace(0, carrier[-1] % TAU, len(carrier))
        airy = noise(rng, secs, 2, 33) * np.sin(carrier) + noise(rng, secs, 2, 33) * np.cos(carrier)
        y += .24 * airy * np.clip((env - .64) * 4, 0, 1)
        surface[:, ear] = y * ((.7 + eddy) * env + .17)
    return surface


def rain(rng):
    secs = 15
    env = .82 + .15 * np.tanh(.8 * drift(rng, secs, [1, 3, 4]))
    surface = np.zeros((len(env), 2))
    for ear in range(2):
        y = .32 * noise(rng, secs, 880, 11100, .38)
        y += .25 * noise(rng, secs, 195, 850, .12)
        y += .19 * noise(rng, secs, 2300, 9800, .05)
        surface[:, ear] = y
    # 大小雨滴分层触发，空心木板、帆布与舷侧水面的衰减和响度不同。
    drops = []
    for i in range(44):
        base = rng.uniform(670, 3280)
        y = grain(rng, .048, 840, 12300, .00015, rng.uniform(.0013, .0037))
        y += .92 * grain(rng, .048, base * .53, base, .00012, .0062)
        if i % 4 == 0:
            y += .9 * grain(rng, .048, 163, 791, .0004, .009)
        drops.append(y)
    for _ in range(3850):
        pos = rng.uniform(0, secs)
        amp = .14 + .56 * rng.uniform() ** 3.3
        pan = rng.uniform(-.97, .97)
        stamp(surface, pos, drops[rng.integers(len(drops))], amp, pan)
        if rng.uniform() < .012:
            stamp(surface, pos + .009, bubble(rng, rng.uniform(550, 3630)), amp * .88, pan)
    return surface * env[:, None]


def friction(rng, seconds, rate, low):
    """应力积累、局部滑脱、再黏住。滑脱脉冲激励短时共振而非直接播放纯音。"""
    t = timebase(seconds)
    n = len(t)
    z = t / seconds
    irregular = np.tanh(noise(rng, seconds, 7, 34))
    speed = .74 + .40 * z + .26 * irregular
    phase = np.cumsum(speed * rate / RATE)
    ticks = np.where(np.diff(np.floor(phase)) > 0)[0]
    # 木纤维断续滑脱，轻微不等距以打破发动机式的等频脉冲。
    ticks = np.clip(ticks + rng.integers(-int(.29 * RATE / rate), int(.29 * RATE / rate), len(ticks)), 0, n - 1)
    impulses = np.zeros(n)
    impulses[ticks] = rng.uniform(.35, 1.12, size=len(ticks))
    length = timebase(.046)
    response = np.zeros(n)
    for f in (low, low * 1.67, low * 2.78, low * 5.3):
        response[:len(length)] += (low / f) ** .64 * np.sin(TAU * f * length) * np.exp(-202 * length)
    signal = unit(np.fft.irfft(np.fft.rfft(response) * np.fft.rfft(impulses), n=n))
    envelope = np.sin(np.pi * z) ** .94 * np.clip(.68 + .69 * irregular, .04, 1.15)
    return envelope * (signal + .28 * noise(rng, seconds, 300, 2650, .45))


def creak(rng):
    y = np.zeros(count(2.2))
    stamp(y, .014, friction(rng, .41, 39, 241), .29)
    stamp(y, .19, friction(rng, .86, 115, 539), .53)
    stamp(y, .31, friction(rng, .64, 74, 324), .42)
    stamp(y, .84, grain(rng, .52, 52, 411, .023, .091), .39)
    stamp(y, 1.08, friction(rng, .51, 63, 410), .37)
    stamp(y, 1.33, friction(rng, .62, 56, 181), .38)
    stamp(y, 1.75, wood(rng, .26, 1.13))
    for at in (.16, .33, .61, 1.24, 1.43, 1.76):
        stamp(y, at, grain(rng, .135, 460, 2130, .0005, .02), rng.uniform(.09, .37))
    # 木榫受挤时只在部分行程出现短促的高频啸声，叠加随机的细微滑动。
    for at, secs, hz in ((.36, .31, 737), (.72, .16, 711), (1.33, .20, 622)):
        t = timebase(secs)
        z = t / secs
        drift_hz = .044 * noise(rng, secs, 17, 67)
        phase = TAU * np.cumsum(hz * (1 - .19 * z + drift_hz)) / RATE
        squeak = (.78 * np.sin(phase) + .13 * np.sin(phase * 2.2)) * np.sin(np.pi * z) ** .86
        stamp(y, at, squeak, .46)
    return y


def hemp(rng, seconds):
    t = timebase(seconds)
    phase = .52 + .42 * np.tanh(noise(rng, seconds, 11, 42))
    rub = noise(rng, seconds, 715, 4420, .62) * (.29 + .7 * phase)
    rub += .34 * noise(rng, seconds, 265, 970, .25)
    rub *= np.sin(np.pi * t / seconds) ** 1.21
    rub += .34 * friction(rng, seconds, 64, 533)
    return rub


def rope(rng):
    y = np.zeros(count(1.47))
    stamp(y, .02, hemp(rng, .59))
    stamp(y, .43, wood(rng, .32, .74))
    stamp(y, .61, hemp(rng, .66), .95)
    stamp(y, 1.08, friction(rng, .28, 129, 330), .47)
    return y


def dock_far(rng):
    """远处的阵发敲击、船靠护舷、缆绳吃力与柱脚水泡。近景音效独立混音。"""
    secs = 22
    y = np.empty((count(secs), 2))
    for ear in range(2):
        y[:, ear] = .075 * noise(rng, secs, 108, 1120, .63)
        y[:, ear] += .039 * noise(rng, secs, 700, 3900, .57)
    for center in (.73, 6.39, 17.25):
        pan = rng.uniform(-.8, .8)
        at = center
        for _ in range(rng.integers(2, 6)):
            hit = wood(rng, .41, rng.uniform(.69, 1.2))
            stamp(y, at, hit, rng.uniform(.6, .93), pan)
            stamp(y, at + .102, hit, .11, -.5 * pan)
            at += rng.uniform(.24, .59)
    for at in (2.42, 10.8, 15.72, 21.14):
        pan = rng.uniform(-.92, .92)
        stamp(y, at, creak(rng), rng.uniform(.082, .16), pan)
        stamp(y, at + 1.02, wood(rng, .17, 1.42), 1, pan)
    for _ in range(36):
        at = rng.uniform(0, secs)
        pan = rng.uniform(-.9, .9)
        stamp(y, at, grain(rng, .61, 114, 2250, .036, .108), .19, pan)
        for _ in range(9):
            stamp(y, at + rng.uniform(0, .44), bubble(rng, rng.uniform(210, 1290)), .071, pan)
    return y


def iron_impact(rng):
    t = timebase(.66)
    y = grain(rng, .66, 180, 4600, .0007, .018)
    for freq, decay, amp in ((301, .062, .68), (739, .096, .63), (1730, .064, .39), (3031, .04, .37)):
        y += amp * np.sin(TAU * (freq * rng.uniform(.934, 1.082)) * t) * transient(t, .0006, decay)
    return y


def splash(rng):
    y = np.zeros(count(1.68))
    stamp(y, .005, grain(rng, .87, 52, 286, .003, .097), 1.42)
    stamp(y, .016, grain(rng, 1.42, 211, 1400, .036, .212), 1.05)
    stamp(y, .046, grain(rng, 1.55, 700, 7270, .04, .25), .93)
    for _ in range(256):
        at = rng.uniform(.05, 1.47)
        stamp(y, at, bubble(rng, rng.uniform(160, 2850)), rng.uniform(.1, .94) * np.exp(-1.91 * at))
    return y


def drop_anchor(rng):
    y = np.zeros(count(2.68))
    stamp(y, .01, wood(rng, .84, 1.32))
    stamp(y, .015, iron_impact(rng), .57)
    stamp(y, .105, hemp(rng, .61), .39)
    stamp(y, .61, splash(rng), .99)
    stamp(y, .89, hemp(rng, 1.19), .32)
    stamp(y, 1.95, wood(rng, .34, 1.16))
    return y


def weigh_anchor(rng):
    y = np.zeros(count(3.12))
    for at, length, gain in ((.016, .58, .78), (.64, .92, .91), (1.54, .55, .96)):
        stamp(y, at, hemp(rng, length), gain * .68)
        stamp(y, at + .32 * length, friction(rng, .49, rng.uniform(53, 89), rng.uniform(256, 438)), .32)
        stamp(y, at + .81 * length, wood(rng, .25, 1.04))
    stamp(y, 1.63, splash(rng), .61)
    stamp(y, 2.35, wood(rng, .79, 1.38))
    stamp(y, 2.37, iron_impact(rng), .49)
    stamp(y, 2.47, iron_impact(rng), .18)
    return y


def click(rng):
    y = np.zeros(count(.135))
    stamp(y, .005, wood(rng, .48, .54))
    stamp(y, .024, grain(rng, .061, 740, 3700, .00045, .008), .37)
    return y


def thunder(rng):
    y = np.zeros(count(6.4))
    # 不同距离的声源抵达时间不同。后段高频消散，保留较远的低频滚动。
    for at, scale, amp in ((.047, 1, 1), (.094, 1.1, .77), (.23, 1.31, .65),
                           (.62, 1.5, .46), (.93, 1.8, .37), (1.59, 2, .24), (2.18, 2.6, .19),
                           (2.57, 3.2, .18), (3.46, 4, .13), (4.38, 5.3, .08)):
        head = grain(rng, 1.46, 76, 1720 / scale, .003 * scale, .108 * scale)
        low = grain(rng, 2.2, 33, 144, .021 * scale, .43 * scale)
        # 远雷的衰减较长，截断各次反射前单独淡出，避免尾段跳变。
        head[-count(.12):] *= np.linspace(1, 0, count(.12))
        low[-count(.3):] *= np.linspace(1, 0, count(.3))
        stamp(y, at, head, amp)
        stamp(y, at + .013, low, 1.2 * amp)
    t = timebase(6.4)
    roll = noise(rng, 6.4, 36, 168, .45) * np.exp(-.57 * t)
    y += .44 * roll * (1 - np.exp(-5 * t)) * (1 + .34 * np.tanh(noise(rng, 6.4, 1, 5)))
    return y


def finish(samples, peak_db, rms_db=None):
    """保持单次动作的动态余量。环境按平均电平匹配，再对峰值做保守上限。"""
    y = samples.copy()
    if y.ndim == 1:
        env = np.ones_like(y)
        env[:count(.002)] = np.linspace(0, 1, count(.002))
        env[-count(.035):] = np.linspace(1, 0, count(.035))
        y *= env
        y -= env * (np.sum(y) / np.sum(env))
    else:
        y -= np.mean(y, axis=0)
    gain = 10 ** (peak_db / 20) / np.max(np.abs(y))
    if rms_db is not None:
        gain = min(gain, 10 ** (rms_db / 20) / rms(y))
    return np.rint(y * gain * 32767).astype('<i2')


def write(path, samples, rate=RATE):
    with wave.open(str(path), "wb") as target:
        target.setnchannels(1 if samples.ndim == 1 else samples.shape[1])
        target.setframerate(rate)
        target.setsampwidth(2)
        target.writeframes(samples.tobytes())


def render(folder):
    folder.mkdir(parents=True, exist_ok=False)
    for name, builder, peak, average, seed in [
        ("sea_wash_loop", sea, -9, -28, 7001),
        ("wind_rigging_loop", wind, -11, -32, 7002),
        ("rain_deck_loop", rain, -9, -26, 7003),
        ("harbor_loop", dock_far, -10, -33, 7004),
        ("sail_snap", sail, -9, None, 7101),
        ("rope_pull", rope, -14, None, 7105),
        ("hull_creak", creak, -13, None, 7106),
        ("anchor_drop", drop_anchor, -6, None, 7107),
        ("anchor_weigh", weigh_anchor, -8, None, 7108),
        ("ui_click", click, -16, None, 7109),
        ("thunder", thunder, -5.5, None, 7110),
        *[(f"step_plank_{i+1:02}", lambda rng, n=i: step(rng, n), -11, None, 7102+i) for i in range(3)]
    ]:
        y = finish(builder(np.random.default_rng(seed)), peak, average)
        write(folder / (name + ".wav"), y)
        print(name, len(y) / RATE, "s", flush=True)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--output", type=Path, required=True)
    render(parser.parse_args().output)
