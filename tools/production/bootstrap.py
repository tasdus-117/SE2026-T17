"""Initial production VPS bootstrap and legacy migration (Python stdlib only)."""
import argparse
import fcntl
import json
import os
import platform
import pwd
import re
import shutil
import sqlite3
import stat
import subprocess
import sys
import tempfile
import time
import urllib.error
import urllib.request
from contextlib import closing, ExitStack
from pathlib import Path, PurePosixPath

import deploy
from release import DIRECTORY, NATIVE, SERVER, digest, elf, require, verify, verify_artifact

LIB_DIR = Path("/usr/local/lib/smallarena")
WRAPPER = Path("/usr/local/sbin/smallarena-deploy")
SUDOERS = Path("/etc/sudoers.d/smallarena-deploy")
SYSTEMD_DIR = Path("/etc/systemd/system")
BACKUP_ROOT = Path("/var/backups")
STATE_DIR = Path("/var/lib/smallarena")
BOOTSTRAP_DIR = Path("/var/lib/smallarena-bootstrap")
BOOTSTRAP_LOCK = BOOTSTRAP_DIR / "bootstrap.lock"
BOOTSTRAP_STATE = BOOTSTRAP_DIR / "state.json"
STAGED_RELEASES = BOOTSTRAP_DIR / "releases"
DROPIN_NAME = "10-smallarena-release.conf"
DEPLOY_USER = "smallarena-deploy"
PROBE_USER = "smallarena-probe"
RUNTIME_USER = "smallarena"
REQUIRED_TOOLS = ("python3", "openssl", "systemctl", "runuser", "visudo")
ARTIFACT_FILES = ("SHA256SUMS.txt", "deployment.tar.gz", "SmallArena-Windows-x64.zip", "manifest.json", "admission-probe")
LOCAL_HEALTH = "http://127.0.0.1:18080/healthz"

_SECRET_RE = re.compile(
    r"(?i)((?:(?:--?)?(?:password|passwd|secret|token|key|api[-_]?key|auth)\s*[= ]\s*|bearer\s+))([^\s\"']+)"
)


def redact_text(text):
    """Scrub likely secret/token values from diagnostic output."""
    return _SECRET_RE.sub(r"\1[redacted]", str(text))


def run_cmd(args, timeout=30, check=True, input_text=None):
    return subprocess.run(args, text=True, input=input_text, capture_output=True, timeout=timeout, check=check)


def ensure_secure_dir(path, mode=0o755, uid=0, gid=0):
    """Create or validate a directory whose ancestors are all root-owned and non-writable by others."""
    require(path.is_absolute(), f"Path must be absolute: {path}")
    # Validate all existing ancestors first.
    for ancestor in reversed(path.parents):
        if ancestor.exists() or ancestor.is_symlink():
            deploy.secure_path(ancestor, directory=True)
    # Create missing chain component-by-component without following symlinks.
    missing = []
    cur = path
    while not (cur.exists() or cur.is_symlink()):
        missing.append(cur)
        cur = cur.parent
    for directory in reversed(missing):
        os.mkdir(directory, mode)
        os.chown(directory, uid, gid)
        os.chmod(directory, mode)
    meta = path.lstat()
    require(stat.S_ISDIR(meta.st_mode) and not stat.S_ISLNK(meta.st_mode), f"Expected real directory: {path}")
    require(meta.st_uid == uid and (uid != 0 or not meta.st_mode & 0o022),
            f"Untrusted directory ownership/permissions: {path}")
    return path


def safe_copy_file(src, dst, mode=0o644, uid=0, gid=0, max_bytes=None):
    """Copy a regular file without following symlinks into a verified root-owned destination."""
    deploy.secure_path(dst.parent, directory=True)
    if dst.exists() or dst.is_symlink():
        meta = dst.lstat()
        require(stat.S_ISREG(meta.st_mode), f"Refusing to overwrite non-regular destination: {dst}")
    fd = os.open(src, os.O_RDONLY | os.O_NOFOLLOW | os.O_NONBLOCK)
    try:
        st = os.fstat(fd)
        require(stat.S_ISREG(st.st_mode), f"Source is not a regular file: {src}")
        if max_bytes is not None:
            require(st.st_size <= max_bytes, f"Source file exceeds limit: {src}")
        with os.fdopen(fd, "rb") as src_stream:
            fd = -1
            with tempfile.NamedTemporaryFile(dir=dst.parent, prefix=".tmp-", delete=False) as tmp:
                tmp_path = Path(tmp.name)
                try:
                    shutil.copyfileobj(src_stream, tmp, 1024 * 1024)
                    tmp.flush()
                    os.fsync(tmp.fileno())
                    os.fchown(tmp.fileno(), uid, gid)
                    os.fchmod(tmp.fileno(), mode)
                except Exception:
                    tmp_path.unlink(missing_ok=True)
                    raise
        os.replace(tmp_path, dst)
        deploy.sync_directory(dst.parent)
    finally:
        if fd >= 0:
            os.close(fd)


def safe_copy_config_nofollow(src_dir, dst_dir, uid, gid):
    """Migrate legacy runtime .config as the unprivileged runtime user without following symlinks."""
    if not (src_dir.exists() or src_dir.is_symlink()):
        return
    src_meta = src_dir.lstat()
    require(stat.S_ISDIR(src_meta.st_mode) and not stat.S_ISLNK(src_meta.st_mode),
            f"Refusing to migrate non-directory legacy config: {src_dir}")
    # Parent of STATE_DIR (e.g., /var/lib) must be root-owned; STATE_DIR itself is runtime-owned (0700 smallarena).
    deploy.secure_path(dst_dir.parent.parent, directory=True)
    state_meta = dst_dir.parent.lstat()
    require(stat.S_ISDIR(state_meta.st_mode) and not stat.S_ISLNK(state_meta.st_mode)
            and state_meta.st_uid in (uid, 0),
            f"Untrusted persistent state directory: {dst_dir.parent}")
    if dst_dir.is_symlink():
        raise ValueError(f"Refusing symlink runtime config destination: {dst_dir}")
    if dst_dir.is_dir() and any(dst_dir.iterdir()):
        return

    # Execute copy inside a privilege-dropped child process so root never writes under runtime-owned STATE_DIR.
    helper = (
        "import os, shutil, stat, sys\n"
        "from pathlib import Path\n"
        "src_dir, dst_dir = Path(sys.argv[1]), Path(sys.argv[2])\n"
        "tmp_dir = dst_dir.parent / f'.config-migrating-{os.getpid()}'\n"
        "if tmp_dir.exists() or tmp_dir.is_symlink(): raise ValueError('Stale staging dir')\n"
        "def walk(s_fd, d_fd):\n"
        "    for name in os.listdir(s_fd):\n"
        "        st = os.lstat(name, dir_fd=s_fd)\n"
        "        if stat.S_ISLNK(st.st_mode): raise ValueError(f'Refusing symlink in legacy runtime config: {name}')\n"
        "        if stat.S_ISDIR(st.st_mode):\n"
        "            cs = os.open(name, os.O_RDONLY | os.O_DIRECTORY | os.O_NOFOLLOW, dir_fd=s_fd)\n"
        "            try:\n"
        "                os.mkdir(name, 0o700, dir_fd=d_fd)\n"
        "                cd = os.open(name, os.O_RDONLY | os.O_DIRECTORY | os.O_NOFOLLOW, dir_fd=d_fd)\n"
        "                try: walk(cs, cd)\n"
        "                finally: os.close(cd)\n"
        "            finally: os.close(cs)\n"
        "        elif stat.S_ISREG(st.st_mode):\n"
        "            inf = os.open(name, os.O_RDONLY | os.O_NOFOLLOW | os.O_NONBLOCK, dir_fd=s_fd)\n"
        "            try:\n"
        "                if not stat.S_ISREG(os.fstat(inf).st_mode): raise ValueError(f'Non-regular file: {name}')\n"
        "                outf = os.open(name, os.O_WRONLY | os.O_CREAT | os.O_EXCL | os.O_NOFOLLOW, 0o600, dir_fd=d_fd)\n"
        "                try:\n"
        "                    with os.fdopen(inf, 'rb') as sf, os.fdopen(outf, 'wb') as df:\n"
        "                        inf = outf = -1\n"
        "                        shutil.copyfileobj(sf, df, 1024 * 1024)\n"
        "                        df.flush(); os.fsync(df.fileno())\n"
        "                finally:\n"
        "                    if outf >= 0: os.close(outf)\n"
        "            finally:\n"
        "                if inf >= 0: os.close(inf)\n"
        "        else:\n"
        "            raise ValueError(f'Refusing special file in legacy runtime config: {name}')\n"
        "os.mkdir(tmp_dir, 0o700)\n"
        "try:\n"
        "    sr = os.open(src_dir, os.O_RDONLY | os.O_DIRECTORY | os.O_NOFOLLOW)\n"
        "    try:\n"
        "        dr = os.open(tmp_dir, os.O_RDONLY | os.O_DIRECTORY | os.O_NOFOLLOW)\n"
        "        try: walk(sr, dr)\n"
        "        finally: os.close(dr)\n"
        "    finally: os.close(sr)\n"
        "    if dst_dir.exists() or dst_dir.is_symlink():\n"
        "        if dst_dir.is_symlink() or not dst_dir.is_dir(): raise ValueError('Invalid dst_dir')\n"
        "        if any(dst_dir.iterdir()): shutil.rmtree(tmp_dir); sys.exit(0)\n"
        "        dst_dir.rmdir()\n"
        "    os.rename(tmp_dir, dst_dir)\n"
        "except Exception:\n"
        "    shutil.rmtree(tmp_dir, ignore_errors=True)\n"
        "    raise\n"
    )
    run_kwargs = dict(text=True, capture_output=True, timeout=60, check=False)
    if os.geteuid() == 0 and uid != 0:
        run_kwargs.update(user=uid, group=gid, extra_groups=[])
    res = subprocess.run([sys.executable, "-B", "-c", helper, str(src_dir), str(dst_dir)], **run_kwargs)
    if res.returncode != 0:
        raise ValueError(f"Legacy runtime config migration failed: {redact_text((res.stderr or res.stdout).strip())}")


