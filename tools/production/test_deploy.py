"""Run on Linux with isolated temporary paths and simulated service operations."""
from contextlib import closing
import os
import tempfile
import unittest
from pathlib import Path
from unittest.mock import patch

if os.name == "posix":
    import deploy


@unittest.skipUnless(os.name == "posix", "Linux deployment semantics required")
class DeploymentTests(unittest.TestCase):
    def test_backup_persists_accounts_and_revisions(self):
        import sqlite3
        with tempfile.TemporaryDirectory() as temporary:
            database = Path(temporary) / "auth.db"
            backup = Path(temporary) / "backup.db"
            with closing(sqlite3.connect(database)) as connection:
                connection.executescript("CREATE TABLE schema_migrations(version INTEGER); "
                                         "INSERT INTO schema_migrations VALUES(1); "
                                         "CREATE TABLE settings(id TEXT, revision INTEGER); "
                                         "INSERT INTO settings VALUES('A', 7), ('B', 9);")
            deploy.backup(database, backup, {"001_init.sql": "hash"})
            with closing(sqlite3.connect(backup)) as connection:
                self.assertEqual(connection.execute("SELECT * FROM settings ORDER BY id").fetchall(),
                                 [("A", 7), ("B", 9)])
            with self.assertRaises(ValueError):
                deploy.backup(database, backup.with_name("incompatible.db"), {"002_other.sql": "hash"})

    def test_interrupted_activation_recovery_and_failed_recovery(self):
        with tempfile.TemporaryDirectory() as temporary:
            root = Path(temporary)
            old = root / "releases" / ("a" * 40)
            candidate = root / "releases" / ("b" * 40)
            old.mkdir(parents=True)
            candidate.mkdir()
            (root / "current").symlink_to(candidate)
            journal = {"old": old.name, "candidate": candidate.name, "previous": None, "phase": "pending"}
            calls = []
            with patch.object(deploy, "ROOT", root), patch.object(deploy, "secure_path"), patch.object(deploy, "stop", side_effect=lambda: calls.append("stop")), patch.object(deploy, "start", side_effect=lambda: calls.append("start")), patch.object(deploy, "health", side_effect=RuntimeError("unhealthy")):
                with self.assertRaises(RuntimeError):
                    deploy.recover({}, journal)
                self.assertTrue(candidate.exists())
                self.assertEqual((root / "current").resolve(), old)
            with patch.object(deploy, "ROOT", root), patch.object(deploy, "secure_path"), patch.object(deploy, "stop", side_effect=lambda: calls.append("stop")), patch.object(deploy, "start", side_effect=lambda: calls.append("start")), patch.object(deploy, "health", side_effect=lambda config, path: calls.append(path.name)):
                deploy.recover({}, journal)
                self.assertFalse(candidate.exists())
                self.assertEqual(calls[-3:], ["stop", "start", old.name])

    def test_transaction_success_start_failure_health_failure_and_rollback_failure(self):
        for failure in ("none", "start", "health", "rollback"):
            with self.subTest(failure=failure), tempfile.TemporaryDirectory() as temporary:
                root = Path(temporary)
                old = root / "releases" / ("a" * 40)
                old.mkdir(parents=True)
                candidate = old.parent / ("b" * 40)
                extracted = root / "prepared"
                extracted.mkdir()
                (root / "current").symlink_to(old)
                journal = root / "pending.json"
                database = root / "auth.db"
                database.write_bytes(b"persistent")
                starts = []
                def start():
                    starts.append(1)
                    if failure == "start" and len(starts) == 1:
                        raise RuntimeError("start failed")
                def health(config, path):
                    if failure in ("health", "rollback") and path == candidate:
                        raise RuntimeError("candidate unhealthy")
                    if failure == "rollback" and path == old:
                        raise RuntimeError("rollback unhealthy")
                with patch.object(deploy, "ROOT", root), patch.object(deploy, "secure_path"), patch.object(deploy, "stop"), patch.object(deploy, "start", side_effect=start), patch.object(deploy, "health", side_effect=health), patch.object(deploy, "backup"):
                    args = ({}, old, candidate, extracted, database, root / "backup", {}, journal)
                    if failure == "none":
                        deploy.transaction(*args)
                        self.assertEqual((root / "current").resolve(), candidate)
                        self.assertEqual((root / "previous").resolve(), old)
                    else:
                        with self.assertRaises(RuntimeError):
                            deploy.transaction(*args)
                        self.assertEqual((root / "current").resolve(), old)
                    self.assertEqual(journal.exists(), failure == "rollback")
                    self.assertEqual(database.read_bytes(), b"persistent")

    def test_incompatible_release_requires_explicit_recovery_plan(self):
        old = dict(directory_api="v1", directory_protocol=5, owner_claim=2, migrations={"001_init.sql": "hash"})
        deploy.compatible(old, dict(old))
        for change in (dict(directory_protocol=6), dict(owner_claim=3), dict(migrations={"001_init.sql": "different"})):
            with self.assertRaises(ValueError):
                deploy.compatible(old, dict(old, **change))

    def test_real_schema_backup_and_disk_exhaustion(self):
        import sqlite3
        from types import SimpleNamespace
        from release import digest
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp)
            database = root / "auth.db"
            migrations = Path(__file__).resolve().parents[2] / "services/room-directory/internal/auth/migrations"
            scripts = sorted(migrations.glob("*.sql"))
            with closing(sqlite3.connect(database)) as connection:
                connection.execute("CREATE TABLE schema_migrations(version INTEGER PRIMARY KEY, applied_at INTEGER NOT NULL)")
                for script in scripts:
                    connection.executescript(script.read_text())
                    connection.execute("INSERT INTO schema_migrations VALUES (?,0)", (int(script.name.split("_")[0]),))
                connection.execute("INSERT INTO users(id,username,display_name,password_hash,created_at,updated_at) VALUES ('a','a','A','synthetic',0,0)")
                connection.execute("INSERT INTO user_settings VALUES ('a','{}',7,1,0)")
                connection.commit()
            backup = root / "backup.sqlite"
            deploy.backup(database, backup, {p.name: digest(p) for p in scripts})
            with closing(sqlite3.connect(database)) as connection:
                connection.execute("UPDATE user_settings SET revision=8")
                connection.commit()
            with closing(sqlite3.connect(backup)) as connection:
                self.assertEqual(connection.execute("SELECT revision FROM user_settings").fetchone(), (7,))
            with closing(sqlite3.connect(database)) as connection:
                self.assertEqual(connection.execute("SELECT revision FROM user_settings").fetchone(), (8,))
            with patch.object(deploy.shutil, "disk_usage", return_value=SimpleNamespace(free=1)):
                with self.assertRaises(ValueError):
                    deploy.ensure_space(root, 20)

    def test_signed_authorization_rejects_tampering_and_expiry(self):
        import subprocess
        import time
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp)
            key, pub, sig = (root / n for n in ("key", "pub", "sig"))
            subprocess.run(["openssl", "genpkey", "-algorithm", "RSA", "-pkeyopt", "rsa_keygen_bits:2048", "-out", key], check=True, capture_output=True)
            subprocess.run(["openssl", "pkey", "-in", key, "-pubout", "-out", pub], check=True)
            expiry = str(int(time.time()) + 120)
            payload = f"smallarena-production-v1\n123\n{'a'*40}\n{'b'*64}\n{expiry}\n".encode()
            subprocess.run(["openssl", "dgst", "-sha256", "-sign", key, "-out", sig], input=payload, check=True)
            with patch.object(deploy, "TRUST_KEY", pub), patch.object(deploy, "secure_path"):
                deploy.authorized("123", "a"*40, "b"*64, expiry, sig)
                for run, commit, checksum, deadline in (("124", "a"*40, "b"*64, expiry),
                     ("123", "c"*40, "b"*64, expiry), ("123", "a"*40, "c"*64, expiry),
                     ("123", "a"*40, "b"*64, "1")):
                    with self.assertRaises(ValueError):
                        deploy.authorized(run, commit, checksum, deadline, sig)

    def test_invalid_authorization_cannot_extract_or_recover(self):
        import json
        from release import digest
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp)
            stage = root / "stage"
            (stage / "123").mkdir(parents=True)
            (stage / "123/authorization.sig").write_bytes(b"invalid")
            (stage / "123/deployment.tar.gz").write_bytes(b"untrusted")
            db, probe, credentials, config = [root / n for n in ("db", "probe", "credentials", "config")]
            for item in (db, probe, credentials):
                item.write_bytes(b"synthetic")
                item.chmod(0o700)
            config.write_text(json.dumps(dict(database=str(db), https_health="https://example.test/healthz",
                probe=str(probe), probe_sha256=digest(probe))))
            (root / "deployment-pending.json").write_text("{}")
            with patch.object(deploy, "ROOT", root), patch.object(deploy, "STAGING", stage), patch.object(deploy, "CONFIG", config), patch.object(deploy, "PROBE", probe), patch.object(deploy, "PROBE_CREDENTIALS", credentials), patch.object(deploy.os, "geteuid", return_value=0), patch.object(deploy.os, "umask"), patch.object(deploy, "secure_path"), patch.object(deploy, "open_lock", side_effect=lambda p: p.open("a+")), patch.object(deploy, "authorized", side_effect=ValueError("bad signature")), patch.object(deploy, "verify") as verify, patch.object(deploy, "recover") as recover, patch.object(deploy, "stop") as stop:
                with self.assertRaises(ValueError):
                    deploy.deploy("123", "a"*40, "b"*64, "1")
                verify.assert_not_called()
                recover.assert_not_called()
                stop.assert_not_called()

    def test_privileged_paths_and_journal_traversal(self):
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp)
            link = root / "lock"
            link.symlink_to("/etc/passwd")
            with self.assertRaises(OSError):
                deploy.open_lock(link)
            with self.assertRaises(ValueError):
                deploy.secure_path(root, directory=True)
            with self.assertRaises(ValueError):
                deploy.journal_targets({"old": "a"*40, "candidate": "../escape", "previous": None, "phase": "pending"})

    def test_recovery_at_commit_boundaries_preserves_previous(self):
        for phase in ("pending", "committed"):
            for changed in (False, True):
                with self.subTest(phase=phase, changed=changed), tempfile.TemporaryDirectory() as tmp:
                    root = Path(tmp)
                    old, candidate, previous = [root / "releases" / (ch*40) for ch in "abc"]
                    for path in (old, candidate, previous):
                        path.mkdir(parents=True)
                    (root / "current").symlink_to(candidate)
                    (root / "previous").symlink_to(old if changed else previous)
                    journal = {"old": old.name, "candidate": candidate.name, "previous": previous.name, "phase": phase}
                    with patch.object(deploy, "ROOT", root), patch.object(deploy, "secure_path"), patch.object(deploy, "stop"), patch.object(deploy, "start"), patch.object(deploy, "health"):
                        for _ in range(2):
                            deploy.recover({}, journal)
                            self.assertEqual((root / "current").resolve(), candidate if phase == "committed" else old)
                            self.assertEqual((root / "previous").resolve(), old if phase == "committed" else previous)

    def test_exclusive_lock(self):
        import fcntl
        with tempfile.TemporaryDirectory() as temporary:
            lock = Path(temporary) / "lock"
            with lock.open("a") as first, lock.open("a") as second:
                fcntl.flock(first, fcntl.LOCK_EX | fcntl.LOCK_NB)
                with self.assertRaises(BlockingIOError):
                    fcntl.flock(second, fcntl.LOCK_EX | fcntl.LOCK_NB)

    def test_versioned_probe_lifecycle_and_rollback_compatibility(self):
        import json
        from release import digest
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp)
            p13 = root / "admission-probe-p13"
            p14 = root / "admission-probe-p14"
            outside = root / "untrusted" / "probe"
            outside.parent.mkdir()
            for item in (p13, p14, outside):
                item.write_bytes(b"probe-" + item.name.encode())
                item.chmod(0o755)
            m13 = dict(protocol=13, directory_protocol=5, owner_claim=2, directory_api="v1")
            m14 = dict(protocol=14, directory_protocol=5, owner_claim=2, directory_api="v1")
            single_cfg = dict(probe=str(p13), probe_sha256=digest(p13))
            versioned_cfg = dict(probes={
                "13": dict(path=str(p13), sha256=digest(p13)),
                "14": dict(path=str(p14), sha256=digest(p14)),
            })
            def fake_contract(probe, timeout=5):
                proto = 14 if probe.name.endswith("p14") else 13
                return dict(probe_schema=1, protocols=[proto], directory_protocols=[5], owner_claims=[2], directory_api="v1")
            with patch.object(deploy, "PROBE_DIR", root), patch.object(deploy, "PROBE", p13), patch.object(deploy, "secure_path"), patch.object(deploy, "probe_contract", side_effect=fake_contract):
                self.assertEqual(deploy.select_probe(single_cfg, m13), p13)
                # Single p13 probe rejects p14 candidate fail-closed.
                with self.assertRaises(ValueError):
                    deploy.select_probe(single_cfg, m14)
                # Versioned config resolves p13 for rollback and p14 for candidate.
                self.assertEqual(deploy.select_probe(versioned_cfg, m13), p13)
                self.assertEqual(deploy.select_probe(versioned_cfg, m14), p14)
                # Untrusted probe path outside PROBE_DIR is rejected.
                bad_path_cfg = dict(probes={"13": dict(path=str(outside), sha256=digest(outside))})
                with self.assertRaises(ValueError):
                    deploy.select_probe(bad_path_cfg, m13)
                # Checksum mismatch is rejected.
                bad_hash_cfg = dict(probes={"13": dict(path=str(p13), sha256="0" * 64)})
                with self.assertRaises(ValueError):
                    deploy.select_probe(bad_hash_cfg, m13)

    def test_health_enforces_remaining_time_budget_on_slow_systemctl(self):
        import json
        import subprocess
        import time
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp)
            rel = root / "releases" / ("a" * 40)
            rel.mkdir(parents=True)
            (rel / "manifest.json").write_text(json.dumps(dict(
                protocol=13, directory_protocol=5, owner_claim=2, directory_api="v1")))
            observed_timeouts = []
            def slow_cmd(*args, timeout=90):
                observed_timeouts.append(timeout)
                time.sleep(min(timeout, 0.25))
                raise subprocess.TimeoutExpired(args, timeout)
            with patch.object(deploy, "secure_path"), patch.object(deploy, "select_probe", return_value=root / "probe"), patch.object(deploy, "command", side_effect=slow_cmd), patch.object(deploy.syslog, "syslog"):
                start = time.monotonic()
                with self.assertRaises(RuntimeError):
                    deploy.health({"https_health": "https://example.test/healthz"}, rel, timeout=0.6, probe_timeout=10)
                elapsed = time.monotonic() - start
                self.assertLess(elapsed, 1.5)
                self.assertTrue(observed_timeouts)
                self.assertTrue(all(0 < t <= 0.6 for t in observed_timeouts))

    def test_hf02_gameplay_readiness_retries_exit_2_respects_deadline_and_fails_closed(self):
        import io
        import json
        import socket
        import subprocess
        from types import SimpleNamespace

        class VirtualClock:
            def __init__(self, now=1000.0):
                self.now = float(now)

            def monotonic(self):
                return self.now

            def sleep(self, seconds):
                self.now += max(0.0, float(seconds))

        class GoAuthThrottleModel:
            """Faithful model of services/room-directory/internal/auth/throttle.go (5 logins/IP/60s, incl. successes)."""
            def __init__(self, pre_existing_logins=0, window_start=1000.0):
                self.count = pre_existing_logins
                self.expires = window_start + 60.0 if pre_existing_logins > 0 else 0.0

            def login_allowed(self, now):
                if self.count > 0 and now >= self.expires:
                    self.count = 0
                if self.count >= 5:
                    return False
                if self.count == 0:
                    self.expires = now + 60.0
                self.count += 1
                return True

        def assert_valid_probe_cli(cmd, kwargs):
            idx = cmd.index("--timeout") + 1
            val = int(cmd[idx])
            self.assertTrue(5 <= val <= 60, f"Invalid probe --timeout {val} (contract is [5, 60])")
            self.assertGreaterEqual(kwargs["timeout"], val + deploy.PROBE_CLEANUP_MARGIN - 1e-6)
            return val

        # 0) Direct compute_probe_timeouts contract boundaries
        self.assertIsNone(deploy.compute_probe_timeouts(0.0))
        self.assertIsNone(deploy.compute_probe_timeouts(4.9))
        self.assertIsNone(deploy.compute_probe_timeouts(5.0))
        self.assertIsNone(deploy.compute_probe_timeouts(7.99))
        self.assertEqual(deploy.compute_probe_timeouts(8.0), (5, 8.0))
        self.assertEqual(deploy.compute_probe_timeouts(8.9), (5, 8.9))
        self.assertEqual(deploy.compute_probe_timeouts(120.0, probe_timeout=65), (60, 65.0))

        # 0b) Real Linux /proc/<pid>/fd + /proc/<pid>/net/udp listener check
        with socket.socket(socket.AF_INET, socket.SOCK_DGRAM) as sock:
            sock.bind(("127.0.0.1", 0))
            port = sock.getsockname()[1]
            self.assertTrue(deploy._pid_listens_udp_port(os.getpid(), port))

        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp)
            rel = root / "releases" / ("a" * 40)
            rel.mkdir(parents=True)
            (rel / "manifest.json").write_text(json.dumps(dict(
                protocol=13, directory_protocol=5, owner_claim=2, directory_api="v1")))
            cfg = {"https_health": "https://example.test/healthz"}

            # 1) Delayed Dedicated Server readiness (15s and 40s) with pre-existing login + Go throttle -> PASS, no 429!
            for udp_ready_at, room_ready_at, pre_logins in ((12.0, 15.0, 0), (35.0, 40.0, 1)):
                with self.subTest(udp_ready_at=udp_ready_at, room_ready_at=room_ready_at, pre_logins=pre_logins):
                    clock = VirtualClock(1000.0)
                    throttle = GoAuthThrottleModel(pre_existing_logins=pre_logins, window_start=1000.0)
                    probe_calls = []

                    def fake_run(cmd, **kwargs):
                        val = assert_valid_probe_cli(cmd, kwargs)
                        probe_calls.append((clock.now - 1000.0, val))
                        if not throttle.login_allowed(clock.now):
                            return SimpleNamespace(returncode=1)  # HTTP 429 -> non-retryable failure!
                        clock.now += 0.5
                        return SimpleNamespace(returncode=0 if (clock.now - 1000.0) >= room_ready_at else 2)

                    buf = io.StringIO()
                    with patch.object(deploy, "secure_path"), \
                         patch.object(deploy, "select_probe", return_value=root / "probe"), \
                         patch.object(deploy, "_read_probe_game_port", return_value=7777), \
                         patch.object(deploy, "_pid_listens_udp_port", side_effect=lambda p, pt: (clock.now - 1000.0) >= udp_ready_at), \
                         patch.object(deploy, "_check_services_and_http", return_value=("ok", {deploy.SERVICES[1]: 4242})), \
                         patch.object(deploy.time, "monotonic", side_effect=clock.monotonic), \
                         patch.object(deploy.time, "sleep", side_effect=clock.sleep), \
                         patch.object(deploy.subprocess, "run", side_effect=fake_run), \
                         patch.object(deploy.syslog, "syslog"), \
                         patch("sys.stdout", buf):
                        deploy.health(cfg, rel, timeout=90.0, probe_timeout=65)
                    self.assertLessEqual(len(probe_calls), deploy.PROBE_MAX_ATTEMPTS)
                    self.assertIn("stage=gameplay_admission status=ok", buf.getvalue())

            # 2) Persistent exit-code-2 until deadline with 1 pre-existing login -> never triggers 429, fails closed!
            clock = VirtualClock(2000.0)
            throttle = GoAuthThrottleModel(pre_existing_logins=1, window_start=2000.0)
            attempts = []

            def always_no_rooms(cmd, **kwargs):
                assert_valid_probe_cli(cmd, kwargs)
                attempts.append(clock.now)
                self.assertTrue(throttle.login_allowed(clock.now), "Must never self-induce HTTP 429!")
                clock.now += 0.5
                return SimpleNamespace(returncode=2)

            with patch.object(deploy, "secure_path"), \
                 patch.object(deploy, "select_probe", return_value=root / "probe"), \
                 patch.object(deploy, "_pid_listens_udp_port", return_value=True), \
                 patch.object(deploy, "_check_services_and_http", return_value=("ok", {deploy.SERVICES[1]: 4242})), \
                 patch.object(deploy.time, "monotonic", side_effect=clock.monotonic), \
                 patch.object(deploy.time, "sleep", side_effect=clock.sleep), \
                 patch.object(deploy.subprocess, "run", side_effect=always_no_rooms), \
                 patch.object(deploy.syslog, "syslog"):
                with self.assertRaisesRegex(RuntimeError, "error=no_available_rooms"):
                    deploy.health(cfg, rel, timeout=90.0, probe_timeout=65)
            self.assertEqual(len(attempts), 4)

            # 3) Non-retryable exit=1 -> immediate fail-closed (1 attempt), SubprocessTimeout, and post-deadline success!
            clock = VirtualClock(3000.0)
            one_call = []
            with patch.object(deploy, "secure_path"), \
                 patch.object(deploy, "select_probe", return_value=root / "probe"), \
                 patch.object(deploy, "_pid_listens_udp_port", return_value=True), \
                 patch.object(deploy, "_check_services_and_http", return_value=("ok", {deploy.SERVICES[1]: 4242})), \
                 patch.object(deploy.time, "monotonic", side_effect=clock.monotonic), \
                 patch.object(deploy.subprocess, "run", side_effect=lambda c, **k: (assert_valid_probe_cli(c, k), one_call.append(1), SimpleNamespace(returncode=1))[2]), \
                 patch.object(deploy.syslog, "syslog"):
                with self.assertRaisesRegex(RuntimeError, "exit_code=1"):
                    deploy.health(cfg, rel, timeout=30.0, probe_timeout=65)
            self.assertEqual(len(one_call), 1)

            # Insufficient budget (< 8s) must NOT spawn probe
            spawned = []
            with patch.object(deploy, "secure_path"), \
                 patch.object(deploy, "select_probe", return_value=root / "probe"), \
                 patch.object(deploy, "_pid_listens_udp_port", return_value=True), \
                 patch.object(deploy, "_check_services_and_http", return_value=("ok", {deploy.SERVICES[1]: 4242})), \
                 patch.object(deploy.subprocess, "run", side_effect=lambda *a, **k: spawned.append(1)), \
                 patch.object(deploy.syslog, "syslog"):
                with self.assertRaisesRegex(RuntimeError, "InsufficientBudget"):
                    deploy.health(cfg, rel, timeout=6.0, probe_timeout=65)
            self.assertEqual(spawned, [])

            # SubprocessTimeout and probe returning 0 AFTER deadline must both fail closed
            with patch.object(deploy, "secure_path"), \
                 patch.object(deploy, "select_probe", return_value=root / "probe"), \
                 patch.object(deploy, "_pid_listens_udp_port", return_value=True), \
                 patch.object(deploy, "_check_services_and_http", return_value=("ok", {deploy.SERVICES[1]: 4242})), \
                 patch.object(deploy.subprocess, "run", side_effect=subprocess.TimeoutExpired("probe", 10)), \
                 patch.object(deploy.syslog, "syslog"):
                with self.assertRaisesRegex(RuntimeError, "SubprocessTimeout"):
                    deploy.health(cfg, rel, timeout=20.0, probe_timeout=65)

            clock = VirtualClock(4000.0)
            def late_ok(cmd, **kwargs):
                assert_valid_probe_cli(cmd, kwargs)
                clock.now += 25.0  # Exceeds 20s deadline!
                return SimpleNamespace(returncode=0)
            with patch.object(deploy, "secure_path"), \
                 patch.object(deploy, "select_probe", return_value=root / "probe"), \
                 patch.object(deploy, "_pid_listens_udp_port", return_value=True), \
                 patch.object(deploy, "_check_services_and_http", return_value=("ok", {deploy.SERVICES[1]: 4242})), \
                 patch.object(deploy.time, "monotonic", side_effect=clock.monotonic), \
                 patch.object(deploy.subprocess, "run", side_effect=late_ok), \
                 patch.object(deploy.syslog, "syslog"):
                with self.assertRaisesRegex(RuntimeError, "DeadlineExceeded"):
                    deploy.health(cfg, rel, timeout=20.0, probe_timeout=65)

            # 4) Safe diagnostics: secret sentinels in exceptions must NEVER appear in stdout, syslog, or raised message!
            secrets_sentinels = ("SECRET_PW_999", "BEARER_TOK_888", "ADMISSION_TICKET_777")
            syslog_msgs = []
            buf = io.StringIO()
            clock = VirtualClock(5000.0)
            with patch.object(deploy, "secure_path"), \
                 patch.object(deploy, "select_probe", return_value=root / "probe"), \
                 patch.object(deploy, "_check_services_and_http", side_effect=OSError(" ".join(secrets_sentinels))), \
                 patch.object(deploy.time, "monotonic", side_effect=clock.monotonic), \
                 patch.object(deploy.time, "sleep", side_effect=clock.sleep), \
                 patch.object(deploy.syslog, "syslog", side_effect=lambda lvl, m: syslog_msgs.append(m)), \
                 patch("sys.stdout", buf):
                with self.assertRaises(RuntimeError) as ctx:
                    deploy.health(cfg, rel, timeout=5.0, probe_timeout=65, retry_interval=2.0)
            combined = buf.getvalue() + "\n" + "\n".join(syslog_msgs) + "\n" + str(ctx.exception)
            for secret in secrets_sentinels:
                self.assertNotIn(secret, combined)

    def test_hf02_r02_process_identity_bounded_http_and_traceback_sanitization(self):
        import io
        import json
        import socket
        import threading
        import time
        import traceback
        from types import SimpleNamespace

        # 0) Real Linux /proc/<pid>/stat starttime parser
        st = deploy._process_start_time(os.getpid())
        self.assertTrue(st.isdecimal() and int(st) > 0)

        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp)
            rel = root / "releases" / ("a" * 40)
            rel.mkdir(parents=True)
            (rel / "manifest.json").write_text(json.dumps(dict(
                protocol=13, directory_protocol=5, owner_claim=2, directory_api="v1")))
            cfg = {"https_health": "https://example.test/healthz"}

            dir_svc, srv_svc = deploy.SERVICES
            id_a = {dir_svc: (100, "1111"), srv_svc: (200, "2222")}
            id_restart = {dir_svc: (100, "1111"), srv_svc: (201, "2299")}
            id_pid_reuse = {dir_svc: (100, "1111"), srv_svc: (200, "9999")}

            # 1) R02-01: Process restart and PID reuse between before-probe and final identity MUST fail closed!
            for label, after_id in (("restart", id_restart), ("pid_reuse", id_pid_reuse)):
                with self.subTest(case=label):
                    seq = iter([("ok", id_a), ("ok", id_a), ("ok", after_id)])
                    with patch.object(deploy, "secure_path"), \
                         patch.object(deploy, "select_probe", return_value=root / "probe"), \
                         patch.object(deploy, "_pid_listens_udp_port", return_value=True), \
                         patch.object(deploy, "_check_services_and_http", side_effect=lambda *a, **k: next(seq)), \
                         patch.object(deploy.subprocess, "run", return_value=SimpleNamespace(returncode=0)), \
                         patch.object(deploy.syslog, "syslog"):
                        with self.assertRaisesRegex(RuntimeError, "error=ProcessRestarted"):
                            deploy.health(cfg, rel, timeout=20.0, probe_timeout=15)

            # 1b) R02-01: Deadline exhausted DURING final identity check -> fails closed with final_deadline!
            now = [1000.0]
            def fake_check(*a, **k):
                # Advance clock past deadline on the 3rd call (final identity check after probe)
                fake_check.calls += 1
                if fake_check.calls == 3:
                    now[0] += 25.0
                return ("ok", id_a)
            fake_check.calls = 0
            with patch.object(deploy, "secure_path"), \
                 patch.object(deploy, "select_probe", return_value=root / "probe"), \
                 patch.object(deploy, "_pid_listens_udp_port", return_value=True), \
                 patch.object(deploy, "_check_services_and_http", side_effect=fake_check), \
                 patch.object(deploy.time, "monotonic", side_effect=lambda: now[0]), \
                 patch.object(deploy.subprocess, "run", return_value=SimpleNamespace(returncode=0)), \
                 patch.object(deploy.syslog, "syslog"):
                with self.assertRaisesRegex(RuntimeError, "stage=final_deadline.*error=DeadlineExceeded"):
                    deploy.health(cfg, rel, timeout=20.0, probe_timeout=15)

            # 2) R02-02: Bounded HTTP health (slow headers, slow body, oversized response) + probe selection budget!
            def run_tcp_stub(handler):
                srv = socket.socket(socket.AF_INET, socket.SOCK_STREAM)
                srv.setsockopt(socket.SOL_SOCKET, socket.SO_REUSEADDR, 1)
                srv.bind(("127.0.0.1", 0))
                srv.listen(2)
                port = srv.getsockname()[1]
                def worker():
                    try:
                        conn, _ = srv.accept()
                        with conn:
                            handler(conn)
                    except OSError:
                        pass
                    finally:
                        srv.close()
                t = threading.Thread(target=worker, daemon=True)
                t.start()
                return f"http://127.0.0.1:{port}/healthz", t

            # 2a) Slow headers
            stop_2a = threading.Event()
            url, t = run_tcp_stub(lambda c: (c.recv(1024), stop_2a.wait(1.0)))
            start = time.monotonic()
            try:
                with self.assertRaisesRegex(deploy.HealthCheckError, "code=deadline_exceeded"):
                    deploy._fetch_health_json(url, time.monotonic() + 0.25)
                self.assertLess(time.monotonic() - start, 0.9)
            finally:
                stop_2a.set()
                t.join(timeout=2.0)

            # 2b) Slow response body
            stop_2b = threading.Event()
            def slow_body(c):
                c.recv(1024)
                c.sendall(b"HTTP/1.1 200 OK\r\nContent-Type: application/json\r\nContent-Length: 20\r\n\r\n{\"stat")
                stop_2b.wait(1.0)
            url, t = run_tcp_stub(slow_body)
            start = time.monotonic()
            try:
                with self.assertRaisesRegex(deploy.HealthCheckError, "code=deadline_exceeded"):
                    deploy._fetch_health_json(url, time.monotonic() + 0.3)
                self.assertLess(time.monotonic() - start, 0.9)
            finally:
                stop_2b.set()
                t.join(timeout=2.0)

            # 2c) Oversized response (> 16 KiB)
            def huge_body(c):
                c.recv(1024)
                body = b'{"status":"' + (b"x" * (deploy.HEALTH_MAX_BYTES + 128)) + b'"}'
                c.sendall(f"HTTP/1.1 200 OK\r\nContent-Length: {len(body)}\r\n\r\n".encode("ascii") + body)
            url, t = run_tcp_stub(huge_body)
            try:
                with self.assertRaisesRegex(deploy.HealthCheckError, "code=oversized"):
                    deploy._fetch_health_json(url, time.monotonic() + 2.0)
            finally:
                t.join(timeout=2.0)

            # 2d) select_probe receives bounded timeout from shared deadline
            seen_probe_timeouts = []
            with patch.object(deploy, "secure_path"), \
                 patch.object(deploy, "select_probe", side_effect=lambda c, m, timeout=5: (seen_probe_timeouts.append(timeout), root / "probe")[1]), \
                 patch.object(deploy, "_pid_listens_udp_port", return_value=True), \
                 patch.object(deploy, "_check_services_and_http", return_value=("ok", id_a)), \
                 patch.object(deploy.subprocess, "run", return_value=SimpleNamespace(returncode=0)), \
                 patch.object(deploy.syslog, "syslog"):
                deploy.health(cfg, rel, timeout=20.0, probe_timeout=15)
            self.assertEqual(len(seen_probe_timeouts), 1)
            self.assertTrue(0 < seen_probe_timeouts[0] <= 5.0)

            # 3) R02-03: Full formatted traceback, stdout, stderr, syslog MUST NOT contain secret sentinels!
            sentinels = ("SECRET_PW_999", "BEARER_TOK_888", "ADMISSION_TICKET_777")
            syslog_msgs = []
            out_buf, err_buf = io.StringIO(), io.StringIO()
            with patch.object(deploy, "secure_path"), \
                 patch.object(deploy, "select_probe", side_effect=ValueError(" ".join(sentinels))), \
                 patch.object(deploy.syslog, "syslog", side_effect=lambda lvl, m: syslog_msgs.append(m)), \
                 patch("sys.stdout", out_buf), patch("sys.stderr", err_buf):
                try:
                    deploy.health(cfg, rel, timeout=5.0)
                    self.fail("Expected RuntimeError")
                except RuntimeError as exc:
                    tb_text = traceback.format_exc()
                    self.assertIsNone(exc.__cause__)
                    self.assertTrue(exc.__suppress_context__)
            all_diag = tb_text + "\n" + out_buf.getvalue() + "\n" + err_buf.getvalue() + "\n" + "\n".join(syslog_msgs)
            for s in sentinels:
                self.assertNotIn(s, all_diag)

    def test_hf03_real_http_https_framing_slow_trickle_and_leak_free(self):
        from contextlib import contextmanager
        import shutil
        import socket
        import ssl
        import struct
        import subprocess
        import threading
        import time

        @contextmanager
        def loopback_server(handler, max_conns=1):
            srv = socket.socket(socket.AF_INET, socket.SOCK_STREAM)
            srv.setsockopt(socket.SOL_SOCKET, socket.SO_REUSEADDR, 1)
            srv.bind(("127.0.0.1", 0))
            srv.listen(4)
            srv.settimeout(0.5)
            port = srv.getsockname()[1]
            stop_evt = threading.Event()
            accepted = []

            def worker():
                handled = 0
                while handled < max_conns and not stop_evt.is_set():
                    try:
                        conn, _ = srv.accept()
                    except socket.timeout:
                        continue
                    except OSError:
                        break
                    accepted.append(conn)
                    handled += 1
                    try:
                        with conn:
                            handler(conn, stop_evt)
                    except OSError:
                        pass

            t = threading.Thread(target=worker, daemon=True)
            t.start()
            try:
                yield f"http://127.0.0.1:{port}/healthz", port
            finally:
                stop_evt.set()
                try:
                    srv.close()
                except OSError:
                    pass
                for c in accepted:
                    try:
                        c.close()
                    except OSError:
                        pass
                t.join(timeout=3.0)
                self.assertFalse(t.is_alive(), "Fixture server thread did not terminate cleanly")

        # 1) Valid HTTP 200 framing modes: small Content-Length (EBADF regression), chunked, Connection: close
        for label, raw_resp in (
            ("content_length", b'HTTP/1.1 200 OK\r\nContent-Length: 15\r\n\r\n{"status":"ok"}'),
            ("chunked", b'HTTP/1.1 200 OK\r\nTransfer-Encoding: chunked\r\n\r\n8\r\n{"status\r\n7\r\n":"ok"}\r\n0\r\n\r\n'),
            ("connection_close", b'HTTP/1.1 200 OK\r\nConnection: close\r\n\r\n{"status":"ok"}'),
        ):
            with self.subTest(valid=label), loopback_server(lambda c, e, r=raw_resp: (c.recv(1024), c.sendall(r))) as (url, _):
                self.assertEqual(deploy._fetch_health_json(url, time.monotonic() + 5.0), {"status": "ok"})

        # 2) Repeated health requests with EXACT zero FD leaks after deterministic teardown
        import gc
        gc.collect()
        fds_before = len(os.listdir("/proc/self/fd"))
        with loopback_server(lambda c, e: (c.recv(1024), c.sendall(b'HTTP/1.1 200 OK\r\nContent-Length: 15\r\n\r\n{"status":"ok"}')), max_conns=8) as (url, _):
            for _ in range(8):
                self.assertEqual(deploy._fetch_health_json(url, time.monotonic() + 5.0), {"status": "ok"})
        gc.collect()
        self.assertEqual(len(os.listdir("/proc/self/fd")), fds_before)

        # 3) Strict HTTP framing rejections (R01-02) + error/redirect responses
        bad_responses = (
            ("empty_body", b"HTTP/1.1 200 OK\r\nContent-Length: 0\r\n\r\n", "code=empty_body"),
            ("malformed_json", b"HTTP/1.1 200 OK\r\nContent-Length: 5\r\n\r\n{bad!", "code=invalid_json"),
            ("bad_status_json", b'HTTP/1.1 200 OK\r\nContent-Length: 17\r\n\r\n{"status":"down"}', "code=invalid_json"),
            ("truncated_cl", b'HTTP/1.1 200 OK\r\nContent-Length: 50\r\n\r\n{"status":"ok"}', "code=truncated"),
            ("truncated_chunked", b'HTTP/1.1 200 OK\r\nTransfer-Encoding: chunked\r\n\r\n8\r\n{"status', "code=truncated"),
            ("te_and_cl", b'HTTP/1.1 200 OK\r\nTransfer-Encoding: chunked\r\nContent-Length: 15\r\n\r\nf\r\n{"status":"ok"}\r\n0\r\n\r\n', "code=protocol_error"),
            ("dup_cl_same", b'HTTP/1.1 200 OK\r\nContent-Length: 15\r\nContent-Length: 15\r\n\r\n{"status":"ok"}', "code=protocol_error"),
            ("dup_cl_conflict", b'HTTP/1.1 200 OK\r\nContent-Length: 15\r\nContent-Length: 20\r\n\r\n{"status":"ok"}', "code=protocol_error"),
            ("neg_cl", b'HTTP/1.1 200 OK\r\nContent-Length: -5\r\n\r\n{"status":"ok"}', "code=protocol_error"),
            ("signed_cl", b'HTTP/1.1 200 OK\r\nContent-Length: +15\r\n\r\n{"status":"ok"}', "code=protocol_error"),
            ("bad_cl", b'HTTP/1.1 200 OK\r\nContent-Length: abc\r\n\r\n{"status":"ok"}', "code=protocol_error"),
            ("bad_te", b'HTTP/1.1 200 OK\r\nTransfer-Encoding: gzip\r\n\r\n{"status":"ok"}', "code=protocol_error"),
            ("stacked_te", b'HTTP/1.1 200 OK\r\nTransfer-Encoding: gzip, chunked\r\n\r\nf\r\n{"status":"ok"}\r\n0\r\n\r\n', "code=protocol_error"),
            ("oversized_cl_header", b'HTTP/1.1 200 OK\r\nContent-Length: 99999\r\n\r\n{"status":"ok"}', "code=oversized"),
            ("http_503", b"HTTP/1.1 503 Service Unavailable\r\nContent-Length: 2\r\n\r\n{}", "code=http_status status=503"),
            ("redirect_302", b"HTTP/1.1 302 Found\r\nLocation: http://127.0.0.1/\r\nContent-Length: 0\r\n\r\n", "code=redirect status=302"),
        )
        for label, payload, expected in bad_responses:
            with self.subTest(case=label), loopback_server(lambda c, e, p=payload: (c.recv(1024), c.sendall(p))) as (url, _):
                with self.assertRaisesRegex(deploy.HealthCheckError, expected):
                    deploy._fetch_health_json(url, time.monotonic() + 5.0)

        # 4) Slow-trickle headers, slow-trickle body, and TLS handshake stall MUST respect absolute deadline!
        def trickle_headers(c, e):
            c.recv(1024)
            c.sendall(b"HTTP/1.1 200 OK\r\n")
            for i in range(40):
                if e.is_set():
                    break
                c.sendall(f"X-Pad-{i}: a\r\n".encode("ascii"))
                time.sleep(0.05)

        with loopback_server(trickle_headers) as (url, _):
            t0 = time.monotonic()
            with self.assertRaisesRegex(deploy.HealthCheckError, "code=deadline_exceeded"):
                deploy._fetch_health_json(url, t0 + 0.4)
            self.assertLess(time.monotonic() - t0, 1.5)

        def trickle_body(c, e):
            c.recv(1024)
            c.sendall(b"HTTP/1.1 200 OK\r\nContent-Length: 100\r\n\r\n")
            for _ in range(40):
                if e.is_set():
                    break
                c.sendall(b"a")
                time.sleep(0.05)

        with loopback_server(trickle_body) as (url, _):
            t0 = time.monotonic()
            with self.assertRaisesRegex(deploy.HealthCheckError, "code=deadline_exceeded"):
                deploy._fetch_health_json(url, t0 + 0.4)
            self.assertLess(time.monotonic() - t0, 1.5)

        # TLS handshake stall: server accepts TCP and stalls without completing TLS handshake
        with loopback_server(lambda c, e: e.wait(2.0)) as (_, port):
            t0 = time.monotonic()
            with self.assertRaisesRegex(deploy.HealthCheckError, "code=deadline_exceeded"):
                deploy._fetch_health_json(f"https://127.0.0.1:{port}/healthz", t0 + 0.4)
            self.assertLess(time.monotonic() - t0, 1.5)

        # 5) Connection refused and connection reset
        closed_sock = socket.socket(socket.AF_INET, socket.SOCK_STREAM)
        closed_sock.bind(("127.0.0.1", 0))
        unused_port = closed_sock.getsockname()[1]
        closed_sock.close()
        with self.assertRaisesRegex(deploy.HealthCheckError, "code=connection_refused"):
            deploy._fetch_health_json(f"http://127.0.0.1:{unused_port}/healthz", time.monotonic() + 5.0)

        def reset_conn(c, e):
            c.recv(1024)
            c.setsockopt(socket.SOL_SOCKET, socket.SO_LINGER, struct.pack("ii", 1, 0))
        with loopback_server(reset_conn) as (url, _):
            with self.assertRaisesRegex(deploy.HealthCheckError, "code=(connection_reset|truncated)"):
                deploy._fetch_health_json(url, time.monotonic() + 5.0)

        # 6) Real HTTPS with isolated test CA (openssl is an explicit CI prerequisite — fail if missing!)
        self.assertIsNotNone(shutil.which("openssl"), "openssl must be installed for mandatory HTTPS integration tests")
        with tempfile.TemporaryDirectory() as tmp:
            cert, key = Path(tmp) / "cert.pem", Path(tmp) / "key.pem"
            subprocess.run(
                ["openssl", "req", "-x509", "-newkey", "rsa:2048", "-keyout", str(key), "-out", str(cert),
                 "-days", "1", "-nodes", "-subj", "/CN=127.0.0.1", "-addext", "subjectAltName=IP:127.0.0.1"],
                check=True, capture_output=True, timeout=15,
            )
            tls_ctx = ssl.SSLContext(ssl.PROTOCOL_TLS_SERVER)
            tls_ctx.load_cert_chain(certfile=str(cert), keyfile=str(key))

            def tls_handler(c, e):
                with tls_ctx.wrap_socket(c, server_side=True) as tls:
                    tls.recv(1024)
                    tls.sendall(b'HTTP/1.1 200 OK\r\nContent-Length: 15\r\n\r\n{"status":"ok"}')

            with loopback_server(tls_handler, max_conns=2) as (_, port):
                https_url = f"https://127.0.0.1:{port}/healthz"
                self.assertEqual(deploy._fetch_health_json(https_url, time.monotonic() + 5.0, cafile=cert), {"status": "ok"})
                with self.assertRaisesRegex(deploy.HealthCheckError, "code=tls_error"):
                    deploy._fetch_health_json(https_url, time.monotonic() + 5.0)

        # Exact FD parity after all HTTP/HTTPS fixtures & workers finish
        gc.collect()
        self.assertEqual(len(os.listdir("/proc/self/fd")), fds_before)

    def test_hf03_r01_01_and_03_worker_isolation_output_validation_and_stage3_revalidation(self):
        import json
        import socket
        import subprocess
        import sys
        import threading
        import time
        from types import SimpleNamespace

        # 1) R01-01: Malicious modules in untrusted cwd + PYTHONPATH MUST NOT execute!
        with tempfile.TemporaryDirectory() as tmp:
            evil_dir = Path(tmp)
            sentinel = evil_dir / "pwned.txt"
            payload = f"open({str(sentinel)!r}, 'w').write('PWNED')\n"
            for mod in ("http.py", "ssl.py", "json.py", "sitecustomize.py"):
                (evil_dir / mod).write_text(payload, encoding="ascii")

            # Prove pre-fix vulnerable invocation (without -I -S, from evil_dir) DOES trigger sentinel!
            vuln = subprocess.run([sys.executable, "-B", "-c", "import json"], cwd=evil_dir, capture_output=True, timeout=5)
            self.assertEqual(vuln.returncode, 0)
            self.assertTrue(sentinel.exists(), "Pre-fix vulnerable import vector did not trigger as expected")
            sentinel.unlink()

            # Hardened _fetch_health_json (-I -S -B, cwd=/) from evil_dir + PYTHONPATH=evil_dir MUST NOT trigger sentinel!
            srv = socket.socket(socket.AF_INET, socket.SOCK_STREAM)
            srv.setsockopt(socket.SOL_SOCKET, socket.SO_REUSEADDR, 1)
            srv.bind(("127.0.0.1", 0))
            srv.listen(2)
            port = srv.getsockname()[1]
            def serve():
                try:
                    c, _ = srv.accept()
                    with c:
                        c.recv(1024)
                        c.sendall(b'HTTP/1.1 200 OK\r\nContent-Length: 15\r\n\r\n{"status":"ok"}')
                finally:
                    srv.close()
            t = threading.Thread(target=serve, daemon=True)
            t.start()
            old_cwd = os.getcwd()
            try:
                os.chdir(evil_dir)
                with patch.dict(os.environ, {"PYTHONPATH": str(evil_dir)}):
                    res = deploy._fetch_health_json(f"http://127.0.0.1:{port}/healthz", time.monotonic() + 5.0)
                self.assertEqual(res, {"status": "ok"})
                self.assertFalse(sentinel.exists(), "Malicious module executed despite worker isolation!")
            finally:
                os.chdir(old_cwd)
                t.join(timeout=3.0)

        # 2) R01-03 4.1: Strict worker output validation
        bad_outputs = (
            (1, '{"ok": true}'),                      # Contradictory non-zero exit with ok=True
            (0, '{"ok": false, "code": "tls_error"}'),  # Contradictory zero exit with ok=False
            (0, '{"ok": 1}'),                        # Non-bool ok
            (0, '{"ok": true, "extra": 1}'),         # Unexpected field
            (0, "not-json"),                         # Malformed JSON
            (0, "{" + " " * 2000 + "}"),             # Oversized worker output
            (1, '{"ok": false, "code": "evil_secret_code"}'),  # Non-allowlisted error code
        )
        for rc, out in bad_outputs:
            with self.subTest(rc=rc, out=out[:30]):
                with patch.object(deploy.subprocess, "run", return_value=SimpleNamespace(returncode=rc, stdout=out, stderr="")):
                    with self.assertRaisesRegex(deploy.HealthCheckError, "code=protocol_error"):
                        deploy._fetch_health_json("http://127.0.0.1:18080/healthz", time.monotonic() + 5.0)

        # Exhausted budget must fail without spawning worker
        spawned = []
        with patch.object(deploy.subprocess, "run", side_effect=lambda *a, **k: spawned.append(1)):
            with self.assertRaises(TimeoutError):
                deploy._fetch_health_json("http://127.0.0.1:18080/healthz", time.monotonic() - 1.0)
        self.assertEqual(spawned, [])

        # 3) R01-03 4.2: HealthCheckError during Stage 3 attempt #2 revalidation MUST produce sanitized diagnostics!
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp)
            rel = root / "releases" / ("a" * 40)
            rel.mkdir(parents=True)
            (rel / "manifest.json").write_text(json.dumps(dict(
                protocol=13, directory_protocol=5, owner_claim=2, directory_api="v1")))
            cfg = {"https_health": "https://example.test/healthz"}
            id_a = {deploy.SERVICES[0]: (100, "111"), deploy.SERVICES[1]: (200, "222")}
            calls = [0]
            def fake_check(c, p, d, check_http=True, stage_box=None):
                calls[0] += 1
                if calls[0] == 3:  # Attempt #2 revalidation!
                    if stage_box is not None:
                        stage_box[0] = "public_https_health"
                    raise deploy.HealthCheckError("http_status", http_status=503)
                return ("ok", id_a)
            syslog_msgs = []
            with patch.object(deploy, "secure_path"), \
                 patch.object(deploy, "select_probe", return_value=root / "probe"), \
                 patch.object(deploy, "_pid_listens_udp_port", return_value=True), \
                 patch.object(deploy, "_check_services_and_http", side_effect=fake_check), \
                 patch.object(deploy.subprocess, "run", return_value=SimpleNamespace(returncode=2)), \
                 patch.object(deploy.syslog, "syslog", side_effect=lambda lvl, m: syslog_msgs.append(m)):
                with self.assertRaisesRegex(RuntimeError, r"stage=public_https_health code=http_status status=503 attempt=2"):
                    deploy.health(cfg, rel, timeout=30.0, probe_timeout=15, retry_delays=(0.01, 0.01, 0.01))
            self.assertTrue(any("stage=public_https_health code=http_status status=503 attempt=2" in m for m in syslog_msgs))


if __name__ == "__main__":
    unittest.main()
