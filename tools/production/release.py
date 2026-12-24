"""Release packaging and safe extraction, using only the Python standard library."""
import argparse
import datetime
import gzip
import hashlib
import json
import re
import shutil
import tarfile
import zipfile
from pathlib import Path, PurePosixPath

MAX_BYTES = 8 * 1024**3
SERVER = "server/SmallArenaServer.x86_64"
DIRECTORY = "directory/room-directory"
DATA = "server/SmallArenaServer_Data/"
# Unity 6000.6 player output observed in release run 51590395163.
MONO = DATA + "MonoBleedingEdge/"
NATIVE = {SERVER, DIRECTORY, "server/UnityPlayer.so",
          *(MONO + "x86_64/" + name for name in
            ("libmonobdwgc-2.0.so", "libmono-native.so", "libMonoPosixHelper.so"))}
REQUIRED = NATIVE | {"server/build-report.json", DATA + "globalgamemanagers",
                     DATA + "level0", MONO + "etc/mono/config",
                     *(DATA + "Managed/" + name for name in
                       ("mscorlib.dll", "SmallArena.Networking.dll", "SmallArena.Server.dll", "Mirror.dll"))}


def require(condition, message):
    if not condition:
        raise ValueError(message)


def digest(path):
    with path.open("rb") as stream:
        return hashlib.file_digest(stream, "sha256").hexdigest()


def safe_name(name):
    parts = name.split("/")
    require(len(name) <= 512 and all(re.fullmatch(r"[A-Za-z0-9_ .()+@,\[\]-]+", p)
            and p not in (".", "..") for p in parts), "Unsafe archive path")
    require(not any(p.startswith(".") or re.search(
        r"(?i)(?:\.db(?:-wal|-shm)?|\.sqlite3?(?:-wal|-shm)?|\.pem|\.key|\.pfx|\.p12|\.env|\.secret|\.token)$", p)
        or p.lower() in {"credentials", "secrets", "id_rsa", "id_ed25519"} for p in parts),
        "Forbidden release content")
    return name


def elf(header, name):
    require(header[:6] == b"\x7fELF\x02\x01" and header[18:20] == b"\x3e\x00",
            f"Expected Linux x86-64 ELF: {name}")


def check_runtime(files):
    missing = sorted(REQUIRED - files.keys())
    require(not missing, "Incomplete Linux Server runtime: " + ", ".join(missing))


def report(data, commit, target, subtarget, *, full_commit=False):
    prefix = f"Incompatible Unity build report ({target}/{subtarget})"
    require(isinstance(data, dict), f"{prefix}: expected a JSON object")
    for field, expected in {"Target": target, "Subtarget": subtarget, "Result": "Succeeded",
                            "Errors": 0, "Backend": "Mono2x", "Configuration": "Release",
                            "UnityVersion": "6000.6.8f1"}.items():
        actual = data.get(field)
        require(type(actual) is type(expected) and actual == expected,
                f"{prefix}: {field} must be {expected}")
    for field in ("Bytes", "ProtocolVersion"):
        value = data.get(field)
        require(type(value) is int and value > 0, f"{prefix}: {field} must be a positive integer")
    actual = data.get("GitCommit")
    if full_commit:
        require(actual == commit, f"{prefix}: GitCommit must equal the full workflow commit")
    else:
        require(isinstance(actual, str) and re.fullmatch(r"[0-9a-f]{7,40}", actual)
                and commit.startswith(actual), f"{prefix}: GitCommit must match the workflow commit")
    return data["ProtocolVersion"]


def compatibility(root):
    def version(path, pattern):
        matches = re.findall(pattern, (root / path).read_text(encoding="utf-8-sig"))
        require(len(matches) == 1 and int(matches[0]) > 0, "Missing authoritative version")
        return int(matches[0])
    domain = "Assets/_Project/Scripts/Shared/"
    directory = version(domain + "Domain/AuthSessionCoordinator.cs",
                        r"class DirectoryProtocolRequest\s*\{\s*public int protocolVersion = (\d+)")
    owner = version(domain + "Protocol/RoomOwnerClaim.cs", r"const int ContractVersion = (\d+)")
    # Verify the Go allocation contract agrees with the client.
    backend = version("services/room-directory/internal/directory/allocation.go",
                      r"body.ProtocolVersion != 0 && body.ProtocolVersion != (\d+)")
    require(directory == backend, "Directory client/server protocol mismatch")
    return directory, owner


