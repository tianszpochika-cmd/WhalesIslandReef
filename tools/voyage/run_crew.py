"""A03-10 在 run_player.py --build-only 生成的独立 TestPlayer 上回放对话。"""
import argparse
from contextlib import contextmanager, nullcontext
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
import json
import os
from pathlib import Path
import secrets
import shutil
import sqlite3
import subprocess
import threading
import time


@contextmanager
def failures(pair=False, expired=False):
    """仅用于故障回放，模拟超限、异常、无权限和迟到的响应。"""
    token = secrets.token_urlsafe(32)
    seen = []
    isolated = []

    class Handler(BaseHTTPRequestHandler):
        def log_message(self, *_):
            pass

        def do_POST(self):
            if self.path != "/api/v1/agent/chat" or self.headers.get("Authorization") != "Bearer " + token:
                self.send_error(403)
                return
            payload = json.loads(self.rfile.read(int(self.headers["Content-Length"])))
            if set(payload) != {"crew_id", "player_input", "persona_snapshot"}:
                self.send_error(400)
                return
            text = payload["player_input"]
            context = payload["persona_snapshot"]
            if not payload["crew_id"].startswith("crew_") or not 0 < len(context) <= 4096 or token in context:
                self.send_error(400)
                return
            seen.append(text)
            status = {"Unauthorized": 401, "Quota": 402, "Throttled": 429, "Unreachable": 503}.get(text, 200)
            if text in ("first", "second"):
                isolated.append((payload["crew_id"], "黄铜罗盘" in context, "橘子" in context))
            if text in ("delay", "first"):
                time.sleep(1)
            reply = json.dumps({"speech": "橘子" if text == "second" else "已起锚", "emotion": "neutral",
                                "action": "none" if text == "second" else "weigh_anchor",
                                "affinity_change": 50 if text == "InvalidReply" else 2 if text == "second" else 10}).encode()
            try:
                self.send_response(status)
                self.send_header("Content-Type", "application/json")
                if text == "Template":
                    self.send_header("X-WIR-Reply-Source", "template")
                self.send_header("Content-Length", str(len(reply)))
                self.end_headers()
                self.wfile.write(reply)
            except (ConnectionError, OSError):
                pass

    with ThreadingHTTPServer(("127.0.0.1", 0), Handler) as server:
        worker = threading.Thread(target=server.serve_forever, daemon=True)
        worker.start()
        try:
            yield {"url": f"http://127.0.0.1:{server.server_port}/api/v1/agent/chat", "token": token,
                   "expiresAt": int(time.time() * 1000) + (-100 if expired else 180000)}
        finally:
            server.shutdown()
            worker.join(timeout=5)
    if expired:
        if seen:
            raise RuntimeError("Expired session sent a request")
    elif pair:
        if (seen != ["first", "second"] or len(isolated) != 2 or isolated[0][0] == isolated[1][0]
                or isolated[0][1:] != (True, False) or isolated[1][1:] != (False, True)):
            raise RuntimeError("Crew identity or memory projection mismatch")
    elif seen != ["Unauthorized", "Quota", "Throttled", "Unreachable", "InvalidReply", "Template", "delay", "delay"]:
        raise RuntimeError("Unexpected count or duplicate request in error fixture")


def prepare_pair(db):
    """只读确认测试来源并保留原始单人档。第二名船员在专用 Player 内登记并由正常存档事务结算。"""
    if (not (db.parent / "test.marker").is_file() or db.parent.parent.name != "TestPlayer"
            or any(db.parent.glob("save.db-*")) or db.resolve() != db):
        raise ValueError("Fixture requires an isolated, closed save")
    current = inspect(db)
    if current["role"] != "helmsman" or current["turns"] or current["events"] != 1:
        raise ValueError("Expected a clean crew-start snapshot")
    con = sqlite3.connect(db.as_uri() + "?mode=ro", uri=True)
    try:
        raw, members = con.execute("SELECT state_json,crew_json FROM ships").fetchone()
        state = json.loads(raw)
        supply = state["survival"]
        if (len(json.loads(members)) != 1 or supply["people"] != 2 or supply["history"]
                or state.get("weather_model") != 1 or supply["tick"] != state["voyage"]["tick"]
                or supply["seed"] != state["voyage"]["seed"]):
            raise ValueError("Unexpected source crew or supply history")
    finally:
        con.close()
    backup = db.with_name("crew-start-" + secrets.token_hex(8) + ".db")
    shutil.copyfile(db, backup)
    if backup.read_bytes() != db.read_bytes():
        raise RuntimeError("Single-crew backup mismatch")
    return supply


def inspect_pair(db, before):
    con = sqlite3.connect(db.as_uri() + "?mode=ro", uri=True)
    try:
        rows = con.execute("SELECT role, stats_json, memory_json FROM crew_agents ORDER BY role").fetchall()
        result = [(role, json.loads(stats)["affinity"], json.loads(notes)["turn_count"])
                  for role, stats, notes in rows]
        if result != [("deckhand", 2, 1), ("helmsman", 0, 0)]:
            raise ValueError("Crew state crossed identities")
        raw, members = con.execute("SELECT state_json,crew_json FROM ships").fetchone()
        state = json.loads(raw)
        supply = state["survival"]
        if (len(json.loads(members)) != 2 or state.get("weather_model") != 1 or supply["people"] != 2
                or supply["history"] != [[before["tick"], "", 0, 3]] or not supply["check"]
                or supply["tick"] != state["voyage"]["tick"] or supply["seed"] != state["voyage"]["seed"]
                or any(before[key] != supply[key] for key in ("origin", "ship", "seed", "water", "food"))
                or con.execute("PRAGMA integrity_check").fetchall() != [("ok",)]
                or con.execute("PRAGMA foreign_key_check").fetchall()):
            raise ValueError("Missing roster change or inconsistent supply timeline")
        return result
    finally:
        con.close()


