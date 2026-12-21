"""AST structural contract checks for Windows ROS2 runtime build and smoke scripts."""

from __future__ import annotations

import ast
import unittest
from pathlib import Path

REPO_ROOT = Path(__file__).resolve().parents[4]

JAZZY_EXPECTED_SHA = "25040a5326aa756d31093771ffb3e461e17a4dc0e117a14567ac488bbfb8275d"
HUMBLE_EXPECTED_SHA = "fa6310404c6f3f418b33c19987c2187ce4ebdf3976113c591df5ae887990f5f1"


def _parse_module(rel_path: str) -> ast.Module:
    """Parse a repository Python source file into an AST module."""
    return ast.parse((REPO_ROOT / rel_path).read_text(encoding="utf-8"), filename=rel_path)


def _parse_group(*rel_paths: str) -> list[ast.Module]:
    """Parse one or more Python files forming a split script module."""
    return [_parse_module(path) for path in rel_paths]


def _string_constants(trees: list[ast.Module]) -> list[str]:
    """Collect string constant values across parsed AST modules."""
    values: list[str] = []
    for tree in trees:
        for child in ast.walk(tree):
            if isinstance(child, ast.Constant) and isinstance(child.value, str):
                values.append(child.value)
    return values


def _function_names(trees: list[ast.Module]) -> set[str]:
    """Collect function definition names across parsed AST modules."""
    return {
        node.name
        for tree in trees
        for node in ast.walk(tree)
        if isinstance(node, ast.FunctionDef)
    }


def _top_level_constants(trees: list[ast.Module]) -> dict[str, ast.AST]:
    """Map single-target top-level assignment names to their AST value nodes."""
    mapping: dict[str, ast.AST] = {}
    for tree in trees:
        for node in tree.body:
            if isinstance(node, ast.Assign) and len(node.targets) == 1 and isinstance(node.targets[0], ast.Name):
                mapping[node.targets[0].id] = node.value
    return mapping


def _all_identifiers(trees: list[ast.Module]) -> set[str]:
    """Collect identifier names referenced as Name nodes or attribute names."""
    names: set[str] = set()
    for tree in trees:
        for node in ast.walk(tree):
            if isinstance(node, ast.Name):
                names.add(node.id)
            elif isinstance(node, ast.Attribute):
                names.add(node.attr)
    return names


def _path_div_parts(node: ast.AST) -> list[str] | None:
    """Flatten a pathlib '/' expression starting at a Name into ordered segment names."""
    parts: list[str] = []
    cur = node
    while isinstance(cur, ast.BinOp) and isinstance(cur.op, ast.Div):
        if not isinstance(cur.right, ast.Constant) or not isinstance(cur.right.value, str):
            return None
        parts.append(cur.right.value)
        cur = cur.left
    if not isinstance(cur, ast.Name):
        return None
    parts.append(cur.id)
    parts.reverse()
    return parts


