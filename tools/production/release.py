"""Release packaging and safe extraction, using only the Python standard library."""
import argparse
import datetime
import gzip
import hashlib
import ipaddress
import json
import os
import re
import shutil
import stat
import tarfile
import urllib.parse
import zipfile
from pathlib import Path, PurePosixPath

MAX_BYTES = 8 * 1024**3
CLIENT_DIRECTORY_CONFIG = "SmallArena_Data/StreamingAssets/ClientDirectory.json"
CLIENT_DIRECTORY_MAX_BYTES = 4096
PRODUCTION_DIRECTORY_URL = "https://smallarena17.eastasia.cloudapp.azure.com"
WINDOWS_ZIP_MAX_ENTRIES = 20000
WINDOWS_ZIP_MAX_ENTRY_BYTES = 2 * 1024**3
WINDOWS_ZIP_MAX_TOTAL_BYTES = 4 * 1024**3
WINDOWS_RESERVED_NAMES = frozenset(
    {"con", "prn", "aux", "nul"}
    | {f"com{i}" for i in range(1, 10)}
    | {f"lpt{i}" for i in range(1, 10)}
)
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


def validate_production_directory_url(raw):
    require(isinstance(raw, str) and raw != "" and raw == raw.strip(),
            "Missing or whitespace-padded production client directory URL")
    require(not any(ord(ch) < 32 or ord(ch) == 127 or ch.isspace() or ch == "\\" for ch in raw),
            "Invalid characters in production client directory URL")
    parsed = urllib.parse.urlsplit(raw)
    require(parsed.scheme == "https",
            "Production client directory URL must use HTTPS")
    require(bool(parsed.netloc) and "@" not in parsed.netloc
            and parsed.username is None and parsed.password is None
            and parsed.query == "" and parsed.fragment == ""
            and parsed.path in ("", "/"),
            "Production client directory URL must be an HTTPS origin without credentials, path, query or fragment")
    try:
        parsed_port = parsed.port
    except ValueError as exc:
        raise ValueError("Invalid port in production client directory URL") from exc
    netloc = parsed.netloc
    port_str = None
    if netloc.startswith("["):
        match = re.fullmatch(r"\[([0-9A-Fa-f:.]+)\](?::(.*))?", netloc)
        require(match is not None, "Malformed IPv6 authority in production client directory URL")
        host_raw, port_str = match.group(1), match.group(2)
        try:
            addr = ipaddress.IPv6Address(host_raw)
        except ValueError as exc:
            raise ValueError("Malformed IPv6 address in production client directory URL") from exc
        mapped = addr.ipv4_mapped
        require(not (addr.is_loopback or addr.is_unspecified
                     or (mapped is not None and (mapped.is_loopback or mapped.is_unspecified))),
                "Production client directory URL cannot target loopback or unspecified IPv6")
        canonical_host = f"[{addr.compressed}]"
    else:
        require("[" not in netloc and "]" not in netloc,
                "Malformed authority brackets in production client directory URL")
        require(netloc.count(":") <= 1, "Ambiguous authority syntax in production client directory URL")
        if ":" in netloc:
            host_raw, port_str = netloc.split(":", 1)
        else:
            host_raw = netloc
        require(bool(host_raw), "Missing hostname in production client directory URL")
        try:
            addr = ipaddress.IPv4Address(host_raw)
        except ValueError:
            addr = None
        if addr is not None:
            require(not (addr.is_loopback or addr.is_unspecified),
                    "Production client directory URL cannot target loopback or unspecified IP")
            canonical_host = str(addr)
        else:
            host_lower = host_raw.lower()
            stripped = host_lower.rstrip(".")
            require(stripped != "localhost" and not stripped.endswith(".localhost"),
                    "Production client directory URL cannot target localhost")
            require(not host_lower.endswith(".") and len(host_lower) <= 253 and "." in host_lower,
                    "Malformed production hostname")
            labels = host_lower.split(".")
            require(all(re.fullmatch(r"[a-z0-9](?:[a-z0-9-]{0,61}[a-z0-9])?", label) for label in labels)
                    and not labels[-1].isdigit(),
                    "Malformed hostname label in production client directory URL")
            canonical_host = host_lower
    port = None
    if port_str is not None:
        require(re.fullmatch(r"[1-9][0-9]{0,4}", port_str) is not None,
                "Invalid port in production client directory URL")
        port = int(port_str)
        require(1 <= port <= 65535 and parsed_port == port,
                "Port out of range in production client directory URL")
    else:
        require(parsed_port is None, "Unexpected port in production client directory URL")
    if port is None or port == 443:
        return f"https://{canonical_host}"
    return f"https://{canonical_host}:{port}"


