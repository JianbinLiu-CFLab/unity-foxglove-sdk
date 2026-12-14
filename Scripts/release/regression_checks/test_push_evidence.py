#!/usr/bin/env python3
# Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
# SPDX-License-Identifier: Apache-2.0
#
# Purpose: Regression tests for reusing pull request evidence after a merge.

from __future__ import annotations

import contextlib
import io
import os
import subprocess
import tempfile
import unittest
from pathlib import Path
from unittest import mock

from Scripts.release import ci_scope, push_evidence


JOB = "unity-required"


class PushEvidenceTests(unittest.TestCase):
    """A merge skips self-hosted jobs only when its pull request already proved the same tree."""

    def setUp(self) -> None:
        """Create a repository whose main branch can receive pull request merges."""
        temporary = tempfile.TemporaryDirectory()
        self.addCleanup(temporary.cleanup)
        self.repo = Path(temporary.name) / "repo"
        subprocess.run(["git", "init", "-q", "-b", "main", str(self.repo)], check=True)
        self.base = self._commit_file("base.txt")
        self._run_git("switch", "-qc", "feature")
        self.head = self._commit_file("feature.txt")
        self._run_git("switch", "-q", "main")

    def _run_git(self, *arguments: str) -> str:
        """Run git in the fixture repository and return its output."""
        return subprocess.run(
            ["git", "-c", "user.name=Push Evidence", "-c", "user.email=evidence@example.invalid",
             "-c", "commit.gpgsign=false", "-c", "core.hooksPath=.git/hooks", *arguments],
            cwd=self.repo, check=True, capture_output=True, text=True,
        ).stdout.strip()

    def _commit_file(self, name: str) -> str:
        """Commit one new file and return the commit."""
        (self.repo / name).write_text(name, encoding="utf-8")
        self._run_git("add", "-A")
        self._run_git("commit", "-qm", name)
        return self._run_git("rev-parse", "HEAD")

    def _covered(
        self,
        before: str,
        responses: object,
        *,
        extra_args: list[str] | None = None,
    ) -> tuple[str, list[str]]:
        """Run the command against stubbed API responses and return its output and API paths."""
        paths: list[str] = []

        def respond(path: str) -> object:
            """Record the API path and return or raise the next stubbed response."""
            paths.append(path)
            response = responses[len(paths) - 1]
            if isinstance(response, Exception):
                raise response
            return response

        output = self.repo.parent / "output.txt"
        output.write_text("", encoding="utf-8")
        previous = Path.cwd()
        os.chdir(self.repo)
        try:
            with mock.patch.object(push_evidence, "_github_api", side_effect=respond), \
                    mock.patch.dict(os.environ, {"GITHUB_REPOSITORY": "o/r", "GITHUB_OUTPUT": str(output)}), \
                    contextlib.redirect_stdout(io.StringIO()):
                argv = ["--workflow", "unity-compile.yml", "--job", JOB, "--before", before]
                if extra_args:
                    argv.extend(extra_args)
                self.assertEqual(0, push_evidence.main(argv))
        finally:
            os.chdir(previous)
        return output.read_text(encoding="utf-8"), paths

    def _merge_feature(self) -> None:
        """Merge the feature branch the way GitHub performs a regular merge."""
        self._run_git("merge", "-q", "--no-ff", "-m", "Merge pull request", "feature")

    def test_merge_with_successful_pull_request_job_is_covered(self) -> None:
        """The newest pull request run for the merged head supplies the evidence."""
        self._merge_feature()
        output, paths = self._covered(self.base, [
            {"workflow_runs": [{"id": 7}]},
            {"jobs": [{"name": "other", "conclusion": "failure"}, {"name": JOB, "conclusion": "success"}]},
        ])
        self.assertEqual("covered=true\n", output)
        self.assertIn(f"head_sha={self.head}", paths[0])
        self.assertIn("event=pull_request", paths[0])
        self.assertIn("/actions/runs/7/jobs", paths[1])

    def test_missing_or_unsuccessful_evidence_is_not_covered(self) -> None:
        """A forced merge, a skipped job, or a failed lookup must leave the jobs enabled."""
        self._merge_feature()
        run = {"workflow_runs": [{"id": 7}]}
        for name, responses in (
            ("no run", [{"workflow_runs": []}]),
            ("still running", [run, {"jobs": [{"name": JOB, "conclusion": None}]}]),
            ("failed", [run, {"jobs": [{"name": JOB, "conclusion": "failure"}]}]),
            ("skipped", [run, {"jobs": [{"name": JOB, "conclusion": "skipped"}]}]),
            ("missing job", [run, {"jobs": [{"name": "other", "conclusion": "success"}]}]),
            ("API failure", [subprocess.CalledProcessError(1, "gh")]),
            ("API timeout", [subprocess.TimeoutExpired("gh", 60)]),
            ("unexpected payload", [{"message": "rate limited"}]),
        ):
            with self.subTest(name):
                self.assertEqual("covered=false\n", self._covered(self.base, responses)[0])

    def test_merge_that_combines_new_main_content_is_not_covered(self) -> None:
        """A merged tree that the pull request head never had needs its own run."""
        before = self._commit_file("main-only.txt")
        self._merge_feature()
        self.assertEqual(("covered=false\n", []), self._covered(before, []))

    def test_merge_of_an_outdated_head_is_not_covered(self) -> None:
        """Main may have held other content when the outdated head was tested."""
        self._commit_file("reverted.txt")
        self._run_git("revert", "--no-edit", "HEAD")
        before = self._run_git("rev-parse", "HEAD")
        self._merge_feature()
        self.assertEqual(self._run_git("rev-parse", "HEAD^{tree}"), self._run_git("rev-parse", "HEAD^2^{tree}"))
        self.assertEqual(("covered=false\n", []), self._covered(before, []))

    def test_direct_commit_is_not_covered(self) -> None:
        """A commit without a merged pull request head has no reusable evidence."""
        self._commit_file("direct.txt")
        self.assertEqual(("covered=false\n", []), self._covered(self.base, []))

    def test_push_with_more_than_the_merge_is_not_covered(self) -> None:
        """The merge must be the only change since the previous main revision."""
        self._commit_file("direct.txt")
        self._run_git("switch", "-q", "feature")
        self._run_git("merge", "-q", "--no-edit", "main")
        self._run_git("switch", "-q", "main")
        self._merge_feature()
        self.assertEqual(("covered=false\n", []), self._covered(self.base, []))

    def test_verified_base_preserves_obligations_across_cancelled_main_pushes(self) -> None:
        """A docs-only push after a cancelled native push must still classify from the last green push."""
        m0 = self.base
        native_file = self.repo / "Packages/dev.unity2foxglove.sdk/Runtime/NativeChange.cs"
        native_file.parent.mkdir(parents=True, exist_ok=True)
        native_file.write_text("class NativeChange {}\n", encoding="utf-8")
        self._run_git("add", "-A")
        self._run_git("commit", "-qm", "force-merged native change")
        m1 = self._run_git("rev-parse", "HEAD")

        docs_file = self.repo / "docs/notes.md"
        docs_file.parent.mkdir(parents=True, exist_ok=True)
        docs_file.write_text("docs update\n", encoding="utf-8")
        self._run_git("add", "-A")
        self._run_git("commit", "-qm", "docs-only follow-up")
        m2 = self._run_git("rev-parse", "HEAD")

        output, paths = self._covered(
            m1,
            [
                {
                    "workflow_runs": [
                        {"event": "push", "head_branch": "main", "conclusion": "cancelled", "head_sha": m1},
                        {"event": "push", "head_branch": "main", "conclusion": "failure", "head_sha": m1},
                        {"event": "push", "head_branch": "main", "conclusion": "success", "head_sha": m0},
                    ]
                }
            ],
            extra_args=["--emit-verified-base", "--branch", "main"],
        )
        self.assertEqual(f"covered=false\nverified_base={m0}\n", output)
        self.assertEqual(1, len(paths))
        self.assertIn("event=push&branch=main&status=completed", paths[0])

        decision, _entries = ci_scope.evaluate_scope(
            self.repo,
            event="push",
            before=m0,
            head=m2,
            push_covered=False,
            lane="dotnet",
        )
        self.assertTrue(decision.windows_ros2_native)

    def test_verified_base_fails_closed_when_api_fails_or_no_green_ancestor(self) -> None:
        """Missing or failed verified_base lookups emit empty base so ci_scope fails closed."""
        native_file = self.repo / "Packages/dev.unity2foxglove.sdk/Runtime/NativeChange.cs"
        native_file.parent.mkdir(parents=True, exist_ok=True)
        native_file.write_text("class NativeChange {}\n", encoding="utf-8")
        self._run_git("add", "-A")
        self._run_git("commit", "-qm", "native change")
        m1 = self._run_git("rev-parse", "HEAD")

        for label, responses in (
            ("api error", [subprocess.CalledProcessError(1, "gh")]),
            ("only cancelled", [{"workflow_runs": [{"event": "push", "head_branch": "main", "conclusion": "cancelled", "head_sha": self.base}]}]),
            ("unrelated branch", [{"workflow_runs": [{"event": "push", "head_branch": "other", "conclusion": "success", "head_sha": self.base}]}]),
        ):
            with self.subTest(label):
                output, _paths = self._covered(
                    self.base,
                    responses,
                    extra_args=["--emit-verified-base", "--branch", "main"],
                )
                self.assertEqual("covered=false\nverified_base=\n", output)
                decision, _entries = ci_scope.evaluate_scope(
                    self.repo,
                    event="push",
                    before="",
                    head=m1,
                    push_covered=False,
                    lane="dotnet",
                )
                self.assertTrue(decision.windows_ros2_native)


if __name__ == "__main__":
    unittest.main()
