"""Offline checks for launch conditions and child environments. No live gateway, model or player."""
from contextlib import contextmanager, closing, redirect_stderr, redirect_stdout
from pathlib import Path
from types import ModuleType, SimpleNamespace
from unittest.mock import patch
import io
import json
import os
import socket
import sqlite3
import subprocess
import sys
import tempfile
import unittest

ROOT = Path(__file__).resolve().parents[1]
sys.dont_write_bytecode = True
sys.path.insert(0, str(ROOT / "voyage"))
stub = ModuleType("gateway_session")
stub.gateway = None
with patch.dict(sys.modules, {"gateway_session": stub}):
    import play_with_crew as launcher
    import counter_results as driver


class LocalTalesLauncherTests(unittest.TestCase):
    def setUp(self):
        temp = Path(tempfile.gettempdir()).resolve()
        if temp.is_relative_to(ROOT.parent) or temp.is_relative_to(Path.home() / "AppData/LocalLow"):
            self.fail("Use a temporary directory outside the project and player data")
        workspace = tempfile.TemporaryDirectory(prefix="tale-launcher-", dir=temp)
        self.addCleanup(workspace.cleanup)
        self.root = Path(workspace.name)
        self.player = self.root / "TestPlayer" / "WhalesIslandReef.exe"
        self.lab = self.player.parent / "lab"
        self.lab.mkdir(parents=True)
        self.player.touch(exist_ok=False)
        self.app = self.player.parent / "WhalesIslandReef_Data" / "app.info"
        self.app.parent.mkdir()
        self.app.write_text("Whalebone Studio Preview\nWhalesIslandReef\n", encoding="utf-8")
        (self.root / ".voyage-lab").touch()
        (self.lab / "test.marker").touch()
        probe = self.root / "game/Assets/TenderProbe.cs"
        probe.parent.mkdir(parents=True)
        probe.touch()
        self.db = self.lab / "save.db"
        self.crew = "crew_" + "a"*32
        with closing(sqlite3.connect(self.db)) as con:
            con.execute("CREATE TABLE crew_agents(id TEXT PRIMARY KEY)")
            con.execute("INSERT INTO crew_agents VALUES(?)",(self.crew,))
            con.commit()
        self.config = dict(url="http://127.0.0.1:1/api/v1/agent/chat",
                           expiresAt=123,token="not-a-credential")
        self.expires = False
        self.starts = []
        self.identity = []

    @contextmanager
    def model(self, *_):
        yield None

    @contextmanager
    def gateway(self, *args, **kwargs):
        self.assertTrue(kwargs["warmup"])
        self.identity.append(args[3])
        if self.expires:
            raise RuntimeError("unavailable")
        yield SimpleNamespace(read_text=lambda **k: json.dumps(self.config))

    def record(self, command, *, env, cwd, **kwargs):
        self.assertEqual(command[0],self.player)
        self.assertEqual(cwd,self.player.parent)
        stage = env.get("WIR_STAGE")
        self.starts.append((stage,env.get("WIR_ALLOW_LOCAL_TALES"),"WIR_SESSION_JWT" in env))
        if stage is not None:
            log = Path(command[command.index("-logFile")+1])
            self.assertTrue(log.is_relative_to(self.root))
            log.write_text("[Voyage] PASS synthetic\n[Voyage] DONE "+stage+"\n",encoding="utf-8")
        return SimpleNamespace(returncode=0)

    @contextmanager
    def sealed(self, *arguments):
        argv=["launch","--player",str(self.player),"--server",str(self.root),
              "--backend","llama",*arguments]
        inherited={"WIR_ALLOW_LOCAL_TALES":"unexpected","WIR_STAGE":"wrong-stage",
                   "USERPROFILE":str(self.root/"virtual-home"),"HOME":str(self.root/"virtual-home")}
        with patch.dict(sys.modules,{"counter_results":driver}), patch.dict(os.environ,inherited,clear=True), patch.object(sys,"argv",argv), \
                patch.object(launcher,"local_model",self.model), patch.object(launcher,"gateway",self.gateway), \
                patch.object(tempfile,"mkdtemp",return_value=str(self.root)), \
                patch.object(socket,"socket",side_effect=AssertionError("socket forbidden")), \
                patch.object(subprocess,"Popen",side_effect=AssertionError("real process forbidden")), \
                patch.object(subprocess,"run",self.record), redirect_stdout(io.StringIO()), redirect_stderr(io.StringIO()):
            yield

    def test_preload_uses_no_prompt_or_identity(self):
        with patch.object(launcher,"HTTPConnection") as connect:
            conn=connect.return_value
            reply=conn.getresponse.return_value
            reply.status=200
            reply.read.return_value=b'{"done":true,"model":"qwen2.5-local:7b"}'
            launcher.preload_ollama()
            connect.assert_called_once_with("127.0.0.1",11434,timeout=180)
            verb,path,body,headers=conn.request.call_args.args
            self.assertEqual((verb,path),("POST","/api/generate"))
            self.assertEqual(json.loads(body),{"model":"qwen2.5-local:7b","prompt":"","stream":False})
            self.assertEqual(headers,{"Content-Type":"application/json"})
            conn.close.assert_called_once()

    def test_preload_fails_closed(self):
        for status,body in ((503,b'{}'),(200,b'{"model":"other","done":true}'),
                            (200,b'{"done":false}'),(200,b'invalid')):
            with self.subTest(status=status,body=body), patch.object(launcher,"HTTPConnection") as connect:
                conn=connect.return_value
                reply=conn.getresponse.return_value
                reply.status=status
                reply.read.return_value=body
                with self.assertRaises((ValueError,RuntimeError)):
                    launcher.preload_ollama()
                conn.close.assert_called_once()

    def test_preview_requires_successful_local_assembly(self):
        with self.sealed():
            launcher.main()
        self.assertEqual(self.starts,[(None,"1",True)])
        self.assertEqual(self.identity,[None])

    def test_offline_never_inherits_opt_in_or_identity(self):
        self.expires = True
        with self.sealed():
            launcher.main()
        self.assertEqual(self.starts,[(None,None,False)])

    def test_other_apps_are_not_launched(self):
        self.app.write_text("different app",encoding="utf-8")
        with self.sealed(), self.assertRaises(ValueError):
            launcher.main()
        self.assertEqual(self.identity,[])
        self.assertEqual(self.starts,[])

    def test_tale_flag_alone_is_rejected(self):
        with self.sealed("--tale"), self.assertRaises(SystemExit) as e:
            launcher.main()
        self.assertNotEqual(e.exception.code,0)
        self.assertEqual(self.identity,[])
        self.assertEqual(self.starts,[])

    def test_tale_replay_is_explicit_and_scoped_to_fixture(self):
        initial = self.db.read_bytes()
        with self.sealed("--tale","--replay"), patch.object(driver,"route_profile",return_value=driver.WEATHER) as profile:
            launcher.main()
        profile.assert_called_once_with(self.db)
        self.assertEqual(self.identity,[self.crew])
        self.assertEqual(self.starts,[("counter-story","1",True)])
        self.assertEqual(initial,self.db.read_bytes())

    def test_direct_offline_replay_does_not_request_a_model(self):
        with self.sealed(), patch.object(driver,"route_profile",return_value=driver.WEATHER) as profile:
            driver.check_tale(self.player.parent)
        profile.assert_called_once_with(self.db)
        self.assertEqual(self.identity,[])
        self.assertEqual(self.starts,[("counter-silent",None,False)])

    def test_malformed_trade_fixture_never_starts_a_player(self):
        with self.sealed(), self.assertRaises(sqlite3.OperationalError):
            driver.check_tale(self.player.parent)
        self.assertEqual(self.starts,[])

    def test_unmarked_player_is_rejected(self):
        (self.lab/"test.marker").unlink()
        with self.sealed("--replay","--tale"), self.assertRaises(ValueError):
            launcher.main()
        self.assertEqual(self.identity,[])
        self.assertEqual(self.starts,[])

    def test_missing_replay_gateway_never_becomes_a_success(self):
        self.expires=True
        with self.sealed("--replay","--tale"), self.assertRaises(RuntimeError):
            launcher.main()
        self.assertEqual(self.starts,[])


if __name__ == "__main__":
    unittest.main(verbosity=2)
