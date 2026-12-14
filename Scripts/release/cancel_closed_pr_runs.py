#!/usr/bin/env python3
# Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
# SPDX-License-Identifier: Apache-2.0
#
# Purpose: Cancel orphaned pull_request workflow runs when a pull request closes.

"""Cancel still-active pull_request runs for a closed or merged pull request."""

from __future__ import annotations

import argparse
import json
import os
import subprocess
import urllib.parse


DEFAULT_WORKFLOWS = ("dotnet-tests.yml", "unity-compile.yml")
CANCELLABLE_STATUSES = frozenset({"queued", "in_progress", "waiting", "pending", "requested"})
DEFAULT_PER_PAGE = 100
MAX_RUN_PAGES = 10


def _gh_api(path: str, *, method: str = "GET") -> tuple[int, str, str]:
    """Invoke gh api and return (exit_code, stdout, stderr)."""
    command = ["gh", "api"]
    if method != "GET":
        command.extend(["-X", method])
    command.append(path)
    completed = subprocess.run(
        command,
        capture_output=True,
        text=True,
        encoding="utf-8",
        errors="replace",
        timeout=60,
        check=False,
    )
    return completed.returncode, completed.stdout, completed.stderr


def select_orphaned_run_ids(
    runs: list[dict[str, object]],
    *,
    pr_number: int,
    head_sha: str,
    current_run_id: int | None = None,
) -> list[int]:
    """Return active pull_request run IDs that belong to the closed pull request."""
    selected: list[int] = []
    seen: set[int] = set()
    for run in runs:
        if run.get("event") != "pull_request":
            continue
        if str(run.get("status", "")).lower() not in CANCELLABLE_STATUSES:
            continue
        run_id = run.get("id")
        if not isinstance(run_id, int) or run_id == current_run_id or run_id in seen:
            continue
        pull_requests = run.get("pull_requests") or []
        explicit_pr_numbers = {
            pr["number"]
            for pr in pull_requests
            if isinstance(pr, dict) and isinstance(pr.get("number"), int)
        }
        if explicit_pr_numbers:
            matched = pr_number in explicit_pr_numbers
        else:
            matched = bool(head_sha) and run.get("head_sha") == head_sha
        if matched:
            seen.add(run_id)
            selected.append(run_id)
    return selected


def _is_pull_request_still_closed(
    *,
    repository: str,
    pr_number: int,
    api_call,
) -> tuple[bool, str]:
    """Re-query pull request state to avoid cancelling runs after a rapid reopen."""
    code, stdout, stderr = api_call(f"repos/{repository}/pulls/{pr_number}", method="GET")
    if code != 0:
        raise RuntimeError(f"Failed to verify state of PR #{pr_number}: {stderr.strip()}")
    payload = json.loads(stdout)
    state = str(payload.get("state", "")).strip().lower()
    return state == "closed", state


def cancel_orphaned_runs(
    *,
    repository: str,
    pr_number: int,
    head_sha: str,
    head_branch: str,
    workflows: tuple[str, ...] = DEFAULT_WORKFLOWS,
    current_run_id: int | None = None,
    per_page: int = DEFAULT_PER_PAGE,
    max_pages: int = MAX_RUN_PAGES,
    api_call=_gh_api,
) -> list[int]:
    """Find and cancel active pull_request runs across workflows for one closed PR."""
    still_closed, state = _is_pull_request_still_closed(
        repository=repository,
        pr_number=pr_number,
        api_call=api_call,
    )
    if not still_closed:
        print(f"PR #{pr_number} is no longer closed (state={state}); skipping cancellation.")
        return []

    encoded_branch = urllib.parse.quote(head_branch, safe="")
    cancelled: list[int] = []
    seen_run_ids: set[int] = set()
    for workflow in workflows:
        collected_runs: list[dict[str, object]] = []
        for page in range(1, max_pages + 1):
            query = (
                f"repos/{repository}/actions/workflows/{workflow}/runs"
                f"?event=pull_request&branch={encoded_branch}&per_page={per_page}&page={page}"
            )
            code, stdout, stderr = api_call(query, method="GET")
            if code != 0:
                raise RuntimeError(f"Failed to list runs for {workflow} (page {page}): {stderr.strip()}")
            payload = json.loads(stdout)
            runs = payload.get("workflow_runs", [])
            if not isinstance(runs, list):
                break
            collected_runs.extend(runs)
            total_count = payload.get("total_count")
            if len(runs) < per_page or (isinstance(total_count, int) and len(collected_runs) >= total_count):
                break

        for run_id in select_orphaned_run_ids(
            collected_runs,
            pr_number=pr_number,
            head_sha=head_sha,
            current_run_id=current_run_id,
        ):
            if run_id in seen_run_ids:
                continue
            seen_run_ids.add(run_id)
            cancel_code, _out, cancel_err = api_call(
                f"repos/{repository}/actions/runs/{run_id}/cancel",
                method="POST",
            )
            if cancel_code == 0:
                cancelled.append(run_id)
                print(f"Cancelled orphaned {workflow} run {run_id} for PR #{pr_number}.")
            elif "409" in cancel_err or "cannot be cancelled" in cancel_err.lower():
                print(f"Run {run_id} for PR #{pr_number} already completed or cancelled.")
            else:
                raise RuntimeError(f"Failed to cancel run {run_id}: {cancel_err.strip()}")
    return cancelled


def main(argv: list[str] | None = None) -> int:
    """CLI entrypoint for cancelling orphaned runs of a closed pull request."""
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--repository", default=os.environ.get("GITHUB_REPOSITORY", ""))
    parser.add_argument("--pr-number", type=int, required=True)
    parser.add_argument("--head-sha", required=True)
    parser.add_argument("--head-branch", required=True)
    parser.add_argument("--current-run-id", type=int, default=None)
    args = parser.parse_args(argv)
    if not args.repository:
        raise ValueError("--repository or GITHUB_REPOSITORY is required.")
    cancelled = cancel_orphaned_runs(
        repository=args.repository,
        pr_number=args.pr_number,
        head_sha=args.head_sha,
        head_branch=args.head_branch,
        current_run_id=args.current_run_id,
    )
    print(f"Cancelled {len(cancelled)} orphaned pull_request run(s) for PR #{args.pr_number}.")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
