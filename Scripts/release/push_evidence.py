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


def _merged_head(before: str) -> str | None:
    """Return the merged head when its pull request run must have tested the pushed tree.

    A pull request run checks out the head merged into main as it was at that time. When the
    head already contains the previous main revision, that merge is the head tree itself.
    """
    parents = _git("rev-list", "--parents", "-n", "1", "HEAD").split()[1:]
    if len(parents) != 2 or parents[0] != before:
        return None
    if _git("merge-base", *parents) != before:
        return None
    if _git("rev-parse", "HEAD^{tree}") != _git("rev-parse", "HEAD^2^{tree}"):
        return None
    return parents[1]


def _job_passed(repository: str, workflow: str, job: str, head: str) -> bool:
    """Return whether the job succeeded in the newest pull request run for this head."""
    runs = _github_api(
        f"repos/{repository}/actions/workflows/{workflow}/runs"
        f"?head_sha={head}&event=pull_request&per_page=1"
    )["workflow_runs"]
    if not runs:
        return False
    jobs = _github_api(f"repos/{repository}/actions/runs/{runs[0]['id']}/jobs?per_page=100")["jobs"]
    return any(item["name"] == job and item["conclusion"] == "success" for item in jobs)


def main(argv: list[str] | None = None) -> int:
    """Write the covered output for one workflow job."""
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--workflow", required=True)
    parser.add_argument("--job", required=True)
    parser.add_argument("--before", required=True)
    args = parser.parse_args(argv)
    covered = False
    try:
        head = _merged_head(args.before)
        if head is None:
            reason = "the push is not a single merge of an up-to-date pull request head"
        else:
            covered = _job_passed(os.environ["GITHUB_REPOSITORY"], args.workflow, args.job, head)
            reason = f"pull request head {head} {'passed' if covered else 'has no successful'} {args.job}"
    except (OSError, subprocess.SubprocessError, ValueError, KeyError, TypeError) as error:
        reason = f"evidence lookup failed: {error}"
    value = str(covered).lower()
    print(f"covered={value}: {reason}")
    with Path(os.environ["GITHUB_OUTPUT"]).open("a", encoding="utf-8") as output:
        output.write(f"covered={value}\n")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
