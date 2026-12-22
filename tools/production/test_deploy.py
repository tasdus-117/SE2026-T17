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
            old = root / "releases" / "old"
            candidate = root / "releases" / "candidate"
            old.mkdir(parents=True)
            candidate.mkdir()
            (root / "current").symlink_to(candidate)
            journal = {"old": old.name, "candidate": candidate.name}
            calls = []
            with patch.object(deploy, "ROOT", root), patch.object(deploy, "stop", side_effect=lambda: calls.append("stop")), patch.object(deploy, "start", side_effect=lambda: calls.append("start")), patch.object(deploy, "health", side_effect=RuntimeError("unhealthy")):
                with self.assertRaises(RuntimeError):
                    deploy.recover({}, journal)
                self.assertTrue(candidate.exists())
                self.assertEqual((root / "current").resolve(), old)
            with patch.object(deploy, "ROOT", root), patch.object(deploy, "stop", side_effect=lambda: calls.append("stop")), patch.object(deploy, "start", side_effect=lambda: calls.append("start")), patch.object(deploy, "health", side_effect=lambda config, path: calls.append(path.name)):
                deploy.recover({}, journal)
                self.assertFalse(candidate.exists())
                self.assertEqual(calls[-3:], ["stop", "start", "old"])

    def test_transaction_success_start_failure_health_failure_and_rollback_failure(self):
        for failure in ("none", "start", "health", "rollback"):
            with self.subTest(failure=failure), tempfile.TemporaryDirectory() as temporary:
                root = Path(temporary)
                old = root / "releases" / "old"
                old.mkdir(parents=True)
                candidate = old.parent / "new"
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
                with patch.object(deploy, "ROOT", root), patch.object(deploy, "stop"), patch.object(deploy, "start", side_effect=start), patch.object(deploy, "health", side_effect=health), patch.object(deploy, "backup"):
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

    def test_exclusive_lock(self):
        import fcntl
        with tempfile.TemporaryDirectory() as temporary:
            lock = Path(temporary) / "lock"
            with lock.open("a") as first, lock.open("a") as second:
                fcntl.flock(first, fcntl.LOCK_EX | fcntl.LOCK_NB)
                with self.assertRaises(BlockingIOError):
                    fcntl.flock(second, fcntl.LOCK_EX | fcntl.LOCK_NB)


if __name__ == "__main__":
    unittest.main()
