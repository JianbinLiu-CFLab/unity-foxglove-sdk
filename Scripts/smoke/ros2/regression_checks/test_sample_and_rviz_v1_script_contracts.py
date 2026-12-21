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


def _dict_string_to_name_map(node: ast.expr) -> dict[str, str]:
    """Extract a literal string-to-identifier mapping from a dict AST node."""
    if not isinstance(node, ast.Dict):
        raise AssertionError("Expected a dict literal mapping topics to validator names")
    mapping: dict[str, str] = {}
    for key, value in zip(node.keys, node.values):
        if (
            isinstance(key, ast.Constant)
            and isinstance(key.value, str)
            and isinstance(value, ast.Name)
        ):
            mapping[key.value] = value.id
        else:
            raise AssertionError("Expected string keys mapped to validator function names")
    return mapping


def _every_if_raises_runtime_error(fn: ast.FunctionDef) -> bool:
    """Return whether a function has at least one if-guard and every if-guard raises RuntimeError."""
    if_nodes = [n for n in ast.walk(fn) if isinstance(n, ast.If)]
    if not if_nodes:
        return False
    return all(
        len(n.body) == 1
        and isinstance(n.body[0], ast.Raise)
        and isinstance(n.body[0].exc, ast.Call)
        and isinstance(n.body[0].exc.func, ast.Name)
        and n.body[0].exc.func.id == "RuntimeError"
        for n in if_nodes
    )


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
        env_trees = {name: _parse_ast(ENV_DIR / name) for name in ("environment.py", "foundation.py")}
        self._assert_ros2_windows_env_contract(env_trees)
        self.assertTrue(any("ros2-script.py" in s for s in all_lits))
        self.assertTrue(any(isinstance(n, ast.Call) and ast.unparse(n.func) == "ros2env.validate_ros2_root" for n in ast.walk(main_fn)))
        self.assertTrue(
            any(
                isinstance(n, ast.Call)
                and ast.unparse(n.func) == "ros2env.build_ros_env"
                and (
                    (len(n.args) >= 4 and ast.unparse(n.args[3]) == "args.domain_id")
                    or any(k.arg == "domain_id" and ast.unparse(k.value) == "args.domain_id" for k in n.keywords)
                )
                for n in ast.walk(main_fn)
            ),
            "phase132 main must forward args.domain_id to ros2env.build_ros_env",
        )
        build_env_fn = _get_func(env_trees["environment.py"], "build_ros_env")
        domain_assigns = [
            n
            for n in ast.walk(build_env_fn)
            if isinstance(n, ast.Assign)
            and any(ast.unparse(t) == "env['ROS_DOMAIN_ID']" for t in n.targets)
        ]
        self.assertEqual(len(domain_assigns), 1, "build_ros_env must assign env['ROS_DOMAIN_ID'] exactly once")
        self.assertIn(domain_assigns[0], build_env_fn.body)
        self.assertEqual(
            ast.unparse(domain_assigns[0].value),
            "str(domain_id) if domain_id is not None else '0'",
        )
        self.assertFalse(
            any(
                isinstance(n, ast.Call)
                and isinstance(n.func, ast.Attribute)
                and ast.unparse(n.func.value) == "env"
                and n.func.attr in ("pop", "clear", "update", "setdefault")
                and (
                    n.func.attr in ("clear", "update")
                    or any(
                        isinstance(a, ast.Constant) and a.value == "ROS_DOMAIN_ID"
                        for a in n.args
                    )
                    or any(k.arg == "ROS_DOMAIN_ID" for k in n.keywords)
                )
                for n in ast.walk(build_env_fn)
            ),
            "build_ros_env must not remove or overwrite ROS_DOMAIN_ID",
        )
        self.assertIsInstance(build_env_fn.body[-1], ast.Return)
        self.assertEqual(ast.unparse(build_env_fn.body[-1].value), "env")
        self.assertTrue(
            any(
                isinstance(n, ast.Call)
                and ast.unparse(n.func) == "ros2env.launch_rviz"
                for n in ast.walk(main_fn)
            )
        )
        self.assertTrue(
            any(
                isinstance(n, ast.Call)
                and ast.unparse(n) == "SUMMARY_VALIDATORS[topic](summary)"
                for n in ast.walk(main_fn)
            ),
            "phase132 main must invoke SUMMARY_VALIDATORS[topic](summary)",
        )
        expected_topics = [
            ("/camera/camera_info", "sensor_msgs/msg/CameraInfo"),
            ("/camera/image_raw", "sensor_msgs/msg/Image"),
            ("/imu/data", "sensor_msgs/msg/Imu"),
            ("/odom", "nav_msgs/msg/Odometry"),
            ("/pose", "geometry_msgs/msg/PoseStamped"),
            ("/fix", "sensor_msgs/msg/NavSatFix"),
        ]
        self.assertEqual(ast.literal_eval(f_assigns["TOPICS"]), expected_topics)
        mv_tree = trees["message_validators.py"]
        mv_assigns = _assign_targets(mv_tree)
        self.assertEqual(
            _dict_string_to_name_map(mv_assigns["VALIDATORS"]),
            {
                "/camera/camera_info": "validate_camera_info",
                "/camera/image_raw": "validate_image",
                "/imu/data": "validate_imu",
                "/odom": "validate_odometry",
                "/pose": "validate_pose",
                "/fix": "validate_navsatfix",
            },
        )
        self.assertEqual(
            _dict_string_to_name_map(mv_assigns["SUMMARY_VALIDATORS"]),
            {
                "/camera/camera_info": "validate_camera_info_summary",
                "/camera/image_raw": "validate_image_summary",
                "/imu/data": "validate_imu_summary",
                "/odom": "validate_odometry_summary",
                "/pose": "validate_pose_summary",
                "/fix": "validate_navsatfix_summary",
            },
        )
        echo_contracts = {
            "validate_camera_info": (
                ("frame_id: camera_optical_frame", "distortion_model:", "k:", "r:", "p:"),
                ("require_tokens", "parse_positive_int", "count_yaml_array_numbers_after"),
                (
                    "height != 24 or width != 32",
                    "not re.search('(?m)^-\\\\s*(?:[1-9][0-9]*(?:\\\\.[0-9]+)?|0\\\\.[0-9]*[1-9][0-9]*)\\\\s*$', output)",
                    "count_yaml_array_numbers_after(output, 'k') < 9 or count_yaml_array_numbers_after(output, 'r') < 9",
                    "count_yaml_array_numbers_after(output, 'p') < 12",
                ),
            ),
            "validate_image": (
                ("frame_id: camera_optical_frame", "encoding: rgb8", "data:"),
                ("require_tokens", "parse_positive_int", "count_yaml_array_numbers_after"),
                (
                    "width != 32 or height != 24 or step != width * 3",
                    "\"'...'\" in output or '- ...' in output",
                    "observed < expected",
                ),
            ),
            "validate_imu": (
                ("frame_id: base_link", "orientation:", "orientation_covariance:", "angular_velocity:", "angular_velocity_covariance:", "linear_acceleration:", "linear_acceleration_covariance:", "w: 1.0", r"(?m)^\s*z:\s*9\.806"),
                ("require_tokens", "search"),
                (
                    "'w: 1.0' not in output and 'w: 1' not in output",
                    "not re.search('(?m)^\\\\s*z:\\\\s*9\\\\.806', output)",
                ),
            ),
            "validate_odometry": (
                ("frame_id: odom", "child_frame_id: base_link", "pose:", "twist:", "covariance:", "w: 1.0"),
                ("require_tokens",),
                ("'w: 1.0' not in output and 'w: 1' not in output",),
            ),
            "validate_pose": (
                ("frame_id: map", "pose:", "position:", "orientation:", "w: 1.0"),
                ("require_tokens",),
                ("'w: 1.0' not in output and 'w: 1' not in output",),
            ),
            "validate_navsatfix": (
                ("frame_id: gps_link", "status:", "service:", "position_covariance_type:"),
                ("require_tokens", "parse_float"),
                (
                    "abs(latitude) <= 0.0001 and abs(longitude) <= 0.0001",
                    "latitude < -90.0 or latitude > 90.0 or longitude < -180.0 or (longitude > 180.0)",
                ),
            ),
        }
        for fn_name, (req_lits, req_calls, expected_ifs) in echo_contracts.items():
            fn = _get_func(mv_tree, fn_name)
            self.assertTrue(_every_if_raises_runtime_error(fn), f"{fn_name} must raise RuntimeError in every if-guard")
            lits = _string_constants(fn)
            calls = _call_names(fn)
            actual_ifs = [ast.unparse(n.test) for n in ast.walk(fn) if isinstance(n, ast.If)]
            self.assertEqual(sorted(actual_ifs), sorted(expected_ifs), f"{fn_name} if-guard predicates mismatch")
            for token in req_lits:
                self.assertIn(token, lits, f"{fn_name} missing literal {token}")
            for call_name in req_calls:
                self.assertIn(call_name, calls, f"{fn_name} missing call {call_name}")
        nav_stmts = {ast.unparse(stmt) for stmt in _get_func(mv_tree, "validate_navsatfix").body}
        for required_stmt in (
            "latitude = parse_float('NavSatFix echo', output, 'latitude')",
            "longitude = parse_float('NavSatFix echo', output, 'longitude')",
            "parse_float('NavSatFix echo', output, 'altitude')",
        ):
            self.assertIn(required_stmt, nav_stmts, f"validate_navsatfix missing statement: {required_stmt}")
        summary_contracts = {
            "validate_camera_info_summary": (
                ("/camera/camera_info", "frame_id", "camera_optical_frame", "width", "height", "k", "r", "p"),
                (
                    "require_summary_field('/camera/camera_info', summary, 'frame_id') != 'camera_optical_frame'",
                    "int(require_summary_field('/camera/camera_info', summary, 'width')) != 32",
                    "int(require_summary_field('/camera/camera_info', summary, 'height')) != 24",
                    "float(k[0]) <= 0.0 or float(k[4]) <= 0.0",
                    "not isinstance(values, list) or len(values) != expected_len",
                ),
            ),
            "validate_image_summary": (
                ("/camera/image_raw", "frame_id", "camera_optical_frame", "width", "height", "step", "encoding", "rgb8", "data_length", "data_sum"),
                (
                    "require_summary_field('/camera/image_raw', summary, 'frame_id') != 'camera_optical_frame'",
                    "width != 32 or height != 24 or step != 96",
                    "require_summary_field('/camera/image_raw', summary, 'encoding') != 'rgb8'",
                    "int(require_summary_field('/camera/image_raw', summary, 'data_length')) < expected",
                    "int(require_summary_field('/camera/image_raw', summary, 'data_sum')) <= 0",
                ),
            ),
            "validate_imu_summary": (
                ("/imu/data", "frame_id", "base_link", "orientation_w", "linear_acceleration_z", "orientation_covariance", "angular_velocity_covariance", "linear_acceleration_covariance"),
                (
                    "require_summary_field('/imu/data', summary, 'frame_id') != 'base_link'",
                    "float(require_summary_field('/imu/data', summary, 'orientation_w')) <= 0.0",
                    "float(require_summary_field('/imu/data', summary, 'linear_acceleration_z')) < 9.0",
                    "not isinstance(values, list) or len(values) != 9",
                ),
            ),
            "validate_odometry_summary": (
                ("/odom", "frame_id", "odom", "child_frame_id", "base_link", "orientation_w", "pose_covariance", "twist_covariance"),
                (
                    "require_summary_field('/odom', summary, 'frame_id') != 'odom'",
                    "require_summary_field('/odom', summary, 'child_frame_id') != 'base_link'",
                    "float(require_summary_field('/odom', summary, 'orientation_w')) <= 0.0",
                    "not isinstance(values, list) or len(values) != 36",
                ),
            ),
            "validate_pose_summary": (
                ("/pose", "frame_id", "map", "orientation_w"),
                (
                    "require_summary_field('/pose', summary, 'frame_id') != 'map'",
                    "float(require_summary_field('/pose', summary, 'orientation_w')) <= 0.0",
                ),
            ),
            "validate_navsatfix_summary": (
                ("/fix", "frame_id", "gps_link", "latitude", "longitude", "position_covariance", "position_covariance_type"),
                (
                    "require_summary_field('/fix', summary, 'frame_id') != 'gps_link'",
                    "abs(latitude) <= 0.0001 and abs(longitude) <= 0.0001",
                    "latitude < -90.0 or latitude > 90.0 or longitude < -180.0 or (longitude > 180.0)",
                    "not isinstance(values, list) or len(values) != 9",
                    "int(require_summary_field('/fix', summary, 'position_covariance_type')) <= 0",
                ),
            ),
        }
        for fn_name, (req_lits, expected_ifs) in summary_contracts.items():
            fn = _get_func(mv_tree, fn_name)
            self.assertTrue(_every_if_raises_runtime_error(fn), f"{fn_name} must raise RuntimeError in every if-guard")
            self.assertIn("require_summary_field", _call_names(fn))
            lits = _string_constants(fn)
            actual_ifs = [ast.unparse(n.test) for n in ast.walk(fn) if isinstance(n, ast.If)]
            self.assertEqual(sorted(actual_ifs), sorted(expected_ifs), f"{fn_name} if-guard predicates mismatch")
            for token in req_lits:
                self.assertIn(token, lits, f"{fn_name} missing literal {token}")
        cam_loops = [
            (ast.unparse(n.target), ast.unparse(n.iter))
            for n in _get_func(mv_tree, "validate_camera_info_summary").body
            if isinstance(n, ast.For)
        ]
        self.assertIn(
            ("(field, expected_len)", "(('k', 9), ('r', 9), ('p', 12))"),
            cam_loops,
            "validate_camera_info_summary must validate k=9, r=9, p=12 lengths",
        )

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
