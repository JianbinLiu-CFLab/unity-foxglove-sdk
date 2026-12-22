# Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
# SPDX-License-Identifier: Apache-2.0
# Purpose: AST structural contract tests for ROS2 string smoke, RViz acceptance, and bridge tooling scripts.
# Usage: python -B -m unittest Scripts.smoke.ros2.regression_checks.test_ros2_smoke_rviz_and_bridge_script_contracts
# Inputs: Repository Python scripts under Scripts/smoke/ and Scripts/ros2forunity/.
# Outputs: Standard unittest pass/fail status.

from __future__ import annotations

import ast
from pathlib import Path
import unittest

REPO_ROOT = Path(__file__).resolve().parents[4]


def _parse_module(rel_path: str) -> ast.Module:
    """Parse one repository Python script into an AST."""
    source = (REPO_ROOT / rel_path).read_text(encoding="utf-8")
    return ast.parse(source, filename=rel_path)


def _string_constants(node: ast.AST) -> set[str]:
    """Collect all string constant values inside an AST subtree."""
    return {
        child.value
        for child in ast.walk(node)
        if isinstance(child, ast.Constant) and isinstance(child.value, str)
    }


def _find_function(module: ast.Module, name: str) -> ast.FunctionDef:
    """Return the named top-level function definition from a parsed module."""
    for node in module.body:
        if isinstance(node, ast.FunctionDef) and node.name == name:
            return node
    raise AssertionError(f"Function {name!r} not found")


def _find_assign_value(module: ast.Module, target_name: str) -> ast.expr:
    """Return the assigned value expression for a top-level name."""
    for node in module.body:
        if isinstance(node, ast.Assign):
            for target in node.targets:
                if isinstance(target, ast.Name) and target.id == target_name:
                    return node.value
        elif isinstance(node, ast.AnnAssign):
            if isinstance(node.target, ast.Name) and node.target.id == target_name and node.value is not None:
                return node.value
    raise AssertionError(f"Assignment {target_name!r} not found")


