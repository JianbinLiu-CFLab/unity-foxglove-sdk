# Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
# SPDX-License-Identifier: Apache-2.0
#
# Module: Scripts/smoke/ros2/regression_checks
# Purpose: AST-based structural contracts for Phase 131, Phase 132, and Phase 134-23 Python scripts.

from __future__ import annotations

import ast
import pathlib
import unittest

REPO_ROOT = pathlib.Path(__file__).resolve().parents[4]
ENV_DIR = REPO_ROOT / "Scripts/smoke/ros2/_ros2_windows_env"
P132_DIR = REPO_ROOT / "Scripts/smoke/ros2/phase132_standard_messages_acceptance"
R2FU_VAL_DIR = REPO_ROOT / "Scripts/ros2forunity/windows/jazzy/validate_ros2forunity_package"
SDK_VAL_DIR = REPO_ROOT / "Scripts/package/validate_unity_package"


def _parse_ast(path: pathlib.Path) -> ast.Module:
    """Read a Python file as UTF-8 and parse it into an AST module."""
    return ast.parse(path.read_text(encoding="utf-8"), filename=str(path))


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


class SampleAndRvizV1ScriptContractTests(unittest.TestCase):
    """AST structural contract checks for Phase 131, Phase 132, and Phase 134-23 scripts."""

    def _assert_ros2_root_default_arg(self, parse_fn: ast.FunctionDef) -> None:
        """Verify parse_args defaults --ros2-root to str(ros2env.DEFAULT_ROS2_ROOT)."""
        self.assertTrue(
            any(
                isinstance(n, ast.Call)
                and isinstance(n.func, ast.Attribute)
                and n.func.attr == "add_argument"
                and any(isinstance(a, ast.Constant) and a.value == "--ros2-root" for a in n.args)
                and any(k.arg == "default" and ast.unparse(k.value) == "str(ros2env.DEFAULT_ROS2_ROOT)" for k in n.keywords)
                for n in ast.walk(parse_fn)
            ),
            "parse_args must default --ros2-root to str(ros2env.DEFAULT_ROS2_ROOT)",
        )

    def _assert_ros2_windows_env_contract(self, env_trees: dict[str, ast.Module]) -> None:
        """Verify _ros2_windows_env pins ros2-windows, .pixi Python, and ros2-script.py."""
        default_root = _get_func(env_trees["foundation.py"], "default_ros2_root")
        self.assertTrue(
            any(
                isinstance(stmt, ast.Return)
                and ast.unparse(stmt.value) == "root / 'ros2-windows' / f'ros2_{normalized}'"
                for stmt in default_root.body
            ),
            "default_ros2_root must return root / 'ros2-windows' / f'ros2_{normalized}'",
        )
        f_assigns = _assign_targets(env_trees["foundation.py"])
        self.assertEqual(ast.unparse(f_assigns["DEFAULT_JAZZY_ROS2_ROOT"]), "default_ros2_root('jazzy')")
        self.assertEqual(ast.unparse(f_assigns["DEFAULT_ROS2_ROOT"]), "DEFAULT_JAZZY_ROS2_ROOT")

        validate_fn = _get_func(env_trees["environment.py"], "validate_ros2_root")
        v_assigns = _assign_targets(validate_fn)
        self.assertEqual(ast.unparse(v_assigns["pixi_python"]), "ros2_root / '.pixi' / 'envs' / 'default' / 'python.exe'")
        self.assertEqual(ast.unparse(v_assigns["ros2_script"]), "ros2_root / 'Scripts' / 'ros2-script.py'")

        build_env_fn = _get_func(env_trees["environment.py"], "build_ros_env")
        b_assigns = _assign_targets(build_env_fn)
        self.assertEqual(ast.unparse(b_assigns["pixi"]), "ros2_root / '.pixi' / 'envs' / 'default'")

    def test_phase131_script_contracts(self) -> None:
        """Validate Phase 131 consolidated RViz2 v1 acceptance, launcher, and validator contracts."""
        script = _parse_ast(REPO_ROOT / "Scripts/smoke/ros2/phase131_standard_visualization_acceptance.py")
        launcher = _parse_ast(REPO_ROOT / "Scripts/smoke/ros2/launch_phase131_rviz2.py")
        env_trees = {name: _parse_ast(ENV_DIR / name) for name in ("environment.py", "foundation.py", "process.py", "rviz.py")}

        self.assertIn("ros2env", _imported_names(script))
        assigns = _assign_targets(script)
        self.assertEqual(ast.literal_eval(assigns["NODE_128"]), "unity2foxglove_phase128_rviz2")
        self.assertEqual(ast.literal_eval(assigns["NODE_129"]), "unity2foxglove_phase129_pointcloud2")
        self.assertEqual(ast.literal_eval(assigns["NODE_130"]), "unity2foxglove_phase130_markerarray")

        lits = _string_constants(script)
        for token in (
            "--launch-rviz", "--no-launch-rviz", "--rviz-config", "--rmw",
            "--discovery-range", "--rviz-window-wait-seconds", "--rviz-startup-check-seconds",
        ):
            self.assertIn(token, lits)

        parse_fn = _get_func(script, "parse_args")
        self._assert_ros2_root_default_arg(parse_fn)
        self.assertTrue(
            any(
                isinstance(n, ast.Call)
                and isinstance(n.func, ast.Attribute)
                and n.func.attr == "set_defaults"
                and any(k.arg == "launch_rviz" and isinstance(k.value, ast.Constant) and k.value.value is True for k in n.keywords)
                for n in ast.walk(parse_fn)
            ),
            "phase131 parse_args must default launch_rviz=True",
        )
        for fn in ("validate_scan_echo", "validate_pointcloud2_echo", "validate_markerarray_echo", "echo_until_tokens"):
            self.assertIn(fn, _func_defs(script))

        for node in ast.walk(script):
            if isinstance(node, (ast.List, ast.Tuple)):
                vals = [e.value for e in node.elts if isinstance(e, ast.Constant) and isinstance(e.value, str)]
                self.assertNotEqual(vals[:2], ["run", "rviz2"])

        main_fn = _get_func(script, "main")
        launch_idx = None
        node_list_idx = None
        for idx, stmt in enumerate(main_fn.body):
            for call in _stmt_calls(stmt):
                if isinstance(call.func, ast.Name) and call.func.id == "launch_rviz_before_echo":
                    launch_idx = idx
                if (
                    isinstance(call.func, ast.Name)
                    and call.func.id == "print"
                    and call.args
                    and isinstance(call.args[0], ast.Constant)
                    and call.args[0].value == "--- node list (diagnostic) ---"
                ):
                    node_list_idx = idx
        self.assertIsNotNone(launch_idx)
        self.assertIsNotNone(node_list_idx)
        self.assertLess(launch_idx, node_list_idx)

        launcher_lits = _string_constants(launcher)
        self.assertIn("--rviz-window-wait-seconds", launcher_lits)
        self.assertIn("--rviz-startup-check-seconds", launcher_lits)

        env_funcs = set().union(*(_func_defs(t) for t in env_trees.values()))
        for fn in ("build_ros_env", "validate_ros2_root", "run_ros2", "launch_rviz", "log_event", "visible_windows_for_pid"):
            self.assertIn(fn, env_funcs)
        env_calls = set().union(*(_call_names(t) for t in env_trees.values()))
        self.assertIn("GetWindowThreadProcessId", env_calls)
        self.assertIn("poll", env_calls)
        self.assertTrue(any("RViz2 exited immediately" in s for s in _string_constants(env_trees["rviz.py"])))

        self._assert_ros2_windows_env_contract(env_trees)
        self.assertTrue(any("ros2-script.py" in s for s in lits))
        self.assertTrue(any(isinstance(n, ast.Call) and ast.unparse(n.func) == "ros2env.validate_ros2_root" for n in ast.walk(main_fn)))
        wait_fn = _get_func(env_trees["process.py"], "wait_for_publisher")
        self.assertTrue(
            any(
                isinstance(n, ast.Assign)
                and [ast.unparse(t) for t in n.targets] == ["remaining"]
                and ast.unparse(n.value) == "deadline - time.monotonic()"
                for n in ast.walk(wait_fn)
            )
        )
        self.assertTrue(any(isinstance(n, ast.Call) and ast.unparse(n) == "min(5.0, remaining)" for n in ast.walk(wait_fn)))

        core_tree = _parse_ast(R2FU_VAL_DIR / "core.py")
        sample_tree = _parse_ast(R2FU_VAL_DIR / "sample_checks.py")
        meta_tree = _parse_ast(R2FU_VAL_DIR / "package_metadata.py")
        self.assertIn("RVIZ_V1_SAMPLE", _assign_targets(core_tree))
        self.assertIn("RViz2 Standard Visualization v1", _string_constants(core_tree))
        self.assertIn("RVIZ_V1_SAMPLE", {n.id for n in ast.walk(sample_tree) if isinstance(n, ast.Name)})
        self.assertTrue(
            any(
                isinstance(n, ast.Compare)
                and ast.unparse(n) == "len(samples) >= 6"
                for n in ast.walk(meta_tree)
            )
        )

    def test_phase132_script_contracts(self) -> None:
        """Validate Phase 132 standard message expansion script, launcher, and validator contracts."""
        trees = {
            name: _parse_ast(P132_DIR / name)
            for name in ("foundation.py", "arguments_and_collection.py", "message_validators.py", "entrypoint.py")
        }
        launcher = _parse_ast(REPO_ROOT / "Scripts/smoke/ros2/launch_phase132_rviz2.py")

        self.assertIn("ros2env", _imported_names(trees["foundation.py"]))
        f_assigns = _assign_targets(trees["foundation.py"])
        self.assertEqual(ast.literal_eval(f_assigns["NODE_NAME"]), "unity2foxglove_phase132_standard_messages")
        self.assertIn("DEFAULT_RVIZ_CONFIG", f_assigns)
        self.assertIn("rviz2_phase132_standard_messages.rviz", ast.unparse(f_assigns["DEFAULT_RVIZ_CONFIG"]))

        all_lits = set().union(*(_string_constants(t) for t in trees.values()))
        for opt in ("--domain-id", "--rmw", "--discovery-range", "--wait-seconds", "--echo-spin-seconds", "--no-launch-rviz"):
            self.assertIn(opt, all_lits)
        self.assertFalse(
            any(
                isinstance(n, ast.Call)
                and isinstance(n.func, ast.Attribute)
                and n.func.attr == "run"
                and n.args
                and isinstance(n.args[0], ast.List)
                and n.args[0].elts
                and isinstance(n.args[0].elts[0], ast.Constant)
                and n.args[0].elts[0].value == "ros2"
                for t in trees.values()
                for n in ast.walk(t)
            ),
            "phase132 helper must not call bare subprocess.run(['ros2', ...])",
        )

        parse_fn = _get_func(trees["arguments_and_collection.py"], "parse_args")
        self._assert_ros2_root_default_arg(parse_fn)
        self.assertTrue(
            any(
                isinstance(n, ast.Call)
                and isinstance(n.func, ast.Attribute)
                and n.func.attr == "set_defaults"
                and any(k.arg == "launch_rviz" and isinstance(k.value, ast.Constant) and k.value.value is True for k in n.keywords)
                for n in ast.walk(parse_fn)
            )
        )
        main_fn = _get_func(trees["entrypoint.py"], "main")
        self._assert_ros2_windows_env_contract({name: _parse_ast(ENV_DIR / name) for name in ("environment.py", "foundation.py")})
        self.assertTrue(any("ros2-script.py" in s for s in all_lits))
        self.assertTrue(any(isinstance(n, ast.Call) and ast.unparse(n.func) == "ros2env.validate_ros2_root" for n in ast.walk(main_fn)))
        self.assertTrue(
            any(
                isinstance(n, ast.Call)
                and ast.unparse(n.func) == "ros2env.launch_rviz"
                for n in ast.walk(main_fn)
            )
        )
        v_funcs = _func_defs(trees["message_validators.py"])
        for fn in ("validate_camera_info", "validate_image", "validate_imu", "validate_odometry", "validate_pose", "validate_navsatfix"):
            self.assertIn(fn, v_funcs)

        launcher_assigns = _assign_targets(launcher)
        self.assertIn("DEFAULT_RVIZ_CONFIG", launcher_assigns)
        self.assertIn("rviz2_phase132_standard_messages.rviz", ast.unparse(launcher_assigns["DEFAULT_RVIZ_CONFIG"]))
        self.assertIn("--domain-id", _string_constants(launcher))
        self.assertTrue(
            any(
                isinstance(n, ast.Call) and ast.unparse(n.func) == "ros2env.launch_rviz"
                for n in ast.walk(_get_func(launcher, "main"))
            )
        )

        core_tree = _parse_ast(R2FU_VAL_DIR / "core.py")
        meta_tree = _parse_ast(R2FU_VAL_DIR / "package_metadata.py")
        self.assertIn("STANDARD_MESSAGES_SAMPLE", _assign_targets(core_tree))
        self.assertIn("ROS2 Standard Message Expansion", _string_constants(core_tree))
        self.assertIn("phase132_standard_messages_acceptance.py", _string_constants(_parse_ast(R2FU_VAL_DIR / "sample_checks.py")))
        self.assertTrue(any(isinstance(n, ast.Compare) and ast.unparse(n) == "len(samples) >= 6" for n in ast.walk(meta_tree)))

    def test_phase134_23_release_validator_contracts(self) -> None:
        """Validate Phase 134-23 Unity package validator sample boundary AST contracts."""
        foundation = _parse_ast(SDK_VAL_DIR / "foundation.py")
        assets = _parse_ast(SDK_VAL_DIR / "asset_contracts.py")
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
        self.assertIn("samples_files", param_names)
        self.assertIn("check_sample_boundaries", _func_defs(assets))
        bounds_fn = _get_func(assets, "check_sample_boundaries")
        bounds_lits = _string_constants(bounds_fn)
        self.assertIn("FullDemo avoids project-level input action assets", bounds_lits)
        self.assertIn("InputSystem_Actions.inputactions", bounds_lits)
        self.assertIn("check_forbidden_sample_artifacts", _func_defs(contents))


if __name__ == "__main__":
    unittest.main()
