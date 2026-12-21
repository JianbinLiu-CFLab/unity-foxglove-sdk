# Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
# SPDX-License-Identifier: Apache-2.0
#
# Module: Scripts/smoke/ros2/regression_checks
# Purpose: AST and behavior contracts for Remote Gateway, architecture coupling, and sample sync scripts.

from __future__ import annotations

import ast
import importlib.util
import io
import pathlib
import tempfile
import tokenize
import unittest

REPO_ROOT = pathlib.Path(__file__).resolve().parents[4]


def _parse_module(rel_path: str) -> tuple[str, ast.Module]:
    """Read a repository Python file as UTF-8 and return its text and AST."""
    path = REPO_ROOT / rel_path
    text = path.read_text(encoding="utf-8")
    return text, ast.parse(text, filename=str(path))


def _load_module(rel_path: str, name: str):
    """Import a repository Python script by relative path for behavior checks."""
    path = REPO_ROOT / rel_path
    spec = importlib.util.spec_from_file_location(name, path)
    if spec is None or spec.loader is None:
        raise AssertionError(f"Could not load module spec for {rel_path}")
    module = importlib.util.module_from_spec(spec)
    import sys

    sys.modules[name] = module
    try:
        spec.loader.exec_module(module)
    except Exception:
        sys.modules.pop(name, None)
        raise
    return module


def _leading_comments(text: str) -> list[str]:
    """Return all comment tokens in the file header before the first code token."""
    comments: list[str] = []
    for tok in tokenize.generate_tokens(io.StringIO(text).readline):
        if tok.type == tokenize.COMMENT:
            comments.append(tok.string)
        elif tok.type not in (tokenize.NL, tokenize.NEWLINE, tokenize.ENCODING):
            break
    return comments


def _top_level_assigns(tree: ast.Module) -> dict[str, ast.expr]:
    """Map simple top-level variable names to their assigned AST expressions."""
    assigns: dict[str, ast.expr] = {}
    for stmt in tree.body:
        if isinstance(stmt, ast.Assign):
            for target in stmt.targets:
                if isinstance(target, ast.Name):
                    assigns[target.id] = stmt.value
    return assigns


def _get_func(tree: ast.Module, name: str) -> ast.FunctionDef:
    """Return the unique top-level function definition with the given name."""
    matches = [n for n in tree.body if isinstance(n, ast.FunctionDef) and n.name == name]
    if len(matches) != 1:
        raise AssertionError(f"Expected 1 top-level function {name!r}, found {len(matches)}")
    return matches[0]


def _arg_calls(func: ast.FunctionDef) -> dict[str, ast.Call]:
    """Map CLI option flags passed to parser.add_argument() to their call nodes."""
    calls: dict[str, ast.Call] = {}
    for node in ast.walk(func):
        if (
            isinstance(node, ast.Call)
            and isinstance(node.func, ast.Attribute)
            and node.func.attr == "add_argument"
            and node.args
            and isinstance(node.args[0], ast.Constant)
            and isinstance(node.args[0].value, str)
        ):
            calls[node.args[0].value] = node
    return calls


def _keyword_value(call: ast.Call, name: str) -> ast.expr | None:
    """Return the AST value expression for a named keyword argument, if present."""
    for kw in call.keywords:
        if kw.arg == name:
            return kw.value
    return None


def _string_tuple(expr: ast.expr | None) -> tuple[str, ...] | None:
    """Extract a tuple or list of string literals, or return None."""
    if not isinstance(expr, (ast.Tuple, ast.List)):
        return None
    items: list[str] = []
    for elt in expr.elts:
        if not isinstance(elt, ast.Constant) or not isinstance(elt.value, str):
            return None
        items.append(elt.value)
    return tuple(items)


def _path_div_parts(expr: ast.expr) -> tuple[str, ...] | None:
    """Flatten a left-associated Path division chain into its root name and string segments."""
    parts: list[str] = []
    current = expr
    while isinstance(current, ast.BinOp) and isinstance(current.op, ast.Div):
        if not isinstance(current.right, ast.Constant) or not isinstance(current.right.value, str):
            return None
        parts.append(current.right.value)
        current = current.left
    if not isinstance(current, ast.Name):
        return None
    parts.append(current.id)
    parts.reverse()
    return tuple(parts)


