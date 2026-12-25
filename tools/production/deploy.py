"""Root-owned deployment entry point. Install separately from uploaded releases."""
from contextlib import closing, ExitStack
import errno
import fcntl
import json
import math
import os
import re
import shutil
import sqlite3
import stat
import subprocess
import sys
import syslog
import tempfile
import time
import urllib.request
from pathlib import Path

from release import digest, require, verify

ROOT = Path("/opt/smallarena")
CONFIG = Path("/etc/smallarena/deploy.json")
TRUST_KEY = Path("/etc/smallarena/release-signing.pub")
PROBE = Path("/usr/local/lib/smallarena/admission-probe")
PROBE_DIR = PROBE.parent
PROBE_CREDENTIALS = Path("/etc/smallarena-probe/probe.json")
STAGING = Path("/home/smallarena-deploy/deploy")
SERVICES = ("smallarena-directory.service", "smallarena-dedicated.service")


def secure_path(path, directory=False):
    require(path.is_absolute(), "Privileged path must be absolute")
    for entry in reversed((path, *path.parents)):
        meta = entry.lstat()
        require(meta.st_uid == 0 and not meta.st_mode & 0o022
                and (stat.S_ISDIR(meta.st_mode) if entry != path or directory
                     else stat.S_ISREG(meta.st_mode)), "Untrusted privileged path: " + str(entry))


def authorized(run, commit, checksum, expiry, signature):
    require(expiry.isascii() and expiry.isdecimal() and time.time() < int(expiry) <= time.time() + 900,
            "Authorization expired or invalid")
    payload = f"smallarena-production-v1\n{run}\n{commit}\n{checksum}\n{expiry}\n".encode("ascii")
    secure_path(TRUST_KEY)
    result = subprocess.run(["/usr/bin/openssl", "dgst", "-sha256", "-verify", str(TRUST_KEY),
                             "-signature", str(signature)], input=payload, capture_output=True, timeout=10)
    require(result.returncode == 0, "Release authorization rejected")


def open_lock(path):
    fd = os.open(path, os.O_CREAT | os.O_RDWR | os.O_NOFOLLOW | os.O_NONBLOCK, 0o600)
    try:
        meta = os.fstat(fd)
        require(stat.S_ISREG(meta.st_mode) and meta.st_uid == 0 and not meta.st_mode & 0o077
                and meta.st_nlink == 1, "Unsafe deployment lock")
        return os.fdopen(fd, "r+")
    except Exception:
        os.close(fd)
        raise


def compatible(previous, candidate):
    require(all(previous[k] == candidate[k] for k in ("directory_api", "directory_protocol", "owner_claim")),
            "Directory/owner compatibility change requires approved migration")
    require(previous["migrations"] == candidate["migrations"], "Schema change requires approved recovery plan")


def ensure_space(path, required):
    require(shutil.disk_usage(path).free > required + 256*1024**2, "Insufficient deployment space")


def remaining_budget(deadline, cap=None):
    remaining = deadline - time.monotonic()
    if remaining <= 0:
        raise TimeoutError("Deadline exceeded")
    return min(remaining, cap) if cap is not None else remaining


def command(*args, timeout=90):
    return subprocess.check_output(args, text=True, timeout=timeout).strip()


def probe_contract(probe, timeout=5):
    output = subprocess.check_output(
        ["/usr/sbin/runuser", "-u", "smallarena-probe", "--", str(probe), "--contract"],
        text=True, timeout=timeout, stderr=subprocess.DEVNULL)
    contract = json.loads(output)
    require(contract.get("probe_schema") == 1
            and isinstance(contract.get("protocols"), list)
            and isinstance(contract.get("directory_protocols"), list)
            and isinstance(contract.get("owner_claims"), list)
            and isinstance(contract.get("directory_api"), str),
            "Invalid admission probe contract")
    return contract


def select_probe(config, manifest, timeout=5):
    protocol = manifest["protocol"]
    probes = config.get("probes")
    if isinstance(probes, dict) and str(protocol) in probes:
        entry = probes[str(protocol)]
        require(isinstance(entry, dict) and "path" in entry and "sha256" in entry, "Invalid versioned probe entry")
        probe, expected = Path(entry["path"]), entry["sha256"]
    else:
        probe, expected = Path(config["probe"]), config["probe_sha256"]
        require(probe == PROBE, "Use the installed admission probe")
    require(probe.parent == PROBE_DIR and not probe.is_symlink(), "Probe must be installed in trusted directory")
    secure_path(probe)
    require(os.access(probe, os.X_OK), "Install trusted admission probe before deployment")
    require(re.fullmatch(r"[0-9a-f]{64}", expected) and digest(probe) == expected,
            "Installed probe checksum mismatch")
    contract = probe_contract(probe, timeout=timeout)
    require(protocol in contract["protocols"]
            and manifest["directory_protocol"] in contract["directory_protocols"]
            and manifest["owner_claim"] in contract["owner_claims"]
            and manifest["directory_api"] == contract["directory_api"],
            f"Installed probe incompatible with release protocol {protocol}")
    return probe


