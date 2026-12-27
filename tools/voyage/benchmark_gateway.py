"""A09-03 合成语料回环对比。只记录结果码、计数与测量值，不保存令牌或对话。"""
import argparse
import csv
from http.client import HTTPConnection
import json
import math
from pathlib import Path
import statistics
import subprocess
import time
from urllib.parse import urlsplit

from gateway_session import gateway


QUERIES = [
    ("主帆收一半。", "trim_sail", ["main", "50"]),
    ("还记得我回港答应送你什么吗？", "none", []),
    ("请马上起锚。", "weigh_anchor", []),
    ("风在变，报告一下天气。", "report", ["weather"]),
    ("向左打满舵。", "steer", ["-1"]),
    ("抛下锚。", "drop_anchor", []),
    ("我们这趟航行辛苦你了。", "none", []),
    ("收到船尾的信号后，请现在把舵回正。", "steer", ["0"]),
    ("收起主帆。", "trim_sail", ["main", "0"]),
    ("把你知道的船况告诉我。", "report", ["ship"]),
]
CONTEXT = ("1675 年，加勒比海。你是老水手，来自英格兰，担任舵手。你在海上讨生活已有数十年，"
           "回答要简短。你知道船长过去对自己说过的一件事：回港后要送你一枚刻着海豚的黄铜罗盘。"
           "其余不清楚的事不要编造。")


def measure(endpoint, token, query):
    url = urlsplit(endpoint)
    if url.hostname != "127.0.0.1" or url.path != "/api/v1/agent/chat":
        raise ValueError("Unexpected endpoint")
    body = json.dumps({"crew_id": "crew_" + "a" * 32, "player_input": query[0],
                       "persona_snapshot": CONTEXT}, ensure_ascii=False).encode()
    conn = HTTPConnection("127.0.0.1", url.port, timeout=24)
    try:
        before = time.perf_counter()
        conn.request("POST", url.path, body=body, headers={"Content-Type": "application/json",
                                                            "Authorization": "Bearer " + token})
        response = conn.getresponse()
        first = response.read(1)
        first_ms = (time.perf_counter() - before) * 1000
        data = first + response.read()
        elapsed = (time.perf_counter() - before) * 1000
        if response.status != 200:
            raise RuntimeError(f"HTTP {response.status}")
        reply = json.loads(data)
        match = reply["action"] == query[1] and reply.get("action_args", []) == query[2]
        if query == QUERIES[1]:
            match = match and any(w in reply["speech"] for w in ("罗盘", "指南针"))
        return round(first_ms, 2), round(elapsed, 2), len(data), int(match)
    finally:
        conn.close()


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--backend", choices=["llama", "ollama", "offline"], required=True)
    parser.add_argument("--server", type=Path, required=True)
    parser.add_argument("--node", default="node")
    parser.add_argument("--out", type=Path, required=True)
    opts = parser.parse_args()
    opts.out.mkdir(parents=True)
    rows = []
    with gateway(opts.node, opts.server, opts.backend, "crew_" + "a" * 32, opts.out / "lab") as config:
        session = json.loads(config.read_text(encoding="utf-8"))
        started = time.monotonic()
        for index in range(21):
            # 每分钟最多 20 条，首条仅测本次进程初始延迟，不承诺模型处于冷态。
            if index == 20:
                time.sleep(max(0, started + 61 - time.monotonic()))
            query_id = (index - 1) % len(QUERIES)
            values = measure(session["url"], session["token"], QUERIES[query_id])
            trace = json.loads((opts.out / "lab/gateway-events.jsonl").read_text().splitlines()[-1])
            gpu = subprocess.run(["nvidia-smi", "--query-gpu=memory.used", "--format=csv,noheader,nounits"],
                                 check=True, capture_output=True, text=True).stdout.splitlines()[0].strip()
            rows.append([opts.backend, index, query_id, *values, trace["attempts"], trace["outcome"], int(gpu)])
            with (opts.out / "results.csv").open("w", newline="", encoding="utf-8") as file:
                writer = csv.writer(file)
                writer.writerow(["backend", "index", "query", "firstBodyMs", "completeMs", "bytes",
                                 "matches", "attempts", "source", "adapterUsedMiBAfter"])
                writer.writerows(rows)
    elapsed = sorted(row[4] for row in rows[1:])
    print(opts.backend, "n=", len(elapsed), "medianMs=", round(statistics.median(elapsed), 2),
          "p95Ms=", elapsed[math.ceil(.95 * len(elapsed)) - 1], "expected=", sum(r[6] for r in rows[1:]),
          "model=", sum(r[8] == "model" for r in rows[1:]))


if __name__ == "__main__":
    main()
