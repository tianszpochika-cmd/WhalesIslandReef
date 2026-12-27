"""A04-07.1 自制港口材质。依赖 Python 3.10、NumPy 1.24、OpenCV 4.10。

python tools/asset-pipeline/harbor_surfaces.py --output <新目录>
U 沿木纹，木板每圈 2.4 m、帆布每圈 1.2 m。底色为 sRGB，切线空间法线为线性 +Y。
两张底色均不含光照或投影。所有细节源自周期坐标与固定种子的随机场。
"""
import argparse
from pathlib import Path

import cv2
import numpy as np


SIZE = 2048
TAU = np.float32(2 * np.pi)


def field(rng, u, v, cols, rows):
    """以环绕寻址采样同一噪声格，边界两侧共享控制点及导数。"""
    grid = rng.standard_normal((rows, cols), dtype=np.float32)
    x, y = np.broadcast_arrays(u * cols, v * rows)
    return cv2.remap(grid, x.astype(np.float32), y.astype(np.float32),
                     cv2.INTER_CUBIC, borderMode=cv2.BORDER_WRAP)


def blend(x):
    x = np.clip(x, 0, 1)
    return x * x * (3 - 2 * x)


def wrapped(x):
    return (x + .5) % 1 - .5


def normal(height, tile_mm):
    """毫米高度场转换为切线空间法线。PNG 从上往下存放，V 方向与行号相反。"""
    step = 2 * tile_mm / SIZE
    dx = (np.roll(height, 1, axis=1) - np.roll(height, -1, axis=1)) / step
    dy = (np.roll(height, -1, axis=0) - np.roll(height, 1, axis=0)) / step
    inv = 1 / np.sqrt(1 + dx * dx + dy * dy)
    return 127.5 + 127.5 * np.stack([dx * inv, dy * inv, inv], axis=2)


