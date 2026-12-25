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
        jobs = {"jobs": [
            {"id": idx + 100, "name": name, "conclusion": "success", "run_attempt": 2,
             "started_at": "2026-12-24T12:00:00Z", "completed_at": "2026-12-24T12:10:00Z"}
            for idx, name in enumerate((
                "Git diff", "Go auth and room directory", "Static quality (ubuntu-24.04)",
                "Static quality (windows-2022)", "Unity EditMode, Static Gates and Windows Build",
                "Unity PlayMode (Shard 1/2)", "Unity PlayMode (Shard 2/2)", "CI Quality Gate"))]}
        artifact = dict(id=12, name="windows-standalone-" + COMMIT, expired=False,
                        size_in_bytes=100, created_at="2026-12-24T12:05:00Z")
        pages = [{"workflow_runs": [dict(id=8, head_sha=COMMIT, created_at="2026-12-24T10:00:00Z")]},
                 {"workflow_runs": [dict(id=9, head_sha=COMMIT, created_at="2026-12-24T10:00:00Z"),
                                    dict(id=11, head_sha="b" * 40, created_at="2026-12-24T11:00:00Z")]}]
        with patch.dict(os.environ, {"GITHUB_REPOSITORY": "example/repo"}), patch.object(provenance.subprocess, "run"):
            with patch.object(provenance, "api", side_effect=[{"id": 42}, pages, run, jobs,
                                                              {"artifacts": [artifact]}, run]) as api:
                self.assertEqual(provenance.resolve(COMMIT),
                                 dict(run_id=9, attempt=2, producer_attempt=2, producer_job_id=104,
                                      artifact_id=12, commit=COMMIT))
                self.assertTrue(api.call_args_list[3].args[0].endswith("/runs/9/jobs?filter=latest&per_page=100"))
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

    def test_partial_rerun_and_windows_job_rerun_provenance(self):
        run = dict(path=".github/workflows/unity-ci.yml", event="push", head_branch="main",
                   head_repository={"full_name": "example/repo"}, conclusion="success",
                   head_sha=COMMIT, workflow_id=42, run_attempt=2, run_started_at="2026-12-24T12:00:00Z")
        # 1) Failed-jobs-only rerun: Windows Build succeeded in attempt 1, Shard 2 + Gate reran in attempt 2.
        partial_jobs = {"jobs": [
            {"id": 101, "name": "Git diff", "conclusion": "success", "run_attempt": 1,
             "started_at": "2026-12-24T10:00:00Z", "completed_at": "2026-12-24T10:01:00Z"},
            {"id": 102, "name": "Go auth and room directory", "conclusion": "success", "run_attempt": 1,
             "started_at": "2026-12-24T10:00:00Z", "completed_at": "2026-12-24T10:02:00Z"},
            {"id": 103, "name": "Static quality (ubuntu-24.04)", "conclusion": "success", "run_attempt": 1,
             "started_at": "2026-12-24T10:00:00Z", "completed_at": "2026-12-24T10:02:00Z"},
            {"id": 104, "name": "Static quality (windows-2022)", "conclusion": "success", "run_attempt": 1,
             "started_at": "2026-12-24T10:00:00Z", "completed_at": "2026-12-24T10:02:00Z"},
            {"id": 105, "name": "Unity EditMode, Static Gates and Windows Build", "conclusion": "success", "run_attempt": 1,
             "started_at": "2026-12-24T10:01:00Z", "completed_at": "2026-12-24T10:15:00Z"},
            {"id": 106, "name": "Unity PlayMode (Shard 1/2)", "conclusion": "success", "run_attempt": 1,
             "started_at": "2026-12-24T10:01:00Z", "completed_at": "2026-12-24T10:18:00Z"},
            {"id": 207, "name": "Unity PlayMode (Shard 2/2)", "conclusion": "success", "run_attempt": 2,
             "started_at": "2026-12-24T12:00:00Z", "completed_at": "2026-12-24T12:15:00Z"},
            {"id": 208, "name": "CI Quality Gate", "conclusion": "success", "run_attempt": 2,
             "started_at": "2026-12-24T12:15:00Z", "completed_at": "2026-12-24T12:16:00Z"},
        ]}
        a1 = dict(id=51, name="windows-standalone-" + COMMIT, expired=False,
                  size_in_bytes=100, created_at="2026-12-24T10:14:00Z")
        a2 = dict(id=52, name="windows-standalone-" + COMMIT, expired=False,
                  size_in_bytes=100, created_at="2026-12-24T12:12:00Z")
        with patch.dict(os.environ, {"GITHUB_REPOSITORY": "example/repo"}), patch.object(provenance.subprocess, "run"):
            with patch.object(provenance, "api", side_effect=[{"id": 42}, run, partial_jobs,
                                                              {"artifacts": [a1]}, run]):
                self.assertEqual(provenance.resolve(COMMIT, "9"),
                                 dict(run_id=9, attempt=2, producer_attempt=1, producer_job_id=105,
                                      artifact_id=51, commit=COMMIT))
            # 2) Windows build job reran in attempt 2: both a1 and a2 exist -> selects a2 bound to attempt 2.
            win_rerun_jobs = {"jobs": [
                dict(j, id=205, run_attempt=2, started_at="2026-12-24T12:01:00Z", completed_at="2026-12-24T12:14:00Z")
                if j["name"] == provenance.WINDOWS_PRODUCER_JOB else j
                for j in partial_jobs["jobs"]
            ]}
            with patch.object(provenance, "api", side_effect=[{"id": 42}, run, win_rerun_jobs,
                                                              {"artifacts": [a1, a2]}, run]):
                self.assertEqual(provenance.resolve(COMMIT, "9"),
                                 dict(run_id=9, attempt=2, producer_attempt=2, producer_job_id=205,
                                      artifact_id=52, commit=COMMIT))
            # 3) Windows build reran in attempt 2, but only stale a1 exists -> fail closed.
            with patch.object(provenance, "api", side_effect=[{"id": 42}, run, win_rerun_jobs,
                                                              {"artifacts": [a1]}]):
                with self.assertRaisesRegex(provenance.ArtifactUnavailable, "full rerun required"):
                    provenance.resolve(COMMIT, "9")
            # 4) Two artifacts within the same producing job window -> ambiguous fail closed.
            a2_dup = dict(a2, id=53, created_at="2026-12-24T12:13:00Z")
            with patch.object(provenance, "api", side_effect=[{"id": 42}, run, win_rerun_jobs,
                                                              {"artifacts": [a2, a2_dup]}]):
                with self.assertRaisesRegex(ValueError, "Ambiguous"):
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
            source_win_sha = release.digest(archive)
            args = argparse.Namespace(commit=COMMIT, ci_run="123", windows=windows,
                                      server=server, directory=directory, migrations=migrations, out=out,
                                      client_directory_url=release.PRODUCTION_DIRECTORY_URL)
            release.pack(args)
            self.assertEqual(release.digest(archive), source_win_sha, "Source CI Windows zip must remain immutable")
            bundle = out / "deployment.tar.gz"
            checksum = release.digest(bundle)
            out_win_sha = release.digest(out / archive.name)
            self.assertNotEqual(out_win_sha, source_win_sha)
            release.pack(args)
            self.assertEqual(checksum, release.digest(bundle))
            self.assertEqual(out_win_sha, release.digest(out / archive.name))
            manifest = release.verify(bundle, checksum, COMMIT, root / "extracted")
            self.assertEqual(manifest["client_directory_url"], release.PRODUCTION_DIRECTORY_URL)
            self.assertEqual(manifest["windows_sha256"], out_win_sha)
            with zipfile.ZipFile(out / archive.name) as packaged:
                cfg = json.loads(packaged.read(release.CLIENT_DIRECTORY_CONFIG).decode("utf-8"))
                self.assertEqual(cfg, {"directoryUrl": release.PRODUCTION_DIRECTORY_URL})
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
        release_jobs = {"jobs": [{"id": 77, "name": "release", "conclusion": "success", "run_attempt": 1,
                                  "started_at": "2026-12-23T09:50:00Z", "completed_at": "2026-12-23T10:10:00Z"}]}
        artifact = dict(id=1, name="production-release-"+COMMIT, expired=False, size_in_bytes=12,
                        created_at="2026-12-23T10:05:00Z")
        with patch.dict(os.environ, {"GITHUB_REPOSITORY": "example/repo"}):
            for candidates in ([], [dict(artifact, expired=True)], [artifact, dict(artifact, id=2)], [artifact]):
                with patch.object(provenance.subprocess, "check_output", side_effect=[
                    json.dumps(run).encode(), json.dumps(release_jobs).encode(), json.dumps({"artifacts": candidates}).encode()
                ]), patch.object(provenance.subprocess, "run"):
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
        release_jobs = {"jobs": [{"id": 88, "name": "release", "conclusion": "success", "run_attempt": 2,
                                  "started_at": "2026-12-23T10:00:00Z", "completed_at": "2026-12-23T10:20:00Z"}]}
        artifact = dict(id=1, name="production-release-"+COMMIT, expired=False, size_in_bytes=12,
                        created_at="2026-12-23T09:00:00Z")
        with patch.dict(os.environ, {"GITHUB_REPOSITORY": "example/repo"}), patch.object(provenance.subprocess, "check_output", side_effect=[
            json.dumps(run).encode(), json.dumps(release_jobs).encode(), json.dumps({"artifacts": [artifact]}).encode()
        ]):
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

    def test_workflow_concurrency_expressions_evaluate_to_booleans(self):
        import re
        workflows = Path(__file__).resolve().parents[2] / ".github" / "workflows"
        for wf in sorted(workflows.glob("*.yml")):
            text = wf.read_text(encoding="utf-8")
            for match in re.finditer(r"^\s*cancel-in-progress:\s*(.+)$", text, re.MULTILINE):
                value = match.group(1).strip()
                if value in ("true", "false"):
                    continue
                self.assertRegex(value, r"^\$\{\{.+\}\}$", f"Unexpected cancel-in-progress in {wf.name}: {value}")
                # Bare inputs.<name> on the RHS of || evaluates to '' (non-boolean) when event is direct push.
                self.assertNotRegex(value, r"\|\|\s*inputs\.[A-Za-z0-9_]+\s*\}\}",
                                    f"Non-boolean inputs fallback in {wf.name}: {value}")

        unity_ci = (workflows / "unity-ci.yml").read_text(encoding="utf-8")
        self.assertIn("cancel-in-progress: ${{ github.event_name != 'push' || inputs.release_validation == true }}", unity_ci)

        # Simulate GitHub Actions || semantics (returns RHS value when LHS is false; missing input is '').
        def gha_cancel(event_name, release_validation=""):
            lhs = event_name != "push"
            rhs = release_validation is True
            return True if lhs else rhs

        cases = [
            ("pull_request", "", True),
            ("push", "", False),
            ("push", True, True),
            ("push", False, False),
            ("workflow_dispatch", "", True),
        ]
        for event_name, flag, expected in cases:
            result = gha_cancel(event_name, flag)
            self.assertIsInstance(result, bool)
            self.assertEqual(result, expected)

    def test_hf04_client_directory_packaging_validation_and_tamper_rejection(self):
        # 1) Production URL validator rejects missing, non-HTTPS, loopback, path, query, credentials, whitespace.
        self.assertEqual(
            release.validate_production_directory_url(release.PRODUCTION_DIRECTORY_URL + "/"),
            release.PRODUCTION_DIRECTORY_URL,
        )
        for bad_url in (
            "", "   ", None,
            "http://smallarena17.eastasia.cloudapp.azure.com",
            "https://localhost", "https://127.0.0.1", "https://[::1]", "https://0.0.0.0",
            "https://smallarena17.eastasia.cloudapp.azure.com/v1",
            "https://smallarena17.eastasia.cloudapp.azure.com?x=1",
            "https://smallarena17.eastasia.cloudapp.azure.com#frag",
            "https://user:pass@smallarena17.eastasia.cloudapp.azure.com",
            "https://smallarena17.eastasia.cloudapp.azure.com\\bad",
            " https://smallarena17.eastasia.cloudapp.azure.com",
        ):
            with self.subTest(bad_url=bad_url), self.assertRaises(ValueError):
                release.validate_production_directory_url(bad_url)

        # 2) Pre-bundled ClientDirectory.json in CI artifact is rejected; tampered/extra-key packaged zip fails verify.
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp)
            src = root / "src.zip"
            dst = root / "dst.zip"
            with zipfile.ZipFile(src, "w") as z:
                z.writestr("SmallArena.exe", b"client")
                z.writestr(release.CLIENT_DIRECTORY_CONFIG, '{"directoryUrl":"https://other.example.com"}')
            with self.assertRaisesRegex(ValueError, "must not pre-bundle"):
                release._package_windows_client(src, dst, release.PRODUCTION_DIRECTORY_URL)

            with zipfile.ZipFile(src, "w") as z:
                z.writestr("SmallArena.exe", b"client")
            release._package_windows_client(src, dst, release.PRODUCTION_DIRECTORY_URL)
            self.assertEqual(
                release.verify_windows_client_config(dst, release.PRODUCTION_DIRECTORY_URL),
                release.PRODUCTION_DIRECTORY_URL,
            )
            with self.assertRaisesRegex(ValueError, "mismatch"):
                release.verify_windows_client_config(dst, "https://other.example.com")

            for label, payload in (
                ("missing_cfg", None),
                ("extra_secret", json.dumps({"directoryUrl": release.PRODUCTION_DIRECTORY_URL, "token": "leak"})),
                ("plain_http", json.dumps({"directoryUrl": "http://smallarena17.eastasia.cloudapp.azure.com"})),
                ("bad_json", "{broken"),
            ):
                bad_zip = root / f"{label}.zip"
                with zipfile.ZipFile(bad_zip, "w") as z:
                    z.writestr("SmallArena.exe", b"client")
                    if payload is not None:
                        z.writestr(release.CLIENT_DIRECTORY_CONFIG, payload)
                with self.subTest(label=label), self.assertRaises(ValueError):
                    release.verify_windows_client_config(bad_zip, release.PRODUCTION_DIRECTORY_URL)

        # 3) production-release.yml explicitly configures the official production endpoint.
        wf = (Path(__file__).resolve().parents[2] / ".github" / "workflows" / "production-release.yml").read_text(encoding="utf-8")
        self.assertIn(f'--client-directory-url "{release.PRODUCTION_DIRECTORY_URL}"', wf)


if __name__ == "__main__":
    unittest.main()