def copy_artifact_to_staging(artifact_dir, dest_dir):
    """Copy untrusted operator-staged artifact files without following symlinks before verifying."""
    dir_fd = os.open(artifact_dir, os.O_RDONLY | os.O_DIRECTORY | os.O_NOFOLLOW)
    try:
        entries = set(os.listdir(dir_fd))
        require(entries == set(ARTIFACT_FILES), "Unexpected or missing release artifact files")
        for name in ARTIFACT_FILES:
            in_fd = os.open(name, os.O_RDONLY | os.O_NOFOLLOW | os.O_NONBLOCK, dir_fd=dir_fd)
            try:
                st = os.fstat(in_fd)
                require(stat.S_ISREG(st.st_mode), f"Artifact entry is not a regular file: {name}")
                with os.fdopen(in_fd, "rb") as src_f, (dest_dir / name).open("xb") as dst_f:
                    in_fd = -1
                    shutil.copyfileobj(src_f, dst_f, 1024 * 1024)
                    dst_f.flush()
                    os.fsync(dst_f.fileno())
            finally:
                if in_fd >= 0:
                    os.close(in_fd)
    finally:
        os.close(dir_fd)


def verify_extracted_release(release_dir, expected_manifest):
    """Verify every file, checksum, size, permission, and ELF header inside an extracted release."""
    deploy.secure_path(release_dir, directory=True)
    manifest_path = release_dir / "manifest.json"
    deploy.secure_path(manifest_path)
    actual_manifest = json.loads(manifest_path.read_text(encoding="utf-8"))
    require(actual_manifest == expected_manifest, "Extracted release manifest mismatch")
    expected_files = expected_manifest["files"]
    found_files = set()
    for item in release_dir.rglob("*"):
        meta = item.lstat()
        require(meta.st_uid == 0 and not meta.st_mode & 0o022, f"Untrusted release file permissions: {item}")
        if stat.S_ISDIR(meta.st_mode):
            continue
        require(stat.S_ISREG(meta.st_mode), f"Unexpected non-regular file in release: {item}")
        rel = item.relative_to(release_dir).as_posix()
        if rel == "manifest.json":
            continue
        require(rel in expected_files, f"Unexpected file in extracted release: {rel}")
        found_files.add(rel)
        spec = expected_files[rel]
        require(meta.st_size == spec["size"], f"Release file size mismatch: {rel}")
        require(digest(item) == spec["sha256"], f"Release file checksum mismatch: {rel}")
        if rel in NATIVE:
            require(meta.st_mode & 0o111, f"Missing executable mode in release: {rel}")
            with item.open("rb") as stream:
                elf(stream.read(20), rel)
    missing = set(expected_files) - found_files
    require(not missing, "Missing files in extracted release: " + ", ".join(sorted(missing)))


def copy_release_tree(src_release, dst_release):
    """Copy a verified root-owned release tree atomically into /opt/smallarena/releases/<commit>."""
    deploy.secure_path(dst_release.parent, directory=True)
    require(not (dst_release.exists() or dst_release.is_symlink()), f"Target release already exists: {dst_release}")
    tmp_dir = Path(tempfile.mkdtemp(prefix=".release-", dir=dst_release.parent))
    try:
        os.chmod(tmp_dir, 0o755)
        os.chown(tmp_dir, 0, 0)
        for item in sorted(src_release.rglob("*")):
            rel = item.relative_to(src_release)
            target = tmp_dir / rel
            meta = item.lstat()
            if stat.S_ISDIR(meta.st_mode):
                target.mkdir(mode=0o755, exist_ok=True)
                os.chown(target, 0, 0)
                os.chmod(target, 0o755)
            elif stat.S_ISREG(meta.st_mode):
                mode = 0o755 if meta.st_mode & 0o111 else 0o644
                safe_copy_file(item, target, mode=mode, uid=0, gid=0)
            else:
                raise ValueError(f"Unexpected non-regular entry in staged release: {item}")
        for directory in sorted((p for p in tmp_dir.rglob("*") if p.is_dir()), key=lambda p: len(p.parts), reverse=True):
            deploy.sync_directory(directory)
        deploy.sync_directory(tmp_dir)
        tmp_dir.rename(dst_release)
        deploy.sync_directory(dst_release.parent)
    except Exception:
        shutil.rmtree(tmp_dir, ignore_errors=True)
        raise


def systemctl_show(service, *props):
    cmd = ["systemctl", "show", service]
    for prop in props:
        cmd.extend(["-p", prop])
    res = run_cmd(cmd, timeout=15, check=False)
    out = {}
    for line in (res.stdout or "").splitlines():
        if "=" in line:
            key, value = line.split("=", 1)
            out[key] = value
    return out


def inspect_sqlite(database):
    require(database.is_absolute() and database.is_file() and not database.is_symlink(),
            f"Database missing or invalid: {database}")
    with closing(sqlite3.connect(database.as_uri() + "?mode=ro", uri=True)) as conn:
        integrity = conn.execute("PRAGMA integrity_check").fetchone()
        require(integrity == ("ok",), f"SQLite integrity check failed: {integrity}")
        versions = [row[0] for row in conn.execute("SELECT version FROM schema_migrations ORDER BY version")]
    return versions


def check_http_health(url, timeout=5):
    opener = urllib.request.build_opener(urllib.request.ProxyHandler({}))
    with opener.open(url, timeout=timeout) as resp:
        body = json.loads(resp.read().decode("utf-8"))
        return resp.status == 200 and resp.geturl() == url and body.get("status") == "ok"