def board(rng, rows, joint):
    """每块板有独立年轮、木髓偏心和几处节疤，端缝落在下方三根横梁之一。"""
    x = np.arange(SIZE, dtype=np.float32)[None, :]
    y = np.arange(rows, dtype=np.float32)[:, None]
    u, v = x / SIZE, y / SIZE
    local = (u - joint) % 1
    end = wrapped(u - joint) * SIZE
    fine = field(rng, u, v, 530, 1580)
    grain = field(rng, u, v, 84, 780)
    rough = field(rng, u, v, 150, 168)
    haze = field(rng, u, v, 13, 27)
    # 纹理在端缝处自然换相，避免接缝两端年轮连成同一棵树。
    t = local + rng.uniform(-.6, .6)
    fibre = y + 7 * field(rng, u, v, 5, 7) + 1.3 * field(rng, u, v, 25, 17)
    fibre += (local - .5) * rng.uniform(-60, 60) + .33 * rough
    knot_shade = np.zeros_like(fibre)
    knot_depth = np.zeros_like(fibre)
    for _ in range(int(rng.integers(1, 5))):
        radius = rng.uniform(6, 19)
        cx = rng.uniform(.06, .94)
        cy = rng.uniform(rows * .12, rows * .88)
        dx = wrapped(local - cx) * SIZE / rng.uniform(1.2, 1.9)
        dy = y - cy + .58 * rough + dx * rng.uniform(-.25, .25)
        # 树枝截面带偏心与裂隙，避免节疤出现完全同心的圆环。
        d = np.hypot(dx + 1.3 * rough, dy + 1.6 * haze) / radius
        # 纤维绕过节疤，并在远端逐渐回到周围木纹。
        fibre -= 1.55 * dy * np.exp(-((dx / (5 * radius)) ** 2 + (dy / (2 * radius)) ** 2))
        core = blend((1.08 - d) * 3)
        rim = np.exp(-((d - 1.07) / .125) ** 2)
        ring = np.sin(1.38 * radius * d + .9 * rough + .63 * grain) * np.exp(-.47 * d * d)
        split = blend(1.6 - np.abs(dy + .7 * rough + 1.6 * haze) - .5 * d)
        knot_shade += 38 * core + 23 * rim + 14 * ring + 42 * split
        knot_depth -= .45 * core + .33 * rim + .15 * ring + .35 * split

    # 对圆柱年轮作偏心纵切。变化的切深形成火焰形年轮，细纤维按相同偏移扭曲。
    depth = rng.uniform(35, 120) + 33 * np.sin(TAU * (t * rng.uniform(.6, 1.8)))
    radial = np.hypot(fibre - rng.uniform(-rows, rows * 2), depth)
    phase = radial / rng.uniform(6.7, 13.4) + .13 * field(rng, u, v, 12, 30)
    lines = (.5 + .5 * np.sin(TAU * phase)) ** 5
    bands = field(rng, u, fibre / SIZE, 7, 183)
    streak = field(rng, u, fibre / SIZE, 29, 575)
    pores = blend((-grain - .88 + .28 * streak) * 1.7)
    scuff = blend(.8 * field(rng, u, v, 7, 14) + .2 * rough - .5)
    silver = blend(.55 * haze + .28 * streak + .27 * fine - .26)
    shade = 8 * bands + 6 * streak + 4.5 * grain + 4 * fine + 3 * rough + 4 * haze
    shade -= (12 + 4 * haze) * lines + 19 * pores + knot_shade
    height = .11 * bands + .105 * streak + .068 * grain + .03 * fine + .07 * rough
    height += knot_depth - .18 * lines - .17 * pores - .23 * scuff

    # 沿纤维的间断风裂，在板端更常见。
    for i in range(8):
        center = joint if i < 3 else rng.random()
        length = rng.uniform(45, 188)
        dx = wrapped(u - center) * SIZE
        distance = fibre - rng.uniform(6, rows - 6) + rng.uniform(-.04, .04) * dx
        crack = blend(1.6 - np.abs(distance) + .36 * streak - (dx / length) ** 2)
        shade -= 43 * crack
        height -= .61 * crack

    # 板侧与端面损伤略有变化，内侧斜面在法线中表现真实落差。
    side = np.minimum(y + .5, rows - y - .5) - .76 * rough - .22 * fine
    dist = np.minimum(side, np.abs(end + 1.8 * haze + .65 * rough))
    gap = blend((4.1 - dist) / 2.6)
    bevel = blend((9 - dist) / 8)
    wear = blend((20 - dist) / 20)
    shade += 12 * (wear - bevel) - 17 * bevel
    height -= 2.3 * bevel + 1.9 * gap
    # 锻钉轻微偏位，端部双钉。氧化圈、下陷木缘和钉帽分别着色。
    rust = np.zeros_like(fibre)
    iron = np.zeros_like(fibre)
    for support in range(3):
        for offset in ([-31, 31] if support == 0 else [0]):
            for cy in (.19, .81):
                if support != 0 and rng.random() < .18:
                    continue
                cx = joint + support / 3 + (offset + rng.uniform(-8, 8)) / SIZE
                dx = wrapped(u - cx) * SIZE
                dy = y - (cy * rows + rng.uniform(-8, 8))
                r = np.hypot(dx, dy) + .51 * fine + .3 * rough
                size = rng.uniform(5.1, 7.8)
                cap = blend(size + .5 - r)
                ring = np.exp(-((r - size) / 1.35) ** 2)
                rust += blend(1 - np.hypot(dx * .8, dy) / (size * 3) + .11 * fine)
                iron += cap
                height += .48 * cap - .47 * ring - .21 * np.exp(-.009 * r * r)
                shade -= 43 * ring

    tone = np.array([157, 106, 75], dtype=np.float32)
    tone += rng.uniform(-16, 15) + np.array([1, 0, -1]) * rng.uniform(-6, 6)
    rgb = tone + shade[:, :, None] * np.array([1.04, .91, .77], dtype=np.float32)
    rgb += scuff[:, :, None] * [12, 17, 19] + silver[:, :, None] * [10, 14, 19]
    rgb -= rust[:, :, None] * [12, 25, 26]
    rgb = rgb * (1 - iron[:, :, None]) + iron[:, :, None] * (
        np.array([62, 51, 41], dtype=np.float32) + (11 * fine + 5 * grain)[:, :, None])
    rgb = rgb * (1 - gap[:, :, None]) + gap[:, :, None] * (
        np.array([42, 27, 21], dtype=np.float32) + (3 * rough + 4 * fine)[:, :, None])
    return rgb, height


