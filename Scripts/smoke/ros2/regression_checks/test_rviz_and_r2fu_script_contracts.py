# Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
# SPDX-License-Identifier: Apache-2.0
#
# Module: Scripts/smoke/ros2/regression_checks
# Purpose: AST-based structural contracts for Phase 128, 129, 130, and 111F Python scripts.

from __future__ import annotations

import ast
import pathlib
import unittest

REPO_ROOT = pathlib.Path(__file__).resolve().parents[4]
ENV_DIR = REPO_ROOT / "Scripts/smoke/ros2/_ros2_windows_env"


def _parse_ast(rel_or_path: str | pathlib.Path) -> tuple[str, ast.Module]:
    path = rel_or_path if isinstance(rel_or_path, pathlib.Path) else REPO_ROOT / rel_or_path
    text = path.read_text(encoding="utf-8")
    return text, ast.parse(text, filename=str(path))


def _string_constants(tree: ast.AST) -> set[str]:
    return {
        node.value
        for node in ast.walk(tree)
        if isinstance(node, ast.Constant) and isinstance(node.value, str)
    }


def _imported_names(tree: ast.AST) -> set[str]:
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
    return {node.name for node in ast.walk(tree) if isinstance(node, ast.FunctionDef)}


def _call_names(tree: ast.AST) -> set[str]:
    names: set[str] = set()
    for node in ast.walk(tree):
        if isinstance(node, ast.Call):
            if isinstance(node.func, ast.Name):
                names.add(node.func.id)
            elif isinstance(node.func, ast.Attribute):
                names.add(node.func.attr)
    return names


def _assign_targets(tree: ast.AST) -> dict[str, ast.expr]:
    assigns: dict[str, ast.expr] = {}
    for node in ast.walk(tree):
        if isinstance(node, ast.Assign):
            for target in node.targets:
                if isinstance(target, ast.Name):
                    assigns[target.id] = node.value
    return assigns


