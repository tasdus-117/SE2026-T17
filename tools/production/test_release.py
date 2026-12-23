import argparse
import json
import tempfile
import unittest
import zipfile
from pathlib import Path

import release

COMMIT = "a" * 40
ELF = b"\x7fELF\x02\x01" + bytes(12) + b"\x3e\x00"


class ReleaseTests(unittest.TestCase):
    def test_roundtrip_and_rejection(self):
        with tempfile.TemporaryDirectory() as root:
            root = Path(root)
            server = root / "server"
            windows = root / "windows"
            windows.mkdir()
            server.mkdir()
            report = dict(Target="StandaloneWindows64", Subtarget="Player", Result="Succeeded",
                          Errors=0, Backend="Mono2x", Configuration="Release", Bytes=100,
                          UnityVersion="6000.6.8f1", GitCommit=COMMIT[:7],
                          ProtocolVersion=13, BuiltAtUtc="2026-12-23T00:00:00Z")
            archive = windows / "SmallArena-Windows-x64.zip"
            with zipfile.ZipFile(archive, "w") as z:
                z.writestr("SmallArena.exe", b"client")
                z.writestr("build-report.json", json.dumps(report))
            (windows / "source-commit.txt").write_text(COMMIT)
            (windows / "SHA256SUMS.txt").write_text(release.digest(archive))
            report.update(Target="StandaloneLinux64", Subtarget="Server")
            for name in release.REQUIRED - {release.DIRECTORY}:
                path = root / name
                path.parent.mkdir(exist_ok=True, parents=True)
                path.write_bytes(ELF if name == release.SERVER else
                                 json.dumps(report).encode() if name.endswith(".json") else b"x")
            mono = server / "MonoBleedingEdge"
            mono.mkdir()
            (mono / "runtime.so").write_bytes(b"runtime")
            directory = root / "go"
            directory.write_bytes(ELF)
            migrations = root / "migrations"
            migrations.mkdir()
            (migrations / "001_init.sql").write_text("SELECT 1;")
            out = root / "out"
            args = argparse.Namespace(commit=COMMIT, ci_run="123", windows=windows,
                                      server=server, directory=directory, migrations=migrations, out=out)
            release.pack(args)
            bundle = out / "deployment.tar.gz"
            checksum = release.digest(bundle)
            release.pack(args)
            self.assertEqual(checksum, release.digest(bundle))
            manifest = release.verify(bundle, checksum, COMMIT, root / "extracted")
            self.assertEqual(manifest["protocol"], 13)
            self.assertEqual((root / "extracted" / release.SERVER).read_bytes(), ELF)
            with self.assertRaises(ValueError):
                release.verify(bundle, "b" * 64, COMMIT)
            with self.assertRaises(ValueError):
                release.verify(bundle, checksum, "b" * 40)
            report["ProtocolVersion"] = 14
            (server / "build-report.json").write_text(json.dumps(report))
            with self.assertRaises(ValueError):
                release.pack(args)

    def test_provenance_rejects_wrong_branch_and_missing_gate(self):
        import os
        from unittest.mock import patch
        import provenance
        run = dict(path=".github/workflows/unity-ci.yml", event="push", head_branch="main",
                   head_repository={"full_name": "example/repo"}, conclusion="success", head_sha=COMMIT)
        with patch.dict(os.environ, {"GITHUB_REPOSITORY": "example/repo"}):
            with patch.object(provenance.subprocess, "check_output", side_effect=[
                json.dumps(run).encode(), json.dumps({"jobs": []}).encode()
            ]):
                with self.assertRaises(ValueError):
                    provenance.check("123", "unity-ci.yml", "push", COMMIT)
            run["head_branch"] = "feature"
            with patch.object(provenance.subprocess, "check_output", return_value=json.dumps(run).encode()):
                with self.assertRaises(ValueError):
                    provenance.check("123", "unity-ci.yml", "push", COMMIT)

    def test_expired_and_ambiguous_artifacts(self):
        import os
        from unittest.mock import patch
        import provenance
        run = dict(path=".github/workflows/production-release.yml", event="workflow_dispatch", head_branch="main",
                   head_repository={"full_name": "example/repo"}, conclusion="success", head_sha=COMMIT)
        artifact = dict(name="production-release-"+COMMIT, expired=False, size_in_bytes=12)
        with patch.dict(os.environ, {"GITHUB_REPOSITORY": "example/repo"}):
            for candidates in ([], [dict(artifact, expired=True)], [artifact, artifact], [artifact]):
                with patch.object(provenance.subprocess, "check_output", side_effect=[json.dumps(run).encode(), json.dumps({"artifacts": candidates}).encode()]), patch.object(provenance.subprocess, "run"):
                    if candidates == [artifact]:
                        self.assertEqual(provenance.check("123", "production-release.yml", "workflow_dispatch"), COMMIT)
                    else:
                        with self.assertRaises(ValueError):
                            provenance.check("123", "production-release.yml", "workflow_dispatch")

    def test_rerun_rejects_prior_attempt_artifact(self):
        import os
        from unittest.mock import patch
        import provenance
        run = dict(path=".github/workflows/production-release.yml", event="workflow_dispatch", head_branch="main",
                   head_repository={"full_name": "example/repo"}, conclusion="success", head_sha=COMMIT,
                   run_attempt=2, run_started_at="2026-12-23T10:00:00Z")
        artifact = dict(name="production-release-"+COMMIT, expired=False, size_in_bytes=12, created_at="2026-12-23T09:00:00Z")
        with patch.dict(os.environ, {"GITHUB_REPOSITORY": "example/repo"}), patch.object(provenance.subprocess, "check_output", side_effect=[json.dumps(run).encode(), json.dumps({"artifacts": [artifact]}).encode()]):
            with self.assertRaises(ValueError):
                provenance.check("123", "production-release.yml", "workflow_dispatch")

    def test_authoritative_protocol_bump(self):
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp)
            for name, content in (
                ("Assets/_Project/Scripts/Shared/Domain/AuthSessionCoordinator.cs", "class DirectoryProtocolRequest { public int protocolVersion = 6; }"),
                ("Assets/_Project/Scripts/Shared/Protocol/RoomOwnerClaim.cs", "const int ContractVersion = 3;"),
                ("services/room-directory/internal/directory/allocation.go", "body.ProtocolVersion != 0 && body.ProtocolVersion != 6")):
                path = root / name
                path.parent.mkdir(parents=True, exist_ok=True)
                path.write_text(content)
            self.assertEqual(release.compatibility(root), (6, 3))
            path.write_text("body.ProtocolVersion != 0 && body.ProtocolVersion != 5")
            with self.assertRaises(ValueError):
                release.compatibility(root)

    def test_unsafe_archive_paths_and_links(self):
        import tarfile
        with tempfile.TemporaryDirectory() as root:
            bundle = Path(root) / "bad.tar.gz"
            for name, kind in (("../escape", tarfile.REGTYPE), ("/absolute", tarfile.REGTYPE),
                               ("server/private.db", tarfile.REGTYPE),
                               ("server/link", tarfile.SYMTYPE), ("server/a\\b", tarfile.REGTYPE)):
                with self.subTest(name=name):
                    with tarfile.open(bundle, "w:gz") as tar:
                        info = tarfile.TarInfo(name)
                        info.type = kind
                        info.linkname = "/etc/passwd"
                        tar.addfile(info)
                    with self.assertRaises(ValueError):
                        release.verify(bundle, release.digest(bundle), COMMIT)


if __name__ == "__main__":
    unittest.main()
