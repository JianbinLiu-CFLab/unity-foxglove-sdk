#!/usr/bin/env python3
# Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
# SPDX-License-Identifier: Apache-2.0
#
# Purpose: Regression tests for local-entrypoint validation diagnostics.

from __future__ import annotations

import importlib.util
import re
import subprocess
import sys
import tempfile
import unittest
from pathlib import Path
from unittest import mock


ROOT = Path(__file__).resolve().parents[3]
VALIDATOR_PATH = ROOT / "Scripts/package/validate_local_entrypoints.py"


def load_module(name: str, path: Path):
    """Load one validation script as an isolated module."""
    spec = importlib.util.spec_from_file_location(name, path)
    module = importlib.util.module_from_spec(spec)
    assert spec.loader is not None
    sys.modules[spec.name] = module
    spec.loader.exec_module(module)
    return module


class LocalEntrypointValidationTests(unittest.TestCase):
    """Lock deterministic failures for missing validation dependencies."""

    def test_missing_git_reports_an_actionable_error(self) -> None:
        """A missing git executable should not escape as a raw traceback."""
        validator = load_module(
            "validate_local_entrypoints_under_test",
            VALIDATOR_PATH,
        )
        with mock.patch.object(
            validator.subprocess,
            "Popen",
            side_effect=FileNotFoundError("git"),
        ):
            with self.assertRaisesRegex(RuntimeError, "git executable"):
                validator.git_grep_failures("label", re.compile("pattern"))

    def test_dataset_tools_are_scanned_for_machine_local_paths(self) -> None:
        """A hard-coded ROS2 root in the dataset tools must be reported."""
        validator = load_module(
            "validate_local_entrypoints_dataset_tools_under_test",
            VALIDATOR_PATH,
        )
        with tempfile.TemporaryDirectory() as folder:
            repo = Path(folder)
            tool = repo / "Tools" / "ros2_datasets" / "tests" / "tool.py"
            tool.parent.mkdir(parents=True)
            tool.write_text('ROOT = "C:/ros2_jazzy/ros2-windows"\n', encoding="utf-8")
            subprocess.run(["git", "init", "-q"], cwd=repo, check=True)
            subprocess.run(["git", "add", "."], cwd=repo, check=True)
            label, pattern = validator.FORBIDDEN_PATTERNS[0]
            with mock.patch.object(validator, "REPO_ROOT", repo):
                failures = validator.git_grep_failures(label, pattern)
        self.assertEqual(1, len(failures))
        self.assertIn("Tools/ros2_datasets/tests/tool.py", failures[0])

    def test_pipe_retention_is_bounded_and_owned_tree_is_terminated(self) -> None:
        """A descendant-held pipe must become a bounded validation failure."""
        validator = load_module(
            "validate_local_entrypoints_timeout_under_test",
            VALIDATOR_PATH,
        )

        class HangingProcess:
            """Model a child whose descendant retains the redirected pipes."""

            pid = 4242
            returncode = -9

            def __init__(self) -> None:
                """Initialize the fake process state used by the timeout probe."""
                self.communicate_calls: list[object] = []

            def communicate(self, input=None, timeout=None):
                """Return a bounded drain after the owned process is terminated."""
                self.communicate_calls.append(timeout)
                if len(self.communicate_calls) == 1:
                    raise validator.subprocess.TimeoutExpired(
                        ["git", "grep"], timeout, output="partial", stderr="held"
                    )
                return "", ""

            def wait(self, timeout=None):
                """Expose the terminated return code to the cleanup path."""
                return self.returncode

            def poll(self):
                """Report the current fake process status."""
                return self.returncode

            def kill(self):
                """Mark the fake process as killed."""
                self.returncode = -9

            def __enter__(self):
                """Support the process context-manager protocol."""
                return self

            def __exit__(self, _type, _value, _traceback):
                """Leave cleanup ownership with the validator under test."""
                return False

        process = HangingProcess()
        with mock.patch.object(
            validator.subprocess, "Popen", return_value=process
        ), mock.patch.object(
            validator, "_terminate_owned_process", create=True
        ) as terminate:
            with self.assertRaisesRegex(RuntimeError, "timed out"):
                validator.git_grep_failures(
                    "label", re.compile("__ROOT_I03_009_NEVER_MATCH__")
                )

        self.assertEqual(
            process.communicate_calls[0],
            getattr(validator, "GIT_GREP_TIMEOUT_SECONDS", 900),
        )
        terminate.assert_called_once_with(process)

    def test_git_grep_preserves_case_insensitive_pattern_flag(self) -> None:
        """Compiled IGNORECASE patterns must retain -i at the git boundary."""
        validator = load_module(
            "validate_local_entrypoints_case_flag_under_test",
            VALIDATOR_PATH,
        )
        class Process:
            """Subprocess fixture for git grep timeout assertions."""
            pid = 1
            returncode = 1
            def communicate(self, input=None, timeout=None):
                """Return empty captured streams."""
                return "", ""
            def wait(self, timeout=None):
                """Return the seeded process status."""
                return self.returncode
            def poll(self):
                """Return the seeded process status without blocking."""
                return self.returncode
            def __enter__(self):
                """Enter the process context."""
                return self
            def __exit__(self, *_):
                """Leave the process context."""
                return False
        with mock.patch.object(validator.subprocess, "Popen", return_value=Process()) as popen:
            validator.git_grep_failures("label", re.compile("Token", re.IGNORECASE))
        argv = popen.call_args.args[0]
        self.assertIn("-i", argv)


if __name__ == "__main__":
    unittest.main()