def atomic_json(path, value):
    with tempfile.NamedTemporaryFile(dir=path.parent, mode="w", delete=False) as stream:
        json.dump(value, stream)
        stream.flush()
        os.fsync(stream.fileno())
    os.replace(stream.name, path)
    sync_directory(path.parent)


def sync_directory(path):
    fd = os.open(path, os.O_RDONLY | os.O_DIRECTORY)
    try:
        os.fsync(fd)
    finally:
        os.close(fd)


def activate(name, target):
    temporary = ROOT / (name + ".next")
    temporary.unlink(missing_ok=True)
    temporary.symlink_to(target)
    os.replace(temporary, ROOT / name)
    sync_directory(ROOT)


def secure_release(path):
    require(path.parent == ROOT / "releases" and re.fullmatch(r"[0-9a-f]{40}", path.name),
            "Invalid release SHA")
    secure_path(path, directory=True)
    for item in path.rglob("*"):
        meta = item.lstat()
        require(meta.st_uid == 0 and not meta.st_mode & 0o022
                and (stat.S_ISDIR(meta.st_mode) or stat.S_ISREG(meta.st_mode)), "Untrusted release contents")


def release_path(name):
    require((ROOT / name).is_symlink(), "Release pointer must be a symlink")
    path = (ROOT / name).resolve(strict=True)
    secure_release(path)
    return path


def stop():
    for service in reversed(SERVICES):
        command("systemctl", "stop", service)


def start():
    for service in SERVICES:
        command("systemctl", "start", service)


PROBE_ALLOCATION_UNAVAILABLE = 2
PROBE_MIN_TIMEOUT = 5
PROBE_MAX_TIMEOUT = 60
PROBE_CLEANUP_MARGIN = 3.0
HEALTH_MAX_BYTES = 16 * 1024
# Auth throttle in release 14d605a allows 5 logins/IP/min (including successes).
# Cap admission probe attempts at 4 with stepped backoff so we leave headroom for 1 pre-existing login.
PROBE_MAX_ATTEMPTS = 4
PROBE_RETRY_DELAYS = (5.0, 15.0, 25.0)


ALLOWED_HEALTH_CODES = frozenset({
    "connection_refused", "connection_reset", "ebadf", "dns_error", "tls_error",
    "redirect", "http_status", "invalid_json", "oversized", "truncated",
    "empty_body", "deadline_exceeded", "invalid_url", "os_error", "protocol_error",
})


class HealthCheckError(RuntimeError):
    """Sanitized structured HTTP/HTTPS readiness error (never carries raw bodies or secrets)."""

    def __init__(self, code, errno_num=None, http_status=None):
        self.code = code if code in ALLOWED_HEALTH_CODES else "protocol_error"
        self.errno_num = errno_num if type(errno_num) is int and 0 < errno_num < 65536 else None
        self.http_status = http_status if type(http_status) is int and 100 <= http_status <= 599 else None
        super().__init__(self.format_diag())

    def format_diag(self):
        parts = [f"code={self.code}"]
        if self.http_status is not None:
            parts.append(f"status={self.http_status}")
        if self.errno_num is not None:
            parts.append(f"errno={self.errno_num}")
        return " ".join(parts)


