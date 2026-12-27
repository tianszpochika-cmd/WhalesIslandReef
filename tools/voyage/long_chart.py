"""把 A05-10 的实际 CSV 投影到港口 XZ 平面，以米为单位。"""

import argparse
import csv
import math
from pathlib import Path


def chart(source):
    with source.open(encoding="utf-8-sig") as stream:
        rows = list(csv.DictReader(stream))
    point = lambda r: (float(r["x"]), float(r["z"]))
    x = lambda east: 455 + 21 * east
    y = lambda north: 512 - 21 * north
    markers = {}
    for row in rows:
        markers.setdefault(row["phase"], row)
    end = markers["home-anchor"]
    start = markers["pier"]
    distance = sum(math.dist(point(a), point(b)) for a, b in zip(rows, rows[1:]))
    gap = math.dist(point(end), point(start))
    output = [
        '<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 1080 630" width="1080" height="630">',
        '<rect width="1080" height="630" fill="#f4f8f6"/>',
        '<g font-family="Microsoft YaHei, Noto Sans CJK SC, sans-serif" fill="#143b43">',
        '<text x="55" y="47" font-size="28" font-weight="bold">鲸骨航线　首航实测</text>',
        f'<text x="1025" y="45" text-anchor="end" font-size="17">采样航迹 {distance:.1f} m　/　靠泊误差 {gap:.3f} m</text>',
        '<rect x="55" y="80" width="970" height="480" rx="7" fill="#e1efef"/>',
        '<g stroke="#c6dfdf" fill="none" stroke-width="1">'
    ]
    for east in range(-15, 26, 5):
        output.append(f'<path d="M {x(east)} 80 V 560"/>')
    for north in range(0, 21, 5):
        output.append(f'<path d="M55 {y(north)} H1025"/>')
    output += [
        '</g>',
        f'<rect x="{x(-13)}" y="{y(1.4)}" width="{26*21}" height="{3.4*21}" fill="#c5aa84"/>',
        f'<text x="{x(0)}" y="{y(-.5)}" text-anchor="middle" font-size="17">栈桥</text>',
        '<text x="78" y="113" font-size="16">↑ 北</text>',
        '<path d="M887 525 v-6 h105 v6" stroke="#31535a" fill="none" stroke-width="2"/>',
        '<text x="939" y="545" text-anchor="middle" font-size="15">5 m</text>',
    ]
    split = rows.index(markers["reefed"])
    for part, color in [(rows[:split+1], "#096d7c"), (rows[split:], "#b85127")]:
        points = " ".join(f"{x(a):.2f},{y(b):.2f}" for a, b in map(point, part))
        output.append(f'<polyline points="{points}" stroke="{color}" stroke-width="5" fill="none"/>')
    for phase, color in (("depart", "#096d7c"), ("west", "#b85127"), ("home", "#b85127")):
        transit = [r for r in rows if r["phase"] == phase and float(r["speed"]) > .6]
        i = len(transit)//2
        a, b = point(transit[i])
        c, d = point(transit[i+1])
        angle = math.degrees(math.atan2(b-d, c-a))
        output.append(f'<path transform="translate({x(a):.2f},{y(b):.2f}) rotate({angle:.1f})"'
                      f' d="M-7 -8 L9 0 L-7 8 Z" fill="{color}"/>')
    for stage, label, dx, dy in [("pier", "离泊与返航", 0, -23), ("east-anchor", "东侧转向", 0, -20),
                                  ("west-anchor", "西侧转向", 0, -20), ("approach-anchor", "进港", 38, -18),
                                  ("beyond-pier", "越过栈桥", -61, -20), ("reefed", "收帆落锚", 47, 6)]:
        a, b = point(markers[stage])
        output.append(f'<circle cx="{x(a)}" cy="{y(b)}" r="6" fill="white" stroke="#143b43" stroke-width="3"/>')
        output.append(f'<text x="{x(a)+dx}" y="{y(b)+dy}" text-anchor="middle" font-size="18">{label}</text>')
    output += [
        '<path d="M55 596 h48" stroke="#096d7c" stroke-width="5"/>',
        '<text x="116" y="602" font-size="17">驾帆离港与制动</text>',
        '<path d="M321 596 h48" stroke="#b85127" stroke-width="5"/>',
        '<text x="382" y="602" font-size="17">划桨回港</text>',
        '<text x="1025" y="602" text-anchor="end" font-size="16">Unity Mono　·　船体根坐标　·　50 Hz 物理步</text>',
        '</g></svg>'
    ]
    return "\n".join(output) + "\n"


if __name__ == "__main__":
    cli = argparse.ArgumentParser(description=__doc__)
    cli.add_argument("source", type=Path)
    cli.add_argument("output", type=Path)
    args = cli.parse_args()
    if args.output.suffix.lower() != ".svg":
        raise ValueError("Choose an SVG output path")
    args.output.write_text(chart(args.source), encoding="utf-8")