def parse_systemd_execstart_tokens(raw_value):
    """Parse a systemd ExecStart= value per systemd.syntax(7) quoting rules; fail closed on unsupported syntax."""
    s = raw_value.strip()
    require(s, "Empty ExecStart value")
    # Reject special systemd command prefixes that alter argv[0] or privilege semantics unexpectedly.
    if s[0] in "@+-:!":
        raise ValueError(f"Unsupported systemd ExecStart prefix '{s[0]}'")
    tokens = []
    buf = []
    in_token = False
    quote = None
    i = 0
    n = len(s)
    while i < n:
        ch = s[i]
        if ch in "\r\n\x00":
            raise ValueError("Control character in ExecStart")
        if quote is not None:
            if ch == quote:
                quote = None
                i += 1
                continue
            if ch == "\\":
                require(i + 1 < n, "Trailing backslash in quoted ExecStart")
                nxt = s[i + 1]
                escapes = {"a": "\a", "b": "\b", "f": "\f", "n": "\n", "r": "\r", "t": "\t",
                           "v": "\v", "\\": "\\", '"': '"', "'": "'", "s": " "}
                require(nxt in escapes, f"Unsupported systemd escape sequence: \\{nxt}")
                buf.append(escapes[nxt])
                i += 2
                continue
            buf.append(ch)
            i += 1
            continue
        if ch in " \t":
            if in_token:
                tokens.append("".join(buf))
                buf = []
                in_token = False
            i += 1
            continue
        in_token = True
        if ch in ("'", '"'):
            quote = ch
            i += 1
            continue
        if ch == "\\":
            require(i + 1 < n, "Trailing backslash in ExecStart")
            nxt = s[i + 1]
            require(nxt in (" ", "\t", "\\", '"', "'", ";"), f"Unsupported unquoted systemd escape: \\{nxt}")
            buf.append(nxt)
            i += 2
            continue
        buf.append(ch)
        i += 1
    require(quote is None, "Unclosed quote in ExecStart")
    if in_token:
        tokens.append("".join(buf))
    require(tokens, "No executable found in ExecStart")
    return tokens


def quote_systemd_arg(arg):
    """Serialize a systemd ExecStart argument preserving % specifiers and $ env vars safely."""
    require("\n" not in arg and "\r" not in arg and "\x00" not in arg, "Control character in systemd argument")
    if arg == "":
        return '""'
    # Bare $VAR / ${VAR} tokens must stay unquoted if systemd word-splitting / env expansion is intended.
    if re.fullmatch(r"\$(?:[A-Za-z_][A-Za-z0-9_]*|\{[A-Za-z_][A-Za-z0-9_]*\})", arg):
        return arg
    needs_quote = any(c in arg for c in (' ', '\t', '"', "'", '\\', ';'))
    if not needs_quote:
        return arg
    escaped = arg.replace("\\", "\\\\").replace('"', '\\"')
    return f'"{escaped}"'


def read_unit_execstart(unit_paths, expected_suffix):
    """Read effective ExecStart from systemd unit + drop-in files (ignoring our own bootstrap drop-in)."""
    commands = []
    for path_str in unit_paths:
        if not path_str:
            continue
        path = Path(path_str)
        if path.name == DROPIN_NAME:
            continue
        require(path.is_file(), f"Missing systemd unit file: {path}")
        in_service = False
        pending = ""
        for raw_line in path.read_text(encoding="utf-8").splitlines():
            stripped = raw_line.strip()
            if not pending and (not stripped or stripped.startswith(("#", ";"))):
                continue
            if raw_line.endswith("\\"):
                pending += raw_line[:-1] + " "
                continue
            line = (pending + raw_line).strip()
            pending = ""
            if line.startswith("[") and line.endswith("]"):
                in_service = (line == "[Service]")
                continue
            if not in_service or "=" not in line:
                continue
            key, val = line.split("=", 1)
            if key.strip() != "ExecStart":
                continue
            val = val.strip()
            if val == "":
                commands.clear()
            else:
                commands.append(val)
    require(len(commands) == 1, f"Unsupported systemd configuration: expected 1 ExecStart, found {len(commands)}")
    tokens = parse_systemd_execstart_tokens(commands[0])
    require(tokens[0].endswith(expected_suffix),
            f"Unexpected ExecStart executable (expected *{expected_suffix})")
    return tokens[0], tokens[1:]


def read_process_env(pid):
    return Path(f"/proc/{pid}/environ").read_bytes().split(b"\0")


def verify_service_identity(service, expected_exe, expected_db=None):
    """Verify service is active, MainPID matches expected executable, and optional AUTH_DB_PATH matches."""
    require(deploy.command("systemctl", "is-active", service, timeout=10) == "active",
            f"Service not active: {service}")
    pid = int(deploy.command("systemctl", "show", "-p", "MainPID", "--value", service, timeout=10))
    require(pid > 0, f"Invalid MainPID for {service}")
    actual_exe = Path(f"/proc/{pid}/exe").resolve()
    require(actual_exe == Path(expected_exe).resolve(),
            f"Unexpected executable identity for {service}: {actual_exe} != {expected_exe}")
    if expected_db is not None:
        env_entries = read_process_env(pid)
        require(b"AUTH_DB_PATH=" + os.fsencode(expected_db) in env_entries,
                f"Directory process AUTH_DB_PATH does not match {expected_db}")
    return pid


def load_state():
    if not (BOOTSTRAP_STATE.exists() or BOOTSTRAP_STATE.is_symlink()):
        return None
    deploy.secure_path(BOOTSTRAP_STATE)
    return json.loads(BOOTSTRAP_STATE.read_text(encoding="utf-8"))


def save_state(state):
    ensure_secure_dir(BOOTSTRAP_STATE.parent, mode=0o700, uid=0, gid=0)
    deploy.atomic_json(BOOTSTRAP_STATE, state)
    os.chown(BOOTSTRAP_STATE, 0, 0)
    BOOTSTRAP_STATE.chmod(0o600)


def acquire_bootstrap_lock():
    ensure_secure_dir(BOOTSTRAP_LOCK.parent, mode=0o700, uid=0, gid=0)
    lock = deploy.open_lock(BOOTSTRAP_LOCK)
    try:
        fcntl.flock(lock, fcntl.LOCK_EX | fcntl.LOCK_NB)
    except Exception:
        lock.close()
        raise RuntimeError("Another bootstrap operation is already in progress")
    return lock