_HTTP_HEALTH_WORKER = r"""
import errno, http.client, json, re, socket, ssl, sys, urllib.parse

def emit(ok, code=None, errno_num=None, status=None):
    out = {"ok": bool(ok)}
    if code is not None:
        out["code"] = code
    if errno_num is not None:
        out["errno"] = int(errno_num)
    if status is not None:
        out["status"] = int(status)
    sys.stdout.write(json.dumps(out))
    sys.exit(0 if ok else 1)

url, max_bytes, timeout, cafile = sys.argv[1], int(sys.argv[2]), float(sys.argv[3]), sys.argv[4]
parsed = urllib.parse.urlsplit(url)
if parsed.scheme not in ("http", "https") or not parsed.hostname or parsed.username or parsed.password:
    emit(False, code="invalid_url")
port = parsed.port or (443 if parsed.scheme == "https" else 80)
path = (parsed.path or "/") + (("?" + parsed.query) if parsed.query else "")
conn = None
try:
    if parsed.scheme == "https":
        ctx = ssl.create_default_context(cafile=cafile or None)
        conn = http.client.HTTPSConnection(parsed.hostname, port, timeout=timeout, context=ctx)
    else:
        conn = http.client.HTTPConnection(parsed.hostname, port, timeout=timeout)
    conn.request("GET", path, headers={"Host": parsed.netloc, "Connection": "close", "Accept": "application/json"})
    resp = conn.getresponse()
    if 300 <= resp.status < 400:
        emit(False, code="redirect", status=resp.status)
    if resp.status != 200:
        emit(False, code="http_status", status=resp.status)

    # Strict HTTP framing validation (fail-closed BEFORE reading body):
    # - Reject simultaneous Transfer-Encoding and Content-Length.
    # - Reject duplicate, signed, negative, or non-digit Content-Length headers.
    # - Allow only a single exact 'chunked' Transfer-Encoding header when TE is present.
    te_headers = resp.headers.get_all("Transfer-Encoding") or []
    cl_headers = resp.headers.get_all("Content-Length") or []
    if te_headers and cl_headers:
        emit(False, code="protocol_error")
    expected_len = None
    if cl_headers:
        if len(cl_headers) != 1:
            emit(False, code="protocol_error")
        cl_val = cl_headers[0].strip()
        if not re.fullmatch(r"[0-9]+", cl_val):
            emit(False, code="protocol_error")
        expected_len = int(cl_val)
        if expected_len > max_bytes:
            emit(False, code="oversized")
    if te_headers:
        if len(te_headers) != 1 or te_headers[0].strip().lower() != "chunked":
            emit(False, code="protocol_error")

    body = resp.read(max_bytes + 1)
    if len(body) > max_bytes:
        emit(False, code="oversized")
    if expected_len is not None and len(body) != expected_len:
        emit(False, code="truncated")
    if te_headers and getattr(resp, "chunk_left", None) is not None:
        emit(False, code="truncated")
    if not body:
        emit(False, code="empty_body")
    data = json.loads(body.decode("utf-8"))
    if not isinstance(data, dict) or data.get("status") != "ok":
        emit(False, code="invalid_json")
    emit(True)
except ssl.SSLError:
    emit(False, code="tls_error")
except socket.gaierror as exc:
    emit(False, code="dns_error", errno_num=exc.errno)
except (http.client.IncompleteRead, http.client.RemoteDisconnected):
    emit(False, code="truncated")
except http.client.HTTPException:
    emit(False, code="protocol_error")
except (TimeoutError, socket.timeout):
    emit(False, code="deadline_exceeded")
except OSError as exc:
    code = "os_error"
    if exc.errno == errno.ECONNREFUSED:
        code = "connection_refused"
    elif exc.errno == errno.ECONNRESET:
        code = "connection_reset"
    elif exc.errno == errno.EBADF:
        code = "ebadf"
    emit(False, code=code, errno_num=exc.errno)
except (UnicodeDecodeError, json.JSONDecodeError, ValueError):
    emit(False, code="invalid_json")
finally:
    if conn is not None:
        try:
            conn.close()
        except OSError:
            pass
"""


def _trusted_python():
    """Return resolved Python interpreter path; when running as root, enforce root-owned trusted path."""
    interp = Path(sys.executable).resolve()
    if os.geteuid() == 0:
        secure_path(interp)
    return str(interp)


def _process_start_time(pid):
    """Read immutable process starttime (field 22) from /proc/<pid>/stat to detect restarts and PID reuse."""
    raw = Path(f"/proc/{pid}/stat").read_text(encoding="ascii", errors="replace")
    close_paren = raw.rfind(")")
    require(close_paren > 0, "Malformed /proc stat")
    fields = raw[close_paren + 2:].split()
    require(len(fields) > 19 and fields[19].isdecimal(), "Missing /proc starttime")
    return fields[19]


def _fetch_health_json(url, deadline, cafile=None):
    """Fetch health JSON via an isolated (-I -S -B, cwd=/) http.client worker enforcing an absolute deadline."""
    budget = remaining_budget(deadline, cap=5.0)
    interp = _trusted_python()
    clean_env = {"PATH": "/usr/bin:/bin", "LANG": "C.UTF-8"}
    try:
        res = subprocess.run(
            [interp, "-I", "-S", "-B", "-c", _HTTP_HEALTH_WORKER,
             url, str(HEALTH_MAX_BYTES), f"{budget:.3f}", str(cafile or "")],
            cwd="/", timeout=budget, stdin=subprocess.DEVNULL,
            capture_output=True, text=True, check=False, env=clean_env,
        )
    except subprocess.TimeoutExpired:
        raise HealthCheckError("deadline_exceeded") from None

    raw_out = res.stdout or ""
    if len(raw_out) > 1024:
        raise HealthCheckError("protocol_error") from None
    try:
        payload = json.loads(raw_out)
    except json.JSONDecodeError:
        raise HealthCheckError("protocol_error") from None
    if not isinstance(payload, dict) or not set(payload).issubset({"ok", "code", "errno", "status"}):
        raise HealthCheckError("protocol_error") from None
    ok_val = payload.get("ok")
    if type(ok_val) is not bool:
        raise HealthCheckError("protocol_error") from None

    if ok_val is True:
        if res.returncode != 0 or set(payload) != {"ok"}:
            raise HealthCheckError("protocol_error") from None
        remaining_budget(deadline)
        return {"status": "ok"}

    if res.returncode == 0:
        raise HealthCheckError("protocol_error") from None
    code = payload.get("code")
    if not isinstance(code, str) or code not in ALLOWED_HEALTH_CODES:
        code = "protocol_error"
    raise HealthCheckError(
        code,
        errno_num=payload.get("errno"),
        http_status=payload.get("status"),
    ) from None


