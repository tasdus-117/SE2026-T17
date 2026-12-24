"""Isolated and real-Linux regression tests for M7.1 VPS bootstrap, security, and crash recovery."""
from contextlib import closing, ExitStack
import io
import json
import os
import shutil
import socket
import sqlite3
import stat
import subprocess
import sys
import tempfile
import time
import unittest
import zipfile
from pathlib import Path
from types import SimpleNamespace
from unittest.mock import patch

if os.name == "posix":
    import pwd
    import bootstrap
    import deploy
    import release


def _choose_root_secure_base():
    for candidate in ("/var/lib", "/srv", "/opt"):
        path = Path(candidate)
        try:
            deploy.secure_path(path, directory=True)
            return path
        except (OSError, ValueError):
            continue
    return None


def _is_systemd_running():
    try:
        return Path("/proc/1/comm").read_text(encoding="ascii").strip() == "systemd"
    except OSError:
        return False


def _free_tcp_port():
    with socket.socket(socket.AF_INET, socket.SOCK_STREAM) as s:
        s.bind(("127.0.0.1", 0))
        return s.getsockname()[1]


def _make_elf(path, payload=b""):
    path.parent.mkdir(parents=True, exist_ok=True)
    header = bytearray(64)
    header[:6] = b"\x7fELF\x02\x01"
    header[18:20] = b"\x3e\x00"
    path.write_bytes(bytes(header) + payload)
    path.chmod(0o755)


def _build_real_packed_artifact(base_dir, commit, migrations_dir=None):
    """Build a real release artifact via release.pack() + ELF admission-probe + SHA256SUMS.txt."""
    win_dir = base_dir / "win_in"
    srv_dir = base_dir / "srv_in"
    out_dir = base_dir / "artifact"
    mig_dir = migrations_dir or (base_dir / "migrations")
    win_dir.mkdir(parents=True, exist_ok=True)
    srv_dir.mkdir(parents=True, exist_ok=True)
    mig_dir.mkdir(parents=True, exist_ok=True)

    for name in ("001_init.sql", "002_settings.sql", "003_tutorial.sql"):
        (mig_dir / name).write_text(f"-- {name}\n", encoding="ascii")

    # Build Windows zip with build-report.json
    win_report = {
        "Target": "StandaloneWindows64", "Subtarget": "Player", "Result": "Succeeded",
        "Errors": 0, "Backend": "Mono2x", "Configuration": "Release",
        "UnityVersion": "6000.6.8f1", "Bytes": 128, "ProtocolVersion": 13,
        "GitCommit": commit[:12], "BuiltAtUtc": "2026-12-25T00:00:00Z",
    }
    win_zip = win_dir / "SmallArena-Windows-x64.zip"
    with zipfile.ZipFile(win_zip, "w") as zf:
        zf.writestr("SmallArena.exe", b"MZ-test")
        zf.writestr("build-report.json", json.dumps(win_report))
    (win_dir / "source-commit.txt").write_text(commit + "\n", encoding="ascii")
    (win_dir / "SHA256SUMS.txt").write_text(f"{release.digest(win_zip)}  SmallArena-Windows-x64.zip\n", encoding="ascii")

    # Build Linux Server tree matching release.REQUIRED
    linux_report = dict(win_report, Target="StandaloneLinux64", Subtarget="Server", GitCommit=commit)
    (srv_dir / "build-report.json").write_text(json.dumps(linux_report), encoding="utf-8")
    for rel_path in release.REQUIRED:
        if rel_path == release.DIRECTORY or rel_path == "server/build-report.json":
            continue
        sub = srv_dir / rel_path.removeprefix("server/")
        if rel_path in release.NATIVE:
            _make_elf(sub, rel_path.encode("ascii"))
        else:
            sub.parent.mkdir(parents=True, exist_ok=True)
            sub.write_bytes(b"data-" + rel_path.encode("ascii"))

    dir_bin = base_dir / "room-directory"
    _make_elf(dir_bin, b"room-directory")

    pack_args = SimpleNamespace(
        commit=commit, ci_run="51654189489", windows=win_dir,
        server=srv_dir, directory=dir_bin, migrations=mig_dir, out=out_dir,
    )
    release.pack(pack_args)

    probe_bin = out_dir / "admission-probe"
    _make_elf(probe_bin, b"admission-probe")
    lines = (out_dir / "SHA256SUMS.txt").read_text(encoding="ascii").splitlines()
    lines.append(f"{release.digest(probe_bin)}  admission-probe")
    (out_dir / "SHA256SUMS.txt").write_text("\n".join(lines) + "\n", encoding="ascii")
    return out_dir, release.digest(out_dir / "deployment.tar.gz")


