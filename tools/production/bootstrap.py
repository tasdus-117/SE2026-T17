"""Initial production VPS bootstrap and legacy migration (Python stdlib only)."""
import argparse
import json
import os
import platform
import pwd
import re
import shlex
import shutil
import sqlite3
import stat
import subprocess
import sys
import time
import urllib.error
import urllib.request
from contextlib import closing
from pathlib import Path

import deploy
from release import DIRECTORY, SERVER, digest, require, verify, verify_artifact

LIB_DIR = Path("/usr/local/lib/smallarena")
WRAPPER = Path("/usr/local/sbin/smallarena-deploy")
SUDOERS = Path("/etc/sudoers.d/smallarena-deploy")
SYSTEMD_DIR = Path("/etc/systemd/system")
BACKUP_ROOT = Path("/var/backups")
STATE_DIR = Path("/var/lib/smallarena")
DROPIN_NAME = "10-smallarena-release.conf"
BOOTSTRAP_STATE = Path("/etc/smallarena/bootstrap-legacy-state.json")
DEPLOY_USER = "smallarena-deploy"
PROBE_USER = "smallarena-probe"
RUNTIME_USER = "smallarena"
REQUIRED_TOOLS = ("python3", "openssl", "systemctl", "runuser", "visudo")


def run_cmd(args, timeout=30, check=True, input_text=None):
    return subprocess.run(args, text=True, input=input_text, capture_output=True, timeout=timeout, check=check)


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


def parse_exec_args(exec_start, expected_suffix):
    """Extract CLI arguments from a systemd ExecStart line without exposing secrets."""
    raw = exec_start.strip()
    if raw.startswith("{"):
        match = re.search(r"argv\[\]=([^;]+)", raw)
        if match:
            raw = match.group(1).strip()
    tokens = shlex.split(raw)
    require(tokens and tokens[0].endswith(expected_suffix),
            f"Unexpected ExecStart executable (expected *{expected_suffix}): {tokens[0] if tokens else '<empty>'}")
    return tokens[1:]


def preflight(database, https_health="", local_health="http://127.0.0.1:18080/healthz"):
    """Read-only VPS audit. Never prints secrets, tokens, or credentials."""
    blockers = []
    warnings = []
    info = {}

    # 1) OS & architecture
    sys_name, machine = platform.system(), platform.machine()
    info["os"] = f"{sys_name} {machine}"
    if sys_name != "Linux" or machine != "x86_64":
        blockers.append(f"Unsupported platform: {sys_name}/{machine} (expected Linux x86_64)")

    # 2) Resources (RAM, swap, disk, active editor processes)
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

    # 3) Required tools
    missing_tools = [tool for tool in REQUIRED_TOOLS if shutil.which(tool) is None]
    if missing_tools:
        blockers.append("Missing required tools: " + ", ".join(missing_tools))

    # 4) Systemd services & executable identities (redacted — never reads EnvironmentFile)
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

    # 5) Legacy layout & existing deployment state
    info["root_exists"] = root_dir.exists()
    if root_dir.exists():
        st = root_dir.lstat()
        info["root_owner_uid"] = st.st_uid
        info["root_mode"] = oct(stat.S_IMODE(st.st_mode))
    if (root_dir / "current").exists() or (root_dir / "current").is_symlink():
        warnings.append("Existing /opt/smallarena/current pointer detected (inspect partial or prior bootstrap)")
    if (root_dir / "deployment-pending.json").exists():
        blockers.append("Pending deployment journal exists at /opt/smallarena/deployment-pending.json")

    # 6) Persistent SQLite DB integrity & migrations
    try:
        versions = inspect_sqlite(database)
        info["db_migrations"] = versions
    except Exception as exc:
        blockers.append(f"Database check failed: {exc}")

    # 7) Health endpoints
    try:
        if not check_http_health(local_health, timeout=3):
            warnings.append(f"Local Directory health unhealthy: {local_health}")
    except Exception as exc:
        warnings.append(f"Local Directory health unreachable ({local_health}): {exc}")

    if https_health:
        if not https_health.startswith("https://"):
            blockers.append("Public health URL must use https://")
        else:
            try:
                if not check_http_health(https_health, timeout=5):
                    warnings.append(f"Public HTTPS health unhealthy: {https_health}")
            except Exception as exc:
                warnings.append(f"Public HTTPS health unreachable ({https_health}): {exc}")

    report = {"ok": not blockers, "blockers": blockers, "warnings": warnings, "info": info}
    print(json.dumps(report, indent=2, sort_keys=True))
    return report


def ensure_user(name, system=False):
    try:
        return pwd.getpwnam(name)
    except KeyError:
        cmd = (["useradd", "--system", "--no-create-home", "--shell", "/usr/sbin/nologin", name]
               if system else ["useradd", "--create-home", "--shell", "/bin/bash", name])
        run_cmd(cmd, timeout=15)
        return pwd.getpwnam(name)


