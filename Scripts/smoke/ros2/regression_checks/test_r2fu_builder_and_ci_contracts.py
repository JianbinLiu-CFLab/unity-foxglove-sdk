# Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
# SPDX-License-Identifier: Apache-2.0
#
# Module: Scripts/smoke/ros2/regression_checks
# Purpose: AST and workflow contract checks for Phase 163-31 Jazzy builder/validator and Phase 163-26 CI wiring.

from __future__ import annotations

import ast
import pathlib
import unittest

REPO_ROOT = pathlib.Path(__file__).resolve().parents[4]
JAZZY_DIR = REPO_ROOT / "Scripts/ros2forunity/windows/jazzy"
VAL_SECTIONS_DIR = JAZZY_DIR / "validate_r2fu_runtime_package/sections"
RUN_CI_DIR = REPO_ROOT / "Scripts/release/run_ci"


def _parse_ast(path: pathlib.Path) -> ast.Module:
    """Parse a Python source file as UTF-8 into an AST module."""
    return ast.parse(path.read_text(encoding="utf-8"), filename=str(path))


def _string_constants(tree: ast.AST) -> set[str]:
    """Collect all string literal constant values within an AST subtree."""
    return {
        node.value
        for node in ast.walk(tree)
        if isinstance(node, ast.Constant) and isinstance(node.value, str)
    }


def _assign_targets(tree: ast.AST) -> dict[str, ast.expr]:
    """Map simple assigned names to their RHS AST expressions."""
    result: dict[str, ast.expr] = {}
    for node in ast.walk(tree):
        if isinstance(node, ast.Assign):
            for target in node.targets:
                if isinstance(target, ast.Name):
                    result[target.id] = node.value
        elif isinstance(node, ast.AnnAssign) and isinstance(node.target, ast.Name) and node.value is not None:
            result[node.target.id] = node.value
    return result


def _get_func(tree: ast.Module, name: str) -> ast.FunctionDef:
    """Return the unique top-level function definition with the requested name."""
    matches = [n for n in tree.body if isinstance(n, ast.FunctionDef) and n.name == name]
    if len(matches) != 1:
        raise AssertionError(f"Expected 1 top-level function {name}, found {len(matches)}")
    return matches[0]


def _workflow_run_commands(path: pathlib.Path) -> list[str]:
    """Extract active non-comment run command lines from a GitHub Actions workflow file."""
    commands: list[str] = []
    lines = path.read_text(encoding="utf-8").splitlines()
    idx = 0
    while idx < len(lines):
        raw = lines[idx]
        stripped = raw.strip()
        if stripped.startswith("#"):
            idx += 1
            continue
        if stripped.startswith("run:"):
            indent = len(raw) - len(raw.lstrip())
            rest = stripped[len("run:"):].strip()
            if rest and rest not in {"|", ">", "|-", ">-"}:
                commands.append(rest)
                idx += 1
                continue
            idx += 1
            while idx < len(lines):
                blk = lines[idx]
                blk_stripped = blk.strip()
                if not blk_stripped:
                    idx += 1
                    continue
                if len(blk) - len(blk.lstrip()) <= indent:
                    break
                if not blk_stripped.startswith("#"):
                    commands.append(blk_stripped)
                idx += 1
            continue
        idx += 1
    return commands


class R2fuBuilderAndCiContractTests(unittest.TestCase):
    """AST and workflow contract tests covering Phase 163-31 and Phase 163-26 script rules."""

    def test_phase163_31_jazzy_builder_and_validator_contracts(self) -> None:
        """Verify Jazzy builder section loading and validator lifecycle/path-guard checks."""
        builder = _parse_ast(JAZZY_DIR / "build_r2fu_runtime_package.py")
        b_assigns = _assign_targets(builder)
        self.assertIn("PACKAGE_PATH_BLOCK", b_assigns)
        self.assertEqual(ast.unparse(b_assigns["LOCAL_PATCH_OVERLAY_FILES"]), "set()")
        loader = _get_func(builder, "_load_source_sections")
        l_assigns = _assign_targets(loader)
        self.assertEqual(ast.unparse(l_assigns["section_dir"]), "Path(__file__).with_name('Decomposed') / 'build_r2fu_runtime_package'")
        self.assertIn("sections.manifest", _string_constants(loader))

        foundation = _parse_ast(VAL_SECTIONS_DIR / "checks_foundation.py")
        runtime = _parse_ast(VAL_SECTIONS_DIR / "checks_runtime.py")
        self.assertIn("unity_editor_using_is_guarded", {n.name for n in foundation.body if isinstance(n, ast.FunctionDef)})
        self.assertTrue(
            any(
                isinstance(n, ast.BinOp) and ast.unparse(n) == "RUNTIME_ROOT / 'Scripts' / 'ROS2UnityCore.cs'"
                for n in ast.walk(foundation)
            ),
            "checks_foundation must explicitly require RUNTIME_ROOT / 'Scripts' / 'ROS2UnityCore.cs'",
        )

        pkg_patch = _get_func(runtime, "check_package_path_patch")
        pkg_patch_lits = _string_constants(pkg_patch)
        self.assertIn("PackageInfo.FindForAssetPath", pkg_patch_lits)
        self.assertTrue(
            any(
                isinstance(n, ast.Call) and isinstance(n.func, ast.Name) and n.func.id == "unity_editor_using_is_guarded"
                for n in ast.walk(pkg_patch)
            ),
            "check_package_path_patch must call unity_editor_using_is_guarded",
        )

        src_patches = _get_func(runtime, "check_runtime_source_patches")
        src_lits = _string_constants(src_patches)
        for required in (
            "ROS2UnityComponent uses the RC executor and snapshot contract",
            "ROS2UnityCore uses the RC executor and snapshot contract",
            "ROS2ForUnity uses RC lifecycle ownership",
            "SetStandaloneRmwImplementation",
        ):
            self.assertIn(required, src_lits)

    def test_phase163_26_package_validator_ci_wiring(self) -> None:
        """Verify release package, entrypoint, and analyzer validators stay wired in CI and run_ci."""
        pkg_cmds = _workflow_run_commands(REPO_ROOT / ".github/workflows/package-check.yml")
        dotnet_cmds = _workflow_run_commands(REPO_ROOT / ".github/workflows/dotnet-tests.yml")
        self.assertTrue(any("Scripts/package/validate_unity_package.py" in cmd for cmd in pkg_cmds))
        self.assertTrue(any("Scripts/package/validate_local_entrypoints.py" in cmd for cmd in pkg_cmds))
        self.assertTrue(any("Scripts/package/validate_source_generator_dll.py" in cmd for cmd in dotnet_cmds))

        cli_tree = _parse_ast(RUN_CI_DIR / "cli.py")
        found_tree = _parse_ast(RUN_CI_DIR / "foundation.py")
        cli_lits = _string_constants(cli_tree)
        self.assertIn("Scripts/package/validate_unity_package.py", cli_lits)
        self.assertIn("Scripts/package/validate_local_entrypoints.py", cli_lits)
        f_assigns = _assign_targets(found_tree)
        self.assertEqual(
            ast.literal_eval(f_assigns["SOURCE_GENERATOR_VALIDATOR"]),
            "Scripts/package/validate_source_generator_dll.py",
        )


if __name__ == "__main__":
    unittest.main()
