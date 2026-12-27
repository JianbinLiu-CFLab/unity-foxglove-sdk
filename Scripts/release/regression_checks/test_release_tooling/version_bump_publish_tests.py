# Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
# SPDX-License-Identifier: Apache-2.0

"""Regression tests for release --publish workflow gating, repo binding, and --verify CLI semantics."""

from __future__ import annotations

import contextlib
import io
import json
import subprocess
import sys
import tempfile
import unittest
from pathlib import Path
from unittest import mock

from .foundation import *


class VersionBumpSingleEntryTests(unittest.TestCase):
    """Verify post-merge --publish guards, workflow-scoped CI checks, and --verify errors."""

    def setUp(self) -> None:
        """Load a fresh bump_version module for each test."""
        self.bump_module = load_module("bump_version_single_entry_test", BUMP_VERSION_PATH)

    def _completed(self, stdout: str = "", stderr: str = "", returncode: int = 0) -> subprocess.CompletedProcess[str]:
        """Build a synthetic CompletedProcess for command mocking."""
        return subprocess.CompletedProcess(args=["mock"], returncode=returncode, stdout=stdout, stderr=stderr)

    def _make_release_tree(self, root: Path, notes_body: str = "# Unity2Foxglove v1.9.8 Release Notes\n\n- Ready.\n") -> Path:
        """Create minimal package manifest and release notes files for publish tests."""
        (root / "Packages/dev.unity2foxglove.sdk").mkdir(parents=True, exist_ok=True)
        (root / "Packages/dev.unity2foxglove.sdk/package.json").write_text(
            '{"name": "dev.unity2foxglove.sdk", "version": "1.9.8"}\n',
            encoding="utf-8",
        )
        notes = root / "docs/releases/RELEASE_NOTES_v1.9.8.md"
        notes.parent.mkdir(parents=True, exist_ok=True)
        notes.write_text(notes_body, encoding="utf-8")
        return notes

    def _green_workflow_response(self, joined: str, sha: str) -> subprocess.CompletedProcess[str] | None:
        """Return green main-push workflow runs and jobs responses for the 3 required workflows."""
        run_map = {
            "package-check.yml": (101, [{"id": 1001, "name": "check", "status": "completed", "conclusion": "success"}]),
            "dotnet-tests.yml": (
                102,
                [
                    {"id": 1002, "name": "test", "status": "completed", "conclusion": "success"},
                    {"id": 1003, "name": "analyzer-freshness", "status": "completed", "conclusion": "success"},
                ],
            ),
            "unity-compile.yml": (103, [{"id": 1004, "name": "unity-required", "status": "completed", "conclusion": "success"}]),
        }
        for workflow, (run_id, jobs) in run_map.items():
            if f"/actions/workflows/{workflow}/runs" in joined:
                return self._completed(
                    json.dumps(
                        {
                            "workflow_runs": [
                                {
                                    "id": run_id,
                                    "path": f".github/workflows/{workflow}",
                                    "event": "push",
                                    "head_branch": "main",
                                    "head_sha": sha,
                                    "status": "completed",
                                    "conclusion": "success",
                                }
                            ]
                        }
                    )
                )
            if f"/actions/runs/{run_id}/jobs" in joined:
                return self._completed(json.dumps({"jobs": jobs}))
        return None

    def test_publish_dry_run_validates_and_plans_without_mutating(self) -> None:
        """--publish --dry-run checks main, origin, CI, notes, and tags without mutating git or GitHub."""
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            self._make_release_tree(root)
            sha = "a" * 40
            commands: list[list[str]] = []

            def fake_run(cmd: list[str], **_kwargs) -> subprocess.CompletedProcess[str]:
                """Return deterministic git/gh responses for read-only preflight."""
                commands.append(cmd)
                joined = " ".join(cmd)
                if "rev-parse --abbrev-ref HEAD" in joined:
                    return self._completed("main\n")
                if "status --porcelain" in joined:
                    return self._completed("")
                if "fetch origin main" in joined:
                    return self._completed("")
                if "rev-parse HEAD" in joined or "rev-parse origin/main" in joined:
                    return self._completed(f"{sha}\n")
                if "gh repo view" in joined:
                    return self._completed("Brotarbeiter/unity-foxglove-sdk\n")
                if "remote get-url" in joined:
                    return self._completed("https://github.com/Brotarbeiter/unity-foxglove-sdk.git\n")
                wf_resp = self._green_workflow_response(joined, sha)
                if wf_resp is not None:
                    return wf_resp
                if "refs/tags/v1.9.8" in joined and "rev-parse" in joined:
                    return self._completed("", returncode=1)
                if "ls-remote --tags" in joined:
                    return self._completed("")
                if "gh release view" in joined:
                    return self._completed("", stderr="release not found", returncode=1)
                raise AssertionError(f"Unexpected command during dry-run: {cmd}")

            publisher = self.bump_module.ReleasePublisher(root, "1.9.8", "foxglove", dry_run=True)
            output = io.StringIO()
            with mock.patch.object(subprocess, "run", side_effect=fake_run), contextlib.redirect_stdout(output):
                self.assertEqual(0, publisher.run())

            text = output.getvalue()
            self.assertIn("[DRY-RUN]", text)
            self.assertIn("v1.9.8", text)
            self.assertFalse(any("tag -a" in " ".join(cmd) for cmd in commands))
            self.assertFalse(any("release create" in " ".join(cmd) for cmd in commands))

    def test_publish_rejects_workflow_dispatch_override_of_failed_main_push(self) -> None:
        """A manual workflow_dispatch run with higher id must not override a failed main push run."""
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            self._make_release_tree(root)
            sha = "b" * 40

            def fake_run(cmd: list[str], **_kwargs) -> subprocess.CompletedProcess[str]:
                """Return failed main push plus higher-id manual workflow_dispatch for unity-compile.yml."""
                joined = " ".join(cmd)
                if "/actions/workflows/unity-compile.yml/runs" in joined:
                    return self._completed(
                        json.dumps(
                            {
                                "workflow_runs": [
                                    {
                                        "id": 103,
                                        "path": ".github/workflows/unity-compile.yml",
                                        "event": "push",
                                        "head_branch": "main",
                                        "head_sha": sha,
                                        "status": "completed",
                                        "conclusion": "failure",
                                    },
                                    {
                                        "id": 999,
                                        "path": ".github/workflows/unity-compile.yml",
                                        "event": "workflow_dispatch",
                                        "head_branch": "main",
                                        "head_sha": sha,
                                        "status": "completed",
                                        "conclusion": "success",
                                    },
                                ]
                            }
                        )
                    )
                wf_resp = self._green_workflow_response(joined, sha)
                if wf_resp is not None:
                    return wf_resp
                raise AssertionError(f"Unexpected command: {cmd}")

            publisher = self.bump_module.ReleasePublisher(root, "1.9.8", "foxglove", dry_run=True, repo="owner/repo")
            with mock.patch.object(subprocess, "run", side_effect=fake_run):
                with self.assertRaisesRegex(ValueError, r"unity-compile\.yml#103=completed/failure"):
                    publisher._verify_required_ci_checks("owner/repo", sha)

    def test_publish_rejects_origin_repo_mismatch_and_parses_ssh_https(self) -> None:
        """Mismatched --repo vs git origin aborts before any CI or release call; SSH and HTTPS both parse."""
        parse = self.bump_module.parse_github_repo_from_remote_url
        self.assertEqual("Owner/Repo", parse("https://github.com/Owner/Repo.git"))
        self.assertEqual("Owner/Repo", parse("git@github.com:Owner/Repo.git"))
        self.assertEqual("Owner/Repo", parse("ssh://git@github.com/Owner/Repo"))
        self.assertIsNone(parse("https://example.invalid/Owner/Repo.git"))

        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            self._make_release_tree(root)
            sha = "c" * 40
            commands: list[list[str]] = []

            def fake_run(cmd: list[str], **_kwargs) -> subprocess.CompletedProcess[str]:
                """Return clean main whose origin points to repo A while --repo targets repo B."""
                commands.append(cmd)
                joined = " ".join(cmd)
                if "rev-parse --abbrev-ref HEAD" in joined:
                    return self._completed("main\n")
                if "status --porcelain" in joined:
                    return self._completed("")
                if "fetch origin main" in joined:
                    return self._completed("")
                if "rev-parse HEAD" in joined or "rev-parse origin/main" in joined:
                    return self._completed(f"{sha}\n")
                if "remote get-url" in joined:
                    if "--push" in cmd:
                        return self._completed("git@github.com:OrgB/wrong-push-target.git\n")
                    return self._completed("https://github.com/OrgA/repo-a.git\n")
                raise AssertionError(f"Should have aborted before running: {cmd}")

            publisher = self.bump_module.ReleasePublisher(root, "1.9.8", "foxglove", dry_run=False, repo="OrgA/repo-a")
            with mock.patch.object(subprocess, "run", side_effect=fake_run):
                with self.assertRaisesRegex(ValueError, "push URL points to 'OrgB/wrong-push-target'"):
                    publisher.run()
            self.assertFalse(any("gh" == cmd[0] for cmd in commands))

            git_repo = root / "real-git-remote"
            git_repo.mkdir()
            subprocess.run(["git", "init", "-q"], cwd=str(git_repo), check=True)
            subprocess.run(
                ["git", "remote", "add", "origin", "https://github.com/Brotarbeiter/unity-foxglove-sdk.git"],
                cwd=str(git_repo),
                check=True,
            )
            subprocess.run(
                ["git", "remote", "set-url", "--push", "origin", "git@github.com:OtherOrg/other-repo.git"],
                cwd=str(git_repo),
                check=True,
            )
            real_pub = self.bump_module.ReleasePublisher(
                git_repo, "1.9.8", "foxglove", dry_run=True, repo="Brotarbeiter/unity-foxglove-sdk"
            )
            with self.assertRaisesRegex(ValueError, "push URL points to 'OtherOrg/other-repo'"):
                real_pub._verify_origin_matches_repo("Brotarbeiter/unity-foxglove-sdk")

    def test_publish_rejects_stub_notes_and_bad_repo_slug(self) -> None:
        """Placeholder release notes and malformed --repo slugs fail closed."""
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            self._make_release_tree(root, "Replace this summary before publishing.\n")
            pub = self.bump_module.ReleasePublisher(root, "1.9.8", "foxglove", dry_run=True, repo="../evil/repo")
            with self.assertRaisesRegex(ValueError, "placeholder"):
                pub._resolve_release_notes()
            with self.assertRaisesRegex(ValueError, "Invalid GitHub repository slug"):
                pub._resolve_repo()

    def test_publish_executes_create_edit_and_rejects_mismatched_tag(self) -> None:
        """--publish creates new releases, edits existing ones idempotently, and rejects wrong-SHA tags."""
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            self._make_release_tree(root)
            sha = "d" * 40
            other_sha = "e" * 40
            commands: list[list[str]] = []

            def make_runner(*, existing_tag: bool, tag_sha: str, release_exists: bool):
                """Build a mocked subprocess runner for tag/release scenarios."""
                def fake_run(cmd: list[str], **_kwargs) -> subprocess.CompletedProcess[str]:
                    """Handle git and gh calls for one publish scenario."""
                    commands.append(cmd)
                    joined = " ".join(cmd)
                    if "rev-parse --abbrev-ref HEAD" in joined:
                        return self._completed("main\n")
                    if "status --porcelain" in joined:
                        return self._completed("")
                    if "fetch origin main" in joined:
                        return self._completed("")
                    if "rev-parse HEAD" in joined or "rev-parse origin/main" in joined:
                        return self._completed(f"{sha}\n")
                    if "gh repo view" in joined:
                        return self._completed("Brotarbeiter/unity-foxglove-sdk\n")
                    if "remote get-url" in joined:
                        return self._completed("https://github.com/Brotarbeiter/unity-foxglove-sdk.git\n")
                    wf_resp = self._green_workflow_response(joined, sha)
                    if wf_resp is not None:
                        return wf_resp
                    if "refs/tags/v1.9.8" in joined and "rev-parse" in joined:
                        return self._completed(f"{tag_sha}\n") if existing_tag else self._completed("", returncode=1)
                    if "ls-remote --tags" in joined:
                        return self._completed(f"{tag_sha}\trefs/tags/v1.9.8^{{}}\n") if existing_tag else self._completed("")
                    if "tag -a v1.9.8" in joined or "push origin refs/tags/v1.9.8" in joined:
                        return self._completed("")
                    if "gh release view" in joined:
                        return self._completed("v1.9.8\n") if release_exists else self._completed("", returncode=1)
                    if "gh release create v1.9.8" in joined or "gh release edit v1.9.8" in joined:
                        return self._completed("https://github.com/Brotarbeiter/unity-foxglove-sdk/releases/tag/v1.9.8\n")
                    raise AssertionError(f"Unexpected command: {cmd}")
                return fake_run

            publisher = self.bump_module.ReleasePublisher(root, "1.9.8", "foxglove", dry_run=False)
            with mock.patch.object(subprocess, "run", side_effect=make_runner(existing_tag=False, tag_sha=sha, release_exists=False)), contextlib.redirect_stdout(io.StringIO()):
                self.assertEqual(0, publisher.run())
            self.assertTrue(any("tag -a v1.9.8" in " ".join(c) for c in commands))
            self.assertTrue(any("release create v1.9.8" in " ".join(c) for c in commands))

            commands.clear()
            with mock.patch.object(subprocess, "run", side_effect=make_runner(existing_tag=True, tag_sha=sha, release_exists=True)), contextlib.redirect_stdout(io.StringIO()):
                self.assertEqual(0, publisher.run())
            self.assertFalse(any("tag -a" in " ".join(c) for c in commands))
            self.assertTrue(any("release edit v1.9.8" in " ".join(c) for c in commands))

            with mock.patch.object(subprocess, "run", side_effect=make_runner(existing_tag=True, tag_sha=other_sha, release_exists=False)):
                with self.assertRaisesRegex(ValueError, "Local tag 'v1.9.8' points to"):
                    publisher.run()

    def test_cli_verify_failure_reports_updated_files_not_nothing_changed(self) -> None:
        """When bump succeeds and --verify fails, CLI must not claim 'Nothing was changed.'."""
        with (
            mock.patch.object(sys, "argv", ["bump_version.py", "1.9.8", "--date", "2026-12-27", "--verify"]),
            mock.patch.object(self.bump_module, "resolve_repo_root", return_value=ROOT),
            mock.patch.object(self.bump_module.VersionBump, "run", return_value=0),
            mock.patch.object(self.bump_module, "run_release_verification", side_effect=ValueError("validator red")),
        ):
            with self.assertRaises(SystemExit) as context:
                self.bump_module.main()

        message = str(context.exception)
        self.assertIn("Version files were updated, but local verification failed", message)
        self.assertIn("Do not tag or publish until fixed", message)
        self.assertNotIn("Nothing was changed", message)


VersionBumpSingleEntryTests.__module__ = "Scripts.release.regression_checks.test_release_tooling"

__all__ = ["VersionBumpSingleEntryTests"]