class GatewayAndGovernanceScriptContractTests(unittest.TestCase):
    """AST and behavior contracts for Phase 171 and Phase 126 Python tooling."""

    def test_build_foxglove_c_win64_contracts(self) -> None:
        """Verify Remote Gateway native build script staging, artifacts, and CLI guards."""
        _, tree = _parse_module("Scripts/remotegateway/build_foxglove_c_win64.py")
        assigns = _top_level_assigns(tree)

        staging = assigns.get("STAGING_RELATIVE")
        self.assertIsInstance(staging, ast.Constant)
        self.assertEqual("build/remotegateway/foxglove-c-win64", staging.value)

        approved = _string_tuple(assigns.get("APPROVED_ARTIFACTS"))
        self.assertEqual(("foxglove.dll", "foxglove.dll.lib"), approved)

        parse_args = _get_func(tree, "parse_args")
        options = _arg_calls(parse_args)
        for flag in ("--copy-to-package", "--update-package-manifest"):
            self.assertIn(flag, options)
            action = _keyword_value(options[flag], "action")
            self.assertIsInstance(action, ast.Constant)
            self.assertEqual("store_true", action.value)

        main_func = _get_func(tree, "main")
        cargo_calls = [
            node
            for node in ast.walk(main_func)
            if isinstance(node, ast.Call)
            and isinstance(node.func, ast.Name)
            and node.func.id == "run"
            and node.args
            and _string_tuple(node.args[0]) == ("cargo", "build", "--release", "--features", "remote-access")
        ]
        self.assertEqual(1, len(cargo_calls))

        guard_ifs = [
            node
            for node in ast.walk(main_func)
            if isinstance(node, ast.If)
            and isinstance(node.test, ast.BoolOp)
            and isinstance(node.test.op, ast.And)
            and len(node.test.values) == 2
            and isinstance(node.test.values[0], ast.Attribute)
            and node.test.values[0].attr == "update_package_manifest"
            and isinstance(node.test.values[1], ast.UnaryOp)
            and isinstance(node.test.values[1].op, ast.Not)
            and isinstance(node.test.values[1].operand, ast.Attribute)
            and node.test.values[1].operand.attr == "copy_to_package"
            and any(isinstance(stmt, ast.Raise) for stmt in node.body)
        ]
        self.assertEqual(1, len(guard_ifs))

    def test_analyze_coupling_contracts(self) -> None:
        """Verify architecture coupling script headers, CLI options, report keys, and rendering."""
        rel_path = "Scripts/architecture/analyze_coupling.py"
        text, tree = _parse_module(rel_path)

        header = _leading_comments(text)
        for marker in ("# Purpose:", "# Usage:", "# Inputs:", "# Outputs:"):
            self.assertTrue(
                any(marker in line for line in header),
                f"Missing header comment marker {marker!r} in {rel_path}",
            )

        parse_args = _get_func(tree, "parse_args")
        options = _arg_calls(parse_args)
        self.assertIn("--format", options)
        self.assertEqual(("text", "json"), _string_tuple(_keyword_value(options["--format"], "choices")))
        self.assertIn("--output", options)

        build_report = _get_func(tree, "build_report")
        returns = [n.value for n in ast.walk(build_report) if isinstance(n, ast.Return) and isinstance(n.value, ast.Dict)]
        self.assertEqual(1, len(returns))
        report_entries = {
            k.value: v
            for k, v in zip(returns[0].keys, returns[0].values)
            if isinstance(k, ast.Constant) and isinstance(k.value, str)
        }
        self.assertIn("largest_csharp_files", report_entries)
        largest_expr = report_entries["largest_csharp_files"]
        self.assertTrue(
            any(
                isinstance(n, ast.Call) and isinstance(n.func, ast.Name) and n.func.id == "top_hotspots"
                for n in ast.walk(largest_expr)
            )
        )
        self.assertIn("asmdef_cycles", report_entries)
        cycles_expr = report_entries["asmdef_cycles"]
        self.assertIsInstance(cycles_expr, ast.Call)
        self.assertIsInstance(cycles_expr.func, ast.Name)
        self.assertEqual("find_asmdef_cycles", cycles_expr.func.id)

        mod = _load_module(rel_path, "_p10_analyze_coupling")
        rendered = mod.render_text(
            {
                "repo_root": "/repo",
                "tracked_file_count": 3,
                "csharp_file_count": 1,
                "largest_csharp_files": [
                    {
                        "path": "Example.cs",
                        "namespace": "Example",
                        "line_count": 120,
                        "fan_in": ["A.cs"],
                        "fan_out": ["B", "C"],
                    }
                ],
                "asmdefs": [],
                "asmdef_cycles": [],
                "tracked_root_private_paths": [],
                "tracked_nested_developer_paths": [],
                "default_test_private_references": [],
            }
        )
        self.assertIn("fan-in=1", rendered)
        self.assertIn("fan-out=2", rendered)
        self.assertIn("Asmdef cycles:", rendered)

    def test_sync_full_demo_contracts(self) -> None:
        """Verify Full Demo sample sync script roots, validate mode, and stale detection."""
        rel_path = "Scripts/samples/sync_full_demo.py"
        _, tree = _parse_module(rel_path)
        assigns = _top_level_assigns(tree)

        self.assertEqual(
            ("DEMO_ASSETS", "Scripts", "FullDemoVisualization"),
            _path_div_parts(assigns["FULL_DEMO_VISUALIZATION_SCRIPTS"]),
        )
        self.assertEqual(
            ("DEMO_ASSETS", "Scripts", "FoxRun"),
            _path_div_parts(assigns["FOXRUN_SCRIPTS"]),
        )

        parse_args = _get_func(tree, "parse_args")
        options = _arg_calls(parse_args)
        self.assertIn("--mode", options)
        choices = _string_tuple(_keyword_value(options["--mode"], "choices"))
        self.assertIsNotNone(choices)
        self.assertIn("validate", choices)

        main_func = _get_func(tree, "main")
        validate_ifs = [
            node
            for node in ast.walk(main_func)
            if isinstance(node, ast.If)
            and isinstance(node.test, ast.Compare)
            and isinstance(node.test.left, ast.Attribute)
            and node.test.left.attr == "mode"
            and len(node.test.ops) == 1
            and isinstance(node.test.ops[0], ast.Eq)
            and len(node.test.comparators) == 1
            and isinstance(node.test.comparators[0], ast.Constant)
            and node.test.comparators[0].value == "validate"
            and any(
                isinstance(n, ast.Call)
                and isinstance(n.func, ast.Name)
                and n.func.id == "validate_file_maps"
                for stmt in node.body
                for n in ast.walk(stmt)
            )
            and any(
                isinstance(n, ast.Return)
                and isinstance(n.value, ast.Name)
                and n.value.id == "EXIT_FAILURE"
                for stmt in node.body
                for n in ast.walk(stmt)
            )
        ]
        self.assertEqual(1, len(validate_ifs))

        mod = _load_module(rel_path, "_p10_sync_full_demo")
        with tempfile.TemporaryDirectory() as tmp:
            root = pathlib.Path(tmp)
            src = root / "src.txt"
            dst = root / "dst.txt"
            src.write_bytes(b"expected")
            self.assertEqual([], mod.validate_file_maps([(src, src)]))
            missing = mod.validate_file_maps([(src, dst)])
            self.assertEqual(1, len(missing))
            self.assertIn("missing destination:", missing[0])
            dst.write_bytes(b"stale")
            stale = mod.validate_file_maps([(src, dst)])
            self.assertEqual(1, len(stale))
            self.assertIn("stale destination:", stale[0])


if __name__ == "__main__":
    unittest.main()
