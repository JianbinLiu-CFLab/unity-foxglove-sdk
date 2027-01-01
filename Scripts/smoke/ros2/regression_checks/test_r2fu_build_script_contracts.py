# Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
# SPDX-License-Identifier: Apache-2.0
#
# Module: Scripts/smoke/ros2/regression_checks
# Purpose: AST contract checks for R2FU Jazzy Windows build helper scripts.

"""AST contract checks for R2FU Jazzy Windows build helper scripts."""

import ast
import unittest
from pathlib import Path

REPO_ROOT = Path(__file__).resolve().parents[4]
JAZZY_BUILD = REPO_ROOT / "Scripts" / "ros2forunity" / "windows" / "jazzy" / "build_r2fu_jazzy_windows.py"
JAZZY_BUILD_SECTIONS = REPO_ROOT / "Scripts" / "ros2forunity" / "windows" / "jazzy" / "build_r2fu_jazzy_windows"
JAZZY_DEFAULTS_TEST = REPO_ROOT / "Scripts" / "ros2forunity" / "windows" / "jazzy" / "regression_checks" / "test_build_jazzy_defaults.py"


def _parse(path: Path) -> ast.Module:
    """Parse a Python source file into an AST module."""
    return ast.parse(path.read_text(encoding="utf-8"), filename=str(path))


def _find_function(tree: ast.AST, name: str) -> ast.FunctionDef:
    """Return the first function definition matching the supplied name."""
    for node in ast.walk(tree):
        if isinstance(node, ast.FunctionDef) and node.name == name:
            return node
    raise AssertionError(f"Function not found: {name}")


def _top_level_assign_value(tree: ast.Module, name: str) -> ast.expr:
    """Return the assigned expression for a top-level constant name."""
    for node in tree.body:
        if isinstance(node, ast.Assign):
            for target in node.targets:
                if isinstance(target, ast.Name) and target.id == name:
                    return node.value
    raise AssertionError(f"Top-level assignment not found: {name}")


def _find_add_argument_call(func: ast.FunctionDef, option: str) -> ast.Call:
    """Return the argparse add_argument call registering the given option flag."""
    for node in ast.walk(func):
        if (
            isinstance(node, ast.Call)
            and isinstance(node.func, ast.Attribute)
            and node.func.attr == "add_argument"
            and node.args
            and isinstance(node.args[0], ast.Constant)
            and node.args[0].value == option
        ):
            return node
    raise AssertionError(f"add_argument({option!r}) not found in {func.name}")


def _keyword_value(call: ast.Call, name: str) -> ast.expr | None:
    """Return the AST expression for a keyword argument if present."""
    for kw in call.keywords:
        if kw.arg == name:
            return kw.value
    return None


def _all_string_constants(tree: ast.AST) -> set[str]:
    """Collect every string literal constant in an AST."""
    return {
        node.value
        for node in ast.walk(tree)
        if isinstance(node, ast.Constant) and isinstance(node.value, str)
    }


def _imported_alias(tree: ast.AST, module_name: str) -> str | None:
    """Return the alias bound to an imported module name, if imported."""
    for node in ast.walk(tree):
        if isinstance(node, ast.Import):
            for alias in node.names:
                if alias.name == module_name:
                    return alias.asname or alias.name
    return None