def _validate_windows_zip_inventory(archive, *, expect_client_config):
    infos = archive.infolist()
    require(0 < len(infos) <= WINDOWS_ZIP_MAX_ENTRIES, "Empty or oversized Windows archive entry count")
    seen_files = set()
    seen_dirs = set()
    implicit_dirs = set()
    cfg_entries = []
    total_bytes = 0
    for info in infos:
        name = info.filename
        raw_name = getattr(info, "orig_filename", name)
        require(isinstance(name, str) and 0 < len(name) <= 512, "Invalid Windows zip entry name length")
        require(not any(ord(ch) < 32 or ord(ch) == 127 for ch in raw_name), f"Control character in Windows zip path: {raw_name}")
        require("\\" not in raw_name and "\\" not in name and not name.startswith("/") and ":" not in raw_name,
                f"Unsafe Windows zip path: {raw_name}")
        is_dir = name.endswith("/")
        trimmed = name[:-1] if is_dir else name
        require(trimmed != "" and "//" not in trimmed, f"Invalid empty component in Windows zip path: {name}")
        parts = trimmed.split("/")
        for part in parts:
            require(part not in (".", ".."), f"Unsafe Windows zip traversal: {name}")
            require(not part.endswith(".") and not part.endswith(" "),
                    f"Trailing dot or space in Windows zip path: {name}")
            stem = part.split(".", 1)[0].lower()
            require(stem not in WINDOWS_RESERVED_NAMES,
                    f"Windows reserved device name in zip path: {name}")
        unix_mode = info.external_attr >> 16
        file_type = stat.S_IFMT(unix_mode)
        if file_type != 0:
            if is_dir:
                require(file_type == stat.S_IFDIR, f"Invalid directory mode in Windows zip: {name}")
            else:
                require(file_type == stat.S_IFREG, f"Unsupported special file or symlink in Windows zip: {name}")
        key = trimmed.lower()
        if is_dir:
            require(key not in seen_dirs and key not in seen_files,
                    f"Duplicate or colliding Windows zip directory: {name}")
            seen_dirs.add(key)
        else:
            require(key not in seen_files and key not in seen_dirs and key not in implicit_dirs,
                    f"Duplicate or colliding Windows zip file: {name}")
            seen_files.add(key)
        for idx in range(1, len(parts)):
            anc = "/".join(parts[:idx]).lower()
            require(anc not in seen_files, f"Windows zip file/directory collision: {name}")
            implicit_dirs.add(anc)
        require(0 <= info.file_size <= WINDOWS_ZIP_MAX_ENTRY_BYTES,
                f"Windows zip entry exceeds size limit: {name}")
        if is_dir:
            require(info.file_size == 0, f"Non-empty Windows zip directory entry: {name}")
        total_bytes += info.file_size
        require(total_bytes <= WINDOWS_ZIP_MAX_TOTAL_BYTES, "Windows zip aggregate uncompressed size exceeds limit")
        if key == CLIENT_DIRECTORY_CONFIG.lower():
            cfg_entries.append((info, is_dir))
    if expect_client_config:
        require(len(cfg_entries) == 1 and not cfg_entries[0][1]
                and cfg_entries[0][0].filename == CLIENT_DIRECTORY_CONFIG,
                f"Expected exactly one canonical {CLIENT_DIRECTORY_CONFIG} file entry")
        return infos, cfg_entries[0][0]
    require(not cfg_entries,
            f"Source CI Windows artifact must not pre-bundle {CLIENT_DIRECTORY_CONFIG}")
    for anc in ("smallarena_data", "smallarena_data/streamingassets"):
        require(anc not in seen_files, f"Source CI Windows artifact has file colliding with {anc}")
    return infos, None


def _package_windows_client(source_zip, dest_zip, directory_url):
    url = validate_production_directory_url(directory_url)
    payload = (json.dumps({"directoryUrl": url}, sort_keys=True, indent=2) + "\n").encode("utf-8")
    require(len(payload) <= CLIENT_DIRECTORY_MAX_BYTES, "Oversized packaged client config payload")
    tmp_zip = dest_zip.with_name(dest_zip.name + ".tmp")
    try:
        with zipfile.ZipFile(source_zip, "r") as src:
            infos, _ = _validate_windows_zip_inventory(src, expect_client_config=False)
            total_written = 0
            with zipfile.ZipFile(tmp_zip, "w", compression=zipfile.ZIP_DEFLATED) as dst:
                for info in infos:
                    copy_info = zipfile.ZipInfo(filename=info.filename, date_time=info.date_time)
                    copy_info.compress_type = info.compress_type
                    copy_info.external_attr = info.external_attr
                    if info.filename.endswith("/"):
                        dst.writestr(copy_info, b"")
                        continue
                    entry_written = 0
                    with src.open(info, "r") as reader, dst.open(copy_info, "w") as writer:
                        while True:
                            chunk = reader.read(65536)
                            if not chunk:
                                break
                            entry_written += len(chunk)
                            total_written += len(chunk)
                            require(entry_written <= WINDOWS_ZIP_MAX_ENTRY_BYTES,
                                    f"Streamed entry exceeds size limit: {info.filename}")
                            require(total_written <= WINDOWS_ZIP_MAX_TOTAL_BYTES,
                                    "Streamed Windows zip aggregate size exceeds limit")
                            writer.write(chunk)
                    require(entry_written == info.file_size,
                            f"Windows zip entry size mismatch: {info.filename}")
                total_written += len(payload)
                require(total_written <= WINDOWS_ZIP_MAX_TOTAL_BYTES,
                        "Windows zip aggregate size exceeds limit after config injection")
                cfg_info = zipfile.ZipInfo(filename=CLIENT_DIRECTORY_CONFIG, date_time=(2026, 1, 1, 0, 0, 0))
                cfg_info.compress_type = zipfile.ZIP_DEFLATED
                cfg_info.external_attr = 0o644 << 16
                dst.writestr(cfg_info, payload)
        os.replace(tmp_zip, dest_zip)
    except Exception:
        tmp_zip.unlink(missing_ok=True)
        raise