def snapshot_legacy(backup_dir, database, migrations):
    """Create a consistent SQLite Online Backup and snapshot unit/drop-in metadata (never secrets)."""
    backup_dir.mkdir(mode=0o700, parents=True, exist_ok=True)
    db_backup = backup_dir / "auth-pre-bootstrap.sqlite"
    deploy.backup(database, db_backup, migrations)
    units_dir = backup_dir / "systemd"
    units_dir.mkdir(mode=0o700, exist_ok=True)
    for service in deploy.SERVICES:
        src = SYSTEMD_DIR / service
        if src.is_file():
            shutil.copy2(src, units_dir / service)
        dropin = SYSTEMD_DIR / (service + ".d")
        if dropin.is_dir():
            shutil.copytree(dropin, units_dir / (service + ".d"), dirs_exist_ok=True)
    return db_backup


def prepare(artifact_dir, commit, database, https_health, signing_pub=None, dry_run=False,
            source_dir=None, backup_root=None):
    """Non-disruptive preparation: verifies artifact & DB, creates backups, installs tooling and stages release."""
    require(os.geteuid() == 0, "prepare must run as root")
    require(https_health.startswith("https://"), "Public HTTPS health URL required")
    manifest = verify_artifact(artifact_dir, commit)
    db_versions = inspect_sqlite(database)
    expected_versions = sorted(int(n.split("_")[0]) for n in manifest["migrations"])
    require(db_versions == expected_versions,
            f"Database migrations {db_versions} do not match release {expected_versions}")
    require(not (deploy.ROOT / "deployment-pending.json").exists(),
            "Refusing prepare while deployment-pending.json exists")

    src_tools = source_dir or Path(__file__).resolve().parent
    for name in ("release.py", "deploy.py", "bootstrap.py"):
        require((src_tools / name).is_file(), f"Missing production script: {src_tools / name}")

    if dry_run:
        print(json.dumps({
            "dry_run": True, "commit": commit, "protocol": manifest["protocol"],
            "db_migrations": db_versions, "release_dir": str(deploy.ROOT / "releases" / commit),
            "probe_sha256": digest(artifact_dir / "admission-probe"),
        }, indent=2, sort_keys=True))
        return manifest

    os.umask(0o077)
    ensure_user(DEPLOY_USER, system=False)
    probe_acct = ensure_user(PROBE_USER, system=True)
    runtime_acct = pwd.getpwnam(RUNTIME_USER)

    # 1) Consistent SQLite Online Backup + legacy systemd snapshot outside releases
    b_root = backup_root or BACKUP_ROOT
    snap_dir = b_root / f"smallarena-bootstrap-{commit[:12]}-{time.time_ns()}"
    db_backup = snapshot_legacy(snap_dir, database, manifest["migrations"])

    # 2) Writable Unity/Mono runtime config directory under /var/lib/smallarena/config
    cfg_dir = STATE_DIR / "config"
    cfg_dir.mkdir(mode=0o700, parents=True, exist_ok=True)
    os.chown(cfg_dir, runtime_acct.pw_uid, runtime_acct.pw_gid)
    legacy_cfg = deploy.ROOT / ".config"
    if legacy_cfg.is_dir() and not any(cfg_dir.iterdir()):
        shutil.copytree(legacy_cfg, cfg_dir, dirs_exist_ok=True)
        for item in cfg_dir.rglob("*"):
            os.chown(item, runtime_acct.pw_uid, runtime_acct.pw_gid)

    # 3) Root-owned deployment infrastructure directories
    (deploy.ROOT / "releases").mkdir(mode=0o755, parents=True, exist_ok=True)
    os.chown(deploy.ROOT / "releases", 0, 0)
    (deploy.ROOT / "backups").mkdir(mode=0o700, parents=True, exist_ok=True)
    os.chown(deploy.ROOT / "backups", 0, 0)
    LIB_DIR.mkdir(mode=0o755, parents=True, exist_ok=True)
    os.chown(LIB_DIR, 0, 0)
    deploy.CONFIG.parent.mkdir(mode=0o755, parents=True, exist_ok=True)
    deploy.PROBE_CREDENTIALS.parent.mkdir(mode=0o750, parents=True, exist_ok=True)
    os.chown(deploy.PROBE_CREDENTIALS.parent, 0, probe_acct.pw_gid)
    deploy.PROBE_CREDENTIALS.parent.chmod(0o750)
    deploy.STAGING.mkdir(mode=0o700, parents=True, exist_ok=True)
    deploy_acct = pwd.getpwnam(DEPLOY_USER)
    os.chown(deploy.STAGING, deploy_acct.pw_uid, deploy_acct.pw_gid)

    # 4) Install root-owned scripts, probe binary, sudo wrapper, signing key and deploy.json
    for name in ("release.py", "deploy.py", "bootstrap.py"):
        dst = LIB_DIR / name
        shutil.copyfile(src_tools / name, dst)
        os.chown(dst, 0, 0)
        dst.chmod(0o644)

    probe_dst = LIB_DIR / "admission-probe"
    shutil.copyfile(artifact_dir / "admission-probe", probe_dst)
    os.chown(probe_dst, 0, 0)
    probe_dst.chmod(0o755)
    probe_sha = digest(probe_dst)

    WRAPPER.parent.mkdir(mode=0o755, parents=True, exist_ok=True)
    WRAPPER.write_text("#!/bin/sh\nexec /usr/bin/env -i PATH=/usr/bin:/bin /usr/bin/python3 "
                       f"{LIB_DIR}/deploy.py \"$@\"\n", encoding="ascii")
    os.chown(WRAPPER, 0, 0)
    WRAPPER.chmod(0o755)

    if signing_pub is not None:
        require(signing_pub.is_file(), f"Missing signing public key: {signing_pub}")
        shutil.copyfile(signing_pub, deploy.TRUST_KEY)
        os.chown(deploy.TRUST_KEY, 0, 0)
        deploy.TRUST_KEY.chmod(0o644)

    deploy_cfg = {
        "database": str(database),
        "https_health": https_health,
        "probe": str(probe_dst),
        "probe_sha256": probe_sha,
    }
    deploy.atomic_json(deploy.CONFIG, deploy_cfg)
    os.chown(deploy.CONFIG, 0, 0)
    deploy.CONFIG.chmod(0o600)

    # 5) Extract verified release into /opt/smallarena/releases/<commit> (does not activate)
    release_dir = deploy.ROOT / "releases" / commit
    if release_dir.exists():
        existing_manifest = release_dir / "manifest.json"
        require(existing_manifest.is_file() and json.loads(existing_manifest.read_text()) == manifest,
                f"Existing release directory {release_dir} does not match verified manifest")
    else:
        bundle = artifact_dir / "deployment.tar.gz"
        verify(bundle, digest(bundle), commit, release_dir)
    release_dir.chmod(0o755)
    os.chown(release_dir, 0, 0)
    for item in release_dir.rglob("*"):
        os.chown(item, 0, 0)
        if item.is_dir():
            item.chmod(0o755)

    print(f"Prepared release {commit} (backup={db_backup}, probe_sha256={probe_sha}); services untouched")
    return manifest


