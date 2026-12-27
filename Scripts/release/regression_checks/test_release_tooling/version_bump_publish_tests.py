# Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
# SPDX-License-Identifier: Apache-2.0

"""Regression tests for single-entry release preparation, sample moves, and publishing."""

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
    """Verify sample directory moves, install URL pinning, release notes, and publishing."""

    def setUp(self) -> None:
        """Load a fresh bump_version module for each test."""
        self.bump_module = load_module("bump_version_single_entry_test", BUMP_VERSION_PATH)

    def _completed(self, stdout: str = "", stderr: str = "", returncode: int = 0) -> subprocess.CompletedProcess[str]:
        """Build a synthetic CompletedProcess for command mocking."""
        return subprocess.CompletedProcess(args=["mock"], returncode=returncode, stdout=stdout, stderr=stderr)

    def test_move_imported_sample_directory_dry_run_and_apply_preserves_guid(self) -> None:
        """Sample folder and folder .meta move atomically while keeping the exact GUID."""
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            samples = root / "Unity2Foxglove/Assets/Samples/Unity2Foxglove SDK"
            old_dir = samples / "1.9.7/Virtual LiDAR Maze Demo"
            old_dir.mkdir(parents=True, exist_ok=True)
            (old_dir / "Sample.cs").write_text("// sample\n", encoding="utf-8")
            old_meta = samples / "1.9.7.meta"
            meta_bytes = b"fileFormatVersion: 2\nguid: 0123456789abcdef0123456789abcdef\nfolderAsset: yes\n"
            old_meta.write_bytes(meta_bytes)

            dry_bump = self.bump_module.VersionBump(root, "1.9.8", "2026-12-27", True)
            dry_bump.move_imported_sample_directory("1.9.7")
            self.assertTrue((samples / "1.9.7").is_dir())
            self.assertTrue(old_meta.is_file())
            self.assertFalse((samples / "1.9.8").exists())
            self.assertEqual(
                {
                    "Unity2Foxglove/Assets/Samples/Unity2Foxglove SDK/1.9.8",
                    "Unity2Foxglove/Assets/Samples/Unity2Foxglove SDK/1.9.8.meta",
                },
                {dry_bump.rel(change.path) for change in dry_bump.changes},
            )

            real_bump = self.bump_module.VersionBump(root, "1.9.8", "2026-12-27", False)
            real_bump.move_imported_sample_directory("1.9.7")
            self.assertFalse((samples / "1.9.7").exists())
            self.assertFalse(old_meta.exists())
            self.assertTrue((samples / "1.9.8/Virtual LiDAR Maze Demo/Sample.cs").is_file())
            self.assertEqual(meta_bytes, (samples / "1.9.8.meta").read_bytes())

    def test_move_imported_sample_directory_rolls_back_on_later_failure(self) -> None:
        """A later bump failure must restore both the moved sample folder and its .meta."""
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            samples = root / "Unity2Foxglove/Assets/Samples/Unity2Foxglove SDK"
            (samples / "1.9.7/Virtual LiDAR Maze Demo").mkdir(parents=True, exist_ok=True)
            (samples / "1.9.7.meta").write_text("guid: abc\n", encoding="utf-8")

            bump = self.bump_module.VersionBump(root, "1.9.8", "2026-12-27", False)
            bump.move_imported_sample_directory("1.9.7")
            self.assertTrue((samples / "1.9.8").is_dir())
            bump._restore_on_failure()
            self.assertTrue((samples / "1.9.7/Virtual LiDAR Maze Demo").is_dir())
            self.assertTrue((samples / "1.9.7.meta").is_file())
            self.assertFalse((samples / "1.9.8").exists())
            self.assertFalse((samples / "1.9.8.meta").exists())

    def test_move_imported_sample_directory_rejects_duplicate_versions(self) -> None:
        """Fail closed when both old and new sample version directories exist."""
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            samples = root / "Unity2Foxglove/Assets/Samples/Unity2Foxglove SDK"
            (samples / "1.9.7").mkdir(parents=True, exist_ok=True)
            (samples / "1.9.7.meta").write_text("guid: a\n", encoding="utf-8")
            (samples / "1.9.8").mkdir(parents=True, exist_ok=True)
            (samples / "1.9.8.meta").write_text("guid: b\n", encoding="utf-8")

            bump = self.bump_module.VersionBump(root, "1.9.8", "2026-12-27", False)
            with self.assertRaisesRegex(ValueError, "Both old and target sample"):
                bump.move_imported_sample_directory("1.9.7")

    def test_update_install_doc_urls_pins_unpinned_and_updates_existing_tags(self) -> None:
        """Root README and EN/ZH/DE install docs pin and rotate #vX.Y.Z Git URLs."""
        base_url = "https://github.com/JianbinLiu-CFLab/unity-foxglove-sdk.git?path=/Packages/dev.unity2foxglove.sdk"
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            doc_paths = [root / rel for rel in self.bump_module.SDK_INSTALL_URL_DOC_PATHS]
            for path in doc_paths:
                path.parent.mkdir(parents=True, exist_ok=True)
                path.write_text(f"Install via:\n\n```text\n{base_url}\n```\n", encoding="utf-8")

            first = self.bump_module.VersionBump(root, "1.9.8", "2026-12-27", False)
            first.update_install_doc_urls()
            for path in doc_paths:
                self.assertIn(f"{base_url}#v1.9.8\n", path.read_text(encoding="utf-8"))

            second = self.bump_module.VersionBump(root, "1.9.9", "2027-01-10", False)
            second.update_install_doc_urls()
            for path in doc_paths:
                text = path.read_text(encoding="utf-8")
                self.assertIn(f"{base_url}#v1.9.9\n", text)
                self.assertNotIn("#v1.9.8", text)

    def test_create_release_notes_populates_from_promoted_changelog(self) -> None:
        """Non-empty Unreleased changelog notes populate RELEASE_NOTES without stub text."""
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            changelog = root / "CHANGELOG.md"
            changelog.write_text(
                "# Changelog\n\n---\n\n## Unreleased\n\n"
                "### Fixed\n\n- Fixed 64 MiB bridge sidecar limit.\n\n"
                "## 1.9.7 - 2026-11-02\n\n- Old.\n",
                encoding="utf-8",
            )

            bump = self.bump_module.VersionBump(root, "1.9.8", "2026-12-27", False)
            bump.update_changelog()
            bump.create_release_notes()

            notes_path = root / "docs/releases/RELEASE_NOTES_v1.9.8.md"
            self.assertTrue(notes_path.is_file())
            notes = notes_path.read_text(encoding="utf-8")
            self.assertIn("# Unity2Foxglove v1.9.8 Release Notes", notes)
            self.assertIn("Release date: 2026-12-27", notes)
            self.assertIn("dev.unity2foxglove.sdk#v1.9.8", notes)
            self.assertIn("Fixed 64 MiB bridge sidecar limit.", notes)
            self.assertNotIn("Replace this summary", notes)

    def test_publish_dry_run_validates_and_plans_without_mutating(self) -> None:
        """--publish --dry-run checks main, CI, notes, and tags without mutating git or GitHub."""
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            (root / "Packages/dev.unity2foxglove.sdk").mkdir(parents=True, exist_ok=True)
            (root / "Packages/dev.unity2foxglove.sdk/package.json").write_text(
                '{"name": "dev.unity2foxglove.sdk", "version": "1.9.8"}\n',
                encoding="utf-8",
            )
            (root / "docs/releases").mkdir(parents=True, exist_ok=True)
            (root / "docs/releases/RELEASE_NOTES_v1.9.8.md").write_text(
                "# Unity2Foxglove v1.9.8 Release Notes\n\nRelease date: 2026-12-27\n\n## Highlights\n\n- Real fix.\n",
                encoding="utf-8",
            )

            sha = "a" * 40
            checks_json = json.dumps(
                {
                    "check_runs": [
                        {"name": "check", "status": "completed", "conclusion": "success"},
                        {"name": "test", "status": "completed", "conclusion": "success"},
                        {"name": "analyzer-freshness", "status": "completed", "conclusion": "success"},
                        {"name": "unity-required", "status": "completed", "conclusion": "success"},
                    ]
                }
            )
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
                    return self._completed("JianbinLiu-CFLab/unity-foxglove-sdk\n")
                if "check-runs" in joined:
                    return self._completed(checks_json)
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

    def test_publish_rejects_stub_release_notes_and_pending_ci(self) -> None:
        """Publishing must fail closed when release notes are a stub or required CI is not green."""
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            (root / "Packages/dev.unity2foxglove.sdk").mkdir(parents=True, exist_ok=True)
            (root / "Packages/dev.unity2foxglove.sdk/package.json").write_text(
                '{"name": "dev.unity2foxglove.sdk", "version": "1.9.8"}\n',
                encoding="utf-8",
            )
            notes = root / "docs/releases/RELEASE_NOTES_v1.9.8.md"
            notes.parent.mkdir(parents=True, exist_ok=True)
            notes.write_text("Replace this summary before publishing.\n", encoding="utf-8")

            sha = "b" * 40

            def fake_run(cmd: list[str], **_kwargs) -> subprocess.CompletedProcess[str]:
                """Return clean main checkout with one pending CI check."""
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
                    return self._completed("JianbinLiu-CFLab/unity-foxglove-sdk\n")
                if "check-runs" in joined:
                    return self._completed(
                        json.dumps(
                            {
                                "check_runs": [
                                    {"name": "check", "status": "completed", "conclusion": "success"},
                                    {"name": "test", "status": "in_progress", "conclusion": None},
                                    {"name": "analyzer-freshness", "status": "completed", "conclusion": "success"},
                                    {"name": "unity-required", "status": "completed", "conclusion": "success"},
                                ]
                            }
                        )
                    )
                raise AssertionError(f"Unexpected command: {cmd}")

            publisher = self.bump_module.ReleasePublisher(root, "1.9.8", "foxglove", dry_run=True)
            with mock.patch.object(subprocess, "run", side_effect=fake_run):
                with self.assertRaisesRegex(ValueError, "placeholder"):
                    publisher.run()

            notes.write_text("# Unity2Foxglove v1.9.8 Release Notes\n\n- Ready.\n", encoding="utf-8")
            with mock.patch.object(subprocess, "run", side_effect=fake_run):
                with self.assertRaisesRegex(ValueError, "Required CI check"):
                    publisher.run()

    def test_publish_executes_tag_push_and_release_create_or_edit(self) -> None:
        """--publish creates and pushes an annotated tag and creates or updates the GitHub release."""
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            (root / "Packages/dev.unity2foxglove.sdk").mkdir(parents=True, exist_ok=True)
            (root / "Packages/dev.unity2foxglove.sdk/package.json").write_text(
                '{"name": "dev.unity2foxglove.sdk", "version": "1.9.8"}\n',
                encoding="utf-8",
            )
            notes = root / "docs/releases/RELEASE_NOTES_v1.9.8.md"
            notes.parent.mkdir(parents=True, exist_ok=True)
            notes.write_text("# Unity2Foxglove v1.9.8 Release Notes\n\n- Final notes.\n", encoding="utf-8")

            sha = "c" * 40
            checks_json = json.dumps(
                {
                    "check_runs": [
                        {"name": "check", "status": "completed", "conclusion": "success"},
                        {"name": "test", "status": "completed", "conclusion": "success"},
                        {"name": "analyzer-freshness", "status": "completed", "conclusion": "success"},
                        {"name": "unity-required", "status": "completed", "conclusion": "success"},
                    ]
                }
            )
            commands: list[list[str]] = []

            def fake_run(cmd: list[str], **_kwargs) -> subprocess.CompletedProcess[str]:
                """Simulate clean tag creation and GitHub release creation."""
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
                    return self._completed("JianbinLiu-CFLab/unity-foxglove-sdk\n")
                if "check-runs" in joined:
                    return self._completed(checks_json)
                if "refs/tags/v1.9.8" in joined and "rev-parse" in joined:
                    return self._completed("", returncode=1)
                if "ls-remote --tags" in joined:
                    return self._completed("")
                if "tag -a v1.9.8" in joined:
                    return self._completed("")
                if "push origin refs/tags/v1.9.8" in joined:
                    return self._completed("")
                if "gh release view" in joined:
                    return self._completed("", stderr="release not found", returncode=1)
                if "gh release create v1.9.8" in joined:
                    return self._completed("https://github.com/JianbinLiu-CFLab/unity-foxglove-sdk/releases/tag/v1.9.8\n")
                raise AssertionError(f"Unexpected command: {cmd}")

            publisher = self.bump_module.ReleasePublisher(root, "1.9.8", "foxglove", dry_run=False)
            output = io.StringIO()
            with mock.patch.object(subprocess, "run", side_effect=fake_run), contextlib.redirect_stdout(output):
                self.assertEqual(0, publisher.run())

            self.assertTrue(any("tag -a v1.9.8" in " ".join(cmd) for cmd in commands))
            self.assertTrue(any("push origin refs/tags/v1.9.8" in " ".join(cmd) for cmd in commands))
            self.assertTrue(any("release create v1.9.8" in " ".join(cmd) for cmd in commands))
            self.assertIn("releases/tag/v1.9.8", output.getvalue())

    def test_publish_updates_existing_release_and_rejects_mismatched_tag(self) -> None:
        """An existing tag on HEAD edits the GitHub release idempotently; a tag on another commit fails closed."""
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            (root / "Packages/dev.unity2foxglove.sdk").mkdir(parents=True, exist_ok=True)
            (root / "Packages/dev.unity2foxglove.sdk/package.json").write_text(
                '{"name": "dev.unity2foxglove.sdk", "version": "1.9.8"}\n',
                encoding="utf-8",
            )
            notes = root / "docs/releases/RELEASE_NOTES_v1.9.8.md"
            notes.parent.mkdir(parents=True, exist_ok=True)
            notes.write_text("# Unity2Foxglove v1.9.8 Release Notes\n\n- Updated notes.\n", encoding="utf-8")

            sha = "d" * 40
            other_sha = "e" * 40
            checks_json = json.dumps(
                {
                    "check_runs": [
                        {"name": "check", "status": "completed", "conclusion": "success"},
                        {"name": "test", "status": "completed", "conclusion": "success"},
                        {"name": "analyzer-freshness", "status": "completed", "conclusion": "success"},
                        {"name": "unity-required", "status": "completed", "conclusion": "success"},
                    ]
                }
            )
            commands: list[list[str]] = []

            def fake_existing(cmd: list[str], **_kwargs) -> subprocess.CompletedProcess[str]:
                """Simulate an existing tag on HEAD and an existing GitHub release."""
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
                    return self._completed("JianbinLiu-CFLab/unity-foxglove-sdk\n")
                if "check-runs" in joined:
                    return self._completed(checks_json)
                if "refs/tags/v1.9.8" in joined and "rev-parse" in joined:
                    return self._completed(f"{sha}\n")
                if "ls-remote --tags" in joined:
                    return self._completed(f"{sha}\trefs/tags/v1.9.8^{{}}\n")
                if "gh release view" in joined:
                    return self._completed("v1.9.8\n")
                if "gh release edit v1.9.8" in joined:
                    return self._completed("https://github.com/JianbinLiu-CFLab/unity-foxglove-sdk/releases/tag/v1.9.8\n")
                raise AssertionError(f"Unexpected command: {cmd}")

            publisher = self.bump_module.ReleasePublisher(root, "1.9.8", "foxglove", dry_run=False)
            with mock.patch.object(subprocess, "run", side_effect=fake_existing), contextlib.redirect_stdout(io.StringIO()):
                self.assertEqual(0, publisher.run())
            self.assertTrue(any("release edit v1.9.8" in " ".join(cmd) for cmd in commands))
            self.assertFalse(any("tag -a" in " ".join(cmd) for cmd in commands))

            def fake_mismatch(cmd: list[str], **_kwargs) -> subprocess.CompletedProcess[str]:
                """Return a tag pointing to a different commit than HEAD."""
                joined = " ".join(cmd)
                if "refs/tags/v1.9.8" in joined and "rev-parse" in joined:
                    return self._completed(f"{other_sha}\n")
                return fake_existing(cmd)

            with mock.patch.object(subprocess, "run", side_effect=fake_mismatch):
                with self.assertRaisesRegex(ValueError, "Local tag 'v1.9.8' points to"):
                    publisher.run()

    def test_publish_selects_latest_check_run_by_id_and_rejects_bad_repo(self) -> None:
        """Check-run selection uses the highest check-run id even when API returns older failures later."""
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            bad_pub = self.bump_module.ReleasePublisher(root, "1.9.8", "foxglove", dry_run=True, repo="../evil/repo")
            with self.assertRaisesRegex(ValueError, "Invalid GitHub repository slug"):
                bad_pub._resolve_repo()

            checks_json = json.dumps(
                {
                    "check_runs": [
                        {"id": 200, "name": "test", "status": "completed", "conclusion": "success"},
                        {"id": 100, "name": "test", "status": "completed", "conclusion": "failure"},
                        {"id": 201, "name": "check", "status": "completed", "conclusion": "success"},
                        {"id": 202, "name": "analyzer-freshness", "status": "completed", "conclusion": "success"},
                        {"id": 203, "name": "unity-required", "status": "completed", "conclusion": "success"},
                    ]
                }
            )
            pub = self.bump_module.ReleasePublisher(root, "1.9.8", "foxglove", dry_run=True, repo="owner/repo")
            with mock.patch.object(subprocess, "run", return_value=self._completed(checks_json)):
                pub._verify_required_ci_checks("owner/repo", "f" * 40)


VersionBumpSingleEntryTests.__module__ = "Scripts.release.regression_checks.test_release_tooling"

__all__ = ["VersionBumpSingleEntryTests"]