def preflight(database, https_health="", local_health=LOCAL_HEALTH):
    """Read-only VPS audit. Never prints secrets, tokens, or raw CLI credentials."""
    blockers = []
    warnings = []
    info = {}

    sys_name, machine = platform.system(), platform.machine()
    info["os"] = f"{sys_name} {machine}"
    if sys_name != "Linux" or machine != "x86_64":
        blockers.append(f"Unsupported platform: {sys_name}/{machine} (expected Linux x86_64)")

    if Path("/proc/meminfo").is_file():
        mem = {}
        for line in Path("/proc/meminfo").read_text(encoding="ascii", errors="ignore").splitlines():
            parts = line.split()
            if len(parts) >= 2 and parts[1].isdigit():
                mem[parts[0].rstrip(":")] = int(parts[1]) // 1024
        ram_mb = mem.get("MemTotal", 0)
        swap_used_mb = mem.get("SwapTotal", 0) - mem.get("SwapFree", 0)
        info["ram_mib"] = ram_mb
        info["swap_used_mib"] = swap_used_mb
        if ram_mb and ram_mb < 1024:
            warnings.append(f"Low RAM ({ram_mb} MiB); close VS Code Remote/Copilot before maintenance")
        if swap_used_mb > 256:
            warnings.append(f"Swap in use ({swap_used_mb} MiB); avoid running two Unity processes concurrently")

    root_dir = deploy.ROOT
    disk_target = root_dir if root_dir.exists() else Path("/")
    free_mb = shutil.disk_usage(disk_target).free // (1024 * 1024)
    info["disk_free_mib"] = free_mb
    if free_mb < 2048:
        blockers.append(f"Insufficient free disk space ({free_mb} MiB < 2048 MiB)")

    missing_tools = [tool for tool in REQUIRED_TOOLS if shutil.which(tool) is None]
    if missing_tools:
        blockers.append("Missing required tools: " + ", ".join(missing_tools))

    services_info = {}
    for service in (*deploy.SERVICES, "caddy.service"):
        props = systemctl_show(service, "ActiveState", "FragmentPath", "DropInPaths",
                               "User", "Group", "WorkingDirectory", "MainPID")
        services_info[service] = {
            "active": props.get("ActiveState", "unknown"),
            "user": props.get("User", ""),
            "fragment": props.get("FragmentPath", ""),
            "dropins": props.get("DropInPaths", ""),
            "workdir": props.get("WorkingDirectory", ""),
        }
        if props.get("ActiveState") != "active":
            warnings.append(f"Service {service} is not active ({props.get('ActiveState', 'unknown')})")
    info["services"] = services_info

    info["root_exists"] = root_dir.exists()
    if root_dir.exists():
        st = root_dir.lstat()
        info["root_owner_uid"] = st.st_uid
        info["root_mode"] = oct(stat.S_IMODE(st.st_mode))
    if (root_dir / "current").exists() or (root_dir / "current").is_symlink():
        warnings.append("Existing /opt/smallarena/current pointer detected (inspect partial or prior bootstrap)")
    if (root_dir / "deployment-pending.json").exists():
        blockers.append("Pending deployment journal exists at /opt/smallarena/deployment-pending.json")
    if BOOTSTRAP_STATE.exists():
        try:
            st_data = json.loads(BOOTSTRAP_STATE.read_text(encoding="utf-8"))
            info["bootstrap_phase"] = st_data.get("phase", "unknown")
            if st_data.get("phase") in ("ACTIVATING", "RECOVERING"):
                blockers.append(f"Incomplete bootstrap transaction detected (phase={st_data.get('phase')}); run recover")
        except Exception as exc:
            blockers.append(f"Unreadable bootstrap state: {redact_text(exc)}")

    try:
        info["db_migrations"] = inspect_sqlite(database)
    except Exception as exc:
        blockers.append(f"Database check failed: {redact_text(exc)}")

    try:
        if not check_http_health(local_health, timeout=3):
            warnings.append(f"Local Directory health unhealthy: {local_health}")
    except Exception as exc:
        warnings.append(f"Local Directory health unreachable ({local_health}): {redact_text(exc)}")

    if https_health:
        if not https_health.startswith("https://"):
            blockers.append("Public health URL must use https://")
        else:
            try:
                if not check_http_health(https_health, timeout=5):
                    warnings.append(f"Public HTTPS health unhealthy: {https_health}")
            except Exception as exc:
                warnings.append(f"Public HTTPS health unreachable ({https_health}): {redact_text(exc)}")

    report = {"ok": not blockers, "blockers": blockers, "warnings": warnings, "info": info}
    print(json.dumps(report, indent=2, sort_keys=True))
    return report


def ensure_user(name, system=False, home_dir=None):
    try:
        return pwd.getpwnam(name)
    except KeyError:
        if system:
            cmd = ["useradd", "--system", "--no-create-home", "--shell", "/usr/sbin/nologin", name]
        else:
            # Never let useradd create a user-owned home directory that must be a root-owned trust boundary.
            cmd = ["useradd", "--no-create-home", "--shell", "/bin/bash"]
            if home_dir is not None:
                cmd.extend(["--home-dir", str(home_dir)])
            cmd.append(name)
        run_cmd(cmd, timeout=15)
        return pwd.getpwnam(name)


_SAFE_DEPLOY_HOME_FILES = frozenset({".bashrc", ".profile", ".bash_logout", ".bash_history"})


def _validate_deploy_home_contents_fd(home_fd, deploy_acct, staging_dir):
    """Shared validation of deploy home entries (including staging & .ssh) for both dry-run and post-boundary check."""
    home_path = staging_dir.parent
    stage_name = staging_dir.name
    for name in os.listdir(home_fd):
        st = os.lstat(name, dir_fd=home_fd)
        if stat.S_ISLNK(st.st_mode):
            raise ValueError(f"Refusing symlink inside deploy home: {name}")
        if name in _SAFE_DEPLOY_HOME_FILES:
            require(stat.S_ISREG(st.st_mode) and st.st_uid in (0, deploy_acct.pw_uid) and not (st.st_mode & 0o022),
                    f"Unsafe skeleton file in deploy home: {name}")
        elif name == ".ssh":
            require(stat.S_ISDIR(st.st_mode) and st.st_uid == deploy_acct.pw_uid
                    and st.st_gid == deploy_acct.pw_gid and not (st.st_mode & 0o077),
                    f"Unsafe .ssh directory in deploy home: {home_path}/.ssh")
            ssh_fd = os.open(".ssh", os.O_RDONLY | os.O_DIRECTORY | os.O_NOFOLLOW, dir_fd=home_fd)
            try:
                for sub in os.listdir(ssh_fd):
                    sst = os.lstat(sub, dir_fd=ssh_fd)
                    require(sub == "authorized_keys" and stat.S_ISREG(sst.st_mode)
                            and sst.st_uid == deploy_acct.pw_uid and not (sst.st_mode & 0o077),
                            f"Unsafe entry in deploy .ssh directory: {sub}")
            finally:
                os.close(ssh_fd)
        elif name == stage_name:
            require(stat.S_ISDIR(st.st_mode) and st.st_uid == deploy_acct.pw_uid
                    and st.st_gid == deploy_acct.pw_gid and not (st.st_mode & 0o077),
                    f"Untrusted staging directory ownership/permissions: {staging_dir}")
        else:
            raise ValueError(f"Unexpected entry in deploy home (refusing adoption): {name}")


def _post_boundary_hook():
    """No-op hook invoked immediately after home_fd transitions to root:root 0755 (used by race tests)."""


