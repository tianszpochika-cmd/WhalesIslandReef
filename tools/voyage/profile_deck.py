"""A09-03 / 05。专用测试副本的舵位、对话与一次实际请求。仅支持 Windows NVIDIA 开发机。"""
import argparse
import csv
import ctypes
from contextlib import ExitStack
import hashlib
import json
import math
import os
from pathlib import Path
import shutil
import sqlite3
import statistics
import subprocess
import time

from gateway_session import gateway
from play_with_crew import child_environment, local_model
from run_crew import inspect
from run_player import GAME


def used_memory(pid=0):
    """Windows 物理内存占用及单个 Player 工作集，单位 MiB。"""
    machine = (ctypes.c_uint64 * 8)()
    machine[0] = ctypes.sizeof(machine)
    kernel = ctypes.WinDLL("kernel32", use_last_error=True)
    if not kernel.GlobalMemoryStatusEx(ctypes.byref(machine)):
        raise ctypes.WinError(ctypes.get_last_error())
    working = 0
    if pid:
        kernel.OpenProcess.restype = ctypes.c_void_p
        handle = ctypes.c_void_p(kernel.OpenProcess(0x1000 | 0x10, False, pid))
        if handle.value:
            try:
                data = (ctypes.c_uint64 * 9)()
                if ctypes.windll.psapi.GetProcessMemoryInfo(handle, ctypes.byref(data), ctypes.sizeof(data)):
                    working = data[2]
            finally:
                kernel.CloseHandle(handle)
    return (machine[1]-machine[2]) // 1048576, working // 1048576


def percent(values, q):
    if not values:
        return None
    if not all(math.isfinite(v) and v > 0 for v in values):
        raise ValueError("Invalid sample")
    return round(sorted(values)[math.ceil(q*len(values))-1], 3)


def summarize(path):
    with path.open(encoding="utf-8-sig", newline="") as stream:
        rows = list(csv.DictReader(stream))
    results = []
    for phase in ["deck", "dialogue", "reply"]:
        items = [r for r in rows if r["phase"] == phase]
        intervals = [float(r["interval_ms"]) for r in items]
        if (len(items) < 20 or sum(intervals) < 3999 or
                any(int(r["urp"]) != 1 for r in items)):
            raise ValueError("Window missing or camera did not render once per frame")
        slow = sorted(intervals, reverse=True)[:math.ceil(len(items)*.01)]
        stats = dict(phase=phase, frames=len(items), mean_ms=round(statistics.mean(intervals), 3),
                     p95=percent(intervals, .95), p99=percent(intervals, .99),
                     slowest_pct_fps=round(1000/statistics.mean(slow), 1),
                     gc0=int(items[-1]["gc0"])-int(items[0]["gc0"]),
                     heap_peak_mib=round(max(int(r["heap_bytes"]) for r in items)/1048576, 2))
        for label in ["cpu_ms", "gpu_ms"]:
            samples = [float(r[label]) for r in items if float(r[label]) > 0]
            stats[label+"_n"] = len(samples)
            stats[label+"_p95"] = percent(samples, .95)
        results.append(stats)
    return results