def inspect(db):
    con = sqlite3.connect(db.resolve().as_uri() + "?mode=ro", uri=True)
    try:
        if con.execute("PRAGMA integrity_check").fetchall() != [("ok",)] or con.execute("PRAGMA foreign_key_check").fetchall():
            raise ValueError("SQLite integrity or references")
        crew = con.execute("SELECT id,role,memory_json FROM crew_agents").fetchall()
        if len(crew) != 1:
            raise ValueError("Wrong crew count")
        identity, role, memory = crew[0]
        data = json.loads(memory)
        if data["crew_id"] != identity or len(data["events"]) != 1 or data["events"][0]["kind"] != "captain_pledge":
            raise ValueError("Pledge ownership mismatch")
        state = json.loads(con.execute("SELECT state_json FROM ships").fetchone()[0])["voyage"]
        return {"role": role, "events": len(data["events"]), "turns": data["turn_count"],
                "sail": state["boat"]["sail"], "anchored": state["boat"]["anchored"],
                "helm": state["boat"]["helm"], "rudder": state["boat"]["rudder"]}
    finally:
        con.close()


def run(folder, stage, connection, width):
    lab = folder / "lab"
    db = lab / "save.db"
    if not (folder.parent / ".voyage-lab").is_file() or folder.name != "TestPlayer" or not (lab / "test.marker").is_file():
        raise RuntimeError("Expected a separate TestPlayer, never use Preview")
    if (lab / "legacy.db").exists() or (stage == "crew-start" and db.exists()):
        raise RuntimeError("Run on an isolated empty test build, or explicitly select a follow-up stage")
    if stage != "crew-start" and not db.is_file():
        raise RuntimeError("Missing seed from prior process")
    if stage == "crew-pair":
        before = prepare_pair(db)
    log = folder.parent / (stage + ".log")
    env = {k: v for k, v in os.environ.items() if k not in ("WIR_SESSION_JWT", "WIR_GATEWAY_URL", "WIR_GATEWAY_EXPIRES_AT_MS")}
    env["WIR_STAGE"] = stage
    if connection:
        env.update(WIR_GATEWAY_URL=connection["url"], WIR_SESSION_JWT=connection["token"],
                   WIR_GATEWAY_EXPIRES_AT_MS=str(connection["expiresAt"]))
    result = subprocess.run([folder / "WhalesIslandReef.exe", "-batchmode", "-force-d3d11",
                             "-screen-fullscreen", "0", "-screen-width", str(width),
                             "-screen-height", str(width * 9 // 16), "-logFile", log],
                            cwd=folder, env=env, timeout=110, creationflags=subprocess.CREATE_NO_WINDOW)
    text = log.read_text(encoding="utf-8", errors="replace")
    if connection and connection["token"] in text:
        raise RuntimeError("Credentials leaked to player log")
    if result.returncode or f"[Voyage] DONE {stage}" not in text or "[Voyage] FAIL" in text:
        raise RuntimeError(f"{stage} exited {result.returncode}. Inspect {log}")
    if stage == "crew-pair":
        print(stage, text.count("[Voyage] PASS"), inspect_pair(db, before), flush=True)
        return
    state = inspect(db)
    expected = {"crew-start": ("helmsman", 0, 0), "crew-faults": ("helmsman", 0, 0),
                "crew-expired": ("helmsman", 0, 0),
                "crew-offline": ("deckhand", 0, 0), "crew-model": ("helmsman", 2, .5)}
    if (state["role"], state["turns"], state["sail"]) != expected[stage]:
        raise RuntimeError(f"Unexpected saved snapshot {state}")
    print(stage, text.count("[Voyage] PASS"), state, flush=True)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("folder", type=Path, help="专用 TestPlayer 文件夹")
    parser.add_argument("--stage", choices=("crew-start", "crew-faults", "crew-model", "crew-offline", "crew-pair", "crew-expired"))
    parser.add_argument("--gateway", type=Path, help="仅接入本次启动的本机网关 gateway.json")
    parser.add_argument("--width", type=int, choices=(1280, 1920, 2560, 3840), default=1280)
    options = parser.parse_args()
    stages = [options.stage] if options.stage else ["crew-start", "crew-faults", "crew-expired", "crew-offline"]
    for stage in stages:
        if stage == "crew-model" and not options.gateway:
            parser.error("crew-model requires --gateway")
        config = json.loads(options.gateway.read_text(encoding="utf-8")) if stage == "crew-model" else None
        fixture = stage in ("crew-faults", "crew-pair", "crew-expired")
        with failures(stage == "crew-pair", stage == "crew-expired") if fixture else nullcontext(config) as conn:
            run(options.folder.resolve(), stage, conn, options.width)


if __name__ == "__main__":
    main()