def provision_deploy_home(deploy_acct, staging_dir, dry_run=False):
    """Establish root:root 0755 deploy home BEFORE final content validation, then ensure 0700 user staging."""
    home_dir = staging_dir.parent
    require(deploy_acct.pw_uid > 0, f"Deploy user must not be root: {deploy_acct.pw_name}")
    require(Path(deploy_acct.pw_dir) == home_dir,
            f"Deploy user home mismatch ({deploy_acct.pw_dir} != {home_dir})")
    require(home_dir.is_absolute(), f"Deploy home must be absolute: {home_dir}")
    for ancestor in reversed(home_dir.parents):
        deploy.secure_path(ancestor, directory=True)

    if not (home_dir.exists() or home_dir.is_symlink()):
        if dry_run:
            return
        os.mkdir(home_dir, 0o755)
        home_fd = os.open(home_dir, os.O_RDONLY | os.O_DIRECTORY | os.O_NOFOLLOW)
        try:
            os.fchown(home_fd, 0, 0)
            os.fchmod(home_fd, 0o755)
            deploy.sync_directory(home_dir.parent)
        finally:
            os.close(home_fd)
    else:
        require(not home_dir.is_symlink(), f"Refusing symlink deploy home: {home_dir}")

    home_fd = os.open(home_dir, os.O_RDONLY | os.O_DIRECTORY | os.O_NOFOLLOW)
    try:
        meta = os.fstat(home_fd)
        require(stat.S_ISDIR(meta.st_mode), f"Deploy home is not a directory: {home_dir}")
        require(not (meta.st_mode & 0o022), f"Deploy home is group/other writable: {home_dir}")
        if meta.st_uid == 0:
            require(meta.st_gid == 0, f"Root-owned deploy home has unexpected group: {home_dir}")
        else:
            require(meta.st_uid == deploy_acct.pw_uid and meta.st_gid == deploy_acct.pw_gid,
                    f"Untrusted deploy home ownership ({meta.st_uid}:{meta.st_gid}): {home_dir}")

        if dry_run:
            _validate_deploy_home_contents_fd(home_fd, deploy_acct, staging_dir)
            return

        # R01-01: Establish root:root 0755 boundary BEFORE final authoritative content validation!
        # Once owned by root 0755, unprivileged deploy-user processes can no longer create/rename/unlink entries here.
        if meta.st_uid != 0 or meta.st_gid != 0 or stat.S_IMODE(meta.st_mode) != 0o755:
            os.fchown(home_fd, 0, 0)
            os.fchmod(home_fd, 0o755)
            deploy.sync_directory(home_dir.parent)
        _post_boundary_hook()

        # Authoritative post-boundary validation catches any entry raced in before fchown(0, 0).
        # If this fails, home_dir stays safely locked as root:root 0755 (never blindly reverted to user ownership).
        _validate_deploy_home_contents_fd(home_fd, deploy_acct, staging_dir)

        # R01-02: Explicitly distinguish newly created empty staging dir from pre-existing staging dir.
        stage_name = staging_dir.name
        created = False
        try:
            os.mkdir(stage_name, 0o700, dir_fd=home_fd)
            created = True
        except FileExistsError:
            pass
        stage_fd = os.open(stage_name, os.O_RDONLY | os.O_DIRECTORY | os.O_NOFOLLOW, dir_fd=home_fd)
        try:
            st_meta = os.fstat(stage_fd)
            require(stat.S_ISDIR(st_meta.st_mode), f"Staging path is not a directory: {staging_dir}")
            if created:
                os.fchown(stage_fd, deploy_acct.pw_uid, deploy_acct.pw_gid)
                os.fchmod(stage_fd, 0o700)
                st_meta = os.fstat(stage_fd)
            require(st_meta.st_uid == deploy_acct.pw_uid and st_meta.st_gid == deploy_acct.pw_gid
                    and not (st_meta.st_mode & 0o077),
                    f"Untrusted staging directory ownership/permissions: {staging_dir}")
            os.fchmod(stage_fd, 0o700)
        finally:
            os.close(stage_fd)
        deploy.sync_directory(home_dir)
    finally:
        os.close(home_fd)


def snapshot_legacy(backup_dir, database, migrations):
    """Create a consistent SQLite Online Backup and snapshot unit/drop-in files (never secrets)."""
    ensure_secure_dir(backup_dir, mode=0o700, uid=0, gid=0)
    db_backup = backup_dir / "auth-pre-bootstrap.sqlite"
    deploy.backup(database, db_backup, migrations)
    units_dir = ensure_secure_dir(backup_dir / "systemd", mode=0o700, uid=0, gid=0)
    for service in deploy.SERVICES:
        src = SYSTEMD_DIR / service
        if src.is_file() and not src.is_symlink():
            safe_copy_file(src, units_dir / service, mode=0o600, uid=0, gid=0)
        dropin = SYSTEMD_DIR / (service + ".d")
        if dropin.is_dir() and not dropin.is_symlink():
            dst_dropin = ensure_secure_dir(units_dir / (service + ".d"), mode=0o700, uid=0, gid=0)
            for item in dropin.iterdir():
                if item.is_file() and not item.is_symlink() and item.name != DROPIN_NAME:
                    safe_copy_file(item, dst_dropin / item.name, mode=0o600, uid=0, gid=0)
    return db_backup, units_dir


def _collect_legacy_service_specs():
    specs = {}
    for service, suffix in ((deploy.SERVICES[0], "room-directory"), (deploy.SERVICES[1], "SmallArenaServer.x86_64")):
        props = systemctl_show(service, "FragmentPath", "DropInPaths", "User")
        unit_paths = []
        if props.get("FragmentPath"):
            unit_paths.append(props["FragmentPath"])
        for extra in props.get("DropInPaths", "").split():
            if extra:
                unit_paths.append(extra)
        exe, args = read_unit_execstart(unit_paths, suffix)
        specs[service] = {
            "executable": exe,
            "args": args,
            "fragment": props.get("FragmentPath", ""),
            "dropins": [p for p in props.get("DropInPaths", "").split() if p and Path(p).name != DROPIN_NAME],
            "user": props.get("User", RUNTIME_USER),
        }
    return specs


