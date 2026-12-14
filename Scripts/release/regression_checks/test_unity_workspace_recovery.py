#!/usr/bin/env python3
# Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
# SPDX-License-Identifier: Apache-2.0

"""Behavioral tests for persistent Unity distro workspace recovery."""

from __future__ import annotations

import json
from pathlib import Path
import re
import shutil
import subprocess
import sys
import tempfile
import unittest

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

    def test_prepare_and_restore_cold_workspace(self) -> None:
        """A cold runner without Library caches is safe to prepare and restore."""
        temporary, workspace = self._workspace(with_caches=False)
        try:
            prepared = self._run(workspace, "--prepare", "--distro", "humble", "--run-id", "cold")
            self.assertEqual(0, prepared.returncode, prepared.stdout + prepared.stderr)
            restored = self._run(workspace)
            self.assertEqual(0, restored.returncode, restored.stdout + restored.stderr)
            project = workspace / "Unity2Foxglove"
            self.assertEqual("head-manifest", (project / "Packages/manifest.json").read_text(encoding="utf-8"))
            self.assertFalse((project / ".u2f-distro-swap").exists())
        finally:
            temporary.cleanup()

    def test_journal_is_valid_after_each_atomic_update(self) -> None:
        """The committed journal is complete JSON and leaves no write temporary."""
        temporary, workspace = self._workspace()
        try:
            prepared = self._run(workspace, "--prepare", "--distro", "humble", "--run-id", "atomic")
            self.assertEqual(0, prepared.returncode, prepared.stdout + prepared.stderr)
            state_root = workspace / "Unity2Foxglove/.u2f-distro-swap"
            state = json.loads((state_root / "humble.state.json").read_text(encoding="utf-8"))
            self.assertEqual("distro_active", state["phase"])
            self.assertEqual(3, state["completed_operations"])
            self.assertEqual([], list(state_root.glob("*.tmp")))
        finally:
            temporary.cleanup()

    def test_cross_commit_recovery_keeps_current_tracked_files(self) -> None:
        """An old journal restores caches without overwriting a newer checkout manifest."""
        temporary, workspace = self._workspace()
        try:
            project = workspace / "Unity2Foxglove"
            subprocess.run(["git", "init", "-q"], cwd=workspace, check=True)
            subprocess.run(["git", "config", "user.email", "test@example.invalid"], cwd=workspace, check=True)
            subprocess.run(["git", "config", "user.name", "Recovery Test"], cwd=workspace, check=True)
            subprocess.run(["git", "add", "Unity2Foxglove/Packages"], cwd=workspace, check=True)
            subprocess.run(["git", "commit", "-qm", "base"], cwd=workspace, check=True)
            prepared = self._run(workspace, "--prepare", "--distro", "humble", "--run-id", "cross-commit")
            self.assertEqual(0, prepared.returncode, prepared.stdout + prepared.stderr)
            (project / "Packages/manifest.json").write_text("new-head-manifest", encoding="utf-8")
            (project / "Packages/packages-lock.json").write_text("new-head-lock", encoding="utf-8")
            subprocess.run(["git", "add", "Unity2Foxglove/Packages"], cwd=workspace, check=True)
            subprocess.run(["git", "commit", "-qm", "new-head"], cwd=workspace, check=True)
            restored = self._run(workspace)
            self.assertEqual(0, restored.returncode, restored.stdout + restored.stderr)
            self.assertEqual("new-head-manifest", (project / "Packages/manifest.json").read_text(encoding="utf-8"))
            self.assertEqual("new-head-lock", (project / "Packages/packages-lock.json").read_text(encoding="utf-8"))
            self.assertEqual("canonical", self._marker(workspace, "Library"))
            self.assertEqual("humble", self._marker(workspace, "Library-humble"))
        finally:
            temporary.cleanup()

    def test_same_commit_recovery_restores_distinct_tracked_files(self) -> None:
        """A matching checkout restores the exact manifest and lock captured before the swap."""
        temporary, workspace = self._workspace()
        try:
            project = workspace / "Unity2Foxglove"
            subprocess.run(["git", "init", "-q"], cwd=workspace, check=True)
            subprocess.run(["git", "config", "user.email", "test@example.invalid"], cwd=workspace, check=True)
            subprocess.run(["git", "config", "user.name", "Recovery Test"], cwd=workspace, check=True)
            subprocess.run(["git", "add", "Unity2Foxglove/Packages"], cwd=workspace, check=True)
            subprocess.run(["git", "commit", "-qm", "base"], cwd=workspace, check=True)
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

    def test_recovery_is_idempotent_after_a_second_cancellation(self) -> None:
        """A journal left after one reverse move can be safely recovered again."""
        temporary, workspace = self._workspace()
        try:
            prepared = self._run(workspace, "--prepare", "--distro", "humble", "--run-id", "repeat")
            self.assertEqual(0, prepared.returncode, prepared.stdout + prepared.stderr)
            project = workspace / "Unity2Foxglove"
            shutil.move(project / "Library", project / "Library-humble")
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
                    "version": 3,
                    "distro": "humble",
                    "checkout_sha": "different-head",
                    "manifest_backup": "unused-manifest.json",
                    "lock_backup": None,
                    "operations": [
                        {"source": source.relative_to(project).as_posix(), "target": target.relative_to(project).as_posix()}
                        for source, target in operations
                    ],
                    "phase": "prepared",
                    "completed_operations": completed,
                }
                (state_root / "humble.state.json").write_text(json.dumps(state), encoding="utf-8")
                restored = self._run(workspace)
                self.assertEqual(0, restored.returncode, restored.stdout + restored.stderr)
                self.assertEqual("canonical", self._marker(workspace, "Library"))
                self.assertEqual("jazzy", self._marker(workspace, "Library-jazzy"))
                self.assertEqual("humble", self._marker(workspace, "Library-humble"))
            finally:
                temporary.cleanup()

    def test_corrupt_journal_is_quarantined_without_guessing(self) -> None:
        """A damaged journal never assigns an unknown cache to canonical Library."""
        temporary, workspace = self._workspace()
        try:
            project = workspace / "Unity2Foxglove"
            state_root = project / ".u2f-distro-swap"
            state_root.mkdir()
            (state_root / "humble.state.json").write_text("{", encoding="utf-8")
            restored = self._run(workspace)
            self.assertEqual(0, restored.returncode, restored.stdout + restored.stderr)
            self.assertFalse((project / "Library").exists())
            self.assertFalse((project / "Library-jazzy").exists())
            self.assertFalse((project / "Library-humble").exists())
            quarantine = list((workspace / "build").glob("unity-workspace-recovery-*"))
            self.assertTrue(quarantine)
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

    def test_self_hosted_clean_steps_preserve_recovery_state(self) -> None:
        """Every shared self-hosted cleanup keeps the persistent distro recovery state."""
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
            self.assertIn("restore_unity_distro_workspace.py", workflow, workflow_path)


if __name__ == "__main__":
    unittest.main()