def pack(args):
    commit = args.commit
    require(re.fullmatch(r"[0-9a-f]{40}", commit), "Full commit required")
    require(args.ci_run.isdecimal(), "Invalid CI run")
    windows = args.windows / "SmallArena-Windows-x64.zip"
    require((args.windows / "source-commit.txt").read_text().strip() == commit,
            "Windows source commit mismatch")
    require((args.windows / "SHA256SUMS.txt").read_text().split()[0] == digest(windows),
            "Windows checksum mismatch")
    with zipfile.ZipFile(windows) as archive:
        require("SmallArena.exe" in archive.namelist(), "Missing Windows executable")
        win = json.loads(archive.read("build-report.json"))
    linux = json.loads((args.server / "build-report.json").read_text(encoding="utf-8-sig"))
    protocol = report(linux, commit, "StandaloneLinux64", "Server", full_commit=True)
    require(report(win, commit, "StandaloneWindows64", "Player") == protocol,
            "Incompatible Unity build reports: ProtocolVersion differs between Windows and Linux")
    files = {}
    for path in args.server.rglob("*"):
        require(not path.is_symlink(), "Unexpected server symlink")
        if path.is_file():
            files[safe_name("server/" + path.relative_to(args.server).as_posix())] = path
    files[DIRECTORY] = args.directory
    check_runtime(files)
    for name in sorted(NATIVE):
        with files[name].open("rb") as stream:
            elf(stream.read(20), name)
    migrations = {p.name: digest(p) for p in sorted(args.migrations.glob("*.sql"))}
    require(migrations, "No database migrations")
    directory_protocol, owner_claim = compatibility(Path(__file__).resolve().parents[2])
    manifest = dict(schema=1, release=commit, commit=commit, ci_run=args.ci_run,
                    built_at=linux["BuiltAtUtc"], unity=linux["UnityVersion"],
                    platforms=["windows-x64-mono", "linux-x64-server-mono", "linux-x64-go"],
                    components={"client": commit, "server": commit, "directory": commit},
                    protocol=protocol, directory_api="v1", directory_protocol=directory_protocol, owner_claim=owner_claim, migrations=migrations,
                    windows_sha256=digest(windows),
                    files={n: {"sha256": digest(p), "size": p.stat().st_size}
                           for n, p in sorted(files.items())})
    args.out.mkdir(parents=True, exist_ok=True)
    bundle = args.out / "deployment.tar.gz"
    with bundle.open("wb") as raw, gzip.GzipFile(filename="", mode="wb", fileobj=raw, mtime=0) as gz, tarfile.open(fileobj=gz, mode="w") as tar:
        import io
        payload = json.dumps(manifest, sort_keys=True, indent=2).encode()
        info = tarfile.TarInfo("manifest.json")
        info.size = len(payload)
        tar.addfile(info, io.BytesIO(payload))
        for name, path in sorted(files.items()):
            info = tarfile.TarInfo(name)
            info.size = path.stat().st_size
            info.mode = 0o755 if name in (SERVER, DIRECTORY) or path.suffix == ".so" or path.stat().st_mode & 0o111 else 0o644
            with path.open("rb") as stream:
                tar.addfile(info, stream)
    (args.out / "manifest.json").write_bytes(payload)
    shutil.copyfile(windows, args.out / windows.name)
    (args.out / "SHA256SUMS.txt").write_text(
        "".join(f"{digest(p)}  {p.name}\n" for p in [bundle, args.out / windows.name, args.out / "manifest.json"]), encoding="ascii")
    verify(bundle, digest(bundle), commit)