def prepare(artifact_dir, commit, bundle_sha256, database, https_health, signing_pub=None, dry_run=False,
            source_dir=None, backup_root=None):
    """Non-disruptive preparation: never writes into runtime-owned /opt/smallarena."""
    require(os.geteuid() == 0, "prepare must run as root")
    require(re.fullmatch(r"[0-9a-f]{40}", commit), "Full 40-char commit SHA required")
    require(re.fullmatch(r"[0-9a-f]{64}", bundle_sha256), "Pinned 64-char bundle SHA-256 required")
    require(https_health.startswith("https://"), "Public HTTPS health URL required")
    require(not (deploy.ROOT / "deployment-pending.json").exists(),
            "Refusing prepare while deployment-pending.json exists")

    src_tools = source_dir or Path(__file__).resolve().parent
    for name in ("release.py", "deploy.py", "bootstrap.py"):
        require((src_tools / name).is_file() and not (src_tools / name).is_symlink(),
                f"Missing production script: {src_tools / name}")

    os.umask(0o077)
    with acquire_bootstrap_lock():
        existing_state = load_state()
        if existing_state is not None:
            phase = existing_state.get("phase")
            require(phase in ("LEGACY", "PREPARED"),
                    f"Cannot run prepare while bootstrap phase is {phase}")

        ensure_secure_dir(BOOTSTRAP_DIR, mode=0o700, uid=0, gid=0)
        with tempfile.TemporaryDirectory(prefix="artifact-", dir=BOOTSTRAP_DIR) as private_tmp:
            private_art = Path(private_tmp)
            copy_artifact_to_staging(artifact_dir, private_art)
            manifest = verify_artifact(private_art, commit)
            actual_bundle_sha = digest(private_art / "deployment.tar.gz")
            require(actual_bundle_sha == bundle_sha256,
                    "Deployment bundle SHA-256 does not match pinned trusted digest")
            db_versions = inspect_sqlite(database)
            expected_versions = sorted(int(n.split("_")[0]) for n in manifest["migrations"])
            require(db_versions == expected_versions,
                    f"Database migrations {db_versions} do not match release {expected_versions}")
            probe_sha = digest(private_art / "admission-probe")
            legacy_specs = _collect_legacy_service_specs()

            if dry_run:
                try:
                    existing_deploy = pwd.getpwnam(DEPLOY_USER)
                except KeyError:
                    existing_deploy = None
                if existing_deploy is not None:
                    provision_deploy_home(existing_deploy, deploy.STAGING, dry_run=True)
                print(json.dumps({
                    "dry_run": True,
                    "commit": commit,
                    "bundle_sha256": bundle_sha256,
                    "protocol": manifest["protocol"],
                    "db_migrations": db_versions,
                    "staged_release_dir": str(STAGED_RELEASES / commit),
                    "probe_sha256": probe_sha,
                    "directory_arg_count": len(legacy_specs[deploy.SERVICES[0]]["args"]),
                    "server_arg_count": len(legacy_specs[deploy.SERVICES[1]]["args"]),
                }, indent=2, sort_keys=True))
                return manifest

            deploy_acct = ensure_user(DEPLOY_USER, system=False, home_dir=deploy.STAGING.parent)
            probe_acct = ensure_user(PROBE_USER, system=True)
            runtime_acct = pwd.getpwnam(RUNTIME_USER)

            # 1) Consistent SQLite Online Backup + legacy systemd snapshot outside mutable release dirs.
            b_root = backup_root or BACKUP_ROOT
            ensure_secure_dir(b_root, mode=0o755, uid=0, gid=0)
            snap_dir = b_root / f"smallarena-bootstrap-{commit[:12]}-{time.time_ns()}"
            db_backup, units_snap = snapshot_legacy(snap_dir, database, manifest["migrations"])

            # 2) Migrate legacy runtime .config safely without following symlinks.
            safe_copy_config_nofollow(deploy.ROOT / ".config", STATE_DIR / "config",
                                      runtime_acct.pw_uid, runtime_acct.pw_gid)

            # 3) Root-owned deployment infrastructure OUTSIDE /opt/smallarena.
            ensure_secure_dir(LIB_DIR, mode=0o755, uid=0, gid=0)
            ensure_secure_dir(deploy.CONFIG.parent, mode=0o755, uid=0, gid=0)
            ensure_secure_dir(deploy.PROBE_CREDENTIALS.parent, mode=0o750, uid=0, gid=probe_acct.pw_gid)
            os.chown(deploy.PROBE_CREDENTIALS.parent, 0, probe_acct.pw_gid)
            deploy.PROBE_CREDENTIALS.parent.chmod(0o750)
            provision_deploy_home(deploy_acct, deploy.STAGING, dry_run=False)

            # 4) Install root-owned scripts, probe binary, sudo wrapper, signing key, deploy.json.
            for name in ("release.py", "deploy.py", "bootstrap.py"):
                safe_copy_file(src_tools / name, LIB_DIR / name, mode=0o644, uid=0, gid=0)

            probe_dst = LIB_DIR / "admission-probe"
            safe_copy_file(private_art / "admission-probe", probe_dst, mode=0o755, uid=0, gid=0)
            require(digest(probe_dst) == probe_sha, "Installed admission probe digest mismatch")

            ensure_secure_dir(WRAPPER.parent, mode=0o755, uid=0, gid=0)
            if WRAPPER.exists() or WRAPPER.is_symlink():
                require(stat.S_ISREG(WRAPPER.lstat().st_mode), f"Refusing non-regular wrapper path: {WRAPPER}")
            with tempfile.NamedTemporaryFile(dir=WRAPPER.parent, prefix=".wrap-", mode="w", encoding="ascii", delete=False) as wf:
                wrapper_tmp = Path(wf.name)
                try:
                    wf.write("#!/bin/sh\nexec /usr/bin/env -i PATH=/usr/bin:/bin /usr/bin/python3 "
                             f"{LIB_DIR}/deploy.py \"$@\"\n")
                    wf.flush()
                    os.fsync(wf.fileno())
                    os.fchown(wf.fileno(), 0, 0)
                    os.fchmod(wf.fileno(), 0o755)
                except Exception:
                    wrapper_tmp.unlink(missing_ok=True)
                    raise
            os.replace(wrapper_tmp, WRAPPER)
            deploy.sync_directory(WRAPPER.parent)

            if signing_pub is not None:
                safe_copy_file(signing_pub, deploy.TRUST_KEY, mode=0o644, uid=0, gid=0, max_bytes=16384)

            deploy_cfg = {
                "database": str(database),
                "https_health": https_health,
                "probe": str(probe_dst),
                "probe_sha256": probe_sha,
            }
            if deploy.CONFIG.exists() or deploy.CONFIG.is_symlink():
                require(stat.S_ISREG(deploy.CONFIG.lstat().st_mode), f"Refusing non-regular config path: {deploy.CONFIG}")
            deploy.atomic_json(deploy.CONFIG, deploy_cfg)
            os.chown(deploy.CONFIG, 0, 0)
            deploy.CONFIG.chmod(0o600)

            # 5) Extract verified release into root-owned STAGED_RELEASES/<commit> (still outside /opt/smallarena).
            ensure_secure_dir(STAGED_RELEASES, mode=0o700, uid=0, gid=0)
            staged_dir = STAGED_RELEASES / commit
            if staged_dir.exists() or staged_dir.is_symlink():
                verify_extracted_release(staged_dir, manifest)
            else:
                extracted_tmp = STAGED_RELEASES / f".extract-{commit[:12]}-{os.getpid()}-{time.time_ns()}"
                try:
                    verify(private_art / "deployment.tar.gz", bundle_sha256, commit, extracted_tmp)
                    extracted_tmp.chmod(0o755)
                    os.chown(extracted_tmp, 0, 0)
                    for item in extracted_tmp.rglob("*"):
                        os.chown(item, 0, 0)
                        if item.is_dir():
                            item.chmod(0o755)
                        else:
                            with item.open("rb") as stream:
                                os.fsync(stream.fileno())
                    for directory in sorted((p for p in extracted_tmp.rglob("*") if p.is_dir()),
                                            key=lambda p: len(p.parts), reverse=True):
                        deploy.sync_directory(directory)
                    deploy.sync_directory(extracted_tmp)
                    extracted_tmp.rename(staged_dir)
                    deploy.sync_directory(STAGED_RELEASES)
                except Exception:
                    shutil.rmtree(extracted_tmp, ignore_errors=True)
                    raise
                verify_extracted_release(staged_dir, manifest)

            # 6) Persist durable bootstrap state; capture original legacy metadata ONCE.
            if existing_state and "legacy" in existing_state:
                legacy_record = existing_state["legacy"]
            else:
                root_meta = deploy.ROOT.lstat()
                require(stat.S_ISDIR(root_meta.st_mode) and not stat.S_ISLNK(root_meta.st_mode),
                        f"Deployment root is not a real directory: {deploy.ROOT}")
                legacy_record = {
                    "root_uid": root_meta.st_uid,
                    "root_gid": root_meta.st_gid,
                    "root_mode": stat.S_IMODE(root_meta.st_mode),
                    "database": str(database),
                    "db_migrations": db_versions,
                    "https_health": https_health,
                    "db_backup": str(db_backup),
                    "units_snapshot": str(units_snap),
                    "services": legacy_specs,
                }

            state = {
                "schema": 1,
                "phase": "PREPARED",
                "commit": commit,
                "bundle_sha256": bundle_sha256,
                "probe_sha256": probe_sha,
                "manifest": manifest,
                "staged_release": str(staged_dir),
                "legacy": legacy_record,
            }
            save_state(state)

            print(f"Prepared release {commit} in root-owned staging (backup={db_backup}, probe_sha256={probe_sha}); services untouched")
            return manifest


def write_dropins(legacy_services):
    """Write systemd drop-ins preserving legacy CLI arguments via systemd-aware quoting."""
    dropins = []
    specs = (
        (deploy.SERVICES[0], DIRECTORY),
        (deploy.SERVICES[1], SERVER),
    )
    for service, binary in specs:
        d_dir = ensure_secure_dir(SYSTEMD_DIR / (service + ".d"), mode=0o755, uid=0, gid=0)
        path = d_dir / DROPIN_NAME
        workdir = deploy.ROOT / "current" / binary.split("/", 1)[0]
        extra_args = legacy_services[service]["args"]
        exec_tokens = [quote_systemd_arg(str(deploy.ROOT / "current" / binary)),
                       *(quote_systemd_arg(a) for a in extra_args)]
        content = (
            "[Service]\n"
            f"WorkingDirectory={quote_systemd_arg(str(workdir))}\n"
            f"Environment=HOME={STATE_DIR}\n"
            f"Environment=XDG_CONFIG_HOME={STATE_DIR}/config\n"
            "ExecStart=\n"
            f"ExecStart={' '.join(exec_tokens)}\n"
        )
        with tempfile.NamedTemporaryFile(dir=d_dir, prefix=".dropin-", mode="w", encoding="utf-8", delete=False) as df:
            tmp = Path(df.name)
            try:
                df.write(content)
                df.flush()
                os.fsync(df.fileno())
                os.fchown(df.fileno(), 0, 0)
                os.fchmod(df.fileno(), 0o644)
            except Exception:
                tmp.unlink(missing_ok=True)
                raise
        os.replace(tmp, path)
        deploy.sync_directory(d_dir)
        dropins.append(path)
    return dropins