class R2fuRuntimeScriptContractTests(unittest.TestCase):
    """Verify structural contracts for Humble, Jazzy, and Lyrical build and smoke scripts."""

    def test_lyrical_build_and_orchestrator_contracts(self) -> None:
        """Verify Lyrical builder package identity, RMW guard regeneration, and orchestrator defaults."""
        build = _parse_group(
            "Scripts/ros2forunity/windows/lyrical/build_r2fu_runtime_package.py",
            "Scripts/ros2forunity/windows/lyrical/lyrical_artifact_config.py",
            "Scripts/ros2forunity/windows/lyrical/Decomposed/build_r2fu_runtime_package/01_types_and_inputs.py",
            "Scripts/ros2forunity/windows/lyrical/Decomposed/build_r2fu_runtime_package/02_package_files.py",
            "Scripts/ros2forunity/windows/lyrical/Decomposed/build_r2fu_runtime_package/03_runtime_extraction_and_patching.py",
            "Scripts/ros2forunity/windows/lyrical/Decomposed/build_r2fu_runtime_package/04_build_pipeline.py",
        )
        consts = _top_level_constants(build)
        self.assertIsInstance(consts.get("ARTIFACT_NAME"), ast.Constant)
        self.assertEqual(consts["ARTIFACT_NAME"].value, "Ros2ForUnity_lyrical_standalone_windows_x86_64.zip")
        self.assertIsInstance(consts.get("RUNTIME_ID"), ast.Constant)
        self.assertEqual(consts["RUNTIME_ID"].value, "r2fu-lyrical-win64")
        self.assertIsInstance(consts.get("PACKAGE_NAME"), ast.Constant)
        self.assertEqual(consts["PACKAGE_NAME"].value, "dev.unity2foxglove.ros2forunity.runtime.lyrical.win64")
        self.assertIn("patch_rmw_guard", _function_names(build))
        self.assertTrue(any("ValidateRmwImplementation" in s for s in _string_constants(build)))

        wrapper = _parse_group("Scripts/ros2forunity/windows/lyrical/phase146b_r2fu_lyrical_windows_build.py")
        impl = _parse_group("Scripts/ros2forunity/windows/lyrical/phase146b_r2fu_lyrical_windows_build/implementation.py")
        self.assertIn("implementation.py", _string_constants(wrapper))
        impl_strings = _string_constants(impl)
        self.assertIn("r2fu-lyrical-win64", impl_strings)
        self.assertTrue(any("phase146b" in s for s in impl_strings))
        called_lyrical = any(
            isinstance(node, ast.Call)
            and isinstance(node.func, ast.Name)
            and node.func.id == "default_ros2_root"
            and len(node.args) >= 1
            and isinstance(node.args[0], ast.Constant)
            and node.args[0].value == "lyrical"
            for tree in impl
            for node in ast.walk(tree)
        )
        self.assertTrue(called_lyrical)

    def test_lyrical_zenoh_smoke_and_rviz_qos_contracts(self) -> None:
        """Verify Lyrical Zenoh smoke helper controls, router cleanup, QoS flags, and RViz QoS."""
        smoke = _parse_group(
            "Scripts/smoke/ros2/phase162_lyrical_zenoh_player_smoke.py",
            "Scripts/smoke/ros2/phase162_lyrical_zenoh_player_smoke/__main__.py",
            "Scripts/smoke/ros2/phase162_lyrical_zenoh_player_smoke/command_builders.py",
            "Scripts/smoke/ros2/phase162_lyrical_zenoh_player_smoke/foundation.py",
            "Scripts/smoke/ros2/phase162_lyrical_zenoh_player_smoke/process_support.py",
            "Scripts/smoke/ros2/phase162_lyrical_zenoh_player_smoke/runtime_and_entrypoint.py",
        )
        strings = _string_constants(smoke)
        funcs = _function_names(smoke)
        ids = _all_identifiers(smoke)
        for token in (
            "--rmw-implementation",
            "rmw_zenoh_cpp",
            "--echo-output",
            "--zenoh-router",
            "Started",
            "taskkill",
            "--scripting-backend",
            "il2cpp",
            "topic",
            "echo",
            "PHASE162_LYRICAL_ZENOH_RVIZ2_POINTCLOUD2_PASS",
            "--echo-only",
            "--no-rviz",
            "--release-router-on-exit",
            "ZENOH_ROUTER_CHECK_ATTEMPTS",
            "sensor_msgs/msg/PointCloud2",
            "--qos-reliability",
            "best_effort",
            "--qos-depth",
            "1",
        ):
            self.assertIn(token, strings, f"Missing smoke string {token!r}")
        self.assertTrue(any("router-ready-marker" in s for s in strings))
        self.assertIn("captured_rviz_processes", ids, "Missing smoke identifier 'captured_rviz_processes'")
        for fn in (
            "wait_for_marker",
            "kill_process_tree",
            "build_rviz_acceptance_args",
            "run_phase138u_with_rviz_capture",
            "wait_for_rviz_shutdown_before_router_cleanup",
        ):
            self.assertIn(fn, funcs, f"Missing smoke function {fn!r}")
        imported_rviz = any(
            isinstance(node, ast.Import)
            and any(
                alias.name == "phase138u_lidar_deskew_rviz2_acceptance"
                and alias.asname == "phase138u"
                for alias in node.names
            )
            for tree in smoke
            for node in ast.walk(tree)
        )
        self.assertTrue(imported_rviz)

        rviz = _parse_group("Scripts/smoke/ros2/launch_phase138u_lidar_deskew_rviz2.py")
        rviz_strings = _string_constants(rviz)
        self.assertTrue(any("Reliability Policy: Best Effort" in s for s in rviz_strings))
        self.assertTrue(any("Depth: 1" in s for s in rviz_strings))

    def test_jazzy_sync_build_validate_and_inspect_contracts(self) -> None:
        """Verify Jazzy scripts pin the refreshed artifact hash, delta lists, and bootstrap patch."""
        sync = _parse_group("Scripts/ros2forunity/windows/jazzy/sync_r2fu_artifact_to_unity2foxglove.py")
        sync_consts = _top_level_constants(sync)
        self.assertIn("EXPECTED_ARTIFACT_SHA256", sync_consts)
        self.assertEqual(getattr(sync_consts["EXPECTED_ARTIFACT_SHA256"], "value", None), JAZZY_EXPECTED_SHA)
        self.assertIn("r2fu-runtime-artifacts", _string_constants(sync))

        build = _parse_group(
            "Scripts/ros2forunity/windows/jazzy/build_r2fu_runtime_package.py",
            "Scripts/ros2forunity/windows/jazzy/Decomposed/build_r2fu_runtime_package/01_types_and_inputs.py",
            "Scripts/ros2forunity/windows/jazzy/Decomposed/build_r2fu_runtime_package/02_package_files.py",
            "Scripts/ros2forunity/windows/jazzy/Decomposed/build_r2fu_runtime_package/03_runtime_extraction_and_patching.py",
            "Scripts/ros2forunity/windows/jazzy/Decomposed/build_r2fu_runtime_package/04_build_pipeline.py",
        )
        build_consts = _top_level_constants(build)
        self.assertIn("EXPECTED_ARTIFACT_SHA256", build_consts)
        self.assertEqual(getattr(build_consts["EXPECTED_ARTIFACT_SHA256"], "value", None), JAZZY_EXPECTED_SHA)
        for name in (
            "PHASE161_ADDED_DLLS",
            "V083_EXCLUDED_TEST_TYPESUPPORT_DLLS",
            "PHASE161_ASSET_CRITICAL_BASELINE",
        ):
            self.assertIn(name, build_consts)
        self.assertIn("patch_standalone_environment_bootstrap", _function_names(build))
        build_strings = _string_constants(build)
        self.assertTrue(any("AMENT_PREFIX_PATH" in s for s in build_strings))
        self.assertTrue(any("_wputenv_s" in s for s in build_strings))

        validator_foundation = _parse_group(
            "Scripts/ros2forunity/windows/jazzy/validate_r2fu_runtime_package/sections/checks_foundation.py",
        )
        validator = _parse_group(
            "Scripts/ros2forunity/windows/jazzy/validate_r2fu_runtime_package/sections/checks_foundation.py",
            "Scripts/ros2forunity/windows/jazzy/validate_r2fu_runtime_package/sections/checks_runtime.py",
            "Scripts/ros2forunity/windows/jazzy/validate_r2fu_runtime_package/sections/checks.py",
        )
        val_consts = _top_level_constants(validator_foundation)
        self.assertIn("EXPECTED_ARTIFACT_SHA256", val_consts)
        self.assertEqual(getattr(val_consts["EXPECTED_ARTIFACT_SHA256"], "value", None), JAZZY_EXPECTED_SHA)
        val_strings = _string_constants(validator)
        for phrase in (
            "Phase161 added DLL paths are present",
            "v0.8.3 test-only typesupport DLL paths are absent",
            "Phase161 asset-critical baseline paths are present",
        ):
            self.assertTrue(any(phrase in s for s in val_strings), f"Missing validator phrase {phrase!r}")

        inspect_mod = _parse_group("Scripts/ros2forunity/windows/jazzy/inspect_r2fu_runtime_artifact.py")
        inspect_strings = _string_constants(inspect_mod)
        self.assertIn("r2fu-runtime-artifacts", inspect_strings)
        self.assertIn("Ros2ForUnity_jazzy_standalone_windows_x86_64.zip", inspect_strings)

    def test_humble_scripts_and_shared_windows_env_contracts(self) -> None:
        """Verify Humble sync/build/smoke scripts and shared Windows Qt plugin environment setup."""
        sync = _parse_group("Scripts/ros2forunity/windows/humble/sync_r2fu_artifact_to_unity2foxglove.py")
        sync_consts = _top_level_constants(sync)
        self.assertIn("EXPECTED_ARTIFACT_SHA256", sync_consts)
        self.assertEqual(getattr(sync_consts["EXPECTED_ARTIFACT_SHA256"], "value", None), HUMBLE_EXPECTED_SHA)
        self.assertIn("RUNTIME_PACKAGE_PREFIX", sync_consts)

        build = _parse_group(
            "Scripts/ros2forunity/windows/humble/build_r2fu_runtime_package.py",
            "Scripts/ros2forunity/windows/humble/Decomposed/build_r2fu_runtime_package/01_types_and_inputs.py",
            "Scripts/ros2forunity/windows/humble/Decomposed/build_r2fu_runtime_package/02_package_files.py",
            "Scripts/ros2forunity/windows/humble/Decomposed/build_r2fu_runtime_package/03_runtime_extraction_and_patching.py",
            "Scripts/ros2forunity/windows/humble/Decomposed/build_r2fu_runtime_package/04_build_pipeline.py",
        )
        build_consts = _top_level_constants(build)
        self.assertEqual(getattr(build_consts["ARTIFACT_NAME"], "value", None), "Ros2ForUnity_humble_standalone_windows_x86_64.zip")
        self.assertEqual(getattr(build_consts["RUNTIME_ID"], "value", None), "r2fu-humble-win64")
        self.assertEqual(getattr(build_consts["PACKAGE_NAME"], "value", None), "dev.unity2foxglove.ros2forunity.runtime.humble.win64")

        smoke = _parse_group(
            "Scripts/smoke/ros2/phase160_humble_lidar_deskew_acceptance/cli.py",
            "Scripts/smoke/ros2/phase160_humble_lidar_deskew_acceptance/foundation.py",
            "Scripts/smoke/ros2/phase160_humble_lidar_deskew_acceptance/probe_runtime.py",
            "Scripts/smoke/ros2/phase160_humble_lidar_deskew_acceptance/rviz_config.py",
            "Scripts/smoke/ros2/phase160_humble_lidar_deskew_acceptance/validation.py",
        )
        smoke_consts = _top_level_constants(smoke)
        self.assertEqual(getattr(smoke_consts.get("RESULT_MARKER"), "value", None), "PHASE160_RESULT_JSON:")
        smoke_strings = _string_constants(smoke)
        self.assertIn("--probe", smoke_strings)
        self.assertTrue(any("Manual pass criterion" in s for s in smoke_strings))
        self.assertTrue(any("phase160_humble_" in s for s in smoke_strings))
        self.assertTrue(any("ros2-windows/ros2_humble" in s for s in smoke_strings))
        self.assertIn("launch_rviz", _all_identifiers(smoke))
        self.assertFalse(any("phase138u_lidar_deskew_rviz2_acceptance" in s for s in smoke_strings))
        called_humble = any(
            isinstance(node, ast.Call)
            and (
                (isinstance(node.func, ast.Name) and node.func.id == "default_ros2_root")
                or (isinstance(node.func, ast.Attribute) and node.func.attr == "default_ros2_root")
            )
            and len(node.args) >= 1
            and isinstance(node.args[0], ast.Constant)
            and node.args[0].value == "humble"
            for tree in smoke
            for node in ast.walk(tree)
        )
        self.assertTrue(called_humble)

        ros2_env = _parse_group(
            "Scripts/smoke/ros2/_ros2_windows_env/environment.py",
            "Scripts/smoke/ros2/_ros2_windows_env/foundation.py",
            "Scripts/smoke/ros2/_ros2_windows_env/process.py",
            "Scripts/smoke/ros2/_ros2_windows_env/rviz.py",
        )
        env_strings = _string_constants(ros2_env)
        self.assertIn("QT_QPA_PLATFORM_PLUGIN_PATH", env_strings)
        rviz_env = _parse_module("Scripts/smoke/ros2/_ros2_windows_env/rviz.py")
        candidate_assigns = [
            node
            for node in ast.walk(rviz_env)
            if isinstance(node, ast.Assign)
            and len(node.targets) == 1
            and isinstance(node.targets[0], ast.Name)
            and node.targets[0].id == "qt_plugin_candidates"
        ]
        self.assertEqual(len(candidate_assigns), 1)
        self.assertIsInstance(candidate_assigns[0].value, ast.Tuple)
        actual_candidates = [_path_div_parts(elt) for elt in candidate_assigns[0].value.elts]
        self.assertEqual(
            actual_candidates,
            [
                ["pixi", "Library", "lib", "qt6", "plugins"],
                ["pixi", "Library", "plugins"],
                ["pixi", "Library", "bin", "plugins"],
                ["pixi", "Lib", "site-packages", "PyQt5", "Qt5", "plugins"],
            ],
        )
        has_humble_in_root = any(
            isinstance(node, ast.Compare)
            and isinstance(node.left, ast.Constant)
            and node.left.value == "humble"
            and any(isinstance(op, ast.In) for op in node.ops)
            and any(isinstance(comp, ast.Name) and comp.id == "root_text" for comp in node.comparators)
            for tree in ros2_env
            for node in ast.walk(tree)
        )
        has_path_distro_humble = any(
            isinstance(node, ast.Assign)
            and len(node.targets) == 1
            and isinstance(node.targets[0], ast.Name)
            and node.targets[0].id == "path_distro"
            and isinstance(node.value, ast.Constant)
            and node.value.value == "humble"
            for tree in ros2_env
            for node in ast.walk(tree)
        )
        self.assertTrue(has_humble_in_root)
        self.assertTrue(has_path_distro_humble)
