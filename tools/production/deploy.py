"""Root-owned deployment entry point. Install separately from uploaded releases."""
from contextlib import closing
import fcntl
import json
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

from release import require, verify

ROOT = Path("/opt/smallarena")
CONFIG = Path("/etc/smallarena/deploy.json")
STAGING = Path("/home/smallarena-deploy/deploy")
SERVICES = ("smallarena-directory.service", "smallarena-dedicated.service")


def command(*args):
    return subprocess.check_output(args, text=True, timeout=90).strip()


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


def release_path(name):
    path = (ROOT / name).resolve(strict=True)
    require(path.parent == ROOT / "releases" and path.is_dir(), "Invalid release link")
    return path


def stop():
    for service in reversed(SERVICES):
        command("systemctl", "stop", service)


def start():
    for service in SERVICES:
        command("systemctl", "start", service)


def health(config, path):
    deadline = time.monotonic() + 90
    check = "service readiness"
    while time.monotonic() < deadline:
        try:
            for service, binary in zip(SERVICES, ("directory/room-directory", "server/SmallArenaServer.x86_64")):
                check = service + " state/identity"
                require(command("systemctl", "is-active", service) == "active", "Inactive service")
                pid = int(command("systemctl", "show", "-p", "MainPID", "--value", service))
                require(pid > 0 and Path(f"/proc/{pid}/exe").resolve() == path / binary,
                        "Wrong executable identity")
            for url in ("http://127.0.0.1:18080/healthz", config["https_health"]):
                check = "public HTTPS" if url.startswith("https:") else "local Directory"
                with urllib.request.urlopen(url, timeout=5) as response:
                    require(response.status == 200 and json.load(response)["status"] == "ok", "API unhealthy")
            # Probe must perform a real authenticated KCP admission and clean up its room.
            check = "authenticated KCP admission/room probe"
            subprocess.run([config["probe"], path.name], check=True, timeout=30,
                           stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
            return
        except (OSError, ValueError, KeyError, subprocess.SubprocessError):
            time.sleep(2)
    syslog.syslog(syslog.LOG_ERR, "smallarena readiness failed: " + check)
    raise RuntimeError("Release readiness failed: " + check)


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


def recover(config, journal):
    old = ROOT / "releases" / journal["old"]
    require(old.parent == ROOT / "releases" and old.is_dir(), "Missing rollback target")
    stop()
    activate("current", old)
    start()
    health(config, old)
    candidate = ROOT / "releases" / journal["candidate"]
    if candidate != old and candidate.is_dir() and not candidate.is_symlink():
        shutil.rmtree(candidate)
    syslog.syslog(syslog.LOG_NOTICE, "smallarena deployment recovered " + old.name)
    print("Recovered and verified", old.name)


def transaction(config, old, candidate, extracted, database, backup_path, migrations, journal_path):
    journal = {"old": old.name, "candidate": candidate.name}
    atomic_json(journal_path, journal)
    syslog.syslog(syslog.LOG_NOTICE, "smallarena deployment activating " + candidate.name)
    try:
        extracted.rename(candidate)
        sync_directory(candidate.parent)
        stop()
        backup(database, backup_path, migrations)
        activate("current", candidate)
        start()
        health(config, candidate)
        activate("previous", old)
    except Exception:
        syslog.syslog(syslog.LOG_ERR, "smallarena deployment failed " + candidate.name)
        recover(config, journal)
        journal_path.unlink()
        sync_directory(ROOT)
        raise
    journal_path.unlink()
    sync_directory(ROOT)
    syslog.syslog(syslog.LOG_NOTICE, "smallarena deployment activated " + candidate.name)
    print("Activated", candidate.name)


def deploy(run, commit, checksum):
    require(os.geteuid() == 0 and run.isdecimal(), "Invalid deployment invocation")
    require(re.fullmatch(r"[0-9a-f]{40}", commit) and re.fullmatch(r"[0-9a-f]{64}", checksum),
            "Invalid release identity")
    os.umask(0o077)
    config = json.loads(CONFIG.read_text())
    database = Path(config["database"])
    probe = Path(config["probe"])
    require(database.is_absolute() and database.is_file() and not database.is_symlink()
            and not database.resolve().is_relative_to(ROOT / "releases"), "Invalid persistent database")
    require(config["https_health"].startswith("https://"), "HTTPS health URL required")
    require(probe.is_file() and probe.stat().st_uid == 0 and not probe.stat().st_mode & 0o022
            and os.access(probe, os.X_OK), "Install trusted admission probe before deployment")
    journal_path = ROOT / "deployment-pending.json"
    with (ROOT / "deployment.lock").open("a") as lock:
        fcntl.flock(lock, fcntl.LOCK_EX | fcntl.LOCK_NB)
        if journal_path.exists():
            recover(config, json.loads(journal_path.read_text()))
            journal_path.unlink()
            sync_directory(ROOT)
        old = release_path("current")
        previous = json.loads((old / "manifest.json").read_text())
        require(previous["commit"] == old.name, "Active release identity mismatch")
        # Open each untrusted staging component without following symlinks.
        stage_fd = os.open(STAGING, os.O_RDONLY | os.O_DIRECTORY | os.O_NOFOLLOW)
        try:
            run_fd = os.open(run, os.O_RDONLY | os.O_DIRECTORY | os.O_NOFOLLOW, dir_fd=stage_fd)
            try:
                artifact_fd = os.open("deployment.tar.gz", os.O_RDONLY | os.O_NOFOLLOW | os.O_NONBLOCK, dir_fd=run_fd)
            finally:
                os.close(run_fd)
        finally:
            os.close(stage_fd)
        with tempfile.TemporaryDirectory(dir=ROOT) as private:
            bundle = Path(private) / "deployment.tar.gz"
            with os.fdopen(artifact_fd, "rb") as input_file:
                require(stat.S_ISREG(os.fstat(input_file.fileno()).st_mode), "Invalid staging file")
                require(shutil.disk_usage(ROOT).free > os.fstat(input_file.fileno()).st_size + 256*1024**2,
                        "Insufficient staging space")
                with bundle.open("xb") as output:
                    remaining = os.fstat(input_file.fileno()).st_size
                    while remaining:
                        block = input_file.read(min(1024 * 1024, remaining))
                        require(block, "Staging file truncated")
                        output.write(block)
                        remaining -= len(block)
            manifest = verify(bundle, checksum, commit)
            require(previous["migrations"] == manifest["migrations"], "Schema change requires approved recovery plan")
            needed = sum(f["size"] for f in manifest["files"].values()) + database.stat().st_size * 2
            require(shutil.disk_usage(ROOT).free > needed + 256*1024**2, "Insufficient release space")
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
            for directory in extracted.rglob("*"):
                if directory.is_dir():
                    directory.chmod(0o755)
            backups = ROOT / "backups"
            backups.mkdir(mode=0o700, exist_ok=True)
            transaction(config, old, candidate, extracted, database,
                        backups / f"{run}-{commit}-{time.time_ns()}.sqlite", manifest["migrations"], journal_path)
            # Retain only managed releases; never remove the rollback target or data directories.
            for path in (ROOT / "releases").iterdir():
                if path not in (old, candidate) and re.fullmatch(r"[0-9a-f]{40}", path.name) and not path.is_symlink():
                    if (path / "manifest.json").is_file():
                        shutil.rmtree(path)
            managed_backups = [p for p in backups.glob("*.sqlite")
                               if re.fullmatch(r"[0-9]+-[0-9a-f]{40}-[0-9]+\.sqlite", p.name) and not p.is_symlink()]
            for path in sorted(managed_backups, key=lambda p: p.stat().st_mtime, reverse=True)[5:]:
                path.unlink()


if __name__ == "__main__":
    if len(sys.argv) != 5 or sys.argv[4] != "maintenance-approved":
        sys.exit("Usage: deploy.py RUN COMMIT SHA256 maintenance-approved")
    deploy(*sys.argv[1:4])