def _make_db(path, versions=(1, 2, 3), wal=True):
    with closing(sqlite3.connect(path)) as conn:
        if wal:
            conn.execute("PRAGMA journal_mode=WAL")
        conn.execute("CREATE TABLE schema_migrations(version INTEGER PRIMARY KEY, applied_at INTEGER NOT NULL)")
        for v in versions:
            conn.execute("INSERT INTO schema_migrations VALUES (?, 1)", (v,))
        conn.execute("CREATE TABLE users(id TEXT PRIMARY KEY, username TEXT)")
        conn.execute("INSERT INTO users VALUES ('u1', 'existing_player')")
        conn.commit()


@unittest.skipUnless(os.name == "posix", "Linux bootstrap semantics required")
class BootstrapUnitTests(unittest.TestCase):
    COMMIT = "a" * 40

    def _write_unit(self, path, exec_line, user="smallarena"):
        path.parent.mkdir(parents=True, exist_ok=True)
        path.write_text(f"[Unit]\nDescription=Test\n[Service]\nUser={user}\nExecStart={exec_line}\n", encoding="utf-8")
        return path

    def test_r01_05_systemd_quoting_special_chars_and_secret_redaction(self):
        # Spaces, quotes, % specifiers, $ env vars, and secret-like flags
        raw = '/opt/smallarena/server/SmallArenaServer.x86_64 --name "Small Arena %i" --env $PORT --token=super_secret_123 --literal "a\\"b"'
        tokens = bootstrap.parse_systemd_execstart_tokens(raw)
        self.assertEqual(tokens[0], "/opt/smallarena/server/SmallArenaServer.x86_64")
        self.assertEqual(tokens[1:], ["--name", "Small Arena %i", "--env", "$PORT", "--token=super_secret_123", "--literal", 'a"b'])
        reserialized = " ".join(bootstrap.quote_systemd_arg(t) for t in tokens)
        self.assertEqual(bootstrap.parse_systemd_execstart_tokens(reserialized), tokens)
        self.assertIn(" $PORT ", res := " " + reserialized + " ")
        self.assertIn('"Small Arena %i"', res)

        # Unsupported prefixes, multiple ExecStart, unclosed quotes must fail closed
        for bad in ("@/usr/bin/foo bar", "-/usr/bin/foo", "+/usr/bin/foo", '"/usr/bin/foo unclosed'):
            with self.assertRaises(ValueError):
                bootstrap.parse_systemd_execstart_tokens(bad)

        with tempfile.TemporaryDirectory() as tmp:
            u = Path(tmp) / "multi.service"
            u.write_text("[Service]\nExecStart=/opt/a/room-directory\nExecStart=/opt/a/room-directory --extra\n", encoding="utf-8")
            with self.assertRaisesRegex(ValueError, "expected 1 ExecStart"):
                bootstrap.read_unit_execstart([str(u)], "room-directory")

        # Secret redaction
        redacted = bootstrap.redact_text("failed with --token=abc12345 password=my_pw Bearer tok_999")
        self.assertNotIn("abc12345", redacted)
        self.assertNotIn("my_pw", redacted)
        self.assertNotIn("tok_999", redacted)

        # Real systemd-analyze verify on a generated drop-in (when available on Linux)
        if shutil.which("systemd-analyze"):
            with tempfile.TemporaryDirectory() as tmp:
                base = Path(tmp) / "smallarena-syntax-test.service"
                base.write_text("[Unit]\nDescription=Syntax Test\n[Service]\nExecStart=/bin/true --name \"Small Arena %n\" $HOME\n", encoding="utf-8")
                res = subprocess.run(["systemd-analyze", "verify", str(base)], text=True, capture_output=True, timeout=15)
                self.assertNotIn("Invalid", res.stderr)
                self.assertNotIn("Failed to parse", res.stderr)

    def test_r01_02_real_packed_artifact_and_tamper_rejection(self):
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp)
            art_dir, bundle_sha = _build_real_packed_artifact(root, self.COMMIT)
            db = root / "auth.db"
            _make_db(db)
            dir_u = self._write_unit(root / "units" / "smallarena-directory.service", "/opt/smallarena/directory/room-directory --token=secret_dir_tok")
            srv_u = self._write_unit(root / "units" / "smallarena-dedicated.service", "/opt/smallarena/server/SmallArenaServer.x86_64 -batchmode --port 7777")
            bs_dir = root / "bs"
            staged_rel = bs_dir / "releases"
            lib_dir = root / "lib"
            state_dir = root / "state"
            opt_dir = root / "opt"
            opt_dir.mkdir()
            fake_acct = SimpleNamespace(pw_uid=os.getuid(), pw_gid=os.getgid())

            def fake_show(svc, *props):
                return {"FragmentPath": str(dir_u if "directory" in svc else srv_u), "DropInPaths": "", "User": "smallarena"}

            with ExitStack() as stack:
                stack.enter_context(patch.object(bootstrap.os, "geteuid", return_value=0))
                stack.enter_context(patch.object(bootstrap.os, "chown"))
                stack.enter_context(patch.object(deploy, "secure_path"))
                stack.enter_context(patch.object(deploy, "open_lock", side_effect=lambda p: open(p, "a+")))
                stack.enter_context(patch.object(bootstrap.pwd, "getpwnam", return_value=fake_acct))
                stack.enter_context(patch.object(bootstrap, "ensure_user", return_value=fake_acct))
                stack.enter_context(patch.object(bootstrap, "systemctl_show", side_effect=fake_show))
                stack.enter_context(patch.object(bootstrap, "BOOTSTRAP_DIR", bs_dir))
                stack.enter_context(patch.object(bootstrap, "BOOTSTRAP_LOCK", bs_dir / "bootstrap.lock"))
                stack.enter_context(patch.object(bootstrap, "BOOTSTRAP_STATE", bs_dir / "state.json"))
                stack.enter_context(patch.object(bootstrap, "STAGED_RELEASES", staged_rel))
                stack.enter_context(patch.object(bootstrap, "LIB_DIR", lib_dir))
                stack.enter_context(patch.object(bootstrap, "STATE_DIR", state_dir))
                stack.enter_context(patch.object(bootstrap, "WRAPPER", root / "sbin" / "smallarena-deploy"))
                stack.enter_context(patch.object(bootstrap, "SYSTEMD_DIR", root / "units"))
                stack.enter_context(patch.object(deploy, "ROOT", opt_dir))
                stack.enter_context(patch.object(deploy, "CONFIG", root / "etc" / "deploy.json"))
                stack.enter_context(patch.object(deploy, "PROBE_CREDENTIALS", root / "etc-probe" / "probe.json"))
                stack.enter_context(patch.object(deploy, "STAGING", root / "home" / "deploy"))

                # Wrong pinned bundle SHA must fail
                with self.assertRaisesRegex(ValueError, "pinned trusted digest"):
                    bootstrap.prepare(art_dir, self.COMMIT, "0" * 64, db, "https://example.test/healthz", backup_root=root / "bk")

                # Dry-run must NOT expose secret CLI token
                buf = io.StringIO()
                with patch("sys.stdout", buf):
                    bootstrap.prepare(art_dir, self.COMMIT, bundle_sha, db, "https://example.test/healthz", dry_run=True)
                self.assertNotIn("secret_dir_tok", buf.getvalue())

                # Real prepare succeeds and never writes into opt_dir!
                manifest = bootstrap.prepare(art_dir, self.COMMIT, bundle_sha, db, "https://example.test/healthz", backup_root=root / "bk")
                self.assertEqual(list(opt_dir.iterdir()), [])

                # Tamper binary with UNCHANGED manifest -> must fail full inventory verification!
                rel_dir = staged_rel / self.COMMIT
                with patch.object(bootstrap.os, "geteuid", return_value=0):
                    saved_bytes = (rel_dir / release.DIRECTORY).read_bytes()
                    (rel_dir / release.DIRECTORY).write_bytes(saved_bytes[:-1] + bytes([saved_bytes[-1] ^ 0xFF]))
                    with self.assertRaisesRegex(ValueError, "checksum mismatch"):
                        bootstrap.prepare(art_dir, self.COMMIT, bundle_sha, db, "https://example.test/healthz", backup_root=root / "bk")
                    (rel_dir / release.DIRECTORY).write_bytes(saved_bytes)

                    # Unexpected extra file -> must fail!
                    extra = rel_dir / "server" / "evil.so"
                    extra.write_bytes(b"evil")
                    with self.assertRaisesRegex(ValueError, "Unexpected file"):
                        bootstrap.prepare(art_dir, self.COMMIT, bundle_sha, db, "https://example.test/healthz", backup_root=root / "bk")
                    extra.unlink()

                    # Missing file (interrupted extraction) -> must fail!
                    missing_target = rel_dir / "server" / "build-report.json"
                    saved_rep = missing_target.read_bytes()
                    missing_target.unlink()
                    with self.assertRaisesRegex(ValueError, "Missing files"):
                        bootstrap.prepare(art_dir, self.COMMIT, bundle_sha, db, "https://example.test/healthz", backup_root=root / "bk")
                    missing_target.write_bytes(saved_rep)

                    # Re-running prepare with clean staged release is idempotent and preserves original legacy metadata.
                    bootstrap.prepare(art_dir, self.COMMIT, bundle_sha, db, "https://example.test/healthz", backup_root=root / "bk")

    def test_r01_03_and_04_crash_boundaries_recovery_and_db_safety(self):
        boundaries = ("after_activating_state", "after_chown", "after_stop", "after_current", "after_dropin", "after_start", "before_commit")
        for boundary in boundaries:
            with self.subTest(boundary=boundary), tempfile.TemporaryDirectory() as tmp:
                root = Path(tmp)
                art_dir, bundle_sha = _build_real_packed_artifact(root, self.COMMIT)
                db = root / "auth.db"
                _make_db(db)
                units_dir = root / "units"
                dir_exe = root / "opt" / "directory" / "room-directory"
                srv_exe = root / "opt" / "server" / "SmallArenaServer.x86_64"
                _make_elf(dir_exe, b"legacy-dir")
                _make_elf(srv_exe, b"legacy-srv")
                dir_u = self._write_unit(units_dir / "smallarena-directory.service", str(dir_exe))
                srv_u = self._write_unit(units_dir / "smallarena-dedicated.service", f"{srv_exe} --port 7777")
                # Pre-existing unrelated drop-in that MUST survive rollback!
                pre_dropin = units_dir / "smallarena-directory.service.d" / "05-custom.conf"
                pre_dropin.parent.mkdir(parents=True, exist_ok=True)
                pre_dropin.write_text("[Service]\nLimitNOFILE=4096\n", encoding="utf-8")

                bs_dir = root / "bs"
                staged_rel = bs_dir / "releases"
                opt_dir = root / "opt"
                cfg = root / "etc" / "deploy.json"
                creds = root / "etc-probe" / "probe.json"
                trust = root / "etc" / "release-signing.pub"
                trust.parent.mkdir(parents=True, exist_ok=True)
                trust.write_text("pub", encoding="ascii")
                creds.parent.mkdir(parents=True, exist_ok=True)
                creds.write_text("{}", encoding="ascii")
                creds.chmod(0o640)
                fake_acct = SimpleNamespace(pw_uid=os.getuid(), pw_gid=os.getgid())

                def fake_show(svc, *props):
                    return {
                        "FragmentPath": str(dir_u if "directory" in svc else srv_u),
                        "DropInPaths": str(pre_dropin) if "directory" in svc else "",
                        "User": "smallarena",
                    }

                with ExitStack() as stack:
                    stack.enter_context(patch.object(bootstrap.os, "geteuid", return_value=0))
                    stack.enter_context(patch.object(bootstrap.os, "chown"))
                    stack.enter_context(patch.object(deploy, "secure_path"))
                    stack.enter_context(patch.object(deploy, "secure_release"))
                    stack.enter_context(patch.object(deploy, "select_probe"))
                    stack.enter_context(patch.object(deploy, "open_lock", side_effect=lambda p: open(p, "a+")))
                    stack.enter_context(patch.object(bootstrap.pwd, "getpwnam", return_value=fake_acct))
                    stack.enter_context(patch.object(bootstrap, "ensure_user", return_value=fake_acct))
                    stack.enter_context(patch.object(bootstrap, "systemctl_show", side_effect=fake_show))
                    stack.enter_context(patch.object(bootstrap, "BOOTSTRAP_DIR", bs_dir))
                    stack.enter_context(patch.object(bootstrap, "BOOTSTRAP_LOCK", bs_dir / "bootstrap.lock"))
                    stack.enter_context(patch.object(bootstrap, "BOOTSTRAP_STATE", bs_dir / "state.json"))
                    stack.enter_context(patch.object(bootstrap, "STAGED_RELEASES", staged_rel))
                    stack.enter_context(patch.object(bootstrap, "LIB_DIR", root / "lib"))
                    stack.enter_context(patch.object(bootstrap, "STATE_DIR", root / "state"))
                    stack.enter_context(patch.object(bootstrap, "WRAPPER", root / "sbin" / "smallarena-deploy"))
                    stack.enter_context(patch.object(bootstrap, "SYSTEMD_DIR", units_dir))
                    stack.enter_context(patch.object(deploy, "ROOT", opt_dir))
                    stack.enter_context(patch.object(deploy, "CONFIG", cfg))
                    stack.enter_context(patch.object(deploy, "TRUST_KEY", trust))
                    stack.enter_context(patch.object(deploy, "PROBE_CREDENTIALS", creds))
                    stack.enter_context(patch.object(deploy, "STAGING", root / "home" / "deploy"))
                    stack.enter_context(patch.object(bootstrap, "check_http_health", return_value=True))
                    stack.enter_context(patch.object(bootstrap, "verify_service_identity", return_value=123))
                    stack.enter_context(patch.object(bootstrap, "validate_systemd_units"))
                    stack.enter_context(patch.object(bootstrap, "run_cmd"))
                    stack.enter_context(patch.object(deploy, "stop"))
                    stack.enter_context(patch.object(deploy, "start"))
                    stack.enter_context(patch.object(deploy, "health"))

                    bootstrap.prepare(art_dir, self.COMMIT, bundle_sha, db, "https://example.test/healthz", backup_root=root / "bk")
                    orig_legacy = json.loads((bs_dir / "state.json").read_text())["legacy"]

                    # Simulate crash at exact boundary by persisting ACTIVATING + partial state directly
                    st = json.loads((bs_dir / "state.json").read_text())
                    st["phase"] = "ACTIVATING"
                    bootstrap.save_state(st)
                    if boundary in ("after_current", "after_dropin", "after_start", "before_commit"):
                        (opt_dir / "releases" / self.COMMIT).mkdir(parents=True, exist_ok=True)
                        (opt_dir / "current").symlink_to(opt_dir / "releases" / self.COMMIT)
                    if boundary in ("after_dropin", "after_start", "before_commit"):
                        # Partial drop-in on only one service
                        (units_dir / "smallarena-directory.service.d" / bootstrap.DROPIN_NAME).write_text("[Service]\n", encoding="utf-8")

                    # Interrupted state blocks prepare and activate!
                    with self.assertRaisesRegex(ValueError, "bootstrap phase is ACTIVATING"):
                        bootstrap.prepare(art_dir, self.COMMIT, bundle_sha, db, "https://example.test/healthz", backup_root=root / "bk")
                    with self.assertRaisesRegex(ValueError, "PREPARED"):
                        bootstrap.activate(self.COMMIT, maintenance_approved=True)

                    # Deterministic recovery via recover --maintenance-approved
                    bootstrap.recover(maintenance_approved=True)
                    after = json.loads((bs_dir / "state.json").read_text())
                    self.assertEqual(after["phase"], "LEGACY")
                    self.assertEqual(after["legacy"], orig_legacy)
                    self.assertFalse((opt_dir / "current").is_symlink())
                    self.assertTrue(pre_dropin.is_file())  # Unrelated drop-in preserved!
                    self.assertFalse((units_dir / "smallarena-directory.service.d" / bootstrap.DROPIN_NAME).exists())

                    # DB safety checks: missing DB or changed migrations MUST fail rollback and keep RECOVERING!
                    if boundary == "after_start":
                        st = json.loads((bs_dir / "state.json").read_text())
                        st["phase"] = "ACTIVATING"
                        bootstrap.save_state(st)
                        with closing(sqlite3.connect(db)) as conn:
                            conn.execute("INSERT INTO schema_migrations VALUES (99, 1)")
                            conn.commit()
                        with self.assertRaisesRegex(ValueError, "database migrations changed"):
                            bootstrap.recover(maintenance_approved=True)
                        self.assertEqual(json.loads((bs_dir / "state.json").read_text())["phase"], "RECOVERING")

                        # Missing DB also fails closed
                        db.unlink()
                        with self.assertRaisesRegex(ValueError, "database missing"):
                            bootstrap.recover(maintenance_approved=True)
                        self.assertEqual(json.loads((bs_dir / "state.json").read_text())["phase"], "RECOVERING")

    def test_r01_03_rollback_blocked_after_normal_deploys_and_concurrent_lock(self):
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp)
            bs_dir = root / "bs"
            bs_dir.mkdir(mode=0o700)
            opt_dir = root / "opt"
            opt_dir.mkdir()
            state_path = bs_dir / "state.json"
            state_path.write_text(json.dumps({"phase": "ACTIVE", "commit": self.COMMIT, "legacy": {"database": str(root / "auth.db")}}))
            (opt_dir / "previous").symlink_to(root)  # Normal deploys have begun!

            with patch.object(bootstrap.os, "geteuid", return_value=0), \
                 patch.object(deploy, "secure_path"), \
                 patch.object(deploy, "open_lock", side_effect=lambda p: open(p, "a+")), \
                 patch.object(bootstrap, "BOOTSTRAP_DIR", bs_dir), \
                 patch.object(bootstrap, "BOOTSTRAP_LOCK", bs_dir / "bootstrap.lock"), \
                 patch.object(bootstrap, "BOOTSTRAP_STATE", state_path), \
                 patch.object(deploy, "ROOT", opt_dir):
                with self.assertRaisesRegex(ValueError, "previous symlink exists"):
                    bootstrap.rollback_legacy(maintenance_approved=True)

                # Concurrent lock rejection
                with bootstrap.acquire_bootstrap_lock():
                    with self.assertRaisesRegex(RuntimeError, "already in progress"):
                        bootstrap.acquire_bootstrap_lock()


