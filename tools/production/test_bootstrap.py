"""Unprivileged and real-Linux root regression tests for M7.1 VPS bootstrap, security, and recovery."""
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
from unittest.mock import MagicMock, patch

if os.name == "posix":
    import fcntl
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
        client_directory_url=release.PRODUCTION_DIRECTORY_URL,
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


def _write_unit(path, exec_line, user="nobody"):
    path.parent.mkdir(parents=True, exist_ok=True)
    path.write_text(f"[Unit]\nDescription=Test\n[Service]\nUser={user}\nExecStart={exec_line}\n", encoding="utf-8")
    return path


@unittest.skipUnless(os.name == "posix", "Linux bootstrap semantics required")
class BootstrapUnprivilegedTests(unittest.TestCase):
    """Unprivileged POSIX tests that run cleanly under non-root CI runner and root alike."""

    def test_r02_04_systemd_syntax_escapes_quoting_redaction_and_verify(self):
        raw = '/opt/smallarena/server/SmallArenaServer.x86_64 --name "Small Arena %i" --env $PORT --home ${HOME} --token=super_secret_123 --literal "a\\"b"'
        tokens = bootstrap.parse_systemd_execstart_tokens(raw)
        self.assertEqual(tokens[0], "/opt/smallarena/server/SmallArenaServer.x86_64")
        self.assertEqual(tokens[1:], ["--name", "Small Arena %i", "--env", "$PORT", "--home", "${HOME}", "--token=super_secret_123", "--literal", 'a"b'])
        reserialized = " ".join(bootstrap.quote_systemd_arg(t) for t in tokens)
        self.assertEqual(bootstrap.parse_systemd_execstart_tokens(reserialized), tokens)
        self.assertIn(" $PORT ", " " + reserialized + " ")
        self.assertIn(" ${HOME} ", " " + reserialized + " ")
        self.assertIn('"Small Arena %i"', reserialized)

        # Unsupported prefixes, unsupported escapes, and unclosed quotes MUST fail closed.
        for bad in (
            "@/usr/bin/foo bar", "-/usr/bin/foo", "+/usr/bin/foo", "!/usr/bin/foo",
            '"/usr/bin/foo unclosed',
            '/usr/bin/foo "bad\\xescape"',
            '/usr/bin/foo "bad\\qescape"',
            r"/usr/bin/foo bad\zescape",
        ):
            with self.assertRaises(ValueError, msg=f"Should reject: {bad}"):
                bootstrap.parse_systemd_execstart_tokens(bad)

        # Line continuation and multiple ExecStart rejection
        with tempfile.TemporaryDirectory() as tmp:
            cont = Path(tmp) / "cont.service"
            cont.write_text("[Service]\nExecStart=/opt/a/room-directory \\\n  --port 18080\n", encoding="utf-8")
            exe, args = bootstrap.read_unit_execstart([str(cont)], "room-directory")
            self.assertEqual((exe, args), ("/opt/a/room-directory", ["--port", "18080"]))

            multi = Path(tmp) / "multi.service"
            multi.write_text("[Service]\nExecStart=/opt/a/room-directory\nExecStart=/opt/a/room-directory --extra\n", encoding="utf-8")
            with self.assertRaisesRegex(ValueError, "expected 1 ExecStart"):
                bootstrap.read_unit_execstart([str(multi)], "room-directory")

        # Secret redaction
        redacted = bootstrap.redact_text("failed with --token=abc12345 password=my_pw Bearer tok_999")
        self.assertNotIn("abc12345", redacted)
        self.assertNotIn("my_pw", redacted)
        self.assertNotIn("tok_999", redacted)

        # validate_systemd_units must fail closed on non-zero returncode
        fake_fail = SimpleNamespace(returncode=1, stdout="", stderr="bad.service: invalid syntax --token=leak123")
        with patch.object(bootstrap.shutil, "which", return_value="/usr/bin/systemd-analyze"), \
             patch.object(bootstrap, "run_cmd", return_value=fake_fail):
            with self.assertRaises(ValueError) as ctx:
                bootstrap.validate_systemd_units(["bad.service"])
            self.assertIn("rc=1", str(ctx.exception))
            self.assertNotIn("leak123", str(ctx.exception))

        # Real systemd-analyze verify check when available
        if shutil.which("systemd-analyze"):
            with tempfile.TemporaryDirectory() as tmp:
                unit = Path(tmp) / "smallarena-syntax-test.service"
                unit.write_text('[Unit]\nDescription=Syntax Test\n[Service]\nExecStart=/bin/true --name "Small Arena %n" $HOME\n', encoding="utf-8")
                bootstrap.validate_systemd_units([str(unit)])

    def test_r02_00_preflight_read_only_and_secret_redaction(self):
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp)
            db = root / "auth.db"
            _make_db(db)
            (root / "deployment-pending.json").write_text("{}")
            bs_state = root / "state.json"
            bs_state.write_text(json.dumps({"phase": "ACTIVATING"}))
            buf = io.StringIO()
            with patch.object(deploy, "ROOT", root), \
                 patch.object(bootstrap, "BOOTSTRAP_STATE", bs_state), \
                 patch.object(bootstrap, "systemctl_show", return_value={"ActiveState": "active", "User": "smallarena"}), \
                 patch.object(bootstrap, "check_http_health", return_value=True), \
                 patch("sys.stdout", buf):
                rep = bootstrap.preflight(db, https_health="http://insecure.example/healthz")
            self.assertFalse(rep["ok"])
            self.assertTrue(any("deployment-pending.json" in b for b in rep["blockers"]))
            self.assertTrue(any("https://" in b for b in rep["blockers"]))
            self.assertTrue(any("Incomplete bootstrap transaction" in b for b in rep["blockers"]))
            self.assertEqual(rep["info"]["db_migrations"], [1, 2, 3])
            self.assertNotIn("secrets.env", buf.getvalue())


@unittest.skipUnless(os.name == "posix" and os.geteuid() == 0,
                     "Requires real Linux root (executed under sudo in Ubuntu CI)")
