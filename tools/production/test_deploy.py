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
        import time
        from types import SimpleNamespace
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp)
            rel = root / "releases" / ("a" * 40)
            rel.mkdir(parents=True)
            (rel / "manifest.json").write_text(json.dumps(dict(
                protocol=13, directory_protocol=5, owner_claim=2, directory_api="v1")))
            cfg = {"https_health": "https://example.test/healthz"}

            # 1) Multiple exit-code-2 (no_available_rooms) followed by success -> passes & budgets shrink monotonically
            codes = iter([2, 2, 0])
            probe_budgets = []
            recheck_calls = []

            def fake_run(cmd, **kwargs):
                idx = cmd.index("--timeout") + 1
                probe_budgets.append((int(cmd[idx]), kwargs["timeout"]))
                time.sleep(0.05)
                return SimpleNamespace(returncode=next(codes))

            buf = io.StringIO()
            with patch.object(deploy, "secure_path"), \
                 patch.object(deploy, "select_probe", return_value=root / "probe"), \
                 patch.object(deploy, "_check_services_and_http", side_effect=lambda *a, **k: recheck_calls.append(1) or "ok"), \
                 patch.object(deploy.subprocess, "run", side_effect=fake_run), \
                 patch.object(deploy.syslog, "syslog"), \
                 patch("sys.stdout", buf):
                deploy.health(cfg, rel, timeout=4.0, probe_timeout=65, retry_interval=0.05)

            self.assertEqual(len(probe_budgets), 3)
            self.assertEqual(len(recheck_calls), 3)
            self.assertTrue(all(b <= 4 and st <= 4.0 for b, st in probe_budgets))
            self.assertGreaterEqual(probe_budgets[0][1], probe_budgets[-1][1])
            out = buf.getvalue()
            self.assertIn("transient no_available_rooms (exit=2", out)
            self.assertIn("gameplay admission verified (attempt=3", out)

            # 2) Persistent exit-code-2 until deadline -> fails closed (HTTP health alone never yields success!)
            with patch.object(deploy, "secure_path"), \
                 patch.object(deploy, "select_probe", return_value=root / "probe"), \
                 patch.object(deploy, "_check_services_and_http", return_value="ok"), \
                 patch.object(deploy.subprocess, "run", return_value=SimpleNamespace(returncode=2)), \
                 patch.object(deploy.syslog, "syslog"):
                start = time.monotonic()
                with self.assertRaisesRegex(RuntimeError, "no_available_rooms before deadline"):
                    deploy.health(cfg, rel, timeout=1.2, probe_timeout=65, retry_interval=0.1)
                self.assertLess(time.monotonic() - start, 2.5)

            # 3) Non-retryable exit code (e.g. exit=1 auth/protocol error) -> immediate fail-closed (1 attempt only!)
            attempts = []
            with patch.object(deploy, "secure_path"), \
                 patch.object(deploy, "select_probe", return_value=root / "probe"), \
                 patch.object(deploy, "_check_services_and_http", return_value="ok"), \
                 patch.object(deploy.subprocess, "run", side_effect=lambda *a, **k: attempts.append(1) or SimpleNamespace(returncode=1)), \
                 patch.object(deploy.syslog, "syslog"):
                with self.assertRaisesRegex(RuntimeError, "exited with code 1"):
                    deploy.health(cfg, rel, timeout=10.0, probe_timeout=65, retry_interval=0.1)
            self.assertEqual(len(attempts), 1)


if __name__ == "__main__":
    unittest.main()
