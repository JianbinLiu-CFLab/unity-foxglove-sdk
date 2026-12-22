# Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
# SPDX-License-Identifier: Apache-2.0
# Purpose: AST structural contract tests for ROS 2 CDR writer capacity hint generation.
# Usage: python -B -m unittest Scripts.schema.regression_checks.test_cdr_capacity_hint_contracts
# Inputs: Scripts/schema/generate_ros2_cdr_serializers/*.py.
# Outputs: Standard unittest pass/fail status.

from __future__ import annotations

import ast
from pathlib import Path
import unittest

REPO_ROOT = Path(__file__).resolve().parents[3]


def _parse_module(rel_path: str) -> ast.Module:
    """Parse one repository Python module into an AST."""
    source = (REPO_ROOT / rel_path).read_text(encoding="utf-8")
    return ast.parse(source, filename=rel_path)


def _find_function(module: ast.Module, name: str) -> ast.FunctionDef:
    """Return the named top-level function definition from a parsed module."""
    for node in module.body:
        if isinstance(node, ast.FunctionDef) and node.name == name:
            return node
    raise AssertionError(f"Function {name!r} not found")


class CdrCapacityHintContractTests(unittest.TestCase):
    """AST contract checks for ROS 2 CDR serializer capacity hints."""

    def _assert_exact_single_arg_signature(
        self,
        fn: ast.FunctionDef,
        arg_name: str,
        arg_annotation: str,
        return_annotation: str,
    ) -> None:
        """Assert a function has exactly one typed positional/keyword parameter and no extra params."""
        self.assertEqual(fn.args.posonlyargs, [])
        self.assertEqual([arg.arg for arg in fn.args.args], [arg_name])
        self.assertEqual(fn.args.defaults, [])
        self.assertIsNone(fn.args.vararg)
        self.assertEqual(fn.args.kwonlyargs, [])
        self.assertEqual(fn.args.kw_defaults, [])
        self.assertIsNone(fn.args.kwarg)
        self.assertIsNotNone(fn.args.args[0].annotation)
        self.assertEqual(ast.unparse(fn.args.args[0].annotation), arg_annotation)
        self.assertIsNotNone(fn.returns)
        self.assertEqual(ast.unparse(fn.returns), return_annotation)

    def test_capacity_hint_helpers_and_serializer_emission(self) -> None:
        """Verify capacity_hint_for_schema delegates to fixed_size_floor and feeds Ros2CdrWriter."""
        helpers = _parse_module("Scripts/schema/generate_ros2_cdr_serializers/generation_helpers.py")
        fixed_floor_fn = _find_function(helpers, "fixed_size_floor")
        self._assert_exact_single_arg_signature(fixed_floor_fn, "field", "Field", "int")

        cap_fn = _find_function(helpers, "capacity_hint_for_schema")
        self._assert_exact_single_arg_signature(cap_fn, "schema", "Schema", "int")
        self.assertTrue(
            any(
                isinstance(node, ast.Call)
                and isinstance(node.func, ast.Name)
                and node.func.id == "fixed_size_floor"
                and [ast.unparse(arg) for arg in node.args] == ["field"]
                for node in ast.walk(cap_fn)
            ),
            "capacity_hint_for_schema must call fixed_size_floor(field)",
        )

        serialization = _parse_module("Scripts/schema/generate_ros2_cdr_serializers/serialization.py")
        gen_fn = _find_function(serialization, "generate_serializers")
        self.assertTrue(
            any(
                isinstance(node, ast.JoinedStr)
                and "new Ros2CdrWriter({capacity_hint_for_schema(schema)})" in ast.unparse(node)
                for node in ast.walk(gen_fn)
            ),
            "generate_serializers must emit new Ros2CdrWriter({capacity_hint_for_schema(schema)})",
        )


if __name__ == "__main__":
    unittest.main()