def compute_probe_timeouts(remaining, probe_timeout=65):
    """Compute (probe_budget_int, subprocess_timeout_float) enforcing probe CLI [5, 60] contract without exceeding deadline."""
    sub_timeout = min(float(probe_timeout), float(remaining))
    probe_budget = min(PROBE_MAX_TIMEOUT, math.floor(sub_timeout - PROBE_CLEANUP_MARGIN))
    if probe_budget < PROBE_MIN_TIMEOUT:
        return None
    return int(probe_budget), sub_timeout


def _read_probe_game_port():
    try:
        data = json.loads(PROBE_CREDENTIALS.read_text(encoding="utf-8"))
        port = int(data.get("gamePort", 7777))
        return port if 1 <= port <= 65535 else 7777
    except (OSError, ValueError, TypeError):
        return 7777


def _pid_listens_udp_port(pid, port):
    """Non-mutating check via /proc/<pid>/fd and /proc/<pid>/net/udp{,6} whether pid holds a socket bound to UDP port."""
    fd_dir = Path(f"/proc/{pid}/fd")
    inodes = set()
    try:
        for entry in fd_dir.iterdir():
            try:
                target = os.readlink(entry)
                if target.startswith("socket:[") and target.endswith("]"):
                    inodes.add(target[8:-1])
            except OSError:
                continue
    except OSError:
        return False
    if not inodes:
        return False
    hex_port = f":{port:04X}"
    for table in (Path(f"/proc/{pid}/net/udp"), Path(f"/proc/{pid}/net/udp6")):
        try:
            lines = table.read_text(encoding="ascii", errors="ignore").splitlines()[1:]
        except OSError:
            continue
        for line in lines:
            cols = line.split()
            if len(cols) >= 10 and cols[1].endswith(hex_port) and cols[9] in inodes:
                return True
    return False


def _check_services_and_http(config, path, deadline, check_http=True, stage_box=None):
    stage = "service_identity"
    identities = {}
    for service, binary in zip(SERVICES, ("directory/room-directory", "server/SmallArenaServer.x86_64")):
        stage = f"service_identity:{service}"
        if stage_box is not None:
            stage_box[0] = stage
        require(command("systemctl", "is-active", service,
                        timeout=remaining_budget(deadline, cap=10)) == "active", "Inactive service")
        pid = int(command("systemctl", "show", "-p", "MainPID", "--value", service,
                          timeout=remaining_budget(deadline, cap=10)))
        require(pid > 0 and Path(f"/proc/{pid}/exe").resolve() == path / binary,
                "Wrong executable identity")
        identities[service] = (pid, _process_start_time(pid))
    if check_http:
        for url in ("http://127.0.0.1:18080/healthz", config["https_health"]):
            stage = "public_https_health" if url.startswith("https:") else "local_directory_health"
            if stage_box is not None:
                stage_box[0] = stage
            _fetch_health_json(url, deadline)
    return stage, identities


def _format_exc_diag(exc):
    if isinstance(exc, HealthCheckError):
        return exc.format_diag()
    parts = [f"error={type(exc).__name__}"]
    if isinstance(exc, OSError) and exc.errno is not None:
        parts.append(f"errno={exc.errno}")
    return " ".join(parts)


