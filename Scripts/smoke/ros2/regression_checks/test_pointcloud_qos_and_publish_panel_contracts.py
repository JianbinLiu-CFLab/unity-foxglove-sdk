# Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
# SPDX-License-Identifier: Apache-2.0
#
# Module: Scripts/smoke/ros2/regression_checks
# Purpose: AST contract checks for pointcloud_qos_probe and phase176 publish-panel probe.

from __future__ import annotations

import ast
import pathlib
import unittest

REPO_ROOT = pathlib.Path(__file__).resolve().parents[4]
PROBE_PKG_DIR = REPO_ROOT / "Scripts/smoke/websocket/pointcloud_qos_probe"
PANEL_PROBE_PATH = REPO_ROOT / "Scripts/smoke/websocket/phase176_foxrun_publish_panel_probe.py"


def _parse_ast(path: pathlib.Path) -> ast.Module:
    """Parse a Python source file as UTF-8 into an AST module."""
    return ast.parse(path.read_text(encoding="utf-8"), filename=str(path))


def _assign_literals(tree: ast.AST) -> dict[str, object]:
    """Map simple module/body constant assignments to their evaluated literal values."""
    values: dict[str, object] = {}
    for node in ast.walk(tree):
        if isinstance(node, ast.Assign):
            try:
                lit = ast.literal_eval(node.value)
            except (ValueError, TypeError):
                continue
            for target in node.targets:
                if isinstance(target, ast.Name):
                    values[target.id] = lit
    return values


def _function_names(tree: ast.AST) -> set[str]:
    """Collect synchronous and asynchronous function definition names in an AST."""
    return {
        node.name
        for node in ast.walk(tree)
        if isinstance(node, (ast.FunctionDef, ast.AsyncFunctionDef))
    }


def _string_constants(tree: ast.AST) -> set[str]:
    """Collect all string constant values inside an AST subtree."""
    return {
        node.value
        for node in ast.walk(tree)
        if isinstance(node, ast.Constant) and isinstance(node.value, str)
    }


class PointCloudQosAndPublishPanelContractTests(unittest.TestCase):
    """AST contract tests replacing Phase 85B and Phase 176D Python probe source checks."""

    def test_phase85b_pointcloud_qos_probe_contracts(self) -> None:
        """Verify split pointcloud_qos_probe constants, subscribe flow, and decoders."""
        proto = _parse_ast(PROBE_PKG_DIR / "protocol_surface.py")
        conn = _parse_ast(PROBE_PKG_DIR / "connection_measurement.py")
        decode = _parse_ast(PROBE_PKG_DIR / "payload_decoding.py")
        report = _parse_ast(PROBE_PKG_DIR / "report_and_cli.py")

        proto_vals = _assign_literals(proto)
        self.assertEqual(proto_vals.get("FOXGLOVE_SUBPROTOCOL"), "foxglove.sdk.v1")
        self.assertEqual(proto_vals.get("DEFAULT_TOPIC"), "/unity/point_cloud")
        self.assertEqual(proto_vals.get("MESSAGE_DATA_OPCODE"), 1)
        self.assertEqual(proto_vals.get("POINT_STRIDE_TAG"), 37)
        self.assertEqual(proto_vals.get("POINT_DATA_TAG"), 50)

        subscribe_fn = next(
            node for node in conn.body if isinstance(node, ast.AsyncFunctionDef) and node.name == "subscribe"
        )
        self.assertTrue(
            any(
                isinstance(node, ast.Dict)
                and any(
                    isinstance(k, ast.Constant) and k.value == "op"
                    and isinstance(v, ast.Constant) and v.value == "subscribe"
                    for k, v in zip(node.keys, node.values)
                )
                for node in ast.walk(subscribe_fn)
            ),
            "subscribe() must emit a JSON dict with op='subscribe'",
        )
        self.assertTrue(
            any(isinstance(node, ast.Name) and node.id == "MESSAGE_DATA_OPCODE" for node in ast.walk(conn)),
            "connection_measurement must filter frames using MESSAGE_DATA_OPCODE",
        )

        decode_fns = _function_names(decode)
        self.assertIn("read_varint", decode_fns)
        self.assertIn("skip_field", decode_fns)
        decode_lits = _string_constants(decode)
        self.assertIn("point_stride", decode_lits)
        self.assertIn("pointStride", decode_lits)
        self.assertTrue(
            any(
                isinstance(node, ast.Attribute)
                and isinstance(node.value, ast.Name)
                and node.value.id == "base64"
                and node.attr == "b64decode"
                for node in ast.walk(decode)
            ),
            "decode_json_pointcloud_payload must decode data via base64.b64decode",
        )
        self.assertTrue(
            any(
                isinstance(node, ast.keyword) and node.arg == "estimated_point_count"
                for node in ast.walk(decode)
            ),
            "payload_decoding must populate estimated_point_count",
        )
        self.assertTrue(
            any(
                isinstance(node, ast.Name) and node.id == "avg_point_count"
                for node in ast.walk(report)
            ),
            "report_and_cli must compute and report avg_point_count",
        )

    def test_phase176d_publish_panel_probe_delegates_to_phase175(self) -> None:
        """Verify phase176_foxrun_publish_panel_probe delegates directly to phase175_main."""
        tree = _parse_ast(PANEL_PROBE_PATH)
        imported = any(
            isinstance(node, ast.ImportFrom)
            and node.module == "phase175_protobuf_inbound_publish"
            and any(alias.name == "main" and alias.asname == "phase175_main" for alias in node.names)
            for node in ast.walk(tree)
        )
        self.assertTrue(imported, "probe must import main as phase175_main")
        main_fn = next(
            node for node in tree.body if isinstance(node, ast.FunctionDef) and node.name == "main"
        )
        returned = any(
            isinstance(node, ast.Return)
            and isinstance(node.value, ast.Call)
            and isinstance(node.value.func, ast.Name)
            and node.value.func.id == "phase175_main"
            for node in ast.walk(main_fn)
        )
        self.assertTrue(returned, "main() must return phase175_main()")


if __name__ == "__main__":
    unittest.main()
