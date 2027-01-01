# Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
# SPDX-License-Identifier: Apache-2.0
#
# Module: Scripts/smoke/ros2/regression_checks
# Purpose: AST-based structural contracts for Phase 134-23 Unity package sample boundaries.

"""AST-based structural contracts for Phase 134-23 Unity package sample boundaries."""

from __future__ import annotations

import ast
import pathlib
import unittest

from ._script_contract_ast import (
    _assign_targets,
    _func_defs,
    _get_func,
    _parse_ast,
    _string_constants,
)

REPO_ROOT = pathlib.Path(__file__).resolve().parents[4]
SDK_VAL_DIR = REPO_ROOT / "Scripts/package/validate_unity_package"


class SampleScriptContractTests(unittest.TestCase):
    """AST structural contract checks for Phase 134-23 sample boundary scripts."""

    def test_phase134_23_release_validator_contracts(self) -> None:
        """Validate Phase 134-23 Unity package validator sample boundary AST contracts."""
        foundation = _parse_ast(SDK_VAL_DIR / "foundation.py")
        assets = _parse_ast(SDK_VAL_DIR / "asset_contracts.py")
        cli = _parse_ast(SDK_VAL_DIR / "cli.py")
        contents = _parse_ast(SDK_VAL_DIR / "content_contracts.py")
        pkgs = _parse_ast(SDK_VAL_DIR / "package_contracts.py")

        f_assigns = _assign_targets(foundation)
        self.assertEqual(ast.unparse(f_assigns["EXPECTED_SAMPLE_COUNT"]), "len(EXPECTED_SAMPLES)")
        self.assertEqual(ast.unparse(f_assigns["SAMPLES"]), "PACKAGE / 'Samples~'")
        expected_samples = ast.literal_eval(f_assigns["EXPECTED_SAMPLES"])
        self.assertEqual(
            expected_samples,
            {
                "Basic Visualization": "Samples~/BasicVisualization",
                "Full Demo Visualization": "Samples~/FullDemoVisualization",
                "Virtual LiDAR Maze Demo": "Samples~/Virtual LiDAR Maze Demo",
            },
        )
        self.assertIn("ROS2_BRIDGE_PACKAGE", f_assigns)
        forbidden_parts = ast.literal_eval(f_assigns["FORBIDDEN_SAMPLE_PARTS"])
        self.assertIn("Generated", forbidden_parts)
        build_dirs_expr = f_assigns["PACKAGE_BUILD_DIRECTORY_NAMES"]
        self.assertIsInstance(build_dirs_expr, ast.Call)
        self.assertEqual(ast.unparse(build_dirs_expr.func), "frozenset")
        self.assertEqual(len(build_dirs_expr.args), 1)
        self.assertIn("__pycache__", ast.literal_eval(build_dirs_expr.args[0]))

        bridge_fn = _get_func(pkgs, "check_ros2_bridge_package")
        bridge_lits = _string_constants(bridge_fn)
        self.assertIn("ROS2 Bridge Sample", bridge_lits)
        self.assertIn("Samples~/Ros2BridgeSample", bridge_lits)

        self.assertIn("check_sample_meta", _func_defs(assets))
        sample_meta_fn = _get_func(assets, "check_sample_meta")
        param_names = [a.arg for a in sample_meta_fn.args.args]
        self.assertEqual(param_names[:3], ["results", "samples_files", "additional_files"])
        cli_main = _get_func(cli, "main")
        bridge_assigns = [
            n
            for n in ast.walk(cli_main)
            if isinstance(n, ast.Assign)
            and [ast.unparse(t) for t in n.targets] == ["bridge_files"]
            and ast.unparse(n.value) == "iter_bridge_asset_files()"
        ]
        meta_calls = [
            n
            for n in ast.walk(cli_main)
            if isinstance(n, ast.Call)
            and ast.unparse(n.func) == "check_sample_meta"
            and [ast.unparse(a) for a in n.args] == ["results", "samples_files", "bridge_files"]
        ]
        self.assertEqual(len(bridge_assigns), 1, "cli.main must assign bridge_files = iter_bridge_asset_files()")
        self.assertEqual(len(meta_calls), 1, "cli.main must pass results, samples_files, and bridge_files to check_sample_meta")
        self.assertLess(
            (bridge_assigns[0].lineno, bridge_assigns[0].col_offset),
            (meta_calls[0].lineno, meta_calls[0].col_offset),
            "cli.main must assign bridge_files before calling check_sample_meta",
        )
        self.assertIn("check_sample_boundaries", _func_defs(assets))
        bounds_fn = _get_func(assets, "check_sample_boundaries")
        bounds_lits = _string_constants(bounds_fn)
        self.assertIn("FullDemo avoids project-level input action assets", bounds_lits)
        self.assertIn("InputSystem_Actions.inputactions", bounds_lits)
        self.assertIn("check_forbidden_sample_artifacts", _func_defs(contents))


if __name__ == "__main__":
    unittest.main()