def _parse_json_no_duplicate_keys(raw_text):
    def _hook(pairs):
        obj = {}
        for key, value in pairs:
            require(key not in obj, f"Duplicate JSON key in packaged client config: {key}")
            obj[key] = value
        return obj
    return json.loads(raw_text, object_pairs_hook=_hook)


def verify_windows_client_config(windows_zip, expected_url):
    expected = validate_production_directory_url(expected_url)
    with zipfile.ZipFile(windows_zip, "r") as archive:
        infos, cfg_info = _validate_windows_zip_inventory(archive, expect_client_config=True)
        require(any(info.filename == "SmallArena.exe" for info in infos), "Missing Windows executable")
        require(0 < cfg_info.file_size <= CLIENT_DIRECTORY_MAX_BYTES,
                "Empty or oversized packaged client config metadata")
        with archive.open(cfg_info, "r") as stream:
            raw = stream.read(CLIENT_DIRECTORY_MAX_BYTES + 1)
        require(0 < len(raw) <= CLIENT_DIRECTORY_MAX_BYTES, "Empty or oversized packaged client config")
        try:
            text = raw.decode("utf-8")
            data = _parse_json_no_duplicate_keys(text)
        except (UnicodeDecodeError, json.JSONDecodeError) as exc:
            raise ValueError("Invalid JSON in packaged client config") from exc
        require(isinstance(data, dict) and set(data.keys()) == {"directoryUrl"},
                "Packaged client config must contain only directoryUrl")
        raw_url = data["directoryUrl"]
        require(isinstance(raw_url, str), "Packaged client directoryUrl must be a string")
        actual = validate_production_directory_url(raw_url)
        require(actual == expected and raw_url == expected, "Packaged client directory URL mismatch")
    return expected


def pack(args):
    commit = args.commit
    require(re.fullmatch(r"[0-9a-f]{40}", commit), "Full commit required")
    require(args.ci_run.isdecimal(), "Invalid CI run")
    client_url = validate_production_directory_url(args.client_directory_url)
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
    args.out.mkdir(parents=True, exist_ok=True)
    out_windows = args.out / windows.name
    _package_windows_client(windows, out_windows, client_url)
    verify_windows_client_config(out_windows, client_url)
    manifest = dict(schema=1, release=commit, commit=commit, ci_run=args.ci_run,
                    built_at=linux["BuiltAtUtc"], unity=linux["UnityVersion"],
                    platforms=["windows-x64-mono", "linux-x64-server-mono", "linux-x64-go"],
                    components={"client": commit, "server": commit, "directory": commit},
                    protocol=protocol, directory_api="v1", directory_protocol=directory_protocol, owner_claim=owner_claim, migrations=migrations,
                    client_directory_url=client_url,
                    windows_sha256=digest(out_windows),
                    files={n: {"sha256": digest(p), "size": p.stat().st_size}
                           for n, p in sorted(files.items())})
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
    (args.out / "SHA256SUMS.txt").write_text(
        "".join(f"{digest(p)}  {p.name}\n" for p in [bundle, out_windows, args.out / "manifest.json"]), encoding="ascii")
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
        if "client_directory_url" in manifest:
            validate_production_directory_url(manifest["client_directory_url"])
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


def verify_artifact(root, commit, *, allow_legacy_without_client_config=False):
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
    if "client_directory_url" in manifest:
        verify_windows_client_config(root / "SmallArena-Windows-x64.zip", manifest["client_directory_url"])
    else:
        require(allow_legacy_without_client_config,
                "Missing client_directory_url in release manifest (pass --allow-legacy-no-client-config only for pre-HF04 releases)")
    return manifest


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    commands = parser.add_subparsers(dest="command", required=True)
    p = commands.add_parser("pack")
    for key in ("commit", "ci-run", "client-directory-url"):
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
    p.add_argument("--allow-legacy-no-client-config", action="store_true")
    args = parser.parse_args()
    if args.command == "pack":
        pack(args)
    elif args.command == "verify-artifact":
        verify_artifact(args.dir, args.commit,
                        allow_legacy_without_client_config=args.allow_legacy_no_client_config)
        print("Release artifact verified")
    else:
        manifest = verify(args.bundle, args.sha256, args.commit)
        if args.manifest:
            require(json.loads(args.manifest.read_text()) == manifest, "External manifest mismatch")
        if args.windows:
            require(digest(args.windows) == manifest["windows_sha256"], "Windows release mismatch")
        print("Release verified")