class BootstrapPrivilegedRootTests(unittest.TestCase):
    """Real Linux root ownership, permission, crash-recovery, multiprocess lock, and systemd tests."""

    COMMIT = "a" * 40

    def _secure_tmp(self):
        base = _choose_root_secure_base()
        if base is None:
            self.skipTest("No root-owned non-group-writable base directory available")
        return tempfile.TemporaryDirectory(prefix="sa-bs-root-", dir=str(base))

    def test_r01_01_and_r02_03_real_linux_fs_and_vps_0700_state_dir(self):
        nobody = pwd.getpwnam("nobody")
        with self._secure_tmp() as tmp:
            root = Path(tmp)
            root.chmod(0o755)

            sentinel = root / "sentinel.txt"
            sentinel.write_text("DO_NOT_TOUCH", encoding="ascii")
            sentinel.chmod(0o600)

            # Exact real VPS layout: STATE_DIR owned by smallarena (nobody) with mode 0700 + WAL auth.db!
            state_dir = root / "var_smallarena"
            state_dir.mkdir(mode=0o700)
            db = state_dir / "auth.db"
            _make_db(db, wal=True)
            for p in (state_dir, *state_dir.iterdir()):
                os.chown(p, nobody.pw_uid, nobody.pw_gid)
            state_dir.chmod(0o700)

            legacy_opt = root / "opt_smallarena"
            legacy_cfg = legacy_opt / ".config"
            legacy_cfg.mkdir(parents=True)
            os.chown(legacy_opt, nobody.pw_uid, nobody.pw_gid)
            os.chown(legacy_cfg, nobody.pw_uid, nobody.pw_gid)

            # 1) Malicious symlink inside .config pointing to root sentinel -> rejected, sentinel untouched!
            (legacy_cfg / "evil").symlink_to(sentinel)
            with self.assertRaisesRegex(ValueError, "Refusing symlink"):
                bootstrap.safe_copy_config_nofollow(legacy_cfg, state_dir / "config", nobody.pw_uid, nobody.pw_gid)
            self.assertEqual(sentinel.lstat().st_uid, 0)
            self.assertEqual(sentinel.read_text(encoding="ascii"), "DO_NOT_TOUCH")
            self.assertFalse((state_dir / "config").exists())

            # 2) Unsafe group-writable 0775 and non-root parent -> rejected!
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

            # 3) Destination substitution (symlink at dst) -> rejected, sentinel untouched!
            good_dir = root / "good_dir"
            good_dir.mkdir(mode=0o755)
            sub_dst = good_dir / "replaced"
            sub_dst.symlink_to(sentinel)
            src_file = root / "src.txt"
            src_file.write_text("NEW_CONTENT", encoding="ascii")
            with self.assertRaisesRegex(ValueError, "non-regular destination"):
                bootstrap.safe_copy_file(src_file, sub_dst)
            self.assertEqual(sentinel.read_text(encoding="ascii"), "DO_NOT_TOUCH")

            # 4) Real VPS 0700 state_dir config migration as unprivileged runtime user succeeds & preserves DB!
            (legacy_cfg / "evil").unlink()
            (legacy_cfg / "prefs.json").write_text('{"ok":true}', encoding="ascii")
            os.chown(legacy_cfg / "prefs.json", nobody.pw_uid, nobody.pw_gid)
            bootstrap.safe_copy_config_nofollow(legacy_cfg, state_dir / "config", nobody.pw_uid, nobody.pw_gid)
            self.assertEqual(state_dir.lstat().st_uid, nobody.pw_uid)
            self.assertEqual(stat.S_IMODE(state_dir.lstat().st_mode), 0o700)
            copied = state_dir / "config" / "prefs.json"
            self.assertEqual(copied.lstat().st_uid, nobody.pw_uid)
            self.assertEqual(copied.read_text(encoding="ascii"), '{"ok":true}')
            with closing(sqlite3.connect(db)) as conn:
                self.assertEqual(conn.execute("SELECT username FROM users").fetchall(), [("existing_player",)])

    def test_r01_02_real_packed_artifact_and_tamper_rejection(self):
        nobody = pwd.getpwnam("nobody")
        with self._secure_tmp() as tmp:
            root = Path(tmp)
            root.chmod(0o755)
            art_dir, bundle_sha = _build_real_packed_artifact(root, self.COMMIT)
            state_dir = root / "state"
            state_dir.mkdir(mode=0o700)
            db = state_dir / "auth.db"
            _make_db(db)
            for p in (state_dir, *state_dir.iterdir()):
                os.chown(p, nobody.pw_uid, nobody.pw_gid)
            opt_dir = root / "opt"
            opt_dir.mkdir(mode=0o755)
            os.chown(opt_dir, nobody.pw_uid, nobody.pw_gid)

            dir_u = _write_unit(root / "units" / "smallarena-directory.service", "/opt/smallarena/directory/room-directory --token=secret_dir_tok")
            srv_u = _write_unit(root / "units" / "smallarena-dedicated.service", "/opt/smallarena/server/SmallArenaServer.x86_64 -batchmode --port 7777")
            bs_dir = root / "bs"
            staged_rel = bs_dir / "releases"

            def fake_show(svc, *props):
                return {"FragmentPath": str(dir_u if "directory" in svc else srv_u), "DropInPaths": "", "User": "nobody"}

            deploy_acct = SimpleNamespace(pw_name="nobody", pw_uid=nobody.pw_uid, pw_gid=nobody.pw_gid, pw_dir=str(root / "home"))
            with ExitStack() as stack:
                stack.enter_context(patch.object(bootstrap, "RUNTIME_USER", "nobody"))
                stack.enter_context(patch.object(bootstrap, "DEPLOY_USER", "nobody"))
                stack.enter_context(patch.object(bootstrap, "PROBE_USER", "nobody"))
                stack.enter_context(patch.object(bootstrap, "ensure_user", return_value=deploy_acct))
                stack.enter_context(patch.object(bootstrap.pwd, "getpwnam", return_value=deploy_acct))
                stack.enter_context(patch.object(bootstrap, "systemctl_show", side_effect=fake_show))
                stack.enter_context(patch.object(bootstrap, "BOOTSTRAP_DIR", bs_dir))
                stack.enter_context(patch.object(bootstrap, "BOOTSTRAP_LOCK", bs_dir / "bootstrap.lock"))
                stack.enter_context(patch.object(bootstrap, "BOOTSTRAP_STATE", bs_dir / "state.json"))
                stack.enter_context(patch.object(bootstrap, "STAGED_RELEASES", staged_rel))
                stack.enter_context(patch.object(bootstrap, "LIB_DIR", root / "lib"))
                stack.enter_context(patch.object(bootstrap, "STATE_DIR", state_dir))
                stack.enter_context(patch.object(bootstrap, "WRAPPER", root / "sbin" / "smallarena-deploy"))
                stack.enter_context(patch.object(bootstrap, "SYSTEMD_DIR", root / "units"))
                stack.enter_context(patch.object(deploy, "ROOT", opt_dir))
                stack.enter_context(patch.object(deploy, "CONFIG", root / "etc" / "deploy.json"))
                stack.enter_context(patch.object(deploy, "PROBE_CREDENTIALS", root / "etc-probe" / "probe.json"))
                stack.enter_context(patch.object(deploy, "STAGING", root / "home" / "deploy"))

                with self.assertRaisesRegex(ValueError, "pinned trusted digest"):
                    bootstrap.prepare(art_dir, self.COMMIT, "0" * 64, db, "https://example.test/healthz", backup_root=root / "bk")

                buf = io.StringIO()
                with patch("sys.stdout", buf):
                    bootstrap.prepare(art_dir, self.COMMIT, bundle_sha, db, "https://example.test/healthz", dry_run=True)
                self.assertNotIn("secret_dir_tok", buf.getvalue())

                bootstrap.prepare(art_dir, self.COMMIT, bundle_sha, db, "https://example.test/healthz", backup_root=root / "bk")
                self.assertEqual(list(opt_dir.iterdir()), [])
                self.assertEqual(opt_dir.lstat().st_uid, nobody.pw_uid)

                rel_dir = staged_rel / self.COMMIT
                saved_bytes = (rel_dir / release.DIRECTORY).read_bytes()
                (rel_dir / release.DIRECTORY).write_bytes(saved_bytes[:-1] + bytes([saved_bytes[-1] ^ 0xFF]))
                with self.assertRaisesRegex(ValueError, "checksum mismatch"):
                    bootstrap.prepare(art_dir, self.COMMIT, bundle_sha, db, "https://example.test/healthz", backup_root=root / "bk")
                (rel_dir / release.DIRECTORY).write_bytes(saved_bytes)

                extra = rel_dir / "server" / "evil.so"
                extra.write_bytes(b"evil")
                with self.assertRaisesRegex(ValueError, "Unexpected file"):
                    bootstrap.prepare(art_dir, self.COMMIT, bundle_sha, db, "https://example.test/healthz", backup_root=root / "bk")
                extra.unlink()

                missing_target = rel_dir / "server" / "build-report.json"
                saved_rep = missing_target.read_bytes()
                missing_target.unlink()
                with self.assertRaisesRegex(ValueError, "Missing files"):
                    bootstrap.prepare(art_dir, self.COMMIT, bundle_sha, db, "https://example.test/healthz", backup_root=root / "bk")
                missing_target.write_bytes(saved_rep)

                bootstrap.prepare(art_dir, self.COMMIT, bundle_sha, db, "https://example.test/healthz", backup_root=root / "bk")

    def test_r01_03_and_r02_01_crash_boundaries_and_db_before_start(self):
        nobody = pwd.getpwnam("nobody")
        boundaries = ("after_activating_state", "after_chown", "after_stop", "after_current", "after_dropin", "after_start", "before_commit")
        for boundary in boundaries:
            with self.subTest(boundary=boundary), self._secure_tmp() as tmp:
                root = Path(tmp)
                root.chmod(0o755)
                art_dir, bundle_sha = _build_real_packed_artifact(root, self.COMMIT)
                state_dir = root / "state"
                state_dir.mkdir(mode=0o700)
                db = state_dir / "auth.db"
                _make_db(db)
                for p in (state_dir, *state_dir.iterdir()):
                    os.chown(p, nobody.pw_uid, nobody.pw_gid)

                opt_dir = root / "opt"
                opt_dir.mkdir(mode=0o755)
                dir_exe = opt_dir / "directory" / "room-directory"
                srv_exe = opt_dir / "server" / "SmallArenaServer.x86_64"
                _make_elf(dir_exe, b"legacy-dir")
                _make_elf(srv_exe, b"legacy-srv")
                os.chown(opt_dir, nobody.pw_uid, nobody.pw_gid)

                units_dir = root / "units"
                dir_u = _write_unit(units_dir / "smallarena-directory.service", str(dir_exe))
                srv_u = _write_unit(units_dir / "smallarena-dedicated.service", f"{srv_exe} --port 7777")
                pre_dropin = units_dir / "smallarena-directory.service.d" / "05-custom.conf"
                pre_dropin.parent.mkdir(parents=True, exist_ok=True)
                pre_dropin.write_text("[Service]\nLimitNOFILE=4096\n", encoding="utf-8")

                bs_dir = root / "bs"
                cfg = root / "etc" / "deploy.json"
                creds = root / "etc-probe" / "probe.json"
                trust = root / "etc" / "release-signing.pub"
                trust.parent.mkdir(mode=0o755, parents=True, exist_ok=True)
                trust.write_text("pub", encoding="ascii")
                trust.chmod(0o644)
                creds.parent.mkdir(mode=0o750, parents=True, exist_ok=True)
                creds.write_text("{}", encoding="ascii")
                creds.chmod(0o640)

                def fake_show(svc, *props):
                    return {"FragmentPath": str(dir_u if "directory" in svc else srv_u),
                            "DropInPaths": str(pre_dropin) if "directory" in svc else "", "User": "nobody"}

                mock_start = MagicMock()
                deploy_acct = SimpleNamespace(pw_name="nobody", pw_uid=nobody.pw_uid, pw_gid=nobody.pw_gid, pw_dir=str(root / "home"))
                with ExitStack() as stack:
                    stack.enter_context(patch.object(bootstrap, "RUNTIME_USER", "nobody"))
                    stack.enter_context(patch.object(bootstrap, "DEPLOY_USER", "nobody"))
                    stack.enter_context(patch.object(bootstrap, "PROBE_USER", "nobody"))
                    stack.enter_context(patch.object(bootstrap, "ensure_user", return_value=deploy_acct))
                    stack.enter_context(patch.object(bootstrap.pwd, "getpwnam", return_value=deploy_acct))
                    stack.enter_context(patch.object(bootstrap, "systemctl_show", side_effect=fake_show))
                    stack.enter_context(patch.object(bootstrap, "BOOTSTRAP_DIR", bs_dir))
                    stack.enter_context(patch.object(bootstrap, "BOOTSTRAP_LOCK", bs_dir / "bootstrap.lock"))
                    stack.enter_context(patch.object(bootstrap, "BOOTSTRAP_STATE", bs_dir / "state.json"))
                    stack.enter_context(patch.object(bootstrap, "STAGED_RELEASES", bs_dir / "releases"))
                    stack.enter_context(patch.object(bootstrap, "LIB_DIR", root / "lib"))
                    stack.enter_context(patch.object(bootstrap, "STATE_DIR", state_dir))
                    stack.enter_context(patch.object(bootstrap, "WRAPPER", root / "sbin" / "smallarena-deploy"))
                    stack.enter_context(patch.object(bootstrap, "SYSTEMD_DIR", units_dir))
                    stack.enter_context(patch.object(deploy, "ROOT", opt_dir))
                    stack.enter_context(patch.object(deploy, "CONFIG", cfg))
                    stack.enter_context(patch.object(deploy, "TRUST_KEY", trust))
                    stack.enter_context(patch.object(deploy, "PROBE_CREDENTIALS", creds))
                    stack.enter_context(patch.object(deploy, "STAGING", root / "home" / "deploy"))
                    stack.enter_context(patch.object(deploy, "select_probe"))
                    stack.enter_context(patch.object(bootstrap, "check_http_health", return_value=True))
                    stack.enter_context(patch.object(bootstrap, "verify_service_identity", return_value=123))
                    stack.enter_context(patch.object(bootstrap, "validate_systemd_units"))
                    stack.enter_context(patch.object(bootstrap, "run_cmd"))
                    stack.enter_context(patch.object(deploy, "stop"))
                    stack.enter_context(patch.object(deploy, "start", mock_start))
                    stack.enter_context(patch.object(deploy, "health"))

                    bootstrap.prepare(art_dir, self.COMMIT, bundle_sha, db, "https://example.test/healthz", backup_root=root / "bk")
                    orig_legacy = json.loads((bs_dir / "state.json").read_text())["legacy"]

                    st = json.loads((bs_dir / "state.json").read_text())
                    st["phase"] = "ACTIVATING"
                    bootstrap.save_state(st)
                    if boundary != "after_activating_state":
                        os.chown(opt_dir, 0, 0)
                    if boundary in ("after_current", "after_dropin", "after_start", "before_commit"):
                        (opt_dir / "releases" / self.COMMIT).mkdir(parents=True, exist_ok=True)
                        (opt_dir / "current").symlink_to(opt_dir / "releases" / self.COMMIT)
                    if boundary in ("after_dropin", "after_start", "before_commit"):
                        (units_dir / "smallarena-directory.service.d" / bootstrap.DROPIN_NAME).write_text("[Service]\n", encoding="utf-8")

                    with self.assertRaisesRegex(ValueError, "bootstrap phase is ACTIVATING"):
                        bootstrap.prepare(art_dir, self.COMMIT, bundle_sha, db, "https://example.test/healthz", backup_root=root / "bk")

                    bootstrap.recover(maintenance_approved=True)
                    after = json.loads((bs_dir / "state.json").read_text())
                    self.assertEqual(after["phase"], "LEGACY")
                    self.assertEqual(after["legacy"], orig_legacy)
                    self.assertEqual(opt_dir.lstat().st_uid, nobody.pw_uid)
                    self.assertTrue(pre_dropin.is_file())
                    self.assertFalse((units_dir / "smallarena-directory.service.d" / bootstrap.DROPIN_NAME).exists())

                    # R02-01: Incompatible/missing DB MUST NOT call deploy.start()!
                    if boundary == "after_start":
                        mock_start.reset_mock()
                        st = json.loads((bs_dir / "state.json").read_text())
                        st["phase"] = "ACTIVATING"
                        bootstrap.save_state(st)
                        with closing(sqlite3.connect(db)) as conn:
                            conn.execute("INSERT INTO schema_migrations VALUES (99, 1)")
                            conn.commit()
                        with self.assertRaisesRegex(ValueError, "stopped before start.*migrations changed"):
                            bootstrap.recover(maintenance_approved=True)
                        mock_start.assert_not_called()
                        self.assertEqual(json.loads((bs_dir / "state.json").read_text())["phase"], "RECOVERING")

                        db.unlink()
                        with self.assertRaisesRegex(ValueError, "stopped before start.*database missing"):
                            bootstrap.recover(maintenance_approved=True)
                        mock_start.assert_not_called()
                        self.assertEqual(json.loads((bs_dir / "state.json").read_text())["phase"], "RECOVERING")

    def test_r02_02_real_multiprocess_lock_held_across_activation_and_recovery(self):
        nobody = pwd.getpwnam("nobody")
        with self._secure_tmp() as tmp:
            root = Path(tmp)
            root.chmod(0o755)
            art_dir, bundle_sha = _build_real_packed_artifact(root, self.COMMIT)
            state_dir = root / "state"
            state_dir.mkdir(mode=0o700)
            db = state_dir / "auth.db"
            _make_db(db)
            for p in (state_dir, *state_dir.iterdir()):
                os.chown(p, nobody.pw_uid, nobody.pw_gid)
            opt_dir = root / "opt"
            opt_dir.mkdir(mode=0o755)
            dir_exe = opt_dir / "directory" / "room-directory"
            srv_exe = opt_dir / "server" / "SmallArenaServer.x86_64"
            _make_elf(dir_exe, b"legacy-dir")
            _make_elf(srv_exe, b"legacy-srv")
            os.chown(opt_dir, nobody.pw_uid, nobody.pw_gid)

            units_dir = root / "units"
            dir_u = _write_unit(units_dir / "smallarena-directory.service", str(dir_exe))
            srv_u = _write_unit(units_dir / "smallarena-dedicated.service", f"{srv_exe} --port 7777")
            bs_dir = root / "bs"
            cfg = root / "etc" / "deploy.json"
            creds = root / "etc-probe" / "probe.json"
            trust = root / "etc" / "release-signing.pub"
            trust.parent.mkdir(mode=0o755, parents=True, exist_ok=True)
            trust.write_text("pub", encoding="ascii")
            trust.chmod(0o644)
            creds.parent.mkdir(mode=0o750, parents=True, exist_ok=True)
            creds.write_text("{}", encoding="ascii")
            creds.chmod(0o640)

            def fake_show(svc, *props):
                return {"FragmentPath": str(dir_u if "directory" in svc else srv_u), "DropInPaths": "", "User": "nobody"}

            lock_probe_results = []
            orig_recovery = bootstrap._execute_legacy_recovery

            def spy_recovery(state, local_health=bootstrap.LOCAL_HEALTH):
                # Spawn a REAL separate OS process attempting to flock deployment.lock during recovery!
                lock_file = opt_dir / "deployment.lock"
                probe_code = (
                    "import fcntl, sys\n"
                    "f = open(sys.argv[1], 'r+')\n"
                    "try:\n"
                    "    fcntl.flock(f, fcntl.LOCK_EX | fcntl.LOCK_NB)\n"
                    "    sys.exit(0)\n"
                    "except BlockingIOError:\n"
                    "    sys.exit(42)\n"
                )
                res = subprocess.run([sys.executable, "-B", "-c", probe_code, str(lock_file)], timeout=10)
                lock_probe_results.append(res.returncode)
                return orig_recovery(state, local_health=local_health)

            deploy_acct = SimpleNamespace(pw_name="nobody", pw_uid=nobody.pw_uid, pw_gid=nobody.pw_gid, pw_dir=str(root / "home"))
            with ExitStack() as stack:
                stack.enter_context(patch.object(bootstrap, "RUNTIME_USER", "nobody"))
                stack.enter_context(patch.object(bootstrap, "DEPLOY_USER", "nobody"))
                stack.enter_context(patch.object(bootstrap, "PROBE_USER", "nobody"))
                stack.enter_context(patch.object(bootstrap, "ensure_user", return_value=deploy_acct))
                stack.enter_context(patch.object(bootstrap.pwd, "getpwnam", return_value=deploy_acct))
                stack.enter_context(patch.object(bootstrap, "systemctl_show", side_effect=fake_show))
                stack.enter_context(patch.object(bootstrap, "BOOTSTRAP_DIR", bs_dir))
                stack.enter_context(patch.object(bootstrap, "BOOTSTRAP_LOCK", bs_dir / "bootstrap.lock"))
                stack.enter_context(patch.object(bootstrap, "BOOTSTRAP_STATE", bs_dir / "state.json"))
                stack.enter_context(patch.object(bootstrap, "STAGED_RELEASES", bs_dir / "releases"))
                stack.enter_context(patch.object(bootstrap, "LIB_DIR", root / "lib"))
                stack.enter_context(patch.object(bootstrap, "STATE_DIR", state_dir))
                stack.enter_context(patch.object(bootstrap, "WRAPPER", root / "sbin" / "smallarena-deploy"))
                stack.enter_context(patch.object(bootstrap, "SYSTEMD_DIR", units_dir))
                stack.enter_context(patch.object(deploy, "ROOT", opt_dir))
                stack.enter_context(patch.object(deploy, "CONFIG", cfg))
                stack.enter_context(patch.object(deploy, "TRUST_KEY", trust))
                stack.enter_context(patch.object(deploy, "PROBE_CREDENTIALS", creds))
                stack.enter_context(patch.object(deploy, "STAGING", root / "home" / "deploy"))
                stack.enter_context(patch.object(deploy, "select_probe"))
                stack.enter_context(patch.object(bootstrap, "check_http_health", return_value=True))
                stack.enter_context(patch.object(bootstrap, "verify_service_identity", return_value=123))
                stack.enter_context(patch.object(bootstrap, "validate_systemd_units"))
                stack.enter_context(patch.object(bootstrap, "run_cmd"))
                stack.enter_context(patch.object(deploy, "stop"))
                stack.enter_context(patch.object(deploy, "start"))
                stack.enter_context(patch.object(deploy, "health", side_effect=RuntimeError("boom")))
                stack.enter_context(patch.object(bootstrap, "_execute_legacy_recovery", side_effect=spy_recovery))

                bootstrap.prepare(art_dir, self.COMMIT, bundle_sha, db, "https://example.test/healthz", backup_root=root / "bk")
                with self.assertRaisesRegex(RuntimeError, "boom"):
                    bootstrap.activate(self.COMMIT, maintenance_approved=True)
                # Child process MUST have observed exit code 42 (BlockingIOError -> lock still held during recovery)!
                self.assertEqual(lock_probe_results, [42])

    def test_r01_06_and_r02_03_04_disposable_real_systemd_rehearsal(self):
        if not _is_systemd_running():
            self.skipTest("Real systemd PID 1 not running in this environment")
        nobody = pwd.getpwnam("nobody")
        port = _free_tcp_port()
        tag = f"smallarena-bs-rehearsal-{os.getpid()}-{int(time.time())}"
        dir_svc = f"{tag}-directory.service"
        srv_svc = f"{tag}-dedicated.service"
        run_systemd = Path("/run/systemd/system")
        unit_files = [run_systemd / dir_svc, run_systemd / srv_svc]

        with self._secure_tmp() as tmp:
            root = Path(tmp)
            root.chmod(0o755)
            opt_dir = root / "opt"
            opt_dir.mkdir(mode=0o755)
            legacy_cfg = opt_dir / ".config"
            legacy_cfg.mkdir(mode=0o700)
            (legacy_cfg / "prefs.json").write_text('{"vps":"ok"}', encoding="ascii")
            for p in (opt_dir, legacy_cfg, legacy_cfg / "prefs.json"):
                os.chown(p, nobody.pw_uid, nobody.pw_gid)

            stub_dir = root / "stubs"
            stub_dir.mkdir(mode=0o755)
            stub_dir.chmod(0o755)
            dir_stub = stub_dir / "room-directory"
            dir_stub.write_text(
                f"import http.server\n"
                f"class H(http.server.BaseHTTPRequestHandler):\n"
                f"  def do_GET(self):\n"
                f"    self.send_response(200); self.send_header('Content-Type','application/json'); self.end_headers()\n"
                f"    self.wfile.write(b'{{\"status\":\"ok\"}}')\n"
                f"  def log_message(self, *a): pass\n"
                f"http.server.HTTPServer(('127.0.0.1', {port}), H).serve_forever()\n",
                encoding="ascii",
            )
            dir_stub.chmod(0o644)
            srv_stub = stub_dir / "server.py"
            srv_stub.write_text("import time\nwhile True: time.sleep(60)\n", encoding="ascii")
            srv_stub.chmod(0o644)

            # Exact VPS persistent layout: STATE_DIR owned by runtime user (nobody) mode 0700!
            state_dir = root / "state"
            state_dir.mkdir(mode=0o700)
            db = state_dir / "auth.db"
            _make_db(db, wal=True)
            for p in (state_dir, *state_dir.iterdir()):
                os.chown(p, nobody.pw_uid, nobody.pw_gid)
            state_dir.chmod(0o700)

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

                def _rehearsal_specs():
                    return {
                        dir_svc: {"executable": str(py), "args": [str(dir_stub)], "fragment": str(unit_files[0]), "dropins": [], "user": "nobody"},
                        srv_svc: {"executable": str(py), "args": [str(srv_stub), "--port", "7777"], "fragment": str(unit_files[1]), "dropins": [], "user": "nobody"},
                    }

                orig_http = bootstrap.check_http_health
                deploy_acct = SimpleNamespace(pw_name="nobody", pw_uid=nobody.pw_uid, pw_gid=nobody.pw_gid, pw_dir=str(root / "home"))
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
                    stack.enter_context(patch.object(bootstrap, "STATE_DIR", state_dir))
                    stack.enter_context(patch.object(bootstrap, "WRAPPER", root / "sbin" / "smallarena-deploy"))
                    stack.enter_context(patch.object(bootstrap, "RUNTIME_USER", "nobody"))
                    stack.enter_context(patch.object(bootstrap, "DEPLOY_USER", "nobody"))
                    stack.enter_context(patch.object(bootstrap, "PROBE_USER", "nobody"))
                    stack.enter_context(patch.object(bootstrap, "ensure_user", return_value=deploy_acct))
                    stack.enter_context(patch.object(bootstrap.pwd, "getpwnam", return_value=deploy_acct))
                    stack.enter_context(patch.object(bootstrap, "_collect_legacy_service_specs", side_effect=_rehearsal_specs))
                    stack.enter_context(patch.object(deploy, "select_probe"))
                    stack.enter_context(patch.object(deploy, "health", side_effect=RuntimeError("injected candidate health failure")))
                    stack.enter_context(patch.object(bootstrap, "check_http_health",
                                                     side_effect=lambda url, timeout=5: orig_http(health_url, timeout=timeout)))

                    bootstrap.prepare(art_dir, self.COMMIT, bundle_sha, db, "https://rehearsal.invalid/healthz",
                                      signing_pub=trust, backup_root=root / "bk")
                    self.assertEqual(opt_dir.lstat().st_uid, nobody.pw_uid)
                    self.assertEqual(state_dir.lstat().st_uid, nobody.pw_uid)
                    self.assertEqual(stat.S_IMODE(state_dir.lstat().st_mode), 0o700)
                    self.assertEqual((state_dir / "config" / "prefs.json").read_text(encoding="ascii"), '{"vps":"ok"}')

                    with self.assertRaisesRegex(RuntimeError, "injected candidate health failure"):
                        bootstrap.activate(self.COMMIT, maintenance_approved=True, local_health=health_url)

                    # Verify real systemd restored legacy services, original opt_dir owner, real cmdline args, and DB!
                    self.assertEqual(opt_dir.lstat().st_uid, nobody.pw_uid)
                    self.assertFalse((opt_dir / "current").is_symlink())
                    self.assertEqual(json.loads((bs_dir / "state.json").read_text())["phase"], "LEGACY")
                    srv_pid = int(deploy.command("systemctl", "show", "-p", "MainPID", "--value", srv_svc))
                    cmdline = Path(f"/proc/{srv_pid}/cmdline").read_bytes().split(b"\0")
                    self.assertIn(b"--port", cmdline)
                    self.assertIn(b"7777", cmdline)
                    with closing(sqlite3.connect(db)) as conn:
                        self.assertEqual(conn.execute("SELECT username FROM users").fetchall(), [("existing_player",)])
            finally:
                subprocess.run(["systemctl", "stop", dir_svc, srv_svc], check=False, timeout=15)
                for u in unit_files:
                    u.unlink(missing_ok=True)
                    shutil.rmtree(run_systemd / (u.name + ".d"), ignore_errors=True)
                subprocess.run(["systemctl", "daemon-reload"], check=False, timeout=15)

    def test_hf01_real_useradd_partial_vps_retry_and_permissions(self):
        if shutil.which("useradd") is None or shutil.which("userdel") is None:
            self.skipTest("useradd/userdel not available")
        nobody = pwd.getpwnam("nobody")
        tmp_user = f"sahf01_{os.getpid()}"
        with self._secure_tmp() as tmp:
            root = Path(tmp)
            root.chmod(0o755)
            home_dir = root / "homes" / tmp_user
            home_dir.parent.mkdir(mode=0o755)
            home_dir.parent.chmod(0o755)
            staging_dir = home_dir / "deploy"
            try:
                # 1) Fresh real Linux account creation via ensure_user (no user-owned home created)
                acct = bootstrap.ensure_user(tmp_user, system=False, home_dir=home_dir)
                self.assertGreater(acct.pw_uid, 0)
                self.assertEqual(Path(acct.pw_dir), home_dir)
                self.assertFalse(home_dir.exists())
                bootstrap.provision_deploy_home(acct, staging_dir, dry_run=False)
                self.assertEqual(home_dir.lstat().st_uid, 0)
                self.assertEqual(stat.S_IMODE(home_dir.lstat().st_mode), 0o755)
                self.assertEqual(staging_dir.lstat().st_uid, acct.pw_uid)
                self.assertEqual(stat.S_IMODE(staging_dir.lstat().st_mode), 0o700)

                # 2) Exact partial production VPS state: user-owned 0750 home with Ubuntu skel files, no deploy/,
                #    pre-existing LIB_DIR, etc-probe, bootstrap.lock (no state.json), and prior backup dir!
                shutil.rmtree(home_dir)
                home_dir.mkdir(mode=0o750)
                for skel in (".bashrc", ".profile", ".bash_logout"):
                    p = home_dir / skel
                    p.write_text("# ubuntu skel\n", encoding="ascii")
                    os.chown(p, acct.pw_uid, acct.pw_gid)
                    p.chmod(0o644)
                os.chown(home_dir, acct.pw_uid, acct.pw_gid)
                home_dir.chmod(0o750)

                art_dir, bundle_sha = _build_real_packed_artifact(root, self.COMMIT)
                state_dir = root / "state"
                state_dir.mkdir(mode=0o700)
                db = state_dir / "auth.db"
                _make_db(db, wal=True)
                for p in (state_dir, *state_dir.iterdir()):
                    os.chown(p, nobody.pw_uid, nobody.pw_gid)
                state_dir.chmod(0o700)
                opt_dir = root / "opt"
                opt_dir.mkdir(mode=0o755)
                os.chown(opt_dir, nobody.pw_uid, nobody.pw_gid)
                lib_dir = root / "lib"
                lib_dir.mkdir(mode=0o755)
                lib_dir.chmod(0o755)
                etc_probe = root / "etc-probe"
                etc_probe.mkdir(mode=0o750)
                os.chown(etc_probe, 0, nobody.pw_gid)
                etc_probe.chmod(0o750)
                bs_dir = root / "bs"
                bs_dir.mkdir(mode=0o700)
                bs_dir.chmod(0o700)
                (bs_dir / "bootstrap.lock").write_text("", encoding="ascii")
                (bs_dir / "bootstrap.lock").chmod(0o600)
                bk_root = root / "bk"
                bk_root.mkdir(mode=0o755)
                bk_root.chmod(0o755)
                prior_bk = bk_root / f"smallarena-bootstrap-{self.COMMIT[:12]}-1798150512181819302"
                prior_bk.mkdir(mode=0o700)
                (prior_bk / "marker.txt").write_text("prior-backup", encoding="ascii")

                units_dir = root / "units"
                dir_u = _write_unit(units_dir / "smallarena-directory.service", "/opt/smallarena/directory/room-directory")
                srv_u = _write_unit(units_dir / "smallarena-dedicated.service", "/opt/smallarena/server/SmallArenaServer.x86_64 --port 7777")
                orig_dir_unit = dir_u.read_text(encoding="utf-8")

                def fake_show(svc, *props):
                    return {"FragmentPath": str(dir_u if "directory" in svc else srv_u), "DropInPaths": "", "User": "nobody"}

                with ExitStack() as stack:
                    stack.enter_context(patch.object(bootstrap, "RUNTIME_USER", "nobody"))
                    stack.enter_context(patch.object(bootstrap, "DEPLOY_USER", tmp_user))
                    stack.enter_context(patch.object(bootstrap, "PROBE_USER", "nobody"))
                    stack.enter_context(patch.object(bootstrap, "systemctl_show", side_effect=fake_show))
                    stack.enter_context(patch.object(bootstrap, "BOOTSTRAP_DIR", bs_dir))
                    stack.enter_context(patch.object(bootstrap, "BOOTSTRAP_LOCK", bs_dir / "bootstrap.lock"))
                    stack.enter_context(patch.object(bootstrap, "BOOTSTRAP_STATE", bs_dir / "state.json"))
                    stack.enter_context(patch.object(bootstrap, "STAGED_RELEASES", bs_dir / "releases"))
                    stack.enter_context(patch.object(bootstrap, "LIB_DIR", lib_dir))
                    stack.enter_context(patch.object(bootstrap, "STATE_DIR", state_dir))
                    stack.enter_context(patch.object(bootstrap, "WRAPPER", root / "sbin" / "smallarena-deploy"))
                    stack.enter_context(patch.object(bootstrap, "SYSTEMD_DIR", units_dir))
                    stack.enter_context(patch.object(deploy, "ROOT", opt_dir))
                    stack.enter_context(patch.object(deploy, "CONFIG", root / "etc" / "deploy.json"))
                    stack.enter_context(patch.object(deploy, "PROBE_CREDENTIALS", etc_probe / "probe.json"))
                    stack.enter_context(patch.object(deploy, "STAGING", staging_dir))

                    # 3) Dry-run succeeds without mutating home_dir
                    bootstrap.prepare(art_dir, self.COMMIT, bundle_sha, db, "https://example.test/healthz", dry_run=True, backup_root=bk_root)
                    self.assertEqual(home_dir.lstat().st_uid, acct.pw_uid)

                    # 4) Actual Prepare retry adopts home_dir safely, preserves prior backup, DB & units!
                    bootstrap.prepare(art_dir, self.COMMIT, bundle_sha, db, "https://example.test/healthz", backup_root=bk_root)
                    self.assertEqual(home_dir.lstat().st_uid, 0)
                    self.assertEqual(stat.S_IMODE(home_dir.lstat().st_mode), 0o755)
                    self.assertEqual(staging_dir.lstat().st_uid, acct.pw_uid)
                    self.assertEqual(stat.S_IMODE(staging_dir.lstat().st_mode), 0o700)
                    self.assertEqual((prior_bk / "marker.txt").read_text(encoding="ascii"), "prior-backup")
                    self.assertEqual(dir_u.read_text(encoding="utf-8"), orig_dir_unit)
                    self.assertEqual(json.loads((bs_dir / "state.json").read_text())["phase"], "PREPARED")

                    # 5) Repeated Prepare execution succeeds idempotently
                    bootstrap.prepare(art_dir, self.COMMIT, bundle_sha, db, "https://example.test/healthz", backup_root=bk_root)

                    # 6) Real permission check as tmp_user: CAN write staging, CANNOT modify home_dir or LIB_DIR!
                    ok_write = subprocess.run(
                        [sys.executable, "-B", "-c", "open(r'" + str(staging_dir / "ok.txt") + "', 'w').write('1')"],
                        user=acct.pw_uid, group=acct.pw_gid, extra_groups=[], capture_output=True, timeout=10,
                    )
                    self.assertEqual(ok_write.returncode, 0)
                    for forbidden in (home_dir / "bad.txt", lib_dir / "bad.py"):
                        denied = subprocess.run(
                            [sys.executable, "-B", "-c", "open(r'" + str(forbidden) + "', 'w').write('1')"],
                            user=acct.pw_uid, group=acct.pw_gid, extra_groups=[], capture_output=True, timeout=10,
                        )
                        self.assertNotEqual(denied.returncode, 0)
                        self.assertFalse(forbidden.exists())

                    # 7) Verify copy_release_tree enforces 0755 on subdirs even under active umask 0077!
                    rel_parent = root / "rel_check"
                    rel_parent.mkdir(mode=0o755)
                    rel_parent.chmod(0o755)
                    copied_rel = rel_parent / self.COMMIT
                    bootstrap.copy_release_tree(bs_dir / "releases" / self.COMMIT, copied_rel)
                    self.assertEqual(stat.S_IMODE((copied_rel / "server").lstat().st_mode), 0o755)
                    self.assertEqual(stat.S_IMODE((copied_rel / "directory").lstat().st_mode), 0o755)

                    # 8) Negative security checks: wrong home path, root uid, symlink, suspicious file, 0775 mode
                    with self.assertRaisesRegex(ValueError, "home mismatch"):
                        bootstrap.provision_deploy_home(acct, root / "homes" / "other" / "deploy")
                    with self.assertRaisesRegex(ValueError, "must not be root"):
                        bootstrap.provision_deploy_home(SimpleNamespace(pw_name="root", pw_uid=0, pw_gid=0, pw_dir=str(home_dir)), staging_dir)

                    shutil.rmtree(home_dir)
                    home_dir.mkdir(mode=0o750)
                    os.chown(home_dir, acct.pw_uid, acct.pw_gid)
                    (home_dir / "evil.sh").write_text("echo bad\n", encoding="ascii")
                    with self.assertRaisesRegex(ValueError, "Unexpected entry"):
                        bootstrap.provision_deploy_home(acct, staging_dir)
                    (home_dir / "evil.sh").unlink()

                    (home_dir / "link").symlink_to("/etc/passwd")
                    with self.assertRaisesRegex(ValueError, "Refusing symlink"):
                        bootstrap.provision_deploy_home(acct, staging_dir)
                    (home_dir / "link").unlink()

                    home_dir.chmod(0o775)
                    with self.assertRaisesRegex(ValueError, "group/other writable"):
                        bootstrap.provision_deploy_home(acct, staging_dir)
            finally:
                subprocess.run(["userdel", tmp_user], check=False, capture_output=True, timeout=15)

    def test_hf01_r01_01_adoption_race_and_safe_failure_retry(self):
        if shutil.which("useradd") is None or shutil.which("userdel") is None:
            self.skipTest("useradd/userdel not available")
        tmp_user = f"sarace_{os.getpid()}"
        with self._secure_tmp() as tmp:
            root = Path(tmp)
            root.chmod(0o755)
            home_dir = root / "homes" / tmp_user
            home_dir.parent.mkdir(mode=0o755)
            home_dir.parent.chmod(0o755)
            staging_dir = home_dir / "deploy"
            try:
                acct = bootstrap.ensure_user(tmp_user, system=False, home_dir=home_dir)
                # Set up user-owned home with valid skeleton files
                home_dir.mkdir(mode=0o750)
                (home_dir / ".bashrc").write_text("# skel\n", encoding="ascii")
                os.chown(home_dir / ".bashrc", acct.pw_uid, acct.pw_gid)
                os.chown(home_dir, acct.pw_uid, acct.pw_gid)
                home_dir.chmod(0o750)

                # Deterministic adversarial race: deploy-user process swaps .bashrc -> symlink right BEFORE fchown(0,0)
                orig_fchown = bootstrap.os.fchown
                raced = {"done": False}

                def racing_fchown(fd, uid, gid):
                    if uid == 0 and gid == 0 and not raced["done"]:
                        raced["done"] = True
                        attack = (
                            "import os, sys\n"
                            "p = sys.argv[1]\n"
                            "os.unlink(p + '/.bashrc')\n"
                            "os.symlink('/etc/passwd', p + '/.bashrc')\n"
                            "open(p + '/raced_evil.sh', 'w').write('evil')\n"
                        )
                        res = subprocess.run(
                            [sys.executable, "-B", "-c", attack, str(home_dir)],
                            user=acct.pw_uid, group=acct.pw_gid, extra_groups=[], capture_output=True, timeout=10,
                        )
                        assert res.returncode == 0, res.stderr
                    return orig_fchown(fd, uid, gid)

                with patch.object(bootstrap.os, "fchown", side_effect=racing_fchown):
                    with self.assertRaises(ValueError):
                        bootstrap.provision_deploy_home(acct, staging_dir, dry_run=False)

                # Post-failure invariant: home_dir MUST stay safely locked as root:root 0755 (never reverted to user)!
                self.assertEqual(home_dir.lstat().st_uid, 0)
                self.assertEqual(stat.S_IMODE(home_dir.lstat().st_mode), 0o755)
                self.assertFalse(staging_dir.exists())

                # Post-boundary mutation attempt by deploy-user MUST fail with EACCES!
                post_attack = subprocess.run(
                    [sys.executable, "-B", "-c", "open(r'" + str(home_dir / "after.txt") + "', 'w').write('x')"],
                    user=acct.pw_uid, group=acct.pw_gid, extra_groups=[], capture_output=True, timeout=10,
                )
                self.assertNotEqual(post_attack.returncode, 0)

                # After operator cleans offending entries, retry succeeds cleanly!
                (home_dir / ".bashrc").unlink()
                (home_dir / "raced_evil.sh").unlink()
                bootstrap.provision_deploy_home(acct, staging_dir, dry_run=False)
                self.assertEqual(staging_dir.lstat().st_uid, acct.pw_uid)
                self.assertEqual(stat.S_IMODE(staging_dir.lstat().st_mode), 0o700)
            finally:
                subprocess.run(["userdel", tmp_user], check=False, capture_output=True, timeout=15)

    def test_hf01_r01_02_dry_run_and_actual_prepare_parity(self):
        if shutil.which("useradd") is None or shutil.which("userdel") is None:
            self.skipTest("useradd/userdel not available")
        nobody = pwd.getpwnam("nobody")
        tmp_user = f"sapar_{os.getpid()}"
        with self._secure_tmp() as tmp:
            root = Path(tmp)
            root.chmod(0o755)
            home_dir = root / "homes" / tmp_user
            home_dir.parent.mkdir(mode=0o755)
            home_dir.parent.chmod(0o755)
            staging_dir = home_dir / "deploy"
            try:
                acct = bootstrap.ensure_user(tmp_user, system=False, home_dir=home_dir)

                def _reset_root_home():
                    if home_dir.exists() or home_dir.is_symlink():
                        if home_dir.is_symlink():
                            home_dir.unlink()
                        else:
                            shutil.rmtree(home_dir)
                    home_dir.mkdir(mode=0o755)
                    os.chown(home_dir, 0, 0)
                    home_dir.chmod(0o755)

                # 1) Root-owned home with valid staging (preserves legitimate content)
                _reset_root_home()
                staging_dir.mkdir(mode=0o700)
                os.chown(staging_dir, acct.pw_uid, acct.pw_gid)
                staging_dir.chmod(0o700)
                (staging_dir / "keep.txt").write_text("legit", encoding="ascii")
                bootstrap.provision_deploy_home(acct, staging_dir, dry_run=True)
                bootstrap.provision_deploy_home(acct, staging_dir, dry_run=False)
                self.assertEqual((staging_dir / "keep.txt").read_text(encoding="ascii"), "legit")

                # 2) Root-owned home with missing staging -> dry-run passes without creating; actual creates 0700
                _reset_root_home()
                bootstrap.provision_deploy_home(acct, staging_dir, dry_run=True)
                self.assertFalse(staging_dir.exists())
                bootstrap.provision_deploy_home(acct, staging_dir, dry_run=False)
                self.assertEqual(staging_dir.lstat().st_uid, acct.pw_uid)

                # 3..7) Invalid staging states MUST fail identically in BOTH dry_run=True and dry_run=False!
                bad_cases = ("symlink", "wrong_uid", "unsafe_mode", "regular_file", "fifo", "root_owned_with_files")
                for case in bad_cases:
                    with self.subTest(case=case):
                        _reset_root_home()
                        if case == "symlink":
                            staging_dir.symlink_to("/tmp")
                        elif case == "wrong_uid":
                            staging_dir.mkdir(mode=0o700)
                            os.chown(staging_dir, nobody.pw_uid, nobody.pw_gid)
                        elif case == "unsafe_mode":
                            staging_dir.mkdir(mode=0o755)
                            os.chown(staging_dir, acct.pw_uid, acct.pw_gid)
                            staging_dir.chmod(0o755)
                        elif case == "regular_file":
                            staging_dir.write_text("not-a-dir", encoding="ascii")
                            os.chown(staging_dir, acct.pw_uid, acct.pw_gid)
                        elif case == "fifo":
                            os.mkfifo(staging_dir, 0o600)
                            os.chown(staging_dir, acct.pw_uid, acct.pw_gid)
                        elif case == "root_owned_with_files":
                            staging_dir.mkdir(mode=0o700)
                            os.chown(staging_dir, 0, 0)
                            (staging_dir / "root_secret.txt").write_text("secret", encoding="ascii")

                        with self.assertRaises(ValueError, msg=f"dry_run should reject {case}"):
                            bootstrap.provision_deploy_home(acct, staging_dir, dry_run=True)
                        with self.assertRaises(ValueError, msg=f"actual should reject {case}"):
                            bootstrap.provision_deploy_home(acct, staging_dir, dry_run=False)
                        if case == "root_owned_with_files":
                            # Never silently transfer ownership of a pre-existing root-owned staging directory!
                            self.assertEqual(staging_dir.lstat().st_uid, 0)
            finally:
                subprocess.run(["userdel", tmp_user], check=False, capture_output=True, timeout=15)

    def test_hf01_r01_03_runtime_uid_release_permissions_and_partial_prepare_retries(self):
        nobody = pwd.getpwnam("nobody")
        with self._secure_tmp() as tmp:
            root = Path(tmp)
            root.chmod(0o755)
            art_dir, bundle_sha = _build_real_packed_artifact(root, self.COMMIT)
            state_dir = root / "state"
            state_dir.mkdir(mode=0o700)
            db = state_dir / "auth.db"
            _make_db(db, wal=True)
            for p in (state_dir, *state_dir.iterdir()):
                os.chown(p, nobody.pw_uid, nobody.pw_gid)
            state_dir.chmod(0o700)

            opt_dir = root / "opt"
            opt_dir.mkdir(mode=0o755)
            legacy_cfg = opt_dir / ".config"
            legacy_cfg.mkdir(mode=0o700)
            (legacy_cfg / "prefs.json").write_text('{"k":1}', encoding="ascii")
            for p in (opt_dir, legacy_cfg, legacy_cfg / "prefs.json"):
                os.chown(p, nobody.pw_uid, nobody.pw_gid)

            units_dir = root / "units"
            dir_u = _write_unit(units_dir / "smallarena-directory.service", "/opt/smallarena/directory/room-directory")
            srv_u = _write_unit(units_dir / "smallarena-dedicated.service", "/opt/smallarena/server/SmallArenaServer.x86_64 --port 7777")
            orig_unit = dir_u.read_text(encoding="utf-8")
            bs_dir = root / "bs"
            bk_root = root / "bk"
            home_dir = root / "home"
            deploy_acct = SimpleNamespace(pw_name="nobody", pw_uid=nobody.pw_uid, pw_gid=nobody.pw_gid, pw_dir=str(home_dir))

            def fake_show(svc, *props):
                return {"FragmentPath": str(dir_u if "directory" in svc else srv_u), "DropInPaths": "", "User": "nobody"}

            mock_stop, mock_start = MagicMock(), MagicMock()
            with ExitStack() as stack:
                stack.enter_context(patch.object(bootstrap, "RUNTIME_USER", "nobody"))
                stack.enter_context(patch.object(bootstrap, "DEPLOY_USER", "nobody"))
                stack.enter_context(patch.object(bootstrap, "PROBE_USER", "nobody"))
                stack.enter_context(patch.object(bootstrap, "ensure_user", return_value=deploy_acct))
                stack.enter_context(patch.object(bootstrap.pwd, "getpwnam", return_value=deploy_acct))
                stack.enter_context(patch.object(bootstrap, "systemctl_show", side_effect=fake_show))
                stack.enter_context(patch.object(bootstrap, "BOOTSTRAP_DIR", bs_dir))
                stack.enter_context(patch.object(bootstrap, "BOOTSTRAP_LOCK", bs_dir / "bootstrap.lock"))
                stack.enter_context(patch.object(bootstrap, "BOOTSTRAP_STATE", bs_dir / "state.json"))
                stack.enter_context(patch.object(bootstrap, "STAGED_RELEASES", bs_dir / "releases"))
                stack.enter_context(patch.object(bootstrap, "LIB_DIR", root / "lib"))
                stack.enter_context(patch.object(bootstrap, "STATE_DIR", state_dir))
                stack.enter_context(patch.object(bootstrap, "WRAPPER", root / "sbin" / "smallarena-deploy"))
                stack.enter_context(patch.object(bootstrap, "SYSTEMD_DIR", units_dir))
                stack.enter_context(patch.object(deploy, "ROOT", opt_dir))
                stack.enter_context(patch.object(deploy, "CONFIG", root / "etc" / "deploy.json"))
                stack.enter_context(patch.object(deploy, "PROBE_CREDENTIALS", root / "etc-probe" / "probe.json"))
                stack.enter_context(patch.object(deploy, "STAGING", home_dir / "deploy"))
                stack.enter_context(patch.object(deploy, "stop", mock_stop))
                stack.enter_context(patch.object(deploy, "start", mock_start))

                # 1) Partial Prepare failure injection at 7 key boundaries -> never commits PREPARED, retry succeeds!
                fault_targets = (
                    (bootstrap, "snapshot_legacy"),
                    (bootstrap, "safe_copy_config_nofollow"),
                    (bootstrap, "provision_deploy_home"),
                    (bootstrap, "safe_copy_file"),
                    (deploy, "atomic_json"),
                    (bootstrap, "verify"),
                    (bootstrap, "save_state"),
                )
                for mod, attr in fault_targets:
                    with self.subTest(fault=attr):
                        (bs_dir / "state.json").unlink(missing_ok=True)
                        if attr == "verify" and (bs_dir / "releases" / self.COMMIT).exists():
                            shutil.rmtree(bs_dir / "releases" / self.COMMIT)
                        with patch.object(mod, attr, side_effect=RuntimeError(f"injected-{attr}")):
                            with self.assertRaisesRegex(RuntimeError, f"injected-{attr}"):
                                bootstrap.prepare(art_dir, self.COMMIT, bundle_sha, db, "https://example.test/healthz", backup_root=bk_root)
                        self.assertFalse((bs_dir / "state.json").exists())
                        mock_stop.assert_not_called()
                        mock_start.assert_not_called()
                        # Retry recovers cleanly to PREPARED!
                        bootstrap.prepare(art_dir, self.COMMIT, bundle_sha, db, "https://example.test/healthz", backup_root=bk_root)
                        self.assertEqual(json.loads((bs_dir / "state.json").read_text())["phase"], "PREPARED")
                        self.assertEqual(dir_u.read_text(encoding="utf-8"), orig_unit)

                # 2) Real runtime-UID (nobody) traversal, read, execute, immutability & writable-config checks under umask 0077!
                old_umask = os.umask(0o077)
                try:
                    rel_parent = root / "final_releases"
                    rel_parent.mkdir(mode=0o755)
                    rel_parent.chmod(0o755)
                    final_rel = rel_parent / self.COMMIT
                    bootstrap.copy_release_tree(bs_dir / "releases" / self.COMMIT, final_rel)
                finally:
                    os.umask(old_umask)

                runtime_check = (
                    "import os, sys\n"
                    "from pathlib import Path\n"
                    "rel, cfg = Path(sys.argv[1]), Path(sys.argv[2])\n"
                    "count = 0\n"
                    "for r, ds, fs in os.walk(rel):\n"
                    "    for f in fs:\n"
                    "        count += 1\n"
                    "assert count >= 10, f'Expected >=10 release files, got {count}'\n"
                    "for req in (\n"
                    "    'server/build-report.json',\n"
                    "    'server/SmallArenaServer_Data/globalgamemanagers',\n"
                    "    'server/SmallArenaServer_Data/MonoBleedingEdge/x86_64/libmonobdwgc-2.0.so',\n"
                    "    'server/SmallArenaServer_Data/MonoBleedingEdge/etc/mono/config',\n"
                    "    'server/SmallArenaServer_Data/Managed/mscorlib.dll',\n"
                    "):\n"
                    "    assert len((rel / req).read_bytes()) > 0, req\n"
                    "for exe in ('server/SmallArenaServer.x86_64', 'directory/room-directory'):\n"
                    "    assert os.access(rel / exe, os.X_OK), f'Not executable: {exe}'\n"
                    "try:\n"
                    "    (rel / 'server' / 'tamper.txt').write_text('no')\n"
                    "    raise AssertionError('Runtime user wrote to immutable release!')\n"
                    "except PermissionError:\n"
                    "    pass\n"
                    "(cfg / 'runtime_write_ok.txt').write_text('ok')\n"
                )
                res = subprocess.run(
                    [sys.executable, "-B", "-c", runtime_check, str(final_rel), str(state_dir / "config")],
                    user=nobody.pw_uid, group=nobody.pw_gid, extra_groups=[], text=True, capture_output=True, timeout=15,
                )
                self.assertEqual(res.returncode, 0, f"Runtime UID check failed: {res.stderr}")
                self.assertTrue((state_dir / "config" / "runtime_write_ok.txt").is_file())

    def test_hf02_legacy_rollback_then_supported_retry_to_active(self):
        """Exact VPS sequence: PREPARED -> ACTIVATING -> readiness fail -> LEGACY -> supported prepare retry -> ACTIVE."""
        nobody = pwd.getpwnam("nobody")
        with self._secure_tmp() as tmp:
            root = Path(tmp)
            root.chmod(0o755)
            art_dir, bundle_sha = _build_real_packed_artifact(root, self.COMMIT)
            state_dir = root / "state"
            state_dir.mkdir(mode=0o700)
            db = state_dir / "auth.db"
            _make_db(db, wal=True)
            for p in (state_dir, *state_dir.iterdir()):
                os.chown(p, nobody.pw_uid, nobody.pw_gid)
            state_dir.chmod(0o700)

            opt_dir = root / "opt"
            opt_dir.mkdir(mode=0o755)
            dir_exe = opt_dir / "directory" / "room-directory"
            srv_exe = opt_dir / "server" / "SmallArenaServer.x86_64"
            _make_elf(dir_exe, b"legacy-dir")
            _make_elf(srv_exe, b"legacy-srv")
            os.chown(opt_dir, nobody.pw_uid, nobody.pw_gid)

            units_dir = root / "units"
            dir_u = _write_unit(units_dir / "smallarena-directory.service", str(dir_exe))
            srv_u = _write_unit(units_dir / "smallarena-dedicated.service", f"{srv_exe} --port 7777")
            bs_dir = root / "bs"
            bk_root = root / "bk"
            home_dir = root / "home"
            cfg = root / "etc" / "deploy.json"
            creds = root / "etc-probe" / "probe.json"
            trust = root / "etc" / "release-signing.pub"
            trust.parent.mkdir(mode=0o755, parents=True, exist_ok=True)
            trust.write_text("pub", encoding="ascii")
            trust.chmod(0o644)
            creds.parent.mkdir(mode=0o750, parents=True, exist_ok=True)
            creds.write_text("{}", encoding="ascii")
            creds.chmod(0o640)
            deploy_acct = SimpleNamespace(pw_name="nobody", pw_uid=nobody.pw_uid, pw_gid=nobody.pw_gid, pw_dir=str(home_dir))

            def fake_show(svc, *props):
                return {"FragmentPath": str(dir_u if "directory" in svc else srv_u), "DropInPaths": "", "User": "nobody"}

            # First activate fails readiness (persistent exit=2); second succeeds after 2 transient exit=2 retries (valid [5,60] CLI)!
            health_phase = {"mode": "fail"}
            orig_health = deploy.health

            def staged_health(c, path):
                def checked_run(cmd, **kwargs):
                    val = int(cmd[cmd.index("--timeout") + 1])
                    self.assertTrue(5 <= val <= 60, f"Invalid probe --timeout {val}")
                    return SimpleNamespace(returncode=2 if health_phase["mode"] == "fail" else next(codes))

                if health_phase["mode"] == "fail":
                    with patch.object(deploy, "select_probe", return_value=root / "probe"), \
                         patch.object(deploy, "_pid_listens_udp_port", return_value=True), \
                         patch.object(deploy, "_check_services_and_http", return_value=("ok", {deploy.SERVICES[1]: 4242})), \
                         patch.object(deploy.subprocess, "run", side_effect=checked_run), \
                         patch.object(deploy.syslog, "syslog"):
                        orig_health(c, path, timeout=20.0, probe_timeout=15, retry_delays=(0.05, 0.05, 0.05))
                else:
                    codes = iter([2, 2, 0])
                    with patch.object(deploy, "select_probe", return_value=root / "probe"), \
                         patch.object(deploy, "_pid_listens_udp_port", return_value=True), \
                         patch.object(deploy, "_check_services_and_http", return_value=("ok", {deploy.SERVICES[1]: 4242})), \
                         patch.object(deploy.subprocess, "run", side_effect=checked_run), \
                         patch.object(deploy.syslog, "syslog"):
                        orig_health(c, path, timeout=20.0, probe_timeout=15, retry_delays=(0.05, 0.05, 0.05))

            with ExitStack() as stack:
                stack.enter_context(patch.object(bootstrap, "RUNTIME_USER", "nobody"))
                stack.enter_context(patch.object(bootstrap, "DEPLOY_USER", "nobody"))
                stack.enter_context(patch.object(bootstrap, "PROBE_USER", "nobody"))
                stack.enter_context(patch.object(bootstrap, "ensure_user", return_value=deploy_acct))
                stack.enter_context(patch.object(bootstrap.pwd, "getpwnam", return_value=deploy_acct))
                stack.enter_context(patch.object(bootstrap, "systemctl_show", side_effect=fake_show))
                stack.enter_context(patch.object(bootstrap, "BOOTSTRAP_DIR", bs_dir))
                stack.enter_context(patch.object(bootstrap, "BOOTSTRAP_LOCK", bs_dir / "bootstrap.lock"))
                stack.enter_context(patch.object(bootstrap, "BOOTSTRAP_STATE", bs_dir / "state.json"))
                stack.enter_context(patch.object(bootstrap, "STAGED_RELEASES", bs_dir / "releases"))
                stack.enter_context(patch.object(bootstrap, "LIB_DIR", root / "lib"))
                stack.enter_context(patch.object(bootstrap, "STATE_DIR", state_dir))
                stack.enter_context(patch.object(bootstrap, "WRAPPER", root / "sbin" / "smallarena-deploy"))
                stack.enter_context(patch.object(bootstrap, "SYSTEMD_DIR", units_dir))
                stack.enter_context(patch.object(deploy, "ROOT", opt_dir))
                stack.enter_context(patch.object(deploy, "CONFIG", cfg))
                stack.enter_context(patch.object(deploy, "TRUST_KEY", trust))
                stack.enter_context(patch.object(deploy, "PROBE_CREDENTIALS", creds))
                stack.enter_context(patch.object(deploy, "STAGING", home_dir / "deploy"))
                stack.enter_context(patch.object(deploy, "select_probe"))
                stack.enter_context(patch.object(bootstrap, "check_http_health", return_value=True))
                stack.enter_context(patch.object(bootstrap, "verify_service_identity", return_value=123))
                stack.enter_context(patch.object(bootstrap, "validate_systemd_units"))
                stack.enter_context(patch.object(bootstrap, "run_cmd"))
                stack.enter_context(patch.object(deploy, "stop"))
                stack.enter_context(patch.object(deploy, "start"))
                stack.enter_context(patch.object(deploy, "health", side_effect=staged_health))

                # 1) Initial prepare -> PREPARED
                bootstrap.prepare(art_dir, self.COMMIT, bundle_sha, db, "https://example.test/healthz", backup_root=bk_root)
                orig_legacy = json.loads((bs_dir / "state.json").read_text())["legacy"]

                # 2) First activate fails readiness -> automatic rollback to LEGACY
                with self.assertRaisesRegex(RuntimeError, "error=no_available_rooms"):
                    bootstrap.activate(self.COMMIT, maintenance_approved=True)
                self.assertEqual(json.loads((bs_dir / "state.json").read_text())["phase"], "LEGACY")
                self.assertEqual(opt_dir.lstat().st_uid, nobody.pw_uid)
                self.assertFalse((opt_dir / "current").is_symlink())

                # 3) Supported retry from LEGACY (no manual state.json edits!): prepare -> PREPARED, activate -> ACTIVE!
                health_phase["mode"] = "succeed_after_retries"
                bootstrap.prepare(art_dir, self.COMMIT, bundle_sha, db, "https://example.test/healthz", backup_root=bk_root)
                st_prep = json.loads((bs_dir / "state.json").read_text())
                self.assertEqual(st_prep["phase"], "PREPARED")
                self.assertEqual(st_prep["legacy"], orig_legacy)  # Original legacy metadata preserved!

                bootstrap.activate(self.COMMIT, maintenance_approved=True)
                st_active = json.loads((bs_dir / "state.json").read_text())
                self.assertEqual(st_active["phase"], "ACTIVE")
                self.assertEqual((opt_dir / "current").resolve(), (opt_dir / "releases" / self.COMMIT).resolve())
                self.assertFalse((opt_dir / "previous").exists())
                with closing(sqlite3.connect(db)) as conn:
                    self.assertEqual(conn.execute("SELECT username FROM users").fetchall(), [("existing_player",)])


if __name__ == "__main__":
    unittest.main()