def health(config, path, timeout=90, probe_timeout=65, retry_interval=2.0, retry_delays=PROBE_RETRY_DELAYS):
    started_at = time.monotonic()
    deadline = started_at + timeout
    secure_path(path / "manifest.json")
    manifest = json.loads((path / "manifest.json").read_text())
    try:
        probe = select_probe(config, manifest, timeout=remaining_budget(deadline, cap=5))
    except (OSError, ValueError, KeyError, TimeoutError, subprocess.SubprocessError) as exc:
        msg = f"Release readiness failed: stage=probe_selection {_format_exc_diag(exc)}"
        syslog.syslog(syslog.LOG_ERR, "smallarena " + msg)
        raise RuntimeError(msg) from None
    stage_box = ["service_readiness"]
    err_diag = "code=deadline_exceeded"
    identities = {}
    stage1_attempts = 0

    # Stage 1: Process liveness, executable identity, and local/public HTTP health (0 login requests).
    while time.monotonic() < deadline:
        stage1_attempts += 1
        try:
            _, identities = _check_services_and_http(config, path, deadline, check_http=True, stage_box=stage_box)
            break
        except (HealthCheckError, OSError, ValueError, KeyError, TimeoutError, subprocess.SubprocessError) as exc:
            err_diag = _format_exc_diag(exc)
            pause = min(retry_interval, deadline - time.monotonic())
            if pause <= 0:
                break
            time.sleep(pause)
    else:
        elapsed = time.monotonic() - started_at
        msg = f"Release readiness failed: stage={stage_box[0]} {err_diag} attempts={stage1_attempts} elapsed={elapsed:.1f}s remaining=0.0s"
        syslog.syslog(syslog.LOG_ERR, "smallarena " + msg)
        raise RuntimeError(msg) from None
    if time.monotonic() >= deadline:
        elapsed = time.monotonic() - started_at
        msg = f"Release readiness failed: stage={stage_box[0]} {err_diag} attempts={stage1_attempts} elapsed={elapsed:.1f}s remaining=0.0s"
        syslog.syslog(syslog.LOG_ERR, "smallarena " + msg)
        raise RuntimeError(msg) from None

    rem = max(0.0, deadline - time.monotonic())
    print(f"Readiness: stage=http_health status=ok attempts={stage1_attempts} elapsed={time.monotonic() - started_at:.1f}s remaining={rem:.1f}s")

    # Stage 2: Non-mutating local UDP listener gate for Dedicated Server (0 login requests while Unity initializes).
    game_port = _read_probe_game_port()
    dedicated_id = identities.get(SERVICES[1])
    dedicated_pid = dedicated_id[0] if isinstance(dedicated_id, tuple) else (dedicated_id or 0)
    if dedicated_pid > 0:
        stage = "dedicated_udp_listener"
        while time.monotonic() < deadline:
            if _pid_listens_udp_port(dedicated_pid, game_port):
                break
            try:
                _, identities = _check_services_and_http(config, path, deadline, check_http=False)
                dedicated_id = identities.get(SERVICES[1])
                dedicated_pid = dedicated_id[0] if isinstance(dedicated_id, tuple) else (dedicated_id or 0)
            except (OSError, ValueError, KeyError, TimeoutError, subprocess.SubprocessError) as exc:
                msg = f"Release readiness failed: stage={stage} error={type(exc).__name__}"
                syslog.syslog(syslog.LOG_ERR, "smallarena " + msg)
                raise RuntimeError(msg) from None
            pause = min(0.5, deadline - time.monotonic())
            if pause <= 0:
                break
            time.sleep(pause)
        if time.monotonic() >= deadline or not _pid_listens_udp_port(dedicated_pid, game_port):
            msg = f"Release readiness failed: stage={stage} error=ListenerTimeout"
            syslog.syslog(syslog.LOG_ERR, "smallarena " + msg)
            raise RuntimeError(msg) from None
        rem = max(0.0, deadline - time.monotonic())
        print(f"Readiness: stage=dedicated_udp_listener status=ok port={game_port} remaining={rem:.1f}s")

    # Stage 3: Rate-limit-aware authenticated KCP admission probe (strict [5, 60]s timeout, max 4 attempts).
    attempt = 0
    while attempt < PROBE_MAX_ATTEMPTS and time.monotonic() < deadline:
        attempt += 1
        # Capture fresh (PID, starttime) for BOTH Directory & Dedicated Server immediately before each probe attempt.
        reval_stage = ["revalidation"]
        try:
            _, before_ids = _check_services_and_http(config, path, deadline, check_http=(attempt > 1), stage_box=reval_stage)
        except (HealthCheckError, OSError, ValueError, KeyError, TimeoutError, subprocess.SubprocessError) as exc:
            elapsed = time.monotonic() - started_at
            rem_now = max(0.0, deadline - time.monotonic())
            msg = (f"Release readiness failed: stage={reval_stage[0]} {_format_exc_diag(exc)} "
                   f"attempt={attempt} elapsed={elapsed:.1f}s remaining={rem_now:.1f}s")
            syslog.syslog(syslog.LOG_ERR, "smallarena " + msg)
            raise RuntimeError(msg) from None

        rem = deadline - time.monotonic()
        budgets = compute_probe_timeouts(rem, probe_timeout=probe_timeout)
        if budgets is None:
            msg = f"Release gameplay readiness failed: stage=admission_budget attempt={attempt} error=InsufficientBudget"
            syslog.syslog(syslog.LOG_ERR, "smallarena " + msg)
            raise RuntimeError(msg) from None
        probe_budget, sub_timeout = budgets
        try:
            result = subprocess.run(
                ["/usr/sbin/runuser", "-u", "smallarena-probe", "--", str(probe),
                 "--timeout", str(probe_budget), str(PROBE_CREDENTIALS), str(path / "manifest.json")],
                check=False, timeout=sub_timeout, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
        except subprocess.TimeoutExpired:
            msg = f"Release gameplay readiness failed: stage=admission_probe attempt={attempt} error=SubprocessTimeout"
            syslog.syslog(syslog.LOG_ERR, "smallarena " + msg)
            raise RuntimeError(msg) from None

        if result.returncode == 0:
            if time.monotonic() > deadline:
                msg = f"Release gameplay readiness failed: stage=admission_deadline attempt={attempt} error=DeadlineExceeded"
                syslog.syslog(syslog.LOG_ERR, "smallarena " + msg)
                raise RuntimeError(msg) from None
            try:
                _, after_ids = _check_services_and_http(config, path, deadline, check_http=False)
            except (HealthCheckError, OSError, ValueError, KeyError, TimeoutError, subprocess.SubprocessError) as exc:
                elapsed = time.monotonic() - started_at
                rem_now = max(0.0, deadline - time.monotonic())
                msg = (f"Release gameplay readiness failed: stage=final_identity {_format_exc_diag(exc)} "
                       f"attempt={attempt} elapsed={elapsed:.1f}s remaining={rem_now:.1f}s")
                syslog.syslog(syslog.LOG_ERR, "smallarena " + msg)
                raise RuntimeError(msg) from None
            if after_ids != before_ids:
                msg = f"Release gameplay readiness failed: stage=final_identity attempt={attempt} error=ProcessRestarted"
                syslog.syslog(syslog.LOG_ERR, "smallarena " + msg)
                raise RuntimeError(msg) from None
            if time.monotonic() > deadline:
                msg = f"Release gameplay readiness failed: stage=final_deadline attempt={attempt} error=DeadlineExceeded"
                syslog.syslog(syslog.LOG_ERR, "smallarena " + msg)
                raise RuntimeError(msg) from None
            rem = max(0.0, deadline - time.monotonic())
            syslog.syslog(syslog.LOG_NOTICE, f"smallarena gameplay readiness verified attempt={attempt}")
            print(f"Readiness: stage=gameplay_admission status=ok attempt={attempt} remaining={rem:.1f}s")
            return

        if result.returncode != PROBE_ALLOCATION_UNAVAILABLE:
            msg = f"Release gameplay readiness failed: stage=admission_probe attempt={attempt} exit_code={result.returncode}"
            syslog.syslog(syslog.LOG_ERR, "smallarena " + msg)
            raise RuntimeError(msg) from None

        rem = max(0.0, deadline - time.monotonic())
        print(f"Readiness: stage=gameplay_admission status=transient_no_available_rooms attempt={attempt} exit_code=2 remaining={rem:.1f}s")
        if attempt >= PROBE_MAX_ATTEMPTS:
            break
        delay = retry_delays[attempt - 1] if attempt - 1 < len(retry_delays) else retry_delays[-1]
        # Only sleep if enough time remains AFTER the sleep to run a valid [5s + margin] probe!
        if deadline - time.monotonic() - delay < PROBE_MIN_TIMEOUT + PROBE_CLEANUP_MARGIN:
            break
        time.sleep(delay)

    msg = f"Release gameplay readiness failed: stage=gameplay_admission error=no_available_rooms attempts={attempt}"
    syslog.syslog(syslog.LOG_ERR, "smallarena " + msg)
    raise RuntimeError(msg) from None


def backup(database, destination, migrations):
    partial = destination.with_suffix(".partial")
    require(not destination.exists() and not partial.exists(), "Backup path already exists")
    with closing(sqlite3.connect(database.as_uri() + "?mode=ro", uri=True)) as source:
        versions = [row[0] for row in source.execute("SELECT version FROM schema_migrations ORDER BY version")]
        require(versions == sorted(int(n.split("_")[0]) for n in migrations),
                "Database schema does not match release")
        require(source.execute("PRAGMA integrity_check").fetchone() == ("ok",), "Database integrity failed")
        with closing(sqlite3.connect(partial)) as target:
            source.backup(target)
            require(target.execute("PRAGMA integrity_check").fetchone() == ("ok",), "Backup integrity failed")
    partial.chmod(0o600)
    with partial.open("rb") as stream:
        os.fsync(stream.fileno())
    os.replace(partial, destination)
    sync_directory(destination.parent)


def journal_targets(journal):
    require(set(journal) == {"old", "candidate", "previous", "phase"}
            and journal["phase"] in ("pending", "committed"), "Invalid journal")
    for key in ("old", "candidate", "previous"):
        require((key == "previous" and journal[key] is None)
                or (isinstance(journal[key], str) and re.fullmatch(r"[0-9a-f]{40}", journal[key])),
                "Invalid journal release SHA")
    require(journal["old"] != journal["candidate"] and journal["previous"] != journal["candidate"],
            "Invalid journal release relationship")
    return ROOT / "releases" / journal["old"], ROOT / "releases" / journal["candidate"]


def recover(config, journal):
    old, candidate = journal_targets(journal)
    target = candidate if journal["phase"] == "committed" else old
    secure_release(target)
    stop()
    activate("current", target)
    start()
    health(config, target)
    previous = old.name if journal["phase"] == "committed" else journal["previous"]
    if previous:
        previous_path = ROOT / "releases" / previous
        secure_release(previous_path)
        activate("previous", previous_path)
    else:
        (ROOT / "previous").unlink(missing_ok=True)
        sync_directory(ROOT)
    if journal["phase"] == "pending" and candidate.is_dir() and not candidate.is_symlink():
        shutil.rmtree(candidate)
        sync_directory(candidate.parent)
    print("Recovered and verified", target.name)


def transaction(config, old, candidate, extracted, database, backup_path, migrations, journal_path):
    prior_path = ROOT / "previous"
    require(not prior_path.exists() or prior_path.is_symlink(), "Invalid previous pointer")
    prior = release_path("previous").name if prior_path.is_symlink() else None
    journal = {"old": old.name, "candidate": candidate.name, "previous": prior, "phase": "pending"}
    journal_targets(journal)
    atomic_json(journal_path, journal)
    try:
        extracted.rename(candidate)
        sync_directory(candidate.parent)
        stop()
        backup(database, backup_path, migrations)
        activate("current", candidate)
        start()
        health(config, candidate)
    except Exception:
        recover(config, journal)
        journal_path.unlink()
        sync_directory(ROOT)
        raise
    # Durable commit decision precedes changing the rollback pointer.
    journal["phase"] = "committed"
    atomic_json(journal_path, journal)
    activate("previous", old)
    journal_path.unlink()
    sync_directory(ROOT)
    syslog.syslog(syslog.LOG_NOTICE, "smallarena deployment activated " + candidate.name)
    print("Activated", candidate.name)


def deploy(run, commit, checksum, expiry):
    require(os.geteuid() == 0 and run.isascii() and run.isdecimal(), "Invalid deployment invocation")
    require(re.fullmatch(r"[0-9a-f]{40}", commit) and re.fullmatch(r"[0-9a-f]{64}", checksum),
            "Invalid release identity")
    os.umask(0o077)
    for path in (ROOT, ROOT / "releases", ROOT / "backups"):
        secure_path(path, directory=True)
    secure_path(CONFIG)
    config = json.loads(CONFIG.read_text())
    database = Path(config["database"])
    require(database.is_absolute() and database.is_file() and not database.is_symlink()
            and not database.resolve().is_relative_to(ROOT / "releases"), "Invalid persistent database")
    require(config["https_health"].startswith("https://"), "HTTPS health URL required")
    if "probes" in config:
        require(isinstance(config["probes"], dict) and config["probes"], "Invalid probes configuration")
    else:
        probe = Path(config["probe"])
        require(probe == PROBE, "Use the installed admission probe")
        secure_path(probe)
        require(re.fullmatch(r"[0-9a-f]{64}", config["probe_sha256"]) and digest(probe) == config["probe_sha256"],
                "Installed probe checksum mismatch")
        require(os.access(probe, os.X_OK), "Install trusted admission probe before deployment")
    credentials = PROBE_CREDENTIALS
    secure_path(credentials)
    require(not credentials.stat().st_mode & 0o007, "Probe credentials accessible to other users")
    journal_path = ROOT / "deployment-pending.json"
    with open_lock(ROOT / "deployment.lock") as lock, ExitStack() as resources:
        fcntl.flock(lock, fcntl.LOCK_EX | fcntl.LOCK_NB)
        bootstrap_state = Path("/var/lib/smallarena-bootstrap/state.json")
        if bootstrap_state.exists() or bootstrap_state.is_symlink():
            secure_path(bootstrap_state)
            bs_phase = json.loads(bootstrap_state.read_text()).get("phase")
            require(bs_phase not in ("ACTIVATING", "RECOVERING"),
                    f"Bootstrap transaction incomplete (phase={bs_phase}); run bootstrap recover first")
        # Open each untrusted staging component without following symlinks.
        stage_fd = os.open(STAGING, os.O_RDONLY | os.O_DIRECTORY | os.O_NOFOLLOW)
        try:
            run_fd = os.open(run, os.O_RDONLY | os.O_DIRECTORY | os.O_NOFOLLOW, dir_fd=stage_fd)
            try:
                signature_stream = resources.enter_context(os.fdopen(os.open("authorization.sig", os.O_RDONLY | os.O_NOFOLLOW | os.O_NONBLOCK, dir_fd=run_fd), "rb"))
                artifact_stream = resources.enter_context(os.fdopen(os.open("deployment.tar.gz", os.O_RDONLY | os.O_NOFOLLOW | os.O_NONBLOCK, dir_fd=run_fd), "rb"))
            finally:
                os.close(run_fd)
        finally:
            os.close(stage_fd)
        with tempfile.TemporaryDirectory(dir=ROOT) as private:
            signature = Path(private) / "authorization.sig"
            with signature_stream as stream:
                require(stat.S_ISREG(os.fstat(stream.fileno()).st_mode), "Invalid signature file")
                signature.write_bytes(stream.read(8193))
            require(signature.stat().st_size <= 8192, "Oversized signature")
            authorized(run, commit, checksum, expiry, signature)
            bundle = Path(private) / "deployment.tar.gz"
            with artifact_stream as input_file:
                require(stat.S_ISREG(os.fstat(input_file.fileno()).st_mode), "Invalid staging file")
                ensure_space(ROOT, os.fstat(input_file.fileno()).st_size)
                with bundle.open("xb") as output:
                    remaining = os.fstat(input_file.fileno()).st_size
                    while remaining:
                        block = input_file.read(min(1024 * 1024, remaining))
                        require(block, "Staging file truncated")
                        output.write(block)
                        remaining -= len(block)
            manifest = verify(bundle, checksum, commit)
            if journal_path.exists() or journal_path.is_symlink():
                secure_path(journal_path)
                recover(config, json.loads(journal_path.read_text()))
                journal_path.unlink()
                sync_directory(ROOT)
            old = release_path("current")
            secure_path(old / "manifest.json")
            previous = json.loads((old / "manifest.json").read_text())
            require(previous["commit"] == old.name, "Active release identity mismatch")
            compatible(previous, manifest)
            select_probe(config, previous)
            select_probe(config, manifest)
            needed = sum(f["size"] for f in manifest["files"].values()) + database.stat().st_size * 2
            ensure_space(ROOT, needed)
            health(config, old)
            directory_pid = int(command("systemctl", "show", "-p", "MainPID", "--value", SERVICES[0]))
            environment = Path(f"/proc/{directory_pid}/environ").read_bytes().split(b"\0")
            require(b"AUTH_DB_PATH=" + os.fsencode(database) in environment,
                    "Directory process must use the configured durable AUTH_DB_PATH")
            candidate = ROOT / "releases" / commit
            if candidate == old:
                require(previous == manifest, "Active release identity collision")
                return
            require(not candidate.exists(), "Release already exists; inspect before retry")
            extracted = Path(private) / "release"
            verify(bundle, checksum, commit, extracted)
            extracted.chmod(0o755)
            for item in extracted.rglob("*"):
                if item.is_dir():
                    item.chmod(0o755)
                else:
                    with item.open("rb") as stream:
                        os.fsync(stream.fileno())
            for directory in sorted((p for p in extracted.rglob("*") if p.is_dir()), key=lambda p: len(p.parts), reverse=True):
                sync_directory(directory)
            sync_directory(extracted)
            backups = ROOT / "backups"
            backups.mkdir(mode=0o700, exist_ok=True)
            transaction(config, old, candidate, extracted, database,
                        backups / f"{run}-{commit}-{time.time_ns()}.sqlite", manifest["migrations"], journal_path)
            try:
                # Retain only managed releases; never remove the rollback target or data directories.
                for path in (ROOT / "releases").iterdir():
                    if path not in (old, candidate) and re.fullmatch(r"[0-9a-f]{40}", path.name) and not path.is_symlink():
                        if (path / "manifest.json").is_file():
                            try:
                                shutil.rmtree(path)
                            except OSError:
                                print("Warning: committed release; retention cleanup failed")
                managed_backups = [p for p in backups.glob("*.sqlite")
                                   if re.fullmatch(r"[0-9]+-[0-9a-f]{40}-[0-9]+\.sqlite", p.name) and not p.is_symlink()]
                for path in sorted(managed_backups, key=lambda p: p.stat().st_mtime, reverse=True)[5:]:
                    try:
                        path.unlink()
                    except OSError:
                        print("Warning: committed release; backup cleanup failed")
            except OSError:
                print("Warning: committed release; retention cleanup failed")


if __name__ == "__main__":
    if len(sys.argv) != 6 or sys.argv[5] != "maintenance-approved":
        sys.exit("Usage: deploy.py RUN COMMIT SHA256 EXPIRY maintenance-approved")
    deploy(*sys.argv[1:5])
