"""Validate GitHub workflow run provenance with the Actions token supplied by CI."""
import json
import os
import re
import subprocess
import sys

REQUIRED_CI_JOBS = {
    "Git diff",
    "Go auth and room directory",
    "Static quality (ubuntu-24.04)",
    "Static quality (windows-2022)",
    "Unity EditMode, Static Gates and Windows Build",
    "Unity PlayMode (Shard 1/2)",
    "Unity PlayMode (Shard 2/2)",
    "CI Quality Gate",
}
WINDOWS_PRODUCER_JOB = "Unity EditMode, Static Gates and Windows Build"
RELEASE_PRODUCER_JOB = "release"


class ArtifactUnavailable(ValueError):
    pass


def api(path, *options):
    return json.loads(subprocess.check_output(["gh", "api", *options, path]))


def _effective_jobs(root, max_attempt):
    payload = api(f"{root}/jobs?filter=latest&per_page=100")
    raw_jobs = payload["jobs"] if isinstance(payload, dict) else [
        job for page in payload for job in page["jobs"]
    ]
    effective = {}
    for job in raw_jobs:
        name = job["name"]
        job_attempt = job.get("run_attempt", max_attempt)
        if job_attempt < 1 or job_attempt > max_attempt:
            raise ValueError(f"Job '{name}' has invalid attempt {job_attempt} for run attempt {max_attempt}")
        if name in effective:
            raise ValueError(f"Duplicate effective job entry for '{name}'")
        effective[name] = job
    return effective


def _select_producer_artifact(run, artifact_name, artifacts, producer_job, fallback_attempt, fallback_started_at):
    matches = [
        item for item in artifacts
        if item["name"] == artifact_name and not item["expired"] and item["size_in_bytes"] > 0
    ]
    if not matches:
        raise ArtifactUnavailable(f"Run {run} has no live, nonempty {artifact_name} artifact")

    if producer_job is not None:
        producer_attempt = producer_job.get("run_attempt", fallback_attempt)
        started_at = producer_job.get("started_at")
        completed_at = producer_job.get("completed_at")
        if started_at:
            bounded = [
                item for item in matches
                if item.get("created_at") and item["created_at"] >= started_at
                and (not completed_at or item["created_at"] <= completed_at)
            ]
            if not bounded:
                raise ArtifactUnavailable(
                    f"No {artifact_name} artifact matches producing job '{producer_job['name']}' "
                    f"(attempt {producer_attempt}, started {started_at}) in run {run}; full rerun required"
                )
            matches = bounded
    else:
        producer_attempt = fallback_attempt
        if fallback_attempt > 1 and fallback_started_at:
            bounded = [
                item for item in matches
                if item.get("created_at") and item["created_at"] >= fallback_started_at
            ]
            if not bounded:
                raise ArtifactUnavailable(f"Artifact predates current workflow attempt for run {run}")
            matches = bounded

    if len(matches) != 1:
        raise ValueError(f"Ambiguous release artifact '{artifact_name}' in run {run} (count={len(matches)})")
    return matches[0], producer_attempt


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
    producer_job = None
    if workflow == "unity-ci.yml":
        effective = _effective_jobs(root, attempt)
        passed = {name for name, job in effective.items() if job.get("conclusion") == "success"}
        missing = REQUIRED_CI_JOBS - passed
        if missing:
            raise ValueError(f"Required CI jobs did not all succeed in run {run}: {sorted(missing)}")
        producer_job = effective[WINDOWS_PRODUCER_JOB]
    elif workflow == "production-release.yml" and mode == "artifact":
        effective = _effective_jobs(root, attempt)
        release_job = effective.get(RELEASE_PRODUCER_JOB)
        if release_job is None or release_job.get("conclusion") != "success":
            raise ValueError(f"Required release job did not succeed in run {run}")
        producer_job = release_job

    if mode == "artifact":
        artifact_name = (("windows-standalone-" if workflow == "unity-ci.yml" else "production-release-") + sha)
        artifacts = api(f"{root}/artifacts?per_page=100")["artifacts"]
        chosen, producer_attempt = _select_producer_artifact(
            run, artifact_name, artifacts, producer_job, attempt, data.get("run_started_at")
        )
        if selection is not None:
            current = api(root)
            if current.get("run_attempt", 1) != attempt or current["conclusion"] != "success":
                raise ValueError(f"Run {run} changed attempts during artifact selection")
            selection.update(
                run_id=int(run),
                attempt=attempt,
                producer_attempt=producer_attempt,
                producer_job_id=producer_job.get("id") if producer_job else None,
                artifact_id=chosen["id"],
                commit=sha,
            )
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
