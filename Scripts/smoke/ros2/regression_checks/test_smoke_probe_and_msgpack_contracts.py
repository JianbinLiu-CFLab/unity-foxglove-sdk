# Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
# SPDX-License-Identifier: Apache-2.0
"""AST structural contracts for point-cloud, MsgPack, and websocket/MCAP smoke probes."""

import ast
import importlib.util
import json
import pathlib
import sys
import types
import unittest

REPO_ROOT = pathlib.Path(__file__).resolve().parents[4]


def _parse_python(relative_path: str) -> ast.Module:
    """Parse a repository-relative Python file into an AST module."""
    path = REPO_ROOT / relative_path
    return ast.parse(path.read_text(encoding="utf-8"), filename=relative_path)


def _assignments(module: ast.Module) -> dict[str, ast.expr]:
    """Collect simple variable assignments and annotated assignments by name."""
    result: dict[str, ast.expr] = {}
    for node in ast.walk(module):
        if isinstance(node, ast.Assign):
            for target in node.targets:
                if isinstance(target, ast.Name):
                    result[target.id] = node.value
        elif isinstance(node, ast.AnnAssign) and isinstance(node.target, ast.Name) and node.value is not None:
            result[node.target.id] = node.value
    return result


def _const_value(node: ast.expr | None):
    """Return the Python value of an AST constant node, or None."""
    return node.value if isinstance(node, ast.Constant) else None


def _all_string_constants(module: ast.Module) -> set[str]:
    """Collect all string literal constant values inside an AST module."""
    return {
        node.value
        for node in ast.walk(module)
        if isinstance(node, ast.Constant) and isinstance(node.value, str)
    }


def _find_function(module: ast.Module, name: str) -> ast.FunctionDef | ast.AsyncFunctionDef | None:
    """Return the first sync or async function matching the given name."""
    for node in ast.walk(module):
        if isinstance(node, (ast.FunctionDef, ast.AsyncFunctionDef)) and node.name == name:
            return node
    return None


def _load_module(module_name: str, relative_path: str, stub_modules: dict[str, types.ModuleType] | None = None):
    """Load a Python module from a repository-relative path with optional module stubs."""
    path = REPO_ROOT / relative_path
    spec = importlib.util.spec_from_file_location(module_name, path)
    if spec is None or spec.loader is None:
        raise AssertionError(f"Could not load module spec for {relative_path}")
    module = importlib.util.module_from_spec(spec)
    saved: dict[str, types.ModuleType | None] = {}
    if stub_modules:
        for name, stub in stub_modules.items():
            saved[name] = sys.modules.get(name)
            sys.modules[name] = stub
    try:
        sys.modules[module_name] = module
        spec.loader.exec_module(module)
    finally:
        sys.modules.pop(module_name, None)
        for name, prev in saved.items():
            if prev is None:
                sys.modules.pop(name, None)
            else:
                sys.modules[name] = prev
    return module


def _call_name(node: ast.Call) -> str:
    """Extract the invoked function or attribute name from an AST call node."""
    if isinstance(node.func, ast.Name):
        return node.func.id
    if isinstance(node.func, ast.Attribute):
        return node.func.attr
    return ""


