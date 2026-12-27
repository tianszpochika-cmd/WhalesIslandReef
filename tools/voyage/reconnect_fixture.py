"""Bound loopback test gateway. No live session, external model, or game save writes."""
from contextlib import contextmanager
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
import json
from pathlib import Path
import secrets
import threading
import time


@contextmanager
def test_reconnect(lab):
    lab=Path(lab).resolve(strict=True)
    if (lab.name!="lab" or lab.parent.name!="TestPlayer" or not (lab/"test.marker").is_file() or
            not (lab.parents[1]/".voyage-lab").is_file() or lab.is_relative_to(Path.home()/"AppData/LocalLow") or
            lab.is_relative_to(Path(__file__).resolve().parents[2])):
        raise ValueError("Only a marked, isolated first-sail lab can start this test")
    secret=secrets.token_urlsafe(32)
    done=threading.Event()
    ready=threading.Event()
    requests=[]
    actors=set()
    flags=("start","listening","pending","release","late")
    if any((lab/("reconnect-"+name)).exists() for name in flags):
        raise FileExistsError("Reconnect tests must start in a fresh lab")

    def marker(name):
        return lab/("reconnect-"+name)

    def wait_for(name):
        deadline=time.monotonic()+180
        while not done.is_set() and time.monotonic()<deadline:
            if marker(name).is_file():
                return True
            done.wait(.04)
        return False

    class Handler(BaseHTTPRequestHandler):
        def log_message(self,*args):
            pass

        def do_POST(self):
            count=int(self.headers.get("Content-Length","0"))
            if (self.path!="/api/v1/agent/chat" or self.headers.get("Authorization")!="Bearer "+secret
                    or not 0<count<=65536):
                self.send_error(403)
                return
            payload=json.loads(self.rfile.read(count))
            text=payload.get("player_input")
            if (set(payload)!={"crew_id","player_input","persona_snapshot"} or
                    text not in ("模板值班","迟到回答","我曾经答应回港后送你什么礼物？") or
                    "黄铜罗盘" not in payload["persona_snapshot"]):
                self.send_error(400)
                return
            actors.add(payload["crew_id"])
            late=text=="迟到回答"
            fallback=text=="模板值班"
            requests.append("late" if late else "template" if fallback else "reconnected")
            if late:
                marker("pending").touch(exist_ok=False)
                if not wait_for("release"):
                    return
            reply={"speech":"迟到的旧回答" if late else "暂时听不清。" if fallback else "您提过那枚黄铜罗盘。",
                   "emotion":"neutral","affinity_change":0,"action":"none","action_args":[]}
            body=json.dumps(reply,ensure_ascii=False).encode("utf8")
            try:
                self.send_response(200)
                self.send_header("Content-Type","application/json")
                self.send_header("Content-Length",str(len(body)))
                self.send_header("X-WIR-Reply-Source","template" if fallback else "model")
                self.end_headers()
                self.wfile.write(body)
            except (OSError,ConnectionError):
                if not late:
                    raise
            finally:
                if late:
                    marker("late").touch(exist_ok=False)

    with ThreadingHTTPServer(("127.0.0.1",0),Handler,bind_and_activate=False) as server:
        # Reserve the endpoint without listening. First attempt must experience a real connection refusal.
        server.server_bind()

        def serve():
            if wait_for("start"):
                server.server_activate()
                ready.set()
                marker("listening").touch(exist_ok=False)
                server.serve_forever(poll_interval=.1)

        thread=threading.Thread(target=serve,daemon=True)
        thread.start()
        try:
            yield dict(WIR_GATEWAY_URL=f"http://127.0.0.1:{server.server_port}/api/v1/agent/chat",
                       WIR_SESSION_JWT=secret,WIR_GATEWAY_EXPIRES_AT_MS=str(int(time.time()*1000)+300000))
        finally:
            done.set()
            if ready.wait(.2):
                server.shutdown()
            thread.join(timeout=5)
    if thread.is_alive() or requests!=["template","late","reconnected"] or len(actors)!=1:
        raise RuntimeError("Unexpected gateway request sequence")
    print("Reconnect: refused, template, late cancellation, one accepted synthetic turn")
