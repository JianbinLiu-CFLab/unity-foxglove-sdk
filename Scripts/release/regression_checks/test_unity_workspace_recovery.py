#!/usr/bin/env python3
# Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
# SPDX-License-Identifier: Apache-2.0

"""Behavioral tests for persistent Unity distro workspace recovery."""

from __future__ import annotations

import importlib.util
import json
from pathlib import Path
import re
import shutil
import subprocess
import sys
import tempfile
import unittest
from unittest import mock

from Scripts.release.regression_checks.test_release_tooling.foundation import ROOT


SCRIPT = ROOT / "Scripts/release/restore_unity_distro_workspace.py"


class UnityWorkspaceRecoveryTests(unittest.TestCase):
    """Verify cancellation-safe Unity distro workspace recovery."""

    def _run(self, workspace: Path, *arguments: str) -> subprocess.CompletedProcess[str]:
        """Run the recovery CLI against a filesystem fixture."""
        return subprocess.run(
            [sys.executable, "-B", str(SCRIPT), "--workspace", str(workspace), *arguments],
            capture_output=True,
            text=True,
            check=False,
            timeout=30,
        )

    def _workspace(self, with_caches: bool = True) -> tuple[tempfile.TemporaryDirectory[str], Path]:
        """Create a disposable Unity project with distinct cache markers."""
        temporary = tempfile.TemporaryDirectory()
        workspace = Path(temporary.name)
        project = workspace / "Unity2Foxglove"
        packages = project / "Packages"
        packages.mkdir(parents=True)
        (packages / "manifest.json").write_text("head-manifest", encoding="utf-8")
        (packages / "packages-lock.json").write_text("head-lock", encoding="utf-8")
        if with_caches:
            for name, value in (
                ("Library", "canonical"),
                ("Library-jazzy", "jazzy"),
                ("Library-humble", "humble"),
            ):
                directory = project / name
                directory.mkdir()
                (directory / "marker.txt").write_text(value, encoding="utf-8")
        return temporary, workspace

    def _marker(self, workspace: Path, name: str) -> str:
        """Read one fixture cache marker."""
        return (workspace / "Unity2Foxglove" / name / "marker.txt").read_text(encoding="utf-8")

    def _git_commit(self, workspace: Path, message: str) -> None:
        """Create a local fixture commit for checkout identity tests."""
        subprocess.run(["git", "add", "Unity2Foxglove/Packages"], cwd=workspace, check=True)
        subprocess.run(["git", "commit", "-qm", message], cwd=workspace, check=True)

    def _init_git(self, workspace: Path) -> None:
        """Initialize a minimal fixture repository with stable identity."""
        subprocess.run(["git", "init", "-q"], cwd=workspace, check=True)
        subprocess.run(["git", "config", "user.email", "test@example.invalid"], cwd=workspace, check=True)
        subprocess.run(["git", "config", "user.name", "Recovery Test"], cwd=workspace, check=True)
        self._git_commit(workspace, "base")

    def _load_recovery_module(self):
        """Load the recovery CLI in-process so directory renames can be faulted."""
        spec = importlib.util.spec_from_file_location("_u2f_restore_unity_distro_workspace", SCRIPT)
        module = importlib.util.module_from_spec(spec)
        spec.loader.exec_module(module)
        return module

    def test_prepare_and_restore_cold_workspace_moves_generated_library(self) -> None:
        """A cold distro run moves Unity's generated Library into its distro cache."""
        temporary, workspace = self._workspace(with_caches=False)
        try:
            prepared = self._run(workspace, "--prepare", "--distro", "humble", "--run-id", "cold")
            self.assertEqual(0, prepared.returncode, prepared.stdout + prepared.stderr)
            generated = workspace / "Unity2Foxglove/Library"
            generated.mkdir()
            (generated / "marker.txt").write_text("generated-humble", encoding="utf-8")
            restored = self._run(workspace)
            self.assertEqual(0, restored.returncode, restored.stdout + restored.stderr)
            self.assertEqual("generated-humble", self._marker(workspace, "Library-humble"))
            self.assertFalse((workspace / "Unity2Foxglove/Library").exists())
            self.assertFalse((workspace / "Unity2Foxglove/.u2f-distro-swap").exists())
        finally:
            temporary.cleanup()

    def test_same_commit_recovery_restores_distinct_tracked_files(self) -> None:
        """A matching checkout restores the exact manifest and lock captured before the swap."""
        temporary, workspace = self._workspace()
        try:
            self._init_git(workspace)
            project = workspace / "Unity2Foxglove"
            prepared = self._run(workspace, "--prepare", "--distro", "humble", "--run-id", "same-commit")
            self.assertEqual(0, prepared.returncode, prepared.stdout + prepared.stderr)
            (project / "Packages/manifest.json").write_text("distro-manifest", encoding="utf-8")
            (project / "Packages/packages-lock.json").write_text("distro-lock", encoding="utf-8")
            restored = self._run(workspace)
            self.assertEqual(0, restored.returncode, restored.stdout + restored.stderr)
            self.assertEqual("head-manifest", (project / "Packages/manifest.json").read_text(encoding="utf-8"))
            self.assertEqual("head-lock", (project / "Packages/packages-lock.json").read_text(encoding="utf-8"))
        finally:
            temporary.cleanup()

    def test_cross_commit_recovery_keeps_current_tracked_files(self) -> None:
        """An old journal restores caches without overwriting a newer checkout manifest."""
        temporary, workspace = self._workspace()
        try:
            self._init_git(workspace)
            project = workspace / "Unity2Foxglove"
            prepared = self._run(workspace, "--prepare", "--distro", "humble", "--run-id", "cross-commit")
            self.assertEqual(0, prepared.returncode, prepared.stdout + prepared.stderr)
            (project / "Packages/manifest.json").write_text("new-head-manifest", encoding="utf-8")
            (project / "Packages/packages-lock.json").write_text("new-head-lock", encoding="utf-8")
            self._git_commit(workspace, "new-head")
            restored = self._run(workspace)
            self.assertEqual(0, restored.returncode, restored.stdout + restored.stderr)
            self.assertEqual("new-head-manifest", (project / "Packages/manifest.json").read_text(encoding="utf-8"))
            self.assertEqual("new-head-lock", (project / "Packages/packages-lock.json").read_text(encoding="utf-8"))
            self.assertEqual("canonical", self._marker(workspace, "Library"))
            self.assertEqual("humble", self._marker(workspace, "Library-humble"))
        finally:
            temporary.cleanup()

    def test_forward_move_before_journal_update_is_recovered(self) -> None:
        """A moving status recorded before the directory move is safely retried."""
        temporary, workspace = self._workspace()
        try:
            prepared = self._run(workspace, "--prepare", "--distro", "humble", "--run-id", "forward-window")
            self.assertEqual(0, prepared.returncode, prepared.stdout + prepared.stderr)
            project = workspace / "Unity2Foxglove"
            state_path = project / ".u2f-distro-swap/humble.state.json"
            state = json.loads(state_path.read_text(encoding="utf-8"))
            state["activation_started"] = False
            state["phase"] = "prepared"
            for operation in state["operations"]:
                operation["status"] = "done"
            last = state["operations"][-1]
            shutil.move(project / last["target"], project / last["source"])
            last["status"] = "moving"
            state_path.write_text(json.dumps(state), encoding="utf-8")
            restored = self._run(workspace)
            self.assertEqual(0, restored.returncode, restored.stdout + restored.stderr)
            self.assertEqual("canonical", self._marker(workspace, "Library"))
            self.assertEqual("jazzy", self._marker(workspace, "Library-jazzy"))
            self.assertEqual("humble", self._marker(workspace, "Library-humble"))
        finally:
            temporary.cleanup()

    def test_forward_move_completed_before_journal_update_is_recovered(self) -> None:
        """A completed directory move with a stale moving status is reversed before activation."""
        temporary, workspace = self._workspace()
        try:
            prepared = self._run(workspace, "--prepare", "--distro", "humble", "--run-id", "after-move")
            self.assertEqual(0, prepared.returncode, prepared.stdout + prepared.stderr)
            project = workspace / "Unity2Foxglove"
            state_path = project / ".u2f-distro-swap/humble.state.json"
            state = json.loads(state_path.read_text(encoding="utf-8"))
            state["activation_started"] = False
            state["phase"] = "prepared"
            state["operations"][-1]["status"] = "moving"
            state_path.write_text(json.dumps(state), encoding="utf-8")
            restored = self._run(workspace)
            self.assertEqual(0, restored.returncode, restored.stdout + restored.stderr)
            self.assertEqual("canonical", self._marker(workspace, "Library"))
            self.assertEqual("jazzy", self._marker(workspace, "Library-jazzy"))
            self.assertEqual("humble", self._marker(workspace, "Library-humble"))
        finally:
            temporary.cleanup()

    def test_recovery_is_idempotent_after_a_second_cancellation(self) -> None:
        """A journal left after active-cache restoration can be safely recovered again."""
        temporary, workspace = self._workspace()
        try:
            prepared = self._run(workspace, "--prepare", "--distro", "humble", "--run-id", "repeat")
            self.assertEqual(0, prepared.returncode, prepared.stdout + prepared.stderr)
            project = workspace / "Unity2Foxglove"
            state_path = project / ".u2f-distro-swap/humble.state.json"
            state = json.loads(state_path.read_text(encoding="utf-8"))
            shutil.move(project / "Library", project / "Library-humble")
            state["restore_operations"][0]["status"] = "moving"
            state_path.write_text(json.dumps(state), encoding="utf-8")
            restored = self._run(workspace)
            self.assertEqual(0, restored.returncode, restored.stdout + restored.stderr)
            repeated = self._run(workspace)
            self.assertEqual(0, repeated.returncode, repeated.stdout + repeated.stderr)
            self.assertEqual("canonical", self._marker(workspace, "Library"))
            self.assertEqual("jazzy", self._marker(workspace, "Library-jazzy"))
            self.assertEqual("humble", self._marker(workspace, "Library-humble"))
        finally:
            temporary.cleanup()

    def test_recovery_handles_every_forward_transition_window(self) -> None:
        """Each interruption point in the forward swap restores the original topology."""
        for completed in range(4):
            temporary, workspace = self._workspace()
            try:
                project = workspace / "Unity2Foxglove"
                state_root = project / ".u2f-distro-swap"
                state_root.mkdir()
                prior = project / "Library-jazzy-prior-window"
                operations = [
                    (project / "Library-jazzy", prior),
                    (project / "Library", project / "Library-jazzy"),
                    (project / "Library-humble", project / "Library"),
                ]
                for source, target in operations[:completed]:
                    shutil.move(source, target)
                state = {
                    "version": 4,
                    "distro": "humble",
                    "run_id": "window",
                    "checkout_sha": "0" * 40,
                    "manifest_backup": ".u2f-distro-swap/humble-window.manifest.json",
                    "lock_backup": None,
                    "activation_started": False,
                    "phase": "prepared",
                    "operations": [
                        {
                            "source": source.relative_to(project).as_posix(),
                            "target": target.relative_to(project).as_posix(),
                            "status": "done" if index < completed else "pending",
                        }
                        for index, (source, target) in enumerate(operations)
                    ],
                    "restore_operations": [
                        {
                            "source": "Library",
                            "target": "Library-humble",
                            "status": "pending",
                            "optional": True,
                            "kind": "active",
                        }
                    ],
                }
                (state_root / "humble.state.json").write_text(json.dumps(state), encoding="utf-8")
                restored = self._run(workspace)
                self.assertEqual(0, restored.returncode, restored.stdout + restored.stderr)
                self.assertEqual("canonical", self._marker(workspace, "Library"))
                self.assertEqual("jazzy", self._marker(workspace, "Library-jazzy"))
                self.assertEqual("humble", self._marker(workspace, "Library-humble"))
            finally:
                temporary.cleanup()

    def test_failed_directory_rename_keeps_journal_for_retry(self) -> None:
        """A locked cache aborts recovery without quarantine, and the next attempt restores the topology."""
        temporary, workspace = self._workspace()
        try:
            prepared = self._run(workspace, "--prepare", "--distro", "humble", "--run-id", "locked")
            self.assertEqual(0, prepared.returncode, prepared.stdout + prepared.stderr)
            state_path = workspace / "Unity2Foxglove/.u2f-distro-swap/humble.state.json"
            module = self._load_recovery_module()
            with mock.patch.object(module.os, "rename", side_effect=PermissionError(13, "locked")):
                with self.assertRaises(PermissionError):
                    module.main(["--workspace", str(workspace)])
            self.assertTrue(state_path.is_file())
            self.assertEqual([], list(state_path.parent.glob("*.corrupt-*")))
            self.assertFalse((workspace / "build").exists())
            self.assertEqual("humble", self._marker(workspace, "Library"))
            self.assertEqual("canonical", self._marker(workspace, "Library-jazzy"))

            restored = self._run(workspace)
            self.assertEqual(0, restored.returncode, restored.stdout + restored.stderr)
            self.assertEqual("canonical", self._marker(workspace, "Library"))
            self.assertEqual("jazzy", self._marker(workspace, "Library-jazzy"))
            self.assertEqual("humble", self._marker(workspace, "Library-humble"))
        finally:
            temporary.cleanup()

    def test_forward_move_with_two_owners_is_quarantined(self) -> None:
        """An interrupted forward move whose source and target both exist is not marked reversed."""
        temporary, workspace = self._workspace(with_caches=False)
        try:
            project = workspace / "Unity2Foxglove"
            (project / "Library").mkdir()
            (project / "Library/marker.txt").write_text("canonical", encoding="utf-8")
            prepared = self._run(workspace, "--prepare", "--distro", "humble", "--run-id", "two-owners")
            self.assertEqual(0, prepared.returncode, prepared.stdout + prepared.stderr)
            state_path = project / ".u2f-distro-swap/humble.state.json"
            state = json.loads(state_path.read_text(encoding="utf-8"))
            state["activation_started"] = False
            state["phase"] = "prepared"
            state["operations"][0]["status"] = "moving"
            state_path.write_text(json.dumps(state), encoding="utf-8")
            (project / "Library").mkdir()
            (project / "Library/marker.txt").write_text("partial", encoding="utf-8")

            restored = self._run(workspace)
            self.assertEqual(0, restored.returncode, restored.stdout + restored.stderr)
            self.assertIn("humble.state.json", restored.stderr)
            self.assertFalse((project / "Library").exists())
            self.assertFalse((project / "Library-jazzy").exists())
            self.assertFalse(state_path.exists())
            self.assertTrue(list((workspace / "build").glob("unity-workspace-recovery-*")))
        finally:
            temporary.cleanup()

    def test_skipped_forward_status_that_contradicts_the_layout_is_quarantined(self) -> None:
        """Completed moves relabeled as skipped never leave a distro cache in the canonical Library."""
        for status in ("pending", "reversed"):
            for activated in (False, True):
                with self.subTest(status=status, activated=activated):
                    temporary, workspace = self._workspace()
                    try:
                        prepared = self._run(workspace, "--prepare", "--distro", "humble", "--run-id", "relabeled")
                        self.assertEqual(0, prepared.returncode, prepared.stdout + prepared.stderr)
                        project = workspace / "Unity2Foxglove"
                        state_path = project / ".u2f-distro-swap/humble.state.json"
                        state = json.loads(state_path.read_text(encoding="utf-8"))
                        if not activated:
                            state["activation_started"] = False
                            state["phase"] = "prepared"
                        for operation in state["operations"]:
                            operation["status"] = status
                        state_path.write_text(json.dumps(state), encoding="utf-8")

                        restored = self._run(workspace)
                        self.assertEqual(0, restored.returncode, restored.stdout + restored.stderr)
                        self.assertIn("humble.state.json", restored.stderr)
                        self.assertEqual([], list(project.glob("Library*")))
                        self.assertFalse(state_path.exists())
                        quarantined = (workspace / "build").glob("unity-workspace-recovery-*/*/marker.txt")
                        self.assertEqual(
                            ["canonical", "humble", "jazzy"],
                            sorted(path.read_text(encoding="utf-8") for path in quarantined),
                        )
                    finally:
                        temporary.cleanup()

    def test_skipped_forward_status_with_an_occupied_target_is_quarantined(self) -> None:
        """A pending move whose target already exists is not accepted as never started."""
        temporary, workspace = self._workspace(with_caches=False)
        try:
            project = workspace / "Unity2Foxglove"
            (project / "Library").mkdir()
            (project / "Library/marker.txt").write_text("canonical", encoding="utf-8")
            prepared = self._run(workspace, "--prepare", "--distro", "humble", "--run-id", "occupied")
            self.assertEqual(0, prepared.returncode, prepared.stdout + prepared.stderr)
            state_path = project / ".u2f-distro-swap/humble.state.json"
            state = json.loads(state_path.read_text(encoding="utf-8"))
            state["activation_started"] = False
            state["phase"] = "prepared"
            state["operations"][0]["status"] = "pending"
            state_path.write_text(json.dumps(state), encoding="utf-8")
            (project / "Library").mkdir()
            (project / "Library/marker.txt").write_text("generated-humble", encoding="utf-8")

            restored = self._run(workspace)
            self.assertEqual(0, restored.returncode, restored.stdout + restored.stderr)
            self.assertIn("humble.state.json", restored.stderr)
            self.assertEqual([], list(project.glob("Library*")))
        finally:
            temporary.cleanup()

    def test_corrupt_journal_and_corrupt_marker_are_retryable(self) -> None:
        """Corrupt markers are scanned until their caches are safely quarantined."""
        temporary, workspace = self._workspace()
        try:
            project = workspace / "Unity2Foxglove"
            state_root = project / ".u2f-distro-swap"
            state_root.mkdir()
            corrupt = state_root / "humble.state.json.corrupt-test"
            corrupt.write_text("{", encoding="utf-8")
            restored = self._run(workspace)
            self.assertEqual(0, restored.returncode, restored.stdout + restored.stderr)
            self.assertFalse((project / "Library").exists())
            self.assertFalse((project / "Library-jazzy").exists())
            self.assertFalse((project / "Library-humble").exists())
            self.assertTrue(list((workspace / "build").glob("unity-workspace-recovery-*")))
        finally:
            temporary.cleanup()

    def test_orphan_manifest_and_lock_backups_are_removed(self) -> None:
        """Backups left before journal creation do not persist on the shared runner."""
        temporary, workspace = self._workspace(with_caches=False)
        try:
            state_root = workspace / "Unity2Foxglove/.u2f-distro-swap"
            state_root.mkdir(parents=True)
            manifest_backup = state_root / "humble-orphan.manifest.json"
            lock_backup = state_root / "humble-orphan.lock.json"
            manifest_backup.write_text("orphan", encoding="utf-8")
            lock_backup.write_text("orphan", encoding="utf-8")
            restored = self._run(workspace)
            self.assertEqual(0, restored.returncode, restored.stdout + restored.stderr)
            self.assertFalse(manifest_backup.exists())
            self.assertFalse(lock_backup.exists())
        finally:
            temporary.cleanup()

    def test_legacy_recovery_does_not_guess_between_jazzy_and_distro_cache(self) -> None:
        """Legacy ambiguity is discarded instead of moving Jazzy into a distro cache."""
        temporary, workspace = self._workspace()
        try:
            project = workspace / "Unity2Foxglove"
            shutil.rmtree(project / "Library")
            build = workspace / "build"
            build.mkdir()
            (build / "phase195-distro-swap-humble.json").write_text(json.dumps({"distro": "humble"}), encoding="utf-8")
            restored = self._run(workspace)
            self.assertEqual(0, restored.returncode, restored.stdout + restored.stderr)
            self.assertFalse((project / "Library").exists())
            self.assertFalse((project / "Library-jazzy").exists())
            self.assertFalse((project / "Library-humble").exists())
            self.assertTrue(list(build.glob("unity-workspace-recovery-*")))
        finally:
            temporary.cleanup()

    def test_legacy_completed_layout_is_quarantined(self) -> None:
        """Legacy Library plus Jazzy without a distro target is treated as ambiguous."""
        temporary, workspace = self._workspace()
        try:
            build = workspace / "build"
            build.mkdir()
            (build / "phase195-distro-swap-humble.json").write_text(json.dumps({"distro": "humble"}), encoding="utf-8")
            shutil.rmtree(workspace / "Unity2Foxglove/Library-humble")
            restored = self._run(workspace)
            self.assertEqual(0, restored.returncode, restored.stdout + restored.stderr)
            self.assertFalse((workspace / "Unity2Foxglove/Library").exists())
            self.assertFalse((workspace / "Unity2Foxglove/Library-jazzy").exists())
            self.assertTrue(list(build.glob("unity-workspace-recovery-*")))
        finally:
            temporary.cleanup()

    def test_legacy_cold_start_and_multiple_prior_caches_are_quarantined(self) -> None:
        """Legacy caches without ownership evidence are isolated, including multiple priors."""
        temporary, workspace = self._workspace(with_caches=False)
        try:
            project = workspace / "Unity2Foxglove"
            (project / "Library").mkdir()
            (project / "Library/marker.txt").write_text("generated", encoding="utf-8")
            (project / "Library-jazzy-prior-one").mkdir()
            (project / "Library-jazzy-prior-two").mkdir()
            build = workspace / "build"
            build.mkdir()
            (build / "phase195-distro-swap-humble.json").write_text(json.dumps({"distro": "humble"}), encoding="utf-8")
            restored = self._run(workspace)
            self.assertEqual(0, restored.returncode, restored.stdout + restored.stderr)
            self.assertFalse((project / "Library").exists())
            self.assertFalse((project / "Library-jazzy-prior-one").exists())
            self.assertFalse((project / "Library-jazzy-prior-two").exists())
            self.assertTrue(list(build.glob("unity-workspace-recovery-*")))
        finally:
            temporary.cleanup()

    def test_legacy_jazzy_with_multiple_prior_caches_is_quarantined(self) -> None:
        """Legacy Jazzy cache with multiple prior caches is conservatively quarantined."""
        temporary, workspace = self._workspace(with_caches=False)
        try:
            project = workspace / "Unity2Foxglove"
            for name in ("Library-jazzy", "Library-jazzy-prior-one", "Library-jazzy-prior-two"):
                directory = project / name
                directory.mkdir()
                (directory / "marker.txt").write_text(name, encoding="utf-8")
            build = workspace / "build"
            build.mkdir()
            marker = build / "phase195-distro-swap-humble.json"
            marker.write_text(json.dumps({"distro": "humble"}), encoding="utf-8")
            restored = self._run(workspace)
            self.assertEqual(0, restored.returncode, restored.stdout + restored.stderr)
            self.assertFalse((project / "Library").exists())
            self.assertFalse((project / "Library-jazzy").exists())
            self.assertFalse((project / "Library-jazzy-prior-one").exists())
            self.assertFalse((project / "Library-jazzy-prior-two").exists())
            self.assertFalse(marker.exists())
            self.assertTrue(list(build.glob("unity-workspace-recovery-*")))
        finally:
            temporary.cleanup()

    def test_tracked_recovery_journal_is_rejected_without_touching_manifest_or_caches(self) -> None:
        """A checked-in journal fails closed before deleting tracked files or quarantining caches."""
        temporary, workspace = self._workspace()
        try:
            self._init_git(workspace)
            project = workspace / "Unity2Foxglove"
            state_root = project / ".u2f-distro-swap"
            state_root.mkdir()
            state_path = state_root / "humble.state.json"
            state_path.write_text(
                json.dumps(
                    {
                        "version": 4,
                        "distro": "humble",
                        "run_id": "forged",
                        "checkout_sha": None,
                        "manifest_backup": "Packages/manifest.json",
                        "lock_backup": None,
                        "activation_started": False,
                        "phase": "prepared",
                        "operations": [],
                        "restore_operations": [
                            {
                                "source": "Library",
                                "target": "Library-humble",
                                "status": "pending",
                                "optional": True,
                                "kind": "active",
                            }
                        ],
                    }
                ),
                encoding="utf-8",
            )
            subprocess.run(["git", "add", "-f", "Unity2Foxglove/.u2f-distro-swap/humble.state.json"], cwd=workspace, check=True)
            subprocess.run(["git", "commit", "-qm", "track forged journal"], cwd=workspace, check=True)

            restored = self._run(workspace)
            self.assertNotEqual(0, restored.returncode, restored.stdout + restored.stderr)
            self.assertIn("Git-tracked", restored.stderr)
            self.assertEqual("head-manifest", (project / "Packages/manifest.json").read_text(encoding="utf-8"))
            self.assertTrue(state_path.is_file())
            self.assertEqual("canonical", self._marker(workspace, "Library"))
            self.assertEqual("jazzy", self._marker(workspace, "Library-jazzy"))
            self.assertEqual("humble", self._marker(workspace, "Library-humble"))
        finally:
            temporary.cleanup()

    def test_tracked_legacy_marker_is_rejected_without_touching_workspace(self) -> None:
        """A checked-in legacy marker fails closed instead of altering caches or manifests."""
        temporary, workspace = self._workspace()
        try:
            self._init_git(workspace)
            build = workspace / "build"
            build.mkdir()
            marker = build / "phase195-distro-swap-humble.json"
            marker.write_text(json.dumps({"distro": "humble"}), encoding="utf-8")
            subprocess.run(["git", "add", "-f", "build/phase195-distro-swap-humble.json"], cwd=workspace, check=True)
            subprocess.run(["git", "commit", "-qm", "track legacy marker"], cwd=workspace, check=True)

            restored = self._run(workspace)
            self.assertNotEqual(0, restored.returncode, restored.stdout + restored.stderr)
            self.assertIn("Git-tracked", restored.stderr)
            self.assertTrue(marker.is_file())
            self.assertEqual("canonical", self._marker(workspace, "Library"))
        finally:
            temporary.cleanup()

    def test_untracked_journal_rejects_disallowed_backup_move_and_phase_fields(self) -> None:
        """Disallowed backup paths, move paths, or phases are quarantined without harming project files."""
        cases = (
            {
                "manifest_backup": "Packages/manifest.json",
                "phase": "prepared",
                "operations": [],
            },
            {
                "manifest_backup": ".u2f-distro-swap/humble-bad.manifest.json",
                "phase": "prepared",
                "operations": [
                    {
                        "source": "Assets",
                        "target": "Library-jazzy",
                        "status": "done",
                    }
                ],
            },
            {
                "manifest_backup": ".u2f-distro-swap/humble-bad.manifest.json",
                "phase": "unexpected-phase",
                "operations": [],
            },
        )
        for overrides in cases:
            temporary, workspace = self._workspace()
            try:
                project = workspace / "Unity2Foxglove"
                assets = project / "Assets"
                assets.mkdir()
                asset_file = assets / "scene.txt"
                asset_file.write_text("keep-asset", encoding="utf-8")
                state_root = project / ".u2f-distro-swap"
                state_root.mkdir()
                state = {
                    "version": 4,
                    "distro": "humble",
                    "run_id": "bad",
                    "checkout_sha": None,
                    "manifest_backup": ".u2f-distro-swap/humble-bad.manifest.json",
                    "lock_backup": None,
                    "activation_started": False,
                    "phase": "prepared",
                    "operations": [],
                    "restore_operations": [
                        {
                            "source": "Library",
                            "target": "Library-humble",
                            "status": "pending",
                            "optional": True,
                            "kind": "active",
                        }
                    ],
                }
                state.update(overrides)
                (state_root / "humble.state.json").write_text(json.dumps(state), encoding="utf-8")

                restored = self._run(workspace)
                self.assertEqual(0, restored.returncode, restored.stdout + restored.stderr)
                self.assertEqual("head-manifest", (project / "Packages/manifest.json").read_text(encoding="utf-8"))
                self.assertEqual("keep-asset", asset_file.read_text(encoding="utf-8"))
                self.assertTrue(list((workspace / "build").glob("unity-workspace-recovery-*")))
            finally:
                temporary.cleanup()

    def test_self_hosted_clean_steps_preserve_recovery_state(self) -> None:
        """Every shared self-hosted cleanup keeps the recovery state and the distro caches."""
        workflows = (
            ROOT / ".github/workflows/unity-compile.yml",
            ROOT / ".github/workflows/windows-ros2-native.yml",
            ROOT / ".github/workflows/phase186-bridge-windows-live.yml",
            ROOT / ".github/workflows/phase202-package-topology.yml",
        )
        for workflow_path in workflows:
            workflow = workflow_path.read_text(encoding="utf-8")
            clean_steps = re.findall(r"(?m)^\s+run: git clean -ffdx .*", workflow)
            self.assertTrue(clean_steps, workflow_path)
            for step in clean_steps:
                self.assertIn("Unity2Foxglove/.u2f-distro-swap/", step, workflow_path)
                self.assertIn("Unity2Foxglove/Library-*/", step, workflow_path)
            self.assertIn("restore_unity_distro_workspace.py", workflow, workflow_path)


if __name__ == "__main__":
    unittest.main()
