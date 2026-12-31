#!/usr/bin/env python3
# Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
# SPDX-License-Identifier: Apache-2.0
#
# Purpose: Decide whether a merge pushed to main already has pull request evidence.

"""Report covered=true only when one CI job already passed for the exact pushed tree.

Every other outcome, including a failed lookup, reports covered=false so the job runs.
"""

from __future__ import annotations

import argparse
import json
import os
import subprocess
import urllib.parse
from pathlib import Path


def _git(*arguments: str) -> str:
    """Return the output of one git query against the checkout."""
    return subprocess.run(
        ["git", *arguments], check=True, capture_output=True, text=True, timeout=60,
    ).stdout.strip()


def _github_api(path: str) -> dict:
    """Return one GitHub API response through the authenticated gh CLI."""
    return json.loads(subprocess.run(
        ["gh", "api", path], check=True, capture_output=True, text=True, timeout=60,
    ).stdout)


def _merged_head_for(commit: str, expected_first_parent: str | None = None) -> str | None:
    """Return the merged PR head when commit is an up-to-date merge with an identical tree."""
    parents = _git("rev-list", "--parents", "-n", "1", commit).split()[1:]
    if len(parents) != 2:
        return None
    if expected_first_parent is not None and parents[0] != expected_first_parent:
        return None
    if _git("merge-base", *parents) != parents[0]:
        return None
    if _git("rev-parse", f"{commit}^{{tree}}") != _git("rev-parse", f"{parents[1]}^{{tree}}"):
        return None
    return parents[1]


def _merged_head(before: str) -> str | None:
    """Return the merged head when its pull request run must have tested the pushed tree.

    A pull request run checks out the head merged into main as it was at that time. When the
    head already contains the previous main revision, that merge is the head tree itself.
    """
    return _merged_head_for("HEAD", expected_first_parent=before)


def _run_job_passed(repository: str, run_id: int, job_names: list[str]) -> bool:
    """Return whether an expected job completed successfully inside the workflow run."""
    jobs = _github_api(f"repos/{repository}/actions/runs/{run_id}/jobs?per_page=100")["jobs"]
    return any(item["name"] in job_names and item["conclusion"] == "success" for item in jobs)


def _job_outcomes_verdict(repository: str, run_id: int, job_names: list[str]) -> str:
    """Classify one cancelled run's target jobs as pass, fallback, or fail."""
    jobs = _github_api(f"repos/{repository}/actions/runs/{run_id}/jobs?per_page=100")["jobs"]
    conclusions = [item.get("conclusion") for item in jobs if item.get("name") in job_names]
    if not conclusions:
        return "fallback"
    if all(value in {"cancelled", "skipped"} for value in conclusions):
        return "fallback"
    if "success" in conclusions and all(value in {"success", "cancelled", "skipped"} for value in conclusions):
        return "pass"
    return "fail"


def _job_passed(repository: str, workflow: str, job_names: list[str], head: str) -> bool:
    """Return whether an expected job succeeded without a newer failure on the same head."""
    runs = _github_api(
        f"repos/{repository}/actions/workflows/{workflow}/runs"
        f"?head_sha={head}&event=pull_request&per_page=20"
    )["workflow_runs"]
    for run in runs:
        if not isinstance(run, dict):
            return False
        if run.get("status") is not None and run.get("status") != "completed":
            return False
        if run.get("conclusion") == "cancelled":
            verdict = _job_outcomes_verdict(repository, run["id"], job_names)
            if verdict == "fallback":
                continue
            return verdict == "pass"
        return _run_job_passed(repository, run["id"], job_names)
    return False


def _is_strict_ancestor(candidate: str, current_head: str) -> bool:
    """Return True when candidate is a strict Git ancestor of current_head."""
    if not candidate or candidate == current_head:
        return False
    completed = subprocess.run(
        ["git", "merge-base", "--is-ancestor", candidate, current_head],
        capture_output=True,
        text=True,
        timeout=60,
        check=False,
    )
    return completed.returncode == 0