def planks():
    rng = np.random.default_rng(1675)
    rgb = np.empty((SIZE, SIZE, 3), dtype=np.float32)
    height = np.empty((SIZE, SIZE), dtype=np.float32)
    widths = rng.uniform(.9, 1.1, 10)
    edges = np.rint(np.cumsum(widths) / widths.sum() * SIZE).astype(int)
    start = 0
    for end, joint in zip(edges, [1, 0, 2, 0, 1, 2, 1, 2, 0, 2]):
        location = .065 + joint / 3 + rng.uniform(-.004, .004)
        rgb[start:end], height[start:end] = board(rng, end - start, location)
        start = end
    # 只做小幅横向弯曲，缝两侧取同一条边界。两轴环绕使相邻 UV 周期无断点。
    y, x = np.indices((SIZE, SIZE), dtype=np.float32)
    u, v = x / SIZE, y / SIZE
    offset = 1.22 * field(rng, u, v, 6, 8) + .4 * field(rng, u, v, 38, 22)
    def warp(data):
        return cv2.remap(data, x, y + offset, cv2.INTER_CUBIC, borderMode=cv2.BORDER_WRAP)
    return warp(rgb), normal(warp(height), 2400)


def canvas():
    rng = np.random.default_rng(1692)
    y, x = np.indices((SIZE, SIZE), dtype=np.float32)
    u, v = x / SIZE, y / SIZE
    cloud = field(rng, u, v, 4, 6)
    wear = field(rng, u, v, 12, 29)
    fibres = field(rng, u, v, 1500, 1690)
    dirt = field(rng, u, v, 135, 190)
    warp_slub = field(rng, u, v, 710, 38)
    weft_slub = field(rng, u, v, 42, 660)
    # 经、纬线各为偶数根，跨边界依旧一上一下交错。缓慢漂移和纱结打破机械重复。
    a = u * 478 + .51 * field(rng, u, v, 9, 16) + .13 * field(rng, u, v, 43, 56) + .03 * warp_slub
    b = v * 422 + .61 * field(rng, u, v, 15, 10) + .14 * field(rng, u, v, 39, 43) + .03 * weft_slub
    warp = (.5 + .5 * np.cos(TAU * a)) ** .53
    weft = (.5 + .5 * np.cos(TAU * b)) ** .53
    top = .5 + .5 * np.cos(.5 * TAU * a) * np.cos(.5 * TAU * b)
    weave = warp * top + weft * (1 - top)
    slub = warp_slub * top + weft_slub * (1 - top)
    patches = blend(.75 * cloud + .36 * wear + .25 * dirt - .63)
    specks = blend(.72 * fibres + .49 * dirt + .33 * slub - 1.4)
    shade = 3.8 * cloud + 4.8 * wear + 2.3 * dirt + 2.8 * fibres + 3.6 * slub
    shade += 23 * (weave - .7) - 18 * specks
    rgb = np.array([233, 216, 181], dtype=np.float32) + shade[:, :, None]
    rgb -= patches[:, :, None] * [12, 17, 21]
    height = .19 * weave + .017 * fibres + .021 * slub + .022 * dirt
    height += .28 * field(rng, u, v, 8, 27) + .09 * field(rng, u, v, 34, 12)
    return rgb, normal(height, 1200)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--output", type=Path, required=True)
    args = parser.parse_args()
    args.output.mkdir(parents=True, exist_ok=True)
    paths = [args.output / (name + "_" + channel + ".png")
             for name in ("dock_planks", "sail_canvas") for channel in ("albedo", "normal")]
    if any(path.exists() for path in paths):
        parser.error("目标文件已存在，请使用新目录。")
    for generator, targets in [(planks, paths[:2]), (canvas, paths[2:])]:
        for values, path in zip(generator(), targets):
            if not np.isfinite(values).all():
                raise ValueError("非有限数值 " + path.name)
            image = np.clip(np.rint(values), 0, 255).astype(np.uint8)
            ok, encoded = cv2.imencode(".png", image[:, :, ::-1])
            if not ok:
                raise OSError(path.name)
            with path.open("xb") as stream:
                stream.write(encoded)
            print(path.name, "RGB mean", np.round(image.mean(axis=(0, 1)), 2))


if __name__ == "__main__":
    main()
