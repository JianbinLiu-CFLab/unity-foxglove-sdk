#!/usr/bin/env python3
# Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
# SPDX-License-Identifier: Apache-2.0
#
# Purpose: Regression tests for the optional ROS2 For Unity package validator.

from __future__ import annotations

import json
import runpy
import subprocess
import sys
import tempfile
import unittest
from pathlib import Path

from Scripts.validation.source_decomposition.source_layout import load_fresh_module


ROOT = Path(__file__).resolve().parents[5]
VALIDATOR_PATH = ROOT / "Scripts" / "ros2forunity" / "windows" / "humble" / "validate_ros2forunity_package.py"


def load_validator_module():
    """Load the optional package validator module under test."""
    return load_fresh_module("validate_ros2forunity_package", VALIDATOR_PATH)


class Ros2ForUnityPackageValidatorTests(unittest.TestCase):
    """Regression coverage for optional package validator edge cases."""

    def setUp(self) -> None:
        """Load a fresh validator module for each test."""
        self.validator = load_validator_module()

    def configure_package_paths(self, root: Path) -> None:
        """Redirect validator globals to a temporary package layout."""
        package = root / "Packages" / "dev.unity2foxglove.ros2forunity"
        runtime = root / "Packages" / "ros2" / "runtimes" / self.validator.RUNTIME_PACKAGE_NAME
        self.validator.ROOT = root
        self.validator.PACKAGE = package
        self.validator.MANIFEST = package / "Compliance" / "ros2-for-unity-adoption-manifest.json"
        self.validator.RUNTIME_INVENTORY = package / "Compliance" / "r2fu-humble-win64-runtime-inventory.json"
        self.validator.RUNTIME_PACKAGE = runtime
        self.validator.RUNTIME_NOTICES = runtime / "THIRD_PARTY_NOTICES.md"
        self.validator.ADAPTER_SAMPLE = package / "Samples~" / "ROS2 For Unity External Adapter"
        self.validator.RVIZ_SAMPLE = package / "Samples~" / "RViz2 Standard Visualization Acceptance"
        self.validator.RVIZ_POINTCLOUD2_SAMPLE = package / "Samples~" / "RViz2 PointCloud2 Acceptance"
        self.validator.RVIZ_MARKERARRAY_SAMPLE = package / "Samples~" / "RViz2 MarkerArray Acceptance"
        self.validator.RVIZ_V1_SAMPLE = package / "Samples~" / "RViz2 Standard Visualization v1"
        self.validator.STANDARD_MESSAGES_SAMPLE = package / "Samples~" / "ROS2 Standard Message Expansion"

    def test_module_invocation_preserves_package_entrypoint(self) -> None:
        """The decomposed package remains executable through python -m."""
        result = subprocess.run(
            [
                sys.executable,
                "-m",
                "Scripts.ros2forunity.windows.humble.validate_ros2forunity_package",
            ],
            cwd=ROOT,
            check=False,
            capture_output=True,
            text=True,
        )
        self.assertEqual(0, result.returncode, result.stderr)
        self.assertIn("validate_ros2forunity_package: 150 check(s) passed.", result.stdout)

    def test_runpy_sequence_isolates_optional_package_submodules(self) -> None:
        """Sequential Humble/Jazzy runpy loads must not reuse section modules."""
        facades = tuple(
            (
                distro,
                ROOT / "Scripts" / "ros2forunity" / "windows" / distro
                / "validate_ros2forunity_package.py",
            )
            for distro in ("humble", "jazzy")
        )
        previous_modules = {
            name: module
            for name, module in sys.modules.items()
            if name == "validate_ros2forunity_package"
            or name.startswith("validate_ros2forunity_package.")
        }
        previous_path = sys.path[:]
        try:
            for first, second in (facades, tuple(reversed(facades))):
                for name in tuple(sys.modules):
                    if (
                        name == "validate_ros2forunity_package"
                        or name.startswith("validate_ros2forunity_package.")
                    ):
                        sys.modules.pop(name, None)
                for _, facade in facades:
                    facade_parent = str(facade.parent)
                    while facade_parent in sys.path:
                        sys.path.remove(facade_parent)
                first_result = runpy.run_path(str(first[1]), run_name="<run_path>")
                first_package = first_result["_phase192_package_module"]
                first_modules = {
                    name: sys.modules[name]
                    for name in sys.modules
                    if name.startswith("validate_ros2forunity_package.")
                }
                second_result = runpy.run_path(str(second[1]), run_name="<run_path>")
                second_package = second_result["_phase192_package_module"]
                self.assertIn(
                    f"windows/{first[0]}/validate_ros2forunity_package.py",
                    Path(first_package.__file__).resolve().as_posix(),
                )
                self.assertIn(
                    f"windows/{second[0]}/validate_ros2forunity_package.py",
                    Path(second_package.__file__).resolve().as_posix(),
                )
                self.assertIsNot(first_package, second_package)
                self.assertEqual(
                    f"r2fu-{first[0]}-win64-runtime-inventory.json",
                    Path(first_package.RUNTIME_INVENTORY).name,
                )
                self.assertEqual(
                    f"r2fu-{second[0]}-win64-runtime-inventory.json",
                    Path(second_package.RUNTIME_INVENTORY).name,
                )
                if second[0] == "humble":
                    self.assertTrue(second_package.RUNTIME_PACKAGE_NAME.endswith(".humble.win64"))
                    self.assertEqual("r2fu-humble-win64", second_package.RUNTIME_ID)
                else:
                    self.assertEqual(
                        "r2fu-jazzy-win64-runtime-notices.md",
                        Path(second_package.RUNTIME_NOTICES).name,
                    )
                    self.assertEqual("rmw_fastrtps_cpp", second_package.EXPECTED_RMW_IMPLEMENTATION)
                for section in (
                    "core",
                    "package_metadata",
                    "manifest",
                    "text_boundaries",
                    "runtime_checks",
                    "sample_checks",
                    "boundary_checks",
                    "entrypoint",
                ):
                    first_module = first_modules[f"validate_ros2forunity_package.{section}"]
                    second_module = sys.modules[f"validate_ros2forunity_package.{section}"]
                    self.assertIsNot(first_module, second_module)
                    self.assertIn(
                        f"windows/{first[0]}/validate_ros2forunity_package",
                        Path(first_module.__spec__.origin).resolve().as_posix(),
                    )
                    self.assertIn(
                        f"windows/{second[0]}/validate_ros2forunity_package",
                        Path(second_module.__spec__.origin).resolve().as_posix(),
                    )
        finally:
            sys.path[:] = previous_path
            for name in tuple(sys.modules):
                if (
                    name == "validate_ros2forunity_package"
                    or name.startswith("validate_ros2forunity_package.")
                ):
                    sys.modules.pop(name, None)
            sys.modules.update(previous_modules)

    def test_main_clears_file_caches_before_running_checks(self) -> None:
        """The validator entrypoint should reset cached file reads before checks."""
        self.validator.JSON_CACHE[Path("stale.json")] = {"stale": True}
        self.validator.TEXT_CACHE[Path("stale.md")] = "stale"

        def cache_check(results):
            """Observe that caches were cleared before the first check runs."""
            self.assertEqual({}, self.validator.JSON_CACHE)
            self.assertEqual({}, self.validator.TEXT_CACHE)
            results.append(self.validator.CheckResult("cache clear observed", True, ""))

        self.validator.check_package_metadata = cache_check
        self.validator.check_required_files = lambda results: None
        self.validator.check_manifest = lambda results: None
        self.validator.check_runtime_inventory = lambda results: None
        self.validator.check_text_boundaries = lambda results: None
        self.validator.check_no_runtime_artifacts = lambda results: None
        self.validator.check_sample_source_boundary = lambda results: None
        self.validator.check_runtime_source_boundary = lambda results: None
        self.validator.check_core_boundary = lambda results: None

        self.assertEqual(self.validator.EXIT_SUCCESS, self.validator.main())

    def test_editor_asmdef_allows_implicit_auto_referenced_default(self) -> None:
        """Missing autoReferenced should keep Unity's implicit true default."""
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            self.configure_package_paths(root)
            editor = self.validator.PACKAGE / "Editor"
            editor.mkdir(parents=True)
            (editor / "Unity2Foxglove.Ros2ForUnity.Editor.asmdef").write_text(
                '{"includePlatforms":["Editor"]}',
                encoding="utf-8",
            )
            (editor / "Ros2ForUnityRuntimeDefineInstaller.cs").write_text(
                "UNITY2FOXGLOVE_ROS2_FOR_UNITY Ros2ForUnityRuntimeSelection.GetStatus() "
                "NamedBuildTarget.Standalone",
                encoding="utf-8",
            )
            (editor / "Ros2ForUnityRuntimeSelection.cs").write_text(
                "RuntimePackagePrefix DiscoverCandidateRuntimes UNITY2FOXGLOVE_ROS2_FOR_UNITY",
                encoding="utf-8",
            )
            results = []

            self.validator.check_no_runtime_artifacts(results)

        surface = next(result for result in results if result.name == "optional package editor surface only enables runtime compile symbol")
        self.assertTrue(surface.ok)

    def test_editor_asmdef_rejects_explicit_auto_referenced_false(self) -> None:
        """Explicit autoReferenced=false should fail the editor asmdef surface check."""
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            self.configure_package_paths(root)
            editor = self.validator.PACKAGE / "Editor"
            editor.mkdir(parents=True)
            (editor / "Unity2Foxglove.Ros2ForUnity.Editor.asmdef").write_text(
                '{"includePlatforms":["Editor"],"autoReferenced":false}',
                encoding="utf-8",
            )
            (editor / "Ros2ForUnityRuntimeDefineInstaller.cs").write_text(
                "UNITY2FOXGLOVE_ROS2_FOR_UNITY Ros2ForUnityRuntimeSelection.GetStatus() "
                "NamedBuildTarget.Standalone",
                encoding="utf-8",
            )
            (editor / "Ros2ForUnityRuntimeSelection.cs").write_text(
                "RuntimePackagePrefix DiscoverCandidateRuntimes UNITY2FOXGLOVE_ROS2_FOR_UNITY",
                encoding="utf-8",
            )
            results = []

            self.validator.check_no_runtime_artifacts(results)

        surface = next(result for result in results if result.name == "optional package editor surface only enables runtime compile symbol")
        self.assertFalse(surface.ok)

    def test_exact_editor_source_generator_artifacts_are_allowed(self) -> None:
        """The package may ship its exact Editor-only source generator toolchain."""
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            self.configure_package_paths(root)
            editor = self.validator.PACKAGE / "Editor"
            source_generators = editor / "SourceGenerators"
            analyzer = (
                source_generators
                / "analyzers"
                / "dotnet"
                / "cs"
                / "Unity2Foxglove.Ros2ForUnity.TerunSourceGenerator.dll"
            )
            analyzer.parent.mkdir(parents=True)
            analyzer.write_bytes(b"analyzer")
            (source_generators / "AnalyzerReleases.Shipped.md").write_text(
                "# Shipped", encoding="utf-8"
            )
            (source_generators / "Directory.Build.props").write_text(
                "<Project />", encoding="utf-8"
            )
            (source_generators / "TerunR2fuSourceGenerator.csproj").write_text(
                "<Project />", encoding="utf-8"
            )
            (editor / "Unity2Foxglove.Ros2ForUnity.Editor.asmdef").write_text(
                '{"includePlatforms":["Editor"]}', encoding="utf-8"
            )
            (editor / "Ros2ForUnityRuntimeDefineInstaller.cs").write_text(
                "UNITY2FOXGLOVE_ROS2_FOR_UNITY Ros2ForUnityRuntimeSelection.GetStatus() "
                "NamedBuildTarget.Standalone",
                encoding="utf-8",
            )
            (editor / "Ros2ForUnityRuntimeSelection.cs").write_text(
                "RuntimePackagePrefix DiscoverCandidateRuntimes UNITY2FOXGLOVE_ROS2_FOR_UNITY",
                encoding="utf-8",
            )
            results = []

            self.validator.check_no_runtime_artifacts(results)

        no_binaries = next(
            result
            for result in results
            if result.name == "optional package has no runtime binaries"
        )
        surface = next(
            result
            for result in results
            if result.name
            == "optional package editor surface only enables runtime compile symbol"
        )
        self.assertTrue(no_binaries.ok)
        self.assertTrue(surface.ok)

    def editor_surface_with_asmref(self, validator, relative: str, content: str):
        """Check a package whose Editor folder is valid except for one .asmref file."""
        with tempfile.TemporaryDirectory() as temp:
            validator.ROOT = Path(temp)
            validator.PACKAGE = validator.ROOT / "Packages" / "dev.unity2foxglove.ros2forunity"
            editor = validator.PACKAGE / "Editor"
            asmref = editor / relative
            asmref.parent.mkdir(parents=True)
            asmref.write_text(content, encoding="utf-8")
            (editor / "Unity2Foxglove.Ros2ForUnity.Editor.asmdef").write_text(
                '{"includePlatforms":["Editor"],"autoReferenced":true}', encoding="utf-8"
            )
            (editor / "Ros2ForUnityRuntimeDefineInstaller.cs").write_text(
                "UNITY2FOXGLOVE_ROS2_FOR_UNITY Ros2ForUnityRuntimeSelection.GetStatus() "
                "NamedBuildTarget.Standalone",
                encoding="utf-8",
            )
            (editor / "Ros2ForUnityRuntimeSelection.cs").write_text(
                "RuntimePackagePrefix DiscoverCandidateRuntimes UNITY2FOXGLOVE_ROS2_FOR_UNITY",
                encoding="utf-8",
            )
            results = []
            validator.check_no_runtime_artifacts(results)
        return next(
            result
            for result in results
            if result.name == "optional package editor surface only enables runtime compile symbol"
        )

    def test_only_the_exact_analyzer_asmref_is_allowed(self) -> None:
        """Every distro accepts the analyzer .asmref only at its path and with its reference."""
        folder = "SourceGenerators/analyzers/"
        name = "Unity2Foxglove.Ros2ForUnity.Analyzers.asmref"
        valid = '{"reference": "Unity2Foxglove.Ros2ForUnity"}'
        cases = (
            ("exact file", folder + name, valid, True),
            ("other folder", "SourceGenerators/" + name, valid, False),
            ("other name", folder + "Other.asmref", valid, False),
            ("other assembly", folder + name, '{"reference": "Unity.FoxgloveSDK"}', False),
            ("no reference", folder + name, "{}", False),
            ("not an object", folder + name, "[]", False),
            ("invalid JSON", folder + name, "{", False),
        )
        for distro in ("humble", "jazzy", "lyrical"):
            validator = load_fresh_module(
                "validate_ros2forunity_package",
                ROOT / "Scripts" / "ros2forunity" / "windows" / distro / "validate_ros2forunity_package.py",
            )
            for label, relative, content, allowed in cases:
                with self.subTest(distro=distro, case=label):
                    surface = self.editor_surface_with_asmref(validator, relative, content)
                    self.assertEqual(allowed, surface.ok, surface.detail)
                    if not allowed:
                        self.assertIn(Path(relative).name, surface.detail)

    def test_binary_outside_exact_editor_analyzer_path_remains_rejected(self) -> None:
        """A similarly named binary elsewhere must not bypass the source-generator exception."""
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            self.configure_package_paths(root)
            misplaced = self.validator.PACKAGE / "Editor" / "CopiedGenerator.dll"
            misplaced.parent.mkdir(parents=True)
            misplaced.write_bytes(b"not approved")
            results = []

            self.validator.check_no_runtime_artifacts(results)

        no_binaries = next(
            result
            for result in results
            if result.name == "optional package has no runtime binaries"
        )
        self.assertFalse(no_binaries.ok)
        self.assertIn("CopiedGenerator.dll", no_binaries.detail)

    def test_native_binary_suffixes_cannot_hide_outside_controlled_roots(self) -> None:
        """Common native build outputs must be rejected anywhere in the adapter."""
        suffixes = (".exe", ".pdb", ".lib", ".a", ".node", ".bin", ".exp", ".ilk")
        for suffix in suffixes:
            with self.subTest(suffix=suffix), tempfile.TemporaryDirectory() as temp:
                root = Path(temp)
                self.configure_package_paths(root)
                artifact = self.validator.PACKAGE / "stray" / f"payload{suffix}"
                artifact.parent.mkdir(parents=True)
                artifact.write_bytes(b"native")
                results = []

                self.validator.check_no_runtime_artifacts(results)

                no_binaries = next(
                    result for result in results
                    if result.name == "optional package has no runtime binaries"
                )
                self.assertFalse(no_binaries.ok, suffix)
                self.assertIn(artifact.name, no_binaries.detail)

    def test_public_phase_scan_covers_rviz_sample_readmes_and_deduplicates_hits(self) -> None:
        """Public docs scanning should include RViz samples and report unique phase tokens."""
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            self.configure_package_paths(root)
            for path in (
                self.validator.PACKAGE / "README.md",
                self.validator.PACKAGE / "THIRD_PARTY_NOTICES.md",
                self.validator.ADAPTER_SAMPLE / "README.md",
                self.validator.RVIZ_POINTCLOUD2_SAMPLE / "README.md",
                self.validator.RVIZ_MARKERARRAY_SAMPLE / "README.md",
                self.validator.RVIZ_V1_SAMPLE / "README.md",
                self.validator.RUNTIME_NOTICES,
            ):
                path.parent.mkdir(parents=True, exist_ok=True)
                path.write_text("", encoding="utf-8")
            (self.validator.RVIZ_SAMPLE / "README.md").parent.mkdir(parents=True, exist_ok=True)
            (self.validator.RVIZ_SAMPLE / "README.md").write_text("Leaked Phase110 token", encoding="utf-8")
            results = []

            self.validator.check_text_boundaries(results)

        phase_result = next(result for result in results if result.name == "public R2FU docs avoid internal phase names")
        self.assertFalse(phase_result.ok)
        self.assertEqual("Phase110", phase_result.detail)

    def test_public_phase_scan_covers_standard_message_sample_readme(self) -> None:
        """The standard-message sample must share the public documentation gate."""
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            self.configure_package_paths(root)
            for path in (
                self.validator.PACKAGE / "README.md",
                self.validator.PACKAGE / "THIRD_PARTY_NOTICES.md",
                self.validator.ADAPTER_SAMPLE / "README.md",
                self.validator.RVIZ_SAMPLE / "README.md",
                self.validator.RVIZ_POINTCLOUD2_SAMPLE / "README.md",
                self.validator.RVIZ_MARKERARRAY_SAMPLE / "README.md",
                self.validator.RVIZ_V1_SAMPLE / "README.md",
                self.validator.RUNTIME_NOTICES,
            ):
                path.parent.mkdir(parents=True, exist_ok=True)
                path.write_text("", encoding="utf-8")
            standard_readme = self.validator.STANDARD_MESSAGES_SAMPLE / "README.md"
            standard_readme.parent.mkdir(parents=True, exist_ok=True)
            standard_readme.write_text("Leaked Phase999 token", encoding="utf-8")
            results = []

            self.validator.check_text_boundaries(results)

        phase_result = next(
            result for result in results
            if result.name == "public R2FU docs avoid internal phase names"
        )
        self.assertFalse(phase_result.ok)
        self.assertIn("Phase999", phase_result.detail)

    def test_runtime_inventory_file_count_must_be_present(self) -> None:
        """Runtime inventory file entries should require a declared fileCount."""
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            self.configure_package_paths(root)
            self.validator.RUNTIME_INVENTORY.parent.mkdir(parents=True)
            self.validator.RUNTIME_INVENTORY.write_text(
                '{"files":[{"path":"rcl.dll","sha256":"abc"}]}',
                encoding="utf-8",
            )
            results = []

            self.validator.check_runtime_inventory(results)

        entries = next(result for result in results if result.name == "runtime inventory file entries")
        self.assertFalse(entries.ok)

    def test_runtime_inventory_uses_the_current_default_rmw_schema_field(self) -> None:
        """A refreshed runtime inventory records its default RMW as `defaultRmwImplementation`."""

        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            self.configure_package_paths(root)
            self.validator.RUNTIME_INVENTORY.parent.mkdir(parents=True, exist_ok=True)
            self.validator.MANIFEST.parent.mkdir(parents=True, exist_ok=True)
            self.validator.RUNTIME_INVENTORY.write_text(
                json.dumps(
                    {
                        "schemaVersion": 1,
                        "runtimeId": self.validator.RUNTIME_ID,
                        "artifactName": self.validator.RUNTIME_ARTIFACT,
                        "rosDistro": "humble",
                        "defaultRmwImplementation": "rmw_fastrtps_cpp",
                        "platform": "win64",
                        "buildType": "standalone",
                        "redistributionStatus": "candidate_not_published",
                        "artifactSize": 1,
                        "sha256": self.validator.RUNTIME_SHA256,
                        "fileCount": 1,
                        "categoryCounts": {
                            "native_libraries": 901,
                            "managed_assemblies": 2,
                            "generated_message_assemblies": 40,
                        },
                        "knownCriticalFiles": [
                            {"name": "rcl.dll", "present": True},
                            {"name": "yaml.dll", "present": True},
                            {"name": "spdlog.dll", "present": True},
                            {"name": "fmt.dll", "present": False},
                        ],
                        "detectedComponents": [
                            {"name": "ros2cs"},
                            {"name": "Fast DDS"},
                            {"name": "RMW FastRTPS"},
                            {"name": "Pixi runtime closure DLLs"},
                        ],
                        "files": [{"path": "rcl.dll", "sha256": "abc"}],
                    }
                ),
                encoding="utf-8",
            )
            self.validator.MANIFEST.write_text(
                json.dumps(
                    {
                        "supportedRuntimePackages": [
                            {
                                "packageName": self.validator.RUNTIME_PACKAGE_NAME,
                                "artifactSize": 1,
                                "artifactSha256": self.validator.RUNTIME_SHA256,
                                "inventoryFileCount": 1,
                            }
                        ]
                    }
                ),
                encoding="utf-8",
            )
            results = []

            self.validator.check_runtime_inventory(results)

        rmw = next(result for result in results if result.name == "runtime inventory defaultRmwImplementation")
        self.assertTrue(rmw.ok)


if __name__ == "__main__":
    unittest.main()
