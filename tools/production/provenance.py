"""Validate GitHub workflow run provenance with the Actions token supplied by CI."""
import json
import os
import re
import subprocess
import sys


class ArtifactUnavailable(ValueError):
    pass


def api(path, *options):
    return json.loads(subprocess.check_output(["gh", "api", *options, path]))


def check(run, workflow, event, commit=None, mode="artifact", *, workflow_id=None, selection=None):
    if mode not in ("artifact", "ci-proof") or (mode == "ci-proof" and (workflow != "unity-ci.yml" or commit is None)):
        raise ValueError("Invalid provenance mode")
    if not run.isascii() or not run.isdecimal():
        raise ValueError("Invalid run ID")
    repo = os.environ["GITHUB_REPOSITORY"]
    root = f"repos/{repo}/actions/runs/{run}"
    data = api(root)
    sha = data["head_sha"]
    if not (data["path"] == ".github/workflows/" + workflow and data["event"] == event
            and data["head_branch"] == "main" and data["head_repository"]["full_name"] == repo
            and data["conclusion"] == "success" and re.fullmatch(r"[0-9a-f]{40}", sha)
            and (commit is None or sha == commit)
            and (workflow_id is None or data.get("workflow_id") == workflow_id)):
        raise ValueError(f"Run {run} is not a successful trusted {workflow} {event} of main at {commit or 'its recorded SHA'}")
    attempt = data.get("run_attempt", 1)
    if workflow == "unity-ci.yml":
        jobs = api(f"{root}/attempts/{attempt}/jobs?per_page=100")
        required = {"Git diff", "Go auth and room directory", "Static quality (ubuntu-24.04)",
                    "Static quality (windows-2022)", "Unity EditMode, Static Gates and Windows Build",
                    "Unity PlayMode (Shard 1/2)", "Unity PlayMode (Shard 2/2)", "CI Quality Gate"}
        passed = {job["name"] for job in jobs["jobs"] if job["conclusion"] == "success"}
        if not required <= passed:
            raise ValueError("Required CI jobs did not all succeed")
    if mode == "artifact":
        artifact_name = (("windows-standalone-" if workflow == "unity-ci.yml" else "production-release-") + sha)
        artifacts = api(f"{root}/artifacts?per_page=100")["artifacts"]
        matches = [item for item in artifacts if item["name"] == artifact_name and not item["expired"]]
        if len(matches) > 1:
            raise ValueError("Ambiguous release artifact")
        if not matches or matches[0]["size_in_bytes"] <= 0:
            raise ArtifactUnavailable(f"Run {run} has no live, nonempty {artifact_name} artifact")
        if attempt > 1 and matches[0]["created_at"] < data["run_started_at"]:
            raise ArtifactUnavailable(f"Artifact predates current workflow attempt for run {run}")
        if selection is not None:
            current = api(root)
            if current["run_attempt"] != attempt or current["conclusion"] != "success":
                raise ValueError(f"Run {run} changed attempts during artifact selection")
            selection.update(run_id=int(run), attempt=attempt, artifact_id=matches[0]["id"], commit=sha)
    subprocess.run(["git", "merge-base", "--is-ancestor", sha, "HEAD"], check=True)
    return sha


def resolve(commit, override=""):
    if not re.fullmatch(r"[0-9a-f]{40}", commit):
        raise ValueError("CI resolution requires the full selected main SHA")
    workflow = f"repos/{os.environ['GITHUB_REPOSITORY']}/actions/workflows/unity-ci.yml"
    workflow_id = api(workflow)["id"]
    if override:
        runs = [override]
    else:
        pages = api(f"{workflow}/runs?branch=main&event=push&status=success&head_sha={commit}&per_page=100",
                    "--paginate", "--slurp")
        candidates = [run for page in pages for run in page["workflow_runs"] if run["head_sha"] == commit]
        if not candidates:
            raise ValueError(f"No successful Unity CI main push found for {commit}")
        runs = [str(run["id"]) for run in sorted(candidates, key=lambda run: (run["created_at"], run["id"]), reverse=True)]
    for run in runs:
        selection = {}
        try:
            check(run, "unity-ci.yml", "push", commit, workflow_id=workflow_id, selection=selection)
        except ArtifactUnavailable as error:
            if override:
                raise
            print(error, file=sys.stderr)
        else:
            return selection
    raise ValueError(f"No usable exact-commit Windows artifact for {commit}")


if __name__ == "__main__":
    if sys.argv[1:2] == ["resolve"]:
        print(json.dumps(resolve(*sys.argv[2:])))
    else:
        print(check(*sys.argv[1:]))
