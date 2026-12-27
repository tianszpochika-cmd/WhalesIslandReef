"""管理单次测试网关进程。不会拉取模型或向客户端写入上游密钥。"""
from contextlib import contextmanager
import json
import os
from pathlib import Path
import subprocess
import tempfile
import time


@contextmanager
def gateway(node, server, backend, crew=None, output=None, warmup=False):
    if backend not in {"llama", "ollama", "offline"}:
        raise ValueError("Unknown local backend")
    if os.environ.get("NODE_ENV") == "production":
        raise RuntimeError("Test gateway unavailable in production")
    server = Path(server).resolve(strict=True)
    if output is None:
        output = Path(tempfile.mkdtemp(prefix="wir-chat-"))
    else:
        output = Path(output).resolve()
        output.mkdir(parents=True)
    identity = output / "gateway.json"
    start = [str(node), "tests/gateway-lab.cjs", "--evidence", str(output), "--backend", backend]
    if warmup:
        start.append("--warmup")
    if crew:
        start += ["--crew", crew]
    with (output / "startup.log").open("xb") as log:
        env = {k: v for k, v in os.environ.items() if not k.upper().startswith("WIR_")
               and not k.upper().endswith(("_KEY", "_TOKEN", "_SECRET", "_JWT", "_PASSWORD", "_PROXY"))
               and k.upper() not in ("DATABASE_URL", "REDIS_URL")}
        process = subprocess.Popen(start, cwd=server, stdout=log, stderr=subprocess.STDOUT, env=env,
                                   creationflags=subprocess.CREATE_NO_WINDOW)
        try:
            calibration = 150 if backend == "llama" else 45
            deadline = time.monotonic() + (calibration + 30 if warmup else 25)
            while not identity.exists():
                if process.poll() is not None or time.monotonic() >= deadline:
                    raise RuntimeError(f"Gateway startup failed. Inspect {output / 'startup.log'}")
                time.sleep(.1)
            config = json.loads(identity.read_text(encoding="utf-8"))
            if (config["pid"] != process.pid or not config["url"].startswith("http://127.0.0.1:")
                    or config["expiresAt"] <= time.time() * 1000):
                raise RuntimeError("Invalid gateway session")
            yield identity
        finally:
            (output / "gateway.stop").touch()
            try:
                process.wait(timeout=10)
            except subprocess.TimeoutExpired:
                process.terminate()
                process.wait(timeout=5)
            if identity.exists() and json.loads(identity.read_text(encoding="utf-8"))["pid"] == process.pid:
                identity.unlink()
