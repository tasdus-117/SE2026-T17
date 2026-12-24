"""Isolated Linux release artifact runtime acceptance gate (no production credentials)."""
import argparse
import json
import os
import secrets
import signal
import socket
import subprocess
import tempfile
import time
import urllib.error
import urllib.request
from pathlib import Path

from release import DIRECTORY, SERVER, require, verify


def free_tcp_port():
    with socket.socket(socket.AF_INET, socket.SOCK_STREAM) as sock:
        sock.bind(("127.0.0.1", 0))
        return sock.getsockname()[1]


def free_udp_port():
    with socket.socket(socket.AF_INET, socket.SOCK_DGRAM) as sock:
        sock.bind(("127.0.0.1", 0))
        return sock.getsockname()[1]


def remaining(deadline, cap=None):
    left = deadline - time.monotonic()
    if left <= 0:
        raise TimeoutError("Smoke gate deadline exceeded")
    return min(left, cap) if cap is not None else left


def terminate_process(proc, grace=10):
    if proc is None or proc.poll() is not None:
        return
    try:
        proc.send_signal(signal.SIGTERM)
    except OSError:
        return
    try:
        proc.wait(timeout=grace)
    except subprocess.TimeoutExpired:
        proc.kill()
        proc.wait(timeout=5)


def http_json(method, url, payload=None, timeout=5):
    data = json.dumps(payload).encode("utf-8") if payload is not None else None
    headers = {"Content-Type": "application/json"} if data is not None else {}
    req = urllib.request.Request(url, data=data, headers=headers, method=method)
    opener = urllib.request.build_opener(urllib.request.ProxyHandler({}))
    with opener.open(req, timeout=timeout) as resp:
        body = resp.read()
        return resp.status, json.loads(body.decode("utf-8")) if body else {}


def verify_probe_contract(probe, manifest, timeout=5):
    out = subprocess.check_output([str(probe), "--contract"], text=True, timeout=timeout)
    contract = json.loads(out)
    require(contract.get("probe_schema") == 1
            and manifest["protocol"] in contract.get("protocols", [])
            and manifest["directory_protocol"] in contract.get("directory_protocols", [])
            and manifest["owner_claim"] in contract.get("owner_claims", [])
            and manifest["directory_api"] == contract.get("directory_api"),
            "Packaged probe contract does not match release manifest")


