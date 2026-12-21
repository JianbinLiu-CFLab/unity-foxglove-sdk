# Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
# SPDX-License-Identifier: Apache-2.0
#
# Module: Scripts/smoke/ros2/regression_checks
# Purpose: AST-based structural contracts for Phase 128, 129, 130, and 111F Python scripts.

from __future__ import annotations

import ast
import io
import pathlib
import tokenize
import unittest

REPO_ROOT = pathlib.Path(__file__).resolve().parents[4]
ENV_DIR = REPO_ROOT / "Scripts/smoke/ros2/_ros2_windows_env"


def _parse_ast(rel_or_path: str | pathlib.Path) -> tuple[str, ast.Module]:
    """Read a Python file as UTF-8 and parse it into an AST module."""
    path = rel_or_path if isinstance(rel_or_path, pathlib.Path) else REPO_ROOT / rel_or_path
    text = path.read_text(encoding="utf-8")
    return text, ast.parse(text, filename=str(path))


def _has_purpose_comment(text: str) -> bool:
    """Return True when the file header contains a '# Purpose:' comment token."""
    for tok in tokenize.generate_tokens(io.StringIO(text).readline):
        if tok.type == tokenize.COMMENT and "# Purpose:" in tok.string:
            return True
        if tok.type not in (tokenize.COMMENT, tokenize.NL, tokenize.NEWLINE, tokenize.ENCODING):
            return False
    return False


def _string_constants(tree: ast.AST) -> set[str]:
    """Collect all string literal constant values from an AST subtree."""
    return {
        node.value
        for node in ast.walk(tree)
        if isinstance(node, ast.Constant) and isinstance(node.value, str)
    }


def _imported_names(tree: ast.AST) -> set[str]:
    """Collect imported module names and aliases from an AST subtree."""
    names: set[str] = set()
    for node in ast.walk(tree):
        if isinstance(node, ast.Import):
            for alias in node.names:
                names.add(alias.name)
                if alias.asname:
                    names.add(alias.asname)
        elif isinstance(node, ast.ImportFrom) and node.module:
            names.add(node.module)
    return names


def _func_defs(tree: ast.AST) -> set[str]:
    """Collect all function definition names in an AST subtree."""
    return {node.name for node in ast.walk(tree) if isinstance(node, ast.FunctionDef)}


def _get_func(tree: ast.Module, name: str) -> ast.FunctionDef:
    """Return the unique top-level function definition with the given name."""
    matches = [n for n in tree.body if isinstance(n, ast.FunctionDef) and n.name == name]
    if len(matches) != 1:
        raise AssertionError(f"Expected 1 top-level function {name}, found {len(matches)}")
    return matches[0]


def _call_names(tree: ast.AST) -> set[str]:
    """Collect invoked function and attribute names from an AST subtree."""
    names: set[str] = set()
    for node in ast.walk(tree):
        if isinstance(node, ast.Call):
            if isinstance(node.func, ast.Name):
                names.add(node.func.id)
            elif isinstance(node.func, ast.Attribute):
                names.add(node.func.attr)
    return names


def _assign_targets(tree: ast.AST) -> dict[str, ast.expr]:
    """Map simple assigned variable names to their RHS expressions."""
    assigns: dict[str, ast.expr] = {}
    for node in ast.walk(tree):
        if isinstance(node, ast.Assign):
            for target in node.targets:
                if isinstance(target, ast.Name):
                    assigns[target.id] = node.value
    return assigns


def _stmt_calls(stmt: ast.stmt) -> list[ast.Call]:
    """Return calls performed directly by an expression or simple assignment statement."""
    if isinstance(stmt, ast.Expr) and isinstance(stmt.value, ast.Call):
        return [stmt.value]
    if isinstance(stmt, ast.Assign) and isinstance(stmt.value, ast.Call):
        return [stmt.value]
    return []