class R2fuBuildScriptContractTests(unittest.TestCase):
    """Verify AST contracts for R2FU Jazzy Windows build scripts."""

    def test_jazzy_build_defaults_and_regression_test(self) -> None:
        """Jazzy build helper defaults stay repo-local and regression-tested."""
        tree = _parse(JAZZY_BUILD)
        self.assertEqual(
            "pathlib.Path(__file__).resolve().parents[4] / 'build' / 'r2fu-jazzy-win64'",
            ast.unparse(_top_level_assign_value(tree, "DEFAULT_BUILD_ROOT")),
        )
        self.assertEqual(
            "DEFAULT_BUILD_ROOT / 'work'",
            ast.unparse(_top_level_assign_value(tree, "DEFAULT_WORK_ROOT")),
        )
        self.assertEqual(
            "DEFAULT_BUILD_ROOT / 'tmp'",
            ast.unparse(_top_level_assign_value(tree, "DEFAULT_TEMP_ROOT")),
        )
        parse_args = _find_function(tree, "parse_args")
        work_call = _find_add_argument_call(parse_args, "--work-root")
        temp_call = _find_add_argument_call(parse_args, "--temp-root")
        self.assertEqual("str(DEFAULT_WORK_ROOT)", ast.unparse(_keyword_value(work_call, "default")))
        self.assertEqual("str(DEFAULT_TEMP_ROOT)", ast.unparse(_keyword_value(temp_call, "default")))
        for node in ast.walk(tree):
            if isinstance(node, ast.keyword) and node.arg == "default" and isinstance(node.value, ast.Constant):
                self.assertNotIn(node.value.value, (r"D:\r", r"D:\t"))

        test_tree = _parse(JAZZY_DEFAULTS_TEST)
        self.assertEqual(
            "ROOT / 'build' / 'r2fu-jazzy-win64'",
            ast.unparse(_top_level_assign_value(test_tree, "EXPECTED_ROOT")),
        )
        defaults_test = _find_function(test_tree, "test_default_roots_stay_under_consolidated_build_root")
        self.assertTrue(
            any(
                isinstance(n, ast.Call)
                and ast.unparse(n) == "module.parse_args([])"
                for n in ast.walk(defaults_test)
            )
        )
        endswith_checks = {
            (ast.unparse(n.func), n.args[0].value)
            for n in ast.walk(defaults_test)
            if (
                isinstance(n, ast.Call)
                and isinstance(n.func, ast.Attribute)
                and n.func.attr == "endswith"
                and len(n.args) == 1
                and isinstance(n.args[0], ast.Constant)
                and isinstance(n.args[0].value, str)
            )
        }
        for expected in (
            ("str(work_root).endswith", "build/r2fu-jazzy-win64/work"),
            ("str(work_root).endswith", r"build\r2fu-jazzy-win64\work"),
            ("str(temp_root).endswith", "build/r2fu-jazzy-win64/tmp"),
            ("str(temp_root).endswith", r"build\r2fu-jazzy-win64\tmp"),
        ):
            self.assertIn(expected, endswith_checks)

    def test_jazzy_build_hardening_contracts(self) -> None:
        """Jazzy build script rejects unsafe cmd paths, filters Python contamination, and overrides evidence path."""
        main_tree = _parse(JAZZY_BUILD)
        safety_tree = _parse(JAZZY_BUILD_SECTIONS / "safety_and_environment.py")
        pipeline_tree = _parse(JAZZY_BUILD_SECTIONS / "build_pipeline.py")

        self.assertIsNotNone(_imported_alias(main_tree, "re"))
        parse_args = _find_function(main_tree, "parse_args")
        _find_add_argument_call(parse_args, "--evidence-path")
        self.assertIsNotNone(_top_level_assign_value(main_tree, "DEFAULT_EVIDENCE_PATH"))
        main_fn = _find_function(main_tree, "main")
        main_src = ast.unparse(main_fn)
        self.assertIn("args.evidence_path", main_src)
        self.assertIn("DEFAULT_EVIDENCE_PATH", main_src)
        self.assertFalse(
            any(
                isinstance(n, ast.BinOp)
                and isinstance(n.op, ast.Div)
                and isinstance(n.left, ast.Name)
                and n.left.id == "repo_root"
                and isinstance(n.right, ast.Constant)
                and n.right.value == "Developer"
                for n in ast.walk(main_tree)
            )
        )

        capture = _find_function(safety_tree, "capture_cmd_environment")
        reject_calls = [
            n for n in ast.walk(capture)
            if isinstance(n, ast.Call)
            and ast.unparse(n) == "reject_cmd_shell_unsafe_path('VsDevCmd.bat', vs_dev_cmd)"
        ]
        run_calls = [
            n for n in ast.walk(capture)
            if isinstance(n, ast.Call)
            and isinstance(n.func, ast.Attribute)
            and ast.unparse(n.func) == "subprocess.run"
        ]
        self.assertEqual(1, len(reject_calls))
        self.assertEqual(1, len(run_calls))
        self.assertLess(reject_calls[0].lineno, run_calls[0].lineno)

        reject_fn = _find_function(safety_tree, "reject_cmd_shell_unsafe_path")
        self.assertIn('"%&|^<>\r\n', _all_string_constants(reject_fn))
        self.assertTrue(
            any(
                isinstance(n, ast.If)
                and ast.unparse(n.test) == "unsafe is not None"
                and any(isinstance(s, ast.Raise) for s in n.body)
                for n in ast.walk(reject_fn)
            )
        )

        contam_fn = _find_function(safety_tree, "is_contaminating_python_path")
        self.assertTrue(
            any(
                isinstance(n, ast.Call)
                and ast.unparse(n) == "re.search('python3[0-9]{2,}', lower)"
                for n in ast.walk(contam_fn)
            )
        )
        scrub_fn = _find_function(safety_tree, "scrub_environment")
        for node in ast.walk(scrub_fn):
            if isinstance(node, ast.Assign):
                for target in node.targets:
                    if ast.unparse(target) == "cleaned['Path']":
                        self.fail("scrub_environment must keep one canonical uppercase PATH key")
        self.assertTrue(
            any(
                isinstance(n, ast.Assign)
                and any(ast.unparse(t) == "cleaned['PATH']" for t in n.targets)
                and ast.unparse(n.value) == "merged_path"
                for n in ast.walk(scrub_fn)
            )
        )

        patch_fn = _find_function(pipeline_tree, "patch_ros2cs_jazzy_windows_standalone")
        self.assertTrue(
            any(
                isinstance(n, ast.Assign)
                and any(isinstance(t, ast.Name) and t.id == "pattern" for t in n.targets)
                and isinstance(n.value, ast.Call)
                and ast.unparse(n.value.func) == "re.compile"
                for n in ast.walk(patch_fn)
            )
        )
        self.assertTrue(any("third_party_standalone_libs" in s for s in _all_string_constants(patch_fn)))
        for node in ast.walk(patch_fn):
            if isinstance(node, ast.Assign):
                for target in node.targets:
                    if isinstance(target, ast.Name) and target.id == "old":
                        self.fail("patch_ros2cs_jazzy_windows_standalone must not revert to literal old block matching")


if __name__ == "__main__":
    unittest.main()