class RvizAndR2fuScriptContractTests(unittest.TestCase):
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
    ) -> tuple[str, ast.Module]:
        script_text, script_tree = _parse_ast(script_rel)
        launcher_text, launcher_tree = _parse_ast(launcher_rel)
        self.assertIn("# Purpose:", script_text)
        self.assertIn("# Purpose:", launcher_text)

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

        for call in ast.walk(script_tree):
            if isinstance(call, ast.Call) and isinstance(call.func, ast.Attribute) and call.func.attr == "wait_for_publisher":
                kw = {k.arg: ast.unparse(k.value) for k in call.keywords if k.arg}
                self.assertEqual(kw.get("node_name"), "NODE_NAME")

        for node in ast.walk(script_tree):
            if isinstance(node, (ast.List, ast.Tuple)):
                vals = [e.value for e in node.elts if isinstance(e, ast.Constant) and isinstance(e.value, str)]
                self.assertNotEqual(vals[:2], ["run", "rviz2"])
            if isinstance(node, ast.Assign) and isinstance(node.value, ast.Constant) and node.value.value == "SUBNET":
                self.assertFalse(any("ROS_AUTOMATIC_DISCOVERY_RANGE" in ast.unparse(t) for t in node.targets))

        main_fn = next(n for n in script_tree.body if isinstance(n, ast.FunctionDef) and n.name == "main")
        launch_line = None
        echo_line = None
        for node in ast.walk(main_fn):
            if isinstance(node, ast.Call) and isinstance(node.func, ast.Name) and node.func.id == "launch_rviz_before_echo":
                launch_line = node.lineno
            if isinstance(node, ast.Call) and isinstance(node.func, ast.Name) and node.func.id == "print":
                if node.args and isinstance(node.args[0], ast.Constant) and node.args[0].value == "--- echo /tf ---":
                    echo_line = node.lineno
        self.assertIsNotNone(launch_line)
        self.assertIsNotNone(echo_line)
        self.assertLess(launch_line, echo_line)

        self.assertIn("argparse", _imported_names(launcher_tree))
        self.assertIn("--dry-run", _string_constants(launcher_tree))

        env_lits: set[str] = set()
        env_calls: set[str] = set()
        env_text_combined = ""
        for name in ("environment.py", "foundation.py", "process.py", "rviz.py"):
            t, tr = _parse_ast(ENV_DIR / name)
            env_text_combined += "\n" + t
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
        self.assertIn("ros2_{normalized}", env_text_combined)
        self.assertIn('env.get("RMW_IMPLEMENTATION")', env_text_combined)
        return script_text, script_tree

    def test_phase129_script_contracts(self) -> None:
        _, tree = self._assert_acceptance_common(
            "Scripts/smoke/ros2/phase129_pointcloud2_acceptance.py",
            "Scripts/smoke/ros2/launch_phase129_rviz2.py",
            "phase129", "unity2foxglove_phase129_pointcloud2", "/tf", "/points",
            "tf2_msgs/msg/TFMessage", "sensor_msgs/msg/PointCloud2",
        )
        assigns = _assign_targets(tree)
        self.assertEqual(ast.literal_eval(assigns["EXPECTED_POINT_COUNT"]), 1000)
        self.assertEqual(ast.unparse(assigns["EXPECTED_ROW_STEP"]), "EXPECTED_POINT_COUNT * EXPECTED_POINT_STEP")
        self.assertIn("probe_node_list", _call_names(tree))
        lits = _string_constants(tree)
        for token in ("node list did not include", "continuing with publisher endpoint and echo checks", "topic info -v /tf (diagnostic)", "map", "base_link", "point_cloud_sensor", "height: 1", "fields:", "data:"):
            self.assertTrue(any(token in lit for lit in lits), f"Missing phase129 literal: {token}")

    def test_phase130_script_contracts(self) -> None:
        _, tree = self._assert_acceptance_common(
            "Scripts/smoke/ros2/phase130_markerarray_acceptance.py",
            "Scripts/smoke/ros2/launch_phase130_rviz2.py",
            "phase130", "unity2foxglove_phase130_markerarray", "/tf", "/markers",
            "tf2_msgs/msg/TFMessage", "visualization_msgs/msg/MarkerArray",
        )
        lits = _string_constants(tree)
        for token in ("frame_id: map", "child_frame_id: phase130_marker_origin", "ns: unity2foxglove", "type: 1", "action: 0", "sec: 0", "nanosec: 0"):
            self.assertTrue(any(token in lit for lit in lits), f"Missing phase130 literal: {token}")
        funcs = _func_defs(tree)
        for local_def in ("build_ros_env", "validate_ros2_root", "run_ros2", "probe_node_list", "probe_topic_info", "wait_for_publisher", "echo_once", "launch_rviz"):
            self.assertNotIn(local_def, funcs)

    def test_phase128_script_contracts(self) -> None:
        _, tree = self._assert_acceptance_common(
            "Scripts/smoke/ros2/phase128_rviz2_acceptance.py",
            "Scripts/smoke/ros2/launch_phase128_rviz2.py",
            "phase128", "unity2foxglove_phase128_rviz2", "/tf", "/scan",
            "tf2_msgs/msg/TFMessage", "sensor_msgs/msg/LaserScan",
        )
        self.assertIn("probe_node_list", _call_names(tree))
        self.assertIn("isfinite", _call_names(tree))
        lits = _string_constants(tree)
        for token in ("node list did not include", "continuing with publisher endpoint and echo checks", "topic info -v /tf (diagnostic)", "map", "base_link", "laser"):
            self.assertTrue(any(token in lit for lit in lits), f"Missing phase128 literal: {token}")

    def test_phase111f_packaging_and_build_script_contracts(self) -> None:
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

        build_funcs: set[str] = set()
        build_lits: set[str] = set()
        build_text = ""
        for rel in (
            "Scripts/ros2forunity/windows/jazzy/phase138b_r2fu_jazzy_windows_build.py",
            "Scripts/ros2forunity/windows/jazzy/Decomposed/phase138b_r2fu_jazzy_windows_build/safety_and_environment.py",
        ):
            t, tr = _parse_ast(rel)
            build_text += "\n" + t
            build_funcs |= _func_defs(tr)
            build_lits |= _string_constants(tr)
        self.assertIn("kill_process_tree_windows", build_funcs)
        self.assertIn("is_contaminating_python_path", build_funcs)
        self.assertTrue(any("taskkill" in lit for lit in build_lits))
        self.assertTrue(any("miniconda" in lit for lit in build_lits))
        self.assertIn("exit_code = 124 if timed_out", build_text)
        self.assertIn("probe.unlink()", build_text)


if __name__ == "__main__":
    unittest.main()
