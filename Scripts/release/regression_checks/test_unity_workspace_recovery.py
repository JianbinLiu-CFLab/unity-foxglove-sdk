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
import tempfile
import unittest

from Scripts.release.regression_checks.test_release_tooling.foundation import ROOT


class UnityWorkspaceRecoveryTests(unittest.TestCase):
    """Verify cancellation-safe Unity distro workspace recovery."""

    def test_unity_workspace_recovery_restores_interrupted_distro_swap(self) -> None:
        """Restore the canonical Library, distro cache, manifest, and state after cancellation phases."""
        pwsh = shutil.which("pwsh")
        if not pwsh:
            self.skipTest("pwsh is not installed in this local environment.")
        script = ROOT / "Scripts/release/restore_unity_distro_workspace.ps1"

        def run_recovery(workspace: Path) -> subprocess.CompletedProcess[str]:
            """Execute the checked-in PowerShell recovery script against one fixture workspace."""
            return subprocess.run(
                [pwsh, "-NoLogo", "-NoProfile", "-NonInteractive", "-File", str(script), "-Workspace", str(workspace)],
                capture_output=True, text=True, check=False, timeout=30,
            )

        with tempfile.TemporaryDirectory() as temp:
            workspace = Path(temp)
            project = workspace / "Unity2Foxglove"
            state_root = project / ".u2f-distro-swap"
            (project / "Packages").mkdir(parents=True)
            manifest = project / "Packages/manifest.json"
            lock = project / "Packages/packages-lock.json"
            manifest.write_text("canonical-manifest", encoding="utf-8")
            lock.write_text("canonical-lock", encoding="utf-8")
            state_root.mkdir(parents=True)
            (state_root / "humble-manifest.json").write_text("canonical-manifest", encoding="utf-8")
            (state_root / "humble-lock.json").write_text("canonical-lock", encoding="utf-8")

            (project / "Library").mkdir()
            (project / "Library/marker.txt").write_text("humble", encoding="utf-8")
            (project / "Library-jazzy").mkdir()
            (project / "Library-jazzy/marker.txt").write_text("jazzy", encoding="utf-8")
            (state_root / "humble.state.json").write_text(
                json.dumps({"version": 2, "distro": "humble", "phase": "distro_active"}),
                encoding="utf-8",
            )
            result = run_recovery(workspace)
            self.assertEqual(0, result.returncode, result.stdout + result.stderr)
            self.assertEqual("jazzy", (project / "Library/marker.txt").read_text(encoding="utf-8"))
            self.assertEqual("humble", (project / "Library-humble/marker.txt").read_text(encoding="utf-8"))
            self.assertEqual("canonical-manifest", manifest.read_text(encoding="utf-8"))
            self.assertEqual("canonical-lock", lock.read_text(encoding="utf-8"))
            self.assertFalse((state_root / "humble.state.json").exists())

            state_root.mkdir(parents=True)
            (state_root / "lyrical-manifest.json").write_text("canonical-manifest", encoding="utf-8")
            (state_root / "lyrical-lock.json").write_text("canonical-lock", encoding="utf-8")
            (project / "Library").rename(project / "Library-jazzy")
            (project / "Library-jazzy-prior-test").mkdir()
            (project / "Library-jazzy-prior-test/marker.txt").write_text("humble", encoding="utf-8")
            (state_root / "lyrical.state.json").write_text(
                json.dumps({"version": 2, "distro": "lyrical", "phase": "library_saved"}),
                encoding="utf-8",
            )
            result = run_recovery(workspace)
            self.assertEqual(0, result.returncode, result.stdout + result.stderr)
            self.assertEqual("jazzy", (project / "Library/marker.txt").read_text(encoding="utf-8"))
            self.assertEqual("humble", (project / "Library-jazzy/marker.txt").read_text(encoding="utf-8"))
            self.assertFalse((state_root / "lyrical.state.json").exists())

            legacy_root = workspace / "build"
            legacy_root.mkdir(parents=True)
            (legacy_root / "phase195-manifest-humble.json").write_text("canonical-manifest", encoding="utf-8")
            (legacy_root / "phase195-lock-humble.json").write_text("canonical-lock", encoding="utf-8")
            (legacy_root / "phase195-distro-swap-humble.json").write_text(
                json.dumps({"distro": "humble"}), encoding="utf-8",
            )
            shutil.rmtree(project / "Library-humble")
            (project / "Library/marker.txt").write_text("humble", encoding="utf-8")
            shutil.rmtree(project / "Library-jazzy")
            (project / "Library-humble").mkdir()
            (project / "Library-humble/marker.txt").write_text("humble", encoding="utf-8")
            (project / "Library-jazzy").mkdir()
            (project / "Library-jazzy/marker.txt").write_text("jazzy", encoding="utf-8")
            result = run_recovery(workspace)
            self.assertEqual(0, result.returncode, result.stdout + result.stderr)
            self.assertEqual("jazzy", (project / "Library/marker.txt").read_text(encoding="utf-8"))
            self.assertEqual("humble", (project / "Library-humble/marker.txt").read_text(encoding="utf-8"))
            self.assertFalse((legacy_root / "phase195-distro-swap-humble.json").exists())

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
            self.assertIn("restore_unity_distro_workspace.ps1", workflow, workflow_path)
