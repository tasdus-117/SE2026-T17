import argparse
import json
import os
import subprocess
import tempfile
import unittest
import zipfile
from pathlib import Path
from unittest.mock import patch

import provenance
import release

COMMIT = "a" * 40
ELF = b"\x7fELF\x02\x01" + bytes(12) + b"\x3e\x00"


class ReleaseTests(unittest.TestCase):
    def test_resolve_latest_exact_main_sha_and_pin_artifact_attempt(self):
        run = dict(path=".github/workflows/unity-ci.yml", event="push", head_branch="main",
                   head_repository={"full_name": "example/repo"}, conclusion="success",
                   head_sha=COMMIT, workflow_id=42, run_attempt=2, run_started_at="2026-12-24T12:00:00Z")
        jobs = {"jobs": [{"name": name, "conclusion": "success"} for name in (
            "Git diff", "Go auth and room directory", "Static quality (ubuntu-24.04)",
            "Static quality (windows-2022)", "Unity EditMode, Static Gates and Windows Build",
            "Unity PlayMode (Shard 1/2)", "Unity PlayMode (Shard 2/2)", "CI Quality Gate")]}
        artifact = dict(id=12, name="windows-standalone-" + COMMIT, expired=False,
                        size_in_bytes=100, created_at="2026-12-24T12:05:00Z")
        pages = [{"workflow_runs": [dict(id=8, head_sha=COMMIT, created_at="2026-12-24T10:00:00Z")]},
                 {"workflow_runs": [dict(id=9, head_sha=COMMIT, created_at="2026-12-24T10:00:00Z"),
                                    dict(id=11, head_sha="b" * 40, created_at="2026-12-24T11:00:00Z")]}]
        with patch.dict(os.environ, {"GITHUB_REPOSITORY": "example/repo"}), patch.object(provenance.subprocess, "run"):
            with patch.object(provenance, "api", side_effect=[{"id": 42}, pages, run, jobs,
                                                              {"artifacts": [artifact]}, run]) as api:
                self.assertEqual(provenance.resolve(COMMIT),
                                 dict(run_id=9, attempt=2, artifact_id=12, commit=COMMIT))
                self.assertTrue(api.call_args_list[3].args[0].endswith("/runs/9/attempts/2/jobs?per_page=100"))
            with patch.object(provenance, "api", side_effect=[{"id": 42}, pages, run, jobs,
                                                              {"artifacts": [dict(artifact, expired=True)]},
                                                              run, jobs, {"artifacts": [artifact]}, run]):
                self.assertEqual(provenance.resolve(COMMIT)["run_id"], 8)
            with patch.object(provenance, "api", side_effect=[{"id": 42}, [{"workflow_runs": []}]]):
                with self.assertRaisesRegex(ValueError, "No successful Unity CI main push"):
                    provenance.resolve(COMMIT)
            with patch.object(provenance, "api", side_effect=[{"id": 42}, dict(run, workflow_id=43)]):
                with self.assertRaisesRegex(ValueError, "trusted"):
                    provenance.resolve(COMMIT, "9")
            with patch.object(provenance, "api", side_effect=[{"id": 42}, run, jobs,
                                                              {"artifacts": [artifact]}, dict(run, run_attempt=3)]):
                with self.assertRaisesRegex(ValueError, "changed attempts"):
                    provenance.resolve(COMMIT, "9")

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
            report.update(Target="StandaloneLinux64", Subtarget="Server", GitCommit=COMMIT)
            # Relative CopyFiles paths observed in production release 51590395163.
            for name in (
                "SmallArenaServer.x86_64", "UnityPlayer.so", "build-report.json",
                "SmallArenaServer_Data/globalgamemanagers", "SmallArenaServer_Data/level0",
                "SmallArenaServer_Data/MonoBleedingEdge/x86_64/libmonobdwgc-2.0.so",
                "SmallArenaServer_Data/MonoBleedingEdge/x86_64/libmono-native.so",
                "SmallArenaServer_Data/MonoBleedingEdge/x86_64/libMonoPosixHelper.so",
                "SmallArenaServer_Data/MonoBleedingEdge/etc/mono/config",
                "SmallArenaServer_Data/Managed/mscorlib.dll",
                "SmallArenaServer_Data/Managed/SmallArena.Networking.dll",
                "SmallArenaServer_Data/Managed/SmallArena.Server.dll",
                "SmallArenaServer_Data/Managed/Mirror.dll",
            ):
                path = server / name
                path.parent.mkdir(exist_ok=True, parents=True)
                path.write_bytes(ELF if name.endswith((".so", ".x86_64")) else
                                 json.dumps(report).encode() if name.endswith(".json") else b"x")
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
            if os.name == "posix":
                for name in (release.SERVER, release.DIRECTORY, "server/UnityPlayer.so"):
                    self.assertEqual((root / "extracted" / name).stat().st_mode & 0o777, 0o755)
            self.assertEqual(json.loads((out / "manifest.json").read_text()), manifest)
            for checksum_line in (out / "SHA256SUMS.txt").read_text().splitlines():
                expected, name = checksum_line.split()
                self.assertEqual(release.digest(out / name), expected)
            sums = out / "SHA256SUMS.txt"
            original = sums.read_text()
            probe = out / "admission-probe"
            probe.write_bytes(ELF)
            with self.assertRaisesRegex(ValueError, "Incomplete artifact checksum"):
                release.verify_artifact(out, COMMIT)
            sums.write_text(original + f"{release.digest(probe)}  admission-probe\n")
            self.assertEqual(release.verify_artifact(out, COMMIT), manifest)
            probe.write_bytes(b"tampered")
            with self.assertRaisesRegex(ValueError, "checksum mismatch: admission-probe"):
                release.verify_artifact(out, COMMIT)
            with self.assertRaises(ValueError):
                release.verify(bundle, "b" * 64, COMMIT)
            with self.assertRaises(ValueError):
                release.verify(bundle, checksum, "b" * 40)
            mono = server / "SmallArenaServer_Data/MonoBleedingEdge/x86_64/libmonobdwgc-2.0.so"
            mono.unlink()
            with self.assertRaisesRegex(ValueError, "libmonobdwgc"):
                release.pack(args)
            mono.write_bytes(b"not ELF")
            with self.assertRaisesRegex(ValueError, "ELF: .*libmonobdwgc"):
                release.pack(args)
            mono.write_bytes(ELF)
            for field, value in (("GitCommit", None), ("GitCommit", "unknown"), ("GitCommit", ""),
                                 ("GitCommit", COMMIT[:7]), ("GitCommit", "b" * 40),
                                 ("Backend", "IL2CPP"), ("Bytes", "100"),
                                 ("ProtocolVersion", 0), ("ProtocolVersion", 14)):
                with self.subTest(field=field, value=value), self.assertRaisesRegex(ValueError, field):
                    (server / "build-report.json").write_text(json.dumps({**report, field: value}))
                    release.pack(args)

    @unittest.skipUnless(os.name == "posix", "GameCI Linux ownership fixture")
    def test_release_build_commit_bypasses_ownership_only_for_workflow_workspace(self):
        script = Path(__file__).resolve().with_name("read-build-commit.sh")
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp).resolve()
            git = ["git", "-C", str(root)]
            env = dict(os.environ, GIT_CONFIG_NOSYSTEM="1", GIT_CONFIG_GLOBAL=os.devnull)
            subprocess.run(git + ["init", "-q"], check=True, env=env)
            subprocess.run(git + ["-c", "user.name=Fixture", "-c", "user.email=test@example.invalid",
                                  "commit", "--allow-empty", "-qm", "fixture"], check=True, env=env)
            commit = subprocess.check_output(git + ["rev-parse", "HEAD"], text=True, env=env).strip()
            env.update(GITHUB_WORKSPACE=str(root), GITHUB_SHA=commit, GIT_TEST_ASSUME_DIFFERENT_OWNER="1")
            failure = subprocess.run(git + ["rev-parse", "HEAD"], text=True, capture_output=True, env=env)
            self.assertNotEqual(failure.returncode, 0)
            self.assertIn("dubious ownership", failure.stderr)
            cmd = ["sh", str(script)]
            self.assertEqual(subprocess.check_output(cmd, cwd=root, text=True, env=env).strip(), commit)
            for overrides, message in (({"GITHUB_SHA": ""}, "full lowercase GITHUB_SHA"),
                                       ({"GITHUB_SHA": commit[:7]}, "full lowercase GITHUB_SHA"),
                                       ({"GITHUB_SHA": COMMIT}, "HEAD mismatch"),
                                       ({"GITHUB_WORKSPACE": str(root / "other")}, "checked-out GITHUB_WORKSPACE")):
                with self.subTest(overrides=overrides):
                    result = subprocess.run(cmd, cwd=root, text=True, capture_output=True, env={**env, **overrides})
                    self.assertNotEqual(result.returncode, 0)
                    self.assertIn(message, result.stderr)
                    self.assertEqual(result.stdout, "")
            after = subprocess.run(git + ["rev-parse", "HEAD"], text=True, capture_output=True, env=env)
            self.assertIn("dubious ownership", after.stderr)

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
