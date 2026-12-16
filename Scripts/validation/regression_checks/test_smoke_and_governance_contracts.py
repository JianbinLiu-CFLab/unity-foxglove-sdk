# Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
# SPDX-License-Identifier: Apache-2.0
# Purpose: Behavioral and AST regression tests for smoke scripts, R2FU helpers, conformance overlays, and non-C# comment governance.
"""Regression checks replacing Python/script source-text assertions migrated in Plan 229B."""

from __future__ import annotations

import ast
from contextlib import redirect_stderr
import importlib
import io
from pathlib import Path
import struct
import sys
import tempfile
import unittest
from unittest import mock

_REPO_ROOT = Path(__file__).resolve().parents[3]


class _FakeBoundedResult:
    """Minimal stand-in for process_runner.BoundedProcessResult."""

    def __init__(self, returncode: int, stdout: str, stderr: str, timed_out: bool = False) -> None:
        """Store captured process exit code, stdout, stderr, and timeout state."""
        self.returncode = returncode
        self.stdout = stdout
        self.stderr = stderr
        self.timed_out = timed_out


class SmokeAndGovernanceContractsTests(unittest.TestCase):
    """Covers Plan 229B Python/script behavioral and AST contracts."""

    def test_phase34_attachment_mcap_keys_statistics_and_chunk_index_by_channel_id(self) -> None:
        """134-29D-2: generated Phase34 attachment MCAP keys statistics and chunk index maps by CHANNEL_ID."""
        from Scripts.smoke.mcap.phase34_attachment_mcap import fixture_builder, fixture_constants, record_encoding

        channel_id = fixture_constants.CHANNEL_ID
        stats = record_encoding.statistics_content()
        # Statistics record layout: message_count(Q), schema_count(H), channel_count(I),
        # attachment_count(I), metadata_count(I), chunk_count(I), start(Q), end(Q), map_len(I), entries[(H, Q)...]
        map_len_offset = 8 + 2 + 4 + 4 + 4 + 4 + 8 + 8
        map_len = struct.unpack_from("<I", stats, map_len_offset)[0]
        self.assertEqual(map_len, 10)
        stats_channel_id, stats_count = struct.unpack_from("<HQ", stats, map_len_offset + 4)
        self.assertEqual(stats_channel_id, channel_id)
        self.assertEqual(stats_count, 1)

        chunk_idx = record_encoding.chunk_index_content(100, 200, 300, 40, 50, 50)
        # ChunkIndex layout: start(Q), end(Q), chunk_start(Q), chunk_len(Q), map_len(I), entries[(H, Q)...]
        idx_map_len_offset = 8 + 8 + 8 + 8
        idx_map_len = struct.unpack_from("<I", chunk_idx, idx_map_len_offset)[0]
        self.assertEqual(idx_map_len, 10)
        idx_channel_id, idx_offset = struct.unpack_from("<HQ", chunk_idx, idx_map_len_offset + 4)
        self.assertEqual(idx_channel_id, channel_id)
        self.assertEqual(idx_offset, 300)

        mcap_bytes, attachment_payload = fixture_builder.build_smoke_file()
        self.assertTrue(mcap_bytes.startswith(fixture_constants.MAGIC))
        self.assertTrue(mcap_bytes.endswith(fixture_constants.MAGIC))
        self.assertGreater(len(attachment_payload), 0)

    def test_topic_rate_probe_declares_topic_not_found_error_before_wait_for_channel(self) -> None:
        """134-29F: topic_rate_probe declares TopicNotFoundError before wait_for_channel in AST."""
        probe_path = _REPO_ROOT / "Scripts" / "smoke" / "websocket" / "topic_rate_probe.py"
        tree = ast.parse(probe_path.read_text(encoding="utf-8"), filename=str(probe_path))

        class_line = None
        wait_line = None
        for node in tree.body:
            if isinstance(node, ast.ClassDef) and node.name == "TopicNotFoundError":
                class_line = node.lineno
            elif isinstance(node, ast.AsyncFunctionDef) and node.name == "wait_for_channel":
                wait_line = node.lineno

        self.assertIsNotNone(class_line, "TopicNotFoundError class not found in topic_rate_probe.py")
        self.assertIsNotNone(wait_line, "async def wait_for_channel not found in topic_rate_probe.py")
        self.assertLess(class_line, wait_line)

    def test_dotnet_mcap_smoke_scripts_surface_captured_stdout_and_stderr_on_failure(self) -> None:
        """134-29G: phase44, phase68, and ros2_cdr print captured stdout and stderr when dotnet fails."""
        phase44 = importlib.import_module("Scripts.smoke.mcap.phase44_all_schemas_mcap")
        phase68 = importlib.import_module("Scripts.smoke.mcap.phase68_indexed_reader_smoke")
        ros2_cdr = importlib.import_module("Scripts.smoke.mcap.ros2_cdr_mcap_inspect")

        fake_failure = _FakeBoundedResult(returncode=7, stdout="CAPTURED_STDOUT_TOKEN\n", stderr="CAPTURED_STDERR_TOKEN\n")

        with tempfile.TemporaryDirectory() as tmp:
            # 1. phase44_all_schemas_mcap.main()
            out_p44 = str(Path(tmp) / "p44.mcap")
            err_buf = io.StringIO()
            with (
                mock.patch.object(phase44.shutil, "which", return_value="dotnet"),
                mock.patch.object(phase44, "run_bounded", return_value=fake_failure),
                mock.patch.object(sys, "argv", ["phase44_all_schemas_mcap.py", "--output", out_p44]),
                redirect_stderr(err_buf),
            ):
                rc = phase44.main()
            self.assertEqual(rc, 7)
            self.assertIn("CAPTURED_STDOUT_TOKEN", err_buf.getvalue())
            self.assertIn("CAPTURED_STDERR_TOKEN", err_buf.getvalue())

            # 2. phase68_indexed_reader_smoke.main()
            dummy_mcap = Path(tmp) / "p68.mcap"
            dummy_mcap.write_bytes(b"MCAP-DUMMY-PAYLOAD")
            err_buf = io.StringIO()
            with (
                mock.patch.object(phase68.shutil, "which", return_value="dotnet"),
                mock.patch.object(phase68, "run_bounded", return_value=fake_failure),
                mock.patch.object(sys, "argv", ["phase68_indexed_reader_smoke.py", str(dummy_mcap)]),
                redirect_stderr(err_buf),
            ):
                rc = phase68.main()
            self.assertEqual(rc, 7)
            self.assertIn("CAPTURED_STDOUT_TOKEN", err_buf.getvalue())
            self.assertIn("CAPTURED_STDERR_TOKEN", err_buf.getvalue())

            # 3. ros2_cdr_mcap_inspect.run_dotnet()
            err_buf = io.StringIO()
            with (
                mock.patch.object(ros2_cdr, "run_bounded", return_value=fake_failure),
                redirect_stderr(err_buf),
            ):
                rc = ros2_cdr.run_dotnet("--phase93-ros2-full-mcap", str(Path(tmp) / "p93.mcap"))
            self.assertEqual(rc, 7)
            self.assertIn("CAPTURED_STDOUT_TOKEN", err_buf.getvalue())
            self.assertIn("CAPTURED_STDERR_TOKEN", err_buf.getvalue())

    def test_phase131_ros2_smoke_helpers_import_shared_env_without_duplicate_helpers(self) -> None:
        """131D-8 & 131F-1: phase128..131 reuse _ros2_windows_env and release validator includes RVIZ_V1_SAMPLE."""
        forbidden_defs = {
            "build_ros_env",
            "validate_ros2_root",
            "run_ros2",
            "probe_node_list",
            "probe_topic_info",
            "wait_for_publisher",
            "echo_once",
            "launch_rviz",
        }
        smoke_scripts = (
            "Scripts/smoke/ros2/phase128_rviz2_acceptance.py",
            "Scripts/smoke/ros2/phase129_pointcloud2_acceptance.py",
            "Scripts/smoke/ros2/phase130_markerarray_acceptance.py",
            "Scripts/smoke/ros2/phase131_standard_visualization_acceptance.py",
        )
        for rel_path in smoke_scripts:
            path = _REPO_ROOT / rel_path
            tree = ast.parse(path.read_text(encoding="utf-8"), filename=str(path))
            imports_shared = any(
                isinstance(node, ast.Import)
                and any(alias.name == "_ros2_windows_env" and alias.asname == "ros2env" for alias in node.names)
                for node in ast.walk(tree)
            )
            self.assertTrue(imports_shared, f"{rel_path} must import _ros2_windows_env as ros2env")
            defined_funcs = {node.name for node in ast.walk(tree) if isinstance(node, (ast.FunctionDef, ast.AsyncFunctionDef))}
            self.assertEqual(defined_funcs & forbidden_defs, set(), f"{rel_path} duplicates shared helpers")

        validator_mod = importlib.import_module("Scripts.ros2forunity.windows.jazzy.validate_ros2forunity_package")
        for attr in ("RVIZ_V1_SAMPLE", "RVIZ_SAMPLE", "RVIZ_POINTCLOUD2_SAMPLE", "RVIZ_MARKERARRAY_SAMPLE"):
            self.assertTrue(hasattr(validator_mod, attr), f"Missing {attr} in validate_ros2forunity_package")
        self.assertEqual(Path(getattr(validator_mod, "RVIZ_V1_SAMPLE")).name, "RViz2 Standard Visualization v1")

    def test_phase115h_r2fu_jazzy_scripts_preserve_local_patch_governance_and_boundaries(self) -> None:
        """115H-C4, 115H-C5, 115H-F4: R2FU runtime generator/validator and Phase138B orchestrator contracts."""
        phase138b_path = _REPO_ROOT / "Scripts" / "ros2forunity" / "windows" / "jazzy" / "phase138b_r2fu_jazzy_windows_build.py"

        builder_mod = importlib.import_module("Scripts.ros2forunity.windows.jazzy.build_r2fu_runtime_package")
        self.assertTrue(callable(getattr(builder_mod, "collect_local_patch_overlays", None)))
        self.assertTrue(callable(getattr(builder_mod, "apply_local_patch_overlays", None)))
        self.assertEqual(getattr(builder_mod, "LOCAL_PATCH_MARKER", None), "U2F-LOCAL-PATCH")
        self.assertIn("Modifications Copyright", str(getattr(builder_mod, "MODIFICATIONS_COPYRIGHT", "")))

        validator_mod = importlib.import_module("Scripts.ros2forunity.windows.jazzy.validate_r2fu_runtime_package")
        self.assertTrue(callable(getattr(validator_mod, "check_runtime_source_patches", None)))
        self.assertEqual(getattr(validator_mod, "LOCAL_PATCH_MARKER", None), "U2F-LOCAL-PATCH")
        self.assertIn("Modifications Copyright", str(getattr(validator_mod, "MODIFICATIONS_COPYRIGHT", "")))

        phase138b_text = phase138b_path.read_text(encoding="utf-8")
        for term in ("Python orchestrator", "not a project-owned PowerShell", "upstream build entry points"):
            self.assertIn(term.lower(), phase138b_text.lower(), f"Missing '{term}' in {phase138b_path.name}")

    def test_phase105_non_csharp_script_purpose_headers_and_cpp_protocol_group_comment(self) -> None:
        """105A-1..3 & 105C-6: ROS2 bridge scripts have Purpose headers and C++ sidecar documents U2R2 constants."""
        script_paths = (
            "Tools/ros2_bridge/unity2foxglove_ros2_bridge/launch/unity2foxglove_bridge.launch.py",
            "Tools/ros2_bridge/unity2foxglove_ros2_bridge/scripts/run_bridge_sample.ps1",
            "Tools/ros2_bridge/unity2foxglove_ros2_bridge/scripts/run_bridge_sample.sh",
        )
        for rel_path in script_paths:
            header_lines = (_REPO_ROOT / rel_path).read_text(encoding="utf-8").splitlines()[:12]
            self.assertTrue(
                any("Purpose:" in line for line in header_lines),
                f"{rel_path} must include a Purpose: header in its first 12 lines",
            )

        cpp_lines = (
            _REPO_ROOT / "Tools/ros2_bridge/unity2foxglove_ros2_bridge/src/unity2foxglove_ros2_bridge/SocketAndOptions.inl"
        ).read_text(encoding="utf-8").splitlines()
        decl_indices = [idx for idx, line in enumerate(cpp_lines) if "constexpr uint16_t kVersion = 1;" in line]
        self.assertEqual(len(decl_indices), 1)
        lookback = "\n".join(cpp_lines[max(0, decl_indices[0] - 10) : decl_indices[0]])
        self.assertIn("//", lookback)
        self.assertIn("u2r2", lookback.lower())
        self.assertIn("frame", lookback.lower())

    def test_phase121_mcap_conformance_typescript_runner_overlays(self) -> None:
        """121-C2: C# MCAP conformance TypeScript runner overlays export csharp-* ids, supportsVariant, and dotnet."""
        runner_files = (
            "Scripts/mcap/conformance/csharp-runners/CsharpStreamedReaderTestRunner.ts",
            "Scripts/mcap/conformance/csharp-runners/CsharpIndexedReaderTestRunner.ts",
            "Scripts/mcap/conformance/csharp-runners/CsharpWriterTestRunner.ts",
        )
        for rel_path in runner_files:
            path = _REPO_ROOT / rel_path
            self.assertTrue(path.is_file(), f"Missing runner overlay: {rel_path}")
            content = path.read_text(encoding="utf-8")
            self.assertIn("csharp-", content, f"{path.name} must expose csharp-* runner id")
            self.assertIn("supportsVariant", content, f"{path.name} must implement supportsVariant")
            self.assertIn("dotnet", content, f"{path.name} must invoke dotnet conformance runner")


if __name__ == "__main__":
    unittest.main()