def write_dropins(directory_args, server_args):
    dropins = []
    specs = (
        (deploy.SERVICES[0], DIRECTORY, directory_args),
        (deploy.SERVICES[1], SERVER, server_args),
    )
    for service, binary, extra_args in specs:
        d_dir = SYSTEMD_DIR / (service + ".d")
        d_dir.mkdir(mode=0o755, parents=True, exist_ok=True)
        path = d_dir / DROPIN_NAME
        workdir = deploy.ROOT / "current" / binary.split("/", 1)[0]
        exec_line = shlex.join([str(deploy.ROOT / "current" / binary), *extra_args])
        path.write_text(
            "[Service]\n"
            f"WorkingDirectory={workdir}\n"
            f"Environment=HOME={STATE_DIR}\n"
            f"Environment=XDG_CONFIG_HOME={STATE_DIR}/config\n"
            "ExecStart=\n"
            f"ExecStart={exec_line}\n",
            encoding="utf-8",
        )
        os.chown(path, 0, 0)
        path.chmod(0o644)
        dropins.append(path)
    return dropins


def rollback_legacy(database=None):
    """Restore legacy systemd configuration and untouched legacy installation."""
    require(os.geteuid() == 0, "rollback-legacy must run as root")
    state = json.loads(BOOTSTRAP_STATE.read_text()) if BOOTSTRAP_STATE.is_file() else {}
    deploy.stop()
    for service in deploy.SERVICES:
        dropin = SYSTEMD_DIR / (service + ".d") / DROPIN_NAME
        dropin.unlink(missing_ok=True)
    current = deploy.ROOT / "current"
    if current.is_symlink():
        current.unlink()
        deploy.sync_directory(deploy.ROOT)
    if "root_uid" in state and "root_gid" in state:
        os.chown(deploy.ROOT, int(state["root_uid"]), int(state["root_gid"]))
    if "root_mode" in state:
        deploy.ROOT.chmod(int(state["root_mode"]))
    run_cmd(["systemctl", "daemon-reload"], timeout=15)
    deploy.start()
    db_path = Path(database or state.get("database", str(STATE_DIR / "auth.db")))
    if db_path.is_file():
        inspect_sqlite(db_path)
    print("Rolled back to legacy installation and verified database integrity")