class RvizAndR2fuScriptContractTests(unittest.TestCase):
    """AST structural contract checks for Phase 128, 129, 130, and 111F scripts."""

    def _assert_acceptance_common(
        self,
        script_rel: str,
        launcher_rel: str,
        phase_token: str,
        node_name: str,
        tf_topic: str,
        data_topic: str,
        tf_type: str,
        data_type: str,
        expected_wait_topics: tuple[tuple[str, str], ...],
        expected_probe_topics: tuple[str, ...],
    ) -> tuple[str, ast.Module]:
        """Validate common AST contracts shared by Phase 128/129/130 acceptance scripts."""
        script_text, script_tree = _parse_ast(script_rel)
        launcher_text, launcher_tree = _parse_ast(launcher_rel)
        self.assertTrue(_has_purpose_comment(script_text), f"Missing header Purpose comment: {script_rel}")
        self.assertTrue(_has_purpose_comment(launcher_text), f"Missing header Purpose comment: {launcher_rel}")

        imports = _imported_names(script_tree)
        self.assertIn("argparse", imports)
        self.assertIn("_ros2_windows_env", imports)
        self.assertIn("ros2env", imports)

        assigns = _assign_targets(script_tree)
        self.assertIn("DEFAULT_ROS2_ROOT", assigns)
        self.assertEqual(ast.unparse(assigns["DEFAULT_ROS2_ROOT"]), "ros2env.DEFAULT_ROS2_ROOT")
        self.assertEqual(ast.literal_eval(assigns["NODE_NAME"]), node_name)
        self.assertEqual(ast.literal_eval(assigns["TF_TOPIC"]), tf_topic)

        lits = _string_constants(script_tree)
        for token in (phase_token, node_name, tf_topic, data_topic, tf_type, data_type, "--launch-rviz", "--rviz-config", "--rmw", "--discovery-range"):
            self.assertIn(token, lits)

        main_fn = _get_func(script_tree, "main")
        wait_calls: list[tuple[str, str | None, str | None]] = []
        probe_calls: list[str] = []
        for stmt in main_fn.body:
            for call in _stmt_calls(stmt):
                if isinstance(call.func, ast.Attribute) and call.func.attr == "wait_for_publisher":
                    self.assertGreaterEqual(len(call.args), 4)
                    kw = {k.arg: ast.unparse(k.value) for k in call.keywords if k.arg}
                    wait_calls.append((ast.unparse(call.args[3]), kw.get("expected_type"), kw.get("node_name")))
                if isinstance(call.func, ast.Attribute) and call.func.attr == "probe_topic_info":
                    self.assertGreaterEqual(len(call.args), 4)
                    probe_calls.append(ast.unparse(call.args[3]))

        self.assertTrue(wait_calls, f"Missing wait_for_publisher calls in {script_rel}")
        expected_waits = [(topic_sym, type_sym, "NODE_NAME") for topic_sym, type_sym in expected_wait_topics]
        self.assertEqual(wait_calls, expected_waits)
        self.assertEqual(probe_calls, list(expected_probe_topics))

        for node in ast.walk(script_tree):
            if isinstance(node, (ast.List, ast.Tuple)):
                vals = [e.value for e in node.elts if isinstance(e, ast.Constant) and isinstance(e.value, str)]
                self.assertNotEqual(vals[:2], ["run", "rviz2"])
            if isinstance(node, ast.Assign) and isinstance(node.value, ast.Constant) and node.value.value == "SUBNET":
                self.assertFalse(any("ROS_AUTOMATIC_DISCOVERY_RANGE" in ast.unparse(t) for t in node.targets))

        launch_idx = None
        echo_idx = None
        for idx, stmt in enumerate(main_fn.body):
            for call in _stmt_calls(stmt):
                if isinstance(call.func, ast.Name) and call.func.id == "launch_rviz_before_echo":
                    launch_idx = idx
                if (
                    isinstance(call.func, ast.Name)
                    and call.func.id == "print"
                    and call.args
                    and isinstance(call.args[0], ast.Constant)
                    and call.args[0].value == "--- echo /tf ---"
                ):
                    echo_idx = idx
        self.assertIsNotNone(launch_idx, f"Missing unconditional launch_rviz_before_echo call in {script_rel}")
        self.assertIsNotNone(echo_idx, f"Missing unconditional echo /tf print in {script_rel}")
        self.assertLess(launch_idx, echo_idx)

        self.assertIn("argparse", _imported_names(launcher_tree))
        self.assertIn("--dry-run", _string_constants(launcher_tree))

        env_lits: set[str] = set()
        env_calls: set[str] = set()
        env_trees: dict[str, ast.Module] = {}
        for name in ("environment.py", "foundation.py", "process.py", "rviz.py"):
            _, tr = _parse_ast(ENV_DIR / name)
            env_trees[name] = tr
            env_lits |= _string_constants(tr)
            env_calls |= _call_names(tr)
        for token in (
            "ros2-script.py", ".pixi", "ros2-windows", "--no-daemon",
            "topic", "info", "-v", "node", "list", "Publisher count:", "Node name:",
            "--once", "--spin-time", "rviz2.exe", "rviz_ogre_vendor", "gz_math_vendor",
            "ROS_AUTOMATIC_DISCOVERY_RANGE", "RMW_IMPLEMENTATION",
        ):
            self.assertTrue(any(token in lit for lit in env_lits), f"Missing env literal: {token}")
        self.assertIn("Popen", env_calls)

        default_root_fn = _get_func(env_trees["foundation.py"], "default_ros2_root")
        self.assertTrue(
            any(
                isinstance(stmt, ast.Return)
                and isinstance(stmt.value, ast.BinOp)
                and isinstance(stmt.value.op, ast.Div)
                and isinstance(stmt.value.right, ast.JoinedStr)
                and ast.unparse(stmt.value.right) == "f'ros2_{normalized}'"
                for stmt in default_root_fn.body
            ),
            "default_ros2_root must return path ending in f'ros2_{normalized}'",
        )

        build_env_fn = _get_func(env_trees["environment.py"], "build_ros_env")
        self.assertTrue(
            any(
                isinstance(stmt, ast.Assign)
                and [ast.unparse(t) for t in stmt.targets] == ["inherited_rmw"]
                and isinstance(stmt.value, ast.Call)
                and isinstance(stmt.value.func, ast.Attribute)
                and ast.unparse(stmt.value.func) == "env.get"
                and len(stmt.value.args) == 1
                and isinstance(stmt.value.args[0], ast.Constant)
                and stmt.value.args[0].value == "RMW_IMPLEMENTATION"
                for stmt in build_env_fn.body
            ),
            "build_ros_env must read inherited_rmw = env.get('RMW_IMPLEMENTATION')",
        )
        return script_text, script_tree

    def test_phase129_script_contracts(self) -> None:
        """Validate Phase 129 PointCloud2 acceptance and launcher script AST contracts."""
        _, tree = self._assert_acceptance_common(
            "Scripts/smoke/ros2/phase129_pointcloud2_acceptance.py",
            "Scripts/smoke/ros2/launch_phase129_rviz2.py",
            "phase129", "unity2foxglove_phase129_pointcloud2", "/tf", "/points",
            "tf2_msgs/msg/TFMessage", "sensor_msgs/msg/PointCloud2",
            expected_wait_topics=(("POINTS_TOPIC", "POINTS_MSG_TYPE"),),
            expected_probe_topics=("TF_TOPIC",),
        )
        assigns = _assign_targets(tree)
        self.assertEqual(ast.literal_eval(assigns["EXPECTED_POINT_COUNT"]), 1000)
        self.assertEqual(ast.unparse(assigns["EXPECTED_ROW_STEP"]), "EXPECTED_POINT_COUNT * EXPECTED_POINT_STEP")
        self.assertIn("probe_node_list", _call_names(tree))
        lits = _string_constants(tree)
        for token in ("node list did not include", "continuing with publisher endpoint and echo checks", "topic info -v /tf (diagnostic)", "map", "base_link", "point_cloud_sensor", "height: 1", "fields:", "data:"):
            self.assertTrue(any(token in lit for lit in lits), f"Missing phase129 literal: {token}")

    def test_phase130_script_contracts(self) -> None:
        """Validate Phase 130 MarkerArray acceptance and launcher script AST contracts."""
        _, tree = self._assert_acceptance_common(
            "Scripts/smoke/ros2/phase130_markerarray_acceptance.py",
            "Scripts/smoke/ros2/launch_phase130_rviz2.py",
            "phase130", "unity2foxglove_phase130_markerarray", "/tf", "/markers",
            "tf2_msgs/msg/TFMessage", "visualization_msgs/msg/MarkerArray",
            expected_wait_topics=(("TF_TOPIC", "TF_MSG_TYPE"), ("MARKERS_TOPIC", "MARKERS_MSG_TYPE")),
            expected_probe_topics=(),
        )
        lits = _string_constants(tree)
        for token in ("frame_id: map", "child_frame_id: phase130_marker_origin", "ns: unity2foxglove", "type: 1", "action: 0", "sec: 0", "nanosec: 0"):
            self.assertTrue(any(token in lit for lit in lits), f"Missing phase130 literal: {token}")
        funcs = _func_defs(tree)
        for local_def in ("build_ros_env", "validate_ros2_root", "run_ros2", "probe_node_list", "probe_topic_info", "wait_for_publisher", "echo_once", "launch_rviz"):
            self.assertNotIn(local_def, funcs)

    def test_phase128_script_contracts(self) -> None:
        """Validate Phase 128 TF and LaserScan acceptance and launcher script AST contracts."""
        _, tree = self._assert_acceptance_common(
            "Scripts/smoke/ros2/phase128_rviz2_acceptance.py",
            "Scripts/smoke/ros2/launch_phase128_rviz2.py",
            "phase128", "unity2foxglove_phase128_rviz2", "/tf", "/scan",
            "tf2_msgs/msg/TFMessage", "sensor_msgs/msg/LaserScan",
            expected_wait_topics=(("SCAN_TOPIC", "SCAN_MSG_TYPE"),),
            expected_probe_topics=("TF_TOPIC",),
        )
        self.assertIn("probe_node_list", _call_names(tree))
        self.assertIn("isfinite", _call_names(tree))
        lits = _string_constants(tree)
        for token in ("node list did not include", "continuing with publisher endpoint and echo checks", "topic info -v /tf (diagnostic)", "map", "base_link", "laser"):
            self.assertTrue(any(token in lit for lit in lits), f"Missing phase128 literal: {token}")

    def test_phase111f_packaging_and_build_script_contracts(self) -> None:
        """Validate Phase 111F packaging, validator, and Windows build script AST contracts."""
        gen_funcs: set[str] = set()
        gen_assigns: dict[str, ast.expr] = {}
        gen_lits: set[str] = set()
        for rel in (
            "Scripts/ros2forunity/windows/jazzy/build_r2fu_runtime_package.py",
            "Scripts/ros2forunity/windows/jazzy/Decomposed/build_r2fu_runtime_package/02_package_files.py",
            "Scripts/ros2forunity/windows/jazzy/Decomposed/build_r2fu_runtime_package/03_runtime_extraction_and_patching.py",
            "Scripts/ros2forunity/windows/jazzy/Decomposed/build_r2fu_runtime_package/04_build_pipeline.py",
        ):
            _, tr = _parse_ast(rel)
            gen_funcs |= _func_defs(tr)
            gen_assigns.update(_assign_targets(tr))
            gen_lits |= _string_constants(tr)
        for fn in ("collect_local_patch_overlays", "apply_local_patch_overlays", "make_writable_onerror", "make_writable_onexc"):
            self.assertIn(fn, gen_funcs)
        self.assertIn("LEAKY_UPSTREAM_EXAMPLES", gen_assigns)
        self.assertTrue(any("runtime_asmdef" in fn for fn in gen_funcs | set(gen_assigns) | gen_lits))
        for token in ("PackageInfo.FindForAssetPath", "UNITY_EDITOR"):
            self.assertTrue(any(token in lit for lit in gen_lits), f"Missing generator literal: {token}")

        val_funcs: set[str] = set()
        val_lits: set[str] = set()
        for rel in (
            "Scripts/ros2forunity/windows/jazzy/validate_r2fu_runtime_package/sections/checks.py",
            "Scripts/ros2forunity/windows/jazzy/validate_r2fu_runtime_package/sections/checks_runtime.py",
        ):
            _, tr = _parse_ast(rel)
            val_funcs |= _func_defs(tr)
            val_lits |= _string_constants(tr)
        self.assertIn("check_runtime_source_patches", val_funcs)
        self.assertIn("check_generator_alignment", val_funcs)
        self.assertTrue(any("Stopwatch.Frequency" in lit for lit in val_lits))
        self.assertTrue(any("leaky upstream examples pruned" in lit for lit in val_lits))

        _, build_tree = _parse_ast("Scripts/ros2forunity/windows/jazzy/phase138b_r2fu_jazzy_windows_build.py")
        _, safety_tree = _parse_ast("Scripts/ros2forunity/windows/jazzy/Decomposed/phase138b_r2fu_jazzy_windows_build/safety_and_environment.py")
        build_funcs = _func_defs(build_tree) | _func_defs(safety_tree)
        build_lits = _string_constants(build_tree) | _string_constants(safety_tree)
        self.assertIn("kill_process_tree_windows", build_funcs)
        self.assertIn("is_contaminating_python_path", build_funcs)
        self.assertTrue(any("taskkill" in lit for lit in build_lits))
        self.assertTrue(any("miniconda" in lit for lit in build_lits))

        run_cmd_fn = _get_func(build_tree, "run_command")
        self.assertTrue(
            any(
                isinstance(node, ast.Assign)
                and [ast.unparse(t) for t in node.targets] == ["exit_code"]
                and isinstance(node.value, ast.IfExp)
                and isinstance(node.value.test, ast.Name)
                and node.value.test.id == "timed_out"
                and isinstance(node.value.body, ast.Constant)
                and node.value.body.value == 124
                for node in ast.walk(run_cmd_fn)
            ),
            "run_command must assign exit_code = 124 if timed_out else ...",
        )

        verify_cl_fn = _get_func(safety_tree, "verify_cl_compile")
        cleanup_found = False
        for node in ast.walk(verify_cl_fn):
            if isinstance(node, ast.Try):
                for final_stmt in node.finalbody:
                    if (
                        isinstance(final_stmt, ast.For)
                        and isinstance(final_stmt.target, ast.Name)
                        and final_stmt.target.id == "probe"
                        and isinstance(final_stmt.iter, ast.Tuple)
                        and [ast.unparse(e) for e in final_stmt.iter.elts] == ["source", "obj"]
                    ):
                        for inner in ast.walk(final_stmt):
                            if (
                                isinstance(inner, ast.Call)
                                and isinstance(inner.func, ast.Attribute)
                                and isinstance(inner.func.value, ast.Name)
                                and inner.func.value.id == "probe"
                                and inner.func.attr == "unlink"
                            ):
                                cleanup_found = True
        self.assertTrue(cleanup_found, "verify_cl_compile finally block must unlink probe files in (source, obj)")


if __name__ == "__main__":
    unittest.main()
