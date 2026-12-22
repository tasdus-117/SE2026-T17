"""Validate GitHub workflow run provenance with the Actions token supplied by CI."""
import json
import os
import re
import subprocess
import sys


def check(run, workflow, event, commit=None):
    if not run.isdecimal():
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
    subprocess.run(["git", "merge-base", "--is-ancestor", sha, "HEAD"], check=True)
    return sha


if __name__ == "__main__":
    print(check(*sys.argv[1:]))
