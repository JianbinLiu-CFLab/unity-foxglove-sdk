# Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
# SPDX-License-Identifier: Apache-2.0
#
# Module: Scripts/smoke/ros2/regression_checks
# Purpose: AST and regex contract checks for R2FU build and smoke helper scripts.

"""AST and regex contract checks for R2FU build and smoke helper scripts."""

import ast
import re
import unittest
from pathlib import Path

REPO_ROOT = Path(__file__).resolve().parents[4]
JAZZY_BUILD = REPO_ROOT / "Scripts" / "ros2forunity" / "windows" / "jazzy" / "phase138b_r2fu_jazzy_windows_build.py"
JAZZY_BUILD_SECTIONS = REPO_ROOT / "Scripts" / "ros2forunity" / "windows" / "jazzy" / "Decomposed" / "phase138b_r2fu_jazzy_windows_build"
JAZZY_DEFAULTS_TEST = REPO_ROOT / "Scripts" / "ros2forunity" / "windows" / "jazzy" / "regression_checks" / "test_phase138b_build_defaults.py"
HUMBLE_SCRIPTS = REPO_ROOT / "Scripts" / "ros2forunity" / "windows" / "humble"
SMOKE_ROOT = REPO_ROOT / "Scripts" / "smoke" / "ros2"


def _parse(path: Path) -> ast.Module:
    """Parse a Python source file into an AST module."""
    return ast.parse(path.read_text(encoding="utf-8"), filename=str(path))


def _find_function(tree: ast.AST, name: str) -> ast.FunctionDef:
    """Return the first function definition matching the supplied name."""
    for node in ast.walk(tree):
        if isinstance(node, ast.FunctionDef) and node.name == name:
            return node
    raise AssertionError(f"Function not found: {name}")


def _find_class(tree: ast.AST, name: str) -> ast.ClassDef:
    """Return the first class definition matching the supplied name."""
    for node in ast.walk(tree):
        if isinstance(node, ast.ClassDef) and node.name == name:
            return node
    raise AssertionError(f"Class not found: {name}")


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


def _contains_in_comparison(func: ast.AST, needle: str, haystack_name: str | None = None) -> bool:
    """Return True when func contains a literal membership test for needle."""
    for node in ast.walk(func):
        if (
            isinstance(node, ast.Compare)
            and len(node.ops) == 1
            and isinstance(node.ops[0], ast.In)
            and isinstance(node.left, ast.Constant)
            and node.left.value == needle
        ):
            if haystack_name is None:
                return True
            if isinstance(node.comparators[0], ast.Name) and node.comparators[0].id == haystack_name:
                return True
    return False


