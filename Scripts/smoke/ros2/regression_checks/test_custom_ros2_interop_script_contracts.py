# Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
# SPDX-License-Identifier: Apache-2.0
#
# Module: Scripts/smoke/ros2/regression_checks
# Purpose: AST contract checks for custom ROS 2 interop peer helper scripts.

"""AST contract checks for custom ROS 2 interop peer helper scripts."""

import ast
import unittest
from pathlib import Path

REPO_ROOT = Path(__file__).resolve().parents[4]
SMOKE_ROOT = REPO_ROOT / "Scripts" / "smoke" / "ros2"


def _parse(path: Path) -> ast.Module:
    """Parse a Python source file into an AST module."""
    return ast.parse(path.read_text(encoding="utf-8"), filename=str(path))


def _has_shell_true(tree: ast.AST) -> bool:
    """Return True if any call passes literal shell=True."""
    for node in ast.walk(tree):
        if isinstance(node, ast.Call):
            for kw in node.keywords:
                if kw.arg == "shell" and isinstance(kw.value, ast.Constant) and kw.value.value is True:
                    return True
    return False


def _calls_os_system(tree: ast.AST) -> bool:
    """Return True if the AST invokes os.system."""
    for node in ast.walk(tree):
        if isinstance(node, ast.Call) and isinstance(node.func, ast.Attribute):
            if (
                node.func.attr == "system"
                and isinstance(node.func.value, ast.Name)
                and node.func.value.id == "os"
            ):
                return True
    return False


def _defined_functions(trees: list[ast.AST]) -> set[str]:
    """Collect function definition names across the provided ASTs."""
    names: set[str] = set()
    for tree in trees:
        for node in ast.walk(tree):
            if isinstance(node, ast.FunctionDef):
                names.add(node.name)
    return names


def _assigned_string_values(trees: list[ast.AST]) -> dict[str, object]:
    """Map constant-assigned variable names to their literal values."""
    values: dict[str, object] = {}
    for tree in trees:
        for node in ast.walk(tree):
            if isinstance(node, ast.Assign) and isinstance(node.value, ast.Constant):
                for target in node.targets:
                    if isinstance(target, ast.Name):
                        values[target.id] = node.value.value
    return values


def _all_string_constants(trees: list[ast.AST]) -> set[str]:
    """Collect string literal constants across the provided ASTs."""
    out: set[str] = set()
    for tree in trees:
        for node in ast.walk(tree):
            if isinstance(node, ast.Constant) and isinstance(node.value, str):
                out.add(node.value)
    return out


class CustomRos2InteropScriptContractTests(unittest.TestCase):
    """Verify structural and no-shell contracts for custom ROS 2 interop scripts."""

    def test_peer_protocol_persists_summary_without_shell_execution(self) -> None:
        """Verify peer protocol summary persistence and absence of shell execution."""
        path = SMOKE_ROOT / "phase181_custom_ros2_peer_protocol.py"
        tree = _parse(path)
        self.assertFalse(_has_shell_true(tree))
        self.assertFalse(_calls_os_system(tree))
        self.assertIn("SUMMARY_SCHEMA_VERSION", _assigned_string_values([tree]))
        self.assertIn("write_summary_atomic", _defined_functions([tree]))
        self.assertIn("FAIL_INTERFACE_DIGEST", _all_string_constants([tree]))

    def test_windows_peer_helper_enforces_strict_protocol_and_no_shell(self) -> None:
        """Verify Windows peer helper strict protocol markers and no-shell rules."""
        peer_dir = SMOKE_ROOT / "phase181_custom_ros2_peer"
        paths = [SMOKE_ROOT / "phase181_custom_ros2_peer.py", *sorted(peer_dir.glob("*.py"))]
        trees = [_parse(path) for path in paths]
        for path, tree in zip(paths, trees):
            self.assertFalse(_has_shell_true(tree), str(path))
            self.assertFalse(_calls_os_system(tree), str(path))
        funcs = _defined_functions(trees)
        for name in (
            "build_player_environment",
            "require_player_exit_code",
            "create_typed_worker_endpoints",
            "observe_no_late_unity_apply",
        ):
            self.assertIn(name, funcs)
        constants = _all_string_constants(trees)
        for literal in (
            "--probe-role",
            "--surface",
            "FAIL_GRAPH_EVIDENCE",
            "FAIL_LATE_APPLY",
            "FAIL_PEER_RUNTIME",
        ):
            self.assertIn(literal, constants)

    def test_linux_peer_keeps_explicit_source_ownership_and_no_shell(self) -> None:
        """Verify Linux peer source ownership checks and no-shell rules."""
        path = SMOKE_ROOT / "phase181_custom_ros2_linux_peer.py"
        tree = _parse(path)
        self.assertFalse(_has_shell_true(tree))
        self.assertFalse(_calls_os_system(tree))
        funcs = _defined_functions([tree])
        self.assertIn("stage_or_verify_locked_ros_source", funcs)
        self.assertIn("build_linux_worker_environment", funcs)
        constants = _all_string_constants([tree])
        self.assertIn("--role", constants)
        self.assertIn("--surface", constants)

    def test_matrix_profiles_keep_bounded_timeout_markers_and_no_shell(self) -> None:
        """Verify matrix profiles bounded timeout, pass markers, and no-shell rules."""
        path = SMOKE_ROOT / "phase181_custom_ros2_matrix_profiles.py"
        tree = _parse(path)
        self.assertFalse(_has_shell_true(tree))
        self.assertFalse(_calls_os_system(tree))
        assigns = _assigned_string_values([tree])
        self.assertEqual(300, assigns.get("DEFAULT_READY_TIMEOUT_SECONDS"))
        self.assertIn("write_profile_failure_summary", _defined_functions([tree]))
        constants = _all_string_constants([tree])
        self.assertIn("PHASE181_HUMBLE_FASTRTPS_WINDOWS_LOCAL_EDITOR_PASS", constants)
        self.assertIn("PHASE181_LYRICAL_ZENOH_WINDOWS_LOCAL_EDITOR_PASS", constants)


if __name__ == "__main__":
    unittest.main()