def activate(commit, maintenance_approved, dry_run=False):
    """Activate initial prepared release during approved maintenance with automatic legacy rollback."""
    require(os.geteuid() == 0, "activate must run as root")
    require(maintenance_approved, "Initial activation requires explicit --maintenance-approved")
    require(re.fullmatch(r"[0-9a-f]{40}", commit), "Full 40-char commit SHA required")

    deploy.secure_path(deploy.CONFIG)
    deploy.secure_path(deploy.TRUST_KEY)
    deploy.secure_path(deploy.PROBE_CREDENTIALS)
    require(not deploy.PROBE_CREDENTIALS.stat().st_mode & 0o007,
            "Probe credentials accessible to other users (require 0640 root:smallarena-probe)")

    config = json.loads(deploy.CONFIG.read_text())
    database = Path(config["database"])
    require(database.is_absolute() and database.is_file() and not database.is_symlink(),
            "Configured persistent database missing")

    release_dir = deploy.ROOT / "releases" / commit
    require(release_dir.is_dir() and (release_dir / "manifest.json").is_file(),
            f"Prepared release missing: {release_dir}")
    manifest = json.loads((release_dir / "manifest.json").read_text())
    require(manifest.get("commit") == commit, "Prepared release manifest commit mismatch")

    current = deploy.ROOT / "current"
    if current.is_symlink():
        require(current.resolve() == release_dir,
                "Active /opt/smallarena/current already points to another release; use smallarena-deploy instead")
    elif current.exists():
        raise ValueError("/opt/smallarena/current exists and is not a symlink")

    db_versions = inspect_sqlite(database)
    expected_versions = sorted(int(n.split("_")[0]) for n in manifest["migrations"])
    require(db_versions == expected_versions, "Database migrations do not match release")
    deploy.select_probe(config, manifest)

    dir_exec = systemctl_show(deploy.SERVICES[0], "ExecStart").get("ExecStart", "")
    srv_exec = systemctl_show(deploy.SERVICES[1], "ExecStart").get("ExecStart", "")
    dir_args = parse_exec_args(dir_exec, "room-directory")
    srv_args = parse_exec_args(srv_exec, "SmallArenaServer.x86_64")

    if dry_run:
        print(json.dumps({
            "dry_run": True, "commit": commit, "directory_args": dir_args, "server_args": srv_args,
            "probe_verified": True, "db_migrations": db_versions,
        }, indent=2, sort_keys=True))
        return

    root_meta = deploy.ROOT.lstat()
    deploy.atomic_json(BOOTSTRAP_STATE, {
        "root_uid": root_meta.st_uid,
        "root_gid": root_meta.st_gid,
        "root_mode": stat.S_IMODE(root_meta.st_mode),
        "database": str(database),
        "commit": commit,
    })
    os.chown(BOOTSTRAP_STATE, 0, 0)
    BOOTSTRAP_STATE.chmod(0o600)

    try:
        # Non-recursively switch /opt/smallarena to root:root 0755 so deploy.py ancestor checks pass.
        os.chown(deploy.ROOT, 0, 0)
        deploy.ROOT.chmod(0o755)
        deploy.secure_release(release_dir)

        deploy.stop()
        backup_path = deploy.ROOT / "backups" / f"bootstrap-{commit}-{time.time_ns()}.sqlite"
        deploy.backup(database, backup_path, manifest["migrations"])
        deploy.activate("current", release_dir)
        write_dropins(dir_args, srv_args)
        run_cmd(["systemctl", "daemon-reload"], timeout=15)
        deploy.start()
        deploy.health(config, release_dir)
    except Exception:
        rollback_legacy(database)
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
    p_prep.add_argument("--database", type=Path, default=STATE_DIR / "auth.db")
    p_prep.add_argument("--https-health", required=True)
    p_prep.add_argument("--signing-pub", type=Path)
    p_prep.add_argument("--dry-run", action="store_true")

    p_act = sub.add_parser("activate")
    p_act.add_argument("--commit", required=True)
    p_act.add_argument("--maintenance-approved", action="store_true")
    p_act.add_argument("--dry-run", action="store_true")

    p_rb = sub.add_parser("rollback-legacy")
    p_rb.add_argument("--maintenance-approved", action="store_true")
    p_rb.add_argument("--database", type=Path)

    args = parser.parse_args()
    if args.command == "preflight":
        rep = preflight(args.database, args.https_health)
        sys.exit(0 if rep["ok"] else 1)
    elif args.command == "prepare":
        prepare(args.artifact, args.commit, args.database, args.https_health, args.signing_pub, args.dry_run)
    elif args.command == "activate":
        activate(args.commit, args.maintenance_approved, args.dry_run)
    elif args.command == "rollback-legacy":
        require(args.maintenance_approved, "rollback-legacy requires --maintenance-approved")
        rollback_legacy(args.database)


if __name__ == "__main__":
    main()