def run(options):
    folder, out = options.folder.resolve(strict=True), options.output.resolve()
    lab = folder / "lab"
    db = lab / "save.db"
    if (folder.name != "TestPlayer" or not (folder.parent / ".voyage-lab").is_file()
            or not (folder.parent / "game/Assets/DeckProfile.cs").is_file()
            or not (lab / "test.marker").is_file() or (lab / "legacy.db").exists()
            or out.is_relative_to(GAME.parent) or out.is_relative_to(folder)
            or any(lab.glob("timing.*"))):
        raise ValueError("Use a clean external profile test build and new output directory")
    if inspect(db) != dict(role="helmsman", events=1, turns=0, sail=0, anchored=True, helm=2, rudder=0):
        raise ValueError("Start with the isolated crew-start checkpoint")
    digest = hashlib.sha256(db.read_bytes()).digest()
    con = sqlite3.connect(db.as_uri()+"?mode=ro", uri=True)
    try:
        actor = con.execute("SELECT id FROM crew_agents").fetchone()[0]
    finally:
        con.close()
    out.mkdir(parents=True)
    env = dict(child_environment(), WIR_STAGE="timing", WIR_PROFILE_TIER=str(options.tier))
    log = out / "profile.log"
    resources = []
    with ExitStack() as stack:
        start_ram = used_memory()[0]
        if options.backend != "offline":
            stack.enter_context(local_model(options, out))
            path = stack.enter_context(gateway(options.node, options.server, options.backend, actor,
                                               out / "session", warmup=True))
            config = json.loads(path.read_text(encoding="utf-8"))
            env.update(WIR_SESSION_JWT=config["token"], WIR_GATEWAY_URL=config["url"],
                       WIR_GATEWAY_EXPIRES_AT_MS=str(config["expiresAt"]))
        with (out / "gpu.csv").open("xb") as gpu:
            smi = subprocess.Popen(["nvidia-smi", "-i", "0", "--query-gpu=memory.used,utilization.gpu",
                                    "--format=csv,noheader,nounits", "-lms", "250"],
                                   stdout=gpu, creationflags=subprocess.CREATE_NO_WINDOW)
            try:
                begin = time.monotonic()
                player = subprocess.Popen([folder / "WhalesIslandReef.exe", "-batchmode", "-force-d3d11",
                                           "-screen-fullscreen", "0", "-screen-width", str(options.width),
                                           "-screen-height", str(options.width*9//16), "-logFile", log],
                                          cwd=folder, env=env, creationflags=subprocess.CREATE_NO_WINDOW)
                try:
                    while player.poll() is None:
                        if time.monotonic() - begin > 105:
                            raise TimeoutError("Test player")
                        resources.append((round(time.monotonic()-begin, 3), *used_memory(player.pid)))
                        time.sleep(.25)
                finally:
                    if player.poll() is None:
                        player.terminate()
                    player.wait(timeout=10)
            finally:
                if smi.poll() is None:
                    smi.terminate()
                smi.wait(timeout=10)
        with (out / "ram.csv").open("w", encoding="utf-8", newline="") as f:
            csv.writer(f).writerows([("elapsed_s", "system_mib", "player_mib"), *resources])
        for file in lab.glob("timing.*"):
            shutil.move(str(file), out / file.name)
        content = log.read_text(encoding="utf-8", errors="replace")
        if digest != hashlib.sha256(db.read_bytes()).digest():
            raise ValueError("Profile modified checkpoint")
        if player.returncode or "[Voyage] DONE timing" not in content or "[Voyage] FAIL" in content:
            raise RuntimeError(f"Inspect test player log in {out}")
        header = next(line for line in content.splitlines() if line.startswith("[Deck]"))
        if f"{options.width}x{options.width*9//16}" not in header:
            raise ValueError("Target resolution mismatch")
    traces = []
    if options.backend != "offline":
        traces = [json.loads(s) for s in (out/"session/gateway-events.jsonl").read_text().splitlines()]
        if len(traces) != 1 or traces[0]["outcome"] != "model":
            raise ValueError("Missing actual model reply")
    gpu = [list(map(int, s.split(","))) for s in (out / "gpu.csv").read_text().splitlines() if s.strip()]
    if len(gpu) < 10 or max(r[2] for r in resources) == 0:
        raise RuntimeError("Missing hardware samples")
    result = dict(backend=options.backend, tier=options.tier, player=header, events=traces,
                  ram_before_mib=start_ram, ram_peak_mib=max(r[1] for r in resources),
                  player_peak_mib=max(r[2] for r in resources), vram_peak_mib=max(r[0] for r in gpu),
                  gpu_busy_peak_pct=max(r[1] for r in gpu), windows=summarize(out/"timing.csv"))
    (out / "summary.json").write_text(json.dumps(result, indent=2)+"\n", encoding="utf-8")
    print(result)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("folder", type=Path)
    parser.add_argument("--output", type=Path, required=True)
    parser.add_argument("--backend", choices=("offline", "llama", "ollama"), default="offline")
    parser.add_argument("--server", type=Path)
    parser.add_argument("--node", default="node")
    parser.add_argument("--llama-home", type=Path)
    parser.add_argument("--ollama", default="ollama")
    parser.add_argument("--tier", type=int, choices=(0, 1, 2), default=1)
    parser.add_argument("--width", type=int, choices=(1280, 1920, 2560, 3840), default=1920)
    args = parser.parse_args()
    if args.backend != "offline" and not args.server:
        parser.error("--server required for model comparison")
    run(args)
