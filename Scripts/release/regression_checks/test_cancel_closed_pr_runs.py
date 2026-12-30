#!/usr/bin/env python3
# Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
# SPDX-License-Identifier: Apache-2.0
#
# Purpose: Behavioral tests for Scripts/release/cancel_closed_pr_runs.py and its workflow.

"""Tests for orphaned PR workflow-run cancellation on closed pull requests."""

from __future__ import annotations

import json
from pathlib import Path
import unittest

from Scripts.release import cancel_closed_pr_runs
from Scripts.release.regression_checks.test_release_tooling.foundation import parse_workflow_jobs

ROOT = Path(__file__).resolve().parents[3]
CANCEL_WORKFLOW_PATH = ROOT / ".github" / "workflows" / "cancel-closed-pr-runs.yml"


class CancelClosedPrRunsTests(unittest.TestCase):
    """Verify orphaned run cancellation and fail-closed workflow wiring."""

    def test_cancel_closed_pr_runs_targets_only_matching_pull_request_runs(self) -> None:
        """Closed-PR cleanup respects explicit PR ownership, pagination, reopened PRs, and 409s."""
        calls: list[tuple[str, str]] = []

        def fake_api(path: str, *, method: str = "GET") -> tuple[int, str, str]:
            """Simulate GitHub Actions PR state, paginated list, and cancel API responses."""
            calls.append((method, path))
            if method == "GET" and path == "repos/owner/repo/pulls/952":
                return 0, json.dumps({"number": 952, "state": "closed"}), ""
            if method == "GET" and "dotnet-tests.yml" in path and "page=1" in path:
                payload = {
                    "total_count": 7,
                    "workflow_runs": [
                        {"id": 1001, "event": "pull_request", "status": "queued", "head_sha": "aaa111", "pull_requests": [{"number": 952}]},
                        {"id": 1002, "event": "pull_request", "status": "in_progress", "head_sha": "deadbeef", "pull_requests": []},
                        {"id": 1003, "event": "push", "status": "queued", "head_sha": "deadbeef", "pull_requests": []},
                        {"id": 1004, "event": "pull_request", "status": "queued", "head_sha": "deadbeef", "pull_requests": [{"number": 999}]},
                        {"id": 1005, "event": "pull_request", "status": "completed", "head_sha": "deadbeef", "pull_requests": [{"number": 952}]},
                        {"id": 1006, "event": "pull_request", "status": "in_progress", "head_sha": "deadbeef", "pull_requests": [{"number": 952}]},
                    ],
                }
                return 0, json.dumps(payload), ""
            if method == "GET" and "dotnet-tests.yml" in path and "page=2" in path:
                payload = {
                    "total_count": 7,
                    "workflow_runs": [{"id": 1007, "event": "pull_request", "status": "queued", "head_sha": "older000", "pull_requests": [{"number": 952}]}],
                }
                return 0, json.dumps(payload), ""
            if method == "GET" and "unity-compile.yml" in path:
                payload = {
                    "total_count": 1,
                    "workflow_runs": [{"id": 2001, "event": "pull_request", "status": "queued", "head_sha": "deadbeef", "pull_requests": [{"number": 952}]}],
                }
                return 0, json.dumps(payload), ""
            if method == "POST" and path.endswith("/1002/cancel"):
                return 1, "", "gh: HTTP 409: Cannot cancel a workflow run that is completed."
            if method == "POST":
                return 0, "", ""
            raise AssertionError(f"Unexpected call: {method} {path}")

        cancelled = cancel_closed_pr_runs.cancel_orphaned_runs(
            repository="owner/repo",
            pr_number=952,
            head_sha="deadbeef",
            head_branch="feature/plan227a/test",
            current_run_id=1006,
            per_page=6,
            api_call=fake_api,
        )
        # Run 1004 shares head_sha='deadbeef' but explicitly belongs to PR #999 -> must NOT be cancelled.
        # Run 1007 is on page 2 -> must be discovered and cancelled via pagination.
        self.assertEqual([1001, 1007, 2001], cancelled)
        for page in (1, 2):
            self.assertIn(
                ("GET", f"repos/owner/repo/actions/workflows/dotnet-tests.yml/runs?event=pull_request&branch=feature%2Fplan227a%2Ftest&per_page=6&page={page}"),
                calls,
            )
        posted = [path for method, path in calls if method == "POST"]
        self.assertEqual([f"repos/owner/repo/actions/runs/{run_id}/cancel" for run_id in (1001, 1002, 1007, 2001)], posted)

        # Reopened PR must abort immediately before listing or cancelling any runs.
        reopen_calls: list[tuple[str, str]] = []

        def reopened_api(path: str, *, method: str = "GET") -> tuple[int, str, str]:
            """Simulate a pull request that was quickly reopened after closing."""
            reopen_calls.append((method, path))
            if method == "GET" and path == "repos/owner/repo/pulls/952":
                return 0, json.dumps({"number": 952, "state": "open"}), ""
            raise AssertionError(f"Must not query or cancel runs for reopened PR: {method} {path}")

        self.assertEqual(
            [],
            cancel_closed_pr_runs.cancel_orphaned_runs(
                repository="owner/repo",
                pr_number=952,
                head_sha="deadbeef",
                head_branch="feature/plan227a/test",
                api_call=reopened_api,
            ),
        )
        self.assertEqual([("GET", "repos/owner/repo/pulls/952")], reopen_calls)

    def test_closed_pr_cancel_workflow_remains_fail_closed(self) -> None:
        """Closed-PR workflow wiring must avoid pull_request_target and keep safe triggers."""
        cancel_text = CANCEL_WORKFLOW_PATH.read_text(encoding="utf-8")
        self.assertNotIn("pull_request_target", cancel_text)
        self.assertIn("types: [closed]", cancel_text)
        self.assertIn("pull-requests: read", cancel_text)
        self.assertIn("ref: ${{ github.event.repository.default_branch }}", cancel_text)
        self.assertIn("github.event.pull_request.head.repo.full_name == github.repository", cancel_text)
        cancel_jobs = parse_workflow_jobs(cancel_text)
        self.assertIn("cancel-orphaned-pr-runs", cancel_jobs)
        self.assertEqual(["ubuntu-latest"], cancel_jobs["cancel-orphaned-pr-runs"]["runs_on"])


if __name__ == "__main__":
    unittest.main()