class Ros2SmokeRvizAndBridgeScriptContractTests(unittest.TestCase):
    """AST structural contracts for ROS 2 string smoke, RViz, and bridge build scripts."""

    def test_string_smoke_ros2_script_contracts(self) -> None:
        """Verify string smoke script constants, CLI defaults, subscription wait, and pub/echo wiring."""
        rel_path = "Scripts/smoke/ros2/phase110_string_smoke_acceptance.py"
        module = _parse_module(rel_path)

        default_root = _find_assign_value(module, "DEFAULT_ROS2_ROOT")
        self.assertIn(r"ros2-windows\ros2_jazzy", _string_constants(default_root))
        self.assertEqual(ast.literal_eval(_find_assign_value(module, "NODE_NAME")), "unity2foxglove_phase110")
        self.assertEqual(
            ast.literal_eval(_find_assign_value(module, "IN_TOPIC")),
            "/unity2foxglove/ros2forunity/string/in",
        )
        self.assertEqual(
            ast.literal_eval(_find_assign_value(module, "OUT_TOPIC")),
            "/unity2foxglove/ros2forunity/string/out",
        )

        parse_args_fn = _find_function(module, "parse_args")
        ros2_arg_calls = [
            node
            for node in ast.walk(parse_args_fn)
            if isinstance(node, ast.Call)
            and isinstance(node.func, ast.Attribute)
            and node.func.attr == "add_argument"
            and node.args
            and isinstance(node.args[0], ast.Constant)
            and node.args[0].value == "ros2_root"
        ]
        self.assertEqual(len(ros2_arg_calls), 1)
        default_kw = next(kw for kw in ros2_arg_calls[0].keywords if kw.arg == "default")
        self.assertEqual(ast.unparse(default_kw.value), "str(DEFAULT_ROS2_ROOT)")

        has_sub_fn = _find_function(module, "has_positive_subscription_count")
        has_sub_strings = _string_constants(has_sub_fn)
        self.assertTrue(any("Subscription count" in s for s in has_sub_strings))
        self.assertTrue(
            any(
                isinstance(n, ast.JoinedStr) and ast.unparse(n) == "f'Node name: {NODE_NAME}'"
                for n in ast.walk(has_sub_fn)
            )
        )

        wait_fn = _find_function(module, "wait_for_subscription")
        wait_calls = [
            node
            for node in ast.walk(wait_fn)
            if isinstance(node, ast.Call)
        ]
        self.assertTrue(
            any(isinstance(c.func, ast.Name) and c.func.id == "has_positive_subscription_count" for c in wait_calls)
        )
        topic_info_lists = [
            node.elts
            for node in ast.walk(wait_fn)
            if isinstance(node, ast.List)
            and len(node.elts) >= 3
            and ast.unparse(node.elts[0]) == "'topic'"
            and ast.unparse(node.elts[1]) == "'info'"
            and ast.unparse(node.elts[2]) == "IN_TOPIC"
        ]
        self.assertEqual(len(topic_info_lists), 1)

        main_fn = _find_function(module, "main")
        main_call_names = {
            ast.unparse(node.func)
            for node in ast.walk(main_fn)
            if isinstance(node, ast.Call)
        }
        self.assertIn("ros2env.validate_ros2_root", main_call_names)
        self.assertIn("ros2env.run_ros2", main_call_names)

        echo_lists = [
            node.elts
            for node in ast.walk(main_fn)
            if isinstance(node, ast.List)
            and len(node.elts) >= 3
            and ast.unparse(node.elts[0]) == "'topic'"
            and ast.unparse(node.elts[1]) == "'echo'"
            and ast.unparse(node.elts[2]) == "OUT_TOPIC"
        ]
        self.assertEqual(len(echo_lists), 1)
        self.assertIn("unity2foxglove string tick", _string_constants(main_fn))

        pub_lists = [
            [ast.unparse(elt) for elt in node.elts]
            for node in ast.walk(main_fn)
            if isinstance(node, ast.List)
            and len(node.elts) >= 3
            and ast.unparse(node.elts[0]) == "'topic'"
            and ast.unparse(node.elts[1]) == "'pub'"
            and ast.unparse(node.elts[2]) == "IN_TOPIC"
        ]
        self.assertEqual(len(pub_lists), 1)
        pub_args = pub_lists[0]
        self.assertIn("'--wait-matching-subscriptions'", pub_args)
        self.assertIn("'--keep-alive'", pub_args)
        self.assertNotIn("'--no-daemon'", pub_args)

    def test_rviz_qos_and_zenoh_mirror_script_contracts(self) -> None:
        """Verify PointCloud2 QoS, Zenoh config mirror checks, and RViz sample boundary contracts."""
        p160_rel = "Scripts/smoke/ros2/phase160_humble_lidar_deskew_acceptance/foundation.py"
        p160_text = (REPO_ROOT / p160_rel).read_text(encoding="utf-8")
        p160_module = ast.parse(p160_text, filename=p160_rel)
        fn = _find_function(p160_module, "pointcloud_display")
        fn_source = ast.get_source_segment(p160_text, fn) or ""
        self.assertIn("sensor-data PointCloud2 publisher QoS", fn_source)

        returns = [n for n in ast.walk(fn) if isinstance(n, ast.Return) and n.value is not None]
        self.assertEqual(len(returns), 1)
        returned_text = ast.unparse(returns[0].value)
        self.assertIn("Reliability Policy: Best Effort", returned_text)
        self.assertIn("Depth: 1", returned_text)
        self.assertNotIn("Reliability Policy: Reliable", returned_text)

        impl_mod = _parse_module(
            "Scripts/ros2forunity/windows/lyrical/validate_r2fu_runtime_package/implementation_lyrical.py"
        )
        mirrors = _find_assign_value(impl_mod, "ZENOH_CONFIG_MIRRORS")
        self.assertIsInstance(mirrors, ast.Tuple)
        self.assertGreaterEqual(len(mirrors.elts), 2)

        rt_mod = _parse_module(
            "Scripts/ros2forunity/windows/lyrical/validate_r2fu_runtime_package/runtime_checks.py"
        )
        check_fn = _find_function(rt_mod, "check_runtime_files")
        mirror_loops = [
            node
            for node in ast.walk(check_fn)
            if isinstance(node, ast.For)
            and isinstance(node.iter, ast.Name)
            and node.iter.id == "ZENOH_CONFIG_MIRRORS"
            and isinstance(node.target, ast.Tuple)
            and [ast.unparse(e) for e in node.target.elts] == ["plugin_config", "streaming_assets_config"]
        ]
        self.assertEqual(len(mirror_loops), 1)
        mirror_loop = mirror_loops[0]
        self.assertTrue(
            any(
                isinstance(n, ast.Compare)
                and len(n.ops) == 1
                and isinstance(n.ops[0], ast.Eq)
                and ast.unparse(n.left) == "plugin_config.read_bytes()"
                and ast.unparse(n.comparators[0]) == "streaming_assets_config.read_bytes()"
                for n in ast.walk(mirror_loop)
            )
        )
        self.assertTrue(any("Zenoh config mirror matches StreamingAssets" in s for s in _string_constants(mirror_loop)))

        builder_text = (
            REPO_ROOT
            / "Scripts/ros2forunity/windows/lyrical/Decomposed/build_r2fu_runtime_package/02_package_files.py"
        ).read_text(encoding="utf-8")
        self.assertIn("byte-identical", builder_text)

        for distro in ("humble", "jazzy", "lyrical"):
            rel_path = f"Scripts/ros2forunity/windows/{distro}/validate_ros2forunity_package/sample_checks.py"
            sample_mod = _parse_module(rel_path)
            boundary_fn = _find_function(sample_mod, "check_sample_source_boundary")
            required_expr = next(
                node.value
                for node in boundary_fn.body
                if isinstance(node, ast.Assign)
                and len(node.targets) == 1
                and isinstance(node.targets[0], ast.Name)
                and node.targets[0].id == "required"
            )
            req_strings = _string_constants(required_expr)
            self.assertIn("rviz2_phase129_pointcloud2.rviz", req_strings, rel_path)
            self.assertIn("rviz2_phase132_standard_messages.rviz", req_strings, rel_path)
            self.assertTrue(
                any(
                    isinstance(n, ast.For)
                    and ast.unparse(n.target) == "path"
                    and ast.unparse(n.iter) == "required"
                    and any(
                        isinstance(c, ast.Call) and ast.unparse(c) == "path.exists()"
                        for c in ast.walk(n)
                    )
                    for n in boundary_fn.body
                ),
                rel_path,
            )

    def test_bridge_build_and_capability_probe_script_contracts(self) -> None:
        """Verify bridge ROWS matrix entries, interface metadata, evidence fields, and probe mechanism."""
        cfg_mod = _parse_module("Scripts/smoke/foxrun/phase186_bridge_build/configuration_and_authority.py")
        rows_dict = _find_assign_value(cfg_mod, "ROWS")
        self.assertIsInstance(rows_dict, ast.Dict)
        expected_rows = {
            "humble-fastrtps": ("humble-fastrtps", "humble", "rmw_fastrtps_cpp"),
            "jazzy-fastrtps": ("jazzy-fastrtps", "jazzy", "rmw_fastrtps_cpp"),
            "lyrical-fastrtps": ("lyrical-fastrtps", "lyrical", "rmw_fastrtps_cpp"),
            "lyrical-zenoh": ("lyrical-zenoh", "lyrical", "rmw_zenoh_cpp"),
        }
        actual_rows: dict[str, tuple[str, str, str]] = {}
        for key_node, val_node in zip(rows_dict.keys, rows_dict.values, strict=True):
            self.assertIsNotNone(key_node)
            key = ast.literal_eval(key_node)
            self.assertIsInstance(val_node, ast.Call)
            self.assertIsInstance(val_node.func, ast.Name)
            self.assertEqual(val_node.func.id, "BridgeRow")
            self.assertEqual(len(val_node.args), 3)
            self.assertEqual(len(val_node.keywords), 0)
            actual_rows[key] = tuple(ast.literal_eval(arg) for arg in val_node.args)
        self.assertEqual(actual_rows, expected_rows)

        all_cfg_strings = _string_constants(cfg_mod)
        self.assertIn(
            "unity2foxglove_foxrun_interfaces_v1/msg/Phase181State48D288ED82F1Envelope",
            all_cfg_strings,
        )
        self.assertIn(
            "b218c59b845ddf1cc3f23cb0e45f1dceff336a7693cf5648b6851aca3386e7c5",
            all_cfg_strings,
        )
        self.assertEqual(ast.literal_eval(_find_assign_value(cfg_mod, "STANDARD_SCHEMA_TYPE")), "foxglove_msgs/msg/Log")

        ev_mod = _parse_module("Scripts/smoke/foxrun/phase186_bridge_build/build_evidence_contract.py")
        ev_strings = _string_constants(ev_mod)
        self.assertIn("NOT RUN", ev_strings)
        self.assertIn("generatedDuplexProbe", ev_strings)

        row_mod = _parse_module("Scripts/smoke/foxrun/phase186_bridge_build/row_execution.py")
        self.assertIn("generatedDuplexProbe", _string_constants(row_mod))

        probe_mod = _parse_module("Scripts/smoke/foxrun/phase186_bridge_capability_probe/matrix_contracts.py")
        self.assertEqual(
            ast.literal_eval(_find_assign_value(probe_mod, "SELECTED_MECHANISM")),
            "publisher_gid_take_serialized",
        )


if __name__ == "__main__":
    unittest.main()
