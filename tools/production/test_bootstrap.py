"""Isolated regression tests for M7.1 VPS bootstrap and legacy recovery."""
from contextlib import closing
import io
import json
import os
import sqlite3
import tempfile
import unittest
from pathlib import Path
from types import SimpleNamespace
from unittest.mock import patch

if os.name == "posix":
    import bootstrap
    import deploy
    import release


@unittest.skipUnless(os.name == "posix", "Linux bootstrap semantics required")
class BootstrapTests(unittest.TestCase):
    COMMIT = "a" * 40

    def _make_db(self, path, versions=(1, 2, 3), wal=True):
        with closing(sqlite3.connect(path)) as conn:
            if wal:
                conn.execute("PRAGMA journal_mode=WAL")
            conn.execute("CREATE TABLE schema_migrations(version INTEGER PRIMARY KEY, applied_at INTEGER NOT NULL)")
            for v in versions:
                conn.execute("INSERT INTO schema_migrations VALUES (?, 1)", (v,))
            conn.execute("CREATE TABLE users(id TEXT PRIMARY KEY, username TEXT)")
            conn.execute("INSERT INTO users VALUES ('u1', 'existing_player')")
            conn.commit()

    def _make_manifest(self, commit=None):
        c = commit or self.COMMIT
        return {
            "schema": 1, "release": c, "commit": c, "ci_run": "51654189489",
            "protocol": 13, "directory_api": "v1", "directory_protocol": 5, "owner_claim": 2,
            "migrations": {"001_init.sql": "1" * 64, "002_settings.sql": "2" * 64, "003_tutorial.sql": "3" * 64},
        }

    def test_preflight_redacts_secrets_and_reports_blockers(self):
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp)
            db = root / "auth.db"
            self._make_db(db)
            (root / "deployment-pending.json").write_text("{}")
            buf = io.StringIO()
            with patch.object(deploy, "ROOT", root), \
                 patch.object(bootstrap, "systemctl_show", return_value={"ActiveState": "active", "User": "smallarena"}), \
                 patch.object(bootstrap, "check_http_health", return_value=True), \
                 patch("sys.stdout", buf):
                rep = bootstrap.preflight(db, https_health="http://insecure.example/healthz")
            self.assertFalse(rep["ok"])
            self.assertTrue(any("deployment-pending.json" in b for b in rep["blockers"]))
            self.assertTrue(any("https://" in b for b in rep["blockers"]))
            self.assertEqual(rep["info"]["db_migrations"], [1, 2, 3])
            self.assertNotIn("secrets.env", buf.getvalue())

    def test_wal_backup_preserves_accounts_and_rejects_incompatible_migrations(self):
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp)
            db = root / "auth.db"
            self._make_db(db, versions=(1, 2, 3), wal=True)
            manifest = self._make_manifest()
            snap = root / "snap"
            with patch.object(bootstrap, "SYSTEMD_DIR", root / "systemd"):
                backup_file = bootstrap.snapshot_legacy(snap, db, manifest["migrations"])
            with closing(sqlite3.connect(backup_file)) as conn:
                self.assertEqual(conn.execute("SELECT username FROM users").fetchall(), [("existing_player",)])
            # Incompatible DB migrations must fail before any service mutation.
            bad_db = root / "bad.db"
            self._make_db(bad_db, versions=(1,))
            with patch.object(bootstrap.os, "geteuid", return_value=0), \
                 patch.object(bootstrap, "verify_artifact", return_value=manifest):
                with self.assertRaisesRegex(ValueError, "do not match release"):
                    bootstrap.prepare(root, self.COMMIT, bad_db, "https://example.test/healthz")

    def test_activate_rejects_missing_approval_world_readable_creds_and_existing_current(self):
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp)
            db = root / "auth.db"
            self._make_db(db)
            rel = root / "releases" / self.COMMIT
            rel.mkdir(parents=True)
            (rel / "manifest.json").write_text(json.dumps(self._make_manifest()))
            cfg = root / "deploy.json"
            cfg.write_text(json.dumps({"database": str(db), "https_health": "https://example.test/healthz"}))
            creds = root / "probe.json"
            creds.write_text("{}")
            creds.chmod(0o644)  # World-readable -> must reject!
            trust = root / "pub.pem"
            trust.write_text("pub")
            with patch.object(bootstrap.os, "geteuid", return_value=0), \
                 patch.object(deploy, "ROOT", root), patch.object(deploy, "CONFIG", cfg), \
                 patch.object(deploy, "TRUST_KEY", trust), patch.object(deploy, "PROBE_CREDENTIALS", creds), \
                 patch.object(deploy, "secure_path"):
                with self.assertRaisesRegex(ValueError, "maintenance-approved"):
                    bootstrap.activate(self.COMMIT, maintenance_approved=False)
                with self.assertRaisesRegex(ValueError, "other users"):
                    bootstrap.activate(self.COMMIT, maintenance_approved=True)
                creds.chmod(0o640)
                other = root / "releases" / ("b" * 40)
                other.mkdir()
                (root / "current").symlink_to(other)
                with self.assertRaisesRegex(ValueError, "smallarena-deploy"):
                    bootstrap.activate(self.COMMIT, maintenance_approved=True)

    def test_activate_success_and_automatic_legacy_rollback_on_health_failure(self):
        for fail_health in (False, True):
            with self.subTest(fail_health=fail_health), tempfile.TemporaryDirectory() as tmp:
                root = Path(tmp)
                (root / "backups").mkdir()
                rel = root / "releases" / self.COMMIT
                rel.mkdir(parents=True)
                (rel / "manifest.json").write_text(json.dumps(self._make_manifest()))
                db = root / "auth.db"
                self._make_db(db)
                cfg = root / "deploy.json"
                cfg.write_text(json.dumps({"database": str(db), "https_health": "https://example.test/healthz"}))
                creds = root / "probe.json"
                creds.write_text("{}")
                creds.chmod(0o640)
                trust = root / "pub.pem"
                trust.write_text("pub")
                systemd_dir = root / "systemd"
                state_file = root / "bootstrap-state.json"

                def fake_show(service, *props):
                    if "directory" in service:
                        return {"ExecStart": "/opt/smallarena/directory/room-directory"}
                    return {"ExecStart": "/opt/smallarena/server/SmallArenaServer.x86_64 -batchmode -nographics --dedicated-server --port 7777"}

                def fake_health(c, path):
                    if fail_health:
                        raise RuntimeError("admission probe failed")

                calls = []
                with patch.object(bootstrap.os, "geteuid", return_value=0), \
                     patch.object(bootstrap.os, "chown"), \
                     patch.object(deploy, "ROOT", root), patch.object(deploy, "CONFIG", cfg), \
                     patch.object(deploy, "TRUST_KEY", trust), patch.object(deploy, "PROBE_CREDENTIALS", creds), \
                     patch.object(bootstrap, "SYSTEMD_DIR", systemd_dir), \
                     patch.object(bootstrap, "BOOTSTRAP_STATE", state_file), \
                     patch.object(deploy, "secure_path"), patch.object(deploy, "secure_release"), \
                     patch.object(deploy, "select_probe"), \
                     patch.object(bootstrap, "systemctl_show", side_effect=fake_show), \
                     patch.object(bootstrap, "run_cmd", side_effect=lambda a, **k: calls.append(a)), \
                     patch.object(deploy, "stop", side_effect=lambda: calls.append("stop")), \
                     patch.object(deploy, "start", side_effect=lambda: calls.append("start")), \
                     patch.object(deploy, "health", side_effect=fake_health):
                    if fail_health:
                        with self.assertRaisesRegex(RuntimeError, "admission probe failed"):
                            bootstrap.activate(self.COMMIT, maintenance_approved=True)
                        # Legacy rollback removed drop-ins, unlinked current, restarted legacy, and preserved DB.
                        self.assertFalse((root / "current").exists())
                        self.assertFalse((root / "current").is_symlink())
                        for svc in deploy.SERVICES:
                            self.assertFalse((systemd_dir / (svc + ".d") / bootstrap.DROPIN_NAME).exists())
                    else:
                        bootstrap.activate(self.COMMIT, maintenance_approved=True)
                        self.assertEqual((root / "current").resolve(), rel.resolve())
                        self.assertFalse((root / "previous").exists())  # Never fabricate fake previous!
                        srv_dropin = (systemd_dir / (deploy.SERVICES[1] + ".d") / bootstrap.DROPIN_NAME).read_text()
                        self.assertIn("--dedicated-server --port 7777", srv_dropin)
                        self.assertIn("Environment=HOME=", srv_dropin)
                    # DB must remain intact in both success and rollback paths.
                    with closing(sqlite3.connect(db)) as conn:
                        self.assertEqual(conn.execute("SELECT username FROM users").fetchall(), [("existing_player",)])

    def test_prepare_idempotent_and_rejects_mismatched_release_dir(self):
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp)
            db = root / "auth.db"
            self._make_db(db)
            art = root / "artifact"
            art.mkdir()
            (art / "admission-probe").write_bytes(b"probe-bin")
            (art / "deployment.tar.gz").write_bytes(b"tar-bytes")
            manifest = self._make_manifest()
            lib_dir = root / "lib"
            state_dir = root / "state"
            wrapper = root / "sbin" / "smallarena-deploy"
            cfg = root / "etc" / "deploy.json"
            creds = root / "etc-probe" / "probe.json"
            staging = root / "staging"
            fake_acct = SimpleNamespace(pw_uid=1000, pw_gid=1000)

            def fake_verify(bundle, sha, commit, target):
                target.mkdir(parents=True, exist_ok=True)
                (target / "manifest.json").write_text(json.dumps(manifest))

            with patch.object(bootstrap.os, "geteuid", return_value=0), \
                 patch.object(bootstrap.os, "chown"), \
                 patch.object(bootstrap.pwd, "getpwnam", return_value=fake_acct), \
                 patch.object(bootstrap, "ensure_user", return_value=fake_acct), \
                 patch.object(bootstrap, "verify_artifact", return_value=manifest), \
                 patch.object(bootstrap, "verify", side_effect=fake_verify), \
                 patch.object(bootstrap, "SYSTEMD_DIR", root / "systemd"), \
                 patch.object(bootstrap, "LIB_DIR", lib_dir), \
                 patch.object(bootstrap, "STATE_DIR", state_dir), \
                 patch.object(bootstrap, "WRAPPER", wrapper), \
                 patch.object(deploy, "ROOT", root / "opt"), \
                 patch.object(deploy, "CONFIG", cfg), \
                 patch.object(deploy, "PROBE_CREDENTIALS", creds), \
                 patch.object(deploy, "STAGING", staging):
                bootstrap.prepare(art, self.COMMIT, db, "https://example.test/healthz", backup_root=root / "bk")
                for name in ("release.py", "deploy.py", "bootstrap.py", "admission-probe"):
                    self.assertTrue((lib_dir / name).is_file())
                # Re-running prepare with matching manifest is idempotent.
                bootstrap.prepare(art, self.COMMIT, db, "https://example.test/healthz", backup_root=root / "bk")
                # Tampered/mismatched partial release dir must be rejected.
                (root / "opt" / "releases" / self.COMMIT / "manifest.json").write_text(json.dumps({"commit": "0" * 40}))
                with self.assertRaisesRegex(ValueError, "does not match verified manifest"):
                    bootstrap.prepare(art, self.COMMIT, db, "https://example.test/healthz", backup_root=root / "bk")


if __name__ == "__main__":
    unittest.main()
