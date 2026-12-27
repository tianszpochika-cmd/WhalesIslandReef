"""本机联调入口。使用现有模型和独立测试身份；关闭时只停止本次启动的进程。"""
import argparse
from contextlib import contextmanager, ExitStack
import json
import os
from pathlib import Path
import socket
import subprocess
import tempfile
import time
from http.client import HTTPConnection, HTTPException

from gateway_session import gateway


def child_environment():
    """只把本次游戏登录凭据显式加入子进程，清除继承的上游与数据库环境。"""
    denied = ("_TOKEN", "_KEY", "_SECRET", "_PASSWORD", "_CREDENTIAL", "_PROXY", "_JWT")
    return {k: v for k, v in os.environ.items()
            if not k.upper().startswith(("WIR_", "OPENAI_", "ANTHROPIC_", "DEEPSEEK_", "AZURE_OPENAI_"))
            and not k.upper().endswith(denied) and k.upper() not in ("DATABASE_URL", "REDIS_URL")}


def read_local(port, path):
    conn = HTTPConnection("127.0.0.1", port, timeout=3)
    try:
        conn.request("GET", path)
        response = conn.getresponse()
        if response.status != 200:
            raise ValueError("Model service not ready")
        return json.loads(response.read(1024 * 1024))
    finally:
        conn.close()


def preload_ollama():
    """只让已核对标签的本机模型装入内存，加载阶段不使用船员身份或游戏数据。"""
    conn = HTTPConnection("127.0.0.1", 11434, timeout=180)
    try:
        body = json.dumps({"model":"qwen2.5-local:7b","prompt":"","stream":False})
        conn.request("POST", "/api/generate", body, {"Content-Type":"application/json"})
        response = conn.getresponse()
        if response.status != 200:
            raise RuntimeError("本机 7B 未能加载")
        result = json.loads(response.read(65536))
        if result.get("done") is not True or result.get("model") != "qwen2.5-local:7b":
            raise ValueError("本机 7B 未确认加载完成")
    finally:
        conn.close()


def ready(backend):
    try:
        if backend == "llama":
            return (read_local(9931, "/health").get("status") == "ok" and
                    any(m.get("id") == "qwen4-35b-a3b-uncensored" for m in read_local(9931, "/v1/models")["data"]))
        return any(m.get("name") == "qwen2.5-local:7b" for m in read_local(11434, "/api/tags")["models"])
    except (OSError, ValueError, KeyError, AttributeError, TypeError, HTTPException):
        return False


