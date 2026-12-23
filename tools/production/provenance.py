"""Validate GitHub workflow run provenance with the Actions token supplied by CI."""
import json
import os
import re
import subprocess
import sys


def check(run, workflow, event, commit=None, mode="artifact"):
    if mode not in ("artifact", "ci-proof") or (mode == "ci-proof" and (workflow != "unity-ci.yml" or commit is None)):
        raise ValueError("Invalid provenance mode")
    if not run.isascii() or not run.isdecimal():
        raise ValueError("Invalid run ID")
    repo = os.environ["GITHUB_REPOSITORY"]
    data = json.loads(subprocess.check_output(["gh", "api", f"repos/{repo}/actions/runs/{run}"]))
    sha = data["head_sha"]
    if not (data["path"] == ".github/workflows/" + workflow and data["event"] == event
            and data["head_branch"] == "main" and data["head_repository"]["full_name"] == repo
            and data["conclusion"] == "success" and re.fullmatch(r"[0-9a-f]{40}", sha)
            and (commit is None or sha == commit)):
        raise ValueError("Untrusted or unsuccessful workflow run")
    if workflow == "unity-ci.yml":
        jobs = json.loads(subprocess.check_output(
            ["gh", "api", f"repos/{repo}/actions/runs/{run}/jobs?per_page=100&filter=latest"]))
        required = {"Git diff", "Go auth and room directory", "Static quality (ubuntu-24.04)",
                    "Static quality (windows-2022)", "Unity EditMode, Static Gates and Windows Build",
                    "Unity PlayMode (Shard 1/2)", "Unity PlayMode (Shard 2/2)", "CI Quality Gate"}
        passed = {job["name"] for job in jobs["jobs"] if job["conclusion"] == "success"}
        if not required <= passed:
            raise ValueError("Required CI jobs did not all succeed")
    if mode == "artifact":
        artifact_name = (("windows-standalone-" if workflow == "unity-ci.yml" else "production-release-") + sha)
        artifacts = json.loads(subprocess.check_output(
            ["gh", "api", f"repos/{repo}/actions/runs/{run}/artifacts?per_page=100"]))["artifacts"]
        matches = [item for item in artifacts if item["name"] == artifact_name and not item["expired"]]
        if len(matches) != 1 or matches[0]["size_in_bytes"] <= 0:
            raise ValueError("Missing, expired or ambiguous release artifact")
        if data.get("run_attempt", 1) > 1 and matches[0]["created_at"] < data["run_started_at"]:
            raise ValueError("Artifact predates current workflow attempt")
    subprocess.run(["git", "merge-base", "--is-ancestor", sha, "HEAD"], check=True)
    return sha


if __name__ == "__main__":
    print(check(*sys.argv[1:]))