def validate_systemd_units(services=None):
    """Run systemd-analyze verify when available and fail closed on any non-zero exit status."""
    if shutil.which("systemd-analyze") is None:
        return
    targets = list(services or deploy.SERVICES)
    res = run_cmd(["systemd-analyze", "verify", *targets], timeout=20, check=False)
    if res.returncode != 0:
        combined = ((res.stdout or "") + "\n" + (res.stderr or "")).strip()
        raise ValueError(f"systemd-analyze verify failed (rc={res.returncode}): {redact_text(combined)}")


def _execute_legacy_recovery(state, local_health=LOCAL_HEALTH):
    """Idempotent recovery back to the exact original legacy installation with full post-recovery checks."""
    legacy = state["legacy"]
    state["phase"] = "RECOVERING"
    save_state(state)

    deploy.stop()
    for service in deploy.SERVICES:
        dropin = SYSTEMD_DIR / (service + ".d") / DROPIN_NAME
        dropin.unlink(missing_ok=True)
        if dropin.parent.is_dir():
            deploy.sync_directory(dropin.parent)

    current = deploy.ROOT / "current"
    if current.is_symlink():
        current.unlink()
        deploy.sync_directory(deploy.ROOT)

    # Remove any partial/uncommitted candidate release dir if present (never follow symlinks).
    candidate_rel = deploy.ROOT / "releases" / state["commit"]
    if candidate_rel.is_dir() and not candidate_rel.is_symlink():
        shutil.rmtree(candidate_rel)
        deploy.sync_directory(candidate_rel.parent)

    # Restore original /opt/smallarena ownership and mode (non-recursive).
    os.chown(deploy.ROOT, int(legacy["root_uid"]), int(legacy["root_gid"]))
    deploy.ROOT.chmod(int(legacy["root_mode"]))

    run_cmd(["systemctl", "daemon-reload"], timeout=15)

    # R02-01: Validate DB existence, integrity, and legacy migration compatibility BEFORE starting legacy services!
    db_path = Path(legacy["database"])
    require(db_path.is_absolute() and db_path.is_file() and not db_path.is_symlink(),
            f"Legacy recovery stopped before start: persistent database missing at {db_path}")
    actual_versions = inspect_sqlite(db_path)
    require(actual_versions == legacy["db_migrations"],
            f"Legacy recovery stopped before start: database migrations changed ({actual_versions} != {legacy['db_migrations']}); "
            f"operator-approved recovery plan required (backup preserved at {legacy.get('db_backup')})")

    deploy.start()

    deadline = time.monotonic() + 60
    last_err = "readiness timeout"
    while time.monotonic() < deadline:
        try:
            verify_service_identity(deploy.SERVICES[0], legacy["services"][deploy.SERVICES[0]]["executable"],
                                    expected_db=db_path)
            verify_service_identity(deploy.SERVICES[1], legacy["services"][deploy.SERVICES[1]]["executable"])
            require(check_http_health(local_health, timeout=5), "Local Directory health check failed")
            https_url = legacy.get("https_health", "")
            if https_url:
                require(check_http_health(https_url, timeout=5), "Public HTTPS health check failed")
            break
        except Exception as exc:
            last_err = redact_text(exc)
            time.sleep(min(2.0, max(0.0, deadline - time.monotonic())))
    else:
        raise RuntimeError(f"Legacy recovery verification failed: {last_err}")

    state["phase"] = "LEGACY"
    save_state(state)
    print("Rolled back to legacy installation and verified executables, database and health")


def recover(maintenance_approved, local_health=LOCAL_HEALTH):
    """Recover an interrupted bootstrap transaction (ACTIVATING or RECOVERING -> LEGACY)."""
    require(os.geteuid() == 0, "recover must run as root")
    require(maintenance_approved, "recover requires explicit --maintenance-approved")
    os.umask(0o077)
    with acquire_bootstrap_lock():
        state = load_state()
        require(state is not None, "No durable bootstrap state found; cannot recover")
        require(state.get("phase") in ("ACTIVATING", "RECOVERING"),
                f"recover only applies to interrupted ACTIVATING/RECOVERING state (current={state.get('phase')})")
        require(not (deploy.ROOT / "deployment-pending.json").exists(),
                "Normal deployment journal exists; resolve via deploy.py")
        with ExitStack() as stack:
            if deploy.ROOT.lstat().st_uid == 0:
                d_lock = stack.enter_context(deploy.open_lock(deploy.ROOT / "deployment.lock"))
                fcntl.flock(d_lock, fcntl.LOCK_EX | fcntl.LOCK_NB)
            _execute_legacy_recovery(state, local_health=local_health)


def rollback_legacy(maintenance_approved, local_health=LOCAL_HEALTH):
    """Emergency rollback from initial bootstrapped ACTIVE release to legacy (blocked after normal deploys)."""
    require(os.geteuid() == 0, "rollback-legacy must run as root")
    require(maintenance_approved, "rollback-legacy requires explicit --maintenance-approved")
    os.umask(0o077)
    with acquire_bootstrap_lock():
        state = load_state()
        require(state is not None and "legacy" in state,
                "Refusing rollback-legacy without durable bootstrap state")
        require(state.get("phase") in ("ACTIVE", "ACTIVATING", "RECOVERING"),
                f"Refusing rollback-legacy from phase {state.get('phase')}")
        require(not (deploy.ROOT / "deployment-pending.json").exists(),
                "Refusing rollback-legacy while normal deployment-pending.json exists")
        require(not ((deploy.ROOT / "previous").exists() or (deploy.ROOT / "previous").is_symlink()),
                "Refusing rollback-legacy after normal versioned deployments have begun (previous symlink exists)")
        current = deploy.ROOT / "current"
        if current.is_symlink():
            require(current.resolve().name == state["commit"],
                    "Refusing rollback-legacy: current release no longer matches initial bootstrapped commit")
        with ExitStack() as stack:
            if deploy.ROOT.lstat().st_uid == 0:
                d_lock = stack.enter_context(deploy.open_lock(deploy.ROOT / "deployment.lock"))
                fcntl.flock(d_lock, fcntl.LOCK_EX | fcntl.LOCK_NB)
            _execute_legacy_recovery(state, local_health=local_health)