class SmokeProbeAndMsgPackContractTests(unittest.TestCase):
    """AST checks replacing Phase 88, Phase 168, and Phase 134-29 Python source checks."""

    def test_compressed_draco_probe_contracts(self) -> None:
        """Verify compressed Draco point-cloud probe protocol and CLI contracts."""
        proto = _parse_python("Scripts/smoke/websocket/compressed_pointcloud_draco_probe/protocol_surface.py")
        proto_assign = _assignments(proto)
        self.assertEqual("/unity/point_cloud_draco", _const_value(proto_assign.get("DEFAULT_TOPIC")))
        self.assertEqual("foxglove.sdk.v1", _const_value(proto_assign.get("FOXGLOVE_SUBPROTOCOL")))
        self.assertEqual("foxglove.CompressedPointCloud", _const_value(proto_assign.get("EXPECTED_SCHEMA_NAME")))
        self.assertEqual("protobuf", _const_value(proto_assign.get("EXPECTED_ENCODING")))
        self.assertEqual("protobuf", _const_value(proto_assign.get("EXPECTED_SCHEMA_ENCODING")))
        self.assertEqual("foxglove.PointCloud", _const_value(proto_assign.get("RAW_POINTCLOUD_SCHEMA_NAME")))
        self.assertEqual(4, _const_value(proto_assign.get("COMPRESSED_POINTCLOUD_DATA_FIELD")))
        self.assertEqual(5, _const_value(proto_assign.get("COMPRESSED_POINTCLOUD_FORMAT_FIELD")))
        self.assertEqual(34, _const_value(proto_assign.get("COMPRESSED_POINTCLOUD_DATA_TAG")))
        self.assertEqual(42, _const_value(proto_assign.get("COMPRESSED_POINTCLOUD_FORMAT_TAG")))
        self.assertEqual(6, _const_value(proto_assign.get("EXIT_DECODE_FAILURE")))

        sub = _parse_python("Scripts/smoke/websocket/compressed_pointcloud_draco_probe/channel_subscription.py")
        sub_strings = _all_string_constants(sub)
        self.assertIn("WRONG_SCHEMA", sub_strings)
        self.assertIn("WRONG_ENCODING", sub_strings)
        self.assertTrue(any("foxglove.PointCloud" in text for text in sub_strings))

        decoding = _parse_python("Scripts/smoke/websocket/compressed_pointcloud_draco_probe/payload_decoding.py")
        self.assertIsNotNone(_find_function(decoding, "decode_compressed_pointcloud_payload"))
        self.assertIsNotNone(_find_function(decoding, "observed_format_values"))

        measurement = _parse_python("Scripts/smoke/websocket/compressed_pointcloud_draco_probe/measurement.py")
        self.assertTrue(
            any(
                isinstance(node, ast.Call) and _call_name(node) == "decode_compressed_pointcloud_payload"
                for node in ast.walk(measurement)
            )
        )
        self.assertIn("malformed_payload_count", {n.id for n in ast.walk(measurement) if isinstance(n, ast.Name)})

        cli = _parse_python("Scripts/smoke/websocket/compressed_pointcloud_draco_probe/report_and_cli.py")
        self_test_fn = _find_function(cli, "run_self_test")
        self.assertIsNotNone(self_test_fn)
        cli_strings = _all_string_constants(cli)
        self.assertIn("--self-test", cli_strings)
        self.assertIn("--allow-malformed-payloads", cli_strings)
        self.assertTrue(any("format=draco" in text for text in cli_strings))
        self.assertTrue(
            any(
                isinstance(node, ast.Call) and _call_name(node) == "run_self_test"
                for node in ast.walk(cli)
            )
        )

        # Verify decode-failure exit branches use EXIT_DECODE_FAILURE.
        exit_assigns = [
            node
            for node in ast.walk(cli)
            if isinstance(node, ast.Assign)
            and any(isinstance(t, ast.Name) and t.id == "exit_code" for t in node.targets)
            and isinstance(node.value, ast.Name)
            and node.value.id == "EXIT_DECODE_FAILURE"
        ]
        self.assertGreaterEqual(len(exit_assigns), 2)
        if_tests = [ast.unparse(node.test) for node in ast.walk(cli) if isinstance(node, ast.If)]
        self.assertIn("not measurement.decoded_samples", if_tests)
        self.assertIn("measurement.malformed_payload_count > 0 and (not args.allow_malformed_payloads)", if_tests)

    def test_compressed_pointcloud_mcap_inspector_contracts(self) -> None:
        """Verify compressed point-cloud MCAP inspector contracts."""
        mod = _parse_python("Scripts/smoke/mcap/compressed_pointcloud_mcap_inspect.py")
        assign = _assignments(mod)
        self.assertEqual("/unity/point_cloud", _const_value(assign.get("RAW_TOPIC")))
        self.assertEqual("/unity/point_cloud_draco", _const_value(assign.get("COMPRESSED_TOPIC")))
        self.assertEqual("foxglove.PointCloud", _const_value(assign.get("RAW_SCHEMA_NAME")))
        self.assertEqual("foxglove.CompressedPointCloud", _const_value(assign.get("COMPRESSED_SCHEMA_NAME")))
        self.assertEqual(34, _const_value(assign.get("COMPRESSED_POINTCLOUD_DATA_TAG")))
        self.assertEqual(42, _const_value(assign.get("COMPRESSED_POINTCLOUD_FORMAT_TAG")))
        self.assertTrue(
            any(
                isinstance(node, ast.Call) and _call_name(node) == "decode_compressed_pointcloud_payload"
                for node in ast.walk(mod)
            )
        )
        comparisons = [ast.unparse(node) for node in ast.walk(mod) if isinstance(node, ast.Compare)]
        self.assertIn("encoding == 'protobuf'", comparisons)
        self.assertIn("schema_encoding == 'protobuf'", comparisons)

    def test_msgpack_live_probe_contracts(self) -> None:
        """Verify Phase 168 MsgPack live probe validation and CLI contracts."""
        proto = _parse_python("Scripts/smoke/websocket/phase168_msgpack_live_probe/protocol_surface.py")
        proto_assign = _assignments(proto)
        self.assertEqual("/phase168/msgpack_smoke", _const_value(proto_assign.get("DEFAULT_TOPIC")))
        self.assertEqual("msgpack", _const_value(proto_assign.get("EXPECTED_ENCODING")))

        decoder = _parse_python("Scripts/smoke/websocket/phase168_msgpack_live_probe/msgpack_decoder.py")
        self.assertIsNotNone(_find_function(decoder, "decode_msgpack_value"))

        validation = _parse_python("Scripts/smoke/websocket/phase168_msgpack_live_probe/sample_validation.py")
        validation_strings = _all_string_constants(validation)
        self.assertTrue(any("phase == 168" in text for text in validation_strings))

        cli = _parse_python("Scripts/smoke/websocket/phase168_msgpack_live_probe/report_and_cli.py")
        self.assertIn("--self-test", _all_string_constants(cli))

    def test_core_smoke_script_hardening_contracts(self) -> None:
        """Verify WebSocket, QoS, asset, and slow-camera smoke script contracts."""
        tf_mod = _parse_python("Scripts/smoke/websocket/tf_websocket_smoke.py")
        tf_assign = _assignments(tf_mod)
        self.assertEqual("/tf", _const_value(tf_assign.get("DEFAULT_TOPIC")))
        self.assertIn("DEFAULT_ADVERTISE_TIMEOUT_SECONDS", tf_assign)
        self.assertIsNotNone(_find_function(tf_mod, "wait_for_channel"))
        self.assertIsNotNone(_find_function(tf_mod, "drain_for_seconds"))
        self.assertTrue(
            any(
                isinstance(node, ast.Call)
                and _call_name(node) == "build_subscribe_payload"
                and node.args
                and ast.unparse(node.args[0]) == "channel.channel_id"
                for node in ast.walk(tf_mod)
            )
        )
        describe_fn = _find_function(tf_mod, "describe_message_payload")
        self.assertIsNotNone(describe_fn)
        self.assertEqual(["payload", "encoding"], [arg.arg for arg in describe_fn.args.args])
        self.assertIn(
            "encoding.lower() == 'json'",
            [ast.unparse(node.test) for node in ast.walk(describe_fn) if isinstance(node, ast.If)],
        )
        self.assertTrue(
            any(
                isinstance(node, ast.Constant)
                and isinstance(node.value, str)
                and "payloadBytes=" in node.value
                for node in ast.walk(describe_fn)
            )
        )
        ws_stub = types.ModuleType("websockets")
        ws_stub.WebSocketClientProtocol = object
        tf_live = _load_module(
            "_p8_tf_websocket_smoke_check",
            "Scripts/smoke/websocket/tf_websocket_smoke.py",
            stub_modules={"websockets": ws_stub},
        )
        self.assertEqual(
            "encoding=protobuf payloadBytes=10",
            tf_live.describe_message_payload(b"\x01" * 10, "protobuf"),
        )
        self.assertEqual(
            "json decode failed payloadBytes=4",
            tf_live.describe_message_payload(b"{bad", "json"),
        )

        qos_proto = _parse_python("Scripts/smoke/websocket/pointcloud_qos_probe/protocol_surface.py")
        self.assertEqual(6, _const_value(_assignments(qos_proto).get("EXIT_DECODE_FAILURE")))
        self.assertTrue(
            any(isinstance(node, ast.ClassDef) and node.name == "TopicNotFoundError" for node in qos_proto.body)
        )
        qos_conn = _parse_python("Scripts/smoke/websocket/pointcloud_qos_probe/connection_measurement.py")
        self.assertIsNotNone(_find_function(qos_conn, "wait_for_channel"))
        qos_cli = _parse_python("Scripts/smoke/websocket/pointcloud_qos_probe/report_and_cli.py")
        self.assertTrue(
            any(
                isinstance(node, ast.Assign)
                and any(isinstance(t, ast.Name) and t.id == "result" for t in node.targets)
                and _const_value(node.value) == "DECODE_FAILURE"
                for node in ast.walk(qos_cli)
            )
        )
        self.assertTrue(
            any(
                isinstance(node, ast.Assign)
                and any(isinstance(t, ast.Name) and t.id == "exit_code" for t in node.targets)
                and isinstance(node.value, ast.Name)
                and node.value.id == "EXIT_DECODE_FAILURE"
                for node in ast.walk(qos_cli)
            )
        )

        fetch_mod = _parse_python("Scripts/smoke/assets/fetch_asset_smoke.py")
        fetch_assign = _assignments(fetch_mod)
        self.assertEqual("PAYLOAD_START", ast.unparse(fetch_assign["MIN_FETCH_ASSET_RESPONSE_BYTES"]))
        self.assertIn(
            "len(data) < MIN_FETCH_ASSET_RESPONSE_BYTES",
            [ast.unparse(node.test) for node in ast.walk(fetch_mod) if isinstance(node, ast.If)],
        )
        fetch_strings = _all_string_constants(fetch_mod)
        self.assertTrue(any("FetchAsset response too short" in text for text in fetch_strings))
        self.assertTrue(any("Invalid fetchAsset response" in text for text in fetch_strings))
        self.assertTrue(
            any(
                isinstance(node, ast.ExceptHandler)
                and isinstance(node.type, ast.Name)
                and node.type.id == "ValueError"
                and node.name == "exc"
                for node in ast.walk(fetch_mod)
            )
        )

        attach_consts = _parse_python("Scripts/smoke/mcap/phase34_attachment_mcap/fixture_constants.py")
        attach_assign = _assignments(attach_consts)
        self.assertIn("MESSAGE_INDEX_RECORDS_BYTE_LENGTH", attach_assign)
        self.assertIn("ZERO_CRC_SENTINEL", attach_assign)

        cam_mod = _parse_python("Scripts/smoke/websocket/phase40_slow_camera_client.py")
        self.assertEqual(8192, _const_value(_assignments(cam_mod).get("MAX_HANDSHAKE_RESPONSE_BYTES")))
        self.assertTrue(any("Handshake response exceeded" in text for text in _all_string_constants(cam_mod)))
        find_fn = _find_function(cam_mod, "find_channel_id_in_advertise_message")
        self.assertIsNotNone(find_fn)
        self.assertEqual(["message", "topic"], [arg.arg for arg in find_fn.args.args])
        self.assertTrue(
            any(
                isinstance(node, ast.Call)
                and isinstance(node.func, ast.Attribute)
                and isinstance(node.func.value, ast.Name)
                and node.func.value.id == "json"
                and node.func.attr == "loads"
                for node in ast.walk(cam_mod)
            )
        )
        self.assertTrue(
            any(
                isinstance(node, ast.Call)
                and _call_name(node) == "find_channel_id_in_advertise_message"
                and len(node.args) == 2
                and ast.unparse(node.args[0]) == "message"
                and ast.unparse(node.args[1]) == "CAMERA_TOPIC"
                for node in ast.walk(cam_mod)
            )
        )
        find_text_fn = _find_function(cam_mod, "find_channel_id_in_advertise_text")
        self.assertIsNotNone(find_text_fn)
        self.assertTrue(
            any(
                isinstance(node, ast.Assign)
                and [ast.unparse(t) for t in node.targets] == ["message"]
                and ast.unparse(node.value) == "json.loads(text)"
                for node in ast.walk(find_text_fn)
            ),
            "find_channel_id_in_advertise_text must assign message = json.loads(text)",
        )
        cam_live = _load_module(
            "_p8_slow_camera_client_check",
            "Scripts/smoke/websocket/phase40_slow_camera_client.py",
        )
        escaped_topic = cam_live.CAMERA_TOPIC.replace("/", r"\/")
        escaped_adv = (
            '{"op":"advertise","channels":[{"id":31,"topic":"' + escaped_topic + '"}]}'
        )
        self.assertEqual(31, cam_live.find_channel_id_in_advertise_text(escaped_adv, cam_live.CAMERA_TOPIC))
        priority_adv = json.dumps(
            {
                "op": "advertise",
                "note": '{"id":99,"topic":"' + cam_live.CAMERA_TOPIC + '"}',
                "channels": [{"id": 42, "topic": cam_live.CAMERA_TOPIC}],
            }
        )
        self.assertEqual(42, cam_live.find_channel_id_in_advertise_text(priority_adv, cam_live.CAMERA_TOPIC))


if __name__ == "__main__":
    unittest.main()