def verify(bundle, checksum, commit, destination=None):
    require(re.fullmatch(r"[0-9a-f]{64}", checksum) and digest(bundle) == checksum,
            "Bundle checksum mismatch")
    require(re.fullmatch(r"[0-9a-f]{40}", commit), "Invalid commit")
    with tarfile.open(bundle, "r:gz") as tar:
        members = {}
        total = 0
        for member in tar:
            name = safe_name(member.name)
            require(member.type in (tarfile.REGTYPE, tarfile.AREGTYPE) and name not in members and len(members) < 20000,
                    "Unexpected archive member")
            require(name == "manifest.json" or name.startswith("server/") or name == DIRECTORY,
                    "Unexpected release path")
            total += member.size
            require(total <= MAX_BYTES, "Archive too large")
            members[name] = member
        require("manifest.json" in members and members["manifest.json"].size < 4*1024**2,
                "Missing/oversized manifest")
        manifest = json.load(tar.extractfile(members["manifest.json"]))
        require(manifest["schema"] == 1 and manifest["commit"] == commit
                and manifest["release"] == commit and manifest["unity"] == "6000.6.8f1"
                and manifest["directory_api"] == "v1" and isinstance(manifest["protocol"], int)
                and manifest["protocol"] > 0 and manifest["migrations"], "Invalid manifest")
        require(manifest["components"] == {key: commit for key in ("client", "server", "directory")}
                and manifest["platforms"] == ["windows-x64-mono", "linux-x64-server-mono", "linux-x64-go"]
                and manifest["ci_run"].isdecimal()
                and re.fullmatch(r"[0-9a-f]{64}", manifest["windows_sha256"])
                and type(manifest["directory_protocol"]) is int and manifest["directory_protocol"] > 0
                and type(manifest["owner_claim"]) is int and manifest["owner_claim"] > 0
                and all(re.fullmatch(r"[0-9]+_[A-Za-z0-9_]+\.sql", name)
                        and re.fullmatch(r"[0-9a-f]{64}", value)
                        for name, value in manifest["migrations"].items()), "Invalid compatibility metadata")
        require(datetime.datetime.fromisoformat(manifest["built_at"].replace("Z", "+00:00")).tzinfo is not None,
                "Missing build timestamp timezone")
        files = manifest["files"]
        check_runtime(members)
        require(set(files) == set(members) - {"manifest.json"}, "Manifest/archive file list mismatch")
        for name, meta in files.items():
            member = members[name]
            require(member.size == meta["size"] and (member.size > 0 or name not in REQUIRED), f"File size mismatch: {name}")
            with tar.extractfile(member) as stream:
                require(hashlib.file_digest(stream, "sha256").hexdigest() == meta["sha256"],
                        f"File checksum mismatch: {name}")
            if name in NATIVE:
                with tar.extractfile(member) as stream:
                    elf(stream.read(20), name)
                require(member.mode & 0o111, f"Missing executable mode: {name}")
        data = json.load(tar.extractfile(members["server/build-report.json"]))
        require(report(data, commit, "StandaloneLinux64", "Server") == manifest["protocol"],
                "Server protocol mismatch")
        if destination:
            destination.mkdir(mode=0o700)
            for name, member in members.items():
                path = destination.joinpath(*PurePosixPath(name).parts)
                path.parent.mkdir(parents=True, exist_ok=True)
                with tar.extractfile(member) as source, path.open("xb") as output:
                    shutil.copyfileobj(source, output)
                path.chmod(0o755 if member.mode & 0o111 else 0o644)
    return manifest


def verify_artifact(root, commit):
    names = {"deployment.tar.gz", "SmallArena-Windows-x64.zip", "manifest.json", "admission-probe"}
    paths = list(root.iterdir())
    require({path.name for path in paths} == names | {"SHA256SUMS.txt"}
            and all(path.is_file() and not path.is_symlink() for path in paths),
            "Unexpected or missing release artifact files")
    checksums = {}
    for line in (root / "SHA256SUMS.txt").read_text(encoding="ascii").splitlines():
        match = re.fullmatch(r"([0-9a-f]{64})  ([A-Za-z0-9_.-]+)", line)
        require(match is not None, "Malformed artifact checksum entry")
        checksum, name = match.groups()
        require(name in names and name not in checksums, f"Unexpected or duplicate checksum: {name}")
        require(digest(root / name) == checksum, f"Artifact checksum mismatch: {name}")
        checksums[name] = checksum
    require(checksums.keys() == names, "Incomplete artifact checksum inventory")
    with (root / "admission-probe").open("rb") as stream:
        elf(stream.read(20), "admission-probe")
    manifest = verify(root / "deployment.tar.gz", checksums["deployment.tar.gz"], commit)
    require(json.loads((root / "manifest.json").read_text()) == manifest, "External manifest mismatch")
    require(checksums["SmallArena-Windows-x64.zip"] == manifest["windows_sha256"], "Windows release mismatch")
    return manifest


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    commands = parser.add_subparsers(dest="command", required=True)
    p = commands.add_parser("pack")
    for key in ("commit", "ci-run"):
        p.add_argument("--" + key, required=True)
    for key in ("windows", "server", "directory", "migrations", "out"):
        p.add_argument("--" + key, required=True, type=Path)
    p = commands.add_parser("verify")
    p.add_argument("--bundle", required=True, type=Path)
    p.add_argument("--sha256", required=True)
    p.add_argument("--commit", required=True)
    p.add_argument("--manifest", type=Path)
    p.add_argument("--windows", type=Path)
    p = commands.add_parser("verify-artifact")
    p.add_argument("--dir", type=Path, required=True)
    p.add_argument("--commit", required=True)
    args = parser.parse_args()
    if args.command == "pack":
        pack(args)
    elif args.command == "verify-artifact":
        verify_artifact(args.dir, args.commit)
        print("Release artifact verified")
    else:
        manifest = verify(args.bundle, args.sha256, args.commit)
        if args.manifest:
            require(json.loads(args.manifest.read_text()) == manifest, "External manifest mismatch")
        if args.windows:
            require(digest(args.windows) == manifest["windows_sha256"], "Windows release mismatch")
        print("Release verified")
