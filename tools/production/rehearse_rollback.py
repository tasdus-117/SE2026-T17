"""Exercise rollback with the downloaded player on a disposable CI Linux runner."""
import argparse
import json
import os
import pwd
import secrets
import sqlite3
import subprocess
import tempfile
import time
from contextlib import closing
from pathlib import Path

import deploy
from release import DIRECTORY, SERVER, digest, require, verify, verify_artifact
from smoke_release import free_tcp_port, free_udp_port, http_json, remaining


def dump_service_status(services, secrets_to_redact=()):
    for service in services:
        res = subprocess.run(["systemctl", "status", "--no-pager", "-n", "20", service],
                             text=True, capture_output=True, timeout=10)
        text = (res.stdout or "") + (res.stderr or "")
        for secret in secrets_to_redact:
            if secret:
                text = text.replace(secret, "[redacted]")
        print(f"=== {service} status (rc={res.returncode}) ===\n{text}", flush=True)


def choose_secure_base():
    for candidate in ("/var/lib", "/srv", "/opt"):
        path = Path(candidate)
        try:
            deploy.secure_path(path, directory=True)
            return path
        except (OSError, ValueError):
            continue
    raise RuntimeError("No root-owned non-group-writable base directory available for rehearsal")


def rehearsal(artifact, commit, user):
    require(os.geteuid() == 0 and os.environ.get("RUNNER_ENVIRONMENT") == "github-hosted",
            "Rollback rehearsal requires a disposable GitHub-hosted Linux runner")
    account = pwd.getpwnam(user)
    require(account.pw_uid > 0, "Rehearsal services require an unprivileged user")
    manifest = verify_artifact(artifact, commit)
    base = choose_secure_base()
    with tempfile.TemporaryDirectory(prefix="smallarena-audit-", dir=str(base)) as tmp:
        root = Path(tmp)
        root.chmod(0o755)
        deploy.ROOT = root
        deploy.SERVICES = (root.name + "-directory.service", root.name + "-server.service")
        units = [Path("/run/systemd/system") / service for service in deploy.SERVICES]
        releases = root / "releases"
        releases.mkdir(mode=0o755)
        installed = releases / commit
        bundle = artifact / "deployment.tar.gz"
        verify(bundle, digest(bundle), commit, installed)
        installed.chmod(0o755)
        for item in installed.rglob("*"):
            if item.is_dir():
                item.chmod(0o755)
        # 1) Verify signed deployment authorization (valid + tampered/expired rejection) using disposable RSA key.
        auth_dir = root / "auth-rehearsal"
        auth_dir.mkdir(mode=0o700)
        priv_key, pub_key, sig_path = auth_dir / "key.pem", auth_dir / "pub.pem", auth_dir / "auth.sig"
        subprocess.run(["/usr/bin/openssl", "genpkey", "-algorithm", "RSA", "-pkeyopt", "rsa_keygen_bits:2048", "-out", str(priv_key)],
                       check=True, capture_output=True, timeout=15)
        subprocess.run(["/usr/bin/openssl", "pkey", "-in", str(priv_key), "-pubout", "-out", str(pub_key)],
                       check=True, capture_output=True, timeout=10)
        pub_key.chmod(0o644)
        bundle_sha = digest(bundle)
        expiry = str(int(time.time()) + 120)
        payload = f"smallarena-production-v1\n999\n{commit}\n{bundle_sha}\n{expiry}\n".encode("ascii")
        subprocess.run(["/usr/bin/openssl", "dgst", "-sha256", "-sign", str(priv_key), "-out", str(sig_path)],
                       input=payload, check=True, capture_output=True, timeout=10)
        orig_trust = deploy.TRUST_KEY
        try:
            deploy.TRUST_KEY = pub_key
            deploy.authorized("999", commit, bundle_sha, expiry, sig_path)
            for bad in (("998", commit, bundle_sha, expiry), ("999", "0" * 40, bundle_sha, expiry),
                        ("999", commit, "0" * 64, expiry), ("999", commit, bundle_sha, "1")):
                try:
                    deploy.authorized(*bad, sig_path)
                except ValueError:
                    pass
                else:
                    raise RuntimeError("Tampered or expired authorization unexpectedly accepted")
        finally:
            deploy.TRUST_KEY = orig_trust

        # 2) Verify tampered bundle rejection fail-closed.
        tampered = auth_dir / "tampered.tar.gz"
        raw = bytearray(bundle.read_bytes())
        raw[-1] ^= 0xFF
        tampered.write_bytes(raw)
        try:
            verify(tampered, bundle_sha, commit)
        except ValueError:
            pass
        else:
            raise RuntimeError("Tampered release bundle unexpectedly passed verification")

        # 3) Verify installed probe checksum and --contract compatibility gate (fail-closed on mismatch).
        probe_dir = root / "probe-bin"
        probe_dir.mkdir(mode=0o755)
        installed_probe = probe_dir / "admission-probe"
        installed_probe.write_bytes((artifact / "admission-probe").read_bytes())
        installed_probe.chmod(0o755)
        probe_sha = digest(installed_probe)
        orig_probe_dir, orig_probe = deploy.PROBE_DIR, deploy.PROBE
        try:
            deploy.PROBE_DIR, deploy.PROBE = probe_dir, installed_probe
            probe_cfg = {"probe": str(installed_probe), "probe_sha256": probe_sha}
            orig_contract = deploy.probe_contract
            try:
                deploy.probe_contract = lambda p, timeout=5: json.loads(
                    subprocess.check_output([str(p), "--contract"], text=True, timeout=timeout))
                require(deploy.select_probe(probe_cfg, manifest) == installed_probe, "Probe contract selection failed")
                for bad_cfg, bad_manifest in (
                    ({"probe": str(installed_probe), "probe_sha256": "0" * 64}, manifest),
                    (probe_cfg, {**manifest, "protocol": manifest["protocol"] + 1}),
                ):
                    try:
                        deploy.select_probe(bad_cfg, bad_manifest)
                    except ValueError:
                        pass
                    else:
                        raise RuntimeError("Incompatible or tampered probe unexpectedly accepted")
            finally:
                deploy.probe_contract = orig_contract
        finally:
            deploy.PROBE_DIR, deploy.PROBE = orig_probe_dir, orig_probe
        print("Rehearsal: RSA authorization, tamper rejection and probe contract gate verified", flush=True)

        deploy.secure_release(installed)
        deploy.activate("current", installed)
        state = root / "state"
        state.mkdir(mode=0o700)
        os.chown(state, account.pw_uid, account.pw_gid)
        database = state / "audit.db"
        port = free_tcp_port()
        url = f"http://127.0.0.1:{port}"
        token = secrets.token_hex(32)

        def health(_, target):
            deadline = time.monotonic() + 30
            last_error = "readiness timeout"
            while True:
                try:
                    for service, binary in zip(deploy.SERVICES, (DIRECTORY, SERVER)):
                        state_out = deploy.command("systemctl", "is-active", service, timeout=remaining(deadline, 5))
                        require(state_out == "active", f"{service} state={state_out}")
                        pid = deploy.command("systemctl", "show", "-p", "MainPID", "--value", service, timeout=remaining(deadline, 5))
                        require(pid.isdecimal() and int(pid) > 0 and Path("/proc", pid, "exe").resolve() == target / binary,
                                f"Rehearsal service is not running the active release: {service} (pid={pid})")
                    status, response = http_json("GET", url + "/healthz", timeout=remaining(deadline, 2))
                    require(status == 200 and response.get("status") == "ok", "Rehearsal Directory is unhealthy")
                    return
                except (OSError, ValueError, TimeoutError, subprocess.SubprocessError) as exc:
                    last_error = str(exc)
                    left = deadline - time.monotonic()
                    if left <= 0:
                        dump_service_status(deploy.SERVICES, (token,))
                        raise RuntimeError("Rehearsal health failed: " + last_error) from exc
                    time.sleep(min(0.3, left))

        deploy.health = health  # Loopback health here; the mandatory release smoke runs authenticated KCP.
        try:
            for unit, program, env_lines in zip(
                units,
                (DIRECTORY, f"{SERVER} -batchmode -nographics --dedicated-server --port {free_udp_port()} "
                            f"--public-host 127.0.0.1 --directory-url {url} -logFile {state}/server.log"),
                ([f"ROOM_DIRECTORY_ADDR=127.0.0.1:{port}", f"ROOM_DIRECTORY_AUTH_TOKEN={token}", f"AUTH_DB_PATH={database}"],
                 [f"SMALLARENA_DIRECTORY_TOKEN={token}"]),
            ):
                env_block = "\n".join(f"Environment={line}" for line in env_lines)
                unit.write_text(f"[Service]\nType=exec\nUser={account.pw_name}\nGroup={account.pw_gid}\n{env_block}\n"
                                f"WorkingDirectory={root}/current/{program.split('/', 1)[0]}\n"
                                f"ExecStart={root}/current/{program}\nTimeoutStopSec=30\n")
                unit.chmod(0o644)
            deploy.command("systemctl", "daemon-reload", timeout=15)
            deploy.start()
            health({}, installed)
            print("Rehearsal: baseline activated and healthy", flush=True)
            status, _ = http_json("POST", url + "/v1/auth/register",
                                  {"username": "rollback_actor", "displayName": "Rollback",
                                   "password": "audit-only-" + secrets.token_hex(12)})
            require(status in (200, 201), f"Rehearsal account registration failed (status={status})")
            print("Rehearsal: synthetic account persisted", flush=True)

            # Inject a candidate with no executable. It is never a verified or uploadable artifact.
            broken = root / "broken"
            broken.mkdir(mode=0o755)
            candidate = releases / ("0" * 40)
            journal = root / "deployment-pending.json"
            backup = root / "backup.db"
            try:
                deploy.transaction({}, installed, candidate, broken, database, backup, manifest["migrations"], journal)
            except (subprocess.CalledProcessError, RuntimeError, OSError):
                pass
            else:
                raise RuntimeError("Broken candidate unexpectedly started")
            require(deploy.release_path("current") == installed and not candidate.exists() and not journal.exists(),
                    "Rollback did not restore the previous release and clear the pending state")
            health({}, installed)
            for path in (backup, database):
                with closing(sqlite3.connect(path.as_uri() + "?mode=ro", uri=True)) as db:
                    require(db.execute("SELECT COUNT(*) FROM users WHERE username = ?", ("rollback_actor",)).fetchone() == (1,),
                            "Rollback or backup lost the synthetic account")
            print("Disposable systemd rehearsal: activation, failed candidate, rollback and SQLite backup verified", flush=True)
        except Exception:
            dump_service_status(deploy.SERVICES, (token,))
            raise
        finally:
            try:
                deploy.stop()
            finally:
                for unit in units:
                    unit.unlink(missing_ok=True)
                deploy.command("systemctl", "daemon-reload", timeout=15)


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("--artifact", required=True, type=Path)
    parser.add_argument("--commit", required=True)
    parser.add_argument("--user", required=True)
    args = parser.parse_args()
    try:
        rehearsal(args.artifact.resolve(), args.commit, args.user)
    except Exception as exc:
        print(f"::error::Rollback rehearsal failed ({type(exc).__name__}): {exc}", flush=True)
        raise