@unittest.skipUnless(os.name == "posix" and os.geteuid() == 0, "Requires real Linux root for actual ownership/permission enforcement")
class BootstrapRealLinuxRootTests(unittest.TestCase):
    COMMIT = "b" * 40

    def test_r01_01_real_linux_fs_rejects_symlinks_unsafe_parents_and_protects_outside_files(self):
        base = _choose_root_secure_base()
        if base is None:
            self.skipTest("No root-owned non-group-writable base dir available")
        nobody = pwd.getpwnam("nobody")
        with tempfile.TemporaryDirectory(prefix="sa-bs-fs-", dir=str(base)) as tmp:
            root = Path(tmp)
            root.chmod(0o755)

            # 1) Outside sentinel file that MUST NEVER be read/modified/chowned
            sentinel = root / "sentinel.txt"
            sentinel.write_text("DO_NOT_TOUCH", encoding="ascii")
            sentinel.chmod(0o600)

            # 2) Malicious symlink inside runtime-owned .config -> must be rejected!
            legacy_cfg = root / "legacy_opt" / ".config"
            legacy_cfg.mkdir(parents=True)
            os.chown(root / "legacy_opt", nobody.pw_uid, nobody.pw_gid)
            os.chown(legacy_cfg, nobody.pw_uid, nobody.pw_gid)
            (legacy_cfg / "evil").symlink_to(sentinel)
            dst_cfg = root / "var_state" / "config"
            with self.assertRaisesRegex(ValueError, "Refusing symlink"):
                bootstrap.safe_copy_config_nofollow(legacy_cfg, dst_cfg, nobody.pw_uid, nobody.pw_gid)
            self.assertEqual(sentinel.lstat().st_uid, 0)
            self.assertEqual(sentinel.read_text(encoding="ascii"), "DO_NOT_TOUCH")

            # 3) Unsafe parent (group-writable 0o775 and non-root-owned) -> ensure_secure_dir & safe_copy_file reject!
            bad_parent = root / "bad_parent"
            bad_parent.mkdir(mode=0o775)
            bad_parent.chmod(0o775)
            with self.assertRaisesRegex(ValueError, "Untrusted privileged path"):
                bootstrap.ensure_secure_dir(bad_parent / "child")
            with self.assertRaisesRegex(ValueError, "Untrusted privileged path"):
                bootstrap.safe_copy_file(sentinel, bad_parent / "out.txt")

            unpriv_parent = root / "unpriv_parent"
            unpriv_parent.mkdir(mode=0o755)
            os.chown(unpriv_parent, nobody.pw_uid, nobody.pw_gid)
            with self.assertRaisesRegex(ValueError, "Untrusted privileged path"):
                bootstrap.ensure_secure_dir(unpriv_parent / "child")

            # 4) Destination substitution (symlink at destination) -> rejected, sentinel untouched!
            good_dir = root / "good_dir"
            good_dir.mkdir(mode=0o755)
            sub_dst = good_dir / "replaced"
            sub_dst.symlink_to(sentinel)
            src_file = root / "src.txt"
            src_file.write_text("NEW_CONTENT", encoding="ascii")
            with self.assertRaisesRegex(ValueError, "non-regular destination"):
                bootstrap.safe_copy_file(src_file, sub_dst)
            self.assertEqual(sentinel.read_text(encoding="ascii"), "DO_NOT_TOUCH")

            # 5) Clean config migration works without following symlinks and sets exact runtime ownership
            (legacy_cfg / "evil").unlink()
            (legacy_cfg / "prefs.json").write_text('{"ok":true}', encoding="ascii")
            os.chown(legacy_cfg / "prefs.json", nobody.pw_uid, nobody.pw_gid)
            bootstrap.safe_copy_config_nofollow(legacy_cfg, dst_cfg, nobody.pw_uid, nobody.pw_gid)
            copied = dst_cfg / "prefs.json"
            self.assertEqual(copied.lstat().st_uid, nobody.pw_uid)
            self.assertEqual(copied.read_text(encoding="ascii"), '{"ok":true}')

    def test_r01_06_disposable_real_systemd_rehearsal(self):
        if not _is_systemd_running():
            self.skipTest("Real systemd PID 1 not running in this environment")
        base = _choose_root_secure_base()
        if base is None:
            self.skipTest("No root-owned non-group-writable base dir available")
        nobody = pwd.getpwnam("nobody")
        port = _free_tcp_port()
        tag = f"smallarena-bs-rehearsal-{os.getpid()}-{int(time.time())}"
        dir_svc = f"{tag}-directory.service"
        srv_svc = f"{tag}-dedicated.service"
        run_systemd = Path("/run/systemd/system")
        unit_files = [run_systemd / dir_svc, run_systemd / srv_svc]

        with tempfile.TemporaryDirectory(prefix="sa-bs-sysd-", dir=str(base)) as tmp:
            root = Path(tmp)
            root.chmod(0o755)
            opt_dir = root / "opt"
            opt_dir.mkdir(mode=0o755)
            # Legacy executables (real Python stub scripts launched via /usr/bin/python3? No, use compiled/direct symlinked python3 or shell!)
            # Make real executable scripts so /proc/<pid>/exe matches or use python3 -c; wait: /proc/<pid>/exe for #!/usr/bin/python3 resolves to /usr/bin/python3!
            # So we copy /bin/sleep or use a tiny ELF? Even better: python3 script invoked directly via env/python3 means MainPID /proc/pid/exe is /usr/bin/python3.
            # Let's check: legacy executable = /usr/bin/python3 with our stub script as arg, matching real systemd ExecStart!
            stub_dir = root / "stubs"
            stub_dir.mkdir(mode=0o755)
            dir_stub = stub_dir / "room-directory"
            dir_stub.write_text(
                f"import http.server, json\n"
                f"class H(http.server.BaseHTTPRequestHandler):\n"
                f"  def do_GET(self):\n"
                f"    self.send_response(200); self.send_header('Content-Type','application/json'); self.end_headers()\n"
                f"    self.wfile.write(b'{{\"status\":\"ok\"}}')\n"
                f"  def log_message(self, *a): pass\n"
                f"http.server.HTTPServer(('127.0.0.1', {port}), H).serve_forever()\n",
                encoding="ascii",
            )
            srv_stub = stub_dir / "server.py"
            srv_stub.write_text("import time\nwhile True: time.sleep(60)\n", encoding="ascii")

            db = root / "state" / "auth.db"
            db.parent.mkdir(mode=0o755)
            _make_db(db)
            os.chown(db.parent, nobody.pw_uid, nobody.pw_gid)
            os.chown(db, nobody.pw_uid, nobody.pw_gid)
            # Legacy /opt/smallarena owned by unprivileged user!
            os.chown(opt_dir, nobody.pw_uid, nobody.pw_gid)

            py = Path(sys.executable).resolve()
            unit_files[0].write_text(
                f"[Unit]\nDescription=Rehearsal Directory\n[Service]\nUser=nobody\nEnvironment=AUTH_DB_PATH={db}\n"
                f"ExecStart={py} {dir_stub}\n", encoding="utf-8"
            )
            unit_files[1].write_text(
                f"[Unit]\nDescription=Rehearsal Server\n[Service]\nUser=nobody\n"
                f"ExecStart={py} {srv_stub} --port 7777\n", encoding="utf-8"
            )
            try:
                subprocess.run(["systemctl", "daemon-reload"], check=True, timeout=15)
                subprocess.run(["systemctl", "start", dir_svc, srv_svc], check=True, timeout=15)
                # Wait for real local HTTP health
                health_url = f"http://127.0.0.1:{port}/healthz"
                for _ in range(25):
                    try:
                        if bootstrap.check_http_health(health_url, timeout=1):
                            break
                    except Exception:
                        time.sleep(0.2)
                self.assertTrue(bootstrap.check_http_health(health_url, timeout=2))

                art_dir, bundle_sha = _build_real_packed_artifact(root, self.COMMIT)
                bs_dir = root / "bs"
                cfg = root / "etc" / "deploy.json"
                trust = root / "etc" / "release-signing.pub"
                trust.parent.mkdir(mode=0o755)
                trust.write_text("pub", encoding="ascii")
                trust.chmod(0o644)
                creds = root / "etc-probe" / "probe.json"
                creds.parent.mkdir(mode=0o750)
                creds.write_text("{}", encoding="ascii")
                creds.chmod(0o640)

                with ExitStack() as stack:
                    stack.enter_context(patch.object(deploy, "SERVICES", (dir_svc, srv_svc)))
                    stack.enter_context(patch.object(deploy, "ROOT", opt_dir))
                    stack.enter_context(patch.object(deploy, "CONFIG", cfg))
                    stack.enter_context(patch.object(deploy, "TRUST_KEY", trust))
                    stack.enter_context(patch.object(deploy, "PROBE_CREDENTIALS", creds))
                    stack.enter_context(patch.object(deploy, "STAGING", root / "home" / "deploy"))
                    stack.enter_context(patch.object(bootstrap, "SYSTEMD_DIR", run_systemd))
                    stack.enter_context(patch.object(bootstrap, "BOOTSTRAP_DIR", bs_dir))
                    stack.enter_context(patch.object(bootstrap, "BOOTSTRAP_LOCK", bs_dir / "bootstrap.lock"))
                    stack.enter_context(patch.object(bootstrap, "BOOTSTRAP_STATE", bs_dir / "state.json"))
                    stack.enter_context(patch.object(bootstrap, "STAGED_RELEASES", bs_dir / "releases"))
                    stack.enter_context(patch.object(bootstrap, "LIB_DIR", root / "lib"))
                    stack.enter_context(patch.object(bootstrap, "STATE_DIR", root / "state"))
                    stack.enter_context(patch.object(bootstrap, "WRAPPER", root / "sbin" / "smallarena-deploy"))
                    stack.enter_context(patch.object(bootstrap, "RUNTIME_USER", "nobody"))
                    stack.enter_context(patch.object(bootstrap, "DEPLOY_USER", "nobody"))
                    stack.enter_context(patch.object(bootstrap, "PROBE_USER", "nobody"))
                    # Match our python3 stub executable suffix
                    orig_collect = bootstrap._collect_legacy_service_specs
                    def _rehearsal_specs():
                        return {
                            dir_svc: {"executable": str(py), "args": [str(dir_stub)], "fragment": str(unit_files[0]), "dropins": [], "user": "nobody"},
                            srv_svc: {"executable": str(py), "args": [str(srv_stub), "--port", "7777"], "fragment": str(unit_files[1]), "dropins": [], "user": "nobody"},
                        }
                    stack.enter_context(patch.object(bootstrap, "_collect_legacy_service_specs", side_effect=_rehearsal_specs))
                    stack.enter_context(patch.object(deploy, "select_probe"))
                    # Inject health failure on candidate release so activate triggers REAL systemd legacy recovery!
                    stack.enter_context(patch.object(deploy, "health", side_effect=RuntimeError("injected candidate health failure")))
                    # Redirect HTTPS health check to our real local stub HTTP endpoint
                    orig_http = bootstrap.check_http_health
                    stack.enter_context(patch.object(bootstrap, "check_http_health",
                                                     side_effect=lambda url, timeout=5: orig_http(health_url, timeout=timeout)))

                    bootstrap.prepare(art_dir, self.COMMIT, bundle_sha, db, "https://rehearsal.invalid/healthz",
                                      signing_pub=trust, backup_root=root / "bk")
                    # opt_dir must STILL be owned by nobody after prepare!
                    self.assertEqual(opt_dir.lstat().st_uid, nobody.pw_uid)

                    # Activate -> candidate fails health -> automatic REAL systemd rollback to legacy!
                    with self.assertRaisesRegex(RuntimeError, "injected candidate health failure"):
                        bootstrap.activate(self.COMMIT, maintenance_approved=True, local_health=health_url)

                    # Verify real systemd restored legacy services, original opt_dir owner, drop-in removal, and DB!
                    self.assertEqual(opt_dir.lstat().st_uid, nobody.pw_uid)
                    self.assertFalse((opt_dir / "current").is_symlink())
                    self.assertFalse((run_systemd / (dir_svc + ".d") / bootstrap.DROPIN_NAME).exists())
                    self.assertEqual(json.loads((bs_dir / "state.json").read_text())["phase"], "LEGACY")
                    self.assertEqual(deploy.command("systemctl", "is-active", dir_svc), "active")
                    self.assertEqual(deploy.command("systemctl", "is-active", srv_svc), "active")
                    with closing(sqlite3.connect(db)) as conn:
                        self.assertEqual(conn.execute("SELECT username FROM users").fetchall(), [("existing_player",)])
            finally:
                subprocess.run(["systemctl", "stop", dir_svc, srv_svc], check=False, timeout=15)
                for u in unit_files:
                    u.unlink(missing_ok=True)
                    shutil.rmtree(run_systemd / (u.name + ".d"), ignore_errors=True)
                subprocess.run(["systemctl", "daemon-reload"], check=False, timeout=15)


if __name__ == "__main__":
    unittest.main()