@contextmanager
def local_model(options, log_dir):
    backend = options.backend
    if ready(backend):
        if backend == 'ollama':
            preload_ollama()
        yield
        return
    port = 9931 if backend == "llama" else 11434
    with socket.socket() as sock:
        sock.settimeout(2)
        if sock.connect_ex(("127.0.0.1", port)) == 0:
            raise RuntimeError("端口已有其他服务或正在加载。未停止已有进程。")
    env = child_environment()
    if backend == "llama":
        home = options.llama_home
        if home is None:
            raise RuntimeError("请指定 --llama-home 或提前启动已安装的模型")
        env.update(LLAMA_LOG_VERBOSITY="1")
        command = [home / "runtime/llama-server.exe", "--model", home / "models/Qwen4-35B-A3B-Q4_K_M.gguf",
                   "--alias", "qwen4-35b-a3b-uncensored", "--host", "127.0.0.1", "--port", "9931",
                   "--parallel", "1", "--ctx-size", "8192", "--batch-size", "1024", "--ubatch-size", "256",
                   "--threads", "10", "--threads-batch", "14", "--cache-type-k", "q8_0", "--cache-type-v",
                   "q8_0", "--flash-attn", "on", "--no-mmproj", "--fit", "off", "--n-gpu-layers", "all",
                   "--cpu-moe", "--offline"]
        if not (home / "models/Qwen4-35B-A3B-Q4_K_M.gguf").is_file():
            raise FileNotFoundError("本机未找到 35B 权重")
    else:
        env.update(OLLAMA_HOST="127.0.0.1:11434", OLLAMA_NO_CLOUD="1")
        command = [options.ollama, "serve"]
    with (log_dir / "model.log").open("xb") as log:
        process = subprocess.Popen(command, stdout=log, stderr=subprocess.STDOUT, env=env,
                                   creationflags=subprocess.CREATE_NO_WINDOW)
        try:
            deadline = time.monotonic() + 180
            while time.monotonic() < deadline:
                if process.poll() is not None:
                    raise RuntimeError("本地模型提前退出")
                if ready(backend):
                    break
                time.sleep(1)
            else:
                raise TimeoutError("本地模型未就绪，未拉取新模型")
            if backend == "ollama":
                preload_ollama()
            yield
        finally:
            if process.poll() is None:
                # Ollama 在独立子进程加载权重。只关闭本次 Popen 创建且仍存活的进程树。
                # 已运行的服务走上方的复用分支，不会进入此处。
                result = subprocess.run([Path(os.environ["SystemRoot"]) / "System32/taskkill.exe",
                                         "/PID", str(process.pid), "/T", "/F"], check=False,
                                        capture_output=True, timeout=20,
                                        creationflags=subprocess.CREATE_NO_WINDOW)
                if result.returncode and process.poll() is None:
                    raise RuntimeError("本轮启动的本机模型进程未能关闭")
                process.wait(timeout=15)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--player", required=True, type=Path)
    parser.add_argument("--server", required=True, type=Path)
    parser.add_argument("--node", default="node")
    parser.add_argument("--backend", required=True, choices=["llama", "ollama"])
    parser.add_argument("--llama-home", type=Path)
    parser.add_argument("--ollama", default="ollama")
    parser.add_argument("--replay", action="store_true", help="仅对测试驱动执行承诺恢复和调帆回放")
    parser.add_argument("--tale",action="store_true",help="与 --replay 一起验证本地港口消息，使用独立港口档")
    opts = parser.parse_args()
    if opts.tale and not opts.replay:
        parser.error("--tale requires --replay")
    player = opts.player.resolve(strict=True)
    output = Path(tempfile.mkdtemp(prefix="wir-local-"))
    identity = None
    env = child_environment()
    if opts.replay:
        import sqlite3
        db = player.parent / "lab/save.db"
        if player.parent.name != "TestPlayer" or not (db.parent / "test.marker").is_file():
            raise ValueError("回放只能在 TestPlayer 内运行")
        con = sqlite3.connect(db.as_uri() + "?mode=ro", uri=True)
        try:
            identity = con.execute("SELECT id FROM crew_agents").fetchone()[0]
        finally:
            con.close()
    else:
        info = player.parent / (player.stem + "_Data/app.info")
        if info.read_text(encoding="utf-8-sig").splitlines()[:2] != ["Whalebone Studio Preview", "WhalesIslandReef"]:
            raise ValueError("仅限独立体验目录，禁止使用正式或历史存档")
    print("本地调试会话", output, flush=True)
    print("只使用回环模型。当前身份有效期 20 分钟，过期后仍可使用离线命令。", flush=True)
    with ExitStack() as stack:
        config = None
        try:
            stack.enter_context(local_model(opts, output))
            file = stack.enter_context(gateway(opts.node, opts.server, opts.backend, identity, output / "session", warmup=True))
            config = json.loads(file.read_text(encoding="utf-8"))
        except (OSError, ValueError, RuntimeError, KeyError, AttributeError, TypeError, HTTPException, subprocess.SubprocessError) as exc:
            if opts.replay:
                raise
            stack.close()
            print("模型或网关未就绪，将离线进入游戏。", type(exc).__name__, flush=True)
        if opts.replay:
            if opts.tale:
                from counter_results import check_tale
                check_tale(player.parent,config)
            else:
                from run_crew import run
                run(player.parent, "crew-model", config, 1280)
        else:
            if config:
                env.update(WIR_SESSION_JWT=config["token"], WIR_GATEWAY_URL=config["url"],
                           WIR_GATEWAY_EXPIRES_AT_MS=str(config["expiresAt"]), WIR_ALLOW_LOCAL_TALES="1")
            subprocess.run([player], cwd=player.parent, env=env, check=True)


if __name__ == "__main__":
    main()