class R2fuBuildAndSmokeScriptContractTests(unittest.TestCase):
    """Verify AST and regex contracts for R2FU build and ROS 2 smoke scripts."""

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

    def test_rviz_launcher_and_acceptance_payload_guards(self) -> None:
        """RViz launcher reuses shared env helpers and acceptance helpers enforce ADD/MODIFY and float regexes."""
        launcher = _parse(SMOKE_ROOT / "launch_phase128_rviz2.py")
        self.assertEqual("ros2env", _imported_alias(launcher, "_ros2_windows_env"))
        launcher_main = _find_function(launcher, "main")
        self.assertTrue(
            any(
                isinstance(n, ast.Call)
                and ast.unparse(n)
                == "ros2env.build_ros_env(ros2_root, args.rmw, args.discovery_range, args.domain_id, ros_distro='jazzy')"
                for n in ast.walk(launcher_main)
            )
        )
        self.assertTrue(
            any(
                isinstance(n, ast.Call)
                and isinstance(n.func, ast.Attribute)
                and ast.unparse(n.func) == "ros2env.launch_rviz"
                for n in ast.walk(launcher_main)
            )
        )
        self.assertFalse(
            any(isinstance(n, ast.FunctionDef) and n.name == "build_rviz_env" for n in ast.walk(launcher))
        )
        self.assertFalse(
            any(
                isinstance(n, ast.Call)
                and isinstance(n.func, ast.Attribute)
                and ast.unparse(n.func) == "subprocess.Popen"
                for n in ast.walk(launcher)
            )
        )

        marker_tree = _parse(SMOKE_ROOT / "phase130_markerarray_acceptance.py")
        echo_add = _find_function(marker_tree, "echo_markerarray_until_add")
        self.assertTrue(_contains_in_comparison(echo_add, "action: 0", "combined"))
        self.assertFalse(_contains_in_comparison(marker_tree, "action: 3", "output"))

        viz_tree = _parse(SMOKE_ROOT / "phase131_standard_visualization_acceptance.py")
        pos_re_expr = _top_level_assign_value(viz_tree, "POSITIVE_YAML_FLOAT_RE")
        self.assertIsInstance(pos_re_expr, ast.Constant)
        self.assertIn(r"0\.[0-9]*[1-9]", pos_re_expr.value)
        pos_re = re.compile(pos_re_expr.value, re.MULTILINE)
        self.assertIsNotNone(pos_re.search("  - 0.001\n"))
        self.assertIsNone(pos_re.search("  - 0.0\n"))
        self.assertIsNone(pos_re.match("- -1.5\n"))
        viz_main = _find_function(viz_tree, "main")
        self.assertTrue(
            any(
                isinstance(n, ast.Call)
                and isinstance(n.func, ast.Name)
                and n.func.id == "echo_until_tokens"
                and any(ast.unparse(a) == "['action: 0', 'type: 1', 'ns: unity2foxglove']" for a in n.args)
                for n in ast.walk(viz_main)
            )
        )
        self.assertFalse(_contains_in_comparison(viz_tree, "action: 3", "output"))

        std_tree = _parse(SMOKE_ROOT / "phase132_standard_messages_acceptance" / "foundation.py")
        yaml_num_expr = _top_level_assign_value(std_tree, "YAML_NUMBER_RE")
        self.assertIsInstance(yaml_num_expr, ast.Constant)
        self.assertIn("(?:[eE][+-]?[0-9]+)?", yaml_num_expr.value)
        yaml_num_re = re.compile(r"^" + yaml_num_expr.value + r"$")
        for sample in ("0", "-3.5", ".25", "1.5e-4", "-2E+3"):
            self.assertIsNotNone(yaml_num_re.match(sample), sample)
        self.assertIsNone(yaml_num_re.match("nan"))

    def test_humble_validator_builder_inspector_and_smoke_fast_paths(self) -> None:
        """Humble validator, builder, inspector, adapter checks, and smoke helpers keep explicit fast-path guards."""
        foundation = _parse(HUMBLE_SCRIPTS / "validate_r2fu_runtime_package_sections" / "checks_foundation.py")
        runtime = _parse(HUMBLE_SCRIPTS / "validate_r2fu_runtime_package_sections" / "checks_runtime.py")
        inv_fn = _find_function(foundation, "check_inventory")
        self.assertTrue(
            any(
                isinstance(n, ast.Assign)
                and any(isinstance(t, ast.Name) and t.id == "should_hash_dlls" for t in n.targets)
                and ast.unparse(n.value) == "release_gate or not skip_dll_hash"
                for n in ast.walk(inv_fn)
            )
        )
        self.assertTrue(
            any(
                isinstance(n, ast.If)
                and ast.unparse(n.test)
                in (
                    "should_hash_dlls and expected_hash and file_sha256(package_path) != expected_hash",
                    "should_hash_dlls and expected_hash and (file_sha256(package_path) != expected_hash)",
                )
                for n in ast.walk(inv_fn)
            )
        )
        self.assertTrue(any("skipped by fast validation; use --release-gate" in s for s in _all_string_constants(inv_fn)))

        parse_args = _find_function(runtime, "parse_args")
        _find_add_argument_call(parse_args, "--fast")
        _find_add_argument_call(parse_args, "--skip-dll-hash")
        rt_main = _find_function(runtime, "main")
        self.assertTrue(
            any(
                isinstance(n, ast.Assign)
                and any(isinstance(t, ast.Name) and t.id == "skip_dll_hash" for t in n.targets)
                and ast.unparse(n.value)
                in (
                    "(args.fast or args.skip_dll_hash) and not args.release_gate",
                    "(args.fast or args.skip_dll_hash) and (not args.release_gate)",
                )
                for n in ast.walk(rt_main)
            )
        )
        boundaries = _find_function(runtime, "check_package_boundaries")
        self.assertTrue(
            any(ast.unparse(n) == "not core_runtime_has_forbidden_tokens()" for n in ast.walk(boundaries))
        )
        self.assertFalse(
            any(
                isinstance(n, ast.Call)
                and isinstance(n.func, ast.Attribute)
                and n.func.attr == "join"
                and isinstance(n.func.value, ast.Constant)
                and n.func.value.value == "\n"
                for n in ast.walk(boundaries)
            )
        )
        core_scan = _find_function(runtime, "core_runtime_has_forbidden_tokens")
        self.assertTrue(
            any(
                isinstance(n, ast.For)
                and ast.unparse(n.iter) == "iter_files(CORE_PACKAGE / 'Runtime')"
                and any(
                    isinstance(inner, ast.If)
                    and ast.unparse(inner.test) == "any((token in text for token in tokens))"
                    and any(
                        isinstance(s, ast.Return) and isinstance(s.value, ast.Constant) and s.value.value is True
                        for s in inner.body
                    )
                    for inner in ast.walk(n)
                )
                for n in ast.walk(core_scan)
            )
        )

        pkg_files = _parse(HUMBLE_SCRIPTS / "Decomposed" / "build_r2fu_runtime_package" / "02_package_files.py")
        ensure_meta = _find_function(pkg_files, "ensure_generated_meta")
        arg_ann = {a.arg: ast.unparse(a.annotation) if a.annotation else "" for a in ensure_meta.args.args}
        self.assertEqual("set[str]", arg_ann.get("existing_paths"))
        self.assertTrue(
            any(
                isinstance(n, ast.If)
                and ast.unparse(n.test) == "meta_key in existing_paths"
                and any(isinstance(s, ast.Return) for s in n.body)
                for n in ast.walk(ensure_meta)
            )
        )
        self.assertFalse(
            any(
                isinstance(n, ast.Call) and ast.unparse(n) == "path_exists(meta)"
                for n in ast.walk(ensure_meta)
            )
        )
        write_metas = _find_function(pkg_files, "write_generated_metas")
        self.assertTrue(
            any(
                isinstance(n, ast.Assign)
                and any(isinstance(t, ast.Name) and t.id == "existing_paths" for t in n.targets)
                and ast.unparse(n.value) == "{path.as_posix() for path in paths}"
                for n in ast.walk(write_metas)
            )
        )

        inspect_tree = _parse(HUMBLE_SCRIPTS / "inspect_r2fu_runtime_artifact.py")
        artifact_paths = _find_class(inspect_tree, "ArtifactPaths")
        self.assertTrue(
            any(
                isinstance(n, ast.AnnAssign)
                and isinstance(n.target, ast.Name)
                and n.target.id == "force"
                and ast.unparse(n.annotation) == "bool"
                and n.value is not None
                and isinstance(n.value, ast.Constant)
                and n.value.value is False
                for n in artifact_paths.body
            )
        )
        _find_add_argument_call(_find_function(inspect_tree, "parse_args"), "--force")
        self.assertTrue(any("Computed repository root is invalid" in s for s in _all_string_constants(inspect_tree)))
        inspect_zip = _find_function(inspect_tree, "inspect_zip")
        self.assertTrue(
            any(
                isinstance(n, ast.Call)
                and ast.unparse(n)
                == "read_cached_inventory(paths.output, paths.artifact, artifact_hash, inspector_hash)"
                for n in ast.walk(inspect_zip)
            )
        )
        read_cache = _find_function(inspect_tree, "read_cached_inventory")
        read_cache_unparsed = ast.unparse(read_cache)
        self.assertIn("data.get('sha256') == artifact_hash", read_cache_unparsed)
        self.assertIn("data.get('inspectorSha256') == inspector_hash", read_cache_unparsed)
        handlers = [ast.unparse(n.type) for n in ast.walk(read_cache) if isinstance(n, ast.ExceptHandler) and n.type is not None]
        self.assertIn("(json.JSONDecodeError, ValueError, KeyError)", handlers)
        self.assertNotIn("Exception", handlers)

        text_boundaries = _parse(HUMBLE_SCRIPTS / "validate_ros2forunity_package" / "text_boundaries.py")
        tb_fn = _find_function(text_boundaries, "check_text_boundaries")
        tb_src = ast.unparse(tb_fn)
        self.assertIn("runtime_notices = read_text_cached(RUNTIME_NOTICES)", tb_src)
        self.assertNotIn("RUNTIME_INVENTORY.read_text", tb_src)
        self.assertNotIn("runtime_inventory", tb_src)

        env_foundation = _parse(SMOKE_ROOT / "_ros2_windows_env" / "foundation.py")
        self.assertTrue(
            any(
                isinstance(n, ast.AnnAssign)
                and isinstance(n.target, ast.Name)
                and n.target.id == "_QT_PLUGIN_PATH_CACHE"
                and ast.unparse(n.annotation) == "dict[pathlib.Path, pathlib.Path | None]"
                and n.value is not None
                and isinstance(n.value, ast.Dict)
                and not n.value.keys
                for n in env_foundation.body
            )
        )
        env_rviz = _parse(SMOKE_ROOT / "_ros2_windows_env" / "rviz.py")
        self.assertTrue(
            any(
                isinstance(n, ast.Call)
                and ast.unparse(n) == "cached_qt_plugin_path(ros2_root, qt_plugin_candidates)"
                for n in ast.walk(_find_function(env_rviz, "launch_rviz"))
            )
        )
        qt_cache_fn = _find_function(env_rviz, "cached_qt_plugin_path")
        self.assertTrue(
            any(
                isinstance(n, ast.Assign)
                and any(ast.unparse(t) == "_QT_PLUGIN_PATH_CACHE[key]" for t in n.targets)
                and isinstance(n.value, ast.Call)
                and ast.unparse(n.value.func) == "next"
                for n in ast.walk(qt_cache_fn)
            )
        )

        probe_rt = _parse(SMOKE_ROOT / "phase160_humble_lidar_deskew_acceptance" / "probe_runtime.py")
        write_probe = _find_function(probe_rt, "write_probe_script")
        wp_src = ast.unparse(write_probe)
        self.assertIn("text = probe_script_text()", wp_src)
        self.assertTrue(
            any(
                isinstance(n, ast.If)
                and "not path.exists() or path.read_text(" in ast.unparse(n.test)
                and "!= text" in ast.unparse(n.test)
                and any(
                    isinstance(s, ast.Expr)
                    and ast.unparse(s.value) == "path.write_text(text, encoding='utf-8')"
                    for s in n.body
                )
                for n in ast.walk(write_probe)
            )
        )


if __name__ == "__main__":
    unittest.main()