def _verified_push_base(
    repository: str,
    workflow: str,
    job_names: list[str],
    branch: str,
    current_head: str,
    *,
    max_inspected_runs: int = 20,
    allow_pr_fallback: bool = True,
) -> str:
    """Return the newest branch ancestor with valid passing evidence.

    A successful push must contain a passing job with an expected name. When
    allow_pr_fallback is enabled, a passing job from an up-to-date PR over the
    same merged tree can also supply that evidence.
    """
    encoded_branch = urllib.parse.quote(branch, safe="")
    runs = _github_api(
        f"repos/{repository}/actions/workflows/{workflow}/runs"
        f"?event=push&branch={encoded_branch}&status=completed&per_page=100"
    )["workflow_runs"]
    inspected = 0
    seen_shas: set[str] = set()
    for run in runs:
        if not isinstance(run, dict):
            continue
        if run.get("event") != "push" or run.get("head_branch") != branch:
            continue
        if run.get("conclusion") != "success":
            continue
        run_sha = str(run.get("head_sha") or "").strip()
        run_id = run.get("id")
        if not isinstance(run_id, int) or run_sha in seen_shas:
            continue
        if not _is_strict_ancestor(run_sha, current_head):
            continue
        seen_shas.add(run_sha)
        inspected += 1
        if _run_job_passed(repository, run_id, job_names):
            return run_sha
        if allow_pr_fallback:
            merged_head = _merged_head_for(run_sha)
            if merged_head is not None and _job_passed(repository, workflow, job_names, merged_head):
                return run_sha
        if inspected >= max_inspected_runs:
            break
    return ""


def main(argv: list[str] | None = None) -> int:
    """Write the covered output (and optional verified push base) for one workflow job."""
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--workflow", required=True)
    parser.add_argument("--job", action="append", required=True, help="Exact evidence job name. Repeat for renamed jobs.")
    parser.add_argument("--before", required=True)
    parser.add_argument("--emit-verified-base", action="store_true")
    parser.add_argument("--require-verified-parent", action="store_true")
    parser.add_argument("--branch", default="main")
    args = parser.parse_args(argv)
    if args.require_verified_parent and not args.emit_verified_base:
        parser.error("--require-verified-parent requires --emit-verified-base")
    covered = False
    verified_base = ""
    try:
        head = _merged_head(args.before)
        if head is None:
            reason = "the push is not a single merge of an up-to-date pull request head"
        else:
            covered = _job_passed(os.environ["GITHUB_REPOSITORY"], args.workflow, args.job, head)
            names = ", ".join(args.job)
            reason = f"pull request head {head} {'passed' if covered else 'has no successful'} {names}"
    except (OSError, subprocess.SubprocessError, ValueError, KeyError, TypeError) as error:
        reason = f"evidence lookup failed: {error}"
    if args.emit_verified_base:
        try:
            current_head = _git("rev-parse", "HEAD")
            if not covered or args.require_verified_parent:
                verified_base = _verified_push_base(
                    os.environ["GITHUB_REPOSITORY"],
                    args.workflow,
                    args.job,
                    args.branch,
                    current_head,
                    allow_pr_fallback=not args.require_verified_parent,
                )
            if covered and args.require_verified_parent and verified_base != args.before:
                covered = False
                reason = f"{reason}; previous push has no passing aggregate evidence"
            if covered:
                verified_base = current_head
        except (OSError, subprocess.SubprocessError, ValueError, KeyError, TypeError) as error:
            verified_base = ""
            if args.require_verified_parent:
                covered = False
            reason = f"{reason}; verified_base lookup failed: {error}"
    value = str(covered).lower()
    print(f"covered={value}: {reason}")
    if args.emit_verified_base:
        print(f"verified_base={verified_base}")
    with Path(os.environ["GITHUB_OUTPUT"]).open("a", encoding="utf-8") as output:
        output.write(f"covered={value}\n")
        if args.emit_verified_base:
            output.write(f"verified_base={verified_base}\n")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
