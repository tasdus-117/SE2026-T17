import json
import subprocess
import tempfile
import threading
import unittest
from http.server import BaseHTTPRequestHandler, HTTPServer
from pathlib import Path
from unittest.mock import patch

import smoke_release


class SmokeReleaseTests(unittest.TestCase):
    def _manifest(self, protocol=13):
        return {
            "protocol": protocol,
            "directory_protocol": 5,
            "owner_claim": 2,
            "directory_api": "v1",
        }

    def test_contract_mismatch_fails_before_launching_services(self):
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp)
            manifest = self._manifest(protocol=14)
            bad_contract = json.dumps({
                "probe_schema": 1,
                "protocols": [13],
                "directory_protocols": [5],
                "owner_claims": [2],
                "directory_api": "v1",
            })
            with patch.object(smoke_release, "verify", return_value=manifest), \
                 patch.object(smoke_release.subprocess, "check_output", return_value=bad_contract), \
                 patch.object(smoke_release.subprocess, "Popen") as popen:
                with self.assertRaises(ValueError):
                    smoke_release.run_smoke(root / "b.tar.gz", "a" * 64, "b" * 40, root / "probe", timeout=10)
                popen.assert_not_called()

    def test_isolated_smoke_retries_initial_503_verifies_cleanup_and_tears_down(self):
        registered = []
        rooms_payload = {"rooms": []}

        class FakeDirectory(BaseHTTPRequestHandler):
            def log_message(self, format, *args):
                return

            def do_GET(self):
                if self.path == "/healthz":
                    self.send_response(200)
                    self.end_headers()
                    self.wfile.write(b'{"status":"ok"}')
                elif self.path == "/v1/rooms":
                    self.send_response(200)
                    self.end_headers()
                    self.wfile.write(json.dumps(rooms_payload).encode())
                else:
                    self.send_response(404)
                    self.end_headers()

            def do_POST(self):
                if self.path == "/v1/auth/register":
                    length = int(self.headers.get("Content-Length", "0"))
                    registered.append(json.loads(self.rfile.read(length).decode()))
                    self.send_response(201)
                    self.end_headers()
                    self.wfile.write(b'{"ok":true}')
                else:
                    self.send_response(404)
                    self.end_headers()

        server = HTTPServer(("127.0.0.1", 0), FakeDirectory)
        port = server.server_address[1]
        thread = threading.Thread(target=server.serve_forever, daemon=True)
        thread.start()

        class FakeProc:
            def __init__(self):
                self.terminated = False

            def poll(self):
                return 0 if self.terminated else None

            def send_signal(self, sig):
                self.terminated = True

            def wait(self, timeout=None):
                self.terminated = True
                return 0

            def kill(self):
                self.terminated = True

        procs = []
        probe_calls = []

        def fake_popen(*args, **kwargs):
            proc = FakeProc()
            procs.append((args[0], proc))
            return proc

        def fake_run(cmd, **kwargs):
            self.assertGreaterEqual(int(cmd[3]), 5)
            self.assertLessEqual(kwargs["timeout"], 30)
            probe_calls.append(cmd)
            code = 2 if len(probe_calls) == 1 else 0
            return subprocess.CompletedProcess(cmd, code)

        good_contract = json.dumps({
            "probe_schema": 1,
            "protocols": [13],
            "directory_protocols": [5],
            "owner_claims": [2],
            "directory_api": "v1",
        })

        try:
            with tempfile.TemporaryDirectory() as tmp:
                root = Path(tmp)
                with patch.object(smoke_release, "verify", return_value=self._manifest()), \
                     patch.object(smoke_release, "free_tcp_port", return_value=port), \
                     patch.object(smoke_release.subprocess, "check_output", return_value=good_contract), \
                     patch.object(smoke_release.subprocess, "Popen", side_effect=fake_popen), \
                     patch.object(smoke_release.subprocess, "run", side_effect=fake_run), \
                     patch.object(smoke_release.time, "sleep"):
                    smoke_release.run_smoke(root / "b.tar.gz", "a" * 64, "b" * 40, root / "probe", timeout=30)
                self.assertEqual(len(procs), 2)
                self.assertTrue(all(p.terminated for _, p in procs))
                self.assertEqual(len(probe_calls), 2)
                self.assertIn("--allow-loopback-http", probe_calls[0])
                self.assertEqual(len(registered), 1)
                self.assertTrue(registered[0]["username"].startswith("smoke_"))

                procs.clear()
                with patch.object(smoke_release, "verify", return_value=self._manifest()), \
                     patch.object(smoke_release, "free_tcp_port", return_value=port), \
                     patch.object(smoke_release.subprocess, "check_output", return_value=good_contract), \
                     patch.object(smoke_release.subprocess, "Popen", side_effect=fake_popen), \
                     patch.object(smoke_release.subprocess, "run") as probe:
                    with self.assertRaisesRegex(TimeoutError, "Insufficient smoke time"):
                        smoke_release.run_smoke(root / "b.tar.gz", "a" * 64, "b" * 40, root / "probe", timeout=4)
                probe.assert_not_called()
                self.assertEqual(len(procs), 2)
                self.assertTrue(all(p.terminated for _, p in procs))

                # Failure path: leaked public room fails gate and still tears down both services.
                procs.clear()
                probe_calls.clear()
                rooms_payload["rooms"] = [{"roomCode": "LEAK23"}]
                with patch.object(smoke_release, "verify", return_value=self._manifest()), \
                     patch.object(smoke_release, "free_tcp_port", return_value=port), \
                     patch.object(smoke_release.subprocess, "check_output", return_value=good_contract), \
                     patch.object(smoke_release.subprocess, "Popen", side_effect=fake_popen), \
                     patch.object(smoke_release.subprocess, "run", return_value=subprocess.CompletedProcess([], 0)):
                    with self.assertRaises(ValueError):
                        smoke_release.run_smoke(root / "b.tar.gz", "a" * 64, "b" * 40, root / "probe", timeout=30)
                self.assertEqual(len(procs), 2)
                self.assertTrue(all(p.terminated for _, p in procs))
        finally:
            server.shutdown()
            server.server_close()


if __name__ == "__main__":
    unittest.main()