def run_smoke(bundle, sha256, commit, probe, timeout=120):
    deadline = time.monotonic() + timeout
    with tempfile.TemporaryDirectory(prefix="smallarena-release-smoke-") as tmp:
        root = Path(tmp)
        extracted = root / "release"
        manifest = verify(bundle, sha256, commit, extracted)
        verify_probe_contract(probe, manifest, timeout=remaining(deadline, cap=10))

        http_port = free_tcp_port()
        game_port = free_udp_port()
        directory_url = f"http://127.0.0.1:{http_port}"
        token = secrets.token_hex(32)
        db_path = root / "smoke-auth.db"
        server_log = root / "dedicated-server.log"

        dir_env = dict(os.environ)
        dir_env["ROOM_DIRECTORY_ADDR"] = f"127.0.0.1:{http_port}"
        dir_env["ROOM_DIRECTORY_AUTH_TOKEN"] = token
        dir_env["AUTH_DB_PATH"] = str(db_path)

        srv_env = dict(os.environ)
        srv_env["SMALLARENA_DIRECTORY_TOKEN"] = token

        dir_proc = None
        srv_proc = None
        try:
            dir_proc = subprocess.Popen(
                [str(extracted / DIRECTORY)],
                cwd=str(extracted / "directory"),
                env=dir_env,
                stdout=subprocess.DEVNULL,
                stderr=subprocess.DEVNULL,
            )
            # Wait for Directory /healthz.
            while True:
                require(dir_proc.poll() is None, "Packaged Directory exited before readiness")
                try:
                    status, body = http_json("GET", directory_url + "/healthz", timeout=remaining(deadline, cap=2))
                    if status == 200 and body.get("status") == "ok":
                        break
                except (OSError, urllib.error.URLError, ValueError):
                    time.sleep(min(0.25, remaining(deadline)))

            username = "smoke_" + secrets.token_hex(4)
            password = "smoke-test-passphrase-" + secrets.token_hex(8)
            status, _ = http_json("POST", directory_url + "/v1/auth/register",
                                  {"username": username, "password": password, "displayName": "Smoke"},
                                  timeout=remaining(deadline, cap=5))
            require(status in (200, 201), "Failed to register synthetic smoke account")
            print("Smoke: Directory ready and synthetic account registered", flush=True)

            probe_cfg = root / "probe.json"
            probe_cfg.write_text(json.dumps({
                "url": directory_url,
                "username": username,
                "password": password,
                "gameHost": "127.0.0.1",
                "gamePort": game_port,
            }), encoding="utf-8")

            srv_proc = subprocess.Popen(
                [
                    str(extracted / SERVER),
                    "-batchmode", "-nographics", "--dedicated-server",
                    "--port", str(game_port),
                    "--public-host", "127.0.0.1",
                    "--room-code", "SMK234",
                    "--room-name", "Release Smoke",
                    "--max-players", "4",
                    "--directory-url", directory_url,
                    "-logFile", str(server_log),
                ],
                cwd=str(extracted / "server"),
                env=srv_env,
                stdout=subprocess.DEVNULL,
                stderr=subprocess.DEVNULL,
            )

            # Retry only on exit code 2 (no_available_rooms) while Dedicated Server completes initial registration.
            while True:
                require(dir_proc.poll() is None, "Packaged Directory exited during smoke")
                require(srv_proc.poll() is None, "Packaged Dedicated Server exited during smoke")
                probe_budget = int(remaining(deadline, cap=55))
                if probe_budget < 5:
                    raise TimeoutError("Insufficient smoke time for the admission probe")
                result = subprocess.run(
                    [str(probe), "--allow-loopback-http", "--timeout", str(probe_budget),
                     str(probe_cfg), str(extracted / "manifest.json")],
                    timeout=remaining(deadline, cap=probe_budget + 10),
                )
                if result.returncode == 0:
                    break
                if result.returncode == 2:
                    time.sleep(min(1.0, remaining(deadline)))
                    continue
                raise RuntimeError(f"Packaged admission probe failed with exit code {result.returncode}")

            # Verify room cleanup and ongoing service health after voluntary leave.
            require(srv_proc.poll() is None and dir_proc.poll() is None, "Services did not remain healthy after probe")
            status, rooms = http_json("GET", directory_url + "/v1/rooms", timeout=remaining(deadline, cap=5))
            require(status == 200 and rooms.get("rooms") == [], "Smoke left unexpected public rooms")
            status, health = http_json("GET", directory_url + "/healthz", timeout=remaining(deadline, cap=5))
            require(status == 200 and health.get("status") == "ok", "Directory unhealthy after smoke")
            print("Smoke: admission, voluntary leave and Directory health confirmed", flush=True)
        finally:
            try:
                terminate_process(srv_proc, grace=10)
            finally:
                terminate_process(dir_proc, grace=5)
            require(srv_proc is None or srv_proc.poll() is not None, "Dedicated Server failed teardown")
            require(dir_proc is None or dir_proc.poll() is not None, "Directory failed teardown")
    print("Isolated Linux release artifact smoke gate verified")


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("--bundle", required=True, type=Path)
    parser.add_argument("--sha256", required=True)
    parser.add_argument("--commit", required=True)
    parser.add_argument("--probe", required=True, type=Path)
    parser.add_argument("--timeout", type=int, default=120)
    parsed = parser.parse_args()
    run_smoke(parsed.bundle, parsed.sha256, parsed.commit, parsed.probe, parsed.timeout)
