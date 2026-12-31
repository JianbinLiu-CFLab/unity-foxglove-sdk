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

    def test_reusable_job_can_supply_evidence_under_its_qualified_name(self) -> None:
        """The legacy and qualified check names must match exactly and have passed."""
        self._merge_feature()
        qualified_name = f"{JOB} / Jazzy xUnit"
        for name, conclusion, expected in (
            (JOB, "success", "true"),
            (qualified_name, "success", "true"),
            (qualified_name, "skipped", "false"),
            (f"unrelated / {qualified_name}", "success", "false"),
        ):
            with self.subTest(name=name, conclusion=conclusion):
                output, _ = self._covered(self.base, [
                    {"workflow_runs": [{"id": 7}]},
                    {"jobs": [{"name": name, "conclusion": conclusion}]},
                ], extra_args=["--job", qualified_name])
                self.assertEqual(f"covered={expected}\n", output)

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

    def test_cancelled_duplicate_pr_run_falls_back_only_past_cancelled_runs(self) -> None:
        """A cancelled run may fall back only when its target job did not fail or stall."""
        self._merge_feature()
        passed = {"jobs": [{"name": JOB, "conclusion": "success"}]}
        failed = {"jobs": [{"name": JOB, "conclusion": "failure"}]}
        timed_out = {"jobs": [{"name": JOB, "conclusion": "timed_out"}]}
        cancelled_job = {"jobs": [{"name": JOB, "conclusion": "cancelled"}]}
        skipped_job = {"jobs": [{"name": JOB, "conclusion": "skipped"}]}
        absent_job = {"jobs": [{"name": "other", "conclusion": "failure"}]}
        unknown_job = {"jobs": [{"name": JOB, "conclusion": "neutral"}]}
        incomplete_job = {"jobs": [{"name": JOB, "conclusion": None}]}
        for label, runs, job_responses, expected in (
            (
                "cancelled with absent target job ahead of pass",
                [
                    {"id": 9, "status": "completed", "conclusion": "cancelled"},
                    {"id": 8, "status": "completed", "conclusion": "success"},
                ],
                [absent_job, passed],
                "true",
            ),
            (
                "cancelled with cancelled target job ahead of pass",
                [
                    {"id": 9, "status": "completed", "conclusion": "cancelled"},
                    {"id": 8, "status": "completed", "conclusion": "success"},
                ],
                [cancelled_job, passed],
                "true",
            ),
            (
                "cancelled with skipped target job ahead of pass",
                [
                    {"id": 9, "status": "completed", "conclusion": "cancelled"},
                    {"id": 8, "status": "completed", "conclusion": "success"},
                ],
                [skipped_job, passed],
                "true",
            ),
            (
                "cancelled with passing target job reuses pass",
                [
                    {"id": 9, "status": "completed", "conclusion": "cancelled"},
                    {"id": 8, "status": "completed", "conclusion": "failure"},
                ],
                [passed],
                "true",
            ),
            (
                "cancelled with failed target job blocks fallback",
                [
                    {"id": 9, "status": "completed", "conclusion": "cancelled"},
                    {"id": 8, "status": "completed", "conclusion": "success"},
                ],
                [failed],
                "false",
            ),
            (
                "cancelled with timed_out target job blocks fallback",
                [
                    {"id": 9, "status": "completed", "conclusion": "cancelled"},
                    {"id": 8, "status": "completed", "conclusion": "success"},
                ],
                [timed_out],
                "false",
            ),
            (
                "cancelled with unknown target job blocks fallback",
                [
                    {"id": 9, "status": "completed", "conclusion": "cancelled"},
                    {"id": 8, "status": "completed", "conclusion": "success"},
                ],
                [unknown_job],
                "false",
            ),
            (
                "cancelled with incomplete target job blocks fallback",
                [
                    {"id": 9, "status": "completed", "conclusion": "cancelled"},
                    {"id": 8, "status": "completed", "conclusion": "success"},
                ],
                [incomplete_job],
                "false",
            ),
            (
                "cancelled jobs lookup error fails closed",
                [
                    {"id": 9, "status": "completed", "conclusion": "cancelled"},
                    {"id": 8, "status": "completed", "conclusion": "success"},
                ],
                [subprocess.CalledProcessError(1, "gh")],
                "false",
            ),
            (
                "failed newer run ahead of pass",
                [
                    {"id": 9, "status": "completed", "conclusion": "failure"},
                    {"id": 8, "status": "completed", "conclusion": "success"},
                ],
                [failed],
                "false",
            ),
            (
                "in-progress newer run ahead of pass",
                [
                    {"id": 9, "status": "in_progress", "conclusion": None},
                    {"id": 8, "status": "completed", "conclusion": "success"},
                ],
                [],
                "false",
            ),
            (
                "only cancelled run with skipped job",
                [{"id": 9, "status": "completed", "conclusion": "cancelled"}],
                [skipped_job],
                "false",
            ),
        ):
            with self.subTest(label=label):
                output, paths = self._covered(self.base, [{"workflow_runs": runs}, *job_responses])
                self.assertEqual(f"covered={expected}\n", output)
                if label in {
                    "cancelled with failed target job blocks fallback",
                    "cancelled with timed_out target job blocks fallback",
                    "cancelled with unknown target job blocks fallback",
                    "cancelled with incomplete target job blocks fallback",
                }:
                    self.assertEqual(2, len(paths))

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
        native_file = self.repo / "Packages/backends/dev.terun.foxglove/Runtime/NativeChange.cs"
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
                        {"id": 102, "event": "push", "head_branch": "main", "conclusion": "cancelled", "head_sha": m1},
                        {"id": 101, "event": "push", "head_branch": "main", "conclusion": "failure", "head_sha": m1},
                        {"id": 100, "event": "push", "head_branch": "main", "conclusion": "success", "head_sha": m0},
                    ]
                },
                {"jobs": [{"name": JOB, "conclusion": "success"}]},
            ],
            extra_args=["--emit-verified-base", "--branch", "main"],
        )
        self.assertEqual(f"covered=false\nverified_base={m0}\n", output)
        self.assertEqual(2, len(paths))
        self.assertIn("event=push&branch=main&status=completed", paths[0])
        self.assertIn("/actions/runs/100/jobs", paths[1])

        decision, _entries = ci_scope.evaluate_scope(
            self.repo,
            event="push",
            before=m0,
            head=m2,
            push_covered=False,
            lane="dotnet",
        )
        self.assertTrue(decision.windows_ros2_native)

    def test_successful_push_with_required_but_skipped_native_does_not_advance_verified_base(self) -> None:
        """A green push run where the target job was skipped (e.g. runner disabled) must not advance verified_base."""
        m0 = self.base
        # M1: native change merged while runner disabled -> push workflow succeeded, target job skipped.
        self._run_git("switch", "-qc", "native-disabled")
        native_file = self.repo / "Packages/backends/dev.terun.foxglove/Runtime/NativeChange.cs"
        native_file.parent.mkdir(parents=True, exist_ok=True)
        native_file.write_text("class NativeChange {}\n", encoding="utf-8")
        self._run_git("add", "-A")
        self._run_git("commit", "-qm", "native change while runner disabled")
        self._run_git("switch", "-q", "main")
        self._run_git("merge", "-q", "--no-ff", "-m", "Merge native-disabled", "native-disabled")
        m1 = self._run_git("rev-parse", "HEAD")

        # M2: docs-only commit while runner still disabled -> workflow succeeded, target job skipped.
        docs2 = self.repo / "docs/m2.md"
        docs2.parent.mkdir(parents=True, exist_ok=True)
        docs2.write_text("m2\n", encoding="utf-8")
        self._run_git("add", "-A")
        self._run_git("commit", "-qm", "docs m2")
        m2 = self._run_git("rev-parse", "HEAD")

        # M3: docs-only commit after runner re-enabled -> must still see M1 native debt via M0..M3.
        docs3 = self.repo / "docs/m3.md"
        docs3.write_text("m3\n", encoding="utf-8")
        self._run_git("add", "-A")
        self._run_git("commit", "-qm", "docs m3")
        m3 = self._run_git("rev-parse", "HEAD")

        output, _paths = self._covered(
            m2,
            [
                {
                    "workflow_runs": [
                        {"id": 202, "event": "push", "head_branch": "main", "conclusion": "success", "head_sha": m2},
                        {"id": 201, "event": "push", "head_branch": "main", "conclusion": "success", "head_sha": m1},
                        {"id": 200, "event": "push", "head_branch": "main", "conclusion": "success", "head_sha": m0},
                    ]
                },
                {"jobs": [{"name": JOB, "conclusion": "skipped"}]},
                {"jobs": [{"name": JOB, "conclusion": "skipped"}]},
                {"workflow_runs": [{"id": 301}]},
                {"jobs": [{"name": JOB, "conclusion": "skipped"}]},
                {"jobs": [{"name": JOB, "conclusion": "success"}]},
            ],
            extra_args=["--emit-verified-base", "--branch", "main"],
        )
        self.assertEqual(f"covered=false\nverified_base={m0}\n", output)

        decision, _entries = ci_scope.evaluate_scope(
            self.repo,
            event="push",
            before=m0,
            head=m3,
            push_covered=False,
            lane="dotnet",
        )
        self.assertTrue(decision.windows_ros2_native)

    def test_verified_base_advances_for_push_covered_by_passing_pr_native_job(self) -> None:
        """A merged PR whose pull_request run passed the target job legitimately advances verified_base."""
        self._run_git("switch", "-qc", "native-tested")
        native_file = self.repo / "Packages/backends/dev.terun.foxglove/Runtime/NativeTested.cs"
        native_file.parent.mkdir(parents=True, exist_ok=True)
        native_file.write_text("class NativeTested {}\n", encoding="utf-8")
        self._run_git("add", "-A")
        self._run_git("commit", "-qm", "native tested on PR")
        self._run_git("switch", "-q", "main")
        self._run_git("merge", "-q", "--no-ff", "-m", "Merge native-tested", "native-tested")
        m1 = self._run_git("rev-parse", "HEAD")

        docs = self.repo / "docs/after-tested.md"
        docs.parent.mkdir(parents=True, exist_ok=True)
        docs.write_text("docs\n", encoding="utf-8")
        self._run_git("add", "-A")
        self._run_git("commit", "-qm", "docs after tested native PR")
        m2 = self._run_git("rev-parse", "HEAD")

        output, _paths = self._covered(
            m1,
            [
                {
                    "workflow_runs": [
                        {"id": 401, "event": "push", "head_branch": "main", "conclusion": "success", "head_sha": m1},
                    ]
                },
                {"jobs": [{"name": JOB, "conclusion": "skipped"}]},
                {"workflow_runs": [{"id": 501}]},
                {"jobs": [{"name": JOB, "conclusion": "success"}]},
            ],
            extra_args=["--emit-verified-base", "--branch", "main"],
        )
        self.assertEqual(f"covered=false\nverified_base={m1}\n", output)

        decision, _entries = ci_scope.evaluate_scope(
            self.repo,
            event="push",
            before=m1,
            head=m2,
            push_covered=False,
            lane="dotnet",
        )
        self.assertFalse(decision.windows_ros2_native)

    def test_verified_base_fails_closed_when_api_fails_or_no_green_ancestor(self) -> None:
        """Missing or failed verified_base lookups emit empty base so ci_scope fails closed."""
        native_file = self.repo / "Packages/backends/dev.terun.foxglove/Runtime/NativeChange.cs"
        native_file.parent.mkdir(parents=True, exist_ok=True)
        native_file.write_text("class NativeChange {}\n", encoding="utf-8")
        self._run_git("add", "-A")
        self._run_git("commit", "-qm", "native change")
        m1 = self._run_git("rev-parse", "HEAD")

        for label, responses in (
            ("api error", [subprocess.CalledProcessError(1, "gh")]),
            ("only cancelled", [{"workflow_runs": [{"id": 1, "event": "push", "head_branch": "main", "conclusion": "cancelled", "head_sha": self.base}]}]),
            ("unrelated branch", [{"workflow_runs": [{"id": 2, "event": "push", "head_branch": "other", "conclusion": "success", "head_sha": self.base}]}]),
            ("skipped job only", [{"workflow_runs": [{"id": 3, "event": "push", "head_branch": "main", "conclusion": "success", "head_sha": self.base}]}, {"jobs": [{"name": JOB, "conclusion": "skipped"}]}]),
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

    def test_unity_same_tree_reuse_cannot_skip_unverified_main_debt(self) -> None:
        """Readiness of a docs PR cannot certify Unity changes from a cancelled or failed push."""
        m0 = self.base
        self._run_git("switch", "-qc", "unity-change")
        (self.repo / "Unity2Foxglove/Assets").mkdir(parents=True)
        self._commit_file("Unity2Foxglove/Assets/RuntimeChange.cs")
        self._run_git("switch", "-q", "main")
        self._run_git("merge", "-q", "--no-ff", "-m", "Merge Unity change", "unity-change")
        m1 = self._run_git("rev-parse", "HEAD")
        self._run_git("switch", "-qc", "docs-followup")
        (self.repo / "docs").mkdir()
        self._commit_file("docs/notes.md")
        self._run_git("switch", "-q", "main")
        self._run_git("merge", "-q", "--no-ff", "-m", "Merge docs", "docs-followup")
        m2 = self._run_git("rev-parse", "HEAD")

        passed = {"jobs": [{"name": JOB, "conclusion": "success"}]}
        base_run = {"id": 100, "event": "push", "head_branch": "main", "conclusion": "success", "head_sha": m0}
        change_run = {"id": 101, "event": "push", "head_branch": "main", "head_sha": m1}
        for label, history, expected_base, expected_covered in (
            ("cancelled", [{"workflow_runs": [change_run | {"conclusion": "cancelled"}, base_run]}, passed], m0, False),
            ("runner disabled", [{"workflow_runs": [change_run | {"conclusion": "failure"}, base_run]}, passed], m0, False),
            ("missing push gate", [{"workflow_runs": [change_run | {"conclusion": "success"}, base_run]},
                                   {"jobs": []}, passed], m0, False),
            ("verified prior merge", [{"workflow_runs": [change_run | {"conclusion": "success"}, base_run]}, passed],
             m2, True),
            ("no ancestor", [{"workflow_runs": []}], "", False),
            ("API failure", [subprocess.CalledProcessError(1, "gh")], "", False),
        ):
            with self.subTest(label=label):
                output, _ = self._covered(
                    m1, [{"workflow_runs": [{"id": 207}]}, passed, *history],
                    extra_args=["--emit-verified-base", "--require-verified-parent", "--branch", "main"],
                )
                self.assertEqual(f"covered={str(expected_covered).lower()}\nverified_base={expected_base}\n", output)
                decision, _ = ci_scope.evaluate_scope(
                    self.repo, event="push", before=expected_base, head=m2, push_covered=expected_covered, lane="unity",
                )
                self.assertEqual(not expected_covered, decision.unity_required)


if __name__ == "__main__":
    unittest.main()