def activate(commit, maintenance_approved, dry_run=False, local_health=LOCAL_HEALTH):
    """Activate initial prepared release during approved maintenance with durable crash recovery."""
    require(os.geteuid() == 0, "activate must run as root")
    require(maintenance_approved, "Initial activation requires explicit --maintenance-approved")
    require(re.fullmatch(r"[0-9a-f]{40}", commit), "Full 40-char commit SHA required")
    os.umask(0o077)

    with acquire_bootstrap_lock():
        state = load_state()
        require(state is not None, "Run prepare before activate (missing bootstrap state)")
        require(state.get("phase") == "PREPARED",
                f"activate requires PREPARED state (current={state.get('phase')}); run recover if interrupted")
        require(state.get("commit") == commit, "Requested commit does not match prepared bootstrap state")
        require(not (deploy.ROOT / "deployment-pending.json").exists(),
                "Pending deployment journal exists; aborting activation")
        require(not ((deploy.ROOT / "current").exists() or (deploy.ROOT / "current").is_symlink()),
                "Active /opt/smallarena/current already exists; use smallarena-deploy instead")
        require(not ((deploy.ROOT / "previous").exists() or (deploy.ROOT / "previous").is_symlink()),
                "Unexpected /opt/smallarena/previous exists; aborting initial bootstrap")

        deploy.secure_path(deploy.CONFIG)
        deploy.secure_path(deploy.TRUST_KEY)
        deploy.secure_path(deploy.PROBE_CREDENTIALS)
        require(not deploy.PROBE_CREDENTIALS.stat().st_mode & 0o007,
                "Probe credentials accessible to other users (require 0640 root:smallarena-probe)")

        config = json.loads(deploy.CONFIG.read_text(encoding="utf-8"))
        database = Path(config["database"])
        require(database.is_absolute() and database.is_file() and not database.is_symlink(),
                "Configured persistent database missing")

        # Re-verify full staged release inventory & probe contract before touching services.
        staged_dir = Path(state["staged_release"])
        manifest = state["manifest"]
        verify_extracted_release(staged_dir, manifest)
        deploy.select_probe(config, manifest)

        # Pre-activation legacy health, executable identity, AUTH_DB_PATH, and migration verification.
        legacy = state["legacy"]
        db_versions = inspect_sqlite(database)
        expected_versions = sorted(int(n.split("_")[0]) for n in manifest["migrations"])
        require(db_versions == expected_versions and db_versions == legacy["db_migrations"],
                "Database migrations do not match prepared release or legacy baseline")
        verify_service_identity(deploy.SERVICES[0], legacy["services"][deploy.SERVICES[0]]["executable"],
                                expected_db=database)
        verify_service_identity(deploy.SERVICES[1], legacy["services"][deploy.SERVICES[1]]["executable"])
        require(check_http_health(local_health, timeout=5), "Legacy local Directory health check failed")
        require(check_http_health(config["https_health"], timeout=5), "Legacy public HTTPS health check failed")

        if dry_run:
            print(json.dumps({
                "dry_run": True,
                "commit": commit,
                "bundle_sha256": state["bundle_sha256"],
                "probe_verified": True,
                "db_migrations": db_versions,
                "directory_arg_count": len(legacy["services"][deploy.SERVICES[0]]["args"]),
                "server_arg_count": len(legacy["services"][deploy.SERVICES[1]]["args"]),
            }, indent=2, sort_keys=True))
            return

        # Durable transition to ACTIVATING before any destructive filesystem or service change.
        state["phase"] = "ACTIVATING"
        save_state(state)

        with ExitStack() as lock_stack:
            try:
                # Non-recursively switch /opt/smallarena to root:root 0755 so deploy.py ancestor checks pass.
                os.chown(deploy.ROOT, 0, 0)
                deploy.ROOT.chmod(0o755)

                ensure_secure_dir(deploy.ROOT / "releases", mode=0o755, uid=0, gid=0)
                ensure_secure_dir(deploy.ROOT / "backups", mode=0o700, uid=0, gid=0)

                # R02-02: Hold deployment.lock across BOTH activation and automatic recovery (zero unlocked gap).
                d_lock = lock_stack.enter_context(deploy.open_lock(deploy.ROOT / "deployment.lock"))
                fcntl.flock(d_lock, fcntl.LOCK_EX | fcntl.LOCK_NB)

                # Revalidate pointers & pending journal AFTER acquiring deployment.lock.
                require(not (deploy.ROOT / "deployment-pending.json").exists(),
                        "Pending deployment journal exists after lock acquisition; aborting activation")
                require(not ((deploy.ROOT / "current").exists() or (deploy.ROOT / "current").is_symlink()),
                        "Active /opt/smallarena/current appeared before lock acquisition; aborting activation")
                require(not ((deploy.ROOT / "previous").exists() or (deploy.ROOT / "previous").is_symlink()),
                        "Unexpected /opt/smallarena/previous appeared before lock acquisition; aborting activation")

                release_dir = deploy.ROOT / "releases" / commit
                if release_dir.exists() or release_dir.is_symlink():
                    verify_extracted_release(release_dir, manifest)
                else:
                    copy_release_tree(staged_dir, release_dir)
                    verify_extracted_release(release_dir, manifest)
                deploy.secure_release(release_dir)

                deploy.stop()
                backup_path = deploy.ROOT / "backups" / f"bootstrap-{commit}-{time.time_ns()}.sqlite"
                deploy.backup(database, backup_path, manifest["migrations"])
                deploy.activate("current", release_dir)
                write_dropins(legacy["services"])
                run_cmd(["systemctl", "daemon-reload"], timeout=15)
                validate_systemd_units()
                for svc, binary in ((deploy.SERVICES[0], DIRECTORY), (deploy.SERVICES[1], SERVER)):
                    eff = systemctl_show(svc, "User", "Group", "WorkingDirectory", "EnvironmentFiles", "DropInPaths", "ExecStart")
                    if eff.get("User"):
                        require(eff["User"] == legacy["services"][svc]["user"],
                                f"Effective User changed for {svc}: {eff['User']}")
                    if eff.get("WorkingDirectory"):
                        expected_wd = str(deploy.ROOT / "current" / binary.split("/", 1)[0])
                        require(eff["WorkingDirectory"] == expected_wd,
                                f"Effective WorkingDirectory mismatch for {svc}: {eff['WorkingDirectory']}")
                    if eff.get("DropInPaths"):
                        require(DROPIN_NAME in eff["DropInPaths"],
                                f"Managed drop-in {DROPIN_NAME} not loaded for {svc}")
                    if eff.get("ExecStart"):
                        require(str(deploy.ROOT / "current" / binary) in eff["ExecStart"],
                                f"Effective ExecStart does not reference active release for {svc}")
                deploy.start()
                print(f"Activation: candidate release {commit[:12]} started; verifying gameplay readiness")
                deploy.health(config, release_dir)

                state["phase"] = "ACTIVE"
                state["activated_at"] = int(time.time())
                save_state(state)
            except Exception as exc:
                print(f"Activation failed (error={type(exc).__name__}); starting automatic legacy rollback")
                _execute_legacy_recovery(state, local_health=local_health)
                raise

        print(f"Bootstrapped and verified initial release {commit}")


def main():
    parser = argparse.ArgumentParser(description="Small Arena M7.1 VPS bootstrap and migration tool")
    sub = parser.add_subparsers(dest="command", required=True)

    p_pre = sub.add_parser("preflight")
    p_pre.add_argument("--database", type=Path, default=STATE_DIR / "auth.db")
    p_pre.add_argument("--https-health", default="")

    p_prep = sub.add_parser("prepare")
    p_prep.add_argument("--artifact", type=Path, required=True)
    p_prep.add_argument("--commit", required=True)
    p_prep.add_argument("--bundle-sha256", required=True)
    p_prep.add_argument("--database", type=Path, default=STATE_DIR / "auth.db")
    p_prep.add_argument("--https-health", required=True)
    p_prep.add_argument("--signing-pub", type=Path)
    p_prep.add_argument("--dry-run", action="store_true")

    p_act = sub.add_parser("activate")
    p_act.add_argument("--commit", required=True)
    p_act.add_argument("--maintenance-approved", action="store_true")
    p_act.add_argument("--dry-run", action="store_true")

    p_rec = sub.add_parser("recover")
    p_rec.add_argument("--maintenance-approved", action="store_true")

    p_rb = sub.add_parser("rollback-legacy")
    p_rb.add_argument("--maintenance-approved", action="store_true")

    args = parser.parse_args()
    if args.command == "preflight":
        rep = preflight(args.database, args.https_health)
        sys.exit(0 if rep["ok"] else 1)
    elif args.command == "prepare":
        prepare(args.artifact, args.commit, args.bundle_sha256, args.database,
                args.https_health, args.signing_pub, args.dry_run)
    elif args.command == "activate":
        activate(args.commit, args.maintenance_approved, args.dry_run)
    elif args.command == "recover":
        recover(args.maintenance_approved)
    elif args.command == "rollback-legacy":
        rollback_legacy(args.maintenance_approved)


if __name__ == "__main__":
    main()
