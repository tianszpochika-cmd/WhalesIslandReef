"""A06-05 原始 PCM 的结构、波形和循环接点回归。可选 --plot 需要 matplotlib。"""
import argparse
import csv
import hashlib
from pathlib import Path
import wave

import numpy as np


LENGTHS = {
    "sea_wash_loop": 20, "wind_rigging_loop": 18, "rain_deck_loop": 15, "harbor_loop": 22,
    "sail_snap": 1.38, "rope_pull": 1.47, "hull_creak": 2.2,
    "step_plank_01": .5, "step_plank_02": .5, "step_plank_03": .5,
    "anchor_drop": 2.68, "anchor_weigh": 3.12, "ui_click": .135, "thunder": 6.4,
}


def amplitude(x):
    return np.sqrt(np.mean(x * x, axis=0))


def db(x):
    return 20 * np.log10(np.maximum(x, 1e-12))


def inspect(path):
    name = path.stem
    loop = name.endswith("_loop")
    channels = 2 if loop else 1
    frames = int(round(48000 * LENGTHS[name]))
    with wave.open(str(path), "rb") as f:
        if (f.getframerate(), f.getsampwidth(), f.getcomptype(), f.getnchannels(), f.getnframes()) != (
                48000, 2, "NONE", channels, frames):
            raise ValueError(f"Incorrect format or duration in {name}")
        data = np.frombuffer(f.readframes(frames), dtype="<i2").reshape(frames, channels) / 32768
    peak = db(np.max(np.abs(data)))
    rms = db(amplitude(data.reshape(-1)))
    dc = np.max(np.abs(data.mean(axis=0)))
    if peak > -5 or rms < -45 or dc > 1e-5:
        raise ValueError(f"Peak/RMS/DC outside range in {name}: {peak}, {rms}, {dc}")
    row = dict(clip=name, seconds=LENGTHS[name], channels=channels, frames=frames,
               peak_dbfs=round(peak, 3), rms_dbfs=round(rms, 3), abs_dc_max=f"{dc:.9f}",
               seam_sigma="", seam_db_delta="", stereo_r="",
               sha256=hashlib.sha256(path.read_bytes()).hexdigest())
    if loop:
        # 周期噪声的首尾相邻样本不必相等。分别对照正常差分及前后 50 ms 的能量。
        jumps = np.abs(data[0] - data[-1]) / np.maximum(1e-12, amplitude(np.diff(data, axis=0)))
        delta = np.abs(db(amplitude(data[-2400:])) - db(amplitude(data[:2400])))
        corr = np.corrcoef(data.T)[0, 1]
        if (np.max(jumps) > 4 or np.max(delta) > 3 or not -.3 < corr < .98
                or np.any(amplitude(data) < .001)):
            raise ValueError(f"Bad seam or channel in {name}: {jumps}, {delta}, {corr}")
        row.update(seam_sigma=round(max(jumps), 3), seam_db_delta=round(max(delta), 3), stereo_r=round(corr, 3))
    elif np.any(data[[0, -1]]):
        raise ValueError(f"Nonzero endpoint in {name}")
    # 只保留画图所需的分箱极值，短冲击不能被降采样抹掉。
    edges = np.linspace(0, len(data), 920, endpoint=False, dtype=int)
    envelope = np.maximum.reduceat(np.abs(data), edges, axis=0)
    return row, envelope


def plot(reports, destination):
    import matplotlib
    matplotlib.use("Agg")
    from matplotlib import pyplot as plt
    from matplotlib.ticker import MaxNLocator

    fig, slots = plt.subplots(7, 2, figsize=(17, 12.8), dpi=125)
    fig.patch.set_facecolor("#fcfaf5")
    fig.subplots_adjust(left=.052, right=.977, bottom=.045, top=.895, hspace=.96, wspace=.115)
    fig.text(.052, .957, "鲸骨航线   /   港口与首航音效", font="Microsoft YaHei", size=22, color="#16333e")
    fig.text(.052, .922, "48 kHz PCM16    ·    横轴为秒，纵轴为绝对峰值，所有轨道共用 0–0.55 标尺。立体声左声道为蓝色，右声道为赭色。",
             font="Microsoft YaHei", size=12, color="#45565d")
    for ax, (row, envelope) in zip(slots.flat, reports):
        length = row["seconds"]
        t = np.linspace(0, length, len(envelope), endpoint=False)
        ax.set_facecolor("#f3f0e8")
        for ch, color in enumerate(("#147487", "#bf6924")[:row["channels"]]):
            ax.fill_between(t, 0, envelope[:, ch], color=color, linewidth=.3,
                            alpha=.71 if row["channels"] == 2 else .86)
        ax.set_xlim(0, length)
        ax.set_ylim(0, .55)
        ax.set_yticks([0, .25, .5])
        ax.xaxis.set_major_locator(MaxNLocator(6))
        ax.tick_params(length=1, labelsize=8, colors="#55666a")
        ax.set_title(row["clip"], loc="left", weight="bold", size=11, color="#16333e")
        ax.set_title(f"{length:g} s    ·    Peak {row['peak_dbfs']:.1f}    ·    RMS {row['rms_dbfs']:.1f} dBFS",
                     loc="right", size=9.6, color="#45565d")
        for spine in ax.spines.values():
            spine.set_visible(False)
    fig.savefig(destination)
    plt.close(fig)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("folder", type=Path)
    parser.add_argument("--csv", type=Path)
    parser.add_argument("--plot", type=Path)
    args = parser.parse_args()
    reports = [inspect(args.folder / (name + ".wav")) for name in LENGTHS]
    if len({r["sha256"] for r, _ in reports}) != len(reports):
        raise ValueError("Duplicate clips")
    if args.csv:
        with args.csv.open("x", newline="", encoding="utf-8") as stream:
            writer = csv.DictWriter(stream, fieldnames=reports[0][0].keys())
            writer.writeheader()
            writer.writerows(row for row, _ in reports)
    if args.plot:
        if args.plot.exists():
            raise FileExistsError(args.plot)
        plot(reports, args.plot)
    print(f"PASS {len(reports)} clips / {sum(LENGTHS.values()):.3f} seconds")


if __name__ == "__main__":
    main()
